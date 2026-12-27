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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Newtonsoft.Json;

namespace Rock.Tests.Integration.TestFramework.Database;

/// <summary>
/// Records what is still using the Rock database after a test has finished.
/// This is turned on by setting the CONTAINER_BACKGROUND_WORK_LOG
/// environment variable to the path of a file. One JSON object is appended to
/// the file for every point checked, even when nothing was found.
/// </summary>
internal sealed class BackgroundWorkRecorder : EventListener
{
    /// <summary>
    /// How long to watch the database. Work that is between two commands, or
    /// that has not opened its connection yet, is only seen by watching.
    /// </summary>
    private const int WatchMilliseconds = 500;

    /// <summary>
    /// The recorder, or <c>null</c> if recording is not turned on.
    /// </summary>
    public static BackgroundWorkRecorder Instance { get; } = Create();

    /// <summary>
    /// The file the results are appended to.
    /// </summary>
    private readonly string _logPath;

    /// <summary>
    /// The commands that are executing right now, by the object id that
    /// SqlClient gives each command.
    /// </summary>
    private readonly ConcurrentDictionary<int, StartedCommand> _runningCommands = new ConcurrentDictionary<int, StartedCommand>();

    /// <summary>
    /// The commands that started since watching began, or <c>null</c> if the
    /// database is not being watched.
    /// </summary>
    private volatile ConcurrentQueue<StartedCommand> _watchedCommands;

    /// <summary>
    /// Creates a new instance of <see cref="BackgroundWorkRecorder"/>.
    /// </summary>
    /// <param name="logPath">The file the results are appended to.</param>
    private BackgroundWorkRecorder( string logPath )
    {
        _logPath = logPath;
    }

    /// <summary>
    /// Creates the recorder if the environment variable is set.
    /// </summary>
    /// <returns>The recorder or <c>null</c>.</returns>
    private static BackgroundWorkRecorder Create()
    {
        var logPath = Environment.GetEnvironmentVariable( "CONTAINER_BACKGROUND_WORK_LOG" );

        return string.IsNullOrWhiteSpace( logPath ) ? null : new BackgroundWorkRecorder( logPath );
    }

    /// <inheritdoc/>
    protected override void OnEventSourceCreated( EventSource eventSource )
    {
        // This is the event source of System.Data.SqlClient.
        if ( eventSource.Name == "Microsoft-AdoNet-SystemData" )
        {
            EnableEvents( eventSource, EventLevel.Informational, ( EventKeywords ) 1 );
        }
    }

    /// <inheritdoc/>
    protected override void OnEventWritten( EventWrittenEventArgs eventData )
    {
        const int beginExecuteEventId = 1;
        const int endExecuteEventId = 2;

        if ( eventData.EventId == endExecuteEventId )
        {
            _runningCommands.TryRemove( ( int ) eventData.Payload[0], out _ );
        }
        else if ( eventData.EventId == beginExecuteEventId && ( string ) eventData.Payload[2] == "Rock" )
        {
            // The event is raised on the thread that executes the command, so
            // this is the call stack of the code that started it.
            var command = new StartedCommand
            {
                StartedAt = DateTime.UtcNow,
                Stack = new StackTrace( false )
            };

            _runningCommands[( int ) eventData.Payload[0]] = command;
            _watchedCommands?.Enqueue( command );
        }
    }

    /// <summary>
    /// Watches the database for work left over from earlier tests and appends
    /// what was found to the log file.
    /// </summary>
    /// <param name="masterConnectionString">The connection string to the master database.</param>
    /// <param name="point">Why the database is about to be reset, such as "revert".</param>
    /// <param name="lastTest">The test that finished last.</param>
    /// <returns>A task that indicates when watching has finished.</returns>
    public async Task RecordAsync( string masterConnectionString, string point, string lastTest )
    {
        var startedAt = DateTime.UtcNow;
        var watchedCommands = new ConcurrentQueue<StartedCommand>();
        var sessions = new Dictionary<string, SeenSession>();

        _watchedCommands = watchedCommands;

        var commands = _runningCommands.Values.ToList();

        // Close the idle pooled connections, so the sessions that stay are
        // the ones something is still using.
        TestDatabaseContainer.ClearConnectionPools();

        using ( var connection = new SqlConnection( masterConnectionString ) )
        {
            await connection.OpenAsync();

            var stopwatch = Stopwatch.StartNew();

            while ( stopwatch.ElapsedMilliseconds < WatchMilliseconds )
            {
                await SampleSessionsAsync( connection, stopwatch.ElapsedMilliseconds, sessions );
                await Task.Delay( 20 );
            }
        }

        _watchedCommands = null;
        commands.AddRange( watchedCommands );

        var result = new
        {
            Point = point,
            LastTest = lastTest,
            Sessions = sessions.Values,
            Commands = commands
                .Distinct()
                .Select( c => new
                {
                    OffsetMs = ( int ) ( c.StartedAt - startedAt ).TotalMilliseconds,
                    Stack = GetRockFrames( c.Stack )
                } )
        };

        File.AppendAllText( _logPath, JsonConvert.SerializeObject( result ) + Environment.NewLine );
    }

