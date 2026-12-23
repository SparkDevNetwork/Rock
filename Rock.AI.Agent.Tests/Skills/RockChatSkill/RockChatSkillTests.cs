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
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestAccess.Chat;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;
using Rock.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;

using ChatSkill = Rock.AI.Agent.Skills.RockChatSkill;
using Group = Rock.Model.Group;

namespace Rock.AI.Agent.Tests.Skills.RockChatSkill;

/// <summary>
/// What a person's AI is given and can do through <see cref="ChatSkill"/>, against a platform that
/// answers from memory. The rules of the gate and the filter have tests of their own.
/// </summary>
[TestClass]
public partial class RockChatSkillTests
{
    private const string Notice = "Some messages may not be shown.";

    private const int AgentId = 5;

    private const int DirectTypeId = 40;

    private const int ChannelTypeId = 41;

    private static readonly Guid AgentGuid = Guid.NewGuid();

    private static readonly Guid Commons = Guid.NewGuid();

    private static readonly Guid Elders = Guid.NewGuid();

    private static readonly Guid AnnaDirect = Guid.NewGuid();

    private static readonly Guid NoahDirect = Guid.NewGuid();

    private TestHelper.RockAppScope _scope;

    private RockContext _rockContext;

    private RockRequestContext _request;

    private FakeChatPlatform _platform;

    private ChatPlatformConfiguration _configuration;

    private Person _me;

    private Person _anna;

    private Person _noah;

    // The platform's rooms, each message oldest first.
    private Dictionary<Guid, List<JObject>> _rooms;

    private List<JObject> _sidebar;

    // Who the platform says was ever in a direct message, where it is not who Rock has in it.
    private Dictionary<Guid, JObject> _pastPeople;

    // Whom the person blocked, whom the platform leaves out of its own search.
    private readonly List<Person> _blocked = new List<Person>();

    // The threads the person follows, by their first message, each with the last reply they read.
    private readonly Dictionary<long, long> _threadsReadTo = new Dictionary<long, long>();

    private int _nextId = 100;

    // The time the next calls may read, and may take in all, or null for the usual.
    private CancellationTokenSource _readTime;

    private CancellationTokenSource _callTime;

    [TestInitialize]
    public void TestInitialize()
    {
        var accessor = new Mock<IRockRequestContextAccessor>();
        accessor.Setup( a => a.RockRequestContext ).Returns( () => _request );

        _scope = TestHelper.CreateScopedRockApp( services => services.AddSingleton( accessor.Object ) );
        _rockContext = _scope.App.CreateRockContext();

        _me = SeedPerson( "Ted", 40 );
        _anna = SeedPerson( "Anna", 35 );
        _noah = SeedPerson( "Noah", 12 );

        SeedRooms();
        SeedAgent( typeof( ChatSkill ) );

        _request = new RockRequestContext( new TrackingResponseContext() );
        _request.SetCurrentIdentity( _me, new UserLogin { Id = 7, UserName = "ted", PersonId = _me.Id, Person = _me, IsConfirmed = true } );

        _configuration = new ChatPlatformConfiguration
        {
            TenantId = Guid.NewGuid(),
            PrivateKey = "{\"kty\":\"EC\"}",
            ProjectUrl = "http://127.0.0.1:54321",
            PublishableKey = "sb_publishable_test",
            Kid = "kid-1",
            IsAiConnectionAllowed = true
        };

        _platform = new FakeChatPlatform();
        SeedPlatform();
        Allow( true );
    }

    [TestCleanup]
    public void TestCleanup()
    {
        _scope.Dispose();
    }

    #region Every tool

    private static IEnumerable<object[]> ReadingTools => new[] { "unread", "read", "search", "mentions", "rooms" }.Select( t => new object[] { t } );

    private static IEnumerable<object[]> AllTools => ReadingTools.Append( new object[] { "prepare" } );

