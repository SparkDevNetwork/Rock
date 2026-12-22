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

#if REVIEW_NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Web.Configuration;

using Rock.Enums.Configuration;

namespace Rock.Configuration
{
    /// <summary>
    /// The WebForms implementation of <see cref="InitializationSettings"/>.
    /// </summary>
    internal class WebFormsInitializationSettings : InitializationSettings
    {
        /// <summary>
        /// Creates a new <see cref="WebFormsInitializationSettings"/> instance
        /// and loads all the settings from the web.config file. Use this for
        /// an instance that will be edited and saved.
        /// </summary>
        /// <param name="connectionStringProvider">The provider of the connection strings.</param>
        public WebFormsInitializationSettings( IConnectionStringProvider connectionStringProvider )
            : this( connectionStringProvider, false )
        {
        }

        /// <summary>
        /// Creates a new <see cref="WebFormsInitializationSettings"/> instance
        /// and loads all the settings.
        /// </summary>
        /// <param name="connectionStringProvider">The provider of the connection strings.</param>
        /// <param name="isForRunningApplication"><c>true</c> to load the values the application is running with; <c>false</c> to load the values in the web.config file so they can be edited and saved.</param>
        internal WebFormsInitializationSettings( IConnectionStringProvider connectionStringProvider, bool isForRunningApplication )
            : base( connectionStringProvider )
        {
            var getValue = isForRunningApplication
                ? key => ConfigurationManager.AppSettings[key]
                : GetFileValueReader();

            IsRunScheduledJobsEnabled = getValue( "RunJobsInIISContext" )?.AsBoolean() ?? false;
            OrganizationTimeZone = getValue( "OrgTimeZone" )?.ToStringSafe();
            PasswordKey = getValue( "PasswordKey" )?.ToStringSafe();
            DataEncryptionKey = getValue( "DataEncryptionKey" )?.ToStringSafe();
            RockStoreUrl = getValue( "RockStoreUrl" )?.ToStringSafe();
            IsDuplicateGroupMemberRoleAllowed = getValue( "AllowDuplicateGroupMembers" )?.AsBoolean() ?? false;
            IsCacheStatisticsEnabled = getValue( "CacheManagerEnableStatistics" )?.AsBoolean() ?? false;
            ObservabilityServiceName = getValue( "ObservabilityServiceName" )?.ToStringSafe();
            AzureSignalREndpoint = getValue( "AzureSignalREndpoint" )?.ToStringSafe();
            AzureSignalRAccessKey = getValue( "AzureSignalRAccessKey" )?.ToStringSafe();
            SparkApiUrl = getValue( "SparkApiUrl" )?.ToStringSafe();
            NodeName = getValue( "NodeName" )?.ToStringSafe();
            DeploymentEnvironment = getValue( "DeploymentEnvironment" )?.ConvertToEnumOrNull<DeploymentEnvironment>() ?? DeploymentEnvironment.Production;

            OldPasswordKeys = GetNumberedValues( getValue, "OldPasswordKey" );
            OldDataEncryptionKeys = GetNumberedValues( getValue, "OldDataEncryptionKey" );
        }

        /// <summary>
        /// Gets the function that reads a setting from the web.config file.
        /// </summary>
        /// <returns>A function that returns the setting value for a key, or <c>null</c> if it is not in the file.</returns>
        private static Func<string, string> GetFileValueReader()
        {
            /*
                12/22/26 - CLAUDE

                A host can override app settings while the application runs
                without changing web.config. ConfigurationManager has those
                values but the file does not. The running application should
                use them, but an instance that will be saved must not, because
                Save() writes every value that differs from the file. That
                would write the overrides, including the password and
                encryption keys, into web.config.

                Reason: Keep host overrides out of the saved web.config.
            */
            try
            {
                var configuration = WebConfigurationManager.OpenWebConfiguration( "~" );

                return key => configuration.AppSettings.Settings[key]?.Value;
            }
            catch ( ArgumentException )
            {
                // If we are not operating in a web environment, this exception
                // gets thrown.
                return key => ConfigurationManager.AppSettings[key];
            }
        }

        /// <inheritdoc/>
        public override void Save()
        {
            var rockWebConfig = WebConfigurationManager.OpenWebConfiguration( "~" );
            var settings = rockWebConfig.AppSettings.Settings;
            var webConfigModified = false;

            // Use |= as a bitwise or so that SetValue gets called regardless
            // of the value in modified variable.
            webConfigModified |= SetValue( settings, "RunJobsInIISContext", IsRunScheduledJobsEnabled );
            webConfigModified |= SetValue( settings, "OrgTimeZone", OrganizationTimeZone );
            webConfigModified |= SetValue( settings, "PasswordKey", PasswordKey );
            webConfigModified |= SetValue( settings, "DataEncryptionKey", DataEncryptionKey );
            webConfigModified |= SetValue( settings, "RockStoreUrl", RockStoreUrl );
            webConfigModified |= SetValue( settings, "AllowDuplicateGroupMembers", IsDuplicateGroupMemberRoleAllowed );
            webConfigModified |= SetValue( settings, "CacheManagerEnableStatistics", IsCacheStatisticsEnabled );
            webConfigModified |= SetValue( settings, "ObservabilityServiceName", ObservabilityServiceName );
            webConfigModified |= SetValue( settings, "AzureSignalREndpoint", AzureSignalREndpoint );
            webConfigModified |= SetValue( settings, "AzureSignalRAccessKey", AzureSignalRAccessKey );
            webConfigModified |= SetValue( settings, "SparkApiUrl", SparkApiUrl );
            webConfigModified |= SetValue( settings, "NodeName", NodeName );

            // Note: Updating connection strings is not currently supported.

            // Only save if any value actually changed. Otherwise we might
            // trigger a restart when we shouldn't.
            if ( webConfigModified )
            {
                rockWebConfig.Save();
            }
        }

        /// <summary>
        /// Updates or adds the key and value to the settings collection.
        /// </summary>
        /// <param name="settings">The settings to be modified.</param>
        /// <param name="key">The key to add or update.</param>
        /// <param name="value">The value.</param>
        /// <returns><c>true</c> if any change was actually made; otherwise <c>false</c>.</returns>
        private bool SetValue( KeyValueConfigurationCollection settings, string key, string value )
        {
            if ( settings[key] == null )
            {
                // If the key does not already exist in the app settings and the
                // new value is null or empty then we can skip it. This keeps us
                // from polluting a stock web.config with extra values that are
                // just empty.
                if ( !value.IsNullOrWhiteSpace() )
                {
                    settings.Add( key, value );

                    return true;
                }
            }
            else
            {
                if ( settings[key].Value != value )
                {
                    settings[key].Value = value;

                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Updates or adds the key and value to the settings collection.
        /// </summary>
        /// <param name="settings">The settings to be modified.</param>
        /// <param name="key">The key to add or update.</param>
        /// <param name="value">The value.</param>
        /// <returns><c>true</c> if any change was actually made; otherwise <c>false</c>.</returns>
        private bool SetValue( KeyValueConfigurationCollection settings, string key, bool value )
        {
            if ( settings[key] == null )
            {
                // If the key does not already exist in the app settings and the
                // new value is false then we can skip it. This keeps us from
                // polluting a stock web.config with extra values that are
                // just empty.
                if ( value )
                {
                    settings.Add( key, value.ToString() );

                    return true;
                }
            }
            else
            {
                if ( settings[key].Value.AsBoolean() != value )
                {
                    settings[key].Value = value.ToString();

                    return true;
                }
            }

            return false;
        }
    }
}
#endif
