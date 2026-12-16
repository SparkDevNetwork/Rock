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
    /// Lets the chat sync projection read only the keys one save touched, and name the ones that no
    /// longer qualify, so a change made in Rock can reach chat without a whole restatement.
    /// </summary>
    [SqlMigration( 20260928143721, "21.0" )]
    internal class AddChatSyncProjectionScope : Migration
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
