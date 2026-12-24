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

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Session
{
    /// <summary>
    /// Whom the organization's own rules keep out of chat: who may not view the page that holds chat,
    /// and, where there is a minimum age, who is under it or is marked as a child with no known age.
    /// </summary>
    /// <remarks>
    /// Anybody else whose age Rock does not know is not kept out. They may not enter until they give
    /// a birthdate, and until then others find them, write to them and have them alerted like anybody.
    /// One rule, asked by sessions, by the doors and by the list the platform is given for where it
    /// acts for somebody with no sign-in: a scheduled message, an alert, a search. The list says who
    /// is kept out and never why. Beside it goes who owes a birthdate, so that a phone or browser they
    /// used chat on before shows them no more alerts, which hold the words of a message.
    /// </remarks>
    internal static class ChatKeptOut
    {
        #region Methods

        /// <summary>
        /// Whether the rules let one person enter now.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>Ok, or why they may not.</returns>
        internal static ChatMintGate Evaluate( Person person, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            // Before the age, so nobody is asked for a birthdate by a chat that is closed to them.
            return MayOpenChatPage( person, configuration, rockContext )
                ? ChatSessionHelper.EvaluateAge( person, configuration.MinimumAge )
                : ChatMintGate.NoPageAccess;
        }

        /// <summary>
        /// Whether somebody refused at this gate is kept out of chat, so that nobody writes to them
        /// there, or need only give their birthdate to enter.
        /// </summary>
        /// <param name="gate">What the gates answered about them.</param>
        /// <param name="person">The person.</param>
        /// <returns>True for every refusal, but where a birthdate is asked for only of a child.</returns>
        internal static bool IsKeptOut( ChatMintGate gate, Person person )
        {
            return IsKeptOut( gate, ChatSessionHelper.IsMarkedAsChild( person.AgeClassification, person.IsLockedAsChild ) );
        }

        private static bool IsKeptOut( ChatMintGate gate, bool isMarkedAsChild )
        {
            return gate == ChatMintGate.AgeVerificationRequired ? isMarkedAsChild : gate != ChatMintGate.Ok;
        }

        /// <summary>
        /// Whether the page that holds chat lets the person in, which is how an organization opens
        /// chat to some of its people only. It holds wherever chat is used, though the mobile app and
        /// a person's AI never show the page. Where chat has no page in Rock, nobody is limited by it.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="configuration">The organization's chat settings, which may name the page.</param>
        /// <param name="rockContext">The context the page is read in.</param>
        /// <returns>Whether they may use chat, as far as its page says.</returns>
        internal static bool MayOpenChatPage( Person person, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var page = ChatAddress.Page( configuration, rockContext, out _ );

            return page == null || page.IsAuthorized( Authorization.VIEW, person );
        }

        /// <summary>
        /// Everyone chat holds whom the rules keep out now, and everyone else who may not enter until
        /// they give a birthdate, by primary alias. Nobody is in both.
        /// </summary>
        /// <remarks>
        /// Reads the settings as saved now, not as its caller last knew them: a full sync takes
        /// minutes, and its list would otherwise undo one sent for a save made meanwhile.
        /// </remarks>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>
        /// Both lists whole, empty where the rules let everybody in, when they were read, and how many
        /// people nothing but the page keeps out, or null where the ban list is gone and nobody can say.
        /// </returns>
        internal static (DateTime ReadAtUtc, List<Guid> PersonAliasGuids, List<Guid> BirthDateOwedAliasGuids, int? KeptOutByPageCount) Read( RockContext rockContext )
        {
            // The database's clock, since two web servers' clocks differ, and taken before anything
            // is read, so a list is never called newer than what it says.
            var readAtUtc = DateTime.SpecifyKind( rockContext.Database.SqlQuery<DateTime>( "SELECT SYSUTCDATETIME()" ).Single(), DateTimeKind.Utc );
            var rules = new Rules( ChatPlatformConfigurationService.ReadSavedOrThrow( rockContext ), rockContext );

            if ( !rules.MayKeepAnybodyOut )
            {
                return (readAtUtc, new List<Guid>(), new List<Guid>(), 0);
            }

            var refused = RefusedOf( MembershipsInChat( rockContext ).Select( m => m.Person ), rules );

            return (readAtUtc,
                refused.Where( p => p.IsKeptOut ).Select( p => p.AliasGuid ).ToList(),
                refused.Where( p => !p.IsKeptOut ).Select( p => p.AliasGuid ).ToList(),
                CountKeptOutByPage( refused.Where( p => p.IsOnlyByPage ).Select( p => p.PersonId ).ToList(), rockContext ));
        }

        /// <summary>
        /// Whether chat holds the person, so that the list may name them.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>True where the full copy holds them.</returns>
        internal static bool IsInChat( int personId, RockContext rockContext )
        {
            return MembershipsInChat( rockContext ).Any( m => m.PersonId == personId );
        }

        /// <summary>
        /// Whether the rules refuse any of these people now, so that one of the lists names them.
        /// </summary>
        /// <param name="personAliasGuids">The people, by primary alias.</param>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>True where one of them or more may not enter.</returns>
        internal static bool IsAny( List<Guid> personAliasGuids, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            // An empty question is not asked of the database.
            var rules = new Rules( configuration, rockContext );

            return personAliasGuids.Any()
                && rules.MayKeepAnybodyOut
                && RefusedOf( new PersonService( rockContext ).Queryable( true, true ).Where( p => personAliasGuids.Contains( p.PrimaryAliasGuid.Value ) ), rules ).Any();
        }

        /// <summary>
        /// Whether the rules could keep anybody out, read from what Rock has cached. Where they could
        /// not, there is no list to change.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <returns>False where everybody is let in.</returns>
        internal static bool MayKeepAnybodyOut( ChatPlatformConfiguration configuration )
        {
            return new Rules( configuration, null ).MayKeepAnybodyOut;
        }

        /// <summary>
        /// Whether a security rule is one of those that say who may view the page that holds chat: on
        /// the page itself, or on what it takes its security from, a page over it or its site.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="entityTypeId">The type of what the rule is on.</param>
        /// <param name="entityId">What the rule is on, or null for the type itself.</param>
        /// <param name="action">What the rule is about.</param>
        /// <returns>True where it may change who is let in.</returns>
        internal static bool IsPageRule( ChatPlatformConfiguration configuration, int entityTypeId, int? entityId, string action )
        {
            return action == Authorization.VIEW
                && Authorities( ChatAddress.Page( configuration, out _ ) ).Any( a => a.TypeId == entityTypeId && a.Id == ( entityId ?? 0 ) );
        }

        #endregion Methods

        #region Private Methods

        /// <summary>
        /// The memberships of whoever the full copy holds, by its own rule (#Enrolled in
        /// spChat_SyncProjection), since being in a room is enough to be in chat.
        /// </summary>
        private static IQueryable<GroupMember> MembershipsInChat( RockContext rockContext )
        {
            // The marker counts even archived, because an enrolment is never withdrawn, and the mark
            // on a group says that chat was told of the room.
            var chatPeopleGuid = Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid();
            var staffListGuids = new List<Guid> { Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid() };

            return new GroupMemberService( rockContext ).Queryable( true, true )
                .Where( m => m.Group.Guid == chatPeopleGuid
                    || ( m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived
                        && ( m.Group.ChatChannelFirstEnabledDateTime.HasValue || staffListGuids.Contains( m.Group.Guid ) ) ) );
        }

        /// <summary>
        /// How many of the people only the page refuses are not on the ban list either.
        /// </summary>
        private static int? CountKeptOutByPage( List<int> personIds, RockContext rockContext )
        {
            // The page mostly keeps out nobody, and then the ban list is not read.
            if ( !personIds.Any() )
            {
                return 0;
            }

            var bannedIds = ChatSessionHelper.GetBannedPersonIds( rockContext )?.ToList();

            return bannedIds == null ? ( int? ) null : personIds.Except( bannedIds ).Count();
        }

        /// <summary>
        /// Whom of these people the rules do not let enter now, whether that keeps them out, and
        /// whether neither their age nor their record would without the page.
        /// </summary>
        private static List<(int PersonId, Guid AliasGuid, bool IsKeptOut, bool IsOnlyByPage)> RefusedOf( IQueryable<Person> people, Rules rules )
        {
            var inactiveId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE.AsGuid() );

            return people
                .Where( p => p.PrimaryAliasGuid.HasValue )
                .Select( p => new { p.Id, p.Guid, p.PrimaryAliasGuid, p.Age, p.AgeClassification, p.IsLockedAsChild, p.IsDeceased, p.RecordStatusValueId } )
                .Distinct()
                .ToList()
                .Select( p => new { Person = p, Gate = rules.Evaluate( p.Id, p.Guid, p.Age ) } )
                .Where( p => p.Gate != ChatMintGate.Ok )
                .Select( p =>
                {
                    var isMarkedAsChild = ChatSessionHelper.IsMarkedAsChild( p.Person.AgeClassification, p.Person.IsLockedAsChild );
                    var isOnlyByPage = p.Gate == ChatMintGate.NoPageAccess
                        && !IsKeptOut( rules.EvaluateAge( p.Person.Age ), isMarkedAsChild )
                        && ChatSessionHelper.RecordGate( new Person { IsDeceased = p.Person.IsDeceased, RecordStatusValueId = p.Person.RecordStatusValueId }, inactiveId ) == ChatMintGate.Ok;

                    return (p.Person.Id, p.Person.PrimaryAliasGuid.Value, IsKeptOut( p.Gate, isMarkedAsChild ), isOnlyByPage);
                } )
                .ToList();
        }

        /// <summary>
        /// The page and everything it takes its security from, in the order Rock asks them.
        /// </summary>
        private static IEnumerable<ISecured> Authorities( ISecured page )
        {
            // Rock gives up as far along, on a page that is over itself.
            const int farthest = 100;

            for ( var i = 0; page != null && i < farthest; i++ )
            {
                yield return page;
                page = page.ParentAuthority;
            }
        }

        #endregion Private Methods

        #region Support

        /// <summary>
        /// The rules as they stand, for asking about many people at once.
        /// </summary>
        /// <remarks>
        /// Rock's security answers alike for two people whom no rule names and who hold the same of the
        /// roles its rules name. So it is asked once for each such kind of person, however many people
        /// there are of it, and stays the only thing that reads its rules.
        /// </remarks>
        private sealed class Rules
        {
            private readonly int? _minimumAge;

            private readonly PageCache _page;

            private readonly HashSet<int> _namedPersonIds = new HashSet<int>();

            private readonly List<RoleCache> _roles = new List<RoleCache>();

            private readonly Dictionary<string, bool> _answers = new Dictionary<string, bool>();

            public Rules( ChatPlatformConfiguration configuration, RockContext rockContext )
            {
                _minimumAge = configuration.MinimumAge;
                _page = ChatAddress.Page( configuration, rockContext, out _ );

                // Only a church with no minimum age lets an unknown age enter, and no age is too young for it.
                MayKeepAnybodyOut = ChatSessionHelper.EvaluateAge( ( int? ) null, _minimumAge ) != ChatMintGate.Ok;

                if ( _page == null )
                {
                    return;
                }

                var isAnybodyRefused = false;
                foreach ( var rule in Authorities( _page ).SelectMany( a => Authorization.AuthRules( a.TypeId, a.Id, Authorization.VIEW ) ) )
                {
                    // One for everybody who signed in decides for whoever is left, so none after it does.
                    if ( rule.SpecialRole == SpecialRole.AllUsers || rule.SpecialRole == SpecialRole.AllAuthenticatedUsers )
                    {
                        break;
                    }

                    if ( rule.SpecialRole != SpecialRole.None )
                    {
                        continue;
                    }

                    isAnybodyRefused |= rule.AllowOrDeny != 'A';

                    if ( rule.PersonId.HasValue )
                    {
                        _namedPersonIds.Add( rule.PersonId.Value );
                    }

                    var role = rule.GroupId.HasValue ? RoleCache.Get( rule.GroupId.Value ) : null;
                    if ( role != null )
                    {
                        _roles.Add( role );
                    }
                }

                MayKeepAnybodyOut |= isAnybodyRefused || !MayViewPage( 0, Guid.NewGuid() );
            }

            /// <summary>
            /// Whether the rules could keep anybody out at all.
            /// </summary>
            public bool MayKeepAnybodyOut { get; }

            /// <summary>
            /// Whether the rules let this person enter now, as <see cref="ChatKeptOut.Evaluate"/> has
            /// it for one person.
            /// </summary>
            public ChatMintGate Evaluate( int personId, Guid personGuid, int? age )
            {
                return MayViewPage( personId, personGuid ) ? EvaluateAge( age ) : ChatMintGate.NoPageAccess;
            }

            /// <summary>
            /// What the minimum age alone says.
            /// </summary>
            public ChatMintGate EvaluateAge( int? age )
            {
                return ChatSessionHelper.EvaluateAge( age, _minimumAge );
            }

            private bool MayViewPage( int personId, Guid personGuid )
            {
                if ( _page == null )
                {
                    return true;
                }

                var kind = new string( _roles.Select( r => r.IsPersonInRole( personGuid ) ? '1' : '0' ).ToArray() )
                    + ( _namedPersonIds.Contains( personId ) ? " " + personId : string.Empty );

                if ( !_answers.TryGetValue( kind, out var isLetIn ) )
                {
                    // Rock's security reads nothing else of a person.
                    _answers[kind] = isLetIn = _page.IsAuthorized( Authorization.VIEW, new Person { Id = personId, Guid = personGuid } );
                }

                return isLetIn;
            }
        }

        #endregion Support
    }
}
