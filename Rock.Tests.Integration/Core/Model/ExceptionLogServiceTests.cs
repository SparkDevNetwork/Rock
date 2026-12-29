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
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.Integration.Core.Model;

/// <summary>
/// Tests that <see cref="ExceptionLogService"/> writes exceptions to the
/// database. Every other integration test captures logged exceptions instead.
/// </summary>
[TestClass]
[IsolatedTestDatabase]
[TestCategory( "Core.ExceptionLog" )]
public class ExceptionLogServiceTests : DatabaseTestsBase
{
    [TestMethod]
    public async Task LogException_WithAggregateException_WritesARowForEveryException()
    {
        var message = $"{Guid.NewGuid()} Exception Log Service";
        var exception = new AggregateException( $"{message} parent", new Exception( $"{message} 1" ), new Exception( $"{message} 2" ) );

        var connectionString = RockApp.Current.InitializationSettings.ConnectionString;

        // Without the sink, exceptions are written to the database.
        using ( TestHelper.CreateScopedDatabaseRockApp( connectionString, sc => sc.RemoveAll<IExceptionLogSink>() ) )
        {
            ExceptionLogService.LogException( exception );

            var exceptionLogs = await WaitForExceptionLogsAsync( message, 3 );
            var parent = exceptionLogs.Single( e => e.ExceptionType == typeof( AggregateException ).FullName );
            var children = exceptionLogs.Where( e => e.ParentId == parent.Id ).ToList();

            Assert.HasCount( 3, exceptionLogs );
            Assert.IsTrue( parent.HasInnerException );
            CollectionAssert.AreEquivalent(
                new[] { $"{message} 1", $"{message} 2" },
                children.Select( e => e.Description ).ToList() );
        }
    }

    /// <summary>
    /// Waits for the background thread to write the exceptions.
    /// </summary>
    /// <param name="message">The text in the description of the exceptions.</param>
    /// <param name="expectedCount">The number of rows to wait for.</param>
    /// <returns>The rows found, which are fewer than expected if waiting took more than 10 seconds.</returns>
    private static async Task<List<ExceptionLog>> WaitForExceptionLogsAsync( string message, int expectedCount )
    {
        var stopwatch = Stopwatch.StartNew();

        while ( true )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var exceptionLogs = new ExceptionLogService( rockContext )
                    .Queryable()
                    .Where( e => e.Description.Contains( message ) )
                    .ToList();

                if ( exceptionLogs.Count >= expectedCount || stopwatch.Elapsed.TotalSeconds > 10 )
                {
                    return exceptionLogs;
                }
            }

            await Task.Delay( 20 );
        }
    }
}
