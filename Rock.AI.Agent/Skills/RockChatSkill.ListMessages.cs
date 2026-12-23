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
    #region Constants

    // The most older messages with new replies one page names.
    private const int MaxEarlierThreads = 10;

    #endregion

    #region Tool(s)

    /// <summary>
    /// Reads one page of a conversation, or of one thread in it, or what was written last anywhere.
    /// </summary>
    /// <param name="conversationIdKey">The conversation, or null for the newest messages of those the person used last.</param>
    /// <param name="threadMessageId">The first message of the thread to read, or null for the conversation itself.</param>
    /// <param name="since">The earliest time to read, or null.</param>
    /// <param name="cursor">Where the page before ended, or null for the newest messages.</param>
    /// <param name="limit">How many messages, or null for the usual number.</param>
    /// <returns>The messages, oldest first within the page.</returns>
    [Description( "Reads the messages of one of the current person's chat conversations, or of a thread in it. The first page is the newest; nextCursor reads older ones. Without a conversation it gives the newest messages of all the conversations the person used last." )]
    [AgentPurpose( "Reads a chat conversation without marking anything as read." )]
    [AgentUsage( "Leave conversationIdKey out where the person does not say what they mean: her, him, it, that, the plan, whats new, or an answer to something. The newest messages show what it is about." )]
    [AgentUsage( "SearchConversations and SearchMessages give the conversationIdKey." )]
    [AgentUsage( "A message holds its newest replies, and earlierThreads holds older messages that were replied to in the time of the page. Tell of both." )]
    [AgentUsage( "The newest word counts. A later message or reply may change a time, a number or whether something is still needed." )]
    [AgentUsage( "Within a page the oldest message is first. Read on with nextCursor while the oldest message is still unread, to see everything the person missed." )]
    [AgentToolGuid( "4c1a008c-db94-496b-a761-0d97ec9c5213" )]
    public Task<AgentToolResult> ListMessages(
        [Description( "The IdKey of the conversation, or nothing for the newest messages everywhere." )] string conversationIdKey = null,
        [Description( "The messageId a thread starts with, to read its replies." )] long? threadMessageId = null,
        [Description( "Only messages sent at or after this time." )] DateTime? since = null,
        [Description( "The nextCursor of the page before, with the same other arguments." )] string cursor = null,
        [Description( "How many messages, 1 to 50. The default is 20." )] int? limit = null )
    {
        var isOfAll = conversationIdKey.IsNullOrWhiteSpace();

        return RunAsync( "read_messages", ( isOfAll ? MaxRecentConversations * MaxRecentInConversation : BoundLimit( limit ) ) + MaxRepliesInAnswer, conversationIdKey, async reading =>
        {
            var size = ReadLimit( limit );

            if ( isOfAll )
            {
                return await ListRecentAsync( reading, threadMessageId.HasValue || cursor.IsNotNullOrWhiteSpace(), since );
            }

            var arguments = string.Join( "|", conversationIdKey, threadMessageId, WriteTime( since ) );
            var start = OpenCursor( nameof( ListMessages ), arguments, cursor );

            // One sealed before a place held its time says nowhere to look for earlier threads from.
            if ( start != null && ( start["before"]?.Type != JTokenType.Integer || start["at"]?.Type != JTokenType.String ) )
            {
                throw new ChatRefusal( CursorRefused );
            }

            var conversation = await reading.RequireConversationAsync();

            if ( threadMessageId.HasValue )
            {
                await RequireThreadAsync( reading, threadMessageId.Value );
            }

            long? firstUnread = null;

            var page = await FillPageAsync( reading, size, start, async position =>
            {
                var paging = new JObject { ["p_before_id"] = position?["before"], ["p_limit"] = ReadSize };
                paging[threadMessageId.HasValue ? "p_root_id" : "p_channel_id"] = threadMessageId.HasValue ? threadMessageId.Value : reading.ChannelGuid.ToString();

                var answer = await reading.CallAsync( threadMessageId.HasValue ? "chat_get_thread_history" : "chat_get_history", paging, ConversationNotFound );

                // A thread the person never opened has no place they read to, and all of it is unread.
                firstUnread = threadMessageId.HasValue ? ( ( long? ) answer["read_cursor"] ?? 0 ) + 1 : ( long? ) answer["first_unread_id"];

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

            page.Messages.ForEach( m => reading.MayGive( m ) );

            // The newest first, so its replies are the ones given where not all of them fit.
            var messages = page.Messages.Select( m =>
            {
                var result = threadMessageId.HasValue ? ChatMessageResult.From( m, false ) : Describe( reading, m, false, page.Messages, firstUnread );

                // In a thread's own page its replies stand beside its first message, none left out.
                result.HasReplies = result.HasReplies && !threadMessageId.HasValue;

                // The message a thread starts with is the room's, and read or unread there.
                result.IsUnread = !m.IsOwn && m.MessageId != threadMessageId && firstUnread.HasValue && m.MessageId >= firstUnread.Value;
                return result;
            } ).Reverse().ToList();

            // Back to where the page ends, or to the time asked for. A page that holds the whole room
            // holds every message that was replied to.
            var from = page.Next != null ? ReadTime( page.Next["at"] ) : since.HasValue ? ToChurchTime( since.Value ) : ( DateTimeOffset? ) null;
            var earlier = threadMessageId.HasValue || !from.HasValue ? new List<ChatAiMessage>() : await ReadEarlierThreadsAsync( reading, page.Messages, start, from.Value );
            var earlierThreads = earlier.Take( MaxEarlierThreads ).TakeWhile( reading.MayGive ).Select( m => Describe( reading, m, false, page.Messages, firstUnread ) ).ToList();

            var answer = ListOf( reading, new ChatMessageListResult
            {
                Conversation = ChatConversationResult.From( conversation ),
                Messages = messages,
                EarlierThreads = earlierThreads.Count > 0 ? earlierThreads : null,
                NextCursor = SealCursor( nameof( ListMessages ), arguments, page.Next )
            }, "No message was found here in what AI may see." );

            return earlier.Count > earlierThreads.Count ? answer.WithInstructions( "More older messages were replied to in this time. Ask with a smaller limit or a later since to see them." ) : answer;
        } );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// The answer that gives what was written last in the conversations the person used last.
    /// </summary>
    private async Task<AgentToolResult> ListRecentAsync( ChatReading reading, bool isPlaceNamed, DateTime? since )
    {
        if ( isPlaceNamed )
        {
            throw new ChatRefusal( "Name the conversation of that thread or cursor." );
        }

        var recent = ( await ReadRecentAsync( reading ) )
            .Select( r => r.Where( m => !since.HasValue || WithReplies( reading, m ).Any( w => w.SentDateTime >= ToChurchTime( since.Value ) ) ).ToList() )
            .Where( r => r.Count > 0 )
            .ToList();

        var nothingFound = since.HasValue
            ? "No message since then was found among the newest of each conversation. That does not mean that nothing is new."
            : "No message was found here in what AI may see.";
        var answer = ListOf( reading, new ChatMessageListResult { Messages = new List<ChatMessageResult>(), WrittenLast = DescribeRecent( reading, recent ) }, recent.Count > 0 ? null : nothingFound )
            .WithInstructions( $"These are the newest few of the {MaxRecentConversations} conversations used last. ListMessages with one conversationIdKey reads more of it." );

        // Said of every such answer. Said only where the platform has more, it would tell of messages that are withheld.
        return since.HasValue
            ? answer.WithInstructions( "New replies to older messages may be missing here. Never say that there is nothing new: ListMessages with one conversationIdKey and the same since finds them." )
            : answer;
    }

    /// <summary>
    /// Makes sure a thread is in the room the call names and starts with words the AI may be given.
    /// The platform reads a thread by its first message alone and does not say where it is, so
    /// without this a private conversation could be read under the name of another room. A thread
    /// somebody withheld started is told as one that does not exist.
    /// </summary>
    private static async Task RequireThreadAsync( ChatReading reading, long threadMessageId )
    {
        await ReadThreadsAsync( reading, new[] { threadMessageId } );

        if ( FindThread( reading, reading.ChannelGuid.Value, threadMessageId ) == null )
        {
            throw new ChatRefusal( ThreadNotFound );
        }
    }

    /// <summary>
    /// The older messages of the room that were replied to in the time of a page. Without them a new
    /// reply under a message of last week is nowhere in what the AI reads.
    /// </summary>
    /// <param name="reading">The call.</param>
    /// <param name="page">The messages of the page.</param>
    /// <param name="start">Where the page started, or null for the newest messages.</param>
    /// <param name="from">The time the page goes back to.</param>
    /// <returns>The messages, the one replied to last first. One more than an answer holds tells that there are more.</returns>
    private static async Task<List<ChatAiMessage>> ReadEarlierThreadsAsync( ChatReading reading, List<ChatAiMessage> page, JObject start, DateTimeOffset from )
    {
        var onPage = new HashSet<long>( page.Select( m => m.MessageId ) );
        var earlier = new List<ChatAiMessage>();
        var beforeTime = start?["at"];
        var beforeId = start?["before"];

        try
        {
            for ( var reads = 0; earlier.Count <= MaxEarlierThreads; reads++ )
            {
                if ( reads == MaxReads )
                {
                    reading.IsCutShort = true;
                    break;
                }

                var answer = await reading.CallAsync( "chat_list_threads", new JObject
                {
                    ["p_channel_id"] = reading.ChannelGuid.ToString(),
                    ["p_before_last_reply_at"] = beforeTime,
                    ["p_before_id"] = beforeId,
                    ["p_limit"] = ReadSize
                }, ConversationNotFound );
                var rows = Rows( answer["threads"] ).Where( r => r["root"] is JObject ).ToList();
                var ids = rows.Where( r => ReadTime( r["last_reply_at"] ) >= from ).Select( r => ( long ) r["root"]["id"] ).Where( id => !onPage.Contains( id ) ).ToList();
                await ReadThreadsAsync( reading, ids );

                // Named for a reply that may be given and not for the thread's newest one, which
                // somebody withheld may have written.
                earlier.AddRange( ids
                    .Select( id => FindThread( reading, reading.ChannelGuid.Value, id ) )
                    .Where( t => t?.Replies.Any( r => r.SentDateTime >= from ) == true )
                    .Select( t => t.First ) );

                if ( ( bool? ) answer["has_more"] != true || rows.Count == 0 || ReadTime( rows.Last()["last_reply_at"] ) < from )
                {
                    break;
                }

                beforeTime = rows.Last()["last_reply_at"];
                beforeId = rows.Last()["root"]["id"];
            }
        }
        catch ( OperationCanceledException )
        {
            reading.IsCutShort = true;
        }

        return earlier;
    }

    private static JObject Before( JObject message )
    {
        return new JObject { ["before"] = message["id"], ["at"] = message["created_at"] };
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
