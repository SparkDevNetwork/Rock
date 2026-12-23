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
using System.Data.Entity;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Which groups become rooms when chat is enabled: what the form counts is what is saved, and what is
    /// saved is what the full copy sends.
    /// </summary>
    [TestClass]
    public class ChatSetupSelectionTests : DatabaseTestsBase
    {
        [TestMethod]
        public void WhatTheFormCountsIsWhatTheFullCopyThenHolds()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var typeId = fixture.SharedGroupTypeId;
                var person = fixture.AddPerson( "Counted" );
                var rooms = new[]
                {
                    fixture.AddChannel( typeId, "Not public", g => g.IsChatChannelPublicOverride = false ),
                    fixture.AddChannel( typeId, "Public", g => g.IsChatChannelPublicOverride = true )
                };
                var off = fixture.AddChannel( typeId, "Kept off", g => g.IsChatEnabledOverride = false );
                fixture.AddChannel( typeId, "Archived", g => g.IsArchived = true );
                var inactive = fixture.AddChannel( typeId, "Inactive", g => g.IsActive = false );
                foreach ( var group in rooms.Concat( new[] { off, inactive } ) )
                {
                    fixture.AddMember( group, person );
                }

                var conversation = fixture.AddChannel( fixture.DirectMessageGroupTypeId, "Old conversation" );
                var single = OrdinaryGroup( fixture, out var singleTypeId );
                var setup = new ChatSetup { GroupTypeIds = new List<int> { typeId }, GroupIds = new List<int> { single.Id }, OperationId = Guid.NewGuid() };

                using ( var context = new RockContext() )
                {
                    var preview = new ChatSetupSelection( context, setup ).Preview();

                    Assert.AreEqual( 3, preview.RoomCount );
                    Assert.AreEqual( 1, preview.PersonCount );
                    Assert.AreEqual( 0, preview.MayEnterCount, "nobody knows how old they are" );
                    Assert.AreEqual( 1, preview.PublicRoomCount );
                    Assert.AreEqual( 1, preview.GroupsStayingOffCount );
                }

                Save( setup );

                using ( var context = new RockContext() )
                {
                    var on = context.Set<Group>().Where( g => g.IsActive && !g.IsArchived && g.GroupType.IsChatAllowed
                        && g.GroupType.Guid.ToString() != Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE
                        && ( g.IsChatEnabledOverride ?? g.GroupType.IsChatEnabledForAllGroups ) ).Select( g => g.Guid ).ToList();
                    CollectionAssert.AreEquivalent( rooms.Concat( new[] { single.Guid } ).ToList(), on );

                    var singleType = new GroupTypeService( context ).Get( singleTypeId );
                    Assert.IsTrue( singleType.IsChatAllowed );
                    Assert.IsFalse( singleType.IsChatEnabledForAllGroups, "one group chosen brings no other along" );

                    Assert.AreEqual( false, context.Set<Group>().Single( g => g.Guid == conversation ).IsChatEnabledOverride, "a conversation from before does not come back" );

                    Assert.AreEqual( 3, new ChatSetupSelection( context, setup ).CountRooms().Rooms );
                }

                var sent = fixture.Project().Rows( "channels" ).Select( r => r.ToString() ).ToList();
                foreach ( var room in rooms.Concat( new[] { single.Guid } ) )
                {
                    Assert.IsTrue( sent.Any( r => r.Contains( room.ToString() ) ) );
                }

                Assert.IsFalse( sent.Any( r => r.Contains( off.ToString() ) || r.Contains( conversation.ToString() ) ) );
            }
        }

        /// <summary>
        /// What Stream chat was switched on for is offered as chosen, and what is taken out of the form is
        /// switched off, also on a group nobody can see there.
        /// </summary>
        [TestMethod]
        public void WhatWasSwitchedOnBeforeIsOfferedAndTakenOutOfTheFormIsSwitchedOff()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var single = OrdinaryGroup( fixture, out var singleTypeId, isOn: true );
                var archived = fixture.AddChannel( fixture.SharedGroupTypeId, "Archived on", g =>
                {
                    g.IsArchived = true;
                    g.IsChatEnabledOverride = true;
                } );

                using ( var context = new RockContext() )
                {
                    var preview = new ChatSetupSelection( context, new ChatSetup() ).Preview();
                    Assert.IsTrue( preview.LeftoverGroupTypes.Any( t => t.Id == fixture.SharedGroupTypeId ) );
                    Assert.IsTrue( preview.LeftoverGroups.Any( g => g.Id == single.Id ) );
                    Assert.IsFalse( preview.LeftoverGroupTypes.Any( t => t.Id == fixture.DirectMessageGroupTypeId ) );
                }

                Save( new ChatSetup { GroupTypeIds = new List<int>(), GroupIds = new List<int>(), OperationId = Guid.NewGuid() } );

                using ( var context = new RockContext() )
                {
                    Assert.AreEqual( 0, new ChatSetupSelection( context, new ChatSetup() ).CountRooms().Rooms );
                    Assert.IsFalse( new GroupTypeService( context ).Get( fixture.SharedGroupTypeId ).IsChatAllowed );
                    Assert.IsFalse( new GroupTypeService( context ).Get( singleTypeId ).IsChatAllowed );
                    Assert.IsNull( new GroupService( context ).AsNoFilter().Single( g => g.Guid == archived ).IsChatEnabledOverride, "brought back later, it would be a room nobody chose" );
                    Assert.IsTrue( new GroupTypeService( context ).Get( fixture.DirectMessageGroupTypeId ).IsChatAllowed, "people still start conversations" );
                }
            }
        }

        [TestMethod]
        public void TheFirstChatAdministratorIsWhoeverEnablesItUnlessSomebodyIsChosen()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var chosen = fixture.AddPerson( "Chosen" );
                var setup = new ChatSetup { GroupTypeIds = new List<int>(), GroupIds = new List<int>(), OperationId = Guid.NewGuid() };
                int byId;

                using ( var context = new RockContext() )
                {
                    byId = ChatSyncProjectionFixture.RockAdministrator( context ).Id;
                    var service = new GroupMemberService( context );
                    service.DeleteRange( Administrators( context ).ToList() );
                    context.SaveChanges();
                }

                Save( setup );
                CollectionAssert.AreEqual( new[] { byId }, ActiveAdministrators() );

                using ( var context = new RockContext() )
                {
                    // Somebody who left is still in the group, inactive.
                    Administrators( context ).Single().GroupMemberStatus = GroupMemberStatus.Inactive;
                    context.SaveChanges();
                }

                Save( setup );
                CollectionAssert.AreEqual( new[] { byId }, ActiveAdministrators() );

                setup.AdministratorPersonId = chosen;
                Save( setup );
                Save( setup );
                CollectionAssert.AreEquivalent( new[] { byId, chosen }, ActiveAdministrators() );
            }
        }

        [TestMethod]
        public void AFormThatCannotBeRightIsRefused()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            using ( var context = new RockContext() )
            {
                var by = ChatSyncProjectionFixture.RockAdministrator( context );
                var gone = fixture.AddPerson( "Gone" );
                fixture.SetRecordStatusDirectly( gone, Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE, false );
                string Refusal( ChatSetup setup ) => new ChatSetupSelection( context, setup ).Refusal( by );

                Assert.IsNull( Refusal( new ChatSetup { OperationId = Guid.NewGuid() } ) );
                StringAssert.Contains( Refusal( new ChatSetup() ), "not complete" );
                StringAssert.Contains( Refusal( new ChatSetup { OperationId = Guid.NewGuid(), MinimumAge = 12 } ), "at least 13" );
                StringAssert.Contains( Refusal( new ChatSetup { OperationId = Guid.NewGuid(), MinimumAge = null } ), "at least 13" );
                StringAssert.Contains( Refusal( new ChatSetup { OperationId = Guid.NewGuid(), AdministratorPersonId = gone } ), "record is active" );
            }
        }

        #region Support

        private static void Save( ChatSetup setup )
        {
            using ( var context = new RockContext() )
            {
                context.WrapTransaction( () => new ChatSetupSelection( context, setup ).Save( ChatSyncProjectionFixture.RockAdministrator( context ) ) );
            }
        }

        private static IQueryable<GroupMember> Administrators( RockContext context )
        {
            var guid = Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid();

            return new GroupMemberService( context ).Queryable( true ).Where( m => m.Group.Guid == guid );
        }

        private static List<int> ActiveAdministrators()
        {
            using ( var context = new RockContext() )
            {
                return Administrators( context ).Where( m => m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived ).Select( m => m.PersonId ).ToList();
            }
        }

        /// <summary>
        /// A group of a type that does not have chat on for all of its groups.
        /// </summary>
        private static Group OrdinaryGroup( ChatSyncProjectionFixture fixture, out int typeId, bool isOn = false )
        {
            using ( var context = new RockContext() )
            {
                var type = new GroupTypeService( context ).Queryable().First( t => t.Name == "Small Group" );
                type.IsChatAllowed = isOn;
                type.IsChatEnabledForAllGroups = false;
                context.SaveChanges();
                typeId = type.Id;

                var guid = fixture.AddChannel( typeId, "Single group", g => g.IsChatEnabledOverride = isOn ? true : ( bool? ) null );

                return new GroupService( context ).Queryable().AsNoTracking().Single( g => g.Guid == guid );
            }
        }

        #endregion Support
    }
}
