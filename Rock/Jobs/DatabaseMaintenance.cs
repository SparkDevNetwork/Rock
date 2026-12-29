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
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Web;

using Microsoft.Extensions.Logging;

using Rock.Attribute;
using Rock.Communication;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Configuration;
using Rock.Logging;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Jobs
{
    /// <summary>
    /// Job to run quick SQL queries on a schedule
    /// </summary>
    [DisplayName( "Database Maintenance" )]
    [Description( "Performs routine SQL Server database maintenance." )]

    #region Job Attributes

    [BooleanField(
        "Run Integrity Check",
        Key = AttributeKey.RunIntegrityCheck,
        Description ="Determines if an integrity check should be performed. (Integrity checks are never run on Azure SQL databases, because Azure manages its own data integrity.)",
        DefaultBooleanValue = true,
        Order = 0 )]

    [BooleanField(
        "Run Index Rebuild",
        Key = AttributeKey.RunIndexRebuild,
        Description = "Determines if indexes should be rebuilt.",
        DefaultBooleanValue = true,
        Order = 1 )]

    [BooleanField(
        "Run Statistics Update",
        Key = AttributeKey.RunStatisticsUpdate,
        Description = "Determines if the statistics should be updated.",
        DefaultBooleanValue = true,
        Order = 2 )]

    [TextField(
        "Alert Email",
        Key = AttributeKey.AlertEmail,
        Description = "Email address to send alerts to errors occur (multiple address delimited with comma).",
        IsRequired = true,
        Order = 3 )]

    [IntegerField(
        "Command Timeout",
        Key = AttributeKey.CommandTimeout,
        Description = "Maximum amount of time (in seconds) to wait for each step to complete.",
        IsRequired = false,
        DefaultIntegerValue = 900,
        Category = "Advanced",
        Order = 4 )]

    [IntegerField(
        "Minimum Index Page Count",
        Key = AttributeKey.MinimumIndexPageCount,
        Description = "The minimum size in pages that an index must be before it's considered for being re-built. Default value is 100.",
        IsRequired = false,
        DefaultIntegerValue = 100,
        Category = "Advanced",
        Order = 5 )]

    [IntegerField(
        "Minimum Fragmentation Percentage",
        Key = AttributeKey.MinimumFragmentationPercentage,
        Description = "The minimum fragmentation percentage for an index to be considered for re-indexing. If the fragmentation is below is amount nothing will be done. Default value is 10%.",
        IsRequired = false,
        DefaultIntegerValue = 10,
        Category = "Advanced",
        Order = 6 )]

    [IntegerField(
        "Rebuild Threshold Percentage",
        Key = AttributeKey.RebuildThresholdPercentage,
        Description = "The threshold percentage where a REBUILD will be completed instead of a REORGANIZE. Default value is 30%.",
        IsRequired = false,
        DefaultIntegerValue = 30,
        Category = "Advanced",
        Order = 7 )]

    [BooleanField(
        "Use ONLINE Index Rebuild",
        Key = AttributeKey.UseOnlineIndexRebuild,
        Description = "Use the ONLINE option when rebuilding indexes. NOTE: This is only supported on SQL Enterprise and Azure SQL Database.",
        DefaultBooleanValue = false,
        Category = "Advanced",
        Order = 8 )]

    #endregion

    [RockLoggingCategory]
    public class DatabaseMaintenance : RockJob
    {
        #region Keys

        /// <summary>
        /// Keys to use for job Attributes.
        /// </summary>
        private static class AttributeKey
        {
            public const string RunIntegrityCheck = "RunIntegrityCheck";
            public const string RunIndexRebuild = "RunIndexRebuild";
            public const string RunStatisticsUpdate = "RunStatisticsUpdate";
            public const string AlertEmail = "AlertEmail";
            public const string CommandTimeout = "CommandTimeout";
            public const string MinimumIndexPageCount = "MinimumIndexPageCount";
            public const string MinimumFragmentationPercentage = "MinimumFragmentationPercentage";
            public const string RebuildThresholdPercentage = "RebuildThresholdPercentage";
            public const string UseOnlineIndexRebuild = "UseOnlineIndexRebuild";
        }

        #endregion

        private readonly IDatabaseConfiguration _databaseConfiguration;

        /// <summary> 
        /// Empty constructor for job initialization
        /// <para>
        /// Jobs require a public empty constructor so that the
        /// scheduler can instantiate the class whenever it needs.
        /// </para>
        /// </summary>
        public DatabaseMaintenance()
        {
            _databaseConfiguration = RockApp.Current.GetDatabaseConfiguration();
        }

        private List<DatabaseMaintenanceTaskResult> _databaseMaintenanceTaskResults = new List<DatabaseMaintenanceTaskResult>();

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Checks database integrity, rebuilds indexes, and updates statistics. It puts a heavy load on the database, so run it off hours. If the integrity check fails, it emails an alert and skips the later steps.

                Settings:
                - RunIntegrityCheck: True or False.
                - RunIndexRebuild: True or False.
                - RunStatisticsUpdate: True or False.
                - AlertEmail: email addresses separated by commas. They get the alert when the integrity check fails.
                - CommandTimeout: seconds each step may run. 0 means no limit. Blank uses 900.
                - MinimumIndexPageCount: indexes with this many pages or fewer are skipped.
                - MinimumFragmentationPercentage: a whole number from 0 to 100. Indexes with less fragmentation are skipped.
                - RebuildThresholdPercentage: a whole number from 0 to 100. At or above this an index is rebuilt, and below it the index is reorganized.
                - UseOnlineIndexRebuild: True or False. True has an effect only on SQL Server Enterprise or Azure SQL.

                Example settings:
                [
                    { "key": "RunIntegrityCheck", "value": "True" },
                    { "key": "RunIndexRebuild", "value": "True" },
                    { "key": "RunStatisticsUpdate", "value": "True" },
                    { "key": "AlertEmail", "value": "admin@example.com" },
                    { "key": "CommandTimeout", "value": "900" },
                    { "key": "MinimumIndexPageCount", "value": "100" },
                    { "key": "MinimumFragmentationPercentage", "value": "10" },
                    { "key": "RebuildThresholdPercentage", "value": "30" },
                    { "key": "UseOnlineIndexRebuild", "value": "False" }
                ]
                """;
        }

        /// <inheritdoc cref="RockJob.Execute()"/>
        public override void Execute()
        {
            // get job parms
            bool runIntegrityCheck = this.GetAttributeValue( "RunIntegrityCheck" ).AsBoolean();
            bool runIndexRebuild = this.GetAttributeValue( "RunIndexRebuild" ).AsBoolean();
            bool runStatisticsUpdate = this.GetAttributeValue( "RunStatisticsUpdate" ).AsBoolean();

            int commandTimeout = GetAttributeValue( "CommandTimeout" ).AsInteger();
            bool integrityCheckPassed = false;
            bool integrityCheckIgnored = false;

            /*
             * DJL 2020-04-08
             * For Microsoft Azure, disable the Integrity Check and Statistics Update tasks.
             * Refer: https://azure.microsoft.com/en-us/blog/data-integrity-in-azure-sql-database/
             */
            if ( _databaseConfiguration.Platform == DatabasePlatform.AzureSql )
            {
                runIntegrityCheck = false;

                /* 10/25/2021 - Shaun Cummings
                 * 
                 * The original change to make this job compliant with AzureSql best practices disabled both
                 * the integrity check and the update statistics tasks in this job (by setting
                 * "runStatisticsUpdate = false" in this code block).  Further review has failed to locate 
                 * the rationale for that decision and testing UPDATE STATISTICS on AzureSql databases 
                 * indicates that the command functions as expected in an AzureSql environment.
                 * 
                 * Large Rock instances were noticed to have issues with out of date indexes causing smiple
                 * queries to take an excessive amount of time to complete (in particular, updates to group
                 * location schedules could cause the UpdateGroupLocationHistorical() portion of the Process
                 * Group History job to timeout as the query processing time increased by two orders of
                 * magnitude).
                 * 
                 * Reason:  UPDATE STATISTICS should still be run on AzureSql instances to maintain proper
                 * index performance.
                 * 
                 * */
            }

            // run integrity check
            if ( runIntegrityCheck )
            {
                try
                {
                    string alertEmail = GetAttributeValue( "AlertEmail" );
                    this.UpdateLastStatusMessage( $"Integrity Check..." );
                    integrityCheckPassed = IntegrityCheck( commandTimeout, alertEmail );
                }
                catch ( Exception ex )
                {
#if REVIEW_NETFRAMEWORK
                    ExceptionLogService.LogException( ex, HttpContext.Current );
#else
                    ExceptionLogService.LogException( ex );
#endif
                    throw;
                }
            }
            else
            {
                integrityCheckIgnored = true;
            }

            if ( integrityCheckPassed || integrityCheckIgnored )
            {
                // rebuild fragmented indexes
                if ( runIndexRebuild )
                {
                    try
                    {
                        this.UpdateLastStatusMessage( $"Rebuild Indexes..." );
                        RebuildFragmentedIndexes( commandTimeout );
                    }
                    catch ( Exception ex )
                    {
#if REVIEW_NETFRAMEWORK
                        ExceptionLogService.LogException( ex, HttpContext.Current );
#else
                        ExceptionLogService.LogException( ex );
#endif
                        throw;
                    }
                }

                // update statistics
                if ( runStatisticsUpdate )
                {
                    try
                    {
                        this.UpdateLastStatusMessage( $"Update Statistics..." );
                        UpdateStatistics( commandTimeout );
                    }
                    catch ( Exception ex )
                    {
#if REVIEW_NETFRAMEWORK
                        ExceptionLogService.LogException( ex, HttpContext.Current );
#else
                        ExceptionLogService.LogException( ex );
#endif
                        throw;
                    }
                }
            }

            StringBuilder jobSummaryBuilder = new StringBuilder();
            jobSummaryBuilder.AppendLine( "Summary:" );
            jobSummaryBuilder.AppendLine( string.Empty );
            foreach ( var databaseMaintenanceTaskResult in _databaseMaintenanceTaskResults )
            {
                jobSummaryBuilder.AppendLine( GetFormattedResult( databaseMaintenanceTaskResult ) );
            }

            if ( _databaseMaintenanceTaskResults.Any( a => a.HasException ) )
            {
                jobSummaryBuilder.AppendLine( "\n<i class='ti ti-circle-filled text-warning'></i> Some jobs have errors." );
            }

            this.Result = jobSummaryBuilder.ToString();

            var databaseMaintenanceExceptions = _databaseMaintenanceTaskResults.Where( a => a.HasException ).Select( a => a.Exception ).ToList();

            if ( databaseMaintenanceExceptions.Any() )
            {
                var exceptionList = new AggregateException( "One or more exceptions occurred in Database Maintenance.", databaseMaintenanceExceptions );
                throw new RockJobWarningException( "Database Maintenance completed with warnings", exceptionList );
            }
        }

        /// <summary>
        /// Get a job tasl result as a formatted string
        /// </summary>
        /// <param name="result"></param>
        /// <returns></returns>
        private string GetFormattedResult( DatabaseMaintenanceTaskResult result )
        {
            if ( result.HasException )
            {
                // Show why the task failed. The job reports failures as a warning, which is
                // not written to the Exception Log, so the status is where to find them.
                var errorMessageHtml = result.ErrorMessageHtml ?? result.Exception.Message.EncodeHtml();
                return $"<i class='ti ti-circle-filled text-danger'></i> { result.Title}: {errorMessageHtml}";
            }
            else
            {
                var icon = "<i class='ti ti-circle-filled text-success'></i>";
                return $"{icon} {result.Title} ({result.Elapsed.TotalMilliseconds:N0}ms)";
            }
        }

        /// <summary>
        /// Checks the integrity of the database
        /// </summary>
        /// <param name="commandTimeout">The command timeout.</param>
        /// <param name="alertEmail">The alert email.</param>
        /// <returns></returns>
        private bool IntegrityCheck( int commandTimeout, string alertEmail)
        {
#if REVIEW_NETFRAMEWORK
            string databaseName = RockApp.Current.CreateRockContext().Database.Connection.Database;
#else
            var databaseName = RelationalDatabaseFacadeExtensions.GetDbConnection( RockApp.Current.CreateRockContext().Database ).Database;
#endif
            string integrityQuery = $"DBCC CHECKDB('{ databaseName }',NOINDEX) WITH PHYSICAL_ONLY, NO_INFOMSGS";
            bool checkPassed = true;

            Stopwatch stopwatch = Stopwatch.StartNew();

            // DBCC CHECKDB will return a count of how many issues there were
            int integrityErrorCount = DbService.ExecuteCommand( integrityQuery, System.Data.CommandType.Text, null, commandTimeout );
            stopwatch.Stop();

            var databaseMaintenanceTaskResult = new DatabaseMaintenanceTaskResult
            {
                Title = "Integrity Check",
                Elapsed = stopwatch.Elapsed
            };

            _databaseMaintenanceTaskResults.Add( databaseMaintenanceTaskResult );

            if ( integrityErrorCount > 0 )
            {
                // oh no...
                checkPassed = false;
                string errorMessage = $"Some errors were reported when running a database integrity check on your Rock database. We'd recommend running the command below under 'Admin Tools > Power Tools > SQL Command' to get further details. <p>DBCC CHECKDB ('{ databaseName }') WITH NO_INFOMSGS, ALL_ERRORMSGS</p>";

                var mergeFields = Lava.LavaHelper.GetCommonMergeFields( null, null );
                mergeFields.Add( "ErrorMessage", errorMessage );
                mergeFields.Add( "Errors", integrityErrorCount );

                databaseMaintenanceTaskResult.Exception = new Exception( errorMessage );

                // The message already holds the HTML we want in the status (the email uses it too).
                databaseMaintenanceTaskResult.ErrorMessageHtml = $"{integrityErrorCount:N0} {"error".PluralizeIf( integrityErrorCount != 1 )} found. {errorMessage}";

                if ( alertEmail.IsNotNullOrWhiteSpace() )
                {
                    var globalAttributes = GlobalAttributesCache.Get();
                    string emailHeader = globalAttributes.GetValue( "EmailHeader" );
                    string emailFooter = globalAttributes.GetValue( "EmailFooter" );
                    string messageBody = $"{emailHeader} {errorMessage} <p><small>This message was generated from the Rock Database Maintenance Job</small></p>{emailFooter}";

                    var emailMessage = new RockEmailMessage();
                    var alertEmailList = alertEmail.Split( ',' ).ToList();
                    var recipients = alertEmailList.Select( a => RockEmailMessageRecipient.CreateAnonymous( a, mergeFields ) ).ToList();
                    emailMessage.Subject = "Rock: Database Integrity Check Error";
                    emailMessage.Message = messageBody;
                    emailMessage.Send();
                }
            }

            return checkPassed;
        }

        /// <summary>
        /// Rebuilds the fragmented indexes.
        /// </summary>
        /// <param name="commandTimeoutSeconds">The command timeout seconds.</param>
        private void RebuildFragmentedIndexes( int commandTimeoutSeconds )
        {
            int minimumIndexPageCount = GetAttributeValue( "MinimumIndexPageCount" ).AsInteger();
            int minimumFragmentationPercentage = GetAttributeValue( "MinimumFragmentationPercentage" ).AsInteger();
            int rebuildThresholdPercentage = GetAttributeValue( "RebuildThresholdPercentage" ).AsInteger();
            bool useONLINEIndexRebuild = GetAttributeValue( AttributeKey.UseOnlineIndexRebuild ).AsBoolean();

            if ( useONLINEIndexRebuild
                 && !( _databaseConfiguration.Platform == DatabasePlatform.AzureSql
                       || _databaseConfiguration.Edition.Contains( "Enterprise" ) ) )
            {
                // Online index rebuild is only available for Azure SQL or SQL Enterprise.
                Logger.LogInformation( "Online Index Rebuild option is selected but not available for the current database platform." );

                useONLINEIndexRebuild = false;
            }

            Dictionary<string, object> parms = new Dictionary<string, object>();
            parms.Add( "@PageCountLimit", minimumIndexPageCount );
            parms.Add( "@MinFragmentation", minimumFragmentationPercentage );
            parms.Add( "@MinFragmentationRebuild", rebuildThresholdPercentage );
            parms.Add( "@UseONLINEIndexRebuild", useONLINEIndexRebuild );

            var qry = @"
SELECT 
				dbschemas.[name] as [Schema], 
				dbtables.[name] as [Table], 
				dbindexes.[name] as [Index],
				dbindexes.[type_desc] as [IndexType],
				CONVERT(INT, indexstats.avg_fragmentation_in_percent) as [FragmentationPercent] ,
				indexstats.page_count as [PageCount]
			FROM 
				sys.dm_db_index_physical_stats (DB_ID(), NULL, NULL, NULL, NULL) AS indexstats
				INNER JOIN sys.tables dbtables on dbtables.[object_id] = indexstats.[object_id]
				INNER JOIN sys.schemas dbschemas on dbtables.[schema_id] = dbschemas.[schema_id]
				INNER JOIN sys.indexes AS dbindexes ON dbindexes.[object_id] = indexstats.[object_id]
				AND indexstats.index_id = dbindexes.index_id
			WHERE 
				indexstats.database_id = DB_ID()
                AND dbindexes.[name] IS NOT NULL
				AND indexstats.page_count > @PageCountLimit
				AND indexstats.avg_fragmentation_in_percent > @MinFragmentation
";

            var dataTable = DbService.GetDataTable( qry, System.Data.CommandType.Text, parms, commandTimeoutSeconds );

            var rebuildFillFactorOption = "FILLFACTOR = 80";

            var indexInfoList = dataTable.Rows.OfType<DataRow>().Select( row => new
            {
                SchemaName = row["Schema"].ToString(),
                TableName = row["Table"].ToString(),
                IndexName = row["Index"].ToString(),
                IndexType = row["IndexType"].ToString(),
                FragmentationPercent = row["FragmentationPercent"].ToString().AsIntegerOrNull()
            } );

            // let C# do the sorting.
            var sortedIndexInfoList = indexInfoList.OrderBy( a => a.TableName ).ThenBy( a => a.IndexName );

            foreach ( var indexInfo in sortedIndexInfoList )
            {
                this.UpdateLastStatusMessage( $"Rebuilding Index [{indexInfo.TableName}].[{indexInfo.IndexName}]" );
                Stopwatch stopwatch = Stopwatch.StartNew();

                DatabaseMaintenanceTaskResult databaseMaintenanceTaskResult = new DatabaseMaintenanceTaskResult
                {
                    Title = $"Rebuild [{indexInfo.TableName}].[{indexInfo.IndexName}]"
                };

                _databaseMaintenanceTaskResults.Add( databaseMaintenanceTaskResult );

                var rebuildSQL = $"ALTER INDEX [{indexInfo.IndexName}] ON [{indexInfo.SchemaName}].[{indexInfo.TableName}]";
                if ( indexInfo.FragmentationPercent > minimumFragmentationPercentage )
                {
                    var commandOption = rebuildFillFactorOption;
                    if ( useONLINEIndexRebuild && ( indexInfo.IndexType != "SPATIAL" && indexInfo.IndexType != "XML" ) )
                    {
                        commandOption = commandOption + $", ONLINE = ON";
                    }

                    rebuildSQL += $" REBUILD WITH ({commandOption})";
                }
                else
                {
                    rebuildSQL += $" REORGANIZE";
                }

                try
                {
                    DbService.ExecuteCommand( rebuildSQL, System.Data.CommandType.Text, null, commandTimeoutSeconds );
                }
                catch ( Exception ex )
                {
                    stopwatch.Stop();

                    ExceptionLogService.LogException( new Exception( $"Error rebuilding index [{indexInfo.TableName}].[{indexInfo.IndexName}] with Command: {rebuildSQL}. Elapsed time: {stopwatch.Elapsed}", ex ) );
                    databaseMaintenanceTaskResult.Exception = ex;
                }
                finally
                {
                    stopwatch.Stop();
                    databaseMaintenanceTaskResult.Elapsed = stopwatch.Elapsed;
                }
            }
        }

        /// <summary>
        /// Updates the statistics.
        /// </summary>
        /// <param name="commandTimeout">The command timeout.</param>
        private void UpdateStatistics( int commandTimeout )
        {
            // NOTE: Can't use sp_MSForEachtable because it isn't supported on AZURE (and it is undocumented)
            // NOTE: Can't use sp_updatestats because it requires membership in the sysadmin fixed server role, or ownership of the database (dbo)

            /*
                12/11/2026 - ZK

                Statistics used to be updated for every table in one SQL batch under a single command
                timeout, so one slow table (such as Communication with very large message columns)
                failed the whole statistics update. Each table now gets its own command and timeout.
                A table that fails is logged and reported, and the rest still get updated.

                Reason: One slow table should not fail the whole statistics update. (Issue #7149)
            */
            var tablesQuery = @"
SELECT [TABLE_NAME]
FROM [INFORMATION_SCHEMA].[TABLES]
WHERE [TABLE_TYPE] = 'BASE TABLE' AND [TABLE_SCHEMA] = 'dbo'
ORDER BY [TABLE_NAME]";

            var stopwatch = Stopwatch.StartNew();
            var dataTable = DbService.GetDataTable( tablesQuery, System.Data.CommandType.Text, null, commandTimeout );
            var tableNames = dataTable.Rows.OfType<DataRow>().Select( row => row["TABLE_NAME"].ToString() ).ToList();
            var failedTableResults = new List<DatabaseMaintenanceTaskResult>();

            foreach ( var tableName in tableNames )
            {
                this.UpdateLastStatusMessage( $"Updating Statistics [{tableName}]" );
                var tableStopwatch = Stopwatch.StartNew();
                var statisticsSql = $"UPDATE STATISTICS [dbo].[{tableName.Replace( "]", "]]" )}]";

                try
                {
                    DbService.ExecuteCommand( statisticsSql, System.Data.CommandType.Text, null, commandTimeout );
                }
                catch ( Exception ex )
                {
                    tableStopwatch.Stop();

                    ExceptionLogService.LogException( new Exception( $"Error updating statistics for [{tableName}]. Elapsed time: {tableStopwatch.Elapsed}", ex ) );
                    failedTableResults.Add( new DatabaseMaintenanceTaskResult
                    {
                        Title = $"Statistics Update [{tableName}]",
                        Elapsed = tableStopwatch.Elapsed,
                        Exception = ex
                    } );
                }
            }

            stopwatch.Stop();

            _databaseMaintenanceTaskResults.Add( new DatabaseMaintenanceTaskResult
            {
                Title = "Statistics Update",
                Elapsed = stopwatch.Elapsed
            } );

            _databaseMaintenanceTaskResults.AddRange( failedTableResults );
        }

        /// <summary>
        /// The result data from a DatabaseMaintenance task
        /// </summary>
        private class DatabaseMaintenanceTaskResult
        {
            /// <summary>
            /// Gets or sets the title.
            /// </summary>
            /// <value>
            /// The title.
            /// </value>
            public string Title { get; set; }

            /// <summary>
            /// Gets or sets the amount of time taken
            /// </summary>
            /// <value>
            /// The time.
            /// </value>
            public TimeSpan Elapsed { get; set; }

            public bool HasException => Exception != null;

            public Exception Exception { get; set; }

            /// <summary>
            /// Gets or sets the HTML to show in the job status when this task fails.
            /// When this is <c>null</c>, the HTML encoded message of <see cref="Exception"/>
            /// is shown instead.
            /// </summary>
            public string ErrorMessageHtml { get; set; }
        }
    }
}
