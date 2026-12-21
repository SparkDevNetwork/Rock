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

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Communication.Chat.Platform.Session;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.Utility;

namespace Rock.Tests.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Rock's half of who may let their own AI use chat: only at a church that allows it, only a
    /// person known to be an adult, and only by the two ways of signing in that are allowed.
    /// </summary>
    [TestClass]
    public class ChatAiAccessTests
    {
        private static readonly Guid AgentGuid = new Guid( "5b0c4a52-3a0d-4a37-9a53-111111111111" );

        private RockContext _rockContext;
        private Person _person;
        private UserLogin _login;
        private ChatPlatformConfiguration _configuration;
        private DateTime _consent;

        [TestInitialize]
        public void TestInitialize()
        {
            _rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            _person = ChatSessionFixture.Adult();
            _login = new UserLogin { Id = 7, UserName = "ted.decker", PersonId = _person.Id, Person = _person, IsConfirmed = true };
            _configuration = ChatSessionFixture.ValidConfig().Configuration;
            _configuration.IsAiConnectionAllowed = true;
            _consent = RockDateTime.Now.AddDays( -1 );
        }

        #region The church and the person

        [TestMethod]
        public void ChurchSwitch_IsOffUntilTheChurchTurnsItOn()
        {
            Assert.IsFalse( new ChatPlatformConfiguration().IsAiConnectionAllowed );
        }

        [TestMethod]
        public void ChurchSwitchOff_HidesItAndRefuses()
        {
            _configuration.IsAiConnectionAllowed = false;

            AssertPerson( "hidden", "ai.church_off" );
        }

        [TestMethod]
        public void AnAdult_IsAllowed()
        {
            AssertPerson( "allowed", null );
        }

        [TestMethod]
        public void Eighteen_IsAnAdult()
        {
            _person.BirthYear = RockDateTime.Now.Year - 18;

            AssertPerson( "allowed", null );
        }

        [TestMethod]
        public void UnknownAge_IsAskedForABirthDate()
        {
            _person.BirthYear = null;

            AssertPerson( "birth_date_needed", "ai.birth_date_needed" );
        }

        [TestMethod]
        public void Seventeen_IsAMinor_EvenClassedAsAnAdult()
        {
            _person.BirthYear = RockDateTime.Now.Year - 17;
            _person.AgeClassification = AgeClassification.Adult;

            AssertPerson( "hidden", "ai.minor" );
        }

        [TestMethod]
        public void AnAdultAge_ClassedAsAChild_IsAMinor()
        {
            _person.AgeClassification = AgeClassification.Child;

            AssertPerson( "hidden", "ai.minor" );
        }

        [TestMethod]
        public void AnAdultAge_LockedAsAChild_IsAMinor()
        {
            _person.IsLockedAsChild = true;

            AssertPerson( "hidden", "ai.minor" );
        }

        [TestMethod]
        public void UnknownAge_ClassedAsAChild_IsAMinor()
        {
            _person.BirthYear = null;
            _person.AgeClassification = AgeClassification.Child;

            AssertPerson( "hidden", "ai.minor" );
        }

        [TestMethod]
        public void NobodySignedIn_IsRefused()
        {
            Assert.AreEqual( "ai.sign_in_unknown", ChatAiAccess.RefusePerson( null, _configuration ).Code );
            Assert.IsFalse( ChatAiAccess.IsKnownAdult( null ) );
        }

        #endregion The church and the person

        #region Rock's assistant

        [TestMethod]
        [DataRow( PersonSessionCreationSource.Component )]
        [DataRow( PersonSessionCreationSource.Legacy )]
        public void Assistant_WithAPageLogin_Passes( PersonSessionCreationSource source )
        {
            Assert.IsNull( CheckAssistant( RequestSignInKind.PageLogin, PageRequest( source ) ) );
        }

        [TestMethod]
        [DataRow( RequestSignInKind.Unknown )]
        [DataRow( RequestSignInKind.OAuth )]
        [DataRow( RequestSignInKind.ApiKey )]
        [DataRow( RequestSignInKind.JsonWebToken )]
        [DataRow( RequestSignInKind.Impersonation )]
        [DataRow( RequestSignInKind.PersonToken )]
        public void Assistant_WithAnyOtherSignIn_IsRefused( RequestSignInKind kind )
        {
            // The browser's own session stands beside it, as a stolen token sent from a signed-in
            // browser would have.
            AssertUnknown( CheckAssistant( kind, PageRequest( PersonSessionCreationSource.Component ) ) );
        }

        [TestMethod]
        [DataRow( PersonSessionCreationSource.Impersonation )]
        [DataRow( PersonSessionCreationSource.UserToken )]
        [DataRow( PersonSessionCreationSource.ApiKey )]
        [DataRow( PersonSessionCreationSource.Unknown )]
        public void Assistant_WithASessionChatRefuses_IsRefused( PersonSessionCreationSource source )
        {
            AssertUnknown( CheckAssistant( RequestSignInKind.PageLogin, PageRequest( source ) ) );
        }

        [TestMethod]
        public void Assistant_WithNoSession_IsRefused()
        {
            AssertUnknown( CheckAssistant( RequestSignInKind.PageLogin, TokenRequest() ) );
        }

        #endregion Rock's assistant

        #region An outside app

        [TestMethod]
        public void App_AcceptedForThisAgent_Passes()
        {
            Assert.IsNull( CheckApp() );
        }

        [TestMethod]
        [DataRow( RequestSignInKind.Unknown )]
        [DataRow( RequestSignInKind.PageLogin )]
        [DataRow( RequestSignInKind.ApiKey )]
        [DataRow( RequestSignInKind.JsonWebToken )]
        [DataRow( RequestSignInKind.Impersonation )]
        [DataRow( RequestSignInKind.PersonToken )]
        public void App_WithAnyOtherSignIn_IsRefused( RequestSignInKind kind )
        {
            AssertUnknown( CheckApp( kind: kind ) );
            AssertUnknown( CheckApp( kind: kind, request: PageRequest( PersonSessionCreationSource.Component ) ) );
        }

        [TestMethod]
        public void App_AtAnAgentOpenToThePublic_IsRefused()
        {
            AssertUnknown( CheckApp( audience: AudienceType.Public ) );
        }

        [TestMethod]
        public void App_WithoutTheAgentScope_IsRefused()
        {
            // An app with full API access is let in without the scope.
            AssertUnknown( CheckApp( scopes: new string[0] ) );
            AssertUnknown( CheckApp( scopes: new[] { "openid", "profile" } ) );
        }

        [TestMethod]
        public void App_WithNoClientId_IsRefused()
        {
            AssertUnknown( CheckApp( clientId: "" ) );
        }

        [TestMethod]
        public void App_AcceptedForNoAgentOrAnother_MustConnectAgain()
        {
            AssertRefused( "ai.connect_again", CheckApp( signInAgentGuid: Guid.Empty ) );
            AssertRefused( "ai.connect_again", CheckApp( signInAgentGuid: Guid.NewGuid() ) );
        }

        [TestMethod]
        public void App_ThatNamesNoAgent_IsRefusedAtAnAgentWithNoGuid()
        {
            var agent = Agent( AgentType.Mcp, RequestSignInKind.OAuth, agentGuid: null, signInAgentGuid: null, consent: _consent );

            AssertRefused( "ai.connect_again", ChatAiAccess.RefuseRequest( agent, TokenRequest(), _configuration ) );
        }

        [TestMethod]
        public void App_NobodyPressedAcceptFor_MustConnectAgain()
        {
            // A password grant and a remembered approval carry no time of consent.
            AssertRefused( "ai.connect_again", CheckApp( isAccepted: false ) );
        }

        [TestMethod]
        public void App_EndsWhenThePasswordChangesAfterConsent()
        {
            _login.LastPasswordChangedDateTime = _consent.AddMinutes( 1 );

            AssertRefused( "ai.connect_again", CheckApp() );
        }

        [TestMethod]
        public void App_KeepsWorkingWithAPasswordOlderThanConsentOrNone()
        {
            _login.LastPasswordChangedDateTime = _consent.AddMinutes( -1 );
            Assert.IsNull( CheckApp() );

            _login.LastPasswordChangedDateTime = null;
            Assert.IsNull( CheckApp() );
        }

        [TestMethod]
        public void App_WithALoginThatIsLockedUnconfirmedOrMissing_IsRefused()
        {
            _login.IsLockedOut = true;
            AssertUnknown( CheckApp() );

            _login.IsLockedOut = false;
            _login.IsConfirmed = false;
            AssertUnknown( CheckApp() );

            _login = null;
            AssertUnknown( CheckApp() );
        }

        [TestMethod]
        public void App_WhoseLoginIsAnotherPersons_IsRefused()
        {
            _login.PersonId = _person.Id + 1;

            AssertUnknown( CheckApp() );
        }

        #endregion An outside app

        #region Both

        [TestMethod]
        public void AnAgentRunningForSomeoneElse_IsRefused()
        {
            var request = new RockRequestContext( new TrackingResponseContext() );
            request.SetCurrentIdentity( new Person { Id = _person.Id + 1 }, _login );

            AssertUnknown( CheckApp( request: request ) );
            AssertUnknown( ChatAiAccess.RefuseRequest( Agent( AgentType.Mcp, RequestSignInKind.OAuth, AgentGuid, AgentGuid, _consent ), null, _configuration ) );
        }

        [TestMethod]
        public void ARefusedSignIn_IsNotToldOfTheChurchOrThePerson()
        {
            _configuration.IsAiConnectionAllowed = false;
            _person.BirthYear = null;

            AssertUnknown( CheckApp( kind: RequestSignInKind.ApiKey ) );
            AssertRefused( "ai.church_off", CheckApp() );
        }

        [TestMethod]
        public void AMinor_IsRefusedByBothWaysIn()
        {
            _person.BirthYear = RockDateTime.Now.Year - 17;

            AssertRefused( "ai.minor", CheckApp() );
            AssertRefused( "ai.minor", CheckAssistant( RequestSignInKind.PageLogin, PageRequest( PersonSessionCreationSource.Component ) ) );
        }

        #endregion Both

        #region Support

        private ChatAiAccessResult CheckAssistant( RequestSignInKind kind, RockRequestContext request )
        {
            return ChatAiAccess.RefuseRequest( Agent( AgentType.Chat, kind, AgentGuid, null, null ), request, _configuration );
        }

        private ChatAiAccessResult CheckApp( RequestSignInKind kind = RequestSignInKind.OAuth, AudienceType audience = AudienceType.Internal, string clientId = "app", string[] scopes = null, Guid? signInAgentGuid = null, bool isAccepted = true, RockRequestContext request = null )
        {
            var agent = Agent( AgentType.Mcp, kind, AgentGuid, signInAgentGuid ?? AgentGuid, isAccepted ? _consent : ( DateTime? ) null, audience, clientId, scopes );

            return ChatAiAccess.RefuseRequest( agent, request ?? TokenRequest(), _configuration );
        }

        private TestAgentRequestContext Agent( AgentType type, RequestSignInKind kind, Guid? agentGuid, Guid? signInAgentGuid, DateTime? consent, AudienceType audience = AudienceType.Internal, string clientId = "app", string[] scopes = null )
        {
            return new TestAgentRequestContext( _rockContext, _person, type, audience, agentGuid: agentGuid, signInKind: kind, clientId: clientId, scopes: scopes ?? new[] { "openid", "mcp:invoke" }, signInAgentGuid: signInAgentGuid, consentDateTime: consent );
        }

        private RockRequestContext PageRequest( PersonSessionCreationSource source )
        {
            var request = new RockRequestContext( new TrackingResponseContext() );
            request.SetPersonSession( new PersonSession
            {
                IsActive = true,
                CreationSource = source,
                UserLoginId = _login.Id,
                UserLogin = _login,
                PersonAliasId = 8,
                PersonAlias = new PersonAlias { Id = 8, PersonId = _person.Id, Person = _person }
            } );

            return request;
        }

        private RockRequestContext TokenRequest()
        {
            var request = new RockRequestContext( new TrackingResponseContext() );
            request.SetCurrentIdentity( _person, _login );

            return request;
        }

        private void AssertPerson( string state, string code )
        {
            Assert.AreEqual( state, ChatAiAccess.ReadPersonState( _person, _configuration ) );
            Assert.AreEqual( code, ChatAiAccess.RefusePerson( _person, _configuration )?.Code );
        }

        private static void AssertUnknown( ChatAiAccessResult refusal )
        {
            AssertRefused( "ai.sign_in_unknown", refusal );
        }

        private static void AssertRefused( string code, ChatAiAccessResult refusal )
        {
            Assert.IsNotNull( refusal );
            Assert.AreEqual( code, refusal.Code );
            Assert.IsFalse( refusal.IsAllowed );
        }

        #endregion Support
    }
}
