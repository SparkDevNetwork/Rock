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

using System;

namespace Rock.ViewModels.Rest.Chat
{
    /// <summary>
    /// One of a person's own chat settings to save, or neither a setting nor a value to only read them.
    /// </summary>
    public class ChatMobilePersonSettingsOptionsBag
    {
        /// <summary>
        /// Gets or sets the person the app means to act as, whose settings these are.
        /// </summary>
        public Guid? CallerPersonAliasGuid { get; set; }

        /// <summary>
        /// Gets or sets the setting to save: "profile_details" or "open_dm".
        /// </summary>
        public string Setting { get; set; }

        /// <summary>
        /// Gets or sets whether the setting is turned on. It goes with a setting, never alone.
        /// </summary>
        public bool? Value { get; set; }
    }
}
