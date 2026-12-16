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
namespace Rock.Data.Migrations
{
    /// <summary>
    /// Removes the chat right to post announcements from group type roles, since chat no longer has
    /// announcements, and has the chat sync projection send each membership without it.
    /// </summary>
    [SqlMigration( 20261202120000, "21.0" )]
    internal class RemoveGroupTypeRoleChatAnnouncements : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            // The procedure first, since the one it replaces reads the column about to go.
            Sql( "DROP PROCEDURE IF EXISTS [dbo].[spChat_SyncProjection];" );
            SqlResource( "spChat_SyncProjection" );

            // EF6 and SQL Server both generated names for the default constraint.
            Sql( @"
DECLARE @Constraint nvarchar(258) = (
    SELECT QUOTENAME([name]) FROM sys.default_constraints
    WHERE [parent_object_id] = OBJECT_ID(N'dbo.GroupTypeRole')
      AND [parent_column_id] = COLUMNPROPERTY([parent_object_id], N'CanPostAnnouncements', 'ColumnId')
);
IF @Constraint IS NOT NULL
    EXEC(N'ALTER TABLE [dbo].[GroupTypeRole] DROP CONSTRAINT ' + @Constraint);
ALTER TABLE [dbo].[GroupTypeRole] DROP COLUMN [CanPostAnnouncements];" );
        }
    }
}
