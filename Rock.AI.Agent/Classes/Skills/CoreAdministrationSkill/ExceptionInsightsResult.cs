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

using System.Collections.Generic;

using Rock.AI.Agent.Classes.Common;

namespace Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;

/// <summary>
/// The insights result object for logged exceptions. Every count covers the
/// outermost exceptions in the requested date range that match the filters.
/// </summary>
internal class ExceptionInsightsResult
{
    /// <summary>
    /// How many exceptions were logged.
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>
    /// How many different errors those exceptions represent, grouped the way
    /// Rock's own Exception List groups them.
    /// </summary>
    public int UniqueExceptionCount { get; set; }

    /// <summary>
    /// How many different people were signed in when an exception was logged.
    /// Exceptions logged while nobody was signed in add nothing to this count.
    /// </summary>
    public int AffectedPersonCount { get; set; }

    /// <summary>
    /// How many exceptions were not logged on a page, such as those from a job.
    /// They are part of <see cref="TotalCount"/> but not of <see cref="TopPages"/>.
    /// </summary>
    public int NoPageCount { get; set; }

    /// <summary>
    /// How many exceptions were not logged on a site, such as those from a job.
    /// Together with the rows of <see cref="CountBySite"/> these add up to
    /// <see cref="TotalCount"/>.
    /// </summary>
    public int NoSiteCount { get; set; }

    /// <summary>
    /// One row for each calendar day in the date range, in date order. Quiet
    /// days are included with a count of zero.
    /// </summary>
    public List<ExceptionDayCountResult> CountByDay { get; set; }

    /// <summary>
    /// The most common errors, highest count first.
    /// </summary>
    public List<ExceptionSummaryResult> TopExceptions { get; set; }

    /// <summary>
    /// The pages with the most exceptions, highest count first.
    /// </summary>
    public List<SummaryGroupResult> TopPages { get; set; }

    /// <summary>
    /// The number of exceptions on each site, highest count first.
    /// </summary>
    public List<SummaryGroupResult> CountBySite { get; set; }
}
