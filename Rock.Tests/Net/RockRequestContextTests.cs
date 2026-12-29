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
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Configuration;
using Rock.Enums.Net;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.Tests.Net;

/// <summary>
/// Plain unit tests for <see cref="RockRequestContext"/>. Currently
/// covers the <see cref="PersonSession"/>-aware authentication surface:
/// the <see cref="RockRequestContext.PersonSession"/> cache slot, the
/// <see cref="RockRequestContext.SetPersonSession(PersonSession)"/> writer,
/// and the <see cref="RockRequestContext.MeetsRequirement(AuthenticationRequirement)"/>
/// policy method.
/// </summary>
[TestClass]
public class RockRequestContextTests
{
    #region SetPersonSession / PersonSession

    /// <summary>
    /// A fresh request context exposes no <see cref="PersonSession"/>.
    /// Anonymous requests are a legitimate state; consumers must handle
    /// null. The setter being callable is what the
    /// <c>Application_BeginRequest</c> shim depends on, so the default
    /// state and the round-trip have to be verifiable in isolation.
    /// </summary>
    [TestMethod]
    public void PersonSession_DefaultsToNull_OnFreshContext()
    {
        var context = new RockRequestContext();

        Assert.IsNull( context.PersonSession );
    }

    /// <summary>
    /// <see cref="RockRequestContext.SetPersonSession(PersonSession)"/>
    /// stashes the supplied session and the
    /// <see cref="RockRequestContext.PersonSession"/> property returns
    /// the same reference. This is the exact contract Global.asax relies
    /// on after <c>ResolveSessionForRequest</c> returns.
    /// </summary>
    [TestMethod]
    public void SetPersonSession_StashesSession_AndPersonSessionReturnsIt()
    {
        var context = new RockRequestContext();
        var session = new PersonSession { IsActive = true };

        context.SetPersonSession( session );

        Assert.AreSame( session, context.PersonSession );
    }

    /// <summary>
    /// Setting null clears any previously-stashed session. The
    /// PostAuthenticateRequest hook does not call this path today, but
    /// the setter must be symmetric so a future code path can clear the
    /// session (e.g. during logout) without reaching for reflection.
    /// </summary>
    [TestMethod]
    public void SetPersonSession_ClearsSession_WhenPassedNull()
    {
        var context = new RockRequestContext();
        context.SetPersonSession( new PersonSession { IsActive = true } );

        context.SetPersonSession( null );

        Assert.IsNull( context.PersonSession );
    }

    #endregion SetPersonSession / PersonSession

    #region MeetsRequirement

