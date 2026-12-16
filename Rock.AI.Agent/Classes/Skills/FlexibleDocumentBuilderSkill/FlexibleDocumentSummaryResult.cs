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

using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Entity;

namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// One row of ListFlexibleDocuments: the document's identity and its indexed
/// values, without the JSON payload. Read the payload with GetFlexibleDocument.
/// </summary>
internal class FlexibleDocumentSummaryResult : EntityResultBase
{
    /// <summary>
    /// The name of the document, or <c>null</c>.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// The key of the model the document belongs to.
    /// </summary>
    public string ModelKey { get; set; }

    /// <summary>
    /// The first indexed text value. Its meaning is defined by the model's documentation.
    /// </summary>
    public string IndexedText1 { get; set; }

    /// <summary>
    /// The second indexed text value. Its meaning is defined by the model's documentation.
    /// </summary>
    public string IndexedText2 { get; set; }

    /// <summary>
    /// The indexed integer value. Its meaning is defined by the model's documentation.
    /// </summary>
    public int? IndexedInteger1 { get; set; }

    /// <summary>
    /// The indexed decimal value. Its meaning is defined by the model's documentation.
    /// </summary>
    public decimal? IndexedDecimal1 { get; set; }

    /// <summary>
    /// The indexed date value. Its meaning is defined by the model's documentation.
    /// </summary>
    public DateTime? IndexedDate1 { get; set; }

    /// <summary>
    /// The person the document is on behalf of, or <c>null</c>. Descriptive
    /// only; it grants no access.
    /// </summary>
    public KeyNameResult Owner { get; set; }

    /// <summary>
    /// The category the document is filed under, or <c>null</c>.
    /// </summary>
    public KeyNameResult Category { get; set; }

    /// <summary>
    /// The manual sort order, or <c>null</c> when unordered.
    /// </summary>
    public int? Order { get; set; }

    /// <summary>
    /// When the document should be considered expired, or <c>null</c>.
    /// </summary>
    public DateTime? ExpireDateTime { get; set; }

    /// <summary>
    /// Whether the document is active.
    /// </summary>
    public bool IsActive { get; set; }
}
