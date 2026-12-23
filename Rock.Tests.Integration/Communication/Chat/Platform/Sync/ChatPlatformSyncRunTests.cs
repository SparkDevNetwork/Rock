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

        private const string AccessPath = "/rest/v1/rpc/chat_access";

        private const string SubmitPath = "/rest/v1/rpc/sync_submit";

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
                        new[] { "/functions/v1/token-exchange", AccessPath, SubmitPath, "/rest/v1/rpc/sync_status", KeptOutPath },
                        handler.Requests.Select( r => r.Path ).ToList(),
                        "a run signs in once, asks how often chat was closed, submits once, reads its own outcome, and names whom the church's rules keep out" );

                    var exchange = handler.Requests[0];
                    var churchToken = exchange.Bearer;
                    Assert.IsFalse( string.IsNullOrEmpty( churchToken ), "the exchange carries the church's signed token" );
                    Assert.AreNotEqual( ExchangedToken, churchToken );

                    Assert.AreEqual( ExchangedToken, handler.Requests[1].Bearer,
                        "the submission carries the token the exchange granted, never the church's own" );
                    Assert.AreEqual( ExchangedToken, handler.Requests[2].Bearer, "as does the question before it" );
                    Assert.AreEqual( ExchangedToken, handler.Requests[3].Bearer,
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

        #region Until a copy is applied

        [TestMethod]
        public void SomebodyRemovedWhileACopyIsReadIsGoneFromTheOneThatFollowsIt()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                var moment = default( DateTimeOffset? );
                scene.Platform.OnSubmit = () =>
                {
                    scene.Platform.OnSubmit = null;
                    RemoveAndRequire( scene.Room, scene.Leaver );
                    moment = ChatPlatformSyncHelper.ReadProgress().RequiredSince;
                };

                Require();
                var progress = WaitUntilApplied();

                Assert.AreEqual( 2, scene.Copies.Count, "the first was read before they went, so one more follows, and only one" );
                Assert.IsTrue( scene.IsLeaverIn( scene.Copies[0] ) );
                Assert.IsFalse( scene.IsLeaverIn( scene.Copies[1] ) );
                Assert.IsTrue( progress.AppliedReadAt > moment, "it was read after they went" );
                Assert.AreEqual( Guid.Parse( scene.Copies[1].SubmissionId ), progress.SubmissionId );
                Assert.IsTrue( progress.IsAgeListTaken );
                Assert.IsNull( progress.Failure );
            }
        }

        [TestMethod]
        public void ACopyThePlatformWasTooBusyToTakeIsFollowedByOneItTakes()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Platform.AccessEpoch = 3;
                scene.Platform.BusyAnswers = 3;

                RemoveAndRequire( scene.Room, scene.Leaver );
                var progress = WaitUntilApplied();

                Assert.AreEqual( 4, scene.Copies.Count, "one was refused on each of its three attempts" );
                Assert.AreEqual( 1, scene.Copies.Take( 3 ).Select( c => c.SubmissionId + c.DoorEpoch + c.Body ).Distinct().Count(), "and was the same copy each time" );
                Assert.AreEqual( Guid.Parse( scene.Copies[3].SubmissionId ), progress.SubmissionId );
                Assert.IsNull( scene.Lists[0].AfterSubmission, "no copy had been applied when the first list was read" );
                Assert.AreEqual( scene.Copies[3].SubmissionId, scene.Lists.Last().AfterSubmission );
            }
        }

        [TestMethod]
        public void ACopyWhoseAnswerWasLostIsKnownToBeAppliedOnceThePlatformSaysSo()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Platform.AccessEpoch = 7;
                scene.Platform.IsSubmitAnswerLost = true;
                scene.Platform.IsPreviousApplied = true;
                scene.Platform.OnSubmit = () => scene.Platform.AccessEpoch = 8;

                scene.Start( false );
                RemoveAndRequire( scene.Room, scene.Leaver );
                var lost = Run( scene.Platform );

                Assert.IsTrue( lost.IsFailure );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince, "nobody knows yet that it arrived" );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().Failure, "and it says so" );
                Assert.AreEqual( 3, scene.Copies.Count );
                Assert.AreEqual( 1, scene.Copies.Select( c => c.SubmissionId + "/" + c.DoorEpoch ).Distinct().Count(), "every attempt carries the same markers" );
                Assert.AreEqual( "7", scene.Copies[0].DoorEpoch, "the closing it was read after, not the one there was when it was sent" );

                // The next copy is overtaken, so only what the platform says of the one before counts.
                scene.Platform.IsSubmitAnswerLost = false;
                scene.Platform.OnSubmit = null;
                scene.Platform.StatusAnswer = new JObject { ["status"] = "failed", ["error_code"] = "sync.superseded" };
                Run( scene.Platform );

                var progress = ChatPlatformSyncHelper.ReadProgress();
                Assert.AreEqual( Guid.Parse( scene.Copies[0].SubmissionId ), progress.SubmissionId, "the copy whose answer was lost" );
                Assert.AreEqual( scene.Copies[0].SubmissionId, scene.Lists.Last().AfterSubmission );
                Assert.IsTrue( progress.IsAgeListTaken );
                Assert.IsNotNull( progress.RequiredSince, "a newer copy was sent, and once it is applied the list belongs to the one before it" );

                scene.Platform.StatusAnswer = null;
                Run( scene.Platform );
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
                Assert.AreEqual( scene.Copies.Last().SubmissionId, scene.Lists.Last().AfterSubmission );
            }
        }

        [TestMethod]
        public void ARestartInTheMiddleOfACopyIsFollowedByAnotherOnceRockIsUp()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                RemoveAndRequire( scene.Room, scene.Leaver );

                // The process ends after it stored that it began and before it sent anything.
                ChatPlatformConfigurationService.BeginSyncCopy( ChatPlatformConfigurationService.Read().TenantId, new ChatSyncCopy { SubmissionId = Guid.NewGuid() } );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );

                scene.Start();
                ChatPlatformSyncHelper.FollowRequiredSync( true );
                var progress = WaitUntilApplied();

                Assert.AreEqual( 1, scene.Copies.Count );
                Assert.IsFalse( scene.IsLeaverIn( scene.Copies[0] ) );
                Assert.AreEqual( Guid.Parse( scene.Copies[0].SubmissionId ), progress.SubmissionId );
            }
        }

        [TestMethod]
        public void AnAgeListThatFailsFailsTheRunAndAnotherRunFollows()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Platform.KeptOutAnswer = HttpStatusCode.Forbidden;
                scene.Start( false );
                Require();
                var result = Run( scene.Platform );

                Assert.IsTrue( result.IsFailure, result.Message );
                var progress = ChatPlatformSyncHelper.ReadProgress();
                Assert.IsNotNull( progress.RequiredSince, "a copy without its list lets in whom the age keeps out" );
                Assert.AreEqual( Guid.Parse( scene.Copies[0].SubmissionId ), progress.SubmissionId, "the copy itself was applied" );
                Assert.IsFalse( progress.IsAgeListTaken );
                StringAssert.Contains( progress.Failure, "minimum age" );

                scene.Platform.KeptOutAnswer = HttpStatusCode.OK;
                scene.Start();
                ChatPlatformSyncHelper.FollowRequiredSync();
                Assert.IsTrue( WaitUntilApplied().IsAgeListTaken );
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().Failure );
                Assert.AreEqual( 1, scene.Copies.Count, "only the list was missing, so only the list is sent again" );
            }
        }

        /// <summary>
        /// A newer copy each time would begin the platform's work again each time, and none would ever
        /// be seen applied.
        /// </summary>
        [TestMethod]
        public void APlatformThatAlwaysTakesLongerThanARunWaitsIsSentOneCopyAndAskedAfterIt()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                // A run asks twenty times at most, and then ends.
                scene.Platform.ReadsUntilApplied = 23;

                RemoveAndRequire( scene.Room, scene.Leaver );
                var progress = WaitUntilApplied();

                Assert.AreEqual( 1, scene.Copies.Count );
                Assert.IsFalse( scene.IsLeaverIn( scene.Copies[0] ) );
                Assert.AreEqual( Guid.Parse( scene.Copies[0].SubmissionId ), progress.SubmissionId );
                Assert.AreEqual( scene.Copies[0].SubmissionId, scene.Lists.Last().AfterSubmission );
                Assert.IsTrue( progress.IsAgeListTaken );
                Assert.IsTrue( scene.Results.All( r => !r.IsFailure ), "waiting is no failure" );
                Assert.AreEqual( 5, scene.Results.Count, "one that sent it, three that found it waiting and one that found it applied" );
            }
        }

        /// <summary>
        /// Only a copy that holds the change and may still be applied is worth waiting for.
        /// </summary>
        [TestMethod]
        [DataRow( "failed", false )]
        [DataRow( "refused", false )]
        [DataRow( null, false )]
        [DataRow( "accepted", true )]
        [DataRow( "applied", true )]
        public void ACopyThatCannotCoverTheChangeIsFollowedByANewOne( string status, bool isOlderThanTheChange )
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                if ( !isOlderThanTheChange )
                {
                    Require();
                }

                var sent = new ChatSyncCopy { SubmissionId = Guid.NewGuid() };
                ChatPlatformConfigurationService.BeginSyncCopy( ChatPlatformConfigurationService.Read().TenantId, sent );
                if ( isOlderThanTheChange )
                {
                    Require();
                }

                scene.Platform.StatusAnswer = new JObject { ["submission_id"] = sent.SubmissionId.ToString(), ["status"] = status };
                Run( scene.Platform, true );

                Assert.AreEqual( 1, scene.Copies.Count );
                Assert.AreNotEqual( sent.SubmissionId.ToString(), scene.Copies[0].SubmissionId );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        [TestMethod]
        public void APlatformWithoutTheClosingsIsSyncedAsEver()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                RemoveAndRequire( scene.Room, scene.Leaver );
                WaitUntilApplied();

                Assert.AreEqual( 1, scene.Copies.Count );
                Assert.IsNull( scene.Copies[0].DoorEpoch, "it named no closing, so none is named to it" );
                Assert.IsFalse( scene.Results.Single().IsFailure, scene.Results.Single().Message );
            }
        }

        /// <summary>
        /// Urgent puts a copy ahead of other organizations' in the platform's queue, which the largest
        /// copy of all, the first, must never do, even where somebody or a change asked for it.
        /// </summary>
        [TestMethod]
        public void ARunAskedForIsUrgentOnlyOnceAFirstCopyWasApplied()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                scene.Platform.StatusAnswer = new JObject { ["status"] = "failed", ["error_code"] = "sync.superseded" };
                Run( scene.Platform, true );
                scene.Platform.StatusAnswer = null;
                Run( scene.Platform, true );
                Run( scene.Platform, true );
                Run( scene.Platform );

                CollectionAssert.AreEqual( new[] { null, null, "1", null }, scene.Copies.Select( c => c.Urgent ).ToList(),
                    "the first was not applied, so the second is still a first load, and the schedule is never urgent" );
            }
        }

        /// <summary>
        /// A copy covers what was saved before it began, so it must hold the settings of that moment
        /// and not those the run was started with.
        /// </summary>
        [TestMethod]
        public void ASettingSavedWhileTheRunSignsInIsInTheCopyThatCoversIt()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                scene.Platform.OnExchange = () =>
                {
                    scene.Platform.OnExchange = null;
                    var changed = ChatPlatformConfigurationService.Read();
                    changed.AreChatProfilesVisible = !changed.AreChatProfilesVisible;
                    ChatPlatformConfigurationService.SaveChurchSettings( changed, new[] { "AreChatProfilesVisible" } );
                };

                Run( scene.Platform );
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince, "the copy began after it was saved" );

                Run( scene.Platform );
                string People( RecordedRequest copy ) => JObject.Parse( copy.Body )["aliases"].ToString();
                Assert.AreEqual( People( scene.Copies[1] ), People( scene.Copies[0] ), "so it holds it" );
            }
        }

        /// <summary>
        /// A removal is stored a moment after the save it was in, and only Rock's memory holds it
        /// until then.
        /// </summary>
        [TestMethod]
        public void ARemovalARestartLostFromMemoryIsGoneFromTheCopyEveryStartRequires()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                scene.Fixture.DeleteMember( scene.Room, scene.Leaver );
                using ( var rockContext = new RockContext() )
                {
                    Thread.Sleep( 1000 );
                    ChatPlatformConfigurationService.Change( rockContext, stored => stored.SyncRequiredSince = null );
                }

                scene.Start();
                ChatPlatformSyncHelper.FollowRequiredSync( true );
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Copies.Count > 0, TimeSpan.FromSeconds( 20 ) ), "a start is followed by a copy" );
                WaitUntilApplied();

                Assert.IsFalse( scene.IsLeaverIn( scene.Copies.Single() ) );
            }
        }

        /// <summary>
        /// Taken for a platform that cannot count its closings, it would send a copy that can never
        /// open a closed chat.
        /// </summary>
        [TestMethod]
        public void ARunThatCannotLearnTheClosingSendsNothingAndIsStillWaitedFor()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                Require();
                scene.Platform.AccessFailure = "XX000";
                var result = Run( scene.Platform );

                Assert.IsTrue( result.IsFailure, result.Message );
                Assert.AreEqual( 0, scene.Copies.Count );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().Failure );
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().AppliedReadAt );

                scene.Platform.AccessFailure = null;
                Run( scene.Platform, true );
                Assert.AreEqual( 1, scene.Copies.Count, "the platform knows nothing of the one before, so it is not waited for" );
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        /// <summary>
        /// A copy that names an older closing cannot open chat, so it must never count for a request
        /// made after that closing.
        /// </summary>
        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void ChatClosedAndTurnedOnWhileARunLearnsTheClosingIsOpenedByACopyThatNamesTheNewOne( bool isLearnedFirst )
        {
            using ( var scene = new RequiredSyncScene() )
            {
                var moment = default( DateTimeOffset? );
                scene.Platform.AccessEpoch = 7;
                scene.Platform.IsAccessLearnedFirst = isLearnedFirst;
                scene.Platform.OnAccess = () =>
                {
                    scene.Platform.OnAccess = null;
                    scene.Platform.AccessEpoch = 8;
                    Require();
                    moment = ChatPlatformSyncHelper.ReadProgress().RequiredSince;
                };

                scene.Start( false );
                Run( scene.Platform );
                Assert.AreEqual( isLearnedFirst ? "7" : "8", scene.Copies.Single().DoorEpoch );

                scene.Start();
                ChatPlatformSyncHelper.FollowRequiredSync();
                var progress = WaitUntilApplied();

                Assert.AreEqual( "8", scene.Copies.Last().DoorEpoch );
                Assert.AreEqual( Guid.Parse( scene.Copies.Last().SubmissionId ), progress.SubmissionId );
                Assert.IsTrue( progress.AppliedReadAt > moment );
            }
        }

        /// <summary>
        /// The platform may lose a copy it took, and the hourly run that would replace it may be
        /// switched off.
        /// </summary>
        [TestMethod]
        [DataRow( 20, 0 )]
        [DataRow( 31, 1 )]
        public void ACopyNotAppliedAfterTheLongestWaitIsFollowedByANewOne( int minutes, int copies )
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                Require();
                ChatPlatformConfigurationService.BeginSyncCopy( ChatPlatformConfigurationService.Read().TenantId, new ChatSyncCopy { SubmissionId = Guid.NewGuid() } );
                using ( var rockContext = new RockContext() )
                {
                    ChatPlatformConfigurationService.Change( rockContext, stored =>
                    {
                        stored.SyncRequiredSince = stored.SyncRequiredSince.Value.AddMinutes( -minutes );
                        stored.LastSyncCopy.BeganAt = stored.LastSyncCopy.BeganAt.AddMinutes( -minutes );
                    } );
                }

                scene.Platform.StatusAnswer = new JObject { ["status"] = "accepted" };
                Run( scene.Platform, true );

                Assert.AreEqual( copies, scene.Copies.Count );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        [TestMethod]
        public void SignInsThatAreRefusedAgainAndAgainAreTriedLessAndLessOften()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Platform.IsSignInRefused = true;
                Require();
                Thread.Sleep( 5000 );

                // Waits of 0.1, 0.2, 0.4 seconds and so on leave room for six; ones that begin again, for dozens.
                var tries = scene.Results.Count;
                Assert.IsTrue( tries >= 2 && tries <= 8, "it was tried " + tries + " times" );
            }
        }

        [TestMethod]
        public void TenRequestsLeadToOneCopy()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                for ( var i = 0; i < 10; i++ )
                {
                    Require();
                }

                scene.Start();
                ChatPlatformSyncHelper.FollowRequiredSync();
                ChatPlatformSyncHelper.FollowRequiredSync();
                WaitUntilApplied();

                Assert.AreEqual( 1, scene.Copies.Count );
            }
        }

        [TestMethod]
        public void ARequestThatIsRolledBackAsksForNothing()
        {
            using ( new RequiredSyncScene() )
            using ( var rockContext = new RockContext() )
            {
                rockContext.WrapTransactionIf( () =>
                {
                    ChatPlatformSyncHelper.RequireSync( rockContext );
                    return false;
                } );

                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        [TestMethod]
        public void OnlyASettingTheFullCopyCarriesRequiresOne()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                var changed = ChatPlatformConfigurationService.Read();
                changed.AreGifsEnabled = !changed.AreGifsEnabled;
                changed.AreChatProfilesVisible = !changed.AreChatProfilesVisible;

                ChatPlatformConfigurationService.SaveChurchSettings( changed, new[] { "AreGifsEnabled", "IsOpenDirectMessagingAllowed" } );
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince, "nothing the copy carries changed" );

                ChatPlatformConfigurationService.SaveChurchSettings( changed, new[] { "AreChatProfilesVisible" } );
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        /// <summary>
        /// A clock that went back, or two asks within one tick, must never let a copy pass for one
        /// read after a change it does not hold.
        /// </summary>
        [TestMethod]
        public void ACopyBegunBeforeARequestNeverCoversItWhateverTheClockSays()
        {
            using ( var scene = new RequiredSyncScene() )
            {
                scene.Start( false );
                var tenantId = ChatPlatformConfigurationService.Read().TenantId;
                var ahead = DateTimeOffset.UtcNow.AddHours( 1 );
                var stored = ChatPlatformConfigurationService.Read();
                stored.LastSyncCopy = new ChatSyncCopy { SubmissionId = Guid.NewGuid(), BeganAt = ahead };
                using ( var rockContext = new RockContext() )
                {
                    ChatPlatformConfigurationService.Change( rockContext, s => s.LastSyncCopy = stored.LastSyncCopy );
                }

                Require();
                var required = ChatPlatformSyncHelper.ReadProgress().RequiredSince;
                Assert.IsTrue( required > ahead, "after the copy that had begun" );

                var copy = new ChatSyncCopy { SubmissionId = Guid.NewGuid() };
                ChatPlatformConfigurationService.BeginSyncCopy( tenantId, copy );
                Assert.IsTrue( copy.BeganAt > required, "and before the one that begins next" );
            }
        }

        #endregion Until a copy is applied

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
                    Assert.IsTrue( result.IsFailure, "somebody the list no longer keeps out, or now does, is still let in or kept out wrongly" );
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

                    Assert.IsNull( client.SendKeptOut( readAtUtc, new List<Guid> { alias } ).Problem );
                    Assert.IsTrue( IsKeptOut( platform, tenantId, alias ), "the list was not taken" );

                    StringAssert.Contains( client.SendKeptOut( readAtUtc.AddMinutes( -1 ), new List<Guid>() ).Problem, "later read time" );
                    Assert.IsTrue( IsKeptOut( platform, tenantId, alias ), "an older list let them back in" );

                    StringAssert.Contains( client.SendKeptOut( readAtUtc.AddSeconds( 1 ), new List<Guid> { alias, Guid.NewGuid() } ).Problem, "keeps out 1 of the 2 people sent" );

                    Assert.IsNull( client.SendKeptOut( readAtUtc.AddSeconds( 2 ), new List<Guid>() ).Problem );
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
        /// Takes one person out of a room and says, in the same transaction, that a full copy must
        /// follow.
        /// </summary>
        private static void RemoveAndRequire( Guid channelGuid, int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.WrapTransaction( () =>
                {
                    var service = new GroupMemberService( rockContext );
                    service.DeleteRange( service.Queryable().Where( m => m.Group.Guid == channelGuid && m.PersonId == personId ).ToList() );
                    rockContext.SaveChanges();
                    ChatPlatformSyncHelper.RequireSync( rockContext );
                } );
            }
        }

        private static void Require()
        {
            using ( var rockContext = new RockContext() )
            {
                ChatPlatformSyncHelper.RequireSync( rockContext );
            }
        }

        /// <summary>
        /// Waits until nothing waits for a full copy any more.
        /// </summary>
        private static ChatPlatformSyncHelper.SyncProgress WaitUntilApplied()
        {
            var progress = ChatPlatformSyncHelper.ReadProgress();
            for ( var i = 0; i < 600 && progress.RequiredSince.HasValue; i++ )
            {
                Thread.Sleep( 100 );
                progress = ChatPlatformSyncHelper.ReadProgress();
            }

            Assert.IsNull( progress.RequiredSince, "a full copy is still waited for: " + progress.Failure );

            return progress;
        }

        /// <summary>
        /// A church with one room and two people in it, a stand-in platform, and Rock running the
        /// full sync by itself whenever one is required.
        /// </summary>
        private sealed class RequiredSyncScene : IDisposable
        {
            private ChatPlatformSyncHelper.ImmediateSyncOverride _override;

            public RequiredSyncScene()
            {
                Fixture = new ChatSyncProjectionFixture();
                Room = Fixture.AddChannel( Fixture.SharedGroupTypeId, "Required room" );
                Leaver = Fixture.AddPerson( "Leaver" );
                Fixture.AddMember( Room, Leaver );
                Fixture.AddMember( Room, Fixture.AddPerson( "Stayer" ) );
                Fixture.StoreConfiguration( Configuration() );
                Start();
            }

            public ChatSyncProjectionFixture Fixture { get; }

            public PlatformStandIn Platform { get; } = new PlatformStandIn();

            public Guid Room { get; }

            public int Leaver { get; }

            private readonly List<ChatPlatformSync.RunResult> _results = new List<ChatPlatformSync.RunResult>();

            /// <summary>
            /// What each run Rock began by itself had to say, once the one under way has ended.
            /// </summary>
            public List<ChatPlatformSync.RunResult> Results
            {
                get
                {
                    lock ( _results )
                    {
                        return _results.ToList();
                    }
                }
            }

            public List<RecordedRequest> Copies => Platform.Requests.Where( r => r.Path == SubmitPath ).ToList();

            public List<RecordedRequest> Lists => Platform.Requests.Where( r => r.Path == KeptOutPath ).ToList();

            public bool IsLeaverIn( RecordedRequest copy )
            {
                return JObject.Parse( copy.Body )["members"].ToString().Contains( Fixture.PrimaryAliasGuid( Leaver ).ToString() );
            }

            /// <summary>
            /// Rock's process begins: what the one before it held in memory is gone.
            /// </summary>
            public void Start( bool isRunning = true )
            {
                _override?.Dispose();
                _override = ChatPlatformSyncHelper.OverrideImmediateSync( Platform );
                _override.ResendDelay = TimeSpan.FromMilliseconds( 100 );
                _override.RunRequiredSync = isRunning ? RunByItself : ( Action ) null;
            }

            private void RunByItself()
            {
                lock ( _results )
                {
                    // As Run Now does it, which is how Rock asks for one.
                    _results.Add( Run( Platform, true ) );
                }

                ChatPlatformSyncHelper.FollowRequiredSync( isRunEnded: true );
            }

            public void Dispose()
            {
                _override.Dispose();
                _ = Results;
                Fixture.Dispose();
            }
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
        /// Runs the sync once with the settings as they are stored, as the job does.
        /// </summary>
        private static ChatPlatformSync.RunResult Run( PlatformStandIn handler, bool isManualRun = false )
        {
            using ( var rockContext = new RockContext() )
            {
                return ChatPlatformSync.Run( rockContext, ChatPlatformConfigurationService.Read(), isManualRun, handler, _ => { } );
            }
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

            private readonly HashSet<string> _recorded = new HashSet<string>();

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
            /// How often the platform says it has closed chat, or null where it is one that cannot say.
            /// </summary>
            public long? AccessEpoch { get; set; }

            /// <summary>
            /// The database code the platform fails that question with, or null where it does not.
            /// </summary>
            public string AccessFailure { get; set; }

            /// <summary>
            /// What happens while it is asked, and whether its answer is from before that.
            /// </summary>
            public Action OnAccess { get; set; }

            public bool IsAccessLearnedFirst { get; set; }

            /// <summary>
            /// Whether the platform refuses the church's credential.
            /// </summary>
            public bool IsSignInRefused { get; set; }

            /// <summary>
            /// What happens in Rock while a run signs in.
            /// </summary>
            public Action OnExchange { get; set; }

            /// <summary>
            /// How many more full copies it is too busy to take.
            /// </summary>
            public int BusyAnswers { get; set; }

            /// <summary>
            /// Whether the copy before is told of as applied.
            /// </summary>
            public bool IsPreviousApplied { get; set; }

            /// <summary>
            /// What happens in Rock while a full copy is under way.
            /// </summary>
            public Action OnSubmit { get; set; }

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
            /// How often it must be asked after each full copy before it has applied it.
            /// </summary>
            public int ReadsUntilApplied { get; set; }

            /// <summary>
            /// What the acknowledgement says became of the submission before.
            /// </summary>
            public JObject PreviousOutcome { get; set; }

            protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var path = request.RequestUri.AbsolutePath;
                var body = request.Content == null ? null : request.Content.ReadAsStringAsync().Result;
                var authorization = request.Headers.Authorization;
                string Header( string name ) => request.Headers.TryGetValues( name, out var values ) ? values.Single() : null;

                Requests.Add( new RecordedRequest
                {
                    Path = path,
                    Body = body,
                    ReadAt = Header( "x-sync-read-at" ),
                    SubmissionId = Header( "x-sync-submission-id" ),
                    DoorEpoch = Header( "x-sync-door-epoch" ),
                    AfterSubmission = Header( "x-sync-after-submission" ),
                    Urgent = Header( "x-sync-urgent" ),
                    Bearer = authorization != null && authorization.Scheme == "Bearer" ? authorization.Parameter : null
                } );

                string answer;

                if ( path == "/functions/v1/token-exchange" && IsSignInRefused )
                {
                    return Task.FromResult( new HttpResponseMessage( HttpStatusCode.Unauthorized )
                    {
                        Content = new StringContent( "{\"error\":{\"code\":\"auth.invalid_token\"}}", System.Text.Encoding.UTF8, "application/json" )
                    } );
                }

                if ( path == AccessPath && ( AccessFailure != null || !AccessEpoch.HasValue ) )
                {
                    // The second is what a platform from before the question says of a function it lacks.
                    return Task.FromResult( new HttpResponseMessage( AccessFailure != null ? HttpStatusCode.InternalServerError : HttpStatusCode.NotFound )
                    {
                        Content = new StringContent( "{\"code\":\"" + ( AccessFailure ?? "PGRST202" ) + "\",\"message\":\"made up\"}", System.Text.Encoding.UTF8, "application/json" )
                    } );
                }

                if ( path == "/functions/v1/token-exchange" )
                {
                    OnExchange?.Invoke();
                    answer = "{\"access_token\":\"" + ExchangedToken + "\",\"token_type\":\"bearer\",\"expires_in\":300}";
                }
                else if ( path == AccessPath )
                {
                    var learned = AccessEpoch;
                    OnAccess?.Invoke();
                    answer = "{\"is_open\":true,\"reason\":null,\"epoch\":" + ( IsAccessLearnedFirst ? learned : AccessEpoch ) + ",\"settled\":true,\"service_ends_at\":null,\"rock_identity\":null}";
                }
                else if ( path == SubmitPath && BusyAnswers-- > 0 )
                {
                    return Task.FromResult( new HttpResponseMessage( ( HttpStatusCode ) 422 )
                    {
                        Content = new StringContent( "{\"status\":\"refused\",\"error_code\":\"sync.busy\",\"previous_outcome\":null,\"sync_backoff_until\":null}", System.Text.Encoding.UTF8, "application/json" )
                    } );
                }
                else if ( path == SubmitPath )
                {
                    OnSubmit?.Invoke();

                    var submissionId = request.Headers.GetValues( "x-sync-submission-id" ).First();
                    var marks = JsonConvert.DeserializeObject<Dictionary<string, long>>( request.Headers.GetValues( "x-sync-marks" ).Single() );
                    var isBehind = _marks != null && marks.Any( m => m.Value < _marks[m.Key] );
                    _marks = isBehind ? _marks : marks;

                    if ( !isBehind )
                    {
                        _recorded.Add( submissionId );
                    }

                    var outcome = "{\"submission_id\":\"" + submissionId + "\",\"status\":" + ( isBehind ? "\"refused\",\"error_code\":\"sync.marks_regressed\"" : "\"accepted\",\"error_code\":null" );
                    answer = outcome + ",\"previous_outcome\":" + ( PreviousOutcome?.ToString() ?? _previousOutcome ) + ",\"sync_backoff_until\":null}";
                    _previousOutcome = ( IsPreviousApplied && !isBehind ? outcome.Replace( "accepted", "applied" ) : outcome ) + ",\"drained_at\":null}";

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
                    var reads = Requests.Count( r => r.Path == path && r.Body == body );

                    // It knows nothing of one that never reached it, or that it was too busy to take.
                    answer = StatusAnswer?.ToString()
                        ?? ( !_recorded.Contains( submissionId ) ? "null"
                            : "{\"submission_id\":\"" + submissionId + "\",\"status\":\"" + ( reads > ReadsUntilApplied ? "applied" : "accepted" ) + "\",\"error_code\":null,"
                                + "\"drained_at\":\"2026-09-28T10:00:00+00:00\"}" );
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

            public string SubmissionId { get; set; }

            public string DoorEpoch { get; set; }

            public string AfterSubmission { get; set; }

            public string Urgent { get; set; }

            public string Bearer { get; set; }
        }

        #endregion Support
    }
}
