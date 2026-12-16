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
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Tests.Shared.TestFramework;

namespace Rock.Data.Migrations.Tests.Integration.TestFramework;

/// <summary>
/// Sets up the bare minimum of Rock that the migration tests need. Each
/// test builds its own databases, so unlike Rock.Tests.Integration there is
/// no shared test database to configure.
/// </summary>
[TestClass]
public sealed class MigrationTestInitializer
{
    /// <summary>
    /// The RockApp every test runs under, for the whole run.
    /// </summary>
    private static TestHelper.RockAppScope _rockAppScope;

    /// <summary>
    /// Runs before any tests in this assembly.
    /// </summary>
    /// <param name="context">The test context.</param>
    [AssemblyInitialize]
    public static void AssemblyInitialize( TestContext context )
    {
        /*
            12/2/26 - CLAUDE

            One RockApp with an unusable database, set once for the whole
            run. The tests call SqlMigrationRunner.Run directly instead of
            going through TestMigrationRunner, which swaps RockApp.Current
            around each run and clears the caches. Those swaps are
            process-wide, so tests running in parallel undid each other's.

            It is the unusable database, not ConfigureRockApp( null ),
            because the runner's tests need a RockContext to build and then
            fail when it opens. With no connection string, building one
            throws first, before the runner can catch it.

            Reason: Let the test classes run in parallel.
        */
        _rockAppScope = TestHelper.CreateScopedRockAppWithUnusableDatabase();
    }

    /// <summary>
    /// Runs after every test in this assembly.
    /// </summary>
    [AssemblyCleanup]
    public static void AssemblyCleanup()
    {
        _rockAppScope?.Dispose();
    }
}
