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
/// The compact reference to a model kept in conversation history after a
/// detail result has been trimmed.
/// </summary>
internal class FlexibleDocumentModelReferenceResult : EntityResultBase
{
    /// <summary>
    /// The unique key the model is addressed by.
    /// </summary>
    public string Key { get; set; }

    /// <summary>
    /// The display name of the model.
    /// </summary>
    public string Name { get; set; }
}
