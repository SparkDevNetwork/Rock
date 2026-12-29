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
using System.Collections.Generic;
using System.IO;
using System.Text;

using Microsoft.Owin;

using Rock.Configuration;
using Rock.Model;
using Rock.Oidc.Configuration;
using Rock.Security;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.Oidc
{
    /// <summary>
    /// Provides support for required endpoints to support dynamic registration
    /// of OAuth clients. This is used by MCP.
    /// </summary>
    internal class DynamicRegistrationMiddleware : OwinMiddleware
    {
        #region Constants

        /// <summary>
        /// The template for the /.well-known/oauth-protected-resource response.
        /// </summary>
        private const string ProtectedResourceTemplate = @"{{
  ""resource"": ""{1}"",
  ""authorization_servers"": [
    ""{0}""
  ],
  ""scopes_supported"": [""mcp:invoke""]
}}
";

        /// <summary>
        /// The template for the /.well-known/oauth-authorization-server response.
        /// </summary>
        private const string AuthorizationServerTemplate = @"{{
  ""issuer"": ""{0}"",
  ""authorization_endpoint"": ""{0}/Auth/Authorize"",
  ""token_endpoint"": ""{0}/Auth/Token"",
  ""registration_endpoint"": ""{0}/Auth/Register"",
  ""client_id_metadata_document_supported"": true,
  ""response_types_supported"": [""code""],
  ""grant_types_supported"": [""authorization_code"", ""refresh_token""],
  ""code_challenge_methods_supported"": [""S256""],
  ""token_endpoint_auth_methods_supported"": [""client_secret_basic"", ""client_secret_post"", ""none""]
}}
";

        /// <summary>
        /// The rate limiter key used to count client registration requests
        /// per client IP address.
        /// </summary>
        private const string RegisterRateLimitKey = "oidc-dcr-register-ip";

        /// <summary>
        /// The rate limiter key used to count client registration requests
        /// from all clients combined. It must not start with
        /// <see cref="RegisterRateLimitKey"/> so the two counts stay separate.
        /// </summary>
        private const string RegisterAllRateLimitKey = "oidc-dcr-register-all";

        /// <summary>
        /// The largest registration request body, in bytes, that will be read.
        /// Real registration bodies are a few hundred bytes.
        /// </summary>
        private const int MaxRegisterBodyBytes = 16 * 1024;

        /// <summary>
        /// The maximum number of redirect URIs a single registration can include.
        /// </summary>
        private const int MaxRedirectUris = 10;

        /// <summary>
        /// The maximum number of registration requests allowed from a single
        /// client IP address within <see cref="RegisterRateLimitPeriod"/>.
        /// </summary>
        private const int MaxRegistrationsPerIpPerPeriod = 20;

        /// <summary>
        /// The maximum number of registration requests allowed from all
        /// clients combined within <see cref="RegisterRateLimitPeriod"/>.
        /// </summary>
        private const int MaxRegistrationsPerPeriod = 500;

        /// <summary>
        /// The window that registration requests are counted in.
        /// </summary>
        private static readonly TimeSpan RegisterRateLimitPeriod = TimeSpan.FromHours( 1 );

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a new instance of <see cref="DynamicRegistrationMiddleware"/>.
        /// </summary>
        /// <param name="next">The next middleware in the OWIN pipeline.</param>
        public DynamicRegistrationMiddleware( OwinMiddleware next )
            : base( next )
        {
        }

        #endregion

        #region Methods

        /// <inheritdoc/>
        public override async System.Threading.Tasks.Task Invoke( IOwinContext context )
        {
            if ( context.Request.Path.StartsWithSegments( new PathString( "/.well-known/oauth-protected-resource/api/v2/mcp" ) ) )
            {
                // The request is for an MCP protected resource.
                var hostUri = GetOriginalHostUri( context );
                var resourceUriBuilder = new UriBuilder( hostUri )
                {
                    Path = context.Request.Path.ToString().Substring( 37 ),
                    Query = string.Empty
                };

                context.Response.ContentType = "application/json";
                context.Response.Write( string.Format( ProtectedResourceTemplate, hostUri.ToString().RemoveTrailingForwardslash(), resourceUriBuilder.Uri ) );

                return;
            }
            else if ( context.Request.Path == new PathString( "/.well-known/oauth-authorization-server" ) )
            {
                // The request is for the authorization server metadata document.
                var hostUri = GetOriginalHostUri( context );

                context.Response.ContentType = "application/json";
                context.Response.Write( string.Format( AuthorizationServerTemplate, hostUri.ToString().RemoveTrailingForwardslash() ) );

                return;
            }
            else if ( context.Request.Path == new PathString( Paths.RegisterPath ) && context.Request.Method == "POST" )
            {
                // The request is to dynamically register a new client
                // application. This is used by legacy MCP clients to create
                // a new client for each connected instance.

                // Count every registration request, valid or not, across all
                // clients and per client IP address before doing any work.
                // The shared limit is checked first so a refused request adds
                // no per-address entry.
                var isAllowedForAll = RateLimiterCache.TryRecordAction( RegisterAllRateLimitKey, string.Empty, RegisterRateLimitPeriod, MaxRegistrationsPerPeriod );
                var isAllowed = isAllowedForAll;

                if ( isAllowedForAll )
                {
                    var clientIpAddress = WebRequestHelper.GetClientIpAddress( context );

                    isAllowed = RateLimiterCache.TryRecordAction( RegisterRateLimitKey, clientIpAddress, RegisterRateLimitPeriod, MaxRegistrationsPerIpPerPeriod );

                    if ( !isAllowed )
                    {
                        RateLimiterCache.ReleaseAction( RegisterAllRateLimitKey, string.Empty );
                    }
                }

                if ( !isAllowed )
                {
                    context.Response.StatusCode = 429;
                    context.Response.Headers.Set( "Retry-After", "3600" );
                    context.Response.ContentType = "application/json";
                    context.Response.Write( new
                    {
                        error = "temporarily_unavailable",
                        error_description = "Too many registration requests. Try again later."
                    }.ToJson() );

                    return;
                }

                var bodyBytes = ReadBodyWithLimit( context.Request, MaxRegisterBodyBytes );

                if ( bodyBytes == null )
                {
                    context.Response.StatusCode = 413;
                    context.Response.ContentType = "application/json";
                    context.Response.Write( new
                    {
                        error = "invalid_client_metadata",
                        error_description = "The request is too large."
                    }.ToJson() );

                    return;
                }

                var json = Encoding.UTF8.GetString( bodyBytes );
                RegisterRequest request;

                try
                {
                    request = json.FromJsonOrThrow<RegisterRequest>();
                }
                catch
                {
                    // Error code from RFC 7591 section 3.2.2.
                    context.Response.StatusCode = 400;
                    context.Response.ContentType = "application/json";
                    context.Response.Write( new
                    {
                        error = "invalid_client_metadata",
                        error_description = "The request body is not valid."
                    }.ToJson() );

                    return;
                }

                if ( request?.redirect_uris != null && request.redirect_uris.Count > MaxRedirectUris )
                {
                    // Error code from RFC 7591 section 3.2.2.
                    context.Response.StatusCode = 400;
                    context.Response.ContentType = "application/json";
                    context.Response.Write( new
                    {
                        error = "invalid_redirect_uri",
                        error_description = "One or more redirect URIs are not allowed."
                    }.ToJson() );

                    return;
                }

                var clientId = $"{AuthClientService.DynamicClientIdPrefix}{Guid.NewGuid()}";
                var clientSecret = Guid.NewGuid().ToString();

                var entityTypeName = EntityTypeCache.Get<Rock.Security.Authentication.Database>().Name;
                var databaseAuth = AuthenticationContainer.GetComponent( entityTypeName ) as Rock.Security.Authentication.Database;
                var encryptedClientSecret = databaseAuth.EncryptString( clientSecret );

                var authClient = new AuthClient
                {
                    AllowUserApiAccess = false,
                    AllowedClaims = "[]",
                    AllowedScopes = AuthClientService.AllowedDynamicScopes.ToJson(),
                    ScopeApprovalExpiration = 365,
                    IsActive = true,
                    Name = request?.client_name,
                    ClientId = clientId,
                    ClientSecretHash = encryptedClientSecret,
                    RedirectUri = request?.redirect_uris?.JoinStrings( "," ),
                    PostLogoutRedirectUri = GlobalAttributesCache.Get().GetValue( "PublicApplicationRoot" ),
                };

                if ( !AuthClientService.AreRedirectUrisValid( authClient ) )
                {
                    // Error code from RFC 7591 section 3.2.2.
                    context.Response.StatusCode = 400;
                    context.Response.ContentType = "application/json";
                    context.Response.Write( new
                    {
                        error = "invalid_redirect_uri",
                        error_description = "One or more redirect URIs are not allowed."
                    }.ToJson() );

                    return;
                }

                if ( !AuthClientService.IsClientNameValid( authClient.Name ) )
                {
                    // Error code from RFC 7591 section 3.2.2.
                    context.Response.StatusCode = 400;
                    context.Response.ContentType = "application/json";
                    context.Response.Write( new
                    {
                        error = "invalid_client_metadata",
                        error_description = "The client name is not allowed."
                    }.ToJson() );

                    return;
                }

                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    new AuthClientService( rockContext ).Add( authClient );

                    rockContext.SaveChanges();
                }

                var response = new RegisterResponse
                {
                    client_id = clientId,
                    client_id_issued_at = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    client_secret = clientSecret,
                    token_endpoint_auth_method = "client_secret_basic",
                    redirect_uris = request.redirect_uris,
                    grant_types = new List<string> { "authorization_code" },
                    response_types = new List<string> { "code" },
                    scope = string.Empty,
                };

                context.Response.ContentType = "application/json";
                context.Response.Write( response.ToJson() );

                return;
            }

            await Next.Invoke( context );
        }

        /// <summary>
        /// Gets the original hostname <see cref="Uri"/> for the request, taking
        /// into account common headers that may be added by reverse proxies and
        /// load balancers.
        /// </summary>
        /// <param name="context">The OWIN context for the request.</param>
        /// <returns>A new <see cref="Uri"/> instance that contains the original request information.</returns>
        private Uri GetOriginalHostUri( IOwinContext context )
        {
            var request = context.Request;
            var uriBuilder = new UriBuilder( request.Uri )
            {
                Path = string.Empty,
                Query = string.Empty
            };

            var forwardedHost = request.Headers["X-Forwarded-Host"] ?? request.Headers["X-Original-Host"] ?? request.Headers["weglot-forwarded-host"];

            if ( !string.IsNullOrEmpty( forwardedHost ) )
            {
                uriBuilder.Scheme = request.Headers["X-Forwarded-Proto"]?.ToString() ?? request.Scheme;
                uriBuilder.Host = forwardedHost;

                // If we have the original port then use it, otherwise reset to default port.
                if ( request.Headers["X-Forwarded-Port"] != null )
                {
                    uriBuilder.Port = request.Headers["X-Forwarded-Port"].AsIntegerOrNull() ?? -1;
                }
                else
                {
                    uriBuilder.Port = -1;
                }
            }

            return uriBuilder.Uri;
        }

        /// <summary>
        /// Reads the request body, stopping once more than the maximum number
        /// of bytes has been read. The Content-Length header is checked first
        /// so a declared large body is refused without reading it.
        /// </summary>
        /// <param name="request">The OWIN request whose body will be read.</param>
        /// <param name="maxBytes">The maximum number of bytes allowed in the body.</param>
        /// <returns>The body bytes, or <c>null</c> if the body is larger than <paramref name="maxBytes"/>.</returns>
        private static byte[] ReadBodyWithLimit( IOwinRequest request, int maxBytes )
        {
            var contentLength = request.Headers["Content-Length"].AsIntegerOrNull();

            if ( contentLength.HasValue && contentLength.Value > maxBytes )
            {
                return null;
            }

            // Read up to one byte past the limit so a body without a
            // Content-Length header that is too large can be detected.
            using ( var memoryStream = new MemoryStream() )
            {
                var buffer = new byte[4096];
                var bytesRead = 0;

                while ( memoryStream.Length <= maxBytes
                    && ( bytesRead = request.Body.Read( buffer, 0, ( int ) Math.Min( buffer.Length, maxBytes + 1 - memoryStream.Length ) ) ) > 0 )
                {
                    memoryStream.Write( buffer, 0, bytesRead );
                }

                if ( memoryStream.Length > maxBytes )
                {
                    return null;
                }

                return memoryStream.ToArray();
            }
        }

        #endregion

        #region Support Classes

        private class RegisterRequest
        {
            public List<string> redirect_uris { get; set; }

            public string token_endpoint_auth_method { get; set; }

            public List<string> grant_types { get; set; }

            public List<string> response_types { get; set; }

            public string client_name { get; set; }

            public string client_uri { get; set; }

            public string scope { get; set; }
        }

        private class RegisterResponse
        {
            public string client_id { get; set; }

            public long client_id_issued_at { get; set; }

            public string client_secret { get; set; }

            public string token_endpoint_auth_method { get; set; }

            public List<string> redirect_uris { get; set; }

            public List<string> grant_types { get; set; }

            public List<string> response_types { get; set; }

            public string scope { get; set; }
        }

        #endregion
    }
}
