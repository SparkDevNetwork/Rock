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
using System.Linq;

using Microsoft.Data.SqlClient;

using Rock.Configuration;
using Rock.Tests.Shared.Constants;
using Rock.Tests.Shared.Utility;
using Rock.Web;
using Rock.Web.Cache;

using RockSampleData.Loader;

namespace Rock.Tests.Integration.TestFramework.Database
{
    /// <summary>
    /// Loads the Rock Sample Data package into a new test database, the same
    /// way the Sample Data Installer block does.
    /// </summary>
    internal static class TestSampleDataLoader
    {
        /// <summary>
        /// The password every sample login gets.
        /// </summary>
        public const string LoginPassword = "password";

        /// <summary>
        /// Loads the sample data into the database Rock is configured to use.
        /// The database must be migrated and hold no people beyond the ones a
        /// new Rock install creates.
        /// </summary>
        public static void Load()
        {
            LogHelper.Log( $"Load Sample Data: running... [Identity={TestSampleDataPackage.GetIdentity()}]" );

            var options = new DatasetLoadOptions
            {
                RockVersion = Rock.VersionInfo.VersionInfo.GetRockSemanticVersionNumber(),
                Seed = TestSampleDataPackage.Seed,

                /*
                    12/1/26 - CLAUDE

                    The anchor is passed explicitly. The loader's default is
                    today on the database server, and the SQL Server container
                    runs in UTC, so an evening build in Rock's time zone would
                    anchor on tomorrow.

                    Reason: Anchor the data on Rock's today, not the server's.
                */
                Anchor = RockDateTime.Today,

                /*
                    12/1/26 - CLAUDE

                    Every part except check images, calendar events and event
                    registrations. Check images are one of the slowest steps,
                    and no test reads them. The calendar part turns Rock's own
                    sample events (Staff Meeting, Rock Solid Finances Class and
                    the rest) into its own events and adds dozens more, and the
                    event and calendar tests are written against Rock's events.
                    Registrations need the calendar, so they are left out too.

                    Reason: Keep Rock's baseline calendar events for the event tests.
                */
                Parts = SampleDataParts.All
                    .Select( part => part.Part )
                    .Where( part => part != SampleDataPart.CheckImages
                        && part != SampleDataPart.Calendar
                        && part != SampleDataPart.Registrations )
                    .ToList(),

                PasswordKey = RockApp.Current.InitializationSettings.PasswordKey,
                DataEncryptionKey = RockApp.Current.InitializationSettings.DataEncryptionKey,
                LoginPasswordHash = GetLoginPasswordHash(),
                Progress = new SynchronousProgress<LoadProgressReport>( report => LogHelper.Log( report.Message ) )
            };

            AddEf6MigrationHistoryShim();

            try
            {
                DatasetLoader.Load( GetConnectionString(), TestSampleDataPackage.Open(), options );
            }
            finally
            {
                RemoveEf6MigrationHistoryShim();
            }

            SetAlishaMarbleGuid();

            // The loader bulk-writes past Rock's services, so every in-memory
            // cache is stale once the load commits.
            RockCache.ClearAllCachedItems();

            SystemSettings.SetValue( SystemKey.SystemSetting.SAMPLEDATA_DATE, RockDateTime.Now.ToString( "s" ) );

            LogHelper.Log( "Load Sample Data: completed." );
        }

