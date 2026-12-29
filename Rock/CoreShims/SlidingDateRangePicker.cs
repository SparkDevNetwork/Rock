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
#if NET
using System;
using System.Linq;

namespace Rock.Web.UI.Controls;

/// <summary>
/// The parts of the WebForms sliding date range picker that do not need WebForms.
/// </summary>
public class SlidingDateRangePicker
{
    /// <summary>
    /// Gets the delimited values in format SlidingDateRangeType|Number|TimeUnitType|StartDate|EndDate.
    /// Values that the type of date range does not use are left empty. This must
    /// give the same result as the DelimitedValues property of the WebForms picker.
    /// </summary>
    /// <param name="slidingDateRangeMode">The type of date range.</param>
    /// <param name="timeUnit">The time unit, or <c>null</c> for the first one.</param>
    /// <param name="numberOfTimeUnits">The number of time units.</param>
    /// <param name="dateRangeModeStart">The start date, for a specific date range.</param>
    /// <param name="dateRangeModeEnd">The end date, for a specific date range.</param>
    /// <returns>The delimited values.</returns>
    public static string GetDelimitedValues( SlidingDateRangeType slidingDateRangeMode, TimeUnitType? timeUnit = null, int? numberOfTimeUnits = 1, DateTime? dateRangeModeStart = null, DateTime? dateRangeModeEnd = null )
    {
        timeUnit = timeUnit ?? Enum.GetValues( typeof( TimeUnitType ) ).Cast<TimeUnitType>().ToArray().First();

        // The WebForms picker does not accept a number below one, and its
        // date boxes only hold a date.
        numberOfTimeUnits = numberOfTimeUnits > 0 ? numberOfTimeUnits : 1;
        dateRangeModeStart = dateRangeModeStart?.Date;
        dateRangeModeEnd = dateRangeModeEnd?.Date;

        return string.Format(
            "{0}|{1}|{2}|{3}|{4}",
            slidingDateRangeMode,
            ( SlidingDateRangeType.Last | SlidingDateRangeType.Previous | SlidingDateRangeType.Next | SlidingDateRangeType.Upcoming ).HasFlag( slidingDateRangeMode ) ? numberOfTimeUnits : ( int? ) null,
            ( SlidingDateRangeType.Last | SlidingDateRangeType.Previous | SlidingDateRangeType.Next | SlidingDateRangeType.Upcoming | SlidingDateRangeType.Current ).HasFlag( slidingDateRangeMode ) ? timeUnit : ( TimeUnitType? ) null,
            slidingDateRangeMode == SlidingDateRangeType.DateRange ? dateRangeModeStart?.ToString( "o" ) : null,
            slidingDateRangeMode == SlidingDateRangeType.DateRange ? dateRangeModeEnd?.ToString( "o" ) : null );
    }

    /// <summary>
    /// Rebuilds delimited values so that they only have what their type of date range uses.
    /// </summary>
    /// <param name="value">The delimited values.</param>
    /// <param name="defaultTimeUnit">The time unit to use if the values don't have one, or <c>null</c> for the first one.</param>
    /// <returns>The sanitized delimited values, which are for all dates if <paramref name="value"/> is not valid.</returns>
    public static string SanitizeDelimitedValues( string value, TimeUnitType? defaultTimeUnit = null )
    {
        string[] splitValues = ( value ?? string.Empty ).Split( '|' );
        defaultTimeUnit = defaultTimeUnit ?? Enum.GetValues( typeof( TimeUnitType ) ).Cast<TimeUnitType>().ToArray().First();

        SlidingDateRangeType slidingDateRangeMode;
        int? numberOfTimeUnits;
        TimeUnitType timeUnit;
        DateTime? dateRangeModeStart;
        DateTime? dateRangeModeEnd;

        if ( splitValues.Length == 5 )
        {
            slidingDateRangeMode = splitValues[0].ConvertToEnum<SlidingDateRangeType>();
            numberOfTimeUnits = splitValues[1].AsIntegerOrNull() ?? 1;
            timeUnit = splitValues[2].ConvertToEnumOrNull<TimeUnitType>() ?? defaultTimeUnit.Value;
            dateRangeModeStart = splitValues[3].AsDateTime();
            dateRangeModeEnd = splitValues[4].AsDateTime();
        }
        else
        {
            slidingDateRangeMode = SlidingDateRangeType.All;
            numberOfTimeUnits = 1;
            timeUnit = defaultTimeUnit.Value;
            dateRangeModeStart = null;
            dateRangeModeEnd = null;
        }

        return GetDelimitedValues( slidingDateRangeMode, timeUnit, numberOfTimeUnits, dateRangeModeStart, dateRangeModeEnd );
    }

