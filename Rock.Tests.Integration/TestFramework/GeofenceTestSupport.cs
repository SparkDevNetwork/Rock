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
#if NETFRAMEWORK
using System.Runtime.InteropServices;
#endif

namespace Rock.Tests.Integration.TestFramework;

/// <summary>
/// Helps tests that use fences skip themselves where fences are not supported.
/// </summary>
internal static class GeofenceTestSupport
{
    /// <summary>
    /// The reason to show when a test is skipped.
    /// </summary>
    public const string SkipDetails = "Requires the SQL Server spatial native library, which does not support ARM.";

    /// <summary>
    /// Gets a value indicating whether fences work in the current process. On
    /// .NET Framework a fence needs a native library that does not exist for
    /// ARM. Points work without it, and .NET does not use it.
    /// </summary>
#if NETFRAMEWORK
    public static bool IsSupported =>
        RuntimeInformation.ProcessArchitecture != Architecture.Arm
        && RuntimeInformation.ProcessArchitecture != Architecture.Arm64;
#else
    public static bool IsSupported => true;
#endif
}