        /// <summary>
        /// Gives Alisha Marble her Cast Guid.
        /// </summary>
        private static void SetAlishaMarbleGuid()
        {
            /*
                12/1/26 - CLAUDE

                The loader turns the install's Admin person (Person 1) into
                Alisha Marble, and Rock's baseline gives that person a new random
                Guid on every install. So Alisha would have a different Guid in
                every test image, and tests could not find her. Setting it to
                her Cast Guid costs nothing, because the Guid was random anyway.
                Her alias keeps its own Guid; only the copy of her person Guid
                on her aliases changes.

                Reason: Give Alisha Marble a Guid tests can rely on.
            */
            ExecuteSql( $@"
DECLARE @OldPersonGuid UNIQUEIDENTIFIER = (
    SELECT [Guid]
    FROM [dbo].[Person]
    WHERE [Id] = 1
        AND [FirstName] = N'Alisha'
        AND [LastName] = N'Marble' );

IF @OldPersonGuid IS NULL
    THROW 50000, N'Person 1 is not Alisha Marble after the sample data load. The loader changed how it uses the Admin person; update SetAlishaMarbleGuid.', 1;

UPDATE [dbo].[Person]
SET [Guid] = '{TestGuids.TestPeople.AlishaMarble}'
WHERE [Id] = 1;

UPDATE [dbo].[PersonAlias]
SET [AliasPersonGuid] = '{TestGuids.TestPeople.AlishaMarble}'
WHERE [AliasPersonGuid] = @OldPersonGuid;" );
        }

        /*
            12/1/26 - CLAUDE

            TEMPORARY. Loader 0.1.0-alpha.19 decides a database is Rock by
            looking for EF6's [__MigrationHistory] table and reads the newest
            migration from it. Rock's SQL migration runner records migrations in
            [RockMigration] and never creates [__MigrationHistory], so a test
            database built from empty is refused with "This is not a Rock
            database". Until a loader release also accepts [RockMigration], a
            one-row [__MigrationHistory] is created for the load and dropped
            right after, so the image never keeps it.

            Remove this shim, and its calls in Load, once the loader is fixed.

            Reason: Work around the loader's EF6-only Rock database check.
        */

        /// <summary>
        /// Creates a one-row EF6 <c>[__MigrationHistory]</c> table holding the
        /// newest migration Id, so the loader accepts the database. Does
        /// nothing when the table already exists.
        /// </summary>
        private static void AddEf6MigrationHistoryShim()
        {
            var newestMigrationId = DatabaseContainerImageBuilder.GetMigrations().Max( migration => migration.Id );

            ExecuteSql( $@"
IF OBJECT_ID( N'[dbo].[__MigrationHistory]', N'U' ) IS NULL
BEGIN
    CREATE TABLE [dbo].[__MigrationHistory] (
        [MigrationId] NVARCHAR(150) NOT NULL,
        [ContextKey] NVARCHAR(300) NOT NULL,
        [Model] VARBINARY(MAX) NOT NULL,
        [ProductVersion] NVARCHAR(32) NOT NULL,
        CONSTRAINT [PK_dbo.__MigrationHistory] PRIMARY KEY ( [MigrationId], [ContextKey] )
    );

    INSERT INTO [dbo].[__MigrationHistory] ( [MigrationId], [ContextKey], [Model], [ProductVersion] )
    VALUES ( '{newestMigrationId}_SampleDataLoaderShim', 'RockTestsSampleDataLoaderShim', 0x, '6.0.0' );
END" );
        }

        /// <summary>
        /// Drops the table <see cref="AddEf6MigrationHistoryShim"/> created.
        /// The shim's context key marks it, so a real EF6 history table is
        /// never dropped.
        /// </summary>
        private static void RemoveEf6MigrationHistoryShim()
        {
            ExecuteSql( @"
IF OBJECT_ID( N'[dbo].[__MigrationHistory]', N'U' ) IS NOT NULL
    AND NOT EXISTS ( SELECT 1 FROM [dbo].[__MigrationHistory] WHERE [ContextKey] <> 'RockTestsSampleDataLoaderShim' )
BEGIN
    DROP TABLE [dbo].[__MigrationHistory];
END" );
        }

        /// <summary>
        /// Runs a SQL statement against the Rock database.
        /// </summary>
        /// <param name="sql">The SQL to run.</param>
        private static void ExecuteSql( string sql )
        {
            using ( var connection = new SqlConnection( GetConnectionString() ) )
            using ( var command = connection.CreateCommand() )
            {
                connection.Open();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Gets the connection string of the Rock database, set up for the
        /// sample data loader.
        /// </summary>
        /// <returns>The connection string.</returns>
        private static string GetConnectionString()
        {
            var builder = new SqlConnectionStringBuilder( RockApp.Current.InitializationSettings.ConnectionString )
            {
                // The loader uses Microsoft.Data.SqlClient, which requires a
                // trusted server certificate by default. The test containers
                // and LocalDB use certificates this machine does not trust.
                TrustServerCertificate = true
            };

            return builder.ConnectionString;
        }

        /// <summary>
        /// Hashes the sample login password the way Rock's Database login
        /// does, so tests can sign in as the sample people.
        /// </summary>
        /// <returns>The BCrypt hash of <see cref="LoginPassword"/>.</returns>
        private static string GetLoginPasswordHash()
        {
            return new Rock.Security.Authentication.Database().EncryptPassword( LoginPassword );
        }

        #region Support Classes

        /// <summary>
        /// Reports progress on the thread that raised it, so log lines stay in
        /// the order the loader made them.
        /// </summary>
        /// <remarks>
        /// <see cref="Progress{T}"/> posts each report to the thread pool when
        /// there is no synchronization context, which can reorder them.
        /// </remarks>
        /// <typeparam name="T">The type of progress value.</typeparam>
        private sealed class SynchronousProgress<T> : IProgress<T>
        {
            private readonly Action<T> _handler;

            /// <summary>
            /// Initializes a new instance of the <see cref="SynchronousProgress{T}"/> class.
            /// </summary>
            /// <param name="handler">The handler called for each report.</param>
            public SynchronousProgress( Action<T> handler )
            {
                _handler = handler;
            }

            /// <inheritdoc/>
            public void Report( T value )
            {
                _handler( value );
            }
        }

        #endregion Support Classes
    }
}
