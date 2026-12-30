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

using Rock.ViewModels.Core.Grid;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration
{
    /// <summary>
    /// One person whose chat data was erased, or is being erased.
    /// </summary>
    public class ChatConfigurationErasureBag
    {
        /// <summary>
        /// Gets or sets when everything was gone, or null while it is being erased.
        /// </summary>
        public DateTime? FinishedDateTime { get; set; }

        /// <summary>
        /// Gets or sets the person.
        /// </summary>
        public PersonFieldBag Person { get; set; }
    }
}
