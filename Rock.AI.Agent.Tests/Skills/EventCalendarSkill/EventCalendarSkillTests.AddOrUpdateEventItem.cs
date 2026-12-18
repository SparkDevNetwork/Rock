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

namespace Rock.AI.Agent.Tests.Skills.EventCalendarSkill;

public partial class EventCalendarSkillTests
{
    #region AddOrUpdateEventItem

    [TestMethod]
    public void AddOrUpdateEventItem_NewItem_SavesAllValues()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var audience = SeedAudiences( rockContext, "Adults" ).Single();

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem(
            name: "Fall Kickoff",
            summary: Set( "Start of the fall." ),
            description: Set( "<p>Details</p>" ),
            calendarIdKeys: [Key( calendar )],
            audienceValueIdKeys: [Key( audience )],
            detailsUrl: Set( "https://rock.example/kickoff" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );

        var eventItem = rockContext.Set<EventItem>().Single();

        Assert.AreEqual( "Fall Kickoff", eventItem.Name );
        Assert.AreEqual( "Start of the fall.", eventItem.Summary );
        Assert.AreEqual( "<p>Details</p>", eventItem.Description );
        Assert.AreEqual( "https://rock.example/kickoff", eventItem.DetailsUrl );
        Assert.IsTrue( eventItem.IsActive );
        CollectionAssert.AreEqual( new[] { calendar.Id }, GetCalendarIds( eventItem ) );
        Assert.AreEqual( audience.Id, eventItem.EventItemAudiences.Single().DefinedValueId );
        Assert.AreEqual( eventItem.Guid, ( ( EventItemResult ) result.GetContent() ).Guid );
        Assert.IsTrue( scope.PublishedBusMessages.OfType<ProcessContentCollectionDocument.Message>().Any( m => m.EntityId == eventItem.Id ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_NewItemWithoutNameOrCalendar_ReturnsBothErrors()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem();

        AssertError( result, "provide a name" );
        AssertError( result, "calendarIdKeys" );
        Assert.IsFalse( rockContext.Set<EventItem>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_WithNameThatIsTooLong_ReturnsReason()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem( name: new string( 'a', 101 ), calendarIdKeys: [Key( calendar )] );

        AssertError( result, "100" );
        Assert.IsFalse( rockContext.Set<EventItem>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_OnCalendarThatIsNotAvailable_ReturnsErrorWithoutItsName()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var publicCalendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var notConfigured = SeedEditableCalendar( rockContext, 2, "Not Configured" );
        var notViewable = SeedCalendar( rockContext, 3, "Secret", Authorization.EDIT );
        var skill = CreateSkill( scope.App, rockContext, null, publicCalendar, notViewable );

        foreach ( var badValue in new[] { "bad-key", Key( notConfigured ), Key( notViewable ) } )
        {
            var result = skill.AddOrUpdateEventItem( name: "Fall Kickoff", calendarIdKeys: [Key( publicCalendar ), badValue] );

            AssertReferenceError( result, badValue, "LookupEventCalendars" );
            AssertTextNotPresent( result, "Secret", "Not Configured" );
        }

        Assert.IsFalse( rockContext.Set<EventItem>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_NewItemWithoutEditOnEveryCalendar_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editable = SeedEditableCalendar( rockContext, 1, "Internal" );
        var viewOnly = SeedCalendar( rockContext, 2, "Public", Authorization.VIEW );

        var result = CreateSkill( scope.App, rockContext, null, editable, viewOnly ).AddOrUpdateEventItem( name: "Fall Kickoff", calendarIdKeys: [Key( editable ), Key( viewOnly )] );

        AssertError( result, "not authorized" );
        Assert.IsFalse( rockContext.Set<EventItem>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateWithViewOnly_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var viewOnly = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Original", viewOnly );

        var result = CreateSkill( scope.App, rockContext, null, viewOnly ).AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), name: "Renamed" );

        AssertError( result, "not authorized" );
        Assert.AreEqual( "Original", eventItem.Name );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateWithEditOnlyOnCalendarThatIsNotConfigured_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var viewOnly = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW );
        var notConfigured = SeedEditableCalendar( rockContext, 2, "Not Configured" );
        var eventItem = SeedEventItem( rockContext, 10, "Original", viewOnly, notConfigured );

        var result = CreateSkill( scope.App, rockContext, null, viewOnly ).AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), name: "Renamed" );

        AssertError( result, "not authorized" );
        Assert.AreEqual( "Original", eventItem.Name );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_WithBadEventItem_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem( eventItemIdKey: "bad-key", name: "Renamed" );

        AssertReferenceError( result, "bad-key", "ListEventItems" );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateSomeValues_LeavesTheRestAlone()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var audience = SeedAudiences( rockContext, "Adults" ).Single();
        var eventItem = SeedEventItem( rockContext, 10, "Original", calendar );
        eventItem.Summary = "Summary";
        eventItem.DetailsUrl = "https://rock.example";
        SeedEventItemAudience( rockContext, eventItem, audience );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), detailsUrl: Clear(), isActive: false );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.AreEqual( "Original", eventItem.Name );
        Assert.AreEqual( "Summary", eventItem.Summary );
        Assert.IsNull( eventItem.DetailsUrl );
        Assert.IsFalse( eventItem.IsActive );
        Assert.AreEqual( 1, eventItem.EventItemAudiences.Count );
        CollectionAssert.AreEqual( new[] { calendar.Id }, GetCalendarIds( eventItem ) );
    }

    #region Approval

    [TestMethod]
    [DataRow( Authorization.APPROVE )]
    [DataRow( Authorization.ADMINISTRATE )]
    public void AddOrUpdateEventItem_NewItemByApprover_IsApproved( string action )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var now = new DateTime( 2026, 8, 1, 9, 30, 0 );
        scope.SetCurrentDateTime( now );

        var person = MockData.CreatePerson( rockContext );
        var calendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW, Authorization.EDIT, action );

        var result = CreateSkill( scope.App, rockContext, person, calendar ).AddOrUpdateEventItem( name: "Fall Kickoff", calendarIdKeys: [Key( calendar )] );

        var eventItem = rockContext.Set<EventItem>().Single();

        Assert.IsTrue( eventItem.IsApproved );
        Assert.AreEqual( person.PrimaryAliasId, eventItem.ApprovedByPersonAliasId );
        Assert.AreEqual( now, eventItem.ApprovedOnDateTime );
        Assert.IsTrue( ( ( EventItemResult ) result.GetContent() ).IsApproved.Value );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_NewItemWithoutApprove_IsNotApprovedAndSaysSo()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var person = MockData.CreatePerson( rockContext );
        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );

        var result = CreateSkill( scope.App, rockContext, person, calendar ).AddOrUpdateEventItem( name: "Fall Kickoff", calendarIdKeys: [Key( calendar )] );

        AssertIsNotApproved( rockContext.Set<EventItem>().Single() );
        Assert.IsFalse( ( ( EventItemResult ) result.GetContent() ).IsApproved.Value );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "not approved" ) ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_NewItemOnTwoCalendars_NeedsApproveOnBoth()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var person = MockData.CreatePerson( rockContext );
        var approveA = SeedCalendar( rockContext, 1, "Approve A", Authorization.VIEW, Authorization.EDIT, Authorization.APPROVE );
        var approveB = SeedCalendar( rockContext, 2, "Approve B", Authorization.VIEW, Authorization.EDIT, Authorization.ADMINISTRATE );
        var editOnly = SeedEditableCalendar( rockContext, 3, "Edit Only" );
        var skill = CreateSkill( scope.App, rockContext, person, approveA, approveB, editOnly );

        skill.AddOrUpdateEventItem( name: "Both", calendarIdKeys: [Key( approveA ), Key( approveB )] );
        skill.AddOrUpdateEventItem( name: "Only One", calendarIdKeys: [Key( approveA ), Key( editOnly )] );

        Assert.IsTrue( rockContext.Set<EventItem>().Single( ei => ei.Name == "Both" ).IsApproved );
        AssertIsNotApproved( rockContext.Set<EventItem>().Single( ei => ei.Name == "Only One" ) );
    }

    [TestMethod]
    [DataRow( true )]
    [DataRow( false )]
    public void AddOrUpdateEventItem_UpdateWithoutApprove_LeavesApprovalUnchanged( bool isApproved )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var person = MockData.CreatePerson( rockContext );
        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var otherCalendar = SeedEditableCalendar( rockContext, 2, "Internal" );
        var eventItem = SeedEventItem( rockContext, 10, "Original", calendar );
        var approvedByPersonAliasId = isApproved ? 999 : ( int? ) null;
        var approvedOnDateTime = isApproved ? new DateTime( 2026, 1, 2 ) : ( DateTime? ) null;
        eventItem.IsApproved = isApproved;
        eventItem.ApprovedByPersonAliasId = approvedByPersonAliasId;
        eventItem.ApprovedOnDateTime = approvedOnDateTime;

        var result = CreateSkill( scope.App, rockContext, person, calendar, otherCalendar ).AddOrUpdateEventItem(
            eventItemIdKey: Key( eventItem ),
            name: "Renamed",
            calendarIdKeys: [Key( calendar ), Key( otherCalendar )] );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.AreEqual( "Renamed", eventItem.Name );
        Assert.AreEqual( isApproved, eventItem.IsApproved );
        Assert.AreEqual( approvedByPersonAliasId, eventItem.ApprovedByPersonAliasId );
        Assert.AreEqual( approvedOnDateTime, eventItem.ApprovedOnDateTime );
        Assert.AreEqual( isApproved, ( ( EventItemResult ) result.GetContent() ).IsApproved.Value );
    }

    private static void AssertIsNotApproved( EventItem eventItem )
    {
        Assert.IsFalse( eventItem.IsApproved );
        Assert.IsNull( eventItem.ApprovedByPersonAliasId );
        Assert.IsNull( eventItem.ApprovedOnDateTime );
    }

    #endregion

    #region Calendars

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateCalendars_AddsAndRemovesTheDifference()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var kept = SeedEditableCalendar( rockContext, 1, "Kept" );
        var removed = SeedEditableCalendar( rockContext, 2, "Removed" );
        var added = SeedEditableCalendar( rockContext, 3, "Added" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", kept, removed );
        var keptRow = eventItem.EventCalendarItems.Single( eci => eci.EventCalendarId == kept.Id );

        var result = CreateSkill( scope.App, rockContext, null, kept, removed, added ).AddOrUpdateEventItem(
            eventItemIdKey: Key( eventItem ),
            calendarIdKeys: [Key( kept ), Key( added ), Key( added )] );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        CollectionAssert.AreEqual( new[] { kept.Id, added.Id }, GetCalendarIds( eventItem ) );
        Assert.IsTrue( eventItem.EventCalendarItems.Contains( keptRow ), "The existing row must be kept because attribute values belong to it." );
        Assert.IsFalse( rockContext.Set<EventCalendarItem>().Any( eci => eci.EventCalendarId == removed.Id ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateCalendars_KeepsCalendarsOutOfReach()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var oldCalendar = SeedEditableCalendar( rockContext, 1, "Old" );
        var newCalendar = SeedEditableCalendar( rockContext, 2, "New" );
        var viewOnly = SeedCalendar( rockContext, 3, "View Only", Authorization.VIEW );
        var notConfigured = SeedEditableCalendar( rockContext, 4, "Not Configured" );
        var notViewable = SeedCalendar( rockContext, 5, "Secret", Authorization.EDIT );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", oldCalendar, viewOnly, notConfigured, notViewable );

        var result = CreateSkill( scope.App, rockContext, null, oldCalendar, newCalendar, viewOnly, notViewable ).AddOrUpdateEventItem(
            eventItemIdKey: Key( eventItem ),
            calendarIdKeys: [Key( newCalendar )] );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        CollectionAssert.AreEqual( new[] { newCalendar.Id, viewOnly.Id, notConfigured.Id, notViewable.Id }, GetCalendarIds( eventItem ) );
        Assert.AreEqual( 2, ( ( EventItemResult ) result.GetContent() ).OtherCalendarCount );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "View Only" ) ), "The agent must know the item is still on the calendar." );
        AssertTextNotPresent( result, "Secret", "Not Configured" );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateNamingViewOnlyCalendarItIsOn_Succeeds()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editable = SeedEditableCalendar( rockContext, 1, "Editable" );
        var viewOnly = SeedCalendar( rockContext, 2, "View Only", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", editable, viewOnly );

        var result = CreateSkill( scope.App, rockContext, null, editable, viewOnly ).AddOrUpdateEventItem(
            eventItemIdKey: Key( eventItem ),
            calendarIdKeys: [Key( editable ), Key( viewOnly )] );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        CollectionAssert.AreEqual( new[] { editable.Id, viewOnly.Id }, GetCalendarIds( eventItem ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateToAddViewOnlyCalendar_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editable = SeedEditableCalendar( rockContext, 1, "Editable" );
        var viewOnly = SeedCalendar( rockContext, 2, "View Only", Authorization.VIEW );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", editable );

        var result = CreateSkill( scope.App, rockContext, null, editable, viewOnly ).AddOrUpdateEventItem(
            eventItemIdKey: Key( eventItem ),
            calendarIdKeys: [Key( editable ), Key( viewOnly )] );

        AssertError( result, "not authorized" );
        CollectionAssert.AreEqual( new[] { editable.Id }, GetCalendarIds( eventItem ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateWithEmptyCalendarList_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), calendarIdKeys: [] );

        AssertError( result, "at least one calendar" );
        CollectionAssert.AreEqual( new[] { calendar.Id }, GetCalendarIds( eventItem ) );
    }

    private static List<int> GetCalendarIds( EventItem eventItem )
    {
        return eventItem.EventCalendarItems.Select( eci => eci.EventCalendarId ).OrderBy( id => id ).ToList();
    }

    #endregion

    #region Audiences

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateAudiences_AddsAndRemovesTheDifference()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var audiences = SeedAudiences( rockContext, "Kept", "Removed", "Added" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        var keptRow = SeedEventItemAudience( rockContext, eventItem, audiences[0] );
        SeedEventItemAudience( rockContext, eventItem, audiences[1] );

        // An audience that has been retired can stay on an item that has it.
        audiences[0].IsActive = false;

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem(
            eventItemIdKey: Key( eventItem ),
            audienceValueIdKeys: [Key( audiences[0] ), Key( audiences[2] )] );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        CollectionAssert.AreEqual( new[] { audiences[0].Id, audiences[2].Id }, eventItem.EventItemAudiences.Select( a => a.DefinedValueId ).ToArray() );
        Assert.IsTrue( eventItem.EventItemAudiences.Contains( keptRow ) );
        Assert.IsFalse( rockContext.Set<EventItemAudience>().Any( a => a.DefinedValueId == audiences[1].Id ) );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_UpdateWithEmptyAudienceList_RemovesAll()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var audience = SeedAudiences( rockContext, "Adults" ).Single();
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        SeedEventItemAudience( rockContext, eventItem, audience );

        CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), audienceValueIdKeys: [] );

        Assert.AreEqual( 0, eventItem.EventItemAudiences.Count );
        Assert.IsFalse( rockContext.Set<EventItemAudience>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_WithBadAudience_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var inactiveAudience = SeedAudiences( rockContext, "Retired" ).Single();
        inactiveAudience.IsActive = false;
        var otherDefinedValue = MockData.CreateDefinedValue( rockContext, Guid.NewGuid(), "Not an audience", 999 );
        var skill = CreateSkill( scope.App, rockContext, null, calendar );

        foreach ( var badValue in new[] { "bad-key", Key( otherDefinedValue ), Key( inactiveAudience ) } )
        {
            var result = skill.AddOrUpdateEventItem( name: "Fall Kickoff", calendarIdKeys: [Key( calendar )], audienceValueIdKeys: [badValue] );

            AssertReferenceError( result, badValue, "LookupEventAudiences" );
        }

        Assert.IsFalse( rockContext.Set<EventItem>().Any() );
    }

    private static EventItemAudience SeedEventItemAudience( Rock.Data.RockContext rockContext, EventItem eventItem, DefinedValue audience )
    {
        var eventItemAudience = new EventItemAudience
        {
            Id = audience.Id,
            Guid = Guid.NewGuid(),
            EventItemId = eventItem.Id,
            DefinedValueId = audience.Id
        };

        rockContext.Set<EventItemAudience>().Add( eventItemAudience );
        eventItem.EventItemAudiences.Add( eventItemAudience );

        return eventItemAudience;
    }

    #endregion

    #region Details URL

    [TestMethod]
    [DataRow( "javascript:alert(1)", DisplayName = "Script link" )]
    [DataRow( "  JavaScript:alert(1)", DisplayName = "Script link with spaces and capitals" )]
    [DataRow( "data:text/html,<p>x</p>", DisplayName = "Data link" )]
    [DataRow( "vbscript:msgbox(1)", DisplayName = "VBScript link" )]
    [DataRow( "ftp://rock.example/file", DisplayName = "Other scheme" )]
    [DataRow( "rock.example/kickoff", DisplayName = "No scheme" )]
    public void AddOrUpdateEventItem_DetailsUrlThatIsNotAWebLink_IsRefused( string detailsUrl )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );
        eventItem.DetailsUrl = "https://rock.example";
        var skill = CreateSkill( scope.App, rockContext, null, calendar );

        var addResult = skill.AddOrUpdateEventItem( name: "Easter", calendarIdKeys: [Key( calendar )], detailsUrl: Set( detailsUrl ) );
        var updateResult = skill.AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), detailsUrl: Set( detailsUrl ) );

        AssertError( addResult, "The detailsUrl value is not allowed" );
        AssertError( updateResult, "starts with http:// or https://" );
        Assert.AreEqual( 1, rockContext.Set<EventItem>().Count() );
        Assert.AreEqual( "https://rock.example", eventItem.DetailsUrl );
    }

    [TestMethod]
    [DataRow( "https://rock.example/kickoff", DisplayName = "Secure web address" )]
    [DataRow( "http://rock.example/kickoff", DisplayName = "Web address" )]
    [DataRow( "HTTPS://rock.example/kickoff", DisplayName = "Web address in capitals" )]
    [DataRow( "/page/123", DisplayName = "Page on this site" )]
    public void AddOrUpdateEventItem_DetailsUrlThatIsAWebLink_IsSaved( string detailsUrl )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var calendar = SeedEditableCalendar( rockContext, 1, "Public" );
        var eventItem = SeedEventItem( rockContext, 10, "Fall Kickoff", calendar );

        var result = CreateSkill( scope.App, rockContext, null, calendar ).AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), detailsUrl: Set( detailsUrl ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );
        Assert.AreEqual( detailsUrl, eventItem.DetailsUrl );
    }

    #endregion

    #region Public Agents and Results

    [TestMethod]
    public void AddOrUpdateEventItem_PublicAgentWithUnpublishedEvent_TreatsItAsNotFoundForViewOnlyPerson()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var editor = MockData.CreatePerson( rockContext, "Edith", "Editor" );
        var viewer = MockData.CreatePerson( rockContext, "Victor", "Viewer" );
        var calendar = SeedCalendarWithEditor( rockContext, 1, "Public", editor );
        var eventItem = SeedEventItem( rockContext, 10, "Draft Event", calendar );

        var viewerResult = CreateSkill( scope.App, rockContext, viewer, AudienceType.Public, calendar ).AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), summary: Set( "Changed" ) );
        var editorResult = CreateSkill( scope.App, rockContext, editor, AudienceType.Public, calendar ).AddOrUpdateEventItem( eventItemIdKey: Key( eventItem ), summary: Set( "Changed" ) );

        AssertReferenceError( viewerResult, Key( eventItem ), "ListEventItems" );
        AssertTextNotPresent( viewerResult, "Draft Event" );
        Assert.AreEqual( ToolStatus.Success, editorResult.GetStatus(), string.Join( " ", editorResult.GetErrorMessages() ?? new List<string>() ) );
        Assert.AreEqual( "Changed", eventItem.Summary );
    }

    [TestMethod]
    public void AddOrUpdateEventItem_NewItemByApprover_ResultHasNoTimeZoneOffset()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var now = new DateTime( 2026, 8, 1, 9, 30, 0 );

        // The organization is in the time zone of the server, so the current
        // time is marked Local.
        scope.SetCurrentDateTime( now, TimeZoneInfo.Local );

        var person = MockData.CreatePerson( rockContext );
        var calendar = SeedCalendar( rockContext, 1, "Public", Authorization.VIEW, Authorization.EDIT, Authorization.APPROVE );

        var result = CreateSkill( scope.App, rockContext, person, calendar ).AddOrUpdateEventItem( name: "Fall Kickoff", calendarIdKeys: [Key( calendar )] );

        var content = ( EventItemResult ) result.GetContent();

        Assert.AreEqual( now, content.ApprovedOnDateTime );
        Assert.AreEqual( DateTimeKind.Unspecified, content.ApprovedOnDateTime.Value.Kind );
        AssertNoTimeZoneInResult( result );
    }

    #endregion

    #endregion
}
