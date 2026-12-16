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
using System.Diagnostics;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Crm.ConnectionStatusChangeReport;
using Rock.Data;
using Rock.Tests.Integration.TestData.Crm;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.Constants;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Crm
{
    /// <summary>
    /// Create and manage test data for the Rock CRM module.
    /// </summary>
    [TestClass]
    [TestCategory( "Crm.ConnectionStatusChangeReport" )]
    public class ConnectionStatusChangeReportTests : DatabaseTestsBase
    {
        private readonly int _InvalidCampusId = 99;
        private readonly int _MainCampusId = 1;

        #region Initialization

        /// <summary>
        /// Runs before any tests in this class are executed.
        /// </summary>
        [ClassInitialize]
        public static void ClassInitialize( TestContext testContext )
        {
            HistoryDataFactory.AddSampleData();
        }

        /// <summary>
        /// Runs after all tests in this class is executed.
        /// </summary>
        [ClassCleanup]
        public static void ClassCleanup()
        {
            if ( IsContainersEnabled )
            {
                return;
            }

            HistoryDataFactory.RemoveSampleData();
        }

        #endregion

        #region Tests

        /// <summary>
        /// Verify the report can be correctly filtered by Campus.
        /// </summary>
        [TestMethod]
        public void FilterByCampus_MatchesExist_ShouldReturnPeopleInMatchedCampusOnly()
        {
            var dataContext = RockApp.Current.CreateRockContext();

            // Get an unfiltered report and verify that it contains records for Campus "Main".
            // This establishes the baseline for the test.
            var baselineReport = GetBaselineReport( dataContext );

            Assert.IsTrue( baselineReport.ChangeEvents.Any( x => x.CampusId == _MainCampusId ), "History events expected but not found. [Campus=(unfiltered)" );

            // The standard test data set does not currently have data for people in multiple campuses.
            // As an alternative, create a filtered report for a non-existent Campus and verify that no records are returned.
            var settings = new ConnectionStatusChangeReportSettings();

            settings.CampusId = _InvalidCampusId;

            var reportService = new ConnectionStatusChangeReportBuilder( dataContext, settings );

            var reportFiltered = reportService.CreateReport();

            Assert.IsFalse( reportFiltered.ChangeEvents.Any( x => x.CampusId == _MainCampusId ), "History events found but not expected. [CampusId=999]" );
        }

        /// <summary>
        /// Verify the report can be correctly filtered by Date.
        /// </summary>
        /// <remarks>
        /// We only test one type of time period filter here, but if it passes we can assume that all are good;
        /// the time period filter should always resolve to a start and end date if it is working correctly.
        /// </remarks>
        [TestMethod]
        public void FilterByCurrentYear_MatchesExist_ShouldReturnChangesInCurrentYearOnly()
        {
            var dataContext = RockApp.Current.CreateRockContext();
            var baselineReport = GetBaselineReport( dataContext );

            // Get an unfiltered report and verify that it contains records for this year and previous years.
            // This establishes the baseline for the test.
            var currentYear = RockDateTime.Now.Year;

            Assert.IsTrue( baselineReport.ChangeEvents.Any( x => x.EventDate.Year == currentYear ), "History events expected but not found. [EventDate=(current year)" );
            Assert.IsTrue( baselineReport.ChangeEvents.Any( x => x.EventDate.Year == ( currentYear - 1 ) ), "History events expected but not found. [EventDate=(previous year)" );

            // Create a filtered report for current year only.
            var settings = new ConnectionStatusChangeReportSettings();

            settings.ReportPeriod.SetToCurrentPeriod( TimePeriodUnitSpecifier.Year );

            var reportService = new ConnectionStatusChangeReportBuilder( dataContext, settings );

            var reportFiltered = reportService.CreateReport();

            Assert.IsFalse( reportFiltered.ChangeEvents.Any( x => x.EventDate.Year != currentYear ), "History events found but not expected. [EventDate != (current year)]" );
        }

        /// <summary>
        /// Verify the correct result when a Status Filter is set for both Original Value and Updated Value.
        /// </summary>
        [TestMethod]
        public void FilterByStatus_OriginalAndUpdatedStatusSpecified_ShouldReturnMatchingStatusesOnly()
        {
            var dataContext = RockApp.Current.CreateRockContext();

            var settings = new ConnectionStatusChangeReportSettings();

            ConnectionStatusChangeReportBuilder reportBuilder;
            ConnectionStatusChangeReportData report;

            var memberConnectionStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_MEMBER );
            var attendeeConnectionStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_ATTENDEE );
            var visitorConnectionStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_VISITOR );
            var prospectConnectionStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_PROSPECT );

            // Get an unfiltered report.
            // The unfiltered data should contain Original Status=[Attendee|Prospect].
            var baselineReport = GetBaselineReport( dataContext );

            Assert.IsTrue( baselineReport.ChangeEvents.Any( x => x.OldConnectionStatusId == attendeeConnectionStatusId ), "Status expected but not found. [Status=Attendee]" );
            Assert.IsTrue( baselineReport.ChangeEvents.Any( x => x.OldConnectionStatusId == prospectConnectionStatusId ), "Status expected but not found. [Status=Prospect]" );

            // Get a filtered report: Original Status=Attendee, UpdatedStatus=Member.
            // The filtered data should only contain Original Status=Attendee.
            settings.FromConnectionStatusId = attendeeConnectionStatusId;
            settings.ToConnectionStatusId = memberConnectionStatusId;

            reportBuilder = new ConnectionStatusChangeReportBuilder( dataContext, settings );

            report = reportBuilder.CreateReport();

            Assert.IsFalse( report.ChangeEvents.Any( x => x.OldConnectionStatusId != attendeeConnectionStatusId ), "Status found but not expected." );
        }

        /// <summary>
        /// Verify the correct result when a Status Filter is set for Updated Value only.
        /// </summary>
        [TestMethod]
        public void FilterByStatus_OriginalStatusIsUnspecified_ShouldReturnAllStatuses()
        {
            var dataContext = RockApp.Current.CreateRockContext();

            var settings = new ConnectionStatusChangeReportSettings();

            ConnectionStatusChangeReportBuilder reportBuilder;
            ConnectionStatusChangeReportData report;

            var attendeeStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_ATTENDEE );
            var memberStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_MEMBER );

            // Get an unfiltered report.
            // The unfiltered data should contain at least one record that is a transition from Visitor.
            var baselineReport = GetBaselineReport( dataContext );

            Assert.IsTrue( baselineReport.ChangeEvents.Any( x => x.OldConnectionStatusId == attendeeStatusId ), "Status expected but not found. [Status=Attendee]" );

            // Get a filtered report: Original Status=Attendee, UpdatedStatus=Member.
            reportBuilder = new ConnectionStatusChangeReportBuilder( dataContext, settings );

            settings.ToConnectionStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_MEMBER );

            report = reportBuilder.CreateReport();

            // The report should include events for new people, represented by a change from (null) --> (some status).
            Assert.IsTrue( report.ChangeEvents.Any( x => string.IsNullOrEmpty( x.OldConnectionStatusName ) ), "Status expected but not found. [OldStatus=(empty)]" );
        }

        /// <summary>
        /// Verify the correct result when a Status Filter is set for Original Value only.
        /// </summary>
        [TestMethod]
        public void FilterByStatus_UpdatedStatusUnspecified_ShouldReturnAllStatuses()
        {
            var dataContext = RockApp.Current.CreateRockContext();

            var settings = new ConnectionStatusChangeReportSettings();

            ConnectionStatusChangeReportBuilder reportBuilder;
            ConnectionStatusChangeReportData report;

            var attendeeStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_ATTENDEE );
            var memberStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_MEMBER );

            // Get an unfiltered report.
            // The unfiltered data should contain at least one record that is a transition from Visitor.
            var baselineReport = GetBaselineReport( dataContext );

            Assert.IsTrue( baselineReport.ChangeEvents.Any( x => x.OldConnectionStatusId == attendeeStatusId ), "Status expected but not found. [Status=Attendee]" );

            // Get a filtered report: Original Status=Attendee, UpdatedStatus=Member.
            settings.ToConnectionStatusId = GetStatusValueIdOrThrow( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_MEMBER );

            reportBuilder = new ConnectionStatusChangeReportBuilder( dataContext, settings );

            report = reportBuilder.CreateReport();

            // The report should include events for new people, represented by a change from (null) --> (some status).
            Assert.IsTrue( report.ChangeEvents.Any( x => string.IsNullOrEmpty( x.OldConnectionStatusName ) ), "Status expected but not found. [OldStatus=(empty)]" );
        }

        /// <summary>
        /// Verify the correct result when a Status Filter is set for Original Value only.
        /// </summary>
        [TestMethod]
        [TestProperty( "Purpose", TestPurposes.Performance )]
        public void Performance_LargeHistoryDataSet_ShouldNotTimeout()
        {
            int monthsToInclude = 2;

            var periodStart = new DateTime( RockDateTime.Now.Year, RockDateTime.Now.Month, 1 );

            // Run a series of monthly reports throughout the year to test performance for various time periods.
            for ( int i = 1; i <= 12; i++ )
            {
                var dataContext = RockApp.Current.CreateRockContext();

                periodStart = periodStart.AddMonths( monthsToInclude * -1 );

                var nextPeriodEnd = periodStart.AddMonths( monthsToInclude ).AddDays( -1 );

                var settings = new ConnectionStatusChangeReportSettings();

                settings.ReportPeriod.SetToSpecificDateRange( periodStart, nextPeriodEnd );

                ConnectionStatusChangeReportBuilder reportBuilder;
                ConnectionStatusChangeReportData report;

                // Get an unfiltered report.
                // The unfiltered data should contain at least one record that is a transition from Visitor.
                reportBuilder = new ConnectionStatusChangeReportBuilder( dataContext, settings );

                var watch = new Stopwatch();

                watch.Start();

                report = reportBuilder.CreateReport();

                watch.Stop();

                Debug.Print( $"Pass {i:00}: Period={report.StartDate:dd-MMM-yy} - {report.EndDate:dd-MMM-yy}, Events={report.ChangeEvents.Count}, Execution Time={watch.Elapsed.TotalSeconds}s" );
            }
        }

        #endregion

        #region Support Methods

        private static ConnectionStatusChangeReportData _BaselineReport;

        /// <summary>
        /// Returns a report that contains all of the available test data for comparison results.
        /// </summary>
        /// <returns></returns>
        private static ConnectionStatusChangeReportData GetBaselineReport( RockContext dataContext )
        {
            if ( _BaselineReport == null )
            {
                var settings = new ConnectionStatusChangeReportSettings();

                ConnectionStatusChangeReportBuilder reportBuilder;

                // Get an unfiltered report.
                reportBuilder = new ConnectionStatusChangeReportBuilder( dataContext, settings );

                _BaselineReport = reportBuilder.CreateReport();
            }

            return _BaselineReport;
        }

        /// <summary>
        /// Returns a Connection Status DefinedValueId by Guid or throws an exception.
        /// </summary>
        /// <remarks>
        /// Statuses are found by their system Guid, not their name. The sample
        /// data renames Rock's statuses (Member is "Engaged", Attendee is
        /// "Connected"), but keeps their Guids.
        /// </remarks>
        /// <param name="statusGuid">The system Guid of the connection status.</param>
        /// <returns>The Id of the connection status value.</returns>
        private int GetStatusValueIdOrThrow( string statusGuid )
        {
            var connectionStatus = DefinedValueCache.Get( statusGuid.AsGuid() );

            Assert.IsNotNull( connectionStatus, $"Connection Status not found. [Guid={statusGuid}]" );

            return connectionStatus.Id;
        }

        #endregion
    }
}
