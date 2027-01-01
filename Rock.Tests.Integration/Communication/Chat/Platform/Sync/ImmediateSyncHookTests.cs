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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;
using Rock.Workflow.Action;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// The immediate sync as the save hooks drive it: what one save in Rock sends to the chat
    /// platform after it commits, against a stand-in for the platform.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A person added to or removed from a chat group anywhere in Rock should see it in chat
    ///         at once, not at the next full sync. So every save that touches a chat person, channel
    ///         or membership pushes what it touched, read back through the one projection after the
    ///         commit and sent in the background, never inside the save.
    ///     </para>
    ///     <para>
    ///         These tests hold the push to one per save, to nothing for a save that rolled back or
    ///         that no web request made, and to the Chat Ban List from every path, since a ban a
    ///         workflow makes is still a ban. They wait on the pushes a save began rather than on a
    ///         clock, through the override that stands in for the transport, so a push that never
    ///         began and one that has not finished yet cannot be confused.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class ImmediateSyncHookTests : DatabaseTestsBase
    {
        #region Constants

        private const string ProjectUrl = "https://example.supabase.co";

        private const string PublishableKey = "sb_publishable_test";

        private const string ExchangedToken = "exchanged.platform.token";

        private const string ExchangePath = "/functions/v1/token-exchange";

        private const string PushPath = "/rest/v1/rpc/sync_push";

        // Far longer than any push against a stand-in takes, so a test that times out here has found
        // a push that never ended rather than a slow one.
        private static readonly TimeSpan PushWait = TimeSpan.FromSeconds( 30 );

        // The form the platform accepts, and the one the full sync already sends: UTC, microseconds.
        private static readonly Regex ReadTimeForm = new Regex( @"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{6}Z$" );

        #endregion Constants

        #region One push per save

        [TestMethod]
        public void OneSaveOfThreeMembersAndAChatPersonsNickNameMakesExactlyOnePush()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "One push channel" );
                var otherChannel = fixture.AddChannel( fixture.SharedGroupTypeId, "Where the chat person already is" );
                var memberIds = new[] { fixture.AddPerson( "Ada" ), fixture.AddPerson( "Bo" ), fixture.AddPerson( "Cy" ) };
                var chatPersonId = fixture.AddPerson( "Dee" );
                fixture.AddMember( otherChannel, chatPersonId );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    AddMembers( rockContext, channel, memberIds );
                    new PersonService( rockContext ).Get( chatPersonId ).NickName = "Deedee";
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count, "one save is one push, however many rows it touched" );

                var push = pushes[0];
                AssertIsAPush( push );

                var memberAliases = memberIds.Select( fixture.PrimaryAliasGuid ).ToList();
                var chatPersonAlias = fixture.PrimaryAliasGuid( chatPersonId );

                CollectionAssert.AreEquivalent(
                    memberAliases.Select( a => channel + " " + a ).ToList(),
                    Rows( push.Json, "members" ).Select( r => ( Guid ) r[0] + " " + ( Guid ) r[1] ).ToList(),
                    "the three memberships the save added" );
                CollectionAssert.AreEquivalent( new[] { channel }, Keys( push.Json, "channels" ),
                    "with their channel, so the platform can take them into a mirror that has never seen it" );
                CollectionAssert.AreEquivalent( memberAliases.Concat( new[] { chatPersonAlias } ).ToList(), Keys( push.Json, "aliases" ),
                    "and the four alias rows: the three members and the chat person whose name changed" );

                var chatPersonRow = Row( push.Json, "aliases", chatPersonAlias );
                Assert.AreEqual( "Deedee", ( string ) chatPersonRow[ColumnIndex( "aliases", "nick_name" )],
                    "the alias row carries the name as the save committed it" );
                Assert.AreEqual( 0, Rows( push.Json, "badges" ).Count, "a push never carries badges" );
                Assert.AreEqual( 0, Absent( push.Json, "channels" ).Count );
                Assert.AreEqual( 0, Absent( push.Json, "members" ).Count );
            }
        }

        [TestMethod]
        public void ASecondSaveOnTheSameContextMakesASecondPushUnderTheSameToken()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Two saves channel" );
                // A room chat already holds, since the first push of any other carries everybody in it.
                fixture.MarkChannelDirectly( channel );
                var adaId = fixture.AddPerson( "Ada" );
                var boId = fixture.AddPerson( "Bo" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    AddMembers( rockContext, channel, adaId );
                    rockContext.SaveChanges();

                    AddMembers( rockContext, channel, boId );
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 2, pushes.Count, "each save that commits is its own push" );
                pushes.ForEach( AssertIsAPush );

                var pushedAliases = pushes.Select( p => Rows( p.Json, "members" ).Select( r => ( Guid ) r[1] ).Single() ).ToList();
                CollectionAssert.AreEquivalent( new[] { fixture.PrimaryAliasGuid( adaId ), fixture.PrimaryAliasGuid( boId ) }, pushedAliases,
                    "and each carries only what its own save touched" );
                Assert.AreEqual( 1, scene.Platform.Exchanges,
                    "the platform token is kept for the process, so the second push does not sign in again" );
            }
        }

        [TestMethod]
        public void ASaveThatRollsBackPushesNothing()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Rolled back channel" );
                var adaId = fixture.AddPerson( "Ada" );
                var boId = fixture.AddPerson( "Bo" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransactionIf( () =>
                    {
                        AddMembers( rockContext, channel, adaId );
                        rockContext.SaveChanges();

                        return false;
                    } );
                }

                Assert.AreEqual( 0, scene.WaitForPushes().Count, "a save that rolled back changed nothing the platform could be told" );

                // The same kind of save committed, so the silence above is the rollback's and not a
                // push that could never have been made.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    AddMembers( rockContext, channel, boId );
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count, "the committed save pushes" );
                CollectionAssert.AreEquivalent( new[] { fixture.PrimaryAliasGuid( boId ) },
                    Rows( pushes[0].Json, "members" ).Select( r => ( Guid ) r[1] ).ToList(),
                    "and carries only its own membership" );
            }
        }

        #endregion One push per save

        #region Where a save came from

        [TestMethod]
        public void ASaveOutsideARequestPushesNothingButABanListAddStillPushes()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Job channel" );
                var adaId = fixture.AddPerson( "Ada" );
                var boId = fixture.AddPerson( "Bo" );

                // Saved as a job, a bus consumer or a migration saves: with no request around it.
                using ( var rockContext = new RockContext() )
                {
                    AddMembers( rockContext, channel, adaId );
                    rockContext.SaveChanges();
                }

                Assert.AreEqual( 0, scene.WaitForPushes().Count,
                    "a save no request made is left to the full sync, so a bulk job cannot flood the platform" );

                using ( var rockContext = new RockContext() )
                {
                    AddMembers( rockContext, Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), boId );
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count, "a ban is pushed from every path, a job's included" );
                AssertIsAPush( pushes[0] );

                var boAlias = Row( pushes[0].Json, "aliases", fixture.PrimaryAliasGuid( boId ) );
                Assert.IsNotNull( boAlias, "the banned person's alias row is what carries the ban" );
                Assert.AreEqual( true, ( bool ) boAlias[ColumnIndex( "aliases", "is_globally_banned" )] );
                Assert.AreEqual( 0, Rows( pushes[0].Json, "channels" ).Count, "the ban list is never a channel" );
                Assert.AreEqual( 0, Rows( pushes[0].Json, "members" ).Count );
            }
        }

        /// <summary>
        /// A job's saves are not pushed, so a removal it makes waits for a full copy. That is asked
        /// for once however many it makes, and an ordinary save of a membership asks for nothing.
        /// </summary>
        [TestMethod]
        [DataRow( "delete" )]
        [DataRow( "inactive" )]
        [DataRow( "archive" )]
        [DataRow( "move" )]
        [DataRow( "close" )]
        public void ARemovalMadeByAJobRequiresAFullCopyAndNoOtherSaveDoes( string removal )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Emptied by a job" );
                var otherRoom = fixture.AddChannel( fixture.SharedGroupTypeId, "Left alone by it" );
                var people = Enumerable.Range( 0, 5 ).Select( i => fixture.AddPerson( "Removed" + i ) ).ToList();
                people.ForEach( id => fixture.AddMember( room, id ) );
                EditMembers( room, people, ( service, member ) => member.Note = "Nothing chat shows" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                {
                    fixture.DeleteMember( room, people[4] );
                }

                scene.WaitForPushes();
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince, "an add, a note and a removal that is pushed need no full copy" );

                var before = scene.WaitForPushes().Count;
                if ( removal == "close" )
                {
                    using ( var rockContext = new RockContext() )
                    {
                        new GroupService( rockContext ).Queryable().Single( g => g.Guid == room ).IsActive = false;
                        rockContext.SaveChanges();
                    }
                }
                else
                {
                    EditMembers( room, people.Take( 4 ), ( service, member ) =>
                    {
                        switch ( removal )
                        {
                            case "delete":
                                service.Delete( member );
                                break;
                            case "inactive":
                                member.GroupMemberStatus = GroupMemberStatus.Inactive;
                                break;
                            case "archive":
                                member.IsArchived = true;
                                break;
                            default:
                                member.GroupId = new GroupService( service.Context as RockContext ).GetId( otherRoom ).Value;
                                break;
                        }
                    } );
                }

                Assert.AreEqual( before, scene.WaitForPushes().Count, "a job's saves are not pushed" );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        [TestMethod]
        public void RemovalsAJobMakesBeginACopyAtMostOnceInFiveMinutes()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Emptied one by one" );
                var people = Enumerable.Range( 0, 2 ).Select( i => fixture.AddPerson( "OneByOne" + i ) ).ToList();
                people.ForEach( id => fixture.AddMember( room, id ) );
                var begun = 0;
                scene.Override.RunRequiredSync = () =>
                {
                    Interlocked.Increment( ref begun );
                    ChatPlatformConfigurationService.BeginSyncCopy( ChatPlatformConfigurationService.Read().TenantId, new ChatSyncCopy { SubmissionId = Guid.NewGuid() } );
                    using ( var rockContext = new RockContext() )
                    {
                        // As a copy that was applied leaves it.
                        ChatPlatformConfigurationService.Change( rockContext, stored => stored.SyncRequiredSince = null );
                    }
                };
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 50 );

                EditMembers( room, people.Take( 1 ), ( service, member ) => service.Delete( member ) );
                WaitUntil( () => Volatile.Read( ref begun ) == 1, "the first removal is copied at once" );

                EditMembers( room, people.Skip( 1 ), ( service, member ) => service.Delete( member ) );
                WaitUntil( () => ChatPlatformSyncHelper.ReadProgress().RequiredSince.HasValue, "the second is waited for" );
                Thread.Sleep( 1000 );
                Assert.AreEqual( 1, Volatile.Read( ref begun ), "but not yet copied" );

                var due = ChatPlatformConfigurationService.Read();
                Assert.AreEqual( TimeSpan.FromMinutes( 5 ), due.SyncDueAt - due.LastSyncCopy.BeganAt );

                // Somebody who changes a setting does not wait for the job's turn.
                using ( var rockContext = new RockContext() )
                {
                    ChatPlatformSyncHelper.RequireSync( rockContext );
                }

                WaitUntil( () => Volatile.Read( ref begun ) == 2, "a person's own change is copied at once" );
            }
        }

        [TestMethod]
        public void AGroupTypeSettingTheFullCopyCarriesRequiresOneAndAnyOtherDoesNot()
        {
            using ( var scene = new Scene() )
            {
                void Edit( Action<GroupType> edit )
                {
                    using ( ChatSyncProjectionFixture.InsideRequest() )
                    using ( var rockContext = new RockContext() )
                    {
                        edit( new GroupTypeService( rockContext ).Get( scene.Fixture.SharedGroupTypeId ) );
                        rockContext.SaveChanges();
                    }

                    scene.WaitForPushes();
                }

                Edit( type => type.Description = "Nothing chat shows" );
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );

                Edit( type => type.IsLeavingChatChannelAllowed = !type.IsLeavingChatChannelAllowed );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        [TestMethod]
        public void APersonIsSentWhetherOrNotRockThinksChatHasThemAndIsThereOnlyOnceChatTookThem()
        {
            using ( var scene = new Scene() )
            {
                var known = scene.Fixture.AddPerson( "Known" );
                var stranger = scene.Fixture.AddPerson( "Stranger" );
                EnrolInChat( scene.Fixture, known );

                bool Ensure( int personId )
                {
                    using ( var rockContext = new RockContext() )
                    {
                        return ChatPlatformSyncHelper.EnsurePersonAsync( new PersonService( rockContext ).Get( personId ), rockContext, TimeSpan.FromSeconds( 10 ) ).GetAwaiter().GetResult();
                    }
                }

                Assert.IsTrue( Ensure( known ) );
                Assert.IsNotNull( Row( scene.Platform.Pushes.Last().Json, "aliases", scene.Fixture.PrimaryAliasGuid( known ) ) );
                Assert.IsTrue( Ensure( known ) );
                Assert.AreEqual( 2, scene.Platform.Pushes.Count, "sent again, since only the platform knows whether it has them" );
                Assert.IsFalse( Ensure( stranger ), "somebody chat leaves out was not sent" );

                scene.Platform.PushStatus = HttpStatusCode.ServiceUnavailable;
                Assert.IsFalse( Ensure( known ), "nor was somebody the platform did not take" );
            }
        }

        [TestMethod]
        public void AChatAdministratorsAddOutsideARequestStillPushes()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var personId = fixture.AddPerson( "Administrator" );

                // Saved as a job or a workflow the job engine runs saves: with no request around it.
                using ( var rockContext = new RockContext() )
                {
                    AddMembers( rockContext, Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid(), personId );
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count, "a Chat Administrator changes what the person may do in every channel, so it is pushed from every path" );
                AssertIsAPush( pushes[0] );

                var alias = Row( pushes[0].Json, "aliases", fixture.PrimaryAliasGuid( personId ) );
                Assert.IsNotNull( alias, "the person's alias row is what carries the flag" );
                Assert.AreEqual( true, ( bool ) alias[ColumnIndex( "aliases", "is_chat_administrator" )] );
                Assert.AreEqual( 0, Rows( pushes[0].Json, "channels" ).Count, "the administrators group is never a channel" );
                Assert.AreEqual( 0, Rows( pushes[0].Json, "members" ).Count );
            }
        }

        #endregion Where a save came from

        #region Absence

        [TestMethod]
        public void RemovingAMemberByDeleteOrByStatusPushesEachPairAbsent()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Removal channel" );
                var adaId = fixture.AddPerson( "Ada" );
                var boId = fixture.AddPerson( "Bo" );
                fixture.AddMember( channel, adaId );
                fixture.AddMember( channel, boId );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupMemberService( rockContext );
                    var members = service.Queryable().Where( m => m.Group.Guid == channel ).ToList();

                    service.DeleteRange( members.Where( m => m.PersonId == adaId ).ToList() );
                    members.Single( m => m.PersonId == boId ).GroupMemberStatus = GroupMemberStatus.Inactive;

                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count );
                AssertIsAPush( pushes[0] );
                Assert.AreEqual( 0, Rows( pushes[0].Json, "members" ).Count, "neither membership is live" );
                CollectionAssert.AreEquivalent(
                    new[] { channel + " " + fixture.PrimaryAliasGuid( adaId ), channel + " " + fixture.PrimaryAliasGuid( boId ) },
                    Absent( pushes[0].Json, "members" ).Select( k => ( Guid ) k[0] + " " + ( Guid ) k[1] ).ToList(),
                    "a deleted membership and an inactive one are both named absent, since the platform stamps only what a push names" );
            }
        }

        [TestMethod]
        public void ArchivingAChannelPushesItsFormerMembersAbsentAndKeepsItsRow()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Archived channel" );
                var adaId = fixture.AddPerson( "Ada" );
                var boId = fixture.AddPerson( "Bo" );
                fixture.AddMember( channel, adaId );
                fixture.AddMember( channel, boId );
                fixture.MarkChannelDirectly( channel );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == channel ).IsArchived = true;
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count );
                AssertIsAPush( pushes[0] );

                // An archived channel goes quiet rather than away, so its conversation survives an
                // unarchive; the platform refuses a key both carried and absent.
                CollectionAssert.AreEquivalent( new[] { channel }, Keys( pushes[0].Json, "channels" ),
                    "an archived channel keeps its row" );
                Assert.AreEqual( 0, Absent( pushes[0].Json, "channels" ).Count );
                CollectionAssert.AreEquivalent(
                    new[] { fixture.PrimaryAliasGuid( adaId ), fixture.PrimaryAliasGuid( boId ) },
                    Absent( pushes[0].Json, "members" ).Where( k => ( Guid ) k[0] == channel ).Select( k => ( Guid ) k[1] ).ToList(),
                    "and every one of its members is named absent" );
            }
        }

        [TestMethod]
        public void RenamingAChatGroupPushesItsChannelRowAndNoMemberships()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Before the rename" );
                fixture.AddMember( channel, fixture.AddPerson( "Ada" ) );
                fixture.AddMember( channel, fixture.AddPerson( "Bo" ) );
                fixture.MarkChannelDirectly( channel );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == channel ).Name = "After the rename";
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count );
                AssertIsAPush( pushes[0] );

                // A group of thousands would otherwise push every member on a rename, past the
                // push's row ceiling, and wait for the full sync to show the new name.
                CollectionAssert.AreEquivalent( new[] { channel }, Keys( pushes[0].Json, "channels" ), "the renamed channel's row" );
                Assert.AreEqual( "After the rename", ( string ) Row( pushes[0].Json, "channels", channel )[ColumnIndex( "channels", "name" )] );
                Assert.AreEqual( 0, Rows( pushes[0].Json, "members" ).Count, "a rename cannot change who is in the channel, so no membership is read" );
                Assert.AreEqual( 0, Rows( pushes[0].Json, "aliases" ).Count, "and no member's alias with it" );
                Assert.AreEqual( 0, Absent( pushes[0].Json, "members" ).Count, "and no member is named absent" );
                Assert.AreEqual( 0, Absent( pushes[0].Json, "channels" ).Count );
            }
        }

        [TestMethod]
        public void TurningChatOnForAGroupPushesItsMembers()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Chat turned on", group => group.IsChatEnabledOverride = false );
                var adaId = fixture.AddPerson( "Ada" );
                var boId = fixture.AddPerson( "Bo" );
                fixture.AddMember( channel, adaId );
                fixture.AddMember( channel, boId );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == channel ).IsChatEnabledOverride = true;
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count );
                AssertIsAPush( pushes[0] );
                CollectionAssert.AreEquivalent( new[] { channel }, Keys( pushes[0].Json, "channels" ), "the group is a channel now" );
                CollectionAssert.AreEquivalent(
                    new[] { fixture.PrimaryAliasGuid( adaId ), fixture.PrimaryAliasGuid( boId ) },
                    Rows( pushes[0].Json, "members" ).Where( r => ( Guid ) r[0] == channel ).Select( r => ( Guid ) r[1] ).ToList(),
                    "and every one of its members is in it, which no membership save told the platform" );
            }
        }

        [TestMethod]
        public void DeletingAChannelPushesItUnderAbsentChannels()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Deleted channel" );
                fixture.MarkChannelDirectly( channel );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupService( rockContext );
                    Assert.IsTrue( service.Delete( service.Queryable().Single( g => g.Guid == channel ) ), "the fixture's group can be deleted" );
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count );
                AssertIsAPush( pushes[0] );
                Assert.AreEqual( 0, Rows( pushes[0].Json, "channels" ).Count );
                CollectionAssert.AreEquivalent( new[] { channel }, Absent( pushes[0].Json, "channels" ).Select( k => ( Guid ) k ).ToList(),
                    "a deleted group is named absent by the guid its save recorded while it still had one" );
            }
        }

        [TestMethod]
        public void DeletingAConversationOutsideARequestIsPushedAndDeletingARoomIsNot()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var conversation = fixture.AddChannel( fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Deleted by a job" );
                fixture.MarkChannelDirectly( conversation );
                fixture.MarkChannelDirectly( room );

                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupService( rockContext );
                    foreach ( var group in service.Queryable().Where( g => g.Guid == conversation || g.Guid == room ).ToList() )
                    {
                        Assert.IsTrue( service.Delete( group ), "the fixture's group can be deleted" );
                    }

                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count );
                CollectionAssert.AreEquivalent( new[] { conversation }, Absent( pushes[0].Json, "channels" ).Select( k => ( Guid ) k ).ToList(),
                    "nobody may read a deleted conversation until the next full sync, while a room is left to it" );
            }
        }

        #endregion Absence

        #region Awaited

        [TestMethod]
        public void AnAwaitedPushThePlatformDoesNotAnswerIsPendingWithinTheBudget()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.PushDelay = TimeSpan.FromSeconds( 5 );

                var (outcome, elapsed) = SaveAndFlush( scene );

                Assert.AreEqual( ChatPlatformSyncHelper.PushOutcome.Pending, outcome,
                    "a platform that has not answered is not an applied change" );
                Assert.IsTrue( elapsed < ChatPlatformSyncHelper.AwaitedPushBudget + TimeSpan.FromMilliseconds( 200 ),
                    $"a person waiting on a chat action is answered inside the budget, not when the platform gets round to it; took {elapsed.TotalMilliseconds:F0} ms" );
            }
        }

        [TestMethod]
        public void AnAwaitedPushThePlatformRefusesIsPendingAtOnce()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.PushStatus = HttpStatusCode.InternalServerError;

                var (outcome, elapsed) = SaveAndFlush( scene );

                Assert.AreEqual( ChatPlatformSyncHelper.PushOutcome.Pending, outcome, "a refused push is not yet in chat" );
                Assert.IsTrue( elapsed < TimeSpan.FromSeconds( 1 ),
                    $"a refusal is known the moment it arrives, so nothing waits out the budget; took {elapsed.TotalMilliseconds:F0} ms" );
                Assert.AreEqual( 1, scene.Platform.Pushes.Count, "and it is not sent again at once: it is owed, and waits before each resend" );
            }
        }

        [TestMethod]
        [DataRow( "sync.bad_payload" )]
        [DataRow( "sync.bad_header" )]
        public void AnAwaitedPushWhoseRowsThePlatformRefusesIsPendingThoughItIsNotSentAgain( string code )
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.PushStatus = HttpStatusCode.BadRequest;
                scene.Platform.PushCode = code;

                var (outcome, _) = SaveAndFlush( scene );

                Assert.AreEqual( ChatPlatformSyncHelper.PushOutcome.Pending, outcome, "chat has not taken it, so nobody may be told it is done" );
            }
        }

        [TestMethod]
        public void AnAwaitedPushThePlatformTakesIsApplied()
        {
            using ( var scene = new Scene() )
            {
                var (outcome, _) = SaveAndFlush( scene );

                Assert.AreEqual( ChatPlatformSyncHelper.PushOutcome.Applied, outcome );
                Assert.AreEqual( 1, scene.Platform.Pushes.Count, "the awaited push is the save's own push, not a second one" );
                AssertIsAPush( scene.Platform.Pushes[0] );
            }
        }

        #endregion Awaited

        #region Everything a change touched

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void AnAdministratorsMembershipMovedToSomeoneElseNamesBothPeople( bool isInRequest )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var formerId = fixture.AddPerson( "Former" );
                var nextId = fixture.AddPerson( "Next" );
                EnrolInChat( fixture, formerId );
                var administrators = Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid();
                fixture.AddMember( administrators, formerId );
                var before = scene.WaitForPushes().Count;

                using ( isInRequest ? ChatSyncProjectionFixture.InsideRequest() : null )
                using ( var rockContext = new RockContext() )
                {
                    new GroupMemberService( rockContext ).Queryable()
                        .Single( m => m.Group.Guid == administrators && m.PersonId == formerId )
                        .PersonId = nextId;
                    rockContext.SaveChanges();
                }

                var push = scene.WaitForPushes().Skip( before ).Single();
                var flag = ColumnIndex( "aliases", "is_chat_administrator" );
                Assert.AreEqual( true, ( bool ) Row( push.Json, "aliases", fixture.PrimaryAliasGuid( nextId ) )[flag], "the new administrator" );

                var former = Row( push.Json, "aliases", fixture.PrimaryAliasGuid( formerId ) );
                Assert.IsNotNull( former, "the one who no longer is must be named, or chat keeps their powers until the full sync" );
                Assert.AreEqual( false, ( bool ) former[flag] );
            }
        }

        [TestMethod]
        public void AGroupMovedToATypeWithoutChatNamesItsMembersAbsentAtOnce()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Moved room" );
                var memberId = fixture.AddPerson( "Member" );
                fixture.AddMember( room, memberId );
                fixture.MarkChannelDirectly( room );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var generalTypeId = GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_GENERAL.AsGuid() ).Value;
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == room ).GroupTypeId = generalTypeId;
                    rockContext.SaveChanges();
                }

                AssertNamesAbsent( scene.WaitForPushes(), room, fixture.PrimaryAliasGuid( memberId ) );
            }
        }

        [TestMethod]
        [DataRow( "for all groups" )]
        [DataRow( "altogether" )]
        public void TurningChatOffOnTheGroupTypeClosesItsRoomsAtOnceAndTurningItOnOpensThem( string which )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Room of the type" );
                var memberId = fixture.AddPerson( "Member" );
                fixture.AddMember( room, memberId );
                fixture.MarkChannelDirectly( room );
                var alias = fixture.PrimaryAliasGuid( memberId );

                SwitchType( fixture, which, false );
                AssertNamesAbsent( scene.WaitForPushes(), room, alias );

                SwitchType( fixture, which, true );
                var on = scene.WaitForPushes().Last();
                Assert.IsTrue( Rows( on.Json, "members" ).Any( r => ( Guid ) r[0] == room && ( Guid ) r[1] == alias ), "the member is back as soon as chat is" );
            }
        }

        [TestMethod]
        [DataRow( 0 )]
        [DataRow( 90 )]
        public void AReactivatedGroupsMembersAreBackAtOnce( int daysInactive )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Reactivated room" );
                var memberId = fixture.AddPerson( "Member" );
                fixture.AddMember( room, memberId );
                fixture.MarkChannelDirectly( room );

                SetGroupActive( room, false );

                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand(
                        "UPDATE [Group] SET [InactiveDateTime] = DATEADD( day, -@p1, [InactiveDateTime] ) WHERE [Guid] = @p0;"
                        + "UPDATE [GM] SET [InactiveDateTime] = DATEADD( day, -@p1, [GM].[InactiveDateTime] ) FROM [GroupMember] [GM] INNER JOIN [Group] [G] ON [G].[Id] = [GM].[GroupId] WHERE [G].[Guid] = @p0;",
                        room,
                        daysInactive );
                }

                SetGroupActive( room, true );

                var alias = fixture.PrimaryAliasGuid( memberId );
                WaitUntil( () => scene.Platform.Pushes.Any( p => Rows( p.Json, "members" ).Any( r => ( Guid ) r[0] == room && ( Guid ) r[1] == alias ) ),
                    "Rock makes the members active after the group's own save, so chat must be told once they are" );
            }
        }

        [TestMethod]
        [DataRow( "a member is added" )]
        [DataRow( "a member is edited" )]
        [DataRow( "the room is renamed" )]
        public void TheFirstPushOfARoomCarriesEverybodyInItAndTheNextOnlyItsOwnChange( string change )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                SwitchType( fixture, "for all groups", false );
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Hikers" );
                var people = new[] { "Ann", "Ben", "Cara" }.Select( fixture.AddPerson ).ToList();
                people.ForEach( id => fixture.AddMember( room, id ) );

                SwitchType( fixture, "for all groups", true );
                Assert.AreEqual( 0, scene.WaitForPushes().Count, "a group that was never a room waits for its first change or the full sync" );

                ChangeOne( fixture, room, people, change );

                var first = scene.WaitForPushes();
                CollectionAssert.AreEquivalent( people.Select( fixture.PrimaryAliasGuid ).ToList(), MemberAliases( first, room ),
                    "a room is never in chat with only some of its people" );

                var tedId = fixture.AddPerson( "Ted" );
                AddInRequest( room, tedId );
                CollectionAssert.AreEquivalent( new[] { fixture.PrimaryAliasGuid( tedId ) }, MemberAliases( scene.WaitForPushes().Skip( first.Count ).ToList(), room ),
                    "a room chat holds is told of the one change alone" );
            }
        }

        [TestMethod]
        public void AChangeInAGroupThatIsNotARoomSendsNoneOfItsPeople()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var group = fixture.AddChannel( fixture.SharedGroupTypeId, "Kept out of chat", g => g.IsChatEnabledOverride = false );
                fixture.AddMember( group, fixture.AddPerson( "Ann" ) );

                AddInRequest( group, fixture.AddPerson( "Ted" ) );

                Assert.AreEqual( 0, MemberAliases( scene.WaitForPushes(), group ).Count );
                Assert.IsNull( fixture.ChannelMark( group ) );
            }
        }

        [TestMethod]
        public void ALargeRoomIsWholeInItsFirstPushInPartsOfNoMoreThanTheCeiling()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Large new room" );
                var templateId = fixture.AddPerson( "Template" );
                fixture.AddMember( room, templateId );
                var members = ChatPlatformSyncHelper.PushRowCeiling / 2;
                fixture.SeedMembersDirectly( room, templateId, members - 1 );

                AddInRequest( room, fixture.AddPerson( "Ted" ) );

                var pushes = scene.WaitForPushes();
                Assert.AreEqual( members + 1, MemberAliases( pushes, room ).Count );
                AssertWithinCeiling( pushes );
            }
        }

        [TestMethod]
        public void APersonChatRefusesDoesNotKeepTheRestOfANewRoomBack()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "New mixed room" );
                var people = new[] { "Ann", "Ben", "Cara" }.Select( fixture.AddPerson ).ToList();
                people.ForEach( id => fixture.AddMember( room, id ) );
                var refused = fixture.PrimaryAliasGuid( people[1] );
                scene.Platform.RefusedGuid = refused;

                people.Add( fixture.AddPerson( "Ted" ) );
                AddInRequest( room, people.Last() );

                scene.WaitForPushes();
                CollectionAssert.AreEquivalent( people.Select( fixture.PrimaryAliasGuid ).Where( a => a != refused ).ToList(), MemberAliases( scene.Platform.Taken, room ) );
            }
        }

        [TestMethod]
        public void APersonChatRefusesKeepsNothingElseBackWhenARoomItHoldsIsSentWhole()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Known mixed room" );
                var people = new[] { "Ann", "Ben", "Cara", "Dan" }.Select( fixture.AddPerson ).ToList();
                people.ForEach( id => fixture.AddMember( room, id ) );
                fixture.MarkChannelDirectly( room );
                var refused = fixture.PrimaryAliasGuid( people[1] );
                scene.Platform.RefusedGuid = refused;

                // One save that names the whole room, for its chat setting, and takes Dan out of it.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var danId = people[3];
                    var service = new GroupMemberService( rockContext );
                    service.DeleteRange( service.Queryable().Where( m => m.Group.Guid == room && m.PersonId == danId ).ToList() );
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == room ).IsChatEnabledOverride = true;
                    rockContext.SaveChanges();
                }

                scene.WaitForPushes();
                CollectionAssert.AreEquivalent( new[] { people[0], people[2] }.Select( fixture.PrimaryAliasGuid ).ToList(), MemberAliases( scene.Platform.Taken, room ) );
                Assert.IsTrue( scene.Platform.Taken.SelectMany( p => Absent( p.Json, "members" ) ).Any( k => ( Guid ) k[1] == fixture.PrimaryAliasGuid( people[3] ) ),
                    "the person taken out goes on reading the room if their removal is refused with somebody else's row" );
                Assert.AreEqual( 1, scene.Override.Warnings.Count, "the refused row is named once" );
            }
        }

        private static void ChangeOne( ChatSyncProjectionFixture fixture, Guid room, List<int> people, string change )
        {
            if ( change == "a member is added" )
            {
                people.Add( fixture.AddPerson( "Dan" ) );
                AddInRequest( room, people.Last() );
                return;
            }

            var guideRoleId = fixture.AddRole( fixture.SharedGroupTypeId, "Guide", isLeader: true );
            var annId = people.First();

            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                if ( change == "a member is edited" )
                {
                    new GroupMemberService( rockContext ).Queryable().Single( m => m.Group.Guid == room && m.PersonId == annId ).GroupRoleId = guideRoleId;
                }
                else
                {
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == room ).Name = "Sunday hikers";
                }

                rockContext.SaveChanges();
            }
        }

        [TestMethod]
        public void ALargeGroupReactivatedIsSentWholeInPartsOfNoMoreThanTheCeiling()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Large room" );
                var templateId = fixture.AddPerson( "Template" );
                fixture.AddMember( room, templateId );
                // With the first member, one row more than a push carries: each is a membership and an
                // alias, and the room is one more. Rock checks each member before it makes them
                // active again, which is nearly all the time this takes.
                var members = ChatPlatformSyncHelper.PushRowCeiling / 2;
                fixture.SeedMembersDirectly( room, templateId, members - 1 );
                fixture.MarkChannelDirectly( room );

                SetGroupActive( room, false );
                scene.WaitForPushes();
                SetGroupActive( room, true );

                WaitUntil( () => MemberAliases( scene.Platform.Pushes, room ).Count == members, "every member is back without waiting for the full sync", 300 );

                AssertWithinCeiling( scene.Platform.Pushes );
            }
        }

        #endregion Everything a change touched

        #region Owed

        [TestMethod]
        public void AChangeThePlatformCouldNotTakeIsReadAgainAndResentUntilItIsTaken()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Owed room" );
                var adaId = fixture.AddPerson( "Ada" );
                fixture.AddMember( room, adaId );
                scene.Platform.PushStatus = HttpStatusCode.ServiceUnavailable;
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupMemberService( rockContext );
                    service.DeleteRange( service.Queryable().Where( m => m.Group.Guid == room && m.PersonId == adaId ).ToList() );
                    rockContext.SaveChanges();

                    Assert.AreEqual( ChatPlatformSyncHelper.PushOutcome.Pending, ChatPlatformSyncHelper.FlushAsync( rockContext ).GetAwaiter().GetResult() );
                }

                WaitUntil( () => scene.Platform.Pushes.Count >= 2, "a change that did not land is sent again" );

                var refused = scene.Platform.Pushes.Count;
                scene.Platform.PushStatus = HttpStatusCode.OK;
                WaitUntil( () => scene.Platform.Pushes.Count > refused, "and again, until the platform takes it" );

                AssertNamesAbsent( scene.Platform.Pushes, room, fixture.PrimaryAliasGuid( adaId ) );
                Assert.AreNotEqual( scene.Platform.Pushes.First().ReadAt, scene.Platform.Pushes.Last().ReadAt,
                    "each resend is read afresh, so it can never put back what changed since" );
            }
        }

        /// <summary>
        /// Something in between can answer 200 in the platform's place, a maintenance page say. The
        /// platform holds nothing of the change then.
        /// </summary>
        [TestMethod]
        [DataRow( "<html>Back soon</html>" )]
        [DataRow( "{\"status\":\"maintenance\"}" )]
        public void AChangeAnsweredByAnythingButThePlatformIsSentAgain( string answer )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Unanswered room" );
                scene.Override.WaitForPushes( PushWait );
                scene.Platform.AnswerInItsPlace = answer;
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    new GroupService( rockContext ).Get( room ).Name = "Renamed room";
                    rockContext.SaveChanges();

                    Assert.AreEqual( ChatPlatformSyncHelper.PushOutcome.Pending, ChatPlatformSyncHelper.FlushAsync( rockContext ).GetAwaiter().GetResult() );
                }

                scene.Platform.AnswerInItsPlace = null;
                WaitUntil( () => scene.Platform.Taken.Any( p => p.Json.ToString().Contains( "Renamed room" ) ), "the new name reaches the platform" );
            }
        }

        [TestMethod]
        [DataRow( false, DisplayName = "from another room" )]
        [DataRow( true, DisplayName = "from the same room" )]
        public void ARemovalOwedDoesNotWaitForALargerChangeChatCannotTake( bool isSameRoom )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var large = fixture.AddChannel( fixture.SharedGroupTypeId, "Large owed room" );
                var small = fixture.AddChannel( fixture.SharedGroupTypeId, "Small owed room" );
                var room = isSameRoom ? large : small;
                var adaId = fixture.AddPerson( "Ada" );
                fixture.AddMember( large, adaId );
                fixture.AddMember( small, adaId );
                fixture.SeedMembersDirectly( large, adaId, 150 );
                fixture.MarkChannelDirectly( large );
                fixture.MarkChannelDirectly( small );
                scene.Platform.PushStatus = HttpStatusCode.ServiceUnavailable;
                scene.Override.ResendDelay = TimeSpan.FromSeconds( 2 );

                // Both are owed before anything is sent again: the large change first, as it was made.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == large ).IsChatEnabledOverride = true;
                    rockContext.SaveChanges();
                }

                using ( ChatSyncProjectionFixture.InsideRequest() )
                {
                    ChatBanRemovalTests.DeleteThroughRock( room, adaId );
                }

                scene.WaitForPushes();
                scene.Platform.MostMembers = 100;
                scene.Platform.PushStatus = HttpStatusCode.OK;

                var ada = fixture.PrimaryAliasGuid( adaId );
                WaitUntil( () => scene.Platform.Taken.ToList().Any( p => Absent( p.Json, "members" ).Any( k => ( Guid ) k[0] == room && ( Guid ) k[1] == ada ) ),
                    "the person removed goes on reading the room for as long as chat cannot take the large change" );
                Assert.AreEqual( 0, MemberAliases( scene.Platform.Taken.ToList(), large ).Count );

                // Nothing owed is dropped with what was taken.
                scene.Platform.MostMembers = int.MaxValue;
                WaitUntil( () => MemberAliases( scene.Platform.Taken.ToList(), large ).Count >= 150, "the large change lands once chat can take it", 60 );
            }
        }

        [TestMethod]
        public void ARemovalKeepsItsPlaceBeforeALargeChangeWhenBothFailedMoreThanOnce()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var slow = AddKnownRoom( fixture, "Slow owed room", 80, out _ );
                var busy = AddKnownRoom( fixture, "Busy owed room", 99, out var people );
                scene.Platform.PushStatus = HttpStatusCode.ServiceUnavailable;
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 500 );

                // Sent together the three removals hold more keys than the room beside them; alone,
                // each holds fewer.
                TurnChatOnInRequest( slow );
                RemoveInRequest( busy, people.Take( 1 ) );
                RemoveInRequest( busy, people.Skip( 1 ).Take( 49 ) );
                RemoveInRequest( busy, people.Skip( 50 ) );

                var first = scene.WaitForPushes().Count;
                WaitUntil( () => scene.Platform.Pushes.Count >= first + 3, "what is owed is sent again and fails again" );
                scene.Platform.MostMembers = 50;
                scene.Platform.PushStatus = HttpStatusCode.OK;

                var ada = fixture.PrimaryAliasGuid( people[0] );
                WaitUntil( () => scene.Platform.Taken.ToList().Any( p => Absent( p.Json, "members" ).Any( k => ( Guid ) k[1] == ada ) ),
                    "the person removed goes on reading the room for as long as chat cannot take the other one" );
                Assert.AreEqual( 0, MemberAliases( scene.Platform.Taken.ToList(), slow ).Count );
            }
        }

        [TestMethod]
        public void AChangeChatCannotTakeKeepsNoLargerOneBackAndAChatOutOfReachIsAskedOnce()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var slow = AddKnownRoom( fixture, "Slow smaller room", 110, out _ );
                var left = AddKnownRoom( fixture, "Room many left", 130, out var people );
                scene.Platform.PushStatus = HttpStatusCode.ServiceUnavailable;
                scene.Override.ResendDelay = TimeSpan.FromSeconds( 2 );

                TurnChatOnInRequest( slow );
                RemoveInRequest( left, people );

                var first = scene.WaitForPushes().Count;
                WaitUntil( () => scene.Platform.Pushes.Count > first, "what is owed is sent again" );
                Thread.Sleep( 1000 );
                Assert.AreEqual( first + 1, scene.Platform.Pushes.Count, "while nothing answers, the second change is not tried after the first" );

                scene.Platform.MostMembers = 100;
                scene.Platform.PushStatus = HttpStatusCode.OK;

                WaitUntil( () => scene.Platform.Taken.ToList().SelectMany( p => Absent( p.Json, "members" ) ).Count() == people.Count,
                    "the people removed go on reading their room for as long as chat cannot take the smaller change", 60 );
                Assert.AreEqual( 0, MemberAliases( scene.Platform.Taken.ToList(), slow ).Count );

                var sent = scene.Platform.Pushes.Count;
                WaitUntil( () => scene.Platform.Pushes.Count > sent, "chat answers again, so what is left waits no longer than a first failure does", 5 );
            }
        }

        [TestMethod]
        public void SmallChangesOwedAreSentTogether()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Busy owed room" );
                fixture.MarkChannelDirectly( room );
                var people = new[] { "Ann", "Ben", "Cara", "Dan", "Eve" }.Select( fixture.AddPerson ).ToArray();
                scene.Platform.PushStatus = HttpStatusCode.ServiceUnavailable;
                scene.Override.ResendDelay = TimeSpan.FromSeconds( 2 );
                people.ToList().ForEach( id => AddInRequest( room, id ) );

                scene.WaitForPushes();
                scene.Platform.PushStatus = HttpStatusCode.OK;

                WaitUntil( () => MemberAliases( scene.Platform.Taken.ToList(), room ).Count == people.Length, "every change owed is sent" );
                Assert.AreEqual( 1, scene.Platform.Taken.Count, "in one push, so an outage never ends in a push for each save made during it" );
            }
        }

        [TestMethod]
        public void OneRowThePlatformRefusesIsLeftOutAndEverythingBesideItLands()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Mixed room" );
                var people = new[] { "Ada", "Bo", "Cy", "Dee", "Eve" }.Select( fixture.AddPerson ).ToArray();
                var refused = fixture.PrimaryAliasGuid( people[2] );
                scene.Platform.RefusedGuid = refused;
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    AddMembers( rockContext, room, people );
                    rockContext.SaveChanges();
                }

                scene.WaitForPushes();
                var taken = MemberAliases( scene.Platform.Taken, room );
                CollectionAssert.AreEquivalent( people.Select( fixture.PrimaryAliasGuid ).Where( a => a != refused ).ToList(), taken );
                Assert.AreEqual( 1, scene.Override.Warnings.Count, "the refused row is named once" );

                var sent = scene.Platform.Pushes.Count;
                Thread.Sleep( 1000 );
                Assert.AreEqual( sent, scene.Platform.Pushes.Count, "and is not sent again as it stands, since the platform would refuse it again" );
            }
        }

        [TestMethod]
        public void RowsThePlatformHoldsANewerReadingOfAreCountedInAWarningAndNotSentAgain()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Late room" );
                scene.Platform.PassedOver = 2;
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );

                AddInRequest( room, fixture.AddPerson( "Ada" ) );

                scene.WaitForPushes();
                Thread.Sleep( 1000 );
                Assert.AreEqual( 1, scene.Platform.Pushes.Count );
                StringAssert.Contains( scene.Override.Warnings.Single(), "2 aliases, 2 channels, 2 members" );
                Assert.IsFalse( scene.Override.Warnings.Single().Contains( "Ada" ), "counts, and never a name" );
            }
        }

        [TestMethod]
        [DataRow( "sync.bad_header" )]
        [DataRow( "sync.stale_read" )]
        public void APushRefusedWhateverItsRowsIsNeitherSplitNorSentAgain( string code )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Unreadable room" );
                scene.Platform.PushStatus = HttpStatusCode.BadRequest;
                scene.Platform.PushCode = code;
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );

                AddInRequest( room, new[] { "Ada", "Bo", "Cy" }.Select( fixture.AddPerson ).ToArray() );

                scene.WaitForPushes();
                Thread.Sleep( 1000 );
                Assert.AreEqual( 1, scene.Platform.Pushes.Count );
                Assert.AreEqual( 1, scene.Override.Warnings.Count );
            }
        }

        [TestMethod]
        [DataRow( HttpStatusCode.BadRequest, DisplayName = "a 400" )]
        [DataRow( ( HttpStatusCode ) 422, DisplayName = "a 422" )]
        public void ARefusalThatIsNotChatsOwnIsOneRequestAndSentAgain( HttpStatusCode status )
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = AddKnownRoom( fixture, "Room behind a gateway", 40, out var people );
                scene.Platform.PushStatus = status;
                scene.Platform.PushCode = null;
                scene.Override.ResendDelay = TimeSpan.FromSeconds( 3 );

                TurnChatOnInRequest( room );

                Assert.AreEqual( 1, scene.WaitForPushes().Count, "no row was refused, so there is none to look for" );
                Assert.AreEqual( 0, scene.Override.Warnings.Count, "and nobody's rows are to blame" );

                scene.Platform.PushStatus = HttpStatusCode.OK;
                WaitUntil( () => MemberAliases( scene.Platform.Taken.ToList(), room ).Count == people.Count, "the change is owed until chat itself answers" );
            }
        }

        [TestMethod]
        public void ARowTheDatabaseRefusesIsLookedForAsOneTheSyncRefusesIs()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = AddKnownRoom( fixture, "Room the database refuses", 3, out var people );
                scene.Platform.PushStatus = HttpStatusCode.BadRequest;
                scene.Platform.PushCode = "value too long for type character varying(100)";
                scene.Platform.PushSqlState = "22001";
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );

                TurnChatOnInRequest( room );

                var sent = scene.WaitForPushes().Count;
                Assert.AreEqual( people.Count + 1, scene.Override.Warnings.Count, "the room and each person in it is named once" );

                Thread.Sleep( 1000 );
                Assert.AreEqual( sent, scene.Platform.Pushes.Count, "nothing refused is sent again as it stands" );
            }
        }

        [TestMethod]
        public void ManyRefusalsInARowLoseNothingChatWouldHaveTaken()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var room = AddKnownRoom( fixture, "Refused at first", 2001, out var people );
                var removedId = people.Last();

                // The room and everybody in it are 2,002 keys, so each half is still too many for one
                // push, and chat refuses the whole of the first before the second is sent.
                scene.Platform.RefusedPushes = 45;

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupMemberService( rockContext );
                    service.DeleteRange( service.Queryable().Where( m => m.Group.Guid == room && m.PersonId == removedId ).ToList() );
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == room ).IsChatEnabledOverride = true;
                    rockContext.SaveChanges();
                }

                scene.WaitForPushes();
                var taken = MemberAliases( scene.Platform.Taken, room ).Count + scene.Platform.Taken.SelectMany( p => Absent( p.Json, "members" ) ).Count();
                var refusedAlone = scene.Override.Warnings.Count( w => w.Contains( " person " ) );
                Assert.AreEqual( people.Count, taken + refusedAlone, "whoever chat did not refuse by themselves has landed, the person removed among them" );
            }
        }

        [TestMethod]
        public void ARemovalSentWithARoomChatRefusesStillLands()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var refused = AddKnownRoom( fixture, "Room chat refuses", 90, out _ );
                var other = AddKnownRoom( fixture, "Room Ann left", 2, out var people );
                var ann = fixture.PrimaryAliasGuid( people[0] );
                scene.Platform.PushStatus = HttpStatusCode.ServiceUnavailable;
                scene.Override.ResendDelay = TimeSpan.FromSeconds( 2 );

                TurnChatOnInRequest( refused );
                RemoveInRequest( other, people.Take( 1 ) );

                // Owed together, the two are few enough keys for one push.
                scene.WaitForPushes();
                scene.Platform.RefusedGuid = refused;
                scene.Platform.PushStatus = HttpStatusCode.OK;

                WaitUntil( () => scene.Platform.Taken.ToList().SelectMany( p => Absent( p.Json, "members" ) ).Any( k => ( Guid ) k[1] == ann ),
                    "a person removed goes on reading their room because chat refused another one", 60 );
            }
        }

        /// <summary>
        /// A room chat already knows, with this many people in it.
        /// </summary>
        private static Guid AddKnownRoom( ChatSyncProjectionFixture fixture, string name, int members, out List<int> personIds )
        {
            var room = fixture.AddChannel( fixture.SharedGroupTypeId, name );
            var firstId = fixture.AddPerson( "Ada" );
            fixture.AddMember( room, firstId );
            fixture.SeedMembersDirectly( room, firstId, members - 1 );
            fixture.MarkChannelDirectly( room );

            using ( var rockContext = new RockContext() )
            {
                personIds = new GroupMemberService( rockContext ).Queryable().Where( m => m.Group.Guid == room ).Select( m => m.PersonId ).OrderBy( id => id ).ToList();
            }

            return room;
        }

        /// <summary>
        /// Saves a room's chat setting, which sends everybody in it.
        /// </summary>
        private static void TurnChatOnInRequest( Guid room )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                new GroupService( rockContext ).Queryable().Single( g => g.Guid == room ).IsChatEnabledOverride = true;
                rockContext.SaveChanges();
            }
        }

        private static void RemoveInRequest( Guid room, IEnumerable<int> personIds )
        {
            var ids = personIds.ToList();

            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var service = new GroupMemberService( rockContext );
                service.DeleteRange( service.Queryable().Where( m => m.Group.Guid == room && ids.Contains( m.PersonId ) ).ToList() );
                rockContext.SaveChanges();
            }
        }

        private static void AddInRequest( Guid room, params int[] personIds )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                AddMembers( rockContext, room, personIds );
                rockContext.SaveChanges();
            }
        }

        #endregion Owed

        #region Ceiling

        [TestMethod]
        public void APushPastTheRowCeilingIsSentInParts()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Bulk channel" );
                var templateId = fixture.AddPerson( "Template" );
                fixture.AddMember( channel, templateId );

                // Each member is a membership row and an alias row, and the channel is one more, so
                // this many members is one row past the ceiling. Written past the hooks, as a bulk
                // import would, so only the group's own save below reaches the immediate sync.
                var members = ChatPlatformSyncHelper.PushRowCeiling / 2;
                fixture.SeedMembersDirectly( channel, templateId, members - 1 );

                var scope = new ChatPlatformSyncHelper.ImmediateChanges();
                scope.GroupGuids.Add( channel );
                Assert.AreEqual( ChatPlatformSyncHelper.PushRowCeiling + 1, fixture.ProjectChanges( scope ).RowCount,
                    "the group's save projects one row more than the ceiling" );

                // A save that turns chat on for the group, which could change who is in it, so the
                // push reads the whole membership; a rename alone reads only the channel row.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    new GroupService( rockContext ).Queryable().Single( g => g.Guid == channel ).IsChatEnabledOverride = true;
                    rockContext.SaveChanges();
                }

                var pushes = scene.WaitForPushes();
                Assert.AreEqual( members, MemberAliases( pushes, channel ).Count, "every member reaches chat at once" );
                AssertWithinCeiling( pushes );
                Assert.AreEqual( 0, scene.Override.Warnings.Count );
            }
        }

        #endregion Ceiling

        #region Paths past the hooks

        [TestMethod]
        public void APersonMergeThroughTheBlocksPathPushesTheMergedAwayAliasesUnderTheSurvivor()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var survivorChannel = fixture.AddChannel( fixture.SharedGroupTypeId, "Survivor channel" );
                var loserChannel = fixture.AddChannel( fixture.SharedGroupTypeId, "Merged away channel" );
                var survivorId = fixture.AddPerson( "Survivor" );
                var loserId = fixture.AddPerson( "Merged" );
                fixture.AddMember( survivorChannel, survivorId );
                fixture.AddMember( loserChannel, loserId );

                var survivorAlias = fixture.PrimaryAliasGuid( survivorId );
                var loserAlias = fixture.PrimaryAliasGuid( loserId );

                // The statement the Person Merge block runs inside its transaction, and the one call
                // it makes after, because the procedure moves aliases and memberships where no save
                // hook sees them.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransaction( () =>
                    {
                        rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", loserId, survivorId );
                        ChatPlatformSyncHelper.RecordPersonChange( rockContext, survivorId );
                    } );
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count, "the merge pushes once, after it commits" );
                AssertIsAPush( pushes[0] );

                var mergedAway = Row( pushes[0].Json, "aliases", loserAlias );
                Assert.IsNotNull( mergedAway, "the merged-away alias is pushed, so a client holding it resolves to the survivor" );
                Assert.AreEqual( survivorAlias, ( Guid ) mergedAway[ColumnIndex( "aliases", "primary_person_alias_guid" )],
                    "and it now names the survivor as its person" );
                Assert.IsTrue(
                    Rows( pushes[0].Json, "members" ).Any( r => ( Guid ) r[0] == loserChannel && ( Guid ) r[1] == survivorAlias ),
                    "the membership the merge moved to the survivor is pushed under the survivor's alias" );
            }
        }

        [TestMethod]
        public void TheAddPersonToGroupWorkflowActionOnTheBanListPushesTheBanFromOutsideARequest()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var personId = fixture.AddPerson( "Workflow" );
                var banListGuid = Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid();

                // Run as the job engine runs a workflow: with no request around it.
                RunAddPersonToGroup( fixture, banListGuid, personId );

                using ( var rockContext = new RockContext() )
                {
                    Assert.IsTrue(
                        new GroupMemberService( rockContext ).Queryable().Any( m => m.Group.Guid == banListGuid && m.PersonId == personId ),
                        "the workflow put the person on the ban list" );
                }

                var pushes = scene.WaitForPushes();

                Assert.AreEqual( 1, pushes.Count, "a ban a workflow makes is pushed like any other" );
                AssertIsAPush( pushes[0] );

                var alias = Row( pushes[0].Json, "aliases", fixture.PrimaryAliasGuid( personId ) );
                Assert.IsNotNull( alias );
                Assert.AreEqual( true, ( bool ) alias[ColumnIndex( "aliases", "is_globally_banned" )] );
            }
        }

        [TestMethod]
        public void TheRemovePersonFromGroupWorkflowActionOnTheBanListPushesTheUnbanFromOutsideARequest()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var personId = fixture.AddPerson( "Unbanned" );
                var banListGuid = Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid();
                EnrolInChat( fixture, personId );
                fixture.AddMember( banListGuid, personId );

                // The ban itself pushes too; only what the workflow sends after it is this test's.
                var before = scene.WaitForPushes().Count;

                RunGroupMemberAction<RemovePersonFromGroup>( fixture, banListGuid, personId, ( actionType, group, personAttribute, groupAttribute ) =>
                {
                    actionType.SetAttributeValue( "Person", personAttribute.ToString() );
                    actionType.SetAttributeValue( "GroupAndRole", group.GroupType.Guid + "|" + group.Guid );
                } );

                using ( var rockContext = new RockContext() )
                {
                    Assert.IsFalse(
                        new GroupMemberService( rockContext ).Queryable().Any( m => m.Group.Guid == banListGuid && m.PersonId == personId ),
                        "the workflow took the person off the ban list" );
                }

                AssertTheUnbanIsPushed( scene, before, personId );
            }
        }

        [TestMethod]
        public void TheUpdateGroupMemberStatusWorkflowActionSettingABanListMembershipInactivePushesTheUnban()
        {
            using ( var scene = new Scene() )
            {
                var fixture = scene.Fixture;
                var personId = fixture.AddPerson( "Lapsed" );
                var banListGuid = Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid();
                EnrolInChat( fixture, personId );
                fixture.AddMember( banListGuid, personId );

                var before = scene.WaitForPushes().Count;

                RunGroupMemberAction<UpdateGroupMemberStatus>( fixture, banListGuid, personId, ( actionType, group, personAttribute, groupAttribute ) =>
                {
                    actionType.SetAttributeValue( "Person", personAttribute.ToString() );
                    actionType.SetAttributeValue( "Group", groupAttribute.ToString() );
                    actionType.SetAttributeValue( "NewGroupMemberStatus", ( ( int ) GroupMemberStatus.Inactive ).ToString() );
                } );

                using ( var rockContext = new RockContext() )
                {
                    var member = new GroupMemberService( rockContext ).Queryable().Single( m => m.Group.Guid == banListGuid && m.PersonId == personId );
                    Assert.AreEqual( GroupMemberStatus.Inactive, member.GroupMemberStatus,
                        "the workflow set the ban list membership inactive, which this action reports only in its log" );
                }

                AssertTheUnbanIsPushed( scene, before, personId );
            }
        }

        #endregion Paths past the hooks

        #region Support

        /// <summary>
        /// Adds a new member to a chat group inside a request and waits on that save's push.
        /// </summary>
        private static (ChatPlatformSyncHelper.PushOutcome Outcome, TimeSpan Elapsed) SaveAndFlush( Scene scene )
        {
            var fixture = scene.Fixture;
            var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Awaited channel" );
            var personId = fixture.AddPerson( "Awaited" );

            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                AddMembers( rockContext, channel, personId );
                rockContext.SaveChanges();

                var stopwatch = Stopwatch.StartNew();
                var outcome = ChatPlatformSyncHelper.FlushAsync( rockContext ).GetAwaiter().GetResult();
                stopwatch.Stop();

                return (outcome, stopwatch.Elapsed);
            }
        }

        /// <summary>
        /// Adds people to a group in the caller's context, unsaved, with the group type's default role.
        /// </summary>
        private static void AddMembers( RockContext rockContext, Guid groupGuid, params int[] personIds )
        {
            var group = new GroupService( rockContext ).Queryable( "GroupType" ).Single( g => g.Guid == groupGuid );
            var service = new GroupMemberService( rockContext );

            foreach ( var personId in personIds )
            {
                service.Add( new GroupMember
                {
                    Guid = Guid.NewGuid(),
                    GroupId = group.Id,
                    GroupTypeId = group.GroupTypeId,
                    PersonId = personId,
                    GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                    GroupMemberStatus = GroupMemberStatus.Active
                } );
            }
        }

        /// <summary>
        /// Changes people's memberships of a group one save each, as a job does: with no request
        /// around it.
        /// </summary>
        private static void EditMembers( Guid groupGuid, IEnumerable<int> personIds, Action<GroupMemberService, GroupMember> edit )
        {
            foreach ( var personId in personIds )
            {
                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupMemberService( rockContext );
                    edit( service, service.Queryable().Single( m => m.Group.Guid == groupGuid && m.PersonId == personId ) );
                    rockContext.SaveChanges();
                }
            }
        }

        /// <summary>
        /// Puts a person in the Chat People group, as enrolling them in chat does. Someone the Ban
        /// List alone brought into chat leaves it with the ban, so the push after an unban carries
        /// their row only when something else keeps them in chat, as it does every person who has
        /// used it.
        /// </summary>
        private static void EnrolInChat( ChatSyncProjectionFixture fixture, int personId )
        {
            fixture.EnsureChatPeopleGroup();
            fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), personId );
        }

        /// <summary>
        /// Waits for the pushes begun so far and holds the ones after the first <paramref name="before"/>
        /// to a single push naming the person no longer banned.
        /// </summary>
        private static void AssertTheUnbanIsPushed( Scene scene, int before, int personId )
        {
            var pushes = scene.WaitForPushes().Skip( before ).ToList();

            Assert.AreEqual( 1, pushes.Count, "an unban a workflow makes is pushed like a ban, since a person left banned on the platform stays hidden" );
            AssertIsAPush( pushes[0] );

            var alias = Row( pushes[0].Json, "aliases", scene.Fixture.PrimaryAliasGuid( personId ) );
            Assert.IsNotNull( alias, "the person's alias row is what carries the unban" );
            Assert.AreEqual( false, ( bool ) alias[ColumnIndex( "aliases", "is_globally_banned" )] );
        }

        /// <summary>
        /// A workflow the job engine runs has no request, and still lets nobody read along unseen.
        /// </summary>
        [TestMethod]
        public void SomebodyAWorkflowAddsToAConversationIsAnnounced()
        {
            using ( var scene = new Doors.ChatDoorScene() )
            {
                var ada = scene.AddGrownUp( "Ada" );
                var others = new[] { "Bo", "Cy" }.Select( n => scene.Alias( scene.AddGrownUp( n ) ) ).ToArray();
                var group = scene.Start( ada, others ).ChannelGuid.Value;
                var dee = scene.AddChatPerson( "Dee" );
                scene.WaitForPushes();

                RunAddPersonToGroup( scene.Fixture, group, dee );
                scene.WaitForPushes();

                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.Lines.Any(), Doors.ChatDoorScene.PushWait ), "nobody was told" );
                Assert.AreEqual( scene.Name( dee ) + " was added.", scene.Platform.Lines.Single().Body );
            }
        }

        /// <summary>
        /// Runs a workflow of one Group Member Add action through the workflow engine, as a
        /// workflow the job engine starts would run, and takes the workflow type away after.
        /// </summary>
        private static void RunAddPersonToGroup( ChatSyncProjectionFixture fixture, Guid groupGuid, int personId )
        {
            RunGroupMemberAction<AddPersonToGroup>( fixture, groupGuid, personId, ( actionType, group, personAttribute, groupAttribute ) =>
            {
                actionType.SetAttributeValue( "Person", personAttribute.ToString() );
                actionType.SetAttributeValue( "GroupAndRole", group.GroupType.Guid + "|" + group.Guid );
                actionType.SetAttributeValue( "GroupMemberStatus", ( ( int ) GroupMemberStatus.Active ).ToString() );
                actionType.SetAttributeValue( "UpdateExisting", "False" );
            } );
        }

        /// <summary>
        /// Runs a workflow of one group member action through the workflow engine, as a workflow
        /// the job engine starts would run, and takes the workflow type away after. The workflow
        /// carries the person and the group as its Person and Group attributes, and
        /// <paramref name="configure"/> sets the action's own settings from the group and the
        /// Guids of those two attributes.
        /// </summary>
        private static void RunGroupMemberAction<TAction>( ChatSyncProjectionFixture fixture, Guid groupGuid, int personId, Action<WorkflowActionType, Rock.Model.Group, Guid, Guid> configure )
            where TAction : Rock.Workflow.ActionComponent
        {
            int workflowTypeId;
            Guid workflowTypeGuid;

            using ( var rockContext = new RockContext() )
            {
                var workflowType = new WorkflowType
                {
                    Guid = Guid.NewGuid(),
                    Name = "Chat ban list " + typeof( TAction ).Name + " " + Guid.NewGuid().ToString( "N" ).Substring( 0, 8 ),
                    IsActive = true,
                    IsPersisted = false,
                    WorkTerm = "Ban",
                    CategoryId = CategoryCache.GetId( Rock.SystemGuid.Category.WORKFLOW_TYPE_SAMPLES.AsGuid() ),
                    ForeignKey = fixture.ForeignKey
                };

                new WorkflowTypeService( rockContext ).Add( workflowType );
                rockContext.SaveChanges();

                workflowTypeId = workflowType.Id;
                workflowTypeGuid = workflowType.Guid;

                var personAttribute = new Rock.Model.Attribute
                {
                    Guid = Guid.NewGuid(),
                    FieldTypeId = FieldTypeCache.GetId( Rock.SystemGuid.FieldType.PERSON.AsGuid() ).Value,
                    EntityTypeId = EntityTypeCache.GetId<Rock.Model.Workflow>(),
                    EntityTypeQualifierColumn = "WorkflowTypeId",
                    EntityTypeQualifierValue = workflowType.Id.ToString(),
                    Key = "Person",
                    Name = "Person",
                    ForeignKey = fixture.ForeignKey
                };

                var groupAttribute = new Rock.Model.Attribute
                {
                    Guid = Guid.NewGuid(),
                    FieldTypeId = FieldTypeCache.GetId( Rock.SystemGuid.FieldType.GROUP.AsGuid() ).Value,
                    EntityTypeId = EntityTypeCache.GetId<Rock.Model.Workflow>(),
                    EntityTypeQualifierColumn = "WorkflowTypeId",
                    EntityTypeQualifierValue = workflowType.Id.ToString(),
                    Key = "Group",
                    Name = "Group",
                    ForeignKey = fixture.ForeignKey
                };

                var attributeService = new AttributeService( rockContext );
                attributeService.Add( personAttribute );
                attributeService.Add( groupAttribute );

                var activityType = new WorkflowActivityType { Name = "Start", IsActive = true, IsActivatedWithWorkflow = true };
                workflowType.ActivityTypes.Add( activityType );

                var actionType = new WorkflowActionType
                {
                    Name = typeof( TAction ).Name,
                    EntityTypeId = EntityTypeCache.GetId<TAction>().Value,
                    IsActionCompletedOnSuccess = true,
                    IsActivityCompletedOnSuccess = true
                };
                activityType.ActionTypes.Add( actionType );

                rockContext.SaveChanges();

                // The action's own settings, registered the way Rock registers every action's.
                Rock.Attribute.Helper.UpdateAttributes(
                    typeof( TAction ),
                    EntityTypeCache.GetId<WorkflowActionType>(),
                    "EntityTypeId",
                    EntityTypeCache.GetId<TAction>().ToString(),
                    rockContext );

                var group = new GroupService( rockContext ).Queryable( "GroupType" ).Single( g => g.Guid == groupGuid );

                actionType.LoadAttributes( rockContext );
                configure( actionType, group, personAttribute.Guid, groupAttribute.Guid );
                actionType.SaveAttributeValues( rockContext );
            }

            try
            {
                using ( var rockContext = new RockContext() )
                {
                    var workflow = Rock.Model.Workflow.Activate( WorkflowTypeCache.Get( workflowTypeGuid ), "Ban", rockContext );
                    workflow.SetAttributeValue( "Person", fixture.PrimaryAliasGuid( personId ).ToString() );
                    workflow.SetAttributeValue( "Group", groupGuid.ToString() );

                    var isProcessed = new WorkflowService( rockContext ).Process( workflow, out var messages );
                    Assert.IsTrue( isProcessed, "the workflow ran: " + string.Join( "; ", messages ) );
                }
            }
            finally
            {
                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand(
                        "DELETE FROM [AttributeValue] WHERE [EntityId] IN ( SELECT [WAT].[Id] FROM [WorkflowActionType] AS [WAT] "
                        + "INNER JOIN [WorkflowActivityType] AS [WACT] ON [WACT].[Id] = [WAT].[ActivityTypeId] WHERE [WACT].[WorkflowTypeId] = @p0 ) "
                        + "AND [AttributeId] IN ( SELECT [Id] FROM [Attribute] WHERE [EntityTypeId] = @p1 );"
                        + "DELETE FROM [Attribute] WHERE [ForeignKey] = @p2;"
                        + "DELETE FROM [WorkflowType] WHERE [Id] = @p0;",
                        workflowTypeId,
                        EntityTypeCache.GetId<WorkflowActionType>(),
                        fixture.ForeignKey );
                }
            }
        }

        private static void AssertNamesAbsent( List<RecordedRequest> pushes, Guid room, Guid alias )
        {
            Assert.IsTrue( pushes.Count > 0, "the change is told to chat at once" );
            Assert.IsTrue( Absent( pushes.Last().Json, "members" ).Any( k => ( Guid ) k[0] == room && ( Guid ) k[1] == alias ),
                "the last push names the person as no longer in the room" );
        }

        private static void AssertWithinCeiling( List<RecordedRequest> pushes )
        {
            foreach ( var push in pushes )
            {
                var rows = new[] { "aliases", "channels", "members" }.Sum( s => Rows( push.Json, s ).Count );
                Assert.IsTrue( rows <= ChatPlatformSyncHelper.PushRowCeiling, $"no part is larger than one push may be: {rows}" );
            }
        }

        private static List<Guid> MemberAliases( List<RecordedRequest> pushes, Guid room )
        {
            return pushes.SelectMany( p => Rows( p.Json, "members" ) ).Where( r => ( Guid ) r[0] == room ).Select( r => ( Guid ) r[1] ).Distinct().ToList();
        }

        private static void SetGroupActive( Guid room, bool isActive )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                new GroupService( rockContext ).Queryable().Single( g => g.Guid == room ).IsActive = isActive;
                rockContext.SaveChanges();
            }
        }

        private static void SwitchType( ChatSyncProjectionFixture fixture, string which, bool isOn )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var groupType = new GroupTypeService( rockContext ).Get( fixture.SharedGroupTypeId );

                if ( which == "altogether" )
                {
                    groupType.IsChatAllowed = isOn;
                }
                else
                {
                    groupType.IsChatEnabledForAllGroups = isOn;
                }

                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Waits for something that happens on another thread after the save has returned.
        /// </summary>
        private static void WaitUntil( Func<bool> isTrue, string because, int seconds = 20 )
        {
            Assert.IsTrue( SpinWait.SpinUntil( () => { Thread.Sleep( 50 ); return isTrue(); }, TimeSpan.FromSeconds( seconds ) ), because );
        }

        /// <summary>
        /// Everything a push request must carry to be taken: the method, the address, a JSON body,
        /// the read time and contract headers, and the token the exchange granted, never the
        /// church's own.
        /// </summary>
        private static void AssertIsAPush( RecordedRequest push )
        {
            Assert.AreEqual( HttpMethod.Post, push.Method );
            Assert.AreEqual( PushPath, push.Path );
            Assert.AreEqual( "application/json", push.ContentType, "a push is JSON, so the platform parses it on the way in" );
            Assert.IsNotNull( push.ReadAt, "a push carries the moment its rows were read at" );
            Assert.IsTrue( ReadTimeForm.IsMatch( push.ReadAt ), $"the read time is UTC to the microsecond: {push.ReadAt}" );
            Assert.AreEqual( ChatWireContract.ComputedHash, push.Contract, "a push names the contract its rows were written by" );
            Assert.AreEqual( ExchangedToken, push.Bearer, "a push carries the token the exchange granted, never the church's own" );
            Assert.AreEqual( PublishableKey, push.ApiKey );
            Assert.IsNotNull( push.Json, "a push body is a JSON object" );
            CollectionAssert.AreEquivalent( new[] { "aliases", "channels", "members", "badges", "absent" },
                push.Json.Properties().Select( p => p.Name ).ToList(), "the four sections and the keys no longer in chat" );
        }

        private static List<JArray> Rows( JObject body, string section )
        {
            return ( ( JArray ) body[section] ).Cast<JArray>().ToList();
        }

        /// <summary>
        /// The first column of every row of a section, which is its key.
        /// </summary>
        private static List<Guid> Keys( JObject body, string section )
        {
            return Rows( body, section ).Select( r => ( Guid ) r[0] ).ToList();
        }

        private static JArray Row( JObject body, string section, Guid key )
        {
            return Rows( body, section ).FirstOrDefault( r => ( Guid ) r[0] == key );
        }

        private static List<JToken> Absent( JObject body, string kind )
        {
            return ( ( JArray ) body["absent"][kind] ).ToList();
        }

        /// <summary>
        /// Where a section's column sits in its rows, by the contract's own column lists.
        /// </summary>
        private static int ColumnIndex( string section, string column )
        {
            var contract = JObject.Parse( ChatWireContract.Json );
            var position = contract["payload"]["sections"].Select( v => ( string ) v ).ToList().IndexOf( section );

            return contract["tables"][position]["columns"].Select( c => ( string ) c ).ToList().IndexOf( column );
        }

        private static ChatPlatformConfiguration Configuration()
        {
            const string kid = "kid-immediate-test";

            return new ChatPlatformConfiguration
            {
                TenantId = Guid.NewGuid(),
                IsWanted = true,
                IsDoorOpen = true,
                ProjectUrl = ProjectUrl,
                PublishableKey = PublishableKey,
                Kid = kid,
                PrivateKey = ChatSyncProjectionFixture.CreateSigningKey( kid ).PrivateJwk,
                AreChatProfilesVisible = true,
                IsOpenDirectMessagingAllowed = true,
                ChatBadgeDataViewGuids = new List<Guid>()
            };
        }

        /// <summary>
        /// A church with chat set up, a stand-in platform, and the immediate sync sending to it.
        /// </summary>
        private sealed class Scene : IDisposable
        {
            public Scene()
            {
                Fixture = new ChatSyncProjectionFixture();
                Fixture.StoreConfiguration( Configuration() );
                Platform = new PlatformStandIn();
                Override = ChatPlatformSyncHelper.OverrideImmediateSync( Platform );
            }

            public ChatSyncProjectionFixture Fixture { get; }

            public PlatformStandIn Platform { get; }

            public ChatPlatformSyncHelper.ImmediateSyncOverride Override { get; }

            /// <summary>
            /// Waits for every push begun so far and returns every push the platform has received.
            /// </summary>
            public List<RecordedRequest> WaitForPushes()
            {
                Assert.IsTrue( Override.WaitForPushes( PushWait ), "a push was still running when its wait ran out" );

                return Platform.Pushes.ToList();
            }

            public void Dispose()
            {
                // A push still in flight would land in the next test's stand-in.
                Override.WaitForPushes( PushWait );
                Override.Dispose();
                Platform.Dispose();
                Fixture.Dispose();
            }
        }

        /// <summary>
        /// Answers the exchange and the push the way the platform would, and records every request.
        /// </summary>
        private sealed class PlatformStandIn : HttpMessageHandler
        {
            private readonly object _sync = new object();

            private readonly List<RecordedRequest> _requests = new List<RecordedRequest>();

            /// <summary>
            /// How the push is answered.
            /// </summary>
            public HttpStatusCode PushStatus { get; set; } = HttpStatusCode.OK;

            /// <summary>
            /// The code a push that is not taken is refused with, or null for an empty answer, as a
            /// gateway in front of the platform gives.
            /// </summary>
            public string PushCode { get; set; } = "the stand-in refused";

            /// <summary>
            /// The database's own code beside it.
            /// </summary>
            public string PushSqlState { get; set; } = "XX000";

            /// <summary>
            /// What something in front of the platform answers a push with, as if it were the
            /// platform, or null where nothing does.
            /// </summary>
            public string AnswerInItsPlace { get; set; }

            /// <summary>
            /// How many rows of each section a push that is taken was too late for.
            /// </summary>
            public int PassedOver { get; set; }

            /// <summary>
            /// A person or a room whose rows are refused for what they hold, whatever else the push
            /// carries.
            /// </summary>
            public Guid? RefusedGuid { get; set; }

            /// <summary>
            /// How many pushes are refused, whatever they carry, before the rest are taken.
            /// </summary>
            public int RefusedPushes { get; set; }

            /// <summary>
            /// The most memberships a push may carry before it is too slow to be answered.
            /// </summary>
            public int MostMembers { get; set; } = int.MaxValue;

            /// <summary>
            /// The pushes that were taken.
            /// </summary>
            public List<RecordedRequest> Taken { get; } = new List<RecordedRequest>();

            /// <summary>
            /// How long the push takes to be answered.
            /// </summary>
            public TimeSpan PushDelay { get; set; } = TimeSpan.Zero;

            public List<RecordedRequest> Pushes
            {
                get
                {
                    lock ( _sync )
                    {
                        return _requests.Where( r => r.Path == PushPath ).ToList();
                    }
                }
            }

            public int Exchanges
            {
                get
                {
                    lock ( _sync )
                    {
                        return _requests.Count( r => r.Path == ExchangePath );
                    }
                }
            }

            protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var body = request.Content == null ? null : await request.Content.ReadAsStringAsync();
                var recorded = RecordedRequest.From( request, body );

                lock ( _sync )
                {
                    _requests.Add( recorded );
                }

                if ( recorded.Path == ExchangePath )
                {
                    return Answer( HttpStatusCode.OK, "{\"access_token\":\"" + ExchangedToken + "\",\"token_type\":\"bearer\",\"expires_in\":300}" );
                }

                if ( recorded.Path != PushPath )
                {
                    return new HttpResponseMessage( HttpStatusCode.NotFound );
                }

                if ( PushDelay > TimeSpan.Zero )
                {
                    await Task.Delay( PushDelay, cancellationToken );
                }

                if ( AnswerInItsPlace != null )
                {
                    return Answer( HttpStatusCode.OK, AnswerInItsPlace );
                }

                if ( Rows( recorded.Json, "members" ).Count > MostMembers )
                {
                    return Answer( HttpStatusCode.GatewayTimeout, "{}" );
                }

                if ( PushStatus != HttpStatusCode.OK )
                {
                    return Answer( PushStatus, PushCode == null ? string.Empty : "{\"code\":\"" + PushSqlState + "\",\"message\":\"" + PushCode + "\",\"details\":null,\"hint\":null}" );
                }

                if ( Pushes.Count <= RefusedPushes || ( RefusedGuid.HasValue && body.IndexOf( RefusedGuid.Value.ToString(), StringComparison.OrdinalIgnoreCase ) >= 0 ) )
                {
                    return Answer( ( HttpStatusCode ) 422, "{\"code\":\"PT422\",\"message\":\"sync.bad_payload\",\"details\":null,\"hint\":null}" );
                }

                lock ( _sync )
                {
                    Taken.Add( recorded );
                }

                var counters = "{\"inserted\":0,\"updated\":0,\"suppressed\":0,\"skipped_stale\":" + PassedOver + ",\"absent\":0}";

                return Answer( HttpStatusCode.OK, "{\"aliases\":" + counters + ",\"channels\":" + counters + ",\"members\":" + counters + "}" );
            }

            private static HttpResponseMessage Answer( HttpStatusCode status, string json )
            {
                return new HttpResponseMessage( status )
                {
                    Content = new StringContent( json, Encoding.UTF8, "application/json" )
                };
            }
        }

        /// <summary>
        /// One request as the stand-in saw it.
        /// </summary>
        private sealed class RecordedRequest
        {
            public HttpMethod Method { get; private set; }

            public string Path { get; private set; }

            public string ContentType { get; private set; }

            public string Bearer { get; private set; }

            public string ApiKey { get; private set; }

            public string ReadAt { get; private set; }

            public string Contract { get; private set; }

            /// <summary>
            /// The body as JSON with its dates left as written, or null where it is not JSON.
            /// </summary>
            public JObject Json { get; private set; }

            public static RecordedRequest From( HttpRequestMessage request, string body )
            {
                var authorization = request.Headers.Authorization;
                JObject json = null;

                if ( body.IsNotNullOrWhiteSpace() )
                {
                    try
                    {
                        using ( var reader = new JsonTextReader( new StringReader( body ) ) { DateParseHandling = DateParseHandling.None } )
                        {
                            json = JObject.Load( reader );
                        }
                    }
                    catch ( JsonException )
                    {
                        json = null;
                    }
                }

                return new RecordedRequest
                {
                    Method = request.Method,
                    Path = request.RequestUri.AbsolutePath,
                    ContentType = request.Content?.Headers.ContentType?.MediaType,
                    Bearer = authorization != null && authorization.Scheme == "Bearer" ? authorization.Parameter : null,
                    ApiKey = Header( request, "apikey" ),
                    ReadAt = Header( request, "x-sync-read-at" ),
                    Contract = Header( request, "x-sync-contract" ),
                    Json = json
                };
            }

            private static string Header( HttpRequestMessage request, string name )
            {
                return request.Headers.TryGetValues( name, out var values ) ? values.FirstOrDefault() : null;
            }
        }

        #endregion Support
    }
}
