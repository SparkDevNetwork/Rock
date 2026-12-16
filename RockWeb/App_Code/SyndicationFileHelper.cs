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
using System.Net;
using System.Runtime.Caching;
using System.ServiceModel.Syndication;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Xml;
using System.Xml.Linq;

using Rock.Configuration;
using Rock.Web;
using Rock.Web.Cache;
using Rock;
using Rock.Utility.HtmlSanitization;

public class SyndicationFeedHelper
{
    #region Fields

    /// <summary>
    /// The keys that Rock adds to the feed dictionary itself. A feed can supply
    /// elements with these names, so they are removed before Rock adds its own.
    /// </summary>
    private static readonly string[] RockOwnedKeys = { "detailPageUrl", "articleHash", "DetailPageBaseUrl" };

    /// <summary>
    /// The feed keys whose values are URLs: the RSS link and comments elements,
    /// the url, href and src attributes of enclosure, media, image, Atom link
    /// and content elements, and the FeedBurner origLink and wfw commentRss
    /// elements. A key also matches after a namespace prefix ("feedburner_origLink").
    /// A permalink guid is handled as a URL too.
    /// </summary>
    private static readonly string[] UrlKeys = { "link", "url", "href", "comments", "src", "origLink", "commentRss" };

    /// <summary>
    /// The attribute of the span that holds the place of a video player while
    /// the rest of the value is sanitized.
    /// </summary>
    private const string EmbedPlaceholderAttribute = "data-rock-feed-embed";

    /// <summary>
    /// The sanitize options for feed content: the Simple preset plus the
    /// content elements feeds use (headings, lists, tables, images, audio and
    /// video). Rich is not used because feed content is written by another
    /// site, and Rich allows form controls, SVG, id, data-* and positional CSS
    /// meant for staff-authored templates. The span attribute is only for the
    /// embed placeholder. Other elements are unwrapped so their text and
    /// images stay (picture, font, ins, del); the sanitizer still removes
    /// script, style, iframe, form, svg and the like with their content.
    /// </summary>
    private static readonly HtmlSanitizeOptions FeedSanitizeOptions = new HtmlSanitizeOptions( HtmlSanitizeOptions.Simple )
        .AllowTag( "h1" )
        .AllowTag( "h2" )
        .AllowTag( "h3" )
        .AllowTag( "h4" )
        .AllowTag( "h5" )
        .AllowTag( "h6" )
        .AllowTag( "ul" )
        .AllowTag( "ol" )
        .AllowTag( "li" )
        .AllowTag( "dl" )
        .AllowTag( "dt" )
        .AllowTag( "dd" )
        .AllowTag( "section" )
        .AllowTag( "article" )
        .AllowTag( "header" )
        .AllowTag( "footer" )
        .AllowTag( "aside" )
        .AllowTag( "nav" )
        .AllowTag( "main" )
        .AllowTag( "figure" )
        .AllowTag( "figcaption" )
        .AllowTag( "time" )
        .AllowTag( "details" )
        .AllowTag( "summary" )
        .AllowTag( "hgroup" )
        .AllowTag( "table" )
        .AllowTag( "thead" )
        .AllowTag( "tbody" )
        .AllowTag( "tfoot" )
        .AllowTag( "tr" )
        .AllowTag( "th" )
        .AllowTag( "td" )
        .AllowTag( "caption" )
        .AllowTag( "colgroup" )
        .AllowTag( "col" )
        .AllowTag( "img" )
        .AllowTag( "video" )
        .AllowTag( "audio" )
        .AllowTag( "source" )
        .AllowTag( "track" )
        .AllowAttribute( "img", "src" )
        .AllowAttribute( "img", "alt" )
        .AllowAttribute( "img", "width" )
        .AllowAttribute( "img", "height" )
        .AllowAttribute( "img", "loading" )
        .AllowAttribute( "td", "colspan" )
        .AllowAttribute( "td", "rowspan" )
        .AllowAttribute( "td", "headers" )
        .AllowAttribute( "td", "scope" )
        .AllowAttribute( "td", "align" )
        .AllowAttribute( "td", "valign" )
        .AllowAttribute( "th", "colspan" )
        .AllowAttribute( "th", "rowspan" )
        .AllowAttribute( "th", "headers" )
        .AllowAttribute( "th", "scope" )
        .AllowAttribute( "th", "align" )
        .AllowAttribute( "th", "valign" )
        .AllowAttribute( "col", "span" )
        .AllowAttribute( "colgroup", "span" )
        .AllowAttribute( "ol", "start" )
        .AllowAttribute( "ol", "type" )
        .AllowAttribute( "ol", "reversed" )
        .AllowAttribute( "time", "datetime" )
        .AllowAttribute( "video", "src" )
        .AllowAttribute( "video", "poster" )
        .AllowAttribute( "video", "controls" )
        .AllowAttribute( "video", "width" )
        .AllowAttribute( "video", "height" )
        .AllowAttribute( "video", "preload" )
        .AllowAttribute( "video", "loop" )
        .AllowAttribute( "video", "muted" )
        .AllowAttribute( "video", "playsinline" )
        .AllowAttribute( "audio", "src" )
        .AllowAttribute( "audio", "controls" )
        .AllowAttribute( "audio", "preload" )
        .AllowAttribute( "audio", "loop" )
        .AllowAttribute( "audio", "muted" )
        .AllowAttribute( "source", "src" )
        .AllowAttribute( "source", "type" )
        .AllowAttribute( "track", "src" )
        .AllowAttribute( "track", "kind" )
        .AllowAttribute( "track", "srclang" )
        .AllowAttribute( "track", "label" )
        .AllowAttribute( "track", "default" )
        .AllowAttribute( "span", EmbedPlaceholderAttribute )
        .AllowCssProperty( "overflow" )
        .AllowCssProperty( "overflow-x" )
        .AllowCssProperty( "overflow-y" )
        .AllowCssProperty( "border-collapse" )
        .AllowCssProperty( "border-spacing" )
        .AllowCssProperty( "table-layout" )
        .AllowCssProperty( "caption-side" )
        .AllowCssProperty( "empty-cells" )
        .AllowCssProperty( "flex" )
        .AllowCssProperty( "flex-grow" )
        .AllowCssProperty( "flex-shrink" )
        .AllowCssProperty( "flex-basis" )
        .AllowCssProperty( "flex-direction" )
        .AllowCssProperty( "flex-wrap" )
        .AllowCssProperty( "justify-content" )
        .AllowCssProperty( "align-items" )
        .AllowCssProperty( "align-self" )
        .AllowCssProperty( "gap" )
        .AllowCssProperty( "row-gap" )
        .AllowCssProperty( "column-gap" )
        .AllowCssProperty( "order" )
        .SetDefaultRemovalMode( HtmlTagRemovalMode.Unwrap )
        .MakeReadOnly();

