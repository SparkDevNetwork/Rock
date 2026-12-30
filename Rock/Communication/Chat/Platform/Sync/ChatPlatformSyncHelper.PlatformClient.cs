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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Session;

namespace Rock.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// The transport to the chat platform, in its own file because it owns an HttpClient and every
    /// other part of the helper is stateless.
    /// </summary>
    public static partial class ChatPlatformSyncHelper
    {
        /// <summary>
        /// A conversation with the chat platform over one HttpClient: the credential exchange, the
        /// submission and status reads for one sync run, and the pushes the immediate sync keeps
        /// one client for the process to send.
        /// </summary>
        /// <remarks>
        /// Nothing here throws at its caller over an answer. The platform refuses with a 422 and its
        /// history row committed, so the body of a 422 is read like any other.
        /// </remarks>
        internal sealed partial class PlatformClient : IDisposable
        {
            // The submission surface takes the body as one raw text value; a JSON content type is
            // parsed on the way in and the function is never reached.
            private const string SubmitPath = "/rest/v1/rpc/sync_submit";

            private const string StatusPath = "/rest/v1/rpc/sync_status";

            private const string PushPath = "/rest/v1/rpc/sync_push";

            private const string ExchangePath = "/functions/v1/token-exchange";

            private const string UnregisterDevicePath = "/rest/v1/rpc/chat_unregister_device";

            private const string SystemMessagePath = "/rest/v1/rpc/chat_send_system_message";

            private const string KeptOutPath = "/rest/v1/rpc/chat_sync_kept_out";

            private const string AccessPath = "/rest/v1/rpc/chat_access";

            private const string ClosePath = "/rest/v1/rpc/chat_close";

            private const string OpenPath = "/rest/v1/rpc/chat_open";

            private const string ClaimEventsPath = "/rest/v1/rpc/chat_rock_events_claim";

            private const string AckEventsPath = "/rest/v1/rpc/chat_rock_events_ack";

            private const string SetRockPath = "/rest/v1/rpc/chat_set_rock";

            // An administrator waits for it, a sign-in included.
            internal static readonly TimeSpan DoorTimeout = TimeSpan.FromSeconds( 15 );

            // The platform refuses more than these in one call, so a caller never sends more.
            internal const int MaximumClaim = 50;

            internal const int MaximumAck = 200;

            // Estimates, revisited when the platform is measured at full scale.
            internal const int TransportAttempts = 3;

            private static readonly TimeSpan TransportRetryDelay = TimeSpan.FromSeconds( 2 );

            // A drain pass holds the church's pending row for about a second at the largest church
            // measured and up to about nine at five times it, so the two waits the attempts leave
            // outlast the longer. Estimates, from local measurement.
            private static readonly TimeSpan BusyRetryDelay = TimeSpan.FromSeconds( 5 );

            // An operator's backoff hours out is saved by the run for the schedule to honour, not
            // waited for inside it.
            internal static readonly TimeSpan BusyRetryCeiling = TimeSpan.FromSeconds( 30 );

            // HttpClient's own default, named so the Sync Now budget can count it.
            internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds( 100 );

            // A platform token lasts about five minutes, and slow submission attempts followed by the
            // poll can outlast it. An estimate: enough for one more request to arrive before expiry.
            private static readonly TimeSpan TokenRefreshMargin = TimeSpan.FromSeconds( 60 );

            // Closer than this is the time an answer took to arrive, not a clock worth naming.
            private static readonly TimeSpan ClockSkewWorthReporting = TimeSpan.FromSeconds( 30 );

            // Postgres's code for a statement cancelled by its timeout. The data API runs the call in
            // one transaction, so it rolled back whole and the same submission id may be sent again.
            private const string StatementTimeoutCode = "57014";

            // Postgres's code for the call it ended to free another of a deadlock, rolled back whole too.
            private const string DeadlockCode = "40P01";

            // The data API's code for a function the platform does not have.
            private const string MissingFunctionCode = "PGRST202";

            private const string PostKeyArgument = "p_client_key";

            private readonly ChatPlatformConfiguration _configuration;

            private readonly HttpMessageHandler _handler;

            private readonly HttpClient _httpClient;

            // A wait rather than a lock, because a push's sign-in is awaited, so pushes that arrive
            // together share one exchange.
            private readonly SemaphoreSlim _signIn = new SemaphoreSlim( 1, 1 );

            /// <summary>
            /// Creates the client.
            /// </summary>
            /// <param name="configuration">The church's chat settings.</param>
            /// <param name="handler">The transport, or null for the ordinary one.</param>
            public PlatformClient( ChatPlatformConfiguration configuration, HttpMessageHandler handler = null )
            {
                if ( configuration == null )
                {
                    throw new ArgumentNullException( nameof( configuration ) );
                }

                _configuration = configuration;
                _handler = handler;
                _httpClient = handler == null ? new HttpClient() : new HttpClient( handler );
                _httpClient.Timeout = RequestTimeout;

                Wait = duration => Thread.Sleep( duration );
                Clock = () => DateTime.UtcNow;
            }

            /// <summary>
            /// How the client waits. Replaced where a caller does not want a real wait.
            /// </summary>
            public Action<TimeSpan> Wait { get; set; }

            /// <summary>
            /// Where the client reads the time, for the elapsed half of a poll budget.
            /// </summary>
            public Func<DateTime> Clock { get; set; }

            /// <summary>
            /// The platform token the data calls are made under; never the church token, which the
            /// data API cannot verify.
            /// </summary>
            public string PlatformToken { get; internal set; }

            /// <summary>
            /// When the platform token expires by <see cref="Clock"/>, or null where the exchange did
            /// not say, in which case the token is never exchanged again.
            /// </summary>
            public DateTime? PlatformTokenExpiresAtUtc { get; internal set; }

            /// <summary>
            /// Mints the church's sync token and exchanges it for a platform token.
            /// </summary>
            /// <param name="failure">Why there is no token, when there is none.</param>
            /// <returns>True where the client now holds a platform token.</returns>
            /// <remarks>
            /// Called before the church is read, since what the platform says of its door must be learned
            /// first, and again by the client itself when the platform token is near its end, as after
            /// a long read.
            /// </remarks>
            public bool SignIn( out string failure )
            {
                return Exchange( MintChurchToken(), out failure );
            }

            /// <summary>
            /// Exchanges a church token for a platform token.
            /// </summary>
            /// <param name="churchToken">The church's sync token, or a person's token for a call made as that person.</param>
            /// <param name="failure">Why there is no token, when there is none.</param>
            /// <returns>True where the client now holds a platform token.</returns>
            public bool Exchange( string churchToken, out string failure )
            {
                PlatformToken = null;
                PlatformTokenExpiresAtUtc = null;

                if ( churchToken.IsNullOrWhiteSpace() )
                {
                    failure = "this organization could not sign a request to the chat platform";
                    return false;
                }

                string refusal = null;

                // The same attempts as a submission: the exchange changes nothing, so it is always
                // safe to repeat.
                var unreached = SendWithRetry(
                    () => BuildExchangeRequest( churchToken ),
                    ( response, statusCode, body ) =>
                    {
                        if ( AcceptPlatformToken( response, body ) )
                        {
                            return;
                        }

                        var code = ( string ) body?["error"]?["code"];
                        refusal = "the chat platform refused this organization's credential: "
                            + ( code.IsNotNullOrWhiteSpace() ? code : "HTTP " + statusCode )
                            + DescribeClockSkew( code, response.Headers.Date );
                    } );

                failure = unreached == null ? refusal : "the chat platform could not be reached to exchange this organization's credential: " + unreached;
                return PlatformToken != null;
            }

            /// <summary>
            /// Takes one push token out of push, under the person's platform token this client
            /// exchanged for, so the platform removes it within that person's church, whoever
            /// registered it there.
            /// </summary>
            /// <param name="deviceToken">The push token.</param>
            /// <returns>True where it was removed, false where the church held no such token, null where the call failed.</returns>
            public bool? UnregisterDevice( string deviceToken )
            {
                bool? removed = null;
                var body = new JObject { ["p_token"] = deviceToken }.ToString( Formatting.None );

                // Retried as a sign-out's other calls are. A retry can land after the next person on
                // this browser turned push on: the browser ended the address this token stands for when
                // the last person left, or the desktop app forgot the installation, so theirs is another
                // token and this removes nothing of theirs. Where it could not be ended, chat registers
                // nobody until it is.
                SendWithRetry(
                    () => BuildDataRequest( UnregisterDevicePath, new StringContent( body, Encoding.UTF8, "application/json" ) ),
                    ( response, statusCode, answer ) =>
                    {
                        if ( response.IsSuccessStatusCode && answer?["removed"]?.Type == JTokenType.Boolean )
                        {
                            removed = ( bool ) answer["removed"];
                        }
                    } );

                return removed;
            }

            /// <summary>
            /// Sends a request until an answer arrives that says the call completed, waiting between
            /// attempts, and reads that answer.
            /// </summary>
            /// <param name="buildRequest">Builds the request for one attempt, because a request message cannot be sent twice.</param>
            /// <param name="read">Reads a completed answer from the response, its status code and its body.</param>
            /// <returns>Why the last attempt got no completed answer, or null where one did and was read.</returns>
            private string SendWithRetry( Func<HttpRequestMessage> buildRequest, Action<HttpResponseMessage, int, JObject> read )
            {
                string lastFailure = null;
                var retryDelay = TransportRetryDelay;

                for ( var attempt = 0; attempt < TransportAttempts; attempt++ )
                {
                    if ( attempt > 0 )
                    {
                        Wait( retryDelay );
                    }

                    retryDelay = TransportRetryDelay;

                    HttpResponseMessage response;
                    try
                    {
                        using ( var request = buildRequest() )
                        {
                            response = _httpClient.SendAsync( request ).GetAwaiter().GetResult();
                        }
                    }
                    catch ( Exception exception )
                    {
                        // The innermost message, because the wrappers above it name this code rather
                        // than what went wrong.
                        var innermost = exception;
                        while ( innermost.InnerException != null )
                        {
                            innermost = innermost.InnerException;
                        }

                        lastFailure = innermost.Message;
                        continue;
                    }

                    using ( response )
                    {
                        var statusCode = ( int ) response.StatusCode;
                        var body = ReadBody( response );

                        var unfinished = DescribeUnfinishedAnswer( statusCode, body );
                        if ( unfinished != null )
                        {
                            lastFailure = unfinished;
                            continue;
                        }

                        // Busy is the platform's own answer, so the last attempt's is read like any
                        // other and the run can name it.
                        var busyDelay = BusyRetryDelayFor( statusCode, body );
                        var isLastAttempt = attempt == TransportAttempts - 1;
                        if ( busyDelay.HasValue && !isLastAttempt )
                        {
                            retryDelay = busyDelay.Value;
                            continue;
                        }

                        NoteRefusal( ( string ) body?["error_code"] ?? ( string ) body?["message"] );
                        read( response, statusCode, body );
                        return null;
                    }
                }

                return lastFailure;
            }

            /// <summary>
            /// Exchanges again when the platform token is near its end, keeping the token held where
            /// the exchange fails, since it may still be good for the request about to be made.
            /// </summary>
            private void RefreshTokenIfExpiring()
            {
                var isExpiring = PlatformTokenExpiresAtUtc.HasValue && PlatformTokenExpiresAtUtc.Value - Clock() < TokenRefreshMargin;
                if ( !isExpiring )
                {
                    return;
                }

                var heldToken = PlatformToken;
                var heldExpiry = PlatformTokenExpiresAtUtc;

                if ( !SignIn( out _ ) )
                {
                    PlatformToken = heldToken;
                    PlatformTokenExpiresAtUtc = heldExpiry;
                }
            }

            /// <summary>
            /// Where a refusal is about the church token's times, how far this server's clock is from
            /// the platform's, as a clause; otherwise an empty string.
            /// </summary>
            /// <remarks>
            /// The church token's times come from this server's clock, so a clock minutes out is
            /// refused on every run, and the code alone does not say the clock is what to fix.
            /// </remarks>
            private string DescribeClockSkew( string code, DateTimeOffset? platformTime )
            {
                var isAboutTokenTimes = code == "auth.stale_token" || code == "auth.invalid_token";
                if ( !isAboutTokenTimes || !platformTime.HasValue )
                {
                    return string.Empty;
                }

                var offset = platformTime.Value.UtcDateTime - Clock();
                if ( offset.Duration() <= ClockSkewWorthReporting )
                {
                    return string.Empty;
                }

                return string.Format( CultureInfo.InvariantCulture,
                    ", and this server's clock is {0:0} s {1} the chat platform",
                    offset.Duration().TotalSeconds,
                    offset > TimeSpan.Zero ? "behind" : "ahead of" );
            }

            /// <summary>
            /// Why an answer says the call never completed, so the same request may be sent again, or
            /// null where it is an answer to read.
            /// </summary>
            private static string DescribeUnfinishedAnswer( int statusCode, JObject body )
            {
                if ( statusCode == 502 || statusCode == 503 || statusCode == 504 )
                {
                    return "it answered HTTP " + statusCode;
                }

                if ( statusCode == 500 && ( string ) body?["code"] == StatementTimeoutCode )
                {
                    return "it was busy and cancelled the call at its statement timeout (" + StatementTimeoutCode + ")";
                }

                if ( statusCode == 500 && ( string ) body?["code"] == DeadlockCode )
                {
                    return "it ended the call to free a deadlock (" + DeadlockCode + ")";
                }

                return null;
            }

            /// <summary>
            /// How long to wait before sending again where the drain held the church's pending row
            /// when the submission arrived, or null where the answer is not that one: long enough to
            /// outlast a drain pass, or until the time the answer advises, up to a ceiling.
            /// </summary>
            private TimeSpan? BusyRetryDelayFor( int statusCode, JObject body )
            {
                var isBusy = statusCode == 422 && ( string ) body?["error_code"] == BusyCode;
                if ( !isBusy )
                {
                    return null;
                }

                var advisedUntil = ReadTime( body["sync_backoff_until"] );
                var untilAdvised = advisedUntil.HasValue ? advisedUntil.Value.UtcDateTime - Clock() : TimeSpan.Zero;

                if ( untilAdvised <= BusyRetryDelay )
                {
                    return BusyRetryDelay;
                }

                return untilAdvised < BusyRetryCeiling ? untilAdvised : BusyRetryCeiling;
            }

            /// <summary>
            /// Asks whether the church's chat is open and how often it was closed, before a full copy is
            /// read, so that the copy can say which closing it was read after.
            /// </summary>
            /// <param name="door">The answer, or null on a platform from before it kept one, which takes a copy without it.</param>
            /// <param name="failure">Why it is not known, or null where it is.</param>
            /// <returns>True where a copy may be read.</returns>
            public bool TryReadDoor( out ChatDoorAnswer door, out string failure )
            {
                ChatDoorAnswer answer = null;
                string problem = null;

                var unreached = SendWithRetry(
                    () => BuildSyncRequest( AccessPath, new StringContent( "{}", Encoding.UTF8, "application/json" ) ),
                    ( response, statusCode, body ) =>
                    {
                        answer = response.IsSuccessStatusCode ? ReadDoorAnswer( body ) : null;

                        if ( answer == null && ( string ) body?["code"] != MissingFunctionCode )
                        {
                            problem = "the chat platform did not say whether chat is open: " + ( ( string ) body?["message"] ?? "HTTP " + statusCode );
                        }
                    } );

                door = answer;
                failure = unreached == null ? problem : "the chat platform could not be reached to ask whether chat is open: " + unreached;

                return failure == null;
            }

            /// <summary>
            /// Asks where the church's chat stands.
            /// </summary>
            /// <param name="cancellationToken">Ends the call.</param>
            /// <returns>The door, or why it is not known.</returns>
            public Task<DoorCall> ReadDoorAsync( CancellationToken cancellationToken )
            {
                return CallDoorAsync( AccessPath, new JObject(), cancellationToken );
            }

            /// <summary>
            /// Closes the church's chat to people and stops what it sends. Each call counts as a closing
            /// and ends the proof of every copy read before it, so it is made again only where its answer
            /// was lost. <see cref="ReadDoorAsync"/> says when nothing begun before is left.
            /// </summary>
            /// <param name="cancellationToken">Ends the call.</param>
            /// <returns>The door, closed, or why it is not known to be.</returns>
            public Task<DoorCall> CloseDoorAsync( CancellationToken cancellationToken )
            {
                return CallDoorAsync( ClosePath, new JObject(), cancellationToken );
            }

            /// <summary>
            /// Opens the church's chat on the proof of a full copy that was applied. Safe to repeat.
            /// </summary>
            /// <param name="submissionId">The copy.</param>
            /// <param name="cancellationToken">Ends the call.</param>
            /// <returns>The door, open, or why it is not.</returns>
            public Task<DoorCall> OpenDoorAsync( Guid submissionId, CancellationToken cancellationToken )
            {
                return CallDoorAsync( OpenPath, new JObject { ["p_submission_id"] = submissionId.ToString( "D" ) }, cancellationToken );
            }

            private async Task<DoorCall> CallDoorAsync( string path, JObject request, CancellationToken cancellationToken )
            {
                var answer = await PostAsync( path, request, cancellationToken ).ConfigureAwait( false );
                var door = answer.Failure == null ? ReadDoorAnswer( answer.Body as JObject ) : null;

                return new DoorCall
                {
                    Door = door,
                    Failure = door != null ? null : answer.Failure ?? "the chat platform gave an answer that could not be read",
                    RefusalCode = answer.RefusalCode,
                    RefusalDetail = answer.RefusalDetail
                };
            }

            private static ChatDoorAnswer ReadDoorAnswer( JObject body )
            {
                if ( body?["epoch"]?.Type != JTokenType.Integer || body["is_open"]?.Type != JTokenType.Boolean )
                {
                    return null;
                }

                return new ChatDoorAnswer
                {
                    IsOpen = ( bool ) body["is_open"],
                    Epoch = ( long ) body["epoch"],
                    IsSettled = body["settled"]?.Type == JTokenType.Boolean && ( bool ) body["settled"],
                    IsWhole = body["reason"] != null,
                    IsEnded = ( string ) body["reason"] == "ended",
                    ServiceEndsAt = ReadTime( body["service_ends_at"] ),
                    RockIdentity = ( string ) body["rock_identity"]
                };
            }

            /// <summary>
            /// Submits one restatement and reads the acknowledgement, whatever status it arrives with.
            /// </summary>
            /// <param name="submissionId">The idempotency key, used for every attempt.</param>
            /// <param name="payload">The body, as the UTF-8 bytes it was written as.</param>
            /// <param name="headers">The submission headers.</param>
            /// <returns>The acknowledgement. Never null, and never an exception.</returns>
            /// <remarks>
            /// The same id on every attempt: a request that timed out may have arrived, and the
            /// platform answers a repeated id with the outcome it already recorded. A busy answer
            /// recorded nothing, so the same id is ingested once the drain lets go.
            /// </remarks>
            public Acknowledgement Submit( Guid submissionId, ArraySegment<byte> payload, IDictionary<string, string> headers )
            {
                Acknowledgement acknowledgement = null;

                var unreached = SendWithRetry(
                    () =>
                    {
                        RefreshTokenIfExpiring();

                        // Built per attempt, because a request message cannot be sent twice; the body
                        // buffer is wrapped, not copied.
                        var content = new ByteArrayContent( payload.Array, payload.Offset, payload.Count );
                        content.Headers.ContentType = new MediaTypeHeaderValue( "text/plain" ) { CharSet = "utf-8" };

                        var request = BuildSyncRequest( SubmitPath, content );

                        foreach ( var header in headers )
                        {
                            request.Headers.TryAddWithoutValidation( header.Key, header.Value );
                        }

                        request.Headers.TryAddWithoutValidation( SubmissionIdHeader, submissionId.ToString() );

                        return request;
                    },
                    ( response, statusCode, body ) => acknowledgement = ReadAcknowledgement( submissionId, statusCode, body ) );

                return acknowledgement ?? new Acknowledgement { SubmissionId = submissionId, TransportDetail = unreached };
            }

            /// <summary>
            /// Reads what became of a submission, waiting inside the budget for the queue to reach it.
            /// </summary>
            /// <param name="submissionId">The submission to read.</param>
            /// <param name="budget">How long to keep asking.</param>
            /// <returns>The outcome, or null where nothing readable came back at all.</returns>
            public Outcome Poll( Guid submissionId, PollBudget budget )
            {
                var start = Clock();
                Outcome outcome = null;
                var attempts = 0;

                while ( true )
                {
                    // A read that could not be made leaves the last one standing.
                    var read = ReadStatus( submissionId );
                    if ( read != null )
                    {
                        outcome = read;
                    }

                    attempts++;

                    if ( outcome != null && outcome.Status.HasValue && outcome.Status.Value != SubmissionStatus.Accepted )
                    {
                        return outcome;
                    }

                    if ( attempts >= budget.MaxAttempts )
                    {
                        return outcome;
                    }

                    Wait( budget.Interval );

                    if ( Clock() - start >= budget.Duration )
                    {
                        return outcome;
                    }
                }
            }

            /// <summary>
            /// Reads what became of a submission, once.
            /// </summary>
            /// <param name="submissionId">The submission to read.</param>
            /// <returns>The outcome, or null where nothing readable came back.</returns>
            public Outcome ReadStatus( Guid submissionId )
            {
                RefreshTokenIfExpiring();

                var question = new JObject { ["p_submission_id"] = submissionId.ToString() };
                var content = new StringContent( question.ToString( Formatting.None ), Encoding.UTF8, "application/json" );

                HttpResponseMessage response;
                try
                {
                    response = _httpClient.SendAsync( BuildSyncRequest( StatusPath, content ) ).GetAwaiter().GetResult();
                }
                catch
                {
                    // The run falls back to what the acknowledgement already told it.
                    return null;
                }

                using ( response )
                {
                    var body = ReadBody( response );
                    if ( !response.IsSuccessStatusCode )
                    {
                        NoteRefusal( ( string ) body?["message"] );
                    }

                    // A status this build does not know is no read at all.
                    var outcome = ReadOutcome( body, submissionId );

                    return outcome != null && outcome.Status.HasValue ? outcome : null;
                }
            }

            /// <summary>
            /// Pushes the rows one save touched, once, signing in first where the token held is near
            /// its end.
            /// </summary>
            /// <param name="push">The rows and the moment they were read at.</param>
            /// <param name="cancellationToken">Ends the push when its time is up.</param>
            /// <returns>
            /// Applied where the platform took the push, Refused where it refused the rows themselves,
            /// RefusedWhole where it refused the push whatever its rows, OutOfReach where it would take
            /// no push now, and Pending otherwise, a push it was too slow for included. Never an exception.
            /// </returns>
            /// <remarks>
            /// It sends once and does not wait. A push that did not land is owed by its caller, which
            /// reads the rows again before sending them, so a resend never states what has changed since.
            /// </remarks>
            public async Task<PushOutcome> PushAsync( PushBody push, CancellationToken cancellationToken )
            {
                try
                {
                    if ( !await EnsureSignedInAsync( cancellationToken ).ConfigureAwait( false ) )
                    {
                        return PushOutcome.OutOfReach;
                    }

                    // JSON, unlike a submission's raw text, because a push is a few rows and the
                    // platform parses it on the way in.
                    var content = new StringContent( push.Body.ToString( Formatting.None ), Encoding.UTF8, "application/json" );

                    using ( var request = BuildSyncRequest( PushPath, content ) )
                    {
                        request.Headers.TryAddWithoutValidation( ReadTimeHeader, FormatReadTime( push.ReadAtUtc ) );
                        request.Headers.TryAddWithoutValidation( ContractHeader, ChatWireContract.ComputedHash );

                        using ( var response = await _httpClient.SendAsync( request, cancellationToken ).ConfigureAwait( false ) )
                        {
                            var body = await ReadBodyAsync( response ).ConfigureAwait( false );

                            // Taken as well where the platform passed rows over because it already
                            // holds a newer reading of them. Its answer always counts the members; a
                            // 200 that does not is another's, a maintenance page say.
                            if ( response.StatusCode == HttpStatusCode.OK && body?["members"] is JObject )
                            {
                                push.IsAnyPassedOver = WarnPassedOver( body );
                                return PushOutcome.Applied;
                            }

                            // A refusal names its code in the message, as the data API reports a raise.
                            var code = ( string ) body?["message"] ?? ( string ) body?["code"] ?? "HTTP " + ( int ) response.StatusCode;

                            LogPushFailure( new InvalidOperationException( "The chat platform refused an immediate chat sync push: " + code ) );
                            NoteRefusal( code );

                            if ( code == "sync.bad_header" || code == "sync.stale_read" )
                            {
                                return PushOutcome.RefusedWhole;
                            }

                            if ( IsOutOfReach( response.StatusCode, code ) )
                            {
                                return PushOutcome.OutOfReach;
                            }

                            return IsRowRefusal( response.StatusCode, code, ( string ) body?["code"] ) ? PushOutcome.Refused : PushOutcome.Pending;
                        }
                    }
                }
                catch ( HttpRequestException exception )
                {
                    LogPushFailure( exception );
                    return PushOutcome.OutOfReach;
                }
                catch ( Exception exception )
                {
                    // Out of time included, which may be this push's size and says nothing of the next.
                    LogPushFailure( exception );
                    return PushOutcome.Pending;
                }
            }

            /// <summary>
            /// Whether an answer that took no push says that none would be taken now: nothing behind
            /// the gateway answers, something else answers in the platform's place, or the platform
            /// takes nothing from this Rock until a setting, a release or a
            /// clock is put right, or somebody confirms that chat belongs to it.
            /// </summary>
            /// <param name="status">The response's status.</param>
            /// <param name="code">The code the platform named.</param>
            /// <returns>True where sending anything else now would fail as well.</returns>
            private static bool IsOutOfReach( HttpStatusCode status, string code )
            {
                switch ( code )
                {
                    case "sync.kill_switch":
                    case "sync.contract_mismatch":
                    case "sync.future_read":
                    case OtherRockCode:
                        return true;
                }

                return status == HttpStatusCode.BadGateway || status == HttpStatusCode.ServiceUnavailable || status == HttpStatusCode.OK;
            }

            /// <summary>
            /// Whether an answer without a code of the platform's own still turns the call itself
            /// away, so the same call would be again. A server's error, a time that ran out, a limit
            /// and a sign-in no longer good are about no call and pass.
            /// </summary>
            /// <param name="status">The response's status.</param>
            /// <returns>True where making the same call again is of no use.</returns>
            private static bool IsTurnedAway( HttpStatusCode status )
            {
                return ( int ) status >= 400 && ( int ) status < 500
                    && status != HttpStatusCode.Unauthorized
                    && status != HttpStatusCode.RequestTimeout
                    && ( int ) status != 429;
            }

            /// <summary>
            /// Whether a refusal is the platform's own word about the rows a push carries. A gateway
            /// can answer with the same status and nothing said, which is about no row and comes
            /// right without one changing.
            /// </summary>
            /// <param name="status">The response's status.</param>
            /// <param name="code">The code the platform named.</param>
            /// <param name="sqlState">The database's own code, or null where the answer is not the data API's.</param>
            /// <returns>True where the same rows would be refused again, and fewer of them may not be.</returns>
            private static bool IsRowRefusal( HttpStatusCode status, string code, string sqlState )
            {
                // Fewer rows are what cures a body that is too large, whoever says so.
                if ( status == HttpStatusCode.RequestEntityTooLarge )
                {
                    return true;
                }

                if ( status != HttpStatusCode.BadRequest && ( int ) status != 422 )
                {
                    return false;
                }

                // The sync's own refusals, and the database's of a value or by a constraint, which
                // are its classes 22 and 23.
                return code.StartsWith( "sync.", StringComparison.Ordinal )
                    || ( sqlState != null
                        && ( sqlState.StartsWith( "22", StringComparison.Ordinal ) || sqlState.StartsWith( "23", StringComparison.Ordinal ) ) );
            }

            /// <summary>
            /// Posts into a channel under the church's sync credential: a text message under a named
            /// person, or a system line when none is named. Once, since only a caller with a key may
            /// ask again after a lost answer without the post showing twice.
            /// </summary>
            /// <param name="channelGuid">The channel, which is the chat group's Guid.</param>
            /// <param name="body">The message.</param>
            /// <param name="senderAliasGuid">The primary alias the message is under, or null for a system line.</param>
            /// <param name="systemKind">What a system line is about, as the platform names it, or null where it names nothing.</param>
            /// <param name="postKey">The key the platform knows the post by when it is asked for again, or null for none.</param>
            /// <param name="cancellationToken">Ends the post when its time is up.</param>
            /// <returns>The message's id, or the platform's code and sentence for why there is none. Never an exception.</returns>
            public async Task<(long? Id, string Code, string Message)> SendSystemMessageAsync( Guid channelGuid, string body, Guid? senderAliasGuid, string systemKind, Guid? postKey, CancellationToken cancellationToken )
            {
                try
                {
                    if ( !await EnsureSignedInAsync( cancellationToken ).ConfigureAwait( false ) )
                    {
                        return (null, "rpc.unavailable", "this organization could not sign in to the chat platform");
                    }

                    var request = new JObject
                    {
                        ["p_channel_id"] = channelGuid.ToString( "D" ),
                        ["p_body"] = body,
                        ["p_sender_alias"] = senderAliasGuid.HasValue ? senderAliasGuid.Value.ToString( "D" ) : null
                    };

                    // Named only when there is one, so a post that names none, a workflow's, reads
                    // the same to a platform of any version.
                    if ( systemKind != null )
                    {
                        request["p_system_kind"] = systemKind;
                    }

                    if ( postKey.HasValue )
                    {
                        request[PostKeyArgument] = postKey.Value.ToString( "D" );
                    }

                    var content = new StringContent( request.ToString( Formatting.None ), Encoding.UTF8, "application/json" );

                    using ( var message = BuildSyncRequest( SystemMessagePath, content ) )
                    using ( var response = await _httpClient.SendAsync( message, cancellationToken ).ConfigureAwait( false ) )
                    {
                        var answer = await ReadBodyAsync( response ).ConfigureAwait( false );
                        var id = answer?["id"];

                        if ( response.IsSuccessStatusCode && id != null && id.Type == JTokenType.Integer )
                        {
                            return (( long ) id, null, null);
                        }

                        if ( IsPostKeyUnknown( request, answer ) )
                        {
                            return await SendSystemMessageAsync( channelGuid, body, senderAliasGuid, systemKind, null, cancellationToken ).ConfigureAwait( false );
                        }

                        // A refusal names its code in the message, its sentence in the hint and the
                        // text for a log in the details, as the data API reports a raise.
                        var code = ( string ) answer?["message"] ?? "HTTP " + ( int ) response.StatusCode;
                        NoteRefusal( code );

                        // Any other words are a gateway's or the database's own.
                        if ( !PlatformCodeShape.IsMatch( code ) )
                        {
                            return (null, IsTurnedAway( response.StatusCode ) ? "rpc.bad_request" : "rpc.unavailable", "the chat platform could not take the post: " + code);
                        }

                        var sentence = ( string ) answer?["hint"] ?? ( string ) answer?["details"] ?? "the chat platform refused the post";

                        return (null, code, sentence);
                    }
                }
                catch ( Exception exception )
                {
                    return (null, "rpc.unavailable", "the chat platform could not be reached: " + exception.GetBaseException().Message);
                }
            }

            /// <summary>
            /// Whether a post was turned away for its key alone, by a platform older than the key: it
            /// looks for a function that takes one, finds none and posts nothing.
            /// </summary>
            private static bool IsPostKeyUnknown( JObject request, JToken answer )
            {
                return request.ContainsKey( PostKeyArgument ) && ( string ) ( answer as JObject )?["code"] == MissingFunctionCode;
            }

            /// <summary>
            /// Bound the wait on page load more tightly than an administrator's save.
            /// </summary>
            internal static TimeSpan PointsSettingTimeout( bool? enabled, bool resend )
            {
                return TimeSpan.FromSeconds( enabled.HasValue || resend ? 10 : 3 );
            }

            /// <summary>
            /// Reads or sets the church's switch. A missing or malformed answer cannot confirm a save.
            /// </summary>
            public async Task<bool?> PointsSettingAsync( bool? enabled, CancellationToken cancellationToken, bool resend = false )
            {
                var request = new JObject();
                if ( enabled.HasValue )
                {
                    request["p_enabled"] = enabled.Value;
                }

                if ( resend )
                {
                    request["p_resend"] = true;
                }

                var answer = await PostAsync( "/rest/v1/rpc/chat_rock_points_setting", request, cancellationToken ).ConfigureAwait( false );
                var value = ( answer.Body as JObject )?["enabled"];

                return value?.Type == JTokenType.Boolean ? ( bool? ) value : null;
            }

            /// <summary>
            /// Names the Rock this church belongs to, after a Rock administrator said that it moved or was
            /// restored, which also makes the platform take its next full copy whatever came before it.
            /// Never without that word: a restore would then go unnoticed.
            /// </summary>
            /// <param name="identity">The database Rock runs on.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>Why the platform does not know it, or null where it does.</returns>
            public async Task<string> SetRockAsync( string identity, CancellationToken cancellationToken )
            {
                var answer = await PostAsync( SetRockPath, new JObject { ["p_rock_identity"] = identity }, cancellationToken ).ConfigureAwait( false );
                if ( answer.Failure != null )
                {
                    return answer.Failure;
                }

                return ( string ) ( answer.Body as JObject )?["rock_identity"] == identity
                    ? null
                    : "the chat platform did not answer with the Rock it was given";
            }

            /// <summary>
            /// Gives the platform everyone the church's own rules keep out of chat, the whole list
            /// each time, so whoever is missing from it is let in again, and beside it everyone who
            /// still owes a birthdate, whose devices it forgets. Sent again, the same lists under the
            /// same read time, where the call did not complete.
            /// </summary>
            /// <param name="readAtUtc">When the list was read, so an older one arriving late changes nothing.</param>
            /// <param name="personAliasGuids">The primary aliases of the people kept out.</param>
            /// <param name="birthDateOwedAliasGuids">The primary aliases of the people who owe a birthdate.</param>
            /// <param name="afterSubmissionId">The full copy known to be applied before the list was read, or null where none was.</param>
            /// <returns>What became of the list, and why the platform does not hold it whole, or null where it does.</returns>
            public (KeptOutStatus Status, string Problem) SendKeptOut( DateTime readAtUtc, IReadOnlyCollection<Guid> personAliasGuids, IReadOnlyCollection<Guid> birthDateOwedAliasGuids, Guid? afterSubmissionId = null )
            {
                var people = new JObject
                {
                    ["p_people"] = new JArray( personAliasGuids.Select( g => g.ToString( "D" ) ) ),
                    ["p_owing"] = new JArray( birthDateOwedAliasGuids.Select( g => g.ToString( "D" ) ) )
                }.ToString( Formatting.None );
                var status = KeptOutStatus.Failed;
                string problem = null;

                var unreached = SendWithRetry(
                    () =>
                    {
                        RefreshTokenIfExpiring();

                        var request = BuildSyncRequest( KeptOutPath, new StringContent( people, Encoding.UTF8, "application/json" ) );
                        request.Headers.TryAddWithoutValidation( ReadTimeHeader, FormatReadTime( readAtUtc ) );

                        if ( afterSubmissionId.HasValue )
                        {
                            request.Headers.TryAddWithoutValidation( AfterSubmissionHeader, afterSubmissionId.Value.ToString( "D" ) );
                        }

                        return request;
                    },
                    ( response, statusCode, body ) =>
                    {
                        var held = body?["kept_out"]?.Type == JTokenType.Integer ? ( int? ) body["kept_out"] : null;

                        if ( !response.IsSuccessStatusCode || !held.HasValue )
                        {
                            problem = "the chat platform refused the call: " + ( ( string ) body?["message"] ?? "HTTP " + statusCode );
                        }
                        else if ( body["superseded"]?.Type == JTokenType.Boolean && ( bool ) body["superseded"] )
                        {
                            // Right after a save this one should be the newest, so another server's clock may be ahead.
                            status = KeptOutStatus.Superseded;
                            problem = "a list with a later read time already stands, so this one changed nothing";
                        }
                        else if ( held.Value < personAliasGuids.Count )
                        {
                            status = KeptOutStatus.Short;
                            problem = $"the chat platform keeps out {held.Value} of the {personAliasGuids.Count} people sent";
                        }
                        else
                        {
                            status = KeptOutStatus.Taken;
                        }
                    } );

                return (status, unreached == null ? problem : "the chat platform could not be reached: " + unreached);
            }

            /// <summary>
            /// Takes up to a page of the events the platform holds for this church, of the kinds
            /// named. Each one is hidden from the next claim for the platform's lease, and comes
            /// back after it unless it is acknowledged.
            /// </summary>
            /// <param name="kinds">The kinds this Rock handles.</param>
            /// <param name="limit">How many at most, from 1 to <see cref="MaximumClaim"/>.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The events, or why there are none. Never an exception.</returns>
            /// <remarks>
            /// Once, without a retry: a claim whose answer was lost has leased its events, so a
            /// second claim would find nothing more, and the next run sees them after the lease.
            /// </remarks>
            public async Task<ClaimedEvents> ClaimEventsAsync( IReadOnlyCollection<string> kinds, int limit, CancellationToken cancellationToken )
            {
                if ( limit < 1 || limit > MaximumClaim )
                {
                    throw new ArgumentOutOfRangeException( nameof( limit ) );
                }

                var request = new JObject
                {
                    ["p_kinds"] = new JArray( kinds ),
                    ["p_limit"] = limit
                };

                var answer = await PostAsync( ClaimEventsPath, request, cancellationToken ).ConfigureAwait( false );
                if ( answer.Failure != null )
                {
                    return new ClaimedEvents { Failure = answer.Failure };
                }

                if ( !( answer.Body is JArray rows ) )
                {
                    return new ClaimedEvents { Failure = "the chat platform answered a claim with something that is not a list of events" };
                }

                var events = new List<PlatformEvent>();
                foreach ( var row in rows.OfType<JObject>() )
                {
                    var eventId = ReadGuid( row["event_id"] );
                    var kind = ( string ) row["kind"];

                    // A row without its id could never be acknowledged, so it is left for its
                    // lease to end and the platform's purge to remove.
                    if ( !eventId.HasValue || kind.IsNullOrWhiteSpace() )
                    {
                        continue;
                    }

                    events.Add( new PlatformEvent
                    {
                        EventId = eventId.Value,
                        Kind = kind,
                        Payload = row["payload"] as JObject,
                        Attempts = row["attempts"]?.Type == JTokenType.Integer ? ( int ) row["attempts"] : 0
                    } );
                }

                return new ClaimedEvents { Events = events };
            }

            /// <summary>
            /// Tells the platform these events are handled, so it deletes them. The platform deletes
            /// only this church's, and answers the same whether an id was another church's or
            /// unknown.
            /// </summary>
            /// <param name="eventIds">The events, at most <see cref="MaximumAck"/>.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>Why the acknowledgement did not land, or null where it did. Never an exception.</returns>
            /// <remarks>
            /// Once, without a retry: an event whose acknowledgement is lost comes back after its
            /// lease, and its handler knows it by its id.
            /// </remarks>
            public async Task<string> AckEventsAsync( IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken )
            {
                if ( eventIds.Count > MaximumAck )
                {
                    throw new ArgumentOutOfRangeException( nameof( eventIds ) );
                }

                if ( eventIds.Count == 0 )
                {
                    return null;
                }

                var request = new JObject
                {
                    ["p_event_ids"] = new JArray( eventIds.Select( id => id.ToString( "D" ) ) )
                };

                var answer = await PostAsync( AckEventsPath, request, cancellationToken ).ConfigureAwait( false );
                var isAcknowledged = ( answer.Body as JObject )?["acked"]?.Type == JTokenType.Integer;

                return answer.Failure ?? ( isAcknowledged ? null : "the chat platform answered an acknowledgement with something that is not one" );
            }

            /// <summary>
            /// Posts one data call under the platform token, signing in first where it is needed,
            /// and reads its answer as any JSON, since a list comes back as an array.
            /// </summary>
            /// <returns>
            /// The answer's body, or why there is no answer to read and, for a refusal, the code the
            /// platform refused with, for a caller that answers each refusal its own way.
            /// </returns>
            private async Task<(JToken Body, string Failure, string RefusalCode, string RefusalDetail)> PostAsync( string path, JObject request, CancellationToken cancellationToken )
            {
                try
                {
                    if ( !await EnsureSignedInAsync( cancellationToken ).ConfigureAwait( false ) )
                    {
                        return (null, "this organization could not sign in to the chat platform", null, null);
                    }

                    var content = new StringContent( request.ToString( Formatting.None ), Encoding.UTF8, "application/json" );

                    using ( var message = BuildSyncRequest( path, content ) )
                    using ( var response = await _httpClient.SendAsync( message, cancellationToken ).ConfigureAwait( false ) )
                    {
                        var text = response.Content == null ? null : await response.Content.ReadAsStringAsync().ConfigureAwait( false );
                        JToken body = null;

                        if ( text.IsNotNullOrWhiteSpace() )
                        {
                            try
                            {
                                using ( var reader = new JsonTextReader( new StringReader( text ) ) { DateParseHandling = DateParseHandling.None } )
                                {
                                    body = JToken.Load( reader );
                                }
                            }
                            catch ( JsonException )
                            {
                                // A gateway that answered in its own words rather than the project's.
                            }
                        }

                        if ( response.IsSuccessStatusCode )
                        {
                            return (body, null, null, null);
                        }

                        // A refusal names its code in the message, as the data API reports a raise.
                        var refusal = ( string ) ( body as JObject )?["message"];
                        var code = refusal ?? "HTTP " + ( int ) response.StatusCode;
                        NoteRefusal( refusal );

                        return (null, "the chat platform refused the call: " + code, refusal, ( string ) ( body as JObject )?["details"]);
                    }
                }
                catch ( Exception exception )
                {
                    return (null, "the chat platform could not be reached: " + exception.GetBaseException().Message, null, null);
                }
            }

            /// <summary>
            /// A response body as JSON, read without blocking, or null where it is not JSON. Dates are
            /// left as written, because Json.NET would turn an instant with an offset into a local time.
            /// </summary>
            private static async Task<JObject> ReadBodyAsync( HttpResponseMessage response )
            {
                var text = response.Content == null ? null : await response.Content.ReadAsStringAsync().ConfigureAwait( false );
                if ( text.IsNullOrWhiteSpace() )
                {
                    return null;
                }

                try
                {
                    using ( var reader = new JsonTextReader( new StringReader( text ) ) { DateParseHandling = DateParseHandling.None } )
                    {
                        return JObject.Load( reader );
                    }
                }
                catch ( JsonException )
                {
                    // A gateway that answered in its own words rather than the project's.
                    return null;
                }
            }

            /// <summary>
            /// Whether the client holds a platform token with enough time left for a request to
            /// arrive before it expires.
            /// </summary>
            private bool HasFreshToken
            {
                get
                {
                    var expiresAt = PlatformTokenExpiresAtUtc;

                    return PlatformToken != null && ( !expiresAt.HasValue || expiresAt.Value - Clock() >= TokenRefreshMargin );
                }
            }

            /// <summary>
            /// Makes sure the client holds a token with time left on it for a push, exchanging once
            /// and without waiting between attempts, since a push has seconds to land.
            /// </summary>
            private async Task<bool> EnsureSignedInAsync( CancellationToken cancellationToken )
            {
                if ( HasFreshToken )
                {
                    return true;
                }

                await _signIn.WaitAsync( cancellationToken ).ConfigureAwait( false );

                try
                {
                    if ( HasFreshToken )
                    {
                        return true;
                    }

                    var churchToken = MintChurchToken();
                    if ( churchToken == null )
                    {
                        LogPushFailure( new InvalidOperationException( "This organization could not sign a request to the chat platform, so an immediate chat sync push was not sent." ) );
                        return false;
                    }

                    using ( var request = BuildExchangeRequest( churchToken ) )
                    using ( var response = await _httpClient.SendAsync( request, cancellationToken ).ConfigureAwait( false ) )
                    {
                        var body = await ReadBodyAsync( response ).ConfigureAwait( false );
                        if ( AcceptPlatformToken( response, body ) )
                        {
                            return true;
                        }

                        var code = ( string ) body?["error"]?["code"] ?? "HTTP " + ( int ) response.StatusCode;
                        LogPushFailure( new InvalidOperationException( "The chat platform refused this organization's credential for an immediate chat sync push: " + code ) );
                        return false;
                    }
                }
                finally
                {
                    _signIn.Release();
                }
            }

            /// <inheritdoc />
            public void Dispose()
            {
                _httpClient.Dispose();
            }

            /// <summary>
            /// Whether this client was built for these settings and this transport, so the immediate
            /// sync may keep sending through it.
            /// </summary>
            /// <param name="configuration">The church's chat settings as just read.</param>
            /// <param name="handler">The transport a test holds, or null.</param>
            /// <returns>True where nothing the client was built from has changed.</returns>
            internal bool IsFor( ChatPlatformConfiguration configuration, HttpMessageHandler handler )
            {
                return _handler == handler
                    && _configuration.TenantId == configuration.TenantId
                    && _configuration.ProjectUrl == configuration.ProjectUrl
                    && _configuration.PublishableKey == configuration.PublishableKey
                    && _configuration.Kid == configuration.Kid
                    && _configuration.PrivateKey == configuration.PrivateKey
                    && _configuration.IsDatabaseUnreadable == configuration.IsDatabaseUnreadable;
            }

            /// <summary>
            /// The church's sync token, or null where this church cannot sign one.
            /// </summary>
            private string MintChurchToken()
            {
                var minted = ChatSessionHelper.TryMintSyncToken( new ChatSessionContext { Configuration = _configuration } );

                return minted.Success ? minted.ChurchToken : null;
            }

            /// <summary>
            /// Holds the platform token an exchange answered with, or holds nothing new where the
            /// answer carries none.
            /// </summary>
            /// <returns>True where the answer carried a token.</returns>
            private bool AcceptPlatformToken( HttpResponseMessage response, JObject body )
            {
                var token = ( string ) body?["access_token"];
                if ( !response.IsSuccessStatusCode || token.IsNullOrWhiteSpace() )
                {
                    return false;
                }

                // The expiry is set first, so a push that reads the token between the two writes
                // never sees a new token with the old token's expiry.
                var expiresIn = ( int? ) body["expires_in"];
                PlatformTokenExpiresAtUtc = expiresIn.HasValue ? Clock().AddSeconds( expiresIn.Value ) : ( DateTime? ) null;
                PlatformToken = token;

                return true;
            }

            /// <summary>
            /// The request that exchanges a church token for a platform token.
            /// </summary>
            private HttpRequestMessage BuildExchangeRequest( string churchToken )
            {
                var request = new HttpRequestMessage( HttpMethod.Post, Url( ExchangePath ) );
                request.Headers.TryAddWithoutValidation( "Authorization", "Bearer " + churchToken );
                request.Headers.TryAddWithoutValidation( "apikey", _configuration.PublishableKey );

                return request;
            }

            /// <summary>
            /// Pauses chat where the platform refused a call because the organization's chat belongs to
            /// another Rock, so this one sends nothing more and drops what it still owed. One that could
            /// not be stored is learned again from the next refusal.
            /// </summary>
            /// <param name="code">The code the platform refused with, or null.</param>
            private void NoteRefusal( string code )
            {
                if ( code != OtherRockCode )
                {
                    return;
                }

                try
                {
                    ChatPlatformConfigurationService.PauseForAnotherRock( _configuration.TenantId );
                }
                catch ( Exception exception )
                {
                    Rock.Model.ExceptionLogService.LogException( exception );
                }
            }

            /// <summary>
            /// A data call made as the church rather than as a person, which says which Rock it comes
            /// from: the platform takes nothing from one that chat no longer belongs to.
            /// </summary>
            /// <exception cref="InvalidOperationException">Rock cannot say which it is, so nothing may be sent.</exception>
            private HttpRequestMessage BuildSyncRequest( string path, HttpContent content )
            {
                var identity = ChatPlatformConfigurationService.ReadDatabaseIdentity();
                if ( identity.IsNullOrWhiteSpace() )
                {
                    throw new InvalidOperationException( "Rock could not read which database it runs on, so nothing was sent." );
                }

                var request = BuildDataRequest( path, content );
                request.Headers.TryAddWithoutValidation( RockHeader, Uri.EscapeDataString( identity ) );

                return request;
            }

            /// <summary>
            /// A data call with its body, carrying the project's key and the platform token.
            /// </summary>
            private HttpRequestMessage BuildDataRequest( string path, HttpContent content )
            {
                var request = new HttpRequestMessage( HttpMethod.Post, Url( path ) ) { Content = content };
                request.Headers.TryAddWithoutValidation( "apikey", _configuration.PublishableKey );
                request.Headers.TryAddWithoutValidation( "Authorization", "Bearer " + PlatformToken );

                return request;
            }

            /// <summary>
            /// A platform address, with one slash between the project and the path however the
            /// project url was typed.
            /// </summary>
            private string Url( string path )
            {
                return ( _configuration.ProjectUrl ?? string.Empty ).TrimEnd( '/' ) + path;
            }

            /// <summary>
            /// Reads the acknowledgement out of a response, for a refusal exactly as for an acceptance.
            /// </summary>
            private static Acknowledgement ReadAcknowledgement( Guid submissionId, int statusCode, JObject body )
            {
                if ( body == null )
                {
                    return new Acknowledgement
                    {
                        SubmissionId = submissionId,
                        HttpStatusCode = statusCode,
                        TransportDetail = "the chat platform answered with something that is not an acknowledgement"
                    };
                }

                // The submissions that cannot own a history row raise, and name their reason in the
                // error's message.
                var errorCode = ( string ) body["error_code"];
                if ( errorCode.IsNullOrWhiteSpace() )
                {
                    errorCode = ( string ) body["message"];
                }

                return new Acknowledgement
                {
                    SubmissionId = ReadGuid( body["submission_id"] ) ?? submissionId,
                    Status = ParseStatus( ( string ) body["status"] ),
                    ErrorCode = errorCode.IsNullOrWhiteSpace() ? null : errorCode,
                    ErrorDetail = ( string ) body["error_detail"],
                    HttpStatusCode = statusCode,
                    PreviousOutcome = ReadOutcome( body["previous_outcome"] as JObject, Guid.Empty ),
                    SyncBackoffUntil = ReadTime( body["sync_backoff_until"] )
                };
            }

            /// <summary>
            /// Reads one recorded outcome block, or null where there is none. A status read and the
            /// previous outcome an acknowledgement carries are the same shape.
            /// </summary>
            private static Outcome ReadOutcome( JObject outcome, Guid fallbackSubmissionId )
            {
                if ( outcome == null )
                {
                    return null;
                }

                return new Outcome
                {
                    SubmissionId = ReadGuid( outcome["submission_id"] ) ?? fallbackSubmissionId,
                    Status = ParseStatus( ( string ) outcome["status"] ),
                    ErrorCode = ( string ) outcome["error_code"],
                    ErrorDetail = ( string ) outcome["error_detail"]
                };
            }

            /// <summary>
            /// A response body as JSON, or null where it cannot be read or is not JSON.
            /// </summary>
            private static JObject ReadBody( HttpResponseMessage response )
            {
                try
                {
                    return ReadBodyAsync( response ).GetAwaiter().GetResult();
                }
                catch
                {
                    return null;
                }
            }

            /// <summary>
            /// A guid from the wire, or null.
            /// </summary>
            private static Guid? ReadGuid( JToken token )
            {
                return Guid.TryParse( ( string ) token, out var parsed ) ? parsed : ( Guid? ) null;
            }

            /// <summary>
            /// An instant from the wire, or null. Parsed round-trip, so the platform's offset is kept.
            /// </summary>
            private static DateTimeOffset? ReadTime( JToken token )
            {
                var value = ( string ) token;
                if ( value.IsNullOrWhiteSpace() )
                {
                    return null;
                }

                var isParsed = DateTimeOffset.TryParse( value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AllowWhiteSpaces, out var parsed );

                return isParsed ? parsed : ( DateTimeOffset? ) null;
            }
        }

        /// <summary>
        /// What a call about the church's door came to.
        /// </summary>
        internal sealed class DoorCall
        {
            /// <summary>
            /// The door as the platform answered, or null where the call failed or was refused.
            /// </summary>
            public ChatDoorAnswer Door { get; set; }

            /// <summary>
            /// Why there is no answer, or null.
            /// </summary>
            public string Failure { get; set; }

            /// <summary>
            /// The code the platform refused with, or null.
            /// </summary>
            public string RefusalCode { get; set; }

            /// <summary>
            /// What the platform added to that code, or null.
            /// </summary>
            public string RefusalDetail { get; set; }
        }

        /// <summary>
        /// One event the platform holds for this church, as a claim hands it over.
        /// </summary>
        internal sealed class PlatformEvent
        {
            /// <summary>
            /// The event's own id: what it is acknowledged by, and what tells a repeat from a new one.
            /// </summary>
            public Guid EventId { get; set; }

            /// <summary>
            /// What the event is about, which decides who handles it.
            /// </summary>
            public string Kind { get; set; }

            /// <summary>
            /// The event's ids and counts, or null where it carried none.
            /// </summary>
            public JObject Payload { get; set; }

            /// <summary>
            /// How many times it has been claimed, this claim included.
            /// </summary>
            public int Attempts { get; set; }
        }

        /// <summary>
        /// What a claim returned: the events, or why there are none.
        /// </summary>
        internal sealed class ClaimedEvents
        {
            /// <summary>
            /// The events claimed, empty where the platform holds none; null where the claim failed.
            /// </summary>
            public List<PlatformEvent> Events { get; set; }

            /// <summary>
            /// Why the claim failed, or null where it did not.
            /// </summary>
            public string Failure { get; set; }
        }
    }
}
