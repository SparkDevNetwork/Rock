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
                run on almost every site. Each step runs in its own command (plugin migrations use
                the 30 second default timeout per command), the attribute value lookups seek on the
                AttributeId and ValueChecksum indexes, and the update runs in batches of 1000 rows
                so no single statement escalates to a table lock on BinaryFile.

                Safe to run twice: a second run finds no file that meets 1 to 5. The PluginMigration
                check also skips a copy of this code (a rollup or a converted migration) on a
                database where this HotFix already ran, so a file an admin later moved back to
                Unsecured stays where they put it.

                Reason: Uploaded files should use the File Type set on their field.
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

            // Step 1: find the attributes and the Default type files their values hold (rules 1 to 3).
            Sql( @"
SET NOCOUNT ON;

DECLARE @DefaultTypeId INT = ( SELECT [Id] FROM [BinaryFileType] WHERE [Guid] = 'C1142570-8CD6-4A20-83B1-ACB47C1CD377' AND [RequiresViewSecurity] = 0 );

IF OBJECT_ID( N'tempdb..#RetypeUploadAttribute' ) IS NOT NULL
BEGIN
    DROP TABLE [#RetypeUploadAttribute];
END

IF OBJECT_ID( N'tempdb..#RetypeUploadCandidate' ) IS NOT NULL
BEGIN
    DROP TABLE [#RetypeUploadCandidate];
END

CREATE TABLE [#RetypeUploadAttribute] ( [AttributeId] INT NOT NULL PRIMARY KEY, [TargetTypeId] INT NOT NULL, [IsBackgroundCheck] BIT NOT NULL );
CREATE TABLE [#RetypeUploadCandidate] ( [BinaryFileId] INT NOT NULL PRIMARY KEY, [Guid] UNIQUEIDENTIFIER NOT NULL, [TargetTypeId] INT NOT NULL );

IF @DefaultTypeId IS NOT NULL
BEGIN
    INSERT INTO [#RetypeUploadAttribute] ( [AttributeId], [TargetTypeId], [IsBackgroundCheck] )
    SELECT [a].[Id]
        , [bft].[Id]
        , CASE WHEN [ft].[Guid] = 'D05B3808-803A-4531-9680-DD4AAB8ADF1A' THEN 1 ELSE 0 END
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
        AND [bft].[Id] <> @DefaultTypeId;

    -- A value is the file Guid, or for Background Check ""<provider id>,<guid>"".
    -- Values of any other length are skipped before the cast: TRY_CAST raises a
    -- truncation error (not NULL) for a longer string cast to UNIQUEIDENTIFIER.
    INSERT INTO [#RetypeUploadCandidate] ( [BinaryFileId], [Guid], [TargetTypeId] )
    SELECT [bf].[Id], [bf].[Guid], MIN( [ra].[TargetTypeId] )
    FROM [#RetypeUploadAttribute] AS [ra]
    INNER JOIN [AttributeValue] AS [av] ON [av].[AttributeId] = [ra].[AttributeId]
    INNER JOIN [BinaryFile] AS [bf] ON [bf].[Guid] = TRY_CAST(
        CASE
            WHEN LEN( [av].[Value] ) = 36 THEN [av].[Value]
            WHEN [ra].[IsBackgroundCheck] = 1 AND LEN( [av].[Value] ) BETWEEN 38 AND 47 THEN
                CASE
                    WHEN SUBSTRING( [av].[Value], LEN( [av].[Value] ) - 36, 1 ) = ','
                        AND TRY_CAST( LEFT( [av].[Value], LEN( [av].[Value] ) - 37 ) AS INT ) IS NOT NULL
                        THEN RIGHT( [av].[Value], 36 )
                END
        END AS UNIQUEIDENTIFIER )
    WHERE [bf].[BinaryFileTypeId] = @DefaultTypeId
        AND [bf].[IsTemporary] = 0
    GROUP BY [bf].[Id], [bf].[Guid]
    HAVING COUNT( DISTINCT [ra].[TargetTypeId] ) = 1;
END" );

            // Step 2: leave a file alone when any other value holds it (rule 4).
            Sql( @"
SET NOCOUNT ON;

-- Any attribute value whose whole value is the file's Guid and that is not an attribute
-- naming the same secured type. Seeks on the ValueChecksum index; the Value comparison
-- uses the database collation, so upper and lower case Guids both match.
DELETE [c]
FROM [#RetypeUploadCandidate] AS [c]
WHERE EXISTS (
    SELECT 1
    FROM [AttributeValue] AS [av]
    LEFT OUTER JOIN [#RetypeUploadAttribute] AS [ra] ON [ra].[AttributeId] = [av].[AttributeId]
    WHERE [av].[ValueChecksum] = CHECKSUM( CONVERT( NVARCHAR(MAX), [c].[Guid] ) )
        AND [av].[Value] = CONVERT( NVARCHAR(36), [c].[Guid] )
        AND ( [ra].[AttributeId] IS NULL OR [ra].[TargetTypeId] <> [c].[TargetTypeId] )
);

-- Background Check and Binary File values that name the file inside a longer value
-- (""<provider id>,<file guid>""), other than values of an attribute naming the same
-- secured type. They are copied once (a seek per attribute) so the AttributeValue
-- table is not scanned once per candidate. Both field types store the file Guid as
-- the last 36 characters, so those are matched with a join; a value in any other
-- shape is searched for the Guid anywhere in its text.
IF OBJECT_ID( N'tempdb..#RetypeUploadListValue' ) IS NOT NULL
BEGIN
    DROP TABLE [#RetypeUploadListValue];
END

CREATE TABLE [#RetypeUploadListValue] ( [AttributeId] INT NOT NULL, [Value] NVARCHAR(MAX) NOT NULL, [TailGuid] UNIQUEIDENTIFIER NULL );

INSERT INTO [#RetypeUploadListValue] ( [AttributeId], [Value], [TailGuid] )
SELECT [av].[AttributeId], [av].[Value], TRY_CAST( RIGHT( [av].[Value], 36 ) AS UNIQUEIDENTIFIER )
FROM [FieldType] AS [ft]
INNER JOIN [Attribute] AS [a] ON [a].[FieldTypeId] = [ft].[Id]
INNER JOIN [AttributeValue] AS [av] ON [av].[AttributeId] = [a].[Id]
WHERE [ft].[Guid] IN (
        'D05B3808-803A-4531-9680-DD4AAB8ADF1A' -- Background Check
        , 'C403E219-A56B-439E-9D50-9302DFE760CF' -- Binary File
    )
    AND LEN( [av].[Value] ) >= 36
    AND EXISTS ( SELECT 1 FROM [#RetypeUploadCandidate] );

DELETE [c]
FROM [#RetypeUploadCandidate] AS [c]
WHERE EXISTS (
    SELECT 1
    FROM [#RetypeUploadListValue] AS [lv]
    LEFT OUTER JOIN [#RetypeUploadAttribute] AS [ra] ON [ra].[AttributeId] = [lv].[AttributeId]
    WHERE [lv].[TailGuid] = [c].[Guid]
        AND ( [ra].[AttributeId] IS NULL OR [ra].[TargetTypeId] <> [c].[TargetTypeId] )
);

DELETE [c]
FROM [#RetypeUploadCandidate] AS [c]
WHERE EXISTS (
    SELECT 1
    FROM [#RetypeUploadListValue] AS [lv]
    LEFT OUTER JOIN [#RetypeUploadAttribute] AS [ra] ON [ra].[AttributeId] = [lv].[AttributeId]
    WHERE [lv].[TailGuid] IS NULL
        AND [lv].[Value] LIKE '%' + CONVERT( NVARCHAR(36), [c].[Guid] ) + '%'
        AND ( [ra].[AttributeId] IS NULL OR [ra].[TargetTypeId] <> [c].[TargetTypeId] )
);

DROP TABLE [#RetypeUploadListValue];

-- Any attribute's default value that is, or ends with, the file's Guid (""<guid>"" or
-- ""<provider id>,<guid>""). A default is shown wherever the attribute has no value,
-- so such a file is always left alone. Copied once so Attribute is read only once.
IF OBJECT_ID( N'tempdb..#RetypeUploadDefaultValue' ) IS NOT NULL
BEGIN
    DROP TABLE [#RetypeUploadDefaultValue];
END

CREATE TABLE [#RetypeUploadDefaultValue] ( [TailGuid] UNIQUEIDENTIFIER NULL );

INSERT INTO [#RetypeUploadDefaultValue] ( [TailGuid] )
SELECT TRY_CAST( RIGHT( [a].[DefaultValue], 36 ) AS UNIQUEIDENTIFIER )
FROM [Attribute] AS [a]
WHERE LEN( [a].[DefaultValue] ) >= 36
    AND EXISTS ( SELECT 1 FROM [#RetypeUploadCandidate] );

DELETE [c]
FROM [#RetypeUploadCandidate] AS [c]
WHERE EXISTS ( SELECT 1 FROM [#RetypeUploadDefaultValue] AS [d] WHERE [d].[TailGuid] = [c].[Guid] );

DROP TABLE [#RetypeUploadDefaultValue];" );

            // Step 3: leave a file alone when any foreign key column points at it (rule 5).
            Sql( @"
SET NOCOUNT ON;

-- Only foreign keys on BinaryFile.Id: a key on another column (a plugin could add one
-- on Guid) would not compare with an Id.
DECLARE @Sql NVARCHAR(MAX) = N'';

SELECT @Sql = @Sql + N'DELETE [c] FROM [#RetypeUploadCandidate] AS [c] WHERE EXISTS ( SELECT 1 FROM '
    + QUOTENAME( OBJECT_SCHEMA_NAME( [fk].[parent_object_id] ) ) + N'.' + QUOTENAME( OBJECT_NAME( [fk].[parent_object_id] ) )
    + N' AS [t] WHERE [t].' + QUOTENAME( COL_NAME( [fkc].[parent_object_id], [fkc].[parent_column_id] ) ) + N' = [c].[BinaryFileId] );' + CHAR(10)
FROM [sys].[foreign_keys] AS [fk]
INNER JOIN [sys].[foreign_key_columns] AS [fkc] ON [fkc].[constraint_object_id] = [fk].[object_id]
WHERE [fk].[referenced_object_id] = OBJECT_ID( N'[dbo].[BinaryFile]' )
    AND [fkc].[referenced_column_id] = COLUMNPROPERTY( OBJECT_ID( N'[dbo].[BinaryFile]' ), 'Id', 'ColumnId' )
    AND [fk].[parent_object_id] <> OBJECT_ID( N'[dbo].[BinaryFileData]' );

IF @Sql <> N''
BEGIN
    EXEC sp_executesql @Sql;
END" );

            // Step 4: move the remaining files to the field's file type, 1000 rows at a time.
            Sql( @"
SET NOCOUNT ON;

DECLARE @DefaultTypeId INT = ( SELECT [Id] FROM [BinaryFileType] WHERE [Guid] = 'C1142570-8CD6-4A20-83B1-ACB47C1CD377' AND [RequiresViewSecurity] = 0 );

IF @DefaultTypeId IS NOT NULL
BEGIN
    WHILE 1 = 1
    BEGIN
        UPDATE TOP ( 1000 ) [bf]
        SET [bf].[BinaryFileTypeId] = [c].[TargetTypeId]
        FROM [BinaryFile] AS [bf]
        INNER JOIN [#RetypeUploadCandidate] AS [c] ON [c].[BinaryFileId] = [bf].[Id]
        WHERE [bf].[BinaryFileTypeId] = @DefaultTypeId;

        IF @@ROWCOUNT = 0
        BEGIN
            BREAK;
        END
    END
END

DROP TABLE [#RetypeUploadCandidate];
DROP TABLE [#RetypeUploadAttribute];" );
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
