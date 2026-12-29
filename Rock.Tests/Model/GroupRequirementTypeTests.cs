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

using Rock.Model;

namespace Rock.Tests.Model
{
    [TestClass]
    public class GroupRequirementTypeTests
    {
        [TestMethod]
        public void GetSqlParameters_WithGroupAndPerson_ReturnsTheirIds()
        {
            var groupRequirementType = new GroupRequirementType { Id = 4 };
            var group = new Group { Id = 12, GroupTypeId = 25 };
            var person = new Person { Id = 7 };

            var parameters = groupRequirementType.GetSqlParameters( group, person );

            Assert.AreEqual<object>( 7, parameters["PersonId"] );
            Assert.AreEqual<object>( 12, parameters["GroupId"] );
            Assert.AreEqual<object>( 25, parameters["GroupTypeId"] );
            Assert.AreEqual<object>( 4, parameters["GroupRequirementTypeId"] );
        }

        [TestMethod]
        public void GetSqlParameters_WithoutPerson_PassesDatabaseNullForPersonId()
        {
            var groupRequirementType = new GroupRequirementType { Id = 4 };
            var group = new Group { Id = 12, GroupTypeId = 25 };

            var parameters = groupRequirementType.GetSqlParameters( group, null );

            Assert.AreEqual<object>( DBNull.Value, parameters["PersonId"] );
            Assert.AreEqual<object>( 12, parameters["GroupId"] );
        }

        [TestMethod]
        public void GetSqlParameters_WithoutGroup_PassesDatabaseNullForGroupIds()
        {
            var groupRequirementType = new GroupRequirementType { Id = 4 };

            var parameters = groupRequirementType.GetSqlParameters( null, null );

            Assert.AreEqual<object>( DBNull.Value, parameters["GroupId"] );
            Assert.AreEqual<object>( DBNull.Value, parameters["GroupTypeId"] );
            Assert.AreEqual<object>( 4, parameters["GroupRequirementTypeId"] );
        }
    }
}
