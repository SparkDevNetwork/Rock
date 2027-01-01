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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;

namespace Rock.Jobs
{
    [DisplayName( "Chat Platform Sync" )]
    [Description( "Sends this organization's people, channels, memberships and badges to the chat platform, as a whole picture each time." )]
    /// <summary>
    /// Sends this church's people, channels, memberships and badges to the chat platform.
    /// </summary>
    /// <remarks>
    /// Every run restates the whole picture, so a skipped or repeated run is harmless. Not to be
    /// confused with the Chat Sync job, which belongs to the other chat provider.
    /// </remarks>
    public class ChatPlatformSync : RockJob
    {
        #region Constants

        // The page that starts a run by hand names its scheduler this way, and so does a run a change
        // requires. Such a run ignores the platform's backoff and is marked urgent, save a first load.
        private const string ManualRunSchedulerPrefix = "RunNow:";

        // The longest gap between runs worth warning about. A design bound, not a measurement.
        private static readonly TimeSpan MaximumScheduleGap = TimeSpan.FromHours( 24 );

        // Eight days, so a weekly pattern is seen whichever day the reading starts on.
        private static readonly TimeSpan ScheduleSampleWindow = TimeSpan.FromDays( 8 );

        // Above eight days of a fire every second (691200), so even that schedule is judged whole.
        private const int ScheduleSampleCap = 700000;

        // Sync Now reads a run whose result begins this way as the schedule's, which sent nothing.
        internal const string BackoffSkipPrefix = "Nothing was submitted. The chat platform asked for a backoff until ";

        // Said by the run Rock emails about, and how a later run knows from the job's history that it did.
        private const string EmailedSentence = "Rock emails about this once, and again after each day it lasts.";

        // Generous, because a timeout costs no more than one cycle. An estimate.
        internal const int ProjectionTimeoutSeconds = 300;

        // The longest gap each schedule leaves, by cron expression.
        private static readonly ConcurrentDictionary<string, TimeSpan?> _longestGaps = new ConcurrentDictionary<string, TimeSpan?>( StringComparer.Ordinal );

        #endregion Constants

        #region Execute

        /// <inheritdoc />
        public override void Execute()
        {
            var configuration = ChatPlatformConfigurationService.Read();

            if ( configuration.State == ChatState.Paused )
            {
                // Red, because a church that did move its Rock has no chat until someone says so.
                Result = "Nothing was sent. " + configuration.PausedSentence;
                throw new RockJobWarningException( Result );
            }

            if ( !configuration.IsSyncKept )
            {
                Result = configuration.State != ChatState.NotSetUp
                    ? "Nothing was sent. Chat is set up for this organization, but this installation cannot read the signing key it was given."
                    : "Nothing was sent. Chat is not set up for this organization.";
                return;
            }

            if ( !configuration.MaySync )
            {
                Result = "Nothing was sent. " + ChatPlatformConfiguration.DatabaseUnreadableSentence;
                throw new RockJobWarningException( Result );
            }

            if ( !configuration.IsAwake )
            {
                // Turning chat on again, or renewing, asks for a copy of its own. Asked here too, since
                // nothing else runs while chat sleeps.
                ChatLifecycle.Continue();
                Result = "Nothing was sent. " + ( configuration.IsWanted ? "The chat subscription has ended." : "Chat is turned off." );
                return;
            }

            if ( configuration.DatabaseIdentity.IsNullOrWhiteSpace() )
            {
                ChatPlatformConfigurationService.SaveDatabaseIdentity();
            }

            var isManualRun = IsManualRun();

            // The instant, not the wall clock: the backoff carries the platform's offset, and this
            // server's offset may not be the organization's.
            var now = DateTimeOffset.UtcNow;

            // Taken whether or not the run goes ahead, so a skipped run still reports it.
            var scheduleWarning = ScheduleWarning( ServiceJob?.CronExpression, now );

            var skipReason = SkipReason( isManualRun, configuration.SyncBackoffUntil, now );
            if ( skipReason != null )
            {
                Result = Join( skipReason, scheduleWarning );
                return;
            }

            RunResult outcome;
            string eventsJobFailure;
            using ( var rockContext = new RockContext() )
            {
                try
                {
                    outcome = Run( rockContext, configuration, isManualRun );
                    eventsJobFailure = ChatAttention.EventsJobFailure( rockContext );
                }
                finally
                {
                    // Whatever became of it, a change made while it read still waits for the next.
                    ChatPlatformSyncHelper.FollowRequiredSync( isRunEnded: true );
                    ChatLifecycle.Continue();
                }
            }

            Finish( outcome, scheduleWarning, eventsJobFailure, isManualRun );
        }

