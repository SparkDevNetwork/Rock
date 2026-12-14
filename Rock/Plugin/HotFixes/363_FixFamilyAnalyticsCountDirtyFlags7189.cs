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

namespace Rock.Plugin.HotFixes
{
    /// <summary>
    /// Updates the [spCrm_FamilyAnalyticsAttendance] and [spCrm_FamilyAnalyticsGiving]
    /// stored procedures so the "Times Checked In" and "Times Given" count sections
    /// compare against the existing ValueAsNumeric instead of ValueAsDateTime, which
    /// is always NULL for a number attribute. Previously every existing count value
    /// was rewritten and flagged dirty on every run, even when the count had not
    /// changed. The date sections now also store their values in the same round-trip
    /// format that Rock's date field type uses. Fix for issue #7189.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 363, "20.1" )]
    public class FixFamilyAnalyticsCountDirtyFlags7189 : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            // Ensure these settings are set as expected so they persist with the stored procedures.
            // But first, read their current values to restore them after the migration.
            var isAnsiNullsOn = Convert.ToBoolean( SqlScalar( "SELECT CASE WHEN SESSIONPROPERTY('ANSI_NULLS') = 1 THEN 1 ELSE 0 END;" ) );
            var isQuotedIdentifierOn = Convert.ToBoolean( SqlScalar( "SELECT CASE WHEN SESSIONPROPERTY('QUOTED_IDENTIFIER') = 1 THEN 1 ELSE 0 END;" ) );

            Sql( "SET ANSI_NULLS ON;" );
            Sql( "SET QUOTED_IDENTIFIER ON;" );

            try
            {
                Sql( HotFixMigrationResource._363_FixFamilyAnalyticsCountDirtyFlags7189_spCrm_FamilyAnalyticsAttendance );
                Sql( HotFixMigrationResource._363_FixFamilyAnalyticsCountDirtyFlags7189_spCrm_FamilyAnalyticsGiving );
            }
            finally
            {
                Sql( $"SET ANSI_NULLS {( isAnsiNullsOn ? "ON" : "OFF" )};" );
                Sql( $"SET QUOTED_IDENTIFIER {( isQuotedIdentifierOn ? "ON" : "OFF" )};" );
            }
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
