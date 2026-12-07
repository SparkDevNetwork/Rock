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
#if NETFRAMEWORK
using System.Web.UI;
#endif

using Rock.Attribute;
using Rock.Model;
using Rock.Reporting;

namespace Rock.Field.Types
{
    /// <summary>
    /// Audio Url field type
    /// Stored as URL
    /// </summary>
    [FieldTypeUsage( FieldTypeUsage.System )]
    [RockPlatformSupport( Utility.RockPlatform.WebForms, Utility.RockPlatform.Obsidian )]
    [Rock.SystemGuid.FieldTypeGuid( Rock.SystemGuid.FieldType.AUDIO_URL )]
    public class AudioUrlFieldType : FieldType
    {
        #region Formatting

        /// <inheritdoc />
        public override string GetTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return privateValue;
        }

        /// <inheritdoc />
        public override string GetHtmlValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            string videoUrl = privateValue;
            if ( !string.IsNullOrEmpty( videoUrl ) )
            {
                /*
                    10/16/2026 - MSE

                    The stored value can come from public forms that do not
                    check its format. Only an http or https (or relative) URL
                    is placed in the player's src, and it is encoded so a quote
                    can't end the attribute. Anything else is shown as plain
                    encoded text with no player.

                    Reason: Stored values were rendered as raw HTML.
                */
                var safeUrl = SocialMediaAccountFieldType.GetSafeUrl( videoUrl );

                if ( safeUrl.IsNullOrWhiteSpace() )
                {
                    return videoUrl.EncodeHtml();
                }

                string htmlFormat = @"
<audio
    src='{0}'
    class='img img-responsive js-media-audio' 
    controls
>
</audio>
                    
<script>
    Rock.controls.mediaPlayer.initialize();
</script>
";
                var html = string.Format( htmlFormat, safeUrl.EncodeHtml() );
                return html;
            }

            // value was null
            return string.Empty;
        }

        /// <inheritdoc />
        public override string GetCondensedHtmlValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            if ( privateValue.IsNullOrWhiteSpace() )
            {
                return string.Empty;
            }

            var encodedText = privateValue.Truncate( CondensedTruncateLength ).EncodeHtml();

            /*
                10/16/2026 - MSE

                Only an http or https (or relative) URL becomes a link, so a
                value with the javascript scheme can't be clicked in a grid.

                Reason: Any URL scheme was allowed in the href.
            */
            var safeUrl = SocialMediaAccountFieldType.GetSafeUrl( privateValue );

            if ( safeUrl == null )
            {
                return encodedText;
            }

            return $"<a href=\"{safeUrl.EncodeXml( true )}\">{encodedText}</a>";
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
                ValueFormat = "A url pointing at an audio file, stored as supplied. It is a link rather than the audio itself, and nothing checks what the url returns, so a url that is not audio saves cleanly and then fails to play. Only an http, https or relative url is given a player; any other scheme is stored but displayed as plain text."
            };
        }

        #endregion

        #region WebForms
#if NETFRAMEWORK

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
            // For compatability reasons, condensed value is the plain URL text encoded for HTML.
            return !condensed
                ? GetHtmlValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) )
                : GetTextValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) )?.EncodeHtml();
        }

        /// <inheritdoc/>
        public override string FormatFilterValueValue( Dictionary<string, ConfigurationValue> configurationValues, string value )
        {
            // Filter descriptions are plain text, so use the text value instead of the encoded value from FormatValue.
            return AddQuotes( GetCondensedTextValue( value, configurationValues.ToDictionary( cv => cv.Key, cv => cv.Value.Value ) ) );
        }

#endif
        #endregion
    }
}
