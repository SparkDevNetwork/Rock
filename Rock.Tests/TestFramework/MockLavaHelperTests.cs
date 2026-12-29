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
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Lava;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.TestFramework
{
    /// <summary>
    /// Tests for <see cref="MockLavaHelper"/>.
    /// </summary>
    [TestClass]
    public class MockLavaHelperTests
    {
        [TestMethod]
        public void CreateScopedLavaEngine_RendersRockFilters()
        {
            using ( TestHelper.CreateScopedRockApp() )
            using ( MockLavaHelper.CreateScopedLavaEngine() )
            {
                // The Rock.Lava.LavaFilters class provides the ToJSON filter.
                var result = "{{ 'Ted' | Append:' Decker' | ToJSON }}".ResolveMergeFields( new LavaDataDictionary() );

                Assert.AreEqual( "\"Ted Decker\"", result );
            }
        }

        [TestMethod]
        public void CreateScopedLavaEngine_WhenDisposed_RestoresPreviousEngine()
        {
            var previousEngine = LavaService.GetCurrentEngine();

            using ( TestHelper.CreateScopedRockApp() )
            {
                using ( MockLavaHelper.CreateScopedLavaEngine() )
                {
                    Assert.AreNotSame( previousEngine, LavaService.GetCurrentEngine() );
                }

                Assert.AreSame( previousEngine, LavaService.GetCurrentEngine() );
            }
        }
    }
}
