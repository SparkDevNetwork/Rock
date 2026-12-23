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
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Linq;

using Rock;
using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Workflow.Action
{
    /// <summary>
    /// Sets an attribute's value to the selected person 
    /// </summary>
    [ActionCategory( "People" )]
    [Description( "Sets a person attribute of a given person." )]
    [Export( typeof( ActionComponent ) )]
    [ExportMetadata( "ComponentName", "Person Attribute Set" )]

    [WorkflowAttribute("Person",
        Description = "Workflow attribute that contains the person to update.",
        IsRequired = true,
        Order = 0, 
        FieldTypeClassNames = new string[] { "Rock.Field.Types.PersonFieldType" } )]
    [AttributeField( "Person Attribute",
        Description = "The person attribute that should be updated with the provided value.",
        EntityTypeGuid = "72657ED8-D16E-492E-AC12-144C5E7567E7",
        IsRequired = true,
        AllowMultiple = false,
        Order = 1 )]
    [WorkflowTextOrAttribute( "Value",
        "Attribute Value",
        Description = "The value or attribute value to set the person attribute to. <span class='tip tip-lava'></span>",
        IsRequired = false,
        Order = 2,
        Key = "Value" )]
    
    [Rock.SystemGuid.EntityTypeGuid( "320622DA-52E0-41AE-AF90-2BF78B488552")]
    public class SetPersonAttribute : ActionComponent
    {
        /// <summary>
        /// Executes the specified workflow.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="action">The action.</param>
        /// <param name="entity">The entity.</param>
        /// <param name="errorMessages">The error messages.</param>
        /// <returns></returns>
        public override bool Execute( RockContext rockContext, WorkflowAction action, Object entity, out List<string> errorMessages )
        {
            errorMessages = new List<string>();

            bool valueIsEncrypted = false;
            string updateValue = GetAttributeValue( action, "Value" );
            Guid? valueGuid = updateValue.AsGuidOrNull();
            if ( valueGuid.HasValue )
            {
                updateValue = action.GetWorkflowAttributeValue( valueGuid.Value );

                // if the value is null no workflow attribute was found for that guid so use the actual guid as the value
                if (updateValue == null )
                {
                    updateValue = valueGuid.Value.ToString();
                }
                else
                {
                    valueIsEncrypted = IsEncryptedStorageField( AttributeCache.Get( valueGuid.Value ) );
                }
            }
            else
            {
                updateValue = updateValue.ResolveMergeFields( GetMergeFields( action ) );
            }

            string personAttribute = GetAttributeValue( action, "PersonAttribute" );

            Guid guid = personAttribute.AsGuid();
            if (!guid.IsEmpty())
            {
                var attribute = AttributeCache.Get( guid, rockContext );
                if ( attribute != null )
                {
                    string value = GetAttributeValue( action, "Person" );
                    guid = value.AsGuid();
                    if ( !guid.IsEmpty() )
                    {
                        var attributePerson = AttributeCache.Get( guid, rockContext );
                        if ( attributePerson != null )
                        {
                            string attributePersonValue = action.GetWorkflowAttributeValue( guid );
                            if ( !string.IsNullOrWhiteSpace( attributePersonValue ) )
                            {
                                if ( attributePerson.FieldType.Class == "Rock.Field.Types.PersonFieldType" )
                                {
                                    Guid personAliasGuid = attributePersonValue.AsGuid();
                                    if ( !personAliasGuid.IsEmpty() )
                                    {
                                        var person = new PersonAliasService( rockContext ).Queryable()
                                            .Where( a => a.Guid.Equals( personAliasGuid ) )
                                            .Select( a => a.Person )
                                            .FirstOrDefault();
                                        if ( person != null )
                                        {
                                            // update person attribute
                                            person.LoadAttributes();
                                            string originalValue = person.GetAttributeValue( attribute.Key );

                                            SetWorkflowAttributeValue( action, attribute.Guid, updateValue );
                                            // A value copied from an encrypted workflow attribute is already encrypted.
                                            var storedValue = valueIsEncrypted ? updateValue : GetStoredAttributeValue( attribute, updateValue );
                                            Rock.Attribute.Helper.SaveAttributeValue( person, attribute, storedValue, rockContext );

                                            action.AddLogEntry( string.Format( "Set '{0}' attribute to '{1}'.", attribute.Name, GetLoggableAttributeValue( attribute, updateValue ) ) );
                                            return true;

                                        }
                                        else
                                        {
                                            errorMessages.Add( string.Format( "Person could not be found for selected value ('{0}')!", guid.ToString() ) );
                                        }
                                    }
                                }
                                else
                                {
                                    errorMessages.Add( "The attribute used to provide the person was not of type 'Person'." );
                                }
                            }
                        }
                    }
                }
                else
                {
                    errorMessages.Add( string.Format( "Person attribute could not be found for '{0}'!", guid.ToString() ) );
                }
            }
            else
            {
                errorMessages.Add( string.Format( "Selected person attribute ('{0}') was not a valid Guid!", personAttribute ) );
            }

            errorMessages.ForEach( m => action.AddLogEntry( m, true ) );

            return true;
        }

    }
}