        /// <summary>
        /// Says what the run did, and fails where it failed. The events job would email every minute, so the
        /// scheduled sync fails for it. Any other run answers for its own work and only mentions it.
        /// </summary>
        /// <param name="outcome">What the run has to say for itself.</param>
        /// <param name="scheduleWarning">What is worth saying about the schedule, or null.</param>
        /// <param name="eventsJobFailure">What is wrong with the events job, or null.</param>
        /// <param name="isManualRun">Whether a person or a change started this run rather than the schedule.</param>
        internal void Finish( RunResult outcome, string scheduleWarning, string eventsJobFailure, bool isManualRun )
        {
            Result = Join( Join( outcome.Message, scheduleWarning ), eventsJobFailure );

            if ( outcome.IsFailure || ( eventsJobFailure != null && !isManualRun ) )
            {
                // Thrown because the scheduler records a failure only from an exception.
                throw new RockJobWarningException( Result );
            }
        }

        /// <summary>
        /// Rock emails when the sync begins to fail, and not again until it has worked or a day has passed:
        /// a copy that is waited for is tried again within seconds, and a long outage is many failed runs.
        /// </summary>
        /// <inheritdoc />
        internal override bool IsFailureEmailed( ServiceJob job )
        {
            // Nobody is emailed, so a later address must not find it told already.
            if ( job.NotificationEmails.IsNullOrWhiteSpace() )
            {
                return true;
            }

            try
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    // Newest first, without this run, which has no end yet.
                    var runs = new ServiceJobHistoryService( rockContext ).GetServiceJobHistory( job.Id, RockDateTime.Now.AddDays( -1 ) )
                        .Where( h => h.StopDateTime.HasValue )
                        .Select( h => new { h.Status, h.StatusMessage } )
                        .ToList();

                    if ( runs.TakeWhile( r => !HasWorked( r.Status, r.StatusMessage ) ).Any( r => r.StatusMessage?.Contains( EmailedSentence ) == true ) )
                    {
                        return false;
                    }
                }
            }
            catch ( Exception exception )
            {
                // Told once too often rather than not at all.
                ExceptionLogService.LogException( exception );
            }

