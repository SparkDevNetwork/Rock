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
using System.Web;
#if NETFRAMEWORK
using System.Web.UI;
using System.Web.UI.WebControls;

#endif
using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Reporting;
using Rock.Security;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Field.Types
{
    /// <summary>
    /// Field used to save and display a key/value list
    /// </summary>
    [Serializable]
    [FieldTypeUsage( FieldTypeUsage.Administrative )]
    [RockPlatformSupport( Utility.RockPlatform.WebForms, Utility.RockPlatform.Obsidian )]
    [Rock.SystemGuid.FieldTypeGuid( Rock.SystemGuid.FieldType.VALUE_LIST )]
    public class ValueListFieldType : FieldType, IEntityReferenceFieldType
    {
        private const string VALUES_KEY = "values";
        private const string ALLOW_HTML = "allowhtml";
        private const string ALLOW_LAVA = "allowlava";
        private const string DEFINED_TYPES_PROPERTY_KEY = "definedTypes";

        #region Configuration

        /// <inheritdoc/>
        public override Dictionary<string, string> GetPublicEditConfigurationProperties( Dictionary<string, string> privateConfigurationValues )
        {
            var configurationProperties = base.GetPublicEditConfigurationProperties( privateConfigurationValues );

            // Get a list of all DefinedTypes that can be selected.
            var definedTypes = DefinedTypeCache.All()
                .OrderBy( t => t.Name )
                .Select( t => new ListItemBag
                {
                    Value = t.Guid.ToString(),
                    Text = t.Name
                } )
                .ToList();

            configurationProperties[DEFINED_TYPES_PROPERTY_KEY] = definedTypes.ToCamelCaseJson( false, true );

            return configurationProperties;
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetPublicConfigurationValues( Dictionary<string, string> privateConfigurationValues, ConfigurationValueUsage usage, string privateValue )
        {
            var publicConfigurationValues = base.GetPublicConfigurationValues( privateConfigurationValues, usage, privateValue );

            var definedType = DefinedTypeCache.Get( privateConfigurationValues.GetValueOrNull( "definedtype" ).AsInteger() );
            var selectedValues = privateValue?.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ) ?? new string[0];

            // Defined value options are keyed by Id, so a saved value is kept by
            // matching its Id rather than its Guid.
            var options = GetCustomValues( privateConfigurationValues.ToDictionary( k => k.Key, k => new ConfigurationValue( k.Value ) ) )
                .Where( kvp => definedType == null
                    || selectedValues.Contains( kvp.Key )
                    || DefinedValueCache.Get( kvp.Key.AsInteger() )?.IsAuthorized( Authorization.VIEW, RockRequestContextAccessor.Current?.CurrentPerson ) == true )
                .Select( kvp => new ListItemBag
                {
                    Value = kvp.Key,
                    Text = kvp.Value
                } )
                .ToCamelCaseJson( false, true );

            publicConfigurationValues[VALUES_KEY] = options;

            if ( usage != ConfigurationValueUsage.Configure )
            {
                publicConfigurationValues.Remove( "definedtype" );
                publicConfigurationValues.Remove( "customvalues" );
            }

            if ( publicConfigurationValues.ContainsKey( "definedtype" ) )
            {
                var definedTypeId = publicConfigurationValues["definedtype"].AsIntegerOrNull();

                if ( definedTypeId.HasValue )
                {
                    publicConfigurationValues["definedtype"] = DefinedTypeCache.Get( definedTypeId.Value )?.Guid.ToString() ?? "";
                }
                else
                {
                    publicConfigurationValues["definedtype"] = "";
                }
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

            // Convert the defined type value from Guid to Id.
            if ( privateConfigurationValues.ContainsKey( "definedtype" ) )
            {
                var definedTypeGuid = privateConfigurationValues["definedtype"].AsGuidOrNull();

                if ( definedTypeGuid.HasValue )
                {
                    privateConfigurationValues["definedtype"] = DefinedTypeCache.Get( definedTypeGuid.Value )?.Id.ToString() ?? "";
                }
                else
                {
                    privateConfigurationValues["definedtype"] = "";
                }
            }

            return privateConfigurationValues;
        }

        /// <summary>
        /// Gets the custom values that have been defined. These reflect either the
        /// defined type values or the custom options entered into the custom values
        /// text box.
        /// </summary>
        /// <param name="configurationValues"></param>
        /// <returns></returns>
        private Dictionary<string, string> GetCustomValues( Dictionary<string, ConfigurationValue> configurationValues )
        {
            var definedTypeId = configurationValues.GetConfigurationValueAsString( "definedtype" ).AsIntegerOrNull();

            if ( definedTypeId.HasValue )
            {
                var definedType = DefinedTypeCache.Get( definedTypeId.Value );

                if ( definedType != null )
                {
                    return definedType.DefinedValues
                        .ToDictionary( v => v.Id.ToString(), v => v.Value );
                }
            }

            return Helper.GetConfiguredValues( configurationValues, "customvalues" );
        }

        #endregion

        #region Formatting

        /// <inheritdoc/>
        public override string GetTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            var values = privateValue?.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ).ToArray() ?? new string[0];
            values = values.Select( s => HttpUtility.UrlDecode( s ) ).ToArray();

            if ( privateConfigurationValues != null && privateConfigurationValues.ContainsKey( "definedtype" ) )
            {
                if ( Int32.TryParse( privateConfigurationValues["definedtype"], out int definedTypeId ) )
                {
                    for ( int i = 0; i < values.Length; i++ )
                    {
                        var definedValue = DefinedValueCache.Get( values[i].AsInteger() );
                        if ( definedValue != null )
                        {
                            values[i] = definedValue.Value;
                        }
                    }
                }
            }

            return values.ToList().AsDelimited( ", " );
        }

        #endregion

        #region Edit Control

        /// <inheritdoc/>
        public override string GetPublicValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            var values = privateValue?.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ) ?? new string[0];
            values = values.Select( s => HttpUtility.UrlDecode( s ) ).ToArray();

            return values.ToCamelCaseJson( false, true );
        }

        /// <inheritdoc/>
        public override string GetPrivateEditValue( string publicValue, Dictionary<string, string> privateConfigurationValues )
        {
            var values = publicValue.FromJsonOrNull<List<string>>();

            if ( values == null )
            {
                return string.Empty;
            }

            var customValues = GetCustomValues( privateConfigurationValues.ToDictionary( k => k.Key, k => new ConfigurationValue( k.Value ) ) );

            // If there are any custom values, then ensure that all values we
            // got from the public device are valid. If not, ignore them.
            if ( customValues.Any() )
            {
                values = values
                    .Where( v => customValues.ContainsKey( v ) )
                    .ToList();
            }

            return values.JoinStrings( "|" );
        }

        /// <inheritdoc/>
        public override StringValidationRule GetValidationRules( Dictionary<string, string> privateConfigurationValues )
        {
            var allowHtml = privateConfigurationValues.GetValueOrDefault( ALLOW_HTML, string.Empty ).AsBoolean();
            var allowLava = privateConfigurationValues.GetValueOrDefault( ALLOW_LAVA, string.Empty ).AsBoolean();

            if ( allowHtml && allowLava )
            {
                return StringValueValidator.GetEffectiveRules( StringValidationProfile.LavaAndBasicHtml );
            }
            else if ( allowHtml )
            {
                return StringValueValidator.GetEffectiveRules( StringValidationProfile.BasicHtml );
            }
            else if ( allowLava )
            {
                return StringValueValidator.GetEffectiveRules( StringValidationProfile.PlainText,
                    excludedRules: StringValidationRule.LavaFormatting | StringValidationRule.LavaCommands );
            }

            return StringValueValidator.GetEffectiveRules( StringValidationProfile.PlainText );
        }

        #endregion

        #region Filter Control

        /// <summary>
        /// Determines whether this filter has a filter control
        /// </summary>
        /// <returns></returns>
        public override bool HasFilterControl()
        {
            return false;
        }

        #endregion

        #region Persistence

        /// <inheritdoc/>
        public override bool IsPersistedValueInvalidated( Dictionary<string, string> oldPrivateConfigurationValues, Dictionary<string, string> newPrivateConfigurationValues )
        {
            var oldDefinedtype = oldPrivateConfigurationValues.GetValueOrNull( "definedtype" ) ?? string.Empty;
            var newDefinedtype = newPrivateConfigurationValues.GetValueOrNull( "definedtype" ) ?? string.Empty;

            return oldDefinedtype != newDefinedtype;
        }

        #endregion

        #region IEntityReferenceFieldType

        /// <inheritdoc/>
        List<ReferencedEntity> IEntityReferenceFieldType.GetReferencedEntities( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            var values = privateValue?.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ) ?? new string[0];
            values = values.Select( s => HttpUtility.UrlDecode( s ) ).ToArray();

            if ( privateConfigurationValues != null && privateConfigurationValues.ContainsKey( "definedtype" ) )
            {
                if ( Int32.TryParse( privateConfigurationValues["definedtype"], out int definedTypeId ) )
                {
                    return values.Select( v => v.AsIntegerOrNull() )
                        .Where( id => id.HasValue )
                        .Select( id => DefinedValueCache.Get( id.Value ) )
                        .Where( dv => dv != null )
                        .Select( dv => new ReferencedEntity( EntityTypeCache.GetId<DefinedValue>().Value, dv.Id ) )
                        .ToList();
                }
            }

            return null;
        }

        /// <inheritdoc/>
        List<ReferencedProperty> IEntityReferenceFieldType.GetReferencedProperties( Dictionary<string, string> privateConfigurationValues )
        {
            // This field type references the Name property of a Defined Value and
            // should have its persisted values updated when changed.
            return new List<ReferencedProperty>
            {
                new ReferencedProperty( EntityTypeCache.GetId<DefinedValue>().Value, nameof( DefinedValue.Value ) )
            };
        }

        #endregion

        #region Value Hinting

        /// <inheritdoc/>
        /// <remarks>
        /// Three things here are easy to get wrong and none of them raise an error:
        /// the delimiter is a pipe rather than the usual comma, each entry is url
        /// encoded, and when a defined type is configured the entries are defined
        /// value ids rather than the guids nearly every other field type stores.
        /// </remarks>
        internal override FieldTypeHints GetFieldHints( Dictionary<string, string> privateConfigurationValues )
        {
            var definedType = DefinedTypeCache.Get( privateConfigurationValues.GetValueOrNull( "definedtype" ).AsInteger() );
            var contentRuleNote = GetContentRuleNote( privateConfigurationValues );

            if ( definedType != null )
            {
                return new FieldTypeHints
                {
                    IsCompleteList = false,
                    ValueFormat = $"One or more ids of DefinedValues from the '{definedType.Name}' defined type, separated by pipes rather than commas, as in 12|15|19. These are ids, not guids and not idKeys. Each entry is url encoded when read back, so a value containing a pipe or a percent sign must be percent encoded.{contentRuleNote}",
                    Instructions = $"To find the correct values look them up using the Defined Type IdKey of {definedType.IdKey} and take the id of each one you want."
                };
            }

            return new FieldTypeHints
            {
                IsCompleteList = false,
                ValueFormat = "One or more text entries separated by pipes rather than commas, as in first|second|third. Each entry is url encoded, so an entry that itself contains a pipe or a percent sign must be percent encoded." + contentRuleNote
            };
        }

        /// <summary>
        /// Describes what the allowhtml and allowlava options let a value contain,
        /// matching <see cref="GetValidationRules(Dictionary{string, string})"/>.
        /// </summary>
        /// <param name="privateConfigurationValues">The private configuration values of the field.</param>
        /// <returns>A sentence with a leading space, or <c>null</c> when neither option is set.</returns>
        internal static string GetContentRuleNote( Dictionary<string, string> privateConfigurationValues )
        {
            var allowsHtml = privateConfigurationValues.GetValueOrDefault( ALLOW_HTML, string.Empty ).AsBoolean();
            var allowsLava = privateConfigurationValues.GetValueOrDefault( ALLOW_LAVA, string.Empty ).AsBoolean();

            if ( !allowsHtml && !allowsLava )
            {
                return null;
            }

            var notes = new List<string>();

            if ( allowsLava )
            {
                notes.Add( "Lava in this value is resolved when the value is used, so it is stored as written rather than as its result" );
            }

            if ( allowsHtml )
            {
                notes.Add( "basic HTML is accepted, though script tags, javascript: URLs and event handler attributes are rejected on save" );
            }

            return $" On this field {notes.JoinStrings( ", " )}.";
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
            var configKeys = base.ConfigurationKeys();
            configKeys.Add( "valueprompt" );
            configKeys.Add( "definedtype" );
            configKeys.Add( "customvalues" );
            configKeys.Add( ALLOW_HTML );
            configKeys.Add( ALLOW_LAVA );
            return configKeys;
        }

        /// <summary>
        /// Creates the HTML controls required to configure this type of field
        /// </summary>
        /// <returns></returns>
        public override List<Control> ConfigurationControls()
        {
            var controls = base.ConfigurationControls();

            var tbValuePrompt = new RockTextBox();
            controls.Add( tbValuePrompt );
            tbValuePrompt.AutoPostBack = true;
            tbValuePrompt.TextChanged += OnQualifierUpdated;
            tbValuePrompt.Label = "Label Prompt";
            tbValuePrompt.Help = "The text to display as a prompt in the label textbox.";

            var ddl = new RockDropDownList();
            controls.Add( ddl );
            ddl.AutoPostBack = true;
            ddl.SelectedIndexChanged += OnQualifierUpdated;
            ddl.DataTextField = "Name";
            ddl.DataValueField = "Id";
            ddl.DataSource = new Rock.Model.DefinedTypeService( RockApp.Current.CreateRockContext() ).Queryable().OrderBy( d => d.Order ).ToList();
            ddl.DataBind();
            ddl.Items.Insert( 0, new ListItem( string.Empty, string.Empty ) );
            ddl.Label = "Defined Type";
            ddl.Help = "Optional Defined Type to select values from, otherwise values will be free-form text fields.";

            var tbCustomValues = new RockTextBox();
            controls.Add( tbCustomValues );
            tbCustomValues.TextMode = TextBoxMode.MultiLine;
            tbCustomValues.Rows = 3;
            tbCustomValues.AutoPostBack = true;
            tbCustomValues.TextChanged += OnQualifierUpdated;
            tbCustomValues.Label = "Custom Values";
            tbCustomValues.Help = "Optional list of options to use for the values.  Format is either 'value1,value2,value3,...', or 'value1^text1,value2^text2,value3^text3,...'.";

            var cbAllowHtml = new RockCheckBox
            {
                // turn on AutoPostBack so that it'll create the Editor control based on AllowHtml
                AutoPostBack = true,
                Label = "Allow HTML",
                Help = "Allow HTML content in values."
            };
            controls.Add( cbAllowHtml );

            var cbAllowLava = new RockCheckBox
            {
                AutoPostBack = true,
                Label = "Allow Lava",
                Help = "Controls whether server should allow Lava syntax in this field or not. This can often be a security risk so use with caution.",
            };
            cbAllowLava.CheckedChanged += OnQualifierUpdated;
            controls.Add( cbAllowLava );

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
            configurationValues.Add( "valueprompt", new ConfigurationValue( "Label Prompt", "The text to display as a prompt in the label textbox.", "" ) );
            configurationValues.Add( "definedtype", new ConfigurationValue( "Defined Type", "Optional Defined Type to select values from, otherwise values will be free-form text fields", "" ) );
            configurationValues.Add( "customvalues", new ConfigurationValue( "Custom Values", "Optional list of options to use for the values.  Format is either 'value1,value2,value3,...', or 'value1^text1,value2^text2,value3^text3,...'.", "" ) );
            configurationValues.Add( ALLOW_HTML, new ConfigurationValue( "Allow HTML", "Allow HTML content in values", "" ) );
            configurationValues.Add( ALLOW_LAVA, new ConfigurationValue( "Allow Lava", "Controls whether server should allow Lava syntax in this field or not.", "" ) );

            if ( controls != null )
            {
                if ( controls.Count > 0 && controls[0] != null && controls[0] is RockTextBox )
                {
                    configurationValues["valueprompt"].Value = ( ( RockTextBox ) controls[0] ).Text;
                }
                if ( controls.Count > 1 && controls[1] != null && controls[1] is RockDropDownList )
                {
                    configurationValues["definedtype"].Value = ( ( RockDropDownList ) controls[1] ).SelectedValue;
                }
                if ( controls.Count > 2 && controls[2] != null && controls[2] is RockTextBox )
                {
                    configurationValues["customvalues"].Value = ( ( RockTextBox ) controls[2] ).Text;
                }
                if ( controls.Count > 3 && controls[3] != null && controls[3] is RockCheckBox )
                {
                    configurationValues[ALLOW_HTML].Value = ( ( RockCheckBox ) controls[3] ).Checked.ToTrueFalse();
                }

                if ( controls.Count > 4 && controls[4] != null && controls[4] is RockCheckBox cbAllowLava )
                {
                    configurationValues[ALLOW_LAVA].Value = cbAllowLava.Checked.ToTrueFalse();
                }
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
            if ( controls != null && configurationValues != null )
            {
                if ( controls.Count > 0 && controls[0] != null && controls[0] is RockTextBox && configurationValues.ContainsKey( "valueprompt" ) )
                {
                    ( ( RockTextBox ) controls[0] ).Text = configurationValues["valueprompt"].Value;
                }
                if ( controls.Count > 1 && controls[1] != null && controls[1] is RockDropDownList && configurationValues.ContainsKey( "definedtype" ) )
                {
                    ( ( RockDropDownList ) controls[1] ).SelectedValue = configurationValues["definedtype"].Value;
                }
                if ( controls.Count > 2 && controls[2] != null && controls[2] is RockTextBox && configurationValues.ContainsKey( "customvalues" ) )
                {
                    ( ( RockTextBox ) controls[2] ).Text = configurationValues["customvalues"].Value;
                }
                if ( controls.Count > 3 && controls[3] != null && controls[3] is RockCheckBox && configurationValues.ContainsKey( ALLOW_HTML ) )
                {
                    ( ( RockCheckBox ) controls[3] ).Checked = configurationValues[ALLOW_HTML].Value.AsBoolean();
                }

                if ( controls.Count > 4 && controls[4] != null && controls[4] is RockCheckBox cbAllowLava && configurationValues.ContainsKey( ALLOW_LAVA ) )
                {
                    cbAllowLava.Checked = configurationValues[ALLOW_LAVA].Value.AsBoolean();
                }
            }
        }

        /// <summary>
        /// Returns the field's current value(s)
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="value">Information about the value</param>
        /// <param name="configurationValues"></param>
        /// <param name="condensed">Flag indicating if the value should be condensed (i.e. for use in a grid column)</param>
        /// <returns></returns>
        public override string FormatValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed )
        {
            return GetTextValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) );
        }

        /// <summary>
        /// Edits the control.
        /// </summary>
        /// <param name="id">The identifier.</param>
        /// <returns></returns>
        public virtual ValueList EditControl( string id )
        {
            return new ValueList { ID = id };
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
            var control = EditControl( id );

            if ( configurationValues != null )
            {
                if ( configurationValues.ContainsKey( "valueprompt" ) )
                {
                    control.ValuePrompt = configurationValues["valueprompt"].Value;
                }
                if ( configurationValues.ContainsKey( "definedtype" ) )
                {
                    int definedTypeId = 0;
                    if ( Int32.TryParse( configurationValues["definedtype"].Value, out definedTypeId ) )
                    {
                        control.DefinedTypeId = definedTypeId;
                    }
                }

                if ( configurationValues.ContainsKey( "customvalues" ) )
                {
                    control.CustomValues = Helper.GetConfiguredValues( configurationValues, "customvalues" );
                }

                if ( control is ValueList && configurationValues.ContainsKey( ALLOW_HTML ) )
                {
                    ( control as ValueList ).AllowHtmlValue = configurationValues[ALLOW_HTML].Value.AsBoolean();
                }
            }

            return control;
        }

        /// <summary>
        /// Reads new values entered by the user for the field
        /// </summary>
        /// <param name="control">Parent control that controls were added to in the CreateEditControl() method</param>
        /// <param name="configurationValues"></param>
        /// <returns></returns>
        public override string GetEditValue( Control control, Dictionary<string, ConfigurationValue> configurationValues )
        {
            var picker = control as ValueList;
            if ( picker != null )
            {
                return picker.Value;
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
            var picker = control as ValueList;
            if ( picker != null )
            {
                picker.Value = value;
            }
        }

        /// <summary>
        /// Creates the control needed to filter (query) values using this field type.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The identifier.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public override System.Web.UI.Control FilterControl( System.Collections.Generic.Dictionary<string, ConfigurationValue> configurationValues, string id, bool required, FilterMode filterMode )
        {
            // This field type does not support filtering
            return null;
        }

#endif
        #endregion
    }
}