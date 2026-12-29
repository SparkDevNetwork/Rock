using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;

namespace Rock.Tests.Integration.TestFramework.Database
{
    /// <summary>
    /// All unit tests that require database access should inherit from
    /// this class. It will abstract how away how a database is provided
    /// to each test. This is done with docker images.
    /// </summary>
    public abstract class DatabaseTestsBase
    {
        /// <summary>
        /// Initialize the test database container.
        /// </summary>
        /// <param name="container"></param>
        public static void InitializeContainer( TestDatabaseContainer container )
        {
            _container = container;
        }

        /// <summary>
        /// <c>true</c> if we need to destroy the test container after the
        /// current test has finished.
        /// </summary>
        private bool _testWantsIsolatedDatabase = false;

        /// <summary>
        /// The current container providing the database.
        /// </summary>
        private static TestDatabaseContainer _container;

        /// <summary>
        /// <c>true</c> if the container has been used by a test already.
        /// </summary>
        private static bool _containerIsDirty = false;

        /// <summary>
        /// <c>true</c> if the single container is running and has its snapshot.
        /// </summary>
        private static bool _isSingleContainerReady = false;

        /// <summary>
        /// The test class the current snapshot was taken for, or <c>null</c>
        /// if there is no snapshot in the current container.
        /// </summary>
        private static Type _snapshotTestClass;

        /// <summary>
        /// <c>true</c> if the database must be reverted to the snapshot before
        /// the next test runs, because the previous test asked for isolation.
        /// </summary>
        private static bool _isSnapshotRevertNeeded = false;

        /// <summary>
        /// The name of the test that finished last.
        /// </summary>
        private static string _lastTestName;

        /// <summary>
        /// Measures how long the current test runs.
        /// </summary>
        private readonly Stopwatch _testStopwatch = new Stopwatch();

        /// <summary>
        /// The RockApp that was in use when the current test started.
        /// </summary>
        private RockApp _rockAppAtTestStart;

        /// <summary>
        /// The scope of the RockApp for the current test database. Use it to
        /// read the bus messages and logged exceptions that were captured. Tests
        /// that are not isolated share it with the rest of their class, so look
        /// for a specific message or exception.
        /// </summary>
        protected static TestHelper.RockAppScope CurrentRockAppScope => _container.RockAppScope;

        /// <summary>
        /// Set by the test framework to indicate which test is running.
        /// </summary>
        public TestContext TestContext { get; set; }

        #region Methods

        /// <summary>
        /// Starts a new container, after stopping the previous container,
        /// for a fresh database.
        /// </summary>
        /// <returns>A task that indicates when the operation has completed.</returns>
        private static async Task StartNewContainer()
        {
            if ( _isSingleContainerReady && await TryRevertSingleContainer() )
            {
                return;
            }

            await DisposeDatabaseInstanceAsync();

            // Initialize a new database instance in the container.
            LogHelper.Log( $"Starting Database Instance..." );

            var stopwatch = Stopwatch.StartNew();

            try
            {
                await _container.StartAsync();

                if ( !_container.HasCurrentInstance )
                {
                    throw new Exception( "The container failed to provide a valid database instance." );
                }
            }
            catch ( Exception ex )
            {
                LogHelper.LogError( ex, "The database instance failed to start." );

                // Rethrow without naming the exception, which would reset its
                // stack trace to this line and hide where the failure came from.
                throw;
            }

            LogHelper.Log( $"Starting Database Instance: completed. [Elapsed={stopwatch.ElapsedMilliseconds}ms]" );

            _containerIsDirty = false;
            _snapshotTestClass = null;
            _isSnapshotRevertNeeded = false;

            TestSequenceLog.Add( "container start", null, null, stopwatch.ElapsedMilliseconds );

            if ( DatabaseContainerSettings.IsSingleContainerEnabled && _container is ISnapshotTestDatabaseContainer snapshotContainer )
            {
                await snapshotContainer.CreateSnapshotAsync();
                _isSingleContainerReady = true;
            }
        }