    /// <summary>
    /// The most video players kept in one value. Later iframes are removed.
    /// </summary>
    private const int MaxEmbedsPerValue = 50;

    /// <summary>
    /// The longest time a single regular expression match may take.
    /// </summary>
    private static readonly TimeSpan EmbedRegexTimeout = TimeSpan.FromSeconds( 1 );

    /// <summary>
    /// Reads one attribute of an iframe start tag at a time, from left to right.
    /// Group 1 is the name and groups 2 to 4 the value (double quoted, single
    /// quoted or unquoted).
    /// </summary>
    private static readonly Regex EmbedAttributeRegex = new Regex( @"\G[\t\n\f\r ]*/?[\t\n\f\r ]*([^\t\n\f\r />""'=]+)(?:[\t\n\f\r ]*=[\t\n\f\r ]*(?:""([^""]*)""|'([^']*)'|([^\t\n\f\r >]+)))?", RegexOptions.CultureInvariant, EmbedRegexTimeout );

    private static readonly Regex YouTubePathRegex = new Regex( @"\A/embed/([A-Za-z0-9_-]{11})\z", RegexOptions.CultureInvariant, EmbedRegexTimeout );

    private static readonly Regex VimeoPathRegex = new Regex( @"\A/video/([0-9]{1,12})\z", RegexOptions.CultureInvariant, EmbedRegexTimeout );

    private static readonly Regex YouTubeStartRegex = new Regex( @"\A[0-9]{1,6}\z", RegexOptions.CultureInvariant, EmbedRegexTimeout );

    private static readonly Regex VimeoHashRegex = new Regex( @"\A[0-9a-fA-F]{1,32}\z", RegexOptions.CultureInvariant, EmbedRegexTimeout );

    private static readonly string[] YouTubeHosts = { "www.youtube.com", "youtube.com", "www.youtube-nocookie.com", "youtube-nocookie.com" };

    private const string VimeoHost = "player.vimeo.com";

    private const string YouTubePlayerTemplate = "<iframe src=\"https://{0}/embed/{1}{2}\" width=\"560\" height=\"315\" style=\"max-width:100%;\" title=\"YouTube video player\" frameborder=\"0\" loading=\"lazy\" allow=\"accelerometer; autoplay; clipboard-write; encrypted-media; gyroscope; picture-in-picture; web-share\" referrerpolicy=\"strict-origin-when-cross-origin\" allowfullscreen></iframe>";

    private const string VimeoPlayerTemplate = "<iframe src=\"https://player.vimeo.com/video/{0}{1}\" width=\"640\" height=\"360\" style=\"max-width:100%;\" title=\"Vimeo video player\" frameborder=\"0\" loading=\"lazy\" allow=\"autoplay; fullscreen; picture-in-picture\" allowfullscreen></iframe>";

    #endregion

    #region Public Methods

    /// <summary>
    /// Clears the specified feed from object cache.
    /// </summary>
    /// <param name="feedUrl">A <see cref="System.String"/> representing the URL of the feed.</param>
    public static void ClearCachedFeed( string feedUrl )
    {
        RockCache.Remove( GetFeedCacheKey( feedUrl ) );
    }

