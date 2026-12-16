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
using System.Linq;

using Microsoft.Extensions.Logging;

using Rock.AI.Provider;
using Rock.Data;
using Rock.Logging;
using Rock.Model;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Utility
{
    /// <summary>
    /// Encrypts secret attribute values that were saved as plain text before
    /// their attribute became an encrypted text field. Safe to run on every
    /// start: values that are already encrypted are left alone.
    /// </summary>
    internal static class SecretAttributeEncryptor
    {
        /// <summary>
        /// Encrypts the plain text values of every registered secret attribute.
        /// Does nothing when no data encryption key is configured.
        /// </summary>
        internal static void EncryptAll()
        {
            if ( !Encryption.TryEncryptString( "x", out _ ) )
            {
                return;
            }

            using ( var rockContext = new RockContext() )
            {
                EncryptRegisteredAttributes( rockContext );
            }
        }

        /// <summary>
        /// Encrypts the values of each registered secret attribute. Add new
        /// secret attributes here.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        private static void EncryptRegisteredAttributes( RockContext rockContext )
        {
            EncryptComponentAttribute( "Rock.Communication.Transport.MailgunHttp", "APIKey", rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.MailgunHttp", "HTTPWebhookSigningKey", rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.Twilio", Rock.SystemKey.TwilioAttributeKey.AuthToken, rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.Firebase", "ServerKey", rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.Firebase", "ServiceAccountJson", rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.RockMobilePush", "ServerKey", rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.RockMobilePush", "ServiceAccountJson", rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.SMTP", "Password", rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.MandrillSmtp", "Password", rockContext );
            EncryptComponentAttribute( "Rock.Security.Authentication.Auth0.Auth0Authentication", "ClientSecret", rockContext );
            EncryptComponentAttribute( "Rock.Communication.Transport.SendGridHttp", "APIKey", rockContext );
            EncryptComponentAttribute( "Rock.Address.SmartyStreets", "AuthToken", rockContext );
            EncryptComponentAttribute( "Rock.Address.SmartyStreetsInternational", "AuthToken", rockContext );
            EncryptComponentAttribute( "Rock.IpAddress.IpRegistry", "APIKey", rockContext );
            EncryptComponentAttribute( "Rock.Storage.Provider.AzureBlobStorage", "AccountKey", rockContext );
            EncryptComponentAttribute( "Rock.UniversalSearch.IndexComponents.Elasticsearch", "Password", rockContext );
            EncryptQualifiedAttribute( "Rock.Model.AssetStorageProvider", "EntityTypeId", EntityTypeCache.Get( "Rock.Storage.AssetStorage.AmazonS3Component", false, rockContext )?.Id.ToString(), "AWSSecretKey", rockContext );
            EncryptQualifiedAttribute( "Rock.Model.FinancialGateway", "EntityTypeId", EntityTypeCache.Get( "Rock.NMI.Gateway", false, rockContext )?.Id.ToString(), "SecurityKey", rockContext );
            EncryptQualifiedAttribute( "Rock.Model.FinancialGateway", "EntityTypeId", EntityTypeCache.Get( "Rock.NMI.Gateway", false, rockContext )?.Id.ToString(), "AdminPassword", rockContext );
            EncryptQualifiedAttribute( "Rock.Model.FinancialGateway", "EntityTypeId", EntityTypeCache.Get( "Rock.PayFlowPro.Gateway", false, rockContext )?.Id.ToString(), "Password", rockContext );
            EncryptQualifiedAttribute( "Rock.Model.ServiceJob", "Class", "Rock.Jobs.IndexRockSite", "Password", rockContext );
            EncryptAttribute( Rock.SystemGuid.Attribute.DEFINED_TYPE_POWERBI_ACCOUNTS_CLIENT_SECRET.AsGuid(), rockContext );
            EncryptAttribute( Rock.SystemGuid.Attribute.DEFINED_TYPE_POWERBI_ACCOUNTS_ACCESS_TOKEN.AsGuid(), rockContext );
            EncryptAttribute( Rock.SystemGuid.Attribute.DEFINED_TYPE_POWERBI_ACCOUNTS_REFRESH_TOKEN.AsGuid(), rockContext );
            EncryptSystemSetting( Rock.SystemKey.SystemSetting.OBSERVABILITY_ENDPOINT_HEADERS );
            EncryptGlobalAttribute( "GoogleApiKeyServer" );
        }

        /// <summary>
        /// Encrypts the plain text values of a component attribute. A failure
        /// is logged and does not stop the other attributes.
        /// </summary>
        /// <param name="componentTypeName">The full name of the component's entity type.</param>
        /// <param name="attributeKey">The attribute key.</param>
        /// <param name="rockContext">The rock context.</param>
        private static void EncryptComponentAttribute( string componentTypeName, string attributeKey, RockContext rockContext )
        {
            try
            {
                var entityType = EntityTypeCache.Get( componentTypeName, false, rockContext );
                if ( entityType == null )
                {
                    return;
                }

                var attributeIds = new AttributeService( rockContext )
                    .Get( entityType.Id, null, null )
                    .Where( a => a.Key == attributeKey )
                    .Select( a => a.Id )
                    .ToList();

                foreach ( var attributeId in attributeIds )
                {
                    EncryptAttributeValues( attributeId, rockContext );
                }
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        /// <summary>
        /// Encrypts the plain text values of an entity attribute that is
        /// limited by a qualifier, such as the attributes of one job class.
        /// A failure is logged and does not stop the other attributes.
        /// </summary>
        /// <param name="entityTypeName">The full name of the entity type the attribute belongs to.</param>
        /// <param name="qualifierColumn">The entity type qualifier column.</param>
        /// <param name="qualifierValue">The entity type qualifier value. Nothing is done when empty.</param>
        /// <param name="attributeKey">The attribute key.</param>
        /// <param name="rockContext">The rock context.</param>
        private static void EncryptQualifiedAttribute( string entityTypeName, string qualifierColumn, string qualifierValue, string attributeKey, RockContext rockContext )
        {
            try
            {
                var entityType = EntityTypeCache.Get( entityTypeName, false, rockContext );
                if ( entityType == null || qualifierValue.IsNullOrWhiteSpace() )
                {
                    return;
                }

                var attributeIds = new AttributeService( rockContext )
                    .Get( entityType.Id, qualifierColumn, qualifierValue )
                    .Where( a => a.Key == attributeKey )
                    .Select( a => a.Id )
                    .ToList();

                foreach ( var attributeId in attributeIds )
                {
                    EncryptAttributeValues( attributeId, rockContext );
                }
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        /// <summary>
        /// Encrypts the plain text values of the attribute with the given
        /// unique identifier. A failure is logged and does not stop the other
        /// attributes.
        /// </summary>
        /// <param name="attributeGuid">The attribute unique identifier.</param>
        /// <param name="rockContext">The rock context.</param>
        private static void EncryptAttribute( Guid attributeGuid, RockContext rockContext )
        {
            try
            {
                var attributeId = AttributeCache.GetId( attributeGuid );
                if ( !attributeId.HasValue )
                {
                    return;
                }

                EncryptAttributeValues( attributeId.Value, rockContext );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        /// <summary>
        /// Encrypts the system setting when it holds a plain text value. A
        /// failure is logged and does not stop the other settings.
        /// </summary>
        /// <param name="settingKey">The system setting key.</param>
        private static void EncryptSystemSetting( string settingKey )
        {
            try
            {
                var storedValue = Rock.Web.SystemSettings.GetValue( settingKey );
                if ( !ShouldEncrypt( storedValue, $"system setting {settingKey}" ) )
                {
                    return;
                }

                Rock.Web.SystemSettings.SetValue( settingKey, Encryption.EncryptString( storedValue ) );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        /// <summary>
        /// Encrypts the global attribute when it holds a plain text value. A
        /// failure is logged and does not stop the other attributes.
        /// </summary>
        /// <param name="attributeKey">The global attribute key.</param>
        private static void EncryptGlobalAttribute( string attributeKey )
        {
            try
            {
                var globalAttributes = GlobalAttributesCache.Get();
                var storedValue = globalAttributes.GetValue( attributeKey );
                if ( !ShouldEncrypt( storedValue, $"global attribute {attributeKey}" ) )
                {
                    return;
                }

                globalAttributes.SetValue( attributeKey, Encryption.EncryptString( storedValue ), true );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        /// <summary>
        /// Determines whether a stored value is plain text that should be
        /// encrypted. A value that looks encrypted but does not decrypt was
        /// most likely encrypted with a key this server lacks; it is logged and
        /// skipped, because encrypting it again would wrap it twice and lose it.
        /// </summary>
        /// <param name="storedValue">The stored value.</param>
        /// <param name="description">Names where the value is stored, for the log. Never the value itself.</param>
        /// <returns><c>true</c> if the value should be encrypted; otherwise <c>false</c>.</returns>
        private static bool ShouldEncrypt( string storedValue, string description )
        {
            if ( storedValue.IsNullOrWhiteSpace() || Encryption.DecryptString( storedValue ) != null )
            {
                return false;
            }

            if ( AIProviderContainer.IsRockCiphertextShape( storedValue ) )
            {
                var message = $"Skipped encrypting the value of {description} because it looks encrypted but could not be decrypted. Check the DataEncryptionKey and OldDataEncryptionKeys settings.";

                RockLogger.LoggerFactory.CreateLogger( typeof( SecretAttributeEncryptor ).FullName ).LogWarning( message );
                ExceptionLogService.LogException( new Exception( message ) );
                return false;
            }

            return true;
        }

        /// <summary>
        /// Encrypts every plain text value of the attribute.
        /// </summary>
        /// <param name="attributeId">The attribute identifier.</param>
        /// <param name="rockContext">The rock context.</param>
        private static void EncryptAttributeValues( int attributeId, RockContext rockContext )
        {
            var attribute = AttributeCache.Get( attributeId );
            var attributeValues = new AttributeValueService( rockContext )
                .Queryable()
                .Where( av => av.AttributeId == attributeId
                    && av.EntityId.HasValue
                    && av.Value != null
                    && av.Value != string.Empty )
                .Select( av => new
                {
                    EntityId = av.EntityId.Value,
                    av.Value
                } )
                .ToList();

            foreach ( var attributeValue in attributeValues )
            {
                if ( !ShouldEncrypt( attributeValue.Value, $"attribute {attributeId} for entity {attributeValue.EntityId}" ) )
                {
                    continue;
                }

                // Skip a value that changed since it was read, so a value
                // saved at the same moment is not overwritten.
                var currentValue = new AttributeValueService( rockContext )
                    .Queryable()
                    .Where( av => av.AttributeId == attributeId
                        && av.EntityId == attributeValue.EntityId )
                    .Select( av => av.Value )
                    .FirstOrDefault();

                if ( currentValue != attributeValue.Value )
                {
                    continue;
                }

                Rock.Attribute.Helper.SaveAttributeValue( attributeValue.EntityId,
                    attribute,
                    Encryption.EncryptString( attributeValue.Value ),
                    rockContext );
            }
        }
    }
}
