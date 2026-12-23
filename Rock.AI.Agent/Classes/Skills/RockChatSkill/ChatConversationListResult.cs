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

using Rock.AI.Agent.Classes.Common;

namespace Rock.AI.Agent.Classes.Skills.RockChatSkill;

/// <summary>
/// The conversations, and where they were looked for the people, a tool found.
/// </summary>
internal class ChatConversationListResult
{
    #region Properties

    /// <summary>
    /// Gets or sets the time now, in the church's time, with its day.
    /// </summary>
    public string CurrentDateTime { get; set; }

    /// <summary>
    /// Gets or sets the conversations.
    /// </summary>
    public List<ChatConversationResult> Conversations { get; set; }

    /// <summary>
    /// Gets or sets the threads with new replies, or null where there are none or none were looked for.
    /// </summary>
    public List<ChatThreadResult> Threads { get; set; }

    /// <summary>
    /// Gets or sets the people the person can write to, or null where none were looked for.
    /// </summary>
    public List<ChatPersonResult> People { get; set; }

    /// <summary>
    /// Gets or sets the newest messages the person has not read, by conversation, or null where they
    /// were not asked for.
    /// </summary>
    public List<ChatConversationMessagesResult> Unread { get; set; }

    /// <summary>
    /// Gets or sets the messages that hold the word where no conversation and nobody has it for a
    /// name, by conversation, or null.
    /// </summary>
    public List<ChatConversationMessagesResult> Messages { get; set; }

    /// <summary>
    /// Gets or sets what an empty answer means, or null where something was found.
    /// </summary>
    public string NothingFound { get; set; }

    /// <summary>
    /// Gets or sets the sentence every answer carries.
    /// </summary>
    public string Notice { get; set; }

    #endregion
}

/// <summary>
/// A thread the person follows that has replies they have not read. It holds no words.
/// </summary>
internal class ChatThreadResult
{
    #region Properties

    /// <summary>
    /// Gets or sets the conversation it is in.
    /// </summary>
    public ChatConversationResult Conversation { get; set; }

    /// <summary>
    /// Gets or sets the message it starts with.
    /// </summary>
    public long ThreadMessageId { get; set; }

    /// <summary>
    /// Gets or sets who started it.
    /// </summary>
    public string StartedBy { get; set; }

    /// <summary>
    /// Gets or sets who wrote its new replies.
    /// </summary>
    public List<string> NewRepliesFrom { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a new reply mentions the person.
    /// </summary>
    public bool MentionsYou { get; set; }

    /// <summary>
    /// Gets or sets the words it starts with, or null where the person's hour has no room for them.
    /// </summary>
    public string FirstText { get; set; }

    /// <summary>
    /// Gets or sets its newest replies the person has not read, oldest first.
    /// </summary>
    public List<ChatMessageResult> NewReplies { get; set; }

    #endregion
}

/// <summary>
/// Someone the person can write to.
/// </summary>
internal class ChatPersonResult : KeyNameResult
{
    #region Properties

    /// <summary>
    /// Gets or sets the campus, which tells two people of one name apart.
    /// </summary>
    public string Campus { get; set; }

    /// <summary>
    /// Gets or sets the kind of conversation the person has with them, a direct message or a group
    /// message, or null where there is none that AI may see.
    /// </summary>
    public string TalksIn { get; set; }

    /// <summary>
    /// Gets or sets when the newest message in it was sent, in the church's time, or null.
    /// </summary>
    public DateTimeOffset? LastMessageDateTime { get; set; }

    /// <summary>
    /// Gets or sets the newest messages they wrote in the conversations the person used last, or null.
    /// They tell who is meant where several have the name.
    /// </summary>
    public List<ChatMessageResult> LatestMessages { get; set; }

    #endregion
}