    /// <summary>
    /// Gets a <see cref="System.Collections.Generic.Dictionary{string,object}"/> representing the contents of the syndicated feed.
    /// </summary>
    /// <param name="feedUrl">A <see cref="System.String"/> representing the URL of the feed.</param>
    /// <param name="detailPage">A <see cref="System.String"/> representing the Guid of the detail page. </param>
    /// <param name="cacheDuration">A <see cref="System.Int32"/> representing the length of time that the content of the RSS feed will be saved to cache.</param>
    /// <param name="message">A <see cref="System.Collections.Generic.Dictionary{string,object}"/> that will contain any error or alert messages that are returned.</param>
    /// <param name="isError">A <see cref="System.Boolean"/> that is <c>true</c> if an error has occurred, otherwise <c>false</c>.</param>
    /// <returns></returns>
    public static Dictionary<string, object> GetFeed( string feedUrl, string detailPage, int cacheDuration, ref Dictionary<string, string> message, ref bool isError )
    {
        Dictionary<string, object> feedDictionary = new Dictionary<string, object>();

        if ( message == null )
        {
            message = new Dictionary<string, string>();
        }

        if ( String.IsNullOrEmpty( feedUrl ) )
        {
            message.Add( "Feed URL not provided.", "The RSS Feed URL has not been provided. Please update the \"RSS Feed URL\" attribute in the block settings." );
            return feedDictionary;
        }
        if ( !System.Text.RegularExpressions.Regex.IsMatch( feedUrl, @"^(http://|https://|)([\w-]+\.)+[\w-]+(/[\w- ./?%&=]*)?" ) )
        {
            message.Add( "Feed URL not valid.", "The Feed URL is not formatted properly. Please verify the \"RSS Feed URL\" attribute in block settings." );
            isError = false;
            return feedDictionary;
        }

        string cacheKey = GetFeedCacheKey( feedUrl );
        feedDictionary = RockCache.Get( cacheKey ) as Dictionary<string, object>;

        if ( feedDictionary == null )
        {
            XDocument feed = null;

            HttpWebRequest req = (HttpWebRequest)HttpWebRequest.Create( feedUrl );

            using ( HttpWebResponse resp = (HttpWebResponse)req.GetResponse() )
            {
                if ( resp.StatusCode == HttpStatusCode.OK )
                {
                    XmlReader feedReader = XmlReader.Create( resp.GetResponseStream() );
                    feed = XDocument.Load( feedReader );

                    feedReader.Close();

                }
                else
                {
                    message.Add( "Error loading feed.", string.Format( "An error has occurred while loading the feed.  Status Code: {0} - {1}", (int)resp.StatusCode, resp.StatusDescription ) );
                    isError = true;
                }
            }

            if ( feed != null )
            {

                string detailPageBaseUrl = string.Empty;
                int detailPageID = 0;

                if(!String.IsNullOrEmpty(detailPage))
                {
                    detailPageID = new Rock.Model.PageService( RockApp.Current.CreateRockContext() ).Get( new Guid( detailPage ) ).Id;

                    detailPageBaseUrl = new PageReference( detailPageID ).BuildUrl();
                }

                if ( detailPageID > 0 )
                {
                    detailPageBaseUrl = new PageReference( detailPageID ).BuildUrl();
                }

                Dictionary<string, XNamespace> namespaces = feed.Root.Attributes()
                    .Where( a => a.IsNamespaceDeclaration )
                    .GroupBy( a => a.Name.Namespace == XNamespace.None ? String.Empty : a.Name.LocalName,
                                a => XNamespace.Get( a.Value ) )
                    .ToDictionary( g => g.Key, g => g.First() );


                feedDictionary = BuildElementDictionary( feed.Elements().First(), namespaces );

                if ( feedDictionary.Count == 1  &&  feedDictionary.First().Value.GetType() == typeof(Dictionary<string,object>) )
                {
                    feedDictionary = (Dictionary<string, object>)feedDictionary.First().Value;
                }

                /*
                    12/01/2026 - MSE

                    The feed is written by another site, and the RSS Feed blocks
                    write its values into the page with no encoding. Keys named
                    like the ones Rock adds below are removed first, so a feed can
                    not supply its own detail page URL (written into an href by the
                    default templates). Keys that could hold markup (a namespace
                    URI kept in an element or attribute name) are removed too,
                    since the DotLiquid engine writes a dictionary's keys raw.
                    After Rock adds its keys, every string at any depth is
                    sanitized, before the feed is cached.

                    Reason: Feed content must not run script on Rock pages.
                */
                RemoveUntrustedKeys( feedDictionary );

                if ( feedDictionary.ContainsKey("lastBuildDate") )
                {
                    feedDictionary["lastBuildDate"] = DateTimeOffset.Parse( feedDictionary["lastBuildDate"].ToString() ).LocalDateTime;
                }

                if ( feedDictionary.ContainsKey("updated") )
                {
                    feedDictionary["updated"] = DateTimeOffset.Parse( feedDictionary["updated"].ToString() ).LocalDateTime;
                }

                if ( feedDictionary.ContainsKey( "item" ) || feedDictionary.ContainsKey( "entry" ) )
                {
                    List<Dictionary<string, object>> articles = (List<Dictionary<string, object>>)feedDictionary.Where( x => x.Key == "item" || x.Key == "entry" ).FirstOrDefault().Value;

                    foreach ( var article in articles )
                    {

                        string idEntry = String.Empty;
                        string idEntryHashed = string.Empty;
                        if ( article.ContainsKey( "id" ) )
                        {
                            idEntry = article["id"].ToString();
                        }

                        if ( article.ContainsKey( "guid" ) )
                        {
                            if ( article["guid"].GetType() == typeof( Dictionary<string, object> ) )
                            {
                                idEntry = ( (Dictionary<string, object>)article["guid"] )["value"].ToString();
                            }
                            else
                            {
                                idEntry = article["guid"].ToString();
                            }
                        }

                        if ( !String.IsNullOrWhiteSpace( idEntry ) )
                        {
                            System.Security.Cryptography.HashAlgorithm hashAlgorithm = System.Security.Cryptography.SHA1.Create();
                            System.Text.StringBuilder sb = new System.Text.StringBuilder();
                            foreach ( byte b in hashAlgorithm.ComputeHash( System.Text.Encoding.UTF8.GetBytes( idEntry ) ) )
                            {
                                sb.Append( b.ToString( "X2" ) );
                            }

                            idEntryHashed = sb.ToString();

                            Dictionary<string, string> queryString = new Dictionary<string, string>();
                            queryString.Add( "FeedItemId", idEntryHashed );

                            if ( detailPageID > 0 )
                            {
                                article.Add( "detailPageUrl", new PageReference( detailPageID, 0, queryString ).BuildUrl() );
                            }

                            article.Add( "articleHash", idEntryHashed );
                        }

                        if ( article.ContainsKey( "pubDate" ) )
                        {
                            article["pubDate"] = DateTimeOffset.Parse( article["pubDate"].ToString() ).LocalDateTime;
                        }

                        if ( article.ContainsKey( "updated" ) )
                        {
                            article["updated"] = DateTimeOffset.Parse( article["updated"].ToString() ).LocalDateTime;
                        }

                    }
                }

                if(!String.IsNullOrEmpty(detailPageBaseUrl))
                {
                    feedDictionary.Add( "DetailPageBaseUrl", detailPageBaseUrl );
                }

                SanitizeFeedValues( feedDictionary );
            }

            if ( feedDictionary != null )
            {
                var expiration = Rock.RockDateTime.Now.AddMinutes( cacheDuration );
                RockCache.AddOrUpdate( cacheKey, null, feedDictionary, expiration );
            }

        }

        return feedDictionary;
    }


