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

namespace Rock.Enums.Net
{
    /// <summary>
    /// Identifies what kind of operation a <c>RockRequestContext</c>
    /// describes. A context is not always an HTTP request; code that needs
    /// the request itself (cookies, headers, the response) should check
    /// the kind instead of assuming a context means a web request.
    /// </summary>
    public enum RequestContextKind
    {
        /// <summary>
        /// The kind was not specified, such as an empty context created
        /// for a test.
        /// </summary>
        Unknown = 0,

        /// <summary>
        /// An HTTP request with a request and response available.
        /// </summary>
        WebRequest = 1,

        /// <summary>
        /// A RealTime connection. The request information comes from the
        /// connection's initial request and there is no response to write to.
        /// </summary>
        RealTime = 2,

        /// <summary>
        /// Background work started on behalf of another context. Carries
        /// the identity and session identifiers of the context it was copied
        /// from, but no request data and no response.
        /// </summary>
        Background = 3
    }
}
