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
namespace Rock.Data.Migrations;

/// <summary>
/// Removes the Power BI feature data: the Power BI blocks, block types and
/// registration page, the "Power BI Accounts" defined type with its stored
/// credentials, the "BI" defined type category when nothing else uses it, and
/// the Process BI Analytics job's "Refresh Power BI Account Tokens" setting.
/// </summary>
[SqlMigration( 20261125204007, "21.0" )]
internal class RemovePowerBi : Migration
{
    private const string PowerBiAccountRegisterWebFormsBlockTypeGuid = "EA20D87E-ED46-3DAA-4C4D-4156C399B1C2";
    private const string PowerBiReportViewerWebFormsBlockTypeGuid = "76A64656-7BAB-4ADC-82DD-9CD207F548F9";
    private const string PowerBiAccountRegisterObsidianBlockTypeGuid = "6373C4CC-65CC-41E9-9B52-D93D0C2542A6";
    private const string PowerBiAccountRegisterEntityTypeGuid = "B96E7E86-64E5-4A37-9035-C62908A14E71";
    private const string PowerBiRegistrationPageGuid = "BB65848A-3EBD-D181-4150-956A39FFE57E";
    private const string PowerBiAccountsDefinedTypeGuid = "497DE3E6-66BD-D4A1-4A41-78A2FED2D0DF";
    private const string BiDefinedTypeCategoryGuid = "FF0B8B72-C1A3-BB99-4D51-78BC670ADB9C";

    /// <summary>
    /// Operations to be performed during the upgrade process.
    /// </summary>
    public override void Up()
    {
        RemoveBlocksAndBlockTypes();
        RemoveRegistrationPage();
        RemoveAccountsDefinedType();
        RemoveJobSetting();
    }

    /// <summary>
    /// Deletes every block that uses a Power BI block type, those blocks'
    /// attributes and security, the block types themselves and the Obsidian
    /// block's entity type.
    /// </summary>
    private void RemoveBlocksAndBlockTypes()
    {
        Sql( $@"
DECLARE @BlockEntityTypeId INT = ( SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Block' );

DECLARE @BlockTypeIds TABLE ( [Id] INT NOT NULL );
INSERT INTO @BlockTypeIds ( [Id] )
SELECT [Id]
FROM [BlockType]
WHERE [Guid] IN ( '{PowerBiAccountRegisterWebFormsBlockTypeGuid}', '{PowerBiReportViewerWebFormsBlockTypeGuid}', '{PowerBiAccountRegisterObsidianBlockTypeGuid}' )
    OR [Path] IN ( '~/Blocks/Reporting/PowerBiAccountRegister.ascx', '~/Blocks/Reporting/PowerBiReportViewer.ascx' );

-- Block security has no foreign key, so remove it before the blocks go.
DELETE [A]
FROM [Auth] AS [A]
INNER JOIN [Block] AS [B] ON [B].[Id] = [A].[EntityId]
WHERE [A].[EntityTypeId] = @BlockEntityTypeId
    AND [B].[BlockTypeId] IN ( SELECT [Id] FROM @BlockTypeIds );

-- Block settings are qualified by block type and are not removed by the
-- block type delete. Their values cascade with the attributes.
DELETE FROM [Attribute]
WHERE [EntityTypeId] = @BlockEntityTypeId
    AND [EntityTypeQualifierColumn] = 'BlockTypeId'
    AND [EntityTypeQualifierValue] IN ( SELECT CAST( [Id] AS NVARCHAR(200) ) FROM @BlockTypeIds );

DELETE FROM [Block]
WHERE [BlockTypeId] IN ( SELECT [Id] FROM @BlockTypeIds );

DELETE FROM [BlockType]
WHERE [Id] IN ( SELECT [Id] FROM @BlockTypeIds );
" );

        RockMigrationHelper.DeleteEntityType( PowerBiAccountRegisterEntityTypeGuid );
    }

    /// <summary>
    /// Deletes the Power BI Registration page along with its route.
    /// </summary>
    private void RemoveRegistrationPage()
    {
        RockMigrationHelper.DeletePage( PowerBiRegistrationPageGuid );
    }

    /// <summary>
    /// Deletes the "Power BI Accounts" defined type, its values and their
    /// attributes (client secrets and tokens), then the "BI" category if no
    /// other defined type uses it.
    /// </summary>
    private void RemoveAccountsDefinedType()
    {
        Sql( $@"
DECLARE @DefinedTypeId INT = ( SELECT [Id] FROM [DefinedType] WHERE [Guid] = '{PowerBiAccountsDefinedTypeGuid}' );

IF @DefinedTypeId IS NOT NULL
BEGIN
    DECLARE @DefinedValueEntityTypeId INT = ( SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.DefinedValue' );

    -- The attribute values hold the credentials and cascade with the attributes.
    DELETE FROM [Attribute]
    WHERE [EntityTypeId] = @DefinedValueEntityTypeId
        AND [EntityTypeQualifierColumn] = 'DefinedTypeId'
        AND [EntityTypeQualifierValue] = CAST( @DefinedTypeId AS NVARCHAR(200) );

    -- Defined values cascade with the defined type.
    DELETE FROM [DefinedType]
    WHERE [Id] = @DefinedTypeId;
END

DECLARE @CategoryId INT = ( SELECT [Id] FROM [Category] WHERE [Guid] = '{BiDefinedTypeCategoryGuid}' );

IF @CategoryId IS NOT NULL
    AND NOT EXISTS ( SELECT 1 FROM [DefinedType] WHERE [CategoryId] = @CategoryId )
    AND NOT EXISTS ( SELECT 1 FROM [Category] WHERE [ParentCategoryId] = @CategoryId )
BEGIN
    DELETE FROM [Category]
    WHERE [Id] = @CategoryId;
END
" );
    }

    /// <summary>
    /// Deletes the "Refresh Power BI Account Tokens" setting from the Process
    /// BI Analytics job. Its values cascade with the attribute.
    /// </summary>
    private void RemoveJobSetting()
    {
        Sql( @"
DECLARE @ServiceJobEntityTypeId INT = ( SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.ServiceJob' );

DELETE FROM [Attribute]
WHERE [EntityTypeId] = @ServiceJobEntityTypeId
    AND [EntityTypeQualifierColumn] = 'Class'
    AND [EntityTypeQualifierValue] = 'Rock.Jobs.ProcessBIAnalytics'
    AND [Key] = 'RefreshPowerBIAccountTokens';
" );
    }
}
