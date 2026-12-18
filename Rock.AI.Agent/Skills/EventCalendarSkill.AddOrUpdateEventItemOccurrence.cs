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
using System.ComponentModel;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.EventCalendarSkill;
using Rock.AI.Agent.Utilities.EventCalendarSkill;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class EventCalendarSkill
{
    #region Tool(s)

    [Description( "Adds a new occurrence to an event item or updates an existing one. An occurrence says when and where the event takes place." )]
    [AgentToolGuid( "27705A17-7ED6-47ED-8231-700077EC2C55" )]
    [AgentToolPrerequisite( "Call the ListEventItems function to get the eventItemIdKey." )]
    [AgentToolPrerequisite( "Call the GetEventItem function to get the eventItemOccurrenceIdKey." )]
    [AgentToolPrerequisite( "Call the LookupCampuses function to get the campusIdKey." )]
    [AgentToolPrerequisite( "Call the SearchPerson function to get the contactPersonIdKey." )]
    public AgentToolResult AddOrUpdateEventItemOccurrence(
        [Description( "Required when editing an existing occurrence." )]
        string eventItemOccurrenceIdKey = null,

        [Description( "Required when adding a new occurrence." )]
        string eventItemIdKey = null,

        [Description( "The campus the occurrence is for. An occurrence with no campus is for all campuses." )]
        SetOrClear<string> campusIdKey = null,

        [Description( "Describes where the event takes place, such as a room or an address. Maximum of 200 characters." )]
        SetOrClear<string> location = null,

        [Description( "When the event starts, or when it first starts if it repeats. Required when adding a new occurrence. Use the organization's local time without a time zone." )]
        DateTime? startDateTime = null,

        [Description( "When the event ends, or when it first ends if it repeats. Use the organization's local time without a time zone. Leave null when adding if there is no end time. Leave null when editing to keep the same length." )]
        DateTime? endDateTime = null,

        [Description( "How the event repeats. Weekly repeats on the day of the week of the start date. Any other pattern must be set up in Rock." )]
        EventRecurrence? recurrence = null,

        [Description( "The last date the event can take place on. Required when setting the recurrence to Daily or Weekly." )]
        DateTime? recurrenceEndDate = null,

        SetOrClear<string> contactPersonIdKey = null,
        SetOrClear<string> contactPhone = null,
        SetOrClear<string> contactEmail = null,

        [Description( "Additional notes about this occurrence. May contain basic HTML." )]
        SetOrClear<string> note = null )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );
        var isNew = eventItemOccurrenceIdKey.IsNullOrWhiteSpace();

        AddErrorIfTimeZone( helper, startDateTime, nameof( startDateTime ) );
        AddErrorIfTimeZone( helper, endDateTime, nameof( endDateTime ) );
        AddErrorIfTimeZone( helper, recurrenceEndDate, nameof( recurrenceEndDate ) );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        if ( !TryGetOccurrenceForEdit( helper, eventItemOccurrenceIdKey, eventItemIdKey, out var occurrence ) )
        {
            return helper.ErrorResult;
        }

        var isScheduleChanging = isNew
            || startDateTime.HasValue
            || endDateTime.HasValue
            || recurrence.HasValue
            || recurrenceEndDate.HasValue;

        var schedule = isScheduleChanging
            ? GetNewSchedule( helper, rockContext, occurrence, startDateTime, endDateTime, recurrence, recurrenceEndDate )
            : null;

        UpdateCampus( helper, occurrence, campusIdKey );
        UpdateContactPerson( helper, occurrence, contactPersonIdKey );
        UpdateContactPhone( helper, occurrence, contactPhone );
        UpdateLocation( helper, occurrence, location );
        helper.UpdateProperty( occurrence, eio => eio.ContactEmail, contactEmail );
        helper.UpdateProperty( occurrence, eio => eio.Note, note );

        ValidateEntity( helper, occurrence );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        SaveOccurrence( helper, rockContext, occurrence, schedule );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        SendContentCollectionMessage( occurrence.EventItemId );

        var eventItem = occurrence.EventItem;
        var occurrenceResult = GetOccurrenceResult( occurrence );

        occurrenceResult.EventItem = new EventItemResult
        {
            Id = eventItem.Id,
            Guid = eventItem.Guid,
            Name = eventItem.Name,
            IsActive = eventItem.IsActive,
            IsApproved = eventItem.IsApproved
        };

        return Success( occurrenceResult )
            .WithHistoryContent( new KeyNameResult( occurrence.Id, occurrence.Guid, occurrence.ToString() ) )
            .WithInstructions( $"The event item occurrence has been {( isNew ? "created" : "updated" )}." )
            .WithInstructions( GetApprovalInstructions( eventItem ) );
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets the existing occurrence to update or creates a new one that has
    /// not been added to the database yet. This also checks that the person
    /// can edit at least one of the configured calendars the event item is on.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="eventItemOccurrenceIdKey">The identifier of the occurrence or <c>null</c> to create one.</param>
    /// <param name="eventItemIdKey">The identifier of the event item that a new occurrence belongs to.</param>
    /// <param name="occurrence">Contains the occurrence on return or <c>null</c> if there was an error.</param>
    /// <returns><c>true</c> if there were no errors; otherwise <c>false</c>.</returns>
    private bool TryGetOccurrenceForEdit( AgentToolHelper helper, string eventItemOccurrenceIdKey, string eventItemIdKey, out EventItemOccurrence occurrence )
    {
        var calendars = GetConfiguredCalendars().ToList();

        occurrence = null;

        if ( eventItemOccurrenceIdKey.IsNotNullOrWhiteSpace() )
        {
            if ( !TryGetReference( helper, eventItemOccurrenceIdKey, nameof( eventItemOccurrenceIdKey ), nameof( GetEventItem ), out occurrence ) )
            {
                return false;
            }

            if ( !IsOnCalendar( occurrence.EventItem, calendars ) || !CanViewEventItem( occurrence.EventItem, calendars ) )
            {
                AddReferenceError( helper, eventItemOccurrenceIdKey, nameof( eventItemOccurrenceIdKey ), nameof( GetEventItem ) );
                return false;
            }

            if ( eventItemIdKey.IsNotNullOrWhiteSpace() && eventItemIdKey != occurrence.EventItem.IdKey )
            {
                helper.AddError( $"An occurrence cannot be moved to another event item, do not provide an {nameof( eventItemIdKey )} when editing." );
                return false;
            }
        }
        else if ( eventItemIdKey.IsNotNullOrWhiteSpace() )
        {
            if ( !TryGetEventItem( helper, eventItemIdKey, calendars, out var eventItem ) )
            {
                return false;
            }

            occurrence = new EventItemOccurrence
            {
                EventItem = eventItem,
                EventItemId = eventItem.Id
            };
        }
        else
        {
            helper.AddError( $"You must provide either an {nameof( eventItemOccurrenceIdKey )} to update an existing occurrence or an {nameof( eventItemIdKey )} to add a new one." );
            return false;
        }

        if ( !IsOnCalendar( occurrence.EventItem, GetEditableCalendars( calendars ) ) )
        {
            helper.AddError( "You are not authorized to edit this event item or its occurrences." );
            return false;
        }

        return true;
    }

    /// <summary>
    /// Gets the schedule the occurrence should have by applying the values
    /// from the agent on top of the existing schedule.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="rockContext">The context used to check how the existing schedule is used.</param>
    /// <param name="occurrence">The occurrence the schedule is for.</param>
    /// <param name="startDateTime">The new start or <c>null</c> to keep the existing one.</param>
    /// <param name="endDateTime">The new end or <c>null</c> to keep the existing duration.</param>
    /// <param name="recurrence">The new recurrence or <c>null</c> to keep the existing one.</param>
    /// <param name="recurrenceEndDate">The new last date or <c>null</c> to keep the existing one.</param>
    /// <returns>The schedule or <c>null</c> if there was an error.</returns>
    private static EventOccurrenceSchedule GetNewSchedule( AgentToolHelper helper, RockContext rockContext, EventItemOccurrence occurrence, DateTime? startDateTime, DateTime? endDateTime, EventRecurrence? recurrence, DateTime? recurrenceEndDate )
    {
        EventOccurrenceSchedule existingSchedule = null;

        if ( occurrence.Schedule != null && !TryGetSimpleSchedule( rockContext, occurrence, out existingSchedule ) )
        {
            helper.AddError( "The schedule of this occurrence can't be changed here because it is more complex than a single date or a simple daily or weekly recurrence. Nothing has been changed." );
            helper.AddInstructions( "Tell the person to change the schedule of this occurrence in Rock. The other details can still be updated here if no schedule values are provided." );
            return null;
        }

        var start = startDateTime ?? existingSchedule?.StartDateTime;
        var end = endDateTime;

        if ( !start.HasValue )
        {
            helper.AddError( $"You must provide a {nameof( startDateTime )}." );
            return null;
        }

        // Numbers are accepted for enum parameters, even ones that have no
        // matching name.
        if ( recurrence.HasValue && !Enum.IsDefined( typeof( EventRecurrence ), recurrence.Value ) )
        {
            helper.AddError( $"The {nameof( recurrence )} value '{recurrence}' is not valid. It must be {nameof( EventRecurrence.None )}, {nameof( EventRecurrence.Daily )}, or {nameof( EventRecurrence.Weekly )}." );
            return null;
        }

        if ( end < start )
        {
            helper.AddError( $"The {nameof( endDateTime )} can't be before the {nameof( startDateTime )}." );
        }

        var newSchedule = new EventOccurrenceSchedule
        {
            StartDateTime = start.Value,
            Duration = end.HasValue ? end.Value - start.Value : existingSchedule?.Duration ?? TimeSpan.Zero,
            Recurrence = recurrence ?? existingSchedule?.Recurrence ?? EventRecurrence.None,
            RecurrenceEndDate = recurrenceEndDate?.Date,
            Uid = existingSchedule?.Uid
        };

        if ( newSchedule.Recurrence == EventRecurrence.None )
        {
            if ( recurrenceEndDate.HasValue )
            {
                helper.AddError( $"A {nameof( recurrenceEndDate )} can only be used when the {nameof( recurrence )} is {nameof( EventRecurrence.Daily )} or {nameof( EventRecurrence.Weekly )}." );
            }

            return newSchedule;
        }

        // Someone may have set up a recurrence in Rock that never ends. Keep it
        // that way when the agent changes something else, such as the time.
        var isSameRecurrence = newSchedule.Recurrence == existingSchedule?.Recurrence;

        if ( !recurrenceEndDate.HasValue && isSameRecurrence )
        {
            newSchedule.RecurrenceEndDate = existingSchedule.RecurrenceEndDate;
        }
        else if ( !recurrenceEndDate.HasValue )
        {
            helper.AddError( $"You must provide a {nameof( recurrenceEndDate )} when the {nameof( recurrence )} is {newSchedule.Recurrence}." );
        }

        if ( newSchedule.RecurrenceEndDate < start.Value.Date )
        {
            helper.AddError( $"The {nameof( recurrenceEndDate )} can't be before the {nameof( startDateTime )}." );
        }

        return newSchedule;
    }

    /// <summary>
    /// Reads the existing schedule of an occurrence if it is safe to change.
    /// </summary>
    /// <param name="rockContext">The context used to check how the schedule is used.</param>
    /// <param name="occurrence">The occurrence that has a schedule.</param>
    /// <param name="simpleSchedule">Contains the schedule on return or <c>null</c> if it can't be changed.</param>
    /// <returns><c>true</c> if the schedule can be changed; otherwise <c>false</c>.</returns>
    private static bool TryGetSimpleSchedule( RockContext rockContext, EventItemOccurrence occurrence, out EventOccurrenceSchedule simpleSchedule )
    {
        simpleSchedule = null;

        // A named schedule is meant to be shared, and the weekly day of week is
        // a second way to define a schedule that the iCalendar text ignores.
        if ( occurrence.Schedule.Name.IsNotNullOrWhiteSpace() || occurrence.Schedule.WeeklyDayOfWeek.HasValue )
        {
            return false;
        }

        var isUsedByOtherOccurrence = new EventItemOccurrenceService( rockContext )
            .Queryable()
            .Any( eio => eio.ScheduleId == occurrence.ScheduleId && eio.Id != occurrence.Id );

        return !isUsedByOtherOccurrence
            && EventOccurrenceSchedule.TryParse( occurrence.Schedule.iCalendarContent, out simpleSchedule );
    }

    /// <summary>
    /// Updates the location of the occurrence. Text that Rock's occurrence
    /// page would refuse is refused here too.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="occurrence">The occurrence to update.</param>
    /// <param name="location">The new location or <c>null</c> to make no change.</param>
    private static void UpdateLocation( AgentToolHelper helper, EventItemOccurrence occurrence, SetOrClear<string> location )
    {
        if ( location != null && !location.ClearValue && IsRefusedByRequestValidation( location.Value ) )
        {
            helper.AddError( $"The {nameof( location )} value can't contain HTML. It can't have a '<' right before a letter or before '!', '/', or '?', and it can't have '&#'. Use plain text, such as a room name or an address." );
            return;
        }

        helper.UpdateProperty( occurrence, eio => eio.Location, location );
    }

    /// <summary>
    /// Determines if ASP.NET request validation would refuse the text.
    /// </summary>
    /// <param name="value">The text to check.</param>
    /// <returns><c>true</c> if the text would be refused; otherwise <c>false</c>.</returns>
    private static bool IsRefusedByRequestValidation( string value )
    {
        /*
            12/17/2026 - CLAUDE

            Rock's occurrence page (the EventItemOccurrenceDetail WebForms
            block) edits the location in a plain text box. ASP.NET request
            validation, through Rock.Web.RequestValidator, refuses the whole
            form when a value has a '<' followed by a letter, '!', '/' or '?',
            or has "&#". This copies that rule from CrossSiteScriptingValidation
            in System.Web, which this project can't reference. The model's
            PlainText rule only runs when server model validation is turned on,
            so it is not enough by itself.

            Reason: The tool must refuse the same location text as Rock's page.
        */
        if ( string.IsNullOrEmpty( value ) )
        {
            return false;
        }

        for ( var i = 0; i < value.Length - 1; i++ )
        {
            var next = value[i + 1];

            if ( value[i] == '<' && ( IsAsciiLetter( next ) || next == '!' || next == '/' || next == '?' ) )
            {
                return true;
            }

            if ( value[i] == '&' && next == '#' )
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines if the character is a letter from A to Z in either case.
    /// </summary>
    /// <param name="character">The character to check.</param>
    /// <returns><c>true</c> if the character is an ASCII letter; otherwise <c>false</c>.</returns>
    private static bool IsAsciiLetter( char character )
    {
        return ( character >= 'a' && character <= 'z' ) || ( character >= 'A' && character <= 'Z' );
    }

    /// <summary>
    /// Updates the campus of the occurrence.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="occurrence">The occurrence to update.</param>
    /// <param name="campusIdKey">The new campus or <c>null</c> to make no change.</param>
    private static void UpdateCampus( AgentToolHelper helper, EventItemOccurrence occurrence, SetOrClear<string> campusIdKey )
    {
        if ( campusIdKey == null )
        {
            return;
        }

        if ( campusIdKey.ClearValue )
        {
            occurrence.Campus = null;
            occurrence.CampusId = null;
        }
        else if ( TryGetReference( helper, campusIdKey.Value, nameof( campusIdKey ), nameof( SystemUtilitySkill.LookupCampuses ), out Campus campus ) )
        {
            occurrence.Campus = campus;
            occurrence.CampusId = campus.Id;
        }
    }

    /// <summary>
    /// Updates the contact person of the occurrence.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="occurrence">The occurrence to update.</param>
    /// <param name="contactPersonIdKey">The new contact person or <c>null</c> to make no change.</param>
    private static void UpdateContactPerson( AgentToolHelper helper, EventItemOccurrence occurrence, SetOrClear<string> contactPersonIdKey )
    {
        if ( contactPersonIdKey == null )
        {
            return;
        }

        if ( contactPersonIdKey.ClearValue )
        {
            occurrence.ContactPersonAlias = null;
            occurrence.ContactPersonAliasId = null;
        }
        else if ( TryGetReference( helper, contactPersonIdKey.Value, nameof( contactPersonIdKey ), nameof( PersonSkill.SearchPerson ), out Rock.Model.Person person ) )
        {
            occurrence.ContactPersonAlias = person.PrimaryAlias;
            occurrence.ContactPersonAliasId = person.PrimaryAliasId;
        }
    }

    /// <summary>
    /// Updates the contact phone number of the occurrence. It is formatted the
    /// same way as the event item occurrence detail block.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="occurrence">The occurrence to update.</param>
    /// <param name="contactPhone">The new phone number or <c>null</c> to make no change.</param>
    private static void UpdateContactPhone( AgentToolHelper helper, EventItemOccurrence occurrence, SetOrClear<string> contactPhone )
    {
        if ( contactPhone == null )
        {
            return;
        }

        if ( contactPhone.ClearValue )
        {
            occurrence.ContactPhone = null;
            return;
        }

        // The format function removes everything except the digits, so a value
        // with none would silently erase the phone number.
        if ( PhoneNumber.CleanNumber( contactPhone.Value ).IsNullOrWhiteSpace() )
        {
            helper.AddError( $"The {nameof( contactPhone )} value '{contactPhone.Value}' is not valid." );
            return;
        }

        occurrence.ContactPhone = PhoneNumber.FormattedNumber( PhoneNumber.DefaultCountryCode(), contactPhone.Value );
    }

    /// <summary>
    /// Saves the occurrence together with its schedule.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="rockContext">The context to save.</param>
    /// <param name="occurrence">The occurrence to save.</param>
    /// <param name="newSchedule">The new schedule or <c>null</c> to leave the existing one exactly as it is.</param>
    private static void SaveOccurrence( AgentToolHelper helper, RockContext rockContext, EventItemOccurrence occurrence, EventOccurrenceSchedule newSchedule )
    {
        // Rock only calculates the next start date when it saves the
        // occurrence, so make sure it is saved even if only the schedule changed.
        occurrence.ModifiedDateTime = RockDateTime.Now;

        rockContext.WrapTransactionIf( () =>
        {
            if ( newSchedule != null && occurrence.Schedule != null )
            {
                // Change the existing row so it is not left behind unused.
                occurrence.Schedule.iCalendarContent = newSchedule.ToICalendarContent();
            }
            else if ( newSchedule != null )
            {
                /*
                    12/16/2026 - CLAUDE

                    The schedule must be saved first. The next start date is
                    calculated while the occurrence is being saved, and that
                    code skips an occurrence that has no ScheduleId yet. If
                    both were saved together then a new occurrence would not
                    have a next start date and would be missing from the
                    calendars until the nightly cleanup job.

                    Reason: EventItemOccurrence.PreSaveChanges() needs the ScheduleId.
                */
                var schedule = new Schedule { iCalendarContent = newSchedule.ToICalendarContent() };

                new ScheduleService( rockContext ).Add( schedule );
                helper.SaveChangesIfNoErrors();

                occurrence.Schedule = schedule;
                occurrence.ScheduleId = schedule.Id;
            }

            if ( occurrence.Id == 0 )
            {
                new EventItemOccurrenceService( rockContext ).Add( occurrence );
            }

            helper.SaveChangesIfNoErrors();

            return !helper.HasErrors;
        } );
    }

    #endregion
}
