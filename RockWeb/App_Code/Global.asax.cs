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
using Microsoft.Extensions.DependencyInjection;

using Rock;
using Rock.Communication;
using Rock.Configuration;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Utility;
using Rock.Web.Cache;
using Rock.WebStartup;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Caching;

[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.Global" )]
namespace RockWeb
{
    /// <summary>
    ///
    /// </summary>
    public class Global : System.Web.HttpApplication
    {
        #region Fields

        /// <summary>
        /// How long to wait before logging another occurrence of a throttled
        /// exception signature. See <see cref="ShouldThrottleException"/>.
        /// </summary>
        private static readonly TimeSpan ThrottledExceptionWindow = TimeSpan.FromMinutes( 5 );

        #endregion

        #region Obsolete

        /*
            11/13/26 - CLAUDE

            The stage 2 startup, shutdown and transaction queue logic moved to
            RockApplicationStartupHelper. These members were public on Global, so
            plugins compiled at runtime against RockWeb could still reference
            them. Each member forwards to the helper so existing callers keep
            the same behavior. The QueueInUse setter is ignored because the
            helper owns that flag and an outside write could stop the queue
            from ever draining again.

            Reason: Keep plugins that referenced Global compiling after the move.
        */

        /// <summary>
        /// Gets a value indicating whether the transaction queue is currently
        /// being drained. Setting this value has no effect.
        /// </summary>
        [Obsolete( "Use RockApplicationStartupHelper.QueueInUse instead." )]
        [RockObsolete( "21.0" )]
        public static bool QueueInUse
        {
            get => RockApplicationStartupHelper.QueueInUse;
            set
            {
            }
        }

        /// <summary>
        /// The thread that compiles the themes during startup.
        /// </summary>
        [Obsolete( "Use RockApplicationStartupHelper.CompileThemesThread instead." )]
        [RockObsolete( "21.0" )]
        public static Thread CompileThemesThread => RockApplicationStartupHelper.CompileThemesThread;

        /// <summary>
        /// The thread that compiles the block types during startup.
        /// </summary>
        [Obsolete( "Use RockApplicationStartupHelper.BlockTypeCompilationThread instead." )]
        [RockObsolete( "21.0" )]
        public static Thread BlockTypeCompilationThread => RockApplicationStartupHelper.BlockTypeCompilationThread;

        /// <summary>
        /// Drains the transaction queue.
        /// </summary>
        [Obsolete( "Use RockApplicationStartupHelper.DrainTransactionQueue() instead." )]
        [RockObsolete( "21.0" )]
        public static void DrainTransactionQueue()
        {
            RockApplicationStartupHelper.DrainTransactionQueue();
        }

        /// <summary>
        /// Adds the call back that is used to drain the transaction queue every
        /// 60 seconds and do KeepAlive (if configured).
        /// </summary>
        [Obsolete( "Use RockApplicationStartupHelper.AddCallBack() instead." )]
        [RockObsolete( "21.0" )]
        public static void AddCallBack()
        {
            RockApplicationStartupHelper.AddCallBack();
        }

        /// <summary>
        /// Called every 60 seconds to drain the transaction queue and keep alive (if configured).
        /// </summary>
        /// <param name="k">The cache key.</param>
        /// <param name="v">The cache value.</param>
        /// <param name="r">The reason the item was removed.</param>
        [Obsolete( "Use RockApplicationStartupHelper.CacheItemRemoved() instead." )]
        [RockObsolete( "21.0" )]
        public static void CacheItemRemoved( string k, object v, CacheItemRemovedReason r )
        {
            RockApplicationStartupHelper.CacheItemRemoved( k, v, r );
        }

        /// <summary>
        /// Runs any custom startup methods.
        /// </summary>
        [Obsolete( "Use RockApplicationStartupHelper.RunStartups() instead." )]
        [RockObsolete( "21.0" )]
        public void RunStartups()
        {
            RockApplicationStartupHelper.RunStartups();
        }

        #endregion

        #region Asp.Net Events

        /// <summary>
        /// Handles the Pre Send Request event of the Application control.
        /// </summary>
        protected void Application_PreSendRequestHeaders()
        {
            Response.Headers.Remove( "Server" );
            Response.Headers.Remove( "X-AspNet-Version" );

            bool useFrameDomains = false;
            string allowedDomains = string.Empty;

            int? siteId = ( Context.Items["Rock:SiteId"] ?? string.Empty ).ToString().AsIntegerOrNull();

            // We only care about protecting content served up through Rock, not the static
            // content assets on the file system. Only Rock pages would have a site.
            if ( !siteId.HasValue )
            {
                return;
            }

            try
            {
                if ( siteId.HasValue )
                {
                    var site = SiteCache.Get( siteId.Value );
                    if ( site != null && !string.IsNullOrWhiteSpace( site.AllowedFrameDomains ) )
                    {
                        useFrameDomains = true;
                        allowedDomains = site.AllowedFrameDomains;
                    }
                }
            }
            catch
            {
                // ignore any exception that might have occurred
            }

            if ( useFrameDomains )
            {
                // string concat is 5x faster than String.Format in this scenario
                Response.AddHeader( "Content-Security-Policy", "frame-ancestors " + allowedDomains );
            }
            else
            {
                Response.AddHeader( "X-Frame-Options", "SAMEORIGIN" );
                Response.AddHeader( "Content-Security-Policy", "frame-ancestors 'self'" );
            }
        }

        /// <summary>
        /// Handles the Start event of the Application control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Application_Start( object sender, EventArgs e )
        {
            RockApplicationStartupHelper.RunApplicationStartupStage2( typeof( Global ).Assembly );
        }

        /// <summary>
        /// Handles the EndRequest event of the Application control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Application_EndRequest( object sender, EventArgs e )
        {
            // Release the RockRequestContext attached in
            // Application_BeginRequest. Done before any early return so
            // every request that opens a context also closes it.
            RockRequestContext.DetachFromCurrentRequest( Context );

            /*
            4/28/2019 - JME
            The goal of the code below is to ensure that all cookies are set to be secured if
            the request is HTTPS. This is a bit tricky as we don't want to always make them
            secured as the server may not support SSL (development or small organizations).
            https://www.hanselman.com/blog/HowToForceAllCookiesToSecureUnderASPNET11.aspx

            Also, if the Request starts as HTTP and then the site redirects to HTTPS because it
            is required the Session cookie will have been created as unsecured. The code that does
            this redirection has been updated to clear the session cookie so it will be recreated
            as secured.

            Reason: Life.Church Request to increase security
            */

            // Set cookies to be secured if the site has SSL
            // https://www.hanselman.com/blog/HowToForceAllCookiesToSecureUnderASPNET11.aspx
            if ( !Request.IsSecureConnection || Response.Cookies.Count == 0 )
            {
                return;
            }

            foreach ( string key in Response.Cookies.AllKeys )
            {
                Response.Cookies[key].Secure = true;
            }
        }

        /// <summary>
        /// Handles the Start event of the Session control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Session_Start( object sender, EventArgs e )
        {
            try
            {
                var currentUserName = RockApp.Current.GetRequiredService<IRockRequestContextAccessor>().RockRequestContext?.CurrentUser?.UserName;

                Task.Run( () =>
                {
                    UserLoginService.UpdateLastLogin(
                        new UpdateLastLoginArgs {
                            UserName = currentUserName,
                            ShouldSkipWritingHistoryLog = true
                        }
                    );
                } );
            }
            catch
            {
                // ignore exception
            }

            // The browser-session identifier is no longer stored in ASP.NET Session
            // ("RockSessionId"). It now lives in the cookie-backed
            // RockRequestContext.SessionGuid (see RequestCookieKey.ROCK_SESSION_ID),
            // established in Application_BeginRequest, because ASP.NET Session state is
            // not available that early in the pipeline.
        }

        /// <summary>
        /// Handles the End event of the Session control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Session_End( object sender, EventArgs e )
        {
            // Online state is no longer tracked on UserLogin; it is derived
            // from PersonSession. The session-end offline-flag write was removed
            // with the PersonSession migration. The handler shell is retained
            // for any future Session_End work.
        }

        /// <summary>
        /// Handles the BeginRequest event of the Application control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Application_BeginRequest( object sender, EventArgs e )
        {
            Context.AddOrReplaceItem( "Request_Start_Time", RockDateTime.Now );

            // Legacy cookie kill-switch.
            //
            // Remove this block when legacy cookie support is sunset
            // alongside FindOrCreateLegacyUpgradeSession (currently targeted
            // around Rock v23). New-format cookies are kill-switched inside
            // PersonSessionService.ResolveSessionForRequest below against
            // PersonSession.IssuedDateTime; for those, the Decrypt call
            // here is a harmless no-op (the new format is not a
            // FormsAuthenticationTicket and the Decrypt result is dropped).
            try
            {
                var cookie = Request.Cookies[System.Web.Security.FormsAuthentication.FormsCookieName];

                if ( cookie != null )
                {
                    var rejectAuthenticationCookiesIssuedBefore = new SecuritySettingsService()
                        .SecuritySettings?
                        .RejectAuthenticationCookiesIssuedBefore;

                    // Ensure the rejection date and time are not set in the future,
                    // as this will block all logins until the date is in the past.
                    if ( rejectAuthenticationCookiesIssuedBefore.HasValue
                         && rejectAuthenticationCookiesIssuedBefore.Value <= RockDateTime.Now )
                    {
                        var ticket = System.Web.Security.FormsAuthentication.Decrypt( cookie.Value );

#pragma warning disable CS0618 // Type or member is obsolete
                        if ( ticket != null && PersonSessionService.GetLegacyTicketIssuedDateTime( ticket ) < rejectAuthenticationCookiesIssuedBefore.Value )
#pragma warning restore CS0618 // Type or member is obsolete
                        {
                            // This runs before the person is authenticated, so removing the cookie
                            // prevents them from being authenticated.
                            this.Request.Cookies.Remove( System.Web.Security.FormsAuthentication.FormsCookieName );
                        }
                    }
                }
            }
            catch ( Exception ex )
            {
                // If invalid cookie data is received, write the exception to the
                // debug console for developers to see during testing.
                // Otherwise, ignore this exception and avoid logging it to keep the logs clean.
                Debug.WriteLine( ex.Message );
            }

            WebRequestHelper.SetThreadCultureFromRequest( HttpContext.Current?.Request );

            // Build the single RockRequestContext for this request and
            // register it on the accessor so downstream handlers (RockPage,
            // REST ServiceScopeHandler, etc.) consume the same instance
            // instead of constructing their own. This also snapshots the
            // request cookies (see RockRequestContext), so the new-format
            // .ROCK cookie can still be resolved later in the pipeline even
            // though this handler does not read it.
            //
            // New-format .ROCK cookie resolution (the database session lookup)
            // is not done here. Application_BeginRequest runs for every request,
            // including the 70+ static asset requests a single authenticated page
            // load can generate; resolving here would do a database hit per asset.
            // Instead a lazy factory is installed below, so the lookup only happens
            // when something first reads the current identity.
            RockRequestContext rockRequestContext;

            try
            {
                rockRequestContext = RockRequestContext.AttachToCurrentRequest( Context );
            }
            catch ( Exception ex )
            {
                /*
                    10/27/26 - CLAUDE

                    An exception here would fail every request before a handler is
                    chosen, including static files and the error page. The request
                    continues without a context instead: RockPage and the REST
                    handler report the missing context through normal error
                    handling, and everything else keeps working.

                    The exception is intentionally not written to the exception log.
                    This should never happen, and the most likely cause (an
                    unavailable database) would make logging throw as well.

                    Reason: Failing to build the request context must not fail every request.
                */
                Debug.WriteLine( ex.Message );

                return;
            }

            /*
                9/10/26 - CLAUDE

                Install a lazily-invoked identity resolver on the request context. It
                resolves the PersonSession - the FULL, side-effecting resolution
                (reissue, kill-switch mark-inactive, locked-out sign-out) - only when
                the current identity is first read, so:
                  - static-asset requests that never read identity pay nothing, which
                    is the same reason the eager per-asset lookup was deferred above;
                  - OWIN-terminated requests (SignalR, OIDC, plugins) - which never run
                    Application_PostMapRequestHandler - resolve AND invalidate a session
                    when they ask for the current person;
                  - managed requests resolve exactly once: PostMapRequestHandler reads
                    PersonSession (triggering this factory) rather than resolving
                    separately, then applies the managed-only side effects
                    (Context.User, HttpContext.Items).

                The closure MUST NOT throw: Lazy caches an exception and would then
                fault every identity read for the request, so a resolve failure is
                swallowed to null - the same way PostMapRequestHandler treats a bad
                cookie. Cookie reissue inside ResolveSessionForRequest is itself
                best-effort, so a late/OWIN cookie-write failure does not discard the
                resolved session. The RockContext is intentionally not disposed so the
                resolved Person / UserLogin stay usable for the rest of the request.

                Reason: Give OWIN and lazy consumers a single, pipeline-agnostic identity source that also invalidates.
            */
            rockRequestContext.SetPersonSessionFactory( () =>
            {
                try
                {
                    var rockContext = RockApp.Current.CreateRockContext();
                    return new PersonSessionService( rockContext ).ResolveSessionForRequest( rockRequestContext );
                }
                catch ( Exception ex )
                {
                    Debug.WriteLine( ex.Message );
                    return null;
                }
            } );
        }

        /// <summary>
        /// Handles the AuthenticateRequest event of the Application control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Application_AuthenticateRequest( object sender, EventArgs e )
        {
        }

        /// <summary>
        /// Handles the PostMapRequestHandler event of the Application control.
        /// By this stage the request's handler has been selected, so a dynamic
        /// request (which maps to a managed handler) can be told apart from a
        /// natively served static file (which has no managed handler). For dynamic
        /// requests this reads <c>RockRequestContext.PersonSession</c>, which triggers
        /// the lazy identity factory installed in <c>Application_BeginRequest</c> (or
        /// returns the session set by a legacy upgrade), then applies the managed-only
        /// side effects (<c>Context.User</c> and <c>HttpContext.Items</c>). Static
        /// files are skipped so the many static asset requests a single authenticated
        /// page load generates do not each incur a database session lookup.
        /// </summary>
        /// <remarks>
        /// Legacy cookies are resolved earlier, in
        /// <c>Application_PostAuthenticateRequest</c>, via
        /// <c>FormsAuthenticationModule</c> plus the upgrade shim; that path sets the
        /// session explicitly, so reading <c>PersonSession</c> here returns it without
        /// re-triggering the factory (no re-resolve, no clobber).
        /// </remarks>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Application_PostMapRequestHandler( object sender, EventArgs e )
        {
            // A null handler means the request is being served by a native IIS
            // module (static files: CSS, JS, fonts, images). No block or REST
            // code will run, so there is nothing to resolve a person for; skip
            // the database lookup entirely. Managed handlers that serve
            // near-static content (bundles, ScriptResource.axd, WebResource.axd)
            // are non-null and still resolve, but that is a small bounded set
            // and the lookup is harmless for them.
            if ( Context.Handler == null )
            {
                return;
            }

            // Bridge-code escape hatch, same as Application_PostAuthenticateRequest:
            // the canonical IRockRequestContextAccessor is internal and cannot be
            // reached from RockWeb's runtime-generated assembly, so read the
            // request context back out of HttpContext.Items where
            // AttachToCurrentRequest stashed it in Application_BeginRequest.
            var rockRequestContext = Context.Items[RockRequestContext.HttpContextItemsKey] as RockRequestContext;
            if ( rockRequestContext == null )
            {
                return;
            }

            try
            {
                // Reading PersonSession triggers the lazy identity factory installed
                // in Application_BeginRequest (the full, side-effecting resolution:
                // reissue, kill-switch mark-inactive, locked-out sign-out) for a
                // new-format cookie, or returns the session already set explicitly by
                // the legacy upgrade in Application_PostAuthenticateRequest. Either way
                // resolution happens exactly once, and the identity is then available
                // on the request context (CurrentPerson / CurrentUser derive from the
                // session, so Impersonation / UserToken sessions resolve a person even
                // without a backing UserLogin).
                var personSession = rockRequestContext.PersonSession;

                // Apply the managed-only side effects the factory does not: mirror the
                // resolved identity into HttpContext.Items (read by the Model<T> audit
                // path and WebForms / Lava CurrentPerson) and set an authenticated
                // principal. Only UserLogin-backed sessions get a principal;
                // Impersonation / UserToken sessions do not (core reads the person from
                // RockRequestContext, not the principal). Null propagation makes this a
                // clean no-op for anonymous requests.
                Context.Items["CurrentPerson"] = rockRequestContext.CurrentPerson;
                Context.Items["CurrentUser"] = rockRequestContext.CurrentUser;

                /*
                    9/11/26 - CLAUDE

                    LEGACY PLUGIN-COMPATIBILITY. Setting Context.User (and the matching
                    HttpContext.Items write above) exists only so plugins that still read
                    HttpContext.Current.User / Thread.CurrentPrincipal / Items["CurrentPerson"]
                    keep working during the deprecation window. Core Rock no longer reads
                    the principal for the current person: RockPage proxies RockRequestContext,
                    the REST cookie path and FileUploader read RockRequestContext, and the
                    audit / Lava / workflow readers were migrated to RockRequestContext.

                    It is also inherently incomplete - a principal is set only for
                    UserLogin-backed sessions, so Impersonation / UserToken sessions (which
                    have a CurrentPerson but no UserLogin) never get one - which is exactly
                    why core must not depend on it.

                    Remove this principal write (and the matching one in
                    Application_PostAuthenticateRequest) in a future major version once
                    plugin guidance has moved to RockRequestContext. See the spec's
                    "The principal (Context.User) is a managed-pipeline convenience" note.

                    Reason: Context.User is a plugin-compat shim; core reads identity from RockRequestContext.
                */
                if ( personSession?.UserLogin != null )
                {
                    var identity = new System.Security.Principal.GenericIdentity( personSession.UserLogin.UserName );
                    Context.User = new System.Security.Principal.GenericPrincipal( identity, null );
                }

                // NOTE: Activity tracking (UpdatePersonSessionLastActivity) is
                // intentionally NOT fired here. This event still runs for many
                // near-static requests (bundles, .axd), so firing here would
                // over-count. Activity is ticked at the request entry points that
                // represent real usage: RockPage (page requests) and the REST
                // pipeline (ServiceScopeHandler / AuthenticateAttribute).
            }
            catch ( Exception ex )
            {
                // ResolveSessionForRequest handles tampered/invalid cookies
                // internally by returning null, so anything that escapes here is
                // an infrastructure-level failure. Swallow it so a single bad
                // cookie cannot 500 the whole request pipeline; the request
                // proceeds unauthenticated.
                Debug.WriteLine( ex.Message );
            }
        }

        /// <summary>
        /// Handles the PostAuthenticateRequest event of the Application
        /// control. By this point <c>FormsAuthenticationModule</c> has run;
        /// if it decrypted a legacy <c>FormsAuthenticationTicket</c> and set
        /// <c>Context.User</c> to a <c>FormsIdentity</c>, this hook upgrades
        /// the ticket to a new-format <see cref="Rock.Model.PersonSession"/>
        /// and reissues the <c>.ROCK</c> cookie in the new format.
        /// </summary>
        /// <remarks>
        /// New-format cookies are not handled here. They resolve lazily through
        /// the session factory installed in <c>Application_BeginRequest</c>,
        /// and <c>FormsAuthenticationModule</c> cannot decrypt them, so no
        /// <c>FormsIdentity</c> is set and the upgrade helper's
        /// <c>FormsIdentity</c> cast returns null and correctly skips them.
        ///
        /// Bridge code; sunsets alongside
        /// <c>PersonSessionService.UpgradeLegacyCookieForRequest</c>
        /// (currently targeted around Rock v23).
        /// </remarks>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Application_PostAuthenticateRequest( object sender, EventArgs e )
        {
            // The canonical lookup inside Rock.dll goes through
            // IRockRequestContextAccessor, but that interface is internal
            // and RockWeb's assembly name is generated at runtime so
            // [InternalsVisibleTo] is not viable. Reading the context
            // back out of HttpContext.Items (where AttachToCurrentRequest
            // also stashed it) is the agreed escape hatch for bridge
            // code in this file that sunsets alongside the legacy
            // cookie reader.
            var rockRequestContext = Context.Items[RockRequestContext.HttpContextItemsKey] as RockRequestContext;
            if ( rockRequestContext == null )
            {
                return;
            }

            try
            {
                /*
                    9/14/26 - DH

                    The RockContext is intentionally NOT disposed. The upgraded
                    session and its UserLogin.Person are stashed on the request
                    context below and must stay lazy-loadable for the rest of the
                    request. A non-WebForms consumer - e.g. the mobile / TV
                    GetLaunchPacket handler, which builds the MobilePerson from
                    the person's navigation properties - reads
                    RockRequestContext.CurrentPerson directly and never re-binds
                    the person on its own context, so disposing here threw an
                    ObjectDisposedException on the first navigation-property
                    access. This matches the BeginRequest identity factory, which
                    leaves its RockContext open for the same reason.

                    Reason: Keep the upgraded Person / UserLogin usable for the
                    whole request, including non-WebForms (mobile / TV) handlers.
                */
                var rockContext = RockApp.Current.CreateRockContext();

#pragma warning disable CS0618 // UpgradeLegacyCookieForRequest is intentionally obsolete from day one
                var upgradedSession = new PersonSessionService( rockContext ).UpgradeLegacyCookieForRequest( rockRequestContext );
#pragma warning restore CS0618

                if ( upgradedSession != null && upgradedSession.UserLogin != null )
                {
                    // Stash the upgraded session on the request context so
                    // downstream callers see the same instance for the rest of
                    // the request (matches the BeginRequest path's contract).
                    rockRequestContext.SetPersonSession( upgradedSession );

                    // LEGACY PLUGIN-COMPATIBILITY. This Context.User write is the same
                    // plugin-compat shim as the one in Application_PostMapRequestHandler
                    // (see the engineering note there); core reads identity from
                    // RockRequestContext, not the principal. Remove both in a future
                    // major version.
                    var identity = new System.Security.Principal.GenericIdentity( upgradedSession.UserLogin.UserName );
                    Context.User = new System.Security.Principal.GenericPrincipal( identity, null );

                    // Legacy upgrades are always backed by a UserLogin, so the
                    // current person is that user's person.
                    rockRequestContext.SetCurrentIdentity( upgradedSession.UserLogin.Person, upgradedSession.UserLogin );
                }
            }
            catch ( Exception ex )
            {
                // UpgradeLegacyCookieForRequest handles ticket-content
                // failures (impersonation tickets, unknown UserLogin) by
                // returning null, so anything that escapes here is an
                // infrastructure-level failure. Swallow it so a single bad
                // legacy cookie cannot 500 the whole request pipeline; the
                // request proceeds with whatever principal
                // FormsAuthenticationModule already set (i.e. legacy
                // behavior).
                Debug.WriteLine( ex.Message );
            }
        }

        /// <summary>
        /// Handles the Error event of the Application control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Application_Error( object sender, EventArgs e )
        {
            /*
                7/23/26 - CLAUDE

                This walks the whole inner-exception chain (rather than only
                inspecting the top-level exception) because the noise signatures
                below are frequently wrapped, e.g. the ViewState HttpException is
                surfaced as an HttpUnhandledException and the postback
                ArgumentException can be wrapped as well. Every signature checked
                here is highly specific, so matching anywhere in the chain does
                not risk ignoring a genuine application error.

                Reason: Ignore high-volume, zero-diagnostic-value bot exceptions by default.
            */
            bool IsIgnoredException( Exception ex )
            {
                while ( ex != null )
                {
                    var message = ex.Message ?? string.Empty;
                    var stackTrace = ex.StackTrace ?? string.Empty;

                    // Ignore errors from SignalR when writing a response.
                    if ( message.Contains( "The remote host closed the connection." ) && stackTrace.Contains( "Microsoft.AspNet.SignalR.Owin.ServerResponse.Write" ) )
                    {
                        return true;
                    }

                    // Ignore errors from the browser closing the connection before
                    // we have finished sending all the data.
                    if ( message.Contains( "The remote host closed the connection" ) && stackTrace.Contains( "System.Web.HttpResponse.Flush" ) )
                    {
                        return true;
                    }

                    // Ignore invalid ViewState, which is almost always caused by
                    // bots POSTing malformed __VIEWSTATE data to WebForms pages.
                    // The message is required in addition to the type so that a
                    // "Validation of viewstate MAC failed" ViewStateException is
                    // NOT swallowed here: that one signals a real web farm
                    // machineKey misconfiguration and should still be logged.
                    if ( ex is System.Web.UI.ViewStateException && message.Contains( "Invalid viewstate" ) )
                    {
                        return true;
                    }

                    // The HttpException that wraps a ViewState MAC or
                    // deserialization failure from the same bot traffic.
                    if ( message.Contains( "The state information is invalid for this page" ) )
                    {
                        return true;
                    }

                    // Ignore client-disconnect errors (Win32 0x800704CD = ERROR_NETNAME_DELETED):
                    // the remote host closed the connection while we were still writing the
                    // response. Benign and high-volume - a user navigating away or, most often,
                    // a media player / CDN abandoning a Range request mid-stream (e.g. the Bible
                    // audio "listen" endpoint served through BunnyCDN slicing). Keyed on the error
                    // code so it catches every write path (WebForms Flush, SignalR, streamed Web
                    // API content) regardless of which frame is on the stack. Placed low in the
                    // chain since it is a broad message-only match: the specific stack-frame checks
                    // above take precedence and this only runs when they do not match.
                    if ( message.Contains( "0x800704CD" ) )
                    {
                        return true;
                    }

                    // The ArgumentException raised when WebForms event validation
                    // rejects a postback, also overwhelmingly bot-driven.
                    if ( ex is ArgumentException && message.Contains( "Invalid postback or callback argument" ) )
                    {
                        return true;
                    }

                    ex = ex.InnerException;
                }

                return false;
            }

            /*
                12/1/26 - CLAUDE

                Bots and vulnerability scanners request /trace.axd. Rock turns
                tracing off in web.config, so the TraceHandler throws an
                HttpException for every one of these requests. This is matched
                on the stack trace, not the message, because the message can be
                localized.

                This is kept separate from IsIgnoredException because it must
                not get the 200 that other ignored noise gets. Churches run PCI
                and audit scanners against their sites, and those scanners can
                report a 200 on /trace.axd as "trace.axd is exposed". That is a
                false alarm, but it still costs the church time to dispute. A
                404 tells the scanner the same thing as any missing page.

                Reason: Stop logging trace.axd scanner hits, and answer them with a 404 instead of a 200.
            */
            bool IsDisabledTraceRequest( Exception ex )
            {
                while ( ex != null )
                {
                    // Scanner traffic against a feature Rock turns off.
                    var isTraceHandlerException = ex is HttpException
                        && ( ex.StackTrace ?? string.Empty ).Contains( "System.Web.Handlers.TraceHandler" );

                    if ( isTraceHandlerException )
                    {
                        return true;
                    }

                    ex = ex.InnerException;
                }

                return false;
            }

            try
            {
                // Save information before IIS redirects to Error.aspx on an unhandled 500 error (configured in Web.Config).
                HttpContext context = HttpContext.Current;
                if ( context != null )
                {
                    var ex = context.Server.GetLastError();
                    HttpException httpEx = ex as HttpException;

                    try
                    {
                        if ( httpEx != null )
                        {
                            int statusCode = httpEx.GetHttpCode();
                            if ( ( statusCode == 404 ) && !GlobalAttributesCache.Get().GetValue( "Log404AsException" ).AsBoolean() )
                            {
                                context.ClearError();
                                context.Response.StatusCode = 404;
                                return;
                            }
                        }

                        // Answer trace.axd scanner hits like any missing page.
                        if ( IsDisabledTraceRequest( ex ) )
                        {
                            context.ClearError();
                            context.Response.StatusCode = 404;
                            return;
                        }

                        // Evaluate the ignore list against the raw exception (not
                        // just HttpExceptions) so bot signatures such as the
                        // postback ArgumentException are covered as well.
                        if ( IsIgnoredException( ex ) )
                        {
                            context.ClearError();
                            context.Response.StatusCode = 200;
                            return;
                        }
                    }
                    catch
                    {
                        // Check again, but don't access the context.
                        if ( IsDisabledTraceRequest( ex ) || IsIgnoredException( ex ) )
                        {
                            return;
                        }
                    }

                    while ( ex is HttpUnhandledException && ex.InnerException != null )
                    {
                        ex = ex.InnerException;
                    }

                    // Check for EF error
                    if ( ex is System.Data.Entity.Core.EntityCommandExecutionException )
                    {
                        try
                        {
                            throw new RockStartupException( "An error occurred in Entity Framework when attempting to connect to your database. This could be caused by a missing 'MultipleActiveResultSets=true' parameter in your connection string settings.", ex );
                        }
                        catch ( Exception newEx )
                        {
                            ex = newEx;
                        }
                    }

                    /*
                        9/11/26 - NA

                        A malformed URL with invalid characters in the path (a stray "&",
                        an encoded quote, an injected script snippet, etc.) makes ASP.NET
                        request validation throw a 400 HttpException from
                        ValidateInputIfRequiredByConfig before the request reaches any
                        handler. This is overwhelmingly bot/scanner traffic and the
                        framework already rejects it, so - exactly like the
                        HttpRequestValidationException case (dangerous Form/QueryString
                        values) - we leave it unhandled (the request still fails with a
                        400) but skip the log and email noise. Matching the specific
                        message keeps this narrow: every other 400 still logs.

                        Reason: Suppress high-volume, zero-diagnostic-value "dangerous Request.Path" bot noise.
                    */
                    var isDangerousRequestPath = ex is HttpException dangerousPathEx
                        && dangerousPathEx.GetHttpCode() == 400
                        && ( dangerousPathEx.Message ?? string.Empty ).Contains( "potentially dangerous Request.Path" );

                    // Note that a throttled exception is still left unhandled, so
                    // the request fails visibly. Only the logging and the email
                    // notification are skipped.
                    if ( !( ex is HttpRequestValidationException ) && !isDangerousRequestPath && !ShouldThrottleException( ex ) )
                    {
                        LogAndSendNotification( ex );
                    }

                    object siteId = context.Items["Rock:SiteId"];
                    if ( context.Session != null )
                    {
                        if ( siteId != null )
                        {
                            context.Session["Rock:SiteId"] = context.Items["Rock:SiteId"];
                        }

                        context.Session["RockLastException"] = ex;
                    }
                    else
                    {
                        if ( siteId != null )
                        {
                            context.Cache["Rock:SiteId"] = context.Items["Rock:SiteId"];
                        }

                        context.Cache["RockLastException"] = ex;
                    }
                }
            }
            catch
            {
                // ignore exception
            }
        }

        /// <summary>
        /// Handles the End event of the Application control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Application_End( object sender, EventArgs e )
        {
            try
            {
                RockApplicationStartupHelper.RunApplicationShutdown();
            }
            catch
            {
                // Intentionally ignore exception
            }
        }

        #endregion

        #region Methods

        /*
            7/27/26 - CLAUDE

            Some exceptions are legitimate (they must not be swallowed by
            IsIgnoredException, and the request still needs to fail visibly) but
            arrive in volumes that make the Exception Log useless and add real
            database load. The motivating case was a single scraper replaying one
            ASP.NET_SessionId across dozens of concurrent requests, which produced
            thousands of identical session request-queue-limit rows.

            That exception identifies the request that got queued out, never the
            request that was holding the session lock, so the first occurrence
            carries all of the diagnostic value and every repeat carries none.
            Keeping one per window leaves the condition detectable (a slow page
            serializing a real user's session, a check-in kiosk, thread
            starvation, or abuse) without the flood.

            The window is deliberately global per signature rather than per
            session. A per-session key is unbounded when many distinct sessions
            are affected, which is exactly the botnet case this is meant to
            survive. The occurrence that does get logged still records the
            session cookie and client IP in its server variables.

            Reason: Cap high-volume, low-diagnostic-value exceptions without hiding them.
        */

        /// <summary>
        /// Determines whether an exception should be skipped because an equivalent
        /// exception was already logged within <see cref="ThrottledExceptionWindow"/>.
        /// </summary>
        /// <param name="ex">The exception that is about to be logged.</param>
        /// <returns><c>true</c> if this occurrence should not be logged; otherwise <c>false</c>.</returns>
        private static bool ShouldThrottleException( Exception ex )
        {
            var signature = GetThrottledExceptionSignature( ex );
            if ( signature == null )
            {
                return false;
            }

            try
            {
                var cacheKey = $"Rock:ThrottledException:{signature}";
                if ( RockCache.Get( cacheKey ) != null )
                {
                    return true;
                }

                /*
                    Two concurrent requests can both find the cache empty and both
                    log. That race is acceptable for a throttle, and is far cheaper
                    than a lock that would serialize every exception in the
                    application. The cached value is the time of the occurrence that
                    was allowed through, so the entry is meaningful if someone
                    inspects the cache.
                */
                RockCache.AddOrUpdate( cacheKey, null, RockDateTime.Now.ToString( "s" ), ThrottledExceptionWindow );
            }
            catch
            {
                // Intentionally ignored: if the cache is unavailable, fail open and
                // log the exception rather than risk losing it.
                return false;
            }

            return false;
        }

        /// <summary>
        /// Gets a stable key identifying the throttled signature that this exception
        /// matches. The inner exception chain is walked because these signatures are
        /// frequently wrapped.
        /// </summary>
        /// <param name="ex">The exception to inspect.</param>
        /// <returns>The signature key, or <c>null</c> when the exception should always be logged.</returns>
        private static string GetThrottledExceptionSignature( Exception ex )
        {
            while ( ex != null )
            {
                /*
                    Thrown by SessionStateModule while acquiring session state when
                    more than aspnet:RequestQueueLimitPerSession (default 50)
                    requests for one session id are queued on the exclusive session
                    lock. It never reaches a Rock page or handler, so there is no
                    block or route to correlate it with.
                */
                if ( ex is HttpException && ( ex.Message ?? string.Empty ).Contains( "The request queue limit of the session is exceeded" ) )
                {
                    return "SessionRequestQueueLimit";
                }

                ex = ex.InnerException;
            }

            return null;
        }

        private bool ServerVariablesContainFilterSettings( string filterSettings, Exception ex )
        {
            if ( !string.IsNullOrWhiteSpace( filterSettings ) )
            {
                // Get the current request's list of server variables
                var serverVarList = Context.Request.ServerVariables;

                string[] nameValues = filterSettings.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries );
                foreach ( string nameValue in nameValues )
                {
                    string[] nameAndValue = nameValue.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries );
                    {
                        if ( nameAndValue.Length == 2 )
                        {
                            switch ( nameAndValue[0].ToLower() )
                            {
                                case "type":
                                    {
                                        if ( ex.GetType().Name.ToLower().Contains( nameAndValue[1].ToLower() ) )
                                        {
                                            return true;
                                        }

                                        break;
                                    }

                                case "source":
                                    {
                                        if ( ex.Source.ToLower().Contains( nameAndValue[1].ToLower() ) )
                                        {
                                            return true;
                                        }

                                        break;
                                    }

                                case "message":
                                    {
                                        if ( ex.Message.ToLower().Contains( nameAndValue[1].ToLower() ) )
                                        {
                                            return true;
                                        }

                                        break;
                                    }

                                case "stacktrace":
                                    {
                                        if ( ex.StackTrace.ToLower().Contains( nameAndValue[1].ToLower() ) )
                                        {
                                            return true;
                                        }

                                        break;
                                    }

                                default:
                                    {
                                        var serverValue = serverVarList[nameAndValue[0]];
                                        if ( serverValue != null && serverValue.ToUpper().Contains( nameAndValue[1].ToUpper().Trim() ) )
                                        {
                                            return true;
                                        }

                                        break;
                                    }
                            }
                        }
                    }
                }
            }
            return false;
        }


        /// <summary>
        /// Sends the notification.
        /// </summary>
        /// <param name="ex">The ex.</param>
        private void LogAndSendNotification( Exception ex )
        {
            var isExpectedRedirectAbort = ex is ThreadAbortException
                && HttpContext.Current?.Items["Rock:ExpectedRedirectAbort"] as bool? == true;

            if ( isExpectedRedirectAbort )
            {
                // This is an expected exception that happens when Redirect()
                // is called as it immediately ends the request which causes
                // the thread to be aborted.
                return;
            }

            int? pageId = ( Context.Items["Rock:PageId"] ?? string.Empty ).ToString().AsIntegerOrNull();
            int? siteId = ( Context.Items["Rock:SiteId"] ?? string.Empty ).ToString().AsIntegerOrNull();

            PersonAlias personAlias = null;
            Person person = null;
            var globalAttributesCache = GlobalAttributesCache.Get();

            try
            {
                person = RockApp.Current.GetRequiredService<IRockRequestContextAccessor>().RockRequestContext?.CurrentPerson;
                personAlias = person?.PrimaryAlias;
            }
            catch
            {
                // ignore exception
            }

            try
            {
                string filterSettings = globalAttributesCache.GetValue( Rock.SystemKey.GlobalAttributeKey.EXCEPTION_LOG_FILTER );
                if ( !ServerVariablesContainFilterSettings( filterSettings, ex ) )
                {
                    ExceptionLogService.LogException( ex, Context, pageId, siteId, personAlias );
                }
            }
            catch
            {
                // ignore exception
            }

            try
            {
                bool sendNotification = true;

                string filterSettings = globalAttributesCache.GetValue( "EmailExceptionsFilter" );
                if ( !string.IsNullOrWhiteSpace( filterSettings ) )
                {
                    // Get the current request's list of server variables
                    var serverVarList = Context.Request.ServerVariables;

                    string[] nameValues = filterSettings.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries );
                    foreach ( string nameValue in nameValues )
                    {
                        string[] nameAndValue = nameValue.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries );
                        {
                            if ( nameAndValue.Length == 2 )
                            {
                                switch ( nameAndValue[0].ToLower() )
                                {
                                    case "type":
                                        {
                                            if ( ex.GetType().Name.ToLower().Contains( nameAndValue[1].ToLower() ) )
                                            {
                                                sendNotification = false;
                                            }

                                            break;
                                        }

                                    case "source":
                                        {
                                            if ( ex.Source.ToLower().Contains( nameAndValue[1].ToLower() ) )
                                            {
                                                sendNotification = false;
                                            }

                                            break;
                                        }

                                    case "message":
                                        {
                                            if ( ex.Message.ToLower().Contains( nameAndValue[1].ToLower() ) )
                                            {
                                                sendNotification = false;
                                            }

                                            break;
                                        }

                                    case "stacktrace":
                                        {
                                            if ( ex.StackTrace.ToLower().Contains( nameAndValue[1].ToLower() ) )
                                            {
                                                sendNotification = false;
                                            }

                                            break;
                                        }

                                    default:
                                        {
                                            var serverValue = serverVarList[nameAndValue[0]];
                                            if ( serverValue != null && serverValue.ToUpper().Contains( nameAndValue[1].ToUpper().Trim() ) )
                                            {
                                                sendNotification = false;
                                            }

                                            break;
                                        }
                                }
                            }
                        }

                        if ( !sendNotification )
                        {
                            break;
                        }
                    }
                }

                if ( !sendNotification )
                {
                    return;
                }

                // get email addresses to send to
                string emailAddressesList = globalAttributesCache.GetValue( "EmailExceptionsList" );
                if ( !string.IsNullOrWhiteSpace( emailAddressesList ) )
                {
                    string[] emailAddresses = emailAddressesList.Split( new[] { ',' }, StringSplitOptions.RemoveEmptyEntries );
                    if ( emailAddresses.Length > 0 )
                    {
                        string siteName = "Rock";
                        if ( siteId.HasValue )
                        {
                            var site = SiteCache.Get( siteId.Value );
                            if ( site != null )
                            {
                                siteName = site.Name;
                            }
                        }

                        var exceptionDetails = string.Format(
                            "An error occurred{0} on the {1} site on page: <br>{2}<p>{3}</p>",
                                person != null ? " for " + person.FullName : string.Empty,
                                siteName,
                                Context.Request.UrlProxySafe().OriginalString,
                                FormatException( ex, string.Empty ) );

                        // setup merge codes for email
                        var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( null );
                        mergeFields.Add( "ExceptionDetails", exceptionDetails );

                        try
                        {
                            mergeFields.Add( "Exception", ex );
                        }
                        catch
                        {
                            // ignore
                        }

                        mergeFields.Add( "Person", person );
                        var recipients = new List<RockEmailMessageRecipient>();
                        foreach ( string emailAddress in emailAddresses )
                        {
                            recipients.Add( RockEmailMessageRecipient.CreateAnonymous( emailAddress, mergeFields ) );
                        }

                        if ( recipients.Any() )
                        {
                            var message = new RockEmailMessage( Rock.SystemGuid.SystemCommunication.CONFIG_EXCEPTION_NOTIFICATION.AsGuid() );
                            message.SetRecipients( recipients );
                            message.Send();
                        }
                    }
                }
            }
            catch
            {
                // ignore exception
            }
        }

        /// Formats the exception.
        /// </summary>
        /// <param name="ex">The ex.</param>
        /// <param name="exLevel">The ex level.</param>
        /// <returns></returns>
        private string FormatException( Exception ex, string exLevel )
        {
            string message = string.Empty;

            message += "<h2>" + exLevel + ex.GetType().Name + " in " + ex.Source + "</h2>";
            message += "<p style=\"font-size: 10px; overflow: hidden;\"><strong>Message</strong><br>" + HttpUtility.HtmlEncode( ex.Message ) + "</div>";
            message += "<p style=\"font-size: 10px; overflow: hidden;\"><strong>Stack Trace</strong><br>" + HttpUtility.HtmlEncode( ex.StackTrace ).ConvertCrLfToHtmlBr() + "</p>";

            // check for inner exception
            if ( ex.InnerException != null )
            {
                message += FormatException( ex.InnerException, "-" + exLevel );
            }

            return message;
        }

        #endregion
    }
}
