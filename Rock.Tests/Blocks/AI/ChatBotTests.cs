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

using Rock.AI.Agent;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;
using Rock.Web.Cache.Entities;

using ChatBot = Rock.Blocks.AI.ChatBot;

namespace Rock.Tests.Blocks.AI;

/// <summary>
/// Unit tests for <see cref="ChatBot"/>.
/// </summary>
[TestClass]
public class ChatBotTests
{
    private static readonly Guid PageGuid = new Guid( "7c000001-0000-4000-8000-000000000001" );

    [TestMethod]
    public void GetAllowedLinkPaths_AllowsEveryLinkByDefault()
    {
        Assert.IsNull( GetPaths( new ChatAgentSettings { AllowedLinkPageGuid = PageGuid } ) );
    }

    [TestMethod]
    public void GetAllowedLinkPaths_AllowsNoLinkWithoutAnExistingPage()
    {
        Assert.AreEqual( 0, GetPaths( new ChatAgentSettings { AreLinksDisabled = true } ).Count );
        Assert.AreEqual( 0, GetPaths( new ChatAgentSettings { AreLinksDisabled = true, AllowedLinkPageGuid = Guid.NewGuid() } ).Count );
    }

    [TestMethod]
    public void GetAllowedLinkPaths_AllowsTheFixedAddressesOfThePage()
    {
        var paths = GetPaths( new ChatAgentSettings { AreLinksDisabled = true, AllowedLinkPageGuid = PageGuid } );

        CollectionAssert.AreEquivalent( new[] { "/site/talk", "/site/page/12" }, paths );
    }

    [TestMethod]
    public void GetFallbackAgent_NeverChoosesAnAgentMadeForOnePlace()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        AddAgent( rockContext, 1, true );
        Assert.IsNull( ChatBot.GetFallbackAgent( null, rockContext ) );

        AddAgent( rockContext, 2, false );
        AddAgent( rockContext, 3, false );
        Assert.AreEqual( 2, ChatBot.GetFallbackAgent( null, rockContext )?.Id );
    }

    private static void AddAgent( RockContext rockContext, int id, bool isOnlyUsedWhenChosen )
    {
        var agent = new AIAgent { Id = id, Guid = Guid.NewGuid(), Name = "Agent " + id, AgentType = AgentType.Chat };
        agent.SetAdditionalSettings( new ChatAgentSettings { IsOnlyUsedWhenChosen = isOnlyUsedWhenChosen } );
        rockContext.Set<AIAgent>().Add( agent );
        AIAgentCache.Clear();
    }

    private static List<string> GetPaths( ChatAgentSettings settings )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        rockContext.Set<Page>().Add( new Page
        {
            Id = 12,
            Guid = PageGuid,
            InternalName = "Talk",
            PageRoutes = new List<PageRoute>
            {
                new PageRoute { Id = 1, Guid = Guid.NewGuid(), PageId = 12, Route = "talk" },
                new PageRoute { Id = 2, Guid = Guid.NewGuid(), PageId = 12, Route = "talk/{RoomKey}" }
            }
        } );

        return ChatBot.GetAllowedLinkPaths( settings, url => url.Replace( "~/", "/site/" ), rockContext );
    }
}
