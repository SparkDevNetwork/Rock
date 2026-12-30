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
using Rock.ViewModels.Blocks;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration
{
    /// <summary>
    /// What the chat configuration screen is given when it opens.
    /// </summary>
    public class ChatConfigurationInitializationBox : BlockBox
    {
        /// <summary>
        /// Gets or sets whether chat has everything it needs to run. False means the
        /// screen shows how to enable chat rather than settings for it.
        /// </summary>
        public bool IsChatConfigured { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the current person can edit the chat configuration.
        /// </summary>
        public bool IsEditable { get; set; }

        /// <summary>
        /// Gets or sets whether this organization was enabled and this Rock server cannot
        /// read the chat credentials it was given. The screen then says so instead of
        /// pointing back at Connected Services, which has nothing to offer it.
        /// </summary>
        public bool IsCredentialUnreadable { get; set; }

        /// <summary>
        /// Gets or sets whether chat is paused because this Rock runs on a different database
        /// than the one chat was turned on for: a test copy, or a Rock that has moved. The
        /// screen then asks which, and a Rock administrator may say it moved.
        /// </summary>
        public bool IsOnAnotherDatabase { get; set; }

        /// <summary>
        /// Gets or sets whether chat is paused because this Rock was restored from a backup, so
        /// that people removed since then would be let back in. A Rock administrator may say that
        /// chat goes on from it.
        /// </summary>
        public bool IsRestoredFromBackup { get; set; }

        /// <summary>
        /// Gets or sets whether the current person may say that Rock moved, or that chat goes on
        /// from a restored backup.
        /// </summary>
        public bool MayConfirmRock { get; set; }

        /// <summary>
        /// Gets or sets whether the current person may erase a person's chat data and see whose was.
        /// </summary>
        public bool MayEraseChatData { get; set; }

        /// <summary>
        /// Gets or sets where chat stands: the name of a member of Rock's ChatState.
        /// </summary>
        public string State { get; set; }

        /// <summary>
        /// Gets or sets the Chat Administrators, or null when the person looking may not view
        /// that group.
        /// </summary>
        public ChatConfigurationPeopleBag Administrators { get; set; }

        /// <summary>
        /// Gets or sets the people banned from chat, or null when the person looking may not view
        /// that group.
        /// </summary>
        public ChatConfigurationPeopleBag BannedPeople { get; set; }

        /// <summary>
        /// Gets or sets the settings of Stream chat, when this organization uses it. The screen
        /// then shows those instead.
        /// </summary>
        public StreamChatConfigurationBag StreamConfiguration { get; set; }

        /// <summary>
        /// Gets or sets the settings, when there are any to show.
        /// </summary>
        public ChatConfigurationBag Configuration { get; set; }

        /// <summary>
        /// Gets or sets where an administrator goes to enable chat.
        /// </summary>
        public string ConnectedServicesUrl { get; set; }

        /// <summary>
        /// Gets or sets where the Chat Reports queue is, or null when the person looking
        /// may not open it.
        /// </summary>
        public string ReportsUrl { get; set; }
    }
}
