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
using System.IO;
using System.Linq;

using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

using Rock.AI.Agent.Classes.Skills.EventCalendarSkill;
using Rock.Model;

namespace Rock.AI.Agent.Utilities.EventCalendarSkill;

/// <summary>
/// The simple schedule that the event calendar tools can read and write. It
/// translates between the plain values a person talks about and the iCalendar
/// text that Rock stores on a <see cref="Schedule"/>.
/// </summary>
internal sealed class EventOccurrenceSchedule
{
    #region Fields

    /// <summary>
    /// The duration used when the event has no end time. Rock does this in its
    /// schedule builder because a zero duration is not included in the
    /// calculated occurrences.
    /// </summary>
    private static readonly TimeSpan _noEndTimeDuration = TimeSpan.FromSeconds( 1 );

    #endregion

    #region Properties

    /// <summary>
    /// The date and time the first occurrence starts.
    /// </summary>
    public DateTime StartDateTime { get; set; }

    /// <summary>
    /// How long each occurrence lasts. Zero means there is no end time.
    /// </summary>
    public TimeSpan Duration { get; set; }

    /// <summary>
    /// How the event repeats.
    /// </summary>
    public EventRecurrence Recurrence { get; set; }

    /// <summary>
    /// The last date the event can take place on. This is <c>null</c> if the
    /// event does not repeat or if it repeats forever.
    /// </summary>
    public DateTime? RecurrenceEndDate { get; set; }

    /// <summary>
    /// The unique identifier of the iCalendar event. A new one is created when
    /// this is <c>null</c>.
    /// </summary>
    public string Uid { get; set; }

    #endregion

    #region Methods

    /// <summary>
    /// Reads the iCalendar text of an existing schedule.
    /// </summary>
    /// <param name="iCalendarContent">The iCalendar text to read.</param>
    /// <param name="schedule">Contains the schedule on return or <c>null</c> if this method returned <c>false</c>.</param>
    /// <returns><c>true</c> if every part of the schedule can be expressed by this class; otherwise <c>false</c>.</returns>
    public static bool TryParse( string iCalendarContent, out EventOccurrenceSchedule schedule )
    {
        schedule = null;

        var calendarEvent = GetOnlyCalendarEvent( iCalendarContent );

        if ( calendarEvent == null || !IsFloatingDateTime( calendarEvent.DtStart ) )
        {
            return false;
        }

        var hasDateChanges = calendarEvent.RecurrenceDates.Any()
            || calendarEvent.ExceptionDates.Any()
            || calendarEvent.ExceptionRules.Any();

        if ( hasDateChanges || calendarEvent.RecurrenceRules.Count > 1 )
        {
            return false;
        }

        var startDateTime = calendarEvent.DtStart.Value;
        var rule = calendarEvent.RecurrenceRules.FirstOrDefault();

        if ( !TryGetRecurrence( rule, startDateTime, out var recurrence ) )
        {
            return false;
        }

        schedule = new EventOccurrenceSchedule
        {
            StartDateTime = startDateTime,
            Duration = calendarEvent.Duration > _noEndTimeDuration ? calendarEvent.Duration : TimeSpan.Zero,
            Recurrence = recurrence,
            RecurrenceEndDate = GetRecurrenceEndDate( rule, startDateTime ),
            Uid = calendarEvent.Uid
        };

        return true;
    }

    /// <summary>
    /// Creates the iCalendar text for this schedule in the same format that
    /// the Rock schedule builder uses.
    /// </summary>
    /// <returns>The iCalendar text to store on the <see cref="Schedule"/>.</returns>
    public string ToICalendarContent()
    {
        var calendarEvent = new CalendarEvent
        {
            DtStart = new CalDateTime( StartDateTime ) { HasTime = true },
            DtStamp = new CalDateTime( RockDateTime.Now ),
            Duration = Duration > TimeSpan.Zero ? Duration : _noEndTimeDuration,
            Uid = Uid ?? Guid.NewGuid().ToString()
        };

        if ( Recurrence != EventRecurrence.None )
        {
            var rule = new RecurrencePattern( Recurrence == EventRecurrence.Daily ? FrequencyType.Daily : FrequencyType.Weekly )
            {
                Interval = 1
            };

            if ( Recurrence == EventRecurrence.Weekly )
            {
                rule.ByDay.Add( new WeekDay( StartDateTime.DayOfWeek ) );
            }

            if ( RecurrenceEndDate.HasValue )
            {
                /*
                    12/16/2026 - CLAUDE

                    The end of a rule is a date and time. If it was midnight then
                    an event at 6 PM would not take place on its last date. A
                    person who says "until December 18" expects the event to
                    still take place on December 18.

                    Reason: Include the last date in the recurrence.
                */
                rule.Until = RecurrenceEndDate.Value.Date.Add( StartDateTime.TimeOfDay );
            }

            calendarEvent.RecurrenceRules.Add( rule );
        }

        return InetCalendarHelper.SerializeToCalendarString( calendarEvent );
    }

