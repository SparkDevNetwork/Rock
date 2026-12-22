// <copyright>
// Copyright by the Spark Development Network
//
// Licensed under the Rock Community License (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.rockrms.com/license
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// The mark that says a group was a chat channel once.
    /// </summary>
    /// <remarks>
    /// It is what makes turning chat off on a group archive its conversation instead of losing it.
    /// A marked group keeps being sent whatever its own settings later say, so the platform keeps
    /// the channel and its history rather than reading the group as gone. It is written once and
    /// never moved, so a group that had chat, lost it and got it back keeps the date it first had
    /// it.
    /// </remarks>
    [TestClass]
    public class ChatChannelMarkerTests : DatabaseTestsBase
    {
        [TestMethod]
        public void AQualifyingGroupIsMarkedOnce_AndASecondRunDoesNotMoveIt()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var channelGuid = fixture.AddChannel( fixture.SharedGroupTypeId, "Marker channel" );

                Assert.IsNull( fixture.ChannelMark( channelGuid ), "the group was marked before anything ran" );

                fixture.Project();
                var first = fixture.ChannelMark( channelGuid );

                Assert.IsNotNull( first, "a group that is a chat channel was not marked" );

                fixture.Project();

                Assert.AreEqual( first, fixture.ChannelMark( channelGuid ),
                    "the mark moved, so the record of when this group first had chat is whatever the last run wrote" );
            }
        }

        [TestMethod]
        public void AGroupWhoseChatIsTurnedOffAfterwards_IsStillProjected()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var channelGuid = fixture.AddChannel( fixture.SharedGroupTypeId, "Retired marker channel" );

                fixture.Project();
                fixture.EditChannel( channelGuid, group => group.IsChatEnabledOverride = false );

                var payload = fixture.Project();

                Assert.IsNotNull( payload.Row( "channels", "channel_id", channelGuid ),
                    "a group that was a chat channel stopped being sent, which loses its conversation on the far side instead of archiving it" );
            }
        }

        [TestMethod]
        public void AGroupThatWasNeverAChatChannel_IsNotMarkedAndIsNotProjected()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var channelGuid = fixture.AddChannel( fixture.SharedGroupTypeId, "Not a channel",
                    group => group.IsChatEnabledOverride = false );

                fixture.Project();

                Assert.IsNull( fixture.ChannelMark( channelGuid ), "a group with chat switched off was marked as a channel" );
                Assert.IsNull( fixture.Project().Row( "channels", "channel_id", channelGuid ),
                    "a group that was never a chat channel was sent to the chat platform" );
            }
        }

        [TestMethod]
        [DataRow( "the group" )]
        [DataRow( "the type, for all its groups" )]
        [DataRow( "the type, altogether" )]
        public void TurningChatOffClosesTheRoomToEveryone_AndTurningItOnAgainOpensIt( string switchedAt )
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Switched room" );
                var other = fixture.AddChannel( fixture.DirectMessageGroupTypeId, "Untouched conversation" );
                var member = fixture.AddPerson( "Member" );
                var banned = fixture.AddPerson( "Banned" );
                fixture.AddMember( room, member );
                fixture.AddMember( room, banned, m => m.IsChatBanned = true );
                fixture.AddMember( other, member );
                AssertIsOpen( fixture.Project(), room, true );

                Switch( fixture, room, switchedAt, false );

                var off = fixture.Project();
                AssertIsOpen( off, room, false );

                // The one row left is the ban, which has no end, so it never becomes a membership.
                var kept = off.Rows( "members" ).Single( r => ( Guid ) off.Value( "members", r, "channel_id" ) == room );
                Assert.AreEqual( fixture.PrimaryAliasGuid( banned ), ( Guid ) off.Value( "members", kept, "person_alias_guid" ), "nobody is in a room whose chat is off, so nobody can read or post in it" );
                Assert.IsTrue( ( bool ) off.Value( "members", kept, "is_banned" ) );
                Assert.AreEqual( Newtonsoft.Json.Linq.JTokenType.Null, off.Value( "members", kept, "ban_expires_at" ).Type );
                Assert.AreEqual( 1, MembersOf( off, other ), "and a room whose chat is on keeps its people" );

                Switch( fixture, room, switchedAt, true );

                var on = fixture.Project();
                AssertIsOpen( on, room, true );
                Assert.AreEqual( 2, MembersOf( on, room ), "turning chat on again brings the member and the ban back" );
            }
        }

        [TestMethod]
        public void ASaveAddingMembersWhileADoorReadsANewRoomWaitsForItAndBothFinish()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Read while joined" );
                var annId = fixture.AddPerson( "Ann" );
                var benId = fixture.AddPerson( "Ben" );
                fixture.AddMember( room, fixture.AddPerson( "Cara" ) );

                ReadWhileAdding( fixture, room, annId, benId );

                Assert.IsNull( fixture.ChannelMark( room ), "a read that sends nothing leaves no mark" );
                Assert.AreEqual( 3, MembersOf( fixture.Project(), room ) );
            }
        }

        /// <summary>
        /// Adds two people in one transaction, with a door's read of the room begun after the first
        /// is written and still open when the second is.
        /// </summary>
        internal static void ReadWhileAdding( ChatSyncProjectionFixture fixture, Guid room, int firstId, int secondId )
        {
            using ( var isFirstWritten = new ManualResetEventSlim() )
            {
                var save = Task.Run( () =>
                {
                    using ( var rockContext = new RockContext() )
                    {
                        rockContext.WrapTransaction( () =>
                        {
                            Add( rockContext, room, firstId );
                            isFirstWritten.Set();
                            Thread.Sleep( 1000 );
                            Add( rockContext, room, secondId );
                        } );
                    }
                } );

                Assert.IsTrue( isFirstWritten.Wait( TimeSpan.FromSeconds( 30 ) ) );

                var parameters = ChatPlatformSyncHelper.ProjectionParameters( fixture.Configuration() );
                parameters["@ScopeGroupGuidsJson"] = "[\"" + room + "\"]";

                using ( var rockContext = new RockContext() )
                {
                    ChatPlatformSyncHelper.ReadProjection( rockContext, parameters, 30, reader =>
                    {
                        Thread.Sleep( 2000 );
                        while ( reader.NextResult() )
                        {
                        }

                        return true;
                    }, false );
                }

                save.GetAwaiter().GetResult();
            }
        }

        private static void Add( RockContext rockContext, Guid room, int personId )
        {
            var group = new GroupService( rockContext ).Get( room );
            new GroupMemberService( rockContext ).Add( new GroupMember
            {
                GroupId = group.Id,
                PersonId = personId,
                GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                GroupMemberStatus = GroupMemberStatus.Active
            } );
            rockContext.SaveChanges();
        }

        private static void Switch( ChatSyncProjectionFixture fixture, Guid room, string switchedAt, bool isOn )
        {
            if ( switchedAt == "the group" )
            {
                fixture.EditChannel( room, g => g.IsChatEnabledOverride = isOn );
                return;
            }

            using ( var rockContext = new RockContext() )
            {
                var groupType = new GroupTypeService( rockContext ).Get( fixture.SharedGroupTypeId );

                if ( switchedAt == "the type, altogether" )
                {
                    // The group's own setting still says on, which a type that allows no chat outranks.
                    groupType.IsChatAllowed = isOn;
                    new GroupService( rockContext ).Get( room ).IsChatEnabledOverride = true;
                }
                else
                {
                    groupType.IsChatEnabledForAllGroups = isOn;
                }

                rockContext.SaveChanges();
            }
        }

        private static void AssertIsOpen( ProjectedPayload payload, Guid room, bool isOpen )
        {
            var row = payload.Row( "channels", "channel_id", room );
            Assert.IsNotNull( row, "the room is still sent, so its history is kept" );

            foreach ( var column in new[] { "is_public", "always_shown", "is_search_indexed" } )
            {
                Assert.AreEqual( isOpen, ( bool ) payload.Value( "channels", row, column ), column );
            }
        }

        private static int MembersOf( ProjectedPayload payload, Guid room )
        {
            return payload.Rows( "members" ).Count( r => ( Guid ) payload.Value( "members", r, "channel_id" ) == room );
        }
    }
}
