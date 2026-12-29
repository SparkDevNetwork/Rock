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
#if REVIEW_NETFRAMEWORK

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Http;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Integration.TestFramework;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Utility.HtmlSanitization;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;

namespace Rock.Tests.Integration.Rest;

/// <summary>
/// Sends real requests to the v2 People POST endpoint to test that the phone
/// numbers of the person are saved and used to find an existing person.
/// </summary>
[TestClass]
public class PeoplePostItemTests : DatabaseTestsBase
{
    // Random so that a known key is never left behind in a database.
    private static readonly string ApiKey = Guid.NewGuid().ToString();

    /// <summary>
    /// The app that handles the requests of every test in the class.
    /// </summary>
    private static RockApp _requestApp;

    /// <summary>
    /// Sends requests to the Web API that every test in the class shares.
    /// </summary>
    private static HttpClient _client;

    private RockApp _originalApp;
    private RockHttpSimulator _simulator;

    #region Setup

    /// <summary>
    /// Starts the Web API that every test in the class shares.
    /// </summary>
    /// <param name="context">The context of the first test that will be run.</param>
    [ClassInitialize]
    public static void StartWebApi( TestContext context )
    {
        /*
            12/26/2026 - CLAUDE

            The first request to a new Web API takes about 15 seconds, so the
            tests share one.
            Register() keeps the RockApp that is current when it is called, so
            the app is shared too. This only works while every test in the class
            uses the same database. An isolated test gets a new RockApp, and
            requests would still use the old one.

            Reason: A new Web API for each test was most of the time this class took.
        */
        var originalApp = RockApp.Current;

        _requestApp = CreateRequestApp( originalApp );
        RockApp.Current = _requestApp;

        try
        {
            using var simulator = SimulateRequest();

            var configuration = new HttpConfiguration();

            /*
                12/23/2026 - CLAUDE

                The v1 routes use System.Web constraints that only work inside IIS,
                so Register() throws when it gets to them. The filters, services and
                formatters are all registered before that, and the v2 endpoints only
                need the attribute routes.

                Reason: Test the real request pipeline without IIS.
            */
            Assert.ThrowsExactly<InvalidOperationException>( () => Rock.Rest.WebApiConfig.Register( configuration ) );
            configuration.MapHttpAttributeRoutes();
            configuration.MessageHandlers.Insert( 0, new RequestSetupHandler( configuration ) );

            _client = new HttpClient( new HttpServer( configuration ) );
            _client.DefaultRequestHeaders.Add( "Authorization-Token", ApiKey );
        }
        finally
        {
            RockApp.Current = originalApp;
        }
    }

    /// <summary>
    /// Stops the shared Web API.
    /// </summary>
    [ClassCleanup]
    public static void StopWebApi()
    {
        _client?.Dispose();
        _client = null;
        _requestApp = null;
    }

    [TestInitialize]
    public void Initialize()
    {
        _originalApp = RockApp.Current;

        RockApp.Current = _requestApp;

        _simulator = SimulateRequest();
        RequestSetupHandler.CurrentHttpContext = HttpContext.Current;
        Thread.CurrentPrincipal = new GenericPrincipal( new GenericIdentity( string.Empty ), null );

        AllowApiKey();
    }

    [TestCleanup]
    public void Cleanup()
    {
        RequestSetupHandler.CurrentHttpContext = null;
        _simulator?.Dispose();
        RockApp.Current = _originalApp;
    }

    #endregion

