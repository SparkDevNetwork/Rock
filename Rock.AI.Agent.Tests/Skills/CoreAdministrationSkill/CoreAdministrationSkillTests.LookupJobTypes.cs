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
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent;
using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.Enums.AI.Agent;
using Rock.Jobs;
using Rock.Model;
using Rock.Tests.Shared.TestAccess.AI.Agent;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

public partial class CoreAdministrationSkillTests
{
    #region LookupJobTypes

    [TestMethod]
    public void LookupJobTypes_WithNoFilter_ReturnsTheTypesOfTheJobDetailScreenExceptRunOnceJobs()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).LookupJobTypes();
        var keys = GetJobTypeResults( result ).Select( t => t.Key ).ToList();

        // Every regular core job describes itself to agents and no run-once job does.
        // A test in Rock.Tests keeps it that way. So the instructions tell the two
        // kinds apart here without the rule that the tool uses.
        var screenKeys = ServiceJobService.GetJobTypeOptions().Select( o => o.JobType.Value ).ToList();
        var runOnceKeys = ServiceJobService.GetJobTypes()
            .Where( t => t.Assembly == typeof( RockJob ).Assembly )
            .Where( t => ( ( RockJob ) Activator.CreateInstance( t ) ).GetAgentInstructions() == null )
            .Select( t => t.FullName )
            .ToList();

        CollectionAssert.AreEquivalent( screenKeys.Except( runOnceKeys ).ToList(), keys );
        CollectionAssert.Contains( runOnceKeys, "Rock.Jobs.PostInstallDataMigrations" );
        CollectionAssert.Contains( runOnceKeys, "Rock.Jobs.PostV12DataMigrationsAddInteractionIndexes" );
        CollectionAssert.Contains( keys, "Rock.Jobs.RockCleanup" );
        CollectionAssert.Contains( keys, "Rock.Jobs.UpdateAnalyticsSourcePostalCode" );
        CollectionAssert.Contains( keys, typeof( DescribedTestJob ).FullName );
        Assert.AreEqual( "service-job-types", result.GetHistoryContentKey() );
    }

    [TestMethod]
    public void LookupJobTypes_ByTheNameOfARunOnceJob_FindsNothing()
    {
        using var scope = CreateJobScope();

        Assert.AreEqual( ToolStatus.NoData, CreateJobSkill( scope ).LookupJobTypes( "PostInstallDataMigrations" ).GetStatus() );
    }

    [TestMethod]
    [DataRow( typeof( PostV2SurveyTestJob ) )]
    [DataRow( typeof( PluginPostUpdateTestJob ) )]
    public void LookupJobTypes_WithPluginJobThatLooksLikeARunOnceJob_ListsIt( Type jobType )
    {
        using var scope = CreateJobScope();

        var keys = GetJobTypeResults( CreateJobSkill( scope ).LookupJobTypes() ).Select( t => t.Key ).ToList();

        CollectionAssert.Contains( keys, jobType.FullName );
    }

    [TestMethod]
    public void LookupJobTypes_WithNoFilter_LeavesOutClassesOfTheSchedulerLibrary()
    {
        using var scope = CreateJobScope();

        var keys = GetJobTypeResults( CreateJobSkill( scope ).LookupJobTypes() ).Select( t => t.Key );

        Assert.IsFalse( keys.Any( k => k.StartsWith( "Quartz." ) ) );
    }

    [TestMethod]
    public void LookupJobTypes_ReportsWhetherTheTypeHasInstructions()
    {
        using var scope = CreateJobScope();

        var types = GetJobTypeResults( CreateJobSkill( scope ).LookupJobTypes() ).ToDictionary( t => t.Key );

        Assert.IsTrue( types[typeof( DescribedTestJob ).FullName].HasInstructions );
        Assert.IsTrue( types["Rock.Jobs.RockCleanup"].HasInstructions );
        Assert.IsFalse( types[typeof( UndescribedTestJob ).FullName].HasInstructions );
        Assert.IsFalse( types[typeof( ThrowingConstructorTestJob ).FullName].HasInstructions );
        Assert.IsFalse( types[typeof( ThrowingInstructionsTestJob ).FullName].HasInstructions );
    }

    [TestMethod]
    public void LookupJobTypes_LeavesOutTheInstructionsText()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).LookupJobTypes( "Described Test Job" );

        Assert.DoesNotContain( DescribedTestJob.Instructions, GetAllText( result ) );
    }

    [TestMethod]
    public void LookupJobTypes_ByPartialName_MatchesTheNameAndTheKey()
    {
        using var scope = CreateJobScope();
        var skill = CreateJobSkill( scope );

        CollectionAssert.AreEqual( new[] { "Rock.Jobs.RockCleanup" }, GetJobTypeResults( skill.LookupJobTypes( "rock cleanup" ) ).Select( t => t.Key ).ToArray() );
        CollectionAssert.AreEqual( new[] { "Rock.Jobs.RockCleanup" }, GetJobTypeResults( skill.LookupJobTypes( "Jobs.RockCleanup" ) ).Select( t => t.Key ).ToArray() );
        Assert.AreEqual( ToolStatus.NoData, skill.LookupJobTypes( "No such job" ).GetStatus() );
    }

    /// <summary>
    /// Gets the job types from the result of the lookup tool.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The job types.</returns>
    private static List<ServiceJobTypeResult> GetJobTypeResults( AgentToolResult result )
    {
        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );

        return ( result.GetResults() ?? ( System.Collections.IEnumerable ) result.GetContent() ).Cast<ServiceJobTypeResult>().ToList();
    }

    #endregion
}
