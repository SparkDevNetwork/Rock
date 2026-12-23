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

namespace Rock.Data.Internal
{
    /// <summary>
    /// Records that system code vouches for an entity, along with the guarded
    /// values it had at the time.
    /// </summary>
    internal sealed class TrustMark
    {
        #region Fields

        /// <summary>
        /// The guarded properties whose values were recorded.
        /// </summary>
        private readonly IReadOnlyList<GuardedProperty> _properties;

        /// <summary>
        /// The recorded values, in the same order as <see cref="_properties"/>.
        /// </summary>
        private readonly object[] _values;

        #endregion

        #region Properties

        /// <summary>
        /// Gets the reason the entity is trusted.
        /// </summary>
        public TrustReason Reason { get; }

        /// <summary>
        /// Gets the identifier of the saved entity this one was copied from.
        /// This is only set for <see cref="TrustReason.VerbatimCopy"/>.
        /// </summary>
        public int? SourceEntityId { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="TrustMark"/> class.
        /// </summary>
        /// <param name="entity">The entity that is trusted.</param>
        /// <param name="properties">The guarded properties to record.</param>
        /// <param name="reason">The reason the entity is trusted.</param>
        /// <param name="sourceEntityId">The identifier of the saved entity this one was copied from.</param>
        public TrustMark( IEntity entity, IReadOnlyList<GuardedProperty> properties, TrustReason reason, int? sourceEntityId )
        {
            Reason = reason;
            SourceEntityId = sourceEntityId;

            _properties = properties;
            _values = new object[properties.Count];

            for ( int i = 0; i < _values.Length; i++ )
            {
                _values[i] = properties[i].GetValue( entity );
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Determines whether the entity still has the values that were
        /// recorded for every one of the specified properties.
        /// </summary>
        /// <param name="entity">The entity to check.</param>
        /// <param name="properties">The properties the guard checks.</param>
        /// <returns><c>true</c> if the values match; otherwise <c>false</c>.</returns>
        public bool Matches( IEntity entity, IReadOnlyList<GuardedProperty> properties )
        {
            foreach ( var property in properties )
            {
                if ( !TryGetValue( property, out var value ) || !Equals( value, property.GetValue( entity ) ) )
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Gets the value that was recorded for a property.
        /// </summary>
        /// <param name="property">The property.</param>
        /// <param name="value">On return, contains the recorded value.</param>
        /// <returns><c>true</c> if a value was recorded for the property; otherwise <c>false</c>.</returns>
        private bool TryGetValue( GuardedProperty property, out object value )
        {
            for ( int i = 0; i < _values.Length; i++ )
            {
                if ( ReferenceEquals( _properties[i], property ) )
                {
                    value = _values[i];
                    return true;
                }
            }

            value = null;
            return false;
        }

        #endregion
    }
}
