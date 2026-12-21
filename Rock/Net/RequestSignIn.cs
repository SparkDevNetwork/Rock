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
using System.Globalization;
using System.Linq;

using Rock.Attribute;
using Rock.Enums.Security;

namespace Rock.Net
{
    /// <summary>
    /// The facts about how a request was signed in. They are recorded together
    /// by the code that accepted the credential, so they always describe the
    /// same credential as the request's current person. Read them from here
    /// instead of from headers, cookies or claims, which may belong to a
    /// credential that was not the one accepted.
    /// </summary>
    [RockInternal( "21.0" )]
    public sealed class RequestSignIn
    {
        /// <summary>
        /// The sign-in of a request that is anonymous, or whose credential was
        /// not recorded.
        /// </summary>
        internal static readonly RequestSignIn Unknown = new RequestSignIn( RequestSignInKind.Unknown );

        /// <summary>
        /// The access token claim that holds the unique identifier of the agent
        /// the sign-in was made for.
        /// </summary>
        internal const string AgentClaimType = "rock_agent";

        /// <summary>
        /// The access token claim that holds when the person pressed Accept.
        /// </summary>
        internal const string ConsentClaimType = "rock_consent";

        /// <summary>
        /// The access token claim that is present when the agent required its
        /// own sign-in at the moment the person accepted it.
        /// </summary>
        internal const string AgentOnlyClaimType = "rock_agent_only";

        /// <summary>
        /// Gets the kind of credential that signed the request in.
        /// </summary>
        public RequestSignInKind Kind { get; }

        /// <summary>
        /// Gets the client identifier of the outside application, or <c>null</c>
        /// when <see cref="Kind"/> is not <see cref="RequestSignInKind.OAuth"/>.
        /// </summary>
        public string ClientId { get; }

        /// <summary>
        /// Gets the scopes granted to the outside application. This is empty
        /// when <see cref="Kind"/> is not <see cref="RequestSignInKind.OAuth"/>.
        /// </summary>
        public IReadOnlyList<string> Scopes { get; }

        /// <summary>
        /// Gets the unique identifier of the <see cref="Model.AIAgent"/> the
        /// sign-in was made for, or <c>null</c> if it names none.
        /// </summary>
        public Guid? AgentGuid { get; }

        /// <summary>
        /// Gets the date and time, in Rock's time zone, that the person pressed
        /// Accept for this sign-in. This is <c>null</c> if they never did, such
        /// as when an earlier approval was remembered. Renewing the sign-in
        /// does not change it.
        /// </summary>
        public DateTime? ConsentDateTime { get; }

        /// <summary>
        /// Gets a value indicating whether the sign-in was made for its agent
        /// alone. This is what the person accepted, so it stays <c>true</c>
        /// when the agent's settings change later.
        /// </summary>
        internal bool IsAgentOnly { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="RequestSignIn"/> class
        /// for a credential that does not belong to an outside application.
        /// </summary>
        /// <param name="kind">The kind of credential that signed the request in.</param>
        internal RequestSignIn( RequestSignInKind kind )
            : this( kind, null, null, null, null )
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="RequestSignIn"/> class.
        /// </summary>
        /// <param name="kind">The kind of credential that signed the request in.</param>
        /// <param name="clientId">The client identifier of the outside application.</param>
        /// <param name="scopes">The scopes granted to the outside application.</param>
        /// <param name="agentGuid">The unique identifier of the agent the sign-in was made for.</param>
        /// <param name="consentDateTime">The date and time the person pressed Accept.</param>
        /// <param name="isAgentOnly"><c>true</c> if the sign-in was made for its agent alone.</param>
        internal RequestSignIn( RequestSignInKind kind, string clientId, IEnumerable<string> scopes, Guid? agentGuid, DateTime? consentDateTime, bool isAgentOnly = false )
        {
            Kind = kind;
            ClientId = clientId;
            Scopes = ( scopes ?? Enumerable.Empty<string>() ).ToList().AsReadOnly();
            AgentGuid = agentGuid;
            ConsentDateTime = consentDateTime;
            IsAgentOnly = isAgentOnly;
        }

        /// <summary>
        /// Gets the value of the <see cref="ConsentClaimType"/> claim for a moment.
        /// </summary>
        /// <param name="consentDateTime">When the person pressed Accept.</param>
        /// <returns>The moment in UTC, so that a later change of Rock's time zone does not move it.</returns>
        internal static string FormatConsentClaim( DateTimeOffset consentDateTime )
        {
            return consentDateTime.UtcDateTime.ToString( "o", CultureInfo.InvariantCulture );
        }

        /// <summary>
        /// Reads the value of a <see cref="ConsentClaimType"/> claim.
        /// </summary>
        /// <param name="value">The value of the claim.</param>
        /// <returns>The moment in Rock's time zone, or <c>null</c> if the value is missing or unreadable.</returns>
        internal static DateTime? ParseConsentClaim( string value )
        {
            return DateTimeOffset.TryParseExact( value, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out var consentDateTime )
                ? consentDateTime.ToOrganizationDateTime()
                : ( DateTime? ) null;
        }
    }
}
