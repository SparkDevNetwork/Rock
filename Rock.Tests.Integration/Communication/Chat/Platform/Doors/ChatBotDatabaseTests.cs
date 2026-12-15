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
using System.Data.Entity;
using System.Linq;
using System.Web.Routing;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Workflow.Action.Communications;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// A chat bot against a real Rock database: its person fixed, no session or direct message for
    /// it, a card that is its description alone, a page that enrols nobody until they post, and the
    /// workflows found by the send action's Bot setting.
    /// </summary>
    [TestClass]
    public class ChatBotDatabaseTests : DatabaseTestsBase
    {
        #region The bot's person

        [TestMethod]
        public void ABotsPersonCannotBeChanged()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var other = scene.Doors.Fixture.AddPerson( "Other" );

                using ( var rockContext = new RockContext() )
                {
                    var saved = new ChatBotService( rockContext ).Get( bot.Id );
                    saved.PersonId = other;

                    Exception error = null;
                    try
                    {
                        rockContext.SaveChanges();
                    }
                    catch ( Exception ex )
                    {
                        error = ex;
                    }

                    Assert.IsNotNull( error, "a bot's person was changed" );
                    StringAssert.Contains( error.GetBaseException().Message, "cannot be changed" );
                }

                using ( var rockContext = new RockContext() )
                {
                    Assert.AreEqual( bot.PersonId, new ChatBotService( rockContext ).Get( bot.Id ).PersonId );
                }
            }
        }

        [TestMethod]
        public void ABotsPersonHoldsNoSession()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip", enrolled: true );

                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( bot.PersonId );
                    var context = ChatSessionHelper.BuildSessionContext( person, scene.Doors.Configuration, rockContext );

                    Assert.AreEqual( ChatMintGate.Bot, ChatSessionHelper.Evaluate( person, context, rockContext ).Gate );
                }
            }
        }

        [TestMethod]
        public void NobodyStartsADirectMessageWithABot()
        {
            using ( var scene = new BotScene() )
            {
                // Enrolled like anyone, so only the bot rule keeps it out of a conversation.
                var bot = scene.AddBot( "Chip", enrolled: true );
                var caller = scene.Doors.AddChatPerson( "Caller", isOpenDmAllowed: true );
                scene.Doors.SetOpenDm( bot.PersonId, true );

                var result = scene.Doors.Start( caller, scene.Doors.Alias( bot.PersonId ) );

                Assert.IsNull( result.ChannelGuid );
                Assert.AreEqual( 0, scene.Doors.DirectMessagesWithExactly( caller, bot.PersonId ).Count );
            }
        }

        [TestMethod]
        public void AWorkflowCannotSendAsABotsPerson()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip", enrolled: true );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );
                scene.Doors.Fixture.AddMember( channel, bot.PersonId );

                var outcome = scene.Doors.SendWorkflowChannelMessage( channel, bot.PersonId, "hello" );

                Assert.AreNotEqual( ChatDoorHelper.OkCode, outcome.Code );
                Assert.AreEqual( 0, scene.Doors.Platform.Posts, "nothing reached the platform" );
            }
        }

        #endregion The bot's person

        #region The card

        [TestMethod]
        public void ABotsCardIsItsDescriptionWithNoTemplate()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip", enrolled: true, description: "{{ 'Lava' | Upcase }} news" );
                var viewer = scene.Doors.AddChatPerson( "Viewer" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( viewer );
                    var card = ChatDoorHelper.GetProfileDetails( person, scene.Doors.Alias( bot.PersonId ), scene.Doors.Configuration, Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES, () => new Dictionary<string, object>(), rockContext );

                    Assert.IsTrue( card.IsBot );
                    Assert.AreEqual( "{{ 'Lava' | Upcase }} news", card.BotDescription );
                    Assert.IsNull( card.LavaHtml );
                    Assert.IsNull( card.PersonProfileUrl );
                }
            }
        }

        /// <summary>
        /// The card's Details is the way to the bot on the Chat Bots page, at the page's own
        /// address with the bot named, for someone Rock security lets edit the bot and the page lets in.
        /// </summary>
        [TestMethod]
        public void ABotsCardOpensItOnTheChatBotsPageForSomeoneWhoMayEditIt()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip", enrolled: true );
                var editor = scene.Doors.AddChatPerson( "Editor" );
                scene.Allow( scene.Load( bot.Id ), Authorization.EDIT, editor );
                scene.Allow( PageCache.Get( Rock.SystemGuid.Page.CHAT_BOTS.AsGuid() ), Authorization.VIEW, editor );
                scene.RouteAsTheWebDoes( Rock.SystemGuid.Page.CHAT_BOTS );

                var card = scene.Card( editor, bot );

                Assert.IsTrue( card.IsBot );
                Assert.AreEqual( "/communications/chat-bots?ChatBotId=" + bot.IdKey, card.BotPageUrl );
            }
        }

        /// <summary>
        /// Someone who may only view the bot gets its card without Details, though the page lets
        /// them in: the page would let them read the bot, not change it.
        /// </summary>
        [TestMethod]
        public void ABotsCardOffersNoWayInToSomeoneWhoMayNotEditIt()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip", enrolled: true, description: "News and reminders." );
                var viewer = scene.Doors.AddChatPerson( "Viewer" );
                scene.Allow( PageCache.Get( Rock.SystemGuid.Page.CHAT_BOTS.AsGuid() ), Authorization.VIEW, viewer );
                scene.RouteAsTheWebDoes( Rock.SystemGuid.Page.CHAT_BOTS );
                Assert.IsFalse( scene.Load( bot.Id ).IsAuthorized( Authorization.EDIT, scene.Doors.Person( viewer ) ), "the scene: only the two roles edit a bot" );

                var card = scene.Card( viewer, bot );

                Assert.AreEqual( "News and reminders.", card.BotDescription );
                Assert.IsNull( card.BotPageUrl );
            }
        }

        /// <summary>
        /// An editor the Chat Bots page itself refuses is offered no way in, since the page would
        /// only say they are not allowed.
        /// </summary>
        [TestMethod]
        public void ABotsCardOffersNoWayInWhereTheChatBotsPageRefusesTheEditor()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip", enrolled: true );
                var editor = scene.Doors.AddChatPerson( "Editor" );
                scene.Allow( scene.Load( bot.Id ), Authorization.EDIT, editor );
                scene.RouteAsTheWebDoes( Rock.SystemGuid.Page.CHAT_BOTS );
                Assert.IsFalse( PageCache.Get( Rock.SystemGuid.Page.CHAT_BOTS.AsGuid() ).IsAuthorized( Authorization.VIEW, scene.Doors.Person( editor ) ), "the scene: Rock's own pages keep out anyone but staff" );

                Assert.IsNull( scene.Card( editor, bot ).BotPageUrl );
            }
        }

        #endregion The card

        #region The page

        [TestMethod]
        public void OpeningABotEnrolsNobodyAndTheFirstPostDoes()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );

                // In Rock and allowed to post as the bot, but never in chat.
                var poster = scene.Doors.Fixture.AddPerson( "Poster" );
                scene.AllowPost( bot, poster );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( poster );
                    var opened = ChatDoorHelper.OpenBot( scene.Load( bot.Id, rockContext ), person, null, scene.Context( person, rockContext ), rockContext );

                    Assert.IsTrue( opened.IsOk, opened.Refusal );
                    Assert.IsTrue( opened.Value.Bot.CanPost );
                }

                Assert.IsFalse( scene.IsEnrolled( poster ), "opening the page enrolled the person" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( poster );
                    var posted = ChatDoorHelper.PostAsBot( scene.Load( bot.Id, rockContext ), person, channel, "hello", scene.Context( person, rockContext ), rockContext );

                    Assert.IsTrue( posted.IsOk, posted.Refusal );
                }

                Assert.IsTrue( scene.IsEnrolled( poster ), "the first post enrols the person" );

                var call = scene.Doors.Platform.BotCalls.Single( c => c.Name == "chat_bot_post" ).Body;
                Assert.AreEqual( scene.Doors.Alias( poster ), ( Guid ) call["p_actor_alias"], "the poster is the signed-in person" );
                Assert.AreEqual( scene.Doors.Alias( bot.PersonId ), ( Guid ) call["p_bot_alias"] );
            }
        }

        [TestMethod]
        public void AViewerIsNotToldWhoPostsNorTheWorkflows()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var viewer = scene.Doors.AddChatPerson( "Viewer" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( viewer );
                    var opened = ChatDoorHelper.OpenBot( scene.Load( bot.Id, rockContext ), person, null, scene.Context( person, rockContext ), rockContext );

                    Assert.IsTrue( opened.IsOk, opened.Refusal );
                    Assert.IsFalse( opened.Value.Bot.CanPost );
                    Assert.IsFalse( opened.Value.Bot.CanEdit );
                    Assert.AreEqual( 0, opened.Value.Workflows.Count );
                    Assert.IsNull( opened.Value.SecurityEntityTypeIdKey );
                }

                Assert.IsFalse( scene.Doors.Platform.BotCalls.Any( c => c.Name == "chat_bot_post" ) );
            }
        }

        [TestMethod]
        public void OnlyAPosterIsOfferedPeopleToMentionAndAsThemselves()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );
                var viewer = scene.Doors.AddChatPerson( "Viewer" );
                var poster = scene.Doors.AddChatPerson( "Poster" );
                scene.AllowPost( bot, poster );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var asViewer = new PersonService( rockContext ).Get( viewer );
                    Assert.IsTrue( ChatDoorHelper.GetBotMentionable( scene.Load( bot.Id, rockContext ), asViewer, channel, "a", scene.Context( asViewer, rockContext ), rockContext ).IsForbidden );
                    Assert.IsFalse( scene.Doors.Platform.BotCalls.Any( c => c.Name == "chat_bot_mentionable" ), "nothing asked for a viewer" );

                    var asPoster = new PersonService( rockContext ).Get( poster );
                    Assert.IsTrue( ChatDoorHelper.GetBotMentionable( scene.Load( bot.Id, rockContext ), asPoster, channel, "a", scene.Context( asPoster, rockContext ), rockContext ).IsOk );
                }

                var call = scene.Doors.Platform.BotCalls.Single( c => c.Name == "chat_bot_mentionable" ).Body;
                Assert.AreEqual( scene.Doors.Alias( poster ), ( Guid ) call["p_actor_alias"] );
                Assert.AreEqual( channel, ( Guid ) call["p_channel"] );
            }
        }

        /// <summary>
        /// The About panel's How it works opens Rock's Workflow Configuration page at its own
        /// address, for someone that page lets in; anyone else gets the line without the link.
        /// </summary>
        [TestMethod]
        public void HowItWorksOpensWorkflowConfigurationForSomeoneThatPageLetsIn()
        {
            using ( var scene = new BotScene() )
            {
                scene.RouteAsTheWebDoes( Rock.SystemGuid.Page.WORKFLOW_CONFIGURATION );
                var plain = scene.Doors.Person( scene.Doors.AddChatPerson( "Plain" ) );
                Assert.IsFalse( PageCache.Get( Rock.SystemGuid.Page.WORKFLOW_CONFIGURATION.AsGuid() ).IsAuthorized( Authorization.VIEW, plain ), "the scene: Rock's own pages keep out anyone but staff" );

                Assert.AreEqual( "/admin/general/workflows", ChatDoorHelper.WorkflowHelpUrlOf( scene.Doors.Person( scene.RockAdministratorId ) ) );
                Assert.IsNull( ChatDoorHelper.WorkflowHelpUrlOf( plain ) );
                Assert.IsNull( ChatDoorHelper.WorkflowHelpUrlOf( null ), "nobody signed in" );
            }
        }

        #endregion The page

        #region Workflows

        [TestMethod]
        public void TheWorkflowsAreFoundByTheBotSetting()
        {
            using ( var scene = new BotScene() )
            {
                var chip = scene.AddBot( "Chip" );
                var github = scene.AddBot( "GitHub" );

                var chipType = scene.AddWorkflowTypeSendingAs( chip, "Monday staff note" );
                var githubType = scene.AddWorkflowTypeSendingAs( github, "GitHub feed" );

                using ( var rockContext = new RockContext() )
                {
                    var found = ChatDoorHelper.ConfiguredWorkflowTypeIds( chip.Guid, rockContext );

                    CollectionAssert.Contains( found, chipType );
                    CollectionAssert.DoesNotContain( found, githubType, "another bot's workflow" );
                }
            }
        }

        #endregion Workflows

        #region Support

        /// <summary>
        /// A door scene with bots in it, each a fixture person of its own, taken away before the
        /// scene takes its people away.
        /// </summary>
        private sealed class BotScene : IDisposable
        {
            private readonly List<int> _workflowTypeIds = new List<int>();

            private readonly List<Guid> _ruleGuids = new List<Guid>();

            private readonly List<int> _grantedAliasIds = new List<int>();

            private readonly List<RouteBase> _routes = new List<RouteBase>();

            public BotScene()
            {
                Doors = new ChatDoorScene();

                using ( var rockContext = new RockContext() )
                {
                    var administratorsGuid = Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();
                    RockAdministratorId = new GroupMemberService( rockContext ).Queryable()
                        .Where( m => m.Group.Guid == administratorsGuid && m.GroupMemberStatus == GroupMemberStatus.Active )
                        .OrderBy( m => m.Id )
                        .Select( m => m.PersonId )
                        .First();
                }
            }

            public ChatDoorScene Doors { get; }

            /// <summary>
            /// A member of Rock's own administrators, whom every page and bot lets in.
            /// </summary>
            public int RockAdministratorId { get; }

            public ChatBot Load( int botId )
            {
                using ( var rockContext = new RockContext() )
                {
                    return Load( botId, rockContext );
                }
            }

            /// <summary>
            /// Gives one person an action on an entity, a bot or a page, taken away again when disposed.
            /// </summary>
            public void Allow( ISecured entity, string action, int personId )
            {
                using ( var rockContext = new RockContext() )
                {
                    Authorization.AllowPerson( entity, action, new PersonService( rockContext ).Get( personId ), rockContext );

                    var entityTypeId = entity.TypeId;
                    var aliasIds = new PersonAliasService( rockContext ).Queryable().Where( a => a.PersonId == personId ).Select( a => a.Id ).ToList();
                    _ruleGuids.AddRange( new AuthService( rockContext ).Queryable()
                        .Where( a => a.EntityTypeId == entityTypeId && a.EntityId == entity.Id && a.PersonAliasId.HasValue && aliasIds.Contains( a.PersonAliasId.Value ) )
                        .Select( a => a.Guid )
                        .ToList() );
                    _grantedAliasIds.AddRange( aliasIds );
                }

                Authorization.Clear();
            }

            /// <summary>
            /// Adds a page's routes to the route table as the web adds every page's at its start,
            /// so an address Rock builds for the page is the one a browser is given; taken away
            /// again when disposed.
            /// </summary>
            public void RouteAsTheWebDoes( string pageGuid )
            {
                var page = PageCache.Get( pageGuid.AsGuid() );
                Assert.IsTrue( page.PageRoutes.Any(), "the page has a route " + pageGuid );

                var before = RouteTable.Routes.ToList();
                foreach ( var route in page.PageRoutes )
                {
                    RouteTable.Routes.AddPageRoute( route.Route, new PageAndRouteId { PageId = page.Id, RouteId = route.Id } );
                }

                _routes.AddRange( RouteTable.Routes.Except( before ) );
            }

            /// <summary>
            /// The card a bot's face or name opens, as chat's block reads it for the person looking.
            /// </summary>
            public ChatProfileDetailsBag Card( int viewerId, ChatBot bot )
            {
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var viewer = new PersonService( rockContext ).Get( viewerId );
                    return ChatDoorHelper.GetProfileDetails( viewer, Doors.Alias( bot.PersonId ), Doors.Configuration, Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES, () => new Dictionary<string, object>(), rockContext );
                }
            }

            public ChatBot AddBot( string name, bool enrolled = false, string description = null )
            {
                var personId = enrolled ? Doors.AddChatPerson( name ) : Doors.Fixture.AddPerson( name );

                using ( var rockContext = new RockContext() )
                {
                    var bot = new ChatBot { PersonId = personId, Description = description, IsActive = true };
                    new ChatBotService( rockContext ).Add( bot );
                    rockContext.SaveChanges();

                    return bot;
                }
            }

            public ChatBot Load( int botId, RockContext rockContext )
            {
                return new ChatBotService( rockContext ).Queryable().Include( b => b.Person ).Single( b => b.Id == botId );
            }

            public ChatSessionContext Context( Person person, RockContext rockContext )
            {
                return ChatSessionHelper.BuildSessionContext( person, Doors.Configuration, rockContext );
            }

            public void AllowPost( ChatBot bot, int personId )
            {
                using ( var rockContext = new RockContext() )
                {
                    var saved = new ChatBotService( rockContext ).Get( bot.Id );
                    Authorization.AllowPerson( saved, ChatBot.PostAction, new PersonService( rockContext ).Get( personId ), rockContext );

                    var entityTypeId = EntityTypeCache.GetId<ChatBot>().Value;
                    _ruleGuids.AddRange( new AuthService( rockContext ).Queryable()
                        .Where( a => a.EntityTypeId == entityTypeId && a.EntityId == bot.Id )
                        .Select( a => a.Guid )
                        .ToList() );
                }
            }

            public bool IsEnrolled( int personId )
            {
                var chatPeople = Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid();

                using ( var rockContext = new RockContext() )
                {
                    return new GroupMemberService( rockContext ).Queryable()
                        .Any( m => m.Group.Guid == chatPeople && m.PersonId == personId );
                }
            }

            /// <summary>
            /// A workflow type whose one action is the send action set to the bot, as the
            /// workflow editor saves it.
            /// </summary>
            public int AddWorkflowTypeSendingAs( ChatBot bot, string name )
            {
                using ( var rockContext = new RockContext() )
                {
                    var actionEntityTypeId = EntityTypeCache.GetId<WorkflowActionType>().Value;
                    var sendEntityTypeId = EntityTypeCache.Get( typeof( ChatPlatformChannelMessageSend ) ).Id;
                    Rock.Attribute.Helper.UpdateAttributes( typeof( ChatPlatformChannelMessageSend ), actionEntityTypeId, "EntityTypeId", sendEntityTypeId.ToString(), rockContext );

                    var workflowType = new WorkflowType { Name = name, IsActive = true, ForeignKey = Doors.Fixture.ForeignKey };
                    var activityType = new WorkflowActivityType { Name = "Start", IsActive = true, IsActivatedWithWorkflow = true };
                    var actionType = new WorkflowActionType { Name = "Post", EntityTypeId = sendEntityTypeId };
                    activityType.ActionTypes.Add( actionType );
                    workflowType.ActivityTypes.Add( activityType );
                    new WorkflowTypeService( rockContext ).Add( workflowType );
                    rockContext.SaveChanges();
                    _workflowTypeIds.Add( workflowType.Id );

                    var botAttributeId = new AttributeService( rockContext ).Queryable()
                        .Where( a => a.EntityTypeId == actionEntityTypeId && a.EntityTypeQualifierColumn == "EntityTypeId" && a.EntityTypeQualifierValue == sendEntityTypeId.ToString() && a.Key == "Bot" )
                        .Select( a => a.Id )
                        .Single();

                    // The setting's list stores the bot's Guid as SQL Server writes it.
                    new AttributeValueService( rockContext ).Add( new AttributeValue { AttributeId = botAttributeId, EntityId = actionType.Id, Value = bot.Guid.ToString().ToUpperInvariant() } );
                    rockContext.SaveChanges();

                    return workflowType.Id;
                }
            }

            public void Dispose()
            {
                using ( var rockContext = new RockContext() )
                {
                    foreach ( var id in _workflowTypeIds )
                    {
                        rockContext.Database.ExecuteSqlCommand(
                            "DELETE FROM [AttributeValue] WHERE [EntityId] IN ( SELECT ac.[Id] FROM [WorkflowActionType] ac INNER JOIN [WorkflowActivityType] wat ON wat.[Id] = ac.[ActivityTypeId] WHERE wat.[WorkflowTypeId] = @p0 )"
                            + " AND [AttributeId] IN ( SELECT [Id] FROM [Attribute] WHERE [Key] = 'Bot' );"
                            + "DELETE FROM [WorkflowActionType] WHERE [ActivityTypeId] IN ( SELECT [Id] FROM [WorkflowActivityType] WHERE [WorkflowTypeId] = @p0 );"
                            + "DELETE FROM [WorkflowActivityType] WHERE [WorkflowTypeId] = @p0;"
                            + "DELETE FROM [WorkflowType] WHERE [Id] = @p0;",
                            id );
                    }

                    foreach ( var guid in _ruleGuids )
                    {
                        rockContext.Database.ExecuteSqlCommand( "DELETE FROM [Auth] WHERE [Guid] = @p0;", guid );
                    }

                    var audits = new AuthAuditLogService( rockContext );
                    audits.DeleteRange( audits.Queryable().Where( a => a.PersonAliasId.HasValue && _grantedAliasIds.Contains( a.PersonAliasId.Value ) ) );
                    rockContext.SaveChanges();
                }

                foreach ( var route in _routes )
                {
                    RouteTable.Routes.Remove( route );
                }

                Authorization.Clear();
                Doors.Dispose();
            }
        }

        #endregion Support
    }
}
