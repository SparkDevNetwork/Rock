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
using System.Collections.Generic;

namespace Rock.ViewModels.Blocks.Administration.SparkConnectedServices
{
    /// <summary>
    /// What the chat setup form opens with.
    /// </summary>
    public class ChatSetupOptionsBag
    {
        /// <summary>
        /// The names of the people who are Chat Administrators already.
        /// </summary>
        public List<string> CurrentAdministrators { get; set; }

        /// <summary>
        /// Whether the groups filled in had chat on with Stream chat.
        /// </summary>
        public bool HasStreamSelections { get; set; }

        /// <summary>
        /// Whether a group sync runs the Chat Administrators role, so nobody is added to it here.
        /// </summary>
        public bool IsAdministratorListSynced { get; set; }

        /// <summary>
        /// The choices as they start.
        /// </summary>
        public ChatSetupBag Setup { get; set; }
    }
}
