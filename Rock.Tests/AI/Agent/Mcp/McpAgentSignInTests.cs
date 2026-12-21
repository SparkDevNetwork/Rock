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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Mcp;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Shared.TestFramework;
using Rock.Web.Cache.Entities;

namespace Rock.Tests.AI.Agent.Mcp;

/// <summary>
/// Tests the rules that tie an outside application's sign-in to one agent.
/// </summary>
[TestClass]
public class McpAgentSignInTests
{
    private static readonly Guid OpenAgentGuid = new Guid( "11111111-1111-4111-8111-111111111111" );

    private static readonly Guid SecondAgentGuid = new Guid( "22222222-2222-4222-8222-222222222222" );

    private static readonly Guid StrictAgentGuid = new Guid( "33333333-3333-4333-8333-333333333333" );

    [TestMethod]
    [DataRow( "https://rock.example/api/v2/mcp/strict" )]
    [DataRow( "https://rock.example/api/v2/mcp/strict/" )]
    [DataRow( "https://other-address.example/API/v2/MCP/strict" )]
    public void GetAgentFromResources_FindsAgentByAddress( string resource )
    {
        using var scope = CreateRockAppWithAgents();

        Assert.AreEqual( StrictAgentGuid, McpAgentSignIn.GetAgentFromResources( new[] { resource } )?.Guid );
    }

    [TestMethod]
    [DataRow( null )]
    [DataRow( "" )]
    [DataRow( "strict" )]
    [DataRow( "https://rock.example/" )]
    [DataRow( "https://rock.example/api/v2/mcp/" )]
    [DataRow( "https://rock.example/api/v2/mcp/missing" )]
    [DataRow( "https://rock.example/api/v2/mcp/public/strict" )]
    [DataRow( "https://rock.example/other?x=/api/v2/mcp/strict" )]
    public void GetAgentFromResources_NamesNoAgentForOtherAddresses( string resource )
    {
        using var scope = CreateRockAppWithAgents();

        Assert.IsNull( McpAgentSignIn.GetAgentFromResources( new[] { resource } ) );
    }

    [TestMethod]
    public void GetAgentFromResources_NamesNoAgentUnlessThereIsExactlyOne()
    {
        using var scope = CreateRockAppWithAgents();

        Assert.IsNull( McpAgentSignIn.GetAgentFromResources( null ) );
        Assert.IsNull( McpAgentSignIn.GetAgentFromResources( new string[0] ) );
        Assert.IsNull( McpAgentSignIn.GetAgentFromResources( new[] { "https://rock.example/api/v2/mcp/open", "https://rock.example/api/v2/mcp/strict" } ) );
    }

    [TestMethod]
    public void IsResourceValid_AllowsOneAgentOrNoResource()
    {
        using var scope = CreateRockAppWithAgents();

        Assert.IsTrue( IsResourceValid() );
        Assert.IsTrue( IsResourceValid( ("resource", new[] { "https://rock.example/api/v2/mcp/strict" }) ) );
    }

    /// <summary>
    /// A sign-in without an agent opens every agent, so a request that names
    /// one wrongly must not end up as one that names none.
    /// </summary>
    [TestMethod]
    public void IsResourceValid_RefusesAResourceThatIsNotExactlyOneAgent()
    {
        using var scope = CreateRockAppWithAgents();
        var open = "https://rock.example/api/v2/mcp/open";
        var strict = "https://rock.example/api/v2/mcp/strict";

        Assert.IsFalse( IsResourceValid( ("resource", new[] { open, strict }) ) );
        Assert.IsFalse( IsResourceValid( ("resource", new[] { strict, strict }) ) );
        Assert.IsFalse( IsResourceValid( ("resource", new[] { "https://rock.example/api/v2/mcp/strcit" }) ) );
        Assert.IsFalse( IsResourceValid( ("resource", new[] { "https://rock.example/" }) ) );
        Assert.IsFalse( IsResourceValid( ("resource", new[] { "" }) ) );
        Assert.IsFalse( IsResourceValid( ("resource", null) ) );
        Assert.IsFalse( IsResourceValid( ("Resource", new[] { strict }) ) );
        Assert.IsFalse( IsResourceValid( ("resource", new[] { open }), ("RESOURCE", new[] { strict }) ) );
    }

