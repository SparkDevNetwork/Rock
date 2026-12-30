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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// What the chat shell is told about the person opening it: whether chat may open for them
    /// and, when it may, the public half of the church's platform settings. It never carries a
    /// token or a key; the shell asks for a token separately, and every ask re-runs the gates.
    /// </summary>
    public class ChatShellSessionBag
    {
        /// <summary>
        /// Gets or sets the outcome of the session gates as a stable snake_case code, "ok" when
        /// chat may open. The shell shows a message for every other value.
        /// </summary>
        public string Gate { get; set; }

        /// <summary>
        /// Gets or sets the chat platform's address, when the gates passed.
        /// </summary>
        public string ProjectUrl { get; set; }

        /// <summary>
        /// Gets or sets the platform's publishable key, which is public by design, when the gates
        /// passed.
        /// </summary>
        public string PublishableKey { get; set; }

        /// <summary>
        /// Gets or sets the church's identifier on the platform, when the gates passed.
        /// </summary>
        public Guid? TenantId { get; set; }

        /// <summary>
        /// Gets or sets the person's primary alias, which is who the platform knows them as, when
        /// the gates passed.
        /// </summary>
        public Guid? PersonAliasGuid { get; set; }

        /// <summary>
        /// Gets or sets whether the person may start a direct message, from the church's Direct
        /// Message Access data view, evaluated once when chat opens.
        /// </summary>
        public bool CanStartDm { get; set; }

        /// <summary>
        /// Gets or sets whether the person is an active member of Rock's Chat Administrators group,
        /// read when chat opens, so the screen offers what only a Chat Administrator may do. The
        /// doors still decide every change.
        /// </summary>
        public bool IsChatAdministrator { get; set; }

        /// <summary>
        /// Gets or sets the person's nick name, when the gates passed, so their own messages are
        /// named before the platform has sent a name back for them.
        /// </summary>
        public string PersonNickName { get; set; }

        /// <summary>
        /// Gets or sets the person's last name, when the gates passed.
        /// </summary>
        public string PersonLastName { get; set; }

        /// <summary>
        /// Gets or sets the address of the person's photo, when the gates passed and they have
        /// one. Null otherwise, so the chat draws their initials rather than Rock's placeholder.
        /// </summary>
        public string PersonPhotoUrl { get; set; }

        /// <summary>
        /// Gets or sets the guid of the person's own campus, when the gates passed and they have
        /// an active one, so the chat can offer it first among the campuses.
        /// </summary>
        public Guid? PersonCampusGuid { get; set; }

        /// <summary>
        /// Gets or sets whether the church has a profile card template, so a card can keep room
        /// for its output while Rock renders it. The template itself never reaches the browser.
        /// </summary>
        public bool IsProfileLavaConfigured { get; set; }

        /// <summary>
        /// Gets or sets whether the person may use AI in chat, when the gates passed: "hidden",
        /// "birth_date_needed" or "allowed". Whether they turned it on is the platform's to say.
        /// </summary>
        public string AiState { get; set; }

        /// <summary>
        /// Gets or sets the address an AI app outside Rock connects to, when the person may use AI
        /// in chat and the church has one.
        /// </summary>
        public string AiServerAddress { get; set; }

        /// <summary>
        /// Gets or sets the address of the page of Rock's own assistant, when the person may use AI
        /// in chat and may see the page.
        /// </summary>
        public string AiAssistantUrl { get; set; }

        /// <summary>
        /// Gets or sets the links the church adds to the person's own menu, in order and only those
        /// they may open, when the gates passed.
        /// </summary>
        public List<ChatMenuLinkBag> MenuLinks { get; set; }

        /// <summary>
        /// Gets or sets the address of the picture shown beside each point, a small square PNG, when
        /// the gates passed and the church has one.
        /// </summary>
        public string PointIconUrl { get; set; }
    }
}
