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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// The person's own switches for AI in chat, and the apps they have connected.
    /// </summary>
    public class ChatAiSettingsBag
    {
        /// <summary>
        /// Gets or sets whether the person may use AI in chat and has turned it on: "hidden",
        /// "birth_date_needed", "off" or "on".
        /// </summary>
        public string State { get; set; }

        /// <summary>
        /// Gets or sets whether outside apps may read direct messages, group messages and private
        /// channels.
        /// </summary>
        public bool IsPrivateAllowed { get; set; }

        /// <summary>
        /// Gets or sets the outside apps connected now, the last accepted first.
        /// </summary>
        public List<ChatAiAppBag> Apps { get; set; }

        /// <summary>
        /// Gets or sets the address an outside app connects to, or null when Rock has no public
        /// address.
        /// </summary>
        public string ServerAddress { get; set; }

        /// <summary>
        /// Gets or sets the page of Rock's own assistant for chat, or null when there is none the
        /// person may open.
        /// </summary>
        public string AssistantUrl { get; set; }

        /// <summary>
        /// Gets or sets how many things AI did in the person's chat today.
        /// </summary>
        public int TodayActivityCount { get; set; }
    }
}
