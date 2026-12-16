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
using System.Web.UI;
using System.Web.UI.HtmlControls;
using System.Web.UI.WebControls;

using Rock.Attribute;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Reporting;
using Rock.Security;
using Rock.Web.UI.Controls;

namespace Rock.Field
{
    /// <summary>
    /// Abstract class that all custom field types should inherit from
    /// </summary>
    [Serializable]
    public abstract class FieldType : IFieldType
    {
        /// <summary>
        /// The condensed truncate length
        /// </summary>
        public static readonly int CondensedTruncateLength = 100;

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="Field"/> class.
        /// </summary>
        public FieldType()
        {
        }

        #endregion

        #region Configuration

        /// <summary>
        /// Returns a list of the configuration keys
        /// </summary>
        /// <returns></returns>
        public virtual List<string> ConfigurationKeys()
        {
            return new List<string>();
        }

        /// <inheritdoc/>
        public virtual Dictionary<string, string> GetPublicConfigurationValues( Dictionary<string, string> privateConfigurationValues, ConfigurationValueUsage usage, string value )
        {
            // Create a new dictionary to protect against the passed dictionary
            // being changed after we are called.
            return new Dictionary<string, string>( privateConfigurationValues );
        }

        /// <inheritdoc/>
        public virtual Dictionary<string, string> GetPrivateConfigurationValues( Dictionary<string, string> publicConfigurationValues )
        {
            // Create a new dictionary to protect against the passed dictionary
            // being changed after we are called.
            return new Dictionary<string, string>( publicConfigurationValues );
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Creates the HTML controls required to configure this type of field
        /// </summary>
        /// <returns></returns>
        public virtual List<Control> ConfigurationControls()
        {
            return new List<Control>();
        }

        /// <summary>
        /// Gets the configuration value.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <returns></returns>
        public virtual Dictionary<string, ConfigurationValue> ConfigurationValues( List<Control> controls )
        {
            return new Dictionary<string, ConfigurationValue>();
        }

        /// <summary>
        /// Sets the configuration value.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <param name="configurationValues">The configuration values.</param>
        public virtual void SetConfigurationValues( List<Control> controls, Dictionary<string, ConfigurationValue> configurationValues )
        {
        }
#endif

        /// <inheritdoc/>
        public virtual Dictionary<string, string> GetPublicEditConfigurationProperties( Dictionary<string, string> privateConfigurationValues )
        {
            return new Dictionary<string, string>();
        }

        #endregion

        #region Formatting

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the align value that should be used when displaying value
        /// </summary>
        public virtual HorizontalAlign AlignValue
        {
            get { return HorizontalAlign.Left; }
        }
#endif

        /// <remarks>
        ///     <inheritdoc/>
        ///     <para>Subclasses should not call the base implementation unless they have a specific reason to.</para>
        /// </remarks>
        /// <inheritdoc/>
        public virtual string GetTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return privateValue;
        }

        /// <remarks>
        ///     <inheritdoc/>
        ///     <para>Subclasses should not call the base implementation unless they have a specific reason to.</para>
        /// </remarks>
        /// <inheritdoc/>
        public virtual string GetHtmlValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return GetTextValue( privateValue, privateConfigurationValues )?.EncodeHtml();
        }

        /// <remarks>
        ///     <inheritdoc/>
        ///     <para>Subclasses should not call the base implementation unless they have a specific reason to.</para>
        /// </remarks>
        /// <inheritdoc/>
        public virtual string GetCondensedTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return GetTextValue( privateValue, privateConfigurationValues )?.Truncate( CondensedTruncateLength );
        }

        /// <remarks>
        ///     <inheritdoc/>
        ///     <para>Subclasses should not call the base implementation unless they have a specific reason to.</para>
        /// </remarks>
        /// <inheritdoc/>
        public virtual string GetCondensedHtmlValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return GetHtmlValue( privateValue, privateConfigurationValues );
        }

        /// <inheritdoc/>
        [RockInternal( "21.0", true )]
        public virtual string FormatValue( string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed )
        {
            /*
                12/8/26 - CLAUDE

                Over a hundred field types overrode FormatValue only to call
                GetTextValue or GetCondensedTextValue. The base now does that
                itself so those overrides could be removed. For a field type
                that does not override GetTextValue or GetCondensedTextValue
                this returns exactly what the old base did: the raw value,
                truncated when condensed.

                Some plugin field types call the base method with null
                configuration values, so null is treated as empty.

                Reason: Remove duplicate FormatValue overrides.
            */
#if NETFRAMEWORK
            if ( TryFormatWithLegacyOverride( privateValue, privateConfigurationValues, condensed, out var legacyValue ) )
            {
                return legacyValue;
            }
#endif

            privateConfigurationValues = privateConfigurationValues ?? new Dictionary<string, string>();

            return condensed
                ? GetCondensedTextValue( privateValue, privateConfigurationValues )
                : GetTextValue( privateValue, privateConfigurationValues );
        }

        /// <inheritdoc/>
        [RockInternal( "21.0", true )]
        public virtual string FormatValue( int? entityTypeId, int? entityId, string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed )
        {
            return FormatValue( privateValue, privateConfigurationValues, condensed );
        }

        /// <inheritdoc/>
        [RockInternal( "21.0", true )]
        public virtual string FormatValueAsHtml( string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed = false )
        {
            return FormatValue( privateValue, privateConfigurationValues, condensed );
        }

        /// <inheritdoc/>
        [RockInternal( "21.0", true )]
        public virtual string FormatValueAsHtml( int? entityTypeId, int? entityId, string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed = false )
        {
            return FormatValue( entityTypeId, entityId, privateValue, privateConfigurationValues, condensed );
        }

        /// <summary>
        /// Returns the value using the most appropriate datatype
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        public virtual object ValueAsFieldType( string value, Dictionary<string, ConfigurationValue> configurationValues )
        {
            // by default, get the field type's value
            return value;
        }

        /// <inheritdoc/>
        public virtual object SortValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
#if NETFRAMEWORK
            if ( TrySortWithLegacyOverride( privateValue, privateConfigurationValues, out var legacySortValue ) )
            {
                return legacySortValue;
            }
#endif

            // by default, get the formatted condensed value that would be displayed to the user
            return FormatValue( privateValue, privateConfigurationValues, true );
        }

