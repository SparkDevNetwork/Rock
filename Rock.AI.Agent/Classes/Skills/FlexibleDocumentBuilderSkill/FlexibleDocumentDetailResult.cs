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

namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// The full document, returned by GetFlexibleDocument and
/// AddOrUpdateFlexibleDocument: the summary fields plus the JSON payload and
/// every link the document participates in.
/// </summary>
internal class FlexibleDocumentDetailResult : FlexibleDocumentSummaryResult
{
    /// <summary>
    /// The JSON payload, a JSON object, or <c>null</c>.
    /// </summary>
    public string ContentJson { get; set; }

    /// <summary>
    /// The RelatedEntity links where this document is the source or the
    /// target, including the primary link when one exists.
    /// </summary>
    public List<FlexibleDocumentLinkResult> Links { get; set; }
}
