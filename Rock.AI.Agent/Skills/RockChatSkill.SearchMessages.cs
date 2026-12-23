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
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Skills.RockChatSkill;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Model;
using Rock.SystemGuid;
using Rock.Utility;

namespace Rock.AI.Agent.Skills;

internal sealed partial class RockChatSkill
{
    #region Constants

    // The platform's own bounds on a search, said here in words an AI can act on.
    private const int MaxQueryLength = 200;

    private const int MaxQueryWords = 8;

    // How many of a search's words are looked for one by one where nothing holds them all, each in
    // two forms, and how many messages that gives at most.
    private const int MaxNearWords = 4;

    private const int MaxNearMessages = 10;

    // What to do with what stands around a hit. Said where the words are, since that is what is read last.
    private const string ReadAround = "writtenAround holds what was written before and after, oldest first, and what was looked for is marked isFound. Answer from all of it: the latest word counts, and a later message or reply may change, add to or take back what was found. When it is not answered here, read the one of yourConversations where people would have written it with ListMessages, or search once with other words, before you say so. Each message is by its sender, who is not always the one it speaks of.";

    private const string ReadLastHere = "writtenLast holds the newest messages of this conversation. The answer may stand there in other words. If not, search once with other words joined by or, or read more of it with ListMessages. Only then say that you found nothing in it.";

    private const string ReadLast = "writtenLast holds the newest messages of the conversations the person used last. The answer may stand there in other words. If not, search once with other words joined by or, or read the one of yourConversations where it would be with ListMessages. Only then say that you found nothing. Say what you looked at.";

    #endregion

    #region Tool(s)

