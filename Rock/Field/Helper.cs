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

using Rock.Data;
using Rock.Field.Types;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Field
{
    /// <summary>
    /// Helper class for use with <see cref="IFieldType"/> classes
    /// </summary>
    public class Helper
    {
        /// <summary>
        /// Instantiates an instance of a specific field type based on the assembly and class name of the field type
        /// </summary>
        /// <param name="assembly">Assembly Name (i.e. Rock)</param>
        /// <param name="typeName">Class Name (i.e. Rock.Field.Types.Text)</param>
        /// <returns></returns>
        public static IFieldType InstantiateFieldType( string assembly, string typeName )
        {
            string thetype = string.Format( "{0}, {1}", typeName, assembly );
            Type type = Type.GetType( thetype );

            if ( type != null )
                return ( IFieldType ) Activator.CreateInstance( type );
            else
                return ( IFieldType ) Activator.CreateInstance( typeof( Rock.Field.Types.TextFieldType ) );
        }

        /// <summary>
        /// Gets the configured values.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        public static Dictionary<string, string> GetConfiguredValues( Dictionary<string, string> configurationValues )
        {
            return GetConfiguredValues( configurationValues, "values" );
        }

        /// <summary>
        /// Gets the configured values.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        public static Dictionary<string, string> GetConfiguredValues( Dictionary<string, ConfigurationValue> configurationValues )
        {
            return GetConfiguredValues( configurationValues, "values" );
        }

        /// <summary>
        /// Gets the configured values.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="propertyName">Name of the property.</param>
        /// <returns></returns>
        public static Dictionary<string, string> GetConfiguredValues( Dictionary<string, ConfigurationValue> configurationValues, string propertyName )
        {
            return GetConfiguredValues( configurationValues.ToDictionary( k => k.Key, k => k.Value.Value ), propertyName );
        }

        /// <summary>
        /// Gets the configured values.
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="propertyName">Name of the property.</param>
        /// <returns></returns>
        public static Dictionary<string, string> GetConfiguredValues( Dictionary<string, string> configurationValues, string propertyName )
        {
            var items = new Dictionary<string, string>();

            if ( configurationValues.ContainsKey( propertyName ) )
            {
                string listSource = configurationValues[ propertyName ];

                var options = new Lava.CommonMergeFieldsOptions();
                var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( null, null, options );

                // Configuration is not trusted to act on behalf of a person, so
                // Lava in it can't create impersonation tokens.
                using ( PersonTokenScope.RestrictTo( null ) )
                {
                    listSource = listSource.ResolveMergeFields( mergeFields );
                }

                if ( IsSqlListSource( listSource ) )
                {
                    var tableValues = new List<string>();
                    DataTable dataTable = Rock.Data.DbService.GetDataTable( listSource, CommandType.Text, null, null, rollbackTransaction: true );
                    if ( dataTable != null && dataTable.Columns.Contains( "Value" ) && dataTable.Columns.Contains( "Text" ) )
                    {
                        foreach ( DataRow row in dataTable.Rows )
                        {
                            items.TryAdd( row["value"].ToString(), row["text"].ToString() );
                        }
                    }
                }

                else
                {
                    foreach ( string keyvalue in listSource.Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ) )
                    {
                        var keyValueArray = keyvalue.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries );
                        if ( keyValueArray.Length > 0 )
                        {
                            items.TryAdd( keyValueArray[0].Trim(), keyValueArray.Length > 1 ? keyValueArray[1].Trim() : keyValueArray[0].Trim() );
                        }
                    }
                }
            }

            return items;
        }

        #region Field Value Helpers

        /// <summary>
        /// Gets the values from string.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="configurationValues">The configuration values.</param>
        /// <param name="condensed">if set to <c>true</c> [condensed].</param>
        /// <returns></returns>
        public static List<KeyValuePair<string, object>> GetKeyValueListValuesFromString( string value, Dictionary<string, string> configurationValues, bool condensed )
        {
            List<KeyValuePair<string, object>> values = new List<KeyValuePair<string, object>>();

            bool isDefinedType = configurationValues != null && configurationValues.ContainsKey( "definedtype" ) && configurationValues["definedtype"].AsIntegerOrNull().HasValue;

            string[] nameValues = value.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries );

            // url decode array items just in case they were UrlEncoded (in the KeyValueList controls)
            nameValues = nameValues.Select( s => System.Web.HttpUtility.UrlDecode( s ) ).ToArray();

            foreach ( string nameValue in nameValues )
            {
                string[] nameAndValue = nameValue.Split( new char[] { '^' } );
                if ( nameAndValue.Length == 2 )
                {
                    if ( isDefinedType )
                    {
                        var definedValue = DefinedValueCache.Get( nameAndValue[1].AsInteger() );
                        if ( definedValue != null )
                        {
                            values.Add( new KeyValuePair<string, object>( nameAndValue[0], definedValue ) );
                        }
                        else
                        {
                            values.Add( new KeyValuePair<string, object>( nameAndValue[0], nameAndValue[1] ) );
                        }
                    }
                    else
                    {
                        values.Add( new KeyValuePair<string, object>( nameAndValue[0], nameAndValue[1] ) );
                    }
                }
                else
                {
                    values.Add( new KeyValuePair<string, object>( nameAndValue[0], null ) );
                }
            }

            return values;
        }

        /// <summary>
        /// Splits the persisted pipe-delimited value into its four guid slots.
        /// </summary>
        /// <param name="value">The persisted attribute value.</param>
        /// <param name="connectionTypeGuid">The Connection Type guid, if present.</param>
        /// <param name="connectionOpportunityGuid">The Connection Opportunity guid, if present.</param>
        /// <param name="connectionStatusGuid">The Connection Status guid, if present.</param>
        /// <param name="connectionTypeSourceGuid">The Connection Type Source guid, if present.</param>
        public static void ParseConnectionTypeSettingsDelimitedGuids( string value, out Guid? connectionTypeGuid, out Guid? connectionOpportunityGuid, out Guid? connectionStatusGuid, out Guid? connectionTypeSourceGuid )
        {
            var parts = ( value ?? string.Empty ).Split( '|' );
            connectionTypeGuid = parts.Length > 0 ? parts[0].AsGuidOrNull() : null;
            connectionOpportunityGuid = parts.Length > 1 ? parts[1].AsGuidOrNull() : null;
            connectionStatusGuid = parts.Length > 2 ? parts[2].AsGuidOrNull() : null;
            connectionTypeSourceGuid = parts.Length > 3 ? parts[3].AsGuidOrNull() : null;
        }

        /// <summary>
        /// Get a value for this field type from a serialized representation, or return the specified default value.
        /// </summary>
        /// <param name="serialized"></param>
        /// <param name="defaultValue"></param>
        /// <returns></returns>
        public static T GetEnumDeserializedValue<T>( string serialized, T defaultValue )
            where T : struct
        {
            T enumValue;

            var isValid = Enum.TryParse( serialized, out enumValue );

            if ( isValid )
            {
                return enumValue;
            }
            else
            {
                return defaultValue;
            }
        }

        /// <summary>
        /// Adds the defined value to the attribute configuration. This only
        /// updates the configuration if it is required. If the id already is
        /// selected or the configuration already specifies all values to be
        /// shown then no changes are made. This makes the change but does not
        /// save the changes to the database.
        /// </summary>
        /// <param name="attributeId">The attribute identifier.</param>
        /// <param name="definedValueId">The defined value identifier.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns><c>true</c> if SaveChanges() should be called, <c>false</c> otherwise.</returns>
        internal static bool AddDefinedValueToAttributeConfiguration( int attributeId, int definedValueId, RockContext rockContext )
        {
            var qualifier = new AttributeQualifierService( rockContext )
                .Queryable()
                .Where( q => q.AttributeId == attributeId && q.Key == "SelectableDefinedValuesId" )
                .FirstOrDefault();

            if ( qualifier == null || qualifier.Value.IsNullOrWhiteSpace() )
            {
                return false;
            }

            var ids = qualifier.Value.SplitDelimitedValues().AsIntegerList();

            if ( ids.Contains( definedValueId ) )
            {
                return false;
            }

            ids.Add( definedValueId );

            qualifier.Value = string.Join( ",", ids.Select( id => id.ToString() ) );

            return true;
        }

        /// <summary>
        /// Unencrypts and strips any non-numeric characters from value.
        /// </summary>
        /// <param name="encryptedValue">The encrypted value.</param>
        /// <returns></returns>
        internal static string UnencryptAndCleanSocialSecurityNumber( string encryptedValue )
        {
            if ( encryptedValue.IsNotNullOrWhiteSpace() )
            {
                string ssn = Rock.Security.Encryption.DecryptString( encryptedValue );
                if ( !string.IsNullOrEmpty( ssn ) )
                {
                    return ssn.AsNumeric();
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Gets the models from the delimited values.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="stepProgramGuid">The step program unique identifier.</param>
        /// <param name="stepStatusGuid">The step status unique identifier.</param>
        internal static void ParseStepProgramStatusDelimitedGuids( string value, out Guid? stepProgramGuid, out Guid? stepStatusGuid )
        {
            var parts = ( value ?? string.Empty ).Split( '|' );

            if ( parts.Length == 1 )
            {
                // If there is only one guid, assume it is the status
                stepProgramGuid = null;
                stepStatusGuid = parts[0].AsGuidOrNull();
                return;
            }

            stepProgramGuid = parts.Length > 0 ? parts[0].AsGuidOrNull() : null;
            stepStatusGuid = parts.Length > 1 ? parts[1].AsGuidOrNull() : null;
        }

        /// <summary>
        /// Gets the models from the delimited values.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="stepProgramGuid">The step program unique identifier.</param>
        /// <param name="stepTypeGuid">The step type unique identifier.</param>
        internal static void ParseStepProgramStepTypeDelimitedGuids( string value, out Guid? stepProgramGuid, out Guid? stepTypeGuid )
        {
            var parts = ( value ?? string.Empty ).Split( '|' );

            if ( parts.Length == 1 )
            {
                // If there is only one guid, assume it is the type
                stepProgramGuid = null;
                stepTypeGuid = parts[0].AsGuidOrNull();
                return;
            }

            stepProgramGuid = parts.Length > 0 ? parts[0].AsGuidOrNull() : null;
            stepTypeGuid = parts.Length > 1 ? parts[1].AsGuidOrNull() : null;
        }

        /// <summary>
        /// Determines whether the Attribute Configuration for the field has IsPassword = True
        /// </summary>
        /// <param name="configurationValues">The configuration values.</param>
        /// <returns></returns>
        internal static bool IsTextFieldPassword( Dictionary<string, string> configurationValues )
        {
            if ( configurationValues != null && configurationValues.ContainsKey( "ispassword" ) )
            {
                return configurationValues["ispassword"].AsBoolean();
            }

            return false;
        }

        /// <summary>
        /// Gets the template value specified by the block attribute key from
        /// either the pre-defined template or the custom template content.
        /// This should be used when the attribute is configured to use the
        /// BlockTemplate field type.
        /// </summary>
        /// <param name="value">The raw value from the attribute field.</param>
        /// <returns>The content of the selected template.</returns>
        public static string GetBlockTemplateContent( string value )
        {
            var values = value.Split( ['|'], 2 );

            if ( values.Length >= 1 )
            {
                var customTemplateGuid = new Guid( "ffffffff-ffff-ffff-ffff-ffffffffffff" );

                if ( values[0].AsGuid() == customTemplateGuid && values.Length >= 2 )
                {
                    return values[1];
                }
                else
                {
                    return DefinedValueCache.Get( values[0].AsGuid() )?.Description ?? string.Empty;
                }
            }

            return string.Empty;
        }

        #endregion

        /// <summary>
        /// Determines whether an option may be listed for the current person.
        /// </summary>
        /// <remarks>
        /// An option is listed only when the current person has VIEW on it or
        /// it is already the selected value.
        /// </remarks>
        /// <param name="item">The secured record behind the option.</param>
        /// <param name="guid">The unique identifier of the record.</param>
        /// <param name="selectedValue">The currently selected value, which may contain several delimited unique identifiers.</param>
        /// <returns><c>true</c> if the option may be listed; otherwise <c>false</c>.</returns>
        internal static bool IsVisibleInList( ISecured item, Guid guid, string selectedValue )
        {
            var selectedGuids = selectedValue?.Split( new[] { ',', '|', ';' }, StringSplitOptions.RemoveEmptyEntries ).AsGuidList();

            if ( selectedGuids != null && selectedGuids.Contains( guid ) )
            {
                return true;
            }

            return item.IsAuthorized( Authorization.VIEW, RockRequestContextAccessor.Current?.CurrentPerson );
        }

        /// <summary>
        /// Determines whether the person may add or change list sources that
        /// contain SQL or Lava. This is the only rule for that, so a person can
        /// preview exactly what they can save.
        /// </summary>
        /// <param name="person">The person to check, or <c>null</c> if there isn't one.</param>
        /// <returns><c>true</c> if the person is allowed; otherwise <c>false</c>.</returns>
        internal static bool CanEditDynamicListSources( Person person )
        {
            return ErrorDetailsAccess.IsActiveAdministrator( person?.Guid );
        }

        /// <summary>
        /// Determines whether the field type gets its options from a list source
        /// setting, which may contain SQL or Lava.
        /// </summary>
        /// <param name="fieldType">The field type.</param>
        /// <returns><c>true</c> if the field type uses a list source; otherwise <c>false</c>.</returns>
        internal static bool IsListSourceFieldType( IFieldType fieldType )
        {
            // The Key Value List field type inherits from the Value List one.
            return fieldType is SelectSingleFieldType
                || fieldType is SelectMultiFieldType
                || fieldType is ValueListFieldType;
        }

        /// <summary>
        /// Determines whether the configuration key is one that holds a list
        /// source. The Key Value List field type reads both of them, so they are
        /// treated the same for every field type.
        /// </summary>
        /// <param name="key">The configuration key.</param>
        /// <returns><c>true</c> if the key holds a list source; otherwise <c>false</c>.</returns>
        internal static bool IsListSourceKey( string key )
        {
            return string.Equals( key, "values", StringComparison.OrdinalIgnoreCase )
                || string.Equals( key, "customvalues", StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Determines whether the list source contains SQL or Lava, instead of a
        /// plain list of values.
        /// </summary>
        /// <param name="listSource">The list source to check.</param>
        /// <returns><c>true</c> if the list source contains SQL or Lava; otherwise <c>false</c>.</returns>
        internal static bool IsDynamicListSource( string listSource )
        {
            if ( listSource.IsNullOrWhiteSpace() )
            {
                return false;
            }

            if ( IsSqlListSource( listSource ) )
            {
                return true;
            }

            // Checking for Lava is slow compared to everything else, so only do
            // it when there is a Lava tag or a Lava comment to find.
            var mayContainLava = listSource.IndexOf( '{' ) >= 0
                || listSource.IndexOf( "/-", StringComparison.Ordinal ) >= 0;

            return mayContainLava && listSource.IsLavaTemplate();
        }

        /// <summary>
        /// Determines whether the list source is run as SQL.
        /// </summary>
        /// <param name="listSource">The list source to check.</param>
        /// <returns><c>true</c> if the list source is run as SQL; otherwise <c>false</c>.</returns>
        private static bool IsSqlListSource( string listSource )
        {
            return listSource.IndexOf( "SELECT", StringComparison.OrdinalIgnoreCase ) >= 0
                && listSource.IndexOf( "FROM", StringComparison.OrdinalIgnoreCase ) >= 0;
        }

        /// <summary>
        /// Returns a copy of the configuration values with list source values
        /// cleared when they cannot be used by the person. Use this on
        /// configuration values provided by the client.
        /// </summary>
        /// <param name="configurationValues">The private configuration values to check.</param>
        /// <param name="person">The person making the request.</param>
        /// <returns>The configuration values that can be used.</returns>
        internal static Dictionary<string, string> RemoveDynamicListSources( Dictionary<string, string> configurationValues, Person person )
        {
            if ( configurationValues == null || CanEditDynamicListSources( person ) )
            {
                return configurationValues;
            }

            configurationValues = new Dictionary<string, string>( configurationValues, configurationValues.Comparer );

            var listSourceKeys = configurationValues.Keys
                .Where( IsListSourceKey )
                .ToList();

            foreach ( var key in listSourceKeys )
            {
                var listSource = configurationValues[key] ?? string.Empty;

                if ( IsDynamicListSource( listSource ) && !IsSavedListSource( listSource ) )
                {
                    configurationValues[key] = string.Empty;
                }
            }

            return configurationValues;
        }

        /// <inheritdoc cref="RemoveDynamicListSources(Dictionary{string, string}, Person)"/>
        internal static Dictionary<string, ConfigurationValue> RemoveDynamicListSources( Dictionary<string, ConfigurationValue> configurationValues, Person person )
        {
            if ( configurationValues == null || CanEditDynamicListSources( person ) )
            {
                return configurationValues;
            }

            var usableValues = RemoveDynamicListSources( configurationValues.ToDictionary( kvp => kvp.Key, kvp => kvp.Value?.Value ), person );

            return configurationValues.ToDictionary(
                kvp => kvp.Key,
                kvp => usableValues[kvp.Key] == kvp.Value?.Value
                    ? kvp.Value
                    : new ConfigurationValue( kvp.Value.Name, kvp.Value.Description, usableValues[kvp.Key] ) );
        }

        /// <summary>
        /// Determines whether the list source matches one that is already saved,
        /// and used, on an attribute.
        /// </summary>
        /// <param name="listSource">The list source to check.</param>
        /// <returns><c>true</c> if the list source is already saved; otherwise <c>false</c>.</returns>
        private static bool IsSavedListSource( string listSource )
        {
            // Match what IsSameListSource ignores, so that the saved text of an
            // attribute is still recognized after a text box has changed it.
            var searchText = listSource.Replace( "\r\n", "\n" ).Trim();

            using ( var rockContext = new RockContext() )
            {
                // The setting is not checked when it is saved on any other field
                // type, so only count the ones where it was.
                return new AttributeQualifierService( rockContext ).Queryable()
                    .Where( q => ( q.Key == "values" || q.Key == "customvalues" ) && q.Value.Replace( "\r\n", "\n" ).Contains( searchText ) )
                    .Select( q => new { q.AttributeId, q.Value } )
                    .ToList()
                    .Where( q => IsSameListSource( q.Value, listSource ) )
                    .Any( q => IsListSourceFieldType( AttributeCache.Get( q.AttributeId )?.FieldType?.Field ) );
            }
        }

        /// <summary>
        /// Determines whether two list sources are the same apart from line
        /// endings and surrounding whitespace, which text boxes may change
        /// without the person editing anything.
        /// </summary>
        /// <param name="listSource">The list source to compare.</param>
        /// <param name="otherListSource">The list source to compare it to.</param>
        /// <returns><c>true</c> if they are the same; otherwise <c>false</c>.</returns>
        internal static bool IsSameListSource( string listSource, string otherListSource )
        {
            return string.Equals(
                listSource?.Replace( "\r\n", "\n" ).Trim(),
                otherListSource?.Replace( "\r\n", "\n" ).Trim(),
                StringComparison.Ordinal );
        }
    }
}