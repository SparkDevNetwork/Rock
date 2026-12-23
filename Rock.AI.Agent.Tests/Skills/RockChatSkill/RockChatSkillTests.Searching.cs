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
using Rock.Tests.Shared.TestAccess.AI.Agent;

namespace Rock.AI.Agent.Tests.Skills.RockChatSkill;

public partial class RockChatSkillTests
{
    #region SearchMessages

    [TestMethod]
    public async Task SearchMessages_NamesTheConversationOfEach()
    {
        Say( Commons, _anna, "Potluck on Friday" );
        Say( AnnaDirect, _anna, "Bring a potluck dish" );

        var found = Messages( await Skill().SearchMessages( "potluck" ) );

        CollectionAssert.AreEqual( new[] { "Anna Decker", "Commons" }, found.Messages.Select( m => m.Conversation.Name ).ToList() );
    }

    [TestMethod]
    public async Task SearchMessages_ForWhatIsWithheld_AnswersAsForWhatNobodyWrote()
    {
        Say( Commons, _noah, "submarine" );
        Say( NoahDirect, _anna, "submarine" );

        Assert.AreEqual( Json( await Skill().SearchMessages( "zeppelin" ) ), Json( await Skill().SearchMessages( "submarine" ) ) );
    }

    [TestMethod]
    public async Task SearchMessages_FromSomeoneWithheld_AnswersAsForNobody()
    {
        Say( Commons, _noah, "hello" );
        Say( Commons, _anna, "hello" );
        var unknownAge = SeedPerson( "Ursula", null );
        Say( Commons, unknownAge, "hello" );

        var nobody = Json( await Skill().SearchMessages( "hello", personIdKey: "nobody" ) );

        Assert.AreEqual( nobody, Json( await Skill().SearchMessages( "hello", personIdKey: Key( _noah ) ) ) );
        Assert.AreEqual( nobody, Json( await Skill().SearchMessages( "hello", personIdKey: Key( unknownAge ) ) ) );
        Assert.AreEqual( 1, Messages( await Skill().SearchMessages( "hello", personIdKey: Key( _anna ) ) ).Messages.Count );
    }

    [TestMethod]
    public async Task SearchMessages_PagesWithoutSkippingOrRepeating()
    {
        for ( var i = 0; i < 130; i++ )
        {
            Say( Commons, i % 2 == 0 ? _anna : _noah, "hello " + i );
        }

        var texts = new List<string>();
        string cursor = null;

        do
        {
            var page = Messages( await Skill().SearchMessages( "hello", cursor: cursor, limit: 20 ) );
            texts.AddRange( Texts( page ) );
            cursor = page.NextCursor;
        }
        while ( cursor != null );

        CollectionAssert.AreEqual( Enumerable.Range( 0, 130 ).Where( i => i % 2 == 0 ).Reverse().Select( i => "hello " + i ).ToList(), texts );
    }

    [TestMethod]
    public async Task SearchMessages_WithThePrivateTickOff_FindsOnlyPublicWords()
    {
        Allow( false );
        Say( Commons, _anna, "hello public" );
        Say( Elders, _anna, "hello elders" );
        Say( AnnaDirect, _anna, "hello direct" );

        CollectionAssert.AreEqual( new[] { "hello public" }, Texts( Messages( await Skill().SearchMessages( "hello" ) ) ) );
        AssertRefused( NotFound, await Skill().SearchMessages( "hello", conversationIdKey: Key( Elders ) ) );
    }

    [TestMethod]
    [DataRow( null )]
    [DataRow( "" )]
    [DataRow( "a" )]
    [DataRow( "\u200B\u200B\u200B" )]
    [DataRow( "one two three four five six seven eight nine" )]
    public async Task ASearchThePlatformWouldNotTake_IsRefusedInPlainWords( string query )
    {
        AssertRefused( "Search for 2 to 200 characters and up to 8 words.", await Skill().SearchMessages( query ) );
        Assert.AreEqual( 0, _platform.CallsOf( "chat_search_messages" ).Count );
    }

