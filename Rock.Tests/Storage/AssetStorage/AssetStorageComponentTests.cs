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

using Rock.Storage.AssetStorage;

namespace Rock.Tests.Storage.AssetStorage
{
    /// <summary>
    /// Unit tests for the root folder check in <see cref="AssetStorageComponent"/>.
    /// </summary>
    [TestClass]
    public class AssetStorageComponentTests
    {
        [TestMethod]
        [DataRow( "/media/", "/media/" )]
        [DataRow( "/media/", "/media/photo.jpg" )]
        [DataRow( "/media/", "/media/sub/folder/" )]
        [DataRow( "/media/", "media/sub/photo.jpg" )]
        [DataRow( "/media", "/media/photo.jpg" )]
        [DataRow( "/media", "media/photo.jpg" )]
        [DataRow( " /media/ ", "/media/photo.jpg" )]
        [DataRow( " /media/ ", "media/photo.jpg" )]
        [DataRow( "media/", "media/photo.jpg" )]
        [DataRow( "media", "media/" )]
        public void IsKeyWithinRoot_WithKeyInsideRoot_ReturnsTrue( string rootFolder, string key )
        {
            Assert.IsTrue( AssetStorageComponent.IsKeyWithinRoot( rootFolder, key ) );
        }

        [TestMethod]
        [DataRow( "/media/", "" )]
        [DataRow( "/media/", "/" )]
        [DataRow( "/media/", "/other/photo.jpg" )]
        [DataRow( "/media/", "other/photo.jpg" )]
        [DataRow( "/media/", "/media-private/photo.jpg" )]
        [DataRow( "/media/", "/mediaphoto.jpg" )]
        [DataRow( "/media/", "/MEDIA/photo.jpg" )]
        [DataRow( "media/", "/media/photo.jpg" )]
        [DataRow( "/media/", null )]
        public void IsKeyWithinRoot_WithKeyOutsideRoot_ReturnsFalse( string rootFolder, string key )
        {
            Assert.IsFalse( AssetStorageComponent.IsKeyWithinRoot( rootFolder, key ) );
        }

        [TestMethod]
        [DataRow( "/media/", "/media/../other/photo.jpg" )]
        [DataRow( "/media/", "media/../other/photo.jpg" )]
        [DataRow( "/media/", "/media/sub/../../photo.jpg" )]
        [DataRow( "/media/", "/media/..\\other/photo.jpg" )]
        [DataRow( "/media/", "/media/%2e%2e/other/photo.jpg" )]
        [DataRow( "/media/", "/media/%2E%2E%2Fother/photo.jpg" )]
        [DataRow( "/media/", "/media/.." )]
        [DataRow( "", "../other-container/photo.jpg" )]
        [DataRow( "/", "/../other-container/photo.jpg" )]
        [DataRow( null, "folder/../../photo.jpg" )]
        public void IsKeyWithinRoot_WithParentFolderSegment_ReturnsFalse( string rootFolder, string key )
        {
            Assert.IsFalse( AssetStorageComponent.IsKeyWithinRoot( rootFolder, key ) );
        }

        [TestMethod]
        [DataRow( null, "" )]
        [DataRow( "", "" )]
        [DataRow( "", "/" )]
        [DataRow( "  ", "anything/photo.jpg" )]
        [DataRow( "/", "/" )]
        [DataRow( "/", "anything/photo.jpg" )]
        [DataRow( " / ", "/anything/photo.jpg" )]
        public void IsKeyWithinRoot_WithBlankRoot_AllowsWholeContainer( string rootFolder, string key )
        {
            Assert.IsTrue( AssetStorageComponent.IsKeyWithinRoot( rootFolder, key ) );
        }

        [TestMethod]
        [DataRow( "/media/", "/media/my..photo.jpg" )]
        [DataRow( "/media/", "/media/...hidden/photo.jpg" )]
        [DataRow( "/media/", "/media/sub/..x/photo.jpg" )]
        public void IsKeyWithinRoot_WithDotsInsideName_ReturnsTrue( string rootFolder, string key )
        {
            Assert.IsTrue( AssetStorageComponent.IsKeyWithinRoot( rootFolder, key ) );
        }
    }
}
