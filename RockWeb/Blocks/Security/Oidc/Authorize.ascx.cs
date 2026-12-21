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
using System.ComponentModel;
using System.Linq;
using System.Web;

using AspNet.Security.OpenIdConnect.Primitives;

using Microsoft.Owin.Security;

using Owin;
using Owin.Security.OpenIdConnect.Extensions;

using Rock;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Oidc.Authorization;
using Rock.Web.UI;

namespace RockWeb.Blocks.Security.Oidc
{
    /// <summary>
    /// Choose to authorize the auth client to access the user's data.
    /// </summary>
    [DisplayName( "Authorize" )]
    [Category( "Security > OIDC" )]
    [Description( "Choose to authorize the auth client to access the user's data." )]

    [Rock.SystemGuid.BlockTypeGuid( Rock.SystemGuid.BlockType.OIDC_AUTHORIZE )]
    public partial class Authorize : RockBlock
    {
        #region Keys

        /// <summary>
        /// Page Param Keys
        /// </summary>
        private static class PageParamKey
        {
            /// <summary>
            /// The client identifier
            /// </summary>
            public const string ClientId = "client_id";

            /// <summary>
            /// The scope
            /// </summary>
            public const string Scope = "scope";

            /// <summary>
            /// The accept
            /// </summary>
            public const string Action = "action";
        }

        #endregion Keys

        #region Fields

        private const string AntiXsrfTokenKey = "__AntiXsrfToken";
        protected string _antiXsrfTokenValue;

        #endregion Fields

        #region Base Control Methods

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Init" /> event.
        /// </summary>
        /// <param name="e">An <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );
        }

        private string GetAntiForgeryToken()
        {
            //First, check for the existence of the Anti-XSS cookie
            var requestCookie = Request.Cookies[AntiXsrfTokenKey];
            Guid requestCookieGuidValue;

            //If the CSRF cookie is found, parse the token from the cookie.
            //Then, set the global page variable and view state user
            //key. The global variable will be used to validate that it matches in the view state form field in the Page.PreLoad
            //method.
            if ( requestCookie != null
            && Guid.TryParse( requestCookie.Value, out requestCookieGuidValue ) )
            {
                //Set the global token variable so the cookie value can be
                //validated against the value in the view state form field in
                //the Page.PreLoad method.
                _antiXsrfTokenValue = requestCookie.Value;

                //Set the view state user key, which will be validated by the
                //framework during each request
                //Page.ViewStateUserKey = _antiXsrfTokenValue;
            }
            return _antiXsrfTokenValue;
        }

        private string CreateAntiForgeryToken()
        {

            //Generate a new Anti-XSRF token
            _antiXsrfTokenValue = Guid.NewGuid().ToString( "N" );

            //Set the view state user key, which will be validated by the
            //framework during each request
            //Page.ViewStateUserKey = _antiXsrfTokenValue;

            //Create the non-persistent CSRF cookie
            var responseCookie = new HttpCookie( AntiXsrfTokenKey )
            {
                //Set the HttpOnly property to prevent the cookie from
                //being accessed by client side script
                HttpOnly = true,

                //Add the Anti-XSRF token to the cookie value
                Value = _antiXsrfTokenValue
            };

            //If we are using SSL, the cookie should be set to secure to
            //prevent it from being sent over HTTP connections
            // TODO: if ssl secur cookie
            //if ( FormsAuthentication.RequireSSL &&
            //Request.IsSecureConnection )
            //    responseCookie.Secure = true;

            //Add the CSRF cookie to the response
            RockPage.AddOrUpdateCookie( responseCookie );

            return _antiXsrfTokenValue;
        }

