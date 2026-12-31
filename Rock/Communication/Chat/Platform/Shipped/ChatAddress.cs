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
using System.Data.Entity;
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
        internal const string LeaderboardPageGuid = "D3A0B2A6-5C0E-4B57-9A53-6F0C2E7B1D94";
        internal const string LeaderboardRouteGuid = "8B64F0D1-27CE-4A3B-B1E8-93D5C07A62EF";

        /// <summary>
        /// The public address Rock ships as its setting's default, which is no organization's own.
        /// </summary>
        private const string ShippedPublicRoot = "http://www.organization.com/";

        /// <summary>
        /// The addresses chat asks for, best first.
        /// </summary>
        private static readonly ChatAddressPair[] _choices =
        {
            new ChatAddressPair( "chat", "chat/login" ),
            new ChatAddressPair( "rock-chat", "rock-chat/login" )
        };

        /// <summary>
        /// The addresses the leaderboard's page asks for, best first. None is a bare word, which an
        /// organization may want for a leaderboard of its own.
        /// </summary>
        private static readonly string[] _leaderboardChoices = _choices.Select( c => c.Chat + "/leaderboard" ).ToArray();

        private static readonly Guid[] _shippedPages = { ChatPageGuid.AsGuid(), LoginPageGuid.AsGuid() };

        /// <summary>
        /// The first words of the addresses Rock registers for itself.
        /// </summary>
        private static readonly string[] _rocksOwn = { "api", "page" };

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

            var variableRoutes = VariableRoutes( context, _shippedPages );
            var free = _choices.FirstOrDefault( c => HolderOf( c.Chat, context, variableRoutes, _shippedPages ) == null && HolderOf( c.Login, context, variableRoutes, _shippedPages ) == null );
            if ( free == null )
            {
                return null;
            }

            Give( context, chatPage.Id, free.Chat, loginPage.Id, free.Login );

            return free;
        }

        /// <summary>
        /// Gives the leaderboard's page the first of its addresses that nobody holds. Where the page has
        /// an address already, whoever gave it, nothing is changed. It does not move when chat's own
        /// address changes, so a link to it that staff saved goes on working.
        /// </summary>
        /// <param name="context">The context to save in.</param>
        /// <returns>The address the page has, or null where every one is taken or the page is missing. It is then reached by its page number.</returns>
        internal static string ReserveLeaderboard( RockContext context )
        {
            var ownPages = new[] { LeaderboardPageGuid.AsGuid() };
            var page = new PageService( context ).Get( ownPages[0] );
            if ( page == null )
            {
                return null;
            }

            var service = new PageRouteService( context );
            var own = service.Queryable().Where( r => r.PageId == page.Id ).OrderBy( r => r.Id ).Select( r => r.Route ).FirstOrDefault();
            if ( own != null )
            {
                return own;
            }

            var variableRoutes = VariableRoutes( context, ownPages );
            var free = _leaderboardChoices.FirstOrDefault( route => HolderOf( route, context, variableRoutes, ownPages ) == null );
            if ( free == null )
            {
                return null;
            }

            AddRoute( service, page.Id, free, LeaderboardRouteGuid.AsGuid() );
            context.ExecuteAfterCommit( PageRouteService.RefreshRouteTable );
            context.SaveChanges();

            return free;
        }

        /// <summary>
        /// Adds a route under the Guid chat ships it with, or a new one where that is taken.
        /// </summary>
        private static PageRoute AddRoute( PageRouteService service, int pageId, string route, Guid guid )
        {
            // Not global, it would answer only on a domain of chat's own site, which has none.
            var added = new PageRoute { PageId = pageId, Route = route, IsGlobal = true, IsSystem = true, Guid = service.Queryable().Any( r => r.Guid == guid ) ? Guid.NewGuid() : guid };
            service.Add( added );

            return added;
        }

        /// <summary>
        /// Gives a page of chat that has no address its first, and its sign-in page one with it.
        /// </summary>
        private static void Give( RockContext context, int chatPageId, string chat, int? loginPageId, string login )
        {
            var service = new PageRouteService( context );
            var chatRoute = AddRoute( service, chatPageId, chat, ChatRouteGuid.AsGuid() );
            var loginRoute = loginPageId.HasValue ? AddRoute( service, loginPageId.Value, login, LoginRouteGuid.AsGuid() ) : null;

            // Every server answers to the new addresses without a restart.
            context.ExecuteAfterCommit( PageRouteService.RefreshRouteTable );
            context.SaveChanges();

            var site = new SiteService( context ).Get( SiteGuid.AsGuid() );
            if ( site != null )
            {
                if ( site.DefaultPageId == chatPageId )
                {
                    site.DefaultPageRouteId = chatRoute.Id;
                }

                if ( loginRoute != null && site.LoginPageId == loginPageId )
                {
                    site.LoginPageRouteId = loginRoute.Id;
                }

                context.SaveChanges();
            }
        }

        /// <summary>
        /// The address of the page that holds chat, as staff type it.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="context">The context to read with.</param>
        /// <returns>The address, or null where the page has none.</returns>
        internal static string Read( ChatPlatformConfiguration configuration, RockContext context )
        {
            return Own( configuration, context ).Chat?.Route;
        }

        /// <summary>
        /// Whether chat has another address than the first one it asks for, and could have that one.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="context">The context to read with.</param>
        /// <returns>True when it may be offered.</returns>
        internal static bool IsFirstChoiceFree( ChatPlatformConfiguration configuration, RockContext context )
        {
            var own = Own( configuration, context );
            var first = _choices[0].Chat;

            return own.PageId.HasValue && !IsSame( own.Chat?.Route, first ) && WhyNot( first, own, context ) == null;
        }

        /// <summary>
        /// Why chat's page cannot have an address.
        /// </summary>
        /// <param name="route">The address, without slashes around it.</param>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="context">The context to read with.</param>
        /// <returns>A sentence for whoever typed it, or null where the page can have it.</returns>
        internal static string WhyNot( string route, ChatPlatformConfiguration configuration, RockContext context )
        {
            return WhyNot( route, Own( configuration, context ), context );
        }

        /// <summary>
        /// Gives chat's page another address in place of the one it has, and moves its sign-in page's
        /// along where that one stands under it.
        /// </summary>
        /// <param name="route">The address, without slashes around it.</param>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="context">The context to save in.</param>
        /// <returns>Null, or why the page cannot have it, and then nothing is changed.</returns>
        internal static string Change( string route, ChatPlatformConfiguration configuration, RockContext context )
        {
            var own = Own( configuration, context, isToBeChanged: true );
            var refusal = WhyNot( route, own, context );
            if ( refusal != null || own.Chat?.Route == route )
            {
                return refusal;
            }

            if ( own.Chat == null )
            {
                Give( context, own.PageId.Value, route, own.FreeLoginPageId, LoginUnder( route ) );
                return null;
            }

            // Edited in place, so whatever names the route by its id, as chat's site does, follows.
            // An address the page also had is exchanged for the first, so both go on working.
            var other = own.All.FirstOrDefault( r => r != own.Chat && IsSame( r.Route, route ) );
            if ( other != null )
            {
                other.Route = own.Chat.Route;
            }

            own.Chat.Route = route;
            if ( own.LoginUnderChat != null )
            {
                own.LoginUnderChat.Route = LoginUnder( route );
            }

            context.ExecuteAfterCommit( PageRouteService.RefreshRouteTable );
            context.SaveChanges();

            return null;
        }

        private static string WhyNot( string route, OwnRoutes own, RockContext context )
        {
            if ( !own.PageId.HasValue )
            {
                return "Rock has no page for chat, so it cannot have an address.";
            }

            if ( !Regex.IsMatch( route, "^[A-Za-z0-9_-]+(/[A-Za-z0-9_-]+)*$" ) )
            {
                return "Enter an address of letters, numbers and dashes, such as chat.";
            }

            // Rock answers these itself, before any page.
            if ( _rocksOwn.Contains( route.Split( '/' )[0], StringComparer.OrdinalIgnoreCase ) )
            {
                return $"Rock itself uses /{route}. Choose another address.";
            }

            var pages = new List<Guid> { own.PageGuid };
            var wanted = new List<string> { route };
            if ( own.LoginUnderChat != null || own.FreeLoginPageId.HasValue )
            {
                pages.Add( LoginPageGuid.AsGuid() );
                wanted.Add( LoginUnder( route ) );
            }

            var variableRoutes = VariableRoutes( context, pages );
            foreach ( var address in wanted )
            {
                var holder = HolderOf( address, context, variableRoutes, pages );
                if ( holder != null )
                {
                    return holder.Category == "Page"
                        ? $"/{address} already opens the page {holder.Text}. Choose another address."
                        : $"/{address} is already a short link. Choose another address.";
                }
            }

            return null;
        }

        private static string LoginUnder( string route )
        {
            return route + "/login";
        }

        private static bool IsSame( string route, string other )
        {
            return string.Equals( route?.Trim( '/', ' ' ), other, StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// The routes of the page that holds chat, and what of its sign-in page's goes with them.
        /// </summary>
        /// <param name="configuration">The organization's chat settings.</param>
        /// <param name="context">The context to read with.</param>
        /// <param name="isToBeChanged">
        /// Whether the routes are read to be changed and saved. Otherwise they are read as stored now, not
        /// as this context saw them before somebody else's save.
        /// </param>
        private static OwnRoutes Own( ChatPlatformConfiguration configuration, RockContext context, bool isToBeChanged = false )
        {
            var page = Page( configuration, context, out _ );
            if ( page == null )
            {
                return new OwnRoutes { All = new List<PageRoute>() };
            }

            var routes = new PageRouteService( context ).Queryable();
            if ( !isToBeChanged )
            {
                routes = routes.AsNoTracking();
            }

            var own = new OwnRoutes
            {
                PageId = page.Id,
                PageGuid = page.Guid,
                All = routes.Where( r => r.PageId == page.Id ).OrderBy( r => r.Id ).ToList()
            };

            // A page staff chose for chat has a sign-in page of its own site's, which is not chat's.
            var loginPage = page.Guid == ChatPageGuid.AsGuid() ? new PageService( context ).Get( LoginPageGuid.AsGuid() ) : null;
            if ( loginPage != null )
            {
                var logins = routes.Where( r => r.PageId == loginPage.Id ).ToList();
                own.LoginUnderChat = own.Chat == null ? null : logins.FirstOrDefault( r => IsSame( r.Route, LoginUnder( own.Chat.Route.Trim( '/', ' ' ) ) ) );
                own.FreeLoginPageId = own.Chat == null && !logins.Any() ? loginPage.Id : ( int? ) null;
            }

            return own;
        }

        private sealed class OwnRoutes
        {
            public int? PageId { get; set; }

            public Guid PageGuid { get; set; }

            public List<PageRoute> All { get; set; }

            /// <summary>
            /// The route links are written with: the first the page was given.
            /// </summary>
            public PageRoute Chat => All.FirstOrDefault();

            /// <summary>
            /// The sign-in page's route, where it stands under chat's own.
            /// </summary>
            public PageRoute LoginUnderChat { get; set; }

            /// <summary>
            /// The sign-in page, where neither it nor chat has a route yet.
            /// </summary>
            public int? FreeLoginPageId { get; set; }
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
            return HolderOf( route, context, VariableRoutes( context, _shippedPages ), _shippedPages );
        }

        private static ListItemBag HolderOf( string route, RockContext context, List<(string Route, ListItemBag Page)> variableRoutes, IEnumerable<Guid> ownPages )
        {
            var address = route.Trim( '/', ' ' );
            var first = address.Split( '/' )[0];
            var request = new RouteInfo.InternalHttpContext( new Uri( "http://localhost/" + address ), "/" );

            var holder = OthersRoutes( context, ownPages, r => r.Route.Contains( first ) )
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
        private static List<(string Route, ListItemBag Page)> VariableRoutes( RockContext context, IEnumerable<Guid> ownPages )
        {
            return OthersRoutes( context, ownPages, r => r.Route.Contains( "{" ) );
        }

        /// <summary>
        /// Routes to pages that are not chat's own, on web sites, since Rock answers only to those.
        /// </summary>
        private static List<(string Route, ListItemBag Page)> OthersRoutes( RockContext context, IEnumerable<Guid> ownPages, Expression<Func<PageRoute, bool>> which )
        {
            return new PageRouteService( context ).Queryable()
                .Where( which )
                .Where( r => !ownPages.Contains( r.Page.Guid ) && r.Page.Layout.Site.SiteType == SiteType.Web )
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
        /// The page with the leaderboard chat ships.
        /// </summary>
        /// <param name="context">The context to read with, or null for one of its own.</param>
        /// <returns>The page, or null where it is gone.</returns>
        internal static PageCache LeaderboardPage( RockContext context )
        {
            return PageCache.Get( LeaderboardPageGuid.AsGuid(), context );
        }

        /// <summary>
        /// The organization's public address: the value stored, else the setting's default, where an
        /// organization may have put its own.
        /// </summary>
        /// <returns>The address, or null where nobody gave Rock one, so no link to chat can work away from Rock.</returns>
        internal static string PublicRoot()
        {
            var root = GlobalAttributesCache.Value( "PublicApplicationRoot" );

            return root.IsNullOrWhiteSpace() || root == ShippedPublicRoot ? null : root;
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

            return link.IsPublic ? ChatSessionHelper.ToPublicUrl( PublicRoot(), url ) : url;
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
