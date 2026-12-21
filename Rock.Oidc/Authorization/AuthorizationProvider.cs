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
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

using AspNet.Security.OpenIdConnect.Primitives;

using Microsoft.Owin.Security;

using Owin.Security.OpenIdConnect.Extensions;
using Owin.Security.OpenIdConnect.Server;

using Rock.AI.Agent.Mcp;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Security;
using Rock.Utility;

namespace Rock.Oidc.Authorization
{
    /// <summary>
    /// Authorization Provider
    /// </summary>
    /// <seealso cref="OpenIdConnectServerProvider" />
    public class AuthorizationProvider : OpenIdConnectServerProvider
    {
        #region Keys

        private class TicketPropertyKey
        {
            public const string ClientIpAddress = "ClientIpAddress";
        }

        #endregion Keys

        #region OpenIdConnectServerProvider Implementation

        /// <summary>
        /// Represents an event called for each validated token request
        /// to allow the user code to decide how the request should be handled.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        public override Task HandleTokenRequest( HandleTokenRequestContext context )
        {
            if ( context.Request.IsAuthorizationCodeGrantType() || context.Request.IsRefreshTokenGrantType() )
            {
                var ticketUserName = context.Ticket?.Identity?.GetClaim( OpenIdConnectConstants.Claims.Username );
                if ( ticketUserName.IsNotNullOrWhiteSpace() )
                {
                    using ( var rockContext = new RockContext() )
                    {
                        var ticketLogin = new UserLoginService( rockContext ).GetByUserName( ticketUserName );
                        if ( !IsUserLoginAllowed( ticketLogin ) )
                        {
                            context.Reject(
                                error: OpenIdConnectConstants.Errors.InvalidGrant,
                                description: "The specified user is not allowed to sign in." );
                            return Task.CompletedTask;
                        }
                    }
                }

                if ( context.Request.IsAuthorizationCodeGrantType() )
                {
                    var props = context.Ticket?.Properties?.Dictionary;

                    // If they did not provide a code challenge during the
                    // authorization request, then there is no need to validate
                    // it during the token request.
                    if ( props == null || !props.TryGetValue( "pkce.code_challenge", out var storedChallenge ) )
                    {
                        return Task.CompletedTask;
                    }

                    // Validate the PKCE code challenge to ensure the token
                    // request is coming from the same client that made the
                    // authorization request.
                    var codeVerifier = context.Request.CodeVerifier;

                    if ( string.IsNullOrEmpty( codeVerifier ) )
                    {
                        context.Reject( OpenIdConnectConstants.Errors.InvalidRequest, "code_verifier is required" );
                        return Task.CompletedTask;
                    }

#if NET9_0_OR_GREATER
                    using ( var crypt = SHA256.Create() )
#else
                    using ( var crypt = new System.Security.Cryptography.SHA256Managed() )
#endif
                    {
                        var hash = crypt.ComputeHash( Encoding.UTF8.GetBytes( codeVerifier ) );

                        var computedChallenge = Convert.ToBase64String( hash )
                                .Replace( "+", "-" )
                                .Replace( "/", "_" )
                                .TrimEnd( '=' );

                        if ( computedChallenge != storedChallenge )
                        {
                            context.Reject( OpenIdConnectConstants.Errors.InvalidGrant, "Invalid code_verifier" );

                            return Task.CompletedTask;
                        }
                    }
                }

                // Let the Microsoft OIDC server implementation handle these requests automatically.
                //  1. If this is an `authorization_code` request, this means the individual has already authenticated
                //     using another Rock login approach, and the server can now decided if it's safe to issue an access
                //     token.
                //  2. If this is a `refresh_token` request, this also means the individual has already authenticated
                //     using another Rock login approach, but the previously-issued access token has expired. They are
                //     now attempting to exchange a previously-issued refresh token for a new access token; it's up to
                //     the server to decided if it's safe to issue a new access token.
                return Task.CompletedTask;
            }
            else if ( context.Request.IsPasswordGrantType() )
            {
                // OIDC password-grant flow intentionally does NOT create a
                // PersonSession. This endpoint exchanges credentials for an
                // OAuth access token; it does NOT authenticate the requesting
                // HTTP connection. Subsequent API calls made with the issued
                // bearer token flow through Rock.Rest's AuthenticateAttribute
                // and land in the ASOS bearer branch, which is also
                // non-participating (see the comments on AuthenticateAttribute
                // and PersonSession spec "API key requests" subsection).
                // AuthenticateAndTrack below continues to update
                // UserLogin.LastLoginDateTime as a side effect; that
                // behavior is preserved.
                UserLogin user = null;
                ClaimsIdentity identity = null;
                IEnumerable<string> allowedClientScopes = null;
                var loginValid = false;
                var isTwoFactorRequired = false;

                // Do all the data access here so we can dispose of the rock context asap.
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var userLoginService = new UserLoginService( rockContext );
                    user = userLoginService.GetByUserName( context.Request.Username );

                    if ( user == null )
                    {
                        context.Reject(
                            error: OpenIdConnectConstants.Errors.InvalidGrant,
                            description: "Invalid credentials." );
                        return Task.CompletedTask;
                    }

                    // Populate the entity type for use later.
                    _ = user.EntityType;

                    allowedClientScopes = RockIdentityHelper.NarrowRequestedScopesToApprovedScopes( rockContext, context.Request.ClientId, context.Request.GetScopes() ).ToList();
                    var allowedClientClaims = RockIdentityHelper.GetAllowedClientClaims( rockContext, context.Request.ClientId, allowedClientScopes );
                    identity = RockIdentityHelper.GetRockClaimsIdentity( user, allowedClientClaims, context.Request.ClientId );

                    isTwoFactorRequired = user.Person != null
                        && new SecuritySettingsService().SecuritySettings?.RequireTwoFactorAuthenticationForAccountProtectionProfiles?.Contains( user.Person.AccountProtectionProfile ) == true;

                    var component = AuthenticationContainer.GetComponent( user.EntityType.Name );
                    if ( component != null && component.IsActive && !component.RequiresRemoteAuthentication )
                    {
                        loginValid = component.AuthenticateAndTrack( user, context.Request.Password );
                        rockContext.SaveChanges();
                    }
                }

                if ( identity == null || allowedClientScopes == null )
                {
                    context.Reject(
                        error: OpenIdConnectConstants.Errors.InvalidClient,
                        description: "Invalid client configuration." );
                    return Task.CompletedTask;
                }

                if ( user == null || !loginValid )
                {
                    context.Reject(
                        error: OpenIdConnectConstants.Errors.InvalidGrant,
                        description: "Invalid credentials." );
                    return Task.CompletedTask;
                }

                // Ensure the user is allowed to sign in.
                if ( !user.IsConfirmed.HasValue || !user.IsConfirmed.Value || ( user.IsPasswordChangeRequired != null && user.IsPasswordChangeRequired.Value ) )
                {
                    context.Reject(
                        error: OpenIdConnectConstants.Errors.InvalidGrant,
                        description: "The specified user is not allowed to sign in." );
                    return Task.CompletedTask;
                }

                // The password grant can't collect a second factor, so these accounts must use the authorization code flow.
                if ( isTwoFactorRequired )
                {
                    context.Reject(
                        error: OpenIdConnectConstants.Errors.InvalidGrant,
                        description: "Two-factor authentication is required for this account. Sign in with the authorization code flow." );
                    return Task.CompletedTask;
                }

                // Create a new authentication ticket holding the user identity.
                var ticket = new AuthenticationTicket( identity, new AuthenticationProperties() );

                // Set the list of scopes granted to the client application.
                ticket.SetScopes( allowedClientScopes );

                // Set the resource servers the access token should be issued for.
                ticket.SetResources( "resource_server" );
                context.Validate( ticket );
            }
            else if ( context.Request.IsClientCredentialsGrantType() )
            {
                // We don't need to validate the client id here because it was already validated in the ValidateTokenRequest method.
                var identity = new ClaimsIdentity( OpenIdConnectServerDefaults.AuthenticationType );

                identity.AddClaim( OpenIdConnectConstants.Claims.Subject, context.Request.ClientId, OpenIdConnectConstants.Destinations.AccessToken );

                // Create a new authentication ticket holding the user identity.
                var ticket = new AuthenticationTicket( identity, new AuthenticationProperties() );

                context.Validate( ticket );
            }
            else
            {
                // Reject unsupported grant types.
                context.Reject(
                    error: OpenIdConnectConstants.Errors.UnsupportedGrantType,
                    description: $"The '{context.Request.GrantType}' grant type is not supported by this authorization server." );
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// Represents an event called for each request to the authorization endpoint
        /// to determine if the request is valid and should continue.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        public override async Task ValidateAuthorizationRequest( ValidateAuthorizationRequestContext context )
        {
            // Note: the OpenID Connect server middleware supports the authorization code, implicit and hybrid flows
            // but this authorization provider only accepts response_type=code authorization/authentication requests.
            // You may consider relaxing it to support the implicit or hybrid flows. In this case, consider adding
            // checks rejecting implicit/hybrid authorization requests when the client is a confidential application.
            if ( !context.Request.IsAuthorizationCodeFlow() )
            {
                context.Reject(
                    error: OpenIdConnectConstants.Errors.UnsupportedResponseType,
                    description: "Only the authorization code flow is supported by this authorization server." );

                return;
            }

            // Note: to support custom response modes, the OpenID Connect server middleware doesn't
            // reject unknown modes before the ApplyAuthorizationResponse event is invoked.
            // To ensure invalid modes are rejected early enough, a check is made here.
            if ( !context.Request.ResponseMode.IsNullOrWhiteSpace() && !context.Request.IsFormPostResponseMode() &&
                !context.Request.IsFragmentResponseMode() && !context.Request.IsQueryResponseMode() )
            {
                context.Reject(
                    error: OpenIdConnectConstants.Errors.InvalidRequest,
                    description: "The specified 'response_mode' is unsupported." );

                return;
            }

            // Retrieve the application details corresponding to the requested client_id.
            var rockContext = RockApp.Current.CreateRockContext();
            var authClientService = new AuthClientService( rockContext );
            var authClient = await authClientService.GetByClientIdAsync( context.ClientId );

            if ( authClient == null )
            {
                context.Reject(
                    error: OpenIdConnectConstants.Errors.InvalidClient,
                    description: "The specified client identifier is invalid." );

                return;
            }

            if ( context.Request.HasScope( McpAgentSignIn.InvokeScope )
                && !McpAgentSignIn.IsResourceValid( context.Request.GetParameters().Select( p => new KeyValuePair<string, string[]>( p.Key, ( string[] ) p.Value ) ) ) )
            {
                context.Reject(
                    error: "invalid_target",
                    description: "The 'resource' parameter must be the address of exactly one AI agent." );

                return;
            }

            if ( authClient.ClientSecretHash.IsNullOrWhiteSpace() )
            {
                var codeChallenge = context.Request.CodeChallenge;
                var codeChallengeMethod = context.Request.CodeChallengeMethod;

                // If there is no ClientSecretHash, then this must be a public
                // client and PKCE is required.
                if ( string.IsNullOrEmpty( codeChallenge ) )
                {
                    context.Reject(
                        OpenIdConnectConstants.Errors.InvalidRequest,
                        "code_challenge is required"
                    );

                    return;
                }

                if ( !string.Equals( codeChallengeMethod, "S256", StringComparison.Ordinal ) )
                {
                    context.Reject(
                        OpenIdConnectConstants.Errors.InvalidRequest,
                        "Only S256 code challenge method is supported"
                    );

                    return;
                }

                // Stash for later (used when creating the auth code)
                context.OwinContext.Set( "pkce.code_challenge", codeChallenge );
                context.OwinContext.Set( "pkce.code_challenge_method", codeChallengeMethod );
            }

            if ( context.RedirectUri.IsNotNullOrWhiteSpace() )
            {
                // Verify that the redirect URI is one of the URIs registered for
                // this client application.
                if ( !AuthClientService.IsRedirectUriAllowed( authClient, context.RedirectUri ) )
                {
                    context.Reject(
                        error: OpenIdConnectConstants.Errors.InvalidRequest,
                        description: "The specified 'redirect_uri' is invalid." );

                    return;
                }

                context.Validate( context.RedirectUri );
            }
            else
            {
                if ( !AuthClientService.AreRedirectUrisValid( authClient ) )
                {
                    context.Reject(
                        error: OpenIdConnectConstants.Errors.InvalidRequest,
                        description: "The specified 'redirect_uri' is invalid." );

                    return;
                }

                context.Validate( authClient.RedirectUri );
            }
        }

        /// <summary>
        /// Represents an event called when serializing an authorization code.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        public override Task SerializeAuthorizationCode( SerializeAuthorizationCodeContext context )
        {
            /*
                6/18/2025 - JPH

                The OIDC flows that are used by Rock involve a final, back-channel (server-to-server) code-for-token
                exchange. With this in mind, we need to take this front-channel opportunity to set the individual's
                actual IP address as a property on the ticket so we can retrieve and properly log it during that later
                stage of the flow. Otherwise, we'll end up logging the OIDC client's server IP address, since it will be
                responsible for making the final, back-channel request to get the token.

                Reason: Ensure the individual's actual IP address is logged within their login history record.
                https://github.com/SparkDevNetwork/Rock/issues/6340
             */

            var clientIpAddress = WebRequestHelper.GetClientIpAddress( context?.OwinContext );
            if ( clientIpAddress.IsNotNullOrWhiteSpace() )
            {
                context.Ticket.SetProperty( TicketPropertyKey.ClientIpAddress, clientIpAddress );
            }

            // Store the PKCE challenge information into the ticket for later
            // validation during the token request.
            var challenge = context.OwinContext.Get<string>( "pkce.code_challenge" );
            var method = context.OwinContext.Get<string>( "pkce.code_challenge_method" );

            if ( challenge != null )
            {
                context.Ticket.SetProperty( "pkce.code_challenge", challenge );
                context.Ticket.SetProperty( "pkce.code_challenge_method", method );
            }


            return base.SerializeAuthorizationCode( context );
        }

        /// <summary>
        /// Represents an event called for each request to the token endpoint
        /// to determine if the request is valid and should continue.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        public override async Task ValidateTokenRequest( ValidateTokenRequestContext context )
        {
            // Accept the authorization code, refresh token, password and client credentials grant types.
            if ( !context.Request.IsAuthorizationCodeGrantType() && !context.Request.IsRefreshTokenGrantType()
                && !context.Request.IsPasswordGrantType() && !context.Request.IsClientCredentialsGrantType() )
            {
                context.Reject(
                    error: OpenIdConnectConstants.Errors.UnsupportedGrantType,
                    description: $"The '{context.Request.GrantType}' grant type is not supported by this authorization server." );

                return;
            }

            if ( context.ClientId.IsNullOrWhiteSpace() )
            {
                context.Reject(
                    error: OpenIdConnectConstants.Errors.InvalidRequest,
                    description: "The mandatory 'client_id' parameter is missing." );
                return;
            }

            // Retrieve the application details corresponding to the requested client_id.
            var rockContext = RockApp.Current.CreateRockContext();
            var authClientService = new AuthClientService( rockContext );
            var authClient = await authClientService.GetByClientIdAndSecretAsync( context.ClientId, context.ClientSecret );

            if ( authClient == null )
            {
                context.Reject(
                    error: OpenIdConnectConstants.Errors.InvalidClient,
                    description: "The specified client credentials are invalid." );

                return;
            }

            // Self-registered (DCR) and CIMD clients are only offered the authorization code flow.
            var isSelfRegisteredClient = authClient.Id == 0 || AuthClientService.IsDynamicClient( authClient );
            var isBrowserSignInGrant = context.Request.IsAuthorizationCodeGrantType() || context.Request.IsRefreshTokenGrantType();

            if ( isSelfRegisteredClient && !isBrowserSignInGrant )
            {
                context.Reject(
                    error: OpenIdConnectConstants.Errors.UnsupportedGrantType,
                    description: "Only authorization code and refresh token grant types are accepted for this client." );

                return;
            }

            context.Validate();
        }

        /// <summary>
        /// Represents an event called for each request to the logout endpoint
        /// to determine if the request is valid and should continue.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        public override async Task ValidateLogoutRequest( ValidateLogoutRequestContext context )
        {
            // When provided, post_logout_redirect_uri must exactly
            // match the address registered by the client application.
            if ( !context.PostLogoutRedirectUri.IsNullOrWhiteSpace() )
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var authClientService = new AuthClientService( rockContext );
                var authClient = await authClientService.GetByPostLogoutRedirectUrlAsync( context.PostLogoutRedirectUri );

                if ( authClient == null )
                {
                    context.Reject(
                    error: OpenIdConnectConstants.Errors.InvalidRequest,
                    description: "The specified 'post_logout_redirect_uri' is invalid." );

                    return;
                }
            }

            context.Validate();
        }

