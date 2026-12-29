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
using System.Data.SqlClient;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.TestFramework.Database;

/// <summary>
/// Database snapshot support for <see cref="TestDatabaseContainer"/>.
/// </summary>
public partial class TestDatabaseContainer
{
    /// <summary>
    /// The name of the database the tests run against.
    /// </summary>
    private const string DatabaseName = "Rock";

    /// <summary>
    /// The name of the snapshot database. SQL Server can only revert a
    /// database that has exactly one snapshot, so there is only ever one.
    /// </summary>
    private const string SnapshotName = "Rock_TestSnapshot";

    /// <summary>
    /// Reverting copies changed pages back, so a test that wrote a lot
    /// can take longer than the default 30 second command timeout.
    /// </summary>
    private const int SnapshotCommandTimeoutSeconds = 300;

    /// <summary>
    /// How long a revert waits for requests left running by the previous
    /// test before it kills their sessions.
    /// </summary>
    private const int MaximumRequestWaitMilliseconds = 5000;

    /// <summary>
    /// The connection string to the container's master database, used
    /// for the snapshot commands because they can not run while connected
    /// to the Rock database itself.
    /// </summary>
    private string _masterConnectionString;

    /// <summary>
    /// The connection string that Rock uses for the container's database.
    /// </summary>
    private string _rockConnectionString;

    /// <summary>
    /// How many times to try to revert the database.
    /// </summary>
    private const int MaximumRevertAttempts = 5;

    /// <summary>
    /// The cached attributes as they were when the snapshot was taken.
    /// </summary>
    private List<AttributeCache> _snapshotAttributes;

