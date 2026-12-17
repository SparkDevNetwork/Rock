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
    /// The one window a plugin supplies, which chat opens over itself, and the words of the ways to it.
    /// </summary>
    public class ChatPluginWindowBag
    {
        /// <summary>
        /// Gets or sets the versioned address of the window's component.
        /// </summary>
        public string ComponentUrl { get; set; }

        /// <summary>
        /// Gets or sets the words the window's head, the person's own menu and the About settings say.
        /// </summary>
        public string Title { get; set; }

        /// <summary>
        /// Gets or sets the short word on the button beside the person's name.
        /// </summary>
        public string Label { get; set; }

        /// <summary>
        /// Gets or sets a word beside the title, such as a stage of testing. Optional.
        /// </summary>
        public string Tag { get; set; }

        /// <summary>
        /// Gets or sets the line under the title in the About settings. Optional.
        /// </summary>
        public string Description { get; set; }

        /// <summary>
        /// Gets or sets the button's tooltip. Optional.
        /// </summary>
        public string Tooltip { get; set; }
    }
}
