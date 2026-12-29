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

namespace Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;

/// <summary>
/// The status of one past run of a job. It leaves out NeverRun, which describes
/// a job and not a run.
/// </summary>
internal enum ServiceJobRunStatus
{
    /// <summary>
    /// The run completed with no problems.
    /// </summary>
    Success = 0,

    /// <summary>
    /// The run completed, but with warnings.
    /// </summary>
    Warning = 1,

    /// <summary>
    /// The run failed, or the job could not be loaded.
    /// </summary>
    Exception = 2,

    /// <summary>
    /// The run has not completed.
    /// </summary>
    Running = 3
}
