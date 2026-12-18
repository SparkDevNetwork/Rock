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
using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.AI.Agent.Utilities.CoreAdministrationSkill;
using Rock.Model;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CoreAdministrationSkill
{
    #region Tool(s)

    /// <summary>
    /// Looks up the job types that can be added in Rock.
    /// </summary>
    /// <remarks>
    /// This returns the list that the job detail screen offers, without the run-once
    /// jobs that a Rock update adds and removes by itself. AddOrUpdateJob refuses to
    /// add those. The settings and the instructions text are left out on purpose, to
    /// keep the list small.
    /// </remarks>
    [Description( "Looks up the job types installed in Rock, meaning the kinds of scheduled job that can be added." )]
    [AgentPurpose( "Finds the jobType key needed to add a job or to read the settings of a job type." )]
    [AgentUsage( "Plugin job types appear here alongside the built-in ones. When hasInstructions is false, the job type has not described its settings, so an agent can add and run it but cannot set its settings. Jobs that run once during a Rock update are not listed, because Rock adds and removes them itself." )]
    [AgentToolGuid( "50128385-5AF5-4B91-9B71-939572FD6887" )]
    public AgentToolResult LookupJobTypes( string partialName = null )
    {
        // Two plugins can hold a class with the same full name, so group by it first.
        var typesByKey = ServiceJobService.GetJobTypes()
            .GroupBy( t => t.FullName )
            .ToDictionary( g => g.Key, g => g.First() );

        var options = ServiceJobService.GetJobTypeOptions()
            .Where( o => !ServiceJobTypeHelper.IsRunOnceJobType( typesByKey[o.JobType.Value] ) );

        if ( partialName.IsNotNullOrWhiteSpace() )
        {
            options = options.Where( o => o.JobType.Text.ContainsIgnoreCase( partialName )
                || o.JobType.Value.ContainsIgnoreCase( partialName ) );
        }

        var results = options
            .OrderBy( o => o.JobType.Text )
            .ThenBy( o => o.JobType.Value )
            .Select( o => new ServiceJobTypeResult
            {
                Key = o.JobType.Value,
                Name = o.JobType.Text,
                Description = o.DefaultDescription.IsNullOrWhiteSpace() ? null : o.DefaultDescription,
                HasInstructions = ServiceJobTypeHelper.GetAgentInstructions( typesByKey[o.JobType.Value], _logger ) != null
            } )
            .ToList();

        if ( !results.Any() )
        {
            return NoData()
                .WithInstructions( $"No job type matched. Call {nameof( LookupJobTypes )} with no filter to see every job type that can be added." );
        }

        // No paging and no cap. The set is bounded by installed code, so it only
        // moves when a plugin or a new version of Rock is installed.
        return Success( results )
            .WithHistoryKey( "service-job-types" );
    }

    #endregion
}
