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
using System.Data;
using System.Linq;
using System.Linq.Expressions;
#if NETFRAMEWORK
using System.Web.UI;
using System.Web.UI.WebControls;
#endif

using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Reporting;
using Rock.ViewModels.Utility;
using Rock.Web.UI.Controls;

namespace Rock.Field.Types
{
    /// <summary>
    /// Field Type used to display a list of options as checkboxes.  Value is saved as a | delimited list
    /// </summary>
    [Serializable]
    [FieldTypeUsage( FieldTypeUsage.Common )]
    [RockPlatformSupport( Utility.RockPlatform.WebForms, Utility.RockPlatform.Obsidian )]
    [IconSvg( @"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 16 16""><path d=""M8,14a6,6,0,1,1,6-6A6,6,0,0,1,8,14ZM8,3.5A4.5,4.5,0,1,0,12.5,8,4.51,4.51,0,0,0,8,3.5Z""/><circle  cx=""8"" cy=""8"" r=""3""/></svg>" )]
    [Rock.SystemGuid.FieldTypeGuid( Rock.SystemGuid.FieldType.SINGLE_SELECT )]
    public class SelectSingleFieldType : FieldType
    {
        #region Configuration

        private const string VALUES_KEY = "values";
        private const string FIELDTYPE_KEY = "fieldtype";
        private const string REPEAT_COLUMNS = "repeatColumns";

        private const string CUSTOM_VALUES_PUBLIC_KEY = "customValues";

        #endregion

        #region Formatting

        /// <summary>
        /// Gets the text value from the configured values.
        /// </summary>
        /// <param name="privateValue">The private (database) value.</param>
        /// <param name="configuredValues">The key-value pairs that describe which values can be displayed.</param>
        /// <returns>A plain string of text.</returns>
        private string GetTextValueFromConfiguredValues( string privateValue, Dictionary<string, string> configuredValues )
        {
            var selectedValues = privateValue.Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ).ToList();

            return configuredValues
                .Where( v => selectedValues.Contains( v.Key ) )
                .Select( v => v.Value )
                .ToList()
                .AsDelimited( ", " );
        }

        /// <inheritdoc/>
        public override string GetTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            if ( !string.IsNullOrWhiteSpace( privateValue ) && privateConfigurationValues.ContainsKey( VALUES_KEY ) )
            {
                var configuredValues = Helper.GetConfiguredValues( privateConfigurationValues );

                return GetTextValueFromConfiguredValues( privateValue, configuredValues );
            }

