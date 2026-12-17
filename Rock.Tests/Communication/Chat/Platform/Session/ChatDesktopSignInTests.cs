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

using Rock.Communication.Chat.Platform.Session;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Security;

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
            var now = RockDateTime.Now;
            Assert.IsTrue( ChatDesktopSignInHelper.IsProofValid( verifier, challenge, now.AddSeconds( 1 ) ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( verifier, challenge, now ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( challenge, challenge, now.AddSeconds( 1 ) ) );
            Assert.IsFalse( ChatDesktopSignInHelper.IsProofValid( null, challenge, now.AddSeconds( 1 ) ) );
        }
    }
}
