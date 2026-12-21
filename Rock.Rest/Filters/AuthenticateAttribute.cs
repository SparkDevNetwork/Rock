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
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Claims;
using System.Security.Principal;
using System.ServiceModel.Channels;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;

using Microsoft.Extensions.DependencyInjection;

using Rock.AI.Agent.Mcp;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Rest.Jwt;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Rest.Filters
{
    /// <summary>
    /// 
    /// </summary>
    /// <seealso cref="System.Web.Http.Filters.AuthorizationFilterAttribute" />
    public class AuthenticateAttribute : AuthorizationFilterAttribute
    {
        /// <summary>
        /// Standard Claims needed for OIDC Authentication.
        /// </summary>
        private class Claims
        {
            /// <summary>
            /// The username
            /// </summary>
            public const string Username = "username";

            /// <summary>
            /// The client identifier
            /// </summary>
            public const string ClientId = "client_id";

            /// <summary>
            /// The list of scopes, separated by spaces.
            /// </summary>
            public const string Scope = "scope";
        }

        /// <summary>
        /// Calls when a process requests authorization.
        /// </summary>
        /// <param name="actionContext">The action context, which encapsulates information for using <see cref="T:System.Web.Http.Filters.AuthorizationFilterAttribute" />.</param>
        public override void OnAuthorization( HttpActionContext actionContext )
        {
            // Each helper attempts one authentication state and returns true when
            // it has handled the request - either by authenticating the caller or
            // by rejecting it (e.g. a PIN login). A false result means "not my
            // case, try the next state." When none handle the request it proceeds
            // anonymously, which downstream authorization filters enforce.
            if ( TryAuthenticateFromCurrentPrincipal( actionContext ) )
            {
                return;
            }

            if ( TryAuthenticateFromOidcToken( actionContext ) )
            {
                return;
            }

            if ( TryAuthenticateFromApiKey( actionContext ) )
            {
                return;
            }

            if ( TryAuthenticateFromJwt( actionContext ) )
            {
                return;
            }
        }

        /// <summary>
        /// Attempts to authenticate the request from the <c>.ROCK</c> cookie session
        /// resolved earlier in the pipeline and exposed on
        /// <see cref="RockRequestContext"/>. This is the common case. A resolved
        /// <see cref="Rock.Model.PersonSession"/> means the caller is
        /// cookie-authenticated - including <c>Impersonation</c> / <c>UserToken</c>
        /// sessions that carry a current person but no backing <see cref="UserLogin"/>
        /// (and therefore no principal). The current identity is already set on the
        /// request context by the pipeline; this state validates it and forwards a
        /// Web API principal for <see cref="UserLogin"/>-backed sessions.
        /// </summary>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <returns><c>true</c> when the request has been handled (authenticated or rejected) and no further authentication should be attempted; otherwise <c>false</c>.</returns>
        private bool TryAuthenticateFromCurrentPrincipal( HttpActionContext actionContext )
        {
            var requestContext = TryGetRequestContext( actionContext );

            // A resolved PersonSession means the .ROCK cookie authenticated the
            // caller. Detect it here on the RockRequestContext rather than reading
            // Thread.CurrentPrincipal, which the pipeline only sets for
            // UserLogin-backed sessions - Impersonation / UserToken sessions have a
            // current person but no principal, and were previously treated as
            // anonymous by the REST pipeline.
            if ( requestContext?.PersonSession == null )
            {
                return false;
            }

            /*
                10/28/26 - CLAUDE

                A UserToken (rckipid) session is only re-checked against its
                token on page loads, so REST calls kept working after the token
                was deleted or expired. Re-check it here. No page is passed: a
                REST call carries no page we can trust, so the token's page
                scope is enforced on page loads and block actions instead. Only
                UserToken sessions pay for the token read.

                Reason: A revoked or expired token must also stop REST calls.
            */
            if ( requestContext.PersonSession.CreationSource == PersonSessionCreationSource.UserToken )
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    new PersonSessionService( rockContext ).RevalidateUserTokenSession( requestContext, null );
                }

                // A failed check ended the session and cleared the identity, so
                // let the other credentials be tried and otherwise stay anonymous.
                if ( requestContext.PersonSession == null )
                {
                    return false;
                }
            }

            var currentUser = requestContext.CurrentUser;

            // PIN authentications are not permitted to access the REST API.
            // A .ROCK session can never be backed by a PIN login (the login
            // paths reject them), so this is defense-in-depth against the
            // current user having been established as a PIN login upstream.
            if ( IsPinAuthentication( currentUser ) )
            {
                actionContext.Response = new HttpResponseMessage( HttpStatusCode.Unauthorized );
                return true;
            }

            // Forward a Web API principal for UserLogin-backed sessions so the
            // framework sees an authenticated request. Impersonation / UserToken
            // sessions have no UserLogin (hence no username to build a principal
            // from); they authenticate at the Rock layer via
            // RockRequestContext.CurrentPerson (ApiControllerBase.GetPerson), which
            // is what Rock's REST authorization reads. The current identity is
            // already set on the request context by the pipeline, so nothing else
            // needs to be set here.
            if ( currentUser != null )
            {
                var principal = new GenericPrincipal( new GenericIdentity( currentUser.UserName ), null );
                actionContext.Request.SetUserPrincipal( principal );
            }

            requestContext.SetSignIn( new RequestSignIn( GetSessionSignInKind( requestContext.PersonSession ) ) );

            return true;
        }

        /// <summary>
        /// Gets the kind of sign-in that created a cookie session.
        /// </summary>
        /// <param name="personSession">The session that authenticated the request.</param>
        /// <returns>The kind of sign-in, or <see cref="RequestSignInKind.Unknown"/> if the session does not say.</returns>
        private static RequestSignInKind GetSessionSignInKind( PersonSession personSession )
        {
            switch ( personSession.CreationSource )
            {
                case PersonSessionCreationSource.Component:
                case PersonSessionCreationSource.Legacy:
                    return RequestSignInKind.PageLogin;

                case PersonSessionCreationSource.Impersonation:
                    return RequestSignInKind.Impersonation;

                case PersonSessionCreationSource.UserToken:
                    return RequestSignInKind.PersonToken;

                case PersonSessionCreationSource.ApiKey:
                    return RequestSignInKind.ApiKey;

                default:
                    return RequestSignInKind.Unknown;
            }
        }

        /// <summary>
        /// Attempts to authenticate the request from an ASOS (OpenID Connect)
        /// bearer token. The token's client must be approved for user API access,
        /// or the request's action must be covered by one of the token's scopes.
        /// </summary>
        /// <remarks>
        /// ASOS bearer tokens intentionally do NOT participate in PersonSession
        /// activity tracking. The OIDC client and its token claims own the
        /// credential lifecycle; layering a PersonSession on top would not change
        /// any platform decision. See PersonSession spec "API key requests"
        /// subsection.
        /// </remarks>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <returns><c>true</c> when the request has been handled (authenticated or rejected) and no further authentication should be attempted; otherwise <c>false</c>.</returns>
        private bool TryAuthenticateFromOidcToken( HttpActionContext actionContext )
        {
            var principal = actionContext.RequestContext.Principal;
            if ( principal == null || principal.Identity == null )
            {
                return false;
            }

            var claimIdentity = principal.Identity as ClaimsIdentity;
            if ( claimIdentity == null )
            {
                return false;
            }

            var clientId = claimIdentity.Claims.FirstOrDefault( c => c.Type == Claims.ClientId )?.Value;
            if ( clientId.IsNullOrWhiteSpace() )
            {
                return false;
            }

            var scopes = claimIdentity.Claims.FirstOrDefault( c => c.Type == Claims.Scope )?.Value?.SplitDelimitedValues( " " ) ?? Array.Empty<string>();
            IReadOnlyList<string> requiredScopes = Array.Empty<string>();

            // Check for any scopes defined on the action method.
            // This is used to allow OAuth clients to be approved
            // for specific APIs instead of the entire API set.
            if ( actionContext.ActionDescriptor is ReflectedHttpActionDescriptor reflectedActionDescriptor )
            {
                var methodInfo = reflectedActionDescriptor.MethodInfo;

                if ( methodInfo.GetCustomAttribute<RequiredScopeAttribute>() is RequiredScopeAttribute requiredScopeAttribute )
                {
                    requiredScopes = requiredScopeAttribute.Scopes;
                }
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var authClientService = new AuthClientService( rockContext );
                var authClient = authClientService.GetByClientId( clientId );
                var isScopeApproved = false;

                // If we have any scopes defined on the action method
                // then check to see if any of them are included with
                // the token.
                if ( requiredScopes.Any() )
                {
                    isScopeApproved = requiredScopes.Any( rs => scopes.Contains( rs ) );
                }

                if ( authClient == null || ( !authClient.AllowUserApiAccess && !isScopeApproved ) )
                {
                    return false;
                }

                var signIn = GetOidcSignIn( claimIdentity, clientId, scopes );

                // User API access doesn't widen a sign-in that was made for one agent only.
                if ( !ActionHasRequiredScope( actionContext, McpAgentSignIn.InvokeScope ) && !McpAgentSignIn.CanUseRestOfApi( signIn ) )
                {
                    return false;
                }

                var userName = claimIdentity.Claims.FirstOrDefault( c => c.Type == Claims.Username )?.Value;
                if ( userName.IsNullOrWhiteSpace() || clientId.IsNullOrWhiteSpace() )
                {
                    return false;
                }

                var userLoginService = new UserLoginService( rockContext );
                var userLogin = userLoginService.GetByUserName( userName );
                if ( !IsUserLoginAllowed( userLogin ) )
                {
                    return false;
                }

                // PIN authentications are not permitted to access the REST API.
                if ( IsPinAuthentication( userLogin ) )
                {
                    actionContext.Response = new HttpResponseMessage( HttpStatusCode.Unauthorized );
                    return true;
                }

                var identity = new GenericIdentity( userLogin.UserName );
                principal = new GenericPrincipal( identity, null );
                actionContext.Request.SetUserPrincipal( principal );
                SetRequestContextUser( actionContext, userLogin, signIn );
                return true;
            }
        }

        /// <summary>
        /// Gets the facts about a sign-in from the claims of its access token.
        /// </summary>
        /// <param name="claimIdentity">The identity read from the access token.</param>
        /// <param name="clientId">The client identifier of the outside application.</param>
        /// <param name="scopes">The scopes granted to the outside application.</param>
        /// <returns>The facts about the sign-in.</returns>
        private static RequestSignIn GetOidcSignIn( ClaimsIdentity claimIdentity, string clientId, string[] scopes )
        {
            var agentGuid = claimIdentity.FindFirst( RequestSignIn.AgentClaimType )?.Value.AsGuidOrNull();
            var consentDateTime = RequestSignIn.ParseConsentClaim( claimIdentity.FindFirst( RequestSignIn.ConsentClaimType )?.Value );
            var isAgentOnly = claimIdentity.HasClaim( c => c.Type == RequestSignIn.AgentOnlyClaimType );

            return new RequestSignIn( RequestSignInKind.OAuth, clientId, scopes, agentGuid, consentDateTime, isAgentOnly );
        }

        /// <summary>
        /// Attempts to authenticate the request from a Rock API key, supplied
        /// either in the <c>Authorization-Token</c> header or the <c>?apikey=</c>
        /// query string parameter. On success the caller participates in
        /// PersonSession via a long-lived ApiKey-source session.
        /// </summary>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <returns><c>true</c> when the request has been handled (authenticated or rejected) and no further authentication should be attempted; otherwise <c>false</c>.</returns>
        private bool TryAuthenticateFromApiKey( HttpActionContext actionContext )
        {
            // If not, see if there's a valid Rock APIKey token
            TryRetrieveHeader( actionContext, HeaderTokens.AuthorizationToken, out var authToken );

            if ( string.IsNullOrWhiteSpace( authToken ) )
            {
                string queryString = actionContext.Request.RequestUri.Query;
                authToken = System.Web.HttpUtility.ParseQueryString( queryString ).Get( "apikey" );
            }

            if ( string.IsNullOrWhiteSpace( authToken ) )
            {
                return false;
            }

            // The RockContext below is intentionally NOT wrapped in a
            // using. The resolved UserLogin (and the PersonSession
            // attached to it) are handed off to the RockRequestContext and
            // live for the remainder of the request. Disposing the context
            // here would tear down its ObjectStateManager and break lazy
            // loading of UserLogin's navigation properties for any
            // downstream consumer.
            var rockContext = RockApp.Current.CreateRockContext();
            var personSessionService = new PersonSessionService( rockContext );

            // GetApiKeyUserLogin refuses unconfirmed, locked-out and revoked
            // REST keys. The upload handlers share it so the rules cannot
            // drift between the two API key entry points.
            var userLogin = personSessionService.GetApiKeyUserLogin( authToken );

            // MCP keys are only valid on actions that accept the MCP scope.
            var isKeyAllowedForAction = userLogin != null
                && ( userLogin.ApiKeyPurpose != ApiKeyPurpose.Mcp || ActionHasRequiredScope( actionContext, McpAgentSignIn.InvokeScope ) );

            if ( !isKeyAllowedForAction )
            {
                return false;
            }

            // PIN authentications are not permitted to access the REST API.
            if ( IsPinAuthentication( userLogin ) )
            {
                actionContext.Response = new HttpResponseMessage( HttpStatusCode.Unauthorized );
                return true;
            }

            var identity = new GenericIdentity( userLogin.UserName );
            var principal = new GenericPrincipal( identity, null );
            actionContext.Request.SetUserPrincipal( principal );

            // API-key requests participate in PersonSession via a long-lived
            // ApiKey-source session, which SignInWithApiKey finds or creates,
            // attaches to the request and records activity on. JWT and ASOS
            // bearer paths intentionally do NOT participate; see the
            // comments on those branches.
            var requestContext = TryGetRequestContext( actionContext );
            if ( requestContext != null )
            {
                personSessionService.SignInWithApiKey( requestContext, userLogin );
                requestContext.SetSignIn( new RequestSignIn( RequestSignInKind.ApiKey ) );
            }

            return true;
        }

        /// <summary>
        /// Attempts to authenticate the request from a JSON Web Token supplied in
        /// the request header. When the token resolves to a <see cref="UserLogin"/>
        /// that user is authenticated; otherwise, in the rare case the
        /// person-search-key feature is used, the token is resolved directly to a
        /// <see cref="Person"/>.
        /// </summary>
        /// <remarks>
        /// JWT requests intentionally do NOT participate in PersonSession activity
        /// tracking. JWT is a stateless bearer credential whose lifecycle is owned
        /// by the token claims, not by Rock's session table. See PersonSession spec
        /// "API key requests" subsection.
        /// </remarks>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <returns><c>true</c> when the request has been handled (authenticated or rejected) and no further authentication should be attempted; otherwise <c>false</c>.</returns>
        private bool TryAuthenticateFromJwt( HttpActionContext actionContext )
        {
            // If still not successful, check for a JSON Web Token.
            if ( !TryRetrieveHeader( actionContext, HeaderTokens.JWT, out var jwtString ) )
            {
                return false;
            }

            UserLogin userLogin;
            try
            {
                userLogin = JwtHelper.GetUserLoginByJSONWebToken( RockApp.Current.CreateRockContext(), jwtString );
            }
            catch ( Microsoft.IdentityModel.Tokens.SecurityTokenMalformedException )
            {
                // Silently ignore this exception. It means the JWT was
                // malformed and we will just treat it as an anonymous request.
                userLogin = null;
            }

            // If the JSON Web Token is in the header, we can determine the User from that
            if ( userLogin != null )
            {
                // PIN authentications are not permitted to access the REST API.
                if ( IsPinAuthentication( userLogin ) )
                {
                    actionContext.Response = new HttpResponseMessage( HttpStatusCode.Unauthorized );
                    return true;
                }

                // An unconfirmed or locked out login stays anonymous rather
                // than falling back to the person search key below.
                if ( IsUserLoginAllowed( userLogin ) )
                {
                    var identity = new GenericIdentity( userLogin.UserName );
                    var principal = new GenericPrincipal( identity, null );
                    actionContext.Request.SetUserPrincipal( principal );
                    SetRequestContextUser( actionContext, userLogin, new RequestSignIn( RequestSignInKind.JsonWebToken ) );
                }

                return true;
            }

            // Just in rare case the GetPersonFromJWTPersonSearchKey feature is being used, see if person can be determined this way
            var person = JwtHelper.GetPersonFromJWTPersonSearchKey( jwtString );

            if ( person != null )
            {
                actionContext.Request.Properties.Add( "Person", person );
                TryGetRequestContext( actionContext )?.SetSignIn( new RequestSignIn( RequestSignInKind.JsonWebToken ) );
                return true;
            }

            return false;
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
        /// Determines whether the requested action declares the specified scope in its <see cref="RequiredScopeAttribute"/>.
        /// </summary>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <param name="scope">The scope to look for.</param>
        /// <returns><c>true</c> if the action accepts the scope; otherwise <c>false</c>.</returns>
        private static bool ActionHasRequiredScope( HttpActionContext actionContext, string scope )
        {
            return actionContext.ActionDescriptor is ReflectedHttpActionDescriptor descriptor
                && descriptor.MethodInfo.GetCustomAttribute<RequiredScopeAttribute>() is RequiredScopeAttribute attribute
                && attribute.Scopes.Contains( scope );
        }

        /// <summary>
        /// Get a header value from the request headers
        /// </summary>
        /// <param name="actionContext"></param>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        private bool TryRetrieveHeader( HttpActionContext actionContext, string key, out string value )
        {
            value = null;
            var hasValue = actionContext.Request.Headers.TryGetValues( key, out var values );
            hasValue = hasValue && values.Any();

            if ( hasValue )
            {
                value = values.First();
            }

            return hasValue;
        }

        /// <summary>
        /// Sets the UserLogin for the RockRequestContext so that it is available
        /// during the request. This is normally already set from the .ROCK cookie
        /// but if the request if using the ?apikey or a JWT then it needs to
        /// be set here.
        /// </summary>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <param name="user">The <see cref="UserLogin"/> of the authorized individual.</param>
        /// <param name="signIn">How the individual was signed in.</param>
        private void SetRequestContextUser( HttpActionContext actionContext, UserLogin user, RequestSignIn signIn )
        {
            var requestContext = TryGetRequestContext( actionContext );

            if ( requestContext != null )
            {
                // These authentication paths (apikey / JWT / OIDC) are backed
                // by a UserLogin, so the current person is that user's person.
                requestContext.SetCurrentIdentity( user?.Person, user );
                requestContext.SetSignIn( signIn );
            }
        }

        /// <summary>
        /// Determines whether the specified <see cref="UserLogin"/> authenticated
        /// via <see cref="Rock.Security.Authentication.PINAuthentication"/>. PIN
        /// logins identify a person for low-trust scenarios (e.g. check-in) and
        /// are intentionally not permitted to access the REST API.
        /// </summary>
        /// <param name="userLogin">The user login to check. May be <c>null</c>.</param>
        /// <returns><c>true</c> if the user login is a PIN authentication; otherwise <c>false</c>.</returns>
        private static bool IsPinAuthentication( UserLogin userLogin )
        {
            if ( userLogin?.EntityTypeId == null )
            {
                return false;
            }

            var pinAuthentication = AuthenticationContainer.GetComponent( typeof( Rock.Security.Authentication.PINAuthentication ).FullName );
            var userLoginEntityType = EntityTypeCache.Get( userLogin.EntityTypeId.Value );

            return userLoginEntityType != null && userLoginEntityType.Id == pinAuthentication?.EntityType?.Id;
        }

        /// <summary>
        /// Returns the <see cref="RockRequestContext"/> attached to the current
        /// request via the <see cref="IRockRequestContextAccessor"/>, or
        /// <c>null</c> when no service provider / accessor is available on the
        /// request (e.g., unusual hosting scenarios).
        /// </summary>
        /// <remarks>
        /// Also used by <see cref="SecuredAttribute"/>, which reads the identity
        /// this filter resolves.
        /// </remarks>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <returns>The current <see cref="RockRequestContext"/>, or <c>null</c>.</returns>
        internal static RockRequestContext TryGetRequestContext( HttpActionContext actionContext )
        {
            if ( !actionContext.Request.Properties.TryGetValue( "RockServiceProvider", out var objectProvider )
                || !( objectProvider is IServiceProvider serviceProvider ) )
            {
                return null;
            }

            return serviceProvider.GetService<IRockRequestContextAccessor>()?.RockRequestContext;
        }
    }
}