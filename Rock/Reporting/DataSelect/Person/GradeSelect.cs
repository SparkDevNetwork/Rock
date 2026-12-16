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
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Data.Entity.SqlServer;
using System.Linq;
using System.Linq.Expressions;

using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Obsidian.UI.GridField;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Reporting.DataSelect.Person
{
    /// <summary>
    /// 
    /// </summary>
    [Description( "Select the Grade of the Person" )]
    [Export( typeof( DataSelectComponent ) )]
    [ExportMetadata( "ComponentName", "Select Person's Grade" )]
    [Rock.SystemGuid.EntityTypeGuid( "1BF02438-BF23-4BC3-A98A-B5D7523297B2")]
    public class GradeSelect : DataSelectComponent
    {
        #region Properties

        /// <summary>
        /// Gets the name of the entity type. Filter should be an empty string
        /// if it applies to all entities
        /// </summary>
        /// <value>
        /// The name of the entity type.
        /// </value>
        public override string AppliesToEntityType
        {
            get
            {
                return typeof( Rock.Model.Person ).FullName;
            }
        }

        /// <summary>
        /// The PropertyName of the property in the anonymous class returned by the SelectExpression
        /// </summary>
        /// <value>
        /// The name of the column property.
        /// </value>
        public override string ColumnPropertyName
        {
            get
            {
                return GetGlobalGradeLabel();
            }
        }

        /// <summary>
        /// Gets the type of the column field.
        /// </summary>
        /// <value>
        /// The type of the column field.
        /// </value>
        public override Type ColumnFieldType
        {
            get { return typeof( int? ); }
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the grid field.
        /// </summary>
        /// <param name="entityType">Type of the entity.</param>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        public override System.Web.UI.WebControls.DataControlField GetGridField( Type entityType, string selection )
        {
            var result = new CallbackField();
            result.OnFormatDataValue += FormatGridDataValue;

            return result;
        }
#endif

        /// <inheritdoc/>
        public override ObsidianGridField GetObsidianGridField( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            return new GradeField();
        }

        /// <summary>
        /// Value-shaping subclass that converts a graduation year (int?) into a
        /// grade text label (e.g. "5th", "K", "12th") via
        /// <see cref="Rock.Model.Person.GradeFormatted"/>, matching the WebForms
        /// <see cref="CallbackField"/> behavior.
        /// </summary>
        private class GradeField : TextObsidianGridField
        {
            public override object TransformValue( object rawValue, ObsidianGridFieldContext context )
            {
                var fakePerson = new Rock.Model.Person();
                fakePerson.GraduationYear = rawValue as int?;
                return fakePerson.GradeFormatted;
            }
        }

        /// <summary>
        /// Gets the default column header text.
        /// </summary>
        /// <value>
        /// The default column header text.
        /// </value>
        public override string ColumnHeaderText
        {
            get
            {
                return GetGlobalGradeLabel();
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Gets the grade label from GlobalAttributes
        /// </summary>
        /// <returns></returns>
        private string GetGlobalGradeLabel()
        {
            var value = GlobalAttributesCache.Get().GetValue( "core.GradeLabel" );
            return string.IsNullOrWhiteSpace( value ) ? "Grade" : value;
        }

        /// <summary>
        /// Gets the title.
        /// </summary>
        /// <param name="entityType"></param>
        /// <returns></returns>
        /// <value>
        /// The title.
        /// </value>
        public override string GetTitle( Type entityType )
        {
            return GetGlobalGradeLabel();
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Handles the OnFormatDataValue event of the CallbackField control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CallbackField.CallbackEventArgs"/> instance containing the event data.</param>
        /// <exception cref="System.NotImplementedException"></exception>
        protected void FormatGridDataValue( object sender, CallbackField.CallbackEventArgs e )
        {
            var fakePerson = new Rock.Model.Person();
            fakePerson.GraduationYear = e.DataValue as int?;
            e.FormattedValue = fakePerson.GradeFormatted;
        }
#endif

        /// <summary>
        /// Gets the expression.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="entityIdProperty">The entity identifier property.</param>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        public override Expression GetExpression( RockContext context, MemberExpression entityIdProperty, string selection )
        {
            // NOTE: this.GetGridField returns a CallbackField and the grade grid output is figured out up in this.FormatGridDataValue 
            // the callback needs the GraduationYear to format the Grade output
            var personGradeQuery = new PersonService( context ).Queryable()
                    .Select( p => p.GraduationYear );

            var selectGradeExpression = SelectExpressionExtractor.Extract( personGradeQuery, entityIdProperty, "p" );

            return selectGradeExpression;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Creates the child controls.
        /// </summary>
        /// <param name="parentControl"></param>
        /// <returns></returns>
        public override System.Web.UI.Control[] CreateChildControls( System.Web.UI.Control parentControl )
        {
            return new System.Web.UI.Control[] { };
        }

        /// <summary>
        /// Renders the controls.
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="writer">The writer.</param>
        /// <param name="controls">The controls.</param>
        public override void RenderControls( System.Web.UI.Control parentControl, System.Web.UI.HtmlTextWriter writer, System.Web.UI.Control[] controls )
        {
            base.RenderControls( parentControl, writer, controls );
        }

        /// <summary>
        /// Gets the selection.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <returns></returns>
        public override string GetSelection( System.Web.UI.Control[] controls )
        {
            return null;
        }

        /// <summary>
        /// Sets the selection.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <param name="selection">The selection.</param>
        public override void SetSelection( System.Web.UI.Control[] controls, string selection )
        {
            // nothing to do
        }
#endif

        #endregion
    }
}
