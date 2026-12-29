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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Web;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Oidc;

namespace Rock.Web.Cache
{
    /// <summary>
    /// Information about a site that is required by the rendering engine.
    /// This information will be cached by the engine
    /// </summary>
    [Serializable]
    [DataContract]
    public class SiteCache : ModelCache<SiteCache, Site>
    {
        #region Static Fields

        private static ConcurrentDictionary<string, int?> _siteDomains = new ConcurrentDictionary<string, int?>();

        /// <summary>
        /// Lookup results for request hosts that are not configured site domains.
        /// </summary>
        private static ConcurrentDictionary<string, int?> _resolvedHosts = new ConcurrentDictionary<string, int?>();

        /// <summary>
        /// The most entries <see cref="_resolvedHosts"/> may hold before it is cleared.
        /// </summary>
        private const int MaxResolvedHosts = 1000;

        #endregion

        #region Private Fields

        /// <summary>
        /// The site's Allowed Redirect Domain(s), parsed from the attribute value on first use.
        /// </summary>
        private readonly Lazy<List<string>> _redirectDomains;

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets a value indicating whether this instance is system.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is system; otherwise, <c>false</c>.
        /// </value>
        [DataMember]
        public bool IsSystem { get; private set; }

        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        /// <value>
        /// The name.
        /// </value>
        [DataMember]
        public string Name { get; private set; }

        /// <summary>
        /// Gets or sets the description.
        /// </summary>
        /// <value>
        /// The description.
        /// </value>
        [DataMember]
        public string Description { get; private set; }

        /// <summary>
        /// Gets or sets the configured theme. The <see cref="Theme"/> property will check to see if current request url/cookie has specified a different them and if so return that one
        /// </summary>
        /// <value>
        /// The configured theme.
        /// </value>
        [DataMember]
        public string ConfiguredTheme { get; private set; }

        /// <summary>
        /// Gets or sets the *active* theme for the page. NOTE: This might be different than the <see cref="ConfiguredTheme"/>.
        /// NOTE: The 'Theme' property will check to see if current request url/cookie has specified a different them and if so return that one.
        /// </summary>
        /// <value>
        /// The theme.
        /// </value>
        public string Theme
        {
            get
            {
#if REVIEW_NET
                return ConfiguredTheme;
#else
                var httpContext = HttpContext.Current;
                var request = httpContext?.Request;

                if ( request == null )
                {
                    return ConfiguredTheme;
                }

                // FileManager, RockFileBrowser, RockImageBrowser and RockMergeField
                // controls need to use paths from the main internal site, but themed
                // as other sites (potentially). To avoid updating the site theme cookie
                // in these cases we use a different query string parameter.
                var editorTheme = request["EditorTheme"];
                if (
                    editorTheme.IsNotNullOrWhiteSpace() &&
                    System.IO.Directory.Exists( RockApp.Current.MapPath( "~/Themes/" + editorTheme ) ) )
                {
                    return editorTheme;
                }

                var cookieName = $"Site:{Id}:theme";
                var cookie = request.Cookies[cookieName];

                var theme = request["theme"];
                if ( theme != null )
                {
                    if ( theme.Trim() != string.Empty )
                    {
                        // Don't allow switching to an invalid theme
                        if ( System.IO.Directory.Exists( RockApp.Current.MapPath( "~/Themes/" + theme ) ) )
                        {
                            // Add the cookie with the updated theme string to the response.
                            Rock.Web.UI.RockPage.AddOrUpdateCookie( new HttpCookie( cookieName, theme ) );
                            return theme;
                        }
                    }
                    else
                    {
                        // if a blank theme was specified, remove any cookie (use default)
                        if ( cookie != null )
                        {
                            // The request cookie can include the SameSite property, which defaults to None and we can change.
                            // So create a new cookie to save to the response.
                            cookie.Expires = RockDateTime.Now.AddDays( -10 );
                            cookie.Value = null;
                            Rock.Web.UI.RockPage.AddOrUpdateCookie( cookie );
                            return ConfiguredTheme;
                        }
                    }
                }

                if ( cookie == null )
                {
                    return ConfiguredTheme;
                }

                // Don't allow switching to an invalid theme
                if ( System.IO.Directory.Exists( RockApp.Current.MapPath( "~/Themes/" + cookie.Value ) ) )
                {
                    return cookie.Value;
                }

                // Delete the invalid cookie
                cookie.Expires = RockDateTime.Now.AddDays( -10 );
                cookie.Value = null;
                Rock.Web.UI.RockPage.AddOrUpdateCookie( cookie );

                return ConfiguredTheme;
#endif
            }

            private set
            {
                ConfiguredTheme = value;
            }
        }

