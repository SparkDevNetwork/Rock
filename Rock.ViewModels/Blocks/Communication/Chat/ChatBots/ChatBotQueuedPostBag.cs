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
    /// A post scheduled as a bot: waiting for its time, or one that did not post.
    /// </summary>
    public class ChatBotQueuedPostBag
    {
        /// <summary>
        /// Gets or sets the scheduled post's id, made by the page that scheduled it; no message's.
        /// </summary>
        public Guid Id { get; set; }

        /// <summary>
        /// Gets or sets which version of it this is, which a change or a cancel of it names.
        /// </summary>
        public int Revision { get; set; }

        /// <summary>
        /// Gets or sets the channel it goes to, in chat's own room pick shape; null for its own
        /// scheduler once they can no longer read the channel.
        /// </summary>
        public object Channel { get; set; }

        /// <summary>
        /// Gets or sets its words as typed; null where the reader blocked the bot.
        /// </summary>
        public string Body { get; set; }

        /// <summary>
        /// Gets or sets its words as chat draws them, or null.
        /// </summary>
        public object Pieces { get; set; }

        /// <summary>
        /// Gets or sets when it posts, on the church's wall clock to the minute, as "2026-12-16T09:00".
        /// </summary>
        public string At { get; set; }

        /// <summary>
        /// Gets or sets the posting instant in Unix milliseconds for the next queue refresh.
        /// </summary>
        public long SendAtUtcMs { get; set; }

        /// <summary>
        /// Gets or sets the full name of the person it posts for, who scheduled it or last edited it.
        /// </summary>
        public string ScheduledBy { get; set; }

        /// <summary>
        /// Gets or sets why it did not post, one of off, cannot_post, listed_word, late and chat_was_off; null while it waits.
        /// </summary>
        public string NotPostedReason { get; set; }

        /// <summary>
        /// Gets or sets whether the reader may change it. Anyone shown it may cancel it.
        /// </summary>
        public bool CanEdit { get; set; }
    }
}
