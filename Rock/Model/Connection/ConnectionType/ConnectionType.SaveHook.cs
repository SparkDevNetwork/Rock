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
using Rock.Data;
using Rock.Enums.Connection;
using Rock.Web.Cache;

namespace Rock.Model
{
    public partial class ConnectionType
    {
        /// <summary>
        /// Save hook implementation for <see cref="ConnectionType"/>.
        /// </summary>
        /// <seealso cref="Rock.Data.EntitySaveHook{TEntity}" />
        internal class SaveHook : EntitySaveHook<ConnectionType>
        {
            /// <summary>
            /// Captured during <see cref="PreSave"/> so it is still available in
            /// <see cref="PostSave"/> after EF resets the entity state post-commit.
            /// </summary>
            private bool _shouldRecalculateRequestDueAndDueSoonDates;

            /// <summary>
            /// Called before the save operation is executed.
            /// </summary>
            protected override void PreSave()
            {
                // Capture [NotMapped] flags now; their values are not guaranteed
                // to survive the EF commit that happens before PostSave runs.
                _shouldRecalculateRequestDueAndDueSoonDates = this.Entity.ShouldRecalculateRequestDueAndDueSoonDates;

                base.PreSave();
            }

            /// <summary>
            /// Called after the save operation has been executed
            /// </summary>
            /// <remarks>
            /// This method is only called if <see cref="M:Rock.Data.EntitySaveHook`1.PreSave" /> returns
            /// without error.
            /// </remarks>
            protected override void PostSave()
            {
                if ( this.State == EntityContextState.Deleted )
                {
                    var qualifierValue = Entity.Id.ToString();
                    var rockContext = ( RockContext ) this.RockContext;
                    var attributeService = new AttributeService( rockContext );
                    var existingAttributes = attributeService.GetByEntityTypeId( new ConnectionRequest().TypeId, true )
                        .AsQueryable()
                        .Where( a =>
                           a.EntityTypeQualifierColumn.Equals( "ConnectionTypeId", StringComparison.OrdinalIgnoreCase ) &&
                           a.EntityTypeQualifierValue.Equals( qualifierValue ) )
                       .OrderBy( a => a.Order )
                       .ThenBy( a => a.Name )
                       .ToList();

                    foreach ( var attr in existingAttributes )
                    {
                        attributeService.Delete( attr );
                        rockContext.SaveChanges();
                    }
                }
                else if ( this.State == EntityContextState.Modified )
                {
                    var originalDueDateCalculationMode = this.Entry.OriginalValues[nameof( ConnectionType.DueDateCalculationMode )].ToStringSafe().ConvertToEnum<DueDateCalculationMode>( DueDateCalculationMode.FixedDaysFromStartTypeLevel );

                    if ( originalDueDateCalculationMode != DueDateCalculationMode.FixedDaysFromStartOpportunityLevel && this.Entity.DueDateCalculationMode == DueDateCalculationMode.FixedDaysFromStartOpportunityLevel )
                    {
                        var rockContext = ( RockContext ) this.RockContext;
                        var connectionOpportunityService = new ConnectionOpportunityService( rockContext );
                        var connectionTypeAdditionalSettings = this.Entity.GetConnectionTypeAdditionalSettings();

                        var defaultOpportunityDueDateOffsetInDays = connectionTypeAdditionalSettings?.DefaultOpportunityDueDateOffsetInDays;
                        var defaultOpportunityDueSoonOffsetInDays = connectionTypeAdditionalSettings?.DefaultOpportunityDueSoonOffsetInDays;

                        var connectionOpportunitiesToUpdate = connectionOpportunityService.Queryable()
                            .Where( o => o.ConnectionTypeId == this.Entity.Id &&
                                ( ( o.RequestDueDateOffsetInDays == null || o.RequestDueDateOffsetInDays <= 0 ) ||
                                  ( o.RequestDueSoonOffsetInDays == null || o.RequestDueSoonOffsetInDays <= 0 ) ) )
                            .ToList();


                        foreach ( var opportunity in connectionOpportunitiesToUpdate )
                        {
                            if ( !opportunity.RequestDueDateOffsetInDays.HasValue || opportunity.RequestDueDateOffsetInDays.Value <= 0 )
                            {
                                opportunity.RequestDueDateOffsetInDays = defaultOpportunityDueDateOffsetInDays;
                            }
                            if ( !opportunity.RequestDueSoonOffsetInDays.HasValue || opportunity.RequestDueSoonOffsetInDays.Value <= 0 )
                            {
                                opportunity.RequestDueSoonOffsetInDays = defaultOpportunityDueSoonOffsetInDays;
                            }
                        }

                        rockContext.SaveChanges();
                    }

                    if ( _shouldRecalculateRequestDueAndDueSoonDates )
                    {
                        var rockContext = ( RockContext ) this.RockContext;
                        var connectionRequestService = new ConnectionRequestService( rockContext );

                        var connectionRequests = connectionRequestService.Queryable()
                            .Where( c => c.ConnectionTypeId == this.Entity.Id )
                            .ToList();

                        var dueCalculationMode = this.Entity.DueDateCalculationMode;

                        // Keyed by status/opportunity Id; values are (dueDateOffset, dueSoonOffset).
                        Dictionary<int, (int? DueDateOffset, int? DueSoonOffset)> statusDueDateOffsets = null;
                        Dictionary<int, (int? DueDateOffset, int? DueSoonOffset)> opportunityDueDateOffsets = null;

                        // Keyed by connection request Id; value is when the request entered its current status.
                        Dictionary<int, DateTime> currentStatusStartDateTimes = null;

                        if ( dueCalculationMode == DueDateCalculationMode.DurationPerStatus )
                        {
                            statusDueDateOffsets = new ConnectionStatusService( rockContext ).Queryable()
                                .Where( s => s.ConnectionTypeId == this.Entity.Id )
                                .Select( s => new
                                {
                                    s.Id,
                                    s.RequestStatusDueDateOffsetInDays,
                                    s.RequestStatusDueSoonOffsetInDays
                                } )
                                .ToDictionary( s => s.Id, s => ( ( int? ) s.RequestStatusDueDateOffsetInDays, ( int? ) s.RequestStatusDueSoonOffsetInDays ) );

                            currentStatusStartDateTimes = GetCurrentStatusStartDateTimes( rockContext );
                        }
                        else if ( dueCalculationMode == DueDateCalculationMode.FixedDaysFromStartOpportunityLevel )
                        {
                            opportunityDueDateOffsets = new ConnectionOpportunityService( rockContext ).Queryable()
                                .Where( o => o.ConnectionTypeId == this.Entity.Id )
                                .Select( o => new
                                {
                                    o.Id,
                                    o.RequestDueDateOffsetInDays,
                                    o.RequestDueSoonOffsetInDays
                                } )
                                .ToDictionary( o => o.Id, o => ( ( int? ) o.RequestDueDateOffsetInDays, ( int? ) o.RequestDueSoonOffsetInDays ) );
                        }

                        foreach ( var connectionRequest in connectionRequests )
                        {
                            var createdDateTime = connectionRequest.CreatedDateTime ?? RockDateTime.Now;

                            if ( dueCalculationMode == DueDateCalculationMode.DurationPerStatus )
                            {
                                // A request with no recorded status change is still in the status it was created with.
                                var statusStartDateTime = currentStatusStartDateTimes.TryGetValue( connectionRequest.Id, out var recordedStatusStartDateTime )
                                    ? recordedStatusStartDateTime
                                    : createdDateTime;

                                connectionRequest.DueDate = statusStartDateTime.AddDays( statusDueDateOffsets[connectionRequest.ConnectionStatusId].DueDateOffset ?? 7 );
                                connectionRequest.DueSoonDate = statusStartDateTime.AddDays( statusDueDateOffsets[connectionRequest.ConnectionStatusId].DueSoonOffset ?? 7 );
                            }
                            else if ( dueCalculationMode == DueDateCalculationMode.FixedDaysFromStartOpportunityLevel )
                            {
                                connectionRequest.DueDate = createdDateTime.AddDays( opportunityDueDateOffsets[connectionRequest.ConnectionOpportunityId].DueDateOffset ?? 7 );
                                connectionRequest.DueSoonDate = createdDateTime.AddDays( opportunityDueDateOffsets[connectionRequest.ConnectionOpportunityId].DueSoonOffset ?? 7 );
                            }
                            else
                            {
                                connectionRequest.DueDate = createdDateTime.AddDays( this.Entity.RequestDueDateOffsetInDays ?? 7 );
                                connectionRequest.DueSoonDate = createdDateTime.AddDays( this.Entity.RequestDueSoonOffsetInDays ?? 5 );
                            }
                        }

                        rockContext.SaveChanges();
                    }
                }

                base.PostSave();
            }

