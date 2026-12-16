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
        /// Whether the form left the stored destination for points alone.
        /// </summary>
        public bool IsPointsAttributeKept { get; set; }

        /// <summary>
        /// Whether the same form is retrying delivery to an authorized destination.
        /// </summary>
        public bool IsPointsResendRetry { get; set; }

        /// <summary>
        /// The settings to store, or null when the save was refused.
        /// </summary>
        public ChatPlatformConfiguration Configuration { get; set; }

        /// <summary>
        /// Whether the screen sent no missed message email switch, so the stored switch and chat page
        /// are kept: a screen opened before they existed sends neither, and must not turn the emails
        /// off by clearing either one.
        /// </summary>
        public bool IsMissedEmailKept { get; set; }
    }
}