        private bool ValidateAntiForgeryToken( string antiXsrfTokenKey )
        {
            //During the initial page load, add the Anti-XSRF token and user
            GetAntiForgeryToken();

            //Validate the Anti-XSRF token
            if ( string.IsNullOrWhiteSpace( antiXsrfTokenKey ) || string.IsNullOrWhiteSpace( _antiXsrfTokenValue ) || antiXsrfTokenKey != _antiXsrfTokenValue )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            // On a development site the OIDC server lets this page display its errors, so a request it already
            // rejected (e.g. a redirect URI that isn't allowed) still reaches this block and must stop here.
            var rejectedResponse = Context.GetOwinContext().GetOpenIdConnectResponse();
            if ( rejectedResponse != null && rejectedResponse.Error.IsNotNullOrWhiteSpace() )
            {
                divContent.Visible = false;
                ShowError( rejectedResponse.ErrorDescription.IsNotNullOrWhiteSpace()
                    ? rejectedResponse.ErrorDescription.EncodeHtml()
                    : "The application requesting access could not be verified." );
                base.OnLoad( e );
                return;
            }

            // Get the auth client for the request
            var authClient = GetAuthClient();
            if ( authClient == null )
            {
                DenyAuthorization( "Invalid+client", LoginFailureReason.InvalidOidcClientId, authClient );
                base.OnLoad( e );
                return;
            }

            /*
                12/19/2024 - JPH

                The page this block is most-commonly placed on does not require individuals to be authenticated, so that
                we can effectively validate the `client_id` (above) BEFORE automatically redirecting the individual to
                the login page. This means that once we're sure the client ID is valid, we THEN need to ensure the
                individual is authenticated with Rock, and redirect them to the login page at this time, if not.

                Reason: Allow OIDC `client_id` verification before auto-redirect to login page.
             */
            // The CurrentUser null-check is retained because downstream code in
            // this block (CurrentPerson reads, scope-cookie lookups, etc.)
            // depends on CurrentUser being non-null. A future refactor could
            // replace this with `RequestContext.PersonSession == null` once
            // those downstream reads are migrated off CurrentUser.
            if ( CurrentUser == null || RequestContext.PersonSession?.IsImpersonated() == true )
            {
                var loginUrl = RockPage.GetLoginUrlWithReturnUrl();
                Response.Redirect( loginUrl );
                ApplicationInstance.CompleteRequest();
                return;
            }

            lNickName.Text = CurrentPerson.NickName.EncodeHtml();

            // Check if the individual has already approved every scope this request would grant.
            var authorizationRequest = Context.GetOwinContext().GetOpenIdConnectRequest();
            var requestedScopes = authorizationRequest?.GetScopes() ?? Array.Empty<string>();
            List<string> clientAllowedScopes;
            using ( var rockContext = new RockContext() )
            {
                clientAllowedScopes = RockIdentityHelper.NarrowRequestedScopesToApprovedScopes( rockContext, authClient, requestedScopes ).ToList();
            }

            var agentAuthorization = new AgentAuthorization( authorizationRequest, clientAllowedScopes );
            var scopesApprovalCookieValue = RockPage.GetCookie( AuthClientService.GetScopeCookieName( authClient, CurrentUser, agentAuthorization.AgentGuid ) )?.Value;
            var scopesPreviouslyApproved = agentAuthorization.CanUseEarlierApproval
                && AuthClientService.IsScopeCookieValueValid( scopesApprovalCookieValue, authClient, CurrentUser, agentAuthorization.AgentGuid, clientAllowedScopes );

            // We have to use querystring, because something in the .net postback chain writes to the Response object which breaks the auth call.
            var action = PageParameter( PageParamKey.Action );
            var token = PageParameter( "token" );

            /*
                12/10/26 - JMH

                The Accept and Decline links append their action to the current address, so an address that already
                carries an action value reaches this block as both values joined by a comma. Only an exact match counts
                as a choice, and anything else shows the consent screen again. An earlier approval applies only when
                the individual hasn't made a choice on this request.

                Reason: Approve or decline only on an exact, unambiguous choice.
            */
            var hasAction = action.IsNotNullOrWhiteSpace();
            var isChoiceVerified = hasAction && ValidateAntiForgeryToken( token );

            if ( isChoiceVerified && action == "deny" )
            {
                DenyAuthorization( "The+individual+declined+claim+permissions", LoginFailureReason.Other, authClient );
                base.OnLoad( e );
                return;
            }

            var isAcceptPressed = isChoiceVerified && action == "approve";
            var isApproved = isAcceptPressed || ( !hasAction && scopesPreviouslyApproved );
            if ( isApproved )
            {
                AcceptAuthorization( agentAuthorization, isAcceptPressed );
                base.OnLoad( e );
                return;
            }

            CreateAntiForgeryToken();

            BindClientName();
            BindScopes( agentAuthorization );

            lPurpose.Text = agentAuthorization.Purpose.IsNotNullOrWhiteSpace()
                ? $"asking to {agentAuthorization.Purpose.EncodeHtml()}"
                : "requesting access to your account";

            base.OnLoad( e );
        }

        #endregion Base Control Methods

        #region Methods

