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
    /// The one page about points a plugin supplies, which chat opens in the conversation's place.
    /// </summary>
    public class ChatPointPageBag
    {
        /// <summary>
        /// Gets or sets the versioned address of the page's component.
        /// </summary>
        public string ComponentUrl { get; set; }

        /// <summary>
        /// Gets or sets the words the page's header and the ways to it say.
        /// </summary>
        public string Title { get; set; }
    }
}
