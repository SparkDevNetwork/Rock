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
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent.Classes.Skills.RockChatSkill;
using Rock.Communication.Chat.Platform.Ai;

namespace Rock.AI.Agent.Skills;

// What stands around a message, and what was written last. An AI seldom takes a second step to read
// on from what it found, so a plan that changed two messages later was told as it stood before.
internal sealed partial class RockChatSkill
{
    #region Constants

    // Of how many conversations a search gives what stands around its messages, and how much of each.
    // What came after matters more than what came before: it is where a plan changes.
    private const int MaxAroundConversations = 5;

    private const int MaxBefore = 3;

    private const int MaxAfter = 8;

    private const int MaxAroundInConversation = 44;

    // The most messages of this kind one answer gives, replies apart.
    private const int MaxAroundInAnswer = 90;

    // How much of the end of the conversations with the first hits is given too: most of the one
    // with the very first and of those named. A plan is often changed days later, in words that
    // name nothing.
    private const int MaxNewestConversations = 3;

    private const int MaxNewest = 8;

    private const int MaxNewestInFirst = 30;

    // How many of the person's conversations an answer names, so that an AI can tell where to read.
    private const int MaxConversationsNamed = 30;

    // How many conversations whose name is among the words of a search are read, and how much of each.
    private const int MaxNamedConversations = 2;

    // How many conversations are read to say what was written last, and how much of each is given.
    private const int MaxRecentConversations = 10;

    private const int MaxRecentInConversation = 8;

    // The most threads the platform gives at once.
    private const int MaxThreadsInRead = 50;

    // All that is read of a thread stands with a message that was looked for.
    private const int MaxRepliesAround = 10;

    #endregion

    #region Methods

    /// <summary>
    /// Reads what stands around messages in their conversations, the replies to it included.
    /// </summary>
    /// <param name="reading">The call.</param>
    /// <param name="found">The messages, the most wanted first.</param>
    /// <param name="named">Conversations whose newest messages are given too.</param>
    /// <returns>Those named, then the others in the order of their first message, each oldest first.</returns>
    private static async Task<List<ChatConversationMessagesResult>> ReadAroundAsync( ChatReading reading, List<ChatAiMessage> found, List<ChatAiConversation> named = null )
    {
        var rooms = found.GroupBy( m => m.Conversation.ChannelGuid ).Take( MaxAroundConversations ).ToList();
        var results = new List<ChatConversationMessagesResult>();
        named ??= new List<ChatAiConversation>();

        try
        {
            // Asked for together, since a person waits for them. Each is read as any page of history is.
            var pages = await Task.WhenAll( rooms.Select( r => ReadHistoryAsync( reading, r.Key, new JObject { ["p_before_id"] = r.Max( StandsAt ) + 1 } ) )
                .Concat( rooms.Select( r => ReadHistoryAsync( reading, r.Key, new JObject { ["p_after_id"] = r.Max( StandsAt ) } ) ) )
                .Concat( rooms.Take( MaxNewestConversations ).Select( r => r.Key ).Union( named.Select( c => c.ChannelGuid ) ).Select( c => ReadHistoryAsync( reading, c, new JObject { ["p_before_id"] = null } ) ) ) );
            var allowed = ( await reading.Filter.FilterMessagesAsync( pages.SelectMany( p => p ) ) )
                .GroupBy( m => m.MessageId ).Select( g => g.First() ).ToLookup( m => m.Conversation.ChannelGuid );
            var given = 0;
            var chosen = named.Concat( rooms.Select( r => r.First().Conversation ).Where( c => named.All( n => n.ChannelGuid != c.ChannelGuid ) ) ).Select( c =>
            {
                var messages = allowed[c.ChannelGuid].OrderBy( m => m.MessageId ).ToList();
                var wanted = new HashSet<long>( found.Where( m => m.Conversation.ChannelGuid == c.ChannelGuid ).Select( StandsAt ) );
                var place = named.Any( n => n.ChannelGuid == c.ChannelGuid ) ? 0 : rooms.FindIndex( r => r.Key == c.ChannelGuid );
                var near = TakeNear( messages, wanted, place == 0 ? MaxNewestInFirst : place < MaxNewestConversations ? MaxNewest : 0 );

                // The end is kept where they are too many: it holds what changed last.
                var kept = near.Skip( near.Count - Math.Min( MaxAroundInConversation, MaxAroundInAnswer - given ) ).ToList();
                given += kept.Count;
                return (Conversation: c, Messages: kept, NearCount: near.Count);
            } ).Where( c => c.NearCount > 0 ).ToList();

            await ReadThreadsAsync( reading, chosen.SelectMany( c => c.Messages ).Where( m => m.IsAnswered ).Select( m => m.MessageId ) );

            var foundIds = new HashSet<long>( found.Select( m => m.MessageId ) );
            results.AddRange( chosen.Select( c =>
            {
                var around = DescribeConversation( reading, c.Conversation, c.Messages, foundIds, MaxRepliesAround );
                around.HasMore = around.Messages.Count < c.NearCount;
                return around;
            } ) );
        }
        catch ( OperationCanceledException )
        {
            // What was found is still given, and the answer says that the rest was not read.
            reading.IsCutShort = true;
            reading.IsPartUnread = true;
        }

        return results;
    }

