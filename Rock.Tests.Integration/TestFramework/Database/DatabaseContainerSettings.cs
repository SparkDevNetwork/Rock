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

namespace Rock.Tests.Integration.TestFramework.Database;

/// <summary>
/// The environment variables that control how tests get a clean database.
/// </summary>
internal static class DatabaseContainerSettings
{
    /// <summary>
    /// <c>true</c> if one container is used for the whole run. A snapshot is
    /// taken when it starts, and the database is reverted to it everywhere a new
    /// container would have been started. This is the default. Set
    /// CONTAINER_SINGLE to false to start new containers instead.
    /// </summary>
    public static bool IsSingleContainerEnabled { get; } = GetBoolean( "CONTAINER_SINGLE", true );

    /// <summary>
    /// <c>true</c> if the database files are moved into RAM when a container
    /// starts. The default is to do this only for the single container. Set
    /// CONTAINER_TMPFS to override it.
    /// </summary>
    public static bool IsTmpfsEnabled { get; } = GetBoolean( "CONTAINER_TMPFS", IsSingleContainerEnabled );

    /// <summary>
    /// <c>true</c> if each class gets a new container but isolated tests revert
    /// a snapshot of it. Set CONTAINER_SNAPSHOT_RESET to true to turn it on. It
    /// has no effect while <see cref="IsSingleContainerEnabled"/> is <c>true</c>.
    /// </summary>
    public static bool IsSnapshotResetEnabled { get; } = GetBoolean( "CONTAINER_SNAPSHOT_RESET", false );

    /// <summary>
    /// Reads a boolean environment variable.
    /// </summary>
    /// <param name="name">The name of the environment variable.</param>
    /// <param name="defaultValue">The value to use if the variable is missing or not a boolean.</param>
    /// <returns>The value of the setting.</returns>
    private static bool GetBoolean( string name, bool defaultValue )
    {
        return Environment.GetEnvironmentVariable( name ).AsBooleanOrNull() ?? defaultValue;
    }
}
