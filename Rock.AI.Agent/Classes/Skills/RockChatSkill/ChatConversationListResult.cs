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

using Rock.AI.Agent.Classes.Common;

namespace Rock.AI.Agent.Classes.Skills.RockChatSkill;

/// <summary>
/// The conversations, and where they were looked for the people, a tool found.
/// </summary>
internal class ChatConversationListResult
{
    #region Properties

    /// <summary>
    /// Gets or sets the conversations.
    /// </summary>
    public List<ChatConversationResult> Conversations { get; set; }

    /// <summary>
    /// Gets or sets the people the person can write to, or null where none were looked for.
    /// </summary>
    public List<ChatPersonResult> People { get; set; }

    /// <summary>
    /// Gets or sets the sentence every answer carries.
    /// </summary>
    public string Notice { get; set; }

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

    #endregion
}
