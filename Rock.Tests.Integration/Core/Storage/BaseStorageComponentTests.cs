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

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Storage.AssetStorage;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Core.Storage
{
    public abstract class BaseStorageComponentTests : DatabaseTestsBase
    {
        protected static System.Guid _assetStorageProviderServiceGuid;

        private static string webContentFolder = string.Empty;
        private static byte[] _testTextFileBytes = File.ReadAllBytes( @"TestData\TextDoc.txt" );
        private static byte[] _testJpgFileBytes = File.ReadAllBytes( @"TestData\test.jpg" );

        protected static void ClassInitialize( TestContext context )
        {
            webContentFolder = Path.Combine( context.DeploymentDirectory, "TestData", "Content" );
            EnsureFolder( webContentFolder );

            SeedIntialData();
        }

        protected static void InternalClassCleanup()
        {
            var assetStorageProviderService = new AssetStorageProviderService( RockApp.Current.CreateRockContext() );
            var assetStorageProvider = assetStorageProviderService.Get( _assetStorageProviderServiceGuid );
            var storageComponent = assetStorageProvider.GetAssetStorageComponent();

            var unitTestFolder = new Asset
            {
                Key = assetStorageProvider.GetAttributeValue( "RootFolder" ),
                Type = AssetType.Folder
            };

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var items = storageComponent.ListObjects( assetStorageProvider, unitTestFolder );
                foreach ( var item in items )
                {
                    if ( item.Key == unitTestFolder.Key )
                    {
                        continue;
                    }
                    storageComponent.DeleteAsset( assetStorageProvider, item );
                }
            }

            if ( !string.IsNullOrEmpty( webContentFolder ) )
            {
                try
                {
                    Directory.Delete( webContentFolder, recursive: true );
                }
                catch
                {
                    // do nothing.
                }
            }
        }

        protected AssetStorageProvider GetAssetStorageProvider()
        {
            var assetStorageProviderService = new AssetStorageProviderService( RockApp.Current.CreateRockContext() );
            AssetStorageProvider assetStorageProvider = assetStorageProviderService.Get( _assetStorageProviderServiceGuid );
            assetStorageProvider.LoadAttributes();
            return assetStorageProvider;
        }

        private static void EnsureFolder( string foldername )
        {
            var path = Path.Combine( webContentFolder, foldername );
            if ( !Directory.Exists( path ) )
            {
                Directory.CreateDirectory( path );
            }
        }

        private static void SeedIntialData()
        {
            var assetStorageProviderService = new AssetStorageProviderService( RockApp.Current.CreateRockContext() );
            var assetStorageProvider = assetStorageProviderService.Get( _assetStorageProviderServiceGuid );
            assetStorageProvider.LoadAttributes();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var rootAsset = new Asset
                {
                    Key = assetStorageProvider.GetAttributeValue( "RootFolder" ),
                    Type = AssetType.Folder
                };

                bool isSuccess = assetStorageComponent.CreateFolder( assetStorageProvider, rootAsset );
                if ( !isSuccess )
                {
                    Assert.Inconclusive( $"Unable to create root folder while seeding data" );
                }

                var parentFolder = new Asset();
                parentFolder.Name = "ParentFolder";
                parentFolder.Type = AssetType.Folder;

                isSuccess = assetStorageComponent.CreateFolder( assetStorageProvider, parentFolder );

                for ( var i = 1; i < 11; i++ )
                {
                    var testFolder = new Asset
                    {
                        Name = $"{parentFolder.Name}/TestFolder-{i}",
                        Type = AssetType.Folder
                    };

                    isSuccess = assetStorageComponent.CreateFolder( assetStorageProvider, testFolder );

                    assetStorageComponent.UploadObject( assetStorageProvider, new Asset
                    {
                        Name = $"{parentFolder.Name}/TestFile-{i}.txt",
                        AssetStream = new MemoryStream( _testTextFileBytes )
                    } );

                    assetStorageComponent.UploadObject( assetStorageProvider, new Asset
                    {
                        Name = $"{testFolder.Name}/TestFile-{i}.txt",
                        AssetStream = new MemoryStream( _testTextFileBytes )
                    } );
                }
            }
        }

        [TestMethod]
        public void GetObjectUsingAssetNameShouldReturnRequestedObject()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

            var expectedFileName = "TestFile-2.txt";
            var expectedFilePath = $"ParentFolder/TestFolder-2/{expectedFileName}";