        /// <summary>
        /// Gets or sets the default page id.
        /// </summary>
        /// <value>
        /// The default page id.
        /// </value>
        [DataMember]
        public int? DefaultPageId { get; private set; }

        /// <summary>
        /// Gets or sets the default page route unique identifier.
        /// </summary>
        /// <value>
        /// The default page route unique identifier.
        /// </value>
        [DataMember]
        public int? DefaultPageRouteId { get; private set; }

        /// <summary>
        /// Gets the default page reference.
        /// </summary>
        /// <value>
        /// The default page reference.
        /// </value>
        public PageReference DefaultPageReference => new PageReference( DefaultPageId ?? 0, DefaultPageRouteId ?? 0 );


        /// <summary>
        /// Gets or sets the change password page identifier.
        /// </summary>
        /// <value>
        /// The change password page identifier.
        /// </value>
        [DataMember]
        public int? ChangePasswordPageId { get; private set; }

        /// <summary>
        /// Gets or sets the change password page route identifier.
        /// </summary>
        /// <value>
        /// The change password page route identifier.
        /// </value>
        [DataMember]
        public int? ChangePasswordPageRouteId { get; private set; }

        /// <summary>
        /// Gets the change password page reference.
        /// </summary>
        /// <value>
        /// The change password page reference.
        /// </value>
        public PageReference ChangePasswordPageReference => new PageReference( ChangePasswordPageId ?? 0, ChangePasswordPageRouteId ?? 0 );

        /// <summary>
        /// Gets or sets the 404 page id.
        /// </summary>
        /// <value>
        /// The 404 page id.
        /// </value>
        [DataMember]
        public int? PageNotFoundPageId { get; private set; }

        /// <summary>
        /// Gets or sets the 404 page route unique identifier.
        /// </summary>
        /// <value>
        /// The 404 page route unique identifier.
        /// </value>
        [DataMember]
        public int? PageNotFoundPageRouteId { get; private set; }

        /// <summary>
        /// Gets the page not found page reference.
        /// </summary>
        /// <value>
        /// The page not found page reference.
        /// </value>
        public PageReference PageNotFoundPageReference => new PageReference( PageNotFoundPageId ?? 0, PageNotFoundPageRouteId ?? 0 );

        /// <summary>
        /// Gets or sets the login page id.
        /// </summary>
        /// <value>
        /// The login page id.
        /// </value>
        [DataMember]
        public int? LoginPageId { get; private set; }

        /// <summary>
        /// Gets or sets the login page route id.
        /// </summary>
        /// <value>
        /// The login page route id.
        /// </value>
        [DataMember]
        public int? LoginPageRouteId { get; private set; }

        /// <summary>
        /// Gets the login page reference.
        /// </summary>
        /// <value>
        /// The login page reference.
        /// </value>
        public PageReference LoginPageReference => new PageReference( LoginPageId ?? 0, LoginPageRouteId ?? 0 );

        /// <summary>
        /// Gets or sets the communication page identifier.
        /// </summary>
        /// <value>
        /// The communication page identifier.
        /// </value>
        [DataMember]
        public int? CommunicationPageId { get; private set; }

        /// <summary>
        /// Gets or sets the communication page route identifier.
        /// </summary>
        /// <value>
        /// The communication page route identifier.
        /// </value>
        [DataMember]
        public int? CommunicationPageRouteId { get; private set; }

        /// <summary>
        /// Gets the communication page reference.
        /// </summary>
        /// <value>
        /// The communication page reference.
        /// </value>
        public PageReference CommunicationPageReference => new PageReference( CommunicationPageId ?? 0, CommunicationPageRouteId ?? 0 );

        /// <summary>
        /// Gets or sets the registration page id.
        /// </summary>
        /// <value>
        /// The registration page id.
        /// </value>
        [DataMember]
        public int? RegistrationPageId { get; private set; }

        /// <summary>
        /// Gets or sets the registration page route id.
        /// </summary>
        /// <value>
        /// The registration page route id.
        /// </value>
        [DataMember]
        public int? RegistrationPageRouteId { get; private set; }

        /// <summary>
        /// Gets the registration page reference.
        /// </summary>
        /// <value>
        /// The registration page reference.
        /// </value>
        public PageReference RegistrationPageReference => new PageReference( RegistrationPageId ?? 0, RegistrationPageRouteId ?? 0 );

