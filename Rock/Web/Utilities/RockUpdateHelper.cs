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
using System.Data.Entity;
using System.Linq;

using Microsoft.Win32;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Web.Utilities
{
    /// <summary>
    /// Helper class for collecting enviromental information about Rock install that is saved during update
    /// </summary>
    public static class RockUpdateHelper
    {
        private const int dotNet472ReleaseNumber = 461808;

        /// <summary>
        /// Returns the environment data as json.
        /// </summary>
        /// <returns>a JSON formatted string</returns>
#if REVIEW_NETFRAMEWORK
        public static string GetEnvDataAsJson( System.Web.HttpRequest request, string rockUrl )
#else
        public static string GetEnvDataAsJson( string rockUrl )
#endif
        {
            var envData = new Dictionary<string, string>();
            envData.Add( "AppRoot", rockUrl );
            envData.Add( "Architecture", ( IntPtr.Size == 4 ) ? "32bit" : "64bit" );
            envData.Add( "AspNetVersion", RockApp.Current.HostingSettings.DotNetVersion );
#if REVIEW_NETFRAMEWORK
            envData.Add( "IisVersion", request.ServerVariables["SERVER_SOFTWARE"] );
#endif
            envData.Add( "ServerOs", Environment.OSVersion.ToString() );

            try
            {
                envData.Add( "SqlVersion", RockApp.Current.GetDatabaseConfiguration().VersionNumber );
            }
            catch { }

            return envData.ToJson();
        }

#if NETFRAMEWORK
        /// <summary>
        /// Suggested approach to check which version of the .Net framework is installed when using version 4.5 or later
        /// as per https://msdn.microsoft.com/en-us/library/hh925568(v=vs.110).aspx.
        /// </summary>
        /// <returns>a string containing the human readable version of the .Net framework</returns>
        [Obsolete( "This method will be removed in the future." )]
        [RockObsolete( "1.16.6" )]
        public static DotNetVersionCheckResult CheckDotNetVersionFromRegistry()
        {
            // Check if Release is >= 461808 (4.7.2)
            if ( GetDotNetReleaseNumber() >= dotNet472ReleaseNumber )
            {
                return DotNetVersionCheckResult.Pass;
            }
            else
            {
                return DotNetVersionCheckResult.Fail;
            }
        }

        /// <summary>
        /// Gets the dot net release number from the registry.
        /// </summary>
        /// <returns></returns>
        [Obsolete( "This method will be removed in the future." )]
        [RockObsolete( "1.16.6" )]
        public static int GetDotNetReleaseNumber()
        {
            return Configuration.HostingSettings.GetDotNetReleaseNumber();
        }

        /// <summary>
        /// Gets the friendly string of the dot net version.
        /// </summary>
        /// <returns></returns>
        [Obsolete( "Use RockApp.HostingSettings.DotNetVersion instead." )]
        [RockObsolete( "1.16.6" )]
        public static string GetDotNetVersion()
        {
            return RockApp.Current.HostingSettings.DotNetVersion;
        }

        /// <summary>
        /// Gets the dot net version.
        /// </summary>
        /// <param name="releaseNumber">The release number.</param>
        /// <returns></returns>
        [Obsolete( "This method will be removed in the future." )]
        [RockObsolete( "1.16.6" )]
        public static string GetDotNetVersion( int releaseNumber )
        {
            return Configuration.HostingSettings.GetDotNetVersion( releaseNumber );
        }
#endif
    }
}
