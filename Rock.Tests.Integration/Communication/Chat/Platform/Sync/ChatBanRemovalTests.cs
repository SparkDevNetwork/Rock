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
using System.Globalization;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// A chat ban outlives the person's removal from the group: Rock archives the member instead of
    /// deleting them, the projection carries the archived row as a ban, and joining again cannot step
    /// around it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Rock deletes a removed member outright unless the group type keeps history and the
    ///         member has history to keep, so without this a banned member removed by staff could
    ///         join a public room again at once and read it. The fixture's group type keeps no
    ///         history, which is the case that used to delete.
    ///     </para>
    ///     <para>
    ///         An archived or inactive row is no membership, so the platform hears of it only as a
    ///         ban: banned with no end, granting nothing, until a later reading no longer carries it.
    ///         The platform reads a ban whose end has passed as an ordinary membership, and an
    ///         archived row must never become one.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class ChatBanRemovalTests : DatabaseTestsBase
    {
        #region The removal

        [TestMethod]
        public void RemovingAMemberUnderABanInForceArchivesTheRowAndKeepsTheBan()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Ban kept room" );
                var open = fixture.AddPerson( "OpenEnded" );
                var timed = fixture.AddPerson( "Timed" );
                var until = RockDateTime.Now.AddDays( 3 );
                fixture.AddMember( room, open, m => m.IsChatBanned = true );
                fixture.AddMember( room, timed, m => { m.IsChatBanned = true; m.ChatBannedUntil = until; } );

                DeleteThroughRock( room, open );
                DeleteThroughRock( room, timed );

                var openRow = Rows( room, open ).Single();
                Assert.IsTrue( openRow.IsArchived, "a banned member removed in a group that keeps no history is archived, not deleted" );
                Assert.IsTrue( openRow.IsChatBanned && !openRow.ChatBannedUntil.HasValue, "with the ban as it was" );

                var timedRow = Rows( room, timed ).Single();
                Assert.IsTrue( timedRow.IsArchived && timedRow.IsChatBanned );
                Assert.AreEqual( until.ToString( "s" ), timedRow.ChatBannedUntil.Value.ToString( "s" ), "and its end as it was" );
            }
        }

        [TestMethod]
        public void RemovingAMemberWithNoBanOrABanThatHasEndedDeletesTheRowAsBefore()
        {
            // A guard: only a ban still in force changes what removing a member does.
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Ordinary removal room" );
                var plain = fixture.AddPerson( "Plain" );
                var ended = fixture.AddPerson( "Ended" );
                fixture.AddMember( room, plain );
                fixture.AddMember( room, ended, m => { m.IsChatBanned = true; m.ChatBannedUntil = RockDateTime.Now.AddHours( -1 ); } );

                DeleteThroughRock( room, plain );
                DeleteThroughRock( room, ended );

                Assert.AreEqual( 0, Rows( room, plain ).Count, "a member with no ban is deleted" );
                Assert.AreEqual( 0, Rows( room, ended ).Count, "and so is one whose ban has ended" );
            }
        }

        #endregion The removal

        #region A ban from all of chat

        [TestMethod]
        [DataRow( true, DisplayName = "by hand, in a request" )]
        [DataRow( false, DisplayName = "by a job, as Data Automation saves it" )]
        public void ABanFromAllOfChatHoldsWhenThePersonsRecordGoesInactiveAndActiveAgain( bool isInRequest )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Room ban control" );
                var banned = scene.AddChatPerson( "BannedEverywhere" );
                fixture.AddMember( room, banned, m => m.IsChatBanned = true );
                scene.AddToBanList( banned );
                Assert.AreEqual( "banned", scene.OpenSession( banned ).Gate, "a banned person is refused to begin with" );

                using ( isInRequest ? ChatSyncProjectionFixture.InsideRequest() : null )
                {
                    SetRecordStatus( banned, Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE );
                    SetRecordStatus( banned, Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE );
                }

                var payload = fixture.Project();
                var alias = payload.Row( "aliases", "person_alias_guid", fixture.PrimaryAliasGuid( banned ) );
                Assert.AreEqual( true, ( bool ) payload.Value( "aliases", alias, "is_globally_banned" ), "chat is still told of the ban" );
                Assert.AreEqual( "banned", scene.OpenSession( banned ).Gate, "and still refuses them" );

                var roomBan = payload.Rows( "members" ).Single( r => ( Guid ) payload.Value( "members", r, "channel_id" ) == room );
                Assert.AreEqual( true, ( bool ) payload.Value( "members", roomBan, "is_banned" ), "a ban from one room holds as it always did" );
            }
        }

        [TestMethod]
        public void StaffCanStillLiftABanFromAllOfChatByMakingItsRowInactive()
        {
            // A guard: the ban is kept from the record's status, never from the staff who made it.
            using ( var scene = new ChatDoorScene() )
            {
                var fixture = scene.Fixture;
                var banned = scene.AddChatPerson( "Lifted" );
                scene.AddToBanList( banned );

                using ( var rockContext = new RockContext() )
                {
                    var banList = Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid();
                    new GroupMemberService( rockContext ).Queryable()
                        .Single( m => m.Group.Guid == banList && m.PersonId == banned )
                        .GroupMemberStatus = GroupMemberStatus.Inactive;
                    rockContext.SaveChanges();
                }

                var payload = fixture.Project();
                var alias = payload.Row( "aliases", "person_alias_guid", fixture.PrimaryAliasGuid( banned ) );
                Assert.AreEqual( false, ( bool ) payload.Value( "aliases", alias, "is_globally_banned" ) );
                Assert.AreEqual( "ok", scene.OpenSession( banned ).Gate, "and they may open chat again" );
            }
        }

        private static void SetRecordStatus( int personId, string recordStatusGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                new PersonService( rockContext ).Get( personId ).RecordStatusValueId = Rock.Web.Cache.DefinedValueCache.Get( recordStatusGuid.AsGuid() ).Id;
                rockContext.SaveChanges();
            }
        }

        #endregion A ban from all of chat

        #region The projection

        [TestMethod]
        public void AnArchivedOrInactiveRowUnderABanInForceIsProjectedAsABanWithNoEndThatGrantsNothing()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var leader = fixture.AddRole( fixture.SharedGroupTypeId, "Leader", true );
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Archived ban room" );
                var archived = fixture.AddPerson( "Archived" );
                var inactive = fixture.AddPerson( "Inactive" );
                var until = RockDateTime.Now.AddDays( 3 );

                fixture.AddMember( room, archived, m => { m.GroupRoleId = leader; m.IsChatBanned = true; m.ChatBannedUntil = until; m.IsArchived = true; } );
                fixture.AddMember( room, inactive, m => { m.GroupRoleId = leader; m.IsChatBanned = true; m.GroupMemberStatus = GroupMemberStatus.Inactive; } );

                var payload = fixture.Project();

                foreach ( var person in new[] { archived, inactive } )
                {
                    var row = MembershipOf( payload, room, fixture.PrimaryAliasGuid( person ) );
                    Assert.IsNotNull( row, "a ban on a row that is no membership still keeps the person out, person " + person );
                    Assert.IsTrue( ( bool ) payload.Value( "members", row, "is_banned" ), "carried as banned, person " + person );

                    // Past its end the platform would read the row as a membership, so it carries none.
                    Assert.AreEqual( JTokenType.Null, payload.Value( "members", row, "ban_expires_at" ).Type, "with no end on the wire, person " + person );
                    Assert.IsFalse( ( bool ) payload.Value( "members", row, "is_leader" ), "and leading nothing, person " + person );
                }
            }
        }

        [TestMethod]
        public void AnArchivedRowWhoseBanHasEndedIsNotProjected()
        {
            // A guard on the rule's edge: an ended ban is no ban.
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Ended ban room" );
                var ended = fixture.AddPerson( "Ended" );

                fixture.AddMember( room, ended, m => { m.IsChatBanned = true; m.ChatBannedUntil = RockDateTime.Now.AddHours( -1 ); m.IsArchived = true; } );

                var payload = fixture.Project();

                Assert.IsNull( MembershipOf( payload, room, fixture.PrimaryAliasGuid( ended ) ), "an archived row whose ban has ended is nothing to carry" );
            }
        }

        [TestMethod]
        public void ABanInForceOnAnArchivedRowBesideALiveRowBansThePersonUntilThatBansEnd()
        {
            // The doors count a ban on any of the person's rows, so the platform must hear the same:
            // a person staff added back with a new row, while the archived one still carries a ban,
            // is the member the live row says and banned until the archived ban ends.
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var leader = fixture.AddRole( fixture.SharedGroupTypeId, "Leader", true );
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Added back room" );
                var timed = fixture.AddPerson( "TimedBack" );
                var open = fixture.AddPerson( "OpenBack" );
                var until = RockDateTime.Now.AddDays( 3 );
                until = until.AddTicks( -( until.Ticks % TimeSpan.TicksPerSecond ) );

                fixture.AddMember( room, timed, m => { m.IsChatBanned = true; m.ChatBannedUntil = until; m.IsArchived = true; } );
                fixture.AddMember( room, timed, m => m.GroupRoleId = leader );
                fixture.AddMember( room, open, m => { m.IsChatBanned = true; m.IsArchived = true; } );
                fixture.AddMember( room, open );

                var payload = fixture.Project();

                var timedRow = MembershipOf( payload, room, fixture.PrimaryAliasGuid( timed ) );
                Assert.IsNotNull( timedRow, "the person added back is a member" );
                Assert.IsTrue( ( bool ) payload.Value( "members", timedRow, "is_banned" ), "and banned by the archived row's ban" );
                Assert.IsTrue( ( bool ) payload.Value( "members", timedRow, "is_leader" ), "while the live row's role still leads" );

                // A live row is a membership, so the ban may end by the clock and leave the member.
                var written = ( string ) payload.Value( "members", timedRow, "ban_expires_at" );
                Assert.IsNotNull( written, "with the archived ban's end, since a live row stands behind it" );
                Assert.AreEqual( TimeZoneInfo.ConvertTimeToUtc( until, RockDateTime.OrgTimeZoneInfo ),
                    DateTimeOffset.Parse( written, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind ).UtcDateTime,
                    "the end Rock stored on the archived row" );

                var openRow = MembershipOf( payload, room, fixture.PrimaryAliasGuid( open ) );
                Assert.IsNotNull( openRow );
                Assert.IsTrue( ( bool ) payload.Value( "members", openRow, "is_banned" ), "an open-ended ban on the archived row bans too" );
                Assert.AreEqual( JTokenType.Null, payload.Value( "members", openRow, "ban_expires_at" ).Type, "with no end" );
            }
        }

        [TestMethod]
        [DataRow( "inactive" )]
        [DataRow( "archived" )]
        [DataRow( "chat off" )]
        public void ABanInForceIsProjectedWithNoEndWhileItsRoomIsClosed( string how )
        {
            // Chat must hold the ban before the room opens again, whatever opens it: a job's save is
            // not sent, and the next push of anybody else in the room opens it for the banned too.
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var leader = fixture.AddRole( fixture.SharedGroupTypeId, "Leader", true );
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Closed ban room" );
                var open = fixture.AddPerson( "Open" );
                var timed = fixture.AddPerson( "Timed" );
                var ended = fixture.AddPerson( "Ended" );
                var plain = fixture.AddPerson( "Plain" );
                fixture.AddMember( room, open, m => { m.GroupRoleId = leader; m.IsChatBanned = true; } );
                fixture.AddMember( room, timed, m => { m.IsChatBanned = true; m.ChatBannedUntil = RockDateTime.Now.AddDays( 3 ); } );
                fixture.AddMember( room, ended, m => { m.IsChatBanned = true; m.ChatBannedUntil = RockDateTime.Now.AddHours( -1 ); } );
                fixture.AddMember( room, plain );
                fixture.MarkChannelDirectly( room );

                // Written to the group alone, so the members stay as they were: chat turned off
                // touches none of them, and Rock itself makes them inactive with an inactive group.
                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [Group] SET " + ( how == "inactive" ? "[IsActive] = 0" : how == "archived" ? "[IsArchived] = 1" : "[IsChatEnabledOverride] = 0" ) + " WHERE [Guid] = @p0", room );
                }

                var payload = fixture.Project();

                foreach ( var person in new[] { open, timed } )
                {
                    var row = MembershipOf( payload, room, fixture.PrimaryAliasGuid( person ) );
                    Assert.IsNotNull( row, "chat forgets the ban when it is not told of it, person " + person );
                    Assert.IsTrue( ( bool ) payload.Value( "members", row, "is_banned" ) );
                    Assert.AreEqual( JTokenType.Null, payload.Value( "members", row, "ban_expires_at" ).Type, "past an end chat would read the row as a membership of a closed room" );
                    Assert.IsFalse( ( bool ) payload.Value( "members", row, "is_leader" ), "nobody leads a closed room" );
                }

                Assert.IsNull( MembershipOf( payload, room, fixture.PrimaryAliasGuid( ended ) ), "an ended ban is no ban" );
                Assert.IsNull( MembershipOf( payload, room, fixture.PrimaryAliasGuid( plain ) ), "and a closed room has no members" );

                var bans = new[] { open, timed }.Select( fixture.PrimaryAliasGuid ).ToList();
                var gone = new[] { ended, plain }.Select( fixture.PrimaryAliasGuid ).ToList();
                var whole = new ChatPlatformSyncHelper.ImmediateChanges();
                whole.GroupGuids.Add( room );
                var single = new ChatPlatformSyncHelper.ImmediateChanges();
                single.MemberKeys.UnionWith( new[] { open, timed, ended, plain }.Select( p => (room, p) ) );

                foreach ( var push in new[] { whole, single }.Select( c => fixture.ProjectChanges( c ).Body ) )
                {
                    CollectionAssert.AreEquivalent( bans, push["members"].Select( r => ( Guid ) r[1] ).ToList(), "a save's push says the same" );
                    CollectionAssert.AreEquivalent( gone, push["absent"]["members"].Select( k => ( Guid ) k[1] ).ToList(), "and takes everybody else out" );
                }

                // Staff lift one while the room is closed.
                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [GroupMember] SET [IsChatBanned] = 0 WHERE [PersonId] = @p0", open );
                }

                Assert.AreEqual( fixture.PrimaryAliasGuid( timed ), ( Guid ) fixture.ProjectChanges( single ).Body["members"].Single()[1], "a lifted ban is no longer stated" );
            }
        }

        #endregion The projection

        #region Through the push and the doors

        [TestMethod]
        public void ABannedMemberRemovedByStaffStaysBannedOnThePlatformAndCannotJoinAgainUntilTheBanIsLifted()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var bea = scene.AddChatPerson( "Bea" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, bea, m => m.IsChatBanned = true );
                scene.WaitForPushes();

                using ( ChatSyncProjectionFixture.InsideRequest() )
                {
                    DeleteThroughRock( room, bea );
                }

                var pushes = scene.WaitForPushes();
                var alias = scene.Alias( bea );

                var isBanned = MemberColumn( "is_banned" );
                Assert.IsFalse( pushes.SelectMany( p => p.AbsentMembers ).Contains( (room, alias) ), "the platform is not told the membership is gone" );
                Assert.IsTrue( pushes.Last( p => p.Members.Any( r => ( Guid ) r[0] == room && ( Guid ) r[1] == alias ) )
                    .Members.Single( r => ( Guid ) r[0] == room && ( Guid ) r[1] == alias )[isBanned].Value<bool>(), "it is told the ban stands" );

                Assert.AreEqual( "door.not_allowed", scene.Join( bea, room ).Code, "joining again does not step around the ban" );
                Assert.IsTrue( scene.Memberships( room, bea ).Single().IsArchived, "and brings nothing back" );

                // Staff lift the ban on the archived row, and the room is open to her again.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var row = new GroupMemberService( rockContext ).AsNoFilter().Single( m => m.Group.Guid == room && m.PersonId == bea );
                    row.IsChatBanned = false;
                    rockContext.SaveChanges();
                }

                Assert.IsTrue( scene.WaitForPushes().SelectMany( p => p.AbsentMembers ).Contains( (room, alias) ), "once lifted, the archived row is no membership at all" );
                Assert.AreEqual( "ok", scene.Join( bea, room ).Code );
            }
        }

        #endregion Through the push and the doors

        #region Support

        /// <summary>
        /// Removes a person's rows from a group the way Rock's own screens do, through the member
        /// service's delete.
        /// </summary>
        internal static void DeleteThroughRock( Guid groupGuid, int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                var service = new GroupMemberService( rockContext );
                foreach ( var member in service.Queryable().Where( m => m.Group.Guid == groupGuid && m.PersonId == personId ).ToList() )
                {
                    service.Delete( member );
                }

                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Every row a person holds in a group, archived ones included.
        /// </summary>
        private static List<GroupMember> Rows( Guid groupGuid, int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                return new GroupMemberService( rockContext ).AsNoFilter().AsNoTracking()
                    .Where( m => m.Group.Guid == groupGuid && m.PersonId == personId )
                    .ToList();
            }
        }

        /// <summary>
        /// The membership row a channel carries for one person, or null when it carries none.
        /// </summary>
        private static JArray MembershipOf( ProjectedPayload payload, Guid channelGuid, Guid aliasGuid )
        {
            var channelText = ( string ) payload.Value( "channels", payload.Row( "channels", "channel_id", channelGuid ), "channel_id" );

            return payload.Rows( "members" )
                .Where( r => string.Equals( ( string ) payload.Value( "members", r, "channel_id" ), channelText, StringComparison.Ordinal )
                    && Guid.Parse( ( string ) payload.Value( "members", r, "person_alias_guid" ) ) == aliasGuid )
                .SingleOrDefault();
        }

        /// <summary>
        /// Where the wire contract puts a column in a pushed membership row, so a column added to or
        /// taken from that row never moves a read onto another column.
        /// </summary>
        private static int MemberColumn( string column )
        {
            var contract = JObject.Parse( ChatWireContract.Json );
            var position = contract["payload"]["sections"].Select( v => ( string ) v ).ToList().IndexOf( "members" );

            return contract["tables"][position]["columns"].Select( c => ( string ) c ).ToList().IndexOf( column );
        }

        #endregion Support
    }
}
