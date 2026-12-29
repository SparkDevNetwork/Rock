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

using Rock.Lava;

namespace Rock.Tests.Shared.TestFramework;

/// <summary>
/// Helper methods for rendering Lava in tests that use a mocked database.
/// </summary>
/// <remarks>
/// Rock sets up its Lava engine while the website starts, which never happens
/// in a unit test. Without an engine, Lava does not render.
/// </remarks>
public static class MockLavaHelper
{
    /// <summary>
    /// Sets up the same Lava engine that Rock uses, including its filters,
    /// tags, blocks and shortcodes. The previous engine is restored when the
    /// returned object is disposed.
    /// </summary>
    /// <remarks>
    /// Call this after <see cref="TestHelper.CreateScopedRockApp()"/>, because
    /// the engine reads its settings and shortcodes from the mocked database.
    /// The engine is shared by the whole process, so tests that use it must not
    /// run in parallel.
    /// </remarks>
    /// <returns>An object that restores the previous Lava engine when it is disposed.</returns>
    public static IDisposable CreateScopedLavaEngine()
    {
        var previousEngine = LavaService.GetCurrentEngine();

        LavaService.SetCurrentEngine( new LavaEngineFactory().CreateEngine( null ) );

        return new LavaEngineScope( previousEngine );
    }

    /// <summary>
    /// Restores the previous Lava engine when it is disposed.
    /// </summary>
    private sealed class LavaEngineScope : IDisposable
    {
        private readonly ILavaEngine _previousEngine;

        /// <summary>
        /// Initializes a new instance of the <see cref="LavaEngineScope"/> class.
        /// </summary>
        /// <param name="previousEngine">The engine to restore, or <c>null</c> if there was none.</param>
        public LavaEngineScope( ILavaEngine previousEngine )
        {
            _previousEngine = previousEngine;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if ( _previousEngine != null )
            {
                LavaService.SetCurrentEngine( _previousEngine );
            }
            else
            {
                // The overload that takes an engine does not accept null.
                LavaService.SetCurrentEngine( ( Type ) null );
            }
        }
    }
}
