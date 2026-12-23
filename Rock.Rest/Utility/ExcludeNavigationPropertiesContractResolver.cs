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
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Reflection;

using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

using Rock.Data;
using Rock.Web.Cache;

namespace Rock.Rest.Utility
{
    /// <summary>
    /// Custom contract resolver that removes any navigation properties from
    /// the result when serializing. It also stops requiring properties that
    /// only Rock may set.
    /// </summary>
    internal class ExcludeNavigationPropertiesContractResolver : DefaultContractResolver
    {
        /// <summary>
        /// The type whose related records are included, or <c>null</c> when all
        /// navigation properties are removed.
        /// </summary>
        private readonly Type _bodyType;

        /// <summary>
        /// The names of the navigation properties to keep on <see cref="_bodyType"/>.
        /// </summary>
        private readonly HashSet<string> _includedPropertyNames = new HashSet<string>();

        /// <summary>
        /// The types of the records in the included navigation properties.
        /// </summary>
        private readonly HashSet<Type> _includedRecordTypes = new HashSet<Type>();

        /// <summary>
        /// Initializes a new instance of the <see cref="ExcludeNavigationPropertiesContractResolver"/>
        /// class that removes all navigation properties.
        /// </summary>
        public ExcludeNavigationPropertiesContractResolver()
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ExcludeNavigationPropertiesContractResolver"/>
        /// class that keeps some collections of related records on one type.
        /// This is meant for reading a request body, not for responses.
        /// </summary>
        /// <param name="bodyType">The type of the request body.</param>
        /// <param name="includedPropertyNames">The names of the collection properties to keep on <paramref name="bodyType"/>.</param>
        public ExcludeNavigationPropertiesContractResolver( Type bodyType, IEnumerable<string> includedPropertyNames )
        {
            _bodyType = bodyType;

            foreach ( var name in includedPropertyNames )
            {
                _includedPropertyNames.Add( name );
                _includedRecordTypes.Add( bodyType.GetProperty( name ).PropertyType.GetGenericArguments()[0] );
            }
        }

        /// <inheritdoc/>
        protected override IList<JsonProperty> CreateProperties( Type type, MemberSerialization memberSerialization )
        {
            var props = base.CreateProperties( type, memberSerialization );

            props = props
                .Where( p => !IsNavigationPropertyType( p.PropertyType ) || IsIncludedProperty( type, p ) )
                .ToList();

            // Rock discards what a client sends for these, so a body that leaves
            // one out is complete even when the model marks it as required.
            var notClientWritableNames = NotClientWritableAttribute.GetPropertyNames( type );

            foreach ( var prop in props.Where( p => notClientWritableNames.Contains( p.UnderlyingName ) ) )
            {
                prop.Required = Required.Default;
            }

            if ( _includedRecordTypes.Contains( type ) )
            {
                /*
                    12/23/2026 - CLAUDE

                    A client that posts a phone number inside a new person can't
                    know the PersonId, and before these records were read at all a
                    body without IsSystem or IsMessagingEnabled was accepted. Models
                    mark such values as required only because the column does not
                    allow null, so a missing one gets the default for its type.

                    Reason: Don't reject a body that the endpoint used to accept.
                */
                foreach ( var prop in props.Where( p => p.PropertyType.IsValueType ) )
                {
                    prop.Required = Required.Default;
                }
            }

            return props;
        }

        /// <summary>
        /// Determines if the property is a navigation property that should be
        /// kept because the endpoint accepts it in the request body.
        /// </summary>
        /// <param name="type">The type the contract is being created for.</param>
        /// <param name="property">The property to check.</param>
        /// <returns><c>true</c> if the property should be kept; otherwise <c>false</c>.</returns>
        private bool IsIncludedProperty( Type type, JsonProperty property )
        {
            return type == _bodyType && _includedPropertyNames.Contains( property.UnderlyingName );
        }

        /// <summary>
        /// Determines if the type is a navigation property. This is determined
        /// by it either being of type IEntity, IEntityCache, an ICollection&lt;&gt;
        /// of one of those types, or the special properties used by IHasAttributes.
        /// </summary>
        /// <param name="type">The property type.</param>
        /// <returns><c>true</c> if the property type is a navigation property; otherwise <c>false</c>.</returns>
        internal static bool IsNavigationPropertyType( Type type )
        {
            // TODO: We might need to take an additional parameter of the type
            // that owns this property type. Then if it is an IEntity we can
            // perform more strict checks such as only allowing known safe
            // property types, such as bool, int, long, etc.

            if ( typeof( IEntity ).IsAssignableFrom( type ) || typeof( IEntityCache ).IsAssignableFrom( type ) )
            {
                return true;
            }

            // Special check for navigation properties to analytics tables.
            if ( type.Namespace == "Rock.Model" && type.Name.StartsWith( "Analytics" ) )
            {
                return true;
            }

            // Check for types with a [Table] attribute, which indicates it is a
            // database table and almost certainly a navigation property.
            if ( type.GetCustomAttribute<TableAttribute>() != null )
            {
                return true;
            }

            // Special check for the property that handles [HasQueryableAttributes].
            if ( typeof( QueryableAttributeValue ).IsAssignableFrom( type ) )
            {
                return true;
            }

            if ( !type.IsGenericType )
            {
                return false;
            }

            if ( type.GetGenericTypeDefinition() == typeof( ICollection<> ) )
            {
                var genericArgs = type.GetGenericArguments();

                return IsNavigationPropertyType( genericArgs[0] );
            }

            // Special check for IHasAttributes properties.
            if ( type == typeof( Dictionary<string, AttributeCache> ) || type == typeof( Dictionary<string, AttributeValueCache> ) )
            {
                return true;
            }

            return false;
        }
    }
}
