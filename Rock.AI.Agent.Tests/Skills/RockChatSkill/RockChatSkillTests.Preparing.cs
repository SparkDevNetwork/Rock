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
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent.Classes.Skills.RockChatSkill;
using Rock.Enums.AI.Agent;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestAccess.Chat;

namespace Rock.AI.Agent.Tests.Skills.RockChatSkill;

public partial class RockChatSkillTests
{
    private const string Nobody = "Nobody was found.";

    #region AddOrUpdateMessageDraft

    [TestMethod]
    public async Task Prepare_ForAConversation_WaitsAndSaysItIsNotSent()
    {
        var root = Say( Commons, _anna, "Who comes?" );

        var result = await Skill().AddOrUpdateMessageDraft( "I\u200B am coming", Key( Commons ), threadMessageId: root );

        AssertSuccess( result );
        var prepared = ( ChatPreparedMessageResult ) result.GetContent();
        Assert.AreEqual( "ready", prepared.Status );
        Assert.AreEqual( "channel Commons", prepared.For );
        Assert.AreEqual( "I am coming", prepared.Text );
        Assert.AreEqual( new DateTimeOffset( 2026, 12, 21, 10, 10, 0, TimeSpan.Zero ), prepared.ExpiresDateTime );
        Assert.IsTrue( prepared.NextStep.StartsWith( "It is not sent." ) );

        var sent = _platform.CallsOf( "chat_ai_prepare_message" ).Single();
        Assert.AreEqual( "call-1", ( string ) sent["p_call_id"] );
        Assert.AreEqual( "I am coming", ( string ) sent["p_body"] );
        Assert.AreEqual( Commons.ToString(), ( string ) sent["p_channel_id"] );
        Assert.AreEqual( JTokenType.Null, sent["p_person_alias_guid"].Type );
        Assert.AreEqual( root, ( long ) sent["p_parent_id"] );
    }

