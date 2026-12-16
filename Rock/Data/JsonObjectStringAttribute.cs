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
using System.ComponentModel.DataAnnotations;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Rock.Data
{
    /// <summary>
    /// Validates that a string property, when it has a value, holds a single
    /// JSON object rather than an array, a single value, or malformed JSON.
    /// A null, empty, or whitespace value passes, so any rule about empty
    /// values is left to the property's other checks.
    /// </summary>
    /// <remarks>
    /// Entity Framework runs this attribute when changes are saved, so every
    /// write path is held to it, and <see cref="Entity{T}.IsValid"/> reports it
    /// too.
    /// </remarks>
    [AttributeUsage( AttributeTargets.Property )]
    internal sealed class JsonObjectStringAttribute : ValidationAttribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="JsonObjectStringAttribute"/> class.
        /// </summary>
        public JsonObjectStringAttribute()
            : base( "{0} must be a JSON object, not an array or a single value." )
        {
        }

        /// <summary>
        /// Determines whether the specified value is empty or a single JSON object.
        /// </summary>
        /// <param name="value">The value of the property to validate.</param>
        /// <returns><c>true</c> if the value is empty or a single JSON object; otherwise, <c>false</c>.</returns>
        public override bool IsValid( object value )
        {
            var json = value as string;

            if ( string.IsNullOrWhiteSpace( json ) )
            {
                return true;
            }

            try
            {
                return JToken.Parse( json ) is JObject;
            }
            catch ( JsonException )
            {
                return false;
            }
        }
    }
}