            return base.GetTextValue( privateValue, privateConfigurationValues );
        }

        #endregion

        #region Edit Control

        #endregion

        #region Filter Control

        /// <summary>
        /// Determines whether this filter has a filter control
        /// </summary>
        /// <returns></returns>
        public override bool HasFilterControl()
        {
            return true;
        }

        /// <summary>
        /// Gets the equal to compare value (types that don't support an equalto comparison (i.e. singleselect) should return null
        /// </summary>
        /// <returns></returns>
        public override string GetEqualToCompareValue()
        {
            return null;
        }

        /// <summary>
        /// Formats the filter value value.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="value">The value.</param>
        /// <returns></returns>
        public override string FormatFilterValueValue( Dictionary<string, ConfigurationValue> configurationValues, string value )
        {
            var configuredValues = Helper.GetConfiguredValues( configurationValues );
            var selectedValues = value.Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
            return AddQuotes( configuredValues
                .Where( v => selectedValues.Contains( v.Key ) )
                .Select( v => v.Value )
                .ToList()
                .AsDelimited( "' OR '" ) );
        }

        /// <summary>
        /// Gets the filter format script.
        /// </summary>
        /// <param name="configurationValues"></param>
        /// <param name="title">The title.</param>
        /// <returns></returns>
        /// <remarks>
        /// This script must set a javascript variable named 'result' to a friendly string indicating value of filter controls
        /// a '$selectedContent' should be used to limit script to currently selected filter fields
        /// </remarks>
        public override string GetFilterFormatScript( Dictionary<string, ConfigurationValue> configurationValues, string title )
        {
            string titleJs = System.Web.HttpUtility.JavaScriptStringEncode( title );
            var format = "return Rock.reporting.formatFilterForSelectSingleField('{0}', $selectedContent);";
            return string.Format( format, titleJs );
        }

        /// <summary>
        /// Gets a filter expression for an entity property value.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="filterValues">The filter values.</param>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="propertyName">Name of the property.</param>
        /// <param name="propertyType">Type of the property.</param>
        /// <returns></returns>
        /// <remarks>
        /// Used only by enums ( See the EntityHelper.GetEntityFields() method )
        /// </remarks>
        public override Expression PropertyFilterExpression( Dictionary<string, ConfigurationValue> configurationValues, List<string> filterValues, Expression parameterExpression, string propertyName, Type propertyType )
        {
            List<string> selectedValues = filterValues[0].Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
            if ( !selectedValues.Any() )
            {
                // if none of the values are selected, don't filter the results
                return Expression.Constant( true );
            }

            MemberExpression propertyExpression = Expression.Property( parameterExpression, propertyName );

            object constantValue;
            if ( propertyType.IsEnum )
            {
                constantValue = Enum.Parse( propertyType, selectedValues[0] );
            }
            else
            {
                constantValue = selectedValues[0] as string;
            }

            ConstantExpression constantExpression = Expression.Constant( constantValue );
            Expression comparison = Expression.Equal( propertyExpression, constantExpression );

            foreach ( string selectedValue in selectedValues.Skip( 1 ) )
            {
                constantExpression = Expression.Constant( Enum.Parse( propertyType, selectedValue ) );
                comparison = Expression.Or( comparison, Expression.Equal( propertyExpression, constantExpression ) );
            }

            return comparison;
        }

        /// <summary>
        /// Gets a filter expression for an attribute value.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="filterValues">The filter values.</param>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <returns></returns>
        public override Expression AttributeFilterExpression( Dictionary<string, ConfigurationValue> configurationValues, List<string> filterValues, ParameterExpression parameterExpression )
        {
            List<string> selectedValues = null;
            ComparisonType comparisonType = ComparisonType.Contains;

            if ( filterValues.Count == 1 )
            {
                // if there is only one filter value, it is a Contains comparison for the selectedValues
                // This is the normal thing that DataViews would do with a SelectSingleFieldType
                selectedValues = filterValues[0].Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
            }
            else if ( filterValues.Count >= 2 )
            {
                // if there are 2 (or more) filter values, the first is the comparison type and the 2nd is the selected value(s)
                // Note: Rock Lava Entity commands could do this, DataViews don't currently support more than just 'Contains'
                comparisonType = filterValues[0].ConvertToEnum<ComparisonType>( ComparisonType.Contains );

                if ( comparisonType == ComparisonType.EqualTo )
                {
                    // If EqualTo was specified, treat it as Contains
                    comparisonType = ComparisonType.Contains;
                }

                if ( comparisonType == ComparisonType.NotEqualTo )
                {
                    // If NotEqualTo was specified, treat it as DoesNotContain
                    comparisonType = ComparisonType.DoesNotContain;
                }

                selectedValues = filterValues[1].Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
            }

            // if IsBlank (or IsNotBlank)
            if ( ( ComparisonType.IsBlank | ComparisonType.IsNotBlank ).HasFlag( comparisonType ) )
            {
                // Just checking if IsBlank or IsNotBlank, so let ComparisonExpression do its thing
                MemberExpression propertyExpression = Expression.Property( parameterExpression, this.AttributeValueFieldName );
                return ComparisonHelper.ComparisonExpression( comparisonType, propertyExpression, AttributeConstantExpression( string.Empty ) );
            }

            if ( selectedValues?.Any() == true )
            {
                MemberExpression propertyExpression = Expression.Property( parameterExpression, "Value" );
                ConstantExpression constantExpression = Expression.Constant( selectedValues, typeof( List<string> ) );
                Expression expression = Expression.Call( constantExpression, typeof( List<string> ).GetMethod( "Contains", new Type[] { typeof( string ) } ), propertyExpression );
                if ( comparisonType == ComparisonType.DoesNotContain )
                {
                    expression = Expression.Not( expression );
                }

                return expression;
            }


            return new NoAttributeFilterExpression();
        }

        #endregion

        #region Persistence

        /// <inheritdoc/>
        public override bool IsPersistedValueSupported( Dictionary<string, string> privateConfigurationValues )
        {
            var values = privateConfigurationValues.GetValueOrNull( VALUES_KEY ) ?? string.Empty;

            return !values.IsStrictLavaTemplate();
        }

        /// <inheritdoc/>
        public override bool IsPersistedValueInvalidated( Dictionary<string, string> oldPrivateConfigurationValues, Dictionary<string, string> newPrivateConfigurationValues )
        {
            var oldValues = oldPrivateConfigurationValues.GetValueOrNull( VALUES_KEY ) ?? string.Empty;
            var newValues = newPrivateConfigurationValues.GetValueOrNull( VALUES_KEY ) ?? string.Empty;

            if ( oldValues != newValues )
            {
                return true;
            }

            return false;
        }

        /// <inheritdoc/>
        public override bool IsPersistedValueVolatile( Dictionary<string, string> privateConfigurationValues )
        {
            var values = privateConfigurationValues.GetValueOrNull( VALUES_KEY ) ?? string.Empty;

            // No need to resolve lava fields since we don't support lava.
            values = values.ToUpper();

            // If the source is a SQL query then it is volatile since the results
            // of the query might change at any time.
            return values.Contains( "SELECT" ) && values.Contains( "FROM" );
        }

        /// <inheritdoc/>
        public override PersistedValues GetPersistedValues( string privateValue, Dictionary<string, string> privateConfigurationValues, IDictionary<string, object> cache )
        {
            if ( string.IsNullOrWhiteSpace( privateValue ) || !privateConfigurationValues.ContainsKey( VALUES_KEY ) )
            {
                return new PersistedValues
                {
                    TextValue = privateValue,
                    CondensedTextValue = privateValue,
                    HtmlValue = privateValue?.EncodeHtml(),
                    CondensedHtmlValue = privateValue?.EncodeHtml(),
                };
            }

            if ( !( cache?.GetValueOrNull( "configuredValues" ) is Dictionary<string, string> configuredValues ) )
            {
                configuredValues = Helper.GetConfiguredValues( privateConfigurationValues );

                cache?.AddOrReplace( "configuredValues", configuredValues );
            }

            var textValue = GetTextValueFromConfiguredValues( privateValue, configuredValues ) ?? string.Empty;
            var condensedTextValue = textValue.Truncate( CondensedTruncateLength );

            return new PersistedValues
            {
                TextValue = textValue,
                CondensedTextValue = condensedTextValue,
                HtmlValue = textValue.EncodeHtml(),
                CondensedHtmlValue = condensedTextValue.EncodeHtml(),
            };
        }

        #endregion

        #region Field Type Hints

        /// <inheritdoc/>
        internal override FieldTypeHints GetFieldHints( Dictionary<string, string> privateConfigurationValues )
        {
            var listSource = privateConfigurationValues.GetValueOrNull( VALUES_KEY ) ?? string.Empty;

            if ( listSource.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var configuredValues = Helper.GetConfiguredValues( privateConfigurationValues );

            if ( !configuredValues.Any() )
            {
                return null;
            }

            /*
                8/19/26 - CLAUDE

                A list sourced from SQL is reported as incomplete even though every
                row it returned is here. The query can return different rows later,
                and any Lava inside it resolves against whoever is asking, so a
                consumer that treated this as the definitive set could reject a value
                that is perfectly valid at the moment it is used.

                Reason: A list that can answer differently next time is a sample, not
                a complete set, no matter how complete it looks right now.
            */
            var upperSource = listSource.ToUpper();
            var isDynamicSource = ( upperSource.Contains( "SELECT" ) && upperSource.Contains( "FROM" ) )
                || listSource.IsLavaTemplate();

            return new FieldTypeHints
            {
                Values = configuredValues
                    .Select( v => new ListItemBag { Value = v.Key, Text = v.Value } )
                    .ToList(),
                IsCompleteList = !isDynamicSource,

                // ValueFormat is deliberately absent. The stored value is one entry
                // taken from Values with no external referent, so there is nothing
                // to say that Values does not already show.
                Instructions = isDynamicSource
                    ? "These values are produced by a query rather than a fixed list, and the query may resolve differently depending on the context it runs in. Treat them as the values available at the moment they were read rather than the complete set, and read them again rather than caching them."
                    : null
            };
        }

        #endregion

        #region WebForms
#if NETFRAMEWORK

        /// <summary>
        /// Returns a list of the configuration keys
        /// </summary>
        /// <returns></returns>
        public override List<string> ConfigurationKeys()
        {
            List<string> configKeys = new List<string>();
            configKeys.Add( VALUES_KEY );
            configKeys.Add( FIELDTYPE_KEY );
            configKeys.Add( REPEAT_COLUMNS );
            return configKeys;
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetPublicConfigurationValues( Dictionary<string, string> privateConfigurationValues, ConfigurationValueUsage usage, string privateValue )
        {
            var publicConfigurationValues = base.GetPublicConfigurationValues( privateConfigurationValues, usage, privateValue );

            if ( publicConfigurationValues.ContainsKey( VALUES_KEY ) )
            {
                if ( usage == ConfigurationValueUsage.Configure )
                {
                    // customValues contains the actual raw string that comprises the values.
                    // is used while editing the configuration values only.
                    publicConfigurationValues[CUSTOM_VALUES_PUBLIC_KEY] = publicConfigurationValues[VALUES_KEY];
                }

                try
                {
                    var options = Helper.GetConfiguredValues( privateConfigurationValues )
                        .Select( kvp => new
                        {
                            value = kvp.Key,
                            text = kvp.Value
                        } );

                    publicConfigurationValues[VALUES_KEY] = options.ToCamelCaseJson( false, true );
                }
                catch
                {
                    // If there was an error parsing the configured values,
                    // return an empty set. In the future this should probably
                    // also include some sort of error message for the UI.
                    publicConfigurationValues[VALUES_KEY] = "[]";
                }
            }
            else
            {
                publicConfigurationValues[VALUES_KEY] = "[]";
            }

            return publicConfigurationValues;
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetPrivateConfigurationValues( Dictionary<string, string> publicConfigurationValues )
        {
            var privateConfigurationValues = base.GetPrivateConfigurationValues( publicConfigurationValues );

            // Don't allow them to provide the actual value items.
            if ( privateConfigurationValues.ContainsKey( VALUES_KEY ) )
            {
                privateConfigurationValues.Remove( VALUES_KEY );
            }

            // Convert the custom values string into the values to be stored.
            if ( privateConfigurationValues.ContainsKey( CUSTOM_VALUES_PUBLIC_KEY ) )
            {
                privateConfigurationValues[VALUES_KEY] = privateConfigurationValues[CUSTOM_VALUES_PUBLIC_KEY];
                privateConfigurationValues.Remove( CUSTOM_VALUES_PUBLIC_KEY );
            }
            else
            {
                privateConfigurationValues[VALUES_KEY] = "";
            }

            return privateConfigurationValues;
        }

        /// <summary>
        /// Creates the HTML controls required to configure this type of field
        /// </summary>
        /// <returns></returns>
        public override List<Control> ConfigurationControls()
        {
            List<Control> controls = new List<Control>();

            var tbValues = new RockTextBox();
            tbValues.TextMode = TextBoxMode.MultiLine;
            tbValues.Rows = 3;
            tbValues.AutoPostBack = true;
            tbValues.TextChanged += OnQualifierUpdated;
            tbValues.Label = "Values";
            tbValues.Help = "The source of the values to display in a list.  Format is either 'value1,value2,value3,...', 'value1^text1,value2^text2,value3^text3,...', or a SQL Select statement that returns result set with a 'Value' and 'Text' column <span class='tip tip-lava'></span>.";
            controls.Add( tbValues );

            var ddlFieldType = new RockDropDownList();
            ddlFieldType.Items.Add( new ListItem( "Drop Down List", "ddl" ) );
            ddlFieldType.Items.Add( new ListItem( "Drop Down List (Enhanced for Long Lists)", "ddl_enhanced" ) );
            ddlFieldType.Items.Add( new ListItem( "Radio Buttons", "rb" ) );
            ddlFieldType.AutoPostBack = true;
            ddlFieldType.SelectedIndexChanged += OnQualifierUpdated;
            ddlFieldType.Label = "Control Type";
            ddlFieldType.Help = "The type of control to use for selecting a single value from the list.";
            controls.Add( ddlFieldType );

            var tbRepeatColumns = new NumberBox();
            tbRepeatColumns.Label = "Columns";
            tbRepeatColumns.Help = "Select how many columns the list should use before going to the next row. If blank or 0 then 4 columns will be displayed. There is no enforced upper limit however the block this control is used in might add contraints due to available space.";
            tbRepeatColumns.MinimumValue = "0";
            tbRepeatColumns.AutoPostBack = true;
            tbRepeatColumns.TextChanged += OnQualifierUpdated;
            controls.Add( tbRepeatColumns );

            return controls;
        }

        /// <summary>
        /// Gets the configuration value.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <returns></returns>
        public override Dictionary<string, ConfigurationValue> ConfigurationValues( List<Control> controls )
        {
            Dictionary<string, ConfigurationValue> configurationValues = new Dictionary<string, ConfigurationValue>();

            string description = "The source of the values to display in a list.  Format is either 'value1,value2,value3,...', 'value1^text1,value2^text2,value3^text3,...', or a SQL Select statement that returns result set with a 'Value' and 'Text' column <span class='tip tip-lava'></span>.";
            configurationValues.Add( VALUES_KEY, new ConfigurationValue( "Values", description, string.Empty ) );

            description = "The type of control to use for selecting a single value from the list.";
            configurationValues.Add( FIELDTYPE_KEY, new ConfigurationValue( "Control Type", description, "ddl" ) );

            description = "Select how many columns the list should use before going to the next row. If blank 4 is used.";
            configurationValues.Add( REPEAT_COLUMNS, new ConfigurationValue( "Repeat Columns", description, string.Empty ) );

            if ( controls != null && controls.Count > 2 )
            {
                var tbValues = controls[0] as RockTextBox;
                var ddlFieldType = controls[1] as RockDropDownList;
                var tbRepeatColumns = controls[2] as NumberBox;

                tbRepeatColumns.Visible = ddlFieldType.SelectedValue == "rb" ? true : false;

                configurationValues[VALUES_KEY].Value = tbValues.Text;
                configurationValues[FIELDTYPE_KEY].Value = ddlFieldType.SelectedValue;
                configurationValues[REPEAT_COLUMNS].Value = tbRepeatColumns.Visible ? tbRepeatColumns.Text : string.Empty;
            }

            return configurationValues;
        }

        /// <summary>
        /// Sets the configuration value.
        /// </summary>
        /// <param name="controls"></param>
        /// <param name="configurationValues"></param>
        public override void SetConfigurationValues( List<Control> controls, Dictionary<string, ConfigurationValue> configurationValues )
        {
            base.SetConfigurationValues( controls, configurationValues );

            if ( controls != null && controls.Count > 2 && configurationValues != null )
            {
                var tbValues = controls[0] as RockTextBox;
                var ddlFieldType = controls[1] as RockDropDownList;
                var tbRepeatColumns = controls[2] as NumberBox;

                tbValues.Text = configurationValues.ContainsKey( VALUES_KEY ) ? configurationValues[VALUES_KEY].Value : string.Empty;
                ddlFieldType.SelectedValue = configurationValues.ContainsKey( FIELDTYPE_KEY ) ? configurationValues[FIELDTYPE_KEY].Value : ddlFieldType.SelectedValue;
                tbRepeatColumns.Text = configurationValues.ContainsKey( REPEAT_COLUMNS ) ? configurationValues[REPEAT_COLUMNS].Value : string.Empty;
                tbRepeatColumns.Visible = ddlFieldType.SelectedValue == "rb" ? true : false;
            }
        }

        /// <summary>
        /// Returns the field's current value(s)
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="value">Information about the value</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="condensed">Flag indicating if the value should be condensed (i.e. for use in a grid column)</param>
        /// <returns></returns>
        public override string FormatValue( System.Web.UI.Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed )
        {
            return !condensed
                ? GetTextValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) )
                : GetCondensedTextValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) );
        }

        /// <summary>
        /// Returns the value that should be used for sorting, using the most appropriate datatype
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="value">The value.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        public override object SortValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues )
        {
            return value;
        }

        /// <summary>
        /// Creates the control(s) necessary for prompting user for a new value
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id"></param>
        /// <returns>
        /// The control
        /// </returns>
        public override Control EditControl( Dictionary<string, ConfigurationValue> configurationValues, string id )
        {
            if ( configurationValues != null )
            {
                ListControl editControl = null;

                string fieldType = configurationValues.ContainsKey( FIELDTYPE_KEY ) ? configurationValues[FIELDTYPE_KEY].Value : "ddl";
                if ( fieldType == "rb" )
                {
                    editControl = new RockRadioButtonList { ID = id };
                    ( ( RadioButtonList ) editControl ).RepeatDirection = RepeatDirection.Horizontal;

                    if ( configurationValues.ContainsKey( REPEAT_COLUMNS ) )
                    {
                        ( ( RadioButtonList ) editControl ).RepeatColumns = configurationValues[REPEAT_COLUMNS].Value.AsInteger();
                    }
                }
                else
                {
                    editControl = new RockDropDownList { ID = id };
                    ( ( RockDropDownList ) editControl ).EnhanceForLongLists = fieldType == "ddl_enhanced";
                    ( ( RockDropDownList ) editControl ).DisplayEnhancedAsAbsolute = true;
                    editControl.Items.Add( new ListItem() );
                }

                foreach ( var keyVal in Helper.GetConfiguredValues( configurationValues ) )
                {
                    editControl.Items.Add( new ListItem( keyVal.Value, keyVal.Key ) );
                }

                if ( editControl.Items.Count > 0 )
                {
                    return editControl;
                }
            }

            return null;

        }

        /// <summary>
        /// Reads new values entered by the user for the field
        /// </summary>
        /// <param name="control">Parent control that controls were added to in the CreateEditControl() method</param>
        /// <param name="configurationValues"></param>
        /// <returns></returns>
        public override string GetEditValue( Control control, Dictionary<string, ConfigurationValue> configurationValues )
        {
            if ( control != null && control is ListControl )
            {
                return ( ( ListControl ) control ).SelectedValue;
            }

            return null;
        }

        /// <summary>
        /// Sets the value.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="configurationValues"></param>
        /// <param name="value">The value.</param>
        public override void SetEditValue( Control control, Dictionary<string, ConfigurationValue> configurationValues, string value )
        {
            if ( value != null )
            {
                if ( control != null && control is ListControl )
                {
                    ( ( ListControl ) control ).SetValue( value );
                }
            }
        }

        /// <summary>
        /// Gets the filter compare control.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The identifier.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public override Control FilterCompareControl( Dictionary<string, ConfigurationValue> configurationValues, string id, bool required, FilterMode filterMode )
        {
            var lbl = new Label();
            lbl.ID = string.Format( "{0}_lIs", id );
            lbl.AddCssClass( "data-view-filter-label" );
            lbl.Text = "Is";


            // hide the compare control when in SimpleFilter mode
            lbl.Visible = filterMode != FilterMode.SimpleFilter;

            return lbl;
        }

        /// <summary>
        /// Gets the filter compare value.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public override string GetFilterCompareValue( Control control, FilterMode filterMode )
        {
            return null;
        }

        /// <summary>
        /// Gets the filter value value.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        public override string GetFilterValueValue( Control control, Dictionary<string, ConfigurationValue> configurationValues )
        {
            var values = new List<string>();

            if ( control != null && control is CheckBoxList )
            {
                CheckBoxList cbl = ( CheckBoxList ) control;
                foreach ( ListItem li in cbl.Items )
                {
                    if ( li.Selected )
                    {
                        values.Add( li.Value );
                    }
                }
            }

            return values.AsDelimited( "," );
        }

        /// <summary>
        /// Sets the filter compare value.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="value">The value.</param>
        public override void SetFilterCompareValue( Control control, string value )
        {
        }

        /// <summary>
        /// Sets the filter value value.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="value">The value.</param>
        public override void SetFilterValueValue( Control control, Dictionary<string, ConfigurationValue> configurationValues, string value )
        {
            if ( control != null && control is CheckBoxList && value != null )
            {
                var values = value.Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ).ToList();

                CheckBoxList cbl = ( CheckBoxList ) control;
                foreach ( ListItem li in cbl.Items )
                {
                    li.Selected = values.Contains( li.Value );
                }
            }
        }

        /// <summary>
        /// Gets the filter value control.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The identifier.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public override Control FilterValueControl( Dictionary<string, ConfigurationValue> configurationValues, string id, bool required, FilterMode filterMode )
        {
            if ( configurationValues != null && configurationValues.ContainsKey( VALUES_KEY ) )
            {
                var cbList = new RockCheckBoxList();
                cbList.ID = string.Format( "{0}_cbList", id );
                cbList.AddCssClass( "js-filter-control" );
                cbList.RepeatDirection = RepeatDirection.Horizontal;

                foreach ( var keyVal in Helper.GetConfiguredValues( configurationValues ) )
                {
                    cbList.Items.Add( new ListItem( keyVal.Value, keyVal.Key ) );
                }

                if ( cbList.Items.Count > 0 )
                {
                    return cbList;
                }
            }

            return null;
        }

#endif
        #endregion
    }
}
