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

namespace Rock.Data.Migrations;

/// <summary>
/// Takes Rock's admin footer off the Chat Bots page, as chat's own site has none.
/// </summary>
[SqlMigration( 20261218180000, "21.0" )]
internal class HideAdminFooterOnChatBots : Migration
{
    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        // The page fills the window with its post box along the foot. The footer would either
        // cover that box or leave an empty strip below it. The page and its block stay editable
        // under Rock's page settings.
        Sql( $"UPDATE [Page] SET [IncludeAdminFooter] = 0 WHERE [Guid] = '{SystemGuid.Page.CHAT_BOTS}'" );
    }
}
