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
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Web.UI;
using System.Web.UI.WebControls;

using Newtonsoft.Json;

using Rock.Data;
using Rock.Web.UI.Controls;

namespace Rock.Reporting.DataFilter
{
    /// <summary>
    /// Abstract class that is used by DataFilters that let a user select a field/attribute of an entity
    /// </summary>
    public abstract class EntityFieldFilter : DataFilterComponent, IUpdateSelectionFromRockRequestContext
    {
#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Renders the entity fields controls.
        /// </summary>
        /// <param name="entityType">Type of the entity.</param>
        /// <param name="filterControl">The filter control.</param>
        /// <param name="writer">The writer.</param>
        /// <param name="entityFields">The entity fields.</param>
        /// <param name="ddlEntityField">The DDL entity field.</param>
        /// <param name="propertyControls">The property controls.</param>
        /// <param name="propertyControlsPrefix">The property controls prefix.</param>
        /// <param name="filterMode">The filter mode.</param>
        public void RenderEntityFieldsControls( Type entityType, FilterField filterControl, HtmlTextWriter writer, List<EntityField> entityFields,
            DropDownList ddlEntityField, List<Control> propertyControls, string propertyControlsPrefix, FilterMode filterMode )
        {
            string selectedEntityField = ddlEntityField.SelectedValue;

            writer.AddAttribute( "class", "row form-row" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div );

            bool entityFieldPickerIsHidden = filterMode == FilterMode.SimpleFilter;

            if ( entityFieldPickerIsHidden )
            {
                ddlEntityField.Style[HtmlTextWriterStyle.Display] = "none";
            }

            if ( !entityFieldPickerIsHidden )
            {
                // Only enhance for long lists if the dropdownlist will be displayed. The RockDropDownList creates a custom searchable dropdown element 
                // if EnhanceForLongLists is set to true and sets the display attribute on the default element to false, setting the display to none only
                // affects the default control, thus the searchable element will still be visible
                if ( ddlEntityField is RockDropDownList rockDropDownList )
                {
                    rockDropDownList.EnhanceForLongLists = true;
                }

                writer.AddAttribute( "class", "col-md-5 col-lg-4" );
                writer.RenderBeginTag( HtmlTextWriterTag.Div );
                ddlEntityField.AddCssClass( "entity-property-selection" );
                ddlEntityField.RenderControl( writer );
                writer.RenderEndTag();
            }
            else
            {
                // render it as hidden (we'll need the postback value)
                ddlEntityField.RenderControl( writer );
            }

            writer.AddAttribute( "class", entityFieldPickerIsHidden ? "col-md-12" : "col-md-7 col-lg-8" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div );

            if ( entityFieldPickerIsHidden && ddlEntityField.SelectedItem != null )
            {
                var filterLabel = filterControl.Label ?? ddlEntityField.SelectedItem.Text;
                if ( filterControl.ShowCheckbox )
                {
                    // special case when a filter is a entity field filter: render the checkbox here instead of in FilterField.cs
                    filterControl.cbIncludeFilter.Text = filterLabel;
                    filterControl.cbIncludeFilter.RenderControl( writer );
                }
            }

            // generate result for "none"
            StringBuilder sb = new StringBuilder();
            string lineFormat = @"
            case '{0}': {1}; break;";

            int fieldIndex = 0;
            sb.AppendFormat( lineFormat, fieldIndex, "result = ''" );
            fieldIndex++;

            // render empty row for "none"
            writer.AddAttribute( "class", "row form-row field-criteria" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div );
            writer.RenderEndTag();  // "row form-row field-criteria"

            // render the controls for the selectedEntityField
            string controlId = string.Format( "{0}_{1}", propertyControlsPrefix, selectedEntityField );
            var control = propertyControls.FirstOrDefault( c => c.ID == controlId );
            if ( control != null )
            {
                if ( control is IAttributeAccessor )
                {
                    ( control as IAttributeAccessor ).SetAttribute( "data-entity-field-name", selectedEntityField );
                }

                control.RenderControl( writer );
            }

            // Only fields offered in the picker get a format case, so fields hidden from this person
            // don't reach the page source. A saved selection was already added to the picker.
            var offeredFieldNames = new HashSet<string>( ddlEntityField.Items.OfType<ListItem>().Select( i => i.Value ) );

            // create a javascript block for all the possible entityFields which will get rendered once per entityType
            foreach ( var entityField in entityFields.Where( f => offeredFieldNames.Contains( f.UniqueName ) ) )
            {
                string clientFormatSelection = entityField.FieldType.Field.GetFilterFormatScript( entityField.FieldConfig, entityField.TitleWithoutQualifier );

                if ( clientFormatSelection != string.Empty )
                {
                    sb.AppendFormat( lineFormat, entityField.UniqueName, clientFormatSelection );
                }

                fieldIndex++;
            }

            writer.RenderEndTag();  // col-md-9 or col-md-12

            writer.RenderEndTag();  // "row"

            string scriptFormat = @"
    function {0}PropertySelection($content){{
        var selectedFieldName = $('select.entity-property-selection', $content).find(':selected').val();
        if (!selectedFieldName || selectedFieldName == '') {{
            selectedFieldName = '0'
        }}
        var $selectedContent = $('[data-entity-field-name=' + selectedFieldName + ']', $content)
        var result = '';
        switch(selectedFieldName) {{
            {1}
        }}
        return result;
    }}
";

            string script = string.Format( scriptFormat, entityType.Name, sb.ToString() );
            ScriptManager.RegisterStartupScript( filterControl, typeof( FilterField ), entityType.Name + "-property-selection", script, true );
        }

