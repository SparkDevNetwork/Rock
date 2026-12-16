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

internal sealed partial class CoreAdministrationSkill
{
    #region Tool(s)

    /// <summary>
    /// The maximum number of characters returned in one page of a system
    /// communication's email body. HTML runs about 3 characters per token, so
    /// this is about 20K tokens, which stays under common MCP client output limits.
    /// </summary>
    private const int EmailContentPageSize = 60_000;

    /// <summary>
    /// Gets one page of a system communication's email body.
    /// </summary>
    /// <remarks>
    /// The page text is not saved to chat history, only the system
    /// communication's key and title, so the agent must make any edit in the same
    /// turn it reads the body.
    /// </remarks>
    [Description( "Gets one page of a system communication's email body (the full HTML, including any Lava). Large bodies are split into pages; join the pages in order with nothing between them. Each page includes a contentHash of the whole body." )]
    [AgentPurpose( "Reads the email body of a system communication so it can be reviewed or edited." )]
    [AgentUsage( "The email body is not saved to chat history. Read it and save any edit with AddOrUpdateSystemCommunication in the same turn, passing contentHash as expectedContentHash. On a later turn, read it again before editing." )]
    [AgentUsage( "Before you write NextGen template markup, call the CommunityKnowledgeBaseSkill GetTopic tool with the topic key nextgen_email_templates to read its table of contents, then read only the articles you need with GetArticle." )]
    [AgentToolPrerequisite( "Call ListSystemCommunications to determine the systemCommunicationIdKey." )]
    [AgentToolGuid( "C4A7E1D2-5B38-4F96-8E0A-2D6F9B3C1A74" )]
    public AgentToolResult GetSystemCommunicationEmailContent(
        string systemCommunicationIdKey,
        [Description( "The 1-based page of the email body to return." )]
        int pageNumber = 1 )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );

        var systemCommunication = helper.GetRequiredEntity<Rock.Model.SystemCommunication>( systemCommunicationIdKey );

        if ( systemCommunication == null )
        {
            return helper.ErrorResult
                .WithInstructions( $"Call the {nameof( ListSystemCommunications )} function to determine the available system communications." );
        }

        return EmailContentPager.CreatePageResult(
            systemCommunication.Body,
            pageNumber,
            EmailContentPageSize,
            nameof( GetSystemCommunicationEmailContent ),
            new KeyNameResult( systemCommunication.Id, systemCommunication.Guid, systemCommunication.Title ) );
    }

    #endregion
}
