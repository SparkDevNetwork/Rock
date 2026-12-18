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

namespace Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;

/// <summary>
/// A single past run of a job.
/// </summary>
internal class ServiceJobRunResult
{
    /// <summary>
    /// When the run started.
    /// </summary>
    public DateTime? StartDateTime { get; set; }

    /// <summary>
    /// How long the run took, or <c>null</c> when it did not complete.
    /// </summary>
    public int? DurationSeconds { get; set; }

    /// <summary>
    /// The status of the run.
    /// </summary>
    public string Status { get; set; }

    /// <summary>
    /// The status message without HTML, cut short when it is long.
    /// </summary>
    public string StatusMessage { get; set; }
}