#if NETFRAMEWORK
        /*
            12/8/26 - CLAUDE

            The Control parameter on these methods was never used by any core
            field type, and System.Web.UI.Control does not exist on .NET Core.
            Each one now forwards to the overload without a Control.

            Legacy plugin field types can only override these Control
            versions, while core callers now use the overloads without a
            Control. So the base FormatValue and SortValue without a Control
            call the plugin's legacy override when the field type has one,
            which keeps those plugins' output in every core display, Lava,
            history and sort path. A thread-static marker records which field
            type is inside its legacy override, so an override that calls the
            base Control method (which forwards back here) gets the default
            behavior instead of looping. Core field types skip all of this
            after one cached type check.

            Reason: .NET Core conversion without breaking legacy plugin field types.
        */

        /// <summary>
        /// Caches, per field type, whether it overrides the legacy
        /// FormatValue( Control, ... ) method. Static and thread-safe since
        /// field types are singletons; keyed by type so it never holds
        /// per-instance state.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> _overridesLegacyFormatValue = new System.Collections.Concurrent.ConcurrentDictionary<Type, bool>();

        /// <summary>
        /// Caches, per field type, whether it overrides the legacy
        /// SortValue( Control, ... ) method.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> _overridesLegacySortValue = new System.Collections.Concurrent.ConcurrentDictionary<Type, bool>();

        /// <summary>
        /// The field type whose legacy FormatValue( Control, ... ) override
        /// is running on this thread, if any.
        /// </summary>
        [ThreadStatic]
        private static Type _legacyFormatValueType;

        /// <summary>
        /// The field type whose legacy SortValue( Control, ... ) override is
        /// running on this thread, if any.
        /// </summary>
        [ThreadStatic]
        private static Type _legacySortValueType;

        /// <summary>
        /// Returns the field's current value(s)
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="value">Information about the value</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="condensed">Flag indicating if the value should be condensed (i.e. for use in a grid column)</param>
        /// <returns></returns>
        [Obsolete( "Use GetTextValue / GetCondensedTextValue, or GetHtmlValue / GetCondensedHtmlValue, depending on whether the caller needs text or HTML." )]
        [RockObsolete( "21.0" )]
        public virtual string FormatValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed )
        {
            // A legacy override reaches this only by calling the base method,
            // so mark it as running to keep the forward below from calling it again.
            var previousType = _legacyFormatValueType;
            _legacyFormatValueType = GetType();

            try
            {
                return FormatValue( value, ToPrivateConfigurationValues( configurationValues ), condensed );
            }
            finally
            {
                _legacyFormatValueType = previousType;
            }
        }

        /// <summary>
        /// Formats the value.
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="entityTypeId">The entity type identifier.</param>
        /// <param name="entityId">The entity identifier.</param>
        /// <param name="value">The value.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="condensed">if set to <c>true</c> [condensed].</param>
        /// <returns></returns>
        [Obsolete( "Use GetTextValue / GetCondensedTextValue, or GetHtmlValue / GetCondensedHtmlValue, depending on whether the caller needs text or HTML." )]
        [RockObsolete( "21.0" )]
        public virtual string FormatValue( Control parentControl, int? entityTypeId, int? entityId, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed )
        {
            return FormatValue( entityTypeId, entityId, value, ToPrivateConfigurationValues( configurationValues ), condensed );
        }

        /// <summary>
        /// Formats the value as HTML.
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="value">The value.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="condensed">if set to <c>true</c> [condensed].</param>
        /// <returns></returns>
        [Obsolete( "Use GetHtmlValue / GetCondensedHtmlValue instead." )]
        [RockObsolete( "21.0" )]
        public virtual string FormatValueAsHtml( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed = false )
        {
            return FormatValueAsHtml( value, ToPrivateConfigurationValues( configurationValues ), condensed );
        }

        /// <summary>
        /// Formats the value as HTML.
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="entityTypeId">The entity type identifier.</param>
        /// <param name="entityId">The entity identifier.</param>
        /// <param name="value">The value.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="condensed">if set to <c>true</c> [condensed].</param>
        /// <returns></returns>
        [Obsolete( "Use GetHtmlValue / GetCondensedHtmlValue instead." )]
        [RockObsolete( "21.0" )]
        public virtual string FormatValueAsHtml( Control parentControl, int? entityTypeId, int? entityId, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed = false )
        {
            return FormatValueAsHtml( entityTypeId, entityId, value, ToPrivateConfigurationValues( configurationValues ), condensed );
        }

        /// <summary>
        /// Returns the value using the most appropriate datatype
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="value">The value.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        [Obsolete( "Use ValueAsFieldType( string, Dictionary<string, ConfigurationValue> ) instead." )]
        [RockObsolete( "21.0" )]
        public virtual object ValueAsFieldType( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues )
        {
            return ValueAsFieldType( value, configurationValues );
        }

        /// <summary>
        /// Returns the value that should be used for sorting, using the most appropriate datatype
        /// </summary>
        /// <param name="parentControl">The parent control.</param>
        /// <param name="value">The value.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        [Obsolete( "Use SortValue( string, Dictionary<string, string> ) instead." )]
        [RockObsolete( "21.0" )]
        public virtual object SortValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues )
        {
            // A legacy override reaches this only by calling the base method,
            // so mark it as running to keep the forward below from calling it again.
            var previousType = _legacySortValueType;
            _legacySortValueType = GetType();

            try
            {
                return SortValue( value, ToPrivateConfigurationValues( configurationValues ) );
            }
            finally
            {
                _legacySortValueType = previousType;
            }
        }

        /// <summary>
        /// Formats the value with the field type's legacy
        /// FormatValue( Control, ... ) override when it has one and is not
        /// already running it on this thread.
        /// </summary>
        /// <param name="privateValue">The private (database) value.</param>
        /// <param name="privateConfigurationValues">The private (database) configuration values.</param>
        /// <param name="condensed">If set to <c>true</c> the value is condensed.</param>
        /// <param name="formattedValue">The value returned by the legacy override.</param>
        /// <returns><c>true</c> if the legacy override formatted the value; otherwise <c>false</c>.</returns>
        private bool TryFormatWithLegacyOverride( string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed, out string formattedValue )
        {
            formattedValue = null;

            var fieldType = GetType();
            if ( _legacyFormatValueType == fieldType || !OverridesLegacyMethod( _overridesLegacyFormatValue, nameof( FormatValue ), typeof( bool ) ) )
            {
                return false;
            }

            var previousType = _legacyFormatValueType;
            _legacyFormatValueType = fieldType;

            try
            {
#pragma warning disable CS0618 // Type or member is obsolete
                formattedValue = FormatValue( null, privateValue, ToLegacyConfigurationValues( privateConfigurationValues ), condensed );
#pragma warning restore CS0618 // Type or member is obsolete
                return true;
            }
            finally
            {
                _legacyFormatValueType = previousType;
            }
        }

        /// <summary>
        /// Gets the sort value from the field type's legacy
        /// SortValue( Control, ... ) override when it has one and is not
        /// already running it on this thread.
        /// </summary>
        /// <param name="privateValue">The private (database) value.</param>
        /// <param name="privateConfigurationValues">The private (database) configuration values.</param>
        /// <param name="sortValue">The value returned by the legacy override.</param>
        /// <returns><c>true</c> if the legacy override returned the sort value; otherwise <c>false</c>.</returns>
        private bool TrySortWithLegacyOverride( string privateValue, Dictionary<string, string> privateConfigurationValues, out object sortValue )
        {
            sortValue = null;

            var fieldType = GetType();
            if ( _legacySortValueType == fieldType || !OverridesLegacyMethod( _overridesLegacySortValue, nameof( SortValue ) ) )
            {
                return false;
            }

            var previousType = _legacySortValueType;
            _legacySortValueType = fieldType;

            try
            {
#pragma warning disable CS0618 // Type or member is obsolete
                sortValue = SortValue( null, privateValue, ToLegacyConfigurationValues( privateConfigurationValues ) );
#pragma warning restore CS0618 // Type or member is obsolete
                return true;
            }
            finally
            {
                _legacySortValueType = previousType;
            }
        }

        /// <summary>
        /// Determines whether this field type overrides a legacy method that
        /// takes ( Control, string, Dictionary&lt;string, ConfigurationValue&gt; )
        /// plus any extra parameters. Only legacy plugin field types do.
        /// </summary>
        /// <param name="cache">The cache of results for this method.</param>
        /// <param name="methodName">The name of the legacy method.</param>
        /// <param name="extraParameterTypes">The types of any parameters after the configuration values.</param>
        /// <returns><c>true</c> if the legacy method is overridden; otherwise <c>false</c>.</returns>
        private bool OverridesLegacyMethod( System.Collections.Concurrent.ConcurrentDictionary<Type, bool> cache, string methodName, params Type[] extraParameterTypes )
        {
            return cache.GetOrAdd( GetType(), type =>
            {
                var parameterTypes = new List<Type> { typeof( Control ), typeof( string ), typeof( Dictionary<string, ConfigurationValue> ) };
                parameterTypes.AddRange( extraParameterTypes );

                var method = type.GetMethod( methodName, parameterTypes.ToArray() );

                return method != null && method.DeclaringType != typeof( FieldType );
            } );
        }

        /// <summary>
        /// Converts private configuration values to the legacy configuration
        /// values that the Control methods take. Core callers never passed
        /// <c>null</c> to those methods, so <c>null</c> becomes an empty set.
        /// </summary>
        /// <param name="privateConfigurationValues">The private configuration values, which may be <c>null</c>.</param>
        /// <returns>The legacy configuration values.</returns>
        private static Dictionary<string, ConfigurationValue> ToLegacyConfigurationValues( Dictionary<string, string> privateConfigurationValues )
        {
            return privateConfigurationValues?.ToDictionary( cv => cv.Key, cv => new ConfigurationValue( cv.Value ) )
                ?? new Dictionary<string, ConfigurationValue>();
        }

        /// <summary>
        /// Converts legacy configuration values to private configuration values.
        /// </summary>
        /// <param name="configurationValues">The legacy configuration values, which may be <c>null</c>.</param>
        /// <returns>The private configuration values, or <c>null</c> if <paramref name="configurationValues"/> was <c>null</c>.</returns>
        private static Dictionary<string, string> ToPrivateConfigurationValues( Dictionary<string, ConfigurationValue> configurationValues )
        {
            return configurationValues?.ToDictionary( cv => cv.Key, cv => cv.Value.Value );
        }
