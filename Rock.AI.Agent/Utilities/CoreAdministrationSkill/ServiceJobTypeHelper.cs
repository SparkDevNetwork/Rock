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
using System.Linq;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;

using Rock.Jobs;
using Rock.Jobs.PostUpdateJobs;
using Rock.Model;

namespace Rock.AI.Agent.Utilities.CoreAdministrationSkill;

/// <summary>
/// Finds installed job types and reads the instructions they give to agents. All
/// job tools share this, so they agree on which job types exist and which of them
/// have described their settings.
/// </summary>
internal static class ServiceJobTypeHelper
{
    /// <summary>
    /// The class name of a run-once job, such as PostV168UpdateIndexes or
    /// PostInstallDataMigrations.
    /// </summary>
    private static readonly Regex _runOnceNameExpression = new Regex( @"^Post(V\d|Update|Install)" );

    /// <summary>
    /// Gets an installed job type by its key.
    /// </summary>
    /// <remarks>
    /// The key is compared to the list of installed job types and is never used to
    /// load a class, so an agent cannot load a class of its choice.
    /// </remarks>
    /// <param name="jobType">The key from the job type lookup. This is the full class name.</param>
    /// <returns>The job class, or <c>null</c> if no installed job type has that key.</returns>
    public static Type GetJobType( string jobType )
    {
        if ( jobType.IsNullOrWhiteSpace() )
        {
            return null;
        }

        return ServiceJobService.GetJobTypes()
            .FirstOrDefault( t => t.FullName.Equals( jobType.Trim(), StringComparison.OrdinalIgnoreCase ) );
    }

    /// <summary>
    /// Determines whether a job type is one that a Rock update adds, runs once, and
    /// then removes.
    /// </summary>
    /// <param name="jobType">The job class.</param>
    /// <returns><c>true</c> if Rock adds and removes jobs of this type itself.</returns>
    public static bool IsRunOnceJobType( Type jobType )
    {
        /*
            12/16/26 - CLAUDE

            About half of the installed job types are run-once jobs. Each one changes
            data or indexes for one Rock update, and then the job deletes itself. An
            agent must not offer one or add one again, because the change was written
            for the data as it was at that update.

            Nothing on these classes marks all of them. PostUpdateJob is the intended
            base class, but most of them derive from RockJob directly, and most share
            the Rock.Jobs namespace with the regular jobs. Their names do follow one
            pattern. A job that deletes itself is not a sign either, because a regular
            job can do that too. The assembly is checked first, because a plugin can
            use the same base class or a similar name.

            Reason: Agents must not add the jobs that belong to a Rock update.
        */
        if ( jobType.Assembly != typeof( RockJob ).Assembly )
        {
            return false;
        }

        return typeof( PostUpdateJob ).IsAssignableFrom( jobType )
            || _runOnceNameExpression.IsMatch( jobType.Name );
    }

    /// <summary>
    /// Reads the instructions that a job class gives to agents.
    /// </summary>
    /// <param name="jobType">The job class.</param>
    /// <param name="logger">The logger that gets any exception.</param>
    /// <returns>The instructions, or <c>null</c> if the job class has none or they cannot be read.</returns>
    public static string GetAgentInstructions( Type jobType, ILogger logger )
    {
        // A plugin job from before Rock v15 can implement the Quartz interface
        // directly. It has no method to ask.
        if ( jobType == null || !typeof( RockJob ).IsAssignableFrom( jobType ) )
        {
            return null;
        }

        try
        {
            // The job scheduler creates a job the same way. The job is never run.
            var job = ( RockJob ) Activator.CreateInstance( jobType );
            var instructions = job.GetAgentInstructions();

            return instructions.IsNullOrWhiteSpace() ? null : instructions.Trim();
        }
        catch ( Exception ex )
        {
            // A faulty plugin job must not break the tools for every other job. It
            // is treated as a job that has not described itself.
            logger.LogError( ex, "Unable to read the AI agent instructions of the job type {JobType}.", jobType.FullName );

            return null;
        }
    }
}
