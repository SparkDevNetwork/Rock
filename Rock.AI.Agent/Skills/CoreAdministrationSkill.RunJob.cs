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

using System.ComponentModel;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Utilities.CoreAdministrationSkill;
using Rock.Configuration;
using Rock.SystemGuid;
using Rock.Tasks;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CoreAdministrationSkill
{
    #region Tool(s)

    /// <summary>
    /// Starts a scheduled job now.
    /// </summary>
    /// <remarks>
    /// This sends the same message as the Run Now button, so it also works on a web
    /// farm. Nothing comes back from that message. The tool can say only that the
    /// job is queued, and never that it ran.
    /// </remarks>
    [AgentGuardrail( "This starts a real job on the server. A job can send messages to many people, charge payments, or change many records. Tell the user the exact job and its side effects, and get a clear yes before proceeding." )]
    [Description( "Queues a scheduled job to run now. It does not wait for the job and does not return the outcome of the run." )]
    [AgentUsage( "Call GetServiceJobAvailableAttributes with the job's type to read its side effects before you ask the user to confirm. Wait a while after this call, then call GetJob to see the outcome." )]
    [AgentToolPreamble( "Queuing the job." )]
    [AgentToolPrerequisite( "Call ListJobs to determine the jobIdKey." )]
    [AgentToolGuid( "852692A0-3DD4-46B7-9D80-FD2C0F73E7F1" )]
    public AgentToolResult RunJob( string jobIdKey )
    {
        // The status decides whether the job can run, so read it with a new context.
        using var rockContext = RockApp.Current.CreateRockContext();

        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );

        if ( !TryGetServiceJob( helper, jobIdKey, out var job, out var errorResult ) )
        {
            return errorResult;
        }

        if ( IsJobPulse( job ) )
        {
            return Error( "Job Pulse cannot be run by hand. It runs by itself about once a minute." );
        }

        if ( ServiceJobHealthEvaluator.IsRunning( job ) )
        {
            return Error( $"The '{job.Name}' job is already running." )
                .WithInstructions( RunningStatusInstructions );
        }

        new ProcessRunJobNow.Message { JobId = job.Id }.Send();

        return Success( $"The '{job.Name}' job (IdKey {job.IdKey}) is queued to run." )
            .WithInstructions( $"The job has not run yet. Do not say that it ran or succeeded. Call {nameof( GetJob )} later to see the outcome." );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// The instructions for a job that is refused because it is running.
    /// </summary>
    private const string RunningStatusInstructions = "The running status can be out of date when the application restarted during a run. If GetJob shows a Stuck finding, tell the user. Rock clears the status the next time it starts.";

    /// <summary>
    /// Determines whether the job is Job Pulse, which schedules every other job.
    /// </summary>
    /// <param name="job">The job to check.</param>
    /// <returns><c>true</c> if the job is Job Pulse.</returns>
    private static bool IsJobPulse( Rock.Model.ServiceJob job )
    {
        return job.Guid == Rock.SystemGuid.ServiceJob.JOB_PULSE.AsGuid();
    }

    #endregion
}
