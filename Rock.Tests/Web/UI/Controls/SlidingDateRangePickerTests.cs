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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Web.UI.Controls;

using static Rock.Web.UI.Controls.SlidingDateRangePicker;

namespace Rock.Tests.Web.UI.Controls;

/// <summary>
/// Tests for the delimited values of a date range. .NET has its own copy of
/// this logic, so the same tests run against the WebForms control to prove
/// that both give the same result.
/// </summary>
[TestClass]
public class SlidingDateRangePickerTests
{
    [TestMethod]
    [DataRow( SlidingDateRangeType.All, "All||||" )]
    [DataRow( SlidingDateRangeType.Last, "Last|3|Week||" )]
    [DataRow( SlidingDateRangeType.Current, "Current||Week||" )]
    [DataRow( SlidingDateRangeType.Previous, "Previous|3|Week||" )]
    [DataRow( SlidingDateRangeType.Next, "Next|3|Week||" )]
    [DataRow( SlidingDateRangeType.Upcoming, "Upcoming|3|Week||" )]
    [DataRow( SlidingDateRangeType.DateRange, "DateRange|||2026-03-04T00:00:00.0000000|2026-04-05T00:00:00.0000000" )]
    public void DelimitedValues_IncludesOnlyValuesForType( SlidingDateRangeType type, string expected )
    {
        var actual = GetValues( type, TimeUnitType.Week, 3, new DateTime( 2026, 3, 4 ), new DateTime( 2026, 4, 5 ) );

        Assert.AreEqual( expected, actual );
    }

    [TestMethod]
    public void DelimitedValues_WithTimeOfDay_DropsTime()
    {
        var actual = GetValues( SlidingDateRangeType.DateRange, TimeUnitType.Day, 1, new DateTime( 2026, 3, 4, 13, 30, 0 ), new DateTime( 2026, 4, 5, 23, 59, 59 ) );

        Assert.AreEqual( "DateRange|||2026-03-04T00:00:00.0000000|2026-04-05T00:00:00.0000000", actual );
    }

    [TestMethod]
    public void DelimitedValues_WithoutDates_LeavesDatesEmpty()
    {
        Assert.AreEqual( "DateRange||||", GetValues( SlidingDateRangeType.DateRange, TimeUnitType.Day, 1, null, null ) );
    }

    [TestMethod]
    [DataRow( 0 )]
    [DataRow( -5 )]
    public void DelimitedValues_WithNumberBelowOne_UsesOne( int numberOfTimeUnits )
    {
        Assert.AreEqual( "Last|1|Day||", GetValues( SlidingDateRangeType.Last, TimeUnitType.Day, numberOfTimeUnits, null, null ) );
    }

    [TestMethod]
    [DataRow( "Last|0|Day||", "Last|1|Day||" )]
    [DataRow( "Last|||5/1/2026|", "Last|1|Hour||" )]
    [DataRow( "DateRange|4|Day|2026-03-04T13:30:00|2026-04-05", "DateRange|||2026-03-04T00:00:00.0000000|2026-04-05T00:00:00.0000000" )]
    [DataRow( "not valid", "All||||" )]
    [DataRow( null, "All||||" )]
    public void DelimitedValues_WhenRebuilt_KeepsOnlyValidValues( string value, string expected )
    {
#if NET
        var actual = SanitizeDelimitedValues( value );
#else
        var actual = new SlidingDateRangePicker { DelimitedValues = value }.DelimitedValues;
#endif

        Assert.AreEqual( expected, actual );
    }

    /// <summary>
    /// Gets the delimited values from the WebForms control or the .NET copy.
    /// </summary>
    private static string GetValues( SlidingDateRangeType type, TimeUnitType timeUnit, int numberOfTimeUnits, DateTime? start, DateTime? end )
    {
#if NET
        return GetDelimitedValues( type, timeUnit, numberOfTimeUnits, start, end );
#else
        var picker = new SlidingDateRangePicker
        {
            SlidingDateRangeMode = type,
            TimeUnit = timeUnit,
            NumberOfTimeUnits = numberOfTimeUnits,
            DateRangeModeStart = start,
            DateRangeModeEnd = end
        };

        return picker.DelimitedValues;
#endif
    }
}
