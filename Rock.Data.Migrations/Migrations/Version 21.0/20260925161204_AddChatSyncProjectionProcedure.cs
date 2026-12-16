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
    /// Adds the stored procedure that reads a church's chat picture for the chat platform.
    /// </summary>
    [SqlMigration( 20260925161204, "21.0" )]
    internal class AddChatSyncProjectionProcedure : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            Sql( "DROP PROCEDURE IF EXISTS [dbo].[spChat_SyncProjection];" );
            SqlResource( "spChat_SyncProjection" );

            // The sync job was seeded to notify on every run, which is an email an hour; errors only
            // is the usual choice. A setting an administrator has changed is left alone.
            Sql( $@"
UPDATE [ServiceJob]
SET [NotificationStatus] = 3
WHERE [Guid] = '{Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB}'
    AND [NotificationStatus] = 1;" );
        }
    }
}
