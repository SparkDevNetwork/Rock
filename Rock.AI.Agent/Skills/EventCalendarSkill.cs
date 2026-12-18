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

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

using Microsoft.Extensions.Logging;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Entity;
using Rock.AI.Agent.Classes.Skills.EventCalendarSkill;
using Rock.Attribute;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

/// <summary>
/// This skill provides access to finding, reading, creating, and editing the
/// event items on event calendars and their occurrences.
/// </summary>

[Description( "This skill provides access to working with event calendars and event items. It can find and read events, and it can also create and edit events and their occurrences." )]
[AgentUsage( "This skill provides access to working with event calendars and event items. It can find and read events, and it can also create and edit events and their occurrences." )]
[AgentUsage( "An event item describes the event. Each event item occurrence says when and where that event takes place. A new event needs both." )]

[CustomCheckboxListField( "Calendars",
    Description = "The calendars that will be available to work with.",
    ListSource = "SELECT [Guid] AS [Value], [Name] AS [Text] FROM [EventCalendar]",
    IsRequired = false,
    Key = ConfigurationKey.Calendars,
    Order = 0 )]

[AgentSkillGuid( "985a7a4b-a94d-47e8-a056-350aa54f796e" )]
[EntityTypeGuid( "23fc8746-dc29-42ef-9846-0148784b7b8e" )]
internal sealed partial class EventCalendarSkill : AgentSkillComponent
{
    #region Keys

    private static class ConfigurationKey
    {
        public const string Calendars = "Calendars";
    }

    #endregion

    #region Fields

    /// <summary>
    /// The logger for this instance.
    /// </summary>
    private readonly ILogger _logger;

    #endregion

    #region Constructors

    /// <summary>
    /// The constructor for the Event Calendar Skill.
    /// </summary>
    /// <param name="logger">Logger for diagnostics and error reporting.</param>
    public EventCalendarSkill( ILogger<EventCalendarSkill> logger )
    {
        _logger = logger ?? throw new ArgumentNullException( nameof( logger ) );
    }

    #endregion

    #region Methods

    private IEnumerable<EventCalendarCache> GetConfiguredCalendars()
    {
        var groupTypeGuids = ConfigurationValues.GetReadOnlyValueOrDefault( ConfigurationKey.Calendars, string.Empty )
            .SplitDelimitedValues()
            .AsGuidList();

        if ( groupTypeGuids.Count == 0 )
        {
            return [];
        }

        return EventCalendarCache.GetMany( groupTypeGuids, AgentRequestContext.RockContext )
            .Where( gt => gt.IsAuthorized( Authorization.VIEW, AgentRequestContext.CurrentPerson ) );
    }

    /// <summary>
    /// Filters the calendars to the ones the current person can edit.
    /// </summary>
    /// <param name="calendars">The calendars returned by <see cref="GetConfiguredCalendars"/>.</param>
    /// <returns>The calendars the person has EDIT permission on.</returns>
    private List<EventCalendarCache> GetEditableCalendars( IEnumerable<EventCalendarCache> calendars )
    {
        return calendars
            .Where( c => c.IsAuthorized( Authorization.EDIT, AgentRequestContext.CurrentPerson ) )
            .ToList();
    }

    /// <summary>
    /// Determines if the event item is on at least one of the calendars.
    /// </summary>
    /// <param name="eventItem">The event item to check.</param>
    /// <param name="calendars">The calendars to look for.</param>
    /// <returns><c>true</c> if the event item is on one of the calendars; otherwise <c>false</c>.</returns>
    private static bool IsOnCalendar( EventItem eventItem, IEnumerable<EventCalendarCache> calendars )
    {
        return calendars.Any( c => eventItem.EventCalendarItems.Any( eci => eci.EventCalendarId == c.Id ) );
    }

    /// <summary>
    /// Gets an event item that is on one of the calendars. An item that is
    /// only on other calendars gets the same error as one that does not exist.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="eventItemIdKey">The identifier of the event item.</param>
    /// <param name="calendars">The calendars returned by <see cref="GetConfiguredCalendars"/>.</param>
    /// <param name="eventItem">Contains the event item on return or <c>null</c> if it was not found.</param>
    /// <returns><c>true</c> if the event item was found; otherwise <c>false</c>.</returns>
    private bool TryGetEventItem( AgentToolHelper helper, string eventItemIdKey, IEnumerable<EventCalendarCache> calendars, out EventItem eventItem )
    {
        if ( !TryGetReference( helper, eventItemIdKey, nameof( eventItemIdKey ), nameof( ListEventItems ), out eventItem ) )
        {
            return false;
        }

        if ( !IsOnCalendar( eventItem, calendars ) || !CanViewEventItem( eventItem, calendars ) )
        {
            AddReferenceError( helper, eventItemIdKey, nameof( eventItemIdKey ), nameof( ListEventItems ) );
            eventItem = null;

            return false;
        }

        return true;
    }