    /// <summary>
    /// The person's conversations named by the words of a search: at least half of the name's words are
    /// among them. What is asked about the men's breakfast stands in Men's Breakfast, where nobody
    /// writes the name again.
    /// </summary>
    private static List<ChatAiConversation> FindNamed( List<ChatAiConversation> conversations, string words )
    {
        var searched = new HashSet<string>( words.Split( ' ' ).Select( ReadBareWord ).SelectMany( ReadForms ), StringComparer.CurrentCultureIgnoreCase );
        double Share( ChatAiConversation conversation )
        {
            var names = conversation.Name.Split( ' ' ).Select( ReadBareWord ).Where( w => w.Length > 2 ).ToList();
            return names.Count == 0 ? 0 : ( double ) names.Count( searched.Contains ) / names.Count;
        }

        return conversations.Where( c => Share( c ) >= 0.5 ).OrderByDescending( Share ).Take( MaxNamedConversations ).ToList();
    }

    /// <summary>
    /// The conversations with a name that the person is in, by name. Not in the order they were used:
    /// that would tell that somebody withheld wrote.
    /// </summary>
    private static async Task<List<ChatAiConversation>> ReadOwnConversationsAsync( ChatReading reading )
    {
        try
        {
            return ( await reading.Filter.FilterConversationsAsync( ( await ReadConversationTimesAsync( reading, null ) ).Keys ) )
                .Where( c => c.Kind != ChatAiConversation.DirectMessageKind )
                .OrderBy( c => c.Name )
                .ToList();
        }
        catch ( OperationCanceledException )
        {
            reading.IsCutShort = true;
            return new List<ChatAiConversation>();
        }
    }

    /// <summary>
    /// The person's own conversations, without those with somebody they blocked, and when each was used last.
    /// </summary>
    private static async Task<Dictionary<Guid, DateTimeOffset>> ReadConversationTimesAsync( ChatReading reading, JObject sidebar )
    {
        sidebar ??= await reading.CallAsync( "chat_get_bootstrap", new JObject { ["p_campus_only"] = false, ["p_status"] = false } );

        return Rows( sidebar["channels"] )
            .Where( r => ReadGuid( r["channel_id"] ).HasValue && ( string ) r["can_post_code"] != "authz.dm_blocked" )
            .ToDictionary( r => ReadGuid( r["channel_id"] ).Value, ReadLastTime );
    }

    /// <summary>
    /// The place in its conversation where a message is read: its own, or that of the message it
    /// answers where it stands in a thread only.
    /// </summary>
    private static long StandsAt( ChatAiMessage message )
    {
        return message.IsShownInConversation ? message.MessageId : message.ThreadMessageId ?? message.MessageId;
    }

    /// <summary>
    /// The messages within a few of a wanted one and the newest few.
    /// </summary>
    private static List<ChatAiMessage> TakeNear( List<ChatAiMessage> messages, HashSet<long> wanted, int newest )
    {
        var places = messages.Select( ( m, i ) => i ).Where( i => wanted.Contains( messages[i].MessageId ) ).ToList();

        return messages.Where( ( m, i ) => i >= messages.Count - newest || places.Any( p => i >= p - MaxBefore && i <= p + MaxAfter ) ).ToList();
    }

