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

namespace Rock.Data.Internal
{
    /// <summary>
    /// A property that a save guard checks. Each property has a single shared
    /// instance, so a trust mark and a guard can match it by reference.
    /// </summary>
    internal sealed class GuardedProperty
    {
        #region Fields

        /// <summary>
        /// Reads the property value from an entity.
        /// </summary>
        private readonly Func<object, object> _getter;

        #endregion

        #region Constructors

        /// <summary>
        /// Prevents a default instance of the <see cref="GuardedProperty"/> class from being created.
        /// Use <see cref="Create{TEntity}(Func{TEntity, object})"/> instead.
        /// </summary>
        /// <param name="getter">Reads the property value from an entity.</param>
        private GuardedProperty( Func<object, object> getter )
        {
            _getter = getter;
        }

        #endregion

        #region Methods

        /// <summary>
        /// Creates the definition of a property that is checked by a guard.
        /// </summary>
        /// <typeparam name="TEntity">The type of entity that declares the property.</typeparam>
        /// <param name="getter">Reads the property value from the entity.</param>
        /// <returns>A new instance of <see cref="GuardedProperty"/>.</returns>
        public static GuardedProperty Create<TEntity>( Func<TEntity, object> getter )
            where TEntity : class, IEntity
        {
            return new GuardedProperty( entity => getter( ( TEntity ) entity ) );
        }

        /// <summary>
        /// Gets the current value of the property.
        /// </summary>
        /// <param name="entity">The entity to read.</param>
        /// <returns>The value of the property.</returns>
        public object GetValue( IEntity entity )
        {
            return _getter( entity );
        }

        #endregion
    }
}
