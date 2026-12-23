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
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Configuration.ConnectedServices;
using Rock.Data;
using Rock.SystemKey;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Chat's settings are one value that the screens, the jobs and the turning on and off of chat all
    /// write, on any server. These run writers at once, each on its own connection, as two servers would.
    /// </summary>
    [TestClass]
    public class ChatSettingsWriterTests : DatabaseTestsBase
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds( 30 );

        private string _platform;

        private string _stream;

        [TestInitialize]
        public void ClearTheSettings()
        {
            _platform = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );
            _stream = SystemSettings.GetValue( SystemSetting.CHAT_CONFIGURATION );
            SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, string.Empty );
            SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, string.Empty );
        }

        [TestCleanup]
        public void PutTheSettingsBack()
        {
            SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, _platform );
            SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, _stream );
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void ASecondWriterWaitsForTheFirstOnesTransactionAndKeepsItsChange( bool isRowThere )
        {
            if ( !isRowThere )
            {
                RemoveTheRow();
            }

            Task second = null;

            using ( var context = new RockContext() )
            {
                context.WrapTransaction( () =>
                {
                    ChatPlatformConfigurationService.Change( context, stored => stored.MinimumAge = 13 );

                    second = Task.Run( () => Change( stored => stored.AreGifsEnabled = true ) );
                    Assert.IsFalse( second.Wait( TimeSpan.FromSeconds( 1 ) ), "the second writer did not wait" );
                } );
            }

            Assert.IsTrue( second.Wait( Patience ), "the second writer never got its turn" );

            var saved = Saved();
            Assert.AreEqual( 13, saved.MinimumAge, "the first writer's change was lost" );
            Assert.IsTrue( saved.AreGifsEnabled, "the second writer's change was lost" );
            Assert.AreEqual( 1, Rows() );
            Assert.AreEqual( 13, ChatPlatformConfigurationService.Read().MinimumAge, "the cached settings are older than the save" );
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void WritersAtOnceLoseNothing( bool isRowThere )
        {
            const int each = 20;

            if ( !isRowThere )
            {
                RemoveTheRow();
            }

            using ( var start = new Barrier( 4 ) )
            {
                var writers = Enumerable.Range( 0, 4 ).Select( _ => Task.Run( () =>
                {
                    start.SignalAndWait( Patience );

                    for ( var i = 0; i < each; i++ )
                    {
                        Change( stored => stored.DoorEpoch++ );
                    }
                } ) ).ToArray();

                Assert.IsTrue( Task.WaitAll( writers, TimeSpan.FromMinutes( 2 ) ), "the writers block each other" );
            }

            Assert.AreEqual( 4 * each, Saved().DoorEpoch );
            Assert.AreEqual( 1, Rows() );
        }

        [TestMethod]
        public void AChangeBelongsToTheCallersTransaction()
        {
            Change( stored => stored.MinimumAge = 13 );

            using ( var context = new RockContext() )
            {
                Assert.ThrowsExactly<TimeoutException>( () => context.WrapTransaction( () =>
                {
                    ChatPlatformConfigurationService.Change( context, stored => stored.MinimumAge = 16 );
                    throw new TimeoutException( "what the caller did beside it failed" );
                } ) );
            }

            Assert.AreEqual( 13, Saved().MinimumAge );
            Assert.AreEqual( 13, ChatPlatformConfigurationService.Read().MinimumAge );
        }

        [TestMethod]
        public void StreamsKeysAndRockChatSetUpAtOnceNeverBothSucceed()
        {
            for ( var round = 0; round < 5; round++ )
            {
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, string.Empty );
                SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, string.Empty );

                using ( ChatSyncProjectionFixture.KeepRouteTable() )
                using ( var start = new Barrier( 2 ) )
                {
                    var rockChat = Task.Run( () => Succeeds( start, () => ChatPlatformConfigurationService.SavePlatformCredentials( new ConnectedServicesChatEntry
                    {
                        TenantId = Guid.NewGuid(),
                        ProjectUrl = "https://example.supabase.co",
                        PublishableKey = "sb_publishable_test",
                        PrivateKey = "made-up"
                    } ) ) );
                    var stream = Task.Run( () => Succeeds( start, () => ChatHelper.SaveChatConfiguration( new ChatConfiguration { ApiKey = "key", ApiSecret = "secret" } ) ) );

                    Assert.IsTrue( Task.WaitAll( new Task[] { rockChat, stream }, Patience ), "the two block each other" );
                    Assert.IsTrue( rockChat.Result ^ stream.Result, $"Rock Chat was set up: {rockChat.Result}, Stream's keys were stored: {stream.Result}" );
                }
            }
        }

        [TestMethod]
        public void TwoPeopleEnablingAtOnceBothGetTheFirstOnesResult()
        {
            for ( var round = 0; round < 5; round++ )
            {
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, string.Empty );

                using ( ChatSyncProjectionFixture.KeepRouteTable() )
                using ( var start = new Barrier( 2 ) )
                {
                    var people = new[] { "first", "second" }.Select( key => Task.Run( () =>
                    {
                        var isSaved = Succeeds( start, () => ChatPlatformConfigurationService.SavePlatformCredentials( new ConnectedServicesChatEntry
                        {
                            TenantId = Guid.NewGuid(),
                            ProjectUrl = "https://example.supabase.co",
                            PublishableKey = "sb_publishable_test",
                            PrivateKey = key
                        } ) );
                        Assert.IsTrue( isSaved );

                        var seen = Saved();
                        return seen.TenantId + " " + seen.PrivateKey;
                    } ) ).ToArray();

                    Assert.IsTrue( Task.WaitAll( people, Patience ), "the two block each other" );
                    Assert.AreEqual( people[0].Result, people[1].Result, "one wrote over the other's signing key" );
                }
            }
        }

        private static bool Succeeds( Barrier start, Action save )
        {
            start.SignalAndWait( Patience );

            try
            {
                save();
                return true;
            }
            catch ( InvalidOperationException )
            {
                return false;
            }
        }

        private static void Change( Action<ChatPlatformConfiguration> change )
        {
            using ( var context = new RockContext() )
            {
                ChatPlatformConfigurationService.Change( context, change );
            }
        }

        private static ChatPlatformConfiguration Saved()
        {
            using ( var context = new RockContext() )
            {
                return ChatPlatformConfigurationService.ReadSaved( context );
            }
        }

        private static int Rows()
        {
            using ( var context = new RockContext() )
            {
                return context.Database.SqlQuery<int>( "SELECT COUNT(*) FROM [Attribute] WHERE [EntityTypeId] IS NULL AND [Key] = @p0", SystemSetting.CHAT_PLATFORM_CONFIGURATION ).Single();
            }
        }

        private static void RemoveTheRow()
        {
            using ( var context = new RockContext() )
            {
                context.Database.ExecuteSqlCommand( "DELETE FROM [Attribute] WHERE [EntityTypeId] IS NULL AND [Key] = @p0", SystemSetting.CHAT_PLATFORM_CONFIGURATION );
            }

            SystemSettings.Remove();
        }
    }
}
