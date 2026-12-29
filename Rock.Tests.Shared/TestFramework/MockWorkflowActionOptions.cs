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

namespace Rock.Tests.Shared.TestFramework;

/// <summary>
/// The options that describe the settings and workflow of an action created by
/// <see cref="MockWorkflowHelper"/>.
/// </summary>
public class MockWorkflowActionOptions
{
    /// <summary>
    /// The action settings, by attribute key. Any setting that is not included
    /// uses the default value from the field attribute on the action class.
    /// </summary>
    public Dictionary<string, string> AttributeValues { get; set; } = new Dictionary<string, string>();

    /// <summary>
    /// The values of the workflow's attributes, by attribute key. An attribute
    /// is created on the workflow for each one. Include an attribute with an
    /// empty value if the action will store a result in it.
    /// </summary>
    public Dictionary<string, string> WorkflowAttributeValues { get; set; } = new Dictionary<string, string>();

    /// <summary>
    /// Points settings of the action at attributes of the workflow. The key is
    /// the attribute key of the action setting, and the value is the attribute
    /// key of the workflow attribute, which must also be in
    /// <see cref="WorkflowAttributeValues"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Use this for settings where a person picks a workflow attribute when they
    /// configure the action, such as those defined with <c>[WorkflowAttribute]</c>
    /// or <c>[WorkflowTextOrAttribute]</c>. Rock stores the unique identifier of
    /// the chosen attribute as the value of the setting. The helper creates the
    /// workflow attributes, so a test does not know their identifiers. It uses
    /// this map to look up each one and store it in the setting.
    /// </para>
    /// <para>
    /// The action can then read the value of that workflow attribute, or store a
    /// result in it. This does not change the value of the workflow attribute. If
    /// a setting is also in <see cref="AttributeValues"/>, this map is used.
    /// </para>
    /// </remarks>
    /// <example>
    /// The action below reads its "Person" setting from the "Requester" workflow
    /// attribute, and stores its result in the "NewTask" workflow attribute.
    /// <code>
    /// WorkflowAttributeValues = new Dictionary&lt;string, string&gt;
    /// {
    ///     ["Requester"] = personAliasGuid,
    ///     ["NewTask"] = ""
    /// },
    /// AttributeToWorkflowAttributeMap = new Dictionary&lt;string, string&gt;
    /// {
    ///     ["Person"] = "Requester",
    ///     ["Result"] = "NewTask"
    /// }
    /// </code>
    /// </example>
    public Dictionary<string, string> AttributeToWorkflowAttributeMap { get; set; } = new Dictionary<string, string>();
}
