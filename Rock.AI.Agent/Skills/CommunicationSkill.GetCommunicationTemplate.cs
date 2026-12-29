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

using System.ComponentModel;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.CommunicationSkill;
using Rock.Data;
using Rock.SystemGuid;
using Rock.Web.Cache;

#if NET
using CommunicationTemplateVersion = Rock.Enums.Communication.CommunicationTemplateVersion;
#else
using CommunicationTemplateVersion = Rock.Model.CommunicationTemplateVersion;
#endif

namespace Rock.AI.Agent.Skills;

internal sealed partial class CommunicationSkill
{
    #region Tool(s)

    /// <summary>
    /// Gets a single communication template in full detail.
    /// </summary>
    /// <remarks>
    /// This is the cheap metadata read. The email message body is not returned,
    /// only its length, because it can be large. The SMS and push text are small,
    /// so they are returned in full. The body is read in pages with
    /// <see cref="GetCommunicationTemplateEmailContent"/>.
    /// </remarks>
    [Description( "Gets a single communication template in full detail, including its SMS and push message text. The email content is not returned, only its length; call GetCommunicationTemplateEmailContent to read it." )]
    [AgentPurpose( "Retrieves the settings of one communication template." )]
    [AgentToolPrerequisite( "Call ListCommunicationTemplates to determine the communicationTemplateIdKey." )]
    [AgentToolGuid( "702660D9-B56E-45BA-9415-0EA764CFBA91" )]
    public AgentToolResult GetCommunicationTemplate( string communicationTemplateIdKey )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );

        var template = helper.GetRequiredEntity<Model.CommunicationTemplate>( communicationTemplateIdKey );

        if ( template == null )
        {
            return helper.ErrorResult
                .WithInstructions( "Call the ListCommunicationTemplates function to determine the available communication templates." );
        }

        var result = CreateCommunicationTemplateDetailResult( template, AgentRequestContext.RockContext );

        if ( !result.Sanitize( AgentRequestContext ) )
        {
            return Error( "You do not have permission to view this communication template." );
        }

        return Success( result )
            .WithHistoryContent( new KeyNameResult( template.Id, template.Guid, template.Name ) );
    }

    #endregion

    #region Shared Helpers

    /// <summary>
    /// Creates the detail result for a communication template. Used by the tools
    /// that read and save templates so both return the same shape.
    /// </summary>
    /// <param name="template">The communication template.</param>
    /// <param name="rockContext">The context used to load the category from cache.</param>
    /// <returns>The detail result, with the email body's length but not the body.</returns>
    private static CommunicationTemplateDetailResult CreateCommunicationTemplateDetailResult( Model.CommunicationTemplate template, RockContext rockContext )
    {
        var category = template.CategoryId.HasValue
            ? CategoryCache.Get( template.CategoryId.Value, rockContext )
            : null;

        var smsFromNumber = template.SmsFromSystemPhoneNumberId.HasValue
            ? SystemPhoneNumberCache.Get( template.SmsFromSystemPhoneNumberId.Value )
            : null;

        return new CommunicationTemplateDetailResult
        {
            Id = template.Id,
            Guid = template.Guid,
            Name = template.Name,
            Description = template.Description,
            Category = KeyNameResult.FromCache( category ),
            IsActive = template.IsActive,
            IsSystem = template.IsSystem,
            IsNextGenTemplate = template.Version == CommunicationTemplateVersion.Beta,
            Subject = template.Subject,
            FromName = template.FromName,
            FromEmail = template.FromEmail,
            ReplyToEmail = template.ReplyToEmail,
            Cc = template.CCEmails,
            Bcc = template.BCCEmails,
            HasSmsMessage = template.SMSMessage.IsNotNullOrWhiteSpace(),
            SmsMessage = template.SMSMessage,
            SmsFromSystemPhoneNumber = KeyNameResult.FromCache( smsFromNumber ),
            HasPushMessage = template.PushMessage.IsNotNullOrWhiteSpace(),
            PushTitle = template.PushTitle,
            PushMessage = template.PushMessage,

            // The length rather than the body. The body can be large, so it is
            // read in pages with GetCommunicationTemplateEmailContent.
            MessageLength = template.Message?.Length ?? 0
        };
    }

    #endregion
}
