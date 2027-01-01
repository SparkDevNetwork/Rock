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
        /// How long the events job, which runs every minute, may fail before it is said. One failed run
        /// is made good by the next.
        /// </summary>
        private static readonly TimeSpan EventsJobIsFailingAfter = TimeSpan.FromMinutes( 10 );

        private const string EventsJobKeepsFailing = "The Chat Platform Events job keeps failing, so emails about reports and missed messages may not go out. Its page says why.";

        /// <summary>
        /// How far back a run of the events job counts that met a report nobody may be emailed about. The
        /// platform offers such a report every few minutes and later every hour, and the runs in between
        /// succeed.
        /// </summary>
        private static readonly TimeSpan WaitingReportIsOfferedWithin = TimeSpan.FromMinutes( 75 );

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

                IsSyncLate = configuration.SyncFailure != null || IsAppliedCopyLate( configuration ),
                LastSyncedText = lastSyncedAt.HasValue ? ToTimeText( ToRockTime( lastSyncedAt.Value ), now ) : null,
                IsSyncJobOff = syncJob?.IsActive != true,
                SyncJobUrl = UrlOf( syncJob, person ),

                IsEventsJobOff = eventsJob?.IsActive != true,
                IsEventsJobFailing = EventsJobFailure( eventsJob, now, rockContext ) != null,
                EventsJobUrl = UrlOf( eventsJob, person ),
                MissedEmailProblem = configuration.IsMissedEmailEnabled
                    ? ChatPlatformEventHelper.MissedEmailTemplateProblem( new SystemCommunicationService( rockContext ).Get( templateGuid ) )
                    : null,

                // Without the pulse nothing says whether jobs run, so nothing is claimed.
                IsJobEngineOff = pulse?.IsActive == true && !( pulse.LastRunDateTime > now - JobEngineIsOffAfter ),
                IsDatabaseTooOld = ReadCompatibilityLevel( rockContext ) < LowestCompatibilityLevel,

                IsPublicAddressMissing = ChatAddress.PublicRoot() == null,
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

            return attention.IsSyncLate || attention.IsSyncJobOff || attention.IsEventsJobOff || attention.IsEventsJobFailing || attention.IsJobEngineOff
                || attention.IsDatabaseTooOld || attention.IsPublicAddressMissing || attention.MissedEmailProblem != null
                || attention.PeopleKeptOutByPageCount != null
                || ChatAddress.Read( configuration, rockContext ).IsNullOrWhiteSpace()
                || !new GroupMemberService( rockContext ).Queryable().Any( m => m.Group.Guid == administrators && m.GroupMemberStatus == GroupMemberStatus.Active );
        }

        /// <summary>
        /// Whether the newest full copy the platform applied is older than it should be, or a change has
        /// waited for one too long.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <returns>True where chat shows an old picture of the organization.</returns>
        internal static bool IsAppliedCopyLate( ChatPlatformConfiguration configuration )
        {
            return configuration.SyncRequiredSince < DateTimeOffset.UtcNow - RequiredSyncIsLateAfter
                || configuration.AppliedSyncCopy?.BeganAt < DateTimeOffset.UtcNow - SyncIsLateAfter;
        }

        /// <summary>
        /// Says what is wrong with the events job's work, or null where nothing is.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>One sentence, or null.</returns>
        internal static string EventsJobFailure( RockContext rockContext )
        {
            return EventsJobFailure( new ServiceJobService( rockContext ).Get( SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid() ), RockDateTime.Now, rockContext );
        }

        /// <summary>
        /// Whether a run of the sync job said that something is wrong with the events job's work.
        /// </summary>
        /// <param name="message">What the run said.</param>
        /// <returns>True where it did.</returns>
        internal static bool IsEventsJobFailureIn( string message )
        {
            return message?.Contains( EventsJobKeepsFailing ) == true || message?.Contains( ChatPlatformEventHelper.NobodyToAlert ) == true;
        }

        private static string EventsJobFailure( ServiceJob eventsJob, DateTime now, RockContext rockContext )
        {
            if ( IsFailing( eventsJob, now, rockContext ) )
            {
                return EventsJobKeepsFailing;
            }

            return eventsJob?.IsActive == true
                && new ServiceJobHistoryService( rockContext )
                    .GetServiceJobHistory( eventsJob.Id, now - WaitingReportIsOfferedWithin )
                    .Any( h => h.StatusMessage.Contains( ChatPlatformEventHelper.NobodyToAlert ) )
                ? ChatPlatformEventHelper.NobodyToAlert
                : null;
        }

        /// <summary>
        /// Whether the events job runs and has only failed for a while. Its last status does not say, since
        /// that reads "Running" during every run, and its last success may be from before chat was turned
        /// off, so its history has to show a failure at the beginning of that while.
        /// </summary>
        private static bool IsFailing( ServiceJob eventsJob, DateTime now, RockContext rockContext )
        {
            var since = now - EventsJobIsFailingAfter;

            if ( eventsJob?.IsActive != true || !( eventsJob.LastRunDateTime > since ) || eventsJob.LastSuccessfulRunDateTime > since )
            {
                return false;
            }

            return new ServiceJobHistoryService( rockContext )
                .GetServiceJobHistory( eventsJob.Id, since - EventsJobIsFailingAfter, since )
                .Any( h => h.Status != "Success" );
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