    [TestMethod]
    [DynamicData( nameof( AllTools ) )]
    public async Task ATool_IsBegunAndFinishedOnce_AndOnlyReads( string tool )
    {
        Say( Commons, _anna, "Hello" );

        AssertSuccess( await CallAsync( tool ) );

        var called = _platform.Calls.Select( c => c.FunctionName ).ToList();
        Assert.AreEqual( "chat_ai_begin_call", called.First() );
        Assert.AreEqual( "chat_ai_finish_call", called.Last() );
        Assert.AreEqual( 1, called.Count( c => c == "chat_ai_begin_call" ) );
        Assert.AreEqual( 1, called.Count( c => c == "chat_ai_finish_call" ) );

        // Everything a tool may ask of the platform. A function that sends, marks read or tells
        // that somebody types is not here, and must never be.
        var allowed = new[]
        {
            "chat_ai_begin_call", "chat_ai_finish_call", "chat_ai_prepare_message", "chat_get_bootstrap", "chat_get_history",
            "chat_get_thread_history", "chat_ai_get_past_people", "chat_ai_get_threads", "chat_ai_list_unread_threads", "chat_list_threads", "chat_list_mentions", "chat_search_messages","chat_search_people", "chat_list_directory", "chat_get_person"
        };
        Assert.AreEqual( 0, called.Except( allowed ).Count(), string.Join( ", ", called.Except( allowed ) ) );
    }

    [TestMethod]
    [DynamicData( nameof( ReadingTools ) )]
    public async Task AReadingTool_StoppedWhileItRan_GivesNothing( string tool )
    {
        Say( Commons, _anna, "Hello" );
        _platform.On( "chat_ai_finish_call", _ => new JObject { ["was_running"] = false } );

        var result = await CallAsync( tool );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsFalse( JsonSerializer.Serialize( result ).Contains( "Hello" ) );
    }

    [TestMethod]
    [DynamicData( nameof( AllTools ) )]
    public async Task ATool_WhoseTimeIsUp_SaysSoAndIsFinished( string tool )
    {
        // The time runs out as the first thing after the gate is read.
        _readTime = new CancellationTokenSource();
        foreach ( var name in new[] { "chat_get_bootstrap", "chat_get_history", "chat_search_messages", "chat_list_mentions" } )
        {
            _platform.On( name, _ =>
            {
                _readTime.Cancel();
                throw new System.Net.Http.HttpRequestException();
            } );
        }

        AssertRefused( "Chat took too long to answer. Try again in a minute, or ask for less.", await CallAsync( tool ) );
        Assert.IsTrue( ( bool ) _platform.CallsOf( "chat_ai_finish_call" ).Single()["p_is_refused"] );
    }

    [TestMethod]
    public async Task ACall_WhoseEndTakesTooLong_StopsAndGivesNothing()
    {
        Say( Commons, _anna, "Hello" );
        _callTime = new CancellationTokenSource();
        _platform.On( "chat_ai_finish_call", _ =>
        {
            _callTime.Cancel();
            throw new System.Net.Http.HttpRequestException();
        } );

        AssertRefused( "Chat could not be reached. Try again in a minute.", await Skill().ListMessages( Key( Commons ) ) );
        Assert.AreEqual( 1, _platform.CallsOf( "chat_ai_finish_call" ).Count, "asked again after the time was up" );
    }

    [TestMethod]
    [DynamicData( nameof( AllTools ) )]
    public async Task ATool_KeepsNothingInTheAssistantsHistory( string tool )
    {
        Say( Commons, _anna, "Hello" );

        Assert.IsNull( ( await CallAsync( tool ) ).GetHistoryContent() );

        _platform.On( "chat_ai_begin_call", _ => throw new FakeChatRefusal( "authz.ai_off", "It is off." ) );
        Assert.IsNull( ( await CallAsync( tool ) ).GetHistoryContent() );
    }

    [TestMethod]
    [DynamicData( nameof( ReadingTools ) )]
    public async Task AReadingTool_SaysTheNeutralSentenceOnce_WithheldOrNot( string tool )
    {
        Assert.AreEqual( 1, CountNotices( await CallAsync( tool ) ), "an empty answer" );

        Say( Commons, _anna, "Hello" );
        Assert.AreEqual( 1, CountNotices( await CallAsync( tool ) ), "nothing withheld" );

        Say( Commons, _noah, "Hello" );
        Assert.AreEqual( 1, CountNotices( await CallAsync( tool ) ), "something withheld" );
    }

