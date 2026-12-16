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

namespace Rock.Data.Migrations;

/// <summary>
/// Allows a group to inherit or override its group type's posting rule.
/// </summary>
[SqlMigration( 20261216190000, "21.0" )]
internal class AddChatChannelPostingRule : Migration
{
    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        // Existing channels inherit an open group type so conversations stay open.
        Sql( @"
ALTER TABLE [dbo].[GroupType] ADD [IsChatChannelReadOnly] BIT NOT NULL
    CONSTRAINT [DF_GroupType_IsChatChannelReadOnly] DEFAULT (0);
ALTER TABLE [dbo].[Group] ADD [IsChatChannelReadOnlyOverride] BIT NULL;
" );

        Sql( "DROP PROCEDURE IF EXISTS [dbo].[spChat_SyncProjection];" );
        SqlResource( "spChat_SyncProjection" );
    }
}
