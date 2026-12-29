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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent;
using Rock.AI.Agent.Classes.Entity;
using Rock.Configuration;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Tests.Shared.TestAccess.AI.Agent;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

public partial class CoreAdministrationSkillTests
{
    #region GetServiceJobAvailableAttributes

    [TestMethod]
    public void GetServiceJobAvailableAttributes_WithKnownType_ReturnsSettingsAndInstructions()
    {
        using var scope = CreateJobScope();
        var jobType = typeof( DescribedTestJob ).FullName;

        var result = CreateJobSkill( scope ).GetServiceJobAvailableAttributes( jobType );

        CollectionAssert.AreEquivalent( new[] { "Recipient", "BatchSize", "ApiPassword", "ApiToken" }, GetJobSettingKeys( result ) );
        CollectionAssert.Contains( result.GetInstructions(), DescribedTestJob.Instructions );
        Assert.AreEqual( $"service-job-settings-{jobType}", result.GetHistoryContentKey() );
    }

    [TestMethod]
    public void GetServiceJobAvailableAttributes_WithTypeThatWasNeverScheduled_StillReturnsSettings()
    {
        using var scope = CreateJobScope();
        var rockContext = scope.App.CreateRockContext();

        // Nothing has touched a job type yet, so no setting is stored.
        Assert.IsFalse( rockContext.Set<Rock.Model.Attribute>().Any( a => a.EntityTypeQualifierColumn == "Class" ) );
        Assert.IsFalse( rockContext.Set<ServiceJob>().Any() );

        var result = CreateJobSkill( scope ).GetServiceJobAvailableAttributes( "Rock.Jobs.RockCleanup" );

        CollectionAssert.Contains( GetJobSettingKeys( result ), "AuditLogExpirationDays" );
    }

    [TestMethod]
    public void GetServiceJobAvailableAttributes_WithTypeWithoutInstructions_SaysThatAnAgentCannotSetThem()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).GetServiceJobAvailableAttributes( typeof( UndescribedTestJob ).FullName );

        CollectionAssert.AreEqual( new[] { "Greeting" }, GetJobSettingKeys( result ) );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "has not described its settings" ) ) );
    }

    [TestMethod]
    [DataRow( typeof( DescribedTestJob ), "These settings are secrets: ApiPassword, ApiToken." )]
    [DataRow( typeof( RequiredSecretTestJob ), "These settings are secrets: ApiKey." )]
    [DataRow( typeof( UndescribedSecretTestJob ), "These settings are secrets: ApiPassword." )]
    public void GetServiceJobAvailableAttributes_WithSecretSettings_SaysThatAPersonMustEnterThem( Type jobType, string expectedText )
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).GetServiceJobAvailableAttributes( jobType.FullName );

        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( expectedText )
            && i.Contains( "An agent cannot set them" )
            && i.Contains( "on the job's page in Rock" )
            && i.Contains( "Never ask for them in chat" ) ), GetAllText( result ) );
    }

    [TestMethod]
    [DataRow( typeof( UndescribedTestJob ) )]
    [DataRow( typeof( NoSettingsTestJob ) )]
    public void GetServiceJobAvailableAttributes_WithoutSecretSettings_DoesNotMentionSecrets( Type jobType )
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).GetServiceJobAvailableAttributes( jobType.FullName );

        Assert.DoesNotContain( "secret", GetAllText( result ) );
    }

    [TestMethod]
    public void GetServiceJobAvailableAttributes_WithTypeWithoutSettings_ReturnsNoDataAndTheSideEffects()
    {
        using var scope = CreateJobScope();
        var jobType = typeof( NoSettingsTestJob ).FullName;

        var result = CreateJobSkill( scope ).GetServiceJobAvailableAttributes( jobType );

        Assert.AreEqual( ToolStatus.NoData, result.GetStatus() );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "takes no settings" ) ) );
        CollectionAssert.Contains( result.GetInstructions(), NoSettingsTestJob.Instructions );
        Assert.AreEqual( $"service-job-settings-{jobType}", result.GetHistoryContentKey() );
    }

    [TestMethod]
    [DataRow( "Rock.Jobs.NoSuchJob" )]
    [DataRow( "Rock.Model.Person" )]
    [DataRow( "System.Diagnostics.Process" )]
    [DataRow( "" )]
    [DataRow( null )]
    public void GetServiceJobAvailableAttributes_WithUnknownType_NamesTheLookup( string jobType )
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).GetServiceJobAvailableAttributes( jobType );

        AssertJobError( result, $"'{jobType}' is not an installed job type" );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "LookupJobTypes" ) ) );
    }

    [TestMethod]
    public void GetServiceJobAvailableAttributes_ForPersonWithoutRights_ReturnsEverySettingAsWritable()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkillWithoutRights( scope ).GetServiceJobAvailableAttributes( typeof( DescribedTestJob ).FullName );

        CollectionAssert.AreEquivalent( new[] { "Recipient", "BatchSize", "ApiPassword", "ApiToken" }, GetJobSettings( result ).Select( a => a.Key ).ToArray() );
        Assert.IsFalse( GetJobSettings( result ).Any( a => a.IsReadOnly == true ) );
    }

    /// <summary>
    /// Gets the settings from the result of the settings tool.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The settings.</returns>
    private static AttributeResult[] GetJobSettings( AgentToolResult result )
    {
        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );

        return ( result.GetResults() ?? ( System.Collections.IEnumerable ) result.GetContent() ).Cast<AttributeResult>().ToArray();
    }

    /// <summary>
    /// Gets the keys of the settings from the result of the settings tool.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The keys.</returns>
    private static string[] GetJobSettingKeys( AgentToolResult result )
    {
        return GetJobSettings( result ).Select( a => a.Key ).ToArray();
    }

    #endregion
}
