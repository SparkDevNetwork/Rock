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
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Routing;

using Rock.Communication.Chat.Platform.Doors;
using Rock.Configuration;
using Rock.Model;
using Rock.Security;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// The one rule for an address an administrator has chat lead people to: a web address, or a
    /// path of this Rock. Asked as it is saved, and again each time it is read, since settings can be
    /// written past the screen.
    /// </summary>
    internal static class ChatLinkAddress
    {
        /// <summary>
        /// The longest address kept.
        /// </summary>
        internal const int MaxLength = 500;

        /// <summary>
        /// Written in an address as {PersonGuid}, for the Guid of the person it leads to.
        /// </summary>
        internal const string PersonGuidName = "PersonGuid";

        /// <summary>
        /// Written in an address as {PersonId}, for the Id of the person it leads to.
        /// </summary>
        internal const string PersonIdName = "PersonId";

        private static readonly Regex NameInBraces = new Regex( @"\{[^{}]*\}", RegexOptions.Compiled );

        /// <summary>
        /// Says why an address cannot be used.
        /// </summary>
        /// <param name="address">The address as typed.</param>
        /// <param name="names">The names it may hold in braces, one of which it then has to, or none.</param>
        /// <returns>A sentence for the administrator, or null where it can be used.</returns>
        internal static string WhyNot( string address, params string[] names )
        {
            var text = address?.Trim();
            if ( string.IsNullOrEmpty( text ) )
            {
                return "Enter an address.";
            }

            if ( text.Length > MaxLength )
            {
                return $"An address can have at most {MaxLength} characters.";
            }

            var unknown = NameInBraces.Matches( text ).Cast<Match>()
                .Select( match => match.Value )
                .FirstOrDefault( name => !names.Contains( name.Trim( '{', '}' ), StringComparer.OrdinalIgnoreCase ) );
            if ( unknown != null )
            {
                return $"Chat does not know {unknown} in an address.";
            }

            if ( names.Any() && !names.Any( name => text.IndexOf( "{" + name + "}", StringComparison.OrdinalIgnoreCase ) >= 0 ) )
            {
                return $"Write {string.Join( " or ", names.Select( name => "{" + name + "}" ) )} where the person goes, or everyone's leads to the same page.";
            }

            return TryParse( Fill( text, names.ToDictionary( name => name, name => "1" ) ), out _ ) && !HasNameInHost( text )
                ? null
                : "An address has to start with https://, http:// or one /, with no spaces.";
        }

        /// <summary>
        /// The address for one viewer, or null where it cannot be used or leads to a page of this Rock
        /// that the viewer may not view.
        /// </summary>
        /// <param name="address">The address as stored.</param>
        /// <param name="viewer">The person it is given to, or null for nobody signed in.</param>
        /// <param name="values">What the names in braces stand for, or null where it may hold none.</param>
        /// <returns>A whole web address, or a path of this Rock as it was typed.</returns>
        internal static string Read( string address, Person viewer, IDictionary<string, string> values = null )
        {
            return ReadAll( new[] { (address, values) }, viewer ).Single().Url;
        }

        /// <summary>
        /// Reads the addresses of one answer together, so that what they need of the database is asked
        /// for once.
        /// </summary>
        /// <param name="addresses">The addresses as stored, each with what its names in braces stand for, or null where it may hold none.</param>
        /// <param name="viewer">The person they are given to, or null for nobody signed in.</param>
        /// <returns>For each address in order what <see cref="Read"/> says, and the pages of this Rock it may open.</returns>
        internal static List<(string Url, List<int> PageIds)> ReadAll( IEnumerable<(string Address, IDictionary<string, string> Values)> addresses, Person viewer )
        {
            var read = addresses.Select( link =>
            {
                Uri uri = null;
                var text = WhyNot( link.Address, link.Values?.Keys.ToArray() ?? new string[0] ) == null ? Fill( link.Address.Trim(), link.Values ) : null;

                return text != null && TryParse( text, out uri ) ? (Text: text, Uri: uri, Path: PathInRock( uri )) : (Text: null, Uri: null, Path: null);
            } ).ToList();

            var shortLinks = new ShortLinks();
            shortLinks.Load( read.Select( link => link.Path ) );

            // Written out as an address must be, so a letter such as ü does not make it look like a path.
            return read
                .Select( link =>
                {
                    var pageIds = new List<int>();
                    var url = link.Uri == null || !MayOpen( link.Uri, link.Path, viewer, shortLinks, pageIds ) ? null
                        : link.Uri.IsAbsoluteUri ? link.Uri.AbsoluteUri
                        : link.Text;

                    return (url, pageIds);
                } )
                .ToList();
        }

        /// <summary>
        /// Puts the values in the place of their names.
        /// </summary>
        private static string Fill( string text, IDictionary<string, string> values )
        {
            foreach ( var value in values ?? new Dictionary<string, string>() )
            {
                text = Regex.Replace( text, Regex.Escape( "{" + value.Key + "}" ), Uri.EscapeDataString( value.Value ), RegexOptions.IgnoreCase );
            }

            return text;
        }

        /// <summary>
        /// Whether a name in braces stands where the site is named. That would send each person
        /// to a site of their own.
        /// </summary>
        private static bool HasNameInHost( string text )
        {
            var start = text.IndexOf( "://", StringComparison.Ordinal );
            if ( text[0] == '/' || start < 0 )
            {
                return false;
            }

            var end = text.IndexOfAny( new[] { '/', '?', '#' }, start + 3 );

            return ( end < 0 ? text : text.Substring( 0, end ) ).Contains( "{" );
        }

        /// <summary>
        /// Reads a filled in address, which is one of the two kinds or nothing.
        /// </summary>
        private static bool TryParse( string text, out Uri uri )
        {
            uri = null;

            // A browser reads a backslash as a slash and drops a tab or a line end, so neither can be
            // judged by what is written.
            if ( text.Any( c => char.IsWhiteSpace( c ) || char.IsControl( c ) || char.GetUnicodeCategory( c ) == System.Globalization.UnicodeCategory.Format || c == '\\' || c == '{' || c == '}' ) )
            {
                return false;
            }

            if ( text.StartsWith( "/", StringComparison.Ordinal ) )
            {
                return !text.StartsWith( "//", StringComparison.Ordinal ) && Uri.TryCreate( text, UriKind.Relative, out uri );
            }

            var isWeb = text.StartsWith( "https://", StringComparison.OrdinalIgnoreCase ) || text.StartsWith( "http://", StringComparison.OrdinalIgnoreCase );

            return isWeb && Uri.TryCreate( text, UriKind.Absolute, out uri ) && uri.Host.Length > 0 && uri.UserInfo.Length == 0;
        }

        /// <summary>
        /// Whether an address may be given to a person: anything outside this Rock, and here what is
        /// no page, such as a file, or a page they may view.
        /// </summary>
        /// <param name="uri">The address.</param>
        /// <param name="path">Its path in this Rock, or null where it is outside.</param>
        /// <param name="viewer">The person, or null for nobody signed in.</param>
        /// <param name="shortLinks">The short links of this Rock.</param>
        /// <param name="opens">Is given the pages it leads to that were judged.</param>
        /// <param name="shortLinksLeft">How many more short links it may lead through, so that two never lead to each other for good.</param>
        /// <returns>True when it may be given.</returns>
        private static bool MayOpen( Uri uri, string path, Person viewer, ShortLinks shortLinks, List<int> opens, int shortLinksLeft = 3 )
        {
            if ( path == null )
            {
                return true;
            }

            // A web server takes neither as written, so what would open cannot be judged.
            if ( path.Any( char.IsControl ) || path.Split( '/' ).Any( part => part == "." || part == ".." ) )
            {
                return false;
            }

            // A short link is judged by where it leads. Which one opens depends on the site, and so
            // does whether a page of the same path does, so all of them must allow it.
            var isKept = shortLinks.At( path ).Any( shortLink => shortLinksLeft == 0
                || !TryParse( shortLink.GetCurrentUrl(), out var leadsTo )
                || !MayOpen( leadsTo, PathInRock( leadsTo ), viewer, shortLinks, opens, shortLinksLeft - 1 ) );
            if ( isKept )
            {
                return false;
            }

            var pageIds = PageIdsAt( path, uri );
            opens.AddRange( pageIds ?? new List<int>() );

            // Where sites share a route, which page opens depends on the site, so all of them must
            // allow it.
            return pageIds == null
                || ( pageIds.Any() && pageIds.All( id => PageCache.Get( id )?.IsAuthorized( Authorization.VIEW, viewer ) == true ) );
        }

        /// <summary>
        /// The hosts this Rock answers on.
        /// </summary>
        internal static ISet<string> OwnHosts()
        {
            return ChatProfileHtml.SiteHostsOf(
                new[] { GlobalAttributesCache.Value( "PublicApplicationRoot" ), GlobalAttributesCache.Value( "InternalApplicationRoot" ) },
                SiteCache.GetAllActiveSites().SelectMany( site => site.SiteDomainNames ?? Enumerable.Empty<string>() ) );
        }

        /// <summary>
        /// The path below the folder Rock is in, as Rock receives it: the web server has read its
        /// percent codes by then, and takes a backslash for a slash.
        /// </summary>
        /// <param name="uri">An address, or a path of this Rock.</param>
        /// <returns>The path without a slash at either end, or null where it is outside that folder or this Rock.</returns>
        private static string PathInRock( Uri uri )
        {
            // Rock answers as a site on every host its domain is part of, such as staff.church.org for
            // church.org, so a host is asked for as a request's is.
            if ( uri.IsAbsoluteUri && !OwnHosts().Contains( uri.Host ) && SiteCache.GetSiteByDomain( uri.Host ) == null )
            {
                return null;
            }

            var whole = uri.IsAbsoluteUri ? uri : new Uri( new Uri( "http://localhost" ), uri );
            var path = Uri.UnescapeDataString( whole.AbsolutePath ).Replace( '\\', '/' ).EnsureTrailingForwardslash();
            var folder = RockApp.Current.HostingSettings.VirtualRootPath.EnsureTrailingForwardslash();

            return path.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) ? path.Substring( folder.Length ).Trim( '/' ) : null;
        }

        /// <summary>
        /// The pages an address of this Rock may open.
        /// </summary>
        /// <param name="path">Its path below the folder Rock is in.</param>
        /// <param name="uri">The address, for the site it is on.</param>
        /// <returns>The pages' ids, or null where no page is behind the address.</returns>
        private static List<int> PageIdsAt( string path, Uri uri )
        {
            // Matched here rather than by the collection, which first asks whether the path is a file and
            // throws for one Windows cannot name, such as one that ends in a dot.
            RouteData route;
            using ( RouteTable.Routes.GetReadLock() )
            {
                var request = new RequestedPath( path );
                route = RouteTable.Routes.Select( candidate => candidate.GetRouteData( request ) ).FirstOrDefault( match => match != null );
            }

            if ( route == null )
            {
                return null;
            }

            if ( route.Values["PageId"] != null )
            {
                return new List<int> { route.Values["PageId"].ToString().AsInteger() };
            }

            if ( route.DataTokens?["PageRoutes"] is List<PageAndRouteId> pages )
            {
                return pages.Select( page => page.PageId ).ToList();
            }

            // The root of a site opens its first page.
            return ( route.Route as Route )?.Url.IsNullOrWhiteSpace() == true
                ? new List<int> { SiteAt( uri )?.DefaultPageId ?? 0 }
                : null;
        }

        /// <summary>
        /// The site that answers on the host an address names, or for a path on the public one, as
        /// Rock picks it: its internal site where no site has the host.
        /// </summary>
        private static SiteCache SiteAt( Uri uri )
        {
            var host = uri.IsAbsoluteUri || Uri.TryCreate( GlobalAttributesCache.Value( "PublicApplicationRoot" ), UriKind.Absolute, out uri ) ? uri.Host : null;

            return ( host == null ? null : SiteCache.GetSiteByDomain( host ) ) ?? SiteCache.Get( SystemGuid.Site.SITE_ROCK_INTERNAL.AsGuid() );
        }

        /// <summary>
        /// The short links of this Rock that one answer needs. They are not in a cache by their token,
        /// and a church may have a great many, so each is asked for once and all at once where it can be.
        /// </summary>
        private sealed class ShortLinks
        {
            // Compares two tokens as the database does.
            private readonly Dictionary<string, List<PageShortLinkCache>> _byToken = new Dictionary<string, List<PageShortLinkCache>>( StringComparer.InvariantCultureIgnoreCase );

            /// <summary>
            /// The short links a path may be, one for each site at most.
            /// </summary>
            /// <param name="path">A path below the folder Rock is in.</param>
            /// <returns>The short links, or none.</returns>
            public List<PageShortLinkCache> At( string path )
            {
                Load( new[] { path } );

                return _byToken.GetValueOrNull( path.TrimEnd( ' ' ) ) ?? new List<PageShortLinkCache>();
            }

            /// <summary>
            /// Looks up those of the paths that may be a short link and were not looked up yet.
            /// </summary>
            /// <param name="paths">Paths below the folder Rock is in, or null for one outside it.</param>
            public void Load( IEnumerable<string> paths )
            {
                var tokens = paths
                    .Where( path => path.IsNotNullOrWhiteSpace() && !path.Contains( "/" ) )
                    .Select( path => path.TrimEnd( ' ' ) )
                    .Distinct( _byToken.Comparer )
                    .Where( token => !_byToken.ContainsKey( token ) )
                    .ToList();
                if ( !tokens.Any() )
                {
                    return;
                }

                tokens.ForEach( token => _byToken[token] = new List<PageShortLinkCache>() );

                // Written out because the entity framework prepares a query with a list anew each time,
                // which takes some ten times as long as the query and is part of opening chat.
                var parameters = tokens.Select( ( token, index ) => new SqlParameter( "@t" + index, SqlDbType.NVarChar, MaxLength ) { Value = token } ).ToArray();
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var ids = rockContext.Database
                        .SqlQuery<int>( $"SELECT [Id] FROM [PageShortLink] WHERE [Token] IN ( {string.Join( ", ", parameters.Select( parameter => parameter.ParameterName ) )} )", parameters )
                        .ToList();

                    foreach ( var shortLink in PageShortLinkCache.GetMany( ids, rockContext ) )
                    {
                        _byToken.GetValueOrNull( shortLink.Token.TrimEnd( ' ' ) )?.Add( shortLink );
                    }
                }
            }
        }

        /// <summary>
        /// A request for a path, as routes are matched with it. Rock's own <see cref="RouteInfo"/>
        /// matches the path with its percent codes in it, where no route with a letter such as é is found.
        /// </summary>
        private sealed class RequestedPath : HttpContextBase
        {
            private readonly HttpRequestBase _request;

            private readonly IDictionary _items = new Dictionary<object, object>();

            public RequestedPath( string path )
            {
                _request = new PathRequest( path );
            }

            public override HttpRequestBase Request => _request;

            public override IDictionary Items => _items;

            private sealed class PathRequest : HttpRequestBase
            {
                private readonly string _path;

                public PathRequest( string path )
                {
                    _path = path;
                }

                public override string AppRelativeCurrentExecutionFilePath => "~/" + _path;

                public override string PathInfo => string.Empty;
            }
        }
    }
}
