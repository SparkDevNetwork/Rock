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

using Rock.AI.Agent.Classes.Entity;

namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// One RelatedEntity link between a document and another Rock entity. The
/// IdKey and Guid identify the RelatedEntity row itself.
/// </summary>
internal class FlexibleDocumentLinkResult : EntityResultBase
{
    /// <summary>
    /// The purpose of the link, such as <c>FLEXIBLE-DOCUMENT-PRIMARY</c>.
    /// </summary>
    public string PurposeKey { get; set; }

    /// <summary>
    /// Whether the document is the source (<c>Outgoing</c>) or the target
    /// (<c>Incoming</c>) of the link.
    /// </summary>
    public string Direction { get; set; }

    /// <summary>
    /// The Guid of the entity type at the other end of the link.
    /// </summary>
    public Guid? LinkedEntityTypeGuid { get; set; }

    /// <summary>
    /// The friendly name of the entity type at the other end of the link.
    /// </summary>
    public string LinkedEntityTypeName { get; set; }

    /// <summary>
    /// The IdKey of the entity at the other end of the link.
    /// </summary>
    public string LinkedEntityIdKey { get; set; }

    /// <summary>
    /// The qualifier value stored on the link, or <c>null</c>.
    /// </summary>
    public string QualifierValue { get; set; }
}
