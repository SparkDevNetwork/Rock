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

using Rock.Attribute;

namespace Rock.Model
{
    /// <summary>
    /// One property of the JSON payload that documents of a
    /// <see cref="FlexibleDocumentModel"/> carry. A renderer shows these as the
    /// model's property list; an agent writes payloads that satisfy them.
    /// </summary>
    [RockInternal( "20.0" )]
    public class FlexibleDocumentPropertyDefinition
    {
        /// <summary>
        /// Gets or sets the property name exactly as it appears in
        /// <see cref="FlexibleDocument.ContentJson"/>. A letter followed by
        /// letters, digits, or underscores, unique within the model.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the value type. One of the names in
        /// <see cref="FlexibleDocumentModelDocumentation.PropertyTypes"/>,
        /// optionally followed by <c>[]</c> for an array of that type, such as
        /// <c>string</c> or <c>string[]</c>. A renderer displays it verbatim.
        /// </summary>
        public string Type { get; set; }

        /// <summary>
        /// Gets or sets whether every document must carry the property. A
        /// renderer shows this as a required or optional marker; the example
        /// payload must include every required property.
        /// </summary>
        public bool IsRequired { get; set; }

        /// <summary>
        /// Gets or sets the one-line explanation of what the property holds.
        /// </summary>
        public string Description { get; set; }

        /// <summary>
        /// Gets or sets the closed set of values a <c>string</c> or
        /// <c>string[]</c> property may take, or <c>null</c> when any value is
        /// allowed. Not valid for other types.
        /// </summary>
        public List<string> AllowedValues { get; set; }
    }
}
