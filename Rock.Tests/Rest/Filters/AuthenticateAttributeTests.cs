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
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

#if NETFRAMEWORK
using System.Net.Http;
using System.ServiceModel.Channels;
using System.Web.Http.Controllers;
#else
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

using HttpActionContext = Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext;
#endif

using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Rest;
using Rock.Rest.Filters;
using Rock.Rest.Jwt;
using Rock.Security;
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
    }

    /// <summary>
    /// PIN logins identify a person for low-trust uses such as check-in, so
    /// they cannot use the REST API however they signed in.
    /// </summary>
    [TestMethod]
    [DataRow( "cookie" )]
    [DataRow( "apikey" )]
    [DataRow( "jwt" )]
    public void OnAuthorization_PinLogin_IsUnauthorized( string source )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        ActivatePinAuthentication();
        var userLogin = SeedUserLogin( rockContext, typeof( Rock.Security.Authentication.PINAuthentication ) );
        var requestContext = new RockRequestContext();
        HttpActionContext actionContext;

        if ( source == "cookie" )
        {
            requestContext.SetPersonSession( new PersonSession { Id = 31, IsActive = true, UserLogin = userLogin } );
            actionContext = BuildCookieActionContext( requestContext );
        }
        else if ( source == "apikey" )
        {
            actionContext = BuildApiKeyActionContext( requestContext, "SECRET-API-KEY" );
        }
        else
        {
            actionContext = BuildActionContext( requestContext, string.Empty, headerName: HeaderTokens.JWT, headerValue: SeedJwt( rockContext, "ted" ) );
        }

        new AuthenticateAttribute().OnAuthorization( actionContext );

        Assert.AreEqual( 401, GetStatusCode( actionContext ) );
    }

    /// <summary>
    /// The <c>Authorization-Token</c> header is the other way to send an API key.
    /// </summary>
    [TestMethod]
    [DataRow( "SECRET-API-KEY", 100 )]
    [DataRow( "WRONG-API-KEY", null )]
    public void OnAuthorization_ApiKeyHeader_SetsCurrentPerson( string apiKey, int? expectedPersonId )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        SeedUserLogin( scope.App.CreateRockContext(), typeof( Rock.Security.Authentication.Database ) );
        var requestContext = new RockRequestContext();
        var actionContext = BuildActionContext( requestContext, string.Empty, headerName: HeaderTokens.AuthorizationToken, headerValue: apiKey );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        Assert.IsNull( GetStatusCode( actionContext ) );
        Assert.AreEqual( expectedPersonId, requestContext.CurrentPerson?.Id );
    }

    /// <summary>
    /// An API key made for MCP only works on endpoints that accept the MCP scope.
    /// </summary>
    [TestMethod]
    [DataRow( nameof( TestActions.Normal ), null )]
    [DataRow( nameof( TestActions.Mcp ), 100 )]
    public void OnAuthorization_McpApiKey_OnlyWorksOnMcpActions( string actionName, int? expectedPersonId )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var userLogin = SeedUserLogin( scope.App.CreateRockContext(), typeof( Rock.Security.Authentication.Database ) );
        userLogin.ApiKeyPurpose = ApiKeyPurpose.Mcp;
        var requestContext = new RockRequestContext();

        new AuthenticateAttribute().OnAuthorization( BuildActionContext( requestContext, "?apikey=SECRET-API-KEY", actionName ) );

        Assert.AreEqual( expectedPersonId, requestContext.CurrentPerson?.Id );
    }

    /// <summary>
    /// A locked out login cannot be used from an API key or a JSON Web Token.
    /// </summary>
    [TestMethod]
    [DataRow( false, false, 100 )]
    [DataRow( false, true, null )]
    [DataRow( true, false, 100 )]
    [DataRow( true, true, null )]
    public void OnAuthorization_LockedOutLogin_LeavesRequestAnonymous( bool isJwt, bool isLockedOut, int? expectedPersonId )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var userLogin = SeedUserLogin( rockContext, typeof( Rock.Security.Authentication.Database ) );
        userLogin.IsLockedOut = isLockedOut;
        var requestContext = new RockRequestContext();
        var actionContext = isJwt
            ? BuildActionContext( requestContext, string.Empty, headerName: HeaderTokens.JWT, headerValue: SeedJwt( rockContext, "ted" ) )
            : BuildApiKeyActionContext( requestContext, "SECRET-API-KEY" );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        var expectedUserName = isLockedOut ? string.Empty : userLogin.UserName;

        Assert.IsNull( GetStatusCode( actionContext ) );
        Assert.AreEqual( expectedPersonId, requestContext.CurrentPerson?.Id );
        Assert.AreEqual( expectedUserName, GetUserName( actionContext ) );
    }

    /// <summary>
    /// A JSON Web Token can match a person by search key instead of by login.
    /// </summary>
    [TestMethod]
    [DataRow( "ted-key", 100 )]
    [DataRow( "other-key", null )]
    public void OnAuthorization_JwtForPersonSearchKey_SetsPersonWithoutLogin( string subject, int? expectedPersonId )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedUserLogin( rockContext, typeof( Rock.Security.Authentication.Database ) );
        var headerValue = SeedJwt( rockContext, subject );

        // Make the provider match people by a type of search key.
        var searchType = new DefinedValue { Id = 902, Guid = Guid.NewGuid(), DefinedTypeId = 950, Value = "Test Key", IsActive = true };
        rockContext.Set<DefinedValue>().Add( searchType );
        rockContext.Set<Rock.Model.Attribute>().Add( new Rock.Model.Attribute { Id = 960, Guid = SystemGuid.Attribute.DEFINED_VALUE_JWT_SEARCH_KEY.AsGuid(), Key = "SearchKey", Name = "Search Key" } );
        rockContext.Set<PersonSearchKey>().Add( new PersonSearchKey
        {
            Id = 970,
            SearchTypeValueId = 902,
            SearchValue = "ted-key",
            PersonAliasId = 200,
            PersonAlias = rockContext.Set<PersonAlias>().Single( a => a.Id == 200 )
        } );
        DefinedTypeCache.Get( SystemGuid.DefinedType.JWT_CONFIGURATION ).DefinedValues.Single().AttributeValues = new Dictionary<string, AttributeValueCache>
        {
            ["SearchKey"] = new AttributeValueCache { Value = searchType.Guid.ToString() }
        };

        var requestContext = new RockRequestContext();
        var actionContext = BuildActionContext( requestContext, string.Empty, headerName: HeaderTokens.JWT, headerValue: headerValue );

        new AuthenticateAttribute().OnAuthorization( actionContext );

