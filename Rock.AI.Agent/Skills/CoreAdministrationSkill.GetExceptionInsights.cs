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

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.Model;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CoreAdministrationSkill
{
    #region Constants

    /// <summary>
    /// How many rows the two "top" lists of the exception insights hold.
    /// </summary>
    private const int TopExceptionInsightsCount = 10;

    /// <summary>
    /// The most exception groups the description filter lists by hash. EF writes
    /// each hash into the SQL text, and the time SQL Server takes to compile that
    /// text grows much faster than the list does.
    /// </summary>
    private const int MaximumDescriptionFilterGroupCount = 500;

    #endregion

    #region Tool(s)

    /// <summary>
    /// Gets an overview of the exceptions logged over a date range.
    /// </summary>
    /// <remarks>
    /// This answers "what is going wrong most" in one call, where
    /// <see cref="ListExceptions"/> would have to be paged through and added up.
    /// The grouping matches Rock's own Exception List: only outermost exceptions
    /// are counted, grouped by <see cref="ExceptionLog.ExceptionGroupHash"/>.
    /// </remarks>
    [Description( "Gets an overview of the exceptions logged over a date range: totals, how many people were affected, counts by day and by site, the 10 most common errors, and the 10 pages with the most errors." )]
    [AgentPurpose( "Shows how many errors happened, when and where they happened, and which ones are the most common." )]
    [AgentUsage( "The date range defaults to the last 7 days and cannot exceed 30 days. Only outermost exceptions are counted, so an error and its inner exceptions count once. TopExceptions and TopPages are each limited to 10 rows, so they do not add up to TotalCount when there are more. CountByDay has one row for each calendar day; its first and last days can be partial, because the range can start or end in the middle of a day. NoPageCount and NoSiteCount are errors that did not happen on a page or site, such as those from a job; they are part of TotalCount but are not in TopPages or CountBySite. AffectedPersonCount only includes people who were signed in. Use ListExceptions to see every error, ListExceptionInstances to see the occurrences of one error, and GetException for a full stack trace. When passing a TopExceptions description to ListExceptionInstances, leave off its trailing \"...\"." )]
    [AgentToolGuid( "D9959E42-85F7-4033-BBFB-DEA93FEE5FFD" )]
    public AgentToolResult GetExceptionInsights(
        DateTime? startDateTime = null,
        DateTime? endDateTime = null,
        [Description( "Narrows to exception types whose name contains this text." )]
        string exceptionType = null,
        [Description( "Narrows to errors whose description begins with this text. When passing a description from another exception tool, leave off its trailing \"...\"." )]
        string description = null,
        string siteIdKey = null,
        string pageIdKey = null,
        [Description( "Narrows to errors logged while this person was signed in. Errors logged while nobody was signed in have no person, so this filter leaves them out." )]
        string personIdKey = null )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );

        if ( !TryResolveExceptionDateRange( helper, startDateTime, endDateTime, out var start, out var end ) )
        {
            return helper.ErrorResult;
        }

        var siteId = ResolveOptionalEntityId<Rock.Model.Site>( helper, siteIdKey );
        var pageId = ResolveOptionalEntityId<Rock.Model.Page>( helper, pageIdKey );

        var exceptionLogService = new ExceptionLogService( AgentRequestContext.RockContext );

        var query = exceptionLogService.Queryable()
            .Where( e => e.CreatedDateTime >= start && e.CreatedDateTime < end );

        query = exceptionLogService.FilterByOutermost( query );
        query = helper.WhereOptionalIdKey( query, e => e.CreatedByPersonAlias.PersonId, personIdKey );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        if ( siteId.HasValue )
        {
            query = query.Where( e => e.SiteId == siteId.Value );
        }

        if ( pageId.HasValue )
        {
            query = query.Where( e => e.PageId == pageId.Value );
        }

        if ( exceptionType.IsNotNullOrWhiteSpace() )
        {
            query = query.Where( e => e.ExceptionType.Contains( exceptionType ) );
        }

        // This filter goes last because it first looks for matching groups, and
        // the other filters leave fewer groups to look through.
        if ( description.IsNotNullOrWhiteSpace() )
        {
            query = WhereExceptionDescriptionStartsWith( query, description );
        }

        var countByDay = GetExceptionCountByDay( query, start, end );
        var totalCount = countByDay.Sum( d => d.Count );

        if ( totalCount == 0 )
        {
            return NoData();
        }

        var result = new ExceptionInsightsResult
        {
            TotalCount = totalCount,
            UniqueExceptionCount = query
                .Select( e => e.ExceptionGroupHash )
                .Distinct()
                .Count(),
            AffectedPersonCount = query
                .Where( e => e.CreatedByPersonAliasId.HasValue )
                .Select( e => e.CreatedByPersonAlias.PersonId )
                .Distinct()
                .Count(),
            CountByDay = countByDay,
            TopExceptions = GetTopExceptions( query )
        };

        SetExceptionPageAndSiteCounts( result, query );

        // No history. The insights are reference data the agent can re-fetch.
        return Success( result )
            .WithoutHistoryContent();
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Narrows the exceptions to those whose description begins with the text.
    /// </summary>
    /// <param name="query">The exceptions, with every other filter already applied.</param>
    /// <param name="description">The text the description must begin with.</param>
    /// <returns>The narrowed query.</returns>
    private IQueryable<ExceptionLog> WhereExceptionDescriptionStartsWith( IQueryable<ExceptionLog> query, string description )
    {
        /*
            12/16/26 - CLAUDE

            The description is not in the covering index, so filtering by it makes
            every insights query read the table. On a log with 579,000 exceptions in
            30 days that took about 18 seconds. Exceptions in one group share the
            first 255 characters of their description, so it is enough to check one
            exception per group and then filter by the group hash, which is in the
            index. That took about 1.5 seconds.

            The hashes are read first, and not used as a sub-query, because SQL
            Server picked plans for the sub-query that took up to 43 seconds.

            ExceptionLogService.FilterByDescriptionPrefix is not used because it
            compares the whole 255 character prefix for equality, so any shorter
            text would match nothing.

            Reason: Keep the insights queries on the covering index.
        */
        if ( description.Length <= ExceptionLogService.DescriptionGroupingPrefixLength )
        {
            var latestExceptionIds = query
                .GroupBy( e => e.ExceptionGroupHash )
                .Select( g => g.Max( e => e.Id ) );

            var groupHashes = new ExceptionLogService( AgentRequestContext.RockContext )
                .Queryable()
                .Where( e => latestExceptionIds.Contains( e.Id )
                    && e.Description.StartsWith( description ) )
                .Select( e => e.ExceptionGroupHash )
                .Take( MaximumDescriptionFilterGroupCount + 1 )
                .ToList();

            if ( groupHashes.Count <= MaximumDescriptionFilterGroupCount )
            {
                return query.Where( e => groupHashes.Contains( e.ExceptionGroupHash ) );
            }
        }

        // Either the text is longer than the part a group shares, or it matches
        // too many groups to list. Read the descriptions from the table.
        return query.Where( e => e.Description.StartsWith( description ) );
    }

    /// <summary>
    /// Counts the exceptions on each calendar day of the date range, adding a
    /// zero row for each day that had none.
    /// </summary>
    /// <param name="query">The filtered exceptions.</param>
    /// <param name="start">The inclusive start of the date range.</param>
    /// <param name="end">The exclusive end of the date range.</param>
    /// <returns>One row per calendar day, in date order.</returns>
    private static List<ExceptionDayCountResult> GetExceptionCountByDay( IQueryable<ExceptionLog> query, DateTime start, DateTime end )
    {
        // The Exception List block groups by DbFunctions.DiffDays. That function
        // throws outside of SQL, so the date parts are used here to keep this
        // tool testable against a mocked context.
        var countsByDay = query
            .GroupBy( e => new
            {
                e.CreatedDateTime.Value.Year,
                e.CreatedDateTime.Value.Month,
                e.CreatedDateTime.Value.Day
            } )
            .Select( g => new
            {
                g.Key.Year,
                g.Key.Month,
                g.Key.Day,
                Count = g.Count()
            } )
            .ToList()
            .ToDictionary( g => new DateTime( g.Year, g.Month, g.Day ), g => g.Count );

        // The end is exclusive, so a range that ends at midnight does not
        // include the day that begins there.
        var lastDate = end.AddTicks( -1 ).Date;
        var results = new List<ExceptionDayCountResult>();

        for ( var date = start.Date; date <= lastDate; date = date.AddDays( 1 ) )
        {
            results.Add( new ExceptionDayCountResult
            {
                Date = date.ToString( "yyyy-MM-dd" ),
                Count = countsByDay.GetValueOrDefault( date, 0 )
            } );
        }

        return results;
    }

    /// <summary>
    /// Gets the most common errors.
    /// </summary>
    /// <param name="query">The filtered exceptions.</param>
    /// <returns>One summary per error, highest count first.</returns>
    private List<ExceptionSummaryResult> GetTopExceptions( IQueryable<ExceptionLog> query )
    {
        /*
            12/15/26 - CLAUDE

            This follows the Exception List block. It groups by the computed
            ExceptionGroupHash and reads only columns that the covering index
            IX_Outermost_ParentId_CreatedDateTime carries, so the grouping does not
            read the table. It projects, then groups, then aggregates, because using
            the group's elements in the projection (g.First(), g.Count( predicate ))
            makes EF6 emit one sub-query per group.

            Unlike the block, it does not aggregate the ExceptionType. SQL Server
            grants the grouping too little memory to carry that text, so it spills to
            tempdb. On a log with 579,000 exceptions in 30 days, the query took 9 to
            20 seconds with the type and 0.2 seconds without it.

            The type is part of the hash, so every row of a group has the same one.
            It is read by Id afterward, with the descriptions of the top rows, which
            are cut in SQL. A single description can be hundreds of thousands of
            characters.

            Reason: Keep the grouping small enough to stay in memory, and never pull a full description.
        */
        var groups = query
            .Select( e => new
            {
                e.ExceptionGroupHash,
                e.Id,
                e.CreatedDateTime
            } )
            .GroupBy( e => e.ExceptionGroupHash )
            .Select( g => new
            {
                LatestExceptionId = g.Max( e => e.Id ),
                Count = g.Count(),
                FirstOccurredDateTime = g.Min( e => e.CreatedDateTime ),
                LastOccurredDateTime = g.Max( e => e.CreatedDateTime )
            } )
            .OrderByDescending( g => g.Count )
            .ThenByDescending( g => g.LatestExceptionId )
            .Take( TopExceptionInsightsCount )
            .ToList();

        var latestExceptionIds = groups.Select( g => g.LatestExceptionId ).ToList();

        var latestExceptions = new ExceptionLogService( AgentRequestContext.RockContext )
            .Queryable()
            .Where( e => latestExceptionIds.Contains( e.Id ) )
            .Select( e => new
            {
                e.Id,
                e.Guid,
                e.ExceptionType,
                DescriptionPrefix = e.Description.Substring( 0, ExceptionLogService.DescriptionGroupingPrefixLength )
            } )
            .ToDictionary( e => e.Id );

        return groups
            .Select( g =>
            {
                // The row can be missing if the log was cleared between the two
                // queries. The counts are still worth returning.
                latestExceptions.TryGetValue( g.LatestExceptionId, out var latestException );

                return new ExceptionSummaryResult
                {
                    ExceptionType = latestException?.ExceptionType,
                    Description = ExceptionLogService.GetDisplayDescription( latestException?.DescriptionPrefix ),
                    Count = g.Count,
                    FirstOccurredDateTime = g.FirstOccurredDateTime,
                    LastOccurredDateTime = g.LastOccurredDateTime,
                    SampleException = new KeyNameResult
                    {
                        Id = g.LatestExceptionId,
                        Guid = latestException?.Guid,
                        Name = latestException?.ExceptionType
                    }
                };
            } )
            .ToList();
    }

    /// <summary>
    /// Sets the page and site counts of the result.
    /// </summary>
    /// <remarks>
    /// Exceptions without a page or site get their own count instead of a row. A
    /// "no page" row would take one of the 10 places, and it would have no IdKey
    /// to filter by.
    /// </remarks>
    /// <param name="result">The result to set the counts on.</param>
    /// <param name="query">The filtered exceptions.</param>
    private void SetExceptionPageAndSiteCounts( ExceptionInsightsResult result, IQueryable<ExceptionLog> query )
    {
        // SQL returns one row per page and site combination. That is few enough
        // rows to add up in memory for both breakdowns.
        var groupCounts = query
            .GroupBy( e => new { e.PageId, e.SiteId } )
            .Select( g => new
            {
                g.Key.PageId,
                g.Key.SiteId,
                Count = g.Count()
            } )
            .ToList();

        result.NoPageCount = groupCounts.Where( g => !g.PageId.HasValue ).Sum( g => g.Count );
        result.NoSiteCount = groupCounts.Where( g => !g.SiteId.HasValue ).Sum( g => g.Count );

        result.TopPages = groupCounts
            .Where( g => g.PageId.HasValue )
            .GroupBy( g => g.PageId.Value )
            .Select( g => new SummaryGroupResult
            {
                Id = g.Key,
                Total = g.Sum( c => c.Count )
            } )
            .OrderByDescending( r => r.Total )
            .ThenBy( r => r.Id )
            .Take( TopExceptionInsightsCount )
            .ToList();

        // Only the pages that made the list need a name.
        foreach ( var topPage in result.TopPages )
        {
            topPage.Name = PageCache.Get( topPage.Id.Value, AgentRequestContext.RockContext )?.InternalName;
        }

        result.CountBySite = groupCounts
            .Where( g => g.SiteId.HasValue )
            .GroupBy( g => g.SiteId.Value )
            .Select( g => new SummaryGroupResult
            {
                Id = g.Key,
                Name = SiteCache.Get( g.Key, AgentRequestContext.RockContext )?.Name,
                Total = g.Sum( c => c.Count )
            } )
            .OrderByDescending( r => r.Total )
            .ThenBy( r => r.Id )
            .ToList();
    }

    #endregion
}
