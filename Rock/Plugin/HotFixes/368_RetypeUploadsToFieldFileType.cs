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
    /// Moves files that File, Image, Audio File, Video File and Background Check fields saved
    /// with the Default file type to the secured file type set in the field's settings.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 368, "17.14" )]
    public class RetypeUploadsToFieldFileType : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/17/2026 - MSE

                Files uploaded through File, Image, Audio File, Video File and Background Check
                fields could be saved with the Default file type instead of the File Type set on
                the field. This moves a file to the field's file type only when ALL of these hold:
                  1. It is on the Default type and that type does not require view security.
                  2. It is not temporary.
                  3. A value of a File, Image, Audio File, Video File or Background Check attribute
                     holds it (a Background Check value is "<guid>" or "<provider id>,<guid>"), and
                     every such attribute holding it names the same other file type that requires
                     view security.
                  4. No other attribute value holds it: no other attribute's value is its Guid,
                     no other Background Check or Binary File value names it, and no attribute's
                     default value is (or ends with) its Guid. A file shared with another field is
                     left alone.
                  5. No foreign key column anywhere points at it (person photos, communication
                     attachments, documents, background check records, etc.).
                Free text that links a file (HTML, Lava) is not searched. Storage is not moved:
                the file keeps its own storage provider and path, so it stays readable.

                Cost: the first query ends the migration only when no attribute names a secured
                type. Core ships Background Check attributes on the secured Background Check type
                (the person Background Check Document and the workflow Report), so the full steps
                run on almost every site. The attribute value lookups seek on the AttributeId and
                ValueChecksum indexes, and the update runs in batches of 1000 rows so no single
                statement escalates to a table lock on BinaryFile.

                Safe to run twice: a second run finds no file that meets 1 to 5. The PluginMigration
                check also skips a copy of this code (a rollup or a converted migration) on a
                database where this HotFix already ran, so a file an admin later moved back to
                Unsecured stays where they put it.

                Reason: Uploaded files should use the File Type set on their field.

                12/21/2026 - JPH

                The steps run in the PostV1714RetypeUploadsToFieldFileType run once job, with a
                long command timeout. In the migration they could pass the 30 second plugin
                migration timeout on a slow database, which rolled the HotFix back at startup.
            */
            var securedAttributeCount = SqlScalar( @"
SET NOCOUNT ON;

DECLARE @HasRun BIT = 0;

IF OBJECT_ID( N'[dbo].[PluginMigration]', N'U' ) IS NOT NULL
BEGIN
    IF EXISTS ( SELECT 1 FROM [PluginMigration] WHERE [PluginAssemblyName] = 'Rock' AND [MigrationNumber] = 368 )
    BEGIN
        SET @HasRun = 1;
    END
END

IF @HasRun = 1
    OR NOT EXISTS ( SELECT 1 FROM [BinaryFileType] WHERE [Guid] = 'C1142570-8CD6-4A20-83B1-ACB47C1CD377' AND [RequiresViewSecurity] = 0 )
BEGIN
    SELECT 0;
END
ELSE
BEGIN
    -- File, Image, Audio File, Video File and Background Check attributes set to a file type
    -- that requires view security.
    SELECT COUNT(*)
    FROM [Attribute] AS [a]
    INNER JOIN [FieldType] AS [ft] ON [ft].[Id] = [a].[FieldTypeId]
    INNER JOIN [AttributeQualifier] AS [aq] ON [aq].[AttributeId] = [a].[Id] AND [aq].[Key] = 'binaryFileType'
    INNER JOIN [BinaryFileType] AS [bft] ON [bft].[Guid] = TRY_CAST( CASE WHEN LEN( [aq].[Value] ) = 36 THEN [aq].[Value] END AS UNIQUEIDENTIFIER )
    WHERE [ft].[Guid] IN (
            '6F9E2DD0-E39E-4602-ADF9-EB710A75304A' -- File
            , '97F8157D-A8C8-4AB3-96A2-9CB2A9049E6D' -- Image
            , '9772CB1F-3BC4-432E-80DD-D635CDB2DA32' -- Audio File
            , 'F1F5B59D-F086-4627-A94A-DFA7E67950F3' -- Video File
            , 'D05B3808-803A-4531-9680-DD4AAB8ADF1A' -- Background Check
        )
        AND [bft].[RequiresViewSecurity] = 1
        AND [bft].[Guid] <> 'C1142570-8CD6-4A20-83B1-ACB47C1CD377';
END" ).ToStringSafe().AsInteger();

            if ( securedAttributeCount == 0 )
            {
                return;
            }

            RockMigrationHelper.AddPostUpdateServiceJob(
                name: "Rock Update Helper v17.14 - Retype Uploads To Field File Type",
                description: "This job will move files that File, Image, Audio File, Video File and Background Check fields saved with the Default file type to the secured file type set on the field.",
                jobType: "Rock.Jobs.PostV1714RetypeUploadsToFieldFileType",
                cronExpression: "0 0 2 1/1 * ? *",
                guid: Rock.SystemGuid.ServiceJob.DATA_MIGRATIONS_1714_RETYPE_UPLOADS_TO_FIELD_FILE_TYPE );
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
