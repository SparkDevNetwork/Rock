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
namespace Rock.Enums.Communication.Chat
{
    /// <summary>
    /// What came of something a person's AI did in chat.
    /// </summary>
    public enum ChatAiActivityOutcome
    {
        /// <summary>
        /// It has started and no answer is recorded yet.
        /// </summary>
        Started = 0,

        /// <summary>
        /// It was answered.
        /// </summary>
        Completed = 1,

        /// <summary>
        /// It was refused.
        /// </summary>
        Refused = 2,

        /// <summary>
        /// The prepared message has not been sent or discarded.
        /// </summary>
        Waiting = 3,

        /// <summary>
        /// The person sent the prepared message.
        /// </summary>
        Sent = 4,

        /// <summary>
        /// The person discarded the prepared message.
        /// </summary>
        Discarded = 5,

        /// <summary>
        /// A newer message replaced the prepared one before it was opened.
        /// </summary>
        Replaced = 6,

        /// <summary>
        /// The prepared message was not opened in time.
        /// </summary>
        Expired = 7
    }
}