            job.LastStatusMessage = Join( job.LastStatusMessage, EmailedSentence );
            return true;
        }

        /// <summary>
        /// Whether a run found all well. One that waited out a backoff sent nothing, and one that mentions
        /// the events job leaves that as it was.
        /// </summary>
        private static bool HasWorked( string status, string message )
        {
            return status == "Success"
                && message?.StartsWith( BackoffSkipPrefix, StringComparison.Ordinal ) != true
                && !ChatAttention.IsEventsJobFailureIn( message );
        }

        /// <summary>
        /// Whether a person started this run.
        /// </summary>
        private bool IsManualRun()
        {
            var schedulerName = Scheduler?.SchedulerName;

            return schedulerName != null
                && schedulerName.StartsWith( ManualRunSchedulerPrefix, StringComparison.OrdinalIgnoreCase );
        }

        #endregion Execute

        #region Whether the run happens

        /// <summary>
        /// Why this run did nothing, or null where it goes ahead.
        /// </summary>
        /// <param name="isManualRun">Whether a person started this run rather than the schedule.</param>
        /// <param name="backoffUntil">The time the chat platform last asked not to be called before.</param>
        /// <param name="now">The current instant.</param>
        /// <returns>The reason, or null where the run may go ahead.</returns>
        internal static string SkipReason( bool isManualRun, DateTimeOffset? backoffUntil, DateTimeOffset now )
        {
            if ( isManualRun || !backoffUntil.HasValue || backoffUntil.Value <= now )
            {
                return null;
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                BackoffSkipPrefix + "{0}, and this run was started by the schedule rather than by a person. Sync Now ignores the backoff.",
                backoffUntil.Value.ToUniversalTime().ToString( "yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture ) );
        }

        /// <summary>
        /// What is worth saying about this schedule, or null where there is nothing.
        /// </summary>
        /// <param name="cronExpression">The schedule.</param>
        /// <param name="after">The moment to look forward from.</param>
        /// <returns>The warning, or null.</returns>
        internal static string ScheduleWarning( string cronExpression, DateTimeOffset after )
        {
            // Walked once per expression, since a fire every second is hundreds of thousands of steps.
            var longest = cronExpression.IsNullOrWhiteSpace()
                ? null
                : _longestGaps.GetOrAdd( cronExpression, expression => LongestGap( expression, after ) );
            if ( !longest.HasValue || longest.Value <= MaximumScheduleGap )
            {
                return null;
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "This schedule leaves up to {0} between runs. Chat is meant to be restated at least every 24 hours, "
                    + "and a longer gap leaves the chat platform holding a stale picture of this organization and reading it as offline. "
                    + "The schedule has not been changed.",
                DescribeGap( longest.Value ) );
        }

        /// <summary>
        /// The longest gap between consecutive runs of this schedule, looking forward from a moment.
        /// </summary>
        /// <param name="cronExpression">The schedule.</param>
        /// <param name="after">The moment to look forward from.</param>
        /// <returns>The longest gap, or null where the schedule cannot be read or has no future runs.</returns>
        private static TimeSpan? LongestGap( string cronExpression, DateTimeOffset after )
        {
            Quartz.CronExpression expression;
            try
            {
                expression = new Quartz.CronExpression( cronExpression );
            }
            catch ( Exception )
            {
                // A schedule this cannot read is the scheduler's to report.
                return null;
            }

            // Elapsed time, not wall clock, so the morning the clocks go back is not a 25 hour gap.
            expression.TimeZone = TimeZoneInfo.Utc;

            var previous = after;
            var windowEnd = after + ScheduleSampleWindow;
            TimeSpan? longest = null;

            for ( var step = 0; step < ScheduleSampleCap && previous < windowEnd; step++ )
            {
                var next = expression.GetNextValidTimeAfter( previous );
                if ( !next.HasValue )
                {
                    break;
                }

                var gap = next.Value - previous;
                if ( !longest.HasValue || gap > longest.Value )
                {
                    longest = gap;
                }

                previous = next.Value;
            }

            return longest;
        }

        /// <summary>
        /// A gap in days or hours, for the job page.
        /// </summary>
        /// <param name="gap">The gap.</param>
        /// <returns>The words.</returns>
        private static string DescribeGap( TimeSpan gap )
        {
            if ( gap.TotalDays >= 2 )
            {
                return string.Format( CultureInfo.InvariantCulture, "{0:0.#} days", gap.TotalDays );
            }

            return string.Format( CultureInfo.InvariantCulture, "{0:0.#} hours", gap.TotalHours );
        }

        #endregion Whether the run happens

        #region The run

        /// <summary>
        /// One whole restatement: read the church, send it, and learn what became of it.
        /// </summary>
        /// <param name="rockContext">The context the projection reads through.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="isManualRun">Whether a person started this run rather than the schedule.</param>
        /// <returns>What the run has to say for itself.</returns>
        internal static RunResult Run( RockContext rockContext, ChatPlatformConfiguration configuration, bool isManualRun )
        {
            return Run( rockContext, configuration, isManualRun, null );
        }

        /// <summary>
        /// One whole restatement over a given transport, so a test can stand in for the platform
        /// and see every call the run makes.
        /// </summary>
        /// <param name="rockContext">The context the projection reads through.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="isManualRun">Whether a person started this run rather than the schedule.</param>
        /// <param name="handler">The transport to send through, or null for the network.</param>
        /// <param name="wait">How the run waits between two calls, or null to let the time pass.</param>
        /// <returns>What the run has to say for itself.</returns>
        internal static RunResult Run( RockContext rockContext, ChatPlatformConfiguration configuration, bool isManualRun, System.Net.Http.HttpMessageHandler handler, Action<TimeSpan> wait = null )
        {
            if ( rockContext == null )
            {
                throw new ArgumentNullException( nameof( rockContext ) );
            }

            if ( configuration == null )
            {
                throw new ArgumentNullException( nameof( configuration ) );
            }

            RunResult result = null;
            var failure = "The run ended before it was done.";

            try
            {
                result = SendCopy( rockContext, configuration, isManualRun, handler, wait );
                FailWhereNoneIsApplied( result );
                failure = result.IsFailure ? result.Message : null;

                return result;
            }
            catch ( Exception exception )
            {
                failure = exception.Message;
                throw;
            }
            finally
            {
                Keep( () =>
                {
                    ChatPlatformConfigurationService.SaveSyncEnd( configuration.TenantId, result?.ListedAfter, failure );
                    return true;
                } );
            }
        }

        /// <summary>
        /// Fails a run that found the copy before it still not applied, once chat's picture of the
        /// organization is old. One copy may take its time. Where one waits behind another for hours, the
        /// platform takes them and does nothing with them, and every run would call that a success.
        /// </summary>
        /// <param name="result">What the run has to say for itself so far.</param>
        private static void FailWhereNoneIsApplied( RunResult result )
        {
            if ( result.IsFailure || result.EarlierCopy == null )
            {
                return;
            }

            var saved = Keep( () =>
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    return ChatPlatformConfigurationService.ReadSaved( rockContext );
                }
            } );

            var appliedAt = saved?.AppliedSyncCopy?.BeganAt;
            if ( saved == null || appliedAt >= result.EarlierCopy.BeganAt || !ChatAttention.IsAppliedCopyLate( saved ) )
            {
                return;
            }

            result.IsFailure = true;
            result.Message = Join(
                appliedAt.HasValue
                    ? string.Format( CultureInfo.InvariantCulture, "The chat platform takes the copies of this organization and has applied none since {0:yyyy-MM-dd HH:mm}Z.", appliedAt.Value.UtcDateTime )
                    : "The chat platform takes the copies of this organization and has never applied one.",
                result.Message );
        }

        /// <summary>
        /// Reads the church and sends the copy, then the list of people the minimum age keeps out.
        /// </summary>
        /// <param name="rockContext">The context the projection reads through.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="isManualRun">Whether a person started this run rather than the schedule.</param>
        /// <param name="handler">The transport to send through, or null for the network.</param>
        /// <param name="wait">How the run waits between two calls, or null to let the time pass.</param>
        /// <returns>What the run has to say for itself.</returns>
        private static RunResult SendCopy( RockContext rockContext, ChatPlatformConfiguration configuration, bool isManualRun, System.Net.Http.HttpMessageHandler handler, Action<TimeSpan> wait )
        {
            // Checked without minting, so an unusable key fails before the projection runs.
            if ( !configuration.MaySync || !ChatSigningKey.IsUsable( configuration.PrivateKey ) )
            {
                return new RunResult
                {
                    IsFailure = true,
                    Message = "Nothing was submitted. This organization could not sign a request to the chat platform."
                };
            }

            var submissionId = Guid.NewGuid();

            using ( var client = new ChatPlatformSyncHelper.PlatformClient( configuration, handler ) )
            {
                client.Wait = wait ?? client.Wait;

                string failure;
                if ( !client.SignIn( out failure ) )
                {
                    return new RunResult
                    {
                        IsFailure = true,
                        Message = "Nothing was submitted, because " + failure
                    };
                }

                // The schedule sends a copy whatever is waited for.
                var covering = isManualRun ? ReadCoveringCopy( configuration.TenantId ) : default( (ChatSyncCopy Copy, bool IsOverdue) );
                if ( covering.Copy != null )
                {
                    var outcome = client.ReadStatus( covering.Copy.SubmissionId );

                    if ( IsApplied( covering.Copy, outcome ) )
                    {
                        return SendAgeList( client, rockContext, configuration.TenantId, covering.Copy, true, new RunResult
                        {
                            Message = "Submission " + covering.Copy.SubmissionId + ", sent by an earlier run, was applied and holds every change that waited for it, so no newer one was sent."
                        } );
                    }

                    if ( outcome?.Status == ChatPlatformSyncHelper.SubmissionStatus.Accepted && !covering.IsOverdue )
                    {
                        // A newer one would take its place and begin the platform's work again.
                        return new RunResult
                        {
                            EarlierCopy = covering.Copy,
                            Message = "Submission " + covering.Copy.SubmissionId + ", sent by an earlier run, is not yet applied and holds every change that waits for it, so no newer one was sent."
                        };
                    }
                }

                // In this order: the copy is dated, learns the last closing of chat, and is read. It then
                // holds what was saved before its date, and turning chat on after a closing it does not
                // name asks for a copy with a later one.
                var copy = new ChatSyncCopy { SubmissionId = submissionId };
                var begun = Keep( () => ChatPlatformConfigurationService.BeginSyncCopy( configuration.TenantId, copy ) );
                var previousCopy = begun.Previous;

                if ( !client.TryReadDoor( out var door, out failure ) )
                {
                    return new RunResult
                    {
                        IsFailure = true,
                        Message = "Nothing was submitted, because " + failure
                    };
                }

                if ( door != null )
                {
                    var noted = ChatLifecycle.NoteDoor( configuration, door );

                    if ( noted.State == ChatState.Paused || !noted.IsAwake )
                    {
                        return new RunResult
                        {
                            IsFailure = true,
                            Message = "Nothing was submitted. " + ( noted.State == ChatState.Paused ? noted.PausedSentence : "Chat is turned off, or its subscription has ended." )
                        };
                    }
                }

                // One that could not be stored covers nothing, and goes with the settings at hand.
                var settings = begun.Settings ?? configuration;

                var projection = Project( rockContext, settings );
                var rowCounts = projection.RowCounts;

                // A first load is the largest copy there is, and never goes ahead of anybody else's.
                var isUrgent = isManualRun && settings.AppliedSyncCopy != null;

                // Built after the payload, so the counts are the rows actually written.
                var headers = ChatPlatformSyncHelper.BuildSubmissionHeaders(
                    JObject.Parse( ChatWireContract.Json ),
                    projection.ReadAtUtc,
                    projection.Marks,
                    rowCounts,
                    Rock.VersionInfo.VersionInfo.GetRockSemanticVersionNumber(),
                    isUrgent,
                    door?.Epoch );

                var acknowledgement = client.Submit( submissionId, projection.Payload, headers );

                if ( acknowledgement.CarriesBackoffAdvice )
                {
                    // Saved for a refusal as for an acceptance. The platform has answered by now, and
                    // advice that could not be kept is no reason to lose the answer.
                    try
                    {
                        ChatPlatformConfigurationService.SaveSyncBackoff( acknowledgement.SyncBackoffUntil );
                    }
                    catch ( InvalidOperationException exception )
                    {
                        Rock.Model.ExceptionLogService.LogException( exception );
                    }
                }

                if ( acknowledgement.ErrorCode == ChatPlatformSyncHelper.RestoredCode
                    && ChatPlatformConfigurationService.PauseAfterRestore( configuration.TenantId ) )
                {
                    // Nothing more is said from this Rock until somebody confirms it, the list of
                    // people kept out included.
                    return new RunResult
                    {
                        IsFailure = true,
                        Message = Join( Describe( submissionId, rowCounts, ChatPlatformSyncHelper.Resolve( acknowledgement, null ).Message ), ChatPlatformConfiguration.RestoredSentence )
                    };
                }

                // The client has paused chat already. The list of people kept out is the other Rock's too.
                if ( acknowledgement.ErrorCode == ChatPlatformSyncHelper.OtherRockCode )
                {
                    return new RunResult
                    {
                        IsFailure = true,
                        Message = "Nothing was taken. " + ChatPlatformConfiguration.HeldByAnotherRockSentence
                    };
                }

                ChatPlatformSyncHelper.Outcome polled = null;
                if ( acknowledgement.Status == ChatPlatformSyncHelper.SubmissionStatus.Accepted )
                {
                    polled = client.Poll( submissionId,
                        isManualRun ? ChatPlatformSyncHelper.PollBudget.Manual : ChatPlatformSyncHelper.PollBudget.Scheduled );
                }

                ChatPlatformSyncHelper.NameRefusedRow( rockContext, acknowledgement );
                ChatPlatformSyncHelper.NameRefusedRow( rockContext, polled );
                ChatPlatformSyncHelper.NameRefusedRow( rockContext, acknowledgement.PreviousOutcome );

                var resolved = ChatPlatformSyncHelper.Resolve( acknowledgement, polled );

                // The copy before this one counts as well: its answer may have been lost, or it was
                // still waiting when its own run ended.
                var isApplied = IsApplied( copy, acknowledgement ) || IsApplied( copy, polled );
                var seenApplied = isApplied ? copy : IsApplied( previousCopy, acknowledgement.PreviousOutcome ) ? previousCopy : null;

                return SendAgeList( client, rockContext, configuration.TenantId, seenApplied, isApplied, new RunResult
                {
                    IsFailure = resolved.IsFailure,
                    EarlierCopy = previousCopy,
                    Message = Describe( submissionId, rowCounts, resolved.Message )
                }, projection.LeftOutWarning );
            }
        }

        /// <summary>
        /// Reads, as the database holds it now, the newest copy sent where it began after everything
        /// that waits for one.
        /// </summary>
        /// <param name="tenantId">The tenant it is for.</param>
        /// <returns>The copy, or null where nothing waits, or what waits needs a new one, and whether it has been waited for long enough.</returns>
        private static (ChatSyncCopy Copy, bool IsOverdue) ReadCoveringCopy( Guid? tenantId )
        {
            return Keep( () =>
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var saved = ChatPlatformConfigurationService.ReadSaved( rockContext );

                    var copy = saved.TenantId == tenantId && saved.LastSyncCopy?.BeganAt > saved.SyncRequiredSince ? saved.LastSyncCopy : null;

                    return (copy, copy != null && rockContext.ReadDatabaseTime() - copy.BeganAt > ChatPlatformSyncHelper.LongestWaitForCopy);
                }
            } );
        }

        /// <summary>
        /// Stores which copy was seen applied, and sends the list of people the minimum age keeps out
        /// that belongs to it.
        /// </summary>
        /// <param name="client">The client, signed in.</param>
        /// <param name="rockContext">The context the list is read through.</param>
        /// <param name="tenantId">The tenant it is for.</param>
        /// <param name="seenApplied">The copy this run saw applied, or null where it saw none.</param>
        /// <param name="isNewestApplied">Whether that is the newest copy, so the platform must know everybody on the list.</param>
        /// <param name="result">What the run has to say for itself so far, which the list is added to.</param>
        /// <param name="remark">What the run says last, or null.</param>
        /// <returns>The same result.</returns>
        private static RunResult SendAgeList( ChatPlatformSyncHelper.PlatformClient client, RockContext rockContext, Guid? tenantId, ChatSyncCopy seenApplied, bool isNewestApplied, RunResult result, string remark = null )
        {
            var applied = Keep( () => ChatPlatformConfigurationService.SaveSyncApplied( tenantId, seenApplied ) ) ?? seenApplied;

            // Ages pass the minimum with no save to say so, so every run states the list again.
            var keptOut = ChatPlatformSyncHelper.SendKeptOut( client, rockContext, applied?.SubmissionId );
            var keptOutWarning = keptOut.Problem == null ? null : "The list of people kept out of chat: " + keptOut.Problem + ".";

            // Until the newest copy is applied the platform may not know everybody on the list.
            result.IsFailure |= keptOut.Status == ChatPlatformSyncHelper.KeptOutStatus.Failed
                || ( keptOut.Status == ChatPlatformSyncHelper.KeptOutStatus.Short && isNewestApplied );
            result.ListedAfter = keptOut.Status == ChatPlatformSyncHelper.KeptOutStatus.Taken ? applied?.SubmissionId : null;
            result.Message = Join( Join( result.Message, keptOutWarning ), remark );

            return result;
        }

        /// <summary>
        /// Whether the platform said that it has applied a copy.
        /// </summary>
        private static bool IsApplied( ChatSyncCopy copy, ChatPlatformSyncHelper.Outcome outcome )
        {
            return copy != null
                && outcome?.Status == ChatPlatformSyncHelper.SubmissionStatus.Applied
                && outcome.SubmissionId == copy.SubmissionId;
        }

        /// <summary>
        /// Keeps where a copy stands in the settings. One that could not be kept is no reason to stop
        /// the copy: it only does not count for a change that waits for one, and another follows.
        /// </summary>
        private static T Keep<T>( Func<T> change )
        {
            try
            {
                return change();
            }
            catch ( Exception exception )
            {
                Rock.Model.ExceptionLogService.LogException( exception );

                return default( T );
            }
        }

        /// <summary>
        /// Marks the chat channels and reads the church once, without sending anything.
        /// </summary>
        /// <param name="rockContext">The context the projection reads through.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <returns>The reading.</returns>
        /// <remarks>
        /// The procedure's first statement writes the channel mark, which must commit even when the
        /// submission fails, so no transaction may span this call.
        /// </remarks>
        internal static ProjectionResult Project( RockContext rockContext, ChatPlatformConfiguration configuration )
        {
            if ( rockContext == null )
            {
                throw new ArgumentNullException( nameof( rockContext ) );
            }

            if ( configuration == null )
            {
                throw new ArgumentNullException( nameof( configuration ) );
            }

            return ChatPlatformSyncHelper.ReadProjection( rockContext, ChatPlatformSyncHelper.ProjectionParameters( configuration ), ProjectionTimeoutSeconds, reader =>
            {
                var result = new ProjectionResult();

                ReadMarks( reader, result );
                result.Payload = BuildPayload( reader, out var rowCounts );
                result.RowCounts = rowCounts;
                result.LeftOutWarning = ReadLeftOutWarning( reader );

                return result;
            } );
        }

        /// <summary>
        /// Reads the moment and the identity seeds from the procedure's first result set.
        /// </summary>
        /// <param name="reader">The reader, on the procedure's first result set.</param>
        /// <param name="result">The reading to record them on.</param>
        private static void ReadMarks( DbDataReader reader, ProjectionResult result )
        {
            if ( !reader.Read() )
            {
                throw new InvalidOperationException( "the identity marks of the tables this projection reads could not be taken" );
            }

            result.ReadAtUtc = DateTime.SpecifyKind( reader.GetDateTime( 0 ), DateTimeKind.Utc );

            var marks = new Dictionary<string, long>( StringComparer.Ordinal );

            for ( var i = 1; i < reader.FieldCount; i++ )
            {
                marks[reader.GetName( i )] = reader.GetInt64( i );
            }

            result.Marks = marks;
        }

        /// <summary>
        /// Names each badge, person and group the procedure left out, from its last result set.
        /// </summary>
        /// <param name="reader">The reader, on the badges section's result set.</param>
        /// <returns>The sentences, or null where nothing was left out.</returns>
        private static string ReadLeftOutWarning( DbDataReader reader )
        {
            var sentences = new List<string>();

            if ( reader.NextResult() )
            {
                while ( reader.Read() )
                {
                    var reason = reader.GetString( 2 );
                    var what = reason == "missing" ? reader.GetGuid( 0 ).ToString() : reader.GetString( 1 );

                    // The two ids are ones chat refuses, and with them everything they are sent with.
                    var sentence = reason == "person" ? "Person {0}, is missing from chat under one alias: its Guid is all zeros."
                        : reason == "group" ? "Group {0}, was skipped: its Guid is all zeros."
                        : reason == "missing" ? "Badge '{0}' was skipped: its Data View no longer exists."
                        : reason == "not_people" ? "Badge '{0}' was skipped: its Data View does not list people."
                        : "Badge '{0}' was skipped: its Data View is not persisted.";

                    sentences.Add( string.Format( sentence, what ) );
                }
            }

            return sentences.Count == 0 ? null : string.Join( " ", sentences );
        }

        /// <summary>
        /// Writes every section from the result sets after the one the reader is on into one buffer.
        /// </summary>
        /// <param name="reader">The reader, on the result set before the first section's.</param>
        /// <param name="rowCounts">The rows actually written, by section.</param>
        /// <returns>The body, as the one buffer it was written into.</returns>
        private static ArraySegment<byte> BuildPayload( DbDataReader reader, out IDictionary<string, int> rowCounts )
        {
            var contract = JObject.Parse( ChatWireContract.Json );
            rowCounts = new Dictionary<string, int>();

            // One buffer, encoded as written: a second copy of a large body is tens of megabytes.
            var body = new MemoryStream();

            // No byte order mark: the platform parses the body as UTF-8 text. This overload is used
            // because it leaves the stream open for the buffer below; 64 KB is a choice.
            using ( var text = new StreamWriter( body, new UTF8Encoding( false ), 64 * 1024, true ) )
            using ( var jsonWriter = new JsonTextWriter( text ) { CloseOutput = false } )
            {
                ChatPlatformSyncHelper.WriteSections( reader, contract, jsonWriter, RockDateTime.OrgTimeZoneInfo, rowCounts );
            }

            ArraySegment<byte> buffer;

            if ( !body.TryGetBuffer( out buffer ) )
            {
                throw new InvalidOperationException( "the submission body was written into a buffer that cannot be handed on to the transport" );
            }

            return buffer;
        }

        /// <summary>
        /// How many rows a section carried, or zero where the section is not in the tally at all.
        /// </summary>
        /// <param name="rowCounts">The rows written, by section.</param>
        /// <param name="section">The section name.</param>
        /// <returns>The count.</returns>
        private static int Count( IDictionary<string, int> rowCounts, string section )
        {
            int count;
            return rowCounts != null && rowCounts.TryGetValue( section, out count ) ? count : 0;
        }

        #endregion The run

        #region What the run reports

        /// <summary>
        /// The result line of a run that reached the platform. The submission id leads, because it
        /// finds the platform's record of the run, for a reader of the job page and for support.
        /// </summary>
        /// <param name="submissionId">The id the restatement was submitted under.</param>
        /// <param name="rowCounts">The rows written, by section.</param>
        /// <param name="outcome">What became of the submission.</param>
        /// <returns>The result line.</returns>
        internal static string Describe( Guid submissionId, IDictionary<string, int> rowCounts, string outcome )
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Submission {0}: {1} channels, {2} people, {3} memberships and {4} badges were sent. {5}",
                submissionId,
                Count( rowCounts, "channels" ),
                Count( rowCounts, "aliases" ),
                Count( rowCounts, "members" ),
                Count( rowCounts, "badges" ),
                outcome );
        }

        /// <summary>
        /// Joins the run's sentence and a remark, such as the schedule's, skipping whichever is absent.
        /// </summary>
        /// <param name="outcome">What the run has to say for itself.</param>
        /// <param name="remark">The remark, or null.</param>
        /// <returns>The result line.</returns>
        internal static string Join( string outcome, string remark )
        {
            if ( remark.IsNullOrWhiteSpace() )
            {
                return outcome;
            }

            if ( outcome.IsNullOrWhiteSpace() )
            {
                return remark;
            }

            // Most outcomes are written without a full stop, because on their own they need none.
            return outcome.TrimEnd().TrimEnd( '.' ) + ". " + remark;
        }

        /// <summary>
        /// What one sync run has to say for itself.
        /// </summary>
        internal sealed class RunResult
        {
            /// <summary>
            /// Whether the run should be recorded as a failure.
            /// </summary>
            public bool IsFailure { get; set; }

            /// <summary>
            /// What the run puts on its own result line, in words an administrator can act on.
            /// </summary>
            public string Message { get; set; }

            /// <summary>
            /// The applied copy the platform's age list was read after, or null where it took no list
            /// or none was known to be applied.
            /// </summary>
            public Guid? ListedAfter { get; set; }

            /// <summary>
            /// The copy an earlier run sent last, or null where there was none or this run does not tell.
            /// </summary>
            public ChatSyncCopy EarlierCopy { get; set; }
        }

        /// <summary>
        /// One reading of the church and what its headers are built from.
        /// </summary>
        internal sealed class ProjectionResult
        {
            /// <summary>
            /// The whole restatement as UTF-8, in the one buffer it was written into.
            /// </summary>
            public ArraySegment<byte> Payload { get; set; }

            /// <summary>
            /// How many rows each section actually carries, counted as they were written.
            /// </summary>
            public IDictionary<string, int> RowCounts { get; set; }

            /// <summary>
            /// The moment this reading describes, taken by the database.
            /// </summary>
            public DateTime ReadAtUtc { get; set; }

            /// <summary>
            /// The identity seeds of the tables it read, by the contract's mark key.
            /// </summary>
            public IDictionary<string, long> Marks { get; set; }

            /// <summary>
            /// A sentence naming each badge, person and group the reading left out and why, or null
            /// where it left none out.
            /// </summary>
            public string LeftOutWarning { get; set; }
        }

        #endregion What the run reports
    }
}
