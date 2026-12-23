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
        /// chat, until somebody says that chat may go on from it.
        /// </summary>
        [TestMethod]
        public void ARockRestoredFromABackupPausesChatUntilSomebodySaysItMayGoOn()
        {
            var storedSetting = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

            try
            {
                using ( var fixture = new ChatSyncProjectionFixture() )
                {
                    fixture.AddMember( fixture.AddChannel( fixture.SharedGroupTypeId, "Restored channel" ), fixture.AddPerson( "Restored" ) );
                    fixture.StoreConfiguration( Configuration() );
                    var handler = new PlatformStandIn { SubmitRefusal = "sync.marks_regressed" };

                    var refused = Run( handler );
                    Assert.IsTrue( refused.IsFailure );
                    StringAssert.Contains( refused.Message, "restored from a backup" );
                    Assert.IsFalse( handler.Requests.Any( r => r.Path == KeptOutPath ), "nothing more is said from it" );
                    Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State );

                    Assert.IsTrue( ChatPlatformConfigurationService.SaveDatabaseIdentity() );
                    Run( handler );
                    Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State, "somebody answered, and the platform catches up over the next runs" );

                    handler.IsSubmitAnswerLost = true;
                    Run( handler );
                    handler.IsSubmitAnswerLost = false;
                    Run( handler );
                    Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State, "a copy whose answer never arrived was this Rock's own too" );
                    var backup = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

                    handler.SubmitRefusal = null;
                    Assert.IsFalse( Run( handler ).IsFailure );
                    Assert.IsNull( ChatPlatformConfigurationService.Read().SubmissionsSinceRestore, "a later restore is asked about again" );

                    // The backup was taken while the platform still refused, after somebody had answered.
                    SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, backup );
                    handler.SubmitRefusal = "sync.marks_regressed";
                    Run( handler );
                    Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State, "what they answered was about an earlier restore" );
                }
            }
            finally
            {
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, storedSetting );
            }
        }

        /// <summary>
        /// One bad row refuses every copy, so staff must be able to find it. Whoever reads the job's
        /// result may not be allowed to know of the group, so it says which record and never its name.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void ARunWhoseCopyWasRefusedForARowNamesTheRecordByKindAndIdAndNeverByName( bool isPrevious )
        {
            var storedSetting = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

            try
            {
                using ( var fixture = new ChatSyncProjectionFixture() )
                {
                    var personId = fixture.AddPerson( "HiddenSurname" );
                    var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Hidden room", g => g.IsArchived = true );
                    int groupId;
                    using ( var rockContext = new RockContext() )
                    {
                        groupId = new GroupService( rockContext ).AsNoFilter().Where( g => g.Guid == channel ).Select( g => g.Id ).Single();
                    }

                    ChatPlatformConfigurationService.SaveChurchSettings( Configuration(), ChatPlatformConfigurationService.ChurchSettings.Keys );
                    var refusal = new JObject
                    {
                        ["submission_id"] = Guid.NewGuid().ToString(),
                        ["status"] = "failed",
                        ["error_code"] = "sync.bad_row",
                        ["error_detail"] = $"members row 7 (key {channel} {fixture.PrimaryAliasGuid( personId )}): is_leader is not a boolean"
                    };

                    var handler = new PlatformStandIn { StatusAnswer = refusal };
                    if ( isPrevious )
                    {
                        // This copy is still waiting, so the run reports what became of the one before.
                        handler.PreviousOutcome = refusal;
                        handler.StatusAnswer = new JObject { ["status"] = "accepted" };
                    }

                    var result = RunOnce( handler );

                    Assert.IsTrue( result.IsFailure, result.Message );
                    StringAssert.Contains( result.Message, "is_leader is not a boolean" );
                    StringAssert.Contains( result.Message, $"(group {groupId}, person {personId})" );
                    Assert.IsFalse( result.Message.Contains( "Hidden" ), result.Message );
                }
            }
            finally
            {
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, storedSetting );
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

        /// <summary>
        /// A row a real platform refuses, told by the run that sent it, whether its answer arrived or
        /// was lost and the copy sent again after the platform had refused it.
        /// </summary>
        [TestMethod]
        [TestCategory( "ChatPlatformEndToEnd" )]
        [DataRow( false )]
        [DataRow( true )]
        public void ARowARealPlatformRefusesFailsTheRunAndIsNamedEvenWhereTheFirstAnswerWasLost( bool isAnswerLost )
        {
            var platform = LocalChatPlatform.FromEnvironment();

            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var configuration = platform.ProvisionChurch();
                fixture.StoreConfiguration( configuration );

                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Hidden room" );
                var personId = fixture.AddPerson( "HiddenSurname" );
                fixture.AddMember( channel, personId );

                var road = new RoadWithABadRow( platform, fixture.PrimaryAliasGuid( personId ), isAnswerLost );
                ChatPlatformSync.RunResult result;
                using ( var rockContext = new RockContext() )
                {
                    result = ChatPlatformSync.Run( rockContext, configuration, true, road );
                }

                TestContext.WriteLine( result.Message );
                Assert.AreEqual( isAnswerLost ? 2 : 1, road.Submissions );
                Assert.IsTrue( result.IsFailure, result.Message );
                StringAssert.Contains( result.Message, "nick_name is blank (person " + personId + ")" );
                Assert.IsFalse( result.Message.Contains( "Hidden" ), result.Message );
            }
        }

        #region Support

        /// <summary>
        /// The road to a real platform. It blanks one person's name in the copy, which the platform
        /// refuses and Rock no longer sends by itself, waits until the platform has refused it, and
        /// can then lose the answer.
        /// </summary>
        private sealed class RoadWithABadRow : DelegatingHandler
        {
            private readonly LocalChatPlatform _platform;

            private readonly Guid _aliasGuid;

            private readonly bool _isAnswerLost;

            public RoadWithABadRow( LocalChatPlatform platform, Guid aliasGuid, bool isAnswerLost ) : base( new HttpClientHandler() )
            {
                _platform = platform;
                _aliasGuid = aliasGuid;
                _isAnswerLost = isAnswerLost;
            }

            public int Submissions { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                if ( !request.RequestUri.AbsolutePath.EndsWith( "/sync_submit" ) )
                {
                    return await base.SendAsync( request, cancellationToken );
                }

                Submissions++;
                var body = JsonConvert.DeserializeObject<JObject>( await request.Content.ReadAsStringAsync(), new JsonSerializerSettings { DateParseHandling = DateParseHandling.None } );
                body["aliases"].Single( r => ( Guid ) r[0] == _aliasGuid )[2] = string.Empty;
                request.Content = new StringContent( body.ToString( Formatting.None ), System.Text.Encoding.UTF8, "text/plain" );

                var response = await base.SendAsync( request, cancellationToken );
                if ( Submissions > 1 )
                {
                    return response;
                }

                // By hand, since a local stack's seed switches the drain's schedule off. More than one
                // pass, since another church's copy may be waiting there too.
                var submissionId = request.Headers.GetValues( "x-sync-submission-id" ).Single();
                var isDrained = false;
                for ( var pass = 0; pass < 20 && !isDrained; pass++ )
                {
                    _platform.RunSql( "select private.chat_sync_drain()" );
                    isDrained = ( string ) _platform.RunSql( $"select status::text as status from private.chat_sync_history where submission_id = '{submissionId}'" ).Single()["status"] != "accepted";
                }

                Assert.IsTrue( isDrained, "the platform never reached the copy" );

                if ( _isAnswerLost )
                {
                    response.Dispose();
                    throw new HttpRequestException( "the answer was lost" );
                }

                return response;
            }
        }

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
            /// Why the platform refuses the full copy, or null where it takes it.
            /// </summary>
            public string SubmitRefusal { get; set; }

            /// <summary>
            /// Whether the platform records a full copy and its answer never arrives.
            /// </summary>
            public bool IsSubmitAnswerLost { get; set; }

            /// <summary>
            /// The last full copy recorded, as the platform tells of it with the next one.
            /// </summary>
            private string _previousOutcome = "null";

            public bool IsKeptOutSuperseded { get; set; }

            /// <summary>
            /// How many more of those calls end in a deadlock.
            /// </summary>
            public int KeptOutDeadlocks { get; set; }

            public HttpStatusCode KeptOutAnswer { get; set; } = HttpStatusCode.OK;

            /// <summary>
            /// What became of the submission, or null where it was applied.
            /// </summary>
            public JObject StatusAnswer { get; set; }

            /// <summary>
            /// What the acknowledgement says became of the submission before.
            /// </summary>
            public JObject PreviousOutcome { get; set; }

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
                    var outcome = "{\"submission_id\":\"" + submissionId + "\",\"status\":" + ( SubmitRefusal == null ? "\"accepted\",\"error_code\":null" : "\"refused\",\"error_code\":\"" + SubmitRefusal + "\"" );
                    answer = outcome + ",\"previous_outcome\":" + ( PreviousOutcome?.ToString() ?? _previousOutcome ) + ",\"sync_backoff_until\":null}";
                    _previousOutcome = outcome + ",\"drained_at\":null}";

                    if ( IsSubmitAnswerLost )
                    {
                        throw new HttpRequestException( "The connection was closed." );
                    }
                }
                else if ( path == "/rest/v1/rpc/sync_status" )
                {
                    var submissionId = ( string ) JObject.Parse( body )["p_submission_id"];
                    answer = StatusAnswer?.ToString() ?? "{\"submission_id\":\"" + submissionId + "\",\"status\":\"applied\",\"error_code\":null,"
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
