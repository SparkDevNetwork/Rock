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

using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.EventCalendarSkill;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility;

namespace Rock.AI.Agent.Tests.Skills.EventCalendarSkill;

/// <summary>
/// Mocked-database unit tests for the GetEventItemOccurrence and
/// ListEventItemOccurrences tools of
/// <see cref="Rock.AI.Agent.Skills.EventCalendarSkill"/>. They check that the
/// tools only name and accept the configured calendars, and that agents that
/// are not internal hide unpublished events from people who cannot edit them.
/// </summary>
[TestClass]
public class EventCalendarSkillOccurrenceTests
{
    #region Values

    private static readonly DateTime OccurrenceStartDateTime = new DateTime( 2026, 9, 12, 18, 0, 0 );

    #endregion

    #region GetEventItemOccurrence

    [TestMethod]
    public void GetEventItemOccurrence_OnUnavailableCalendars_NamesOnlyConfiguredCalendars()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedCalendar( rockContext, 2, "Not Configured", Authorization.VIEW );
        var notViewable = SeedCalendar( rockContext, 3, "Not Viewable" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", publicCalendar, notConfigured, notViewable );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem );

        var skill = CreateSkill( scope.App, rockContext, null, AudienceType.Internal, publicCalendar, notViewable );
        var result = skill.GetEventItemOccurrence( Key( occurrence ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );

        var content = ( EventItemOccurrenceResult ) result.GetContent();

        Assert.AreEqual( "Public", content.EventItem.Calendars.Single().Name );
        Assert.AreEqual( 2, content.EventItem.OtherCalendarCount );
        AssertTextNotPresent( result, "Not Configured", "Not Viewable" );
    }

    [TestMethod]
    public void GetEventItemOccurrence_OnConfiguredCalendarsOnly_HasNoOtherCalendarCount()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", publicCalendar );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem );

        var result = CreateSkill( scope.App, rockContext, null, AudienceType.Internal, publicCalendar ).GetEventItemOccurrence( Key( occurrence ) );

        var content = ( EventItemOccurrenceResult ) result.GetContent();

        Assert.AreEqual( "Public", content.EventItem.Calendars.Single().Name );
        Assert.IsNull( content.EventItem.OtherCalendarCount );
    }

    [TestMethod]
    public void GetEventItemOccurrence_OnCalendarThatIsNotConfigured_ReturnsNotAvailableError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedCalendar( rockContext, 2, "Not Configured", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Hidden Event", notConfigured );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem );

        var result = CreateSkill( scope.App, rockContext, null, AudienceType.Internal, publicCalendar ).GetEventItemOccurrence( Key( occurrence ) );

        AssertError( result, "That event item occurrence is not available." );
        AssertTextNotPresent( result, "Hidden Event", "Not Configured" );
    }

    [TestMethod]
    public void GetEventItemOccurrence_PublicAgentWithUnapprovedEvent_HidesItFromViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        var eventItem = SeedEventItem( rockContext, 10, "Draft Event", calendar );
        eventItem.IsApproved = false;
        var occurrence = SeedOccurrence( rockContext, 20, eventItem );

        var viewerResult = CreateSkill( scope.App, rockContext, viewer, AudienceType.Public, calendar ).GetEventItemOccurrence( Key( occurrence ) );
        var editorResult = CreateSkill( scope.App, rockContext, editor, AudienceType.Public, calendar ).GetEventItemOccurrence( Key( occurrence ) );

        AssertError( viewerResult, "That event item occurrence is not available." );
        AssertTextNotPresent( viewerResult, "Draft Event" );

