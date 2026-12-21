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
using System.Data.Entity.Infrastructure;
using System.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Enums.Communication.Chat;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Answers the chat block about the person's own AI: their switches and connected apps, what
    /// the AI did, and the message it prepared. Every answer is about the person signed in, and
    /// nothing here is reachable by an AI, so an AI can never allow itself more or send.
    /// </summary>
    internal static class ChatAiDoorHelper
    {
        #region Constants

        private const string OkCode = "ok";

        /// <summary>
        /// The last part of the address an outside app connects to, which is the agent's slug.
        /// </summary>
        internal const string AgentSlug = "rock-chat";

        /// <summary>
        /// Ties the encrypted words to this use, so no other encrypted value in Rock can be put in
        /// their place.
        /// </summary>
        private const string EncryptionPurpose = "ChatAiWaitingMessage";

        private const int ActivityPageSize = 50;

        private const int ActivityDays = 90;

        #endregion Constants

        #region The request

        /// <summary>
        /// Whether a request to change something came from Rock's own page. The sign-in cookie can
        /// travel with a request another site makes, and turning AI on is worth forging.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns><c>false</c> where the browser says another site made it.</returns>
        internal static bool IsFromOwnPage( RockRequestContext request )
        {
            // The browser's own word, which no page can set and no proxy in front of Rock alters.
            var site = request.GetHeader( "Sec-Fetch-Site" ).FirstOrDefault();
            if ( site.IsNotNullOrWhiteSpace() )
            {
                return site == "same-origin";
            }

            var origin = request.GetHeader( "Origin" ).FirstOrDefault();
            if ( origin == null )
            {
                return true;
            }

            return Uri.TryCreate( origin, UriKind.Absolute, out var address )
                && string.Equals( address.Host, request.RequestUri?.Host, StringComparison.OrdinalIgnoreCase );
        }

        #endregion The request

        #region Settings

        /// <summary>
        /// Reads the person's switches and connected apps.
        /// </summary>
        /// <param name="caller">The person signed in, or null.</param>
        /// <param name="shownPersonAliasGuid">The person the page is showing, who must be the caller.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="publicApplicationRoot">Rock's public address, or null.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The settings, or why they are not the person's to see.</returns>
        internal static ChatAiSettingsResultBag GetSettings( Person caller, Guid shownPersonAliasGuid, ChatPlatformConfiguration configuration, string publicApplicationRoot, RockContext rockContext )
        {
            var refusal = RefuseCaller( caller, shownPersonAliasGuid, configuration, rockContext );

            return refusal != null
                ? new ChatAiSettingsResultBag { Code = refusal.Code, Message = refusal.Message }
                : Settings( OkCode, null, caller, configuration, publicApplicationRoot, rockContext );
        }

        /// <summary>
        /// Saves one of the person's own switches.
        /// </summary>
        /// <param name="caller">The person signed in, or null.</param>
        /// <param name="shownPersonAliasGuid">The person the page is showing, who must be the caller.</param>
        /// <param name="setting">"enabled" or "private_conversations".</param>
        /// <param name="value">On or off.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="publicApplicationRoot">Rock's public address, or null.</param>
        /// <param name="rockContext">The context saved in.</param>
        /// <returns>The settings as they now stand, and why a change was refused.</returns>
        internal static ChatAiSettingsResultBag SaveSetting( Person caller, Guid shownPersonAliasGuid, string setting, bool value, ChatPlatformConfiguration configuration, string publicApplicationRoot, RockContext rockContext )
        {
            var refusal = RefuseCaller( caller, shownPersonAliasGuid, configuration, rockContext );
            if ( refusal != null )
            {
                return new ChatAiSettingsResultBag { Code = refusal.Code, Message = refusal.Message };
            }

            var isEnabling = setting == "enabled";
            if ( ( !isEnabling && setting != "private_conversations" ) || !caller.PrimaryAliasId.HasValue )
            {
                return Settings( "door.bad_request", "That setting can't be changed here.", caller, configuration, publicApplicationRoot, rockContext );
            }

            // Turning something off is never refused; only what lets an AI do more asks who the
            // person is and what the church allows.
            var access = ChatAiAccess.RefusePerson( caller, configuration, rockContext );
            var isAllowed = access == null || ( isEnabling && access.Code == "ai.person_off" );
            if ( value && !isAllowed )
            {
                return Settings( access.Code, access.Message, caller, configuration, publicApplicationRoot, rockContext );
            }

            var row = ChatAiAccess.ReadPersonRow( caller, rockContext );
            if ( row == null )
            {
                row = new ChatAiPermission { PersonAliasId = caller.PrimaryAliasId.Value };
                new ChatAiPermissionService( rockContext ).Add( row );
            }

            if ( isEnabling )
            {
                row.IsEnabled = value;
            }
            else
            {
                row.IsPrivateAllowed = value;
            }

            // Nothing an AI prepared outlives the person turning it off.
            if ( isEnabling && !value )
            {
                RemoveMessages( ReadMessages( caller, rockContext ), ChatAiActivityOutcome.Discarded, rockContext );
            }

            if ( !TrySave( rockContext ) )
            {
                return new ChatAiSettingsResultBag { Code = "ai.try_again", Message = "That wasn't saved. Try again." };
            }

            return Settings( OkCode, null, caller, configuration, publicApplicationRoot, rockContext );
        }

        /// <summary>
        /// Disconnects one of the person's outside apps. Its sign-in may still be renewed, but
        /// every call under a consent given before now is refused.
        /// </summary>
        /// <param name="caller">The person signed in, or null.</param>
        /// <param name="shownPersonAliasGuid">The person the page is showing, who must be the caller.</param>
        /// <param name="appIdKey">The app, as the settings named it.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="publicApplicationRoot">Rock's public address, or null.</param>
        /// <param name="rockContext">The context saved in.</param>
        /// <returns>The settings as they now stand.</returns>
        internal static ChatAiSettingsResultBag DisconnectApp( Person caller, Guid shownPersonAliasGuid, string appIdKey, ChatPlatformConfiguration configuration, string publicApplicationRoot, RockContext rockContext )
        {
            var refusal = RefuseCaller( caller, shownPersonAliasGuid, configuration, rockContext );
            if ( refusal != null )
            {
                return new ChatAiSettingsResultBag { Code = refusal.Code, Message = refusal.Message };
            }

            var appId = IdHasher.Instance.GetId( appIdKey ?? string.Empty );
            var aliasIds = ReadAliasIds( caller, rockContext );
            var app = appId.HasValue
                ? new ChatAiPermissionService( rockContext ).Queryable()
                    .FirstOrDefault( p => p.Id == appId.Value && p.ClientId != null && aliasIds.Contains( p.PersonAliasId ) )
                : null;

            // One already gone, disconnected in another window, is what the person asked for.
            if ( app != null && !app.DisconnectedDateTime.HasValue )
            {
                app.DisconnectedDateTime = RockDateTime.Now;
                if ( !TrySave( rockContext ) )
                {
                    return new ChatAiSettingsResultBag { Code = "ai.try_again", Message = "That wasn't saved. Try again." };
                }
            }

            return Settings( OkCode, null, caller, configuration, publicApplicationRoot, rockContext );
        }

        private static ChatAiSettingsResultBag Settings( string code, string message, Person caller, ChatPlatformConfiguration configuration, string publicApplicationRoot, RockContext rockContext )
        {
            var state = ChatAiAccess.ReadPersonState( caller, configuration, rockContext );
            if ( state == ChatAiAccess.HiddenState )
            {
                return new ChatAiSettingsResultBag { Code = code, Message = message, Settings = new ChatAiSettingsBag { State = state, Apps = new List<ChatAiAppBag>() } };
            }

            var aliasIds = ReadAliasIds( caller, rockContext );
            var today = RockDateTime.Today;
            var apps = new ChatAiPermissionService( rockContext ).Queryable().AsNoTracking()
                .Where( p => aliasIds.Contains( p.PersonAliasId ) && p.ClientId != null && p.DisconnectedDateTime == null )
                .OrderByDescending( p => p.ConsentDateTime )
                .ToList();

            return new ChatAiSettingsResultBag
            {
                Code = code,
                Message = message,
                Settings = new ChatAiSettingsBag
                {
                    State = state,
                    IsPrivateAllowed = ChatAiAccess.ReadPersonRow( caller, rockContext )?.IsPrivateAllowed == true,
                    Apps = apps.Select( p => new ChatAiAppBag
                    {
                        IdKey = p.IdKey,
                        Name = p.AppName,
                        AllowedDateTime = p.ConsentDateTime?.ToRockDateTimeOffset(),
                        LastUsedDateTime = p.LastUsedDateTime?.ToRockDateTimeOffset()
                    } ).ToList(),
                    ServerAddress = publicApplicationRoot.IsNotNullOrWhiteSpace()
                        ? publicApplicationRoot.Trim().TrimEnd( '/' ) + "/api/v2/mcp/" + AgentSlug
                        : null,
                    TodayActivityCount = new ChatAiActivityService( rockContext ).Queryable()
                        .Count( a => aliasIds.Contains( a.PersonAliasId ) && a.ActivityDateTime >= today )
                }
            };
        }

        #endregion Settings

        #region Activity

        /// <summary>
        /// Reads one page of what the person's AI did, the newest first.
        /// </summary>
        /// <param name="caller">The person signed in, or null.</param>
        /// <param name="shownPersonAliasGuid">The person the page is showing, who must be the caller.</param>
        /// <param name="afterIdKey">The last row of the page before, or null for the first page.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The page.</returns>
        internal static ChatAiActivityListBag ListActivity( Person caller, Guid shownPersonAliasGuid, string afterIdKey, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var refusal = RefuseCaller( caller, shownPersonAliasGuid, configuration, rockContext );
            if ( refusal != null )
            {
                return new ChatAiActivityListBag { Code = refusal.Code, Message = refusal.Message, Items = new List<ChatAiActivityBag>() };
            }

            var aliasIds = ReadAliasIds( caller, rockContext );
            var oldest = RockDateTime.Now.AddDays( -ActivityDays );
            var query = new ChatAiActivityService( rockContext ).Queryable().AsNoTracking()
                .Where( a => aliasIds.Contains( a.PersonAliasId ) && a.ActivityDateTime > oldest );

            if ( afterIdKey.IsNotNullOrWhiteSpace() )
            {
                // A key that names nothing gives an empty page, never the first one again.
                var afterId = IdHasher.Instance.GetId( afterIdKey ) ?? 0;
                query = query.Where( a => a.Id < afterId );
            }

            var rows = query.OrderByDescending( a => a.Id ).Take( ActivityPageSize + 1 ).ToList();

            return new ChatAiActivityListBag
            {
                Code = OkCode,
                HasMore = rows.Count > ActivityPageSize,
                Items = rows.Take( ActivityPageSize ).Select( a => new ChatAiActivityBag
                {
                    IdKey = a.IdKey,
                    ActivityDateTime = a.ActivityDateTime.ToRockDateTimeOffset(),
                    ActivityType = a.ActivityType,
                    Outcome = a.Outcome,
                    AppName = a.AppName,
                    ConversationName = a.ConversationName,
                    MessageCount = a.MessageCount
                } ).ToList()
            };
        }

        #endregion Activity

        #region The prepared message

        /// <summary>
        /// Reads the messages prepared for the person: the one they opened, and the one waiting.
        /// </summary>
        /// <param name="caller">The person signed in, or null.</param>
        /// <param name="shownPersonAliasGuid">The person the page is showing, who must be the caller.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The messages, either or both of which may be null.</returns>
        internal static ChatAiWaitingResultBag GetWaiting( Person caller, Guid shownPersonAliasGuid, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            return GetWaiting( caller, shownPersonAliasGuid, configuration, m => ReadAudience( m, caller, configuration, rockContext ), rockContext );
        }

        /// <inheritdoc cref="GetWaiting(Person, Guid, ChatPlatformConfiguration, RockContext)"/>
        /// <param name="readAudience">Says who can read a message once sent, or null when the person can no longer send it.</param>
        internal static ChatAiWaitingResultBag GetWaiting( Person caller, Guid shownPersonAliasGuid, ChatPlatformConfiguration configuration, Func<ChatAiWaitingMessage, ChatRoomAudience> readAudience, RockContext rockContext )
        {
            var refusal = RefuseCaller( caller, shownPersonAliasGuid, configuration, rockContext )
                ?? ChatAiAccess.RefusePerson( caller, configuration, rockContext );

            return refusal != null
                ? new ChatAiWaitingResultBag { Code = refusal.Code, Message = refusal.Message }
                : Waiting( OkCode, null, caller, readAudience, rockContext );
        }

        /// <summary>
        /// Opens a waiting message, which ends its time limit and gives its words. From here on it
        /// never changes; a newer one waits beside it.
        /// </summary>
        /// <param name="caller">The person signed in, or null.</param>
        /// <param name="shownPersonAliasGuid">The person the page is showing, who must be the caller.</param>
        /// <param name="messageGuid">The message.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context saved in.</param>
        /// <returns>The messages as they now stand, or why it was not opened.</returns>
        internal static ChatAiWaitingResultBag OpenMessage( Person caller, Guid shownPersonAliasGuid, Guid messageGuid, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            return OpenMessage( caller, shownPersonAliasGuid, messageGuid, configuration, m => ReadAudience( m, caller, configuration, rockContext ), rockContext );
        }

        /// <inheritdoc cref="OpenMessage(Person, Guid, Guid, ChatPlatformConfiguration, RockContext)"/>
        /// <param name="readAudience">Says who can read a message once sent, or null when the person can no longer send it.</param>
        internal static ChatAiWaitingResultBag OpenMessage( Person caller, Guid shownPersonAliasGuid, Guid messageGuid, ChatPlatformConfiguration configuration, Func<ChatAiWaitingMessage, ChatRoomAudience> readAudience, RockContext rockContext )
        {
            var refusal = RefuseCaller( caller, shownPersonAliasGuid, configuration, rockContext )
                ?? ChatAiAccess.RefusePerson( caller, configuration, rockContext );
            if ( refusal != null )
            {
                return new ChatAiWaitingResultBag { Code = refusal.Code, Message = refusal.Message };
            }

            var messages = ReadMessages( caller, rockContext );
            var message = messages.FirstOrDefault( m => m.Guid == messageGuid );
            var isGone = message == null || ( !message.IsOpened && message.ExpiresDateTime <= RockDateTime.Now );
            if ( isGone )
            {
                return Waiting( "ai.message_gone", "This message is no longer available.", caller, readAudience, rockContext );
            }

            if ( !message.IsOpened )
            {
                if ( messages.Any( m => m.IsOpened ) )
                {
                    return Waiting( "ai.finish_first", "Send or discard the message you have open first.", caller, readAudience, rockContext );
                }

                // The save touches only this row: one replaced or opened beside meanwhile makes it
                // fail, by the row being gone or by the one opened message a person may have.
                message.IsOpened = true;
                if ( !TrySave( rockContext ) )
                {
                    return new ChatAiWaitingResultBag { Code = "ai.try_again", Message = "That message just changed. Try again." };
                }
            }

            var answer = Waiting( OkCode, null, caller, readAudience, rockContext );
            if ( answer.Opened == null )
            {
                answer.Code = "ai.message_gone";
                answer.Message = "This message is no longer available.";
            }

            return answer;
        }

        /// <summary>
        /// Deletes a prepared message once the person has sent or discarded it, and records which.
        /// </summary>
        /// <param name="caller">The person signed in, or null.</param>
        /// <param name="shownPersonAliasGuid">The person the page is showing, who must be the caller.</param>
        /// <param name="messageGuid">The message.</param>
        /// <param name="isSent">Whether it was sent rather than discarded.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context saved in.</param>
        /// <returns>The messages left. One already gone is no refusal: another window finished it.</returns>
        internal static ChatAiWaitingResultBag FinishMessage( Person caller, Guid shownPersonAliasGuid, Guid messageGuid, bool isSent, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            return FinishMessage( caller, shownPersonAliasGuid, messageGuid, isSent, configuration, m => ReadAudience( m, caller, configuration, rockContext ), rockContext );
        }

        /// <inheritdoc cref="FinishMessage(Person, Guid, Guid, bool, ChatPlatformConfiguration, RockContext)"/>
        /// <param name="readAudience">Says who can read a message once sent, or null when the person can no longer send it.</param>
        internal static ChatAiWaitingResultBag FinishMessage( Person caller, Guid shownPersonAliasGuid, Guid messageGuid, bool isSent, ChatPlatformConfiguration configuration, Func<ChatAiWaitingMessage, ChatRoomAudience> readAudience, RockContext rockContext )
        {
            // Only the person is asked for, never the switches: words that were sent or thrown away
            // are deleted whatever was turned off since.
            var refusal = RefuseOtherPerson( caller, shownPersonAliasGuid, rockContext );
            if ( refusal != null )
            {
                return new ChatAiWaitingResultBag { Code = refusal.Code, Message = refusal.Message };
            }

            var message = ReadMessages( caller, rockContext ).Where( m => m.Guid == messageGuid ).ToList();
            RemoveMessages( message, isSent ? ChatAiActivityOutcome.Sent : ChatAiActivityOutcome.Discarded, rockContext );

            // A save that fails found the row already deleted by another window.
            if ( message.Any() && !TrySave( rockContext ) )
            {
                return new ChatAiWaitingResultBag { Code = OkCode };
            }

            return ChatAiAccess.RefusePerson( caller, configuration, rockContext ) == null
                ? Waiting( OkCode, null, caller, readAudience, rockContext )
                : new ChatAiWaitingResultBag { Code = OkCode };
        }

        /// <summary>
        /// Encrypts prepared words for keeping.
        /// </summary>
        /// <param name="text">The words.</param>
        /// <returns>The encrypted words, which only <see cref="DecryptText"/> reads.</returns>
        internal static string EncryptText( string text )
        {
            return Encryption.EncryptStringForPurpose( text, EncryptionPurpose );
        }

        private static string DecryptText( string encryptedText )
        {
            return Encryption.DecryptStringForPurpose( encryptedText, EncryptionPurpose );
        }

        /// <summary>
        /// Describes the person's messages, deleting each whose time has passed, whose words cannot
        /// be read, or that the person can no longer send where it was meant to go.
        /// </summary>
        private static ChatAiWaitingResultBag Waiting( string code, string message, Person caller, Func<ChatAiWaitingMessage, ChatRoomAudience> readAudience, RockContext rockContext )
        {
            var result = new ChatAiWaitingResultBag { Code = code, Message = message };
            var gone = new List<ChatAiWaitingMessage>();

            foreach ( var row in ReadMessages( caller, rockContext ) )
            {
                var isExpired = !row.IsOpened && row.ExpiresDateTime <= RockDateTime.Now;
                var text = row.IsOpened ? DecryptText( row.EncryptedText ) : null;
                var audience = isExpired || ( row.IsOpened && text == null ) ? null : readAudience( row );
                if ( audience == null )
                {
                    gone.Add( row );
                    continue;
                }

                var bag = new ChatAiWaitingMessageBag
                {
                    MessageGuid = row.Guid,
                    ChannelGuid = row.ChannelGuid,
                    RecipientPersonAliasGuid = row.RecipientPersonAliasGuid,
                    ThreadRootId = row.ThreadRootId,
                    ConversationName = audience.Name,
                    AudienceText = audience.Text,
                    AppName = row.AppName,
                    PreparedDateTime = row.PreparedDateTime.ToRockDateTimeOffset(),
                    ExpiresDateTime = row.IsOpened ? ( DateTimeOffset? ) null : row.ExpiresDateTime.ToRockDateTimeOffset(),
                    Text = text
                };

                if ( row.IsOpened )
                {
                    result.Opened = bag;
                }
                else
                {
                    result.Waiting = bag;
                }
            }

            if ( gone.Any() )
            {
                // A failed save means another window deleted them first, which is what was wanted.
                RemoveMessages( gone, ChatAiActivityOutcome.Expired, rockContext );
                TrySave( rockContext );
            }

            return result;
        }

        private static ChatRoomAudience ReadAudience( ChatAiWaitingMessage message, Person caller, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            return message.ChannelGuid.HasValue
                ? ChatDoorHelper.ReadAudience( caller, message.ChannelGuid.Value, configuration, rockContext )
                : ChatDoorHelper.ReadPersonAudience( message.RecipientPersonAliasGuid, rockContext );
        }

        private static List<ChatAiWaitingMessage> ReadMessages( Person caller, RockContext rockContext )
        {
            var aliasId = caller.PrimaryAliasId ?? 0;

            return new ChatAiWaitingMessageService( rockContext ).Queryable().Where( m => m.PersonAliasId == aliasId ).ToList();
        }

        /// <summary>
        /// Deletes messages and records what became of each. Unsaved.
        /// </summary>
        private static void RemoveMessages( List<ChatAiWaitingMessage> messages, ChatAiActivityOutcome outcome, RockContext rockContext )
        {
            if ( !messages.Any() )
            {
                return;
            }

            var aliasIds = messages.Select( m => m.PersonAliasId ).Distinct().ToList();
            var guids = messages.Select( m => ( Guid? ) m.Guid ).ToList();
            var activities = new ChatAiActivityService( rockContext ).Queryable()
                .Where( a => aliasIds.Contains( a.PersonAliasId ) && guids.Contains( a.WaitingMessageGuid ) )
                .ToList();

            foreach ( var activity in activities )
            {
                activity.Outcome = outcome;
            }

            new ChatAiWaitingMessageService( rockContext ).DeleteRange( messages );
        }

        #endregion The prepared message

        #region Helpers

        /// <summary>
        /// Why this caller is answered nothing at all: a gate every chat session obeys, or a page
        /// that is showing somebody else.
        /// </summary>
        private static ChatAiAccessResult RefuseCaller( Person caller, Guid shownPersonAliasGuid, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var gate = ChatSessionHelper.Evaluate( caller, new ChatSessionContext { Configuration = configuration }, rockContext );

            return gate.Success
                ? RefuseOtherPerson( caller, shownPersonAliasGuid, rockContext )
                : new ChatAiAccessResult { Code = ChatSessionHelper.ToGateCode( gate.Gate ), Message = "Chat is not available to you right now." };
        }

        /// <summary>
        /// Refuses a page that outlived its sign-in. A window left open sends its request under
        /// whoever signed in since, and would show them, or change, another person's.
        /// </summary>
        private static ChatAiAccessResult RefuseOtherPerson( Person caller, Guid shownPersonAliasGuid, RockContext rockContext )
        {
            var isCallerShown = caller != null && new PersonAliasService( rockContext ).Queryable()
                .Any( a => a.Guid == shownPersonAliasGuid && a.PersonId == caller.Id );

            return isCallerShown
                ? null
                : new ChatAiAccessResult { Code = "door.not_allowed", Message = "Your chat session has ended. Refresh the page to continue." };
        }

        /// <summary>
        /// Every alias of the person, since a merge moves the other record's rows with its alias.
        /// </summary>
        private static List<int> ReadAliasIds( Person person, RockContext rockContext )
        {
            return new PersonAliasService( rockContext ).Queryable().Where( a => a.PersonId == person.Id ).Select( a => a.Id ).ToList();
        }

        private static bool TrySave( RockContext rockContext )
        {
            try
            {
                rockContext.SaveChanges();
                return true;
            }
            catch ( DbUpdateException )
            {
                // Another window or the AI itself changed the same rows first.
                return false;
            }
        }

        #endregion Helpers
    }
}
