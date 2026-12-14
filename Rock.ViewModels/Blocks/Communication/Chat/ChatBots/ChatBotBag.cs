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
    /// One chat bot as the Chat Bots page lists it, with what the person reading may do with it.
    /// </summary>
    public class ChatBotBag
    {
        /// <summary>
        /// Gets or sets Rock's key for the bot, which every block action names it by.
        /// </summary>
        public string IdKey { get; set; }

        /// <summary>
        /// Gets or sets the bot's name, which is its person's.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the address of the bot's photo, or null for none.
        /// </summary>
        public string PhotoUrl { get; set; }

        /// <summary>
        /// Gets or sets what it posts about; empty for none.
        /// </summary>
        public string Description { get; set; }

        /// <summary>
        /// Gets or sets whether the bot is on. Off stops every post as it.
        /// </summary>
        public bool IsActive { get; set; }

        /// <summary>
        /// Gets or sets whether the reader may post as it: they hold its Post right and chat's own gates let them in.
        /// </summary>
        public bool CanPost { get; set; }

        /// <summary>
        /// Gets or sets whether the reader may edit it and turn it on or off.
        /// </summary>
        public bool CanEdit { get; set; }

        /// <summary>
        /// Gets or sets when it last posted in a channel the reader can read; null for none.
        /// </summary>
        public DateTimeOffset? LastPostAt { get; set; }

        /// <summary>
        /// Gets or sets that post's words on one line; null for none.
        /// </summary>
        public string LastPostPreview { get; set; }
    }
}
