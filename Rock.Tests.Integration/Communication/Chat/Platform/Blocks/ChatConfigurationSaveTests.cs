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
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Blocks.Communication.Chat;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Jobs;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Authorization = Rock.Security.Authorization;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// Chat Configuration's save, driven through the block itself.
    /// </summary>
    [TestClass]
    public class ChatConfigurationSaveTests : DatabaseTestsBase
    {
        [TestMethod]
        public void ASaveAnswersWithWhatIsStoredAndChangesNoSettingItDoesNotName()
        {
            // This platform answers unknown calls with 404. The rest of the form must still work.
            using ( ChatPlatformSyncHelper.OverrideImmediateSync( new PlatformStandIn() ) )
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                const string kid = "kid-chat-configuration";
                fixture.StoreConfiguration( new ChatPlatformConfiguration
                {
                    TenantId = Guid.NewGuid(),
                    IsWanted = true,
                    IsDoorOpen = true,
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test",
                    Kid = kid,
                    PrivateKey = ChatSyncProjectionFixture.CreateSigningKey( kid ).PrivateJwk,
                    IsMissedEmailEnabled = true,
                    IsAiConnectionAllowed = true
                } );

                var opened = Load();
                Assert.IsNull( opened.ArePointsEnabled );
                opened.AreGifsEnabled = true;

                // Somebody else turns AI off while this screen is open and still shows it on.
                Assert.IsTrue( opened.IsAiConnectionAllowed );
                ChatPlatformConfigurationService.SaveChurchSettings( new ChatPlatformConfiguration(), new[] { nameof( opened.IsAiConnectionAllowed ) } );

                BlockActionResult saved;
                using ( var rockContext = new RockContext() )
                {
                    saved = CreateBlock( rockContext ).SaveConfiguration( new ValidPropertiesBox<ChatConfigurationBag>
                    {
                        Bag = opened,
                        ValidProperties = new List<string> { "areGifsEnabled" }
                    } );
                }

                Assert.AreEqual( HttpStatusCode.OK, saved.StatusCode, saved.Error );
                Assert.IsTrue( ( ( ChatConfigurationBag ) saved.Content ).AreGifsEnabled );
                Assert.IsNotNull( ( ( ChatConfigurationBag ) saved.Content ).Attention, "what needs attention is read again" );
                Assert.IsFalse( ( ( ChatConfigurationBag ) saved.Content ).IsAiConnectionAllowed, "the save answers with what is stored, not with what the screen showed" );
                Assert.IsFalse( Load().IsAiConnectionAllowed, "the save turned AI back on" );

                // This platform confirms no change to Chat Points, which is not a refusal: the page
                // must send the switch again.
                using ( var rockContext = new RockContext() )
                {
                    var unconfirmed = CreateBlock( rockContext ).SaveConfiguration( new ValidPropertiesBox<ChatConfigurationBag>
                    {
                        Bag = new ChatConfigurationBag { ArePointsEnabled = true },
                        ValidProperties = new List<string> { "arePointsEnabled" }
                    } );
                    Assert.AreEqual( HttpStatusCode.GatewayTimeout, unconfirmed.StatusCode );
                }
            }
        }

        /// <summary>
        /// Somebody who may edit chat's settings, and nothing else in Rock, can list the icon
        /// libraries to choose a link's icon. Somebody who may only read the settings cannot.
        /// </summary>
        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void WhoMayEditTheSettingsMayListTheIconLibraries( bool mayEdit )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var person = new PersonService( rockContext ).Get( scene.AddChatPerson( "Editor" ) );
                var block = CreateBlock( rockContext, person );
                if ( mayEdit )
                {
                    Authorization.AllowPerson( block.BlockCache, Authorization.EDIT, person, rockContext );
                    Authorization.Clear();
                }

                var box = ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization();
                var grant = Rock.Security.SecurityGrant.FromToken( box.SecurityGrantToken );
                var iconLibraries = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.ICON_LIBRARIES );

                Assert.AreEqual( mayEdit, grant?.IsAccessGranted( iconLibraries, Authorization.VIEW ) == true );
                Assert.AreEqual( mayEdit, iconLibraries.DefinedValues.All( library => grant?.IsAccessGranted( library, Authorization.VIEW ) == true ) );
                Assert.AreNotEqual( true, grant?.IsAccessGranted( DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.PERSON_CONNECTION_STATUS ), Authorization.VIEW ), "nothing else is opened" );
            }
        }

        [TestMethod]
        public void SavingAnotherMinimumAgeTellsChatAtOnceWhomItKeepsOut()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var child = scene.Fixture.AddPerson( "Child" );
                scene.SetAge( child, 14 );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), child );

                var settings = Load();
                settings.MinimumAge = 18;
                SaveMinimumAge( settings );
                CollectionAssert.Contains( WaitForKeptOut( scene, 1 ), scene.Alias( child ) );

                settings.MinimumAge = 13;
                SaveMinimumAge( settings );
                CollectionAssert.DoesNotContain( WaitForKeptOut( scene, 2 ), scene.Alias( child ), "a lower age lets them in again" );

                var before = SupersededLogged();
                scene.Platform.IsKeptOutSuperseded = true;
                settings.MinimumAge = 16;
                SaveMinimumAge( settings );
                Assert.IsTrue( SpinWait.SpinUntil( () => { Thread.Sleep( 50 ); return SupersededLogged() > before; }, TimeSpan.FromSeconds( 20 ) ),
                    "a save another server's later list covers is logged" );
            }
        }

        [TestMethod]
        public void ASaveFromAServerWhoseCacheIsOldSendsTheListTheDatabaseNowAsksFor()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var child = scene.Fixture.AddPerson( "Child" );
                scene.SetAge( child, 16 );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), child );

                var settings = Load();
                settings.MinimumAge = 18;
                SaveMinimumAge( settings );
                WaitForKeptOut( scene, 1 );

                // How many the page keeps out is stored after the list was sent, which empties the cache.
                scene.WaitForPushes();
                Assert.AreEqual( 18, ChatPlatformConfigurationService.Read().MinimumAge );

                // Another server lowers the age, and this one's cache does not know it.
                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand(
                        "UPDATE [Attribute] SET [DefaultValue] = REPLACE( [DefaultValue], '\"MinimumAge\":18', '\"MinimumAge\":13' ) WHERE [Key] = @p0 AND [EntityTypeQualifierColumn] = 'SystemSetting'",
                        Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION );
                    Assert.AreEqual( 13, ChatPlatformConfigurationService.ReadSavedOrThrow( rockContext ).MinimumAge );
                }

                Assert.AreEqual( 18, ChatPlatformConfigurationService.Read().MinimumAge, "the cache is old" );
                SaveMinimumAge( settings );

                CollectionAssert.Contains( WaitForKeptOut( scene, 2 ), scene.Alias( child ), "the save put 18 back, so they are kept out again" );
            }
        }

        /// <summary>
        /// Nobody is kept out before their age is known, and the birthdate given at the door decides
        /// at once.
        /// </summary>
        [TestMethod]
        [DataRow( 40, "ok", false )]
        [DataRow( 12, "age_restricted", true )]
        public void SomeoneIsKeptOutOnceTheBirthDateTheyGiveIsTooYoung( int years, string gate, bool isKeptOut )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo );

                var settings = Load();
                settings.MinimumAge = 13;
                SaveMinimumAge( settings );
                CollectionAssert.DoesNotContain( WaitForKeptOut( scene, 1 ), scene.Alias( bo ), "their age is not known" );

                using ( var rockContext = new RockContext() )
                {
                    var saved = ChatSessionHelper.SaveBirthdate( new PersonService( rockContext ).Get( bo ), RockDateTime.Now.Year - years, 1, 1, rockContext );
                    Assert.AreEqual( gate, saved.Session.Gate );
                }

                Assert.AreEqual( isKeptOut, WaitForKeptOut( scene, 2 ).Contains( scene.Alias( bo ) ) );
            }
        }

        /// <summary>
        /// A context that read the person before the first save still sees no birthdate. What is
        /// stored decides, or a child could put another date over the one that kept them out.
        /// </summary>
        [TestMethod]
        public void ASecondBirthdateIsAnsweredByTheOneStoredFirst()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var first = new RockContext() )
            using ( var second = new RockContext() )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                var readBefore = new PersonService( second ).Get( bo );
                Assert.IsNull( readBefore.BirthYear );

                var child = ChatSessionHelper.SaveBirthdate( new PersonService( first ).Get( bo ), RockDateTime.Now.Year - 8, 1, 1, first );
                var adult = ChatSessionHelper.SaveBirthdate( readBefore, 1980, 1, 1, second );

                Assert.AreEqual( "saved age_restricted", child.Code + " " + child.Session.Gate );
                Assert.AreEqual( "birthdate_recorded age_restricted", adult.Code + " " + adult.Session.Gate );
                Assert.AreEqual( RockDateTime.Now.Year - 8, scene.Person( bo ).BirthYear );
            }
        }

        /// <summary>
        /// Two saves sent together, over and over, since one lucky run proves nothing.
        /// </summary>
        [TestMethod]
        public void OnlyOneOfTwoBirthdatesSentTogetherIsStored()
        {
            var years = new[] { RockDateTime.Now.Year - 8, 1980 };

            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );

                for ( var round = 0; round < 100; round++ )
                {
                    using ( var rockContext = new RockContext() )
                    using ( var together = new Barrier( years.Length ) )
                    {
                        rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [BirthYear] = NULL, [BirthMonth] = NULL, [BirthDay] = NULL, [BirthDate] = NULL, [BirthDateKey] = NULL, [Age] = NULL WHERE [Id] = @p0", bo );

                        var saves = years.Select( year => Task.Factory.StartNew( () =>
                        {
                            using ( var own = new RockContext() )
                            {
                                var person = new PersonService( own ).Get( bo );
                                together.SignalAndWait();
                                return ChatSessionHelper.SaveBirthdate( person, year, 1, 1, own );
                            }
                        }, TaskCreationOptions.LongRunning ) ).ToArray();
                        Task.WaitAll( saves );

                        var stored = scene.Person( bo ).BirthYear.Value;
                        var answers = saves.Select( s => s.Result.Code + " " + s.Result.Session.Gate ).ToList();
                        var gate = stored == 1980 ? "ok" : "age_restricted";

                        for ( var i = 0; i < years.Length; i++ )
                        {
                            Assert.AreEqual( ( years[i] == stored ? "saved " : "birthdate_recorded " ) + gate, answers[i], $"round {round}: {stored} is stored, {years[i]} was given" );
                        }
                    }
                }
            }
        }

        /// <summary>
        /// A church's own workflow may stop the save. Chat still asks, and is not said to be open.
        /// </summary>
        [TestMethod]
        public void ABirthdateAWorkflowStoppedIsNotCalledSaved()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var rockContext = new RockContext() )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                scene.Fixture.StopSaves<Person>( "Id", bo );

                var stopped = ChatSessionHelper.SaveBirthdate( new PersonService( rockContext ).Get( bo ), 1980, 1, 1, rockContext );

                Assert.AreEqual( "not_saved age_verification_required", stopped.Code + " " + stopped.Session.Gate );
                Assert.IsNull( stopped.Session.PersonAliasGuid );
                Assert.IsNull( scene.Person( bo ).BirthDate );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid() ), bo );
            }
        }

        private static int SupersededLogged()
        {
            using ( var rockContext = new RockContext() )
            {
                return new ExceptionLogService( rockContext ).Queryable().Count( e => e.Description.Contains( "a list with a later read time already stands" ) );
            }
        }

        private static void SaveMinimumAge( ChatConfigurationBag settings )
        {
            using ( var rockContext = new RockContext() )
            {
                var saved = CreateBlock( rockContext ).SaveConfiguration( new ValidPropertiesBox<ChatConfigurationBag>
                {
                    Bag = settings,
                    ValidProperties = new List<string> { nameof( settings.MinimumAge ) }
                } );
                Assert.AreEqual( HttpStatusCode.OK, saved.StatusCode, saved.Error );
            }
        }

        /// <summary>
        /// The nth list of people kept out that chat was sent, waited for since the save does not wait.
        /// </summary>
        private static List<Guid> WaitForKeptOut( ChatDoorScene scene, int count )
        {
            Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.KeptOut.Count >= count, TimeSpan.FromSeconds( 20 ) ), "chat was not told" );

            return scene.Platform.KeptOut.ElementAt( count - 1 );
        }

        #region A copy of the church's Rock

        [TestMethod]
        public void ACopyOfTheChurchsRockSendsNothingToChatUntilStaffSayItMoved()
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Copied room" );
                var member = scene.AddChatPerson( "Copied" );

                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsOpenToPeople, "chat runs on the database it was turned on for" );

                using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "TEST-SQL/Rock" ) )
                {
                    var before = scene.WaitForPushes().Count;
                    AddInRequest( room, member );
                    scene.AddToBanList( member );
                    Assert.AreEqual( before, scene.WaitForPushes().Count, "no save on the copy reaches the live church, a ban's included" );

                    var run = Assert.ThrowsExactly<RockJobWarningException>( () => new ChatPlatformSync().Execute() );
                    StringAssert.Contains( run.Message, "Nothing was sent", "and neither does the hourly job, which turns red" );
                    Assert.IsNull( ChatSessionHelper.TryMintSyncToken( new ChatSessionContext { Configuration = ChatPlatformConfigurationService.Read() } ).ChurchToken,
                        "nothing can sign a request as this church" );

                    using ( var rockContext = new RockContext() )
                    {
                        var block = CreateBlock( rockContext );
                        var box = ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization();
                        Assert.IsTrue( box.IsOnAnotherDatabase, "the settings page says so" );
                        Assert.IsFalse( box.IsCredentialUnreadable );

                        Assert.AreEqual( HttpStatusCode.OK, block.ConfirmRockMoved().Result.StatusCode );
                        Assert.AreEqual( "TEST-SQL/Rock", scene.Platform.RockNames.Single(), "the platform knows which Rock it is now" );
                        box = ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization();
                        Assert.IsTrue( box.IsChatConfigured && !box.IsOnAnotherDatabase, "and shows the settings again once staff say Rock moved" );
                    }

                    AddInRequest( room, scene.Fixture.AddPerson( "AfterTheMove" ) );
                    Assert.AreEqual( before + 1, scene.WaitForPushes().Count, "and saves reach chat again" );
                }
            }
        }

        [TestMethod]
        public void WhereTheDatabaseCannotBeNamedNobodyUsesChatAndSendingWaits()
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Waiting room" );
                var member = scene.AddChatPerson( "Waiting" );
                var before = scene.WaitForPushes().Count;

                // An empty name is what a read that failed leaves.
                ChatPlatformConfigurationService.OverrideDatabaseIdentity( string.Empty );

                var configuration = ChatPlatformConfigurationService.Read();
                Assert.AreEqual( ChatState.Unreadable, configuration.State );
                Assert.AreEqual( ChatMintGate.ChatPaused, ChatSessionHelper.Evaluate( new PersonService( new RockContext() ).Get( member ), new ChatSessionContext { Configuration = configuration }, new RockContext() ).Gate,
                    "this may be a copy, so nobody uses chat until the database can be named" );
                Assert.IsNull( ChatSessionHelper.TryMintSyncToken( new ChatSessionContext { Configuration = configuration } ).ChurchToken,
                    "and nothing is sent as the church" );

                AddInRequest( room, member );
                Assert.AreEqual( before, scene.WaitForPushes().Count );

                var run = Assert.ThrowsExactly<RockJobWarningException>( () => new ChatPlatformSync().Execute() );
                StringAssert.Contains( run.Message, "Nothing was sent. Chat could not read which database", "the job says so, and its next run asks again" );

                using ( var rockContext = new RockContext() )
                {
                    Assert.AreNotEqual( HttpStatusCode.OK, CreateBlock( rockContext ).ConfirmRockMoved().Result.StatusCode, "and nothing can be tied to a database without a name" );
                }

                ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" );
                Assert.AreEqual( "LIVE-SQL/Rock", ChatPlatformConfigurationService.Read().DatabaseIdentity, "what chat was turned on for is kept" );
                Assert.IsTrue( SpinWait.SpinUntil( () => { Thread.Sleep( 50 ); return scene.WaitForPushes().Count > before; }, TimeSpan.FromSeconds( 20 ) ),
                    "the save was owed, and reaches chat once the database can be named" );
            }
        }

        [TestMethod]
        public void APauseThatAnotherServerRecordedLetsNobodyInThoughThisOnesCacheSaysOn()
        {
            using ( var scene = new ChatDoorScene() )
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var person = new PersonService( rockContext ).Get( scene.AddChatPerson( "Restored" ) );
                var saved = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION );
                Assert.AreEqual( "ok", ChatSessionHelper.OpenSession( person, rockContext ).Gate );
                Assert.IsNotNull( ChatSessionHelper.MintToken( person, rockContext ).ChurchToken );

                var paused = saved.FromJsonOrThrow<ChatPlatformConfiguration>();
                paused.IsPausedAfterRestore = true;
                foreach ( var stored in new[] { paused.ToJson(), "not settings" } )
                {
                    StoreBehindTheCache( rockContext, stored );
                    Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.Read().State, "the cache is stale" );

                    Assert.AreNotEqual( "ok", ChatSessionHelper.OpenSession( person, rockContext ).Gate, "a page load" );
                    Assert.IsNull( ChatSessionHelper.MintToken( person, rockContext ).ChurchToken, "a renewal" );
                    Assert.IsNull( ChatSessionHelper.OpenMobileSession( person, rockContext ).Token, "the mobile app" );
                    Assert.IsNull( new ChatPersonClient().SignToken( person, ChatPlatformConfigurationService.Read() ).ChurchToken, "their own AI" );
                }

                StoreBehindTheCache( rockContext, saved );
                Assert.IsNotNull( ChatSessionHelper.MintToken( person, rockContext ).ChurchToken, "and in again without waiting for the cache" );
            }
        }

        private static void StoreBehindTheCache( RockContext rockContext, string json )
        {
            Assert.AreEqual( 1, rockContext.Database.ExecuteSqlCommand(
                "UPDATE [Attribute] SET [DefaultValue] = @p0 WHERE [Key] = @p1 AND [EntityTypeQualifierColumn] = 'SystemSetting'", json, Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION ) );
        }

        [TestMethod]
        public void OnlyARockAdministratorSaysThatChatGoesOnAfterARestore()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                ChatPlatformConfigurationService.Change( rockContext, stored => stored.IsPausedAfterRestore = true );
                var editor = new PersonService( rockContext ).Get( scene.AddChatPerson( "Editor" ) );
                var block = CreateBlock( rockContext, editor );
                Authorization.AllowPerson( block.BlockCache, Authorization.EDIT, editor, rockContext );
                Authorization.Clear();

                try
                {
                    var box = ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization();
                    Assert.IsTrue( box.IsEditable && box.IsRestoredFromBackup );
                    Assert.IsFalse( box.MayConfirmRock, "the page offers them no button" );
                    Assert.AreEqual( HttpStatusCode.Forbidden, block.ConfirmRockMoved().Result.StatusCode, "they may edit the settings, and no more" );
                    Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State );
                }
                finally
                {
                    rockContext.Database.ExecuteSqlCommand( @"DELETE FROM [Auth] WHERE [PersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 );
DELETE FROM [AuthAuditLog] WHERE [PersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 );", editor.Id );
                    Authorization.Clear();
                }

                block = CreateBlock( rockContext );
                Assert.IsTrue( ( ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization() ).MayConfirmRock );
                Assert.AreEqual( HttpStatusCode.OK, block.ConfirmRockMoved().Result.StatusCode );
                Assert.AreEqual( ChatState.Opening, ChatPlatformConfigurationService.Read().State, "chat opens with a copy read after this" );
            }
        }

        /// <summary>
        /// Whoever opened an emailed link of a Rock administrator, or impersonates one, did not sign
        /// in as that person.
        /// </summary>
        [TestMethod]
        [DataRow( PersonSessionCreationSource.UserToken, false )]
        [DataRow( PersonSessionCreationSource.UserToken, true )]
        [DataRow( PersonSessionCreationSource.Impersonation, false )]
        [DataRow( PersonSessionCreationSource.Impersonation, true )]
        public void ARockAdministratorWhoDidNotSignInCannotTurnChatBackOn( PersonSessionCreationSource road, bool isMoved )
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            using ( var scene = new ChatDoorScene() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( isMoved ? "TEST-SQL/Rock" : "LIVE-SQL/Rock" ) )
            using ( var rockContext = new RockContext() )
            {
                ChatPlatformConfigurationService.Change( rockContext, stored => stored.IsPausedAfterRestore = !isMoved );
                var block = CreateBlock( rockContext );
                block.RequestContext.PersonSession.CreationSource = road;
                Assert.IsNotNull( block.RequestContext.CurrentPerson, "Rock takes the request for the administrator" );

                Assert.IsFalse( ( ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization() ).MayConfirmRock );
                Assert.AreEqual( HttpStatusCode.Forbidden, block.ConfirmRockMoved().Result.StatusCode );
                Assert.AreEqual( 0, scene.Platform.RockNames.Count );
                Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State );
            }
        }

        [TestMethod]
        public void ChatGoesOnOnlyOnceThePlatformKnows()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                ChatPlatformConfigurationService.Change( rockContext, stored => stored.IsPausedAfterRestore = true );
                var block = CreateBlock( rockContext );

                foreach ( var refusal in new[]
                {
                    (HttpStatusCode.ServiceUnavailable, string.Empty),
                    (HttpStatusCode.NotFound, "<html>not the platform</html>"),
                    (HttpStatusCode.NotFound, "{\"code\":\"PGRST202\",\"message\":\"Could not find the function public.chat_set_rock(p_rock_identity) in the schema cache\"}"),
                    (HttpStatusCode.Forbidden, "{\"code\":\"42501\",\"message\":\"rpc.forbidden\"}")
                } )
                {
                    scene.Platform.SetRockRefusal = refusal;
                    var refused = block.ConfirmRockMoved().Result;
                    Assert.AreEqual( HttpStatusCode.BadRequest, refused.StatusCode );
                    StringAssert.Contains( refused.Error, "Try again" );
                    Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State, refusal.ToString() );
                }

                scene.Platform.SetRockRefusal = null;
                Assert.AreEqual( HttpStatusCode.OK, block.ConfirmRockMoved().Result.StatusCode );
                Assert.AreEqual( ChatState.Opening, ChatPlatformConfigurationService.Read().State, "chat opens with a copy read after this" );
            }
        }

        [TestMethod]
        public void TheDatabaseCanBeNamedAndAChurchThatTurnedChatOnBeforeThisIsTiedToItsOwn()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var identity = ChatPlatformConfigurationService.ReadDatabaseIdentity();
                StringAssert.EndsWith( identity, "/" + DatabaseName() );
                Assert.AreEqual( identity, ChatPlatformConfigurationService.Read().DatabaseIdentity, "turning chat on stores it" );

                var stored = ChatPlatformConfigurationService.Read();
                stored.DatabaseIdentity = null;
                stored.PrivateKey = Rock.Security.Encryption.EncryptString( stored.PrivateKey );
                Rock.Web.SystemSettings.SetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION, stored.ToJson() );
                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsOpenToPeople, "a church with none stored keeps its chat" );

                ChatPlatformConfigurationService.SaveDatabaseIdentity();
                Assert.AreEqual( identity, ChatPlatformConfigurationService.Read().DatabaseIdentity );
                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsOpenToPeople );
            }
        }

        private static string DatabaseName()
        {
            using ( var rockContext = new RockContext() )
            {
                return rockContext.Database.SqlQuery<string>( "SELECT DB_NAME()" ).Single();
            }
        }

        private static void AddInRequest( Guid room, int personId )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var group = new GroupService( rockContext ).Queryable( "GroupType" ).Single( g => g.Guid == room );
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
        }

        #endregion A copy of the church's Rock

        #region Support

        /// <summary>
        /// The settings as the screen opens with them.
        /// </summary>
        private static ChatConfigurationBag Load()
        {
            using ( var rockContext = new RockContext() )
            {
                var box = ( ChatConfigurationInitializationBox ) CreateBlock( rockContext ).GetObsidianBlockInitialization();
                Assert.IsTrue( box.IsChatConfigured, "the church's chat settings were not stored" );

                return box.Configuration;
            }
        }

        /// <summary>
        /// Builds the block as a page request does, for the person given or a Rock administrator.
        /// </summary>
        /// <remarks>
        /// The block reads only its own authorization and the page's site, so any placed block will
        /// do; a Chat Configuration one is preferred when it exists.
        /// </remarks>
        internal static ChatConfiguration CreateBlock( RockContext rockContext, Person person = null )
        {
            var blockTypeGuid = typeof( ChatConfiguration ).GetCustomAttribute<Rock.SystemGuid.BlockTypeGuidAttribute>().Guid;

            var blockId = new BlockService( rockContext ).Queryable()
                .Where( b => b.PageId.HasValue )
                .OrderByDescending( b => b.BlockType.Guid == blockTypeGuid )
                .ThenBy( b => b.Id )
                .Select( b => b.Id )
                .First();

            var blockCache = BlockCache.Get( blockId );

            var administratorsGuid = Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();
            var administrator = new GroupMemberService( rockContext ).Queryable()
                .Where( m => m.Group.Guid == administratorsGuid )
                .OrderBy( m => m.Id )
                .Select( m => m.Person )
                .First();

            return new ChatConfiguration
            {
                RockContext = rockContext,
                RequestContext = ChatSyncProjectionFixture.RequestFor( person ?? administrator ),
                BlockCache = blockCache,
                PageCache = blockCache.Page
            };
        }

        #endregion Support
    }
}
