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
using System.Linq;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Skills.RockChatSkill;
using Rock.Communication.Chat.Platform.Ai;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class RockChatSkill
{
    #region Constants

    /// <summary>
    /// The most conversations one answer lists.
    /// </summary>
    private const int MaxConversations = 100;

    #endregion

    #region Tool(s)

    /// <summary>
    /// Lists the conversations that hold words the person has not read.
    /// </summary>
    /// <param name="mentionsOnly">Whether to list only those where somebody mentioned the person.</param>
    /// <returns>The conversations: direct messages first, then mentions, then the rest.</returns>
    [Description( "Lists the current person's chat conversations with unread messages: direct messages first, then those that mention them, then the rest." )]
    [AgentPurpose( "Finds what the person has not read in chat. It does not mark anything as read." )]
    [AgentUsage( "Read a conversation with ListMessages, which marks the messages the person has not read." )]
    [AgentToolGuid( "cea6ad46-7c6e-4d36-a3a5-212eade0972c" )]
    public Task<AgentToolResult> ListUnreadConversations( [Description( "True to list only conversations where somebody mentioned the person." )] bool mentionsOnly = false )
    {
        return RunAsync( "listed_unread", 0, null, async reading =>
        {
            var sidebar = await reading.CallAsync( "chat_get_bootstrap", new JObject { ["p_campus_only"] = false, ["p_status"] = false } );
            var mentioned = await ReadMentionedRoomsAsync( reading, sidebar );

            var rows = Rows( sidebar["channels"] )
                .Where( r => ( string ) r["can_post_code"] != "authz.dm_blocked" )
                .Select( r => new { ChannelGuid = ReadGuid( r["channel_id"] ), IsUnread = ( bool? ) r["is_unread"] == true } )
                .Where( r => r.ChannelGuid.HasValue && ( mentioned.Contains( r.ChannelGuid.Value ) || ( r.IsUnread && !mentionsOnly ) ) )
                .Select( r => r.ChannelGuid.Value );

            // The sort is a stable one, so within each kind the person's own sidebar order holds.
            var conversations = reading.Filter.FilterConversations( rows )
                .OrderBy( c => c.Kind != ChatAiConversation.ChannelKind ? 0 : mentioned.Contains( c.ChannelGuid ) ? 1 : 2 )
                .Select( c =>
                {
                    var result = ChatConversationResult.From( c );
                    result.MentionsYou = mentioned.Contains( c.ChannelGuid );
                    return result;
                } )
                .ToList();

            return ListOf( conversations, null, "Only the first " + MaxConversations + " are listed. Ask for mentions only to see fewer." );
        } );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// The rooms where an unread message mentions the person, out of the mentions the AI may be told
    /// of. A mention by somebody who is withheld would otherwise tell that they wrote.
    /// </summary>
    private static async Task<HashSet<Guid>> ReadMentionedRoomsAsync( ChatReading reading, JObject sidebar )
    {
        var unread = new HashSet<long>( Rows( sidebar["me"]?["unread_mentions"] ).Select( m => ( long? ) m["message_id"] ?? 0 ) );
        if ( unread.Count == 0 )
        {
            return new HashSet<Guid>();
        }

        var answer = await reading.CallAsync( "chat_list_mentions", new JObject { ["p_limit"] = MaxConversations } );
        var messages = reading.Filter.FilterMessages( Rows( answer["mentions"] ).Select( FoundIn ) );

        return new HashSet<Guid>( messages.Where( m => unread.Contains( m.MessageId ) ).Select( m => m.Conversation.ChannelGuid ) );
    }

    /// <summary>
    /// The answer of a tool that lists conversations. One too long says so.
    /// </summary>
    private AgentToolResult ListOf( List<ChatConversationResult> conversations, List<ChatPersonResult> people, string tooMany )
    {
        var result = Success( new ChatConversationListResult
        {
            Conversations = conversations.Take( MaxConversations ).ToList(),
            People = people,
            Notice = ChatAiFilter.WithheldNotice
        } );

        return conversations.Count > MaxConversations ? result.WithInstructions( tooMany ) : result;
    }

    private static IEnumerable<JObject> Rows( JToken list )
    {
        return ( list as JArray )?.OfType<JObject>() ?? Enumerable.Empty<JObject>();
    }

    private static Guid? ReadGuid( JToken token )
    {
        return token?.Type == JTokenType.String ? ( ( string ) token ).AsGuidOrNull() : null;
    }

    /// <summary>
    /// A message out of a list of more than one room, which names the room of each.
    /// </summary>
    private static ChatAiFoundMessage FoundIn( JObject row )
    {
        return new ChatAiFoundMessage { ChannelGuid = ReadGuid( row["channel_id"] ) ?? Guid.Empty, Message = row["message"] as JObject };
    }

    #endregion
}
