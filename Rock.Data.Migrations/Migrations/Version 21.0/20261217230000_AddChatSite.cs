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
using Rock.Security;

namespace Rock.Data.Migrations;

/// <summary>
/// Adds chat's own site: its full-window layout, its page and its sign-in page.
/// </summary>
/// <remarks>
/// Neither page has an address yet, so nothing of an organization's changes until chat is turned on,
/// and a page it already keeps at /chat stays there. Safe to run again.
/// </remarks>
[SqlMigration( 20261217230000, "21.0" )]
internal class AddChatSite : Migration
{
    internal const string SiteGuid = "66784033-2604-45DD-B2A8-847AA31B9A9B";
    internal const string ChatPageGuid = "8DB11E0C-AD1F-4EF2-9C7E-542D720A8AFC";
    internal const string LoginPageGuid = "53916EE6-9C7D-42A6-B8E7-C546E580055D";
    internal const string ChatBlockGuid = "7DF16076-8162-4D8F-8999-2D24D1A6DF60";
    internal const string ChatBlockTypeGuid = "079E31A8-F2EF-4A1B-A0F7-23AA0E28CF90";
    internal const string ThemeGuid = "AFB14E0E-B835-4294-A0D6-E523C9BF4F77";

    /// <summary>
    /// The theme's name and its folder, which must be the same. Long, because an organization may
    /// have a theme of its own named Chat.
    /// </summary>
    internal const string ThemeName = "RockChatFullWindow";

    private const string LayoutGuid = "6B2EB01B-3DAF-43F0-9503-750B505FBC89";
    private const string LoginLayoutGuid = "2833B895-CA8E-430D-81E4-32E165C98AF5";
    private const string LoginBlockTypeGuid = "5437C991-536D-4D9C-BE58-CBDB59D1BBB3";

    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        Sql( $@"
IF NOT EXISTS (SELECT 1 FROM [Theme] WHERE [RootPath] = '/Themes/{ThemeName}')
    INSERT INTO [Theme] ([Name], [Description], [RootPath], [IsActive], [IsSystem], [PurposeValueId], [Guid])
    VALUES ('{ThemeName}', 'Full-window chat and sign-in.', '/Themes/{ThemeName}', 1, 1,
        (SELECT [Id] FROM [DefinedValue] WHERE [Guid] = '{SystemGuid.DefinedValue.THEME_PURPOSE_WEBSITE_NEXTGEN}'), '{ThemeGuid}');" );

        RockMigrationHelper.AddSite( "Chat", "Chat and sign-in.", ThemeName, SiteGuid );
        RockMigrationHelper.AddLayout( SiteGuid, "Chat", "Chat", "Full-window chat.", LayoutGuid );
        RockMigrationHelper.AddLayout( SiteGuid, "Login", "Login", "Sign in to chat.", LoginLayoutGuid );

        const string chatType = "Rock.Blocks.Communication.Chat.ChatShell";
        RockMigrationHelper.UpdateEntityType( chatType, "Chat", chatType + ", Rock.Blocks", false, false, "31F2556F-3BF1-4D8A-85B5-D6B3DD3646B6" );
        RockMigrationHelper.AddOrUpdateEntityBlockType( "Chat", "Chat for the person signed in.", chatType, "Communication > Chat", ChatBlockTypeGuid );

        RockMigrationHelper.AddPage( true, null, LayoutGuid, "Chat", "", ChatPageGuid, "ti ti-messages" );
        RockMigrationHelper.AddBlock( true, ChatPageGuid, "", ChatBlockTypeGuid, "Chat", "Main", "", "", 0, ChatBlockGuid );
        RockMigrationHelper.AddSecurityAuthForPage( ChatPageGuid, 0, Authorization.VIEW, true, null, ( int ) SpecialRole.AllAuthenticatedUsers, "82D31AC9-BA1C-406D-9113-C1D7BF47DDF1" );
        RockMigrationHelper.AddSecurityAuthForPage( ChatPageGuid, 1, Authorization.VIEW, false, null, ( int ) SpecialRole.AllUsers, "61A67F62-9A94-4B77-A685-4DD384B9A156" );

        RockMigrationHelper.AddPage( true, null, LoginLayoutGuid, "Sign In", "", LoginPageGuid );
        RockMigrationHelper.AddBlock( true, LoginPageGuid, "", LoginBlockTypeGuid, "Login", "Main", "", "", 0, "193688A2-5BF1-47EA-977D-535E253FE425" );
        RockMigrationHelper.AddSecurityAuthForPage( LoginPageGuid, 0, Authorization.VIEW, true, null, ( int ) SpecialRole.AllUsers, "1DFAAA08-6D30-4AFD-A33D-111E2AE4AF89" );

        Sql( $@"
DECLARE @PageId int = (SELECT [Id] FROM [Page] WHERE [Guid] = '{ChatPageGuid}');
DECLARE @LoginId int = (SELECT [Id] FROM [Page] WHERE [Guid] = '{LoginPageGuid}');

UPDATE [Page] SET [IncludeAdminFooter] = 0, [AllowIndexing] = 0, [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never},
    [OutputCacheDuration] = 0 WHERE [Id] IN (@PageId, @LoginId);

UPDATE [Site] SET [DefaultPageId] = @PageId, [LoginPageId] = @LoginId, [AllowIndexing] = 0,
    [DefaultPageRouteId] = NULL, [LoginPageRouteId] = NULL
WHERE [Guid] = '{SiteGuid}';" );
    }
}
