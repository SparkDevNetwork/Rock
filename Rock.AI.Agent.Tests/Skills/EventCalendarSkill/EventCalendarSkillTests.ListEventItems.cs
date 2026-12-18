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
using Rock.AI.Agent.Classes.Skills.EventCalendarSkill;
using Rock.Configuration;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.EventCalendarSkill;

public partial class EventCalendarSkillTests
{
    #region ListEventItems

    [TestMethod]
    public void ListEventItems_WithNoUpcomingDates_FindsItem()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var kickoff = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        SeedEventItem( rockContext, 11, "Easter", calendar );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).ListEventItems( partialName: "Kickoff" );

        var item = GetListedItems( result ).Single();

        Assert.AreEqual( Key( kickoff ), item.IdKey );
        Assert.AreEqual( kickoff.Guid, item.Guid );
        Assert.AreEqual( "Public", item.Calendars.Single().Name );
    }

    [TestMethod]
    public void ListEventItems_WithInactiveItem_FindsItOnlyWhenRequested()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        SeedEventItem( rockContext, 10, "Fall Kickoff", calendar ).IsActive = false;

        var skill = CreateSkill( scope.App, rockContext, null, calendar );

        var activeResult = skill.ListEventItems( partialName: "Kickoff" );
        var allResult = skill.ListEventItems( partialName: "Kickoff", includeInactive: true );

        Assert.AreEqual( ToolStatus.NoData, activeResult.GetStatus() );
        Assert.IsTrue( activeResult.GetInstructions().Any( i => i.Contains( "'Kickoff'" ) ), "A miss must say what was searched for." );
        Assert.IsTrue( activeResult.GetInstructions().Any( i => i.Contains( "includeInactive" ) ) );
        Assert.IsFalse( GetListedItems( allResult ).Single().IsActive.Value );
    }

    [TestMethod]
    public void ListEventItems_WithUnavailableCalendars_HidesTheirItemsAndNames()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedCalendar( rockContext, 2, "Not Configured", Authorization.VIEW );
        var notViewable = SeedCalendar( rockContext, 3, "Not Viewable" );
        SeedEventItem( rockContext, 10, "Event A", publicCalendar, notConfigured, notViewable );
        SeedEventItem( rockContext, 11, "Event B", notConfigured );
        SeedEventItem( rockContext, 12, "Event C", notViewable );

        var result = CreateSkill( scope.App, rockContext, null, publicCalendar, notViewable ).ListEventItems( partialName: "Event" );

        var item = GetListedItems( result ).Single();

        Assert.AreEqual( "Event A", item.Name );
        Assert.AreEqual( "Public", item.Calendars.Single().Name );
    }

    [TestMethod]
    public void ListEventItems_WithCalendar_ReturnsOnlyItsItems()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var internalCalendar = SeedCalendar( rockContext, 2, "Internal", Authorization.VIEW );
        SeedEventItem( rockContext, 10, "Public Event", publicCalendar );
        SeedEventItem( rockContext, 11, "Internal Event", internalCalendar );

        var result = CreateSkill( scope.App, rockContext, null, publicCalendar, internalCalendar ).ListEventItems( eventCalendarIdKey: Key( internalCalendar ) );

        Assert.AreEqual( "Internal Event", GetListedItems( result ).Single().Name );
    }

    [TestMethod]
    public void ListEventItems_WithCalendarThatIsNotAvailable_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedCalendar( rockContext, 2, "Not Configured", Authorization.VIEW );
        var notViewable = SeedCalendar( rockContext, 3, "Not Viewable" );
        var skill = CreateSkill( scope.App, rockContext, null, publicCalendar, notViewable );

        foreach ( var badValue in new[] { "bad-key", Key( notConfigured ), Key( notViewable ) } )
        {
            AssertReferenceError( skill.ListEventItems( eventCalendarIdKey: badValue ), badValue, "LookupEventCalendars" );
        }
    }

    [TestMethod]
    public void ListEventItems_PublicAgentWithUnpublishedEvents_HidesThemFromViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        SeedEventItem( rockContext, 10, "Event Published", calendar ).IsApproved = true;
        SeedEventItem( rockContext, 11, "Event Draft", calendar );

        var retired = SeedEventItem( rockContext, 12, "Event Retired", calendar );
        retired.IsApproved = true;
        retired.IsActive = false;

        var viewerSkill = CreateSkill( scope.App, rockContext, viewer, AudienceType.Public, calendar );
        var editorSkill = CreateSkill( scope.App, rockContext, editor, AudienceType.Public, calendar );

        var viewerResult = viewerSkill.ListEventItems( partialName: "Event", includeInactive: true );
        var anonymousResult = CreateSkill( scope.App, rockContext, null, AudienceType.Public, calendar ).ListEventItems( partialName: "Event", includeInactive: true );
        var editorResult = editorSkill.ListEventItems( partialName: "Event", includeInactive: true );

        CollectionAssert.AreEqual( new[] { "Event Published" }, GetListedItems( viewerResult ).Select( i => i.Name ).ToList() );
        AssertTextNotPresent( viewerResult, "Event Draft", "Event Retired" );
        CollectionAssert.AreEqual( new[] { "Event Published" }, GetListedItems( anonymousResult ).Select( i => i.Name ).ToList() );
        CollectionAssert.AreEqual( new[] { "Event Draft", "Event Published", "Event Retired" }, GetListedItems( editorResult ).Select( i => i.Name ).ToList() );
    }

    [TestMethod]
    public void ListEventItems_InternalAgentWithUnpublishedEvents_ShowsThemToViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        SeedEventItem( rockContext, 10, "Event Published", calendar ).IsApproved = true;
        SeedEventItem( rockContext, 11, "Event Draft", calendar );
        SeedEventItem( rockContext, 12, "Event Retired", calendar ).IsActive = false;

        var skill = CreateSkill( scope.App, rockContext, viewer, AudienceType.Internal, calendar );

        var activeResult = skill.ListEventItems( partialName: "Event" );
        var allResult = skill.ListEventItems( partialName: "Event", includeInactive: true );

        CollectionAssert.AreEqual( new[] { "Event Draft", "Event Published" }, GetListedItems( activeResult ).Select( i => i.Name ).ToList() );
        CollectionAssert.AreEqual( new[] { "Event Draft", "Event Published", "Event Retired" }, GetListedItems( allResult ).Select( i => i.Name ).ToList() );
    }

    private static List<EventItemResult> GetListedItems( AgentToolResult result )
    {
        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );

        return ( ( PaginatedResult<EventItemResult> ) result.GetContent() ).Items.ToList();
    }

    #endregion
}