    /// <inheritdoc/>
    async Task ISnapshotTestDatabaseContainer.CreateSnapshotAsync()
    {
        EnsureStarted();

        // Create the recorder before the first test runs, so it sees the
        // commands that test starts.
        _ = BackgroundWorkRecorder.Instance;

        var stopwatch = Stopwatch.StartNew();

        using ( var connection = new SqlConnection( _masterConnectionString ) )
        {
            await connection.OpenAsync();

            await DropSnapshotAsync( connection );

            var dataFiles = await GetDataFilesAsync( connection );

            // The snapshot needs a sparse file for each data file of the
            // source database, named by its logical name. The log file is
            // not part of a snapshot.
            var fileSpecs = dataFiles
                .Select( f => $"( NAME = [{f.LogicalName}], FILENAME = '{f.PhysicalName}.{SnapshotName}.ss' )" );

            await ExecuteAsync( connection, $@"
CREATE DATABASE [{SnapshotName}] ON
{string.Join( ",\n", fileSpecs )}
AS SNAPSHOT OF [{DatabaseName}];" );
        }

        _snapshotAttributes = AttributeCache.All();

        LogHelper.Log( $"Created database snapshot. [Elapsed={stopwatch.ElapsedMilliseconds}ms]" );
    }

    /// <inheritdoc/>
    async Task ISnapshotTestDatabaseContainer.RevertToSnapshotAsync()
    {
        EnsureStarted();

        var stopwatch = Stopwatch.StartNew();

        // Drop anything Rock queued up for later so it does not run against
        // the reverted database.
        Rock.Transactions.RockQueue.Clear();

        // Pooled connections still hold sessions in the Rock database,
        // which would block the revert, so close them first.
        ClearConnectionPools();

        await RestoreSnapshotWithRetryAsync();

        /*
            12/1/26 - CLAUDE

            Some Rock save hooks start work with Task.Run that nothing
            waits for, such as GroupMember writing History rows. If that
            work tries to connect while the database is in single user
            mode, its failed open puts the shared connection pool into its
            blocking period, and the next test's open fails with the same
            cached "Login failed" error. A new container avoided this only
            because its connection string, and so its pool, was different.

            Reason: Stale pool errors from the revert must not reach the next test.
        */
        ClearConnectionPools();

        // Do what a new container would: nothing cached from before the
        // revert can be trusted.
        Rock.Transactions.RockQueue.Clear();
        StartRockAppScope( _rockConnectionString );
        RestoreAttributeCache();

        TestSequenceLog.Add( "revert", null, null, stopwatch.ElapsedMilliseconds );
        LogHelper.Log( $"Reverted database to snapshot. [Elapsed={stopwatch.ElapsedMilliseconds}ms]" );
    }

    /// <inheritdoc/>
    Task ISnapshotTestDatabaseContainer.RecordBackgroundWorkAsync( string point, string lastTest )
    {
        if ( BackgroundWorkRecorder.Instance == null || _masterConnectionString == null )
        {
            return Task.CompletedTask;
        }

        return BackgroundWorkRecorder.Instance.RecordAsync( _masterConnectionString, point, lastTest );
    }

    /// <summary>
    /// Closes the idle pooled connections of both SQL client libraries. Rock
    /// uses System.Data.SqlClient on .NET Framework and Microsoft.Data.SqlClient
    /// on .NET, and each one has its own pools.
    /// </summary>
    internal static void ClearConnectionPools()
    {
        SqlConnection.ClearAllPools();
        Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
    }

    /// <summary>
    /// Puts the attributes back in the cache as they were when the snapshot
    /// was taken.
    /// </summary>
    private void RestoreAttributeCache()
    {
        /*
            12/26/26 - CLAUDE

            The first save after a revert makes Rock load every attribute, to
            find the ones that depend on the entity being saved. That took
            about a second for every isolated test. The reverted database has
            the same attributes as when the snapshot was taken, so the ones
            loaded then are still right.

            The same objects are used every time, so a test must not change
            a cached attribute directly. None did in a full run on 12/26/26.

            Reason: Reloading every attribute was most of the cost of a revert.
        */
        foreach ( var attribute in _snapshotAttributes )
        {
            RockCacheManager<AttributeCache>.Instance.AddOrUpdate( ItemCache<AttributeCache>.QualifiedKey( attribute.Id.ToString() ), attribute );
        }

        // The cache adds to this list when an attribute is created, so it
        // must be a new one each time.
        ItemCache<AttributeCache>.AddKeys( () => _snapshotAttributes.Select( a => a.Id.ToString() ).ToList() );
    }

    /// <summary>
    /// Reverts the database, trying again if background work got in the way.
    /// </summary>
    /// <returns>A task that indicates when the database has been reverted.</returns>
    private async Task RestoreSnapshotWithRetryAsync()
    {
        /*
            12/25/26 - CLAUDE

            Work left over from an earlier test can still connect between
            the KILL and the RESTORE, and take the one session that single
            user mode allows. It can also end by itself just before it is
            killed, which makes the KILL fail. Trying again starts by
            killing whatever got in. Giving up would leave the database in
            single user mode, and with one container for the whole run
            every later test would then fail.

            Reason: One unlucky connection must not break the rest of the run.
        */
        for ( var attempt = 1; ; attempt++ )
        {
            try
            {
                await RestoreSnapshotAsync();
                return;
            }
            catch ( SqlException ex ) when ( attempt < MaximumRevertAttempts )
            {
                TestSequenceLog.Add( "revert retry", null, ex.Message );
                LogHelper.LogWarning( $"Attempt {attempt} to revert the database failed. {ex.Message}" );
            }

            await Task.Delay( 100 );
        }
    }

    /// <summary>
    /// Disconnects everything from the database and reverts it.
    /// </summary>
    /// <returns>A task that indicates when the database has been reverted.</returns>
    private async Task RestoreSnapshotAsync()
    {
        using ( var connection = new SqlConnection( _masterConnectionString ) )
        {
            await connection.OpenAsync();

            // Let background work left over from the previous test finish
            // rather than killing it part way through.
            await WaitForRunningRequestsAsync( connection );

            /*
                12/1/26 - CLAUDE

                RESTORE ... FROM DATABASE_SNAPSHOT needs exclusive use of
                the database. Sessions still connected, such as a RockContext
                a background Task.Run has not disposed, are killed first:
                SINGLE_USER with ROLLBACK IMMEDIATE alone took a steady 3
                seconds to remove an idle session, against under 2 ms for
                KILL. SINGLE_USER then keeps anything from reconnecting
                until the revert is done. This connection is in master, so
                it does not count as the single user.

                Reason: The revert fails while anything else is connected, and KILL is faster.
            */
            await ExecuteAsync( connection, $@"
DECLARE @KillSql NVARCHAR(MAX) = N'';
SELECT @KillSql += N'KILL ' + CAST( [s].[session_id] AS NVARCHAR(10) ) + N';'
FROM [sys].[dm_exec_sessions] AS [s]
WHERE [s].[database_id] = DB_ID( '{DatabaseName}' ) AND [s].[session_id] <> @@SPID;
EXEC ( @KillSql );
ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE [{DatabaseName}] FROM DATABASE_SNAPSHOT = '{SnapshotName}';
ALTER DATABASE [{DatabaseName}] SET MULTI_USER;" );
        }
    }

    /// <summary>
    /// Waits up to 5 seconds for requests still running in the Rock
    /// database to finish. Background work left over from the previous
    /// test, such as the History rows GroupMember writes with Task.Run,
    /// then completes instead of being killed part way through. In
    /// FamilyRegistrationTests the longest wait was 155 ms.
    /// </summary>
    /// <param name="connection">An open connection to the master database.</param>
    /// <returns>A task that indicates when no request is running or the wait has timed out.</returns>
    private static async Task WaitForRunningRequestsAsync( SqlConnection connection )
    {
        var timeout = Stopwatch.StartNew();

        while ( timeout.ElapsedMilliseconds < MaximumRequestWaitMilliseconds )
        {
            using ( var command = connection.CreateCommand() )
            {
                command.CommandText = $@"
SELECT COUNT(*)
FROM [sys].[dm_exec_requests] AS [r]
WHERE [r].[database_id] = DB_ID( '{DatabaseName}' ) AND [r].[session_id] <> @@SPID;";

                var runningCount = ( int ) await command.ExecuteScalarAsync();

                if ( runningCount == 0 )
                {
                    return;
                }
            }

            await Task.Delay( 50 );
        }
    }

    /// <summary>
    /// Throws if there is no running container to take or revert a
    /// snapshot in.
    /// </summary>
    private void EnsureStarted()
    {
        if ( _masterConnectionString == null )
        {
            throw new InvalidOperationException( "The database container has not been started." );
        }
    }

    /// <summary>
    /// Drops the snapshot database if it exists.
    /// </summary>
    /// <param name="connection">An open connection to the master database.</param>
    /// <returns>A task that indicates when the operation has completed.</returns>
    private static Task DropSnapshotAsync( SqlConnection connection )
    {
        return ExecuteAsync( connection, $@"
IF DB_ID( '{SnapshotName}' ) IS NOT NULL
BEGIN
    DROP DATABASE [{SnapshotName}];
END" );
    }

    /// <summary>
    /// Gets the logical and physical names of the Rock database's data
    /// files, which a snapshot must name one for one.
    /// </summary>
    /// <param name="connection">An open connection to the master database.</param>
    /// <returns>The data files of the Rock database.</returns>
    private static async Task<List<(string LogicalName, string PhysicalName)>> GetDataFilesAsync( SqlConnection connection )
    {
        var files = new List<(string LogicalName, string PhysicalName)>();

        using ( var command = connection.CreateCommand() )
        {
            command.CommandText = $@"
SELECT [mf].[name], [mf].[physical_name]
FROM [sys].[master_files] AS [mf]
WHERE [mf].[database_id] = DB_ID( '{DatabaseName}' )
    AND [mf].[type] = 0;";

            using ( var reader = await command.ExecuteReaderAsync() )
            {
                while ( await reader.ReadAsync() )
                {
                    files.Add( (reader.GetString( 0 ), reader.GetString( 1 )) );
                }
            }
        }

        return files;
    }

    /// <summary>
    /// Executes a command on the connection with the snapshot timeout.
    /// </summary>
    /// <param name="connection">The open connection to execute on.</param>
    /// <param name="sql">The SQL to execute.</param>
    /// <returns>A task that indicates when the command has completed.</returns>
    private static async Task ExecuteAsync( SqlConnection connection, string sql )
    {
        using ( var command = connection.CreateCommand() )
        {
            command.CommandText = sql;
            command.CommandTimeout = SnapshotCommandTimeoutSeconds;

            await command.ExecuteNonQueryAsync();
        }
    }
}
