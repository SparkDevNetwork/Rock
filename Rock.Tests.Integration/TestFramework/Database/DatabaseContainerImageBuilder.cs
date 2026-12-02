using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

using Docker.DotNet.Models;

using DotNet.Testcontainers.Containers;

using Rock.Data;
using Rock.Jobs;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;
using Rock.Utility;
using Rock.WebStartup;

using Testcontainers.MsSql;

namespace Rock.Tests.Integration.TestFramework.Database
{
    /// <summary>
    /// Builds a new Docker image that has the required database information
    /// which can be later used for fast test running.
    /// </summary>
    public class DatabaseContainerImageBuilder
    {
        public const string RepositoryName = "rockrms/tests-integration";

        /*
            12/2/26 - CLAUDE

            The Rock install guide requires READ_COMMITTED_SNAPSHOT, and the
            test database was built without it. A read on another connection
            then waited for any uncommitted write it touched: a Lava
            dbtransaction that inserted an AttributeValue blocked Rock's own
            AttributeValue read until the 30 second command timeout, in every
            DbTransactionTests test. The database settings are part of the
            image identity, so changing them builds a new image instead of
            reusing one built with the old settings.

            Reason: Build the test database with the settings a Rock install requires.
        */
        /// <summary>
        /// Names the database settings the image is built with. Change it
        /// whenever <see cref="CreateDatabaseAsync"/> changes a database
        /// setting, so the next run builds a new image.
        /// </summary>
        private const string DatabaseSettingsIdentity = "settings:read-committed-snapshot";

        /*
            10/30/26 - CLAUDE

            The migrations assembly is reached through a type in it rather
            than loaded by name. MSTest deployment copies only the assemblies
            the test assembly references into its deployment folder, and a
            name-only load leaves no reference, so under Visual Studio the
            assembly was missing and every test failed to start.

            Reason: Keep Rock.Data.Migrations a compile-time reference.
        */
        /// <summary>
        /// The <c>Rock.Data.Migrations</c> assembly.
        /// </summary>
        internal static Assembly MigrationsAssembly => typeof( Rock.Data.Migrations.Baseline ).Assembly;

        /// <summary>
        /// Builds a new image for the current migrations and sample data.
        /// </summary>
        /// <returns>A task that indicates when the operation has completed.</returns>
        public async Task BuildAsync()
        {
            /*
                12/1/26 - CLAUDE

                Every image is built from an empty database. Images used to be
                upgraded from an older image within 10 migrations, because a
                full build took 20+ minutes. With the SQL migration runner and
                the sample data loader a full build takes about 2 minutes, and
                the upgrade's newest-migration-and-count tags could reuse an
                image that was missing a migration merged in from another branch.

                Reason: Always build the image from empty.
            */
            var container = new MsSqlBuilder().Build();

            await container.StartAsync();

            try
            {
                await BuildContainerAsync( container );
            }
            catch ( Exception ex )
            {
                /*
                    9/26/26 - CLAUDE

                    The reason the build failed has to be logged here. What
                    reaches the caller is the message MigrateDatabase wraps
                    around the real error, and the test runner reports only
                    that outer message, so the SQL error that actually stopped
                    the migration is never shown. LogError writes the whole
                    exception chain.

                    Disposal gets its own catch because a failure here usually
                    means something is wrong with Docker as well. Removing the
                    container then throws too, and because that happened while
                    an exception was already in flight, it replaced the build
                    failure and the original was lost.

                    Reason: A failed image build has to report why it failed.
                */
                LogHelper.LogError( ex, "Test Database image build failed." );

                try
                {
                    await container.DisposeAsync();
                }
                catch ( Exception disposeEx )
                {
                    LogHelper.LogError( disposeEx, "Test Database image build failed, and the container could not be removed afterwards." );
                }

                throw;
            }

            await container.StopAsync();

            // The configuration owns the credentials it was built with, so it is
            // disposed alongside the client rather than being left to the finalizer.
            using ( var dockerConfiguration = TestDockerClientFactory.CreateConfiguration() )
            using ( var dockerClient = dockerConfiguration.CreateClient() )
            {
                await dockerClient.Images.CommitContainerChangesAsync( new CommitContainerChangesParameters
                {
                    ContainerID = container.Id,
                    RepositoryName = RepositoryName,
                    Tag = GetImageTag(),
                    Changes = new List<string>
                    {
                        $"LABEL {ResourceReaper.ResourceReaperSessionLabel}="
                    }
                } );
            }

            await container.DisposeAsync();
        }

