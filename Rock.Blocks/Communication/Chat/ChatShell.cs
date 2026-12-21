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
using System.ComponentModel;
using System.Threading.Tasks;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Utility.ExtensionMethods;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Controls;
using Rock.Web.Cache;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// Chat for the person signed in: their channels, the open channel's messages, sending and
    /// receiving. The conversation itself is served by the chat platform; this block runs Rock's
    /// gates for the person, enrols them on their first open, and signs the short-lived token
    /// the browser exchanges with the platform, asking the gates again on every token.
    /// </summary>

    [DisplayName( "Chat" )]
    [Category( "Communication > Chat" )]
    [Description( "Chat for the person signed in: their channels, the open channel, sending and receiving." )]
    [IconCssClass( "ti ti-messages" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    #region Block Attributes

    [BooleanField( "Filter Shared Channels by Campus",
        Description = "Only show channels that match the individual's campus or have no campus set.",
        DefaultBooleanValue = false,
        Key = AttributeKey.FilterSharedChannelsByCampus,
        BooleanControlType = Rock.Enums.Controls.BooleanControlType.Checkbox,
        Order = 0 )]

    [LinkedPage( "Person Profile Page",
        Description = "The page a profile in chat links to with View profile, opened in a new tab, for those this page lets view it. Leave it blank to offer no link.",
        DefaultValue = Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES,
        IsRequired = false,
        Key = AttributeKey.PersonProfilePage,
        Order = 1 )]

    #endregion Block Attributes

    [Rock.SystemGuid.EntityTypeGuid( "31F2556F-3BF1-4D8A-85B5-D6B3DD3646B6" )]
    [Rock.SystemGuid.BlockTypeGuid( ChatDesktopSignInHelper.ChatBlockTypeGuid )]
    public class ChatShell : RockBlockType
    {
        #region Keys

        private static class AttributeKey
        {
            /// <summary>
            /// Whether the directory, the people search and the rooms pinned for everyone are
            /// narrowed to the person's campus. A room the person is in always shows.
            /// </summary>
            public const string FilterSharedChannelsByCampus = "FilterSharedChannelsByCampus";

            /// <summary>
            /// The page a profile's View profile opens, with the person's key as PersonId.
            /// </summary>
            public const string PersonProfilePage = "PersonProfilePage";
        }

        private static class PageParameterKey
        {
            /// <summary>
            /// The channel to open first, as a link from a notification, an email or a workflow
            /// message names it.
            /// </summary>
            public const string ChannelGuid = "ChannelGuid";

            /// <summary>
            /// The root of the thread to open over the channel, as a thread reply's push names it.
            /// </summary>
            public const string ThreadRoot = "ThreadRoot";

            /// <summary>
            /// The message to scroll to and flash, in that thread as a thread reply's push names it,
            /// or with no thread root in the channel, as a missed-message email names it.
            /// </summary>
            public const string Message = "Message";

            /// <summary>
            /// The part of Chat settings to open at, as a missed-message email's link to turn those
            /// emails off names it.
            /// </summary>
            public const string ChatSettings = "ChatSettings";

            /// <summary>
            /// The request identifier left after Rock protected the app's state.
            /// </summary>
            public const string DesktopSignIn = "DesktopSignIn";
        }

        #endregion Keys

        #region RockBlockType Implementation

        // The normal shell reconciles drafts with its signed-in owner on creation.
        // Approval has no chat session and must never construct that shell.
        public override string ObsidianFileUrl => PageParameter( PageParameterKey.DesktopSignIn ).IsNotNullOrWhiteSpace()
            ? "~/Obsidian/Blocks/Communication/Chat/desktopSignIn.obs"
            : base.ObsidianFileUrl;

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            // The chat's token sheet: every color, radius and timing its components draw with. A
            // stylesheet rather than a component, so it loads with the page and not with the script.
            RequestContext.Response.AddCssLink( RequestContext.ResolveRockUrl( "~/Styles/Blocks/Communication/Chat/chat.css" ), true );

            var desktopRequest = PageParameter( PageParameterKey.DesktopSignIn );
            if ( desktopRequest.IsNotNullOrWhiteSpace() )
            {
                return ChatDesktopSignInHelper.Approval( RequestContext, desktopRequest );
            }

            // The library the message box is built on, asked for with the page rather than once the block that
            // names it has arrived, so the box can be typed in as early.
            RequestContext.Response.AddScript( "chat-message-box", "Obsidian.onReady( () => System.import( '@Obsidian/Libs/codemirror' ) );" );

            var person = GetChatPerson();
            var session = ChatSessionHelper.OpenSession( person, RockContext );
            MarkBrowserSession( session );
            var box = ChatSessionHelper.BuildInitializationBox(
                session,
                GlobalAttributesCache.Value( Rock.SystemKey.GlobalAttributeKey.ORGANIZATION_NAME ),
                PageParameter( PageParameterKey.ChannelGuid ),
                PageParameter( PageParameterKey.ThreadRoot ),
                PageParameter( PageParameterKey.Message ),
                PageParameter( PageParameterKey.ChatSettings ) );

            box.AreSharedChannelsFilteredByCampus = GetAttributeValue( AttributeKey.FilterSharedChannelsByCampus ).AsBoolean();
            box.Campuses = ChatSessionHelper.ListActiveCampuses( CampusCache.All( RockContext ) );

            // Asked once as the page is built, so a profile shows View profile from its first draw
            // and nobody the page refuses is ever shown a link that would fail.
            box.MayViewProfile = ChatDoorHelper.MayViewProfile( GetAttributeValue( AttributeKey.PersonProfilePage ), person );

            return box;
        }

        #endregion RockBlockType Implementation

        #region Methods

        /// <summary>
        /// Finds the person chat opens for: nobody for an impersonation link, or for a login that
        /// is locked out or not confirmed, so the gates answer that the person must sign in.
        /// </summary>
        /// <returns>The person signed in, or null.</returns>
        private Rock.Model.Person GetChatPerson()
        {
            return ChatSessionHelper.MayUseChat( RequestContext ) ? GetCurrentPerson() : null;
        }

        /// <summary>
        /// Chat can open on the page or immediately after the person gives a birthdate.
        /// Both responses must identify the owner before the browser starts chat.
        /// </summary>
        private void MarkBrowserSession( ChatShellSessionBag session )
        {
            ChatSessionHelper.SetBrowserMark( RequestContext, RequestContext.PersonSession, session.PersonAliasGuid, Rock.Model.PersonSessionService.AuthCookieTimeout );
        }

        /// <summary>
        /// Answers an action that changes what the person's AI may do or has prepared, and refuses
        /// one another site made with the person's cookie.
        /// </summary>
        private BlockActionResult FromOwnPage( Func<object> answer )
        {
            return ChatAiDoorHelper.IsFromOwnPage( RequestContext )
                ? ActionOk( answer() )
                : ActionForbidden( "This can only be changed from chat." );
        }

        #endregion Methods

        #region Block Actions

        /// <summary>
        /// Ends the signed-in person's desktop logins on every device.
        /// </summary>
        /// <returns>
        /// True once they have ended, so a page answered in this action's place is never
        /// taken for that.
        /// </returns>
        [BlockAction]
        public BlockActionResult EndMyDesktopSignIns()
        {
            var person = GetChatPerson();
            if ( person == null )
            {
                return ActionForbidden( "Sign in to end your desktop sign-ins." );
            }

            ChatDesktopSignInHelper.EndSignIns( RockContext, person.Id );
            return ActionOk( true );
        }

        /// <summary>
        /// Signs a church token for the person, after running every gate again, so a person who
        /// has been banned or has become ineligible since chat opened gets no new token.
        /// </summary>
        /// <returns>The token and its expiry, or the gate that refused it.</returns>
        [BlockAction]
        public BlockActionResult MintChurchToken()
        {
            return ActionOk( ChatSessionHelper.MintToken( GetChatPerson(), RockContext ) );
        }

        /// <summary>
        /// Records the birthdate chat asked the person for, when Rock holds none, and describes
        /// the session as it now stands so the shell can carry on without reloading.
        /// </summary>
        /// <param name="birthDate">The date the person gave.</param>
        /// <returns>What happened, and the session after it.</returns>
        [BlockAction]
        public BlockActionResult SaveBirthdate( DatePartsPickerValueBag birthDate )
        {
            var date = birthDate ?? new DatePartsPickerValueBag();

            var result = ChatSessionHelper.SaveBirthdate( GetChatPerson(), date.Year, date.Month, date.Day, RockContext );
            MarkBrowserSession( result.Session );
            return ActionOk( result );
        }

        /// <summary>
        /// Starts a direct message with the people chosen, or reopens the one they already have,
        /// as the first message sent to a draft asks. Only people cross: the conversation is
        /// worked out by Rock, never named by the browser.
        /// </summary>
        /// <param name="personAliasGuids">The other people, one to eight, by any of their aliases.</param>
        /// <returns>The conversation, or why there is none.</returns>
        [BlockAction]
        public async Task<BlockActionResult> StartDirectMessage( List<Guid> personAliasGuids )
        {
            var person = GetChatPerson();
            var context = ChatSessionHelper.BuildSessionContext( person, ChatPlatformConfigurationService.Read(), RockContext );

            return ActionOk( await ChatDoorHelper.StartDirectMessageAsync( person, personAliasGuids, context, RockContext ) );
        }

        /// <summary>
        /// Saves one of the person's own chat settings, show my profile details or let anyone
        /// message me, and pushes it to chat before answering. Only the setting named is written.
        /// </summary>
        /// <param name="setting">"profile_details" or "open_dm".</param>
        /// <param name="value">On or off.</param>
        /// <param name="personAliasGuid">
        /// The person the page is showing these settings for, which must be the person signed in,
        /// since another window may have signed someone else in while this one stayed open.
        /// </param>
        /// <returns>Whether it was saved, and whether chat had taken it yet.</returns>
        [BlockAction]
        public async Task<BlockActionResult> SavePersonSetting( string setting, bool value, Guid personAliasGuid )
        {
            var person = GetChatPerson();
            var context = ChatSessionHelper.BuildSessionContext( person, ChatPlatformConfigurationService.Read(), RockContext );

            return ActionOk( await ChatDoorHelper.SavePersonSettingAsync( person, personAliasGuid, setting, value, context, RockContext ) );
        }

        /// <summary>
        /// Joins the person to a public or pinned channel, as the Join button or a first send into
        /// it asks, and waits for chat to take it.
        /// </summary>
        /// <param name="channelGuid">The channel.</param>
        /// <returns>Whether the person is in it now, or why not.</returns>
        [BlockAction]
        public async Task<BlockActionResult> JoinChannel( Guid channelGuid )
        {
            var person = GetChatPerson();
            var context = ChatSessionHelper.BuildSessionContext( person, ChatPlatformConfigurationService.Read(), RockContext );

            return ActionOk( await ChatDoorHelper.JoinChannelAsync( person, channelGuid, context, RockContext ) );
        }

        /// <summary>
        /// Takes the person out of a channel that lets them leave, or a group conversation.
        /// </summary>
        /// <param name="channelGuid">The channel.</param>
        /// <returns>Whether the person has left, or why not.</returns>
        [BlockAction]
        public async Task<BlockActionResult> LeaveChannel( Guid channelGuid )
        {
            var person = GetChatPerson();
            var context = ChatSessionHelper.BuildSessionContext( person, ChatPlatformConfigurationService.Read(), RockContext );

            return ActionOk( await ChatDoorHelper.LeaveChannelAsync( person, channelGuid, context, RockContext ) );
        }

        /// <summary>
        /// Adds people to a channel the person manages, or to a group conversation they are in.
        /// </summary>
        /// <param name="channelGuid">The channel.</param>
        /// <param name="personAliasGuids">The people, one to eight, by any of their aliases.</param>
        /// <returns>Whether they were added, or who could not be.</returns>
        [BlockAction]
        public async Task<BlockActionResult> AddMembers( Guid channelGuid, List<Guid> personAliasGuids )
        {
            var person = GetChatPerson();
            var context = ChatSessionHelper.BuildSessionContext( person, ChatPlatformConfigurationService.Read(), RockContext );

            return ActionOk( await ChatDoorHelper.AddMembersAsync( person, channelGuid, personAliasGuids, context, RockContext ) );
        }

        /// <summary>
        /// Removes a person from a channel the person manages, or from a group conversation they
        /// are in.
        /// </summary>
        /// <param name="channelGuid">The channel.</param>
        /// <param name="personAliasGuid">The person removed, by any of their aliases.</param>
        /// <param name="replacementPersonAliasGuid">Who leads next when the person removed is a channel's last leader.</param>
        /// <returns>Whether they were removed, or why not.</returns>
        [BlockAction]
        public async Task<BlockActionResult> RemoveMember( Guid channelGuid, Guid personAliasGuid, Guid? replacementPersonAliasGuid = null )
        {
            var person = GetChatPerson();
            var context = ChatSessionHelper.BuildSessionContext( person, ChatPlatformConfigurationService.Read(), RockContext );

            return ActionOk( await ChatDoorHelper.RemoveMemberAsync( person, channelGuid, personAliasGuid, replacementPersonAliasGuid, context, RockContext ) );
        }

        /// <summary>
        /// Says whether the person may add and remove people in a room, asked when its members
        /// are opened, so the screen offers only what the doors would allow.
        /// </summary>
        /// <param name="channelGuid">The channel.</param>
        /// <returns>The person's rights in the room.</returns>
        [BlockAction]
        public BlockActionResult GetMemberRights( Guid channelGuid )
        {
            var person = GetChatPerson();
            var context = ChatSessionHelper.BuildSessionContext( person, ChatPlatformConfigurationService.Read(), RockContext );

            return ActionOk( ChatDoorHelper.GetMemberRights( person, channelGuid, context, RockContext ) );
        }

        /// <summary>
        /// Reads what Rock adds to a person's profile card as it opens: their email, mobile phone
        /// and the church's template, when they show their public profile details, and the link
        /// to their page in Rock for a person the Person Profile Page lets view it.
        /// </summary>
        /// <param name="personAliasGuid">The person on the card, by any of their aliases.</param>
        /// <returns>The details, or an empty answer where chat would not show them.</returns>
        [BlockAction]
        public BlockActionResult GetProfileDetails( Guid personAliasGuid )
        {
            var person = GetChatPerson();

            // The template sees the page's own merge fields for the person looking, made only
            // when a template will run.
            return ActionOk( ChatDoorHelper.GetProfileDetails( person, personAliasGuid, ChatPlatformConfigurationService.Read(), GetAttributeValue( AttributeKey.PersonProfilePage ), () => RequestContext.GetCommonMergeFields( person ), RockContext ) );
        }

        /// <summary>
        /// Renames a group conversation the person is in, or gives it back its members' names
        /// when the name is blank.
        /// </summary>
        /// <param name="channelGuid">The conversation.</param>
        /// <param name="name">The new name, or blank for none.</param>
        /// <returns>Whether it was renamed, or why not.</returns>
        [BlockAction]
        public async Task<BlockActionResult> RenameConversation( Guid channelGuid, string name )
        {
            var person = GetChatPerson();
            var context = ChatSessionHelper.BuildSessionContext( person, ChatPlatformConfigurationService.Read(), RockContext );

            return ActionOk( await ChatDoorHelper.RenameConversationAsync( person, channelGuid, name, context, RockContext ) );
        }

        /// <summary>
        /// Reads the person's switches for AI in chat and the apps they have connected.
        /// </summary>
        /// <param name="personAliasGuid">The person the page is showing, who must be the person signed in.</param>
        /// <returns>The settings, or why they are not the person's to see.</returns>
        [BlockAction]
        public BlockActionResult GetAiSettings( Guid personAliasGuid )
        {
            return ActionOk( ChatAiDoorHelper.GetSettings( GetChatPerson(), personAliasGuid, ChatPlatformConfigurationService.Read(), GlobalAttributesCache.Value( "PublicApplicationRoot" ), RockContext ) );
        }

        /// <summary>
        /// Saves one of the person's own switches for AI in chat.
        /// </summary>
        /// <param name="setting">"enabled" or "private_conversations".</param>
        /// <param name="value">On or off.</param>
        /// <param name="personAliasGuid">The person the page is showing, who must be the person signed in.</param>
        /// <returns>The settings as they now stand, and why a change was refused.</returns>
        [BlockAction]
        public BlockActionResult SaveAiSetting( string setting, bool value, Guid personAliasGuid )
        {
            return FromOwnPage( () => ChatAiDoorHelper.SaveSetting( GetChatPerson(), personAliasGuid, setting, value, ChatPlatformConfigurationService.Read(), GlobalAttributesCache.Value( "PublicApplicationRoot" ), RockContext ) );
        }

        /// <summary>
        /// Disconnects one of the person's outside AI apps from chat.
        /// </summary>
        /// <param name="appIdKey">The app, as the settings named it.</param>
        /// <param name="personAliasGuid">The person the page is showing, who must be the person signed in.</param>
        /// <returns>The settings as they now stand.</returns>
        [BlockAction]
        public BlockActionResult DisconnectAiApp( string appIdKey, Guid personAliasGuid )
        {
            return FromOwnPage( () => ChatAiDoorHelper.DisconnectApp( GetChatPerson(), personAliasGuid, appIdKey, ChatPlatformConfigurationService.Read(), GlobalAttributesCache.Value( "PublicApplicationRoot" ), RockContext ) );
        }

        /// <summary>
        /// Lists what the person's AI did in chat, the newest first, without any message's words.
        /// </summary>
        /// <param name="personAliasGuid">The person the page is showing, who must be the person signed in.</param>
        /// <param name="afterIdKey">The last row of the page before, or null for the first page.</param>
        /// <returns>One page.</returns>
        [BlockAction]
        public BlockActionResult ListAiActivity( Guid personAliasGuid, string afterIdKey = null )
        {
            return ActionOk( ChatAiDoorHelper.ListActivity( GetChatPerson(), personAliasGuid, afterIdKey, ChatPlatformConfigurationService.Read(), RockContext ) );
        }

        /// <summary>
        /// Reads the message the person's AI prepared for them, asked when chat opens and when it
        /// comes back into view.
        /// </summary>
        /// <param name="personAliasGuid">The person the page is showing, who must be the person signed in.</param>
        /// <returns>The message opened and the message waiting, either of which may be null.</returns>
        [BlockAction]
        public BlockActionResult GetAiWaitingMessage( Guid personAliasGuid )
        {
            return ActionOk( ChatAiDoorHelper.GetWaiting( GetChatPerson(), personAliasGuid, ChatPlatformConfigurationService.Read(), RockContext ) );
        }

        /// <summary>
        /// Opens a prepared message, which gives its words and ends its time limit.
        /// </summary>
        /// <param name="messageGuid">The message.</param>
        /// <param name="personAliasGuid">The person the page is showing, who must be the person signed in.</param>
        /// <returns>The messages as they now stand, or why it was not opened.</returns>
        [BlockAction]
        public BlockActionResult OpenAiWaitingMessage( Guid messageGuid, Guid personAliasGuid )
        {
            return FromOwnPage( () => ChatAiDoorHelper.OpenMessage( GetChatPerson(), personAliasGuid, messageGuid, ChatPlatformConfigurationService.Read(), RockContext ) );
        }

        /// <summary>
        /// Deletes a prepared message after chat took it. This sends nothing: the send is chat's
        /// ordinary one, under the message's id.
        /// </summary>
        /// <param name="messageGuid">The message.</param>
        /// <param name="personAliasGuid">The person the page is showing, who must be the person signed in.</param>
        /// <returns>The messages left.</returns>
        [BlockAction]
        public BlockActionResult MarkAiWaitingMessageSent( Guid messageGuid, Guid personAliasGuid )
        {
            return FromOwnPage( () => ChatAiDoorHelper.FinishMessage( GetChatPerson(), personAliasGuid, messageGuid, true, ChatPlatformConfigurationService.Read(), RockContext ) );
        }

        /// <summary>
        /// Deletes a prepared message the person does not want.
        /// </summary>
        /// <param name="messageGuid">The message.</param>
        /// <param name="personAliasGuid">The person the page is showing, who must be the person signed in.</param>
        /// <returns>The messages left.</returns>
        [BlockAction]
        public BlockActionResult DiscardAiWaitingMessage( Guid messageGuid, Guid personAliasGuid )
        {
            return FromOwnPage( () => ChatAiDoorHelper.FinishMessage( GetChatPerson(), personAliasGuid, messageGuid, false, ChatPlatformConfigurationService.Read(), RockContext ) );
        }

        #endregion Block Actions
    }
}