        /// <summary>
        /// Denies the authorization.
        /// </summary>
        private void DenyAuthorization( string errorDescription, LoginFailureReason loginFailureReason, AuthClient authClient )
        {
            // Only log explicit denials by the individual, as other failures (e.g. invalid client) will be logged by
            // Rock's authorization provider OIDC implementation.
            if ( loginFailureReason != LoginFailureReason.InvalidOidcClientId )
            {
                new HistoryLogin
                {
                    UserName = CurrentUser.UserName,
                    UserLoginId = CurrentUser.Id,
                    PersonAliasId = CurrentPersonAliasId,
                    AuthClientClientId = PageParameter( PageParamKey.ClientId ),
                    ExternalSource = authClient?.Name,
                    LoginFailureReason = loginFailureReason,
                    LoginFailureMessage = errorDescription.Replace( "+", " " )
                }.SaveAfterDelay();
            }

            // An unknown client or unregistered redirect URI must not be redirected to (RFC 6749 section 4.1.2.1).
            var redirectUri = GetValidatedRedirectUri( authClient );
            if ( redirectUri == null )
            {
                divContent.Visible = false;
                ShowError( "The application requesting access could not be verified." );
                return;
            }

            // Notify the client that the authorization grant has been denied by the resource owner.
            var owinContext = Context.GetOwinContext();
            var state = owinContext.Request.Query["state"];

            var separator = redirectUri.Contains( "?" ) ? "&" : "?";
            var qs = $"error=access_denied&error_description={errorDescription.Replace( ' ', '+' )}";

            if ( !string.IsNullOrEmpty( state ) )
            {
                qs += $"&state={Uri.EscapeDataString( state )}";
            }

            Response.Redirect( $"{redirectUri}{separator}{qs}", true );
            ApplicationInstance.CompleteRequest();
        }