        /// <summary>
        /// Builds the container so it contains the required information.
        /// </summary>
        /// <param name="container">The container to be built.</param>
        /// <returns>A task that indicates when the operation has completed.</returns>
        private static async Task BuildContainerAsync( MsSqlContainer container )
        {
            var connectionString = container.GetConnectionString();

            using ( var connection = new SqlConnection( connectionString ) )
            {
                var dbName = "Rock";

                await connection.OpenAsync();

                await CreateDatabaseAsync( connection, dbName );

                var csb = new SqlConnectionStringBuilder( connectionString )
                {
                    InitialCatalog = "Rock",
                    MultipleActiveResultSets = true
                };

                TestHelper.ConfigureRockApp( csb.ConnectionString );

                MigrateDatabase( csb.ConnectionString );

                PrepareMigratedDatabase();

                TestSampleDataLoader.Load();

                await CleanupDatabaseAsync( connection, dbName );

                TestHelper.ConfigureRockApp( null );
            }
        }

        /// <summary>
        /// Creates the named database.
        /// </summary>
        /// <param name="connection">The connection to execute the command on.</param>
        /// <param name="dbName">The name of the database to create.</param>
        /// <returns>A task that indicates when the operation has completed.</returns>
        private static async Task CreateDatabaseAsync( SqlConnection connection, string dbName )
        {
            LogHelper.Log( $"Creating new database..." );

            using ( var cmd = connection.CreateCommand() )
            {
                cmd.CommandText = $@"
CREATE DATABASE [{dbName}];
ALTER DATABASE [{dbName}] SET RECOVERY SIMPLE;
ALTER DATABASE [{dbName}] SET READ_COMMITTED_SNAPSHOT ON";

                await cmd.ExecuteNonQueryAsync();
            }
        }

        /// <summary>
        /// Cleans up the database to make it smaller.
        /// </summary>
        /// <param name="connection">The connection to execute the command on.</param>
        /// <param name="dbName">The name of the database to create.</param>
        /// <returns>A task that indicates when the operation has completed.</returns>
        private static async Task CleanupDatabaseAsync( SqlConnection connection, string dbName )
        {
            connection.ChangeDatabase( dbName );

            // Delete the IdentityVerificationCodes. They take up about 150MB,
            // which is roughly 30% of the database.
            using ( var cmd = connection.CreateCommand() )
            {
                cmd.CommandTimeout = 180;
                cmd.CommandText = "DELETE FROM [IdentityVerificationCode]";

                await cmd.ExecuteNonQueryAsync();
            }

            // Shrink the database and log file to save space. When files
            // are opened on the running image, it does a Copy-on-Write operation
            // so we want these as small as possible.
            using ( var cmd = connection.CreateCommand() )
            {
                cmd.CommandTimeout = 180;
                cmd.CommandText = $"DBCC SHRINKDATABASE({dbName})";

                await cmd.ExecuteNonQueryAsync();
            }
        }

        /// <summary>
        /// Builds the database by running the baseline and every migration in
        /// <c>Rock.Data.Migrations</c> through the SQL migration runner, the
        /// same way Rock does on startup.
        /// </summary>
        /// <param name="connectionString">The connection string of the empty database.</param>
        internal static void MigrateDatabase( string connectionString )
        {
            LogHelper.Log( $"Migrate Database: running... [Migrations={GetNewestMigrationId()}, Count={GetMigrations().Count}]" );

            try
            {
                TestMigrationRunner.Run( new SqlMigrationRunnerOptions
                {
                    ConnectionString = connectionString,
                    RockVersion = new System.Version( Rock.VersionInfo.VersionInfo.GetRockProductVersionNumber() ),
                    Migrations = GetMigrations(),
                    Log = LogHelper.Log
                } );

                LogHelper.Log( $"Migrate Database: complete." );
            }
            catch ( Exception ex )
            {
                throw new Exception( "Test database migration failed. The inner exception has the cause. If it is a connection error, verify the database connection string specified in the test project. If a migration failed, fix the migration and rebuild the test database.", ex );
            }
        }