    /// <summary>
    /// With no <see cref="PersonSession"/> on the context (anonymous
    /// request), <see cref="AuthenticationRequirement.Elevated"/> is NOT
    /// satisfied. This is the most common "block requires step-up but
    /// user is anonymous" case.
    /// </summary>
    [TestMethod]
    public void MeetsRequirement_Elevated_IsFalse_ForNullPersonSession()
    {
        var context = new RockRequestContext();

        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.Elevated ) );
    }

    /// <summary>
    /// With no <see cref="PersonSession"/> on the context,
    /// <see cref="AuthenticationRequirement.MultiFactor"/> is NOT satisfied.
    /// </summary>
    [TestMethod]
    public void MeetsRequirement_MultiFactor_IsFalse_ForNullPersonSession()
    {
        var context = new RockRequestContext();

        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.MultiFactor ) );
    }

    /// <summary>
    /// An inactive session reports
    /// <see cref="AuthenticationStrength.NotAuthenticated"/> regardless of
    /// recency stamps; both requirements must return false.
    /// </summary>
    [TestMethod]
    public void MeetsRequirement_Elevated_IsFalse_ForInactiveSession()
    {
        var context = new RockRequestContext();
        context.SetPersonSession( new PersonSession
        {
            IsActive = false,
            LastStepUpAuthenticationDateTime = RockDateTime.Now,
            LastMultiFactorAuthenticationDateTime = RockDateTime.Now,
        } );

        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.Elevated ) );
        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.MultiFactor ) );
    }

    /// <summary>
    /// An active session with no recency stamps reports
    /// <see cref="AuthenticationStrength.Authenticated"/>; neither
    /// requirement is satisfied.
    /// </summary>
    [TestMethod]
    public void MeetsRequirement_IsFalse_ForAuthenticatedStrength()
    {
        var context = new RockRequestContext();
        context.SetPersonSession( new PersonSession
        {
            IsActive = true,
            LastStepUpAuthenticationDateTime = null,
            LastMultiFactorAuthenticationDateTime = null,
        } );

        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.Elevated ) );
        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.MultiFactor ) );
    }

    /// <summary>
    /// A session with recent step-up but no MFA reports
    /// <see cref="AuthenticationStrength.Elevated"/>:
    /// <see cref="AuthenticationRequirement.Elevated"/> is satisfied;
    /// <see cref="AuthenticationRequirement.MultiFactor"/> is NOT.
    /// </summary>
    [TestMethod]
    public void MeetsRequirement_ElevatedStrength_SatisfiesElevatedButNotMultiFactor()
    {
        var context = new RockRequestContext();
        context.SetPersonSession( new PersonSession
        {
            IsActive = true,
            LastStepUpAuthenticationDateTime = RockDateTime.Now,
            LastMultiFactorAuthenticationDateTime = null,
        } );

        Assert.IsTrue( context.MeetsRequirement( AuthenticationRequirement.Elevated ) );
        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.MultiFactor ) );
    }

    /// <summary>
    /// A session with recent MFA reports
    /// <see cref="AuthenticationStrength.MultiFactor"/>: BOTH
    /// requirements are satisfied. Elevated is satisfied because MFA is
    /// strictly stronger; the policy collapses to "MFA implies Elevated".
    /// </summary>
    [TestMethod]
    public void MeetsRequirement_MultiFactorStrength_SatisfiesBothRequirements()
    {
        var context = new RockRequestContext();
        context.SetPersonSession( new PersonSession
        {
            IsActive = true,
            LastStepUpAuthenticationDateTime = RockDateTime.Now,
            LastMultiFactorAuthenticationDateTime = RockDateTime.Now,
        } );

        Assert.IsTrue( context.MeetsRequirement( AuthenticationRequirement.Elevated ) );
        Assert.IsTrue( context.MeetsRequirement( AuthenticationRequirement.MultiFactor ) );
    }

    /// <summary>
    /// A session whose step-up timestamp predates the elevated-recency
    /// window reports <see cref="AuthenticationStrength.Authenticated"/>;
    /// neither requirement is satisfied. Guards against accidentally
    /// honoring stale recency.
    /// </summary>
    [TestMethod]
    public void MeetsRequirement_IsFalse_ForExpiredElevatedRecency()
    {
        var context = new RockRequestContext();
        context.SetPersonSession( new PersonSession
        {
            IsActive = true,
            LastStepUpAuthenticationDateTime = RockDateTime.Now.AddHours( -2 ),
            LastMultiFactorAuthenticationDateTime = null,
        } );

        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.Elevated ) );
        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.MultiFactor ) );
    }

    /// <summary>
    /// A session whose MFA timestamp predates the multi-factor recency
    /// window but whose step-up timestamp is fresh reports
    /// <see cref="AuthenticationStrength.Elevated"/>: Elevated is
    /// satisfied; MultiFactor is NOT. Closes the "MFA window expires
    /// independently" edge case.
    /// </summary>
    [TestMethod]
    public void MeetsRequirement_IsFalse_ForExpiredMfaButFreshStepUp()
    {
        var context = new RockRequestContext();
        context.SetPersonSession( new PersonSession
        {
            IsActive = true,
            LastStepUpAuthenticationDateTime = RockDateTime.Now,
            LastMultiFactorAuthenticationDateTime = RockDateTime.Now.AddHours( -2 ),
        } );

        Assert.IsTrue( context.MeetsRequirement( AuthenticationRequirement.Elevated ) );
        Assert.IsFalse( context.MeetsRequirement( AuthenticationRequirement.MultiFactor ) );
    }

    #endregion MeetsRequirement

    #region Identity resolution (explicit vs. factory precedence)

    /// <summary>
    /// A fresh context with neither an explicit identity nor a factory exposes a
    /// null <see cref="RockRequestContext.CurrentPerson"/> and
    /// <see cref="RockRequestContext.CurrentUser"/> (anonymous).
    /// </summary>
    [TestMethod]
    public void Identity_DefaultsToNull_OnFreshContext()
    {
        var context = new RockRequestContext();

        Assert.IsNull( context.CurrentPerson );
        Assert.IsNull( context.CurrentUser );
        Assert.IsNull( context.PersonSession );
    }

    /// <summary>
    /// <see cref="RockRequestContext.SetCurrentIdentity(Person, UserLogin)"/> pins
    /// <see cref="RockRequestContext.CurrentPerson"/> and
    /// <see cref="RockRequestContext.CurrentUser"/>; with no session set and no
    /// factory, <see cref="RockRequestContext.PersonSession"/> stays null. This is
    /// the <c>ClientConnectedAsync</c> shape (identity without a session).
    /// </summary>
    [TestMethod]
    public void SetCurrentIdentity_PinsPersonAndUser_LeavesPersonSessionNull()
    {
        var person = new Person();
        var user = new UserLogin { UserName = "ted" };
        var context = new RockRequestContext();

        context.SetCurrentIdentity( person, user );

        Assert.AreSame( person, context.CurrentPerson );
        Assert.AreSame( user, context.CurrentUser );
        Assert.IsNull( context.PersonSession );
    }

    /// <summary>
    /// The factory resolves all three properties from one <see cref="PersonSession"/>
    /// when no explicit value was set: <see cref="RockRequestContext.PersonSession"/>
    /// is the resolved session, <see cref="RockRequestContext.CurrentPerson"/> derives
    /// from <c>PersonAlias.Person</c>, and <see cref="RockRequestContext.CurrentUser"/>
    /// from <c>UserLogin</c>.
    /// </summary>
    [TestMethod]
    public void Factory_ResolvesAllThree_FromResolvedSession()
    {
        var person = new Person();
        var user = new UserLogin { UserName = "ted" };
        var session = new PersonSession
        {
            IsActive = true,
            PersonAlias = new PersonAlias { Person = person },
            UserLogin = user,
        };
        var context = new RockRequestContext();

        context.SetPersonSessionFactory( () => session );

        Assert.AreSame( session, context.PersonSession );
        Assert.AreSame( person, context.CurrentPerson );
        Assert.AreSame( user, context.CurrentUser );
    }

    /// <summary>
    /// The factory is invoked lazily - not until a property is first read - and
    /// exactly once, with the result shared across all three properties.
    /// </summary>
    [TestMethod]
    public void Factory_IsInvokedLazily_AndOnce()
    {
        var session = new PersonSession
        {
            IsActive = true,
            PersonAlias = new PersonAlias { Person = new Person() },
            UserLogin = new UserLogin(),
        };
        var callCount = 0;
        var context = new RockRequestContext();

        context.SetPersonSessionFactory( () =>
        {
            callCount++;
            return session;
        } );

        Assert.AreEqual( 0, callCount, "Factory must not run until an identity property is read." );

        _ = context.PersonSession;
        _ = context.CurrentPerson;
        _ = context.CurrentUser;

        Assert.AreEqual( 1, callCount, "Factory must resolve once and cache the result for all three properties." );
    }

    /// <summary>
    /// A factory that resolves null (anonymous) leaves all three properties null.
    /// </summary>
    [TestMethod]
    public void Factory_ResolvingNull_LeavesIdentityNull()
    {
        var context = new RockRequestContext();

        context.SetPersonSessionFactory( () => null );

        Assert.IsNull( context.PersonSession );
        Assert.IsNull( context.CurrentPerson );
        Assert.IsNull( context.CurrentUser );
    }

    /// <summary>
    /// An explicit identity wins over the factory for
    /// <see cref="RockRequestContext.CurrentPerson"/> /
    /// <see cref="RockRequestContext.CurrentUser"/>, while
    /// <see cref="RockRequestContext.PersonSession"/> (not set explicitly) still
    /// comes from the factory. This is the pipeline shape: <c>BeginRequest</c>
    /// installs the factory, then the managed pipeline pins the identity via
    /// <c>SetCurrentIdentity</c>.
    /// </summary>
    [TestMethod]
    public void ExplicitIdentity_WinsOverFactory_ForPersonAndUser()
    {
        var explicitPerson = new Person();
        var explicitUser = new UserLogin { UserName = "explicit" };
        var factorySession = new PersonSession
        {
            IsActive = true,
            PersonAlias = new PersonAlias { Person = new Person() },
            UserLogin = new UserLogin { UserName = "factory" },
        };
        var context = new RockRequestContext();

        context.SetPersonSessionFactory( () => factorySession );
        context.SetCurrentIdentity( explicitPerson, explicitUser );

        Assert.AreSame( explicitPerson, context.CurrentPerson );
        Assert.AreSame( explicitUser, context.CurrentUser );
        Assert.AreSame( factorySession, context.PersonSession );
    }

    /// <summary>
    /// An explicit <see cref="PersonSession"/> set via
    /// <see cref="RockRequestContext.SetPersonSession(PersonSession)"/> - with no
    /// explicit identity - governs all three of
    /// <see cref="RockRequestContext.PersonSession"/>,
    /// <see cref="RockRequestContext.CurrentPerson"/> and
    /// <see cref="RockRequestContext.CurrentUser"/>: the person / user derive from
    /// the explicit session (not the factory), so setting the session alone keeps
    /// the three consistent. This is the identity invariant that lets a login /
    /// impersonation / restore hand over a single session without also calling
    /// <see cref="RockRequestContext.SetCurrentIdentity(Person, UserLogin)"/>.
    /// </summary>
    [TestMethod]
    public void ExplicitSession_GovernsIdentity_OverFactory_WhenNoExplicitIdentity()
    {
        var explicitPerson = new Person();
        var explicitUser = new UserLogin { UserName = "explicit" };
        var explicitSession = new PersonSession
        {
            IsActive = true,
            PersonAlias = new PersonAlias { Person = explicitPerson },
            UserLogin = explicitUser,
        };
        var factorySession = new PersonSession
        {
            IsActive = true,
            PersonAlias = new PersonAlias { Person = new Person() },
            UserLogin = new UserLogin { UserName = "factory" },
        };
        var context = new RockRequestContext();

        context.SetPersonSessionFactory( () => factorySession );
        context.SetPersonSession( explicitSession );

        // All three resolve from the explicit session, not the factory.
        Assert.AreSame( explicitSession, context.PersonSession );
        Assert.AreSame( explicitPerson, context.CurrentPerson );
        Assert.AreSame( explicitUser, context.CurrentUser );
    }

    /// <summary>
    /// Identity derives from the effective session by walking
    /// <c>PersonAlias.Person</c> / <c>UserLogin</c>, so a session set via
    /// <see cref="RockRequestContext.SetPersonSession(PersonSession)"/> whose
    /// navigation properties are NOT loaded resolves
    /// <see cref="RockRequestContext.CurrentPerson"/> /
    /// <see cref="RockRequestContext.CurrentUser"/> to <c>null</c> while
    /// <see cref="RockRequestContext.PersonSession"/> is still returned. Callers
    /// that create a session mid-request must load those navigations first (see
    /// <c>PersonSessionService.EnsureSessionIdentityLoaded</c>).
    /// </summary>
    [TestMethod]
    public void ExplicitSession_WithoutLoadedNavigations_ResolvesNullIdentity()
    {
        var context = new RockRequestContext();
        context.SetPersonSession( new PersonSession { IsActive = true } );

        Assert.IsNotNull( context.PersonSession );
        Assert.IsNull( context.CurrentPerson );
        Assert.IsNull( context.CurrentUser );
    }

    /// <summary>
    /// <see cref="RockRequestContext.SetPersonSessionFactory(Func{PersonSession})"/>
    /// with null removes a previously-installed factory, returning the context to
    /// the anonymous default.
    /// </summary>
    [TestMethod]
    public void SetPersonSessionFactory_Null_ClearsFactory()
    {
        var session = new PersonSession
        {
            IsActive = true,
            PersonAlias = new PersonAlias { Person = new Person() },
        };
        var context = new RockRequestContext();
        context.SetPersonSessionFactory( () => session );

        context.SetPersonSessionFactory( null );

        Assert.IsNull( context.PersonSession );
        Assert.IsNull( context.CurrentPerson );
        Assert.IsNull( context.CurrentUser );
    }

    #endregion Identity resolution (explicit vs. factory precedence)

    #region Route-data page parameter filtering

    /// <summary>
    /// Framework route-data keys prefixed <c>"MS_"</c> (e.g. System.Web.Http's
    /// <c>"MS_SubRoutes"</c>, whose value is an <c>IHttpRouteData[]</c>) are NOT
    /// page parameters and must be filtered out when a request's route data is
    /// merged into <see cref="RockRequestContext.PageParameters"/>. Otherwise
    /// they leak into any URL rebuilt from the page parameters (e.g.
    /// <c>GetCurrentPageUrl</c>) - which is how <c>?MS_SubRoutes=...</c> ended
    /// up on an impersonation redirect URL. Real route parameters (PascalCase,
    /// like <c>PersonId</c>) must still come through.
    /// </summary>
    [TestMethod]
    public void PageParameters_ExcludeFrameworkRouteKeys_ButKeepRealRouteParameters()
    {
        // The request-context constructor resolves geolocation / visitor state,
        // which needs a configured RockApp.
        using var scope = TestHelper.CreateScopedRockApp();

        var routeData = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase )
        {
            ["MS_SubRoutes"] = new object[0],
            ["PersonId"] = "42",
        };

        var context = BuildRequestContextWithRouteData( routeData );

        var parameters = context.GetPageParameters();

        Assert.IsFalse( parameters.ContainsKey( "MS_SubRoutes" ), "Framework route key MS_SubRoutes should be filtered out of page parameters." );
        Assert.AreEqual( "42", parameters["PersonId"] );
    }

    #endregion Route-data page parameter filtering

    #region Browser-session id (lazy cookie)

    /// <summary>
    /// Building a request context for a request with no
    /// <see cref="Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID"/>
    /// cookie must not write one. Static files and most API calls never read
    /// <see cref="RockRequestContext.SessionGuid"/> and should not get a cookie.
    /// </summary>
    [TestMethod]
    public void SessionGuid_NoCookieWritten_UntilRead()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var response = new TrackingResponseContext();

        BuildRequestContext( new Dictionary<string, string>(), response );

        Assert.HasCount( 0, response.AddedCookies );
    }

    /// <summary>
    /// The first read of <see cref="RockRequestContext.SessionGuid"/> on a
    /// request without the cookie mints an id and writes exactly one cookie
    /// holding it. Later reads return the same id without writing again.
    /// </summary>
    [TestMethod]
    public void SessionGuid_FirstRead_MintsIdAndWritesOneCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var response = new TrackingResponseContext();
        var context = BuildRequestContext( new Dictionary<string, string>(), response );

        var firstRead = context.SessionGuid;
        var secondRead = context.SessionGuid;

        Assert.AreEqual( firstRead, secondRead );
        var sessionCookie = response.AddedCookies.Single( c => c.Name == Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID );
        Assert.AreEqual( firstRead.ToString(), sessionCookie.Value );
        Assert.AreEqual( firstRead.ToString(), context.GetCookieValue( Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID ) );
    }

    /// <summary>
    /// An existing <see cref="Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID"/>
    /// cookie is reused as the session id and nothing is written.
    /// </summary>
    [TestMethod]
    public void SessionGuid_ExistingCookie_IsReused_AndNothingWritten()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var existing = Guid.NewGuid();
        var response = new TrackingResponseContext();
        var cookies = new Dictionary<string, string>
        {
            [Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID] = existing.ToString()
        };
        var context = BuildRequestContext( cookies, response );

        Assert.AreEqual( existing, context.SessionGuid );
        Assert.HasCount( 0, response.AddedCookies );
    }

    /// <summary>
    /// Parallel first reads of <see cref="RockRequestContext.SessionGuid"/>
    /// all get the same id, and only one cookie is written.
    /// </summary>
    [TestMethod]
    public void SessionGuid_ParallelFirstReads_ReturnOneIdAndWriteOneCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var response = new TrackingResponseContext();
        var context = BuildRequestContext( new Dictionary<string, string>(), response );
        var ids = new System.Collections.Concurrent.ConcurrentBag<Guid>();

        using var start = new ManualResetEventSlim();
        var readers = Enumerable.Range( 0, 16 )
            .Select( _ => Task.Run( () =>
            {
                start.Wait();
                ids.Add( context.SessionGuid );
            } ) )
            .ToArray();
        start.Set();
        Task.WaitAll( readers );

        Assert.HasCount( 1, ids.Distinct().ToList() );
        Assert.HasCount( 1, response.AddedCookies );
    }

    /// <summary>
    /// Setting <see cref="RockRequestContext.SessionGuid"/> directly, as block
    /// actions do when restoring the page's session id, stores the value
    /// without writing a cookie.
    /// </summary>
    [TestMethod]
    public void SessionGuid_InternalSet_DoesNotWriteCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var target = Guid.NewGuid();
        var response = new TrackingResponseContext();
        var context = BuildRequestContext( new Dictionary<string, string>(), response );

        context.SessionGuid = target;

        Assert.AreEqual( target, context.SessionGuid );
        Assert.HasCount( 0, response.AddedCookies );
    }

    /// <summary>
    /// When the cookie cannot be written (for example, the response headers
    /// were already sent), the first read still returns a usable id instead
    /// of throwing, and that id stays stable for the rest of the request.
    /// </summary>
    [TestMethod]
    public void SessionGuid_CookieWriteFails_StillReturnsStableId()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var responseMock = new Mock<IRockResponseContext>();
        responseMock.Setup( r => r.AddCookie( It.IsAny<BrowserCookie>() ) )
            .Throws( new InvalidOperationException( "Headers already sent." ) );
        var context = BuildRequestContext( new Dictionary<string, string>(), responseMock.Object );

        var firstRead = context.SessionGuid;

        Assert.AreNotEqual( Guid.Empty, firstRead );
        Assert.AreEqual( firstRead, context.SessionGuid );
    }

    /// <summary>
    /// A context that was not built from a web request (jobs, tests) gets a
    /// session id but never writes a cookie.
    /// </summary>
    [TestMethod]
    public void SessionGuid_NonRequestContext_MintsIdWithoutCookie()
    {
        var response = new TrackingResponseContext();
        var context = new RockRequestContext( response );

        Assert.AreNotEqual( Guid.Empty, context.SessionGuid );
        Assert.HasCount( 0, response.AddedCookies );
    }

    #endregion Browser-session id (lazy cookie)

    #region Current visitor id (lazy, identity-aware)

    /// <summary>
    /// An anonymous request with a <see cref="Rock.Personalization.RequestCookieKey.ROCK_VISITOR_KEY"/>
    /// cookie resolves the visitor alias id from that cookie.
    /// </summary>
    [TestMethod]
    public void CurrentVisitorId_AnonymousWithVisitorCookie_ReturnsVisitorAliasId()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        SeedAnonymousVisitorAlias( scope.App.CreateRockContext(), 42 );
        var context = BuildRequestContext( CreateVisitorCookies( 42 ), new NullRockResponseContext() );

        Assert.AreEqual( 42, context.CurrentVisitorId );
    }

    /// <summary>
    /// An anonymous request whose visitor cookie names a person's own alias,
    /// rather than an anonymous visitor alias, has no visitor alias id.
    /// </summary>
    [TestMethod]
    public void CurrentVisitorId_AnonymousWithPersonAliasCookie_IsNull()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var person = SeedPerson( scope.App.CreateRockContext(), 7 );
        var context = BuildRequestContext( CreateVisitorCookies( person.Aliases.First().Id ), new NullRockResponseContext() );

        Assert.IsNull( context.CurrentVisitorId );
    }

    /// <summary>
    /// A request with no visitor cookie has no visitor alias id.
    /// </summary>
    [TestMethod]
    public void CurrentVisitorId_NoVisitorCookie_IsNull()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var context = BuildRequestContext( new Dictionary<string, string>(), new NullRockResponseContext() );

        Assert.IsNull( context.CurrentVisitorId );
    }

    /// <summary>
    /// A logged-in browser that still carries a visitor cookie has no visitor
    /// alias id. The identity is installed after the context is constructed,
    /// the same way <c>Application_BeginRequest</c> installs the session
    /// factory, so the value must not be decided at construction time.
    /// </summary>
    [TestMethod]
    public void CurrentVisitorId_LoggedInWithVisitorCookie_IsNull()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var session = new PersonSession
        {
            IsActive = true,
            PersonAlias = new PersonAlias { Person = new Person() },
        };
        var context = BuildRequestContext( CreateVisitorCookies( 42 ), new NullRockResponseContext() );

        context.SetPersonSessionFactory( () => session );

        Assert.IsNull( context.CurrentVisitorId );
    }

    /// <summary>
    /// A value read while the request was anonymous is recalculated when the
    /// identity changes afterwards, for example when the person logs in
    /// during the request.
    /// </summary>
    [TestMethod]
    public void CurrentVisitorId_IdentityChangedAfterRead_IsRecalculated()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        SeedAnonymousVisitorAlias( scope.App.CreateRockContext(), 42 );
        var context = BuildRequestContext( CreateVisitorCookies( 42 ), new NullRockResponseContext() );

        Assert.AreEqual( 42, context.CurrentVisitorId );

        context.SetCurrentIdentity( new Person(), null );

        Assert.IsNull( context.CurrentVisitorId );

        context.SetCurrentIdentity( null, null );

        Assert.AreEqual( 42, context.CurrentVisitorId );
    }

    /// <summary>
    /// A page on a site with visitor tracking enabled keeps the visitor alias
    /// id from the cookie.
    /// </summary>
    [TestMethod]
    public void CurrentVisitorId_SiteWithVisitorTracking_KeepsVisitorAliasId()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var page = MockBlockHelper.SeedPage( rockContext, hasParentPage: false );
        page.Layout.Site.EnableVisitorTracking = true;
        SeedAnonymousVisitorAlias( rockContext, 42 );
        var context = BuildRequestContext( CreateVisitorCookies( 42 ), new NullRockResponseContext() );

        context.PrepareRequestForPage( PageCache.Get( page.Id, rockContext ) );

        Assert.AreEqual( 42, context.CurrentVisitorId );
    }

    /// <summary>
    /// A page on a site with visitor tracking disabled never has a visitor
    /// alias id, even when the identity changes after the page was prepared.
    /// </summary>
    [TestMethod]
    public void CurrentVisitorId_SiteWithoutVisitorTracking_StaysNullAfterIdentityChange()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var page = MockBlockHelper.SeedPage( rockContext, hasParentPage: false );
        page.Layout.Site.EnableVisitorTracking = false;
        var context = BuildRequestContext( CreateVisitorCookies( 42 ), new NullRockResponseContext() );

        context.PrepareRequestForPage( PageCache.Get( page.Id, rockContext ) );

        Assert.IsNull( context.CurrentVisitorId );

        context.SetCurrentIdentity( null, null );

        Assert.IsNull( context.CurrentVisitorId );
    }

    #endregion Current visitor id (lazy, identity-aware)

    #region Context entity cookie

    /// <summary>
    /// An entity in the context cookie might be deleted, or not be viewable
    /// after the person signs out. That must not prevent another entity from
    /// being set.
    /// </summary>
    [TestMethod]
    public void SetContextEntity_WithUnavailableEntityInCookie_SavesNewEntity()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var campus = SeedContextCampus( rockContext );
        var response = new TrackingResponseContext();
        var context = BuildPageRequestContext( rockContext, CreateSiteContextCookies( CreateMissingGroup() ), response );

        context.SetContextEntity( campus );

        Assert.HasCount( 1, response.AddedCookies );
        Assert.AreEqual( campus.Id, GetContextCampusOfNextRequest( rockContext, response )?.Id );
    }

    /// <summary>
    /// An entity in the context cookie that is not available must not prevent
    /// another entity from being removed.
    /// </summary>
    [TestMethod]
    public void RemoveContextEntity_WithUnavailableEntityInCookie_RemovesEntity()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var campus = SeedContextCampus( rockContext );
        var response = new TrackingResponseContext();
        var context = BuildPageRequestContext( rockContext, CreateSiteContextCookies( CreateMissingGroup(), campus ), response );

        Assert.AreEqual( campus.Id, context.GetContextEntity<Campus>()?.Id, "The campus should come from the cookie." );

        context.RemoveContextEntity( typeof( Campus ) );

        Assert.HasCount( 1, response.AddedCookies );
        Assert.IsNull( GetContextCampusOfNextRequest( rockContext, response ) );
    }

    /// <summary>
    /// Seeds a campus and the entity types that the context cookie needs.
    /// </summary>
    private static Campus SeedContextCampus( Rock.Data.RockContext rockContext )
    {
        foreach ( var type in new[] { typeof( Campus ), typeof( Group ) } )
        {
            rockContext.Set<EntityType>().Add( new EntityType
            {
                Id = 900 + type.Name.Length,
                Guid = Guid.NewGuid(),
                Name = type.FullName,
                FriendlyName = type.Name,
                AssemblyName = type.AssemblyQualifiedName,
                IsEntity = true
            } );
        }

        var campus = new Campus { Id = 1, Guid = Guid.NewGuid(), Name = "Main Campus" };

        rockContext.Set<Campus>().Add( campus );

        return campus;
    }

    /// <summary>
    /// Creates a group that is not in the database.
    /// </summary>
    private static Group CreateMissingGroup()
    {
        return new Group { Id = 5, Guid = Guid.NewGuid() };
    }

    /// <summary>
    /// Creates the site context cookie of a browser that has the entities as context.
    /// </summary>
    private static Dictionary<string, string> CreateSiteContextCookies( params Rock.Data.IEntity[] entities )
    {
        var contextItems = entities.ToDictionary( e => e.GetType().FullName, e => e.ContextKey );

        return new Dictionary<string, string> { [RockRequestContext.SiteContextCookieName] = contextItems.ToJson() };
    }

    /// <summary>
    /// Builds a request context for a new page on a site.
    /// </summary>
    private static RockRequestContext BuildPageRequestContext( Rock.Data.RockContext rockContext, Dictionary<string, string> cookies, IRockResponseContext response )
    {
        var page = MockBlockHelper.SeedPage( rockContext, hasParentPage: false );
        var context = BuildRequestContext( cookies, response );

        context.PrepareRequestForPage( PageCache.Get( page.Id, rockContext ) );

        return context;
    }

    /// <summary>
    /// Gets the context campus of a request that sends back the cookies from <paramref name="response"/>.
    /// </summary>
    private static Campus GetContextCampusOfNextRequest( Rock.Data.RockContext rockContext, TrackingResponseContext response )
    {
        var cookies = response.AddedCookies.ToDictionary( c => c.Name, c => c.Value );

        return BuildPageRequestContext( rockContext, cookies, new NullRockResponseContext() ).GetContextEntity<Campus>();
    }

    #endregion Context entity cookie

    #region Request lifecycle (accessor holder)

