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

using Rock.Data;
using Rock.Extension;
using Rock.Model;
using Rock.Net;
using Rock.Web.Cache;

namespace Rock.Workflow
{
    /// <summary>
    /// Base class for components that perform actions for a workflow
    /// </summary>
    public abstract class ActionComponent : Component
    {
        /// <summary>
        /// Gets the attribute value defaults.
        /// </summary>
        /// <value>
        /// The attribute defaults.
        /// </value>
        public override Dictionary<string, string> AttributeValueDefaults
        {
            get
            {
                var defaults = new Dictionary<string, string>();
                defaults.Add( "Active", "True" );
                defaults.Add( "Order", "0" );
                return defaults;
            }
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ActionComponent" /> class.
        /// </summary>
        public ActionComponent() : base( false )
        {
        }

        /// <summary>
        /// Executes the action.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="action">The workflow action.</param>
        /// <param name="entity">The entity.</param>
        /// <param name="errorMessages">The error messages.</param>
        /// <returns></returns>
        public abstract Boolean Execute( RockContext rockContext, WorkflowAction action, Object entity, out List<string> errorMessages );

        /// <summary>
        /// Use GetAttributeValue( WorkflowAction action, string key) instead.  Workflow action attribute values are 
        /// specific to the action instance (rather than global).  This method will throw an exception
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns></returns>
        /// <exception cref="System.Exception">Workflow Action attributes are saved specific to the current action, which requires that the current action is included in order to load or retrieve values.  Use the GetAttributeValue( WorkflowAction action, string key ) method instead.</exception>
        public override string GetAttributeValue( string key )
        {
            throw new Exception( "Workflow Action attributes are saved specific to the current action, which requires that the current action is included in order to load or retrieve values.  Use the GetAttributeValue( WorkflowAction action, string key ) method instead." );
        }

        /// <summary>
        /// Always returns 0.  (Ordering of actions is configured through the workflow admin and stored as property of WorkflowActionType)
        /// </summary>
        /// <value>
        /// The order.
        /// </value>
        public override int Order
        {
            get
            {
                return 0;
            }
        }

        /// <summary>
        /// Always returns true.  (Activating of actions is configured through the workflow admin and stored as a WorkflowActionType)
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is active; otherwise, <c>false</c>.
        /// </value>
        public override bool IsActive
        {
            get
            {
                return true; ;
            }
        }

        /// <summary>
        /// Gets the attribute value for the action
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="key">The key.</param>
        /// <returns></returns>
        protected string GetAttributeValue( WorkflowAction action, string key )
        {
            return GetAttributeValue( action, key, false );
        }

        /// <summary>
        /// Gets a model from the attribute value, which should be the GUID
        /// </summary>
        /// <typeparam name="T">The entity, like FinancialAccount or Group</typeparam>
        /// <param name="action">The action</param>
        /// <param name="key">The key</param>
        /// <param name="checkWorkflowAttributeValue">if set to <c>true</c> and the returned value is a guid, check to see if the workflow 
        /// or activity contains an attribute with that guid. This is useful when using the WorkflowTextOrAttribute field types to get the 
        /// actual value or workflow value.</param>
        /// <param name="rockContext">The context</param>
        /// <returns>The model if it can be resolved or null</returns>
        protected T GetEntityFromAttributeValue<T>( WorkflowAction action, string key, bool checkWorkflowAttributeValue, RockContext rockContext ) where T : Entity<T>, new()
        {
            var modelGuid = GetAttributeValue( action, key, checkWorkflowAttributeValue ).AsGuid();

            if ( modelGuid.IsEmpty() )
            {
                return default( T );
            }

            return new Service<T>( rockContext ).Get( modelGuid );
        }

        /// <summary>
        /// Gets a person from the attribute value, which should be the alias GUID
        /// </summary>
        /// <param name="action">The action</param>
        /// <param name="key">The key</param>
        /// <param name="checkWorkflowAttributeValue">if set to <c>true</c> and the returned value is a guid, check to see if the workflow 
        /// or activity contains an attribute with that guid. This is useful when using the WorkflowTextOrAttribute field types to get the 
        /// actual value or workflow value.</param>
        /// <param name="rockContext">The context</param>
        /// <returns>The person if it can be resolved or null</returns>
        protected Person GetPersonFromAttributeValue( WorkflowAction action, string key, bool checkWorkflowAttributeValue, RockContext rockContext )
        {
            var personAlias = GetEntityFromAttributeValue<PersonAlias>( action, key, checkWorkflowAttributeValue, rockContext );
            return personAlias == null ? ( Person ) null : personAlias.Person;
        }

        /// <summary>
        /// Gets the attribute value.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="key">The key.</param>
        /// <param name="checkWorkflowAttributeValue">if set to <c>true</c> and the returned value is a guid, check to see if the workflow 
        /// or activity contains an attribute with that guid. This is useful when using the WorkflowTextOrAttribute field types to get the 
        /// actual value or workflow value.</param>
        /// <returns></returns>
        protected string GetAttributeValue( WorkflowAction action, string key, bool checkWorkflowAttributeValue )
        {
            string value = GetActionAttributeValue( action, key );
            if ( checkWorkflowAttributeValue && TryGetReferencedWorkflowAttributeValue( action, value, out var attributeValue ) )
            {
                return attributeValue;
            }

            return value;
        }

        /// <summary>
        /// Gets the value of a WorkflowTextOrAttribute setting with Lava run only in text typed
        /// into the action. When the setting names a workflow or activity attribute, that
        /// attribute's value is returned exactly as it is held and never resolved.
        /// </summary>
        /// <param name="action">The workflow action.</param>
        /// <param name="key">The attribute key.</param>
        /// <param name="mergeFields">The merge fields the typed text is resolved with.</param>
        /// <returns>The typed text resolved, or the attribute's value as it is held.</returns>
        /// <remarks>
        /// Typed text is the administrator's own template. An attribute's value can hold text from
        /// outside the organization, such as a webhook payload or a message someone wrote, and
        /// Lava filters need no enabled command to read records or create login tokens, so that
        /// value is data. Typed text that wants it uses {{ Workflow | Attribute:'Key' }}, which
        /// writes the attribute's formatted value once without running it, except that an attribute
        /// of a Lava field type renders its Lava when it is formatted.
        /// </remarks>
        internal string GetTextOrAttributeValueWithLavaInTextOnly( WorkflowAction action, string key, Dictionary<string, object> mergeFields )
        {
            var setting = GetActionAttributeValue( action, key );
            if ( TryGetReferencedWorkflowAttributeValue( action, setting, out var attributeValue ) )
            {
                return attributeValue;
            }

            return setting.ResolveMergeFields( mergeFields );
        }

        /// <summary>
        /// Reads the workflow or activity attribute a setting names by its Guid, decrypting an
        /// encrypted text or SSN value.
        /// </summary>
        /// <param name="action">The workflow action.</param>
        /// <param name="setting">The action's setting, which may be an attribute's Guid.</param>
        /// <param name="value">The attribute's value when the setting names one.</param>
        /// <returns><c>true</c> if the setting names an attribute; otherwise <c>false</c>.</returns>
        private static bool TryGetReferencedWorkflowAttributeValue( WorkflowAction action, string setting, out string value )
        {
            value = null;

            Guid? attributeGuid = setting.AsGuidOrNull();
            if ( !attributeGuid.HasValue )
            {
                return false;
            }

            var attribute = AttributeCache.Get( attributeGuid.Value );
            if ( attribute == null )
            {
                return false;
            }

            value = action.GetWorkflowAttributeValue( attributeGuid.Value );
            if ( !string.IsNullOrWhiteSpace( value ) )
            {
                if ( attribute.FieldTypeId == FieldTypeCache.Get( SystemGuid.FieldType.ENCRYPTED_TEXT.AsGuid() ).Id )
                {
                    value = Security.Encryption.DecryptString( value );
                }
                else if ( attribute.FieldTypeId == FieldTypeCache.Get( SystemGuid.FieldType.SSN.AsGuid() ).Id )
                {
                    value = Rock.Field.Helper.UnencryptAndCleanSocialSecurityNumber( value );
                }
            }

            return true;
        }

        /// <summary>
        /// Gets the attribute value.
        /// If the Attribute value is a Guid that matches the identifier of an Attribute of the parent Activity or Workflow,
        /// the value of that referenced Attribute is returned instead.
        /// </summary>
        /// <param name="action">The workflow action.</param>
        /// <param name="key">The attribute key.</param>
        /// <returns></returns>
        /// <remarks>
        /// This method is intended to clarify code that would otherwise use the GetAttributeValue with the checkWorkflowAttributeValue flag.
        /// </remarks>
        protected string GetAttributeValueFromWorkflowTextOrAttribute( WorkflowAction action, string key )
        {
            return GetAttributeValue( action, key, checkWorkflowAttributeValue:true );
        }

        /*
            10/26/2026 - MSE

            A text or attribute setting can either hold text the administrator typed or
            select a workflow attribute. The selected attribute's value often comes from
            untrusted input (entry forms, page parameters, webhooks, SMS), so it must be
            used as data. Only text typed into the setting is rendered as Lava. Actions
            should use GetTextOrAttributeValue instead of chaining GetAttributeValue( ...,
            true ) with ResolveMergeFields.

            Reason: Attribute values selected by an action setting must not run as Lava.
        */
        /// <summary>
        /// Determines whether a text or attribute setting selects an attribute. When it does,
        /// GetAttributeValue( action, key, true ) returns that attribute's value instead of
        /// text the administrator typed into the setting.
        /// </summary>
        internal static bool IsAttributeSourcedSetting( WorkflowAction action, string key )
        {
            var attributeGuid = GetActionAttributeValue( action, key ).AsGuidOrNull();
            return attributeGuid.HasValue && AttributeCache.Get( attributeGuid.Value ) != null;
        }

        /// <summary>
        /// Gets the value of a text or attribute setting. Text typed into the setting is
        /// rendered as Lava once. A value read from the selected attribute is data and is
        /// returned without rendering.
        /// </summary>
        internal string GetTextOrAttributeValue( WorkflowAction action, string key, Dictionary<string, object> mergeFields )
        {
            if ( IsAttributeSourcedSetting( action, key ) )
            {
                return GetAttributeValue( action, key, checkWorkflowAttributeValue: true ) ?? string.Empty;
            }

            return GetActionAttributeValue( action, key ).ResolveMergeFields( mergeFields );
        }

        /// <summary>
        /// Splits the delimited email addresses and returns only the valid ones.
        /// Any skipped address is noted in the workflow log.
        /// </summary>
        /// <param name="delimitedEmails">The delimited email addresses.</param>
        /// <param name="recipientTypePrefix">The recipient type prefix used in log entries, for example "CC ".</param>
        /// <param name="action">The action.</param>
        /// <returns>The valid email addresses.</returns>
        internal static List<string> GetValidEmailAddresses( string delimitedEmails, string recipientTypePrefix, WorkflowAction action )
        {
            var validEmails = Rock.Communication.EmailAddressFieldValidator.GetValidEmailAddresses( delimitedEmails, out var hasLavaAddress, out var hasInvalidAddress );

            if ( hasLavaAddress )
            {
                action.AddLogEntry( $"Email was not sent to a {recipientTypePrefix}recipient address that contains Lava.", true );
            }

            if ( hasInvalidAddress )
            {
                action.AddLogEntry( $"Email was not sent to a {recipientTypePrefix}recipient address that is not valid.", true );
            }

            return validEmails;
        }

        /// <summary>
        /// Returns the value, or an empty string if it contains a Lava brace. A
        /// skipped value is noted in the workflow log. Use this for email values
        /// such as From or Reply To that the email transport renders as Lava.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="fieldName">The name of the field used in the log entry.</param>
        /// <param name="action">The action.</param>
        /// <returns>The value, or an empty string.</returns>
        internal static string GetValueWithoutLava( string value, string fieldName, WorkflowAction action )
        {
            if ( Rock.Communication.EmailAddressFieldValidator.ContainsLavaBrace( value ) )
            {
                action.AddLogEntry( $"The {fieldName} value contains Lava and was not used.", true );
                return string.Empty;
            }

            return value;
        }

        /// <summary>
        /// Gets the action attribute value.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="key">The key.</param>
        /// <returns></returns>
        public static string GetActionAttributeValue( WorkflowAction action, string key )
        {
            var actionType = action.ActionTypeCache;

            if ( actionType != null )
            {
                if ( actionType.Attributes == null )
                {
                    // shouldn't happen since actionType is a ModelCache<,> type 
                    return string.Empty;
                }

                var values = actionType.AttributeValues;
                if ( values.ContainsKey( key ) )
                {
                    var keyValues = values[key];
                    if ( keyValues != null )
                    {
                        return keyValues.Value;
                    }
                }

                if ( actionType.Attributes != null &&
                    actionType.Attributes.ContainsKey( key ) )
                {
                    return actionType.Attributes[key].DefaultValue;
                }
            }

            return string.Empty;
        }


        /// <summary>
        /// Sets the workflow attribute value.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        protected AttributeCache SetWorkflowAttributeValue( WorkflowAction action, string key, int? value )
        {
            return SetWorkflowAttributeValue( action, key, value.ToString() );
        }

        /// <summary>
        /// Sets the workflow attribute value.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        protected AttributeCache SetWorkflowAttributeValue( WorkflowAction action, string key, decimal? value )
        {
            return SetWorkflowAttributeValue( action, key, value.ToString() );
        }

        /// <summary>
        /// Sets the workflow attribute value.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        protected AttributeCache SetWorkflowAttributeValue( WorkflowAction action, string key, Guid? value )
        {
            return SetWorkflowAttributeValue( action, key, value.ToString() );
        }

        /*
            02/18/2022 - KA

            SetWorkflowAttributeValue() checks if the Attribute Field Type is an EncryptedTextFieldType
            or an SSNFieldType and encrypts the value before setting it on the activity, there is no 
            need to encrypt the values before calling SetWorkflowAttributeValue().
        */

        /// <summary>
        /// Sets the workflow attribute value. If the attribute field type is an <c>Field.Types.EncryptedTextFieldType</c> the value will be encrypted.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        protected AttributeCache SetWorkflowAttributeValue( WorkflowAction action, string key, string value )
        {
            Guid? attrGuid = GetAttributeValue( action, key ).AsGuidOrNull();
            if ( attrGuid.HasValue )
            {
                return SetWorkflowAttributeValue( action, attrGuid.Value, value );
            }
            return null;
        }

        /// <summary>
        /// Sets the workflow attribute value. If the attribute field type is an <c>Field.Types.EncryptedTextFieldType</c> or <c>Field.Types.SSNFieldType</c> the value will be encrypted.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="guid">The unique identifier.</param>
        /// <param name="value">The value.</param>
        protected AttributeCache SetWorkflowAttributeValue( WorkflowAction action, Guid guid, string value )
        {
            var attr = AttributeCache.Get( guid );
            if ( attr != null )
            {
                if ( attr.FieldType.Guid == SystemGuid.FieldType.ENCRYPTED_TEXT.AsGuid() || attr.FieldType.Guid == SystemGuid.FieldType.SSN.AsGuid() )
                {
                    value = Security.Encryption.EncryptString( value );
                }

                /*
                     7/17/2025 - NA

                     This trims any time component that may be present in the
                     original value because the FieldType only represents a Date.
                     We leave the time component in the string value as "00:00:00"
                     along with the timezone offset so that the value can be interpreted
                     correctly based on localization.

                     Reason: To address issue #6377 by storing only the Date portion of the value.
                */
                if ( attr.FieldType.Guid == SystemGuid.FieldType.DATE.AsGuid() )
                {
                    var dateValue = value.AsDateTime();
                    if ( dateValue != null )
                    {
                        value = dateValue.Value.Date.ToString( "o" );
                    }
                }

                if ( attr.EntityTypeId == new Rock.Model.Workflow().TypeId )
                {
                    action.Activity.Workflow.SetAttributeValue( attr.Key, value );
                }
                else if ( attr.EntityTypeId == new Rock.Model.WorkflowActivity().TypeId )
                {
                    action.Activity.SetAttributeValue( attr.Key, value );
                }
            }

            return attr;
        }

        /// <summary>
        /// Determines whether the attribute stores its values encrypted.
        /// </summary>
        /// <param name="attribute">The attribute to check.</param>
        /// <returns><c>true</c> if the attribute is an Encrypted Text or SSN attribute; otherwise <c>false</c>.</returns>
        internal static bool IsEncryptedStorageField( AttributeCache attribute )
        {
            return attribute != null
                && attribute.FieldType != null
                && ( attribute.FieldType.Field is Field.Types.EncryptedTextFieldType || attribute.FieldType.Field is Field.Types.SSNFieldType );
        }

        /// <summary>
        /// Gets the value to store in the target attribute, encrypted when the attribute stores its values encrypted.
        /// </summary>
        /// <param name="targetAttribute">The attribute the value will be saved to.</param>
        /// <param name="value">The value to store.</param>
        /// <param name="valueIsAlreadyEncrypted"><c>true</c> if <paramref name="value"/> was copied from an Encrypted Text or SSN workflow attribute and is already encrypted.</param>
        /// <returns>The value to save to <paramref name="targetAttribute"/>.</returns>
        internal static string GetStoredAttributeValue( AttributeCache targetAttribute, string value, bool valueIsAlreadyEncrypted = false )
        {
            if ( valueIsAlreadyEncrypted || value.IsNullOrWhiteSpace() || !IsEncryptedStorageField( targetAttribute ) )
            {
                return value;
            }

            return Security.Encryption.EncryptString( value );
        }

        /// <summary>
        /// Gets the text to show for an attribute value in the workflow log or an error message.
        /// </summary>
        /// <param name="attribute">The attribute the value belongs to.</param>
        /// <param name="value">The value.</param>
        /// <returns>The text "(hidden)" when the attribute's field type is sensitive; otherwise <paramref name="value"/>.</returns>
        internal static string GetLoggableAttributeValue( AttributeCache attribute, string value )
        {
            if ( attribute?.FieldType?.Field?.IsSensitive() == true )
            {
                return "(hidden)";
            }

            return value;
        }

        /// <summary>
        /// Resolves the merge fields.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <returns></returns>
        protected Dictionary<string, object> GetMergeFields( WorkflowAction action )
        {
            var mergeFields = Lava.LavaHelper.GetCommonMergeFields( null );
            mergeFields.Add( "Action", action );
            mergeFields.Add( "Activity", action.Activity );
            mergeFields.Add( "Workflow", action.Activity.Workflow );

            return mergeFields;
        }

        /// <summary>
        /// Gets the merge fields that should be used when resolving Lava
        /// templates for the action.
        /// </summary>
        /// <param name="action">The action being processed.</param>
        /// <param name="requestContext">The context that identifies the current request, must not be <c>null</c>.</param>
        /// <returns>A dictionary of merge fields that should be used with the Lava template.</returns>
        protected Dictionary<string, object> GetMergeFields( WorkflowAction action, RockRequestContext requestContext )
        {
            if ( requestContext == null )
            {
                throw new ArgumentNullException( nameof( requestContext ) );
            }

            var mergeFields = requestContext.GetCommonMergeFields();

            mergeFields.Add( "Action", action );
            mergeFields.Add( "Activity", action.Activity );
            mergeFields.Add( "Workflow", action.Activity.Workflow );

            return mergeFields;
        }
    }
}