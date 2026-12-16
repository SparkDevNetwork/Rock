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
/// Updates the stored names of the Workflow blocks to match the casing of
/// their renamed C# namespace and folder: EntityType names that start with
/// "Rock.Blocks.WorkFlow." and BlockType paths that start with
/// "~/Blocks/WorkFlow/" now use "Workflow".
/// </summary>
[SqlMigration( 20261202150625, "21.0" )]
internal class FixWorkflowBlockNameCasing : Migration
{
    /// <summary>
    /// Operations to be performed during the upgrade process.
    /// </summary>
    public override void Up()
    {
        UpdateObsidianBlockEntityTypes();
        UpdateWebFormsBlockTypePaths();
    }

    /// <summary>
    /// Renames the EntityType records of the Obsidian Workflow blocks whose
    /// namespace changed from Rock.Blocks.WorkFlow to Rock.Blocks.Workflow.
    /// </summary>
    private void UpdateObsidianBlockEntityTypes()
    {
        /*
            12/2/26 - CLAUDE

            Rock also corrects these names by Guid when it registers entity
            types at startup, but a later migration could run before that
            happens. Only the prefix is replaced, and the binary collation
            makes the WHERE match only the wrong casing, so a second run
            changes nothing.

            Reason: Keep EntityType names in step with the renamed namespace.
        */
        Sql( @"
DECLARE @OldPrefix NVARCHAR(50) = N'Rock.Blocks.WorkFlow.';
DECLARE @NewPrefix NVARCHAR(50) = N'Rock.Blocks.Workflow.';
DECLARE @PrefixLength INT = LEN( @OldPrefix );

UPDATE [EntityType]
SET [Name] = STUFF( [Name], 1, @PrefixLength, @NewPrefix )
    , [AssemblyName] = CASE
        WHEN LEFT( [AssemblyName], @PrefixLength ) COLLATE Latin1_General_BIN2 = @OldPrefix
            THEN STUFF( [AssemblyName], 1, @PrefixLength, @NewPrefix )
        ELSE [AssemblyName]
      END
WHERE LEFT( [Name], @PrefixLength ) COLLATE Latin1_General_BIN2 = @OldPrefix;" );
    }

    /// <summary>
    /// Updates the paths of the WebForms Workflow block types, whose folder
    /// was renamed from RockWeb/Blocks/WorkFlow to RockWeb/Blocks/Workflow.
    /// </summary>
    private void UpdateWebFormsBlockTypePaths()
    {
        Sql( @"
DECLARE @OldPrefix NVARCHAR(50) = N'~/Blocks/WorkFlow/';
DECLARE @NewPrefix NVARCHAR(50) = N'~/Blocks/Workflow/';
DECLARE @PrefixLength INT = LEN( @OldPrefix );

UPDATE [BlockType]
SET [Path] = STUFF( [Path], 1, @PrefixLength, @NewPrefix )
WHERE LEFT( [Path], @PrefixLength ) COLLATE Latin1_General_BIN2 = @OldPrefix;" );
    }
}