    [TestMethod]
    public async Task ASearchThatEndsBeforeItStarts_IsToldTheDatesAreWrong()
    {
        var noon = new DateTime( 2026, 12, 20, 12, 0, 0 );
        const string refusal = "The dates are wrong: since must be earlier than until.";

        AssertRefused( refusal, await Skill().SearchMessages( "hello", since: noon, until: noon ) );
        AssertRefused( refusal, await Skill().SearchMessages( mentionsMe: true, since: noon.AddDays( 1 ), until: noon ) );
        AssertSuccess( await Skill().SearchMessages( "hello", since: noon, until: noon.AddMinutes( 1 ) ) );
    }

    [TestMethod]
    public async Task ASearchOf200000Letters_IsRefusedInPlainWords()
    {
        AssertRefused( "Search for 2 to 200 characters and up to 8 words.", await Skill().SearchMessages( new string( 'a', 200000 ) ) );
    }

    [TestMethod]
    public async Task Mentions_AreListedWithoutAChilds()
    {
        Say( Commons, _anna, "Ted, one", isMention: true );
        Say( Commons, _noah, "Ted, hidden", isMention: true );
        Say( Elders, _anna, "Ted, two", isMention: true );
        Say( Commons, _anna, "Not for him" );

        CollectionAssert.AreEqual( new[] { "Ted, two", "Ted, one" }, Texts( Messages( await Skill().SearchMessages( mentionsMe: true ) ) ) );
        CollectionAssert.AreEqual( new[] { "Ted, two" }, Texts( Messages( await Skill().SearchMessages( mentionsMe: true, limit: 1 ) ) ) );
        AssertRefused( "Search for words or list mentions, not both at once.", await Skill().SearchMessages( "hello", mentionsMe: true ) );
    }

    #endregion

    #region SearchConversations

    [TestMethod]
    public async Task SearchConversations_FindsRoomsAndPeopleByPartOfAName()
    {
        var result = await Skill().SearchConversations( "ann" );

        Assert.AreEqual( "Anna Decker", Conversations( result ).Single().Name );
        var person = ( ( ChatConversationListResult ) result.GetContent() ).People.Single();
        Assert.AreEqual( Key( _anna ), person.IdKey );
        Assert.AreEqual( "Commons", Conversations( await Skill().SearchConversations( "COMM" ) ).Single().Name );
    }

    [TestMethod]
    public async Task SearchConversations_ForAChild_AnswersAsForNobody()
    {
        Assert.AreEqual( Json( await Skill().SearchConversations( "Zebedee" ) ), Json( await Skill().SearchConversations( "Noah" ) ) );
    }

    [TestMethod]
    public async Task SearchConversations_WithNoName_ListsThePersonsOwn()
    {
        var result = await Skill().SearchConversations();

        CollectionAssert.AreEquivalent( new[] { "Commons", "Elders", "Anna Decker" }, Conversations( result ).Select( c => c.Name ).ToList() );
        Assert.AreEqual( 0, _platform.CallsOf( "chat_search_people" ).Count );
    }

    [TestMethod]
    public async Task SearchConversations_FindsAPublicRoomThePersonHasNotJoined()
    {
        var garden = Guid.NewGuid();
        SeedRoom( 9, garden, "Garden", ChannelTypeId, true );
        _platform.On( "chat_list_directory", a => new JObject { ["channels"] = new JArray( new JObject { ["channel_id"] = garden.ToString(), ["name"] = "Garden" } ) } );

        Assert.AreEqual( "Garden", Conversations( await Skill().SearchConversations( "gard" ) ).Single().Name );

        // A full page of the church's channels is not all of them.
        const string more = "There may be more channels of that name.";
        Assert.IsFalse( Json( await Skill().SearchConversations( "gard" ) ).Contains( more ) );
        _platform.On( "chat_list_directory", a => new JObject { ["channels"] = new JArray( Enumerable.Range( 0, 100 ).Select( i => new JObject { ["channel_id"] = Guid.NewGuid().ToString() } ) ) } );
        StringAssert.Contains( Json( await Skill().SearchConversations( "gard" ) ), more );
    }

    [TestMethod]
    public async Task SearchConversations_WithThePrivateTickOff_NamesNoPrivateRoom()
    {
        Allow( false );

        Assert.AreEqual( "Commons", Conversations( await Skill().SearchConversations() ).Single().Name );
        Assert.AreEqual( 0, Conversations( await Skill().SearchConversations( "Elders" ) ).Count );
    }

    #endregion
}
