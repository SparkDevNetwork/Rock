using System;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;

using Docker.DotNet;
using Docker.DotNet.Models;

using Rock.Tests.Integration.TestFramework.Lava;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;
using Rock.Web.Cache;

using Testcontainers.MsSql;

namespace Rock.Tests.Integration.TestFramework.Database
{
    /// <summary>
    /// This is a wrapper around a database docker container that can be used
    /// for unit tests. It will automatically build a new docker image if required
    /// before starting up the first time.
    /// </summary>
    public partial class TestDatabaseContainer : ISnapshotTestDatabaseContainer
    {
        private static bool? _hasValidImage;

        private static bool _hasTriedToBuildImage;

        private readonly MsSqlContainerPool _containerPool;
        private MsSqlContainer _databaseContainer;
        private bool _containerIsInitialized = false;

        /// <summary>
        /// <c>true</c> if the container has a current database instance.
        /// </summary>
        public bool HasCurrentInstance => _hasValidImage.GetValueOrDefault();

        /// <summary>
        /// The scope of the RockApp that uses the current database, or
        /// <c>null</c> if there is no database. Every new or reverted database
        /// gets a new scope.
        /// </summary>
        public TestHelper.RockAppScope RockAppScope { get; private set; }

        /// <summary>
        /// Creates a new instance of <see cref="TestDatabaseContainer"/>.
        /// </summary>
        public TestDatabaseContainer()
        {
            _containerPool = new MsSqlContainerPool( DatabaseContainerImageBuilder.GetRepositoryAndTag() );
        }

        /// <summary>
        /// Starts a database container for the current version of Rock. This
        /// will also update RockInstanceConfig to point to the new database.
        /// </summary>
        /// <returns>A task that indicates when the database is ready.</returns>
        public async Task StartAsync()
        {
            // If we don't have a valid image for this version of Rock then
            // create one automatically.
            if ( !( await HasValidImage() ) )
            {
                if ( _hasTriedToBuildImage )
                {
                    throw new Exception( "Previous attempt to build database image already failed." );
                }

                _hasTriedToBuildImage = true;

                await new DatabaseContainerImageBuilder().BuildAsync();

                _hasValidImage = true;
            }

            var container = await _containerPool.TakeAsync();

            var csb = new SqlConnectionStringBuilder( container.GetConnectionString() )
            {
                InitialCatalog = "Rock",
                MultipleActiveResultSets = true
            };

            // Configure Rock to use the new database.
            StartRockAppScope( csb.ConnectionString );

            if ( !_containerIsInitialized )
            {
                // If this is the first database request, start the Lava Service and load shortcode definitions from the database.
                // Re-initialization is not required for subsequent resets because the restored database has identical data.
                _containerIsInitialized = true;

                LogHelper.Log( $"Initializing Lava Database Elements..." );

                LavaIntegrationEngineFactory.InitializeCurrentEngine( shouldRegisterDynamicShortcodes: true );

                LogHelper.Log( $"Initializing Lava Database Elements: completed." );
            }

            _databaseContainer = container;
            _masterConnectionString = container.GetConnectionString();
            _rockConnectionString = csb.ConnectionString;
        }

        /// <summary>
        /// Disposes the docker container for the database.
        /// </summary>
        /// <returns>A task that indicates when the container has been removed.</returns>
        public async Task DisposeAsync()
        {
            _hasValidImage = null;

            if ( _databaseContainer != null )
            {
                Rock.Transactions.RockQueue.Clear();

                try
                {
                    EndRockAppScope();
                }
                finally
                {
                    await _databaseContainer.DisposeAsync().AsTask();

                    _databaseContainer = null;
                    _masterConnectionString = null;
                    _rockConnectionString = null;
                }
            }
        }

        /// <summary>
        /// Ends the scope of the previous database, if there is one, and starts
        /// a new scope.
        /// </summary>
        /// <param name="connectionString">The connection string of the database.</param>
        private void StartRockAppScope( string connectionString )
        {
            EndRockAppScope();

            RockAppScope = TestHelper.CreateScopedDatabaseRockApp( connectionString );

            // Ending the scope cleared the cache, but background work could
            // have added something to it before the new RockApp was in place.
            RockCache.ClearAllCachedItems( false );
        }

        /// <summary>
        /// Ends the current scope, if there is one.
        /// </summary>
        private void EndRockAppScope()
        {
            // Forget the scope first. If it can not be disposed, then trying
            // again for every later test would fail all of them.
            var scope = RockAppScope;
            RockAppScope = null;

            scope?.Dispose();
        }

        /// <summary>
        /// Checks with the Docker instance to see if we have a valid image
        /// for the current version of Rock.
        /// </summary>
        /// <returns></returns>
        private async Task<bool> HasValidImage()
        {
            if ( _hasValidImage == null )
            {
                var repositoryTag = DatabaseContainerImageBuilder.GetRepositoryAndTag();

                // The configuration owns the credentials it was built with, so it
                // is disposed alongside the client rather than being left to the
                // finalizer.
                using ( var dockerConfiguration = TestDockerClientFactory.CreateConfiguration() )
                using ( var dockerClient = dockerConfiguration.CreateClient() )
                {
                    // Check if the docker client is available.
                    try
                    {
                        await dockerClient.System.PingAsync();
                    }
                    catch ( Exception ex )
                    {
                        _hasValidImage = false;
                        throw new Exception( $"Test Database Container initialization failed. The Docker Client is not available; make sure that Docker Desktop is installed and configured correctly. Refer to the README document for more information. [Uri={dockerClient.Configuration.EndpointBaseUri}]", ex );
                    }

                    var images = await dockerClient.Images.ListImagesAsync( new ImagesListParameters
                    {
                        All = true
                    } );

                    _hasValidImage = images.Any( i => i.RepoTags.Contains( repositoryTag ) );
                }
            }

            return _hasValidImage.Value;
        }
    }
}