            /// <summary>
            /// Gets the date and time each request of this connection type entered its
            /// current status. Requests with no recorded status change are not included.
            /// </summary>
            /// <param name="rockContext">The rock context.</param>
            /// <returns>The start of each request's current status, keyed by connection request Id.</returns>
            private Dictionary<int, DateTime> GetCurrentStatusStartDateTimes( RockContext rockContext )
            {
                var connectionTypeId = this.Entity.Id;

                /*
                    12/4/26 - ZK

                    Duration Per Status measures each status's duration from the moment the
                    request entered that status, which is how the request save hook sets the
                    due date when the status changes. Each status change writes a
                    ConnectionRequestStatusHistory row for the status that ended, so the
                    latest EndDateTime is when the current status began.

                    That table was added in v19, so status changes made before the upgrade
                    have no row there. The request save hook has also logged every status
                    change to the History table (ValueName "ConnectionStatus") since 2021, so
                    that is used for requests with no ConnectionRequestStatusHistory rows.
                    The row logged when a request is added has no old value and is skipped,
                    because its date is when the row was saved, which can be later than a
                    backdated CreatedDateTime (for example, an import).

                    Reason: Recalculated due dates must match the status change logic.
                */
                var currentStatusStartDateTimes = new ConnectionRequestStatusHistoryService( rockContext ).Queryable()
                    .Where( h => h.ConnectionRequest.ConnectionTypeId == connectionTypeId )
                    .GroupBy( h => h.ConnectionRequestId )
                    .Select( g => new
                    {
                        ConnectionRequestId = g.Key,
                        StatusStartDateTime = g.Max( h => h.EndDateTime )
                    } )
                    .ToDictionary( h => h.ConnectionRequestId, h => h.StatusStartDateTime );

                var connectionRequestEntityTypeId = EntityTypeCache.GetId<ConnectionRequest>();
                var connectionRequestIdQuery = new ConnectionRequestService( rockContext ).Queryable()
                    .Where( c => c.ConnectionTypeId == connectionTypeId )
                    .Select( c => c.Id );

                var historyStatusStartDateTimes = new HistoryService( rockContext ).Queryable()
                    .Where( h => h.EntityTypeId == connectionRequestEntityTypeId
                        && h.ValueName == "ConnectionStatus"
                        && h.OldValue != null
                        && h.OldValue != ""
                        && h.CreatedDateTime.HasValue
                        && connectionRequestIdQuery.Contains( h.EntityId ) )
                    .GroupBy( h => h.EntityId )
                    .Select( g => new
                    {
                        ConnectionRequestId = g.Key,
                        StatusStartDateTime = g.Max( h => h.CreatedDateTime.Value )
                    } )
                    .ToList();

                foreach ( var historyStatusStart in historyStatusStartDateTimes )
                {
                    if ( !currentStatusStartDateTimes.ContainsKey( historyStatusStart.ConnectionRequestId ) )
                    {
                        currentStatusStartDateTimes.Add( historyStatusStart.ConnectionRequestId, historyStatusStart.StatusStartDateTime );
                    }
                }

                return currentStatusStartDateTimes;
            }
        }
    }
}