    /// <summary>
    /// Gets the calendar event from the iCalendar text if it is the only one.
    /// </summary>
    /// <param name="iCalendarContent">The iCalendar text to read.</param>
    /// <returns>The event or <c>null</c> if the text is not valid or does not have exactly one event.</returns>
    private static CalendarEvent GetOnlyCalendarEvent( string iCalendarContent )
    {
        try
        {
            using var reader = new StringReader( iCalendarContent ?? string.Empty );
            var calendarEvents = CalendarCollection.Load( reader )
                .SelectMany( c => c.Events )
                .ToList();

            return calendarEvents.Count == 1 ? calendarEvents[0] : null;
        }
        catch ( Exception )
        {
            // Intentionally ignored: text we can't read is text we can't
            // safely change, which is what null tells the caller.
            return null;
        }
    }

    /// <summary>
    /// Determines if the value is a date and time with no time zone, which is
    /// the only kind that the Rock schedule builder creates.
    /// </summary>
    /// <param name="dateTime">The value to check.</param>
    /// <returns><c>true</c> if the value has a time and does not have a time zone; otherwise <c>false</c>.</returns>
    private static bool IsFloatingDateTime( IDateTime dateTime )
    {
        return dateTime != null
            && dateTime.HasTime
            && !dateTime.IsUtc
            && dateTime.TzId.IsNullOrWhiteSpace();
    }

    /// <summary>
    /// Translates a recurrence rule to the matching <see cref="EventRecurrence"/>.
    /// </summary>
    /// <param name="rule">The recurrence rule or <c>null</c> if the event does not repeat.</param>
    /// <param name="startDateTime">The date and time the event starts.</param>
    /// <param name="recurrence">Contains the recurrence on return.</param>
    /// <returns><c>true</c> if the whole rule can be expressed; otherwise <c>false</c>.</returns>
    private static bool TryGetRecurrence( RecurrencePattern rule, DateTime startDateTime, out EventRecurrence recurrence )
    {
        recurrence = EventRecurrence.None;

        if ( rule == null )
        {
            return true;
        }

        var hasOtherParts = rule.Interval != 1
            || rule.Count > 0
            || rule.BySecond.Any()
            || rule.ByMinute.Any()
            || rule.ByHour.Any()
            || rule.ByMonthDay.Any()
            || rule.ByYearDay.Any()
            || rule.ByWeekNo.Any()
            || rule.ByMonth.Any()
            || rule.BySetPosition.Any();

        if ( hasOtherParts )
        {
            return false;
        }

        if ( rule.Frequency == FrequencyType.Daily && !rule.ByDay.Any() )
        {
            recurrence = EventRecurrence.Daily;
            return true;
        }

        var isOnlyOnStartDay = rule.ByDay.Count == 1 && rule.ByDay[0].DayOfWeek == startDateTime.DayOfWeek;

        if ( rule.Frequency == FrequencyType.Weekly && isOnlyOnStartDay )
        {
            recurrence = EventRecurrence.Weekly;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Gets the last date that a recurrence rule allows the event to take
    /// place on.
    /// </summary>
    /// <param name="rule">The recurrence rule or <c>null</c> if the event does not repeat.</param>
    /// <param name="startDateTime">The date and time the event starts.</param>
    /// <returns>The last date or <c>null</c> if the rule does not end.</returns>
    private static DateTime? GetRecurrenceEndDate( RecurrencePattern rule, DateTime startDateTime )
    {
        if ( rule == null || RockDateTime.IsMinDate( rule.Until ) )
        {
            return null;
        }

        // The Rock schedule builder ends a rule at midnight. That excludes the
        // end date itself unless the event also starts at midnight, so the
        // last date the event takes place on is the day before.
        return rule.Until.TimeOfDay >= startDateTime.TimeOfDay
            ? rule.Until.Date
            : rule.Until.Date.AddDays( -1 );
    }

    #endregion
}
