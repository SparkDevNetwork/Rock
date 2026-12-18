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

namespace Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;

/// <summary>
/// The runs of a job within a number of days.
/// </summary>
internal class ServiceJobRunHistoryResult
{
    /// <summary>
    /// The number of days that were searched.
    /// </summary>
    public int HistoryDays { get; set; }

    /// <summary>
    /// The number of runs that matched. This can be more than the number of
    /// runs that are returned.
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>
    /// The number of runs that matched, by status.
    /// </summary>
    public Dictionary<string, int> CountsByStatus { get; set; }

    /// <summary>
    /// The newest runs, newest first.
    /// </summary>
    public List<ServiceJobRunResult> Runs { get; set; }
}
