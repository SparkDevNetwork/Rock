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
using Rock.AI.Agent.Classes.Entity;

namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// One row of ListFlexibleDocumentModels: enough to decide whether a model is
/// worth reading in full with GetFlexibleDocumentModel.
/// </summary>
internal class FlexibleDocumentModelSummaryResult : EntityResultBase
{
    /// <summary>
    /// The unique key the model is addressed by in tools and Lava templates.
    /// </summary>
    public string Key { get; set; }

    /// <summary>
    /// The display name of the model.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// The short description of what the model is for.
    /// </summary>
    public string Description { get; set; }

    /// <summary>
    /// Whether documents can be created for the model.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Whether the model is part of the core system and cannot be changed by
    /// the agent tools.
    /// </summary>
    public bool IsSystem { get; set; }

    /// <summary>
    /// The number of documents of this model, active and inactive, at the
    /// time of the call.
    /// </summary>
    public int DocumentCount { get; set; }

    /// <summary>
    /// The IdKey of the FlexibleDocumentModel entity type, for the Core
    /// Administration skill's authorization tools. Pair it with this result's
    /// IdKey as the entityIdKey to read or change who may view and edit the
    /// model's documents.
    /// </summary>
    public string EntityTypeIdKey { get; set; }
}