        /// <summary>
        /// Gets the redirect URI registered for the auth client.
        /// </summary>
        /// <param name="authClient">The <see cref="AuthClient"/> for which authorization is being requested.</param>
        /// <returns>
        /// The request's <c>redirect_uri</c> if it's registered for the client, the client's redirect URI if the
        /// request has none, or <c>null</c> if the client is unknown or the request's <c>redirect_uri</c> isn't
        /// registered.
        /// </returns>
        private string GetValidatedRedirectUri( AuthClient authClient )
        {
            if ( authClient == null || authClient.RedirectUri.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var requestedRedirectUri = Context.GetOwinContext().Request.Query["redirect_uri"];
            if ( requestedRedirectUri.IsNullOrWhiteSpace() )
            {
                return authClient.RedirectUri;
            }

            if ( !AuthClientService.IsRedirectUriAllowed( authClient, requestedRedirectUri ) )
            {
                return null;
            }

            return requestedRedirectUri;
        }

        /// <summary>
        /// Shows the error.
        /// </summary>
        /// <param name="message">The message.</param>
        private void ShowError( string message )
        {
            nbNotificationBox.Text = message;
            nbNotificationBox.Visible = true;
        }

        #endregion Methods

        #region UI Bindings

        /// <summary>
        /// Binds the name of the client.
        /// </summary>
        private void BindClientName()
        {
            var authClient = GetAuthClient();

            if ( authClient != null )
            {
                lClientName.Text = authClient.Name.EncodeHtml();
            }
        }

        /// <summary>
        /// Binds the scopes.
        /// </summary>
        /// <param name="agentAuthorization">What the request asks for when it is for an AI agent.</param>
        private void BindScopes( AgentAuthorization agentAuthorization )
        {
            var scopes = GetRequestedScopes( agentAuthorization );
            var scopeViewModels = scopes.Select( s => new ScopeViewModel
            {
                Name = s
            } );

            rScopes.DataSource = scopeViewModels;
            rScopes.DataBind();
        }

        #endregion UI Bindings

        #region Data Access

        /// <summary>
        /// Gets the requested scopes.
        /// </summary>
        /// <param name="agentAuthorization">What the request asks for when it is for an AI agent.</param>
        /// <returns></returns>
        private List<string> GetRequestedScopes( AgentAuthorization agentAuthorization )
        {
            // The agent's own lines say more than the general ones about AI tools and staying connected, so they replace them.
            var hasAgentPermissions = agentAuthorization.Permissions.Any();
            var scopes = new List<string> { agentAuthorization.AgentName?.EncodeHtml() ?? "Authorization" };
            scopes.AddRange( agentAuthorization.Permissions.Select( p => p.EncodeHtml() ) );

            var owinContext = Context.GetOwinContext();
            var request = owinContext.GetOpenIdConnectRequest();
            var requestedScopes = request.GetScopes();
            var rockContext = RockApp.Current.CreateRockContext();
            var authClient = GetAuthClient();

            var parsedAllowedClientClaims = authClient?.AllowedClaims.FromJsonOrNull<List<string>>();
            var parsedAllowedClientScopes = authClient?.AllowedScopes.FromJsonOrNull<List<string>>();
            if ( parsedAllowedClientClaims == null || parsedAllowedClientScopes == null )
            {
                return new List<string>();
            }

            var authClaimService = new AuthClaimService( rockContext );
            var activeAllowedClientClaims = authClaimService
                .Queryable()
                .Where( ac => parsedAllowedClientClaims.Contains( ac.Name ) )
                .Where( ac => ac.IsActive )
                .Where( ac => requestedScopes.Contains( ac.Scope.Name ) )
                .Select( ac => new { ScopeName = ac.Scope.Name, Scope = ac.Scope.PublicName, Claim = ac.PublicName } )
                .ToList();

            /*
                9/30/2026 - MSE

                The list of display strings built below holds scope public names
                (e.g. "Profile (Name, Email)"), while the requested scopes are
                scope names (e.g. "profile"). Comparing the two never matched, so
                every scope that had claims was added a second time. Track the
                scope names that were already displayed through their claims and
                compare names to names instead.

                Reason: Prevent duplicate scopes on the consent screen (#7070).
            */
            var scopeNamesWithClaims = new HashSet<string>( activeAllowedClientClaims.Select( ac => ac.ScopeName ), StringComparer.OrdinalIgnoreCase );

            scopes.AddRange( activeAllowedClientClaims
                .GroupBy( ac => ac.Scope, ac => ac.Claim )
                .Select( ac => new { Scope = ac.Key, Claims = string.Join( ", ", ac.ToArray() ) } )
                .Select( ac => ac.Scope == ac.Claims ? ac.Scope : ac.Scope + " (" + ac.Claims + ")" ) );

            var activeScopePublicNames = new AuthScopeService( rockContext )
                .Queryable()
                .Where( s => s.IsActive )
                .Select( s => new
                {
                    s.Name,
                    s.PublicName
                } )
                .ToList()
                .ToDictionary( s => s.Name, s => s.PublicName );

            // If the client requested a scope that is in the client's allowed
            // scopes, but not included in the active allowed claims, we should
            // still show that scope to the user.
            foreach ( var requestedScope in requestedScopes.Distinct() )
            {
                if ( scopeNamesWithClaims.Contains( requestedScope ) || !parsedAllowedClientScopes.Contains( requestedScope ) )
                {
                    continue;
                }

                if ( hasAgentPermissions && ( requestedScope == "mcp:invoke" || requestedScope == "offline_access" ) )
                {
                    continue;
                }

                activeScopePublicNames.TryGetValue( requestedScope, out var publicName );
                scopes.Add( publicName.IfEmpty( requestedScope ) );
            }

            // A client with user API access can call any REST API as the
            // individual, regardless of the scopes it requested. Make sure
            // the individual knows that before they approve it. A sign-in
            // for an agent that requires its own can't.
            if ( authClient.AllowUserApiAccess && !agentAuthorization.IsOwnSignInRequired )
            {
                scopes.Add( "Full API Access (call any API and act as you)" );
            }

            // Approving mcp:invoke also grants a refresh token, so the individual stays connected.
            var isOfflineAccessListed = requestedScopes.Contains( "offline_access" ) && parsedAllowedClientScopes.Contains( "offline_access" );
            if ( requestedScopes.Contains( "mcp:invoke" ) && parsedAllowedClientScopes.Contains( "mcp:invoke" ) && !isOfflineAccessListed && !hasAgentPermissions )
            {
                scopes.Add( "Stay connected without signing in again (offline access)" );
            }

            return scopes;
        }

        /// <summary>
        /// Gets the authentication client.
        /// </summary>
        /// <returns></returns>
        private AuthClient GetAuthClient()
        {
            if ( _authClient == null )
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var authClientService = new AuthClientService( rockContext );
                var authClientId = PageParameter( PageParamKey.ClientId );
                _authClient = authClientService.GetByClientId( authClientId );
            }

            return _authClient;
        }
        private AuthClient _authClient = null;

        #endregion Data Access

        #region Private Methods

