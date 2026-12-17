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
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Routing;

using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
using Rock.Data.Migrations;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks;

/// <summary>
/// Checks the chat site on an installation that also serves other sites.
/// </summary>
[TestClass]
public class ChatSiteTests : DatabaseTestsBase
{
    [TestMethod]
    public void AnonymousChatRequestOnSharedHostReturnsThroughChatLogin()
    {
        using var context = new RockContext();
        var routes = new PageRouteService( context ).Queryable();
        var chat = routes.Single( r => r.Route == "chat" );
        var login = routes.Single( r => r.Route == "chat/login" );
        var page = PageCache.Get( chat.PageId );
        var site = page.Layout.Site;
        Assert.IsTrue( chat.IsGlobal && login.IsGlobal );
        Assert.AreEqual( "Chat", site.Theme );
        Assert.AreEqual( page.Id, site.DefaultPageId );
        Assert.AreEqual( login.PageId, site.LoginPageId );
        Assert.IsFalse( page.IncludeAdminFooter );
        Assert.IsFalse( page.IsAuthorized( Authorization.VIEW, null ) );
        Assert.IsTrue( PageCache.Get( login.PageId ).IsAuthorized( Authorization.VIEW, null ) );

        // ASP.NET normally registers this route during startup. Use the migrated
        // route and the same redirect decision RockPage makes for a denied view.
        var registered = new RouteCollection();
        registered.AddPageRoute( login.Route, new PageAndRouteId { PageId = login.PageId, RouteId = login.Id } );
        var route = registered.Single();
        var previous = HttpContext.Current;
        RouteTable.Routes.Add( route );
        try
        {
            HttpContext.Current = new HttpContext( new HttpRequest( "", "https://church.example/chat", "" ), new HttpResponse( new StringWriter() ) );
            var request = new RockRequestContext();
            request.SetPersonSession( null );
            request.PrepareRequestForPage( page );
            var redirect = RockPageHelper.GetLoginPageUrl( request );
            StringAssert.StartsWith( redirect, "/chat/login?returnurl=" );
            var query = HttpUtility.ParseQueryString( redirect.Substring( redirect.IndexOf( '?' ) + 1 ) );
            Assert.AreEqual( "/chat", HttpUtility.UrlDecode( query["returnurl"] ) );
        }
        finally
        {
            HttpContext.Current = previous;
            RouteTable.Routes.Remove( route );
        }
    }

    [TestMethod]
    public void ExistingChatKeepsItsOwnRouteEvenWhenAnotherSiteRegisteredFirst()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var migration = new AddChatSite { Connection = connection, Transaction = transaction };
        var pageId = ( int ) migration.SqlScalar( "SELECT [PageId] FROM [PageRoute] WHERE [Route] = 'chat'" );
        migration.Sql( $@"
UPDATE [Site] SET [DefaultPageId] = NULL WHERE [DefaultPageId] = {pageId};
UPDATE [PageRoute] SET [PageId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '{SystemGuid.Page.EXTERNAL_HOMEPAGE}'),
    [IsGlobal] = 0 WHERE [Route] = 'chat';
INSERT INTO [PageRoute] ([Guid], [PageId], [Route], [IsSystem], [IsGlobal]) VALUES (NEWID(), {pageId}, 'chat', 0, 0);" );

        migration.Up();

        Assert.AreEqual( 1, migration.SqlScalar( $"SELECT COUNT(*) FROM [PageRoute] WHERE [Route] = 'chat' AND [PageId] = {pageId} AND [IsGlobal] = 1" ) );
        Assert.AreEqual( 1, migration.SqlScalar( $"SELECT COUNT(*) FROM [PageRoute] WHERE [Route] = 'chat' AND [PageId] <> {pageId} AND [IsGlobal] = 0" ) );
    }

