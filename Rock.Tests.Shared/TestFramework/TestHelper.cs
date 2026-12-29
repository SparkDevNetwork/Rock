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
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using Rock.Configuration;
using Rock.Data;
using Rock.Net;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility.HtmlSanitization;
using Rock.Web;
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
        /// Creates a scoped RockApp that uses a real database. Like every RockApp
        /// made by this class, it captures bus messages and logged exceptions
        /// instead of processing them.
        /// </summary>
        /// <remarks>
        /// Tests that inherit from <c>DatabaseTestsBase</c> already run in such a
        /// scope and can read it from <c>CurrentRockAppScope</c>. Only create
        /// another one to change the services, such as removing a sink in the
        /// tests of the feature it replaces.
        /// </remarks>
        /// <param name="connectionString">The connection string of the database.</param>
        /// <param name="configureApp">A function to call to perform additional configuration of the services.</param>
        /// <returns>An instance of <see cref="RockAppScope"/>.</returns>
        internal static RockAppScope CreateScopedDatabaseRockApp( string connectionString, Action<ServiceCollection> configureApp = null )
        {
            return new RockAppScope( CreateRockApp( connectionString, configureApp ) );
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
            EnsureDataEncryptionKey();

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

            var app = CreateRockApp( "Server=localhost\\MockInstance;Database=Rock", sc =>
            {
                sc.AddSingleton( rockContextFactory );
                sc.AddSingleton<IDatabaseConfiguration>( databaseConfigurationMock.Object );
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
        /// Provides an encryption key if the test project does not have one in
        /// its app.config file. Common features, such as the security grant of
        /// a detail block, do not work without a key.
        /// </summary>
        private static void EnsureDataEncryptionKey()
        {
            // Rock reads the key directly from the app settings. This only
            // changes the settings in memory.
            if ( ConfigurationManager.AppSettings["DataEncryptionKey"].IsNullOrWhiteSpace() )
            {
                ConfigurationManager.AppSettings["DataEncryptionKey"] = "This key is only used by unit tests.";
            }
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

            // Blocks need this to add a link to a CSS file.
            sc.AddSingleton<CssProcessor>();

            sc.AddSingleton<IRockContextFactory, RockContextFactory>();

            /*
                12/26/26 - CLAUDE

                Bus tasks and exception logging run on background threads that
                nothing waits for. In unit tests they would use the mocked
                context, and the bus would log a "bus was not ready" exception
                because there is no transport. In integration tests they kept
                using the database after their test had finished, so they could
                change what a later test sees.

                Test bus behavior in two parts: that the message was sent, with
                RockAppScope.WaitForBusMessageAsync, and that the handler does
                its job, by calling its Execute method directly.

                Reason: Keep background work from outliving the test that started it.
            */
            sc.AddSingleton<IExceptionLogSink>( new TestExceptionLogSink() );
            sc.AddSingleton<IBusMessageSink>( new TestBusMessageSink() );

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
                    the process. Rock's own test projects run as their own
                    process, but a plugin test project may still use VSTest,
                    where that is the test host (testhost.dll.config) and not
                    the test assembly's config file. So the test assembly's
                    config file is read explicitly from the output folder.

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
                GetRequiredSink<IExceptionLogSink, TestExceptionLogSink>().Exceptions;

            /// <summary>
            /// Gets a snapshot of the messages that were published, sent, or
            /// requested on the <c>RockMessageBus</c> during this scope. Under the
            /// test framework these are captured rather than sent to a real
            /// transport, so a test can assert on what was published.
            /// </summary>
            public IReadOnlyList<object> PublishedBusMessages =>
                GetRequiredSink<IBusMessageSink, TestBusMessageSink>().Messages;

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
            /// Gets a snapshot of the bus messages of one type that were captured
            /// during this scope.
            /// </summary>
            /// <typeparam name="TMessage">The type of message to get.</typeparam>
            /// <returns>The messages, in the order they were sent.</returns>
            public IReadOnlyList<TMessage> GetBusMessages<TMessage>()
            {
                return PublishedBusMessages.OfType<TMessage>().ToList();
            }

            /// <summary>
            /// Waits for a bus message to be captured. Some messages are sent from a
            /// background thread after the transaction commits, such as those that
            /// use <c>SendWhen</c>, so they can arrive shortly after the save returns.
            /// </summary>
            /// <typeparam name="TMessage">The type of message to wait for.</typeparam>
            /// <param name="predicate">Identifies the message to wait for.</param>
            /// <returns>The first matching message.</returns>
            /// <exception cref="TimeoutException">No matching message was sent within 10 seconds.</exception>
            public async Task<TMessage> WaitForBusMessageAsync<TMessage>( Func<TMessage, bool> predicate )
                where TMessage : class
            {
                var stopwatch = Stopwatch.StartNew();

                while ( true )
                {
                    var message = GetBusMessages<TMessage>().FirstOrDefault( predicate );

                    if ( message != null )
                    {
                        return message;
                    }

                    if ( stopwatch.Elapsed.TotalSeconds > 10 )
                    {
                        throw new TimeoutException( $"No matching {typeof( TMessage ).FullName} was sent on the message bus." );
                    }

                    await Task.Delay( 20 );
                }
            }

            /// <summary>
            /// Gets a capture sink of this scope's RockApp.
            /// </summary>
            /// <typeparam name="TService">The type the sink is registered as.</typeparam>
            /// <typeparam name="TSink">The type of the sink.</typeparam>
            /// <returns>The sink.</returns>
            /// <exception cref="InvalidOperationException">The RockApp does not capture. Without this check, a test that expects nothing to be captured would pass.</exception>
            private TSink GetRequiredSink<TService, TSink>()
                where TSink : class
            {
                return App.GetService( typeof( TService ) ) as TSink
                    ?? throw new InvalidOperationException( $"The RockApp of this scope does not have a {typeof( TSink ).Name}." );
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
