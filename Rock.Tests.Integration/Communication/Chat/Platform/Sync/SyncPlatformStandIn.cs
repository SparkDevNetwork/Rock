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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// Answers each platform call by its path, the way the platform would, and records it.
    /// </summary>
    internal sealed class SyncPlatformStandIn : HttpMessageHandler
    {
        #region Constants

        internal const string ExchangePath = "/functions/v1/token-exchange";

        internal const string AccessPath = "/rest/v1/rpc/chat_access";

        internal const string ClosePath = "/rest/v1/rpc/chat_close";

        internal const string OpenPath = "/rest/v1/rpc/chat_open";

        internal const string SetRockPath = "/rest/v1/rpc/chat_set_rock";

        internal const string SubmitPath = "/rest/v1/rpc/sync_submit";

        internal const string PushPath = "/rest/v1/rpc/sync_push";

        internal const string StatusPath = "/rest/v1/rpc/sync_status";

        internal const string KeptOutPath = "/rest/v1/rpc/chat_sync_kept_out";

        internal const string ExchangedToken = "exchanged.platform.token";

        // The calls the platform takes from any Rock with the organization's credential.
        private static readonly string[] _anyRocksPaths = { ExchangePath, AccessPath, SetRockPath };

        #endregion Constants

        public List<RecordedRequest> Requests { get; } = new List<RecordedRequest>();

        /// <summary>
        /// How many of the people sent the platform answers that it does not hold.
        /// </summary>
        public int KeptOutMissing { get; set; }

        /// <summary>
        /// The highest identity marks a full copy brought, or null where the next one sets them.
        /// </summary>
        private Dictionary<string, long> _marks;

        /// <summary>
        /// Whether the call that names this Rock is never answered.
        /// </summary>
        public bool IsSetRockLost { get; set; }

        /// <summary>
        /// Whether the platform did what that call asks before its answer was lost.
        /// </summary>
        public bool IsSetRockDoneThoughLost { get; set; }

        /// <summary>
        /// Whether the platform records a full copy and its answer never arrives.
        /// </summary>
        public bool IsSubmitAnswerLost { get; set; }

        /// <summary>
        /// The last full copy recorded, as the platform tells of it with the next one.
        /// </summary>
        private string _previousOutcome = "null";

        private readonly HashSet<string> _recorded = new HashSet<string>();

        /// <summary>
        /// The organization's Rock adds people and sends another copy, so a database saved before
        /// that is behind.
        /// </summary>
        public void RockGoesOn()
        {
            _marks = _marks.ToDictionary( m => m.Key, m => m.Value + 1 );
        }

        /// <summary>
        /// Whether the platform lets people in.
        /// </summary>
        public bool IsOpen { get; set; } = true;

        /// <summary>
        /// The Rock it says the organization belongs to: this one unless a test says otherwise.
        /// </summary>
        public string RockIdentity { get; set; } = ChatPlatformConfigurationService.ReadDatabaseIdentity();

        private readonly Dictionary<string, string> _epochs = new Dictionary<string, string>();

        /// <summary>
        /// When the subscription ends, or null for no end.
        /// </summary>
        public DateTimeOffset? ServiceEndsAt { get; set; }

        private bool IsEnded => ServiceEndsAt <= DateTimeOffset.UtcNow;

        /// <summary>
        /// How long the sessions from before the last closing still last, or null where none is left.
        /// </summary>
        public int? SessionsEndingSeconds { get; set; }

        /// <summary>
        /// The calls that never reach the platform.
        /// </summary>
        public HashSet<string> LostPaths { get; } = new HashSet<string>();

        /// <summary>
        /// The code every copy it takes fails with, or null where they are applied.
        /// </summary>
        public string CopyFailure { get; set; }

        private string _applied;

        private string _listedAfter;

        public bool IsKeptOutSuperseded { get; set; }

        /// <summary>
        /// How often the platform says it has closed chat, or null where it is one that cannot say.
        /// </summary>
        public long? AccessEpoch { get; set; }

        /// <summary>
        /// The database code the platform fails that question with, or null where it does not.
        /// </summary>
        public string AccessFailure { get; set; }

        /// <summary>
        /// What happens while it is asked, and whether its answer is from before that.
        /// </summary>
        public Action OnAccess { get; set; }

        public bool IsAccessLearnedFirst { get; set; }

        public bool IsRockLearnedFirst { get; set; }

        /// <summary>
        /// What happens before an opening that is on its way arrives.
        /// </summary>
        public Action OnOpen { get; set; }

        /// <summary>
        /// What happens after chat was opened and before the answer arrives.
        /// </summary>
        public Action OnOpened { get; set; }

        /// <summary>
        /// Whether the platform refuses the church's credential.
        /// </summary>
        public bool IsSignInRefused { get; set; }

        /// <summary>
        /// Whether something begun before the closing is still under way.
        /// </summary>
        public bool IsUnsettled { get; set; }

        /// <summary>
        /// What happens in Rock while a run signs in.
        /// </summary>
        public Action OnExchange { get; set; }

        /// <summary>
        /// How many more full copies it is too busy to take.
        /// </summary>
        public int BusyAnswers { get; set; }

        /// <summary>
        /// Whether the copy before is told of as applied.
        /// </summary>
        public bool IsPreviousApplied { get; set; }

        /// <summary>
        /// What happens in Rock while a full copy is under way.
        /// </summary>
        public Action OnSubmit { get; set; }

        /// <summary>
        /// How many more of those calls end in a deadlock.
        /// </summary>
        public int KeptOutDeadlocks { get; set; }

        public HttpStatusCode KeptOutAnswer { get; set; } = HttpStatusCode.OK;

        /// <summary>
        /// What became of the submission, or null where it was applied.
        /// </summary>
        public JObject StatusAnswer { get; set; }

        /// <summary>
        /// How often it must be asked after each full copy before it has applied it.
        /// </summary>
        public int ReadsUntilApplied { get; set; }

        /// <summary>
        /// What the acknowledgement says became of the submission before.
        /// </summary>
        public JObject PreviousOutcome { get; set; }

        protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
        {
            var path = request.RequestUri.AbsolutePath;
            var body = request.Content == null ? null : request.Content.ReadAsStringAsync().Result;
            var authorization = request.Headers.Authorization;
            string Header( string name ) => request.Headers.TryGetValues( name, out var values ) ? values.Single() : null;
            var rock = Header( "x-sync-rock" ) == null ? null : Uri.UnescapeDataString( Header( "x-sync-rock" ) );

            Requests.Add( new RecordedRequest
            {
                Path = path,
                Body = body,
                ReadAt = Header( "x-sync-read-at" ),
                SubmissionId = Header( "x-sync-submission-id" ),
                DoorEpoch = Header( "x-sync-door-epoch" ),
                AfterSubmission = Header( "x-sync-after-submission" ),
                Urgent = Header( "x-sync-urgent" ),
                Rock = rock,
                Bearer = authorization != null && authorization.Scheme == "Bearer" ? authorization.Parameter : null
            } );

            string answer;

            if ( LostPaths.Contains( path ) )
            {
                throw new HttpRequestException( "The connection was closed." );
            }

            if ( path == OpenPath )
            {
                OnOpen?.Invoke();
            }

            if ( !_anyRocksPaths.Contains( path ) && RockIdentity != null && !string.Equals( rock, RockIdentity, StringComparison.OrdinalIgnoreCase ) )
            {
                return Task.FromResult( new HttpResponseMessage( HttpStatusCode.Conflict )
                {
                    Content = new StringContent( "{\"code\":\"PT409\",\"message\":\"sync.other_rock\"}", System.Text.Encoding.UTF8, "application/json" )
                } );
            }

            if ( path == ExchangePath && IsSignInRefused )
            {
                return Task.FromResult( new HttpResponseMessage( HttpStatusCode.Unauthorized )
                {
                    Content = new StringContent( "{\"error\":{\"code\":\"auth.invalid_token\"}}", System.Text.Encoding.UTF8, "application/json" )
                } );
            }

            if ( path == AccessPath && ( AccessFailure != null || !AccessEpoch.HasValue ) )
            {
                // The second is what a platform from before the question says of a function it lacks.
                return Task.FromResult( new HttpResponseMessage( AccessFailure != null ? HttpStatusCode.InternalServerError : HttpStatusCode.NotFound )
                {
                    Content = new StringContent( "{\"code\":\"" + ( AccessFailure ?? "PGRST202" ) + "\",\"message\":\"made up\"}", System.Text.Encoding.UTF8, "application/json" )
                } );
            }

            if ( path == ExchangePath )
            {
                OnExchange?.Invoke();
                answer = "{\"access_token\":\"" + ExchangedToken + "\",\"token_type\":\"bearer\",\"expires_in\":300}";
            }
            else if ( path == AccessPath )
            {
                var learned = AccessEpoch;
                var named = RockIdentity;
                OnAccess?.Invoke();
                answer = new JObject
                {
                    ["is_open"] = IsOpen && !IsEnded,
                    ["reason"] = IsEnded ? "ended" : IsOpen ? null : "off",
                    ["epoch"] = IsAccessLearnedFirst ? learned : AccessEpoch,
                    ["settled"] = !IsOpen && !IsUnsettled,
                    ["service_ends_at"] = ServiceEndsAt?.ToString( "o" ),
                    ["rock_identity"] = IsRockLearnedFirst ? named : RockIdentity
                }.ToString( Formatting.None );
            }
            else if ( path == ClosePath )
            {
                // At every call, so an opening on its way with an older proof opens nothing.
                AccessEpoch = ( AccessEpoch ?? 0 ) + 1;
                answer = "{\"is_open\":false,\"epoch\":" + AccessEpoch + ",\"settled\":" + ( IsOpen ? "false" : "true" ) + "}";
                IsOpen = false;
            }
            else if ( path == OpenPath )
            {
                var named = ( string ) JObject.Parse( body )["p_submission_id"];
                var isProven = named == _applied && _epochs[_applied] == AccessEpoch.ToString() && _listedAfter == _applied;
                if ( IsEnded || !isProven || SessionsEndingSeconds.HasValue )
                {
                    var refusal = new JObject
                    {
                        ["code"] = "PT409",
                        ["message"] = IsEnded ? "rpc.chat_ended" : !isProven ? "sync.not_applied" : "sync.sessions_ending",
                        ["details"] = SessionsEndingSeconds?.ToString() ?? "made up"
                    };

                    return Task.FromResult( new HttpResponseMessage( HttpStatusCode.Conflict )
                    {
                        Content = new StringContent( refusal.ToString( Formatting.None ), System.Text.Encoding.UTF8, "application/json" )
                    } );
                }

                IsOpen = true;
                answer = "{\"is_open\":true,\"epoch\":" + AccessEpoch + "}";
                OnOpened?.Invoke();
            }
            else if ( path == SubmitPath && BusyAnswers-- > 0 )
            {
                return Task.FromResult( new HttpResponseMessage( ( HttpStatusCode ) 422 )
                {
                    Content = new StringContent( "{\"status\":\"refused\",\"error_code\":\"sync.busy\",\"previous_outcome\":null,\"sync_backoff_until\":null}", System.Text.Encoding.UTF8, "application/json" )
                } );
            }
            else if ( path == SubmitPath )
            {
                OnSubmit?.Invoke();

                var submissionId = request.Headers.GetValues( "x-sync-submission-id" ).First();
                var marks = JsonConvert.DeserializeObject<Dictionary<string, long>>( request.Headers.GetValues( "x-sync-marks" ).Single() );
                var isBehind = _marks != null && marks.Any( m => m.Value < _marks[m.Key] );
                _marks = isBehind ? _marks : marks;

                if ( !isBehind )
                {
                    _recorded.Add( submissionId );
                    _epochs[submissionId] = Header( "x-sync-door-epoch" );
                    RockIdentity = RockIdentity ?? rock;
                }

                var outcome = "{\"submission_id\":\"" + submissionId + "\",\"status\":" + ( isBehind ? "\"refused\",\"error_code\":\"sync.marks_regressed\"" : "\"accepted\",\"error_code\":null" );
                answer = outcome + ",\"previous_outcome\":" + ( PreviousOutcome?.ToString() ?? _previousOutcome ) + ",\"sync_backoff_until\":null}";
                _previousOutcome = ( IsPreviousApplied && !isBehind ? outcome.Replace( "accepted", "applied" ) : outcome ) + ",\"drained_at\":null}";

                if ( IsSubmitAnswerLost )
                {
                    throw new HttpRequestException( "The connection was closed." );
                }
            }
            else if ( path == SetRockPath )
            {
                if ( !IsSetRockLost || IsSetRockDoneThoughLost )
                {
                    _marks = null;
                    RockIdentity = ( string ) JObject.Parse( body )["p_rock_identity"];
                }

                if ( IsSetRockLost )
                {
                    throw new HttpRequestException( "The connection was closed." );
                }

                answer = new JObject { ["rock_identity"] = JObject.Parse( body )["p_rock_identity"] }.ToString( Formatting.None );
            }
            else if ( path == StatusPath )
            {
                var submissionId = ( string ) JObject.Parse( body )["p_submission_id"];
                var reads = Requests.Count( r => r.Path == path && r.Body == body );

                if ( StatusAnswer == null && CopyFailure == null && _recorded.Contains( submissionId ) && reads > ReadsUntilApplied )
                {
                    _applied = submissionId;
                }

                // It knows nothing of one that never reached it, or that it was too busy to take.
                answer = StatusAnswer?.ToString()
                    ?? ( CopyFailure != null && _recorded.Contains( submissionId )
                        ? new JObject { ["submission_id"] = submissionId, ["status"] = "failed", ["error_code"] = CopyFailure, ["drained_at"] = "2026-09-28T10:00:00+00:00" }.ToString( Formatting.None )
                        : null )
                    ?? ( !_recorded.Contains( submissionId ) ? "null"
                        : "{\"submission_id\":\"" + submissionId + "\",\"status\":\"" + ( reads > ReadsUntilApplied ? "applied" : "accepted" ) + "\",\"error_code\":null,"
                            + "\"drained_at\":\"2026-09-28T10:00:00+00:00\"}" );
            }
            else if ( path == KeptOutPath && KeptOutDeadlocks-- > 0 )
            {
                return Task.FromResult( new HttpResponseMessage( HttpStatusCode.InternalServerError )
                {
                    Content = new StringContent( "{\"code\":\"40P01\",\"message\":\"deadlock detected\"}", System.Text.Encoding.UTF8, "application/json" )
                } );
            }
            else if ( path == KeptOutPath && KeptOutAnswer == HttpStatusCode.OK )
            {
                _listedAfter = Header( "x-sync-after-submission" );
                answer = "{\"kept_out\":" + ( JObject.Parse( body )["p_people"].Count() - KeptOutMissing )
                    + ( IsKeptOutSuperseded ? ",\"superseded\":true}" : "}" );
            }
            else
            {
                return Task.FromResult( new HttpResponseMessage( HttpStatusCode.NotFound ) );
            }

            return Task.FromResult( new HttpResponseMessage( HttpStatusCode.OK )
            {
                Content = new StringContent( answer, System.Text.Encoding.UTF8, "application/json" )
            } );
        }
    }

    /// <summary>
    /// One call Rock made to the stand-in.
    /// </summary>
    internal sealed class RecordedRequest
    {
        public string Path { get; set; }

        public string Body { get; set; }

        public string ReadAt { get; set; }

        public string SubmissionId { get; set; }

        public string DoorEpoch { get; set; }

        public string AfterSubmission { get; set; }

        public string Urgent { get; set; }

        public string Rock { get; set; }

        public string Bearer { get; set; }
    }
}
