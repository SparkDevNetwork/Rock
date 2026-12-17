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
#if NET
using System;
using System.Collections.Generic;
using System.Linq;

using Rock.Web.Cache;

namespace Rock.Web.UI.Controls;

/// <summary>
/// The parts of the WebForms merge field picker that do not need WebForms.
/// </summary>
public static class MergeFieldPicker
{
    /// <summary>
    /// Gets the entity type information from the merge field identifier.
    /// </summary>
    /// <param name="mergeFieldId">The merge field identifier.</param>
    /// <returns>The entity type information, or <c>null</c> if the identifier is not for an entity type.</returns>
    public static EntityTypeInfo GetEntityTypeInfoFromMergeFieldId( string mergeFieldId )
    {
        var entityTypeInfo = new EntityTypeInfo();
        var entityTypeParts = mergeFieldId.Split( new char[] { '~' }, StringSplitOptions.RemoveEmptyEntries );
        var entityTypeName = entityTypeParts[0];
        var entityType = EntityTypeCache.Get( entityTypeName, false );
        if ( entityType?.IsEntity == true )
        {
            entityTypeInfo.EntityType = entityType;
        }
        else
        {
            return null;
        }

        if ( entityTypeParts.Length > 1 )
        {
            var entityTypeQualifiersParts = entityTypeParts.Skip( 1 ).ToArray();
            var qualifiers = new List<EntityTypeInfo.EntityTypeQualifier>();

            foreach ( var entityTypeQualifiersPart in entityTypeQualifiersParts )
            {
                var qualifierParts = entityTypeQualifiersPart.Split( new char[] { '+', ' ' } ).ToArray();

                if ( qualifierParts.Length == 2 )
                {
                    qualifiers.Add( new EntityTypeInfo.EntityTypeQualifier( qualifierParts[0], qualifierParts[1] ) );
                }
            }

            entityTypeInfo.EntityTypeQualifiers = qualifiers.ToArray();
        }

        return entityTypeInfo;
    }

    /// <summary>
    /// The entity type that a merge field refers to, and the qualifiers that limit it.
    /// </summary>
    public class EntityTypeInfo
    {
        /// <summary>
        /// Gets or sets the type of the entity.
        /// </summary>
        /// <value>
        /// The type of the entity.
        /// </value>
        public EntityTypeCache EntityType { get; set; }

        /// <summary>
        /// Gets or sets the entity type qualifiers.
        /// </summary>
        /// <value>
        /// The entity type qualifiers.
        /// </value>
        public EntityTypeQualifier[] EntityTypeQualifiers { get; set; }

        /// <summary>
        /// A column and the value it must have.
        /// </summary>
        public class EntityTypeQualifier
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="EntityTypeQualifier"/> class.
            /// </summary>
            /// <param name="column">The column.</param>
            /// <param name="value">The value.</param>
            public EntityTypeQualifier( string column, string value )
            {
                this.Column = column;
                this.Value = value;
            }

            /// <summary>
            /// Gets or sets the column.
            /// </summary>
            /// <value>
            /// The column.
            /// </value>
            public string Column { get; set; }

            /// <summary>
            /// Gets or sets the value.
            /// </summary>
            /// <value>
            /// The value.
            /// </value>
            public string Value { get; set; }
        }
    }
}
#endif
