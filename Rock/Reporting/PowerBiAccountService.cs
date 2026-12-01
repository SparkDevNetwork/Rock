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

namespace Rock.Reporting
{
    /*
        11/25/26 - CLAUDE

        Power BI support was removed from Rock. This type is kept only as a
        stub so that compiled plugins which reference it still load. Its
        method throws if it is actually called.

        Reason: Keep plugins that reference the removed Power BI API loadable.
    */

    /// <summary>
    /// Service class for handling Power BI account operations. Power BI support
    /// has been removed from Rock and every member of this class throws a
    /// <see cref="NotSupportedException"/>.
    /// </summary>
    [Obsolete( PowerBiUtilities.RemovedMessage )]
    [RockObsolete( "21.0" )] // IMPORTANT: Refer to the engineering note above.
    public class PowerBiAccountService
    {
        /// <summary>
        /// Creates a new Power BI account.
        /// </summary>
        /// <param name="accountName">The account name.</param>
        /// <param name="accountDescription">The account description.</param>
        /// <param name="clientId">The client ID.</param>
        /// <param name="clientSecret">The client secret.</param>
        /// <param name="redirectUrl">The redirect URL.</param>
        /// <param name="currentUrl">The current URL.</param>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static void CreateAccount( string accountName, string accountDescription, string clientId, string clientSecret, string redirectUrl, string currentUrl )
        {
            throw new NotSupportedException( PowerBiUtilities.RemovedMessage );
        }
    }
}
