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
    /// Everything the Chat Bots page shows for one bot once it is opened, in one answer.
    /// </summary>
    public class ChatBotDetailBag
    {
        /// <summary>
        /// Gets or sets the bot.
        /// </summary>
        public ChatBotBag Bot { get; set; }

        /// <summary>
        /// Gets or sets its posts in the channels the reader can read, oldest first.
        /// </summary>
        public List<ChatBotPostBag> Posts { get; set; }

        /// <summary>
        /// Gets or sets the cursor the next older page of posts is read from; null where these are the oldest.
        /// </summary>
        public long? NextCursor { get; set; }

        /// <summary>
        /// Gets or sets who may post as it, by the names Rock security gives them.
        /// </summary>
        public List<string> PosterNames { get; set; }

        /// <summary>
        /// Gets or sets the bot's entity type key, which Rock's security dialog opens the bot by; null for a reader who may not edit it.
        /// </summary>
        public string SecurityEntityTypeIdKey { get; set; }

        /// <summary>
        /// Gets or sets the workflows posting as it; empty for a reader who may not edit it.
        /// </summary>
        public List<ChatBotWorkflowBag> Workflows { get; set; }
    }
}
