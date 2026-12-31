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
using Rock.Model;

namespace Rock.Data.Migrations;

/// <summary>
/// Adds the Leaderboard page, with the Chat Leaderboard block on it, to chat's own site.
/// </summary>
/// <remarks>
/// It stands under chat's page and has no rules of its own, so whoever may view that page may view this
/// one, whatever the organization changes there. Like chat's other pages it has no address until chat
/// is on. A page that is there already is left as it is. Nothing is added to an organization that removed
/// chat's page, layout or site, moved the page to another site, or gave chat's site another theme: the
/// page would have no rules to follow, or another site's, or nothing to be drawn on.
/// </remarks>
[SqlMigration( 20261231152015, "21.0" )]
internal class AddChatLeaderboardPage : Migration
{
    internal const string PageGuid = "D3A0B2A6-5C0E-4B57-9A53-6F0C2E7B1D94";
    internal const string BlockGuid = "5E1F7C38-0B9D-4C62-8E0A-B7D24A91F3C5";
    internal const string BlockTypeGuid = "C334BA0C-A171-47B5-A392-A92220E2AD27";

    internal const string LayoutGuid = "A94D2E17-83C6-4F0B-9B5D-2C61E7F8A035";

    private const string ChatLayoutGuid = "6B2EB01B-3DAF-43F0-9503-750B505FBC89";

    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        const string blockType = "Rock.Blocks.Communication.Chat.ChatLeaderboard";
        RockMigrationHelper.UpdateEntityType( blockType, "Chat Leaderboard", blockType + ", Rock.Blocks", false, false, "F19A3543-C059-48A4-8F6F-8B1DD1A9E205" );
        RockMigrationHelper.AddOrUpdateEntityBlockType( "Chat Leaderboard", "Shows who has Chat Points in the last 7 days, the last 30 days and of all time, drawn by a Lava template.", blockType, "Communication > Chat", BlockTypeGuid );

        if ( SqlScalar( $"SELECT 1 FROM [Page] WHERE [Guid] = '{PageGuid}'" ) != null )
        {
            return;
        }

        var isChatsSiteWhole = SqlScalar( $@"
SELECT 1 FROM [Site] s JOIN [Layout] l ON l.[SiteId] = s.[Id]
WHERE s.[Guid] = '{AddChatSite.SiteGuid}' AND s.[Theme] = '{AddChatSite.ThemeName}' AND l.[Guid] = '{ChatLayoutGuid}'
    AND EXISTS (SELECT 1 FROM [Page] p JOIN [Layout] pl ON pl.[Id] = p.[LayoutId] WHERE p.[Guid] = '{AddChatSite.ChatPageGuid}' AND pl.[SiteId] = s.[Id])" ) != null;

        if ( !isChatsSiteWhole )
        {
            return;
        }

        RockMigrationHelper.AddLayout( AddChatSite.SiteGuid, "Page", "Page", "A page beside chat, with its title and the way back.", LayoutGuid );
        RockMigrationHelper.AddPage( true, AddChatSite.ChatPageGuid, LayoutGuid, "Leaderboard", "", PageGuid, "ti ti-trophy" );
        RockMigrationHelper.AddBlock( true, PageGuid, "", BlockTypeGuid, "Chat Leaderboard", "Main", "", "", 0, BlockGuid );

        // The admin footer stays, unlike on chat's page: the leaderboard's template is the organization's to change.
        Sql( $"UPDATE [Page] SET [AllowIndexing] = 0, [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never} WHERE [Guid] = '{PageGuid}';" );
    }
}
