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

using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.Model;

namespace Rock.AI.Agent.Utilities.CoreAdministrationSkill;

/// <summary>
/// Finds the problems on a scheduled job. This works only with the values it is
/// given and reads nothing from the database.
/// </summary>
internal static class ServiceJobHealthEvaluator
{
    #region Constants

    /// <summary>
    /// How late a run can be before it is reported. Job Pulse needs about a minute
    /// to load a job, and a run can wait for a free thread.
    /// </summary>
    private static readonly TimeSpan _gracePeriod = TimeSpan.FromMinutes( 15 );

    /// <summary>
    /// A run that takes longer than this is always reported as stuck.
    /// </summary>
    private static readonly TimeSpan _maximumRunTime = TimeSpan.FromHours( 6 );

    /// <summary>
    /// A run shorter than this is never reported as stuck. It stops a job that
    /// normally takes one second from being reported after five.
    /// </summary>
    private static readonly TimeSpan _minimumStuckTime = TimeSpan.FromMinutes( 30 );

    /// <summary>
    /// How many times longer than the last run a run must take to be stuck.
    /// </summary>
    private const int StuckDurationMultiplier = 5;

    /// <summary>
    /// The number of scheduled runs that can pass without a success.
    /// </summary>
    private const int ExpectedRunsWithoutSuccess = 3;

    #endregion

    #region Methods

    /// <summary>
    /// Converts the status text of a job to one of the known statuses.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <returns>The status, or <c>null</c> when the job has run but its status is blank or not known.</returns>
    public static ServiceJobStatus? GetStatus( ServiceJob job )
    {
        if ( job.LastStatus.IsNullOrWhiteSpace() )
        {
            // Rock clears the status of a job that was running when the application
            // restarted, so a blank status does not always mean that it never ran.
            return job.LastRunDateTime.HasValue ? null : ServiceJobStatus.NeverRun;
        }

        return GetStatus( job.LastStatus );
    }

    /// <summary>
    /// Converts status text to one of the known statuses.
    /// </summary>
    /// <param name="status">The status text of a job or of a past run.</param>
    /// <returns>The status, or <c>null</c> when it is blank or not known.</returns>
    public static ServiceJobStatus? GetStatus( string status )
    {
        if ( status.IsNullOrWhiteSpace() )
        {
            return null;
        }

        // Covers "Error Loading Job" and the errors that Job Pulse stores when it
        // cannot schedule a job. The job does not run in that state.
        if ( status.StartsWith( "Error", StringComparison.OrdinalIgnoreCase ) )
        {
            return ServiceJobStatus.Exception;
        }

        return Enum.TryParse<ServiceJobStatus>( status, true, out var parsedStatus ) ? parsedStatus : null;
    }

    /// <summary>
    /// Determines whether the job is running, according to its stored status.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <returns><c>true</c> if the job is running.</returns>
    public static bool IsRunning( ServiceJob job )
    {
        return GetStatus( job ) == ServiceJobStatus.Running;
    }

    /// <summary>
    /// Gets when the job will next run.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <param name="now">The current date and time.</param>
    /// <returns>The next run, or <c>null</c> if the job is not active or will not run again.</returns>
    public static DateTime? GetNextRunDateTime( ServiceJob job, DateTime now )
    {
        return job.IsActive == true ? GetNextFire( job, now ) : null;
    }

    /// <summary>
    /// Gets every problem found on the job.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <param name="context">Facts about the job that are not stored on it.</param>
    /// <returns>The problems, or an empty list when the job is healthy.</returns>
    public static List<ServiceJobFindingResult> GetFindings( ServiceJob job, ServiceJobHealthContext context )
    {
        var findings = new List<ServiceJobFindingResult>();
        var status = GetStatus( job );
        var isFailing = status == ServiceJobStatus.Exception;
        var isWarning = status == ServiceJobStatus.Warning;

        if ( isFailing )
        {
            AddFinding( findings, ServiceJobFindingCode.Failing, $"The last status is '{job.LastStatus}'." );
        }

        if ( isWarning )
        {
            AddFinding( findings, ServiceJobFindingCode.Warning, "The last run completed with warnings. The details are in the status message only, and not in the exception log." );
        }

        if ( status == ServiceJobStatus.Running )
        {
            AddStuckFinding( findings, job, context );
        }

        // An inactive job is not expected to run, so its schedule is not checked.
        if ( job.IsActive == true )
        {
            AddScheduleFindings( findings, job, context, status );
        }

        if ( isFailing || isWarning )
        {
            var isErrorNotificationOn = job.NotificationStatus == JobNotificationStatus.All || job.NotificationStatus == JobNotificationStatus.Error;
            var hasRecipient = job.NotificationEmails.IsNotNullOrWhiteSpace() || context.HasSharedNotificationRecipient;

            if ( !isErrorNotificationOn )
            {
                AddFinding( findings, ServiceJobFindingCode.Unwatched, $"The notification status is {job.NotificationStatus}, so nobody is told about a failure or a warning." );
            }
            else if ( !hasRecipient )
            {
                AddFinding( findings, ServiceJobFindingCode.Unwatched, "Notifications are on, but there is no email address to send them to." );
            }

            /*
                12/16/26 - CLAUDE

                The EnableHistory flag alone does not tell whether past runs exist.
                The job listener records every run and does not read the flag. So the
                finding is reported only when the flag is off and there really are no
                recorded runs.

                Reason: Do not tell a person that history is missing when it is there.
            */
            if ( !job.EnableHistory && !context.HasRecordedRuns )
            {
                AddFinding( findings, ServiceJobFindingCode.NoHistory, "Advice: history is off and there are no recorded runs, so there is nothing to compare this run with." );
            }
        }

        return findings;
    }

