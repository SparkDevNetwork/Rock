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
namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Where an organization's chat stands. Never stored: worked out by
    /// <see cref="ChatPlatformConfiguration.State"/>.
    /// </summary>
    internal enum ChatState
    {
        /// <summary>
        /// Chat was never enabled here, so it may be.
        /// </summary>
        NotSetUp,

        /// <summary>
        /// Chat is wanted, and the platform has not yet confirmed that people may come in.
        /// </summary>
        Opening,

        /// <summary>
        /// People may use chat.
        /// </summary>
        On,

        /// <summary>
        /// Chat was turned off, and the platform has not yet confirmed that everybody is out.
        /// </summary>
        Closing,

        /// <summary>
        /// Chat was turned off. Everything is kept.
        /// </summary>
        Off,

        /// <summary>
        /// Chat is wanted, and its subscription has ended.
        /// </summary>
        Ended,

        /// <summary>
        /// This Rock may not be the one chat belongs to: it runs on another database than chat was
        /// turned on for, or was restored from a backup. A person has to say which.
        /// </summary>
        Paused,

        /// <summary>
        /// Chat is set up, and Rock cannot read its credentials, or which database it runs on.
        /// </summary>
        Unreadable
    }
}
