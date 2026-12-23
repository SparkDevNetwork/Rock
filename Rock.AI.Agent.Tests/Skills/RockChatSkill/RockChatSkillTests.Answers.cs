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
using Rock.Tests.Shared.TestAccess.Chat;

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

    [TestMethod]
    public async Task AReplyAlsoShownInTheConversation_IsGivenOnce_WithItsConversationsFlag()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        var kept = Say( Commons, _anna, "Only here", root );
        var shown = Say( Commons, _anna, "Shown to all", root );
        _rooms[Commons].Last()["shown_in_channel"] = true;
        _threadsReadTo[root] = shown;
        _platform.On( "chat_get_history", a =>
        {
            var page = Page( _rooms[Commons].Where( m => ( long ) m["id"] != kept ), a );
            page["first_unread_id"] = shown;
            return page;
        } );

        var answer = Read( await Skill().ListMessages( Key( Commons ) ) );

        CollectionAssert.AreEqual( new[] { "Who can drive?", "Shown to all" }, Words( answer["messages"] ) );
        CollectionAssert.AreEqual( new[] { "Only here" }, Words( answer["messages"][0]["replies"] ) );
        Assert.IsTrue( ( bool ) answer["messages"][0]["hasReplies"] );
        Assert.IsTrue( ( bool ) answer["messages"][1]["isUnread"] );

        // The page before it gives the reply with the message it answers, by the same flag.
        var newest = Read( await Skill().ListMessages( Key( Commons ), limit: 1 ) );
        var before = Read( await Skill().ListMessages( Key( Commons ), cursor: ( string ) newest["nextCursor"], limit: 1 ) );
        CollectionAssert.AreEqual( new[] { false, true }, before["messages"].Single()["replies"].Select( r => ( bool ) r["isUnread"] ).ToList() );
    }

    [TestMethod]
    public async Task AFoundReply_IsGivenOnce_AndSaysWhetherItIsNew()
    {
        var root = Say( Commons, _anna, "Points, anyone?" );
        Say( Commons, _anna, "Pete has points", root );

        var messages = Read( await Skill().SearchMessages( "points" ) )["messages"];

        CollectionAssert.AreEqual( new[] { "Pete has points", "Points, anyone?" }, Words( messages ) );
        Assert.IsTrue( ( bool ) messages[0]["isUnread"] );
        Assert.IsNull( messages[1]["replies"] );
    }

    [TestMethod]
    public async Task AMessage_WhoseNewestRepliesAreAllWithheld_DoesNotSayThatItHasReplies()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        var plain = Read( await Skill().ListMessages( Key( Commons ) ) ).ToString();
        Say( Commons, _anna, "One", root );
        for ( var i = 0; i < 10; i++ )
        {
            Say( Commons, _noah, "Hidden", root );
        }

        _rooms[Commons][0]["repliers"] = new JArray( new JObject { ["person_alias_guid"] = _anna.PrimaryAliasGuid.ToString(), ["nick_name"] = "Anna" } );

        Assert.AreEqual( plain, Read( await Skill().ListMessages( Key( Commons ) ) ).ToString() );
    }

    [TestMethod]
    public async Task ANewReplyUnderAnOlderMessage_IsFound_BehindManyThreadsWithOnlyWithheldNews()
    {
        var old = Say( Commons, _anna, "Friday or Saturday?" );
        for ( var i = 0; i < 70; i++ )
        {
            Say( Commons, _anna, "Thread " + i );
        }

        Say( Commons, _anna, "Message" );
        Say( Commons, _anna, "Saturday it is", old );
        for ( var i = 1; i <= 70; i++ )
        {
            Say( Commons, _noah, "Hidden", 1000 + i );
        }

        var answer = Read( await Skill().ListMessages( Key( Commons ), limit: 1 ) );

        Assert.AreEqual( "Friday or Saturday?", ( string ) answer["earlierThreads"].Single()["text"] );
    }

    #endregion

    #region Unread messages

    [TestMethod]
    public async Task ListUnread_GivesTheMessagesNotRead_WithTheirReplies()
    {
        var read = Say( Commons, _anna, "Old news" );
        var root = Say( Commons, _anna, "Is the van free on Friday?" );
        Say( Commons, _noah, "secret" );
        Say( Commons, _me, "I will look" );
        Say( Commons, _anna, "I need to know today", root );
        _sidebar.ForEach( r => r["read_cursor"] = read );

        var answer = Read( await Skill().ListUnreadConversations() );

        var given = answer["unread"].Single();
        Assert.AreEqual( "Commons", ( string ) given["conversation"]["name"] );
        CollectionAssert.AreEqual( new[] { "Is the van free on Friday?" }, Words( given["messages"] ) );
        CollectionAssert.AreEqual( new[] { "I need to know today" }, Words( given["messages"][0]["replies"] ) );
        Assert.IsTrue( ( bool ) given["messages"][0]["isUnread"] );
        Assert.IsNull( given["hasMore"] );
        Assert.IsFalse( answer.ToString().Contains( "secret" ) );
        Assert.AreEqual( 2, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Last()["p_message_count"] );

        foreach ( var i in Enumerable.Range( 1, 9 ) )
        {
            Say( Commons, _anna, "Word " + i );
        }

        given = Read( await Skill().ListUnreadConversations() )["unread"].Single();
        CollectionAssert.AreEqual( Enumerable.Range( 2, 8 ).Select( i => "Word " + i ).ToList(), Words( given["messages"] ) );
        Assert.IsTrue( ( bool ) given["hasMore"] );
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
        Assert.AreEqual( "Who can drive?", ( string ) thread["firstText"] );
        CollectionAssert.AreEqual( new[] { "Great" }, Words( thread["newReplies"] ) );
        Assert.AreEqual( 2, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Last()["p_message_count"] );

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

    [TestMethod]
    [DataRow( false )]
    [DataRow( true )]
    public async Task ListUnread_FindsAnOldThread_BehindManyReadOrWithheldOnes( bool isWithheld )
    {
        _sidebar.ForEach( r => r["is_unread"] = false );
        var old = Say( Commons, _anna, "Who can drive?" );
        _threadsReadTo[old] = 0;
        Say( Commons, _anna, "Still nobody?", old );
        for ( var i = 0; i < 60; i++ )
        {
            var root = Say( Commons, _anna, "Thread " + i );
            var reply = Say( Commons, isWithheld ? _noah : _anna, "Reply", root );
            _threadsReadTo[root] = isWithheld ? 0 : reply;
        }

        var answer = Read( await Skill().ListUnreadConversations() );

        Assert.AreEqual( old, ( long ) answer["threads"].Single()["threadMessageId"] );
        Assert.IsNull( answer["nothingFound"] );
        Assert.IsNull( answer["instructions"], "that there were others is not told" );
    }

    [TestMethod]
    public async Task ListUnread_WithMoreThreadsThanItLists_SaysSo_OnlyWhereTheyMayBeShown()
    {
        for ( var i = 0; i < 51; i++ )
        {
            var root = Say( Commons, _anna, "Thread " + i );
            _threadsReadTo[root] = 0;
            Say( Commons, i == 0 ? _noah : _anna, "Reply", root );
        }

        var all = Read( await Skill().ListUnreadConversations() );
        Assert.AreEqual( 50, all["threads"].Count() );
        Assert.IsNull( all["instructions"], "the one more is withheld" );

        Say( Commons, _anna, "Reply", 1000 );
        var more = Read( await Skill().ListUnreadConversations() );
        Assert.AreEqual( 50, more["threads"].Count() );
        StringAssert.Contains( Instructions( more ), "More threads than these have new replies." );
    }

    [TestMethod]
    public async Task ListUnread_TellsOfAMention_HoweverManyRepliesCameAfterIt()
    {
        var bea = SeedPerson( "Anna", 50 );
        var root = Say( Commons, _anna, "Who can drive?" );
        _threadsReadTo[root] = 0;
        SayTo( Commons, _anna, "can you?", root );
        for ( var i = 0; i < 12; i++ )
        {
            Say( Commons, bea, "Reply " + i, root );
        }

        foreach ( var mentionsOnly in new[] { false, true } )
        {
            var thread = Read( await Skill().ListUnreadConversations( mentionsOnly ) )["threads"].Single();
            Assert.IsTrue( ( bool ) thread["mentionsYou"] );
            // Two people of one name are two.
            Assert.AreEqual( mentionsOnly ? 1 : 2, thread["newRepliesFrom"].Count( n => ( string ) n == "Anna Decker" ) );
        }
    }

    [TestMethod]
    public async Task ListUnread_NamesAThreadOfARoomThePersonHid()
    {
        var root = Say( Commons, _anna, "Who can drive?" );
        _threadsReadTo[root] = 0;
        Say( Commons, _anna, "Anybody?", root );

        _sidebar.RemoveAll( r => ( string ) r["channel_id"] == Commons.ToString() );
        Assert.AreEqual( root, ( long ) Read( await Skill().ListUnreadConversations() )["threads"].Single()["threadMessageId"] );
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
        Assert.IsFalse( Instructions( Read( await Skill().SearchMessages( "hello" ) ) ).Contains( MoreToRead ) );
    }

    #endregion

    #region A cursor

    [TestMethod]
    [DataRow( "at" )]
    [DataRow( "before" )]
    public async Task ACursorOfAConversation_WithoutItsTimeOrItsMessage_IsRefusedAsAnyOther( string missing )
    {
        Say( Commons, _anna, "One" );
        Say( Commons, _anna, "Two" );
        var place = JObject.Parse( Rock.Security.Encryption.DecryptStringForPurpose( ( string ) Read( await Skill().ListMessages( Key( Commons ), limit: 1 ) )["nextCursor"], "Rock.Chat.Ai.Cursor" ) );
        ( ( JObject ) place["position"] ).Remove( missing );

        AssertRefused( "That cursor does not belong to this request. Ask again without one.", await Skill().ListMessages( Key( Commons ), cursor: Rock.Security.Encryption.EncryptStringForPurpose( place.ToString(), "Rock.Chat.Ai.Cursor" ), limit: 1 ) );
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
    public async Task ASearchBesideThePersonsName_MatchesWholeWords_AsTheyAreShown()
    {
        SayTo( Commons, _anna, "bring carrots" );
        SayTo( Commons, _anna, "bring the CAR, please" );
        SayTo( Commons, _anna, "ask for the car" );

        // The id of somebody who may not be named stands in the platform's words and not in the answer.
        var id = _noah.PrimaryAliasGuid.ToString();
        _rooms[Commons].Last()["body"] = $"<@{_me.PrimaryAliasGuid}> ask <@{id}> for the car";
        ( ( JArray ) _rooms[Commons].Last()["pieces"] ).Insert( 1, new JObject { ["type"] = "mention", ["person_alias_guid"] = id, ["nick_name"] = "Noah", ["text"] = "@Noah" } );

        CollectionAssert.AreEqual( new[] { "@Ted Decker@someone ask for the car", "@Ted Decker bring the CAR, please" }, Words( Read( await Skill().SearchMessages( "Ted car" ) )["messages"] ) );
        CollectionAssert.AreEqual( new[] { "@Ted Decker bring carrots" }, Words( Read( await Skill().SearchMessages( "Ted -car" ) )["messages"] ) );
        Assert.AreEqual( 0, Read( await Skill().SearchMessages( "Ted " + id.Substring( 0, 8 ) ) )["messages"].Count() );
    }

    [TestMethod]
    public async Task ASearchThePlatformCannotRead_IsNotToldAsAMissingConversation()
    {
        Say( Commons, _anna, "Hello one" );
        Say( Commons, _anna, "Hello two" );
        Say( Commons, _anna, "Hello three" );
        for ( var i = 0; i < 60; i++ )
        {
            Say( Commons, _anna, "Hello " + i );
        }

        var first = Read( await Skill().SearchMessages( "hello", limit: 50 ) );
        first = Read( await Skill().SearchMessages( "hello", cursor: ( string ) first["nextCursor"], limit: 1 ) );
        _platform.On( "chat_search_messages", _ => throw new FakeChatRefusal( "rpc.bad_request" ) );

        AssertRefused( "That cursor does not belong to this request. Ask again without one.", await Skill().SearchMessages( "hello", cursor: ( string ) first["nextCursor"], limit: 1 ) );
        AssertRefused( "Search for at least one word, and up to 8.", await Skill().SearchMessages( "??" ) );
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

    #region What stands around

    private static readonly Guid Garden = Guid.NewGuid();

    private static List<string> Around( JToken answer, string list = "writtenAround" )
    {
        return answer[list].SelectMany( c => Words( c["messages"] ) ).ToList();
    }

    [TestMethod]
    public async Task AFoundMessage_ComesWithWhatWasWrittenAroundIt_OldestFirst()
    {
        Say( Commons, _anna, "Who is hungry?" );
        Say( Commons, _anna, "Lunch is at 12:30" );
        Say( Commons, _me, "Good" );
        Say( Commons, _anna, "Sorry, make that 1:00" );

        var answer = Read( await Skill().SearchMessages( "lunch" ) );

        CollectionAssert.AreEqual( new[] { "Lunch is at 12:30" }, Words( answer["messages"] ) );
        CollectionAssert.AreEqual( new[] { "Who is hungry?", "Lunch is at 12:30", "Good", "Sorry, make that 1:00" }, Around( answer ) );
        CollectionAssert.AreEqual( new[] { "Lunch is at 12:30" }, answer["writtenAround"][0]["messages"].Where( m => ( bool? ) m["isFound"] == true ).Select( m => ( string ) m["text"] ).ToList() );
        Assert.AreEqual( "Commons", ( string ) answer["writtenAround"][0]["conversation"]["name"] );
        Assert.AreEqual( 4, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Last()["p_message_count"], "one given twice is one" );
        StringAssert.Contains( Instructions( answer ), "the latest word counts" );
    }

    [TestMethod]
    public async Task AFoundReply_ComesWithTheMessageItAnswers_AndTheOtherReplies()
    {
        var root = Say( Commons, _anna, "Who can bring chairs?" );
        Say( Commons, _anna, "I have ten", root );
        Say( Commons, _anna, "Only eight, two are broken", root );

        var around = Read( await Skill().SearchMessages( "ten" ) )["writtenAround"][0]["messages"].Single();

        Assert.AreEqual( "Who can bring chairs?", ( string ) around["text"] );
        CollectionAssert.AreEqual( new[] { "I have ten", "Only eight, two are broken" }, Words( around["replies"] ) );
        Assert.IsNull( around["isFound"] );
        Assert.IsTrue( ( bool ) around["replies"][0]["isFound"] );
    }

    [TestMethod]
    public async Task WhatIsWithheld_IsNotAmongWhatStandsAroundOrWasWrittenLast()
    {
        Say( Commons, _anna, "Lunch is at 12:30" );
        Say( Commons, _anna, "Fine" );
        var without = Json( await Skill().SearchMessages( "lunch" ) );
        var last = Json( await Skill().ListMessages() );

        Say( Commons, _noah, "secret one" );
        Say( NoahDirect, _anna, "secret two" );
        Say( AnnaDirect, _anna, "secret three" );
        _sidebar.Single( r => ( string ) r["channel_id"] == AnnaDirect.ToString() )["can_post_code"] = "authz.dm_blocked";

        Assert.AreEqual( without, Json( await Skill().SearchMessages( "lunch" ) ) );
        Assert.AreEqual( last, Json( await Skill().ListMessages() ) );
    }

    [TestMethod]
    public async Task WhatStandsAround_CountsTowardTheHour_AndNeverPassesIt()
    {
        foreach ( var i in Enumerable.Range( 1, 6 ) )
        {
            Say( Commons, _anna, i == 1 ? "Lunch" : "Word " + i );
        }

        Allow( true, 3 );
        var answer = Read( await Skill().SearchMessages( "lunch" ) );

        Assert.AreEqual( 3, Words( answer["messages"] ).Union( Around( answer ) ).Count() );
        Assert.AreEqual( 3, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Last()["p_message_count"] );
    }

    [TestMethod]
    public async Task ASearchOfSomebodysWords_FindsTheirAnswerToAnother()
    {
        var root = Say( Commons, _me, "Does anyone know a sitter?" );
        Say( Commons, _anna, "My cousin Brooke", root );

        var answer = Read( await Skill().SearchMessages( "sitter", personIdKey: Key( _anna ) ) );

        CollectionAssert.AreEqual( new[] { "Does anyone know a sitter?" }, Words( answer["messages"] ) );
        Assert.AreEqual( "My cousin Brooke", ( string ) answer["writtenAround"][0]["messages"][0]["replies"][0]["text"] );
        StringAssert.Contains( Instructions( answer ), "The person asked for wrote none of the messages found." );
    }

    [TestMethod]
    public async Task AFoundMessage_ComesWithAChangeWrittenLongAfterIt()
    {
        Say( Commons, _anna, "Lunch is at 12:30" );
        foreach ( var i in Enumerable.Range( 1, 40 ) )
        {
            Say( Commons, _anna, i == 20 ? "Make it 1:00" : "Word " + i );
        }

        CollectionAssert.Contains( Around( Read( await Skill().SearchMessages( "lunch" ) ) ), "Make it 1:00" );
    }

    [TestMethod]
    public async Task ASearch_NamesTheConversationsToReadOnIn_AndNoneThatIsWithheld()
    {
        var answer = Read( await Skill().SearchMessages( "running" ) );

        CollectionAssert.AreEqual( new[] { "Commons", "Elders" }, answer["yourConversations"].Select( c => ( string ) c["name"] ).Where( n => n == "Commons" || n == "Elders" ).ToList() );
        Assert.IsFalse( answer["yourConversations"].ToString().Contains( "Noah" ) );
        Assert.IsNull( Read( await Skill().SearchMessages( "running", conversationIdKey: Key( Commons ) ) )["yourConversations"] );
    }

    [TestMethod]
    public async Task AListOfMentions_WithNone_GivesWhatHoldsThePersonsName()
    {
        Say( Commons, _anna, "Ask Ted about the door" );
        Say( Commons, _me, "Ted here" );

        var answer = Read( await Skill().SearchMessages( mentionsMe: true ) );

        CollectionAssert.AreEqual( new[] { "Ask Ted about the door" }, Words( answer["messages"] ) );
        StringAssert.Contains( Instructions( answer ), "No mention of the person with @ is among what you can see." );
    }

    [TestMethod]
    public async Task ASearchWithNothing_GivesWhatWasWrittenLast()
    {
        var root = Say( Elders, _anna, "Thursday by the pond?" );
        Say( Elders, _anna, "6:15", root );
        Say( Commons, _anna, "Hello" );

        var answer = Read( await Skill().SearchMessages( "running" ) );

        CollectionAssert.AreEqual( new[] { "Hello", "Thursday by the pond?" }, Around( answer, "writtenLast" ) );
        Assert.AreEqual( "6:15", ( string ) answer["writtenLast"][1]["messages"][0]["replies"][0]["text"] );
        Assert.IsNull( answer["writtenAround"] );
        Assert.IsNotNull( answer["nothingFound"] );
        Assert.IsNull( Read( await Skill().SearchMessages( "hello" ) )["writtenLast"] );
    }

    [TestMethod]
    public async Task ListMessages_WithNoConversation_GivesTheNewestOfAll()
    {
        Say( Elders, _anna, "Old" );
        foreach ( var i in Enumerable.Range( 1, 10 ) )
        {
            Say( Commons, _anna, "Word " + i );
        }

        var answer = Read( await Skill().ListMessages() );

        CollectionAssert.AreEqual( new[] { "Commons", "Elders" }, answer["writtenLast"].Select( c => ( string ) c["conversation"]["name"] ).ToList() );
        CollectionAssert.AreEqual( Enumerable.Range( 3, 8 ).Select( i => "Word " + i ).ToList(), Words( answer["writtenLast"][0]["messages"] ) );
        AssertRefused( "Name the conversation of that thread or cursor.", await Skill().ListMessages( threadMessageId: 1 ) );
    }

    [TestMethod]
    public async Task AnAnswer_SaysWhatTimeItIs_AndTheDayOfEachMessage()
    {
        Say( Commons, _anna, "Hello", at: new DateTimeOffset( 2026, 12, 21, 18, 0, 0, TimeSpan.Zero ) );

        foreach ( var result in new[] { await Skill().ListMessages( Key( Commons ) ), await Skill().SearchMessages( "hello" ), await Skill().SearchConversations(), await Skill().ListUnreadConversations() } )
        {
            Assert.AreEqual( "Tuesday, December 22, 2026 9:05 AM", ( string ) Read( result )["currentDateTime"] );
        }

        Assert.AreEqual( "Monday", ( string ) Read( await Skill().SearchMessages( "hello" ) )["messages"][0]["sentDay"] );
    }

    [TestMethod]
    public async Task ASearchInOtherWords_PutsWhatHoldsMostOfThemFirst()
    {
        Say( Commons, _anna, "The blue van is at the shop" );
        Say( Commons, _anna, "Blue sky today" );

        Assert.AreEqual( "The blue van is at the shop", Words( Read( await Skill().SearchMessages( "blue van keys" ) )["messages"] ).First() );
    }

    [TestMethod]
    [DataRow( "breakfast eggs", true )]
    [DataRow( "men eggs", true )]
    [DataRow( "eggs", false )]
    public async Task ASearchThatNamesAConversation_GivesItsNewestMessagesToo( string query, bool isNamed )
    {
        SeedRoom( 9, Garden, "Men's Breakfast", ChannelTypeId, true );
        _rooms[Garden] = new List<JObject>();
        _sidebar.Add( new JObject { ["channel_id"] = Garden.ToString(), ["is_unread"] = false } );
        Say( Commons, _anna, "Ten eggs left over from breakfast, men" );
        Say( Garden, _anna, "Can somebody else cook them?" );

        Assert.AreEqual( isNamed, Around( Read( await Skill().SearchMessages( query ) ) ).Contains( "Can somebody else cook them?" ) );
    }

    [TestMethod]
    public async Task AWordThatIsNobodysName_IsSentToTheMessages()
    {
        Say( Commons, _anna, "Biscuit ate a sock" );

        var answer = Json( await Skill().SearchConversations( "Biscuit" ) );

        StringAssert.Contains( answer, "Search for the word with SearchMessages." );
        Assert.AreEqual( Json( await Skill().SearchConversations( "Zeppelin" ) ), answer, "the answer tells nothing of who wrote the word" );
    }

    [TestMethod]
    public async Task ASearchOfSomebodyWhoIsGivenNothing_AnswersAsForNobody()
    {
        // Somebody the person blocked exists and may be named, and the platform gives none of their words.
        var blocked = SeedPerson( "Bea", 40 );
        Say( Commons, _anna, "hello" );

        foreach ( var words in new[] { "hello", "zeppelin" } )
        {
            Assert.AreEqual( Json( await Skill().SearchMessages( words, personIdKey: "nobody" ) ), Json( await Skill().SearchMessages( words, personIdKey: Key( blocked ) ) ) );
        }

        Assert.AreEqual( Json( await Skill().SearchMessages( mentionsMe: true, personIdKey: "nobody" ) ), Json( await Skill().SearchMessages( mentionsMe: true, personIdKey: Key( blocked ) ) ) );
    }

    [TestMethod]
    public async Task OfPeopleOfOneName_EachComesWithWhatTheyWroteLast_RepliesToo()
    {
        var one = SeedNamesake( "Sarah", 9, new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ) );
        var two = SeedPerson( "Sarah", 40 );
        var stranger = SeedPerson( "Sarah", 40 );
        FindPeople( stranger, two, one );
        var root = Say( Commons, _anna, "Who makes coffee?" );
        Say( Commons, two, "I can", root );

        var answer = Read( await Skill().SearchConversations( "sarah" ) );

        CollectionAssert.AreEqual( new[] { Key( one ), Key( two ), Key( stranger ) }, answer["people"].Select( p => ( string ) p["idKey"] ).ToList() );
        Assert.AreEqual( "I can", ( string ) answer["people"][1]["latestMessages"][0]["text"] );
        Assert.AreEqual( "Commons", ( string ) answer["people"][1]["latestMessages"][0]["conversation"]["name"] );
        Assert.IsNull( answer["people"][2]["latestMessages"] );
        StringAssert.Contains( Instructions( answer ), "Take the one who wrote of what is asked" );
        StringAssert.Contains( Instructions( answer ), AskWhich );
    }

    /// <summary>
    /// Has the platform fail to read one conversation, and the rest as before.
    /// </summary>
    private void FailToRead( Guid room )
    {
        _platform.On( "chat_get_history", a => ReadRoom( a["p_channel_id"] ) == room
            ? throw new FakeChatRefusal( "rpc.failed" )
            : Page( Readable( a )[ReadRoom( a["p_channel_id"] )].Where( m => m["parent_id"].Type == JTokenType.Null ), a ) );
    }

    [TestMethod]
    public async Task AConversationThatCannotBeRead_IsTold_AndNeverCountsAsNothingWritten()
    {
        var one = SeedPerson( "Alex", 40 );
        var two = SeedPerson( "Alex", 40 );
        FindPeople( one, two );
        Say( Commons, one, "Hello" );
        Say( Elders, two, "The van is ready" );
        FailToRead( Elders );

        var answer = Instructions( Read( await Skill().SearchConversations( "alex" ) ) );

        Assert.IsFalse( answer.Contains( TakeTheFirst ), "the other one may have written where nothing was read" );
        StringAssert.Contains( answer, AskWhich );
        StringAssert.Contains( answer, PartUnread );
        StringAssert.Contains( Instructions( Read( await Skill().ListMessages() ) ), PartUnread );
        StringAssert.Contains( Instructions( Read( await Skill().SearchMessages( "van" ) ) ), PartUnread );
    }

    private const string PartUnread = "Some conversations could not be read just now";

    /// <summary>
    /// Has the person be in a channel of this name with nothing written in it.
    /// </summary>
    private Guid SeedChannel( int id, string name )
    {
        var room = Guid.NewGuid();
        SeedRoom( id, room, name, ChannelTypeId, true );
        _rooms[room] = new List<JObject>();
        _sidebar.Add( new JObject { ["channel_id"] = room.ToString(), ["is_unread"] = false } );

        return room;
    }

    [TestMethod]
    public async Task ConversationsWithManyAnsweredMessages_AreGivenWithAllTheirReplies()
    {
        // More threads than the platform gives at once.
        foreach ( var room in new[] { SeedChannel( 9, "Kitchen" ), SeedChannel( 10, "Parking" ) } )
        {
            foreach ( var i in Enumerable.Range( 1, 26 ) )
            {
                Say( room, _anna, "Reply " + i, Say( room, _anna, "Word " + i ) );
            }
        }

        var answer = Read( await Skill().SearchMessages( "kitchen or parking or word", limit: 1 ) );

        Assert.AreEqual( 52, answer["writtenAround"].SelectMany( c => c["messages"] ).Count( m => m["replies"]?.Count() == 1 ) );
    }

    [TestMethod]
    public async Task WhereNotAllThatStandsAroundFits_TheNewestStays_AndTheRestIsTold()
    {
        var named = new[] { SeedChannel( 9, "Kitchen" ), SeedChannel( 10, "Parking" ) };
        Say( Commons, _anna, "Lunch in the kitchen, parking is free" );
        foreach ( var i in Enumerable.Range( 1, 40 ) )
        {
            named.ToList().ForEach( r => Say( r, _anna, "Other " + i ) );
            Say( Commons, _anna, i == 40 ? "Lunch is off" : "Word " + i );
        }

        var answer = Read( await Skill().SearchMessages( "lunch kitchen parking" ) );
        var commons = answer["writtenAround"].Single( c => ( string ) c["conversation"]["name"] == "Commons" );

        Assert.AreEqual( "Lunch is off", Words( commons["messages"] ).Last() );
        Assert.IsTrue( ( bool ) commons["hasMore"] );
        StringAssert.Contains( Instructions( answer ), "older messages were left out" );
        Assert.IsFalse( Instructions( Read( await Skill().SearchMessages( "off" ) ) ).Contains( "older messages were left out" ) );
    }

    [TestMethod]
    public async Task ASearchOfSomebodysWords_FindsTheirOwnNearestWords_AndNeverSaysTheyWroteNone()
    {
        Say( Commons, _anna, "The blue one is mine" );
        Say( Commons, _me, "A blue sky" );

        var answer = Read( await Skill().SearchMessages( "blue van", personIdKey: Key( _anna ) ) );

        Assert.AreEqual( "The blue one is mine", Words( answer["messages"] ).First() );
        Assert.IsFalse( Instructions( answer ).Contains( "wrote none" ) );
    }

    [TestMethod]
    [DataRow( 1 )]
    [DataRow( 2 )]
    public async Task ASearchInOtherWords_NeverPassesTheHour( int left )
    {
        Say( Commons, _anna, "The blue one is mine" );
        Say( Commons, _me, "A blue sky" );
        Say( Commons, _me, "A van" );
        Allow( true, left );

        var answer = Read( await Skill().SearchMessages( "blue van", personIdKey: Key( _anna ) ) );

        Assert.AreEqual( left, Words( answer["messages"] ).Union( Around( answer ) ).Count() );
        Assert.AreEqual( left, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Last()["p_message_count"] );
        StringAssert.Contains( Instructions( answer ), "There is more." );
    }

    [TestMethod]
    public async Task TheNewestSinceATime_NeverCountAsAllThatIsNew()
    {
        // A new reply under a message older than those read of each conversation is not seen.
        var root = Say( Commons, _anna, "Who brings chairs?", at: new DateTimeOffset( 2026, 12, 14, 12, 0, 0, TimeSpan.Zero ) );
        Enumerable.Range( 1, 50 ).ToList().ForEach( i => Say( Commons, _anna, "Old " + i, at: new DateTimeOffset( 2026, 12, 15, 12, i, 0, TimeSpan.Zero ) ) );
        Say( Commons, _anna, "I can", root, new DateTimeOffset( 2026, 12, 22, 12, 0, 0, TimeSpan.Zero ) );

        var answer = Read( await Skill().ListMessages( since: new DateTime( 2026, 12, 21 ) ) );

        StringAssert.Contains( Instructions( answer ), "New replies to older messages may be missing" );
        StringAssert.Contains( ( string ) answer["nothingFound"], "That does not mean that nothing is new." );
        Assert.IsFalse( Instructions( Read( await Skill().ListMessages() ) ).Contains( "may be missing" ) );
    }

    [TestMethod]
    public async Task ASearchInOneConversation_ThatFindsNothing_StaysInIt()
    {
        Say( Elders, _anna, "Elsewhere" );
        Say( Commons, _anna, "Hello" );

        var answer = Read( await Skill().SearchMessages( "running", conversationIdKey: Key( Commons ) ) );

        CollectionAssert.AreEqual( new[] { "Hello" }, Around( answer, "writtenLast" ) );
        StringAssert.Contains( Instructions( answer ), "the newest messages of this conversation" );
    }

    [TestMethod]
    public async Task TheNewestSinceATime_HoldTheMessageWhoseReplyIsNew()
    {
        var root = Say( Commons, _anna, "Who brings chairs?", at: new DateTimeOffset( 2026, 12, 14, 12, 0, 0, TimeSpan.Zero ) );
        Enumerable.Range( 1, 10 ).ToList().ForEach( i => Say( Commons, _anna, "Old " + i, at: new DateTimeOffset( 2026, 12, 15, 12, i, 0, TimeSpan.Zero ) ) );
        Say( Commons, _anna, "I can", root, new DateTimeOffset( 2026, 12, 22, 12, 0, 0, TimeSpan.Zero ) );

        var messages = Read( await Skill().ListMessages( since: new DateTime( 2026, 12, 21 ) ) )["writtenLast"].Single()["messages"];

        Assert.AreEqual( "Who brings chairs?", ( string ) messages.Single()["text"] );
        Assert.AreEqual( "I can", ( string ) messages[0]["replies"][0]["text"] );
        CollectionAssert.Contains( Around( Read( await Skill().ListMessages() ), "writtenLast" ), "Who brings chairs?", "a reply is as new as a message" );
    }

    [TestMethod]
    public async Task ASearchInOthersWords_ThatFindsMore_SaysSo()
    {
        Enumerable.Range( 1, 3 ).ToList().ForEach( i => Say( Commons, _me, "Ted needs a sitter " + i ) );
        Enumerable.Range( 1, 3 ).ToList().ForEach( i => Say( Commons, _anna, "Ask Ted " + i ) );

        StringAssert.Contains( Instructions( Read( await Skill().SearchMessages( "sitter", personIdKey: Key( _anna ), limit: 2 ) ) ), "There is more." );
        StringAssert.Contains( Instructions( Read( await Skill().SearchMessages( mentionsMe: true, limit: 2 ) ) ), "There is more." );
    }

    [TestMethod]
    [DataRow( 0 )]
    [DataRow( 1 )]
    [DataRow( 2 )]
    public async Task OfPeopleOfOneName_AMessageIsPreparedOnlyAfterAsking_WhateverTheyWrote( int writers )
    {
        var people = new[] { SeedPerson( "Sarah", 40 ), SeedPerson( "Sarah", 50 ) };
        FindPeople( people );
        people.Take( writers ).ToList().ForEach( p => Say( Commons, p, "I am the one who drives the van" ) );

        StringAssert.Contains( Instructions( Read( await Skill().SearchConversations( "sarah" ) ) ), "Before you prepare a message, ask first" );
    }

    #endregion

    #region Who is meant

    private const string TakeTheFirst = "take the first person listed";

    private const string AskWhich = "ask which one is meant";

    /// <summary>
    /// Has the person share a conversation with somebody of a name, or none.
    /// </summary>
    private Person SeedNamesake( string nickName, int roomId, DateTimeOffset? lastMessage, params Person[] others )
    {
        var person = SeedPerson( nickName, 40 );

        if ( lastMessage.HasValue )
        {
            var room = Guid.NewGuid();
            SeedRoom( roomId, room, others.Length > 0 ? "Trip" : "Chat Direct Message", DirectTypeId, false, new[] { _me, person }.Concat( others ).ToArray() );
            _rooms[room] = new List<JObject>();
            _sidebar.Add( new JObject { ["channel_id"] = room.ToString(), ["is_unread"] = false, ["last_message_at"] = lastMessage.Value.ToString( "o" ) } );
        }

        return person;
    }

    private void FindPeople( params Person[] people )
    {
        _platform.On( "chat_search_people", a => new JObject { ["people"] = new JArray( people.Select( p => new JObject { ["person_alias_guid"] = p.PrimaryAliasGuid.ToString(), ["nick_name"] = p.NickName } ).Take( ( int ) a["p_limit"] ) ) } );
    }

    [TestMethod]
    public async Task OfPeopleOfOneName_TheOneThePersonTalksWith_IsFirst_EvenPastTheMostLookedUp()
    {
        var strangers = Enumerable.Range( 0, 12 ).Select( i => SeedPerson( "Sarah", 40 ) ).ToArray();
        var known = SeedNamesake( "Sarah", 9, new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ) );
        FindPeople( strangers.Append( known ).ToArray() );

        var answer = Read( await Skill().SearchConversations( "sarah" ) );

        Assert.AreEqual( Key( known ), ( string ) answer["people"][0]["idKey"] );
        Assert.AreEqual( "direct_message", ( string ) answer["people"][0]["talksIn"] );
        Assert.AreEqual( new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ), DateTimeOffset.Parse( ( string ) answer["people"][0]["lastMessageDateTime"] ) );
        Assert.IsTrue( answer["people"].Skip( 1 ).All( p => p["talksIn"] == null && p["lastMessageDateTime"] == null ) );
        Assert.AreEqual( 11, answer["people"].Count() );
        StringAssert.Contains( Instructions( answer ), TakeTheFirst );
        Assert.IsFalse( Instructions( answer ).Contains( "Sarah" ), "a name is somebody else's words and never stands among the instructions" );
    }

    [TestMethod]
    public async Task OfTwoPeopleThePersonTalksWith_TheAnswerSaysToAsk_TheLatestFirst()
    {
        var group = SeedNamesake( "Sarah", 9, new DateTimeOffset( 2026, 12, 1, 12, 0, 0, TimeSpan.Zero ), _anna );
        var direct = SeedNamesake( "Sarah", 10, new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ) );
        FindPeople( group, SeedPerson( "Sarah", 40 ), direct );

        var answer = Read( await Skill().SearchConversations( "sarah" ) );

        CollectionAssert.AreEqual( new[] { Key( direct ), Key( group ) }, answer["people"].Take( 2 ).Select( p => ( string ) p["idKey"] ).ToList() );
        Assert.AreEqual( "group_message", ( string ) answer["people"][1]["talksIn"] );
        StringAssert.Contains( Instructions( answer ), AskWhich );
        StringAssert.Contains( Instructions( answer ), "Never prepare a message for a guess" );
        Assert.IsFalse( Instructions( answer ).Contains( TakeTheFirst ) );
    }

    [TestMethod]
    public async Task OfStrangersOfOneName_TheAnswerSaysToLookFirst_AndThenToAsk()
    {
        FindPeople( SeedPerson( "Sarah", 40 ), SeedPerson( "Sarah", 50 ) );

        var answer = Read( await Skill().SearchConversations( "sarah" ) );

        StringAssert.Contains( Instructions( answer ), "Search for what is asked with SearchMessages" );
        StringAssert.Contains( Instructions( answer ), AskWhich );

        FindPeople( SeedPerson( "Sarah", 40 ) );
        Assert.IsFalse( Instructions( Read( await Skill().SearchConversations( "sarah" ) ) ).Contains( AskWhich ) );
    }

    [TestMethod]
    [DataRow( "Sar Sm" )]
    [DataRow( "smi  SAR" )]
    [DataRow( "Sarah" )]
    [DataRow( "arah" )]
    public async Task TheFirstPerson_IsTheOneThePersonTalksWith_WhereTheAnswerSaysToTakeThem( string query )
    {
        var known = SeedNamesake( "Sarah", 9, new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ) );
        var stranger = SeedPerson( "Sarah", 40 );
        known.LastName = "Smith";
        stranger.LastName = "Smart";
        FindPeople( stranger, known );

        var answer = Read( await Skill().SearchConversations( query ) );

        StringAssert.Contains( Instructions( answer ), TakeTheFirst );
        CollectionAssert.AreEqual( new[] { Key( known ), Key( stranger ) }, answer["people"].Select( p => ( string ) p["idKey"] ).ToList() );
        Assert.IsNotNull( answer["people"][0]["talksIn"] );
    }

    [TestMethod]
    public async Task SomebodyThePersonTalksWith_IsFoundByTheStartOfEachName_WhereThePlatformsFewLeaveThemOut()
    {
        var known = SeedNamesake( "Sarah", 9, new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ) );
        known.LastName = "Smith";
        var stranger = SeedPerson( "Sarah", 40 );
        FindPeople( stranger );

        CollectionAssert.AreEqual( new[] { Key( known ), Key( stranger ) }, Read( await Skill().SearchConversations( "Sar Sm" ) )["people"].Select( p => ( string ) p["idKey"] ).ToList() );

        // Every word begins one of the name's, as in the platform's own search.
        CollectionAssert.AreEqual( new[] { Key( stranger ) }, Read( await Skill().SearchConversations( "Sar Jones" ) )["people"].Select( p => ( string ) p["idKey"] ).ToList() );
    }

    [TestMethod]
    public async Task ToTakeTheFirst_IsForReading_AndAMessageIsPreparedOnlyAfterAsking()
    {
        FindPeople( SeedPerson( "Sarah", 40 ), SeedNamesake( "Sarah", 9, new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ) ) );

        var instructions = Instructions( Read( await Skill().SearchConversations( "sarah" ) ) );

        StringAssert.Contains( instructions, "To read, take the first person listed" );
        StringAssert.Contains( instructions, "that AI may see" );
        StringAssert.Contains( instructions, "Before you prepare a message, ask first" );
        StringAssert.Contains( instructions, "Say their full name" );
    }

    [TestMethod]
    [DataRow( true )]
    [DataRow( false )]
    public async Task SomebodyWhoLeftAGroupMessage_OrIsBlockedInIt_IsNotAPersonTalkedWith( bool isBlocked )
    {
        var stranger = SeedPerson( "Sarah", 40 );
        var other = SeedNamesake( "Sarah", 9, new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ), _anna );
        FindPeople( stranger );
        StringAssert.Contains( Instructions( Read( await Skill().SearchConversations( "sarah" ) ) ), TakeTheFirst );

        if ( isBlocked )
        {
            _blocked.Add( other );
        }
        else
        {
            _rockContext.Set<GroupMember>().Single( m => m.PersonId == other.Id ).GroupMemberStatus = GroupMemberStatus.Inactive;
        }

        var answer = Read( await Skill().SearchConversations( "sarah" ) );

        Assert.AreEqual( Key( stranger ), ( string ) answer["people"].Single()["idKey"] );
        Assert.IsNull( answer["people"][0]["talksIn"] );
        Assert.IsNull( answer["instructions"]?.FirstOrDefault( i => ( ( string ) i ).Contains( TakeTheFirst ) ) );
    }

    [TestMethod]
    [DataRow( "closed" )]
    [DataRow( "blocked" )]
    [DataRow( "private off" )]
    public async Task AConversationClosedToAi_TellsNothingOfWhomThePersonTalksWith( string kind )
    {
        Allow( kind != "private off" );
        var other = SeedPerson( "Sarah", 40 );
        var known = SeedNamesake( "Sarah", 9, new DateTimeOffset( 2026, 12, 20, 12, 0, 0, TimeSpan.Zero ) );
        var row = _sidebar.Last();
        var room = Guid.Parse( ( string ) row["channel_id"] );
        FindPeople( other, known );
        _pastPeople[room] = PastPeople( room, kind != "closed", MembersOf( room ) );
        row["can_post_code"] = kind == "blocked" ? "authz.dm_blocked" : null;
        var closed = Read( await Skill().SearchConversations( "sarah" ) )["people"];

        _sidebar.Remove( row );
        Assert.AreEqual( Read( await Skill().SearchConversations( "sarah" ) )["people"].ToString(), closed.ToString() );
        Assert.IsTrue( closed.All( p => p["talksIn"] == null ) );
    }

    [TestMethod]
    public async Task ThePersonsConversations_SayWhenTheyWereLastUsed_AndAChannelDoesNot()
    {
        // In a channel the last to write may be somebody withheld.
        _sidebar.ForEach( r => r["last_message_at"] = "2026-12-20T12:00:00+00:00" );

        var conversations = Read( await Skill().SearchConversations() )["conversations"];

        Assert.IsNotNull( conversations.Single( c => ( string ) c["kind"] == "direct_message" )["lastMessageDateTime"] );
        Assert.IsTrue( conversations.Where( c => ( string ) c["kind"] == "channel" ).All( c => c["lastMessageDateTime"] == null ) );
    }

    #endregion

    #region Other words

    private const string MoreNear = "There is more. Search for one of the words alone, or in one conversation or a shorter time, before saying that there is nothing else.";

    private const string TryOtherWords = "search once with other words joined by or";

    [TestMethod]
    [DataRow( "anyone bring chair" )]
    [DataRow( "chair" )]
    [DataRow( "Ted chair" )]
    public async Task ASearchWithNoHit_GivesWhatHoldsOneOfTheWords_AndSaysSo( string query )
    {
        Say( Commons, _anna, "Nothing about it" );
        var root = Say( Commons, _anna, "Two chairs are missing" );
        Say( Commons, _anna, "I have them", root );

        var answer = Read( await Skill().SearchMessages( query ) );

        Assert.AreEqual( "Two chairs are missing", ( string ) answer["messages"].Single()["text"] );
        CollectionAssert.AreEqual( new[] { "I have them" }, Words( answer["messages"].Single()["replies"] ) );
        StringAssert.Contains( Instructions( answer ), "These hold only some of the words" );
        Assert.IsNull( answer["nothingFound"] );
        Assert.AreEqual( 2, _platform.CallsOf( "chat_search_messages" ).Count );
    }

    [TestMethod]
    public async Task ASearchWithNoHit_GivesFewNearOnes()
    {
        for ( var i = 0; i < 60; i++ )
        {
            Say( Commons, _anna, "chairs " + i );
        }

        var answer = Read( await Skill().SearchMessages( "missing chairs" ) );

        Assert.AreEqual( 10, answer["messages"].Count() );
        Assert.IsNull( answer["nextCursor"] );
        StringAssert.Contains( Instructions( answer ), MoreNear );

        // The newest thirty of the conversation, the ten among them.
        Assert.AreEqual( 30, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Last()["p_message_count"] );
    }

    [TestMethod]
    [DataRow( false )]
    [DataRow( true )]
    public async Task ASecondLook_ThatDidNotEnd_SaysSo_AndHowToGoOn( bool isOneFound )
    {
        Say( Commons, _anna, "Two chairs are missing" );
        for ( var i = 0; i < 310; i++ )
        {
            Say( Commons, _noah, "chairs " + i );
        }

        if ( isOneFound )
        {
            Say( Commons, _anna, "More chairs" );
        }

        var answer = Read( await Skill().SearchMessages( "bring chairs" ) );

        CollectionAssert.AreEqual( isOneFound ? new[] { "More chairs" } : new string[0], Words( answer["messages"] ) );
        Assert.IsNull( answer["nothingFound"] );
        Assert.IsNull( answer["nextCursor"] );
        StringAssert.Contains( Instructions( answer ), MoreNear );
        Assert.IsFalse( Instructions( answer ).Contains( TryOtherWords ) );

        // The way it names does find the older one.
        var single = Read( await Skill().SearchMessages( "chairs" ) );
        StringAssert.Contains( Instructions( single ), MoreToRead );
        CollectionAssert.AreEqual( new[] { "Two chairs are missing" }, Words( Read( await Skill().SearchMessages( "chairs", cursor: ( string ) single["nextCursor"] ) )["messages"] ) );
    }

    [TestMethod]
    public async Task ASearchThatFindsNothing_SaysWhatToTryNext_WhetherSomethingWasWithheldOrNot()
    {
        var nobody = Read( await Skill().SearchMessages( "missing chairs" ) );
        Say( Commons, _noah, "missing chairs" );
        Say( Commons, _noah, "a chair" );

        Assert.AreEqual( nobody.ToString(), Read( await Skill().SearchMessages( "missing chairs" ) ).ToString() );
        StringAssert.Contains( Instructions( nobody ), TryOtherWords );
        StringAssert.Contains( Instructions( nobody ), "Say what you looked at." );

        // A list of mentions has no words to change.
        Assert.IsNull( Read( await Skill().SearchMessages( mentionsMe: true ) )["instructions"] );
    }

    [TestMethod]
    [DataRow( "\"missing chairs\"" )]
    [DataRow( "chairs -missing" )]
    public async Task ASearchThatIsExact_IsNotWidened( string query )
    {
        Say( Commons, _anna, "chair missing" );

        Assert.AreEqual( 0, Read( await Skill().SearchMessages( query ) )["messages"].Count() );
        Assert.AreEqual( 1, _platform.CallsOf( "chat_search_messages" ).Count );
    }

    [TestMethod]
    public async Task ASearch_TakesOtherWordsJoinedByOr_BesideThePersonsNameToo()
    {
        Say( Commons, _anna, "Two benches" );
        SayTo( Commons, _anna, "bring seats" );
        SayTo( Commons, _anna, "thank you" );

        CollectionAssert.AreEqual( new[] { "@Ted Decker bring seats", "Two benches" }, Words( Read( await Skill().SearchMessages( "one or two or three or seats or stools or sofas or benches" ) )["messages"] ) );
        CollectionAssert.AreEqual( new[] { "@Ted Decker bring seats", "Two benches" }, Words( Read( await Skill().SearchMessages( "Ted seats or benches" ) )["messages"] ) );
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

        // One question more would tell by the time it takes.
        Assert.AreEqual( 0, _platform.CallsOf( "chat_ai_get_past_people" ).Count );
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
