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
using System.Text.RegularExpressions;
#if NETFRAMEWORK
using System.Web.UI;
#endif

using Rock.Attribute;
using Rock.Communication;
using Rock.Model;
using Rock.Reporting;
using Rock.Web.UI.Controls;

namespace Rock.Field.Types
{
    /// <summary>
    /// Field used to save and display an email address
    /// </summary>
    [Serializable]
    [FieldTypeUsage( FieldTypeUsage.Advanced )]
    [RockPlatformSupport( Utility.RockPlatform.WebForms, Utility.RockPlatform.Obsidian )]
    [IconSvg( @"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 16 16""><path d=""M13.25,2.75H2.75A1.75,1.75,0,0,0,1,4.5v7a1.75,1.75,0,0,0,1.75,1.75h10.5A1.75,1.75,0,0,0,15,11.5v-7A1.75,1.75,0,0,0,13.25,2.75ZM2.75,4.06h10.5a.44.44,0,0,1,.44.44v.61L9.13,8.88a1.8,1.8,0,0,1-2.26,0L2.31,5.11V4.5A.44.44,0,0,1,2.75,4.06Zm10.5,7.88H2.75a.44.44,0,0,1-.44-.44V6.82L6,9.92a3.14,3.14,0,0,0,2,.7,3.07,3.07,0,0,0,2-.71l3.72-3.09V11.5A.44.44,0,0,1,13.25,11.94Z""/></svg>" )]
    [Rock.SystemGuid.FieldTypeGuid( Rock.SystemGuid.FieldType.EMAIL )]
    public class EmailFieldType : FieldType
    {

        #region Formatting

        /// <inheritdoc/>
        public override string GetTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            if ( string.IsNullOrWhiteSpace( privateValue ) )
            {
                return string.Empty;
            }
            return privateValue;
        }

        /// <inheritdoc/>
        public override string GetHtmlValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return HtmlFormat( GetTextValue( privateValue, null ) );
        }

        /// <summary>
        /// HTMLs the format.
        /// </summary>
        /// <param name="formattedValue">The formatted value.</param>
        /// <returns></returns>
        private string HtmlFormat( string formattedValue )
        {
            if ( string.IsNullOrWhiteSpace( formattedValue ) )
            {
                return string.Empty;
            }
            else
            {
                /*
                    10/16/2026 - MSE

                    The stored value can come from public forms (such as
                    Registration Entry and Workflow Entry) that do not check
                    its format. It is always encoded, and only a single valid
                    address becomes a mailto link. A valid address can still
                    contain a single quote, so the encode is still needed.

                    Reason: Stored values were rendered as raw HTML.
                */
                var encodedValue = formattedValue.EncodeHtml();

                if ( EmailAddressFieldValidator.IsValid( formattedValue ) )
                {
                    return string.Format( "<a href='mailto:{0}'>{0}</a>", encodedValue );
                }

                return encodedValue;
            }
        }

        /// <inheritdoc/>
        public override string FormatValueAsHtml( string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed = false )
        {
            return GetHtmlValue( privateValue, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public override string FormatValueAsHtml( int? entityTypeId, int? entityId, string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed = false )
        {
            return HtmlFormat( FormatValue( entityTypeId, entityId, privateValue, privateConfigurationValues, condensed ) );
        }

        /// <inheritdoc/>
        public override string FormatValue( string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed )
        {
            return GetTextValue( privateValue, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public override object SortValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            // use the plain email address as the sort value
            return privateValue;
        }

        #endregion

        #region Edit Control

        /// <summary>
        /// Tests the value to ensure that it is a valid value.  If not, message will indicate why
        /// </summary>
        /// <param name="value"></param>
        /// <param name="required"></param>
        /// <param name="message"></param>
        /// <returns></returns>
        public override bool IsValid( string value, bool required, out string message )
        {
            if ( !string.IsNullOrWhiteSpace( value ) )
            {
                var result = EmailAddressFieldValidator.Validate( value, allowMultipleAddresses: false, allowLava: false );

                if ( result == EmailFieldValidationResultSpecifier.Valid )
                {
                    message = "The email address provided is valid.";
                    return true;
                }
            }

            return base.IsValid( value, required, out message );
        }

        #endregion

        #region Filter Control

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
                ValueFormat = "A single email address on its own, with no display name and no mailto prefix, as in person@example.com. Several addresses are not valid here. It is shown as a mailto link only when it is a single valid address; anything else is displayed as plain text."
            };
        }

        #endregion

        #region WebForms
#if NETFRAMEWORK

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
            return new EmailBox { ID = id };
        }

        /// <summary>
        /// Gets the filter value control with the specified FilterMode
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The identifier.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public override Control FilterValueControl( Dictionary<string, ConfigurationValue> configurationValues, string id, bool required, FilterMode filterMode )
        {
            var control = new RockTextBox { ID = id };
            control.ID = string.Format( "{0}_ctlCompareValue", id );
            control.AddCssClass( "js-filter-control" );
            return control;
        }

#endif
        #endregion

    }
}