#if REVIEW_NETFRAMEWORK
    /// <summary>
    /// Attaching a request registers its context on the accessor and stashes
    /// it on <see cref="HttpContext.Items"/>.
    /// </summary>
    [TestMethod]
    public void AttachToCurrentRequest_SetsAccessorAndItems()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();

        var requestContext = RockRequestContext.AttachToCurrentRequest( httpContext );

        try
        {
            Assert.AreSame( requestContext, RockRequestContextAccessor.Current );
            Assert.AreSame( requestContext, httpContext.Items[RockRequestContext.HttpContextItemsKey] );
        }
        finally
        {
            RockRequestContext.DetachFromCurrentRequest( httpContext );
        }
    }

    /// <summary>
    /// Work that captured the execution context during the request (such as
    /// a <c>Task.Run</c>) sees no context once the request is detached.
    /// </summary>
    [TestMethod]
    public void DetachFromCurrentRequest_ClearsContextForCapturedWork()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();
        RockRequestContext.AttachToCurrentRequest( httpContext );
        var capturedContext = ExecutionContext.Capture();

        RockRequestContext.DetachFromCurrentRequest( httpContext );

        Assert.IsNull( RockRequestContextAccessor.Current );
        Assert.IsNull( ReadCurrentIn( capturedContext ) );
        Assert.IsNull( httpContext.Items[RockRequestContext.HttpContextItemsKey] );
    }

    /// <summary>
    /// A pipeline step whose flow lost the request's registration is
    /// re-seated with the same holder, so work started in that step also
    /// loses the context when the request is detached from a different flow.
    /// </summary>
    [TestMethod]
    public void ReseatCurrentRequestFromItems_SharesHolder_SoDetachClearsWorkFromEveryStep()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();
        var requestContext = RockRequestContext.AttachToCurrentRequest( httpContext );

        var (contextAfterReseat, capturedStepContext) = RunInFlowWithoutContext( () =>
        {
            RockRequestContext.ReseatCurrentRequestFromItems( new HttpContextWrapper( httpContext ) );

            return (RockRequestContextAccessor.Current, ExecutionContext.Capture());
        } );

        RockRequestContext.DetachFromCurrentRequest( httpContext );

        Assert.AreSame( requestContext, contextAfterReseat );
        Assert.IsNull( ReadCurrentIn( capturedStepContext ) );
    }

    /// <summary>
    /// Attaching a request in a flow that still carries another request's
    /// holder does not clear that holder, so the other request keeps its
    /// context.
    /// </summary>
    [TestMethod]
    public void AttachToCurrentRequest_DoesNotClearInheritedHolder()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var otherRequestContext = new RockRequestContext();
        var accessor = new RockRequestContextAccessor();
        accessor.RockRequestContext = otherRequestContext;
        var otherRequestFlow = ExecutionContext.Capture();
        var httpContext = CreateHttpContext();

        var requestContext = RockRequestContext.AttachToCurrentRequest( httpContext );

        try
        {
            Assert.AreSame( requestContext, RockRequestContextAccessor.Current );
            Assert.AreSame( otherRequestContext, ReadCurrentIn( otherRequestFlow ) );
        }
        finally
        {
            RockRequestContext.DetachFromCurrentRequest( httpContext );
        }
    }

    /// <summary>
    /// Re-seating after the request was detached does not bring the context
    /// back.
    /// </summary>
    [TestMethod]
    public void ReseatCurrentRequestFromItems_AfterDetach_DoesNotRestoreContext()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();
        RockRequestContext.AttachToCurrentRequest( httpContext );
        var httpContextWrapper = new HttpContextWrapper( httpContext );

        RockRequestContext.DetachFromCurrentRequest( httpContext );
        RockRequestContext.ReseatCurrentRequestFromItems( httpContextWrapper );

        Assert.IsNull( RockRequestContextAccessor.Current );
    }

    /// <summary>
    /// Re-seating replaces a context left over from another flow, so a
    /// pipeline step always sees this request's context.
    /// </summary>
    [TestMethod]
    public void ReseatCurrentRequestFromItems_ReplacesStaleContext()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();
        var requestContext = RockRequestContext.AttachToCurrentRequest( httpContext );
        var accessor = new RockRequestContextAccessor();

        var contextAfterReseat = RunInFlowWithoutContext( () =>
        {
            accessor.RockRequestContext = new RockRequestContext();

            RockRequestContext.ReseatCurrentRequestFromItems( new HttpContextWrapper( httpContext ) );

            return RockRequestContextAccessor.Current;
        } );

        RockRequestContext.DetachFromCurrentRequest( httpContext );

        Assert.AreSame( requestContext, contextAfterReseat );
    }
