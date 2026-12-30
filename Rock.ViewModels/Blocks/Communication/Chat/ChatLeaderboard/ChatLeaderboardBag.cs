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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatLeaderboard
{
    /// <summary>
    /// The Chat Leaderboard for one period, as the person looking may see it. With neither a list
    /// nor a notice, nobody has a point in the period.
    /// </summary>
    public class ChatLeaderboardBag
    {
        /// <summary>
        /// Gets or sets the list as the block's template drew it.
        /// </summary>
        public string Html { get; set; }

        /// <summary>
        /// Gets or sets why the person is shown no leaderboard, in one sentence.
        /// </summary>
        public string Notice { get; set; }
    }
}