        /// <summary>
        /// Adds a cookie indicating that the individual has authorized the requested scopes and continues the OIDC
        /// authentication process.
        /// </summary>
        /// <param name="agentAuthorization">What the request asks for when it is for an AI agent.</param>
        /// <param name="isAcceptPressed"><c>true</c> if the individual pressed Accept on this request; <c>false</c> if an earlier approval was used.</param>
        private void AcceptAuthorization( AgentAuthorization agentAuthorization, bool isAcceptPressed )
        {
            var owinContext = Context.GetOwinContext();
            var request = owinContext.GetOpenIdConnectRequest();

            // TODO: only allow valid scopes.
            var requestedScopes = request.GetScopes() ?? Array.Empty<string>();
            var authClient = GetAuthClient();
            IDictionary<string, string> clientAllowedClaims = null;

            List<string> clientAllowedScopes = null;
            List<string> allClientAllowedScopes = null;
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                clientAllowedScopes = RockIdentityHelper.NarrowRequestedScopesToApprovedScopes( rockContext, authClient, requestedScopes ).ToList();
                clientAllowedClaims = RockIdentityHelper.GetAllowedClientClaims( rockContext, authClient, clientAllowedScopes );
                allClientAllowedScopes = authClient != null ? RockIdentityHelper.GetAllowedClientScopes( rockContext, authClient ).ToList() : null;
            }

            if ( authClient == null || clientAllowedScopes == null || clientAllowedClaims == null )
            {
                // TODO: Error
                return;
            }

            // The "openid" scope not a traditional scope. It is used by the
            // OpenID Connect provider to indicate that the client is
            // requesting an id_token. Therefore it is safe to add it to the
            // list of allowed scopes if it was requested without checking if
            // the client is allowed to request it via the
            // NarrowRequestedScopesToApprovedScopes() method.
            if ( requestedScopes.Contains( "openid" ) )
            {
                clientAllowedScopes.Add( "openid" );
            }

            // The consent screen showed these scopes, so only they are remembered as approved, not the ones added below.
            var approvedScopes = clientAllowedScopes.ToList();

            // This is a hack since we don't store the grant_types during DCR
            // to know if the client supports refresh tokens. So we'll just
            // assume that if the client is asking for the mcp:invoke scope,
            // then they support refresh tokens.
            if ( clientAllowedScopes.Contains( "mcp:invoke" ) && !clientAllowedScopes.Contains( "offline_access" ) )
            {
                clientAllowedScopes.Add( "offline_access" );
            }

            // Create a new ClaimsIdentity containing the claims that
            // will be used to create an id_token, a token or a code.
            var identity = RockIdentityHelper.GetRockClaimsIdentity( CurrentUser, clientAllowedClaims, authClient.ClientId );
            agentAuthorization.AddClaims( identity, isAcceptPressed );

            // Create a new authentication ticket holding the user identity.
            var ticket = new AuthenticationTicket( identity, new AuthenticationProperties() );

            // We should set the scopes to the requested valid scopes.
            ticket.SetScopes( clientAllowedScopes );

            // Set the resource servers the access token should be issued for.
            ticket.SetResources( "resource_server" );

            // Remember the approved scopes along with earlier approvals, so a narrower request doesn't make the individual approve the wider set again.
            if ( agentAuthorization.CanRememberApproval )
            {
                var scopeCookieName = AuthClientService.GetScopeCookieName( authClient, CurrentUser, agentAuthorization.AgentGuid );
                var cookieValue = AuthClientService.GetScopeCookieValue( RockPage.GetCookie( scopeCookieName )?.Value, authClient, CurrentUser, agentAuthorization.AgentGuid, approvedScopes, allClientAllowedScopes );
                RockPage.AddOrUpdateCookie( scopeCookieName, cookieValue, RockDateTime.Now.AddDays( authClient.ScopeApprovalExpiration ) );
            }

            // Returning a SignInResult will ask ASOS to serialize the specified identity
            // to build appropriate tokens. You should always make sure the identities
            // you return contain the OpenIdConnectConstants.Claims.Subject claim. In this sample,
            // the identity always contains the name identifier returned by the external provider.

            owinContext.Authentication.SignIn( ticket.Properties, identity );
        }

        #endregion Events

        #region View Models

        /// <summary>
        /// Scope View Model
        /// </summary>
        private class ScopeViewModel
        {
            /// <summary>
            /// Gets or sets the name.
            /// </summary>
            /// <value>
            /// The name.
            /// </value>
            public string Name { get; set; }
        }

        #endregion View Models
    }
}