    [TestMethod]
    [DynamicData( nameof( AllTools ) )]
    public async Task ATool_BesideAnotherSkill_IsRefusedBeforeAnything( string tool )
    {
        SeedSkill( 2, typeof( Rock.AI.Agent.Skills.PrayerSkill ) );

        AssertRefused( "Chat cannot be used by an AI agent that has other skills.", await CallAsync( tool ) );
        Assert.AreEqual( 0, _platform.Calls.Count );
    }

    [TestMethod]
    [DynamicData( nameof( AllTools ) )]
    public async Task ATool_TheGateRefuses_ReadsNothing( string tool )
    {
        _configuration.IsAiConnectionAllowed = false;
        AssertRefused( "Your organization does not let AI use chat.", await CallAsync( tool ) );
        Assert.AreEqual( 0, _platform.Calls.Count );

        _configuration.IsAiConnectionAllowed = true;
        _platform.On( "chat_ai_begin_call", _ => throw new FakeChatRefusal( "authz.ai_off", "It is off." ) );
        AssertRefused( "It is off.", await CallAsync( tool ) );
        Assert.AreEqual( "chat_ai_begin_call", _platform.Calls.Single().FunctionName );
    }

    [TestMethod]
    [DynamicData( nameof( AllTools ) )]
    public async Task ATool_ThatFails_IsFinishedAndTellsNothingOfInside( string tool )
    {
        foreach ( var name in new[] { "chat_get_bootstrap", "chat_get_history", "chat_search_messages", "chat_list_mentions" } )
        {
            _platform.On( name, _ => JToken.Parse( "{\"messages\":[{\"id\":\"secret words\"}],\"channels\":[{\"is_unread\":\"secret words\",\"channel_id\":7}],\"results\":[{\"message\":{\"id\":\"secret words\"},\"channel_id\":\"" + Commons + "\"}],\"mentions\":[{\"message\":{\"id\":\"secret words\"}}]}" ) );
        }

        var result = await CallAsync( tool );

        Assert.IsFalse( Json( result ).Contains( "secret" ) );
        var finished = _platform.CallsOf( "chat_ai_finish_call" ).Single();
        Assert.AreEqual( 0, ( int ) finished["p_message_count"] );
        Assert.AreEqual( result.GetStatus() == ToolStatus.Error, ( bool ) finished["p_is_refused"] );
    }

    [TestMethod]
    public async Task ACall_TellsThePlatformHowManyMessagesItGave()
    {
        Say( Commons, _anna, "One" );
        Say( Commons, _noah, "Two" );
        Say( Commons, _anna, "Three" );

        await CallAsync( "read" );

        // Twenty messages, and room for thirty replies beside them.
        Assert.AreEqual( 50, ( int ) _platform.CallsOf( "chat_ai_begin_call" ).Single()["p_max_messages"] );
        Assert.AreEqual( Commons.ToString(), ( string ) _platform.CallsOf( "chat_ai_begin_call" ).Single()["p_channel_id"] );
        Assert.AreEqual( 2, ( int ) _platform.CallsOf( "chat_ai_finish_call" ).Single()["p_message_count"] );
    }

    #endregion

    #region Support

    private Task<AgentToolResult> CallAsync( string tool )
    {
        switch ( tool )
        {
            case "unread": return Skill().ListUnreadConversations();
            case "read": return Skill().ListMessages( Key( Commons ) );
            case "search": return Skill().SearchMessages( "hello" );
            case "mentions": return Skill().SearchMessages( mentionsMe: true );
            case "rooms": return Skill().SearchConversations( "Com" );
            default: return Skill().AddOrUpdateMessageDraft( "I am coming", Key( Commons ) );
        }
    }

