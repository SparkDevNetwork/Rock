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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Utility.CaptchaApi;

namespace Rock.Tests.Utility.CaptchaApi
{
    [TestClass]
    public class CaptchaVerifyResultTests
    {
        private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours( 4 );

        /// <summary>
        /// The expiry sent to the browser must be the token lifetime from now, when the organization time zone is far
        /// behind the server's.
        /// </summary>
        [TestMethod]
        public void Expires_OrganizationBehindServer_IsTokenLifetimeFromNow()
        {
            AssertExpiresIsTokenLifetimeFromNow( TimeZoneInfo.FindSystemTimeZoneById( "Dateline Standard Time" ) );
        }

        /// <summary>
        /// The expiry sent to the browser must be the token lifetime from now, when the organization and server share
        /// a time zone.
        /// </summary>
        [TestMethod]
        public void Expires_OrganizationSameAsServer_IsTokenLifetimeFromNow()
        {
            AssertExpiresIsTokenLifetimeFromNow( TimeZoneInfo.Local );
        }

        /// <summary>
        /// The expiry sent to the browser must be the token lifetime from now, when the organization time zone is far
        /// ahead of the server's.
        /// </summary>
        [TestMethod]
        public void Expires_OrganizationAheadOfServer_IsTokenLifetimeFromNow()
        {
            AssertExpiresIsTokenLifetimeFromNow( TimeZoneInfo.FindSystemTimeZoneById( "Line Islands Standard Time" ) );
        }

        /// <summary>
        /// Issues a token at the organization's current time and checks that its expiry, as Unix time, is the token
        /// lifetime from the real current time.
        /// </summary>
        /// <param name="organizationTimeZone">The organization time zone to use while issuing the token.</param>
        private static void AssertExpiresIsTokenLifetimeFromNow( TimeZoneInfo organizationTimeZone )
        {
            var originalTimeZone = RockDateTime.OrgTimeZoneInfo;

            try
            {
                RockDateTime.Initialize( organizationTimeZone );

                var expectedExpires = DateTimeOffset.UtcNow.Add( TokenLifetime ).ToUnixTimeMilliseconds();
                var result = CaptchaVerifyResult.Pass( "token", RockDateTime.Now, TokenLifetime );

                var difference = Math.Abs( result.Expires.Value - expectedExpires );

                Assert.IsTrue( difference < TimeSpan.FromMinutes( 1 ).TotalMilliseconds,
                    $"Expires was off by {TimeSpan.FromMilliseconds( difference )} with the organization in {organizationTimeZone.Id}." );
            }
            finally
            {
                RockDateTime.Initialize( originalTimeZone );
            }
        }
    }
}
