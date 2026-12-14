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
    /// One of a bot's posts, exactly as members see it, with the channel it went to and who posted it.
    /// </summary>
    public class ChatBotPostBag
    {
        /// <summary>
        /// Gets or sets the message in chat's own feed shape, so chat's own row draws it.
        /// </summary>
        public object Message { get; set; }

        /// <summary>
        /// Gets or sets the channel it went to, in chat's own room pick shape.
        /// </summary>
        public object Channel { get; set; }

        /// <summary>
        /// Gets or sets who posted it; null for a reader who may not post as the bot, who is never told.
        /// </summary>
        public ChatBotPosterBag Poster { get; set; }
    }
}
