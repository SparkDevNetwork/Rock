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

namespace Rock.Reporting
{
    /*
        11/25/26 - CLAUDE

        Power BI support was removed from Rock. These types are kept only as
        stubs so that compiled plugins which reference them still load. If
        they were deleted, the runtime would throw a TypeLoadException or
        MissingMethodException when JIT compiling any plugin method that
        touches them, which could break unrelated features of that plugin.
        Every member throws if it is actually called.

        Reason: Keep plugins that reference the removed Power BI API loadable.
    */

    /// <summary>
    /// Power BI Utilities Class. Power BI support has been removed from Rock
    /// and every member of this class throws a <see cref="NotSupportedException"/>.
    /// </summary>
    [Obsolete( PowerBiUtilities.RemovedMessage )]
    [RockObsolete( "21.0" )] // IMPORTANT: Refer to the engineering note above.
    public static class PowerBiUtilities
    {
        /// <summary>
        /// The message used for obsolete markers and exceptions.
        /// </summary>
        internal const string RemovedMessage = "Power BI support has been removed from Rock.";

        /// <summary>
        /// Gets the authority URI.
        /// </summary>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static string AuthorityUri => throw new NotSupportedException( RemovedMessage );

        /// <summary>
        /// Gets the resource URI.
        /// </summary>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static string ResourceUri => throw new NotSupportedException( RemovedMessage );

        /// <summary>
        /// Gets the base URI.
        /// </summary>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static string BaseUri => throw new NotSupportedException( RemovedMessage );

        /// <summary>
        /// Authenticates the account.
        /// </summary>
        /// <param name="accountValueGuid">The account value unique identifier.</param>
        /// <param name="returnUrl">The return URL.</param>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static void AuthenticateAccount( Guid accountValueGuid, string returnUrl )
        {
            throw new NotSupportedException( RemovedMessage );
        }

        /// <summary>
        /// Creates the account.
        /// </summary>
        /// <param name="accountName">Name of the account.</param>
        /// <param name="accountDescription">The account description.</param>
        /// <param name="clientId">The client identifier.</param>
        /// <param name="clientSecret">The client secret.</param>
        /// <param name="redirectUrl">The redirect URL.</param>
        /// <param name="returnUrl">The return URL.</param>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static void CreateAccount( string accountName, string accountDescription, string clientId, string clientSecret, string redirectUrl, string returnUrl )
        {
            throw new NotSupportedException( RemovedMessage );
        }

        /// <summary>
        /// Gets the access token.
        /// </summary>
        /// <param name="accountValueGuid">The account value unique identifier.</param>
        /// <param name="message">The message.</param>
        /// <returns>Never returns.</returns>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static string GetAccessToken( Guid accountValueGuid, out string message )
        {
            throw new NotSupportedException( RemovedMessage );
        }

        /// <summary>
        /// Gets the access token.
        /// </summary>
        /// <param name="accountValueGuid">The account value unique identifier.</param>
        /// <returns>Never returns.</returns>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static string GetAccessToken( Guid accountValueGuid )
        {
            throw new NotSupportedException( RemovedMessage );
        }

        /// <summary>
        /// Gets the groups.
        /// </summary>
        /// <param name="accessToken">The access token.</param>
        /// <param name="message">The message.</param>
        /// <returns>Never returns.</returns>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static List<PBIGroup> GetGroups( string accessToken, out string message )
        {
            throw new NotSupportedException( RemovedMessage );
        }

        /// <summary>
        /// Gets the reports.
        /// </summary>
        /// <param name="accessToken">The access token.</param>
        /// <param name="groupId">The group identifier.</param>
        /// <param name="message">The message.</param>
        /// <returns>Never returns.</returns>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static List<PBIReport> GetReports( string accessToken, string groupId, out string message )
        {
            throw new NotSupportedException( RemovedMessage );
        }

        /// <summary>
        /// Gets the groups.
        /// </summary>
        /// <param name="accessToken">The access token.</param>
        /// <returns>Never returns.</returns>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static List<PBIGroup> GetGroups( string accessToken )
        {
            throw new NotSupportedException( RemovedMessage );
        }

        /// <summary>
        /// Gets the reports.
        /// </summary>
        /// <param name="accessToken">The access token.</param>
        /// <param name="groupId">The group identifier.</param>
        /// <returns>Never returns.</returns>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public static List<PBIReport> GetReports( string accessToken, string groupId )
        {
            throw new NotSupportedException( RemovedMessage );
        }
    }

    /// <summary>
    /// A list of Power BI reports. Power BI support has been removed from Rock.
    /// </summary>
    [Obsolete( PowerBiUtilities.RemovedMessage )]
    [RockObsolete( "21.0" )] // IMPORTANT: Refer to the engineering note above.
    public class PBIReports
    {
        /// <summary>
        /// Gets or sets the value.
        /// </summary>
        /// <value>
        /// The value.
        /// </value>
        public PBIReport[] value { get; set; }
    }

    /// <summary>
    /// A Power BI report. Power BI support has been removed from Rock.
    /// </summary>
    [Obsolete( PowerBiUtilities.RemovedMessage )]
    [RockObsolete( "21.0" )] // IMPORTANT: Refer to the engineering note above.
    public class PBIReport
    {
        /// <summary>
        /// Gets or sets the identifier.
        /// </summary>
        /// <value>
        /// The identifier.
        /// </value>
        public string id { get; set; }

        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        /// <value>
        /// The name.
        /// </value>
        public string name { get; set; }

        /// <summary>
        /// Gets or sets the web URL.
        /// </summary>
        /// <value>
        /// The web URL.
        /// </value>
        public string webUrl { get; set; }

        /// <summary>
        /// Gets or sets the embed URL.
        /// </summary>
        /// <value>
        /// The embed URL.
        /// </value>
        public string embedUrl { get; set; }

        /// <summary>
        /// Gets or sets the dataset identifier.
        /// </summary>
        /// <value>
        /// The dataset identifier.
        /// </value>
        public string datasetId { get; set; }
    }

    /// <summary>
    /// A list of Power BI groups. Power BI support has been removed from Rock.
    /// </summary>
    [Obsolete( PowerBiUtilities.RemovedMessage )]
    [RockObsolete( "21.0" )] // IMPORTANT: Refer to the engineering note above.
    public class PBIGroups
    {
        /// <summary>
        /// Gets or sets the value.
        /// </summary>
        /// <value>
        /// The value.
        /// </value>
        public PBIGroup[] value { get; set; }
    }

    /// <summary>
    /// A Power BI group. Power BI support has been removed from Rock.
    /// </summary>
    [Obsolete( PowerBiUtilities.RemovedMessage )]
    [RockObsolete( "21.0" )] // IMPORTANT: Refer to the engineering note above.
    public class PBIGroup
    {
        /// <summary>
        /// Gets or sets the identifier.
        /// </summary>
        /// <value>
        /// The identifier.
        /// </value>
        public string Id { get; set; }

        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        /// <value>
        /// The name.
        /// </value>
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this instance is read only.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is read only; otherwise, <c>false</c>.
        /// </value>
        public bool IsReadOnly { get; set; }
    }
}
