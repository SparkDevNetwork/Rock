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
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rock.Tests.Shared.Utility
{
    public static class TestConfigurationHelper
    {
        /// <summary>
        /// Makes en-US the default culture on systems other than Windows, with
        /// the same number and time formats that Windows has. The tests expect this
        /// culture, but on Linux the default depends on the environment and is
        /// often the invariant culture. Does nothing on Windows.
        /// </summary>
        public static void SetDefaultCulture()
        {
            if ( Environment.OSVersion.Platform == PlatformID.Win32NT )
            {
                return;
            }

            var culture = GetEnglishCulture();

            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
            System.Globalization.CultureInfo.CurrentCulture = culture;
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }

        /// <summary>
        /// Gets the en-US culture with the same number and time formats on every
        /// platform. These are the formats that Windows has.
        /// </summary>
        /// <returns>The en-US culture.</returns>
        public static System.Globalization.CultureInfo GetEnglishCulture()
        {
            if ( Environment.OSVersion.Platform == PlatformID.Win32NT )
            {
                return System.Globalization.CultureInfo.GetCultureInfo( "en-US" );
            }

            var culture = new System.Globalization.CultureInfo( "en-US" );

            // Windows uses 2 digits here, but .NET uses 3 on other systems.
            culture.NumberFormat.NumberDecimalDigits = 2;
            culture.NumberFormat.PercentDecimalDigits = 2;

            // Windows has a normal space before AM and PM, but .NET uses a narrow no-break space on other systems.
            culture.DateTimeFormat.ShortTimePattern = culture.DateTimeFormat.ShortTimePattern.Replace( '\u202F', ' ' );
            culture.DateTimeFormat.LongTimePattern = culture.DateTimeFormat.LongTimePattern.Replace( '\u202F', ' ' );
            culture.DateTimeFormat.FullDateTimePattern = culture.DateTimeFormat.FullDateTimePattern.Replace( '\u202F', ' ' );

            return System.Globalization.CultureInfo.ReadOnly( culture );
        }

        /// <summary>
        /// Sets the RockDateTime timezone to the current system local timezone.
        /// </summary>
        public static void SetRockDateTimeToLocalTimezone()
        {
            RockDateTime.Initialize( TimeZoneInfo.Local );
        }

        /// <summary>
        /// Sets the RockDateTime timezone to a value that is suitable for testing an operating environment
        /// in which the organization timezone does not match the local system timezone.
        /// This configuration simulates a Rock server hosted in a different timezone to the Rock organization.
        /// </summary>
        public static void SetRockDateTimeToAlternateTimezone()
        {
            var tz = GetTestTimeZoneAlternate();
            RockDateTime.Initialize( tz );
        }

        /// <summary>
        /// Gets a timezone that is different from the local timezone, suitable for testing an operating environment
        /// in which the organization timezone does not match the local system timezone.
        /// </summary>
        public static TimeZoneInfo GetTestTimeZoneAlternate()
        {
            TimeZoneInfo tz;

            // Set to India Standard Time, or an alternative if that is the local timezone in the current environment.
            tz = TimeZoneConverter.TZConvert.GetTimeZoneInfo( "India Standard Time" );

            Assert.IsNotNull( tz, "Timezone 'IST' is not available in this environment." );

            if ( DateTimeTestHelper.IsLocalTimeZone( tz ) )
            {
                tz = TimeZoneInfo.FindSystemTimeZoneById( "US Mountain Standard Time" );

                Assert.IsNotNull( tz, "Timezone 'MST' is not available in this environment." );
            }

            // To simplify the process of testing date/time differences, we need to ensure that the selected timezone is not subject to Daylight Saving Time.
            // If a DST-affected timezone is used, some tests will fail when executed across DST boundary dates.
            Assert.IsFalse( DateTimeTestHelper.ObservesDaylightSavingTime( tz ), "Test Timezone should not be configured for Daylight Saving Time (DST)." );

            return tz;
        }

        /// <summary>
        /// Sets the RockDateTime timezone to a value that is suitable for testing an operating environment
        /// in which the organization timezone supports daylight saving time.
        /// </summary>
        public static TimeZoneInfo GetTestTimeZoneDaylightSaving()
        {
            // Always use the same time zone. On Linux the first one that supports
            // DST can be one that only used it in the past.
            return DateTimeTestHelper.GetTestTimeZoneForDaylightSaving();
        }

        /// <summary>
        /// Sets the RockDateTime timezone to a value that is suitable for testing an operating environment
        /// in which the organization timezone supports daylight saving time.
        /// </summary>
        public static void SetRockDateTimeToDaylightSavingTimezone()
        {
            var tz = GetTestTimeZoneDaylightSaving();
            RockDateTime.Initialize( tz );
        }

        /// <summary>
        /// Gets a timezone that is suitable for testing an operating environment
        /// in which the organization timezone does not support daylight saving time.
        /// </summary>
        public static TimeZoneInfo GetTestTimeZoneStandard()
        {
            var timezoneStd = TimeZoneInfo.GetSystemTimeZones()
                .FirstOrDefault( x => !x.SupportsDaylightSavingTime );

            Assert.IsNotNull( timezoneStd, "A timezone without Daylight Saving Time (DST) could not be found in this environment." );

            return timezoneStd;
        }

        /// <summary>
        /// Sets the RockDateTime timezone to a value that is suitable for testing an operating environment
        /// in which the organization timezone does not support daylight saving time.
        /// </summary>
        public static void SetRockDateTimeToStandardTimezone()
        {
            var tz = GetTestTimeZoneStandard();
            RockDateTime.Initialize( tz );
        }

        /// <summary>
        /// Executes a method within a thread that has a specific <see cref="System.Globalization.CultureInfo"/>.
        /// The method returns a result and runs in isolation to avoid polluting the thread pool with culture-specific settings.
        /// </summary>
        /// <typeparam name="T">The return type of the method to execute.</typeparam>
        /// <param name="methodFunc">A function that produces a result.</param>
        /// <param name="cultureName">The culture name to apply (e.g., "en-US", "de-DE").</param>
        /// <returns>The result returned by the method after executing within the specified culture context.</returns>
        /// <remarks>
        /// This method is useful for ensuring culture-sensitive operations behave as expected, such as parsing or formatting.
        /// The thread is joined synchronously, and culture is reset to its original state after execution.
        /// </remarks>
        public static T ExecuteWithCulture<T>( Func<T> methodFunc, string cultureName )
        {
            T result = default( T );
            Exception capturedException = null;

            // Create the culture here so an invalid name still throws on the caller's thread.
            var culture = new System.Globalization.CultureInfo( cultureName );

            /*
                11/17/26 - CLAUDE

                The culture is set inside the thread. .NET Core only lets a
                thread change its own CurrentCulture; setting it on another
                Thread instance throws InvalidOperationException. .NET Framework
                allowed it, so this used to be set from the calling thread.

                Reason: Make the culture helpers work on .NET Core.
            */
            var thread = new System.Threading.Thread( () =>
            {
                // We MUST preserve the original CurrentCulture otherwise
                // this thread will infect the pool and other tests will fail.
                var originalCulture = System.Threading.Thread.CurrentThread.CurrentCulture;

                try
                {
                    System.Threading.Thread.CurrentThread.CurrentCulture = culture;
                    result = methodFunc();
                }
                catch ( Exception ex )
                {
                    capturedException = ex;
                }
                finally
                {
                    System.Threading.Thread.CurrentThread.CurrentCulture = originalCulture;
                }
            } );

            thread.Start();
            thread.Join();

            if ( capturedException != null )
            {
                throw new AggregateException( "Exception occurred in culture-scoped thread.", capturedException );
            }

            return result;
        }

        /// <summary>
        /// Executes an action within a thread that has a specific <see cref="System.Globalization.CultureInfo"/>.
        /// Captures and rethrows any exceptions that occur inside the action to preserve test behavior.
        /// </summary>
        /// <param name="action">The action to execute.</param>
        /// <param name="cultureName">The culture name to apply (e.g., "en-US", "de-DE").</param>
        /// <exception cref="Exception">
        /// Rethrows any exception that occurs inside the thread. Stack trace is preserved if possible.
        /// </exception>
        /// <remarks>
        /// This overload is intended for void-returning methods such as assertions or operations with side effects.
        /// It ensures that the culture context does not affect other tests by running in an isolated thread.
        /// </remarks>
        public static void ExecuteWithCulture( Action action, string cultureName )
        {
            Exception caughtException = null;

            // Create the culture here so an invalid name still throws on the caller's thread.
            var culture = new System.Globalization.CultureInfo( cultureName );

            // The culture is set inside the thread; see the note in the
            // ExecuteWithCulture<T> overload above.
            var thread = new System.Threading.Thread( () =>
            {
                // We MUST preserve the original CurrentCulture otherwise
                // this thread will infect the pool and other tests will fail.
                var originalCulture = System.Threading.Thread.CurrentThread.CurrentCulture;

                try
                {
                    System.Threading.Thread.CurrentThread.CurrentCulture = culture;
                    action();
                }
                catch ( Exception ex )
                {
                    caughtException = ex;
                }
                finally
                {
                    System.Threading.Thread.CurrentThread.CurrentCulture = originalCulture;
                }
            } );

            thread.Start();
            thread.Join();

            if ( caughtException != null )
            {
                throw new Exception( "Exception occurred in culture-specific test thread.", caughtException );
            }
        }

    }
}
