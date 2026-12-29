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
/// The kinds of problem the job health check can report.
/// </summary>
internal enum ServiceJobFindingCode
{
    /// <summary>
    /// The last run failed.
    /// </summary>
    Failing = 0,

    /// <summary>
    /// The last run completed with warnings.
    /// </summary>
    Warning = 1,

    /// <summary>
    /// The schedule says the job should have run by now.
    /// </summary>
    Overdue = 2,

    /// <summary>
    /// The job has been running for much longer than expected.
    /// </summary>
    Stuck = 3,

    /// <summary>
    /// The job is active and has a schedule, but has never run.
    /// </summary>
    NeverRun = 4,

    /// <summary>
    /// Several scheduled runs have passed since the last success.
    /// </summary>
    NoRecentSuccess = 5,

    /// <summary>
    /// The cron expression is not valid, so the job never runs.
    /// </summary>
    InvalidSchedule = 6,

    /// <summary>
    /// The last run took longer than the time between runs.
    /// </summary>
    Overlapping = 7,

    /// <summary>
    /// The job has a problem, and nobody is notified.
    /// </summary>
    Unwatched = 8,

    /// <summary>
    /// The job has a problem, and there are no past runs to compare with. This
    /// is advice and not an error.
    /// </summary>
    NoHistory = 9
}
