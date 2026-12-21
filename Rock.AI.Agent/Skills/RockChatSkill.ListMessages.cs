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
using System.Globalization;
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
    #region Tool(s)

    /// <summary>
    /// Reads one page of a conversation, or of one thread in it.
    /// </summary>
    /// <param name="conversationIdKey">The conversation.</param>
    /// <param name="threadMessageId">The first message of the thread to read, or null for the conversation itself.</param>
    /// <param name="since">The earliest time to read, or null.</param>
    /// <param name="cursor">Where the page before ended, or null for the newest messages.</param>
    /// <param name="limit">How many messages, or null for the usual number.</param>
    /// <returns>The messages, oldest first within the page.</returns>
    [Description( "Reads the messages of one of the current person's chat conversations, or of a thread in it. The first page is the newest; nextCursor reads older ones." )]
    [AgentPurpose( "Reads a chat conversation without marking anything as read." )]
    [AgentToolPrerequisite( "Call ListUnreadConversations or SearchConversations to determine the conversationIdKey." )]
    [AgentUsage( "Within a page the oldest message is first. Read on with nextCursor while the oldest message is still unread, to see everything the person missed." )]
    [AgentToolGuid( "4c1a008c-db94-496b-a761-0d97ec9c5213" )]
    public Task<AgentToolResult> ListMessages(
        [Description( "The IdKey of the conversation." )] string conversationIdKey,
        [Description( "The messageId a thread starts with, to read its replies." )] long? threadMessageId = null,
        [Description( "Only messages sent at or after this time." )] DateTime? since = null,
        [Description( "The nextCursor of the page before, with the same other arguments." )] string cursor = null,
        [Description( "How many messages, 1 to 50. The default is 20." )] int? limit = null )
    {
        return RunAsync( "read_messages", BoundLimit( limit ), conversationIdKey, async reading =>
        {
            var size = ReadLimit( limit );
            var arguments = string.Join( "|", conversationIdKey, threadMessageId, WriteTime( since ) );
            var start = OpenCursor( nameof( ListMessages ), arguments, cursor );
            var conversation = reading.RequireConversation();

            if ( threadMessageId.HasValue && start == null )
            {
                await RequireThreadInRoomAsync( reading, threadMessageId.Value );
            }

            long? firstUnread = null;

            var page = await FillPageAsync( reading, size, start, async position =>
            {
                var paging = new JObject { ["p_before_id"] = position?["before"], ["p_limit"] = ReadSize };
                paging[threadMessageId.HasValue ? "p_root_id" : "p_channel_id"] = threadMessageId.HasValue ? threadMessageId.Value : reading.ChannelGuid.ToString();

                var answer = await reading.CallAsync( threadMessageId.HasValue ? "chat_get_thread_history" : "chat_get_history", paging, ConversationNotFound );
                firstUnread = threadMessageId.HasValue ? ( long? ) answer["read_cursor"] + 1 : ( long? ) answer["first_unread_id"];

                var rows = Rows( answer["messages"] ).OrderByDescending( m => ( long ) m["id"] ).ToList();
                var hasMore = ( bool? ) answer["has_more"] == true && rows.Count > 0;
                var next = hasMore ? Before( rows.Last() ) : null;

                // A thread's first message is the oldest of it.
                if ( threadMessageId.HasValue && !hasMore && answer["root"] is JObject root )
                {
                    rows.Add( root );
                }

                var wanted = rows.Where( m => !since.HasValue || ReadTime( m["created_at"] ) >= ToChurchTime( since.Value ) ).ToList();

                return new ChatRead
                {
                    Found = wanted.Select( m => new ChatAiFoundMessage { ChannelGuid = reading.ChannelGuid.Value, Message = m } ).ToList(),
                    Next = wanted.Count == rows.Count ? next : null,
                    PositionAfter = found => Before( found.Message )
                };
            } );

            var messages = page.Messages.Select( m =>
            {
                var result = ChatMessageResult.From( m, false );
                result.IsUnread = !m.IsOwn && firstUnread.HasValue && m.MessageId >= firstUnread.Value;
                return result;
            } ).Reverse().ToList();

            reading.GivenCount = messages.Count;

            return Success( new ChatMessageListResult
            {
                Conversation = ChatConversationResult.From( conversation ),
                Messages = messages,
                NextCursor = SealCursor( nameof( ListMessages ), arguments, page.Next ),
                Notice = ChatAiFilter.WithheldNotice
            } );
        } );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Makes sure a thread is in the room the call names. The platform reads a thread by its first
    /// message alone and does not say where it is, so without this a private conversation could be
    /// read under the name of another room.
    /// </summary>
    private static async Task RequireThreadInRoomAsync( ChatReading reading, long threadMessageId )
    {
        if ( threadMessageId < 1 || threadMessageId == long.MaxValue )
        {
            throw new ChatRefusal( ThreadNotFound );
        }

        var paging = new JObject { ["p_channel_id"] = reading.ChannelGuid.ToString(), ["p_before_id"] = threadMessageId + 1, ["p_limit"] = 1 };
        var answer = await reading.CallAsync( "chat_get_history", paging, ConversationNotFound );

        if ( !Rows( answer["messages"] ).Any( m => ( long? ) m["id"] == threadMessageId ) )
        {
            throw new ChatRefusal( ThreadNotFound );
        }
    }

    private static JObject Before( JObject message )
    {
        return new JObject { ["before"] = message["id"] };
    }

    private static DateTimeOffset ReadTime( JToken token )
    {
        return DateTimeOffset.TryParse( ( string ) token, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time ) ? time : DateTimeOffset.MinValue;
    }

    /// <summary>
    /// A time the AI gave. One that names no time zone is in the church's.
    /// </summary>
    private static DateTimeOffset ToChurchTime( DateTime time )
    {
        return time.Kind == DateTimeKind.Unspecified ? time.ToRockDateTimeOffset() : new DateTimeOffset( time );
    }

    private static string WriteTime( DateTime? time )
    {
        return time.HasValue ? ToChurchTime( time.Value ).ToUniversalTime().ToString( "o", CultureInfo.InvariantCulture ) : null;
    }

    #endregion
}