    /// <summary>
    /// Adds the sessions that are connected to the Rock database right now.
    /// </summary>
    /// <param name="connection">An open connection to the master database.</param>
    /// <param name="elapsed">The milliseconds since watching began.</param>
    /// <param name="sessions">The sessions seen so far, which will be updated.</param>
    /// <returns>A task that indicates when the sample has been taken.</returns>
    private static async Task SampleSessionsAsync( SqlConnection connection, long elapsed, Dictionary<string, SeenSession> sessions )
    {
        using ( var command = connection.CreateCommand() )
        {
            command.CommandText = @"
SELECT [s].[session_id]
    , CONVERT( VARCHAR(30), [s].[login_time], 126 )
    , CASE WHEN [r].[session_id] IS NULL THEN 0 ELSE 1 END
    , [s].[open_transaction_count]
    , DATEDIFF( MILLISECOND, [s].[last_request_start_time], GETDATE() )
    , LEFT( COALESCE( [t].[text], [b].[event_info] ), 600 )
FROM [sys].[dm_exec_sessions] AS [s]
LEFT JOIN [sys].[dm_exec_requests] AS [r] ON [r].[session_id] = [s].[session_id]
LEFT JOIN [sys].[dm_exec_connections] AS [c] ON [c].[session_id] = [s].[session_id] AND [c].[parent_connection_id] IS NULL
OUTER APPLY [sys].[dm_exec_sql_text]( COALESCE( [r].[sql_handle], [c].[most_recent_sql_handle] ) ) AS [t]
OUTER APPLY [sys].[dm_exec_input_buffer]( [s].[session_id], NULL ) AS [b]
WHERE [s].[database_id] = DB_ID( 'Rock' ) AND [s].[is_user_process] = 1 AND [s].[session_id] <> @@SPID;";

            using ( var reader = await command.ExecuteReaderAsync() )
            {
                while ( await reader.ReadAsync() )
                {
                    var sql = reader.IsDBNull( 5 ) ? null : reader.GetString( 5 );
                    var key = $"{reader.GetValue( 0 )}|{reader.GetValue( 1 )}|{sql}";

                    if ( !sessions.TryGetValue( key, out var session ) )
                    {
                        session = new SeenSession
                        {
                            FirstSeenMs = elapsed,
                            RequestAgeMs = Convert.ToInt32( reader.GetValue( 4 ) ),
                            Sql = sql
                        };

                        sessions.Add( key, session );
                    }

                    session.LastSeenMs = elapsed;
                    session.WasRunning |= Convert.ToInt32( reader.GetValue( 2 ) ) == 1;
                    session.HadTransaction |= Convert.ToInt32( reader.GetValue( 3 ) ) > 0;
                }
            }
        }
    }

    /// <summary>
    /// Gets the methods in a call stack that belong to Rock.
    /// </summary>
    /// <param name="stack">The call stack.</param>
    /// <returns>The names of the methods, starting with the innermost.</returns>
    private static List<string> GetRockFrames( StackTrace stack )
    {
        return stack.GetFrames()
            .Select( f => f.GetMethod() )
            .Where( m => m?.DeclaringType?.FullName?.StartsWith( "Rock" ) == true && m.DeclaringType != typeof( BackgroundWorkRecorder ) )
            .Select( m => $"{m.DeclaringType.FullName}.{m.Name}" )
            .ToList();
    }

    /// <summary>
    /// A command that was started against the Rock database.
    /// </summary>
    private class StartedCommand
    {
        /// <summary>
        /// When the command started.
        /// </summary>
        public DateTime StartedAt { get; set; }

        /// <summary>
        /// The call stack of the code that started the command.
        /// </summary>
        public StackTrace Stack { get; set; }
    }

    /// <summary>
    /// A session that was connected to the Rock database while watching.
    /// </summary>
    private class SeenSession
    {
        /// <summary>
        /// The milliseconds from the start of watching to the first sample
        /// that had this session and statement.
        /// </summary>
        public long FirstSeenMs { get; set; }

        /// <summary>
        /// The milliseconds from the start of watching to the last sample
        /// that had this session and statement.
        /// </summary>
        public long LastSeenMs { get; set; }

        /// <summary>
        /// How long before the first sample the session's last request started.
        /// </summary>
        public int RequestAgeMs { get; set; }

        /// <summary>
        /// <c>true</c> if a request was running in any sample.
        /// </summary>
        public bool WasRunning { get; set; }

        /// <summary>
        /// <c>true</c> if a transaction was open in any sample.
        /// </summary>
        public bool HadTransaction { get; set; }

        /// <summary>
        /// The start of the last statement the session executed.
        /// </summary>
        public string Sql { get; set; }
    }
}
