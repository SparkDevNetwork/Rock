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
    /// Drops the statistics SQL Server auto-created on the Communication message columns, which
    /// made the Database Maintenance job's statistics update time out.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 365, "20.1" )]
    public class DropCommunicationMessageAutoStatistics : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/11/2026 - ZK

                The Communication List block's Content filter used a LIKE on each message column,
                which made SQL Server auto-create a statistic on each of these nvarchar(max) columns.
                Updating those statistics can take a very long time on large databases. The block no
                longer causes them to be created, so drop any that already exist. Only auto-created
                statistics are dropped; statistics someone created on purpose are left alone.

                Reason: Remove the statistics that made Database Maintenance time out. (Issue #7149)
            */
            Sql( @"
DECLARE @Statement NVARCHAR(MAX) = N'';

SELECT @Statement = @Statement + N'DROP STATISTICS [dbo].[Communication].' + QUOTENAME( [s].[name] ) + N';'
FROM [sys].[stats] AS [s]
INNER JOIN [sys].[stats_columns] AS [sc]
    ON [sc].[object_id] = [s].[object_id]
    AND [sc].[stats_id] = [s].[stats_id]
INNER JOIN [sys].[columns] AS [c]
    ON [c].[object_id] = [sc].[object_id]
    AND [c].[column_id] = [sc].[column_id]
WHERE [s].[object_id] = OBJECT_ID( N'[dbo].[Communication]' )
    AND [s].[auto_created] = 1
    AND [c].[name] IN ( N'Message', N'SMSMessage', N'PushMessage' );

IF @Statement <> N''
BEGIN
    EXEC sp_executesql @Statement;
END;" );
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
