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
/// The entity a document primarily belongs to. Written as one RelatedEntity
/// row with the FLEXIBLE-DOCUMENT-PRIMARY purpose key, document as source.
/// </summary>
internal class FlexibleDocumentPrimaryLinkDefinition
{
    /// <summary>
    /// The Guid of the entity type of the linked entity.
    /// </summary>
    [Description( "The Guid of the entity type the document belongs to, such as the Person or Group entity type Guid. Required together with linkedEntityIdKey." )]
    public string LinkedEntityTypeGuid { get; set; }

    /// <summary>
    /// The IdKey or Guid of the linked entity.
    /// </summary>
    [Description( "The IdKey or Guid of the entity the document belongs to. Required together with linkedEntityTypeGuid. The current person must be able to view it." )]
    public string LinkedEntityIdKey { get; set; }
}
