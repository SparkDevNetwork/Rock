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
using System.Linq;

#if NETFRAMEWORK
using System.Web.UI;
using System.Web.UI.WebControls;

#endif
using Rock.Attribute;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Reporting;
using Rock.Security;
using Rock.Utility.HtmlSanitization;
using Rock.Web.UI.Controls;

namespace Rock.Field.Types
{
    /// <summary>
    /// Field used to edit text in Markdown format and rendered as processed Markdown
    /// </summary>
    [FieldTypeUsage( FieldTypeUsage.System )]
    [RockPlatformSupport( Utility.RockPlatform.WebForms, Utility.RockPlatform.Obsidian )]
    [Rock.SystemGuid.FieldTypeGuid( Rock.SystemGuid.FieldType.MARKDOWN )]
    public class MarkdownFieldType : FieldType
    {
        #region Configuration

        private const string NUMBER_OF_ROWS = "numberofrows";
        private const string HTML_VALUE = "htmlvalue";

        /// <summary>
        /// The sanitize options for the HTML made from Markdown: the Simple
        /// preset plus the elements CommonMark writes (headings, lists, tables
        /// and images). Rich is not used because Markdown values can be written
        /// by anonymous visitors (for example on Family Pre-Registration), and
        /// Rich allows form controls, SVG, id, data-* and positional CSS meant
        /// for staff-authored templates.
        /// </summary>
        private static readonly HtmlSanitizeOptions MarkdownSanitizeOptions = new HtmlSanitizeOptions( HtmlSanitizeOptions.Simple )
            .AllowTag( "h1" )
            .AllowTag( "h2" )
            .AllowTag( "h3" )
            .AllowTag( "h4" )
            .AllowTag( "h5" )
            .AllowTag( "h6" )
            .AllowTag( "ul" )
            .AllowTag( "ol" )
            .AllowTag( "li" )
            .AllowTag( "dl" )
            .AllowTag( "dt" )
            .AllowTag( "dd" )
            .AllowTag( "table" )
            .AllowTag( "thead" )
            .AllowTag( "tbody" )
            .AllowTag( "tfoot" )
            .AllowTag( "tr" )
            .AllowTag( "th" )
            .AllowTag( "td" )
            .AllowTag( "caption" )
            .AllowTag( "img" )
            .AllowAttribute( "img", "src" )
            .AllowAttribute( "img", "alt" )
            .AllowAttribute( "img", "width" )
            .AllowAttribute( "img", "height" )
            .AllowAttribute( "td", "colspan" )
            .AllowAttribute( "td", "rowspan" )
            .AllowAttribute( "th", "colspan" )
            .AllowAttribute( "th", "rowspan" )
            .AllowAttribute( "ol", "start" )
            .MakeReadOnly();

        /// <inheritdoc/>
        public override Dictionary<string, string> GetPublicConfigurationValues( Dictionary<string, string> privateConfigurationValues, ConfigurationValueUsage usage, string value )
        {
            // Create a new dictionary to protect against the passed dictionary being changed after we are called.
            var publicConfig = new Dictionary<string, string>( privateConfigurationValues );
            publicConfig.AddOrReplace( HTML_VALUE, GetHtmlValue( value, privateConfigurationValues ) );
            return publicConfig;
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetPrivateConfigurationValues( Dictionary<string, string> publicConfigurationValues )
        {
            // Create a new dictionary to protect against the passed dictionary being changed after we are called.
            var privateConfig = new Dictionary<string, string>( publicConfigurationValues );
            privateConfig.Remove( HTML_VALUE );

            return privateConfig;
        }

        #endregion

        #region Formatting

        /// <inheritdoc/>
        public override string GetPublicValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return GetTextValue( privateValue, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public override string GetPublicEditValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return privateValue;
        }

        /// <inheritdoc/>
        public override string GetTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return privateValue.ConvertMarkdownToHtml()?.StripHtml() ?? string.Empty;
        }

        /// <inheritdoc/>
        public override string GetCondensedTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return privateValue.ConvertMarkdownToHtml()?.Trim().StripHtml().Truncate( CondensedTruncateLength ) ?? string.Empty;
        }

