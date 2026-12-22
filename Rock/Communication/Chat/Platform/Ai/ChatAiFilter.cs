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
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Doors;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

using Group = Rock.Model.Group;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Builds what one call may give an AI out of what the platform answered. Every field is named
    /// here, so one the platform adds later is dropped until somebody lets it through.
    /// </summary>
    /// <remarks>
    /// Whose words may be given is decided from Rock's own people and rooms and not from the
    /// platform's answer, which knows nobody's age. Anyone Rock does not know to be an adult is left
    /// out wherever they appear, and nothing says that they were: a count, a gap or a sentence shown
    /// only then would tell that a child wrote there.
    /// </remarks>
    internal sealed class ChatAiFilter
    {
        #region Constants

        /// <summary>
        /// The sentence every reading answer carries, withheld words or not, so its presence tells
        /// nothing.
        /// </summary>
        internal const string WithheldNotice = "Some messages may not be shown.";

        /// <summary>
        /// Stands for a person who is mentioned and may not be named.
        /// </summary>
        internal const string UnnamedMention = "@someone";

        // A token the platform left as text because it named nobody in the room.
        private static readonly Regex MentionToken = new Regex( @"<@[^>\s]*>", RegexOptions.Compiled );

        #endregion Constants

        #region Fields

        private readonly bool _isPrivateAllowed;

        private readonly RockContext _rockContext;

        private readonly Func<List<Guid>, Task<Dictionary<Guid, List<Guid>>>> _readPastPeopleAsync;

        // Null for someone who is left out.
        private readonly Dictionary<Guid, ChatAiPerson> _people = new Dictionary<Guid, ChatAiPerson>();

        // Null for a room that is left out.
        private readonly Dictionary<Guid, ChatAiConversation> _conversations = new Dictionary<Guid, ChatAiConversation>();

        private readonly int _callerId;

        // Every alias a mention may name the caller by, read once where a message mentions anybody.
        private readonly Lazy<HashSet<Guid>> _callerAliasGuids;

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Creates the filter for one call.
        /// </summary>
        /// <param name="caller">The person whose AI is calling.</param>
        /// <param name="isPrivateAllowed">Whether the call may read direct messages, group messages and private channels.</param>
        /// <param name="readPastPeopleAsync">Asks the platform who was ever in each of these direct messages. One it does not know in full is left out of its answer.</param>
        /// <param name="rockContext">The context the people and rooms are read in.</param>
        internal ChatAiFilter( Person caller, bool isPrivateAllowed, Func<List<Guid>, Task<Dictionary<Guid, List<Guid>>>> readPastPeopleAsync, RockContext rockContext )
        {
            _readPastPeopleAsync = readPastPeopleAsync;
            _callerId = caller.Id;
            _isPrivateAllowed = isPrivateAllowed;
            _rockContext = rockContext;
            _callerAliasGuids = new Lazy<HashSet<Guid>>( () => new HashSet<Guid>( new PersonAliasService( _rockContext ).Queryable().Where( a => a.PersonId == _callerId ).Select( a => a.Guid ) ) );
        }

        #endregion Constructors

        #region Methods

        /// <summary>
        /// Builds the messages an AI may be given.
        /// </summary>
        /// <param name="found">The platform's messages, each with the room it is in.</param>
        /// <returns>The messages allowed, in the order given.</returns>
        internal async Task<List<ChatAiMessage>> FilterMessagesAsync( IEnumerable<ChatAiFoundMessage> found )
        {
            var list = found.Where( f => f?.Message != null ).ToList();

            await LoadConversationsAsync( list.Select( f => f.ChannelGuid ).Concat( list.Select( f => ReadGuid( ( f.Message["quoted"] as JObject )?["channel_id"] ) ?? Guid.Empty ) ) ).ConfigureAwait( false );
            LoadPeople( list.SelectMany( f => PeopleIn( f.Message ) ) );

            return list.Select( Build ).Where( m => m != null ).ToList();
        }

        /// <summary>
        /// The conversations an AI may be told of.
        /// </summary>
        /// <param name="channelGuids">The rooms the platform says the person can read.</param>
        /// <returns>The ones allowed, in the order given.</returns>
        internal async Task<List<ChatAiConversation>> FilterConversationsAsync( IEnumerable<Guid> channelGuids )
        {
            var list = channelGuids.ToList();
            await LoadConversationsAsync( list ).ConfigureAwait( false );

            return list.Select( g => Conversation( g ) ).Where( c => c != null ).ToList();
        }

        /// <summary>
        /// The people an AI may be told of.
        /// </summary>
        /// <param name="aliasGuids">The people, by any of their aliases.</param>
        /// <returns>The ones allowed, in the order given.</returns>
        internal List<ChatAiPerson> FilterPeople( IEnumerable<Guid> aliasGuids )
        {
            var list = aliasGuids.ToList();
            LoadPeople( list );

            return list.Select( FindPerson ).Where( p => p != null ).ToList();
        }

        /// <summary>
        /// Whether a message mentions the caller by name. One that mentions everybody does not.
        /// </summary>
        /// <param name="message">The message as the platform answered it.</param>
        /// <returns><c>true</c> where it does.</returns>
        internal bool IsCallerMentioned( JObject message )
        {
            return ( message["pieces"] as JArray )?.OfType<JObject>()
                .Where( p => ReadText( p["type"] ) == "mention" )
                .Select( p => ReadGuid( p["person_alias_guid"] ) )
                .Any( g => g.HasValue && _callerAliasGuids.Value.Contains( g.Value ) ) == true;
        }

        #endregion Methods

        #region Messages

        private ChatAiMessage Build( ChatAiFoundMessage found )
        {
            var message = found.Message;
            var conversation = Conversation( found.ChannelGuid );
            var sender = FindPerson( ReadGuid( message["person_alias_guid"] ) );
            var id = ReadLong( message["id"] );

            if ( conversation == null || sender == null || !id.HasValue || !IsLive( message ) || ReadText( message["message_type"] ) != "text" )
            {
                return null;
            }

            var built = new ChatAiMessage
            {
                MessageId = id.Value,
                ThreadMessageId = ReadLong( message["parent_id"] ),
                IsShownInConversation = IsTrue( message["shown_in_channel"] ),
                Conversation = conversation,
                Sender = sender,
                IsOwn = sender.PersonId == _callerId,
                IsCallerMentioned = IsCallerMentioned( message ),
                SentDateTime = ReadTime( message["created_at"] ),
                Text = ReadWords( message ),
                Quote = BuildQuote( message["quoted"] as JObject ),
                FileNames = ReadFileNames( message["attachments"] ),
                HasReplies = ( message["repliers"] as JArray )?.OfType<JObject>().Any( r => FindNamed( r ) != null ) == true,
                IsAnswered = ReadLong( message["reply_count"] ) > 0
            };

            // One left with nothing, such as a forward of words that are withheld, is left out whole
            // rather than shown as a gap.
            return built.Text.Length > 0 || built.Quote != null || built.FileNames.Count > 0 ? built : null;
        }

        private ChatAiQuote BuildQuote( JObject quoted )
        {
            var sender = quoted == null ? null : FindPerson( ReadGuid( quoted["person_alias_guid"] ) );
            if ( sender == null || !IsLive( quoted ) || !IsQuoteSourceAllowed( quoted ) )
            {
                return null;
            }

            var words = ReadWords( quoted );
            return words.Length > 0 ? new ChatAiQuote { Sender = sender, Text = words } : null;
        }

        /// <summary>
        /// Whether the room the quoted words come from may be read by this call. Words carried over
        /// from another room follow that room's rules and not the ones of the room they now stand in.
        /// </summary>
        private bool IsQuoteSourceAllowed( JObject quoted )
        {
            // An ordinary quote is of the same room. Only a copy says what kind it is.
            if ( ReadText( quoted["kind"] ) == null )
            {
                return true;
            }

            // The platform names the source to a person who is in it, and gives only its name to
            // anyone else while it is a public channel. A copy with neither came from a private room.
            var source = ReadGuid( quoted["channel_id"] );
            return source.HasValue ? Conversation( source.Value ) != null : ReadText( quoted["room_name"] ) != null;
        }

        private static bool IsLive( JObject message )
        {
            return ReadText( message["deleted_at"] ) == null
                && ReadText( message["visibility"] ) == "visible"
                && !IsTrue( message["blocked"] )
                && !IsTrue( message["sender_is_bot"] );
        }

        /// <summary>
        /// The words of a message as a person reads them, with each mention as a name.
        /// </summary>
        private string ReadWords( JObject message )
        {
            var words = new StringBuilder();

            if ( message["pieces"] is JArray pieces )
            {
                foreach ( var piece in pieces.OfType<JObject>() )
                {
                    words.Append( ReadPiece( piece ) );
                }
            }
            else
            {
                // A message with no pieces is one plain text.
                words.Append( ReadText( message["body"] ) );
            }

            return ChatAiText.RemoveInvisible( MentionToken.Replace( words.ToString(), UnnamedMention ) );
        }

        private string ReadPiece( JObject piece )
        {
            var text = ReadText( piece["text"] ) ?? string.Empty;

            switch ( ReadText( piece["type"] ) )
            {
                case "mention":
                    if ( IsTrue( piece["all"] ) )
                    {
                        return "@all";
                    }

                    var person = FindNamed( piece );
                    return person != null ? "@" + person.Name : UnnamedMention;

                case "link":
                    // The address beside its label, so a label cannot pass for another address.
                    var url = ReadText( piece["url"] );
                    return url == null || url == text ? text : $"{text} ({url})";

                default:
                    return text;
            }
        }

        private static List<string> ReadFileNames( JToken attachments )
        {
            return ( attachments as JArray )?.OfType<JObject>()
                .Select( a => ChatAiText.RemoveInvisible( ReadText( a["name"] ) ) )
                .Where( n => n.Length > 0 )
                .ToList() ?? new List<string>();
        }

        private static IEnumerable<Guid> PeopleIn( JObject message )
        {
            var quoted = message["quoted"] as JObject;
            var people = new[] { message["person_alias_guid"], quoted?["person_alias_guid"] }
                .Concat( Items( message["pieces"] ) )
                .Concat( Items( quoted?["pieces"] ) )
                .Concat( Items( message["repliers"] ) );

            return people.Select( ReadGuid ).Where( g => g.HasValue ).Select( g => g.Value );
        }

        private static IEnumerable<JToken> Items( JToken list )
        {
            return ( list as JArray )?.OfType<JObject>().Select( i => i["person_alias_guid"] ) ?? Enumerable.Empty<JToken>();
        }

        #endregion Messages

        #region People and rooms

        private ChatAiPerson FindPerson( Guid? aliasGuid )
        {
            return aliasGuid.HasValue && _people.TryGetValue( aliasGuid.Value, out var person ) ? person : null;
        }

        /// <summary>
        /// Someone the platform names inside a message. It names nobody the person blocked, which
        /// Rock does not know, so one without a name stays without one.
        /// </summary>
        private ChatAiPerson FindNamed( JObject named )
        {
            return ReadText( named["nick_name"] ) != null || ReadText( named["last_name"] ) != null ? FindPerson( ReadGuid( named["person_alias_guid"] ) ) : null;
        }

        private ChatAiPerson FindPerson( Guid aliasGuid )
        {
            return FindPerson( ( Guid? ) aliasGuid );
        }

        private ChatAiConversation Conversation( Guid channelGuid )
        {
            return _conversations.TryGetValue( channelGuid, out var conversation ) ? conversation : null;
        }

        private void LoadPeople( IEnumerable<Guid> aliasGuids )
        {
            var missing = aliasGuids.Distinct().Where( g => !_people.ContainsKey( g ) ).ToList();
            if ( missing.Count == 0 )
            {
                return;
            }

            var aliases = new PersonAliasService( _rockContext ).Queryable().AsNoTracking()
                .Where( a => missing.Contains( a.Guid ) )
                .Select( a => new { a.Guid, a.Person } )
                .ToList();
            var botPersonIds = ReadBotPersonIds( aliases.Select( a => a.Person.Id ) );

            foreach ( var guid in missing )
            {
                var person = aliases.FirstOrDefault( a => a.Guid == guid )?.Person;
                _people[guid] = MayBeShown( person, botPersonIds ) ? new ChatAiPerson { PersonId = person.Id, AliasGuid = guid, Name = ChatAiText.ToOneLine( person.FullName ) } : null;
            }
        }

        private async Task LoadConversationsAsync( IEnumerable<Guid> channelGuids )
        {
            var missing = channelGuids.Distinct().Where( g => !_conversations.ContainsKey( g ) ).ToList();
            if ( missing.Count == 0 )
            {
                return;
            }

            var directTypeId = GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() );
            var groups = new GroupService( _rockContext ).Queryable().AsNoTracking()
                .Where( g => missing.Contains( g.Guid ) )
                .ToList();

            var directIds = groups.Where( g => g.GroupTypeId == directTypeId ).Select( g => g.Id ).ToList();

            // Every row Rock has, one of somebody who left among them where it kept it.
            var members = directIds.Count == 0 || !_isPrivateAllowed
                ? new List<DirectMember>()
                : new GroupMemberService( _rockContext ).AsNoFilter().AsNoTracking()
                    .Where( m => directIds.Contains( m.GroupId ) )
                    .Select( m => new DirectMember { GroupId = m.GroupId, Person = m.Person, IsCurrent = !m.IsArchived && m.GroupMemberStatus == GroupMemberStatus.Active } )
                    .ToList();
            var botPersonIds = ReadBotPersonIds( members.Select( m => m.Person.Id ) );

            // Withheld whole when one person in it may not be shown: the others' half of it tells
            // what they wrote.
            var openDirects = groups
                .Where( g => directIds.Contains( g.Id ) && members.Any( m => m.GroupId == g.Id ) && members.Where( m => m.GroupId == g.Id ).All( m => MayBeShown( m.Person, botPersonIds ) ) )
                .Select( g => g.Guid )
                .ToList();

            // A child who left still wrote to the others and they to them, and Rock may have deleted
            // the child's row. Only the platform, which holds the words, knows who was ever there.
            var pastPeople = openDirects.Count == 0 ? new Dictionary<Guid, List<Guid>>() : await _readPastPeopleAsync( openDirects ).ConfigureAwait( false );
            LoadPeople( pastPeople.Values.SelectMany( p => p ) );
            openDirects.RemoveAll( g => !pastPeople.TryGetValue( g, out var past ) || past.Any( p => FindPerson( p ) == null ) );

            foreach ( var guid in missing )
            {
                var group = groups.FirstOrDefault( g => g.Guid == guid );
                _conversations[guid] = group == null
                    ? null
                    : group.GroupTypeId == directTypeId
                        ? openDirects.Contains( guid ) ? BuildDirect( group, members.Where( m => m.GroupId == group.Id ) ) : null
                        : BuildChannel( group );
            }
        }

        private ChatAiConversation BuildChannel( Group group )
        {
            var isPrivate = !group.GetIsChatChannelPublic() && !group.GetIsChatChannelAlwaysShown();

            return isPrivate && !_isPrivateAllowed
                ? null
                : new ChatAiConversation { GroupId = group.Id, ChannelGuid = group.Guid, Kind = ChatAiConversation.ChannelKind, Name = ChatAiText.ToOneLine( group.Name ), IsPrivate = isPrivate };
        }

        private ChatAiConversation BuildDirect( Group group, IEnumerable<DirectMember> members )
        {
            var others = members.Where( m => m.IsCurrent && m.Person.Id != _callerId )
                .Select( m => m.Person )
                .GroupBy( p => p.Id )
                .Select( g => g.First() )
                .OrderBy( p => p.NickName )
                .ThenBy( p => p.LastName )
                .ToList();
            var isNamed = group.Name.IsNotNullOrWhiteSpace() && group.Name != ChatDoorHelper.DirectMessageName;
            var isPair = others.Count <= 1;

            return new ChatAiConversation
            {
                GroupId = group.Id,
                ChannelGuid = group.Guid,
                Kind = isPair ? ChatAiConversation.DirectMessageKind : ChatAiConversation.GroupMessageKind,
                Name = ChatAiText.ToOneLine( isPair && others.Count == 1 ? others[0].FullName : isNamed ? group.Name : others.Select( p => p.NickName ).ToList().AsDelimited( ", ", " and " ) ),
                People = others.Select( p => ChatAiText.ToOneLine( p.FullName ) ).ToList(),
                PersonAliasGuids = others.Where( p => p.PrimaryAliasGuid.HasValue ).Select( p => p.PrimaryAliasGuid.Value ).ToList(),
                IsPrivate = true
            };
        }

        private HashSet<int> ReadBotPersonIds( IEnumerable<int> personIds )
        {
            var ids = personIds.Distinct().ToList();

            return ids.Count == 0
                ? new HashSet<int>()
                : new HashSet<int>( new ChatBotService( _rockContext ).Queryable().Where( b => ids.Contains( b.PersonId ) ).Select( b => b.PersonId ) );
        }

        private static bool MayBeShown( Person person, HashSet<int> botPersonIds )
        {
            return ChatAiAccess.IsKnownAdult( person ) && !botPersonIds.Contains( person.Id );
        }

        #endregion People and rooms

        #region Reading

        private static string ReadText( JToken token )
        {
            return token?.Type == JTokenType.String ? ( string ) token : null;
        }

        private static Guid? ReadGuid( JToken token )
        {
            return Guid.TryParse( ReadText( token ), out var guid ) ? guid : ( Guid? ) null;
        }

        private static long? ReadLong( JToken token )
        {
            return token?.Type == JTokenType.Integer ? ( long ) token : ( long? ) null;
        }

        private static bool IsTrue( JToken token )
        {
            return token?.Type == JTokenType.Boolean && ( bool ) token;
        }

        private static DateTimeOffset ReadTime( JToken token )
        {
            return DateTimeOffset.TryParse( ReadText( token ), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time ) ? time : DateTimeOffset.MinValue;
        }

        #endregion Reading

        #region Support Classes

        private sealed class DirectMember
        {
            public int GroupId { get; set; }

            public Person Person { get; set; }

            public bool IsCurrent { get; set; }
        }

        #endregion Support Classes
    }

    /// <summary>
    /// One of the platform's messages, before it is decided whether an AI may be given it.
    /// </summary>
    internal sealed class ChatAiFoundMessage
    {
        /// <summary>
        /// Gets or sets the room it is in.
        /// </summary>
        public Guid ChannelGuid { get; set; }

        /// <summary>
        /// Gets or sets the message as the platform answered it.
        /// </summary>
        public JObject Message { get; set; }
    }

    /// <summary>
    /// One message as an AI is given it. Every field here is one the AI may see.
    /// </summary>
    internal sealed class ChatAiMessage
    {
        /// <summary>
        /// Gets or sets the message's id on the platform.
        /// </summary>
        public long MessageId { get; set; }

        /// <summary>
        /// Gets or sets the first message of the thread it is a reply in, or null. Whether that
        /// message may be given is not decided here, so an answer asks before it names it.
        /// </summary>
        public long? ThreadMessageId { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether it is a reply that also stands in the conversation,
        /// where it is read or unread with the messages around it.
        /// </summary>
        public bool IsShownInConversation { get; set; }

        /// <summary>
        /// Gets or sets the conversation it is in.
        /// </summary>
        public ChatAiConversation Conversation { get; set; }

        /// <summary>
        /// Gets or sets the writer.
        /// </summary>
        public ChatAiPerson Sender { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the person themselves wrote it.
        /// </summary>
        public bool IsOwn { get; set; }

        /// <summary>
        /// Gets or sets when it was sent.
        /// </summary>
        public DateTimeOffset SentDateTime { get; set; }

        /// <summary>
        /// Gets or sets its words, with mentions as names and invisible characters removed.
        /// </summary>
        public string Text { get; set; }

        /// <summary>
        /// Gets or sets the message it quotes or forwards, or null.
        /// </summary>
        public ChatAiQuote Quote { get; set; }

        /// <summary>
        /// Gets or sets the names of its files.
        /// </summary>
        public List<string> FileNames { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether someone the AI may be told of replied in its
        /// thread. No count, since a count would include the others.
        /// </summary>
        public bool HasReplies { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether anybody at all replied in its thread, somebody
        /// withheld included. It says whether to look for replies and is never given to an AI.
        /// </summary>
        public bool IsAnswered { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether it mentions the person by name.
        /// </summary>
        public bool IsCallerMentioned { get; set; }
    }

    /// <summary>
    /// The message another one quotes or forwards.
    /// </summary>
    internal sealed class ChatAiQuote
    {
        /// <summary>
        /// Gets or sets who wrote it.
        /// </summary>
        public ChatAiPerson Sender { get; set; }

        /// <summary>
        /// Gets or sets its words.
        /// </summary>
        public string Text { get; set; }
    }

    /// <summary>
    /// One conversation as an AI is given it. Every field here is one the AI may see.
    /// </summary>
    internal sealed class ChatAiConversation
    {
        internal const string ChannelKind = "channel";

        internal const string DirectMessageKind = "direct_message";

        internal const string GroupMessageKind = "group_message";

        /// <summary>
        /// Gets or sets the Rock group it is.
        /// </summary>
        public int GroupId { get; set; }

        /// <summary>
        /// Gets or sets the conversation on the platform.
        /// </summary>
        public Guid ChannelGuid { get; set; }

        /// <summary>
        /// Gets or sets whether it is a channel, a direct message or a group message.
        /// </summary>
        public string Kind { get; set; }

        /// <summary>
        /// Gets or sets its name as the person sees it.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the other people in a direct or group message, or null for a channel.
        /// </summary>
        public List<string> People { get; set; }

        /// <summary>
        /// Gets or sets the same people by their aliases, or null for a channel. Used to know them
        /// again and never given to an AI.
        /// </summary>
        public List<Guid> PersonAliasGuids { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether only its members can read it.
        /// </summary>
        public bool IsPrivate { get; set; }
    }

    /// <summary>
    /// One person as an AI is told of them.
    /// </summary>
    internal sealed class ChatAiPerson
    {
        /// <summary>
        /// Gets or sets the person.
        /// </summary>
        public int PersonId { get; set; }

        /// <summary>
        /// Gets or sets the alias they were found by.
        /// </summary>
        public Guid AliasGuid { get; set; }

        /// <summary>
        /// Gets or sets their name.
        /// </summary>
        public string Name { get; set; }
    }
}
