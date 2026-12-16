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
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

using Rock.Model;

namespace Rock.Data.Internal
{
    /// <summary>
    /// Lists the properties that are checked by save guards. A trust mark
    /// remembers the values of exactly these properties, so code that marks an
    /// entity does not need to know what the guards check.
    /// </summary>
    internal static class GuardedPropertyRegistry
    {
        #region Fields

        /// <summary>
        /// The properties checked by guards, by entity type. This is never
        /// changed after it has been initialized.
        /// </summary>
        private static readonly IReadOnlyDictionary<Type, IReadOnlyList<GuardedProperty>> _properties = new Dictionary<Type, IReadOnlyList<GuardedProperty>>
        {
            [typeof( AttributeQualifier )] = ListSourceGuard.QualifierProperties,
            [typeof( Model.Attribute )] = ListSourceGuard.AttributeProperties
        };

        /// <summary>
        /// The properties found for each runtime type, which may be an Entity
        /// Framework proxy. Types that no guard checks have an empty list.
        /// </summary>
        private static readonly ConcurrentDictionary<Type, IReadOnlyList<GuardedProperty>> _resolvedProperties = new ConcurrentDictionary<Type, IReadOnlyList<GuardedProperty>>();

        #endregion

        #region Methods

        /// <summary>
        /// Gets the properties that guards check on the entity.
        /// </summary>
        /// <param name="entity">The entity.</param>
        /// <returns>The list of properties, which is empty if no guard checks this type of entity.</returns>
        public static IReadOnlyList<GuardedProperty> GetProperties( IEntity entity )
        {
            return _resolvedProperties.GetOrAdd( entity.GetType(), ResolveProperties );
        }

        /// <summary>
        /// Finds the properties for a type by looking at it and its base types.
        /// </summary>
        /// <param name="type">The type of entity.</param>
        /// <returns>The list of properties, which is empty if no guard checks this type of entity.</returns>
        private static IReadOnlyList<GuardedProperty> ResolveProperties( Type type )
        {
            for ( var currentType = type; currentType != null; currentType = currentType.BaseType )
            {
                if ( _properties.TryGetValue( currentType, out var properties ) )
                {
                    return properties;
                }
            }

            return Array.Empty<GuardedProperty>();
        }

        #endregion
    }
}
