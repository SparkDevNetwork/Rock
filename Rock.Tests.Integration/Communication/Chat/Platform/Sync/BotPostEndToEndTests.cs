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
using System.Net.Http;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// A workflow posting as a bot against a real chat platform: the post under the bot's own
    /// alias, the bot's own room limit, and no direct message with a bot either way.
    /// </summary>
    /// <remarks>
    /// They run only when a chat platform is named in the environment, as
    /// <see cref="LocalChatPlatform"/> describes. Each test provisions its own church.
    /// </remarks>
    [TestClass]
    [TestCategory( "ChatPlatformEndToEnd" )]
    public class BotPostEndToEndTests : DatabaseTestsBase
    {
        [TestMethod]
        public void TheActionsBotPostsUnderTheBotWithItsWordsAsWritten()
        {
            using ( var scene = new Scene() )
            {
                var room = scene.AddRoom( "Feed" );
                var bot = scene.AddBot( "GitHub" );

                // A webhook's words reach the action already resolved, and are never run again.
                const string body = "Build {{ 'passed' | Upcase }} on main";
                var outcome = ChatDoorHelper.SendWorkflowBotMessage( room, bot.Guid, body, 41, 4100, scene.Configuration );

                Assert.AreEqual( ChatDoorHelper.OkCode, outcome.Code, outcome.Message );

                var stored = scene.Platform.ReadMessage( scene.TenantId, outcome.MessageId.Value );
                Assert.AreEqual( scene.Fixture.PrimaryAliasGuid( bot.PersonId ), ( Guid ) stored["person_alias_guid"], "under the bot" );
                Assert.AreEqual( body, ( string ) stored["body"] );

                var record = scene.Platform.RunSql( $"select source, workflow_type_id, workflow_id, actor_alias from private.chat_bot_posts where tenant_id = '{scene.TenantId}' and message_id = {outcome.MessageId.Value}" );
                Assert.AreEqual( 1, record.Count, "every bot post is recorded" );
                Assert.AreEqual( "workflow", ( string ) record[0]["source"] );
                Assert.AreEqual( 41, ( int ) record[0]["workflow_type_id"] );
                Assert.AreEqual( 4100, ( int ) record[0]["workflow_id"] );
                Assert.AreEqual( Newtonsoft.Json.Linq.JTokenType.Null, record[0]["actor_alias"].Type, "a workflow has no poster" );
            }
        }

        /// <summary>
        /// The platform knows a post by its key: asked for again it is the first one, whatever its
        /// words are by then, and under another key it is another.
        /// </summary>
        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void APostAskedForAgainUnderItsKeyIsTheFirstOne( bool isBot )
        {
            using ( var scene = new Scene() )
            {
                var room = scene.AddRoom( "Feed" );
                var bot = isBot ? scene.AddBot( "GitHub" ) : null;
                var sender = isBot ? 0 : scene.AddChatPerson( "Ada" );
                var key = Guid.NewGuid();

                ChatDoorOutcome Post( string body, Guid postKey )
                {
                    var outcome = isBot
                        ? ChatDoorHelper.SendWorkflowBotMessage( room, bot.Guid, body, 41, 4100, scene.Configuration, postKey )
                        : ChatDoorHelper.SendWorkflowChannelMessage( room, sender, body, scene.Configuration, postKey );
                    Assert.AreEqual( ChatDoorHelper.OkCode, outcome.Code, outcome.Message );

                    return outcome;
                }

                var first = Post( "It is 10:00", key );
                var again = Post( "It is 10:05", key );
                var another = Post( "It is 10:10", Guid.NewGuid() );

                Assert.AreEqual( first.MessageId, again.MessageId );
                Assert.AreNotEqual( first.MessageId, another.MessageId );
                Assert.AreEqual( "It is 10:00", ( string ) scene.Platform.ReadMessage( scene.TenantId, first.MessageId.Value )["body"] );
                Assert.AreEqual( 2, scene.Platform.WaitForMessageCount( scene.TenantId, room, n => n >= 2 ) );
            }
        }

        [TestMethod]
        public void TheTwentyFirstWorkflowPostInTenSecondsInOneRoomFails()
        {
            using ( var scene = new Scene() )
            {
                var room = scene.AddRoom( "Feed" );
                var bot = scene.AddBot( "GitHub" );

                var outcomes = new List<ChatDoorOutcome>();
                for ( var i = 0; i < 21; i++ )
                {
                    outcomes.Add( ChatDoorHelper.SendWorkflowBotMessage( room, bot.Guid, "Commit " + i, 41, 4100 + i, scene.Configuration ) );
                }

                Assert.IsTrue( outcomes.Take( 20 ).All( o => o.Code == ChatDoorHelper.OkCode ), string.Join( ", ", outcomes.Select( o => o.Code ) ) );
                Assert.AreEqual( "rpc.rate_limited", outcomes[20].Code, "the bot's own room limit" );
                Assert.IsFalse( string.IsNullOrWhiteSpace( outcomes[20].Message ), "the refusal carries the platform's sentence" );
            }
        }

        [TestMethod]
        public void AnOffBotPostsNothing()
        {
            using ( var scene = new Scene() )
            {
                var room = scene.AddRoom( "Feed" );
                var bot = scene.AddBot( "GitHub" );
                scene.TurnOff( bot );

                var outcome = ChatDoorHelper.SendWorkflowBotMessage( room, bot.Guid, "Commit", 41, 4100, scene.Configuration );

                Assert.AreNotEqual( ChatDoorHelper.OkCode, outcome.Code );
                Assert.AreEqual( 0, scene.Platform.WaitForMessageCount( scene.TenantId, room, n => true ) );
            }
        }

        [TestMethod]
        public void TheDirectMessageActionRefusesABotEitherWay()
        {
            using ( var scene = new Scene() )
            {
                var bot = scene.AddBot( "Chip" );
                var person = scene.AddChatPerson( "Ada" );

                var asBot = ChatDoorHelper.SendWorkflowDirectMessage( bot.PersonId, person, "hello", scene.Configuration );
                var toBot = ChatDoorHelper.SendWorkflowDirectMessage( person, bot.PersonId, "hello", scene.Configuration );

                Assert.AreNotEqual( ChatDoorHelper.OkCode, asBot.Code, "a bot as the sender" );
                Assert.AreNotEqual( ChatDoorHelper.OkCode, toBot.Code, "a bot as the recipient" );
                Assert.IsNull( asBot.ChannelGuid );
                Assert.IsNull( toBot.ChannelGuid );
            }
        }

        #region Support

        private sealed class Scene : IDisposable
        {
            private readonly IDisposable _override;

            private readonly Guid _lobby;

            public Scene()
            {
                Platform = LocalChatPlatform.FromEnvironment();
                Fixture = new ChatSyncProjectionFixture();
                Configuration = Platform.ProvisionChurch();
                Fixture.StoreConfiguration( Configuration );
                Fixture.EnsureChatPeopleGroup();
                _override = ChatPlatformSyncHelper.OverrideImmediateSync( new HttpClientHandler() );
                _lobby = Fixture.AddChannel( Fixture.SharedGroupTypeId, "Lobby" );
            }

            public LocalChatPlatform Platform { get; }

            public ChatSyncProjectionFixture Fixture { get; }

            public ChatPlatformConfiguration Configuration { get; }

            public Guid TenantId => Configuration.TenantId.Value;

            public int AddChatPerson( string lastName )
            {
                var personId = Fixture.AddPerson( lastName );
                Fixture.AddMember( _lobby, personId );

                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [IsChatOpenDirectMessageAllowed] = 1 WHERE [Id] = @p0", personId );
                }

                Push( personId );

                return personId;
            }

            /// <summary>
            /// A shared room with one member, on the platform the ordinary way.
            /// </summary>
            public Guid AddRoom( string name )
            {
                var room = Fixture.AddChannel( Fixture.SharedGroupTypeId, name );
                var member = Fixture.AddPerson( name + " member" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var group = new GroupService( rockContext ).Queryable( "GroupType" ).Single( g => g.Guid == room );
                    new GroupMemberService( rockContext ).Add( new GroupMember
                    {
                        GroupId = group.Id,
                        GroupTypeId = group.GroupTypeId,
                        PersonId = member,
                        GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                        GroupMemberStatus = GroupMemberStatus.Active
                    } );
                    rockContext.SaveChanges();
                    ChatPlatformSyncHelper.FlushAsync( rockContext ).GetAwaiter().GetResult();
                }

                Assert.IsNotNull( Platform.WaitForChannel( TenantId, room, r => r != null ), "the room is on the platform" );

                return room;
            }

            /// <summary>
            /// A bot with a fixture person of its own, pushed so the platform holds its alias.
            /// </summary>
            public ChatBot AddBot( string name )
            {
                var personId = Fixture.AddPerson( name );

                ChatBot bot;
                using ( var rockContext = new RockContext() )
                {
                    bot = new ChatBot { PersonId = personId, IsActive = true };
                    new ChatBotService( rockContext ).Add( bot );
                    rockContext.SaveChanges();
                }

                Push( personId );
                Assert.IsNotNull( Platform.WaitForAlias( TenantId, Fixture.PrimaryAliasGuid( personId ), r => r != null ), "the bot is on the platform" );

                return bot;
            }

            public void TurnOff( ChatBot bot )
            {
                using ( var rockContext = new RockContext() )
                {
                    new ChatBotService( rockContext ).Get( bot.Id ).IsActive = false;
                    rockContext.SaveChanges();
                }

                Push( bot.PersonId );
            }

            private void Push( int personId )
            {
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    ChatPlatformSyncHelper.RecordPersonChange( rockContext, personId );
                    rockContext.SaveChanges();
                    ChatPlatformSyncHelper.FlushAsync( rockContext ).GetAwaiter().GetResult();
                }
            }

            public void Dispose()
            {
                _override.Dispose();

                // The fixture takes the bots away with their people.
                Fixture.Dispose();
            }
        }

        #endregion Support
    }
}
