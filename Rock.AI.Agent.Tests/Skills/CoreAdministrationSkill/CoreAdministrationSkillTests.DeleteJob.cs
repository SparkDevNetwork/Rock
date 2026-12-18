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

using Rock.Configuration;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

public partial class CoreAdministrationSkillTests
{
    #region DeleteJob

    [TestMethod]
    public void DeleteJob_WithIdleJob_DeletesItAndReplacesItsHistory()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );
        var idKey = GetJobIdKey( job );

        var result = CreateJobSkill( scope ).DeleteJob( idKey );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.IsFalse( DoesJobExist( scope, 10 ) );
        Assert.Contains( idKey, result.GetContent().ToString() );
        Assert.AreEqual( $"service-job-{idKey}", result.GetHistoryContentKey() );
    }

    [TestMethod]
    public void DeleteJob_WithSystemJob_Refuses()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.IsSystem = true );

        var result = CreateJobSkill( scope ).DeleteJob( GetJobIdKey( job ) );

        AssertJobError( result, "system job and cannot be deleted" );
        Assert.IsTrue( DoesJobExist( scope, 10 ) );
    }

    [TestMethod]
    public void DeleteJob_WithJobPulseWithoutTheSystemFlag_Refuses()
    {
        using var scope = CreateJobScope();

        var job = SeedJobPulse( scope, isSystem: false );

        var result = CreateJobSkill( scope ).DeleteJob( GetJobIdKey( job ) );

        AssertJobError( result, "system job and cannot be deleted" );
        Assert.IsTrue( DoesJobExist( scope, job.Id ) );
    }

    [TestMethod]
    public void DeleteJob_WithRunningJob_Refuses()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.LastStatus = "Running" );

        var result = CreateJobSkill( scope ).DeleteJob( GetJobIdKey( job ) );

        AssertJobError( result, "is running and cannot be deleted" );
        Assert.IsTrue( DoesJobExist( scope, 10 ) );
    }

    [TestMethod]
    public void DeleteJob_ForPersonWithoutRights_DeletesIt()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        var result = CreateJobSkillWithoutRights( scope ).DeleteJob( GetJobIdKey( job ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.IsFalse( DoesJobExist( scope, 10 ) );
    }

    /// <summary>
    /// Determines whether a job is in the database.
    /// </summary>
    /// <param name="scope">The scope of the app.</param>
    /// <param name="jobId">The Id of the job.</param>
    /// <returns><c>true</c> if the job exists.</returns>
    private static bool DoesJobExist( TestHelper.RockAppScope scope, int jobId )
    {
        return scope.App.CreateRockContext().Set<ServiceJob>().Any( j => j.Id == jobId );
    }

    #endregion
}
