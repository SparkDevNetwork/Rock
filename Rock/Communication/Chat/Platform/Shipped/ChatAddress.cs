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
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Routing;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Model;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Shipped
{
    /// <summary>
    /// Where chat is found: the page that holds it, that page's address, and every link to it. An
    /// address somebody else holds is never taken.
    /// </summary>
    internal static class ChatAddress
    {
        internal const string SiteGuid = "66784033-2604-45DD-B2A8-847AA31B9A9B";
        internal const string ChatPageGuid = "8DB11E0C-AD1F-4EF2-9C7E-542D720A8AFC";
        internal const string LoginPageGuid = "53916EE6-9C7D-42A6-B8E7-C546E580055D";
        internal const string ChatRouteGuid = "F2268A12-159F-464D-BDEA-FE428101C887";
        internal const string LoginRouteGuid = "2470CB0E-3D72-44B4-BEFE-A995B84AD175";

        /// <summary>
        /// The addresses chat asks for, best first.
        /// </summary>
        private static readonly ChatAddressPair[] _choices =
        {
            new ChatAddressPair( "chat", "chat/login" ),
            new ChatAddressPair( "rock-chat", "rock-chat/login" )
        };

        /// <summary>
        /// Gives chat's page and its sign-in page an address each, from the first pair of which nobody
        /// holds either. Where one of the two pages has an address already, whoever gave it, nothing is
        /// changed.
        /// </summary>
        /// <param name="context">The context to save in.</param>
        /// <returns>
        /// The addresses the pages have, or null where they have none: every pair is taken in part, or
        /// a page is missing. Chat is then reached by its page number.
        /// </returns>
        internal static ChatAddressPair Reserve( RockContext context )
        {
            var chatPage = new PageService( context ).Get( ChatPageGuid.AsGuid() );
            var loginPage = new PageService( context ).Get( LoginPageGuid.AsGuid() );
            if ( chatPage == null || loginPage == null )
            {
                return null;
            }

            var service = new PageRouteService( context );
            var own = service.Queryable().Where( r => r.PageId == chatPage.Id || r.PageId == loginPage.Id ).OrderBy( r => r.Id ).ToList();
            if ( own.Any() )
            {
                return new ChatAddressPair( own.FirstOrDefault( r => r.PageId == chatPage.Id )?.Route, own.FirstOrDefault( r => r.PageId == loginPage.Id )?.Route );
            }

            var variableRoutes = VariableRoutes( context );
            var free = _choices.FirstOrDefault( c => HolderOf( c.Chat, context, variableRoutes ) == null && HolderOf( c.Login, context, variableRoutes ) == null );
            if ( free == null )
            {
                return null;
            }

            // Not global, chat would answer only on a domain of its own site, which has none.
            var chatRoute = new PageRoute { PageId = chatPage.Id, Route = free.Chat, IsGlobal = true, IsSystem = true, Guid = ChatRouteGuid.AsGuid() };
            var loginRoute = new PageRoute { PageId = loginPage.Id, Route = free.Login, IsGlobal = true, IsSystem = true, Guid = LoginRouteGuid.AsGuid() };
            service.Add( chatRoute );
            service.Add( loginRoute );

            // Every server answers to the new addresses without a restart.
            context.ExecuteAfterCommit( PageRouteService.RefreshRouteTable );
            context.SaveChanges();

            var site = new SiteService( context ).Get( SiteGuid.AsGuid() );
            if ( site != null )
            {
                if ( site.DefaultPageId == chatPage.Id )
                {
                    site.DefaultPageRouteId = chatRoute.Id;
                }

                if ( site.LoginPageId == loginPage.Id )
                {
                    site.LoginPageRouteId = loginRoute.Id;
                }

                context.SaveChanges();
            }

            return free;
        }

        /// <summary>
        /// Who an address belongs to, on any site: a page or a short link that is not chat's own.
        /// </summary>
        /// <param name="route">The address, such as "chat/login".</param>
        /// <returns>The holder's Guid and name, or null where the address is free or chat's own.</returns>
        internal static ListItemBag HolderOf( string route )
        {
            using ( var context = new RockContext() )
            {
                return HolderOf( route, context );
            }
        }

        /// <inheritdoc cref="HolderOf(string)"/>
        /// <param name="route">The address, such as "chat/login".</param>
        /// <param name="context">The context to read with.</param>
        internal static ListItemBag HolderOf( string route, RockContext context )
        {
            return HolderOf( route, context, VariableRoutes( context ) );
        }

        private static ListItemBag HolderOf( string route, RockContext context, List<(string Route, ListItemBag Page)> variableRoutes )
        {
            var address = route.Trim( '/', ' ' );
            var first = address.Split( '/' )[0];
            var request = new RouteInfo.InternalHttpContext( new Uri( "http://localhost/" + address ), "/" );

            var holder = OthersRoutes( context, r => r.Route.Contains( first ) )
                .Concat( variableRoutes )
                .FirstOrDefault( r => Answers( r.Route, request ) )
                .Page;

            if ( holder != null )
            {
                return holder;
            }

            // Rock looks for a page's address first, so chat's would silently win over the short link.
            var link = new PageShortLinkService( context ).Queryable()
                .Where( l => l.Token == address )
                .Select( l => new { l.Guid, l.Token } )
                .FirstOrDefault();

            return link == null ? null : new ListItemBag { Value = link.Guid.ToString(), Text = link.Token, Category = "Short Link" };
        }

        /// <summary>
        /// The routes with a variable in them, any of which may answer an address without sharing a
        /// word with it. The same for every address, so they are read once for all that are asked about.
        /// </summary>
        private static List<(string Route, ListItemBag Page)> VariableRoutes( RockContext context )
        {
            return OthersRoutes( context, r => r.Route.Contains( "{" ) );
        }

        /// <summary>
        /// Routes to pages that are not chat's own, on web sites, since Rock answers only to those.
        /// </summary>
        private static List<(string Route, ListItemBag Page)> OthersRoutes( RockContext context, Expression<Func<PageRoute, bool>> which )
        {
            var own = new[] { ChatPageGuid.AsGuid(), LoginPageGuid.AsGuid() };

            return new PageRouteService( context ).Queryable()
                .Where( which )
                .Where( r => !own.Contains( r.Page.Guid ) && r.Page.Layout.Site.SiteType == SiteType.Web )
                .OrderBy( r => r.Id )
                .Select( r => new { r.Route, r.Page.Guid, r.Page.InternalName } )
                .ToList()
                .Select( r => (r.Route, new ListItemBag { Value = r.Guid.ToString(), Text = r.InternalName, Category = "Page" }) )
                .ToList();
        }

        /// <summary>
        /// Whether a page's route answers a request, as ASP.NET matches it once Rock has registered it.
        /// One made of variables alone answers every address there is and was never meant for this one,
        /// so it holds none.
        /// </summary>
        private static bool Answers( string route, HttpContextBase request )
        {
            if ( Regex.Replace( route, @"\{[^}]*\}|/", string.Empty ).IsNullOrWhiteSpace() )
            {
                return false;
            }

            try
            {
                return new Route( route, null ).GetRouteData( request ) != null;
            }
            catch ( ArgumentException )
            {
                // Not a route ASP.NET knows, so nothing answers to it.
                return false;
            }
        }

        /// <summary>
        /// The page that holds chat: the one staff chose, or the one chat ships.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="isChosenPageGone">Whether staff chose a page that was deleted since, so that the answer is not their choice.</param>
        /// <returns>The page, or null where there is none at all.</returns>
        internal static PageCache Page( ChatPlatformConfiguration configuration, out bool isChosenPageGone )
        {
            return Page( configuration, null, out isChosenPageGone );
        }

        /// <inheritdoc cref="Page(ChatPlatformConfiguration, out bool)"/>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="context">The context to read with, or null for one of its own.</param>
        /// <param name="isChosenPageGone">Whether staff chose a page that was deleted since, so that the answer is not their choice.</param>
        internal static PageCache Page( ChatPlatformConfiguration configuration, RockContext context, out bool isChosenPageGone )
        {
            var chosen = configuration.ChatPageGuid.HasValue ? PageCache.Get( configuration.ChatPageGuid.Value, context ) : null;
            isChosenPageGone = configuration.ChatPageGuid.HasValue && chosen == null;

            if ( chosen != null )
            {
                return chosen;
            }

            var shipped = PageCache.Get( ChatPageGuid.AsGuid(), context );
            if ( shipped != null )
            {
                return shipped;
            }

            // An earlier preview could put chat on a page that was there before, which its site names.
            var firstPageId = SiteCache.Get( SiteGuid.AsGuid(), context )?.DefaultPageId;

            return firstPageId.HasValue ? PageCache.Get( firstPageId.Value, context ) : null;
        }

        /// <summary>
        /// The address a link opens.
        /// </summary>
        /// <param name="link">The link.</param>
        /// <returns>The address, or null where there is no page, or a link read away from Rock and no public address set.</returns>
        internal static string Url( ChatLink link )
        {
            if ( link.Page == null )
            {
                return null;
            }

            var url = new PageReference( link.Page.Id, 0, link.Parameters ?? new Dictionary<string, string>() ).BuildUrl();

            return link.IsPublic ? ChatSessionHelper.ToPublicUrl( GlobalAttributesCache.Value( "PublicApplicationRoot" ), url ) : url;
        }
    }

    /// <summary>
    /// The address of chat's page and that of its sign-in page, as routes. Taken together or not at all.
    /// </summary>
    internal sealed class ChatAddressPair
    {
        public ChatAddressPair( string chat, string login )
        {
            Chat = chat;
            Login = login;
        }

        /// <summary>
        /// The address of the page that holds chat, or null where staff took it away.
        /// </summary>
        public string Chat { get; }

        /// <summary>
        /// The address of the page to sign in on, or null where staff took it away.
        /// </summary>
        public string Login { get; }
    }

    /// <summary>
    /// A link to one of chat's pages.
    /// </summary>
    internal sealed class ChatLink
    {
        /// <summary>
        /// The page the link opens.
        /// </summary>
        public PageCache Page { get; set; }

        /// <summary>
        /// What the page is told, or null for nothing.
        /// </summary>
        public Dictionary<string, string> Parameters { get; set; }

        /// <summary>
        /// Whether the link is read away from Rock, as in an email, and so needs the public address.
        /// </summary>
        public bool IsPublic { get; set; }
    }
}
