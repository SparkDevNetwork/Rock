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

using Rock.Attribute;
using Rock.Enums.Controls;
using Rock.Model;
using Rock.Obsidian.UI;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Core.ExceptionList;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Core.Grid;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace Rock.Blocks.Core
{
    /// <summary>
    /// Exception List Block
    /// </summary>
    /// <seealso cref="Rock.Blocks.RockBlockType" />

    [DisplayName( "Exception List" )]
    [Category( "Core" )]
    [Description( "Lists all exceptions." )]

    #region Block Attributes

    [IntegerField(
        "Summary Count Days",
        Key = AttributeKey.SummaryCountDays,
        Description = "Summary field for exceptions that have occurred within the last x days. Default value is 7.",
        Category = AttributeCategory.GeneralSettings,
        DefaultIntegerValue = 7,
        Order = 0,
        IsRequired = false )]

    [BooleanField(
        "Show Legend",
        Key = AttributeKey.ShowLegend,
        Description = "When enabled, the chart will display a legend.",
        Category = AttributeCategory.GeneralSettings,
        DefaultBooleanValue = true,
        Order = 1,
        IsRequired = false )]

    [CustomDropdownListField(
        "Legend Position",
        Key = AttributeKey.LegendPosition,
        Description = "Select the position of the Legend (corner)",
        Category = AttributeCategory.GeneralSettings,
        ListSource = "ne,nw,se,sw",
        DefaultValue = "ne",
        Order = 2,
        IsRequired = false )]

    [LinkedPage(
        "Detail Page",
        Key = AttributeKey.DetailPage,
        Description = "The page to navigate to when an exception entry is selected.",
        Category = AttributeCategory.LinkedPages,
        Order = 0,
        IsRequired = true )]

    #endregion Block Attributes

    [Rock.SystemGuid.EntityTypeGuid( "A19AB7C6-F986-429E-B28A-2E57658185DF" )]
    // was [Rock.SystemGuid.BlockTypeGuid( "F476143B-58E8-4E30-9D86-D3AB28368DB3" )]
    [Rock.SystemGuid.BlockTypeGuid( "6302B319-9830-4BE3-A402-17801C88F7E4" )]
    public class ExceptionList : RockBlockType, ICustomGridColumns
    {
        #region Keys

        private static class AttributeKey
        {
            public const string SummaryCountDays = "SummaryCountDays";
            public const string ShowLegend = "ShowLegend";
            public const string LegendPosition = "LegendPosition";
            public const string DetailPage = "DetailPage";
        }

        private static class AttributeCategory
        {
            public const string GeneralSettings = "";
            public const string LinkedPages = "Linked Pages";
        }

        private static class NavigationUrlKey
        {
            public const string DetailPage = "DetailPage";
        }

        private static class PageParameterKey
        {
            public const string ExceptionId = "ExceptionId";
        }

        private static class PersonPreferenceKey
        {
            public const string FilterSite = "filter-site";
            public const string FilterPage = "filter-page";
            public const string FilterPerson = "filter-person";
            public const string FilterExceptionTypeName = "filter-exception-type-name";
            public const string FilterDateRange = "filter-date-range";
        }

        #endregion Keys

        #region Fields

        /// <summary>
        /// The backing field for the <see cref="FilterPersonId"/> property.
        /// </summary>
        private int? _filterPersonId;

        #endregion Fields

        #region Properties

        /// <summary>
        /// Gets the block person preferences.
        /// </summary>
        private PersonPreferenceCollection BlockPersonPreferences => this.GetBlockPersonPreferences();

        /// <summary>
        /// Gets the identifier of the <see cref="Site"/> by which to filter the results.
        /// </summary>
        private int? FilterSiteId
        {
            get
            {
                var siteGuid = BlockPersonPreferences
                    .GetValue( PersonPreferenceKey.FilterSite )
                    .AsGuidOrNull();

                int? siteId = null;

                if ( siteGuid.HasValue )
                {
                    siteId = SiteCache.GetId( siteGuid.Value );
                }

                return siteId;
            }
        }

        /// <summary>
        /// Gets the identifier of the <see cref="Page"/> by which to filter the results.
        /// </summary>
        private int? FilterPageId
        {
            get
            {
                var pageGuid = BlockPersonPreferences
                    .GetValue( PersonPreferenceKey.FilterPage )
                    .FromJsonOrNull<ListItemBag>()?.Value?.AsGuidOrNull();

                int? pageId = null;

                if ( pageGuid.HasValue )
                {
                    pageId = PageCache.GetId( pageGuid.Value );
                }

                return pageId;
            }
        }

        /// <summary>
        /// Gets the identifier of the <see cref="Person"/> by whom to filter the results.
        /// </summary>
        private int FilterPersonId
        {
            get
            {
                if ( !_filterPersonId.HasValue )
                {
                    var filterPersonAliasGuid = BlockPersonPreferences
                        .GetValue( PersonPreferenceKey.FilterPerson )
                        .FromJsonOrNull<ListItemBag>()?.Value?.AsGuidOrNull();

                    if ( filterPersonAliasGuid.HasValue )
                    {
                        _filterPersonId = new PersonAliasService( RockContext )
                            .GetPersonId( filterPersonAliasGuid.Value );
                    }

                    if ( !_filterPersonId.HasValue )
                    {
                        _filterPersonId = 0;
                    }
                }

                return _filterPersonId.Value;
            }
        }

        /// <summary>
        /// Gets the name of the exception type by which to filter the results.
        /// </summary>
        private string FilterExceptionTypeName => BlockPersonPreferences
            .GetValue( PersonPreferenceKey.FilterExceptionTypeName );

        /// <summary>
        /// Gets the send date range by which to filter the results.
        /// </summary>
        private SlidingDateRangeBag FilterDateRange => BlockPersonPreferences
            .GetValue( PersonPreferenceKey.FilterDateRange )
            .ToSlidingDateRangeBagOrNull();

        /// <summary>
        /// Gets the number of days to represent within the subset count grid column.
        /// </summary>
        private int SubsetCountDays => Math.Abs( GetAttributeValue( AttributeKey.SummaryCountDays ).AsIntegerOrNull() ?? 7 );

        /// <summary>
        /// Gets whether the chart legend should be shown.
        /// </summary>
        private bool ShowChartLegend => GetAttributeValue( AttributeKey.ShowLegend ).AsBoolean();

        /// <summary>
        /// Gets the position of the chart legend.
        /// </summary>
        private string ChartLegendPosition => GetAttributeValue( AttributeKey.LegendPosition );

        /// <summary>
        /// Gets whether the current person has block edit authorization.
        /// </summary>
        private bool CanEdit => BlockCache.IsAuthorized( Authorization.EDIT, GetCurrentPerson() );

        #endregion Properties

        #region RockBlockType Implementation

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = new ListBlockBox<ExceptionListOptionsBag>();
            var builder = GetGridBuilder();

            box.ExpectedRowCount = 100;
            box.Options = GetBoxOptions();
            box.GridDefinition = builder.BuildDefinition();
            box.NavigationUrls = GetBoxNavigationUrls();

            return box;
        }

        #endregion RockBlockType Implementation

        #region Block Actions

        /// <summary>
        /// Gets the summary data.
        /// </summary>
        /// <returns>A bag containing the summary data.</returns>
        [BlockAction]
        public BlockActionResult GetSummaryData()
        {
            // Default to the last month if a null/invalid range was selected.
            var defaultSlidingDateRange = new SlidingDateRangeBag
            {
                RangeType = SlidingDateRangeType.Last,
                TimeUnit = TimeUnitType.Month,
                TimeValue = 1
            };

            var dateRange = FilterDateRange.Validate( defaultSlidingDateRange ).ActualDateRange;
            var dateTimeStart = dateRange.Start;
            var dateTimeEnd = dateRange.End;

            var queryable = GetFilteredExceptionLogQueryable( dateTimeStart, dateTimeEnd );

            var exceptionLogSummaries = GetExceptionLogSummaries( queryable );

            var gridBuilder = GetGridBuilder();

            var gridDataBag = gridBuilder.Build(
                exceptionLogSummaries.OrderByDescending( s => s.LastExceptionDate )
            );

            var summaryData = new ExceptionListSummaryDataBag
            {
                GridDataBag = gridDataBag,
                ExceptionCountsPerDay = GetExceptionCountsPerDay( queryable, dateTimeStart.Value )
            };

            return ActionOk( summaryData );
        }

        /// <summary>
        /// Creates an entity set for the subset of selected rows in the grid.
        /// </summary>
        /// <returns>An action result that contains identifier of the entity set.</returns>
        [BlockAction]
        public BlockActionResult CreateGridEntitySet( GridEntitySetBag entitySet )
        {
            if ( entitySet == null )
            {
                return ActionBadRequest( "No entity set data was provided." );
            }

            // The summary rows are grouped exception types, not records of one
            // entity type, so every key of a typed set is dropped.
            var allowedEntityKeys = entitySet.EntityTypeKey.IsNotNullOrWhiteSpace() ? new GridEntityKeys() : null;

            var rockEntitySet = GridHelper.CreateEntitySet( entitySet, allowedEntityKeys );

            if ( rockEntitySet == null )
            {
                return ActionBadRequest( "No entities were found to create the set." );
            }

            return ActionOk( rockEntitySet.Id.ToString() );
        }

        /// <summary>
        /// Clears all exceptions from the database.
        /// </summary>
        /// <returns>A <see cref="BlockActionResult"/> indicating the outcome of the operation.</returns>
        [BlockAction]
        public BlockActionResult ClearAllExceptions()
        {
            if ( !CanEdit )
            {
                return ActionUnauthorized( "You are not authorized to clear all exceptions." );
            }

            ExceptionLogService.TruncateLog();

            return ActionOk();
        }

        #endregion Block Actions

        #region Private Methods

        /// <summary>
        /// Gets the box options required for the component to render the list.
        /// </summary>
        /// <returns>The options that provide additional details to the block.</returns>
        private ExceptionListOptionsBag GetBoxOptions()
        {
            var siteItems = SiteCache.All()
                .OrderBy( s => s.Name )
                .ToListItemBagList();

            var options = new ExceptionListOptionsBag
            {
                SiteItems = siteItems,
                SubsetCountDays = SubsetCountDays,
                ShowClearAllExceptionsButton = CanEdit,
                ShowChartLegend = ShowChartLegend,
                ChartLegendPosition = ChartLegendPosition
            };

            return options;
        }

        /// <summary>
        /// Gets the grid builder for the exception list.
        /// </summary>
        /// <returns>The grid builder for the exception list.</returns>
        private GridBuilder<ExceptionLogSummary> GetGridBuilder()
        {
            var gridBuilder = new GridBuilder<ExceptionLogSummary>()
                .WithBlock( this )
                .AddField( "idKey", a => a.IdKey )
                .AddDateTimeField( "lastExceptionDate", a => a.LastExceptionDate )
                .AddTextField( "exceptionTypeName", a =>
                {
                    var periodIndex = a.ExceptionTypeName?.LastIndexOf( "." ) ?? 0;
                    if ( periodIndex > 0 )
                    {
                        return a.ExceptionTypeName.Substring( periodIndex + 1 );
                    }

                    return a.ExceptionTypeName;
                } )
                .AddTextField( "description", a => a.Description )
                .AddField( "totalCount", a => a.TotalCount )
                .AddField( "subsetCount", a => a.SubsetCount );

            return gridBuilder;
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            return new Dictionary<string, string>
            {
                [NavigationUrlKey.DetailPage] = this.GetLinkedPageUrl( AttributeKey.DetailPage, PageParameterKey.ExceptionId, "((Key))" ),
            };
        }

        /// <summary>
        /// Gets the outermost exception logs within the specified date range, further filtered by the
        /// individual's grid settings (site, page, person and exception type).
        /// </summary>
        /// <param name="dateTimeStart">The inclusive start of the date range.</param>
        /// <param name="dateTimeEnd">The exclusive end of the date range.</param>
        /// <returns>A queryable of the filtered exception logs.</returns>
        private IQueryable<ExceptionLog> GetFilteredExceptionLogQueryable( DateTime? dateTimeStart, DateTime? dateTimeEnd )
        {
            var exceptionLogService = new ExceptionLogService( RockContext );
            var qry = exceptionLogService
                .Queryable()
                .Where( e =>
                    e.CreatedDateTime >= dateTimeStart
                    && e.CreatedDateTime < dateTimeEnd
                );

            // Only include outermost exceptions (those without a parent exception).
            qry = exceptionLogService.FilterByOutermost( qry );

            var filterSiteId = FilterSiteId;
            if ( filterSiteId.HasValue )
            {
                qry = qry.Where( e => e.SiteId == filterSiteId.Value );
            }

            var filterPageId = FilterPageId;
            if ( filterPageId.HasValue )
            {
                qry = qry.Where( e => e.PageId == filterPageId.Value );
            }

            var filterPersonId = FilterPersonId;
            if ( filterPersonId > 0 )
            {
                qry = qry.Where( e =>
                    e.CreatedByPersonAliasId.HasValue
                    && e.CreatedByPersonAlias.PersonId == filterPersonId
                );
            }

            var filterExceptionTypeName = FilterExceptionTypeName;
            if ( filterExceptionTypeName.IsNotNullOrWhiteSpace() )
            {
                qry = qry.Where( e => e.ExceptionType.Contains( filterExceptionTypeName ) );
            }

            return qry;
        }

        /// <summary>
        /// Gets one summary row per exception group for the filtered exception logs, grouping and aggregating
        /// in SQL.
        /// </summary>
        /// <param name="qry">The filtered exception logs.</param>
        /// <returns>The exception log summaries.</returns>
        private List<ExceptionLogSummary> GetExceptionLogSummaries( IQueryable<ExceptionLog> qry )
        {
            var minSubsetCountDate = RockDateTime.Today.AddDays( -SubsetCountDays );

            /*
                8/26/26 - MSE

                This grouping used to happen in memory: every outermost exception in the date window, full
                description included, was pulled from SQL only to be grouped and thrown away. It now happens in SQL
                on the ExceptionGroupHash computed column, so one row per group leaves the database.

                The query is fully covered by IX_Outermost_ParentId_CreatedDateTime (see
                PostV20AddExceptionListIndex): the ParentId filter matches the index's WHERE clause, the date range
                seeks on CreatedDateTime, and ExceptionGroupHash and Id are both carried by the index, so the table
                is never read. Referencing any column the index does not carry (Description, StackTrace) would force
                a key lookup for every row in the window.

                The shape matters too: project, then group, then aggregate. Referencing the group's elements in the
                projection (g.First(), g.Count( predicate )) makes EF6 emit a correlated sub-query that re-scans the
                index once per group.

                Reason: Group in SQL with a single GROUP BY against a covering index so the block scales with the number of groups rather than the number of exceptions.

                12/16/26 - CLAUDE

                Do not add ExceptionType back to this aggregate, even though the index carries it. SQL Server grants
                the grouping too little memory to hold that text for every group, so the hash aggregate spills to
                tempdb. Grouping 571,000 exceptions took 17 to 18 seconds with the type and 0.2 seconds without it.

                The type is part of the hash, so it is read by Id afterward with the description. The hash treats a
                NULL type as an empty one, so a group can hold both. The grid shows both as blank.

                Reason: Keep the grouping small enough to stay in memory.
            */
            var exceptionLogGroups = qry
                .Select( e => new
                {
                    e.ExceptionGroupHash,
                    e.Id,
                    e.CreatedDateTime,
                    SubsetCount = e.CreatedDateTime >= minSubsetCountDate ? 1 : 0
                } )
                .GroupBy( e => e.ExceptionGroupHash )
                .Select( g => new ExceptionLogGroupInfo
                {
                    ExceptionGroupHash = g.Key,
                    LatestExceptionId = g.Max( e => e.Id ),
                    LastExceptionDate = g.Max( e => e.CreatedDateTime ),
                    TotalCount = g.Count(),
                    SubsetCount = g.Sum( e => e.SubsetCount )
                } )
                .ToList();

            var displayInfos = GetDisplayInfoByExceptionId( exceptionLogGroups.Select( g => g.LatestExceptionId ).ToList() );

            return exceptionLogGroups
                .Select( g =>
                {
                    // The exception can be missing if the log was cleared between the two queries.
                    displayInfos.TryGetValue( g.LatestExceptionId, out var displayInfo );

                    return new ExceptionLogSummary
                    {
                        IdKey = g.LatestExceptionId.AsIdKey(),
                        LastExceptionDate = g.LastExceptionDate,
                        ExceptionTypeName = displayInfo?.ExceptionType,
                        Description = displayInfo?.Description,
                        TotalCount = g.TotalCount,
                        SubsetCount = g.SubsetCount
                    };
                } )
                .ToList();
        }

        /// <summary>
        /// Gets the type and description to display for each of the specified exceptions, keyed by exception identifier.
        /// </summary>
        /// <param name="exceptionIds">The identifiers of the exceptions to read, one per group.</param>
        /// <returns>The types and descriptions to display, keyed by exception identifier.</returns>
        private Dictionary<int, ExceptionLogDisplayInfo> GetDisplayInfoByExceptionId( List<int> exceptionIds )
        {
            if ( !exceptionIds.Any() )
            {
                return new Dictionary<int, ExceptionLogDisplayInfo>();
            }

            /*
                8/28/26 - MSE

                The grouping hash cannot be displayed, so this second query reads the type and description of each
                group's most recent exception by Id, a seek on the primary key. Every row in a group shares the type
                and the first DescriptionGroupingPrefixLength characters of the description by definition, so any
                member describes the group; the most recent one is used because that is the row the grid already
                links to. The cost scales with the number of groups rather than the number of exceptions.

                Contains() on a list of ids is used rather than a sub-query because the aggregate above has already
                been executed to build the grid rows, and re-expressing it as a sub-query would scan the covering
                index a second time. The list is one entry per grid row, so it stays far below the parameter batch
                size that makes WHERE IN a problem.

                Reason: The hash cannot carry display text, so each group's type and description are read back by primary key.
            */
            return new ExceptionLogService( RockContext )
                .Queryable()
                .Where( e => exceptionIds.Contains( e.Id ) )
                .Select( e => new
                {
                    e.Id,
                    e.ExceptionType,
                    DescriptionPrefix = e.Description.Substring( 0, ExceptionLogService.DescriptionGroupingPrefixLength )
                } )
                .ToList()
                .ToDictionary( e => e.Id, e => new ExceptionLogDisplayInfo
                {
                    ExceptionType = e.ExceptionType,
                    Description = ExceptionLogService.GetDisplayDescription( e.DescriptionPrefix )
                } );
        }

        /// <summary>
        /// Gets the daily exception counts for the filtered exception logs, aggregating in SQL.
        /// </summary>
        /// <param name="qry">The filtered exception logs.</param>
        /// <param name="dateTimeStart">The start of the date range; each day is queried as an offset from this date.</param>
        /// <returns>A bag that contains the daily exception counts.</returns>
        private ExceptionCountsPerDayBag GetExceptionCountsPerDay( IQueryable<ExceptionLog> qry, DateTime dateTimeStart )
        {
            var baseDate = dateTimeStart.Date;

            /*
                8/26/26 - MSE

                DbFunctions.DiffDays translates to DATEDIFF( DAY, @baseDate, [CreatedDateTime] ), an integer SQL
                Server can hash-aggregate straight from the covering index. DbFunctions.TruncateTime instead
                translates to CAST( CAST( [CreatedDateTime] AS DATE ) AS DATETIME2 ), which SQL Server sorts before
                aggregating, spilling to tempdb on larger windows, and measured roughly twice as slow across
                hundreds of thousands of rows.

                Reason: Group by an integer day offset in SQL so the chart query stays a cheap aggregate.
            */
            var dailyTypeCounts = qry
                .Select( e => new
                {
#if REVIEW_NETFRAMEWORK
                    DayOffset = DbFunctions.DiffDays( baseDate, e.CreatedDateTime ),
#else
                    DayOffset = EF.Functions.DateDiffDay( baseDate, e.CreatedDateTime ),
#endif
                    e.ExceptionType
                } )
                .GroupBy( e => new { e.DayOffset, e.ExceptionType } )
                .Select( g => new
                {
                    g.Key.DayOffset,
                    g.Key.ExceptionType,
                    ExceptionCount = g.Count()
                } )
                .ToList();

            var exceptionCountsPerDay = new ExceptionCountsPerDayBag
            {
                DateLabels = new List<string>(),
                TotalExceptionCounts = new List<int>(),
                UniqueExceptionTypeCounts = new List<int>()
            };

            // Each SQL row represents one exception type on one day, so the number of rows for a day is the
            // number of unique exception types that occurred that day.
            foreach ( var dailySummary in dailyTypeCounts
                .Where( d => d.DayOffset.HasValue )
                .GroupBy( d => d.DayOffset.Value )
                .Select( g => new
                {
                    DateValue = baseDate.AddDays( g.Key ),
                    ExceptionCount = g.Sum( d => d.ExceptionCount ),
                    ExceptionTypeCount = g.Count()
                } )
                .OrderBy( g => g.DateValue ) )
            {
                exceptionCountsPerDay.DateLabels.Add( dailySummary.DateValue.ToISO8601DateString() );
                exceptionCountsPerDay.TotalExceptionCounts.Add( dailySummary.ExceptionCount );
                exceptionCountsPerDay.UniqueExceptionTypeCounts.Add( dailySummary.ExceptionTypeCount );
            }

            return exceptionCountsPerDay.DateLabels.Any()
                ? exceptionCountsPerDay
                : null;
        }

        #endregion Private Methods

        #region Supporting Classes

        /// <summary>
        /// A POCO to represent the SQL projection of one group of exception logs.
        /// </summary>
        private class ExceptionLogGroupInfo
        {
            /// <inheritdoc cref="ExceptionLog.ExceptionGroupHash"/>
            public byte[] ExceptionGroupHash { get; set; }

            /// <summary>
            /// Gets or sets the identifier of the most recently logged <see cref="ExceptionLog"/> in the group.
            /// </summary>
            public int LatestExceptionId { get; set; }

            /// <summary>
            /// Gets or sets the most recent datetime for <see cref="ExceptionLog"/> entries in the group.
            /// </summary>
            public DateTime? LastExceptionDate { get; set; }

            /// <summary>
            /// Gets or sets the total count of <see cref="ExceptionLog"/> entries in the group.
            /// </summary>
            public int TotalCount { get; set; }

            /// <summary>
            /// Gets or sets the count of <see cref="ExceptionLog"/> entries in the group within the summary date range.
            /// </summary>
            public int SubsetCount { get; set; }
        }

        /// <summary>
        /// A POCO to represent the text to display for one group of exception logs.
        /// </summary>
        private class ExceptionLogDisplayInfo
        {
            /// <inheritdoc cref="ExceptionLog.ExceptionType"/>
            public string ExceptionType { get; set; }

            /// <summary>
            /// Gets or sets the description to display, cut to the part that every <see cref="ExceptionLog"/> in the group shares.
            /// </summary>
            public string Description { get; set; }
        }

        /// <summary>
        /// A POCO to represent an exception log summary row.
        /// </summary>
        private class ExceptionLogSummary
        {
            /// <summary>
            /// Gets or sets the hashed identifier key for the <see cref="ExceptionLog"/>.
            /// </summary>
            public string IdKey { get; set; }

            /// <summary>
            /// Gets or sets the most recent datetime for <see cref="ExceptionLog"/> entries of this type.
            /// </summary>
            public DateTime? LastExceptionDate { get; set; }

            /// <inheritdoc cref="ExceptionLog.ExceptionType"/>
            public string ExceptionTypeName { get; set; }

            /// <inheritdoc cref="ExceptionLog.Description"/>
            public string Description { get; set; }

            /// <summary>
            /// Gets or sets the total count of <see cref="ExceptionLog>"/> entries of this type.
            /// </summary>
            public int TotalCount { get; set; }

            /// <summary>
            /// Gets or sets the count of <see cref="ExceptionLog"/> entries of this type within the summary date range.
            /// </summary>
            public int SubsetCount { get; set; }
        }

        #endregion Supporting Classes
    }
}
