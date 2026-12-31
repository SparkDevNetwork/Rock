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
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Security.Claims;
using System.Security.Principal;
using System.Threading.Tasks;

using Microsoft.IdentityModel.Tokens;

using Rock.AI.Agent;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Reporting;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Rest.Chat;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Session
{
    /// <summary>
    /// Gates a person, mints a short-lived ES256 church token, writes the
    /// Chat People marker on first open, and records a birthdate chat asked for.
    /// </summary>
    /// <remarks>
    /// A chat block makes one call here per thing it answers, so the rules live in this
    /// assembly, where the unit tests reach them, rather than in the blocks assembly, where a
    /// rule could be removed with every test green.
    /// </remarks>
    internal static class ChatSessionHelper
    {
        #region Constants

        /// <summary>
        /// Lifetime of a church token, in minutes.
        /// </summary>
        public const int ChurchTokenLifetimeMinutes = 5;

        /// <summary>
        /// Scope claim on a person church token.
        /// </summary>
        public const string PersonScope = "chat.session";

        /// <summary>
        /// Scope claim on a sync church token.
        /// </summary>
        public const string SyncScope = "sync";

        /// <summary>
        /// The cookie the Chat block keeps this browser's push token in, which sign-out reads.
        /// </summary>
        public const string PushCookieName = "rock_chat_push";

        /// <summary>
        /// The next rendered page consumes this flag to dismiss existing chat alerts.
        /// </summary>
        internal const string DismissCookieName = "rock_chat_dismiss";

        /// <summary>
        /// Rock writes the current owner's primary alias and sign-in lifetime.
        /// Chat keeps only this owner's drafts and requires a kept login for push.
        /// </summary>
        public const string SignedInCookieName = "rock_chat_signed_in";

        /// <summary>
        /// The one part of Chat settings a link may open at, as the ChatSettings page parameter
        /// and the chat both spell it: Notifications, where a missed-message email is turned off.
        /// </summary>
        public const string NotificationsSettingsSection = "notifications";

        /// <summary>
        /// How long somebody's first page may wait until chat holds them. Past it the page opens and
        /// asks for itself.
        /// </summary>
        private static readonly TimeSpan FirstVisitWait = TimeSpan.FromSeconds( 2 );

        /// <summary>
        /// How long a birthdate waits for another save of the same person's, sent at the same time.
        /// Longer than a save takes. An estimate.
        /// </summary>
        private static readonly TimeSpan BirthdateWait = TimeSpan.FromSeconds( 5 );

        /// <summary>
        /// The first year Rock's date pickers offer, the web's birthdate prompt included.
        /// </summary>
        private const int FirstBirthYear = 1900;

        /// <summary>
        /// How long a page that asks whether chat holds its person is kept waiting.
        /// </summary>
        private static readonly TimeSpan EnsurePersonWait = TimeSpan.FromSeconds( 10 );

        /// <summary>
        /// The chat block's setting that narrows the directory, the people search and the rooms
        /// pinned for everyone to the person's campus. The mobile app, which shows no block, is
        /// given the same setting.
        /// </summary>
        internal const string CampusFilterAttributeKey = "FilterSharedChannelsByCampus";

        #endregion Constants

        #region Methods

        /// <summary>
        /// Runs the session gates in order and fails closed. Does not mint.
        /// </summary>
        /// <param name="person">The Rock person opening chat, or null if unsigned in.</param>
        /// <param name="context">The church settings, and the people the DM Access Data View resolved to.</param>
        /// <param name="rockContext">Used for Ban List and record-status lookups.</param>
        /// <returns>The gate outcome, with no token.</returns>
        public static ChatMintResult Evaluate( Person person, ChatSessionContext context, RockContext rockContext )
        {
            if ( rockContext == null )
            {
                throw new ArgumentNullException( nameof( rockContext ),
                    "The record status and ban gates read the database, so a caller that passes no context would be granted a token that neither gate had looked at." );
            }

            context = context ?? new ChatSessionContext();
            var configuration = context.Configuration ?? new ChatPlatformConfiguration();

            if ( person == null || person.Id <= 0 )
            {
                return Fail( ChatMintGate.SignInRequired );
            }

            // Before anything about the person, so nobody is told they are banned from a chat that is off.
            if ( !configuration.IsOpenToPeople )
            {
                return Fail( WhyNotOpen( configuration ) );
            }

            // A bot's person posts only through the Chat Bots page and the send action, each
            // under the sync credential after its own check, so no session is ever minted for it,
            // whatever its record says. Asked through the unique index on the bot's person.
            if ( new ChatBotService( rockContext ).IsBotPerson( person.Id ) )
            {
                return Fail( ChatMintGate.Bot );
            }

            var recordGate = EvaluateRecord( person, rockContext );
            if ( recordGate != ChatMintGate.Ok )
            {
                return Fail( recordGate );
            }

            var isOnBanList = IsOnBanList( person, rockContext );
            if ( !isOnBanList.HasValue )
            {
                return Fail( ChatMintGate.GateUnavailable );
            }

            if ( isOnBanList.Value )
            {
                return Fail( ChatMintGate.Banned );
            }

            if ( !person.PrimaryAliasGuid.HasValue )
            {
                return Fail( ChatMintGate.NoPrimaryAlias );
            }

            // Last, so somebody asked for a birthdate is refused for nothing else.
            var rulesGate = ChatKeptOut.Evaluate( person, configuration, rockContext );
            if ( rulesGate != ChatMintGate.Ok )
            {
                return Fail( rulesGate );
            }

            return new ChatMintResult
            {
                Gate = ChatMintGate.Ok,
                PersonAliasGuid = person.PrimaryAliasGuid,
                TenantId = configuration.TenantId,
                CanStartDm = CanStartDirectMessage( person, context )
            };
        }

        /// <summary>
        /// Why chat is open to nobody.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <returns>The gate everybody is refused at.</returns>
        private static ChatMintGate WhyNotOpen( ChatPlatformConfiguration configuration )
        {
            switch ( configuration.State )
            {
                case ChatState.Off:
                case ChatState.Closing:
                    return ChatMintGate.ChatOff;

                // Once chat was closed, somebody has used it, and it stays off for them until it opens.
                case ChatState.Opening:
                    return configuration.DoorEpoch > 0 ? ChatMintGate.ChatOff : ChatMintGate.NotConfigured;

                case ChatState.Ended:
                    return ChatMintGate.ChatEnded;

                case ChatState.Paused:
                case ChatState.Unreadable:
                    return ChatMintGate.ChatPaused;

                default:
                    return ChatMintGate.NotConfigured;
            }
        }

        /// <summary>
        /// Evaluates the gates and, if they pass, signs a person church token.
        /// </summary>
        /// <param name="person">The Rock person opening chat.</param>
        /// <param name="context">The church settings, and the people the DM Access Data View resolved to.</param>
        /// <param name="rockContext">Used for Ban List and record-status lookups.</param>
        /// <returns>A signed token on success, or the failing gate with no token and no exception text.</returns>
        public static ChatMintResult TryMintChurchToken( Person person, ChatSessionContext context, RockContext rockContext )
        {
            var result = Evaluate( person, context, rockContext );
            if ( result.Gate != ChatMintGate.Ok )
            {
                return result;
            }

            return Sign( result, context.Configuration, PersonScope, person.PrimaryAliasGuid );
        }

        /// <summary>
        /// Signs a sync-scope church token. No person gates.
        /// </summary>
        /// <param name="context">The church settings, and the people the DM Access Data View resolved to.</param>
        /// <returns>A signed token on success, or NotConfigured / InvalidKey with no exception text.</returns>
        public static ChatMintResult TryMintSyncToken( ChatSessionContext context )
        {
            var configuration = context?.Configuration ?? new ChatPlatformConfiguration();
            // Everything Rock sends as the church is signed here, so this is where a Rock that may be
            // a copy is stopped.
            if ( !configuration.MaySync )
            {
                return Fail( configuration.IsSyncKept ? ChatMintGate.GateUnavailable : ChatMintGate.NotConfigured );
            }

            var result = new ChatMintResult
            {
                Gate = ChatMintGate.Ok,
                TenantId = configuration.TenantId
            };

            // The platform exchanges a sync token as it does a person's and refuses one with no
            // subject. No person stands behind a sync, so the church itself is the subject.
            return Sign( result, configuration, SyncScope, configuration.TenantId );
        }

        /// <summary>
        /// Evaluates the gates and, if they pass, writes one Chat People marker
        /// on first open. Later opens write none. A failed gate enrols nobody.
        /// </summary>
        /// <param name="person">The Rock person opening chat.</param>
        /// <param name="context">The church settings, and the people the DM Access Data View resolved to.</param>
        /// <param name="rockContext">Used for gates and the marker write.</param>
        /// <returns>The gate outcome. Marker insert is a side effect on success.</returns>
        public static ChatMintResult EnsureEnrollment( Person person, ChatSessionContext context, RockContext rockContext )
        {
            var result = StageEnrollment( person, context, rockContext );
            if ( result.IsNewlyEnrolled )
            {
                rockContext.SaveChanges();
            }

            return result;
        }

        /// <summary>
        /// Enrols a person as <see cref="EnsureEnrollment"/> does, unsaved, for a caller whose own
        /// save must carry the marker with what it is for.
        /// </summary>
        /// <param name="person">The Rock person to enrol.</param>
        /// <param name="context">The church settings, and the people the DM Access Data View resolved to.</param>
        /// <param name="rockContext">Used for gates, and the context the marker is added to.</param>
        /// <returns>The gate outcome, and whether a marker was added.</returns>
        internal static ChatMintResult StageEnrollment( Person person, ChatSessionContext context, RockContext rockContext )
        {
            var result = Evaluate( person, context, rockContext );
            if ( result.Gate == ChatMintGate.Ok )
            {
                StageEnrollment( new Dictionary<int, ChatMintResult> { [person.Id] = result }, rockContext );
            }

            return result;
        }

        /// <summary>
        /// Enrols, unsaved, everyone of these people whom the gates let in and who is not enrolled yet,
        /// and says so on their outcome.
        /// </summary>
        /// <param name="outcomes">What <see cref="Evaluate"/> just answered about each person, by id.</param>
        /// <param name="rockContext">The context the markers are added to.</param>
        internal static void StageEnrollment( IReadOnlyDictionary<int, ChatMintResult> outcomes, RockContext rockContext )
        {
            var admittedIds = outcomes.Where( o => o.Value.Gate == ChatMintGate.Ok ).Select( o => o.Key ).ToList();
            var chatPeopleGuid = Guid.Parse( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE );
            var group = rockContext.Set<Group>().FirstOrDefault( g => g.Guid == chatPeopleGuid );
            if ( group == null )
            {
                return;
            }

            var enrolledIds = rockContext.Set<GroupMember>()
                .Where( m => m.GroupId == group.Id && admittedIds.Contains( m.PersonId ) )
                .Select( m => m.PersonId )
                .ToList();
            var newIds = admittedIds.Except( enrolledIds ).ToList();
            if ( !newIds.Any() )
            {
                return;
            }

            var roleId = group.GroupType != null && group.GroupType.DefaultGroupRoleId.HasValue
                ? group.GroupType.DefaultGroupRoleId.Value
                : 0;
            if ( roleId == 0 )
            {
                return;
            }

            foreach ( var personId in newIds )
            {
                rockContext.Set<GroupMember>().Add( new GroupMember
                {
                    GroupId = group.Id,
                    GroupTypeId = group.GroupTypeId,
                    PersonId = personId,
                    GroupRoleId = roleId,
                    GroupMemberStatus = GroupMemberStatus.Active,
                    IsSystem = true
                } );

                outcomes[personId].IsNewlyEnrolled = true;
            }
        }

        /// <summary>
        /// Runs the session gates for the person opening chat, enrols them on their first open,
        /// and describes the outcome for the browser. Never carries a token or a key.
        /// </summary>
        /// <param name="person">The person opening chat, or null when nobody is signed in.</param>
        /// <param name="context">The church's settings and the direct message access result.</param>
        /// <param name="rockContext">Used by the gates and the enrolment write.</param>
        /// <returns>The gate outcome and, when it passed, the public platform settings.</returns>
        internal static ChatShellSessionBag OpenSession( Person person, ChatSessionContext context, RockContext rockContext )
        {
            var result = EnsureEnrollment( person, context, rockContext );

            if ( result.Gate != ChatMintGate.Ok )
            {
                return new ChatShellSessionBag { Gate = ToGateCode( result.Gate ) };
            }

            // The page reads from the platform as soon as it has loaded, and there somebody it does not
            // hold is nobody. A platform that is slow or away is no reason to refuse them.
            if ( result.IsNewlyEnrolled )
            {
                Sync.ChatPlatformSyncHelper.EnsurePersonAsync( person, rockContext, FirstVisitWait ).GetAwaiter().GetResult();
            }

            var configuration = context.Configuration;
            var aiState = ChatAiAccess.ReadPersonState( person, configuration, rockContext );
            var isAiHidden = aiState == ChatAiAccess.HiddenState;
            var campus = person.PrimaryCampusId.HasValue ? CampusCache.Get( person.PrimaryCampusId.Value, rockContext ) : null;

            return new ChatShellSessionBag
            {
                Gate = ToGateCode( result.Gate ),
                ProjectUrl = configuration.ProjectUrl,
                PublishableKey = configuration.PublishableKey,
                TenantId = result.TenantId,
                PersonAliasGuid = result.PersonAliasGuid,
                CanStartDm = result.CanStartDm,
                IsChatAdministrator = IsChatAdministrator( person.Id, rockContext ),
                PersonNickName = person.NickName,
                PersonLastName = person.LastName,
                // Rock's photo address draws a placeholder for a person with none, which would
                // hide the initials the chat draws in the person's own color.
                PersonPhotoUrl = person.PhotoId.HasValue ? person.PhotoUrl : null,
                // Only an active campus, by the rule the campus list is built on, so the chat is
                // never handed a campus it cannot name.
                PersonCampusGuid = campus?.IsActive == true ? campus.Guid : ( Guid? ) null,
                IsProfileLavaConfigured = configuration.ProfileCardLavaTemplate.IsNotNullOrWhiteSpace(),
                AiState = aiState,
                AiServerAddress = isAiHidden ? null : ChatAiAccess.ReadServerAddress( person, GlobalAttributesCache.Value( "PublicApplicationRoot" ), rockContext ),
                // Offered only where it would answer: without Rock's AI service its page can only say
                // that there is none.
                AiAssistantUrl = isAiHidden || !AgentProviderContainer.IsReady() ? null : ChatAiAccess.ReadAssistantUrl( person, rockContext ),
                MenuLinks = ChatMenuLink.Read( configuration.MenuLinks, person, rockContext ),
                PointIconUrl = ChatPointsIcon.UrlOf( configuration.PointsIconGuid )
            };
        }

        /// <summary>
        /// Has the platform hold the person, for a page it answered that it does not.
        /// </summary>
        /// <param name="person">The person who has chat open, or null when nobody is signed in.</param>
        /// <param name="rockContext">Used by the gates and the enrolment write.</param>
        /// <returns>True only once the platform holds them. False where that is not known.</returns>
        public static async Task<bool> EnsurePersonAsync( Person person, RockContext rockContext )
        {
            var context = new ChatSessionContext { Configuration = ChatPlatformConfigurationService.ReadForSession( rockContext ) };

            return EnsureEnrollment( person, context, rockContext ).Success
                && await Sync.ChatPlatformSyncHelper.EnsurePersonAsync( person, rockContext, EnsurePersonWait ).ConfigureAwait( false );
        }

        /// <summary>
        /// Builds what the chat shell is given when it opens, around the session already opened.
        /// It carries no layout: the chat draws each conversation in the look its kind picks.
        /// </summary>
        /// <param name="session">The session the gates opened, or refused.</param>
        /// <param name="organizationName">The church's name, from Rock's global attributes.</param>
        /// <returns>The box, without the page's own values, which the block adds.</returns>
        internal static ChatShellInitializationBox BuildInitializationBox( ChatShellSessionBag session, string organizationName )
        {
            return new ChatShellInitializationBox
            {
                Session = session,
                OrganizationName = organizationName
            };
        }

        /// <summary>
        /// Builds what the chat shell is given when it opens, with what the page's link names: the
        /// channel to open first, the message to land on in it and, for a link to a thread reply,
        /// its root; and the part of Chat settings to open at.
        /// </summary>
        /// <param name="session">The session the gates opened, or refused.</param>
        /// <param name="organizationName">The church's name, from Rock's global attributes.</param>
        /// <param name="channelGuid">The ChannelGuid page parameter as the link spelled it, or null.</param>
        /// <param name="threadRoot">The ThreadRoot page parameter as the link spelled it, or null.</param>
        /// <param name="message">The Message page parameter as the link spelled it, or null.</param>
        /// <param name="chatSettings">The ChatSettings page parameter as the link spelled it, or null.</param>
        /// <returns>The box, without the block's settings, which the block adds.</returns>
        internal static ChatShellInitializationBox BuildInitializationBox( ChatShellSessionBag session, string organizationName, string channelGuid, string threadRoot, string message, string chatSettings )
        {
            var box = BuildInitializationBox( session, organizationName );

            // A link is typed, pasted and shared, so anything malformed is dropped and the page
            // opens with less rather than failing.
            box.ChannelGuid = channelGuid.AsGuidOrNull();
            box.ThreadRootId = ToMessageIdOrNull( threadRoot );
            box.MessageId = ToMessageIdOrNull( message );

            // Only a part the chat knows is passed on, in its one spelling, so nothing else a link
            // carries ever reaches the page. Rock matches the parameter's name without regard to
            // case, and the value is matched the same way.
            box.ChatSettingsSection = string.Equals( chatSettings, NotificationsSettingsSection, StringComparison.OrdinalIgnoreCase )
                ? NotificationsSettingsSection
                : null;

            return box;
        }

        /// <summary>
        /// Determines whether the login qualifies for persistent chat storage and push.
        /// </summary>
        /// <param name="session">The session resolved by Rock for this request.</param>
        /// <param name="cookieTimeout">The maximum lifetime Rock gives a persistent cookie.</param>
        /// <returns>Whether the browser may keep drafts between sessions.</returns>
        internal static bool IsSignInPersisted( PersonSession session, TimeSpan cookieTimeout )
        {
            // A passwordless sign-in can be persistent but end after just two hours.
            // Its browser mark must still disappear when the browser closes.
            if ( cookieTimeout < TimeSpan.FromDays( 1 ) || !IsChatSession( session ) || !session.IsPersistent )
            {
                return false;
            }

            // Reauthentication resets the expiration and step-up time but keeps
            // the original issue date, even for a two-hour passwordless login.
            var signedInAt = session.LastStepUpAuthenticationDateTime ?? session.IssuedDateTime;
            return !session.ExpiresDateTime.HasValue || session.ExpiresDateTime.Value - signedInAt >= TimeSpan.FromDays( 1 );
        }

        /// <summary>
        /// The church's active campuses, as the chat names them, or none when there is only one:
        /// a single campus tells nobody anything.
        /// </summary>
        /// <param name="campuses">Every campus, as Rock caches them.</param>
        /// <returns>The active ones, in the church's own order.</returns>
        internal static List<ChatCampusBag> ListActiveCampuses( IEnumerable<CampusCache> campuses )
        {
            // A closed campus is left out, so it is never offered as a place to browse. The cache
            // lists campuses by key, not in the order the church set.
            var active = campuses
                .Where( c => c.IsActive == true )
                .OrderBy( c => c.Order )
                .Select( c => new ChatCampusBag
                {
                    Guid = c.Guid,
                    Name = c.Name,
                    ShortCode = c.ShortCode.IsNullOrWhiteSpace() ? null : c.ShortCode
                } )
                .ToList();

            return active.Count > 1 ? active : new List<ChatCampusBag>();
        }

        /// <summary>
        /// Reads a message id from a link: a positive whole number in plain digits, else null.
        /// </summary>
        /// <param name="value">The page parameter as the link spelled it.</param>
        /// <returns>The id, or null when the value names no message.</returns>
        private static long? ToMessageIdOrNull( string value )
        {
            // Plain digits only: no sign, spaces, separators or decimals, and an overflow fails the
            // parse, so a hand-edited link can never name some other message.
            if ( long.TryParse( value, NumberStyles.None, CultureInfo.InvariantCulture, out var id ) && id > 0 )
            {
                return id;
            }

            return null;
        }

        /// <summary>
        /// Re-runs every session gate and, when they pass, signs a church token for the person.
        /// </summary>
        /// <param name="person">The person asking, or null when nobody is signed in.</param>
        /// <param name="context">The church's settings and the direct message access result.</param>
        /// <param name="rockContext">Used by the gates.</param>
        /// <returns>The token and its expiry, or the gate that refused it.</returns>
        internal static ChatChurchTokenBag MintToken( Person person, ChatSessionContext context, RockContext rockContext )
        {
            var result = TryMintChurchToken( person, context, rockContext );

            if ( result.Gate != ChatMintGate.Ok )
            {
                return new ChatChurchTokenBag { Gate = ToGateCode( result.Gate ) };
            }

            return new ChatChurchTokenBag
            {
                Gate = ToGateCode( result.Gate ),
                ChurchToken = result.ChurchToken,
                ExpiresAt = result.ExpiresAtUtc
            };
        }

        /// <summary>
        /// Writes the person's birthdate when chat is asking for it and Rock does not already
        /// hold it, then describes the session as it now stands. It writes only what Rock does
        /// not already know, so it can never be used to change a recorded age.
        /// </summary>
        /// <param name="personId">The signed-in person, or null when nobody is signed in.</param>
        /// <param name="year">The year given, or zero when none was.</param>
        /// <param name="month">The month given, or zero when none was.</param>
        /// <param name="day">The day given, or zero when none was.</param>
        /// <param name="context">The church's settings and the direct message access result.</param>
        /// <param name="rockContext">Used to read and write the person, and by the gates.</param>
        /// <returns>What happened, and the session after it.</returns>
        internal static ChatBirthdateResultBag SaveBirthdate( int? personId, int year, int month, int day, ChatSessionContext context, RockContext rockContext )
        {
            if ( !personId.HasValue )
            {
                return new ChatBirthdateResultBag { Code = ChatBirthdateCode.SignInRequired, Session = OpenSession( null, context, rockContext ) };
            }

            string code = null;
            Person person = null;

            // Two saves sent together would each find no birthdate, and the later would replace the
            // earlier, so somebody refused as too young could give another date.
            rockContext.RunLocked( "Rock chat birthdate " + personId.Value, BirthdateWait, () =>
            {
                code = StoreBirthdate( personId.Value, year, month, day, context, rockContext );
                person = ReadStoredPerson( personId.Value, rockContext );
            } );

            // From what is stored, whichever save stored it. A first open waits for the chat platform,
            // so it is not done under the lock.
            return new ChatBirthdateResultBag { Code = code, Session = OpenSession( person, context, rockContext ) };
        }

        /// <summary>
        /// Writes the birthdate where Rock holds none and chat is asking for it. Only one runs at a
        /// time for a person.
        /// </summary>
        /// <param name="personId">The signed-in person.</param>
        /// <param name="year">The year given, or zero when none was.</param>
        /// <param name="month">The month given, or zero when none was.</param>
        /// <param name="day">The day given, or zero when none was.</param>
        /// <param name="context">The church's settings and the direct message access result.</param>
        /// <param name="rockContext">Used to read and write the person, and by the gates.</param>
        /// <returns>One of the <see cref="ChatBirthdateCode"/> codes.</returns>
        private static string StoreBirthdate( int personId, int year, int month, int day, ChatSessionContext context, RockContext rockContext )
        {
            var stored = ReadStoredPerson( personId, rockContext );

            if ( stored == null )
            {
                return ChatBirthdateCode.SignInRequired;
            }

            if ( stored.BirthYear.HasValue && stored.BirthMonth.HasValue && stored.BirthDay.HasValue )
            {
                return ChatBirthdateCode.BirthdateRecorded;
            }

            // Every gate ahead of the age gate runs first, so a person chat would refuse for any
            // other reason is never asked, and nothing is written for them.
            if ( Evaluate( stored, context, rockContext ).Gate != ChatMintGate.AgeVerificationRequired )
            {
                return ChatBirthdateCode.NotAsked;
            }

            var birthDate = ToBirthDate( year, month, day );

            if ( !birthDate.HasValue )
            {
                return ChatBirthdateCode.InvalidDate;
            }

            var isRecordedPartDifferent = ( stored.BirthYear.HasValue && stored.BirthYear.Value != year )
                || ( stored.BirthMonth.HasValue && stored.BirthMonth.Value != month )
                || ( stored.BirthDay.HasValue && stored.BirthDay.Value != day );

            if ( isRecordedPartDifferent )
            {
                return ChatBirthdateCode.BirthdateRecorded;
            }

            new PersonService( rockContext ).Get( personId ).SetBirthDate( birthDate.Value );

            // The date is all that changes, and it is checked above. Another value of theirs that Rock
            // would refuse today, such as an old email address, must not keep them out of chat.
            rockContext.SaveChangesWithoutValidation();

            // Rock does not say when a workflow stopped a save; the person is then as they were.
            return ReadStoredPerson( personId, rockContext ).BirthDate == birthDate ? ChatBirthdateCode.Saved : ChatBirthdateCode.NotSaved;
        }

        /// <summary>
        /// Reads a person as the database holds them now, whatever the context read or changed before.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The person, or null when there is none.</returns>
        private static Person ReadStoredPerson( int personId, RockContext rockContext )
        {
            return rockContext.Set<Person>().AsNoTracking().FirstOrDefault( p => p.Id == personId );
        }

        /// <summary>
        /// Opens chat for the person as a chat block's page load does, reading the church's
        /// settings and whether the person may start a direct message.
        /// </summary>
        /// <param name="person">The person opening chat, or null when nobody is signed in.</param>
        /// <param name="rockContext">Used by the gates, the data view and the enrolment write.</param>
        /// <returns>The gate outcome and, when it passed, the public platform settings.</returns>
        public static ChatShellSessionBag OpenSession( Person person, RockContext rockContext )
        {
            return OpenSession( person, BuildSessionContext( person, ChatPlatformConfigurationService.ReadForSession( rockContext ), rockContext ), rockContext );
        }

        /// <summary>
        /// Signs a church token for the person as a chat block's token action does, after running
        /// every gate again.
        /// </summary>
        /// <param name="person">The person asking, or null when nobody is signed in.</param>
        /// <param name="rockContext">Used by the gates.</param>
        /// <returns>The token and its expiry, or the gate that refused it.</returns>
        public static ChatChurchTokenBag MintToken( Person person, RockContext rockContext )
        {
            // Whether the person may start a direct message is not in the token, so the data
            // view is left out: every open person asks for a token every few minutes, and a data
            // view that fails must not stop chat for everyone.
            var context = new ChatSessionContext { Configuration = ChatPlatformConfigurationService.ReadForSession( rockContext ) };

            return MintToken( person, context, rockContext );
        }

        /// <summary>
        /// Records the birthdate chat asked the person for, as a chat block's birthdate action
        /// does, reading the church's settings and whether the person may start a direct message.
        /// </summary>
        /// <param name="person">The signed-in person, or null when nobody is signed in.</param>
        /// <param name="year">The year given, or zero when none was.</param>
        /// <param name="month">The month given, or zero when none was.</param>
        /// <param name="day">The day given, or zero when none was.</param>
        /// <param name="rockContext">Used to read and write the person, by the gates and the data view.</param>
        /// <returns>What happened, and the session after it.</returns>
        public static ChatBirthdateResultBag SaveBirthdate( Person person, int year, int month, int day, RockContext rockContext )
        {
            var context = BuildSessionContext( person, ChatPlatformConfigurationService.ReadForSession( rockContext ), rockContext );

            return SaveBirthdate( person?.Id, year, month, day, context, rockContext );
        }

        /// <summary>
        /// Opens chat for the person as the mobile app's session call does, reading the church's
        /// settings, name, campuses and public address.
        /// </summary>
        /// <param name="person">The person opening chat, or null when nobody is signed in.</param>
        /// <param name="rockContext">Used by the gates, the data view and the enrolment write.</param>
        /// <returns>The session, the church's name and campuses, and the first token.</returns>
        public static ChatMobileSessionBag OpenMobileSession( Person person, RockContext rockContext )
        {
            var configuration = ChatPlatformConfigurationService.ReadForSession( rockContext );
            var bag = OpenMobileSession(
                person,
                BuildSessionContext( person, configuration, rockContext ),
                GlobalAttributesCache.Value( Rock.SystemKey.GlobalAttributeKey.ORGANIZATION_NAME ),
                ListActiveCampuses( CampusCache.All( rockContext ) ),
                GlobalAttributesCache.Value( "PublicApplicationRoot" ),
                rockContext );

            bag.AreSharedChannelsFilteredByCampus = AreSharedChannelsFilteredByCampus( configuration, rockContext );

            return bag;
        }

        /// <summary>
        /// Opens chat for the person as the web's chat block does, enrolment included, and signs
        /// the first church token when the gates passed.
        /// </summary>
        /// <param name="person">The person opening chat, or null when nobody is signed in.</param>
        /// <param name="context">The church's settings and the direct message access result.</param>
        /// <param name="organizationName">The church's name, from Rock's global attributes.</param>
        /// <param name="campuses">The church's active campuses.</param>
        /// <param name="publicApplicationRoot">The church's public address, which the photo address is made absolute against.</param>
        /// <param name="rockContext">Used by the gates and the enrolment write.</param>
        /// <returns>The session, the church's name and campuses, and the first token.</returns>
        internal static ChatMobileSessionBag OpenMobileSession( Person person, ChatSessionContext context, string organizationName, List<ChatCampusBag> campuses, string publicApplicationRoot, RockContext rockContext )
        {
            var session = OpenSession( person, context, rockContext );

            // The web resolves Rock's relative addresses against its own page; the app has no page,
            // so it is given the whole ones.
            session.PersonPhotoUrl = ToPublicUrl( publicApplicationRoot, session.PersonPhotoUrl );
            session.AiAssistantUrl = ToPublicUrl( publicApplicationRoot, session.AiAssistantUrl );
            session.PointIconUrl = ToPublicUrl( publicApplicationRoot, session.PointIconUrl );
            foreach ( var link in session.MenuLinks ?? new List<ChatMenuLinkBag>() )
            {
                link.Url = ToPublicUrl( publicApplicationRoot, link.Url );
            }

            session.MenuLinks?.RemoveAll( link => link.Url == null );

            return new ChatMobileSessionBag
            {
                Session = session,
                OrganizationName = organizationName,
                Campuses = campuses,
                // The token runs the gates again; that costs two lookups and keeps one signing path.
                Token = session.Gate == ToGateCode( ChatMintGate.Ok ) ? MintToken( person, context, rockContext ) : null
            };
        }

        /// <summary>
        /// Whether the chat block on the page that holds chat filters shared channels by campus. That
        /// page already decides who may use chat in the app, and its block decides this.
        /// </summary>
        /// <param name="configuration">The church's settings, which may name the page.</param>
        /// <param name="rockContext">The context the page is read in.</param>
        /// <returns><c>true</c> when it does; <c>false</c> where chat has no page, or the page no chat block.</returns>
        private static bool AreSharedChannelsFilteredByCampus( ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var blockTypeGuid = ChatDesktopSignInHelper.ChatBlockTypeGuid.AsGuid();
            var block = ChatAddress.Page( configuration, rockContext, out _ )?.Blocks.FirstOrDefault( b => b.BlockType.Guid == blockTypeGuid );

            return block?.GetAttributeValue( CampusFilterAttributeKey ).AsBoolean() ?? false;
        }

        /// <summary>
        /// Makes one of Rock's site-relative addresses whole under the church's public address.
        /// </summary>
        /// <param name="publicApplicationRoot">The church's public address.</param>
        /// <param name="url">The address, relative or already whole, or null.</param>
        /// <returns>The whole address, or null when there was none or no public address is set.</returns>
        internal static string ToPublicUrl( string publicApplicationRoot, string url )
        {
            if ( url.IsNullOrWhiteSpace() || Uri.IsWellFormedUriString( url, UriKind.Absolute ) )
            {
                return url;
            }

            // A relative address is of no use to the app, which draws the person's initials instead.
            if ( publicApplicationRoot.IsNullOrWhiteSpace() )
            {
                return null;
            }

            // Where Rock is not at the top of its site, both begin with the folder it is in.
            var folder = RockApp.Current.HostingSettings.VirtualRootPath.EnsureTrailingForwardslash();
            var path = url.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) ? url.Substring( folder.Length ) : url;

            return publicApplicationRoot.Trim().EnsureTrailingForwardslash() + path.RemoveLeadingForwardslash();
        }

        /// <summary>
        /// Decides whether a request may reach the mobile app's chat routes. The person's session
        /// cookie is the credential there and a browser sends it on its own, so only the shape the
        /// native app sends passes: a JSON POST with no Origin, from a mobile application, signed
        /// in by the cookie rather than an API key, OAuth client or web token, and not by an
        /// impersonation link.
        /// </summary>
        /// <param name="method">The request's HTTP method.</param>
        /// <param name="origin">The request's Origin header, or null when it carried none.</param>
        /// <param name="contentType">The request's Content-Type header, or null when it carried none.</param>
        /// <param name="isMobileSite">Whether the app headers named a mobile application site and its key.</param>
        /// <param name="principal">Who the request is signed in as, or null.</param>
        /// <param name="request">The Rock request that resolved the session.</param>
        /// <returns><see cref="HttpStatusCode.OK"/> when the request may proceed, else the status to refuse it with.</returns>
        internal static HttpStatusCode CheckMobileRequest( string method, string origin, string contentType, bool isMobileSite, IPrincipal principal, RockRequestContext request )
        {
            if ( method != "POST" )
            {
                return HttpStatusCode.MethodNotAllowed;
            }

            // The app sends no Origin and every browser sends one on a cross-site POST, so this
            // also closes what a church's own CORS allow-list would open.
            if ( origin != null )
            {
                return HttpStatusCode.Forbidden;
            }

            // A page can post a form or plain text across sites without asking first; JSON needs
            // a preflight it cannot pass.
            var mediaType = contentType?.Split( ';' )[0].Trim();
            if ( !string.Equals( mediaType, "application/json", StringComparison.OrdinalIgnoreCase ) )
            {
                return HttpStatusCode.UnsupportedMediaType;
            }

            if ( !isMobileSite )
            {
                return HttpStatusCode.Forbidden;
            }

            var identity = principal?.Identity;
            if ( identity == null || !identity.IsAuthenticated )
            {
                return HttpStatusCode.Unauthorized;
            }

            // Rock also gives REST keys a principal. Only the login that owns
            // the resolved browser session can open mobile chat.
            return MayUseChat( request ) && string.Equals( identity.Name, request.CurrentUser.UserName, StringComparison.Ordinal )
                ? HttpStatusCode.OK
                : HttpStatusCode.Forbidden;
        }

        /// <summary>
        /// Accepts only the signed-in login and person of a Rock authentication
        /// session, including a persistent cookie that Rock upgraded in place.
        /// </summary>
        internal static bool MayUseChat( RockRequestContext request )
        {
            var session = request?.PersonSession;
            return session != null && MayUseChatSession( session, request.CurrentUser, request.CurrentPerson );
        }

        /// <summary>
        /// Whether chat would open for a request now, by the checks its own page makes: signed in as the
        /// person, not on the Chat Ban List, not inactive or deceased, and old enough. For a page that
        /// shows what chat holds without opening chat, so nobody is enrolled by looking.
        /// </summary>
        /// <param name="request">The request being answered.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context the gates read in.</param>
        /// <returns>True when chat admits them. False as well where Rock cannot say.</returns>
        internal static bool IsAdmitted( RockRequestContext request, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var person = MayUseChat( request ) ? request.CurrentPerson : null;

            return Evaluate( person, new ChatSessionContext { Configuration = configuration }, rockContext ).Success;
        }

        /// <summary>
        /// Checks a loaded session and its owner, including at desktop redemption.
        /// </summary>
        internal static bool MayUseChatSession( PersonSession session, UserLogin login, Person person )
        {
            return IsChatSession( session ) && MatchesLogin( session, login, person );
        }

        private static bool MatchesLogin( PersonSession session, UserLogin login, Person person )
        {
            return login != null && login.Id == session.UserLoginId
                && login.PersonId > 0 && login.PersonId == session.PersonAlias?.PersonId
                && login.PersonId == person?.Id
                && login.UserName.IsNotNullOrWhiteSpace()
                && MayUseChat( login.UserName, login );
        }

        /// <summary>
        /// API keys also have a Person Session. Only an ordinary sign-in or a
        /// migrated sign-in qualifies, never an impersonation or a person token.
        /// </summary>
        private static bool IsChatSession( PersonSession session )
        {
            return session != null && session.IsActive && session.UserLoginId > 0
                && ( session.CreationSource == PersonSessionCreationSource.Component || session.CreationSource == PersonSessionCreationSource.Legacy )
                && ( !session.ExpiresDateTime.HasValue || session.ExpiresDateTime.Value > RockDateTime.Now );
        }

        /// <summary>
        /// Decides whether a sign-in may use chat at all. An impersonation link gets none: it
        /// signs in under the person's token, and whoever opened it is not the person. A login
        /// that is locked out or marked unconfirmed gets none either, as Rock treats it as
        /// signed out.
        /// </summary>
        /// <param name="signInName">The name the request is signed in under.</param>
        /// <param name="userLogin">The login that name resolved to, or null.</param>
        /// <returns><c>true</c> when chat may open for the login's person.</returns>
        internal static bool MayUseChat( string signInName, UserLogin userLogin )
        {
            if ( IsImpersonation( signInName ) )
            {
                return false;
            }

            // The web makes up a login with no id for an impersonation, so only a stored login
            // counts. A login with no confirmation recorded counts as confirmed, as Rock's web
            // sign-in treats it.
            return userLogin != null
                && userLogin.Id > 0
                && userLogin.IsConfirmed != false
                && userLogin.IsLockedOut != true;
        }

        /// <summary>
        /// Whether a sign-in name is an impersonation link's, which names a person token.
        /// </summary>
        /// <param name="signInName">The name the request is signed in under.</param>
        /// <returns><c>true</c> for an impersonation.</returns>
        private static bool IsImpersonation( string signInName )
        {
            return signInName?.StartsWith( "rckipid=", StringComparison.OrdinalIgnoreCase ) == true;
        }

        /// <summary>
        /// Pairs the church's settings with whether this person is in the church's Direct Message
        /// Access data view. Only this person is looked for, so the data view is never read whole
        /// for one open.
        /// </summary>
        /// <param name="person">The person opening chat, or null.</param>
        /// <param name="configuration">The church's settings.</param>
        /// <param name="rockContext">The context the data view is read in.</param>
        /// <returns>The session context the gates read.</returns>
        internal static ChatSessionContext BuildSessionContext( Person person, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var context = new ChatSessionContext { Configuration = configuration };

            if ( person == null || !configuration.DirectMessageAccessDataViewGuid.HasValue )
            {
                return context;
            }

            // A data view that no longer exists admits nobody, so a deleted data view never
            // opens direct messages to everyone.
            context.DirectMessageAccessPersonIds = new HashSet<int>();

            var dataView = DataViewCache.Get( configuration.DirectMessageAccessDataViewGuid.Value, rockContext );
            if ( dataView == null )
            {
                return context;
            }

            var isInDataView = dataView.GetQuery( new GetQueryableOptions { DbContext = rockContext } )
                .Any( entity => entity.Id == person.Id );

            if ( isInDataView )
            {
                context.DirectMessageAccessPersonIds.Add( person.Id );
            }

            return context;
        }

        /// <summary>
        /// The stable snake_case code a gate outcome is known by outside Rock.
        /// </summary>
        /// <param name="gate">The gate outcome.</param>
        /// <returns>The code.</returns>
        public static string ToGateCode( ChatMintGate gate )
        {
            // The enum's own names, in the snake_case every code outside Rock uses, so a new
            // gate has a code the moment it exists and two gates can never share one.
            return System.Text.RegularExpressions.Regex.Replace( gate.ToString(), "(?<=[a-z0-9])([A-Z])", "_$1" ).ToLowerInvariant();
        }

        /// <summary>
        /// Only Rock writes the mark. A cached response must never replay a
        /// Set-Cookie or supply an earlier person's chat page on another visit.
        /// </summary>
        internal static bool SetBrowserMark( RockRequestContext request, PersonSession login, Guid? owner, TimeSpan cookieTimeout )
        {
            var mark = request.GetCookieValue( SignedInCookieName );
            if ( !owner.HasValue && mark == null )
            {
                return false;
            }

            request.Response.SetHttpHeader( "Cache-Control", "no-store" );
            var kept = owner.HasValue && IsSignInPersisted( login, cookieTimeout );
            var value = owner.HasValue ? $"{owner:D}." + ( kept ? "kept" : "session" ) : null;
            if ( value == null )
            {
                request.RemoveCookie( new BrowserCookie { Name = SignedInCookieName, Path = "/" } );
            }
            else if ( value != mark )
            {
                request.SetCookie( new BrowserCookie
                {
                    Name = SignedInCookieName,
                    Value = value,
                    Path = "/",
                    Expires = kept ? RockDateTime.Now.AddYears( 1 ) : ( DateTime? ) null,
                    SameSite = Enums.Net.CookieSameSiteMode.Lax,
                    IsEssential = true
                } );
            }

            return kept;
        }

        /// <summary>
        /// Resolve the same identity as the page before the request has switched users.
        /// </summary>
        internal static Guid? BrowserOwner( PersonSession login, RockContext context )
        {
            if ( !IsChatSession( login ) )
            {
                return null;
            }

            PersonSessionService.EnsureSessionIdentityLoaded( login, context );
            var person = login.PersonAlias?.Person;
            return MatchesLogin( login, login.UserLogin, person ) ? person.PrimaryAliasGuid : null;
        }

        /// <summary>
        /// Lets go of the alerts of a browser that arrives with nobody signed in and no way to tell
        /// whose they were, as when it dropped a sign-in cookie that had run out. Called where a page
        /// renders and nowhere else: only a page runs the script that ends the alerts, and the push
        /// cookie used up here is their only trace.
        /// </summary>
        /// <param name="request">The page's request.</param>
        internal static void ReleaseAlertsOfNobody( RockRequestContext request )
        {
            // An auth cookie still here is one Rock could not read and another site may have set. A
            // visit from another site brings none where it is SameSite Strict, though the person is
            // signed in.
            var isOver = request.GetCookieValue( PushCookieName ).IsNotNullOrWhiteSpace()
                && request.GetCookieValue( PersonSessionService.AuthCookieName ).IsNullOrWhiteSpace()
                && request.CurrentPerson == null
                && !request.GetHeader( "Sec-Fetch-Site" ).Contains( "cross-site", StringComparer.OrdinalIgnoreCase );

            if ( isOver )
            {
                ReleaseDevice( request, null, null );
            }
        }

        /// <summary>
        /// A browser already using chat may never open it again after a change of login.
        /// </summary>
        internal static void ReleaseDevice( RockRequestContext request, int? personId, Action<int, string> start )
        {
            // As for the sign-in mark: a cached response must never replay these cookies.
            request.Response.SetHttpHeader( "Cache-Control", "no-store" );

            var pushCookie = request.GetCookieValue( PushCookieName );
            if ( UnregisterPushDeviceAtSignOut( personId, pushCookie, start ?? UnregisterPushDeviceInBackground ) )
            {
                request.RemoveCookie( new BrowserCookie { Name = PushCookieName, Path = "/" } );
            }

            // A redirect has no page to run a script. Carry only a flag to the
            // next page on this host, never a device token or person identifier.
            // It waits as long as the sign-in mark does: until a page has read it, this
            // browser can still be sent what is meant for the person who left.
            request.Response.AddCookie( new BrowserCookie
            {
                Name = DismissCookieName,
                Value = "1",
                Path = "/",
                Expires = RockDateTime.Now.AddYears( 1 ),
                SameSite = Enums.Net.CookieSameSiteMode.Lax,
                IsEssential = true
            } );
        }

        /// <summary>
        /// Takes the browser that is signing out of Rock out of push. The Chat block is not on the
        /// page that signs out, so Rock makes the call the browser cannot, with the token the block
        /// kept in this browser's cookie; the platform calls run after the sign-out has answered.
        /// Never throws.
        /// </summary>
        /// <param name="personId">The person signing out, or null when nobody is signed in.</param>
        /// <param name="cookieValue">The push cookie's value as the browser sent it, or null.</param>
        /// <returns>True where the browser sent the cookie, which the caller then expires.</returns>
        public static bool UnregisterPushDeviceAtSignOut( int? personId, string cookieValue )
        {
            return UnregisterPushDeviceAtSignOut( personId, cookieValue, UnregisterPushDeviceInBackground );
        }

        /// <summary>
        /// Takes the browser that is signing out of Rock out of push, starting the unregister
        /// through the given action. Never throws.
        /// </summary>
        /// <param name="personId">The person signing out, or null when nobody is signed in.</param>
        /// <param name="cookieValue">The push cookie's value as the browser sent it, or null.</param>
        /// <param name="start">Starts the unregister for the person and the decoded token.</param>
        /// <returns>True where the browser sent the cookie, which the caller then expires.</returns>
        internal static bool UnregisterPushDeviceAtSignOut( int? personId, string cookieValue, Action<int, string> start )
        {
            if ( cookieValue.IsNullOrWhiteSpace() )
            {
                return false;
            }

            try
            {
                // The block writes the token URL-encoded, since an FCM token carries a colon.
                var deviceToken = Uri.UnescapeDataString( cookieValue );
                if ( personId.HasValue && deviceToken.IsNotNullOrWhiteSpace() )
                {
                    start( personId.Value, deviceToken );
                }
            }
            catch ( Exception exception )
            {
                // Push is extra; nothing here may stop a person signing out.
                ExceptionLogService.LogException( exception );
            }

            return true;
        }

        /// <summary>
        /// Unregisters one push token for a person, reading the person and the church's settings
        /// itself, as the background half of sign-out does. Never throws.
        /// </summary>
        /// <param name="personId">The person signing out.</param>
        /// <param name="deviceToken">The browser's push token.</param>
        /// <returns>What happened.</returns>
        internal static ChatPushUnregisterOutcome UnregisterPushDeviceForPerson( int personId, string deviceToken )
        {
            try
            {
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( personId );
                    var context = new ChatSessionContext { Configuration = ChatPlatformConfigurationService.Read() };

                    return UnregisterPushDevice( person, deviceToken, context, rockContext );
                }
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( exception );
                return ChatPushUnregisterOutcome.Failed;
            }
        }

        /// <summary>
        /// Unregisters one push token for the person: signs the person's church token, exchanges
        /// it, and calls the platform's unregister under the person's own token, which removes the
        /// token in the person's church whoever registered it, since holding the token is holding
        /// the browser. Never throws.
        /// </summary>
        /// <param name="person">The person signing out, or null.</param>
        /// <param name="deviceToken">The browser's push token.</param>
        /// <param name="context">The church settings.</param>
        /// <param name="rockContext">Used by the gates.</param>
        /// <param name="handler">The transport, or null for the ordinary one.</param>
        /// <param name="wait">How the client waits between attempts, or null for a real wait.</param>
        /// <returns>What happened.</returns>
        internal static ChatPushUnregisterOutcome UnregisterPushDevice( Person person, string deviceToken, ChatSessionContext context, RockContext rockContext, System.Net.Http.HttpMessageHandler handler = null, Action<TimeSpan> wait = null )
        {
            if ( deviceToken.IsNullOrWhiteSpace() )
            {
                return ChatPushUnregisterOutcome.NoToken;
            }

            // A person the gates refuse has no token to sign with; the platform no longer sends to
            // a banned or inactive person, and the token drops out when FCM reports it gone.
            var minted = TryMintChurchToken( person, context, rockContext );
            if ( !minted.Success )
            {
                return ChatPushUnregisterOutcome.Refused;
            }

            try
            {
                using ( var client = new Sync.ChatPlatformSyncHelper.PlatformClient( context.Configuration, handler ) )
                {
                    if ( wait != null )
                    {
                        client.Wait = wait;
                    }

                    if ( !client.Exchange( minted.ChurchToken, out _ ) )
                    {
                        return ChatPushUnregisterOutcome.Failed;
                    }

                    var removed = client.UnregisterDevice( deviceToken );
                    if ( !removed.HasValue )
                    {
                        return ChatPushUnregisterOutcome.Failed;
                    }

                    return removed.Value ? ChatPushUnregisterOutcome.Removed : ChatPushUnregisterOutcome.NotHeld;
                }
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( exception );
                return ChatPushUnregisterOutcome.Failed;
            }
        }

        #endregion Methods

        #region Private Methods

        /// <summary>
        /// Unregisters on the thread pool, so two calls to the platform never slow the sign-out. The
        /// cookie is expired whether or not this reaches the platform, since the next Rock page on
        /// this browser ends the address the token stands for; a device left behind then reaches
        /// nobody and drops out when FCM reports the token gone.
        /// </summary>
        /// <param name="personId">The person signing out.</param>
        /// <param name="deviceToken">The browser's push token.</param>
        private static void UnregisterPushDeviceInBackground( int personId, string deviceToken )
        {
            System.Threading.Tasks.Task.Run( () => UnregisterPushDeviceForPerson( personId, deviceToken ) );
        }

        /// <summary>
        /// The same record gate serves sign-in, email and the query for remaining leaders.
        /// A missing Inactive definition cannot clear a record with a status we cannot identify.
        /// </summary>
        private static Expression<Func<Person, int?, ChatMintGate>> RecordGateExpression()
        {
            return ( person, inactiveId ) => person.IsDeceased ? ChatMintGate.Deceased
                : !person.RecordStatusValueId.HasValue ? ChatMintGate.Ok
                : !inactiveId.HasValue ? ChatMintGate.GateUnavailable
                : person.RecordStatusValueId == inactiveId ? ChatMintGate.Inactive
                : ChatMintGate.Ok;
        }

        private static readonly Func<Person, int?, ChatMintGate> _recordGate = RecordGateExpression().Compile();

        /// <summary>
        /// Expands into the leader query before it limits the number of candidates.
        /// </summary>
        [Expandable( nameof( RecordGateExpression ) )]
        internal static ChatMintGate RecordGate( Person person, int? inactiveId )
        {
            return _recordGate( person, inactiveId );
        }

        /// <summary>
        /// The one age gate. Whether its answer also keeps the person out is
        /// <see cref="ChatKeptOut.IsKeptOut(ChatMintGate, Person)"/>.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="minimumAge">The youngest age the church lets into chat, or null for any.</param>
        /// <returns>Ok, or why this person's age does not let them enter now.</returns>
        internal static ChatMintGate EvaluateAge( Person person, int? minimumAge )
        {
            return EvaluateAge( person.Age, minimumAge );
        }

        /// <summary>
        /// The same gate for an age read on its own.
        /// </summary>
        /// <param name="age">The age, or null where Rock does not know it.</param>
        /// <param name="minimumAge">The youngest age the church lets into chat, or null for any.</param>
        /// <returns>Ok, or why this age does not let somebody enter now.</returns>
        internal static ChatMintGate EvaluateAge( int? age, int? minimumAge )
        {
            if ( !minimumAge.HasValue || minimumAge.Value <= 0 )
            {
                return ChatMintGate.Ok;
            }

            if ( !age.HasValue )
            {
                return ChatMintGate.AgeVerificationRequired;
            }

            return age.Value < minimumAge.Value ? ChatMintGate.AgeRestricted : ChatMintGate.Ok;
        }

        /// <summary>
        /// Whether Rock marks somebody as a child, whatever their birthdate says: by what it makes of
        /// their role in their family, or by the lock staff put on their record.
        /// </summary>
        /// <param name="ageClassification">What Rock classes them as.</param>
        /// <param name="isLockedAsChild">Whether their record is locked as a child's.</param>
        /// <returns>True where either says so.</returns>
        internal static bool IsMarkedAsChild( AgeClassification ageClassification, bool isLockedAsChild )
        {
            return ageClassification == AgeClassification.Child || isLockedAsChild;
        }

        /// <summary>
        /// Checks a loaded record using the same context as the other session gates.
        /// </summary>
        internal static ChatMintGate EvaluateRecord( Person person, RockContext rockContext )
        {
            var inactiveGuid = Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE.AsGuid();
            var inactiveId = person.RecordStatusValueId.HasValue
                ? rockContext.Set<DefinedValue>().Where( v => v.Guid == inactiveGuid ).Select( v => ( int? ) v.Id ).FirstOrDefault()
                : null;

            return RecordGate( person, inactiveId );
        }

        /// <summary>
        /// True when the person has an Active, not-archived Chat Ban List membership, and null
        /// when the Ban List group itself is absent. Reading an absent list as an empty one
        /// would clear the ban gate for every person in that church at once.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>Whether they are banned from chat, or null where Rock cannot say.</returns>
        internal static bool? IsOnBanList( Person person, RockContext rockContext )
        {
            return GetBannedPersonIds( rockContext )?.Any( personId => personId == person.Id );
        }

        /// <summary>
        /// The people with an Active, not-archived Chat Ban List membership, and null when the
        /// Ban List group itself is absent, so that a caller never reads an absent list as an
        /// empty one.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The person ids, to run or to build on, or null where Rock cannot say.</returns>
        internal static IQueryable<int> GetBannedPersonIds( RockContext rockContext )
        {
            var banGuid = Guid.Parse( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST );
            var banGroup = rockContext.Set<Group>().FirstOrDefault( g => g.Guid == banGuid );
            if ( banGroup == null )
            {
                return null;
            }

            return rockContext.Set<GroupMember>()
                .Where( m => m.GroupId == banGroup.Id
                    && m.GroupMemberStatus == GroupMemberStatus.Active
                    && !m.IsArchived )
                .Select( m => m.PersonId );
        }

        /// <summary>
        /// Counts who of these people chat would let in: by their record, the ban list and their age.
        /// </summary>
        /// <param name="personIds">The people, by id.</param>
        /// <param name="minimumAge">The youngest age to let in, or null for any.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The count.</returns>
        internal static int CountMayEnter( IQueryable<int> personIds, int? minimumAge, RockContext rockContext )
        {
            var inactiveGuid = Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE.AsGuid();
            var inactiveId = rockContext.Set<DefinedValue>().Where( v => v.Guid == inactiveGuid ).Select( v => ( int? ) v.Id ).FirstOrDefault();
            var bannedIds = GetBannedPersonIds( rockContext ) ?? Enumerable.Empty<int>().AsQueryable();

            return rockContext.Set<Person>().AsExpandable()
                .Where( p => personIds.Contains( p.Id ) && !bannedIds.Contains( p.Id ) && RecordGate( p, inactiveId ) == ChatMintGate.Ok )
                .GroupBy( p => p.Age )
                .Select( g => new { Age = g.Key, Count = g.Count() } )
                .ToList()
                .Where( g => EvaluateAge( g.Age, minimumAge ) == ChatMintGate.Ok )
                .Sum( g => g.Count );
        }

        /// <summary>
        /// Whether a request may open Chat Reports through its page or block: its person must
        /// have signed in themselves, as for chat itself, and may open the page.
        /// </summary>
        /// <param name="entry">The page, or the block on it.</param>
        /// <param name="request">The request.</param>
        /// <param name="rockContext">The context the ban is read in.</param>
        /// <returns>Whether it may open it.</returns>
        internal static bool MayOpenStaffPage( Rock.Security.ISecured entry, RockRequestContext request, RockContext rockContext )
        {
            return MayUseChat( request ) && MayOpenStaffPage( entry, request.CurrentPerson, rockContext );
        }

        /// <summary>
        /// Whether the person may open Chat Reports through its page or block. They need View
        /// and a confirmed absence from the Chat Ban List, and may not be kept out by the minimum age,
        /// whatever their role. Somebody whose birthdate Rock does not hold may, since most staff
        /// records have none, unless Rock marks them as a child. This is the whole question only where
        /// there is no request, as for report alerts: a page asks by its request, since whoever
        /// opened it may not be the person.
        /// </summary>
        /// <param name="entry">The page, or the block on it.</param>
        /// <param name="person">The person, or null for nobody signed in.</param>
        /// <param name="rockContext">The context the ban is read in.</param>
        /// <returns>Whether they may open it.</returns>
        internal static bool MayOpenStaffPage( Rock.Security.ISecured entry, Person person, RockContext rockContext )
        {
            return person != null
                && entry != null
                && entry.IsAuthorized( Rock.Security.Authorization.VIEW, person )
                && !ChatKeptOut.IsKeptOut( EvaluateAge( person, ChatPlatformConfigurationService.Read().MinimumAge ), person )
                && IsOnBanList( person, rockContext ) == false;
        }

        /// <summary>
        /// Whether the person is an active member of Rock's Chat Administrators group, who
        /// manage every shared channel and alone remove a channel's leader.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>True for an active, unarchived membership of the group.</returns>
        internal static bool IsChatAdministrator( int personId, RockContext rockContext )
        {
            var administratorsGuid = Guid.Parse( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS );
            var administrators = rockContext.Set<Group>().FirstOrDefault( g => g.Guid == administratorsGuid );

            // Without the group nobody holds what it grants, so the answer is no rather than a failure.
            if ( administrators == null )
            {
                return false;
            }

            return rockContext.Set<GroupMember>().Any( m =>
                m.GroupId == administrators.Id
                && m.PersonId == personId
                && m.GroupMemberStatus == GroupMemberStatus.Active
                && !m.IsArchived );
        }

        /// <summary>
        /// True when the DM Access Data View is blank or the person is in the
        /// already-resolved id set. Does not re-query the Data View.
        /// </summary>
        private static bool CanStartDirectMessage( Person person, ChatSessionContext context )
        {
            if ( !context.Configuration.DirectMessageAccessDataViewGuid.HasValue )
            {
                return true;
            }

            return context.DirectMessageAccessPersonIds != null
                && context.DirectMessageAccessPersonIds.Contains( person.Id );
        }

        /// <summary>
        /// Signs an ES256 church token. On a bad key, returns InvalidKey with no exception text.
        /// </summary>
        private static ChatMintResult Sign( ChatMintResult result, ChatPlatformConfiguration config, string scope, Guid? subject )
        {
            try
            {
                var jwk = new JsonWebKey( config.PrivateKey );
                if ( !ChatSigningKey.IsUsable( jwk ) )
                {
                    return Fail( ChatMintGate.InvalidKey );
                }

                var kid = jwk.Kid;
                var now = DateTime.UtcNow;
                var expires = now.AddMinutes( ChurchTokenLifetimeMinutes );

                // The Rock version rides in every church token so the platform can tell a Rock
                // too old for it to update. It is advisory only and never decides access.
                var claims = new List<Claim>
                {
                    new Claim( "tid", config.TenantId.Value.ToString() ),
                    new Claim( "kid", kid ),
                    new Claim( "scp", scope ),
                    new Claim( "cv", VersionInfo.VersionInfo.GetRockSemanticVersionNumber() )
                };

                if ( subject.HasValue )
                {
                    claims.Add( new Claim( JwtRegisteredClaimNames.Sub, subject.Value.ToString() ) );
                }

                // Which closing of chat this follows, by the settings as saved now. One signed before chat
                // was last closed carries a lower number, and the platform refuses it.
                if ( scope == PersonScope && config.DoorEpoch > 0 )
                {
                    claims.Add( new Claim( "ep", config.DoorEpoch.ToString( CultureInfo.InvariantCulture ), ClaimValueTypes.Integer64 ) );
                }

                // The church's GIF switch rides with the person, refreshed with every token, so a
                // change reaches the platform within one token's life. Absent means off, which is
                // also how a Rock that predates the switch reads. A sync never sends a message.
                if ( config.AreGifsEnabled && scope == PersonScope )
                {
                    claims.Add( new Claim( "gifs", "true", ClaimValueTypes.Boolean ) );
                }

                // Whether this church's missed chat emails go out rides the same way, from the one
                // answer the job sends by, so a person's own switch is greyed whenever the job would
                // send nothing. It only greys: the job and the platform decide what is sent.
                if ( scope == PersonScope && IsMissedEmailClaimed( config ) )
                {
                    claims.Add( new Claim( "missed_email", "true", ClaimValueTypes.Boolean ) );
                }

                // The link preview switch rides the same way: the platform reads a linked page
                // only for a message sent under a token that says so, and absent means off.
                if ( config.AreLinkPreviewsEnabled && scope == PersonScope )
                {
                    claims.Add( new Claim( "previews", "true", ClaimValueTypes.Boolean ) );
                }

                var credentials = new SigningCredentials( jwk, SecurityAlgorithms.EcdsaSha256 );
                var descriptor = new SecurityTokenDescriptor
                {
                    Subject = new ClaimsIdentity( claims ),
                    NotBefore = now,
                    IssuedAt = now,
                    Expires = expires,
                    SigningCredentials = credentials
                };

                var handler = new JwtSecurityTokenHandler();
                var token = handler.CreateJwtSecurityToken( descriptor );
                token.Header["kid"] = kid;
                token.Header["typ"] = "JWT";

                var written = handler.WriteToken( token );
                var parsed = handler.ReadJwtToken( written );

                result.ChurchToken = written;
                result.Kid = kid;
                result.ExpiresAtUtc = new DateTimeOffset( parsed.ValidTo, TimeSpan.Zero );
                result.ErrorMessage = null;
                return result;
            }
            catch
            {
                return Fail( ChatMintGate.InvalidKey );
            }
        }

        /// <summary>
        /// Whether a person token says the church's missed message emails go out. A read that fails
        /// says no: her switch then shows greyed, which errs toward no email, and the sign-in this
        /// runs inside goes on, since a claim that only greys a switch is never worth a person's
        /// way into chat.
        /// </summary>
        /// <param name="config">The church's chat settings.</param>
        /// <returns><c>true</c> only when the switch was read and the emails go out.</returns>
        private static bool IsMissedEmailClaimed( ChatPlatformConfiguration config )
        {
            try
            {
                return ChatPlatformEventHelper.IsMissedEmailOn( config );
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( exception );
                return false;
            }
        }

        /// <summary>
        /// Builds a failed result with no token and no exception text.
        /// </summary>
        private static ChatMintResult Fail( ChatMintGate gate )
        {
            return new ChatMintResult { Gate = gate };
        }

        /// <summary>
        /// The date the three parts name, when they name a real one that somebody alive may have been
        /// born on: from the first year Rock's date pickers offer until today.
        /// </summary>
        /// <param name="year">The year given.</param>
        /// <param name="month">The month given.</param>
        /// <param name="day">The day given.</param>
        /// <returns>The date, or null when the parts do not make one chat may record.</returns>
        private static DateTime? ToBirthDate( int year, int month, int day )
        {
            if ( year < FirstBirthYear || year > 9999 || month < 1 || month > 12 )
            {
                return null;
            }

            if ( day < 1 || day > DateTime.DaysInMonth( year, month ) )
            {
                return null;
            }

            var date = new DateTime( year, month, day );

            return date > RockDateTime.Today ? ( DateTime? ) null : date;
        }

        #endregion Private Methods
    }

    #region DTOs

    /// <summary>
    /// The stable codes a birthdate save answers with.
    /// </summary>
    internal static class ChatBirthdateCode
    {
        /// <summary>
        /// The birthdate was written.
        /// </summary>
        public const string Saved = "saved";

        /// <summary>
        /// Rock already holds a birthdate, or a part of one this date disagrees with.
        /// </summary>
        public const string BirthdateRecorded = "birthdate_recorded";

        /// <summary>
        /// Chat is not asking this person for a birthdate.
        /// </summary>
        public const string NotAsked = "not_asked";

        /// <summary>
        /// The date is incomplete, does not exist, is after today, or is too long ago.
        /// </summary>
        public const string InvalidDate = "invalid_date";

        /// <summary>
        /// The church's own workflow stopped the save.
        /// </summary>
        public const string NotSaved = "not_saved";

        /// <summary>
        /// Nobody is signed in.
        /// </summary>
        public const string SignInRequired = "sign_in_required";
    }

    /// <summary>
    /// What became of a browser's push token at sign-out.
    /// </summary>
    internal enum ChatPushUnregisterOutcome
    {
        /// <summary>
        /// The browser kept no token, so there was nothing to remove.
        /// </summary>
        NoToken,

        /// <summary>
        /// Nobody was signed in, or the gates refused the person, so nothing was called.
        /// </summary>
        Refused,

        /// <summary>
        /// The platform removed the token.
        /// </summary>
        Removed,

        /// <summary>
        /// The platform held no such token in the person's church.
        /// </summary>
        NotHeld,

        /// <summary>
        /// The platform could not be reached or refused the call.
        /// </summary>
        Failed
    }

    /// <summary>
    /// Ordered session gates that run before a church token is minted.
    /// </summary>
    internal enum ChatMintGate
    {
        Ok,
        SignInRequired,
        NotConfigured,

        /// <summary>
        /// The organization turned chat off, or is turning it off or on again.
        /// </summary>
        ChatOff,

        /// <summary>
        /// The organization's chat subscription has ended.
        /// </summary>
        ChatEnded,

        /// <summary>
        /// Rock may be a copy or a restored backup, or cannot read what it was set up with, so chat
        /// waits for staff.
        /// </summary>
        ChatPaused,
        Deceased,
        Inactive,
        Banned,
        AgeVerificationRequired,
        AgeRestricted,

        /// <summary>
        /// The page that holds chat does not let the person view it.
        /// </summary>
        NoPageAccess,
        NoPrimaryAlias,
        InvalidKey,
        GateUnavailable,

        /// <summary>
        /// The person is a chat bot's own person, which posts only through the Chat Bots page and
        /// the workflow action and never holds a session of its own.
        /// </summary>
        Bot
    }

    /// <summary>
    /// Outcome of a session gate, mint, or enrolment. Never carries exception text.
    /// </summary>
    internal sealed class ChatMintResult
    {
        public bool Success => Gate == ChatMintGate.Ok;

        public ChatMintGate Gate { get; set; }

        public string ChurchToken { get; set; }

        public DateTimeOffset? ExpiresAtUtc { get; set; }

        public Guid? PersonAliasGuid { get; set; }

        public Guid? TenantId { get; set; }

        public string Kid { get; set; }

        /// <summary>
        /// Whether this person may start a direct message. Evaluated once at
        /// session open from the DM Access Data View. Not a token claim.
        /// </summary>
        public bool CanStartDm { get; set; }

        /// <summary>
        /// Whether the enrolment this outcome came from added the person to chat just now, so
        /// the platform has no row for them until they are pushed.
        /// </summary>
        public bool IsNewlyEnrolled { get; set; }

        /// <summary>
        /// Always left null. Failures are the <see cref="Gate"/> value, never
        /// an exception message that could leak key material.
        /// </summary>
        public string ErrorMessage { get; set; }
    }

    #endregion DTOs
}
