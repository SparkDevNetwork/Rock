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
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.ReportingSkill;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Tests.Skills.ReportingSkill;

public partial class ReportingSkillTests
{
    #region Direct Messages

    [TestMethod]
    public void GetDataViewItems_LeavesOutDirectMessageGroups()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedDirectMessageAndSmallGroup( rockContext );
        var dataView = SeedDataViewWithEmptyFilter( rockContext, 1000, "All Groups", EntityTypeCache.Get<Rock.Model.Group>( true, rockContext ).Id, 1050 );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );
        skill.IsQueryTaggingDisabled = true;

        var page = ( PaginatedResult<DataViewItemResult> ) skill.GetDataViewItems( IdHasher.Instance.GetHash( dataView.Id ) ).GetContent();

        CollectionAssert.AreEqual( new[] { 2 }, page.Items.Select( i => i.Id ).ToArray() );
    }

    [TestMethod]
    public void GetReportItems_LeavesOutDirectMessageGroups()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedDirectMessageAndSmallGroup( rockContext );
        var report = SeedReport( rockContext, 1200, "All Groups Report", EntityTypeCache.Get<Rock.Model.Group>( true, rockContext ).Id );
        report.ReportFields = new System.Collections.Generic.List<ReportField>();

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var page = ( PaginatedResult<ReportItemResult> ) skill.GetReportItems( IdHasher.Instance.GetHash( report.Id ) ).GetContent();

        CollectionAssert.AreEqual( new[] { 2 }, page.Items.Select( i => i.Id ).ToArray() );
    }

    /// <summary>
    /// Seeds a direct message group with Id 1 and a small group with Id 2.
    /// </summary>
    private static void SeedDirectMessageAndSmallGroup( RockContext rockContext )
    {
        rockContext.Set<GroupType>().Add( new GroupType { Id = 70, Guid = Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid(), Name = "Direct Message" } );
        rockContext.Set<GroupType>().Add( new GroupType { Id = 71, Guid = Guid.NewGuid(), Name = "Small Group" } );
        rockContext.Set<Rock.Model.Group>().Add( new Rock.Model.Group { Id = 1, Guid = Guid.NewGuid(), Name = "Ted and Cindy", GroupTypeId = 70 } );
        rockContext.Set<Rock.Model.Group>().Add( new Rock.Model.Group { Id = 2, Guid = Guid.NewGuid(), Name = "Decker Group", GroupTypeId = 71 } );
    }

    #endregion
}
