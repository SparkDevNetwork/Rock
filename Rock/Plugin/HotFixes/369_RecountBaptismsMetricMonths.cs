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

namespace Rock.Plugin.HotFixes
{
    /// <summary>
    /// Updates the built in Baptisms metric to recount the last 12 full months on
    /// each run, so baptisms entered late are added to the month they happened in.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 369, "20.1" )]
    public class RecountBaptismsMetricMonths : Migration
    {
        #region Constants

        /// <summary>
        /// The Guid of the built in Baptisms metric.
        /// </summary>
        private const string BaptismsMetricGuid = "8B63D9D5-A82D-49D4-9AED-2EDBCF60FDEE";

        /// <summary>
        /// The Baptisms metric SQL as set by plugin migration 339 (FixBaptismsMetricDateRange),
        /// which counts only the previous full month.
        /// </summary>
        private const string PreviousSourceSql = @"DECLARE @ENDDATE DATETIME = DATEADD(mm, DATEDIFF(mm, 0, dbo.RockGetDate()), 0);
DECLARE @STARTDATE DATETIME = DATEADD(mm, -1, @ENDDATE);
DECLARE @BaptismDateAttributeId INT = (SELECT Id FROM dbo.[Attribute] WHERE [Guid] = 'D42763FA-28E9-4A55-A25A-48998D7D7FEF')

SELECT COUNT(*) as Baptisms, p.PrimaryCampusId FROM Person p
JOIN dbo.[AttributeValue] av
ON p.[Id] = av.[EntityId]
WHERE av.[AttributeId] = @BaptismDateAttributeId
AND CONVERT(date, av.[ValueAsDateTime]) >= @STARTDATE
AND CONVERT(date, av.[ValueAsDateTime]) < @ENDDATE
GROUP BY ALL p.[PrimaryCampusId]";

        /// <summary>
        /// The new Baptisms metric SQL. It returns one row per month and campus for the
        /// last 12 full months, each with the date and time of the value it replaces.
        /// </summary>
        private const string RecountSourceSql = @"DECLARE @MonthsToCount INT = 12;
DECLARE @CurrentMonth DATETIME = DATEADD(mm, DATEDIFF(mm, 0, dbo.RockGetDate()), 0);
DECLARE @MetricId INT = (SELECT [Id] FROM [Metric] WHERE [Guid] = '8B63D9D5-A82D-49D4-9AED-2EDBCF60FDEE');
DECLARE @BaptismDateAttributeId INT = (SELECT [Id] FROM [Attribute] WHERE [Guid] = 'D42763FA-28E9-4A55-A25A-48998D7D7FEF');

-- The last full months, newest first. The value for a month is dated in the month after it.
WITH [Month] AS (
    SELECT DATEADD(mm, -1, @CurrentMonth) AS [StartDate], @CurrentMonth AS [EndDate], 1 AS [Number]
    UNION ALL
    SELECT DATEADD(mm, -1, [StartDate]), [StartDate], [Number] + 1
    FROM [Month]
    WHERE [Number] < @MonthsToCount
),
[Baptism] AS (
    SELECT [p].[PrimaryCampusId], CONVERT(date, [av].[ValueAsDateTime]) AS [BaptismDate]
    FROM [Person] AS [p]
    INNER JOIN [AttributeValue] AS [av] ON [av].[EntityId] = [p].[Id]
    WHERE [av].[AttributeId] = @BaptismDateAttributeId
),
-- The date and time already saved for each month and campus.
[SavedValue] AS (
    SELECT [m].[StartDate], [m].[EndDate], [mvp].[EntityId] AS [CampusId], MIN([mv].[MetricValueDateTime]) AS [MetricValueDateTime]
    FROM [Month] AS [m]
    INNER JOIN [MetricValue] AS [mv] ON [mv].[MetricId] = @MetricId
        AND [mv].[MetricValueType] = 0
        AND [mv].[MetricValueDateTime] >= [m].[EndDate]
        AND [mv].[MetricValueDateTime] < DATEADD(mm, 1, [m].[EndDate])
    INNER JOIN [MetricValuePartition] AS [mvp] ON [mvp].[MetricValueId] = [mv].[Id]
    GROUP BY [m].[StartDate], [m].[EndDate], [mvp].[EntityId]
),
-- Every campus with baptisms, plus any campus already saved for the month so an old count can go back to 0.
[CampusMonth] AS (
    SELECT [m].[StartDate], [m].[EndDate], [b].[PrimaryCampusId] AS [CampusId]
    FROM [Month] AS [m]
    CROSS JOIN ( SELECT DISTINCT [PrimaryCampusId] FROM [Baptism] ) AS [b]
    UNION
    SELECT [StartDate], [EndDate], [CampusId]
    FROM [SavedValue]
),
-- Reuse the saved date and time so the value is replaced, not duplicated.
[DatedCampusMonth] AS (
    SELECT [cm].[StartDate], [cm].[EndDate], [cm].[CampusId],
        COALESCE( [sv].[MetricValueDateTime], MIN([sv].[MetricValueDateTime]) OVER ( PARTITION BY [cm].[EndDate] ), DATEADD(hh, 4, [cm].[EndDate]) ) AS [MetricValueDateTime]
    FROM [CampusMonth] AS [cm]
    LEFT JOIN [SavedValue] AS [sv] ON [sv].[EndDate] = [cm].[EndDate]
        AND ISNULL([sv].[CampusId], 0) = ISNULL([cm].[CampusId], 0)
)
SELECT COUNT([b].[BaptismDate]) AS [Baptisms], [dcm].[MetricValueDateTime], [dcm].[CampusId]
FROM [DatedCampusMonth] AS [dcm]
LEFT JOIN [Baptism] AS [b] ON [b].[BaptismDate] >= [dcm].[StartDate]
    AND [b].[BaptismDate] < [dcm].[EndDate]
    AND ISNULL([b].[PrimaryCampusId], 0) = ISNULL([dcm].[CampusId], 0)
GROUP BY [dcm].[MetricValueDateTime], [dcm].[CampusId]";

