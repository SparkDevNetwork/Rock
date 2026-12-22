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
using System.Data.Entity;
using System.Data.Entity.SqlServer;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Rock.Communication.Chat;
using Rock.Communication.Chat.Sync;
using Rock.Configuration;
using Rock.Constants;
using Rock.Data;
using Rock.Web.Cache;

namespace Rock.Model
{
    public partial class Group
    {
        /// <summary>
        /// Save hook implementation for <see cref="Group"/>.
        /// </summary>
        /// <seealso cref="Rock.Data.EntitySaveHook{TEntity}" />
        internal class SaveHook : EntitySaveHook<Group>
        {
            private History.HistoryChangeList HistoryChangeList { get; set; }
            private bool _FamilyCampusIsChanged = false;
            private List<int> _GroupMemberIdsToReactivate;
            private DateTime? _NewInactiveDateTimeForReactivation;
            private bool _GroupTypeIsChanged = false;
            private List<GroupLocation> _DeletedGroupLocations;

            /// <summary>
            /// Called before the save operation is executed.
            /// </summary>
            protected override void PreSave()
            {
                HistoryChangeList = new History.HistoryChangeList();

                var rockContext = ( RockContext ) this.RockContext;
                _FamilyCampusIsChanged = false;
                _GroupMemberIdsToReactivate = null;
                _NewInactiveDateTimeForReactivation = null;
                _GroupTypeIsChanged = false;
                _DeletedGroupLocations = null;

                switch ( State )
                {
                    case EntityContextState.Added:
                        {
                            if ( this.Entity.GroupTypeId == GroupTypeCache.GetFamilyGroupType().Id )
                            {
                                this.Entity.Name = this.Entity.Name != null ? Regex.Replace( this.Entity.Name, RegexPatterns.EmojiAndSpecialFontRemovalPattern, string.Empty ) : null;
                            }

                            HistoryChangeList.AddChange( History.HistoryVerb.Add, History.HistoryChangeType.Record, "Group" ).SetNewValue( Entity.Name );

                            History.EvaluateChange( HistoryChangeList, "Name", string.Empty, Entity.Name );
                            History.EvaluateChange( HistoryChangeList, "Description", string.Empty, Entity.Description );
                            History.EvaluateChange( HistoryChangeList, "Group Type", ( int? ) null, Entity.GroupType, Entity.GroupTypeId );
                            History.EvaluateChange( HistoryChangeList, "Campus", ( int? ) null, Entity.Campus, Entity.CampusId );
                            History.EvaluateChange( HistoryChangeList, "Security Role", ( bool? ) null, Entity.IsSecurityRole );
                            History.EvaluateChange( HistoryChangeList, "Active", ( bool? ) null, Entity.IsActive );
                            History.EvaluateChange( HistoryChangeList, "Allow Guests", ( bool? ) null, Entity.AllowGuests );
                            History.EvaluateChange( HistoryChangeList, "Public", ( bool? ) null, Entity.IsPublic );
                            History.EvaluateChange( HistoryChangeList, "Group Capacity", ( int? ) null, Entity.GroupCapacity );

                            // if this is a new record, but is saved with IsActive=False, set the InactiveDateTime if it isn't set already
                            if ( !Entity.IsActive )
                            {
                                Entity.InactiveDateTime = Entity.InactiveDateTime ?? RockDateTime.Now;
                            }

                            break;
                        }

                    case EntityContextState.Modified:
                        {
                            // GroupLocationCache carries a copy of the GroupTypeId.
                            _GroupTypeIsChanged = OriginalValues[nameof( Group.GroupTypeId )].ToStringSafe().AsInteger() != Entity.GroupTypeId;

                            var originalIsActive = OriginalValues[nameof( Group.IsActive )].ToStringSafe().AsBoolean();
                            DateTime? originalInactiveDateTime = OriginalValues[nameof( Entity.InactiveDateTime )].ToStringSafe().AsDateTime();

                            var originalIsArchived = OriginalValues[nameof( Group.IsArchived )].ToStringSafe().AsBoolean();
                            DateTime? originalArchivedDateTime = OriginalValues[nameof( Group.ArchivedDateTime )].ToStringSafe().AsDateTime();

                            History.EvaluateChange( HistoryChangeList, "Name", OriginalValues[nameof( Group.Name )].ToStringSafe(), Entity.Name );
                            History.EvaluateChange( HistoryChangeList, "Description", OriginalValues[nameof( Group.Description )].ToStringSafe(), Entity.Description );
                            History.EvaluateChange( HistoryChangeList, "Group Type", OriginalValues[nameof( Group.GroupTypeId )].ToStringSafe().AsIntegerOrNull(), Entity.GroupType, Entity.GroupTypeId );
                            History.EvaluateChange( HistoryChangeList, "Campus", OriginalValues[nameof( Group.CampusId )].ToStringSafe().AsIntegerOrNull(), Entity.Campus, Entity.CampusId );
                            History.EvaluateChange( HistoryChangeList, "Security Role", OriginalValues[nameof( Group.IsSecurityRole )].ToStringSafe().AsBoolean(), Entity.IsSecurityRole );
                            History.EvaluateChange( HistoryChangeList, "Active", originalIsActive, Entity.IsActive );
                            History.EvaluateChange( HistoryChangeList, "Allow Guests", OriginalValues[nameof( Group.AllowGuests )].ToStringSafe().AsBooleanOrNull(), Entity.AllowGuests );
                            History.EvaluateChange( HistoryChangeList, "Public", OriginalValues[nameof( Group.IsPublic )].ToStringSafe().AsBoolean(), Entity.IsPublic );
                            History.EvaluateChange( HistoryChangeList, "Group Capacity", OriginalValues[nameof( Group.GroupCapacity )].ToStringSafe().AsIntegerOrNull(), Entity.GroupCapacity );
                            History.EvaluateChange( HistoryChangeList, "Archived", OriginalValues[nameof( Group.IsArchived )].ToStringSafe().AsBoolean(), Entity.IsArchived );

                            // IsActive was modified, set the InactiveDateTime if it changed to Inactive, or set it to NULL if it changed to Active
                            if ( originalIsActive != Entity.IsActive )
                            {
                                if ( !Entity.IsActive )
                                {
                                    // if the caller didn't already set InactiveDateTime, set it to now
                                    Entity.InactiveDateTime = Entity.InactiveDateTime ?? RockDateTime.Now;
                                }
                                else
                                {
                                    Entity.InactiveDateTime = null;
                                }

                                DateTime? newInactiveDateTime = Entity.InactiveDateTime;

                                UpdateGroupMembersActiveStatusFromGroupStatus( rockContext, originalIsActive, originalInactiveDateTime, Entity.IsActive, newInactiveDateTime );
                            }


                            // IsArchived was modified, set the ArchivedDateTime if it changed to IsArchived, or set it to NULL if IsArchived was changed to false
                            if ( originalIsArchived != Entity.IsArchived )
                            {
                                if ( Entity.IsArchived )
                                {
                                    // if the caller didn't already set ArchivedDateTime, set it to now
                                    Entity.ArchivedDateTime = Entity.ArchivedDateTime ?? RockDateTime.Now;
                                }
                                else
                                {
                                    Entity.ArchivedDateTime = null;
                                }

                                DateTime? newArchivedDateTime = Entity.ArchivedDateTime;

                                UpdateGroupMembersArchivedValueFromGroupArchivedValue( rockContext, originalIsArchived, originalArchivedDateTime, Entity.IsArchived, newArchivedDateTime );
                            }

                            // If Campus is modified for an existing Family Group, set a flag to trigger updates for calculated field Person.PrimaryCampusId.
                            var group = Entity as Group;

                            var familyGroupTypeId = GroupTypeCache.GetFamilyGroupType().Id;

                            _FamilyCampusIsChanged = ( group.GroupTypeId == familyGroupTypeId
                                                       && group.CampusId.GetValueOrDefault( 0 ) != OriginalValues[nameof( Entity.CampusId )].ToStringSafe().AsInteger() );

                            break;
                        }

                    case EntityContextState.Deleted:
                        {
                            HistoryChangeList.AddChange( History.HistoryVerb.Delete, History.HistoryChangeType.Record, null );

                            /*
                                11/2/2026 - MSE

                                The database cascade deletes the group's GroupLocation rows, so the
                                GroupLocation save hook never runs and GroupLocationCache keeps the
                                stale items (and their location id lists). Check-in now reads the
                                GroupTypeId from those items without loading GroupCache, so a deleted
                                group could still add its area to a kiosk. Capture the group locations
                                here and remove them from cache after the delete commits.

                                Reason: Remove cached group locations of a deleted group (#7142).
                            */
                            _DeletedGroupLocations = new GroupLocationService( rockContext )
                                .Queryable()
                                .AsNoTracking()
                                .Where( gl => gl.GroupId == Entity.Id )
                                .Select( gl => new
                                {
                                    gl.Id,
                                    gl.LocationId
                                } )
                                .ToList()
                                .Select( gl => new GroupLocation
                                {
                                    Id = gl.Id,
                                    LocationId = gl.LocationId
                                } )
                                .ToList();

                            // manually delete any grouprequirements of this group since it can't be cascade deleted
                            var groupRequirementService = new GroupRequirementService( rockContext );
                            var groupRequirements = groupRequirementService.Queryable().Where( a => a.GroupId.HasValue && a.GroupId == Entity.Id ).ToList();
                            if ( groupRequirements.Any() )
                            {
                                groupRequirementService.DeleteRange( groupRequirements );
                            }

                            // manually set any attendance search group ids to null
                            var attendanceService = new AttendanceService( rockContext );
                            var attendancesToNullSearchResultGroupId = attendanceService.Queryable()
                                .Where( a =>
                                    a.SearchResultGroupId.HasValue &&
                                    a.SearchResultGroupId.Value == Entity.Id );

                            rockContext.BulkUpdate( attendancesToNullSearchResultGroupId, a => new Attendance { SearchResultGroupId = null } );

                            // since we can't put a CascadeDelete on both Attendance.Occurrence.GroupId and Attendance.OccurrenceId, manually delete all Attendance records associated with this GroupId
                            var attendancesToDelete = attendanceService.Queryable()
                                .Where( a =>
                                    a.Occurrence.GroupId.HasValue &&
                                    a.Occurrence.GroupId.Value == Entity.Id );
                            if ( attendancesToDelete.Any() )
                            {
                                rockContext.BulkDelete( attendancesToDelete );
                            }

                            // This should eventually be accomplished with a cascade delete within the GroupMemberAssignmentConfiguration, once the migration token moves back to the develop branch.
                            var groupMemberAssignmentsToDelete = new GroupMemberAssignmentService( rockContext )
                                .Queryable()
                                .Where( a => a.GroupMember.GroupId == Entity.Id );
                            if ( groupMemberAssignmentsToDelete.Any() )
                            {
                                rockContext.BulkDelete( groupMemberAssignmentsToDelete );
                            }

                            break;
                        }
                }

                // Last, so it sees the group as this hook left it.
                Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.RecordGroupSave( Entry );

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
                var rockContext = ( RockContext ) this.RockContext;

                if ( HistoryChangeList?.Any() == true )
                {
                    HistoryService.SaveChanges( rockContext, typeof( Group ), Rock.SystemGuid.Category.HISTORY_GROUP_CHANGES.AsGuid(), Entity.Id, HistoryChangeList, Entity.Name, null, null, true, Entity.ModifiedByPersonAliasId, rockContext.SourceOfChange );
                }

                if ( _GroupTypeIsChanged )
                {
                    // The cached group locations hold a copy of the group type
                    // identifier so they must be reloaded once the change is
                    // committed.
                    var groupId = Entity.Id;

                    RockContext.ExecuteAfterCommit( () => GroupLocationCache.FlushByGroupId( groupId ) );
                }

                if ( _DeletedGroupLocations?.Any() == true )
                {
                    var deletedGroupLocations = _DeletedGroupLocations;

                    RockContext.ExecuteAfterCommit( () =>
                    {
                        foreach ( var groupLocation in deletedGroupLocations )
                        {
                            GroupLocationCache.Remove( groupLocation );
                        }
                    } );
                }

                if ( _FamilyCampusIsChanged )
                {
                    PersonService.UpdatePrimaryFamilyByGroup( Entity.Id, rockContext );
                }

                if ( _GroupMemberIdsToReactivate?.Any() ?? false )
                {
                    var idsToReactivate = _GroupMemberIdsToReactivate.ToList();
                    var newInactiveDateTime = _NewInactiveDateTimeForReactivation;

                    // Asked here because the request may be over by the time the members are active.
                    var isToldToChat = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.IsGroupSavePushed( Entity );
                    var groupGuid = Entity.Guid;

                    // Run validation logic in a separate thread so we don't hold up the UI, as it takes a while if there are a lot of members to process.
                    // The current validation logic downstream from IsValidGroupMember() is very expensive, and is due for refresh.
                    Task.Run( async () =>
                    {
                        await ValidateAndReactivateGroupMembers( idsToReactivate, newInactiveDateTime );

                        if ( isToldToChat )
                        {
                            // The group's own save was pushed before its members were active again.
                            using ( var chatContext = RockApp.Current.CreateRockContext() )
                            {
                                Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.RecordGroupChange( chatContext, groupGuid );
                                chatContext.SaveChanges();
                            }
                        }
                    } );
                }

                if ( RockContext.IsRockToChatSyncEnabled && ChatHelper.IsChatEnabled )
                {
                    Task.Run( async () =>
                    {
                        using ( var chatHelper = new ChatHelper() )
                        {
                            var syncCommand = new SyncGroupToChatCommand
                            {
                                GroupTypeId = Entity.GroupTypeId,
                                GroupId = Entity.Id,
                                ChatChannelKey = Entity.ChatChannelKey
                            };

                            await chatHelper.SyncGroupsToChatProviderAsync( new List<SyncGroupToChatCommand> { syncCommand } );
                        }
                    } );
                }

                base.PostSave();
            }

