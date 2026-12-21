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
using System.Security.Claims;

using AspNet.Security.OpenIdConnect.Primitives;

using Owin.Security.OpenIdConnect.Extensions;

using Rock.AI.Agent.Mcp;
using Rock.Attribute;
using Rock.Net;

namespace Rock.Oidc.Authorization
{
    /// <summary>
    /// What an authorization request asks for when an outside application wants
    /// to use an AI agent: which agent, and whether the person must be asked.
    /// </summary>
    /// <remarks>
    /// This is <c>public</c> only because the Authorize block in RockWeb uses it.
    /// </remarks>
    [RockInternal( "21.0", true )]
    public sealed class AgentAuthorization
    {
        /// <summary>
        /// Gets a value indicating whether the application would be able to
        /// use an agent. When this is <c>false</c> the request is an ordinary
        /// sign-in.
        /// </summary>
        public bool IsAgentRequest { get; }

        /// <summary>
        /// Gets the unique identifier of the agent the request names, or
        /// <c>null</c> if it names none.
        /// </summary>
        public Guid? AgentGuid { get; }

        /// <summary>
        /// Gets a value indicating whether an earlier approval may be used
        /// instead of asking the person.
        /// </summary>
        public bool CanUseEarlierApproval { get; }

        /// <summary>
        /// Gets a value indicating whether the person's approval may be
        /// remembered for the next request.
        /// </summary>
        public bool CanRememberApproval { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="AgentAuthorization"/> class.
        /// </summary>
        /// <param name="request">The authorization request.</param>
        /// <param name="grantedScopes">The scopes the request would be granted, already narrowed to those the application is allowed.</param>
        public AgentAuthorization( OpenIdConnectRequest request, IEnumerable<string> grantedScopes )
        {
            IsAgentRequest = grantedScopes?.Contains( McpAgentSignIn.InvokeScope ) == true;

            if ( !IsAgentRequest )
            {
                CanUseEarlierApproval = true;
                CanRememberApproval = true;
                return;
            }

            var agent = McpAgentSignIn.GetAgentFromResources( request?.Resources );
            var isOwnSignInRequired = agent?.GetAdditionalSettings<McpAgentSettings>().IsOwnSignInRequired == true;

            AgentGuid = agent?.Guid;
            CanUseEarlierApproval = agent != null && !isOwnSignInRequired;
            CanRememberApproval = !isOwnSignInRequired;
        }

        /// <summary>
        /// Records in the sign-in which agent it is for and when the person
        /// accepted it. The authorization server copies both from token to
        /// token, so renewing the sign-in keeps them.
        /// </summary>
        /// <param name="identity">The identity that the tokens are created from.</param>
        /// <param name="isAcceptPressed"><c>true</c> if the person pressed Accept on this request; <c>false</c> if an earlier approval was used.</param>
        public void AddClaims( ClaimsIdentity identity, bool isAcceptPressed )
        {
            if ( AgentGuid.HasValue )
            {
                identity.AddClaim( new Claim( RequestSignIn.AgentClaimType, AgentGuid.Value.ToString() )
                    .SetDestinations( OpenIdConnectConstants.Destinations.AccessToken ) );
            }

            if ( IsAgentRequest && isAcceptPressed )
            {
                identity.AddClaim( new Claim( RequestSignIn.ConsentClaimType, RequestSignIn.FormatConsentClaim( DateTimeOffset.UtcNow ) )
                    .SetDestinations( OpenIdConnectConstants.Destinations.AccessToken ) );
            }
        }
    }
}
