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

using Rock.Data;
using Rock.Field;
using Rock.Field.Types;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Utilities.CoreAdministrationSkill;

/// <summary>
/// Checks that the value of a job setting points at something that exists.
/// </summary>
internal static class ServiceJobSettingLookupHelper
{
    /*
        12/16/26 - CLAUDE

        Most lookup field types say that any text is valid. A job with a workflow type
        that does not exist was saved, and then it ran, succeeded, and started nothing.

        Only the field types that are known to be plain lookups are checked. The other
        ones are accepted as they are, because some of them have good values that
        refer to nothing. For example, a key value list can hold only text.

        Reason: Refuse a value that points at nothing, and never refuse a good value.
    */

    /// <summary>
    /// The field types whose good values can refer to nothing. A background check can
    /// hold the record key of the provider, an entity type can be the "global" choice,
    /// and an entity can hold a type with no record.
    /// </summary>
    private static readonly HashSet<Type> _uncheckedFieldTypes = new HashSet<Type>
    {
        typeof( BackgroundCheckFieldType ),
        typeof( EntityFieldType ),
        typeof( EntityTypeFieldType )
    };

    /// <summary>
    /// The field types that hold only Guids but are not an
    /// <see cref="IEntityFieldType"/> or a <see cref="SelectFromListFieldType"/>.
    /// </summary>
    private static readonly HashSet<Type> _referenceFieldTypes = new HashSet<Type>
    {
        typeof( AccountsFieldType ),
        typeof( DataViewsFieldType ),
        typeof( GroupLocationTypeFieldType ),
        typeof( PersistedDatasetFieldType ),
        typeof( RegistrationTemplatesFieldType ),
        typeof( SecurityRoleFieldType ),
        typeof( WorkflowTypesFieldType )
    };

    /// <summary>
    /// Determines whether a value points at something that does not exist. A blank
    /// value points at nothing on purpose, so it is never missing.
    /// </summary>
    /// <param name="attribute">The attribute that describes the setting.</param>
    /// <param name="value">The value to check.</param>
    /// <param name="rockContext">The context to read with.</param>
    /// <returns><c>true</c> if the value, or one item of it, does not exist. <c>false</c> if all of it exists or if the field type is not a lookup that can be checked.</returns>
    public static bool IsMissingItem( AttributeCache attribute, string value, RockContext rockContext )
    {
        var field = attribute.FieldType?.Field;

        if ( value.IsNullOrWhiteSpace() || !IsLookup( field ) )
        {
            return false;
        }

        if ( field is ComponentFieldType )
        {
            return !IsExistingComponent( value.Trim() );
        }

        var items = value.Split( ',' );

        if ( items.Length > 1 && !CanHoldSeveralItems( attribute, field, value ) )
        {
            return true;
        }

        return !items.All( item => IsExistingItem( attribute, field, item.Trim(), rockContext ) );
    }

    /// <summary>
    /// Determines whether every good value of a field type points at something.
    /// </summary>
    /// <param name="field">The field type.</param>
    /// <returns><c>true</c> if the values can be checked.</returns>
    private static bool IsLookup( IFieldType field )
    {
        if ( field == null || _uncheckedFieldTypes.Contains( field.GetType() ) )
        {
            return false;
        }

        return field is IEntityFieldType
            || field is SelectFromListFieldType
            || field is ComponentFieldType
            || _referenceFieldTypes.Contains( field.GetType() );
    }

    /// <summary>
    /// Determines whether a setting can hold a list of items. A job reads a list in a
    /// setting for one item as no value at all.
    /// </summary>
    /// <param name="attribute">The attribute that describes the setting.</param>
    /// <param name="field">The field type of the setting.</param>
    /// <param name="value">The whole value.</param>
    /// <returns><c>true</c> if the setting can hold several items.</returns>
    private static bool CanHoldSeveralItems( AttributeCache attribute, IFieldType field, string value )
    {
        // Some field types hold one item or a list, and this key decides it. When it is
        // not set, the setting holds one item.
        var allowMultipleKey = field.ConfigurationKeys()
            .FirstOrDefault( k => k.Equals( "allowmultiple", StringComparison.OrdinalIgnoreCase ) );

        if ( allowMultipleKey != null )
        {
            return attribute.ConfigurationValues.GetValueOrNull( allowMultipleKey ).AsBoolean();
        }

        // A field type for one item finds nothing when it gets a list. The interface is
        // internal, so a plugin field type gets the benefit of the doubt.
        return !( field is IEntityReferenceFieldType referenceField )
            || referenceField.GetReferencedEntities( value, attribute.ConfigurationValues )?.Any() == true;
    }

    /// <summary>
    /// Determines whether one item of a value exists.
    /// </summary>
    /// <param name="attribute">The attribute that describes the setting.</param>
    /// <param name="field">The field type of the setting.</param>
    /// <param name="item">The item, which is a Guid or an integer Id.</param>
    /// <param name="rockContext">The context to read with.</param>
    /// <returns><c>true</c> if the item exists.</returns>
    private static bool IsExistingItem( AttributeCache attribute, IFieldType field, string item, RockContext rockContext )
    {
        if ( item.IsNullOrWhiteSpace() )
        {
            return false;
        }

        if ( field is IEntityFieldType entityField && entityField.GetEntity( item, rockContext ) != null )
        {
            return true;
        }

        // This comes before the list of choices, because that list can leave out an
        // item that exists, such as an inactive campus.
        if ( field is IEntityReferenceFieldType referenceField
            && referenceField.GetReferencedEntities( item, attribute.ConfigurationValues )?.Any() == true )
        {
            return true;
        }

        var guid = item.AsGuidOrNull();

        if ( !guid.HasValue || !( field is SelectFromListFieldType listField ) )
        {
            return false;
        }

        var configurationValues = attribute.ConfigurationValues
            .ToDictionary( c => c.Key, c => new ConfigurationValue( c.Value ) );

        return listField.GetListSource( configurationValues ).Keys.Any( k => k.AsGuidOrNull() == guid );
    }

    /// <summary>
    /// Determines whether a component exists. Rock finds a component by the Guid or by
    /// the class name of its entity type.
    /// </summary>
    /// <param name="value">The Guid or the class name.</param>
    /// <returns><c>true</c> if the component exists.</returns>
    private static bool IsExistingComponent( string value )
    {
        var guid = value.AsGuidOrNull();

        return guid.HasValue
            ? EntityTypeCache.Get( guid.Value ) != null
            : EntityTypeCache.Get( value, false ) != null;
    }
}
