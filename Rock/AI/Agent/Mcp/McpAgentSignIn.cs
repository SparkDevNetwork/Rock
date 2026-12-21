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

using Rock.Enums.AI.Agent;
using Rock.Enums.Security;
using Rock.Net;
using Rock.Web.Cache.Entities;

namespace Rock.AI.Agent.Mcp
{
    /// <summary>
    /// The rules that tie an outside application's sign-in to one AI agent.
    /// </summary>
    internal static class McpAgentSignIn
    {
        /// <summary>
        /// The scope an outside application must be granted to use an agent.
        /// </summary>
        public const string InvokeScope = "mcp:invoke";

        /// <summary>
        /// The parameter of an OAuth request that names what the application
        /// wants to use.
        /// </summary>
        private const string ResourceParameter = "resource";

        /// <summary>
        /// The path of an agent's address, up to its slug.
        /// </summary>
        private const string AgentPath = "/api/v2/mcp/";

        /// <summary>
        /// Gets the agent that answers at an address.
        /// </summary>
        /// <param name="slug">The last part of the agent's address.</param>
        /// <returns>The agent, or <c>null</c> if none has the slug.</returns>
        public static AIAgentCache GetAgentBySlug( string slug )
        {
            return AIAgentCache.All()
                .FirstOrDefault( a => a.AgentType == AgentType.Mcp
                    && a.GetAdditionalSettings<McpAgentSettings>().Slug == slug );
        }

        /// <summary>
        /// Gets the agent named by the <c>resource</c> parameter of an OAuth
        /// request, which holds the address of what the application wants to use.
        /// </summary>
        /// <param name="resources">The values of the <c>resource</c> parameter.</param>
        /// <returns>The agent, or <c>null</c> unless exactly one agent is named.</returns>
        public static AIAgentCache GetAgentFromResources( string[] resources )
        {
            // The host isn't compared, because one Rock answers on several. Only
            // the agent that is found decides what the sign-in opens.
            if ( resources == null
                || resources.Length != 1
                || !Uri.TryCreate( resources[0], UriKind.Absolute, out var resourceUri )
                || !resourceUri.AbsolutePath.StartsWith( AgentPath, StringComparison.OrdinalIgnoreCase ) )
            {
                return null;
            }

            var slug = Uri.UnescapeDataString( resourceUri.AbsolutePath.Substring( AgentPath.Length ).TrimEnd( '/' ) );

            return slug.IsNotNullOrWhiteSpace() ? GetAgentBySlug( slug ) : null;
        }

        /// <summary>
        /// Determines whether an OAuth request says clearly which agent it is
        /// for. A sign-in that names no agent opens every agent, so a request
        /// that tried to name one and failed must be refused instead of being
        /// treated as if it named none.
        /// </summary>
        /// <param name="parameters">Every parameter of the request.</param>
        /// <returns><c>true</c> if the request names exactly one agent or has no <c>resource</c> parameter at all; otherwise <c>false</c>.</returns>
        public static bool IsResourceValid( IEnumerable<KeyValuePair<string, string[]>> parameters )
        {
            var resources = parameters
                .Where( p => string.Equals( p.Key, ResourceParameter, StringComparison.OrdinalIgnoreCase ) )
                .ToList();

            // The OAuth server reads the exact name only, so another spelling names nothing.
            return !resources.Any()
                || ( resources.Count == 1
                    && resources[0].Key == ResourceParameter
                    && GetAgentFromResources( resources[0].Value ) != null );
        }

        /// <summary>
        /// Determines whether a request's sign-in may use an agent. This does
        /// not check the person's security, which must be checked as well.
        /// </summary>
        /// <param name="agent">The agent the request wants to use.</param>
        /// <param name="signIn">How the request was signed in.</param>
        /// <returns><c>true</c> if the sign-in may use the agent; otherwise <c>false</c>.</returns>
        public static bool CanUseAgent( AIAgentCache agent, RequestSignIn signIn )
        {
            // A sign-in that names an agent opens that agent only. One that names
            // none, such as an API key or an application connected before
            // sign-ins named an agent, opens every agent that allows it.
            if ( signIn.AgentGuid.HasValue && signIn.AgentGuid.Value != agent.Guid )
            {
                return false;
            }

            if ( !agent.GetAdditionalSettings<McpAgentSettings>().IsOwnSignInRequired )
            {
                return true;
            }

            return signIn.Kind == RequestSignInKind.OAuth
                && signIn.AgentGuid.HasValue
                && signIn.ConsentDateTime.HasValue;
        }

        /// <summary>
        /// Determines whether a sign-in may use the rest of the API, as an
        /// application with user API access can. A sign-in made for an agent
        /// that requires its own never can, and neither can one made while the
        /// agent still required it.
        /// </summary>
        /// <param name="signIn">How the request was signed in.</param>
        /// <returns><c>true</c> if the sign-in may use more than its agent; otherwise <c>false</c>.</returns>
        public static bool CanUseRestOfApi( RequestSignIn signIn )
        {
            if ( !signIn.AgentGuid.HasValue )
            {
                return true;
            }

            if ( signIn.IsAgentOnly )
            {
                return false;
            }

            // The rule of a deleted agent can't be read, so assume the strict one.
            var agent = AIAgentCache.Get( signIn.AgentGuid.Value );

            return agent != null && !agent.GetAdditionalSettings<McpAgentSettings>().IsOwnSignInRequired;
        }
    }
}
