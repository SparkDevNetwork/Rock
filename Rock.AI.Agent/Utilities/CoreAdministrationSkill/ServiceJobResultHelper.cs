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
using System.Net;
using System.Text.RegularExpressions;

using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.Data;
using Rock.Model;

namespace Rock.AI.Agent.Utilities.CoreAdministrationSkill;

/// <summary>
/// Builds the results that the job tools return, so a job looks the same in the
/// job list and in the detail of a single job.
/// </summary>
internal static class ServiceJobResultHelper
{
    #region Fields

    /// <summary>
    /// The HTML tags that start a new line when a status message is shown.
    /// </summary>
    private static readonly Regex _lineBreakTagExpression = new Regex( @"<br\s*/?>|</(p|div|li|ul|ol|tr|pre|h[1-6])\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled );

    /// <summary>
    /// Three or more line breaks in a row, with any white space between them.
    /// </summary>
    private static readonly Regex _extraLineBreakExpression = new Regex( @"(\s*\n){3,}", RegexOptions.Compiled );

    #endregion

    #region Methods

    /// <summary>
    /// Gets the facts that the health check needs for a set of jobs. Each kind of
    /// fact is read once for all the jobs.
    /// </summary>
    /// <param name="jobs">The jobs.</param>
    /// <param name="now">The current date and time.</param>
    /// <param name="rockContext">The context to read from.</param>
    /// <returns>The facts, by the Id of the job.</returns>
    public static Dictionary<int, ServiceJobHealthContext> GetHealthContexts( List<ServiceJob> jobs, DateTime now, RockContext rockContext )
    {
        var historyQuery = new ServiceJobHistoryService( rockContext ).Queryable().AsNoTracking();

        var runningJobIds = jobs
            .Where( ServiceJobHealthEvaluator.IsRunning )
            .Select( j => j.Id )
            .ToList();

        var runningSinceByJobId = runningJobIds.Any()
            ? historyQuery
                .Where( h => runningJobIds.Contains( h.ServiceJobId ) && !h.StopDateTime.HasValue )
                .GroupBy( h => h.ServiceJobId )
                .Select( g => new { JobId = g.Key, StartDateTime = g.Max( h => h.StartDateTime ) } )
                .ToDictionary( g => g.JobId, g => g.StartDateTime )
            : new Dictionary<int, DateTime?>();

        // Only a job with a problem and with history off needs this check.
        var historyCheckJobIds = jobs
            .Where( j => !j.EnableHistory )
            .Where( j => IsNonSuccessful( ServiceJobHealthEvaluator.GetStatus( j ) ) )
            .Select( j => j.Id )
            .ToList();

        var recordedJobIds = historyCheckJobIds.Any()
            ? new HashSet<int>( historyQuery
                .Where( h => historyCheckJobIds.Contains( h.ServiceJobId ) )
                .Select( h => h.ServiceJobId )
                .Distinct()
                .ToList() )
            : new HashSet<int>();

        // Rock sends every job notification with this one template. When the template
        // has its own recipient, a job without an address still notifies somebody.
        var templateGuid = Rock.SystemGuid.SystemCommunication.CONFIG_JOB_NOTIFICATION.AsGuid();
        var templateRecipient = new SystemCommunicationService( rockContext )
            .Queryable()
            .AsNoTracking()
            .Where( c => c.Guid == templateGuid )
            .Select( c => c.To )
            .FirstOrDefault();

        return jobs.ToDictionary( j => j.Id, j => new ServiceJobHealthContext
        {
            Now = now,
            RunningSinceDateTime = GetRunningSinceDateTime( j, runningSinceByJobId ),
            HasSharedNotificationRecipient = templateRecipient.IsNotNullOrWhiteSpace(),
            HasRecordedRuns = recordedJobIds.Contains( j.Id )
        } );
    }

    /// <summary>
    /// Fills in the values that the job list and the job detail share.
    /// </summary>
    /// <param name="result">The result to fill in.</param>
    /// <param name="job">The job.</param>
    /// <param name="context">Facts about the job that are not stored on it.</param>
    public static void SetCommonValues( ServiceJobResult result, ServiceJob job, ServiceJobHealthContext context )
    {
        result.Id = job.Id;
        result.Guid = job.Guid;
        result.Name = job.Name;
        result.IsActive = job.IsActive == true;
        result.IsSystem = job.IsSystem;
        result.CronExpression = job.CronExpression;
        result.LastRunDateTime = job.LastRunDateTime;
        result.LastSuccessfulRunDateTime = job.LastSuccessfulRunDateTime;
        result.LastStatus = job.LastStatus.IsNullOrWhiteSpace() ? null : job.LastStatus;
        result.LastRunDurationSeconds = job.LastRunDurationSeconds;
        result.NextRunDateTime = ServiceJobHealthEvaluator.GetNextRunDateTime( job, context.Now );
        result.NotificationStatus = job.NotificationStatus;
        result.IsHistoryEnabled = job.EnableHistory;
        result.Findings = ServiceJobHealthEvaluator.GetFindings( job, context );
    }

    /// <summary>
    /// Gets the small part of a job that is kept in the chat history.
    /// </summary>
    /// <param name="job">The job result.</param>
    /// <returns>The summary.</returns>
    public static ServiceJobHistorySummaryResult GetHistorySummary( ServiceJobResult job )
    {
        return new ServiceJobHistorySummaryResult
        {
            IdKey = job.IdKey,
            Name = job.Name,
            LastStatus = job.LastStatus,
            Findings = job.Findings.Select( f => f.Code ).ToList()
        };
    }

    /// <summary>
    /// Gets the chat history key for a single job. Every tool that reports on one
    /// job uses it, so the newest result replaces the older ones.
    /// </summary>
    /// <param name="jobIdKey">The IdKey of the job.</param>
    /// <returns>The key.</returns>
    public static string GetHistoryKey( string jobIdKey )
    {
        return $"service-job-{jobIdKey}";
    }

    /// <summary>
    /// Determines whether a status means that a run completed but did not succeed.
    /// </summary>
    /// <param name="status">The status.</param>
    /// <returns><c>true</c> if the run failed or had warnings.</returns>
    public static bool IsNonSuccessful( ServiceJobStatus? status )
    {
        return status == ServiceJobStatus.Exception || status == ServiceJobStatus.Warning;
    }

    /// <summary>
    /// Converts a status message to plain text. Jobs write these messages as HTML.
    /// </summary>
    /// <param name="message">The status message.</param>
    /// <returns>The plain text, or <c>null</c> if there is none.</returns>
    public static string GetPlainTextMessage( string message )
    {
        if ( message.IsNullOrWhiteSpace() )
        {
            return null;
        }

        // Removing the tags alone would join the lines of a list into one word.
        var text = _lineBreakTagExpression.Replace( message, "\n" ).StripHtml();

        text = WebUtility.HtmlDecode( text ).Replace( "\r\n", "\n" );
        text = _extraLineBreakExpression.Replace( text, "\n\n" ).Trim();

        return text.IsNullOrWhiteSpace() ? null : text;
    }

    /// <summary>
    /// Cuts text that is too long, and says so in the text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="maximumLength">The number of characters to keep.</param>
    /// <returns>The text, with a note at the end if it was cut.</returns>
    public static string CutWithNote( string text, int maximumLength )
    {
        if ( text == null || text.Length <= maximumLength )
        {
            return text;
        }

        return $"{text.Substring( 0, maximumLength )}\n[cut at {maximumLength} of {text.Length} characters]";
    }

    /// <summary>
    /// Gets when the run that is in progress started.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <param name="runningSinceByJobId">The newest start date of a run that has no stop date, by the Id of the job.</param>
    /// <returns>The start date, or <c>null</c> if the job is not running.</returns>
    private static DateTime? GetRunningSinceDateTime( ServiceJob job, Dictionary<int, DateTime?> runningSinceByJobId )
    {
        if ( !ServiceJobHealthEvaluator.IsRunning( job ) )
        {
            return null;
        }

        runningSinceByJobId.TryGetValue( job.Id, out var startDateTime );

        // A run that started before the last run completed was interrupted long ago
        // and never got a stop date. It is not the run that is in progress.
        var isCurrentRun = startDateTime.HasValue
            && ( !job.LastRunDateTime.HasValue || startDateTime.Value >= job.LastRunDateTime.Value );

        // Rock saves the job when a run starts, so that date is close enough.
        return isCurrentRun ? startDateTime : job.ModifiedDateTime;
    }

    #endregion
}
