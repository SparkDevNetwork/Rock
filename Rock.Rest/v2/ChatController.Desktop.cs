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
        /// A top-level form navigation returns the code only in the redirect.
        /// </summary>
        [HttpPost]
        [Route( "desktop/open" )]
        [ProducesResponse( HttpStatusCode.SeeOther )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [SystemGuid.RestActionGuid( "008D72E4-A75E-497F-A50A-C9B6636C23AE" )]
        public async Task<IActionResult> OpenDesktop()
        {
            if ( !AllowDesktopRequest( "open" ) )
            {
                return StatusCode( ( HttpStatusCode ) 429 );
            }

            if ( !IsSecureDesktopRequest()
                || Request.Content?.Headers.ContentType?.MediaType != "application/x-www-form-urlencoded"
                || !HeaderEquals( "Sec-Fetch-Site", "same-origin" )
                || !HeaderEquals( "Sec-Fetch-Mode", "navigate" )
                || !HeaderEquals( "Sec-Fetch-Dest", "document" )
                || !HeaderEquals( "Origin", RockRequestContext.RequestUri.GetLeftPart( UriPartial.Authority ) ) )
            {
                return DesktopRefused();
            }

            var form = await Request.Content.ReadAsFormDataAsync();
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                var location = ChatDesktopSignInHelper.Open( RockRequestContext, context, form["RequestToken"], form["SwitchAccount"] == "1" );
                if ( location == null )
                {
                    return DesktopRefused();
                }

                var response = new HttpResponseMessage( HttpStatusCode.SeeOther );
                response.Headers.Location = location;
                return ResponseMessage( response );
            }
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
