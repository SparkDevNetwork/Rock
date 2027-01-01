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
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Hosting;
using System.Web.Http;
using System.Web.Http.Dispatcher;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Enums.Net;
using Rock.Enums.Security;
using Rock.Logging;
using Rock.Model;
using Rock.Net;
using Rock.Rest.v2;
using Rock.Security;
using Rock.SystemKey;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Tests.Communication.Chat.Platform.Session
{
    /// <summary>
    /// The desktop may only inherit a real, still usable browser login.
    /// </summary>
    [TestClass]
    public class ChatDesktopSignInTests
    {
        private static readonly string _state = new string( 'S', 42 ) + "A";
        private static readonly string _challenge = new string( 'C', 42 ) + "A";

        private readonly SecuritySettings _settings = new SecuritySettings();
        private readonly PersonSession _browser = new PersonSession
        {
            CreationSource = PersonSessionCreationSource.Component,
            UserLoginId = 12,
            UserLogin = new UserLogin { Id = 12, PersonId = 3, EntityTypeId = 4, UserName = "test", IsConfirmed = true },
            PersonAlias = new PersonAlias { PersonId = 3, Person = new Person { Id = 3 } },
            IssuedDateTime = RockDateTime.Now.AddHours( -2 )
        };

        private sealed class Browser : RockRequestContext
        {
            internal Browser( TrackingResponseContext response ) : base( response )
            {
                RequestUri = new Uri( "https://church.example/chat" );
                QueryString["DesktopRequest"] = StartedRequest( DateTime.UtcNow.AddSeconds( 60 ) );
            }

            internal void UseClient( HttpRequest request )
            {
                ClientInformation = new ClientInformation( request );
            }
        }

        private sealed class SecureRequest : SimpleWorkerRequest
        {
            internal SecureRequest() : base( "/", "C:\\", "chat", string.Empty, TextWriter.Null )
            {
            }

            public override bool IsSecure() => true;
        }

        /// <summary>
        /// One signed-in browser sending real requests through the API's own routes. Cookies
        /// are kept between requests, as a browser keeps them.
        /// </summary>
        private sealed class Site : IDisposable, IServiceProvider, IRockRequestContextAccessor, IHttpControllerTypeResolver, ILoggerFactory, ILogger
        {
            private readonly TestHelper.RockAppScope _scope = TestHelper.CreateScopedRockApp();
            private readonly ILoggerFactory _rockLogger = RockLogger.LoggerFactory;
            private readonly HttpMessageInvoker _client;

            internal TrackingResponseContext Response { get; } = new TrackingResponseContext();
            internal Browser Browser { get; }
            internal List<string> Logged { get; } = new List<string>();
            public RockRequestContext RockRequestContext => Browser;

            internal Site( PersonSession session, string chatSettings = null )
            {
                RockCache.AddOrUpdate( SecuritySettingsService.SecuritySettingsCacheKey, new SecuritySettings() );
                SetRockLogger( this );
                Browser = new Browser( Response );
                Browser.UseClient( new HttpContext( new SecureRequest() ).Request );
                Browser.SetPersonSession( session );

                var config = new HttpConfiguration { IncludeErrorDetailPolicy = IncludeErrorDetailPolicy.Always };
                config.Services.Replace( typeof( IHttpControllerTypeResolver ), this );
                config.MapHttpAttributeRoutes();
                _client = new HttpMessageInvoker( new HttpServer( config ) );
                SystemSettings.Remove();
                if ( chatSettings != null )
                {
                    _scope.App.CreateRockContext().Set<Rock.Model.Attribute>().Add( new Rock.Model.Attribute
                    {
                        Id = 1,
                        EntityTypeQualifierColumn = Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER,
                        EntityTypeQualifierValue = string.Empty,
                        Key = SystemSetting.CHAT_PLATFORM_CONFIGURATION,
                        Name = SystemSetting.CHAT_PLATFORM_CONFIGURATION,
                        DefaultValue = chatSettings,
                        Guid = Guid.NewGuid(),
                        Categories = new List<Category>(),
                        AttributeQualifiers = new List<AttributeQualifier>()
                    } );
                }
            }

            /// <summary>
            /// The app's own call, before it opens the browser.
            /// </summary>
            internal Task<HttpResponseMessage> Start( string body, string origin = null, string type = "application/json" )
            {
                var content = new StringContent( body, Encoding.UTF8, type );
                return Send( HttpMethod.Post, "/api/v2/chat/desktop/start", content, null, null, null, null, origin );
            }

            /// <summary>
            /// The app's request, then the approval page. Returns the token in its form.
            /// </summary>
            internal async Task<string> Approve( bool isTest = false )
            {
                var answer = await Start( StartBody( isTest: isTest ) );
                Assert.AreEqual( HttpStatusCode.OK, answer.StatusCode );
                Browser.QueryString["DesktopRequest"] = await RequestIn( answer );
                ChatDesktopSignInHelper.Begin( Browser );
                var id = Peek( KeepCookies().Single().Value, "Request" )["Id"].ToObject<Guid>().ToString( "N" );
                return ChatDesktopSignInHelper.Approval( Browser, id ).DesktopRequestToken;
            }

            internal Task<HttpResponseMessage> Press( string token, string site = "same-origin", string mode = "navigate", string dest = "document" )
            {
                var form = new FormUrlEncodedContent( new Dictionary<string, string> { ["RequestToken"] = token } );
                return Send( HttpMethod.Post, "/api/v2/chat/desktop/open", form, site, mode, dest, null, "https://church.example" );
            }

            internal Task<HttpResponseMessage> Launch( string site = "same-origin", string mode = "navigate", string dest = "document", string purpose = null )
            {
                return Send( HttpMethod.Get, "/api/v2/chat/desktop/launch", null, site, mode, dest, purpose );
            }

            private async Task<HttpResponseMessage> Send( HttpMethod method, string path, HttpContent content, string site, string mode, string dest, string purpose = null, string origin = null )
            {
                var request = new HttpRequestMessage( method, "https://church.example" + path ) { Content = content };
                if ( purpose != null )
                {
                    request.Headers.Add( purpose.Split( ':' )[0], purpose.Split( ':' )[1].Trim() );
                }

                request.Properties["RockServiceProvider"] = this;
                if ( origin != null )
                {
                    request.Headers.Add( "Origin", origin );
                }

                if ( site != null )
                {
                    request.Headers.Add( "Sec-Fetch-Site", site );
                    request.Headers.Add( "Sec-Fetch-Mode", mode );
                    request.Headers.Add( "Sec-Fetch-Dest", dest );
                }

                Response.Headers.Clear();
                Response.RemovedCookies.Clear();

                // Outside ASP.NET an await drops the current context.
                HttpContext.Current = new HttpContext( new SecureRequest() );
                var answer = await _client.SendAsync( request, CancellationToken.None );
                Assert.AreEqual( "no-store", Response.Headers["Cache-Control"] );
                Assert.AreEqual( "no-referrer", Response.Headers["Referrer-Policy"] );
                return answer;
            }

            /// <summary>
            /// Keeps what the last answer set, and returns it.
            /// </summary>
            internal List<BrowserCookie> KeepCookies()
            {
                var cookies = Response.AddedCookies.ToList();
                cookies.ForEach( Browser.SetCookie );
                Response.AddedCookies.Clear();
                return cookies;
            }

            private static void SetRockLogger( ILoggerFactory factory )
            {
                typeof( RockLogger ).GetProperty( nameof( RockLogger.LoggerFactory ) ).SetValue( null, factory );
            }

            public void Dispose()
            {
                SetRockLogger( _rockLogger );
                _client?.Dispose();
                HttpContext.Current = null;
                _scope.Dispose();
            }

            public object GetService( Type type ) => type == typeof( IRockRequestContextAccessor ) ? this : null;
            public ICollection<Type> GetControllerTypes( IAssembliesResolver assemblies ) => new[] { typeof( ChatController ) };
            public ILogger CreateLogger( string name ) => this;
            public void AddProvider( ILoggerProvider provider ) { }
            public bool IsEnabled( LogLevel level ) => true;
            public IDisposable BeginScope<TState>( TState state ) => null;
            public void Log<TState>( LogLevel level, EventId id, TState state, Exception exception, Func<TState, Exception, string> format ) => Logged.Add( format( state, exception ) );
        }

        /// <summary>
        /// What Rock seals for the app, as another node of the same church would have sealed it.
        /// </summary>
        private static string StartedRequest( DateTime expires, string purpose = "Start", string origin = "https://church.example" )
        {
            var grant = new Newtonsoft.Json.Linq.JObject { ["State"] = _state, ["Challenge"] = _challenge, ["Origin"] = origin, ["Expires"] = expires };
            return Encryption.EncryptStringForPurpose( grant.ToString(), "Rock.Chat.Desktop." + purpose );
        }

        private static string StartBody( string state = null, string challenge = null, bool isTest = false )
        {
            var body = new Newtonsoft.Json.Linq.JObject { ["state"] = state ?? _state, ["challenge"] = challenge ?? _challenge };
            if ( isTest )
            {
                body["test"] = true;
            }

            return body.ToString();
        }

        private static async Task<string> RequestIn( HttpResponseMessage answer )
        {
            return ( string ) Newtonsoft.Json.Linq.JObject.Parse( await answer.Content.ReadAsStringAsync() )["request"];
        }

        private static Newtonsoft.Json.Linq.JObject Peek( string token, string purpose )
        {
            return Newtonsoft.Json.Linq.JObject.Parse( Encryption.DecryptStringForPurpose( token, "Rock.Chat.Desktop." + purpose ) );
        }

        private static string Code( HttpResponseMessage launched )
        {
            Assert.AreEqual( HttpStatusCode.Redirect, launched.StatusCode );
            return HttpUtility.ParseQueryString( launched.Headers.Location.Query )["code"];
        }

        private static async Task<string> Refusal( HttpResponseMessage answer )
        {
            Assert.AreEqual( HttpStatusCode.Unauthorized, answer.StatusCode );
            Assert.IsNull( answer.Headers.Location );
            var page = await answer.Content.ReadAsStringAsync();
            Assert.IsFalse( page.Contains( "refresh" ) );
            return page;
        }

        [TestMethod]
        public void BrowserExpiryUsesUtcRegardlessOfTheChurchTimeZone()
        {
            using var scope = TestHelper.CreateScopedRockApp();
            var response = new TrackingResponseContext();
            var before = DateTime.UtcNow;
            ChatDesktopSignInHelper.Begin( new Browser( response ) );
            var expiry = response.AddedCookies.Single().Expires.Value;
            Assert.AreEqual( DateTimeKind.Utc, expiry.Kind );
            Assert.IsTrue( expiry >= before.AddMinutes( 30 ) && expiry <= DateTime.UtcNow.AddMinutes( 30 ) );
        }

        [TestMethod]
        public void InvalidBrowserIdentityRequiresLoginAndAStaleFormReturnsToChat()
        {
            using var scope = TestHelper.CreateScopedRockApp();
            var response = new TrackingResponseContext();
            RockCache.AddOrUpdate( SecuritySettingsService.SecuritySettingsCacheKey, _settings );
            var browser = new Browser( response );
            ChatDesktopSignInHelper.Begin( browser );
            var cookie = response.AddedCookies.Single();
            browser.SetCookie( cookie );
            var payload = Encryption.DecryptStringForPurpose( cookie.Value, "Rock.Chat.Desktop.Request" );
            var id = Newtonsoft.Json.Linq.JObject.Parse( payload )["Id"].ToObject<Guid>().ToString( "N" );
            browser.SetPersonSession( _browser );
            _browser.CreationSource = PersonSessionCreationSource.UserToken;
            Assert.IsTrue( ChatDesktopSignInHelper.NeedsLogin( browser, id ) );
            _browser.CreationSource = PersonSessionCreationSource.Component;
            Assert.IsFalse( ChatDesktopSignInHelper.NeedsLogin( browser, id ) );
            var form = ChatDesktopSignInHelper.Approval( browser, id );
            Assert.IsNotNull( form.DesktopRequestToken );
            browser.RemoveCookie( cookie );
            var redirect = ChatDesktopSignInHelper.Open( browser, scope.App.CreateRockContext(), form.DesktopRequestToken, false );
            Assert.AreEqual( "https://church.example/chat?DesktopSignIn=expired", redirect?.AbsoluteUri );
        }

        [TestMethod]
        [DataRow( false, "com.rockrms.chat" )]
        [DataRow( true, "com.rockrms.chat.test" )]
        public async Task OnlyTheRedirectToTheAppCarriesTheCode( bool isTest, string scheme )
        {
            using var site = new Site( _browser, "{\"IsDesktopTestAppAllowed\":true}" );
            var opened = await site.Press( await site.Approve( isTest ) );
            var page = await opened.Content.ReadAsStringAsync();
            var cookie = site.KeepCookies().Single();

            Assert.AreEqual( HttpStatusCode.OK, opened.StatusCode );
            Assert.AreEqual( "text/html", opened.Content.Headers.ContentType.MediaType );
            StringAssert.Contains( page, "<meta http-equiv=\"refresh\" content=\"0;url=/api/v2/chat/desktop/launch\">" );
            StringAssert.Contains( page, "press Sign in again" );
            StringAssert.Contains( page, "<a href=\"/api/v2/chat/desktop/launch\">Open Rock Chat</a>" );
            StringAssert.Contains( opened.Headers.GetValues( "Content-Security-Policy" ).Single(), "default-src 'none'; frame-ancestors 'none'" );

            Assert.IsTrue( cookie.HttpOnly && cookie.Secure );
            Assert.AreEqual( CookieSameSiteMode.Strict, cookie.SameSite );
            Assert.AreEqual( "/api/v2/chat/desktop/launch", cookie.Path );
            Assert.IsTrue( cookie.Expires > DateTime.UtcNow.AddSeconds( 110 ) && cookie.Expires <= DateTime.UtcNow.AddSeconds( 120 ) );

            var launched = await site.Launch();
            var code = Code( launched );
            Assert.AreEqual( scheme, launched.Headers.Location.Scheme );
            Assert.AreEqual( _state, HttpUtility.ParseQueryString( launched.Headers.Location.Query )["state"] );
            Assert.AreEqual( "https://church.example", HttpUtility.ParseQueryString( launched.Headers.Location.Query )["site"] );
            Assert.IsNull( launched.Content );
            var removed = site.Response.RemovedCookies.Single();
            Assert.AreEqual( cookie.Name + cookie.Path, removed.Name + removed.Path );

            // The code is redeemable on its own, so nothing a page, a log or the browser keeps may hold it.
            Assert.AreEqual( _browser.Guid, Peek( code, "Code" )["Session"].ToObject<Guid>() );
            launched.Headers.Location = null;
            var elsewhere = string.Join( "\n", new[] { page, cookie.Value, removed.Value, opened.ToString(), launched.ToString() }
                .Concat( site.Logged ).Concat( site.Response.Headers.Values ).Concat( site.Response.AddedCookies.Select( c => c.Value ) ) );
            Assert.IsFalse( elsewhere.Contains( code ) || elsewhere.Contains( Uri.EscapeDataString( code ) ) );
            Assert.IsFalse( page.Contains( scheme ) || page.Contains( cookie.Value ) || page.Contains( "<script" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.SignIn( site.Browser, RockApp.Current.CreateRockContext(), cookie.Value, new string( 'A', 43 ) ) );
        }

        [TestMethod]
        public async Task NoAddressOrLogHoldsTheStateHoweverLongTheLoginTakes()
        {
            using var site = new Site( null );
            var answer = await site.Start( StartBody() );
            Assert.AreEqual( HttpStatusCode.OK, answer.StatusCode );
            Assert.AreEqual( "application/json", answer.Content.Headers.ContentType.MediaType );
            var request = await RequestIn( answer );
            Assert.IsFalse( site.Response.AddedCookies.Any() );

            // Windows opens no address much longer than 2,000 characters.
            Assert.IsTrue( Uri.EscapeDataString( request ).Length < 1500, Uri.EscapeDataString( request ).Length.ToString() );

            // Another node of the church, with nothing in its memory, opens it.
            using var node = new Site( null );
            node.Browser.QueryString["DesktopRequest"] = request;
            ChatDesktopSignInHelper.Begin( node.Browser );
            var cookie = node.KeepCookies().Single();
            var id = Peek( cookie.Value, "Request" )["Id"].ToObject<Guid>().ToString( "N" );

            // From here the login pages carry only this address, and the browser's own cookie lasts
            // thirty minutes, so the first minute never runs out on a password or a second factor.
            Assert.AreEqual( "https://church.example/chat?DesktopSignIn=" + id, node.Response.RedirectUrl );
            Assert.IsTrue( Peek( cookie.Value, "Request" )["Expires"].ToObject<DateTime>() > DateTime.UtcNow.AddMinutes( 29 ) );
            Assert.IsTrue( Peek( request, "Start" )["Expires"].ToObject<DateTime>() <= DateTime.UtcNow.AddSeconds( 60 ) );
            node.Browser.QueryString.Remove( "DesktopRequest" );
            Assert.IsTrue( ChatDesktopSignInHelper.NeedsLogin( node.Browser, id ) );
            node.Browser.SetPersonSession( _browser );
            Assert.IsFalse( ChatDesktopSignInHelper.NeedsLogin( node.Browser, id ) );
            Assert.IsNotNull( ChatDesktopSignInHelper.Approval( node.Browser, id ).DesktopRequestToken );

            var written = string.Join( "\n", new[] { request, cookie.Value, node.Response.RedirectUrl }
                .Concat( site.Logged ).Concat( node.Logged ).Concat( node.Response.Headers.Values ) );
            Assert.IsFalse( written.Contains( _state ) || written.Contains( _challenge ) );
        }

        [TestMethod]
        public async Task TheTestAppIsRefusedUntilTheSiteAllowsIt()
        {
            foreach ( var settings in new[] { null, "{}", "{\"IsDesktopTestAppAllowed\":false}" } )
            {
                using var church = new Site( _browser, settings );
                var refused = await church.Start( StartBody( isTest: true ) );
                Assert.AreEqual( HttpStatusCode.Unauthorized, refused.StatusCode );
                Assert.AreEqual( "{\"code\":\"desktop.refused\"}", await refused.Content.ReadAsStringAsync() );
                Assert.AreEqual( HttpStatusCode.OK, ( await church.Start( StartBody() ) ).StatusCode );
            }

            using var ours = new Site( _browser, "{\"IsDesktopTestAppAllowed\":true}" );
            Assert.AreEqual( HttpStatusCode.OK, ( await ours.Start( StartBody( isTest: true ) ) ).StatusCode );
        }

        [TestMethod]
        public async Task StartTakesOnlyTheAppsOwnSmallRequest()
        {
            using var site = new Site( null );
            var bodies = new List<string> { string.Empty, "null", "[]", "{", "\"text\"", "{}", "{\"state\":1,\"challenge\":2}" };
            foreach ( var value in new[] { string.Empty, new string( 'A', 42 ), new string( 'A', 44 ), new string( 'A', 42 ) + "B", new string( 'A', 42 ) + "\n", "<" + new string( 'A', 42 ) } )
            {
                bodies.Add( StartBody( state: value ) );
                bodies.Add( StartBody( challenge: value ) );
            }

            bodies.Add( StartBody().Replace( "}", ",\"test\":\"1\"}" ) );
            bodies.Add( StartBody() + new string( ' ', 1024 ) );
            foreach ( var body in bodies )
            {
                Assert.AreEqual( HttpStatusCode.Unauthorized, ( await site.Start( body ) ).StatusCode, body );
            }

            Assert.AreEqual( HttpStatusCode.Unauthorized, ( await site.Start( StartBody(), "https://church.example" ) ).StatusCode );
            Assert.AreEqual( HttpStatusCode.Unauthorized, ( await site.Start( StartBody(), type: "text/plain" ) ).StatusCode );
            Assert.IsFalse( site.Logged.Any( line => line.Contains( _state ) || line.Contains( _challenge ) || line.Contains( "AAAA" ) ) );
            Assert.IsFalse( site.Response.AddedCookies.Any() );
            Assert.AreEqual( HttpStatusCode.OK, ( await site.Start( StartBody() ) ).StatusCode );
        }

        [TestMethod]
        public async Task StartIsLimitedLikeTheOtherSteps()
        {
            using var site = new Site( null );
            var answers = new List<HttpStatusCode>();
            for ( var i = 0; i < 121; i++ )
            {
                answers.Add( ( await site.Start( "{}" ) ).StatusCode );
            }

            Assert.AreEqual( ( HttpStatusCode ) 429, answers.Last() );
            Assert.IsTrue( answers.Contains( HttpStatusCode.Unauthorized ) );
        }

        [TestMethod]
        public void BeginTakesOnlyALiveSealedRequestAndElseAsksToStartAgain()
        {
            var soon = DateTime.UtcNow.AddSeconds( 60 );
            var requests = new[]
            {
                null, string.Empty, "broken.bad", StartedRequest( soon ) + "x", StartedRequest( DateTime.UtcNow.AddSeconds( -61 ) ),
                StartedRequest( soon, origin: "https://other.example" ),
                StartedRequest( soon, "Request" ), StartedRequest( soon, "Form" ), StartedRequest( soon, "Launch" ), StartedRequest( soon, "Code" )
            };
            foreach ( var request in requests )
            {
                using var site = new Site( _browser );
                site.Browser.QueryString["DesktopRequest"] = request;

                // Plain values beside it are ignored.
                site.Browser.QueryString["DesktopState"] = _state;
                site.Browser.QueryString["DesktopChallenge"] = _challenge;
                ChatDesktopSignInHelper.Begin( site.Browser );
                Assert.IsFalse( site.Response.AddedCookies.Any(), request );
                Assert.AreEqual( "https://church.example/chat?DesktopSignIn=expired", site.Response.RedirectUrl, request );
            }
        }

        /// <summary>
        /// A church's web servers each go by their own clock, and any of them may answer a step.
        /// </summary>
        [TestMethod]
        [DataRow( 0 )]
        [DataRow( 30 )]
        [DataRow( 60 )]
        [DataRow( 90 )]
        [DataRow( -90 )]
        public async Task AStepAnsweredByAServerWhoseClockIsBehindStillCountsOnTheNext( int behind )
        {
            using var site = new Site( _browser );
            site.Browser.QueryString["DesktopRequest"] = WrittenBehind( await RequestIn( await site.Start( StartBody() ) ), "Start", behind );
            ChatDesktopSignInHelper.Begin( site.Browser );
            var id = Peek( site.KeepCookies().Single().Value, "Request" )["Id"].ToObject<Guid>().ToString( "N" );

            await site.Press( ChatDesktopSignInHelper.Approval( site.Browser, id ).DesktopRequestToken );
            var cookie = site.KeepCookies().Single();
            cookie.Value = WrittenBehind( cookie.Value, "Launch", behind );
            site.Browser.SetCookie( cookie );

            Assert.IsNotNull( Code( await site.Launch() ) );
        }

        /// <summary>
        /// The same step as written on a server whose clock is this far behind.
        /// </summary>
        private static string WrittenBehind( string token, string purpose, int seconds )
        {
            var grant = Peek( token, purpose );
            grant["Expires"] = grant["Expires"].ToObject<DateTime>().ToUniversalTime().AddSeconds( -seconds );
            return Encryption.EncryptStringForPurpose( grant.ToString(), "Rock.Chat.Desktop." + purpose );
        }

        /// <summary>
        /// The app's own step, the last. The server that answers it may be ahead of the one that
        /// issued the code, but a code that is truly too late signs nobody in.
        /// </summary>
        [TestMethod]
        [DataRow( -30, true, DisplayName = "in time" )]
        [DataRow( 30, true, DisplayName = "late only by the other server's clock" )]
        [DataRow( 61, false, DisplayName = "too late by any clock allowed for" )]
        public async Task ACodeSignsTheAppInUntilTheAllowanceForClocksHasPassed( int secondsPastItsEnd, bool isSignedIn )
        {
            // RFC 7636, Appendix B.
            const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
            const string challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

            using var site = new Site( _browser );
            _browser.PersonAlias.Id = _browser.PersonAliasId = 5;
            var context = RockApp.Current.CreateRockContext();
            context.Set<PersonAlias>().Add( _browser.PersonAlias );
            context.Set<PersonSession>().Add( _browser );
            context.SaveChanges();

            await site.Press( await site.Approve() );
            site.KeepCookies();
            var grant = Peek( Code( await site.Launch() ), "Code" );
            grant["Challenge"] = challenge;
            grant["Expires"] = DateTime.UtcNow.AddSeconds( -secondsPastItsEnd );
            var code = Encryption.EncryptStringForPurpose( grant.ToString(), "Rock.Chat.Desktop.Code" );

            Assert.AreEqual( isSignedIn, ChatDesktopSignInHelper.SignIn( site.Browser, context, code, verifier ) );

            var id = grant["Id"].ToObject<Guid>();
            Assert.AreEqual( isSignedIn, context.Set<PersonSession>().Any( s => s.Guid == id && s.AdditionalSettingsJson == "{\"IsChatDesktop\":true}" ) );
        }

        [TestMethod]
        public async Task AStartedRequestStandsInForNothingElse()
        {
            using var site = new Site( _browser );
            await site.Press( await site.Approve() );
            var launch = site.KeepCookies().Single();
            var started = site.Browser.QueryString["DesktopRequest"];

            Assert.AreEqual( HttpStatusCode.Unauthorized, ( await site.Press( started ) ).StatusCode );
            launch.Value = started;
            site.Browser.SetCookie( launch );
            await Refusal( await site.Launch() );
            Assert.IsFalse( ChatDesktopSignInHelper.SignIn( site.Browser, RockApp.Current.CreateRockContext(), started, new string( 'A', 43 ) ) );
        }

        [TestMethod]
        public async Task OneApprovalGivesOneCode()
        {
            using var site = new Site( _browser );
            await site.Press( await site.Approve() );
            var cookie = site.KeepCookies().Single();
            var first = Code( await site.Launch() );
            StringAssert.Contains( await Refusal( await site.Launch() ), "press Sign in to try again" );

            // A cookie sent twice before the browser drops it still names the one desktop login it can start.
            site.Browser.SetCookie( cookie );
            var second = Code( await site.Launch() );
            Assert.AreEqual( Peek( first, "Code" )["Id"], Peek( second, "Code" )["Id"] );
            Assert.AreNotEqual( Guid.Empty, Peek( first, "Code" )["Id"].ToObject<Guid>() );
        }

        [TestMethod]
        [DataRow( "cross-site", "navigate", "document" )]
        [DataRow( "same-site", "navigate", "document" )]
        [DataRow( "none", "navigate", "document" )]
        [DataRow( "same-origin", "cors", "empty" )]
        [DataRow( "same-origin", "no-cors", "image" )]
        [DataRow( "same-origin", "navigate", "iframe" )]
        public async Task OnlyOurOwnPageMayOpenTheApp( string from, string mode, string dest )
        {
            using var site = new Site( _browser );
            var token = await site.Approve();
            await Refusal( await site.Press( token, from, mode, dest ) );
            Assert.IsFalse( site.KeepCookies().Any() );

            await site.Press( token );
            site.KeepCookies();
            await Refusal( await site.Launch( from, mode, dest ) );
            Assert.IsNotNull( Code( await site.Launch() ) );
        }

        [TestMethod]
        [DataRow( "Sec-Purpose: prefetch" )]
        [DataRow( "Sec-Purpose: prefetch;prerender" )]
        [DataRow( "Purpose: prefetch" )]
        public async Task APrefetchNeverSpendsTheApproval( string purpose )
        {
            using var site = new Site( _browser );
            await site.Press( await site.Approve() );
            site.KeepCookies();
            await Refusal( await site.Launch( purpose: purpose ) );
            Assert.IsFalse( site.Response.RemovedCookies.Any() );
            Assert.IsNotNull( Code( await site.Launch() ) );
        }

        [TestMethod]
        public async Task LaunchNeedsTheSameRequestAndSignIn()
        {
            using var site = new Site( _browser );
            await Refusal( await site.Launch() );

            // Another login of the same person, as after signing out and in again.
            var other = new PersonSession
            {
                CreationSource = _browser.CreationSource,
                UserLoginId = _browser.UserLoginId,
                UserLogin = _browser.UserLogin,
                PersonAlias = _browser.PersonAlias,
                IssuedDateTime = _browser.IssuedDateTime
            };
            await site.Press( await site.Approve() );
            site.KeepCookies();
            site.Browser.SetPersonSession( other );
            await Refusal( await site.Launch() );
            Assert.AreEqual( 1, site.Response.RemovedCookies.Count );
            site.Browser.SetPersonSession( _browser );

            // The login was locked between the press and the launch.
            await site.Press( await site.Approve() );
            site.KeepCookies();
            _browser.UserLogin.IsLockedOut = true;
            await Refusal( await site.Launch() );
            _browser.UserLogin.IsLockedOut = false;

            // A newer request from the app replaced this one.
            await site.Press( await site.Approve() );
            site.KeepCookies();
            await site.Approve();
            await Refusal( await site.Launch() );

            // The minute has passed, and the one allowed for another server's clock, whatever the
            // browser's own clock says.
            await site.Press( await site.Approve() );
            var late = site.KeepCookies().Single();
            var grant = Peek( late.Value, "Launch" );
            grant["Expires"] = DateTime.UtcNow.AddSeconds( -61 );
            late.Value = Encryption.EncryptStringForPurpose( grant.ToString(), "Rock.Chat.Desktop.Launch" );
            site.Browser.SetCookie( late );
            await Refusal( await site.Launch() );
        }

        [TestMethod]
        public async Task StaleFormReturnsToChatWithoutOpeningTheApp()
        {
            using var site = new Site( _browser );
            var token = await site.Approve();
            await site.Approve();
            var answer = await site.Press( token );
            Assert.AreEqual( HttpStatusCode.SeeOther, answer.StatusCode );
            Assert.AreEqual( "https://church.example/chat?DesktopSignIn=expired", answer.Headers.Location.AbsoluteUri );
            Assert.IsFalse( site.KeepCookies().Any() );
        }

        [TestMethod]
        public async Task ARequestWithoutTheBrowsersProofNamesTheBrowserAndTheNetwork()
        {
            using var site = new Site( _browser );
            var token = await site.Approve();
            foreach ( var answer in new[] { await site.Press( token, null ), await site.Launch( null ) } )
            {
                var page = await Refusal( answer );
                StringAssert.Contains( page, "too old" );
                StringAssert.Contains( page, "Update it" );
                StringAssert.Contains( page, "your network may be removing" );
            }
        }

        [TestMethod]
        public void MalformedCodeIsARefusal()
        {
            using var scope = TestHelper.CreateScopedRockApp();
            var request = new Browser( new TrackingResponseContext() );
            var context = scope.App.CreateRockContext();
            var broken = Encryption.EncryptStringForPurpose( "{", "Rock.Chat.Desktop.Code" );
            Assert.IsFalse( ChatDesktopSignInHelper.SignIn( request, context, broken, null ) );
            Assert.IsFalse( ChatDesktopSignInHelper.SignIn( request, context, "broken.bad", null ) );
        }

        [TestMethod]
        public void ProxyRefusalExplainsTheMissingForwardedHost()
        {
            Assert.IsTrue( ChatDesktopSignInHelper.IsMissingForwardedHost( new Uri( "http://internal/chat" ), "https" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsMissingForwardedHost( new Uri( "https://church.example" ), "https" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsMissingForwardedHost( new Uri( "http://internal/chat" ), null ) );
        }

        [TestMethod]
        public void SwapChecksTheSessionAgain()
        {
            Assert.IsTrue( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.IsActive = false;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.IsActive = true;
            _browser.ExpiresDateTime = RockDateTime.Now;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.ExpiresDateTime = null;
            _settings.RejectAuthenticationCookiesIssuedBefore = RockDateTime.Now.AddMinutes( -1 );
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _settings.RejectAuthenticationCookiesIssuedBefore = RockDateTime.Now.AddMinutes( 1 );
            Assert.IsTrue( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
        }

        [TestMethod]
        public void RevokedOrChangedLoginCannotContinue()
        {
            _browser.UserLogin.IsLockedOut = true;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin.IsLockedOut = false;
            _browser.UserLogin.IsConfirmed = false;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin.IsConfirmed = null;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin.IsConfirmed = true;
            _browser.UserLogin.IsPasswordChangeRequired = true;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin.IsPasswordChangeRequired = false;
            _browser.UserLogin.PersonId = 7;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin = null;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
        }

        [TestMethod]
        public void ImpersonationAndPersonTokensNeverQualify()
        {
            _browser.CreationSource = PersonSessionCreationSource.Impersonation;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.CreationSource = PersonSessionCreationSource.UserToken;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
        }

        [TestMethod]
        public void RequiredSecondFactorMustHaveHappenedAndNeverGetsRefreshed()
        {
            _settings.RequireTwoFactorAuthenticationForAccountProtectionProfiles.Add( _browser.PersonAlias.Person.AccountProtectionProfile );
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.LastStepUpAuthenticationDateTime = _browser.IssuedDateTime;
            _browser.LastMultiFactorAuthenticationDateTime = _browser.IssuedDateTime.AddMinutes( 1 );
            Assert.IsTrue( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            var desktop = new PersonSession();
            var id = Guid.NewGuid();
            ChatDesktopSignInHelper.ApplyGrant( desktop, _browser, id );
            Assert.AreEqual( id, desktop.Guid );
            Assert.AreEqual( _browser.IssuedDateTime, desktop.IssuedDateTime );
            Assert.AreEqual( _browser.LastStepUpAuthenticationDateTime, desktop.LastStepUpAuthenticationDateTime );
            Assert.AreEqual( _browser.LastMultiFactorAuthenticationDateTime, desktop.LastMultiFactorAuthenticationDateTime );
            _browser.LastMultiFactorAuthenticationDateTime = null;
            ChatDesktopSignInHelper.ApplyGrant( desktop, _browser, id );
            Assert.IsNull( desktop.LastMultiFactorAuthenticationDateTime );
        }

        /// <summary>
        /// A browser left signed in on a lost computer would sign the app in again, so it goes with
        /// the app, the one that asks as well. What is not a sign-in of theirs stays.
        /// </summary>
        [TestMethod]
        public void EndingThePersonsSignInsTakesTheirAppsAndBrowsersAndNothingElse()
        {
            var context = ChatSessionFixture.CreateRockContextMock().Object;
            PersonSession Add( PersonSessionCreationSource source, PersonAlias alias )
            {
                var session = new PersonSession { CreationSource = source, PersonAlias = alias };
                context.Set<PersonSession>().Add( session );
                return session;
            }

            var otherAlias = new PersonAlias { PersonId = 9 };
            var app = Add( PersonSessionCreationSource.Component, _browser.PersonAlias );
            var otherApp = Add( PersonSessionCreationSource.Component, otherAlias );
            ChatDesktopSignInHelper.ApplyGrant( app, _browser, Guid.NewGuid() );
            ChatDesktopSignInHelper.ApplyGrant( otherApp, _browser, Guid.NewGuid() );
            context.Set<PersonSession>().Add( _browser );
            var oldBrowser = Add( PersonSessionCreationSource.Legacy, new PersonAlias { PersonId = 3 } );
            var others = new[]
            {
                otherApp,
                Add( PersonSessionCreationSource.Component, otherAlias ),
                Add( PersonSessionCreationSource.Legacy, otherAlias ),
                Add( PersonSessionCreationSource.ApiKey, _browser.PersonAlias ),
                Add( PersonSessionCreationSource.Impersonation, _browser.PersonAlias )
            };
            context.SaveChanges();

            ChatDesktopSignInHelper.EndSignIns( context, 3 );

            Assert.IsFalse( app.IsActive );
            Assert.IsFalse( _browser.IsActive, "the browser that approved the app" );
            Assert.IsFalse( oldBrowser.IsActive, "a browser signed in before Rock kept sessions, by another alias of theirs" );
            Assert.IsTrue( others.All( s => s.IsActive ), "another person's, an integration's key, and an administrator acting as them" );
        }

        [TestMethod]
        public void AppOnlyAcceptsJsonWithoutAnyOrigin()
        {
            Assert.IsTrue( ChatDesktopSignInHelper.IsAppRequest( false, "application/json" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsAppRequest( true, "application/json" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsAppRequest( false, "text/plain" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsAppRequest( false, null ) );
        }

        [TestMethod]
        public void VerifierAndExpiryAreBothRequired()
        {
            // RFC 7636, Appendix B.
            const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
            const string challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
            var now = DateTime.UtcNow;
            Assert.IsTrue( ChatDesktopSignInHelper.IsProofValid( verifier, challenge, now.AddSeconds( 1 ) ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( verifier, challenge, now ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( challenge, challenge, now.AddSeconds( 1 ) ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( null, challenge, now.AddSeconds( 1 ) ) );
        }
    }
}
