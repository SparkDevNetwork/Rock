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
    /// Has the chat sync projection carry a chat ban still in force on a row that is no longer a
    /// membership, archived or of another status, as a ban, so a member removed while banned stays
    /// kept out of the channel.
    /// </summary>
    [SqlMigration( 20261102120000, "21.0" )]
    internal class KeepChatBansOnRemovedMembers : Migration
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
