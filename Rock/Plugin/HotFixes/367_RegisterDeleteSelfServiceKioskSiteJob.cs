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
    /// Re-registers the "Rock Update Helper v18.0 - Delete Self-Service Kiosk Site and Blocks" job with the correct
    /// guid, so it runs on installs that still have the Self-Service Kiosk (Preview) site and its deprecated 'Kiosk' blocks.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 367, "20.0" )]
    public class RegisterDeleteSelfServiceKioskSiteJob : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/16/26 - JPH

                v18.0 added this cleanup job, but by mistake it used the guid of an older v15.2 job.

                On a new install, that v15.2 job was still there, so Rock thought the cleanup job already existed and
                never added it. The kiosk blocks stayed in the database even though their files were deleted, so Rock
                logs a missing file exception for each one at startup.

                On an upgraded site, the v15.2 job had already run and removed itself, so the cleanup job was added, but
                with the v15.2 guid. Most of those ran and removed themselves. A few stopped with a warning and are
                still there.

                This first gives any of those leftover jobs the correct guid, so we don't add a second copy. Then it
                adds the job with the correct guid if it isn't there yet. On a site that already ran the cleanup, it
                finds nothing to remove and deletes itself.

                Reason: Remove the kiosk blocks from installs that never got this job.
            */
            Sql( $@"
UPDATE [ServiceJob]
SET [Guid] = '{Rock.SystemGuid.ServiceJob.DATA_MIGRATIONS_180_DELETE_SELFSERVICE_KIOSK_SITE_AND_RELATED}'
WHERE [Guid] = '{Rock.SystemGuid.ServiceJob.DATA_MIGRATIONS_152_REPLACE_WEB_FORMS_BLOCKS_WITH_OBSIDIAN_BLOCKS}'
    AND [Class] = 'Rock.Jobs.PostV18DeleteSelfServiceKioskSiteAndBlocks'
    AND NOT EXISTS (
        SELECT 1
        FROM [ServiceJob]
        WHERE [Guid] = '{Rock.SystemGuid.ServiceJob.DATA_MIGRATIONS_180_DELETE_SELFSERVICE_KIOSK_SITE_AND_RELATED}'
    );" );

            RockMigrationHelper.AddPostUpdateServiceJob(
                name: "Rock Update Helper v18.0 - Delete Self-Service Kiosk Site and Blocks",
                description: "This job will delete the deprecated Self-Service Kiosk (Preview) website, the corresponding 'Kiosk' blocks, and KioskStark theme from the database and file system. See https://www.rockrms.com/tech-bulletin/removal-of-obsoleted-kiosk-blocks for details.",
                jobType: "Rock.Jobs.PostV18DeleteSelfServiceKioskSiteAndBlocks",
                cronExpression: "0 0 8 1 1/1 ? *",
                guid: Rock.SystemGuid.ServiceJob.DATA_MIGRATIONS_180_DELETE_SELFSERVICE_KIOSK_SITE_AND_RELATED );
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
