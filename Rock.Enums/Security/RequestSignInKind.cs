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

namespace Rock.Enums.Security
{
    /// <summary>
    /// Identifies the credential that signed a request in.
    /// </summary>
    public enum RequestSignInKind
    {
        /// <summary>
        /// The request is anonymous, or the code that signed it in did not say
        /// how. Code that limits who may call it must refuse this value.
        /// </summary>
        Unknown = 0,

        /// <summary>
        /// The cookie of a person who signed in with a login of their own: on a
        /// login page, in a mobile or TV application, through the login API, or
        /// by a plugin that signs people in. It does not prove that the request
        /// came from a web page.
        /// </summary>
        PageLogin = 1,

        /// <summary>
        /// An access token that an outside application received from Rock's
        /// OAuth server.
        /// </summary>
        OAuth = 2,

        /// <summary>
        /// A Rock API key.
        /// </summary>
        ApiKey = 3,

        /// <summary>
        /// A JSON Web Token sent in the request header.
        /// </summary>
        JsonWebToken = 4,

        /// <summary>
        /// The browser cookie of an administrator who is impersonating the person.
        /// </summary>
        Impersonation = 5,

        /// <summary>
        /// The browser cookie created by a person token, such as a link in an email.
        /// </summary>
        PersonToken = 6
    }
}
