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

using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.EventCalendarSkill;
using Rock.Data;
using Rock.Model;
using Rock.SystemGuid;
using Rock.Utility;

namespace Rock.AI.Agent.Skills;

internal sealed partial class EventCalendarSkill
{
    #region Tool(s)

    [Description( "Retrieves a list of event items by name, including event items that have no upcoming dates. To find events by date use the ListEventItemOccurrences function." )]
    [AgentToolGuid( "F935E4EA-BB56-4AF9-B6CA-B3CFB8A0804E" )]
    public AgentToolResult ListEventItems(
        string partialName = null,
        string eventCalendarIdKey = null,

        [Description( "Set to true to also include event items that have been retired by making them inactive." )]
        bool includeInactive = false,

        string cursor = null )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );
        var calendars = GetConfiguredCalendars().ToList();
        var searchCalendars = calendars;

        if ( eventCalendarIdKey.IsNotNullOrWhiteSpace() )
        {
            var eventCalendarId = IdHasher.Instance.GetId( eventCalendarIdKey );

            searchCalendars = calendars.Where( c => c.Id == eventCalendarId ).ToList();

            if ( searchCalendars.Count == 0 )
            {
                AddReferenceError( helper, eventCalendarIdKey, nameof( eventCalendarIdKey ), nameof( LookupEventCalendars ) );
                return helper.ErrorResult;
            }
        }

        var searchCalendarIds = searchCalendars.Select( c => c.Id ).ToList();

        var query = new EventItemService( AgentRequestContext.RockContext )
            .Queryable()
            .Include( ei => ei.EventCalendarItems )
            .Where( ei => ei.EventCalendarItems.Any( eci => searchCalendarIds.Contains( eci.EventCalendarId ) ) );

        if ( partialName.IsNotNullOrWhiteSpace() )
        {
            query = query.Where( ei => ei.Name.Contains( partialName ) );
        }

        if ( !includeInactive )
        {
            query = query.Where( ei => ei.IsActive );
        }

        // This also applies when inactive event items are included.
        query = WhereCanViewEventItem( query, calendars );

        var paginator = new CursorPaginator<EventItem>( AgentRequestContext.CurrentPerson, qry => qry
            .OrderBy( ei => ei.Name )
            .ThenBy( ei => ei.Id ) );

        var cursorPage = helper.GetCursorPaginatedItems( query, paginator, cursor );

        if ( !cursorPage.Items.Any() )
        {
            helper.AddInstructions( partialName.IsNotNullOrWhiteSpace()
                ? $"No event items were found with a name that contains '{partialName}'."
                : "No event items were found." );

            if ( !includeInactive )
            {
                helper.AddInstructions( $"Inactive event items were not searched. Set {nameof( includeInactive )} to true to search them." );
            }
        }

        var resultPage = cursorPage.WithItems( cursorPage.Items
            .Select( ei => new EventItemResult
            {
                Id = ei.Id,
                Guid = ei.Guid,
                Name = ei.Name,
                Summary = ei.Summary,
                IsActive = ei.IsActive,
                IsApproved = ei.IsApproved,
                Calendars = calendars
                    .Where( c => ei.EventCalendarItems.Any( eci => eci.EventCalendarId == c.Id ) )
                    .Select( c => KeyNameResult.FromCache( c ) )
                    .ToList()
            } )
            .ToList() );

        var historyResultPage = cursorPage.WithItems( cursorPage.Items
            .Select( ei => new KeyNameResult( ei.Id, ei.Guid, ei.Name ) )
            .ToList() );

        return helper.GetPaginatedResult( resultPage, historyResultPage );
    }

    #endregion
}