    #endregion

    #region Private Methods

    private static Dictionary<string,object> BuildElementDictionary( XElement feedElement, Dictionary<string, XNamespace> namespaces )
    {
        Dictionary<string, object> elementDictionary = new Dictionary<string, object>();

        if ( feedElement != null)
        {
            if ( feedElement.HasElements )
            {
                var elementTypes = feedElement.Elements()
                    .GroupBy( g => g.Name )
                    .Select( eg => new
                        {
                            elementName = eg.Key,
                            count = eg.Count()
                        }
                    );

                foreach ( var elementType in elementTypes )
                {
                    string updatedName = elementType.elementName.ToString();
                    var elementNamespace = namespaces.Where( n => elementType.elementName.ToString().Contains( n.Value.ToString() ) );

                    if(elementNamespace.Count() > 0)
                    {
                        if ( !String.IsNullOrWhiteSpace( elementNamespace.First().Key ) )
                        {
                            updatedName = updatedName.Replace( "{" + elementNamespace.First().Value.ToString() + "}", elementNamespace.First().Key + "_" );
                        }
                        else
                        {
                            updatedName = updatedName.Replace( "{" + elementNamespace.First().Value.ToString() + "}", String.Empty );
                        }
                        
                    }

                    if ( elementType.count == 1  && elementType.elementName != "item" && elementType.elementName != "entry" )
                    {
                        XElement element = feedElement.Elements( elementType.elementName ).FirstOrDefault();
                        if ( element.HasElements )
                        {
                            elementDictionary.Add( updatedName, BuildElementDictionary( element, namespaces ) );
                        }
                        else if ( element.HasAttributes )
                        {

                            Dictionary<string, object> itemDictionary = new Dictionary<string, object>();
                            foreach ( var item in element.Attributes() )
                            {
                                itemDictionary.Add( item.Name.ToString(), item.Value );
                            }
                            itemDictionary.Add( "value", element.Value );

                            elementDictionary.Add( updatedName, itemDictionary );
                        }

                        else
                        {
                            elementDictionary.Add( updatedName, element.Value );
                        }
                    }
                    else
                    {
                        List<Dictionary<string, object>> elementList = new List<Dictionary<string, object>>();
                        foreach ( var element in feedElement.Elements( elementType.elementName ) )
                        {
                            elementList.Add( BuildElementDictionary( element, namespaces ) );
                        }
                        elementDictionary.Add( updatedName, elementList );
                    }
                }
            }
            else
            {
                string updatedName = feedElement.Name.ToString();
                var elementNamespace = namespaces.Where( n => updatedName.Contains( n.Value.ToString() ) );

                if ( elementNamespace.Count() > 0 )
                {
                    if ( !String.IsNullOrWhiteSpace( elementNamespace.First().Key ) )
                    {
                        updatedName = updatedName.Replace( "{" + elementNamespace.First().Value.ToString() + "}", elementNamespace.First().Key + "_" );
                    }
                    else
                    {
                        updatedName = updatedName.Replace( "{" + elementNamespace.First().Value.ToString() + "}", String.Empty );
                    }
                }
                elementDictionary.Add( updatedName.ToString(), feedElement.Value );
            }
        }

        return elementDictionary;
    }

