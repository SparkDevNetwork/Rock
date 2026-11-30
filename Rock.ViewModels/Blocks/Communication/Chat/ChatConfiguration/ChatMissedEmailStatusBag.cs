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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration
{
    /// <summary>
    /// The missed chat email's state as the configuration screen shows it under its settings: what
    /// the job last did, or why no email is sent. Three values the screen shows together and never
    /// sends back.
    /// </summary>
    public class ChatMissedEmailStatusBag
    {
        /// <summary>
        /// Gets or sets the line's lead in bold, such as when the job last ran, or null for none.
        /// </summary>
        public string Heading { get; set; }

        /// <summary>
        /// Gets or sets the sentence after the lead.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets whether the line asks the administrator to act, which draws it as a warning.
        /// </summary>
        public bool IsWarning { get; set; }
    }
}
