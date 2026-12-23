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

    /// <summary>
    /// The most threads one answer lists.
    /// </summary>
    private const int MaxThreads = 50;

    #endregion

    #region Tool(s)

    /// <summary>
    /// Lists the conversations that hold words the person has not read.
    /// </summary>
    /// <param name="mentionsOnly">Whether to list only those where somebody mentioned the person.</param>
    /// <returns>The conversations: direct messages first, then mentions, then the rest. The threads with new replies beside them.</returns>
    [Description( "Lists the current person's chat conversations with unread messages: direct messages first, then those that mention them, then the rest. Also lists the threads they follow that have new replies. The newest messages they have not read come with it." )]
    [AgentPurpose( "Finds what the person has not read in chat. It does not mark anything as read." )]
    [AgentUsage( "unread holds the messages themselves, those the person has not read marked isUnread, and each thread its new replies. Answer from them. ListMessages reads more of a conversation, only where hasMore says that there is more." )]
    [AgentUsage( "A new reply in a thread does not make its conversation unread, so tell of threads as well as of conversations." )]
    [AgentToolGuid( "cea6ad46-7c6e-4d36-a3a5-212eade0972c" )]
    public Task<AgentToolResult> ListUnreadConversations( [Description( "True to list only conversations where somebody mentioned the person." )] bool mentionsOnly = false )
    {
        return RunAsync( "listed_unread", MaxAroundInAnswer + MaxRepliesInAnswer, null, async reading =>
        {
            var sidebar = await reading.CallAsync( "chat_get_bootstrap", new JObject { ["p_campus_only"] = false, ["p_status"] = false } );
            var blocked = new HashSet<Guid?>( Rows( sidebar["channels"] ).Where( r => ( string ) r["can_post_code"] == "authz.dm_blocked" ).Select( r => ReadGuid( r["channel_id"] ) ) );
            var rows = Rows( sidebar["channels"] )
                .Where( r => ReadGuid( r["channel_id"] ).HasValue && !blocked.Contains( ReadGuid( r["channel_id"] ) ) )
                .ToDictionary( r => ReadGuid( r["channel_id"] ).Value, r => ( bool? ) r["is_unread"] == true );

            // Asked before the mentions, so a call whose time runs out among them still has a list to give.
            var known = await reading.Filter.FilterConversationsAsync( rows.Keys );
            var mentioned = await ReadMentionedRoomsAsync( reading, sidebar, known );

            // The sort is a stable one, so within each kind the person's own sidebar order holds.
            var conversations = known
                .Where( c => mentioned.Contains( c.ChannelGuid ) || ( rows[c.ChannelGuid] && !mentionsOnly ) )
                .OrderBy( c => c.Kind != ChatAiConversation.ChannelKind ? 0 : mentioned.Contains( c.ChannelGuid ) ? 1 : 2 )
                .Select( c =>
                {
                    var result = ChatConversationResult.From( c );
                    result.MentionsYou = mentioned.Contains( c.ChannelGuid );
                    return result;
                } )
                .ToList();

            var threads = await ReadUnreadThreadsAsync( reading, blocked, mentionsOnly );
            var nothingFound = mentionsOnly
                ? "No unread mention was found in what AI may see. That does not mean that there is none."
                : "Nothing unread was found in what AI may see. That does not mean that nothing is unread.";
            var unread = await ReadUnreadAsync( reading, sidebar, known.Where( c => conversations.Any( r => r.Id == c.GroupId ) ).ToList() );
            var result = ListOf( conversations, threads.Take( MaxThreads ).ToList(), null, nothingFound, "Only the first " + MaxConversations + " are listed. Ask for mentions only to see fewer.", unread: unread );

            if ( threads.Count > MaxThreads )
            {
                result.WithInstructions( "More threads than these have new replies. Say so." );
            }

            if ( mentionsOnly )
            {
                result.WithInstructions( "These are only the mentions not read yet. To tell whether anybody mentioned the person at all, use SearchMessages with their first name before you answer." );
            }

            return reading.IsCutShort ? result.WithInstructions( "Threads could not be looked at in time. Do not say that there are no new replies." ) : result;
        } );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// The newest messages the person has not read, of the conversations used last.
    /// </summary>
    private static async Task<List<ChatConversationMessagesResult>> ReadUnreadAsync( ChatReading reading, JObject sidebar, List<ChatAiConversation> unread )
    {
        var rows = Rows( sidebar["channels"] ).Where( r => ReadGuid( r["channel_id"] ).HasValue ).ToDictionary( r => ReadGuid( r["channel_id"] ).Value );

        try
        {
            var rooms = unread.OrderByDescending( c => ReadLastTime( rows[c.ChannelGuid] ) ).Take( MaxRecentConversations ).ToList();
            var pages = await Task.WhenAll( rooms.Select( r => ReadHistoryAsync( reading, r.ChannelGuid, new JObject { ["p_before_id"] = null } ) ) );
            var allowed = ( await reading.Filter.FilterMessagesAsync( pages.SelectMany( p => p ) ) )
                .Where( m => !m.IsOwn && m.MessageId > ( ( long? ) rows[m.Conversation.ChannelGuid]["read_cursor"] ?? 0 ) )
                .GroupBy( m => m.Conversation.ChannelGuid )
                .Select( g => g.OrderByDescending( m => m.MessageId ).ToList() )
                .OrderByDescending( g => g[0].MessageId )
                .ToList();

            await ReadThreadsAsync( reading, allowed.SelectMany( g => g.Take( MaxRecentInConversation ) ).Where( m => m.IsAnswered ).Take( MaxThreadsInRead ).Select( m => m.MessageId ) );

            return allowed.Select( g =>
            {
                var given = DescribeConversation( reading, g[0].Conversation, g.Take( MaxRecentInConversation ).Reverse().ToList(), new HashSet<long>(), MaxRepliesShown );
                given.Messages.ForEach( m => m.IsUnread = true );
                given.HasMore = g.Count > given.Messages.Count;
                return given;
            } ).Where( g => g.Messages.Count > 0 ).ToList();
        }
        catch ( OperationCanceledException )
        {
            // The conversations are still named, and the answer says that there may be more.
            reading.IsCutShort = true;
            return new List<ChatConversationMessagesResult>();
        }
    }

    /// <summary>
    /// When the newest message of a conversation was sent, whoever sent it. It only says what to read
    /// first and is never given: it would tell that somebody withheld wrote.
    /// </summary>
    private static DateTimeOffset ReadLastTime( JObject row )
    {
        return ReadTime( row["last_message_at"]?.Type == JTokenType.String ? row["last_message_at"] : null );
    }

    /// <summary>
    /// The rooms where an unread message mentions the person, out of the mentions the AI may be told
    /// of. A mention by somebody who is withheld would otherwise tell that they wrote. Where the
    /// call's time runs out it is the rooms found by then: every answer says that some may be missing.
    /// </summary>
    private static async Task<HashSet<Guid>> ReadMentionedRoomsAsync( ChatReading reading, JObject sidebar, List<ChatAiConversation> known )
    {
        // The newest few are named one by one, and the rest only counted by room. Neither says who
        // wrote them, so the messages themselves are read.
        var named = Rows( sidebar["me"]?["unread_mentions"] ).ToList();
        var namedIds = new HashSet<long>( named.Select( m => ( long? ) m["message_id"] ?? 0 ) );
        var readUpTo = Rows( sidebar["channels"] )
            .Where( r => ReadGuid( r["channel_id"] ).HasValue && ( ( int? ) r["mention_count"] > 0 || ( int? ) r["all_mention_count"] > 0 ) )
            .ToDictionary( r => ReadGuid( r["channel_id"] ).Value, r => ( long? ) r["read_cursor"] ?? 0 );
        var mentioned = new HashSet<Guid>();

        bool IsUnread( ChatAiFoundMessage found )
        {
            var id = ( long? ) found.Message["id"] ?? 0;
            var isInRoom = ( long? ) found.Message["parent_id"] == null || ( bool? ) found.Message["shown_in_channel"] == true;

            return namedIds.Contains( id ) || ( isInRoom && readUpTo.TryGetValue( found.ChannelGuid, out var cursor ) && id > cursor );
        }

        async Task ReadAsync( JObject paging )
        {
            paging["p_limit"] = MaxConversations;
            var answer = await reading.CallAsync( "chat_list_mentions", paging );
            var unread = Rows( answer["mentions"] ).Select( FoundIn ).Where( f => f.Message != null && IsUnread( f ) );

            mentioned.UnionWith( ( await reading.Filter.FilterMessagesAsync( unread ) ).Select( m => m.Conversation.ChannelGuid ) );
        }

        var rooms = known.Select( c => c.ChannelGuid ).Where( g => readUpTo.ContainsKey( g ) || named.Any( m => ReadGuid( m["channel_id"] ) == g ) ).ToList();
        if ( rooms.Count == 0 )
        {
            return mentioned;
        }

        try
        {
            await ReadAsync( new JObject() );

            // A room the newest hundred did not settle is read by itself, from its newest unread mention.
            foreach ( var room in rooms.Where( r => !mentioned.Contains( r ) ) )
            {
                var newest = named.FirstOrDefault( m => ReadGuid( m["channel_id"] ) == room && m["created_at"]?.Type == JTokenType.String );

                await ReadAsync( new JObject
                {
                    ["p_channel_id"] = room.ToString(),
                    ["p_before_created_at"] = newest?["created_at"],
                    ["p_before_id"] = newest == null ? ( long? ) null : ( long ) newest["message_id"] + 1
                } );
            }
        }
        catch ( OperationCanceledException )
        {
            // The list is given with the mentions found so far.
        }

        return mentioned;
    }

    /// <summary>
    /// The threads the person follows with a reply they have not read, which chat counts apart from
    /// the conversations. Each is named for a reply the AI may be given.
    /// </summary>
    /// <param name="reading">The call.</param>
    /// <param name="blocked">The direct messages with somebody the person blocked, whose threads are left out with them.</param>
    /// <param name="mentionsOnly">Whether to give only those where a new reply mentions the person.</param>
    /// <returns>The threads, the one replied to last first. One more than an answer lists tells that there are more.</returns>
    private static async Task<List<ChatThreadResult>> ReadUnreadThreadsAsync( ChatReading reading, HashSet<Guid?> blocked, bool mentionsOnly )
    {
        var found = new List<ChatThreadResult>();
        JObject last = null;

        try
        {
            // The platform's "there is more" may be of threads that are withheld, so it is read on by and never told.
            for ( var reads = 0; reads < MaxReads; reads++ )
            {
                var answer = await reading.CallAsync( "chat_ai_list_unread_threads", new JObject
                {
                    ["p_mentions_only"] = mentionsOnly,
                    ["p_limit"] = ReadSize,
                    ["p_before_last_reply_at"] = last?["last_reply_at"],
                    ["p_before_id"] = last?["root_id"]
                } );
                var rows = Rows( answer["threads"] ).Where( r => !blocked.Contains( ReadGuid( r["channel_id"] ) ) );

                foreach ( var thread in await FilterThreadsAsync( reading, rows ) )
                {
                    var isMentioned = thread.Replies.Any( r => r.IsCallerMentioned );

                    if ( isMentioned || ( thread.Replies.Count > 0 && !mentionsOnly ) )
                    {
                        found.Add( new ChatThreadResult
                        {
                            Conversation = ChatConversationResult.From( thread.First.Conversation ),
                            ThreadMessageId = thread.First.MessageId,
                            StartedBy = thread.First.Sender.Name,
                            NewRepliesFrom = thread.Replies.Select( r => r.Sender ).GroupBy( p => p.PersonId ).Select( g => g.First().Name ).ToList(),
                            MentionsYou = isMentioned,
                            FirstText = reading.MayGive( thread.First ) ? thread.First.Text : null,
                            NewReplies = thread.Replies.Take( MaxRepliesShown ).Where( reading.MayGive ).Select( r => ChatMessageResult.From( r, false ) ).Reverse().ToList()
                        } );
                    }
                }

                last = Rows( answer["threads"] ).LastOrDefault();
                if ( last == null || ( bool? ) answer["has_more"] != true || found.Count > MaxThreads )
                {
                    return found;
                }
            }
        }
        catch ( OperationCanceledException )
        {
            // The threads found by then are given, and the answer says that there may be more.
        }

        reading.IsCutShort = true;
        return found;
    }

    /// <summary>
    /// The answer of a tool that lists conversations. One too long says so, and an empty one says
    /// what was looked at.
    /// </summary>
    private AgentToolResult ListOf( List<ChatConversationResult> conversations, List<ChatThreadResult> threads, List<ChatPersonResult> people, string nothingFound, string tooMany, List<ChatConversationMessagesResult> messages = null, List<ChatConversationMessagesResult> unread = null )
    {
        var isEmpty = conversations.Count == 0 && !( threads?.Count > 0 ) && !( people?.Count > 0 );
        var result = Success( new ChatConversationListResult
        {
            Conversations = conversations.Take( MaxConversations ).ToList(),
            Threads = threads?.Count > 0 ? threads : null,
            People = people,
            Messages = messages?.Count > 0 ? messages : null,
            Unread = unread?.Count > 0 ? unread : null,
            NothingFound = isEmpty ? nothingFound : null,
            Notice = ChatAiFilter.WithheldNotice,
            CurrentDateTime = WriteNow()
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
