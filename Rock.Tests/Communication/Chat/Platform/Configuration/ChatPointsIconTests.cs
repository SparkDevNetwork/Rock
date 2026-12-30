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
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Configuration;

namespace Rock.Tests.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// What a file has to be to become the picture of a point. Which files Rock holds may be one is
    /// proven against a database in ChatPointsSettingsDatabaseTests.
    /// </summary>
    [TestClass]
    public class ChatPointsIconTests
    {
        private static readonly byte[] PngMark = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        [TestMethod]
        [DataRow( 96, 96, true )]
        [DataRow( 1, 1, true )]
        [DataRow( 97, 96, false )]
        [DataRow( 96, 97, false )]
        [DataRow( 0, 96, false )]
        [DataRow( 256 + 96, 96, false, DisplayName = "wide by its second byte" )]
        [DataRow( 96, ( 1 << 24 ) + 96, false, DisplayName = "tall by its first byte" )]
        public void IsSmallPng_TakesOneNoLargerThanChatDraws( int width, int height, bool isTaken )
        {
            Assert.AreEqual( isTaken, ChatPointsIcon.IsSmallPng( new MemoryStream( Png( width, height ) ) ) );
        }

        [TestMethod]
        public void IsSmallPng_GoesByTheFileItself()
        {
            Assert.IsFalse( ChatPointsIcon.IsSmallPng( null ) );
            Assert.IsFalse( ChatPointsIcon.IsSmallPng( new MemoryStream() ) );
            Assert.IsFalse( ChatPointsIcon.IsSmallPng( new MemoryStream( Png( 96, 96 ).Take( 19 ).ToArray() ) ), "one cut off in its size" );
            Assert.IsFalse( ChatPointsIcon.IsSmallPng( new MemoryStream( System.Text.Encoding.UTF8.GetBytes( "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>1</script></svg>" ) ) ) );
            Assert.IsFalse( ChatPointsIcon.IsSmallPng( new MemoryStream( new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }.Concat( Png( 96, 96 ) ).ToArray() ) ), "a JPEG with a PNG inside" );
        }

        [TestMethod]
        public void UrlOf_WithNone_IsNull()
        {
            Assert.IsNull( ChatPointsIcon.UrlOf( null ) );
        }

        /// <summary>
        /// The start of a PNG of a size, which is all that is read of one.
        /// </summary>
        private static byte[] Png( int width, int height )
        {
            byte[] Side( int pixels ) => new[] { ( byte ) ( pixels >> 24 ), ( byte ) ( pixels >> 16 ), ( byte ) ( pixels >> 8 ), ( byte ) pixels };

            return PngMark.Concat( new byte[] { 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 } )
                .Concat( Side( width ) ).Concat( Side( height ) ).Concat( new byte[] { 8, 6, 0, 0, 0 } ).ToArray();
        }
    }
}
