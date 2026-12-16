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
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo( "Rock.AI.Agent" )]
[assembly: InternalsVisibleTo( "Rock.AI.Agent.Tests" )]
[assembly: InternalsVisibleTo( "Rock.Blocks" )]
[assembly: InternalsVisibleTo( "Rock.CodeGeneration" )]
[assembly: InternalsVisibleTo( "Rock.Data.Migrations" )]
[assembly: InternalsVisibleTo( "Rock.Data.Migrations.Tests.Integration" )]
[assembly: InternalsVisibleTo( "Rock.ModelMapBuilder" )]
[assembly: InternalsVisibleTo( "Rock.Oidc" )]
[assembly: InternalsVisibleTo( "Rock.RealTime.Dynamic" )]
[assembly: InternalsVisibleTo( "Rock.Security.Authentication.Auth0" )]
[assembly: InternalsVisibleTo( "Rock.Rest" )]
[assembly: InternalsVisibleTo( "Rock.SchemaCheck" )]
[assembly: InternalsVisibleTo( "Rock.Tests.Shared" )]
[assembly: InternalsVisibleTo( "Rock.Tests" )]
[assembly: InternalsVisibleTo( "Rock.Tests.Integration" )]
[assembly: InternalsVisibleTo( "Rock.Tests.Integration.Performance" )]
[assembly: InternalsVisibleTo( "Rock.Tests.Performance" )]
[assembly: InternalsVisibleTo( "Rock.Update" )]
[assembly: InternalsVisibleTo( "Rock.WebStartup" )]
[assembly: InternalsVisibleTo( "Rock.AI.OpenAI" )]
[assembly: InternalsVisibleTo( "Rock.Security.Authentication.Auth0" )]
[assembly: InternalsVisibleTo( "DynamicProxyGenAssembly2" )] // Used by Moq

// Register friendly logging category names.
[assembly: Rock.Logging.RockLoggingCategory( "Rock" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Jobs" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Bus" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Communication" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Core.Automation" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Financial" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Lava" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Model" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Oidc" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Transactions" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Transactions.RockQueue" )]
[assembly: Rock.Logging.RockLoggingCategory( "Rock.Web" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.Blocks" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.App_Code.TwilioDefaultResponseAsync" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.App_Code.TwilioSendGrid" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.Blocks.CheckIn.AttendanceAnalytics" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.Blocks.Cms.ContentChannelItemList" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.Blocks.Crm.BulkUpdate" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.Blocks.Crm.PersonMerge" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.Blocks.Examples.SampleData" )]
[assembly: Rock.Logging.RockLoggingCategory( "RockWeb.Blocks.Security.PhoneNumberIdentification" )]

/*
    10/29/26 - CLAUDE

    Type forwarding exists so plugins compiled against an older Rock.dll keep
    resolving types that moved to other assemblies. On .NET every plugin must
    be recompiled anyway, and many of the forwarded enums live in a different
    namespace there (Rock.Enums.[Domain] instead of Rock.Model), so the
    forwards are only declared for the .NET Framework build.

    Reason: Type forwards are only needed for .NET Framework plugin compatibility.
*/
#if !NET
// The following type forwardings were setup in Rock 1.13.0
[assembly: TypeForwardedTo( typeof( Rock.RockObsolete ) )]
[assembly: TypeForwardedTo( typeof( Rock.RockDateTime ) )]
[assembly: TypeForwardedTo( typeof( Rock.Utility.RockColor ) )]

// The following type forwardings were setup in Rock 1.14.0
[assembly: TypeForwardedTo( typeof( Rock.Model.Gender ) )]

