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

namespace Rock.Rest;

/// <summary>
/// Lets a REST v2 endpoint accept the named collections of related records in
/// its request body. The v2 API otherwise ignores every related record a client
/// sends. Only the records in the named collections are read, any related
/// records nested inside them are still ignored.
/// </summary>
/// <remarks>
/// The endpoint is responsible for deciding what to save from the records. The
/// attribute changes only how the body is read and documented, not responses.
/// </remarks>
[AttributeUsage( AttributeTargets.Parameter, AllowMultiple = false )]
internal sealed class IncludeRelatedRecordsAttribute : System.Attribute
{
    /// <summary>
    /// The names of the collection properties that are accepted in the body.
    /// </summary>
    public IReadOnlyCollection<string> PropertyNames { get; }

    /// <summary>
    /// Creates a new instance of <see cref="IncludeRelatedRecordsAttribute"/>
    /// that accepts the specified properties.
    /// </summary>
    /// <param name="propertyNames">The names of the <see cref="ICollection{T}"/> properties on the type of the body.</param>
    public IncludeRelatedRecordsAttribute( params string[] propertyNames )
    {
        PropertyNames = propertyNames;
    }
}
