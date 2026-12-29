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
    /// The person whose profile card the mobile app is opening.
    /// </summary>
    public class ChatMobileProfileOptionsBag
    {
        /// <summary>
        /// Gets or sets the intended viewer, required even if the app has a saved sign-in.
        /// </summary>
        public Guid? CallerPersonAliasGuid { get; set; }

        /// <summary>
        /// Gets or sets the person on the card, by any of their aliases.
        /// </summary>
        public Guid PersonAliasGuid { get; set; }
    }
}
