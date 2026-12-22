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

    #endregion

    #region Tool(s)

    /// <summary>
    /// Searches the messages the person can read, or lists those that mention them.
    /// </summary>
    /// <param name="query">The words to look for, or null with mentions.</param>
    /// <param name="mentionsMe">Whether to list the messages that mention the person instead.</param>
    /// <param name="personIdKey">The person who wrote them, or null for anyone.</param>
    /// <param name="conversationIdKey">The conversation to search, or null for all.</param>
    /// <param name="since">The earliest time, or null.</param>
    /// <param name="until">The latest time, or null.</param>
    /// <param name="cursor">Where the page before ended, or null.</param>
    /// <param name="limit">How many messages, or null for the usual number.</param>
    /// <returns>The messages, newest first.</returns>
    [Description( "Searches the chat messages the current person can read by their words, or lists the messages that mention the person. Newest first." )]
    [AgentPurpose( "Finds chat messages across conversations." )]
    [AgentUsage( "The search matches words, not meaning. Try another word when nothing is found." )]
    [AgentToolGuid( "67d98da7-aa24-450e-b501-c65a6b929e53" )]
    public Task<AgentToolResult> SearchMessages(
        [Description( "The words to look for, 2 to 200 characters and up to 8 words. Leave out only with mentionsMe." )] string query = null,
        [Description( "True to list the messages that mention the person, instead of searching for words." )] bool mentionsMe = false,
        [Description( "The IdKey of the person who wrote the messages." )] string personIdKey = null,
        [Description( "The IdKey of the only conversation to look in." )] string conversationIdKey = null,
        [Description( "Only messages sent at or after this time." )] DateTime? since = null,
        [Description( "Only messages sent before this time." )] DateTime? until = null,
        [Description( "The nextCursor of the page before, with the same other arguments." )] string cursor = null,
        [Description( "How many messages, 1 to 50. The default is 20." )] int? limit = null )
    {
        return RunAsync( "searched_messages", BoundLimit( limit ), conversationIdKey, async reading =>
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

            // Somebody who is withheld and somebody who does not exist wrote the same: nothing.
            var isNobody = personIdKey.IsNotNullOrWhiteSpace() && writer == null;
            var page = isNobody
                ? (Messages: new System.Collections.Generic.List<ChatAiMessage>(), Next: null)
                : await FillPageAsync( reading, size, start, position => mentionsMe
                    ? ReadMentionsAsync( reading, writer, since, until, position )
                    : ReadSearchAsync( reading, words, writer, since, until, position ) );

            reading.GivenCount = page.Messages.Count;

            return Success( new ChatMessageListResult
            {
                Messages = page.Messages.Select( m => ChatMessageResult.From( m, true ) ).ToList(),
                NextCursor = SealCursor( nameof( SearchMessages ), arguments, page.Next ),
                Notice = ChatAiFilter.WithheldNotice
            } );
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

        if ( words.Length < 2 || words.Length > MaxQueryLength || words.Split( ' ' ).Length > MaxQueryWords )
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
        }, ConversationNotFound );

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