    /// <summary>
    /// Reads the newest messages of the conversations the person is in that were used last, or of the
    /// one the call names, with the threads under them.
    /// </summary>
    /// <param name="reading">The call.</param>
    /// <param name="sidebar">The person's conversations as the platform lists them, or null to ask for them.</param>
    /// <returns>The messages of each, newest first, the conversation somebody the AI may be told of wrote in last first.</returns>
    private static async Task<List<List<ChatAiMessage>>> ReadRecentAsync( ChatReading reading, JObject sidebar = null )
    {
        try
        {
            var lastMessages = await ReadConversationTimesAsync( reading, sidebar );

            // A channel can be named and read without being in it. Another conversation that is not
            // among the person's own is one with somebody they blocked.
            var rooms = ( await reading.Filter.FilterConversationsAsync( reading.ChannelGuid.HasValue ? new[] { reading.ChannelGuid.Value } : lastMessages.Keys ) )
                .Where( c => c.Kind == ChatAiConversation.ChannelKind || lastMessages.ContainsKey( c.ChannelGuid ) )
                .OrderByDescending( c => lastMessages.TryGetValue( c.ChannelGuid, out var time ) ? time : DateTimeOffset.MinValue )
                .Take( MaxRecentConversations )
                .ToList();

            var pages = await Task.WhenAll( rooms.Select( r => ReadHistoryAsync( reading, r.ChannelGuid, new JObject { ["p_before_id"] = null } ) ) );
            var allowed = await reading.Filter.FilterMessagesAsync( pages.SelectMany( p => p ) );

            await ReadThreadsAsync( reading, allowed.Where( m => m.IsAnswered ).OrderByDescending( m => m.MessageId ).Take( MaxThreadsInRead ).Select( m => m.MessageId ) );

            // In the order of what is given. The platform's own order would tell that somebody withheld wrote.
            return allowed.GroupBy( m => m.Conversation.ChannelGuid )
                .Select( g => g.OrderByDescending( m => m.MessageId ).ToList() )
                .OrderByDescending( g => g[0].MessageId )
                .ToList();
        }
        catch ( OperationCanceledException )
        {
            reading.IsCutShort = true;
            reading.IsPartUnread = true;
            return new List<List<ChatAiMessage>>();
        }
    }

    /// <summary>
    /// The newest messages of each conversation as an answer gives them. One is as new as the last
    /// reply to it.
    /// </summary>
    private static List<ChatConversationMessagesResult> DescribeRecent( ChatReading reading, List<List<ChatAiMessage>> recent )
    {
        return recent.Select( r =>
        {
            var newest = r.OrderByDescending( m => WithReplies( reading, m ).Max( w => w.MessageId ) ).Take( MaxRecentInConversation ).OrderBy( m => m.MessageId ).ToList();
            return DescribeConversation( reading, r[0].Conversation, newest, new HashSet<long>(), MaxRepliesShown );
        } ).ToList();
    }

    /// <summary>
    /// A message and the replies to it that this call has read.
    /// </summary>
    private static IEnumerable<ChatAiMessage> WithReplies( ChatReading reading, ChatAiMessage message )
    {
        return ( FindThread( reading, message.Conversation.ChannelGuid, message.MessageId )?.Replies ?? new List<ChatAiMessage>() ).Prepend( message );
    }

    private static ChatConversationMessagesResult DescribeConversation( ChatReading reading, ChatAiConversation conversation, List<ChatAiMessage> messages, HashSet<long> foundIds, int mostReplies )
    {
        // The newest first, so that they are the ones given where the person's hour has not room for all.
        var results = messages.AsEnumerable().Reverse().Where( reading.MayGive ).Select( m =>
        {
            var result = Describe( reading, m, false, messages, null, mostReplies );
            foreach ( var one in ( result.Replies ?? new List<ChatMessageResult>() ).Prepend( result ) )
            {
                one.IsFound = foundIds.Contains( one.MessageId );
            }

            return result;
        } ).ToList();
        results.Reverse();

        return new ChatConversationMessagesResult { Conversation = ChatConversationResult.From( conversation ), Messages = results };
    }

    /// <summary>
    /// Reads one page of a conversation's history as the platform gives it. One that cannot be read
    /// leaves the others to be given, and the answer says that it is missing.
    /// </summary>
    private static async Task<List<ChatAiFoundMessage>> ReadHistoryAsync( ChatReading reading, Guid channelGuid, JObject paging )
    {
        paging["p_channel_id"] = channelGuid.ToString();
        paging["p_limit"] = ReadSize;

        try
        {
            var answer = await reading.CallAsync( "chat_get_history", paging );
            return Rows( answer["messages"] ).Select( m => new ChatAiFoundMessage { ChannelGuid = channelGuid, Message = m } ).ToList();
        }
        catch ( ChatRefusal )
        {
            reading.IsPartUnread = true;
            return new List<ChatAiFoundMessage>();
        }
    }

    #endregion
}
