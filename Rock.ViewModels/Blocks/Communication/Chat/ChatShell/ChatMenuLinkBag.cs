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
    /// A link the church adds to the menu a person opens on their own name.
    /// </summary>
    public class ChatMenuLinkBag
    {
        /// <summary>
        /// Gets or sets what the link says, as plain text of at most 40 characters.
        /// </summary>
        public string Title { get; set; }

        /// <summary>
        /// Gets or sets where it leads: a whole web address or, on the web alone, a path of this Rock.
        /// </summary>
        public string Url { get; set; }

        /// <summary>
        /// Gets or sets the CSS class names of its icon, letters, digits, hyphens and single spaces
        /// alone, or null for the plain link icon.
        /// </summary>
        public string IconCssClass { get; set; }

        /// <summary>
        /// Gets or sets whether the link leads to chat's own leaderboard, and so is shown only while
        /// Chat Points is on, which the chat platform says. Null in the settings, which show every link.
        /// </summary>
        public bool? IsForPoints { get; set; }
    }
}
