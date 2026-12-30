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
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Blocks.Administration;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.SystemKey;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Administration.SparkConnectedServices;
using Rock.Web;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// What the chat card on the Connected Services page shows, when it offers to set the organization
    /// up, and who may press anything on it.
    /// </summary>
    [TestClass]
    public class ChatConnectedServicesCardTests : DatabaseTestsBase
    {
        /// <summary>
        /// Enabling again would mint a second signing key, so an organization that is live on the
        /// platform is never offered it, whatever this Rock can read of its settings.
        /// </summary>
        [TestMethod]
        [DataRow( "key" )]
        [DataRow( "address" )]
        public void SetUpButUnreadableTheCardSaysSoAndNeverOffersSetup( string missing )
        {
            InState( stored =>
            {
                stored.PrivateKey = missing == "key" ? null : stored.PrivateKey;
                stored.ProjectUrl = missing == "address" ? null : stored.ProjectUrl;
            }, () => Assert.AreEqual( "Unreadable", Read().State ) );
        }

        [TestMethod]
        public void NeverSetUpTheCardOffersIt()
        {
            WithSettings( () =>
            {
                using ( new ChatSyncProjectionFixture() )
                {
                    SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, string.Empty );

                    var card = Read();

                    Assert.AreEqual( "NotSetUp", card.State );
                    Assert.IsNull( card.CannotSetUpReason );
                    Assert.IsFalse( card.IsStreamChatUsed );
                    Assert.IsNull( card.ChatUrl );
                }
            } );
        }

        [TestMethod]
        public void OnTheCardLinksToChatAndHoldsNeitherAKeyNorAnId()
        {
            InState( _ => { }, () =>
            {
                var card = Read();
                var sent = card.ToJson();
                var stored = ChatPlatformConfigurationService.Read();

                Assert.AreEqual( "On", card.State );
                Assert.IsNotNull( card.ChatUrl );
                Assert.IsNotNull( card.ChatConfigurationUrl );
                Assert.IsNull( card.EndsOnText );
                Assert.IsFalse( sent.Contains( "kty" ) );
                Assert.IsFalse( sent.Contains( stored.Kid ) );
                Assert.IsFalse( sent.Contains( stored.TenantId.ToString() ) );
                Assert.IsFalse( sent.Contains( stored.ProjectUrl ) );
            } );
        }

        [TestMethod]
        public void TheCardFollowsWhatTheSettingsSay()
        {
            InState( s => s.IsWanted = false, () => Assert.AreEqual( "Closing", Read().State ) );
            InState( s => s.IsWanted = s.IsDoorOpen = false, () => Assert.AreEqual( "Off", Read().State ) );
            InState( s => s.ServiceEndsAt = DateTimeOffset.UtcNow.AddDays( -1 ), () => Assert.AreEqual( "Ended", Read().State ) );
            InState( s => s.ServiceEndsAt = DateTimeOffset.UtcNow.AddDays( 10 ), () => Assert.IsNotNull( Read().EndsOnText ) );
            InState( s => s.ServiceEndsAt = DateTimeOffset.UtcNow.AddDays( 200 ), () => Assert.IsNull( Read().EndsOnText ) );
            InState( s => s.SyncFailure = "made up", () => Assert.IsTrue( Read().NeedsAttention ) );
            InState( s => s.SyncRequiredSince = DateTimeOffset.UtcNow.AddHours( -2 ), () => Assert.IsTrue( Read().IsSyncLate ) );
            InState( s =>
            {
                s.IsDoorOpen = false;
                s.OpeningSince = DateTimeOffset.UtcNow;
            }, () =>
            {
                var card = Read();
                Assert.AreEqual( "Opening", card.State );
                Assert.IsFalse( card.IsSyncLate );
                Assert.IsTrue( card.IsFirstOpening );
            } );
        }

        [TestMethod]
        public void OpeningWithoutItsJobTheCardSaysWhy()
        {
            InState( s =>
            {
                s.IsDoorOpen = false;
                s.OpeningSince = DateTimeOffset.UtcNow;
            }, () =>
            {
                using ( var context = new RockContext() )
                {
                    var guid = Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB.AsGuid();
                    new ServiceJobService( context ).Queryable().Single( j => j.Guid == guid ).IsActive = false;
                    context.SaveChanges();
                }

                StringAssert.Contains( Read().Problem, "Chat Platform Sync" );
            } );
        }

        /// <summary>
        /// The page itself may be open to more people than those who may turn chat off for everybody.
        /// </summary>
        [TestMethod]
        public void OnlyARockAdministratorMayPressAnythingOnTheCard()
        {
            InState( _ => { }, () =>
            {
                using ( var fixture = new ChatSyncProjectionFixture() )
                using ( var platform = new SyncPlatformStandIn { AccessEpoch = 0 } )
                using ( ChatPlatformSyncHelper.OverrideImmediateSync( platform ) )
                using ( var context = new RockContext() )
                {
                    var stranger = Block( context, new PersonService( context ).Get( fixture.AddPerson( "Stranger" ) ) );

                    foreach ( var refused in new[]
                    {
                        stranger.GetChatSetup(),
                        stranger.GetChatSetupPreview( new ChatSetupBag() ),
                        stranger.EnableChat( new ChatSetupBag { OperationId = Guid.NewGuid() } ).GetAwaiter().GetResult(),
                        stranger.TurnOffChat().GetAwaiter().GetResult(),
                        stranger.TurnOnChat().GetAwaiter().GetResult()
                    } )
                    {
                        Assert.AreEqual( HttpStatusCode.Forbidden, refused.StatusCode );
                    }

                    Assert.AreEqual( HttpStatusCode.OK, stranger.GetChatStatus().StatusCode );
                    Assert.IsFalse( ( ( ChatConfigurationBag ) stranger.GetChatStatus().Content ).CanManage );
                    Assert.AreEqual( 0, platform.Requests.Count );

                    var administrator = Block( context, ChatSyncProjectionFixture.RockAdministrator( context ) );
                    Assert.IsTrue( ( ( ChatConfigurationBag ) administrator.GetChatStatus().Content ).CanManage );

                    var form = ( ChatSetupOptionsBag ) administrator.GetChatSetup().Content;
                    Assert.AreEqual( 18, form.Setup.MinimumAge );
                    Assert.AreNotEqual( Guid.Empty, form.Setup.OperationId );
                    Assert.AreEqual( HttpStatusCode.OK, administrator.GetChatSetupPreview( form.Setup ).StatusCode );

                    var off = administrator.TurnOffChat().GetAwaiter().GetResult();
                    Assert.AreEqual( "Off", ( ( ChatConfigurationBag ) off.Content ).State );
                }
            } );
        }

        #region Support

        private static ChatConfigurationBag Read()
        {
            using ( var context = new RockContext() )
            {
                return ChatCard.Read( context, true );
            }
        }

        private static SparkConnectedServices Block( RockContext context, Person person )
        {
            return new SparkConnectedServices { RockContext = context, RequestContext = ChatSyncProjectionFixture.RequestFor( person ) };
        }

        /// <summary>
        /// Has chat set up and open, changes what is stored, and puts all of it back after.
        /// </summary>
        private static void InState( Action<ChatPlatformConfiguration> change, Action test )
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                fixture.StoreConfiguration( new ChatPlatformConfiguration
                {
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test",
                    Kid = "kid-card",
                    PrivateKey = ChatSyncProjectionFixture.CreateSigningKey( "kid-card" ).PrivateJwk
                } );

                using ( var context = new RockContext() )
                {
                    ChatPlatformConfigurationService.Change( context, change );
                }

                test();
            }
        }

        private static void WithSettings( Action test )
        {
            var stored = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

            try
            {
                test();
            }
            finally
            {
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, stored );
            }
        }

        #endregion Support
    }
}
