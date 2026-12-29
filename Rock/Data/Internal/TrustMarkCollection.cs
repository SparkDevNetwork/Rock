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
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Rock.Data.Internal
{
    /// <summary>
    /// The trust marks that belong to a single <see cref="DbContext"/>.
    /// </summary>
    internal sealed class TrustMarkCollection
    {
        #region Fields

        /// <summary>
        /// The marks, keyed by entity instance. New entities all have an
        /// identifier of zero, so they can't be told apart any other way.
        /// </summary>
        private readonly Dictionary<IEntity, TrustMark> _marks = new Dictionary<IEntity, TrustMark>( new InstanceComparer() );

        #endregion

        #region Methods

        /// <summary>
        /// Marks the entity as trusted, replacing any mark it already has.
        /// Nothing is stored when no guard checks this type of entity.
        /// </summary>
        /// <param name="entity">The entity to trust.</param>
        /// <param name="reason">The reason the entity is trusted.</param>
        /// <param name="sourceEntityId">The identifier of the saved entity this one was copied from.</param>
        public void Add( IEntity entity, TrustReason reason, int? sourceEntityId )
        {
            var properties = GuardedPropertyRegistry.GetProperties( entity );

            if ( properties.Count > 0 )
            {
                _marks[entity] = new TrustMark( entity, properties, reason, sourceEntityId );
            }
        }

        /// <summary>
        /// Gets the mark for an entity.
        /// </summary>
        /// <param name="entity">The entity.</param>
        /// <returns>The mark or <c>null</c> if the entity has not been marked.</returns>
        public TrustMark Get( IEntity entity )
        {
            return _marks.TryGetValue( entity, out var mark ) ? mark : null;
        }

        /// <summary>
        /// Moves the mark, if there is one, to another entity. The recorded
        /// values are kept, so the mark only counts if the other entity has the
        /// same values.
        /// </summary>
        /// <param name="fromEntity">The entity that may have a mark.</param>
        /// <param name="toEntity">The entity to receive the mark.</param>
        public void Move( IEntity fromEntity, IEntity toEntity )
        {
            if ( _marks.TryGetValue( fromEntity, out var mark ) )
            {
                _marks.Remove( fromEntity );
                _marks[toEntity] = mark;
            }
        }

        /// <summary>
        /// Removes the marks of all entities that match the predicate.
        /// </summary>
        /// <param name="predicate">Determines whether the mark of an entity is removed.</param>
        public void RemoveWhere( Func<IEntity, bool> predicate )
        {
            foreach ( var entity in _marks.Keys.Where( predicate ).ToList() )
            {
                _marks.Remove( entity );
            }
        }

        #endregion

        #region Support Classes

        /// <summary>
        /// Compares entities by instance, whatever their own equality rules are.
        /// </summary>
        private sealed class InstanceComparer : IEqualityComparer<IEntity>
        {
            /// <inheritdoc/>
            public bool Equals( IEntity x, IEntity y )
            {
                return ReferenceEquals( x, y );
            }

            /// <inheritdoc/>
            public int GetHashCode( IEntity obj )
            {
                return RuntimeHelpers.GetHashCode( obj );
            }
        }

        #endregion
    }
}
