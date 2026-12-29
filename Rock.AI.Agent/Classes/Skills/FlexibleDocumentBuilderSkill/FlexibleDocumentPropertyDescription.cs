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
using System.ComponentModel;

namespace Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// One property of a model's JSON payload, as sent to and returned from the
/// model tools.
/// </summary>
internal class FlexibleDocumentPropertyDescription
{
    /// <summary>
    /// The property name as it appears in ContentJson.
    /// </summary>
    [Description( "The property name exactly as it appears in ContentJson: a letter followed by letters, digits, or underscores, unique within the model. Required." )]
    public string Name { get; set; }

    /// <summary>
    /// The value type, optionally with an array suffix.
    /// </summary>
    [Description( "The value type: string, integer, decimal, boolean, date, datetime, or object, optionally followed by [] for an array such as string[]. Required." )]
    public string Type { get; set; }

    /// <summary>
    /// Whether every document must carry the property.
    /// </summary>
    [Description( "True when every document must carry the property. The example payload must include every required property." )]
    public bool IsRequired { get; set; }

    /// <summary>
    /// The one-line explanation of the property.
    /// </summary>
    [Description( "A one-line explanation of what the property holds. Required." )]
    public string Description { get; set; }

    /// <summary>
    /// The closed set of values for string types, or null.
    /// </summary>
    [Description( "The closed set of values a string or string[] property may take, such as Open, Resolved. Omit when any value is allowed. Not valid for other types." )]
    public List<string> AllowedValues { get; set; }
}
