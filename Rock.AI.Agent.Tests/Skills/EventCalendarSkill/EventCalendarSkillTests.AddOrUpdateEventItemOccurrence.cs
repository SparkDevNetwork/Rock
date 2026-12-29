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
using Rock.Tasks;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Tests.Skills.EventCalendarSkill;

public partial class EventCalendarSkillTests
{
    #region Fields

    /// <summary>
    /// Saturday, September 12, 2026 at 6 PM.
    /// </summary>
    private static readonly DateTime _start = new DateTime( 2026, 9, 12, 18, 0, 0 );

    #endregion

    #region AddOrUpdateEventItemOccurrence

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_NewOccurrence_SavesAllValues()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var now = new DateTime( 2026, 8, 1, 9, 30, 0 );
        scope.SetCurrentDateTime( now );

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        var campus = SeedCampus( rockContext, 3, "Main" );
        var contact = MockData.CreatePerson( rockContext, "Ted", "Decker" );
        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.VIEW );
        SeedPhoneFormat( rockContext );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItemOccurrence(
            eventItemIdKey: Key( eventItem ),
            campusIdKey: Set( Key( campus ) ),
            location: Set( "Gym" ),
            startDateTime: _start,
            endDateTime: _start.AddHours( 2 ),
            contactPersonIdKey: Set( Key( contact ) ),
            contactPhone: Set( "623.555.1234" ),
            contactEmail: Set( "ted@rock.example" ),
            note: Set( "Bring a friend." ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );

        var occurrence = rockContext.Set<EventItemOccurrence>().Single();

        Assert.AreEqual( eventItem.Id, occurrence.EventItemId );
        Assert.AreEqual( campus.Id, occurrence.CampusId );
        Assert.AreEqual( "Gym", occurrence.Location );
        Assert.AreEqual( contact.PrimaryAliasId, occurrence.ContactPersonAliasId );
        Assert.AreEqual( "(623) 555-1234", occurrence.ContactPhone );
        Assert.AreEqual( "ted@rock.example", occurrence.ContactEmail );
        Assert.AreEqual( "Bring a friend.", occurrence.Note );
        Assert.AreEqual( now, occurrence.ModifiedDateTime );
        Assert.AreEqual( rockContext.Set<Schedule>().Single().Id, occurrence.ScheduleId );
        Assert.AreEqual( "Main", ( ( EventItemOccurrenceResult ) result.GetContent() ).Campus.Name );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "not approved" ) ) );
        Assert.IsTrue( scope.PublishedBusMessages.OfType<ProcessContentCollectionDocument.Message>().Any( m => m.EntityId == eventItem.Id ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithoutEdit_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var viewOnly = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedEditableCalendar( rockContext, 2, "Not Configured" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", viewOnly, notConfigured );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );
        var skill = CreateSkill( scope.App, rockContext, null, viewOnly );

        var addResult = skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start );
        var updateResult = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), location: Set( "Gym" ) );

        AssertError( addResult, "not authorized" );
        AssertError( updateResult, "not authorized" );
        Assert.AreEqual( 1, rockContext.Set<EventItemOccurrence>().Count() );
        Assert.IsNull( occurrence.Location );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithBadReference_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var notConfigured = SeedEditableCalendar( rockContext, 2, "Not Configured" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        var hiddenEventItem = SeedEventItem( rockContext, 11, "Hidden", notConfigured );
        var hiddenOccurrence = SeedOccurrence( rockContext, 21, hiddenEventItem, GetCalendarContent() );
        var skill = CreateSkill( scope.App, rockContext, null, calendar );

        AssertReferenceError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: "bad-key", startDateTime: _start ), "bad-key", "ListEventItems" );
        AssertReferenceError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( hiddenEventItem ), startDateTime: _start ), Key( hiddenEventItem ), "ListEventItems" );
        AssertReferenceError( skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: "bad-key" ), "bad-key", "GetEventItem" );
        AssertReferenceError( skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( hiddenOccurrence ), location: Set( "Gym" ) ), Key( hiddenOccurrence ), "GetEventItem" );
        AssertReferenceError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, campusIdKey: Set( "bad-key" ) ), "bad-key", "LookupCampuses" );
        AssertReferenceError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, contactPersonIdKey: Set( "bad-key" ) ), "bad-key", "SearchPerson" );

        Assert.AreEqual( 1, rockContext.Set<EventItemOccurrence>().Count() );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithBadText_ReturnsReason()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, location: Set( new string( 'a', 201 ) ) ), "200" );
        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, contactPhone: Set( "call me" ) ), "'call me'" );
        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, contactEmail: Set( "not an email" ) ), "mail" );

        Assert.IsFalse( rockContext.Set<EventItemOccurrence>().Any() );
        Assert.IsFalse( rockContext.Set<Schedule>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_MoveToAnotherEventItem_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        var otherEventItem = SeedEventItem( rockContext, 11, "Easter", calendar );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), eventItemIdKey: Key( otherEventItem ) );

        AssertError( result, "cannot be moved" );
        Assert.AreEqual( eventItem.Id, occurrence.EventItemId );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_ClearValues_RemovesThem()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );
        occurrence.CampusId = 3;
        occurrence.ContactPersonAliasId = 4;
        occurrence.ContactPhone = "(623) 555-1234";
        occurrence.Location = "Gym";

        var result = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), campusIdKey: Clear(), contactPersonIdKey: Clear(), contactPhone: Clear(), location: Clear() );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.IsNull( occurrence.CampusId );
        Assert.IsNull( occurrence.ContactPersonAliasId );
        Assert.IsNull( occurrence.ContactPhone );
        Assert.IsNull( occurrence.Location );
    }

    #region Schedule

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithNoRecurrence_CreatesSingleDate()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, endDateTime: _start.AddHours( 2 ) );

        var schedule = rockContext.Set<Schedule>().Single();

        StringAssert.Contains( schedule.iCalendarContent, "DTSTART:20260912T180000\r\n" );
        StringAssert.Contains( schedule.iCalendarContent, "DTEND:20260912T200000\r\n" );
        Assert.IsFalse( schedule.iCalendarContent.Contains( "RRULE" ) );
        CollectionAssert.AreEqual( new[] { _start }, GetStartTimes( schedule ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithNoEnd_IsStillCalculated()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start );

        var schedule = rockContext.Set<Schedule>().Single();

        StringAssert.Contains( schedule.iCalendarContent, "DTEND:20260912T180001\r\n" );
        CollectionAssert.AreEqual( new[] { _start }, GetStartTimes( schedule ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithDailyRecurrence_IncludesLastDate()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, recurrence: EventRecurrence.Daily, recurrenceEndDate: new DateTime( 2026, 9, 15 ) );

        var schedule = rockContext.Set<Schedule>().Single();

        StringAssert.Contains( schedule.iCalendarContent, "RRULE:FREQ=DAILY;UNTIL=20260915T180000\r\n" );
        CollectionAssert.AreEqual( new[] { _start, _start.AddDays( 1 ), _start.AddDays( 2 ), _start.AddDays( 3 ) }, GetStartTimes( schedule ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithWeeklyRecurrence_RepeatsOnStartDay()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, recurrence: EventRecurrence.Weekly, recurrenceEndDate: new DateTime( 2026, 9, 26 ) );

        var schedule = rockContext.Set<Schedule>().Single();

        StringAssert.Contains( schedule.iCalendarContent, "RRULE:FREQ=WEEKLY;UNTIL=20260926T180000;BYDAY=SA\r\n" );
        CollectionAssert.AreEqual( new[] { _start, _start.AddDays( 7 ), _start.AddDays( 14 ) }, GetStartTimes( schedule ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithBadScheduleValues_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var key = Key( eventItem );

        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: key ), "startDateTime" );
        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: key, startDateTime: _start, endDateTime: _start.AddMinutes( -1 ) ), "endDateTime can't be before" );
        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: key, startDateTime: _start, recurrence: EventRecurrence.Weekly, recurrenceEndDate: _start.AddDays( -1 ) ), "recurrenceEndDate can't be before" );
        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: key, startDateTime: _start, recurrence: EventRecurrence.Daily ), "must provide a recurrenceEndDate" );
        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: key, startDateTime: _start, recurrenceEndDate: _start.AddDays( 7 ) ), "can only be used" );
        AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: key, startDateTime: _start, recurrence: ( EventRecurrence ) 9 ), "'9' is not valid" );
        AssertError( skill.AddOrUpdateEventItemOccurrence( startDateTime: _start ), "eventItemIdKey" );

        Assert.IsFalse( rockContext.Set<EventItemOccurrence>().Any() );
        Assert.IsFalse( rockContext.Set<Schedule>().Any() );
    }

    [TestMethod]
    [DataRow( "startDateTime", "2026-09-12T18:00:00Z", DisplayName = "Start time ending in Z" )]
    [DataRow( "startDateTime", "2026-09-12T18:00:00-07:00", DisplayName = "Start time with a negative offset" )]
    [DataRow( "startDateTime", "2026-09-12T18:00:00+09:00", DisplayName = "Start time with a positive offset" )]
    [DataRow( "endDateTime", "2026-09-12T20:00:00Z", DisplayName = "End time ending in Z" )]
    [DataRow( "recurrenceEndDate", "2026-09-26T00:00:00Z", DisplayName = "Last date ending in Z" )]
    [DataRow( "recurrenceEndDate", "2026-09-26T00:00:00-04:00", DisplayName = "Last date with an offset" )]
    public void AddOrUpdateEventItemOccurrence_RequestWithTimeZone_IsRefused( string parameterName, string value )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        scope.SetCurrentDateTime( new DateTime( 2026, 8, 1 ), TimeZoneInfo.FindSystemTimeZoneById( "Tokyo Standard Time" ) );
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        var arguments = new Dictionary<string, string>
        {
            ["eventItemIdKey"] = Key( eventItem ),
            ["startDateTime"] = "2026-09-12T18:00:00",
            ["recurrence"] = "Weekly",
            ["recurrenceEndDate"] = "2026-09-26T00:00:00"
        };

        arguments[parameterName] = value;

        var result = InvokeTool( skill, nameof( Rock.AI.Agent.Skills.EventCalendarSkill.AddOrUpdateEventItemOccurrence ), arguments.ToJson() );

        AssertError( result, $"The {parameterName} value has a time zone" );
        AssertError( result, "2027-09-12T18:00:00" );
        Assert.IsFalse( rockContext.Set<EventItemOccurrence>().Any() );
        Assert.IsFalse( rockContext.Set<Schedule>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_RequestWithoutTimeZone_SavesThatClockTime()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // The organization is in a time zone that is not the one of the
        // server, so any conversion would change the hour.
        scope.SetCurrentDateTime( new DateTime( 2026, 8, 1 ), TimeZoneInfo.FindSystemTimeZoneById( "Tokyo Standard Time" ) );
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        var result = InvokeTool( skill, nameof( Rock.AI.Agent.Skills.EventCalendarSkill.AddOrUpdateEventItemOccurrence ), new
        {
            eventItemIdKey = Key( eventItem ),
            startDateTime = "2026-09-12T18:00:00",
            endDateTime = "2026-09-12T20:00:00",
            recurrence = "Weekly",
            recurrenceEndDate = "2026-09-26T00:00:00"
        }.ToJson() );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );

        var schedule = rockContext.Set<Schedule>().Single();

        StringAssert.Contains( schedule.iCalendarContent, "DTSTART:20260912T180000\r\n" );
        StringAssert.Contains( schedule.iCalendarContent, "DTEND:20260912T200000\r\n" );
        StringAssert.Contains( schedule.iCalendarContent, "RRULE:FREQ=WEEKLY;UNTIL=20260926T180000;BYDAY=SA\r\n" );
        CollectionAssert.AreEqual( new[] { _start, _start.AddDays( 7 ), _start.AddDays( 14 ) }, GetStartTimes( schedule ) );
    }

    [TestMethod]
    [DataRow( DateTimeKind.Utc )]
    [DataRow( DateTimeKind.Local )]
    public void AddOrUpdateEventItemOccurrence_WithTimeZoneKind_IsRefused( DateTimeKind kind )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        var result = skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: DateTime.SpecifyKind( _start, kind ) );

        AssertError( result, "The startDateTime value has a time zone" );
        Assert.IsFalse( rockContext.Set<Schedule>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_ResultWithLocalTimes_HasNoTimeZoneOffset()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );

        // Values that were just calculated in memory can be marked Local,
        // which the JSON writer turns into the offset of the server.
        occurrence.NextStartDateTime = DateTime.SpecifyKind( _start, DateTimeKind.Local );
        occurrence.Schedule.EffectiveStartDate = DateTime.SpecifyKind( _start.Date, DateTimeKind.Local );
        occurrence.Schedule.EffectiveEndDate = DateTime.SpecifyKind( _start.Date, DateTimeKind.Local );

        var result = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), note: Set( "New note" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );

        var content = ( EventItemOccurrenceResult ) result.GetContent();

        Assert.AreEqual( _start, content.NextStartDateTime );
        Assert.AreEqual( DateTimeKind.Unspecified, content.NextStartDateTime.Value.Kind );
        Assert.AreEqual( _start.Date, content.ScheduleStartDate );
        Assert.AreEqual( DateTimeKind.Unspecified, content.ScheduleStartDate.Value.Kind );
        Assert.AreEqual( DateTimeKind.Unspecified, content.ScheduleEndDate.Value.Kind );
        AssertNoTimeZoneInResult( result );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_NewOccurrenceResult_HasNoTimeZoneOffset()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        var result = skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, endDateTime: _start.AddHours( 2 ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );
        AssertNoTimeZoneInResult( result );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_ChangeStart_KeepsTheRestOfTheSchedule()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent( "RRULE:FREQ=WEEKLY;UNTIL=20260926T180000;BYDAY=SA" ) );
        var originalSchedule = occurrence.Schedule;

        // Move from Saturday at 6 PM to Sunday at 7 PM.
        var result = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), startDateTime: _start.AddDays( 1 ).AddHours( 1 ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );
        Assert.AreSame( originalSchedule, rockContext.Set<Schedule>().Single(), "The existing schedule must be changed in place so it is not orphaned." );
        Assert.AreSame( originalSchedule, occurrence.Schedule );
        StringAssert.Contains( originalSchedule.iCalendarContent, "DTSTART:20260913T190000\r\n" );
        StringAssert.Contains( originalSchedule.iCalendarContent, "DTEND:20260913T210000\r\n" );
        StringAssert.Contains( originalSchedule.iCalendarContent, "RRULE:FREQ=WEEKLY;UNTIL=20260926T190000;BYDAY=SU\r\n" );
        StringAssert.Contains( originalSchedule.iCalendarContent, "UID:11111111-2222-3333-4444-555555555555\r\n" );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_ChangeRecurrenceToNone_RemovesTheRule()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent( "RRULE:FREQ=DAILY" ) );

        skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), recurrence: EventRecurrence.None );

        CollectionAssert.AreEqual( new[] { _start }, GetStartTimes( occurrence.Schedule ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_ChangeTimeOfEndlessRecurrence_StaysEndless()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent( "RRULE:FREQ=DAILY" ) );

        var result = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), startDateTime: _start.AddHours( 1 ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        StringAssert.Contains( occurrence.Schedule.iCalendarContent, "RRULE:FREQ=DAILY\r\n" );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_ChangeTimeWhenRuleEndsAtMidnight_KeepsTheSameDates()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        // This is what the Rock schedule builder saves for "end by September
        // 15". The last time the event takes place is September 14.
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent( "RRULE:FREQ=DAILY;UNTIL=20260915T000000" ) );
        var originalStartTimes = GetStartTimes( occurrence.Schedule );

        skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), startDateTime: _start.AddHours( -1 ) );

        Assert.AreEqual( 3, originalStartTimes.Count );
        CollectionAssert.AreEqual( originalStartTimes.Select( s => s.AddHours( -1 ) ).ToList(), GetStartTimes( occurrence.Schedule ) );
    }

    [TestMethod]
    [DataRow( "RRULE:FREQ=WEEKLY;BYDAY=SA,SU", DisplayName = "Several days of the week" )]
    [DataRow( "RRULE:FREQ=WEEKLY;BYDAY=MO", DisplayName = "Not the day of the start date" )]
    [DataRow( "RRULE:FREQ=WEEKLY;INTERVAL=2;BYDAY=SA", DisplayName = "Every other week" )]
    [DataRow( "RRULE:FREQ=DAILY;COUNT=5", DisplayName = "Number of times" )]
    [DataRow( "RRULE:FREQ=MONTHLY;BYMONTHDAY=12", DisplayName = "Monthly" )]
    [DataRow( "RRULE:FREQ=DAILY;BYMONTH=9", DisplayName = "Only some months" )]
    [DataRow( "RRULE:FREQ=DAILY\r\nRRULE:FREQ=WEEKLY;BYDAY=SA", DisplayName = "Several rules" )]
    [DataRow( "RDATE:20260914T180000,20260916T180000", DisplayName = "Specific dates" )]
    [DataRow( "RRULE:FREQ=DAILY\r\nEXDATE:20260914T180000", DisplayName = "Excluded date" )]
    public void AddOrUpdateEventItemOccurrence_WithComplexSchedule_OnlyRefusesToChangeTheSchedule( string extraLines )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent( extraLines ) );
        var originalContent = occurrence.Schedule.iCalendarContent;

        var scheduleResult = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), startDateTime: _start.AddHours( 1 ) );

        AssertError( scheduleResult, "more complex" );
        Assert.IsTrue( scheduleResult.GetInstructions().Any( i => i.Contains( "in Rock" ) ) );
        Assert.AreEqual( originalContent, occurrence.Schedule.iCalendarContent );

        var locationResult = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), location: Set( "Gym" ) );

        Assert.AreEqual( ToolStatus.Success, locationResult.GetStatus() );
        Assert.AreEqual( "Gym", occurrence.Location );
        Assert.AreEqual( originalContent, occurrence.Schedule.iCalendarContent );
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithSharedOrLegacySchedule_RefusesToChangeIt()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );

        var named = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );
        named.Schedule.Name = "Saturday Night";

        var legacy = SeedOccurrence( rockContext, 21, eventItem, GetCalendarContent() );
        legacy.Schedule.WeeklyDayOfWeek = DayOfWeek.Saturday;

        var shared = SeedOccurrence( rockContext, 22, eventItem, GetCalendarContent() );
        var sharing = SeedOccurrence( rockContext, 23, eventItem, GetCalendarContent() );
        sharing.ScheduleId = shared.ScheduleId;
        sharing.Schedule = shared.Schedule;

        foreach ( var occurrence in new[] { named, legacy, shared } )
        {
            var originalContent = occurrence.Schedule.iCalendarContent;

            AssertError( skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), startDateTime: _start.AddHours( 1 ) ), "more complex" );
            Assert.AreEqual( originalContent, occurrence.Schedule.iCalendarContent );
        }
    }

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_WithoutScheduleValues_LeavesSimpleScheduleExactlyAsIs()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var now = new DateTime( 2026, 8, 1, 9, 30, 0 );
        scope.SetCurrentDateTime( now );
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent( "RRULE:FREQ=DAILY;UNTIL=20260915T000000" ) );
        var originalSchedule = occurrence.Schedule;
        var originalContent = originalSchedule.iCalendarContent;

        var result = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), note: Set( "New note" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.AreSame( originalSchedule, occurrence.Schedule );
        Assert.AreEqual( originalContent, originalSchedule.iCalendarContent );
        Assert.AreEqual( now, occurrence.ModifiedDateTime, "Rock only calculates the next start date when the occurrence is modified." );
    }

    private static List<DateTime> GetStartTimes( Schedule schedule )
    {
        return schedule.GetScheduledStartTimes( new DateTime( 2026, 1, 1 ), new DateTime( 2027, 1, 1 ) ).OrderBy( d => d ).ToList();
    }

    #endregion

    #region Location

    [TestMethod]
    [DataRow( "<script>alert(1)</script>", DisplayName = "Script tag" )]
    [DataRow( "Gym <b>upstairs</b>", DisplayName = "Bold tag" )]
    [DataRow( "Gym <img src=x onerror=alert(1)>", DisplayName = "Image tag" )]
    [DataRow( "Gym </p>", DisplayName = "Closing tag" )]
    [DataRow( "Gym <!DOCTYPE html>", DisplayName = "Declaration" )]
    [DataRow( "Gym <?xml?>", DisplayName = "Processing instruction" )]
    [DataRow( "Gym &#60;b&#62;", DisplayName = "Character code" )]
    public void AddOrUpdateEventItemOccurrence_LocationWithHtml_IsRefused( string location )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );
        occurrence.Location = "Gym";

        var addResult = skill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start, location: Set( location ) );
        var updateResult = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), location: Set( location ) );

        AssertError( addResult, "The location value can't contain HTML" );
        AssertError( updateResult, "The location value can't contain HTML" );
        Assert.AreEqual( 1, rockContext.Set<EventItemOccurrence>().Count() );
        Assert.AreEqual( "Gym", occurrence.Location );
    }

    [TestMethod]
    [DataRow( "Room 1 < Room 2", DisplayName = "Less than followed by a space" )]
    [DataRow( "Rooms 1<2", DisplayName = "Less than followed by a digit" )]
    [DataRow( "Fellowship Hall & Kitchen", DisplayName = "Ampersand" )]
    [DataRow( "Room #5 & #6", DisplayName = "Ampersand then number sign with a space" )]
    [DataRow( "Main Campus >", DisplayName = "Greater than" )]
    public void AddOrUpdateEventItemOccurrence_LocationThatRockAccepts_IsSaved( string location )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (skill, eventItem) = SeedEditableEvent( scope, rockContext );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );

        var result = skill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), location: Set( location ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );
        Assert.AreEqual( location, occurrence.Location );
    }

    #endregion

    #region Public Agents

    [TestMethod]
    public void AddOrUpdateEventItemOccurrence_PublicAgentWithUnpublishedEvent_TreatsItAsNotFoundForViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        var eventItem = SeedEventItem( rockContext, 10, "Draft Event", calendar );
        var occurrence = SeedOccurrence( rockContext, 20, eventItem, GetCalendarContent() );

        var viewerSkill = CreateSkill( scope.App, rockContext, viewer, AudienceType.Public, calendar );
        var editorSkill = CreateSkill( scope.App, rockContext, editor, AudienceType.Public, calendar );

        AssertReferenceError( viewerSkill.AddOrUpdateEventItemOccurrence( eventItemIdKey: Key( eventItem ), startDateTime: _start ), Key( eventItem ), "ListEventItems" );
        AssertReferenceError( viewerSkill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), location: Set( "Gym" ) ), Key( occurrence ), "GetEventItem" );
        Assert.AreEqual( ToolStatus.Success, editorSkill.AddOrUpdateEventItemOccurrence( eventItemOccurrenceIdKey: Key( occurrence ), location: Set( "Gym" ) ).GetStatus() );
        Assert.AreEqual( "Gym", occurrence.Location );
    }

    #endregion

    private static (Rock.AI.Agent.Skills.EventCalendarSkill Skill, EventItem EventItem) SeedEditableEvent( TestHelper.RockAppScope scope, Rock.Data.RockContext rockContext )
    {
        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );

        return (CreateSkill( scope.App, rockContext, null, calendar ), eventItem);
    }

    /// <summary>
    /// Seeds the country code value that defines how Rock formats a phone number.
    /// </summary>
    private static void SeedPhoneFormat( Rock.Data.RockContext rockContext )
    {
        var definedType = new DefinedType
        {
            Id = 800,
            Guid = SystemGuid.DefinedType.COMMUNICATION_PHONE_COUNTRY_CODE.AsGuid(),
            Name = "Phone Country Code",
            IsActive = true
        };

        rockContext.Set<DefinedType>().Add( definedType );

        MockData.CreateDefinedValue( rockContext, Guid.NewGuid(), "1", definedType.Id );

        var fieldType = MockData.CreateFieldType( rockContext, SystemGuid.FieldType.TEXT.AsGuid(), "Text", "Rock.Field.Types.TextFieldType" );
        var entityTypeId = EntityTypeCache.GetId<DefinedValue>();

        MockData.CreateAttribute( rockContext, "MatchRegEx", "Match", fieldType.Id, entityTypeId, @"^(\d{3})(\d{3})(\d{4})$" );
        MockData.CreateAttribute( rockContext, "FormatRegEx", "Format", fieldType.Id, entityTypeId, "($1) $2-$3" );
    }

    private static Campus SeedCampus( Rock.Data.RockContext rockContext, int id, string name )
    {
        var campus = new Campus
        {
            Id = id,
            Guid = Guid.NewGuid(),
            Name = name,
            IsActive = true
        };

        rockContext.Set<Campus>().Add( campus );

        return campus;
    }

    #endregion
}
