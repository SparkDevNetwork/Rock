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
    #region GetEventItem

    [TestMethod]
    public void GetEventItem_WithOccurrences_ReturnsFullDetails()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var audience = SeedAudiences( rockContext, "Adults" ).Single();
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        eventItem.Description = "<p>Details</p>";
        eventItem.DetailsUrl = "https://rock.example/kickoff";
        eventItem.IsApproved = true;
        eventItem.EventItemAudiences.Add( new EventItemAudience { EventItemId = 10, DefinedValueId = audience.Id } );

        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );
        occurrence.NextStartDateTime = new DateTime( 2026, 9, 12, 18, 0, 0 );
        occurrence.Note = "Bring a friend.";

        var result = CreateSkill( scope.App, rockContext, null, calendar ).GetEventItem( Key( eventItem ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );

        var content = ( EventItemResult ) result.GetContent();

        Assert.AreEqual( eventItem.Guid, content.Guid );
        Assert.AreEqual( "<p>Details</p>", content.Description );
        Assert.AreEqual( "https://rock.example/kickoff", content.DetailsUrl );
        Assert.IsTrue( content.IsActive.Value );
        Assert.IsTrue( content.IsApproved.Value );
        Assert.AreEqual( "Public", content.Calendars.Single().Name );
        Assert.AreEqual( "Adults", content.Audiences.Single().Name );
        Assert.IsNull( content.OtherCalendarCount );

        var occurrenceResult = content.Occurrences.Single();

        Assert.AreEqual( Key( occurrence ), occurrenceResult.IdKey );
        Assert.AreEqual( new DateTime( 2026, 9, 12, 18, 0, 0 ), occurrenceResult.NextStartDateTime );
        Assert.AreEqual( new DateTime( 2026, 9, 12 ), occurrenceResult.ScheduleStartDate );
        Assert.AreEqual( "Bring a friend.", occurrenceResult.Note );
        StringAssert.Contains( occurrenceResult.ScheduleDescription, "September 12, 2026 at 6:00 PM" );
    }

    [TestMethod]
    public void GetEventItem_OnUnavailableCalendars_OnlyReportsHowMany()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedCalendar( rockContext, 2, "Not Configured", Authorization.VIEW );
        var notViewable = SeedCalendar( rockContext, 3, "Not Viewable" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", publicCalendar, notConfigured, notViewable );

        var result = CreateSkill( scope.App, rockContext, null, publicCalendar, notViewable ).GetEventItem( Key( eventItem ) );

        var content = ( EventItemResult ) result.GetContent();

        Assert.AreEqual( "Public", content.Calendars.Single().Name );
        Assert.AreEqual( 2, content.OtherCalendarCount );
        AssertTextNotPresent( result, "Not Configured", "Not Viewable" );
    }

    [TestMethod]
    public void GetEventItem_WithItemThatIsNotAvailable_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedCalendar( rockContext, 2, "Not Configured", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Hidden Event", notConfigured );
        var skill = CreateSkill( scope.App, rockContext, null, publicCalendar );

        foreach ( var badValue in new[] { "bad-key", Key( eventItem ) } )
        {
            AssertReferenceError( skill.GetEventItem( badValue ), badValue, "ListEventItems" );
        }
    }

    [TestMethod]
    public void GetEventItem_WithTooManyOccurrences_RefusesUntilNarrowed()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Daily Devotion", calendar );
        var firstDate = new DateTime( 2026, 1, 1 );

        foreach ( var index in Enumerable.Range( 0, 101 ) )
        {
            var schedule = SeedOccurrence( rockContext, 200 + index, eventItem, GetCalendarContent() ).Schedule;
            schedule.EffectiveStartDate = firstDate.AddDays( index );
            schedule.EffectiveEndDate = firstDate.AddDays( index );
        }

        var skill = CreateSkill( scope.App, rockContext, null, calendar );

        var tooMany = skill.GetEventItem( Key( eventItem ) );
        var narrowed = skill.GetEventItem( Key( eventItem ), startDate: firstDate.AddDays( 5 ), endDate: firstDate.AddDays( 7 ) );

        AssertError( tooMany, "101" );
        AssertError( tooMany, "startDate" );
        CollectionAssert.AreEqual(
            new[] { firstDate.AddDays( 5 ), firstDate.AddDays( 6 ), firstDate.AddDays( 7 ) },
            ( ( EventItemResult ) narrowed.GetContent() ).Occurrences.Select( o => o.ScheduleStartDate.Value ).ToArray() );
    }

    [TestMethod]
    [DataRow( "startDate", "2026-09-12T00:00:00Z", DisplayName = "Start date ending in Z" )]
    [DataRow( "endDate", "2026-09-12T00:00:00-07:00", DisplayName = "End date with an offset" )]
    public void GetEventItem_RequestWithTimeZone_IsRefused( string parameterName, string value )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        var skill = CreateSkill( scope.App, rockContext, null, calendar );

        var arguments = new Dictionary<string, string>
        {
            ["eventItemIdKey"] = Key( eventItem ),
            [parameterName] = value
        };

        var withTimeZone = InvokeTool( skill, nameof( Rock.AI.Agent.Skills.EventCalendarSkill.GetEventItem ), arguments.ToJson() );

        arguments[parameterName] = "2026-09-12T00:00:00";

        var withoutTimeZone = InvokeTool( skill, nameof( Rock.AI.Agent.Skills.EventCalendarSkill.GetEventItem ), arguments.ToJson() );

        AssertError( withTimeZone, $"The {parameterName} value has a time zone" );
        Assert.AreEqual( ToolStatus.Success, withoutTimeZone.GetStatus(), string.Join( " ", withoutTimeZone.GetErrorMessages() ?? [] ) );
    }

    [TestMethod]
    public void GetEventItem_WithLocalTimes_HasNoTimeZoneOffset()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        eventItem.ApprovedOnDateTime = DateTime.SpecifyKind( new DateTime( 2026, 8, 1, 9, 30, 0 ), DateTimeKind.Local );

        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );
        occurrence.NextStartDateTime = DateTime.SpecifyKind( new DateTime( 2026, 9, 12, 18, 0, 0 ), DateTimeKind.Local );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).GetEventItem( Key( eventItem ) );

        var content = ( EventItemResult ) result.GetContent();

        Assert.AreEqual( new DateTime( 2026, 8, 1, 9, 30, 0 ), content.ApprovedOnDateTime );
        Assert.AreEqual( new DateTime( 2026, 9, 12, 18, 0, 0 ), content.Occurrences.Single().NextStartDateTime );
        AssertNoTimeZoneInResult( result );
    }

    #endregion

    #region Public Agents

    [TestMethod]
    [DataRow( false, true, DisplayName = "Not approved" )]
    [DataRow( true, false, DisplayName = "Inactive" )]
    public void GetEventItem_PublicAgentWithUnpublishedEvent_ShowsItOnlyToEditor( bool isApproved, bool isActive )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        var eventItem = SeedEventItem( rockContext, 10, "Draft Event", calendar );
        eventItem.IsApproved = isApproved;
        eventItem.IsActive = isActive;

        var viewerResult = CreateSkill( scope.App, rockContext, viewer, AudienceType.Public, calendar ).GetEventItem( Key( eventItem ) );
        var anonymousResult = CreateSkill( scope.App, rockContext, null, AudienceType.Public, calendar ).GetEventItem( Key( eventItem ) );
        var editorResult = CreateSkill( scope.App, rockContext, editor, AudienceType.Public, calendar ).GetEventItem( Key( eventItem ) );

        // A hidden event gets the same error as a key that is not valid.
        AssertReferenceError( viewerResult, Key( eventItem ), "ListEventItems" );
        AssertTextNotPresent( viewerResult, "Draft Event" );
        AssertReferenceError( anonymousResult, Key( eventItem ), "ListEventItems" );

        Assert.AreEqual( ToolStatus.Success, editorResult.GetStatus(), string.Join( " ", editorResult.GetErrorMessages() ?? [] ) );
        Assert.AreEqual( "Draft Event", ( ( EventItemResult ) editorResult.GetContent() ).Name );
    }

    [TestMethod]
    public void GetEventItem_PublicAgentWithPublishedEvent_ShowsItToViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        eventItem.IsApproved = true;

        var result = CreateSkill( scope.App, rockContext, viewer, AudienceType.Public, calendar ).GetEventItem( Key( eventItem ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
    }

    [TestMethod]
    [DataRow( false, true, DisplayName = "Not approved" )]
    [DataRow( true, false, DisplayName = "Inactive" )]
    public void GetEventItem_InternalAgentWithUnpublishedEvent_ShowsItToViewOnlyPerson( bool isApproved, bool isActive )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        var eventItem = SeedEventItem( rockContext, 10, "Draft Event", calendar );
        eventItem.IsApproved = isApproved;
        eventItem.IsActive = isActive;

        var result = CreateSkill( scope.App, rockContext, viewer, AudienceType.Internal, calendar ).GetEventItem( Key( eventItem ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? [] ) );
        Assert.AreEqual( "Draft Event", ( ( EventItemResult ) result.GetContent() ).Name );
    }

    #endregion
}
