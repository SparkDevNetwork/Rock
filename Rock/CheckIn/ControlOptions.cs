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
namespace Rock.CheckIn
{
    /// <summary>
    /// Determines how controls are displayed in the block.
    /// </summary>
    public static class ControlOptions
    {
        /// <summary>
        /// Hides the field from being displayed.
        /// </summary>
        public const string HIDE = "Hide";

        /// <summary>
        /// The field is display and the value is optional.
        /// </summary>
        public const string OPTIONAL = "Optional";

        /// <summary>
        /// The field is displayed and the value is required.
        /// </summary>
        public const string REQUIRED = "Required";
    }
}
