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
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent.Classes.Skills.RockChatSkill;
using Rock.Model;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestAccess.Chat;

namespace Rock.AI.Agent.Tests.Skills.RockChatSkill;

public partial class RockChatSkillTests
{
    private const string NotFound = "That conversation was not found.";

    #region ListUnreadConversations

    [TestMethod]
    public async Task ListUnread_PutsDirectMessagesFirst_ThenMentions()
    {
        Say( Elders, _anna, "Ted, look", isMention: true );

        var listed = Conversations( await Skill().ListUnreadConversations() );

        CollectionAssert.AreEqual( new[] { "Anna Decker", "Elders", "Commons" }, listed.Select( c => c.Name ).ToList() );
        CollectionAssert.AreEqual( new bool?[] { false, true, false }, listed.Select( c => c.MentionsYou ).ToList() );
        Assert.AreEqual( "Elders", Conversations( await Skill().ListUnreadConversations( mentionsOnly: true ) ).Single().Name );
    }

    [TestMethod]
    public async Task ListUnread_NamesNoConversationWithAChild_NorAChildsMention()
    {
        Say( Commons, _noah, "Ted, look", isMention: true );

        var result = await Skill().ListUnreadConversations();

        Assert.IsFalse( Json( result ).Contains( "Noah" ) );
        Assert.IsFalse( Conversations( result ).Any( c => c.MentionsYou == true ) );
        Assert.AreEqual( 0, Conversations( await Skill().ListUnreadConversations( mentionsOnly: true ) ).Count );
    }

    [TestMethod]
    public async Task ListUnread_LeavesOutWhatIsReadOrBlocked()
    {
        _sidebar[0]["is_unread"] = false;
        _sidebar[2]["can_post_code"] = "authz.dm_blocked";

        Assert.AreEqual( "Elders", Conversations( await Skill().ListUnreadConversations() ).Single().Name );
    }

    [TestMethod]
    public async Task ListUnread_WithThePrivateTickOff_NamesOnlyPublicRooms()
    {
        Allow( false );

        Assert.AreEqual( "Commons", Conversations( await Skill().ListUnreadConversations() ).Single().Name );
    }

    #endregion

    #region ListMessages

    [TestMethod]
    public async Task ListMessages_GivesTheNewestPage_OldestFirst()
    {
        for ( var i = 1; i <= 5; i++ )
        {
            Say( Commons, _anna, "Message " + i );
        }

        var first = Messages( await Skill().ListMessages( Key( Commons ), limit: 2 ) );
        CollectionAssert.AreEqual( new[] { "Message 4", "Message 5" }, Texts( first ) );
        Assert.AreEqual( "Commons", first.Conversation.Name );
        Assert.AreEqual( "Anna Decker", first.Messages[0].Sender.Name );

        var second = Messages( await Skill().ListMessages( Key( Commons ), cursor: first.NextCursor, limit: 2 ) );
        CollectionAssert.AreEqual( new[] { "Message 2", "Message 3" }, Texts( second ) );

        var last = Messages( await Skill().ListMessages( Key( Commons ), cursor: second.NextCursor, limit: 2 ) );
        CollectionAssert.AreEqual( new[] { "Message 1" }, Texts( last ) );
        Assert.IsNull( last.NextCursor );
    }

    [TestMethod]
    public async Task ListMessages_FillsEveryPagePastWhatIsWithheld()
    {
        for ( var i = 0; i < 90; i++ )
        {
            Say( Commons, i % 3 == 1 ? _anna : _noah, i % 3 == 1 ? "Kept " + i : "Hidden" );
        }

        var texts = new List<string>();
        string cursor = null;
        var pages = 0;

        do
        {
            var page = Messages( await Skill().ListMessages( Key( Commons ), cursor: cursor, limit: 10 ) );
            Assert.AreEqual( 10, page.Messages.Count );
            texts.AddRange( Texts( page ) );
            cursor = page.NextCursor;
            pages++;
        }
        while ( cursor != null );

        Assert.AreEqual( 3, pages, "the last page promised another, which only withheld words could follow" );
        Assert.AreEqual( 30, texts.Distinct().Count() );
        Assert.IsFalse( texts.Contains( "Hidden" ) );
    }

    [TestMethod]
    public async Task ListMessages_StopsAfterAFixedAmountOfWork_AndCanGoOn()
    {
        Say( Commons, _anna, "Long ago" );
        for ( var i = 0; i < 320; i++ )
        {
            Say( Commons, _noah, "Hidden" );
        }

        var first = Messages( await Skill().ListMessages( Key( Commons ) ) );
        Assert.AreEqual( 0, first.Messages.Count );
        Assert.AreEqual( 6, _platform.CallsOf( "chat_get_history" ).Count );

        CollectionAssert.AreEqual( new[] { "Long ago" }, Texts( Messages( await Skill().ListMessages( Key( Commons ), cursor: first.NextCursor ) ) ) );
    }

