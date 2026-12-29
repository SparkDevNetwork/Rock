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
using System.Security.Cryptography;
using System.Web;

namespace Rock.Security.Authentication.ExternalRedirectAuthentication
{
    /// <summary>
    /// Ties an external sign-in callback to the browser that started the sign-in.
    /// </summary>
    /// <remarks>
    /// Each provider gets its own encrypted, HttpOnly cookie that lives for ten minutes and can be validated once.
    /// The cookie is encrypted with the data encryption key, so every web farm node can read it.
    /// </remarks>
    internal static class ExternalRedirectStateCookie
    {
        #region Fields

        /// <summary>
        /// The prefix of the cookie name; the provider key is appended to it.
        /// </summary>
        private const string CookieNamePrefix = "rock-extauth-";

        /// <summary>
        /// The purpose the cookie value is encrypted for, so it can't be swapped with text encrypted for anything else.
        /// </summary>
        private const string CookieEncryptionPurpose = "Rock.Security.Authentication.ExternalRedirectStateCookie";

        /// <summary>
        /// How long a browser has to return from the external provider.
        /// </summary>
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes( 10 );

        #endregion Fields

        #region Methods

        /// <summary>
        /// Starts an external sign-in by writing the state cookie for the provider to the response.
        /// </summary>
        /// <param name="providerKey">The key that identifies the provider, such as <c>Google</c>.</param>
        /// <param name="returnUrl">The URL to send the person to after they sign in.</param>
        /// <param name="state">The state value the provider will send back, or <c>null</c> to create a random one.</param>
        /// <param name="secret">An optional value the provider needs again when the callback arrives.</param>
        /// <returns>The state value to send to the provider.</returns>
        public static string Start( string providerKey, string returnUrl, string state = null, string secret = null )
        {
#if REVIEW_NET
            throw new NotImplementedException();
#else
            if ( state == null )
            {
                state = CreateRandomState();
            }

            var cookieValue = new StateCookieValue
            {
                State = state,
                ReturnUrl = returnUrl,
                Secret = secret,
                ExpiresDateTime = RockDateTime.SystemDateTime.Add( Lifetime )
            };

            var cookie = CreateCookie( providerKey, Encryption.EncryptStringForPurpose( cookieValue.ToJson(), CookieEncryptionPurpose ) );
            cookie.Expires = cookieValue.ExpiresDateTime;

            HttpContext.Current.Response.Cookies.Set( cookie );

            return state;
#endif
        }

        /// <summary>
        /// Determines whether the state returned by the provider matches the sign-in this browser started.
        /// </summary>
        /// <param name="providerKey">The key that identifies the provider, such as <c>Google</c>.</param>
        /// <param name="returnedState">The state value the provider sent back.</param>
        /// <param name="returnUrl">The URL to send the person to after they sign in, or <c>null</c> when the state does not match.</param>
        /// <param name="secret">The value passed to <see cref="Start"/>, or <c>null</c> when the state does not match.</param>
        /// <returns><c>true</c> if this browser started the sign-in that the provider is returning from; otherwise <c>false</c>.</returns>
        /// <remarks>The provider's cookie is removed whenever it is present, so a state can be validated only once.</remarks>
        public static bool TryValidate( string providerKey, string returnedState, out string returnUrl, out string secret )
        {
#if REVIEW_NET
            throw new NotImplementedException();
#else
            returnUrl = null;
            secret = null;

            var requestCookie = HttpContext.Current?.Request.Cookies[CookieNamePrefix + providerKey];

            if ( requestCookie == null )
            {
                return false;
            }

            DeleteCookie( providerKey );

            var cookieValue = Encryption.DecryptStringForPurpose( requestCookie.Value, CookieEncryptionPurpose )?.FromJsonOrNull<StateCookieValue>();
            // The cookie's own expiry is only a hint to the browser, so the server checks the encrypted one too.
            var isStartedByThisBrowser = cookieValue != null
                && cookieValue.ExpiresDateTime > RockDateTime.SystemDateTime
                && returnedState.IsNotNullOrWhiteSpace()
                && FixedTimeEquals( cookieValue.State, returnedState );

            if ( !isStartedByThisBrowser )
            {
                return false;
            }

            returnUrl = cookieValue.ReturnUrl;
            secret = cookieValue.Secret;

            return true;
#endif
        }

        /// <summary>
        /// Creates a random state value that is safe to use in a URL.
        /// </summary>
        /// <returns>The base64url encoded state value.</returns>
        private static string CreateRandomState()
        {
            var bytes = new byte[32];

            using ( var randomNumberGenerator = RandomNumberGenerator.Create() )
            {
                randomNumberGenerator.GetBytes( bytes );
            }

            return Convert.ToBase64String( bytes ).TrimEnd( '=' ).Replace( '+', '-' ).Replace( '/', '_' );
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Creates the state cookie for the provider.
        /// </summary>
        /// <param name="providerKey">The key that identifies the provider.</param>
        /// <param name="value">The encrypted cookie value.</param>
        /// <returns>A new cookie instance.</returns>
        private static HttpCookie CreateCookie( string providerKey, string value )
        {
            var request = HttpContext.Current.Request;

            return new HttpCookie( CookieNamePrefix + providerKey, value )
            {
                HttpOnly = true,

                // Lax so the cookie is sent on the provider's top-level redirect back to Rock.
                SameSite = SameSiteMode.Lax,

                // Follow the scheme the browser actually used, so a plain http request doesn't get a cookie it would drop.
                Secure = request.IsSecureConnection
                    || string.Equals( request.UrlForwardedUnvalidated().Scheme, "https", StringComparison.OrdinalIgnoreCase )
            };
        }

        /// <summary>
        /// Removes the provider's state cookie from the browser.
        /// </summary>
        /// <param name="providerKey">The key that identifies the provider.</param>
        private static void DeleteCookie( string providerKey )
        {
            var cookie = CreateCookie( providerKey, string.Empty );
            cookie.Expires = new DateTime( 1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc );

            HttpContext.Current.Response.Cookies.Set( cookie );
        }
#endif

        /// <summary>
        /// Compares two strings in a way that takes the same amount of time regardless of where they differ.
        /// </summary>
        /// <param name="a">The first string.</param>
        /// <param name="b">The second string.</param>
        /// <returns><c>true</c> if the strings are equal; otherwise <c>false</c>.</returns>
        private static bool FixedTimeEquals( string a, string b )
        {
            if ( a == null || b == null || a.Length != b.Length )
            {
                return false;
            }

            var difference = 0;

            for ( var i = 0; i < a.Length; i++ )
            {
                difference |= a[i] ^ b[i];
            }

            return difference == 0;
        }

        #endregion Methods

        #region Support Classes

        /// <summary>
        /// The values stored in the encrypted state cookie.
        /// </summary>
        private class StateCookieValue
        {
            /// <summary>
            /// Gets or sets the state value the provider must send back.
            /// </summary>
            public string State { get; set; }

            /// <summary>
            /// Gets or sets the URL to send the person to after they sign in.
            /// </summary>
            public string ReturnUrl { get; set; }

            /// <summary>
            /// Gets or sets the value the provider needs again when the callback arrives.
            /// </summary>
            public string Secret { get; set; }

            /// <summary>
            /// Gets or sets the system date and time after which the state is no longer accepted.
            /// </summary>
            public DateTime ExpiresDateTime { get; set; }
        }

        #endregion Support Classes
    }
}
