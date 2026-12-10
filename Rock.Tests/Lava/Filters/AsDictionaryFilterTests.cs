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

using Rock.Lava.Filters;
using Rock.Model;

namespace Rock.Tests.Lava.Filters
{
    /// <summary>
    /// Tests for the AsDictionary filter and the dictionary filters that build on it.
    /// </summary>
    [TestClass]
    public class AsDictionaryFilterTests
    {
        /*
            12/10/26 - JMH

            These tests call the filter methods directly instead of rendering a template.
            The Lava test helpers differ between version branches, and direct calls let
            the same file compile on every branch it merges into.

            Reason: Keep the tests buildable on every version branch.
        */

        /// <summary>
        /// AsDictionary on an entity should leave out properties hidden from Lava.
        /// </summary>
        [TestMethod]
        public void AsDictionary_OnEntityPropertyHiddenFromLava_OmitsKey()
        {
            var login = new UserLogin { UserName = "tdecker", Password = "hidden-hash-1" };

            var dictionary = TemplateFilters.AsDictionary( login );
            var keys = TemplateFilters.AllKeysFromDictionary( login ).ToList();

            Assert.IsFalse( dictionary.ContainsKey( "Password" ) );
            Assert.IsFalse( keys.Contains( "Password" ) );
        }

        /// <summary>
        /// AsDictionary on an entity should keep properties visible to Lava.
        /// </summary>
        [TestMethod]
        public void AsDictionary_OnEntityPropertyVisibleToLava_ReturnsValue()
        {
            var login = new UserLogin { UserName = "tdecker", Password = "hidden-hash-1" };

            var dictionary = TemplateFilters.AddToDictionary( login, "Extra", "1" );

            Assert.AreEqual( "tdecker", dictionary["UserName"] );
            Assert.AreEqual( "1", dictionary["Extra"] );
        }
    }
}