    /// <summary>
    /// Adds a finding when the current run is taking too long.
    /// </summary>
    /// <param name="findings">The list to add to.</param>
    /// <param name="job">The job, which is running.</param>
    /// <param name="context">Facts about the job that are not stored on it.</param>
    private static void AddStuckFinding( List<ServiceJobFindingResult> findings, ServiceJob job, ServiceJobHealthContext context )
    {
        if ( !context.RunningSinceDateTime.HasValue )
        {
            return;
        }

        var runTime = context.Now - context.RunningSinceDateTime.Value;
        var limit = _maximumRunTime;

        if ( job.LastRunDurationSeconds.HasValue )
        {
            var longestExpected = TimeSpan.FromSeconds( ( double ) job.LastRunDurationSeconds.Value * StuckDurationMultiplier );

            if ( longestExpected < _minimumStuckTime )
            {
                longestExpected = _minimumStuckTime;
            }

            if ( longestExpected < limit )
            {
                limit = longestExpected;
            }
        }

        if ( runTime <= limit )
        {
            return;
        }

        var lastDuration = job.LastRunDurationSeconds.HasValue
            ? $"The last run took {GetDurationText( TimeSpan.FromSeconds( job.LastRunDurationSeconds.Value ) )}."
            : "There is no earlier run to compare with.";

        AddFinding( findings, ServiceJobFindingCode.Stuck, $"It has been running for {GetDurationText( runTime )}. {lastDuration} The status can also be out of date after an application restart." );
    }

    /// <summary>
    /// Adds the findings that compare the schedule of an active job with its runs.
    /// </summary>
    /// <param name="findings">The list to add to.</param>
    /// <param name="job">The job, which is active.</param>
    /// <param name="context">Facts about the job that are not stored on it.</param>
    /// <param name="status">The status of the job.</param>
    private static void AddScheduleFindings( List<ServiceJobFindingResult> findings, ServiceJob job, ServiceJobHealthContext context, ServiceJobStatus? status )
    {
        if ( job.CronExpression.IsNullOrWhiteSpace() || !ServiceJobService.IsValidCronDescription( job.CronExpression ) )
        {
            AddFinding( findings, ServiceJobFindingCode.InvalidSchedule, $"The cron expression '{job.CronExpression}' is not valid, so the job never runs on its own." );
            return;
        }

        var isRunning = status == ServiceJobStatus.Running;
        var nextFire = GetNextFire( job, context.Now );

        // Compare from the last change as well as the last run. A job that was just
        // turned on or rescheduled is not late because of runs it was not yet
        // scheduled for.
        var expectedFrom = GetLatest( job.LastRunDateTime ?? job.CreatedDateTime, job.ModifiedDateTime );

        if ( !isRunning && expectedFrom.HasValue )
        {
            var expectedRun = GetNextFire( job, expectedFrom.Value );

            if ( expectedRun.HasValue && expectedRun.Value + _gracePeriod < context.Now )
            {
                AddFinding( findings, ServiceJobFindingCode.Overdue, $"It should have run at {GetDateText( expectedRun.Value )}. If many jobs are overdue, the job scheduler can be stopped." );
            }
        }

        if ( status == ServiceJobStatus.NeverRun && nextFire.HasValue )
        {
            AddFinding( findings, ServiceJobFindingCode.NeverRun, $"It is active but has never run. The next run is at {GetDateText( nextFire.Value )}." );
        }

        AddNoRecentSuccessFinding( findings, job, context, isRunning );
        AddOverlappingFinding( findings, job );
    }

