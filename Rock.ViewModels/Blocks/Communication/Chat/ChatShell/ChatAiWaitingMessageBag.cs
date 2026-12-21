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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// A message the person's AI prepared for them to send.
    /// </summary>
    public class ChatAiWaitingMessageBag
    {
        /// <summary>
        /// Gets or sets the message's id, which is also the key it is sent under, so it can never be
        /// posted twice.
        /// </summary>
        public Guid MessageGuid { get; set; }

        /// <summary>
        /// Gets or sets the conversation it is for, or null when there is none with that person yet.
        /// </summary>
        public Guid? ChannelGuid { get; set; }

        /// <summary>
        /// Gets or sets the person it is for when there is no conversation yet, or null.
        /// </summary>
        public Guid? RecipientPersonAliasGuid { get; set; }

        /// <summary>
        /// Gets or sets the message whose thread it replies in, or null.
        /// </summary>
        public long? ThreadRootId { get; set; }

        /// <summary>
        /// Gets or sets the name of the conversation or the person.
        /// </summary>
        public string ConversationName { get; set; }

        /// <summary>
        /// Gets or sets the sentence that says who can read it once sent, as of now.
        /// </summary>
        public string AudienceText { get; set; }

        /// <summary>
        /// Gets or sets the name of the app or assistant that wrote it.
        /// </summary>
        public string AppName { get; set; }

        /// <summary>
        /// Gets or sets when it was prepared.
        /// </summary>
        public DateTimeOffset PreparedDateTime { get; set; }

        /// <summary>
        /// Gets or sets when it goes unless it is opened, or null once it is opened.
        /// </summary>
        public DateTimeOffset? ExpiresDateTime { get; set; }

        /// <summary>
        /// Gets or sets the prepared words, or null until it is opened.
        /// </summary>
        public string Text { get; set; }
    }
}