        /// <inheritdoc/>
        public override string GetHtmlValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return privateValue.ConvertMarkdownToHtml()?.SanitizeHtml( MarkdownSanitizeOptions ) ?? string.Empty;
        }

        /// <inheritdoc/>
        public override string GetCondensedHtmlValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            var result = privateValue.ConvertMarkdownToHtml() ?? string.Empty;

            // TrimEnd is added because ConvertMarkdownToHtml add two newlines. Described in: https://github.com/Knagis/CommonMark.NET/issues/107
            result = result.Trim();

            // Remove paragraph tags for condensed values to remove unnecessary whitespace above and below the value.
            if ( result.StartsWith( "<p>" ) && result.EndsWith( "</p>" ) )
            {
                result = result.Substring( 3, result.Length - 7 );
            }

            return result.Truncate( CondensedTruncateLength ).SanitizeHtml( MarkdownSanitizeOptions );
        }

        #endregion

        #region Edit Control

        /// <inheritdoc/>
        public override StringValidationRule GetValidationRules( Dictionary<string, string> privateConfigurationValues )
        {
            // It is valid for Markdown to contain basic HTML tags.
            return StringValueValidator.GetEffectiveRules( StringValidationProfile.LavaAndBasicHtml );
        }

        #endregion

        #region FilterControl

        /// <summary>
        /// Gets the type of the filter comparison.
        /// </summary>
        /// <value>
        /// The type of the filter comparison.
        /// </value>
        public override ComparisonType FilterComparisonType
        {
            get
            {
                return ComparisonHelper.StringFilterComparisonTypes;
            }
        }

        #endregion

        #region Value Hinting

        /// <inheritdoc/>
        internal override FieldTypeHints GetFieldHints( Dictionary<string, string> privateConfigurationValues )
        {
            return new FieldTypeHints
            {
                IsCompleteList = false,
                ValueFormat = "Markdown source, stored exactly as written. It is converted to HTML when displayed, so store the markdown rather than the rendered result. Inline HTML tags and Lava are accepted; script tags, javascript: URLs and event handler attributes are rejected on save. When displayed, the HTML is cleaned to a fixed list of safe tags and attributes, so any other HTML is stored but left out of the display."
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
            var configKeys = base.ConfigurationKeys();
            configKeys.Add( NUMBER_OF_ROWS );
            return configKeys;
        }

        /// <summary>
        /// Creates the HTML controls required to configure this type of field
        /// </summary>
        /// <returns></returns>
        public override List<Control> ConfigurationControls()
        {
            var controls = base.ConfigurationControls();

            // Add number box for selecting the number of rows
            var nb = new NumberBox();
            controls.Add( nb );
            nb.AutoPostBack = true;
            nb.TextChanged += OnQualifierUpdated;
            nb.NumberType = ValidationDataType.Integer;
            nb.Label = "Rows";
            nb.Help = "The number of rows to display (default is 3).";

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
            configurationValues.Add( NUMBER_OF_ROWS, new ConfigurationValue( "Rows", "The number of rows to display (default is 3).", "" ) );

            if ( controls != null )
            {
                if ( controls.Count > 0 && controls[0] != null && controls[0] is NumberBox )
                {
                    configurationValues[NUMBER_OF_ROWS].Value = ( ( NumberBox ) controls[0] ).Text;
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
                if ( controls.Count > 0 && controls[0] != null && controls[0] is NumberBox && configurationValues.ContainsKey( NUMBER_OF_ROWS ) )
                {
                    ( ( NumberBox ) controls[0] ).Text = configurationValues[NUMBER_OF_ROWS].Value;
                }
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
        public override string FormatValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed )
        {
            var result = !condensed
                ? GetHtmlValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) )
                : GetCondensedHtmlValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) );

            return result;
        }

        /// <inheritdoc/>
        public override string FormatFilterValueValue( Dictionary<string, ConfigurationValue> configurationValues, string value )
        {
            // Filter descriptions are plain text, so use the text value instead of the HTML from FormatValue.
            return AddQuotes( GetCondensedTextValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) ) );
        }

        /// <summary>
        /// Creates the control(s) necessary for prompting user for a new value
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The id.</param>
        /// <returns>
        /// The control
        /// </returns>
        public override Control EditControl( Dictionary<string, ConfigurationValue> configurationValues, string id )
        {
            var mdEditor = new MarkdownEditor { ID = id };
            int? rows = 3;
            bool allowHtml = false;

            if ( configurationValues != null )
            {
                if ( configurationValues.ContainsKey( NUMBER_OF_ROWS ) )
                {
                    rows = configurationValues[NUMBER_OF_ROWS].Value.AsIntegerOrNull() ?? 3;
                }
            }

            mdEditor.Rows = rows.HasValue ? rows.Value : 3;
            mdEditor.ValidateRequestMode = allowHtml ? ValidateRequestMode.Disabled : ValidateRequestMode.Enabled;

            return mdEditor;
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
            var tbValue = new RockTextBox();
            tbValue.ID = string.Format( "{0}_ctlCompareValue", id );
            tbValue.AddCssClass( "js-filter-control" );
            return tbValue;
        }

#endif
        #endregion
    }
}
