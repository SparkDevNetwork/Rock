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

namespace Rock.ViewModels.Rest.Chat
{
    /// <summary>
    /// The plain facts Rock shows on a chat profile card, without HTML.
    /// </summary>
    public class ChatMobileProfileDetailsBag
    {
        /// <summary>
        /// Gets or sets whether the intended person was signed in when the request arrived.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// Gets or sets the sentence to show if the sign-in changed.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets whether the person shows their contact details to the viewer.
        /// </summary>
        public bool IsShown { get; set; }

        /// <summary>
        /// Gets or sets whether the chat platform gave no answer to whether the person shows their
        /// details to the person asking, so that nothing is shown and the app can say it could not tell.
        /// Set alike whatever the person's setting and whoever they blocked.
        /// </summary>
        public bool IsCheckFailed { get; set; }

        /// <summary>
        /// Gets or sets the email address, when active.
        /// </summary>
        public string Email { get; set; }

        /// <summary>
        /// Gets or sets the listed mobile number as Rock formats it.
        /// </summary>
        public string MobilePhone { get; set; }

        /// <summary>
        /// Gets or sets the address used to dial that number.
        /// </summary>
        public string MobilePhoneUri { get; set; }

        /// <summary>
        /// Gets or sets whether the card belongs to a bot.
        /// </summary>
        public bool IsBot { get; set; }

        /// <summary>
        /// Gets or sets the plain text a bot shows in place of contact details.
        /// </summary>
        public string BotDescription { get; set; }

        /// <summary>
        /// Gets or sets the whole address View Profile opens for the person, whether or not they
        /// show their contact details, or null where the viewer may not open it.
        /// </summary>
        public string PersonProfileUrl { get; set; }
    }
}