#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var expectedAsset = new Asset
                {
                    Name = expectedFilePath,
                    Type = AssetType.File
                };

                var actualAsset = assetStorageComponent.GetObject( assetStorageProvider, expectedAsset );
                Assert.IsNotNull( actualAsset );
                Assert.AreEqual( expectedFileName, actualAsset.Name );

                var actualBytes = new byte[0];
                try
                {
                    using ( var actualStream = actualAsset.AssetStream )
                    {
                        var actualFile = new MemoryStream();
                        actualStream.CopyTo( actualFile );
                        actualBytes = actualFile.ReadBytesToEnd();
                    }
                }
                catch ( Exception ex )
                {
                    Assert.Fail( $"An exception occurred while trying to downloaded file. {ex.Message}" );
                }

                Assert.AreEqual( _testTextFileBytes.AsEnumerable<byte>(), actualBytes.AsEnumerable<byte>() );
            }
        }

        [TestMethod]
        public void GetObjectUsingAssetKeyShouldReturnRequestedObject()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

            var expectedFileName = "TestFile-1.txt";
            var expectedFilePath = $"{assetStorageProvider.GetAttributeValue( "RootFolder" )}/ParentFolder/TestFolder-1/{expectedFileName}";

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var expectedAsset = new Asset
                {
                    Key = expectedFilePath,
                    Type = AssetType.File
                };

                var actualAsset = assetStorageComponent.GetObject( assetStorageProvider, expectedAsset );
                Assert.IsNotNull( actualAsset );
                Assert.AreEqual( expectedFileName, actualAsset.Name );

                var actualBytes = new byte[0];
                try
                {
                    using ( var actualStream = actualAsset.AssetStream )
                    {
                        var actualFile = new MemoryStream();
                        actualStream.CopyTo( actualFile );
                        actualBytes = actualFile.ReadBytesToEnd();
                    }
                }
                catch ( Exception ex )
                {
                    Assert.Fail( $"An exception occurred while trying to downloaded file. {ex.Message}" );
                }

                Assert.AreEqual( _testTextFileBytes.AsEnumerable<byte>(), actualBytes.AsEnumerable<byte>() );
            }
        }

        [TestMethod]
        public void CreateFolderUsingAssetNameCreatesCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

            var rootAsset = new Asset
            {
                Key = assetStorageProvider.GetAttributeValue( "RootFolder" ),
                Type = AssetType.Folder
            };

            var expectedAsset = new Asset
            {
                Name = System.Guid.NewGuid().ToString(),
                Type = AssetType.Folder
            };

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var isFolderCreated = assetStorageComponent.CreateFolder( assetStorageProvider, expectedAsset );
                Assert.IsTrue( isFolderCreated );

                var assets = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, rootAsset );
                Assert.IsNotEmpty( assets );
                Assert.IsTrue( assets.Any( a => a.Type == AssetType.Folder && a.Name == expectedAsset.Name ) );

                bool isSuccess = assetStorageComponent.DeleteAsset( assetStorageProvider, expectedAsset );
                Assert.IsTrue( isSuccess, "New Created Folder can't be deleted in TestGoogleCreateFolderByName" );
            }
        }

        [TestMethod]
        public void CreateFolderUsingAssetKeyCreatesCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

            var expectedAsset = new Asset
            {
                Key = $"FolderCreateTest/{System.Guid.NewGuid().ToString()}",
                Type = AssetType.Folder
            };

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var isFolderCreated = assetStorageComponent.CreateFolder( assetStorageProvider, expectedAsset );
                Assert.IsTrue( isFolderCreated );

                var assets = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, new Asset { Key = "FolderCreateTest/", Type = AssetType.Folder } );
                Assert.IsNotEmpty( assets );
                Assert.IsTrue( assets.Any( a => a.Type == AssetType.Folder && a.Key == expectedAsset.Key ) );

                bool isSuccess = assetStorageComponent.DeleteAsset( assetStorageProvider, expectedAsset );
                Assert.IsTrue( isSuccess, "New Created Folder can't be deleted in TestGoogleCreateFolderByName" );
            }
        }

        [TestMethod]
        public void UploadObjectByNameShouldUploadCorrectly()
        {
#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

                var expectedFileName = $"{Guid.NewGuid().ToString()}.jpg";
                var expectedAsset = new Asset
                {
                    Name = $"ParentFolder/TestFolder-1/{expectedFileName}",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                bool hasUploaded = assetStorageComponent.UploadObject( assetStorageProvider, expectedAsset );
                Assert.IsTrue( hasUploaded );

                var actualAsset = assetStorageComponent.GetObject( assetStorageProvider, expectedAsset );
                Assert.IsNotNull( actualAsset );
                Assert.AreEqual( expectedFileName, actualAsset.Name );

                bool isSuccess = assetStorageComponent.DeleteAsset( assetStorageProvider, actualAsset );
                Assert.IsTrue( isSuccess, "New uploaded file can't be deleted in TestUploadObjectByName" );
            }
        }

        [TestMethod]
        public void UploadObjectByKeyShouldUploadCorrectly()
        {
#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

                var expectedFileName = $"{Guid.NewGuid().ToString()}.jpg";
                var expectedAsset = new Asset
                {
                    Key = $"ParentFolder/TestFolder-1/{expectedFileName}",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                bool hasUploaded = assetStorageComponent.UploadObject( assetStorageProvider, expectedAsset );
                Assert.IsTrue( hasUploaded );

                var actualAsset = assetStorageComponent.GetObject( assetStorageProvider, expectedAsset );
                Assert.IsNotNull( actualAsset );
                Assert.AreEqual( expectedFileName, actualAsset.Name );

                bool isSuccess = assetStorageComponent.DeleteAsset( assetStorageProvider, actualAsset );
                Assert.IsTrue( isSuccess, "New uploaded file can't be deleted in TestUploadObjectByName" );
            }
        }

        [TestMethod]
        public void ListObjectsShouldReturnAllObjectsFroRootFolderIfNoNameOrKeyIsPassed()
        {
#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

                var asset = new Asset();

                var assetList = assetStorageComponent.ListObjects( assetStorageProvider, asset );
                Assert.IsTrue( assetList.Any( a => a.Name == "ParentFolder" ) );
            }
        }

        [TestMethod]
        public void ListObjectsUsingAssetNameShouldReturnCorrectData()
        {
            var expectedCount = 10;
#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

                var asset = new Asset { Name = "ParentFolder", Type = AssetType.Folder };

                var assetList = assetStorageComponent.ListObjects( assetStorageProvider, asset );
                Assert.AreEqual( expectedCount, assetList.Count( f => f.Name.StartsWith( "TestFolder-" ) ) );
                Assert.AreEqual( expectedCount, assetList.Count( f => f.Name.StartsWith( "TestFile-" ) ) );
            }
        }

        [TestMethod]
        public void ListObjectsUsingAssetKeyShouldReturnCorrectData()
        {
#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetStorageProvider = GetAssetStorageProvider();
                var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
                var expectedFolderName = assetStorageProvider.GetAttributeValue( "RootFolder" );
                var asset = new Asset { Key = "/" };

                var assetList = assetStorageComponent.ListObjects( assetStorageProvider, asset );
                Assert.IsTrue( assetList.Any( a => a.Name == expectedFolderName ) );
            }
        }

        [TestMethod]
        public void ListObjectsInFolderUsingKeyShouldReturnCorrectData()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

            var asset = new Asset
            {
                Key = $"{assetStorageProvider.GetAttributeValue( "RootFolder" )}/ParentFolder/",
                Type = AssetType.Folder
            };

            var assetList = assetStorageComponent.ListObjectsInFolder( assetStorageProvider, asset );
            Assert.IsGreaterThanOrEqualTo( 10, assetList.Where( a => a.Type == AssetType.File ).Count() );
            for ( int i = 1; i <= 10; i++ )
            {
                Assert.IsTrue( assetList.Any( a => a.Name == $"TestFile-{i}.txt" ) );
            }

            Assert.IsGreaterThanOrEqualTo( 10, assetList.Where( a => a.Type == AssetType.Folder ).Count() );
            for ( int i = 1; i <= 10; i++ )
            {
                Assert.IsTrue( assetList.Any( a => a.Name == $"TestFolder-{i}" ) );
            }
        }

        [TestMethod]
        public void ListObjectsInFolderUsingNameShouldReturnCorrectData()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

            var asset = new Asset
            {
                Name = "ParentFolder",
                Type = AssetType.Folder
            };

            var assetList = assetStorageComponent.ListObjectsInFolder( assetStorageProvider, asset );
            Assert.IsGreaterThanOrEqualTo( 10, assetList.Where( a => a.Type == AssetType.File ).Count() );
            for ( int i = 1; i <= 10; i++ )
            {
                Assert.IsTrue( assetList.Any( a => a.Name == $"TestFile-{i}.txt" ) );
            }

            Assert.IsGreaterThanOrEqualTo( 10, assetList.Where( a => a.Type == AssetType.Folder ).Count() );
            for ( int i = 1; i <= 10; i++ )
            {
                Assert.IsTrue( assetList.Any( a => a.Name == $"TestFolder-{i}" ) );
            }
        }

        [TestMethod]
        public void ListFoldersInFolderUsingKeyShouldReturnCorrectData()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var expectedFolderCount = 10;

            var asset = new Asset
            {
                Key = $"{assetStorageProvider.GetAttributeValue( "RootFolder" )}/ParentFolder/",
                Type = AssetType.Folder
            };

            var assetList = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, asset );
            Assert.AreEqual( expectedFolderCount, assetList.Count() );
            Assert.AreEqual( expectedFolderCount, assetList.Count( f => f.Name.StartsWith( "TestFolder-" ) ) );
        }

        [TestMethod]
        public void ListFoldersInFolderUsingNameShouldReturnCorrectData()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var expectedFolderCount = 10;

            var asset = new Asset
            {
                Name = "ParentFolder",
                Type = AssetType.Folder
            };

            var assetList = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, asset );
            Assert.AreEqual( expectedFolderCount, assetList.Count() );
            Assert.AreEqual( expectedFolderCount, assetList.Count( f => f.Name.StartsWith( "TestFolder-" ) ) );
        }

        [TestMethod]
        public void ListFoldersInFolderWithoutNameOrKeyShouldReturnCorrectData()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var expectedFolderCount = 1;

            var assetList = assetStorageComponent.ListFoldersInFolder( assetStorageProvider );
            Assert.AreEqual( expectedFolderCount, assetList.Count() );
            Assert.AreEqual( expectedFolderCount, assetList.Count( f => f.Name.StartsWith( "ParentFolder" ) ) );
        }

        [TestMethod]
        public void RenameAssetUsingNameShouldWorkCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var originalFilename = $"{Guid.NewGuid().ToString()}.jpg";
            var newFilename = $"{Guid.NewGuid().ToString()}.jpg";
            var parentFolder = "ParentFolder";

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetToRename = new Asset
                {
                    Name = $"{parentFolder}/{originalFilename}",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                bool hasUploaded = assetStorageComponent.UploadObject( assetStorageProvider, assetToRename );
                Assert.IsTrue( hasUploaded );

                var isRenameSuccess = assetStorageComponent.RenameAsset( assetStorageProvider, assetToRename, newFilename );
                Assert.IsTrue( isRenameSuccess );


                var fileList = assetStorageComponent.ListFilesInFolder( assetStorageProvider, new Asset { Name = parentFolder, Type = AssetType.Folder } );
                Assert.IsNotNull( fileList );

                var expectedAsset = fileList.FirstOrDefault( a => a.Name == newFilename );
                Assert.IsNotNull( expectedAsset );

                Assert.IsTrue( fileList.Any( a => a.Name == newFilename ) );
                Assert.IsFalse( fileList.Any( a => a.Name == originalFilename ) );

                bool isSuccess = assetStorageComponent.DeleteAsset( assetStorageProvider, expectedAsset );
                Assert.IsTrue( isSuccess, "Rename file can't be deleted" );
            }
        }

        [TestMethod]
        public void RenameAssetUsingKeyShouldWorkCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var originalFilename = $"{Guid.NewGuid().ToString()}.jpg";
            var newFilename = $"{Guid.NewGuid().ToString()}.jpg";
            var parentFolder = $"{assetStorageProvider.GetAttributeValue( "RootFolder" )}/ParentFolder";

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var assetToRename = new Asset
                {
                    Key = $"{parentFolder}/{originalFilename}",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                bool hasUploaded = assetStorageComponent.UploadObject( assetStorageProvider, assetToRename );
                Assert.IsTrue( hasUploaded );

                var isRenameSuccess = assetStorageComponent.RenameAsset( assetStorageProvider, assetToRename, newFilename );
                Assert.IsTrue( isRenameSuccess );


                var fileList = assetStorageComponent.ListFilesInFolder( assetStorageProvider, new Asset { Key = parentFolder, Type = AssetType.Folder } );
                Assert.IsNotNull( fileList );

                var expectedAsset = fileList.FirstOrDefault( a => a.Name == newFilename );
                Assert.IsNotNull( expectedAsset );

                Assert.IsTrue( fileList.Any( a => a.Name == newFilename ) );
                Assert.IsFalse( fileList.Any( a => a.Name == originalFilename ) );

                bool isSuccess = assetStorageComponent.DeleteAsset( assetStorageProvider, expectedAsset );
                Assert.IsTrue( isSuccess, "Rename file can't be deleted" );
            }
        }

        [TestMethod]
        public void DeleteAssetUsingKeyShouldWorkCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var rootPath = assetStorageProvider.GetAttributeValue( "RootFolder" );
            var folderPath = $"{rootPath}/{Guid.NewGuid().ToString()}/";

            var rootAsset = new Asset
            {
                Key = rootPath,
                Type = AssetType.Folder
            };

            var expectedAsset = new Asset
            {
                Key = folderPath,
                Type = AssetType.Folder
            };

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                Assert.IsTrue( assetStorageComponent.CreateFolder( assetStorageProvider, expectedAsset ) );

                var expectedFileAsset = new Asset
                {
                    Key = $"{folderPath}/{Guid.NewGuid().ToString()}.jpg",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                Assert.IsTrue( assetStorageComponent.UploadObject( assetStorageProvider, expectedFileAsset ) );

                var folders = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, rootAsset );
                Assert.IsTrue( folders.Any( a => a.Key == expectedAsset.Key ) );

                bool hasDeleted = assetStorageComponent.DeleteAsset( assetStorageProvider, expectedAsset );
                Assert.IsTrue( hasDeleted );

                folders = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, rootAsset );
                Assert.IsFalse( folders.Any( a => a.Key == expectedAsset.Key ) );

                var files = assetStorageComponent.ListFilesInFolder( assetStorageProvider, expectedAsset );
                Assert.IsFalse( folders.Any( a => a.Key == expectedFileAsset.Key ) );
            }
        }

        [TestMethod]
        public void DeleteAssetUsingNameShouldWorkCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var rootPath = assetStorageProvider.GetAttributeValue( "RootFolder" );
            var folderPath = $"{Guid.NewGuid().ToString()}";

            var rootAsset = new Asset
            {
                Key = rootPath,
                Type = AssetType.Folder
            };

            var expectedAsset = new Asset
            {
                Name = folderPath,
                Type = AssetType.Folder
            };

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                Assert.IsTrue( assetStorageComponent.CreateFolder( assetStorageProvider, expectedAsset ) );

                var expectedFileAsset = new Asset
                {
                    Name = $"{folderPath}/{Guid.NewGuid().ToString()}.jpg",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                Assert.IsTrue( assetStorageComponent.UploadObject( assetStorageProvider, expectedFileAsset ) );

                var folders = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, rootAsset );
                Assert.IsTrue( folders.Any( a => a.Name == expectedAsset.Name ) );

                bool hasDeleted = assetStorageComponent.DeleteAsset( assetStorageProvider, expectedAsset );
                Assert.IsTrue( hasDeleted );

                folders = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, rootAsset );
                Assert.IsFalse( folders.Any( a => a.Name == expectedAsset.Name ) );

                var files = assetStorageComponent.ListFilesInFolder( assetStorageProvider, expectedAsset );
                Assert.IsFalse( folders.Any( a => a.Name == expectedFileAsset.Name ) );
            }
        }

        [TestMethod]
        public void DeleteAssetWithSubfoldersShouldWorkCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var rootPath = assetStorageProvider.GetAttributeValue( "RootFolder" );
            var folderPath = $"{Guid.NewGuid().ToString()}";

            var rootAsset = new Asset
            {
                Key = rootPath,
                Type = AssetType.Folder
            };

            var expectedAsset = new Asset
            {
                Name = folderPath,
                Type = AssetType.Folder
            };

            var subfolderAsset = new Asset
            {
                Name = $"{folderPath}/{Guid.NewGuid().ToString()}",
                Type = AssetType.Folder
            };


