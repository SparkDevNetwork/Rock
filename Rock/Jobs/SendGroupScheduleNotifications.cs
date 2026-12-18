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

using Microsoft.EntityFrameworkCore;

using Rock.Attribute;
using Rock.Communication;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Jobs
{
    /// <summary>
    /// Sends Group Scheduling Confirmations and Reminders to people that haven't been notified yet.
    /// </summary>
    [DisplayName( "Send Group Schedule Confirmations and Reminders" )]
    [Description( "Sends Group Scheduling Confirmations and Reminders to people that haven't been notified yet. Only Email and SMS are supported. PUSH is not supported." )]

    [GroupField(
        "Group Filter",
        Key = AttributeKey.RootGroup,
        Description = "Only people in or under this group will receive the schedule notifications.",
        IsRequired = false,
        Order = 0 )]
    [DataViewField(
        "Groups Data View Filter",
        Description = "Only groups returned from this data view will be considered (child groups are not included).",
        EntityType = typeof( Rock.Model.Group ),
        Key = AttributeKey.GroupDataView,
        IsRequired = false,
        Order = 1 )]
    [IntegerField(
        "Command Timeout",
        Key = AttributeKey.CommandTimeoutSeconds,
        Description = "Maximum amount of time (in seconds) to wait for the SQL operation to complete. Leave blank to use the default for this job (180).",
        IsRequired = false,
        DefaultIntegerValue = 180,
        Category = "General",
        Order = 2 )]
    public class SendGroupScheduleNotifications : RockJob
    {
        #region Attribute Keys

        /// <summary>
        /// Keys to use for Job Attributes
        /// </summary>
        private static class AttributeKey
        {
            /// <summary>
            /// The root group
            /// </summary>
            public const string RootGroup = "RootGroup";

            /// <summary>
            /// The group data view
            /// </summary>
            public const string GroupDataView = "GroupDataView";

            /// <summary>
            /// The command timeout in seconds
            /// </summary>
            public const string CommandTimeoutSeconds = "CommandTimeoutSeconds";
        }

        #endregion Attribute Keys

        /// <summary>
        /// Empty constructor for job initialization
        /// <para>
        /// Jobs require a public empty constructor so that the
        /// scheduler can instantiate the class whenever it needs.
        /// </para>
        /// </summary>
        public SendGroupScheduleNotifications()
        {
        }

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Sends schedule confirmation requests and reminders to people who are scheduled to serve, by email or SMS. It records each one so it is not sent twice.

                Settings:
                - RootGroup: Guid of a group, from ListGroups. Only this group and the groups below it are included. Set RootGroup or GroupDataView, not both. Blank for both includes every group.
                - GroupDataView: Guid of a data view of groups, from ListDataViews. Groups below them are not included.
                - CommandTimeoutSeconds: seconds a SQL command may run. Blank uses 180.

                Example settings (replace each Guid that starts with 00000000 with a real one):
                [
                    { "key": "RootGroup", "value": "00000000-0000-0000-0000-000000000001" },
                    { "key": "GroupDataView", "value": "" },
                    { "key": "CommandTimeoutSeconds", "value": "180" }
                ]
                """;
        }

        /// <inheritdoc cref="RockJob.Execute()"/>
        public override void Execute()
        {
            var rootGroupGuid = GetAttributeValue( AttributeKey.RootGroup ).AsGuidOrNull();
            var groupDataViewGuid = GetAttributeValue( AttributeKey.GroupDataView ).AsGuidOrNull();
            var commandTimeoutSeconds = GetAttributeValue( AttributeKey.CommandTimeoutSeconds ).AsIntegerOrNull() ?? 180;

            var confirmationSends = SendGroupScheduleConfirmationCommunications( rootGroupGuid, groupDataViewGuid, commandTimeoutSeconds );
            var reminderSends = SendGroupScheduleReminderCommunications( rootGroupGuid, groupDataViewGuid, commandTimeoutSeconds );

            var exceptionMessage = string.Empty;

            if ( confirmationSends.Errors.Any() )
            {
                exceptionMessage = "One or more errors occurred when sending confirmations: " + Environment.NewLine + confirmationSends.Errors.AsDelimited( Environment.NewLine );
            }

            if ( reminderSends.Errors.Any() )
            {
                if ( exceptionMessage.IsNotNullOrWhiteSpace() )
                {
                    exceptionMessage += Environment.NewLine;
                }

                exceptionMessage += "One or more errors occurred when sending reminders: " + Environment.NewLine + reminderSends.Errors.AsDelimited( Environment.NewLine );
            }

            if ( exceptionMessage.IsNotNullOrWhiteSpace() )
            {
                throw new Exception( exceptionMessage );
            }

            this.Result = $@"{confirmationSends.MessagesSent} confirmation messages were sent.
                                {reminderSends.MessagesSent} reminder messages were sent.";
        }

        /// <summary>
        /// Sends the group schedule confirmations.
        /// </summary>
        /// <param name="rootGroupGuid">The root group unique identifier.</param>
        /// <param name="groupDataViewGuid">The guid for the group data view.</param>
        /// <param name="commandTimeoutSeconds">The command timeout seconds.</param>
        private SendMessageResult SendGroupScheduleConfirmationCommunications( System.Guid? rootGroupGuid, System.Guid? groupDataViewGuid, int commandTimeoutSeconds )
        {
            List<Person> personsScheduled = new List<Person>();
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                rockContext.Database.SetCommandTimeout( commandTimeoutSeconds );
                List<int> groupIds = new List<int>();
                var groupService = new GroupService( rockContext );
                var attendanceService = new AttendanceService( rockContext );

                // Get all who have not already been notified( attendance.ScheduleConfirmationSent = false ) and who have been requested to attend.
                var sendConfirmationAttendancesQuery = new AttendanceService( rockContext )
                    .GetPendingAndAutoAcceptScheduledConfirmations()
                    .Where( a => a.ScheduleConfirmationSent != true );

                // if the root group is configured on the Job then limit to the group and its child groups
                if ( rootGroupGuid.HasValue )
                {
                    var parentGroup = groupService.Get( rootGroupGuid.Value );
                    groupIds.Add( parentGroup.Id );
                    var groupChildrenIds = groupService.GetAllDescendentGroupIds( parentGroup.Id, false );
                    groupIds.AddRange( groupChildrenIds );
                    sendConfirmationAttendancesQuery = sendConfirmationAttendancesQuery.Where( a => groupIds.Contains( a.Occurrence.GroupId.Value ) );
                }

                // if the group data view guid is configured on the Job then limit to selected groups in the data view not considering child groups
                if ( groupDataViewGuid.HasValue )
                {
                    var groupDataView = DataViewCache.Get( groupDataViewGuid.Value );
                    groupIds.AddRange( groupDataView.GetEntityIds( new Reporting.GetQueryableOptions { DatabaseTimeoutSeconds = commandTimeoutSeconds } ) );
                    sendConfirmationAttendancesQuery = sendConfirmationAttendancesQuery.Where( a => groupIds.Contains( a.Occurrence.GroupId.Value ) );
                }

                var currentDateTime = RockDateTime.Now;
                var currentDate = RockDateTime.Now.Date;

                // limit to confirmation offset window
                sendConfirmationAttendancesQuery = sendConfirmationAttendancesQuery
                    .Where( a => a.Occurrence.Group.GroupType.ScheduleConfirmationEmailOffsetDays.HasValue )
                    .Where( a => !a.Occurrence.ScheduleId.HasValue || a.StartDateTime >= currentDateTime )
#if REVIEW_NETFRAMEWORK
                    .Where( a => System.Data.Entity.SqlServer.SqlFunctions.DateDiff( "day", currentDate, a.Occurrence.OccurrenceDate ) <= a.Occurrence.Group.GroupType.ScheduleConfirmationEmailOffsetDays.Value );
#else
                    .Where( a => Microsoft.EntityFrameworkCore.EF.Functions.DateDiffDay( currentDate, a.Occurrence.OccurrenceDate ) <= a.Occurrence.Group.GroupType.ScheduleConfirmationEmailOffsetDays.Value );
#endif

                var messageResult = attendanceService.SendScheduleConfirmationCommunication( sendConfirmationAttendancesQuery );
                rockContext.SaveChanges();

                return messageResult;
            }
        }

        /// <summary>
        /// Sends the group schedule reminders.
        /// </summary>
        /// <param name="rootGroupGuid">The root group unique identifier.</param>
        /// <param name="groupDataViewGuid">The guid for the group data view.</param>
        /// <param name="commandTimeoutSeconds">The command timeout seconds.</param>
        private SendMessageResult SendGroupScheduleReminderCommunications( System.Guid? rootGroupGuid, System.Guid? groupDataViewGuid, int commandTimeoutSeconds )
        {
            List<Person> personsScheduled = new List<Person>();
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                rockContext.Database.SetCommandTimeout( commandTimeoutSeconds );
                List<int> groupIds = new List<int>();
                var groupService = new GroupService( rockContext );
                var attendanceService = new AttendanceService( rockContext );

                /*
                     12/16/2025 - MSE

                     AttendanceOccurrence.OccurrenceDate stores only a date value and does not include a time.
                     The previous query relied on date-only comparisons, which allowed reminder notifications
                     to be sent later in the same day even after the scheduled start time had already passed.

                     Attendance.StartDateTime is initialized to the scheduled start time
                     ( OccurrenceDate + Schedule.StartTimeOfDay ) when an individual is scheduled.
                     If the individual later checks in, this value may be updated to the actual check-in time.
                     Either way, StartDateTime provides a reliable date and time value for determining
                     whether we should send a reminder notification.

                     Reason: Prevent schedule reminder messages from being sent after an occurrence has already begun.
                */
                var currentDateTime = RockDateTime.Now;
                var currentDate = RockDateTime.Now.Date;

                // Get all who have not already been notified( attendance.ScheduleReminderSent = false ) and who have been requested to attend.
                var sendReminderAttendancesQuery = new AttendanceService( rockContext )
                    .GetConfirmedScheduled()
                    .Where( a => a.Occurrence.OccurrenceDate >= currentDate )
                    .Where( a => !a.Occurrence.ScheduleId.HasValue || a.StartDateTime >= currentDateTime )
                    .Where( a => a.ScheduleReminderSent != true );

                // if the root group is configured on the Job then limit to the group and its child groups
                if ( rootGroupGuid.HasValue )
                {
                    var parentGroup = groupService.Get( rootGroupGuid.Value );
                    groupIds.Add( parentGroup.Id );
                    var groupChildrenIds = groupService.GetAllDescendentGroupIds( parentGroup.Id, false );
                    groupIds.AddRange( groupChildrenIds );
                    sendReminderAttendancesQuery = sendReminderAttendancesQuery.Where( a => groupIds.Contains( a.Occurrence.GroupId.Value ) );
                }

                // if the group data view guid is configured on the Job then limit to selected groups in the data view not considering child groups
                if ( groupDataViewGuid.HasValue )
                {
                    var groupDataView = new DataViewService( rockContext ).Get( groupDataViewGuid.Value );
                    var groupsQuery = groupDataView.GetQuery( new DataViewGetQueryArgs { DatabaseTimeoutSeconds = commandTimeoutSeconds } ) as IQueryable<Group>;
                    groupIds.AddRange( groupsQuery.Select( a => a.Id ).ToList() );
                    sendReminderAttendancesQuery = sendReminderAttendancesQuery.Where( a => groupIds.Contains( a.Occurrence.GroupId.Value ) );
                }

                // limit to ones that have an offset window for either the GroupType or for the Person in the group
                sendReminderAttendancesQuery = sendReminderAttendancesQuery
                    .Where( a => a.Occurrence.Group.GroupType.ScheduleReminderEmailOffsetDays.HasValue
                        || a.Occurrence.Group.Members.Where( m => m.PersonId == a.PersonAlias.PersonId )
                            .OrderBy( r => r.GroupRole.IsLeader )
                            .FirstOrDefault()
                            .ScheduleReminderEmailOffsetDays.HasValue );

                // filter out any Group Member that has selected "Do not send a reminder"
                sendReminderAttendancesQuery = sendReminderAttendancesQuery
                    .Where( a => a.Occurrence.Group.Members.Where( m => m.PersonId == a.PersonAlias.PersonId )
                            .OrderBy( r => r.GroupRole.IsLeader )
                            .FirstOrDefault()
                            .ScheduleReminderEmailOffsetDays != -1 );

                // limit to ones within offset
                sendReminderAttendancesQuery = sendReminderAttendancesQuery
                    .Where( a =>
#if REVIEW_NETFRAMEWORK
                        System.Data.Entity.SqlServer.SqlFunctions.DateDiff( "day", currentDate, a.Occurrence.OccurrenceDate )
#else
                        Microsoft.EntityFrameworkCore.EF.Functions.DateDiffDay( currentDate, a.Occurrence.OccurrenceDate )
#endif
                            <= ( a.Occurrence.Group.Members.Where( m => m.PersonId == a.PersonAlias.PersonId )
                                .OrderBy( r => r.GroupRole.IsLeader )
                                .FirstOrDefault()
                                .ScheduleReminderEmailOffsetDays ?? a.Occurrence.Group.GroupType.ScheduleReminderEmailOffsetDays ) );

                var messageResult = attendanceService.SendScheduleReminderSystemCommunication( sendReminderAttendancesQuery );
                rockContext.SaveChanges();

                return messageResult;
            }
        }
    }
}
