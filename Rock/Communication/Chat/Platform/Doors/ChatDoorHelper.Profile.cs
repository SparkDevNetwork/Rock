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

using Microsoft.Extensions.Logging;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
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
        /// Reads the plain facts for the app without opening a page or running the church's template.
        /// </summary>
        internal static ChatProfileDetailsBag GetProfileDetails( Person viewer, Guid personAliasGuid, RockContext rockContext )
        {
            return ReadProfileDetails( viewer, personAliasGuid, ChatPlatformConfigurationService.Read(), null, null, rockContext, includeWebContent: false );
        }

        /// <summary>
        /// The contact details and template output a person shows on their profile card, for the
        /// person looking. Everything is decided here from Rock: the browser names only whose card
        /// it is, and nothing it or the chat platform says about that person is trusted.
        /// </summary>
        /// <param name="viewer">The person looking.</param>
        /// <param name="personAliasGuid">The person on the card, by any of their aliases.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="personProfilePage">The block's Person Profile Page setting as Rock stores a linked page, or blank for none.</param>
        /// <param name="mergeFields">Makes the page's common merge fields for the person looking, which the template sees beside the person on the card; called only when the template runs.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The details, or an empty answer wherever chat would not show this person to this viewer.</returns>
        internal static ChatProfileDetailsBag GetProfileDetails( Person viewer, Guid personAliasGuid, ChatPlatformConfiguration configuration, string personProfilePage, Func<IDictionary<string, object>> mergeFields, RockContext rockContext )
        {
            return ReadProfileDetails( viewer, personAliasGuid, configuration, personProfilePage, mergeFields, rockContext, includeWebContent: true );
        }

        /// <summary>
        /// Reads the same facts for both clients. Only the web card needs page links or HTML.
        /// </summary>
        private static ChatProfileDetailsBag ReadProfileDetails( Person viewer, Guid personAliasGuid, ChatPlatformConfiguration configuration, string personProfilePage, Func<IDictionary<string, object>> mergeFields, RockContext rockContext, bool includeWebContent )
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
            var personProfileUrl = includeWebContent ? PersonProfileUrlOf( personProfilePage, viewer, target ) : null;

            if ( !IsShowingProfileDetails( target.IsChatProfilePublic, configuration.AreChatProfilesVisible ) )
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
        /// Whether the person looking may open the block's person profile page, which decides
        /// whether chat offers a link to a person's page in Rock at all.
        /// </summary>
        /// <param name="personProfilePage">The block's Person Profile Page setting as Rock stores a linked page, or blank for none.</param>
        /// <param name="viewer">The person looking, or null when nobody is signed in.</param>
        /// <returns>True when the page exists and lets the person view it.</returns>
        internal static bool MayViewProfile( string personProfilePage, Person viewer )
        {
            if ( viewer == null )
            {
                return false;
            }

            // The setting names a page, and maybe one of its routes, by guid; a page since deleted
            // reads as none.
            var reference = new PageReference( personProfilePage );
            var page = reference.PageId > 0 ? PageCache.Get( reference.PageId ) : null;

            return page != null && page.IsAuthorized( Authorization.VIEW, viewer );
        }

        /// <summary>
        /// The address of a person's page in Rock for the person looking, or null when the block's
        /// person profile page does not let them view it.
        /// </summary>
        /// <param name="personProfilePage">The block's Person Profile Page setting as Rock stores a linked page, or blank for none.</param>
        /// <param name="viewer">The person looking.</param>
        /// <param name="target">The person whose page it is, whom chat already shows to the viewer.</param>
        /// <returns>The address on this site, or null.</returns>
        private static string PersonProfileUrlOf( string personProfilePage, Person viewer, Person target )
        {
            if ( !MayViewProfile( personProfilePage, viewer ) )
            {
                return null;
            }

            // The person's key rather than their id, as Rock's own lists link to the page, so the
            // address does not count off the church's records one by one.
            return new PageReference( personProfilePage, new Dictionary<string, string> { ["PersonId"] = target.IdKey } ).BuildUrl();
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
            var siteHosts = ChatProfileHtml.SiteHostsOf(
                new[] { GlobalAttributesCache.Value( "PublicApplicationRoot" ), GlobalAttributesCache.Value( "InternalApplicationRoot" ) },
                SiteCache.GetAllActiveSites().SelectMany( site => site.SiteDomainNames ?? Enumerable.Empty<string>() ) );

            var html = ChatProfileHtml.Sanitize( result.Text, siteHosts );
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
