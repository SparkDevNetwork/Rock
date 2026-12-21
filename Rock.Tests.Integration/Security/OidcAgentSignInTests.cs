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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Mcp;
using Rock.Configuration;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Net;
using Rock.Oidc.Authorization;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.Integration.Security
{
    /// <summary>
    /// Tests when an outside application's request for an AI agent must ask
    /// the person, and what the sign-in it gets then says.
    /// </summary>
    [TestClass]
    public class OidcAgentSignInTests
    {
        private static readonly Guid OpenAgentGuid = new Guid( "11111111-1111-4111-8111-111111111111" );

        private static readonly Guid StrictAgentGuid = new Guid( "33333333-3333-4333-8333-333333333333" );

        private static readonly AuthClient Client = new AuthClient { Id = 5, ClientId = "app-1" };

        private static readonly UserLogin Login = new UserLogin { Id = 42 };

        private static readonly string[] AgentScopes = new[] { "mcp:invoke" };

        [TestMethod]
        public void AgentAuthorization_OrdinarySignIn_IsUnchanged()
        {
            using ( CreateRockAppWithAgents() )
            {
                // Naming an agent means nothing without the scope to use one.
                var authorization = CreateAuthorization( "strict", "openid", "profile" );
                var identity = new ClaimsIdentity();
                authorization.AddClaims( identity, true );

                Assert.IsFalse( authorization.IsAgentRequest );
                Assert.IsNull( authorization.AgentGuid );
                Assert.IsTrue( authorization.CanUseEarlierApproval );
                Assert.IsTrue( authorization.CanRememberApproval );
                Assert.AreEqual( 0, identity.Claims.Count() );
                Assert.AreEqual(
                    AuthClientService.GetScopeCookieName( Client, Login ),
                    AuthClientService.GetScopeCookieName( Client, Login, authorization.AgentGuid ) );

                // An approval remembered before approvals named an agent still counts.
                var earlierApproval = AuthClientService.GetScopeCookieValue( null, Client, Login, new[] { "profile" }, new[] { "profile" } );
                Assert.IsTrue( AuthClientService.IsScopeCookieValueValid( earlierApproval, Client, Login, authorization.AgentGuid, new[] { "openid", "profile" } ) );
            }
        }

        [TestMethod]
        public void AgentAuthorization_RequestNamingNoAgent_AlwaysAsks()
        {
            using ( CreateRockAppWithAgents() )
            {
                Assert.IsFalse( CreateAuthorization( null, AgentScopes ).CanUseEarlierApproval );
                Assert.IsFalse( CreateAuthorization( "missing", AgentScopes ).CanUseEarlierApproval );
            }
        }

        [TestMethod]
        public void AgentAuthorization_AgentThatRequiresOwnSignIn_NeverUsesOrKeepsApproval()
        {
            using ( CreateRockAppWithAgents() )
            {
                var authorization = CreateAuthorization( "strict", AgentScopes );

                Assert.AreEqual( StrictAgentGuid, authorization.AgentGuid );
                Assert.IsFalse( authorization.CanUseEarlierApproval );
                Assert.IsFalse( authorization.CanRememberApproval );
            }
        }

        [TestMethod]
        public void AgentAuthorization_OtherAgent_UsesItsOwnApprovalOnly()
        {
            using ( CreateRockAppWithAgents() )
            {
                var authorization = CreateAuthorization( "open", AgentScopes );
                var approval = AuthClientService.GetScopeCookieValue( null, Client, Login, authorization.AgentGuid, AgentScopes, AgentScopes );
                var ordinaryApproval = AuthClientService.GetScopeCookieValue( null, Client, Login, AgentScopes, AgentScopes );

                Assert.IsTrue( authorization.CanUseEarlierApproval );
                Assert.IsTrue( AuthClientService.IsScopeCookieValueValid( approval, Client, Login, OpenAgentGuid, AgentScopes ) );
                Assert.IsFalse( AuthClientService.IsScopeCookieValueValid( approval, Client, Login, StrictAgentGuid, AgentScopes ) );
                Assert.IsFalse( AuthClientService.IsScopeCookieValueValid( approval, Client, Login, AgentScopes ) );
                Assert.IsFalse( AuthClientService.IsScopeCookieValueValid( ordinaryApproval, Client, Login, OpenAgentGuid, AgentScopes ) );
                Assert.AreNotEqual(
                    AuthClientService.GetScopeCookieName( Client, Login, OpenAgentGuid ),
                    AuthClientService.GetScopeCookieName( Client, Login, StrictAgentGuid ) );
            }
        }

        [TestMethod]
        public void AgentAuthorization_TakesItsWordsFromTheAgent()
        {
            using ( CreateRockAppWithAgents() )
            {
                var strict = CreateAuthorization( "strict", AgentScopes );
                var open = CreateAuthorization( "open", AgentScopes );
                var ordinary = CreateAuthorization( "strict", "profile" );

                Assert.AreEqual( "strict", strict.AgentName );
                Assert.AreEqual( "use it as you", strict.Purpose );
                CollectionAssert.AreEqual( new[] { "Read it.", "Prepare it." }, strict.Permissions.ToArray() );

                Assert.AreEqual( "open", open.AgentName );
                Assert.IsNull( open.Purpose );
                Assert.AreEqual( 0, open.Permissions.Count );

                Assert.IsNull( ordinary.AgentName );
                Assert.IsNull( ordinary.Purpose );
                Assert.AreEqual( 0, ordinary.Permissions.Count );
            }
        }

        [TestMethod]
        public void AddClaims_OnlyPressingAcceptSetsTimeOfConsent()
        {
            using ( CreateRockAppWithAgents() )
            {
                var authorization = CreateAuthorization( "open", AgentScopes );
                var pressed = new ClaimsIdentity();
                var remembered = new ClaimsIdentity();

                authorization.AddClaims( pressed, true );
                authorization.AddClaims( remembered, false );

                Assert.AreEqual( OpenAgentGuid.ToString(), pressed.FindFirst( RequestSignIn.AgentClaimType )?.Value );
                Assert.AreEqual( OpenAgentGuid.ToString(), remembered.FindFirst( RequestSignIn.AgentClaimType )?.Value );
                Assert.IsNull( remembered.FindFirst( RequestSignIn.ConsentClaimType ) );

                var consentDateTime = RequestSignIn.ParseConsentClaim( pressed.FindFirst( RequestSignIn.ConsentClaimType )?.Value );
                Assert.IsNotNull( consentDateTime );
                Assert.IsTrue( Math.Abs( ( RockDateTime.Now - consentDateTime.Value ).TotalMinutes ) < 1 );
            }
        }

        [TestMethod]
        public void AddClaims_RecordsThatTheSignInIsForOneAgentAlone()
        {
            using ( CreateRockAppWithAgents() )
            {
                var strict = new ClaimsIdentity();
                var open = new ClaimsIdentity();

                CreateAuthorization( "strict", AgentScopes ).AddClaims( strict, true );
                CreateAuthorization( "open", AgentScopes ).AddClaims( open, true );

                Assert.IsTrue( strict.HasClaim( c => c.Type == RequestSignIn.AgentOnlyClaimType ) );
                Assert.IsFalse( open.HasClaim( c => c.Type == RequestSignIn.AgentOnlyClaimType ) );
            }
        }

        private static AgentAuthorization CreateAuthorization( string slug, params string[] grantedScopes )
        {
            var request = new OpenIdConnectRequest();

            if ( slug != null )
            {
                request.Resources = new[] { $"https://rock.example/api/v2/mcp/{slug}" };
            }

            return new AgentAuthorization( request, grantedScopes );
        }

        private static IDisposable CreateRockAppWithAgents()
        {
            var scope = TestHelper.CreateScopedRockApp();
            var rockContext = scope.App.CreateRockContext();

            foreach ( var (id, guid, slug) in new[] { (1, OpenAgentGuid, "open"), (2, StrictAgentGuid, "strict") } )
            {
                var agent = new AIAgent { Id = id, Guid = guid, Name = slug, AgentType = AgentType.Mcp };
                var settings = new McpAgentSettings { Slug = slug };

                if ( guid == StrictAgentGuid )
                {
                    settings.IsOwnSignInRequired = true;
                    settings.ConsentPurpose = "use it as you";
                    settings.ConsentPermissions = new List<string> { "Read it.", "Prepare it." };
                }

                agent.SetAdditionalSettings( settings );
                rockContext.Set<AIAgent>().Add( agent );
            }

            rockContext.SaveChanges();

            return scope;
        }
    }
}
