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
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Rest.v2;
using Rock.Security;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;

namespace Rock.Tests.Communication.Chat.Platform.Session
{
    /// <summary>
    /// The desktop may only inherit a real, still usable browser login.
    /// </summary>
    [TestClass]
    public class ChatDesktopSignInTests
    {
        private readonly SecuritySettings _settings = new SecuritySettings();
        private readonly PersonSession _browser = new PersonSession
        {
            CreationSource = PersonSessionCreationSource.Component,
            UserLoginId = 12,
            UserLogin = new UserLogin { Id = 12, PersonId = 3, EntityTypeId = 4, UserName = "test", IsConfirmed = true },
            PersonAlias = new PersonAlias { PersonId = 3, Person = new Person { Id = 3 } },
            IssuedDateTime = RockDateTime.Now.AddHours( -2 )
        };

        private sealed class Browser : RockRequestContext
        {
            internal Browser( TrackingResponseContext response ) : base( response )
            {
                RequestUri = new Uri( "https://church.example/chat" );
                QueryString["DesktopState"] = new string( 'A', 43 );
                QueryString["DesktopChallenge"] = new string( 'A', 43 );
            }
        }

        [TestMethod]
        public void BrowserExpiryUsesUtcRegardlessOfTheChurchTimeZone()
        {
            using var scope = TestHelper.CreateScopedRockApp();
            var response = new TrackingResponseContext();
            var before = DateTime.UtcNow;
            ChatDesktopSignInHelper.Begin( new Browser( response ) );
            var expiry = response.AddedCookies.Single().Expires.Value;
            Assert.AreEqual( DateTimeKind.Utc, expiry.Kind );
            Assert.IsTrue( expiry >= before.AddMinutes( 30 ) && expiry <= DateTime.UtcNow.AddMinutes( 30 ) );
        }

        [TestMethod]
        public void InvalidBrowserIdentityRequiresLoginAndAStaleFormReturnsToChat()
        {
            using var scope = TestHelper.CreateScopedRockApp();
            var response = new TrackingResponseContext();
            Rock.Web.Cache.RockCache.AddOrUpdate( SecuritySettingsService.SecuritySettingsCacheKey, _settings );
            var browser = new Browser( response );
            ChatDesktopSignInHelper.Begin( browser );
            var cookie = response.AddedCookies.Single();
            browser.SetCookie( cookie );
            var payload = Encryption.DecryptStringForPurpose( cookie.Value, "Rock.Chat.Desktop.Request" );
            var id = Newtonsoft.Json.Linq.JObject.Parse( payload )["Id"].ToObject<Guid>().ToString( "N" );
            browser.SetPersonSession( _browser );
            _browser.CreationSource = PersonSessionCreationSource.UserToken;
            Assert.IsTrue( ChatDesktopSignInHelper.NeedsLogin( browser, id ) );
            _browser.CreationSource = PersonSessionCreationSource.Component;
            Assert.IsFalse( ChatDesktopSignInHelper.NeedsLogin( browser, id ) );
            var form = ChatDesktopSignInHelper.Approval( browser, id );
            Assert.IsNotNull( form.DesktopRequestToken );
            browser.RemoveCookie( cookie );
            var redirect = ChatDesktopSignInHelper.Open( browser, scope.App.CreateRockContext(), form.DesktopRequestToken, false );
            Assert.AreEqual( "https://church.example/chat?DesktopSignIn=expired", redirect?.AbsoluteUri );
        }

        [TestMethod]
        public async Task ApprovalOpensOnlyTheDesktopInANonRedirectingDocument()
        {
            foreach ( var scheme in new[] { "com.rockrms.chat", "com.rockrms.chat.test" } )
            {
                var address = new Uri( $"{scheme}:/signed-in?code=sample%2Bcode&state=sample&site=https%3A%2F%2Fchurch.example" );
                using var response = ChatController.DesktopOpenResponse( address );
                Assert.AreEqual( HttpStatusCode.OK, response.StatusCode );
                Assert.IsNull( response.Headers.Location );
                Assert.AreEqual( "text/html", response.Content.Headers.ContentType.MediaType );
                var policy = response.Headers.GetValues( "Content-Security-Policy" ).Single();
                StringAssert.Contains( policy, "default-src 'none'" );
                StringAssert.Contains( policy, "frame-ancestors 'none'" );
                var page = await response.Content.ReadAsStringAsync();
                StringAssert.Contains( page, "location.replace(" + System.Text.Json.JsonSerializer.Serialize( address.AbsoluteUri ) + ")" );
                StringAssert.Contains( page, "Sign in" );
                Assert.IsFalse( page.Contains( "href=" ) );
            }

            var expired = new Uri( "https://church.example/chat?DesktopSignIn=expired" );
            using var redirect = ChatController.DesktopOpenResponse( expired );
            Assert.AreEqual( HttpStatusCode.SeeOther, redirect.StatusCode );
            Assert.AreEqual( expired, redirect.Headers.Location );
        }

