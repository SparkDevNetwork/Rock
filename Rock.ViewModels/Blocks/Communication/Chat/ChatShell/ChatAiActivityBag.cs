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

using Rock.Enums.Communication.Chat;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// One thing the person's AI did in chat, without any message's words.
    /// </summary>
    public class ChatAiActivityBag
    {
        /// <summary>
        /// Gets or sets the key of this row, which the next page is asked for after.
        /// </summary>
        public string IdKey { get; set; }

        /// <summary>
        /// Gets or sets when it happened.
        /// </summary>
        public DateTimeOffset ActivityDateTime { get; set; }

        /// <summary>
        /// Gets or sets what the AI did.
        /// </summary>
        public ChatAiActivityType ActivityType { get; set; }

        /// <summary>
        /// Gets or sets what came of it.
        /// </summary>
        public ChatAiActivityOutcome Outcome { get; set; }

        /// <summary>
        /// Gets or sets the name of the app or assistant.
        /// </summary>
        public string AppName { get; set; }

        /// <summary>
        /// Gets or sets the conversation, or null where it was about no single one.
        /// </summary>
        public string ConversationName { get; set; }

        /// <summary>
        /// Gets or sets how many messages the AI was given.
        /// </summary>
        public int MessageCount { get; set; }
    }
}
