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
#if NETFRAMEWORK
using System.Collections.Generic;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Model;
using Rock.Rest;
using System.Web.Http;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.TestFramework
{
    /// <summary>
    /// Tests for <see cref="MockControllerHelper"/>.
    /// </summary>
    [TestClass]
    public class MockControllerHelperTests
    {
        [TestMethod]
        public void CreateController_WithoutOptions_IsAnonymousRequest()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var controller = MockControllerHelper.CreateController<TestController>();

                Assert.IsNotNull( controller.RockRequestContext );
                Assert.IsNull( controller.RockRequestContext.CurrentPerson );
                Assert.IsNull( controller.GetPersonForTest() );
            }
        }

        [TestMethod]
        public void CreateController_WithPerson_ProvidesPersonBothWays()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var person = new Person { Id = 1001 };

                var controller = MockControllerHelper.CreateController<TestController>( new MockControllerOptions { CurrentPerson = person } );

                Assert.AreSame( person, controller.RockRequestContext.CurrentPerson );
                Assert.AreSame( person, controller.GetPersonForTest() );
            }
        }

        [TestMethod]
        public void CreateController_WithQueryParameters_AddsThemToRequest()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var controller = MockControllerHelper.CreateController<TestController>( new MockControllerOptions
                {
                    QueryParameters = new Dictionary<string, string> { ["name"] = "Ted & Cindy" }
                } );

                Assert.AreEqual( "Ted & Cindy", controller.Request.GetQueryString( "name" ) );
                Assert.AreEqual( "Ted & Cindy", controller.RockRequestContext.GetPageParameter( "name" ) );
            }
        }

        [TestMethod]
        public void CreateController_WithNullQueryParameters_HasNoParameters()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var controller = MockControllerHelper.CreateController<TestController>( new MockControllerOptions { QueryParameters = null } );

                Assert.IsEmpty( controller.RockRequestContext.GetPageParameters() );
            }
        }

        [TestMethod]
        public void CreateController_WithConstructorParameter_UsesRegisteredService()
        {
            var service = new TestService();

            using ( TestHelper.CreateScopedRockApp( sc => sc.AddSingleton( service ) ) )
            {
                var controller = MockControllerHelper.CreateController<TestServiceController>();

                Assert.AreSame( service, controller.Service );
            }
        }

        /// <summary>
        /// A controller that makes the protected members of the base class available.
        /// </summary>
        private class TestController : ApiControllerBase
        {
            public Person GetPersonForTest()
            {
                return GetPerson();
            }
        }

        /// <summary>
        /// A controller that needs a service.
        /// </summary>
        private class TestServiceController : ApiControllerBase
        {
            public TestService Service { get; }

            public TestServiceController( TestService service )
            {
                Service = service;
            }
        }

        /// <summary>
        /// A service with no behavior.
        /// </summary>
        private class TestService
        {
        }
    }
}
#endif
