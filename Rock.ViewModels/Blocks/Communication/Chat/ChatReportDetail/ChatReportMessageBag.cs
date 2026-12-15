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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatReportDetail
{
    /// <summary>
    /// One chat message as a snapshot kept it, for the chat's own message parts to draw.
    /// </summary>
    public class ChatReportMessageBag
    {
        /// <summary>
        /// Gets or sets the message's id.
        /// </summary>
        public long Id { get; set; }

        /// <summary>
        /// Gets or sets the name the message was sent under.
        /// </summary>
        public string SenderName { get; set; }

        /// <summary>
        /// Gets or sets the sender's photo as Rock draws it, or null where Rock no longer has them.
        /// </summary>
        public string SenderPhotoUrl { get; set; }

        /// <summary>
        /// Gets or sets when it was sent, in the organization's time.
        /// </summary>
        public DateTime? CreatedAt { get; set; }

        /// <summary>
        /// Gets or sets the text, or the sentence shown in place of a deleted or hidden message.
        /// </summary>
        public string Text { get; set; }

        /// <summary>
        /// Gets or sets whether this is the message the case is about.
        /// </summary>
        public bool IsSubject { get; set; }

        /// <summary>
        /// Gets or sets whether it was sent as a chat bot, as members saw it, so the page tags it as chat does.
        /// </summary>
        public bool IsBot { get; set; }

        /// <summary>
        /// Gets or sets the body's pieces as the chat builds them, as JSON, or null for a plain body.
        /// </summary>
        public string PiecesJson { get; set; }

        /// <summary>
        /// Gets or sets the message's blocks as the chat builds them, as JSON, or null.
        /// </summary>
        public string BlocksJson { get; set; }

        /// <summary>
        /// Gets or sets the files' and GIF's summaries, as JSON, or null. Never a file itself.
        /// </summary>
        public string AttachmentsJson { get; set; }

        /// <summary>
        /// Gets or sets the message a forward carries, as the chat's forward card draws it, as
        /// JSON, or null for any other message. Never where the original opens.
        /// </summary>
        public string QuotedJson { get; set; }
    }
}
