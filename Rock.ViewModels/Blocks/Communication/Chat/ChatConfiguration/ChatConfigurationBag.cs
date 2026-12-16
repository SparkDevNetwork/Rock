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

using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration
{
    /// <summary>
    /// The church's chat settings as the configuration screen sees them. The signing
    /// key is not here in any form: the browser learns only that one is present, and
    /// the platform-issued values below are shown but never taken back from here.
    /// </summary>
    public class ChatConfigurationBag
    {
        /// <summary>
        /// Gets or sets whether public profile details, email, mobile phone, badges and the
        /// profile card template, are visible by default.
        /// </summary>
        public bool AreChatProfilesVisible { get; set; }

        /// <summary>
        /// Gets or sets the platform's switch, absent when unavailable or unchanged on save.
        /// </summary>
        public bool? ArePointsEnabled { get; set; }

        /// <summary>
        /// Gets or sets the optional Person attribute that receives the total.
        /// </summary>
        public string PointsAttributeGuid { get; set; }

        /// <summary>
        /// Gets or sets whether this save retries an unconfirmed request for existing totals.
        /// </summary>
        public bool IsPointsResendRetry { get; set; }

        /// <summary>
        /// Gets or sets the integer Person attributes the editor may choose.
        /// </summary>
        public List<ListItemBag> PointsAttributes { get; set; }

        /// <summary>
        /// Gets or sets whether anyone may start a direct message by default.
        /// </summary>
        public bool IsOpenDirectMessagingAllowed { get; set; }

        /// <summary>
        /// Gets or sets the youngest age that may use chat, or null for no limit.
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
        /// Gets or sets the page that holds the chat block, which every link in a missed
        /// chat email opens.
        /// </summary>
        public PageRouteValueBag ChatPage { get; set; }

        /// <summary>
        /// Gets or sets what the missed chat email's job last did, or why no email is sent.
        /// Shown here read only, and never taken back from here.
        /// </summary>
        public ChatMissedEmailStatusBag MissedEmailStatus { get; set; }

        /// <summary>
        /// Gets or sets whether a message's first link shows a preview of the page it opens.
        /// </summary>
        public bool AreLinkPreviewsEnabled { get; set; }

        /// <summary>
        /// Gets or sets the chat project this church talks to. Issued when chat was
        /// enabled and shown here read only.
        /// </summary>
        public string ProjectUrl { get; set; }

        /// <summary>
        /// Gets or sets the key the browser presents to that project. Public by design,
        /// issued when chat was enabled, shown here read only.
        /// </summary>
        public string PublishableKey { get; set; }

        /// <summary>
        /// Gets or sets this church's id on the chat platform. Read only.
        /// </summary>
        public string TenantId { get; set; }

        /// <summary>
        /// Gets or sets the id of the key pair registered for this church. Read only.
        /// </summary>
        public string Kid { get; set; }

        /// <summary>
        /// Gets or sets whether a signing key is stored. The key itself never leaves
        /// the server, so this is all the screen is told about it.
        /// </summary>
        public bool IsChurchKeyPresent { get; set; }
    }
}
