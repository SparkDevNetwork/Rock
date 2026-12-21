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
using System.Collections.Generic;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// One page of what the person's AI did in chat, the newest first.
    /// </summary>
    public class ChatAiActivityListBag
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
        /// Gets or sets the page.
        /// </summary>
        public List<ChatAiActivityBag> Items { get; set; }

        /// <summary>
        /// Gets or sets whether there are older ones to ask for.
        /// </summary>
        public bool HasMore { get; set; }
    }
}
