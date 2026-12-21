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
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Rock.Tests.Shared.TestAccess.Chat
{
    /// <summary>
    /// A chat platform for tests that act as one person: each of its functions answers what the test
    /// told it to, and every call is kept.
    /// </summary>
    public sealed class FakeChatPlatform : HttpMessageHandler
    {
        private readonly Dictionary<string, Func<JObject, JToken>> _functions = new Dictionary<string, Func<JObject, JToken>>();

        private readonly List<FakeChatCall> _calls = new List<FakeChatCall>();

        /// <summary>
        /// Gets the functions called, in order, without the exchange of tokens.
        /// </summary>
        public IReadOnlyList<FakeChatCall> Calls
        {
            get
            {
                lock ( _calls )
                {
                    return _calls.ToList();
                }
            }
        }

        /// <summary>
        /// Sets what a function answers.
        /// </summary>
        /// <param name="functionName">The function.</param>
        /// <param name="answer">Makes the answer from the arguments. Throws <see cref="FakeChatRefusal"/> to refuse.</param>
        /// <returns>This platform.</returns>
        public FakeChatPlatform On( string functionName, Func<JObject, JToken> answer )
        {
            _functions[functionName] = answer;
            return this;
        }

        /// <summary>
        /// Gets the arguments of every call of one function.
        /// </summary>
        /// <param name="functionName">The function.</param>
        /// <returns>The arguments, in order.</returns>
        public List<JObject> CallsOf( string functionName )
        {
            return Calls.Where( c => c.FunctionName == functionName ).Select( c => c.Arguments ).ToList();
        }

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
        {
            var name = request.RequestUri.Segments.Last();
            if ( name == "token-exchange" )
            {
                return Respond( HttpStatusCode.OK, new JObject { ["access_token"] = "person-token", ["expires_in"] = 300 } );
            }

            var body = await request.Content.ReadAsStringAsync().ConfigureAwait( false );
            JObject arguments;

            using ( var reader = new JsonTextReader( new System.IO.StringReader( body ) ) { DateParseHandling = DateParseHandling.None } )
            {
                arguments = JObject.Load( reader );
            }

            lock ( _calls )
            {
                _calls.Add( new FakeChatCall { FunctionName = name, Arguments = arguments } );
            }

            if ( !_functions.TryGetValue( name, out var answer ) )
            {
                throw new InvalidOperationException( $"The test did not say what {name} answers." );
            }

            try
            {
                return Respond( HttpStatusCode.OK, answer( arguments ) );
            }
            catch ( FakeChatRefusal refusal )
            {
                return Respond( refusal.StatusCode, new JObject { ["message"] = refusal.Code, ["hint"] = refusal.Hint, ["details"] = refusal.Details } );
            }
        }

        private static HttpResponseMessage Respond( HttpStatusCode statusCode, JToken body )
        {
            return new HttpResponseMessage( statusCode ) { Content = new StringContent( body.ToString( Formatting.None ), Encoding.UTF8, "application/json" ) };
        }
    }

    /// <summary>
    /// One call of a platform function.
    /// </summary>
    public sealed class FakeChatCall
    {
        /// <summary>
        /// Gets or sets the function.
        /// </summary>
        public string FunctionName { get; set; }

        /// <summary>
        /// Gets or sets its arguments.
        /// </summary>
        public JObject Arguments { get; set; }
    }

    /// <summary>
    /// A refusal by the platform, in the shape its data API sends one.
    /// </summary>
    public sealed class FakeChatRefusal : Exception
    {
        /// <summary>
        /// Creates the refusal.
        /// </summary>
        /// <param name="code">The platform's code.</param>
        /// <param name="hint">The sentence for the person, or null.</param>
        /// <param name="statusCode">The HTTP status.</param>
        /// <param name="details">The seconds to wait, or null.</param>
        public FakeChatRefusal( string code, string hint = null, HttpStatusCode statusCode = HttpStatusCode.Forbidden, string details = null )
            : base( code )
        {
            Code = code;
            Hint = hint;
            StatusCode = statusCode;
            Details = details;
        }

        /// <summary>
        /// Gets the platform's code.
        /// </summary>
        public string Code { get; }

        /// <summary>
        /// Gets the sentence for the person.
        /// </summary>
        public string Hint { get; }

        /// <summary>
        /// Gets the HTTP status.
        /// </summary>
        public HttpStatusCode StatusCode { get; }

        /// <summary>
        /// Gets the seconds to wait.
        /// </summary>
        public string Details { get; }
    }
}
