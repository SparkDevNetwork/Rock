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
namespace Rock.ViewModels.Blocks.Administration.SparkConnectedServices
{
    /// <summary>
    /// What the chat card shows. The signing key and the ids of the chat platform are not on it.
    /// </summary>
    public class ChatConfigurationBag
    {
        /// <summary>
        /// Whether the current person is a Rock administrator, who alone may set chat up, turn it off or turn it on.
        /// </summary>
        public bool CanManage { get; set; }

        /// <summary>
        /// Why chat cannot be set up on this Rock whoever asks, such as a staging site, or null when it can.
        /// </summary>
        public string CannotSetUpReason { get; set; }

        /// <summary>
        /// The name of the page or short link that holds /chat, or null when nobody but chat does.
        /// </summary>
        public string ChatAddressHolder { get; set; }

        /// <summary>
        /// Where the page or short link that holds /chat is edited.
        /// </summary>
        public string ChatAddressHolderUrl { get; set; }

        /// <summary>
        /// The address of the Chat Configuration page.
        /// </summary>
        public string ChatConfigurationUrl { get; set; }

        /// <summary>
        /// The full public address people open chat at, or null when there is none.
        /// </summary>
        public string ChatUrl { get; set; }

        /// <summary>
        /// The day the subscription ends, as in "March 14", or null when no end is near.
        /// </summary>
        public string EndsOnText { get; set; }

        /// <summary>
        /// Whether /chat is held by a short link rather than a page.
        /// </summary>
        public bool IsChatAddressHolderShortLink { get; set; }

        /// <summary>
        /// Whether chat is opening for the first time, so its rooms are being made.
        /// </summary>
        public bool IsFirstOpening { get; set; }

        /// <summary>
        /// Whether a key or secret for Stream chat is stored.
        /// </summary>
        public bool IsStreamChatUsed { get; set; }

        /// <summary>
        /// Whether the sync has not finished for longer than it should take.
        /// </summary>
        public bool IsSyncLate { get; set; }

        /// <summary>
        /// When rooms and people were last up to date, as in "today at 9:15 AM", or null when they never were.
        /// </summary>
        public string LastSyncedText { get; set; }

        /// <summary>
        /// Whether Chat Configuration has something that needs attention, other than the end of the subscription.
        /// </summary>
        public bool NeedsAttention { get; set; }

        /// <summary>
        /// How many people the rooms being made have.
        /// </summary>
        public int PersonCount { get; set; }

        /// <summary>
        /// Why turning chat on or off has not finished, or why chat is paused, or null while nothing is wrong.
        /// </summary>
        public string Problem { get; set; }

        /// <summary>
        /// Where the subscription is renewed.
        /// </summary>
        public string RenewUrl { get; set; }

        /// <summary>
        /// How many rooms are being made.
        /// </summary>
        public int RoomCount { get; set; }

        /// <summary>
        /// Where chat stands: the name of a member of Rock's ChatState.
        /// </summary>
        public string State { get; set; }
    }
}