    /// <summary>
    /// Calculates the date range from delimited values in format SlidingDateRangeType|Number|TimeUnitType|StartDate|EndDate
    /// NOTE: The Displayed End Date is one day before the actual end date.
    /// So, if your date range is displayed as 1/3/2015 to 1/4/2015, this will return 1/5/2015 12:00 AM as the End Date
    /// </summary>
    /// <param name="value">The delimited values.</param>
    /// <returns>The date range.</returns>
    public static DateRange CalculateDateRangeFromDelimitedValues( string value )
    {
        return RockDateTimeHelper.CalculateDateRangeFromDelimitedValues( value, RockDateTime.Now );
    }

    /// <summary>
    /// Formats the delimited values as a phrase such as "Last 14 Days"
    /// </summary>
    /// <param name="value">The delimited values.</param>
    /// <returns>The phrase.</returns>
    public static string FormatDelimitedValues( string value )
    {
        string[] splitValues = ( value ?? string.Empty ).Split( '|' );
        string result = string.Empty;
        if ( splitValues.Length == 5 )
        {
            var slidingDateRangeMode = splitValues[0].ConvertToEnum<SlidingDateRangeType>();
            var numberOfTimeUnits = splitValues[1].AsIntegerOrNull() ?? 1;
            var timeUnitType = splitValues[2].ConvertToEnumOrNull<TimeUnitType>();
            string timeUnitText = timeUnitType != null ? timeUnitType.ConvertToString().PluralizeIf( numberOfTimeUnits != 1 ) : null;
            var start = splitValues[3].AsDateTime();
            var end = splitValues[4].AsDateTime();
            if ( slidingDateRangeMode == SlidingDateRangeType.Current )
            {
                return string.Format( "{0} {1}", slidingDateRangeMode.ConvertToString(), timeUnitText );
            }
            else if ( ( SlidingDateRangeType.Last | SlidingDateRangeType.Previous | SlidingDateRangeType.Next | SlidingDateRangeType.Upcoming ).HasFlag( slidingDateRangeMode ) )
            {
                return string.Format( "{0} {1} {2}", slidingDateRangeMode.ConvertToString(), numberOfTimeUnits, timeUnitText );
            }
            else
            {
                // DateRange
                var dateRange = SlidingDateRangePicker.CalculateDateRangeFromDelimitedValues( value );
                return dateRange.ToStringAutomatic();
            }
        }

        return result;
    }

    /// <summary>
    /// Gets the sliding date range type from delimited values.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>SlidingDateRangeType.</returns>
    public static SlidingDateRangeType GetSlidingDateRangeTypeFromDelimitedValues( string value )
    {
        string[] splitValues = ( value ?? string.Empty ).Split( '|' );
        if ( splitValues.Length == 5 )
        {
            return splitValues[0].ConvertToEnum<SlidingDateRangeType>();
        }
        else
        {
            return SlidingDateRangeType.All;
        }
    }

    /// <summary>
    /// The type of date range.
    /// </summary>
    [Flags]
    public enum SlidingDateRangeType
    {
        /// <summary>
        /// All
        /// </summary>
        All = -1,

        /// <summary>
        /// The last X days,weeks,months, etc (inclusive of current day,week,month,...) but cuts off so it doesn't include future dates
        /// </summary>
        Last = 0,

        /// <summary>
        /// The current day,week,month,year
        /// </summary>
        Current = 1,

        /// <summary>
        /// The date range
        /// </summary>
        DateRange = 2,

        /// <summary>
        /// The previous X days,weeks,months, etc (excludes current day,week,month,...)
        /// </summary>
        Previous = 4,

        /// <summary>
        /// The next X days,weeks,months, etc (inclusive of current day,week,month,...), but cuts off so it doesn't include past dates
        /// </summary>
        Next = 8,

        /// <summary>
        /// The upcoming X days,weeks,months, etc (excludes current day,week,month,...)
        /// </summary>
        Upcoming = 16
    }

    /// <summary>
    /// The time unit of a date range.
    /// </summary>
    public enum TimeUnitType
    {
        /// <summary>
        /// The hour
        /// </summary>
        Hour = 0,

        /// <summary>
        /// The day
        /// </summary>
        Day = 1,

        /// <summary>
        /// The week
        /// </summary>
        Week = 2,

        /// <summary>
        /// The month
        /// </summary>
        Month = 3,

        /// <summary>
        /// The year
        /// </summary>
        Year = 4
    }
}
#endif
