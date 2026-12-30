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

namespace Rock.ViewModels.Rest.Chat
{
    /// <summary>
    /// Whether chat is open to a person now that they were asked for their birthdate. It never
    /// carries the date.
    /// </summary>
    public class ChatMobileBirthdateBag
    {
        /// <summary>
        /// Gets or sets the outcome as a stable code: "ok" when chat is open to the person, or why it is not.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// Gets or sets the sentence to show the person when chat is not open to them.
        /// </summary>
        public string Message { get; set; }
    }
}
