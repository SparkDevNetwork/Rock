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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatAdministratorReads
{
    /// <summary>
    /// The additional configuration options for the Chat Administrator Reads block.
    /// </summary>
    public class ChatAdministratorReadsOptionsBag
    {
        /// <summary>
        /// Gets or sets the most reads the list shows, the newest in the range, so the
        /// filters can say a longer range is cut short.
        /// </summary>
        public int MaximumReads { get; set; }
    }
}
