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

namespace Rock.Tests.Data
{
    /// <summary>
    /// Tests the parts of the check on list source settings that don't need a
    /// database. The rest is in the integration tests.
    /// </summary>
    [TestClass]
    public class ListSourceGuardTests
    {
        #region Field Helper

        [TestMethod]
        [DataRow( "SELECT 1 FROM x", true )]
        [DataRow( "select 1 from x", true )]
        [DataRow( "{{ 'x' }}", true )]
        [DataRow( "{% assign x = 1 %}", true )]
        [DataRow( "{[ shortcode ]}", true )]
        [DataRow( "SEL/- comment -/ECT 1 FR/- comment -/OM x", true )]
        [DataRow( "SELE//- comment\nCT 1 FROM x", true )]
        [DataRow( "1^One,2^Two", false )]
        [DataRow( "1/2,{", false )]
        [DataRow( "Select", false )]
        [DataRow( " ", false )]
        [DataRow( null, false )]
        public void IsDynamicListSource_DetectsSqlAndLava( string listSource, bool expected )
        {
            Assert.AreEqual( expected, Rock.Field.Helper.IsDynamicListSource( listSource ) );
        }

        [TestMethod]
        [DataRow( "SELECT 1\r\nFROM x", true )]
        [DataRow( " SELECT 1\nFROM x\n", true )]
        [DataRow( "SELECT 1 FROM x", false )]
        [DataRow( "select 1\nfrom x", false )]
        [DataRow( null, false )]
        public void IsSameListSource_OnlyIgnoresLineEndingsAndSurroundingWhitespace( string listSource, bool expected )
        {
            Assert.AreEqual( expected, Rock.Field.Helper.IsSameListSource( "SELECT 1\nFROM x", listSource ) );
        }

        #endregion
    }
}
