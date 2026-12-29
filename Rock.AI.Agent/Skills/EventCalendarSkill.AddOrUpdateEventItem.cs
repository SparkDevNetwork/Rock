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
using System.ComponentModel;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes;
using Rock.AI.Agent.Classes.Common;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Tasks;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class EventCalendarSkill
{
    #region Tool(s)

    /*
        12/16/2026 - CLAUDE

        This tool does not read or write attribute values. Never call
        SaveAttributeValues() on the event item, not even through
        AgentToolHelper.SetAttributeValues(). An event item inherits the
        attributes of its calendars, but the values belong to the
        EventCalendarItem rows. Saving them through the event item writes the
        values to the wrong rows.

        Reason: Saving event item attributes corrupts calendar item values.
        https://github.com/SparkDevNetwork/Rock/issues/6962
    */

    [Description( "Adds a new event item or updates an existing one. An event item describes the event. Call the AddOrUpdateEventItemOccurrence function to set when and where it takes place." )]
    [AgentToolGuid( "06D39CBD-3E8D-499F-AA4D-DA82D7524A5D" )]
    [AgentToolPrerequisite( "Before adding an event item, call the ListEventItems function to make sure it does not already exist." )]
    [AgentToolPrerequisite( "Call the LookupEventCalendars function to get the calendarIdKeys." )]
    [AgentToolPrerequisite( "Call the LookupEventAudiences function to get the audienceValueIdKeys." )]
    public AgentToolResult AddOrUpdateEventItem(
        [Description( "Required when editing an existing event item." )]
        string eventItemIdKey = null,

        [Description( "Required when adding a new event item. Maximum of 100 characters." )]
        string name = null,

        [Description( "A short plain text summary of the event." )]
        SetOrClear<string> summary = null,

        [Description( "The full description of the event. May contain basic HTML." )]
        SetOrClear<string> description = null,

        [Description( "Required when adding a new event item. When editing, this is the full list of calendars the event item should be on, so include the calendars it should stay on. Leave null to make no change." )]
        List<string> calendarIdKeys = null,

        [Description( "The full list of audiences for the event item, so include the audiences it should keep. Use an empty list to remove all audiences. Leave null to make no change." )]
        List<string> audienceValueIdKeys = null,

        [Description( "The URL of a page with more details about the event. Maximum of 200 characters." )]
        SetOrClear<string> detailsUrl = null,

        [Description( "Set to false to retire the event item. New event items are active by default." )]
        bool? isActive = null )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );
        var calendars = GetConfiguredCalendars().ToList();
        var editableCalendars = GetEditableCalendars( calendars );
        var isNew = eventItemIdKey.IsNullOrWhiteSpace();

        EventItem eventItem;

        if ( isNew )
        {
#if NET
            eventItem = rockContext.Set<EventItem>().CreateProxy();
#else
            eventItem = rockContext.Set<EventItem>().Create();
#endif

            if ( name.IsNullOrWhiteSpace() )
            {
                helper.AddError( $"You must provide a {nameof( name )} to add a new event item or an {nameof( eventItemIdKey )} to update an existing one." );
            }
        }
        else if ( !TryGetEventItem( helper, eventItemIdKey, calendars, out eventItem ) )
        {
            return helper.ErrorResult;
        }
        else if ( !IsOnCalendar( eventItem, editableCalendars ) )
        {
            helper.AddError( "You are not authorized to edit this event item." );
            return helper.ErrorResult;
        }

        if ( calendarIdKeys?.Count == 0 || ( isNew && calendarIdKeys == null ) )
        {
            helper.AddError( $"An event item must be on at least one calendar. Provide at least one value in {nameof( calendarIdKeys )}. To retire an event item, set {nameof( isActive )} to false instead." );
            helper.AddInstructions( $"Call the {nameof( LookupEventCalendars )} function to get a valid {nameof( calendarIdKeys )} value." );
        }

        // Check every reference before anything is changed so that the agent
        // gets all of the errors at one time.
        var selectedCalendars = GetSelectedCalendars( helper, eventItem, calendarIdKeys, calendars, editableCalendars );
        var selectedAudiences = GetSelectedAudiences( helper, eventItem, audienceValueIdKeys );

        ValidateDetailsUrl( helper, detailsUrl );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        if ( calendarIdKeys != null )
        {
            UpdateCalendars( rockContext, eventItem, selectedCalendars, editableCalendars );
        }

        if ( audienceValueIdKeys != null )
        {
            UpdateAudiences( rockContext, eventItem, selectedAudiences );
        }

        helper.UpdateProperty( eventItem, ei => ei.Name, name );
        helper.UpdateProperty( eventItem, ei => ei.Summary, summary );
        helper.UpdateProperty( eventItem, ei => ei.Description, description );
        helper.UpdateProperty( eventItem, ei => ei.DetailsUrl, detailsUrl );
        helper.UpdateProperty( eventItem, ei => ei.IsActive, isActive );

        if ( isNew )
        {
            ApproveIfAuthorized( eventItem, selectedCalendars );
        }

        ValidateEntity( helper, eventItem );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        if ( isNew )
        {
            new EventItemService( rockContext ).Add( eventItem );
        }

        helper.SaveChangesIfNoErrors();

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        SendContentCollectionMessage( eventItem.Id );

        var result = Success( GetEventItemResult( eventItem, calendars ) )
            .WithHistoryContent( new KeyNameResult( eventItem.Id, eventItem.Guid, eventItem.Name ) )
            .WithInstructions( $"The event item has been {( isNew ? "created" : "updated" )}." )
            .WithInstructions( GetApprovalInstructions( eventItem ) );

        if ( isNew )
        {
            result.WithInstructions( $"The event item has no dates yet. Call the {nameof( AddOrUpdateEventItemOccurrence )} function to set when and where it takes place." );
        }

        var keptCalendarNames = GetKeptCalendarNames( eventItem, calendarIdKeys, selectedCalendars, calendars );

        if ( keptCalendarNames.Any() )
        {
            result.WithInstructions( $"The person is not authorized to remove the event item from these calendars, so it is still on them: {keptCalendarNames.AsDelimited( ", " )}." );
        }

        return result;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets the calendars the agent asked for. An error is added for each one
    /// that is not available or that the person can't add the event item to.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="eventItem">The event item that is being added or updated.</param>
    /// <param name="calendarIdKeys">The identifiers provided by the agent.</param>
    /// <param name="calendars">The configured calendars the person can view.</param>
    /// <param name="editableCalendars">The configured calendars the person can edit.</param>
    /// <returns>The selected calendars.</returns>
    private static List<EventCalendarCache> GetSelectedCalendars( AgentToolHelper helper, EventItem eventItem, List<string> calendarIdKeys, List<EventCalendarCache> calendars, List<EventCalendarCache> editableCalendars )
    {
        var selectedCalendars = new List<EventCalendarCache>();

        foreach ( var calendarIdKey in calendarIdKeys ?? [] )
        {
            var calendarId = IdHasher.Instance.GetId( calendarIdKey );
            var calendar = calendars.FirstOrDefault( c => c.Id == calendarId );

            if ( calendar == null )
            {
                AddReferenceError( helper, calendarIdKey, nameof( calendarIdKeys ), nameof( LookupEventCalendars ) );
                continue;
            }

            // Naming a calendar the event item is already on is not a change,
            // so it does not need EDIT permission.
            if ( !editableCalendars.Contains( calendar ) && !IsOnCalendar( eventItem, [calendar] ) )
            {
                helper.AddError( $"You are not authorized to add event items to the '{calendar.Name}' calendar." );
                continue;
            }

            selectedCalendars.Add( calendar );
        }

        return selectedCalendars;
    }

    /// <summary>
    /// Gets the audiences the agent asked for. An error is added for each one
    /// that is not a value of the audience defined type.
    /// </summary>
    /// <param name="helper">The helper that receives any errors.</param>
    /// <param name="eventItem">The event item that is being added or updated.</param>
    /// <param name="audienceValueIdKeys">The identifiers provided by the agent.</param>
    /// <returns>The selected audiences.</returns>
    private static List<DefinedValueCache> GetSelectedAudiences( AgentToolHelper helper, EventItem eventItem, List<string> audienceValueIdKeys )
    {
        var selectedAudiences = new List<DefinedValueCache>();
        var audiences = DefinedTypeCache.Get( SystemGuid.DefinedType.MARKETING_CAMPAIGN_AUDIENCE_TYPE.AsGuid() )?.DefinedValues ?? [];

        foreach ( var audienceValueIdKey in audienceValueIdKeys ?? [] )
        {
            var audienceId = IdHasher.Instance.GetId( audienceValueIdKey );
            var audience = audiences.FirstOrDefault( dv => dv.Id == audienceId );

            // An inactive audience can be kept but it can't be added.
            if ( audience == null || ( !audience.IsActive && !eventItem.EventItemAudiences.Any( a => a.DefinedValueId == audience.Id ) ) )
            {
                AddReferenceError( helper, audienceValueIdKey, nameof( audienceValueIdKeys ), nameof( LookupEventAudiences ) );
                continue;
            }

            selectedAudiences.Add( audience );
        }

        return selectedAudiences;
    }

    /// <summary>
    /// Adds an error if the details URL is not a web link.
    /// </summary>
    /// <param name="helper">The helper that receives the error.</param>
    /// <param name="detailsUrl">The new details URL or <c>null</c> to make no change.</param>
    private static void ValidateDetailsUrl( AgentToolHelper helper, SetOrClear<string> detailsUrl )
    {
        if ( detailsUrl == null || detailsUrl.ClearValue || detailsUrl.Value.IsNullOrWhiteSpace() )
        {
            return;
        }

        /*
            12/17/2026 - CLAUDE

            Rock's calendar templates put this value in a link with no escape,
            and the string validation does not catch a bare "javascript:" link.
            So only a web address or a page on this site is allowed. Browsers
            ignore spaces at the start of a link, so the check does too.

            Reason: A details link must not be able to run script.
        */
        var url = detailsUrl.Value.Trim();
        var isWebLink = url.StartsWith( "http://", StringComparison.OrdinalIgnoreCase )
            || url.StartsWith( "https://", StringComparison.OrdinalIgnoreCase )
            || url.StartsWith( "/" );

        if ( !isWebLink )
        {
            helper.AddError( $"The {nameof( detailsUrl )} value is not allowed. It must be a web address that starts with http:// or https://, or a page on this site that starts with /." );
        }
    }

    /// <summary>
    /// Adds and removes the calendars of the event item so it matches the
    /// selected calendars. Only calendars that the person can edit are ever
    /// removed. The event item stays on all other calendars.
    /// </summary>
    /// <param name="rockContext">The context used to delete the removed rows.</param>
    /// <param name="eventItem">The event item to update.</param>
    /// <param name="selectedCalendars">The calendars the event item should be on.</param>
    /// <param name="editableCalendars">The configured calendars the person can edit.</param>
    private static void UpdateCalendars( RockContext rockContext, EventItem eventItem, List<EventCalendarCache> selectedCalendars, List<EventCalendarCache> editableCalendars )
    {
        var eventCalendarItemService = new EventCalendarItemService( rockContext );
        var removedCalendarIds = editableCalendars.Except( selectedCalendars ).Select( c => c.Id ).ToList();

        foreach ( var eventCalendarItem in eventItem.EventCalendarItems.Where( eci => removedCalendarIds.Contains( eci.EventCalendarId ) ).ToList() )
        {
            eventItem.EventCalendarItems.Remove( eventCalendarItem );
            eventCalendarItemService.Delete( eventCalendarItem );
        }

        foreach ( var calendar in selectedCalendars.Where( c => !IsOnCalendar( eventItem, [c] ) ) )
        {
            eventItem.EventCalendarItems.Add( new EventCalendarItem { EventCalendarId = calendar.Id } );
        }
    }

    /// <summary>
    /// Adds and removes the audiences of the event item so it matches the
    /// selected audiences.
    /// </summary>
    /// <param name="rockContext">The context used to delete the removed rows.</param>
    /// <param name="eventItem">The event item to update.</param>
    /// <param name="selectedAudiences">The audiences the event item should have.</param>
    private static void UpdateAudiences( RockContext rockContext, EventItem eventItem, List<DefinedValueCache> selectedAudiences )
    {
        var eventItemAudienceService = new EventItemAudienceService( rockContext );
        var selectedAudienceIds = selectedAudiences.Select( a => a.Id ).ToList();

        foreach ( var eventItemAudience in eventItem.EventItemAudiences.Where( a => !selectedAudienceIds.Contains( a.DefinedValueId ) ).ToList() )
        {
            eventItem.EventItemAudiences.Remove( eventItemAudience );
            eventItemAudienceService.Delete( eventItemAudience );
        }

        foreach ( var audienceId in selectedAudienceIds.Distinct() )
        {
            if ( !eventItem.EventItemAudiences.Any( a => a.DefinedValueId == audienceId ) )
            {
                eventItem.EventItemAudiences.Add( new EventItemAudience { DefinedValueId = audienceId } );
            }
        }
    }

    /// <summary>
    /// Approves a new event item if the current person is allowed to approve
    /// it on every calendar that it is on.
    /// </summary>
    /// <param name="eventItem">The new event item.</param>
    /// <param name="calendars">The calendars the event item is on.</param>
    private void ApproveIfAuthorized( EventItem eventItem, List<EventCalendarCache> calendars )
    {
        /*
            12/16/2026 - CLAUDE

            This is stricter than the event item detail block on purpose. The
            block only checks the calendar that the page was opened from. The
            approval applies to the whole item, so a person who can approve on
            one small calendar could publish the item to every other calendar
            it is on. An agent request has no page calendar to check, so the
            person must be able to approve on every calendar the item is on.

            An update never changes the approval. Someone who can approve does
            that in Rock.

            Reason: An agent must not approve for a calendar the person can't approve on.
        */
        var currentPerson = AgentRequestContext.CurrentPerson;
        var isApprover = currentPerson?.PrimaryAliasId != null
            && calendars.All( c => c.IsAuthorized( Authorization.APPROVE, currentPerson )
                || c.IsAuthorized( Authorization.ADMINISTRATE, currentPerson ) );

        if ( !isApprover )
        {
            return;
        }

        eventItem.IsApproved = true;
        eventItem.ApprovedByPersonAliasId = currentPerson.PrimaryAliasId;
        eventItem.ApprovedOnDateTime = RockDateTime.Now;
    }

    /// <summary>
    /// Gets the text that tells the agent whether the event item is approved.
    /// </summary>
    /// <param name="eventItem">The event item to describe.</param>
    /// <returns>The instructions for the agent.</returns>
    private static string GetApprovalInstructions( EventItem eventItem )
    {
        return eventItem.IsApproved
            ? "The event item is approved."
            : "The event item is not approved yet. Tell the person that someone with approval rights still needs to approve it in Rock.";
    }

    /// <summary>
    /// Gets the names of the calendars that the agent left out of the list
    /// but that the event item is still on because the person can't edit them.
    /// </summary>
    /// <param name="eventItem">The event item that was updated.</param>
    /// <param name="calendarIdKeys">The identifiers provided by the agent.</param>
    /// <param name="selectedCalendars">The calendars the agent asked for.</param>
    /// <param name="calendars">The configured calendars the person can view.</param>
    /// <returns>The names of the calendars, which are all calendars the person can view.</returns>
    private static List<string> GetKeptCalendarNames( EventItem eventItem, List<string> calendarIdKeys, List<EventCalendarCache> selectedCalendars, List<EventCalendarCache> calendars )
    {
        if ( calendarIdKeys == null )
        {
            return [];
        }

        return calendars
            .Except( selectedCalendars )
            .Where( c => IsOnCalendar( eventItem, [c] ) )
            .Select( c => c.Name )
            .ToList();
    }

    /// <summary>
    /// Tells Rock to update the event item in the content collections it is
    /// part of. The event blocks send the same message after they save.
    /// </summary>
    /// <param name="eventItemId">The identifier of the event item.</param>
    private static void SendContentCollectionMessage( int eventItemId )
    {
        new ProcessContentCollectionDocument.Message
        {
            EntityTypeId = EntityTypeCache.GetId<EventItem>().Value,
            EntityId = eventItemId
        }.Send();
    }

    #endregion
}