#if NETFRAMEWORK
        actionContext.Request.Properties.TryGetValue( "Person", out var person );
#else
        var person = requestContext.CurrentPerson;
#endif

        Assert.IsNull( GetStatusCode( actionContext ) );
        Assert.AreEqual( expectedPersonId, ( person as Person )?.Id );
        Assert.IsNull( requestContext.CurrentUser );
    }

    /// <summary>
    /// A token that is not valid is ignored instead of failing the request.
    /// </summary>
    [TestMethod]
    public void OnAuthorization_MalformedJwt_LeavesRequestAnonymous()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedUserLogin( rockContext, typeof( Rock.Security.Authentication.Database ) );
        SeedJwt( rockContext, "ted" );
        var requestContext = new RockRequestContext();
        var actionContext = BuildActionContext( requestContext, string.Empty, headerName: HeaderTokens.JWT, headerValue: "Bearer not-a-token" );

        new AuthenticateAttribute().OnAuthorization( actionContext );

        Assert.IsNull( GetStatusCode( actionContext ) );
        Assert.IsNull( requestContext.CurrentPerson );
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
        return BuildActionContext( requestContext, string.Empty );
    }

    /// <summary>
    /// Builds an <see cref="HttpActionContext"/> for an <c>?apikey=</c> request.
    /// No PersonSession / principal is pre-set so the cookie and OIDC branches
    /// fall through to the API-key branch.
    /// </summary>
    private static HttpActionContext BuildApiKeyActionContext( RockRequestContext requestContext, string apiKey )
    {
        return BuildActionContext( requestContext, $"?apikey={apiKey}" );
    }

    /// <summary>
    /// Builds an <see cref="HttpActionContext"/>, wiring the same
    /// IServiceProvider -&gt; IRockRequestContextAccessor lookup the filter uses
    /// in production.
    /// </summary>
    /// <param name="requestContext">The context the filter should find.</param>
    /// <param name="query">The query string, including the question mark.</param>
    /// <param name="actionName">The method of <see cref="TestActions"/> being requested.</param>
    /// <param name="headerName">The name of a header to send, or <c>null</c>.</param>
    /// <param name="headerValue">The value of the header.</param>
    /// <returns>The context to pass to the filter.</returns>
    private static HttpActionContext BuildActionContext( RockRequestContext requestContext, string query, string actionName = nameof( TestActions.Normal ), string headerName = null, string headerValue = null )
    {
        var accessor = new TestRockRequestContextAccessor { RockRequestContext = requestContext };
        var serviceProvider = new TestServiceProvider( accessor );
        var method = typeof( TestActions ).GetMethod( actionName );

#if NETFRAMEWORK
        var request = new HttpRequestMessage
        {
            RequestUri = new Uri( $"http://localhost/api/v2/models/people{query}" )
        };
        request.Properties["RockServiceProvider"] = serviceProvider;

        if ( headerName != null )
        {
            request.Headers.TryAddWithoutValidation( headerName, headerValue );
        }

        return new HttpActionContext
        {
            ActionDescriptor = new ReflectedHttpActionDescriptor { MethodInfo = method },
            ControllerContext = new HttpControllerContext
            {
                Request = request,
                RequestContext = new HttpRequestContext()
            }
        };
#else
        var httpContext = new DefaultHttpContext { RequestServices = serviceProvider };

        httpContext.Request.QueryString = new QueryString( query );

        if ( headerName != null )
        {
            httpContext.Request.Headers[headerName] = headerValue;
        }

        var actionContext = new ActionContext( httpContext, new RouteData(), new ControllerActionDescriptor { MethodInfo = method } );

        return new HttpActionContext( actionContext, Array.Empty<IFilterMetadata>() );
#endif
    }

    /// <summary>
    /// Gets the status code the filter stopped the request with.
    /// </summary>
    /// <param name="actionContext">The context that was passed to the filter.</param>
    /// <returns>The status code, or <c>null</c> if the request can continue.</returns>
    private static int? GetStatusCode( HttpActionContext actionContext )
    {
#if NETFRAMEWORK
        return ( int? ) actionContext.Response?.StatusCode;
#else
        return ( actionContext.Result as StatusCodeResult )?.StatusCode;
#endif
    }

    /// <summary>
    /// Gets the name of the user the filter signed the request in as.
    /// </summary>
    /// <param name="actionContext">The context that was passed to the filter.</param>
    /// <returns>The user name, or an empty string if the request is anonymous.</returns>
    private static string GetUserName( HttpActionContext actionContext )
    {
#if NETFRAMEWORK
        return actionContext.Request.GetUserPrincipal()?.Identity.Name ?? string.Empty;
#else
        return actionContext.HttpContext.User.Identity?.Name ?? string.Empty;
#endif
    }

    /// <summary>
    /// Makes the PIN authentication component active for the test.
    /// </summary>
    private static void ActivatePinAuthentication()
    {
        // Work around a bug in the way component attributes are initialized
        // since we don't have save hooks to clear the cache.
        EntityTypeAttributesCache.Clear();

        var component = AuthenticationContainer.Instance.Components.Values
            .Select( v => v.Value )
            .OfType<Rock.Security.Authentication.PINAuthentication>()
            .First();

        component.AttributeValues = new Dictionary<string, AttributeValueCache>
        {
            ["Active"] = new AttributeValueCache { Value = "True" }
        };
    }

    /// <summary>
    /// Adds a person with a login.
    /// </summary>
    /// <param name="rockContext">The mocked database context.</param>
    /// <param name="authenticationType">The authentication component of the login.</param>
    /// <returns>The new login, which has the API key <c>SECRET-API-KEY</c>.</returns>
    private static UserLogin SeedUserLogin( RockContext rockContext, Type authenticationType )
    {
        var person = new Person { Id = 100, FirstName = "Ted", LastName = "Decker", PrimaryAliasId = 200, RecordTypeValueId = 1, RecordStatusValueId = 3 };
        var userLogin = new UserLogin
        {
            Id = 52,
            UserName = "AUTH0_ted",
            ApiKey = "SECRET-API-KEY",
            EntityTypeId = EntityTypeCache.Get( authenticationType ).Id,
            PersonId = 100,
            Person = person,
            IsConfirmed = true,
            IsLockedOut = false
        };

        rockContext.Set<Person>().Add( person );
        rockContext.Set<PersonAlias>().Add( new PersonAlias { Id = 200, PersonId = 100, AliasPersonId = 100, Person = person, Guid = Guid.NewGuid() } );
        rockContext.Set<UserLogin>().Add( userLogin );

        return userLogin;
    }

    /// <summary>
    /// Trusts a JSON Web Token provider and creates a token from it.
    /// </summary>
    /// <param name="rockContext">The mocked database context.</param>
    /// <param name="subject">The subject of the token.</param>
    /// <returns>The value for the JWT header.</returns>
    private static string SeedJwt( RockContext rockContext, string subject )
    {
        // The configurations are cached by address for the life of the process.
        var address = $"https://{Guid.NewGuid()}.example/.well-known/openid-configuration";
        var signingKey = new SymmetricSecurityKey( Encoding.UTF8.GetBytes( Guid.NewGuid().ToString() + Guid.NewGuid().ToString() ) );
        var definedType = new DefinedType { Id = 900, Guid = SystemGuid.DefinedType.JWT_CONFIGURATION.AsGuid(), Name = "JWT", IsActive = true };

        rockContext.Set<DefinedType>().Add( definedType );
        rockContext.Set<DefinedValue>().Add( new DefinedValue { Id = 901, Guid = Guid.NewGuid(), DefinedTypeId = 900, DefinedType = definedType, Value = address, IsActive = true } );

        // Provide the signing key without downloading it.
        var cacheField = typeof( JwtHelper ).GetField( "_configurationManagerCache", BindingFlags.NonPublic | BindingFlags.Static );
        var cache = ( ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> ) cacheField.GetValue( null );
        cache[address] = new ConfigurationManager<OpenIdConnectConfiguration>( address, new TestConfigurationRetriever( signingKey ), new HttpDocumentRetriever() );

        var token = new JwtSecurityToken(
            claims: new[] { new Claim( "sub", subject ) },
            expires: DateTime.UtcNow.AddDays( 2 ),
            signingCredentials: new SigningCredentials( signingKey, SecurityAlgorithms.HmacSha256 ) );

        return $"{HeaderTokens.JwtPrefix}{new JwtSecurityTokenHandler().WriteToken( token )}";
    }

    /// <summary>
    /// Methods that stand in for API endpoints.
    /// </summary>
    private sealed class TestActions
    {
        /// <summary>
        /// An endpoint that does not accept MCP keys.
        /// </summary>
        public void Normal()
        {
        }

        /// <summary>
        /// An endpoint that accepts MCP keys.
        /// </summary>
        [RequiredScope( "mcp:invoke" )]
        public void Mcp()
        {
        }
    }

    /// <summary>
    /// Provides the signing key of a token provider without a web request.
    /// </summary>
    private sealed class TestConfigurationRetriever : IConfigurationRetriever<OpenIdConnectConfiguration>
    {
        private readonly SecurityKey _signingKey;

        public TestConfigurationRetriever( SecurityKey signingKey )
        {
            _signingKey = signingKey;
        }

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync( string address, IDocumentRetriever retriever, CancellationToken cancel )
        {
            var configuration = new OpenIdConnectConfiguration();

            configuration.SigningKeys.Add( _signingKey );

            return Task.FromResult( configuration );
        }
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
