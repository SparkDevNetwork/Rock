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

using Rock.AI.Agent.Classes.Entity;
using Rock.Model;

namespace Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;

/// <summary>
/// A scheduled job as it appears in the job list, with its health findings.
/// </summary>
internal class ServiceJobResult : EntityResultBase
{
    /// <summary>
    /// The name of the job.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// Whether the job runs on its schedule.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Whether the job is part of Rock's core configuration.
    /// </summary>
    public bool IsSystem { get; set; }

    /// <summary>
    /// The Quartz cron expression that schedules the job.
    /// </summary>
    public string CronExpression { get; set; }

    /// <summary>
    /// When the last run completed.
    /// </summary>
    public DateTime? LastRunDateTime { get; set; }

    /// <summary>
    /// When the last successful run completed.
    /// </summary>
    public DateTime? LastSuccessfulRunDateTime { get; set; }

    /// <summary>
    /// The last status exactly as Rock stores it.
    /// </summary>
    public string LastStatus { get; set; }

    /// <summary>
    /// How long the last run took.
    /// </summary>
    public int? LastRunDurationSeconds { get; set; }

    /// <summary>
    /// When the schedule next fires, or <c>null</c> when the job is not active
    /// or will not fire again.
    /// </summary>
    public DateTime? NextRunDateTime { get; set; }

    /// <summary>
    /// Which results send a notification email.
    /// </summary>
    public JobNotificationStatus NotificationStatus { get; set; }

    /// <summary>
    /// Whether the EnableHistory flag of the job is on. Rock records every run even
    /// when it is off.
    /// </summary>
    public bool IsHistoryEnabled { get; set; }

    /// <summary>
    /// The last status message without HTML. The list cuts it short.
    /// </summary>
    public string StatusMessage { get; set; }

    /// <summary>
    /// The problems found on the job.
    /// </summary>
    public List<ServiceJobFindingResult> Findings { get; set; }

    /// <summary>
    /// The number of completed runs since the requested date.
    /// </summary>
    public int? RunCount { get; set; }

    /// <summary>
    /// The number of completed runs since the requested date that did not
    /// succeed.
    /// </summary>
    public int? NonSuccessfulRunCount { get; set; }

    /// <summary>
    /// When the last run that did not succeed started, since the requested
    /// date.
    /// </summary>
    public DateTime? LastNonSuccessfulRunDateTime { get; set; }

    /// <summary>
    /// Whether the run counts can be too low, because Rock does not have a
    /// record of every run since the requested date.
    /// </summary>
    public bool? IsRunCountPartial { get; set; }
}