#endif

    #endregion Request lifecycle (accessor holder)

    #region Context kind

    /// <summary>
    /// A context built from a request is a web request, and an empty context
    /// has no kind.
    /// </summary>
    [TestMethod]
    public void Kind_IsWebRequestForRequests_AndUnknownForEmptyContexts()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var requestContext = BuildRequestContext( new Dictionary<string, string>(), new NullRockResponseContext() );
        var emptyContext = new RockRequestContext();

        Assert.AreEqual( RequestContextKind.WebRequest, requestContext.Kind );
        Assert.IsTrue( requestContext.IsWebRequest );
        Assert.AreEqual( RequestContextKind.Unknown, emptyContext.Kind );
        Assert.IsFalse( emptyContext.IsWebRequest );
    }

    #endregion Context kind

    #region Background context

    /// <summary>
    /// Background work gets a copy of the request that carries the session
    /// id, the related interaction, the visitor id and the client information.
    /// </summary>
    [TestMethod]
    public void RunInBackground_CopiesSessionInteractionVisitorAndClient()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        SeedAnonymousVisitorAlias( scope.App.CreateRockContext(), 42 );
        var sessionGuid = Guid.NewGuid();
        var cookies = CreateVisitorCookies( 42 );
        cookies[Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID] = sessionGuid.ToString();
        var requestContext = BuildRequestContext( cookies, new NullRockResponseContext() );

        RunInBackgroundAndWait( requestContext, backgroundContext =>
        {
            Assert.AreNotSame( requestContext, backgroundContext );
            Assert.AreEqual( RequestContextKind.Background, backgroundContext.Kind );
            Assert.IsFalse( backgroundContext.IsWebRequest );
            Assert.AreEqual( sessionGuid, backgroundContext.SessionGuid );
            Assert.AreEqual( requestContext.RelatedInteractionGuid, backgroundContext.RelatedInteractionGuid );
            Assert.AreEqual( 42, backgroundContext.CurrentVisitorId );
            Assert.AreSame( requestContext.ClientInformation, backgroundContext.ClientInformation );
        } );
    }

    /// <summary>
    /// The copy carries no request data and cannot write to the request's
    /// response.
    /// </summary>
    [TestMethod]
    public void RunInBackground_CopyLeavesOutRequestData()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var response = new TrackingResponseContext();
        var cookies = new Dictionary<string, string>
        {
            ["SomeCookie"] = "value"
        };
        var requestContext = BuildRequestContext( cookies, response );
        requestContext.SetPageParameters( new Dictionary<string, string> { ["GroupId"] = "1" } );

        RunInBackgroundAndWait( requestContext, backgroundContext =>
        {
            Assert.IsNull( backgroundContext.GetCookieValue( "SomeCookie" ) );
            Assert.HasCount( 0, backgroundContext.GetPageParameters() );
            Assert.IsNull( backgroundContext.RequestUri );
            Assert.IsNull( backgroundContext.Page );
            Assert.IsInstanceOfType<NullRockResponseContext>( backgroundContext.Response );
        } );
    }

    /// <summary>
    /// An explicit identity is reloaded by id for the copy: the work gets the
    /// entities from the database, not the request's instances, and changes
    /// to the request's identity after the work started do not reach it.
    /// </summary>
    [TestMethod]
    public void RunInBackground_ReloadsExplicitIdentityById()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var rockContext = scope.App.CreateRockContext();
        var storedPerson = SeedPerson( rockContext, 7 );
        var storedUserLogin = new UserLogin { Id = 3, Guid = Guid.NewGuid(), UserName = "ted", PersonId = storedPerson.Id };
        rockContext.Set<UserLogin>().Add( storedUserLogin );

        // The request holds its own instances, as if loaded by another RockContext.
        var requestPerson = new Person { Id = storedPerson.Id, Guid = storedPerson.Guid };
        var requestUserLogin = new UserLogin { Id = storedUserLogin.Id, Guid = storedUserLogin.Guid };
        var requestContext = new RockRequestContext();
        requestContext.SetCurrentIdentity( requestPerson, requestUserLogin );
        using var identityChanged = new ManualResetEventSlim();
        Person personInWork = null;
        UserLogin userLoginInWork = null;

        var work = requestContext.RunInBackground( () =>
        {
            identityChanged.Wait( TimeSpan.FromSeconds( 10 ) );
            personInWork = RockRequestContextAccessor.Current.CurrentPerson;
            userLoginInWork = RockRequestContextAccessor.Current.CurrentUser;
        } );

        requestContext.SetCurrentIdentity( null, null );
        identityChanged.Set();
        work.GetAwaiter().GetResult();

        Assert.AreSame( storedPerson, personInWork );
        Assert.AreSame( storedUserLogin, userLoginInWork );
        Assert.AreNotSame( requestPerson, personInWork );
    }

    /// <summary>
    /// A session-based identity is reloaded from the session for the copy.
    /// </summary>
    [TestMethod]
    public void RunInBackground_ReloadsSessionIdentity()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var rockContext = scope.App.CreateRockContext();
        var person = SeedPerson( rockContext, 8 );
        var personSession = new PersonSession
        {
            Id = 11,
            Guid = Guid.NewGuid(),
            IsActive = true,
            PersonAliasId = person.Aliases.First().Id,
            PersonAlias = person.Aliases.First()
        };
        rockContext.Set<PersonSession>().Add( personSession );
        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( personSession );

        RunInBackgroundAndWait( requestContext, backgroundContext =>
        {
            Assert.AreEqual( personSession.Id, backgroundContext.PersonSession?.Id );
            Assert.AreEqual( person.Id, backgroundContext.CurrentPerson?.Id );
        } );
    }

    /// <summary>
    /// With an explicit identity (such as an API key), starting background
    /// work does not resolve the person session, since resolving it can have
    /// side effects the request never needed.
    /// </summary>
    [TestMethod]
    public void RunInBackground_ExplicitIdentity_DoesNotResolveSession()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var sessionFactoryCallCount = 0;
        var requestContext = new RockRequestContext();
        requestContext.SetPersonSessionFactory( () =>
        {
            sessionFactoryCallCount++;
            return null;
        } );
        requestContext.SetCurrentIdentity( new Person { Id = 1 }, null );

        RunInBackgroundAndWait( requestContext, _ => { } );

        Assert.AreEqual( 0, sessionFactoryCallCount );
    }

    /// <summary>
    /// Starting background work for a request that has no session id yet
    /// does not write a session cookie, and neither does reading the copy's id.
    /// </summary>
    [TestMethod]
    public void RunInBackground_RequestWithoutSessionId_WritesNoCookie()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( new Dictionary<string, string>(), response );

        RunInBackgroundAndWait( requestContext, backgroundContext =>
        {
            Assert.AreNotEqual( Guid.Empty, backgroundContext.SessionGuid );
        } );

        Assert.HasCount( 0, response.AddedCookies );
    }

    /// <summary>
    /// Parallel reads of the copy's identity load it once and all get the
    /// same entities.
    /// </summary>
    [TestMethod]
    public void RunInBackground_ParallelIdentityReads_LoadOnce()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var rockContext = scope.App.CreateRockContext();
        var storedPerson = SeedPerson( rockContext, 9 );
        var requestContext = new RockRequestContext();
        requestContext.SetCurrentIdentity( new Person { Id = storedPerson.Id }, null );
        var people = new System.Collections.Concurrent.ConcurrentBag<Person>();

        RunInBackgroundAndWait( requestContext, backgroundContext =>
        {
            Parallel.For( 0, 32, _ => people.Add( backgroundContext.CurrentPerson ) );
        } );

        Assert.HasCount( 32, people );
        Assert.IsTrue( people.All( p => ReferenceEquals( p, storedPerson ) ) );
    }

