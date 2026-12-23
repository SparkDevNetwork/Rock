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

using Rock.ViewModels.Utility;

namespace Rock.ViewModels.Blocks.Administration.SparkConnectedServices
{
    /// <summary>
    /// What an administrator chooses when setting chat up.
    /// </summary>
    public class ChatSetupBag
    {
        /// <summary>
        /// The first Chat Administrator, as a person alias.
        /// </summary>
        public ListItemBag Administrator { get; set; }

        /// <summary>
        /// The single groups that get chat.
        /// </summary>
        public List<ListItemBag> Groups { get; set; }

        /// <summary>
        /// The group types whose groups all get chat.
        /// </summary>
        public List<ListItemBag> GroupTypes { get; set; }

        /// <summary>
        /// The youngest age that may open chat.
        /// </summary>
        public int? MinimumAge { get; set; }

        /// <summary>
        /// The id of this setup, the same each time it is sent again, so that nothing is set up twice.
        /// </summary>
        public Guid? OperationId { get; set; }
    }
}