    /// <summary>
    /// Searches the messages the person can read, or lists those that mention them. A search for
    /// the person's own name finds what mentions them too.
    /// </summary>
    /// <param name="query">The words to look for, or null with mentions.</param>
    /// <param name="mentionsMe">Whether to list the messages that mention the person instead.</param>
    /// <param name="personIdKey">The person who wrote them, or null for anyone.</param>
    /// <param name="conversationIdKey">The conversation to search, or null for all.</param>
    /// <param name="since">The earliest time, or null.</param>
    /// <param name="until">The latest time, or null.</param>
    /// <param name="cursor">Where the page before ended, or null.</param>
    /// <param name="limit">How many messages, or null for the usual number.</param>
    /// <returns>The messages, newest first, and those that mention the person before those that only hold their name.</returns>
    [Description( "Searches the chat messages the current person can read by their words, or lists the messages that mention the person. Newest first. Each message holds its newest replies, and writtenAround holds what was written before and after it." )]
    [AgentPurpose( "Finds chat messages across conversations." )]
    [AgentUsage( "The search matches whole words, not meaning, and needs all of them. Use one or two that people would have written, and put other words for the same thing beside them with or: chairs or seats or benches." )]
    [AgentUsage( "It looks at the words and not at who wrote them. For what somebody wrote, or is doing, use SearchConversations with their name first: it gives what they wrote last, and their personIdKey for a search here." )]
    [AgentUsage( "To find what somebody said to or about the current person, search for the current person's first name with the other's personIdKey. That finds mentions of them too, marked mentionsYou." )]
    [AgentToolGuid( "67d98da7-aa24-450e-b501-c65a6b929e53" )]
    public Task<AgentToolResult> SearchMessages(
        [Description( "The words to look for, 2 to 200 characters and up to 8 words beside or. Leave out only with mentionsMe." )] string query = null,
        [Description( "True to list the messages that mention the person, instead of searching for words." )] bool mentionsMe = false,
        [Description( "The IdKey of the person who wrote the messages." )] string personIdKey = null,
        [Description( "The IdKey of the only conversation to look in." )] string conversationIdKey = null,
        [Description( "Only messages sent at or after this time." )] DateTime? since = null,
        [Description( "Only messages sent before this time." )] DateTime? until = null,
        [Description( "The nextCursor of the page before, with the same other arguments." )] string cursor = null,
        [Description( "How many messages, 1 to 50. The default is 20." )] int? limit = null )
    {
        return RunAsync( "searched_messages", BoundLimit( limit ) + MaxRepliesInAnswer + MaxAroundInAnswer, conversationIdKey, async reading =>
        {
            var size = ReadLimit( limit );
            var words = ChatAiText.ToOneLine( query );
            RefuseQuery( words, mentionsMe );
            RefuseDates( since, until );

            var arguments = string.Join( "|", words, mentionsMe, personIdKey, conversationIdKey, WriteTime( since ), WriteTime( until ) );
            var start = OpenCursor( nameof( SearchMessages ), arguments, cursor );

            if ( conversationIdKey.IsNotNullOrWhiteSpace() )
            {
                await reading.RequireConversationAsync();
            }

            var writer = personIdKey.IsNotNullOrWhiteSpace() ? FindPerson( reading, personIdKey ) : null;

            // Somebody who is withheld, somebody who does not exist and somebody the person blocked
            // wrote the same: nothing. From here on the three must be answered alike.
            var isNobody = personIdKey.IsNotNullOrWhiteSpace() && writer == null;
            var besideName = mentionsMe ? null : ReadWordsBesideOwnName( words );
            var page = isNobody
                ? (Messages: new List<ChatAiMessage>(), Next: null)
                : await FillPageAsync( reading, size, start, position => mentionsMe
                    ? ReadMentionsAsync( reading, writer, since, until, position )
                    : besideName != null
                        ? ReadOwnNameAsync( reading, words, besideName, writer, since, until, position )
                        : ReadSearchAsync( reading, words, writer, since, until, position ) );

            // Looked for here and not left to the AI, which would need one more step for it.
            string readOn = null;
            var ownName = AgentRequestContext.CurrentPerson.NickName.IfEmpty( AgentRequestContext.CurrentPerson.FirstName );
            var isByName = !isNobody && mentionsMe && start == null && page.Messages.Count == 0 && page.Next == null && ownName.IsNotNullOrWhiteSpace();
            if ( isByName )
            {
                // Many people write a name without its sign, and whoever asks for mentions wants those too.
                page = await FillPageAsync( reading, size, null, position => ReadSearchAsync( reading, ownName, writer, since, until, position ) );
                readOn = page.Next == null ? null : "Search for the person's first name";
                page = (page.Messages.Where( m => !m.IsOwn ).ToList(), null);
            }

            var isByOthers = personIdKey.IsNotNullOrWhiteSpace() && start == null && !mentionsMe && page.Messages.Count == 0 && page.Next == null;
            if ( isByOthers )
            {
                // An answer seldom says again what was asked, so somebody's reply stands under another's words.
                page = await FillPageAsync( reading, size, null, position => ReadSearchAsync( reading, words, null, since, until, position ) );
                readOn = page.Next == null ? null : "Search for the same words without personIdKey";
                page.Next = null;
            }

            var isTheirsNear = false;
            var nearWords = !mentionsMe && start == null && page.Messages.Count == 0 && page.Next == null ? ReadNearWords( words ) : null;
            if ( nearWords != null )
            {
                // Of the person asked for first, who may be the one that wrote some of the words.
                var theirs = writer == null
                    ? (Messages: new List<ChatAiMessage>(), Next: null)
                    : await FillPageAsync( reading, MaxPageSize, null, position => ReadSearchAsync( reading, nearWords, writer, since, until, position ) );
                var others = await FillPageAsync( reading, MaxPageSize, null, position => ReadSearchAsync( reading, nearWords, null, since, until, position ) );
                var near = theirs.Messages.Concat( others.Messages ).GroupBy( m => m.MessageId ).Select( g => g.First() ).ToList();
                // Each of the two was held to the person's hour by itself, and only together are they the page.
                var most = Math.Min( Math.Min( size, MaxNearMessages ), reading.Access.MaxMessages );
                isTheirsNear = theirs.Messages.Count > 0;
                page = (OrderByWordsHeld( near, words ).Take( most ).ToList(), null);
                readOn = theirs.Next == null && others.Next == null && near.Count <= most ? null : "Search for one of the words alone, or in one conversation or a shorter time,";
            }

            page.Messages.ForEach( m => reading.MayGive( m ) );

            // Only where the person did not say in which conversation.
            var own = start == null && !mentionsMe && !reading.ChannelGuid.HasValue ? await ReadOwnConversationsAsync( reading ) : new List<ChatAiConversation>();

            var isNothing = page.Messages.Count == 0 && page.Next == null && readOn == null;
            var around = start == null ? await ReadAroundAsync( reading, page.Messages, FindNamed( own, words ) ) : null;
            var answer = ListOf( reading, new ChatMessageListResult
            {
                Messages = page.Messages.Select( m => Describe( reading, m, true, page.Messages ) ).ToList(),
                WrittenAround = around,
                YourConversations = own.Count > 0 ? own.Take( MaxConversationsNamed ).Select( ChatConversationResult.From ).ToList() : null,
                WrittenLast = isNothing && !mentionsMe ? DescribeRecent( reading, await ReadRecentAsync( reading ) ) : null,
                NextCursor = SealCursor( nameof( SearchMessages ), arguments, page.Next )
            }, "Nothing was found in what AI may see. That does not mean that nobody wrote it.", readOn );

            if ( nearWords != null && page.Messages.Count > 0 )
            {
                answer.WithInstructions( "No message holds all that was searched for. These hold only some of the words, those with the most first, and may be about something else." );
            }

            if ( isByName && page.Messages.Count > 0 )
            {
                answer.WithInstructions( "No mention of the person with @ is among what you can see. These messages only hold their first name: tell those that speak of them, and leave out those that speak of somebody else with that name." );
            }

            if ( isByOthers && !isTheirsNear && page.Messages.Count > 0 )
            {
                answer.WithInstructions( "The person asked for wrote none of the messages found. Others did: look for that person's own words in the replies and in writtenAround." );
            }

            if ( around?.Any( c => c.HasMore ) == true )
            {
                answer.WithInstructions( "In writtenAround, older messages were left out of the conversations with hasMore. ListMessages with their conversationIdKey reads them." );
            }

            return isNothing && !mentionsMe
                ? answer.WithInstructions( reading.ChannelGuid.HasValue ? ReadLastHere : ReadLast )
                : page.Messages.Count > 0 && start == null ? answer.WithInstructions( ReadAround ) : answer;
        } );
    }

