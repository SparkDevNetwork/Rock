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
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// What a person merge leaves for chat, through the real merge procedure.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         When two people in the same chat room are merged, the procedure keeps one of their
    ///         two memberships and deletes the other. A ban or a mute on the deleted one must not be
    ///         lost with it, whichever of the two the procedure keeps, or a merge would silently let
    ///         a banned person back in.
    ///     </para>
    ///     <para>
    ///         When each of the two people had a conversation with the same third person, both stay.
    ///         Their messages were written to different people, and nothing done to the one that lost
    ///         its place could be undone.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class PersonMergeTests : DatabaseTestsBase
    {
        #region Bans and mutes

        [TestMethod]
        public void ABanOnlyTheMergedAwayPersonHeldStaysOnTheMembershipTheProcedureKeeps()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Merge ban" );
                var survivorId = fixture.AddPerson( "Survivor" );
                var loserId = fixture.AddPerson( "Merged" );
                fixture.AddMember( channel, survivorId );
                fixture.AddMember( channel, loserId, m => m.IsChatBanned = true );

                Merge( loserId, survivorId );

                var kept = scene.Memberships( channel, survivorId ).Single();
                Assert.IsTrue( kept.IsChatBanned, "a ban on either membership survives the merge" );
                Assert.IsNull( kept.ChatBannedUntil, "and it is still open-ended" );
            }
        }

        [TestMethod]
        public void AnOpenEndedBanOutlastsADatedOneAndTheLaterOfTwoDatesWins()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var openChannel = fixture.AddChannel( fixture.SharedGroupTypeId, "Merge open ban" );
                var datedChannel = fixture.AddChannel( fixture.SharedGroupTypeId, "Merge dated ban" );
                var survivorId = fixture.AddPerson( "Survivor" );
                var loserId = fixture.AddPerson( "Merged" );
                var earlier = RockDateTime.Now.AddDays( 3 ).Date;
                var later = RockDateTime.Now.AddDays( 30 ).Date;

                // The survivor's dated ban and the merged-away person's open one; then two dated
                // bans, the merged-away person's the later.
                fixture.AddMember( openChannel, survivorId, m => { m.IsChatBanned = true; m.ChatBannedUntil = earlier; } );
                fixture.AddMember( openChannel, loserId, m => m.IsChatBanned = true );
                fixture.AddMember( datedChannel, survivorId, m => { m.IsChatBanned = true; m.ChatBannedUntil = earlier; } );
                fixture.AddMember( datedChannel, loserId, m => { m.IsChatBanned = true; m.ChatBannedUntil = later; } );

                Merge( loserId, survivorId );

                Assert.IsNull( scene.Memberships( openChannel, survivorId ).Single().ChatBannedUntil,
                    "an open-ended ban on either membership leaves the kept one open-ended" );
                Assert.AreEqual( later, scene.Memberships( datedChannel, survivorId ).Single().ChatBannedUntil,
                    "of two dated bans the kept membership carries the later" );
            }
        }

        [TestMethod]
        public void ABanOnTheSurvivorsOwnMembershipSurvivesWhenTheProcedureKeepsTheOtherOne()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Merge kept other" );
                var survivorId = fixture.AddPerson( "Survivor" );
                var loserId = fixture.AddPerson( "Merged" );

                // The procedure keeps the more active membership, so here it keeps the merged-away
                // person's and deletes the survivor's banned, inactive one.
                fixture.AddMember( channel, survivorId, m => { m.GroupMemberStatus = GroupMemberStatus.Inactive; m.IsChatBanned = true; } );
                fixture.AddMember( channel, loserId );

                Merge( loserId, survivorId );

                var kept = scene.Memberships( channel, survivorId ).Single();
                Assert.AreEqual( GroupMemberStatus.Active, kept.GroupMemberStatus, "the procedure kept the active membership" );
                Assert.IsTrue( kept.IsChatBanned, "and the ban the survivor held is on it" );
            }
        }

        [TestMethod]
        public void AMuteOnlyTheMergedAwayPersonHeldStaysOnTheMembershipTheProcedureKeeps()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Merge mute" );
                var survivorId = fixture.AddPerson( "Survivor" );
                var loserId = fixture.AddPerson( "Merged" );
                fixture.AddMember( channel, survivorId );
                fixture.AddMember( channel, loserId, m => m.IsChatMuted = true );

                Merge( loserId, survivorId );

                Assert.IsTrue( scene.Memberships( channel, survivorId ).Single().IsChatMuted, "a mute on either membership survives the merge" );
            }
        }

        [TestMethod]
        public void AMuteOnTheSurvivorsOwnMembershipSurvivesWhenTheProcedureKeepsTheOtherOne()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Merge mute kept other" );
                var survivorId = fixture.AddPerson( "Survivor" );
                var loserId = fixture.AddPerson( "Merged" );

                // The procedure keeps the merged-away person's active membership and deletes the
                // survivor's muted, inactive one.
                fixture.AddMember( channel, survivorId, m => { m.GroupMemberStatus = GroupMemberStatus.Inactive; m.IsChatMuted = true; } );
                fixture.AddMember( channel, loserId );

                Merge( loserId, survivorId );

                var kept = scene.Memberships( channel, survivorId ).Single();
                Assert.AreEqual( GroupMemberStatus.Active, kept.GroupMemberStatus, "the procedure kept the active membership" );
                Assert.IsTrue( kept.IsChatMuted, "and the mute the survivor held is on it" );
            }
        }

        [TestMethod]
        public void ABanOnAnArchivedMembershipOfTheMergedAwayPersonIsInTheMergesPush()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Removed under a ban" );
                var survivorId = fixture.AddPerson( "Survivor" );
                var loserId = fixture.AddPerson( "Merged" );
                fixture.AddMember( room, loserId, m => { m.IsChatBanned = true; m.IsArchived = true; m.ArchivedDateTime = RockDateTime.Now; } );
                var before = scene.WaitForPushes().Count;

                Merge( loserId, survivorId );

                var merge = scene.WaitForPushes().Skip( before ).Single();
                Assert.IsTrue( merge.Members.Any( m => ( Guid ) m[0] == room && ( Guid ) m[1] == scene.Alias( survivorId ) ),
                    "the ban is in the push that says who the banned person is now, or they could walk into the room until the full sync" );
            }
        }

        #endregion Bans and mutes

        #region Changes still owed

        [TestMethod]
        [DataRow( false, DisplayName = "merged once" )]
        [DataRow( true, DisplayName = "and the survivor merged again" )]
        public void ARemovalReadAfterTheMergeNamesThePersonTheyAreNow( bool isMergedAgain )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Lost before the merge" );
                var loserId = fixture.AddPerson( "Merged" );
                var nowId = fixture.AddPerson( "Survivor" );
                fixture.AddMember( room, loserId );
                fixture.DeleteMember( room, loserId );

                // Something else keeps the survivor in chat, so chat is sent who they are.
                fixture.AddMember( fixture.AddChannel( fixture.SharedGroupTypeId, "Lobby" ), nowId );

                // The keys of a save chat did not take, held while the person is merged away.
                var owed = new ChatPlatformSyncHelper.ImmediateChanges();
                owed.PersonIds.Add( loserId );
                owed.MemberKeys.Add( (room, loserId) );

                Merge( loserId, nowId );

                if ( isMergedAgain )
                {
                    var lastId = fixture.AddPerson( "Last" );
                    Merge( nowId, lastId );
                    nowId = lastId;
                }

                var push = fixture.ProjectChanges( owed ).Body;

                Assert.AreEqual( 0, push["members"].Count() );
                Assert.AreEqual( scene.Alias( nowId ), ( Guid ) push["absent"]["members"].Single()[1],
                    "the removal is the survivor's now, and unsaid they go on reading the room under the alias they were given" );
                Assert.IsTrue( push["aliases"].Any( r => ( Guid ) r[0] == scene.Alias( nowId ) ), "and the person asked about is read as who they are now" );
            }
        }

        [TestMethod]
        [DataRow( false, DisplayName = "the survivor is not in the room" )]
        [DataRow( true, DisplayName = "the survivor is in the room themselves" )]
        public void AMergeWhileTheRowsAreReadStillNamesWhoLostTheRoom( bool isSurvivorInRoom )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Lost during the merge" );
                var loserId = fixture.AddPerson( "Merged" );
                var survivorId = fixture.AddPerson( "Survivor" );
                fixture.AddMember( fixture.AddChannel( fixture.SharedGroupTypeId, "Lobby" ), survivorId );
                fixture.AddMember( room, loserId );
                fixture.DeleteMember( room, loserId );

                if ( isSurvivorInRoom )
                {
                    fixture.AddMember( room, survivorId );
                }

                var removal = new ChatPlatformSyncHelper.ImmediateChanges();
                removal.MemberKeys.Add( (room, loserId) );
                Task<ChatPlatformSyncHelper.PushBody> read = null;

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransaction( () =>
                    {
                        // The room's row is held, so the read has taken in whom it is asked about and
                        // waits there until the merge has committed.
                        rockContext.Database.ExecuteSqlCommand( "UPDATE [Group] SET [Description] = [Description] WHERE [Guid] = @p0", room );
                        read = Task.Run( () => fixture.ProjectChanges( removal ) );
                        Assert.IsTrue( SpinWait.SpinUntil( () => rockContext.Database.SqlQuery<int>( "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE [blocking_session_id] = @@SPID" ).Single() > 0, TimeSpan.FromSeconds( 8 ) ),
                            "the read waits on the room" );

                        rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", loserId, survivorId );
                        ChatPlatformSyncHelper.RecordPersonMerge( rockContext, survivorId );
                    } );
                }

                var absent = read.GetAwaiter().GetResult().Body["absent"]["members"].Select( k => ( Guid ) k[1] ).ToList();

                CollectionAssert.AreEqual( isSurvivorInRoom ? new List<Guid>() : new List<Guid> { scene.Alias( survivorId ) }, absent,
                    "the survivor holds the alias that read the room, so a removal that names nobody leaves them in it, unless the room is theirs too" );
            }
        }

        #endregion Changes still owed

        #region Conversations

        [TestMethod]
        public void AMergeLeavesEveryConversationLive()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var survivorId = scene.AddChatPerson( "Survivor", isOpenDmAllowed: true );
                var loserId = scene.AddChatPerson( "Merged", isOpenDmAllowed: true );
                var otherId = scene.AddChatPerson( "Other", isOpenDmAllowed: true );

                // Three conversations that hold the same two people once the merge has run.
                var conversations = new[]
                {
                    scene.Start( otherId, scene.Alias( loserId ) ).ChannelGuid.Value,
                    scene.Start( otherId, scene.Alias( survivorId ) ).ChannelGuid.Value,
                    scene.Start( otherId, scene.Alias( loserId ), scene.Alias( survivorId ) ).ChannelGuid.Value
                };
                var before = scene.WaitForPushes().Count;

                Merge( loserId, survivorId );

                CollectionAssert.AreEquivalent( conversations, scene.DirectMessagesWithExactly( survivorId, otherId ) );

                var merge = scene.WaitForPushes().Skip( before ).Single();
                CollectionAssert.IsSubsetOf( conversations, merge.Members.Where( m => ( Guid ) m[1] == scene.Alias( survivorId ) ).Select( m => ( Guid ) m[0] ).ToList(),
                    "and the survivor's place in each is pushed at once" );
            }
        }

        #endregion Conversations

        #region Merge paths

        [TestMethod]
        public void AMergeReadsTheSurvivorsMembershipsOnlyOnceItHasCommitted()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Moved by the merge" );
                var survivorId = fixture.AddPerson( "Survivor" );
                var loserId = fixture.AddPerson( "Merged" );
                fixture.AddMember( room, loserId );
                var before = scene.WaitForPushes().Count;

                // The survivor is recorded before the membership is theirs, so only a read made after
                // the commit can find it.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransaction( () =>
                    {
                        ChatPlatformSyncHelper.RecordPersonMerge( rockContext, survivorId );
                        rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", loserId, survivorId );
                    } );
                }

                var merge = scene.WaitForPushes().Skip( before ).Single();
                Assert.IsTrue( merge.Members.Any( m => ( Guid ) m[0] == room && ( Guid ) m[1] == scene.Alias( survivorId ) ),
                    "a read of chat's inside the merge's transaction could fail the merge" );
            }
        }

        [TestMethod]
        public void ANamelessMergeTellsChatAboutTheSurvivor()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Merge nameless" );
                var existingId = fixture.AddPerson( "Existing" );
                var namelessId = fixture.AddPerson( "Nameless" );
                fixture.AddMember( channel, existingId );
                fixture.AddMember( channel, namelessId );
                var namelessAlias = fixture.PrimaryAliasGuid( namelessId );
                MakeNameless( namelessId );
                var before = scene.WaitForPushes().Count;

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var personService = new PersonService( rockContext );
                    personService.MergeNamelessPersonToExistingPerson( personService.Get( namelessId ), personService.Get( existingId ) );
                }

                var pushes = scene.WaitForPushes().Skip( before ).ToList();
                Assert.IsTrue(
                    pushes.Any( p => p.Aliases.Any( a => ( Guid ) a[0] == namelessAlias && ( Guid ) a[1] == fixture.PrimaryAliasGuid( existingId ) ) ),
                    "the nameless record's alias reaches chat under the person it was merged into, without waiting for the full sync" );
            }
        }

        #endregion Merge paths

        #region Support

        /// <summary>
        /// Merges one person into another as the Person Merge block does: the procedure and chat's
        /// record of the merge inside one transaction, inside a request.
        /// </summary>
        private static void Merge( int loserId, int survivorId )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                rockContext.WrapTransaction( () =>
                {
                    rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", loserId, survivorId );
                    ChatPlatformSyncHelper.RecordPersonMerge( rockContext, survivorId );
                } );
            }
        }

        /// <summary>
        /// Turns a person into a nameless record, which is how Rock holds a text message sender it
        /// cannot yet name: a mobile number and nothing else.
        /// </summary>
        private static void MakeNameless( int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                var namelessTypeId = Rock.Web.Cache.DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_NAMELESS.AsGuid() ).Id;
                var mobileTypeId = Rock.Web.Cache.DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE.AsGuid() ).Id;
                var person = new PersonService( rockContext ).Get( personId );

                person.RecordTypeValueId = namelessTypeId;
                person.PhoneNumbers.Add( new PhoneNumber { NumberTypeValueId = mobileTypeId, Number = "6235550100", IsMessagingEnabled = true } );
                rockContext.SaveChanges();
            }
        }

        #endregion Support
    }
}