        /// <summary>
        /// Gets or sets the error page.
        /// </summary>
        /// <value>
        /// The error page.
        /// </value>
        [DataMember]
        public string ErrorPage { get; private set; }

        /// <summary>
        /// Gets or sets the google analytics code.
        /// </summary>
        /// <value>
        /// The google analytics code.
        /// </value>
        [DataMember]
        public string GoogleAnalyticsCode { get; private set; }

        /// <summary>
        /// Gets or sets a value indicating whether [enable mobile redirect].
        /// </summary>
        /// <value>
        /// <c>true</c> if [enable mobile redirect]; otherwise, <c>false</c>.
        /// </value>
        [DataMember]
        public bool EnableMobileRedirect { get; private set; }

        /// <summary>
        /// Gets or sets the mobile page identifier.
        /// </summary>
        /// <value>
        /// The mobile page identifier.
        /// </value>
        [DataMember]
        public int? MobilePageId { get; private set; }

        /// <summary>
        /// Gets or sets the external URL.
        /// </summary>
        /// <value>
        /// The external URL.
        /// </value>
        [DataMember]
        public string ExternalUrl { get; private set; }

        /// <summary>
        /// Gets or sets the allowed frame domains.
        /// </summary>
        /// <value>
        /// The allowed frame domains.
        /// </value>
        [DataMember]
        public string AllowedFrameDomains { get; private set; }

        /// <summary>
        /// Gets or sets a value indicating whether [redirect tablets].
        /// </summary>
        /// <value>
        ///   <c>true</c> if [redirect tablets]; otherwise, <c>false</c>.
        /// </value>
        [DataMember]
        public bool RedirectTablets { get; private set; }

        /// <summary>
        /// Gets or sets a value indicating whether page views will be stored in the Interaction tables
        /// </summary>
        /// <value>
        ///   <c>true</c> if [enable page views]; otherwise, <c>false</c>.
        /// </value>
		[DataMember]
        public bool EnablePageViews { get; private set; }

        /// <summary>
        /// Gets or sets the content of the page header.
        /// </summary>
        /// <value>
        /// The content of the page header.
        /// </value>
        [DataMember]
        public string PageHeaderContent { get; private set; }

        /// <summary>
        /// Gets or sets a value indicating whether [allow indexing].
        /// </summary>
        /// <value>
        ///   <c>true</c> if [allow indexing]; otherwise, <c>false</c>.
        /// </value>
        [DataMember]
        public bool AllowIndexing { get; private set; }

        /// <summary>
        /// Gets or sets a value indicating whether this instance is index enabled.
        /// </summary>
        /// <value>
        /// <c>true</c> if this instance is index enabled; otherwise, <c>false</c>.
        /// </value>
        [DataMember]
        public bool IsIndexEnabled { get; private set; }

        /// <summary>
        /// Gets or sets the index starting location.
        /// </summary>
        /// <value>
        /// The index starting location.
        /// </value>
        [DataMember]
        public string IndexStartingLocation { get; private set; }

        /// <summary>
        /// Gets the default page.
        /// </summary>
        public PageCache DefaultPage
        {
            get
            {
                if ( DefaultPageId.HasValue && DefaultPageId.Value != 0 )
                {
                    return PageCache.Get( DefaultPageId.Value );
                }

                return null;
            }
        }

        /// <inheritdoc cref="Site.RequiresEncryption" />
        [DataMember]
        public bool RequiresEncryption { get; private set; }

        /// <inheritdoc cref="Site.EnabledForShortening" />
        [DataMember]
        public bool EnabledForShortening { get; private set; } = true;

        /// <inheritdoc cref="Site.FavIconBinaryFileId" />
        [DataMember]
        public int? FavIconBinaryFileId { get; private set; }

        /// <inheritdoc cref="Site.SiteLogoBinaryFileId" />
        [DataMember]
        public int? SiteLogoBinaryFileId { get; private set; }

        /// <inheritdoc cref="Site.DefaultDomainUri" />
        [DataMember]
        public Uri DefaultDomainUri { get; private set; }

        /// <inheritdoc cref="Site.IsActive" />
        [DataMember]
        public bool IsActive { get; private set; }

        /// <inheritdoc cref="Site.AdditionalSettings" />
        [DataMember]
        public string AdditionalSettings { get; private set; }

        /// <inheritdoc cref="Site.SiteType" />
        [DataMember]
        public SiteType SiteType { get; private set; }