    /// <summary>
    /// The skill as an outside app the person accepted a day ago finds it.
    /// </summary>
    private ChatSkill Skill( Person person = null )
    {
        var agent = new TestAgentRequestContext( _rockContext, person ?? _me, AgentType.Mcp, agentId: AgentId, agentGuid: AgentGuid,
            signInKind: RequestSignInKind.OAuth, clientId: "app", scopes: new[] { "mcp:invoke" }, signInAgentGuid: AgentGuid, consentDateTime: RockDateTime.Now.AddDays( -1 ) );
        var skill = AgentSkillTestFactory.CreateSkill<ChatSkill>( _scope.App, agent );

        skill.Client = new ChatPersonClient( _platform )
        {
            ReadConfiguration = () => _configuration,
            SignToken = ( p, c ) => new ChatChurchTokenBag { ChurchToken = "church-token" },
            Wait = ( duration, cancellationToken ) => Task.CompletedTask
        };

        skill.Clock = () => new DateTime( 2026, 12, 22, 9, 5, 0 );
        skill.StartTime = time => ( time == ChatSkill.ReadingTime ? _readTime : _callTime ) ?? new CancellationTokenSource( time );

        return skill;
    }

    private void Allow( bool isPrivateAllowed, int maxMessages = 1000 )
    {
        _platform.On( "chat_ai_begin_call", _ => new JObject { ["call_id"] = "call-1", ["is_private_allowed"] = isPrivateAllowed, ["max_messages"] = maxMessages } );
    }

    private string Key( Guid room )
    {
        return IdHasher.Instance.GetHash( _rockContext.Set<Group>().First( g => g.Guid == room ).Id );
    }

    private static string Key( Person person )
    {
        return IdHasher.Instance.GetHash( person.Id );
    }

    private static string Json( AgentToolResult result )
    {
        return JsonSerializer.Serialize( result );
    }

    private static int CountNotices( AgentToolResult result )
    {
        AssertSuccess( result );
        return Json( result ).Split( new[] { Notice }, StringSplitOptions.None ).Length - 1;
    }

