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
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Data;
using Rock.Enums.Communication.Chat;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Communication.Chat.Platform.Session;

namespace Rock.Tests.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// What the chat block answers about a person's own AI: only their own switches, activity and
    /// prepared message, however the request is shaped.
    /// </summary>
    [TestClass]
    public class ChatAiDoorHelperTests
    {
        private const int AliasId = 100;
        private const int OtherAliasId = 200;
        private const string Root = "https://church.example/";

        private static readonly Guid _aliasGuid = new Guid( "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa" );
        private static readonly Guid _otherAliasGuid = new Guid( "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb" );

        private RockContext _rockContext;
        private Person _person;
        private ChatPlatformConfiguration _configuration;
        private Func<ChatAiWaitingMessage, ChatRoomAudience> _audience;

        [TestInitialize]
        public void TestInitialize()
        {
            _rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            _rockContext.Set<PersonAlias>().Add( new PersonAlias { Id = AliasId, Guid = _aliasGuid, PersonId = ChatSessionFixture.PersonId } );
            _rockContext.Set<PersonAlias>().Add( new PersonAlias { Id = OtherAliasId, Guid = _otherAliasGuid, PersonId = 20 } );

            _person = ChatSessionFixture.Adult();
            _person.PrimaryAliasId = AliasId;
            _configuration = ChatSessionFixture.ValidConfig().Configuration;
            _configuration.IsAiConnectionAllowed = true;
            _audience = m => new ChatRoomAudience { Name = "Staff", Text = "2 members can read it." };
        }

        #region Settings

        [TestMethod]
        public void SaveSetting_TurnsItOn_ForThePersonAlone()
        {
            var answer = Save( "enabled", true );

            Assert.AreEqual( "ok", answer.Code );
            Assert.AreEqual( "on", answer.Settings.State );
            Assert.IsFalse( answer.Settings.IsPrivateAllowed, "private conversations start off" );
            Assert.AreEqual( "https://church.example/api/v2/mcp/rock-chat", answer.Settings.ServerAddress );
            Assert.AreEqual( AliasId, _rockContext.Set<ChatAiPermission>().Single().PersonAliasId );
        }

        [TestMethod]
        public void SaveSetting_OnAPageShowingSomeoneElse_WritesNothing()
        {
            var answer = ChatAiDoorHelper.SaveSetting( _person, _otherAliasGuid, "enabled", true, _configuration, Root, _rockContext );

            Assert.AreEqual( "door.not_allowed", answer.Code );
            Assert.IsNull( answer.Settings );
            Assert.IsFalse( _rockContext.Set<ChatAiPermission>().Any() );
        }

        [TestMethod]
        public void SaveSetting_ByAMinor_IsRefused()
        {
            _person.BirthYear = RockDateTime.Now.Year - 15;

            var answer = Save( "enabled", true );

            Assert.AreEqual( "ai.minor", answer.Code );
            Assert.AreEqual( "hidden", answer.Settings.State );
            Assert.IsFalse( _rockContext.Set<ChatAiPermission>().Any() );
        }

        [TestMethod]
        public void SaveSetting_WhileTheChurchHasItOff_IsRefused_ButTurningOffIsNot()
        {
            Save( "enabled", true );
            _configuration.IsAiConnectionAllowed = false;

            Assert.AreEqual( "ai.church_off", Save( "private_conversations", true ).Code );
            Assert.AreEqual( "ok", Save( "enabled", false ).Code );
            Assert.IsFalse( _rockContext.Set<ChatAiPermission>().Single().IsEnabled );
        }

        [TestMethod]
        public void SaveSetting_PrivateConversations_NeedsTheMainSwitchFirst()
        {
            Assert.AreEqual( "ai.person_off", Save( "private_conversations", true ).Code );

            Save( "enabled", true );

            Assert.IsTrue( Save( "private_conversations", true ).Settings.IsPrivateAllowed );
        }

        [TestMethod]
        public void SaveSetting_UnknownName_IsRefused()
        {
            Assert.AreEqual( "door.bad_request", Save( "anything", true ).Code );
        }

        [TestMethod]
        public void SaveSetting_Off_DeletesWhatWasPrepared()
        {
            Save( "enabled", true );
            AddMessage( isOpened: true );
            AddMessage( isOpened: false );

            Save( "enabled", false );

            Assert.IsFalse( _rockContext.Set<ChatAiWaitingMessage>().Any() );
        }

        [TestMethod]
        public void DisconnectApp_EndsOnlyThePersonsOwn()
        {
            Save( "enabled", true );
            var mine = AddApp( 11, AliasId );
            var theirs = AddApp( 12, OtherAliasId );

            ChatAiDoorHelper.DisconnectApp( _person, _aliasGuid, theirs.IdKey, _configuration, Root, _rockContext );
            Assert.IsNull( theirs.DisconnectedDateTime, "another person's app was disconnected" );

            var answer = ChatAiDoorHelper.DisconnectApp( _person, _aliasGuid, mine.IdKey, _configuration, Root, _rockContext );

            Assert.IsNotNull( mine.DisconnectedDateTime );
            Assert.AreEqual( 0, answer.Settings.Apps.Count );
        }

        #endregion Settings

        #region Activity

        [TestMethod]
        public void ListActivity_ListsThePersonsOwn_NewestFirst_ForNinetyDays()
        {
            AddActivity( 1, AliasId, RockDateTime.Now.AddDays( -91 ) );
            AddActivity( 2, AliasId, RockDateTime.Now.AddDays( -1 ) );
            AddActivity( 3, OtherAliasId, RockDateTime.Now );
            AddActivity( 4, AliasId, RockDateTime.Now );

            var answer = ChatAiDoorHelper.ListActivity( _person, _aliasGuid, null, _configuration, _rockContext );

            CollectionAssert.AreEqual( new[] { "app 4", "app 2" }, answer.Items.Select( i => i.AppName ).ToArray() );
            Assert.IsFalse( answer.HasMore );
        }

        [TestMethod]
        public void ListActivity_GivesTheNextPageAfterARow_AndNothingAfterAKeyThatNamesNone()
        {
            for ( var id = 1; id <= 60; id++ )
            {
                AddActivity( id, AliasId, RockDateTime.Now );
            }

            var first = ChatAiDoorHelper.ListActivity( _person, _aliasGuid, null, _configuration, _rockContext );
            var second = ChatAiDoorHelper.ListActivity( _person, _aliasGuid, first.Items.Last().IdKey, _configuration, _rockContext );
            var none = ChatAiDoorHelper.ListActivity( _person, _aliasGuid, "nonsense", _configuration, _rockContext );

            Assert.AreEqual( 50, first.Items.Count );
            Assert.IsTrue( first.HasMore );
            Assert.AreEqual( 10, second.Items.Count );
            Assert.IsFalse( second.HasMore );
            Assert.AreEqual( 0, none.Items.Count );
        }

        #endregion Activity

        #region The prepared message

        [TestMethod]
        public void GetWaiting_DescribesTheMessage_WithoutItsWords()
        {
            Save( "enabled", true );
            var message = AddMessage( isOpened: false );

            var answer = GetWaiting();

            Assert.AreEqual( "ok", answer.Code );
            Assert.IsNull( answer.Opened );
            Assert.AreEqual( message.Guid, answer.Waiting.MessageGuid );
            Assert.AreEqual( "Staff", answer.Waiting.ConversationName );
            Assert.AreEqual( "2 members can read it.", answer.Waiting.AudienceText );
            Assert.IsNull( answer.Waiting.Text, "the words cross only once it is opened" );
            Assert.IsNotNull( answer.Waiting.ExpiresDateTime );
        }

        [TestMethod]
        public void GetWaiting_NeverGivesAnotherPersons()
        {
            Save( "enabled", true );
            AddMessage( isOpened: false, aliasId: OtherAliasId );

            Assert.IsNull( GetWaiting().Waiting );
            Assert.AreEqual( "door.not_allowed", ChatAiDoorHelper.GetWaiting( _person, _otherAliasGuid, _configuration, _audience, _rockContext ).Code );
        }

        [TestMethod]
        public void GetWaiting_DeletesAnExpiredOne_AndRecordsIt()
        {
            Save( "enabled", true );
            var message = AddMessage( isOpened: false, expiresInMinutes: -1 );
            var activity = AddActivity( 1, AliasId, RockDateTime.Now );
            activity.WaitingMessageGuid = message.Guid;

            Assert.IsNull( GetWaiting().Waiting );
            Assert.IsFalse( _rockContext.Set<ChatAiWaitingMessage>().Any() );
            Assert.AreEqual( ChatAiActivityOutcome.Expired, activity.Outcome );
        }

        [TestMethod]
        public void GetWaiting_DropsOneForARoomThePersonCanNoLongerRead()
        {
            Save( "enabled", true );
            AddMessage( isOpened: true );
            _audience = m => null;

            Assert.IsNull( GetWaiting().Opened );
            Assert.IsFalse( _rockContext.Set<ChatAiWaitingMessage>().Any() );
        }

        [TestMethod]
        public void OpenMessage_GivesTheWords_AndItNeverExpiresAfter()
        {
            Save( "enabled", true );
            var message = AddMessage( isOpened: false );

            var answer = Open( message.Guid );

            Assert.AreEqual( "ok", answer.Code );
            Assert.AreEqual( "See you Friday.", answer.Opened.Text );
            Assert.IsNull( answer.Opened.ExpiresDateTime );

            message.ExpiresDateTime = RockDateTime.Now.AddDays( -1 );
            Assert.AreEqual( "See you Friday.", GetWaiting().Opened.Text );
            Assert.AreEqual( "ok", Open( message.Guid ).Code, "a second window opens the same message" );
        }

        [TestMethod]
        public void OpenMessage_WhileAnotherIsOpen_LeavesBothAsTheyAre()
        {
            Save( "enabled", true );
            var opened = AddMessage( isOpened: true );
            var newer = AddMessage( isOpened: false );

            var answer = Open( newer.Guid );

            Assert.AreEqual( "ai.finish_first", answer.Code );
            Assert.AreEqual( opened.Guid, answer.Opened.MessageGuid );
            Assert.AreEqual( newer.Guid, answer.Waiting.MessageGuid );
            Assert.IsFalse( newer.IsOpened );
        }

        [TestMethod]
        public void OpenMessage_ExpiredOrUnknownOrAnotherPersons_IsGone()
        {
            Save( "enabled", true );
            var expired = AddMessage( isOpened: false, expiresInMinutes: -1 );
            var theirs = AddMessage( isOpened: false, aliasId: OtherAliasId );

            Assert.AreEqual( "ai.message_gone", Open( expired.Guid ).Code );
            Assert.AreEqual( "ai.message_gone", Open( theirs.Guid ).Code );
            Assert.AreEqual( "ai.message_gone", Open( Guid.NewGuid() ).Code );
            Assert.IsFalse( theirs.IsOpened );
        }

        [TestMethod]
        [DataRow( true, ChatAiActivityOutcome.Sent )]
        [DataRow( false, ChatAiActivityOutcome.Discarded )]
        public void FinishMessage_DeletesIt_RecordsWhich_AndMayBeRepeated( bool isSent, ChatAiActivityOutcome outcome )
        {
            Save( "enabled", true );
            var message = AddMessage( isOpened: true );
            var activity = AddActivity( 1, AliasId, RockDateTime.Now );
            activity.WaitingMessageGuid = message.Guid;

            Assert.AreEqual( "ok", Finish( message.Guid, isSent ).Code );
            Assert.IsFalse( _rockContext.Set<ChatAiWaitingMessage>().Any() );
            Assert.AreEqual( outcome, activity.Outcome );
            Assert.AreEqual( "ok", Finish( message.Guid, isSent ).Code );
        }

        [TestMethod]
        public void FinishMessage_NeverDeletesAnotherPersons_ButWorksOnceItIsTurnedOff()
        {
            var theirs = AddMessage( isOpened: true, aliasId: OtherAliasId );
            var mine = AddMessage( isOpened: true );

            Finish( theirs.Guid, false );
            Finish( mine.Guid, true );

            Assert.AreEqual( theirs.Guid, _rockContext.Set<ChatAiWaitingMessage>().Single().Guid );
        }

        [TestMethod]
        public void TheKeptWords_AreEncrypted()
        {
            var kept = ChatAiDoorHelper.EncryptText( "See you Friday." );

            Assert.IsFalse( kept.Contains( "Friday" ) );
        }

        #endregion The prepared message

        #region Who may ask

        [TestMethod]
        [DataRow( "same-origin", null, true )]
        [DataRow( "cross-site", null, false )]
        [DataRow( "same-site", null, false )]
        [DataRow( "cross-site", "https://church.example", false )]
        [DataRow( null, "https://church.example", true )]
        [DataRow( null, "https://evil.example", false )]
        [DataRow( null, "null", false )]
        [DataRow( null, null, true )]
        public void IsFromOwnPage_RefusesWhatAnotherSiteSends( string site, string origin, bool isOwn )
        {
            var request = new Mock<RockRequestContext>();
            request.Setup( r => r.RequestUri ).Returns( new Uri( "https://church.example/chat" ) );
            request.Setup( r => r.GetHeader( "Sec-Fetch-Site" ) ).Returns( site == null ? new string[0] : new[] { site } );
            request.Setup( r => r.GetHeader( "Origin" ) ).Returns( origin == null ? new string[0] : new[] { origin } );

            Assert.AreEqual( isOwn, ChatAiDoorHelper.IsFromOwnPage( request.Object ) );
        }

        [TestMethod]
        [DataRow( typeof( ChatAiPermission ) )]
        [DataRow( typeof( ChatAiActivity ) )]
        [DataRow( typeof( ChatAiWaitingMessage ) )]
        public void TheTables_HaveNoGeneratedRestEndpoint( Type model )
        {
            Assert.IsNull( model.GetCustomAttribute<CodeGenerateRestAttribute>() );

            var controllers = typeof( Rock.Rest.ApiControllerBase ).Assembly.GetTypes()
                .Where( t => t.BaseType != null && t.BaseType.IsGenericType && t.BaseType.GetGenericArguments().Contains( model ) );

            Assert.IsFalse( controllers.Any() );
        }

        #endregion Who may ask

        #region Helpers

        private Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatAiSettingsResultBag Save( string setting, bool value )
        {
            return ChatAiDoorHelper.SaveSetting( _person, _aliasGuid, setting, value, _configuration, Root, _rockContext );
        }

        private Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatAiWaitingResultBag GetWaiting()
        {
            return ChatAiDoorHelper.GetWaiting( _person, _aliasGuid, _configuration, _audience, _rockContext );
        }

        private Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatAiWaitingResultBag Open( Guid messageGuid )
        {
            return ChatAiDoorHelper.OpenMessage( _person, _aliasGuid, messageGuid, _configuration, _audience, _rockContext );
        }

        private Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatAiWaitingResultBag Finish( Guid messageGuid, bool isSent )
        {
            return ChatAiDoorHelper.FinishMessage( _person, _aliasGuid, messageGuid, isSent, _configuration, _audience, _rockContext );
        }

        private ChatAiWaitingMessage AddMessage( bool isOpened, int aliasId = AliasId, int expiresInMinutes = 10 )
        {
            var message = new ChatAiWaitingMessage
            {
                Id = _rockContext.Set<ChatAiWaitingMessage>().Count() + 1,
                Guid = Guid.NewGuid(),
                PersonAliasId = aliasId,
                IsOpened = isOpened,
                ChannelGuid = Guid.NewGuid(),
                EncryptedText = ChatAiDoorHelper.EncryptText( "See you Friday." ),
                AppName = "Claude Code",
                PreparedDateTime = RockDateTime.Now,
                ExpiresDateTime = RockDateTime.Now.AddMinutes( expiresInMinutes )
            };

            _rockContext.Set<ChatAiWaitingMessage>().Add( message );
            return message;
        }

        private ChatAiActivity AddActivity( int id, int aliasId, DateTime when )
        {
            var activity = new ChatAiActivity { Id = id, PersonAliasId = aliasId, ActivityDateTime = when, AppName = "app " + id, Outcome = ChatAiActivityOutcome.Waiting };
            _rockContext.Set<ChatAiActivity>().Add( activity );
            return activity;
        }

        private ChatAiPermission AddApp( int id, int aliasId )
        {
            var app = new ChatAiPermission { Id = id, PersonAliasId = aliasId, ClientId = "https://claude.ai/app", AppName = "Claude Code", ConsentDateTime = RockDateTime.Now };
            _rockContext.Set<ChatAiPermission>().Add( app );
            return app;
        }

        #endregion Helpers
    }
}
