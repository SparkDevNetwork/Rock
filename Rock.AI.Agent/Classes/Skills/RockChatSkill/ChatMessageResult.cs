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
/// One chat message, as a person's AI is given it.
/// </summary>
internal class ChatMessageResult
{
    #region Properties

    /// <summary>
    /// Gets or sets the message's id, which also names the thread it starts.
    /// </summary>
    public long MessageId { get; set; }

    /// <summary>
    /// Gets or sets the first message of the thread it is a reply in, or null.
    /// </summary>
    public long? ThreadMessageId { get; set; }

    /// <summary>
    /// Gets or sets the conversation it is in, where the page is of more than one.
    /// </summary>
    public ChatConversationResult Conversation { get; set; }

    /// <summary>
    /// Gets or sets who wrote it.
    /// </summary>
    public KeyNameResult Sender { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the person wrote it themselves.
    /// </summary>
    public bool IsOwn { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the person has not read it, or null where that is not known.
    /// </summary>
    public bool? IsUnread { get; set; }

    /// <summary>
    /// Gets or sets when it was sent, in the church's time.
    /// </summary>
    public DateTimeOffset SentDateTime { get; set; }

    /// <summary>
    /// Gets or sets the words.
    /// </summary>
    public string Text { get; set; }

    /// <summary>
    /// Gets or sets who wrote the words it quotes, or null.
    /// </summary>
    public string QuotedSender { get; set; }

    /// <summary>
    /// Gets or sets the words it quotes, or null.
    /// </summary>
    public string QuotedText { get; set; }

    /// <summary>
    /// Gets or sets the names of its files, or null.
    /// </summary>
    public List<string> FileNames { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it has replies in a thread.
    /// </summary>
    public bool HasReplies { get; set; }

    #endregion

    #region Methods

    /// <summary>
    /// Describes a message the filter let through.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="isConversationNamed">Whether to say which conversation it is in.</param>
    /// <returns>The result.</returns>
    internal static ChatMessageResult From( ChatAiMessage message, bool isConversationNamed )
    {
        return new ChatMessageResult
        {
            MessageId = message.MessageId,
            ThreadMessageId = message.ThreadMessageId,
            Conversation = isConversationNamed ? ChatConversationResult.From( message.Conversation ) : null,
            Sender = new KeyNameResult( message.Sender.PersonId, message.Sender.Name ),
            IsOwn = message.IsOwn,
            SentDateTime = TimeZoneInfo.ConvertTime( message.SentDateTime, RockDateTime.OrgTimeZoneInfo ),
            Text = message.Text,
            QuotedSender = message.Quote?.Sender.Name,
            QuotedText = message.Quote?.Text,
            FileNames = message.FileNames.Count > 0 ? message.FileNames : null,
            HasReplies = message.HasReplies
        };
    }

    #endregion
}
