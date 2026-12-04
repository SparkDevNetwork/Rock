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
using System.Collections.Generic;

using Rock.ViewModels.Core.Grid;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatReportDetail
{
    /// <summary>
    /// One person's report under a chat moderation case.
    /// </summary>
    public class ChatReportBag
    {
        /// <summary>
        /// Gets or sets who reported.
        /// </summary>
        public PersonFieldBag Reporter { get; set; }

        /// <summary>
        /// Gets or sets the reason, as the report dialog words it.
        /// </summary>
        public string Reason { get; set; }

        /// <summary>
        /// Gets or sets the reporter's own words, or null.
        /// </summary>
        public string Note { get; set; }

        /// <summary>
        /// Gets or sets when they reported.
        /// </summary>
        public DateTimeOffset CreatedAt { get; set; }

        /// <summary>
        /// Gets or sets what the reporter saw, oldest first; empty for a person.
        /// </summary>
        public List<ChatReportMessageBag> Snapshot { get; set; }
    }
}
