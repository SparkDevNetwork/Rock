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
using System.Net.Http;
using System.Security.Claims;
using System.Web.Http.Controllers;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Mcp;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Rest.Filters;
using Rock.Tests.Shared.TestFramework;
using Rock.Web.Cache;

namespace Rock.Tests.Rest.Filters;

/// <summary>
/// Mocked-database tests for the API-key / bearer-token branches of
/// <see cref="AuthenticateAttribute.OnAuthorization"/> - the integration seam
/// where PersonSession participation is actually decided for those credentials.
/// The cookie-session (PIN) branch is covered by the integration
/// <c>Rock.Tests.Integration.Rest.Filters.AuthenticateAttributeTests</c>.
/// </summary>
[TestClass]
public class AuthenticateAttributeTests
{
    /// <summary>
    /// An API-key request (via the <c>?apikey=</c> query string) drives
    /// <c>PersonSessionService.FindOrCreateApiKeySession</c>: a
    /// <see cref="PersonSessionCreationSource.ApiKey"/> session is created for the
    /// key's <see cref="UserLogin"/> and attached to the request context. This
    /// guards the attribute-level seam - the service method is unit-tested
    /// separately, but that AuthenticateAttribute actually calls it on an API-key
    /// request is what this covers.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_ApiKeyRequest_CreatesApiKeySessionForUserLogin()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var databaseEntityTypeId = EntityTypeCache.Get( typeof( Rock.Security.Authentication.Database ) ).Id;

        // Every real person has a record type and status. Without them the
        // revoked REST key check compares null to the unseeded defined value
        // ids (also null) and treats the key as revoked.
        var person = new Person { Id = 100, FirstName = "Ted", LastName = "Decker", PrimaryAliasId = 200, RecordTypeValueId = 1, RecordStatusValueId = 3 };
        var personAlias = new PersonAlias { Id = 200, PersonId = 100, AliasPersonId = 100, Person = person, Guid = Guid.NewGuid() };
        var userLogin = new UserLogin
        {
            Id = 52,
            UserName = "ted-decker-apikey",
            ApiKey = "SECRET-API-KEY",
            EntityTypeId = databaseEntityTypeId,
            PersonId = 100,
            Person = person,
            IsConfirmed = true,
            IsLockedOut = false,
        };

        rockContext.Set<Person>().Add( person );
        rockContext.Set<PersonAlias>().Add( personAlias );
        rockContext.Set<UserLogin>().Add( userLogin );
        rockContext.SaveChanges();

        var requestContext = new RockRequestContext();
        var actionContext = BuildApiKeyActionContext( requestContext, apiKey: "SECRET-API-KEY" );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        var session = new PersonSessionService( scope.App.CreateRockContext() ).Queryable()
            .FirstOrDefault( s => s.UserLoginId == userLogin.Id && s.CreationSource == PersonSessionCreationSource.ApiKey );