#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                Assert.IsTrue( assetStorageComponent.CreateFolder( assetStorageProvider, expectedAsset ) );
                Assert.IsTrue( assetStorageComponent.CreateFolder( assetStorageProvider, subfolderAsset ) );

                var expectedFileAsset = new Asset
                {
                    Name = $"{subfolderAsset.Name}/{Guid.NewGuid().ToString()}.jpg",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                Assert.IsTrue( assetStorageComponent.UploadObject( assetStorageProvider, expectedFileAsset ) );

                var folders = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, rootAsset );
                Assert.IsTrue( folders.Any( a => a.Name == expectedAsset.Name ) );

                folders = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, expectedAsset );
                Assert.IsTrue( folders.Any( a => a.Key.Contains( subfolderAsset.Name ) ) );

                bool hasDeleted = assetStorageComponent.DeleteAsset( assetStorageProvider, expectedAsset );
                Assert.IsTrue( hasDeleted );

                folders = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, rootAsset );
                Assert.IsFalse( folders.Any( a => a.Key.Contains( expectedAsset.Name ) ) );

                folders = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, expectedAsset );
                Assert.IsFalse( folders.Any( a => a.Key.Contains( subfolderAsset.Name ) ) );

                var files = assetStorageComponent.ListFilesInFolder( assetStorageProvider, expectedAsset );
                Assert.IsFalse( folders.Any( a => a.Name == expectedFileAsset.Name ) );
            }
        }


        [TestMethod]
        public void ListFilesInFolderShouldWorkWith2kFiles()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();
            var expectedFolderCount = 10;
            var expectedFileCount = 2000;

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                var subFolder = new Asset
                {
                    Name = "TwoThousandObjects",
                    Type = AssetType.Folder
                };

                assetStorageComponent.CreateFolder( assetStorageProvider, subFolder );

                // Create 2000 files
                int i = 0;
                while ( i < expectedFileCount )
                {
                    Asset asset = new Asset
                    {
                        Name = $"TwoThousandObjects/TestFile-{i}.txt",
                        AssetStream = new MemoryStream( _testTextFileBytes )
                    };

                    assetStorageComponent.UploadObject( assetStorageProvider, asset );
                    i++;
                }

                // Create 10 child folders (AFTER the 2000 files so we can try to cause some components
                // to fail the ListFoldersInFolder test due to the way they could be written).
                i = 0;
                Asset childFolder;
                while ( i < expectedFolderCount )
                {
                    childFolder = new Asset
                    {
                        Name = $"TwoThousandObjects/TestFolder-{i}/",
                        Type = AssetType.Folder
                    };

                    assetStorageComponent.CreateFolder( assetStorageProvider, childFolder );
                    i++;
                }

                // Check for all 2000 files:
                var assets = assetStorageComponent.ListFilesInFolder( assetStorageProvider, subFolder );
                var actualFileCount = assets.Where( a => a.Name.Contains( "TestFile-" ) ).Count();

                // Check for all 10 sub folders:
                var foldersList = assetStorageComponent.ListFoldersInFolder( assetStorageProvider, subFolder );
                var actualFolderCount = foldersList.Where( a => a.Name.Contains( "TestFolder-" ) ).Count();

                // Delete the whole TwoThousandObjects folder.
                while ( assetStorageComponent.ListFilesInFolder( assetStorageProvider, subFolder ).Count > 0 )
                {
                    assetStorageComponent.DeleteAsset( assetStorageProvider, subFolder );
                }

                Assert.AreEqual( expectedFileCount, actualFileCount, "Did not find all 2000 files." );
                Assert.AreEqual( expectedFolderCount, expectedFolderCount, "Did not find all 10 folders." );
            }
        }

        [TestMethod]
        public void CreateDownloadLinkUsingKeyShouldWorkCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

            var folderPath = $"{assetStorageProvider.GetAttributeValue( "RootFolder" )}/";
            var filename = $"{Guid.NewGuid().ToString()}.jpg";

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                Asset expectedAsset = new Asset
                {
                    Key = $"{folderPath}{filename}",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                bool hasUploaded = assetStorageComponent.UploadObject( assetStorageProvider, expectedAsset );
                Assert.IsTrue( hasUploaded );

                var actualAsset = assetStorageComponent.GetObject( assetStorageProvider, expectedAsset );
                Assert.IsNotNull( actualAsset );

                string url = assetStorageComponent.CreateDownloadLink( assetStorageProvider, expectedAsset );
                bool valid = false;
                var actualBytes = new byte[0];
                try
                {
                    System.Net.HttpWebRequest request = System.Net.WebRequest.Create( url ) as System.Net.HttpWebRequest;
                    request.Method = "GET";
                    System.Net.HttpWebResponse response = request.GetResponse() as System.Net.HttpWebResponse;

                    actualBytes = response.GetResponseStream().ReadBytesToEnd();

                    response.Close();

                    valid = response.StatusCode == System.Net.HttpStatusCode.OK ? true : false;
                }
                catch ( System.Net.WebException e )
                {
                    using ( System.Net.WebResponse response = e.Response )
                    {
                        System.Net.HttpWebResponse httpResponse = ( System.Net.HttpWebResponse ) response;
                        if ( httpResponse.StatusCode == System.Net.HttpStatusCode.Forbidden )
                        {
                            Assert.Inconclusive( $"File ({expectedAsset.Key}) was forbidden from viewing." );
                        }
                        if ( httpResponse.StatusCode == System.Net.HttpStatusCode.Unauthorized )
                        {
                            Assert.Inconclusive( $"Anonymous download is not allowed for ({expectedAsset.Key})." );
                        }
                    }
                }
                finally
                {
                    assetStorageComponent.DeleteAsset( assetStorageProvider, actualAsset );
                }

                Assert.IsTrue( valid );
                Assert.AreEqual( _testJpgFileBytes.AsEnumerable(), actualBytes.AsEnumerable() );
            }
        }

        [TestMethod]
        public void CreateDownloadLinkUsingNameShouldWorkCorrectly()
        {
            var assetStorageProvider = GetAssetStorageProvider();
            var assetStorageComponent = assetStorageProvider.GetAssetStorageComponent();

            var folderPath = $"/";
            var filename = $"{Guid.NewGuid().ToString()}.jpg";

#if NETFRAMEWORK
            using ( new HttpSimulator( "/", webContentFolder ).SimulateRequest() )
#endif
            {
                Asset expectedAsset = new Asset
                {
                    Name = $"{folderPath}{filename}",
                    AssetStream = new MemoryStream( _testJpgFileBytes ),
                    Type = AssetType.File
                };

                bool hasUploaded = assetStorageComponent.UploadObject( assetStorageProvider, expectedAsset );
                Assert.IsTrue( hasUploaded );

                var actualAsset = assetStorageComponent.GetObject( assetStorageProvider, expectedAsset );
                Assert.IsNotNull( actualAsset );

                string url = assetStorageComponent.CreateDownloadLink( assetStorageProvider, expectedAsset );
                bool valid = false;

                try
                {
                    System.Net.HttpWebRequest request = System.Net.WebRequest.Create( url ) as System.Net.HttpWebRequest;
                    request.Method = "GET";
                    System.Net.HttpWebResponse response = request.GetResponse() as System.Net.HttpWebResponse;
                    response.Close();
                    valid = response.StatusCode == System.Net.HttpStatusCode.OK ? true : false;
                }
                catch ( System.Net.WebException e )
                {
                    using ( System.Net.WebResponse response = e.Response )
                    {
                        System.Net.HttpWebResponse httpResponse = ( System.Net.HttpWebResponse ) response;
                        if ( httpResponse.StatusCode == System.Net.HttpStatusCode.Forbidden )
                        {
                            Assert.Inconclusive( $"File ({expectedAsset.Key}) was forbidden from viewing." );
                        }
                        if ( httpResponse.StatusCode == System.Net.HttpStatusCode.Unauthorized )
                        {
                            Assert.Inconclusive( $"Anonymous download is not allowed for ({expectedAsset.Key})." );
                        }
                    }
                }
                finally
                {
                    assetStorageComponent.DeleteAsset( assetStorageProvider, actualAsset );
                }
            }
        }
    }
}
