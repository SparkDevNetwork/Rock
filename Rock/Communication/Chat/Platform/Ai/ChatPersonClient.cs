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
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.Model;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Calls the chat platform as one person, with that person's own token, so the platform's rules
    /// decide what is read. It never holds or falls back to the church's sync credential, and it
    /// sends no presence, so an AI reading never makes the person look online.
    /// </summary>
    internal sealed class ChatPersonClient
    {
        /// <summary>
        /// Calls one of the platform's reading functions as the person.
        /// </summary>
        /// <param name="person">The person, whose session gates are asked again when a token is signed.</param>
        /// <param name="functionName">The platform function.</param>
        /// <param name="arguments">Its arguments by name.</param>
        /// <param name="cancellationToken">Ends the call early.</param>
        /// <returns>The answer, or the code and sentence of the refusal.</returns>
        internal Task<ChatPersonAnswer> CallAsync( Person person, string functionName, JObject arguments, CancellationToken cancellationToken )
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>
    /// What the platform answered a call made as a person.
    /// </summary>
    internal sealed class ChatPersonAnswer
    {
        /// <summary>
        /// Gets or sets the outcome as a stable code: "ok", or the reason there is no answer.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// Gets or sets the sentence for the person when there is no answer.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets what the function returned.
        /// </summary>
        public JToken Value { get; set; }
    }
}