        Assert.IsNotNull( session, "An ApiKey-source PersonSession should be created for the authenticating UserLogin." );
        Assert.IsNotNull( requestContext.PersonSession, "The resolved session should be attached to the request context." );
        Assert.AreEqual( session.Id, requestContext.PersonSession.Id );
        Assert.AreEqual( RequestSignInKind.ApiKey, requestContext.SignIn.Kind );
        Assert.IsNull( requestContext.SignIn.ClientId );
    }

    /// <summary>
    /// A cookie request records which kind of sign-in created its session, so
    /// a caller can tell a login page from an impersonation or a person token.
    /// </summary>
    [TestMethod]
    [DataRow( PersonSessionCreationSource.Component, RequestSignInKind.PageLogin )]
    [DataRow( PersonSessionCreationSource.Legacy, RequestSignInKind.PageLogin )]
    [DataRow( PersonSessionCreationSource.Impersonation, RequestSignInKind.Impersonation )]
    [DataRow( PersonSessionCreationSource.ApiKey, RequestSignInKind.ApiKey )]
    [DataRow( PersonSessionCreationSource.Unknown, RequestSignInKind.Unknown )]
    public void OnAuthorization_CookieRequest_RecordsKindOfSignIn( PersonSessionCreationSource source, RequestSignInKind expectedKind )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var session = SeedUserTokenSession( scope.App.CreateRockContext(), Guid.NewGuid() );
        session.CreationSource = source;

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( session );

        Assert.AreEqual( RequestSignInKind.Unknown, requestContext.SignIn.Kind );

        new AuthenticateAttribute().OnAuthorization( BuildCookieActionContext( requestContext ) );

        Assert.AreEqual( expectedKind, requestContext.SignIn.Kind );
        Assert.IsNull( requestContext.SignIn.AgentGuid );
    }

    /// <summary>
    /// A request with an outside application's token records the application,
    /// its scopes, the agent and when the person accepted, all from the token.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_OAuthRequest_RecordsFactsFromToken()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedOAuthClient( rockContext, "app-1" );

        var agentGuid = SeedAgent( rockContext, isOwnSignInRequired: false );
        var consentDateTime = new DateTimeOffset( 2026, 12, 21, 15, 30, 10, 250, TimeSpan.Zero );
        var requestContext = new RockRequestContext();
        var actionContext = BuildCookieActionContext( requestContext );
        actionContext.RequestContext.Principal = CreateOAuthPrincipal(
            "app-1",
            new Claim( RequestSignIn.AgentClaimType, agentGuid.ToString() ),
            new Claim( RequestSignIn.ConsentClaimType, RequestSignIn.FormatConsentClaim( consentDateTime ) ) );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        Assert.AreEqual( 100, requestContext.CurrentPerson?.Id );
        Assert.AreEqual( RequestSignInKind.OAuth, requestContext.SignIn.Kind );
        Assert.AreEqual( "app-1", requestContext.SignIn.ClientId );
        CollectionAssert.AreEqual( new[] { "mcp:invoke", "offline_access" }, requestContext.SignIn.Scopes.ToArray() );
        Assert.AreEqual( agentGuid, requestContext.SignIn.AgentGuid );
        Assert.AreEqual( consentDateTime.ToOrganizationDateTime(), requestContext.SignIn.ConsentDateTime );
    }

    /// <summary>
    /// An application with user API access can call the whole API, but not with
    /// a sign-in that was made for an agent that requires its own.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_OAuthRequestForStrictAgent_CannotUseRestOfApi()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedOAuthClient( rockContext, "app-1" );
        var agentGuid = SeedAgent( rockContext, isOwnSignInRequired: true );

        var requestContext = new RockRequestContext();
        var actionContext = BuildCookieActionContext( requestContext );
        actionContext.RequestContext.Principal = CreateOAuthPrincipal( "app-1", new Claim( RequestSignIn.AgentClaimType, agentGuid.ToString() ) );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        Assert.IsNull( requestContext.CurrentPerson );
        Assert.AreEqual( RequestSignInKind.Unknown, requestContext.SignIn.Kind );
    }

    /// <summary>
    /// A sign-in made for one agent alone stays that way when the agent stops
    /// requiring it, because that is what the person accepted.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_OAuthRequestMadeForStrictAgent_StaysNarrowWhenSettingIsTurnedOff()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedOAuthClient( rockContext, "app-1" );
        var agentGuid = SeedAgent( rockContext, isOwnSignInRequired: false );

        var requestContext = new RockRequestContext();
        var actionContext = BuildCookieActionContext( requestContext );
        actionContext.RequestContext.Principal = CreateOAuthPrincipal(
            "app-1",
            new Claim( RequestSignIn.AgentClaimType, agentGuid.ToString() ),
            new Claim( RequestSignIn.AgentOnlyClaimType, "true" ) );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        Assert.IsNull( requestContext.CurrentPerson );
        Assert.AreEqual( RequestSignInKind.Unknown, requestContext.SignIn.Kind );
    }

    /// <summary>
    /// A token issued before sign-ins named an agent still signs the person in
    /// and names none.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_OAuthRequestWithoutAgent_NamesNoAgentOrConsent()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        SeedOAuthClient( scope.App.CreateRockContext(), "app-1" );

        var requestContext = new RockRequestContext();
        var actionContext = BuildCookieActionContext( requestContext );
        actionContext.RequestContext.Principal = CreateOAuthPrincipal( "app-1" );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        Assert.AreEqual( RequestSignInKind.OAuth, requestContext.SignIn.Kind );
        Assert.IsNull( requestContext.SignIn.AgentGuid );
        Assert.IsNull( requestContext.SignIn.ConsentDateTime );
    }

    /// <summary>
    /// A refused application's token leaves no trace: its client identifier
    /// must never sit beside the person of another credential.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_RefusedOAuthRequest_StaysUnknown()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        SeedOAuthClient( scope.App.CreateRockContext(), "app-1" );

        var requestContext = new RockRequestContext();
        var actionContext = BuildCookieActionContext( requestContext );
        actionContext.RequestContext.Principal = CreateOAuthPrincipal( "app-removed" );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        Assert.IsNull( requestContext.CurrentPerson );
        Assert.AreEqual( RequestSignInKind.Unknown, requestContext.SignIn.Kind );
        Assert.IsNull( requestContext.SignIn.ClientId );
    }

    /// <summary>
    /// Seeds a person with a login and an application that may call the API.
    /// </summary>
    private static void SeedOAuthClient( RockContext rockContext, string clientId )
    {
        var person = new Person { Id = 100, FirstName = "Ted", LastName = "Decker", PrimaryAliasId = 200, RecordTypeValueId = 1, RecordStatusValueId = 3 };

        rockContext.Set<Person>().Add( person );
        rockContext.Set<UserLogin>().Add( new UserLogin
        {
            Id = 52,
            UserName = "ted-decker",
            EntityTypeId = EntityTypeCache.Get( typeof( Rock.Security.Authentication.Database ) ).Id,
            PersonId = 100,
            Person = person,
            IsConfirmed = true,
            IsLockedOut = false,
        } );
        rockContext.Set<AuthClient>().Add( new AuthClient { Id = 5, Name = "App", ClientId = clientId, IsActive = true, AllowUserApiAccess = true } );
        rockContext.SaveChanges();
    }

    /// <summary>
    /// Seeds an agent that outside applications can use.
    /// </summary>
    private static Guid SeedAgent( RockContext rockContext, bool isOwnSignInRequired )
    {
        var agent = new AIAgent { Id = 8, Guid = Guid.NewGuid(), Name = "Agent", AgentType = AgentType.Mcp };
        agent.SetAdditionalSettings( new McpAgentSettings { Slug = "agent", IsOwnSignInRequired = isOwnSignInRequired } );
        rockContext.Set<AIAgent>().Add( agent );
        rockContext.SaveChanges();

        return agent.Guid;
    }

    /// <summary>
    /// Creates the principal that the OAuth server's validation puts on a
    /// request that carries an access token.
    /// </summary>
    private static ClaimsPrincipal CreateOAuthPrincipal( string clientId, params Claim[] claims )
    {
        var identity = new ClaimsIdentity( claims, "Bearer" );
        identity.AddClaim( new Claim( "client_id", clientId ) );
        identity.AddClaim( new Claim( "username", "ted-decker" ) );
        identity.AddClaim( new Claim( "scope", "mcp:invoke offline_access" ) );

        return new ClaimsPrincipal( identity );
    }

    /// <summary>
    /// A cookie request on a <see cref="PersonSessionCreationSource.UserToken"/>
    /// session whose token has been deleted ends the session and leaves the
    /// request anonymous. Without this, a revoked token kept working for REST
    /// calls until the next full page load.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_UserTokenSessionWithDeletedToken_EndsSessionAndLeavesRequestAnonymous()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // No PersonToken row: the session refers to a deleted token.
        var session = SeedUserTokenSession( rockContext, tokenGuid: Guid.NewGuid() );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( session );

        new AuthenticateAttribute().OnAuthorization( BuildCookieActionContext( requestContext ) );

        Assert.IsNull( requestContext.PersonSession );
        Assert.IsNull( requestContext.CurrentPerson );
        Assert.IsFalse( rockContext.Set<PersonSession>().Single( s => s.Id == session.Id ).IsActive );
    }

    /// <summary>
    /// A REST call on a session from a valid page-scoped token keeps its
    /// identity. A REST call carries no page, so the token's page scope is
    /// enforced on page loads and block actions, not here.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_UserTokenSessionWithValidPageScopedToken_KeepsIdentity()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var tokenGuid = Guid.NewGuid();
        rockContext.Set<PersonToken>().Add( new PersonToken { Id = 7, Guid = tokenGuid, PersonAliasId = 200, PageId = 42 } );
        var session = SeedUserTokenSession( rockContext, tokenGuid );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( session );

        new AuthenticateAttribute().OnAuthorization( BuildCookieActionContext( requestContext ) );

        Assert.AreEqual( session.Guid, requestContext.PersonSession?.Guid );
        Assert.AreEqual( 100, requestContext.CurrentPerson?.Id );
        Assert.IsTrue( session.IsActive );
        Assert.AreEqual( RequestSignInKind.PersonToken, requestContext.SignIn.Kind );
    }

    /// <summary>
    /// Seeds a person and an active <see cref="PersonSessionCreationSource.UserToken"/>
    /// session pointing at <paramref name="tokenGuid"/>.
    /// </summary>
    private static PersonSession SeedUserTokenSession( RockContext rockContext, Guid tokenGuid )
    {
        var person = new Person { Id = 100, FirstName = "Ted", LastName = "Decker", PrimaryAliasId = 200 };
        var personAlias = new PersonAlias { Id = 200, PersonId = 100, AliasPersonId = 100, Person = person, Guid = Guid.NewGuid() };

        var session = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            PersonAlias = personAlias,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        session.SetAdditionalSettings( new Rock.Security.PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = tokenGuid,
        } );

        rockContext.Set<Person>().Add( person );
        rockContext.Set<PersonAlias>().Add( personAlias );
        rockContext.Set<PersonSession>().Add( session );

        return session;
    }

    /// <summary>
    /// Builds an <see cref="HttpActionContext"/> for a cookie-authenticated
    /// request: no credentials on the URL, with the session already resolved
    /// onto <paramref name="requestContext"/> as the pipeline does.
    /// </summary>
    private static HttpActionContext BuildCookieActionContext( RockRequestContext requestContext )
    {
        var accessor = new TestRockRequestContextAccessor { RockRequestContext = requestContext };
        var serviceProvider = new TestServiceProvider( accessor );

        var request = new HttpRequestMessage
        {
            RequestUri = new Uri( "http://localhost/api/v2/controls/campuspickergetcampuses" )
        };
        request.Properties["RockServiceProvider"] = serviceProvider;

        return new HttpActionContext
        {
            ControllerContext = new HttpControllerContext
            {
                Request = request,
                RequestContext = new HttpRequestContext()
            }
        };
    }

    /// <summary>
    /// Builds an <see cref="HttpActionContext"/> for an <c>?apikey=</c> request,
    /// wiring the same IServiceProvider -&gt; IRockRequestContextAccessor lookup the
    /// filter uses in production. No PersonSession / principal is pre-set so the
    /// cookie and OIDC branches fall through to the API-key branch.
    /// </summary>
    private static HttpActionContext BuildApiKeyActionContext( RockRequestContext requestContext, string apiKey )
    {
        var accessor = new TestRockRequestContextAccessor { RockRequestContext = requestContext };
        var serviceProvider = new TestServiceProvider( accessor );

        var request = new HttpRequestMessage
        {
            RequestUri = new Uri( $"http://localhost/api/v2/models/people?apikey={apiKey}" )
        };
        request.Properties["RockServiceProvider"] = serviceProvider;

        return new HttpActionContext
        {
            ControllerContext = new HttpControllerContext
            {
                Request = request,
                RequestContext = new HttpRequestContext()
            }
        };
    }

    /// <summary>
    /// Minimal <see cref="IRockRequestContextAccessor"/> returning a preset context.
    /// </summary>
    private sealed class TestRockRequestContextAccessor : IRockRequestContextAccessor
    {
        public RockRequestContext RockRequestContext { get; set; }
    }

    /// <summary>
    /// Minimal <see cref="IServiceProvider"/> resolving only the
    /// <see cref="IRockRequestContextAccessor"/> the filter asks for.
    /// </summary>
    private sealed class TestServiceProvider : IServiceProvider
    {
        private readonly IRockRequestContextAccessor _accessor;

        public TestServiceProvider( IRockRequestContextAccessor accessor )
        {
            _accessor = accessor;
        }

        public object GetService( Type serviceType )
        {
            if ( serviceType == typeof( IRockRequestContextAccessor ) )
            {
                return _accessor;
            }

            return null;
        }
    }
}
