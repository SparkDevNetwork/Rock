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
using System.Threading.Tasks;

namespace Rock.Tests.Integration.TestFramework.Database;

/// <summary>
/// A test database container that can return its database to an earlier
/// state by reverting a SQL Server database snapshot, instead of being
/// disposed and replaced with a new container.
/// </summary>
/// <remarks>
/// See <see cref="DatabaseContainerSettings"/> for when this is used.
/// </remarks>
internal interface ISnapshotTestDatabaseContainer
{
    /// <summary>
    /// Takes a snapshot of the database as it is now, replacing any
    /// snapshot taken earlier. A later call to
    /// <see cref="RevertToSnapshotAsync"/> returns the database to this state.
    /// </summary>
    /// <returns>A task that indicates when the snapshot has been taken.</returns>
    Task CreateSnapshotAsync();

    /// <summary>
    /// Returns the database to the state it was in when
    /// <see cref="CreateSnapshotAsync"/> was last called.
    /// </summary>
    /// <returns>A task that indicates when the database has been reverted.</returns>
    Task RevertToSnapshotAsync();

    /// <summary>
    /// Records what is still using the database, if that has been turned
    /// on. See <see cref="BackgroundWorkRecorder"/>.
    /// </summary>
    /// <param name="point">Why the database is about to be reset, such as "revert".</param>
    /// <param name="lastTest">The test that finished last.</param>
    /// <returns>A task that indicates when recording has finished.</returns>
    Task RecordBackgroundWorkAsync( string point, string lastTest );
}
