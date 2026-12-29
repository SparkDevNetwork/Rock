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

using System.ComponentModel;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Utilities;
using Rock.Configuration;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CommunicationSkill
{
    #region Tool(s)

    /// <summary>
    /// Adds a communication template or updates an existing one, including its
    /// email, SMS, and push message content.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This tool was named UpdateCommunicationTemplate before it could create
    /// templates or change their content. It keeps the same tool Guid, so agents
    /// that already had it turned on keep it.
    /// </para>
    /// <para>
    /// New templates are always NextGen templates. An update never changes a
    /// template's version, the same as the Communication Template Detail block.
    /// System templates can be read but never changed here.
    /// </para>
    /// </remarks>
    [Description( "Adds a new communication template or updates an existing one: its metadata and addressing (name, category, active state, from/reply-to/cc/bcc, and the SMS from number) and its content (subject, email content, SMS message, push title, and push message). New templates are NextGen templates. System templates cannot be changed." )]
    [AgentToolPreamble( "Saving the communication template." )]
    [AgentUsage( "name is required when adding. Supplying communicationTemplateIdKey updates that template and leaves any parameter you omit unchanged." )]
    [AgentUsage( "To edit existing email content, read it with GetCommunicationTemplateEmailContent and save it in the same turn, sending the whole edited body as emailContent and the contentHash you read as expectedContentHash. The email content is not saved to chat history, so on a later turn read it again before editing." )]
    [AgentUsage( "Before you write NextGen template markup, call the CommunityKnowledgeBaseSkill GetTopic tool with the topic key nextgen_email_templates to read its table of contents, then read only the articles you need with GetArticle." )]
    [AgentToolPrerequisite( "Call ListCommunicationTemplates to determine the communicationTemplateIdKey, ListCategories with the CommunicationTemplate entity type for the categoryIdKey, and LookupSystemPhoneNumbers for the smsFromSystemPhoneNumberIdKey." )]
    [AgentToolGuid( "147D8B24-61A7-458B-B6C8-23765F47D1BE" )]
    public AgentToolResult AddOrUpdateCommunicationTemplate(
        [Description( "The template to update. Leave empty to add a new template." )]
        string communicationTemplateIdKey = null,
        string name = null,
        SetOrClear<string> description = null,
        SetOrClear<string> categoryIdKey = null,
        bool? isActive = null,
        SetOrClear<string> fromName = null,
        SetOrClear<string> fromEmail = null,
        SetOrClear<string> replyToEmail = null,
        SetOrClear<string> cc = null,
        SetOrClear<string> bcc = null,
        [Description( "The system phone number SMS is sent from." )]
        SetOrClear<string> smsFromSystemPhoneNumberIdKey = null,
        [Description( "The email subject line, which may contain Lava." )]
        SetOrClear<string> subject = null,
        [Description( "The whole email content (the HTML body), which may contain Lava. Send the whole body when changing it; an omitted body leaves the existing one unchanged." )]
        SetOrClear<string> emailContent = null,
        [Description( "The SMS message text, which may contain Lava." )]
        SetOrClear<string> smsMessage = null,
        [Description( "The push notification title, which may contain Lava." )]
        SetOrClear<string> pushTitle = null,
        [Description( "The push notification message, which may contain Lava." )]
        SetOrClear<string> pushMessage = null,
        [Description( "The contentHash returned when the email content was read. When set, the update is refused if the saved email content changed after it was read. Only used when updating." )]
        string expectedContentHash = null )
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );
        var isNew = communicationTemplateIdKey.IsNullOrWhiteSpace();

        Model.CommunicationTemplate template;

        if ( isNew )
        {
            if ( name.IsNullOrWhiteSpace() )
            {
                return Error( $"{nameof( name )} is required when adding a communication template." );
            }

            // Created through the context rather than with new, so Entity Framework
            // hands back a proxy and can track the navigation properties set later.
#if NET
            template = rockContext.Set<Model.CommunicationTemplate>().CreateProxy();
#else
            template = rockContext.Set<Model.CommunicationTemplate>().Create();
#endif

            // New templates are always NextGen. The version is set only here, never
            // on update, the same as the Communication Template Detail block.
            template.Version = CommunicationTemplateVersion.Beta;
            template.IsActive = true;

            new CommunicationTemplateService( rockContext ).Add( template );
        }
        else
        {
            template = helper.GetRequiredEntity<Model.CommunicationTemplate>( communicationTemplateIdKey );

            if ( template == null )
            {
                return helper.ErrorResult
                    .WithInstructions( $"Call the {nameof( ListCommunicationTemplates )} function to determine the available communication templates." );
            }

            /*
                12/1/2026 - CLAUDE

                The Communication Template Detail block still lets a person edit
                some fields of a system template. This tool refuses every change
                instead, so an agent cannot rename, deactivate, or rewrite a
                template that Rock itself depends on.

                Reason: Agents must not change system communication templates.
            */
            if ( template.IsSystem )
            {
                return Error( "That communication template is a system template and cannot be changed by this tool." );
            }

            if ( !template.IsAuthorized( Authorization.EDIT, AgentRequestContext.CurrentPerson ) )
            {
                return Error( "You are not authorized to edit that communication template." );
            }

            var isContentStale = expectedContentHash.IsNotNullOrWhiteSpace()
                && !EmailContentPager.IsContentHashMatch( template.Message, expectedContentHash );

            if ( isContentStale )
            {
                return Error( "The template's email content changed after it was read, so the update was refused to avoid overwriting those changes." )
                    .WithInstructions( $"Call {nameof( GetCommunicationTemplateEmailContent )} to read the current email content, apply your edit to it, and save again with the new contentHash." );
            }
        }

        // Refuse text that would fail when the template renders. Only values being
        // set in this call are checked, so an untouched field never blocks a save.
        LavaTemplateValidator.ValidateLava( helper, subject );
        LavaTemplateValidator.ValidateLava( helper, emailContent );
        LavaTemplateValidator.ValidateLava( helper, smsMessage );
        LavaTemplateValidator.ValidateLava( helper, pushTitle );
        LavaTemplateValidator.ValidateLava( helper, pushMessage );
        LavaTemplateValidator.ValidateLava( helper, fromName );
        LavaTemplateValidator.ValidateLava( helper, fromEmail );
        LavaTemplateValidator.ValidateLava( helper, replyToEmail );
        LavaTemplateValidator.ValidateLava( helper, cc );
        LavaTemplateValidator.ValidateLava( helper, bcc );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult
                .WithInstructions( "Fix the Lava and save again." );
        }

        helper.UpdateProperty( template, t => t.Name, name );
        helper.UpdateProperty( template, t => t.Description, description );
        helper.UpdateProperty( template, t => t.IsActive, isActive );
        helper.UpdateProperty( template, t => t.FromName, fromName );
        helper.UpdateProperty( template, t => t.FromEmail, fromEmail );
        helper.UpdateProperty( template, t => t.ReplyToEmail, replyToEmail );
        helper.UpdateProperty( template, t => t.CCEmails, cc );
        helper.UpdateProperty( template, t => t.BCCEmails, bcc );
        helper.UpdateProperty( template, t => t.Subject, subject );
        helper.UpdateProperty( template, t => t.Message, emailContent );
        helper.UpdateProperty( template, t => t.SMSMessage, smsMessage );
        helper.UpdateProperty( template, t => t.PushTitle, pushTitle );
        helper.UpdateProperty( template, t => t.PushMessage, pushMessage );
        var originalCategoryId = template.CategoryId;

        helper.UpdateNavigationProperty( template, t => t.Category, categoryIdKey, checkSecurity: true );

        // A new category must be a communication template category that the
        // person can edit, so a template cannot be filed under another entity
        // type's category or moved into a category the person cannot edit.
        if ( template.CategoryId.HasValue && template.CategoryId != originalCategoryId )
        {
            var newCategory = template.Category;

            if ( newCategory == null || newCategory.EntityTypeId != EntityTypeCache.GetId<Model.CommunicationTemplate>() )
            {
                helper.AddError( "The categoryIdKey is not a communication template category." );
            }
            else if ( !newCategory.IsAuthorized( Authorization.EDIT, AgentRequestContext.CurrentPerson ) )
            {
                helper.AddError( $"You do not have permission to edit the category '{newCategory.Name}'." );
            }
        }

        // The block only offers SMS numbers the person can view, so check VIEW here too.
        helper.UpdateNavigationProperty( template, t => t.SmsFromSystemPhoneNumber, smsFromSystemPhoneNumberIdKey, checkSecurity: true );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult
                .WithInstructions( $"Call the ListCategories function with the CommunicationTemplate entity type, or the {nameof( LookupSystemPhoneNumbers )} function, to determine valid values." );
        }

        /*
            12/1/2026 - CLAUDE

            Check EDIT again on the template as it will be saved. For a new
            template this is the only check, and it resolves to the category or
            the default template security, so a person who cannot edit templates
            cannot create one. For an update it refuses a save the person can no
            longer edit after the change, because a template with no rules of
            its own takes its security from its category. The category itself
            is checked for EDIT above, the same as the Communication Template
            Detail block, so this check only catches what that one cannot.

            Reason: Match the block's create and category rules.
        */
        if ( !template.IsAuthorized( Authorization.EDIT, AgentRequestContext.CurrentPerson ) )
        {
            return Error( isNew
                ? "You are not authorized to add a communication template here."
                : "You are not authorized to edit a communication template in that category." );
        }

        if ( !template.IsValid )
        {
            helper.AddError( template.ValidationResults.Select( r => r.ErrorMessage ).FirstOrDefault() ?? "The communication template could not be saved." );

            return helper.ErrorResult;
        }

        helper.SaveChangesIfNoErrors();

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        var result = CreateCommunicationTemplateDetailResult( template, rockContext );

        return Success( result )
            .WithInstructions( isNew
                ? "The communication template has been created."
                : "The communication template has been updated." )
            .WithHistoryContent( new KeyNameResult( template.Id, template.Guid, template.Name ) );
    }

    #endregion
}
