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
using System.Data.Entity;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

using Humanizer;

using Rock;
using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Lava.Blocks.Internal;
using Rock.Model;
using Rock.Security;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.Lava.Blocks
{
    /// <summary>
    /// Modifies an existing entity in Rock or creates a new entity from scratch.
    /// </summary>
    public class RockEntityModifyBlock : LavaBlockBase, ILavaSecured
    {
        #region Fields

        /// <summary>
        /// The type name of the target entity.
        /// </summary>
        private string _entityName;

        /// <summary>
        /// The markup for the block describing the properties being passed
        /// to the block logic.
        /// </summary>
        private string _blockPropertiesMarkup = string.Empty;

        /// <summary>
        /// The inner markup between the start and end tags of the block.
        /// </summary>
        private string _blockContent = string.Empty;

        /// <summary>
        /// The type of entity being modified or created.
        /// </summary>
        private Type _entityType = null;

        /// <summary>
        /// The result of the modify entity operation. This will be set by
        /// various methods as the block processes.
        /// </summary>
        private readonly ModifyEntityResult _result = new ModifyEntityResult();

        #endregion

        #region Base Method Overrides

        /// <inheritdoc/>
        public override void OnInitialize( string tagName, string markup, List<string> tokens )
        {
            _blockPropertiesMarkup = markup;

            // Get the internal Lava for the block. The last token will be the block's end tag.
            _blockContent = String.Join( "", tokens.Take( tokens.Count - 1 ) );

            base.OnInitialize( tagName, markup, tokens );
        }

        /// <inheritdoc/>
        public override void OnRender( ILavaRenderContext context, TextWriter result )
        {
            // Check that we're not in a db transaction where one db execution has already failed. In this
            // case there is no reason for us to process as we'll just be rolled back and it's likely we
            // won't have the data we need to run this update.
            if ( context.GetInternalField( "rock_dbtransaction" ) is DbTransactionResult transactionResult )
            {
                if ( !transactionResult.Success )
                {
                    return;
                }
            }

            // Set RockContext
            var rockContext = LavaHelper.GetRockContextFromLavaContext( context );

            // Enable change-tracking for this data context as entity commands would have disabled this. There is
            // consideration of changing the entity commands to not do this in the future.
#if REVIEW_NETFRAMEWORK
            rockContext.Configuration.AutoDetectChangesEnabled = true;
#endif

            // First ensure that entity commands are allowed in the context
            if ( !this.IsAuthorized( context, RequiredPermissionKey ) )
            {
                result.Write( string.Format( LavaBlockBase.NotAuthorizedMessage, RequiredPermissionKey ) );
                base.OnRender( context, result );
                return;
            }

            // Parse markup
            var settings = GetAttributesFromMarkup( _blockPropertiesMarkup, context );
            var parms = settings.Attributes;

            // Get the child property and attribute configuration elements
            var childElementsAreValid = ExtractBlockChildElements( context, _blockContent, out var updateElements, out var residualMarkup );

            if ( !childElementsAreValid || updateElements.Count == 0 )
            {
                result.Write( "Invalid list of update fields provided." );
                return;
            }

            // Get the service for the provided entity.
            var service = GetEntityService( rockContext );

            // Get the entity to modify
            var entity = GetEntity( parms["id"], service );

            if ( entity == null )
            {
                _result.Success = false;
                _result.ErrorMessage = $"Could not find the entity of type {_entityName} with the id of '{parms["id"]}'";
            }
            else
            {
                entity = ModifyOrAddEntity( context, entity, updateElements, IsSecurityEnabled( parms ), service, rockContext );
            }

            // Mark that the database item was not saved to the Lava context so any transactions know to rollback
            if ( _result.Success == false )
            {
                // Append current validation messages to Lava context
                if ( context.GetInternalField( "rock_dbtransaction" ) is DbTransactionResult transactionResultUpdate )
                {
                    transactionResultUpdate.Success = false;
                    transactionResultUpdate.ValidationErrors.AddRange( _result.ValidationErrors );
                    transactionResultUpdate.ErrorMessage += $" {_result.ErrorMessage}";
                }
            }

            // Process send validation to client
            if ( parms["clientvalidationenabled"] == "true" )
            {
                if ( _result.Success == false )
                {
                    var validationResult = $@"{{""showValidationSummary"":""{Base64Encode( _result.ValidationErrors.ToJson() )}""}}";

#if REVIEW_NETFRAMEWORK
                    HttpContext.Current?.Response.Headers.Add( "HX-Trigger", validationResult );
                    HttpContext.Current?.Response.Headers.Add( "HX-Reswap", "none" );
#else
                    throw new NotImplementedException();
#endif
                    throw new LavaInterruptException();
                }
            }

            // Create the object that we'll return back to the Lava template
            var returnObject = new RockDynamic();

            returnObject[_entityName] = entity;
            returnObject["Success"] = _result.Success;
            returnObject["ErrorMessage"] = _result.ErrorMessage;
            returnObject["ValidationErrors"] = _result.ValidationErrors;

            context.SetMergeField( parms["return"], returnObject );

            // Render the final results
            var engine = context?.GetService<ILavaEngine>();
            var renderParameters = new LavaRenderParameters { Context = context };
            var results = engine.RenderTemplate( residualMarkup, renderParameters );

            result.Write( results.Text );
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Logic to determine if security is enabled for modifying the entity.
        /// </summary>
        /// <param name="parms">The parameters that were passed to the block command.</param>
        /// <returns><c>true</c> if security should be enabled when processing changes.</returns>
        private bool IsSecurityEnabled( Dictionary<string, string> parms )
        {
            // People can not be secured in Rock (and a business is a person)
            if ( _entityName.ToLower() == "person" || _entityName.ToLower() == "business" )
            {
                return false;
            }

            return parms["securityenabled"].AsBoolean();
        }

        /// <summary>
        /// Modifies the entity based on the blocks configuration.
        /// </summary>
        /// <param name="context">The Lava render context that is used to provide additional information while processing the entity.</param>
        /// <param name="entity">The entity to be modified or created.</param>
        /// <param name="updateFields">The fields (properties and attributes) that should be updated.</param>
        /// <param name="isSecurityEnabled"><c>true</c> if security should be checked on the entity.</param>
        /// <param name="service">The service instance used to access the entity in the database.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        private IEntity ModifyOrAddEntity( ILavaRenderContext context, IEntity entity, Dictionary<string, object> updateFields, bool isSecurityEnabled, IService service, RockContext rockContext )
        {
            var isAdd = entity.Id == 0;

            // Ensure we have security to this entity
            if ( isSecurityEnabled )
            {
                var currentPerson = GetCurrentPerson( context );

                if ( entity is FlexibleDocument flexibleDocument )
                {
                    var flexibleDocumentErrorMessage = GetFlexibleDocumentAuthorizationErrorMessage( flexibleDocument, updateFields, currentPerson );

                    if ( flexibleDocumentErrorMessage.IsNotNullOrWhiteSpace() )
                    {
                        _result.Success = false;
                        _result.ErrorMessage = flexibleDocumentErrorMessage;
                        return entity;
                    }
                }
                else if ( !( entity is ISecured itemSecured ) || !itemSecured.IsAuthorized( Authorization.EDIT, currentPerson ) )
                {
                    _result.Success = false;
                    _result.ErrorMessage = "You do not have rights to modify this entity.";
                    return entity;
                }
            }

            // Update all properties
            if ( updateFields.ContainsKey( "properties" ) )
            {
                var properties = updateFields["properties"];

                foreach ( var property in properties as List<object> )
                {
                    SetEntityProperty( property as Dictionary<string, object>, entity );
                }
            }

            // For new entities, attach to the service now that the [[ property ]]
            // values have been applied. This avoids services whose Add() override
            // validates required properties (e.g., StepService requires StepTypeId)
            // from failing against a still-empty entity. See the engineering note
            // in CreateNewEntity for additional context.
            if ( isAdd )
            {
                var addMethod = service.GetType().GetMethod( "Add", new Type[] { _entityType } );

                if ( addMethod == null )
                {
                    _result.Success = false;
                    _result.ErrorMessage = $"Could not attach the new {_entityName} to its service.";
                    return entity;
                }

                try
                {
                    addMethod.Invoke( service, new object[] { entity } );
                }
                catch ( Exception ex )
                {
                    _result.Success = false;

                    if ( ex.Message.StartsWith( "Entity Validation Error" ) )
                    {
                        _result.ValidationErrors = ParseValidationErrors( ex.Message );
                        _result.ErrorMessage = "A validation error occurred.";
                    }

                    // Check for foreign key or other errors. These will have a inner exception
                    if ( ex.InnerException != null )
                    {
                        _result.ErrorMessage = GetBaseExceptionMessage( ex.InnerException );
                    }
                    else
                    {
                        _result.ErrorMessage = ex.Message;
                    }

                    return entity;
                }
            }

            // Update all attributes
            var entityAsIHasAttributes = entity as IHasAttributes;
            var attributesWereUpdated = false;
            if ( updateFields.ContainsKey( "attributes" ) )
            {
                attributesWereUpdated = true;
                entityAsIHasAttributes.LoadAttributes();

                var attributes = updateFields["attributes"];

                foreach ( var attribute in attributes as List<object> )
                {
                    SetEntityAttribute( attribute as Dictionary<string, object>, entityAsIHasAttributes );
                }
            }

            if ( _result.Success )
            {
                try
                {
                    // New people are difficult. We need to run some custom logic to ensure we get a valid person.
                    if ( isAdd && _entityName.ToLower() == "person" )
                    {
                        PersonService.SaveNewPerson( ( Person ) entity, rockContext );
                    }

                    rockContext.SaveChanges();

                    // Save attributes if any were updated. Pass the Lava context's RockContext
                    // so the values are part of any surrounding dbtransaction and roll back with it.
                    if ( attributesWereUpdated )
                    {
                        entityAsIHasAttributes.SaveAttributeValues( rockContext );
                        rockContext.SaveChanges();
                    }

                    // If this is an add then reload the entity so that we have access to navigation properties.
                    if ( isAdd )
                    {
                        // This is dirty, but necessary as reloading the entity in the same rock context won't load the navigation properties.
                        // In the future we hope to use rockContext.Set( entity ).Create() to create the new entity
                        // (instead of ( IEntity ) Activator.CreateInstance( _entityType ) ) but in testing this new way is creating duplicate
                        // person aliases. A internal task has been created to look into that behavior.
                        var addService = GetEntityService( RockApp.Current.CreateRockContext() );
                        return GetEntityFromIdAsInt( entity.Id, service );
                    }
                }
                catch ( NullReferenceException )
                {
                    _result.Success = false;
                    _result.ErrorMessage = $"You may be missing a required property for {_entityName.Humanize( LetterCasing.Title )}.";
                    _result.ValidationErrors.Add( new ValidationError( "Object reference not set to an instance of an object." ) );
                }
                catch ( Exception ex )
                {
                    _result.Success = false;

                    if ( ex.Message.StartsWith( "Entity Validation Error" ) )
                    {
                        _result.ValidationErrors = ParseValidationErrors( ex.Message );
                        _result.ErrorMessage = "A validation error occurred.";
                    }

                    // Check for foreign key or other errors. These will have a inner exception
                    if ( ex.InnerException != null )
                    {
                        _result.ErrorMessage = GetBaseExceptionMessage( ex.InnerException );
                    }
                    else
                    {
                        _result.ErrorMessage = ex.Message;
                    }
                }
            }

            return entity;
        }

        /// <summary>
        /// Checks that the person may save the flexible document with the
        /// property values supplied to the command. A new document is authorized
        /// against the model named by its supplied FlexibleDocumentModelId. An
        /// existing document is authorized against its stored model and, when the
        /// supplied FlexibleDocumentModelId moves it, against the new model too.
        /// </summary>
        /// <param name="document">The document being added or modified, before the supplied property values are applied.</param>
        /// <param name="updateFields">The fields (properties and attributes) that will be applied to the document.</param>
        /// <param name="currentPerson">The person to authorize.</param>
        /// <returns>The message describing why the save is refused, or <c>null</c> if it is allowed.</returns>
        private string GetFlexibleDocumentAuthorizationErrorMessage( FlexibleDocument document, Dictionary<string, object> updateFields, Person currentPerson )
        {
            /*
                12/14/2026 - CLAUDE

                A flexible document is secured only by its FlexibleDocumentModel,
                through ParentAuthority. The generic check in ModifyOrAddEntity
                runs before the [[ property ]] values are applied, so a new
                document has no model yet and falls back to Global Default,
                which means only administrators could create one. The supplied
                FlexibleDocumentModelId is read first instead and the document
                is authorized against that model. On an update the new model is
                also checked when the model changes, so that moving a document
                cannot place it under a model the person is not allowed to edit.
                This mirrors IsAuthorizedForNewModel and the parent change check
                in the v1 REST ApiController.

                Reason: Authorize Lava creates and moves of a flexible document against its model.
            */
            var isAdd = document.Id == 0;

            if ( !isAdd && !document.IsAuthorized( Authorization.EDIT, currentPerson ) )
            {
                return "You do not have rights to modify this entity.";
            }

            var suppliedModelIdValue = GetSuppliedPropertyValue( updateFields, nameof( FlexibleDocument.FlexibleDocumentModelId ) );

            if ( !isAdd && suppliedModelIdValue == null )
            {
                return null;
            }

            var suppliedModelId = suppliedModelIdValue?.Trim().AsIntegerOrNull();

            if ( isAdd && ( !suppliedModelId.HasValue || suppliedModelId.Value <= 0 ) )
            {
                return "A FlexibleDocumentModelId property is required to add a flexible document.";
            }

            // A value that is not an integer cannot be applied to the
            // document, so it cannot move it to another model either.
            if ( !isAdd && ( !suppliedModelId.HasValue || suppliedModelId.Value == document.FlexibleDocumentModelId ) )
            {
                return null;
            }

            if ( FlexibleDocumentModelCache.Get( suppliedModelId.Value ) == null )
            {
                return $"Could not find the flexible document model with the id of '{suppliedModelId.Value}'.";
            }

            // Authorize a stand-in document so the same ParentAuthority rules
            // that will secure the saved document decide the outcome.
            var documentUnderModel = new FlexibleDocument
            {
                FlexibleDocumentModelId = suppliedModelId.Value
            };

            if ( !documentUnderModel.IsAuthorized( Authorization.EDIT, currentPerson ) )
            {
                return "You do not have rights to modify this entity.";
            }

            return null;
        }

        /// <summary>
        /// Gets the value the command will apply to the named entity property.
        /// When the property is listed more than once the last value wins, the
        /// same as when the values are applied.
        /// </summary>
        /// <param name="updateFields">The fields (properties and attributes) that will be applied to the entity.</param>
        /// <param name="propertyName">The exact name of the entity property.</param>
        /// <returns>The supplied value, or <c>null</c> if the property was not supplied.</returns>
        private static string GetSuppliedPropertyValue( Dictionary<string, object> updateFields, string propertyName )
        {
            if ( !updateFields.ContainsKey( "properties" ) || !( updateFields["properties"] is List<object> properties ) )
            {
                return null;
            }

            string value = null;

            foreach ( var property in properties )
            {
                if ( !( property is Dictionary<string, object> propertyInformation ) )
                {
                    continue;
                }

                var fieldConfiguration = ModifyEntityField.Property( propertyInformation );

                if ( fieldConfiguration.Name == propertyName )
                {
                    value = fieldConfiguration.Value ?? string.Empty;
                }
            }

            return value;
        }

        /// <summary>
        /// Performs a base64 encoding fo the text and then makes it safe for
        /// use in a query string parameter by replacing the "+" and "/" characters.
        /// </summary>
        /// <param name="text">The text to be encoded as base64 data.</param>
        /// <returns>A string that represents the text as a base64 string.</returns>
        private string Base64Encode( string text )
        {
            return Convert.ToBase64String( Encoding.UTF8.GetBytes( text ) ).TrimEnd( '=' ).Replace( '+', '-' )
                .Replace( '/', '_' );
        }

        /// <summary>
        /// Gets the exception message at the bottom of the exception chain.
        /// </summary>
        /// <param name="ex">The exception.</param>
        /// <returns>The inner most exception.</returns>
        private string GetBaseExceptionMessage( Exception ex )
        {
            while ( ex.InnerException != null )
            {
                ex = ex.InnerException;
            }

            return ex.Message;
        }

        /// <summary>
        /// Parses any validation messages from the exception message.
        /// </summary>
        /// <param name="validationExceptionMessage">The validation exception message to be parsed.</param>
        /// <returns>A list of validation errors found in the message.</returns>
        private List<ValidationError> ParseValidationErrors( string validationExceptionMessage )
        {
            // Validation meta data replace pattern
            string pattern = @"\[.*?\]";

            var validationMessages = new List<ValidationError>();
            validationExceptionMessage = validationExceptionMessage.ReplaceFirstOccurrence( "Entity Validation Error: ", "" );

            var messages = validationExceptionMessage.Split( ';' ).ToList();
            // Sample Validation Message: [Person/Modified/Id=15/Property=NickName] The field NickName must be a string or array type with a maximum length of '50'.
            foreach ( var message in messages )
            {
                validationMessages.Add( new ValidationError( Regex.Replace( message, pattern, "" ) ) );
            }

            return validationMessages;
        }

        /// <summary>
        /// Sets the entity property.
        /// </summary>
        /// <param name="propertyInformation">The field configuration describing the property and value.</param>
        /// <param name="entity">The entity whose property is to be set.</param>
        private void SetEntityProperty( Dictionary<string, object> propertyInformation, IEntity entity )
        {
            var fieldConfiguration = ModifyEntityField.Property( propertyInformation );

            // Ensure we found the name
            if ( fieldConfiguration.Name.IsNullOrWhiteSpace() )
            {
                _result.Success = false;
                _result.ErrorMessage = "Property missing name field";
                return;
            }

            // Ensure value matches validation rules
            if ( !fieldConfiguration.IsValid )
            {
                _result.Success = false;
                _result.ValidationErrors.Add( new ValidationError( fieldConfiguration.ValidationMessage, fieldConfiguration.ControlName ) );
                _result.ErrorMessage = "A validation error occurred.";
            }

            // Update the property
            try
            {
                var entityType = entity.GetType();
                PropertyInfo pi = entityType.GetProperty( fieldConfiguration.Name );

                if ( pi == null )
                {
                    _result.Success = false;
                    _result.ErrorMessage = $"Could not find property {fieldConfiguration.Name}";
                    return;
                }

                pi.SetValue( entity, ChangeType( fieldConfiguration.Value, pi.PropertyType ) );
            }
            catch ( Exception ex )
            {
                _result.Success = false;
                _result.ErrorMessage = $"Error setting property {fieldConfiguration.Name} to '{fieldConfiguration.Value}'. Error: {ex.Message}";
            }
        }

        /// <summary>
        /// Changes values type. This is needed to help address nullable types
        /// that Convert.ChangeType(...) can't handle itself. 🤷‍
        /// </summary>
        /// <param name="value">The value to be converted.</param>
        /// <param name="type">The target <see cref="Type"/> to convert the value into.</param>
        /// <returns>The value converted to the target type.</returns>
        private object ChangeType( object value, Type type )
        {
            // Special logic for nullable types
            if ( type.IsGenericType && type.GetGenericTypeDefinition().Equals( typeof( Nullable<> ) ) )
            {
                // If the type is nullable and the value is null or blank then return null.
                var valueAsString = value.ToString().Trim();
                if ( valueAsString.IsNullOrWhiteSpace() || valueAsString == "null" )
                {
                    return null;
                }

                type = Nullable.GetUnderlyingType( type );
            }

            // Special logic for enums
            if ( type.IsEnum )
            {
                return Enum.Parse( type, value.ToString() );
            }

            // Special logic for Guids, Guid does not implement IConvertible so
            // Convert.ChangeType(...) can't convert a string into one.
            if ( type == typeof( Guid ) && !( value is Guid ) )
            {
                return Guid.Parse( value.ToString().Trim() );
            }

            return Convert.ChangeType( value, type );
        }

        /// <summary>
        /// Sets the entity attribute.
        /// </summary>
        /// <param name="attributeInformation">The field configuration describing the attribute and value.</param>
        /// <param name="entity">The entity whose property is to be set.</param>
        private void SetEntityAttribute( Dictionary<string, object> attributeInformation, IHasAttributes entity )
        {
            var fieldConfiguration = ModifyEntityField.Attribute( attributeInformation );

            if ( fieldConfiguration.Name.IsNullOrWhiteSpace() )
            {
                _result.Success = false;
                _result.ErrorMessage = "Attribute missing key field";
                return;
            }

            // Update the attribute
            try
            {
                if ( !entity.Attributes.ContainsKey( fieldConfiguration.Name ) )
                {
                    _result.Success = false;
                    _result.ErrorMessage = $"No attribute found with the key of : {fieldConfiguration.Name}";
                }

                entity.SetAttributeValue( fieldConfiguration.Name, fieldConfiguration.Value );
            }
            catch ( Exception ex )
            {
                _result.Success = false;
                _result.ErrorMessage = $"Error setting attribute {fieldConfiguration.Name} to '{fieldConfiguration.Value}'. Error: {ex.Message}";
            }
        }

        /// <summary>
        /// Gets the current person.
        /// </summary>
        /// <param name="context">The render context used to obtain the current person from.</param>
        /// <returns>The <see cref="Person"/> that represents the current person, or <c>null</c>.</returns>
        private static Person GetCurrentPerson( ILavaRenderContext context )
        {
            // First check for a person override value included in lava context
            var currentPerson = context.GetMergeField( "CurrentPerson", null ) as Person;

            if ( currentPerson == null )
            {
                currentPerson = Rock.Net.RockRequestContextAccessor.Current?.CurrentPerson;
            }

            return currentPerson;
        }

        /// <summary>
        /// Gets (or creates) and entity from the provided id.
        /// </summary>
        /// <param name="id">The identifier as an integer, unique identifier or IdKey.</param>
        /// <param name="service">The service that will be used to load the entity.</param>
        /// <returns>An instance of the entity or <c>null</c> if it was not found or had an invalid identifier.</returns>
        private IEntity GetEntity( string id, IService service )
        {
            // Return a new entity if no id was passed or the id is 0
            if ( id == "0" )
            {
                return CreateNewEntity();
            }

            // Try id as an integer
            var idAsInt = id.AsIntegerOrNull();
            if ( idAsInt.HasValue && idAsInt.Value > 0 )
            {
                return GetEntityFromIdAsInt( idAsInt.Value, service );
            }

            // Try id as a guid
            var idAsGuid = id.AsGuidOrNull();

            if ( idAsGuid.HasValue )
            {
                return GetEntityFromIdAsGuid( idAsGuid.Value, service );
            }

            // Try id as an IdKey 
            idAsInt = IdHasher.Instance.GetId( id );

            if ( idAsInt.HasValue )
            {
                return GetEntityFromIdAsInt( idAsInt.Value, service );
            }

            return null;
        }

        /// <summary>
        /// Creates a new entity of the provided type.
        /// </summary>
        /// <returns>An instance of the entity or <c>null</c> if it could not be created.</returns>
        private IEntity CreateNewEntity()
        {
            /*
                6/10/2026 - N.A.

                We intentionally do NOT call service.Add( entity ) here. Some
                services (e.g., StepService) override Add() to validate required
                properties such as StepTypeId. At this point in the block's
                lifecycle, the [[ property ]] values from the Lava markup have
                not yet been applied to the entity, so any validation that
                relies on those properties would fail against a still-empty
                instance (producing errors like "The step type identifier is
                invalid and the step type could not be found").

                The service.Add() call is deferred to ModifyOrAddEntity, where
                it runs after the [[ property ]] values have been set on the
                entity.

                Reason: Fix {% modifystep id:'0' %} throwing on entity creation.
            */

            return ( IEntity ) Activator.CreateInstance( _entityType );
        }

        /// <summary>
        /// Gets the entity from the id as an guid.
        /// </summary>
        /// <param name="id">The unique identifier of the entity to be loaded.</param>
        /// <param name="service">The service that will be used to load the entity.</param>
        /// <returns>An instance of the entity or <c>null</c> if it was not found.</returns>
        private IEntity GetEntityFromIdAsGuid( Guid id, IService service )
        {
            var getMethod = service.GetType().GetMethod( "Get", new Type[] { typeof( Guid ) } );

            return getMethod?.Invoke( service, new object[] { id } ) as IEntity;
        }

        /// <summary>
        /// Gets the entity from the id as an integer.
        /// </summary>
        /// <param name="id">the integer identifier of the entity to be loaded.</param>
        /// <param name="service">The service that will be used to load the entity.</param>
        /// <returns>An instance of the entity or <c>null</c> if it was not found.</returns>
        private IEntity GetEntityFromIdAsInt( int id, IService service )
        {
            var getMethod = service.GetType().GetMethod( "Get", new Type[] { typeof( int ) } );

            return getMethod?.Invoke( service, new object[] { id } ) as IEntity;
        }

        /// <summary>
        /// Returns a service based on the entity type being modified.
        /// </summary>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns>The <see cref="IService"/> that will be used to access the entity.</returns>
        private IService GetEntityService( RockContext rockContext )
        {
            var entityTypeCache = GetEntityType();

            if ( entityTypeCache == null )
            {
                _result.Success = false;
                _result.ErrorMessage = $"Could not find related entity for the type '{_entityName}'.";
                return null;
            }

            _entityType = entityTypeCache.GetEntityType();
            if ( _entityType == null )
            {
                _result.Success = false;
                _result.ErrorMessage = $"Could not find c# type for the entity '{_entityName}'.";
                return null;
            }

            // Create an instance of the entity's service
            return Reflection.GetServiceForEntityType( _entityType, rockContext );
        }

        /// <summary>
        /// Get's the entity type from the model name.
        /// </summary>
        /// <returns>An instance of <see cref="EntityTypeCache"/> that represents the entity type specified in the command.</returns>
        private EntityTypeCache GetEntityType()
        {
            var modelName = string.Empty;

            // Get a service for the entity based off it's friendly name
            if ( _entityName == "business" )
            {
                modelName = "Rock.Model.Person";
            }
            else
            {
                modelName = "Rock.Model." + _entityName;
            }

            // Check first to see if this is a core model. use the createIfNotFound = false option
            var entityTypeCache = EntityTypeCache.Get( modelName, false );

            // If not, look for plug-in model
            if ( entityTypeCache == null )
            {
                var entityTypes = EntityTypeCache.All();

                // Look for first plug-in model that has same friendly name
                entityTypeCache = entityTypes
                    .Where( e =>
                        e.IsEntity &&
                        !e.Name.StartsWith( "Rock.Model" ) &&
                        e.FriendlyName != null &&
                        e.FriendlyName.RemoveSpaces().ToLower() == _entityName.RemoveSpaces().ToLower() )
                    .OrderBy( e => e.Id )
                    .FirstOrDefault();

                // If still null check to see if this was a duplicate class and full class name was used as entity name
                if ( entityTypeCache == null )
                {
                    modelName = _entityName.Replace( '_', '.' );
                    entityTypeCache = entityTypes.Where( e => string.Equals( e.Name, modelName, StringComparison.OrdinalIgnoreCase ) ).FirstOrDefault();
                }
            }

            return entityTypeCache;
        }

        /// <summary>
        /// Gets a list of parameter attributes from the block command.
        /// </summary>
        /// <param name="markup">The markup that describes the command parameters.</param>
        /// <param name="context">The rendering context used to parse the parameters.</param>
        /// <returns>An instance of <see cref="LavaElementAttributes"/> that contains the parameters.</returns>
        private static LavaElementAttributes GetAttributesFromMarkup( string markup, ILavaRenderContext context )
        {
            // Create default settings
            var settings = LavaElementAttributes.NewFromMarkup( markup, context );

            if ( settings.Attributes.Count == 0 )
            {
                throw new Exception( "No parameters were found in your entity modify command. The syntax for a parameter is parmName:'' (note that you must use single quotes)." );
            }

            settings.AddOrIgnore( "securityenabled", "true" );
            settings.AddOrIgnore( "clientvalidationenabled", "false" );
            settings.AddOrIgnore( "return", "ModifyResult" );

            var parms = settings.Attributes;

            // override any dynamic parameters
            List<string> dynamicFilters = new List<string>(); // will be used to process dynamic filters
            if ( parms.ContainsKey( "dynamicparameters" ) )
            {
                var dynamicParms = parms["dynamicparameters"];
                var dynamicParmList = dynamicParms.Split( ',' )
                                        .Select( x => x.Trim() )
                                        .Where( x => !string.IsNullOrWhiteSpace( x ) )
                                        .ToList();

                foreach ( var dynamicParm in dynamicParmList )
                {
#if REVIEW_NETFRAMEWORK
                    if ( HttpContext.Current?.Request[dynamicParm] != null )
                    {
                        var dynamicParmValue = HttpContext.Current.Request[dynamicParm].ToString();

                        switch ( dynamicParm )
                        {
                            case "id":
                            case "securityenabled":
                                {
                                    parms.AddOrReplace( dynamicParm, dynamicParmValue );
                                    break;
                                }
                            default:
                                {
                                    dynamicFilters.Add( dynamicParm );
                                    break;
                                }
                        }
                    }
#else
                    throw new NotImplementedException();
#endif
                }
            }

            return settings;
        }

        /// <summary>
        /// Extracts a set of child elements from the content of the block.
        /// Child elements are grouped by tag name, and each item in the collection has a set of properties
        /// corresponding to the child element tag attributes and a "content" property representing the inner content of the child element.
        /// </summary>
        /// <param name="context">The rendering context currently handling rendering this block.</param>
        /// <param name="blockContent">Content of the block.</param>
        /// <param name="childParameters">The child parameters.</param>
        /// <param name="residualBlockContent">The inner content of the block after the child tags have been extracted.</param>
        /// <returns><c>true</c> if the inner content was valid; otherwise <c>false</c>.</returns>
        private bool ExtractBlockChildElements( ILavaRenderContext context, string blockContent, out Dictionary<string, object> childParameters, out string residualBlockContent )
        {
            childParameters = new Dictionary<string, object>();

            var startTagStartExpress = new Regex( @"\[\[\s*" );

            var isValid = true;
            var matchExists = true;
            while ( matchExists )
            {
                var match = startTagStartExpress.Match( blockContent );
                if ( match.Success )
                {
                    int startTagStartIndex = match.Index;

                    // get the name of the parameter
                    var parmNameMatch = new Regex( @"[\w-]*" ).Match( blockContent, startTagStartIndex + match.Length );
                    if ( parmNameMatch.Success )
                    {
                        var parmNameStartIndex = parmNameMatch.Index;
                        var parmNameEndIndex = parmNameStartIndex + parmNameMatch.Length;
                        var parmName = blockContent.Substring( parmNameStartIndex, parmNameMatch.Length );

                        // get end of the tag index
                        var startTagEndIndex = blockContent.IndexOf( "]]", parmNameStartIndex ) + 2;

                        // get the tags parameters
                        var tagParms = blockContent.Substring( parmNameEndIndex, startTagEndIndex - parmNameEndIndex ).Trim();

                        // get the closing tag location
                        var endTagMatchExpression = String.Format( @"\[\[\s*end{0}\s*\]\]", parmName );
                        var endTagMatch = new Regex( endTagMatchExpression ).Match( blockContent, startTagStartIndex );

                        if ( endTagMatch.Success )
                        {
                            var endTagStartIndex = endTagMatch.Index;
                            var endTagEndIndex = endTagStartIndex + endTagMatch.Length;

                            // get the parm content (the string between the two parm tags)
                            var parmContent = blockContent.Substring( startTagEndIndex, endTagStartIndex - startTagEndIndex ).Trim();

                            // Run Lava across the content
                            if ( parmContent.IsNotNullOrWhiteSpace() )
                            {
                                var engine = context?.GetService<ILavaEngine>();
                                var renderParameters = new LavaRenderParameters { Context = context };
                                parmContent = engine.RenderTemplate( parmContent, renderParameters ).Text;
                            }

                            // create dynamic object from parms
                            var dynamicParm = new Dictionary<string, object>
                            {
                                { "content", parmContent }
                            };

                            var parmItems = Regex.Matches( tagParms, @"(\S*?:'[^']+')" )
                                .Cast<Match>()
                                .Select( m => m.Value )
                                .ToList();

                            foreach ( var item in parmItems )
                            {
                                var itemParts = item.ToString().Split( new char[] { ':' }, 2 );
                                if ( itemParts.Length > 1 )
                                {
                                    dynamicParm.Add( itemParts[0].Trim().ToLower(), itemParts[1].Trim().Substring( 1, itemParts[1].Length - 2 ) );
                                }
                            }

                            // add new parm to a collection of parms
                            var propertyCollectionName = parmName.Pluralize();

                            if ( childParameters.ContainsKey( propertyCollectionName ) )
                            {
                                var parmList = ( List<object> ) childParameters[propertyCollectionName];
                                parmList.Add( dynamicParm );
                            }
                            else
                            {
                                var parmList = new List<object>
                                {
                                    dynamicParm
                                };
                                childParameters.Add( propertyCollectionName, parmList );
                            }

                            // pull this tag out of the block content
                            blockContent = blockContent.Remove( startTagStartIndex, endTagEndIndex - startTagStartIndex );
                        }
                        else
                        {
                            // there was no matching end tag, for safety sake we'd better bail out of loop
                            isValid = false;
                            matchExists = false;
                            blockContent = blockContent + "Warning: Missing field end tag." + parmName;
                        }
                    }
                    else
                    {
                        // there was no parm name on the tag, for safety sake we'd better bail out of loop
                        isValid = false;
                        matchExists = false;
                        blockContent += "Warning: Field definition does not have any parameters.";
                    }

                }
                else
                {
                    matchExists = false; // we're done here
                }
            }

            residualBlockContent = blockContent.Trim();

            return isValid;
        }

        #endregion

        #region Start-up Functionality

        /// <inheritdoc/>
        public override void OnStartup( ILavaEngine engine )
        {
            RegisterEntityModifyCommands( engine );
        }

        /// <summary>
        /// Helper method to register the entity commands.
        /// </summary>
        private static void RegisterEntityModifyCommands( ILavaEngine engine )
        {
            // If the database is not connected, we do not have access to entity definitions.
            // This can occur when the Lava engine is started without an attached database.
            if ( RockApp.Current == null || !RockApp.Current.GetDatabaseConfiguration().IsDatabaseAvailable )
            {
                return;
            }

            var entityTypes = EntityTypeCache.All();

            // register a business entity
            engine.RegisterBlock( "modifybusiness", ( name ) => CreateEntityBlockInstance( "business" ) );

            // Register the core models, replacing existing blocks of the same name if necessary.
            foreach ( var entityType in entityTypes
                .Where( e =>
                    e.IsEntity &&
                    e.Name.StartsWith( "Rock.Model" ) &&
                    e.FriendlyName != null &&
                    e.FriendlyName != "" ) )
            {
                RegisterEntityCommand( engine, entityType );
            }

            // Register plugin models, using fully-qualified namespace if necessary.
            foreach ( var entityType in entityTypes
                .Where( e =>
                    e.IsEntity &&
                    !e.Name.StartsWith( "Rock.Model" ) &&
                    e.FriendlyName != null &&
                    e.FriendlyName != "" )
                .OrderBy( e => e.Id ) )
            {
                RegisterEntityCommand( engine, entityType );
            }

        }

        /// <summary>
        /// Registers the modify command for the entity type.
        /// </summary>
        /// <param name="engine">The engine to register the command block into.</param>
        /// <param name="entityType">The entity type whose modify command will be registered.</param>
        private static void RegisterEntityCommand( ILavaEngine engine, EntityTypeCache entityType )
        {
            if ( entityType != null )
            {
                string blockName = $"modify{entityType.FriendlyName.RemoveSpaces().ToLower()}";
                string entityName = entityType.FriendlyName.RemoveSpaces();

                // if entity name is already registered, use the full class name with namespace
                if ( engine.GetRegisteredElements().ContainsKey( blockName ) )
                {
                    blockName = entityType.Name.Replace( '.', '_' );
                }

                engine.RegisterBlock( blockName, ( name ) => CreateEntityBlockInstance( entityName ) );
            }
        }

        /// <summary>
        /// Factory method to return a new block for the specified Entity.
        /// </summary>
        /// <param name="entityName">The name of the entity.</param>
        /// <returns>An new instance that will handle the block request.</returns>
        private static RockEntityModifyBlock CreateEntityBlockInstance( string entityName )
        {
            // Return a block having a tag name corresponding to the entity name.
            return new RockEntityModifyBlock
            {
                SourceElementName = entityName,
                _entityName = entityName
            };
        }

        #endregion

        #region ILavaSecured

        /// <inheritdoc/>
        public string RequiredPermissionKey => "RockEntityModify";

        #endregion
    }
}