            /// <summary>
            /// Updates the group members active status from the group's active status.
            /// </summary>
            /// <param name="rockContext">The rock context.</param>
            /// <param name="originalIsActive">if set to <c>true</c> [old active status].</param>
            /// <param name="originalInactiveDateTime">The old inactive date time.</param>
            /// <param name="newActiveStatus">if set to <c>true</c> [new active status].</param>
            /// <param name="newInactiveDateTime">The new inactive date time.</param>
            private void UpdateGroupMembersActiveStatusFromGroupStatus( RockContext rockContext, bool originalIsActive, DateTime? originalInactiveDateTime, bool newActiveStatus, DateTime? newInactiveDateTime )
            {
                if ( originalIsActive == newActiveStatus || Entity.Id == 0 )
                {
                    // only change GroupMember status if the Group's status was changed 
                    return;
                }

                var groupMemberQuery = new GroupMemberService( rockContext ).Queryable().Where( a => a.GroupId == Entity.Id );

                if ( newActiveStatus == false )
                {
                    // group was changed to from Active to Inactive, so change all Active/Pending GroupMembers to Inactive and stamp their inactivate DateTime to be the same as the group's inactive DateTime.
                    var membersToInactivateQuery = groupMemberQuery.Where( a => a.GroupMemberStatus != GroupMemberStatus.Inactive );

                    rockContext.BulkUpdate( membersToInactivateQuery, m => new GroupMember
                    {
                        GroupMemberStatus = GroupMemberStatus.Inactive,
                        InactiveDateTime = newInactiveDateTime
                    } );
                }
                else if ( originalInactiveDateTime.HasValue )
                {
                    // group was changed to from Inactive to Active, so change all Inactive GroupMembers to Active if their InactiveDateTime is within 24 hours of the Group's InactiveDateTime
                    var membersToReactivateIds = groupMemberQuery
                        .AsNoTracking()
                        .Where( a => a.GroupMemberStatus == GroupMemberStatus.Inactive
                                     && a.InactiveDateTime.HasValue
                                     && Math.Abs( SqlFunctions.DateDiff( "hour", a.InactiveDateTime.Value, originalInactiveDateTime.Value ).Value ) < 24 )
                        .Select( a => a.Id )
                        .ToList();

                    _GroupMemberIdsToReactivate = membersToReactivateIds;
                    _NewInactiveDateTimeForReactivation = newInactiveDateTime;
                }
            }

