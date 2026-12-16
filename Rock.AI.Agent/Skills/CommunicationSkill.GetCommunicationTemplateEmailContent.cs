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

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Utilities;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CommunicationSkill
{
    #region Tool(s)

    /// <summary>
    /// The maximum number of characters returned in one page of a communication
    /// template's email content. HTML runs about 3 characters per token, so this
    /// is about 20K tokens, which stays under common MCP client output limits.
    /// </summary>
    private const int EmailContentPageSize = 60_000;

    /// <summary>
    /// Gets one page of a communication template's email content (the HTML body).
    /// </summary>
    /// <remarks>
    /// The page text is not saved to chat history, only the template's key and
    /// name, so the agent must make any edit in the same turn it reads the body.
    /// </remarks>
    [Description( "Gets one page of a communication template's email content (the full HTML body, including any Lava). Large bodies are split into pages; join the pages in order with nothing between them. Each page includes a contentHash of the whole body." )]
    [AgentPurpose( "Reads the email content of a communication template so it can be reviewed or edited." )]
    [AgentUsage( "The email content is not saved to chat history. Read it and save any edit with AddOrUpdateCommunicationTemplate in the same turn, passing contentHash as expectedContentHash. On a later turn, read it again before editing." )]
    [AgentUsage( "Before you write NextGen template markup, call the CommunityKnowledgeBaseSkill GetTopic tool with the topic key nextgen_email_templates to read its table of contents, then read only the articles you need with GetArticle." )]
    [AgentToolPrerequisite( "Call ListCommunicationTemplates to determine the communicationTemplateIdKey." )]
    [AgentToolGuid( "8E5C2B6A-3F1D-4C7E-9A42-6B0D1E8F7C35" )]
    public AgentToolResult GetCommunicationTemplateEmailContent(
        string communicationTemplateIdKey,
        [Description( "The 1-based page of the email content to return." )]
        int pageNumber = 1 )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );

        var template = helper.GetRequiredEntity<Model.CommunicationTemplate>( communicationTemplateIdKey );

        if ( template == null )
        {
            return helper.ErrorResult
                .WithInstructions( $"Call the {nameof( ListCommunicationTemplates )} function to determine the available communication templates." );
        }

        return EmailContentPager.CreatePageResult(
            template.Message,
            pageNumber,
            EmailContentPageSize,
            nameof( GetCommunicationTemplateEmailContent ),
            new KeyNameResult( template.Id, template.Guid, template.Name ) );
    }

    #endregion
}
