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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// An outside app the person has let use their chat.
    /// </summary>
    public class ChatAiAppBag
    {
        /// <summary>
        /// Gets or sets the key that names this app when it is disconnected.
        /// </summary>
        public string IdKey { get; set; }

        /// <summary>
        /// Gets or sets the app's name.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets when the person last accepted its sign-in.
        /// </summary>
        public DateTimeOffset? AllowedDateTime { get; set; }

        /// <summary>
        /// Gets or sets when it last used chat, or null when it has not yet.
        /// </summary>
        public DateTimeOffset? LastUsedDateTime { get; set; }
    }
}
