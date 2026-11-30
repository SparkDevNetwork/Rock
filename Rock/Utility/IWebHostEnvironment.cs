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
namespace Microsoft.AspNetCore.Hosting
{
    /// <summary>
    /// Provides information about the web hosting environment an application
    /// is running in.
    /// </summary>
    public interface IWebHostEnvironment
    {
        /// <summary>
        /// Gets or sets the absolute path to the directory that contains the
        /// web-servable application content files.
        /// </summary>
        /// <value>The web root path.</value>
        string WebRootPath { get; set; }
    }
}

namespace Rock.Utility
{
    /// <summary>
    /// Temporary implementation of IWebHostEnvironment until we move to
    /// ASP.NET core.
    /// </summary>
    class WebHostEnvironment : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        /// <inheritdoc/>
        public string WebRootPath { get; set; }
    }
}
#endif
