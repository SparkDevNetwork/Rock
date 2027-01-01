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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// A church with chat set up, a lobby that enrols each person in chat without sharing a
    /// private room, and the immediate sync sending to a stand-in.
    /// </summary>
    internal sealed class ChatDoorScene : IDisposable
    {
        internal const string ProjectUrl = "https://example.supabase.co";

        internal const string PushPath = "/rest/v1/rpc/sync_push";

        internal const string ExchangePath = "/functions/v1/token-exchange";

        internal const string SystemPostPath = "/rest/v1/rpc/chat_send_system_message";

        internal const string KeptOutPath = "/rest/v1/rpc/chat_sync_kept_out";

        internal const string FindConversationPath = "/rest/v1/rpc/chat_find_dm";

        internal const string RoomPath = "/rest/v1/rpc/chat_get_channel";

        internal const string ShowsDetailsPath = "/rest/v1/rpc/chat_shows_details";

        internal const string BotCallPrefix = "/rest/v1/rpc/chat_bot_";

        internal const string ErasePersonPath = "/rest/v1/rpc/chat_erase_person";

        internal const string ErasedPeoplePath = "/rest/v1/rpc/chat_erased_people";

        internal static readonly TimeSpan PushWait = TimeSpan.FromSeconds( 30 );

        private readonly Guid _lobby;

        private readonly List<Guid> _made = new List<Guid>();

        private readonly object _sync = new object();

        public ChatDoorScene( Guid? directMessageAccess = null, int? minimumAge = null )
        {
            Fixture = new ChatSyncProjectionFixture();

            const string kid = "kid-door-test";
            Configuration = new ChatPlatformConfiguration
            {
                TenantId = Guid.NewGuid(),
                IsWanted = true,
                IsDoorOpen = true,
                ProjectUrl = ChatDoorScene.ProjectUrl,
                PublishableKey = "sb_publishable_test",
                Kid = kid,
                PrivateKey = ChatSyncProjectionFixture.CreateSigningKey( kid ).PrivateJwk,
                AreChatProfilesVisible = true,
                IsOpenDirectMessagingAllowed = false,
                DirectMessageAccessDataViewGuid = directMessageAccess,
                MinimumAge = minimumAge,
                ChatBadgeDataViewGuids = new List<Guid>()
            };
            Fixture.StoreConfiguration( Configuration );

            Platform = new PlatformStandIn();
            Override = ChatPlatformSyncHelper.OverrideImmediateSync( Platform );

            // The fixture's shared type is public, so a lobby of it enrols without sharing.
            _lobby = Fixture.AddChannel( Fixture.SharedGroupTypeId, "Lobby" );
        }

        public ChatSyncProjectionFixture Fixture { get; }

        public ChatPlatformConfiguration Configuration { get; }

        public Guid TenantId => Configuration.TenantId.Value;

        public PlatformStandIn Platform { get; }

        public ChatPlatformSyncHelper.ImmediateSyncOverride Override { get; }

        /// <summary>
        /// A person enrolled in chat through the public lobby, with their Open DM setting.
        /// </summary>
        public int AddChatPerson( string lastName, bool? isOpenDmAllowed = null )
        {
            var personId = Fixture.AddPerson( lastName );
            Fixture.AddMember( _lobby, personId );

            if ( isOpenDmAllowed.HasValue )
            {
                SetOpenDm( personId, isOpenDmAllowed.Value );
            }

            return personId;
        }

        /// <summary>
        /// A person of 40 whom anybody in chat may write to.
        /// </summary>
        public int AddGrownUp( string lastName )
        {
            var personId = AddChatPerson( lastName, isOpenDmAllowed: true );
            SetAge( personId, 40 );

            return personId;
        }

        public void SetOpenDm( int personId, bool isOpenDmAllowed )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [Person] SET [IsChatOpenDirectMessageAllowed] = @p1 WHERE [Id] = @p0", personId, isOpenDmAllowed );
            }
        }

        public void AddToBanList( int personId )
        {
            Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), personId );
        }

        /// <summary>
        /// Puts a person in Rock's Chat Administrators group.
        /// </summary>
        public void MakeChatAdministrator( int personId )
        {
            Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid(), personId );
        }

        /// <summary>
        /// Gives Direct Message Access to these people alone, through a Data View holding them
        /// that the church's setting names; everyone else loses it.
        /// </summary>
        public void AdmitToDirectMessages( params int[] personIds )
        {
            Configuration.DirectMessageAccessDataViewGuid = Fixture.AddPersonDataView( personIds );
            Fixture.StoreConfiguration( Configuration );
        }

        public void MakeDeceased( int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [IsDeceased] = 1 WHERE [Id] = @p0", personId );
            }
        }

        public void MakeInactive( int personId )
        {
            var inactive = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE.AsGuid() ).Id;

            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [RecordStatusValueId] = @p1 WHERE [Id] = @p0", personId, inactive );
            }
        }

        /// <summary>
        /// Gives a person a birthdate that makes them exactly this many years old today, or takes
        /// away the one they have.
        /// </summary>
        public void SetAge( int personId, int? years )
        {
            using ( var rockContext = new RockContext() )
            {
                var person = new PersonService( rockContext ).Get( personId );
                person.SetBirthDate( years.HasValue ? RockDateTime.Today.AddYears( -years.Value ) : ( DateTime? ) null );
                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Marks a person as a child, or no longer, as staff do on the person's record: by the
        /// lock, or by their role in their family.
        /// </summary>
        public void MarkAsChild( int personId, bool isChild = true, bool isByRole = false )
        {
            using ( var rockContext = new RockContext() )
            {
                if ( isByRole )
                {
                    var family = GroupTypeCache.GetFamilyGroupType();
                    var role = ( isChild ? Rock.SystemGuid.GroupRole.GROUPROLE_FAMILY_MEMBER_CHILD : Rock.SystemGuid.GroupRole.GROUPROLE_FAMILY_MEMBER_ADULT ).AsGuid();
                    new GroupMemberService( rockContext ).Queryable().Single( m => m.PersonId == personId && m.GroupTypeId == family.Id ).GroupRoleId = family.Roles.Single( r => r.Guid == role ).Id;
                }
                else
                {
                    new PersonService( rockContext ).Get( personId ).IsLockedAsChild = isChild;
                }

                rockContext.SaveChanges();
            }
        }

        public Guid Alias( int personId )
        {
            return Fixture.PrimaryAliasGuid( personId );
        }

        public Person Person( int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                return new PersonService( rockContext ).Queryable().AsNoTracking().Single( p => p.Id == personId );
            }
        }

        /// <summary>
        /// Saves one of the caller's own settings inside a request of its own, as the block does.
        /// </summary>
        public ChatPersonSettingResultBag SaveSetting( int callerId, string setting, bool value )
        {
            return SaveSetting( callerId, Alias( callerId ), setting, value );
        }

        /// <summary>
        /// Saves a setting as the caller from a page showing the person with the given alias, as a
        /// window left open after another window signed someone else in does.
        /// </summary>
        public ChatPersonSettingResultBag SaveSetting( int callerId, Guid shownPersonAliasGuid, string setting, bool value )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var caller = new PersonService( rockContext ).Get( callerId );
                var context = ChatSessionHelper.BuildSessionContext( caller, Configuration, rockContext );

                return ChatDoorHelper.SavePersonSettingAsync( caller, shownPersonAliasGuid, setting, value, context, rockContext ).GetAwaiter().GetResult();
            }
        }

        /// <summary>
        /// Starts a conversation as the caller, inside a request of its own, as the block does.
        /// </summary>
        public ChatDirectMessageResultBag Start( int callerId, params Guid[] personAliasGuids )
        {
            ChatDirectMessageResultBag result;

            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var caller = new PersonService( rockContext ).Get( callerId );
                var context = ChatSessionHelper.BuildSessionContext( caller, Configuration, rockContext );

                result = ChatDoorHelper.StartDirectMessageAsync( caller, personAliasGuids, context, rockContext ).GetAwaiter().GetResult();
            }

            if ( result.ChannelGuid.HasValue )
            {
                lock ( _sync )
                {
                    _made.Add( result.ChannelGuid.Value );
                }
            }

            return result;
        }

        /// <summary>
        /// Sends a workflow's direct message outside any request, as the workflow engine does.
        /// </summary>
        public ChatDoorOutcome SendWorkflowDirectMessage( int senderId, int recipientId, string body )
        {
            var outcome = ChatDoorHelper.SendWorkflowDirectMessage( senderId, recipientId, body, Configuration );

            if ( outcome.ChannelGuid.HasValue )
            {
                lock ( _sync )
                {
                    _made.Add( outcome.ChannelGuid.Value );
                }
            }

            return outcome;
        }

        /// <summary>
        /// Posts a workflow's message into a channel outside any request, as the workflow engine does.
        /// </summary>
        public ChatDoorOutcome SendWorkflowChannelMessage( Guid groupGuid, int? senderId, string body )
        {
            return ChatDoorHelper.SendWorkflowChannelMessage( groupGuid, senderId, body, Configuration );
        }

        /// <summary>
        /// Joins a channel as the caller, inside a request of its own, as the block does.
        /// </summary>
        public ChatMembershipResultBag Join( int callerId, Guid channelGuid )
        {
            return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.JoinChannelAsync( caller, channelGuid, context, rockContext ) );
        }

        /// <summary>
        /// Leaves a channel or a conversation as the caller, inside a request of its own.
        /// </summary>
        public ChatMembershipResultBag Leave( int callerId, Guid channelGuid )
        {
            return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.LeaveChannelAsync( caller, channelGuid, context, rockContext ) );
        }

        /// <summary>
        /// Adds people to a channel or a conversation as the caller, inside a request of its own.
        /// </summary>
        public ChatMembershipResultBag Add( int callerId, Guid channelGuid, params Guid[] personAliasGuids )
        {
            return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.AddMembersAsync( caller, channelGuid, personAliasGuids, context, rockContext ) );
        }

        /// <summary>
        /// Removes a person from a channel or a conversation as the caller, inside a request of its own.
        /// </summary>
        public ChatMembershipResultBag Remove( int callerId, Guid channelGuid, Guid personAliasGuid, Guid? replacementPersonAliasGuid = null )
        {
            return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.RemoveMemberAsync( caller, channelGuid, personAliasGuid, replacementPersonAliasGuid, context, rockContext ) );
        }

        /// <summary>
        /// Asks what the caller may change about who is in a room, inside a request of its own.
        /// </summary>
        public ChatMemberRightsBag Rights( int callerId, Guid channelGuid )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var caller = new PersonService( rockContext ).Get( callerId );
                var context = ChatSessionHelper.BuildSessionContext( caller, Configuration, rockContext );

                return ChatDoorHelper.GetMemberRights( caller, channelGuid, context, rockContext );
            }
        }

        /// <summary>
        /// The session the Chat block opens for the caller, inside a request of its own.
        /// </summary>
        public ChatShellSessionBag OpenSession( int callerId )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var caller = new PersonService( rockContext ).Get( callerId );
                var context = ChatSessionHelper.BuildSessionContext( caller, Configuration, rockContext );

                return ChatSessionHelper.OpenSession( caller, context, rockContext );
            }
        }

        /// <summary>
        /// Has the caller sent to chat, as a page whose person chat does not hold asks, inside a
        /// request of its own.
        /// </summary>
        public bool EnsurePerson( int callerId )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var caller = new PersonService( rockContext ).Get( callerId );

                return ChatSessionHelper.EnsurePersonAsync( caller, rockContext ).GetAwaiter().GetResult();
            }
        }

        /// <summary>
        /// Renames a conversation as the caller, inside a request of its own.
        /// </summary>
        public ChatMembershipResultBag Rename( int callerId, Guid channelGuid, string name )
        {
            return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.RenameConversationAsync( caller, channelGuid, name, context, rockContext ) );
        }

        /// <summary>
        /// Runs a door as the caller inside a request of its own, with the caller's session context.
        /// </summary>
        private ChatMembershipResultBag AsCaller( int callerId, Func<Person, ChatSessionContext, RockContext, Task<ChatMembershipResultBag>> door )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var caller = new PersonService( rockContext ).Get( callerId );
                var context = ChatSessionHelper.BuildSessionContext( caller, Configuration, rockContext );

                return door( caller, context, rockContext ).GetAwaiter().GetResult();
            }
        }

        /// <summary>
        /// A role on the fixture's shared type whose holders may manage a group's members.
        /// </summary>
        public int AddManagerRole()
        {
            var roleId = Fixture.AddRole( Fixture.SharedGroupTypeId, "Manager", isLeader: false );

            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [GroupTypeRole] SET [CanManageMembers] = 1 WHERE [Id] = @p0", roleId );
            }

            return roleId;
        }

        /// <summary>
        /// Every membership a person holds in a group, archived ones included.
        /// </summary>
        public List<GroupMember> Memberships( Guid groupGuid, int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                return new GroupMemberService( rockContext ).AsNoFilter().AsNoTracking()
                    .Where( m => m.Group.Guid == groupGuid && m.PersonId == personId )
                    .ToList();
            }
        }

        /// <summary>
        /// The person's name as a system line writes it.
        /// </summary>
        public string Name( int personId )
        {
            return Person( personId ).FullName;
        }

        public Group Group( Guid groupGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                return new GroupService( rockContext ).Queryable().AsNoTracking().Single( g => g.Guid == groupGuid );
            }
        }

        /// <summary>
        /// The group by its Guid, archived or not.
        /// </summary>
        public Group AnyGroup( Guid groupGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                return new GroupService( rockContext ).AsNoFilter().AsNoTracking().Single( g => g.Guid == groupGuid );
            }
        }

        public List<int> ActiveMembers( Guid groupGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                return new GroupMemberService( rockContext ).Queryable()
                    .Where( m => m.Group.Guid == groupGuid && m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived )
                    .Select( m => m.PersonId )
                    .ToList();
            }
        }

        public int ActiveMemberCount( Guid groupGuid )
        {
            return ActiveMembers( groupGuid ).Count;
        }

        /// <summary>
        /// The direct message groups whose active members are exactly these people.
        /// </summary>
        public List<Guid> DirectMessagesWithExactly( params int[] personIds )
        {
            var directMessageTypeId = Fixture.DirectMessageGroupTypeId;
            var personCount = personIds.Length;

            using ( var rockContext = new RockContext() )
            {
                return new GroupService( rockContext ).Queryable()
                    .Where( g => g.GroupTypeId == directMessageTypeId )
                    .Select( g => new
                    {
                        g.Guid,
                        People = g.Members.Where( m => m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived ).Select( m => m.PersonId )
                    } )
                    .Where( g => g.People.Count() == personCount && g.People.All( p => personIds.Contains( p ) ) )
                    .Select( g => g.Guid )
                    .ToList();
            }
        }

        /// <summary>
        /// A channel only its members can see, which gives them reach to each other.
        /// </summary>
        public Guid AddPrivateRoom( string name )
        {
            return Fixture.AddChannel( Fixture.SharedGroupTypeId, name, g =>
            {
                g.IsChatChannelPublicOverride = false;
                g.CanViewMembersOverride = true;
            } );
        }

        /// <summary>
        /// Waits until chat has been sent a list of the people kept out, after the first so many,
        /// that holds the person or leaves them out.
        /// </summary>
        public void WaitForKeptOut( int after, int personId, bool isKeptOut, string because )
        {
            var alias = Alias( personId );

            Assert.IsTrue( SpinWait.SpinUntil( () => Platform.KeptOut.Skip( after ).Any() && Platform.KeptOut.Last().Contains( alias ) == isKeptOut, TimeSpan.FromSeconds( 20 ) ), because );
        }

        public List<RecordedPush> WaitForPushes()
        {
            Assert.IsTrue( Override.WaitForPushes( ChatDoorScene.PushWait ), "a push was still running when its wait ran out" );

            return Platform.Pushes;
        }

        public void Dispose()
        {
            Override.WaitForPushes( ChatDoorScene.PushWait );
            Override.Dispose();
            Platform.Dispose();

            // The groups the door made carry no fixture mark, so they are taken away by Guid.
            using ( var rockContext = new RockContext() )
            {
                foreach ( var guid in _made.Distinct() )
                {
                    rockContext.Database.ExecuteSqlCommand(
                        "DELETE FROM [GroupMember] WHERE [GroupId] IN ( SELECT [Id] FROM [Group] WHERE [Guid] = @p0 );"
                        + "DELETE FROM [Group] WHERE [Guid] = @p0;",
                        guid );
                }
            }

            Fixture.Dispose();
        }
    }

    /// <summary>
    /// One push as the stand-in received it: the channels and the people it carried.
    /// </summary>
    internal sealed class RecordedPush
    {
        public List<Guid> ChannelGuids { get; set; }

        public List<Newtonsoft.Json.Linq.JArray> Aliases { get; set; }

        public List<Newtonsoft.Json.Linq.JArray> Channels { get; set; }

        public List<Newtonsoft.Json.Linq.JArray> Members { get; set; }

        /// <summary>
        /// The memberships the push stamped absent, each as its channel and primary alias.
        /// </summary>
        public List<(Guid ChannelGuid, Guid AliasGuid)> AbsentMembers { get; set; }

        /// <summary>
        /// The channels the push stamped absent.
        /// </summary>
        public List<Guid> AbsentChannels { get; set; }
    }

    /// <summary>
    /// One system line as the stand-in received it.
    /// </summary>
    internal sealed class PostedLine
    {
        public Guid ChannelGuid { get; set; }

        public string Body { get; set; }

        public Guid? SenderAliasGuid { get; set; }

        /// <summary>
        /// The kind of line it is, as the post named it, or null where the post named none.
        /// </summary>
        public string SystemKind { get; set; }
    }

    /// <summary>
    /// Answers the exchange and the push as the platform would, after a delay a test may set, and
    /// remembers who each conversation holds from the pushes it took.
    /// </summary>
    internal sealed class PlatformStandIn : HttpMessageHandler
    {
        private readonly object _sync = new object();

        private readonly List<RecordedPush> _pushes = new List<RecordedPush>();

        private readonly List<PostedLine> _lines = new List<PostedLine>();

        private readonly HashSet<Guid> _people = new HashSet<Guid>();

        private readonly HashSet<Guid> _directMessages = new HashSet<Guid>();

        private readonly HashSet<(Guid ChannelGuid, Guid AliasGuid)> _held = new HashSet<(Guid ChannelGuid, Guid AliasGuid)>();

        private Guid? _foundConversation;

        private bool _isFoundConversationSet;

        private readonly List<Newtonsoft.Json.Linq.JObject> _botPosts = new List<Newtonsoft.Json.Linq.JObject>();

        private readonly List<(string Name, Newtonsoft.Json.Linq.JObject Body)> _botCalls = new List<(string Name, Newtonsoft.Json.Linq.JObject Body)>();

        /// <summary>
        /// Each bot call Rock has made, by its function's name, in order.
        /// </summary>
        public List<(string Name, Newtonsoft.Json.Linq.JObject Body)> BotCalls
        {
            get
            {
                lock ( _sync )
                {
                    return _botCalls.ToList();
                }
            }
        }

        public TimeSpan PushDelay { get; set; } = TimeSpan.Zero;

        /// <summary>
        /// Whether every push is turned away, as by a platform that cannot take it now.
        /// </summary>
        public bool IsPushFailing { get; set; }

        /// <summary>
        /// Whether every push is passed over for a newer reading, as after the database's clock went
        /// back: answered as taken, with nothing changed.
        /// </summary>
        public bool IsPushPassedOver { get; set; }

        /// <summary>
        /// What the bot's timeline carries as coming up, as the platform writes it; null for none.
        /// </summary>
        public Newtonsoft.Json.Linq.JArray ComingUp { get; set; }

        /// <summary>
        /// Whether a bot call is taken and its answer then lost, as by a gateway that stopped waiting.
        /// </summary>
        public bool IsBotAnswerLost { get; set; }

        /// <summary>
        /// The code and sentence every bot call is refused with, as the data API reports a raise;
        /// null where none is.
        /// </summary>
        public (string Code, string Sentence)? BotRefusal { get; set; }

        /// <summary>
        /// The erasures the platform lists, newest first, or null where chat cannot be reached.
        /// </summary>
        public Newtonsoft.Json.Linq.JArray Erasures { get; set; } = new Newtonsoft.Json.Linq.JArray();

        /// <summary>
        /// Each request to erase a person that arrived, in order.
        /// </summary>
        public ConcurrentQueue<Newtonsoft.Json.Linq.JObject> EraseCalls { get; } = new ConcurrentQueue<Newtonsoft.Json.Linq.JObject>();

        /// <summary>
        /// The status and message a request to erase is turned away with, or null where it is taken.
        /// </summary>
        public (HttpStatusCode Status, string Message)? EraseRefusal { get; set; }

        /// <summary>
        /// What the answer to a request to erase waits for once the request has arrived, or null.
        /// </summary>
        public Task EraseHold { get; set; }

        /// <summary>
        /// What happens while the list of erased people is being read, or null.
        /// </summary>
        public Action WhileErasuresAreRead { get; set; }

        /// <summary>
        /// The conversation the platform names when asked which one some people have, or null for
        /// none. Until a test sets it, the one that holds exactly those people is named.
        /// </summary>
        public Guid? FoundConversation
        {
            get => _foundConversation;
            set
            {
                _foundConversation = value;
                _isFoundConversationSet = true;
            }
        }

        /// <summary>
        /// Whether the platform gives no answer to which conversation some people have.
        /// </summary>
        public bool IsFindFailing { get; set; }

        /// <summary>
        /// How long that question goes unanswered.
        /// </summary>
        public TimeSpan FindDelay { get; set; } = TimeSpan.Zero;

        /// <summary>
        /// The people each such question named, in order.
        /// </summary>
        public List<List<Guid>> FindCalls { get; } = new List<List<Guid>>();

        /// <summary>
        /// Why the platform lets the person asking write nothing in a room, as its code and
        /// sentence, or null where they may.
        /// </summary>
        public (string Code, string Sentence)? PostingRefusal { get; set; }

        /// <summary>
        /// Whether the platform gives no answer about a room.
        /// </summary>
        public bool IsRoomFailing { get; set; }

        /// <summary>
        /// Who blocked whom, by the aliases Rock asks with; the platform shows the second nothing of
        /// the first's profile details.
        /// </summary>
        public HashSet<(Guid Blocker, Guid Blocked)> Blocks { get; } = new HashSet<(Guid Blocker, Guid Blocked)>();

        /// <summary>
        /// Whether the platform gives no answer to whether somebody shows their profile details.
        /// </summary>
        public bool IsShowsDetailsFailing { get; set; }

        /// <summary>
        /// Whether the platform leaves that question waiting until Rock gives up on it.
        /// </summary>
        public bool IsShowsDetailsSilent { get; set; }

        /// <summary>
        /// Who asked whether whom shows them their profile details, in order.
        /// </summary>
        public ConcurrentQueue<(Guid Viewer, Guid Person)> ShowsDetailsCalls { get; } = new ConcurrentQueue<(Guid Viewer, Guid Person)>();

        /// <summary>
        /// Each whole list of people kept out of chat that Rock has sent, in order.
        /// </summary>
        public ConcurrentQueue<List<Guid>> KeptOut { get; } = new ConcurrentQueue<List<Guid>>();

        /// <summary>
        /// The people who owe a birthdate, as each of those lists named them beside it.
        /// </summary>
        public ConcurrentQueue<List<Guid>> BirthDateOwed { get; } = new ConcurrentQueue<List<Guid>>();

        /// <summary>
        /// Whether the platform refuses every list of people kept out of chat.
        /// </summary>
        public bool IsKeptOutRefused { get; set; }

        /// <summary>
        /// Whether the platform answers that a newer list already stands.
        /// </summary>
        public bool IsKeptOutSuperseded { get; set; }

        /// <summary>
        /// What Rock named itself to the platform, in order.
        /// </summary>
        public ConcurrentQueue<string> RockNames { get; } = new ConcurrentQueue<string>();

        /// <summary>
        /// The refusal of the call that names this Rock, or null where the platform takes it.
        /// </summary>
        public (HttpStatusCode Status, string Body)? SetRockRefusal { get; set; }

        /// <summary>
        /// How many posts Rock has made through the system post.
        /// </summary>
        public int Posts { get; private set; }

        /// <summary>
        /// Whether the system post fails, as a platform that cannot take it would.
        /// </summary>
        public bool IsPostFailing { get; set; }

        /// <summary>
        /// The code and sentence the system post is refused with, as the data API reports a raise;
        /// null where it is taken.
        /// </summary>
        public (string Code, string Sentence)? PostRefusal { get; set; }

        /// <summary>
        /// Whether a system post is taken and its answer then lost, as by a gateway that stopped waiting.
        /// </summary>
        public bool IsPostAnswerLost { get; set; }

        /// <summary>
        /// The key of every post asked for, a system one or a bot's, in order; null for one without.
        /// </summary>
        public ConcurrentQueue<Guid?> PostKeys { get; } = new ConcurrentQueue<Guid?>();

        /// <summary>
        /// Whether a bot nobody has told the platform of is refused as one it does not know.
        /// </summary>
        public bool IsUnknownBotRefused { get; set; }

        /// <summary>
        /// How long a post that was taken goes unanswered.
        /// </summary>
        public TimeSpan PostDelay { get; set; } = TimeSpan.Zero;

        /// <summary>
        /// The people the platform holds in a room, by the pushes it took.
        /// </summary>
        public List<Guid> HeldIn( Guid channelGuid )
        {
            lock ( _sync )
            {
                return _held.Where( m => m.ChannelGuid == channelGuid ).Select( m => m.AliasGuid ).ToList();
            }
        }

        /// <summary>
        /// Whether the platform has taken a push with this person in it.
        /// </summary>
        public bool HasTaken( Guid aliasGuid )
        {
            lock ( _sync )
            {
                return _people.Contains( aliasGuid );
            }
        }

        /// <summary>
        /// The words of each bot post made, in order.
        /// </summary>
        public List<string> BotPosts
        {
            get
            {
                lock ( _sync )
                {
                    return _botPosts.Select( p => ( string ) p["message"]["body"] ).ToList();
                }
            }
        }

        /// <summary>
        /// Each system line Rock has posted, in order.
        /// </summary>
        public List<PostedLine> Lines
        {
            get
            {
                lock ( _sync )
                {
                    return _lines.ToList();
                }
            }
        }

        public List<RecordedPush> Pushes
        {
            get
            {
                lock ( _sync )
                {
                    return _pushes.ToList();
                }
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
        {
            var path = request.RequestUri.AbsolutePath;

            if ( path == ChatDoorScene.ExchangePath )
            {
                return Answer( "{\"access_token\":\"" + PersonOf( request.Headers.Authorization.Parameter ) + "\",\"token_type\":\"bearer\",\"expires_in\":300}" );
            }

            if ( path == ChatDoorScene.SystemPostPath )
            {
                if ( IsPostFailing )
                {
                    return new HttpResponseMessage( HttpStatusCode.ServiceUnavailable );
                }

                if ( PostRefusal.HasValue )
                {
                    return Refusal( PostRefusal.Value );
                }

                var post = Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() );
                var isNew = IsNewPost( post );
                lock ( _sync )
                {
                    Posts++;
                    if ( isNew )
                    {
                        _lines.Add( new PostedLine
                        {
                            ChannelGuid = ( Guid ) post["p_channel_id"],
                            Body = ( string ) post["p_body"],
                            SenderAliasGuid = ( Guid? ) post["p_sender_alias"],
                            SystemKind = ( string ) post["p_system_kind"]
                        } );
                    }
                }

                if ( IsPostAnswerLost )
                {
                    return new HttpResponseMessage( HttpStatusCode.GatewayTimeout );
                }

                await Task.Delay( PostDelay, cancellationToken );

                return Answer( "{\"id\":1,\"created_at\":\"2026-10-06T00:00:00.000000+00:00\"}" );
            }

            if ( path == ChatDoorScene.KeptOutPath )
            {
                var list = Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() );
                BirthDateOwed.Enqueue( list["p_owing"].Select( g => ( Guid ) g ).ToList() );
                KeptOut.Enqueue( list["p_people"].Select( g => ( Guid ) g ).ToList() );

                if ( IsKeptOutRefused )
                {
                    return new HttpResponseMessage( HttpStatusCode.BadRequest ) { Content = new StringContent( "{\"message\":\"not now\"}", Encoding.UTF8, "application/json" ) };
                }

                return Answer( "{\"kept_out\":" + list["p_people"].Count() + ( IsKeptOutSuperseded ? ",\"superseded\":true}" : "}" ) );
            }

            if ( path == "/rest/v1/rpc/chat_close" )
            {
                return Answer( "{\"is_open\":false,\"epoch\":1,\"settled\":true}" );
            }

            if ( path == "/rest/v1/rpc/chat_set_rock" )
            {
                if ( SetRockRefusal.HasValue )
                {
                    return new HttpResponseMessage( SetRockRefusal.Value.Status ) { Content = new StringContent( SetRockRefusal.Value.Body, Encoding.UTF8, "application/json" ) };
                }

                var name = ( string ) Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() )["p_rock_identity"];
                RockNames.Enqueue( name );

                return Answer( new Newtonsoft.Json.Linq.JObject { ["rock_identity"] = name }.ToString( Newtonsoft.Json.Formatting.None ) );
            }

            if ( path == ChatDoorScene.FindConversationPath )
            {
                var question = Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() );
                var people = question["p_person_alias_guids"].Select( g => ( Guid ) g ).ToList();
                lock ( _sync )
                {
                    FindCalls.Add( people );
                }

                await Task.Delay( FindDelay, cancellationToken );

                return IsFindFailing
                    ? new HttpResponseMessage( HttpStatusCode.ServiceUnavailable ) { Content = new StringContent( string.Empty ) }
                    : Answer( new Newtonsoft.Json.Linq.JObject { ["channel_id"] = _isFoundConversationSet ? _foundConversation : ConversationHolding( people.Concat( new[] { Guid.Parse( request.Headers.Authorization.Parameter ) } ) ) }.ToString( Newtonsoft.Json.Formatting.None ) );
            }

            if ( path == ChatDoorScene.RoomPath )
            {
                var room = ( Guid ) Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() )["p_channel_id"];
                var reader = Guid.Parse( request.Headers.Authorization.Parameter );

                return IsRoomFailing
                    ? new HttpResponseMessage( HttpStatusCode.ServiceUnavailable ) { Content = new StringContent( string.Empty ) }
                    : Answer( new Newtonsoft.Json.Linq.JObject
                    {
                        ["channel_id"] = room,
                        ["can_post"] = !PostingRefusal.HasValue,
                        ["can_post_code"] = PostingRefusal?.Code,
                        ["can_post_reason"] = PostingRefusal?.Sentence,
                        ["people"] = new Newtonsoft.Json.Linq.JArray( HeldIn( room ).Where( g => g != reader ).Select( g => new Newtonsoft.Json.Linq.JObject { ["person_alias_guid"] = g } ) )
                    }.ToString( Newtonsoft.Json.Formatting.None ) );
            }

            if ( path == ChatDoorScene.ShowsDetailsPath )
            {
                var person = ( Guid ) Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() )["p_person_alias_guid"];
                var viewer = Guid.Parse( request.Headers.Authorization.Parameter );
                ShowsDetailsCalls.Enqueue( (viewer, person) );
                if ( IsShowsDetailsSilent )
                {
                    await Task.Delay( Timeout.Infinite, cancellationToken );
                }

                return IsShowsDetailsFailing
                    ? new HttpResponseMessage( HttpStatusCode.ServiceUnavailable ) { Content = new StringContent( string.Empty ) }
                    : Answer( new Newtonsoft.Json.Linq.JObject { ["shows_details"] = !Blocks.Contains( (person, viewer) ) }.ToString( Newtonsoft.Json.Formatting.None ) );
            }

            if ( path == ChatDoorScene.ErasedPeoplePath )
            {
                WhileErasuresAreRead?.Invoke();

                return Erasures == null
                    ? new HttpResponseMessage( HttpStatusCode.ServiceUnavailable )
                    : Answer( Erasures.ToString( Newtonsoft.Json.Formatting.None ) );
            }

            if ( path == ChatDoorScene.ErasePersonPath )
            {
                var press = Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() );
                EraseCalls.Enqueue( press );

                if ( EraseHold != null )
                {
                    await EraseHold;
                }

                if ( EraseRefusal.HasValue )
                {
                    var refusal = new Newtonsoft.Json.Linq.JObject { ["message"] = EraseRefusal.Value.Message };

                    return new HttpResponseMessage( EraseRefusal.Value.Status ) { Content = new StringContent( refusal.ToString( Newtonsoft.Json.Formatting.None ), Encoding.UTF8, "application/json" ) };
                }

                return Answer( new Newtonsoft.Json.Linq.JObject
                {
                    ["person_alias_guid"] = press["p_person"],
                    ["requested_at"] = "2026-12-30T10:00:00.000000+00:00",
                    ["finished_at"] = null
                }.ToString( Newtonsoft.Json.Formatting.None ) );
            }

            if ( path.StartsWith( ChatDoorScene.BotCallPrefix ) )
            {
                var call = Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() );
                lock ( _sync )
                {
                    _botCalls.Add( (path.Substring( "/rest/v1/rpc/".Length ), call) );
                }

                if ( BotRefusal.HasValue && !IsBotAnswerLost )
                {
                    return Refusal( BotRefusal.Value );
                }

                if ( IsUnknownBotRefused && !HasTaken( ( Guid ) call["p_bot_alias"] ) )
                {
                    return Refusal( ("authz.sender_not_allowed", "There is no such bot.") );
                }

                var isPost = path.EndsWith( "/chat_bot_post" );
                var answer = isPost && !IsNewPost( call ) ? "{\"id\":1,\"created_at\":\"2026-12-14T09:00:00.000000+00:00\"}" : BotAnswer( path, call );

                return IsBotAnswerLost ? new HttpResponseMessage( HttpStatusCode.GatewayTimeout ) : Answer( answer );
            }

            if ( path != ChatDoorScene.PushPath )
            {
                return new HttpResponseMessage( HttpStatusCode.NotFound );
            }

            var body = Newtonsoft.Json.Linq.JObject.Parse( await request.Content.ReadAsStringAsync() );
            lock ( _sync )
            {
                _pushes.Add( new RecordedPush
                {
                    ChannelGuids = body["channels"].Select( r => ( Guid ) r[0] ).ToList(),
                    Aliases = body["aliases"].Cast<Newtonsoft.Json.Linq.JArray>().ToList(),
                    Channels = body["channels"].Cast<Newtonsoft.Json.Linq.JArray>().ToList(),
                    Members = body["members"].Cast<Newtonsoft.Json.Linq.JArray>().ToList(),
                    AbsentMembers = ( body["absent"]?["members"] ?? new Newtonsoft.Json.Linq.JArray() )
                        .Select( k => ( ( Guid ) k[0], ( Guid ) k[1] ) )
                        .ToList(),
                    AbsentChannels = ( body["absent"]?["channels"] ?? new Newtonsoft.Json.Linq.JArray() )
                        .Select( k => ( Guid ) k )
                        .ToList()
                } );
            }

            if ( PushDelay > TimeSpan.Zero )
            {
                await Task.Delay( PushDelay, cancellationToken );
            }

            if ( IsPushFailing )
            {
                return new HttpResponseMessage( HttpStatusCode.ServiceUnavailable ) { Content = new StringContent( string.Empty ) };
            }

            var isPassedOver = IsPushPassedOver;
            if ( !isPassedOver )
            {
                Hold( body );
            }

            var counters = "{\"inserted\":0,\"updated\":0,\"suppressed\":0,\"skipped_stale\":" + ( isPassedOver ? 1 : 0 ) + ",\"absent\":0}";

            return Answer( "{\"aliases\":" + counters + ",\"channels\":" + counters + ",\"members\":" + counters + "}" );
        }

        /// <summary>
        /// Notes a post's key, and says whether the post is a new one: without a key, or under one
        /// nothing was posted under before.
        /// </summary>
        private bool IsNewPost( Newtonsoft.Json.Linq.JObject post )
        {
            var key = ( Guid? ) post["p_client_key"];
            var isNew = !key.HasValue || !PostKeys.Contains( key );
            PostKeys.Enqueue( key );

            return isNew;
        }

        /// <summary>
        /// Takes in who a push says is in each room, and who no longer is.
        /// </summary>
        private void Hold( Newtonsoft.Json.Linq.JObject push )
        {
            lock ( _sync )
            {
                _people.UnionWith( push["aliases"].Select( r => ( Guid ) r[0] ) );
                _directMessages.UnionWith( push["channels"].Where( r => ( string ) r[3] == "dm" ).Select( r => ( Guid ) r[0] ) );
                _held.UnionWith( push["members"].Select( r => (( Guid ) r[0], ( Guid ) r[1]) ) );
                _held.ExceptWith( ( push["absent"]?["members"] ?? new Newtonsoft.Json.Linq.JArray() ).Select( k => (( Guid ) k[0], ( Guid ) k[1]) ) );
            }
        }

        /// <summary>
        /// The conversation that holds exactly these people, or null where none does.
        /// </summary>
        private Guid? ConversationHolding( IEnumerable<Guid> aliasGuids )
        {
            lock ( _sync )
            {
                var people = new HashSet<Guid>( aliasGuids );

                return _directMessages.Where( c => people.SetEquals( HeldIn( c ) ) ).Select( c => ( Guid? ) c ).FirstOrDefault();
            }
        }

        /// <summary>
        /// The person a church token was signed for, which the exchanged token then names; the
        /// sync's own token names nobody.
        /// </summary>
        private static string PersonOf( string churchToken )
        {
            var payload = churchToken.Split( '.' )[1].Replace( '-', '+' ).Replace( '_', '/' );
            var json = Encoding.UTF8.GetString( Convert.FromBase64String( payload.PadRight( ( payload.Length + 3 ) / 4 * 4, '=' ) ) );

            return ( string ) Newtonsoft.Json.Linq.JObject.Parse( json )["sub"] ?? "exchanged.platform.token";
        }

        /// <summary>
        /// A bot call's answer in the platform's shape: a post's id, the posts made so far, newest
        /// first, or nothing.
        /// </summary>
        private string BotAnswer( string path, Newtonsoft.Json.Linq.JObject call )
        {
            if ( path.EndsWith( "/chat_bot_timeline" ) )
            {
                lock ( _sync )
                {
                    var posts = new Newtonsoft.Json.Linq.JArray( _botPosts.AsEnumerable().Reverse() );

                    return new Newtonsoft.Json.Linq.JObject { ["posts"] = posts, ["next_cursor"] = null, ["workflows"] = new Newtonsoft.Json.Linq.JArray(), ["coming_up"] = ComingUp }.ToString( Newtonsoft.Json.Formatting.None );
                }
            }

            if ( path.EndsWith( "/chat_bot_post" ) )
            {
                lock ( _sync )
                {
                    var id = _botPosts.Count + 1;
                    _botPosts.Add( new Newtonsoft.Json.Linq.JObject
                    {
                        ["message"] = new Newtonsoft.Json.Linq.JObject { ["id"] = id, ["body"] = call["p_body"] },
                        ["channel"] = new Newtonsoft.Json.Linq.JObject { ["channel_id"] = call["p_channel"], ["name"] = "General", ["icon_url"] = null },
                        ["source"] = call["p_workflow_type_id"]?.Type == Newtonsoft.Json.Linq.JTokenType.Integer ? "workflow" : "person",
                        ["actor_alias"] = call["p_actor_alias"],
                        ["workflow_type_id"] = call["p_workflow_type_id"],
                        ["workflow_id"] = call["p_workflow_id"]
                    } );

                    return "{\"id\":" + id + ",\"created_at\":\"2026-12-14T09:00:00.000000+00:00\"}";
                }
            }

            if ( path.EndsWith( "/chat_bot_post_edit" ) )
            {
                return "{\"id\":" + call["p_message_id"] + "}";
            }

            if ( path.EndsWith( "/chat_bot_schedule" ) )
            {
                return "{\"id\":\"" + call["p_scheduled_id"] + "\",\"revision\":1,\"send_at\":\"2026-12-16T16:00:00+00:00\",\"pieces\":null}";
            }

            if ( path.EndsWith( "/chat_bot_schedule_edit" ) || path.EndsWith( "/chat_bot_schedule_cancel" ) )
            {
                return "{\"id\":\"" + call["p_scheduled_id"] + "\"}";
            }

            if ( path.EndsWith( "/chat_bot_mentionable" ) )
            {
                return "{\"people\":[]}";
            }

            return path.EndsWith( "/chat_bot_channels" ) ? "{\"channels\":[]}" : "{\"posts\":[]}";
        }

        private static HttpResponseMessage Refusal( (string Code, string Sentence) refusal )
        {
            var body = new Newtonsoft.Json.Linq.JObject { ["code"] = "P0001", ["message"] = refusal.Code, ["hint"] = refusal.Sentence };

            return new HttpResponseMessage( HttpStatusCode.BadRequest ) { Content = new StringContent( body.ToString( Newtonsoft.Json.Formatting.None ), Encoding.UTF8, "application/json" ) };
        }

        private static HttpResponseMessage Answer( string json )
        {
            return new HttpResponseMessage( HttpStatusCode.OK )
            {
                Content = new StringContent( json, Encoding.UTF8, "application/json" )
            };
        }
    }
}
