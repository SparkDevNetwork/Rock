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

using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Utility;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration
{
    /// <summary>
    /// The organization's chat settings as the configuration screen sees them. What was
    /// issued when chat was set up, the signing key above all, is not here in any form.
    /// </summary>
    public class ChatConfigurationBag
    {
        /// <summary>
        /// Gets or sets whether public profile details, email, mobile phone, badges and the
        /// profile card template, are visible by default.
        /// </summary>
        public bool AreChatProfilesVisible { get; set; }

        /// <summary>
        /// Gets or sets the platform's switch, omitted when unavailable or still off on save.
        /// </summary>
        public bool? ArePointsEnabled { get; set; }

        /// <summary>
        /// Gets or sets the reason the editor cannot change Chat Points.
        /// </summary>
        public string PointsUnavailableReason { get; set; }

        /// <summary>
        /// Gets or sets whether anyone may start a direct message by default.
        /// </summary>
        public bool IsOpenDirectMessagingAllowed { get; set; }

        /// <summary>
        /// Gets or sets the youngest age that may use chat, or null where an older setting has none.
        /// </summary>
        public int? MinimumAge { get; set; }

        /// <summary>
        /// Gets or sets the Data View naming who may start a direct message.
        /// </summary>
        public ListItemBag DirectMessageAccessDataView { get; set; }

        /// <summary>
        /// Gets or sets the Data Views whose members carry a badge.
        /// </summary>
        public List<ListItemBag> ChatBadgeDataViews { get; set; }

        /// <summary>
        /// Gets or sets the Lava drawn on a person's profile card when they show their public
        /// profile details, or blank for none.
        /// </summary>
        public string ProfileCardLavaTemplate { get; set; }

        /// <summary>
        /// Gets or sets the Lava commands the profile card template may run.
        /// </summary>
        public List<ListItemBag> ProfileCardEnabledLavaCommands { get; set; }

        /// <summary>
        /// Gets or sets whether people may search for and send GIFs.
        /// </summary>
        public bool AreGifsEnabled { get; set; }

        /// <summary>
        /// Gets or sets whether a person away from chat is emailed the mentions and direct
        /// messages they missed. Null keeps the stored value, so a screen opened before this
        /// setting existed cannot save it off.
        /// </summary>
        public bool? IsMissedEmailEnabled { get; set; }

        /// <summary>
        /// Gets or sets whether a person may let their own AI use their chat.
        /// </summary>
        public bool IsAiConnectionAllowed { get; set; }

        /// <summary>
        /// Gets or sets where View Profile leads, with {PersonGuid} or {PersonId} in the place of
        /// the person, or null for Rock's own person page.
        /// </summary>
        public string ViewProfileAddress { get; set; }

        /// <summary>
        /// Gets or sets the links added to the menu a person opens on their own name, as stored.
        /// </summary>
        public List<ChatMenuLinkBag> MenuLinks { get; set; }

        /// <summary>
        /// Gets or sets the binary file of the picture shown beside each point, or null for a plain "+1".
        /// </summary>
        public ListItemBag PointsIcon { get; set; }

        /// <summary>
        /// Gets or sets the Person attribute each person's total is written to.
        /// </summary>
        public ListItemBag PointsAttribute { get; set; }

        /// <summary>
        /// Gets or sets the Person attributes to choose from. Read only.
        /// </summary>
        public List<ListItemBag> PointsAttributes { get; set; }

        /// <summary>
        /// Gets or sets the address of the page that holds chat, as a route such as "chat", or
        /// null where the page has none.
        /// </summary>
        public string ChatAddress { get; set; }

        /// <summary>
        /// Gets or sets what stands before the address, such as "https://rock.example.org/".
        /// Read only.
        /// </summary>
        public string ChatAddressRoot { get; set; }

        /// <summary>
        /// Gets or sets whether chat has another address than /chat and nobody holds that one.
        /// Read only.
        /// </summary>
        public bool IsChatAddressFree { get; set; }

        /// <summary>
        /// Gets or sets what keeps part of chat from working. Read only, and answered again
        /// with each save.
        /// </summary>
        public ChatConfigurationAttentionBag Attention { get; set; }
    }
}