#if REVIEW_NETFRAMEWORK
    /// <summary>
    /// Background work does not change the context of the request that
    /// started it, and anything the work captured loses the copy once the
    /// work ends.
    /// </summary>
    [TestMethod]
    public void RunInBackground_LeavesRequestContext_AndClearsCopyWhenWorkEnds()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();
        var requestContext = RockRequestContext.AttachToCurrentRequest( httpContext );
        ExecutionContext capturedInWork = null;

        try
        {
            RunInBackgroundAndWait( requestContext, backgroundContext =>
            {
                Assert.AreEqual( RequestContextKind.Background, backgroundContext.Kind );
                capturedInWork = ExecutionContext.Capture();
            } );

            Assert.AreSame( requestContext, RockRequestContextAccessor.Current );
            Assert.IsNull( ReadCurrentIn( capturedInWork ) );
        }
        finally
        {
            RockRequestContext.DetachFromCurrentRequest( httpContext );
        }
    }

    /// <summary>
    /// Work started with <see cref="RockRequestContext.RunInBackground(Action)"/>
    /// keeps the background copy after the request that started it ends.
    /// </summary>
    [TestMethod]
    public void RunInBackground_WorkKeepsContext_AfterRequestEnds()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();
        var requestContext = RockRequestContext.AttachToCurrentRequest( httpContext );
        var requestSessionGuid = requestContext.SessionGuid;
        using var requestEnded = new ManualResetEventSlim();
        RockRequestContext contextInWork = null;

        var work = requestContext.RunInBackground( () =>
        {
            requestEnded.Wait( TimeSpan.FromSeconds( 10 ) );
            contextInWork = RockRequestContextAccessor.Current;
        } );

        RockRequestContext.DetachFromCurrentRequest( httpContext );
        requestEnded.Set();
        work.GetAwaiter().GetResult();

        Assert.IsNotNull( contextInWork );
        Assert.AreEqual( RequestContextKind.Background, contextInWork.Kind );
        Assert.AreEqual( requestSessionGuid, contextInWork.SessionGuid );
        Assert.AreEqual( requestContext.RelatedInteractionGuid, contextInWork.RelatedInteractionGuid );
    }

    /// <summary>
    /// Asynchronous work started with <see cref="RockRequestContext.RunInBackground(Func{Task})"/>
    /// keeps the background copy across an <c>await</c>.
    /// </summary>
    [TestMethod]
    public void RunInBackground_AsyncWork_KeepsContextAcrossAwait()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();
        var requestContext = RockRequestContext.AttachToCurrentRequest( httpContext );
        RockRequestContext contextAfterAwait = null;

        var work = requestContext.RunInBackground( async () =>
        {
            await Task.Delay( 10 );
            contextAfterAwait = RockRequestContextAccessor.Current;
        } );

        RockRequestContext.DetachFromCurrentRequest( httpContext );
        work.GetAwaiter().GetResult();

        Assert.IsNotNull( contextAfterAwait );
        Assert.AreEqual( RequestContextKind.Background, contextAfterAwait.Kind );
    }

    /// <summary>
    /// Plain <see cref="Task.Run(Action)"/> work started during the request
    /// loses the context when the request ends, which is the intended
    /// behavior for system work.
    /// </summary>
    [TestMethod]
    public void TaskRun_WorkLosesContext_AfterRequestEnds()
    {
        using var scope = CreateScopedRockAppWithAccessor();
        var httpContext = CreateHttpContext();
        RockRequestContext.AttachToCurrentRequest( httpContext );
        using var requestEnded = new ManualResetEventSlim();
        RockRequestContext contextInWork = null;

        var work = Task.Run( () =>
        {
            requestEnded.Wait( TimeSpan.FromSeconds( 10 ) );
            contextInWork = RockRequestContextAccessor.Current;
        } );

        RockRequestContext.DetachFromCurrentRequest( httpContext );
        requestEnded.Set();
        work.GetAwaiter().GetResult();

        Assert.IsNull( contextInWork );
    }
