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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration
{
    /// <summary>
    /// The Chat Administrators or the banned people.
    /// </summary>
    public class ChatConfigurationPeopleBag
    {
        /// <summary>
        /// Gets or sets whether the current person may edit the group that keeps this list.
        /// </summary>
        public bool IsEditable { get; set; }

        /// <summary>
        /// Gets or sets whether a group sync keeps this list, so it is not changed by hand.
        /// </summary>
        public bool IsSynced { get; set; }

        /// <summary>
        /// Gets or sets the people on the list, by name.
        /// </summary>
        public List<ChatConfigurationPersonBag> People { get; set; }
    }
}
