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
    /// What enabling chat with the chosen groups, administrator and age would do.
    /// </summary>
    public class ChatSetupPreviewBag
    {
        /// <summary>
        /// How many of the people are old enough to open chat.
        /// </summary>
        public int AllowedPersonCount { get; set; }

        /// <summary>
        /// How many groups of the chosen types stay without chat, because it is turned off on the group itself.
        /// </summary>
        public int GroupStayingOffCount { get; set; }

        /// <summary>
        /// Whether Rock does not know the birthdate of the chosen administrator.
        /// </summary>
        public bool IsAdministratorAgeUnknown { get; set; }

        /// <summary>
        /// Whether the chosen administrator is under the minimum age.
        /// </summary>
        public bool IsAdministratorTooYoung { get; set; }

        /// <summary>
        /// How many people the rooms would have.
        /// </summary>
        public int PersonCount { get; set; }

        /// <summary>
        /// How many of the rooms anyone in chat could find and join.
        /// </summary>
        public int PublicRoomCount { get; set; }

        /// <summary>
        /// How many rooms would be made.
        /// </summary>
        public int RoomCount { get; set; }
    }
}
