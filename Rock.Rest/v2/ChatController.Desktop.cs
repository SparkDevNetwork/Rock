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
using System.Threading.Tasks;

using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Utility;
using Rock.Web.Cache;

#if NETFRAMEWORK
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
        /// Only the same-origin approval form may open the desktop.
        /// </summary>
        [HttpPost]
        [Route( "desktop/open" )]
        [ProducesResponse( HttpStatusCode.OK )]
        [ProducesResponse( HttpStatusCode.SeeOther )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [SystemGuid.RestActionGuid( "008D72E4-A75E-497F-A50A-C9B6636C23AE" )]
        public async Task<IActionResult> OpenDesktop()
        {
            if ( !AllowDesktopRequest( "open" ) )
            {
                return DesktopOpenFailed( ( HttpStatusCode ) 429 );
            }

            if ( !IsSecureDesktopRequest()
                || Request.Content?.Headers.ContentType?.MediaType != "application/x-www-form-urlencoded"
                || !HeaderEquals( "Sec-Fetch-Site", "same-origin" )
                || !HeaderEquals( "Sec-Fetch-Mode", "navigate" )
                || !HeaderEquals( "Sec-Fetch-Dest", "document" )
                || !HeaderEquals( "Origin", RockRequestContext.RequestUri.GetLeftPart( UriPartial.Authority ) ) )
            {
                return DesktopOpenFailed( HttpStatusCode.Unauthorized );
            }

            var form = await Request.Content.ReadAsFormDataAsync();
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                var location = ChatDesktopSignInHelper.Open( RockRequestContext, context, form["RequestToken"], form["SwitchAccount"] == "1" );
                return location == null
                    ? DesktopOpenFailed( HttpStatusCode.Unauthorized )
                    : ResponseMessage( DesktopOpenResponse( location ) );
            }
        }

        /// <summary>
        /// A form-action policy applies to redirects too. Finish the POST on Rock
        /// before opening the app, without putting the code in a web URL or a link.
        /// </summary>
        internal static HttpResponseMessage DesktopOpenResponse( Uri location )
        {
            if ( location.Scheme == Uri.UriSchemeHttps )
            {
                // Switch account and expired requests return to the chat page.
                var redirect = new HttpResponseMessage( HttpStatusCode.SeeOther );
                redirect.Headers.Location = location;
                return redirect;
            }

            return DesktopPage( HttpStatusCode.OK, location );
        }

        private IActionResult DesktopOpenFailed( HttpStatusCode status )
        {
#if NETFRAMEWORK
            System.Web.HttpContext.Current.Response.SuppressFormsAuthenticationRedirect = true;
            System.Web.HttpContext.Current.Response.TrySkipIisCustomErrors = true;
#endif
            return ResponseMessage( DesktopPage( status, null ) );
        }

        private static HttpResponseMessage DesktopPage( HttpStatusCode status, Uri location )
        {
            var nonce = Guid.NewGuid().ToString( "N" );
            var content = location == null
                ? "<h1>Rock Chat couldn't sign you in.</h1><p>Return to Rock Chat and press Sign in to try again.</p>"
                : "<h1>Open Rock Chat</h1><p>Choose Open if your browser asks. Once Rock Chat opens, you can close this tab.</p>"
                    + "<p>If nothing happens, return to Rock Chat and press Sign in again.</p>"
                    + $"<script nonce=\"{nonce}\">document.currentScript.remove(); location.replace({JsonSerializer.Serialize( location.AbsoluteUri )});</script>";
            var response = new HttpResponseMessage( status )
            {
                Content = new StringContent(
                    "<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
                    + $"<title>Rock Chat</title><style nonce=\"{nonce}\">body{{font:1rem/1.5 system-ui;max-width:32rem;margin:12vh auto;padding:1rem}}</style>"
                    + $"<main>{content}</main></html>", Encoding.UTF8, "text/html" )
            };
            response.Headers.Add( "Content-Security-Policy", $"default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'" );
            return response;
        }

        /// <summary>
        /// Accepts only a native JSON POST. Parse here so malformed bodies get the same refusal.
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

            if ( !IsSecureDesktopRequest()
                || !ChatDesktopSignInHelper.IsAppRequest( Request.Headers.Contains( "Origin" ), Request.Content?.Headers.ContentType?.MediaType ) )
            {
                return DesktopRefused();
            }

            string code;
            string verifier;
            try
            {
                using ( var body = JsonDocument.Parse( await Request.Content.ReadAsByteArrayAsync() ) )
                {
                    var root = body.RootElement;
                    if ( root.ValueKind != JsonValueKind.Object
                        || !root.TryGetProperty( "code", out var value ) || value.ValueKind != JsonValueKind.String
                        || !root.TryGetProperty( "verifier", out var proof ) || proof.ValueKind != JsonValueKind.String )
                    {
                        return DesktopRefused();
                    }

                    code = value.GetString();
                    verifier = proof.GetString();
                }
            }
            catch ( Exception ex ) when ( ex is JsonException || ex is InvalidOperationException )
            {
                return DesktopRefused();
            }

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                return ChatDesktopSignInHelper.SignIn( RockRequestContext, context, code, verifier )
                    ? StatusCode( HttpStatusCode.NoContent )
                    : DesktopRefused();
            }
        }

        private bool AllowDesktopRequest( string action )
        {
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
                && Request.Content != null && !( Request.Content.Headers.ContentLength > 8192 );
        }

        private bool HeaderEquals( string name, string value )
        {
            return Request.Headers.TryGetValues( name, out var values ) && values.SequenceEqual( new[] { value } );
        }

        private IActionResult DesktopRefused()
        {
#if NETFRAMEWORK
            System.Web.HttpContext.Current.Response.SuppressFormsAuthenticationRedirect = true;
            System.Web.HttpContext.Current.Response.TrySkipIisCustomErrors = true;
#endif
            return ResponseMessage( new HttpResponseMessage( HttpStatusCode.Unauthorized )
            {
                Content = new StringContent( "{\"code\":\"desktop.refused\"}", Encoding.UTF8, "application/json" )
            } );
        }
    }
}
