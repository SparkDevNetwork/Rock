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

using Newtonsoft.Json.Linq;

using Rock.Data;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Builds what an AI is given out of what the platform answered, from a short list of allowed
    /// fields: a field the platform adds later is left out until it is named here. The words of a
    /// minor, of anyone whose age Rock does not know and of a bot are withheld, and so is a whole
    /// direct message that holds one of them.
    /// </summary>
    internal static class ChatAiFilter
    {
        /// <summary>
        /// The sentence every answer carries, whether or not anything was withheld, so that its
        /// presence tells the AI nothing about anybody.
        /// </summary>
        internal const string WithheldNotice = "Some messages may not be shown to AI.";

        /// <summary>
        /// Builds the messages an AI may be given.
        /// </summary>
        /// <param name="messages">The platform's message rows.</param>
        /// <param name="access">What this call may read.</param>
        /// <param name="rockContext">The context the writers' ages and the rooms are read in.</param>
        /// <returns>The messages allowed, in the order given.</returns>
        internal static List<ChatAiMessage> FilterMessages( JArray messages, ChatAiAccessResult access, RockContext rockContext )
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Builds the conversations an AI may be given.
        /// </summary>
        /// <param name="conversations">The platform's conversation rows.</param>
        /// <param name="access">What this call may read.</param>
        /// <param name="rockContext">The context the members' ages are read in.</param>
        /// <returns>The conversations allowed, in the order given.</returns>
        internal static List<ChatAiConversation> FilterConversations( JArray conversations, ChatAiAccessResult access, RockContext rockContext )
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>
    /// One message as an AI is given it. Every field here is one the AI may see.
    /// </summary>
    internal sealed class ChatAiMessage
    {
        /// <summary>
        /// Gets or sets the message's id on the platform.
        /// </summary>
        public long MessageId { get; set; }

        /// <summary>
        /// Gets or sets the conversation it is in.
        /// </summary>
        public Guid ChannelGuid { get; set; }

        /// <summary>
        /// Gets or sets the message whose thread it is in, or null.
        /// </summary>
        public long? ThreadRootId { get; set; }

        /// <summary>
        /// Gets or sets the writer's name.
        /// </summary>
        public string SenderName { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the person themselves wrote it.
        /// </summary>
        public bool IsOwn { get; set; }

        /// <summary>
        /// Gets or sets when it was sent.
        /// </summary>
        public DateTimeOffset SentDateTime { get; set; }

        /// <summary>
        /// Gets or sets its words, with mentions as names and invisible characters removed.
        /// </summary>
        public string Text { get; set; }
    }

    /// <summary>
    /// One conversation as an AI is given it. Every field here is one the AI may see.
    /// </summary>
    internal sealed class ChatAiConversation
    {
        /// <summary>
        /// Gets or sets the conversation.
        /// </summary>
        public Guid ChannelGuid { get; set; }

        /// <summary>
        /// Gets or sets its name as the person sees it.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether only its members can read it.
        /// </summary>
        public bool IsPrivate { get; set; }
    }
}