        /// <inheritdoc cref="Site.ConfigurationMobilePhoneBinaryFileId" />
        [DataMember]
        public int? ConfigurationMobilePhoneBinaryFileId { get; private set; }

        /// <inheritdoc cref="Site.ConfigurationMobileTabletBinaryFileId" />
        [DataMember]
        public int? ConfigurationMobileTabletBinaryFileId { get; private set; }

        /// <inheritdoc cref="Site.ThumbnailBinaryFileId" />
        [DataMember]
        public int? ThumbnailBinaryFileId { get; private set; }

        /// <inheritdoc cref="Site.LatestVersionDateTime" />
        public DateTime? LatestVersionDateTime { get; private set; }

        /// <inheritdoc cref="Site.EnableExclusiveRoutes" />
        [DataMember]
        public bool EnableExclusiveRoutes { get; private set; }

        /// <inheritdoc cref="Site.EnablePageViewGeoTracking" />
        [DataMember]
        [RockObsolete( "17.0" )]
        [Obsolete( "Geolocation lookups are now performed on all interactions, regardless of this setting." )]
        public bool EnablePageViewGeoTracking { get; private set; }

        /// <inheritdoc cref="Site.DisablePredictableIds" />
        [DataMember]
        public bool DisablePredictableIds { get; private set; }

        /// <inheritdoc cref="Site.EnableVisitorTracking" />
        [DataMember]
        public bool EnableVisitorTracking { get; private set; }

        /// <inheritdoc cref="Site.EnablePersonalization" />
        [DataMember]
        public bool EnablePersonalization { get; private set; }

        /// <inheritdoc cref="Site.ConfigurationMobilePhoneFileUrl" />
        [DataMember]
        public string ConfigurationMobilePhoneFileUrl { get; private set; }

        /// <inheritdoc cref="Site.ConfigurationTabletFileUrl" />
        [DataMember]
        public string ConfigurationMobileTabletFileUrl { get; private set; }

        /// <inheritdoc cref="Site.ThumbnailFileUrl" />
        [DataMember]
        public string ThumbnailFileUrl { get; private set; }

        /// <summary>
        /// The list of domain names that this site is configured to respond to.
        /// </summary>
        /// <remarks>
        /// DSH: This is internal because I don't know if we want to expose it or not.
        /// </remarks>
        [DataMember]
        internal IReadOnlyList<string> SiteDomainNames { get; private set; }

        #endregion

        /// <summary>
        /// Creates a new instance of <see cref="SiteCache"/>.
        /// </summary>
        public SiteCache()
        {
            // Value List entries are pipe-delimited.
            _redirectDomains = new Lazy<List<string>>( () => GetAttributeValue( "AllowedRedirectDomains" )
                .SplitDelimitedValues( "|", StringSplitOptions.RemoveEmptyEntries )
                .ToList() );
        }

        #region Public Methods

