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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Blocks.Communication.Chat;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Jobs;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// Chat Configuration's save, driven through the block itself.
    /// </summary>
    /// <remarks>
    /// The line under the missed message email's settings is built from the settings as stored and
    /// the job that sends the emails, which only the block reads together, so a save that changes
    /// either answer is checked here rather than against the settings service alone.
    /// </remarks>
    [TestClass]
    public class ChatConfigurationSaveTests : DatabaseTestsBase
    {
        private const string NoChatPageLine = "Choose a chat page to send these emails.";

        [TestMethod]
        public void ChoosingAChatPageAnswersWithTheLineAsTheSaveLeftIt()
        {
            // This platform answers unknown calls with 404. The rest of the form must still work.
            using ( ChatPlatformSyncHelper.OverrideImmediateSync( new PlatformStandIn() ) )
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                const string kid = "kid-chat-configuration";
                fixture.StoreConfiguration( new ChatPlatformConfiguration
                {
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test",
                    Kid = kid,
                    PrivateKey = ChatSyncProjectionFixture.CreateSigningKey( kid ).PrivateJwk,
                    IsMissedEmailEnabled = true,
                    IsAiConnectionAllowed = true
                } );

                var opened = Load();
                Assert.IsNull( opened.ArePointsEnabled );
                Assert.AreEqual( NoChatPageLine, opened.MissedEmailStatus?.Message, "the screen opens asking for a chat page" );

                opened.ChatPage = new PageRouteValueBag { Page = new ListItemBag { Value = Rock.SystemGuid.Page.EXTERNAL_HOMEPAGE } };

                // Somebody else turns AI off while this screen is open and still shows it on.
                Assert.IsTrue( opened.IsAiConnectionAllowed );
                ChatPlatformConfigurationService.SaveChurchSettings( new ChatPlatformConfiguration(), new[] { nameof( opened.IsAiConnectionAllowed ) } );

                BlockActionResult saved;
                using ( var rockContext = new RockContext() )
                {
                    saved = CreateBlock( rockContext ).SaveConfiguration( new ValidPropertiesBox<ChatConfigurationBag>
                    {
                        Bag = opened,
                        ValidProperties = new List<string> { "chatPage" }
                    } );
                }

                Assert.AreEqual( HttpStatusCode.OK, saved.StatusCode, saved.Error );
                var line = ( saved.Content as ChatConfigurationBag )?.MissedEmailStatus;
                Assert.IsNotNull( line, "the save answers with no line, so the screen keeps the one it opened with" );
                Assert.AreNotEqual( NoChatPageLine, line.Message, "the line still asks for the page just chosen" );

                Assert.IsFalse( ( ( ChatConfigurationBag ) saved.Content ).IsAiConnectionAllowed, "the save answers with what is stored, not with what the screen showed" );
                Assert.IsFalse( Load().IsAiConnectionAllowed, "the save turned AI back on" );

                var reopened = Load().MissedEmailStatus;
                Assert.AreEqual( reopened.Heading, line.Heading, "the save's line is the one the screen would open with" );
                Assert.AreEqual( reopened.Message, line.Message );
                Assert.AreEqual( reopened.IsWarning, line.IsWarning );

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

        #region A copy of the church's Rock

        [TestMethod]
        public void ACopyOfTheChurchsRockSendsNothingToChatUntilStaffSayItMoved()
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Copied room" );
                var member = scene.AddChatPerson( "Copied" );

                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsConfigured, "chat runs on the database it was turned on for" );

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

                        Assert.AreEqual( HttpStatusCode.OK, block.ConfirmRockMoved().StatusCode );
                        box = ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization();
                        Assert.IsTrue( box.IsChatConfigured && !box.IsOnAnotherDatabase, "and shows the settings again once staff say Rock moved" );
                    }

                    AddInRequest( room, scene.Fixture.AddPerson( "AfterTheMove" ) );
                    Assert.AreEqual( before + 1, scene.WaitForPushes().Count, "and saves reach chat again" );
                }
            }
        }

        [TestMethod]
        public void WhereTheDatabaseCannotBeNamedPeopleKeepChatAndSendingWaits()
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
                Assert.IsTrue( configuration.IsConfigured, "a moment's trouble with the database does not turn a church's chat off" );
                Assert.IsNull( ChatSessionHelper.TryMintSyncToken( new ChatSessionContext { Configuration = configuration } ).ChurchToken,
                    "but this may be a copy, so nothing is sent as the church" );

                AddInRequest( room, member );
                Assert.AreEqual( before, scene.WaitForPushes().Count );

                var run = Assert.ThrowsExactly<RockJobWarningException>( () => new ChatPlatformSync().Execute() );
                StringAssert.Contains( run.Message, "Nothing was sent. Chat could not read which database", "the job says so, and its next run asks again" );

                using ( var rockContext = new RockContext() )
                {
                    Assert.AreNotEqual( HttpStatusCode.OK, CreateBlock( rockContext ).ConfirmRockMoved().StatusCode, "and nothing can be tied to a database without a name" );
                }

                ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" );
                Assert.AreEqual( "LIVE-SQL/Rock", ChatPlatformConfigurationService.Read().DatabaseIdentity, "what chat was turned on for is kept" );
                Assert.IsTrue( SpinWait.SpinUntil( () => { Thread.Sleep( 50 ); return scene.WaitForPushes().Count > before; }, TimeSpan.FromSeconds( 20 ) ),
                    "the save was owed, and reaches chat once the database can be named" );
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
                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsConfigured, "a church with none stored keeps its chat" );

                ChatPlatformConfigurationService.SaveDatabaseIdentity();
                Assert.AreEqual( identity, ChatPlatformConfigurationService.Read().DatabaseIdentity );
                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsConfigured );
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
        /// Builds the block as a page request does, for a Rock administrator.
        /// </summary>
        /// <remarks>
        /// The block reads only its own authorization and the page's site, so any placed block will
        /// do; a Chat Configuration one is preferred when it exists.
        /// </remarks>
        private static ChatConfiguration CreateBlock( RockContext rockContext )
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
                RequestContext = ChatSyncProjectionFixture.RequestFor( administrator ),
                BlockCache = blockCache,
                PageCache = blockCache.Page
            };
        }

        #endregion Support
    }
}