        /// <summary>
        /// The Baptisms metric description as shipped.
        /// </summary>
        private const string ShippedDescription = @"This metric uses the system/core ""BaptismDate"" attribute and values to get a total number of people who were baptized within the given month per campus.";

        /// <summary>
        /// The corrected Baptisms metric description.
        /// </summary>
        private const string NewDescription = @"This metric uses the system/core ""BaptismDate"" attribute and values to get a total number of people who were baptized within the previous month per campus. Each run also recounts the last 12 months to include baptisms that were entered late.";

        #endregion Constants

        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/29/2026 - MSE

                Migration 339 made the Baptisms metric count the previous full month, but
                each month was counted only once, on the 1st. A baptism entered after that
                run was never added to its month.

                The SQL now returns a MetricValueDateTime column, so MetricService.CalculateMetric
                replaces the saved values that have the same date, time and campus. It only
                matches an exact date and time, so the SQL reuses the one already saved for the
                month and campus. That is per campus because editing one value can change its
                time. With none saved it uses another campus's time for that month, then 4 AM on
                the 1st, when the Monthly Metric Schedule runs.

                A value edited by hand in the last 12 months is replaced by the recount.

                The SQL is replaced only while it still matches the shipped text, and the
                description only along with it, so a customized metric is left alone. Whitespace is ignored in
                the SQL match because the stored text can have CRLF or LF line endings.
                Running it again does nothing because the text no longer matches.

                Reason: Baptisms entered after the monthly run were never counted.
            */
            var previousSql = PreviousSourceSql.Replace( "'", "''" );
            var recountSql = RecountSourceSql.Replace( "'", "''" );

            Sql( $@"
DECLARE @PreviousSql NVARCHAR(MAX) = N'{previousSql}';
DECLARE @RecountSql NVARCHAR(MAX) = N'{recountSql}';

UPDATE [Metric]
SET [Description] = N'{NewDescription}'
WHERE [Guid] = '{BaptismsMetricGuid}'
    AND [Description] = N'{ShippedDescription}'
    AND REPLACE( REPLACE( REPLACE( REPLACE( [SourceSql], CHAR(13), '' ), CHAR(10), '' ), CHAR(9), '' ), ' ', '' )
        = REPLACE( REPLACE( REPLACE( REPLACE( @PreviousSql, CHAR(13), '' ), CHAR(10), '' ), CHAR(9), '' ), ' ', '' );

UPDATE [Metric]
SET [SourceSql] = @RecountSql
WHERE [Guid] = '{BaptismsMetricGuid}'
    AND REPLACE( REPLACE( REPLACE( REPLACE( [SourceSql], CHAR(13), '' ), CHAR(10), '' ), CHAR(9), '' ), ' ', '' )
        = REPLACE( REPLACE( REPLACE( REPLACE( @PreviousSql, CHAR(13), '' ), CHAR(10), '' ), CHAR(9), '' ), ' ', '' );" );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            // Down migrations are not yet supported in plug-in migrations.
        }
    }
}