        /// <summary>
        /// Reverts the single container to the state it was in when it started.
        /// </summary>
        /// <returns><c>true</c> if the database is ready, or <c>false</c> if a new container must be started.</returns>
        private static async Task<bool> TryRevertSingleContainer()
        {
            try
            {
                await ( ( ISnapshotTestDatabaseContainer ) _container ).RevertToSnapshotAsync();
            }
            catch ( Exception ex )
            {
                // The rest of the run can still give useful results with a new
                // container, but the log must show that it was needed.
                TestSequenceLog.Add( "revert failed", _lastTestName, ex.Message );
                LogHelper.LogError( ex, "The database could not be reverted, so a new container will be started." );

                _isSingleContainerReady = false;

                return false;
            }

            _containerIsDirty = false;
            _isSnapshotRevertNeeded = false;

            return true;
        }

        /// <summary>
        /// Called before any test is executed in the entire class.
        /// </summary>
        /// <param name="context">The context of the first test that will be run.</param>
        /// <returns>A task that indicates when the operation has completed.</returns>
        [ClassInitialize( InheritanceBehavior.BeforeEachDerivedClass )]
        public static Task ContainerClassInitialize( TestContext context )
        {
            TestSequenceLog.Add( "class start", context.FullyQualifiedTestClassName );

            return StartNewContainer();
        }

        /// <summary>
        /// Called after every test in the class has finished executing.
        /// </summary>
        /// <returns>A task that indicates when the cleanup has completed.</returns>
        [ClassCleanup( InheritanceBehavior.BeforeEachDerivedClass )]
        public static async Task ContainerClassCleanup()
        {
            if ( ( DatabaseContainerSettings.IsSnapshotResetEnabled || DatabaseContainerSettings.IsSingleContainerEnabled ) && _container is ISnapshotTestDatabaseContainer snapshotContainer )
            {
                await snapshotContainer.RecordBackgroundWorkAsync( "class end", _lastTestName );
            }

            // The single container is reverted when the next class starts.
            if ( DatabaseContainerSettings.IsSingleContainerEnabled )
            {
                return;
            }

            // Make sure we shut down the container at the end of all tests
            // in this class.
            await DisposeDatabaseInstanceAsync();
        }

        /// <summary>
        /// Called before each test in the class is executed. This will
        /// also be called before each data row of the test is executed.
        /// So if a test has 20 data rows and requests a new database, we
        /// will spin up a new database 20 times.
        /// </summary>
        /// <returns>A task that indicates when the initialization has completed.</returns>
        [TestInitialize]
        public async Task ContainerTestInitialize()
        {
            var method = GetType().GetMethod( TestContext.TestName );

            _testWantsIsolatedDatabase = method.GetCustomAttribute<IsolatedTestDatabaseAttribute>() != null
                || GetType().GetCustomAttribute<IsolatedTestDatabaseAttribute>() != null;

            try
            {
                await PrepareDatabase();

                _rockAppAtTestStart = RockApp.Current;
            }
            finally
            {
                TestSequenceLog.Add( "test start", $"{GetType().FullName}.{TestContext.TestName}", _testWantsIsolatedDatabase ? "isolated" : null );
                _testStopwatch.Restart();
            }
        }

        /// <summary>
        /// Gets the database ready for the next test.
        /// </summary>
        /// <returns>A task that indicates when the database is ready.</returns>
        private async Task PrepareDatabase()
        {
            var snapshotContainer = _container as ISnapshotTestDatabaseContainer;

            if ( DatabaseContainerSettings.IsSingleContainerEnabled && snapshotContainer != null )
            {
                if ( _isSnapshotRevertNeeded || ( _testWantsIsolatedDatabase && _containerIsDirty ) )
                {
                    await snapshotContainer.RecordBackgroundWorkAsync( "revert", _lastTestName );
                    await StartNewContainer();
                }

                return;
            }

            if ( DatabaseContainerSettings.IsSnapshotResetEnabled && snapshotContainer != null )
            {
                await PrepareSnapshotDatabase( snapshotContainer );
                return;
            }

            if ( !_container.HasCurrentInstance || ( _testWantsIsolatedDatabase && _containerIsDirty ) )
            {
                await StartNewContainer();
            }
        }

