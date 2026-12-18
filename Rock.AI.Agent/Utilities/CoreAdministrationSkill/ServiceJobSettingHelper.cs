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

using Microsoft.Extensions.Logging;

using Rock.AI.Agent.Classes.Entity;
using Rock.Attribute;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Utilities.CoreAdministrationSkill;

/// <summary>
/// Reads and prepares the setting values of a job, and keeps secret values away
/// from the agent.
/// </summary>
internal static class ServiceJobSettingHelper
{
    /// <summary>
    /// The text shown in place of a secret value.
    /// </summary>
    public const string MaskedValue = "********";

    /// <summary>
    /// Determines whether an attribute holds a secret, such as a password.
    /// </summary>
    /// <param name="attribute">The attribute to check.</param>
    /// <returns><c>true</c> if an agent must never see or set the value.</returns>
    public static bool IsSecret( AttributeCache attribute )
    {
        // This fails closed. When the field type is missing, such as after a plugin
        // is removed, there is no way to know that the value is safe to show.
        var field = attribute?.FieldType?.Field;

        return field == null
            || field.IsSensitive()
            || SensitiveAttributeHelper.IsSensitiveAttribute( attribute );
    }

    /// <summary>
    /// Gets the setting values of a job, with every secret value masked.
    /// </summary>
    /// <param name="job">The job, with its attributes loaded.</param>
    /// <param name="agentRequestContext">The context of the request.</param>
    /// <returns>The setting values.</returns>
    public static List<AttributeValueResult> GetSettingValues( ServiceJob job, AgentRequestContext agentRequestContext )
    {
        // GetAttributeValueResults always checks security on each attribute, so the
        // values are read here. The rule for a public audience is the same.
        var isInternal = agentRequestContext.AudienceType == AudienceType.Internal;
        var settings = job.Attributes.Values
            .Where( a => isInternal || a.IsPublic )
            .Select( a => new AttributeValueResult
            {
                AttributeId = a.Id,
                Value = job.GetAttributeValue( a.Key ),
                Name = a.Name,
                Key = a.Key,
                TextValue = job.GetAttributeTextValue( a.Key )
            } )
            .ToList();

        foreach ( var setting in settings )
        {
            if ( IsSecret( job.Attributes[setting.Key] ) )
            {
                // A blank value stays blank, so the agent can tell that no secret is set.
                setting.Value = setting.Value.IsNullOrWhiteSpace() ? null : MaskedValue;
                setting.TextValue = null;
            }
            else if ( setting.TextValue == setting.Value )
            {
                setting.TextValue = null;
            }
        }

        return settings;
    }

    /// <summary>
    /// Checks the settings an agent supplied and gets the ones to store. Any
    /// problem is added to the helper as an error. No error repeats a value,
    /// because the agent can send a secret.
    /// </summary>
    /// <param name="job">The job, with the attributes of its type loaded.</param>
    /// <param name="settings">The settings the agent supplied.</param>
    /// <param name="helper">The helper that gets the errors.</param>
    /// <param name="rockContext">The context that the job belongs to.</param>
    /// <param name="logger">The logger for a field type that fails.</param>
    /// <returns>The settings to store.</returns>
    public static List<AttributeValueResult> GetStoredSettings( ServiceJob job, List<AttributeValueResult> settings, AgentToolHelper helper, RockContext rockContext, ILogger logger )
    {
        var storedSettings = new List<AttributeValueResult>();

        foreach ( var setting in settings )
        {
            if ( setting?.Key == null || !job.Attributes.TryGetValue( setting.Key, out var attribute ) )
            {
                helper.AddError( $"'{setting?.Key}' is not a setting of this job type." );
                continue;
            }

            /*
                12/17/26 - CLAUDE

                An agent may not set a secret, whatever the value is. To give an agent
                a secret, a person must type it in chat. Rock stores each chat message
                as it was typed, and the AI provider receives it too. The mask and a
                blank value are refused as well, so that an agent cannot replace or
                clear a stored secret by accident.

                Reason: A secret that is typed in chat is no longer a secret.
            */
            if ( IsSecret( attribute ) )
            {
                helper.AddError( $"'{setting.Key}' is a secret, so an agent cannot set it. Leave it out, and have the person enter it on the job's page in Rock. Do not ask for the value in chat." );
                continue;
            }

            var value = setting.Value ?? string.Empty;
            var problem = GetValueProblem( attribute, value, rockContext, logger );

            if ( problem != null )
            {
                helper.AddError( $"The value of '{setting.Key}' {problem}" );
                continue;
            }

            storedSettings.Add( new AttributeValueResult
            {
                Key = setting.Key,
                Value = value
            } );
        }

        return storedSettings;
    }

    /// <summary>
    /// Gets the keys of the required secret settings that have no value. Only a
    /// person can set these, so an agent cannot save the settings of the job.
    /// </summary>
    /// <param name="job">The job, with the attributes of its type loaded.</param>
    /// <returns>The setting keys.</returns>
    public static List<string> GetMissingRequiredSecretKeys( ServiceJob job )
    {
        return job.Attributes.Values
            .Where( a => a.IsRequired && IsSecret( a ) && job.GetAttributeValue( a.Key ).IsNullOrWhiteSpace() )
            .Select( a => a.Key )
            .ToList();
    }

    /// <summary>
    /// Gets what is wrong with the value of a setting.
    /// </summary>
    /// <param name="attribute">The attribute that describes the setting.</param>
    /// <param name="value">The value to check.</param>
    /// <param name="rockContext">The context to read with.</param>
    /// <param name="logger">The logger for a field type that fails.</param>
    /// <returns>The end of a sentence that starts with the name of the setting, or <c>null</c> if no problem was found.</returns>
    private static string GetValueProblem( AttributeCache attribute, string value, RockContext rockContext, ILogger logger )
    {
        try
        {
            // The integer field type returns true for text that is not a number, and
            // only sets the message. So the message is checked too.
            string message = null;
            var isValid = attribute.FieldType?.Field?.IsValid( value, false, out message ) ?? false;

            if ( !isValid || message.IsNotNullOrWhiteSpace() )
            {
                return "is not valid for its field type.";
            }

            if ( ServiceJobSettingLookupHelper.IsMissingItem( attribute, value, rockContext ) )
            {
                return "does not match an existing item. If the setting takes a list, every item in it must exist.";
            }
        }
        catch ( Exception ex )
        {
            // The field type can come from a plugin. When it cannot check the value, the
            // value is accepted, so that the plugin job keeps working. The exception itself
            // is not logged, because its text can repeat the value.
            logger.LogWarning( "The value of the job setting {SettingKey} was not checked, because its field type failed with {ExceptionType}.", attribute.Key, ex.GetType().FullName );
        }

        return null;
    }
}
