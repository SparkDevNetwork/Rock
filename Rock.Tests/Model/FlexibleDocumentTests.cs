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

using Rock.Model;

namespace Rock.Tests.Model
{
    /// <summary>
    /// Verifies the entity rule that a flexible document's ContentJson, when
    /// present, is a single JSON object, so every write path is held to it.
    /// </summary>
    [TestClass]
    public class FlexibleDocumentTests
    {
        [TestMethod]
        public void IsValid_WithObjectContent_ReturnsTrue()
        {
            var document = CreateDocument( "{\"status\":\"open\",\"items\":[1,2]}" );

            Assert.IsTrue( document.IsValid, GetErrors( document ) );
        }

        [TestMethod]
        public void IsValid_WithNullContent_ReturnsTrue()
        {
            var document = CreateDocument( null );

            Assert.IsTrue( document.IsValid, GetErrors( document ) );
        }

        [TestMethod]
        public void IsValid_WithEmptyContent_LeavesItToTheDatabase()
        {
            // An empty string was never caught by entity validation; the
            // ISJSON check constraint still refuses it, so this is unchanged.
            var document = CreateDocument( "   " );

            Assert.IsTrue( document.IsValid, GetErrors( document ) );
        }

        [TestMethod]
        public void IsValid_WithArrayContent_ReturnsFalseWithMessage()
        {
            var document = CreateDocument( "[{\"status\":\"open\"}]" );

            Assert.IsFalse( document.IsValid );
            StringAssert.Contains( GetErrors( document ), "ContentJson must be a JSON object" );
        }

        [TestMethod]
        public void IsValid_WithScalarContent_ReturnsFalse()
        {
            Assert.IsFalse( CreateDocument( "42" ).IsValid );
            Assert.IsFalse( CreateDocument( "\"text\"" ).IsValid );
        }

        [TestMethod]
        public void IsValid_WithMalformedContent_ReturnsFalse()
        {
            Assert.IsFalse( CreateDocument( "{ \"status\": " ).IsValid );
        }

        private static FlexibleDocument CreateDocument( string contentJson )
        {
            return new FlexibleDocument
            {
                FlexibleDocumentModelId = 1,
                Name = "Test",
                ContentJson = contentJson
            };
        }

        private static string GetErrors( FlexibleDocument document )
        {
            return string.Join( " | ", document.ValidationResults.Select( r => r.ErrorMessage ) );
        }
    }
}
