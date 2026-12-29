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

using Newtonsoft.Json.Linq;

using Rock.Blocks;
using Rock.Blocks.Communication.Chat;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatBots;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Workflow.Action.Communications;

using HttpStatusCode = System.Net.HttpStatusCode;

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
        public void ABotAWorkflowStopsIsNotAnsweredAsSaved()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Greeter", enrolled: true );
                scene.Doors.Fixture.StopSaves<ChatBot>( "Id", bot.Id );

                var saved = scene.AsPerson( scene.RockAdministratorId, bot, ( b, viewer, context, rockContext ) =>
                    ChatDoorHelper.SaveBot( b, viewer, "Greeter", "New words", false, null, context, rockContext ) );
                Assert.AreEqual( "The bot could not be saved.", saved.Refusal );

                var turnedOff = scene.AsPerson( scene.RockAdministratorId, bot, ( b, viewer, context, rockContext ) =>
                    ChatDoorHelper.SetBotActive( b, viewer, false, context, rockContext ) );
                Assert.AreEqual( "The bot could not be saved.", turnedOff.Refusal );
                Assert.IsTrue( scene.Load( bot.Id ).IsActive );
            }
        }

        /// <summary>
        /// A bot's face is a photo uploaded for it. Any other file Rock holds is refused and left
        /// as it was, since saving would keep it for good and show it to everyone in chat.
        /// </summary>
        [TestMethod]
        [DataRow( Rock.SystemGuid.BinaryFiletype.PERSON_IMAGE, "image/png", true, true, DisplayName = "an uploaded photo" )]
        [DataRow( Rock.SystemGuid.BinaryFiletype.PERSON_IMAGE, "text/plain", true, false, DisplayName = "an upload that is no image" )]
        [DataRow( Rock.SystemGuid.BinaryFiletype.DEFAULT, "image/png", true, false, DisplayName = "an image of another file type" )]
        [DataRow( Rock.SystemGuid.BinaryFiletype.COMMUNICATION_ATTACHMENT, "application/pdf", true, false, DisplayName = "a document" )]
        [DataRow( Rock.SystemGuid.BinaryFiletype.PERSON_IMAGE, "image/png", false, false, DisplayName = "a photo something else already keeps" )]
        public void ABotsFaceIsOnlyAPhotoUploadedForIt( string fileTypeGuid, string mimeType, bool isTemporary, bool isTaken )
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Greeter", enrolled: true );
                var fileGuid = Guid.NewGuid();
                using ( var rockContext = new RockContext() )
                {
                    new BinaryFileService( rockContext ).Add( new BinaryFile
                    {
                        Guid = fileGuid,
                        ForeignKey = scene.Doors.Fixture.ForeignKey,
                        IsTemporary = isTemporary,
                        BinaryFileTypeId = new BinaryFileTypeService( rockContext ).Get( fileTypeGuid.AsGuid() ).Id,
                        FileName = "face.bin",
                        MimeType = mimeType,
                        DatabaseData = new BinaryFileData { Content = new byte[] { 1, 2, 3 } }
                    } );
                    rockContext.SaveChanges();
                }

                Func<string, BotAnswer<ChatBotBag>> save = description => scene.AsPerson( scene.RockAdministratorId, bot, ( b, viewer, context, rockContext ) =>
                    ChatDoorHelper.SaveBot( b, viewer, "Greeter", description, true, fileGuid, context, rockContext ) );

                try
                {
                    var saved = save( "First words" );
                    using ( var rockContext = new RockContext() )
                    {
                        var file = new BinaryFileService( rockContext ).Get( fileGuid );
                        var photoId = new PersonService( rockContext ).Get( bot.PersonId ).PhotoId;

                        Assert.AreEqual( isTaken ? null : "The bot could not be saved.", saved.Refusal );
                        Assert.AreEqual( isTaken ? file.Id : ( int? ) null, photoId );
                        Assert.AreEqual( isTemporary && !isTaken, file.IsTemporary, "a refused file is left as it was" );
                    }

                    if ( isTaken )
                    {
                        Assert.IsTrue( save( "Second words" ).IsOk, "the face it already has may be saved again" );
                    }
                }
                finally
                {
                    using ( var rockContext = new RockContext() )
                    {
                        rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [PhotoId] = NULL WHERE [Id] = @p0", bot.PersonId );
                    }
                }
            }
        }

        /// <summary>
        /// A post keeps the name of whoever made it when a colleague edits it.
        /// </summary>
        [TestMethod]
        public void APostAColleagueEditsStillNamesWhoMadeIt()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip", enrolled: true );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );
                var ann = scene.Doors.AddChatPerson( "Ann" );
                var ben = scene.Doors.AddChatPerson( "Ben" );
                scene.AllowPost( bot, ann );
                scene.AllowPost( bot, ben );

                var made = scene.AsPerson( ann, bot, ( b, person, context, rockContext ) => ChatDoorHelper.PostAsBot( b, person, channel, "hello", context, rockContext ) );
                Assert.IsTrue( made.IsOk, made.Refusal );
                var edited = scene.AsPerson( ben, bot, ( b, person, context, rockContext ) => ChatDoorHelper.EditBotPost( b, person, 1, "hello all", context, rockContext ) );

                Assert.IsTrue( edited.IsOk, edited.Refusal );
                Assert.AreEqual( made.Value.Poster.Name, edited.Value.Poster.Name );
                StringAssert.Contains( edited.Value.Poster.Name, "Ann" );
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

        /// <summary>
        /// The page keeps the words typed for a bot only in a browser marked as the person's, under
        /// the organization's id in chat, and they may open it before they ever open chat.
        /// </summary>
        [TestMethod]
        [DataRow( "signed in", true )]
        [DataRow( "nobody", false )]
        [DataRow( "impersonation", false )]
        public void OpeningThePageInAFreshBrowserMarksItForTheOneSignedInAlone( string who, bool isMarked )
        {
            using ( var scene = new BotScene() )
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var person = new PersonService( rockContext ).Get( scene.Doors.Fixture.AddPerson( "Typist" ) );
                var response = new TrackingResponseContext();
                var request = who == "nobody" ? new RockRequestContext( response ) : ChatSyncProjectionFixture.RequestFor( person, response );
                if ( who == "impersonation" )
                {
                    request.PersonSession.CreationSource = Rock.Enums.Security.PersonSessionCreationSource.Impersonation;
                }

                var box = ( ChatBotsInitializationBox ) new ChatBots { RockContext = rockContext, RequestContext = request }.GetObsidianBlockInitialization();

                var marks = response.AddedCookies.Where( c => c.Name == ChatSessionHelper.SignedInCookieName ).Select( c => c.Value.Split( '.' )[0] ).ToArray();
                CollectionAssert.AreEqual( isMarked ? new[] { person.PrimaryAliasGuid.Value.ToString( "D" ) } : new string[0], marks );
                Assert.AreEqual( isMarked ? scene.Doors.Configuration.TenantId : null, box.TenantId );
                Assert.AreEqual( isMarked, box.ErrorMessage == null, box.ErrorMessage );
            }
        }

        [TestMethod]
        public void OpeningABotEnrolsNobodyAndTheFirstPostDoes()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );

                // The group enrolment writes to, which the test database lacks.
                scene.Doors.Fixture.EnsureChatPeopleGroup();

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

        #region Posting later

        private static readonly Guid ScheduledId = new Guid( "c0000001-0000-4000-8000-000000000001" );

        private static readonly Guid OtherScheduledId = new Guid( "c0000002-0000-4000-8000-000000000002" );

        [TestMethod]
        public void SchedulingAsksInUtcAsTheSignedInPersonAndEnrolsThemAtTheirFirst()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );
                scene.Doors.Fixture.EnsureChatPeopleGroup();
                var poster = scene.Doors.Fixture.AddPerson( "Poster" );
                scene.AllowPost( bot, poster );
                var nineOnTheChurchsClock = DateTime.SpecifyKind( new DateTime( 2027, 1, 13, 9, 0, 0 ), DateTimeKind.Unspecified );

                var scheduled = scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.ScheduleBotPost( loaded, person, ScheduledId, channel, "hello", "2027-01-13T09:00", context, rockContext ) );

                Assert.IsTrue( scheduled.IsOk, scheduled.Refusal );
                Assert.AreEqual( ScheduledId, scheduled.Value );
                Assert.IsTrue( scene.IsEnrolled( poster ), "the first schedule enrols the person, as a first post does" );

                var call = scene.Doors.Platform.BotCalls.Single( c => c.Name == "chat_bot_schedule" ).Body;
                Assert.AreEqual( ScheduledId, ( Guid ) call["p_scheduled_id"], "the page's own id, so a second press is told from a second post" );
                Assert.AreEqual( scene.Doors.Alias( bot.PersonId ), ( Guid ) call["p_bot_alias"] );
                Assert.AreEqual( scene.Doors.Alias( poster ), ( Guid ) call["p_actor_alias"], "the poster is the signed-in person" );
                Assert.AreEqual( channel, ( Guid ) call["p_channel"] );
                Assert.AreEqual( "hello", ( string ) call["p_body"] );
                Assert.AreEqual( TimeZoneInfo.ConvertTimeToUtc( nineOnTheChurchsClock, RockDateTime.OrgTimeZoneInfo ), ( ( DateTimeOffset ) call["p_send_at"] ).UtcDateTime );
            }
        }

        [TestMethod]
        public void EditingAsksForTheRowAsTheOneEditing()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var poster = scene.Doors.AddChatPerson( "Poster" );
                scene.AllowPost( bot, poster );

                var edited = scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.EditScheduledBotPost( loaded, person, ScheduledId, 4, "new words", "2027-01-13T09:00", context, rockContext ) );

                Assert.IsTrue( edited.IsOk, edited.Refusal );
                var call = scene.Doors.Platform.BotCalls.Single( c => c.Name == "chat_bot_schedule_edit" ).Body;
                Assert.AreEqual( ScheduledId, ( Guid ) call["p_scheduled_id"] );
                Assert.AreEqual( 4, ( int ) call["p_revision"], "the revision the person saw" );
                Assert.AreEqual( "2027-01-13T09:00", ChatDoorHelper.ToChurchTime( ( DateTimeOffset ) call["p_send_at"], RockDateTime.OrgTimeZoneInfo ) );
                Assert.AreEqual( "new words", ( string ) call["p_body"] );
                Assert.AreEqual( scene.Doors.Alias( poster ), ( Guid ) call["p_actor_alias"] );
                Assert.AreEqual( scene.Doors.Alias( bot.PersonId ), ( Guid ) call["p_bot_alias"] );
            }
        }

        /// <summary>
        /// A change of the words alone names no time, so the platform keeps the exact moment, the
        /// second time round of an hour the clocks repeat among them; a time that cannot be read
        /// is never taken for none.
        /// </summary>
        [TestMethod]
        public void EditingTheWordsAloneAsksForNoTime()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var poster = scene.Doors.AddChatPerson( "Poster" );
                scene.AllowPost( bot, poster );

                Assert.IsFalse( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.EditScheduledBotPost( loaded, person, ScheduledId, 4, "new words", "soon", context, rockContext ) ).IsOk );
                Assert.IsTrue( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.EditScheduledBotPost( loaded, person, ScheduledId, 4, "new words", null, context, rockContext ) ).IsOk );

                var call = scene.Doors.Platform.BotCalls.Single( c => c.Name == "chat_bot_schedule_edit" ).Body;
                Assert.IsFalse( call.ContainsKey( "p_send_at" ) );
                Assert.AreEqual( "new words", ( string ) call["p_body"] );
            }
        }

        [TestMethod]
        public void SomeoneWhoMayOnlyViewNeitherSchedulesNorEdits()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );
                var viewer = scene.Doors.AddChatPerson( "Viewer" );

                Assert.IsTrue( scene.AsPerson( viewer, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.ScheduleBotPost( loaded, person, ScheduledId, channel, "hello", "2027-01-13T09:00", context, rockContext ) ).IsForbidden );
                Assert.IsTrue( scene.AsPerson( viewer, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.EditScheduledBotPost( loaded, person, ScheduledId, 4, "hello", "2027-01-13T09:00", context, rockContext ) ).IsForbidden );
                Assert.AreEqual( 0, scene.Doors.Platform.BotCalls.Count, "nothing was asked of the platform" );
            }
        }

        /// <summary>
        /// Rock says who may post as the bot and the platform, with the row locked, whose it is: a
        /// cancel by anyone else is asked as one of their own alone, so a row a poster took over in
        /// between is refused there.
        /// </summary>
        [TestMethod]
        public void OnlyAPostersCancelReachesBeyondTheirOwn()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var viewer = scene.Doors.AddChatPerson( "Viewer" );
                var poster = scene.Doors.AddChatPerson( "Poster" );
                scene.AllowPost( bot, poster );

                Assert.IsTrue( scene.AsPerson( viewer, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.CancelScheduledBotPost( loaded, person, ScheduledId, 4, context, rockContext ) ).IsOk );
                Assert.IsTrue( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.CancelScheduledBotPost( loaded, person, OtherScheduledId, 2, context, rockContext ) ).IsOk );

                var calls = scene.Doors.Platform.BotCalls;
                CollectionAssert.AreEqual( new[] { "chat_bot_schedule_cancel", "chat_bot_schedule_cancel" }, calls.Select( c => c.Name ).ToList(), "nothing is read beforehand" );
                Assert.AreEqual( scene.Doors.Alias( viewer ), ( Guid ) calls[0].Body["p_actor_alias"] );
                Assert.AreEqual( ScheduledId, ( Guid ) calls[0].Body["p_scheduled_id"] );
                Assert.AreEqual( 4, ( int ) calls[0].Body["p_revision"] );
                Assert.AreEqual( OtherScheduledId, ( Guid ) calls[1].Body["p_scheduled_id"] );
                Assert.AreEqual( 2, ( int ) calls[1].Body["p_revision"] );
                Assert.IsTrue( ( bool ) calls[0].Body["p_own_only"], "the viewer's own alone" );
                Assert.IsFalse( ( bool ) calls[1].Body["p_own_only"], "a poster's, any they can read" );
            }
        }

        [TestMethod]
        public void AnOffBotsQueueIsStillCanceledButTakesNoMore()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );
                var poster = scene.Doors.AddChatPerson( "Poster" );
                scene.AllowPost( bot, poster );

                using ( var rockContext = new RockContext() )
                {
                    new ChatBotService( rockContext ).Get( bot.Id ).IsActive = false;
                    rockContext.SaveChanges();
                }

                Assert.IsTrue( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.CancelScheduledBotPost( loaded, person, ScheduledId, 4, context, rockContext ) ).IsOk );
                Assert.IsFalse( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.ScheduleBotPost( loaded, person, ScheduledId, channel, "hello", "2027-01-13T09:00", context, rockContext ) ).IsOk );
                Assert.IsFalse( scene.Doors.Platform.BotCalls.Any( c => c.Name == "chat_bot_schedule" ) );
            }
        }

        /// <summary>
        /// Someone who may only view is sent their own rows alone, one left under an alias a merge
        /// gave them among them, while a poster is sent the queue with who scheduled each.
        /// </summary>
        [TestMethod]
        public void AViewerIsSentOnlyWhatTheyScheduled()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var viewer = scene.Doors.AddChatPerson( "Viewer" );
                var poster = scene.Doors.AddChatPerson( "Poster" );
                scene.AllowPost( bot, poster );
                var merged = scene.Doors.Fixture.AddExtraAlias( viewer );

                var posters = Guid.NewGuid();
                var viewers = Guid.NewGuid();
                var mergedOnes = Guid.NewGuid();
                scene.Doors.Platform.ComingUp = new JArray( QueuedRow( posters, scene.Doors.Alias( poster ) ), QueuedRow( viewers, scene.Doors.Alias( viewer ) ), QueuedRow( mergedOnes, merged ) );

                var seen = scene.AsPerson( viewer, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.OpenBot( loaded, person, null, context, rockContext ) );
                CollectionAssert.AreEqual( new[] { viewers, mergedOnes }, seen.Value.ComingUp.Select( row => row.Id ).ToList() );
                Assert.IsTrue( seen.Value.ComingUp.All( row => !row.CanEdit ) );

                var queue = scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.OpenBot( loaded, person, null, context, rockContext ) );
                CollectionAssert.AreEqual( new[] { posters, viewers, mergedOnes }, queue.Value.ComingUp.Select( row => row.Id ).ToList() );
                Assert.IsTrue( queue.Value.ComingUp.All( row => row.CanEdit ) );
                Assert.IsTrue( queue.Value.ComingUp.All( row => row.Revision == 3 ), "a change or a cancel names the revision the person was sent" );
                StringAssert.EndsWith( queue.Value.ChurchZoneNote, ", the organization's time zone" );
            }
        }

        /// <summary>
        /// A post made twice goes out twice, so a write whose answer was lost is asked once, and
        /// said as unsure rather than refused, for a post made now and an edit as for one scheduled.
        /// </summary>
        [TestMethod]
        public void AWriteWhoseAnswerWasLostIsAskedOnceAndSaidAsUnsure()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );
                var poster = scene.Doors.AddChatPerson( "Poster" );
                scene.AllowPost( bot, poster );
                scene.Doors.Platform.IsBotAnswerLost = true;

                Assert.IsTrue( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.ScheduleBotPost( loaded, person, ScheduledId, channel, "hello", "2027-01-13T09:00", context, rockContext ) ).IsUnsure );
                Assert.IsTrue( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.EditScheduledBotPost( loaded, person, ScheduledId, 4, "hello", "2027-01-13T09:00", context, rockContext ) ).IsUnsure );
                Assert.IsTrue( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.CancelScheduledBotPost( loaded, person, ScheduledId, 4, context, rockContext ) ).IsUnsure );

                var posted = scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.PostAsBot( loaded, person, channel, "hello", context, rockContext ) );
                Assert.IsTrue( posted.IsUnsure );
                Assert.AreEqual( ChatDoorHelper.BotPostLostMessage, posted.Refusal );
                Assert.IsTrue( scene.AsPerson( poster, bot, ( loaded, person, context, rockContext ) => ChatDoorHelper.EditBotPost( loaded, person, 5, "hello", context, rockContext ) ).IsUnsure );

                CollectionAssert.AreEqual(
                    new[] { "chat_bot_schedule", "chat_bot_schedule_edit", "chat_bot_schedule_cancel", "chat_bot_post", "chat_bot_post_edit" },
                    scene.Doors.Platform.BotCalls.Select( c => c.Name ).ToList() );
            }
        }

        /// <summary>
        /// The page offers to save over a post changed elsewhere, so it is told of that by a status
        /// of its own; the platform's other refusals, and a time Rock itself refuses, keep theirs.
        /// </summary>
        [TestMethod]
        public void APostChangedSinceItWasSeenIsAConflictAndEveryOtherRefusalIsNot()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var poster = scene.Doors.AddChatPerson( "Poster" );
                scene.AllowPost( bot, poster );

                const string changed = "This message was changed since you opened it.";
                scene.Doors.Platform.BotRefusal = ("rpc.message_changed", changed);

                AssertRefused( HttpStatusCode.Conflict, changed, scene.OnPage( poster, page => page.EditScheduledPost( bot.IdKey, ScheduledId, 4, "new words", callerPersonAliasGuid: scene.Doors.Alias( poster ) ) ) );
                AssertRefused( HttpStatusCode.Conflict, changed, scene.OnPage( poster, page => page.CancelScheduledPost( bot.IdKey, ScheduledId, 4, scene.Doors.Alias( poster ) ) ) );

                const string tooSoon = "Pick a time at least two minutes from now.";
                scene.Doors.Platform.BotRefusal = ("rpc.bad_request", tooSoon);

                AssertRefused( HttpStatusCode.BadRequest, tooSoon, scene.OnPage( poster, page => page.EditScheduledPost( bot.IdKey, ScheduledId, 4, "new words", "2027-01-13T09:00", scene.Doors.Alias( poster ) ) ) );

                var asked = scene.Doors.Platform.BotCalls.Count;
                AssertRefused( HttpStatusCode.BadRequest, "Pick a date and a time.", scene.OnPage( poster, page => page.EditScheduledPost( bot.IdKey, ScheduledId, 4, "new words", "soon", scene.Doors.Alias( poster ) ) ) );
                Assert.AreEqual( asked, scene.Doors.Platform.BotCalls.Count, "a time that cannot be read asks nothing of the platform" );
            }
        }

        /// <summary>
        /// A page left open while somebody else signed in acts for nobody. One whose sign-in only
        /// ran out is refused as it always was.
        /// </summary>
        [TestMethod]
        public void AStaleBotsPageDoesNothingAsTheNewPerson()
        {
            using ( var scene = new BotScene() )
            {
                var bot = scene.AddBot( "Chip" );
                var channel = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "General" );
                var ann = scene.Doors.Alias( scene.Doors.AddChatPerson( "Ann" ) );
                var administrator = scene.RockAdministratorId;

                Func<ChatBots, BlockActionResult>[] Actions( Guid? owner ) => new Func<ChatBots, BlockActionResult>[]
                {
                    page => page.OpenBot( bot.IdKey, callerPersonAliasGuid: owner ),
                    page => page.GetChannels( bot.IdKey, owner ),
                    page => page.GetMentionable( bot.IdKey, channel, "an", owner ),
                    page => page.GetEmojis( bot.IdKey, owner ),
                    page => page.PostNow( bot.IdKey, channel, "hello", owner ),
                    page => page.EditPost( bot.IdKey, 5, "hello", owner ),
                    page => page.RemovePost( bot.IdKey, 5, owner ),
                    page => page.SchedulePost( bot.IdKey, ScheduledId, channel, "hello", "2027-01-13T09:00", owner ),
                    page => page.EditScheduledPost( bot.IdKey, ScheduledId, 4, "hello", callerPersonAliasGuid: owner ),
                    page => page.CancelScheduledPost( bot.IdKey, ScheduledId, 4, owner ),
                    page => page.SaveBot( bot.IdKey, "Renamed", null, false, null, owner ),
                    page => page.SaveBot( null, null, null, false, null, owner ),
                    page => page.SetActive( bot.IdKey, false, owner )
                };

                foreach ( var owner in new Guid?[] { ann, Guid.Empty, null } )
                {
                    foreach ( var action in Actions( owner ) )
                    {
                        AssertRefused( HttpStatusCode.Forbidden, "Your chat session has ended. Refresh the page to continue.", scene.OnPage( administrator, action ) );
                    }
                }

                foreach ( var action in Actions( ann ) )
                {
                    AssertRefused( HttpStatusCode.Forbidden, ChatDoorHelper.BotNotAllowedMessage, scene.OnPage( null, action ) );
                }

                Assert.AreEqual( 0, scene.Doors.Platform.BotCalls.Count, "chat was asked nothing" );
                Assert.IsTrue( scene.Load( bot.Id ).IsActive );
                Assert.AreEqual( HttpStatusCode.OK, scene.OnPage( administrator, page => page.SetActive( bot.IdKey, false, scene.Doors.Alias( administrator ) ) ).StatusCode );
            }
        }

        private static void AssertRefused( HttpStatusCode status, string sentence, BlockActionResult result )
        {
            Assert.AreEqual( sentence, result.Error );
            Assert.AreEqual( status, result.StatusCode );
        }

        private static JObject QueuedRow( Guid id, Guid scheduledBy )
        {
            return new JObject
            {
                ["id"] = id.ToString(),
                ["revision"] = 3,
                ["channel"] = new JObject { ["channel_id"] = Guid.NewGuid().ToString(), ["name"] = "General", ["icon_url"] = null },
                ["body"] = "hello",
                ["pieces"] = null,
                ["send_at"] = "2027-01-13T16:00:00+00:00",
                ["scheduled_by_alias"] = scheduledBy.ToString(),
                ["not_posted_reason"] = null
            };
        }

        #endregion Posting later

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

            /// <summary>
            /// A door's call on a bot as the block makes it for the signed-in person, in a request
            /// and a context of its own.
            /// </summary>
            public T AsPerson<T>( int personId, ChatBot bot, Func<ChatBot, Person, ChatSessionContext, RockContext, T> call )
            {
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( personId );
                    return call( Load( bot.Id, rockContext ), person, Context( person, rockContext ), rockContext );
                }
            }

            /// <summary>
            /// An action of the Chat Bots page's own block for the signed-in person, or for nobody,
            /// as its request makes it.
            /// </summary>
            public BlockActionResult OnPage( int? personId, Func<ChatBots, BlockActionResult> action )
            {
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var person = personId.HasValue ? new PersonService( rockContext ).Get( personId.Value ) : null;

                    return action( new ChatBots
                    {
                        RockContext = rockContext,
                        RequestContext = person == null ? new RockRequestContext() : ChatSyncProjectionFixture.RequestFor( person )
                    } );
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

            /// <summary>
            /// Lets one person post as the bot, taken away again when disposed.
            /// </summary>
            public void AllowPost( ChatBot bot, int personId )
            {
                Allow( Load( bot.Id ), ChatBot.PostAction, personId );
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

                    var workflowType = new WorkflowType { Name = name, WorkTerm = "Post", IsActive = true, ForeignKey = Doors.Fixture.ForeignKey };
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