        /// <summary>
        /// Sets the entity field selection.
        /// </summary>
        /// <param name="entityFields">The entity fields.</param>
        /// <param name="ddlProperty">The DDL property.</param>
        /// <param name="values">The values.</param>
        /// <param name="controls">The controls.</param>
        /// <param name="setFilterValues">if set to <c>true</c> [set filter values].</param>
        public void SetEntityFieldSelection( List<EntityField> entityFields, DropDownList ddlProperty, List<string> values, List<Control> controls, bool setFilterValues = true )
        {
            if ( values.Count > 0 && ddlProperty != null )
            {
                var fieldSelection = values[0];
                var entityField = entityFields.FindFromFilterSelection( fieldSelection );

                if ( entityField != null )
                {
                    string selectedProperty = entityField.UniqueName;
                    if ( ddlProperty.Items.OfType<ListItem>().Any( a => a.Value == selectedProperty ) )
                    {
                        ddlProperty.SelectedValue = selectedProperty;
                    }
                    else
                    {
                        // if this EntityField is not available for the current person, but this dataview filter already has it configured, let them keep it
                        ddlProperty.Items.Add( new ListItem( entityField.Title, entityField.UniqueName ) );
                        ddlProperty.SelectedValue = selectedProperty;
                    }

                    var control = controls.ToList().FirstOrDefault( c => c.ID.EndsWith( "_" + entityField.UniqueName ) );
                    if ( control != null )
                    {
                        if ( values.Count > 1 && setFilterValues )
                        {
                            entityField.FieldType.Field.SetFilterValues( control, entityField.FieldConfig, FixDelimination( values.Skip( 1 ).ToList() ) );
                        }
                    }
                }
            }
        }
#endif

