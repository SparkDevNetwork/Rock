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
#if REVIEW_NETFRAMEWORK
// PageReference only builds breadcrumbs on .NET Framework so far.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Routing;
using System.Web.SessionState;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace Rock.Tests.Web;

/// <summary>
/// Tests the breadcrumb links that <see cref="PageReference"/> builds for the
/// pages above the current page.
/// </summary>
[TestClass]
public class PageReferenceBreadCrumbTests
{
    private const int HomePageId = 1;
    private const int ListPageId = 2;
    private const int DetailPageId = 3;

    /// <summary>
    /// The routes that were added by the test and must be removed again.
    /// </summary>
    private readonly List<RouteBase> _addedRoutes = new List<RouteBase>();

    /// <summary>
    /// Removes the routes that were added by the test.
    /// </summary>
    [TestCleanup]
    public void RemoveRoutes()
    {
        _addedRoutes.ForEach( r => RouteTable.Routes.Remove( r ) );
    }

    /// <summary>
    /// A parameter provided by a block is used in the link of the parent page
    /// that has it in a route.
    /// </summary>
    [TestMethod]
    public void ParentPageLink_UsesParameterProvidedByChildBlock()
    {
        var urls = GetBreadCrumbUrls( "groups/{GroupId}/list", new Dictionary<string, string> { ["GroupId"] = "7" } );

        Assert.AreEqual( "/groups/7/list", urls[ListPageId] );
    }

    /// <summary>
    /// The casing of the provided parameter does not have to match the route.
    /// </summary>
    [TestMethod]
    public void ParentPageLink_IgnoresCasingOfProvidedParameter()
    {
        var urls = GetBreadCrumbUrls( "groups/{GroupId}/list", new Dictionary<string, string> { ["groupid"] = "7" } );

        Assert.AreEqual( "/groups/7/list", urls[ListPageId] );
    }

    /// <summary>
    /// A page further up that does not use the parameter keeps its plain link.
    /// </summary>
    [TestMethod]
    public void AncestorPageLink_DoesNotGetParameterItHasNoRouteFor()
    {
        var urls = GetBreadCrumbUrls( "groups/{GroupId}/list", new Dictionary<string, string> { ["GroupId"] = "7" } );

        Assert.AreEqual( "/home", urls[HomePageId] );
    }

    /// <summary>
    /// A parent page keeps its plain link when only some of the parameters of
    /// its route are provided.
    /// </summary>
    [TestMethod]
    public void ParentPageLink_DoesNotUseParameterOfIncompleteRoute()
    {
        var urls = GetBreadCrumbUrls( "groups/{Action}/{GroupId}", new Dictionary<string, string> { ["GroupId"] = "7" } );

        Assert.AreEqual( "/page/2", urls[ListPageId] );
    }

    /// <summary>
    /// The parameters of the current request are not used for the parent page
    /// unless a block provides them. The same name can mean a different record
    /// on the parent page.
    /// </summary>
    [TestMethod]
    public void ParentPageLink_DoesNotUseRequestParameterThatWasNotProvided()
    {
        var urls = GetBreadCrumbUrls( "groups/{GroupId}/list", null );

        Assert.AreEqual( "/page/2", urls[ListPageId] );
    }

    /// <summary>
    /// The parameters a block provides do not change the breadcrumb of the
    /// page that the block is on.
    /// </summary>
    [TestMethod]
    public void CurrentPageLink_IsNotChangedByItsOwnBlock()
    {
        var urls = GetBreadCrumbUrls( "groups/{GroupId}/list", new Dictionary<string, string> { ["GroupId"] = "7" } );

        Assert.AreEqual( "/groups/99/detail", urls[DetailPageId] );
    }

    /// <summary>
    /// On a WebForms page, a link built from provided parameters is not saved in
    /// the session and then used again for a different record.
    /// </summary>
    [TestMethod]
    public void WebFormsParentPageLink_IsNotReusedForAnotherRecord()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddPages( rockContext, "groups/{GroupId}/list" );

