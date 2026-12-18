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
using Rock.Model;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CoreAdministrationSkill
{
    #region Tool(s)

    /// <summary>
    /// Deletes a scheduled job and its run history.
    /// </summary>
    [AgentGuardrail( "This permanently deletes the job and all of its run history. Confirm the exact job with the user before proceeding. To stop a job for a while, turn it off instead." )]
    [Description( "Deletes a scheduled job and its run history. System jobs and running jobs cannot be deleted." )]
    [AgentToolPreamble( "Deleting the job." )]
    [AgentToolPrerequisite( "Call ListJobs to determine the jobIdKey." )]
    [AgentToolGuid( "21044A62-493B-4F49-9708-6A4949DB119E" )]
    public AgentToolResult DeleteJob( string jobIdKey )
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );
        var jobService = new ServiceJobService( rockContext );

        if ( !TryGetServiceJob( helper, jobIdKey, out var job, out var errorResult ) )
        {
            return errorResult;
        }

        /*
            12/16/26 - CLAUDE

            CanDelete returns true for every job, and nothing in the model stops the
            delete of a system job. Only the admin screens block it, so this tool has
            to block it too. Job Pulse is checked by its Guid as well. Without it no
            job is ever scheduled again, and no error is shown.

            Reason: Nothing below this tool protects a system job.
        */
        if ( job.IsSystem || IsJobPulse( job ) )
        {
            return Error( $"The '{job.Name}' job is a system job and cannot be deleted." );
        }

        if ( ServiceJobHealthEvaluator.IsRunning( job ) )
        {
            return Error( $"The '{job.Name}' job is running and cannot be deleted now." )
                .WithInstructions( RunningStatusInstructions );
        }

        if ( !jobService.CanDelete( job, out var errorMessage ) )
        {
            return Error( errorMessage );
        }

        var name = job.Name;
        var idKey = job.IdKey;

        // The database deletes the run history along with the job.
        jobService.Delete( job );

        helper.SaveChangesIfNoErrors();

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        var message = $"The '{name}' job (IdKey {idKey}) and its run history have been deleted.";

        return Success( message )
            .WithHistoryContent( message, ServiceJobResultHelper.GetHistoryKey( idKey ) );
    }

    #endregion
}