    [TestMethod]
    public void NewChatLeavesStreamChatRouteAlone()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var migration = new AddChatSite { Connection = connection, Transaction = transaction };
        var pageId = PrepareExistingPage( migration );
        migration.Sql( $@"UPDATE [Block] SET [BlockTypeId] = (SELECT [Id] FROM [BlockType] WHERE [Guid] = '723A3F70-87DC-4BA0-A6FB-0AC15B1865B0'),
    [Guid] = NEWID() WHERE [PageId] = {pageId};" );

        migration.Up();

        Assert.AreEqual( 1, migration.SqlScalar( "SELECT COUNT(*) FROM [PageRoute] WHERE [Route] = 'chat'" ) );
        Assert.AreEqual( pageId, migration.SqlScalar( "SELECT [PageId] FROM [PageRoute] WHERE [Route] = 'chat' AND [IsGlobal] = 0" ) );
        Assert.AreEqual( 1, migration.SqlScalar( $"SELECT COUNT(*) FROM [Site] WHERE [Theme] = 'Chat' AND [DefaultPageId] <> {pageId} AND [DefaultPageRouteId] IS NULL" ) );
    }

    [TestMethod]
    public void NewChatReusesAnEmptyPageWithTheRoute()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var migration = new AddChatSite { Connection = connection, Transaction = transaction };
        var pageId = PrepareExistingPage( migration );
        migration.Sql( $"DELETE FROM [Block] WHERE [PageId] = {pageId}" );

        migration.Up();

