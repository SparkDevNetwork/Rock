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

using System;

using Rock.Model;
using Rock.Security;

namespace Rock.Data.Migrations;

/// <summary>
/// Gives chat its own full-window layout and sign-in page on every host.
/// </summary>
[SqlMigration( 20261217230000, "21.0" )]
internal class AddChatSite : Migration
{
    private const string SiteGuid = "66784033-2604-45DD-B2A8-847AA31B9A9B";
    private const string LayoutGuid = "6B2EB01B-3DAF-43F0-9503-750B505FBC89";
    private const string LoginLayoutGuid = "2833B895-CA8E-430D-81E4-32E165C98AF5";
    private const string LoginPageGuid = "53916EE6-9C7D-42A6-B8E7-C546E580055D";
    private const string ChatBlockTypeGuid = "079E31A8-F2EF-4A1B-A0F7-23AA0E28CF90";
    private const string LoginBlockTypeGuid = "5437C991-536D-4D9C-BE58-CBDB59D1BBB3";

    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        if ( SqlScalar( $"SELECT [Id] FROM [Site] WHERE [Guid] = '{SiteGuid}' AND [DefaultPageId] IS NOT NULL" ) != null )
        {
            return;
        }

        Sql( $@"
IF NOT EXISTS (SELECT 1 FROM [Theme] WHERE [RootPath] = '/Themes/Chat')
    INSERT INTO [Theme] ([Name], [Description], [RootPath], [IsActive], [IsSystem], [PurposeValueId], [Guid])
    VALUES ('Chat', 'Full-window chat and sign-in.', '/Themes/Chat', 1, 1,
        (SELECT [Id] FROM [DefinedValue] WHERE [Guid] = '{SystemGuid.DefinedValue.THEME_PURPOSE_WEBSITE_NEXTGEN}'), 'AFB14E0E-B835-4294-A0D6-E523C9BF4F77');" );

        RockMigrationHelper.AddSite( "Chat", "Chat and sign-in.", "Chat", SiteGuid );
        RockMigrationHelper.AddLayout( SiteGuid, "Chat", "Chat", "Full-window chat.", LayoutGuid );
        RockMigrationHelper.AddLayout( SiteGuid, "Login", "Login", "Sign in to chat.", LoginLayoutGuid );

        var pageGuid = AddOrMoveChatPage();
        RockMigrationHelper.AddPage( true, null, LoginLayoutGuid, "Sign In", "", LoginPageGuid );
        RockMigrationHelper.AddBlock( true, LoginPageGuid, "", LoginBlockTypeGuid, "Login", "Main", "", "", 0, "193688A2-5BF1-47EA-977D-535E253FE425" );
        RockMigrationHelper.AddSecurityAuthForPage( LoginPageGuid, 0, Authorization.VIEW, true, null, ( int ) SpecialRole.AllUsers, "1DFAAA08-6D30-4AFD-A33D-111E2AE4AF89" );

        // A host can already have its own /login. Use a distinct global route
        // and leave Rock's page-id fallback in place if even that name is taken.
        if ( SqlScalar( "SELECT [Id] FROM [PageRoute] WHERE [Route] = 'chat/login'" ) == null )
        {
            RockMigrationHelper.AddOrUpdatePageRoute( LoginPageGuid, "chat/login", "2470CB0E-3D72-44B4-BEFE-A995B84AD175" );
        }

        Sql( $@"
DECLARE @PageId int = (SELECT [Id] FROM [Page] WHERE [Guid] = '{pageGuid}');
DECLARE @LoginId int = (SELECT [Id] FROM [Page] WHERE [Guid] = '{LoginPageGuid}');

UPDATE [Page] SET [IncludeAdminFooter] = 0, [AllowIndexing] = 0, [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never},
    [OutputCacheDuration] = 0 WHERE [Id] IN (@PageId, @LoginId);

UPDATE [PageRoute] SET [IsGlobal] = 1
WHERE ([PageId] = @PageId AND [Route] = 'chat') OR ([PageId] = @LoginId AND [Route] = 'chat/login');

UPDATE [Site] SET [DefaultPageId] = @PageId, [LoginPageId] = @LoginId, [AllowIndexing] = 0,
    [DefaultPageRouteId] = (SELECT TOP 1 [Id] FROM [PageRoute] WHERE [PageId] = @PageId AND [Route] = 'chat' ORDER BY [Id]),
    [LoginPageRouteId] = (SELECT TOP 1 [Id] FROM [PageRoute] WHERE [PageId] = @LoginId AND [Route] = 'chat/login' ORDER BY [Id])
WHERE [Guid] = '{SiteGuid}';" );
    }

    private string AddOrMoveChatPage()
    {
        // Prefer an existing chat at /chat, then a staged chat with its own
        // route. Keep the page, block, links and any narrower audience intact.
        var existing = SqlScalar( $@"
SELECT TOP 1 p.[Guid]
FROM [Page] p
JOIN [Block] b ON b.[PageId] = p.[Id]
JOIN [BlockType] t ON t.[Id] = b.[BlockTypeId]
LEFT JOIN [PageRoute] r ON r.[PageId] = p.[Id] AND r.[Route] = 'chat'
WHERE t.[Guid] = '{ChatBlockTypeGuid}'
ORDER BY CASE WHEN r.[Id] IS NULL THEN 1 ELSE 0 END, p.[Id]" ) as Guid?;

        // Only an empty page that owns the route has reserved it for chat.
        var page = existing ?? SqlScalar( @"
SELECT TOP 1 p.[Guid] FROM [Page] p
JOIN [PageRoute] r ON r.[PageId] = p.[Id]
WHERE r.[Route] = 'chat' AND NOT EXISTS (SELECT 1 FROM [Block] WHERE [PageId] = p.[Id])
ORDER BY r.[Id]" ) as Guid?;

        var pageGuid = page?.ToString() ?? "8DB11E0C-AD1F-4EF2-9C7E-542D720A8AFC";
        if ( page.HasValue )
        {
            // Keep the parent authority where View still depends on inherited
            // rules. A page with a complete audience can stand on its own.
            Sql( $@"
UPDATE p SET [LayoutId] = l.[Id], [SiteId] = l.[SiteId],
    [ParentPageId] = CASE WHEN EXISTS (
        SELECT 1 FROM [Auth] a JOIN [EntityType] t ON t.[Id] = a.[EntityTypeId]
        WHERE a.[EntityId] = p.[Id] AND t.[Name] = 'Rock.Model.Page'
            AND a.[Action] = 'View' AND a.[SpecialRole] = {( int ) SpecialRole.AllUsers}
    ) THEN NULL ELSE p.[ParentPageId] END
FROM [Page] p JOIN [Layout] l ON l.[Guid] = '{LayoutGuid}' WHERE p.[Guid] = '{pageGuid}';

UPDATE b SET [Zone] = 'Main'
FROM [Block] b JOIN [Page] p ON p.[Id] = b.[PageId] JOIN [BlockType] t ON t.[Id] = b.[BlockTypeId]
WHERE p.[Guid] = '{pageGuid}' AND t.[Guid] = '{ChatBlockTypeGuid}';" );
            RockMigrationHelper.AddSecurityAuthForPage( pageGuid, -1, Authorization.VIEW, false, null, ( int ) SpecialRole.AllUnAuthenticatedUsers, "C16D29ED-3FE9-4C63-B495-F4FCDD100B4D" );
        }
        else
        {
            RockMigrationHelper.AddPage( true, null, LayoutGuid, "Chat", "", pageGuid, "ti ti-messages" );
            RockMigrationHelper.AddSecurityAuthForPage( pageGuid, 0, Authorization.VIEW, true, null, ( int ) SpecialRole.AllAuthenticatedUsers, "82D31AC9-BA1C-406D-9113-C1D7BF47DDF1" );
            RockMigrationHelper.AddSecurityAuthForPage( pageGuid, 1, Authorization.VIEW, false, null, ( int ) SpecialRole.AllUsers, "61A67F62-9A94-4B77-A685-4DD384B9A156" );
        }

        if ( !existing.HasValue )
        {
            const string chatType = "Rock.Blocks.Communication.Chat.ChatShell";
            RockMigrationHelper.UpdateEntityType( chatType, "Chat", chatType + ", Rock.Blocks", false, false, "31F2556F-3BF1-4D8A-85B5-D6B3DD3646B6" );
            RockMigrationHelper.AddOrUpdateEntityBlockType( "Chat", "Chat for the person signed in.", chatType, "Communication > Chat", ChatBlockTypeGuid );
            RockMigrationHelper.AddBlock( true, pageGuid, "", ChatBlockTypeGuid, "Chat", "Main", "", "", 0, "7DF16076-8162-4D8F-8999-2D24D1A6DF60" );
        }

        // Prefer the chat page's own route. Only a previously staged chat
        // can take over an intro route. A new install leaves a church's
        // existing content (including Stream chat) at its original address.
        var routeGuid = SqlScalar( $@"
SELECT TOP 1 r.[Guid] FROM [PageRoute] r
JOIN [Page] p ON p.[Id] = r.[PageId]
WHERE r.[Route] = 'chat'
ORDER BY CASE WHEN p.[Guid] = '{pageGuid}' THEN 0 ELSE 1 END, r.[Id]" ) as Guid?;
        if ( !routeGuid.HasValue || existing.HasValue )
        {
            RockMigrationHelper.AddOrUpdatePageRoute( pageGuid, "chat", routeGuid?.ToString() ?? "F2268A12-159F-464D-BDEA-FE428101C887" );
        }

        return pageGuid;
    }
}