        /// <summary>
        /// Copies from model.
        /// </summary>
        /// <param name="entity">The entity.</param>
        public override void SetFromEntity( IEntity entity )
        {
            base.SetFromEntity( entity );

            var site = entity as Site;
            if ( site == null )
            {
                return;
            }

            IsSystem = site.IsSystem;
            Name = site.Name;
            Description = site.Description;
            Theme = site.Theme;
            DefaultPageId = site.DefaultPageId;
            DefaultPageRouteId = site.DefaultPageRouteId;
            LoginPageId = site.LoginPageId;
            LoginPageRouteId = site.LoginPageRouteId;
            ChangePasswordPageId = site.ChangePasswordPageId;
            ChangePasswordPageRouteId = site.ChangePasswordPageRouteId;
            RegistrationPageId = site.RegistrationPageId;
            RegistrationPageRouteId = site.RegistrationPageRouteId;
            PageNotFoundPageId = site.PageNotFoundPageId;
            PageNotFoundPageRouteId = site.PageNotFoundPageRouteId;
            CommunicationPageId = site.CommunicationPageId;
            CommunicationPageRouteId = site.CommunicationPageRouteId;
            ErrorPage = site.ErrorPage;
            GoogleAnalyticsCode = site.GoogleAnalyticsCode;
            EnableMobileRedirect = site.EnableMobileRedirect;
            MobilePageId = site.MobilePageId;
            ExternalUrl = site.ExternalUrl;
            AllowedFrameDomains = site.AllowedFrameDomains;
            RedirectTablets = site.RedirectTablets;
            EnablePageViews = site.EnablePageViews;
            PageHeaderContent = site.PageHeaderContent;
            AllowIndexing = site.AllowIndexing;
            IsIndexEnabled = site.IsIndexEnabled;
            IndexStartingLocation = site.IndexStartingLocation;
            RequiresEncryption = site.RequiresEncryption;
            EnabledForShortening = site.EnabledForShortening;
            FavIconBinaryFileId = site.FavIconBinaryFileId;
            SiteLogoBinaryFileId = site.SiteLogoBinaryFileId;
            IsActive = site.IsActive;
            DefaultDomainUri = site.DefaultDomainUri;
            SiteType = site.SiteType;
            AdditionalSettings = site.AdditionalSettings;
            ConfigurationMobilePhoneBinaryFileId = site.ConfigurationMobilePhoneBinaryFileId;
            ConfigurationMobileTabletBinaryFileId = site.ConfigurationMobileTabletBinaryFileId;
            ConfigurationMobilePhoneFileUrl = site.ConfigurationMobilePhoneFileUrl;
            ConfigurationMobileTabletFileUrl = site.ConfigurationTabletFileUrl;
            ThumbnailBinaryFileId = site.ThumbnailBinaryFileId;
            ThumbnailFileUrl = site.ThumbnailFileUrl;
            LatestVersionDateTime = site.LatestVersionDateTime;
            EnableExclusiveRoutes = site.EnableExclusiveRoutes;
#pragma warning disable CS0618 // Type or member is obsolete
            EnablePageViewGeoTracking = site.EnablePageViewGeoTracking;
#pragma warning restore CS0618 // Type or member is obsolete
            DisablePredictableIds = site.DisablePredictableIds;
            EnableVisitorTracking = site.EnableVisitorTracking;
            EnablePersonalization = site.EnablePersonalization;

            SiteDomainNames = site.SiteDomains.Select( d => d.Domain ).ToList();
            foreach ( var domain in SiteDomainNames )
            {
                _siteDomains.AddOrUpdate( domain, site.Id, ( k, v ) => site.Id );
            }

            // A host resolved before the domain list changed must be looked up again.
            _resolvedHosts.Clear();
        }