    private static void AssertSuccess( AgentToolResult result )
    {
        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new List<string>() ) );
    }

    private static void AssertRefused( string sentence, AgentToolResult result )
    {
        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.AreEqual( sentence, result.GetErrorMessages().Single() );
        Assert.IsNull( result.GetContent() );
    }

    private Person SeedPerson( string nickName, int? age )
    {
        var id = _nextId++;
        var person = new Person { Id = id, NickName = nickName, LastName = "Decker", PrimaryAliasGuid = Guid.NewGuid() };
        if ( age.HasValue )
        {
            person.BirthMonth = 1;
            person.BirthDay = 1;
            person.BirthYear = RockDateTime.Now.Year - age.Value;
        }

        _rockContext.Set<Person>().Add( person );
        _rockContext.Set<PersonAlias>().Add( new PersonAlias { Id = id, PersonId = id, Person = person, Guid = person.PrimaryAliasGuid.Value, AliasPersonId = id } );

        return person;
    }

    private void SeedRooms()
    {
        _rockContext.Set<GroupType>().Add( new GroupType { Id = DirectTypeId, Guid = Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid(), Name = "Direct" } );
        _rockContext.Set<GroupType>().Add( new GroupType { Id = ChannelTypeId, Guid = Guid.NewGuid(), Name = "Channel", IsChatAllowed = true } );

        // Chat lets nobody in where the list of people it bans is missing.
        _rockContext.Set<Group>().Add( new Group { Id = 99, Guid = Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), Name = "Chat Ban List" } );

        SeedRoom( 1, Commons, "Commons", ChannelTypeId, true );
        SeedRoom( 2, Elders, "Elders", ChannelTypeId, false );
        SeedRoom( 3, AnnaDirect, "Chat Direct Message", DirectTypeId, false, _me, _anna );
        SeedRoom( 4, NoahDirect, "Chat Direct Message", DirectTypeId, false, _me, _noah );

        _rooms = new[] { Commons, Elders, AnnaDirect, NoahDirect }.ToDictionary( r => r, r => new List<JObject>() );
        _pastPeople = new Dictionary<Guid, JObject>();
        _sidebar = _rooms.Keys.Select( r => new JObject { ["channel_id"] = r.ToString(), ["is_member"] = true, ["is_unread"] = true, ["can_post_code"] = null } ).ToList();
    }

    private void SeedRoom( int id, Guid guid, string name, int groupTypeId, bool isPublic, params Person[] members )
    {
        _rockContext.Set<Group>().Add( new Group { Id = id, Guid = guid, Name = name, GroupTypeId = groupTypeId, IsActive = true, IsChatChannelPublicOverride = isPublic } );

        foreach ( var member in members )
        {
            _rockContext.Set<GroupMember>().Add( new GroupMember { Id = _nextId++, GroupId = id, PersonId = member.Id, Person = member, GroupMemberStatus = GroupMemberStatus.Active } );
        }
    }

    private void SeedAgent( Type skillType )
    {
        var agent = new AIAgent { Id = AgentId, Guid = AgentGuid, Name = "Rock Chat Assistant (MCP)", AgentType = AgentType.Mcp, AudienceType = AudienceType.Internal };
        agent.SetAdditionalSettings( new Rock.AI.Agent.Mcp.McpAgentSettings { Slug = "rock-chat", IsExcludingSystemSkills = true } );
        _rockContext.Set<AIAgent>().Add( agent );

        SeedSkill( 1, skillType );
    }

    private void SeedSkill( int id, Type skillType )
    {
        var toolGuid = Guid.NewGuid();
        _rockContext.Set<EntityType>().Add( new EntityType { Id = 900 + id, Guid = Guid.NewGuid(), Name = skillType.FullName, AssemblyName = skillType.AssemblyQualifiedName } );

        var skill = new AISkill { Id = id, Guid = Guid.NewGuid(), Name = skillType.Name, CodeEntityTypeId = 900 + id };
        _rockContext.Set<AISkill>().Add( skill );
        _rockContext.Set<AISkillTool>().Add( new AISkillTool { Id = id, Guid = toolGuid, Name = "Tool", AISkillId = id, AISkill = skill, ToolType = ToolType.ExecuteCode } );

        var attached = new AIAgentSkill { Id = id, Guid = Guid.NewGuid(), AIAgentId = AgentId, AISkillId = id, AISkill = skill };
        attached.SetAdditionalSettings( new AgentSkillSettings { EnabledTools = new List<Guid> { toolGuid } } );
        _rockContext.Set<AIAgentSkill>().Add( attached );
    }

    /// <summary>
    /// Has the platform hold a message, as its own functions would answer it.
    /// </summary>
    /// <returns>The message's id.</returns>
    private long Say( Guid room, Person sender, string body, long? threadMessageId = null, DateTimeOffset? at = null, bool isMention = false )
    {
        var id = 1000 + _rooms.Values.Sum( r => r.Count );
        _rooms[room].Add( new JObject
        {
            ["id"] = id,
            ["parent_id"] = threadMessageId,
            ["person_alias_guid"] = sender.PrimaryAliasGuid.ToString(),
            ["sender_nick_name"] = sender.NickName,
            ["message_type"] = "text",
            ["body"] = body,
            ["visibility"] = "visible",
            ["created_at"] = ( at ?? new DateTimeOffset( 2026, 12, 21, 10, 0, 0, TimeSpan.Zero ).AddSeconds( id ) ).ToString( "o" ),
            ["deleted_at"] = null,
            ["mentions_me"] = isMention
        } );

        var root = All( m => ( long ) m["id"] == threadMessageId ).FirstOrDefault().Message;
        if ( root != null )
        {
            root["reply_count"] = ( ( int? ) root["reply_count"] ?? 0 ) + 1;
        }

        return id;
    }

    /// <summary>
    /// Has the platform hold a message that mentions the person, who stands in it as a token and
    /// not as a word.
    /// </summary>
    /// <returns>The message's id.</returns>
    private long SayTo( Guid room, Person sender, string words, long? threadMessageId = null )
    {
        var id = Say( room, sender, $"<@{_me.PrimaryAliasGuid}> {words}", threadMessageId, isMention: true );

        _rooms[room].Last()["pieces"] = new JArray(
            new JObject { ["type"] = "mention", ["person_alias_guid"] = _me.PrimaryAliasGuid.ToString(), ["nick_name"] = "Ted", ["last_name"] = "Decker", ["text"] = "@Ted Decker" },
            new JObject { ["type"] = "text", ["text"] = " " + words } );

        return id;
    }

    /// <summary>
    /// The threads of these first messages, as the platform lists them: by their newest reply.
    /// </summary>
    private JObject ThreadList( IEnumerable<(Guid Room, JObject Message)> roots, JObject arguments )
    {
        var before = arguments["p_before_last_reply_at"]?.Type == JTokenType.String ? DateTimeOffset.Parse( ( string ) arguments["p_before_last_reply_at"] ) : DateTimeOffset.MaxValue;
        var limit = ( int ) arguments["p_limit"];
        var rows = roots
            .Select( r => new { r.Room, Root = r.Message, Last = All( m => ( long? ) m["parent_id"] == ( long ) r.Message["id"] ).LastOrDefault().Message } )
            .Where( r => r.Last != null && DateTimeOffset.Parse( ( string ) r.Last["created_at"] ) < before )
            .OrderByDescending( r => DateTimeOffset.Parse( ( string ) r.Last["created_at"] ) )
            .ToList();

        return new JObject
        {
            ["threads"] = new JArray( rows.Take( limit ).Select( r => new JObject
            {
                ["channel_id"] = r.Room.ToString(),
                ["root"] = r.Root.DeepClone(),
                ["last_reply_at"] = r.Last["created_at"],
                ["has_unread"] = _threadsReadTo.TryGetValue( ( long ) r.Root["id"], out var cursor ) && ( long ) r.Last["id"] > cursor
            } ) ),
            ["has_more"] = rows.Count > limit
        };
    }

    /// <summary>
    /// The followed threads with something new, as the platform lists them: each with the newest new
    /// reply of every other writer and their newest one that mentions the person.
    /// </summary>
    private JObject UnreadThreadList( JObject arguments )
    {
        var list = ThreadList( All( m => _threadsReadTo.ContainsKey( ( long ) m["id"] ) ), new JObject { ["p_before_last_reply_at"] = arguments["p_before_last_reply_at"], ["p_limit"] = int.MaxValue } );
        var threads = new List<JObject>();

        foreach ( var row in list["threads"] )
        {
            var id = ( long ) row["root"]["id"];
            var news = All( m => ( long? ) m["parent_id"] == id && ( long ) m["id"] > _threadsReadTo[id] && ( string ) m["person_alias_guid"] != _me.PrimaryAliasGuid.ToString() ).Select( f => f.Message ).ToList();
            var given = news.Where( m => ( bool ) arguments["p_mentions_only"] == false ).GroupBy( m => ( string ) m["person_alias_guid"] ).Select( g => g.Last() )
                .Union( news.Where( m => ( bool ) m["mentions_me"] ).GroupBy( m => ( string ) m["person_alias_guid"] ).Select( g => g.Last() ) )
                .OrderByDescending( m => ( long ) m["id"] ).ToList();

            if ( given.Count > 0 )
            {
                threads.Add( new JObject
                {
                    ["root_id"] = id,
                    ["channel_id"] = row["channel_id"],
                    ["root"] = row["root"],
                    ["last_reply_at"] = row["last_reply_at"],
                    ["messages"] = new JArray( given.Select( m => m.DeepClone() ) )
                } );
            }
        }

        var limit = ( int ) arguments["p_limit"];
        return new JObject { ["threads"] = new JArray( threads.Take( limit ) ), ["has_more"] = threads.Count > limit };
    }

    /// <summary>
    /// Whether the platform's search finds words in a message: whole words, all of them or those of
    /// one side of an "or", and never the id a mention stands as.
    /// </summary>
    private static bool Holds( string body, string query )
    {
        var text = Regex.Replace( body, "<@[^>]*>", string.Empty );

        return Regex.Split( query, @"\s+or\s+", RegexOptions.IgnoreCase ).Any( side => side.Split( ' ' ).All( w =>
            Regex.IsMatch( text, @"(?<!\w)" + Regex.Escape( w.Trim( '"', '@', '-' ) ) + @"(?!\w)", RegexOptions.IgnoreCase ) != w.StartsWith( "-" ) ) );
    }

    private void SeedPlatform()
    {
        _platform
            .On( "chat_ai_finish_call", _ => new JObject { ["was_running"] = true } )
            .On( "chat_get_bootstrap", _ => new JObject
            {
                ["channels"] = new JArray( _sidebar ),
                ["me"] = new JObject { ["unread_mentions"] = new JArray( All( m => ( bool ) m["mentions_me"] ).Select( f => new JObject { ["channel_id"] = f.Room.ToString(), ["message_id"] = f.Message["id"] } ) ), ["blocked_aliases"] = new JArray( _blocked.Select( p => p.PrimaryAliasGuid.ToString() ) ) }
            } )
            .On( "chat_get_history", a => Page( Readable( a )[ReadRoom( a["p_channel_id"] )].Where( m => m["parent_id"].Type == JTokenType.Null ), a ) )
            .On( "chat_get_thread_history", a =>
            {
                var root = All( m => ( long ) m["id"] == ( long ) a["p_root_id"] ).FirstOrDefault().Message ?? throw new FakeChatRefusal( "rpc.bad_parent" );
                var page = Page( All( m => ( long? ) m["parent_id"] == ( long ) a["p_root_id"] ).Select( f => f.Message ), a );
                page["root"] = root.DeepClone();
                page["read_cursor"] = null;
                return page;
            } )
            .On( "chat_ai_get_threads", a => a["p_root_ids"].Count() > 50 ? throw new FakeChatRefusal( "rpc.bad_request" ) : new JObject
            {
                ["threads"] = new JArray( All( m => m["parent_id"].Type == JTokenType.Null && a["p_root_ids"].Any( id => ( long ) id == ( long ) m["id"] ) ).Select( r => new JObject
                {
                    ["root_id"] = r.Message["id"],
                    ["channel_id"] = r.Room.ToString(),
                    ["root"] = r.Message.DeepClone(),
                    ["read_cursor"] = _threadsReadTo.TryGetValue( ( long ) r.Message["id"], out var cursor ) ? cursor : ( long? ) null,
                    ["messages"] = new JArray( All( m => ( long? ) m["parent_id"] == ( long ) r.Message["id"] ).Select( f => f.Message.DeepClone() ).Reverse().Take( 10 ) )
                } ) )
            } )
            .On( "chat_ai_list_unread_threads", a => UnreadThreadList( a ) )
            .On( "chat_list_threads", a =>
            {
                var room = ( string ) a["p_channel_id"];
                return ThreadList( All( m => m["parent_id"].Type == JTokenType.Null ).Where( r => room == null ? _threadsReadTo.ContainsKey( ( long ) r.Message["id"] ) : room == r.Room.ToString() ), a );
            } )
            .On( "chat_ai_get_past_people", a => new JObject
            {
                ["conversations"] = new JArray( a["p_channel_ids"].Select( ReadRoom ).Select( r => _pastPeople.TryGetValue( r, out var past ) ? past : PastPeople( r, true, MembersOf( r ) ) ) )
            } )
            .On( "chat_list_mentions", a =>
            {
                var room = ( string ) a["p_channel_id"];
                var found = Newest( All( m => ( bool ) m["mentions_me"] ).Where( f => room == null || room == f.Room.ToString() ), a, "p_before_id" );
                return new JObject { ["mentions"] = Rows( found.Rows ), ["has_more"] = found.HasMore };
            } )
            .On( "chat_search_messages", a =>
            {
                var words = ( string ) a["p_query"];
                var from = ( string ) a["p_from"];
                var room = ( string ) a["p_channel_id"];
                var matches = All( m => Holds( ( string ) m["body"], words ) && ( from == null || from == ( string ) m["person_alias_guid"] ) )
                    .Where( f => room == null || room == f.Room.ToString() );
                var found = Newest( matches, a, "p_cursor" );
                return new JObject { ["results"] = Rows( found.Rows ), ["has_more"] = found.HasMore, ["cursor"] = found.HasMore ? found.Rows.Last().Message["id"].ToString() : null };
            } )
            .On( "chat_list_directory", _ => new JObject { ["channels"] = new JArray() } )
            .On( "chat_search_people", a => new JObject
            {
                ["people"] = new JArray( new[] { _anna, _noah }
                    .Where( p => p.FullName.IndexOf( ( string ) a["p_query"], StringComparison.OrdinalIgnoreCase ) >= 0 )
                    .Select( p => new JObject { ["person_alias_guid"] = p.PrimaryAliasGuid.ToString(), ["nick_name"] = p.NickName, ["campus_id"] = null } ) )
            } )
            .On( "chat_get_person", a => new JObject { ["is_self"] = ( string ) a["p_person_alias_guid"] == _me.PrimaryAliasGuid.ToString(), ["can_message"] = true, ["dm_channel_id"] = null } )
            .On( "chat_ai_get_message", _ => new JObject { ["is_on"] = true, ["opened"] = null, ["waiting"] = new JObject { ["id"] = "call-1" } } )
            .On( "chat_ai_prepare_message", a => new JObject { ["id"] = Guid.NewGuid().ToString(), ["expires_at"] = "2026-12-21T10:10:00+00:00" } );
    }

    private static JObject PastPeople( Guid room, bool isComplete, params Guid[] people )
    {
        return new JObject { ["channel_id"] = room.ToString(), ["people"] = new JArray( people.Select( p => p.ToString() ) ), ["is_complete"] = isComplete };
    }

    private Guid[] MembersOf( Guid room )
    {
        var groupId = _rockContext.Set<Group>().First( g => g.Guid == room ).Id;
        return _rockContext.Set<GroupMember>().Where( m => m.GroupId == groupId ).ToList().Select( m => m.Person.PrimaryAliasGuid.Value ).ToArray();
    }

    private static Guid ReadRoom( JToken token )
    {
        return Guid.Parse( ( string ) token );
    }

    private Dictionary<Guid, List<JObject>> Readable( JObject arguments )
    {
        return _rooms.ContainsKey( ReadRoom( arguments["p_channel_id"] ) ) ? _rooms : throw new FakeChatRefusal( "authz.not_readable", "the caller may not read this channel" );
    }

    private List<(Guid Room, JObject Message)> All( Func<JObject, bool> isWanted )
    {
        return _rooms.SelectMany( r => r.Value.Where( isWanted ).Select( m => (r.Key, m) ) ).ToList();
    }

    private static JArray Rows( IEnumerable<(Guid Room, JObject Message)> found )
    {
        return new JArray( found.Select( f => new JObject { ["channel_id"] = f.Room.ToString(), ["parent_id"] = f.Message["parent_id"], ["message"] = f.Message.DeepClone() } ) );
    }

    private static (List<(Guid Room, JObject Message)> Rows, bool HasMore) Newest( IEnumerable<(Guid Room, JObject Message)> found, JObject arguments, string beforeName )
    {
        var before = arguments[beforeName]?.Type == JTokenType.Null || arguments[beforeName] == null ? long.MaxValue : long.Parse( arguments[beforeName].ToString() );
        var limit = ( int ) arguments["p_limit"];
        var rows = found.Where( f => ( long ) f.Message["id"] < before ).OrderByDescending( f => ( long ) f.Message["id"] ).ToList();

        return (rows.Take( limit ).ToList(), rows.Count > limit);
    }

    private static JObject Page( IEnumerable<JObject> messages, JObject arguments )
    {
        if ( arguments["p_after_id"]?.Type == JTokenType.Integer )
        {
            var later = messages.Where( m => ( long ) m["id"] > ( long ) arguments["p_after_id"] ).OrderBy( m => ( long ) m["id"] ).ToList();
            return new JObject { ["messages"] = new JArray( later.Take( ( int ) arguments["p_limit"] ).Select( m => m.DeepClone() ) ), ["has_more"] = later.Count > ( int ) arguments["p_limit"] };
        }

        var found = Newest( messages.Select( m => (Guid.Empty, m) ), arguments, "p_before_id" );

        return new JObject { ["messages"] = new JArray( found.Rows.Select( r => r.Message.DeepClone() ) ), ["has_more"] = found.HasMore, ["first_unread_id"] = null, ["read_cursor"] = null };
    }

    #endregion
}