        Assert.AreEqual( ToolStatus.Success, editorResult.GetStatus(), string.Join( " ", editorResult.GetErrorMessages() ?? [] ) );
        Assert.AreEqual( "Draft Event", ( ( EventItemOccurrenceResult ) editorResult.GetContent() ).EventItem.Name );
    }

    [TestMethod]
    public void GetEventItemOccurrence_PublicAgentWithInactiveEvent_HidesItFromViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        var eventItem = SeedEventItem( rockContext, 10, "Retired Event", calendar );
        eventItem.IsActive = false;
        var occurrence = SeedOccurrence( rockContext, 20, eventItem );

        var viewerResult = CreateSkill( scope.App, rockContext, viewer, AudienceType.Public, calendar ).GetEventItemOccurrence( Key( occurrence ) );
        var editorResult = CreateSkill( scope.App, rockContext, editor, AudienceType.Public, calendar ).GetEventItemOccurrence( Key( occurrence ) );

        AssertError( viewerResult, "That event item occurrence is not available." );
        Assert.AreEqual( ToolStatus.Success, editorResult.GetStatus(), string.Join( " ", editorResult.GetErrorMessages() ?? [] ) );
    }

    [TestMethod]
    public void GetEventItemOccurrence_InternalAgentWithUnapprovedEvent_ShowsItToViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        var eventItem = SeedEventItem( rockContext, 10, "Draft Event", calendar );
        eventItem.IsApproved = false;
        var occurrence = SeedOccurrence( rockContext, 20, eventItem );

        var result = CreateSkill( scope.App, rockContext, viewer, AudienceType.Internal, calendar ).GetEventItemOccurrence( Key( occurrence ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.AreEqual( "Draft Event", ( ( EventItemOccurrenceResult ) result.GetContent() ).EventItem.Name );
    }

    #endregion

    #region ListEventItemOccurrences

    [TestMethod]
    public void ListEventItemOccurrences_WithCalendarOutsideConfiguredList_ReturnsSameErrorAsBadKey()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedCalendar( rockContext, 2, "Not Configured", Authorization.VIEW );
        var notViewable = SeedCalendar( rockContext, 3, "Not Viewable" );
        SeedOccurrence( rockContext, 20, SeedEventItem( rockContext, 10, "Hidden Event", notConfigured, notViewable ) );

        var skill = CreateSkill( scope.App, rockContext, null, AudienceType.Internal, publicCalendar, notViewable );

        var badKeyResult = skill.ListEventItemOccurrences( eventCalendarIdKey: "bad-key", startDate: OccurrenceStartDateTime.Date );
        var notConfiguredResult = skill.ListEventItemOccurrences( eventCalendarIdKey: Key( notConfigured ), startDate: OccurrenceStartDateTime.Date );
        var notViewableResult = skill.ListEventItemOccurrences( eventCalendarIdKey: Key( notViewable ), startDate: OccurrenceStartDateTime.Date );

        AssertError( badKeyResult, "The value of eventCalendarIdKey is not valid." );
        CollectionAssert.AreEqual( badKeyResult.GetErrorMessages().ToList(), notConfiguredResult.GetErrorMessages().ToList() );
        CollectionAssert.AreEqual( badKeyResult.GetErrorMessages().ToList(), notViewableResult.GetErrorMessages().ToList() );
        AssertTextNotPresent( notConfiguredResult, "Hidden Event", "Not Configured" );
        AssertTextNotPresent( notViewableResult, "Hidden Event", "Not Viewable" );
    }

    [TestMethod]
    public void ListEventItemOccurrences_WithConfiguredCalendarKey_ListsItsOccurrences()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var firstCalendar = SeedCalendar( rockContext, 1, "First", Authorization.VIEW );
        var secondCalendar = SeedCalendar( rockContext, 2, "Second", Authorization.VIEW );
        SeedOccurrence( rockContext, 20, SeedEventItem( rockContext, 10, "First Event", firstCalendar ) );
        SeedOccurrence( rockContext, 21, SeedEventItem( rockContext, 11, "Second Event", secondCalendar ) );

        var skill = CreateSkill( scope.App, rockContext, null, AudienceType.Internal, firstCalendar, secondCalendar );
        var result = skill.ListEventItemOccurrences( eventCalendarIdKey: Key( secondCalendar ), startDate: OccurrenceStartDateTime.Date );

        Assert.AreEqual( "Second Event", GetListedOccurrences( result ).Single().EventItem.Name );
    }

    [TestMethod]
    public void ListEventItemOccurrences_PublicAgentWithUnapprovedEvent_ListsItOnlyForEditor()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        SeedOccurrence( rockContext, 20, SeedEventItem( rockContext, 10, "Published Event", calendar ) );
        var draftEvent = SeedEventItem( rockContext, 11, "Draft Event", calendar );
        draftEvent.IsApproved = false;
        SeedOccurrence( rockContext, 21, draftEvent );

        var viewerResult = CreateSkill( scope.App, rockContext, viewer, AudienceType.Public, calendar )
            .ListEventItemOccurrences( startDate: OccurrenceStartDateTime.Date );
        var editorResult = CreateSkill( scope.App, rockContext, editor, AudienceType.Public, calendar )
            .ListEventItemOccurrences( startDate: OccurrenceStartDateTime.Date );

        CollectionAssert.AreEquivalent( new[] { "Published Event" }, GetListedOccurrences( viewerResult ).Select( o => o.EventItem.Name ).ToList() );
        CollectionAssert.AreEquivalent( new[] { "Published Event", "Draft Event" }, GetListedOccurrences( editorResult ).Select( o => o.EventItem.Name ).ToList() );
    }

    [TestMethod]
    public void ListEventItemOccurrences_InternalAgentWithUnapprovedEvent_ListsItForViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        SeedOccurrence( rockContext, 20, SeedEventItem( rockContext, 10, "Published Event", calendar ) );
        var draftEvent = SeedEventItem( rockContext, 11, "Draft Event", calendar );
        draftEvent.IsApproved = false;
        SeedOccurrence( rockContext, 21, draftEvent );

        var result = CreateSkill( scope.App, rockContext, viewer, AudienceType.Internal, calendar )
            .ListEventItemOccurrences( startDate: OccurrenceStartDateTime.Date );

        CollectionAssert.AreEquivalent( new[] { "Published Event", "Draft Event" }, GetListedOccurrences( result ).Select( o => o.EventItem.Name ).ToList() );
    }

    #endregion

    #region Support

    /// <summary>
    /// Creates the skill with the specified calendars selected in its
    /// Calendars setting.
    /// </summary>
    private static Rock.AI.Agent.Skills.EventCalendarSkill CreateSkill( IServiceProvider serviceProvider, RockContext rockContext, Rock.Model.Person currentPerson, AudienceType audienceType, params EventCalendar[] configuredCalendars )
    {
        var configurationValues = new Dictionary<string, string>
        {
            ["Calendars"] = configuredCalendars.Select( c => c.Guid.ToString() ).ToList().AsDelimited( "," )
        };

        var requestContext = new TestAgentRequestContext( rockContext, currentPerson, audienceType: audienceType );

        return AgentSkillTestFactory.CreateSkill<Rock.AI.Agent.Skills.EventCalendarSkill>( serviceProvider, configurationValues, requestContext );
    }

    /// <summary>
    /// Seeds a calendar and allows everybody to do the specified actions on it.
    /// A calendar denies every action that has no rule.
    /// </summary>
    private static EventCalendar SeedCalendar( RockContext rockContext, int id, string name, params string[] allowedActions )
    {
        var calendar = new EventCalendar
        {
            Id = id,
            Guid = Guid.NewGuid(),
            Name = name,
            IsActive = true
        };

        rockContext.Set<EventCalendar>().Add( calendar );

        foreach ( var action in allowedActions )
        {
            MockAuthorizationHelper.AllowAllUsers<EventCalendar>( rockContext, action, id );
        }

        return calendar;
    }

    /// <summary>
    /// Seeds a calendar that everybody can view and only the editor can edit.
    /// </summary>
    private static EventCalendar SeedCalendarWithEditor( RockContext rockContext, int id, string name, Rock.Model.Person editor )
    {
        var calendar = SeedCalendar( rockContext, id, name, Authorization.VIEW );

        var editRule = MockAuthorizationHelper.AddRule<EventCalendar>( rockContext, Authorization.EDIT, "A", id, SpecialRole.None, personAliasId: editor.PrimaryAliasId );

        // Authorization reads the person from the rule's alias, and the mocked
        // context performs no navigation-property fixup.
        editRule.PersonAlias = editor.Aliases.First();

        return calendar;
    }

    /// <summary>
    /// Seeds an active and approved event item that is on the specified
    /// calendars. The mocked context performs no navigation-property fixup, so
    /// they are wired by hand.
    /// </summary>
    private static EventItem SeedEventItem( RockContext rockContext, int id, string name, params EventCalendar[] calendars )
    {
        var eventItem = new EventItem
        {
            Id = id,
            Guid = Guid.NewGuid(),
            Name = name,
            IsActive = true,
            IsApproved = true
        };

        rockContext.Set<EventItem>().Add( eventItem );

        foreach ( var calendar in calendars )
        {
            var eventCalendarItem = new EventCalendarItem
            {
                Id = ( id * 100 ) + calendar.Id,
                Guid = Guid.NewGuid(),
                EventItemId = id,
                EventItem = eventItem,
                EventCalendarId = calendar.Id,
                EventCalendar = calendar
            };

            rockContext.Set<EventCalendarItem>().Add( eventCalendarItem );
            eventItem.EventCalendarItems.Add( eventCalendarItem );
        }

        return eventItem;
    }

    /// <summary>
    /// Seeds an occurrence of the event item that starts at
    /// <see cref="OccurrenceStartDateTime"/>.
    /// </summary>
    private static EventItemOccurrence SeedOccurrence( RockContext rockContext, int id, EventItem eventItem )
    {
        var schedule = new Schedule
        {
            Id = id + 1000,
            Guid = Guid.NewGuid(),
            Description = "Saturday evening"
        };

        schedule.ScheduleDates.Add( new ScheduleDate
        {
            ScheduleId = schedule.Id,
            Schedule = schedule,
            StartDateTime = OccurrenceStartDateTime,
            EndDateTime = OccurrenceStartDateTime.AddHours( 2 )
        } );

        rockContext.Set<Schedule>().Add( schedule );

        var occurrence = new EventItemOccurrence
        {
            Id = id,
            Guid = Guid.NewGuid(),
            EventItemId = eventItem.Id,
            EventItem = eventItem,
            ScheduleId = schedule.Id,
            Schedule = schedule,
            NextStartDateTime = OccurrenceStartDateTime
        };

        rockContext.Set<EventItemOccurrence>().Add( occurrence );
        eventItem.EventItemOccurrences.Add( occurrence );

        return occurrence;
    }

    private static string Key( IEntity entity )
    {
        return IdHasher.Instance.GetHash( entity.Id );
    }

    private static List<EventItemOccurrenceResult> GetListedOccurrences( AgentToolResult result )
    {
        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? [] ) );

        return ( ( PaginatedResult<EventItemOccurrenceResult> ) result.GetContent() ).Items.ToList();
    }

    /// <summary>
    /// Asserts that none of the text the agent receives has the values in it.
    /// </summary>
    private static void AssertTextNotPresent( AgentToolResult result, params string[] values )
    {
        var text = new { Content = result.GetContent(), Errors = result.GetErrorMessages(), Instructions = result.GetInstructions() }.ToJson();

        foreach ( var value in values )
        {
            Assert.IsFalse( text.Contains( value ), $"The result must not contain '{value}'." );
        }
    }

    private static void AssertError( AgentToolResult result, string expectedText )
    {
        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( expectedText ) ), $"Expected '{expectedText}' but got: {string.Join( " ", result.GetErrorMessages() )}" );
    }

    #endregion
}
