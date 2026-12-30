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
    /// How a person's own two chat settings stand.
    /// </summary>
    public class ChatMobilePersonSettingsBag
    {
        /// <summary>
        /// Gets or sets the outcome as a stable code: "ok", or why the settings were not read or saved.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// Gets or sets the sentence to show the person when they were refused.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether Rock saved the setting but the chat platform
        /// had not taken it yet when the answer was sent.
        /// </summary>
        public bool IsPending { get; set; }

        /// <summary>
        /// Gets or sets whether the person's profile details show to others, by their own choice or
        /// else the church's default. Null when refused.
        /// </summary>
        public bool? IsShowingProfileDetails { get; set; }

        /// <summary>
        /// Gets or sets whether anyone may message the person, by their own choice or else the
        /// church's default. Null when refused.
        /// </summary>
        public bool? IsOpenDirectMessageAllowed { get; set; }
    }
}
