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

namespace Rock.ViewModels.Blocks.Reporting.DataViewSearch
{
    /// <summary>
    /// Contains a data view search result row.
    /// </summary>
    public class DataViewSearchResultBag
    {
        /// <summary>
        /// Gets or sets the identifier of the data view.
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// Gets or sets the data view name.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the HTML-encoded category structure that appears before the data view link.
        /// </summary>
        public string Structure { get; set; }

        /// <summary>
        /// Gets or sets the plain text category structure, used for filtering and export.
        /// </summary>
        public string StructureText { get; set; }

        /// <summary>
        /// Gets or sets the target URL for the data view.
        /// </summary>
        public string Url { get; set; }
    }
}