#endif

        /// <summary>
        /// Setting to determine whether the value from this control is sensitive.  This is used for determining
        /// whether or not the value of this attribute is logged when changed.
        /// </summary>
        /// <returns>
        ///   <c>false</c> By default, any field is not sensitive.
        /// </returns>
        public virtual bool IsSensitive()
        {
            return false;
        }
        #endregion

        #region Edit Control

        /// <summary>
        /// Gets a value indicating whether this field has a control to configure the default value
        /// </summary>
        /// <value>
        /// <c>true</c> if this instance has default control; otherwise, <c>false</c>.
        /// </value>
        public virtual bool HasDefaultControl => true;

        /// <inheritdoc/>
        public virtual string GetPublicValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return privateValue;
        }

        /// <inheritdoc/>
        public virtual string GetPublicEditValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return GetPublicValue( privateValue, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public virtual string GetPrivateEditValue( string publicValue, Dictionary<string, string> privateConfigurationValues )
        {
            return publicValue;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Creates the control(s) necessary for prompting user for a new value
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The id.</param>
        /// <returns>
        /// The control
        /// </returns>
        public virtual Control EditControl( Dictionary<string, ConfigurationValue> configurationValues, string id )
        {
            return new Rock.Web.UI.Controls.RockTextBox { ID = id };
        }

        /// <summary>
        /// Reads new values entered by the user for the field
        /// </summary>
        /// <param name="control">Parent control that controls were added to in the CreateEditControl() method</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        public virtual string GetEditValue( Control control, Dictionary<string, ConfigurationValue> configurationValues )
        {
            if ( control != null && control is TextBox )
            {
                return ( ( TextBox ) control ).Text;
            }

            return null;
        }

        /// <summary>
        /// Sets the value.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="value">The value.</param>
        public virtual void SetEditValue( Control control, Dictionary<string, ConfigurationValue> configurationValues, string value )
        {
            if ( control != null && control is TextBox )
            {
                ( ( TextBox ) control ).Text = value;
            }
        }

        /// <summary>
        /// Determines whether this FieldType supports doing PostBack for the editControl
        /// </summary>
        /// <param name="editControl">The edit control.</param>
        /// <returns>
        ///   <c>true</c> if [has change handler] [the specified control]; otherwise, <c>false</c>.
        /// </returns>
        public virtual bool HasChangeHandler( Control editControl )
        {
            return editControl is TextBox || editControl is ListControl || editControl is CheckBox || editControl is IRockChangeHandlerControl;
        }

        /// <summary>
        /// Specifies an action to perform when the EditControl's Value is changed. See also <seealso cref="HasChangeHandler(Control)" />
        /// </summary>
        /// <param name="editControl">The edit control.</param>
        /// <param name="action">The action.</param>
        public virtual void AddChangeHandler( Control editControl, Action action )
        {
            if ( editControl is TextBox textBox )
            {
                textBox.AutoPostBack = true;
                textBox.AddCssClass( "js-prevent-double-postback" );
                textBox.TextChanged += ( object sender, EventArgs e ) =>
                {
                    action.Invoke();
                };
            }
            else if ( editControl is ListControl listControl )
            {
                listControl.AutoPostBack = true;
                listControl.AddCssClass( "js-prevent-double-postback" );
                listControl.SelectedIndexChanged += ( object sender, EventArgs e ) =>
                {
                    action.Invoke();
                };
            }
            else if ( editControl is ItemPicker itemPicker )
            {
                itemPicker.SelectItem += ( object sender, EventArgs e ) =>
                {
                    action.Invoke();
                };
            }
            else if ( editControl is CheckBox checkBox )
            {
                checkBox.AutoPostBack = true;
                checkBox.AddCssClass( "js-prevent-double-postback" );
                checkBox.CheckedChanged += ( object sender, EventArgs e ) =>
                {
                    action.Invoke();
                };
            }
            else if ( editControl is IRockChangeHandlerControl rockChangeHandlerControl )
            {
                rockChangeHandlerControl.ValueChanged += ( object sender, EventArgs e ) =>
                {
                    action.Invoke();
                };
            }
        }
#endif

        /// <summary>
        /// Tests the value to ensure that it is a valid value.  If not, message will indicate why
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <param name="message">The message.</param>
        /// <returns>
        ///   <c>true</c> if the specified value is valid; otherwise, <c>false</c>.
        /// </returns>
        public virtual bool IsValid( string value, bool required, out string message )
        {
            if ( required && string.IsNullOrWhiteSpace( value ) )
            {
                message = "value is required.";
                return false;
            }

            message = string.Empty;
            return true;
        }

        /// <inheritdoc/>
        public virtual StringValidationRule GetValidationRules( Dictionary<string, string> privateConfigurationValues )
        {
            return StringValueValidator.GetEffectiveRules( StringValidationProfile.PlainText );
        }

        /// <summary>
        /// Gets the copy value.
        /// </summary>
        /// <param name="originalValue">The original value.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns></returns>
        public virtual string GetCopyValue( string originalValue, RockContext rockContext )
        {
            return originalValue;
        }
        #endregion

        #region Filter Control

        /// <inheritdoc/>
        public virtual ComparisonValue GetPublicFilterValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            var values = privateValue.FromJsonOrNull<List<string>>();

            if ( values == null || values.Count == 0 )
            {
                return new ComparisonValue
                {
                    Value = string.Empty
                };
            }
            else if ( values.Count == 1 )
            {
                return new ComparisonValue
                {
                    Value = GetPublicEditValue( values[0], privateConfigurationValues )
                };
            }
            else
            {
                return new ComparisonValue
                {
                    ComparisonType = values[0].ConvertToEnumOrNull<ComparisonType>(),
                    Value = GetPublicEditValue( values[1], privateConfigurationValues )
                };
            }
        }

        /// <inheritdoc/>
        public virtual string GetPrivateFilterValue( ComparisonValue publicValue, Dictionary<string, string> privateConfigurationValues )
        {
            var values = new List<string>();

            if ( publicValue.ComparisonType.HasValue )
            {
                values.Add( publicValue.ComparisonType.ConvertToInt().ToString() );
            }

            values.Add( publicValue.Value != null ? GetPrivateEditValue( publicValue.Value, privateConfigurationValues ) : string.Empty );

            return values.ToJson();
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Creates the control needed to filter (query) values using this field type.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The identifier.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public virtual Control FilterControl( Dictionary<string, ConfigurationValue> configurationValues, string id, bool required, FilterMode filterMode )
        {
            HtmlGenericControl row = new HtmlGenericControl( "div" );
            row.ID = id;
            row.AddCssClass( "row" );
            row.AddCssClass( "form-row" );
            row.AddCssClass( "field-criteria" );

            var compareControl = FilterCompareControl( configurationValues, id, required, filterMode );
            var valueControl = FilterValueControl( configurationValues, id, required, filterMode );

            string col1Class = string.Empty;
            string col2Class = "col-md-12";

            if ( compareControl != null )
            {
                HtmlGenericControl col1 = new HtmlGenericControl( "div" );
                col1.ID = string.Format( "{0}_col1", id );
                row.Controls.Add( col1 );
                if ( !compareControl.Visible )
                {
                    col1Class = string.Empty;
                    col2Class = "col-xs-12 col-md-12";
                }
                else if ( compareControl is Label )
                {
                    col1Class = "col-xs-12 col-md-2";
                    col2Class = "col-xs-12 col-md-10";
                }
                else
                {
                    col1Class = "col-xs-12 col-md-4";
                    col2Class = "col-xs-12 col-md-8";
                }

                col1.AddCssClass( col1Class );
                col1.Controls.Add( compareControl );
            }

            HtmlGenericControl col2 = new HtmlGenericControl( "div" );
            col2.ID = string.Format( "{0}_col2", id );
            row.Controls.Add( col2 );
            col2.AddCssClass( col2Class );
            if ( valueControl != null )
            {
                col2.Controls.Add( valueControl );
            }

            return row;
        }

        /// <summary>
        /// Creates the control needed to filter (query) values using this field type using a FilterMode of AdvancedFilter
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The identifier.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <returns></returns>
        public virtual Control FilterControl( Dictionary<string, ConfigurationValue> configurationValues, string id, bool required )
        {
            return FilterControl( configurationValues, id, required, FilterMode.AdvancedFilter );
        }
#endif

        /// <summary>
        /// Determines whether this filter has a filter control
        /// </summary>
        /// <returns></returns>
        public virtual bool HasFilterControl()
        {
            return true;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the filter compare control with the specified FilterMode
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The identifier.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public virtual Control FilterCompareControl( Dictionary<string, ConfigurationValue> configurationValues, string id, bool required, FilterMode filterMode )
        {
            RockDropDownList ddlCompare = ComparisonHelper.ComparisonControl( FilterComparisonType, required );

            if ( filterMode == FilterMode.SimpleFilter && (
                FilterComparisonType == ComparisonHelper.BinaryFilterComparisonTypes ||
                FilterComparisonType == ComparisonHelper.StringFilterComparisonTypes ||
                FilterComparisonType == ComparisonHelper.ContainsFilterComparisonTypes ) )
            {
                // hide the compare control for SimpleFilter mode if it is a string, list, or binary comparison type
                ddlCompare.Visible = false;
            }

            ddlCompare.ID = string.Format( "{0}_ddlCompare", id );
            ddlCompare.AddCssClass( "js-filter-compare" );
            return ddlCompare;
        }
#endif

        /// <summary>
        /// Returns the ComparisonType options that the field supports
        /// </summary>
        /// <value>
        /// The type of the filter comparison.
        /// </value>
        public virtual ComparisonType FilterComparisonType
        {
            get { return ComparisonHelper.BinaryFilterComparisonTypes; }
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the filter value control with the specified FilterMode
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="id">The identifier.</param>
        /// <param name="required">if set to <c>true</c> [required].</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public virtual Control FilterValueControl( Dictionary<string, ConfigurationValue> configurationValues, string id, bool required, FilterMode filterMode )
        {
            id = $"{id ?? string.Empty}_ctlCompareValue";

            var control = EditControl( configurationValues, id );
            if ( control is WebControl )
            {
                ( ( WebControl ) control ).AddCssClass( "js-filter-control" );
            }

            return control;
        }

        /// <summary>
        /// Gets the filter value.
        /// </summary>
        /// <param name="filterControl">The filter control.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public virtual List<string> GetFilterValues( Control filterControl, Dictionary<string, ConfigurationValue> configurationValues, FilterMode filterMode )
        {
            var values = new List<string>();

            if ( filterControl != null )
            {
                try
                {
                    string compare = GetFilterCompareValue( filterControl.Controls[0].Controls[0], filterMode );
                    if ( compare != null )
                    {
                        values.Add( compare );
                    }

                    ComparisonType? comparisonType = compare.ConvertToEnumOrNull<ComparisonType>();
                    if ( comparisonType.HasValue && ( ComparisonType.IsBlank | ComparisonType.IsNotBlank ).HasFlag( comparisonType.Value ) )
                    {
                        // if using IsBlank or IsNotBlank, we don't care about the value, so don't try to grab it from the UI
                        values.Add( string.Empty );
                    }
                    else
                    {
                        string value = GetFilterValueValue( filterControl.Controls[1].Controls[0], configurationValues );
                        if ( value != null )
                        {
                            values.Add( value );
                        }
                    }

                }
                catch
                {
                    // intentionally ignore error
                }
            }

            return values;
        }

        /// <summary>
        /// Gets the filter compare value (int or string version of <seealso cref="ComparisonType"/> as a string)
        /// </summary>
        /// <param name="control">The control that has the comparison options (or null if this fieldtype doesn't have one).</param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public virtual string GetFilterCompareValue( Control control, FilterMode filterMode )
        {
            var ddlCompare = control as RockDropDownList;
            if ( ddlCompare != null )
            {
                bool filterValueControlVisible = true;
                var filterField = control.FirstParentControlOfType<FilterField>();
                if ( filterField != null && filterField.HideFilterCriteria )
                {
                    filterValueControlVisible = false;
                }

                // if the CompareControl is hidden, but the ValueControl is visible, pick the appropriate ComparisonType
                if ( !ddlCompare.Visible && filterValueControlVisible )
                {
                    if ( filterMode == FilterMode.SimpleFilter )
                    {
                        // in FilterMode.SimpleFilter...
                        if ( FilterComparisonType == ComparisonHelper.BinaryFilterComparisonTypes )
                        {
                            // ...if the compare only support EqualTo/NotEqual to, return EqualTo
                            return ComparisonType.EqualTo.ConvertToInt().ToString();
                        }

                        if ( FilterComparisonType == ComparisonHelper.StringFilterComparisonTypes ||
                            FilterComparisonType == ComparisonHelper.ContainsFilterComparisonTypes )
                        {
                            // ... if the compare is the string or list type comparison, return Contains
                            return ComparisonType.Contains.ConvertToInt().ToString();
                        }
                    }
                }

                return ddlCompare.SelectedValue;
            }

            return string.Empty;
        }
#endif

        /// <summary>
        /// Gets the equal to compare value (types that don't support an equalto comparison (i.e. singleselect) should return null
        /// </summary>
        /// <returns></returns>
        public virtual string GetEqualToCompareValue()
        {
            return ComparisonType.EqualTo.ConvertToInt().ToString();
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the filter value value.
        /// </summary>
        /// <param name="control">The filter value control.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        public virtual string GetFilterValueValue( Control control, Dictionary<string, ConfigurationValue> configurationValues )
        {
            return GetEditValue( control, configurationValues );
        }

        /// <summary>
        /// Sets the filter value.
        /// </summary>
        /// <param name="filterControl">The filter control.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="filterValues">The filter values.</param>
        public virtual void SetFilterValues( Control filterControl, Dictionary<string, ConfigurationValue> configurationValues, List<string> filterValues )
        {
            if ( filterControl != null &&
                filterControl.Controls != null &&
                filterControl.Controls.Count != 0 &&
                filterControl.Controls[0].Controls != null &&
                filterControl.Controls[0].Controls.Count != 0 &&
                filterValues != null )
            {
                try
                {
                    SetFilterCompareValue( filterControl.Controls[0].Controls[0], filterValues.Count > 0 ? filterValues[0] : string.Empty );

                    if ( filterControl.Controls.Count > 1 &&
                        filterControl.Controls[1].Controls != null &&
                        filterControl.Controls[1].Controls.Count != 0 &&
                        filterValues != null )
                    {
                        string value = filterValues.Count > 1 ? filterValues[1] : filterValues.Count > 0 ? filterValues[0] : string.Empty;
                        SetFilterValueValue( filterControl.Controls[1].Controls[0], configurationValues, value );
                    }
                }
                catch
                {
                    // intentionally ignore error
                }
            }
        }

        /// <summary>
        /// Sets the filter compare value.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="value">The value.</param>
        public virtual void SetFilterCompareValue( Control control, string value )
        {
            var ddlCompare = control as RockDropDownList;
            if ( ddlCompare != null )
            {
                ddlCompare.SetValue( value );
            }
        }

        /// <summary>
        /// Sets the filter value value.
        /// </summary>
        /// <param name="control">The control.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="value">The value.</param>
        public virtual void SetFilterValueValue( Control control, Dictionary<string, ConfigurationValue> configurationValues, string value )
        {
            SetEditValue( control, configurationValues, value );
        }
#endif

        /// <summary>
        /// Formats the filter values.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="filterValues">The filter values.</param>
        /// <returns></returns>
        public virtual string FormatFilterValues( Dictionary<string, ConfigurationValue> configurationValues, List<string> filterValues )
        {
            if ( filterValues != null && filterValues.Any() )
            {
                if ( filterValues.Count == 1 )
                {
                    // If just one value, then it is likely just a value
                    string filterValue = FormatFilterValueValue( configurationValues, filterValues[0] );
                    if ( !string.IsNullOrWhiteSpace( filterValue ) )
                    {
                        return "Is " + filterValue;
                    }
                }
                else if ( filterValues.Count >= 2 )
                {
                    // If two more values, then it is a comparison and a value
                    string comparisonValue = filterValues[0];
                    if ( comparisonValue != "0" )
                    {
                        ComparisonType comparisonType = comparisonValue.ConvertToEnum<ComparisonType>( ComparisonType.StartsWith );
                        if ( comparisonType == ComparisonType.IsBlank || comparisonType == ComparisonType.IsNotBlank )
                        {
                            return comparisonType.ConvertToString();
                        }
                        else
                        {
                            var filterValueValue = FormatFilterValueValue( configurationValues, filterValues[1] );
                            if ( string.IsNullOrEmpty( filterValueValue ) )
                            {
                                if ( this.FilterComparisonType.HasFlag( ComparisonType.IsBlank ) && comparisonType == ComparisonType.EqualTo || comparisonType == ComparisonType.NotEqualTo )
                                {
                                    // if IsBlank is one of the allowed FilterComparisonTypes, and if EqualTo or NotEqualTo specified with blank value, this will get converted is IsBlank/IsNotBlank
                                    // so we can render this as "Equal To ''" or '"Not Equal To ''"
                                    return string.Format( "{0} {1}", comparisonType.ConvertToString(), filterValueValue );
                                }

                                // if there is no value specified, just return String.Empty
                                return string.Empty;
                            }
                            else
                            {
                                return string.Format( "{0} {1}", comparisonType.ConvertToString(), filterValueValue );
                            }
                        }
                    }
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Formats the filter value value.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="value">The value.</param>
        /// <returns></returns>
        public virtual string FormatFilterValueValue( Dictionary<string, ConfigurationValue> configurationValues, string value )
        {
            string formattedValue = FormatValue( value, configurationValues?.ToDictionary( cv => cv.Key, cv => cv.Value.Value ), true );
            return AddQuotes( formattedValue );
        }

        /// <summary>
        /// Adds quotes to a value if it is not empty or whitespace.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>A value surrounded with quotes</returns>
        public string AddQuotes( string value )
        {
            if ( value.IsNotNullOrWhiteSpace() )
            {
                return string.Format( "'{0}'", value );
            }

            return string.Empty;
        }

        /// <summary>
        /// Gets the filter format script.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="title">The title.</param>
        /// <returns></returns>
        /// <remarks>
        /// This script must set a javascript variable named 'result' to a friendly string indicating value of filter controls
        /// a '$selectedContent' should be used to limit script to currently selected filter fields
        /// </remarks>
        public virtual string GetFilterFormatScript( Dictionary<string, ConfigurationValue> configurationValues, string title )
        {
            string titleJs = System.Web.HttpUtility.JavaScriptStringEncode( title );
            return string.Format( "return Rock.reporting.formatFilterDefault('{0}', $selectedContent);", titleJs );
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
        public virtual Expression PropertyFilterExpression( Dictionary<string, ConfigurationValue> configurationValues, List<string> filterValues, Expression parameterExpression, string propertyName, Type propertyType )
        {
            return Rock.Utility.ExpressionHelper.PropertyFilterExpression( filterValues, parameterExpression, propertyName, propertyType );
        }

        /// <summary>
        /// Converts the type of the value to property.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="propertyType">Type of the property.</param>
        /// <param name="isNullableType">if set to <c>true</c> [is nullable type].</param>
        /// <returns></returns>
        public virtual object ConvertValueToPropertyType( string value, Type propertyType, bool isNullableType )
        {
            return Rock.Utility.ExpressionHelper.ConvertValueToPropertyType( value, propertyType, isNullableType );
        }

        /// <summary>
        /// Gets a filter expression to be used as part of a AttributeValue Query or EntityAttributeQueryExpression
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="filterValues">The filter values: FieldName, <see cref="ComparisonType">Comparison Type</see>, (optional) Comparison Value(s)</param>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <returns></returns>
        public virtual Expression AttributeFilterExpression( Dictionary<string, ConfigurationValue> configurationValues, List<string> filterValues, ParameterExpression parameterExpression )
        {
            // If filterValues.Count >= 2, then filterValues[0] is ComparisonType, and filterValues[1] is a CompareToValue. Otherwise, filterValues[0] is a CompareToValue (for example, a SingleSelect attribute)
            if ( filterValues.Count >= 2 )
            {
                ComparisonType? comparisonType = filterValues[0].ConvertToEnumOrNull<ComparisonType>();
                if ( comparisonType.HasValue )
                {
                    string compareToValue = filterValues[1];
                    MemberExpression propertyExpression = Expression.Property( parameterExpression, this.AttributeValueFieldName );

                    if ( !string.IsNullOrWhiteSpace( compareToValue ) )
                    {
                        // both a comparison type and value are specified, so we can process normally
                        return ComparisonHelper.ComparisonExpression( comparisonType.Value, propertyExpression, AttributeConstantExpression( compareToValue ) );
                    }
                    else
                    {
                        // No comparison value was specified, so we can filter if the Comparison Type using no value still makes sense
                        if ( ( ComparisonType.IsBlank | ComparisonType.IsNotBlank ).HasFlag( comparisonType ) )
                        {
                            // Just checking if IsBlank or IsNotBlank, so let ComparisonExpression do its thing
                            return ComparisonHelper.ComparisonExpression( comparisonType.Value, propertyExpression, AttributeConstantExpression( string.Empty ) );
                        }
                        else if ( this.FilterComparisonType.HasFlag( ComparisonType.IsBlank ) )
                        {
                            // if this Filter supports IsBlank/IsNotBlank, we can convert this to IsBlank/IsNotBlank if no value was specified
                            if ( comparisonType == ComparisonType.EqualTo )
                            {
                                // an EqualTo  was specified, but no value was specified, so convert it to a IsBlank
                                return ComparisonHelper.ComparisonExpression( ComparisonType.IsBlank, propertyExpression, AttributeConstantExpression( string.Empty ) );
                            }
                            else if ( comparisonType == ComparisonType.NotEqualTo )
                            {
                                // a NotEqualTo was specified, but no value was specified, so convert it to a IsNotBlank
                                return ComparisonHelper.ComparisonExpression( ComparisonType.IsNotBlank, propertyExpression, AttributeConstantExpression( string.Empty ) );
                            }
                        }
                    }
                }
                else
                {
                    // No comparison type specified, so return NoAttributeFilterExpression ( which means don't filter )
                    return new NoAttributeFilterExpression();
                }
            }

            // return NoAttributeFilterExpression ( which means don't filter ) if there isn't enough information to make a Comparison Expression
            return new NoAttributeFilterExpression();
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the Attribute Query Expression to be used with an Entity Query
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="qry">The qry.</param>
        /// <param name="filterControl">The filter control.</param>
        /// <param name="attribute">The attribute.</param>
        /// <param name="serviceInstance"></param>
        /// <param name="filterMode">The filter mode.</param>
        /// <returns></returns>
        public virtual IQueryable<T> ApplyAttributeQueryFilter<T>( IQueryable<T> qry, Control filterControl, Rock.Web.Cache.AttributeCache attribute, IService serviceInstance, FilterMode filterMode ) where T : Rock.Data.Entity<T>, new()
        {
            if ( filterControl == null )
            {
                return qry;
            }

            var filterValues = GetFilterValues( filterControl, attribute.QualifierValues, filterMode );
            var entityFields = EntityHelper.GetEntityFields( typeof( T ) );
            var entityField = entityFields.Where( a => a.FieldKind == FieldKind.Attribute && a.AttributeGuid == attribute.Guid ).FirstOrDefault();

            if ( entityField == null )
            {
                entityField = EntityHelper.GetEntityFieldForAttribute( attribute, false );
            }

            var parameterExpression = serviceInstance.ParameterExpression;
            var attributeExpression = Rock.Utility.ExpressionHelper.GetAttributeExpression( serviceInstance, parameterExpression, entityField, filterValues );
            qry = qry.Where( parameterExpression, attributeExpression );

            return qry;
        }
#endif

        /// <summary>
        /// Determines whether the filter is an 'Equal To' comparison and the filtered value is equal to the specified value.
        /// </summary>
        /// <param name="filterValues">The filter values.</param>
        /// <param name="value">The value.</param>
        /// <returns>
        ///   <c>true</c> if [is equal to value] [the specified filter values]; otherwise, <c>false</c>.
        /// </returns>
        public virtual bool IsEqualToValue( List<string> filterValues, string value )
        {
            if ( filterValues == null || filterValues.Count != 2 )
            {
                return false;
            }

            ComparisonType? filterComparisonType = filterValues[0].ConvertToEnumOrNull<ComparisonType>();
            ComparisonType? equalToCompareValue = GetEqualToCompareValue().ConvertToEnumOrNull<ComparisonType>();

            if ( filterComparisonType != equalToCompareValue )
            {
                return false;
            }

            return filterValues[1] == value;
        }

        /// <summary>
        /// Determines whether the filter's comparison type and filter compare value(s) evaluates to true for the specified value
        /// </summary>
        /// <param name="filterValues">The filter values.</param>
        /// <param name="value">The value.</param>
        /// <returns>
        ///   <c>true</c> if [is compared to value] [the specified filter values]; otherwise, <c>false</c>.
        /// </returns>
        public virtual bool IsComparedToValue( List<string> filterValues, string value )
        {
            return IsEqualToValue( filterValues, value );
        }

        /// <summary>
        /// Gets the name of the attribute value field that should be bound to (Value, ValueAsDateTime, ValueAsBoolean, or ValueAsNumeric)
        /// </summary>
        /// <value>
        /// The name of the attribute value field.
        /// </value>
        public virtual string AttributeValueFieldName
        {
            get
            {
                return "Value";
            }
        }

        /// <summary>
        /// Attributes the constant expression.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns></returns>
        public virtual ConstantExpression AttributeConstantExpression( string value )
        {
            return Expression.Constant( value, this.AttributeValueFieldType );
        }

        /// <summary>
        /// Gets the type of the attribute value field.
        /// </summary>
        /// <value>
        /// The type of the attribute value field.
        /// </value>
        public virtual Type AttributeValueFieldType
        {
            get
            {
                return typeof( string );
            }
        }

        #endregion

        #region Persistence

        /// <inheritdoc/>
        public virtual bool IsPersistedValueSupported( Dictionary<string, string> privateConfigurationValues )
        {
            return true;
        }

        /// <inheritdoc/>
        public virtual bool IsPersistedValueVolatile( Dictionary<string, string> privateConfigurationValues )
        {
            // Rock native field types by default are not volatile, third
            // party field types are volatile by default.
            if ( GetType().Assembly == typeof( FieldType ).Assembly )
            {
                return false;
            }
            else
            {
                return true;
            }
        }

        /// <inheritdoc/>
        public virtual string GetPersistedValuePlaceholder( Dictionary<string, string> privateConfigurationValues )
        {
            return Rock.Constants.DisplayStrings.PersistedValuesAreNotSupported;
        }

        /// <inheritdoc/>
        public virtual bool IsPersistedValueInvalidated( Dictionary<string, string> oldPrivateConfigurationValues, Dictionary<string, string> newPrivateConfigurationValues )
        {
            return false;
        }

        /// <inheritdoc/>
        public virtual PersistedValues GetPersistedValues( string privateValue, Dictionary<string, string> privateConfigurationValues, IDictionary<string, object> cache )
        {
            return new PersistedValues
            {
                TextValue = GetTextValue( privateValue, privateConfigurationValues ),
                HtmlValue = GetHtmlValue( privateValue, privateConfigurationValues ),
                CondensedTextValue = GetCondensedTextValue( privateValue, privateConfigurationValues ),
                CondensedHtmlValue = GetCondensedHtmlValue( privateValue, privateConfigurationValues )
            };
        }

        /// <summary>
        /// Gets all the persisted values for the private database value. This
        /// can be called by subclasses that have simple text representations
        /// of the raw value. This will call GetTextValue once and use that
        /// value to populate all 4 individual persisted values.
        /// </summary>
        /// <param name="privateValue">The raw value.</param>
        /// <param name="privateConfigurationValues">The private configuration values.</param>
        /// <returns>An instance of <see cref="PersistedValues"/> that contains all the values to be persisted.</returns>
        protected PersistedValues GetSimpleTextPersistedValues( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            if ( string.IsNullOrWhiteSpace( privateValue ) )
            {
                return new PersistedValues
                {
                    TextValue = string.Empty,
                    CondensedTextValue = string.Empty,
                    HtmlValue = string.Empty,
                    CondensedHtmlValue = string.Empty
                };
            }

            var textValue = GetTextValue( privateValue, privateConfigurationValues );
            var condensedTextValue = textValue.Truncate( CondensedTruncateLength );

            return new PersistedValues
            {
                TextValue = textValue,
                CondensedTextValue = condensedTextValue,
                HtmlValue = textValue?.EncodeHtml(),
                CondensedHtmlValue = condensedTextValue?.EncodeHtml(),
            };
        }

        #endregion

        #region Event Handlers

        /// <summary>
        /// Called when [qualifier updated].
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        public void OnQualifierUpdated( object sender, EventArgs e )
        {
            if ( QualifierUpdated != null )
            {
                QualifierUpdated( sender, e );
            }
        }

        /// <summary>
        /// Occurs when [qualifier updated].
        /// </summary>
        public event EventHandler QualifierUpdated;

        #endregion

        #region Utility Methods

        /// <summary>
        /// Utility method to convert a string of delimited unique identifiers
        /// into their integer identifier equivalents.
        /// </summary>
        /// <param name="guidValues">The string that contains the delimited unique identifiers.</param>
        /// <param name="converter">The function to handle the conversion, <c>null</c> return values are removed.</param>
        /// <returns>A delimited string of integer identifiers.</returns>
        internal static string ConvertDelimitedGuidsToIds( string guidValues, Func<Guid, int?> converter )
        {
            return guidValues
                .SplitDelimitedValues()
                .AsGuidList()
                .Select( v => converter( v ) )
                .Where( v => v.HasValue )
                .Select( v => v.Value.ToString() )
                .JoinStrings( "," );
        }

        /// <summary>
        /// Utility method to convert a string of delimited integer identifiers
        /// into their unique identifier equivalents.
        /// </summary>
        /// <param name="idValues">The string that contains the delimited integer identifiers.</param>
        /// <param name="converter">The function to handle the conversion, <c>null</c> return values are removed.</param>
        /// <returns>A delimited string of unique identifiers.</returns>
        internal static string ConvertDelimitedIdsToGuids( string idValues, Func<int, Guid?> converter )
        {
            return idValues
                .SplitDelimitedValues()
                .AsIntegerList()
                .Select( v => converter( v ) )
                .Where( v => v.HasValue )
                .Select( v => v.Value.ToString() )
                .JoinStrings( "," );
        }

        #endregion

        #region Value Hinting

        /// <summary>
        /// Provides hints about the field type values based on the
        /// configuration values. This is intended to provide consumers with
        /// information on how to best utilize the field type's raw value and
        /// in some cases what values are available.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Every concrete field type should override this, so that a consumer never
        /// has to work out whether a missing hint means the value needs no
        /// explanation or that nobody got to it yet. Where the stored form really is
        /// what the name says, the hint is short and says the one thing that is still
        /// worth stating, such as an integer having to fit Int32 or a url needing its
        /// scheme.
        /// </para>
        /// <para>
        /// The hints that earn their length are the ones describing a stored form a
        /// caller could not infer: a delimiter that is not a comma, an enum written as
        /// a number, an id where every neighbour stores a guid, a JSON shape, or a
        /// value that differs from the one the editor sends. The test is whether a
        /// reasonable caller could write a wrong value that saves without complaint,
        /// which is how nearly all of these fail.
        /// </para>
        /// <para>
        /// A <c>null</c> return remains valid, and is the right answer when a hint
        /// cannot be built for a particular configuration, such as a defined type that
        /// no longer resolves.
        /// </para>
        /// <para>
        /// Whatever it returns must be cheap. Hints are produced for every attribute
        /// in a list, so a query here is paid once per attribute described. Read from
        /// configuration, a cache or an enum, and describe where other values live
        /// rather than fetching them.
        /// </para>
        /// <para>
        /// Describe the value and nothing else. A field type has no knowledge of what
        /// is calling it, so it cannot know what tools or endpoints a consumer has,
        /// and a hint that assumes any is wrong for every other consumer.
        /// </para>
        /// </remarks>
        /// <param name="privateConfigurationValues">The private configuration values that describe the field type settings.</param>
        /// <returns>An instance of <see cref="FieldTypeHints"/>, or <c>null</c> when no hint can be built for this configuration.</returns>
        internal virtual FieldTypeHints GetFieldHints( Dictionary<string, string> privateConfigurationValues )
        {
            return null;
        }

        #endregion
    }
}