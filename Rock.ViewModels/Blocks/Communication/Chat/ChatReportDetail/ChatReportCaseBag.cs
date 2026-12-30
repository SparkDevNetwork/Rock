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

using Rock.ViewModels.Core.Grid;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatReportDetail
{
    /// <summary>
    /// One chat moderation case as its page shows it. Every name is Rock's; the platform
    /// sends ids only.
    /// </summary>
    public class ChatReportCaseBag
    {
        /// <summary>
        /// Gets or sets the case's id.
        /// </summary>
        public long Id { get; set; }

        /// <summary>
        /// Gets or sets whether the case is about a message, rather than a person.
        /// </summary>
        public bool IsMessage { get; set; }

        /// <summary>
        /// Gets or sets whom the case is about: the reported person, or the message's author.
        /// </summary>
        public PersonFieldBag Subject { get; set; }

        /// <summary>
        /// Gets or sets the subject's person profile, or null where Rock no longer has them.
        /// </summary>
        public string SubjectUrl { get; set; }

        /// <summary>
        /// Gets or sets the room: a channel's name, or what kind of conversation it is.
        /// </summary>
        public string Room { get; set; }

        /// <summary>
        /// Gets or sets whether the room is a channel, where a person can be banned from the room.
        /// </summary>
        public bool IsChannel { get; set; }

        /// <summary>
        /// Gets or sets Open, Removed, Restored or Dismissed.
        /// </summary>
        public string Status { get; set; }

        /// <summary>
        /// Gets or sets whether the case is open.
        /// </summary>
        public bool IsOpen { get; set; }

        /// <summary>
        /// Gets or sets whether a moderator's own removal in chat opened the case, rather than a report.
        /// </summary>
        public bool IsFromModerator { get; set; }

        /// <summary>
        /// Gets or sets when the case opened, in the organization's time.
        /// </summary>
        public DateTime OpenedAt { get; set; }

        /// <summary>
        /// Gets or sets whether the message is removed now, by the case's last removal or restore.
        /// </summary>
        public bool IsRemoved { get; set; }

        /// <summary>
        /// Gets or sets the case's one conversation, oldest first: what the first reporter saw, or
        /// what a moderator's removal kept where nobody reported; empty for a person.
        /// </summary>
        public List<ChatReportMessageBag> Snapshot { get; set; }

        /// <summary>
        /// Gets or sets the message as a moderator last removed it, which restoring brings back,
        /// where its author edited it since the conversation was kept; null where that shows it so.
        /// </summary>
        public ChatReportMessageBag RemovedMessage { get; set; }

        /// <summary>
        /// Gets or sets the reports, first first.
        /// </summary>
        public List<ChatReportBag> Reports { get; set; }

        /// <summary>
        /// Gets or sets what moderators did, oldest first: removed, restored or dismissed it here, or
        /// banned the person from chat since it opened.
        /// </summary>
        public List<ChatReportEventBag> Events { get; set; }

        /// <summary>
        /// Gets or sets who last removed, restored or dismissed the case, or null while nobody
        /// has. A ban from chat acts on the person, not the case, so it never handles one.
        /// </summary>
        public PersonFieldBag HandledBy { get; set; }

        /// <summary>
        /// Gets or sets when the case was last handled, in the organization's time, or null while
        /// nobody has handled it.
        /// </summary>
        public DateTime? HandledAt { get; set; }

        /// <summary>
        /// Gets or sets Rock's new member screen for the Chat Ban List with the case's person
        /// chosen, or null where Rock has no such list.
        /// </summary>
        public string BanListUrl { get; set; }

        /// <summary>
        /// Gets or sets, for a message posted as a chat bot, who really posted it, such as
        /// "Posted by Ted Decker as Chip"; null for anything else.
        /// </summary>
        public string BotPostedBy { get; set; }
    }
}
