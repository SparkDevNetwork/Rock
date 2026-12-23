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
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using Rock.Configuration;
using Rock.Data;
using Rock.Net;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility.HtmlSanitization;
using Rock.Web.Cache;

namespace Rock.Tests.Shared.TestFramework
{
    public static class TestHelper
    {
        static TestHelper()
        {
            // Add the console as the default trace output.
            Trace.Listeners.Add( new TextWriterTraceListener( Console.Out ) );
        }

        /// <summary>
        /// Write a message to the current trace output.
        /// </summary>
        /// <param name="message"></param>
        public static void Log( string message )
        {
            var timestamp = DateTime.Now.ToString( "HH:mm:ss.fff" );
            Trace.WriteLine( $"[{timestamp}] {message}" );
        }

        #region RockApp Initialization

        /// <summary>
        /// Configures the RockApp instance for unit testing with the provided
        /// connection string, which may be <c>null</c>.
        /// </summary>
        /// <param name="connectionString">The connection string to use for configuring the RockApp.</param>
        internal static void ConfigureRockApp( string connectionString )
        {
            var app = CreateRockApp( connectionString, null );

            RockApp.Current = app;
        }

        /// <summary>
        /// Creates a new scoped RockApp instance with no database configuration.
        /// When the instance is no longer required the scope should be disposed.
        /// </summary>
        /// <returns>An instance of <see cref="RockAppScope"/>.</returns>
        public static RockAppScope CreateScopedRockApp()
        {
            return CreateScopedRockApp( null );
        }

        /// <summary>
        /// Creates a new scoped RockApp instance with database configuration.
        /// When the instance is no longer required the scope should be disposed.
        /// </summary>
        /// <param name="configureApp">A function to call to perform additional configuration of the services.</param>
        /// <returns>An instance of <see cref="RockAppScope"/>.</returns>
        public static RockAppScope CreateScopedRockApp( Action<ServiceCollection> configureApp )
        {
            var rockContextMock = MockDatabaseHelper.CreateRockContextMock();
            var rockContextFactory = MockDatabaseHelper.CreateRockContextFactory( rockContextMock );

            // Provide a mocked IDatabaseConfiguration. The real implementation
            // queries a live database in its constructor to determine the
            // platform, version, edition and size - none of which is available
            // when running against a mocked context. Using the real one would
            // open a connection to a non-existent server and block until the
            // connection timeout elapsed.
            var databaseConfigurationMock = new Mock<IDatabaseConfiguration>( MockBehavior.Loose );
            databaseConfigurationMock.Setup( m => m.IsDatabaseAvailable ).Returns( true );

            // Register sinks that capture the side effects a unit test would
            // otherwise fire against the shared mocked context: background
            // exception logging and message bus publishing. With these in place
            // the bus never tries to reach a real transport (so it never logs a
            // "bus was not ready" exception) and any exception that is logged is
            // captured here instead of being written to the mocked RockContext
            // on a background thread.
            var exceptionLogSink = new TestExceptionLogSink();
            var busMessageSink = new TestBusMessageSink();

            var app = CreateRockApp( "Server=localhost\\MockInstance;Database=Rock", sc =>
            {
                sc.AddSingleton( rockContextFactory );
                sc.AddSingleton<IDatabaseConfiguration>( databaseConfigurationMock.Object );
                sc.AddSingleton<IExceptionLogSink>( exceptionLogSink );
                sc.AddSingleton<IBusMessageSink>( busMessageSink );
                configureApp?.Invoke( sc );
            } );

            return new RockAppScope( app );
        }

        /// <summary>
        /// The connection string of <see cref="CreateScopedRockAppWithUnusableDatabase"/>.
        /// It is malformed on purpose, so opening a connection with it fails at
        /// once instead of waiting for a connection timeout.
        /// </summary>
        private const string UnusableConnectionString = "Unusable test connection string: this code must not open a database connection through RockApp.";

        /// <summary>
        /// Creates a scoped RockApp whose connection strings cannot be used, so
        /// any <c>RockContext</c> or <c>DbService</c> call that reaches the
        /// database inside the scope fails. Use it around code that must not
        /// touch the database through RockApp, such as running SQL migrations,
        /// which use their own connection. Building a <c>RockContext</c> still
        /// works; opening its connection does not.
        /// </summary>
        /// <returns>An instance of <see cref="RockAppScope"/>.</returns>
        public static RockAppScope CreateScopedRockAppWithUnusableDatabase()
        {
            // The real IDatabaseConfiguration queries the database when it is
            // created, which would fail on the unusable connection string.
            var databaseConfigurationMock = new Mock<IDatabaseConfiguration>( MockBehavior.Loose );

            var app = CreateRockApp( UnusableConnectionString, sc =>
            {
                sc.AddSingleton<IDatabaseConfiguration>( databaseConfigurationMock.Object );
            } );

            return new RockAppScope( app );
        }

