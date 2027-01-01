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
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Logging;
using Rock.Model;
using Rock.Tests.Communication.Chat.Platform.Session;

namespace Rock.Tests.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Calls made as one person carry that person's own token and nothing else: never the church's
    /// sync credential, never presence, and never another person's token.
    /// </summary>
    [TestClass]
    public class ChatPersonClientTests
    {
        private const string History = "chat_get_history";

        private RockContext _rockContext;
        private ChatPlatformConfiguration _configuration;
        private Script _script;
        private ChatPersonClient _client;
        private DateTime _now;
        private List<TimeSpan> _waits;

        [TestInitialize]
        public void TestInitialize()
        {
            _rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            _configuration = ChatSessionFixture.SigningConfig().Configuration;
            _script = new Script();
            _now = DateTime.UtcNow;
            _waits = new List<TimeSpan>();
            _client = new ChatPersonClient( _script )
            {
                ReadConfiguration = () => _configuration,
                SignToken = ( person, configuration ) => ChatSessionHelper.MintToken( person, new ChatSessionContext { Configuration = configuration }, _rockContext ),
                Clock = () => _now,
                Wait = ( duration, _ ) =>
                {
                    _waits.Add( duration );
                    return Task.CompletedTask;
                }
            };
        }

        [TestMethod]
        public async Task ACall_CarriesThePersonsOwnTokenAndNoPresence()
        {
            _script.Exchange( "person-token" ).Answer( "{\"messages\":[]}" );

            var answer = await CallAsync();

            Assert.IsTrue( answer.IsOk );
            Assert.AreEqual( 0, ( ( JArray ) answer.Value["messages"] ).Count );

            var exchange = _script.Requests[0];
            var church = new JwtSecurityTokenHandler().ReadJwtToken( exchange.Bearer );
            Assert.AreEqual( "http://127.0.0.1:54321/functions/v1/token-exchange", exchange.Url );
            Assert.AreEqual( "chat.session", church.Payload["scp"].ToString() );
            Assert.AreEqual( ChatSessionFixture.Adult().PrimaryAliasGuid.ToString(), church.Subject );
            Assert.IsNull( exchange.Body );

            var call = _script.Requests[1];
            Assert.AreEqual( "http://127.0.0.1:54321/rest/v1/rpc/chat_get_history", call.Url );
            Assert.AreEqual( "person-token", call.Bearer );
            Assert.AreEqual( "{\"p_limit\":5}", call.Body );
        }

        [TestMethod]
        public async Task APersonTheSessionGatesRefuse_CallsNothing()
        {
            ChatSessionFixture.AddBanListMember( _rockContext, ChatSessionFixture.PersonId );

            var answer = await CallAsync();

            Assert.AreEqual( ChatPersonClient.SessionRefusedCode, answer.Code );
            Assert.AreEqual( 0, _script.Requests.Count );
        }

        [TestMethod]
        public async Task AChurchWithoutChat_CallsNothing()
        {
            _configuration = new ChatPlatformConfiguration();

            Assert.AreEqual( ChatPersonClient.SessionRefusedCode, ( await CallAsync() ).Code );
            Assert.AreEqual( 0, _script.Requests.Count );
        }

        [TestMethod]
        public async Task ARefusedExchange_IsUnavailableAndSendsNoCall()
        {
            _script.Refuse( HttpStatusCode.Unauthorized, "{\"error\":{\"code\":\"auth.invalid_token\",\"message\":\"auth.invalid_token\"}}" );

            var answer = await CallAsync();

            Assert.AreEqual( ChatPersonClient.UnavailableCode, answer.Code );
            Assert.AreEqual( 1, _script.Requests.Count );
        }

        [TestMethod]
        public async Task AToken_IsKeptUntilItsLastMinute()
        {
            _script.Exchange( "first" ).Answer( "{}" ).Answer( "{}" ).Exchange( "second" ).Answer( "{}" );

            await CallAsync();
            _now = _now.AddSeconds( 239 );
            await CallAsync();
            _now = _now.AddSeconds( 2 );
            await CallAsync();

            CollectionAssert.AreEqual( new[] { "first", "first", "second" }, _script.Requests.Where( r => r.Url.Contains( "/rpc/" ) ).Select( r => r.Bearer ).ToList() );
        }

        [TestMethod]
        public async Task AToken_IsNeverUsedForSomeoneElse()
        {
            var other = ChatSessionFixture.Adult();
            other.Id = 11;
            other.PrimaryAliasGuid = Guid.NewGuid();
            _script.Exchange( "mine" ).Answer( "{}" ).Exchange( "theirs" ).Answer( "{}" );

            await CallAsync();
            await CallAsync( other );

            Assert.AreEqual( "theirs", _script.Requests[3].Bearer );
        }

        [TestMethod]
        public async Task AToken_IsNotKeptAcrossAChangeOfTheChurchsKey()
        {
            _script.Exchange( "old" ).Answer( "{}" ).Exchange( "new" ).Answer( "{}" );

            await CallAsync();
            _configuration = ChatSessionFixture.SigningConfig().Configuration;
            _configuration.Kid = "another";
            _configuration.PrivateKey = ChatSessionFixture.CreatePrivateJwk( "another" );
            await CallAsync();

            Assert.AreEqual( "new", _script.Requests[3].Bearer );
        }

        [TestMethod]
        public async Task CallsThatArriveTogether_ShareOneExchange()
        {
            _script.Exchange( "shared" ).Answer( "{}" ).Answer( "{}" ).Answer( "{}" );

            await Task.WhenAll( CallAsync(), CallAsync(), CallAsync() );

            Assert.AreEqual( 1, _script.Requests.Count( r => r.Url.EndsWith( "token-exchange" ) ) );
        }

        [TestMethod]
        public async Task ATokenThePlatformNoLongerTakes_IsReplacedOnce()
        {
            _script.Exchange( "dead" ).Refuse( HttpStatusCode.Unauthorized, "{\"message\":\"JWT expired\"}" ).Exchange( "fresh" ).Answer( "{}" );
            Assert.IsTrue( ( await CallAsync() ).IsOk );
            Assert.AreEqual( "fresh", _script.Requests[3].Bearer );

            _now = _now.AddMinutes( 10 );
            _script.Exchange( "dead" ).Refuse( HttpStatusCode.Unauthorized, "{}" ).Exchange( "dead too" ).Refuse( HttpStatusCode.Unauthorized, "{}" );
            Assert.AreEqual( ChatPersonClient.UnavailableCode, ( await CallAsync() ).Code );
            Assert.AreEqual( 8, _script.Requests.Count );
        }

        [TestMethod]
        public async Task ARefusal_KeepsTheCodeTheSentenceAndTheWait()
        {
            _script.Exchange( "t" ).Refuse( ( HttpStatusCode ) 429, "{\"code\":\"PT429\",\"message\":\"rpc.ai_too_many_calls\",\"details\":\"42\",\"hint\":\"Too many calls.\"}" );

            var answer = await CallAsync();

            Assert.AreEqual( "rpc.ai_too_many_calls", answer.Code );
            Assert.AreEqual( "Too many calls.", answer.Message );
            Assert.AreEqual( 42, answer.WaitSeconds );
            Assert.IsNull( answer.Value );
            Assert.AreEqual( 2, _script.Requests.Count, "a refusal was asked again" );
        }

        [TestMethod]
        public async Task AnErrorThatIsNotThePlatforms_IsNotPassedOn()
        {
            _script.Exchange( "t" ).Refuse( HttpStatusCode.BadRequest, "{\"code\":\"22P02\",\"message\":\"invalid input syntax for type uuid: secret words\",\"hint\":\"more secret words\"}" );

            var answer = await CallAsync();

            Assert.AreEqual( ChatPersonClient.UnavailableCode, answer.Code );
            Assert.IsFalse( answer.Message.Contains( "secret" ) );
        }

        [TestMethod]
        public async Task ACallWithNoAnswer_IsAskedOnceMore()
        {
            _script.Exchange( "t" ).Throw().Answer( "{\"ok\":true}" );

            Assert.IsTrue( ( await CallAsync() ).IsOk );

            _script.Throw().Refuse( HttpStatusCode.BadGateway, "<html>" );
            Assert.AreEqual( ChatPersonClient.UnavailableCode, ( await CallAsync() ).Code );
            Assert.AreEqual( 5, _script.Requests.Count );
        }

        [TestMethod]
        public async Task ACallThatMayNotBeRepeated_IsAskedOnce()
        {
            _script.Exchange( "t" ).Throw();

            var answer = await _client.CallAsync( ChatSessionFixture.Adult(), "chat_ai_begin_call", new JObject(), CancellationToken.None, false );

            Assert.AreEqual( ChatPersonClient.UnavailableCode, answer.Code );
            Assert.AreEqual( 2, _script.Requests.Count );
        }

        /// <summary>
        /// The caller's own limit ran out, which its screen can say but only the log explains.
        /// </summary>
        [TestMethod]
        public async Task ACallEndedBeforeItsAnswer_IsLoggedByItsName()
        {
            var lines = new List<string>();
            var rockLogger = RockLogger.LoggerFactory;
            SetRockLogger( new RecordingLoggerFactory( lines ) );

            try
            {
                using ( var limit = new CancellationTokenSource() )
                {
                    _script.Exchange( "t" ).EndBy( limit );

                    await Assert.ThrowsExceptionAsync<OperationCanceledException>( () => _client.CallAsync( ChatSessionFixture.Adult(), "chat_shows_details", new JObject(), limit.Token, false ) );
                }
            }
            finally
            {
                SetRockLogger( rockLogger );
            }

            StringAssert.Contains( lines.Single(), "chat_shows_details" );
        }

        [TestMethod]
        public async Task ABusyExchange_IsAskedAgainWhenItSays()
        {
            _script.Refuse( HttpStatusCode.ServiceUnavailable, "{\"error\":{\"code\":\"rpc.unavailable\"}}", TimeSpan.FromSeconds( 7 ) ).Exchange( "t" ).Answer( "{}" );

            Assert.IsTrue( ( await CallAsync() ).IsOk );
            Assert.AreEqual( TimeSpan.FromSeconds( 7 ), _waits.Single() );
        }

        [TestMethod]
        public async Task ATime_KeepsEveryDigit()
        {
            _script.Exchange( "t" ).Answer( "{\"created_at\":\"2026-12-21T10:11:12.123456+00:00\"}" );

            Assert.AreEqual( "2026-12-21T10:11:12.123456+00:00", ( string ) ( await CallAsync() ).Value["created_at"] );
        }

        private Task<ChatPersonAnswer> CallAsync( Person person = null )
        {
            return _client.CallAsync( person ?? ChatSessionFixture.Adult(), History, new JObject { ["p_limit"] = 5 }, CancellationToken.None );
        }

        private static void SetRockLogger( ILoggerFactory factory )
        {
            typeof( RockLogger ).GetProperty( nameof( RockLogger.LoggerFactory ) ).SetValue( null, factory );
        }

        /// <summary>
        /// Keeps the chat client's own lines.
        /// </summary>
        private sealed class RecordingLoggerFactory : ILoggerFactory, ILogger
        {
            private readonly List<string> _lines;

            public RecordingLoggerFactory( List<string> lines )
            {
                _lines = lines;
            }

            public ILogger CreateLogger( string categoryName )
            {
                return categoryName == typeof( ChatPersonClient ).FullName ? this : NullLogger.Instance;
            }

            public void AddProvider( ILoggerProvider provider )
            {
            }

            public IDisposable BeginScope<TState>( TState state )
            {
                return null;
            }

            public bool IsEnabled( LogLevel logLevel )
            {
                return true;
            }

            public void Log<TState>( LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter )
            {
                _lines.Add( formatter( state, exception ) );
            }

            public void Dispose()
            {
            }
        }

        /// <summary>
        /// The platform, answering from a script and keeping what it was sent.
        /// </summary>
        private sealed class Script : HttpMessageHandler
        {
            private readonly Queue<Func<HttpResponseMessage>> _answers = new Queue<Func<HttpResponseMessage>>();

            public List<SentRequest> Requests { get; } = new List<SentRequest>();

            public Script Exchange( string token )
            {
                return Answer( "{\"access_token\":\"" + token + "\",\"expires_in\":300}" );
            }

            public Script Answer( string body )
            {
                return Refuse( HttpStatusCode.OK, body );
            }

            public Script Refuse( HttpStatusCode status, string body, TimeSpan? retryAfter = null )
            {
                _answers.Enqueue( () =>
                {
                    var response = new HttpResponseMessage( status ) { Content = new StringContent( body, Encoding.UTF8, "application/json" ) };
                    response.Headers.RetryAfter = retryAfter.HasValue ? new RetryConditionHeaderValue( retryAfter.Value ) : null;
                    return response;
                } );

                return this;
            }

            public Script Throw()
            {
                _answers.Enqueue( () => throw new HttpRequestException( "the stub refused to connect" ) );
                return this;
            }

            public Script EndBy( CancellationTokenSource limit )
            {
                _answers.Enqueue( () =>
                {
                    limit.Cancel();
                    throw new OperationCanceledException( limit.Token );
                } );
                return this;
            }

            protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var body = request.Content == null ? null : await request.Content.ReadAsStringAsync();

                lock ( Requests )
                {
                    Requests.Add( new SentRequest { Url = request.RequestUri.ToString(), Bearer = request.Headers.Authorization.Parameter, Body = body } );
                    return _answers.Dequeue()();
                }
            }
        }

        private sealed class SentRequest
        {
            public string Url { get; set; }

            public string Bearer { get; set; }

            public string Body { get; set; }
        }
    }
}
