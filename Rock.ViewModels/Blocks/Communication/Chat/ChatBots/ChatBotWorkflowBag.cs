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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatBots
{
    /// <summary>
    /// One workflow type whose send action posts as a bot, and when it last did.
    /// </summary>
    public class ChatBotWorkflowBag
    {
        /// <summary>
        /// Gets or sets the workflow type's name.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets when it last posted as the bot, in a channel the reader can read; null when it has not.
        /// </summary>
        public DateTimeOffset? LastPostedAt { get; set; }

        /// <summary>
        /// Gets or sets the address of its configuration in Rock.
        /// </summary>
        public string Url { get; set; }
    }
}
