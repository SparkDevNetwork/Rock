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

namespace Rock.AI.Agent.Classes.Skills.EventCalendarSkill;

/// <summary>
/// The simple ways an event item occurrence can repeat. A schedule that
/// repeats in any other way must be edited in Rock.
/// </summary>
internal enum EventRecurrence
{
    /// <summary>
    /// The event takes place one time.
    /// </summary>
    None = 0,

    /// <summary>
    /// The event repeats every day.
    /// </summary>
    Daily = 1,

    /// <summary>
    /// The event repeats every week on the day of the week it starts on.
    /// </summary>
    Weekly = 2
}
