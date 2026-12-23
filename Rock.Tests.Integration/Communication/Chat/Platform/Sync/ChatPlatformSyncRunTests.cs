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
using System.Data.Common;
using System.Data.Entity.Infrastructure.Interception;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.IdentityModel.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Jobs;
using Rock.Model;
using Rock.SystemKey;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// The Chat Platform Sync job's whole run, against a stand-in for the platform and against a
    /// real one.
    /// </summary>
    /// <remarks>
    /// Every part of the run has its own tests, and the run once shipped sending the church's own
    /// signed token where the platform's token belonged, with all of them green: nothing followed a
    /// token from the exchange to the submission. This does. The immediate sync signs in and sends
    /// through the same client, so it rests on this too.
    /// </remarks>
    [TestClass]
    public class ChatPlatformSyncRunTests : DatabaseTestsBase
    {
        private const string ProjectUrl = "https://example.supabase.co";

        private const string PublishableKey = "sb_publishable_test";

        private const string ExchangedToken = "exchanged.platform.token";

        private const string KeptOutPath = "/rest/v1/rpc/chat_sync_kept_out";

        [TestMethod]
        public void ARunSignsInExchangesSubmitsAndPollsAndSendsTheExchangedTokenNotTheChurchToken()
        {
            var storedSetting = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

            try
            {
                using ( var fixture = new ChatSyncProjectionFixture() )
                {
                    var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Run channel" );
                    fixture.AddMember( channel, fixture.AddPerson( "Runner" ) );

                    var handler = new PlatformStandIn();
                    ChatPlatformSync.RunResult result;
                    ChatPlatformConfigurationService.SaveChurchSettings( Configuration(), ChatPlatformConfigurationService.ChurchSettings.Keys );

                    using ( var rockContext = new RockContext() )
                    {
                        result = ChatPlatformSync.Run( rockContext, Configuration(), false, handler );
                    }

                    CollectionAssert.AreEqual(
                        new[] { "/functions/v1/token-exchange", "/rest/v1/rpc/sync_submit", "/rest/v1/rpc/sync_status", KeptOutPath },
                        handler.Requests.Select( r => r.Path ).ToList(),
                        "a run signs in once, submits once, reads its own outcome, and names whom the church's rules keep out" );

                    var exchange = handler.Requests[0];
                    var churchToken = exchange.Bearer;
                    Assert.IsFalse( string.IsNullOrEmpty( churchToken ), "the exchange carries the church's signed token" );
                    Assert.AreNotEqual( ExchangedToken, churchToken );

                    Assert.AreEqual( ExchangedToken, handler.Requests[1].Bearer,
                        "the submission carries the token the exchange granted, never the church's own" );
                    Assert.AreEqual( ExchangedToken, handler.Requests[2].Bearer,
                        "and so does the read of its outcome" );
                    Assert.IsFalse( result.IsFailure, result.Message );
                }
            }
            finally
            {
                // A run saves the platform's backoff advice into the stored settings.
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, storedSetting );
            }
        }

        /// <summary>
        /// A restored backup holds people removed since, so nothing of it is sent, and nobody uses
        /// chat, until somebody says that chat may go on from it. Restored again, from whichever
        /// backup, it asks again.
        /// </summary>
        [TestMethod]
        public void ARockRestoredFromABackupPausesChatUntilSomebodySaysItMayGoOn()
        {
            WithARockThatSyncs( handler =>
            {
                var older = StoredSettings();
                Assert.IsFalse( Run( handler ).IsFailure );
                var same = StoredSettings();
                handler.RockGoesOn();

                var refused = Run( handler );
                Assert.IsTrue( refused.IsFailure );
                StringAssert.Contains( refused.Message, "restored from a backup" );
                Assert.AreEqual( "/rest/v1/rpc/sync_submit", handler.Requests.Last().Path, "nothing more is said from it" );
                Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State );
                var paused = StoredSettings();

                Assert.IsNull( ChatPlatformSyncHelper.ConfirmRock() );
                Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State );
                var answered = StoredSettings();

                Assert.IsFalse( Run( handler ).IsFailure, "the platform takes the next copy" );
                Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State );
                var newer = StoredSettings();

                foreach ( var backup in new[] { same, older, paused, answered, newer, same } )
                {
                    handler.RockGoesOn();
                    SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, backup );
                    Run( handler );
                    Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State, "it was restored once more, and what they answered was about an earlier restore" );

                    Assert.IsNull( ChatPlatformSyncHelper.ConfirmRock() );
                    Assert.IsFalse( Run( handler ).IsFailure );
                    Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State );
                }
            } );
        }

        [TestMethod]
        public void AnAnswerLostOnTheWayNeverLetsARestoredRockGoOnUnasked()
        {
            WithARockThatSyncs( handler =>
            {
                Run( handler );
                handler.RockGoesOn();

                handler.IsSubmitAnswerLost = true;
                Run( handler );
                Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State, "nobody has told it yet" );
                handler.IsSubmitAnswerLost = false;
                Run( handler );
                Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State, "the next copy is refused too" );

                foreach ( var hasForgotten in new[] { false, true } )
                {
                    handler.IsSetRockLost = true;
                    handler.IsSetRockDoneThoughLost = hasForgotten;
                    StringAssert.Contains( ChatPlatformSyncHelper.ConfirmRock(), "Try again" );
                    Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State, "the platform did not say that it knows" );
                }

                handler.IsSetRockLost = false;
                Assert.IsNull( ChatPlatformSyncHelper.ConfirmRock() );
                Assert.IsNull( ChatPlatformSyncHelper.ConfirmRock(), "saying it twice is harmless" );

                handler.IsSubmitAnswerLost = true;
                Run( handler );
                handler.IsSubmitAnswerLost = false;
                Assert.IsFalse( Run( handler ).IsFailure, "the copy was taken, and so is the one after it" );
                Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State );
            } );
        }

        /// <summary>
        /// A refusal whose answer was lost is told beside the next answer. Only the next answer
        /// says whether this Rock is behind.
        /// </summary>
        [TestMethod]
        public void AnEarlierRefusalToldBesideATakenCopyPausesNothing()
        {
            WithARockThatSyncs( handler =>
            {
                Run( handler );
                handler.RockGoesOn();
                handler.IsSubmitAnswerLost = true;
                Run( handler );
                handler.IsSubmitAnswerLost = false;
                Run( handler );
                Assert.IsNull( ChatPlatformSyncHelper.ConfirmRock() );

                Assert.IsFalse( Run( handler ).IsFailure );
                Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State );
            } );
        }

        /// <summary>
        /// A second administrator may press the button of a screen opened before the first one did.
        /// </summary>
        [TestMethod]
        public void ConfirmingFromAnOldScreenLeavesTheMarksOfTheNewCopy()
        {
            WithARockThatSyncs( handler =>
            {
                Run( handler );
                handler.RockGoesOn();
                Run( handler );
                Assert.IsNull( ChatPlatformSyncHelper.ConfirmRock() );
                Assert.IsFalse( Run( handler ).IsFailure );

                handler.RockGoesOn();
                Assert.IsNull( ChatPlatformSyncHelper.ConfirmRock(), "chat is on, as they asked" );
                Assert.AreEqual( 1, handler.Requests.Count( r => r.Path == "/rest/v1/rpc/chat_set_rock" ), "there is nothing to confirm" );

                Assert.IsTrue( Run( handler ).IsFailure, "a restore since is still noticed" );
                Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State );
            } );
        }

        [TestMethod]
        public void AWebServerWithOlderSettingsNeitherEndsAPauseNorStartsOneAnew()
        {
            WithARockThatSyncs( handler =>
            {
                Run( handler );
                handler.RockGoesOn();
                var others = ChatPlatformConfigurationService.Read();
                Run( handler );

                using ( var rockContext = new RockContext() )
                {
                    Assert.IsTrue( ChatPlatformSync.Run( rockContext, others, false, handler ).IsFailure );
                }

                Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State );
                Assert.IsNull( ChatPlatformSyncHelper.ConfirmRock() );

                using ( var rockContext = new RockContext() )
                {
                    Assert.IsFalse( ChatPlatformSync.Run( rockContext, others, false, handler ).IsFailure );
                }

                Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State );
            } );
        }

        private static void WithARockThatSyncs( Action<PlatformStandIn> test )
        {
            var storedSetting = StoredSettings();

            try
            {
                using ( var fixture = new ChatSyncProjectionFixture() )
                {
                    fixture.AddMember( fixture.AddChannel( fixture.SharedGroupTypeId, "Restored channel" ), fixture.AddPerson( "Restored" ) );
                    fixture.StoreConfiguration( Configuration() );
                    var handler = new PlatformStandIn();

                    using ( ChatPlatformSyncHelper.OverrideImmediateSync( handler ) )
                    {
                        test( handler );
                    }
                }
            }
            finally
            {
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, storedSetting );
            }
        }

        private static string StoredSettings()
        {
            return SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );
        }

        private static ChatPlatformSync.RunResult Run( PlatformStandIn handler )
        {
            using ( var rockContext = new RockContext() )
            {
                return ChatPlatformSync.Run( rockContext, ChatPlatformConfigurationService.Read(), false, handler );
            }
        }

        [TestMethod]
        public void ARunNamesEveryoneInChatTheMinimumAgeKeepsOutAndNobodyWithoutOne()
        {
            var storedSetting = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

            try
            {
                using ( var fixture = new ChatSyncProjectionFixture() )
                {
                    var chatPeople = Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid();
                    var tooYoung = fixture.AddPerson( "TooYoung" );
                    var noBirthDate = fixture.AddPerson( "NoBirthDate" );
                    var oldEnough = fixture.AddPerson( "OldEnough" );
                    var notInChat = fixture.AddPerson( "NotInChat" );
                    SetAge( tooYoung, 17 );
                    SetAge( oldEnough, 18 );
                    SetAge( notInChat, 10 );
                    foreach ( var person in new[] { tooYoung, noBirthDate, oldEnough } )
                    {
                        fixture.AddMember( chatPeople, person );
                    }

                    var configuration = Configuration();
                    configuration.MinimumAge = 18;
                    var keptOut = KeptOutBy( configuration, HttpStatusCode.OK, out _ );

                    CollectionAssert.Contains( keptOut, fixture.PrimaryAliasGuid( tooYoung ) );
                    CollectionAssert.Contains( keptOut, fixture.PrimaryAliasGuid( noBirthDate ), "the sign-in refuses someone whose age is not known" );
                    CollectionAssert.DoesNotContain( keptOut, fixture.PrimaryAliasGuid( oldEnough ) );
                    CollectionAssert.DoesNotContain( keptOut, fixture.PrimaryAliasGuid( notInChat ) );

                    KeptOutBy( configuration, HttpStatusCode.OK, out var partly, 1 );
                    StringAssert.Contains( partly.Message, "people sent", "the job says the platform holds fewer than it was sent" );

                    KeptOutBy( configuration, HttpStatusCode.OK, out var superseded, 1, true );
                    Assert.IsFalse( superseded.Message.Contains( "people sent" ), "a newer list standing is not a failure" );

                    // Another server saved the age, and this one's cached settings do not know it yet.
                    configuration.MinimumAge = null;
                    ChatPlatformConfigurationService.SaveChurchSettings( configuration, ChatPlatformConfigurationService.ChurchSettings.Keys );
                    Assert.IsNull( ChatPlatformConfigurationService.Read().MinimumAge, "a save empties the cache, and this read fills it" );
                    configuration.MinimumAge = 18;
                    StoreBehindTheCache( configuration.ToJson() );
                    Assert.IsNull( ChatPlatformConfigurationService.Read().MinimumAge, "the cache is stale" );
                    CollectionAssert.Contains( Sent( new PlatformStandIn(), out _ ), fixture.PrimaryAliasGuid( tooYoung ), "the list is made from the database, not a stale cache" );

                    var deadlocked = new PlatformStandIn { KeptOutDeadlocks = 1 };
                    Sent( deadlocked, out var retried );
                    var attempts = deadlocked.Requests.Where( r => r.Path == KeptOutPath ).ToList();
                    Assert.AreEqual( 2, attempts.Count, "a call ended by a deadlock is sent once more" );
                    Assert.AreEqual( attempts[0].ReadAt, attempts[1].ReadAt, "as the same list" );
                    Assert.AreEqual( attempts[0].Body, attempts[1].Body );
                    Assert.IsFalse( retried.Message.Contains( "keeps out" ), retried.Message );

                    StoreBehindTheCache( "not settings" );
                    var unread = new PlatformStandIn();
                    var unreadResult = RunOnce( unread );
                    Assert.IsFalse( unread.Requests.Any( r => r.Path == KeptOutPath ), "settings that can't be read never let everyone in" );
                    StringAssert.Contains( unreadResult.Message, "could not be read" );

                    // No save writes over settings it could not read, which would lose the signing key.
                    Assert.ThrowsExactly<InvalidOperationException>( () => ChatPlatformConfigurationService.SaveChurchSettings( configuration, ChatPlatformConfigurationService.ChurchSettings.Keys ) );
                    StoreBehindTheCache( configuration.ToJson() );

                    configuration.MinimumAge = null;
                    Assert.AreEqual( 0, KeptOutBy( configuration, HttpStatusCode.OK, out _ ).Count, "an empty list lets everyone in again" );

                    KeptOutBy( configuration, HttpStatusCode.NotFound, out var result );
                    Assert.IsFalse( result.IsFailure, "the restatement itself was applied" );
                    StringAssert.Contains( result.Message, "HTTP 404", "the job says the list was not taken" );
                }
            }
            finally
            {
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, storedSetting );
            }
        }

        [TestMethod]
        public void SomeoneWhoseEnrolmentWasArchivedIsStillKeptOutSinceChatStillHasThem()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            using ( var rockContext = new RockContext() )
            {
                var tooYoung = fixture.AddPerson( "ArchivedMarker" );
                SetAge( tooYoung, 16 );
                fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), tooYoung, m => m.IsArchived = true );

                var configuration = Configuration();
                configuration.MinimumAge = 18;
                fixture.StoreConfiguration( configuration );

                CollectionAssert.Contains( ChatSessionHelper.ReadKeptOutByAge( rockContext ).PersonAliasGuids, fixture.PrimaryAliasGuid( tooYoung ) );
            }
        }

        [TestMethod]
        public void EveryoneTooYoungWhomTheFullCopyHoldsIsKeptOutHoweverTheyCameIntoChat()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            using ( var rockContext = new RockContext() )
            {
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Kept out room" );
                var closedRoom = fixture.AddChannel( fixture.SharedGroupTypeId, "Kept out closed room" );
                var people = new Dictionary<string, int>();

                foreach ( var (how, group) in new[]
                {
                    ("in a room", room),
                    ("in a closed room", closedRoom),
                    ("a chat administrator", Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid()),
                    ("on the ban list", Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid())
                } )
                {
                    people[how] = fixture.AddPerson( "Young" + people.Count );
                    SetAge( people[how], 16 );
                    fixture.AddMember( group, people[how] );
                }

                var gone = fixture.AddPerson( "Gone" );
                SetAge( gone, 16 );
                fixture.AddMember( room, gone, m => m.IsArchived = true );
                fixture.Project();
                fixture.EditChannel( closedRoom, g => g.IsChatEnabledOverride = false );

                var configuration = Configuration();
                configuration.MinimumAge = 18;
                fixture.StoreConfiguration( configuration );

                var held = fixture.Project();
                var keptOut = ChatSessionHelper.ReadKeptOutByAge( rockContext ).PersonAliasGuids;

                foreach ( var person in people )
                {
                    var alias = fixture.PrimaryAliasGuid( person.Value );
                    Assert.IsNotNull( held.Row( "aliases", "person_alias_guid", alias ), person.Key + ": the full copy holds them" );
                    CollectionAssert.Contains( keptOut, alias, person.Key );
                }

                CollectionAssert.DoesNotContain( keptOut, fixture.PrimaryAliasGuid( gone ), "the full copy does not hold somebody who only once was in a room" );
            }
        }

        [TestMethod]
        public void WithNoMinimumAgeTheListIsEmptyWithoutReadingAnybody()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            using ( var rockContext = new RockContext() )
            {
                fixture.StoreConfiguration( Configuration() );

                using ( var reads = new MembershipReads() )
                {
                    Assert.AreEqual( 0, ChatSessionHelper.ReadKeptOutByAge( rockContext ).PersonAliasGuids.Count );
                    Assert.AreEqual( 0, reads.Count, "nobody was asked for" );
                }
            }
        }

        /// <summary>
        /// The list of people kept out, given to a real platform by Rock's own client.
        /// </summary>
        [TestMethod]
        [TestCategory( "ChatPlatformEndToEnd" )]
        public void ARealPlatformTakesTheListRefusesAnOlderOneAndLetsEveryoneInOnAnEmptyOne()
        {
            var platform = LocalChatPlatform.FromEnvironment();

            using ( var fixture = new ChatSyncProjectionFixture() )
            using ( ChatPlatformSyncHelper.OverrideImmediateSync( new HttpClientHandler() ) )
            {
                var configuration = platform.ProvisionChurch();
                fixture.StoreConfiguration( configuration );
                var tenantId = configuration.TenantId.Value;
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Kept out channel" );
                var personId = fixture.AddPerson( "KeptOut" );
                var alias = fixture.PrimaryAliasGuid( personId );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var group = new GroupService( rockContext ).Queryable( "GroupType" ).Single( g => g.Guid == channel );
                    new GroupMemberService( rockContext ).Add( new GroupMember
                    {
                        GroupId = group.Id,
                        GroupTypeId = group.GroupTypeId,
                        PersonId = personId,
                        GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                        GroupMemberStatus = GroupMemberStatus.Active
                    } );
                    rockContext.SaveChanges();
                }

                Assert.IsNotNull( platform.WaitForAlias( tenantId, alias, r => r != null ), "the person never reached the platform" );

                using ( var client = new ChatPlatformSyncHelper.PlatformClient( configuration ) )
                {
                    Assert.IsTrue( client.SignIn( out var failure ), failure );
                    var readAtUtc = DateTime.UtcNow;

                    Assert.IsNull( client.SendKeptOut( readAtUtc, new List<Guid> { alias } ) );
                    Assert.IsTrue( IsKeptOut( platform, tenantId, alias ), "the list was not taken" );

                    StringAssert.Contains( client.SendKeptOut( readAtUtc.AddMinutes( -1 ), new List<Guid>() ), "later read time" );
                    Assert.IsTrue( IsKeptOut( platform, tenantId, alias ), "an older list let them back in" );

                    StringAssert.Contains( client.SendKeptOut( readAtUtc.AddSeconds( 1 ), new List<Guid> { alias, Guid.NewGuid() } ), "keeps out 1 of the 2 people sent" );

                    Assert.IsNull( client.SendKeptOut( readAtUtc.AddSeconds( 2 ), new List<Guid>() ) );
                    Assert.IsFalse( IsKeptOut( platform, tenantId, alias ), "an empty list lets everyone in" );
                }
            }
        }

        /// <summary>
        /// The same run against a real platform: signed in, submitted, drained and applied, with a
        /// member Rock projected present on the platform afterwards.
        /// </summary>
        /// <remarks>
        /// The stand-in above agrees with Rock about every call by construction, so a header the
        /// platform refuses or a payload its drain cannot apply would still pass it. This makes the
        /// real calls. It needs the platform's drain job running, since the run waits for the
        /// drain's outcome; a local stack's seed switches that job off, and
        /// <see cref="LocalChatPlatform"/> says how to name the platform.
        /// </remarks>
        [TestMethod]
        [TestCategory( "ChatPlatformEndToEnd" )]
        public void ARunAgainstARealPlatformIsAppliedAndItsMemberReachesThePlatform()
        {
            var platform = LocalChatPlatform.FromEnvironment();

            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var configuration = platform.ProvisionChurch();
                fixture.StoreConfiguration( configuration );

                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Full sync channel" );
                var personId = fixture.AddPerson( "FullSync" );
                fixture.AddMember( channel, personId );

                ChatPlatformSync.RunResult result;

                // A manual run, for its longer wait on the drain's outcome.
                using ( var rockContext = new RockContext() )
                {
                    result = ChatPlatformSync.Run( rockContext, configuration, true );
                }

                Assert.IsFalse( result.IsFailure, result.Message );
                StringAssert.Contains( result.Message, "this restatement was applied",
                    "the run should see its own submission applied; if it was only submitted, the platform's drain job is not running" );

                var row = platform.WaitForMember( configuration.TenantId.Value, channel, fixture.PrimaryAliasGuid( personId ), r => r != null );
                Assert.IsNotNull( row, "the member Rock projected is not on the platform" );
                Assert.AreEqual( JTokenType.Null, row["absent_since"].Type, "a member in the restatement is present" );
            }
        }

        #region Support

        private static bool IsKeptOut( LocalChatPlatform platform, Guid tenantId, Guid aliasGuid )
        {
            return ( bool ) platform.RunSql( $"select is_kept_out from public.chat_aliases where tenant_id = '{tenantId}' and person_alias_guid = '{aliasGuid}'" ).Single()["is_kept_out"];
        }

        /// <summary>
        /// Runs the sync once and returns the list of people kept out that it sent.
        /// </summary>
        private static List<Guid> KeptOutBy( ChatPlatformConfiguration configuration, HttpStatusCode answer, out ChatPlatformSync.RunResult result, int missing = 0, bool isSuperseded = false )
        {
            var handler = new PlatformStandIn { KeptOutAnswer = answer, KeptOutMissing = missing, IsKeptOutSuperseded = isSuperseded };

            ChatPlatformConfigurationService.SaveChurchSettings( configuration, ChatPlatformConfigurationService.ChurchSettings.Keys );

            return Sent( handler, out result );
        }

        /// <summary>
        /// Runs the sync once, handed the settings as they were before the age was saved, as one
        /// that was already under way would be.
        /// </summary>
        private static ChatPlatformSync.RunResult RunOnce( PlatformStandIn handler )
        {
            using ( var rockContext = new RockContext() )
            {
                return ChatPlatformSync.Run( rockContext, Configuration(), false, handler );
            }
        }

        /// <summary>
        /// Writes the stored settings as another server's save would, past this one's cache.
        /// </summary>
        private static void StoreBehindTheCache( string json )
        {
            using ( var rockContext = new RockContext() )
            {
                Assert.AreEqual( 1, rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [Attribute] SET [DefaultValue] = @p0 WHERE [Key] = @p1 AND [EntityTypeQualifierColumn] = 'SystemSetting'", json, SystemSetting.CHAT_PLATFORM_CONFIGURATION ) );
            }
        }

        private static List<Guid> Sent( PlatformStandIn handler, out ChatPlatformSync.RunResult result )
        {
            result = RunOnce( handler );
            var sent = handler.Requests.Last( r => r.Path == KeptOutPath );

            var readAtUtc = DateTimeOffset.Parse( sent.ReadAt ).UtcDateTime;
            Assert.IsTrue( ( DateTime.UtcNow - readAtUtc ).Duration() < TimeSpan.FromMinutes( 5 ), "the list says when it was read" );

            return JObject.Parse( sent.Body )["p_people"].Select( g => ( Guid ) g ).ToList();
        }

        private static void SetAge( int personId, int years )
        {
            using ( var rockContext = new RockContext() )
            {
                new PersonService( rockContext ).Get( personId ).SetBirthDate( RockDateTime.Today.AddYears( -years ) );
                rockContext.SaveChanges();
            }
        }

        private static ChatPlatformConfiguration Configuration()
        {
            const string kid = "kid-run-test";

            return new ChatPlatformConfiguration
            {
                TenantId = Guid.NewGuid(),
                IsWanted = true,
                IsDoorOpen = true,
                ProjectUrl = ProjectUrl,
                PublishableKey = PublishableKey,
                Kid = kid,
                PrivateKey = CreatePrivateJwk( kid ),
                AreChatProfilesVisible = true,
                IsOpenDirectMessagingAllowed = true,
                ChatBadgeDataViewGuids = new List<Guid>()
            };
        }

        private static string CreatePrivateJwk( string kid )
        {
            using ( var ecdsa = ECDsa.Create( ECCurve.NamedCurves.nistP256 ) )
            {
                var key = new ECDsaSecurityKey( ecdsa ) { KeyId = kid };
                var jwk = JsonWebKeyConverter.ConvertFromECDsaSecurityKey( key );
                jwk.Kid = kid;
                jwk.Use = "sig";
                jwk.Alg = "ES256";
                return JsonConvert.SerializeObject( jwk );
            }
        }

        /// <summary>
        /// Counts what this thread reads of memberships.
        /// </summary>
        private sealed class MembershipReads : DbCommandInterceptor, IDisposable
        {
            private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;

            public MembershipReads()
            {
                DbInterception.Add( this );
            }

            public int Count { get; private set; }

            public override void ReaderExecuting( DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext )
            {
                if ( Thread.CurrentThread.ManagedThreadId == _threadId && command.CommandText.Contains( "[GroupMember]" ) )
                {
                    Count++;
                }
            }

            public void Dispose()
            {
                DbInterception.Remove( this );
            }
        }

        /// <summary>
        /// Answers each platform call by its path, the way the platform would, and records it.
        /// </summary>
        private sealed class PlatformStandIn : HttpMessageHandler
        {
            public List<RecordedRequest> Requests { get; } = new List<RecordedRequest>();

            /// <summary>
            /// How many of the people sent the platform answers that it does not hold.
            /// </summary>
            public int KeptOutMissing { get; set; }

            /// <summary>
            /// The highest identity marks a full copy brought, or null where the next one sets them.
            /// </summary>
            private Dictionary<string, long> _marks;

            /// <summary>
            /// Whether the call that names this Rock is never answered.
            /// </summary>
            public bool IsSetRockLost { get; set; }

            /// <summary>
            /// Whether the platform did what that call asks before its answer was lost.
            /// </summary>
            public bool IsSetRockDoneThoughLost { get; set; }

            /// <summary>
            /// Whether the platform records a full copy and its answer never arrives.
            /// </summary>
            public bool IsSubmitAnswerLost { get; set; }

            /// <summary>
            /// The last full copy recorded, as the platform tells of it with the next one.
            /// </summary>
            private string _previousOutcome = "null";

            /// <summary>
            /// The organization's Rock adds people and sends another copy, so a database saved before
            /// that is behind.
            /// </summary>
            public void RockGoesOn()
            {
                _marks = _marks.ToDictionary( m => m.Key, m => m.Value + 1 );
            }

            public bool IsKeptOutSuperseded { get; set; }

            /// <summary>
            /// How many more of those calls end in a deadlock.
            /// </summary>
            public int KeptOutDeadlocks { get; set; }

            public HttpStatusCode KeptOutAnswer { get; set; } = HttpStatusCode.OK;

            protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var path = request.RequestUri.AbsolutePath;
                var body = request.Content == null ? null : request.Content.ReadAsStringAsync().Result;
                var authorization = request.Headers.Authorization;

                Requests.Add( new RecordedRequest
                {
                    Path = path,
                    Body = body,
                    ReadAt = request.Headers.TryGetValues( "x-sync-read-at", out var readAt ) ? readAt.Single() : null,
                    Bearer = authorization != null && authorization.Scheme == "Bearer" ? authorization.Parameter : null
                } );

                string answer;

                if ( path == "/functions/v1/token-exchange" )
                {
                    answer = "{\"access_token\":\"" + ExchangedToken + "\",\"token_type\":\"bearer\",\"expires_in\":300}";
                }
                else if ( path == "/rest/v1/rpc/sync_submit" )
                {
                    var submissionId = request.Headers.GetValues( "x-sync-submission-id" ).First();
                    var marks = JsonConvert.DeserializeObject<Dictionary<string, long>>( request.Headers.GetValues( "x-sync-marks" ).Single() );
                    var isBehind = _marks != null && marks.Any( m => m.Value < _marks[m.Key] );
                    _marks = isBehind ? _marks : marks;

                    var outcome = "{\"submission_id\":\"" + submissionId + "\",\"status\":" + ( isBehind ? "\"refused\",\"error_code\":\"sync.marks_regressed\"" : "\"accepted\",\"error_code\":null" );
                    answer = outcome + ",\"previous_outcome\":" + _previousOutcome + ",\"sync_backoff_until\":null}";
                    _previousOutcome = outcome + ",\"drained_at\":null}";

                    if ( IsSubmitAnswerLost )
                    {
                        throw new HttpRequestException( "The connection was closed." );
                    }
                }
                else if ( path == "/rest/v1/rpc/chat_set_rock" )
                {
                    if ( !IsSetRockLost || IsSetRockDoneThoughLost )
                    {
                        _marks = null;
                    }

                    if ( IsSetRockLost )
                    {
                        throw new HttpRequestException( "The connection was closed." );
                    }

                    answer = new JObject { ["rock_identity"] = JObject.Parse( body )["p_rock_identity"] }.ToString( Formatting.None );
                }
                else if ( path == "/rest/v1/rpc/sync_status" )
                {
                    var submissionId = ( string ) JObject.Parse( body )["p_submission_id"];
                    answer = "{\"submission_id\":\"" + submissionId + "\",\"status\":\"applied\",\"error_code\":null,"
                        + "\"drained_at\":\"2026-09-28T10:00:00+00:00\"}";
                }
                else if ( path == KeptOutPath && KeptOutDeadlocks-- > 0 )
                {
                    return Task.FromResult( new HttpResponseMessage( HttpStatusCode.InternalServerError )
                    {
                        Content = new StringContent( "{\"code\":\"40P01\",\"message\":\"deadlock detected\"}", System.Text.Encoding.UTF8, "application/json" )
                    } );
                }
                else if ( path == KeptOutPath && KeptOutAnswer == HttpStatusCode.OK )
                {
                    answer = "{\"kept_out\":" + ( JObject.Parse( body )["p_people"].Count() - KeptOutMissing )
                        + ( IsKeptOutSuperseded ? ",\"superseded\":true}" : "}" );
                }
                else
                {
                    return Task.FromResult( new HttpResponseMessage( HttpStatusCode.NotFound ) );
                }

                return Task.FromResult( new HttpResponseMessage( HttpStatusCode.OK )
                {
                    Content = new StringContent( answer, System.Text.Encoding.UTF8, "application/json" )
                } );
            }
        }

        private sealed class RecordedRequest
        {
            public string Path { get; set; }

            public string Body { get; set; }

            public string ReadAt { get; set; }

            public string Bearer { get; set; }
        }

        #endregion Support
    }
}
