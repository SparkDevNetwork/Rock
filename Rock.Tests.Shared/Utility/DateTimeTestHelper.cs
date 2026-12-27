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
using System.Diagnostics;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using TimeZoneConverter;

namespace Rock.Tests.Shared.Utility
{
    /// <summary>
    /// A helper class for testing components related to date/time.
    /// </summary>
    public class DateTimeTestHelper
    {
        /// <summary>
        /// Sets the RockDateTime timezone.
        /// </summary>
        /// <remarks>
        /// A component that reads <see cref="RockDateTime.OrgTimeZoneInfo"/> once
        /// and caches it keeps using the old zone after this call. The Lava Fluid
        /// engine is one: it copies the zone into its template options when it is
        /// initialized. Nothing is notified from here, so such a component has to
        /// be built after the zone is set rather than before. The Lava tests get
        /// that for free, because LavaRenderTestHelper builds a new engine inside
        /// every ExecuteForActiveEngines call.
        /// </remarks>
        /// <param name="tz">The time zone to make the organization time zone.</param>
        public static void SetRockTimeZone( TimeZoneInfo tz )
        {
            RockDateTime.Initialize( tz );
        }

        /// <summary>
        /// Sets the RockDateTime timezone to the current system local timezone.
        /// </summary>
        public static void SetRockDateTimeToLocalTimezone()
        {
            SetRockTimeZone( TimeZoneInfo.Local );
        }

        /// <summary>
        /// Gets a set of DateTime values paired with the integer "date key"
        /// (yyyyMMdd) they are expected to produce. Used to verify the computed
        /// <c>*DateKey</c> properties on entities that participate in analytics joins.
        /// </summary>
        /// <returns>A dictionary keyed by the expected date key with the source date as the value.</returns>
        public static Dictionary<int, DateTime> GetDateKeyTestData()
        {
            return new Dictionary<int, DateTime>
            {
                { 20100131, Convert.ToDateTime( "2010-1-31" ) },
                { 20101231, Convert.ToDateTime( "2010-12-31" ) },
                { 20101201, Convert.ToDateTime( "2010-12-1" ) },
                { 20100101, Convert.ToDateTime( "2010-1-1" ) },
                { 20160229, Convert.ToDateTime( "2016-02-29" ) },
            };
        }

        /// <summary>
        /// Sets the RockDateTime timezone to a region that is ahead of UTC time (UTC+HH:MM).
        /// This configuration simulates a Rock server hosted in a different timezone to the Rock organization.
        /// </summary>
        public static void SetRockDateTimeToUtcPositiveTimezone()
        {
            var tz = GetTestTimeZoneForUtcPositive();
            SetRockTimeZone( tz );
        }

        /// <summary>
        /// Sets the RockDateTime timezone to a value that behind UTC time (UTC-HH:MM).
        /// This configuration simulates a Rock server hosted in a different timezone to the Rock organization.
        /// </summary>
        public static void SetRockDateTimeToUtcNegativeTimezone()
        {
            var tz = GetTestTimeZoneForUtcNegative();
            SetRockTimeZone( tz );
        }

        /// <summary>
        /// Sets the RockDateTime timezone to a value that is suitable for testing an operating environment
        /// in which the organization timezone supports daylight saving time.
        /// </summary>
        public static void SetRockDateTimeToDaylightSavingTimezone()
        {
            var tz = GetTestTimeZoneForDaylightSaving();
            SetRockTimeZone( tz );
        }

        /// <summary>
        /// Determines whether the time zone is the local one. On Linux the
        /// local time zone has an IANA identifier, so the identifiers of the
        /// same time zone can be different.
        /// </summary>
        /// <param name="tz">The time zone to check.</param>
        /// <returns><c>true</c> if the time zone is the local one; otherwise <c>false</c>.</returns>
        internal static bool IsLocalTimeZone( TimeZoneInfo tz )
        {
            return tz.Id == TimeZoneInfo.Local.Id || tz.HasSameRules( TimeZoneInfo.Local );
        }

        /// <summary>
        /// Determines whether the time zone has used Daylight Saving Time since
        /// the year 2000. On Linux the time zone data goes back to before 1900, so
        /// <see cref="TimeZoneInfo.SupportsDaylightSavingTime"/> is <c>true</c> even
        /// for time zones that stopped using it a long time ago.
        /// </summary>
        /// <param name="tz">The time zone to check.</param>
        /// <returns><c>true</c> if the time zone uses Daylight Saving Time; otherwise <c>false</c>.</returns>
        internal static bool ObservesDaylightSavingTime( TimeZoneInfo tz )
        {
            return tz.SupportsDaylightSavingTime
                && tz.GetAdjustmentRules().Any( r => r.DateEnd.Year >= 2000 && r.DaylightDelta != TimeSpan.Zero );
        }

        /// <summary>
        /// Gets a timezone that is different from the local timezone, suitable for testing an operating environment
        /// in which the organization timezone does not match the local system timezone.
        /// </summary>
        public static TimeZoneInfo GetTestTimeZoneForUtcPositive()
        {
            TimeZoneInfo tz;

            // Set to India Standard Time (UTC+05:30), or an alternative if that is the local timezone in the current environment.
            tz = TZConvert.GetTimeZoneInfo( "India Standard Time" );

            Assert.IsNotNull( tz, "Timezone 'IST' is not available in this environment." );

            if ( IsLocalTimeZone( tz ) )
            {
                // Set to Tokyo Standard Time aka Japan Standard Time (UTC+09:00)
                try
                {
                    tz = TimeZoneInfo.FindSystemTimeZoneById( "Tokyo Standard Time" );
                }
                catch( TimeZoneNotFoundException )
                {
                    tz = TimeZoneInfo.FindSystemTimeZoneById( "Japan Standard Time" );
                }

                Assert.IsNotNull( tz, "Timezone 'Tokyo Standard Time' or 'Japan Standard Time' is not available in this environment." );
            }

            // To simplify the process of testing date/time differences, we need to ensure that the selected timezone is not subject to Daylight Saving Time.
            // If a DST-affected timezone is used, some tests will fail when executed across DST boundary dates.
            Assert.IsFalse( ObservesDaylightSavingTime( tz ), "Test Timezone should not be configured for Daylight Saving Time (DST)." );

            return tz;
        }

