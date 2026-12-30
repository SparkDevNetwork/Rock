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
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Communication.Chat.Platform.Session;
using Rock.Tests.Shared.TestFramework;
using Rock.ViewModels.Blocks.Communication.Chat.ChatBots;

namespace Rock.Tests.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// A chat bot as Rock holds it: an identity with no session, secured with Post, whose person
    /// never changes and which no REST caller can reach.
    /// </summary>
    [TestClass]
    public class ChatBotDoorTests
    {
        /// <summary>
        /// The database each call says it comes from, which no test here has.
        /// </summary>
        private IDisposable _database;

        [TestInitialize]
        public void NameTheDatabase()
        {
            _database = ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" );
        }

        [TestCleanup]
        public void ForgetTheDatabase()
        {
            _database.Dispose();
        }

        private const int BotPersonId = 77;

        private static readonly Guid FirstQueued = new Guid( "c0000001-0000-4000-8000-000000000001" );

        private static readonly Guid SecondQueued = new Guid( "c0000002-0000-4000-8000-000000000002" );

        #region The bot's person

        [TestMethod]
        public void TheMintGateRefusesABotsPerson()
        {
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            var person = ChatSessionFixture.Adult();
            person.Id = BotPersonId;
            rockContext.Set<ChatBot>().Add( new ChatBot { Id = 1, PersonId = BotPersonId, IsActive = true } );

            var result = ChatSessionHelper.Evaluate( person, ChatSessionFixture.ValidConfig(), rockContext );

            // A bot holds no session: it posts only through the page and the workflow action, each
            // under the church's sync credential after its own check.
            Assert.AreEqual( ChatMintGate.Bot, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void TheMintGateRefusesABotsPersonWhenTheBotIsOff()
        {
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            var person = ChatSessionFixture.Adult();
            person.Id = BotPersonId;
            rockContext.Set<ChatBot>().Add( new ChatBot { Id = 1, PersonId = BotPersonId, IsActive = false } );

            Assert.AreEqual( ChatMintGate.Bot, ChatSessionHelper.Evaluate( person, ChatSessionFixture.ValidConfig(), rockContext ).Gate );
        }

        [TestMethod]
        public void TheMintGateLetsInAPersonNoBotIs()
        {
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            rockContext.Set<ChatBot>().Add( new ChatBot { Id = 1, PersonId = BotPersonId, IsActive = true } );

            Assert.AreEqual( ChatMintGate.Ok, ChatSessionHelper.Evaluate( ChatSessionFixture.Adult(), ChatSessionFixture.ValidConfig(), rockContext ).Gate );
        }

        [TestMethod]
        public void ABotsPersonIsRefusedOnChange()
        {
            Assert.IsTrue( ChatBot.IsPersonChanged( 10, 11 ) );
            Assert.IsTrue( ChatBot.IsPersonChanged( null, 11 ) );
            Assert.IsFalse( ChatBot.IsPersonChanged( 10, 10 ) );
        }

        #endregion The bot's person

        #region The model

        [TestMethod]
        public void ABotHasNoGeneratedRestEndpoint()
        {
            Assert.IsNull( typeof( ChatBot ).GetCustomAttribute<CodeGenerateRestAttribute>(), "the code generator writes a REST controller for a model that carries it" );

            var controllers = typeof( Rock.Rest.ApiControllerBase ).Assembly.GetTypes()
                .Where( t => t.BaseType != null && t.BaseType.IsGenericType && t.BaseType.GetGenericArguments().Contains( typeof( ChatBot ) ) );

            Assert.IsFalse( controllers.Any(), "a REST controller over the bot" );
        }

        [TestMethod]
        public void ABotIsSecuredWithPost()
        {
            Assert.IsTrue( new ChatBot().SupportedActions.ContainsKey( ChatBot.PostAction ) );
            Assert.AreEqual( "Post", ChatBot.PostAction );
        }

        #endregion The model

        #region The person

        [TestMethod]
        public void ThePageFindsItsPersonAsChatDoes()
        {
            // The unit tests cannot load the blocks project, so its source is read, as chat's own
            // block's is. An impersonation or a token link is not the person, so the page finds
            // nobody for it, and nobody holds no Post: nothing reaches the platform in their name.
            var source = System.IO.File.ReadAllText( System.IO.Path.Combine( RepositoryRoot(), "Rock.Blocks", "Communication", "Chat", "ChatBots.cs" ) );

            Assert.AreEqual( 1, System.Text.RegularExpressions.Regex.Matches( source, @"GetCurrentPerson\(\)" ).Count, "the page reads the person somewhere other than its chat person" );
            Assert.IsTrue( source.Contains( "ChatSessionHelper.MayUseChat( RequestContext ) ? GetCurrentPerson() : null" ), "the page's person does not ask who may use chat" );
            Assert.AreEqual( 3, System.Text.RegularExpressions.Regex.Matches( source, @"= GetChatPerson\(\)" ).Count, "the page load, every bot's call and making a bot find the person as chat's" );
        }

        #endregion The person

        #region Rights

        [TestMethod]
        public void PostingNeedsPost()
        {
            var rights = ChatDoorHelper.RightsFrom( mayView: true, mayPost: false, mayEdit: false, ChatMintGate.Ok );

            Assert.IsTrue( rights.CanView );
            Assert.IsFalse( rights.CanPost );
            Assert.IsTrue( ChatDoorHelper.RefusalToPost( OnBot(), rights ).IsForbidden );
        }

        [TestMethod]
        public void APostHolderChatsGatesRefuseIsAViewer()
        {
            // Banned from chat, or under its age gate: the page must not be the way around it.
            foreach ( var gate in new[] { ChatMintGate.Banned, ChatMintGate.AgeRestricted, ChatMintGate.AgeVerificationRequired, ChatMintGate.Inactive } )
            {
                var rights = ChatDoorHelper.RightsFrom( mayView: true, mayPost: true, mayEdit: false, gate );

                Assert.IsTrue( rights.CanView, gate.ToString() );
                Assert.IsFalse( rights.CanPost, gate.ToString() );
            }
        }

        [TestMethod]
        public void ManyBotsAskTheViewersChatGatesOnce()
        {
            // The gates read the database four times, and they depend on the viewer alone, so the
            // page's list of 20 bots asks them once, not 20 times.
            var asked = 0;
            var gate = new Lazy<ChatMintGate>( () => { asked++; return ChatMintGate.Ok; } );
            var viewer = new Person { Id = 5 };

            foreach ( var _ in Enumerable.Range( 1, 3 ) )
            {
                Assert.IsTrue( ChatDoorHelper.BotRightsOf( AuthorizedBot( true ), viewer, gate ).CanPost );
            }

            Assert.AreEqual( 1, asked );
        }

        [TestMethod]
        public void APageOfManyBotsAsksTheViewersChatGatesOnce()
        {
            // The list asks every bot's rights; the gates depend on the viewer alone and read the
            // database four times, so a page of many bots asks them once.
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            foreach ( var id in new[] { 1, 2, 3 } )
            {
                var bot = AuthorizedBot( true );
                bot.Id = id;
                bot.IsActive = true;
                bot.Person = new Person { Id = 100 + id, LastName = "Bot " + id };
                rockContext.Set<ChatBot>().Add( bot );
            }

            var asked = 0;
            var bots = ChatDoorHelper.ListBots( new Person { Id = 5 }, ChatSessionFixture.ValidConfig(), rockContext, () => { asked++; return ChatMintGate.Ok; } );

            Assert.AreEqual( 3, bots.Count );
            Assert.IsTrue( bots.All( b => b.CanPost ) );
            Assert.AreEqual( 1, asked );
        }

        [TestMethod]
        public void AViewerWithoutPostIsNeverAskedTheGates()
        {
            var asked = 0;
            var gate = new Lazy<ChatMintGate>( () => { asked++; return ChatMintGate.Ok; } );

            var rights = ChatDoorHelper.BotRightsOf( AuthorizedBot( false ), new Person { Id = 5 }, gate );

            Assert.IsFalse( rights.CanPost );
            Assert.AreEqual( 0, asked, "the gates read the database, so only someone who would post asks them" );
        }

        [TestMethod]
        public void APosterIsPushedOnlyWhenTheirPostEnrolsThem()
        {
            // Someone enrolled just now has no row on the platform until they are pushed; someone
            // already enrolled does, so a later post never waits for a push.
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            var person = ChatSessionFixture.Adult();
            var pushes = 0;

            Assert.IsTrue( ChatDoorHelper.EnsureEnrolledToPost( person, ChatSessionFixture.ValidConfig(), rockContext, () => pushes++ ), "the first post" );
            Assert.AreEqual( 1, pushes, "the first post enrols them" );
            Assert.IsTrue( ChatDoorHelper.EnsureEnrolledToPost( person, ChatSessionFixture.ValidConfig(), rockContext, () => pushes++ ), "a later post" );
            Assert.AreEqual( 1, pushes, "a later post" );
        }

        [TestMethod]
        public void PostAndEditEachImplyView()
        {
            Assert.IsTrue( ChatDoorHelper.RightsFrom( false, true, false, ChatMintGate.Ok ).CanView );
            Assert.IsTrue( ChatDoorHelper.RightsFrom( false, false, true, ChatMintGate.Ok ).CanView );
            Assert.IsFalse( ChatDoorHelper.RightsFrom( false, false, false, ChatMintGate.Ok ).CanView );
        }

        [TestMethod]
        public void SomeoneWhoMayNotViewTheBotIsAnsweredAsForAMissingBot()
        {
            var refusal = ChatDoorHelper.RefusalToPost( OnBot(), ChatDoorHelper.RightsFrom( false, false, false, ChatMintGate.Ok ) );

            Assert.IsTrue( refusal.IsNotFound );
            Assert.AreEqual( ChatDoorHelper.BotNotFoundMessage, refusal.Refusal );
        }

        [TestMethod]
        public void AnOffBotTakesNoPostFromThePage()
        {
            var bot = OnBot();
            bot.IsActive = false;

            var refusal = ChatDoorHelper.RefusalToPost( bot, ChatDoorHelper.RightsFrom( true, true, true, ChatMintGate.Ok ) );

            Assert.AreEqual( "Chip is turned off. Turn it on to post.", refusal.Refusal );
        }

        [TestMethod]
        public void APostHolderMayPostAsAnOnBot()
        {
            Assert.IsNull( ChatDoorHelper.RefusalToPost( OnBot(), ChatDoorHelper.RightsFrom( true, true, false, ChatMintGate.Ok ) ) );
        }

        [TestMethod]
        public void RocksSecurityIsOfferedOnlyToSomeoneWhoMayAdministrateTheBot()
        {
            // Rock's security dialog asks for Administrate, so someone holding Edit alone would be
            // sent to a refusal.
            using ( TestHelper.CreateScopedRockApp() )
            {
                var person = new Person { Id = 5 };

                Assert.IsFalse( ChatDoorHelper.SecurityEntityTypeIdKeyOf( AuthorizedBot( mayPost: true ), person ).IsNullOrWhiteSpace(), "someone who may administrate it" );
                Assert.IsNull( ChatDoorHelper.SecurityEntityTypeIdKeyOf( AuthorizedBot( mayPost: true, mayAdministrate: false ), person ), "someone who may only edit it" );
                Assert.IsNull( ChatDoorHelper.SecurityEntityTypeIdKeyOf( AuthorizedBot( mayPost: true ), null ), "nobody signed in" );
            }
        }

        [TestMethod]
        public void AnOpenedBotOffersRocksSecurityOnlyToSomeoneWhoMayAdministrateIt()
        {
            using ( var app = TestHelper.CreateScopedRockApp() )
            {
                foreach ( var mayAdministrate in new[] { true, false } )
                {
                    // Neither person has an alias, so the bot opens without asking the platform. The
                    // reader may not edit it, since an editor's workflows are read by SQL no mock
                    // answers, so the key here follows Administrate alone.
                    var bot = AuthorizedBot( mayPost: false, mayAdministrate: mayAdministrate, mayEdit: false );
                    bot.Id = 1;
                    bot.Person = new Person { Id = BotPersonId, LastName = "Chip" };

                    var opened = ChatDoorHelper.OpenBot( bot, new Person { Id = 5 }, null, ChatSessionFixture.ValidConfig(), app.App.CreateRockContext() );

                    Assert.IsTrue( opened.IsOk, opened.Refusal );
                    Assert.AreEqual( mayAdministrate, opened.Value.SecurityEntityTypeIdKey.IsNotNullOrWhiteSpace() );
                }
            }
        }

        [TestMethod]
        public void ThePageOffersRocksSecurityForANewBotByTheSameRight()
        {
            // The unit tests cannot load the blocks project, so its source is read.
            var source = System.IO.File.ReadAllText( System.IO.Path.Combine( RepositoryRoot(), "Rock.Blocks", "Communication", "Chat", "ChatBots.cs" ) );

            Assert.IsTrue( source.Contains( "box.SecurityEntityTypeIdKey = ChatDoorHelper.SecurityEntityTypeIdKeyOf( new ChatBot(), person );" ) );
        }

        #endregion Rights

        #region What a viewer is told

        [TestMethod]
        public void AViewersAnswerCarriesNoPostersNorWorkflows()
        {
            var rights = ChatDoorHelper.RightsFrom( mayView: true, mayPost: false, mayEdit: false, ChatMintGate.Ok );
            var timeline = new ChatPlatformSyncHelper.BotTimeline
            {
                Posts = new List<ChatPlatformSyncHelper.BotPost> { PersonPost( 5 ), WorkflowPost( 6 ) },
                Workflows = new List<ChatPlatformSyncHelper.BotWorkflowPost> { new ChatPlatformSyncHelper.BotWorkflowPost { WorkflowTypeId = 3, LastPostedAt = DateTimeOffset.Now } }
            };

            var detail = ChatDoorHelper.ShapeDetail( rights, new ChatBotBag(), timeline, new List<string> { "Chat Administrators" }, new[] { 3 }, null );

            Assert.AreEqual( 2, detail.Posts.Count, "the posts themselves, as members see them" );
            Assert.IsTrue( detail.Posts.All( p => p.Poster == null ), "who posted" );
            Assert.AreEqual( 0, detail.Workflows.Count, "the workflows" );
            Assert.IsNull( detail.SecurityEntityTypeIdKey );
            CollectionAssert.AreEqual( new[] { "Chat Administrators" }, detail.PosterNames, "who can post is told to a viewer" );
        }

        [TestMethod]
        public void AFeedPageCarriesTheCursorItsNextOlderPageIsReadFrom()
        {
            var page = ChatPlatformSyncHelper.PlatformClient.ReadBotTimeline( JObject.Parse( "{\"posts\":[],\"next_cursor\":41,\"workflows\":[]}" ) );
            var last = ChatPlatformSyncHelper.PlatformClient.ReadBotTimeline( JObject.Parse( "{\"posts\":[],\"next_cursor\":null,\"workflows\":[]}" ) );

            // Only the newest 50 would be reachable otherwise, and a feed posts thousands a year.
            Assert.AreEqual( 41L, page.NextCursor );
            Assert.IsNull( last.NextCursor );

            var rights = ChatDoorHelper.RightsFrom( mayView: true, mayPost: false, mayEdit: false, ChatMintGate.Ok );
            Assert.AreEqual( 41L, ChatDoorHelper.ShapeDetail( rights, new ChatBotBag(), page, new List<string>(), new int[0], null ).NextCursor );
        }

        [TestMethod]
        public void PostsAreShownOldestFirst()
        {
            var timeline = new ChatPlatformSyncHelper.BotTimeline { Posts = new List<ChatPlatformSyncHelper.BotPost> { PersonPost( 9 ), PersonPost( 4 ) } };

            var detail = ChatDoorHelper.ShapeDetail( ChatDoorHelper.RightsFrom( true, false, false, ChatMintGate.Ok ), new ChatBotBag(), timeline, new List<string>(), new int[0], null );

            CollectionAssert.AreEqual( new long[] { 4, 9 }, detail.Posts.Select( p => ( long ) ( ( JObject ) p.Message )["id"] ).ToList() );
        }

        [TestMethod]
        public void APosterSeesWhoPostedEachPost()
        {
            var post = ChatDoorHelper.ToPostBag( PersonPost( 5 ), true, new Dictionary<Guid, string> { [TedAlias] = "Ted Decker" } );

            Assert.AreEqual( "person", post.Poster.Kind );
            Assert.AreEqual( "Ted Decker", post.Poster.Name );
            Assert.IsNull( ChatDoorHelper.ToPostBag( PersonPost( 5 ), false, new Dictionary<Guid, string> { [TedAlias] = "Ted Decker" } ).Poster );
        }

        #endregion What a viewer is told

        #region Workflows

        [TestMethod]
        public void TheWorkflowsListSetTypesAndTypesTheRecordShows()
        {
            var at = new DateTimeOffset( 2026, 12, 14, 9, 0, 0, TimeSpan.Zero );
            var rows = ChatDoorHelper.WorkflowRows(
                new[] { 1 },
                new[]
                {
                    new ChatPlatformSyncHelper.BotWorkflowPost { WorkflowTypeId = 1, LastPostedAt = at },
                    new ChatPlatformSyncHelper.BotWorkflowPost { WorkflowTypeId = 2, LastPostedAt = at.AddDays( -3 ) }
                },
                id => ( "Type " + id, "/page/9?workflowTypeId=" + id ) );

            // A type set to the bot with its last post; a type no longer set to it that posted as it.
            Assert.AreEqual( 2, rows.Count );
            Assert.AreEqual( "Type 1", rows[0].Name );
            Assert.AreEqual( at, rows[0].LastPostedAt );
            Assert.AreEqual( "Type 2", rows[1].Name );
            Assert.AreEqual( at.AddDays( -3 ), rows[1].LastPostedAt );
        }

        [TestMethod]
        public void ASetTypeThatHasNotPostedIsListedWithNoTime()
        {
            var rows = ChatDoorHelper.WorkflowRows( new[] { 7 }, new ChatPlatformSyncHelper.BotWorkflowPost[0], id => ( "Monday staff note", "/x" ) );

            Assert.AreEqual( 1, rows.Count );
            Assert.IsNull( rows[0].LastPostedAt );
        }

        [TestMethod]
        public void ATypeRockNoLongerHasIsLeftOut()
        {
            var rows = ChatDoorHelper.WorkflowRows( new int[0], new[] { new ChatPlatformSyncHelper.BotWorkflowPost { WorkflowTypeId = 8 } }, id => null );

            Assert.AreEqual( 0, rows.Count );
        }

        #endregion Workflows

        #region The send action

        [TestMethod]
        public void TheActionRefusesASenderAndABotTogether()
        {
            Assert.AreEqual( "Choose a sender or a bot, not both.", ChatDoorHelper.RefusalOfSenderAndBot( true, true ) );
            Assert.IsNull( ChatDoorHelper.RefusalOfSenderAndBot( true, false ) );
            Assert.IsNull( ChatDoorHelper.RefusalOfSenderAndBot( false, true ) );
        }

        [TestMethod]
        public void TheActionsBotIsAFixedSettingWithNoAttributeChoice()
        {
            var bot = typeof( Rock.Workflow.Action.Communications.ChatPlatformChannelMessageSend )
                .GetCustomAttributes<Rock.Attribute.FieldAttribute>()
                .SingleOrDefault( a => a.Key == "Bot" );

            Assert.IsNotNull( bot, "the action offers a Bot setting" );

            // A workflow attribute setting would let a webhook's form or any trigger choose the bot.
            Assert.IsNotInstanceOfType( bot, typeof( Rock.Attribute.WorkflowAttributeAttribute ) );
            Assert.IsNotInstanceOfType( bot, typeof( Rock.Attribute.WorkflowTextOrAttributeAttribute ) );
        }

        [TestMethod]
        public void TheActionsOverviewSaysItCanPostAsABot()
        {
            var overview = typeof( Rock.Workflow.Action.Communications.ChatPlatformChannelMessageSend )
                .GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()
                .Description;

            // The Overview is what a workflow's author reads before the settings, so it says all
            // three ways a post is signed.
            StringAssert.Contains( overview, "as a bot" );
        }

        #endregion The send action

        #region Who can post

        [TestMethod]
        public void WhoCanPostIsNamedInPlainWordsNeverRocksMarkup()
        {
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            rockContext.Set<Person>().Add( new Person { Id = 40, NickName = "Ted", LastName = "Decker" } );
            rockContext.Set<Group>().Add( new Group { Id = 41, Name = "RSR - Rock Administration", GroupTypeId = 1 } );
            var rules = new List<Rock.Security.AuthRule>
            {
                new Rock.Security.AuthRule( 1, 5, "A", SpecialRole.None, null, null, 41, 0 ),
                new Rock.Security.AuthRule( 2, 5, "A", SpecialRole.None, 40, null, null, 1 ),
                new Rock.Security.AuthRule( 3, 5, "A", SpecialRole.AllAuthenticatedUsers, null, null, null, 2 ),
                new Rock.Security.AuthRule( 4, 5, "D", SpecialRole.None, null, null, ChatSessionFixture.ChatAdministratorsGroupId, 3 ),
                new Rock.Security.AuthRule( 5, 5, "A", SpecialRole.None, null, null, 41, 4 )
            };

            var names = ChatDoorHelper.PosterNames( rules, rockContext );

            // Rock's own display name for a rule is markup ("<small>(Role)</small>") the page would
            // show as text; the role's or the person's own name is what a sentence reads.
            CollectionAssert.AreEqual( new[] { "RSR - Rock Administration", "Ted Decker", "All Authenticated Users" }, names );
            Assert.IsFalse( names.Any( name => name.Contains( "<" ) || name.Contains( ">" ) ) );
        }

        [TestMethod]
        public void ARuleForSomeoneRockNoLongerHasNamesNobody()
        {
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            var rules = new List<Rock.Security.AuthRule>
            {
                new Rock.Security.AuthRule( 1, 5, "A", SpecialRole.None, 404, null, null, 0 ),
                new Rock.Security.AuthRule( 2, 5, "A", SpecialRole.None, null, null, 405, 1 )
            };

            Assert.AreEqual( 0, ChatDoorHelper.PosterNames( rules, rockContext ).Count );
        }

        #endregion Who can post

        #region Refusals in words

        [TestMethod]
        public void ARefusalKeepsThePlatformsSentenceNeverItsLogText()
        {
            // The data API reports a raise with the code as its message, the log's text as its
            // details (for the send limit, the seconds to wait) and the person's sentence as its hint.
            var refusal = ChatPlatformSyncHelper.PlatformClient.ReadBotRefusal( JObject.Parse( "{\"code\":\"PT429\",\"message\":\"rpc.rate_limited\",\"details\":\"4\",\"hint\":\"You're sending messages too quickly. Wait a moment and try again.\"}" ) );

            Assert.AreEqual( "rpc.rate_limited", refusal.Code );
            Assert.AreEqual( "You're sending messages too quickly. Wait a moment and try again.", refusal.Sentence );
            Assert.IsNull( ChatPlatformSyncHelper.PlatformClient.ReadBotRefusal( JObject.Parse( "{\"error\":\"gateway\"}" ) ) );
        }

        [TestMethod]
        public void AnAnswerWithoutThePlatformsCodeIsNoRefusal()
        {
            // The data API's own errors carry a developer's hint, such as which function it guessed
            // was meant; only a code in the platform's own shape is a refusal with a sentence.
            var dataApiError = JObject.Parse( "{\"code\":\"PGRST202\",\"details\":\"Searched for the function public.chat_bot_post with parameter p_body\",\"hint\":\"Perhaps you meant to call the function public.chat_bot_post(p_actor_alias, p_body)\",\"message\":\"Could not find the function public.chat_bot_post(p_body) in the schema cache\"}" );

            Assert.IsNull( ChatPlatformSyncHelper.PlatformClient.ReadBotRefusal( dataApiError ) );
            Assert.IsNull( ChatPlatformSyncHelper.PlatformClient.ReadBotRefusal( JObject.Parse( "{\"message\":\"rpc.Rate limited\",\"hint\":\"Some words\"}" ) ) );
            Assert.IsNull( ChatPlatformSyncHelper.PlatformClient.ReadBotRefusal( JObject.Parse( "{\"message\":\"pgrst.rate_limited\",\"hint\":\"Some words\"}" ) ) );
            Assert.AreEqual( "door.bot_off", ChatPlatformSyncHelper.PlatformClient.ReadBotRefusal( JObject.Parse( "{\"message\":\"door.bot_off\"}" ) ).Code );
        }

        [TestMethod]
        public void EveryRefusalTheBotDoorsMeetReadsAsASentence()
        {
            var sentences = new Dictionary<string, string>
            {
                ["authz.not_member"] = "You can't post in that channel.",
                ["authz.sender_not_allowed"] = "The bot can't post in that channel.",
                ["authz.no_mention_all_right"] = "A bot can't mention everyone.",
                ["rpc.channel_not_found"] = "That channel no longer exists.",
                ["rpc.rate_limited"] = "Too many posts too quickly. Wait a moment and try again.",
                ["rpc.word_not_allowed"] = "This post has a word that isn't allowed in chat. Change it and try again.",
                ["rpc.bad_body"] = "A post needs some words, up to 5,000 characters.",
                ["rpc.bad_request"] = "That could not be done as asked.",
                ["rpc.message_not_found"] = "That post no longer exists.",
                ["rpc.message_deleted"] = "That post was deleted.",
                ["rpc.message_hidden"] = "That post was hidden by a moderator, so it can't be changed.",
                ["rpc.not_editable"] = "This post can't be edited."
            };

            // Whatever the platform sent beside the code: its log text or a sentence of its own.
            foreach ( var refusal in sentences )
            {
                Assert.AreEqual( refusal.Value, ChatDoorHelper.BotRefusalSentence( refusal.Key, "4" ), refusal.Key );
                Assert.AreEqual( refusal.Value, ChatDoorHelper.BotRefusalSentence( refusal.Key, null ), refusal.Key );
            }
        }

        [TestMethod]
        public void AClosedChatSaysTheChurchsOwnWords()
        {
            // Read only and maintenance carry the church's banner, which is what chat itself shows.
            Assert.AreEqual( "Chat is back at noon.", ChatDoorHelper.BotRefusalSentence( "rpc.read_only", "Chat is back at noon." ) );
            Assert.AreEqual( "Chat is read only right now. You can read posts but not post.", ChatDoorHelper.BotRefusalSentence( "rpc.read_only", null ) );
            Assert.AreEqual( "Chat is down for maintenance. Try again soon.", ChatDoorHelper.BotRefusalSentence( "rpc.maintenance", " " ) );
        }

        [TestMethod]
        public void ARefusalThePageHasNoWordsForSaysThePlatformsSentenceOrNothing()
        {
            Assert.AreEqual( "Chat's own words.", ChatDoorHelper.BotRefusalSentence( "rpc.added_later", "Chat's own words." ) );
            Assert.IsNull( ChatDoorHelper.BotRefusalSentence( "rpc.added_later", null ) );
        }

        #endregion Refusals in words

        #region The card

        [TestMethod]
        public void ABotsCardIsItsDescriptionAsPlainText()
        {
            var card = ChatDoorHelper.BotCard( new ChatBot { Description = "  {{ Person.Email }} <b>news</b>  " }, null );

            Assert.IsTrue( card.IsBot );
            Assert.AreEqual( "{{ Person.Email }} <b>news</b>", card.BotDescription, "never run as a template" );
            Assert.IsNull( card.LavaHtml );
            Assert.IsNull( card.PersonProfileUrl );
            Assert.IsNull( card.Email );
            Assert.IsFalse( card.IsShown );
            Assert.IsNull( card.BotPageUrl, "no way in for nobody signed in" );
        }

        /// <summary>
        /// The Chat Bots page opens on the bot its address names, as a card's Details links to it,
        /// only when the page lists that bot for the person; any other key opens it as a bare
        /// address does.
        /// </summary>
        [TestMethod]
        public void ThePageOpensTheBotItsAddressNamesOnlyWhereItListsIt()
        {
            var listed = new List<ChatBotBag> { new ChatBotBag { IdKey = "Kx8pQ" }, new ChatBotBag { IdKey = "Zr4tW" } };

            Assert.AreEqual( "Zr4tW", ChatDoorHelper.BotToOpen( listed, "Zr4tW" ) );
            Assert.IsNull( ChatDoorHelper.BotToOpen( listed, "Qq1aB" ), "a bot not listed for the person" );
            Assert.IsNull( ChatDoorHelper.BotToOpen( listed, "zr4tw" ), "a key is exact" );
            Assert.IsNull( ChatDoorHelper.BotToOpen( listed, null ), "no bot named" );
        }

        #endregion The card

        #region An edit's facts

        /// <summary>
        /// A fact the editor left alone comes as null and keeps what Rock holds, which somebody else
        /// may have changed since the dialog opened.
        /// </summary>
        [TestMethod]
        public void AnEditKeepsTheFactsItLeavesOut()
        {
            var bot = OnBot();
            bot.Person.LastName = "Front Desk";
            bot.Person.PhotoId = 5;
            bot.Description = "Says hello";

            ChatDoorHelper.ApplyBotFacts( bot, null, " Answers questions ", false, null );

            Assert.AreEqual( "Front Desk", bot.Person.LastName, "the name somebody else gave it" );
            Assert.AreEqual( "Answers questions", bot.Description );
            Assert.AreEqual( 5, bot.Person.PhotoId );

            ChatDoorHelper.ApplyBotFacts( bot, "Welcome Desk", null, true, null );

            Assert.AreEqual( "Welcome Desk", bot.Person.LastName );
            Assert.AreEqual( "Answers questions", bot.Description, "the description it left out" );
            Assert.IsNull( bot.Person.PhotoId );
        }

        [TestMethod]
        public void AnEditCanEmptyTheDescription()
        {
            var bot = OnBot();
            bot.Description = "Says hello";

            ChatDoorHelper.ApplyBotFacts( bot, null, string.Empty, false, null );

            Assert.AreEqual( string.Empty, bot.Description );
        }

        #endregion An edit's facts

        #region Whose words a case is about

        private static readonly Guid TedAlias = new Guid( "11111111-1111-4111-8111-111111111111" );

        private static readonly Guid ChipAlias = new Guid( "22222222-2222-4222-8222-222222222222" );

        private static readonly Guid CindyAlias = new Guid( "33333333-3333-4333-8333-333333333333" );

        private static readonly Guid AlishaAlias = new Guid( "55555555-5555-4555-8555-555555555555" );

        // The alias Ted had before a merge, which Rock still finds him by.
        private static readonly Guid TedOldAlias = new Guid( "66666666-6666-4666-8666-666666666666" );

        [TestMethod]
        public void ACaseOnABotPostIsAboutEveryoneWhoWroteIt()
        {
            var row = JObject.Parse( "{\"id\":4,\"subject_kind\":\"message\",\"message_id\":90,\"channel_id\":\"44444444-4444-4444-8444-444444444444\",\"subject_alias\":\"" + ChipAlias + "\",\"opened_at\":\"2026-12-14T09:00:00Z\",\"status\":\"open\",\"writers\":[\"" + ChipAlias + "\",\"" + TedAlias + "\",\"" + CindyAlias + "\"]}" );

            var moderationCase = ChatPlatformSyncHelper.PlatformClient.ReadCase( row );

            // Ted posted it as Chip and Cindy edited it after: neither moderates it.
            Assert.IsTrue( moderationCase.IsAbout( new HashSet<Guid> { TedAlias } ), "the poster" );
            Assert.IsTrue( moderationCase.IsAbout( new HashSet<Guid> { CindyAlias } ), "an earlier editor" );
            Assert.IsFalse( moderationCase.IsAbout( new HashSet<Guid> { Guid.NewGuid() } ), "anyone else" );
        }

        [TestMethod]
        public void ACaseOnABotPostNamesWhoPostedIt()
        {
            var byTed = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( "{\"actor_alias\":\"" + TedAlias + "\",\"editor_alias\":null,\"source\":\"person\",\"workflow_type_id\":null,\"workflow_id\":null}" ) ) );
            var byWorkflow = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( "{\"actor_alias\":null,\"editor_alias\":null,\"source\":\"workflow\",\"workflow_type_id\":41,\"workflow_id\":4100}" ) ) );
            var byPerson = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( "null" ) ) );

            Assert.IsNotNull( byTed.BotPost, "who posted the bot's post was not read" );
            Assert.IsNotNull( byWorkflow.BotPost, "which workflow posted the bot's post was not read" );
            Assert.AreEqual( TedAlias, byTed.BotPost.ActorAlias );
            Assert.IsNull( byTed.BotPost.WorkflowTypeId );
            Assert.AreEqual( 41, byWorkflow.BotPost.WorkflowTypeId );
            Assert.IsNull( byWorkflow.BotPost.ActorAlias );
            Assert.IsNull( byPerson.BotPost, "a person's own message is no bot post" );
        }

        [TestMethod]
        public void ACaseOnABotPostNamesEveryoneWhoseWordsItHolds()
        {
            // Ted posts as Chip, Alisha edits it into abuse, Bob reports it, Ted edits it back. The
            // record's last editor is Ted again, but the words the moderator reads are Alisha's.
            var botPost = "{\"actor_alias\":\"" + TedAlias + "\",\"editor_alias\":\"" + TedAlias + "\",\"source\":\"person\",\"workflow_type_id\":null,\"workflow_id\":null}";
            var editedBack = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( botPost, ChipAlias, TedAlias, AlishaAlias ) ) );
            var editedByTwo = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( botPost, ChipAlias, TedAlias, AlishaAlias, CindyAlias ) ) );

            Assert.AreEqual( "Posted by Ted Decker as Chip; also written by Alisha Marble", editedBack.BotPostedBy( PersonOf, id => null ) );
            Assert.AreEqual( "Posted by Ted Decker as Chip; also written by Alisha Marble and Cindy Decker", editedByTwo.BotPostedBy( PersonOf, id => null ) );
        }

        [TestMethod]
        public void ACaseOnABotPostNamesEachWriterOnce()
        {
            // Ted posted and edited it himself; then Ted posted it under the alias he had before a
            // merge and edited it under the one he has now: one person, named once.
            var byTed = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( "{\"actor_alias\":\"" + TedAlias + "\",\"editor_alias\":\"" + TedAlias + "\",\"source\":\"person\",\"workflow_type_id\":null,\"workflow_id\":null}", ChipAlias, TedAlias ) ) );
            var acrossAMerge = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( "{\"actor_alias\":\"" + TedOldAlias + "\",\"editor_alias\":\"" + TedAlias + "\",\"source\":\"person\",\"workflow_type_id\":null,\"workflow_id\":null}", ChipAlias, TedAlias ) ) );
            var byWorkflow = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( "{\"actor_alias\":null,\"editor_alias\":\"" + CindyAlias + "\",\"source\":\"workflow\",\"workflow_type_id\":41,\"workflow_id\":4100}", ChipAlias, CindyAlias ) ) );
            var byPerson = ChatPlatformSyncHelper.PlatformClient.ReadCase( JObject.Parse( CaseRow( "null", TedAlias ) ) );

            Assert.AreEqual( "Posted by Ted Decker as Chip", byTed.BotPostedBy( PersonOf, id => null ) );
            Assert.AreEqual( "Posted by Ted Decker as Chip", acrossAMerge.BotPostedBy( PersonOf, id => null ) );
            Assert.AreEqual( "Posted by the Welcome workflow as Chip; also written by Cindy Decker", byWorkflow.BotPostedBy( PersonOf, id => "Welcome" ) );
            Assert.IsNull( byPerson.BotPostedBy( PersonOf, id => null ), "a person's own message is no bot post" );
        }

        [TestMethod]
        public void ACaseIsAboutItsSubject()
        {
            var moderationCase = new ChatPlatformSyncHelper.ModerationCase { SubjectKind = "person", SubjectAlias = TedAlias };

            Assert.IsTrue( moderationCase.IsAbout( new HashSet<Guid> { TedAlias } ) );
            Assert.IsFalse( moderationCase.IsAbout( new HashSet<Guid> { CindyAlias } ) );
        }

        #endregion Whose words a case is about

        #region The platform's answers

        [TestMethod]
        public void APostIsReadWithItsChannelAndPoster()
        {
            var post = ChatPlatformSyncHelper.ReadBotPost( JObject.Parse( "{\"message\":{\"id\":12,\"body\":\"hi\"},\"channel\":{\"channel_id\":\"44444444-4444-4444-8444-444444444444\",\"name\":\"General\"},\"source\":\"person\",\"actor_alias\":\"" + TedAlias + "\",\"workflow_type_id\":null}" ) );

            Assert.AreEqual( 12, post.MessageId );
            Assert.AreEqual( "General", ( string ) post.Channel["name"] );
            Assert.AreEqual( TedAlias, post.ActorAlias );
            Assert.IsNull( post.WorkflowTypeId );
        }

        [TestMethod]
        public void APostWithoutItsMessageOrChannelIsNotAPost()
        {
            Assert.IsNull( ChatPlatformSyncHelper.ReadBotPost( JObject.Parse( "{\"message\":{\"id\":12}}" ) ) );
            Assert.IsNull( ChatPlatformSyncHelper.ReadBotPost( JObject.Parse( "{\"channel\":{}}" ) ) );
            Assert.IsNull( ChatPlatformSyncHelper.ReadBotPost( null ) );
        }

        [TestMethod]
        public void APostMadeButNotReadBackIsMadeWithNoPost()
        {
            // The post went out and only the read of it back failed: a refusal would keep its words
            // in the box with Send live, and a second Enter would post them again.
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            var unreached = ChatDoorHelper.ReadBack( 9, ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline>.Failed( "the chat platform could not be reached" ), rockContext );
            var refused = ChatDoorHelper.ReadBack( 9, ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline>.Refused( "rpc.rate_limited", null ), rockContext );
            var notInThePage = ChatDoorHelper.ReadBack( 9, ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline>.Ok( new ChatPlatformSyncHelper.BotTimeline() ), rockContext );

            foreach ( var answer in new[] { unreached, refused, notInThePage } )
            {
                Assert.IsTrue( answer.IsOk, "a post that was made is no refusal" );
                Assert.IsNull( answer.Value, "there is no post to draw" );
            }
        }

        [TestMethod]
        public void APostReadBackIsDrawnWithItsPoster()
        {
            var rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            rockContext.Set<PersonAlias>().Add( new PersonAlias { Id = 50, Guid = TedAlias, PersonId = 5, Person = new Person { Id = 5, NickName = "Ted", LastName = "Decker" } } );
            var read = ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline>.Ok( new ChatPlatformSyncHelper.BotTimeline { Posts = new List<ChatPlatformSyncHelper.BotPost> { PersonPost( 9 ) } } );

            var answer = ChatDoorHelper.ReadBack( 9, read, rockContext );

            Assert.IsTrue( answer.IsOk );
            Assert.AreEqual( 9, ( long ) ( ( JObject ) answer.Value.Message )["id"] );
            Assert.AreEqual( "Ted Decker", answer.Value.Poster.Name );
        }

        [TestMethod]
        public void TheEmojiCatalogIsReadInThePickersOrder()
        {
            var catalog = ChatPlatformSyncHelper.ReadEmojiCatalog( JObject.Parse( "{\"emojis\":[{\"code\":\"heart\",\"emoji\":\"\\u2764\",\"image_url\":null,\"label\":\"Heart\",\"category\":\"people\",\"keywords\":[\"love\"]},{\"code\":\"rock\",\"emoji\":null,\"image_url\":\"/rock.png\",\"label\":\"Rock\",\"category\":\"custom\",\"keywords\":[]}]}" ) );

            // The picker draws them in the order the platform gives, the church's own as their image.
            Assert.IsNotNull( catalog );
            CollectionAssert.AreEqual( new[] { "heart", "rock" }, catalog.Select( emoji => ( string ) emoji["code"] ).ToArray() );
            Assert.AreEqual( "/rock.png", ( string ) catalog[1]["image_url"] );
            Assert.AreEqual( "love", ( string ) catalog[0]["keywords"][0] );
        }

        [TestMethod]
        public void AnAnswerWithoutAListIsNoCatalog()
        {
            Assert.IsNull( ChatPlatformSyncHelper.ReadEmojiCatalog( JObject.Parse( "{\"emojis\":{}}" ) ) );
            Assert.IsNull( ChatPlatformSyncHelper.ReadEmojiCatalog( JObject.Parse( "{}" ) ) );
            Assert.IsNull( ChatPlatformSyncHelper.ReadEmojiCatalog( null ) );
        }

        [TestMethod]
        public void ACatalogKeepsOnlyWholeEmoji()
        {
            var catalog = ChatPlatformSyncHelper.ReadEmojiCatalog( JObject.Parse( "{\"emojis\":[{\"code\":\"heart\"},\"heart\",null]}" ) );

            Assert.IsNotNull( catalog );
            Assert.AreEqual( 1, catalog.Count );
        }

        #endregion The platform's answers

        #region Posting later

        // Denver, which moves its clocks, and Phoenix, which never does.
        private static readonly TimeZoneInfo Denver = TimeZoneInfo.FindSystemTimeZoneById( "Mountain Standard Time" );

        private static readonly TimeZoneInfo Phoenix = TimeZoneInfo.FindSystemTimeZoneById( "US Mountain Standard Time" );

        [TestMethod]
        public void APickedTimeIsTheChurchsOwnTurnedIntoUtcOnce()
        {
            Assert.AreEqual( new DateTimeOffset( 2026, 12, 16, 16, 0, 0, TimeSpan.Zero ), ChatDoorHelper.ChurchTimeToUtc( "2026-12-16T09:00", Denver ).Value );
            Assert.AreEqual( new DateTimeOffset( 2027, 7, 1, 15, 0, 0, TimeSpan.Zero ), ChatDoorHelper.ChurchTimeToUtc( "2027-07-01T09:00", Denver ).Value, "the summer's offset is the day's own, not today's" );
            Assert.AreEqual( new DateTimeOffset( 2027, 7, 1, 16, 0, 0, TimeSpan.Zero ), ChatDoorHelper.ChurchTimeToUtc( "2027-07-01T09:00", Phoenix ).Value );
        }

        [TestMethod]
        public void ATimeTheClocksSkipIsRefusedInWords()
        {
            var answer = ChatDoorHelper.ChurchTimeToUtc( "2027-03-14T02:30", Denver );

            Assert.IsFalse( answer.IsOk );
            Assert.AreEqual( "The clocks go forward on March 14, so there is no 2:30 AM that day. Pick another time.", answer.Refusal );
            Assert.IsTrue( ChatDoorHelper.ChurchTimeToUtc( "2027-03-14T02:30", Phoenix ).IsOk, "a church whose clocks never move has that time" );
        }

        [TestMethod]
        public void ATimeTheClocksPassTwiceIsTheFirst()
        {
            // 1:30 AM on November 7 comes first at six hours behind, then again at seven.
            Assert.AreEqual( new DateTimeOffset( 2027, 11, 7, 7, 30, 0, TimeSpan.Zero ), ChatDoorHelper.ChurchTimeToUtc( "2027-11-07T01:30", Denver ).Value );
        }

        [TestMethod]
        public void SomethingThatIsNoTimeIsRefused()
        {
            // With an offset or a Z a time would be another zone's, and never the church's as picked.
            foreach ( var sent in new[] { null, "", "2026-12-16", "2026-12-16T09:00Z", "2026-12-16T09:00-05:00", "12/16/2026 9:00 AM", "2026-02-30T09:00" } )
            {
                var answer = ChatDoorHelper.ChurchTimeToUtc( sent, Denver );

                Assert.IsFalse( answer.IsOk, sent );
                Assert.AreEqual( "Pick a date and a time.", answer.Refusal, sent );
            }
        }

        [TestMethod]
        public void AQueuedPostsTimeIsReadInTheChurchsZone()
        {
            Assert.AreEqual( "2026-12-16T09:00", ChatDoorHelper.ToChurchTime( new DateTimeOffset( 2026, 12, 16, 16, 0, 0, TimeSpan.Zero ), Denver ) );
            Assert.AreEqual( "2027-07-01T09:00", ChatDoorHelper.ToChurchTime( new DateTimeOffset( 2027, 7, 1, 15, 0, 0, TimeSpan.Zero ), Denver ) );
        }

        [TestMethod]
        public void TheZoneIsNamedAsThePickerSaysIt()
        {
            Assert.AreEqual( "Arizona time, the organization's time zone", ChatDoorHelper.ChurchZoneNote( "(UTC-07:00) Arizona" ) );
            Assert.AreEqual( "Eastern Time (US & Canada), the organization's time zone", ChatDoorHelper.ChurchZoneNote( "(UTC-05:00) Eastern Time (US & Canada)" ) );
        }

        [TestMethod]
        public void TheQueueIsReadWithItsRoomItsTimeAndItsReason()
        {
            var page = ChatPlatformSyncHelper.PlatformClient.ReadBotTimeline( JObject.Parse( "{\"posts\":[],\"next_cursor\":null,\"workflows\":[],\"coming_up\":["
                + "{\"id\":\"" + FirstQueued + "\",\"revision\":1,\"channel\":null,\"body\":\"Leaders\",\"pieces\":null,\"send_at\":\"2026-12-15T16:00:00+00:00\",\"scheduled_by_alias\":\"" + TedAlias + "\",\"not_posted_reason\":\"cannot_post\"},"
                + "{\"id\":\"" + SecondQueued + "\",\"revision\":4,\"channel\":{\"channel_id\":\"44444444-4444-4444-8444-444444444444\",\"name\":\"General\"},\"body\":\"hi\",\"pieces\":[{\"t\":\"text\"}],\"send_at\":\"2026-12-16T16:00:00+00:00\",\"scheduled_by_alias\":\"" + AlishaAlias + "\",\"not_posted_reason\":null},"
                + "{\"id\":\"" + FirstQueued + "\",\"revision\":1},"
                + "{\"id\":\"" + FirstQueued + "\",\"send_at\":\"2026-12-16T16:00:00+00:00\"},"
                + "{\"id\":9,\"revision\":1,\"send_at\":\"2026-12-16T16:00:00+00:00\"}]}" ) );

            // Its order is the platform's: what did not post first, then by time. A row with no time,
            // no revision or no id of its own is no row.
            CollectionAssert.AreEqual( new[] { FirstQueued, SecondQueued }, page.ComingUp.Select( row => row.Id ).ToList() );
            CollectionAssert.AreEqual( new[] { 1, 4 }, page.ComingUp.Select( row => row.Revision ).ToList() );
            Assert.IsNull( page.ComingUp[0].Channel, "a room its scheduler can no longer read is not named" );
            Assert.AreEqual( "cannot_post", page.ComingUp[0].NotPostedReason );
            Assert.AreEqual( TedAlias, page.ComingUp[0].ScheduledByAlias );
            Assert.AreEqual( "General", ( string ) page.ComingUp[1].Channel["name"] );
            Assert.AreEqual( new DateTimeOffset( 2026, 12, 16, 16, 0, 0, TimeSpan.Zero ), page.ComingUp[1].SendAt );
            Assert.IsNull( page.ComingUp[1].NotPostedReason );

            // An older page carries none, which is not an empty queue.
            Assert.IsNull( ChatPlatformSyncHelper.PlatformClient.ReadBotTimeline( JObject.Parse( "{\"posts\":[],\"coming_up\":null}" ) ).ComingUp );
        }

        [TestMethod]
        public void APosterSeesTheWholeQueueAndWhoScheduledEachPost()
        {
            var rows = QueueOf( ChatDoorHelper.RightsFrom( true, true, false, ChatMintGate.Ok ), TedAlias );

            CollectionAssert.AreEqual( new[] { FirstQueued, SecondQueued }, rows.Select( row => row.Id ).ToList() );
            Assert.AreEqual( "Ted Decker", rows[0].ScheduledBy );
            Assert.AreEqual( FirstQueued, rows[0].Id );
            Assert.AreEqual( 3, rows[0].Revision );
            Assert.AreEqual( "Alisha Marble", rows[1].ScheduledBy );
            Assert.AreEqual( new DateTimeOffset( 2026, 12, 16, 16, 0, 0, TimeSpan.Zero ).ToUnixTimeMilliseconds(), rows[1].SendAtUtcMs );
            Assert.AreEqual( "2026-12-16T09:00", rows[1].At, "the church's time, not the server's or the browser's" );
            Assert.IsTrue( rows[1].CanEdit );
        }

        [TestMethod]
        public void AViewersAnswerCarriesOnlyTheRowsTheyScheduledAndNoEdit()
        {
            // May view and never Post, and a Post holder chat's own gates refuse, alike.
            foreach ( var rights in new[] { ChatDoorHelper.RightsFrom( true, false, true, ChatMintGate.Ok ), ChatDoorHelper.RightsFrom( true, true, false, ChatMintGate.Banned ) } )
            {
                var rows = QueueOf( rights, TedAlias );

                CollectionAssert.AreEqual( new[] { FirstQueued }, rows.Select( row => row.Id ).ToList(), "nothing of anyone else's" );
                Assert.IsFalse( rows[0].CanEdit );
                Assert.AreEqual( 0, QueueOf( rights, CindyAlias ).Count, "someone who scheduled nothing" );
                Assert.AreEqual( 0, QueueOf( rights ).Count, "someone with no alias" );
            }
        }

        [TestMethod]
        public void ARowScheduledUnderAMergedAliasIsStillTheirOwn()
        {
            var row = QueuedRow( FirstQueued, TedOldAlias, null );

            Assert.AreEqual( 1, ChatDoorHelper.ComingUpRows( ChatDoorHelper.RightsFrom( true, false, false, ChatMintGate.Ok ), new[] { row }, new[] { TedAlias, TedOldAlias }, new Dictionary<Guid, string>(), Denver ).Count );
        }

        [TestMethod]
        public void ARowInARoomTheReaderCannotReadOffersNoEdit()
        {
            // Nobody can post where they cannot read, so saving it could only be refused.
            var row = QueuedRow( FirstQueued, TedAlias, "cannot_post" );
            row.Channel = null;

            var bag = ChatDoorHelper.ComingUpRows( ChatDoorHelper.RightsFrom( true, true, false, ChatMintGate.Ok ), new[] { row }, new Guid[0], new Dictionary<Guid, string>(), Denver ).Single();

            Assert.IsNull( bag.Channel );
            Assert.IsFalse( bag.CanEdit );
            Assert.AreEqual( "cannot_post", bag.NotPostedReason );
            Assert.AreEqual( "Someone no longer in Rock", bag.ScheduledBy );
        }

        [TestMethod]
        public void ARefusedSchedulesOwnHintIsShown()
        {
            // The platform's sentence says which limit was met; the page's own would say only that it failed.
            Assert.AreEqual( "50 messages are already waiting. Cancel one, or wait until one is sent.", ChatDoorHelper.ScheduleRefusalSentence( "rpc.bad_request", "50 messages are already waiting. Cancel one, or wait until one is sent." ) );
            Assert.AreEqual( "Already posted or canceled.", ChatDoorHelper.ScheduleRefusalSentence( "rpc.message_not_found", "Already posted or canceled." ) );
            Assert.AreEqual( "This message was changed since you opened it.", ChatDoorHelper.ScheduleRefusalSentence( "rpc.message_changed", "This message was changed since you opened it." ) );
            Assert.AreEqual( "That could not be done as asked.", ChatDoorHelper.ScheduleRefusalSentence( "rpc.bad_request", null ) );

            // Every other code's sentence from the platform is written for someone posting as themselves.
            Assert.AreEqual( "You can't post in that channel.", ChatDoorHelper.ScheduleRefusalSentence( "authz.not_member", "You're not in this conversation." ) );
            Assert.AreEqual( "Chat is back at noon.", ChatDoorHelper.ScheduleRefusalSentence( "rpc.read_only", "Chat is back at noon." ) );
        }

        [TestMethod]
        public void OnlyAPostChangedSinceItWasSeenIsAnsweredAsChanged()
        {
            var changed = ChatDoorHelper.ToScheduleAnswer( ChatPlatformSyncHelper.BotCall<Guid>.Refused( "rpc.message_changed", "This message was changed since you opened it." ), "changed" );

            Assert.IsFalse( changed.IsOk );
            Assert.IsTrue( changed.IsChanged );
            Assert.AreEqual( "This message was changed since you opened it.", changed.Refusal );
            Assert.IsTrue( BotAnswer<string>.From( changed ).IsChanged, "carried over with the refusal" );

            foreach ( var code in new[] { "rpc.bad_request", "rpc.message_not_found", "rpc.read_only", "authz.not_member" } )
            {
                Assert.IsFalse( ChatDoorHelper.ToScheduleAnswer( ChatPlatformSyncHelper.BotCall<Guid>.Refused( code, "Why." ), "changed" ).IsChanged, code );
            }

            Assert.IsFalse( ChatDoorHelper.ToScheduleAnswer( ChatPlatformSyncHelper.BotCall<Guid>.Lost( "timed out" ), "changed" ).IsChanged );
        }

        [TestMethod]
        public void AScheduleWhoseAnswerWasLostSaysSoAndIsNeverCalledARefusal()
        {
            var answer = ChatDoorHelper.ToScheduleAnswer( ChatPlatformSyncHelper.BotCall<Guid>.Lost( "the chat platform could not be reached: timed out" ), "scheduled" );

            Assert.IsFalse( answer.IsOk );
            Assert.IsTrue( answer.IsUnsure );
            Assert.AreEqual( "We could not tell whether it was scheduled. Look under Coming up before trying again.", answer.Refusal );
            Assert.AreEqual( "We could not tell whether it was canceled. Look under Coming up before trying again.", ChatDoorHelper.ToScheduleAnswer( ChatPlatformSyncHelper.BotCall<Guid>.Lost( "timed out" ), "canceled" ).Refusal );

            // Nothing was asked of the platform this time, which says nothing of an earlier try: the page asks again under the same id.
            var unreached = ChatDoorHelper.ToScheduleAnswer( ChatPlatformSyncHelper.BotCall<Guid>.Failed( "this organization could not sign in to the chat platform" ), "scheduled" );
            Assert.IsFalse( unreached.IsUnsure );
            Assert.AreEqual( ChatDoorHelper.BotUnreachableMessage, unreached.Refusal );

            Assert.AreEqual( FirstQueued, ChatDoorHelper.ToScheduleAnswer( ChatPlatformSyncHelper.BotCall<Guid>.Ok( FirstQueued ), "scheduled" ).Value );
        }

        [TestMethod]
        public void AScheduleThatNamesNoIdIsRefusedBeforeAnythingIsAsked()
        {
            var answer = ChatDoorHelper.ScheduleBotPost( null, null, Guid.Empty, Guid.NewGuid(), "Doors open at nine", "2026-12-16T09:00", null, null );

            Assert.IsFalse( answer.IsOk );
            Assert.IsFalse( answer.IsUnsure );
            Assert.AreEqual( "This post could not be scheduled. Reload the page and try again.", answer.Refusal );
        }

        [TestMethod]
        public void AnEditWithNoTimeKeepsItsMomentAndOneThatCannotBeReadIsRefused()
        {
            var kept = ChatDoorHelper.EditTimeToUtc( null, Denver );
            Assert.IsTrue( kept.IsOk );
            Assert.IsNull( kept.Value );

            Assert.AreEqual( new DateTimeOffset( 2026, 12, 16, 16, 0, 0, TimeSpan.Zero ), ChatDoorHelper.EditTimeToUtc( "2026-12-16T09:00", Denver ).Value );

            foreach ( var unreadable in new[] { string.Empty, " ", "soon" } )
            {
                var refused = ChatDoorHelper.EditTimeToUtc( unreadable, Denver );
                Assert.IsFalse( refused.IsOk, unreadable );
                Assert.AreEqual( "Pick a date and a time.", refused.Refusal );
            }
        }

        [TestMethod]
        public async Task EachCallOnTheQueueNamesTheRowAndTheRevisionAndAnEditOfTheWordsNoTime()
        {
            var handler = new AnsweringHandler( $"{{\"id\":\"{FirstQueued}\",\"revision\":1,\"pieces\":null}}" );
            var configuration = new ChatPlatformConfiguration { ProjectUrl = "https://abcdefghijklmnopqrst.supabase.co", PublishableKey = "sb_publishable_test" };
            var channel = new Guid( "44444444-4444-4444-8444-444444444444" );
            var at = new DateTimeOffset( 2026, 12, 16, 16, 0, 0, TimeSpan.Zero );

            using ( var client = new ChatPlatformSyncHelper.PlatformClient( configuration, handler ) { PlatformToken = "stub.platform.token" } )
            {
                Assert.AreEqual( FirstQueued, ( await client.ScheduleBotPostAsync( ChipAlias, FirstQueued, channel, "hi", at, TedAlias, CancellationToken.None ) ).Value );
                Assert.AreEqual( FirstQueued, ( await client.EditScheduledBotPostAsync( ChipAlias, FirstQueued, 4, "hi", null, TedAlias, CancellationToken.None ) ).Value );
                Assert.IsTrue( ( await client.EditScheduledBotPostAsync( ChipAlias, FirstQueued, 4, "hi", at, TedAlias, CancellationToken.None ) ).IsOk );
                Assert.IsTrue( ( await client.CancelScheduledBotPostAsync( ChipAlias, FirstQueued, 5, TedAlias, true, CancellationToken.None ) ).IsOk );
            }

            Assert.AreEqual( 4, handler.Bodies.Count );
            Assert.IsTrue( handler.Bodies.All( body => ( Guid ) body["p_scheduled_id"] == FirstQueued ) );
            CollectionAssert.AreEqual( new int?[] { null, 4, 4, 5 }, handler.Bodies.Select( body => ( int? ) body["p_revision"] ).ToList() );
            CollectionAssert.AreEqual( new[] { true, false, true, false }, handler.Bodies.Select( body => body.ContainsKey( "p_send_at" ) ).ToList() );
        }

        [TestMethod]
        public async Task AQueueAnswerWithoutTheRowsIdIsUnsure()
        {
            var configuration = new ChatPlatformConfiguration { ProjectUrl = "https://abcdefghijklmnopqrst.supabase.co", PublishableKey = "sb_publishable_test" };

            using ( var client = new ChatPlatformSyncHelper.PlatformClient( configuration, new AnsweringHandler( "{\"id\":12}" ) ) { PlatformToken = "stub.platform.token" } )
            {
                Assert.IsTrue( ( await client.CancelScheduledBotPostAsync( ChipAlias, FirstQueued, 5, TedAlias, true, CancellationToken.None ) ).IsLost );
            }
        }

        [TestMethod]
        public async Task ADeleteAnsweredByAnythingButThePlatformIsUnsure()
        {
            var configuration = new ChatPlatformConfiguration { ProjectUrl = "https://abcdefghijklmnopqrst.supabase.co", PublishableKey = "sb_publishable_test" };

            using ( var client = new ChatPlatformSyncHelper.PlatformClient( configuration, new AnsweringHandler( "{\"status\":\"maintenance\"}" ) ) { PlatformToken = "stub.platform.token" } )
            {
                Assert.IsTrue( ( await client.RemoveBotPostAsync( ChipAlias, 12, TedAlias, CancellationToken.None ) ).IsLost );
            }
        }

        /// <summary>
        /// Answers every call with the same body and keeps what was asked.
        /// </summary>
        private sealed class AnsweringHandler : HttpMessageHandler
        {
            private readonly string _answer;

            public AnsweringHandler( string answer )
            {
                _answer = answer;
            }

            public List<JObject> Bodies { get; } = new List<JObject>();

            protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                Bodies.Add( JObject.Parse( await request.Content.ReadAsStringAsync().ConfigureAwait( false ) ) );

                return new HttpResponseMessage( HttpStatusCode.OK ) { Content = new StringContent( _answer, Encoding.UTF8, "application/json" ) };
            }
        }

        private static List<ChatBotQueuedPostBag> QueueOf( ChatDoorHelper.BotRights rights, params Guid[] viewerAliases )
        {
            var names = new Dictionary<Guid, string> { [TedAlias] = "Ted Decker", [AlishaAlias] = "Alisha Marble" };

            return ChatDoorHelper.ComingUpRows( rights, new[] { QueuedRow( FirstQueued, TedAlias, "late" ), QueuedRow( SecondQueued, AlishaAlias, null ) }, viewerAliases, names, Denver );
        }

        private static ChatPlatformSyncHelper.BotQueuedPost QueuedRow( Guid id, Guid scheduledBy, string reason )
        {
            return new ChatPlatformSyncHelper.BotQueuedPost
            {
                Id = id,
                Revision = 3,
                Channel = new JObject { ["name"] = "General" },
                Body = "hi",
                SendAt = new DateTimeOffset( 2026, 12, 16, 16, 0, 0, TimeSpan.Zero ),
                ScheduledByAlias = scheduledBy,
                NotPostedReason = reason
            };
        }

        #endregion Posting later

        #region Support

        private static string RepositoryRoot()
        {
            var directory = new System.IO.DirectoryInfo( AppDomain.CurrentDomain.BaseDirectory );
            while ( directory != null && !System.IO.Directory.Exists( System.IO.Path.Combine( directory.FullName, "Rock.Blocks" ) ) )
            {
                directory = directory.Parent;
            }

            Assert.IsNotNull( directory, "the test runs outside the repository" );
            return directory.FullName;
        }

        /// <summary>
        /// A bot whose every Rock security right is granted, but for Post, Administrate and Edit where they are held back.
        /// </summary>
        private static ChatBot AuthorizedBot( bool mayPost, bool mayAdministrate = true, bool mayEdit = true )
        {
            var bot = new Moq.Mock<ChatBot> { CallBase = true };
            bot.Setup( b => b.IsAuthorized( Moq.It.IsAny<string>(), Moq.It.IsAny<Person>() ) ).Returns( true );
            bot.Setup( b => b.IsAuthorized( ChatBot.PostAction, Moq.It.IsAny<Person>() ) ).Returns( mayPost );
            bot.Setup( b => b.IsAuthorized( Rock.Security.Authorization.ADMINISTRATE, Moq.It.IsAny<Person>() ) ).Returns( mayAdministrate );
            bot.Setup( b => b.IsAuthorized( Rock.Security.Authorization.EDIT, Moq.It.IsAny<Person>() ) ).Returns( mayEdit );

            return bot.Object;
        }

        private static string CaseRow( string botPost, params Guid[] writers )
        {
            var writerList = string.Join( ",", writers.Select( w => "\"" + w + "\"" ) );

            return "{\"id\":4,\"subject_kind\":\"message\",\"message_id\":90,\"channel_id\":\"44444444-4444-4444-8444-444444444444\",\"subject_alias\":\"" + ChipAlias + "\",\"opened_at\":\"2026-12-14T09:00:00Z\",\"status\":\"open\",\"bot_post\":" + botPost + ",\"writers\":[" + writerList + "]}";
        }

        /// <summary>
        /// Each alias's person as the case page finds them: Ted's alias from before a merge finds
        /// Ted, as Rock's alias table does.
        /// </summary>
        private static (string Key, string Name) PersonOf( Guid alias )
        {
            var people = new Dictionary<Guid, (string Key, string Name)>
            {
                [TedAlias] = ("ted", "Ted Decker"),
                [TedOldAlias] = ("ted", "Ted Decker"),
                [ChipAlias] = ("chip", "Chip"),
                [CindyAlias] = ("cindy", "Cindy Decker"),
                [AlishaAlias] = ("alisha", "Alisha Marble")
            };

            return people[alias];
        }

        private static ChatBot OnBot()
        {
            return new ChatBot
            {
                Id = 1,
                PersonId = BotPersonId,
                IsActive = true,
                Person = new Person { Id = BotPersonId, LastName = "Chip", PrimaryAliasGuid = ChipAlias }
            };
        }

        private static ChatPlatformSyncHelper.BotPost PersonPost( long id )
        {
            return new ChatPlatformSyncHelper.BotPost { MessageId = id, Message = new JObject { ["id"] = id }, Channel = new JObject(), Source = "person", ActorAlias = TedAlias };
        }

        private static ChatPlatformSyncHelper.BotPost WorkflowPost( long id )
        {
            return new ChatPlatformSyncHelper.BotPost { MessageId = id, Message = new JObject { ["id"] = id }, Channel = new JObject(), Source = "workflow", WorkflowTypeId = 3 };
        }

        #endregion Support
    }
}