        /// <summary>
        /// Returns a <see cref="System.String"/> that represents this instance.
        /// </summary>
        /// <returns>
        /// A <see cref="System.String"/> that represents this instance.
        /// </returns>
        public override string ToString()
        {
            return Name;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Redirects to default page.
        /// </summary>
        public void RedirectToDefaultPage()
        {
            var context = HttpContext.Current;
            context.Response.Redirect( "/", false );
            context.ApplicationInstance.CompleteRequest();
        }
#endif

        /// <summary>
        /// Gets the login URL with return URL.
        /// </summary>
        /// <returns></returns>
        public string GetLoginUrlWithReturnUrl()
        {
#if REVIEW_NETFRAMEWORK
            var context = HttpContext.Current;
#endif

            // When the site does not define its own login page, fall back to the
            // globally configured login URL rather than returning nothing.
            if ( LoginPageId is null )
            {
                var fallbackLoginUrl = RockPageHelper.FallbackLoginUrl;

#if REVIEW_NETFRAMEWORK
                if ( context == null )
                {
                    return fallbackLoginUrl;
                }

                // Strip the rckipid token so the user logs in as a real user
                // rather than being re-impersonated via the token after the
                // redirect (matches the configured-login-page path below).
                var fallbackReturnUrl = context.Request.QueryString["returnUrl"] ??
                    context.Server.UrlEncode( PersonToken.RemoveRockMagicToken( context.Request.RawUrl ) );

                var separator = fallbackLoginUrl.Contains( "?" ) ? "&" : "?";
                return $"{fallbackLoginUrl}{separator}returnurl={fallbackReturnUrl}";
#else
                return fallbackLoginUrl;
#endif
            }

            var pageReference = LoginPageReference;

#if REVIEW_NETFRAMEWORK
            if ( context != null )
            {
                var parms = new Dictionary<string, string>();

                // if there is a rckipid token, we don't want to include it when they go to login page since they are going there to log in as a real user
                // this also prevents an issue where they would log in as a real user, but then get logged in with the token instead after they are redirected
                var returnUrl = context.Request.QueryString["returnUrl"] ??
                context.Server.UrlEncode( PersonToken.RemoveRockMagicToken( context.Request.RawUrl ) );

                parms.Add( "returnurl", returnUrl );
                pageReference.Parameters = parms;
            }
#endif

            return pageReference?.BuildUrl() ?? string.Empty;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Redirects to login page.
        /// </summary>
        public void RedirectToLoginPage( bool includeReturnUrl )
        {
            var context = HttpContext.Current;

            if ( includeReturnUrl )
            {
                var url = GetLoginUrlWithReturnUrl();
                context.Response.Redirect( url, false );
            }
            else
            {
                var url = LoginPageId is null
                    ? RockPageHelper.FallbackLoginUrl
                    : LoginPageReference.BuildUrl();
                context.Response.Redirect( url, false );
            }

            context.ApplicationInstance.CompleteRequest();
        }

        /// <summary>
        /// Redirects to change password page.
        /// </summary>
        /// <param name="isChangePasswordRequired">if set to <c>true</c> [is change password required].</param>
        /// <param name="includeReturnUrl">if set to <c>true</c> [include return URL].</param>
        [RockObsolete( "17.0" )]
        [Obsolete( "Use the RedirectToChangePasswordPage method that takes a userLogin parameter instead." )]
        public void RedirectToChangePasswordPage( bool isChangePasswordRequired, bool includeReturnUrl )
        {
            RedirectToChangePasswordPage( isChangePasswordRequired, includeReturnUrl, null );
        }

        /// <summary>
        /// Redirects to the change password page.
        /// </summary>
        /// <param name="isChangePasswordRequired">Whether a password change is required.</param>
        /// <param name="includeReturnUrl">Whether to include the ReturnUrl parameter when redirecting.</param>
        /// <param name="userLogin">The <see cref="UserLogin"/> of the individual whose password should be changed.</param>
        /// <remarks>
        /// If <paramref name="isChangePasswordRequired"/> is <see langword="true"/> and <paramref name="userLogin"/> is
        /// provided, a <see cref="HistoryLogin"/> record will be saved.
        /// </remarks>
        public void RedirectToChangePasswordPage( bool isChangePasswordRequired, bool includeReturnUrl, UserLogin userLogin )
        {
            var context = HttpContext.Current;

            var pageReference = ChangePasswordPageReference;

            var parms = new Dictionary<string, string>();
            var returnUrl = context.Request.QueryString["returnUrl"] ?? context.Server.UrlEncode( context.Request.RawUrl );

            if ( isChangePasswordRequired )
            {
                parms.Add( "ChangeRequired", "True" );

                if ( userLogin != null )
                {
                    var returnUrlInnerQueryParams = OidcHelper.GetInnerQueryParams( returnUrl );
                    var oidcClientId = OidcHelper.GetClientId( returnUrlInnerQueryParams );

                    new HistoryLogin
                    {
                        UserName = userLogin.UserName,
                        UserLoginId = userLogin.Id,
                        AuthClientClientId = oidcClientId,
                        WasLoginSuccessful = false,
                        LoginFailureReason = Enums.Security.LoginFailureReason.PasswordChangeRequired
                    }.SaveAfterDelay();
                }
            }

            if ( includeReturnUrl )
            {
                parms.Add( "ReturnUrl", returnUrl );
            }

            pageReference.Parameters = parms;

            context.Response.Redirect( pageReference.BuildUrl(), false );
            context.ApplicationInstance.CompleteRequest();
        }

        /// <summary>
        /// Redirects to communication page.
        /// </summary>
        public void RedirectToCommunicationPage()
        {
            var context = HttpContext.Current;
            context.Response.Redirect( CommunicationPageReference.BuildUrl(), false );
            context.ApplicationInstance.CompleteRequest();
        }

        /// <summary>
        /// Redirects to registration page.
        /// </summary>
        public void RedirectToRegistrationPage()
        {
            var context = HttpContext.Current;
            context.Response.Redirect( RegistrationPageReference.BuildUrl(), false );
            context.ApplicationInstance.CompleteRequest();
        }

        /// <summary>
        /// Redirects to registration page.
        /// </summary>
        public void RedirectToPageNotFoundPage()
        {
            var context = HttpContext.Current;
            context.Response.Redirect( PageNotFoundPageReference.BuildUrl(), false );
            context.ApplicationInstance.CompleteRequest();
        }
#endif

        /// <summary>
        /// Determines whether the browser may be redirected to <paramref name="redirectUrl"/>. Relative URLs are
        /// allowed, as are the current request's host, the organization's website, the public application root and
        /// this site's Allowed Redirect Domains.
        /// </summary>
        /// <param name="redirectUrl">The URL the browser would be redirected to.</param>
        /// <param name="requestUri">The URI of the current request.</param>
        /// <returns><c>true</c> if the browser may be redirected to <paramref name="redirectUrl"/>; otherwise, <c>false</c>.</returns>
        public bool IsSafeRedirectUrl( string redirectUrl, Uri requestUri )
        {
            var globalAttributes = GlobalAttributesCache.Get();

            return IsSafeRedirectUrl(
                redirectUrl,
                requestUri,
                globalAttributes.GetValue( "OrganizationWebsite" ),
                globalAttributes.GetValue( "PublicApplicationRoot" ),
                _redirectDomains.Value
            );
        }

        #endregion

        #region Static Methods

        /// <summary>
        /// Returns site based on domain
        /// </summary>
        /// <param name="host">The host.</param>
        /// <returns></returns>
        public static SiteCache GetSiteByDomain( string host )
        {
            // 253 characters is the longest valid DNS host name.
            var isValidHostName = host.IsNotNullOrWhiteSpace() && host.Length <= 253;
            if ( !isValidHostName )
            {
                return null;
            }

            int? siteId;
            if ( _siteDomains.TryGetValue( host, out siteId ) || _resolvedHosts.TryGetValue( host, out siteId ) )
            {
                return siteId.HasValue ? Get( siteId.Value ) : null;
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var siteDomainService = new SiteDomainService( rockContext );
                var siteDomain = siteDomainService.GetByDomain( host ) ?? siteDomainService.GetByDomainContained( host );
                siteId = siteDomain?.SiteId;
            }

            /*
                12/07/26 - JMH

                Configured site domains stay cached in _siteDomains for good, through SetFromEntity.
                Any other host comes from the request, so lookups for those go in a separate
                dictionary that is emptied once it reaches MaxResolvedHosts. That keeps memory
                bounded at the cost of an occasional repeat lookup.

                Reason: Bound the size of the site host lookup cache.
            */
            if ( _resolvedHosts.Count >= MaxResolvedHosts )
            {
                _resolvedHosts.Clear();
            }

            _resolvedHosts[host] = siteId;

            return siteId.HasValue ? Get( siteId.Value ) : null;
        }

        /// <summary>
        /// Determines whether the host name is one of the domains configured on any site.
        /// Reads the site cache only, so it does not query the database once the cache is warm
        /// and does not add entries to the domain lookup map.
        /// </summary>
        /// <param name="host">The host name to check, without a port.</param>
        /// <returns><c>true</c> if the host name is allowed by a configured site domain; otherwise, <c>false</c>.</returns>
        internal static bool IsSiteDomain( string host )
        {
            return IsSiteDomain( host, All().Where( s => s.SiteDomainNames != null ).SelectMany( s => s.SiteDomainNames ) );
        }

        /// <summary>
        /// Determines whether the host name matches one of the domain names, ignoring case: the domain
        /// itself, any subdomain of it (www.church.org or es.church.org for church.org), the bare
        /// name when the www name is listed (church.org for www.church.org), or any other subdomain
        /// of that bare name when the www name is listed (es.church.org for www.church.org).
        /// The loopback names localhost, 127.0.0.1 and ::1 always match.
        /// A leading http:// or https:// and a trailing slash on a stored domain are ignored,
        /// the same clean-up Site.DefaultDomainUri does.
        /// </summary>
        /// <param name="host">The host name to check, without a port.</param>
        /// <param name="siteDomainNames">The configured site domain names.</param>
        /// <returns><c>true</c> if the host name is allowed by one of the domain names; otherwise, <c>false</c>.</returns>
        /// <remarks>Internal so that it can be unit tested.</remarks>
        internal static bool IsSiteDomain( string host, IEnumerable<string> siteDomainNames )
        {
            if ( host.IsNullOrWhiteSpace() )
            {
                return false;
            }

            host = host.Trim();

            /*
                10/26/2026 - MSE

                Only a plain host name or IP address can match. A value such as "evil.test/x.church.org"
                ends with ".church.org" but a URL built from it points at evil.test, so anything with a
                port, path, query, fragment or other delimiter is rejected before the suffix checks below.

                Reason: Prevent a URL delimiter in the host from passing the domain check.
            */
            if ( !ExtensionMethods.IsPlainHostName( host ) )
            {
                return false;
            }

            /*
                10/26/2026 - MSE

                Loopback host names are always allowed. A link built on the loopback name points back at
                the machine of the person who opens it, so it cannot carry a sign-in code to someone else.
                Without this, a development or staging copy restored from production (where localhost is
                not a site domain) would build every link on the production PublicApplicationRoot host.

                Reason: Keep links on dev boxes local without trusting any other host.
            */
            if ( string.Equals( host, "localhost", StringComparison.OrdinalIgnoreCase )
                || host == "127.0.0.1"
                || host == "::1"
                || host == "[::1]" )
            {
                return true;
            }

            if ( siteDomainNames == null )
            {
                return false;
            }

            foreach ( var siteDomainName in siteDomainNames )
            {
                var domain = siteDomainName?.Trim();
                if ( domain.IsNullOrWhiteSpace() )
                {
                    continue;
                }

                if ( domain.StartsWith( "http://", StringComparison.OrdinalIgnoreCase ) )
                {
                    domain = domain.Substring( 7 );
                }
                else if ( domain.StartsWith( "https://", StringComparison.OrdinalIgnoreCase ) )
                {
                    domain = domain.Substring( 8 );
                }

                domain = domain.TrimEnd( '/' );

                /*
                    10/26/2026 - MSE

                    An IP address has no subdomains, so a listed IP address matches only itself.
                    Without this, a forwarded host such as 1.10.0.0.5 would match a listed 10.0.0.5
                    through the subdomain suffix rule below.

                    Reason: Match listed IP addresses exactly, never as a suffix.
                */
                if ( System.Net.IPAddress.TryParse( domain.Trim( '[', ']' ), out var domainAddress ) )
                {
                    var isSameAddress = System.Net.IPAddress.TryParse( host.Trim( '[', ']' ), out var hostAddress )
                        && domainAddress.Equals( hostAddress );

                    if ( isSameAddress )
                    {
                        return true;
                    }

                    continue;
                }

                if ( string.Equals( domain, host, StringComparison.OrdinalIgnoreCase )
                    || host.EndsWith( "." + domain, StringComparison.OrdinalIgnoreCase )
                    || string.Equals( domain, "www." + host, StringComparison.OrdinalIgnoreCase ) )
                {
                    return true;
                }

                /*
                    10/26/2026 - MSE

                    A listed www name (www.church.org) also allows the other subdomains of its bare name
                    (es.church.org for a Weglot language host, rock.church.org for an internal or webhook
                    host). This is the same trust already given to every subdomain when the bare name
                    itself is listed. The match still requires the dot, so evilchurch.org never matches,
                    and the bare name must contain a dot so that a listing like www.org cannot allow a
                    whole top level domain.

                    Reason: Weglot and sibling hosts of a listed www domain keep their own links.
                */
                if ( domain.StartsWith( "www.", StringComparison.OrdinalIgnoreCase ) )
                {
                    var bareDomain = domain.Substring( 4 );
                    var isBareDomainValid = bareDomain.Contains( "." ) && !bareDomain.StartsWith( "." );

                    if ( isBareDomainValid && host.EndsWith( "." + bareDomain, StringComparison.OrdinalIgnoreCase ) )
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Returns an iterator over all the active sites in the site cache.
        /// The iterator may be further acted upon and collected to any collections as required by the caller.
        /// </summary>
        public static IEnumerable<SiteCache> GetAllActiveSites()
        {
            return All()
                .Where( site => site.IsActive );
        }

        /// <summary>
        /// Determines whether the browser may be redirected to <paramref name="redirectUrl"/>. Relative URLs are
        /// allowed, as are the current request's host, the organization's website, the public application root and
        /// the allowed redirect domains.
        /// </summary>
        /// <param name="redirectUrl">The URL the browser would be redirected to.</param>
        /// <param name="requestUri">The URI of the current request.</param>
        /// <param name="organizationWebsite">The OrganizationWebsite global attribute value.</param>
        /// <param name="publicApplicationRoot">The PublicApplicationRoot global attribute value.</param>
        /// <param name="redirectDomains">The site's Allowed Redirect Domain(s).</param>
        /// <returns><c>true</c> if the browser may be redirected to <paramref name="redirectUrl"/>; otherwise, <c>false</c>.</returns>
        /// <remarks>This method is internal so that it can be used for unit testing.</remarks>
        internal static bool IsSafeRedirectUrl( string redirectUrl, Uri requestUri, string organizationWebsite, string publicApplicationRoot, IEnumerable<string> redirectDomains )
        {
            var allowedHosts = new List<string>
            {
                requestUri?.Host,
                organizationWebsite,
                publicApplicationRoot
            };

            allowedHosts.AddRange( redirectDomains );

            return redirectUrl.IsSafeRedirectUrl( allowedHosts );
        }

        #endregion
    }
}