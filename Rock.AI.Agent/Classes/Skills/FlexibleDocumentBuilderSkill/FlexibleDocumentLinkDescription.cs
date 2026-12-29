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
using System.ComponentModel;

namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// A RelatedEntity link that documents of a model make, by purpose key, as
/// sent to and returned from the model tools.
/// </summary>
internal class FlexibleDocumentLinkDescription
{
    /// <summary>
    /// The RelatedEntity purpose key.
    /// </summary>
    [Description( "The RelatedEntity purpose key: uppercase letters, digits, and hyphens, unique within the model. A model whose documents belong to another entity declares FLEXIBLE-DOCUMENT-PRIMARY here. Required." )]
    public string PurposeKey { get; set; }

    /// <summary>
    /// The full name of the linked entity type.
    /// </summary>
    [Description( "The full name of the linked entity type, such as Rock.Model.Person or Rock.Model.Group. Must be a registered entity type. Required." )]
    public string TargetEntityType { get; set; }

    /// <summary>
    /// The one-line explanation of the link.
    /// </summary>
    [Description( "A one-line explanation of what the linked entity is to the document. Required." )]
    public string Description { get; set; }
}