        /// <summary>
        /// Gets a timezone that is different from the local timezone, suitable for testing an operating environment
        /// in which the organization timezone does not match the local system timezone.
        /// </summary>
        public static TimeZoneInfo GetTestTimeZoneForUtcNegative()
        {
            TimeZoneInfo tz;

            // Set to UCT-07:00, or an alternative if that is the local timezone in the current environment.
            tz = TimeZoneInfo.FindSystemTimeZoneById( "US Mountain Standard Time" );

            Assert.IsNotNull( tz, "Timezone 'MST' is not available in this environment." );

            if ( IsLocalTimeZone( tz ) )
            {
                // Set to UCT-07:00.
                tz = TimeZoneInfo.FindSystemTimeZoneById( "Hawaiian Standard Time" );
                Assert.IsNotNull( tz, "Timezone 'Hawaiian Standard Time' is not available in this environment." );
            }

            // To simplify the process of testing date/time differences, we need to ensure that the selected timezone is not subject to Daylight Saving Time.
            // If a DST-affected timezone is used, some tests will fail when executed across DST boundary dates.
            Assert.IsFalse( ObservesDaylightSavingTime( tz ), "Test Timezone should not be configured for Daylight Saving Time (DST)." );

            return tz;
        }

        /// <summary>
        /// Sets the RockDateTime timezone to a value that is suitable for testing an operating environment
        /// in which the organization timezone supports daylight saving time.
        /// </summary>
        public static TimeZoneInfo GetTestTimeZoneForDaylightSaving()
        {
            // Set to Central Standard Time (CST), a timezone that supports Daylight Saving Time (DST).
            var tz = TimeZoneInfo.FindSystemTimeZoneById( "Central Standard Time" );

            Assert.IsNotNull( tz, "Timezone 'CST' is not available in this environment." );

            Assert.IsTrue( tz.SupportsDaylightSavingTime, "Test Timezone should be configured for Daylight Saving Time (DST)." );

            return tz;
        }

        /// <summary>
        /// For each of the known test timezones, process the specified action.
        /// </summary>
        /// <param name="testMethod"></param>
        /// <remarks>
        /// Operations involving calendar events are sensitive to timezone conversions.
        /// In Rock, we need to be concerned with the distinction between the local server/system time and Rock time,
        /// and the effects of daylight saving time (DST) in some regions.
        /// For this reason, calendar operations need to be tested for timezones with these characteristics:
        /// * positive UTC offset
        /// * negative UTC offset
        /// * daylight saving time.
        /// </remarks>
        public static void ExecuteForTimeZones( Action<TimeZoneInfo> testMethod )
        {
            // Test the local timezone first, because if the test is broken for all timezones
            // it will be the simplest to fix.
            var timeZones = new List<TimeZoneInfo>
            {
                RockDateTime.OrgTimeZoneInfo,
                GetTestTimeZoneForUtcNegative(),
                GetTestTimeZoneForUtcPositive(),
                GetTestTimeZoneForDaylightSaving()
            };

            ExecuteForTimeZones( testMethod, timeZones );
        }

        /// <summary>
        /// For each of the specified timezones, process the specified action.
        /// </summary>
        /// <param name="testMethod"></param>
        /// <param name="timeZones"></param>
        public static void ExecuteForTimeZones( Action<TimeZoneInfo> testMethod, List<TimeZoneInfo> timeZones )
        {
            // Get the current timezone.
            var tzCurrent = RockDateTime.OrgTimeZoneInfo;

            try
            {
                // Execute the test action for each of the test timezones.
                foreach ( var timeZone in timeZones )
                {
                    Debug.WriteLine( $"**\n** Executing Test for Timezone \"{timeZone.DisplayName}\"...\n**\n" );
                    SetRockTimeZone( timeZone );

                    try
                    {
                        testMethod( timeZone );
                    }
                    catch ( Exception ex )
                    {
                        if ( timeZone.Id != tzCurrent.Id )
                        {
                            // Add timezone details to the exception.
                            ex = new Exception( $"Test failed for alternate timezone \"{timeZone.DisplayName}\". See inner exception for details.", ex );
                        }
                        throw ex;
                    }
                }
            }
            finally
            {
                // Restore the original timezone for subsequent tests.
                SetRockTimeZone( tzCurrent );
            }
        }

        public void AssertDateIsUtc( DateTime? dateTime )
        {
            // Verify that we have an expected output date in UTC, to avoid any possible ambiguity between Rock time and Local time.
            if ( dateTime == null || dateTime.Value.Kind != DateTimeKind.Utc )
            {
                throw new Exception( "Expected DateTime must be expressed in UTC." );
            }
        }

        /// <summary>
        /// Get the current Rock date and time as an Unspecified DateTime type.
        /// </summary>
        /// <returns></returns>
        public static DateTime GetRockNowDateTimeAsUnspecifiedKind()
        {
            var now = DateTime.SpecifyKind( RockDateTime.Now, DateTimeKind.Unspecified );
            return now;
        }
    }
}