    /// <summary>
    /// Adds a finding when several scheduled runs have passed since the last success.
    /// </summary>
    /// <param name="findings">The list to add to.</param>
    /// <param name="job">The job, which is active and has a valid schedule.</param>
    /// <param name="context">Facts about the job that are not stored on it.</param>
    /// <param name="isRunning">Whether the job is running.</param>
    private static void AddNoRecentSuccessFinding( List<ServiceJobFindingResult> findings, ServiceJob job, ServiceJobHealthContext context, bool isRunning )
    {
        // A job that has never run has its own finding.
        if ( !job.LastRunDateTime.HasValue )
        {
            return;
        }

        var expectedRun = job.LastSuccessfulRunDateTime ?? job.CreatedDateTime;

        for ( var i = 0; i < ExpectedRunsWithoutSuccess && expectedRun.HasValue; i++ )
        {
            expectedRun = GetNextFire( job, expectedRun.Value );
        }

        // A run in progress can hide the runs it skipped, so only count the runs
        // that were expected before it started.
        var compareTo = isRunning ? context.RunningSinceDateTime ?? context.Now : context.Now;

        if ( !expectedRun.HasValue || expectedRun.Value + _gracePeriod >= compareTo )
        {
            return;
        }

        var detail = job.LastSuccessfulRunDateTime.HasValue
            ? $"The last success was at {GetDateText( job.LastSuccessfulRunDateTime.Value )}, and at least {ExpectedRunsWithoutSuccess} scheduled runs have passed since then."
            : $"It has never succeeded, and at least {ExpectedRunsWithoutSuccess} scheduled runs have passed.";

        AddFinding( findings, ServiceJobFindingCode.NoRecentSuccess, detail );
    }

    /// <summary>
    /// Adds a finding when the last run took longer than the time between runs.
    /// </summary>
    /// <param name="findings">The list to add to.</param>
    /// <param name="job">The job, which is active and has a valid schedule.</param>
    private static void AddOverlappingFinding( List<ServiceJobFindingResult> findings, ServiceJob job )
    {
        if ( !job.LastRunDateTime.HasValue || !job.LastRunDurationSeconds.HasValue )
        {
            return;
        }

        // Rock stores when a run completed, so go back to when it started. Use the
        // shorter of the next two gaps. A schedule such as "every 5 minutes between
        // 1 and 2 AM" has a long gap after the last run of the night.
        var duration = TimeSpan.FromSeconds( job.LastRunDurationSeconds.Value );
        var firstFire = GetNextFire( job, job.LastRunDateTime.Value - duration );
        var secondFire = firstFire.HasValue ? GetNextFire( job, firstFire.Value ) : null;
        var thirdFire = secondFire.HasValue ? GetNextFire( job, secondFire.Value ) : null;

        if ( !secondFire.HasValue )
        {
            return;
        }

        var gap = secondFire.Value - firstFire.Value;

        if ( thirdFire.HasValue && thirdFire.Value - secondFire.Value < gap )
        {
            gap = thirdFire.Value - secondFire.Value;
        }

        if ( duration > gap )
        {
            AddFinding( findings, ServiceJobFindingCode.Overlapping, $"The last run took {GetDurationText( duration )}, but the schedule runs it every {GetDurationText( gap )}. Rock skips the runs in between." );
        }
    }

    /// <summary>
    /// Gets the first time that the schedule fires after a date. This does not
    /// return the far future date that Rock uses for a job that runs only on demand.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <param name="after">The date to start from.</param>
    /// <returns>The date, or <c>null</c> if the schedule does not fire again.</returns>
    private static DateTime? GetNextFire( ServiceJob job, DateTime after )
    {
        if ( job.CronExpression == ServiceJob.NeverScheduledCronExpression )
        {
            return null;
        }

        return ServiceJobService.GetNextScheduledDateTime( job.CronExpression, after );
    }

    /// <summary>
    /// Adds a finding to the list.
    /// </summary>
    /// <param name="findings">The list to add to.</param>
    /// <param name="code">The kind of problem.</param>
    /// <param name="detail">One line that explains the problem.</param>
    private static void AddFinding( List<ServiceJobFindingResult> findings, ServiceJobFindingCode code, string detail )
    {
        findings.Add( new ServiceJobFindingResult
        {
            Code = code,
            Detail = detail
        } );
    }

    /// <summary>
    /// Gets the later of two dates, where either can be missing.
    /// </summary>
    /// <param name="first">The first date.</param>
    /// <param name="second">The second date.</param>
    /// <returns>The later date, or <c>null</c> if both are missing.</returns>
    private static DateTime? GetLatest( DateTime? first, DateTime? second )
    {
        if ( !first.HasValue || !second.HasValue )
        {
            return first ?? second;
        }

        return first.Value > second.Value ? first : second;
    }

    /// <summary>
    /// Gets a date as text that sorts and reads the same for every culture.
    /// </summary>
    /// <param name="dateTime">The date.</param>
    /// <returns>The text.</returns>
    private static string GetDateText( DateTime dateTime )
    {
        return dateTime.ToString( "s" );
    }

    /// <summary>
    /// Gets a length of time as short text, such as "2 hours 5 minutes".
    /// </summary>
    /// <param name="duration">The length of time.</param>
    /// <returns>The text.</returns>
    private static string GetDurationText( TimeSpan duration )
    {
        if ( duration.TotalMinutes < 1 )
        {
            return $"{( int ) duration.TotalSeconds} seconds";
        }

        if ( duration.TotalHours < 1 )
        {
            return $"{( int ) duration.TotalMinutes} minutes";
        }

        if ( duration.TotalDays < 1 )
        {
            return $"{( int ) duration.TotalHours} hours {duration.Minutes} minutes";
        }

        return $"{( int ) duration.TotalDays} days {duration.Hours} hours";
    }

    #endregion
}
