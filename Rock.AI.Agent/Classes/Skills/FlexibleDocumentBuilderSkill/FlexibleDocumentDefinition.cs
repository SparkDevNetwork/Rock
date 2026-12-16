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
using System.ComponentModel;

namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// The fields of a document being added or updated by
/// AddOrUpdateFlexibleDocument, grouped into one request object. Nullable
/// fields use <see cref="SetOrClear{T}"/>: omit to keep the current value on an
/// update, supply a value to replace it, or send clearValue to set it to null.
/// </summary>
internal class FlexibleDocumentDefinition
{
    /// <summary>
    /// The key of the model the document belongs to. Required when adding; on
    /// an update it may only restate the current model.
    /// </summary>
    [Description( "The key of the model the document belongs to, such as 'ProjectChecklist'. Required when adding. A document cannot move to another model, so on an update omit it or restate the current key." )]
    public string ModelKey { get; set; }

    /// <summary>
    /// The name of the document, at most 100 characters.
    /// </summary>
    [Description( "A short name for the document, at most 100 characters. Optional." )]
    public SetOrClear<string> Name { get; set; }

    /// <summary>
    /// The JSON payload. Must be a JSON object.
    /// </summary>
    [Description( "The JSON payload as a string containing one JSON object, following the model's documentation. Arrays, single values, and malformed JSON are rejected; put list data in a property of the object. The stored value is the parsed JSON re-serialized without comments or extra whitespace, with a _modelVersion key set to the model's current documentation version, replacing any value sent. Send clearValue to store no payload." )]
    public SetOrClear<string> ContentJson { get; set; }

    /// <summary>
    /// The first indexed text value, at most 100 characters.
    /// </summary>
    [Description( "The first indexed text value, at most 100 characters, with the meaning the model's documentation assigns to IndexedText1." )]
    public SetOrClear<string> IndexedText1 { get; set; }

    /// <summary>
    /// The second indexed text value, at most 100 characters.
    /// </summary>
    [Description( "The second indexed text value, at most 100 characters, with the meaning the model's documentation assigns to IndexedText2." )]
    public SetOrClear<string> IndexedText2 { get; set; }

    /// <summary>
    /// The indexed integer value.
    /// </summary>
    [Description( "The indexed integer value, with the meaning the model's documentation assigns to IndexedInteger1." )]
    public SetOrClear<int?> IndexedInteger1 { get; set; }

    /// <summary>
    /// The indexed decimal value.
    /// </summary>
    [Description( "The indexed decimal value, with the meaning the model's documentation assigns to IndexedDecimal1." )]
    public SetOrClear<decimal?> IndexedDecimal1 { get; set; }

    /// <summary>
    /// The indexed date value.
    /// </summary>
    [Description( "The indexed date value in ISO 8601 format, with the meaning the model's documentation assigns to IndexedDate1." )]
    public SetOrClear<DateTime?> IndexedDate1 { get; set; }

    /// <summary>
    /// The IdKey or Guid of the person the document is on behalf of. Stored as
    /// that person's primary alias.
    /// </summary>
    [Description( "The IdKey or Guid of the person the document is on behalf of. Descriptive only: it grants that person no access to the document." )]
    public SetOrClear<string> OwnerPersonIdKey { get; set; }

    /// <summary>
    /// The IdKey or Guid of the category the document is filed under. The
    /// category must belong to the Flexible Document entity type.
    /// </summary>
    [Description( "The IdKey or Guid of a category defined for the Flexible Document entity type." )]
    public SetOrClear<string> CategoryIdKey { get; set; }

    /// <summary>
    /// The manual sort order.
    /// </summary>
    [Description( "The manual sort order among documents of the model. Omit for unordered documents." )]
    public SetOrClear<int?> Order { get; set; }

    /// <summary>
    /// When the document should be considered expired.
    /// </summary>
    [Description( "When the document should be considered expired, in ISO 8601 format. Nothing purges expired documents today; readers decide what expiry means." )]
    public SetOrClear<DateTime?> ExpireDateTime { get; set; }

    /// <summary>
    /// Whether the document is active. Omit on an update to keep the current
    /// value; a new document defaults to active.
    /// </summary>
    [Description( "Whether the document is active. Omit to keep the current value on an update; a new document defaults to active." )]
    public bool? IsActive { get; set; }

    /// <summary>
    /// The entity the document primarily belongs to.
    /// </summary>
    [Description( "The entity the document primarily belongs to, written as one FLEXIBLE-DOCUMENT-PRIMARY link. Omit to leave an existing link alone, supply a value to create or replace it, or send clearValue to remove it. A document has at most one primary link." )]
    public SetOrClear<FlexibleDocumentPrimaryLinkDefinition> PrimaryLink { get; set; }
}