        RunWithSession( () =>
        {
            ProvidingBlock.ProvidedParameters = new Dictionary<string, string> { ["GroupId"] = "7" };
            var firstUrls = GetPageUrls( new TestPage(), rockContext, DetailPageId, "7" );

            ProvidingBlock.ProvidedParameters = new Dictionary<string, string> { ["GroupId"] = "8" };
            var secondUrls = GetPageUrls( new TestPage(), rockContext, DetailPageId, "8" );

            Assert.AreEqual( "/groups/7/list", firstUrls[ListPageId] );
            Assert.AreEqual( "/groups/8/list", secondUrls[ListPageId] );
        } );
    }

    /// <summary>
    /// On a WebForms page, the saved link of a parent page that was visited is
    /// used instead of the provided parameters.
    /// </summary>
    [TestMethod]
    public void WebFormsParentPageLink_UsesSavedLinkOfVisitedPage()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddPages( rockContext, "groups/{GroupId}/list" );

        RunWithSession( () =>
        {
            ProvidingBlock.ProvidedParameters = new Dictionary<string, string> { ["GroupId"] = "7" };

            GetPageUrls( new TestPage(), rockContext, ListPageId, "5" );
            var urls = GetPageUrls( new TestPage(), rockContext, DetailPageId, "7" );

            Assert.AreEqual( "/groups/5/list", urls[ListPageId] );
        } );
    }

    /// <summary>
    /// Runs the action with an empty session on the current request.
    /// </summary>
    /// <param name="action">The action to run.</param>
    private static void RunWithSession( System.Action action )
    {
        var previousContext = HttpContext.Current;

        try
        {
            var context = new HttpContext( new HttpRequest( string.Empty, "http://localhost/", string.Empty ), new HttpResponse( TextWriter.Null ) );
            var session = new HttpSessionStateContainer( "test", new SessionStateItemCollection(), new HttpStaticObjectsCollection(), 20, true, HttpCookieMode.UseCookies, SessionStateMode.InProc, false );

            SessionStateUtility.AddHttpSessionStateToContext( context, session );
            HttpContext.Current = context;

            action();
        }
        finally
        {
            HttpContext.Current = previousContext;
        }
    }

    /// <summary>
    /// Gets the breadcrumb links when viewing the detail page with a GroupId of 99.
    /// </summary>
    /// <param name="listRoute">The route of the list page.</param>
    /// <param name="providedParameters">The additional parameters provided by the block on the detail page.</param>
    /// <returns>The link of the page breadcrumb, by page identifier.</returns>
    private Dictionary<int, string> GetBreadCrumbUrls( string listRoute, Dictionary<string, string> providedParameters )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        ProvidingBlock.ProvidedParameters = providedParameters;
        AddPages( rockContext, listRoute );

        return GetPageUrls( null, rockContext, DetailPageId, "99" );
    }

    /// <summary>
    /// Gets the breadcrumb links when viewing a page.
    /// </summary>
    /// <param name="rockPage">The WebForms page handling the request, or <c>null</c> when it is not a WebForms page.</param>
    /// <param name="rockContext">The context that contains the pages.</param>
    /// <param name="pageId">The identifier of the page being viewed.</param>
    /// <param name="groupId">The GroupId parameter of the request.</param>
    /// <returns>The link of the page breadcrumb, by page identifier.</returns>
    private static Dictionary<int, string> GetPageUrls( RockPage rockPage, RockContext rockContext, int pageId, string groupId )
    {
        var page = PageCache.Get( pageId, rockContext );
        var pageReference = new PageReference( pageId, 0, new Dictionary<string, string> { ["GroupId"] = groupId } );

        return PageReference.GetBreadCrumbPageReferences( rockPage, page, pageReference, null )
            .ToDictionary( r => r.PageId, r => r.BreadCrumbs.Single().Url );
    }

    /// <summary>
    /// Adds the home, list and detail pages, with the providing block on the detail page.
    /// </summary>
    /// <param name="rockContext">The context to add the pages to.</param>
    /// <param name="listRoute">The route of the list page.</param>
    private void AddPages( RockContext rockContext, string listRoute )
    {
        var site = new Site
        {
            Id = 1,
            Name = "Site",
            SiteDomains = new List<SiteDomain> { new SiteDomain { Domain = "rock.example" } }
        };

        rockContext.Set<Site>().Add( site );
        rockContext.Set<Layout>().Add( new Layout { Id = 1, SiteId = site.Id, Site = site, Name = "Layout", FileName = "FullWidth" } );

        AddPage( rockContext, HomePageId, null, "home" );
        AddPage( rockContext, ListPageId, HomePageId, listRoute );
        AddPage( rockContext, DetailPageId, ListPageId, "groups/{GroupId}/detail" );

        var blockType = new BlockType
        {
            Id = 1,
            Name = "Providing Block",
            EntityTypeId = EntityTypeCache.Get<ProvidingBlock>( true, rockContext ).Id
        };

        rockContext.Set<BlockType>().Add( blockType );
        rockContext.Set<Block>().Add( new Block
        {
            Id = 1,
            BlockTypeId = blockType.Id,
            BlockType = blockType,
            PageId = DetailPageId
        } );
    }

    /// <summary>
    /// Adds a page that shows its name in the breadcrumbs.
    /// </summary>
    /// <param name="rockContext">The context to add the page to.</param>
    /// <param name="pageId">The identifier of the page and its route.</param>
    /// <param name="parentPageId">The identifier of the parent page.</param>
    /// <param name="route">The route of the page.</param>
    private void AddPage( RockContext rockContext, int pageId, int? parentPageId, string route )
    {
        rockContext.Set<Page>().Add( new Page
        {
            Id = pageId,
            ParentPageId = parentPageId,
            LayoutId = 1,
            PageTitle = $"Page {pageId}",
            BreadCrumbDisplayName = true,
            PageRoutes = new List<PageRoute> { new PageRoute { Id = pageId, PageId = pageId, Route = route } }
        } );

        var tableRoute = new Route( route, null )
        {
            DataTokens = new RouteValueDictionary
            {
                ["PageRoutes"] = new List<PageAndRouteId> { new PageAndRouteId { PageId = pageId, RouteId = pageId } }
            }
        };

        RouteTable.Routes.Add( tableRoute );
        _addedRoutes.Add( tableRoute );
    }

    /// <summary>
    /// A WebForms page without any content.
    /// </summary>
    private class TestPage : RockPage
    {
    }

    /// <summary>
    /// A block that only provides parameters for the parent pages.
    /// </summary>
    public class ProvidingBlock : IBreadCrumbBlock
    {
        /// <summary>
        /// The parameters to provide.
        /// </summary>
        public static Dictionary<string, string> ProvidedParameters { get; set; }

        /// <inheritdoc/>
        public BreadCrumbResult GetBreadCrumbs( PageReference pageReference )
        {
            return new BreadCrumbResult { AdditionalParameters = ProvidedParameters };
        }
    }
}
#endif
