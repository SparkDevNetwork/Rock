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
using Rock.Communication.Chat.Platform.Ai;

namespace Rock.AI.Agent.Classes.Skills.RockChatSkill;

/// <summary>
/// One conversation in chat, as a person's AI is told of it.
/// </summary>
internal class ChatConversationResult : KeyNameResult
{
    #region Properties

    /// <summary>
    /// Gets or sets the kind: a channel, a direct message with one person, or a group message.
    /// </summary>
    public string Kind { get; set; }

    /// <summary>
    /// Gets or sets the other people in a direct or group message, or null for a channel.
    /// </summary>
    public List<string> People { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether somebody mentioned the person in words not read yet.
    /// </summary>
    public bool? MentionsYou { get; set; }

    /// <summary>
    /// Gets or sets when the newest message of a direct or group message was sent, in the church's
    /// time, or null. Never of a channel, where the one who wrote it may be withheld.
    /// </summary>
    public DateTimeOffset? LastMessageDateTime { get; set; }

    #endregion

    #region Methods

    /// <summary>
    /// Describes a conversation the filter let through.
    /// </summary>
    /// <param name="conversation">The conversation.</param>
    /// <returns>The result.</returns>
    internal static ChatConversationResult From( ChatAiConversation conversation )
    {
        return new ChatConversationResult
        {
            Id = conversation.GroupId,
            Name = conversation.Name,
            Kind = conversation.Kind,
            People = conversation.People
        };
    }

    #endregion
}