    /*
        12/17/2026 - CLAUDE

        This copies the rule of the public event block (CanViewEventItem in
        EventItemOccurrenceLava). An event item that is not published, which
        means not both active and approved, is shown only to a person who can
        edit one of its configured calendars. Internal agents are for staff
        and still show every event item, like Rock's internal event blocks.
        The two older occurrence tools apply the same rule.

        Reason: Agents that are not internal must not show unpublished events.
    */

    /// <summary>
    /// Determines if the current person can see the event item. An event item
    /// that is hidden must be treated the same as one that does not exist.
    /// </summary>
    /// <param name="eventItem">The event item to check.</param>
    /// <param name="calendars">The calendars returned by <see cref="GetConfiguredCalendars"/>.</param>
    /// <returns><c>true</c> if the event item can be shown; otherwise <c>false</c>.</returns>
    private bool CanViewEventItem( EventItem eventItem, IEnumerable<EventCalendarCache> calendars )
    {
        var isPublished = eventItem.IsActive && eventItem.IsApproved;

        if ( isPublished || AgentRequestContext.AudienceType == AudienceType.Internal )
        {
            return true;
        }

        return IsOnCalendar( eventItem, GetEditableCalendars( calendars ) );
    }

    /// <summary>
    /// Filters the query to the event items the current person can see. This
    /// is the query form of <see cref="CanViewEventItem"/>.
    /// </summary>
    /// <param name="query">The query to filter.</param>
    /// <param name="calendars">The calendars returned by <see cref="GetConfiguredCalendars"/>.</param>
    /// <returns>The filtered query.</returns>
    private IQueryable<EventItem> WhereCanViewEventItem( IQueryable<EventItem> query, IEnumerable<EventCalendarCache> calendars )
    {
        if ( AgentRequestContext.AudienceType == AudienceType.Internal )
        {
            return query;
        }

        var editableCalendarIds = GetEditableCalendars( calendars )
            .Select( c => c.Id )
            .ToList();

        return query.Where( ei => ( ei.IsActive && ei.IsApproved )
            || ei.EventCalendarItems.Any( eci => editableCalendarIds.Contains( eci.EventCalendarId ) ) );
    }

    /// <summary>
    /// Adds an error if a date or time from the agent has a time zone.
    /// </summary>
    /// <param name="helper">The helper that receives the error.</param>
    /// <param name="dateTime">The value provided by the agent.</param>
    /// <param name="parameterName">The name of the tool parameter.</param>
    private static void AddErrorIfTimeZone( AgentToolHelper helper, DateTime? dateTime, string parameterName )
    {
        /*
            12/17/2026 - CLAUDE

            The tool arguments reach the method as text, and the type converter
            parses them with DateTime.Parse. That changes a value with "Z" or
            an offset to the time zone of the server and marks it Local. The
            text that was sent is gone by then, so the time the agent meant
            can't be found again. A value with no time zone is Unspecified.
            Rock stores the organization's clock time, so anything else is
            refused and the agent is told what to send.

            Reason: A time with a time zone was saved at the wrong hour.
        */
        if ( !dateTime.HasValue || dateTime.Value.Kind == DateTimeKind.Unspecified )
        {
            return;
        }

        helper.AddError( $"The {parameterName} value has a time zone, so it can't be used. Send the organization's local time with no \"Z\" and no offset, for example 2027-09-12T18:00:00." );
    }

    /// <summary>
    /// Removes the time zone from a date and time that goes in a result. The
    /// clock time is kept as it is.
    /// </summary>
    /// <param name="dateTime">The date and time in the organization's time.</param>
    /// <returns>The same clock time with no time zone or <c>null</c> if there was no value.</returns>
    private static DateTime? WithoutTimeZone( DateTime? dateTime )
    {
        /*
            12/17/2026 - CLAUDE

            Values that were just saved are still in memory, and some are marked
            Local, such as RockDateTime.Now and the dates calculated from the
            schedule. The JSON writer then adds the offset of the server, which
            is wrong when the organization is in another time zone. Values read
            from the database have no time zone, which is how the other tools
            return them.

            Reason: Results must show the organization's time without an offset.
        */
        if ( !dateTime.HasValue )
        {
            return null;
        }

        return DateTime.SpecifyKind( dateTime.Value, DateTimeKind.Unspecified );
    }

    /// <summary>
    /// Gets the entity that a tool parameter refers to. If it does not exist,
    /// or the person is not allowed to view it, then an error is added that
    /// names the bad value and the tool that provides good ones.
    /// </summary>
    /// <typeparam name="TEntity">The type of entity to load.</typeparam>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="idKey">The identifier provided by the agent.</param>
    /// <param name="parameterName">The name of the tool parameter.</param>
    /// <param name="lookupToolName">The name of the tool that provides valid values.</param>
    /// <param name="entity">Contains the entity on return or <c>null</c> if it was not found.</param>
    /// <returns><c>true</c> if the entity was found; otherwise <c>false</c>.</returns>
    private static bool TryGetReference<TEntity>( AgentToolHelper helper, string idKey, string parameterName, string lookupToolName, out TEntity entity )
        where TEntity : class, IEntity, new()
    {
        var description = idKey.IsNullOrWhiteSpace() ? parameterName : $"{parameterName} value '{idKey}'";

        if ( helper.TryGetRequiredEntity( idKey, out entity, checkSecurity: true, parameterExpression: description ) )
        {
            return true;
        }

        helper.AddInstructions( $"Call the {lookupToolName} function to get a valid {parameterName} value." );

        return false;
    }

