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
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.AI.Agent.Utilities.CoreAdministrationSkill;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CoreAdministrationSkill
{
    #region Tool(s)

    /// <summary>
    /// Lists the scheduled jobs and checks the health of each one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The health check is part of this tool and not a tool of its own, because
    /// every tool costs the agent context. "How are my jobs doing?" is one call with
    /// hasFindings set to true.
    /// </para>
    /// <para>
    /// Why not a cursor: the findings come from the cron expression and are worked
    /// out in memory, so the database cannot filter or sort by them. A cursor needs
    /// a database query to continue from. Every job is checked, and only the result
    /// is paged, so the counts always cover all the jobs.
    /// </para>
    /// </remarks>
    [Description( "Lists the scheduled jobs in Rock and reports the problems found on each one, such as failing, overdue, stuck, or never run." )]
    [AgentPurpose( "Answers how the scheduled jobs are doing, and finds the IdKey of a job." )]
    [AgentUsage( "For a health check, set hasFindings to true. The counts by status and by finding in the metadata cover every job that matches isActive, includeSystem, and partialName, before the other filters are applied. Use nonSuccessfulRunSince to find jobs that fail now and then but show Success today. Only active jobs are returned unless isActive is set to false or null. Call GetJob for the full status message and recent runs." )]
    [AgentToolGuid( "B3CA30FE-4AC2-4233-8296-46F3CAF77F45" )]
    public AgentToolResult ListJobs(
        [Description( "True returns only jobs with at least one finding. False returns only jobs with none." )]
        bool? hasFindings = null,
        ServiceJobStatus? status = null,
        [Description( "Returns only jobs with a failed run or a run with warnings since this date, and adds run counts to each job." )]
        DateTime? nonSuccessfulRunSince = null,
        [Description( "True returns active jobs, false returns inactive jobs, and null returns both." )]
        bool? isActive = true,
        bool includeSystem = true,
        string partialName = null,
        int pageNumber = 1 )
    {
        // The request context lives as long as the chat and can hold jobs it read
        // earlier. Job status changes all the time, so read it with a new context.
        using var rockContext = RockApp.Current.CreateRockContext();

        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );
        var now = RockDateTime.Now;

        if ( pageNumber < 1 )
        {
            return Error( $"{nameof( pageNumber )} must be 1 or more." );
        }

        if ( nonSuccessfulRunSince > now )
        {
            return Error( $"{nameof( nonSuccessfulRunSince )} must be in the past." );
        }

        var jobQuery = new ServiceJobService( rockContext ).Queryable().AsNoTracking();

        if ( isActive.HasValue )
        {
            jobQuery = jobQuery.Where( j => ( j.IsActive ?? false ) == isActive.Value );
        }

        if ( !includeSystem )
        {
            jobQuery = jobQuery.Where( j => !j.IsSystem );
        }

        if ( partialName.IsNotNullOrWhiteSpace() )
        {
            jobQuery = jobQuery.Where( j => j.Name.Contains( partialName ) );
        }

        var jobs = jobQuery.ToList();

        var healthContexts = ServiceJobResultHelper.GetHealthContexts( jobs, now, rockContext );

        var results = jobs
            .Select( j =>
            {
                var result = new ServiceJobResult();

                ServiceJobResultHelper.SetCommonValues( result, j, healthContexts[j.Id] );
                result.StatusMessage = ServiceJobResultHelper.GetPlainTextMessage( j.LastStatusMessage )?.Truncate( 255 );

                return new { Job = j, Status = ServiceJobHealthEvaluator.GetStatus( j ), Result = result };
            } )
            .ToList();

        helper.AddMetadata( "jobsChecked", results.Count );

        helper.AddMetadata( "countsByStatus", results
            .GroupBy( r => r.Status?.ToString() ?? "Unknown" )
            .ToDictionary( g => g.Key, g => g.Count() ) );

        helper.AddMetadata( "countsByFinding", results
            .SelectMany( r => r.Result.Findings )
            .GroupBy( f => f.Code )
            .ToDictionary( g => g.Key.ToString(), g => g.Count() ) );

        if ( hasFindings.HasValue )
        {
            results = results.Where( r => r.Result.Findings.Any() == hasFindings.Value ).ToList();
        }

        if ( status.HasValue )
        {
            results = results.Where( r => r.Status == status.Value ).ToList();
        }

        if ( nonSuccessfulRunSince.HasValue )
        {
            SetRunCounts( results.Select( r => (r.Job, r.Result) ).ToList(), nonSuccessfulRunSince.Value, rockContext );

            results = results.Where( r => r.Result.NonSuccessfulRunCount > 0 ).ToList();

            if ( results.Any( r => r.Result.IsRunCountPartial == true ) )
            {
                helper.AddInstructions( "A job with isRunCountPartial set to true can have more failed runs than the counts show, because Rock does not have a record of every run since that date. Say so when you report the counts." );
            }
        }

        helper.AddMetadata( "totalMatches", results.Count );

        // The jobs that need attention come first.
        var orderedResults = results
            .OrderBy( r => r.Result.Findings.Any() ? 0 : 1 )
            .ThenBy( r => r.Job.Name )
            .ThenBy( r => r.Job.Id )
            .Select( r => r.Result );

        var page = helper.GetPaginatedItems( orderedResults, pageNumber );
        var historyPage = page.WithItems( page.Items.Select( ServiceJobResultHelper.GetHistorySummary ).ToList() );

        helper.AddInstructions( JobTextInstructions );

        return helper.GetPaginatedResult( page )
            .WithHistoryContent( historyPage, "service-jobs" );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Adds the run counts since a date to each job.
    /// </summary>
    /// <remarks>
    /// Rock keeps a limited number of runs for each job, and a job can have none. A
    /// job without a record of every run is marked, so the agent does not report a
    /// count that is too low as if it were exact.
    /// </remarks>
    /// <param name="jobs">The jobs, each with the result to update.</param>
    /// <param name="since">The date to count from.</param>
    /// <param name="rockContext">The context to read from.</param>
    private static void SetRunCounts( List<(Rock.Model.ServiceJob Job, ServiceJobResult Result)> jobs, DateTime since, RockContext rockContext )
    {
        var jobIds = jobs.Select( j => j.Job.Id ).ToList();

        // Uses a sum of ones rather than a filtered count, because Entity Framework
        // turns each filtered count into a query of its own.
        var countsByJobId = new ServiceJobHistoryService( rockContext )
            .Queryable()
            .AsNoTracking()
            .Where( h => jobIds.Contains( h.ServiceJobId ) )
            .Select( h => new
            {
                h.ServiceJobId,
                h.StartDateTime,
                IsCompletedInRange = h.StartDateTime >= since && h.Status != "Running",
                IsNonSuccessfulInRange = h.StartDateTime >= since && ( h.Status == "Exception" || h.Status == "Warning" || h.Status.StartsWith( "Error" ) )
            } )
            .GroupBy( h => h.ServiceJobId )
            .Select( g => new
            {
                JobId = g.Key,
                RecordedRunCount = g.Count(),
                OldestStartDateTime = g.Min( h => h.StartDateTime ),
                RunCount = g.Sum( h => h.IsCompletedInRange ? 1 : 0 ),
                NonSuccessfulRunCount = g.Sum( h => h.IsNonSuccessfulInRange ? 1 : 0 ),
                LastNonSuccessfulRunDateTime = g.Max( h => h.IsNonSuccessfulInRange ? h.StartDateTime : null )
            } )
            .ToDictionary( g => g.JobId );

        foreach ( var (job, result) in jobs )
        {
            if ( countsByJobId.TryGetValue( job.Id, out var counts ) )
            {
                // Rock deletes the oldest runs above the history count. Zero or less
                // means the default of 500.
                var maximumRunCount = job.HistoryCount > 0 ? job.HistoryCount : 500;

                result.RunCount = counts.RunCount;
                result.NonSuccessfulRunCount = counts.NonSuccessfulRunCount;
                result.LastNonSuccessfulRunDateTime = counts.LastNonSuccessfulRunDateTime;
                result.IsRunCountPartial = counts.RecordedRunCount >= maximumRunCount && counts.OldestStartDateTime > since;

                continue;
            }

            // With no recorded runs, only the last run can be judged.
            var isLastRunInRange = job.LastRunDateTime >= since;
            var isLastRunNonSuccessful = isLastRunInRange && ServiceJobResultHelper.IsNonSuccessful( ServiceJobHealthEvaluator.GetStatus( job ) );

            result.RunCount = isLastRunInRange ? 1 : 0;
            result.NonSuccessfulRunCount = isLastRunNonSuccessful ? 1 : 0;
            result.LastNonSuccessfulRunDateTime = isLastRunNonSuccessful ? job.LastRunDateTime : null;
            result.IsRunCountPartial = isLastRunInRange;
        }
    }

    #endregion
}
