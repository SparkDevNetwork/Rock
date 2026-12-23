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
using System.Linq;

using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Model;
using Rock.ViewModels.Blocks.Administration.SparkConnectedServices;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// What the chat card and its setup form show, read from Rock alone, so that they work while Spark
    /// cannot be reached.
    /// </summary>
    internal static class ChatCard
    {
        #region Constants

        // The end of a subscription is worth a warning only once there is something to do about it.
        private static readonly TimeSpan EndNotice = TimeSpan.FromDays( 30 );

        // Chat is meant to be restated at least once a day, and a change is meant to arrive in minutes.
        private static readonly TimeSpan LongestCopyAge = TimeSpan.FromHours( 25 );

        private static readonly TimeSpan LongestWait = TimeSpan.FromHours( 1 );

        // Rock's own pulse job runs every few minutes wherever jobs run at all.
        private static readonly TimeSpan LongestPulse = TimeSpan.FromHours( 1 );

        #endregion Constants

        #region Methods

        /// <summary>
        /// Reads the card.
        /// </summary>
        /// <param name="context">The context to read in.</param>
        /// <param name="mayManage">Whether whoever looks may set chat up, turn it off or turn it on.</param>
        /// <returns>The card. It holds neither the signing key nor an id of the chat platform.</returns>
        internal static ChatConfigurationBag Read( RockContext context, bool mayManage )
        {
            var configuration = ChatPlatformConfigurationService.ReadForSession( context );
            var state = configuration.State;
            var settingsPage = PageCache.Get( ChatShippedObjects.ConfigurationPageGuid.AsGuid() );

            var bag = new ChatConfigurationBag
            {
                State = state.ToString(),
                CanManage = mayManage,
                ChatConfigurationUrl = PageUrl( settingsPage, null, null )
            };

            if ( state == ChatState.NotSetUp )
            {
                bag.IsStreamChatUsed = ChatHelper.HasStoredKeys( context );
                bag.CannotSetUpReason = ChatLifecycle.CannotEnableReason();

                return bag;
            }

            var now = DateTimeOffset.UtcNow;

            if ( state == ChatState.On || state == ChatState.Opening )
            {
                var page = ChatAddress.Page( configuration, context, out _ );
                bag.ChatUrl = page == null ? null : ChatAddress.Url( new ChatLink { Page = page, IsPublic = true } );

                var holder = ChatAddress.HolderOf( "chat", context );
                bag.ChatAddressHolder = holder?.Text;
                bag.IsChatAddressHolderShortLink = holder?.Category == "Short Link";
                bag.ChatAddressHolderUrl = holder == null ? null : HolderUrl( holder, bag.IsChatAddressHolderShortLink, context );

                if ( configuration.ServiceEndsAt.HasValue && configuration.ServiceEndsAt.Value - now < EndNotice )
                {
                    bag.EndsOnText = configuration.ServiceEndsAt.Value.ToOrganizationDateTime().ToString( "MMMM d", CultureInfo.CurrentCulture );
                }

                bag.LastSyncedText = WhenText( configuration.AppliedSyncCopy?.BeganAt );
                bag.IsSyncLate = now - configuration.SyncRequiredSince > LongestWait || now - configuration.AppliedSyncCopy?.BeganAt > LongestCopyAge;
                bag.NeedsAttention = state == ChatState.On && ( bag.IsSyncLate || configuration.SyncFailure != null );
            }

            if ( state == ChatState.Opening )
            {
                bag.IsFirstOpening = configuration.AppliedSyncCopy == null;
                bag.Problem = Problem( configuration, context );

                if ( bag.IsFirstOpening )
                {
                    var count = new ChatSetupSelection( context, new ChatSetup() ).CountRooms();
                    bag.RoomCount = count.Rooms;
                    bag.PersonCount = count.People;
                }
            }
            else if ( state == ChatState.Closing )
            {
                bag.Problem = configuration.DoorFailure == null ? null : UnansweredSentence;
            }
            else if ( state == ChatState.Paused )
            {
                bag.Problem = configuration.PausedSentence;
            }

            return bag;
        }

        /// <summary>
        /// Reads what the setup form opens with: what chat was already switched on for, and whoever opens it
        /// as the first Chat Administrator where there is none.
        /// </summary>
        /// <param name="context">The context to read in.</param>
        /// <param name="by">Who opens the form.</param>
        internal static ChatSetupOptionsBag ReadSetup( RockContext context, Person by )
        {
            var setup = new ChatSetup();
            var preview = new ChatSetupSelection( context, setup ).Preview();
            var hasAdministrator = preview.IsAdministratorsRunBySync || preview.AdministratorPersonIds.Any();

            return new ChatSetupOptionsBag
            {
                CurrentAdministrators = new PersonService( context ).GetByIds( preview.AdministratorPersonIds ).ToList().Select( p => p.FullName ).OrderBy( n => n ).ToList(),
                IsAdministratorListSynced = preview.IsAdministratorsRunBySync,
                HasStreamSelections = preview.LeftoverGroupTypes.Any() || preview.LeftoverGroups.Any(),
                Setup = new ChatSetupBag
                {
                    GroupTypes = preview.LeftoverGroupTypes.Select( ToListItem ).ToList(),
                    Groups = preview.LeftoverGroups.Select( ToListItem ).ToList(),
                    Administrator = hasAdministrator ? null : new ListItemBag { Value = by.PrimaryAliasGuid?.ToString(), Text = by.FullName },
                    MinimumAge = setup.MinimumAge,
                    OperationId = Guid.NewGuid()
                }
            };
        }

        /// <summary>
        /// Counts what enabling chat with a filled in form would make.
        /// </summary>
        /// <param name="context">The context to read in.</param>
        /// <param name="bag">The form.</param>
        internal static ChatSetupPreviewBag ReadPreview( RockContext context, ChatSetupBag bag )
        {
            var setup = ToSetup( context, bag );
            var preview = new ChatSetupSelection( context, setup ).Preview();
            var administrator = setup.AdministratorPersonId.HasValue ? new PersonService( context ).Get( setup.AdministratorPersonId.Value ) : null;
            var age = administrator == null ? ChatMintGate.Ok : ChatSessionHelper.EvaluateAge( administrator, setup.MinimumAge );

            return new ChatSetupPreviewBag
            {
                RoomCount = preview.RoomCount,
                PersonCount = preview.PersonCount,
                AllowedPersonCount = preview.MayEnterCount,
                PublicRoomCount = preview.PublicRoomCount,
                GroupStayingOffCount = preview.GroupsStayingOffCount,
                IsAdministratorAgeUnknown = age == ChatMintGate.AgeVerificationRequired,
                IsAdministratorTooYoung = age == ChatMintGate.AgeRestricted
            };
        }

        /// <summary>
        /// Reads a filled in form. A group type, group or person that is gone is left out.
        /// </summary>
        /// <param name="context">The context to read in.</param>
        /// <param name="bag">The form.</param>
        internal static ChatSetup ToSetup( RockContext context, ChatSetupBag bag )
        {
            var typeGuids = ( bag.GroupTypes ?? Enumerable.Empty<ListItemBag>() ).Select( t => t.Value.AsGuid() ).ToList();
            var groupGuids = ( bag.Groups ?? Enumerable.Empty<ListItemBag>() ).Select( g => g.Value.AsGuid() ).ToList();
            var aliasGuid = bag.Administrator?.Value.AsGuidOrNull();

            return new ChatSetup
            {
                GroupTypeIds = new GroupTypeService( context ).Queryable().Where( t => typeGuids.Contains( t.Guid ) ).Select( t => t.Id ).ToList(),
                GroupIds = new GroupService( context ).Queryable().Where( g => groupGuids.Contains( g.Guid ) ).Select( g => g.Id ).ToList(),
                AdministratorPersonId = aliasGuid.HasValue ? new PersonAliasService( context ).GetPersonId( aliasGuid.Value ) : null,
                MinimumAge = bag.MinimumAge,
                OperationId = bag.OperationId ?? Guid.Empty
            };
        }

        #endregion Methods

        #region Support

        private const string UnansweredSentence = "The chat platform did not confirm it yet.";

        /// <summary>
        /// Why chat does not open, as a sentence for the card, or null while it only takes its time.
        /// </summary>
        private static string Problem( ChatPlatformConfiguration configuration, RockContext context )
        {
            var now = RockDateTime.Now;
            var jobs = new ServiceJobService( context ).Queryable();

            var sync = Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB.AsGuid();
            if ( !jobs.Any( j => j.Guid == sync && j.IsActive == true ) )
            {
                return "The Chat Platform Sync job is missing or turned off.";
            }

            // An active job that has not run for this long says that none does.
            var pulse = Rock.SystemGuid.ServiceJob.JOB_PULSE.AsGuid();
            var lastPulse = jobs.Where( j => j.Guid == pulse && j.IsActive == true ).Select( j => j.LastSuccessfulRunDateTime ).FirstOrDefault();
            if ( now - lastPulse > LongestPulse )
            {
                return "Rock's job engine is not running.";
            }

            return configuration.SyncFailure != null ? "The last chat sync failed. Its job says why."
                : configuration.DoorFailure != null ? UnansweredSentence
                : null;
        }

        private static string HolderUrl( ListItemBag holder, bool isShortLink, RockContext context )
        {
            if ( isShortLink )
            {
                var guid = holder.Value.AsGuid();
                var linkId = new PageShortLinkService( context ).Queryable().Where( l => l.Guid == guid ).Select( l => ( int? ) l.Id ).FirstOrDefault();

                return linkId.HasValue ? PageUrl( PageCache.Get( Rock.SystemGuid.Page.SHORT_LINK.AsGuid() ), "ShortLinkId", linkId.ToString() ) : null;
            }

            return PageUrl( PageCache.Get( holder.Value.AsGuid() ), null, null );
        }

        private static string PageUrl( PageCache page, string key, string value )
        {
            return page == null ? null : ChatAddress.Url( new ChatLink
            {
                Page = page,
                Parameters = key == null ? null : new Dictionary<string, string> { [key] = value }
            } );
        }

        private static ListItemBag ToListItem( ChatSetupChoice choice )
        {
            return new ListItemBag { Value = choice.Guid.ToString(), Text = choice.Name };
        }

        /// <summary>
        /// A moment as people say it, such as "today at 9:15 AM", in the organization's time.
        /// </summary>
        private static string WhenText( DateTimeOffset? moment )
        {
            if ( !moment.HasValue )
            {
                return null;
            }

            var when = moment.Value.ToOrganizationDateTime();
            var days = ( RockDateTime.Today - when.Date ).Days;
            var day = days <= 0 ? "today" : days == 1 ? "yesterday" : "on " + when.ToString( "MMMM d", CultureInfo.CurrentCulture );

            return day + " at " + when.ToString( "t", CultureInfo.CurrentCulture );
        }

        #endregion Support
    }
}
