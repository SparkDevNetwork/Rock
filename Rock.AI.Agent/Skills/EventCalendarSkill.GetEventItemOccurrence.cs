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

using System.Collections.Generic;
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Entity;
using Rock.AI.Agent.Classes.Skills.EventCalendarSkill;
using Rock.AI.Agent.Classes.Skills.EventRegistrationSkill;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class EventCalendarSkill
{
    #region Tool(s)

    [Description( "Retrieves the details of a event item occurrence." )]
    [AgentPurpose( "Retrieves the details of a event item occurrence." )]
    [AgentToolGuid( "688fa8b0-100d-4eee-b10c-a77a743fe8da" )]
    public AgentToolResult GetEventItemOccurrence( string eventItemOccurrenceIdKey )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );
        var configuredCalendars = GetConfiguredCalendars().ToList();

        var eventItemOccurrence = helper.GetRequiredEntity<EventItemOccurrence>( eventItemOccurrenceIdKey, checkSecurity: true );

        if ( eventItemOccurrence != null && !IsOccurrenceAvailable( eventItemOccurrence.EventItem, configuredCalendars ) )
        {
            helper.AddError( "That event item occurrence is not available." );
        }

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        // Don't use the navigation property to get the linkages. It will not
        // eager load the related entities which would cause additional queries
        // to be executed for each linkage. Instead, query the linkages
        // directly and include the related entities.
        var linkages = new EventItemOccurrenceGroupMapService( AgentRequestContext.RockContext ).Queryable()
            .Include( a => a.Group )
            .Include( a => a.RegistrationInstance )
            .Where( l => l.EventItemOccurrenceId == eventItemOccurrence.Id )
            .ToList();

        // Get the linkage result objects. We intentionally do not check
        // security on the related entities. All we are exposing is the name
        // and id of the related entities. The user will still need to have
        // security to view the details of those entities.
        var linkageResults = linkages
            .Select( ri => new RegistrationInstanceLinkageResult
            {
                Group = ri.Group != null
                    ? new KeyNameResult( ri.Group.Id, ri.Group.Name )
                    : null,
                RegistrationInstance = ri.RegistrationInstance != null
                    ? new KeyNameResult( ri.RegistrationInstance.Id, ri.RegistrationInstance.Name )
                    : null,
            } )
            .ToList();

        // Only name the calendars the agent is set up for and the person can
        // view. The other calendars are only counted so their names are not
        // disclosed.
        var eventCalendarIds = eventItemOccurrence.EventItem.EventCalendarItems
            .Select( eci => eci.EventCalendarId )
            .Distinct()
            .ToList();

        var calendarResults = configuredCalendars
            .Where( c => eventCalendarIds.Contains( c.Id ) )
            .Select( c => KeyNameResult.FromCache( c ) )
            .OrderBy( c => c.Name )
            .ToList();

        var otherCalendarCount = eventCalendarIds.Count - calendarResults.Count;

        var result = new EventItemOccurrenceResult
        {
            Id = eventItemOccurrence.Id,
            Guid = eventItemOccurrence.Guid,
            EventItem = new EventItemResult
            {
                Id = eventItemOccurrence.EventItemId,
                Name = eventItemOccurrence.EventItem.Name,
                ApprovedByPerson = PersonResult.NameOnly( eventItemOccurrence.EventItem.ApprovedByPersonAlias ),
                Audiences = eventItemOccurrence.EventItem.EventItemAudiences.Select( a => new KeyNameResult( a.DefinedValue.Id, a.DefinedValue.Value ) ).ToList(),
                Calendars = calendarResults,
                OtherCalendarCount = otherCalendarCount > 0 ? otherCalendarCount : null,
                IsApproved = eventItemOccurrence.EventItem.IsApproved,
                Summary = eventItemOccurrence.EventItem.Summary,
            },
            Campus = eventItemOccurrence.CampusId.HasValue
                ? new CampusResult
                {
                    Id = eventItemOccurrence.Campus.Id,
                    Name = eventItemOccurrence.Campus.Name,
                }
                : null,
            ContactEmail = eventItemOccurrence.ContactEmail,
            ContactPerson = PersonResult.NameOnly( eventItemOccurrence.ContactPersonAlias ),
            ContactPhoneNumber = eventItemOccurrence.ContactPhone,
            LocationDescription = eventItemOccurrence.Location,
            NextStartDateTime = eventItemOccurrence.NextStartDateTime,
            ScheduleDescription = eventItemOccurrence.Schedule.Description,
            Linkages = linkageResults,
            AttributeValues = eventItemOccurrence.GetAttributeValueResults( AgentRequestContext ).ToList(),
        };

        return Success( result );
    }

    #endregion

    #region Methods

    /// <summary>
    /// Determines if an occurrence of the event item can be shown to the
    /// current person. The event item must be on one of the configured
    /// calendars. For an agent that is not internal, an event item that is not
    /// published can only be shown to a person who can edit one of its
    /// configured calendars.
    /// </summary>
    /// <param name="eventItem">The event item of the occurrence.</param>
    /// <param name="configuredCalendars">The calendars returned by <see cref="GetConfiguredCalendars"/>.</param>
    /// <returns><c>true</c> if the occurrence can be shown; otherwise <c>false</c>.</returns>
    private bool IsOccurrenceAvailable( EventItem eventItem, List<EventCalendarCache> configuredCalendars )
    {
        var eventCalendars = configuredCalendars
            .Where( c => eventItem.EventCalendarItems.Any( eci => eci.EventCalendarId == c.Id ) )
            .ToList();

        if ( !eventCalendars.Any() )
        {
            return false;
        }

        var isPublished = eventItem.IsActive && eventItem.IsApproved;

        if ( isPublished || AgentRequestContext.AudienceType == AudienceType.Internal )
        {
            return true;
        }

        /*
            12/17/26 - CLAUDE

            This copies the rule of the public event block (CanViewEventItem in
            EventItemOccurrenceLava). An event that is not active and approved
            is shown only to a person who can edit one of its configured
            calendars. Internal agents are for staff and still show every event.

            Reason: Agents that are not internal must not show unpublished events.
        */
        return eventCalendars.Any( c => c.IsAuthorized( Authorization.EDIT, AgentRequestContext.CurrentPerson ) );
    }

    #endregion
}
