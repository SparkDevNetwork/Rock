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

using Rock.ViewModels.Blocks;

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatShell
{
    /// <summary>
    /// What the chat shell is given when it opens.
    /// </summary>
    public class ChatShellInitializationBox : BlockBox
    {
        /// <summary>
        /// Gets or sets whether chat may open for this person and, if so, where the platform is.
        /// </summary>
        public ChatShellSessionBag Session { get; set; }

        /// <summary>
        /// Gets or sets the name and username of the person approving the sign-in.
        /// </summary>
        public string DesktopAccount { get; set; }

        /// <summary>
        /// Gets or sets the photo URL of the person approving the sign-in, or null if absent.
        /// </summary>
        public string DesktopPhotoUrl { get; set; }

        /// <summary>
        /// Gets or sets the protected form value bound to this browser login.
        /// </summary>
        public string DesktopRequestToken { get; set; }

        /// <summary>
        /// Gets or sets the optional local artwork for a point.
        /// </summary>
        public ChatPointImageBag PointImage { get; set; }

        /// <summary>
        /// Gets or sets the optional page about points a plugin supplies.
        /// </summary>
        public ChatPointPageBag PointPage { get; set; }

        /// <summary>
        /// Gets or sets the optional window a plugin supplies.
        /// </summary>
        public ChatPluginWindowBag PluginWindow { get; set; }

        /// <summary>
        /// Gets or sets the channel named by the ChannelGuid page parameter, which opens first
        /// when present, or null.
        /// </summary>
        public Guid? ChannelGuid { get; set; }

        /// <summary>
        /// Gets or sets the root of the thread named by the ThreadRoot page parameter, whose drawer
        /// opens over the channel when present, or null.
        /// </summary>
        public long? ThreadRootId { get; set; }

        /// <summary>
        /// Gets or sets the message named by the Message page parameter, which the thread drawer,
        /// or with no thread root the conversation, scrolls to and flashes when present, or null.
        /// </summary>
        public long? MessageId { get; set; }

        /// <summary>
        /// Gets or sets the part of Chat settings the ChatSettings page parameter names, which
        /// opens at that part once chat is ready: only "notifications", or null.
        /// </summary>
        public string ChatSettingsSection { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the page narrows the directory, the people
        /// search and the rooms pinned for everyone to the person's campus.
        /// </summary>
        public bool AreSharedChannelsFilteredByCampus { get; set; }

        /// <summary>
        /// Gets or sets the church's name, drawn at the top of the sidebar and as the sender of a
        /// message posted by the church.
        /// </summary>
        public string OrganizationName { get; set; }

        /// <summary>
        /// Gets or sets the church's active campuses, which the chat names every campus a room
        /// or a person carries from. A campus renamed shows at the next page load.
        /// </summary>
        public List<ChatCampusBag> Campuses { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the block's Person Profile Page lets this
        /// person view it, asked as the page was built: a profile offers View profile only then.
        /// </summary>
        public bool MayViewProfile { get; set; }
    }
}
