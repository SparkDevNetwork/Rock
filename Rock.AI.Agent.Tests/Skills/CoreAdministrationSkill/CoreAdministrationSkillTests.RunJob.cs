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

using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Enums.AI.Agent;
using Rock.Tasks;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

public partial class CoreAdministrationSkillTests
{
    #region RunJob

    [TestMethod]
    public void RunJob_WithIdleJob_QueuesItAndDoesNotSayThatItRan()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        var result = CreateJobSkill( scope ).RunJob( GetJobIdKey( job ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        CollectionAssert.AreEqual( new[] { 10 }, GetQueuedJobIds( scope ) );
        Assert.Contains( "queued", result.GetContent().ToString() );
        Assert.Contains( GetJobIdKey( job ), result.GetContent().ToString() );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "has not run yet" ) ) );
    }

    [TestMethod]
    [DataRow( true )]
    [DataRow( false )]
    public void RunJob_WithJobPulse_RefusesAndSendsNothing( bool isSystem )
    {
        using var scope = CreateJobScope();

        var job = SeedJobPulse( scope, isSystem );

        var result = CreateJobSkill( scope ).RunJob( GetJobIdKey( job ) );

        AssertJobError( result, "Job Pulse cannot be run by hand" );
        Assert.IsEmpty( GetQueuedJobIds( scope ) );
    }

    [TestMethod]
    public void RunJob_WithRunningJob_RefusesAndSaysThatTheStatusCanBeStale()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.LastStatus = "Running" );

        var result = CreateJobSkill( scope ).RunJob( GetJobIdKey( job ) );

        AssertJobError( result, "already running" );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "out of date" ) ) );
        Assert.IsEmpty( GetQueuedJobIds( scope ) );
    }

    [TestMethod]
    public void RunJob_ForPersonWithoutRights_QueuesIt()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        var result = CreateJobSkillWithoutRights( scope ).RunJob( GetJobIdKey( job ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        CollectionAssert.AreEqual( new[] { 10 }, GetQueuedJobIds( scope ) );
    }

    [TestMethod]
    public void RunJob_WithUnknownIdKey_ReturnsError()
    {
        using var scope = CreateJobScope();

        AssertJobError( CreateJobSkill( scope ).RunJob( "NotAKey" ), "'NotAKey'" );
        AssertJobError( CreateJobSkill( scope ).RunJob( null ), "is not the IdKey of a job" );
        Assert.IsEmpty( GetQueuedJobIds( scope ) );
    }

    /// <summary>
    /// Gets the Ids of the jobs that were queued. The test app captures bus messages
    /// in place of sending them, so no job runs.
    /// </summary>
    /// <param name="scope">The scope of the app.</param>
    /// <returns>The Ids.</returns>
    private static int[] GetQueuedJobIds( TestHelper.RockAppScope scope )
    {
        return scope.PublishedBusMessages
            .OfType<ProcessRunJobNow.Message>()
            .Select( m => m.JobId )
            .ToArray();
    }

    #endregion
}
