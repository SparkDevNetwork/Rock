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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatBots
{
    /// <summary>
    /// What the Chat Bots block hands its page as it loads.
    /// </summary>
    public class ChatBotsInitializationBox
    {
        /// <summary>
        /// Gets or sets why the page cannot show; null when it can.
        /// </summary>
        public string ErrorMessage { get; set; }

        /// <summary>
        /// Gets or sets every bot the reader may view, on and off.
        /// </summary>
        public List<ChatBotBag> Bots { get; set; }

        /// <summary>
        /// Gets or sets whether the reader may make a new bot.
        /// </summary>
        public bool CanCreate { get; set; }

        /// <summary>
        /// Gets or sets the binary file type a bot's photo is uploaded as.
        /// </summary>
        public Guid? PhotoFileTypeGuid { get; set; }

        /// <summary>
        /// Gets or sets who may post as a new bot until someone changes it, by the names Rock security gives them.
        /// </summary>
        public List<string> DefaultPosterNames { get; set; }

        /// <summary>
        /// Gets or sets the bot entity type's key, which Rock's security dialog opens a new bot by
        /// once it is made; null for a reader who may not administrate a new bot.
        /// </summary>
        public string SecurityEntityTypeIdKey { get; set; }

        /// <summary>
        /// Gets or sets the address of Rock's Workflow Configuration page, where a workflow is set
        /// to post as a bot; null for a reader that page does not let in.
        /// </summary>
        public string WorkflowHelpUrl { get; set; }

        /// <summary>
        /// Gets or sets the bot the page opens first, as the address names it from a bot's card in
        /// chat; null when the address names none of the bots listed, and the first bot opens.
        /// </summary>
        public string SelectedBotIdKey { get; set; }

        /// <summary>
        /// Gets or sets the signed-in person's primary alias, for chat's own parts.
        /// </summary>
        public Guid? PersonAliasGuid { get; set; }

        /// <summary>
        /// Gets or sets the church's id in chat, which the page keeps unsent words on the device
        /// under, as chat does its drafts; null when chat has none yet.
        /// </summary>
        public Guid? TenantId { get; set; }

        /// <summary>
        /// Gets or sets the signed-in person's full name.
        /// </summary>
        public string PersonName { get; set; }

        /// <summary>
        /// Gets or sets the address of the signed-in person's photo.
        /// </summary>
        public string PersonPhotoUrl { get; set; }
    }
}