        Assert.AreEqual( pageId, migration.SqlScalar( "SELECT [DefaultPageId] FROM [Site] WHERE [Theme] = 'Chat'" ) );
        Assert.AreEqual( 1, migration.SqlScalar( $"SELECT COUNT(*) FROM [PageRoute] WHERE [Route] = 'chat' AND [PageId] = {pageId} AND [IsGlobal] = 1" ) );
        Assert.AreEqual( 1, migration.SqlScalar( $"SELECT COUNT(*) FROM [Block] WHERE [PageId] = {pageId}" ) );
    }

    [TestMethod]
    public void NewChatLeavesAnEmptyPageNamedChatWithoutTheRouteAlone()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var migration = new AddChatSite { Connection = connection, Transaction = transaction };
        var pageId = PrepareExistingPage( migration );
        migration.Sql( $@"DELETE FROM [Block] WHERE [PageId] = {pageId};
UPDATE [PageRoute] SET [Route] = 'other', [Guid] = NEWID() WHERE [PageId] = {pageId};" );

        migration.Up();

        Assert.AreEqual( 0, migration.SqlScalar( $"SELECT COUNT(*) FROM [Block] WHERE [PageId] = {pageId}" ) );
        Assert.AreEqual( 1, migration.SqlScalar( $"SELECT COUNT(*) FROM [PageRoute] WHERE [Route] = 'chat' AND [PageId] <> {pageId}" ) );
    }

    private static int PrepareExistingPage( AddChatSite migration )
    {
        // Reuse the test install's Chat page as the church's page before upgrade.
        var pageId = ( int ) migration.SqlScalar( "SELECT [PageId] FROM [PageRoute] WHERE [Route] = 'chat'" );
        migration.Sql( $@"
UPDATE [Site] SET [DefaultPageId] = NULL, [DefaultPageRouteId] = NULL WHERE [DefaultPageId] = {pageId};
UPDATE [Page] SET [Guid] = NEWID() WHERE [Id] = {pageId};
UPDATE [PageRoute] SET [Guid] = NEWID(), [IsGlobal] = 0 WHERE [PageId] = {pageId};" );
        return pageId;
    }

    private static SqlConnection OpenConnection()
    {
        var settings = new SqlConnectionStringBuilder( RockApp.Current.InitializationSettings.ConnectionString ) { TrustServerCertificate = true };
        var connection = new SqlConnection( settings.ConnectionString );
        connection.Open();
        return connection;
    }

    [TestMethod]
    public void UpgradeReusesStagedChatAndRouteWithoutTakingAnExistingLogin()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var migration = new AddChatSite { Connection = connection, Transaction = transaction };

        // Stand in for a staged staff page, an intro page at /chat and a
        // church-owned sign-in route. The transaction rolls back the fixture.
        var pageId = ( int ) migration.SqlScalar( "SELECT [PageId] FROM [PageRoute] WHERE [Route] = 'chat'" );
        var introId = ( int ) migration.SqlScalar( $"SELECT [Id] FROM [Page] WHERE [Guid] = '{SystemGuid.Page.EXTERNAL_HOMEPAGE}'" );
        migration.Sql( $@"
UPDATE [Site] SET [DefaultPageId] = NULL WHERE [DefaultPageId] = {pageId};
UPDATE p SET [Guid] = NEWID(), [LayoutId] = i.[LayoutId], [SiteId] = i.[SiteId], [IncludeAdminFooter] = 1
FROM [Page] p JOIN [Page] i ON i.[Id] = {introId} WHERE p.[Id] = {pageId};
UPDATE [Block] SET [Guid] = NEWID() WHERE [PageId] = {pageId};
UPDATE [PageRoute] SET [Guid] = NEWID(), [PageId] = {introId} WHERE [Route] IN ('chat', 'chat/login');
INSERT INTO [PageRoute] ([Guid], [PageId], [Route], [IsSystem], [IsGlobal]) VALUES (NEWID(), {pageId}, 'community-chat', 0, 0);
UPDATE [Auth] SET [SpecialRole] = 0, [GroupId] = (SELECT [Id] FROM [Group] WHERE [Guid] = '{SystemGuid.Group.GROUP_STAFF_MEMBERS}')
WHERE [EntityId] = {pageId} AND [EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Page')
AND [Action] = 'View' AND [SpecialRole] = {( int ) SpecialRole.AllAuthenticatedUsers};" );

        var routeId = migration.SqlScalar( "SELECT [Id] FROM [PageRoute] WHERE [Route] = 'chat'" );
        migration.Up();

        // The same page now owns /chat, as on a site that set it up directly.
        migration.Sql( $"UPDATE [Site] SET [DefaultPageId] = NULL WHERE [DefaultPageId] = {pageId}" );
        migration.Up();
        migration.Up();

        Assert.AreEqual( routeId, migration.SqlScalar( "SELECT [Id] FROM [PageRoute] WHERE [Route] = 'chat'" ) );

        Assert.AreEqual( pageId, migration.SqlScalar( "SELECT [PageId] FROM [PageRoute] WHERE [Route] = 'chat'" ) );
        Assert.AreEqual( pageId, migration.SqlScalar( "SELECT [PageId] FROM [PageRoute] WHERE [Route] = 'community-chat'" ) );
        Assert.AreEqual( introId, migration.SqlScalar( "SELECT [PageId] FROM [PageRoute] WHERE [Route] = 'chat/login'" ) );
        Assert.AreEqual( 1, migration.SqlScalar( $"SELECT COUNT(*) FROM [Block] WHERE [PageId] = {pageId}" ) );
        Assert.AreEqual( 1, migration.SqlScalar( $@"SELECT COUNT(*) FROM [Site] s JOIN [Page] p ON s.[Id] = p.[SiteId]
WHERE s.[DefaultPageId] = {pageId} AND p.[Id] = {pageId} AND p.[IncludeAdminFooter] = 0 AND s.[Theme] = 'Chat' AND s.[LoginPageRouteId] IS NULL" ) );
        Assert.AreEqual( 1, migration.SqlScalar( $@"SELECT COUNT(*) FROM [Auth] a JOIN [EntityType] t ON t.[Id] = a.[EntityTypeId]
JOIN [Group] g ON g.[Id] = a.[GroupId] WHERE a.[EntityId] = {pageId} AND t.[Name] = 'Rock.Model.Page'
AND a.[Action] = 'View' AND g.[Guid] = '{SystemGuid.Group.GROUP_STAFF_MEMBERS}' AND a.[AllowOrDeny] = 'A'" ) );
        Assert.AreEqual( 0, migration.SqlScalar( $@"SELECT COUNT(*) FROM [Auth] a JOIN [EntityType] t ON t.[Id] = a.[EntityTypeId]
WHERE a.[EntityId] = {pageId} AND t.[Name] = 'Rock.Model.Page' AND a.[Action] = 'View' AND a.[SpecialRole] = {( int ) SpecialRole.AllAuthenticatedUsers}" ) );
    }
}
