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
namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// The prepared messages the person has now, answered by every action on one.
    /// </summary>
    public class ChatAiWaitingResultBag
    {
        /// <summary>
        /// Gets or sets the outcome as a stable code: "ok", or the reason it was refused.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// Gets or sets the sentence to show the person when it was refused.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets the message the person has opened and neither sent nor discarded, or null.
        /// </summary>
        public ChatAiWaitingMessageBag Opened { get; set; }

        /// <summary>
        /// Gets or sets the message not opened yet, or null.
        /// </summary>
        public ChatAiWaitingMessageBag Waiting { get; set; }
    }
}
