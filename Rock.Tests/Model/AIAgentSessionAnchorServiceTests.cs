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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;
using Rock.Web.Cache;

namespace Rock.Tests.Model;

/// <summary>
/// Unit tests for <see cref="AIAgentSessionAnchorService"/>.
/// </summary>
[TestClass]
public class AIAgentSessionAnchorServiceTests
{
    [TestMethod]
    public void UpdateFromEntity_GivesTheAgentAnOrdinaryGroup()
    {
        var anchor = CreateGroupAnchor( Guid.NewGuid() );

        Assert.AreEqual( "Ted and Cindy", anchor.Name );
        StringAssert.Contains( anchor.PayloadJson, "Ted and Cindy" );
    }

    [TestMethod]
    public void UpdateFromEntity_GivesTheAgentNothingAboutADirectMessage()
    {
        var anchor = CreateGroupAnchor( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() );

        Assert.IsFalse( anchor.Name.Contains( "Ted" ), anchor.Name );
        Assert.AreEqual( string.Empty, anchor.PayloadJson );
    }

    private static AIAgentSessionAnchor CreateGroupAnchor( Guid groupTypeGuid )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        rockContext.Set<GroupType>().Add( new GroupType { Id = 70, Guid = groupTypeGuid, Name = "Some Type" } );
        rockContext.Set<Group>().Add( new Group { Id = 700, Guid = Guid.NewGuid(), Name = "Ted and Cindy", GroupTypeId = 70 } );

        var anchor = new AIAgentSessionAnchor { EntityTypeId = EntityTypeCache.Get<Group>( true, rockContext ).Id, EntityId = 700 };

        AIAgentSessionAnchorService.UpdateFromEntity( anchor, rockContext );

        return anchor;
    }
}