        /// <summary>
        /// Gets every migration in <c>Rock.Data.Migrations</c>, the baseline included.
        /// </summary>
        /// <returns>The migrations.</returns>
        internal static List<SqlMigrationDescriptor> GetMigrations()
        {
            return Rock.Reflection.SearchAssembly( MigrationsAssembly, typeof( Migration ) ).Values
                .Select( SqlMigrationDescriptor.FromType )
                .ToList();
        }

        /// <summary>
        /// Gets the Id of the newest migration.
        /// </summary>
        /// <returns>The newest migration Id, such as 20261110221328.</returns>
        private static long GetNewestMigrationId()
        {
            return GetMigrations().Max( migration => migration.Id );
        }

        /// <summary>
        /// Gets the text that names a test database built from the current
        /// migrations and the given sample data, such as
        /// "20261110221328-3fa9c01e". The first part is the newest migration
        /// Id, so people can recognize the database. The second part is a
        /// hash of every migration Id and the sample data identity.
        /// </summary>
        /// <param name="sampleDataIdentity">The text that identifies the sample data loaded into the database.</param>
        /// <returns>The database identity.</returns>
        internal static string GetDatabaseIdentity( string sampleDataIdentity )
        {
            /*
                12/1/26 - CLAUDE

                The name used to be the newest migration Id and the number of
                migrations. That did not identify the set: a merge can bring
                in a migration older than the newest one, and two different
                sets could get names the image reuse treated as the same. It
                also said nothing about the sample data.

                The hash covers every migration Id, sorted so it does not
                depend on reflection order or run order, and the sample data
                identity. The anchor date is left out on purpose, because it is
                the build day and would rebuild the image every day.

                Reason: Name test databases by exactly what they were built from.
            */
            var lines = GetMigrations()
                .Select( migration => migration.Id )
                .OrderBy( id => id )
                .Select( id => id.ToString() )
                .ToList();

            lines.Add( sampleDataIdentity );
            lines.Add( DatabaseSettingsIdentity );

            string hash;

            using ( var sha256 = SHA256.Create() )
            {
                var bytes = sha256.ComputeHash( Encoding.UTF8.GetBytes( string.Join( "\n", lines ) ) );

                hash = BitConverter.ToString( bytes, 0, 4 ).Replace( "-", string.Empty ).ToLowerInvariant();
            }

            return $"{GetNewestMigrationId()}-{hash}";
        }

        /// <summary>
        /// Finishes a newly migrated database the way Rock does on startup:
        /// syncs the database time zone function with Rock's time zone and runs
        /// the data migration run-once jobs, such as the post-install job that
        /// fills the analytics date table. Both the Docker image and the LocalDB
        /// archive run this before loading sample data, so the sample data
        /// loads into the same kind of database either way.
        /// </summary>
        internal static void PrepareMigratedDatabase()
        {
            RockDateTimeHelper.SynchronizeTimeZoneConfiguration( RockDateTime.OrgTimeZoneInfo.Id );

            RunDataMigrationJobs();
        }

        /// <summary>
        /// Runs the data migration run-once jobs.
        /// </summary>
        private static void RunDataMigrationJobs()
        {
            LogHelper.Log( $"Data Migration Jobs: running..." );

            PostInstallDataMigrations.IsRunningFromUnitTest = true;
            RockCleanup.IsRunningFromUnitTest = true;

            var jobIds = DataMigrationsStartup.GetRunOnceJobIds();
            DataMigrationsStartup.ExecuteRunOnceJobs( jobIds );

            LogHelper.Log( $"Data Migration Jobs: complete" );
        }

        /// <summary>
        /// Gets the repository name and tag for the image that represents
        /// the current migrations and sample data.
        /// </summary>
        /// <returns>The image reference, such as "rockrms/tests-integration:20261110221328-3fa9c01e".</returns>
        public static string GetRepositoryAndTag()
        {
            return $"{RepositoryName}:{GetImageTag()}";
        }

        /// <summary>
        /// Gets the image tag for the current migrations and sample data.
        /// </summary>
        /// <returns>The image tag.</returns>
        private static string GetImageTag()
        {
            return GetDatabaseIdentity( TestSampleDataPackage.GetIdentity() );
        }
    }
}