    private static string BuildDetailPageLink( int detailPageId, string hashedId )
    {
        Dictionary<string, string> queryString = new Dictionary<string, string>();
        queryString.Add( "FeedItemId", hashedId );

        return new PageReference( detailPageId, 0, queryString ).BuildUrl();
    }


    private static string GetFeedCacheKey( string feedUrl )
    {
        return string.Format( "Rock:SyndicationFeed:{0}", feedUrl );
    }

    /// <summary>
    /// Removes, at any depth, the keys that Rock adds to the feed itself, so a
    /// value supplied by the feed under one of those names never reaches a
    /// template. Also removes keys that could hold markup.
    /// </summary>
    /// <param name="dictionary">The feed dictionary or one of its nested dictionaries.</param>
    private static void RemoveUntrustedKeys( Dictionary<string, object> dictionary )
    {
        foreach ( var key in dictionary.Keys.ToList() )
        {
            if ( RockOwnedKeys.Any( k => string.Equals( k, key, StringComparison.OrdinalIgnoreCase ) ) || IsUnsafeKey( key ) )
            {
                dictionary.Remove( key );
                continue;
            }

            var value = dictionary[key];

            if ( value is Dictionary<string, object> childDictionary )
            {
                RemoveUntrustedKeys( childDictionary );
            }
            else if ( value is List<Dictionary<string, object>> childList )
            {
                foreach ( var child in childList )
                {
                    RemoveUntrustedKeys( child );
                }
            }
        }
    }