// The following type forwardings were setup in Rock 1.15.0
[assembly: TypeForwardedTo( typeof( Rock.Model.CommunicationStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.BlockLocation ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ContentControlType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ContentChannelItemStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ContentChannelDateType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.TagType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.DisplayInNavWhen ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.PersistedDatasetDataFormat ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.PersistedDatasetScriptType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.SiteType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.CommunicationRecipientStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.SegmentCriteria ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.NotificationClassification ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ConnectionRequestViewModelSortProperty ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ConnectionTypeViewMode ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ConnectionWorkflowTriggerType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.GroupRequirementsFilter ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AddressInvalidReason ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AuditType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.CameraBarcodeConfiguration ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ChangeType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ColorDepth ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.FollowingSuggestedStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.Format ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.JobNotificationStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.KioskType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.MatchFlag ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.MoveType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.NcoaType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.NoteApprovalStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.PrintFrom ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.PrintTo ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.Processed ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.Resolution ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.SignatureDocumentStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.SignatureType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.SpecialRole ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.UpdatedAddressType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AgeClassification) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AssessmentRequestStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AttendanceGraphBy) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AuthenticationServiceType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.EmailPreference) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.PersonalizationType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.RegistrantsSameFamily) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.RegistrarOption) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.RegistrationCostSummaryType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.RegistrationFeeType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.RegistrationFieldSource) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.RegistrationPersonFieldType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.RSVP) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.SessionStatus) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.SignatureDocumentAction) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.StreakOccurrenceFrequency) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.StreakStructureType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AlertType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.BatchStatus) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.BenevolenceWorkflowTriggerType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.FinancialScheduledTransactionStatus) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.MICRStatus) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.TransactionGraphBy) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AppliesToAgeClassification) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AttendanceRecordRequiredForCheckIn) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.AttendanceRule) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.DueDateType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.FilterExpressionType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.GroupCapacityRule) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.GroupMemberStatus) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.MeetsGroupRequirement) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.MetricNumericDataType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.MetricValueType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ParticipationType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ReportFieldType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.RequirementCheckType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.UnitType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.WorkflowActionFormPersonEntryOption) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.WorkflowLoggingLevel) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.WorkflowTriggerType) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.WorkflowTriggerValueChangeType) )]
[assembly: TypeForwardedTo( typeof( Rock.Utility.TimeIntervalUnit ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ScheduledAttendanceItemMatchesPreference ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ScheduledAttendanceItemStatus ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.SchedulerResourceGroupMemberFilterType ) )]

// The following type forwardings were setup in Rock 1.16.6
[assembly: TypeForwardedTo( typeof( Rock.Model.ComparisonType ) )]

// The following type forwardings were setup in Rock 17.0
[assembly: TypeForwardedTo( typeof( Rock.Reporting.FilterMode ) )]

// The following type forwardings were setup in Rock 17.1
[assembly: TypeForwardedTo( typeof(Rock.Media.MediaElementQuality ) )]

// The following type forwardings were setup in Rock 19.0.4
[assembly: TypeForwardedTo( typeof( Rock.Model.GroupLocationPickerMode ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.GroupMemberWorkflowTriggerType ) )]
[assembly: TypeForwardedTo( typeof( Rock.Model.ScheduleType ) )]

// The following type forwardings were setup in Rock 19.0.5
[assembly: TypeForwardedTo( typeof( Rock.Model.ConnectionState ) )]

// The following type forwardings were setup in Rock 19.0.6
[assembly: TypeForwardedTo( typeof( Rock.Utility.FamilyLimits ) )]
[assembly: TypeForwardedTo( typeof( Rock.Utility.CreateConnectionRequestOptions ) )]

// The following type forwardings were setup in Rock 20.0.1
[assembly: TypeForwardedTo( typeof( Rock.Model.ReminderNotificationType ) )]

// The following type forwardings were setup in Rock 20.0.3
[assembly: TypeForwardedTo( typeof( Rock.Model.AddressStatus ) )]

// The following type forwardings were setup in Rock 20.0.4
[assembly: TypeForwardedTo( typeof( Rock.Utility.Enums.ElevatedSecurityLevel ) )] 
[assembly: TypeForwardedTo( typeof( Rock.Utility.Enums.AccountProtectionProfile ) )]

// The following type forwardings were setup in Rock 21.0.2
[assembly: TypeForwardedTo( typeof( Rock.Model.RegistrationNotify ) )]
#endif
