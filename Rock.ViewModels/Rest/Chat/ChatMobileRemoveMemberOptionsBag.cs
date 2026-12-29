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
    /// The person the mobile app asks to remove.
    /// </summary>
    public class ChatMobileRemoveMemberOptionsBag : ChatMobileChannelOptionsBag
    {
        /// <summary>
        /// Gets or sets the person to remove, by any of their aliases.
        /// </summary>
        public Guid PersonAliasGuid { get; set; }

        /// <summary>
        /// Gets or sets the member who will lead next if the last leader is removed.
        /// </summary>
        public Guid? ReplacementPersonAliasGuid { get; set; }
    }
}