        /// <summary>
        /// Represents an event called for each validated userinfo request
        /// to allow the user code to decide how the request should be handled.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        /// <returns>A <see cref="T:System.Threading.Tasks.Task" /> that can be used to monitor the asynchronous operation.</returns>
        public override Task HandleUserinfoRequest( HandleUserinfoRequestContext context )
        {
            var result = base.HandleUserinfoRequest( context );
            var clientId = context.Ticket?.Identity?.GetClaim( "client_id" );
            var userName = context.Ticket?.Identity?.GetClaim( "username" );
            if ( clientId.IsNullOrWhiteSpace() || userName.IsNullOrWhiteSpace() )
            {
                return result;
            }

            // Populate requested/allowed claims
            // See https://github.com/aspnet-contrib/AspNet.Security.OpenIdConnect.Server/issues/543
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var authClient = new AuthClientService( rockContext ).GetByClientId( clientId );
                var user = new UserLoginService( rockContext ).GetByUserName( userName );
                if ( authClient == null || !IsUserLoginAllowed( user ) )
                {
                    context.Reject(
                        error: OpenIdConnectConstants.Errors.InvalidToken,
                        description: "The specified access token is no longer valid." );
                    return result;
                }

                var requestedScopes = context.Ticket?.GetScopes();
                var clientAllowedScopes = RockIdentityHelper.NarrowRequestedScopesToApprovedScopes( rockContext, clientId, requestedScopes );
                var clientAllowedClaims = RockIdentityHelper.GetAllowedClientClaims( rockContext, clientId, clientAllowedScopes );
                var claimsIdentity = RockIdentityHelper.GetRockClaimsIdentity( user, clientAllowedClaims, clientId );

                foreach ( var claim in claimsIdentity?.Claims )
                {
                    context.Claims.Add( claim.Type, claim.Value );
                }
            }

