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
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Obsidian.UI;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.CheckIn.AttendanceList;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Blocks.CheckIn
{
    /// <summary>
    /// Displays a list of attendances.
    /// </summary>
    [DisplayName( "Attendance List" )]
    [Category( "Check-in" )]
    [Description( "Block for displaying the attendance history of a person or a group." )]
    [IconCssClass( "ti ti-list" )]
    [SupportedSiteTypes( SiteType.Web )]

    [SystemGuid.EntityTypeGuid( "73fd78df-5322-4716-a478-3cd0ea07a942" )]
    [SystemGuid.BlockTypeGuid( "e07607c6-5428-4ccf-a826-060f48cacd32" )]
    [CustomizedGrid]
    public class AttendanceList : RockEntityListBlockType<Attendance>
    {
        #region Keys

        private static class PageParameterKey
        {
            public const string ScheduleId = "ScheduleId";
            public const string LocationId = "LocationId";
            public const string GroupId = "GroupId";
            public const string AttendanceDate = "AttendanceDate";
        }

        #endregion Keys

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = new ListBlockBox<AttendanceListOptionsBag>();
            var builder = GetGridBuilder();

            box.IsAddEnabled = false;
            var group = GroupCache.Get( PageParameter( PageParameterKey.GroupId ), !PageCache.Layout.Site.DisablePredictableIds );
            box.IsDeleteEnabled = group != null && CanManageAttendance( group );
            box.ExpectedRowCount = null;
            box.Options = GetBoxOptions();
            box.GridDefinition = builder.BuildDefinition();

            return box;
        }

        /// <summary>
        /// Gets the box options required for the component to render the list.
        /// </summary>
        /// <returns>The options that provide additional details to the block.</returns>
        private AttendanceListOptionsBag GetBoxOptions()
        {
            var options = new AttendanceListOptionsBag();
            return options;
        }

        /// <inheritdoc/>
        protected override IQueryable<Attendance> GetListQueryable( RockContext rockContext )
        {
            var attendanceService = new AttendanceService( rockContext );
            IEnumerable<Attendance> attendance = new List<Attendance>();

            var groupId = new GroupService( rockContext ).GetSelect( PageParameter( PageParameterKey.GroupId ), g => (int?)g.Id, !PageCache.Layout.Site.DisablePredictableIds );
            var scheduleId = new ScheduleService( rockContext ).GetSelect( PageParameter( PageParameterKey.ScheduleId ), s => (int?)s.Id, !PageCache.Layout.Site.DisablePredictableIds );
            var groupLocationId = new GroupLocationService( rockContext ).GetSelect( PageParameter( PageParameterKey.LocationId ), l => (int?)l.Id, !PageCache.Layout.Site.DisablePredictableIds );
            var attendanceDate = PageParameter( PageParameterKey.AttendanceDate ).AsDateTime();

            // Only list attendance for a group the current person may view or take attendance for.
            var group = groupId.HasValue ? GroupCache.Get( groupId.Value, rockContext ) : null;
            var currentPerson = RequestContext.CurrentPerson;

            if ( group == null
                || !( group.IsAuthorized( Authorization.VIEW, currentPerson )
                    || group.IsAuthorized( Authorization.EDIT, currentPerson )
                    || group.IsAuthorized( Authorization.TAKE_ATTENDANCE, currentPerson ) ) )
            {
                return attendance.AsQueryable();
            }

            if ( groupId.HasValue && scheduleId.HasValue && groupLocationId.HasValue && attendanceDate.HasValue )
            {
                var groupLocation = new GroupLocationService( rockContext ).Get( groupLocationId.Value );

                if ( groupLocation == null || groupLocation.GroupId != groupId.Value )
                {
                    return attendance.AsQueryable();
                }

                //
                // Check for existing attendance records.
                //
                var attendanceQry = attendanceService.Queryable()
                    .Include( a => a.PersonAlias.Person )
                    .Include( a => a.CreatedByPersonAlias.Person )
                    .Where( a =>
                        a.Occurrence.GroupId == groupId.Value &&
                        a.Occurrence.OccurrenceDate == attendanceDate.Value &&
                        a.Occurrence.LocationId == groupLocation.LocationId &&
                        a.Occurrence.ScheduleId == scheduleId );

                return attendanceQry;
            }

            return attendance.AsQueryable();
        }

        /// <inheritdoc/>
        protected override IQueryable<Attendance> GetOrderedListQueryable( IQueryable<Attendance> queryable, RockContext rockContext )
        {
            return queryable.OrderBy( a => a.PersonAlias.Person.LastName )
                    .ThenBy( a => a.PersonAlias.Person.FirstName );
        }

        /// <summary>
        /// Determines whether the current person can change attendance for the specified group.
        /// Requires block EDIT and either EDIT, TAKE_ATTENDANCE or MANAGE_MEMBERS on the group.
        /// </summary>
        /// <param name="group">The group.</param>
        /// <returns><c>true</c> if the current person can change attendance for the group; otherwise, <c>false</c>.</returns>
        private bool CanManageAttendance( GroupCache group )
        {
            var currentPerson = RequestContext.CurrentPerson;

            return group != null
                && BlockCache.IsAuthorized( Authorization.EDIT, currentPerson )
                && ( group.IsAuthorized( Authorization.EDIT, currentPerson )
                    || group.IsAuthorized( Authorization.TAKE_ATTENDANCE, currentPerson )
                    || group.IsAuthorized( Authorization.MANAGE_MEMBERS, currentPerson ) );
        }

        /// <inheritdoc/>
        protected override GridBuilder<Attendance> GetGridBuilder()
        {
            return new GridBuilder<Attendance>()
                .WithBlock( this )
                .AddTextField( "idKey", a => a.IdKey )
                .AddTextField( "name", a => a.PersonAlias?.Person?.FullNameReversed )
                .AddField( "didAttend", a => a.DidAttend )
                .AddTextField( "note", a => a.Note )
                .AddTextField( "createdByPersonName", a => a.CreatedByPersonName )
                .AddDateTimeField( "createdDateTime", a => a.CreatedDateTime );
        }

        #endregion

        #region Block Actions

        /// <summary>
        /// Deletes the specified entity.
        /// </summary>
        /// <param name="key">The identifier of the entity to be deleted.</param>
        /// <returns>An empty result that indicates if the operation succeeded.</returns>
        [BlockAction]
        public BlockActionResult Delete( string key )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( !BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
                {
                    return ActionBadRequest( $"Not authorized to delete {Attendance.FriendlyTypeName}." );
                }

                var entityService = new AttendanceService( rockContext );
                var entity = entityService.Get( key, !PageCache.Layout.Site.DisablePredictableIds );

                // Only allow changes to a record in the listed occurrence.
                if ( entity == null || !GetListQueryable( rockContext ).Any( a => a.Id == entity.Id ) )
                {
                    return ActionBadRequest( $"{Attendance.FriendlyTypeName} not found." );
                }

                var groupId = entity.Occurrence?.GroupId;

                if ( !groupId.HasValue || !CanManageAttendance( GroupCache.Get( groupId.Value, rockContext ) ) )
                {
                    return ActionBadRequest( $"Not authorized to delete {Attendance.FriendlyTypeName}." );
                }

                entity.DidAttend = false;
                rockContext.SaveChanges();

#if NETFRAMEWORK
                if ( entity.Occurrence.LocationId != null )
                {
                    Rock.CheckIn.KioskLocationAttendance.Remove( entity.Occurrence.LocationId.Value );
                }
#endif

                return ActionOk();
            }
        }

        #endregion
    }
}
