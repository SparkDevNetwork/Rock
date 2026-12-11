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
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Oidc.Authorization;
using Rock.Utility;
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
        private const string ScopeCookiePrefix = ".ROCK-OidcScopeApproval-";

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
            if ( CurrentUser?.IsAuthenticated != true )
            {
                var loginUrl = RockPage.GetLoginUrlWithReturnUrl();
                Response.Redirect( loginUrl );
                ApplicationInstance.CompleteRequest();
                return;
            }

            // Check if the individual has already approved every scope this request would grant.
            var scopesApprovalCookieValue = RockPage.GetCookie( GetScopeCookieName( authClient ) )?.Value;
            var scopesPreviouslyApproved = IsScopeCookieValueValid( scopesApprovalCookieValue, authClient );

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

            var isApproved = ( isChoiceVerified && action == "approve" ) || ( !hasAction && scopesPreviouslyApproved );
            if ( isApproved )
            {
                AcceptAuthorization();
                base.OnLoad( e );
                return;
            }

            CreateAntiForgeryToken();

            BindClientName();
            BindScopes();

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
                pnlPanel.Visible = false;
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
        /// The registered redirect URI, or <c>null</c> if the client is unknown or the request's <c>redirect_uri</c>
        /// doesn't match the registered one.
        /// </returns>
        private string GetValidatedRedirectUri( AuthClient authClient )
        {
            if ( authClient == null || authClient.RedirectUri.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var requestedRedirectUri = Context.GetOwinContext().Request.Query["redirect_uri"];
            if ( requestedRedirectUri.IsNotNullOrWhiteSpace()
                && !string.Equals( requestedRedirectUri, authClient.RedirectUri, StringComparison.OrdinalIgnoreCase ) )
            {
                return null;
            }

            return authClient.RedirectUri;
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
                lClientName.Text = authClient.Name;
            }
        }

        /// <summary>
        /// Binds the scopes.
        /// </summary>
        private void BindScopes()
        {
            var scopes = GetRequestedScopes();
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
        /// <returns></returns>
        private List<string> GetRequestedScopes()
        {
            var scopes = new List<string> { "Authorization" };
            var owinContext = Context.GetOwinContext();
            var request = owinContext.GetOpenIdConnectRequest();
            var requestedScopes = request.GetScopes();
            var rockContext = new RockContext();
            var authClientService = new AuthClientService( rockContext );

            var clientAllowedClaims = authClientService
                .Queryable()
                .Where( ac => ac.ClientId == request.ClientId )
                .Select( ac => ac.AllowedClaims ).FirstOrDefault();

            var parsedAllowedClientClaims = clientAllowedClaims.FromJsonOrNull<List<string>>();
            if ( parsedAllowedClientClaims == null )
            {
                return new List<string>();
            }
            var authClaimService = new AuthClaimService( rockContext );
            var activeAllowedClientClaims = authClaimService
                .Queryable()
                .Where( ac => parsedAllowedClientClaims.Contains( ac.Name ) )
                .Where( ac => ac.IsActive )
                .Where( ac => requestedScopes.Contains( ac.Scope.Name ) )
                .Select( ac => new { Scope = ac.Scope.PublicName, Claim = ac.PublicName } )
                .GroupBy( ac => ac.Scope, ac => ac.Claim )
                .ToList()
                .Select( ac => new { Scope = ac.Key, Claims = string.Join( ", ", ac.ToArray() ) } );

            scopes.AddRange( activeAllowedClientClaims.Select( ac => ac.Scope == ac.Claims ? ac.Scope : ac.Scope + " (" + ac.Claims + ")" ) );
            return scopes;
            //return scopeString.SplitDelimitedValues().ToList();
        }

        /// <summary>
        /// Gets the authentication client.
        /// </summary>
        /// <returns></returns>
        private AuthClient GetAuthClient()
        {
            if ( _authClient == null )
            {
                var rockContext = new RockContext();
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
        /// Gets the scope cookie name for the current <see cref="AuthClient"/> and <see cref="UserLogin"/> combination.
        /// </summary>
        /// <param name="authClient">The <see cref="AuthClient"/> for which authorization is being requested.</param>
        /// <returns>
        /// The scope cookie name for the current <see cref="AuthClient"/> and <see cref="UserLogin"/> combination.
        /// </returns>
        private string GetScopeCookieName( AuthClient authClient )
        {
            return $"{ScopeCookiePrefix}{IdHasher.Instance.GetHash( authClient.Id )}-{IdHasher.Instance.GetHash( CurrentUser.Id )}";
        }

        /// <summary>
        /// Determines whether a scope approval cookie value covers every scope the current request would grant.
        /// </summary>
        /// <param name="cookieValue">The encrypted scope approval cookie value.</param>
        /// <param name="authClient">The <see cref="AuthClient"/> for which authorization is being requested.</param>
        /// <returns><c>true</c> if the individual already approved every scope in this request; otherwise, <c>false</c>.</returns>
        private bool IsScopeCookieValueValid( string cookieValue, AuthClient authClient )
        {
            var approvedScopes = GetCookieApprovedScopes( cookieValue );
            if ( approvedScopes == null )
            {
                return false;
            }

            var requestedScopes = Context.GetOwinContext().GetOpenIdConnectRequest()?.GetScopes() ?? Array.Empty<string>();

            using ( var rockContext = new RockContext() )
            {
                var clientAllowedScopes = RockIdentityHelper.NarrowRequestedScopesToApprovedScopes( rockContext, authClient.ClientId, requestedScopes );

                return clientAllowedScopes
                    .Where( scope => scope != "openid" )
                    .All( scope => approvedScopes.Contains( scope, StringComparer.Ordinal ) );
            }
        }

        /// <summary>
        /// Gets the scopes recorded in a scope approval cookie value.
        /// </summary>
        /// <param name="cookieValue">The encrypted scope approval cookie value.</param>
        /// <returns>
        /// The approved scopes, or <c>null</c> if the value is missing, can't be decrypted,
        /// or holds the client's whole allowed scope list instead of the approved scopes.
        /// </returns>
        private static List<string> GetCookieApprovedScopes( string cookieValue )
        {
            if ( cookieValue.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var approvedScopesValue = Rock.Security.Encryption.DecryptString( cookieValue );

            // A JSON array is the client's allowed scope list, which doesn't say what the individual approved.
            var isAllowedScopeList = approvedScopesValue?.StartsWith( "[" ) == true;
            if ( approvedScopesValue.IsNullOrWhiteSpace() || isAllowedScopeList )
            {
                return null;
            }

            return approvedScopesValue.Split( new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
        }

        /// <summary>
        /// Adds a cookie indicating that the individual has authorized the requested scopes and continues the OIDC
        /// authentication process.
        /// </summary>
        private void AcceptAuthorization()
        {
            var owinContext = Context.GetOwinContext();
            var request = owinContext.GetOpenIdConnectRequest();

            var requestedScopes = request.GetScopes() ?? Array.Empty<string>();
            var authClientId = PageParameter( PageParamKey.ClientId );
            IDictionary<string, string> clientAllowedClaims = null;

            AuthClient authClient = null;
            List<string> clientAllowedScopes = null;
            using ( var rockContext = new RockContext() )
            {
                var authClientService = new AuthClientService( rockContext );
                authClient = authClientService.GetByClientId( authClientId );
                clientAllowedScopes = RockIdentityHelper.NarrowRequestedScopesToApprovedScopes( rockContext, authClientId, requestedScopes ).ToList();
                clientAllowedClaims = RockIdentityHelper.GetAllowedClientClaims( rockContext, authClientId, clientAllowedScopes );
            }

            if ( authClient == null || clientAllowedScopes == null || clientAllowedClaims == null )
            {
                // TODO: Error
                return;
            }

            /*
                12/10/26 - JMH

                The "openid" scope only tells the OpenID Connect provider to issue an id_token, so clients never list it
                in their allowed scopes and narrowing removes it. Add it back when it was requested so the id_token is still issued.

                Reason: Issue an id_token when openid is requested, since narrowing removes it.
            */
            if ( requestedScopes.Contains( "openid" ) && !clientAllowedScopes.Contains( "openid" ) )
            {
                clientAllowedScopes.Add( "openid" );
            }

            // Create a new ClaimsIdentity containing the claims that
            // will be used to create an id_token, a token or a code.
            var identity = RockIdentityHelper.GetRockClaimsIdentity( CurrentUser, clientAllowedClaims, authClientId );

            // Create a new authentication ticket holding the user identity.
            var ticket = new AuthenticationTicket( identity, new AuthenticationProperties() );

            // We should set the scopes to the requested valid scopes.
            ticket.SetScopes( clientAllowedScopes );

            // Set the resource servers the access token should be issued for.
            ticket.SetResources( "resource_server" );

            // Remember the granted scopes along with earlier approvals, so a narrower request doesn't make the individual approve the wider set again.
            var scopeCookieName = GetScopeCookieName( authClient );
            var approvedScopes = ( GetCookieApprovedScopes( RockPage.GetCookie( scopeCookieName )?.Value ) ?? new List<string>() )
                .Union( clientAllowedScopes, StringComparer.Ordinal )
                .OrderBy( scope => scope, StringComparer.Ordinal );
            var cookieValue = Rock.Security.Encryption.EncryptString( string.Join( " ", approvedScopes ) );
            RockPage.AddOrUpdateCookie( scopeCookieName, cookieValue, RockDateTime.Now.AddDays( authClient.ScopeApprovalExpiration ) );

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