    #endregion

    #region Helper Methods

    private static void RefuseQuery( string words, bool mentionsMe )
    {
        if ( mentionsMe )
        {
            if ( words.Length > 0 )
            {
                throw new ChatRefusal( "Search for words or list mentions, not both at once." );
            }

            return;
        }

        if ( words.Length < 2 || words.Length > MaxQueryLength || words.Split( ' ' ).Count( w => !IsOr( w ) ) > MaxQueryWords )
        {
            throw new ChatRefusal( $"Search for 2 to {MaxQueryLength} characters and up to {MaxQueryWords} words." );
        }
    }

    private static void RefuseDates( DateTime? since, DateTime? until )
    {
        if ( since.HasValue && until.HasValue && ToChurchTime( since.Value ) >= ToChurchTime( until.Value ) )
        {
            throw new ChatRefusal( "The dates are wrong: since must be earlier than until." );
        }
    }

    /// <summary>
    /// The words of a search beside the person's own first or nick name, their last name left out
    /// with it, for each side of an "or" that holds the name.
    /// </summary>
    /// <param name="words">The search.</param>
    /// <returns>The other words of each side, or null where none holds the person's name.</returns>
    private List<List<string>> ReadWordsBesideOwnName( string words )
    {
        var sides = Regex.Split( words, @"\s+or\s+", RegexOptions.IgnoreCase ).Select( ReadSideBesideOwnName ).Where( s => s != null ).ToList();

        return sides.Count > 0 ? sides : null;
    }

    private List<string> ReadSideBesideOwnName( string words )
    {
        var person = AgentRequestContext.CurrentPerson;
        var names = new[] { person.NickName, person.FirstName }.Where( n => n.IsNotNullOrWhiteSpace() ).ToList();
        var parts = words.Split( ' ' ).Select( ReadBareWord ).Where( w => w.Any( char.IsLetterOrDigit ) ).ToList();
        var others = parts.Where( p => !names.Contains( p, StringComparer.CurrentCultureIgnoreCase ) ).ToList();

        return others.Count == parts.Count
            ? null
            : others.Where( p => !string.Equals( p, person.LastName, StringComparison.CurrentCultureIgnoreCase ) ).ToList();
    }