    [TestMethod]
    public async Task ACursor_TellsNothingAndFitsOnlyItsOwnRequest()
    {
        for ( var i = 0; i < 5; i++ )
        {
            Say( Commons, _anna, "Message " + i );
        }

        var cursor = Messages( await Skill().ListMessages( Key( Commons ), limit: 2 ) ).NextCursor;
        const string refusal = "That cursor does not belong to this request. Ask again without one.";

        Assert.IsFalse( cursor.Contains( "1003" ) );
        AssertRefused( refusal, await Skill().ListMessages( Key( Commons ), cursor: ( cursor[0] == 'A' ? "B" : "A" ) + cursor.Substring( 1 ) ) );
        AssertRefused( refusal, await Skill().ListMessages( Key( Commons ), cursor: "rubbish" ) );
        AssertRefused( refusal, await Skill().ListMessages( Key( Elders ), cursor: cursor ) );
        AssertRefused( refusal, await Skill().SearchMessages( "message", cursor: cursor ) );

        _request.SetCurrentIdentity( _anna, new UserLogin { Id = 8, UserName = "anna", PersonId = _anna.Id, Person = _anna, IsConfirmed = true } );
        AssertRefused( refusal, await Skill( _anna ).ListMessages( Key( Commons ), cursor: cursor ) );
    }

    [TestMethod]
    public async Task ARoomThatMayNotBeRead_IsAnsweredAsOneThatDoesNotExist()
    {
        AssertRefused( NotFound, await Skill().ListMessages( "nonsense" ) );
        AssertRefused( NotFound, await Skill().ListMessages( Key( NoahDirect ) ) );

        _rooms.Remove( Elders );
        AssertRefused( NotFound, await Skill().ListMessages( Key( Elders ) ) );

        Allow( false );
        AssertRefused( NotFound, await Skill().ListMessages( Key( AnnaDirect ) ) );
    }

    [TestMethod]
    public async Task AThread_IsReadWithItsFirstMessage()
    {
        var root = Say( Commons, _anna, "Who comes?" );
        Say( Commons, _anna, "I do", root );
        Say( Commons, _noah, "Me too", root );

        var page = Messages( await Skill().ListMessages( Key( Commons ), root ) );

        CollectionAssert.AreEqual( new[] { "Who comes?", "I do" }, Texts( page ) );
    }

    [TestMethod]
    public async Task AThreadOfAnotherRoom_IsNotReadUnderThisOnesName()
    {
        var root = Say( NoahDirect, _anna, "Private words" );
        Say( NoahDirect, _anna, "More private words", root );

        AssertRefused( "That thread was not found in this conversation.", await Skill().ListMessages( Key( Commons ), root ) );
        AssertRefused( "That thread was not found in this conversation.", await Skill().ListMessages( Key( Commons ), long.MaxValue ) );
        Assert.AreEqual( 0, _platform.CallsOf( "chat_get_thread_history" ).Count );
    }

    [TestMethod]
    public async Task ListMessages_MarksWhatIsUnread_AndNeverThePersonsOwn()
    {
        Say( Commons, _anna, "Read" );
        var unread = Say( Commons, _noah, "Hidden" );
        Say( Commons, _anna, "New" );
        Say( Commons, _me, "Mine" );
        _platform.On( "chat_get_history", a => new JObject { ["messages"] = new JArray( _rooms[Commons] ), ["has_more"] = false, ["first_unread_id"] = unread } );

        CollectionAssert.AreEqual( new bool?[] { false, true, false }, Messages( await Skill().ListMessages( Key( Commons ) ) ).Messages.Select( m => m.IsUnread ).ToList() );
    }

    [TestMethod]
    public async Task ListMessages_Since_StopsAtThatTime()
    {
        var noon = new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero );
        Say( Commons, _anna, "Before", at: noon.AddMinutes( -1 ) );
        Say( Commons, _anna, "At noon", at: noon );
        Say( Commons, _anna, "After", at: noon.AddMinutes( 1 ) );

        var page = Messages( await Skill().ListMessages( Key( Commons ), since: noon.UtcDateTime ) );

        CollectionAssert.AreEqual( new[] { "At noon", "After" }, Texts( page ) );
        Assert.IsNull( page.NextCursor );
    }

    [TestMethod]
    public async Task ListMessages_GivesNoMoreThanTheHourHasLeft()
    {
        for ( var i = 0; i < 5; i++ )
        {
            Say( Commons, _anna, "Message " + i );
        }

        Allow( true, 3 );

        var page = Messages( await Skill().ListMessages( Key( Commons ) ) );
        Assert.AreEqual( 3, page.Messages.Count );
        Assert.IsNotNull( page.NextCursor );
    }

    [TestMethod]
    [DataRow( 0 )]
    [DataRow( -1 )]
    [DataRow( 51 )]
    [DataRow( 1000000 )]
    public async Task ALimitOutOfBounds_IsRefusedInPlainWords( int limit )
    {
        AssertRefused( "The limit is from 1 to 50.", await Skill().ListMessages( Key( Commons ), limit: limit ) );
        AssertRefused( "The limit is from 1 to 50.", await Skill().SearchMessages( "hello", limit: limit ) );
    }

    #endregion

    #region Support for reading

    private static List<ChatConversationResult> Conversations( AgentToolResult result )
    {
        AssertSuccess( result );
        return ( ( ChatConversationListResult ) result.GetContent() ).Conversations;
    }

    private static ChatMessageListResult Messages( AgentToolResult result )
    {
        AssertSuccess( result );
        return ( ChatMessageListResult ) result.GetContent();
    }

    private static List<string> Texts( ChatMessageListResult page )
    {
        return page.Messages.Select( m => m.Text ).ToList();
    }

    #endregion
}
