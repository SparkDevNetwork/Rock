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
    /// What the signed-in person may change in the room.
    /// </summary>
    public class ChatMobileMemberRightsBag
    {
        /// <summary>
        /// Gets or sets whether the intended person was signed in when the request arrived.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// Gets or sets the sentence to show if the sign-in changed.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets whether the person may add and remove members.
        /// </summary>
        public bool CanManageMembers { get; set; }

        /// <summary>
        /// Gets or sets whether the person may rename the conversation.
        /// </summary>
        public bool CanRename { get; set; }

        /// <summary>
        /// Gets or sets the last leader for whom the caller must choose a successor.
        /// </summary>
        public Guid? LastLeaderPersonAliasGuid { get; set; }
    }
}
