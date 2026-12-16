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
using System.Configuration;
using System.IO;
using System.Net;
using System.Security.Cryptography;

using Rock.Tests.Shared.Utility;

using RockSampleData.Loader.Packages;

namespace Rock.Tests.Integration.TestFramework.Database
{
    /// <summary>
    /// The Rock Sample Data package that test databases are built from. The
    /// package is pinned by version and checksum, so every developer on the
    /// same commit builds the same data.
    /// </summary>
    internal static class TestSampleDataPackage
    {
        /*
            12/1/26 - CLAUDE

            The package is pinned here instead of read from the package index.
            The Sample Data Installer block always takes the newest package in
            the index, but tests must keep the same data until someone chooses
            to move to a newer package. Moving is a change to these constants.

            Reason: Test data only changes when the code says so.
        */

        /// <summary>
        /// The setting that names a local package .zip to load instead of the
        /// pinned one, for people working on the sample data itself.
        /// </summary>
        public const string PackagePathSettingKey = "SampleDataPackagePath";

        /// <summary>
        /// The dataset to load.
        /// </summary>
        public const string DatasetKey = "core-3";

        /// <summary>
        /// The release of the package to load.
        /// </summary>
        public const string PackageVersion = "0.1.0-alpha.19";

        /// <summary>
        /// The text every random choice in the load is seeded from. The same
        /// package, seed and anchor date give the same data. This is the
        /// loader's default seed, so tests see the same data as a default
        /// install, which is the data Spark verifies before each release.
        /// </summary>
        public const string Seed = "rock-sample-data";

        /*
            12/1/26 - CLAUDE

            The test loader changes the data after the load (for example,
            giving Alisha Marble her Cast Guid). Those changes are not part of
            the package, so the image name would not change when they do, and
            an image built with the old changes would be reused.

            Reason: Bump this whenever TestSampleDataLoader changes what it writes.
        */
        /// <summary>
        /// The revision of the test-side changes made after the load. Bump it
        /// whenever <see cref="TestSampleDataLoader"/> changes what it writes,
        /// so test databases are rebuilt.
        /// </summary>
        private const int LoaderRevision = 2;

        /// <summary>
        /// Where the package is, relative to Spark's package folder.
        /// </summary>
        private static readonly string PackageRelativeUrl = $"v{PackageVersion}/rock-21/{DatasetKey}.zip";

        /// <summary>
        /// The SHA-256 of the package, as lowercase hexadecimal.
        /// </summary>
        private static readonly string PackageSha256 = "83f144ee8d751a1500cd30707435bd83d2d1a2b36c843a996a1eed744c7e85f2";

        private static readonly Uri PackageFolderUri = new Uri( "https://storage.rockrms.com/sampledata/packages/" );

        /// <summary>
        /// Gets the text that identifies the sample data a database is built
        /// with. It is part of the hash in the test database's name, so a
        /// change to the package, its version or the seed makes a new database.
        /// </summary>
        /// <returns>The sample data identity, for example "sampledata:core-3@0.1.0-alpha.19:rock-sample-data:r2".</returns>
        public static string GetIdentity()
        {
            var packagePath = GetPackagePathSetting();

            if ( packagePath.IsNotNullOrWhiteSpace() )
            {
                // A local package is identified by its checksum, so editing it
                // and running again builds a new database.
                return $"sampledata:file:{GetSha256( packagePath )}:{Seed}:r{LoaderRevision}";
            }

            return $"sampledata:{DatasetKey}@{PackageVersion}:{Seed}:r{LoaderRevision}";
        }

        /// <summary>
        /// Opens the package. The pinned package is downloaded once and then
        /// read from a local cache.
        /// </summary>
        /// <returns>The opened package.</returns>
        public static SampleDataPackage Open()
        {
            var packagePath = GetPackagePathSetting();

            if ( packagePath.IsNotNullOrWhiteSpace() )
            {
                LogHelper.Log( $"Opening the sample data package from the {PackagePathSettingKey} setting. [Path={packagePath}]" );

                return SampleDataPackage.Open( packagePath );
            }

            return SampleDataPackage.Open( GetCachedPackagePath() );
        }

        /// <summary>
        /// Gets the package path from the test settings.
        /// </summary>
        /// <returns>The path of a local package, or an empty string to use the pinned package.</returns>
        /// <exception cref="FileNotFoundException">The setting names a file that does not exist.</exception>
        private static string GetPackagePathSetting()
        {
            var packagePath = ConfigurationManager.AppSettings[PackagePathSettingKey].ToStringSafe().Trim();

            if ( packagePath.IsNotNullOrWhiteSpace() && !File.Exists( packagePath ) )
            {
                throw new FileNotFoundException( $"The {PackagePathSettingKey} test setting names a sample data package that does not exist. Fix the path in app.TestSettings.config, or remove the setting to use the pinned package. [Path={packagePath}]", packagePath );
            }

            return packagePath;
        }

