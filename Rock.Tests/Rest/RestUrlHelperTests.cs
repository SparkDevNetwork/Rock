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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Configuration;
using Rock.Rest.Utility;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.Rest;

/// <summary>
/// Tests the URLs that API endpoints return to the caller, such as the
/// location of a newly created record.
/// </summary>
[TestClass]
public class RestUrlHelperTests
{
    [TestMethod]
    [DataRow( "/", "http://localhost:6297", "api/v2/models/locations/113", "http://localhost:6297/api/v2/models/locations/113" )]
    [DataRow( "/", "https://rock.example.com/", "/api/v2/models/people/4", "https://rock.example.com/api/v2/models/people/4" )]
    [DataRow( "/Rock/", "https://www.example.com", "api/v2/models/locations/113", "https://www.example.com/Rock/api/v2/models/locations/113" )]
    [DataRow( "/", "", "api/v2/models/locations/113", "/api/v2/models/locations/113" )]
    public void GetAbsoluteUrl_ReturnsWorkingLink( string virtualRootPath, string rootUrlPath, string routePath, string expectedUrl )
    {
        var hostingMock = new Mock<IHostingSettings>( MockBehavior.Loose );
        hostingMock.Setup( a => a.VirtualRootPath ).Returns( virtualRootPath );

        using var app = TestHelper.CreateScopedRockApp( sc => sc.AddSingleton( hostingMock.Object ) );

        Assert.AreEqual( expectedUrl, RestUrlHelper.GetAbsoluteUrl( rootUrlPath, routePath ) );
    }
}
