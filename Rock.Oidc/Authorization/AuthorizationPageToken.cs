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
using System.Linq;
using System.Security.Cryptography;

using AspNet.Security.OpenIdConnect.Primitives;

using Rock.Attribute;
using Rock.Model;
using Rock.Security;

namespace Rock.Oidc.Authorization
{
    /// <summary>
    /// Proves that a person's choice on the Authorize page was made on a page
    /// Rock showed to that person for that request. The token goes in the
    /// address of the Accept and Decline links and its proof in a cookie of
    /// its own, which is removed when the choice is made. So an address that
    /// was used before, or changed since, shows the page again.
    /// </summary>
    /// <remarks>
    /// This is <c>public</c> only because the Authorize block in RockWeb uses it.
    /// </remarks>
    [RockInternal( "21.0", true )]
    public sealed class AuthorizationPageToken
    {
        /// <summary>
        /// The start of the name of every cookie that holds a proof.
        /// </summary>
        private const string CookiePrefix = ".ROCK-OidcAuthorizePage-";

        /// <summary>
        /// The most pages that can wait for a choice in one browser. An
        /// application could otherwise fill the browser with cookies.
        /// </summary>
        private const int MaxPendingPages = 10;

        /// <summary>
        /// How long a page can wait for a choice.
        /// </summary>
        private static readonly TimeSpan Lifetime = TimeSpan.FromHours( 1 );

        /// <summary>
        /// The parameters the page adds to the address of the request.
        /// </summary>
        private static readonly string[] ChoiceParameters = new[] { "action", "token" };

        /// <summary>
        /// Gets the value for the address of the Accept and Decline links.
        /// </summary>
        public string Token { get; }

        /// <summary>
        /// Gets the name of the cookie that holds the proof.
        /// </summary>
        public string CookieName => GetCookieName( Token );

        /// <summary>
        /// Gets the value of the cookie that holds the proof.
        /// </summary>
        public string CookieValue { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="AuthorizationPageToken"/>
        /// class for a page that is about to be shown.
        /// </summary>
        /// <param name="request">The authorization request the page describes.</param>
        /// <param name="userLogin">The login of the person the page is shown to.</param>
        public AuthorizationPageToken( OpenIdConnectRequest request, UserLogin userLogin )
        {
            var bytes = new byte[32];

            using ( var generator = RandomNumberGenerator.Create() )
            {
                generator.GetBytes( bytes );
            }

            Token = string.Concat( bytes.Select( b => b.ToString( "x2" ) ) );
            CookieValue = Encryption.EncryptString( new Proof
            {
                Token = Token,
                UserLoginId = userLogin.Id,
                RequestHash = GetRequestHash( request ),
                ExpiresDateTime = DateTime.UtcNow.Add( Lifetime )
            }.ToJson() );
        }

        /// <summary>
        /// Gets the name of the cookie that holds the proof of a token.
        /// </summary>
        /// <param name="token">The token from the address.</param>
        /// <returns>The name of the cookie.</returns>
        public static string GetCookieName( string token )
        {
            return CookiePrefix + ( token ?? string.Empty ).Sha256Hash().Substring( 0, 32 );
        }

        /// <summary>
        /// Determines whether a choice was made by this person on the page of
        /// this exact request.
        /// </summary>
        /// <param name="token">The token from the address.</param>
        /// <param name="cookieValue">The value of the cookie named by <see cref="GetCookieName"/>.</param>
        /// <param name="request">The authorization request the choice would answer.</param>
        /// <param name="userLogin">The login of the person making the request.</param>
        /// <returns><c>true</c> if the choice counts; otherwise <c>false</c>.</returns>
        public static bool IsValid( string token, string cookieValue, OpenIdConnectRequest request, UserLogin userLogin )
        {
            if ( token.IsNullOrWhiteSpace() || cookieValue.IsNullOrWhiteSpace() || request == null || userLogin == null )
            {
                return false;
            }

            var proof = Encryption.DecryptString( cookieValue )?.FromJsonOrNull<Proof>();

            return proof != null
                && proof.Token == token
                && proof.UserLoginId == userLogin.Id
                && proof.ExpiresDateTime > DateTime.UtcNow
                && proof.RequestHash == GetRequestHash( request );
        }

        /// <summary>
        /// Gets the cookies to remove before another page is shown.
        /// </summary>
        /// <param name="cookieNames">The names of the browser's cookies.</param>
        /// <returns>The names of every proof if too many pages wait for a choice; otherwise an empty list.</returns>
        public static List<string> GetExcessCookieNames( IEnumerable<string> cookieNames )
        {
            var pending = cookieNames.Where( n => n?.StartsWith( CookiePrefix, StringComparison.Ordinal ) == true ).Distinct().ToList();

            return pending.Count >= MaxPendingPages ? pending : new List<string>();
        }

        /// <summary>
        /// Gets the address that makes a choice on a request. An earlier choice
        /// that is still in the address is replaced.
        /// </summary>
        /// <param name="rawUrl">The address of the page, as the browser sent it.</param>
        /// <param name="action">The choice.</param>
        /// <returns>The address for the link.</returns>
        public string GetChoiceUrl( string rawUrl, string action )
        {
            var parts = rawUrl.Split( new[] { '?' }, 2 );
            var parameters = ( parts.Length > 1 ? parts[1] : string.Empty )
                .Split( new[] { '&' }, StringSplitOptions.RemoveEmptyEntries )
                .Where( p => !IsChoiceParameter( Uri.UnescapeDataString( p.Split( '=' )[0] ) ) )
                .Append( $"action={action}" )
                .Append( $"token={Token}" );

            return $"{parts[0]}?{string.Join( "&", parameters )}";
        }

        /// <summary>
        /// Gets a hash of everything the application asked for: who it is, what
        /// it wants, where the answer goes, and the code challenge that says
        /// which attempt it is.
        /// </summary>
        /// <param name="request">The authorization request.</param>
        /// <returns>The hash.</returns>
        private static string GetRequestHash( OpenIdConnectRequest request )
        {
            // Written as JSON, so no value can pass for a separator.
            return request.GetParameters()
                .Where( p => !IsChoiceParameter( p.Key ) )
                .OrderBy( p => p.Key, StringComparer.Ordinal )
                .Select( p => new KeyValuePair<string, string[]>( p.Key, ( string[] ) p.Value ) )
                .ToList()
                .ToJson()
                .Sha256Hash();
        }

        private static bool IsChoiceParameter( string name )
        {
            return ChoiceParameters.Contains( name, StringComparer.OrdinalIgnoreCase );
        }

        /// <summary>
        /// What the cookie holds, encrypted.
        /// </summary>
        private class Proof
        {
            public string Token { get; set; }

            public int UserLoginId { get; set; }

            public string RequestHash { get; set; }

            public DateTime ExpiresDateTime { get; set; }
        }
    }
}