        /// <summary>
        /// Gets the database ready for the next test by using a snapshot
        /// instead of a new container.
        /// </summary>
        /// <param name="snapshotContainer">The container that holds the database.</param>
        /// <returns>A task that indicates when the database is ready.</returns>
        private async Task PrepareSnapshotDatabase( ISnapshotTestDatabaseContainer snapshotContainer )
        {
            if ( !_container.HasCurrentInstance )
            {
                await StartNewContainer();
            }

            /*
                12/1/26 - CLAUDE

                The snapshot is taken before the first test of each class, not
                when the container starts. By then the class's own
                [ClassInitialize] has run, so an isolated test is reverted to
                the data that method added. With a new container an isolated
                test, and every test after it in the class, starts from the
                bare image and loses that data.

                Reason: Isolated tests keep the data their class set up.
            */
            if ( _snapshotTestClass != GetType() )
            {
                await snapshotContainer.CreateSnapshotAsync();

                _snapshotTestClass = GetType();
                _containerIsDirty = false;
                _isSnapshotRevertNeeded = false;

                return;
            }

            if ( _isSnapshotRevertNeeded || ( _testWantsIsolatedDatabase && _containerIsDirty ) )
            {
                await snapshotContainer.RecordBackgroundWorkAsync( "revert", _lastTestName );
                await snapshotContainer.RevertToSnapshotAsync();

                _containerIsDirty = false;
                _isSnapshotRevertNeeded = false;
            }
        }

        /// <summary>
        /// Called after each test in the class has completed.
        /// </summary>
        /// <returns>A task that indicates when cleanup is completed.</returns>
        [TestCleanup]
        public async Task ContainerTestCleanup()
        {
            _containerIsDirty = true;
            _lastTestName = $"{GetType().FullName}.{TestContext.TestName}";

            TestSequenceLog.Add( "test end", _lastTestName, TestContext.CurrentTestOutcome.ToString(), _testStopwatch.ElapsedMilliseconds );

            var hasLeftRockAppChanged = _rockAppAtTestStart != null && !ReferenceEquals( RockApp.Current, _rockAppAtTestStart );

            if ( hasLeftRockAppChanged )
            {
                RockApp.Current = _rockAppAtTestStart;
            }

            await ReleaseDatabase();

            // Fail the test that caused it. Otherwise the error would show up in
            // whichever test ends the scope of the database.
            if ( hasLeftRockAppChanged )
            {
                throw new InvalidOperationException( $"{_lastTestName} replaced RockApp.Current and did not put it back. Dispose the RockAppScope before the test ends." );
            }
        }

        /// <summary>
        /// Makes sure the next test does not use the database of a test that
        /// asked for isolation.
        /// </summary>
        /// <returns>A task that indicates when the operation has completed.</returns>
        private async Task ReleaseDatabase()
        {
            // If the test indicated that it needed an isolated database
            // then shut it down so the next test gets a fresh one.
            if ( _testWantsIsolatedDatabase )
            {
                // With snapshots the revert waits for the next test, so the
                // last test of a class does not revert a database that is
                // about to be disposed anyway.
                if ( ( DatabaseContainerSettings.IsSnapshotResetEnabled || DatabaseContainerSettings.IsSingleContainerEnabled ) && _container is ISnapshotTestDatabaseContainer )
                {
                    _isSnapshotRevertNeeded = true;
                    return;
                }

                await DisposeDatabaseInstanceAsync();
            }
        }

        private static async Task DisposeDatabaseInstanceAsync()
        {
            if ( _container.HasCurrentInstance )
            {
                // Dispose the current database instance held in the container.
                await _container.DisposeAsync();
            }
        }

        #endregion
    }
}
