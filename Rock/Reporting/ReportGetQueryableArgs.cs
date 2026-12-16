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
using Rock.Reporting;
using Rock.Web.Cache;

namespace Rock.Reporting
{

    /// <summary>
    /// 
    /// </summary>
    public sealed class ReportGetQueryableArgs
    {
        /// <summary>
        /// Gets or sets the report database context.
        /// </summary>
        /// <value>
        /// The report database context.
        /// </value>
        public Rock.Data.DbContext ReportDbContext { get; set; }

        /// <summary>
        /// Gets or sets the entity fields.
        /// </summary>
        /// <value>
        /// The entity fields.
        /// </value>
        public Dictionary<int, EntityField> EntityFields { get; set; }

        /// <summary>
        /// Gets or sets the attributes.
        /// </summary>
        /// <value>
        /// The attributes.
        /// </value>
        public Dictionary<int, AttributeCache> Attributes { get; set; }

        /// <summary>
        /// Gets or sets the select components.
        /// </summary>
        /// <value>
        /// The select components.
        /// </value>
        public Dictionary<int, ReportField> SelectComponents { get; set; }

        /// <summary>
        /// Gets or sets the sort property.
        /// </summary>
        /// <value>
        /// The sort property.
        /// </value>
        public Rock.Web.UI.Controls.SortProperty SortProperty { get; set; }

        /// <summary>
        /// Gets or sets the data view filter overrides.
        /// </summary>
        /// <value>
        /// The data view filter overrides.
        /// </value>
        public DataViewFilterOverrides DataViewFilterOverrides { get; set; }

        /// <summary>
        /// Gets or sets the database timeout seconds.
        /// </summary>
        /// <value>
        /// The database timeout seconds.
        /// </value>
        public int? DatabaseTimeoutSeconds { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this instance is communication.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is communication; otherwise, <c>false</c>.
        /// </value>
        public bool IsCommunication { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether attribute columns should return
        /// the attribute value's persisted display text
        /// (<see cref="Rock.Model.AttributeValue.PersistedTextValue"/>) as a string
        /// instead of the raw stored value. This yields human-readable values for
        /// field types whose stored form is not display-friendly (for example a
        /// defined value stores a Guid). When <c>false</c> (the default) the raw,
        /// natively typed value is returned, preserving existing behavior.
        /// </summary>
        /// <value>
        ///   <c>true</c> to return persisted display text for attribute columns; otherwise <c>false</c>.
        /// </value>
        /// <remarks>
        /// Internal because this is an edge-use option (currently only the headless
        /// AI agent report runner) that we want to be able to change freely.
        /// </remarks>
        internal bool UseAttributePersistedTextValues { get; set; }

        /// <summary>
        /// Gets or sets the person viewing the report, whose access limits the values that data select columns return.
        /// </summary>
        /// <value>
        /// The person viewing the report, or <c>null</c> for an anonymous viewer.
        /// </value>
        /// <remarks>
        /// Only used when <see cref="IsCurrentPersonKnown"/> is <c>true</c>.
        /// Attribute columns in <see cref="Attributes"/> are not checked here,
        /// so the caller must leave out the ones this person may not view.
        /// </remarks>
        public Person CurrentPerson { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether <see cref="CurrentPerson"/> holds the person viewing the report.
        /// </summary>
        /// <value>
        ///   <c>true</c> if <see cref="CurrentPerson"/> is the viewer, even when it is <c>null</c>; <c>false</c> if no viewer was provided.
        /// </value>
        public bool IsCurrentPersonKnown { get; set; }
    }
}
