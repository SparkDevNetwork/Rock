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
using Rock.Attribute;

namespace Rock.Model
{
    /// <summary>
    /// What one of the five indexed filter columns on
    /// <see cref="FlexibleDocument"/> holds for documents of a model. Keyed in
    /// <see cref="FlexibleDocumentModelDocumentation.IndexedColumns"/> by the
    /// real column name; a column with no entry is unused.
    /// </summary>
    [RockInternal( "20.0" )]
    public class FlexibleDocumentIndexedColumnDefinition
    {
        /// <summary>
        /// Gets or sets the name of the payload property the column copies, or
        /// <c>null</c> when the column holds a value derived outside the
        /// payload. When set it must name an entry in
        /// <see cref="FlexibleDocumentModelDocumentation.Properties"/>, and a
        /// renderer marks that property as indexed.
        /// </summary>
        public string Property { get; set; }

        /// <summary>
        /// Gets or sets the one-line explanation of the value in the column and
        /// what it is filtered or sorted by.
        /// </summary>
        public string Meaning { get; set; }
    }
}
