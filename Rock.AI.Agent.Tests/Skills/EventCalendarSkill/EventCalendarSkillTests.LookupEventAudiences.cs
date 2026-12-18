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

using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Classes.Common;
using Rock.Configuration;
using Rock.Enums.AI.Agent;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.EventCalendarSkill;

public partial class EventCalendarSkillTests
{
    #region LookupEventAudiences

    [TestMethod]
    public void LookupEventAudiences_WithInactiveAudience_ReturnsOnlyActiveAudiences()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var audiences = SeedAudiences( rockContext, "Adults", "Retired Audience", "Students" );
        audiences[1].IsActive = false;

        var result = CreateSkill( scope.App, rockContext, null ).LookupEventAudiences();

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );

        var names = result.GetResults().Cast<KeyNameResult>().Select( a => a.Name ).ToList();

        CollectionAssert.AreEqual( new[] { "Adults", "Students" }, names );
        Assert.IsTrue( result.GetResults().Cast<KeyNameResult>().All( a => a.Guid.HasValue && a.IdKey != null ) );
    }

    [TestMethod]
    public void LookupEventAudiences_WithNoAudiences_ReturnsNoData()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedAudiences( rockContext );

        var result = CreateSkill( scope.App, rockContext, null ).LookupEventAudiences();

        Assert.AreEqual( ToolStatus.NoData, result.GetStatus() );
    }

    #endregion
}
