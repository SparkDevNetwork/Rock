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

using Rock.Model;

namespace Rock.Tests.Shared.TestFramework;

/// <summary>
/// The options that describe the request and settings of a block created by
/// <see cref="MockBlockHelper"/>.
/// </summary>
public class MockBlockOptions
{
    /// <summary>
    /// The person that is logged in. If this is <c>null</c> then the request
    /// is anonymous.
    /// </summary>
    public Person CurrentPerson { get; set; }

    /// <summary>
    /// The block settings, by attribute key. Any setting that is not included
    /// uses the default value from the field attribute on the block class.
    /// </summary>
    public Dictionary<string, string> AttributeValues { get; set; } = new Dictionary<string, string>();

    /// <summary>
    /// The page parameters of the request, by name.
    /// </summary>
    public Dictionary<string, string> PageParameters { get; set; } = new Dictionary<string, string>();
}
