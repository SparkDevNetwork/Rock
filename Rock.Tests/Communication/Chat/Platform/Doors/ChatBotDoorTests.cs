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
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Communication.Chat.Platform.Session;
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
        private const int BotPersonId = 77;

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
            Assert.IsTrue( source.Contains( "ChatSessionHelper.MayUseChat( Rock.Model.UserLogin.GetCurrentUserName(), RequestContext.CurrentUser ) ? GetCurrentPerson() : null" ), "the page's person does not ask who may use chat" );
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
            var viewer = new Person { Id = 5, NickName = "Ted", LastName = "Decker", PrimaryAliasGuid = TedAlias };
            var unreached = ChatDoorHelper.ReadBack( 9, ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline>.Failed( "the chat platform could not be reached" ), viewer );
            var refused = ChatDoorHelper.ReadBack( 9, ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline>.Refused( "rpc.rate_limited", null ), viewer );
            var notInThePage = ChatDoorHelper.ReadBack( 9, ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline>.Ok( new ChatPlatformSyncHelper.BotTimeline() ), viewer );

            foreach ( var answer in new[] { unreached, refused, notInThePage } )
            {
                Assert.IsTrue( answer.IsOk, "a post that was made is no refusal" );
                Assert.IsNull( answer.Value, "there is no post to draw" );
            }
        }

        [TestMethod]
        public void APostReadBackIsDrawnWithItsPoster()
        {
            var viewer = new Person { Id = 5, NickName = "Ted", LastName = "Decker", PrimaryAliasGuid = TedAlias };
            var read = ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline>.Ok( new ChatPlatformSyncHelper.BotTimeline { Posts = new List<ChatPlatformSyncHelper.BotPost> { PersonPost( 9 ) } } );

            var answer = ChatDoorHelper.ReadBack( 9, read, viewer );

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
        /// A bot whose every Rock security right is granted, or every one but Post.
        /// </summary>
        private static ChatBot AuthorizedBot( bool mayPost )
        {
            var bot = new Moq.Mock<ChatBot> { CallBase = true };
            bot.Setup( b => b.IsAuthorized( Moq.It.IsAny<string>(), Moq.It.IsAny<Person>() ) ).Returns( true );
            bot.Setup( b => b.IsAuthorized( ChatBot.PostAction, Moq.It.IsAny<Person>() ) ).Returns( mayPost );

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
