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
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Configuration;
using Rock.Configuration.ConnectedServices;
using Rock.Data;
using Rock.Enums.Configuration;
using Rock.Jobs;
using Rock.Model;
using Rock.SystemKey;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.TestFramework;
using Rock.Web;
using Rock.Web.Cache;

using RecordedRequest = Rock.Tests.Integration.Communication.Chat.Platform.Sync.RecordedRequest;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Enabling chat, turning it off and on, and going on after a move or a restore: what is saved, what
    /// the platform is told and in which order.
    /// </summary>
    [TestClass]
    public class ChatLifecycleTests : DatabaseTestsBase
    {
        #region Off and on

        [TestMethod]
        public void TurnedOffNobodyGetsInAndItIsOffOnceThePlatformSaysNothingIsLeft()
        {
            using ( var scene = new Scene() )
            {
                Assert.AreEqual( ChatState.Off, scene.Press( ChatLifecycle.TurnOffAsync ).State );

                Assert.IsFalse( scene.Platform.IsOpen );
                Assert.AreEqual( 2, scene.Count( SyncPlatformStandIn.ClosePath ), "the first answer said that calls from before it may still run" );
                Assert.IsFalse( Saved().IsOpenToPeople );
                Assert.AreEqual( 1, Saved().DoorEpoch );
                Assert.AreEqual( 0, ActiveJobs() );

                Assert.AreEqual( ChatState.Off, scene.Press( ChatLifecycle.TurnOffAsync ).State, "pressed twice" );
                Assert.AreEqual( 1, Saved().DoorEpoch );
            }
        }

        [TestMethod]
        public void TurnedOffWhileThePlatformCannotBeReachedRockLetsNobodyInAndGoesOnClosing()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.LostPaths.Add( SyncPlatformStandIn.ClosePath );

                var pressed = scene.Press( ChatLifecycle.TurnOffAsync );
                Assert.IsTrue( pressed.IsSuccess );
                Assert.AreEqual( ChatState.Closing, pressed.State );
                Assert.IsNotNull( Saved().DoorFailure );
                Assert.IsFalse( Saved().IsOpenToPeople );

                scene.Platform.LostPaths.Clear();
                Assert.IsFalse( Step().IsDone );
                Assert.IsTrue( Step().IsDone );
                Assert.AreEqual( ChatState.Off, Saved().State );
                Assert.IsNull( Saved().DoorFailure );
            }
        }

        /// <summary>
        /// The copy the platform holds may be from before somebody was removed.
        /// </summary>
        [TestMethod]
        public void TurnedOnItOpensOnlyWithACopyReadAfterThePress()
        {
            using ( var scene = new Scene() )
            {
                Assert.IsFalse( scene.Run().IsFailure );
                scene.Press( ChatLifecycle.TurnOffAsync );
                scene.Fixture.DeleteMember( scene.Room, scene.Leaver );

                Assert.AreEqual( ChatState.Opening, scene.Press( ChatLifecycle.TurnOnAsync ).State );
                Assert.AreEqual( 2, ActiveJobs() );
                Assert.IsNotNull( Saved().SyncRequiredSince );
                Step();
                Assert.AreEqual( 0, scene.Count( SyncPlatformStandIn.OpenPath ), "the copy from before the press opens nothing" );

                Assert.IsFalse( scene.Run().IsFailure );
                Step();
                Assert.AreEqual( ChatState.On, Saved().State );

                var copy = scene.Platform.Requests.Last( r => r.Path == SyncPlatformStandIn.SubmitPath );
                Assert.AreEqual( "1", copy.DoorEpoch );
                Assert.IsFalse( copy.Body.Contains( scene.Fixture.PrimaryAliasGuid( scene.Leaver ).ToString() ) );
                StringAssert.Contains( scene.Platform.Requests.Single( r => r.Path == SyncPlatformStandIn.OpenPath ).Body, copy.SubmissionId );
            }
        }

        [TestMethod]
        public void TurnedOnWhileSessionsFromBeforeStillLastItOpensOnceTheyEnded()
        {
            using ( var scene = new Scene() )
            {
                scene.Press( ChatLifecycle.TurnOffAsync );
                scene.Press( ChatLifecycle.TurnOnAsync );
                Assert.IsFalse( scene.Run().IsFailure );

                scene.Platform.SessionsEndingSeconds = 120;
                var step = Step();
                Assert.IsFalse( step.IsDone );
                Assert.AreEqual( TimeSpan.FromSeconds( 120 ), step.After );
                Assert.AreEqual( ChatState.Opening, Saved().State );
                Assert.IsNull( Saved().DoorFailure, "waiting is no failure" );

                scene.Platform.SessionsEndingSeconds = null;
                Assert.IsTrue( Step().IsDone );
                Assert.AreEqual( ChatState.On, Saved().State );
            }
        }

        /// <summary>
        /// The platform was never told that chat was turned off, so it would still take the sessions from
        /// before, and the closing comes first.
        /// </summary>
        [TestMethod]
        public void TurnedOnBeforeTheClosingArrivedItClosesFirst()
        {
            using ( var scene = new Scene() )
            {
                using ( var context = new RockContext() )
                {
                    // As the press leaves it where its server stops at once.
                    ChatPlatformConfigurationService.Change( context, stored => stored.IsWanted = false );
                }

                scene.Platform.LostPaths.Add( SyncPlatformStandIn.ClosePath );
                Assert.AreEqual( ChatState.Opening, scene.Press( ChatLifecycle.TurnOnAsync ).State );
                scene.Platform.LostPaths.Clear();

                Step();
                Assert.IsFalse( scene.Platform.IsOpen );
                Assert.IsFalse( scene.Run().IsFailure );
                Step();
                Assert.AreEqual( ChatState.On, Saved().State );
                scene.AssertOrder( SyncPlatformStandIn.ClosePath, SyncPlatformStandIn.SubmitPath, SyncPlatformStandIn.OpenPath );
            }
        }

        /// <summary>
        /// Another copy replaced this one before it was applied, so nothing the platform holds may open
        /// chat until a new one is there.
        /// </summary>
        [TestMethod]
        public void ACopyReplacedByAnotherIsFollowedByANewOneAndOpensNothing()
        {
            using ( var scene = new Scene() )
            {
                scene.Press( ChatLifecycle.TurnOffAsync );
                scene.Press( ChatLifecycle.TurnOnAsync );

                scene.Platform.CopyFailure = "sync.superseded";
                scene.Run();
                Step();
                Assert.AreEqual( ChatState.Opening, Saved().State );
                Assert.IsNotNull( Saved().SyncRequiredSince, "a new copy is still asked for" );
                Assert.AreEqual( 0, scene.Count( SyncPlatformStandIn.OpenPath ) );

                scene.Platform.CopyFailure = null;
                Assert.IsFalse( scene.Run().IsFailure );
                Step();
                Assert.AreEqual( ChatState.On, Saved().State );
            }
        }

        [TestMethod]
        public void ARefusalOfTheProofAsksForANewCopy()
        {
            using ( var scene = new Scene() )
            {
                scene.Press( ChatLifecycle.TurnOffAsync );
                scene.Press( ChatLifecycle.TurnOnAsync );
                scene.Run();
                Assert.IsNull( Saved().SyncRequiredSince );

                scene.Platform.AccessEpoch++;
                Assert.IsTrue( Step().IsDone );

                Assert.AreEqual( ChatState.Opening, Saved().State );
                Assert.IsNotNull( Saved().SyncRequiredSince );
            }
        }

        [TestMethod]
        public void ASubscriptionThatEndsPutsChatToSleepAndRenewedItOpensWithANewCopy()
        {
            using ( var scene = new Scene() )
            {
                Assert.IsFalse( scene.Run().IsFailure );

                scene.Platform.ServiceEndsAt = DateTimeOffset.UtcNow.AddMinutes( -1 );
                Assert.IsTrue( scene.Run().IsFailure );
                Assert.AreEqual( ChatState.Ended, Saved().State );
                Assert.AreEqual( 0, ActiveJobs() );
                Assert.AreEqual( 1, scene.Count( SyncPlatformStandIn.SubmitPath ), "nothing is sent once it ended" );

                StringAssert.Contains( scene.Press( ChatLifecycle.TurnOnAsync ).Message, "has ended" );
                Assert.IsFalse( Step().IsDone, "Rock keeps asking" );

                // A renewal opens nothing by itself.
                scene.Platform.ServiceEndsAt = null;
                scene.Platform.IsOpen = false;
                scene.Platform.AccessEpoch = 1;
                Step();
                Assert.AreEqual( ChatState.Opening, Saved().State );
                Assert.AreEqual( 2, ActiveJobs() );
                Assert.IsFalse( scene.Run().IsFailure );
                Step();
                Assert.AreEqual( ChatState.On, Saved().State );
            }
        }

        [TestMethod]
        public void OnlyARockAdministratorMayDoAnyOfIt()
        {
            using ( var scene = new Scene() )
            using ( var context = new RockContext() )
            {
                var member = new PersonService( context ).Get( scene.Leaver );
                var before = Stored();

                foreach ( var person in new[] { member, null } )
                {
                    foreach ( var press in new Func<Person, Task<LifecycleResult>>[]
                    {
                        ChatLifecycle.TurnOffAsync,
                        ChatLifecycle.TurnOnAsync,
                        ChatLifecycle.ConfirmMovedAsync,
                        by => ChatLifecycle.EnableAsync( new ChatSetup { OperationId = Guid.NewGuid() }, by, CancellationToken.None )
                    } )
                    {
                        var refused = press( person ).GetAwaiter().GetResult();
                        Assert.IsFalse( refused.IsSuccess );
                        Assert.AreEqual( ChatLifecycle.NotAdministratorMessage, refused.Message );
                    }
                }

                Assert.AreEqual( before, Stored() );
                Assert.AreEqual( 0, scene.Platform.Requests.Count );
            }
        }

        #endregion Off and on

        #region A Rock that moved, was restored or is another

        /// <summary>
        /// The platform does not ask for this order, so only Rock keeps it: closed before the name
        /// changes, and opened with a copy read after that alone.
        /// </summary>
        [TestMethod]
        public void ConfirmedAfterARestoreItClosesThenNamesThisRockThenCopiesThenOpens()
        {
            using ( var scene = new Scene() )
            {
                Assert.IsFalse( scene.Run().IsFailure );
                scene.Platform.RockGoesOn();
                Assert.IsTrue( scene.Run().IsFailure );
                Assert.AreEqual( ChatState.Paused, Saved().State );
                scene.Platform.Requests.Clear();

                Assert.AreEqual( ChatState.Opening, scene.Press( ChatLifecycle.ConfirmMovedAsync ).State );
                Step();
                Assert.AreEqual( 0, scene.Count( SyncPlatformStandIn.OpenPath ), "the copy applied before the confirmation opens nothing" );
                Assert.IsFalse( scene.Platform.IsOpen );
                Assert.IsNotNull( Saved().SyncRequiredSince );

                Assert.IsFalse( scene.Run().IsFailure );
                Step();
                Assert.AreEqual( ChatState.On, Saved().State );
                scene.AssertOrder( SyncPlatformStandIn.ClosePath, SyncPlatformStandIn.SetRockPath, SyncPlatformStandIn.SubmitPath, SyncPlatformStandIn.OpenPath );
            }
        }

        [TestMethod]
        [DataRow( SyncPlatformStandIn.ClosePath, 0 )]
        [DataRow( SyncPlatformStandIn.SetRockPath, 1 )]
        public void AConfirmationThePlatformDidNotTakeLeavesChatPaused( string lost, int namings )
        {
            using ( var scene = new Scene() )
            {
                scene.Run();
                scene.Platform.RockGoesOn();
                scene.Run();
                scene.Platform.LostPaths.Add( lost );

                var pressed = scene.Press( ChatLifecycle.ConfirmMovedAsync );
                Assert.IsFalse( pressed.IsSuccess );
                Assert.AreEqual( ChatState.Paused, pressed.State );
                Assert.AreEqual( namings, scene.Count( SyncPlatformStandIn.SetRockPath ), "it is never named while chat may be open" );

                scene.Platform.LostPaths.Clear();
                Assert.AreEqual( ChatState.Opening, scene.Press( ChatLifecycle.ConfirmMovedAsync ).State );
            }
        }

        [TestMethod]
        public void ARestoreClosesChatOnThePlatformWithoutBeingAsked()
        {
            using ( var scene = new Scene() )
            {
                scene.Run();
                scene.Platform.RockGoesOn();
                scene.Run();
                Assert.AreEqual( ChatState.Paused, Saved().State );

                Step();

                Assert.IsFalse( scene.Platform.IsOpen, "the people removed since the backup are still out, and nobody else gets in" );
                Assert.AreEqual( ChatState.Paused, Saved().State );
            }
        }

        /// <summary>
        /// An old server left running after a move would send the people it still knows.
        /// </summary>
        [TestMethod]
        public void ARockThePlatformNoLongerListensToSendsNothingMoreAndNeverClosesTheOthersChat()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.RockIdentity = "NEW-SQL/Rock";

                var run = scene.Run();
                Assert.IsTrue( run.IsFailure );
                Assert.AreEqual( 0, scene.Count( SyncPlatformStandIn.SubmitPath ) );
                Assert.AreEqual( ChatState.Paused, Saved().State );
                StringAssert.Contains( run.Message, ChatPlatformConfiguration.HeldByAnotherRockSentence );

                scene.Platform.Requests.Clear();
                using ( ChatSyncProjectionFixture.InsideRequest() )
                {
                    scene.Fixture.DeleteMember( scene.Room, scene.Leaver );
                }

                Assert.IsTrue( scene.Override.WaitForPushes( TimeSpan.FromSeconds( 10 ) ) );
                Step();
                StringAssert.Contains( scene.Press( ChatLifecycle.TurnOffAsync ).Message, "another" );
                Assert.AreEqual( 0, scene.Platform.Requests.Count, "neither a removal nor a closing is this Rock's to send" );
                Assert.IsTrue( scene.Platform.IsOpen );

                Assert.AreEqual( ChatState.Opening, scene.Press( ChatLifecycle.ConfirmMovedAsync ).State, "a Rock administrator may take chat back" );
                Assert.AreEqual( ChatPlatformConfigurationService.ReadDatabaseIdentity(), scene.Platform.RockIdentity );
            }
        }

        [TestMethod]
        public void AnOrganizationThatNamesNoRockIsOursAndIsNamedOnceACopyWasTaken()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.RockIdentity = null;

                Assert.IsFalse( scene.Run().IsFailure );

                Assert.AreEqual( ChatPlatformConfigurationService.ReadDatabaseIdentity(), scene.Platform.RockIdentity );
                scene.AssertOrder( SyncPlatformStandIn.SubmitPath, SyncPlatformStandIn.SetRockPath );
                Assert.AreEqual( ChatState.On, Saved().State );
            }
        }

        /// <summary>
        /// A copy of the database on a test server holds the live organization's key.
        /// </summary>
        [TestMethod]
        public void ATestCopyNeverTouchesTheLiveChat()
        {
            using ( var scene = new Scene() )
            {
                using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "TEST-SQL/RockCopy" ) )
                {
                    Assert.AreEqual( ChatState.Paused, Saved().State );
                    Assert.IsTrue( Step().IsDone );
                    Assert.IsFalse( scene.Press( ChatLifecycle.TurnOffAsync ).IsSuccess );
                    Assert.IsFalse( scene.Press( ChatLifecycle.TurnOnAsync ).IsSuccess );
                    Assert.AreEqual( 0, scene.Platform.Requests.Count );
                }

                Assert.AreEqual( ChatState.On, Saved().State );
            }
        }

        #endregion A Rock that moved, was restored or is another

        #region Enabling

        [TestMethod]
        public void EnabledItIsSavedAtOnceAndOpensWithTheFirstCopy()
        {
            using ( var scene = new Scene( isSetUp: false ) )
            {
                var setup = scene.Setup();

                Assert.AreEqual( ChatState.Opening, scene.Enable( setup ).State );

                var saved = Saved();
                Assert.AreEqual( 18, saved.MinimumAge );
                Assert.IsTrue( saved.AreChatProfilesVisible );
                Assert.IsTrue( saved.IsOpenDirectMessagingAllowed );
                Assert.IsTrue( saved.AreLinkPreviewsEnabled );
                Assert.IsFalse( saved.IsMissedEmailEnabled );
                Assert.IsFalse( saved.AreGifsEnabled );
                Assert.IsFalse( saved.IsAiConnectionAllowed );
                Assert.IsNotNull( saved.SyncRequiredSince );
                Assert.AreEqual( 2, ActiveJobs() );

                var asked = JObject.Parse( scene.Spark.Requests.Single().Body );
                Assert.AreEqual( setup.OperationId, ( Guid ) asked["operationId"] );
                Assert.AreEqual( ChatPlatformConfigurationService.ReadDatabaseIdentity(), ( string ) asked["rockIdentity"] );

                Assert.IsFalse( scene.Run().IsFailure );
                Step();
                Assert.AreEqual( ChatState.On, Saved().State );

                Assert.IsTrue( scene.Enable( scene.Setup() ).IsSuccess, "a page opened before joins what is there" );
                Assert.AreEqual( 1, scene.Spark.Requests.Count );
            }
        }

        [TestMethod]
        public void PressedTwiceAtOnceItAsksSparkOnce()
        {
            using ( var scene = new Scene( isSetUp: false ) )
            using ( var context = new RockContext() )
            {
                var by = ChatSyncProjectionFixture.RockAdministrator( context );
                scene.Spark.Delay = TimeSpan.FromMilliseconds( 500 );

                var first = ChatLifecycle.EnableAsync( scene.Setup(), by, CancellationToken.None );
                var second = ChatLifecycle.EnableAsync( scene.Setup(), by, CancellationToken.None );

                Assert.IsTrue( first.GetAwaiter().GetResult().IsSuccess );
                Assert.IsTrue( second.GetAwaiter().GetResult().IsSuccess );
                Assert.AreEqual( 1, scene.Spark.Requests.Count );
            }
        }

        /// <summary>
        /// Whatever Spark does, a press that fails leaves Rock as it was and may be made again, and it is
        /// the same setup to Spark.
        /// </summary>
        [TestMethod]
        [DataRow( "lost" )]
        [DataRow( "slow" )]
        [DataRow( "refused" )]
        [DataRow( "garbage" )]
        public void EnablingThatFailsChangesNothingAndMayBePressedAgain( string failure )
        {
            using ( var scene = new Scene( isSetUp: false ) )
            {
                var setup = scene.Setup();
                scene.Spark.Failure = failure;

                var refused = scene.Enable( setup );
                Assert.IsFalse( refused.IsSuccess );
                Assert.IsTrue( refused.Message.IsNotNullOrWhiteSpace() );
                Assert.AreEqual( ChatState.NotSetUp, refused.State );
                Assert.AreEqual( 0, ActiveJobs() );

                using ( var context = new RockContext() )
                {
                    Assert.IsFalse( new GroupTypeService( context ).Get( scene.TypeId ).IsChatAllowed );
                }

                scene.Spark.Failure = null;
                Assert.AreEqual( ChatState.Opening, scene.Enable( setup ).State );
                Assert.AreEqual( 1, scene.Spark.Requests.Select( r => ( Guid ) JObject.Parse( r.Body )["operationId"] ).Distinct().Count() );
            }
        }

        [TestMethod]
        public void WhileStreamsKeysAreStoredSparkIsAskedForNothing()
        {
            using ( var scene = new Scene( isSetUp: false ) )
            {
                SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, "{\"ApiKey\":\"key\"}" );

                try
                {
                    var refused = scene.Enable( scene.Setup() );

                    Assert.IsFalse( refused.IsSuccess );
                    StringAssert.Contains( refused.Message, "Stream" );
                    Assert.AreEqual( 0, scene.Spark.Requests.Count );
                }
                finally
                {
                    SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, string.Empty );
                }
            }
        }

        /// <summary>
        /// Chat enabled for a database without a name could not be told from a copy of it later.
        /// </summary>
        [TestMethod]
        public void WhileTheDatabaseCannotBeNamedSparkIsAskedForNothing()
        {
            using ( var scene = new Scene( isSetUp: false ) )
            {
                using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( string.Empty ) )
                {
                    var refused = scene.Enable( scene.Setup() );

                    Assert.IsFalse( refused.IsSuccess );
                    StringAssert.Contains( refused.Message, "could not read which database" );
                    Assert.AreEqual( 0, scene.Spark.Requests.Count );
                }

                Assert.AreEqual( ChatState.Opening, scene.Enable( scene.Setup() ).State );
            }
        }

        #endregion Enabling

        #region Support

        private static ChatPlatformConfiguration Saved()
        {
            using ( var context = new RockContext() )
            {
                return ChatPlatformConfigurationService.ReadSaved( context );
            }
        }

        private static string Stored()
        {
            return SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );
        }

        private static (bool IsDone, TimeSpan? After) Step()
        {
            return ChatLifecycle.StepAsync().GetAwaiter().GetResult();
        }

        private static int ActiveJobs()
        {
            var jobs = new[] { SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB.AsGuid(), SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid() };

            using ( var context = new RockContext() )
            {
                return new ServiceJobService( context ).Queryable().Count( j => jobs.Contains( j.Guid ) && j.IsActive == true );
            }
        }

        /// <summary>
        /// An organization with one room, whose chat is open or was never set up, a stand-in for the
        /// platform and one for Spark. Nothing goes on by itself: a test takes each step.
        /// </summary>
        private sealed class Scene : IDisposable
        {
            private readonly string _stored = Stored();

            private readonly RockApp _app = RockApp.Current;

            private readonly IDisposable _routes = ChatSyncProjectionFixture.KeepRouteTable();

            public Scene( bool isSetUp = true )
            {
                TypeId = Fixture.SharedGroupTypeId;
                Room = Fixture.AddChannel( TypeId, "Lifecycle room" );
                Leaver = Fixture.AddPerson( "Leaver" );
                Fixture.AddMember( Room, Leaver );
                Fixture.AddMember( Room, Fixture.AddPerson( "Stayer" ) );

                if ( isSetUp )
                {
                    var key = ChatSyncProjectionFixture.CreateSigningKey( "kid-lifecycle" );
                    Fixture.StoreConfiguration( new ChatPlatformConfiguration
                    {
                        TenantId = Guid.NewGuid(),
                        ProjectUrl = "https://example.supabase.co",
                        PublishableKey = "sb_publishable_test",
                        Kid = "kid-lifecycle",
                        PrivateKey = key.PrivateJwk,
                        ChatBadgeDataViewGuids = new List<Guid>()
                    } );
                }
                else
                {
                    SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, string.Empty );
                    SystemSettings.SetValue( SystemSetting.CONNECTED_SERVICES_CONFIGURATION, "{\"authToken\":\"gateway-key\"}" );
                    SleepAll();

                    using ( var context = new RockContext() )
                    {
                        var type = new GroupTypeService( context ).Get( TypeId );
                        type.IsChatAllowed = false;
                        type.IsChatEnabledForAllGroups = false;
                        context.SaveChanges();
                    }
                }

                Platform = new SyncPlatformStandIn { AccessEpoch = 0, IsOpen = isSetUp };
                Override = ChatPlatformSyncHelper.OverrideImmediateSync( Platform );

                var provider = new ConnectedServicesProvider( new HttpClient( Spark ) { BaseAddress = new Uri( "http://spark.test/" ), Timeout = TimeSpan.FromSeconds( 2 ) }, DeploymentEnvironment.Production );
                RockApp.Current = new RockApp( new ServicesWith( _app, provider ) );
            }

            public ChatSyncProjectionFixture Fixture { get; } = new ChatSyncProjectionFixture();

            public SyncPlatformStandIn Platform { get; }

            public SparkStandIn Spark { get; } = new SparkStandIn();

            public ChatPlatformSyncHelper.ImmediateSyncOverride Override { get; }

            public int TypeId { get; }

            public Guid Room { get; }

            public int Leaver { get; }

            public int Count( string path )
            {
                return Platform.Requests.Count( r => r.Path == path );
            }

            /// <summary>
            /// Asserts that each of these calls was first made after the last of the one before it.
            /// </summary>
            public void AssertOrder( params string[] paths )
            {
                var made = Platform.Requests.Select( r => r.Path ).Where( paths.Contains ).ToList();
                CollectionAssert.AreEqual( paths, made.Where( ( path, i ) => i == 0 || made[i - 1] != path ).ToList(), string.Join( ", ", made ) );
            }

            public ChatSetup Setup()
            {
                return new ChatSetup { GroupTypeIds = new List<int> { TypeId }, GroupIds = new List<int>(), OperationId = Guid.NewGuid() };
            }

            public LifecycleResult Enable( ChatSetup setup )
            {
                return Press( by => ChatLifecycle.EnableAsync( setup, by, CancellationToken.None ) );
            }

            public LifecycleResult Press( Func<Person, Task<LifecycleResult>> press )
            {
                using ( var context = new RockContext() )
                {
                    return press( ChatSyncProjectionFixture.RockAdministrator( context ) ).GetAwaiter().GetResult();
                }
            }

            public ChatPlatformSync.RunResult Run()
            {
                using ( var context = new RockContext() )
                {
                    return ChatPlatformSync.Run( context, ChatPlatformConfigurationService.Read(), true, Platform, _ => { } );
                }
            }

            public void Dispose()
            {
                RockApp.Current = _app;
                Override.Dispose();
                SleepAll();
                Fixture.Dispose();
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, _stored );
                _routes.Dispose();
            }

            private static void SleepAll()
            {
                using ( var context = new RockContext() )
                {
                    context.WrapTransaction( () => Rock.Communication.Chat.Platform.Shipped.ChatShippedObjects.Sleep( context ) );
                }
            }
        }

        /// <summary>
        /// The services of the running tests, with one more.
        /// </summary>
        private sealed class ServicesWith : IServiceProvider
        {
            private readonly IServiceProvider _others;

            private readonly object _service;

            public ServicesWith( IServiceProvider others, object service )
            {
                _others = others;
                _service = service;
            }

            public object GetService( Type serviceType )
            {
                return serviceType == _service.GetType() ? _service : _others.GetService( serviceType );
            }
        }

        /// <summary>
        /// Answers the one call that enables chat, as Spark does.
        /// </summary>
        private sealed class SparkStandIn : HttpMessageHandler
        {
            private readonly Guid _tenantId = Guid.NewGuid();

            private readonly string _privateKey = ChatSyncProjectionFixture.CreateSigningKey( "kid-spark" ).PrivateJwk;

            public List<RecordedRequest> Requests { get; } = new List<RecordedRequest>();

            public TimeSpan Delay { get; set; }

            /// <summary>
            /// How it fails, or null where it answers.
            /// </summary>
            public string Failure { get; set; }

            protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var body = await request.Content.ReadAsStringAsync().ConfigureAwait( false );
                lock ( Requests )
                {
                    Requests.Add( new RecordedRequest { Path = request.RequestUri.AbsolutePath, Body = body } );
                }

                await Task.Delay( Failure == "slow" ? TimeSpan.FromMinutes( 1 ) : Delay, cancellationToken ).ConfigureAwait( false );

                if ( Failure == "lost" )
                {
                    throw new HttpRequestException( "The connection was closed." );
                }

                if ( Failure == "refused" )
                {
                    return Answer( HttpStatusCode.Conflict, "{\"error\":{\"code\":\"auth.other_rock\"}}" );
                }

                return Answer( HttpStatusCode.OK, Failure == "garbage" ? "{\"enabled\":true}" : new JObject
                {
                    ["enabled"] = true,
                    ["serviceEntry"] = new JObject
                    {
                        ["serviceId"] = "chat",
                        ["status"] = "Ok",
                        ["configuration"] = new JObject
                        {
                            ["tenantId"] = _tenantId.ToString(),
                            ["projectUrl"] = "https://example.supabase.co",
                            ["publishableKey"] = "sb_publishable_test",
                            ["kid"] = "kid-spark",
                            ["privateKey"] = _privateKey
                        }
                    }
                }.ToString() );
            }

            private static HttpResponseMessage Answer( HttpStatusCode status, string body )
            {
                return new HttpResponseMessage( status ) { Content = new StringContent( body, System.Text.Encoding.UTF8, "application/json" ) };
            }
        }

        #endregion Support
    }
}
