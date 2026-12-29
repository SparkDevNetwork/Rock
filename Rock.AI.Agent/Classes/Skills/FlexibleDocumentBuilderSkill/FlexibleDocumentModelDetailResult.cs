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
namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// The full description of a model, returned by GetFlexibleDocumentModel and
/// AddOrUpdateFlexibleDocumentModel. The documentation is the contract every
/// endpoint and component that touches the model's documents follows. Who may
/// read and edit documents is read with the Core Administration skill's
/// ListAuthorizationForEntity, using the entityTypeIdKey and idKey.
/// </summary>
internal class FlexibleDocumentModelDetailResult : FlexibleDocumentModelSummaryResult
{
    /// <summary>
    /// The structured contract: the JSON properties of a document, what each
    /// indexed column holds, the links documents make, who owns the rows, and
    /// an example payload. Null when the model's documentation predates the
    /// structured contract; see <see cref="DocumentationText"/>.
    /// </summary>
    public FlexibleDocumentModelDocumentationDefinition Documentation { get; set; }

    /// <summary>
    /// The documentation as free text, only for a model written before the
    /// structured contract existed. Null when <see cref="Documentation"/> is
    /// populated.
    /// </summary>
    public string DocumentationText { get; set; }
}
