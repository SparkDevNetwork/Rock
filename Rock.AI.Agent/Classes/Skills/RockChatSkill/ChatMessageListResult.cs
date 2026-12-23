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
using System.Collections.Generic;

namespace Rock.AI.Agent.Classes.Skills.RockChatSkill;

/// <summary>
/// One page of chat messages.
/// </summary>
internal class ChatMessageListResult
{
    #region Properties

    /// <summary>
    /// Gets or sets the time now, in the church's time, with its day.
    /// </summary>
    public string CurrentDateTime { get; set; }

    /// <summary>
    /// Gets or sets the conversation they are all in, or null where each names its own.
    /// </summary>
    public ChatConversationResult Conversation { get; set; }

    /// <summary>
    /// Gets or sets the messages.
    /// </summary>
    public List<ChatMessageResult> Messages { get; set; }

    /// <summary>
    /// Gets or sets the older messages that were replied to in the time of this page, each with its
    /// replies, or null where there are none.
    /// </summary>
    public List<ChatMessageResult> EarlierThreads { get; set; }

    /// <summary>
    /// Gets or sets what was written around the messages that were looked for, by conversation, or null
    /// where nothing was looked for.
    /// </summary>
    public List<ChatConversationMessagesResult> WrittenAround { get; set; }

    /// <summary>
    /// Gets or sets what was written last in the conversations the person used last, or null where the
    /// answer is about something else.
    /// </summary>
    public List<ChatConversationMessagesResult> WrittenLast { get; set; }

    /// <summary>
    /// Gets or sets what an empty answer means, or null where something was found.
    /// </summary>
    public string NothingFound { get; set; }

    /// <summary>
    /// Gets or sets where the next page starts, or null at the end.
    /// </summary>
    public string NextCursor { get; set; }

    /// <summary>
    /// Gets or sets the sentence every answer carries.
    /// </summary>
    public string Notice { get; set; }

    /// <summary>
    /// Gets or sets the conversations with a name that the person is in, to choose one to read, or null.
    /// </summary>
    public List<ChatConversationResult> YourConversations { get; set; }

    #endregion
}
