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
    /// Gives the chat sync projection's security role group type parameter a default of Rock's own
    /// security role group type, so a web server built before the projection took that parameter,
    /// which still calls it without one while it shares the database with a newer build, reads by
    /// the same rule rather than failing every membership door it serves.
    /// </summary>
    [SqlMigration( 20261116180000, "20.0" )]
    internal class DefaultChatSyncSecurityRoleType : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            Sql( "DROP PROCEDURE IF EXISTS [dbo].[spChat_SyncProjection];" );
            SqlResource( "spChat_SyncProjection" );
        }
    }
}
