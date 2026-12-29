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
using System.Data.Entity;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class EventCalendarSkill
{
    #region Constants

    /// <summary>
    /// The most occurrences that <see cref="GetEventItem"/> will return. If
    /// there are more then the agent is told to provide a date range.
    /// </summary>
    private const int MaxEventItemOccurrences = 100;

    #endregion

    #region Tool(s)

    [Description( "Retrieves the full details of an event item, including its calendars, its audiences, and all of its past and future occurrences." )]
    [AgentToolGuid( "D694F97E-9132-49E5-8A42-54312C0100FD" )]
    [AgentToolPrerequisite( "Call the ListEventItems function to get the eventItemIdKey." )]
    public AgentToolResult GetEventItem(
        string eventItemIdKey,

        [Description( "Only include the occurrences with a schedule that ends on or after this date. Not needed unless there are too many occurrences." )]
        DateTime? startDate = null,

        [Description( "Only include the occurrences with a schedule that starts on or before this date. Not needed unless there are too many occurrences." )]
        DateTime? endDate = null )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );
        var calendars = GetConfiguredCalendars().ToList();

        AddErrorIfTimeZone( helper, startDate, nameof( startDate ) );
        AddErrorIfTimeZone( helper, endDate, nameof( endDate ) );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        if ( !TryGetEventItem( helper, eventItemIdKey, calendars, out var eventItem ) )
        {
            return helper.ErrorResult;
        }

        var occurrenceQuery = GetEventItemOccurrenceQuery( eventItem.Id, startDate, endDate );
        var occurrenceCount = occurrenceQuery.Count();

        if ( occurrenceCount > MaxEventItemOccurrences )
        {
            helper.AddError( $"The event item has {occurrenceCount} occurrences that match, which is too many to return. Provide a smaller range with {nameof( startDate )} and {nameof( endDate )}." );
            return helper.ErrorResult;
        }

        var result = GetEventItemResult( eventItem, calendars );

        result.Occurrences = occurrenceQuery
            .Include( eio => eio.Schedule )
            .Include( eio => eio.ContactPersonAlias.Person )
            .ToList()
            .Where( eio => eio.IsAuthorized( Authorization.VIEW, AgentRequestContext.CurrentPerson ) )
            .OrderBy( eio => eio.Schedule?.EffectiveStartDate )
            .ThenBy( eio => eio.Id )
            .Select( eio => GetOccurrenceResult( eio ) )
            .ToList();

        return startDate.HasValue || endDate.HasValue
            ? Success( result ).WithInstructions( "Only the occurrences in the requested date range are included." )
            : Success( result );
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets the query for the occurrences of an event item. An occurrence that
    /// has no schedule dates is always included so it can be found and fixed.
    /// </summary>
    /// <param name="eventItemId">The identifier of the event item.</param>
    /// <param name="startDate">Excludes schedules that end before this date.</param>
    /// <param name="endDate">Excludes schedules that start after this date.</param>
    /// <returns>The query for the occurrences.</returns>
    private IQueryable<EventItemOccurrence> GetEventItemOccurrenceQuery( int eventItemId, DateTime? startDate, DateTime? endDate )
    {
        var query = new EventItemOccurrenceService( AgentRequestContext.RockContext )
            .Queryable()
            .Where( eio => eio.EventItemId == eventItemId );

        if ( startDate.HasValue )
        {
            var firstDate = startDate.Value.Date;

            query = query.Where( eio => eio.Schedule.EffectiveEndDate == null || eio.Schedule.EffectiveEndDate >= firstDate );
        }

        if ( endDate.HasValue )
        {
            var lastDate = endDate.Value.Date;

            query = query.Where( eio => eio.Schedule.EffectiveStartDate == null || eio.Schedule.EffectiveStartDate <= lastDate );
        }

        return query;
    }

    #endregion
}