    [TestMethod]
    public void CanUseAgent_SignInForOneAgentIsRefusedByAnother()
    {
        using var scope = CreateRockAppWithAgents();

        Assert.IsTrue( CanUse( OpenAgentGuid, OAuth( OpenAgentGuid ) ) );
        Assert.IsFalse( CanUse( SecondAgentGuid, OAuth( OpenAgentGuid ) ) );
        Assert.IsFalse( CanUse( StrictAgentGuid, OAuth( OpenAgentGuid ) ) );
        Assert.IsFalse( CanUse( OpenAgentGuid, OAuth( StrictAgentGuid ) ) );
    }

    /// <summary>
    /// An application connected before sign-ins named an agent keeps working,
    /// and so do API keys, except with an agent that requires its own sign-in.
    /// </summary>
    [TestMethod]
    [DataRow( RequestSignInKind.OAuth )]
    [DataRow( RequestSignInKind.ApiKey )]
    [DataRow( RequestSignInKind.PageLogin )]
    [DataRow( RequestSignInKind.JsonWebToken )]
    [DataRow( RequestSignInKind.Impersonation )]
    [DataRow( RequestSignInKind.PersonToken )]
    [DataRow( RequestSignInKind.Unknown )]
    public void CanUseAgent_SignInWithoutAgentOpensOnlyAgentsThatAllowIt( RequestSignInKind kind )
    {
        using var scope = CreateRockAppWithAgents();
        var signIn = new RequestSignIn( kind, null, null, null, DateTime.Now );

        Assert.IsTrue( CanUse( OpenAgentGuid, signIn ) );
        Assert.IsFalse( CanUse( StrictAgentGuid, signIn ) );
    }

    [TestMethod]
    public void CanUseAgent_StrictAgentRequiresThatAcceptWasPressed()
    {
        using var scope = CreateRockAppWithAgents();

        Assert.IsTrue( CanUse( StrictAgentGuid, OAuth( StrictAgentGuid ) ) );
        Assert.IsFalse( CanUse( StrictAgentGuid, OAuth( StrictAgentGuid, isAccepted: false ) ) );
    }

    [TestMethod]
    public void CanUseRestOfApi_RefusesSignInForStrictOrDeletedAgent()
    {
        using var scope = CreateRockAppWithAgents();

        Assert.IsTrue( McpAgentSignIn.CanUseRestOfApi( new RequestSignIn( RequestSignInKind.OAuth ) ) );
        Assert.IsTrue( McpAgentSignIn.CanUseRestOfApi( OAuth( OpenAgentGuid ) ) );
        Assert.IsFalse( McpAgentSignIn.CanUseRestOfApi( OAuth( StrictAgentGuid ) ) );
        Assert.IsFalse( McpAgentSignIn.CanUseRestOfApi( OAuth( Guid.NewGuid() ) ) );
    }

    private static bool IsResourceValid( params (string Name, string[] Values)[] resources )
    {
        var parameters = new List<KeyValuePair<string, string[]>> { new KeyValuePair<string, string[]>( "client_id", new[] { "app-1" } ) };

        foreach ( var (name, values) in resources )
        {
            parameters.Add( new KeyValuePair<string, string[]>( name, values ) );
        }

        return McpAgentSignIn.IsResourceValid( parameters );
    }

    private static bool CanUse( Guid agentGuid, RequestSignIn signIn )
    {
        return McpAgentSignIn.CanUseAgent( AIAgentCache.Get( agentGuid ), signIn );
    }

    private static RequestSignIn OAuth( Guid agentGuid, bool isAccepted = true )
    {
        return new RequestSignIn( RequestSignInKind.OAuth, "app-1", new[] { "mcp:invoke" }, agentGuid, isAccepted ? DateTime.Now : ( DateTime? ) null );
    }

    private static TestHelper.RockAppScope CreateRockAppWithAgents()
    {
        var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddAgent( rockContext, 1, OpenAgentGuid, "open", false );
        AddAgent( rockContext, 2, SecondAgentGuid, "second", false );
        AddAgent( rockContext, 3, StrictAgentGuid, "strict", true );
        rockContext.SaveChanges();

        return scope;
    }

    private static void AddAgent( RockContext rockContext, int id, Guid guid, string slug, bool isOwnSignInRequired )
    {
        var agent = new AIAgent { Id = id, Guid = guid, Name = slug, AgentType = AgentType.Mcp };
        agent.SetAdditionalSettings( new McpAgentSettings { Slug = slug, IsOwnSignInRequired = isOwnSignInRequired } );

        rockContext.Set<AIAgent>().Add( agent );
    }
}