#endif

    #endregion Background context

    #region Request constructor fallbacks

    /// <summary>
    /// A context entity header that cannot be loaded because the database
    /// is unavailable does not prevent the context from being built; the
    /// request just has no context entities.
    /// </summary>
    [TestMethod]
    public void Constructor_ContextEntityHeaderCannotBeLoaded_BuildsContextWithoutEntities()
    {
        using var scope = CreateScopedRockAppWithUnavailableDatabase();
        var headers = new NameValueCollection( StringComparer.OrdinalIgnoreCase )
        {
            ["X-ENTITYCONTEXT-Campus"] = "1"
        };

        Assert.ThrowsExactly<InvalidOperationException>( () => EntityTypeCache.All(), "Loading entity types should need the database." );

        var requestContext = BuildRequestContextWithHeaders( headers );

        Assert.IsNotNull( requestContext );
        Assert.IsNull( requestContext.GetContextEntity<Campus>() );
    }

    #endregion Request constructor fallbacks

    #region Test infrastructure

    /// <summary>
    /// Seeds a person with a primary alias into the mocked context.
    /// </summary>
    private static Person SeedPerson( Rock.Data.RockContext rockContext, int personId )
    {
        var person = new Person
        {
            Id = personId,
            Guid = Guid.NewGuid(),
            FirstName = "Ted",
            LastName = "Decker"
        };
        var personAlias = new PersonAlias
        {
            Id = personId + 1000,
            Guid = Guid.NewGuid(),
            PersonId = personId,
            AliasPersonId = personId,
            Person = person
        };
        person.Aliases = new List<PersonAlias> { personAlias };

        rockContext.Set<Person>().Add( person );
        rockContext.Set<PersonAlias>().Add( personAlias );

        return person;
    }

    /// <summary>
    /// Seeds an alias of the Anonymous Visitor person into the mocked context, as Rock creates for each new visitor.
    /// </summary>
    private static void SeedAnonymousVisitorAlias( Rock.Data.RockContext rockContext, int personAliasId )
    {
        var anonymousVisitor = new Person { Id = 4, Guid = Rock.SystemGuid.Person.ANONYMOUS_VISITOR.AsGuid() };

        rockContext.Set<Person>().Add( anonymousVisitor );
        rockContext.Set<PersonAlias>().Add( new PersonAlias { Id = personAliasId, Guid = Guid.NewGuid(), PersonId = anonymousVisitor.Id, Person = anonymousVisitor } );
    }

    /// <summary>
    /// Runs <paramref name="work"/> with <see cref="RockRequestContext.RunInBackground(Action)"/>,
    /// passing it the context the work sees, and waits for it. Assertion
    /// failures inside the work fail the test.
    /// </summary>
    private static void RunInBackgroundAndWait( RockRequestContext requestContext, Action<RockRequestContext> work )
    {
        requestContext.RunInBackground( () => work( RockRequestContextAccessor.Current ) ).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Creates a scoped RockApp with the real <see cref="RockRequestContextAccessor"/>
    /// registered, which the request lifecycle methods resolve through
    /// dependency injection.
    /// </summary>
    private static TestHelper.RockAppScope CreateScopedRockAppWithAccessor()
    {
        return TestHelper.CreateScopedRockApp( sc => sc.AddSingleton<IRockRequestContextAccessor, RockRequestContextAccessor>() );
    }

    /// <summary>
    /// Creates a scoped RockApp whose database cannot be reached: every
    /// attempt to create a <see cref="Rock.Data.RockContext"/> throws.
    /// </summary>
    private static TestHelper.RockAppScope CreateScopedRockAppWithUnavailableDatabase()
    {
        var rockContextFactoryMock = new Mock<Rock.Data.IRockContextFactory>();
        rockContextFactoryMock.Setup( f => f.CreateRockContext() ).Throws( new InvalidOperationException( "Database unavailable." ) );

        return TestHelper.CreateScopedRockApp( sc => sc.AddSingleton( rockContextFactoryMock.Object ) );
    }

#if REVIEW_NETFRAMEWORK
    /// <summary>
    /// Creates a minimal <see cref="HttpContext"/> for a GET request.
    /// </summary>
    private static HttpContext CreateHttpContext()
    {
        var request = new HttpRequest( string.Empty, "http://rock.example/page/1", string.Empty );
        var response = new HttpResponse( new StringWriter() );

        return new HttpContext( request, response );
    }
#endif

    /// <summary>
    /// Runs <paramref name="action"/> on a separate thread without
    /// flowing the current execution context, the way a pipeline step can
    /// resume without the AsyncLocal value set in BeginRequest.
    /// </summary>
    private static T RunInFlowWithoutContext<T>( Func<T> action )
    {
        Task<T> task;

        using ( ExecutionContext.SuppressFlow() )
        {
            // LongRunning gives the task its own thread. On .NET Framework a
            // pool thread can still hold the value an earlier test left on it.
            task = Task.Factory.StartNew( () =>
            {
                Assert.IsNull( RockRequestContextAccessor.Current, "The flow should start without a context." );

                return action();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default );
        }

        return task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Reads <see cref="RockRequestContextAccessor.Current"/> inside a
    /// previously captured execution context, as background work that
    /// captured it would see it.
    /// </summary>
    private static RockRequestContext ReadCurrentIn( ExecutionContext capturedContext )
    {
        RockRequestContext current = null;

        ExecutionContext.Run( capturedContext, _ => current = RockRequestContextAccessor.Current, null );

        return current;
    }

    /// <summary>
    /// Creates a cookie collection holding a <see cref="Rock.Personalization.RequestCookieKey.ROCK_VISITOR_KEY"/>
    /// cookie for the visitor <see cref="PersonAlias"/> identified by
    /// <paramref name="visitorAliasId"/>.
    /// </summary>
    private static Dictionary<string, string> CreateVisitorCookies( int visitorAliasId )
    {
        return new Dictionary<string, string>
        {
            [Rock.Personalization.RequestCookieKey.ROCK_VISITOR_KEY] = IdHasher.Instance.GetHash( visitorAliasId )
        };
    }

    /// <summary>
    /// Builds a <see cref="RockRequestContext"/> backed by a Moq
    /// <see cref="IRequest"/> that carries <paramref name="cookies"/> and
    /// writes to <paramref name="response"/>. All other request members are
    /// stubbed to empty.
    /// </summary>
    private static RockRequestContext BuildRequestContext( Dictionary<string, string> cookies, IRockResponseContext response )
    {
        var requestMock = new Mock<IRequest>( MockBehavior.Strict );
        requestMock.SetupGet( r => r.RemoteAddress ).Returns( IPAddress.Loopback );
        requestMock.SetupGet( r => r.RequestUri ).Returns( ( Uri ) null );
        requestMock.SetupGet( r => r.Method ).Returns( "GET" );
        requestMock.SetupGet( r => r.QueryString ).Returns( new NameValueCollection( StringComparer.OrdinalIgnoreCase ) );
        requestMock.SetupGet( r => r.RouteData ).Returns( new Dictionary<string, object>() );
        requestMock.SetupGet( r => r.Headers ).Returns( new NameValueCollection( StringComparer.OrdinalIgnoreCase ) );
        requestMock.SetupGet( r => r.Cookies ).Returns( cookies );
        requestMock.SetupGet( r => r.CookiesValuesAreUrlDecoded ).Returns( false );

        return new RockRequestContext( requestMock.Object, response, currentUser: null );
    }

    /// <summary>
    /// Builds a <see cref="RockRequestContext"/> backed by a Moq
    /// <see cref="IRequest"/> that carries <paramref name="headers"/>. All
    /// other request members are stubbed to empty.
    /// </summary>
    private static RockRequestContext BuildRequestContextWithHeaders( NameValueCollection headers )
    {
        var requestMock = new Mock<IRequest>( MockBehavior.Strict );
        requestMock.SetupGet( r => r.RemoteAddress ).Returns( IPAddress.Loopback );
        requestMock.SetupGet( r => r.RequestUri ).Returns( ( Uri ) null );
        requestMock.SetupGet( r => r.Method ).Returns( "GET" );
        requestMock.SetupGet( r => r.QueryString ).Returns( new NameValueCollection( StringComparer.OrdinalIgnoreCase ) );
        requestMock.SetupGet( r => r.RouteData ).Returns( new Dictionary<string, object>() );
        requestMock.SetupGet( r => r.Headers ).Returns( headers );
        requestMock.SetupGet( r => r.Cookies ).Returns( new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase ) );
        requestMock.SetupGet( r => r.CookiesValuesAreUrlDecoded ).Returns( false );

        return new RockRequestContext( requestMock.Object, new NullRockResponseContext(), currentUser: null );
    }

    /// <summary>
    /// Builds a <see cref="RockRequestContext"/> backed by a Moq
    /// <see cref="IRequest"/> whose route data is <paramref name="routeData"/>,
    /// so page-parameter merging from route values can be asserted. All other
    /// request members are stubbed to empty.
    /// </summary>
    private static RockRequestContext BuildRequestContextWithRouteData( IDictionary<string, object> routeData )
    {
        var requestMock = new Mock<IRequest>( MockBehavior.Strict );
        requestMock.SetupGet( r => r.RemoteAddress ).Returns( IPAddress.Loopback );
        requestMock.SetupGet( r => r.RequestUri ).Returns( ( Uri ) null );
        requestMock.SetupGet( r => r.Method ).Returns( "GET" );
        requestMock.SetupGet( r => r.QueryString ).Returns( new NameValueCollection( StringComparer.OrdinalIgnoreCase ) );
        requestMock.SetupGet( r => r.RouteData ).Returns( routeData );
        requestMock.SetupGet( r => r.Headers ).Returns( new NameValueCollection( StringComparer.OrdinalIgnoreCase ) );
        requestMock.SetupGet( r => r.Cookies ).Returns( new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase ) );
        requestMock.SetupGet( r => r.CookiesValuesAreUrlDecoded ).Returns( false );

        return new RockRequestContext( requestMock.Object, new NullRockResponseContext(), currentUser: null );
    }

    #endregion Test infrastructure
}
