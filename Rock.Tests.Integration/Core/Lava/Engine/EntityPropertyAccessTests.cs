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

using Rock.Configuration;
using Rock.Data;
using Rock.Lava;
using Rock.Model;
using Rock.Tests.Lava.Shared;

namespace Rock.Tests.Integration.Core.Lava.Engine
{
    [TestClass]
    public class EntityPropertyAccessTests : LavaIntegrationTestBase
    {
        #region Filter Tests: Attribute

        /// <summary>
        /// Accessing the AttributeValues collection of an entity returns the Attribute values.
        /// </summary>
        [TestMethod]
        public void EntityPropertyAccess_ForPersonAttributeValues_ReturnsCorrectValues()
        {
            var rockContext = RockApp.Current.CreateRockContext();

            var testPerson = new PersonService( rockContext ).Queryable().First( x => x.NickName == "Ted" && x.LastName == "Decker" );

            testPerson.LoadAttributes();

            var values = new LavaDataDictionary { { "Person", testPerson } };

            var input = @"
{%- for av in Person.AttributeValues -%}
    {%- if av.ValueFormatted != null and av.ValueFormatted != '' -%}
        [{{ av.AttributeName }}: {{ av.ValueFormatted }}]
    {%- endif -%}
{%- endfor -%}
";
            // A sample of Ted's attribute values, as the sample data loads them.
            // The full list is long and changes with the sample data, so the
            // test checks that values of several field types come through.
            var expectedValues = new[]
            {
                "[Employer: Rock Solid Church]",
                "[Position: Outreach Pastor]",
                "[Baptism Date: 9/13/2004]",
                "[Adaptive D: 62]",
                "[Personality Type: ID]"
            };

            var options = new LavaRenderOptions() { MergeFields = values };

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var output = LavaRenderTestHelper.Render( engine, input, options );

                foreach ( var expectedValue in expectedValues )
                {
                    Assert.Contains( expectedValue, output );
                }
            } );
        }

        #endregion
    }
}
