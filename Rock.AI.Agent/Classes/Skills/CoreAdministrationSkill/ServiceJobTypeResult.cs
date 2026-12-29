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

namespace Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;

/// <summary>
/// A kind of job that is installed in Rock.
/// </summary>
internal class ServiceJobTypeResult
{
    /// <summary>
    /// The key to pass as the job type of the other job tools.
    /// </summary>
    public string Key { get; set; }

    /// <summary>
    /// The friendly name of the job type.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// What the job type does.
    /// </summary>
    public string Description { get; set; }

    /// <summary>
    /// Whether the job type explains its settings to agents. An agent cannot
    /// write the settings of a job type that does not.
    /// </summary>
    public bool HasInstructions { get; set; }
}
