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
using Rock.AI.Agent.Classes;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.AI.Agent.Utilities;
using Rock.Configuration;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CoreAdministrationSkill
{
    #region Tool(s)

    /// <summary>
    /// Adds a system communication template or updates an existing one.
    /// </summary>
    /// <remarks>
    /// An existing template's settings are read with <see cref="GetSystemCommunication"/>,
    /// and its body is read in pages with <see cref="GetSystemCommunicationEmailContent"/>.
    /// Send the whole body when changing it, because an omitted body leaves the
    /// existing one unchanged rather than clearing it. Every Lava field being set
    /// is parsed first, and the save is refused if any of them does not parse.
    /// </remarks>
    [Description( "Adds a new system communication template or updates an existing one. These are the templates used by workflow actions and other features to send email, SMS, or push messages." )]
    [AgentUsage( "title is required when adding. Supplying systemCommunicationIdKey updates that template and leaves any parameter you omit unchanged." )]
    [AgentUsage( "To edit an existing body, read it with GetSystemCommunicationEmailContent and save it in the same turn, sending the whole edited body as body and the contentHash you read as expectedContentHash. The body is not saved to chat history, so on a later turn read it again before editing." )]
    [AgentUsage( "Before you write a new email body or change its layout, call the CommunityKnowledgeBaseSkill GetArticle tool with articleKey email-html/core-rules and follow it. For NextGen template markup, follow the nextgen_email_templates topic instead." )]
    [AgentToolPrerequisite( "Call ListCategories with the SystemCommunication entity type to determine the categoryIdKey." )]
    [AgentToolGuid( "A847041F-D744-40C8-9DF9-D4614B4AB1F2" )]
    public AgentToolResult AddOrUpdateSystemCommunication(
        string systemCommunicationIdKey = null,
        string title = null,
        SetOrClear<string> categoryIdKey = null,
        bool? isActive = null,
        SetOrClear<string> from = null,
        SetOrClear<string> fromName = null,
        SetOrClear<string> to = null,
        SetOrClear<string> cc = null,
        SetOrClear<string> bcc = null,
        SetOrClear<string> subject = null,
        [Description( "The email body, which may contain Lava. Send the whole body when changing it; an omitted body leaves the existing one unchanged." )]
        SetOrClear<string> body = null,
        [Description( "The SMS message text. Setting this makes the template able to send SMS in addition to email." )]
        SetOrClear<string> smsMessage = null,
        SetOrClear<string> pushTitle = null,
        [Description( "The push notification message. Setting this makes the template able to send a push notification in addition to email." )]
        SetOrClear<string> pushMessage = null,
        [Description( "The contentHash returned when the body was read. When set, an update that changes the body is refused if the saved body changed after it was read. Only used when updating." )]
        string expectedContentHash = null )
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );
        var systemCommunicationService = new SystemCommunicationService( rockContext );

        Rock.Model.SystemCommunication systemCommunication;
        var isNew = systemCommunicationIdKey.IsNullOrWhiteSpace();

        if ( !isNew )
        {
            systemCommunication = helper.GetRequiredEntity<Rock.Model.SystemCommunication>( systemCommunicationIdKey );

            if ( systemCommunication == null )
            {
                return helper.ErrorResult
                    .WithInstructions( $"Call the {nameof( ListSystemCommunications )} function to determine the available system communications." );
            }

            /*
                12/15/2026 - CLAUDE

                This tool does not refuse IsSystem records, although
                AddOrUpdateCommunicationTemplate does. Nearly every system
                communication that ships with Rock is IsSystem, and the System
                Communication Detail block lets people with EDIT change them.
                EDIT is still required below.

                Reason: Organizations are expected to customize Rock's system communications.
            */

            // Only a body change can overwrite someone else's edit, so the hash is
            // checked only when this call sets the body.
            var isBodyStale = body != null
                && expectedContentHash.IsNotNullOrWhiteSpace()
                && !EmailContentPager.IsContentHashMatch( systemCommunication.Body, expectedContentHash );

            if ( isBodyStale )
            {
                return Error( "The system communication's body changed after it was read, so the update was refused to avoid overwriting those changes." )
                    .WithInstructions( $"Call {nameof( GetSystemCommunicationEmailContent )} to read the current body, apply your edit to it, and save again with the new contentHash." );
            }
        }
        else
        {
            if ( title.IsNullOrWhiteSpace() )
            {
                return Error( $"{nameof( title )} is required when adding a system communication." );
            }

            // Created through the context rather than with new, so Entity Framework
            // hands back a proxy and can track the navigation properties set later.
#if NET
            systemCommunication = rockContext.Set<Rock.Model.SystemCommunication>().CreateProxy();
#else
            systemCommunication = rockContext.Set<Rock.Model.SystemCommunication>().Create();
#endif

            systemCommunication.IsActive = true;

            systemCommunicationService.Add( systemCommunication );
        }

        // Refuse text that would fail when the template renders. Only values being
        // set in this call are checked, so an untouched field never blocks a save.
        LavaTemplateValidator.ValidateLava( helper, from );
        LavaTemplateValidator.ValidateLava( helper, fromName );
        LavaTemplateValidator.ValidateLava( helper, to );
        LavaTemplateValidator.ValidateLava( helper, cc );
        LavaTemplateValidator.ValidateLava( helper, bcc );
        LavaTemplateValidator.ValidateLava( helper, subject );
        LavaTemplateValidator.ValidateLava( helper, body );
        LavaTemplateValidator.ValidateLava( helper, smsMessage );
        LavaTemplateValidator.ValidateLava( helper, pushTitle );
        LavaTemplateValidator.ValidateLava( helper, pushMessage );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult
                .WithInstructions( "Fix the Lava and save again." );
        }

        helper.UpdateProperty( systemCommunication, sc => sc.Title, title );
        helper.UpdateProperty( systemCommunication, sc => sc.IsActive, isActive );
        helper.UpdateProperty( systemCommunication, sc => sc.From, from );
        helper.UpdateProperty( systemCommunication, sc => sc.FromName, fromName );
        helper.UpdateProperty( systemCommunication, sc => sc.To, to );
        helper.UpdateProperty( systemCommunication, sc => sc.Cc, cc );
        helper.UpdateProperty( systemCommunication, sc => sc.Bcc, bcc );
        helper.UpdateProperty( systemCommunication, sc => sc.Subject, subject );
        helper.UpdateProperty( systemCommunication, sc => sc.Body, body );
        helper.UpdateProperty( systemCommunication, sc => sc.SMSMessage, smsMessage );
        helper.UpdateProperty( systemCommunication, sc => sc.PushTitle, pushTitle );
        helper.UpdateProperty( systemCommunication, sc => sc.PushMessage, pushMessage );
        helper.UpdateNavigationProperty( systemCommunication, sc => sc.Category, categoryIdKey );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult
                .WithInstructions( $"Call the {nameof( ListCategories )} function with the SystemCommunication entity type to determine the available categories." );
        }

        // The caller must be able to edit the system communication, which for a
        // new one resolves to the default security at the root of the chain.
        if ( !systemCommunication.IsAuthorized( Authorization.EDIT, AgentRequestContext.CurrentPerson ) )
        {
            return Error( "You are not authorized to save that system communication." );
        }

        helper.SaveChangesIfNoErrors();

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        var category = systemCommunication.CategoryId.HasValue
            ? CategoryCache.Get( systemCommunication.CategoryId.Value, rockContext )
            : null;

        var result = new SystemCommunicationDetailResult
        {
            Id = systemCommunication.Id,
            Guid = systemCommunication.Guid,
            Title = systemCommunication.Title,
            Subject = systemCommunication.Subject,
            From = systemCommunication.From,
            FromName = systemCommunication.FromName,
            To = systemCommunication.To,
            Cc = systemCommunication.Cc,
            Bcc = systemCommunication.Bcc,
            Category = KeyNameResult.FromCache( category ),
            IsActive = systemCommunication.IsActive ?? false,
            IsSystem = systemCommunication.IsSystem,
            HasSmsMessage = systemCommunication.SMSMessage.IsNotNullOrWhiteSpace(),
            HasPushMessage = systemCommunication.PushMessage.IsNotNullOrWhiteSpace(),
            BodyLength = systemCommunication.Body?.Length ?? 0
        };

        return Success( result )
            .WithInstructions( isNew
                ? "The system communication has been created."
                : "The system communication has been updated." )
            .WithHistoryContent( new KeyNameResult( systemCommunication.Id, systemCommunication.Guid, systemCommunication.Title ) );
    }

    #endregion
}
