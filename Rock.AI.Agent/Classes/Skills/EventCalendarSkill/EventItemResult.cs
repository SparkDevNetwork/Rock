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

using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Entity;

namespace Rock.AI.Agent.Classes.Skills.EventCalendarSkill;

/// <summary>
/// Represents a single EventItem.
/// </summary>
internal class EventItemResult : EntityResultBase
{
    /// <summary>
    /// The name of the event item.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// The summary that describes the event.
    /// </summary>
    public string Summary { get; set; }

    /// <summary>
    /// The full description of the event.
    /// </summary>
    public string Description { get; set; }

    /// <summary>
    /// The URL of the page that has more details about the event.
    /// </summary>
    public string DetailsUrl { get; set; }

    /// <summary>
    /// Determines if the event is active. An inactive event is retired.
    /// </summary>
    public bool? IsActive { get; set; }

    /// <summary>
    /// Determines if the event has been approved.
    /// </summary>
    public bool? IsApproved { get; set; }

    /// <summary>
    /// The person that approved the event.
    /// </summary>
    public PersonResult ApprovedByPerson { get; set; }

    /// <summary>
    /// The date and time the event was approved.
    /// </summary>
    public DateTime? ApprovedOnDateTime { get; set; }

    /// <summary>
    /// The audiences used for filtering when searching for events.
    /// </summary>
    public List<KeyNameResult> Audiences { get; set; }

    /// <summary>
    /// The calendars this event will be displayed on.
    /// </summary>
    public List<KeyNameResult> Calendars { get; set; }

    /// <summary>
    /// The number of additional calendars this event is on that are not
    /// available to the agent or that the person is not allowed to view. Only
    /// the number is provided so the names are not disclosed.
    /// </summary>
    public int? OtherCalendarCount { get; set; }

    /// <summary>
    /// The occurrences that define when and where the event takes place.
    /// </summary>
    public List<EventItemOccurrenceResult> Occurrences { get; set; }
}
