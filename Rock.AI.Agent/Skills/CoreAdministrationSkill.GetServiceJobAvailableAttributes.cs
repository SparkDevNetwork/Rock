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
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Utilities.CoreAdministrationSkill;
using Rock.Attribute;
using Rock.Model;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CoreAdministrationSkill
{
    #region Tool(s)

    /// <summary>
    /// Gets the settings that a job type accepts, with the instructions that the job
    /// type gives to agents.
    /// </summary>
    /// <remarks>
    /// This takes the job type and not a job, so it works before the first job of
    /// that type exists. The current values of a job come from <see cref="GetJob"/>.
    /// </remarks>
    [Description( "Gets the settings a job type accepts, along with each setting's field type and allowed values, and instructions that say what the job does and how to write its settings." )]
    [AgentPurpose( "Provides the setting definitions for a job so its settings can be supplied correctly." )]
    [AgentUsage( "Works whether or not a job of this type exists yet. Read the instructions before you add, change, or run a job, because they name its side effects, such as sending email. For the current setting values of a job, call GetJob." )]
    [AgentToolPrerequisite( "Call LookupJobTypes to determine the jobType." )]
    [AgentToolGuid( "6066ADFC-C245-40B8-AE45-4EED97A37A03" )]
    public AgentToolResult GetServiceJobAvailableAttributes( string jobType )
    {
        /*
            12/16/26 - CLAUDE

            The rule for this skill is that a class name is output only. The job type
            is the one exception. A job class has no entity type row, so there is no
            IdKey to take in its place. The value is compared with the list of
            installed job types and is never used to load a class, so a made-up
            class name is refused.

            Reason: Job types have no other key.
        */
        var type = ServiceJobTypeHelper.GetJobType( jobType );

        if ( type == null )
        {
            return GetUnknownJobTypeResult( jobType );
        }

        var helper = new AgentToolHelper( AgentRequestContext, _logger );

        /*
            12/16/26 - CLAUDE

            This writes rows from a read tool. Rock saves the settings of a job type
            as Attribute rows only the first time it meets that type, so a type that
            nobody has scheduled would appear to have no settings. The rows only
            catch up with what the class already declares, and the job type list in
            the admin screens does the same.

            Reason: A job type that was never scheduled must still return its settings.
        */
        ServiceJobService.UpdateAttributesIfNeeded( type );

        // The settings are attributes on ServiceJob qualified by the Class column. A
        // stub with only that column is enough to load them.
        var stubJob = new Rock.Model.ServiceJob
        {
            Class = type.FullName
        };

        stubJob.LoadAttributes( AgentRequestContext.RockContext );

        var settings = helper.GetAvailableAttributes( stubJob, enforceSecurity: false );
        var instructions = ServiceJobTypeHelper.GetAgentInstructions( type, _logger );
        var historyKey = $"service-job-settings-{type.FullName}";

        if ( !settings.Any() )
        {
            var noSettingsResult = NoData()
                .WithInstructions( $"This job takes no settings. Add it with {nameof( AddOrUpdateJob )} and supply no settings." );

            // The side effects matter even when there is nothing to set.
            if ( instructions != null )
            {
                noSettingsResult.WithInstructions( instructions );
            }

            return noSettingsResult.WithHistoryKey( historyKey );
        }

        // No paging and no cap. The settings of one job type are bounded by its own
        // declaration.
        var result = Success( settings )
            .WithInstructions( instructions ?? $"This job type has not described its settings to agents, so {nameof( AddOrUpdateJob )} refuses to set them. You can explain the settings, add the job with its default settings, and run or schedule it. A person must change the settings on the job's page in Rock." )
            .WithHistoryKey( historyKey );

        var secretKeys = settings
            .Where( s => ServiceJobSettingHelper.IsSecret( stubJob.Attributes[s.Key] ) )
            .Select( s => s.Key )
            .ToList();

        // AddOrUpdateJob refuses a secret too, but by then the person has already
        // typed it in chat. So the agent is told before it asks for any value.
        if ( secretKeys.Any() )
        {
            result.WithInstructions( $"These settings are secrets: {secretKeys.AsDelimited( ", " )}. An agent cannot set them. A person must enter them on the job's page in Rock. Never ask for them in chat." );
        }

        return result;
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Gets the error for a job type that is not installed.
    /// </summary>
    /// <param name="jobType">The value the agent supplied.</param>
    /// <returns>The error result.</returns>
    private AgentToolResult GetUnknownJobTypeResult( string jobType )
    {
        return Error( $"'{jobType}' is not an installed job type." )
            .WithInstructions( $"Call the {nameof( LookupJobTypes )} function to determine the {nameof( jobType )}." );
    }

    #endregion
}
