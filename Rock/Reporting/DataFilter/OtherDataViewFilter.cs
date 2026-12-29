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
using System.Web.UI;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Reporting.DataFilter
{
    /// <summary>
    /// Filter entities using another dataview
    /// </summary>
    [Description( "Filter entities using another dataview" )]
    [Export( typeof( DataFilterComponent ) )]
    [ExportMetadata( "ComponentName", "Other Data View Filter" )]
    [Rock.SystemGuid.EntityTypeGuid( "068C1177-68E5-4D08-8386-96EE3C9880F1" )]
    public class OtherDataViewFilter : DataFilterComponent, IDataFilterWithOverrides, IRelatedChildDataView
    {
        #region Properties

        /// <summary>
        /// Gets the entity type that filter applies to.
        /// </summary>
        /// <value>
        /// The entity that filter applies to.
        /// </value>
        public override string AppliesToEntityType
        {
            get { return string.Empty; }
        }

        /// <summary>
        /// Gets the section.
        /// </summary>
        /// <value>
        /// The section.
        /// </value>
        public override string Section
        {
            get { return string.Empty; }
        }

        /// <summary>
        /// Gets the order.
        /// </summary>
        /// <value>
        /// The order.
        /// </value>
        public override int Order
        {
            get
            {
                return int.MaxValue;
            }
        }

        #endregion

        #region Configuration

        /// <inheritdoc/>
        public override DynamicComponentDefinitionBag GetComponentDefinition( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            return new DynamicComponentDefinitionBag
            {
                Url = requestContext.ResolveRockUrl( "~/Obsidian/Reporting/DataFilters/otherDataViewFilter.obs" )
            };
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetObsidianComponentData( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            var settings = SelectionConfig.Parse( selection );
            var persistedDataViews = DataViewCache.All().Where( dv => dv.IsPersisted() ).Select( dv => dv.Guid.ToString() ).ToList();
            var dataView = DataViewCache.Get( settings.DataViewId.GetValueOrDefault() );
            var dataViewBag = new ListItemBag();

            if ( dataView != null )
            {
                dataViewBag = new ListItemBag
                {
                    Value = dataView.Guid.ToString(),
                    Text = dataView.Name
                };
            }

            var data = new Dictionary<string, string>
            {
                { "entityTypeGuid", EntityTypeCache.Get( entityType )?.Guid.ToString() ?? null },
                { "dataView", dataViewBag.ToCamelCaseJson( false, true ) },
                { "usePersisted", settings.UsePersisted.ToTrueFalse() },
                { "persistedDataViews", persistedDataViews.ToJson() }
            };

            return data;
        }

        /// <inheritdoc/>
        public override string GetSelectionFromObsidianComponentData( Type entityType, Dictionary<string, string> data, RockContext rockContext, RockRequestContext requestContext )
        {
            var dataViewId = 0;
            var usePersisted = data.GetValueOrDefault( "usePersisted", "True" ).AsBooleanOrNull() ?? true;
            var dataViewJson = data.GetValueOrNull( "dataView" );

            if ( dataViewJson != null )
            {
                var dataViewGuid = dataViewJson.FromJsonOrNull<ListItemBag>()?.Value?.AsGuidOrNull() ?? Guid.Empty;
                var dataView = DataViewCache.Get( dataViewGuid );
                dataViewId = dataView?.Id ?? 0;
            }

            var settings = new SelectionConfig { DataViewId = dataViewId, UsePersisted = usePersisted };

            return settings.ToJson();
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Gets the title.
        /// </summary>
        /// <param name="entityType"></param>
        /// <returns></returns>
        public override string GetTitle( Type entityType )
        {
            return "Existing Data View";
        }

        /// <summary>
        /// Formats the selection on the client-side.  When the filter is collapsed by the user, the Filterfield control
        /// will set the description of the filter to whatever is returned by this property.  If including script, the
        /// controls parent container can be referenced through a '$content' variable that is set by the control before 
        /// referencing this property.
        /// </summary>
        /// <value>
        /// The client format script.
        /// </value>
        public override string GetClientFormatSelection( Type entityType )
        {
            var title = "Included In Data View:";
            return $@"Rock.reporting.formatFilterForOtherDataViewFilter('{title}', $content)";
        }

        /// <summary>
        /// Formats the selection.
        /// </summary>
        /// <param name="entityType"></param>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        public override string FormatSelection( Type entityType, string selection )
        {

            var selectionConfig = SelectionConfig.Parse( selection );

            int? dataviewId = selectionConfig.DataViewId;
            if ( dataviewId.HasValue && dataviewId > 0 )
            {
                var dataView = new DataViewService( RockApp.Current.CreateRockContext() ).GetNoTracking( dataviewId.Value );
                if ( dataView != null )
                {
                    return $"Included in '{dataView.Name}' Data View";
                }
                else
                {
                    // a DataView id was specified, but we couldn't find it. So we have a problem.
                    return $"#DataView not found for DataViewId: {dataviewId}#";
                }
            }

            // no dataview was specified, so let's show...
            return "Another Data View";
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Creates the child controls.
        /// </summary>
        /// <returns></returns>
        public override Control[] CreateChildControls( Type entityType, FilterField filterControl )
        {
            int entityTypeId = EntityTypeCache.Get( entityType ).Id;

            var dvpDataView = new DataViewItemPicker();
            dvpDataView.ID = filterControl.ID + "_dvpDataView";
            dvpDataView.CssClass = "js-dataview";
            dvpDataView.SelectItem += DvpDataView_SelectItem;
            filterControl.Controls.Add( dvpDataView );
            dvpDataView.EntityTypeId = entityTypeId;

            var cbUsePersisted = new RockCheckBox();
            cbUsePersisted.Text = "Use Persisted";
            cbUsePersisted.ID = filterControl.ID + "_cbUsePersisted";
            cbUsePersisted.CssClass = "js-usepersisted";
            cbUsePersisted.Checked = true;
            filterControl.Controls.Add( cbUsePersisted );

            return new Control[2] { dvpDataView, cbUsePersisted };
        }

        /// <summary>
        /// Handles the SelectItem event of the DvpDataView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void DvpDataView_SelectItem( object sender, EventArgs e )
        {
            // if selecting another dataview, default the cbUsePersisted to True
            Control control = sender as Control;
            FilterField filterField = control.FirstParentControlOfType<FilterField>();
            var cbUsePersisted = filterField?.ControlsOfTypeRecursive<RockCheckBox>().Where( a => a.HasCssClass( "js-usepersisted" ) ).FirstOrDefault();
            if ( cbUsePersisted != null )
            {
                cbUsePersisted.Checked = true;
            }
        }

        /// <summary>
        /// Renders the controls.
        /// </summary>
        /// <param name="entityType">Type of the entity.</param>
        /// <param name="filterControl">The filter control.</param>
        /// <param name="writer">The writer.</param>
        /// <param name="controls">The controls.</param>
        public override void RenderControls( Type entityType, FilterField filterControl, HtmlTextWriter writer, Control[] controls )
        {
            writer.AddAttribute( HtmlTextWriterAttribute.Class, "row" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div );

            writer.AddAttribute( "class", "col-md-3" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div );
            writer.Write( "<span class='data-view-filter-label'>Data View</span>" );
            writer.RenderEndTag();

            writer.AddAttribute( "class", "col-md-4" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div );
            DataViewItemPicker dataViewItemPicker = controls[0] as DataViewItemPicker;
            dataViewItemPicker.RenderControl( writer );
            writer.RenderEndTag();

            writer.AddAttribute( "class", "col-md-5" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div );
            RockCheckBox cbUsePersisted = controls[1] as RockCheckBox;
            cbUsePersisted.Visible = false;
            int? dataViewId = dataViewItemPicker.SelectedValueAsId();
            if ( dataViewId.HasValue )
            {
                var dataView = new DataViewService( RockApp.Current.CreateRockContext() ).GetNoTracking( dataViewId.Value );
                cbUsePersisted.Visible = dataView.IsPersisted();
            }

            cbUsePersisted.RenderControl( writer );
            writer.RenderEndTag();

            writer.RenderEndTag();
        }
#endif

        /// <summary>
        /// 
        /// </summary>
        protected class SelectionConfig
        {
            /// <summary>
            /// Gets or sets the data view identifier.
            /// </summary>
            /// <value>
            /// The data view identifier.
            /// </value>
            public int? DataViewId { get; set; }

            /// <summary>
            /// Gets or sets a value indicating whether [use persisted].
            /// </summary>
            /// <value>
            ///   <c>true</c> if [use persisted]; otherwise, <c>false</c>.
            /// </value>
            public bool UsePersisted { get; set; }

            /// <summary>
            /// Parses the specified selection.
            /// </summary>
            /// <param name="selection">The selection.</param>
            /// <returns></returns>
            public static SelectionConfig Parse( string selection )
            {
                var selectionConfig = selection.FromJsonOrNull<SelectionConfig>();
                if ( selectionConfig == null )
                {
                    // see if selection is just the plain DataViewId as string (from previous version of config format)
                    selectionConfig = new SelectionConfig();
                    selectionConfig.DataViewId = selection.AsIntegerOrNull();
                    selectionConfig.UsePersisted = true;
                }

                return selectionConfig;
            }
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the selection.
        /// </summary>
        /// <param name="entityType"></param>
        /// <param name="controls">The controls.</param>
        /// <returns></returns>
        public override string GetSelection( Type entityType, Control[] controls )
        {
            var selectionConfig = new SelectionConfig
            {
                DataViewId = ( ( DataViewItemPicker ) controls[0] ).SelectedValue.AsIntegerOrNull(),
                UsePersisted = ( ( RockCheckBox ) controls[1] ).Checked
            };

            return selectionConfig.ToJson();
        }

        /// <summary>
        /// Sets the selection.
        /// </summary>
        /// <param name="entityType"></param>
        /// <param name="controls">The controls.</param>
        /// <param name="selection">The selection.</param>
        public override void SetSelection( Type entityType, Control[] controls, string selection )
        {
            var selectionConfig = SelectionConfig.Parse( selection );

            ( ( DataViewItemPicker ) controls[0] ).SetValue( selectionConfig.DataViewId );
            ( ( RockCheckBox ) controls[1] ).Checked = selectionConfig.UsePersisted;
        }
#endif

        /// <summary>
        /// Gets the selected data view.
        /// </summary>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        public DataView GetSelectedDataView( string selection )
        {
            return GetSelectedDataView( SelectionConfig.Parse( selection ) );
        }

        /// <summary>
        /// Gets the selected data view.
        /// </summary>
        /// <param name="selectionConfig">The selection configuration.</param>
        /// <returns></returns>
        private DataView GetSelectedDataView( SelectionConfig selectionConfig )
        {
            if ( selectionConfig.DataViewId.HasValue && selectionConfig.DataViewId > 0 )
            {
                var dataView = new DataViewService( RockApp.Current.CreateRockContext() ).Get( selectionConfig.DataViewId.Value );
                return dataView;
            }
            else
            {
                return null;
            }
        }

        /// <summary>
        /// Gets the expression.
        /// </summary>
        /// <param name="entityType"></param>
        /// <param name="serviceInstance">The service instance.</param>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        /// <exception cref="System.Exception">Filter issue(s):  + errorMessages.AsDelimited( ;  )</exception>
        public override Expression GetExpression( Type entityType, IService serviceInstance, ParameterExpression parameterExpression, string selection )
        {
            return GetExpressionWithOverrides( entityType, serviceInstance, parameterExpression, null, selection );
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the related data view identifier.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <returns></returns>
        public int? GetRelatedDataViewId( Control[] controls )
        {
            if ( controls == null )
            {
                return null;
            }

            var ddlDataView = ( DataViewItemPicker ) controls[0];
            if ( ddlDataView == null )
            {
                return null;
            }

            return ddlDataView.SelectedValueAsId();
        }
#endif

        /// <inheritdoc/>
        public override int? GetRelatedDataViewId( Type entityType, string selection, RockContext rockContext )
        {
            var dataViewId = SelectionConfig.Parse( selection ).DataViewId;
            return dataViewId.HasValue && dataViewId.Value > 0 ? dataViewId : null;
        }
        #endregion

        #region IDataFilterWithOverrides

        /// <summary>
        /// Gets the expression with overrides.
        /// </summary>
        /// <param name="entityType">Type of the entity.</param>
        /// <param name="serviceInstance">The service instance.</param>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="dataViewFilterOverrides">The data view filter overrides.</param>
        /// <param name="selection">A formatted string representing the filter settings: FieldName, <see cref="ComparisonType">Comparison Type</see>, (optional) Comparison Value(s)</param>
        /// <returns></returns>
        /// <exception cref="System.Exception">Filter issue(s): " + errorMessages.AsDelimited( "; " )</exception>
        public Expression GetExpressionWithOverrides( Type entityType, IService serviceInstance, ParameterExpression parameterExpression, DataViewFilterOverrides dataViewFilterOverrides, string selection )
        {
            var selectionConfig = SelectionConfig.Parse( selection );

            var dataView = this.GetSelectedDataView( selectionConfig );

            if ( dataView == null )
            {
                if ( selectionConfig.DataViewId.HasValue && selectionConfig.DataViewId > 0 )
                {
                    // if there is DataViewId but it isn't in the database, the DataView might have been deleted.  If so, this could return unexpected results.
                    throw new RockDataViewFilterExpressionException( $"DataViewFilter unable to determine DataView for DataViewId {selectionConfig.DataViewId}" );
                }
            }

            if ( dataView != null && dataView.DataViewFilter != null )
            {
                // Verify that there is not a child filter that uses this view (would result in stack-overflow error)
                if ( DataViewService.IsViewInFilter( dataView, dataView.DataViewFilter ) )
                {
                    throw new System.Exception( $"The {dataView.Name} data view references itself recursively within the {this.FormatSelection( entityType, selection )} data filter." );
                }

                if ( selectionConfig.UsePersisted == false )
                {
                    dataViewFilterOverrides?.IgnoreDataViewPersistedValues.Add( dataView.Id );
                }

                Expression expression = dataView.GetExpression( serviceInstance, parameterExpression, dataViewFilterOverrides );
                return expression;
            }

            return null;
        }

        #endregion IDataFilterWithOverrides
    }
}