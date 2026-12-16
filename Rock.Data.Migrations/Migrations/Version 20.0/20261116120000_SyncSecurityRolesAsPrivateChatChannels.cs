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
    /// Has the chat sync projection send a group whose members hold a Rock security role, by its own
    /// flag or by being of the security role type, as a channel that is not public, not always
    /// shown and not leavable, so joining or leaving in chat never grants or drops a security role.
    /// A channel already synced changes on the next full sync.
    /// </summary>
    [SqlMigration( 20261116120000, "20.0" )]
    internal class SyncSecurityRolesAsPrivateChatChannels : Migration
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
