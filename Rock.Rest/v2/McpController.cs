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
using System.Net;
using System.Net.Http.Headers;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

using Rock.Configuration;
using Rock.Enums.AI.Agent;
using Rock.Data;
using Rock.Rest.Filters;
using Rock.Security;
using Rock.Web.Cache.Entities;
using Rock.AI.Agent.Mcp;
using Rock.AI.Agent;

using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Linq;

#if NETFRAMEWORK
using IActionResult = System.Web.Http.IHttpActionResult;
using RoutePrefixAttribute = System.Web.Http.RoutePrefixAttribute;
using RouteAttribute = System.Web.Http.RouteAttribute;
using HttpPostAttribute = System.Web.Http.HttpPostAttribute;
#else
using RoutePrefixAttribute = Microsoft.AspNetCore.Mvc.RouteAttribute;
#endif

namespace Rock.Rest.v2
{
    /// <summary>
    /// Provides API endpoints for MCP AI services.
    /// </summary>
    [RoutePrefix( "api/v2/mcp" )]
    [SystemGuid.RestControllerGuid( "0a73df31-46d0-41e2-a0f6-0a762b97fd07" )]
    public class McpController : ApiControllerBase
    {
        private readonly IMcpServer _mcpServer;

        private readonly ChatAgentBuilder _agentBuilder;

        /// <summary>
        /// Initializes a new instance of the <see cref="McpController"/> class.
        /// </summary>
        /// <param name="serviceProvider">The service provider.</param>
        public McpController( IServiceProvider serviceProvider )
        {
            _mcpServer = serviceProvider.GetRequiredService<IMcpServer>();
            _agentBuilder = serviceProvider.GetRequiredService<ChatAgentBuilder>();
        }

        /// <summary>
        /// Executes an MCP request for the agent.
        /// </summary>
        /// <param name="slug">The slug of the agent for this MCP request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>The response data from the MCP request.</returns>
        [HttpPost]
        [Route( "{slug}" )]
        [Authenticate]
        [RequiredScope( "mcp:invoke" )]
        [Secured( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_UNRESTRICTED_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK )]
        [ProducesResponse( HttpStatusCode.Accepted )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [SystemGuid.RestActionGuid( "2c6194af-095a-42fa-9288-27e8b3494231" )]
        public async Task<IActionResult> PostMcp( string slug, CancellationToken cancellationToken )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var agentCache = AIAgentCache.All()
                    .FirstOrDefault( a => a.AgentType == AgentType.Mcp
                        && a.GetAdditionalSettings<McpAgentSettings>().Slug == slug );

                if ( agentCache == null )
                {
                    return NotFound( "The AI Agent was not found." );
                }

                var isAuthorized = IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_UNRESTRICTED_READ )
                    || agentCache.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson );

                if ( !isAuthorized )
                {
                    return Unauthorized( "You are not authorized to use this MCP service." );
                }

                var agent = _agentBuilder.Build( agentCache.Id );

#if REVIEW_NETFRAMEWORK
                using ( var contentStream = await Request.Content.ReadAsStreamAsync() )
#else
                using ( var contentStream = await ReadRequestBodyAsync( cancellationToken ) )
#endif
                {
                    var mcpRequest = new McpRequest
                    {
                        Content = contentStream
                    };

                    var mcpResponse = await _mcpServer.HandleRequestAsync( agent, mcpRequest, cancellationToken );

                    if ( mcpResponse.Content == null )
                    {
#if REVIEW_NETFRAMEWORK
                        return StatusCode( HttpStatusCode.Accepted );
#else
                        return StatusCode( Microsoft.AspNetCore.Http.StatusCodes.Status202Accepted );
#endif
                    }

#if REVIEW_NETFRAMEWORK
                    var result = new HttpResponseMessage( HttpStatusCode.OK )
                    {
                        Content = new StreamContent( mcpResponse.Content )
                    };

                    result.Content.Headers.ContentType = new MediaTypeHeaderValue( "application/json" );

                    return ResponseMessage( result );
#else
                    return File( mcpResponse.Content, "application/json" );
#endif
                }
            }
        }

        /// <summary>
        /// Executes an MCP request for the agent. This does not authenticate the
        /// person so the agent will always be run in anonymous mode.
        /// </summary>
        /// <param name="slug">The slug of the agent for this MCP request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>The response data from the MCP request.</returns>
        [HttpPost]
        [Route( "public/{slug}" )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK )]
        [ProducesResponse( HttpStatusCode.Accepted )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [SystemGuid.RestActionGuid( "bfc72a48-ec2d-4ba9-9b1e-87ea48b63f9d" )]
        public async Task<IActionResult> PostPublicMcp( string slug, CancellationToken cancellationToken )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var agentCache = AIAgentCache.All()
                    .FirstOrDefault( a => a.AgentType == AgentType.Mcp
                        && a.GetAdditionalSettings<McpAgentSettings>().Slug == slug
                        && a.AudienceType == AudienceType.Public );

                if ( agentCache == null )
                {
                    return NotFound( "The AI Agent was not found or was not public." );
                }

                var isAuthorized = agentCache.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson );

                if ( !isAuthorized )
                {
                    return Unauthorized( "You are not authorized to use this MCP service." );
                }

                var agent = _agentBuilder.Build( agentCache.Id );

#if REVIEW_NETFRAMEWORK
                using ( var contentStream = await Request.Content.ReadAsStreamAsync() )
#endif
                {
                    var mcpRequest = new McpRequest
                    {
#if REVIEW_NETFRAMEWORK
                        Content = contentStream
#else
                        Content = await ReadRequestBodyAsync( cancellationToken )
#endif
                    };

                    var mcpResponse = await _mcpServer.HandleRequestAsync( agent, mcpRequest, cancellationToken );

                    if ( mcpResponse.Content == null )
                    {
#if REVIEW_NETFRAMEWORK
                        return StatusCode( HttpStatusCode.Accepted );
#else
                        return Accepted();
#endif
                    }

#if REVIEW_NETFRAMEWORK
                    var result = new HttpResponseMessage( HttpStatusCode.OK )
                    {
                        Content = new StreamContent( mcpResponse.Content )
                    };

                    result.Content.Headers.ContentType = new MediaTypeHeaderValue( "application/json" );

                    return ResponseMessage( result );
#else
                    return File( mcpResponse.Content, "application/json" );
#endif
                }
            }
        }

#if REVIEW_NET
        /*
            12/28/26 - CLAUDE

            The MCP server deserializes the request synchronously. Kestrel does
            not allow synchronous reads of the request body, so without this
            every MCP request throws an InvalidOperationException.

            Reason: Kestrel only allows the request body to be read asynchronously.
        */

        /// <summary>
        /// Reads the request body into memory so it can be read synchronously.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token to cancel the read.</param>
        /// <returns>A stream with the content of the request body.</returns>
        private async Task<System.IO.Stream> ReadRequestBodyAsync( CancellationToken cancellationToken )
        {
            var content = new System.IO.MemoryStream();

            await Request.Body.CopyToAsync( content, cancellationToken );
            content.Position = 0;

            return content;
        }
#endif
    }
}
