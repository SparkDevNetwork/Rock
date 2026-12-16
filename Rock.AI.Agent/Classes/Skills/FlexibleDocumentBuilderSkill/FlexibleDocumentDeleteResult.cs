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
/// Confirmation that a document and its links were deleted.
/// </summary>
internal class FlexibleDocumentDeleteResult
{
    /// <summary>
    /// Whether the document was deleted.
    /// </summary>
    public bool IsDeleted { get; set; }

    /// <summary>
    /// The key of the model the document belonged to.
    /// </summary>
    public string ModelKey { get; set; }

    /// <summary>
    /// The number of RelatedEntity links, incoming and outgoing, removed with
    /// the document.
    /// </summary>
    public int DeletedLinkCount { get; set; }
}
