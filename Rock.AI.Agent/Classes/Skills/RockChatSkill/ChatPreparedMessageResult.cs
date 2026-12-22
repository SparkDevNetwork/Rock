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

namespace Rock.AI.Agent.Classes.Skills.RockChatSkill;

/// <summary>
/// A message that waits in chat for the person to send it.
/// </summary>
internal class ChatPreparedMessageResult
{
    #region Properties

    /// <summary>
    /// Gets or sets the state, which is only ever "ready": nothing was sent.
    /// </summary>
    public string Status { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it was sent, which is never so.
    /// </summary>
    public bool IsSent { get; set; }

    /// <summary>
    /// Gets or sets where it goes when the person sends it, in the words to tell them.
    /// </summary>
    public string For { get; set; }

    /// <summary>
    /// Gets or sets the words as they wait.
    /// </summary>
    public string Text { get; set; }

    /// <summary>
    /// Gets or sets when it goes away unless the person opens it, in the church's time.
    /// </summary>
    public DateTimeOffset? ExpiresDateTime { get; set; }

    /// <summary>
    /// Gets or sets what the person does next.
    /// </summary>
    public string NextStep { get; set; }

    #endregion
}
