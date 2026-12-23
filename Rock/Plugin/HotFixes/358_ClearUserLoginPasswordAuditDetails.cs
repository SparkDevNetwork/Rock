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
    /// Clears the values recorded for the user login Password property in the audit log.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 358, "17.14" )]
    public class ClearUserLoginPasswordAuditDetails : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/04/26 - JMH

                The detail rows are kept and only their values are blanked,
                so the audit history still shows that a password changed.
                Rows that are already blank are skipped, so the statement is safe to run again.

                Reason: Remove recorded password values without losing the change history.
            */
            Sql( @"
UPDATE [ad]
SET [ad].[OriginalValue] = '',
    [ad].[CurrentValue] = ''
FROM [AuditDetail] AS [ad]
INNER JOIN [Audit] AS [a] ON [a].[Id] = [ad].[AuditId]
INNER JOIN [EntityType] AS [et] ON [et].[Id] = [a].[EntityTypeId]
WHERE [et].[Guid] = '0FA592F1-728C-4885-BE38-60ED6C0D834F'
    AND [ad].[Property] = 'Password'
    AND ( ISNULL( [ad].[OriginalValue], '' ) <> '' OR ISNULL( [ad].[CurrentValue], '' ) <> '' );" );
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
