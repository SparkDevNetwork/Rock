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
    /// Removes the page and block that listed access to private chat groups.
    /// </summary>
    [SqlMigration( 20261217200000, "20.0" )]
    internal class RemoveChatAdministratorReadsPage : Migration
    {
        /// <summary>
        /// Removes the page, its security rules and all instances of the retired block.
        /// </summary>
        public override void Up()
        {
            const string blockTypeGuid = "8330F6E2-FAFC-4EA9-BC33-B3BA41D17C0A";
            const string pageGuid = Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS;

            // A site can also have placed this block on another page. Remove the grants
            // for those instances before their IDs disappear.
            Sql( $@"
DELETE a
FROM [Auth] a
JOIN [EntityType] e ON e.[Id] = a.[EntityTypeId] AND e.[Name] = 'Rock.Model.Block'
JOIN [Block] b ON b.[Id] = a.[EntityId]
JOIN [BlockType] t ON t.[Id] = b.[BlockTypeId]
WHERE t.[Guid] = '{blockTypeGuid}';

DELETE b
FROM [Block] b
JOIN [BlockType] t ON t.[Id] = b.[BlockTypeId]
WHERE t.[Guid] = '{blockTypeGuid}';" );

            RockMigrationHelper.DeletePageRoute( "2570A2F6-1EA3-43ED-A657-7C633B880E0C" );
            RockMigrationHelper.DeleteSecurityAuthForPage( pageGuid );
            RockMigrationHelper.DeletePage( pageGuid );
            RockMigrationHelper.DeleteBlockType( blockTypeGuid );
            RockMigrationHelper.DeleteEntityType( "91ECBBE7-E635-406A-A8F0-9963B03F4222" );
        }
    }
}
