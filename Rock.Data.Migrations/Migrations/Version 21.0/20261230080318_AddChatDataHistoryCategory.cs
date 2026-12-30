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

using Rock.Model;

namespace Rock.Data.Migrations;

/// <summary>
/// Adds the history category that keeps whose chat data was erased, by whom and when, which only Rock
/// administrators may view.
/// </summary>
[SqlMigration( 20261230080318, "21.0" )]
internal class AddChatDataHistoryCategory : Migration
{
    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        const string category = SystemGuid.Category.HISTORY_PERSON_CHAT_DATA;

        RockMigrationHelper.UpdateCategory( SystemGuid.EntityType.HISTORY, "Chat Data", string.Empty, "Whose chat data was erased, by whom and when.", category, 0, SystemGuid.Category.HISTORY_PERSON );

        RockMigrationHelper.AddSecurityAuthForCategory( category, 0, Security.Authorization.VIEW, true, SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "C73BABA6-272D-463B-B425-E2A9F98BCA9E" );
        RockMigrationHelper.AddSecurityAuthForCategory( category, 1, Security.Authorization.VIEW, false, null, ( int ) SpecialRole.AllUsers, "BE289847-7303-4B2B-95D8-138A928BF5D7" );
    }
}