        /// <summary>
        /// Creates a new RockApp object with the provided connection string.
        /// </summary>
        /// <param name="connectionString">The connection string to be used for the RockApp object.</param>
        /// <param name="configureApp">A function to call to perform additional configuration of the services.</param>
        private static RockApp CreateRockApp( string connectionString, Action<ServiceCollection> configureApp )
        {
            var sc = new ServiceCollection();

            var hostingMock = new Mock<IHostingSettings>( MockBehavior.Loose );

            hostingMock.Setup( a => a.ApplicationStartDateTime )
                .Returns( DateTime.Now );
            hostingMock.Setup( a => a.VirtualRootPath ).Returns( "/" );
            hostingMock.Setup( a => a.WebRootPath )
                .Returns( GetRockWebPath() ?? Directory.GetCurrentDirectory() );
            hostingMock.Setup( a => a.NodeName ).Returns( "TestNode" );

            // A Loose mock returns null for anything not stubbed, which is
            // indistinguishable from a real machine reporting no name. Stub it so a
            // test comparing against this value has something to compare.
            hostingMock.Setup( a => a.MachineName ).Returns( "TestMachine" );

            sc.AddSingleton<IConnectionStringProvider>( new TestConnectionStringProvider( connectionString ) );
            sc.AddSingleton<IInitializationSettings, TestInitializationSettings>();
            sc.AddSingleton<IDatabaseConfiguration, DatabaseConfiguration>();
            sc.AddSingleton<IUserAgentParser, UserAgentParser>();
            sc.AddSingleton( hostingMock.Object );
            sc.AddSingleton<IHtmlAllowListSanitizer, HtmlAllowListSanitizer>();

            sc.AddSingleton<IRockContextFactory, RockContextFactory>();

            configureApp?.Invoke( sc );

            var app = new RockApp( sc.BuildServiceProvider() );

            if ( app.GetDatabaseConfiguration() is DatabaseConfiguration databaseConfig )
            {
                databaseConfig.IsDatabaseAvailable = connectionString.IsNotNullOrWhiteSpace();
            }

            return app;
        }

        /// <summary>
        /// Gets the path to the RockWeb folder. This is determined automatically
        /// by searching for the solution file.
        /// </summary>
        /// <returns>The path to the RockWeb folder or <c>null</c> if it could not be determined.</returns>
        private static string GetRockWebPath()
        {
            var directory = new DirectoryInfo( Directory.GetCurrentDirectory() );

            while ( directory != null )
            {
                var solutionFile = Path.Combine( directory.FullName, "Rock.sln" );

                if ( File.Exists( solutionFile ) )
                {
                    return Path.Combine( directory.FullName, "RockWeb" ) + Path.DirectorySeparatorChar;
                }

                directory = directory.Parent;
            }

            return null;
        }

        /// <summary>
        /// Connection string provider for running integration unit tests.
        /// </summary>
        private class TestConnectionStringProvider : IConnectionStringProvider
        {
            /// <inheritdoc/>
            public string ConnectionString { get; }

            /// <inheritdoc/>
            public string ReadOnlyConnectionString { get; }

            /// <inheritdoc/>
            public string AnalyticsConnectionString { get; }

            /// <summary>
            /// Initializes a new instance of the <see cref="TestConnectionStringProvider"/> class.
            /// </summary>
            /// <param name="connectionString">The connection string to be used.</param>
            public TestConnectionStringProvider( string connectionString )
            {
                ConnectionString = connectionString;
                ReadOnlyConnectionString = connectionString;
                AnalyticsConnectionString = connectionString;
            }
        }

