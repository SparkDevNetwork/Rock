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
using System.Data.Entity;
using System.Linq;

using Rock.Attribute;
using Rock.Constants;
using Rock.Data;
using Rock.Enums.Controls;
using Rock.Model;
using Rock.Obsidian.UI;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Rsvp.RsvpList;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Blocks.Rsvp
{
    /// <summary>
    /// Displays a list of RSVPs.
    /// </summary>

    [DisplayName( "Rsvp List" )]
    [Category( "RSVP" )]
    [Description( "Displays a list of RSVPs." )]
    [IconCssClass( "fa fa-list" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    [LinkedPage( "RSVP Detail Page",
        Description = "The page that will show the rsvp details.",
        Key = AttributeKey.RSVPDetailPage,
        DefaultValue = Rock.SystemGuid.Page.GROUP_RSVP_DETAIL )]

    [Rock.SystemGuid.EntityTypeGuid( "1ef2847c-137d-41f2-80b3-d4aa8d9f7790" )]
    // WAS [Rock.SystemGuid.BlockTypeGuid( "57189fa8-ab29-4a66-8c52-392dff6cb91a" )]
    [Rock.SystemGuid.BlockTypeGuid( Rock.SystemGuid.BlockType.RSVP_LIST )]
    [CustomizedGrid]
    public class RsvpList : RockListBlockType<RsvpListBag>, IBreadCrumbBlock
    {
        #region Keys

        private static class AttributeKey
        {
            public const string RSVPDetailPage = "RSVPDetailPage";
        }

        private static class NavigationUrlKey
        {
            public const string DetailPage = "DetailPage";
        }

        private static class PreferenceKey
        {
            public const string FilterDateRange = "filter-date";
            public const string FilterLocationId = "filter-location-id";
        }

        private static class PageParameterKey
        {
            public const string GroupId = "GroupId";
        }

        #endregion Keys

        #region Fields

        /// <summary>
        /// The Short Link attributes that are configured to show on the grid.
        /// </summary>
        private readonly Lazy<List<AttributeCache>> _gridAttributes = new Lazy<List<AttributeCache>>( BuildGridAttributes );

        private PersonPreferenceCollection _personPreferences;

        #endregion

        #region Properties

        public PersonPreferenceCollection PersonPreferences
        {
            get
            {
                if ( _personPreferences == null )
                {
                    _personPreferences = this.GetBlockPersonPreferences();
                }

                return _personPreferences;
            }
        }

        private SlidingDateRangeBag FilterDateRange => PersonPreferences
            .GetValue( PreferenceKey.FilterDateRange )
            .ToSlidingDateRangeBagOrNull();

        private int? FilterLocationId => PersonPreferences
            .GetValue( PreferenceKey.FilterLocationId )
            .AsIntegerOrNull();

        #endregion

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = new ListBlockBox<RsvpListOptionsBag>();
            var builder = GetGridBuilder();

            box.IsAddEnabled = GetIsAddEnabled();
            box.IsDeleteEnabled = false;
            box.ExpectedRowCount = null;
            box.NavigationUrls = GetBoxNavigationUrls();
            box.Options = GetBoxOptions();
            box.GridDefinition = builder.BuildDefinition();

            return box;
        }

        /// <summary>
        /// Gets the box options required for the component to render the list.
        /// </summary>
        /// <returns>The options that provide additional details to the block.</returns>
        private RsvpListOptionsBag GetBoxOptions()
        {
            var options = new RsvpListOptionsBag
            {
                Locations = new List<ListItemBag>()
            };

            var group = GetViewableGroup( RockContext );

            if ( group == null )
            {
                return options;
            }

            var groupLocationQry = new GroupLocationService( RockContext )
                .Queryable()
                .Where( gl => gl.GroupId == group.Id )
                .AsNoTracking();

            // Populate location options.
            var locationIds = groupLocationQry.Select( gl => gl.LocationId ).ToList();
            var locations = new LocationService( RockContext )
                .Queryable()
                .Where( l => locationIds.Contains( l.Id ) )
                .AsNoTracking()
                .ToList();

            foreach ( var location in locations )
            {
                var name = location.IsNamedLocation ? location.Name : location.EntityStringValue;
                options.Locations.Add( new ListItemBag { Text = name, Value = location.Id.ToString() } );
            }

            return options;
        }

        /// <inheritdoc/>
        public BreadCrumbResult GetBreadCrumbs( PageReference pageReference )
        {
            var groupId = pageReference.GetPageParameter( PageParameterKey.GroupId );
            var group = new GroupService( RockContext ).Get( groupId );

            if ( group == null )
            {
                return new BreadCrumbResult();
            }

            return new BreadCrumbResult
            {
                BreadCrumbs = new List<IBreadCrumb>
                {
                    new BreadCrumbLink( group.Name.EncodeHtml(), pageReference )
                }
            };
        }

        /// <summary>
        /// Determines if the add button should be enabled in the grid.
        /// <summary>
        /// <returns>A boolean value that indicates if the add button should be enabled.</returns>
        private bool GetIsAddEnabled()
        {
            var group = GetViewableGroup( RockContext );

            return BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson )
                && group != null
                && CanEditRsvp( group );
        }

        /// <summary>
        /// Gets the group from the page parameter, if the current person is allowed to view it.
        /// </summary>
        /// <param name="rockContext">The database context.</param>
        /// <returns>The group, or <c>null</c> if it does not exist or the current person can not view it.</returns>
        private Rock.Model.Group GetViewableGroup( RockContext rockContext )
        {
            var groupId = PageParameter( PageParameterKey.GroupId );
            var group = new GroupService( rockContext ).Get( groupId, !PageCache.Layout.Site.DisablePredictableIds );

            if ( group == null || !group.IsAuthorized( Authorization.VIEW, GetCurrentPerson() ) )
            {
                return null;
            }

            return group;
        }

        /// <summary>
        /// Determines whether the current person can edit the occurrences and RSVP responses of the group.
        /// This matches the rule in the RSVP Detail block.
        /// </summary>
        /// <param name="group">The group.</param>
        /// <returns><c>true</c> if the current person can edit the RSVP details; otherwise, <c>false</c>.</returns>
        private bool CanEditRsvp( Rock.Model.Group group )
        {
            var currentPerson = GetCurrentPerson();

            return group.IsAuthorized( Authorization.EDIT, currentPerson )
                || group.IsAuthorized( Authorization.MANAGE_MEMBERS, currentPerson )
                || group.IsAuthorized( Authorization.TAKE_ATTENDANCE, currentPerson );
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            var queryParams = new Dictionary<string, string>
            {
                ["OccurrenceId"] = "((Key))",
                ["GroupId"] = PageParameter( PageParameterKey.GroupId )
            };

            return new Dictionary<string, string>
            {
                [NavigationUrlKey.DetailPage] = this.GetLinkedPageUrl( AttributeKey.RSVPDetailPage, queryParams )
            };
        }

        /// <summary>
        /// Builds the list of grid attributes that should be included on the Grid.
        /// </summary>
        /// <remarks>
        /// The default implementation returns only attributes that are not qualified.
        /// </remarks>
        /// <returns>A list of <see cref="AttributeCache"/> objects.</returns>
        private static List<AttributeCache> BuildGridAttributes()
        {
            var entityTypeId = EntityTypeCache.Get<RsvpListBag>( false )?.Id;

            if ( entityTypeId.HasValue )
            {
                return AttributeCache.GetOrderedGridAttributes( entityTypeId, string.Empty, string.Empty );
            }

            return new List<AttributeCache>();
        }

        /// <summary>
        /// Resolves the occurrence date window from the person's filter preference.
        /// Defaults to the last 2 months when no valid range is stored so the database
        /// query and the virtual schedule occurrences always share the same window.
        /// </summary>
        /// <returns>The resolved <see cref="DateRange"/> used to filter occurrences.</returns>
        private DateRange GetOccurrenceDateRange()
        {
            var defaultSlidingDateRange = new SlidingDateRangeBag
            {
                RangeType = SlidingDateRangeType.Last,
                TimeUnit = TimeUnitType.Month,
                TimeValue = 2
            };

            // Fall back to the default range when no valid preference is stored so the
            // window is applied consistently on first load (matching the WebForms block).
            var filterDateRange = FilterDateRange ?? defaultSlidingDateRange;

            return filterDateRange.Validate( defaultSlidingDateRange ).ActualDateRange;
        }

        /// <inheritdoc/>
        protected override IQueryable<RsvpListBag> GetListQueryable( RockContext rockContext )
        {
            var group = GetViewableGroup( rockContext );

            if ( group == null )
            {
                return new List<RsvpListBag>().AsQueryable();
            }

            var occurrenceQry = new AttendanceOccurrenceService( rockContext )
                .Queryable()
                .Where( o => o.GroupId == group.Id );

            // Apply the resolved date window (defaults to the last 2 months when no
            // preference is set) so the DB query uses the same window as the virtual occurrences.
            var dateRange = GetOccurrenceDateRange();

            if ( dateRange.Start.HasValue )
            {
                var startDate = dateRange.Start.Value.Date;
                occurrenceQry = occurrenceQry.Where( o => o.OccurrenceDate >= startDate );
            }

            if ( dateRange.End.HasValue )
            {
                var endDate = dateRange.End.Value.Date;
                occurrenceQry = occurrenceQry.Where( o => o.OccurrenceDate <= endDate );
            }

            // Apply location filter.
            var filterLocationId = FilterLocationId;
            if ( filterLocationId.HasValue )
            {
                occurrenceQry = occurrenceQry.Where( o => o.LocationId == filterLocationId.Value );
            }

            var qry = occurrenceQry.Select( o => new RsvpListBag
            {
                Id = o.Id,
                Name = o.Name,
                Date = o.OccurrenceDate,
                LocationId = o.LocationId,
                LocationName = o.Location != null ? o.Location.Name : "",
                ScheduleId = o.ScheduleId,
                ScheduleName =
                    o.Schedule != null
                        ? ( o.Schedule.Name != null && o.Schedule.Name != ""
                            ? o.Schedule.Name
                            : o.Schedule.Description )
                        : "",
                InvitedCount = o.Attendees.Count(),
                AcceptedCount = o.Attendees.Count( at => at.RSVP == RSVP.Yes ),
                DeclinedCount = o.Attendees.Count( at => at.RSVP == RSVP.No ),
                NoResponseCount = o.Attendees.Count( at => at.RSVP != RSVP.Yes && at.RSVP != RSVP.No )
            } );

            return qry;
        }

        protected override List<RsvpListBag> GetListItems( IQueryable<RsvpListBag> queryable, RockContext rockContext )
        {
            // Materialize the DB occurrences.
            var data = queryable.ToList();

            // Virtual occurrences from the group's schedules are always appended regardless
            // of the location filter, matching GetGroupOccurrences behavior where the location
            // filter only applies to the DB query and not to schedule-generated rows.
            var group = GetViewableGroup( RockContext );

            // Mirror GetGroupOccurrences exactly: only Group.ScheduleId is used for virtual
            // occurrence generation. Location schedules do not produce virtual occurrences.
            if ( group != null && group.ScheduleId.HasValue )
            {
                data.AddRange( GetScheduleOccurrences( data, group.ScheduleId.Value, group.GroupTypeId ) );
            }

            // EF queries cannot call Schedule.ToString() (which returns FriendlyScheduleText)
            // inside a LINQ projection, so any DB-backed row whose schedule has no Name ends up
            // with an empty ScheduleName. Post-process those rows to apply the same fallback used
            // by GetScheduleOccurrences and the WebForms block.
            var rowsWithMissingScheduleName = data
                .Where( d => d.ScheduleId.HasValue && d.ScheduleName.IsNullOrWhiteSpace() )
                .ToList();

            if ( rowsWithMissingScheduleName.Any() )
            {
                var scheduleService = new ScheduleService( RockContext );
                var scheduleLookup = rowsWithMissingScheduleName
                    .Select( d => d.ScheduleId.Value )
                    .Distinct()
                    .Select( id => scheduleService.Get( id ) )
                    .Where( s => s != null )
                    .ToDictionary( s => s.Id, s => s.Name.IsNotNullOrWhiteSpace() ? s.Name : s.ToString() );

                foreach ( var row in rowsWithMissingScheduleName )
                {
                    if ( row.ScheduleId.HasValue && scheduleLookup.TryGetValue( row.ScheduleId.Value, out var name ) )
                    {
                        row.ScheduleName = name;
                    }
                }
            }

            return data.OrderByDescending( o => o.Date ).ToList();
        }

        /// <summary>
        /// Used to get all occurrences for a schedule that have not had any interactions and therefore have not been added to the database yet.
        /// This allows the block to show future occurrences that haven't had any interactions yet.
        /// Similar logic to GetGroupOccurrences in the AttendanceOccurrenceService, but rewritten for this block to avoid early materialization.
        /// </summary>
        /// <param name="existingOccurrences"></param>
        /// <returns></returns>
        private List<RsvpListBag> GetScheduleOccurrences( List<RsvpListBag> existingOccurrences, int scheduleId, int groupTypeId )
        {
            var newOccurrences = new List<RsvpListBag>();

            Schedule groupSchedule = null;
            groupSchedule = new ScheduleService( RockContext ).Get( scheduleId );

            if ( groupSchedule == null )
            {
                return newOccurrences;
            }

            // Use the same resolved date window as the DB query (defaults to the last
            // 2 months when no preference is set) so both share one window.
            var dateRange = GetOccurrenceDateRange();
            var startDate = dateRange.Start?.Date ?? RockDateTime.Today.AddMonths( -2 );
            var endDate = dateRange.End?.Date.AddDays( 1 ) ?? RockDateTime.Today.AddDays( 1 );

            var existingDates = existingOccurrences
                .Where( o => o.ScheduleId.HasValue && o.ScheduleId == groupSchedule.Id )
                .Select( o => o.Date.Date )
                .Distinct()
                .ToHashSet();

            var possibleNewOccurrenceDates = new List<DateTime>();

            if ( !string.IsNullOrWhiteSpace( groupSchedule.iCalendarContent ) )
            {
                // If schedule has an iCal schedule, get all the past occurrences
                foreach ( var occurrence in groupSchedule.GetICalOccurrences( startDate, endDate ) )
                {
                    possibleNewOccurrenceDates.Add( occurrence.Period.StartTime.Date );
                }
            }
            else if ( groupSchedule.WeeklyDayOfWeek.HasValue )
            {
                var dt = startDate;

                while ( dt.DayOfWeek != groupSchedule.WeeklyDayOfWeek.Value )
                {
                    dt = dt.AddDays( 1 );
                }

                if ( groupSchedule.WeeklyTimeOfDay.HasValue )
                {
                    dt = dt.Add( groupSchedule.WeeklyTimeOfDay.Value );
                }

                while ( dt < endDate )
                {
                    possibleNewOccurrenceDates.Add( dt );
                    dt = dt.AddDays( 7 );
                }
            }


            // filter exclusions
            var groupType = GroupTypeCache.Get( groupTypeId );
            var exclusions = groupType.GroupScheduleExclusions;
            foreach ( var exclusion in exclusions )
            {
                if( !exclusion.Start.HasValue || !exclusion.End.HasValue )
                {
                    continue;
                }

                foreach( var occurrence in possibleNewOccurrenceDates.ToList() )
                {
                    if ( occurrence.Date >= exclusion.Start.Value.Date &&
                        occurrence.Date < exclusion.End.Value.Date.AddDays( 1 ))
                    {
                        possibleNewOccurrenceDates.Remove( occurrence );
                    }
                }
            }

            // Loop through schedule occurrences and add if they don't exist in the database
            foreach ( var date in possibleNewOccurrenceDates)
            {
                if ( !existingDates.Contains( date.Date ) )
                {
                    newOccurrences.Add( new RsvpListBag
                    {
                        Id = 0,
                        Name = string.Empty,
                        Date = date,
                        LocationId = null,
                        LocationName = string.Empty,
                        ScheduleId = groupSchedule.Id,
                        ScheduleName =
                            groupSchedule != null
                                ? ( groupSchedule.Name != null && groupSchedule.Name != ""
                                    ? groupSchedule.Name
                                    : groupSchedule.ToString() )
                                : "",
                        InvitedCount = 0,
                        AcceptedCount = 0,
                        DeclinedCount = 0,
                        NoResponseCount = 0
                    } );
                }
            }
            return newOccurrences;
        }

        /// <inheritdoc/>
        protected override GridBuilder<RsvpListBag> GetGridBuilder()
        {
            var groupId = PageParameter( PageParameterKey.GroupId );
            return new GridBuilder<RsvpListBag>()
                .WithBlock( this )
                .AddTextField( "keyField", a => a.Id == 0 ? $"{a.Date}_{a.ScheduleId ?? 0}_{a.LocationId ?? 0}" : a.Id.AsIdKey() )
                .AddField( "id", a => a.Id )
                .AddDateTimeField( "date", a => a.Date )
                .AddTextField( "name", a => a.Name )
                .AddField( "scheduleId", a => a.ScheduleId )
                .AddTextField( "schedule", a => a.ScheduleName )
                .AddField( "locationId", a => a.LocationId )
                .AddTextField( "location", a => a.LocationName )
                .AddField( "invited", a => a.InvitedCount )
                .AddField( "accepted", a => a.AcceptedCount )
                .AddField( "declined", a => a.DeclinedCount )
                .AddField( "noResponse", a => a.NoResponseCount )
                .AddField( "acceptedPercentage", a => a.AcceptedPercentage )
                .AddField( "declinedPercentage", a => a.DeclinedPercentage );
        }

        #endregion

        #region Block Actions


        [BlockAction( "GetOccurrenceId" )]
        public BlockActionResult GetOccurrenceID( GetOccurrenceIdBag bag )
        {
            var groupId = PageParameter( PageParameterKey.GroupId );
            var occurrenceDate = bag.OccurrenceDate;
            var locationId = bag.LocationId;
            var scheduleId = bag.ScheduleId;

            var group = new GroupService( RockContext ).Get( groupId, !PageCache.Layout.Site.DisablePredictableIds );

            if(group == null )
            {
                return ActionBadRequest( "Group not found." );
            }

            if ( !group.IsAuthorized( Authorization.VIEW, GetCurrentPerson() ) )
            {
                return ActionForbidden( EditModeMessage.NotAuthorizedToView( Rock.Model.Group.FriendlyTypeName ) );
            }

            var attendanceOccurrenceService = new AttendanceOccurrenceService( RockContext );

            //If this occurrence has already been created, just return the existing one.
            var id = attendanceOccurrenceService.Queryable()
            .Where( o => o.OccurrenceDate == occurrenceDate )
            .Where( o => groupId == null || o.GroupId == group.Id )
            .Where( o => scheduleId == null || o.ScheduleId == scheduleId )
            .Where( o => locationId == null || o.LocationId == locationId )
            .Select( o => o.Id )
            .FirstOrDefault();

            if ( id != 0 )
            {
                return ActionOk( id.AsIdKey() );
            }

            if ( !CanEditRsvp( group ) )
            {
                return ActionForbidden( EditModeMessage.NotAuthorizedToEdit( Rock.Model.Group.FriendlyTypeName ) );
            }

            var attendanceOccurrence = new AttendanceOccurrence();

            attendanceOccurrence.GroupId = group.Id;

            if ( scheduleId != null && scheduleId != 0 )
            {
                attendanceOccurrence.ScheduleId = scheduleId;
            }
            if ( locationId != null && locationId != 0 )
            {
                attendanceOccurrence.LocationId = locationId;
            }

            attendanceOccurrence.OccurrenceDate = occurrenceDate;
            attendanceOccurrenceService.Add( attendanceOccurrence );
            RockContext.SaveChanges();
            return ActionOk( attendanceOccurrence.Id.AsIdKey() );
        }
        #endregion
    }
}

