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
/// What one indexed filter column holds for documents of a model, as sent to
/// and returned from the model tools. A column with no entry is unused.
/// </summary>
internal class FlexibleDocumentIndexedColumnDescription
{
    /// <summary>
    /// The indexed column name.
    /// </summary>
    [Description( "The column: IndexedText1, IndexedText2, IndexedInteger1, IndexedDecimal1, or IndexedDate1. Required. List only the columns the model uses." )]
    public string Column { get; set; }

    /// <summary>
    /// The payload property the column copies, or null when derived.
    /// </summary>
    [Description( "The name of the payload property this column copies, which must be one of the declared properties. Omit when the column holds a value derived outside the payload." )]
    public string Property { get; set; }

    /// <summary>
    /// The one-line explanation of the column's value.
    /// </summary>
    [Description( "A one-line explanation of the value in the column and what it is filtered or sorted by. Required." )]
    public string Meaning { get; set; }
}
