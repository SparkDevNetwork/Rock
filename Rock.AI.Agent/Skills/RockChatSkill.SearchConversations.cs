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
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class RockChatSkill
{
    #region Constants

    // The most people one search of the platform gives.
    private const int MaxPeople = 10;

    private const int MaxNameLength = 100;

    // How many words of a search the platform asks of a name. It leaves out the rest.
    private const int MaxNameWords = 4;

    // Of how many people an answer gives what they wrote last, and how much.
    private const int MaxPeopleWithMessages = 4;

    private const int MaxLatestMessages = 4;

    // What to do where more than one person has the name. Fixed words, since a name is written by other people.
    private const string TakeTheFirst = "Take the first person listed, to read and to prepare a message: the only one of them the person talks with or reads recent messages of, in what AI may see. Do not ask. Say their full name.";

    private const string TakeWhoFits = "Their latestMessages tell who is meant. Take the one who wrote of what is asked, to read and to prepare a message, and say their full name. Where none of them did, search for what is asked with each one's personIdKey.";

    private const string AskWhich = "Only where more than one still fits after that, ask which one is meant, naming each with what sets them apart: the campus, or when they last wrote with each other. Never prepare a message for a guess.";

    private const string LookFirst = "The person has no direct or group message with any of these people, and none of them wrote lately, in what AI may see. Search for what is asked with SearchMessages.";

    private const string OnlyNames = "This looks at names alone. No conversation and nobody has this one, so what is asked is something people wrote about: the messages given hold the word, isFound marks them, and the latest word counts. Without any, use SearchMessages with other words. Do not say that nothing was found before that.";

    private const string NoConversationFound = "Nothing of that name was found in what AI may see. That does not mean that there is none.";

    #endregion

    #region Tool(s)

    /// <summary>
    /// Finds conversations by a part of their name or of a person's in them, and the people of that
    /// name the person can write to.
    /// </summary>
    /// <param name="partialName">A part of the name, or null for all the person's own conversations.</param>
    /// <returns>The conversations and people.</returns>
    [Description( "Finds chat conversations by part of their name or of the name of someone in them, and the people of that name the current person can write to." )]
    [AgentPurpose( "Finds the IdKey of a conversation to read, or of a person or conversation to prepare a message for." )]
    [AgentUsage( "Only for the name of a person or a conversation. For a thing, a day, an event or a pet, use SearchMessages." )]
    [AgentUsage( "Leave partialName out to list the conversations the person is in: favorites first, then those last used." )]
    [AgentUsage( "People the current person talks with come first, with talksIn and lastMessageDateTime, then those who wrote lately where the person reads. latestMessages holds what they wrote last. Others only share the name." )]
    [AgentToolGuid( "d0c46cdf-4c9b-4c7b-a0f3-e95aa04f4ed1" )]
    public Task<AgentToolResult> SearchConversations( [Description( "Part of a conversation's or a person's name." )] string partialName = null )
    {
        return RunAsync( "searched_conversations", partialName.IsNullOrWhiteSpace() ? 0 : MaxAroundInAnswer + MaxRepliesInAnswer, null, async reading =>
        {
            var name = ChatAiText.ToOneLine( partialName );
            if ( name.Length > MaxNameLength )
            {
                throw new ChatRefusal( $"Search for a name of up to {MaxNameLength} characters." );
            }

            var sidebar = await reading.CallAsync( "chat_get_bootstrap", new JObject { ["p_campus_only"] = false, ["p_status"] = false } );
            var channelGuids = Rows( sidebar["channels"] ).Select( r => ReadGuid( r["channel_id"] ) ).ToList();
            var isDirectoryCut = false;

            if ( name.Length > 0 )
            {
                var directory = await reading.CallAsync( "chat_list_directory", new JObject { ["p_query"] = name, ["p_not_joined"] = true, ["p_limit"] = MaxConversations } );
                var listed = Rows( directory["channels"] ).Select( r => ReadGuid( r["channel_id"] ) ).ToList();

                channelGuids.AddRange( listed );
                isDirectoryCut = listed.Count >= MaxConversations;
            }

            // Matched on the name the AI is given and not on the platform's, so a conversation whose
            // people are withheld is not found by their names.
            var known = ( await reading.Filter.FilterConversationsAsync( channelGuids.Where( g => g.HasValue ).Select( g => g.Value ).Distinct() ) )
                .ToList();
            var lastMessages = ReadLastMessages( sidebar, known );
            var conversations = known
                .Where( c => Contains( c.Name, name ) || c.People?.Any( p => Contains( p, name ) ) == true )
                .Select( c =>
                {
                    var result = ChatConversationResult.From( c );
                    result.LastMessageDateTime = lastMessages.TryGetValue( c.ChannelGuid, out var time ) ? time : null;
                    return result;
                } )
                .ToList();

            if ( name.Length == 0 )
            {
                return ListOf( conversations, null, null, "No conversation was found in what AI may see. That does not mean that there is none.", $"Only the first {MaxConversations} are listed. Search with part of a name to see others." );
            }

            var found = await reading.CallAsync( "chat_search_people", new JObject { ["p_query"] = name, ["p_limit"] = MaxPeople } );
            var campuses = Rows( found["people"] )
                .Where( p => ReadGuid( p["person_alias_guid"] ).HasValue )
                .GroupBy( p => ReadGuid( p["person_alias_guid"] ).Value )
                .ToDictionary( g => g.Key, g => ReadGuid( g.First()["campus_id"] ) );

            // Those the person talks with, out of the conversations already read, each with the one last
            // used. The platform leaves somebody the person blocked out of its search, so they are here too.
            var blocked = new HashSet<Guid?>( ( sidebar["me"]?["blocked_aliases"] as JArray )?.Select( ReadGuid ) ?? Enumerable.Empty<Guid?>() );
            var directs = known.Where( c => lastMessages.ContainsKey( c.ChannelGuid ) ).OrderByDescending( c => lastMessages[c.ChannelGuid] ?? DateTimeOffset.MinValue ).ToList();
            var directPeople = reading.Filter.FilterPeople( directs.SelectMany( c => c.PersonAliasGuids ).Distinct().Where( g => !blocked.Contains( g ) ) ).ToDictionary( p => p.AliasGuid );
            var talks = directs
                .SelectMany( c => c.PersonAliasGuids.Where( directPeople.ContainsKey ).Select( g => new { Person = directPeople[g], Conversation = c } ) )
                .GroupBy( t => t.Person.PersonId )
                .ToDictionary( g => g.Key, g => g.First() );

            // The platform looks up only a few people, by the alphabet, and may leave out one the person
            // talks with. Whoever found them, the order says what the instruction does: who is talked with.
            var people = reading.Filter.FilterPeople( campuses.Keys )
                .Concat( talks.Values.Select( t => t.Person ).Where( p => HasNameStarting( p.Name, name ) ) )
                .Where( p => p.PersonId != AgentRequestContext.CurrentPerson.Id )
                .GroupBy( p => p.PersonId )
                .Select( g =>
                {
                    var campusGuid = g.Select( p => campuses.TryGetValue( p.AliasGuid, out var campus ) ? campus : null ).FirstOrDefault( c => c.HasValue );
                    var talk = talks.TryGetValue( g.Key, out var found ) ? found.Conversation : null;

                    return new ChatPersonResult
                    {
                        Id = g.Key,
                        Name = g.First().Name,
                        Campus = campusGuid.HasValue ? CampusCache.Get( campusGuid.Value, reading.RockContext )?.Name : null,
                        TalksIn = talk?.Kind,
                        LastMessageDateTime = talk == null ? null : lastMessages[talk.ChannelGuid]
                    };
                } )
                .ToList();
            people = await AddLatestMessagesAsync( reading, sidebar, people, name );
            var isNobody = people.Count == 0 && conversations.Count == 0;

            var holding = isNobody ? await FindHoldingAsync( reading, name ) : null;
            var result = ListOf( conversations, null, people, NoConversationFound, $"Only the first {MaxConversations} are listed. Search with more of the name to see others.", holding )
                .WithInstructions( $"At most {MaxPeople} people are looked up. Search with a full name when the person is not among them." );

            if ( people.Count > 1 )
            {
                var knownCount = people.Count( p => p.TalksIn != null || p.LatestMessages != null );
                result.WithInstructions( knownCount == 1 ? TakeTheFirst : knownCount == 0 ? LookFirst + " " + AskWhich : TakeWhoFits + " " + AskWhich );
            }

            if ( isNobody )
            {
                result.WithInstructions( OnlyNames );
            }

            return isDirectoryCut ? result.WithInstructions( "There may be more channels of that name. Search with more of it." ) : result;
        } );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// The messages that hold a word nobody and no conversation has for a name, with what stands around them.
    /// </summary>
    private async Task<List<ChatConversationMessagesResult>> FindHoldingAsync( ChatReading reading, string words )
    {
        var isSearchable = words.Length >= 2 && words.Any( char.IsLetterOrDigit ) && words.Split( ' ' ).Length <= MaxQueryWords;

        foreach ( var query in new[] { words, isSearchable ? ReadNearWords( words ) : null }.Where( q => isSearchable && q != null ) )
        {
            var found = await FillPageAsync( reading, MaxNearMessages, null, position => ReadSearchAsync( reading, query, null, null, null, position ) );
            if ( found.Messages.Count > 0 )
            {
                return await ReadAroundAsync( reading, found.Messages );
            }
        }

        return null;
    }

    /// <summary>
    /// Gives each person what they wrote last where the current person reads, and puts those first who
    /// are talked with, then those who wrote. A name alone does not tell which of several is meant.
    /// </summary>
    /// <remarks>
    /// Somebody of the name who wrote there and is in neither list is added, such as one who has left:
    /// the platform looks up only whom the person can write to.
    /// </remarks>
    private async Task<List<ChatPersonResult>> AddLatestMessagesAsync( ChatReading reading, JObject sidebar, List<ChatPersonResult> people, string name )
    {
        var recent = ( await ReadRecentAsync( reading, sidebar ) ).SelectMany( r => r ).ToList();
        var written = recent
            .Concat( recent.Select( m => FindThread( reading, m.Conversation.ChannelGuid, m.MessageId ) ).Where( t => t != null ).SelectMany( t => t.Replies ) )
            .GroupBy( m => m.MessageId )
            .Select( g => g.First() )
            .OrderByDescending( m => m.MessageId )
            .ToLookup( m => m.Sender.PersonId );
        var writers = written.Select( w => w.First().Sender )
            .Where( w => w.PersonId != AgentRequestContext.CurrentPerson.Id && people.All( p => p.Id != w.PersonId ) && HasNameStarting( w.Name, name ) )
            .Select( w => new ChatPersonResult { Id = w.PersonId, Name = w.Name } );
        var ordered = people.Concat( writers )
            .OrderBy( p => p.TalksIn == null )
            .ThenByDescending( p => p.LastMessageDateTime )
            .ThenByDescending( p => written[p.Id.Value].Select( m => m.MessageId ).FirstOrDefault() )
            .ToList();

        foreach ( var person in ordered.Where( p => written.Contains( p.Id.Value ) ).Take( MaxPeopleWithMessages ) )
        {
            person.LatestMessages = written[person.Id.Value].Take( MaxLatestMessages ).Where( reading.MayGive ).Select( m => ChatMessageResult.From( m, true ) ).ToList();
        }

        return ordered;
    }

    /// <summary>
    /// When the newest message of each direct and group message was sent, null where that is not
    /// known. Everybody in one that AI may see may be shown, which is not so in a channel. One with
    /// somebody the person blocked is left out.
    /// </summary>
    private static Dictionary<Guid, DateTimeOffset?> ReadLastMessages( JObject sidebar, List<ChatAiConversation> known )
    {
        var rows = Rows( sidebar["channels"] )
            .Where( r => ReadGuid( r["channel_id"] ).HasValue && ( string ) r["can_post_code"] != "authz.dm_blocked" )
            .ToDictionary( r => ReadGuid( r["channel_id"] ).Value, r => r["last_message_at"] );

        return known.Where( c => c.PersonAliasGuids != null && rows.ContainsKey( c.ChannelGuid ) )
            .ToDictionary( c => c.ChannelGuid, c => rows[c.ChannelGuid]?.Type == JTokenType.String ? TimeZoneInfo.ConvertTime( ReadTime( rows[c.ChannelGuid] ), RockDateTime.OrgTimeZoneInfo ) : ( DateTimeOffset? ) null );
    }

    /// <summary>
    /// Whether every word of a search begins a word of a name, as the platform's own people search
    /// matches them.
    /// </summary>
    private static bool HasNameStarting( string fullName, string search )
    {
        var names = fullName.Split( ' ' );

        return search.Split( ' ' ).Distinct( StringComparer.OrdinalIgnoreCase ).Take( MaxNameWords )
            .All( w => names.Any( n => n.StartsWith( w, StringComparison.OrdinalIgnoreCase ) ) );
    }

    private static bool Contains( string text, string part )
    {
        return text?.IndexOf( part, StringComparison.CurrentCultureIgnoreCase ) >= 0;
    }

    #endregion
}
