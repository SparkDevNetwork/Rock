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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatReportDetail
{
    /// <summary>
    /// One thing a moderator did to a chat moderation case.
    /// </summary>
    public class ChatReportEventBag
    {
        /// <summary>
        /// Gets or sets what was done, as a sentence's verb: "Removed the message".
        /// </summary>
        public string Action { get; set; }

        /// <summary>
        /// Gets or sets who did it.
        /// </summary>
        public PersonFieldBag By { get; set; }

        /// <summary>
        /// Gets or sets when.
        /// </summary>
        public DateTimeOffset At { get; set; }
    }
}