            return result;
        }

        /// <summary>
        /// Determines whether the login exists and is confirmed and not locked out.
        /// </summary>
        /// <param name="userLogin">The login to check.</param>
        /// <returns><c>true</c> if the login may be used to authenticate; otherwise <c>false</c>.</returns>
        private static bool IsUserLoginAllowed( UserLogin userLogin )
        {
            return userLogin != null
                && ( userLogin.IsConfirmed ?? true )
                && !( userLogin.IsLockedOut ?? false );
        }

        /// <summary>
        /// Represents an event called for each validated configuration request
        /// to allow the user code to decide how the request should be handled.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        /// <returns>A <see cref="T:System.Threading.Tasks.Task" /> that can be used to monitor the asynchronous operation.</returns>
        public override Task HandleConfigurationRequest( HandleConfigurationRequestContext context )
        {
            var result = base.HandleConfigurationRequest( context );
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var activeScopes = RockIdentityHelper.GetActiveAuthScopes( rockContext );
                context.Scopes.UnionWith( activeScopes );

                var activeClaims = RockIdentityHelper.GetActiveAuthClaims( rockContext, activeScopes );
                context.Claims.UnionWith( activeClaims );
            }

            return result;
        }

        #region Save Outcomes to HistoryLogin

        /// <summary>
        /// Represents an event called before the authorization response is returned to the caller.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        /// <returns>A <see cref="T:System.Threading.Tasks.Task" /> that can be used to monitor the asynchronous operation.</returns>
        public override Task ApplyAuthorizationResponse( ApplyAuthorizationResponseContext context )
        {
            // Only log failures here; successes will be logged elsewhere.
            var isFailure = context?.Response?.Error.IsNotNullOrWhiteSpace() == true;
            if ( isFailure )
            {
                new HistoryLogin
                {
                    UserName = context.Ticket?.Identity?.GetClaim( OpenIdConnectConstants.Claims.Username ),
                    AuthClientClientId = context.Request?.ClientId,
                    WasLoginSuccessful = false,
                    LoginFailureReason = GetLoginFailureReason( context.Response.Error ),
                    LoginFailureMessage = context.Response.ErrorDescription
                        ?.ReplaceWhileExists( "User", "Individual" )
                        ?.ReplaceWhileExists( "user", "individual" )
                }.SaveAfterDelay();
            }

            return base.ApplyAuthorizationResponse( context );
        }

        /// <summary>
        /// Represents an event called before the token response is returned to the caller.
        /// </summary>
        /// <param name="context">The context instance associated with this event.</param>
        /// <returns>A <see cref="T:System.Threading.Tasks.Task" /> that can be used to monitor the asynchronous operation.</returns>
        public override Task ApplyTokenResponse( ApplyTokenResponseContext context )
        {
            if ( context != null )
            {
                // Retrieve the front-channel IP address that was stored within the ticket.
                var clientIpAddress = context.Ticket?.GetProperty( TicketPropertyKey.ClientIpAddress );

                // Log all outcomes. It's unlikely that a failure would occur at this stage, but it is possible.
                new HistoryLogin
                {
                    UserName = context.Ticket?.Identity?.GetClaim( OpenIdConnectConstants.Claims.Username ),
                    ClientIpAddress = clientIpAddress,
                    AuthClientClientId = context.Request?.ClientId,
                    WasLoginSuccessful = context.Ticket != null && context.Response?.Error.IsNullOrWhiteSpace() == true,
                    LoginFailureReason = GetLoginFailureReason( context.Response?.Error ),
                    LoginFailureMessage = context.Response?.ErrorDescription
                        ?.ReplaceWhileExists( "User", "Individual" )
                        ?.ReplaceWhileExists( "user", "individual" )
                }.SaveAfterDelay();
            }

            return base.ApplyTokenResponse( context );
        }

        /// <summary>
        /// Gets the <see cref="LoginFailureReason"/> for the provided error.
        /// </summary>
        /// <param name="error">The error for which to get the failure reason.</param>
        /// <returns>The failure reason.</returns>
        private LoginFailureReason? GetLoginFailureReason( string error )
        {
            if ( error.IsNullOrWhiteSpace() )
            {
                return null;
            }

            switch ( error )
            {
                case OpenIdConnectConstants.Errors.InvalidClient:
                    return LoginFailureReason.InvalidOidcClientId;
                default:
                    return LoginFailureReason.Other;
            }
        }

        #endregion Save Outcomes to HistoryLogin

        #endregion OpenIdConnectServerProvider Implementation
    }
}