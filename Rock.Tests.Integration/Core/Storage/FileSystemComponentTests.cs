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

using System;
using System.IO;
using System.Linq;

#if NETFRAMEWORK
using Http.TestLibrary;
#endif

using Microsoft.VisualStudio.TestTools.UnitTesting;

#if NET
using Moq;
#endif

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
#if NET
using Rock.Net;
#endif
using Rock.Storage.AssetStorage;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Core.Storage
{
    /// <summary>
    /// This class tests the FileSystem storage component. It currently requires
    /// that your storage provider be defined in Rock with ID #3.
    /// </summary>
    /// <remarks>
    /// Some data under the TestData folder is needed for these tests.  These are auto-magically copied
    /// from the build output directory to the deployment directory as described here:
    /// https://stackoverflow.com/questions/3738819/do-mstest-deployment-items-only-work-when-present-in-the-project-test-settings-f?rq=1
    /// </remarks>
    [TestClass]
    [DeploymentItem( @"TestData\", "TestData" )]
    public class FileSystemComponentTests : DatabaseTestsBase
    {
        /// <summary>
        /// The name of the folder, in the root of the web site, that the tests
        /// create their files in. It is unique so that test runs at the same time,
        /// such as one for each target framework, don't share files.
        /// </summary>
        private static readonly string _rootFolder = $"TestFolder_{Guid.NewGuid():N}";

        private static string webContentFolder = string.Empty;
        private static string physicalWebRoot = string.Empty;
        private static string appDataTempFolder = string.Empty;

        [TestInitialize]
        public void Initialize()
        {
            // Set up a fake webContentFolder that we will use with the Asset Storage component
            webContentFolder = Path.Combine( TestContext.DeploymentDirectory, "TestData", "Content" );
            Directory.CreateDirectory( webContentFolder );

            appDataTempFolder = Path.Combine( TestContext.DeploymentDirectory, "App_Data", $"{System.Guid.NewGuid()}" );
            Directory.CreateDirectory( appDataTempFolder );

            // The storage component maps its paths to the real web site folder.
            physicalWebRoot = RockApp.Current.MapPath( "~/" );
        }

        [ClassCleanup]
        public static void CleanupFolder()
        {
            // WARNING: Only delete if this is the TestFolder/Content folder we setup.
            if ( webContentFolder.EndsWith( Path.DirectorySeparatorChar + Path.Combine( "TestData", "Content" ) ) )
            {
                Directory.Delete( webContentFolder, recursive: true );
            }

            if ( !string.IsNullOrEmpty( appDataTempFolder ) )
            {
                Directory.Delete( appDataTempFolder, recursive: true );
            }

            var physicalRootFolder = Path.Combine( physicalWebRoot, _rootFolder );

            if ( Directory.Exists( physicalRootFolder ) )
            {
                Directory.Delete( physicalRootFolder, recursive: true );
            }
        }

        private AssetStorageProvider GetAssetStorageProvider()
        {
            var assetStorageService = new AssetStorageProviderService( RockApp.Current.CreateRockContext() );
            AssetStorageProvider assetStorageProvider = assetStorageService.Get( 1 ); // this is the stock, local file system provider
            assetStorageProvider.LoadAttributes();
            assetStorageProvider.SetAttributeValue( "RootFolder", _rootFolder );

            return assetStorageProvider;
        }

        [TestMethod]
        public void TestCreateFolder()
        {
#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                Asset asset = new Asset();
                asset.Name = _rootFolder;
                asset.Type = AssetType.Folder;

                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, asset ) );
            }
        }

        [TestMethod]
        public void TestCreateFoldersInTestFolder()
        {
#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, new Asset { Name = "TestFolderA", Type = AssetType.Folder } ) );
                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, new Asset { Key = $"{_rootFolder}/TestFolderA/A1", Type = AssetType.Folder } ) );
                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, new Asset { Name = "TestFolderB", Type = AssetType.Folder } ) );
                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, new Asset { Name = "TestFolderC", Type = AssetType.Folder } ) );
                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, new Asset { Name = "TestFolderD", Type = AssetType.Folder } ) );
                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, new Asset { Key = $"{_rootFolder}/TestFolderE/E1/E1a", Type = AssetType.Folder } ) );
                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, new Asset { Key = $"{_rootFolder}/TestFolderE/E2/E2a", Type = AssetType.Folder } ) );
                Assert.IsTrue( fileSystemComponent.CreateFolder( assetStorageProvider, new Asset { Key = $"{_rootFolder}/TestFolderE/E3/E3a", Type = AssetType.Folder } ) );
            }
        }

        [TestMethod]
        public void TestUploadObjectByKey()
        {
            TestCreateFolder();

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                Asset asset = new Asset();
                asset.Type = AssetType.File;
                asset.Key = ( $"{_rootFolder}/TestFolderA/TestUploadObjectByKey.jpg" );
                asset.AssetStream = new FileStream( "TestData/test.jpg", FileMode.Open );

                Assert.IsTrue( fileSystemComponent.UploadObject( assetStorageProvider, asset ) );
            }
        }

        [TestMethod]
        public void TestUploadObjectByName()
        {
            TestCreateFolder();

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                Asset asset = new Asset();
                asset.Type = AssetType.File;
                asset.Name = ( "TestFolderA/TestUploadObjectByName.jpg" );
                asset.AssetStream = new FileStream( "TestData/test.jpg", FileMode.Open );

                Assert.IsTrue( fileSystemComponent.UploadObject( assetStorageProvider, asset ) );
            }
        }

        [TestMethod]
        public void TestListFoldersInFolder()
        {
            TestCreateFoldersInTestFolder();

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var assets = fileSystemComponent.ListFoldersInFolder( assetStorageProvider, new Asset { Key = $"~/{_rootFolder}", Type = AssetType.Folder } );

                Assert.IsTrue( assets.Any( a => a.Key == $"~/{_rootFolder}/TestFolderA/" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderB" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderC" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderD" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderE" ) );
                Assert.IsFalse( assets.Any( a => a.Name == "A1" ) );
                Assert.IsFalse( assets.Any( a => a.Name == "E1" ) );
                Assert.IsFalse( assets.Any( a => a.Name == "E1a" ) );
            }
        }

        [TestMethod]
        public void TestListFilesInFolder()
        {
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByName.jpg" );
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByKey.jpg" );
            TestUploadObjectByName();

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var assets = fileSystemComponent.ListFilesInFolder( assetStorageProvider, new Asset { Key = $"{_rootFolder}/TestFolderA", Type = AssetType.Folder } );

                Assert.IsTrue( assets.Any( a => a.Name == "TestUploadObjectByName.jpg" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestUploadObjectByKey.jpg" || a.Name == "TestUploadObjectByKeyRenamed.jpg" ) );
                Assert.IsFalse( assets.Any( a => a.Name == "A1" ) );

                var uri = new Uri( assets.Single( a => a.Name == "TestUploadObjectByName.jpg" ).Uri );

                Assert.AreEqual( $"/{_rootFolder}/TestFolderA/TestUploadObjectByName.jpg", uri.AbsolutePath );
            }
        }

        [TestMethod]
        public void TestListObjects()
        {
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByName.jpg" );
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByKey.jpg" );
            TestCreateFoldersInTestFolder();

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var assets = fileSystemComponent.ListObjects( assetStorageProvider );

                Assert.IsTrue( assets.Any( a => a.Name == "TestUploadObjectByName.jpg" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestUploadObjectByKey.jpg" || a.Name == "TestUploadObjectByKeyRenamed.jpg" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderA" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderB" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderC" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderD" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestFolderE" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "A1" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "E1" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "E2" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "E3" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "E1a" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "E2a" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "E3a" ) );
            }
        }

        [TestMethod]
        public void TestListObjectsInFolder()
        {
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByName.jpg" );
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByKey.jpg" );
            EnsureFolder( $"{_rootFolder}/TestFolderA/A1" );

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var assets = fileSystemComponent.ListObjectsInFolder( assetStorageProvider, new Asset { Key = $"{_rootFolder}/TestFolderA", Type = AssetType.Folder } );

                Assert.IsTrue( assets.Any( a => a.Name == "TestUploadObjectByName.jpg" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "TestUploadObjectByKey.jpg" || a.Name == "TestUploadObjectByKeyRenamed.jpg" ) );
                Assert.IsTrue( assets.Any( a => a.Name == "A1" ) );
            }
        }

        [TestMethod]
        public void TestRenameAsset()
        {
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByKey.jpg" );
            EnsureFileNotExists( $"{_rootFolder}/TestFolderA/TestUploadObjectByKeyRenamed.jpg" );

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var asset = new Asset();
                asset.Type = AssetType.File;
                asset.Key = $"{_rootFolder}/TestFolderA/TestUploadObjectByKey.jpg";

                Assert.IsTrue( fileSystemComponent.RenameAsset( assetStorageProvider, asset, "TestUploadObjectByKeyRenamed.jpg" ) );
            }
        }

        [TestMethod]
        public void TestGetObject()
        {
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByKeyRenamed.jpg" );

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var asset = new Asset();
                asset.Type = AssetType.File;
                asset.Key = $"{_rootFolder}/TestFolderA/TestUploadObjectByKeyRenamed.jpg";

                var downloadedAsset = fileSystemComponent.GetObject( assetStorageProvider, asset, false );

                using ( FileStream fs = new FileStream( Path.Combine( appDataTempFolder, @"TestGetObjectDownloaded.jpg" ), FileMode.Create ) )
                using ( downloadedAsset.AssetStream )
                {
                    downloadedAsset.AssetStream.CopyTo( fs );
                }
            }
        }

        [TestMethod]
        public void TestCreateDownloadLink()
        {
#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var asset = new Asset();
                asset.Type = AssetType.File;
                asset.Key = $"{_rootFolder}/TestFolderA/TestUploadObjectByKeyRenamed.jpg";

                string link = fileSystemComponent.CreateDownloadLink( assetStorageProvider, asset );

                Uri uri = null;

                Assert.IsTrue( Uri.TryCreate( link, UriKind.Absolute, out uri ) );
                Assert.IsNotNull( uri );
            }
        }

