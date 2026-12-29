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
using System.IO;

using Newtonsoft.Json;

namespace Rock.Tests.Integration.TestFramework.Database;

/// <summary>
/// Records the order in which database tests and database resets happened, so
/// a failure can be traced back to the tests that ran before it. This is
/// turned on by setting the CONTAINER_TEST_SEQUENCE_LOG
/// environment variable to the path of a file. One JSON object is appended to
/// the file for every event.
/// </summary>
internal static class TestSequenceLog
{
    /// <summary>
    /// The file the events are appended to, or <c>null</c> if logging is not
    /// turned on.
    /// </summary>
    private static readonly string _logPath = Environment.GetEnvironmentVariable( "CONTAINER_TEST_SEQUENCE_LOG" );

    /// <summary>
    /// Appends an event to the log.
    /// </summary>
    /// <param name="eventName">What happened, such as "test start".</param>
    /// <param name="name">The test or class it happened to.</param>
    /// <param name="detail">Anything else worth knowing, such as the outcome of the test.</param>
    /// <param name="elapsedMilliseconds">How long it took, if known.</param>
    public static void Add( string eventName, string name, string detail = null, long? elapsedMilliseconds = null )
    {
        if ( string.IsNullOrWhiteSpace( _logPath ) )
        {
            return;
        }

        var entry = new
        {
            At = DateTime.UtcNow.ToString( "o" ),
            Event = eventName,
            Name = name,
            Detail = detail,
            ElapsedMs = elapsedMilliseconds
        };

        File.AppendAllText( _logPath, JsonConvert.SerializeObject( entry ) + Environment.NewLine );
    }
}
