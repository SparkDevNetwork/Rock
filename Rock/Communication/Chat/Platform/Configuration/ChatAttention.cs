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

using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// What keeps part of chat from working, for whoever looks after it. Each thing is read from its
    /// own cause when the screen opens, so it goes away with that cause and never hides another.
    /// </summary>
    internal static class ChatAttention
    {
        /// <summary>
        /// The public address Rock ships as its setting's default, which is no organization's own.
        /// </summary>
        private const string ShippedPublicAddress = "http://www.organization.com/";

        /// <summary>
        /// The database compatibility level the full copy's queries need.
        /// </summary>
        private const int LowestCompatibilityLevel = 130;

        /// <summary>
        /// How long the hourly sync may go without a copy the platform applied.
        /// </summary>
        private static readonly TimeSpan SyncIsLateAfter = TimeSpan.FromHours( 3 );

        /// <summary>
        /// How long a change that needs a full copy may wait for it. Such a copy begins at once.
        /// </summary>
        private static readonly TimeSpan RequiredSyncIsLateAfter = TimeSpan.FromHours( 1 );

        /// <summary>
        /// How long before a subscription ends it is said, since only then is there something to do.
        /// </summary>
        private static readonly TimeSpan EndIsNearWithin = TimeSpan.FromDays( 30 );

        /// <summary>
        /// How long Rock's own pulse, a job that runs every minute, may be silent.
        /// </summary>
        private static readonly TimeSpan JobEngineIsOffAfter = TimeSpan.FromMinutes( 10 );

        /// <summary>
        /// Reads everything that needs attention.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="person">Whoever looks, who is given only links to pages they may view.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>What needs attention.</returns>
        internal static ChatConfigurationAttentionBag Read( ChatPlatformConfiguration configuration, Person person, RockContext rockContext )
        {
            var now = RockDateTime.Now;
            var guids = new[] { SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB.AsGuid(), SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid(), SystemGuid.ServiceJob.JOB_PULSE.AsGuid() };
            var jobs = new ServiceJobService( rockContext ).Queryable().Where( j => guids.Contains( j.Guid ) ).ToList();
            var syncJob = jobs.FirstOrDefault( j => j.Guid == guids[0] );
            var eventsJob = jobs.FirstOrDefault( j => j.Guid == guids[1] );
            var pulse = jobs.FirstOrDefault( j => j.Guid == guids[2] );

            var lastSyncedAt = configuration.AppliedSyncCopy?.BeganAt;
            var untilEnd = configuration.ServiceEndsAt - DateTimeOffset.UtcNow;

            var chatPage = ChatAddress.Page( configuration, rockContext, out _ );
            var templateGuid = SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES.AsGuid();

            return new ChatConfigurationAttentionBag
            {
                EndsOnText = untilEnd > TimeSpan.Zero && untilEnd < EndIsNearWithin ? ToDayText( ToRockTime( configuration.ServiceEndsAt.Value ), now ) : null,
                RenewUrl = UrlOf( SystemGuid.Page.SPARK_CONNECTED_SERVICES, person ),

                IsSyncLate = configuration.SyncFailure != null
                    || configuration.SyncRequiredSince < DateTimeOffset.UtcNow - RequiredSyncIsLateAfter
                    || lastSyncedAt < DateTimeOffset.UtcNow - SyncIsLateAfter,
                LastSyncedText = lastSyncedAt.HasValue ? ToTimeText( ToRockTime( lastSyncedAt.Value ), now ) : null,
                IsSyncJobOff = syncJob?.IsActive != true,
                SyncJobUrl = UrlOf( syncJob, person ),

                IsEventsJobOff = eventsJob?.IsActive != true,
                EventsJobUrl = UrlOf( eventsJob, person ),
                MissedEmailProblem = configuration.IsMissedEmailEnabled
                    ? ChatPlatformEventHelper.MissedEmailTemplateProblem( new SystemCommunicationService( rockContext ).Get( templateGuid ) )
                    : null,

                // Without the pulse nothing says whether jobs run, so nothing is claimed.
                IsJobEngineOff = pulse?.IsActive == true && !( pulse.LastRunDateTime > now - JobEngineIsOffAfter ),
                IsDatabaseTooOld = ReadCompatibilityLevel( rockContext ) < LowestCompatibilityLevel,

                IsPublicAddressMissing = IsPublicAddressMissing(),
                PublicAddressUrl = UrlOf( SystemGuid.Page.GLOBAL_ATTRIBUTES, person ),

                PeopleKeptOutByPageCount = configuration.PeopleKeptOutByPageCount > 0 ? configuration.PeopleKeptOutByPageCount : null,
                ChatPageUrl = chatPage == null ? null : UrlOf( SystemGuid.Page.PAGE_MAP, person, new Dictionary<string, string> { ["Page"] = chatPage.IdKey } )
            };
        }

        /// <summary>
        /// Whether Chat Configuration has anything to put right, other than a subscription that ends.
        /// </summary>
        /// <param name="attention">What was read.</param>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>True where its list is not empty.</returns>
        internal static bool IsAny( ChatConfigurationAttentionBag attention, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var administrators = SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid();

            return attention.IsSyncLate || attention.IsSyncJobOff || attention.IsEventsJobOff || attention.IsJobEngineOff
                || attention.IsDatabaseTooOld || attention.IsPublicAddressMissing || attention.MissedEmailProblem != null
                || attention.PeopleKeptOutByPageCount != null
                || ChatAddress.Read( configuration, rockContext ).IsNullOrWhiteSpace()
                || !new GroupMemberService( rockContext ).Queryable().Any( m => m.Group.Guid == administrators && m.GroupMemberStatus == GroupMemberStatus.Active );
        }

        /// <summary>
        /// Whether nobody gave Rock its public address. It is read as every link is written: the value
        /// stored, else the setting's default, where an organization may have put its own.
        /// </summary>
        /// <returns>True where links in emails and notifications cannot work.</returns>
        private static bool IsPublicAddressMissing()
        {
            var address = GlobalAttributesCache.Value( "PublicApplicationRoot" );

            return address.IsNullOrWhiteSpace() || address == ShippedPublicAddress;
        }

        /// <summary>
        /// The level now, not the one Rock read as it started, since it is raised while Rock runs.
        /// </summary>
        /// <returns>The level, or null where the login may not see it.</returns>
        private static int? ReadCompatibilityLevel( RockContext rockContext )
        {
            return rockContext.Database.SqlQuery<int?>( "SELECT CAST( [compatibility_level] AS INT ) FROM sys.databases WHERE [name] = DB_NAME()" ).FirstOrDefault();
        }

        private static string UrlOf( ServiceJob job, Person person )
        {
            return job == null ? null : UrlOf( SystemGuid.Page.SCHEDULED_JOB_DETAIL, person, new Dictionary<string, string> { ["ServiceJobId"] = job.IdKey } );
        }

        private static string UrlOf( string pageGuid, Person person, Dictionary<string, string> parameters = null )
        {
            var page = PageCache.Get( pageGuid.AsGuid() );

            return page?.IsAuthorized( Authorization.VIEW, person ) == true ? ChatAddress.Url( new ChatLink { Page = page, Parameters = parameters } ) : null;
        }

        private static DateTime ToRockTime( DateTimeOffset time )
        {
            return TimeZoneInfo.ConvertTime( time, RockDateTime.OrgTimeZoneInfo ).DateTime;
        }

        private static string ToDayText( DateTime day, DateTime now )
        {
            return day.ToString( day.Year == now.Year ? "MMMM d" : "MMMM d, yyyy", CultureInfo.InvariantCulture );
        }

        private static string ToTimeText( DateTime time, DateTime now )
        {
            var day = time.Date == now.Date ? "today" : time.Date == now.Date.AddDays( -1 ) ? "yesterday" : ToDayText( time, now );

            return $"{day} at {time.ToString( "h:mm tt", CultureInfo.InvariantCulture )}";
        }
    }
}
