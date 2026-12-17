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
#if NET
namespace System.Web.UI.WebControls;

/// <summary>
/// Stands in for the WebForms enum of the same name, which shared code and
/// plugins still use in public properties and field attributes.
/// </summary>
public enum SortDirection
{
    /// <summary>
    /// Sort from smallest to largest, such as A to Z.
    /// </summary>
    Ascending = 0,

    /// <summary>
    /// Sort from largest to smallest, such as Z to A.
    /// </summary>
    Descending = 1
}
#endif
