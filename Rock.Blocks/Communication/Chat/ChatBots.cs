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
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;
using System.Net;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Model;
using Rock.Utility.ExtensionMethods;
using Rock.ViewModels.Blocks.Communication.Chat.ChatBots;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// The Chat Bots page: the church's bots, what each posted in the channels the person can read,
    /// and, for the people allowed, posting as a bot, making and editing bots and turning one off.
    /// </summary>
    /// <remarks>
    /// Every right is asked here, per bot and per call, under Rock security and chat's own gates,
    /// whatever the page shows; the doors make the platform's calls under the church's sync
    /// credential. Opening the page never enrols anyone in chat: only a first post does.
    /// </remarks>

    [DisplayName( "Chat Bots" )]
    [Category( "Communication > Chat" )]
    [Description( "Lists the organization's chat bots, shows what each posted, and lets the people allowed post as a bot and manage bots." )]
    [IconCssClass( "ti ti-robot" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    [Rock.SystemGuid.EntityTypeGuid( "825D1694-A434-4C18-839D-41F02B7ACF11" )]
    [Rock.SystemGuid.BlockTypeGuid( "9BC2C1FC-2CF0-49F3-ADB7-348ACD528A71" )]
    public class ChatBots : RockBlockType
    {
        #region Fields

        private const string NotConfiguredMessage = "Chat is not set up for this organization, so there are no bots to show.";

        private const string SignInMessage = "Sign in to see the chat bots.";

        #endregion Fields

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            // The chat's token sheet, which the chat's own parts draw the page with.
            RequestContext.Response.AddCssLink( RequestContext.ResolveRockUrl( "~/Styles/Blocks/Communication/Chat/chat.css" ), true );

            // The library the message box is built on, asked for with the page rather than once the block that
            // names it has arrived, so the box can be typed in as early.
            RequestContext.Response.AddScript( "chat-message-box", "Obsidian.onReady( () => System.import( '@Obsidian/Libs/codemirror' ) );" );

            var box = new ChatBotsInitializationBox();
            var person = GetChatPerson();

            // The page keeps the words typed for a bot on the device only while the browser is marked
            // as this person's, and they may never have opened chat itself.
            ChatSessionHelper.SetBrowserMark( RequestContext, RequestContext.PersonSession, person?.PrimaryAliasGuid, Rock.Model.PersonSessionService.AuthCookieTimeout );

            if ( person == null )
            {
                box.ErrorMessage = SignInMessage;
                return box;
            }

            var context = SessionContext();
            if ( !context.Configuration.IsOpenToPeople )
            {
                box.ErrorMessage = NotConfiguredMessage;
                return box;
            }

            box.Bots = ChatDoorHelper.ListBots( person, context, RockContext );
            box.CanCreate = ChatDoorHelper.MayCreateBot( person );
            box.PhotoFileTypeGuid = Rock.SystemGuid.BinaryFiletype.PERSON_IMAGE.AsGuid();
            box.DefaultPosterNames = ChatDoorHelper.PosterNames( ( int? ) null, RockContext );
            box.SecurityEntityTypeIdKey = ChatDoorHelper.SecurityEntityTypeIdKeyOf( new ChatBot(), person );
            box.PersonAliasGuid = person.PrimaryAliasGuid;
            box.TenantId = context.Configuration.TenantId;
            box.PersonName = person.FullName;
            box.PersonPhotoUrl = person.PhotoUrl;
            box.WorkflowHelpUrl = ChatDoorHelper.WorkflowHelpUrlOf( person );
            box.SelectedBotIdKey = ChatDoorHelper.BotToOpen( box.Bots, PageParameter( ChatDoorHelper.BotPageParameter ) );

            return box;
        }

        /// <summary>
        /// The church's chat settings, with nothing else a session reads: the page starts none.
        /// </summary>
        private static ChatSessionContext SessionContext()
        {
            return new ChatSessionContext { Configuration = ChatPlatformConfigurationService.Read() };
        }

        /// <summary>
        /// Finds the person the page acts for as chat finds its own: nobody for an impersonation
        /// link or a token sign-in, whoever opened it is not the person, nor for a login that is
        /// locked out or not confirmed. Nobody holds no right on a bot, so nothing is posted, edited
        /// or read in the name of someone who did not sign in themselves.
        /// </summary>
        /// <returns>The person signed in, or null.</returns>
        private Person GetChatPerson()
        {
            return ChatSessionHelper.MayUseChat( RequestContext ) ? GetCurrentPerson() : null;
        }

        /// <summary>
        /// The bot a call names by its key, with its person, or null.
        /// </summary>
        private ChatBot BotOf( string botIdKey )
        {
            if ( botIdKey.IsNullOrWhiteSpace() )
            {
                return null;
            }

            return new ChatBotService( RockContext ).GetQueryableByKey( botIdKey, false ).Include( b => b.Person ).FirstOrDefault();
        }

        /// <summary>
        /// A door's answer as the block's: its value, or its sentence under the status it means.
        /// </summary>
        private BlockActionResult ToResult<T>( BotAnswer<T> answer )
        {
            if ( answer.IsOk )
            {
                return ActionOk( answer.Value );
            }

            if ( answer.IsNotFound )
            {
                return ActionNotFound( answer.Refusal );
            }

            if ( answer.IsUnsure )
            {
                // Its own status, so the page reads again what may have been done and never calls it refused.
                return new BlockActionResult( HttpStatusCode.GatewayTimeout ) { Error = answer.Refusal };
            }

            if ( answer.IsChanged )
            {
                // Its own status, so the page tells a post changed elsewhere from every other refusal.
                return new BlockActionResult( HttpStatusCode.Conflict ) { Error = answer.Refusal };
            }

            return answer.IsForbidden ? ActionForbidden( answer.Refusal ) : ActionBadRequest( answer.Refusal );
        }

        /// <summary>
        /// Runs a call on a bot the person may see, once they are known to be the person the page
        /// opened for, answering a missing key as a missing bot.
        /// </summary>
        private BlockActionResult OnBot<T>( string botIdKey, Guid? callerPersonAliasGuid, Func<ChatBot, Person, ChatSessionContext, BotAnswer<T>> call )
        {
            var person = GetChatPerson();
            var context = SessionContext();

            if ( ChatDoorHelper.IsSomeoneElse( person, callerPersonAliasGuid, RockContext ) )
            {
                return ActionForbidden( ChatDoorHelper.PersonChangedMessage );
            }

            if ( person == null || !context.Configuration.IsOpenToPeople )
            {
                return ActionForbidden( ChatDoorHelper.BotNotAllowedMessage );
            }

            var bot = BotOf( botIdKey );
            if ( bot == null )
            {
                return ActionNotFound( ChatDoorHelper.BotNotFoundMessage );
            }

            return ToResult( call( bot, person, context ) );
        }

        #endregion Methods

        #region Block Actions

        /// <summary>
        /// Opens a bot: a page of its posts in the channels the person can read, who may post as
        /// it, and, where the person may, who posted each post and the workflows posting as it.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="cursor">The cursor of the older page wanted, from the last page; null for the newest.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The bot's detail.</returns>
        [BlockAction]
        public BlockActionResult OpenBot( string botIdKey, long? cursor = null, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.OpenBot( bot, person, cursor, context, RockContext ) );
        }

        /// <summary>
        /// The channels the person could post in themselves, the only ones they may post in as the bot.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The channels.</returns>
        [BlockAction]
        public BlockActionResult GetChannels( string botIdKey, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.GetBotChannels( bot, person, context, RockContext ) );
        }

        /// <summary>
        /// The people the person may mention in a post as the bot: nobody where the room hides its
        /// members.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="channelId">The channel, which is the chat group's Guid.</param>
        /// <param name="query">What was typed after the at sign.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The people.</returns>
        [BlockAction]
        public BlockActionResult GetMentionable( string botIdKey, Guid channelId, string query, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.GetBotMentionable( bot, person, channelId, query, context, RockContext ) );
        }

        /// <summary>
        /// The church's emoji for the box's picker, the list chat gives its people.
        /// </summary>
        /// <param name="botIdKey">The bot, whose posting right the picker is under.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The emoji in the picker's order.</returns>
        [BlockAction]
        public BlockActionResult GetEmojis( string botIdKey, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.GetBotEmojis( bot, person, context, RockContext ) );
        }

        /// <summary>
        /// Posts as the bot now, in a channel the person could post in themselves.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="channelId">The channel, which is the chat group's Guid.</param>
        /// <param name="body">The message.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The post.</returns>
        [BlockAction]
        public BlockActionResult PostNow( string botIdKey, Guid channelId, string body, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.PostAsBot( bot, person, channelId, body, context, RockContext ) );
        }

        /// <summary>
        /// Edits one of the bot's posts.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="messageId">The message.</param>
        /// <param name="body">Its new words.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The post as edited.</returns>
        [BlockAction]
        public BlockActionResult EditPost( string botIdKey, long messageId, string body, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.EditBotPost( bot, person, messageId, body, context, RockContext ) );
        }

        /// <summary>
        /// Deletes one of the bot's posts.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="messageId">The message.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>Nothing.</returns>
        [BlockAction]
        public BlockActionResult RemovePost( string botIdKey, long messageId, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.RemoveBotPost( bot, person, messageId, context, RockContext ) );
        }

        /// <summary>
        /// Schedules a post as the bot, in a channel the person could post in themselves.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="scheduledId">The post's own id, made by the page once for each post meant: the same one sent again is answered as the first was, and never posts twice.</param>
        /// <param name="channelId">The channel, which is the chat group's Guid.</param>
        /// <param name="body">The message.</param>
        /// <param name="at">When it posts, on the church's wall clock, as "2026-12-16T09:00".</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The scheduled post's id.</returns>
        [BlockAction]
        public BlockActionResult SchedulePost( string botIdKey, Guid scheduledId, Guid channelId, string body, string at, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.ScheduleBotPost( bot, person, scheduledId, channelId, body, at, context, RockContext ) );
        }

        /// <summary>
        /// Changes a scheduled post's words and time.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="scheduledId">The scheduled post.</param>
        /// <param name="revision">The revision of it the person saw; one changed since is refused.</param>
        /// <param name="body">Its new words.</param>
        /// <param name="at">When it posts, on the church's wall clock, as "2026-12-16T09:00"; null to keep the time it has.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The scheduled post's id.</returns>
        [BlockAction]
        public BlockActionResult EditScheduledPost( string botIdKey, Guid scheduledId, int revision, string body, string at = null, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.EditScheduledBotPost( bot, person, scheduledId, revision, body, at, context, RockContext ) );
        }

        /// <summary>
        /// Cancels a scheduled post.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="scheduledId">The scheduled post.</param>
        /// <param name="revision">The revision of it the person saw; one changed since is refused.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The scheduled post's id.</returns>
        [BlockAction]
        public BlockActionResult CancelScheduledPost( string botIdKey, Guid scheduledId, int revision, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.CancelScheduledBotPost( bot, person, scheduledId, revision, context, RockContext ) );
        }

        /// <summary>
        /// Makes a bot when no key is given, otherwise saves what changed of the bot's name, description and photo.
        /// </summary>
        /// <param name="botIdKey">The bot, or null to make one.</param>
        /// <param name="name">The name; null keeps the one an existing bot has.</param>
        /// <param name="description">The description; null keeps the one an existing bot has.</param>
        /// <param name="isPhotoChanged">Whether the photo changed.</param>
        /// <param name="photoFileGuid">The new photo's binary file, or null for none.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The bot as listed.</returns>
        [BlockAction]
        public BlockActionResult SaveBot( string botIdKey, string name, string description, bool isPhotoChanged, Guid? photoFileGuid, Guid? callerPersonAliasGuid = null )
        {
            if ( botIdKey.IsNotNullOrWhiteSpace() )
            {
                return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.SaveBot( bot, person, name, description, isPhotoChanged, photoFileGuid, context, RockContext ) );
            }

            var me = GetChatPerson();
            var settings = SessionContext();

            if ( ChatDoorHelper.IsSomeoneElse( me, callerPersonAliasGuid, RockContext ) )
            {
                return ActionForbidden( ChatDoorHelper.PersonChangedMessage );
            }

            if ( me == null || !settings.Configuration.IsOpenToPeople )
            {
                return ActionForbidden( ChatDoorHelper.BotNotAllowedMessage );
            }

            return ToResult( ChatDoorHelper.SaveBot( null, me, name, description, isPhotoChanged, photoFileGuid, settings, RockContext ) );
        }

        /// <summary>
        /// Turns the bot on or off.
        /// </summary>
        /// <param name="botIdKey">The bot.</param>
        /// <param name="isActive">Whether it is on.</param>
        /// <param name="callerPersonAliasGuid">The person this page opened for.</param>
        /// <returns>The bot as listed.</returns>
        [BlockAction]
        public BlockActionResult SetActive( string botIdKey, bool isActive, Guid? callerPersonAliasGuid = null )
        {
            return OnBot( botIdKey, callerPersonAliasGuid, ( bot, person, context ) => ChatDoorHelper.SetBotActive( bot, person, isActive, context, RockContext ) );
        }

        #endregion Block Actions
    }
}
