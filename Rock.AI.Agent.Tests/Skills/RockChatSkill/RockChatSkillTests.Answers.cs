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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Enums.AI.Agent;
using Rock.Model;

namespace Rock.AI.Agent.Tests.Skills.RockChatSkill;

/// <summary>
/// That an answer holds enough to be told truthfully: what a model reads, as it is written to it.
/// </summary>
public partial class RockChatSkillTests
{
    private const string MoreToRead = "There is more. Read on with nextCursor before saying that there is nothing else.";

    #region Threads in a page

    [TestMethod]
    public async Task APage_GivesTheNewestRepliesOfAMessage_AndWhichAreNew()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        Say( Commons, _anna, "One", root );
        var read = Say( Commons, _anna, "Two", root );
        Say( Commons, _me, "Three", root );
        Say( Commons, _anna, "Four", root );
        _threadsReadTo[root] = read;

        var answer = Read( await Skill().ListMessages( Key( Commons ) ) );

        var message = answer["messages"].Single();
        CollectionAssert.AreEqual( new[] { "Two", "Three", "Four" }, Words( message["replies"] ) );
        CollectionAssert.AreEqual( new[] { false, false, true }, message["replies"].Select( r => ( bool ) r["isUnread"] ).ToList() );
        Assert.IsTrue( ( bool ) message["hasMoreReplies"] );
        Assert.IsTrue( ( bool ) message["hasReplies"] );
        StringAssert.Contains( Instructions( answer ), "Only the newest replies are given." );
    }

    [TestMethod]
    public async Task AThreadReadWhole_DoesNotSayThatOnlyItsNewestRepliesAreGiven()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        Say( Commons, _anna, "I can", root );
        _rooms[Commons][0]["repliers"] = new JArray( new JObject { ["person_alias_guid"] = _anna.PrimaryAliasGuid.ToString(), ["nick_name"] = "Anna" } );

        var answer = Read( await Skill().ListMessages( Key( Commons ), root ) );

        CollectionAssert.AreEqual( new[] { "Who can drive?", "I can" }, Words( answer["messages"] ) );
        Assert.IsNull( answer["instructions"] );
    }

    [TestMethod]
    public async Task APage_WithNoReplies_SaysNothingOfThem()
    {
        Say( Commons, _anna, "Hello" );

        var answer = Read( await Skill().ListMessages( Key( Commons ) ) );

        Assert.IsNull( answer["messages"].Single()["hasReplies"] );
        Assert.IsNull( answer["messages"].Single()["replies"] );
        Assert.IsNull( answer["instructions"] );
        Assert.AreEqual( 0, _platform.CallsOf( "chat_ai_get_threads" ).Count, "asked for threads there are not" );
    }

    [TestMethod]
    public async Task AWithheldReply_IsNeitherGivenNorHintedAt()
    {
        Say( Commons, _anna, "Who can drive?" );
        var plain = Read( await Skill().ListMessages( Key( Commons ) ) );

        for ( var i = 0; i < 12; i++ )
        {
            Say( Commons, _noah, "Me", 1000 );
        }

        Assert.AreEqual( plain.ToString(), Read( await Skill().ListMessages( Key( Commons ) ) ).ToString() );
    }

    [TestMethod]
    public async Task AWithheldReplyAmongOthers_IsNotCounted()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        Say( Commons, _anna, "One", root );
        Say( Commons, _noah, "Hidden", root );
        Say( Commons, _anna, "Two", root );
        Say( Commons, _anna, "Three", root );

        var message = Read( await Skill().ListMessages( Key( Commons ) ) )["messages"].Single();

        CollectionAssert.AreEqual( new[] { "One", "Two", "Three" }, Words( message["replies"] ) );
        Assert.IsNull( message["hasMoreReplies"] );
    }

    [TestMethod]
    public async Task ANewReplyUnderAnOlderMessage_IsGivenWithThePageOfItsTime()
    {
        var old = Say( Commons, _anna, "Friday or Saturday?" );
        for ( var i = 0; i < 4; i++ )
        {
            Say( Commons, _anna, "Message " + i );
        }

        Say( Commons, _anna, "Saturday it is", old );

        var first = Read( await Skill().ListMessages( Key( Commons ), limit: 2 ) );
        var thread = first["earlierThreads"].Single();
        Assert.AreEqual( "Friday or Saturday?", ( string ) thread["text"] );
        CollectionAssert.AreEqual( new[] { "Saturday it is" }, Words( thread["replies"] ) );

        // Once, and not again with the page of the message itself.
        var second = Read( await Skill().ListMessages( Key( Commons ), cursor: ( string ) first["nextCursor"], limit: 2 ) );
        Assert.IsNull( second["earlierThreads"] );
        var third = Read( await Skill().ListMessages( Key( Commons ), cursor: ( string ) second["nextCursor"], limit: 2 ) );
        Assert.IsNull( third["earlierThreads"] );
        CollectionAssert.AreEqual( new[] { "Saturday it is" }, Words( third["messages"].Single()["replies"] ) );
    }

    [TestMethod]
    public async Task ANewReply_IsFoundSinceATime_WhereItsMessageIsOlder()
    {
        var noon = new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero );
        var root = Say( Commons, _anna, "Friday or Saturday?", at: noon.AddDays( -9 ) );
        Say( Commons, _anna, "Saturday it is", root, at: noon.AddMinutes( 5 ) );

        var answer = Read( await Skill().ListMessages( Key( Commons ), since: noon.UtcDateTime ) );

        Assert.AreEqual( 0, answer["messages"].Count() );
        CollectionAssert.AreEqual( new[] { "Saturday it is" }, Words( answer["earlierThreads"].Single()["replies"] ) );
        Assert.IsNull( answer["nothingFound"] );
    }

    [TestMethod]
    [DataRow( true )]
    [DataRow( false )]
    public async Task AnEarlierThread_WithOnlyWithheldNews_IsNotNamed( bool isRootWithheld )
    {
        var root = Say( Commons, isRootWithheld ? _noah : _anna, "Friday or Saturday?" );
        Say( Commons, _anna, "Before the page", root );
        Say( Commons, _anna, "Message 1" );
        Say( Commons, _anna, "Message 2" );
        Say( Commons, isRootWithheld ? _anna : _noah, "Hidden", root );

        var answer = Read( await Skill().ListMessages( Key( Commons ), limit: 1 ) );

        Assert.IsNull( answer["earlierThreads"] );
        Assert.IsFalse( answer.ToString().Contains( "Friday" ) );
    }

    [TestMethod]
    public async Task AFoundMessage_ComesWithItsReplies()
    {
        var root = Say( Commons, _anna, "Who has points?" );
        Say( Commons, _anna, "Pete does", root );

        var answer = Read( await Skill().SearchMessages( "points" ) );

        CollectionAssert.AreEqual( new[] { "Pete does" }, Words( answer["messages"].Single()["replies"] ) );
    }

    [TestMethod]
    public async Task Replies_CountTowardTheHour_AndNeverPassIt()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        Say( Commons, _anna, "One", root );
        Say( Commons, _anna, "Two", root );
        await Skill().ListMessages( Key( Commons ) );
        Assert.AreEqual( 3, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Last()["p_message_count"] );

        Allow( true, 2 );
        var message = Read( await Skill().ListMessages( Key( Commons ) ) )["messages"].Single();

        CollectionAssert.AreEqual( new[] { "Two" }, Words( message["replies"] ) );
        Assert.IsTrue( ( bool ) message["hasMoreReplies"] );
        Assert.AreEqual( 2, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Last()["p_message_count"] );
    }

    [TestMethod]
    public async Task Replies_WhoseTimeIsUp_LeaveThePage_AndItSaysSo()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        Say( Commons, _anna, "One", root );
        _readTime = new CancellationTokenSource();
        _platform.On( "chat_ai_get_threads", _ =>
        {
            _readTime.Cancel();
            throw new System.Net.Http.HttpRequestException();
        } );

        var answer = Read( await Skill().ListMessages( Key( Commons ) ) );

        CollectionAssert.AreEqual( new[] { "Who can drive?" }, Words( answer["messages"] ) );
        StringAssert.Contains( Instructions( answer ), "Replies could not be read in time." );
    }

    #endregion

    #region Unread threads

    [TestMethod]
    public async Task ListUnread_NamesAThreadWithNewReplies_WhoseConversationIsRead()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        _threadsReadTo[root] = Say( Commons, _me, "I can", root );
        Say( Commons, _anna, "Great", root );
        _sidebar.ForEach( r => r["is_unread"] = false );

        var answer = Read( await Skill().ListUnreadConversations() );

        Assert.AreEqual( 0, answer["conversations"].Count() );
        Assert.IsNull( answer["nothingFound"] );
        var thread = answer["threads"].Single();
        Assert.AreEqual( "Commons", ( string ) thread["conversation"]["name"] );
        Assert.AreEqual( root, ( long ) thread["threadMessageId"] );
        Assert.AreEqual( "Anna Decker", ( string ) thread["startedBy"] );
        CollectionAssert.AreEqual( new[] { "Anna Decker" }, thread["newRepliesFrom"].Select( n => ( string ) n ).ToList() );
        Assert.IsFalse( answer.ToString().Contains( "Great" ), "this tool gives no words" );

        Assert.IsNull( Read( await Skill().ListUnreadConversations( mentionsOnly: true ) )["threads"] );
        SayTo( Commons, _anna, "can you?", root );
        Assert.IsTrue( ( bool ) Read( await Skill().ListUnreadConversations( mentionsOnly: true ) )["threads"].Single()["mentionsYou"] );
    }

    [TestMethod]
    public async Task ListUnread_NamesNoThreadForWithheldNews()
    {
        _sidebar.ForEach( r => r["is_unread"] = false );
        var empty = Read( await Skill().ListUnreadConversations() ).ToString();

        var root = Say( Commons, _anna, "Who can drive?" );
        _threadsReadTo[root] = Say( Commons, _anna, "Read", root );
        Say( Commons, _noah, "Me", root );
        var started = Say( Commons, _noah, "Who else?" );
        _threadsReadTo[started] = 0;
        Say( Commons, _anna, "I", started );
        var closed = Say( NoahDirect, _anna, "Closed" );
        _threadsReadTo[closed] = 0;
        Say( NoahDirect, _anna, "Closed reply", closed );

        Assert.AreEqual( empty, Read( await Skill().ListUnreadConversations() ).ToString() );
    }

    #endregion

    #region Nothing found

    [TestMethod]
    public async Task NothingUnread_IsSaidOfWhatAiMaySee_InTheSameWordsWhereAClosedConversationIsUnread()
    {
        _sidebar.ForEach( r => r["is_unread"] = false );
        var read = Read( await Skill().ListUnreadConversations() );

        _sidebar.Single( r => ( string ) r["channel_id"] == NoahDirect.ToString() )["is_unread"] = true;
        var closed = Read( await Skill().ListUnreadConversations() );

        Assert.AreEqual( read.ToString(), closed.ToString() );
        Assert.AreEqual( "Nothing unread was found in what AI may see. That does not mean that nothing is unread.", ( string ) closed["nothingFound"] );
        Assert.AreEqual( Notice, ( string ) closed["notice"] );
    }

    [TestMethod]
    [DataRow( "read" )]
    [DataRow( "search" )]
    [DataRow( "mentions" )]
    public async Task AnEmptyAnswer_SaysThatOnlyWhatAiMaySeeWasLookedAt( string tool )
    {
        StringAssert.Contains( ( string ) Read( await CallAsync( tool ) )["nothingFound"], "AI may see" );

        Say( Commons, _anna, "Hello", isMention: true );
        Assert.IsNull( Read( await CallAsync( tool ) )["nothingFound"] );
    }

    [TestMethod]
    public async Task APage_ThatIsNotTheLast_SaysThatThereIsMore()
    {
        Say( Commons, _anna, "Hello one" );
        Say( Commons, _anna, "Hello two" );

        StringAssert.Contains( Instructions( Read( await Skill().ListMessages( Key( Commons ), limit: 1 ) ) ), MoreToRead );
        StringAssert.Contains( Instructions( Read( await Skill().SearchMessages( "hello", limit: 1 ) ) ), MoreToRead );
        Assert.IsNull( Read( await Skill().SearchMessages( "hello" ) )["instructions"] );
    }

    #endregion

    #region What mentions the person

    [TestMethod]
    [DataRow( "Ted" )]
    [DataRow( "@ted" )]
    [DataRow( "Ted Decker" )]
    [DataRow( "\"Ted's\"" )]
    public async Task ASearchForThePersonsOwnName_FindsWhatMentionsThem( string query )
    {
        SayTo( Commons, _anna, "can you bring chairs?" );
        Say( Commons, _anna, "No name in this" );
        SayTo( Commons, _noah, "hidden" );
        Say( Commons, _anna, "Everybody, look", isMention: true );

        var answer = Read( await Skill().SearchMessages( query, personIdKey: Key( _anna ) ) );

        CollectionAssert.AreEqual( new[] { "@Ted Decker can you bring chairs?" }, Words( answer["messages"] ) );
        Assert.IsTrue( ( bool ) answer["messages"].Single()["mentionsYou"] );
    }

    [TestMethod]
    public async Task ASearchForThePersonsOwnName_PagesFromMentionsToWords_WithoutSkippingOrRepeating()
    {
        for ( var i = 0; i < 7; i++ )
        {
            if ( i % 2 == 0 )
            {
                SayTo( Commons, _anna, "Ted " + i );
            }
            else
            {
                Say( Commons, _anna, "Ask Ted " + i );
            }
        }

        var words = new List<string>();
        string cursor = null;

        do
        {
            var page = Read( await Skill().SearchMessages( "Ted", cursor: cursor, limit: 2 ) );
            words.AddRange( Words( page["messages"] ) );
            cursor = ( string ) page["nextCursor"];
        }
        while ( cursor != null );

        CollectionAssert.AreEqual( new[] { "@Ted Decker Ted 6", "@Ted Decker Ted 4", "@Ted Decker Ted 2", "@Ted Decker Ted 0", "Ask Ted 5", "Ask Ted 3", "Ask Ted 1" }, words );
    }

    [TestMethod]
    public async Task ASearchWithThePersonsNameAndAnotherWord_FindsOnlyMentionsWithThatWord()
    {
        SayTo( Commons, _anna, "can you bring chairs?" );
        SayTo( Commons, _anna, "thank you" );

        CollectionAssert.AreEqual( new[] { "@Ted Decker can you bring chairs?" }, Words( Read( await Skill().SearchMessages( "Ted chairs" ) )["messages"] ) );
    }

    [TestMethod]
    public async Task ASearchForOtherWords_ReadsNoMentions()
    {
        SayTo( Commons, _anna, "can you bring chairs?" );

        var message = Read( await Skill().SearchMessages( "chairs" ) )["messages"].Single();

        Assert.IsTrue( ( bool ) message["mentionsYou"] );
        Assert.AreEqual( 0, _platform.CallsOf( "chat_list_mentions" ).Count );
    }

    #endregion

    #region Prepared messages

    [TestMethod]
    public async Task APreparedMessage_SaysWhereItGoes_AndThatItIsNotSent()
    {
        _platform.On( "chat_get_person", _ => new JObject { ["is_self"] = false, ["can_message"] = true, ["dm_channel_id"] = AnnaDirect.ToString() } );

        foreach ( var result in new[] { await Skill().AddOrUpdateMessageDraft( "Hi", Key( AnnaDirect ) ), await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: Key( _anna ) ) } )
        {
            var answer = Read( result );
            Assert.AreEqual( "direct message to Anna Decker", ( string ) answer["for"] );
            Assert.IsFalse( ( bool ) answer["isSent"] );
            StringAssert.Contains( ( string ) answer["nextStep"], "prepared, not sent" );
        }
    }

    [TestMethod]
    public async Task APreparedMessage_ForAGroupMessage_SaysSo()
    {
        var room = Guid.NewGuid();
        SeedRoom( 9, room, "Trip", DirectTypeId, false, _me, _anna, SeedPerson( "Bea", 50 ) );
        _rooms[room] = new List<JObject>();

        Assert.AreEqual( "group message Trip", ( string ) Read( await Skill().AddOrUpdateMessageDraft( "Hi", Key( room ) ) )["for"] );
    }

    [TestMethod]
    public async Task Prepare_ForSomeoneWithAClosedConversation_AnswersAsWhereThereIsNone()
    {
        // A conversation the platform cannot name everybody of is closed to AI.
        _pastPeople[AnnaDirect] = PastPeople( AnnaDirect, false, _me.PrimaryAliasGuid.Value );
        var none = Json( await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: Key( _anna ) ) );
        var asked = _platform.CallsOf( "chat_ai_prepare_message" ).Last().ToString();

        _platform.On( "chat_get_person", _ => new JObject { ["is_self"] = false, ["can_message"] = true, ["dm_channel_id"] = AnnaDirect.ToString() } );
        var closed = await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: Key( _anna ) );

        AssertSuccess( closed );
        Assert.AreEqual( none, Json( closed ) );
        Assert.AreEqual( asked, _platform.CallsOf( "chat_ai_prepare_message" ).Last().ToString() );
        AssertRefused( NotFound, await Skill().ListMessages( Key( AnnaDirect ) ) );
        AssertRefused( NotFound, await Skill().AddOrUpdateMessageDraft( "Hi", Key( AnnaDirect ) ) );

        // Somebody who may not start one is told the same as where there is none.
        _configuration.DirectMessageAccessDataViewGuid = Guid.NewGuid();
        AssertRefused( Nobody, await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: Key( _anna ) ) );
    }

    #endregion

    #region Support for answers

    /// <summary>
    /// What a model reads of an answer: its content, with the instructions beside it.
    /// </summary>
    private static JObject Read( AgentToolResult result )
    {
        AssertSuccess( result );

        var options = AgentSerializerOptions.GetOptions( AgentType.Mcp, AudienceType.Internal );
        var answer = JObject.Parse( JsonSerializer.Serialize( result, options ) );
        var content = ( JObject ) answer["content"];

        if ( answer["instructions"] != null )
        {
            content["instructions"] = answer["instructions"];
        }

        return content;
    }

    private static string Instructions( JObject answer )
    {
        return string.Join( " ", ( answer["instructions"] as JArray )?.Select( i => ( string ) i ) ?? new string[0] );
    }

    private static List<string> Words( JToken messages )
    {
        return messages?.Select( m => ( string ) m["text"] ).ToList() ?? new List<string>();
    }

    #endregion
}