    /// <summary>
    /// Determines whether a feed key could hold markup. Keys come from element
    /// and attribute names, and a name in a namespace the root does not declare
    /// keeps the namespace URI (<c>{uri}name</c>), which the feed controls.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns><c>true</c> if the key holds a character that is never in a plain XML name.</returns>
    private static bool IsUnsafeKey( string key )
    {
        foreach ( var c in key )
        {
            if ( c == '<' || c == '>' || c == '&' || c == '"' || c == '{' || char.IsControl( c ) )
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines whether a feed key holds a URL, with or without the
    /// namespace prefix the feed parser adds ("prefix_name").
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns><c>true</c> if the key is one of the URL keys.</returns>
    private static bool IsUrlKey( string key )
    {
        return UrlKeys.Any( k => string.Equals( k, key, StringComparison.OrdinalIgnoreCase )
            || key.EndsWith( "_" + k, StringComparison.OrdinalIgnoreCase ) );
    }

    /// <summary>
    /// Sanitizes every string value at any depth of the feed dictionary.
    /// Other values (the parsed dates) are left as they are.
    /// </summary>
    /// <param name="dictionary">The feed dictionary or one of its nested dictionaries.</param>
    private static void SanitizeFeedValues( Dictionary<string, object> dictionary )
    {
        foreach ( var key in dictionary.Keys.ToList() )
        {
            var value = dictionary[key];

            if ( value is string text )
            {
                // A guid without attributes is a permalink (the RSS default).
                dictionary[key] = IsUrlKey( key ) || string.Equals( key, "guid", StringComparison.OrdinalIgnoreCase )
                    ? SanitizeFeedUrl( text )
                    : SanitizeFeedString( text );
            }
            else if ( value is Dictionary<string, object> childDictionary )
            {
                // A URL element with attributes, and a guid that is not marked
                // isPermaLink="false", keep their text in "value".
                var isUrlElement = IsUrlKey( key )
                    || ( string.Equals( key, "guid", StringComparison.OrdinalIgnoreCase )
                        && !( childDictionary.TryGetValue( "isPermaLink", out var isPermaLink )
                            && isPermaLink is string isPermaLinkText
                            && string.Equals( isPermaLinkText.Trim(), "false", StringComparison.OrdinalIgnoreCase ) ) );

                if ( isUrlElement && childDictionary.TryGetValue( "value", out var elementValue ) && elementValue is string elementText )
                {
                    childDictionary["value"] = SanitizeFeedUrl( elementText );
                }

                SanitizeFeedValues( childDictionary );
            }
            else if ( value is List<Dictionary<string, object>> childList )
            {
                foreach ( var child in childList )
                {
                    SanitizeFeedValues( child );
                }
            }
        }
    }

    /// <summary>
    /// Sanitizes one feed value. YouTube and Vimeo players are kept by
    /// replacing each one with a placeholder span, sanitizing, and then
    /// replacing the placeholder with a player Rock builds from the video id.
    /// </summary>
    /// <param name="value">The feed value.</param>
    /// <returns>The sanitized value.</returns>
    private static string SanitizeFeedString( string value )
    {
        // Without a "<" no element can start, so the value is returned as is.
        // This keeps plain text such as titles, links and dates unchanged.
        if ( string.IsNullOrEmpty( value ) || value.IndexOf( '<' ) < 0 )
        {
            return value;
        }

        /*
            12/01/2026 - MSE

            The placeholder carries a new random value for each string, so the
            feed can not write a placeholder of its own. Only a real span element
            serializes to the exact placeholder text: in an attribute or in text
            its quotes or "<" come out encoded and no player is added. When the
            sanitizer encodes the whole value as text (too deeply nested), the
            players simply do not appear. Do not match encoded placeholders.

            Reason: The player markup is inserted after sanitizing.
        */
        var nonce = Guid.NewGuid().ToString( "N" );
        var players = new List<string>();
        var prepared = ReplaceEmbedsWithPlaceholders( value, nonce, players );
        var sanitized = prepared.SanitizeHtml( FeedSanitizeOptions );

        for ( var i = 0; i < players.Count; i++ )
        {
            sanitized = sanitized.Replace( GetEmbedPlaceholder( nonce, i ), players[i] );
        }

        return sanitized;
    }

    /// <summary>
    /// Sanitizes one feed value that is a URL. Only web and mail links and
    /// relative links are kept, and the characters that could end an HTML
    /// attribute are percent-encoded.
    /// </summary>
    /// <param name="value">The feed value.</param>
    /// <returns>The sanitized URL, or an empty string if the URL is not allowed.</returns>
    private static string SanitizeFeedUrl( string value )
    {
        if ( string.IsNullOrEmpty( value ) )
        {
            return value;
        }

        /*
            12/01/2026 - MSE

            Custom templates often write feed URLs into href and src attributes.
            Sanitizing HTML does not make a value safe there, so URL values are
            limited to http, https and mailto links and to relative links, and
            any quote, angle bracket, backtick, space or control character is
            percent-encoded so the value can not end the attribute.

            Reason: Feed content must not run script on Rock pages.
        */
        var url = value.Trim( '\t', '\n', '\f', '\r', ' ' );

        if ( !IsAllowedFeedUrl( url ) )
        {
            return string.Empty;
        }

        var result = new StringBuilder( url.Length );

        foreach ( var c in url )
        {
            if ( c == '"' || c == '\'' || c == '<' || c == '>' || c == '`' || c == ' ' || c < ' ' || c == '\u007f' )
            {
                result.AppendFormat( "%{0:X2}", ( int ) c );
            }
            else
            {
                result.Append( c );
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Determines whether a feed URL is an http, https or mailto link or a
    /// relative link.
    /// </summary>
    /// <param name="url">The trimmed URL.</param>
    /// <returns><c>true</c> if the URL is allowed.</returns>
    private static bool IsAllowedFeedUrl( string url )
    {
        if ( url.StartsWith( "http://", StringComparison.OrdinalIgnoreCase )
            || url.StartsWith( "https://", StringComparison.OrdinalIgnoreCase )
            || url.StartsWith( "mailto:", StringComparison.OrdinalIgnoreCase ) )
        {
            return true;
        }

        // A browser only reads a scheme from the text before the first "/",
        // "?" or "#", and only when that text holds a ":" (or a character
        // reference, which starts with "&").
        foreach ( var c in url )
        {
            if ( c == '/' || c == '?' || c == '#' )
            {
                return true;
            }

            if ( c == ':' || c == '&' )
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Replaces each iframe whose source is a valid YouTube or Vimeo embed with
    /// a placeholder span, and adds the player Rock builds for it to <paramref name="players"/>.
    /// Other iframes are left for the sanitizer, which removes them.
    /// </summary>
    /// <param name="value">The feed value.</param>
    /// <param name="nonce">The random value for this string's placeholders.</param>
    /// <param name="players">The players, in placeholder order.</param>
    /// <returns>The value with placeholders.</returns>
    private static string ReplaceEmbedsWithPlaceholders( string value, string nonce, List<string> players )
    {
        var result = new StringBuilder( value.Length );
        var copiedTo = 0;
        var searchFrom = 0;

        while ( players.Count < MaxEmbedsPerValue )
        {
            var tagStart = value.IndexOf( "<iframe", searchFrom, StringComparison.OrdinalIgnoreCase );

            if ( tagStart < 0 )
            {
                break;
            }

            var nameEnd = tagStart + "<iframe".Length;

            if ( nameEnd < value.Length && !IsHtmlWhitespace( value[nameEnd] ) && value[nameEnd] != '/' && value[nameEnd] != '>' )
            {
                searchFrom = nameEnd;
                continue;
            }

            var tagEnd = FindStartTagEnd( value, nameEnd );

            if ( tagEnd < 0 )
            {
                break;
            }

            var elementEnd = FindIframeEndTag( value, tagEnd + 1 );

            if ( elementEnd < 0 )
            {
                break;
            }

            var src = GetFirstSrcAttribute( value.Substring( nameEnd, tagEnd - nameEnd ) );

            if ( src != null && TryBuildPlayer( src, out var player ) )
            {
                result.Append( value, copiedTo, tagStart - copiedTo );
                result.Append( GetEmbedPlaceholder( nonce, players.Count ) );
                players.Add( player );
                copiedTo = elementEnd;
            }

            searchFrom = elementEnd;
        }

        result.Append( value, copiedTo, value.Length - copiedTo );

        return result.ToString();
    }

    /// <summary>
    /// Finds the "&gt;" that ends a start tag, reading the attributes the way
    /// a browser does so that a "&gt;" inside a quoted value is skipped.
    /// </summary>
    /// <param name="value">The feed value.</param>
    /// <param name="startIndex">The index just past the tag name.</param>
    /// <returns>The index of the "&gt;", or -1 if the tag never ends.</returns>
    private static int FindStartTagEnd( string value, int startIndex )
    {
        var position = startIndex;

        while ( position < value.Length )
        {
            var c = value[position];

            if ( c == '>' )
            {
                return position;
            }

            if ( IsHtmlWhitespace( c ) || c == '/' )
            {
                position++;
                continue;
            }

            // Attribute name. The first character is always part of it, even "=".
            position++;

            while ( position < value.Length && !IsHtmlWhitespace( value[position] ) && value[position] != '/' && value[position] != '>' && value[position] != '=' )
            {
                position++;
            }

            while ( position < value.Length && IsHtmlWhitespace( value[position] ) )
            {
                position++;
            }

            if ( position >= value.Length || value[position] != '=' )
            {
                continue;
            }

            // Attribute value.
            position++;

            while ( position < value.Length && IsHtmlWhitespace( value[position] ) )
            {
                position++;
            }

            if ( position < value.Length && ( value[position] == '"' || value[position] == '\'' ) )
            {
                var quoteEnd = value.IndexOf( value[position], position + 1 );

                if ( quoteEnd < 0 )
                {
                    return -1;
                }

                position = quoteEnd + 1;
            }
            else
            {
                while ( position < value.Length && !IsHtmlWhitespace( value[position] ) && value[position] != '>' )
                {
                    position++;
                }
            }
        }

        return -1;
    }

    /// <summary>
    /// Finds the first iframe end tag at or after <paramref name="startIndex"/>.
    /// </summary>
    /// <param name="value">The feed value.</param>
    /// <param name="startIndex">Where to start looking.</param>
    /// <returns>The index just past the end tag, or -1 if there is none.</returns>
    private static int FindIframeEndTag( string value, int startIndex )
    {
        var searchFrom = startIndex;

        while ( true )
        {
            var endTagStart = value.IndexOf( "</iframe", searchFrom, StringComparison.OrdinalIgnoreCase );

            if ( endTagStart < 0 )
            {
                return -1;
            }

            var position = endTagStart + "</iframe".Length;

            while ( position < value.Length && IsHtmlWhitespace( value[position] ) )
            {
                position++;
            }

            if ( position < value.Length && value[position] == '>' )
            {
                return position + 1;
            }

            searchFrom = endTagStart + "</iframe".Length;
        }
    }

    /// <summary>
    /// Gets the value of the first src attribute in the attribute text of an
    /// iframe start tag, which is the one a browser uses.
    /// </summary>
    /// <param name="attributes">The text between the tag name and the closing "&gt;".</param>
    /// <returns>The raw attribute value, or <c>null</c> if no src attribute was read.</returns>
    private static string GetFirstSrcAttribute( string attributes )
    {
        var position = 0;

        try
        {
            while ( position < attributes.Length )
            {
                var match = EmbedAttributeRegex.Match( attributes, position );

                if ( !match.Success || match.Length == 0 )
                {
                    return null;
                }

                if ( string.Equals( match.Groups[1].Value, "src", StringComparison.OrdinalIgnoreCase ) )
                {
                    if ( match.Groups[2].Success )
                    {
                        return match.Groups[2].Value;
                    }

                    if ( match.Groups[3].Success )
                    {
                        return match.Groups[3].Value;
                    }

                    return match.Groups[4].Success ? match.Groups[4].Value : string.Empty;
                }

                position = match.Index + match.Length;
            }
        }
        catch ( RegexMatchTimeoutException )
        {
            return null;
        }

        return null;
    }

    /// <summary>
    /// Builds a player for an iframe source that is a YouTube or Vimeo embed
    /// URL. Only the validated video id and the validated YouTube start time
    /// or Vimeo hash are copied into Rock's fixed player markup.
    /// </summary>
    /// <param name="rawSrc">The raw src attribute value.</param>
    /// <param name="player">The player markup.</param>
    /// <returns><c>true</c> if the source is a valid embed URL.</returns>
    private static bool TryBuildPlayer( string rawSrc, out string player )
    {
        player = null;

        try
        {
            var src = WebUtility.HtmlDecode( rawSrc ).Trim( '\t', '\n', '\f', '\r', ' ' );

            // Only printable ASCII without "\", so Uri parses it the same way every time.
            foreach ( var c in src )
            {
                if ( c < '!' || c > '~' || c == '\\' )
                {
                    return false;
                }
            }

            if ( src.StartsWith( "//", StringComparison.Ordinal ) )
            {
                src = "https:" + src;
            }

            if ( !Uri.TryCreate( src, UriKind.Absolute, out var uri ) )
            {
                return false;
            }

            if ( ( uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps ) || uri.UserInfo.Length > 0 || !uri.IsDefaultPort )
            {
                return false;
            }

            var path = uri.AbsolutePath;

            if ( path.IndexOf( '%' ) >= 0 )
            {
                return false;
            }

            if ( YouTubeHosts.Any( h => string.Equals( h, uri.Host, StringComparison.OrdinalIgnoreCase ) ) )
            {
                var pathMatch = YouTubePathRegex.Match( path );

                if ( !pathMatch.Success || string.Equals( pathMatch.Groups[1].Value, "videoseries", StringComparison.OrdinalIgnoreCase ) )
                {
                    return false;
                }

                var start = GetSingleQueryValue( uri.Query, "start" );
                var playerHost = uri.Host.IndexOf( "nocookie", StringComparison.OrdinalIgnoreCase ) >= 0 ? "www.youtube-nocookie.com" : "www.youtube.com";
                var startQuery = start != null && YouTubeStartRegex.IsMatch( start ) ? "?start=" + start : string.Empty;

                player = string.Format( YouTubePlayerTemplate, playerHost, pathMatch.Groups[1].Value, startQuery );

                return true;
            }

            if ( string.Equals( VimeoHost, uri.Host, StringComparison.OrdinalIgnoreCase ) )
            {
                var pathMatch = VimeoPathRegex.Match( path );

                if ( !pathMatch.Success )
                {
                    return false;
                }

                var hash = GetSingleQueryValue( uri.Query, "h" );
                var hashQuery = hash != null && VimeoHashRegex.IsMatch( hash ) ? "?h=" + hash : string.Empty;

                player = string.Format( VimeoPlayerTemplate, pathMatch.Groups[1].Value, hashQuery );

                return true;
            }

            return false;
        }
        catch ( RegexMatchTimeoutException )
        {
            player = null;

            return false;
        }
    }

    /// <summary>
    /// Gets the value of a query string parameter that appears exactly once.
    /// </summary>
    /// <param name="query">The query string, starting with "?" when not empty.</param>
    /// <param name="name">The parameter name, compared exactly.</param>
    /// <returns>The raw value, or <c>null</c> if the parameter is missing or repeated.</returns>
    private static string GetSingleQueryValue( string query, string name )
    {
        if ( string.IsNullOrEmpty( query ) )
        {
            return null;
        }

        string value = null;
        var count = 0;

        foreach ( var parameter in query.Substring( query[0] == '?' ? 1 : 0 ).Split( '&' ) )
        {
            var equalsIndex = parameter.IndexOf( '=' );
            var parameterName = equalsIndex < 0 ? parameter : parameter.Substring( 0, equalsIndex );

            if ( parameterName == name )
            {
                count++;
                value = equalsIndex < 0 ? string.Empty : parameter.Substring( equalsIndex + 1 );
            }
        }

        return count == 1 ? value : null;
    }

    /// <summary>
    /// Gets the placeholder span for one player, as the sanitizer writes it.
    /// </summary>
    /// <param name="nonce">The random value for this string's placeholders.</param>
    /// <param name="index">The player index.</param>
    /// <returns>The placeholder HTML.</returns>
    private static string GetEmbedPlaceholder( string nonce, int index )
    {
        return string.Format( "<span {0}=\"{1}-{2}\"></span>", EmbedPlaceholderAttribute, nonce, index );
    }

    /// <summary>
    /// Determines whether a character is HTML whitespace.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns><c>true</c> for tab, line feed, form feed, carriage return and space.</returns>
    private static bool IsHtmlWhitespace( char c )
    {
        return c == '\t' || c == '\n' || c == '\f' || c == '\r' || c == ' ';
    }

    #endregion

}