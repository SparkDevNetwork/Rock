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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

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
    #region GetExceptionInsights

    [TestMethod]
    public void GetExceptionInsights_WithNoExceptions_ReturnsNoData()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.GetExceptionInsights();

        Assert.AreEqual( ToolStatus.NoData, result.GetStatus() );
    }

    [TestMethod]
    public void GetExceptionInsights_WithExceptions_ReturnsTotals()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddSite( rockContext, 1 );
        AddPage( rockContext, 1 );

        // The same error three times: twice for one person through two aliases,
        // and once for somebody else.
        AddException( rockContext, 1, e =>
        {
            e.SiteId = 1;
            e.PageId = 1;
            SetPerson( e, personId: 10, personAliasId: 100 );
        } );
        AddException( rockContext, 2, e =>
        {
            e.SiteId = 1;
            e.PageId = 1;
            SetPerson( e, personId: 10, personAliasId: 101 );
        } );
        AddException( rockContext, 3, e =>
        {
            e.SiteId = 1;
            SetPerson( e, personId: 11, personAliasId: 200 );
        } );

        // A different error with nobody signed in, and no page or site.
        AddException( rockContext, 4, e => e.ExceptionType = "System.TimeoutException" );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.GetExceptionInsights();
        var insights = GetSuccessContent<ExceptionInsightsResult>( result );

        Assert.AreEqual( 4, insights.TotalCount );
        Assert.AreEqual( 2, insights.UniqueExceptionCount );
        Assert.AreEqual( 2, insights.AffectedPersonCount );
        Assert.AreEqual( 2, insights.NoPageCount );
        Assert.AreEqual( 1, insights.NoSiteCount );

        var page = insights.TopPages.Single();
        Assert.AreEqual( "Page 1", page.Name );
        Assert.AreEqual( IdHasher.Instance.GetHash( 1 ), page.IdKey );
        Assert.AreEqual( 2, page.Total );

        var site = insights.CountBySite.Single();
        Assert.AreEqual( "Site 1", site.Name );
        Assert.AreEqual( IdHasher.Instance.GetHash( 1 ), site.IdKey );
        Assert.AreEqual( 3, site.Total );

        Assert.AreEqual( string.Empty, result.GetHistoryContent() ?? string.Empty );
    }

    [TestMethod]
    public void GetExceptionInsights_WithQuietDays_ReturnsZeroForThem()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddException( rockContext, 1, e => e.CreatedDateTime = new DateTime( 2026, 2, 27, 11, 0, 0 ) );
        AddException( rockContext, 2, e => e.CreatedDateTime = new DateTime( 2026, 2, 27, 13, 0, 0 ) );
        AddException( rockContext, 3, e => e.CreatedDateTime = new DateTime( 2026, 3, 1, 0, 0, 0 ) );
        AddException( rockContext, 4, e => e.CreatedDateTime = new DateTime( 2026, 3, 1, 23, 59, 59 ) );
        AddException( rockContext, 5, e => e.CreatedDateTime = new DateTime( 2026, 3, 3, 0, 0, 0 ) );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        // The range starts in the middle of the first day, crosses a month, and
        // ends at a midnight that belongs to the day after the range.
        var result = skill.GetExceptionInsights(
            startDateTime: new DateTime( 2026, 2, 27, 12, 0, 0 ),
            endDateTime: new DateTime( 2026, 3, 3 ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( result );

        CollectionAssert.AreEqual(
            new[] { "2026-02-27: 1", "2026-02-28: 0", "2026-03-01: 2", "2026-03-02: 0" },
            insights.CountByDay.Select( d => $"{d.Date}: {d.Count}" ).ToList() );
        Assert.AreEqual( 3, insights.TotalCount );
    }

    [TestMethod]
    public void GetExceptionInsights_WithMoreThanTenErrors_ReturnsTenMostCommonInOrder()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // Errors 1 to 11 happen that many times, and error 12 ties with error 11.
        var id = 1;

        for ( var errorNumber = 1; errorNumber <= 12; errorNumber++ )
        {
            for ( var i = 0; i < Math.Min( errorNumber, 11 ); i++ )
            {
                var exceptionType = $"Error{errorNumber}";
                AddException( rockContext, id++, e => e.ExceptionType = exceptionType );
            }
        }

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( skill.GetExceptionInsights() );

        // The tie goes to the error that was logged most recently.
        CollectionAssert.AreEqual(
            new[] { "Error12", "Error11", "Error10", "Error9", "Error8", "Error7", "Error6", "Error5", "Error4", "Error3" },
            insights.TopExceptions.Select( e => e.ExceptionType ).ToList() );
        CollectionAssert.AreEqual(
            new[] { 11, 11, 10, 9, 8, 7, 6, 5, 4, 3 },
            insights.TopExceptions.Select( e => e.Count ).ToList() );

        // The errors that did not make the list are still in the totals.
        Assert.AreEqual( 12, insights.UniqueExceptionCount );
        Assert.AreEqual( 77, insights.TotalCount );
    }

    [TestMethod]
    public void GetExceptionInsights_WithRepeatedError_DescribesItFromItsLatestOccurrence()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var first = RockDateTime.Now.AddDays( -3 );
        var last = RockDateTime.Now.AddDays( -1 );
        var sharedPrefix = new string( 'x', 255 );

        // The descriptions only differ after the 255 characters that errors are
        // grouped by, so this is one error.
        AddException( rockContext, 1, e =>
        {
            e.CreatedDateTime = first;
            e.Description = sharedPrefix + " for person 1";
        } );
        var latest = AddException( rockContext, 2, e =>
        {
            e.CreatedDateTime = last;
            e.Description = sharedPrefix + " for person 2";
        } );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var error = GetSuccessContent<ExceptionInsightsResult>( skill.GetExceptionInsights() ).TopExceptions.Single();

        Assert.AreEqual( sharedPrefix + "...", error.Description );
        Assert.AreEqual( 2, error.Count );
        Assert.AreEqual( first, error.FirstOccurredDateTime );
        Assert.AreEqual( last, error.LastOccurredDateTime );
        Assert.AreEqual( latest.Id, error.SampleException.Id );
        Assert.AreEqual( latest.Guid, error.SampleException.Guid );
    }

    [TestMethod]
    public void GetExceptionInsights_WithMoreThanTenPages_ReturnsTenPagesWithMostErrors()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // Page 12 has two errors, spread over two sites. The rest have one each.
        for ( var pageId = 1; pageId <= 12; pageId++ )
        {
            AddPage( rockContext, pageId );

            var exceptionPageId = pageId;
            AddException( rockContext, pageId, e => e.PageId = exceptionPageId );
        }

        AddSite( rockContext, 1 );
        AddException( rockContext, 13, e =>
        {
            e.PageId = 12;
            e.SiteId = 1;
        } );

        // More errors without a page than with any one page.
        AddException( rockContext, 14 );
        AddException( rockContext, 15 );
        AddException( rockContext, 16 );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( skill.GetExceptionInsights() );

        CollectionAssert.AreEqual(
            new[] { "Page 12: 2", "Page 1: 1", "Page 2: 1", "Page 3: 1", "Page 4: 1", "Page 5: 1", "Page 6: 1", "Page 7: 1", "Page 8: 1", "Page 9: 1" },
            insights.TopPages.Select( p => $"{p.Name}: {p.Total}" ).ToList() );
        Assert.AreEqual( 3, insights.NoPageCount );
        Assert.AreEqual( 16, insights.TotalCount );
    }

    [TestMethod]
    public void GetExceptionInsights_WithInnerException_CountsOnlyOutermost()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddException( rockContext, 1, e => e.ExceptionType = "OuterException" );
        AddException( rockContext, 2, e =>
        {
            e.ExceptionType = "InnerException";
            e.ParentId = 1;
        } );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( skill.GetExceptionInsights() );

        Assert.AreEqual( 1, insights.TotalCount );
        Assert.AreEqual( "OuterException", insights.TopExceptions.Single().ExceptionType );
    }

    [TestMethod]
    public void GetExceptionInsights_WithExceptionType_MatchesAnyPartOfTheName()
    {
        AssertFilterFindsOnlyMatchingException(
            e => e.ExceptionType = "System.Data.SqlClient.SqlException",
            skill => skill.GetExceptionInsights( exceptionType: "SqlClient" ) );
    }

    [TestMethod]
    public void GetExceptionInsights_WithShortDescription_MatchesTheStartOfTheDescription()
    {
        AssertFilterFindsOnlyMatchingException(
            e => e.Description = "Unable to save the record.".PadRight( 300, '.' ),
            skill => skill.GetExceptionInsights( description: "Unable to save" ) );
    }

    [TestMethod]
    public void GetExceptionInsights_WithDescription_CountsEveryOccurrenceOfEachMatchingError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddException( rockContext, 1, e => e.Description = "Unable to save the record.".PadRight( 300, '.' ) );
        AddException( rockContext, 2, e => e.Description = "Unable to save the record.".PadRight( 300, '.' ) );
        AddException( rockContext, 3, e => e.Description = "Unable to save the file.".PadRight( 300, '.' ) );
        AddException( rockContext, 4 );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( skill.GetExceptionInsights( description: "Unable to save" ) );

        Assert.AreEqual( 3, insights.TotalCount );
        Assert.AreEqual( 2, insights.UniqueExceptionCount );
    }

    [TestMethod]
    public void GetExceptionInsights_WithDescriptionLongerThanGroupingPrefix_MatchesTheWholeText()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var sharedPrefix = new string( 'x', 255 );

        // One error, because the descriptions only differ after the 255
        // characters that errors are grouped by.
        var match = AddException( rockContext, 1, e => e.Description = sharedPrefix + " for person 1" );
        AddException( rockContext, 2, e => e.Description = sharedPrefix + " for person 2" );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( skill.GetExceptionInsights( description: sharedPrefix + " for person 1" ) );

        Assert.AreEqual( 1, insights.TotalCount );
        Assert.AreEqual( match.Id, insights.TopExceptions.Single().SampleException.Id );
    }

    [TestMethod]
    public void GetExceptionInsights_WithDescriptionMatchingManyErrors_CountsThemAll()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // More errors than the description filter lists by their group hash.
        for ( var id = 1; id <= 501; id++ )
        {
            var errorNumber = id;
            AddException( rockContext, id, e => e.Description = $"Unable to save record {errorNumber}.".PadRight( 300, '.' ) );
        }

        AddException( rockContext, 502 );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( skill.GetExceptionInsights( description: "Unable to save" ) );

        Assert.AreEqual( 501, insights.TotalCount );
        Assert.AreEqual( 501, insights.UniqueExceptionCount );
    }

    [TestMethod]
    public void GetExceptionInsights_WithTextFromMiddleOfDescription_ReturnsNoData()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddException( rockContext, 1, e => e.Description = "Unable to save the record." );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.GetExceptionInsights( description: "the record" );

        Assert.AreEqual( ToolStatus.NoData, result.GetStatus() );
    }

    [TestMethod]
    public void GetExceptionInsights_WithSite_CountsOnlyThatSite()
    {
        AssertFilterFindsOnlyMatchingException(
            e => e.SiteId = 1,
            skill => skill.GetExceptionInsights( siteIdKey: IdHasher.Instance.GetHash( 1 ) ) );
    }

    [TestMethod]
    public void GetExceptionInsights_WithPage_CountsOnlyThatPage()
    {
        AssertFilterFindsOnlyMatchingException(
            e => e.PageId = 1,
            skill => skill.GetExceptionInsights( pageIdKey: IdHasher.Instance.GetHash( 1 ) ) );
    }

    [TestMethod]
    public void GetExceptionInsights_WithUnknownSite_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddException( rockContext, 1 );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.GetExceptionInsights( siteIdKey: IdHasher.Instance.GetHash( 999 ) );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsNull( result.GetContent() );
    }

    [TestMethod]
    public void GetExceptionInsights_WithStartAfterEnd_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.GetExceptionInsights(
            startDateTime: RockDateTime.Now,
            endDateTime: RockDateTime.Now.AddDays( -1 ) );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
    }

    [TestMethod]
    public void GetExceptionInsights_WithRangeExceedingMaximum_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.GetExceptionInsights(
            startDateTime: RockDateTime.Now.AddDays( -31 ),
            endDateTime: RockDateTime.Now );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
    }

    /// <summary>
    /// Checks that a filter finds the one exception it should and leaves out a
    /// default exception.
    /// </summary>
    /// <param name="configureMatch">Makes the exception match the filter.</param>
    /// <param name="getInsights">Calls the tool with the filter.</param>
    private static void AssertFilterFindsOnlyMatchingException( Action<ExceptionLog> configureMatch, Func<Rock.AI.Agent.Skills.CoreAdministrationSkill, AgentToolResult> getInsights )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddSite( rockContext, 1 );
        AddPage( rockContext, 1 );
        AddException( rockContext, 1 );
        var match = AddException( rockContext, 2, configureMatch );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var insights = GetSuccessContent<ExceptionInsightsResult>( getInsights( skill ) );

        Assert.AreEqual( 1, insights.TotalCount );
        Assert.AreEqual( match.Id, insights.TopExceptions.Single().SampleException.Id );
    }

    #endregion

    #region Exception Test Data

    /// <summary>
    /// The group hash given to each kind of error. SQL Server computes the hash and
    /// compares it by value, but the mock does neither, so the exceptions of one
    /// group must share one array.
    /// </summary>
    private static readonly ConcurrentDictionary<string, byte[]> _exceptionGroupHashes = new ConcurrentDictionary<string, byte[]>();

    /// <summary>
    /// Adds an outermost exception from yesterday.
    /// </summary>
    /// <remarks>
    /// The default description is longer than 255 characters because the tool cuts
    /// descriptions with a SUBSTRING. SQL allows that on shorter text but the mock
    /// throws.
    /// </remarks>
    /// <param name="rockContext">The mocked context to add the exception to.</param>
    /// <param name="id">The identifier of the exception.</param>
    /// <param name="configure">Changes the exception before it is added.</param>
    /// <returns>The exception that was added.</returns>
    private static ExceptionLog AddException( RockContext rockContext, int id, Action<ExceptionLog> configure = null )
    {
        var exceptionLog = new ExceptionLog
        {
            Id = id,
            Guid = Guid.NewGuid(),
            ExceptionType = "System.InvalidOperationException",
            Description = "Something went wrong.".PadRight( 300, '.' ),
            CreatedDateTime = RockDateTime.Now.AddDays( -1 ),

            // ListExceptionInstances reads the names through these, and the mock
            // does not tolerate a missing one the way SQL does.
            Site = new Site(),
            Page = new Page()
        };

        configure?.Invoke( exceptionLog );

        var prefixLength = Math.Min( exceptionLog.Description.Length, ExceptionLogService.DescriptionGroupingPrefixLength );
        var groupKey = $"{exceptionLog.ExceptionType}|{exceptionLog.Description.Substring( 0, prefixLength )}";

        // The setter is private because the column is computed by SQL Server.
        typeof( ExceptionLog )
            .GetProperty( nameof( ExceptionLog.ExceptionGroupHash ) )
            .SetValue( exceptionLog, _exceptionGroupHashes.GetOrAdd( groupKey, _ => new byte[32] ) );

        rockContext.Set<ExceptionLog>().Add( exceptionLog );

        return exceptionLog;
    }

    /// <summary>
    /// Sets the person who was signed in when an exception was logged.
    /// </summary>
    private static void SetPerson( ExceptionLog exceptionLog, int personId, int personAliasId )
    {
        exceptionLog.CreatedByPersonAliasId = personAliasId;
        exceptionLog.CreatedByPersonAlias = new PersonAlias { Id = personAliasId, PersonId = personId };
    }

    /// <summary>
    /// Adds a site named "Site {id}".
    /// </summary>
    private static void AddSite( RockContext rockContext, int id )
    {
        rockContext.Set<Site>().Add( new Site
        {
            Id = id,
            Guid = Guid.NewGuid(),
            Name = $"Site {id}",
            // A domain keeps SiteCache building from throwing on an empty root.
            SiteDomains = new List<SiteDomain>
            {
                new SiteDomain { Domain = "rock.example", Order = 0 }
            }
        } );
    }

    /// <summary>
    /// Adds a page named "Page {id}".
    /// </summary>
    private static void AddPage( RockContext rockContext, int id )
    {
        rockContext.Set<Page>().Add( new Page
        {
            Id = id,
            Guid = Guid.NewGuid(),
            InternalName = $"Page {id}",
            LayoutId = 1
        } );
    }

    #endregion
}