            /// <summary>
            /// Updates the group members IsArchived value from the group's IsArchived value.
            /// </summary>
            /// <param name="rockContext">The rock context.</param>
            /// <param name="originalIsArchived">if set to <c>true</c> [original is archived].</param>
            /// <param name="originalArchivedDateTime">The original archived date time.</param>
            /// <param name="newIsArchived">if set to <c>true</c> [new is archived].</param>
            /// <param name="newArchivedDateTime">The new archived date time.</param>
            private void UpdateGroupMembersArchivedValueFromGroupArchivedValue( RockContext rockContext, bool originalIsArchived, DateTime? originalArchivedDateTime, bool newIsArchived, DateTime? newArchivedDateTime )
            {
                if ( originalIsArchived == newIsArchived || Entity.Id == 0 )
                {
                    // only change GroupMember archived value if the Group's archived value was changed 
                    return;
                }

                // IMPORTANT: When dealing with Archived Groups or GroupMembers, we always need to get
                // a query without the "filter" (AsNoFilter) that comes from the GroupConfiguration and/or
                // GroupMemberConfiguration because otherwise the query will not include archived items.
                var groupMemberQuery = new GroupMemberService( rockContext ).AsNoFilter().Where( a => a.GroupId == Entity.Id );

                if ( newIsArchived )
                {
                    // group IsArchived was changed from false to true, so change all archived GroupMember's IsArchived to true and stamp their IsArchivedDateTime to be the same as the group's IsArchivedDateTime.
                    var membersToArchiveQuery = groupMemberQuery.Where( a => !a.IsArchived );

                    rockContext.BulkUpdate( membersToArchiveQuery, m => new GroupMember
                    {
                        IsArchived = true,
                        ArchivedDateTime = newArchivedDateTime
                    } );
                }
                else if ( originalArchivedDateTime.HasValue )
                {
                    // group IsArchived was changed from true to false, so change all archived GroupMember's IsArchived if their ArchivedDateTime is within 24 hours of the Group's ArchivedDateTime
                    var membersToUnarchiveQuery = groupMemberQuery.Where( a => a.IsArchived && a.ArchivedDateTime.HasValue && Math.Abs( SqlFunctions.DateDiff( "hour", a.ArchivedDateTime.Value, originalArchivedDateTime.Value ).Value ) < 24 );

                    rockContext.BulkUpdate( membersToUnarchiveQuery, m => new GroupMember
                    {
                        IsArchived = false,
                        ArchivedDateTime = newArchivedDateTime
                    } );
                }
            }

