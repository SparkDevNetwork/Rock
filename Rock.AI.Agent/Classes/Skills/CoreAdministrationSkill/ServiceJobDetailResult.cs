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

using Rock.AI.Agent.Classes.Entity;

namespace Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;

/// <summary>
/// A single scheduled job with its settings and recent runs.
/// </summary>
internal class ServiceJobDetailResult : ServiceJobResult
{
    /// <summary>
    /// The description of the job.
    /// </summary>
    public string Description { get; set; }

    /// <summary>
    /// The key of the job type. This is the class name of the job.
    /// </summary>
    public string JobType { get; set; }

    /// <summary>
    /// What the job type does, or <c>null</c> when its class is not installed.
    /// </summary>
    public string JobTypeDescription { get; set; }

    /// <summary>
    /// The addresses that get the notification emails.
    /// </summary>
    public string NotificationEmails { get; set; }

    /// <summary>
    /// The number of past runs that Rock keeps.
    /// </summary>
    public int HistoryCount { get; set; }

    /// <summary>
    /// The setting values of the job. Secret values are masked.
    /// </summary>
    public List<AttributeValueResult> Settings { get; set; }

    /// <summary>
    /// The recent runs of the job.
    /// </summary>
    public ServiceJobRunHistoryResult RecentRuns { get; set; }
}
