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
    /// Adds the two chat capabilities a group type role can grant, mentioning everyone and posting
    /// announcements, and has the chat sync projection carry them on each membership.
    /// </summary>
    [SqlMigration( 20261006140000, "21.0" )]
    internal class AddGroupTypeRoleChatCapabilities : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            Sql( "ALTER TABLE [dbo].[GroupTypeRole] ADD [CanMentionAll] BIT NOT NULL DEFAULT (0);" );
            Sql( "ALTER TABLE [dbo].[GroupTypeRole] ADD [CanPostAnnouncements] BIT NOT NULL DEFAULT (0);" );

            // A role that chat already treated as a moderator or an administrator keeps what it
            // could do there; every other role, and every role made later, starts without either.
            Sql( "UPDATE [GroupTypeRole] SET [CanMentionAll] = 1, [CanPostAnnouncements] = 1 WHERE [ChatRole] IN (1, 2);" );

            Sql( "DROP PROCEDURE IF EXISTS [dbo].[spChat_SyncProjection];" );
            SqlResource( "spChat_SyncProjection" );
        }
    }
}
