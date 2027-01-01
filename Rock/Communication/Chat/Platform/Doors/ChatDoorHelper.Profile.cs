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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Lava;
using Rock.Logging;
using Rock.Model;
using Rock.Security;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// The read behind a person's profile card: the contact details and the church's own template
    /// that Rock alone holds, read as the card opens and never copied to the chat platform.
    /// </summary>
    /// <remarks>
    /// A partial of its own because, unlike every other door, it changes nothing and renders a
    /// church's Lava for another person to see, and the mobile app will be its second caller.
    /// </remarks>
    internal static partial class ChatDoorHelper
    {
        /// <summary>
        /// A bot's card: its description as plain text and, for someone Rock lets edit the bot,
        /// the address that opens it on the Chat Bots page; nothing else.
        /// </summary>
        /// <param name="bot">The bot.</param>
        /// <param name="viewer">The person looking, or null for nobody signed in.</param>
        /// <returns>The card's details.</returns>
        internal static ChatProfileDetailsBag BotCard( ChatBot bot, Person viewer )
        {
            return new ChatProfileDetailsBag
            {
                IsBot = true,
                BotDescription = bot.Description.IsNullOrWhiteSpace() ? null : bot.Description.Trim(),
                BotPageUrl = BotPageUrlOf( bot, viewer )
            };
        }

        /// <summary>
        /// How many different people's details one person may read in a minute. Someone opening
        /// cards by hand reaches a handful; the bound is there so the contact details of a whole
        /// church cannot be read off in one sitting by anyone who can chat. An estimate, not a
        /// measurement.
        /// </summary>
        internal const int MaxProfilesReadPerMinute = 30;

        /// <summary>
        /// How many reads, the same person again included, one person may make in a minute. Reading
        /// someone again shows nothing new, so this is far above the people bound and only stops a
        /// loop from running the church's template without end. An estimate, not a measurement:
        /// about two cards a second for a whole minute.
        /// </summary>
        internal const int MaxProfileReadsPerMinute = 120;

        private static readonly TimeSpan ProfileReadPeriod = TimeSpan.FromMinutes( 1 );

        // Held while a viewer's window is found or made and a read counted in it, so two reads at
        // once can neither each make a window of their own nor both take the last place in one.
        // Only a cache lookup and a set run under it, so one lock for every viewer costs nothing felt.
        private static readonly object ProfileReadsLock = new object();

        /// <summary>
        /// Reads the plain facts and the profile address for the app, without the church's template.
        /// </summary>
        internal static Task<ChatProfileDetailsBag> GetProfileDetailsAsync( Person viewer, Guid personAliasGuid, RockContext rockContext )
        {
            return ReadProfileDetailsAsync( viewer, personAliasGuid, ChatPlatformConfigurationService.Read(), null, rockContext, includeWebContent: false );
        }

        /// <summary>
        /// The contact details and template output a person shows on their profile card, for the
        /// person looking. The browser names only whose card it is. Rock decides everything but a
        /// block, which only the chat platform holds: its answer can take the details away and never
        /// give them.
        /// </summary>
        /// <param name="viewer">The person looking.</param>
        /// <param name="personAliasGuid">The person on the card, by any of their aliases.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="mergeFields">Makes the page's common merge fields for the person looking, which the template sees beside the person on the card; called only when the template runs.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The details, or an empty answer wherever chat would not show this person to this viewer.</returns>
        internal static Task<ChatProfileDetailsBag> GetProfileDetailsAsync( Person viewer, Guid personAliasGuid, ChatPlatformConfiguration configuration, Func<IDictionary<string, object>> mergeFields, RockContext rockContext )
        {
            return ReadProfileDetailsAsync( viewer, personAliasGuid, configuration, mergeFields, rockContext, includeWebContent: true );
        }

        /// <summary>
        /// Reads the same facts for both clients. Only the web card needs a bot's page or HTML.
        /// </summary>
        private static async Task<ChatProfileDetailsBag> ReadProfileDetailsAsync( Person viewer, Guid personAliasGuid, ChatPlatformConfiguration configuration, Func<IDictionary<string, object>> mergeFields, RockContext rockContext, bool includeWebContent )
        {
            // The session gates and nothing more: the Direct Message Access data view is not read,
            // since nothing here starts a conversation.
            var context = new ChatSessionContext { Configuration = configuration };

            if ( !ChatSessionHelper.Evaluate( viewer, context, rockContext ).Success )
            {
                return new ChatProfileDetailsBag();
            }

            // Counted before anything about the person is read, so a refused read costs nothing.
            if ( !TryAdmitProfileRead( viewer.Id, personAliasGuid ) )
            {
                return new ChatProfileDetailsBag();
            }

            // Any alias, so a card opened under an alias merged away still finds the person.
            var target = new PersonAliasService( rockContext ).Queryable()
                .Where( a => a.Guid == personAliasGuid )
                .Select( a => a.Person )
                .FirstOrDefault();

            // A bot's card is its description, as plain text, and for its editor the way to its
            // page: no template runs for it, no profile page is offered, and nothing of its person
            // record is shown. Asked after the viewer gate and the count, so a bot's card is read
            // under the same limits.
            if ( target != null )
            {
                var bot = new ChatBotService( rockContext ).Queryable().AsNoTracking().FirstOrDefault( b => b.PersonId == target.Id );
                if ( bot != null )
                {
                    return BotCard( bot, includeWebContent ? viewer : null );
                }
            }

            // Nobody chat itself refuses, by the same gates, and nobody chat has never seen: without
            // the second, a church that shows details by default would hand out the email of any
            // person whose alias leaked from another page.
            if ( target == null
                || !ChatSessionHelper.Evaluate( target, context, rockContext ).Success
                || !IsEnrolledInChat( target.Id, rockContext ) )
            {
                return new ChatProfileDetailsBag();
            }

            // Given whether or not the person shows their details: the page asks its own security,
            // so their chat setting cannot hide their record from staff who may open it anyway.
            var personProfileUrl = PersonProfileUrlOf( configuration, viewer, target );

            // Asked whatever the setting says, so a card is hidden in the same time and the same words
            // for somebody the person blocked as for everybody while the setting is off. The rest of the
            // read stays in the web request, which the church's template may ask about.
            var isShownToViewer = await IsShownToViewerAsync( viewer, personAliasGuid );

            if ( !isShownToViewer.HasValue )
            {
                return new ChatProfileDetailsBag { IsCheckFailed = true, PersonProfileUrl = personProfileUrl };
            }

            if ( !isShownToViewer.Value || !IsShowingProfileDetails( target.IsChatProfilePublic, configuration.AreChatProfilesVisible ) )
            {
                return new ChatProfileDetailsBag { PersonProfileUrl = personProfileUrl };
            }

            var mobile = ReadListedMobilePhone( target.Id, rockContext );

            return new ChatProfileDetailsBag
            {
                IsShown = true,
                PersonProfileUrl = personProfileUrl,

                // An address Rock knows no longer works is left out; one the person asked not to be
                // sent bulk email at is still theirs to be reached at one to one.
                Email = !string.IsNullOrWhiteSpace( target.Email ) && target.IsEmailActive ? target.Email.Trim() : null,
                MobilePhone = mobile?.NumberFormatted,
                MobilePhoneUri = mobile != null ? ToTelUri( mobile.CountryCode, mobile.Number ) : null,
                LavaHtml = includeWebContent ? RenderProfileTemplate( configuration, mergeFields, viewer, target ) : null
            };
        }

        /// <summary>
        /// Whether the chat platform, asked as the person looking, says this person shows them their
        /// details. It says no alike for the setting and for somebody the person blocked, so nobody is
        /// told of a block here either. Without an answer nothing is shown, an email or a phone never on
        /// a guess, and the card says that it could not tell. The client logs why, whether it was the
        /// question or the sign-in before it that failed.
        /// </summary>
        /// <param name="viewer">The person looking, whom the platform is asked as.</param>
        /// <param name="personAliasGuid">The person on the card.</param>
        /// <returns>Whether the platform says the details show, or null when it gave no answer in time.</returns>
        private static async Task<bool?> IsShownToViewerAsync( Person viewer, Guid personAliasGuid )
        {
            using ( var timeout = new CancellationTokenSource( ChatPlatformSyncHelper.AwaitedPushBudget ) )
            {
                try
                {
                    var question = new JObject { ["p_person_alias_guid"] = personAliasGuid.ToString( "D" ) };
                    var answer = await ChatPlatformSyncHelper.PersonClient().CallAsync( viewer, "chat_shows_details", question, timeout.Token, false, true ).ConfigureAwait( false );

                    var isShown = answer.IsOk ? ( answer.Value as JObject )?["shows_details"] : null;

                    return isShown?.Type == JTokenType.Boolean ? ( bool ) isShown : ( bool? ) null;
                }
                catch ( OperationCanceledException )
                {
                    return null;
                }
            }
        }

        /// <summary>
        /// The one address View Profile opens for a person, or null where the viewer may not open it.
        /// </summary>
        /// <param name="configuration">The church's chat settings, which may name an address of its own.</param>
        /// <param name="viewer">The person looking, or null for nobody signed in.</param>
        /// <param name="target">The person whose profile it is, whom chat already shows to the viewer.</param>
        /// <returns>A whole web address or a path of this Rock, or null.</returns>
        internal static string PersonProfileUrlOf( ChatPlatformConfiguration configuration, Person viewer, Person target )
        {
            return PersonProfileUrlsOf( configuration, viewer, new[] { target } ).Single();
        }

        /// <summary>
        /// For each of many people what <see cref="PersonProfileUrlOf"/> says, asked for together.
        /// </summary>
        /// <param name="configuration">The church's chat settings, which may name an address of its own.</param>
        /// <param name="viewer">The person looking, or null for nobody signed in.</param>
        /// <param name="targets">The people, whom chat already shows to the viewer.</param>
        /// <returns>An address or null for each, in the same order.</returns>
        internal static List<string> PersonProfileUrlsOf( ChatPlatformConfiguration configuration, Person viewer, IReadOnlyCollection<Person> targets )
        {
            if ( configuration.ViewProfileAddress.IsNotNullOrWhiteSpace() )
            {
                return ChatLinkAddress.ReadAll( targets.Select( target => (configuration.ViewProfileAddress, ( IDictionary<string, string> ) new Dictionary<string, string>
                {
                    [ChatLinkAddress.PersonGuidName] = target.Guid.ToString(),
                    [ChatLinkAddress.PersonIdName] = target.Id.ToString()
                }) ), viewer ).Select( link => link.Url ).ToList();
            }

            var page = PageCache.Get( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES.AsGuid() );
            var mayView = viewer != null && page?.IsAuthorized( Authorization.VIEW, viewer ) == true;

            // The person's key rather than their id, as Rock's own lists link to the page, so the
            // address does not count off the church's records one by one.
            return targets
                .Select( target => mayView
                    ? new PageReference( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES, new Dictionary<string, string> { ["PersonId"] = target.IdKey } ).BuildUrl()
                    : null )
                .ToList();
        }

        /// <summary>
        /// Whether a person's profile details show to others: their own setting where they chose
        /// one, else the church's default. The same words the projection sends to the platform,
        /// so the card's details block and Rock's answer agree.
        /// </summary>
        /// <param name="personSetting">The person's own setting, or null when they never chose.</param>
        /// <param name="churchDefault">The church's default.</param>
        /// <returns>True when the details show.</returns>
        internal static bool IsShowingProfileDetails( bool? personSetting, bool churchDefault )
        {
            return personSetting ?? churchDefault;
        }

        /// <summary>
        /// The tel: address a phone dials from a card, in international form when Rock knows the
        /// country code.
        /// </summary>
        /// <param name="countryCode">The number's country code, or blank.</param>
        /// <param name="number">The number as Rock stores it.</param>
        /// <returns>The address, or null when the number has no digits.</returns>
        internal static string ToTelUri( string countryCode, string number )
        {
            var digits = new string( ( number ?? string.Empty ).Where( char.IsDigit ).ToArray() );
            if ( digits.Length == 0 )
            {
                return null;
            }

            var country = new string( ( countryCode ?? string.Empty ).Where( char.IsDigit ).ToArray() );
            return country.Length > 0 ? "tel:+" + country + digits : "tel:" + digits;
        }

        /// <summary>
        /// Whether chat knows this person from somewhere that is open, by the projection's own three
        /// arms: the Chat People marker in any state; an active membership of the Ban List or the Chat
        /// Administrators; or an active membership of a group that is a channel now. Somebody known
        /// only from groups that closed keeps their name on what they wrote, and is found no more.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>True when the projection would send this person as somebody who can be found.</returns>
        internal static bool IsEnrolledInChat( int personId, RockContext rockContext )
        {
            var chatPeople = Guid.Parse( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE );
            var banList = Guid.Parse( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST );
            var administrators = Guid.Parse( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS );

            return rockContext.Set<GroupMember>().Any( m =>
                m.PersonId == personId
                && ( m.Group.Guid == chatPeople
                    || ( m.GroupMemberStatus == GroupMemberStatus.Active
                        && !m.IsArchived
                        && ( m.Group.Guid == banList
                            || m.Group.Guid == administrators
                            || ( m.Group.IsActive
                                && !m.Group.IsArchived
                                && m.Group.GroupType.IsChatAllowed
                                && ( m.Group.IsChatEnabledOverride ?? m.Group.GroupType.IsChatEnabledForAllGroups ) ) ) ) ) );
        }

        /// <summary>
        /// The person's mobile phone, unless Rock marks it unlisted.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The number, or null.</returns>
        private static PhoneNumber ReadListedMobilePhone( int personId, RockContext rockContext )
        {
            var mobileTypeId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE.AsGuid() );
            if ( !mobileTypeId.HasValue )
            {
                return null;
            }

            return new PhoneNumberService( rockContext ).Queryable()
                .AsNoTracking()
                .Where( p => p.PersonId == personId && p.NumberTypeValueId == mobileTypeId.Value && !p.IsUnlisted )
                .OrderBy( p => p.Id )
                .FirstOrDefault();
        }

        /// <summary>
        /// The church's profile card template rendered for this person and this viewer, made safe
        /// to draw in the viewer's page, or null when there is none or it failed.
        /// </summary>
        /// <param name="configuration">The church's chat settings, which hold the template and its commands.</param>
        /// <param name="mergeFields">Makes the page's common merge fields for the viewer.</param>
        /// <param name="viewer">The person looking.</param>
        /// <param name="target">The person on the card.</param>
        /// <returns>The safe HTML, or null.</returns>
        private static string RenderProfileTemplate( ChatPlatformConfiguration configuration, Func<IDictionary<string, object>> mergeFields, Person viewer, Person target )
        {
            var template = configuration.ProfileCardLavaTemplate;
            if ( string.IsNullOrWhiteSpace( template ) )
            {
                return null;
            }

            // Made only here, once a template will run, since the common fields read the page, the
            // person and the church's own fields; the person on the card is the one field this
            // adds, and CurrentPerson stays the viewer.
            var common = mergeFields?.Invoke();
            var fields = common != null ? new Dictionary<string, object>( common ) : new Dictionary<string, object>();
            fields["CurrentPerson"] = viewer;
            fields["Person"] = target;

            var parameters = new LavaRenderParameters
            {
                Context = LavaService.NewRenderContext( fields, configuration.ProfileCardEnabledLavaCommands ?? new List<string>() ),

                // An error's text is meant for the person who wrote the template, never for
                // everyone who opens a card, so it is logged instead.
                ExceptionHandlingStrategy = ExceptionHandlingStrategySpecifier.Ignore
            };

            var result = LavaService.RenderTemplate( template, parameters );
            if ( result.HasErrors )
            {
                RockLogger.LoggerFactory.CreateLogger( typeof( ChatDoorHelper ).FullName )
                    .LogWarning( "The chat profile card template failed for person {PersonId}: {Error}", target.Id, result.Error?.Message );
                return null;
            }

            // The church's own hosts, the only ones an image may load from as a card opens: its
            // application roots and every domain its active sites answer on, where its images live.
            var html = ChatProfileHtml.Sanitize( result.Text, ChatLinkAddress.OwnHosts() );
            return string.IsNullOrWhiteSpace( html ) ? null : html;
        }

        /// <summary>
        /// Counts one read of a person's card in the viewer's window, held in Rock's cache, unless
        /// the window has no room left.
        /// </summary>
        /// <param name="viewerId">The person looking.</param>
        /// <param name="personAliasGuid">The person read.</param>
        /// <returns>True when the read is allowed.</returns>
        private static bool TryAdmitProfileRead( int viewerId, Guid personAliasGuid )
        {
            var now = RockDateTime.Now;

            lock ( ProfileReadsLock )
            {
                // The window decides when its minute ends; the cache's expiry, the same minute, only frees it.
                var window = ( ProfileReadWindow ) RockCache.GetOrAddExisting(
                    "ChatProfileReads:" + viewerId,
                    "Chat",
                    () => new ProfileReadWindow( MaxProfilesReadPerMinute, MaxProfileReadsPerMinute, now ),
                    ProfileReadPeriod );

                return window.TryAdmit( personAliasGuid, now );
            }
        }

        /// <summary>
        /// The reads one viewer has made in one minute: how many different people, and how many
        /// reads in all. Reading the same person again is admitted while there is room for reads,
        /// so reopening a card is not refused at the people bound.
        /// </summary>
        /// <remarks>
        /// Not safe to share between threads on its own; the caller holds the lock.
        /// </remarks>
        internal sealed class ProfileReadWindow
        {
            private readonly HashSet<Guid> _people = new HashSet<Guid>();
            private readonly int _maxPeople;
            private readonly int _maxReads;
            private DateTime _startedAt;
            private int _reads;

            /// <summary>
            /// Initializes a new instance of the <see cref="ProfileReadWindow"/> class.
            /// </summary>
            /// <param name="maxPeople">The most different people a minute allows.</param>
            /// <param name="maxReads">The most reads a minute allows, the same person again included.</param>
            /// <param name="startedAt">When the first minute starts.</param>
            internal ProfileReadWindow( int maxPeople, int maxReads, DateTime startedAt )
            {
                _maxPeople = maxPeople;
                _maxReads = maxReads;
                _startedAt = startedAt;
            }

            /// <summary>
            /// Counts a read of this person, unless the minute already holds the most allowed; a
            /// minute that has ended gives way to a new one first.
            /// </summary>
            /// <param name="personAliasGuid">The person read.</param>
            /// <param name="now">When the read is made.</param>
            /// <returns>True when the read is allowed.</returns>
            internal bool TryAdmit( Guid personAliasGuid, DateTime now )
            {
                if ( now - _startedAt >= ProfileReadPeriod )
                {
                    _startedAt = now;
                    _people.Clear();
                    _reads = 0;
                }

                if ( _reads >= _maxReads )
                {
                    return false;
                }

                if ( !_people.Contains( personAliasGuid ) )
                {
                    if ( _people.Count >= _maxPeople )
                    {
                        return false;
                    }

                    _people.Add( personAliasGuid );
                }

                _reads++;
                return true;
            }
        }
    }
}