    /// <summary>
    /// The search that finds messages with any of the longest words, each as written and with or
    /// without an s at its end.
    /// </summary>
    /// <param name="words">The search that found nothing.</param>
    /// <returns>The search, or null where the words were meant exactly as they stand.</returns>
    private string ReadNearWords( string words )
    {
        var parts = words.Split( ' ' );

        if ( words.Contains( "\"" ) || parts.Any( w => w.StartsWith( "-" ) ) )
        {
            return null;
        }

        var near = ReadLongestWords( words ).SelectMany( ReadForms ).ToList();
        var query = string.Join( " or ", near );

        return near.Count > 0 && query.Length <= MaxQueryLength ? query : null;
    }

    /// <summary>
    /// The longest words of a search, which say most of what is asked.
    /// </summary>
    private List<string> ReadLongestWords( string words )
    {
        // The person's own name was looked for among the mentions and says nothing of what is asked.
        var person = AgentRequestContext.CurrentPerson;
        var names = new[] { person.NickName, person.FirstName, person.LastName };

        return words.Split( ' ' ).Select( ReadBareWord )
            .Where( w => w.Length > 2 && w.All( char.IsLetterOrDigit ) && !names.Contains( w, StringComparer.CurrentCultureIgnoreCase ) )
            .Distinct( StringComparer.CurrentCultureIgnoreCase )
            .OrderByDescending( w => w.Length )
            .Take( MaxNearWords )
            .ToList();
    }

    /// <summary>
    /// A word as written and with or without an s at its end.
    /// </summary>
    private static string[] ReadForms( string word )
    {
        return new[] { word, word.EndsWith( "s", StringComparison.OrdinalIgnoreCase ) ? word.Substring( 0, word.Length - 1 ) : word + "s" };
    }

    /// <summary>
    /// Messages by how many of a search's words they hold, those with the most first and the newest
    /// first among the same.
    /// </summary>
    private IEnumerable<ChatAiMessage> OrderByWordsHeld( List<ChatAiMessage> messages, string words )
    {
        var forms = ReadLongestWords( words ).Select( ReadForms ).ToList();

        return messages.OrderByDescending( m => forms.Count( f => f.Any( w => IsMatch( $"{m.Text} {m.Sender?.Name}", w ) ) ) );
    }

    private static bool IsOr( string word )
    {
        return string.Equals( word, "or", StringComparison.OrdinalIgnoreCase );
    }

    /// <summary>
    /// A word of a search without what stands around it: a mention's sign, quotes and a possessive.
    /// </summary>
    private static string ReadBareWord( string word )
    {
        var bare = word.Trim( '@', '"', '\'', '.', ',', '?', '!' );

        return bare.EndsWith( "'s", StringComparison.OrdinalIgnoreCase ) ? bare.Substring( 0, bare.Length - 2 ) : bare;
    }

    /// <summary>
    /// Whether words hold a whole word, as chat's own search matches it, or do not hold one that is
    /// left out with a minus.
    /// </summary>
    private static bool IsMatch( string text, string word )
    {
        var isLeftOut = word.StartsWith( "-" );

        return Regex.IsMatch( text, @"(?<!\w)" + Regex.Escape( word.TrimStart( '-' ) ) + @"(?!\w)", RegexOptions.IgnoreCase ) != isLeftOut;
    }

    /// <summary>
    /// Reads a search for the person's own name. A mention stands in a message as the person and not
    /// as a word, so a search of the words alone misses it: the mentions are read first, then the
    /// words, without what the mentions gave.
    /// </summary>
    private static async Task<ChatRead> ReadOwnNameAsync( ChatReading reading, string words, List<List<string>> sides, ChatAiPerson writer, DateTime? since, DateTime? until, JObject position )
    {
        // By the words the AI is given. The platform's own hold the id of a person who may not be named.
        bool IsMention( ChatAiMessage message )
        {
            return message.IsCallerMentioned && sides.Any( s => s.All( w => IsMatch( message.Text, w ) ) );
        }

        // Only a place among the mentions names a time.
        var isAmongMentions = position == null || position["at"] != null;
        var read = isAmongMentions
            ? await ReadMentionsAsync( reading, writer, since, until, position )
            : await ReadSearchAsync( reading, words, writer, since, until, position );

        read.IsWanted = m => IsMention( m ) == isAmongMentions;
        read.Next = read.Next ?? ( isAmongMentions ? new JObject { ["cursor"] = null } : null );

        return read;
    }