        /// <summary>
        /// Provides the initialization settings for integration unit tests.
        /// </summary>
        private class TestInitializationSettings : InitializationSettings
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="TestInitializationSettings"/> class.
            /// </summary>
            /// <param name="connectionStringProvider">The interface for providing connection strings.</param>
            public TestInitializationSettings( IConnectionStringProvider connectionStringProvider )
                : base( connectionStringProvider )
            {
                // This should probably be updated to hard code most of these values
                // rather than trying to pull them from the app.config.
#if NET
                var settings = LoadTestAssemblyAppSettings();
#else
                var settings = ConfigurationManager.AppSettings;
#endif

                IsRunScheduledJobsEnabled = settings["RunJobsInIISContext"]?.AsBoolean() ?? false;
                OrganizationTimeZone = settings["OrgTimeZone"]?.ToStringSafe();
                PasswordKey = settings["PasswordKey"]?.ToStringSafe();
                DataEncryptionKey = settings["DataEncryptionKey"]?.ToStringSafe();
                RockStoreUrl = settings["RockStoreUrl"]?.ToStringSafe();
                IsDuplicateGroupMemberRoleAllowed = settings["AllowDuplicateGroupMembers"]?.AsBoolean() ?? false;
                IsCacheStatisticsEnabled = settings["CacheManagerEnableStatistics"]?.AsBoolean() ?? false;
                ObservabilityServiceName = settings["ObservabilityServiceName"]?.ToStringSafe();
                AzureSignalREndpoint = settings["AzureSignalREndpoint"]?.ToStringSafe();
                AzureSignalRAccessKey = settings["AzureSignalRAccessKey"]?.ToStringSafe();
                SparkApiUrl = settings["SparkApiUrl"]?.ToStringSafe();
                NodeName = settings["NodeName"]?.ToStringSafe();
                OldPasswordKeys = GetNumberedValues( key => settings[key], "OldPasswordKey" );
                OldDataEncryptionKeys = GetNumberedValues( key => settings[key], "OldDataEncryptionKey" );
            }

#if NET
            /// <summary>
            /// Reads the appSettings of the test assembly's own config file.
            /// </summary>
            /// <returns>The appSettings, or an empty collection if there is no config file.</returns>
            private static System.Collections.Specialized.NameValueCollection LoadTestAssemblyAppSettings()
            {
                /*
                    11/17/26 - CLAUDE

                    On .NET Core, ConfigurationManager reads the config file of
                    the process, which for tests is the test host
                    (testhost.dll.config), not the test assembly's
                    Rock.Tests.dll.config. So the test assembly's config file is
                    read explicitly from the output folder.

                    Reason: Give tests their app.config settings on .NET Core.
                */
                var settings = new System.Collections.Specialized.NameValueCollection();
                var configFile = Directory.GetFiles( AppContext.BaseDirectory, "*.dll.config" )
                    .Where( f => !Path.GetFileName( f ).StartsWith( "testhost", StringComparison.OrdinalIgnoreCase ) )
                    .OrderBy( f => f )
                    .FirstOrDefault();

                if ( configFile == null )
                {
                    return settings;
                }

                var configuration = ConfigurationManager.OpenMappedExeConfiguration(
                    new ExeConfigurationFileMap { ExeConfigFilename = configFile },
                    ConfigurationUserLevel.None );

                foreach ( KeyValueConfigurationElement setting in configuration.AppSettings.Settings )
                {
                    settings[setting.Key] = setting.Value;
                }

                return settings;
            }
#endif

            /// <inheritdoc/>
            public override void Save()
            {
                throw new NotImplementedException();
            }
        }

        /// <summary>
        /// A wrapper around a RockApp that scopes itself so a using statement
        /// will shutdown the RockApp instance and restore the previous
        /// configuration.
        /// </summary>
        public class RockAppScope : IDisposable
        {
            public RockApp App { get; }

            /// <summary>
            /// Gets a snapshot of the exceptions that were logged via
            /// <c>ExceptionLogService</c> during this scope. Under the test
            /// framework these are captured rather than written to the database,
            /// so a test can assert on what was (or was not) logged.
            /// </summary>
            public IReadOnlyList<Exception> LoggedExceptions =>
                ( App.GetService( typeof( IExceptionLogSink ) ) as TestExceptionLogSink )?.Exceptions
                ?? ( IReadOnlyList<Exception> ) Array.Empty<Exception>();

            /// <summary>
            /// Gets a snapshot of the messages that were published, sent, or
            /// requested on the <c>RockMessageBus</c> during this scope. Under the
            /// test framework these are captured rather than sent to a real
            /// transport, so a test can assert on what was published.
            /// </summary>
            public IReadOnlyList<object> PublishedBusMessages =>
                ( App.GetService( typeof( IBusMessageSink ) ) as TestBusMessageSink )?.Messages
                ?? ( IReadOnlyList<object> ) Array.Empty<object>();

            private readonly RockApp _previousApp;

            private readonly DateTime? _previousTestDateTimeUtc;

            private readonly TimeZoneInfo _previousTestOrgTimeZone;

            /// <summary>
            /// Initializes a new instance of the RockAppScope class.
            /// </summary>
            /// <param name="serviceProvider">The service provider to be used within the scope.</param>
            public RockAppScope( RockApp app )
            {
                App = app;
                _previousApp = RockApp.Current;

                // Snapshot the current date/time overrides so any changes made within
                // this scope are reverted when it is disposed. These are normally null.
                _previousTestDateTimeUtc = RockDateTime.TestCurrentDateTimeUtcOverride;
                _previousTestOrgTimeZone = RockDateTime.TestOrgTimeZoneInfoOverride;

                RockApp.Current = app;
            }

