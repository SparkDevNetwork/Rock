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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Utility;
using Rock.Web.Cache;

#if NETFRAMEWORK
using HttpGetAttribute = System.Web.Http.HttpGetAttribute;
using HttpPostAttribute = System.Web.Http.HttpPostAttribute;
using IActionResult = System.Web.Http.IHttpActionResult;
using RouteAttribute = System.Web.Http.RouteAttribute;
#endif

namespace Rock.Rest.v2
{
    /// <summary>
    /// Browser approval and the app's one-time exchange.
    /// </summary>
    public sealed partial class ChatController
    {
        /// <summary>
        /// What the desktop app sends in a body. A value of the wrong kind refuses the request.
        /// </summary>
        private sealed class DesktopAppRequest
        {
            [JsonPropertyName( "state" )]
            public string State { get; set; }

            [JsonPropertyName( "challenge" )]
            public string Challenge { get; set; }

            [JsonPropertyName( "test" )]
            public bool IsTest { get; set; }

            [JsonPropertyName( "code" )]
            public string Code { get; set; }

            [JsonPropertyName( "verifier" )]
            public string Verifier { get; set; }
        }

        /// <summary>
        /// The app's first call. It answers anyone, so it stores nothing and repeats nothing it was
        /// sent. The answer is a sealed form of the request, for the address the browser opens.
        /// </summary>
        [HttpPost]
        [Route( "desktop/start" )]
        [ProducesResponse( HttpStatusCode.OK )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [SystemGuid.RestActionGuid( "05D14489-7420-4D62-A6D8-C22CC2AE9D7D" )]
        public async Task<IActionResult> StartDesktop()
        {
            if ( !AllowDesktopRequest( "start" ) )
            {
                return StatusCode( ( HttpStatusCode ) 429 );
            }

            var body = await ReadAppRequest( 1024 );
            var request = body == null ? null : ChatDesktopSignInHelper.Start( RockRequestContext, body.State, body.Challenge, body.IsTest );
            if ( request == null )
            {
                return DesktopRefused();
            }

            return ResponseMessage( new HttpResponseMessage( HttpStatusCode.OK )
            {
                Content = new StringContent( JsonSerializer.Serialize( new { request } ), Encoding.UTF8, "application/json" )
            } );
        }

        /// <summary>
        /// Takes the approval form. Answering with a redirect to the app would break on a site whose
        /// form-action policy names only itself, because that policy follows a form's redirects. The
        /// answer is a page that moves on by itself. Other pages on the site can read that page, so
        /// the approval travels in a cookie no script can read.
        /// </summary>
        [HttpPost]
        [Route( "desktop/open" )]
        [ProducesResponse( HttpStatusCode.OK )]
        [ProducesResponse( HttpStatusCode.SeeOther )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [SystemGuid.RestActionGuid( "008D72E4-A75E-497F-A50A-C9B6636C23AE" )]
        public async Task<IActionResult> OpenDesktop()
        {
            var refusal = CheckDesktopNavigation( "open" );
            if ( refusal != null )
            {
                return refusal;
            }

            if ( Request.Content?.Headers.ContentType?.MediaType != "application/x-www-form-urlencoded"
                || !HeaderEquals( "Origin", RockRequestContext.RequestUri.GetLeftPart( UriPartial.Authority ) ) )
            {
                return DesktopOpenFailed( HttpStatusCode.Unauthorized );
            }

            var form = await Request.Content.ReadAsFormDataAsync();
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                var location = ChatDesktopSignInHelper.Open( RockRequestContext, context, form["RequestToken"], form["SwitchAccount"] == "1" );
                if ( location == null )
                {
                    return DesktopOpenFailed( HttpStatusCode.Unauthorized );
                }

                if ( location.AbsolutePath != ChatDesktopSignInHelper.LaunchPath )
                {
                    // Switch account and expired requests return to the chat page.
                    return DesktopRedirect( HttpStatusCode.SeeOther, location );
                }

                return ResponseMessage( DesktopPage( HttpStatusCode.OK,
                    "<h1>Open Rock Chat</h1><p>Choose Open if your browser asks. Once Rock Chat opens, you can close this tab.</p>"
                    + $"<p>If nothing happens, <a href=\"{ChatDesktopSignInHelper.LaunchPath}\">Open Rock Chat</a> here, or return to Rock Chat and press Sign in again.</p>",
                    $"<meta http-equiv=\"refresh\" content=\"0;url={ChatDesktopSignInHelper.LaunchPath}\">" ) );
            }
        }

        /// <summary>
        /// The approval page comes here by itself. Only this redirect contains the code, and no page
        /// can read where a redirect goes.
        /// </summary>
        [HttpGet]
        [Route( "desktop/launch" )]
        [ProducesResponse( HttpStatusCode.Redirect )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [SystemGuid.RestActionGuid( "742A36F3-D30E-4A1B-B9D4-53ED10740D22" )]
        public IActionResult LaunchDesktop()
        {
            var refusal = CheckDesktopNavigation( "launch" );
            if ( refusal != null )
            {
                return refusal;
            }

            var location = ChatDesktopSignInHelper.Launch( RockRequestContext );
            return location == null
                ? DesktopOpenFailed( HttpStatusCode.Unauthorized )
                : DesktopRedirect( HttpStatusCode.Redirect, location );
        }

        /// <summary>
        /// Both browser steps are whole-tab navigations from Rock's own page. Returns the refusal
        /// page for anything else, or null.
        /// </summary>
        private IActionResult CheckDesktopNavigation( string action )
        {
            if ( !AllowDesktopRequest( action ) )
            {
                return DesktopOpenFailed( ( HttpStatusCode ) 429 );
            }

            if ( !IsSecureDesktopRequest() )
            {
                return DesktopOpenFailed( HttpStatusCode.Unauthorized );
            }

            if ( !Request.Headers.Contains( "Sec-Fetch-Site" ) )
            {
                // Every current browser sends this header, so either this one is old or something on
                // the way removed it. Trying again as before cannot work.
                return DesktopOpenFailed( HttpStatusCode.Unauthorized,
                    "This browser may be too old to open Rock Chat. Update it or make a newer browser your default, then press Sign in in Rock Chat.</p>"
                    + "<p>If it is up to date, your network may be removing the Sec-Fetch headers it sends. Try another network, or show this page to whoever runs your organization's Rock." );
            }

            // A browser's prefetch would spend the approval before the person's own visit.
            if ( Request.Headers.Contains( "Sec-Purpose" ) || Request.Headers.Contains( "Purpose" ) )
            {
                return DesktopOpenFailed( HttpStatusCode.Unauthorized );
            }

            return HeaderEquals( "Sec-Fetch-Site", "same-origin" )
                && HeaderEquals( "Sec-Fetch-Mode", "navigate" )
                && HeaderEquals( "Sec-Fetch-Dest", "document" )
                ? null
                : DesktopOpenFailed( HttpStatusCode.Unauthorized );
        }

        private IActionResult DesktopRedirect( HttpStatusCode status, Uri location )
        {
            var response = new HttpResponseMessage( status );
            response.Headers.Location = location;
            return ResponseMessage( response );
        }

        private IActionResult DesktopOpenFailed( HttpStatusCode status, string advice = "Return to Rock Chat and press Sign in to try again." )
        {
            return ResponseMessage( DesktopPage( status, $"<h1>Rock Chat couldn't sign you in.</h1><p>{advice}</p>" ) );
        }

        private static HttpResponseMessage DesktopPage( HttpStatusCode status, string content, string head = null )
        {
            var nonce = Guid.NewGuid().ToString( "N" );
            var response = new HttpResponseMessage( status )
            {
                Content = new StringContent(
                    $"<!doctype html><html lang=\"en\"><meta charset=\"utf-8\">{head}<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
                    + $"<title>Rock Chat</title><style nonce=\"{nonce}\">body{{font:1rem/1.5 system-ui;max-width:32rem;margin:12vh auto;padding:1rem}}</style>"
                    + $"<main>{content}</main></html>", Encoding.UTF8, "text/html" )
            };
            response.Headers.Add( "Content-Security-Policy", $"default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'; style-src 'nonce-{nonce}'" );
            return response;
        }

        /// <summary>
        /// Accepts only a native JSON POST of a known size. Parse here so malformed bodies get the
        /// same refusal. Returns null for anything else.
        /// </summary>
        private async Task<DesktopAppRequest> ReadAppRequest( int maximumBytes )
        {
            if ( !IsSecureDesktopRequest()
                || !ChatDesktopSignInHelper.IsAppRequest( Request.Headers.Contains( "Origin" ), Request.Content?.Headers.ContentType?.MediaType )
                || !( Request.Content.Headers.ContentLength <= maximumBytes ) )
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<DesktopAppRequest>( await Request.Content.ReadAsByteArrayAsync() );
            }
            catch ( JsonException )
            {
                return null;
            }
        }

        /// <summary>
        /// Swaps the code from the app's address for a desktop login.
        /// </summary>
        [HttpPost]
        [Route( "desktop/sign-in" )]
        [ProducesResponse( HttpStatusCode.NoContent )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [SystemGuid.RestActionGuid( "4E69F303-26D3-4750-9299-E149F4957C6A" )]
        public async Task<IActionResult> DesktopSignIn()
        {
            if ( !AllowDesktopRequest( "sign-in" ) )
            {
                return StatusCode( ( HttpStatusCode ) 429 );
            }

            var body = await ReadAppRequest( 8192 );
            if ( body == null )
            {
                return DesktopRefused();
            }

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                return ChatDesktopSignInHelper.SignIn( RockRequestContext, context, body.Code, body.Verifier )
                    ? StatusCode( HttpStatusCode.NoContent )
                    : DesktopRefused();
            }
        }

        /// <summary>
        /// The first thing every desktop call asks. A refusal must reach the app or the browser as
        /// written, not as a login redirect or an error page of the web server.
        /// </summary>
        private bool AllowDesktopRequest( string action )
        {
#if NETFRAMEWORK
            System.Web.HttpContext.Current.Response.SuppressFormsAuthenticationRedirect = true;
            System.Web.HttpContext.Current.Response.TrySkipIisCustomErrors = true;
#endif
            RockRequestContext.Response.SetHttpHeader( "Cache-Control", "no-store" );
            RockRequestContext.Response.SetHttpHeader( "Referrer-Policy", "no-referrer" );
            return RateLimiterCache.TryRecordAction( $"chat-desktop-{action}", RockRequestContext.ClientInformation.IpAddress, TimeSpan.FromMinutes( 1 ), 120 );
        }

        private bool IsSecureDesktopRequest()
        {
#if NETFRAMEWORK
            if ( !WebRequestHelper.IsSecureConnection( System.Web.HttpContext.Current ) )
            {
                return false;
            }
#endif
            return ChatDesktopSignInHelper.Origin( RockRequestContext ) != null
                && !( Request.Content?.Headers.ContentLength > 8192 );
        }

        private bool HeaderEquals( string name, string value )
        {
            return Request.Headers.TryGetValues( name, out var values ) && values.SequenceEqual( new[] { value } );
        }

        private IActionResult DesktopRefused()
        {
            return ResponseMessage( new HttpResponseMessage( HttpStatusCode.Unauthorized )
            {
                Content = new StringContent( "{\"code\":\"desktop.refused\"}", Encoding.UTF8, "application/json" )
            } );
        }
    }
}
