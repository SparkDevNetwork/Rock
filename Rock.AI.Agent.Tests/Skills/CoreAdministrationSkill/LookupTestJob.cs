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

using Rock.Attribute;
using Rock.Data;
using Rock.Field;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

/// <summary>
/// A job with one setting for each kind of lookup that the job tools check, and for
/// each kind that they leave alone.
/// </summary>
[WorkflowTypeField( "Workflow", IsRequired = false, Key = "Workflow" )]
[WorkflowTypeField( "Workflows", AllowMultiple = true, IsRequired = false, Key = "Workflows" )]
[CategoryField( "Categories", AllowMultiple = true, EntityTypeName = "Rock.Model.PrayerRequest", IsRequired = false, Key = "Categories" )]
[DefinedValueField( "Status", DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_CONNECTION_STATUS, IsRequired = false, Key = "Status" )]
[DefinedValueField( "Statuses", DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_CONNECTION_STATUS, AllowMultiple = true, IsRequired = false, Key = "Statuses" )]
[GroupTypesField( "Group Types", IsRequired = false, Key = "GroupTypes" )]
[CampusesField( "Campuses", IsRequired = false, Key = "Campuses" )]
[ReminderTypesField( "Reminder Types", IsRequired = false, Key = "ReminderTypes" )]
[SecurityRoleField( "Role", IsRequired = false, Key = "Role" )]
[SystemPhoneNumberField( "Phone Number", IsRequired = false, Key = "PhoneNumber" )]
[SiteField( "Site", IsRequired = false, Key = "Site" )]
[ComponentField( "Rock.Pbx.PbxContainer, Rock", "Component", IsRequired = false, Key = "Component" )]
[KeyValueListField( "Pairs", IsRequired = false, Key = "Pairs" )]
[CustomDropdownListField( "Choice", ListSource = "1^One,2^Two", IsRequired = false, Key = "Choice" )]
[TestField( PluginFieldType.FieldTypeGuid, "Plugin", IsRequired = false, Key = "Plugin" )]
[TestField( ThrowingValidationFieldType.FieldTypeGuid, "Throwing Validation", IsRequired = false, Key = "ThrowingValidation" )]
[TestField( ThrowingLookupFieldType.FieldTypeGuid, "Throwing Lookup", IsRequired = false, Key = "ThrowingLookup" )]
public class LookupTestJob : TestJobBase
{
    /// <inheritdoc/>
    public override string GetAgentInstructions()
    {
        return "Uses many records.";
    }
}

/// <summary>
/// Declares a setting that uses any field type, as a plugin does.
/// </summary>
public sealed class TestFieldAttribute : FieldAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TestFieldAttribute"/> class.
    /// </summary>
    /// <param name="fieldTypeGuid">The Guid of the field type.</param>
    /// <param name="name">The name of the setting.</param>
    public TestFieldAttribute( string fieldTypeGuid, string name )
        : base( fieldTypeGuid.AsGuid(), name )
    {
    }
}

/// <summary>
/// A plugin field type that is not a lookup.
/// </summary>
public class PluginFieldType : FieldType
{
    /// <summary>
    /// The Guid of this field type.
    /// </summary>
    public const string FieldTypeGuid = "0B0E7F0E-5C0B-4C0B-9B0E-000000000001";
}

/// <summary>
/// A plugin field type that fails when it is asked if a value is valid.
/// </summary>
public class ThrowingValidationFieldType : FieldType
{
    /// <summary>
    /// The Guid of this field type.
    /// </summary>
    public const string FieldTypeGuid = "0B0E7F0E-5C0B-4C0B-9B0E-000000000002";

    /// <inheritdoc/>
    public override bool IsValid( string value, bool required, out string message )
    {
        throw new InvalidOperationException( $"Cannot validate {value}." );
    }
}

/// <summary>
/// A plugin lookup field type that fails when it looks for the record.
/// </summary>
public class ThrowingLookupFieldType : FieldType, IEntityFieldType
{
    /// <summary>
    /// The Guid of this field type.
    /// </summary>
    public const string FieldTypeGuid = "0B0E7F0E-5C0B-4C0B-9B0E-000000000003";

    /// <inheritdoc/>
    public IEntity GetEntity( string value )
    {
        return GetEntity( value, null );
    }

    /// <inheritdoc/>
    public IEntity GetEntity( string value, RockContext rockContext )
    {
        throw new InvalidOperationException( $"Cannot find {value}." );
    }

#if NETFRAMEWORK
    /// <inheritdoc/>
    public int? GetEditValueAsEntityId( System.Web.UI.Control control, Dictionary<string, ConfigurationValue> configurationValues )
    {
        return null;
    }

    /// <inheritdoc/>
    public void SetEditValueFromEntityId( System.Web.UI.Control control, Dictionary<string, ConfigurationValue> configurationValues, int? id )
    {
    }
#endif
}
