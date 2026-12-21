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
namespace Rock.Enums.Communication.Chat
{
    /// <summary>
    /// What a person's AI did in chat.
    /// </summary>
    public enum ChatAiActivityType
    {
        /// <summary>
        /// It listed the unread conversations.
        /// </summary>
        ListedUnread = 0,

        /// <summary>
        /// It read messages in one conversation.
        /// </summary>
        ReadMessages = 1,

        /// <summary>
        /// It searched messages.
        /// </summary>
        SearchedMessages = 2,

        /// <summary>
        /// It looked for a person or a conversation.
        /// </summary>
        SearchedConversations = 3,

        /// <summary>
        /// It prepared a message for the person to send.
        /// </summary>
        PreparedMessage = 4
    }
}
