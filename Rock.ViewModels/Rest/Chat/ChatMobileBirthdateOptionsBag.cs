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

namespace Rock.ViewModels.Rest.Chat
{
    /// <summary>
    /// The birthdate chat asked a person for before it can open.
    /// </summary>
    public class ChatMobileBirthdateOptionsBag
    {
        /// <summary>
        /// Gets or sets the person the app means to act as, whose birthdate this is.
        /// </summary>
        public Guid? CallerPersonAliasGuid { get; set; }

        /// <summary>
        /// Gets or sets the date as year, month and day: "yyyy-MM-dd". It is text, since a date or
        /// number that cannot be read is repeated in the error Rock answers with.
        /// </summary>
        public string Birthdate { get; set; }
    }
}
