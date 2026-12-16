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

using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

public partial class CoreAdministrationSkillTests
{
    #region Exception Person Filter

    /// <summary>
    /// The person the filter tests look for. They have two aliases, as a person
    /// does after a merge.
    /// </summary>
    private const int FilteredPersonId = 10;

    [TestMethod]
    public void ListExceptions_WithPerson_ReturnsErrorsFromEveryAliasOfThatPersonOnly()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddExceptionsForTwoPeople( rockContext );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.ListExceptions( personIdKey: IdHasher.Instance.GetHash( FilteredPersonId ) );

        var summaries = GetSuccessContent<PaginatedResult<ExceptionSummaryResult>>( result ).Items.ToList();

        CollectionAssert.AreEquivalent( new[] { "FirstAliasException", "SecondAliasException" }, summaries.Select( s => s.ExceptionType ).ToList() );
        Assert.IsTrue( summaries.All( s => s.Count == 1 ) );
    }

    [TestMethod]
    public void ListExceptionInstances_WithPerson_ReturnsErrorsFromEveryAliasOfThatPersonOnly()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddExceptionsForTwoPeople( rockContext );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.ListExceptionInstances( personIdKey: IdHasher.Instance.GetHash( FilteredPersonId ) );

        var instances = GetSuccessContent<PaginatedResult<ExceptionInstanceResult>>( result ).Items;

        CollectionAssert.AreEquivalent( new[] { 1, 2 }, instances.Select( i => i.Id ).ToList() );
    }

    [TestMethod]
    public void GetExceptionInsights_WithPerson_CountsErrorsFromEveryAliasOfThatPersonOnly()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddExceptionsForTwoPeople( rockContext );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.GetExceptionInsights( personIdKey: IdHasher.Instance.GetHash( FilteredPersonId ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( result );

        Assert.AreEqual( 2, insights.TotalCount );
        Assert.AreEqual( 1, insights.AffectedPersonCount );
        CollectionAssert.AreEquivalent( new[] { "FirstAliasException", "SecondAliasException" }, insights.TopExceptions.Select( e => e.ExceptionType ).ToList() );
    }

    [TestMethod]
    [DataRow( nameof( Rock.AI.Agent.Skills.CoreAdministrationSkill.ListExceptions ) )]
    [DataRow( nameof( Rock.AI.Agent.Skills.CoreAdministrationSkill.ListExceptionInstances ) )]
    [DataRow( nameof( Rock.AI.Agent.Skills.CoreAdministrationSkill.GetExceptionInsights ) )]
    public void ExceptionTools_WithInvalidPerson_ReturnErrorAndNoExceptions( string toolName )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddExceptionsForTwoPeople( rockContext );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = toolName switch
        {
            nameof( skill.ListExceptions ) => skill.ListExceptions( personIdKey: "not-a-key" ),
            nameof( skill.ListExceptionInstances ) => skill.ListExceptionInstances( personIdKey: "not-a-key" ),
            _ => skill.GetExceptionInsights( personIdKey: "not-a-key" )
        };

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsNull( result.GetContent() );
        StringAssert.Contains( result.GetErrorMessages().Single(), "personIdKey" );
    }

    /// <summary>
    /// Adds one exception for each of the two aliases of the filtered person, and
    /// one for a different person.
    /// </summary>
    private static void AddExceptionsForTwoPeople( RockContext rockContext )
    {
        AddException( rockContext, 1, e =>
        {
            e.ExceptionType = "FirstAliasException";
            SetPerson( e, personId: FilteredPersonId, personAliasId: 100 );
        } );

        AddException( rockContext, 2, e =>
        {
            e.ExceptionType = "SecondAliasException";
            SetPerson( e, personId: FilteredPersonId, personAliasId: 101 );
        } );

        AddException( rockContext, 3, e =>
        {
            e.ExceptionType = "OtherPersonException";
            SetPerson( e, personId: 11, personAliasId: 200 );
        } );
    }

    /// <summary>
    /// Gets the content of a result after checking that the tool succeeded.
    /// </summary>
    private static TContent GetSuccessContent<TContent>( AgentToolResult result )
    {
        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );

        return ( TContent ) result.GetContent();
    }

    #endregion
}