            /// <summary>
            /// Overrides the organization time zone for the duration of this scope. This
            /// determines the time zone used to calculate <see cref="RockDateTime.Now"/>.
            /// </summary>
            /// <param name="timeZone">The organization time zone to use.</param>
            /// <returns>This scope, to allow calls to be chained.</returns>
            public RockAppScope SetOrgTimeZone( TimeZoneInfo timeZone )
            {
                RockDateTime.TestOrgTimeZoneInfoOverride = timeZone;

                return this;
            }

            /// <summary>
            /// Freezes <see cref="RockDateTime.Now"/> at the specified organization
            /// wall-clock time for the duration of this scope. The value is interpreted
            /// in the organization time zone currently in effect, so pin the time zone
            /// first (via <see cref="SetOrgTimeZone"/> or the two-argument overload) when
            /// the result needs to be deterministic across environments.
            /// </summary>
            /// <param name="organizationDateTime">The organization-local date and time to freeze at.</param>
            /// <returns>This scope, to allow calls to be chained.</returns>
            public RockAppScope SetCurrentDateTime( DateTime organizationDateTime )
            {
                // Interpret the value as a wall-clock time in the organization time zone
                // and convert it to the UTC instant that the override actually stores.
                var unspecified = DateTime.SpecifyKind( organizationDateTime, DateTimeKind.Unspecified );

                RockDateTime.TestCurrentDateTimeUtcOverride = TimeZoneInfo.ConvertTimeToUtc( unspecified, RockDateTime.OrgTimeZoneInfo );

                return this;
            }

            /// <summary>
            /// Sets the organization time zone and freezes <see cref="RockDateTime.Now"/>
            /// at the specified organization wall-clock time, in a single call. This is
            /// the recommended way to make a date/time-sensitive test deterministic.
            /// </summary>
            /// <param name="organizationDateTime">The organization-local date and time to freeze at.</param>
            /// <param name="organizationTimeZone">The organization time zone the value is expressed in.</param>
            /// <returns>This scope, to allow calls to be chained.</returns>
            public RockAppScope SetCurrentDateTime( DateTime organizationDateTime, TimeZoneInfo organizationTimeZone )
            {
                SetOrgTimeZone( organizationTimeZone );

                return SetCurrentDateTime( organizationDateTime );
            }

            /// <summary>
            /// Freezes the current instant at the specified UTC date and time for the
            /// duration of this scope. Use this overload when the test already reasons in
            /// UTC; otherwise prefer <see cref="SetCurrentDateTime(DateTime, TimeZoneInfo)"/>.
            /// </summary>
            /// <param name="utcDateTime">The UTC instant to freeze at.</param>
            /// <returns>This scope, to allow calls to be chained.</returns>
            public RockAppScope SetCurrentDateTimeUtc( DateTime utcDateTime )
            {
                // Normalize to a UTC-kind value so the downstream time zone conversion
                // treats it as UTC. A Local value is converted; anything else is labeled.
                var utc = utcDateTime.Kind == DateTimeKind.Local
                    ? utcDateTime.ToUniversalTime()
                    : DateTime.SpecifyKind( utcDateTime, DateTimeKind.Utc );

                RockDateTime.TestCurrentDateTimeUtcOverride = utc;

                return this;
            }

            /// <summary>
            /// Clears any frozen current instant set within this scope, restoring
            /// <see cref="RockDateTime.Now"/> to the real system clock. The organization
            /// time zone override, if any, is left in place.
            /// </summary>
            /// <returns>This scope, to allow calls to be chained.</returns>
            public RockAppScope ClearCurrentDateTime()
            {
                RockDateTime.TestCurrentDateTimeUtcOverride = null;

                return this;
            }

            /// <inheritdoc/>
            public void Dispose()
            {
                if ( ReferenceEquals( RockApp.Current, App ) )
                {
                    // Revert any date/time overrides made within this scope.
                    RockDateTime.TestCurrentDateTimeUtcOverride = _previousTestDateTimeUtc;
                    RockDateTime.TestOrgTimeZoneInfoOverride = _previousTestOrgTimeZone;

                    RockCache.ClearAllCachedItems( false );
                    RockApp.Current = _previousApp;
                }
                else
                {
                    throw new InvalidOperationException( "RockApp.Current is not expected value while disposing RockAppScope." );
                }
            }
        }

        #endregion
    }
}