            private Task ValidateAndReactivateGroupMembers( List<int> membersToReactivateIds, DateTime? newInactiveDateTime )
            {
                try
                {
                    const int validationBatchSize = 1000;

                    for ( int i = 0; i < membersToReactivateIds.Count; i += validationBatchSize )
                    {
                        var batchIds = membersToReactivateIds.Skip( i ).Take( validationBatchSize ).ToList();
                        var validMemberIds = new List<int>();

                        try
                        {
                            using ( var batchContext = RockApp.Current.CreateRockContext() )
                            {
                                batchContext.Database.SetCommandTimeout( 180 );
                                var groupMemberService = new GroupMemberService( batchContext );

                                var batchMembers = groupMemberService.Queryable()
                                    .AsNoTracking()
                                    .Where( m => batchIds.Contains( m.Id ) )
                                    .ToList();

                                foreach ( var member in batchMembers )
                                {
                                    if ( member.IsValidGroupMember( batchContext ) )
                                    {
                                        validMemberIds.Add( member.Id );
                                    }
                                }

                                if ( validMemberIds.Any() )
                                {
                                    var membersToReactivateQuery = new GroupMemberService( batchContext )
                                        .Queryable()
                                        .Where( m => validMemberIds.Contains( m.Id ) );

                                    batchContext.BulkUpdate( membersToReactivateQuery, m => new GroupMember
                                    {
                                        GroupMemberStatus = GroupMemberStatus.Active,
                                        InactiveDateTime = newInactiveDateTime
                                    } );
                                }
                            }
                        }
                        catch ( Exception ex )
                        {
                            ExceptionLogService.LogException( ex );
                        }
                    }
                }
                catch ( Exception ex )
                {
                    ExceptionLogService.LogException( ex );
                }

                return Task.CompletedTask;
            }
        }
    }
}