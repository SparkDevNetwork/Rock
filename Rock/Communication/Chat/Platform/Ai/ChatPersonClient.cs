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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Logging;
using Rock.Model;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Calls the chat platform as one person, with that person's own token, so the platform's rules
    /// decide what is read. It never holds or falls back to the church's sync credential, and it
    /// sends no presence, so an AI reading never makes the person look online.
    /// </summary>
    internal sealed class ChatPersonClient
    {
        #region Constants

        /// <summary>
        /// The code of an answer the platform never gave: it could not be reached, was too slow, or
        /// did not accept this church's credential.
        /// </summary>
        internal const string UnavailableCode = "ai.unavailable";

        /// <summary>
        /// The code when one of chat's session gates refuses the person.
        /// </summary>
        internal const string SessionRefusedCode = "ai.session_refused";

        // A token is not used in its last minute, so a call never arrives with one that just ended.
        private static readonly TimeSpan TokenMargin = TimeSpan.FromSeconds( 60 );

        // Estimates. A person waits for the AI while this waits, so it gives up long before the
        // sync's client would.
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds( 10 );

        private static readonly TimeSpan MaximumRetryAfter = TimeSpan.FromSeconds( 10 );

        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds( 1 );

        // The platform's codes, as its own functions check them. Anything else in an error is a
        // database's or a proxy's wording and is not passed on.
        private static readonly Regex PlatformCode = new Regex( @"^[a-z]+\.[a-z][a-z0-9_]*$", RegexOptions.Compiled );

        #endregion Constants

        #region Fields

        private static readonly Lazy<ChatPersonClient> _default = new Lazy<ChatPersonClient>( () => new ChatPersonClient() );

        private readonly HttpClient _httpClient;

        private readonly ConcurrentDictionary<string, PersonToken> _tokens = new ConcurrentDictionary<string, PersonToken>();

        #endregion Fields

        #region Properties

        /// <summary>
        /// Gets the one client of the process, which shares its connections and people's tokens.
        /// </summary>
        internal static ChatPersonClient Default => _default.Value;

        /// <summary>
        /// Gets or sets how the church's settings are read. Replaced by tests.
        /// </summary>
        internal Func<ChatPlatformConfiguration> ReadConfiguration { get; set; } = ChatPlatformConfigurationService.Read;

        /// <summary>
        /// Gets or sets how a person's church token is signed. Replaced by tests.
        /// </summary>
        internal Func<Person, ChatPlatformConfiguration, ChatChurchTokenBag> SignToken { get; set; } = SignChurchToken;

        /// <summary>
        /// Gets or sets where the time is read. Replaced by tests.
        /// </summary>
        internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

        /// <summary>
        /// Gets or sets how a wait is made. Replaced by tests.
        /// </summary>
        internal Func<TimeSpan, CancellationToken, Task> Wait { get; set; } = Task.Delay;

        #endregion Properties

        #region Constructors

        /// <summary>
        /// Creates the client.
        /// </summary>
        /// <param name="handler">The transport, or null for the ordinary one.</param>
        internal ChatPersonClient( HttpMessageHandler handler = null )
        {
            _httpClient = handler == null ? new HttpClient() : new HttpClient( handler );
            _httpClient.Timeout = RequestTimeout;
        }

        #endregion Constructors

        #region Methods

        /// <summary>
        /// Calls one of the platform's functions as the person.
        /// </summary>
        /// <param name="person">The person, whose session gates are asked again when a token is signed.</param>
        /// <param name="functionName">The platform function.</param>
        /// <param name="arguments">Its arguments by name.</param>
        /// <param name="cancellationToken">Ends the call early.</param>
        /// <param name="isRepeatable">Whether the same call may be sent again when no answer arrives.</param>
        /// <returns>The answer, or the code and sentence of the refusal. Never null.</returns>
        internal async Task<ChatPersonAnswer> CallAsync( Person person, string functionName, JObject arguments, CancellationToken cancellationToken, bool isRepeatable = true )
        {
            var configuration = ReadConfiguration();
            if ( person?.PrimaryAliasGuid == null || configuration?.IsOpenToPeople != true )
            {
                return Refuse( SessionRefusedCode );
            }

            var token = TokenFor( person, configuration );
            var body = ( arguments ?? new JObject() ).ToString( Formatting.None );
            string refusedToken = null;

            // A second round only for a token the platform no longer takes, such as after the church
            // changed its key.
            while ( true )
            {
                var signIn = await SignInAsync( token, person, configuration, refusedToken, cancellationToken ).ConfigureAwait( false );
                if ( signIn != null )
                {
                    return signIn;
                }

                var accessToken = token.Value;
                var answer = await SendAsync( () => BuildRequest( configuration, "/rest/v1/rpc/" + functionName, accessToken, body ), isRepeatable, functionName, cancellationToken ).ConfigureAwait( false );

                if ( answer.StatusCode != ( int ) HttpStatusCode.Unauthorized || refusedToken != null )
                {
                    return answer;
                }

                refusedToken = accessToken;
            }
        }

        /// <summary>
        /// Makes sure the person's token is one that can be used, exchanging a new one when it is
        /// not. Calls of one person that arrive together share one exchange.
        /// </summary>
        /// <returns>The refusal, or null where there is a token.</returns>
        private async Task<ChatPersonAnswer> SignInAsync( PersonToken token, Person person, ChatPlatformConfiguration configuration, string refusedToken, CancellationToken cancellationToken )
        {
            await token.Gate.WaitAsync( cancellationToken ).ConfigureAwait( false );
            try
            {
                if ( token.Value != null && token.Value != refusedToken && token.ExpiresAtUtc - Clock() > TokenMargin )
                {
                    return null;
                }

                token.Value = null;

                var minted = SignToken( person, configuration );
                if ( minted?.ChurchToken.IsNullOrWhiteSpace() != false )
                {
                    return Refuse( SessionRefusedCode );
                }

                // No body: one would ask for or report who is online.
                var answer = await SendAsync( () => BuildRequest( configuration, "/functions/v1/token-exchange", minted.ChurchToken, null ), true, "token-exchange", cancellationToken ).ConfigureAwait( false );

                var accessToken = ( string ) ( answer.Value as JObject )?["access_token"];
                if ( !answer.IsOk || accessToken.IsNullOrWhiteSpace() )
                {
                    return Refuse( UnavailableCode );
                }

                token.ExpiresAtUtc = Clock().AddSeconds( ( int? ) answer.Value["expires_in"] ?? 0 );
                token.Value = accessToken;

                return null;
            }
            finally
            {
                token.Gate.Release();
            }
        }

        /// <summary>
        /// The place one person's token is kept. A change of the church's platform or key is
        /// another place, so a token never outlives the settings it was made under.
        /// </summary>
        private PersonToken TokenFor( Person person, ChatPlatformConfiguration configuration )
        {
            var key = string.Join( "|", person.PrimaryAliasGuid, configuration.TenantId, configuration.Kid, configuration.ProjectUrl );

            if ( !_tokens.TryGetValue( key, out var token ) )
            {
                // Swept only when someone new arrives, so the list never outgrows the people who
                // used it in the last few minutes.
                foreach ( var old in _tokens.Where( t => t.Value.Value != null && t.Value.ExpiresAtUtc < Clock() ).ToList() )
                {
                    _tokens.TryRemove( old.Key, out _ );
                }

                token = _tokens.GetOrAdd( key, _ => new PersonToken() );
            }

            return token;
        }

        /// <summary>
        /// Sends a request, once more when no answer arrived and it may be repeated.
        /// </summary>
        private async Task<ChatPersonAnswer> SendAsync( Func<HttpRequestMessage> buildRequest, bool isRepeatable, string name, CancellationToken cancellationToken )
        {
            for ( var attempt = 1; ; attempt++ )
            {
                var isLast = attempt == 2 || !isRepeatable;
                var delay = RetryDelay;
                string failure;

                try
                {
                    using ( var request = buildRequest() )
                    using ( var response = await _httpClient.SendAsync( request, cancellationToken ).ConfigureAwait( false ) )
                    {
                        var answer = Read( response, await response.Content.ReadAsStringAsync().ConfigureAwait( false ) );
                        if ( answer.Code != UnavailableCode )
                        {
                            return answer;
                        }

                        delay = RetryAfter( response ) ?? delay;
                        failure = "HTTP " + answer.StatusCode;

                        // Neither is cured by asking the same again.
                        if ( answer.StatusCode < 500 )
                        {
                            isLast = true;
                        }

                        if ( isLast )
                        {
                            LogFailure( name, failure );
                            return answer;
                        }
                    }
                }
                catch ( Exception exception ) when ( exception is HttpRequestException || exception is OperationCanceledException || exception is IOException )
                {
                    // A call ended early is told as that, whatever broke at the same moment, and logged
                    // here, since only this knows which of a call's requests was still waiting.
                    if ( cancellationToken.IsCancellationRequested )
                    {
                        LogFailure( name, "ended before it answered" );
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    // The kind of failure only: a message can carry the address and what was sent.
                    failure = exception.GetType().Name;
                    if ( isLast )
                    {
                        LogFailure( name, failure );
                        return Refuse( UnavailableCode );
                    }
                }

                await Wait( delay, cancellationToken ).ConfigureAwait( false );
            }
        }

        /// <summary>
        /// Reads an answer. A refusal keeps the platform's code, its sentence and how long to wait,
        /// and nothing else.
        /// </summary>
        private static ChatPersonAnswer Read( HttpResponseMessage response, string content )
        {
            var statusCode = ( int ) response.StatusCode;
            var value = Parse( content );

            if ( response.IsSuccessStatusCode )
            {
                return value != null || content.IsNullOrWhiteSpace()
                    ? new ChatPersonAnswer { Code = ChatPersonAnswer.OkCode, StatusCode = statusCode, Value = value }
                    : Refuse( UnavailableCode, statusCode );
            }

            // The data API sends the code as the message and the sentence as the hint; a function
            // sends both inside an error.
            var error = value as JObject;
            var code = Text( error?["message"] ) ?? Text( ( error?["error"] as JObject )?["code"] );

            // The platform's own "try again" is an answer that never came, as a proxy's 503 is.
            if ( code == null || !PlatformCode.IsMatch( code ) || statusCode >= 500 )
            {
                return Refuse( UnavailableCode, statusCode );
            }

            return new ChatPersonAnswer
            {
                Code = code,
                Message = Text( error["hint"] ),
                StatusCode = statusCode,
                WaitSeconds = int.TryParse( Text( error["details"] ), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds ) ? seconds : ( int? ) null
            };
        }

        private static JToken Parse( string content )
        {
            if ( content.IsNullOrWhiteSpace() )
            {
                return null;
            }

            try
            {
                // Times stay as they were written: one read as a date loses its last digits, and a
                // page asked for from it would repeat or skip a row.
                using ( var reader = new JsonTextReader( new StringReader( content ) ) { DateParseHandling = DateParseHandling.None } )
                {
                    return JToken.ReadFrom( reader );
                }
            }
            catch ( JsonException )
            {
                return null;
            }
        }

        private static string Text( JToken token )
        {
            return token?.Type == JTokenType.String ? ( string ) token : null;
        }

        private TimeSpan? RetryAfter( HttpResponseMessage response )
        {
            var after = response.Headers.RetryAfter?.Delta;
            return after.HasValue && after.Value > MaximumRetryAfter ? MaximumRetryAfter : after;
        }

        private static HttpRequestMessage BuildRequest( ChatPlatformConfiguration configuration, string path, string bearer, string body )
        {
            var request = new HttpRequestMessage( HttpMethod.Post, configuration.ProjectUrl.TrimEnd( '/' ) + path );
            request.Headers.TryAddWithoutValidation( "Authorization", "Bearer " + bearer );
            request.Headers.TryAddWithoutValidation( "apikey", configuration.PublishableKey );

            if ( body != null )
            {
                request.Content = new StringContent( body, Encoding.UTF8, "application/json" );
            }

            return request;
        }

        private static ChatChurchTokenBag SignChurchToken( Person person, ChatPlatformConfiguration configuration )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return ChatSessionHelper.MintToken( person, rockContext );
            }
        }

        private static void LogFailure( string name, string failure )
        {
            RockLogger.LoggerFactory.CreateLogger<ChatPersonClient>().LogWarning( "The chat platform gave no answer to {Function}, asked as a person: {Failure}.", name, failure );
        }

        private static ChatPersonAnswer Refuse( string code, int statusCode = 0 )
        {
            return new ChatPersonAnswer
            {
                Code = code,
                StatusCode = statusCode,
                Message = code == SessionRefusedCode ? "Chat is not available to you right now." : "Chat could not be reached. Try again in a minute."
            };
        }

        #endregion Methods

        #region Support Classes

        /// <summary>
        /// One person's platform token, kept in memory only.
        /// </summary>
        private sealed class PersonToken
        {
            public SemaphoreSlim Gate { get; } = new SemaphoreSlim( 1, 1 );

            public string Value { get; set; }

            public DateTime ExpiresAtUtc { get; set; }
        }

        #endregion Support Classes
    }

    /// <summary>
    /// What the platform answered to a call made as one person.
    /// </summary>
    internal sealed class ChatPersonAnswer
    {
        /// <summary>
        /// The code of a call the platform did.
        /// </summary>
        internal const string OkCode = "ok";

        /// <summary>
        /// Gets or sets "ok", or the refusal's stable code.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// Gets or sets the refusal's sentence.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets the answer, or null where it was refused.
        /// </summary>
        public JToken Value { get; set; }

        /// <summary>
        /// Gets or sets how long to wait before asking again, where the platform said.
        /// </summary>
        public int? WaitSeconds { get; set; }

        /// <summary>
        /// Gets or sets the HTTP status, or zero where nothing answered.
        /// </summary>
        public int StatusCode { get; set; }

        /// <summary>
        /// Gets a value indicating whether the platform did what was asked.
        /// </summary>
        public bool IsOk => Code == OkCode;
    }
}