        [TestMethod]
        public void MalformedCodeIsARefusal()
        {
            using var scope = TestHelper.CreateScopedRockApp();
            var request = new Browser( new TrackingResponseContext() );
            var context = scope.App.CreateRockContext();
            var broken = Encryption.EncryptStringForPurpose( "{", "Rock.Chat.Desktop.Code" );
            Assert.IsFalse( ChatDesktopSignInHelper.SignIn( request, context, broken, null ) );
            Assert.IsFalse( ChatDesktopSignInHelper.SignIn( request, context, "broken.bad", null ) );
        }

        [TestMethod]
        public void ProxyRefusalExplainsTheMissingForwardedHost()
        {
            Assert.IsTrue( ChatDesktopSignInHelper.IsMissingForwardedHost( new Uri( "http://internal/chat" ), "https" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsMissingForwardedHost( new Uri( "https://church.example" ), "https" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsMissingForwardedHost( new Uri( "http://internal/chat" ), null ) );
        }

        [TestMethod]
        public void SwapChecksTheSessionAgain()
        {
            Assert.IsTrue( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.IsActive = false;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.IsActive = true;
            _browser.ExpiresDateTime = RockDateTime.Now;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.ExpiresDateTime = null;
            _settings.RejectAuthenticationCookiesIssuedBefore = RockDateTime.Now.AddMinutes( -1 );
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _settings.RejectAuthenticationCookiesIssuedBefore = RockDateTime.Now.AddMinutes( 1 );
            Assert.IsTrue( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
        }

        [TestMethod]
        public void RevokedOrChangedLoginCannotContinue()
        {
            _browser.UserLogin.IsLockedOut = true;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin.IsLockedOut = false;
            _browser.UserLogin.IsConfirmed = false;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin.IsConfirmed = null;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin.IsConfirmed = true;
            _browser.UserLogin.IsPasswordChangeRequired = true;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin.IsPasswordChangeRequired = false;
            _browser.UserLogin.PersonId = 7;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.UserLogin = null;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
        }

        [TestMethod]
        public void ImpersonationAndPersonTokensNeverQualify()
        {
            _browser.CreationSource = PersonSessionCreationSource.Impersonation;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.CreationSource = PersonSessionCreationSource.UserToken;
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
        }

        [TestMethod]
        public void RequiredSecondFactorMustHaveHappenedAndNeverGetsRefreshed()
        {
            _settings.RequireTwoFactorAuthenticationForAccountProtectionProfiles.Add( _browser.PersonAlias.Person.AccountProtectionProfile );
            Assert.IsFalse( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            _browser.LastStepUpAuthenticationDateTime = _browser.IssuedDateTime;
            _browser.LastMultiFactorAuthenticationDateTime = _browser.IssuedDateTime.AddMinutes( 1 );
            Assert.IsTrue( ChatDesktopSignInHelper.CanContinue( _browser, _settings ) );
            var desktop = new PersonSession();
            var id = Guid.NewGuid();
            ChatDesktopSignInHelper.ApplyGrant( desktop, _browser, id );
            Assert.AreEqual( id, desktop.Guid );
            Assert.AreEqual( _browser.IssuedDateTime, desktop.IssuedDateTime );
            Assert.AreEqual( _browser.LastStepUpAuthenticationDateTime, desktop.LastStepUpAuthenticationDateTime );
            Assert.AreEqual( _browser.LastMultiFactorAuthenticationDateTime, desktop.LastMultiFactorAuthenticationDateTime );
            _browser.LastMultiFactorAuthenticationDateTime = null;
            ChatDesktopSignInHelper.ApplyGrant( desktop, _browser, id );
            Assert.IsNull( desktop.LastMultiFactorAuthenticationDateTime );
        }

        [TestMethod]
        public void EndDesktopSignInsLeavesBrowsersAndOtherPeopleAlone()
        {
            var context = ChatSessionFixture.CreateRockContextMock().Object;
            var own = new PersonSession { PersonAlias = _browser.PersonAlias };
            var other = new PersonSession { PersonAlias = new PersonAlias { PersonId = 9 } };
            ChatDesktopSignInHelper.ApplyGrant( own, _browser, Guid.NewGuid() );
            ChatDesktopSignInHelper.ApplyGrant( other, _browser, Guid.NewGuid() );
            context.Set<PersonSession>().Add( _browser );
            context.Set<PersonSession>().Add( own );
            context.Set<PersonSession>().Add( other );
            context.SaveChanges();

            ChatDesktopSignInHelper.EndSignIns( context, 3 );

            Assert.IsFalse( own.IsActive );
            Assert.IsTrue( _browser.IsActive );
            Assert.IsTrue( other.IsActive );
        }

        [TestMethod]
        public void AppOnlyAcceptsJsonWithoutAnyOrigin()
        {
            Assert.IsTrue( ChatDesktopSignInHelper.IsAppRequest( false, "application/json" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsAppRequest( true, "application/json" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsAppRequest( false, "text/plain" ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsAppRequest( false, null ) );
        }

        [TestMethod]
        public void VerifierAndExpiryAreBothRequired()
        {
            // RFC 7636, Appendix B.
            const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
            const string challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
            var now = DateTime.UtcNow;
            Assert.IsTrue( ChatDesktopSignInHelper.IsProofValid( verifier, challenge, now.AddSeconds( 1 ) ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( verifier, challenge, now ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( challenge, challenge, now.AddSeconds( 1 ) ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( null, challenge, now.AddSeconds( 1 ) ) );
        }
    }
}
