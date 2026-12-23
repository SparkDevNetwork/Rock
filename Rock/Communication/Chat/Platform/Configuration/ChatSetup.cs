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
using System.Collections.Generic;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// What the setup form asks before chat is enabled.
    /// </summary>
    internal sealed class ChatSetup
    {
        /// <summary>
        /// The youngest age a new organization lets into chat unless it chooses another.
        /// </summary>
        internal const int DefaultMinimumAge = 18;

        /// <summary>
        /// The youngest age an organization may let into chat.
        /// </summary>
        internal const int LowestMinimumAge = 13;

        /// <summary>
        /// The group types whose every group gets a room, or null for the ones chat was already
        /// switched on for, which is how the form starts.
        /// </summary>
        public List<int> GroupTypeIds { get; set; }

        /// <summary>
        /// The single groups that get a room, or null as for <see cref="GroupTypeIds"/>.
        /// </summary>
        public List<int> GroupIds { get; set; }

        /// <summary>
        /// The first Chat Administrator, or null to leave them as they are. Where there is none at all,
        /// whoever enables chat becomes it.
        /// </summary>
        public int? AdministratorPersonId { get; set; }

        /// <summary>
        /// The youngest age that may use chat, at least <see cref="LowestMinimumAge"/>.
        /// </summary>
        public int? MinimumAge { get; set; } = DefaultMinimumAge;

        /// <summary>
        /// Names one filling in of the form, the same each time it is sent, so that Spark sets the
        /// organization up once however often the answer is lost.
        /// </summary>
        public Guid OperationId { get; set; }
    }

    /// <summary>
    /// What enabling chat with a <see cref="ChatSetup"/> would make. Exactly this is then saved.
    /// </summary>
    internal sealed class SetupPreview
    {
        /// <summary>
        /// How many rooms chat begins with.
        /// </summary>
        public int RoomCount { get; set; }

        /// <summary>
        /// How many people are in them.
        /// </summary>
        public int PersonCount { get; set; }

        /// <summary>
        /// How many of those may open chat: old enough, and not inactive, deceased or banned.
        /// </summary>
        public int MayEnterCount { get; set; }

        /// <summary>
        /// How many of the rooms anybody in chat may find and join.
        /// </summary>
        public int PublicRoomCount { get; set; }

        /// <summary>
        /// How many groups of the chosen types get no room, because chat was switched off for them
        /// one by one.
        /// </summary>
        public int GroupsStayingOffCount { get; set; }

        /// <summary>
        /// The group types chat was already switched on for, which the form starts with ticked. One
        /// left out of the setup is switched off.
        /// </summary>
        public List<ChatSetupChoice> LeftoverGroupTypes { get; set; }

        /// <summary>
        /// The single groups chat was already switched on for, as <see cref="LeftoverGroupTypes"/>.
        /// </summary>
        public List<ChatSetupChoice> LeftoverGroups { get; set; }

        /// <summary>
        /// The people who are Chat Administrators already.
        /// </summary>
        public List<int> AdministratorPersonIds { get; set; }

        /// <summary>
        /// Whether a group sync decides who the Chat Administrators are, so that setup adds nobody.
        /// </summary>
        public bool IsAdministratorsRunBySync { get; set; }
    }

    /// <summary>
    /// A group type or a group, by its name.
    /// </summary>
    internal sealed class ChatSetupChoice
    {
        /// <summary>
        /// Its id.
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// Its Guid.
        /// </summary>
        public Guid Guid { get; set; }

        /// <summary>
        /// Its name.
        /// </summary>
        public string Name { get; set; }
    }
}