    /// <summary>
    /// Someone the AI may be told of, by the key an earlier answer gave.
    /// </summary>
    /// <returns>The person, or null for one who is withheld or does not exist.</returns>
    private static ChatAiPerson FindPerson( ChatReading reading, string personIdKey )
    {
        var personId = IdHasher.Instance.GetId( personIdKey );
        var aliasGuid = personId.HasValue
            ? new PersonAliasService( reading.RockContext ).Queryable()
                .Where( a => a.PersonId == personId.Value && a.AliasPersonId == personId.Value )
                .Select( a => ( Guid? ) a.Guid )
                .FirstOrDefault()
            : null;

        return aliasGuid.HasValue ? reading.Filter.FilterPeople( new[] { aliasGuid.Value } ).FirstOrDefault() : null;
    }

    private static async Task<ChatRead> ReadSearchAsync( ChatReading reading, string words, ChatAiPerson writer, DateTime? since, DateTime? until, JObject position )
    {
        var pageCursor = position?["cursor"];
        var answer = await reading.CallAsync( "chat_search_messages", new JObject
        {
            ["p_query"] = words,
            ["p_channel_id"] = reading.ChannelGuid?.ToString(),
            ["p_from"] = writer?.AliasGuid.ToString(),
            ["p_since"] = WriteTime( since ),
            ["p_until"] = WriteTime( until ),
            ["p_cursor"] = pageCursor,
            ["p_limit"] = ReadSize
        }, ConversationNotFound, null, pageCursor?.Type == JTokenType.String ? CursorRefused : $"Search for at least one word, and up to {MaxQueryWords}." );

        // The platform's cursor stands after a whole read, so a page that ended inside one reads it
        // again and starts after its last message.
        var after = ( long? ) position?["after"];

        return new ChatRead
        {
            Found = Rows( answer["results"] ).Select( FoundIn ).Where( f => f.Message != null && ( !after.HasValue || ( long? ) f.Message["id"] < after ) ).ToList(),
            Next = ( bool? ) answer["has_more"] == true && answer["cursor"]?.Type == JTokenType.String ? new JObject { ["cursor"] = answer["cursor"] } : null,
            PositionAfter = found => new JObject { ["cursor"] = pageCursor, ["after"] = found.Message["id"] }
        };
    }

    private static async Task<ChatRead> ReadMentionsAsync( ChatReading reading, ChatAiPerson writer, DateTime? since, DateTime? until, JObject position )
    {
        var answer = await reading.CallAsync( "chat_list_mentions", new JObject
        {
            ["p_channel_id"] = reading.ChannelGuid?.ToString(),
            ["p_before_created_at"] = position?["at"],
            ["p_before_id"] = position?["id"],
            ["p_limit"] = ReadSize
        }, ConversationNotFound );

        var found = Rows( answer["mentions"] ).Select( FoundIn ).Where( f => f.Message != null ).ToList();
        var recent = found.Where( f => !since.HasValue || ReadTime( f.Message["created_at"] ) >= ToChurchTime( since.Value ) ).ToList();
        var isEnd = ( bool? ) answer["has_more"] != true || found.Count == 0 || recent.Count < found.Count;

        return new ChatRead
        {
            Found = recent
                .Where( f => !until.HasValue || ReadTime( f.Message["created_at"] ) < ToChurchTime( until.Value ) )
                .Where( f => writer == null || reading.Filter.FilterPeople( new[] { ReadGuid( f.Message["person_alias_guid"] ) ?? Guid.Empty } ).Any( p => p.PersonId == writer.PersonId ) )
                .ToList(),
            Next = isEnd ? null : AfterMention( found.Last() ),
            PositionAfter = AfterMention
        };
    }

    private static JObject AfterMention( ChatAiFoundMessage found )
    {
        return new JObject { ["at"] = found.Message["created_at"], ["id"] = found.Message["id"] };
    }

    #endregion
}