    /// <summary>
    /// Adds the error for a value that does not refer to anything available.
    /// </summary>
    /// <param name="helper">The helper that receives the error.</param>
    /// <param name="idKey">The identifier provided by the agent.</param>
    /// <param name="parameterName">The name of the tool parameter.</param>
    /// <param name="lookupToolName">The name of the tool that provides valid values.</param>
    private static void AddReferenceError( AgentToolHelper helper, string idKey, string parameterName, string lookupToolName )
    {
        helper.AddError( $"The {parameterName} value '{idKey}' is not valid." );
        helper.AddInstructions( $"Call the {lookupToolName} function to get a valid {parameterName} value." );
    }

    /// <summary>
    /// Adds an error for each property value that Rock would refuse to save.
    /// The save does these checks too, but the helper then reports only that
    /// an error occurred, so the agent would not know what to correct.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="entity">The entity that is about to be saved.</param>
    private static void ValidateEntity( AgentToolHelper helper, IEntity entity )
    {
        if ( !entity.IsValid )
        {
            foreach ( var validationResult in entity.ValidationResults )
            {
                helper.AddError( validationResult.ErrorMessage );
            }
        }

        if ( !RockContext.EnableStringValidation )
        {
            return;
        }

        try
        {
            StringValueValidator.ValidateAllStrings( entity );
        }
        catch ( PropertyValidationException ex )
        {
            helper.AddError( ex.Message );
        }
    }

    /// <summary>
    /// Creates the full result for an event item. Only the calendars that the
    /// agent and the person have access to are named.
    /// </summary>
    /// <param name="eventItem">The event item to describe.</param>
    /// <param name="calendars">The calendars returned by <see cref="GetConfiguredCalendars"/>.</param>
    /// <returns>The result object, without any occurrences.</returns>
    private static EventItemResult GetEventItemResult( EventItem eventItem, IEnumerable<EventCalendarCache> calendars )
    {
        var calendarIds = eventItem.EventCalendarItems
            .Select( eci => eci.EventCalendarId )
            .Distinct()
            .ToList();

        var calendarResults = calendars
            .Where( c => calendarIds.Contains( c.Id ) )
            .Select( c => KeyNameResult.FromCache( c ) )
            .OrderBy( c => c.Name )
            .ToList();

        var otherCalendarCount = calendarIds.Count - calendarResults.Count;

        return new EventItemResult
        {
            Id = eventItem.Id,
            Guid = eventItem.Guid,
            Name = eventItem.Name,
            Summary = eventItem.Summary,
            Description = eventItem.Description,
            DetailsUrl = eventItem.DetailsUrl,
            IsActive = eventItem.IsActive,
            IsApproved = eventItem.IsApproved,
            ApprovedByPerson = PersonResult.NameOnly( eventItem.ApprovedByPersonAlias ),
            ApprovedOnDateTime = WithoutTimeZone( eventItem.ApprovedOnDateTime ),
            Audiences = eventItem.EventItemAudiences
                .Select( a => KeyNameResult.FromCache( DefinedValueCache.Get( a.DefinedValueId ) ) )
                .Where( a => a != null )
                .OrderBy( a => a.Name )
                .ToList(),
            Calendars = calendarResults,
            OtherCalendarCount = otherCalendarCount > 0 ? otherCalendarCount : null
        };
    }

    /// <summary>
    /// Creates the result for an occurrence, without the event item.
    /// </summary>
    /// <param name="occurrence">The occurrence to describe.</param>
    /// <returns>The result object.</returns>
    private static EventItemOccurrenceResult GetOccurrenceResult( EventItemOccurrence occurrence )
    {
        var campus = occurrence.CampusId.HasValue
            ? CampusCache.Get( occurrence.CampusId.Value )
            : null;

        return new EventItemOccurrenceResult
        {
            Id = occurrence.Id,
            Guid = occurrence.Guid,
            NextStartDateTime = WithoutTimeZone( occurrence.NextStartDateTime ),
            Campus = campus != null
                ? new CampusResult
                {
                    Id = campus.Id,
                    Guid = campus.Guid,
                    Name = campus.Name
                }
                : null,
            LocationDescription = occurrence.Location,
            ScheduleDescription = occurrence.Schedule?.ToFriendlyScheduleText( true ),
            ScheduleStartDate = WithoutTimeZone( occurrence.Schedule?.EffectiveStartDate ),
            ScheduleEndDate = WithoutTimeZone( occurrence.Schedule?.EffectiveEndDate ),
            ContactPerson = PersonResult.NameOnly( occurrence.ContactPersonAlias ),
            ContactPhoneNumber = occurrence.ContactPhone,
            ContactEmail = occurrence.ContactEmail,
            Note = occurrence.Note
        };
    }

    #endregion
}
