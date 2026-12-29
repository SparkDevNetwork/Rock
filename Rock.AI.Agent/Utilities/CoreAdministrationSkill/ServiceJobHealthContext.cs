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

namespace Rock.AI.Agent.Utilities.CoreAdministrationSkill;

/// <summary>
/// Facts that the job health check needs and that are not stored on the job.
/// </summary>
internal sealed class ServiceJobHealthContext
{
    /// <summary>
    /// The current date and time.
    /// </summary>
    public DateTime Now { get; set; }

    /// <summary>
    /// When the run that is in progress started, or <c>null</c> when the job is not
    /// running or the start time is not known.
    /// </summary>
    public DateTime? RunningSinceDateTime { get; set; }

    /// <summary>
    /// Whether the job notification email has its own recipient. When it does,
    /// somebody is notified even if the job lists no addresses.
    /// </summary>
    public bool HasSharedNotificationRecipient { get; set; }

    /// <summary>
    /// Whether Rock has a record of any past run of the job.
    /// </summary>
    public bool HasRecordedRuns { get; set; }
}
