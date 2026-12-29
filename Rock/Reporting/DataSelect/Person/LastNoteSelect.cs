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
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Linq;
using System.Linq.Expressions;
using System.Web.UI.WebControls;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Obsidian.UI.GridField;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Reporting.DataSelect.Person
{
    /// <summary>
    /// 
    /// </summary>
    [Description( "Select the Last Public Note of the Person" )]
    [Export( typeof( DataSelectComponent ) )]
    [ExportMetadata( "ComponentName", "Select Last Public Note for a Person" )]
    [Rock.SystemGuid.EntityTypeGuid( "230E6B5E-8472-47E3-91DC-30D5D044665C" )]
    public class LastNoteSelect : DataSelectComponent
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
                return "Last Note";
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
            get { return typeof( string ); }
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the grid field.
        /// </summary>
        /// <param name="entityType">Type of the entity.</param>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        public override DataControlField GetGridField( Type entityType, string selection )
        {
            var callbackField = new CallbackField();

            callbackField.OnFormatDataValue += ( sender, e ) =>
            {
                var noteText = e.DataValue as string;

                // Note text can hold the editor's line breaks and mentions, so
                // it is shown as sanitized HTML rather than encoded. Exports
                // keep the stored text unchanged.
                e.FormattedValue = e.Encode ? NoteService.SanitizeNoteText( noteText ) ?? string.Empty : noteText;
            };

            return callbackField;
        }
#endif

        /// <inheritdoc/>
        public override ObsidianGridField GetObsidianGridField( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            return new NoteTextField();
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
                return "Last Note";
            }
        }

        #endregion

        #region Configuration

        /// <inheritdoc/>
        public override DynamicComponentDefinitionBag GetComponentDefinition( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            var entityTypeIdPerson = EntityTypeCache.GetId<Rock.Model.Person>();
            var noteTypeOptions = new NoteTypeService( rockContext ).Queryable()
                .Where( a => a.EntityTypeId == entityTypeIdPerson )
                .OrderBy( a => a.Order )
                .ThenBy( a => a.Name )
                .Select( a => new ListItemBag { Value = a.Guid.ToString(), Text = a.Name } )
                .ToList();

            return new DynamicComponentDefinitionBag
            {
                Url = requestContext.ResolveRockUrl( "~/Obsidian/Reporting/DataSelects/Person/lastNoteSelect.obs" ),
                Options = new Dictionary<string, string>
                {
                    ["noteTypeOptions"] = noteTypeOptions.ToCamelCaseJson( false, true ),
                }
            };
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetObsidianComponentData( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            var data = new Dictionary<string, string>();
            var noteTypeId = selection.ToIntSafe();

            if ( noteTypeId > 0 )
            {
                var noteType = new NoteTypeService( rockContext ).Get( noteTypeId );
                data.Add( "noteType", noteType?.Guid.ToString() );
            }

            return data;
        }

        /// <inheritdoc/>
        public override string GetSelectionFromObsidianComponentData( Type entityType, Dictionary<string, string> data, RockContext rockContext, RockRequestContext requestContext )
        {
            var noteTypeGuid = data.GetValueOrDefault( "noteType", string.Empty ).AsGuidOrNull();

            if ( noteTypeGuid.HasValue )
            {
                var noteType = new NoteTypeService( rockContext ).Get( noteTypeGuid.Value );

                return noteType?.Id.ToString() ?? string.Empty;
            }

            return string.Empty;
        }

        #endregion

        #region Methods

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
            return "Last Note";
        }

        /// <summary>
        /// Gets the expression.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="entityIdProperty">The entity identifier property.</param>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        public override Expression GetExpression( RockContext context, MemberExpression entityIdProperty, string selection )
        {
            string[] selectionValues = selection.Split( '|' );
            int? noteTypeId = null;
            if ( selectionValues.Count() > 0 )
            {
                noteTypeId = selectionValues[0].AsIntegerOrNull();
            }

            var entityTypeIdPerson = EntityTypeCache.GetId<Rock.Model.Person>();

            // only get PersonNotes that are not Private
            var qryNotes = new NoteService( context ).Queryable().Where( a => a.NoteType.EntityTypeId == entityTypeIdPerson && a.IsPrivateNote == false );

            // Filter before picking the newest note, so the cell shows the newest note the viewer may see.
            if ( ReportingHelper.TryGetReportViewer( out var viewer ) )
            {
                var viewableNoteTypeIds = ReportingHelper.GetViewableNoteTypeIds( viewer, entityTypeIdPerson );
                qryNotes = qryNotes.Where( n => viewableNoteTypeIds.Contains( n.NoteTypeId ) ).AreViewableBy( viewer?.Id );
            }

            if ( noteTypeId.HasValue )
            {
                qryNotes = qryNotes.Where( n => n.NoteTypeId == noteTypeId.Value );
            }

            var qryPersonNotes = new PersonService( context ).Queryable().Select( p => qryNotes.Where( xx => xx.Id == qryNotes.Where( a => a.EntityId == p.Id ).Max( x => x.Id ) ).Select( s => s.Text ).FirstOrDefault() );

            var selectNoteExpression = SelectExpressionExtractor.Extract( qryPersonNotes, entityIdProperty, "p" );

            return selectNoteExpression;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Creates the child controls.
        /// </summary>
        /// <param name="parentControl"></param>
        /// <returns></returns>
        public override System.Web.UI.Control[] CreateChildControls( System.Web.UI.Control parentControl )
        {
            RockDropDownList ddlNoteType = new RockDropDownList();
            ddlNoteType.ID = parentControl.ID + "_ddlNoteType";
            ddlNoteType.Label = "Note Type";
            parentControl.Controls.Add( ddlNoteType );

            var noteTypeService = new NoteTypeService( RockApp.Current.CreateRockContext() );
            var entityTypeIdPerson = EntityTypeCache.GetId<Rock.Model.Person>();
            var noteTypes = noteTypeService.Queryable().Where( a => a.EntityTypeId == entityTypeIdPerson ).OrderBy( a => a.Order ).ThenBy( a => a.Name ).Select( a => new
            {
                a.Id,
                a.Name
            } ).ToList();

            ddlNoteType.Items.Clear();
            ddlNoteType.Items.Add( new ListItem() );
            ddlNoteType.Items.AddRange( noteTypes.Select( a => new ListItem( a.Name, a.Id.ToString() ) ).ToArray() );

            return new System.Web.UI.Control[] { ddlNoteType };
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
            if ( controls.Count() >= 0 )
            {
                RockDropDownList ddlNoteType = controls[0] as RockDropDownList;
                return string.Format( "{0}", ddlNoteType.SelectedValue );
            }

            return string.Empty;
        }

        /// <summary>
        /// Sets the selection.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <param name="selection">The selection.</param>
        public override void SetSelection( System.Web.UI.Control[] controls, string selection )
        {
            if ( controls.Count() >= 0 )
            {
                string[] selectionValues = selection.Split( '|' );
                if ( selectionValues.Length >= 1 )
                {
                    RockDropDownList ddlNoteType = controls[0] as RockDropDownList;
                    ddlNoteType.SelectedValue = selectionValues[0];
                }
            }
        }
#endif

        #endregion

        #region Support Classes

        /// <summary>
        /// Renders note text as sanitized HTML. Note text can hold the editor's
        /// line breaks and mentions, so it is sanitized rather than encoded.
        /// </summary>
        private class NoteTextField : HtmlObsidianGridField
        {
            /// <inheritdoc/>
            public override object TransformValue( object rawValue, ObsidianGridFieldContext context )
            {
                return NoteService.SanitizeNoteText( rawValue as string );
            }
        }

        #endregion
    }
}
