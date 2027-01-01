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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// What Rock adds to a person's profile card when they show their public profile details: how
    /// to reach them and the church's own template. Read as the card opens, never stored by chat.
    /// </summary>
    public class ChatProfileDetailsBag
    {
        /// <summary>
        /// Gets or sets whether the person shows their details to the person asking. False when they
        /// hide them, from everybody or from somebody they blocked, and then only the profile page's
        /// link may be set; false too wherever chat would not show this person to the person asking,
        /// and then nothing is set at all.
        /// </summary>
        public bool IsShown { get; set; }

        /// <summary>
        /// Gets or sets whether the chat platform gave no answer to whether the person shows their
        /// details to the person asking, so that nothing is shown and the card says it could not tell.
        /// Set alike whatever the person's setting and whoever they blocked.
        /// </summary>
        public bool IsCheckFailed { get; set; }

        /// <summary>
        /// Gets or sets the person's email address, or null when they have none Rock still sends to.
        /// </summary>
        public string Email { get; set; }

        /// <summary>
        /// Gets or sets the person's mobile phone as Rock formats it for display, or null when they
        /// have none or it is unlisted.
        /// </summary>
        public string MobilePhone { get; set; }

        /// <summary>
        /// Gets or sets the tel: address that dials the mobile phone.
        /// </summary>
        public string MobilePhoneUri { get; set; }

        /// <summary>
        /// Gets or sets the church's profile card template rendered for this person, already made
        /// safe to draw, or null when there is no template or it rendered nothing.
        /// </summary>
        public string LavaHtml { get; set; }

        /// <summary>
        /// Gets or sets the address View Profile opens for the person, the church's own or else
        /// Rock's person page, set only when the viewer may open it and chat shows them the person;
        /// set whether or not the person shows their details, since the page has its own security.
        /// </summary>
        public string PersonProfileUrl { get; set; }

        /// <summary>
        /// Gets or sets whether the card is a chat bot's, which shows its description and offers
        /// Block, and Details to those who may edit the bot, but never Report.
        /// </summary>
        public bool IsBot { get; set; }

        /// <summary>
        /// Gets or sets a bot's description as plain text, never run as a template; null for a person.
        /// </summary>
        public string BotDescription { get; set; }

        /// <summary>
        /// Gets or sets the address that opens the bot on the Chat Bots page, which the card's
        /// Details links to; set only when Rock security lets the person asking edit the bot and
        /// the page lets them in, and null for a person.
        /// </summary>
        public string BotPageUrl { get; set; }
    }
}