    [TestMethod]
    public async Task PostItem_SavesPhoneNumbersAndMatchesOnMobile()
    {
        // A PersonId or IsSystem sent by the client must not be used.
        var created = await PostPersonAsync( "Alpha", $@"""phoneNumbers"":[{{""countryCode"":""+1"",""number"":""(602) 555-0142"",""numberTypeValueId"":{MobileTypeId},""isMessagingEnabled"":true,""isMessagingOptedOut"":true,""isSystem"":true,""personId"":1}}]" );
        Assert.AreEqual( HttpStatusCode.Created, created.StatusCode );

        using var rockContext = new RockContext();
        var phoneNumber = new PhoneNumberService( rockContext ).Queryable().Single( n => n.PersonId == created.Id );
        Assert.AreEqual( "6025550142", phoneNumber.Number );
        Assert.AreEqual( "1", phoneNumber.CountryCode );
        Assert.AreEqual( MobileTypeId, phoneNumber.NumberTypeValueId );
        Assert.IsTrue( phoneNumber.IsMessagingEnabled );
        Assert.IsTrue( phoneNumber.IsMessagingOptedOut );
        Assert.IsFalse( phoneNumber.IsSystem );

        var matched = await PostPersonAsync( "Alpha", $@"""phoneNumbers"":[{{""number"":""6025550142"",""numberTypeValueId"":{MobileTypeId}}}]" );
        Assert.AreEqual( HttpStatusCode.OK, matched.StatusCode );
        Assert.AreEqual( created.Id, matched.Id );
    }

    [TestMethod]
    public async Task PostItem_MatchesMobileThatIncludesCountryCode()
    {
        var created = await PostPersonAsync( "Foxtrot", $@"""phoneNumbers"":[{{""number"":""+16025550143"",""numberTypeValueId"":{MobileTypeId}}}]" );
        Assert.AreEqual( HttpStatusCode.Created, created.StatusCode );

        using var rockContext = new RockContext();
        var phoneNumber = new PhoneNumberService( rockContext ).Queryable().Single( n => n.PersonId == created.Id );
        Assert.AreEqual( "6025550143", phoneNumber.Number );
        Assert.AreEqual( "1", phoneNumber.CountryCode );

        foreach ( var number in new[] { "6025550143", "+16025550143", "+1 (602) 555-0143", "1-602-555-0143" } )
        {
            var matched = await PostPersonAsync( "Foxtrot", $@"""phoneNumbers"":[{{""number"":""{number}"",""numberTypeValueId"":{MobileTypeId}}}]" );
            Assert.AreEqual( HttpStatusCode.OK, matched.StatusCode, number );
            Assert.AreEqual( created.Id, matched.Id, number );
        }

        // The same digits in another country belong to someone else.
        var otherCountry = await PostPersonAsync( "Foxtrot", $@"""phoneNumbers"":[{{""number"":""6025550143"",""countryCode"":""44"",""numberTypeValueId"":{MobileTypeId}}}]" );
        Assert.AreEqual( HttpStatusCode.Created, otherCountry.StatusCode );
    }

    [TestMethod]
    public async Task PostItem_IgnoresPhoneNumbersWithoutDigits()
    {
        var created = await PostPersonAsync( "Golf", $@"""phoneNumbers"":[{{""number"":""N/A"",""numberTypeValueId"":{MobileTypeId}}},{{""number"":""+1"",""numberTypeValueId"":{MobileTypeId}}},{{""number"":""6025550144""}}]" );

        Assert.AreEqual( HttpStatusCode.Created, created.StatusCode );

        using var rockContext = new RockContext();
        var phoneNumber = new PhoneNumberService( rockContext ).Queryable().Single( n => n.PersonId == created.Id );
        Assert.AreEqual( "6025550144", phoneNumber.Number );
    }

    [TestMethod]
    public async Task PostItem_RejectsInvalidPhoneNumbers()
    {
        var connectionStatusId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_MEMBER.AsGuid() ).Value;
        var invalidPhoneNumbers = new[]
        {
            @"""number"":""6025550145"",""numberTypeValueId"":99999999",
            $@"""number"":""6025550145"",""numberTypeValueId"":{connectionStatusId}",
            @"""number"":""602555014560255501456""",
            @"""number"":""6025550145"",""countryCode"":""+1234"""
        };

        foreach ( var phoneNumber in invalidPhoneNumbers )
        {
            var response = await SendPersonAsync( "Hotel", $@"""phoneNumbers"":[{{{phoneNumber}}}]" );
            Assert.AreEqual( HttpStatusCode.BadRequest, response.StatusCode, phoneNumber );
        }
    }

    [TestMethod]
    public async Task PostItem_DoesNotSaveLogins()
    {
        var created = await PostPersonAsync( "Bravo", @"""users"":[{""userName"":""intruder"",""entityTypeId"":1}]" );

        Assert.AreEqual( HttpStatusCode.Created, created.StatusCode );

        using var rockContext = new RockContext();
        Assert.IsFalse( new UserLoginService( rockContext ).Queryable().Any( u => u.PersonId == created.Id || u.UserName == "intruder" ) );
    }

    [TestMethod]
    public async Task PostItem_AcceptsMissingPhoneNumbers()
    {
        var nullList = await PostPersonAsync( "Charlie", @"""phoneNumbers"":null" );
        var emptyList = await PostPersonAsync( "Delta", @"""phoneNumbers"":[]" );
        var nullItem = await PostPersonAsync( "Echo", @"""phoneNumbers"":[null]" );

        Assert.AreEqual( HttpStatusCode.Created, nullList.StatusCode );
        Assert.AreEqual( HttpStatusCode.Created, emptyList.StatusCode );
        Assert.AreEqual( HttpStatusCode.Created, nullItem.StatusCode );
    }

    #region Support Methods

    /// <summary>
    /// The identifier of the mobile phone type.
    /// </summary>
    private static int MobileTypeId => DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE.AsGuid() ).Value;

    /// <summary>
    /// Sends a person to the endpoint.
    /// </summary>
    /// <param name="firstName">The first name of the person.</param>
    /// <param name="json">The other JSON properties to send.</param>
    /// <returns>The response.</returns>
    private Task<HttpResponseMessage> SendPersonAsync( string firstName, string json )
    {
        var body = $@"{{""isSystem"":false,""gender"":0,""emailPreference"":0,""communicationPreference"":0,""firstName"":""{firstName}"",""lastName"":""Posttest"",{json}}}";

        return _client.PostAsync( "http://localhost/api/v2/models/people", new StringContent( body, Encoding.UTF8, "application/json" ) );
    }

    /// <summary>
    /// Posts a person to the endpoint and expects it to succeed.
    /// </summary>
    /// <param name="firstName">The first name of the person.</param>
    /// <param name="json">The other JSON properties to send.</param>
    /// <returns>The status code and the identifier of the person in the response.</returns>
    private async Task<(HttpStatusCode StatusCode, int? Id)> PostPersonAsync( string firstName, string json )
    {
        var response = await SendPersonAsync( firstName, json );
        var content = await response.Content.ReadAsStringAsync();

        Assert.IsTrue( response.IsSuccessStatusCode, content );

        return (response.StatusCode, JObject.Parse( content ).Value<int?>( "id" ));
    }

    /// <summary>
    /// Sets up a simulated request, which also sets HttpContext.Current.
    /// </summary>
    /// <returns>The simulator, which must be disposed to end the request.</returns>
    private static RockHttpSimulator SimulateRequest()
    {
        var simulator = new RockHttpSimulator( "/", AppDomain.CurrentDomain.BaseDirectory );
        simulator.SimulateRequest( new Uri( "http://localhost/" ) );

        return simulator;
    }

    /// <summary>
    /// Lets the API key find and create people.
    /// </summary>
    private static void AllowApiKey()
    {
        using var rockContext = new RockContext();

        var login = new UserLoginService( rockContext ).GetByUserName( "admin" );
        login.ApiKey = ApiKey;

        var actionGuid = "8bb61c8b-4db9-5dc1-ad74-bac74224d556".AsGuid();
        var action = new RestActionService( rockContext ).Get( actionGuid );

        if ( action == null )
        {
            action = new RestAction
            {
                Controller = new RestController { Name = "People", ClassName = "Rock.Rest.v2.Models.PeopleController" },
                ApiId = "POSTapi/v2/models/people",
                Path = "api/v2/models/people",
                Method = "POST",
                Guid = actionGuid
            };
            new RestActionService( rockContext ).Add( action );
        }

        rockContext.SaveChanges();

        Authorization.AllowPerson( action, Authorization.EXECUTE_UNRESTRICTED_READ, login.Person, rockContext );
        Authorization.AllowPerson( action, Authorization.EXECUTE_UNRESTRICTED_WRITE, login.Person, rockContext );
    }

    /// <summary>
    /// Creates an app that has the services an API request needs in addition to
    /// those the test framework provides.
    /// </summary>
    /// <param name="app">The app created by the test framework.</param>
    /// <returns>The new app.</returns>
    private static RockApp CreateRequestApp( RockApp app )
    {
        var services = new ServiceCollection();

        services.AddSingleton( app.GetRequiredService<IConnectionStringProvider>() );
        services.AddSingleton( app.GetRequiredService<IInitializationSettings>() );
        services.AddSingleton( app.GetRequiredService<IDatabaseConfiguration>() );
        services.AddSingleton( app.GetRequiredService<IUserAgentParser>() );
        services.AddSingleton( app.GetRequiredService<IHostingSettings>() );
        services.AddSingleton( app.GetRequiredService<IHtmlAllowListSanitizer>() );
        services.AddSingleton( app.GetRequiredService<IRockContextFactory>() );
        services.AddSingleton( app.GetRequiredService<IBusMessageSink>() );
        services.AddSingleton( app.GetRequiredService<IExceptionLogSink>() );
        services.AddSingleton<IRockRequestContextAccessor, RockRequestContextAccessor>();
        services.AddScoped<RockContext>();

        return new RockApp( services.BuildServiceProvider() );
    }

    /// <summary>
    /// Prepares each request before the other handlers run. This finds the
    /// route, which is what IIS does, and attaches the request context, which
    /// is what Application_BeginRequest and Application_EndRequest do.
    /// </summary>
    private sealed class RequestSetupHandler : DelegatingHandler
    {
        private readonly HttpConfiguration _configuration;

        /// <summary>
        /// The context of the current test. HttpContext.Current is lost after an
        /// await, so keep our own reference.
        /// </summary>
        public static HttpContext CurrentHttpContext { get; set; }

        public RequestSetupHandler( HttpConfiguration configuration )
        {
            _configuration = configuration;
        }

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
        {
            request.SetRouteData( _configuration.Routes.GetRouteData( request ) );

            var httpContext = CurrentHttpContext;
            RockRequestContext.AttachToCurrentRequest( httpContext );

            try
            {
                return await base.SendAsync( request, cancellationToken );
            }
            finally
            {
                RockRequestContext.DetachFromCurrentRequest( httpContext );
            }
        }
    }

    #endregion
}
#endif