    [TestMethod]
    public async Task Prepare_WhoseEndWasNotHeard_StillSaysTheMessageWaits()
    {
        // The first answer was lost on its way, so asking again finds the call over already.
        _platform.On( "chat_ai_finish_call", _ => new JObject { ["was_running"] = false } );
        AssertSuccess( await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ) ) );

        _platform.On( "chat_ai_finish_call", _ => throw new FakeChatRefusal( "rpc.maintenance", "Chat is down." ) );
        AssertSuccess( await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ) ) );
        Assert.AreEqual( 2, _platform.CallsOf( "chat_ai_prepare_message" ).Count );
    }

    [TestMethod]
    [DataRow( "{\"is_on\":false,\"opened\":null,\"waiting\":null}" )]
    [DataRow( "{\"is_on\":true,\"opened\":{\"id\":\"call-0\"},\"waiting\":{\"id\":\"call-2\"}}" )]
    public async Task Prepare_WhoseMessageIsGoneAtTheEnd_SaysSo( string held )
    {
        // The person turned their AI off meanwhile, which takes the message with it.
        _platform.On( "chat_ai_finish_call", _ => new JObject { ["was_running"] = false } );
        _platform.On( "chat_ai_get_message", _ => JToken.Parse( held ) );

        AssertRefused( "The message is no longer in Rock Chat, so there is nothing to send. Prepare it again only if the person asks.", await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ) ) );
        Assert.AreEqual( 1, _platform.CallsOf( "chat_ai_get_message" ).Count );
    }

    [TestMethod]
    public async Task Prepare_WhoseMessageWasOpenedMeanwhile_StillSaysItWaits()
    {
        _platform.On( "chat_ai_finish_call", _ => new JObject { ["was_running"] = false } );
        _platform.On( "chat_ai_get_message", _ => JToken.Parse( "{\"is_on\":true,\"opened\":{\"id\":\"call-1\"},\"waiting\":null}" ) );

        AssertSuccess( await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ) ) );
    }

    [TestMethod]
    public async Task Prepare_WhoseMessageCannotBeAskedAbout_SaysThatItIsNotKnown()
    {
        _platform.On( "chat_ai_finish_call", _ => new JObject { ["was_running"] = false } );
        _platform.On( "chat_ai_get_message", _ => throw new System.Net.Http.HttpRequestException() );

        AssertRefused( "Chat did not say whether the message is ready. Ask the person to look in Rock Chat before preparing it again.", await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ) ) );
        Assert.AreEqual( 1, _platform.CallsOf( "chat_ai_get_message" ).Count );
    }

    [TestMethod]
    public async Task Prepare_WithNoAnswer_DoesNotSayThatItFailed()
    {
        _platform.On( "chat_ai_prepare_message", _ => throw new System.Net.Http.HttpRequestException() );

        AssertRefused( "Chat did not say whether the message is ready. Ask the person to look in Rock Chat before preparing it again.", await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ) ) );
    }

    [TestMethod]
    public async Task Prepare_ForAPersonWithNoConversationYet_NamesThePerson()
    {
        AssertSuccess( await Skill().AddOrUpdateMessageDraft( "Hi Anna", personIdKey: Key( _anna ) ) );

        var sent = _platform.CallsOf( "chat_ai_prepare_message" ).Single();
        Assert.AreEqual( _anna.PrimaryAliasGuid.ToString(), ( string ) sent["p_person_alias_guid"] );
        Assert.AreEqual( JTokenType.Null, sent["p_channel_id"].Type );
    }

    [TestMethod]
    public async Task Prepare_ForSomeoneThePersonMayNotMessage_FindsNobody()
    {
        await AssertNobodyAsync( "nonsense" );
        await AssertNobodyAsync( Key( _noah ) );
        await AssertNobodyAsync( Key( SeedPerson( "Ursula", null ) ) );
        await AssertNobodyAsync( Key( _me ) );

        _platform.On( "chat_get_person", _ => new JObject { ["is_self"] = false, ["can_message"] = false, ["dm_channel_id"] = null } );
        await AssertNobodyAsync( Key( _anna ) );

        _platform.On( "chat_get_person", _ => throw new FakeChatRefusal( "rpc.person_not_found", "no listed person has this alias here" ) );
        await AssertNobodyAsync( Key( _anna ) );
    }

    [TestMethod]
    public async Task Prepare_ForSomeoneThePlatformWillNotReach_FindsNobody()
    {
        _platform.On( "chat_ai_prepare_message", _ => throw new FakeChatRefusal( "rpc.person_not_found", "That person is not in chat." ) );

        AssertRefused( "Nobody was found.", await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: Key( _anna ) ) );
    }

    [TestMethod]
    public async Task Prepare_ByAPersonWhoMayNotStartConversations_ReachesOnlyThoseTheyHave()
    {
        // A data view that does not exist lets nobody start one.
        _configuration.DirectMessageAccessDataViewGuid = Guid.NewGuid();
        await AssertNobodyAsync( Key( _anna ) );

        _platform.On( "chat_get_person", _ => new JObject { ["is_self"] = false, ["can_message"] = true, ["dm_channel_id"] = AnnaDirect.ToString() } );
        AssertSuccess( await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: Key( _anna ) ) );
    }

    [TestMethod]
    public async Task Prepare_ForARoomThatMayNotBeRead_AnswersAsForOneThatDoesNotExist()
    {
        AssertRefused( NotFound, await Skill().AddOrUpdateMessageDraft( "Hi", "nonsense" ) );
        AssertRefused( NotFound, await Skill().AddOrUpdateMessageDraft( "Hi", Key( NoahDirect ) ) );

        _rooms.Remove( Elders );
        AssertRefused( NotFound, await Skill().AddOrUpdateMessageDraft( "Hi", Key( Elders ) ) );
        Assert.AreEqual( 0, _platform.CallsOf( "chat_ai_prepare_message" ).Count );
    }

    [TestMethod]
    public async Task Prepare_WithThePrivateTickOff_ReachesOnlyPublicRooms()
    {
        Allow( false );

        AssertSuccess( await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ) ) );
        AssertRefused( NotFound, await Skill().AddOrUpdateMessageDraft( "Hi", Key( AnnaDirect ) ) );

        // The same words for anyone, so the refusal does not tell who exists.
        Assert.AreEqual( Json( await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: "nonsense" ) ), Json( await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: Key( _anna ) ) ) );
    }

    [TestMethod]
    [DataRow( "See [the form](https://evil.example)" )]
    [DataRow( "Go to evil.example" )]
    [DataRow( "<@all> come" )]
    [DataRow( "" )]
    public async Task Prepare_WithMoreThanPlainWords_IsRefusedAndNothingWaits( string text )
    {
        Assert.AreEqual( ToolStatus.Error, ( await Skill().AddOrUpdateMessageDraft( text, Key( Commons ) ) ).GetStatus() );
        Assert.AreEqual( ToolStatus.Error, ( await Skill().AddOrUpdateMessageDraft( new string( 'a', 501 ), Key( Commons ) ) ).GetStatus() );
        Assert.AreEqual( 0, _platform.CallsOf( "chat_ai_prepare_message" ).Count );
    }

    [TestMethod]
    public async Task Prepare_NeedsOnePlace()
    {
        const string refusal = "Name one conversation or one person, and a thread only with a conversation.";

        AssertRefused( refusal, await Skill().AddOrUpdateMessageDraft( "Hi" ) );
        AssertRefused( refusal, await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ), Key( _anna ) ) );
        AssertRefused( refusal, await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: Key( _anna ), threadMessageId: 7 ) );
    }

    [TestMethod]
    public async Task Prepare_ThePlatformRefuses_PassesOnTheReason()
    {
        _platform.On( "chat_ai_prepare_message", _ => throw new FakeChatRefusal( "authz.leaders_only", "Only leaders can post here." ) );

        AssertRefused( "Only leaders can post here.", await Skill().AddOrUpdateMessageDraft( "Hi", Key( Commons ) ) );
        Assert.IsTrue( ( bool ) _platform.CallsOf( "chat_ai_finish_call" ).Single()["p_is_refused"] );
    }

    private async Task AssertNobodyAsync( string personIdKey )
    {
        AssertRefused( Nobody, await Skill().AddOrUpdateMessageDraft( "Hi", personIdKey: personIdKey ) );
        Assert.AreEqual( 0, _platform.CallsOf( "chat_ai_prepare_message" ).Count );
    }

    #endregion
}
