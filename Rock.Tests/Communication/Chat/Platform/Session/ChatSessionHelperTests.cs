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
using System.IdentityModel.Tokens.Jwt;
using System.Linq;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Enums.Crm;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Communication.Chat.Platform.Events;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;

using static Rock.Tests.Communication.Chat.Platform.Session.ChatSessionFixture;

namespace Rock.Tests.Communication.Chat.Platform.Session
{
    /// <summary>
    /// Session gates, church-token minting, and Chat People enrolment.
    /// </summary>
    [TestClass]
    public class ChatSessionHelperTests
    {
        private RockContext _rockContext;

        [TestInitialize]
        public void TestInitialize()
        {
            _rockContext = CreateRockContextMock().Object;
        }

        #region Gates

        [TestMethod]
        public void Evaluate_NullPerson_IsSignInRequired()
        {
            var result = ChatSessionHelper.Evaluate( null, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.SignInRequired, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_PersonWithIdZero_IsSignInRequired()
        {
            var person = Adult();
            person.Id = 0;

            var result = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.SignInRequired, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_MissingTenant_IsNotConfigured()
        {
            var config = ValidConfig();
            config.Configuration.TenantId = null;

            var result = ChatSessionHelper.Evaluate( Adult(), config, _rockContext );

            Assert.AreEqual( ChatMintGate.NotConfigured, result.Gate );
        }

        /// <summary>
        /// Whoever comes while chat is closed is told why, and never anything about themselves.
        /// </summary>
        [TestMethod]
        [DataRow( "turned off", "chat_off" )]
        [DataRow( "being turned off", "chat_off" )]
        [DataRow( "being turned on again", "chat_off" )]
        [DataRow( "being set up", "not_configured" )]
        [DataRow( "ended", "chat_ended" )]
        [DataRow( "restored", "chat_paused" )]
        [DataRow( "without a signing key", "chat_paused" )]
        [DataRow( "without a project", "chat_paused" )]
        [DataRow( "without a publishable key", "chat_paused" )]
        public void Evaluate_ClosedChat_SaysWhyBeforeAnythingAboutThePerson( string chat, string gate )
        {
            var config = ValidConfig();
            var configuration = config.Configuration;

            switch ( chat )
            {
                case "turned off":
                    configuration.IsWanted = configuration.IsDoorOpen = false;
                    break;
                case "being turned off":
                    configuration.IsWanted = false;
                    break;
                case "being turned on again":
                    configuration.IsDoorOpen = false;
                    configuration.DoorEpoch = 1;
                    break;
                case "being set up":
                    configuration.IsDoorOpen = false;
                    break;
                case "ended":
                    configuration.ServiceEndsAt = DateTimeOffset.UtcNow.AddMinutes( -1 );
                    break;
                case "restored":
                    configuration.IsPausedAfterRestore = true;
                    break;
                case "without a signing key":
                    configuration.PrivateKey = null;
                    break;
                case "without a project":
                    configuration.ProjectUrl = " ";
                    break;
                case "without a publishable key":
                    configuration.PublishableKey = null;
                    break;
            }

            var deceased = Adult();
            deceased.IsDeceased = true;

            Assert.AreEqual( gate, ChatSessionHelper.OpenSession( Adult(), config, _rockContext ).Gate );
            Assert.AreEqual( gate, ChatSessionHelper.OpenSession( deceased, config, _rockContext ).Gate );
            Assert.AreEqual( gate, ChatSessionHelper.MintToken( Adult(), config, _rockContext ).Gate, "a page left open learns it with its next token" );
            Assert.AreEqual( "sign_in_required", ChatSessionHelper.OpenSession( null, config, _rockContext ).Gate );
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void Evaluate_PendingOrMissingRecordStatus_AllowsChat( bool pending )
        {
            var person = Adult();
            person.RecordStatusValueId = pending ? 2 : ( int? ) null;

            Assert.AreEqual( ChatMintGate.Ok, ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext ).Gate );
        }

        [TestMethod]
        public void Evaluate_DeceasedPerson_IsDeceased()
        {
            var person = Adult();
            person.IsDeceased = true;

            var result = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.Deceased, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_InactiveRecordStatus_IsInactive()
        {
            var person = Adult();
            person.RecordStatusValueId = InactiveRecordStatusValueId;

            var result = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.Inactive, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_ActiveBanListMember_IsBanned()
        {
            var person = Adult();
            AddBanListMember( _rockContext, person.Id, GroupMemberStatus.Active, isArchived: false );

            var result = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.Banned, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_ArchivedOrInactiveBanListMember_IsNotBanned()
        {
            var person = Adult();
            AddBanListMember( _rockContext, person.Id, GroupMemberStatus.Active, isArchived: true );
            AddBanListMember( _rockContext, person.Id, GroupMemberStatus.Inactive, isArchived: false );

            var result = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.Ok, result.Gate );
        }

        [TestMethod]
        public void Evaluate_PersonNotOnBanList_IsNotBanned()
        {
            var result = ChatSessionHelper.Evaluate( Adult(), ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.Ok, result.Gate );
        }

        [TestMethod]
        public void Evaluate_MinimumAgeWithoutBirthdate_IsAgeVerificationRequired()
        {
            var person = Adult();
            person.BirthYear = null;
            person.BirthMonth = null;
            person.BirthDay = null;

            var config = ValidConfig();
            config.Configuration.MinimumAge = 13;

            var result = ChatSessionHelper.Evaluate( person, config, _rockContext );

            Assert.AreEqual( ChatMintGate.AgeVerificationRequired, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_UnderMinimumAge_IsAgeRestricted()
        {
            var person = Adult();
            person.BirthYear = RockDateTime.Now.Year - 10;
            person.BirthMonth = 1;
            person.BirthDay = 1;

            var config = ValidConfig();
            config.Configuration.MinimumAge = 13;

            var result = ChatSessionHelper.Evaluate( person, config, _rockContext );

            Assert.AreEqual( ChatMintGate.AgeRestricted, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_MissingPrimaryAlias_IsNoPrimaryAlias()
        {
            var person = Adult();
            person.PrimaryAliasGuid = null;

            var result = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.NoPrimaryAlias, result.Gate );

            // Nor are they asked for a birthdate that would not let them in.
            person.SetBirthDate( null );
            var config = ValidConfig();
            config.Configuration.MinimumAge = 13;

            Assert.AreEqual( ChatMintGate.NoPrimaryAlias, ChatSessionHelper.Evaluate( person, config, _rockContext ).Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_NullRockContext_ThrowsRatherThanSkippingTheGatesThatNeedIt()
        {
            Assert.ThrowsExactly<ArgumentNullException>( () =>
                ChatSessionHelper.Evaluate( Adult(), ValidConfig(), null ) );
        }

        [TestMethod]
        public void TryMintChurchToken_NullRockContext_ThrowsRatherThanSigningUngatedToken()
        {
            Assert.ThrowsExactly<ArgumentNullException>( () =>
                ChatSessionHelper.TryMintChurchToken( Adult(), SigningConfig(), null ) );
        }

        [TestMethod]
        public void EnsureEnrollment_NullRockContext_ThrowsRatherThanEnrollingUngated()
        {
            Assert.ThrowsExactly<ArgumentNullException>( () =>
                ChatSessionHelper.EnsureEnrollment( Adult(), ValidConfig(), null ) );
        }

        [TestMethod]
        public void Evaluate_MissingBanListGroup_IsGateUnavailable()
        {
            var context = CreateRockContextMock( withInactiveRecordStatus: true, withBanListGroup: false ).Object;

            var result = ChatSessionHelper.Evaluate( Adult(), ValidConfig(), context );

            Assert.AreEqual( ChatMintGate.GateUnavailable, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void PointsPage_AnswersOnlyThoseChatAdmits()
        {
            var configuration = ValidConfig().Configuration;
            var child = Adult();
            child.BirthYear = RockDateTime.Now.Year - 5;

            bool IsAdmitted( Person person, PersonSessionCreationSource source = PersonSessionCreationSource.Component )
            {
                return ChatPointsExtension.IsAdmitted( SignedInRequest( person, source ), configuration, _rockContext );
            }

            Assert.IsTrue( IsAdmitted( Adult() ) );
            Assert.IsFalse( ChatPointsExtension.IsAdmitted( new RockRequestContext( new TrackingResponseContext() ), configuration, _rockContext ), "signed out" );
            Assert.IsFalse( IsAdmitted( Adult(), PersonSessionCreationSource.UserToken ), "an emailed person link" );
            Assert.IsFalse( IsAdmitted( Adult(), PersonSessionCreationSource.Impersonation ), "an impersonation" );
            Assert.IsFalse( IsAdmitted( Adult(), PersonSessionCreationSource.ApiKey ), "an API key" );
            Assert.IsFalse( IsAdmitted( child ), "under age" );

            AddBanListMember( _rockContext, PersonId );
            Assert.IsFalse( IsAdmitted( Adult() ), "banned" );
        }

        /// <summary>
        /// A request carrying a stored login's session of the person, created the way given.
        /// </summary>
        private static RockRequestContext SignedInRequest( Person person, PersonSessionCreationSource source )
        {
            var request = new RockRequestContext( new TrackingResponseContext() );
            request.SetPersonSession( new PersonSession
            {
                CreationSource = source,
                UserLoginId = 7,
                UserLogin = new Rock.Model.UserLogin { Id = 7, UserName = "ted.decker", PersonId = person.Id, IsConfirmed = true },
                PersonAliasId = 8,
                PersonAlias = new PersonAlias { Id = 8, PersonId = person.Id, Person = person }
            } );

            return request;
        }

        [TestMethod]
        public void PointsPage_IsToldOfActiveBansOnly_AndNullWhereTheListIsMissing()
        {
            AddBanListMember( _rockContext, 21 );
            AddBanListMember( _rockContext, 22, GroupMemberStatus.Inactive );
            AddBanListMember( _rockContext, 23, isArchived: true );
            var withoutList = CreateRockContextMock( withInactiveRecordStatus: true, withBanListGroup: false ).Object;

            CollectionAssert.AreEqual( new[] { 21 }, ChatPointsExtension.GetBannedPersonIds( _rockContext ).ToArray() );
            Assert.IsNull( ChatPointsExtension.GetBannedPersonIds( withoutList ) );
        }

        [TestMethod]
        public void Evaluate_MissingInactiveRecordStatusValue_IsGateUnavailable()
        {
            var context = CreateRockContextMock( withInactiveRecordStatus: false, withBanListGroup: true ).Object;

            var result = ChatSessionHelper.Evaluate( Adult(), ValidConfig(), context );

            Assert.AreEqual( ChatMintGate.GateUnavailable, result.Gate );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_PersonBannedBetweenMints_IsBannedOnTheSecond()
        {
            var person = Adult();

            var first = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );
            AddBanListMember( _rockContext, person.Id, GroupMemberStatus.Active, isArchived: false );
            var second = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.Ok, first.Gate );
            Assert.AreEqual( ChatMintGate.Banned, second.Gate );
        }

        [TestMethod]
        public void Evaluate_PersonInactivatedBetweenMints_IsInactiveOnTheSecond()
        {
            var person = Adult();

            var first = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );
            person.RecordStatusValueId = InactiveRecordStatusValueId;
            var second = ChatSessionHelper.Evaluate( person, ValidConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.Ok, first.Gate );
            Assert.AreEqual( ChatMintGate.Inactive, second.Gate );
        }

        [TestMethod]
        public void Evaluate_ValidPerson_IsOkWithAliasAndTenantAndNoToken()
        {
            var person = Adult();
            var config = ValidConfig();

            var result = ChatSessionHelper.Evaluate( person, config, _rockContext );

            Assert.AreEqual( ChatMintGate.Ok, result.Gate );
            Assert.AreEqual( person.PrimaryAliasGuid, result.PersonAliasGuid );
            Assert.AreEqual( config.Configuration.TenantId, result.TenantId );
            Assert.IsNull( result.ChurchToken );
        }

        [TestMethod]
        public void Evaluate_BlankDirectMessageAccessDataView_CanStartDm()
        {
            var config = ValidConfig();
            config.Configuration.DirectMessageAccessDataViewGuid = null;

            var result = ChatSessionHelper.Evaluate( Adult(), config, _rockContext );

            Assert.AreEqual( ChatMintGate.Ok, result.Gate );
            Assert.IsTrue( result.CanStartDm );
        }

        [TestMethod]
        public void Evaluate_PersonInDirectMessageAccessDataView_CanStartDm()
        {
            var person = Adult();
            var config = ValidConfig();
            config.Configuration.DirectMessageAccessDataViewGuid = Guid.Parse( "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb" );
            config.DirectMessageAccessPersonIds = new HashSet<int> { person.Id };

            var result = ChatSessionHelper.Evaluate( person, config, _rockContext );

            Assert.AreEqual( ChatMintGate.Ok, result.Gate );
            Assert.IsTrue( result.CanStartDm );
        }

        [TestMethod]
        public void Evaluate_PersonNotInDirectMessageAccessDataView_CannotStartDmButStillMints()
        {
            var person = Adult();
            var config = ValidConfig();
            config.Configuration.DirectMessageAccessDataViewGuid = Guid.Parse( "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb" );
            config.DirectMessageAccessPersonIds = new HashSet<int> { person.Id + 1 };

            var result = ChatSessionHelper.Evaluate( person, config, _rockContext );

            Assert.AreEqual( ChatMintGate.Ok, result.Gate );
            Assert.IsFalse( result.CanStartDm );
            Assert.IsNull( result.ChurchToken );
        }

        #endregion

        #region Mint

        [TestMethod]
        public void TryMintChurchToken_ValidPerson_SignsEs256SessionTokenWithFiveMinuteExpiry()
        {
            var person = Adult();
            var config = SigningConfig();
            var beforeUtc = DateTime.UtcNow;

            var result = ChatSessionHelper.TryMintChurchToken( person, config, _rockContext );

            var afterUtc = DateTime.UtcNow;
            Assert.AreEqual( ChatMintGate.Ok, result.Gate );
            Assert.IsFalse( string.IsNullOrWhiteSpace( result.ChurchToken ) );
            Assert.IsNull( result.ErrorMessage );

            var token = new JwtSecurityTokenHandler().ReadJwtToken( result.ChurchToken );
            Assert.AreEqual( "ES256", token.Header.Alg );
            Assert.AreEqual( Kid, token.Header.Kid );
            Assert.AreEqual( person.PrimaryAliasGuid.ToString(), token.Subject );
            Assert.AreEqual( config.Configuration.TenantId.ToString(), token.Payload["tid"].ToString() );
            Assert.AreEqual( Kid, token.Payload["kid"].ToString() );
            Assert.AreEqual( "chat.session", token.Payload["scp"].ToString() );
            Assert.IsTrue( token.Payload.ContainsKey( "exp" ), "a church token always expires" );
            Assert.IsTrue( token.ValidTo >= beforeUtc.AddMinutes( 5 ).AddSeconds( -2 ) );
            Assert.IsTrue( token.ValidTo <= afterUtc.AddMinutes( 5 ).AddSeconds( 2 ) );
            Assert.AreEqual( result.ExpiresAtUtc?.UtcDateTime, token.ValidTo );
        }

        [TestMethod]
        public void TryMintChurchToken_FailedGate_ReturnsGateWithNoTokenAndNoExceptionText()
        {
            var person = Adult();
            person.IsDeceased = true;

            var result = ChatSessionHelper.TryMintChurchToken( person, SigningConfig(), _rockContext );

            Assert.AreEqual( ChatMintGate.Deceased, result.Gate );
            Assert.IsNull( result.ChurchToken );
            Assert.IsNull( result.ErrorMessage );
        }

        [TestMethod]
        public void TryMintChurchToken_JwkMissingPrivatePart_IsInvalidKeyWithoutExceptionText()
        {
            var config = SigningConfig();
            config.Configuration.PrivateKey = StripJwkProperty( config.Configuration.PrivateKey, "d" );

            var result = ChatSessionHelper.TryMintChurchToken( Adult(), config, _rockContext );

            Assert.AreEqual( ChatMintGate.InvalidKey, result.Gate );
            Assert.IsNull( result.ChurchToken );
            Assert.IsNull( result.ErrorMessage );
        }

        [TestMethod]
        public void TryMintChurchToken_JwkMissingKid_IsInvalidKeyWithoutExceptionText()
        {
            var config = SigningConfig();
            config.Configuration.PrivateKey = StripJwkProperty( config.Configuration.PrivateKey, "kid" );
            config.Configuration.Kid = null;

            var result = ChatSessionHelper.TryMintChurchToken( Adult(), config, _rockContext );

            Assert.AreEqual( ChatMintGate.InvalidKey, result.Gate );
            Assert.IsNull( result.ChurchToken );
            Assert.IsNull( result.ErrorMessage );
        }

        [TestMethod]
        public void TryMintChurchToken_JwkNotEcP256_IsInvalidKeyWithoutExceptionText()
        {
            var config = SigningConfig();
            config.Configuration.PrivateKey = SetJwkProperty( config.Configuration.PrivateKey, "kty", "RSA" );

            var result = ChatSessionHelper.TryMintChurchToken( Adult(), config, _rockContext );

            Assert.AreEqual( ChatMintGate.InvalidKey, result.Gate );
            Assert.IsNull( result.ChurchToken );
            Assert.IsNull( result.ErrorMessage );
        }

        [TestMethod]
        public void TryMintSyncToken_ValidConfig_SignsSyncScopeWithTenantAndKid()
        {
            var config = SigningConfig();

            var result = ChatSessionHelper.TryMintSyncToken( config );

            Assert.AreEqual( ChatMintGate.Ok, result.Gate );
            Assert.IsFalse( string.IsNullOrWhiteSpace( result.ChurchToken ) );
            Assert.AreEqual( config.Configuration.TenantId, result.TenantId );
            Assert.AreEqual( Kid, result.Kid );

            var token = new JwtSecurityTokenHandler().ReadJwtToken( result.ChurchToken );
            Assert.AreEqual( "sync", token.Payload["scp"].ToString() );
            Assert.AreEqual( config.Configuration.TenantId.ToString(), token.Payload["tid"].ToString() );
            Assert.AreEqual( Kid, token.Header.Kid );
            Assert.IsTrue( token.Payload.ContainsKey( "exp" ), "a church token always expires" );
        }

        [TestMethod]
        public void TryMintSyncToken_ValidConfig_NamesTheChurchAsItsSubject()
        {
            // The platform exchanges a sync token exactly as it exchanges a person's, and refuses
            // one with no subject. No person stands behind a sync, so the church itself is the
            // subject; nothing on the platform reads it, because every sync function takes the
            // church from the tenant claim and every person function refuses the sync scope.
            var config = SigningConfig();

            var result = ChatSessionHelper.TryMintSyncToken( config );

            var token = new JwtSecurityTokenHandler().ReadJwtToken( result.ChurchToken );
            Assert.AreEqual( config.Configuration.TenantId.ToString(), token.Subject );
        }

        [TestMethod]
        public void TryMintChurchToken_ValidPerson_CarriesRockVersion()
        {
            // The platform tells an outdated Rock to update from this claim. It is advisory only,
            // so the test pins what is signed rather than how the platform reads it.
            var result = ChatSessionHelper.TryMintChurchToken( Adult(), SigningConfig(), _rockContext );

            var token = new JwtSecurityTokenHandler().ReadJwtToken( result.ChurchToken );
            Assert.IsTrue( token.Payload.ContainsKey( "cv" ), "a person token carries the Rock version" );
            Assert.AreEqual( global::Rock.VersionInfo.VersionInfo.GetRockSemanticVersionNumber(), token.Payload["cv"].ToString() );
        }

        [TestMethod]
        public void TryMintSyncToken_ValidConfig_CarriesRockVersion()
        {
            var result = ChatSessionHelper.TryMintSyncToken( SigningConfig() );

            var token = new JwtSecurityTokenHandler().ReadJwtToken( result.ChurchToken );
            Assert.IsTrue( token.Payload.ContainsKey( "cv" ), "a sync token carries the Rock version" );
            Assert.AreEqual( global::Rock.VersionInfo.VersionInfo.GetRockSemanticVersionNumber(), token.Payload["cv"].ToString() );
        }

        /// <summary>
        /// The platform refuses a session signed before chat was last closed by this number, and only
        /// takes it as a JSON number.
        /// </summary>
        [TestMethod]
        public void TryMintChurchToken_AfterAClosing_NamesItAsAJsonNumber()
        {
            var config = SigningConfig();
            config.Configuration.DoorEpoch = 3;

            var payload = SignedPayload( ChatSessionHelper.TryMintChurchToken( Adult(), config, _rockContext ).ChurchToken );

            Assert.AreEqual( JTokenType.Integer, payload["ep"]?.Type );
            Assert.AreEqual( 3, payload["ep"].Value<long>() );
        }

        [TestMethod]
        public void TryMintChurchToken_NeverClosed_NamesNoClosing()
        {
            Assert.IsNull( SignedPayload( ChatSessionHelper.TryMintChurchToken( Adult(), SigningConfig(), _rockContext ).ChurchToken ).Property( "ep" ) );
        }

        [TestMethod]
        public void TryMintSyncToken_AfterAClosing_NamesNone()
        {
            // Rock's own calls go on while chat is closed.
            var config = SigningConfig();
            config.Configuration.DoorEpoch = 3;

            Assert.IsNull( SignedPayload( ChatSessionHelper.TryMintSyncToken( config ).ChurchToken ).Property( "ep" ) );
        }

        [TestMethod]
        public void TryMintChurchToken_GifsEnabled_CarriesGifsAsAJsonBoolean()
        {
            // The platform turns GIFs on only for the JSON value true, never the text "true", so
            // the test reads the signed bytes rather than a parsed claim that would hide the type.
            var config = SigningConfig();
            config.Configuration.AreGifsEnabled = true;

            var result = ChatSessionHelper.TryMintChurchToken( Adult(), config, _rockContext );

            var payload = SignedPayload( result.ChurchToken );
            Assert.AreEqual( JTokenType.Boolean, payload["gifs"]?.Type, "a person token of a church with GIFs on says so as a JSON boolean" );
            Assert.IsTrue( payload["gifs"].Value<bool>() );
        }

        [TestMethod]
        public void MintToken_GifsEnabled_CarriesGifsForTheWebAndMobileMint()
        {
            // The web block and the mobile API both mint through this call.
            var config = SigningConfig();
            config.Configuration.AreGifsEnabled = true;

            var bag = ChatSessionHelper.MintToken( Adult(), config, _rockContext );

            var payload = SignedPayload( bag.ChurchToken );
            Assert.AreEqual( JTokenType.Boolean, payload["gifs"]?.Type );
            Assert.IsTrue( payload["gifs"].Value<bool>() );
        }

        [TestMethod]
        public void TryMintChurchToken_GifsOff_CarriesNoGifs()
        {
            // Absent is off, which is also how a Rock too old to know the setting reads.
            var result = ChatSessionHelper.TryMintChurchToken( Adult(), SigningConfig(), _rockContext );

            Assert.IsNull( SignedPayload( result.ChurchToken ).Property( "gifs" ), "a church with GIFs off signs no gifs claim at all" );
        }

        [TestMethod]
        public void TryMintSyncToken_GifsEnabled_CarriesNoGifs()
        {
            var config = SigningConfig();
            config.Configuration.AreGifsEnabled = true;

            var result = ChatSessionHelper.TryMintSyncToken( config );

            Assert.IsNull( SignedPayload( result.ChurchToken ).Property( "gifs" ), "no person sends with a sync token, so it never carries the GIF switch" );
        }

        [TestMethod]
        public void TryMintChurchToken_MissedEmailOn_CarriesMissedEmailAsAJsonBoolean()
        {
            // The platform answers the switch only for the JSON value true, so the signed bytes are read.
            using ( TestHelper.CreateScopedRockApp() )
            {
                var config = SigningConfig();
                config.Configuration.IsMissedEmailEnabled = true;
                config.Configuration.ChatPageGuid = ChatPageFixture.AddChatPage();

                var payload = SignedPayload( ChatSessionHelper.TryMintChurchToken( Adult(), config, _rockContext ).ChurchToken );

                Assert.AreEqual( JTokenType.Boolean, payload["missed_email"]?.Type, "a person token of a church whose missed chat emails go out says so as a JSON boolean" );
                Assert.IsTrue( payload["missed_email"].Value<bool>() );
            }
        }

        [TestMethod]
        public void TryMintChurchToken_MissedEmailSwitchedOffOrWithNoChatPage_CarriesNoMissedEmail()
        {
            // The claim follows the one answer the job also reads, so a switch that is on with no
            // page to link to, which sends nothing, never tells a person it does.
            using ( TestHelper.CreateScopedRockApp() )
            {
                var page = ChatPageFixture.AddChatPage();

                var off = SigningConfig();
                off.Configuration.IsMissedEmailEnabled = false;
                off.Configuration.ChatPageGuid = page;

                var noPage = SigningConfig();
                noPage.Configuration.IsMissedEmailEnabled = true;

                Assert.IsNull( SignedPayload( ChatSessionHelper.TryMintChurchToken( Adult(), off, _rockContext ).ChurchToken ).Property( "missed_email" ), "switched off" );
                Assert.IsNull( SignedPayload( ChatSessionHelper.TryMintChurchToken( Adult(), noPage, _rockContext ).ChurchToken ).Property( "missed_email" ), "no chat page" );
            }
        }

        [TestMethod]
        public void TryMintSyncToken_MissedEmailOn_CarriesNoMissedEmail()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var config = SigningConfig();
                config.Configuration.IsMissedEmailEnabled = true;
                config.Configuration.ChatPageGuid = ChatPageFixture.AddChatPage();

                var result = ChatSessionHelper.TryMintSyncToken( config );

                Assert.IsNull( SignedPayload( result.ChurchToken ).Property( "missed_email" ), "a sync token is no person's, so it never carries a person's switch" );
            }
        }

        [TestMethod]
        public void TryMintChurchToken_MissedEmailSwitchUnreadable_SignsInWithNoMissedEmail()
        {
            // The switch is read from Rock's caches at every sign-in. A read that fails costs the
            // person the claim alone, which greys her switch and so fails closed for the email,
            // and never the sign-in.
            var unreachable = new Mock<IRockContextFactory>();
            unreachable.Setup( f => f.CreateRockContext() ).Throws( new InvalidOperationException( "The database cannot be reached." ) );

            using ( TestHelper.CreateScopedRockApp( services => services.AddSingleton( unreachable.Object ) ) )
            {
                var config = SigningConfig();
                config.Configuration.IsMissedEmailEnabled = true;
                config.Configuration.ChatPageGuid = Guid.NewGuid();

                var result = ChatSessionHelper.TryMintChurchToken( Adult(), config, _rockContext );

                Assert.IsNotNull( result.ChurchToken, $"sign-in failed: {result.Gate}" );
                Assert.IsNull( SignedPayload( result.ChurchToken ).Property( "missed_email" ), "a switch that could not be read is not on" );
            }
        }

        [TestMethod]
        public void TryMintChurchToken_LinkPreviewsEnabled_CarriesPreviewsAsAJsonBoolean()
        {
            // The platform reads the page a person's link names only for the JSON value true, so
            // the test reads the signed bytes rather than a parsed claim that would hide the type.
            var config = SigningConfig();
            config.Configuration.AreLinkPreviewsEnabled = true;

            var result = ChatSessionHelper.TryMintChurchToken( Adult(), config, _rockContext );

            var payload = SignedPayload( result.ChurchToken );
            Assert.AreEqual( JTokenType.Boolean, payload["previews"]?.Type, "a person token of a church with link previews on says so as a JSON boolean" );
            Assert.IsTrue( payload["previews"].Value<bool>() );
        }

        [TestMethod]
        public void MintToken_LinkPreviewsEnabled_CarriesPreviewsForTheWebAndMobileMint()
        {
            var config = SigningConfig();
            config.Configuration.AreLinkPreviewsEnabled = true;

            var bag = ChatSessionHelper.MintToken( Adult(), config, _rockContext );

            var payload = SignedPayload( bag.ChurchToken );
            Assert.AreEqual( JTokenType.Boolean, payload["previews"]?.Type );
            Assert.IsTrue( payload["previews"].Value<bool>() );
        }

        [TestMethod]
        public void TryMintChurchToken_LinkPreviewsOff_CarriesNoPreviews()
        {
            // Absent is off, which is also how a Rock too old to know the setting reads.
            var result = ChatSessionHelper.TryMintChurchToken( Adult(), SigningConfig(), _rockContext );

            Assert.IsNull( SignedPayload( result.ChurchToken ).Property( "previews" ), "a church with link previews off signs no previews claim at all" );
        }

        [TestMethod]
        public void TryMintSyncToken_LinkPreviewsEnabled_CarriesNoPreviews()
        {
            var config = SigningConfig();
            config.Configuration.AreLinkPreviewsEnabled = true;

            var result = ChatSessionHelper.TryMintSyncToken( config );

            Assert.IsNull( SignedPayload( result.ChurchToken ).Property( "previews" ), "no person sends with a sync token, so it never carries the link preview switch" );
        }

        #endregion

        #region Enrolment

        [TestMethod]
        public void EnsureEnrollment_FirstOpen_WritesExactlyOneMarkerRow()
        {
            var person = Adult();

            ChatSessionHelper.EnsureEnrollment( person, ValidConfig(), _rockContext );

            Assert.AreEqual( 1, MarkerCount( _rockContext, person.Id ) );
        }

        [TestMethod]
        public void EnsureEnrollment_SecondOpen_WritesNoAdditionalMarkerRow()
        {
            var person = Adult();

            ChatSessionHelper.EnsureEnrollment( person, ValidConfig(), _rockContext );
            ChatSessionHelper.EnsureEnrollment( person, ValidConfig(), _rockContext );

            Assert.AreEqual( 1, MarkerCount( _rockContext, person.Id ) );
        }

        [TestMethod]
        public void EnsureEnrollment_SaysOnlyTheFirstOpenEnrolled()
        {
            var person = Adult();

            // A first post as a bot pushes the poster only when it enrolled them, never on every post.
            Assert.IsTrue( ChatSessionHelper.EnsureEnrollment( person, ValidConfig(), _rockContext ).IsNewlyEnrolled, "the first open" );
            Assert.IsFalse( ChatSessionHelper.EnsureEnrollment( person, ValidConfig(), _rockContext ).IsNewlyEnrolled, "a later open" );
        }

        [TestMethod]
        public void TryMintChurchToken_CalledTwice_WritesNoMarkerRow()
        {
            var person = Adult();

            ChatSessionHelper.TryMintChurchToken( person, SigningConfig(), _rockContext );
            ChatSessionHelper.TryMintChurchToken( person, SigningConfig(), _rockContext );

            Assert.AreEqual( 0, MarkerCount( _rockContext, person.Id ) );
        }

        [TestMethod]
        public void EnsureEnrollment_FailedGate_WritesNoMarkerRow()
        {
            var person = Adult();
            person.IsDeceased = true;

            ChatSessionHelper.EnsureEnrollment( person, ValidConfig(), _rockContext );

            Assert.AreEqual( 0, MarkerCount( _rockContext, person.Id ) );
        }

        #endregion

        #region Helpers

        /// <summary>
        /// The payload segment of a signed token as the JSON it was written as.
        /// </summary>
        private static JObject SignedPayload( string token )
        {
            var segment = token.Split( '.' )[1].Replace( '-', '+' ).Replace( '_', '/' );
            segment = segment.PadRight( segment.Length + ( 4 - segment.Length % 4 ) % 4, '=' );

            return JObject.Parse( System.Text.Encoding.UTF8.GetString( Convert.FromBase64String( segment ) ) );
        }

        private static string StripJwkProperty( string jwkJson, string name )
        {
            var jwk = JObject.Parse( jwkJson );
            var match = jwk.Properties().FirstOrDefault( p =>
                string.Equals( p.Name, name, StringComparison.OrdinalIgnoreCase ) );
            match?.Remove();
            return jwk.ToString();
        }

        private static string SetJwkProperty( string jwkJson, string name, string value )
        {
            var jwk = JObject.Parse( jwkJson );
            var match = jwk.Properties().FirstOrDefault( p =>
                string.Equals( p.Name, name, StringComparison.OrdinalIgnoreCase ) );
            if ( match != null )
            {
                match.Value = value;
            }
            else
            {
                jwk[name] = value;
            }

            return jwk.ToString();
        }

        #endregion
    }
}
