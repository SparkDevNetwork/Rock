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

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// What came of a save the Chat Configuration block asked for.
    /// </summary>
    internal sealed class ChatConfigurationSaveResult
    {
        /// <summary>
        /// Whether the save was allowed.
        /// </summary>
        public bool IsSaved { get; set; }

        /// <summary>
        /// What the editor can do when a setting could not be saved.
        /// </summary>
        public string ErrorMessage { get; set; }

        /// <summary>
        /// What is wrong with a setting that was sent, or null. Nothing was changed then, here or
        /// on the platform.
        /// </summary>
        public string RefusalMessage { get; set; }

        /// <summary>
        /// The address chat's page is to have, or null where it was not changed.
        /// </summary>
        public string ChatAddress { get; set; }

        /// <summary>
        /// The settings to store, or null when the save was refused.
        /// </summary>
        public ChatPlatformConfiguration Configuration { get; set; }

        /// <summary>
        /// The names of the settings changed on the screen, the only ones to store.
        /// </summary>
        public List<string> Changed { get; set; }

        /// <summary>
        /// Whether Chat Points is on, as the platform answered, or null when it did not.
        /// </summary>
        public bool? ArePointsEnabled { get; set; }
    }
}
