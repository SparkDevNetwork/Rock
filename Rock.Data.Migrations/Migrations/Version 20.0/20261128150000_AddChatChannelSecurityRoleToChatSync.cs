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
    /// Adds to each channel row of the chat sync projection whether its group grants a Rock security
    /// role, by the group's own flag or the security role group type, so the chat platform can keep
    /// a Chat Administrator's reading of private channels off such a group, as Rock keeps a Chat
    /// Administrator's right to manage it off it.
    /// </summary>
    [SqlMigration( 20261128150000, "20.0" )]
    internal class AddChatChannelSecurityRoleToChatSync : Migration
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
