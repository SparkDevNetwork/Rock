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
using System.Collections.Generic;
using System.ComponentModel;

namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/*
    9/18/2026 - CLAUDE

    This is the tool-facing shape of Rock.Model.FlexibleDocumentModelDocumentation.
    The two differ on purpose: tool parameters and results travel through
    System.Text.Json, while the stored contract is Newtonsoft JSON with a JToken
    example payload and a dictionary keyed by column name. Here the example is a
    JSON string and the indexed columns are a list with an explicit column
    field, which every model provider's schema generator handles. The same
    class is used for input and output so an agent can read a model and send
    the contract back with one change.

    Reason: A serializer-neutral tool shape for a Newtonsoft-stored contract.
*/

/// <summary>
/// The structured documentation contract of a flexible document model: the
/// JSON properties documents carry, what each indexed column holds, the links
/// documents make, who owns them, and an example payload. Sent to
/// AddOrUpdateFlexibleDocumentModel and returned by GetFlexibleDocumentModel.
/// </summary>
internal class FlexibleDocumentModelDocumentationDefinition
{
    /// <summary>
    /// The contract revision.
    /// </summary>
    [Description( "The contract revision, starting at 1. Increment it whenever properties or indexed column meanings change so consumers can tell which revision they were built against. Defaults to 1 when adding; on an update, omit it to keep the current version. A version lower than the current one is refused." )]
    public int? Version { get; set; }

    /// <summary>
    /// The payload properties.
    /// </summary>
    [Description( "The properties of the JSON payload, in display order. Required and non-empty." )]
    public List<FlexibleDocumentPropertyDescription> Properties { get; set; }

    /// <summary>
    /// The indexed columns in use.
    /// </summary>
    [Description( "What each indexed filter column holds. List only the columns the model uses; any column not listed is unused. Put every value an endpoint filters or sorts by in one of these, because ContentJson cannot be queried from Lava." )]
    public List<FlexibleDocumentIndexedColumnDescription> IndexedColumns { get; set; }

    /// <summary>
    /// The links documents make.
    /// </summary>
    [Description( "The RelatedEntity links documents of this model make, by purpose key. Omit when documents link to nothing." )]
    public List<FlexibleDocumentLinkDescription> Links { get; set; }

    /// <summary>
    /// The ownership statement.
    /// </summary>
    [Description( "What OwnerPersonAliasId means for this model, or that it is unused. Required. An owner never confers access, so do not describe documents as private or visible only to the owner." )]
    public string Ownership { get; set; }

    /// <summary>
    /// The example payload as JSON text.
    /// </summary>
    [Description( "A JSON string containing one example object that satisfies the properties: every required property present, no undeclared properties, and each value of its declared type. It must be an object, because every document payload is one. Required." )]
    public string ExamplePayloadJson { get; set; }

    /// <summary>
    /// Free-text notes.
    /// </summary>
    [Description( "Anything else a consumer needs that the fields above do not carry: the access rules (Edit on the model governs creating, updating, and deleting documents), write conventions. Optional." )]
    public string Notes { get; set; }
}
