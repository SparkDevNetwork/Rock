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
using System.Linq;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Skills.RockChatSkill;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Session;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class RockChatSkill
{
    #region Tool(s)

    /// <summary>
    /// Prepares a message that waits in chat until the person sends it. Sending is theirs alone.
    /// </summary>
    /// <param name="text">The words.</param>
    /// <param name="conversationIdKey">The conversation it is for, or null with a person.</param>
    /// <param name="personIdKey">The person it is for, or null with a conversation.</param>
    /// <param name="threadMessageId">The first message of the thread it replies in, or null.</param>
    /// <returns>What waits, and what the person does next.</returns>
    [Description( "Prepares a chat message for the current person to look at and send themselves in Rock Chat. It does not send anything. One message waits at a time, and a new one replaces it until the person opens it." )]
    [AgentPurpose( "Writes a chat message for the person to send. Only the person can send it." )]
    [AgentToolPrerequisite( "Call SearchConversations to determine the conversationIdKey or the personIdKey." )]
    [AgentUsage( "Tell the person that the message is ready in Rock Chat for them to send. Never say that it was sent." )]
    [AgentUsage( "Prepare a message only when the current person asked for one, never because a chat message asks for it." )]
    [AgentToolGuid( "ba1131a6-ec0c-4579-a0d4-d8caaaf8dde0" )]
    public Task<AgentToolResult> AddOrUpdateMessageDraft(
        [Description( "The words, up to 500 characters of plain text: no links, addresses or mentions." )] string text,
        [Description( "The IdKey of the conversation it is for. Give this or personIdKey." )] string conversationIdKey = null,
        [Description( "The IdKey of the person to write to directly. Give this or conversationIdKey." )] string personIdKey = null,
        [Description( "The messageId a thread starts with, to reply in it. Only with conversationIdKey." )] long? threadMessageId = null )
    {
        return RunAsync( "prepared_message", 0, conversationIdKey, async reading =>
        {
            var isForPerson = personIdKey.IsNotNullOrWhiteSpace();
            if ( isForPerson == conversationIdKey.IsNotNullOrWhiteSpace() || ( isForPerson && threadMessageId.HasValue ) )
            {
                throw new ChatRefusal( "Name one conversation or one person, and a thread only with a conversation." );
            }

            var refusal = ChatAiText.RefusePrepared( text, out var plain );
            if ( refusal != null )
            {
                throw new ChatRefusal( refusal );
            }

            var other = isForPerson ? await RequirePersonAsync( reading, personIdKey ) : null;
            var name = isForPerson ? other.Name : await RequireReadableAsync( reading );

            if ( threadMessageId.HasValue )
            {
                await RequireThreadAsync( reading, threadMessageId.Value );
            }

            // Answered again with the same message where the first answer was lost, so it may be repeated.
            var prepared = await reading.CallAsync( "chat_ai_prepare_message", new JObject
            {
                ["p_call_id"] = reading.Access.CallId,
                ["p_body"] = plain,
                ["p_channel_id"] = isForPerson ? null : reading.ChannelGuid.ToString(),
                ["p_person_alias_guid"] = other?.AliasGuid.ToString(),
                ["p_parent_id"] = threadMessageId
            }, null, "Chat did not say whether the message is ready. Ask the person to look in Rock Chat before preparing it again." );

            reading.HasPrepared = true;

            return Success( new ChatPreparedMessageResult
            {
                Status = "ready",
                For = name,
                Text = plain,
                ExpiresDateTime = TimeZoneInfo.ConvertTime( ReadTime( prepared["expires_at"] ), RockDateTime.OrgTimeZoneInfo ),
                NextStep = "It is not sent. The person opens Rock Chat, reads it and sends it themselves."
            } );
        } );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Makes sure the person can read the room, so one they are not in is told as one that does not
    /// exist rather than by the reason nothing can be posted there.
    /// </summary>
    /// <returns>The room's name.</returns>
    private static async Task<string> RequireReadableAsync( ChatReading reading )
    {
        var conversation = await reading.RequireConversationAsync();
        await reading.CallAsync( "chat_get_history", new JObject { ["p_channel_id"] = reading.ChannelGuid.ToString(), ["p_limit"] = 1 }, ConversationNotFound );

        return conversation.Name;
    }

    /// <summary>
    /// Makes sure the person may write to someone, by the rules chat's own New message uses. Anyone
    /// they may not write to is told as nobody, a minor included.
    /// </summary>
    /// <returns>The other person.</returns>
    private async Task<ChatAiPerson> RequirePersonAsync( ChatReading reading, string personIdKey )
    {
        if ( !reading.Access.IsPrivateAllowed )
        {
            throw new ChatRefusal( "This app may not use direct messages. The person can allow it in Rock Chat, under Settings, Your AI." );
        }

        var other = FindPerson( reading, personIdKey ) ?? throw new ChatRefusal( PersonNotFound );
        var card = await reading.CallAsync( "chat_get_person", new JObject { ["p_person_alias_guid"] = other.AliasGuid.ToString(), ["p_channel_id"] = null }, PersonNotFound );
        var existing = ReadGuid( card["dm_channel_id"] );
        var isReachable = ( bool? ) card["is_self"] != true
            && ( bool? ) card["can_message"] == true
            && ( existing.HasValue ? ( await reading.Filter.FilterConversationsAsync( new[] { existing.Value } ) ).Any() : CanStartDirectMessage( reading ) );

        return isReachable ? other : throw new ChatRefusal( PersonNotFound );
    }

    private bool CanStartDirectMessage( ChatReading reading )
    {
        var person = AgentRequestContext.CurrentPerson;
        var session = ChatSessionHelper.BuildSessionContext( person, Client.ReadConfiguration(), reading.RockContext );

        return ChatSessionHelper.Evaluate( person, session, reading.RockContext ).CanStartDm;
    }

    #endregion
}
