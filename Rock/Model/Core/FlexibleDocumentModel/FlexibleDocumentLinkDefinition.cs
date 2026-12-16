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
    /// A <see cref="RelatedEntity"/> link that documents of a model carry, by
    /// purpose key. A renderer shows these as the model's links table; a
    /// document detail view resolves the actual targets.
    /// </summary>
    [RockInternal( "20.0" )]
    public class FlexibleDocumentLinkDefinition
    {
        /// <summary>
        /// Gets or sets the <see cref="RelatedEntity.PurposeKey"/> of the link,
        /// such as <see cref="RelatedEntityPurposeKey.FlexibleDocumentPrimary"/>.
        /// Uppercase letters, digits, and hyphens, unique within the model.
        /// </summary>
        public string PurposeKey { get; set; }

        /// <summary>
        /// Gets or sets the full name of the linked entity type, such as
        /// <c>Rock.Model.Person</c>. Must match a registered
        /// <see cref="EntityType"/>.
        /// </summary>
        public string TargetEntityType { get; set; }

        /// <summary>
        /// Gets or sets the one-line explanation of what the linked entity is to
        /// the document.
        /// </summary>
        public string Description { get; set; }
    }
}
