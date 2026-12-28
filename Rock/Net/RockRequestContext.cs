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
using System.Collections.Specialized;
using System.Data.Entity;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

using Microsoft.Extensions.DependencyInjection;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Net;
using Rock.Enums.Security;
using Rock.Lava;
using Rock.Model;
using Rock.Utility;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Net
{
    /// <summary>
    /// Provides an abstraction from user-code and the incoming request. The user code (such as
    /// a block, page or API callback) does not need to interact directly with any low-level
    /// request objects. This allows for easier testing as well as adding new request types.
    /// </summary>
    public class RockRequestContext
    {
        #region Fields

        /// <summary>
        /// The key of the Lava internal field that holds the request context.
        /// Lava filters and commands read it with
        /// <see cref="ExtensionMethods.GetRockRequestContext(ILavaRenderContext)"/>.
        /// </summary>
        internal const string LavaInternalFieldKey = "RockRequestContext";

        /// <summary>
        /// The cache object for the site this request is related to. This
        /// may be <c>null</c> if no page is associated with this request.
        /// </summary>
        private SiteCache _siteCache;

        /// <summary>
        /// The cache object for the page this request is related to. This
        /// may be <c>null</c> if no page is associated with this request.
        /// </summary>
        private PageCache _pageCache;

        /// <summary>
        /// The person preference collections. This is used as a cache so that
        /// we return the same instance for the entire request.
        /// </summary>
        private readonly ConcurrentDictionary<string, PersonPreferenceCollection> _personPreferenceCollections = new ConcurrentDictionary<string, PersonPreferenceCollection>();

        /// <summary>
        /// Whether the cookie values for this request have already been URL decoded.
        /// </summary>
        private readonly bool _cookieValuesAreUrlDecoded;

        /// <summary>
        /// Backing dictionary for <see cref="PageParameters"/>. Holds query
        /// string values from construction time; route values are merged in
        /// lazily by the property getter.
        /// </summary>
        private IDictionary<string, string> _pageParameters;

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// The originating <see cref="HttpRequest"/> used to lazy-merge
        /// route values into <see cref="PageParameters"/> on first access.
        /// </summary>
        /// <remarks>
        /// Route values cannot be merged during
        /// <c>Application_BeginRequest</c> because ASP.NET's
        /// <c>UrlRoutingModule</c> resolves them later in the pipeline.
        /// Storing the request lets the property getter merge them the
        /// first time a caller reads <see cref="PageParameters"/> after
        /// routing has resolved.
        /// </remarks>
        private readonly HttpRequest _httpRequestForRouteValues;

        /// <summary>
        /// Whether route values from <see cref="_httpRequestForRouteValues"/>
        /// have been merged into <see cref="_pageParameters"/>. The merge
        /// only "sticks" when the route data has actually resolved (i.e.,
        /// has at least one value); a premature read sees the empty
        /// route data and leaves this flag <c>false</c> so the next read
        /// can try again.
        /// </summary>
        private bool _routeValuesMerged;
#endif

        /// <summary>
        /// The resolved browser-session identifier as a boxed <see cref="Guid"/>,
        /// or <c>null</c> until <see cref="SessionGuid"/> is first read or
        /// explicitly set. Boxed so it can be read and published as a single
        /// reference when several threads read it for the first time.
        /// </summary>
        private object _sessionGuid;

        /// <summary>
        /// Whether the browser-session identifier is persisted in the
        /// <see cref="Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID"/>
        /// cookie. Only contexts built from an actual web request read and
        /// write the cookie; empty contexts (jobs, tests) just mint a value.
        /// </summary>
        private bool _isSessionGuidCookieBacked;

        /// <summary>
        /// The cached visitor <see cref="PersonAlias"/> identifier, or <c>null</c>
        /// when it has not been loaded for the current identity. Cleared
        /// whenever the identity changes so the next read of
        /// <see cref="CurrentVisitorId"/> recalculates it. Held in one box so
        /// the value and whether it was loaded are always read together.
        /// </summary>
        private StrongBox<int?> _currentVisitorId;

        /// <summary>
        /// Whether the site this request is for has visitor tracking turned
        /// off. When set, <see cref="CurrentVisitorId"/> is always <c>null</c>.
        /// </summary>
        private bool _isVisitorTrackingDisabled;

        #endregion

        #region Properties

        /// <summary>
        /// Gets the response object associated with this request.
        /// </summary>
        /// <value>
        /// The response object associated with this request.
        /// </value>
        public virtual IRockResponseContext Response { get; private set; }

        #region Identity Backing State

        /*
            9/10/26 - CLAUDE

            CurrentPerson / CurrentUser / PersonSession resolve from ONE source so
            they can never disagree about who is signed in. Precedence:

              1. An explicit identity set via SetCurrentIdentity always wins for the
                 person / user (used where the identity is known but no PersonSession
                 is - e.g. the API-key / JWT auth paths).
              2. Otherwise the person / user DERIVE from the effective PersonSession
                 (PersonAlias.Person / UserLogin) - the session set via
                 SetPersonSession if one was set, else the lazily-resolved factory
                 session from SetPersonSessionFactory.

            This is the key invariant: CurrentPerson / CurrentUser derive from the
            same effective session that PersonSession returns, so setting the session
            alone (SetPersonSession) keeps all three consistent - a caller that hands
            over a new session (login, impersonation, restore) does NOT also have to
            call SetCurrentIdentity. The one requirement is that a session passed to
            SetPersonSession carry a loaded PersonAlias.Person / UserLogin; the factory
            eager-loads them (ResolveSessionForRequest), and freshly-created sessions
            populate them before handing off. The factory fallback is what lets OWIN
            requests (that never run the managed identity pipeline) resolve an identity
            on first read.

            Reason: Single, lazily-resolved source of truth for the current identity across every request type.
        */
        private Lazy<PersonSession> _personSessionFactory;
        private bool _isIdentityExplicit;
        private bool _isSessionExplicit;
        private Person _currentPerson;
        private UserLogin _currentUser;
        private PersonSession _personSession;

        /// <summary>
        /// Loads the identity of a background context on first read. Background
        /// contexts reload the identity by id instead of sharing entities that
        /// belong to the source request's <see cref="RockContext"/>. Everything
        /// is loaded together, once, so parallel readers never use the owned
        /// <see cref="RockContext"/> at the same time.
        /// </summary>
        private Lazy<BackgroundIdentity> _backgroundIdentity;

        /// <summary>
        /// Whether the explicit identity (<see cref="CurrentPerson"/> and
        /// <see cref="CurrentUser"/>) comes from <see cref="_backgroundIdentity"/>
        /// instead of <see cref="_currentPerson"/> and <see cref="_currentUser"/>.
        /// </summary>
        private bool _isBackgroundIdentityExplicit;

        #endregion Identity Backing State

        /// <summary>
        /// Gets the current user.
        /// </summary>
        /// <value>
        /// The current user.
        /// </value>
        public virtual UserLogin CurrentUser => _isIdentityExplicit ? ( _isBackgroundIdentityExplicit ? _backgroundIdentity.Value.UserLogin : _currentUser ) : PersonSession?.UserLogin;

        /// <summary>
        /// Gets the current person.
        /// </summary>
        /// <value>
        /// The current person.
        /// </value>
        /// <remarks>
        /// Resolves from the same effective source as <see cref="PersonSession"/>:
        /// an explicit identity set via <see cref="SetCurrentIdentity(Person, UserLogin)"/>
        /// wins; otherwise it derives from the effective <see cref="PersonSession"/>
        /// (the one set via <see cref="SetPersonSession(PersonSession)"/>, else the
        /// factory), walking <c>PersonSession.PersonAlias.Person</c>. Because it
        /// derives from the session rather than <c>CurrentUser?.Person</c>, it can
        /// represent a person with no backing <see cref="UserLogin"/> (e.g. an
        /// impersonation or user-token session). Callers that set a session via
        /// <see cref="SetPersonSession(PersonSession)"/> and expect this property to
        /// resolve MUST supply a session whose <c>PersonAlias.Person</c> is loaded
        /// (the factory eager-loads it; freshly-created sessions must populate it).
        /// </remarks>
        public virtual Person CurrentPerson => _isIdentityExplicit ? ( _isBackgroundIdentityExplicit ? _backgroundIdentity.Value.Person : _currentPerson ) : PersonSession?.PersonAlias?.Person;

        /// <summary>
        /// Gets the <see cref="PersonSession"/> resolved for the current
        /// request, or <c>null</c> when no valid session is present
        /// (anonymous requests, JWT and OIDC bearer tokens, server-side jobs).
        /// </summary>
        /// <remarks>
        /// <para>
        /// This property IS the per-request cache. A session set explicitly
        /// through <see cref="SetPersonSession(PersonSession)"/> (the legacy
        /// cookie upgrade in <c>Application_PostAuthenticateRequest</c>,
        /// sign-in, impersonation, API key requests) wins. Otherwise the
        /// session is resolved once, on first read, by the factory that
        /// <c>Application_BeginRequest</c> installs through
        /// <see cref="SetPersonSessionFactory(Func{PersonSession})"/>, and is
        /// held here for the rest of the request. Consumers MUST handle null;
        /// anonymous requests are legitimate.
        /// </para>
        /// </remarks>
        public virtual PersonSession PersonSession => _isSessionExplicit ? _personSession : _personSessionFactory?.Value;

        /// <summary>
        /// Gets the current visitor <see cref="PersonAlias"/> identifier. If
        /// a person is logged in then this value will be <c>null</c>.
        /// </summary>
        /// <value>The current visitor <see cref="PersonAlias"/> identifier.</value>
        /// <remarks>
        /// Loaded on first read because the identity is not known when the
        /// context is constructed. Reading this may resolve the current
        /// identity, and the value is recalculated after the identity changes.
        /// </remarks>
        internal virtual int? CurrentVisitorId
        {
            get
            {
                if ( _isVisitorTrackingDisabled )
                {
                    return null;
                }

                var currentVisitorId = _currentVisitorId;

                if ( currentVisitorId == null )
                {
                    currentVisitorId = new StrongBox<int?>( LoadCurrentVisitorId() );
                    _currentVisitorId = currentVisitorId;
                }

                return currentVisitorId.Value;
            }
        }

        /// <summary>
        /// Gets or sets the root URL path of this request, e.g. <c>https://www.rocksolidchurchdemo.com</c>.
        /// </summary>
        /// <remarks>
        /// May be empty if the request came from a non-web source.
        /// </remarks>
        /// <value>
        /// The root URL path.
        /// </value>
        public virtual string RootUrlPath { get; protected set; }

        /// <summary>
        /// Gets or sets the request URI that initiated this request.
        /// </summary>
        /// <remarks>
        /// May be null if the request came from a non-web source.
        /// </remarks>
        /// <value>The request URI that initiated this request.</value>
        public virtual Uri RequestUri { get; protected set; }

        /// <summary>
        /// Gets the client information related to the client sending the request.
        /// </summary>
        /// <value>
        /// The client information related to the client sending the request.
        /// </value>
        public virtual ClientInformation ClientInformation { get; protected set; }

        /// <summary>
        /// Gets what kind of operation this context describes. Code that needs
        /// the HTTP request or response should check this rather than assume
        /// that having a context means it is running in a web request.
        /// </summary>
        /// <value>The kind of operation this context describes.</value>
        [RockInternal( "21.0" )]
        public RequestContextKind Kind { get; internal set; }

        /// <summary>
        /// Gets a value indicating whether this context describes an HTTP
        /// request, with request data and a response available.
        /// </summary>
        /// <value><c>true</c> if this context describes an HTTP request; otherwise, <c>false</c>.</value>
        [RockInternal( "21.0" )]
        public bool IsWebRequest => Kind == RequestContextKind.WebRequest;

        /// <summary>
        /// Gets the page parameters: the union of query string values
        /// (captured at construction time) and resolved route segment
        /// values (merged in lazily on first read).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The lazy merge exists because this context is built during
        /// <c>Application_BeginRequest</c>, but ASP.NET routing does not
        /// resolve until <c>PostResolveRequestCache</c>. The first read
        /// after routing has resolved sees the populated route values
        /// and folds them in.
        /// </para>
        /// <para>
        /// <strong>Do not read this property before routing has resolved.</strong>
        /// A pre-routing read returns query-string-only values. The
        /// merge state self-heals on the next read (the empty
        /// pre-routing merge attempt is not cached), but a caller that
        /// keeps a reference to the dictionary returned by an early
        /// read will hold a partial view. In practice the earliest
        /// readers are the page handler and the REST handler, both of
        /// which run after routing.
        /// </para>
        /// </remarks>
        /// <value>The page parameters.</value>
        internal protected virtual IDictionary<string, string> PageParameters
        {
            get
            {
#if REVIEW_NETFRAMEWORK
                if ( !_routeValuesMerged && _httpRequestForRouteValues != null )
                {
                    var routeValues = _httpRequestForRouteValues.RequestContext?.RouteData?.Values;

                    if ( routeValues != null && routeValues.Count > 0 )
                    {
                        // Merge into a copy and swap it in, so a thread reading
                        // the current dictionary never sees it while it changes.
                        var mergedPageParameters = new Dictionary<string, string>( _pageParameters, StringComparer.InvariantCultureIgnoreCase );

                        foreach ( var kvp in routeValues )
                        {
                            if ( !IsPageParameterRouteKey( kvp.Key ) )
                            {
                                continue;
                            }

                            mergedPageParameters.AddOrReplace( kvp.Key, kvp.Value.ToStringSafe() );
                        }

                        _pageParameters = mergedPageParameters;
                        _routeValuesMerged = true;
                    }
                }
#endif

                return _pageParameters;
            }
            private set
            {
                _pageParameters = value;
            }
        }

        /// <summary>
        /// Determines whether a route-data key should surface as a page
        /// parameter. ASP.NET's routing frameworks (System.Web.Routing and
        /// System.Web.Http) stash internal bookkeeping in route data under keys
        /// prefixed <c>"MS_"</c> - for example <c>"MS_SubRoutes"</c>, whose
        /// value is an <c>IHttpRouteData[]</c>. Those are not page parameters
        /// and must never leak into a URL rebuilt from
        /// <see cref="PageParameters"/> (e.g. <c>GetCurrentPageUrl</c>). Rock
        /// page parameters are PascalCase and never carry this prefix.
        /// </summary>
        /// <param name="routeKey">The route-data key.</param>
        /// <returns><c>true</c> when the key is a real page parameter; <c>false</c> for a framework key.</returns>
        private static bool IsPageParameterRouteKey( string routeKey )
        {
            return routeKey != null
                && !routeKey.StartsWith( "MS_", StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// The context entities that came from the site cookie.
        /// </summary>
        private IDictionary<Type, Lazy<IEntity>> SiteContextEntities { get; set; }

        /// <summary>
        /// The context entities that came from the page cookie.
        /// </summary>
        private IDictionary<Type, Lazy<IEntity>> PageContextEntities { get; set; }

        /// <summary>
        /// The context entities that came from transient sources, such as query string.
        /// </summary>
        private IDictionary<Type, Lazy<IEntity>> TransientContextEntities { get; set; }

        /// <summary>
        /// Gets the personalization segment identifiers. Will be empty if this
        /// request is not associated with a site or the site does not have
        /// personalization enabled.
        /// </summary>
        /// <value>The personalization segment identifiers.</value>
        internal IEnumerable<int> PersonalizationSegmentIds { get; private set; } = Array.Empty<int>();

        /// <summary>
        /// Gets the personalization request filter identifiers. Will be empty if this
        /// request is not associated with a site or the site does not have
        /// personalization enabled.
        /// </summary>
        /// <value>The personalization request filter identifiers.</value>
        internal IEnumerable<int> PersonalizationRequestFilterIds { get; private set; } = Array.Empty<int>();

        /// <summary>
        /// Gets the query string from the request.
        /// </summary>
        /// <value>The query string from the request.</value>
        internal NameValueCollection QueryString { get; private set; }

        /// <summary>
        /// Gets the HTTP method from the request.
        /// </summary>
        /// <value>
        /// This will always be uppercase, such as <c>"GET"</c>. The value can also be <see langword="null"/>, so perform checks accordingly.
        /// </value>
        internal string HttpMethod { get; private set; }

        /// <summary>
        /// Gets the form from the request.
        /// </summary>
        /// <remarks>
        ///     Please do not make this <see langword="public"/> without discussion.
        ///     <para>
        ///         There are lots of loose ends to figure out before we do, such as,
        ///         contexts where form data in contexts where it can only be retrieved asynchronously.
        ///     </para>
        /// </remarks>
        internal NameValueCollection Form { get; private set; }

        /// <summary>
        /// Gets or sets the headers.
        /// </summary>
        /// <value>
        /// The headers.
        /// </value>
        private IDictionary<string, IEnumerable<string>> Headers { get; set; }

        /// <summary>
        /// Gets or sets the cookies that were found in the request.
        /// </summary>
        /// <value>The cookies that were found in the request.</value>
        private IDictionary<string, string> Cookies { get; set; }

        /// <summary>
        /// Gets the site context cookie name.
        /// </summary>
        internal static string SiteContextCookieName => "ROCK_CONTEXT_SITE";

        /// <summary>
        /// Gets the page context cookie name prefix.
        /// </summary>
        internal static string PageContextCookieNamePrefix = "ROCK_CONTEXT_PAGE_";

        /// <summary>
        /// Gets a value indicating whether a captcha valid has been validated
        /// for this request. This is currenly only valid when this request
        /// context is for a block action.
        /// </summary>
        /// <value><c>true</c> if a captcha has been validated; otherwise, <c>false</c>.</value>
        public bool IsCaptchaValid { get; internal set; }

        /// <summary>
        /// Gets the cache object for the page this request is related to. This
        /// may be <c>null</c> if no page is associated with this request.
        /// </summary>
        internal PageCache Page => _pageCache;

        /// <summary>
        /// Gets the <see cref="PageReference"/> that represents this page and
        /// how it was originally loaded, such as the route used.
        /// </summary>
        internal PageReference PageReference { get; private set; }

        /// <summary>
        /// <para>
        /// The unique identifier of the interaction related to the original
        /// page request. For block actions, this will be the interaction of
        /// the initial page load.
        /// </para>
        /// <para>
        /// This is a best effort value and may not match the actual value in
        /// all edge cases.
        /// </para>
        /// </summary>
        internal Guid RelatedInteractionGuid { get; set; } = Guid.NewGuid();

        /// <summary>
        /// The unique identifier of the (interaction) session related to this
        /// request - the browser-session identifier backed by the
        /// <see cref="Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID"/>
        /// cookie. Public so interaction-tracking code outside the Rock
        /// assembly (e.g. WebForms blocks) can read it directly instead of the
        /// former ASP.NET <c>Session["RockSessionId"]</c>; the setter stays
        /// internal (mutated only through <see cref="SetBrowserSessionId(Guid)"/>
        /// and <see cref="RegenerateBrowserSessionId"/>).
        /// </summary>
        /// <remarks>
        /// Resolved on first read so requests that never need it (static
        /// files, most API calls) do not get a cookie. The internal setter
        /// stores the value without writing the cookie, which is what block
        /// actions need when restoring the page's session identifier.
        /// </remarks>
        public Guid SessionGuid
        {
            get
            {
                if ( _sessionGuid is Guid sessionGuid )
                {
                    return sessionGuid;
                }

                return ResolveBrowserSessionId();
            }
            internal set
            {
                _sessionGuid = value;
            }
        }

        /// <summary>
        /// <para>
        /// Gets or sets the URL the client should navigate to once the current
        /// request completes. This is set by the PageRedirect Lava filter when
        /// it executes during a block action, because a server-side redirect of
        /// a block action response cannot navigate the browser.
        /// </para>
        /// <para>
        /// Blocks that resolve Lava templates inside a block action should check
        /// this value after rendering and, when set, return it to the client so
        /// the client can perform the navigation.
        /// </para>
        /// </summary>
        internal string RedirectUrl { get; set; }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes an empty instance of the <see cref="RockRequestContext"/> class.
        /// </summary>
        internal RockRequestContext()
            : this( new NullRockResponseContext() )
        {
        }

        /// <summary>
        /// Initializes an empty instance of the <see cref="RockRequestContext"/> class.
        /// </summary>
        /// <param name="response">The response object to use for this request.</param>
        internal RockRequestContext( IRockResponseContext response )
        {
            PageParameters = new Dictionary<string, string>( StringComparer.InvariantCultureIgnoreCase );
            SiteContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            PageContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            TransientContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            Headers = new Dictionary<string, IEnumerable<string>>( StringComparer.InvariantCultureIgnoreCase );
            Cookies = new Dictionary<string, string>();
            QueryString = new NameValueCollection( StringComparer.OrdinalIgnoreCase );
            RootUrlPath = string.Empty;
            HttpMethod = null;
            Form = new NameValueCollection( StringComparer.OrdinalIgnoreCase );
            Response = response;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Initializes a new instance of the <see cref="RockRequestContext" /> class.
        /// </summary>
        /// <param name="request">The request from an HttpContext load that we will initialize from.</param>
        /// <param name="response">The object that handles response updates.</param>
        /// <param name="currentUser">The currently logged in user.</param>
        internal RockRequestContext( HttpRequest request, IRockResponseContext response, UserLogin currentUser )
        {
            Response = response;

            _currentUser = currentUser;
            _currentPerson = currentUser?.Person;
            _isIdentityExplicit = currentUser != null;

            RequestUri = request.UrlProxySafe();
            RootUrlPath = GetRootUrlPath( RequestUri );

            HttpMethod = request.HttpMethod;

            /*
                10/27/26 - CLAUDE

                Form, QueryString and Cookies are copied from Request.Unvalidated.
                This constructor runs in Application_BeginRequest for every request
                (API calls, .ashx handlers, static files), and copying the validated
                collections would run ASP.NET request validation on all of them,
                rejecting requests that were never validated before this context
                was built centrally.

                .NET Core has no request validation for various reasons, so any
                cross-platform input check would have to be implemented by Rock at
                a later step anyway. Code that reads Request.Form or
                Request.QueryString directly is still validated as before, and
                RockPage validates every value before it processes a page.

                Reason: Building the request context must not trigger request validation.
            */
            var unvalidatedRequest = request.Unvalidated;

            Form = new NameValueCollection( unvalidatedRequest.Form );

            ClientInformation = new ClientInformation( request );

            // Setup the page parameters from the query string. Route
            // values are NOT merged here because this constructor runs
            // during Application_BeginRequest, before UrlRoutingModule
            // has resolved the route. The request is stashed below so
            // the PageParameters getter can lazy-merge route values on
            // the first read after routing has resolved.
            _httpRequestForRouteValues = request;
            QueryString = new NameValueCollection( unvalidatedRequest.QueryString );
            PageParameters = new Dictionary<string, string>( StringComparer.InvariantCultureIgnoreCase );
            foreach ( var key in QueryString.AllKeys.Where( k => !k.IsNullOrWhiteSpace() ) )
            {
                PageParameters.AddOrReplace( key, QueryString[key] );
            }

            // Setup the headers.
            Headers = request.Headers.AllKeys
                .Select( k => new KeyValuePair<string, IEnumerable<string>>( k, request.Headers.GetValues( k ) ) )
                .ToDictionary( kvp => kvp.Key, kvp => kvp.Value, StringComparer.InvariantCultureIgnoreCase );

            // Setup the cookies.
            Cookies = new Dictionary<string, string>();
            foreach ( var cookieName in unvalidatedRequest.Cookies.AllKeys )
            {
                var cookie = unvalidatedRequest.Cookies[cookieName];

                Cookies.AddOrReplace( cookie.Name, cookie.Value );
            }

            // Initialize any context entities found.
            SiteContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            PageContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            TransientContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            AddRequestContextEntities();

            _isSessionGuidCookieBacked = true;
            Kind = RequestContextKind.WebRequest;
        }
#endif

        /// <summary>
        /// Adds the site-wide context entities from the context cookie and
        /// headers. When they cannot be loaded the request continues with
        /// whatever was added before the failure.
        /// </summary>
        private void AddRequestContextEntities()
        {
            /*
                10/27/26 - CLAUDE

                The request constructors run in Application_BeginRequest for every
                request, where an exception fails the request before any handler or
                error page runs. Context entity headers look up the entity type in
                EntityTypeCache, which throws when the database is unavailable and
                the cache is cold. Context entities are optional, so the request
                continues without them.

                The exception is intentionally not written to the exception log: the
                likely cause is an unavailable database, which logging needs too.

                Reason: Context entities that cannot be loaded must not fail every request.
            */
            try
            {
                AddContextEntitiesFromCookie( false );
                AddContextEntitiesFromHeaders();
            }
            catch ( Exception ex )
            {
                System.Diagnostics.Debug.WriteLine( ex.Message );
            }
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Initializes a new instance of the <see cref="RockRequestContext"/>
        /// class from the specified HTTP context. The response context is
        /// built internally as an <see cref="HttpContextRockResponseContext"/>
        /// that writes through to <paramref name="context"/>'s response.
        /// </summary>
        /// <remarks>
        /// This is the entry-point intended for use from
        /// <c>Application_BeginRequest</c>, before any specific handler
        /// (page or REST controller) has been selected. The principal has
        /// not yet been resolved at that point; the resolved user is
        /// assigned later via <see cref="CurrentUser"/>.
        /// </remarks>
        /// <param name="context">The HTTP context the request originates from.</param>
        internal RockRequestContext( HttpContext context )
            : this( context.Request, new HttpContextRockResponseContext( context ), currentUser: null )
        {
        }
#endif

        /// <summary>
        /// Initializes a new instance of the <see cref="RockRequestContext" /> class.
        /// </summary>
        /// <param name="request">The request that we will initialize from.</param>
        /// <param name="response">The object that handles response updates.</param>
        /// <param name="currentUser">The currently logged in user.</param>
        internal RockRequestContext( IRequest request, IRockResponseContext response, UserLogin currentUser )
        {
            Response = response;

            _currentUser = currentUser;
            _currentPerson = currentUser?.Person;
            _isIdentityExplicit = currentUser != null;

            RequestUri = request.RequestUri != null ? request.UrlProxySafe() : null;
            RootUrlPath = GetRootUrlPath( RequestUri );

            HttpMethod = request.Method?.ToUpper();

            /*
                6/7/2024 - JMH

                Do not set the Form data for Rock real-time and Rest API requests.

                These types of requests either do not use form content
                (application/x-www-form-urlencoded or multipart/form-data)
                or we have not had to pass form data along in the RockRequestContext.
                Setting it at this point would require asynchronous reads of the request content.
                Since further architectural discussions are required around this,
                we have opted to set Form data to an empty collection for now.
              */
            Form = new NameValueCollection( StringComparer.OrdinalIgnoreCase );

            ClientInformation = new ClientInformation( request );

            // Setup the page parameters.
            QueryString = new NameValueCollection( request.QueryString );
            PageParameters = new Dictionary<string, string>( StringComparer.InvariantCultureIgnoreCase );
            foreach ( var key in request.QueryString.AllKeys.Where( k => !k.IsNullOrWhiteSpace() ) )
            {
                PageParameters.AddOrReplace( key, request.QueryString[key] );
            }

            foreach ( var kvp in request.RouteData )
            {
                if ( !IsPageParameterRouteKey( kvp.Key ) )
                {
                    continue;
                }

                PageParameters.AddOrReplace( kvp.Key, kvp.Value.ToStringSafe() );
            }

            // Setup the headers.
            Headers = request.Headers.AllKeys
                .Select( k => new KeyValuePair<string, IEnumerable<string>>( k, request.Headers.GetValues( k ) ) )
                .ToDictionary( kvp => kvp.Key, kvp => kvp.Value, StringComparer.InvariantCultureIgnoreCase );

            // Setup the cookies.
            Cookies = new Dictionary<string, string>();
            foreach ( var cookieName in request.Cookies.Keys )
            {
                Cookies.AddOrReplace( cookieName, request.Cookies[cookieName] );
            }

            _cookieValuesAreUrlDecoded = request.CookiesValuesAreUrlDecoded;

            // Initialize any context entities found.
            SiteContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            PageContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            TransientContextEntities = new Dictionary<Type, Lazy<IEntity>>();
            AddRequestContextEntities();

            _isSessionGuidCookieBacked = true;
            Kind = RequestContextKind.WebRequest;
        }

        #endregion

        #region Request Lifecycle

        /// <summary>
        /// The key under which the active <see cref="RockRequestContext"/>
        /// is stashed in <see cref="HttpContext.Items"/> by
        /// <see cref="AttachToCurrentRequest(HttpContext)"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The accessor (<see cref="IRockRequestContextAccessor"/>) is the
        /// canonical source within the <c>Rock</c> assembly; this key
        /// exists for late-pipeline scenarios (such as
        /// <c>Application_EndRequest</c>) where the AsyncLocal flow may
        /// have been lost, AND for legacy WebForms call sites in
        /// <c>RockWeb</c> that cannot see the internal accessor type
        /// (RockWeb's assembly name is generated at runtime, so
        /// <c>[InternalsVisibleTo]</c> is not viable). The "no
        /// internal-type access from RockWeb" preference is relaxed for
        /// bridge code in <c>Global.asax.cs</c> that sunsets alongside
        /// the legacy cookie reader.
        /// </para>
        /// </remarks>
        [RockInternal( "21.0", true )]
        public const string HttpContextItemsKey = "Rock.Net.RockRequestContext";

        /// <summary>
        /// The key under which the request's accessor holder is stashed in
        /// <see cref="HttpContext.Items"/> by <see cref="AttachToCurrentRequest(HttpContext)"/>.
        /// </summary>
        private const string HttpContextItemsHolderKey = "Rock.Net.RockRequestContext.Holder";

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Builds a new <see cref="RockRequestContext"/> for the supplied
        /// <see cref="HttpContext"/>, registers it on the
        /// <see cref="IRockRequestContextAccessor"/>, and stashes it on
        /// <see cref="HttpContext.Items"/> under
        /// <see cref="HttpContextItemsKey"/>.
        /// </summary>
        /// <remarks>
        /// Intended to be called once per request from
        /// <c>Application_BeginRequest</c>. Downstream handlers (such as
        /// <see cref="Rock.Web.UI.RockPage"/> or the REST
        /// <c>ServiceScopeHandler</c>) read the context back from the
        /// accessor rather than creating their own.
        /// </remarks>
        /// <param name="context">The HTTP context the request originates from.</param>
        /// <returns>The newly created request context.</returns>
        [RockInternal( "21.0", true )]
        public static RockRequestContext AttachToCurrentRequest( HttpContext context )
        {
            var requestContext = new RockRequestContext( context );

            var accessor = RockApp.Current.GetRequiredService<IRockRequestContextAccessor>();
            if ( accessor is RockRequestContextAccessor internalAccessor )
            {
                /*
                    10/27/26 - CLAUDE

                    The accessor holder is kept with the request so that every
                    pipeline step re-seats the same holder (see
                    ReseatCurrentRequestFromItems) and EndRequest clears that one
                    holder. Before, each re-seat created a new holder and
                    EndRequest only cleared the one visible to it, so background
                    work started in some steps kept the context after the request
                    ended and work started in others did not.

                    Reason: One accessor registration per request, cleared for every flow when the request ends.
                */
                context.Items[HttpContextItemsHolderKey] = internalAccessor.AttachRequest( requestContext );
            }

            context.Items[HttpContextItemsKey] = requestContext;

            return requestContext;
        }

        /// <summary>
        /// Clears the request context from the
        /// <see cref="IRockRequestContextAccessor"/> and removes it from
        /// <see cref="HttpContext.Items"/>. Should be called from
        /// <c>Application_EndRequest</c> as the counterpart to
        /// <see cref="AttachToCurrentRequest(HttpContext)"/>.
        /// </summary>
        /// <remarks>
        /// The context is cleared for every execution flow that captured it,
        /// including background work started during the request, the same
        /// way ASP.NET Core clears <c>HttpContext</c> when a request completes.
        /// </remarks>
        /// <param name="context">The HTTP context whose request is ending.</param>
        [RockInternal( "21.0", true )]
        public static void DetachFromCurrentRequest( HttpContext context )
        {
            var holder = context?.Items?[HttpContextItemsHolderKey] as RockRequestContextAccessor.RockRequestContextHolder;

            var accessor = RockApp.Current.GetRequiredService<IRockRequestContextAccessor>();
            if ( accessor is RockRequestContextAccessor internalAccessor )
            {
                internalAccessor.DetachRequest( holder );
            }

            context?.Items?.Remove( HttpContextItemsHolderKey );
            context?.Items?.Remove( HttpContextItemsKey );
        }

        /// <summary>
        /// Re-seats the AsyncLocal-backed <see cref="IRockRequestContextAccessor"/>
        /// from the context stashed on <see cref="HttpContext.Items"/> by
        /// <see cref="AttachToCurrentRequest(HttpContext)"/> when the AsyncLocal
        /// value has been lost crossing a pipeline-step boundary. Re-seats the
        /// request's own holder rather than a new one, so detaching at the end
        /// of the request clears it for work started in any step. No-op when no
        /// context was attached for this request or the AsyncLocal already holds it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Intended to be called at the start of each pipeline step (via
        /// <c>HttpApplication.OnExecuteRequestStep</c>) by the WebForms host module.
        /// An AsyncLocal written in <c>Application_BeginRequest</c> does not reliably
        /// flow to later pipeline steps once the request crosses an async boundary
        /// (an awaited continuation, or a thread-agile hand-off under load); the
        /// framework restores the ExecutionContext captured before BeginRequest ran
        /// and the value is gone. Re-seating from the reliable
        /// <see cref="HttpContext.Items"/> store restores it for the step and
        /// everything it flows into.
        /// </para>
        /// <para>
        /// This lives here, rather than in the host, because the accessor's setter is
        /// exposed only on the internal <see cref="RockRequestContextAccessor"/>, not
        /// on the public <see cref="IRockRequestContextAccessor"/> interface.
        /// </para>
        /// </remarks>
        /// <param name="httpContext">The current HTTP context for the executing step.</param>
        internal static void ReseatCurrentRequestFromItems( System.Web.HttpContextBase httpContext )
        {
            if ( !( httpContext?.Items[HttpContextItemsHolderKey] is RockRequestContextAccessor.RockRequestContextHolder holder ) )
            {
                return;
            }

            var accessor = RockApp.Current?.GetService<IRockRequestContextAccessor>();
            if ( accessor is RockRequestContextAccessor internalAccessor )
            {
                internalAccessor.ReattachRequest( holder );
            }
        }
#endif

        /// <summary>
        /// Sets the resolved identity (<see cref="CurrentPerson"/> and
        /// <see cref="CurrentUser"/>) for this request. Both are set together
        /// so they cannot drift out of sync.
        /// </summary>
        /// <remarks>
        /// The two values are supplied independently because the current
        /// person is not always the current user's person: an impersonation or
        /// user-token session has a current person but no backing
        /// <see cref="UserLogin"/>, while a session-less bearer request (JWT)
        /// has a current user whose person is the current person. Callers pass
        /// the authoritative person for their authentication path.
        ///
        /// Exists as a method (rather than property setters) so callers outside
        /// the <c>Rock</c> assembly can set the identity once their
        /// authentication path has resolved it: <c>RockWeb</c>'s legacy cookie
        /// upgrade in <c>Application_PostAuthenticateRequest</c> and its upload
        /// handlers, which cannot be granted <c>InternalsVisibleTo</c> because
        /// the assembly name is generated at runtime, and the REST
        /// <c>AuthenticateAttribute</c>. Cookie requests do not call this; their
        /// identity derives from <see cref="PersonSession"/>.
        /// </remarks>
        /// <param name="currentPerson">The resolved <see cref="Person"/>, or <c>null</c> for an anonymous request.</param>
        /// <param name="currentUser">The resolved <see cref="UserLogin"/>, or <c>null</c> when the person has no backing user login (impersonation / user-token) or the request is anonymous.</param>
        [RockInternal( "21.0", true )]
        public void SetCurrentIdentity( Person currentPerson, UserLogin currentUser )
        {
            _currentPerson = currentPerson;
            _currentUser = currentUser;
            _isBackgroundIdentityExplicit = false;
            _isIdentityExplicit = true;
            _currentVisitorId = null;
        }

        /// <summary>
        /// Sets the resolved <see cref="PersonSession"/> for this request.
        /// </summary>
        /// <remarks>
        /// Exists for the same cross-assembly reason as
        /// <see cref="SetCurrentIdentity(Person, UserLogin)"/>: <c>RockWeb</c>'s
        /// <c>Application_PostAuthenticateRequest</c> hook writes the session
        /// produced by the legacy cookie upgrade onto the active context, and
        /// the internal setter is not reachable from <c>RockWeb</c>'s
        /// runtime-generated assembly. An explicitly set session takes
        /// precedence over the lazy factory installed in
        /// <c>Application_BeginRequest</c>.
        /// </remarks>
        /// <param name="personSession">The resolved <see cref="PersonSession"/>, or <c>null</c> for an anonymous request.</param>
        [RockInternal( "21.0", true )]
        public void SetPersonSession( PersonSession personSession )
        {
            _personSession = personSession;
            _isSessionExplicit = true;
            _currentVisitorId = null;
        }

        /// <summary>
        /// Installs a lazily-invoked resolver for the current
        /// <see cref="PersonSession"/>. When neither <see cref="SetCurrentIdentity(Person, UserLogin)"/>
        /// nor <see cref="SetPersonSession(PersonSession)"/> has been called, the
        /// <see cref="PersonSession"/> property (and the <see cref="CurrentPerson"/> /
        /// <see cref="CurrentUser"/> derived from it) resolve from
        /// <paramref name="sessionFactory"/> on first access, once, and the result is
        /// cached for the life of the context. An explicit set always wins over the
        /// factory.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Intended to be installed once at request entry (<c>Application_BeginRequest</c>),
        /// which runs for every request - managed and OWIN-terminated alike. Because it
        /// resolves on first read rather than eagerly, requests that never read the
        /// current identity (static assets) pay nothing, and OWIN endpoints that never
        /// run the managed identity pipeline still resolve an identity when they ask
        /// for it.
        /// </para>
        /// <para>
        /// The factory may have side effects that belong to resolving the session, such
        /// as reissuing the cookie or marking a rejected session inactive, since it runs
        /// at most once per request. It MUST NOT read back <see cref="PersonSession"/> /
        /// <see cref="CurrentPerson"/> / <see cref="CurrentUser"/> (that would re-enter
        /// the <see cref="System.Lazy{T}"/> and throw). It also MUST NOT throw: a throwing factory is cached by
        /// <see cref="System.Lazy{T}"/> and would fault every subsequent identity read
        /// for the request, so resolve failures must be swallowed to <c>null</c>, the
        /// same way the managed pipeline already treats a bad cookie.
        /// </para>
        /// </remarks>
        /// <param name="sessionFactory">The resolver that returns the current <see cref="PersonSession"/>, or <c>null</c> for an anonymous request.</param>
        [RockInternal( "21.0", true )]
        public void SetPersonSessionFactory( Func<PersonSession> sessionFactory )
        {
            _personSessionFactory = sessionFactory == null
                ? null
                : new Lazy<PersonSession>( sessionFactory, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication );
            _currentVisitorId = null;
        }

        /// <summary>
        /// Resolves the browser-session identifier (<see cref="SessionGuid"/>)
        /// from the <see cref="Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID"/>
        /// cookie, minting and writing a fresh one when the request carries none.
        /// Called on the first read of <see cref="SessionGuid"/>.
        /// </summary>
        /// <remarks>
        /// This replaces the former ASP.NET <c>Session["RockSessionId"]</c>
        /// backing. ASP.NET Session state is not available in
        /// <c>Application_BeginRequest</c> (it loads at <c>AcquireRequestState</c>),
        /// which is where the request context is now built, so the value has to
        /// live in a plain cookie that is present on every request from the
        /// start of the pipeline - including OWIN and block-action requests,
        /// which never touch ASP.NET Session at all.
        /// </remarks>
        /// <returns>The browser-session identifier for this request.</returns>
        private Guid ResolveBrowserSessionId()
        {
            var existing = _isSessionGuidCookieBacked
                ? GetCookieValue( Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID ).AsGuidOrNull()
                : null;
            var candidate = existing ?? Guid.NewGuid();

            // Publish the id once. When another thread got there first, use
            // its value so every reader sees the same id and only one cookie
            // is written.
            var published = Interlocked.CompareExchange( ref _sessionGuid, candidate, null );

            if ( published != null )
            {
                return ( Guid ) published;
            }

            if ( _isSessionGuidCookieBacked && !existing.HasValue )
            {
                try
                {
                    WriteBrowserSessionIdCookie( candidate );
                }
                catch
                {
                    // Intentionally ignored: the first read can happen after the
                    // response headers were sent (e.g. an interaction logged at the
                    // end of a streamed file). The id is still valid for this
                    // request; the next request simply mints a new one.
                }
            }

            return candidate;
        }

        /// <summary>
        /// Mirrors the browser-session identifier into <see cref="Cookies"/>
        /// and writes the <see cref="Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID"/>
        /// cookie to the response.
        /// </summary>
        /// <param name="browserSessionId">The browser-session identifier to persist.</param>
        private void WriteBrowserSessionIdCookie( Guid browserSessionId )
        {
            var browserSessionIdValue = browserSessionId.ToString();

            Cookies.AddOrReplace( Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID, browserSessionIdValue );

            Response.AddCookie( new BrowserCookie
            {
                Name = Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID,
                Value = browserSessionIdValue,
                Path = "/",
                HttpOnly = true,
                IsEssential = true,
            } );
        }

        /// <summary>
        /// Replaces the browser-session identifier with a fresh
        /// <see cref="Guid"/> so the next interaction-tracking call creates a
        /// new <c>InteractionSession</c> row rather than adopting the previous
        /// one.
        /// </summary>
        /// <remarks>
        /// Called from auth-event handlers per the PersonSession spec's
        /// reset rules: logout, login-as-a-different-person, and admin
        /// impersonation start. Login-when-not-already-authenticated and
        /// legacy cookie upgrade deliberately do NOT regenerate; they keep the
        /// existing identifier so the SQL upsert's UPDATE path adopts the
        /// anonymous browser's pre-auth journey.
        /// </remarks>
        /// <returns>The newly generated <see cref="Guid"/>.</returns>
        [RockInternal( "21.0", true )]
        public Guid RegenerateBrowserSessionId()
        {
            var newSessionId = Guid.NewGuid();

            SetBrowserSessionId( newSessionId );

            return newSessionId;
        }

        /// <summary>
        /// Re-points the browser-session identifier at the supplied
        /// <paramref name="browserSessionId"/>. Used when ending an
        /// admin-impersonation session to restore the admin's pre-impersonation
        /// <c>InteractionSession</c> row.
        /// </summary>
        /// <remarks>
        /// Updates the in-memory <see cref="SessionGuid"/> so the remainder of
        /// this request observes the new identifier, mirrors it into the
        /// in-memory <see cref="Cookies"/> so any later
        /// <see cref="GetCookieValue(string)"/> read in this request agrees,
        /// and writes the <see cref="Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID"/>
        /// cookie so subsequent requests carry it. The cookie has no expiration
        /// (dies with the browser), matching the browser-session lifetime.
        /// </remarks>
        /// <param name="browserSessionId">The <see cref="Guid"/> to install as the current browser-session identifier.</param>
        [RockInternal( "21.0", true )]
        public void SetBrowserSessionId( Guid browserSessionId )
        {
            SessionGuid = browserSessionId;

            WriteBrowserSessionIdCookie( browserSessionId );
        }

        #endregion

        #region Background Work

        /// <summary>
        /// Creates a context for background work started on behalf of this
        /// context by <see cref="RunInBackground(Action)"/>. It must be called
        /// while this context is still active (for a web request, before the
        /// request ends).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The new context carries who and what the work is for: the current
        /// identity, <see cref="SessionGuid"/>, the interaction the work relates
        /// to, the visitor identifier, <see cref="ClientInformation"/> and
        /// <see cref="RootUrlPath"/>. It carries no request data (cookies,
        /// headers, query string, form, page parameters, page or context
        /// entities) and its <see cref="Response"/> discards everything, so the
        /// work cannot reach back into a request that may already have ended.
        /// </para>
        /// <para>
        /// The identity is reloaded by id on first read, with a
        /// <see cref="RockContext"/> owned by the new context, so entities from
        /// this request's <see cref="RockContext"/> are not used after it is
        /// disposed. <see cref="RunInBackground(Action)"/> disposes it when the
        /// work ends.
        /// </para>
        /// </remarks>
        /// <returns>A new context with <see cref="Kind"/> set to <see cref="RequestContextKind.Background"/>.</returns>
        private RockRequestContext CreateBackgroundContext()
        {
            // Read everything now, while this context is still active.
            var isIdentityExplicit = _isIdentityExplicit;
            var personId = isIdentityExplicit ? CurrentPerson?.Id : null;
            var userLoginId = isIdentityExplicit ? CurrentUser?.Id : null;

            // An explicit identity does not come from the session, so only copy
            // a session that is already resolved. Resolving it here would run
            // the full session resolution (such as reissuing the cookie) for a
            // request that never needed it.
            var isSessionResolved = _isSessionExplicit || _personSessionFactory?.IsValueCreated == true;
            var personSessionId = !isIdentityExplicit || isSessionResolved ? PersonSession?.Id : null;

            // Only copy a session id that is already known, so creating the
            // copy never writes a session cookie. Without one the background
            // context gets its own id that is not stored anywhere.
            var sessionGuid = _sessionGuid as Guid?
                ?? ( _isSessionGuidCookieBacked ? GetCookieValue( Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID ).AsGuidOrNull() : null );

            var backgroundIdentity = new Lazy<BackgroundIdentity>(
                () => LoadBackgroundIdentity( personSessionId, personId, userLoginId ),
                LazyThreadSafetyMode.ExecutionAndPublication );

            var backgroundContext = new RockRequestContext
            {
                Kind = RequestContextKind.Background,
                ClientInformation = ClientInformation,
                RootUrlPath = RootUrlPath,
                RelatedInteractionGuid = RelatedInteractionGuid,
                _backgroundIdentity = backgroundIdentity
            };

            if ( personSessionId.HasValue )
            {
                backgroundContext.SetPersonSessionFactory( () => backgroundIdentity.Value.PersonSession );
            }

            if ( isIdentityExplicit )
            {
                backgroundContext._isIdentityExplicit = true;
                backgroundContext._isBackgroundIdentityExplicit = true;
            }

            if ( sessionGuid.HasValue )
            {
                backgroundContext._sessionGuid = sessionGuid.Value;
            }

            // Set after the identity, since installing the identity clears
            // the cached visitor identifier.
            backgroundContext._currentVisitorId = new StrongBox<int?>( CurrentVisitorId );
            backgroundContext._isVisitorTrackingDisabled = _isVisitorTrackingDisabled;

            return backgroundContext;
        }

        /// <summary>
        /// Makes <paramref name="context"/> the current context for this
        /// execution flow until the returned object is disposed. Used by
        /// <see cref="RunInBackground(Action)"/> for a context from
        /// <see cref="CreateBackgroundContext"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The context is installed without clearing the context this flow
        /// inherited, so the request that started the work is not affected.
        /// Disposing clears it for every flow that captured it during the
        /// scope and restores the previous context.
        /// </para>
        /// <para>
        /// Dispose the scope on the same flow that began it, normally with a
        /// <c>using</c> block.
        /// </para>
        /// </remarks>
        /// <param name="context">The context to make current.</param>
        /// <returns>An object that ends the scope when disposed.</returns>
        private static IDisposable BeginScope( RockRequestContext context )
        {
            if ( context == null )
            {
                throw new ArgumentNullException( nameof( context ) );
            }

            var accessor = RockApp.Current.GetRequiredService<IRockRequestContextAccessor>();
            var accessorScope = ( accessor as RockRequestContextAccessor )?.BeginScope( context );

            return new BackgroundScope( accessorScope );
        }

        /// <summary>
        /// Runs <paramref name="work"/> on a background thread with a context
        /// created by <see cref="CreateBackgroundContext"/>, so that it keeps
        /// this context's identity, session and interaction after this request
        /// ends. Use <see cref="Task.Run(Action)"/> instead for system work that
        /// should not be attributed to the current person.
        /// </summary>
        /// <remarks>
        /// The work runs with a copy of this context that carries the current
        /// identity, <see cref="SessionGuid"/>, the interaction the work relates
        /// to, the visitor identifier, <see cref="ClientInformation"/> and
        /// <see cref="RootUrlPath"/>, with <see cref="Kind"/> set to
        /// <see cref="RequestContextKind.Background"/>. The copy has no request
        /// data (cookies, headers, query string, form, page parameters, page or
        /// context entities) and its <see cref="Response"/> discards everything.
        /// The copy is taken when this method is called, so later changes to
        /// this context do not reach the work.
        /// </remarks>
        /// <param name="work">The work to run.</param>
        /// <returns>A task that represents the work.</returns>
        [RockInternal( "21.0" )]
        public Task RunInBackground( Action work )
        {
            if ( work == null )
            {
                throw new ArgumentNullException( nameof( work ) );
            }

            var backgroundContext = CreateBackgroundContext();

            return Task.Run( () =>
            {
                try
                {
                    using ( BeginScope( backgroundContext ) )
                    {
                        work();
                    }
                }
                finally
                {
                    // The copy was created for this work only, so nothing
                    // else can still be using its identity.
                    backgroundContext.ReleaseBackgroundRockContext();
                }
            } );
        }

        /// <summary>
        /// Runs <paramref name="work"/> on a background thread with a context
        /// created by <see cref="CreateBackgroundContext"/>, so that it keeps
        /// this context's identity, session and interaction after this request
        /// ends. Use <see cref="Task.Run(Func{Task})"/> instead for system work
        /// that should not be attributed to the current person.
        /// </summary>
        /// <remarks>
        /// The work runs with a copy of this context that carries the current
        /// identity, <see cref="SessionGuid"/>, the interaction the work relates
        /// to, the visitor identifier, <see cref="ClientInformation"/> and
        /// <see cref="RootUrlPath"/>, with <see cref="Kind"/> set to
        /// <see cref="RequestContextKind.Background"/>. The copy has no request
        /// data (cookies, headers, query string, form, page parameters, page or
        /// context entities) and its <see cref="Response"/> discards everything.
        /// The copy is taken when this method is called, so later changes to
        /// this context do not reach the work.
        /// </remarks>
        /// <param name="work">The work to run.</param>
        /// <returns>A task that represents the work.</returns>
        [RockInternal( "21.0" )]
        public Task RunInBackground( Func<Task> work )
        {
            if ( work == null )
            {
                throw new ArgumentNullException( nameof( work ) );
            }

            var backgroundContext = CreateBackgroundContext();

            return Task.Run( async () =>
            {
                try
                {
                    using ( BeginScope( backgroundContext ) )
                    {
                        await work();
                    }
                }
                finally
                {
                    // The copy was created for this work only, so nothing
                    // else can still be using its identity.
                    backgroundContext.ReleaseBackgroundRockContext();
                }
            } );
        }

        /// <summary>
        /// Loads the identity for a background context with a new
        /// <see cref="RockContext"/> that the background context owns. The
        /// context is kept open for the background work so navigation
        /// properties on the loaded entities still work.
        /// </summary>
        /// <remarks>
        /// Runs inside a <see cref="Lazy{T}"/>, so it must not throw.
        /// </remarks>
        /// <param name="personSessionId">The identifier of the person session, or <c>null</c>.</param>
        /// <param name="personId">The identifier of the explicit person, or <c>null</c>.</param>
        /// <param name="userLoginId">The identifier of the explicit user login, or <c>null</c>.</param>
        /// <returns>The loaded identity. Anything that could not be loaded is <c>null</c>.</returns>
        private static BackgroundIdentity LoadBackgroundIdentity( int? personSessionId, int? personId, int? userLoginId )
        {
            var identity = new BackgroundIdentity();

            try
            {
                identity.RockContext = RockApp.Current.CreateRockContext();

                if ( personSessionId.HasValue )
                {
                    identity.PersonSession = new PersonSessionService( identity.RockContext )
                        .Queryable()
                        .Include( ps => ps.PersonAlias.Person )
                        .Include( ps => ps.UserLogin )
                        .FirstOrDefault( ps => ps.Id == personSessionId.Value );
                }

                if ( personId.HasValue )
                {
                    identity.Person = new PersonService( identity.RockContext ).Get( personId.Value );
                }

                if ( userLoginId.HasValue )
                {
                    identity.UserLogin = new UserLoginService( identity.RockContext ).Get( userLoginId.Value );
                }
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }

            return identity;
        }

        /// <summary>
        /// Disposes the <see cref="RockContext"/> used to load the background
        /// identity. Entities it already loaded stay available, but their
        /// navigation properties no longer load.
        /// </summary>
        private void ReleaseBackgroundRockContext()
        {
            if ( _backgroundIdentity?.IsValueCreated == true )
            {
                _backgroundIdentity.Value.RockContext?.Dispose();
            }
        }

        /// <summary>
        /// The identity loaded for a background context.
        /// </summary>
        private sealed class BackgroundIdentity
        {
            /// <summary>
            /// The <see cref="Rock.Data.RockContext"/> the identity was loaded with.
            /// </summary>
            public RockContext RockContext;

            /// <summary>
            /// The person session, or <c>null</c>.
            /// </summary>
            public PersonSession PersonSession;

            /// <summary>
            /// The explicit person, or <c>null</c>.
            /// </summary>
            public Person Person;

            /// <summary>
            /// The explicit user login, or <c>null</c>.
            /// </summary>
            public UserLogin UserLogin;
        }

        /// <summary>
        /// Ends a scope started by <see cref="BeginScope(RockRequestContext)"/>.
        /// </summary>
        private sealed class BackgroundScope : IDisposable
        {
            private readonly IDisposable _accessorScope;
            private bool _isDisposed;

            /// <summary>
            /// Initializes a new instance of the <see cref="BackgroundScope"/> class.
            /// </summary>
            /// <param name="accessorScope">The accessor registration to end, or <c>null</c> when the accessor is not Rock's.</param>
            public BackgroundScope( IDisposable accessorScope )
            {
                _accessorScope = accessorScope;
            }

            /// <inheritdoc/>
            public void Dispose()
            {
                if ( _isDisposed )
                {
                    return;
                }

                _isDisposed = true;
                _accessorScope?.Dispose();
            }
        }

        #endregion Background Work

        #region Methods

        /// <summary>
        /// Prepares the request for use with the specified page. This should
        /// be called for requests that are related to a specific page, for
        /// example block actions or loading of the main page HTML.
        /// </summary>
        /// <param name="page">The page being loaded.</param>
        /// <param name="pageReference">The reference that identifies how this page was originally loaded.</param>
        internal void PrepareRequestForPage( PageCache page, PageReference pageReference = null )
        {
            _pageCache = page ?? throw new ArgumentNullException( nameof( page ) );
            _siteCache = SiteCache.Get( page.SiteId );

            PageReference = pageReference
                ?? new PageReference( page.Id, 0, PageParameters as Dictionary<string, string>, QueryString );

            if ( _siteCache?.EnablePersonalization == true )
            {
                PersonalizationSegmentIds = LoadPersonalizationSegments();
                PersonalizationRequestFilterIds = LoadPersonalizationRequestFilters( _siteCache );
            }

            if ( _siteCache?.EnableVisitorTracking == false )
            {
                _isVisitorTrackingDisabled = true;
            }

            AddContextEntitiesForPage();
        }

        /// <summary>
        /// Gets the root URL path from the given URI. This is effectively just
        /// the scheme and hostname without any path or query string.
        /// </summary>
        /// <param name="uri">The URL to extract the root from.</param>
        /// <returns>A string that represents the root url path, such as <c>https://rock.rocksolidchurch.com</c>.</returns>
        private static string GetRootUrlPath( Uri uri )
        {
            if ( uri == null )
            {
                return string.Empty;
            }

            var url = $"{uri.Scheme}://{uri.Host}";

            if ( !uri.IsDefaultPort )
            {
                url += $":{uri.Port}";
            }

            return url;
        }

        /// <summary>
        /// Adds the context entities from a cookie.
        /// </summary>
        /// <param name="isPageSpecific">Whether to add page-specific context entities.</param>
        private void AddContextEntitiesFromCookie( bool isPageSpecific )
        {
            var cookieName = GetContextCookieName( isPageSpecific ? _pageCache : null );
            if ( cookieName.IsNullOrWhiteSpace() )
            {
                // Cookie name not defined.
                return;
            }

            var cookieValue = GetCookieValue( cookieName );
            if ( cookieValue.IsNullOrWhiteSpace() )
            {
                // Cookie not found or value not defined.
                return;
            }

            var contextItems = cookieValue.FromJsonOrNull<Dictionary<string, string>>();
            if ( contextItems?.Any( c => c.Value.IsNotNullOrWhiteSpace() ) != true )
            {
                // Cookie holds no context items.
                return;
            }

            foreach ( var encryptedItem in contextItems.Values )
            {
                if ( encryptedItem.IsNullOrWhiteSpace() )
                {
                    continue;
                }

                /*
                    12/1/2023 - JPH

                    This `RockRequestContext` class has multiple constructors, which can lead to different ways of retrieving
                    cookie values (https://stackoverflow.com/a/55077150).

                        1. If cookies were retrieved using the `System.Web` lib, we need to manually URL decode context entity cookie values.
                        2. If cookies were retrieved using the `System.Net` lib, the values will have already been decoded for us.

                    Reason: Context cookie compatibility between Web Forms and Obsidian.
                    https://github.com/SparkDevNetwork/Rock/issues/5634
                */

                var decodedItem = encryptedItem;
                if ( !_cookieValuesAreUrlDecoded )
                {
                    decodedItem = HttpUtility.UrlDecode( encryptedItem );
                }

                AddOrReplaceEncryptedContextEntity( decodedItem, isPageSpecific ? PageContextEntities : SiteContextEntities );
            }
        }

        /// <summary>
        /// Gets the name of the context cookie.
        /// </summary>
        /// <param name="specificPage">If not <c>null</c>, the cookie name will be specific to this page.</param>
        /// <returns>The name of the context cookie.</returns>
        internal string GetContextCookieName( PageCache specificPage )
        {
            return specificPage != null
                ? $"{PageContextCookieNamePrefix}{specificPage.Id}"
                : SiteContextCookieName;
        }

        /// <summary>
        /// Decrypts the value and adds or replaces the specified context entity.
        /// </summary>
        /// <param name="encryptedItem">The encrypted item containing the context entity to add or replace.</param>
        /// <param name="contextEntities">The dictionary of context entities to add the new value to.</param>
        private void AddOrReplaceEncryptedContextEntity( string encryptedItem, IDictionary<Type, Lazy<IEntity>> contextEntities )
        {
            try
            {
                var contextItem = Rock.Security.Encryption.DecryptString( encryptedItem );
                if ( contextItem.IsNullOrWhiteSpace() )
                {
                    return;
                }

                var parts = contextItem.Split( '|' );
                if ( parts.Length != 2 )
                {
                    return;
                }

                AddOrReplaceContextEntity( parts[0], parts[1], contextEntities );
            }
            catch
            {
                // Intentionally ignore exception in case encrypted value is corrupt.
            }
        }

        /// <summary>
        /// Adds or replaces a context entity for the specified entity type name and key.
        /// </summary>
        /// <param name="entityTypeName">The entity type name.</param>
        /// <param name="entityKey">The entity key. This may either be a Guid, integer Id or IdKey value.</param>
        /// <param name="contextEntities">The dictionary of context entities to add the new value to.</param>
        /// <param name="isIntegerIdentifierAllowed">If <c>false</c>, a plain integer Id will not be used to load the entity.</param>
        private void AddOrReplaceContextEntity( string entityTypeName, string entityKey, IDictionary<Type, Lazy<IEntity>> contextEntities, bool isIntegerIdentifierAllowed = true )
        {
            // If entity type name or entity key are not defined then skip.
            if ( entityTypeName.IsNullOrWhiteSpace() || entityKey.IsNullOrWhiteSpace() )
            {
                return;
            }

            // Determine the entity type in question.
            var type = EntityTypeCache.All()
                .Where( a => a.IsEntity )
                .FirstOrDefault( a =>
                    a.Name.Equals( entityTypeName, StringComparison.InvariantCultureIgnoreCase )
                    || a.FriendlyName.Equals( entityTypeName, StringComparison.InvariantCultureIgnoreCase )
                )
                ?.GetEntityType();

            // If we got an unknown type then skip.
            if ( type == null )
            {
                return;
            }

            AddOrReplaceContextEntity( type, entityKey, contextEntities, isIntegerIdentifierAllowed );
        }

        /// <summary>
        /// Adds or replaces a context entity for the specified entity type and key.
        /// </summary>
        /// <param name="type">The entity type.</param>
        /// <param name="entityKey">The entity key. This may either be a Guid, integer Id or IdKey value.</param>
        /// <param name="contextEntities">The dictionary of context entities to add the new value to.</param>
        /// <param name="isIntegerIdentifierAllowed">If <c>false</c>, a plain integer Id will not be used to load the entity.</param>
        private void AddOrReplaceContextEntity( Type type, string entityKey, IDictionary<Type, Lazy<IEntity>> contextEntities, bool isIntegerIdentifierAllowed = true )
        {
            // If entity type or entity key are not defined then skip.
            if ( type == null || entityKey.IsNullOrWhiteSpace() )
            {
                return;
            }

            // Lazy load the entity so we don't actually load if it is never accessed.
            contextEntities.AddOrReplace( type, new Lazy<IEntity>( () =>
            {
                IEntity entity = null;
                var keyParts = entityKey.Split( '>' );
                // Treat a missing site as having predictable Ids disabled.
                var allowIntegerIdentifier = isIntegerIdentifierAllowed && _siteCache?.DisablePredictableIds == false;

                if ( keyParts.Length == 2 )
                {
                    // Load from public key (ID>Guid).
                    entity = Reflection.GetIEntityForEntityTypeAndPublicKey( type, entityKey );
                }
                else if ( type == typeof( Person ) )
                {
                    // This is to maintain feature parity with RockPage.GetCurrentContext(), which
                    // eager-loads a large object graph for person context entities when loading
                    // via Id, Guid or IdKey.
                    // https://github.com/SparkDevNetwork/Rock/blob/59123107b3ce4d38331a22c8d869fc8aeb1611c7/Rock/Web/UI/RockPage.cs#L3054
                    var personService = new PersonService( RockApp.Current.CreateRockContext() );
                    var eagerQry = personService
                        .GetQueryableByKey( entityKey, allowIntegerIdentifier )
                        .Include( p => p.MaritalStatusValue )
                        .Include( p => p.ConnectionStatusValue )
                        .Include( p => p.RecordStatusValue )
                        .Include( p => p.RecordStatusReasonValue )
                        .Include( p => p.RecordTypeValue )
                        .Include( p => p.SuffixValue )
                        .Include( p => p.TitleValue )
                        .Include( p => p.GivingGroup )
                        .Include( p => p.Photo )
                        .Include( p => p.Aliases );

                    var personQueryOptions = new PersonService.PersonQueryOptions { IncludeDeceased = true };

                    entity = personService.AmendQueryable( eagerQry, personQueryOptions ).FirstOrDefault();
                }
                else if ( int.TryParse( entityKey, out var entityId ) )
                {
                    // Load from plain integer Id, but only if allowed. An integer
                    // key must not fall through to the IdKey lookup below, which
                    // would also accept it as an integer Id.
                    if ( allowIntegerIdentifier )
                    {
                        entity = Reflection.GetIEntityForEntityType( type, entityId );
                    }
                }
                else if ( Guid.TryParse( entityKey, out Guid entityGuid ) )
                {
                    // Load from Guid.
                    entity = Reflection.GetIEntityForEntityType( type, entityGuid );
                }
                else
                {
                    // Load from IdKey.
                    entity = Reflection.GetIEntityForEntityType( type, entityKey );
                }

                // Don't provide a context entity the current person isn't
                // allowed to view.
                if ( !IsContextEntityViewable( entity ) )
                {
                    return null;
                }

                if ( entity != null && entity is IHasAttributes attributedEntity )
                {
                    Helper.LoadAttributes( attributedEntity );
                }

                return entity;
            } ) );
        }

        /// <summary>
        /// Adds the context entities from headers.
        /// </summary>
        protected virtual void AddContextEntitiesFromHeaders()
        {
            foreach ( var kvp in Headers )
            {
                // Skip any header that isn't an entity context header.
                if ( !kvp.Key.StartsWith( "X-ENTITYCONTEXT-", StringComparison.InvariantCultureIgnoreCase ) )
                {
                    continue;
                }

                AddOrReplaceContextEntity( kvp.Key.Substring( 16 ), kvp.Value.FirstOrDefault(), TransientContextEntities, false );
            }
        }

        /// <summary>
        /// Adds the context entities for the current page.
        /// </summary>
        private void AddContextEntitiesForPage()
        {
            // The order in which objects are added to the ContextEntities collection is important. Since we're
            // using AddOrReplace, the last object of any given type will be the context object that ends up in
            // the collection. Sitewide cookie and header context objects may have already been added within this
            // class's constructors, above. Any page-specific cookie objects will override sitewide objects that
            // have already been added.
            AddContextEntitiesFromCookie( true );

            // Page parameters are checked next, but will only override context objects that have already
            // been set by cookie or header contexts; new context objects will not be added by the presence
            // of a page parameter alone.
            foreach ( var entityType in GetContextEntityTypes() )
            {
                // Look for Id first, this can be either integer, guid or IdKey.
                var entityTypeName = entityType.Name;
                var entityKey = GetPageParameter( $"{entityTypeName}Id" );
                if ( entityKey.IsNotNullOrWhiteSpace() )
                {
                    AddOrReplaceContextEntity( entityTypeName, entityKey, TransientContextEntities );
                }

                // If Guid is present, it will override Id.
                Guid? entityGuid = GetPageParameter( $"{entityTypeName}Guid" ).AsGuidOrNull();
                if ( entityGuid.HasValue )
                {
                    AddOrReplaceContextEntity( entityTypeName, entityGuid.Value.ToString(), TransientContextEntities );
                }
            }

            // Next, check for page contexts that were explicitly set in Page Properties. These will
            // override any values that were already set by cookies, headers or page parameters.
            foreach ( var pageContext in _pageCache.PageContexts )
            {
                var entityKey = GetPageParameter( pageContext.Value );
                if ( entityKey.IsNullOrWhiteSpace() )
                {
                    continue;
                }

                AddOrReplaceContextEntity( pageContext.Key, entityKey, TransientContextEntities );
            }

            // Finally, check for any encrypted context keys specified in the query string. These take
            // precedence over any previously-set context objects.
            var separator = new char[1] { ',' };
            foreach ( var param in GetPageParameter( "context" ).Split( separator, StringSplitOptions.RemoveEmptyEntries ) )
            {
                AddOrReplaceEncryptedContextEntity( param, TransientContextEntities );
            }
        }

        /// <summary>
        /// Sets the page parameters. This is used by things like block actions
        /// so they can update the request with the original page parameters
        /// rather than what is currently on the query string.
        /// </summary>
        /// <param name="parameters">The parameters to use for the page.</param>
        internal virtual void SetPageParameters( IDictionary<string, string> parameters )
        {
            PageParameters = new Dictionary<string, string>( parameters, StringComparer.InvariantCultureIgnoreCase );
        }

        /// <summary>
        /// Gets the page parameter value given it's name.
        /// </summary>
        /// <param name="name">The name of the page parameter to retrieve.</param>
        /// <returns>The text string representation of the page parameter or an empty string if no matching parameter was found.</returns>
        public virtual string GetPageParameter( string name )
        {
            // Match RockPage.PageParameter, which returns an empty string for a null name.
            if ( name == null )
            {
                return string.Empty;
            }

            if ( PageParameters.ContainsKey( name ) )
            {
                return PageParameters[name];
            }

            return string.Empty;
        }

        /// <summary>
        /// Returns a page parameter's value as an integer if possible; zero if not possible or not allowed.
        /// </summary>
        /// <param name="name">The name of the parameter.</param>
        /// <returns>0 if unable to parse a valid value; otherwise the parsed value as an integer</returns>
        public int PageParameterAsId( string name )
        {
            var allowIdParameters = !_pageCache?.Layout?.Site?.DisablePredictableIds ?? false;

            var entityParameterValue = GetPageParameter( name );

            // Parse out the Id if the parameter is an IdKey or take the Id
            // if the site allows predictable Ids.
            return
                entityParameterValue.IsDigitsOnly() && allowIdParameters ?
                entityParameterValue.ToIntSafe() :
                IdHasher.Instance.GetId( entityParameterValue ).ToIntSafe();
        }

        /// <summary>
        /// Gets the page parameters.
        /// </summary>
        /// <returns></returns>
        public virtual IDictionary<string, string> GetPageParameters()
        {
            return new Dictionary<string, string>( PageParameters, StringComparer.InvariantCultureIgnoreCase );
        }

        /// <summary>
        /// Determines whether the current person is allowed to use the entity
        /// as a context entity. This is shared by the code that reads context
        /// entities and the API that sets them so the two cannot drift apart.
        /// </summary>
        /// <param name="entity">The entity to be used as a context entity.</param>
        /// <returns><c>true</c> if the entity is not secured, the current person has View access, or the entity is a family member or business of the current person; otherwise <c>false</c>.</returns>
        internal bool IsContextEntityViewable( IEntity entity )
        {
            if ( !( entity is Rock.Security.ISecured securedEntity ) )
            {
                return true;
            }

            if ( securedEntity.IsAuthorized( Rock.Security.Authorization.VIEW, CurrentPerson ) )
            {
                return true;
            }

            // A person can always use their own family members and
            // businesses as context, even without View on the Person entity.
            return entity is Person contextPerson && IsFamilyMemberOrBusinessOfCurrentPerson( contextPerson );
        }

        /// <summary>
        /// Determines whether the specified person is a member of the current
        /// person's family or a business the current person is a Business Contact for.
        /// </summary>
        /// <param name="contextPerson">The person record from the context cookie.</param>
        /// <returns><c>true</c> if the person is in the current person's family or is one of their businesses; otherwise <c>false</c>.</returns>
        private bool IsFamilyMemberOrBusinessOfCurrentPerson( Person contextPerson )
        {
            if ( CurrentPerson == null || contextPerson == null )
            {
                return false;
            }

            using ( var rockContext = new RockContext() )
            {
                return new PersonService( rockContext ).IsFamilyMemberOrBusinessOf( CurrentPerson.Id, contextPerson.Id );
            }
        }

        /// <summary>
        /// Gets the entity object given it's type.
        /// </summary>
        /// <typeparam name="T">The IEntity type to retrieve.</typeparam>
        /// <returns>A reference to the IEntity object or null if none was found.</returns>
        public virtual T GetContextEntity<T>() where T : IEntity
        {
            return ( T ) GetContextEntity( typeof( T ) );
        }

        /// <summary>
        /// Gets the entity object given it's type.
        /// </summary>
        /// <returns>A reference to the IEntity object or null if none was found.</returns>
        public virtual IEntity GetContextEntity( Type entityType )
        {
            if ( TransientContextEntities.TryGetValue( entityType, out var lazyEntity ) )
            {
                return lazyEntity.Value;
            }
            else if ( PageContextEntities.TryGetValue( entityType, out lazyEntity ) )
            {
                return lazyEntity.Value;
            }
            else if ( SiteContextEntities.TryGetValue( entityType, out lazyEntity ) )
            {
                return lazyEntity.Value;
            }

            return default;
        }

        /// <summary>
        /// Gets the types of context entities that are currently set in this
        /// request.
        /// </summary>
        /// <returns>A list of <see cref="Type"/> objects that represent the known context entity types.</returns>
        internal virtual List<Type> GetContextEntityTypes()
        {
            var types = new List<Type>( SiteContextEntities.Keys );

            foreach ( var type in PageContextEntities.Keys )
            {
                if ( !types.Contains( type ) )
                {
                    types.Add( type );
                }
            }

            foreach ( var type in TransientContextEntities.Keys )
            {
                if ( !types.Contains( type ) )
                {
                    types.Add( type );
                }
            }

            return types;
        }

        /// <summary>
        /// Sets a context entity value as either a global or page-specific setting.
        /// </summary>
        /// <param name="entity">The entity to be set as context.</param>
        /// <param name="pageSpecific"><c>true</c> if the context should be set to the current page.</param>
        public void SetContextEntity( IEntity entity, bool pageSpecific = false )
        {
            SetContextEntity( entity, pageSpecific ? _pageCache : null );
        }

        /// <summary>
        /// Sets a context entity value as either a global or page-specific setting.
        /// </summary>
        /// <param name="entity">The entity to be set as context.</param>
        /// <param name="page">If not <c>null</c>, specifies the page to set the context for.</param>
        internal void SetContextEntity( IEntity entity, PageCache page )
        {
            if ( entity == null )
            {
                return;
            }

            var entityType = entity.GetType();

            if ( entityType.IsDynamicProxyType() )
            {
                entityType = entityType.BaseType;
            }

            try
            {
                var cookieName = GetContextCookieName( page );
                var contextItems = new Dictionary<string, string>();

                AddOrReplaceContextEntity( entityType, entity.Guid.ToString(), page != null ? PageContextEntities : SiteContextEntities );

                foreach ( var kvp in page != null ? PageContextEntities : SiteContextEntities )
                {
                    // This is null if the entity was deleted or the person can't
                    // view it. That must not prevent the others from being saved.
                    if ( kvp.Value.Value != null )
                    {
                        contextItems[kvp.Key.FullName] = kvp.Value.Value.ContextKey;
                    }
                }

                var cookie = new BrowserCookie
                {
                    Expires = RockDateTime.Now.AddYears( 1 ),
                    Name = cookieName,
                    Path = "/",
                    SameSite = Enums.Net.CookieSameSiteMode.Lax,
                    Value = contextItems.ToJson(),
                };

                Response?.AddCookie( cookie );
            }
            catch
            {
                // Intentionally ignore exception in case JSON [de]serialization fails.
            }
        }

        /// <summary>
        /// Removes the context entity value for the specified entity type.
        /// </summary>
        /// <param name="entityType">The type of the context entity to remove.</param>
        /// <param name="pageSpecific"><c>true</c> if the context should be removed from the current page.</param>
        public void RemoveContextEntity( Type entityType, bool pageSpecific = false )
        {
            RemoveContextEntity( entityType, pageSpecific ? _pageCache : null );
        }

        /// <summary>
        /// Removes the context entity value for the specified entity type.
        /// </summary>
        /// <param name="entityType">The type of the context entity to remove.</param>
        /// <param name="page">If not <c>null</c>, specifies the page to remove the context from.</param>
        internal void RemoveContextEntity( Type entityType, PageCache page )
        {
            if ( entityType == null )
            {
                return;
            }

            try
            {
                var cookieName = GetContextCookieName( page );
                var contextItems = new Dictionary<string, string>();

                if ( page != null )
                {
                    PageContextEntities.Remove( entityType );
                }
                else
                {
                    SiteContextEntities.Remove( entityType );
                }

                foreach ( var kvp in page != null ? PageContextEntities : SiteContextEntities )
                {
                    // This is null if the entity was deleted or the person can't
                    // view it. That must not prevent the others from being saved.
                    if ( kvp.Value.Value != null )
                    {
                        contextItems[kvp.Key.FullName] = kvp.Value.Value.ContextKey;
                    }
                }

                var cookie = new BrowserCookie
                {
                    Expires = RockDateTime.Now.AddYears( 1 ),
                    Name = cookieName,
                    Path = "/",
                    SameSite = Enums.Net.CookieSameSiteMode.Lax,
                    Value = contextItems.ToJson(),
                };

                Response?.AddCookie( cookie );
            }
            catch
            {
                // Intentionally ignore exception in case JSON [de]serialization fails.
            }
        }

        /// <summary>
        /// Gets the common merge fields to be used with a Lava merge process.
        /// </summary>
        /// <param name="currentPersonOverride">The current person override.</param>
        /// <param name="options">The options to use when initializing the merge fields.</param>
        /// <returns>A new dictionary of merge fields.</returns>
        public virtual Dictionary<string, object> GetCommonMergeFields( Person currentPersonOverride = null, CommonMergeFieldsOptions options = null )
        {
            var mergeFields = new Dictionary<string, object>();

            options = options ?? new CommonMergeFieldsOptions();

            if ( options.GetPageContext )
            {
                var contextObjects = new LazyDictionary<string, object>();

                foreach ( var contextEntityType in GetContextEntityTypes() )
                {
                    contextObjects.Add( contextEntityType.Name, () => GetContextEntity( contextEntityType ) );
                }

                // Use Count instead of Any() so we don't materialize the lazy
                // values in the dictionary.
                if ( contextObjects.Count > 0 )
                {
                    mergeFields.Add( "Context", contextObjects );
                }
            }

            if ( options.GetPageParameters )
            {
                mergeFields.Add( "PageParameter", PageParameters );
            }

            if ( options.GetOSFamily && ClientInformation.BrowserInfo != null )
            {
                mergeFields.Add( "OSFamily", ClientInformation.BrowserInfo.OSFamily.ToLower() );
            }

            if ( options.GetDeviceFamily && ClientInformation.BrowserInfo != null )
            {
                mergeFields.Add( "DeviceFamily", ClientInformation.BrowserInfo.DeviceFamily );
            }

            var person = currentPersonOverride ?? CurrentPerson;
            if ( options.GetCurrentPerson && person != null )
            {
                mergeFields.Add( "CurrentPerson", person );
            }

            if ( options.GetCampuses )
            {
                mergeFields.Add( "Campuses", CampusCache.All() );
            }

#if REVIEW_NETFRAMEWORK
            if ( Headers.ContainsKey( "X-Rock-DeviceData" ) )
            {
                mergeFields.Add( "Device", Headers["X-Rock-DeviceData"].FirstOrDefault().FromJsonOrNull<Common.Mobile.DeviceData>() );
            }
#endif

            mergeFields.Add( "Geolocation", ClientInformation?.Geolocation );
            mergeFields.Add( "ExperienceMode", Rock.Web.SystemSettings.GetValue( SystemKey.SystemSetting.TRAILBLAZER_MODE ).AsBoolean() ? "Trailblazer" : "Essentials" );
            mergeFields.AddRockRequestContext( this );

            return mergeFields;
        }

        /// <summary>
        /// Gets all header names from the request.
        /// </summary>
        /// <returns>A collection of strings.</returns>
        internal virtual IEnumerable<string> GetHeaderNames()
        {
            return Headers.Keys;
        }

        /// <summary>
        /// Gets the values associated with the specified header.
        /// </summary>
        /// <param name="header">The header.</param>
        /// <returns>An <see cref="IEnumerable{T}"/> of all string values associated with the requested header.</returns>
        public virtual IEnumerable<string> GetHeader( string header )
        {
            if ( !Headers.ContainsKey( header ) )
            {
                return new string[0];
            }

            return Headers[header];
        }

        /// <summary>
        /// Gets all cookie names from the request.
        /// </summary>
        /// <returns>A collection of strings.</returns>
        internal virtual IEnumerable<string> GetCookieNames()
        {
            return Cookies.Keys;
        }

        /// <summary>
        /// Gets the value fot the specified cookie name.
        /// </summary>
        /// <param name="cookieName">Name of the cookie.</param>
        /// <returns>A <see cref="string"/> that represents the cookie value or <c>null</c> if cookie was not found.</returns>
        internal virtual string GetCookieValue( string cookieName )
        {
            if ( Cookies.TryGetValue( cookieName, out var value ) )
            {
                return value;
            }

            return null;
        }

        /// <summary>
        /// Loads the matching personalization segment ids for
        /// the <see cref="CurrentPerson"/> or <see cref="CurrentVisitorId"/>.
        /// </summary>
        private IEnumerable<int> LoadPersonalizationSegments()
        {
            var personalizationPersonAliasId = CurrentVisitorId ?? CurrentPerson?.PrimaryAliasId;

            if ( !personalizationPersonAliasId.HasValue )
            {
                // no visitor or person logged in
                return Array.Empty<int>();
            }

            return GetPersonalizationSegmentIds( personalizationPersonAliasId.Value );
        }

        /// <summary>
        /// Gets the personalization segments for a person or visitor. They
        /// come from the request cookie when it is for the same person alias
        /// and is not stale, otherwise from the database.
        /// </summary>
        /// <param name="personAliasId">The person alias identifier.</param>
        /// <returns>The personalization segment identifiers.</returns>
        internal IEnumerable<int> GetPersonalizationSegmentIds( int personAliasId )
        {
            var cookieValueJson = GetCookieValue( Rock.Personalization.RequestCookieKey.ROCK_SEGMENT_FILTERS );
            Personalization.SegmentFilterCookieData segmentFilterCookieData = null;
            if ( cookieValueJson != null )
            {
                segmentFilterCookieData = Personalization.SegmentFilterCookieData.FromCookieValue( cookieValueJson, _cookieValuesAreUrlDecoded );
                bool isCookieDataValid = false;
                if ( segmentFilterCookieData != null )
                {
                    if ( segmentFilterCookieData.IsSamePersonAlias( personAliasId ) && segmentFilterCookieData.SegmentIdKeys != null )
                    {
                        isCookieDataValid = true;
                    }

                    if ( segmentFilterCookieData.IsStale( RockDateTime.Now ) )
                    {
                        isCookieDataValid = false;
                    }
                }

                if ( !isCookieDataValid )
                {
                    segmentFilterCookieData = null;
                }
            }

            if ( segmentFilterCookieData == null )
            {
                segmentFilterCookieData = new Personalization.SegmentFilterCookieData();
                segmentFilterCookieData.PersonAliasIdKey = IdHasher.Instance.GetHash( personAliasId );
                segmentFilterCookieData.LastUpdateDateTime = RockDateTime.Now;
                var segmentIdKeys = new PersonalizationSegmentService( RockApp.Current.CreateRockContext() ).GetPersonalizationSegmentIdKeysForPersonAliasId( personAliasId );
                segmentFilterCookieData.SegmentIdKeys = segmentIdKeys;
            }

            //AddOrUpdateCookie( new HttpCookie( Rock.Personalization.RequestCookieKey.ROCK_SEGMENT_FILTERS, segmentFilterCookieData.ToJson() ) );

            return segmentFilterCookieData.GetSegmentIds();
        }

        /// <summary>
        /// Stores the personalization segments for a person or visitor in the
        /// cookie, so that they apply to the rest of this request and to later
        /// requests until the cookie is stale.
        /// </summary>
        /// <param name="personAliasId">The person alias identifier.</param>
        /// <param name="segmentIds">The personalization segment identifiers.</param>
        internal void SetPersonalizationSegmentIds( int personAliasId, IEnumerable<int> segmentIds )
        {
            var segmentFilterCookieData = new Personalization.SegmentFilterCookieData
            {
                PersonAliasIdKey = IdHasher.Instance.GetHash( personAliasId ),
                LastUpdateDateTime = RockDateTime.Now,
                SegmentIdKeys = segmentIds.Select( id => IdHasher.Instance.GetHash( id ) ).ToArray()
            };

            var cookieName = Rock.Personalization.RequestCookieKey.ROCK_SEGMENT_FILTERS;
            var cookieValue = segmentFilterCookieData.ToCookieValue();

            // The new cookie value is URL encoded, but this request's cookies
            // may already be decoded.
            Cookies.AddOrReplace( cookieName, _cookieValuesAreUrlDecoded ? System.Net.WebUtility.UrlDecode( cookieValue ) : cookieValue );

            Response.AddCookie( new BrowserCookie
            {
                Name = cookieName,
                Value = cookieValue,
                Path = "/",
                HttpOnly = true
            } );
        }

        /// <summary>
        /// Gets the personalization request filters that match this request,
        /// even if it is not for a page on a site with personalization enabled.
        /// </summary>
        /// <returns>The personalization request filter identifiers.</returns>
        internal IEnumerable<int> GetMatchingPersonalizationRequestFilterIds()
        {
            // These were already matched when the request was prepared for the page.
            if ( _siteCache?.EnablePersonalization == true )
            {
                return PersonalizationRequestFilterIds;
            }

            return LoadPersonalizationRequestFilters( null );
        }

        /// <summary>
        /// Loads the matching personalization request filter ids for
        /// the current request.
        /// </summary>
        /// <param name="site">The site to match, or <c>null</c> to include the filters of every site.</param>
        private IEnumerable<int> LoadPersonalizationRequestFilters( SiteCache site )
        {
            var requestFilters = RequestFilterCache.All().Where( a => a.IsActive );
            var requestFilterIds = new List<int>();

            foreach ( var requestFilter in requestFilters )
            {
                try
                {
                    if ( requestFilter.RequestMeetsCriteria( this, site ) )
                    {
                        requestFilterIds.Add( requestFilter.Id );
                    }
                }
                catch ( Exception ex )
                {
                    ExceptionLogService.LogException( new Exception( $"Error processing personalization request filter: {requestFilter.Name ?? requestFilter.RequestFilterKey}.", ex ) );
                    throw;
                }
            }

            return requestFilterIds;
        }

        /// <summary>
        /// Loads the current visitor <see cref="PersonAlias"/> identifier.
        /// </summary>
        /// <remarks>
        /// This method does not do all the same logic that happens in RockPage
        /// for updating cookies, merging person records, etc. That needs to be
        /// handled some other way. Right now it is handled by RockPage slightly
        /// after this method is called.
        /// </remarks>
        private int? LoadCurrentVisitorId()
        {
            if ( CurrentPerson != null )
            {
                return null;
            }

            var visitorKeyCookie = GetCookieValue( Rock.Personalization.RequestCookieKey.ROCK_VISITOR_KEY );

            if ( visitorKeyCookie.IsNullOrWhiteSpace() )
            {
                return null;
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return new PersonAliasService( rockContext ).GetAnonymousVisitorAliasId( visitorKeyCookie );
            }
        }

        /// <summary>
        /// Resolves the rock URL to the absolute path it refers to on this site.
        /// </summary>
        /// <remarks>
        ///     <para>An input starting with "~~/" will return a theme URL like, "{SiteRoot}/Themes/{CurrentSiteTheme}/{input}" without the leading "~~".</para>
        ///     <para>An input starting with "~/" will return the site root like, {SiteRoot}/{input}" without the leading "~".</para>
        ///     <para>An input of "~~" will return a theme URL like "{SiteRoot}/Themes/{CurrentSiteTheme}" without a trailing slash.</para>
        ///     <para>An input of "~" will return the site root "{SiteRoot}/" with a trailing slash. </para>
        ///     <para>The path of a "~/" or "~~/" input is normalized: backslashes become slashes, repeated slashes collapse, and "." and ".." segments are resolved. The query string and fragment are not changed.</para>
        ///     <para>Leading and trailing whitespace is removed before the input is resolved. A <c>null</c> input returns <c>null</c>, and an empty or whitespace input returns an empty string.</para>
        ///     <para>A full URL with a scheme (like "https://"), or an input starting with "/" is returned without other changes.</para>
        ///     <para>Any other input (a relative path, a bare query string or fragment like "?a=1" or "#top", or a "~" or "~~" not followed by a separator) is not allowed.</para>
        /// </remarks>
        /// <param name="input">The input with prefix <c>"~~"</c> or <c>"~"</c>.</param>
        /// <returns>The resolved URL.</returns>
        /// <exception cref="ArgumentException"><paramref name="input"/> is a relative path, or goes above the application root.</exception>
        public string ResolveRockUrl( string input )
        {
            return RockApp.Current.ResolveRockUrl( input, _pageCache?.Layout?.Site?.Theme ?? "Rock" );
        }

        /// <summary>
        /// Gets the site cache for the current request.
        /// </summary>
        /// <remarks>This will return null if there is not a site/page associated with this request.</remarks>
        /// <returns>The site type of this request.</returns>
        public SiteType? GetSiteType()
        {
            return _siteCache?.SiteType;
        }

        /// <summary>
        /// Checks if the current site is of the specified type.
        /// </summary>
        /// <param name="siteType">The <see cref="SiteType"/> to check against.</param>
        /// <returns><c>true</c> if the type matches, <c>false</c> otherwise.</returns>
        public bool IsSiteType( SiteType siteType )
        {
            return GetSiteType() == siteType;
        }

        #endregion

        #region Authentication

        /// <summary>
        /// Returns whether the current request meets the supplied
        /// <see cref="AuthenticationRequirement"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Centralized so callers stop rolling bespoke recency checks
        /// against <see cref="UserLogin"/> flags. The policy:
        /// </para>
        /// <list type="bullet">
        /// <item><see cref="AuthenticationRequirement.Elevated"/> is satisfied by an <see cref="AuthenticationStrength.Elevated"/> OR <see cref="AuthenticationStrength.MultiFactor"/> session.</item>
        /// <item><see cref="AuthenticationRequirement.MultiFactor"/> is satisfied only by a <see cref="AuthenticationStrength.MultiFactor"/> session.</item>
        /// </list>
        /// <para>
        /// Both requirements return <c>false</c> for a null or inactive
        /// <see cref="PersonSession"/>.
        /// </para>
        /// </remarks>
        /// <param name="requirement">The requirement to check against.</param>
        /// <returns><c>true</c> if the current session meets <paramref name="requirement"/>; otherwise, <c>false</c>.</returns>
        public virtual bool MeetsRequirement( AuthenticationRequirement requirement )
        {
            var strength = PersonSession?.GetAuthenticationStrength() ?? AuthenticationStrength.NotAuthenticated;

            switch ( requirement )
            {
                case AuthenticationRequirement.Elevated:
                    return strength == AuthenticationStrength.Elevated
                        || strength == AuthenticationStrength.MultiFactor;

                case AuthenticationRequirement.MultiFactor:
                    return strength == AuthenticationStrength.MultiFactor;

                default:
                    return false;
            }
        }

        #endregion

        #region Person Preferences

        /// <summary>
        /// Gets the global person preferences. These are unique to the person
        /// but global across the entire system. Global preferences should be
        /// used with extreme caution and care.
        /// </summary>
        /// <returns>An instance of <see cref="PersonPreferenceCollection"/> that provides access to the preferences. This will never return <c>null</c>.</returns>
        public PersonPreferenceCollection GetGlobalPersonPreferences()
        {
            return _personPreferenceCollections.GetOrAdd( PersonPreferenceService.GetGlobalPreferencePrefix(), k =>
            {
                if ( CurrentVisitorId.HasValue )
                {
                    return PersonPreferenceCache.GetVisitorPreferenceCollection( CurrentVisitorId.Value );
                }
                else if ( CurrentPerson != null )
                {
                    return PersonPreferenceCache.GetPersonPreferenceCollection( CurrentPerson );
                }
                else
                {
                    return new PersonPreferenceCollection();
                }
            } );
        }

        /// <summary>
        /// Gets the person preferences scoped to the specified entity.
        /// </summary>
        /// <param name="scopedEntity">The entity to use when scoping the preferences for a particular use.</param>
        /// <returns>An instance of <see cref="PersonPreferenceCollection"/> that provides access to the preferences. This will never return <c>null</c>.</returns>
        public PersonPreferenceCollection GetScopedPersonPreferences( IEntity scopedEntity )
        {
            return _personPreferenceCollections.GetOrAdd( PersonPreferenceService.GetPreferencePrefix( scopedEntity ), k =>
            {
                if ( CurrentVisitorId.HasValue )
                {
                    return PersonPreferenceCache.GetVisitorPreferenceCollection( CurrentVisitorId.Value, scopedEntity );
                }
                else if ( CurrentPerson != null )
                {
                    return PersonPreferenceCache.GetPersonPreferenceCollection( CurrentPerson, scopedEntity );
                }
                else
                {
                    return new PersonPreferenceCollection();
                }
            } );
        }

        /// <summary>
        /// Gets the person preferences scoped to the specified entity.
        /// </summary>
        /// <param name="scopedEntity">The entity to use when scoping the preferences for a particular use.</param>
        /// <returns>An instance of <see cref="PersonPreferenceCollection"/> that provides access to the preferences. This will never return <c>null</c>.</returns>
        public PersonPreferenceCollection GetScopedPersonPreferences( IEntityCache scopedEntity )
        {
            return _personPreferenceCollections.GetOrAdd( PersonPreferenceService.GetPreferencePrefix( scopedEntity ), k =>
            {
                if ( CurrentVisitorId.HasValue )
                {
                    return PersonPreferenceCache.GetVisitorPreferenceCollection( CurrentVisitorId.Value, scopedEntity );
                }
                else if ( CurrentPerson != null )
                {
                    return PersonPreferenceCache.GetPersonPreferenceCollection( CurrentPerson, scopedEntity );
                }
                else
                {
                    return new PersonPreferenceCollection();
                }
            } );
        }

        #endregion
    }
}