#if NET
        [TestMethod]
        public void TestUrlsUseAddressOfCurrentRequest()
        {
            EnsureFile( $"{_rootFolder}/TestFolderA/TestUploadObjectByName.jpg" );

            var requestContextMock = new Mock<RockRequestContext>( MockBehavior.Loose );
            requestContextMock.Setup( c => c.RootUrlPath ).Returns( "https://rock.example.com" );

            var accessor = new RockRequestContextAccessor { RockRequestContext = requestContextMock.Object };

            try
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();
                var asset = new Asset { Key = $"{_rootFolder}/TestFolderA/TestUploadObjectByName.jpg", Type = AssetType.File };
                var expectedUrl = $"https://rock.example.com/{_rootFolder}/TestFolderA/TestUploadObjectByName.jpg";

                Assert.AreEqual( expectedUrl, fileSystemComponent.CreateDownloadLink( assetStorageProvider, asset ) );
                Assert.AreEqual( expectedUrl, fileSystemComponent.GetObject( assetStorageProvider, asset, false ).Uri );
            }
            finally
            {
                accessor.RockRequestContext = null;
            }
        }
#endif

        [TestMethod]
        public void TestDeleteAssetFile()
        {
            EnsureFile( $"{_rootFolder}/DELETEFILE.jpg" );

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var asset = new Asset();
                asset.Type = AssetType.File;
                asset.Key = $"{_rootFolder}/DELETEFILE.jpg";

                Assert.IsTrue( fileSystemComponent.DeleteAsset( assetStorageProvider, asset ) );
            }
        }

        [TestMethod]
        public void TestDeleteAssetFolder()
        {
            EnsureFolder( $"{_rootFolder}/TestFolderDELETEME" );

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var fileSystemComponent = assetStorageProvider.GetAssetStorageComponent();

                var asset = new Asset();
                asset.Type = AssetType.Folder;
                asset.Key = $"{_rootFolder}/TestFolderDELETEME";

                Assert.IsTrue( fileSystemComponent.DeleteAsset( assetStorageProvider, asset ) );
            }
        }

        #region Utility Methods to help us fake the HttpContext

        /// <summary>
        /// Ensures the path and file exists for the upcoming test.
        /// </summary>
        /// <param name="file">The file.</param>
        private static void EnsureFile( string file )
        {
            var pathAndFile = Path.Combine( physicalWebRoot, file );
            var path = Path.GetDirectoryName( pathAndFile );
            var filename = Path.GetFileName( pathAndFile );
            Directory.CreateDirectory( path );
            if ( !string.IsNullOrEmpty( filename ) )
            {
                File.Copy( "TestData/test.jpg", pathAndFile, true );
            }
        }

        /// <summary>
        /// Ensures the file does not exist for the upcoming test.
        /// </summary>
        /// <param name="file">The file.</param>
        private static void EnsureFileNotExists( string file )
        {
            var pathAndFile = Path.Combine( physicalWebRoot, file );
            if ( File.Exists( pathAndFile ) )
            {
                File.Delete( pathAndFile );
            }
        }

        /// <summary>
        /// Ensures the folder exists for the upcoming test.
        /// </summary>
        /// <param name="foldername">The foldername.</param>
        private static void EnsureFolder( string foldername )
        {
            var path = Path.Combine( physicalWebRoot, foldername );
            Directory.CreateDirectory( path );
        }
        #endregion

    }
}