        /// <summary>
        /// Gets the name of the selected field.
        /// </summary>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        public virtual string GetSelectedFieldName( string selection )
        {
            if ( !string.IsNullOrWhiteSpace( selection ) )
            {
                List<string> values = selection.FromJsonOrNull<List<string>>();
                if ( values?.Count > 0 )
                {
                    return values[0];
                }
            }

            return null;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Updates the selection from page parameters.
        /// </summary>
        /// <param name="selection">The selection.</param>
        /// <param name="rockBlock">The rock block.</param>
        /// <returns></returns>
        [RockObsolete( "18.0" )]
        [Obsolete( "This method is obsolete and will be removed in a future version of Rock because the interface that defined it is obsolete." )]
        public virtual string UpdateSelectionFromPageParameters( string selection, Rock.Web.UI.RockBlock rockBlock )
        {
            return selection;
        }
#endif

        /// <summary>
        /// Updates the selection from parameters on the request.
        /// </summary>
        /// <param name="selection">The selection.</param>
        /// <param name="requestContext">The rock request context.</param>
        /// <param name="rockContext">The rock database context.</param>
        /// <returns></returns>
        public virtual string UpdateSelectionFromRockRequestContext( string selection, Rock.Net.RockRequestContext requestContext, RockContext rockContext )
        {
            if ( !string.IsNullOrWhiteSpace( selection ) )
            {
                var values = JsonConvert.DeserializeObject<List<string>>( selection );

                // selection list  is either "FieldName, Comparison, Value(s)" or "FieldName, Value(s)"
                if ( values.Count == 3 )
                {
                    var pageParamValue = requestContext.GetPageParameter( values[0] );
                    if ( !string.IsNullOrEmpty( pageParamValue ) )
                    {
                        values[2] = pageParamValue;
                        return values.ToJson();
                    }
                }
                else if ( values.Count == 2 )
                {
                    var pageParamValue = requestContext.GetPageParameter( values[0] );
                    if ( !string.IsNullOrEmpty( pageParamValue ) )
                    {
                        values[1] = pageParamValue;
                        return values.ToJson();
                    }
                }

            }

            return selection;
        }

        /// <summary>
        /// Updates the selection from user preference selection if the original selection is compatible with the user preference
        /// </summary>
        /// <param name="selection">The original selection value from the saved data filter</param>
        /// <param name="userPreferenceSelection">The user preference selection value</param>
        /// <param name="setFieldNameSelection">if set to <c>true</c> [set field name selection].</param>
        /// <returns></returns>
        public string UpdateSelectionFromUserPreferenceSelection( string selection, string userPreferenceSelection, bool setFieldNameSelection = false )
        {
            if ( !string.IsNullOrWhiteSpace( selection ) )
            {
                var selectionValues = JsonConvert.DeserializeObject<List<string>>( selection );
                List<string> userPreferenceValues = null;
                try
                {
                    userPreferenceValues = JsonConvert.DeserializeObject<List<string>>( userPreferenceSelection );
                }
                catch
                {
                    userPreferenceValues = null;
                }

                // only apply the UserPreferenceValues if they match the structure of the saved selection values
                if ( userPreferenceValues != null )
                {
                    if ( userPreferenceValues.Count >= 1 )
                    {
                        if ( setFieldNameSelection )
                        {
                            selectionValues[0] = userPreferenceValues[0];
                        }
                        else
                        {
                            // if the fieldname is different than the orig, don't use the user preference
                            if ( selectionValues[0] != userPreferenceValues[0] )
                            {
                                return selection;
                            }
                        }
                    }

                    // selection list  is either "FieldName, Comparison, Value(s)" or "FieldName, Value(s)", so only update the selection if it is one of those
                    if ( selectionValues.Count == 3 && userPreferenceValues.Count == 3 )
                    {
                        selectionValues[1] = userPreferenceValues[1];
                        selectionValues[2] = userPreferenceValues[2];
                        return selectionValues.ToJson();

                    }
                    else if ( selectionValues.Count == 2 && userPreferenceValues.Count == 2 )
                    {
                        selectionValues[1] = userPreferenceValues[1];
                        return selectionValues.ToJson();
                    }
                }
            }

            return selection;
        }

        /// <summary>
        /// Builds an expression for an attribute field
        /// </summary>
        /// <param name="serviceInstance">The service instance.</param>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="entityField">The property.</param>
        /// <param name="values">The values.</param>
        /// <returns></returns>
        public Expression GetAttributeExpression( IService serviceInstance, ParameterExpression parameterExpression, EntityField entityField, List<string> values )
        {
            return Rock.Utility.ExpressionHelper.GetAttributeExpression( serviceInstance, parameterExpression, entityField, values );
        }

        /// <summary>
        /// Determines whether the person may view the attribute identified by the specified unique identifier.
        /// </summary>
        /// <param name="attributeGuid">The unique identifier of the attribute, or <c>null</c> when the field is not an attribute.</param>
        /// <param name="person">The person who is selecting the filter field.</param>
        /// <returns><c>true</c> if there is no attribute to check, the attribute no longer exists, or the person is authorized to view it; otherwise <c>false</c>.</returns>
        protected static bool IsAttributeViewable( Guid? attributeGuid, Rock.Model.Person person )
        {
            if ( !attributeGuid.HasValue )
            {
                return true;
            }

            var attribute = Rock.Web.Cache.AttributeCache.Get( attributeGuid.Value );

            return attribute == null || attribute.IsAuthorized( Rock.Security.Authorization.VIEW, person );
        }

        /// <summary>
        /// Gets the entity fields that the person may select, leaving out attributes the person is not authorized to view.
        /// </summary>
        /// <param name="entityFields">The entity fields available to the filter.</param>
        /// <param name="person">The person who is selecting the filter field.</param>
        /// <returns>The property fields and the attribute fields the person is authorized to view.</returns>
        protected static List<EntityField> GetViewableAttributeFields( List<EntityField> entityFields, Rock.Model.Person person )
        {
            return entityFields
                .Where( f => f.FieldKind != FieldKind.Attribute || IsAttributeViewable( f.AttributeGuid, person ) )
                .ToList();
        }

        /// <summary>
        /// Determines whether the person may view the field that a stored filter selection refers to.
        /// </summary>
        /// <param name="entityFields">The entity fields available to the filter.</param>
        /// <param name="fieldSelection">The field part of the stored selection, in any of the forms <see cref="EntityFieldExtensions.FindFromFilterSelection(List{EntityField}, string)"/> accepts.</param>
        /// <param name="person">The person who is editing the filter.</param>
        /// <returns><c>true</c> if no field is selected, the field is not found or is not an attribute, or the person is authorized to view the attribute; otherwise <c>false</c>.</returns>
        protected static bool IsFieldSelectionViewable( List<EntityField> entityFields, string fieldSelection, Rock.Model.Person person )
        {
            return IsFieldSelectionViewable( entityFields, fieldSelection, attributeGuid => IsAttributeViewable( attributeGuid, person ) );
        }

        /// <summary>
        /// Determines whether the field that a stored filter selection refers to passes the specified attribute check.
        /// </summary>
        /// <param name="entityFields">The entity fields available to the filter.</param>
        /// <param name="fieldSelection">The field part of the stored selection.</param>
        /// <param name="isAttributeViewable">Returns <c>true</c> if the attribute with the given unique identifier may be viewed.</param>
        /// <returns><c>true</c> if no field is selected, the field is not found or is not an attribute, or the attribute passes the check; otherwise <c>false</c>.</returns>
        internal static bool IsFieldSelectionViewable( List<EntityField> entityFields, string fieldSelection, Func<Guid?, bool> isAttributeViewable )
        {
            if ( fieldSelection.IsNullOrWhiteSpace() )
            {
                return true;
            }

            // Resolve the same way GetExpression does, so older stored forms of the key are judged too.
            var entityField = entityFields.FindFromFilterSelection( fieldSelection );

            return entityField == null
                || entityField.FieldKind != FieldKind.Attribute
                || isAttributeViewable( entityField.AttributeGuid );
        }

        /// <summary>
        /// Fixes the delimination of a multi-select value stored prior to v3.0
        /// </summary>
        /// <param name="values">The values.</param>
        /// <returns></returns>
        [System.Diagnostics.DebuggerStepThrough()]
        protected internal List<string> FixDelimination( List<string> values )
        {
            if ( values.Count() == 1 && values[0].Contains( "[" ) )
            {
                try
                {
                    var jsonValues = JsonConvert.DeserializeObject<List<string>>( values[0] );
                    values[0] = jsonValues.AsDelimited( "," );
                }
                catch { }
            }

            return values;
        }

    }
}