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
    /// Links existing learning activity submission files to their completion so file delivery applies the completion's security.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 360, "17.14" )]
    public class LinkLearningSubmissionFilesToCompletion : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            Sql( @"
DECLARE @CompletionEntityTypeId INT = ( SELECT [Id] FROM [EntityType] WHERE [Guid] = '14D1295A-CE9E-4FCB-A63C-6DF04DB5E9B1' ); -- Rock.Model.LearningClassActivityCompletion
DECLARE @LmsFileTypeId INT = ( SELECT [Id] FROM [BinaryFileType] WHERE [Guid] = '4F55987B-5279-4D10-8C38-F320046B4BBB' ); -- Learning Management System

IF @CompletionEntityTypeId IS NOT NULL AND @LmsFileTypeId IS NOT NULL
BEGIN
    -- Only files the student uploaded (or with no recorded uploader) are linked,
    -- so a shared file such as an activity's task file keeps its own security.
    UPDATE [bf]
    SET [bf].[ParentEntityTypeId] = @CompletionEntityTypeId
        , [bf].[ParentEntityId] = [c].[CompletionId]
    FROM [BinaryFile] AS [bf]
    INNER JOIN
    (
        SELECT [lcac].[BinaryFileId], MIN( [lcac].[Id] ) AS [CompletionId], MIN( [gm].[PersonId] ) AS [StudentPersonId]
        FROM [LearningClassActivityCompletion] AS [lcac]
        INNER JOIN [GroupMember] AS [gm] ON [gm].[Id] = [lcac].[StudentId]
        WHERE [lcac].[BinaryFileId] IS NOT NULL
        GROUP BY [lcac].[BinaryFileId]
        HAVING COUNT( DISTINCT [gm].[PersonId] ) = 1
    ) AS [c] ON [c].[BinaryFileId] = [bf].[Id]
    LEFT OUTER JOIN [PersonAlias] AS [pa] ON [pa].[Id] = [bf].[CreatedByPersonAliasId]
    WHERE [bf].[ParentEntityTypeId] IS NULL
        AND [bf].[ParentEntityId] IS NULL
        AND [bf].[BinaryFileTypeId] = @LmsFileTypeId
        AND ( [bf].[CreatedByPersonAliasId] IS NULL OR [pa].[PersonId] = [c].[StudentPersonId] );
END
" );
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
