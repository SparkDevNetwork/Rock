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
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Web;
using System.Xml;

using Newtonsoft.Json;

using Rock.Model;
using Rock.Utility;

namespace Rock.Cms
{
    internal static class LavaApplicationRequestHelpers
    {
#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// The maximum element nesting depth allowed in an XML request body. Deeper bodies
        /// never produced a Body value (the JSON conversion stops at 64 levels) and can
        /// overflow the stack while being converted.
        /// </summary>
        private static readonly int MaxXmlBodyDepth = 64;

        /// <summary>
        /// Convert the request into a generic JSON object that can provide information
        /// to the lava application.
        /// </summary>
        /// <param name="request">The HttpRequest of the currently executing request.</param>
        /// <param name="currentPerson">The current person authenticated for this request.</param>
        /// <returns>A dictionary that can be passed to Lava as the merge fields.</returns>
        internal static Dictionary<string, object> RequestToDictionary( HttpRequest request, Person currentPerson )
        {
            var dictionary = Rock.Lava.LavaHelper.GetCommonMergeFields( null, currentPerson );
            var host = WebRequestHelper.GetHostNameFromRequest( HttpContext.Current );
            var proxySafeUri = request.UrlProxySafe();

            // Set the standard values to be used.
            dictionary.Add( "RawUrl", proxySafeUri.AbsoluteUri );
            dictionary.Add( "Method", request.HttpMethod );
            dictionary.Add( "QueryString", request.QueryString.Cast<string>().ToDictionary( q => q, q => request.QueryString[q] ) );
            dictionary.Add( "RemoteAddress", request.UserHostAddress );
            dictionary.Add( "RemoteName", request.UserHostName );
            dictionary.Add( "ServerName", host );
            dictionary.Add( "Form",
                request.Form.Cast<string>()
                    .Where( f => !string.IsNullOrEmpty( f ) )
                    .ToDictionary( f => f, f => request.Form[f] ) );

            // Add the headers
            var headers = request.Headers.Cast<string>()
                .Where( h => !h.Equals( "Authorization", StringComparison.OrdinalIgnoreCase ) )
                .Where( h => !h.Equals( "Cookie", StringComparison.OrdinalIgnoreCase ) )
                .ToDictionary( h => h, h => request.Headers[h], StringComparer.OrdinalIgnoreCase );
            dictionary.Add( "Headers", headers );

            // Friendly client type derived from the client hint header so shared
            // endpoints can branch per platform. The header is spoofable, so this
            // is a rendering hint only and must never gate authorization. A string
            // rather than a boolean so future clients (TV, Kiosk) can be added
            // without breaking existing templates.
            // X-Helix-Client is checked first so a client can declare itself
            // explicitly. X-Rock-DeviceData is the fallback because the mobile
            // shell stamps it on every request it makes, not only on Helix
            // requests; without it a renderlavaendpoint call rendered inside a
            // mobile block reports "Web" and takes an endpoint's HTML branch,
            // which then fails the shell's XAML parse.
            var helixClient = request.Headers["X-Helix-Client"].ToStringSafe();
            var isMobileShell = helixClient.Equals( "RockMobile", StringComparison.OrdinalIgnoreCase )
                || request.Headers["X-Rock-DeviceData"].IsNotNullOrWhiteSpace();
            var clientType = isMobileShell ? "Mobile" : "Web";
            dictionary.Add( "ClientType", clientType );

            try
            {
                // Add the cookies. We need to check each cookie before adding in case there is more than one cookie with the same name.
                List<HttpCookie> cookies = new List<HttpCookie>();
                for ( var i = 0; i < request.Cookies.Count; i++ )
                {
                    cookies.Add( request.Cookies[i] );
                }

                var cookieDictionary = new Dictionary<string, HttpCookie>();

                foreach ( var cookie in cookies )
                {
                    cookieDictionary.AddOrReplace( cookie.Name, cookie );
                }

                dictionary.Add( "Cookies", cookieDictionary );
            }
            catch
            {
                // Intentionally ignored: reading Request.Cookies can throw
                // HttpRequestValidationException when a cookie value looks
                // dangerous. The cookies are left out rather than failing the
                // whole request.
            }

            // Add in the raw body content.
            if ( !request.HttpMethod.Equals( "GET", StringComparison.OrdinalIgnoreCase ) )
            {
                using ( StreamReader reader = new StreamReader( request.InputStream, Encoding.UTF8 ) )
                {
                    dictionary.Add( "RawBody", reader.ReadToEnd() );
                }

                // Parse the body content if it is JSON or standard Form data.
                if ( request.ContentType == "application/json" )
                {
                    try
                    {
                        dictionary.Add( "Body", JsonConvert.DeserializeObject( ( string ) dictionary["RawBody"] ) );
                    }
                    catch { }
                }
                else if ( request.ContentType == "application/x-www-form-urlencoded" )
                {
                    try
                    {
                        dictionary.Add( "Body", request.Form.Cast<string>().ToDictionary( q => q, q => request.Form[q] ) );
                    }
                    catch { }
                }
                else if ( request.ContentType == "application/xml" )
                {
                    try
                    {
                        /*
                            12/1/26 - MSE

                            The body comes from the caller, so any DTD in it is skipped instead of
                            processed and external resources are never resolved. Processing an
                            attacker's DTD lets a small body expand into a huge document (entities
                            or attribute defaults) and tie up the server. Standard entities and
                            character references still work; custom entities and DTD attribute
                            defaults are not applied (RawBody still has the original text).
                            CheckCharacters is off so character references that LoadXml accepted
                            still parse.

                            The body is read once first to check element nesting. Converting a
                            deeply nested document to JSON recurses once per level and can overflow
                            the stack, which cannot be caught and stops the process. Bodies deeper
                            than MaxXmlBodyDepth never produced a Body value, so they are refused
                            before the document is built.

                            Reason: Prevent DTD expansion and deep nesting abuse in request bodies.
                        */
                        var settings = new XmlReaderSettings
                        {
                            DtdProcessing = DtdProcessing.Ignore,
                            XmlResolver = null,
                            CheckCharacters = false
                        };

                        using ( var stringReader = new StringReader( ( string ) dictionary["RawBody"] ) )
                        using ( var xmlReader = XmlReader.Create( stringReader, settings ) )
                        {
                            while ( xmlReader.Read() )
                            {
                                if ( xmlReader.NodeType == XmlNodeType.Element && xmlReader.Depth >= MaxXmlBodyDepth )
                                {
                                    throw new XmlException( "The XML body is nested too deeply." );
                                }
                            }
                        }

                        using ( var stringReader = new StringReader( ( string ) dictionary["RawBody"] ) )
                        using ( var xmlReader = XmlReader.Create( stringReader, settings ) )
                        {
                            var doc = new XmlDocument { XmlResolver = null };
                            doc.Load( xmlReader );

                            string jsonText = JsonConvert.SerializeXmlNode( doc );
                            dictionary.Add( "Body", JsonConvert.DeserializeObject( jsonText ) );
                        }
                    }
                    catch { }
                }
            }

            return dictionary;
        }
#else
        /// <summary>
        /// Convert the request into a generic JSON object that can provide information
        /// to the lava application.
        /// </summary>
        /// <param name="request">The RockRequestContext of the currently executing request.</param>
        /// <returns>A dictionary that can be passed to Lava as the merge fields.</returns>
        internal static Dictionary<string, object> RequestToDictionary( Rock.Net.RockRequestContext request )
        {
            var dictionary = request.GetCommonMergeFields();
            var host = request.RequestUri.Host;
            var proxySafeUri = request.RequestUri;

            // Set the standard values to be used.
            dictionary.Add( "RawUrl", proxySafeUri.AbsoluteUri );
            dictionary.Add( "Method", request.HttpMethod );
            dictionary.Add( "QueryString", request.QueryString.Cast<string>().ToDictionary( q => q, q => request.QueryString[q] ) );
            dictionary.Add( "RemoteAddress", request.ClientInformation.IpAddress );

            // UserHostName on .NET Framework is the client IP address unless
            // the server does reverse DNS lookups, which IIS does not do by
            // default. .NET has no host name, so use the IP address.
            dictionary.Add( "RemoteName", request.ClientInformation.IpAddress );
            dictionary.Add( "ServerName", host );
            dictionary.Add( "Form",
                request.Form.Cast<string>()
                    .Where( f => !string.IsNullOrEmpty( f ) )
                    .ToDictionary( f => f, f => request.Form[f] ) );

            // Add the headers
            var headers = request.GetHeaderNames()
                .Where( h => !h.Equals( "Authorization", StringComparison.OrdinalIgnoreCase ) )
                .Where( h => !h.Equals( "Cookie", StringComparison.OrdinalIgnoreCase ) )
                .ToDictionary( h => h, h => request.GetHeader( h ).FirstOrDefault(), StringComparer.OrdinalIgnoreCase );
            dictionary.Add( "Headers", headers );

            // Friendly client type, same as the .NET Framework version above.
            // The header is spoofable, so this is a rendering hint only and
            // must never gate authorization.
            var helixClient = request.GetHeader( "X-Helix-Client" ).FirstOrDefault().ToStringSafe();
            var isMobileShell = helixClient.Equals( "RockMobile", StringComparison.OrdinalIgnoreCase )
                || request.GetHeader( "X-Rock-DeviceData" ).FirstOrDefault().IsNotNullOrWhiteSpace();
            var clientType = isMobileShell ? "Mobile" : "Web";
            dictionary.Add( "ClientType", clientType );

            // Add the cookies.
            var cookieDictionary = new Dictionary<string, HttpCookie>();

            foreach ( var cookieName in request.GetCookieNames() )
            {
                var cookieValue = request.GetCookieValue( cookieName );
                if ( cookieValue != null )
                {
                    cookieDictionary[cookieName] = new HttpCookie { Name = cookieName, Value = cookieValue };
                }
            }

            dictionary.Add( "Cookies", cookieDictionary );

            /*
                12/3/2026 - CLAUDE

                RawBody and Body are not supported on .NET yet. RockRequestContext
                does not read the request body (and its Form is always empty), so
                the body would have to be read by the caller and passed in. Until
                then, Lava endpoints that use {{ RawBody }} or {{ Body }} get
                nothing on .NET.

                Reason: Request body is not available from RockRequestContext on .NET.
            */

            return dictionary;
        }

        [Rock.Lava.LavaType]
        private class HttpCookie
        {
            public string Name { get; set; }

            public string Value { get; set; }
        }
#endif
    }
}
