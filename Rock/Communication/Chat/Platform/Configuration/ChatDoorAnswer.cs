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

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Whether the chat platform lets people into this organization's chat, as it answered.
    /// </summary>
    internal sealed class ChatDoorAnswer
    {
        /// <summary>
        /// Whether people may use chat.
        /// </summary>
        public bool IsOpen { get; set; }

        /// <summary>
        /// How many times it has been closed.
        /// </summary>
        public long Epoch { get; set; }

        /// <summary>
        /// Whether it is closed and nothing begun before the closing is still under way.
        /// </summary>
        public bool IsSettled { get; set; }

        /// <summary>
        /// Whether the answer also carries what follows. The answers to opening and closing do not.
        /// </summary>
        public bool IsWhole { get; set; }

        /// <summary>
        /// Whether it is closed because the subscription ended.
        /// </summary>
        public bool IsEnded { get; set; }

        /// <summary>
        /// When the subscription ends, or null where no end is known.
        /// </summary>
        public DateTimeOffset? ServiceEndsAt { get; set; }

        /// <summary>
        /// The Rock this organization's chat belongs to, as
        /// <see cref="ChatPlatformConfigurationService.ReadDatabaseIdentity"/> names one, or null where the
        /// platform was never told.
        /// </summary>
        public string RockIdentity { get; set; }
    }
}