        /// <summary>
        /// Gets the path of the pinned package in the local cache, downloading
        /// it first when it is missing or does not match its checksum.
        /// </summary>
        /// <returns>The path of the cached package.</returns>
        private static string GetCachedPackagePath()
        {
            var cacheFolder = Path.Combine( Path.GetTempPath(), "RockUnitTests", "SampleData", PackageVersion );
            var cachedPath = Path.Combine( cacheFolder, $"{DatasetKey}.zip" );

            if ( IsCachedPackageValid( cachedPath ) )
            {
                return cachedPath;
            }

            Directory.CreateDirectory( cacheFolder );

            var packageUri = new Uri( PackageFolderUri, PackageRelativeUrl );

            // Download to a file of its own and move it into place, so a
            // download that stops halfway, or two test runs downloading at
            // once, never leave a partial package where the cache expects one.
            var downloadPath = Path.Combine( cacheFolder, $"{Guid.NewGuid()}.download" );

            LogHelper.Log( $"Downloading the sample data package... [Url={packageUri}]" );

            try
            {
                using ( var client = new WebClient() )
                {
                    client.DownloadFile( packageUri, downloadPath );
                }

                var actualSha256 = GetSha256( downloadPath );

                if ( actualSha256 != PackageSha256 )
                {
                    throw new InvalidDataException( $"The downloaded sample data package does not match its pinned checksum. [Url={packageUri}, Expected={PackageSha256}, Actual={actualSha256}]" );
                }

                MoveDownloadIntoCache( downloadPath, cachedPath );
            }
            finally
            {
                if ( File.Exists( downloadPath ) )
                {
                    File.Delete( downloadPath );
                }
            }

            LogHelper.Log( "Downloading the sample data package: completed." );

            return cachedPath;
        }

        /// <summary>
        /// Moves a checked download into the cache. Another test run may have
        /// put a good copy there first, in which case that copy is kept and
        /// the download is left for the caller to delete.
        /// </summary>
        /// <param name="downloadPath">The downloaded package, already checked against its checksum.</param>
        /// <param name="cachedPath">Where the cache keeps the package.</param>
        private static void MoveDownloadIntoCache( string downloadPath, string cachedPath )
        {
            /*
                12/1/26 - CLAUDE

                Two test runs (Visual Studio and a command line run, or two
                worktrees) can download the package at the same time. A good
                copy that is already in place is never replaced, because the
                other run may have it open. If the other run moves its copy in
                between the check and the move here, the move fails, and the
                copy it put there is used instead.

                Reason: Concurrent first runs must not fail each other's build.
            */
            if ( IsCachedPackageValid( cachedPath ) )
            {
                return;
            }

            try
            {
                if ( File.Exists( cachedPath ) )
                {
                    // A damaged or partial copy from an earlier run.
                    File.Delete( cachedPath );
                }

                File.Move( downloadPath, cachedPath );
            }
            catch ( IOException ) when ( IsCachedPackageValid( cachedPath ) )
            {
                // Intentionally ignored: another test run put a good copy in
                // place first, and that copy is used.
            }
        }

        /// <summary>
        /// Determines whether the cache holds the pinned package.
        /// </summary>
        /// <param name="cachedPath">Where the cache keeps the package.</param>
        /// <returns><c>true</c> if the file exists and matches the pinned checksum; otherwise <c>false</c>.</returns>
        private static bool IsCachedPackageValid( string cachedPath )
        {
            try
            {
                return File.Exists( cachedPath ) && GetSha256( cachedPath ) == PackageSha256;
            }
            catch ( IOException )
            {
                // Intentionally ignored: a file that can't be read yet, such as
                // one another run is still moving into place, isn't a good copy.
                return false;
            }
        }

        /// <summary>
        /// Computes the SHA-256 of a file as lowercase hexadecimal.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <returns>The hexadecimal SHA-256 hash.</returns>
        private static string GetSha256( string path )
        {
            using ( var sha256 = SHA256.Create() )
            using ( var stream = File.OpenRead( path ) )
            {
                return BitConverter.ToString( sha256.ComputeHash( stream ) ).Replace( "-", string.Empty ).ToLowerInvariant();
            }
        }
    }
}
