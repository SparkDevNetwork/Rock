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
#if REVIEW_NETFRAMEWORK
using System;
using System.IO;
using System.Web;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Security.Authentication.ExternalRedirectAuthentication;

namespace Rock.Tests.Security
{
    /// <summary>
    /// Unit tests for <see cref="ExternalRedirectStateCookie"/>.
    /// </summary>
    [TestClass]
    public class ExternalRedirectStateCookieTests
    {
        private const string GoogleCookieName = "rock-extauth-Google";

        [TestCleanup]
        public void TestCleanup()
        {
            HttpContext.Current = null;
        }

        [TestMethod]
        public void Start_WritesHttpOnlyCookieAndReturnsRandomState()
        {
            var response = UseRequest().Response;

            var state = ExternalRedirectStateCookie.Start( "Google", "/page/12" );
            var cookie = response.Cookies[GoogleCookieName];

            Assert.IsGreaterThanOrEqualTo( 43, state.Length );
            Assert.AreNotEqual( state, ExternalRedirectStateCookie.Start( "Google", "/page/12" ) );
            Assert.IsNotNull( cookie );
            Assert.IsTrue( cookie.HttpOnly );
            Assert.AreEqual( SameSiteMode.Lax, cookie.SameSite );
            Assert.DoesNotContain( "/page/12", cookie.Value );
            Assert.IsTrue( cookie.Expires > DateTime.Now );
        }

        [TestMethod]
        public void TryValidate_MatchingState_ReturnsValuesAndRemovesCookie()
        {
            UseRequest();
            var state = ExternalRedirectStateCookie.Start( "Twitter", "/page/12", "request-token", "token-secret" );
            var startCookie = HttpContext.Current.Response.Cookies["rock-extauth-Twitter"];

            var response = UseRequest( startCookie ).Response;
            var isValid = ExternalRedirectStateCookie.TryValidate( "Twitter", state, out var returnUrl, out var secret );

            Assert.IsTrue( isValid );
            Assert.AreEqual( "request-token", state );
            Assert.AreEqual( "/page/12", returnUrl );
            Assert.AreEqual( "token-secret", secret );
            Assert.IsTrue( response.Cookies["rock-extauth-Twitter"].Expires < DateTime.Now );
        }

        [TestMethod]
        public void TryValidate_WithoutCookie_ReturnsFalse()
        {
            UseRequest();

            var isValid = ExternalRedirectStateCookie.TryValidate( "Google", "/page/12", out var returnUrl, out var secret );

            Assert.IsFalse( isValid );
            Assert.IsNull( returnUrl );
            Assert.IsNull( secret );
        }

        [TestMethod]
        public void TryValidate_DifferentState_ReturnsFalseAndRemovesCookie()
        {
            UseRequest();
            ExternalRedirectStateCookie.Start( "Google", "/page/12" );
            var startCookie = HttpContext.Current.Response.Cookies[GoogleCookieName];

            var response = UseRequest( startCookie ).Response;
            var isValid = ExternalRedirectStateCookie.TryValidate( "Google", "/page/12", out var returnUrl, out _ );

            Assert.IsFalse( isValid );
            Assert.IsNull( returnUrl );
            Assert.IsTrue( response.Cookies[GoogleCookieName].Expires < DateTime.Now );
        }

        [TestMethod]
        public void TryValidate_BlankState_ReturnsFalse()
        {
            UseRequest();
            ExternalRedirectStateCookie.Start( "Google", "/page/12" );
            var startCookie = HttpContext.Current.Response.Cookies[GoogleCookieName];

            UseRequest( startCookie );

            Assert.IsFalse( ExternalRedirectStateCookie.TryValidate( "Google", string.Empty, out _, out _ ) );
        }

        [TestMethod]
        public void TryValidate_OtherProvider_LeavesCookieAlone()
        {
            UseRequest();
            var state = ExternalRedirectStateCookie.Start( "Google", "/page/12" );
            var startCookie = HttpContext.Current.Response.Cookies[GoogleCookieName];

            var response = UseRequest( startCookie ).Response;
            var isValid = ExternalRedirectStateCookie.TryValidate( "Facebook", state, out _, out _ );

            Assert.IsFalse( isValid );
            Assert.IsEmpty( response.Cookies );
        }

        [TestMethod]
        public void TryValidate_ChangedCookie_ReturnsFalse()
        {
            UseRequest();
            var state = ExternalRedirectStateCookie.Start( "Google", "/page/12" );

            UseRequest( new HttpCookie( GoogleCookieName, "not-encrypted" ) );

            Assert.IsFalse( ExternalRedirectStateCookie.TryValidate( "Google", state, out _, out _ ) );
        }

        [TestMethod]
        public void TryValidate_ValueEncryptedForOtherUse_ReturnsFalse()
        {
            var value = "{\"State\":\"known-state\",\"ReturnUrl\":\"/page/12\"}";

            UseRequest( new HttpCookie( GoogleCookieName, Rock.Security.Encryption.EncryptString( value ) ) );

            Assert.IsFalse( ExternalRedirectStateCookie.TryValidate( "Google", "known-state", out _, out _ ) );
        }

        [TestMethod]
        public void TryValidate_ExpiredValue_ReturnsFalse()
        {
            var expired = new { State = "known-state", ReturnUrl = "/page/12", ExpiresDateTime = RockDateTime.SystemDateTime.AddSeconds( -1 ) }.ToJson();
            var current = new { State = "known-state", ReturnUrl = "/page/12", ExpiresDateTime = RockDateTime.SystemDateTime.AddMinutes( 1 ) }.ToJson();

            UseRequest( new HttpCookie( GoogleCookieName, Rock.Security.Encryption.EncryptStringForPurpose( expired, "Rock.Security.Authentication.ExternalRedirectStateCookie" ) ) );

            Assert.IsFalse( ExternalRedirectStateCookie.TryValidate( "Google", "known-state", out _, out _ ) );

            UseRequest( new HttpCookie( GoogleCookieName, Rock.Security.Encryption.EncryptStringForPurpose( current, "Rock.Security.Authentication.ExternalRedirectStateCookie" ) ) );

            Assert.IsTrue( ExternalRedirectStateCookie.TryValidate( "Google", "known-state", out _, out _ ) );
        }

        /// <summary>
        /// Sets up a new request to the Login page, optionally sending a cookie.
        /// </summary>
        /// <param name="cookie">The cookie the browser sends, or <c>null</c>.</param>
        /// <returns>The new HTTP context.</returns>
        private static HttpContext UseRequest( HttpCookie cookie = null )
        {
            var request = new HttpRequest( string.Empty, "http://localhost/Login", string.Empty );

            if ( cookie != null )
            {
                request.Cookies.Add( new HttpCookie( cookie.Name, cookie.Value ) );
            }

            HttpContext.Current = new HttpContext( request, new HttpResponse( new StringWriter() ) );

            return HttpContext.Current;
        }
    }
}
#endif
