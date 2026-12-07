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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatReportDetail
{
    /// <summary>
    /// What the Chat Report Detail block opens with.
    /// </summary>
    public class ChatReportDetailInitializationBox
    {
        /// <summary>
        /// Gets or sets why the block shows no case, or null where it shows one.
        /// </summary>
        public string ErrorMessage { get; set; }

        /// <summary>
        /// Gets or sets the case the page names.
        /// </summary>
        public long CaseId { get; set; }

        /// <summary>
        /// Gets or sets whether the person may act on the case: remove or restore its message,
        /// dismiss it or ban its person from chat. Reading it needs View alone.
        /// </summary>
        public bool CanAct { get; set; }

        /// <summary>
        /// Gets or sets the address of the Chat Reports list.
        /// </summary>
        public string ListUrl { get; set; }
    }
}
