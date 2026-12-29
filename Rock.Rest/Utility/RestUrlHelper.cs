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
using Rock.Configuration;

namespace Rock.Rest.Utility;

/// <summary>
/// Helper methods for building the URLs that are returned by API endpoints.
/// </summary>
internal static class RestUrlHelper
{
    /// <summary>
    /// Gets the absolute URL of an API route on this site. This includes the
    /// virtual directory when Rock is not installed at the root of the host.
    /// </summary>
    /// <param name="rootUrlPath">The scheme, host and port of the request, such as "https://rock.example.com:8443".</param>
    /// <param name="routePath">The path of the route within Rock, such as "api/v2/models/locations/12".</param>
    /// <returns>The absolute URL of the route.</returns>
    public static string GetAbsoluteUrl( string rootUrlPath, string routePath )
    {
        var path = RockApp.Current.ResolveRockUrl( $"~/{routePath.TrimStart( '/' )}" );

        return $"{rootUrlPath?.TrimEnd( '/' )}{path}";
    }
}
