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
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent.Mcp;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Communication.Chat.Platform.Session;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestAccess.Chat;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web.Cache;
using Rock.Web.Cache.Entities;

namespace Rock.Tests.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Who may let their own AI use chat: only at a church that allows it, only a person known to be
    /// an adult, only by the two ways of signing in that are allowed, and only where the platform
    /// then says yes.
    /// </summary>
    [TestClass]
    public class ChatAiAccessTests
    {
        private static readonly Guid AgentGuid = new Guid( "5b0c4a52-3a0d-4a37-9a53-111111111111" );

        private static readonly Guid AssistantGuid = ChatAssistantSessionHelper.AgentGuid.AsGuid();

        private TestHelper.RockAppScope _scope;

        private RockContext _rockContext;
        private Person _person;
        private UserLogin _login;
        private ChatPlatformConfiguration _configuration;
        private DateTime _consent;

        [TestInitialize]
        public void TestInitialize()
        {
            _scope = TestHelper.CreateScopedRockApp();
            _rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            _person = ChatSessionFixture.Adult();
            _login = new UserLogin { Id = 7, UserName = "ted.decker", PersonId = _person.Id, Person = _person, IsConfirmed = true };
            _configuration = ChatSessionFixture.ValidConfig().Configuration;
            _configuration.IsAiConnectionAllowed = true;
            _consent = RockDateTime.Now.AddDays( -1 );
        }

        [TestCleanup]
        public void TestCleanup()
        {
            _scope.Dispose();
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
            Assert.AreEqual( "ai.sign_in_unknown", ChatAiAccess.RefusePerson( null, _configuration, _rockContext ).Code );
            Assert.IsFalse( ChatAiAccess.IsKnownAdult( null ) );
        }

        [TestMethod]
        public void SomeoneChatNoLongerOpensFor_IsRefused()
        {
            ChatSessionFixture.AddBanListMember( _rockContext, _person.Id );
            Assert.AreEqual( "ai.session_refused", ChatAiAccess.RefusePerson( _person, _configuration, _rockContext )?.Code );
        }

        [TestMethod]
        public async Task SomeoneMadeInactive_IsRefusedAtTheNextCall()
        {
            var platform = Platform();
            Assert.IsTrue( ( await BeginAsync( platform, AppAgent(), TokenRequest() ) ).IsAllowed );

            _person.RecordStatusValueId = ChatSessionFixture.InactiveRecordStatusValueId;

            AssertRefused( "ai.session_refused", await BeginAsync( platform, AppAgent(), TokenRequest() ) );
            Assert.AreEqual( 1, platform.CallsOf( "chat_ai_begin_call" ).Count() );
            Assert.AreEqual( "ai.session_refused", CheckAssistant( RequestSignInKind.PageLogin, PageRequest( PersonSessionCreationSource.Component ) )?.Code );
        }

        [TestMethod]
        public async Task OnACopyOfTheChurchsRock_EveryoneIsRefused_AndThePlatformIsNeverAsked()
        {
            var platform = Platform();
            _configuration.IsOnAnotherDatabase = true;

            AssertRefused( "ai.session_refused", await BeginAsync( platform, AppAgent(), TokenRequest() ) );
            AssertRefused( "ai.session_refused", CheckAssistant( RequestSignInKind.PageLogin, PageRequest( PersonSessionCreationSource.Component ) ) );
            Assert.AreEqual( 0, platform.Calls.Count );

            var answer = await Client( platform ).CallAsync( _person, "chat_ai_begin_call", new JObject(), CancellationToken.None );
            Assert.IsFalse( answer.IsOk, "past the gate, no token is signed for the live church" );
            Assert.AreEqual( 0, platform.Calls.Count );
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void SomeoneTakenOutOfThePeopleChatIsOpenTo_IsHiddenFromItAndRefused( bool isPageChosen )
        {
            var rockContext = _scope.App.CreateRockContext();
            var page = MockBlockHelper.SeedPage( rockContext, hasParentPage: false );

            // Without a chosen page, chat is on the first page of its own site.
            if ( isPageChosen )
            {
                _configuration.ChatPageGuid = page.Guid;
            }
            else
            {
                page.Layout.Site.Guid = new Guid( "66784033-2604-45DD-B2A8-847AA31B9A9B" );
                page.Layout.Site.DefaultPageId = page.Id;
            }

            Assert.IsNull( RefuseByPage( rockContext ), "open to all" );

            rockContext.Set<Auth>().Add( new Auth
            {
                Id = 1,
                Guid = Guid.NewGuid(),
                EntityTypeId = EntityTypeCache.Get( typeof( Page ), true, rockContext ).Id,
                EntityId = page.Id,
                Order = 0,
                Action = Rock.Security.Authorization.VIEW,
                AllowOrDeny = "D",
                SpecialRole = SpecialRole.AllUsers
            } );
            Rock.Security.Authorization.Clear();

            Assert.AreEqual( "ai.session_refused", RefuseByPage( rockContext )?.Code );
            Assert.AreEqual( "hidden", ChatAiAccess.ReadPersonState( _person, _configuration, rockContext ) );
        }

        private ChatAiAccessResult RefuseByPage( RockContext rockContext )
        {
            // The page is in one context and what chat's own gates read in another.
            foreach ( var definedValue in _rockContext.Set<DefinedValue>().ToList().Where( v => !rockContext.Set<DefinedValue>().Any( o => o.Id == v.Id ) ) )
            {
                rockContext.Set<DefinedValue>().Add( definedValue );
            }

            foreach ( var group in _rockContext.Set<Group>().ToList().Where( g => !rockContext.Set<Group>().Any( o => o.Id == g.Id ) ) )
            {
                rockContext.Set<Group>().Add( group );
            }

            return ChatAiAccess.RefusePerson( _person, _configuration, rockContext );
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
        public void Assistant_OutsideItsOwnPage_IsRefused()
        {
            // What a mobile app, the login API or a plugin has: the same login, and no page or another.
            AssertUnknown( CheckAssistant( RequestSignInKind.PageLogin, PageRequest( PersonSessionCreationSource.Component, null ) ) );
            AssertUnknown( CheckAssistant( RequestSignInKind.PageLogin, PageRequest( PersonSessionCreationSource.Component, Guid.NewGuid() ) ) );
        }

        [TestMethod]
        public void Assistant_OnItsPageAsAnotherAgent_IsRefused()
        {
            var agent = Agent( AgentType.Chat, RequestSignInKind.PageLogin, AgentGuid, null, null );

            AssertUnknown( ChatAiAccess.RefuseRequest( agent, PageRequest( PersonSessionCreationSource.Component ), _configuration, _rockContext ) );
        }

        [TestMethod]
        public void Assistant_WithNoSession_IsRefused()
        {
            AssertUnknown( CheckAssistant( RequestSignInKind.PageLogin, TokenRequest() ) );
        }

        [TestMethod]
        public void APage_RunsTheAssistantOnlyForSomeoneTheGateLetsIn()
        {
            var assistant = SeedAgent( AssistantGuid );
            var request = PageRequest( PersonSessionCreationSource.Component );

            Assert.IsTrue( MayRun( assistant, request ) );
            Assert.IsFalse( MayRun( assistant, TokenRequest() ), "no sign-in chat takes" );
            Assert.IsFalse( MayRun( assistant, PageRequest( PersonSessionCreationSource.Impersonation ) ) );

            _configuration.IsAiConnectionAllowed = false;
            Assert.IsFalse( MayRun( assistant, request ), "the church's switch is off" );

            _configuration.IsAiConnectionAllowed = true;
            _person.BirthYear = RockDateTime.Now.Year - 17;
            Assert.IsFalse( MayRun( assistant, request ), "a minor" );

            Assert.IsTrue( MayRun( SeedAgent( AgentGuid ), request ), "another agent is its page's own matter" );
        }

        private bool MayRun( AIAgentCache agent, RockRequestContext request )
        {
            return ChatAiAccess.RefuseAgent( agent, request, () => _configuration, _rockContext ) == null;
        }

        [TestMethod]
        public void APage_TellsThePersonThemselvesWhyTheAssistantDoesNotRun()
        {
            var assistant = SeedAgent( AssistantGuid );

            string Reason( PersonSessionCreationSource source )
            {
                return ChatAiAccess.RefuseAgent( assistant, PageRequest( source ), () => _configuration, _rockContext )?.Message;
            }

            _configuration.IsAiConnectionAllowed = false;
            Assert.AreEqual( "Your organization does not let AI use chat.", Reason( PersonSessionCreationSource.Component ) );

            _configuration.IsAiConnectionAllowed = true;
            _person.BirthYear = RockDateTime.Now.Year - 17;
            Assert.AreEqual( "AI in chat is for people 18 and over.", Reason( PersonSessionCreationSource.Component ) );
            var asMinor = Reason( PersonSessionCreationSource.Impersonation );

            _person.BirthYear = null;
            _person.BirthMonth = null;
            _person.BirthDay = null;
            Assert.AreEqual( "Rock needs your birth date before AI can use your chat.", Reason( PersonSessionCreationSource.Component ) );
            var asUnknown = Reason( PersonSessionCreationSource.Impersonation );

            // Somebody who acts as the person learns nothing of their age.
            Assert.AreEqual( "This sign-in cannot be used for chat.", asMinor );
            Assert.AreEqual( asMinor, asUnknown );
        }

        private AIAgentCache SeedAgent( Guid guid )
        {
            var rockContext = _scope.App.CreateRockContext();
            rockContext.Set<AIAgent>().Add( new AIAgent { Id = rockContext.Set<AIAgent>().Count() + 1, Guid = guid, Name = "Agent", AgentType = AgentType.Chat, AudienceType = AudienceType.Internal } );
            AIAgentCache.Clear();

            return AIAgentCache.Get( guid, rockContext );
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

            AssertRefused( "ai.connect_again", ChatAiAccess.RefuseRequest( agent, TokenRequest(), _configuration, _rockContext ) );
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
            AssertUnknown( ChatAiAccess.RefuseRequest( Agent( AgentType.Mcp, RequestSignInKind.OAuth, AgentGuid, AgentGuid, _consent ), null, _configuration, _rockContext ) );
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

        #region The platform's half

        [TestMethod]
        public async Task Begin_ByTheAssistant_NamesNoAppAndNoConsent()
        {
            var platform = Platform();
            var room = Guid.NewGuid();

            var access = await BeginAsync( platform, AssistantAgent(), PageRequest( PersonSessionCreationSource.Component ), room );

            Assert.IsTrue( access.IsAllowed );
            Assert.IsTrue( access.IsPrivateAllowed );
            Assert.AreEqual( "call-1", access.CallId );
            Assert.AreEqual( 20, access.MaxMessages );

            var sent = platform.CallsOf( "chat_ai_begin_call" ).Single();
            Assert.AreEqual( "read_messages", ( string ) sent["p_kind"] );
            Assert.AreEqual( JTokenType.Null, sent["p_app_id"].Type );
            Assert.AreEqual( JTokenType.Null, sent["p_consented_at"].Type );
            Assert.AreEqual( "Rock's assistant", ( string ) sent["p_app_name"] );
            Assert.AreEqual( 20, ( int ) sent["p_max_messages"] );
            Assert.AreEqual( room.ToString(), ( string ) sent["p_channel_id"] );
        }

        [TestMethod]
        public async Task Begin_ByAnApp_SendsItsNameAndTheMomentOfConsent()
        {
            var platform = Platform( isPrivateAllowed: false );
            _rockContext.Set<AuthClient>().Add( new AuthClient { Id = 1, ClientId = "app", IsActive = true, Name = "Claude\u200B\nCode" } );

            var access = await BeginAsync( platform, AppAgent(), TokenRequest() );

            Assert.IsTrue( access.IsAllowed );
            Assert.IsFalse( access.IsPrivateAllowed );

            var sent = platform.CallsOf( "chat_ai_begin_call" ).Single();
            Assert.AreEqual( "app", ( string ) sent["p_app_id"] );
            Assert.AreEqual( "Claude Code", ( string ) sent["p_app_name"] );
            Assert.AreEqual( _consent.ToRockDateTimeOffset(), DateTimeOffset.Parse( ( string ) sent["p_consented_at"] ) );
        }

        [TestMethod]
        [DataRow( "Claude Code", "Claude Code" )]
        [DataRow( "Claude\u200B\\nCode", "Claude Code" )]
        [DataRow( "", "An AI app" )]
        public async Task Begin_ByAnAppThatDescribesItself_SendsTheNameTheAcceptPageShows( string name, string expected )
        {
            // Such an app has no row in Rock: its id is the address of the document that names it.
            var clientId = $"https://app.example/{Guid.NewGuid()}";
            new PrivateType( typeof( AuthClientService ) ).InvokeStatic(
                "GetAndCacheMetadataClient",
                $"{{\"client_id\":\"{clientId}\",\"client_name\":\"{name}\",\"redirect_uris\":[\"http://localhost/callback\"]}}",
                clientId );

            var platform = Platform();
            var agent = Agent( AgentType.Mcp, RequestSignInKind.OAuth, AgentGuid, AgentGuid, _consent, clientId: clientId );

            Assert.IsTrue( ( await BeginAsync( platform, agent, TokenRequest() ) ).IsAllowed );
            Assert.AreEqual( expected, ( string ) platform.CallsOf( "chat_ai_begin_call" ).Single()["p_app_name"] );
        }

        [TestMethod]
        public async Task Begin_RefusedByRock_NeverAsksThePlatform()
        {
            var platform = Platform();
            _configuration.IsAiConnectionAllowed = false;

            AssertRefused( "ai.church_off", await BeginAsync( platform, AppAgent(), TokenRequest() ) );
            Assert.AreEqual( 0, platform.Calls.Count );
        }

        [TestMethod]
        public async Task Begin_RefusedByThePlatform_PassesOnItsSentenceAndTheWait()
        {
            var platform = Platform();

            platform.On( "chat_ai_begin_call", _ => throw new FakeChatRefusal( "authz.ai_off", "Turn on Your AI in chat first." ) );
            var refusal = await BeginAsync( platform, AppAgent(), TokenRequest() );
            AssertRefused( "authz.ai_off", refusal );
            Assert.AreEqual( "Turn on Your AI in chat first.", refusal.Message );

            platform.On( "chat_ai_begin_call", _ => throw new FakeChatRefusal( "rpc.ai_too_many_calls", "That is the limit.", ( HttpStatusCode ) 429, "42" ) );
            refusal = await BeginAsync( platform, AppAgent(), TokenRequest() );
            AssertRefused( "rpc.ai_too_many_calls", refusal );
            Assert.AreEqual( "That is the limit. Try again in 42 seconds.", refusal.Message );
        }

        [TestMethod]
        public async Task Begin_WithNoAnswer_RefusesAndAsksOnce()
        {
            var platform = Platform();

            platform.On( "chat_ai_begin_call", _ => throw new HttpRequestException() );
            AssertRefused( ChatPersonClient.UnavailableCode, await BeginAsync( platform, AppAgent(), TokenRequest() ) );
            Assert.AreEqual( 1, platform.Calls.Count );
        }

        [TestMethod]
        [DataRow( "{}" )]
        [DataRow( "{\"call_id\":\"call-1\",\"max_messages\":20}" )]
        [DataRow( "{\"call_id\":\"call-1\",\"is_private_allowed\":\"true\",\"max_messages\":20}" )]
        [DataRow( "{\"is_private_allowed\":true,\"max_messages\":20}" )]
        [DataRow( "{\"call_id\":\"call-1\",\"is_private_allowed\":true}" )]
        [DataRow( "[]" )]
        public async Task Begin_WithAnAnswerThatIsNotWhole_Refuses( string answer )
        {
            var platform = Platform().On( "chat_ai_begin_call", _ => JToken.Parse( answer ) );

            AssertRefused( ChatPersonClient.UnavailableCode, await BeginAsync( platform, AppAgent(), TokenRequest() ) );
        }

        [TestMethod]
        public async Task Begin_NeverAllowsMoreThanWasAsked()
        {
            Assert.AreEqual( 3, ( await BeginAsync( Platform( maxMessages: 3 ), AppAgent(), TokenRequest() ) ).MaxMessages );
            Assert.AreEqual( 20, ( await BeginAsync( Platform( maxMessages: 900 ), AppAgent(), TokenRequest() ) ).MaxMessages );
        }

        [TestMethod]
        public async Task Finish_TellsWhatWasGiven()
        {
            var platform = Platform();

            await ChatAiAccess.FinishAsync( _person, new ChatAiAccessResult { CallId = "call-1" }, 7, false, Client( platform ), CancellationToken.None );

            var sent = platform.CallsOf( "chat_ai_finish_call" ).Single();
            Assert.AreEqual( "call-1", ( string ) sent["p_call_id"] );
            Assert.AreEqual( 7, ( int ) sent["p_message_count"] );
            Assert.IsFalse( ( bool ) sent["p_is_refused"] );
        }

        #endregion The platform's half

        [TestMethod]
        public async Task ACallThatNoLongerRan_GivesNothing()
        {
            var platform = Platform();
            var access = new ChatAiAccessResult { CallId = "call-1" };
            Assert.IsNull( await ChatAiAccess.FinishAsync( _person, access, 7, false, Client( platform ), CancellationToken.None ) );

            platform.On( "chat_ai_finish_call", _ => new JObject { ["was_running"] = false } );
            AssertRefused( "ai.call_ended", await ChatAiAccess.FinishAsync( _person, access, 7, false, Client( platform ), CancellationToken.None ) );

            // An answer that does not say is not a yes, and neither is none.
            platform.On( "chat_ai_finish_call", _ => new JObject() );
            AssertRefused( "ai.call_ended", await ChatAiAccess.FinishAsync( _person, access, 7, false, Client( platform ), CancellationToken.None ) );

            platform.On( "chat_ai_finish_call", _ => throw new FakeChatRefusal( "rpc.maintenance", "Chat is down." ) );
            AssertRefused( "rpc.maintenance", await ChatAiAccess.FinishAsync( _person, access, 7, false, Client( platform ), CancellationToken.None ) );
        }

        #region Where to find it

        [TestMethod]
        public void ServerAddress_IsTheAgentsUnderThePublicAddress()
        {
            var rockContext = _scope.App.CreateRockContext();
            Assert.IsNull( ChatAiAccess.ReadServerAddress( _person, "https://church.example/", rockContext ), "no agent" );

            var agent = new AIAgent { Id = 41, Guid = ChatAiAccess.AppAgentGuid.AsGuid(), Name = "Rock Chat Assistant", AgentType = AgentType.Mcp, AudienceType = AudienceType.Internal };
            agent.SetAdditionalSettings( new McpAgentSettings { Slug = "rock-chat" } );
            rockContext.Set<AIAgent>().Add( agent );
            AIAgentCache.Clear();

            Assert.AreEqual( "https://church.example/api/v2/mcp/rock-chat", ChatAiAccess.ReadServerAddress( _person, "https://church.example/", rockContext ) );
            Assert.IsNull( ChatAiAccess.ReadServerAddress( _person, "", rockContext ), "no public address" );
        }

        [TestMethod]
        public void AssistantUrl_IsThePagesOwn_WhereThereIsAnAssistant()
        {
            var rockContext = _scope.App.CreateRockContext();
            Assert.IsNull( ChatAiAccess.ReadAssistantUrl( _person, rockContext ), "no page" );

            var page = MockBlockHelper.SeedPage( rockContext, hasParentPage: false );
            page.Guid = ChatAssistantSessionHelper.PageGuid.AsGuid();
            PageCache.Clear();

            Assert.IsNull( ChatAiAccess.ReadAssistantUrl( _person, rockContext ), "no agent" );

            SeedAgent( AssistantGuid );
            StringAssert.EndsWith( ChatAiAccess.ReadAssistantUrl( _person, rockContext ), "/page/" + page.Id );
        }

        [TestMethod]
        public void AssistantUrl_IsEmpty_WhereTheAssistantHasNoPage()
        {
            var rockContext = _scope.App.CreateRockContext();
            SeedAgent( AssistantGuid );
            Assert.IsNotNull( AIAgentCache.Get( AssistantGuid, rockContext ) );

            var url = ChatAiAccess.ReadAssistantUrl( _person, rockContext );

            Assert.IsNull( url );
            Assert.IsNull( ChatSessionHelper.ToPublicUrl( "https://church.example/", url ), "in the phone app" );
        }

        #endregion Where to find it

        #region Support

        private static FakeChatPlatform Platform( bool isPrivateAllowed = true, int maxMessages = 20 )
        {
            return new FakeChatPlatform()
                .On( "chat_ai_begin_call", _ => new JObject { ["call_id"] = "call-1", ["is_private_allowed"] = isPrivateAllowed, ["max_messages"] = maxMessages } )
                .On( "chat_ai_finish_call", _ => new JObject { ["was_running"] = true } );
        }

        private ChatPersonClient Client( FakeChatPlatform platform )
        {
            return new ChatPersonClient( platform )
            {
                ReadConfiguration = () => _configuration,
                SignToken = ( person, configuration ) => new ChatChurchTokenBag { ChurchToken = "church-token" },
                Wait = ( duration, cancellationToken ) => Task.CompletedTask
            };
        }

        private Task<ChatAiAccessResult> BeginAsync( FakeChatPlatform platform, TestAgentRequestContext agent, RockRequestContext request, Guid? channelGuid = null )
        {
            var call = new ChatAiCall { Kind = "read_messages", MaxMessages = 20, ChannelGuid = channelGuid };

            return ChatAiAccess.BeginAsync( agent, request, call, Client( platform ), _rockContext, CancellationToken.None );
        }

        private TestAgentRequestContext AssistantAgent()
        {
            return Agent( AgentType.Chat, RequestSignInKind.PageLogin, AssistantGuid, null, null );
        }

        private TestAgentRequestContext AppAgent()
        {
            return Agent( AgentType.Mcp, RequestSignInKind.OAuth, AgentGuid, AgentGuid, _consent );
        }

        private ChatAiAccessResult CheckAssistant( RequestSignInKind kind, RockRequestContext request )
        {
            return ChatAiAccess.RefuseRequest( Agent( AgentType.Chat, kind, AssistantGuid, null, null ), request, _configuration, _rockContext );
        }

        private ChatAiAccessResult CheckApp( RequestSignInKind kind = RequestSignInKind.OAuth, AudienceType audience = AudienceType.Internal, string clientId = "app", string[] scopes = null, Guid? signInAgentGuid = null, bool isAccepted = true, RockRequestContext request = null )
        {
            var agent = Agent( AgentType.Mcp, kind, AgentGuid, signInAgentGuid ?? AgentGuid, isAccepted ? _consent : ( DateTime? ) null, audience, clientId, scopes );

            return ChatAiAccess.RefuseRequest( agent, request ?? TokenRequest(), _configuration, _rockContext );
        }

        private TestAgentRequestContext Agent( AgentType type, RequestSignInKind kind, Guid? agentGuid, Guid? signInAgentGuid, DateTime? consent, AudienceType audience = AudienceType.Internal, string clientId = "app", string[] scopes = null )
        {
            return new TestAgentRequestContext( _rockContext, _person, type, audience, agentGuid: agentGuid, signInKind: kind, clientId: clientId, scopes: scopes ?? new[] { "openid", "mcp:invoke" }, signInAgentGuid: signInAgentGuid, consentDateTime: consent );
        }

        private RockRequestContext PageRequest( PersonSessionCreationSource source )
        {
            return PageRequest( source, ChatAssistantSessionHelper.PageGuid.AsGuid() );
        }

        private RockRequestContext PageRequest( PersonSessionCreationSource source, Guid? pageGuid )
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

            if ( pageGuid.HasValue )
            {
                var pageContext = _scope.App.CreateRockContext();
                var page = MockBlockHelper.SeedPage( pageContext, hasParentPage: false );
                page.Guid = pageGuid.Value;
                request.PrepareRequestForPage( PageCache.Get( page.Id, pageContext ) );
            }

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
            Assert.AreEqual( state, ChatAiAccess.ReadPersonState( _person, _configuration, _rockContext ) );
            Assert.AreEqual( code, ChatAiAccess.RefusePerson( _person, _configuration, _rockContext )?.Code );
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
