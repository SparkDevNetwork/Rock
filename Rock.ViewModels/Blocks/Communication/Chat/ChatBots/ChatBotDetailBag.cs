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
        /// Gets or sets what is scheduled as it, what did not post first and then in time order: the
        /// whole queue in the channels the reader can read for someone who may post as it, and only
        /// what they scheduled themselves for anyone else. Null on an older page of posts.
        /// </summary>
        public List<ChatBotQueuedPostBag> ComingUp { get; set; }

        /// <summary>
        /// Gets or sets the time now on the church's wall clock, to the second, as "2026-12-16T09:00:00".
        /// </summary>
        public string ChurchNow { get; set; }

        /// <summary>
        /// Gets or sets the instant of the clock reading in Unix milliseconds.
        /// </summary>
        public long NowUtcMs { get; set; }

        /// <summary>
        /// Gets or sets the church's IANA time zone for a page left open across a clock change.
        /// </summary>
        public string ChurchTimeZone { get; set; }

        /// <summary>
        /// Gets or sets the line that names the church's time zone.
        /// </summary>
        public string ChurchZoneNote { get; set; }

        /// <summary>
        /// Gets or sets the cursor the next older page of posts is read from; null where these are the oldest.
        /// </summary>
        public long? NextCursor { get; set; }

        /// <summary>
        /// Gets or sets who may post as it, by the names Rock security gives them.
        /// </summary>
        public List<string> PosterNames { get; set; }

        /// <summary>
        /// Gets or sets the bot's entity type key, which Rock's security dialog opens the bot by; null for a reader who may not administrate it.
        /// </summary>
        public string SecurityEntityTypeIdKey { get; set; }

        /// <summary>
        /// Gets or sets the workflows posting as it; empty for a reader who may not edit it.
        /// </summary>
        public List<ChatBotWorkflowBag> Workflows { get; set; }
    }
}
