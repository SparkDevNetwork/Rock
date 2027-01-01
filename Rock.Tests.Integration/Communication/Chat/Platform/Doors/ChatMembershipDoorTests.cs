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
using System.Data.Common;
using System.Data.Entity.Infrastructure.Interception;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// The doors that change who is in a room after it exists: joining a public or pinned channel,
    /// leaving, a manager adding and removing people, and a group conversation's members adding,
    /// removing, leaving and renaming.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Each door is handed a channel by the browser, so each first decides from Rock that the
    ///         group is a chat channel of the kind the door is for, and that the caller may do this
    ///         to it, before anything is written. Then it changes Rock, waits for the platform to take
    ///         the change, and posts the line the room shows for it: a join and an add everywhere,
    ///         and in a group conversation a leave, a remove and a rename too.
    ///     </para>
    ///     <para>
    ///         These tests run against a stand-in for the chat platform, which records every push
    ///         and every line, and answers at once unless a test slows it or fails its posts.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class ChatMembershipDoorTests : DatabaseTestsBase
    {
        #region What crosses the doors

        [TestMethod]
        public void EachMembershipActionTakesTheChannelAndOnlyWhatItNeeds()
        {
            var block = typeof( Rock.Blocks.Communication.Chat.ChatShell );
            var expected = new Dictionary<string, (string Name, Type Type)[]>
            {
                ["JoinChannel"] = new[] { ( "channelGuid", typeof( Guid ) ), ( "callerPersonAliasGuid", typeof( Guid? ) ) },
                ["LeaveChannel"] = new[] { ( "channelGuid", typeof( Guid ) ), ( "callerPersonAliasGuid", typeof( Guid? ) ) },
                ["AddMembers"] = new[] { ( "channelGuid", typeof( Guid ) ), ( "personAliasGuids", typeof( List<Guid> ) ), ( "callerPersonAliasGuid", typeof( Guid? ) ) },
                ["RemoveMember"] = new[] { ( "channelGuid", typeof( Guid ) ), ( "personAliasGuid", typeof( Guid ) ), ( "replacementPersonAliasGuid", typeof( Guid? ) ), ( "callerPersonAliasGuid", typeof( Guid? ) ) },
                ["GetMemberRights"] = new[] { ( "channelGuid", typeof( Guid ) ), ( "callerPersonAliasGuid", typeof( Guid? ) ) },
                ["GetProfileDetails"] = new[] { ( "personAliasGuid", typeof( Guid ) ), ( "callerPersonAliasGuid", typeof( Guid? ) ) },
                ["RenameConversation"] = new[] { ( "channelGuid", typeof( Guid ) ), ( "name", typeof( string ) ), ( "callerPersonAliasGuid", typeof( Guid? ) ) }
            };

            foreach ( var action in expected )
            {
                var method = block.GetMethod( action.Key );
                Assert.IsNotNull( method, $"the Chat block has a {action.Key} action" );

                var parameters = method.GetParameters().Select( p => (p.Name, p.ParameterType) ).ToArray();
                CollectionAssert.AreEqual( action.Value, parameters, $"{action.Key} takes only the expected fields, including the intended caller" );
            }
        }

        [TestMethod]
        public void AGuidThatIsNotAChatChannelFindsNothingAndChangesNothing()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var notChat = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Not chat", g => g.IsChatEnabledOverride = false );

                Assert.AreEqual( "door.not_found", scene.Join( ada, notChat ).Code );
                Assert.AreEqual( "door.not_found", scene.Join( ada, Guid.NewGuid() ).Code );
                Assert.AreEqual( "door.not_found", scene.Join( ada, scene.Alias( ada ) ).Code, "a person's Guid names no channel" );
                Assert.AreEqual( 0, scene.ActiveMemberCount( notChat ) );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        #endregion What crosses the doors

        #region Join

        [TestMethod]
        public void JoiningAPublicChannelAddsTheCallerPushesThemAndPostsTheJoinLine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.WaitForPushes();

                var result = scene.Join( ada, room );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.IsFalse( result.IsPending, "the stand-in answered the push at once" );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );
                Assert.IsTrue( scene.WaitForPushes().SelectMany( p => p.Members ).Any( r => ( Guid ) r[0] == room && ( Guid ) r[1] == scene.Alias( ada ) ),
                    "the membership was pushed before the door answered" );

                var line = scene.Platform.Lines.Single();
                Assert.AreEqual( room, line.ChannelGuid );
                Assert.AreEqual( scene.Name( ada ) + " joined the channel.", line.Body );
                Assert.IsNull( line.SenderAliasGuid, "a system line is under nobody" );
            }
        }

        [TestMethod]
        public void JoiningAChannelChatWasNeverSentSendsEverybodyInIt()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Older group" );
                var people = new[] { "Ann", "Ben", "Cara" }.Select( scene.Fixture.AddPerson ).ToList();
                people.ForEach( id => scene.Fixture.AddMember( room, id ) );
                var ada = scene.AddChatPerson( "Ada" );
                Assert.IsNull( scene.Fixture.ChannelMark( room ) );

                // The door reads the room before it saves, and that read sends nothing.
                Assert.AreEqual( "ok", scene.Join( ada, room ).Code );

                var sent = scene.WaitForPushes().SelectMany( p => p.Members ).Where( r => ( Guid ) r[0] == room ).Select( r => ( Guid ) r[1] ).Distinct().ToList();
                CollectionAssert.AreEquivalent( people.Concat( new[] { ada } ).Select( scene.Alias ).ToList(), sent );
            }
        }

        [TestMethod]
        public void APinnedChannelThatIsNotPublicCanBeJoined()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Pinned room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = true;
                } );

                Assert.AreEqual( "ok", scene.Join( ada, room ).Code );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );
            }
        }

        [TestMethod]
        public void APrivateChannelOrAConversationCannotBeJoined()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                // The fixture's type pins every room, so this one is made neither public nor pinned.
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = false;
                } );
                var conversation = scene.Start( bo, scene.Alias( cy ) ).ChannelGuid.Value;

                // Neither is a room Ada may know of, so each is answered as one that does not exist.
                Assert.AreEqual( "door.not_found", scene.Join( ada, room ).Code );
                Assert.AreEqual( "door.not_found", scene.Join( ada, conversation ).Code );
                Assert.AreEqual( 0, scene.ActiveMemberCount( room ) );
                Assert.AreEqual( 2, scene.ActiveMemberCount( conversation ) );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void APersonBannedFromTheChannelCannotJoinItAgain()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, ada, m => m.IsChatBanned = true );

                Assert.AreEqual( "door.not_allowed", scene.Join( ada, room ).Code );

                var rows = scene.Memberships( room, ada );
                Assert.AreEqual( 1, rows.Count, "no second row beside the banned one" );
                Assert.IsTrue( rows[0].IsChatBanned, "and the ban stands" );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void AnArchivedOrInactiveMembershipIsRestoredRatherThanDuplicated()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, ada, m => m.IsArchived = true );
                scene.Fixture.AddMember( room, bo, m => m.GroupMemberStatus = GroupMemberStatus.Inactive );

                Assert.AreEqual( "ok", scene.Join( ada, room ).Code );
                Assert.AreEqual( "ok", scene.Join( bo, room ).Code );

                foreach ( var person in new[] { ada, bo } )
                {
                    var rows = scene.Memberships( room, person );
                    Assert.AreEqual( 1, rows.Count, "the old row is used again" );
                    Assert.IsFalse( rows[0].IsArchived );
                    Assert.AreEqual( GroupMemberStatus.Active, rows[0].GroupMemberStatus );
                }
            }
        }

        [TestMethod]
        public void ARemovedOrDemotedLeaderWhoJoinsAgainComesBackAsAMember()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, ada, m => { m.GroupRoleId = leader; m.IsArchived = true; } );
                scene.Fixture.AddMember( room, bo, m => { m.GroupRoleId = leader; m.GroupMemberStatus = GroupMemberStatus.Inactive; } );

                // Cy holds an archived leader row and an archived member row: the member row comes
                // back, so Rock never holds two of their rows in one role.
                scene.Fixture.AddMember( room, cy, m => { m.GroupRoleId = leader; m.IsArchived = true; } );
                scene.Fixture.AddMember( room, cy, m => m.IsArchived = true );

                foreach ( var person in new[] { ada, bo, cy } )
                {
                    Assert.AreEqual( "ok", scene.Join( person, room ).Code, "person " + person );

                    var live = scene.Memberships( room, person ).Where( m => !m.IsArchived && m.GroupMemberStatus == GroupMemberStatus.Active ).ToList();
                    Assert.AreEqual( 1, live.Count, "one live row for person " + person );
                    Assert.AreEqual( DefaultRoleId( scene ), live[0].GroupRoleId, "a join never brings back a leader's role, person " + person );
                }

                Assert.AreEqual( 1, scene.Memberships( room, ada ).Count, "no row is added beside the old one" );
                Assert.AreEqual( 1, scene.Memberships( room, bo ).Count );
                Assert.AreEqual( 2, scene.Memberships( room, cy ).Count );
            }
        }

        [TestMethod]
        public void ARemovedLeaderAddedBackByAManagerComesBackAsAMember()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var manager = scene.AddManagerRole();
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team", g => g.IsChatChannelPublicOverride = false );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( room, ada, m => { m.GroupRoleId = leader; m.IsArchived = true; } );
                scene.Fixture.AddMember( room, bo, m => { m.GroupRoleId = leader; m.GroupMemberStatus = GroupMemberStatus.Inactive; } );

                var result = scene.Add( lee, room, scene.Alias( ada ), scene.Alias( bo ) );

                Assert.AreEqual( "ok", result.Code, result.Message );
                foreach ( var person in new[] { ada, bo } )
                {
                    var rows = scene.Memberships( room, person );
                    Assert.AreEqual( 1, rows.Count, "the old row is used again, person " + person );
                    Assert.AreEqual( GroupMemberStatus.Active, rows[0].GroupMemberStatus );
                    Assert.AreEqual( DefaultRoleId( scene ), rows[0].GroupRoleId, "an add never brings back a leader's role, person " + person );
                }
            }
        }

        private static int DefaultRoleId( ChatDoorScene scene )
        {
            using ( var rockContext = new RockContext() )
            {
                return new GroupTypeService( rockContext ).GetSelect( scene.Fixture.SharedGroupTypeId, t => t.DefaultGroupRoleId ).Value;
            }
        }

        [TestMethod]
        public void JoiningAFullChannelIsRefusedWithASentence()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, bo );
                SetHardCapacity( scene, room, 1 );

                var result = scene.Join( ada, room );

                Assert.AreEqual( "door.not_allowed", result.Code, "the group's own limit was not answered as a refusal" );
                Assert.AreEqual( "You can't join this channel.", result.Message );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        [DataRow( false, DisplayName = "the old membership is inactive" )]
        [DataRow( true, DisplayName = "the old membership is archived" )]
        public void SomeoneWhoWasInAFullChannelBeforeCannotJoinItAgainUntilThereIsAPlace( bool isArchived )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, bo, m =>
                {
                    m.IsArchived = isArchived;
                    m.GroupMemberStatus = isArchived ? GroupMemberStatus.Active : GroupMemberStatus.Inactive;
                } );
                SetHardCapacity( scene, room, 1 );

                var refused = scene.Join( bo, room );

                Assert.AreEqual( "door.not_allowed", refused.Code, "a membership brought back went past the group's limit" );
                Assert.AreEqual( "You can't join this channel.", refused.Message );
                CollectionAssert.AreEqual( new[] { ada }, scene.ActiveMembers( room ) );
                Assert.AreEqual( 0, scene.Platform.Posts );

                SetHardCapacity( scene, room, 2 );

                Assert.AreEqual( "ok", scene.Join( bo, room ).Code, "with a place free the old membership comes back" );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( room ) );
            }
        }

        [TestMethod]
        public void AJoinAWorkflowStopsIsRefusedAndAnnouncesNobody()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.StopMembershipSavesOf( ada );

                var result = scene.Join( ada, room );

                Assert.AreEqual( "door.not_allowed", result.Code, "a save Rock stopped was answered as done" );
                Assert.AreEqual( "You can't join this channel.", result.Message );
                Assert.AreEqual( 0, scene.ActiveMemberCount( room ) );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        [DataRow( "leave a channel", "You can't leave this channel." )]
        [DataRow( "leave a conversation", "You can't leave this conversation." )]
        [DataRow( "remove from a channel", "That person can't be removed." )]
        [DataRow( "remove from a conversation", "That person can't be removed." )]
        [DataRow( "rename a conversation", "This conversation can't be renamed." )]
        public void AChangeAWorkflowStopsIsRefusedAndAnnouncesNothing( string act, string sentence )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var manager = scene.AddManagerRole();
                var channel = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( channel, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( channel, bo );
                var conversation = scene.Start( lee, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                var room = act.EndsWith( "channel" ) ? channel : conversation;
                var name = scene.Group( room ).Name;
                var pushes = scene.WaitForPushes().Count;
                scene.Fixture.StopMembershipSavesOf( bo );
                scene.Fixture.StopSaves<Group>( "Id", scene.Group( conversation ).Id );

                var result = act.StartsWith( "leave" ) ? scene.Leave( bo, room )
                    : act.StartsWith( "remove" ) ? scene.Remove( lee, room, scene.Alias( bo ) )
                    : scene.Rename( lee, room, "New name" );

                Assert.AreEqual( "door.not_allowed", result.Code, "a save Rock stopped was answered as done" );
                Assert.AreEqual( sentence, result.Message );
                CollectionAssert.Contains( scene.ActiveMembers( room ), bo );
                Assert.AreEqual( name, scene.Group( room ).Name );
                Assert.AreEqual( 0, scene.Platform.Posts, "nothing happened, so no line says it did" );
                Assert.AreEqual( pushes, scene.WaitForPushes().Count );
            }
        }

        [TestMethod]
        public void JoiningAChannelThePersonIsAlreadyInChangesNothingAndPostsNoLine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, ada );

                Assert.AreEqual( "ok", scene.Join( ada, room ).Code, "a join sent twice is answered as done" );
                Assert.AreEqual( 1, scene.Memberships( room, ada ).Count );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        [Timeout( 60000 )]
        [DataRow( false )]
        [DataRow( true )]
        public async Task TwoJoinsOfOnePersonAtOnceMakeOneMembershipAndOneLine( bool isReturning )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var firstContext = new RockContext() )
            using ( var overlap = new PausedMembershipWrite( firstContext ) )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                if ( isReturning )
                {
                    scene.Fixture.AddMember( room, ada, m => m.GroupMemberStatus = GroupMemberStatus.Inactive );
                }

                scene.WaitForPushes();

                var first = Task.Run( async () =>
                {
                    using ( ChatSyncProjectionFixture.InsideRequest() )
                    {
                        var caller = new PersonService( firstContext ).Get( ada );
                        var session = ChatSessionHelper.BuildSessionContext( caller, scene.Configuration, firstContext );
                        return await ChatDoorHelper.JoinChannelAsync( caller, room, session, firstContext );
                    }
                } );

                Task<Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatMembershipResultBag> second = null;
                try
                {
                    Assert.IsTrue( overlap.WriteReached.Wait( TimeSpan.FromSeconds( 15 ) ), "the first join reached its membership write" );
                    second = Task.Run( () => scene.Join( ada, room ) );
                    Assert.IsTrue( await IsDoneOrWaitingForALock( second ), "the second join overlapped the first, rather than starting after it" );
                }
                finally
                {
                    overlap.ReleaseWrite.Set();
                    await first;
                    if ( second != null )
                    {
                        await second;
                    }
                }

                TestContext.WriteLine( $"First: {first.Result.Code}; second: {second.Result.Code}; memberships: {scene.Memberships( room, ada ).Count}; lines: {scene.Platform.Posts}." );
                Assert.AreEqual( 1, scene.Platform.Posts, "the room is told once" );
                Assert.AreEqual( 1, scene.Memberships( room, ada ).Count );
                Assert.AreEqual( "ok", first.Result.Code, first.Result.Message );
                Assert.AreEqual( "ok", second.Result.Code, second.Result.Message );
            }
        }

        [TestMethod]
        [Timeout( 60000 )]
        public void AJoinThatWaitsTooLongForAnotherAnswersTryAgainAndChangesNothing()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var other = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );

                // A separate SQL session stands for another server that is joining the same person.
                other.Database.Connection.Open();
                Assert.IsTrue( other.Database.SqlQuery<int>(
                    "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource = @p0,"
                    + " @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @result;",
                    typeof( ChatDoorHelper ).FullName + ":join:" + scene.Group( room ).Id + "-" + ada ).Single() >= 0 );

                var result = scene.Join( ada, room );

                Assert.AreEqual( "rpc.unavailable", result.Code, "worth asking again" );
                Assert.IsNull( result.Message );
                Assert.AreEqual( 0, scene.Memberships( room, ada ).Count, "nothing changed without the lock" );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void ACallerTheSessionGatesRefuseJoinsNothing()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var banned = scene.AddChatPerson( "Banned" );
                scene.SetAge( banned, 40 );
                scene.AddToBanList( banned );
                var child = scene.AddChatPerson( "Child" );
                scene.SetAge( child, 12 );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );

                Assert.AreEqual( "banned", scene.Join( banned, room ).Code );
                Assert.AreEqual( "age_restricted", scene.Join( child, room ).Code );
                Assert.AreEqual( 0, scene.ActiveMemberCount( room ) );
            }
        }

        [TestMethod]
        public void AJoinWhosePushMissesItsBudgetAnswersPendingAndTheMembershipStands()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Platform.PushDelay = TimeSpan.FromSeconds( 4 );

                var result = scene.Join( ada, room );

                Assert.AreEqual( "ok", result.Code, "Rock committed the membership, so the door succeeded" );
                Assert.IsTrue( result.IsPending, "but the platform had not taken it yet" );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );
            }
        }

        [TestMethod]
        public void ALineThePlatformCannotTakeDoesNotUndoTheJoin()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Platform.IsPostFailing = true;

                Assert.AreEqual( "ok", scene.Join( ada, room ).Code, "the membership is what was asked for, and it was made" );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );
            }
        }

        #endregion Join

        #region Leave

        [TestMethod]
        public void LeavingAChannelRemovesTheRockMembershipAndPushesItsAbsenceWithNoLine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, ada );
                scene.WaitForPushes();

                var result = scene.Leave( ada, room );

                Assert.AreEqual( "ok", result.Code, result.Message );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada, "leaving the chat leaves the Rock group" );
                Assert.IsTrue( scene.WaitForPushes().SelectMany( p => p.AbsentMembers ).Contains( (room, scene.Alias( ada )) ),
                    "the platform was told the membership is gone" );
                Assert.AreEqual( 0, scene.Platform.Posts, "a channel shows no line when someone leaves" );
            }
        }

        [TestMethod]
        public void AChannelThatDoesNotAllowLeavingCannotBeLeft()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Kept room", g => g.IsLeavingChatChannelAllowedOverride = false );
                scene.Fixture.AddMember( room, ada );

                Assert.AreEqual( "door.not_allowed", scene.Leave( ada, room ).Code );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );
            }
        }

        [TestMethod]
        public void ABannedMemberCannotLeaveSinceThatWouldDeleteTheBan()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, ada, m => m.IsChatBanned = true );

                Assert.AreEqual( "door.not_allowed", scene.Leave( ada, room ).Code );
                Assert.IsTrue( scene.Memberships( room, ada ).Single().IsChatBanned );
            }
        }

        [TestMethod]
        public void AChannelThePersonIsNotInHasNothingToLeave()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );

                Assert.AreEqual( "door.not_member", scene.Leave( ada, room ).Code );
            }
        }

        [TestMethod]
        public void AConversationOfTwoCannotBeLeftAndAGroupConversationCanWithALine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var pair = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;

                Assert.AreEqual( "door.not_allowed", scene.Leave( ada, pair ).Code, "a conversation of two is hidden, not left" );
                Assert.AreEqual( 2, scene.ActiveMemberCount( pair ) );

                Assert.AreEqual( "ok", scene.Leave( cy, group ).Code );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( group ) );
                Assert.AreEqual( scene.Name( cy ) + " left the conversation.", scene.Platform.Lines.Single( l => l.ChannelGuid == group ).Body );
            }
        }

        #endregion Leave

        #region Add

        [TestMethod]
        public void AManagerAddsPeopleToAChannelPushesThemAndPostsOneLine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team", g => g.IsChatChannelPublicOverride = false );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.WaitForPushes();

                var result = scene.Add( lee, room, scene.Alias( bo ), scene.Alias( cy ) );

                Assert.AreEqual( "ok", result.Code, result.Message );
                CollectionAssert.IsSubsetOf( new[] { bo, cy }, scene.ActiveMembers( room ) );
                var pushed = scene.WaitForPushes().SelectMany( p => p.Members ).Where( r => ( Guid ) r[0] == room ).Select( r => ( Guid ) r[1] ).ToList();
                CollectionAssert.IsSubsetOf( new[] { scene.Alias( bo ), scene.Alias( cy ) }, pushed );
                Assert.AreEqual( $"{scene.Name( lee )} added {scene.Name( bo )} and {scene.Name( cy )}.", scene.Platform.Lines.Single().Body );
            }
        }

        /// <summary>
        /// What is the same question for everybody is asked once, and each person's gates once.
        /// </summary>
        [TestMethod]
        public void AddingEightPeopleAsksEachOfThemOnce()
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Fixture.EnsureChatPeopleGroup();
                var lee = scene.AddChatPerson( "Lee" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team", g => g.IsChatChannelPublicOverride = false );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                var people = Enumerable.Range( 1, 9 ).Select( i => scene.AddChatPerson( "Person" + i ) ).ToList();
                people.ForEach( p => scene.OpenSession( p ) );
                scene.WaitForPushes();

                List<string> ReadsOfAdding( IEnumerable<int> added )
                {
                    var aliases = added.Select( scene.Alias ).ToArray();
                    using ( var reads = new Reads() )
                    {
                        Assert.AreEqual( "ok", scene.Add( lee, room, aliases ).Code );
                        return reads.Commands;
                    }
                }

                var one = ReadsOfAdding( people.Take( 1 ) );
                var eight = ReadsOfAdding( people.Skip( 1 ) );
                Console.WriteLine( $"reads until the save: {one.Count} for one person, {eight.Count} for eight" );

                Assert.AreEqual( 9, eight.Count( c => c.Contains( "[ChatBot]" ) ), "the gates of the caller and of each person, once" );
                Assert.AreEqual( one.Count( c => c.Contains( "[IsChatBanned] = 1" ) ), eight.Count( c => c.Contains( "[IsChatBanned] = 1" ) ), "bans in the room are read together" );
                Assert.AreEqual( 8, scene.ActiveMembers( room ).Count( people.Skip( 1 ).Contains ) );
            }
        }

        [TestMethod]
        public void SomeoneWithoutTheRightToManageMembersCannotAddToAChannel()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team", g => g.IsChatChannelPublicOverride = false );
                scene.Fixture.AddMember( room, ada );

                Assert.AreEqual( "door.not_allowed", scene.Add( ada, room, scene.Alias( bo ) ).Code );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), bo );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void SomeoneChatKeepsOutIsNotAddedAndNobodyElseIsEither()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo" );
                var gil = scene.AddChatPerson( "Gil" );
                scene.AddToBanList( gil );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team", g => g.IsChatChannelPublicOverride = false );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );

                var result = scene.Add( lee, room, scene.Alias( bo ), scene.Alias( gil ) );

                Assert.AreEqual( "door.target_not_eligible", result.Code );
                Assert.AreEqual( scene.Alias( gil ), result.PersonAliasGuid, "the refusal names who cannot be added" );
                Assert.AreEqual( 1, scene.ActiveMemberCount( room ), "a refusal adds nobody" );
            }
        }

        [TestMethod]
        [DataRow( false, DisplayName = "people new to chat" )]
        [DataRow( true, DisplayName = "people chat already knows" )]
        public void AnAddPastTheGroupsCapacityAddsNobodyAndSaysWhy( bool hasEveryoneOpenedChat )
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Fixture.EnsureChatPeopleGroup();
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team", g => g.IsChatChannelPublicOverride = false );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                if ( hasEveryoneOpenedChat )
                {
                    scene.OpenSession( bo );
                    scene.OpenSession( cy );
                }

                // One place is left, so each of the two would fit alone.
                SetHardCapacity( scene, room, 2 );
                var pushes = scene.WaitForPushes().Count;

                var refused = scene.Add( lee, room, scene.Alias( bo ), scene.Alias( cy ) );

                Assert.AreEqual( "door.not_allowed", refused.Code, "the group's own limit was not answered as a refusal" );
                Assert.AreEqual( "Nobody was added. This channel may be full, or someone may not meet its requirements.", refused.Message );
                CollectionAssert.AreEqual( new[] { lee }, scene.ActiveMembers( room ), "a refusal adds nobody" );
                Assert.AreEqual( pushes, scene.WaitForPushes().Count, "a refusal pushes nothing" );
                Assert.AreEqual( 0, scene.Platform.Posts );
                if ( !hasEveryoneOpenedChat )
                {
                    Assert.AreEqual( 0, scene.Memberships( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo ).Count, "a refusal enrols nobody" );
                }

                // With a place for each, the same two are added and pushed together.
                SetHardCapacity( scene, room, 3 );
                var added = scene.Add( lee, room, scene.Alias( bo ), scene.Alias( cy ) );

                Assert.AreEqual( "ok", added.Code, added.Message );
                CollectionAssert.AreEquivalent( new[] { lee, bo, cy }, scene.ActiveMembers( room ) );
                var push = scene.WaitForPushes().Skip( pushes ).Single( p => p.Members.Any( r => ( Guid ) r[0] == room ) );
                CollectionAssert.IsSubsetOf( new[] { scene.Alias( bo ), scene.Alias( cy ) }, push.Members.Where( r => ( Guid ) r[0] == room ).Select( r => ( Guid ) r[1] ).ToList(), "one push carries both" );
            }
        }

        [TestMethod]
        [DataRow( false, DisplayName = "the old membership is inactive" )]
        [DataRow( true, DisplayName = "the old membership is archived" )]
        public void SomeoneWhoWasInAFullChannelBeforeIsNotAddedBack( bool isArchived )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( room, bo, m =>
                {
                    m.IsArchived = isArchived;
                    m.GroupMemberStatus = isArchived ? GroupMemberStatus.Active : GroupMemberStatus.Inactive;
                } );
                SetHardCapacity( scene, room, 1 );

                Assert.AreEqual( "door.not_allowed", scene.Add( lee, room, scene.Alias( bo ) ).Code );
                CollectionAssert.AreEqual( new[] { lee }, scene.ActiveMembers( room ) );
            }
        }

        [TestMethod]
        public void AnAddWhoseLastPersonAWorkflowStopsAddsNobodyAndAnnouncesNobody()
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Fixture.EnsureChatPeopleGroup();
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.StopMembershipSavesOf( cy );
                var pushes = scene.WaitForPushes().Count;

                var refused = scene.Add( lee, room, scene.Alias( bo ), scene.Alias( cy ) );

                Assert.AreEqual( "door.not_allowed", refused.Code, "a save Rock stopped was answered as done" );
                CollectionAssert.AreEqual( new[] { lee }, scene.ActiveMembers( room ), "a refusal adds nobody" );
                Assert.AreEqual( 0, scene.Memberships( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo ).Count, "a refusal enrols nobody" );
                Assert.AreEqual( pushes, scene.WaitForPushes().Count, "a refusal pushes nothing" );
                Assert.AreEqual( 0, scene.Platform.Posts, "nobody joined, so no line says they did" );
            }
        }

        [TestMethod]
        public void AnAddOfSomeoneWhoDoesNotMeetTheGroupsRequirementAddsNobodyAndNamesNeither()
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Fixture.EnsureChatPeopleGroup();
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var manager = scene.AddManagerRole();
                var trained = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Trained" );
                scene.Fixture.AddMember( trained, bo );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team", g => g.IsChatChannelPublicOverride = false );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.RequireMembershipOfEither( room, room, trained );

                var refused = scene.Add( lee, room, scene.Alias( bo ), scene.Alias( cy ) );

                // Who failed, and what they failed, are the church's to know and not every leader's.
                Assert.AreEqual( "door.not_allowed", refused.Code );
                Assert.AreEqual( "Nobody was added. This channel may be full, or someone may not meet its requirements.", refused.Message );
                Assert.IsNull( refused.PersonAliasGuid );
                CollectionAssert.AreEqual( new[] { lee }, scene.ActiveMembers( room ), "a refusal adds nobody" );
                Assert.AreEqual( 0, scene.Platform.Posts );

                Assert.AreEqual( "ok", scene.Add( lee, room, scene.Alias( bo ) ).Code, "someone who meets it is added" );
                CollectionAssert.AreEquivalent( new[] { lee, bo }, scene.ActiveMembers( room ) );
            }
        }

        [TestMethod]
        public void TheShapeOfAnAddIsChecked()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                var nine = Enumerable.Range( 0, 9 ).Select( i => scene.Alias( scene.AddChatPerson( "Many" + i ) ) ).ToArray();

                Assert.AreEqual( "door.bad_request", scene.Add( lee, room ).Code, "nobody named" );
                Assert.AreEqual( "door.bad_request", scene.Add( lee, room, nine ).Code, "more than eight at once" );
                Assert.AreEqual( "door.not_found", scene.Add( lee, room, Guid.NewGuid() ).Code, "a Guid that is nobody" );
                Assert.AreEqual( 1, scene.ActiveMemberCount( room ) );
            }
        }

        [TestMethod]
        public void AGroupConversationsMemberAddsSomeoneTheyMayMessageWithALine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;

                Assert.AreEqual( "ok", scene.Add( bo, group, scene.Alias( dee ) ).Code, "any member may add" );
                CollectionAssert.Contains( scene.ActiveMembers( group ), dee );
                Assert.AreEqual( $"{scene.Name( bo )} added {scene.Name( dee )}.", scene.Platform.Lines.Single( l => l.ChannelGuid == group ).Body );
            }
        }

        [TestMethod]
        public void AGroupConversationTakesNobodyTheAdderCouldNotMessageAndNeverMoreThanNine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var others = Enumerable.Range( 0, 7 ).Select( i => scene.AddChatPerson( "Other" + i, isOpenDmAllowed: true ) ).ToList();
                var closed = scene.AddChatPerson( "Closed", isOpenDmAllowed: false );
                var group = scene.Start( ada, others.Select( scene.Alias ).ToArray() ).ChannelGuid.Value;

                var refused = scene.Add( ada, group, scene.Alias( closed ) );
                Assert.AreEqual( "door.target_not_eligible", refused.Code, "Open DM off and nothing private shared" );
                Assert.AreEqual( scene.Alias( closed ), refused.PersonAliasGuid );

                var ninth = scene.AddChatPerson( "Ninth", isOpenDmAllowed: true );
                var tenth = scene.AddChatPerson( "Tenth", isOpenDmAllowed: true );
                Assert.AreEqual( "door.bad_request", scene.Add( ada, group, scene.Alias( ninth ), scene.Alias( tenth ) ).Code, "ten would be one too many" );
                Assert.AreEqual( 8, scene.ActiveMemberCount( group ) );

                Assert.AreEqual( "ok", scene.Add( ada, group, scene.Alias( ninth ) ).Code, "nine is the most" );
                Assert.AreEqual( 9, scene.ActiveMemberCount( group ) );
            }
        }

        [TestMethod]
        public void AGroupConversationTakesSomeoneSharedOnlyThroughARoomThatHidesItsRosterFromItsLeaderAlone()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var lee = scene.AddChatPerson( "Lee", isOpenDmAllowed: true );
                var closed = scene.AddChatPerson( "Closed", isOpenDmAllowed: false );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Hidden private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.CanViewMembersOverride = false;
                } );
                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, closed );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ), scene.Alias( lee ) ).ChannelGuid.Value;

                var refused = scene.Add( ada, group, scene.Alias( closed ) );
                Assert.AreEqual( "door.target_not_eligible", refused.Code, "a plain member may not see who is in the room, so it gives no reach" );
                Assert.AreEqual( scene.Alias( closed ), refused.PersonAliasGuid );
                Assert.AreEqual( 4, scene.ActiveMemberCount( group ), "and nobody was added" );

                Assert.AreEqual( "ok", scene.Add( lee, group, scene.Alias( closed ) ).Code, "the room's leader may see its roster, so they add them" );
                CollectionAssert.Contains( scene.ActiveMembers( group ), closed );
            }
        }

        [TestMethod]
        public void AddingToAConversationOfTwoIsRefusedSoItStaysPrivate()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var pair = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;

                Assert.AreEqual( "door.not_allowed", scene.Add( ada, pair, scene.Alias( cy ) ).Code, "a new group conversation is started instead" );
                Assert.AreEqual( 2, scene.ActiveMemberCount( pair ) );
            }
        }

        #endregion Add

        #region Remove

        [TestMethod]
        public void AManagerRemovesSomeoneFromAChannelWithNoLine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( room, bo );
                scene.WaitForPushes();

                Assert.AreEqual( "ok", scene.Remove( lee, room, scene.Alias( bo ) ).Code );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), bo );
                Assert.IsTrue( scene.WaitForPushes().SelectMany( p => p.AbsentMembers ).Contains( (room, scene.Alias( bo )) ) );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void ARemoveIsRefusedWithoutTheRightForABannedMemberAndForOneself()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var ada = scene.AddChatPerson( "Ada" );
                var bea = scene.AddChatPerson( "Bea" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, bea, m => m.IsChatBanned = true );

                Assert.AreEqual( "door.not_allowed", scene.Remove( ada, room, scene.Alias( lee ) ).Code, "no right to manage members" );
                Assert.AreEqual( "door.not_allowed", scene.Remove( lee, room, scene.Alias( bea ) ).Code, "removing a banned member would lift the ban" );
                Assert.AreEqual( "door.bad_request", scene.Remove( lee, room, scene.Alias( lee ) ).Code, "leaving has its own door" );
                Assert.AreEqual( 3, scene.ActiveMemberCount( room ) );
            }
        }

        [TestMethod]
        public void AnyMemberRemovesSomeoneFromAGroupConversationWithALineButNotFromAConversationOfTwo()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var pair = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;

                Assert.AreEqual( "door.not_allowed", scene.Remove( ada, pair, scene.Alias( bo ) ).Code );
                Assert.AreEqual( "ok", scene.Remove( bo, group, scene.Alias( cy ) ).Code );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( group ) );
                Assert.AreEqual( $"{scene.Name( bo )} removed {scene.Name( cy )}.", scene.Platform.Lines.Single( l => l.ChannelGuid == group ).Body );
            }
        }

        #endregion Remove

        #region Removing a leader

        [TestMethod]
        public void AManagerWhoIsNotAChatAdministratorCannotRemoveALeader()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var manager = scene.AddManagerRole();
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bo, m => m.GroupRoleId = leader );

                var result = scene.Remove( lee, room, scene.Alias( ada ) );

                Assert.AreEqual( "door.not_allowed", result.Code );
                Assert.AreEqual( "Only Chat Administrators can remove a leader.", result.Message );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );
            }
        }

        [TestMethod]
        public void AChatAdministratorRemovesALeaderOfAnySharedChannelWithNoLine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // A Chat Administrator manages every shared channel, so they need neither a role
                // in this one nor its Manage Members right.
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                scene.MakeChatAdministrator( admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bo, m => m.GroupRoleId = leader );
                scene.WaitForPushes();

                Assert.AreEqual( "ok", scene.Remove( admin, room, scene.Alias( ada ) ).Code );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada );
                Assert.IsTrue( scene.WaitForPushes().SelectMany( p => p.AbsentMembers ).Contains( (room, scene.Alias( ada )) ) );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void RemovingTheLastLeaderNeedsALiveListedUnbannedMemberToLeadNext()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var bea = scene.AddChatPerson( "Bea" );
                var cy = scene.AddChatPerson( "Cy" );
                var eve = scene.AddChatPerson( "Eve" );
                scene.MakeChatAdministrator( admin );
                scene.AddToBanList( eve );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bea, m => m.IsChatBanned = true );
                scene.Fixture.AddMember( room, eve );

                Assert.AreEqual( "door.bad_request", scene.Remove( admin, room, scene.Alias( ada ) ).Code, "nobody named to lead next" );
                Assert.AreEqual( "door.bad_request", scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( ada ) ).Code, "the leader removed cannot lead next" );
                Assert.AreEqual( "door.bad_request", scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( bea ) ).Code, "banned from the room" );
                Assert.AreEqual( "door.bad_request", scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( cy ) ).Code, "not in the room" );
                Assert.AreEqual( "door.bad_request", scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( eve ) ).Code, "on the Chat Ban List, so not listed" );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );
                Assert.AreEqual( leader, scene.Memberships( room, ada ).Single().GroupRoleId, "a refusal changes nobody's role" );
            }
        }

        [TestMethod]
        [DataRow( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING, false, false )]
        [DataRow( null, false, false )]
        [DataRow( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE, true, true )]
        [DataRow( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE, false, true )]
        public void LeaderRemovalAndProjectionAgreeOnRecordStatus( string statusGuid, bool deceased, bool inactive )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var other = scene.AddChatPerson( "Other" );
                scene.MakeChatAdministrator( admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, other, m => m.GroupRoleId = leader );
                scene.WaitForPushes();

                scene.Fixture.SetRecordStatusDirectly( other, statusGuid, deceased );
                var payload = scene.Fixture.Project();
                var alias = payload.Row( "aliases", "person_alias_guid", scene.Alias( other ) );
                var removal = scene.Remove( admin, room, scene.Alias( ada ) );
                Assert.AreEqual( inactive, ( bool ) payload.Value( "aliases", alias, "is_inactive" ) );
                Assert.AreEqual( inactive ? "door.bad_request" : "ok", removal.Code );
            }
        }

        [TestMethod]
        public void ALeaderOnTheBanListOrInactiveDoesNotKeepTheRoomLed()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // Bea and Cy hold leader rows in Rock, but chat lists neither of them, so Ada is
                // the last leader anyone in chat sees and removing her names who leads next.
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var bea = scene.AddChatPerson( "Bea" );
                var cy = scene.AddChatPerson( "Cy" );
                var di = scene.AddChatPerson( "Di" );
                scene.MakeChatAdministrator( admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bea, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, cy, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, di );
                scene.AddToBanList( bea );
                scene.MakeInactive( cy );

                Assert.AreEqual( "door.bad_request", scene.Remove( admin, room, scene.Alias( ada ) ).Code, "nobody chat lists still leads" );
                Assert.AreEqual( "ok", scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( di ) ).Code );
                Assert.AreEqual( leader, scene.Memberships( room, di ).Single().GroupRoleId, "Di leads next" );
            }
        }

        [TestMethod]
        public void RemovingTheLastLeaderWithAReplacementMovesTheReplacementToTheLeadersRoleInOnePush()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                scene.MakeChatAdministrator( admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Pastor", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bo );
                scene.WaitForPushes();

                Assert.AreEqual( "ok", scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( bo ) ).Code );

                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada );
                Assert.AreEqual( leader, scene.Memberships( room, bo ).Single().GroupRoleId, "the replacement takes the removed leader's own role" );

                var push = scene.WaitForPushes().Single( p => p.AbsentMembers.Contains( (room, scene.Alias( ada )) ) );
                Assert.IsTrue( push.Members.Any( r => ( Guid ) r[0] == room && ( Guid ) r[1] == scene.Alias( bo ) ), "the new leader goes in the same push as the removal" );

                var payload = scene.Fixture.Project();
                var row = payload.Rows( "members" ).Single( r => ( Guid ) r[0] == room && ( Guid ) r[1] == scene.Alias( bo ) );
                Assert.IsTrue( ( bool ) payload.Value( "members", row, "is_leader" ), "the platform is told the replacement leads" );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        [Timeout( 60000 )]
        public async Task TwoAdministratorsRemovingDifferentLeadersCannotLeaveTheChannelWithoutALeader()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var firstContext = new RockContext() )
            using ( var secondContext = new RockContext() )
            using ( var overlap = new PausedMembershipWrite( firstContext ) )
            {
                var firstAdmin = scene.AddChatPerson( "First admin" );
                var secondAdmin = scene.AddChatPerson( "Second admin" );
                scene.MakeChatAdministrator( firstAdmin );
                scene.MakeChatAdministrator( secondAdmin );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var leaderRole = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Two leaders" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leaderRole );
                scene.Fixture.AddMember( room, bo, m => m.GroupRoleId = leaderRole );
                scene.WaitForPushes();
                var adaAlias = scene.Alias( ada );
                var boAlias = scene.Alias( bo );

                Task<Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatMembershipResultBag> RemoveAsync( RockContext rockContext, int adminId, Guid target )
                {
                    return Task.Run( async () =>
                    {
                        using ( ChatSyncProjectionFixture.InsideRequest() )
                        {
                            var caller = new PersonService( rockContext ).Get( adminId );
                            var session = ChatSessionHelper.BuildSessionContext( caller, scene.Configuration, rockContext );
                            return await ChatDoorHelper.RemoveMemberAsync( caller, room, target, null, session, rockContext );
                        }
                    } );
                }

                var first = RemoveAsync( firstContext, firstAdmin, adaAlias );
                Task<Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatMembershipResultBag> second = null;
                try
                {
                    Assert.IsTrue( overlap.WriteReached.Wait( TimeSpan.FromSeconds( 15 ) ), "the first request reached its actual membership write" );
                    second = RemoveAsync( secondContext, secondAdmin, boAlias );

                    Assert.IsTrue( await IsDoneOrWaitingForALock( second ), "the second request overlapped the first write, rather than starting after it" );
                }
                finally
                {
                    overlap.ReleaseWrite.Set();
                    await first;
                    if ( second != null )
                    {
                        await second;
                    }
                }

                TestContext.WriteLine( $"First removal: {first.Result.Code}; second removal: {second.Result.Code}; remaining members: {scene.ActiveMembers( room ).Count}." );
                Assert.AreEqual( "ok", first.Result.Code, first.Result.Message );
                Assert.AreEqual( "door.bad_request", second.Result.Code, "after the first removal, the remaining leader needs a replacement" );
                CollectionAssert.AreEquivalent( new[] { bo }, scene.ActiveMembers( room ), "one live leader remains" );
            }
        }

        [TestMethod]
        [Timeout( 30000 )]
        public void ARemovalWhoseChannelLockIsHeldAnswersTryAgainAndChangesNothing()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var holder = new RockContext() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                scene.MakeChatAdministrator( admin );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var leaderRole = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Busy room" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leaderRole );
                scene.Fixture.AddMember( room, bo );
                scene.WaitForPushes();

                // A separate SQL session represents another server holding this room's lock.
                // It cannot be bypassed by a process-local lock or a second provider instance.
                holder.Database.Connection.Open();
                var acquired = holder.Database.SqlQuery<int>(
                    "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource = @p0,"
                    + " @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @result;",
                    typeof( ChatDoorHelper ).FullName + ":" + room.ToString( "N" ) ).Single();
                Assert.IsTrue( acquired >= 0, "the competing server holds the room's SQL application lock" );

                var result = scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( bo ) );

                Assert.AreEqual( "door.not_allowed", result.Code );
                StringAssert.Contains( result.Message, "Try again" );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( room ), "nothing changed without the lock" );
                Assert.IsTrue( scene.Memberships( room, ada ).Single().GroupRoleId == leaderRole );
                Assert.IsTrue( scene.Memberships( room, bo ).Single().GroupRoleId != leaderRole );
            }
        }

        [TestMethod]
        [Timeout( 30000 )]
        public void ARemovalFromARoomTheCallerCannotKnowOfAnswersNotFoundWithoutWaitingOnItsLock()
        {
            // The room's lock is taken only once the room is one the caller may know of, so a held
            // lock never tells a stranger the Guid names a room.
            using ( var scene = new ChatDoorScene() )
            using ( var holder = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var hidden = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = false;
                } );
                scene.Fixture.AddMember( hidden, bo );
                var nothing = Guid.NewGuid();
                scene.WaitForPushes();

                holder.Database.Connection.Open();
                foreach ( var guid in new[] { hidden, nothing } )
                {
                    var acquired = holder.Database.SqlQuery<int>(
                        "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource = @p0,"
                        + " @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @result;",
                        typeof( ChatDoorHelper ).FullName + ":" + guid.ToString( "N" ) ).Single();
                    Assert.IsTrue( acquired >= 0, "another server holds the lock on " + guid );
                }

                Assert.AreEqual( "door.not_found", scene.Remove( ada, hidden, scene.Alias( bo ) ).Code, "a private room Ada is not in" );
                Assert.AreEqual( "door.not_found", scene.Remove( ada, nothing, scene.Alias( bo ) ).Code, "a Guid naming nothing" );
                CollectionAssert.Contains( scene.ActiveMembers( hidden ), bo );
            }
        }

        /// <summary>
        /// Whether a second request, while the first is held at its write, either commits its stale
        /// decision or is proved by SQL to wait for one of chat's application locks. Merely sleeping
        /// would let a slow request hide the race.
        /// </summary>
        private static async Task<bool> IsDoneOrWaitingForALock( Task request )
        {
            var wait = Stopwatch.StartNew();
            using ( var observer = new RockContext() )
            {
                while ( !request.IsCompleted && wait.Elapsed < TimeSpan.FromSeconds( 10 ) )
                {
                    var isWaiting = observer.Database.SqlQuery<int>(
                        "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = 'APPLICATION'"
                        + " AND resource_database_id = DB_ID() AND request_status = 'WAIT'"
                        + " AND resource_description LIKE '%Rock.Communication.Chat.Platform%'" ).Single() > 0;
                    if ( isWaiting )
                    {
                        return true;
                    }

                    await Task.Delay( 20 );
                }
            }

            return request.IsCompleted;
        }

        /// <summary>
        /// Owns an EF command interceptor that pauses one request immediately before its first
        /// membership write, after its leader and projection reads have completed.
        /// </summary>
        private sealed class PausedMembershipWrite : DbCommandInterceptor, IDisposable
        {
            private readonly RockContext _context;

            private int _hasPaused;

            public ManualResetEventSlim WriteReached { get; } = new ManualResetEventSlim();

            public ManualResetEventSlim ReleaseWrite { get; } = new ManualResetEventSlim();

            public PausedMembershipWrite( RockContext context )
            {
                _context = context;
                DbInterception.Add( this );
            }

            public override void NonQueryExecuting( DbCommand command, DbCommandInterceptionContext<int> interceptionContext )
            {
                PauseWrite( command, interceptionContext );
            }

            public override void ReaderExecuting( DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext )
            {
                PauseWrite( command, interceptionContext );
            }

            private void PauseWrite( DbCommand command, DbInterceptionContext interceptionContext )
            {
                var isMembershipWrite = command.CommandText.Contains( "[GroupMember]" )
                    && ( command.CommandText.Contains( "DELETE " ) || command.CommandText.Contains( "UPDATE " ) || command.CommandText.Contains( "INSERT " ) );
                if ( !interceptionContext.DbContexts.Contains( _context ) || !isMembershipWrite || Interlocked.Exchange( ref _hasPaused, 1 ) != 0 )
                {
                    return;
                }

                WriteReached.Set();
                if ( !ReleaseWrite.Wait( TimeSpan.FromSeconds( 30 ) ) )
                {
                    throw new TimeoutException( "The test did not release the membership write." );
                }
            }

            public void Dispose()
            {
                ReleaseWrite.Set();
                DbInterception.Remove( this );
                WriteReached.Dispose();
                ReleaseWrite.Dispose();
            }
        }

        [TestMethod]
        public void ANextLeaderTheRolesOwnRulesRefuseIsAnsweredWithASentenceAndChangesNothing()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // Bea holds the role too but is on the Chat Ban List, so Ada is the last leader chat
                // shows, and the role allows one active holder, so Bo cannot take it beside Bea.
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var bea = scene.AddChatPerson( "Bea" );
                var bo = scene.AddChatPerson( "Bo" );
                scene.MakeChatAdministrator( admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Pastor", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bea, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bo );
                scene.AddToBanList( bea );
                SetRoleMaxCount( leader, 1 );
                var boRole = scene.Memberships( room, bo ).Single().GroupRoleId;

                var result = scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( bo ) );

                Assert.AreEqual( "door.not_allowed", result.Code, "the role's own limit was not answered as a refusal" );
                Assert.AreEqual( "That person can't lead this channel.", result.Message );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada, "the leader was removed although nobody could take the role" );
                Assert.AreEqual( boRole, scene.Memberships( room, bo ).Single().GroupRoleId, "a refusal changes nobody's role" );
            }
        }

        [TestMethod]
        public void TheLastLeaderOfARoleForOneIsReplacedInIt()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // The removed leader's own place in the role is what the next leader takes, so a
                // role that allows one holder does not stand in the way.
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                scene.MakeChatAdministrator( admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Pastor", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bo );
                SetRoleMaxCount( leader, 1 );

                var result = scene.Remove( admin, room, scene.Alias( ada ), scene.Alias( bo ) );

                Assert.AreEqual( "ok", result.Code, result.Message );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada );
                Assert.AreEqual( leader, scene.Memberships( room, bo ).Single().GroupRoleId );
            }
        }

        #endregion Removing a leader

        #region The screen's rights

        [TestMethod]
        public void TheMemberRightsFollowTheDoorsRule()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee", isOpenDmAllowed: true );
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var admin = scene.AddChatPerson( "Admin" );
                scene.MakeChatAdministrator( admin );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( room, ada );
                var pair = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( lee ) ).ChannelGuid.Value;

                Assert.IsTrue( scene.Rights( lee, room ).CanManageMembers, "Manage Members on the channel" );
                Assert.IsFalse( scene.Rights( ada, room ).CanManageMembers, "a member without the right" );
                Assert.IsTrue( scene.Rights( admin, room ).CanManageMembers, "a Chat Administrator manages every shared channel" );
                Assert.IsTrue( scene.Rights( bo, group ).CanManageMembers, "a member of a group conversation" );
                Assert.IsFalse( scene.Rights( ada, pair ).CanManageMembers, "a conversation of two stays as it is" );
                Assert.IsFalse( scene.Rights( admin, group ).CanManageMembers, "a Chat Administrator is not in the conversation" );
                Assert.IsFalse( scene.Rights( lee, Guid.NewGuid() ).CanManageMembers, "nothing at all" );
            }
        }

        [TestMethod]
        public void WithoutDirectMessageAccessAMemberCannotChangeWhoIsInAGroupConversation()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var eve = scene.AddChatPerson( "Eve", isOpenDmAllowed: true );
                scene.AdmitToDirectMessages( bo );
                var group = scene.Start( bo, scene.Alias( ada ), scene.Alias( cy ) ).ChannelGuid.Value;

                // Removing would let her turn a group into a one-to-one she could not start.
                var added = scene.Add( ada, group, scene.Alias( dee ) );
                Assert.AreEqual( "door.not_allowed", added.Code );
                Assert.AreEqual( "You can't change who is in conversations.", added.Message );
                Assert.AreEqual( "door.not_allowed", scene.Remove( ada, group, scene.Alias( cy ) ).Code );
                Assert.IsFalse( scene.Rights( ada, group ).CanManageMembers, "the screen offers neither" );
                CollectionAssert.AreEquivalent( new[] { ada, bo, cy }, scene.ActiveMembers( group ) );

                // She still renames and leaves, and Bo, who has access, still adds.
                Assert.IsTrue( scene.Rights( ada, group ).CanRename );
                Assert.IsTrue( scene.Rights( bo, group ).CanManageMembers );
                Assert.AreEqual( "ok", scene.Add( bo, group, scene.Alias( dee ) ).Code );

                // A channel's managing is Rock's right, not direct messaging's.
                var lee = scene.AddChatPerson( "Lee" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                Assert.AreEqual( "ok", scene.Add( lee, room, scene.Alias( eve ) ).Code, "a manager without access still adds to a channel" );

                Assert.AreEqual( "ok", scene.Leave( ada, group ).Code );
            }
        }

        [TestMethod]
        public void TheRenameRightFollowsTheRenameDoorsRule()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee" );
                var lee = scene.AddChatPerson( "Lee" );
                var admin = scene.AddChatPerson( "Admin" );
                scene.MakeChatAdministrator( admin );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                var pair = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;

                Assert.IsTrue( scene.Rights( cy, group ).CanRename, "a member of a group conversation of three" );
                Assert.IsFalse( scene.Rights( ada, pair ).CanRename, "a conversation of two is titled by the other person" );
                Assert.IsFalse( scene.Rights( lee, room ).CanRename, "a channel's name is staff's, in Rock" );
                Assert.IsFalse( scene.Rights( admin, room ).CanRename, "not even a Chat Administrator's" );
                Assert.IsFalse( scene.Rights( dee, group ).CanRename, "someone not in the conversation" );
                Assert.IsFalse( scene.Rights( ada, Guid.NewGuid() ).CanRename, "nothing at all" );

                // The answer is the door's own: where it says yes the door renames, and where it says
                // no the door refuses.
                Assert.AreEqual( "ok", scene.Rename( cy, group, "Trip" ).Code );
                Assert.AreNotEqual( "ok", scene.Rename( ada, pair, "Us" ).Code );
                Assert.AreNotEqual( "ok", scene.Rename( dee, group, "Mine" ).Code );
            }
        }

        [TestMethod]
        public void PrivateGroupNamesItsLastLeaderOnlyAfterTheAdministratorJoins()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                scene.MakeChatAdministrator( admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Private group", group =>
                {
                    group.IsChatChannelPublicOverride = false;
                    group.IsChatChannelAlwaysShownOverride = false;
                } );
                scene.Fixture.AddMember( room, ada, member => member.GroupRoleId = leader );

                Assert.IsNull( scene.Rights( admin, room ).LastLeaderPersonAliasGuid );

                scene.Fixture.AddMember( room, admin );
                Assert.AreEqual( scene.Alias( ada ), scene.Rights( admin, room ).LastLeaderPersonAliasGuid );
            }
        }

        [TestMethod]
        public void TheLastLeaderIsNamedToAChatAdministratorOnly()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                var lee = scene.AddChatPerson( "Lee" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var bea = scene.AddChatPerson( "Bea" );
                var di = scene.AddChatPerson( "Di" );
                scene.MakeChatAdministrator( admin );
                var manager = scene.AddManagerRole();
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );

                var sole = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Sole" );
                scene.Fixture.AddMember( sole, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( sole, di );
                scene.Fixture.AddMember( sole, lee, m => m.GroupRoleId = manager );

                var shared = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Shared" );
                scene.Fixture.AddMember( shared, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( shared, bo, m => m.GroupRoleId = leader );

                var oneListed = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "One listed" );
                scene.Fixture.AddMember( oneListed, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( oneListed, bea, m => m.GroupRoleId = leader );
                scene.AddToBanList( bea );

                var unled = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Unled" );
                scene.Fixture.AddMember( unled, di );

                Assert.AreEqual( scene.Alias( ada ), scene.Rights( admin, sole ).LastLeaderPersonAliasGuid, "the sole leader, who needs a successor to be removed" );
                Assert.IsNull( scene.Rights( admin, shared ).LastLeaderPersonAliasGuid, "a second listed leader keeps the room led" );
                Assert.AreEqual( scene.Alias( ada ), scene.Rights( admin, oneListed ).LastLeaderPersonAliasGuid, "a leader on the Chat Ban List leads nobody in chat" );
                Assert.IsNull( scene.Rights( admin, unled ).LastLeaderPersonAliasGuid, "nobody leads" );
                Assert.IsNull( scene.Rights( lee, sole ).LastLeaderPersonAliasGuid, "a manager who is not a Chat Administrator removes no leader, so is not told" );
                Assert.IsNull( scene.Rights( di, sole ).LastLeaderPersonAliasGuid, "a member" );

                // The answer is the remove door's own: the leader it names needs a successor there.
                Assert.AreEqual( "door.bad_request", scene.Remove( admin, sole, scene.Alias( ada ) ).Code );
                Assert.AreEqual( "door.bad_request", scene.Remove( admin, oneListed, scene.Alias( ada ) ).Code );
            }
        }

        [TestMethod]
        public void AConversationHasNoLastLeader()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                scene.MakeChatAdministrator( ada );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;

                Assert.IsNull( scene.Rights( ada, group ).LastLeaderPersonAliasGuid, "only a shared channel has leaders" );
            }
        }

        [TestMethod]
        public void TheSessionSaysWhoIsAChatAdministrator()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                scene.MakeChatAdministrator( admin );

                Assert.IsTrue( scene.OpenSession( admin ).IsChatAdministrator );
                Assert.IsFalse( scene.OpenSession( ada ).IsChatAdministrator );
            }
        }

        #endregion The screen's rights

        #region Rename

        [TestMethod]
        public void AnyMemberRenamesAGroupConversationPushesItAndPostsALine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                scene.WaitForPushes();

                Assert.AreEqual( "ok", scene.Rename( cy, group, "  Trip planning  " ).Code );
                Assert.AreEqual( "Trip planning", scene.Group( group ).Name, "trimmed" );
                Assert.IsTrue( scene.WaitForPushes().SelectMany( p => p.Channels ).Any( r => ( Guid ) r[0] == group && ( string ) r[1] == "Trip planning" ) );
                Assert.AreEqual( scene.Name( cy ) + " named the conversation Trip planning.", scene.Platform.Lines.Single( l => l.ChannelGuid == group ).Body );
            }
        }

        /// <summary>
        /// A member's name for a conversation is their text: saved and announced as typed, with
        /// any Lava in it left as characters. Run, its first tag would read "LAVA RAN" and the
        /// execute block would print "ran". The whole template members paste elsewhere is longer
        /// than a name may be, so this is its output tag, a command and a raw block.
        /// </summary>
        [TestMethod]
        public void ANameHoldingLavaIsSavedAndAnnouncedAsTyped()
        {
            const string pasted = "{{ 'Lava ran' | Upcase }} {% execute %}return \"ran\";{% endexecute %} {% raw %}x{% endraw %}";

            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                scene.WaitForPushes();

                Assert.AreEqual( "ok", scene.Rename( cy, group, pasted ).Code );
                Assert.AreEqual( pasted, scene.Group( group ).Name );
                Assert.AreEqual( scene.Name( cy ) + " named the conversation " + pasted + ".", scene.Platform.Lines.Single( l => l.ChannelGuid == group ).Body );
            }
        }

        [TestMethod]
        public void ABlankNameGivesTheConversationBackItsMembersNames()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                scene.Rename( ada, group, "Trip planning" );

                Assert.AreEqual( "ok", scene.Rename( ada, group, "   " ).Code );
                Assert.AreEqual( "Chat Direct Message", scene.Group( group ).Name, "Rock's placeholder, which chat shows as the members' names" );
            }
        }

        /// <summary>
        /// Chat reads this name as none, so a conversation given it would show its members' names
        /// again at the next reload.
        /// </summary>
        [TestMethod]
        public void TheNameRockGivesAConversationWithoutOneIsRefused()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                Assert.AreEqual( "ok", scene.Rename( ada, group, "Trip planning" ).Code );
                var posts = scene.Platform.Posts;

                var refused = scene.Rename( ada, group, " Chat Direct Message " );

                Assert.AreEqual( "door.bad_request", refused.Code );
                Assert.AreEqual( "\"Chat Direct Message\" is the name of a conversation without one. Choose another name.", refused.Message );
                Assert.AreEqual( "Trip planning", scene.Group( group ).Name );
                Assert.AreEqual( posts, scene.Platform.Posts, "nothing is announced" );
            }
        }

        [TestMethod]
        public void ARenameIsRefusedForATooLongNameAConversationOfTwoAChannelAndANonMember()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee" );
                var pair = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                var lee = scene.AddChatPerson( "Lee" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );

                Assert.AreEqual( "door.bad_request", scene.Rename( ada, group, new string( 'x', 101 ) ).Code );
                Assert.AreEqual( "door.not_allowed", scene.Rename( ada, pair, "Us" ).Code, "a conversation of two is titled by the other person" );
                Assert.AreEqual( "door.not_allowed", scene.Rename( lee, room, "Renamed" ).Code, "a channel's name is staff's, in Rock" );
                Assert.AreEqual( "door.not_found", scene.Rename( dee, group, "Mine" ).Code, "a conversation Dee is not in is one she may not know of" );
                Assert.AreEqual( "Team", scene.Group( room ).Name );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        #endregion Rename

        #region The kind of each line

        [TestMethod]
        public void EachDoorsLineSaysWhatKindOfLineItIs()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var eve = scene.AddChatPerson( "Eve", isOpenDmAllowed: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ), scene.Alias( dee ) ).ChannelGuid.Value;

                Assert.AreEqual( "ok", scene.Join( ada, room ).Code );
                Assert.AreEqual( "ok", scene.Add( ada, group, scene.Alias( eve ) ).Code );
                Assert.AreEqual( "ok", scene.Leave( dee, group ).Code );
                Assert.AreEqual( "ok", scene.Remove( ada, group, scene.Alias( eve ) ).Code );
                Assert.AreEqual( "ok", scene.Rename( bo, group, "Trip" ).Code );
                Assert.AreEqual( "ok", scene.Rename( bo, group, " " ).Code );

                var lines = scene.Platform.Lines;
                Assert.AreEqual( "joined", lines.Single( l => l.ChannelGuid == room ).SystemKind );

                var groupLines = lines.Where( l => l.ChannelGuid == group ).ToList();
                CollectionAssert.AreEqual(
                    new[]
                    {
                        $"{scene.Name( ada )} added {scene.Name( eve )}.",
                        $"{scene.Name( dee )} left the conversation.",
                        $"{scene.Name( ada )} removed {scene.Name( eve )}.",
                        $"{scene.Name( bo )} named the conversation Trip.",
                        $"{scene.Name( bo )} removed the conversation's name."
                    },
                    groupLines.Select( l => l.Body ).ToArray() );

                // Clearing the name reads "removed", but it is a rename, not someone taken out.
                CollectionAssert.AreEqual( new[] { "added", "left", "removed", "renamed", "renamed" }, groupLines.Select( l => l.SystemKind ).ToArray() );
                Assert.IsTrue( lines.All( l => l.SenderAliasGuid == null ), "a line with a kind is under nobody" );
            }
        }

        #endregion The kind of each line

        #region Every door

        [TestMethod]
        public void EveryDoorFindsNothingInAGroupThatIsNotAChatChannelOrAGuidThatIsAPerson()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var notChat = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Not chat", g => g.IsChatEnabledOverride = false );
                scene.Fixture.AddMember( notChat, ada );
                scene.Fixture.AddMember( notChat, bo );

                foreach ( var target in new[] { notChat, scene.Alias( ada ) } )
                {
                    Assert.AreEqual( "door.not_found", scene.Leave( ada, target ).Code );
                    Assert.AreEqual( "door.not_found", scene.Add( ada, target, scene.Alias( bo ) ).Code );
                    Assert.AreEqual( "door.not_found", scene.Remove( ada, target, scene.Alias( bo ) ).Code );
                    Assert.AreEqual( "door.not_found", scene.Rename( ada, target, "Name" ).Code );
                }

                Assert.AreEqual( 2, scene.ActiveMemberCount( notChat ), "nothing was written" );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void EveryDoorAnswersARoomTheCallerCannotSeeAsOneThatDoesNotExist()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );

                // The Guid of a conversation made before each had its own can be worked out from its
                // people, so no answer may say that Bo and Cy have one.
                var pair = scene.Start( bo, scene.Alias( cy ) ).ChannelGuid.Value;
                var group = scene.Start( bo, scene.Alias( cy ), scene.Alias( dee ) ).ChannelGuid.Value;
                var hidden = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = false;
                } );
                scene.Fixture.AddMember( hidden, bo );
                scene.WaitForPushes();

                string Answer( Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatMembershipResultBag result ) => result.Code + " | " + result.Message;
                string[] EveryDoor( Guid room ) => new[]
                {
                    Answer( scene.Join( ada, room ) ),
                    Answer( scene.Leave( ada, room ) ),
                    Answer( scene.Add( ada, room, scene.Alias( dee ) ) ),
                    Answer( scene.Remove( ada, room, scene.Alias( bo ) ) ),
                    Answer( scene.Rename( ada, room, "Mine" ) )
                };

                var nothing = EveryDoor( Guid.NewGuid() );
                Assert.IsTrue( nothing.All( a => a.StartsWith( "door.not_found | " ) ), "a Guid that names nothing finds nothing" );

                foreach ( var room in new[] { pair, group, hidden } )
                {
                    CollectionAssert.AreEqual( nothing, EveryDoor( room ), "every door answers as it does for nothing, room " + room );

                    var rights = scene.Rights( ada, room );
                    Assert.IsFalse( rights.CanManageMembers || rights.CanRename, "and offers nothing, room " + room );
                    Assert.IsNull( rights.LastLeaderPersonAliasGuid );
                }

                Assert.AreEqual( 2, scene.ActiveMemberCount( pair ), "nothing was written" );
                Assert.AreEqual( 3, scene.ActiveMemberCount( group ) );
                Assert.AreEqual( 1, scene.ActiveMemberCount( hidden ) );
                Assert.AreEqual( "Chat Direct Message", scene.Group( group ).Name );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void AConversationTheCallerIsNotInIsRefusedBeforeTheProjectionIsRead()
        {
            // Refused from Rock's own rows, as a Guid naming nothing is, so the answer takes no
            // longer for a conversation that exists.
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var group = scene.Start( bo, scene.Alias( cy ), scene.Alias( dee ) ).ChannelGuid.Value;
                var hidden = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = false;
                } );
                scene.WaitForPushes();

                var before = ProjectionReads();
                scene.Join( ada, group );
                scene.Leave( ada, group );
                scene.Add( ada, group, scene.Alias( dee ) );
                scene.Remove( ada, group, scene.Alias( cy ) );
                scene.Rename( ada, group, "Mine" );
                scene.Rights( ada, group );
                Assert.AreEqual( before, ProjectionReads(), "no door read the projection for a conversation Ada is not in" );

                // The count is live: a private shared room still pays the projection call, which
                // decides whether she may manage it.
                scene.Rights( ada, hidden );
                Assert.IsTrue( ProjectionReads() > before, "a projection read is counted" );
            }
        }

        [TestMethod]
        public void APersonADoorCannotFindIsNamedSoItIsNeverReadAsTheRoom()
        {
            // The answer names the person the caller sent, so it tells nothing new, and a client
            // tells it apart from a room that cannot be found by the person it names.
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                var nobody = Guid.NewGuid();
                var nobodyElse = Guid.NewGuid();

                var added = scene.Add( ada, group, scene.Alias( bo ), nobody );
                Assert.AreEqual( "door.not_found", added.Code );
                Assert.AreEqual( "One of the people chosen could not be found.", added.Message );
                Assert.AreEqual( nobody, added.PersonAliasGuid );

                var removed = scene.Remove( ada, group, nobody );
                Assert.AreEqual( "That person could not be found.", removed.Message );
                Assert.AreEqual( nobody, removed.PersonAliasGuid );

                var replaced = scene.Remove( ada, group, scene.Alias( cy ), nobodyElse );
                Assert.AreEqual( "The person chosen to lead next could not be found.", replaced.Message );
                Assert.AreEqual( nobodyElse, replaced.PersonAliasGuid );

                // A room that cannot be found names nobody.
                Assert.IsNull( scene.Remove( ada, Guid.NewGuid(), scene.Alias( bo ) ).PersonAliasGuid );
                Assert.AreEqual( 3, scene.ActiveMemberCount( group ) );
            }
        }

        [TestMethod]
        public void ARoomTheCallerIsBannedFromOrManagesIsOneTheyKnowOf()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var admin = scene.AddChatPerson( "Admin" );
                var dee = scene.AddChatPerson( "Dee" );
                scene.MakeChatAdministrator( admin );
                var hidden = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = false;
                } );
                scene.Fixture.AddMember( hidden, ada, m => { m.IsChatBanned = true; m.IsArchived = true; } );

                Assert.AreEqual( "door.not_allowed", scene.Join( ada, hidden ).Code, "her ban, even on an archived row, is hers to know" );

                Assert.IsTrue( scene.Rights( admin, hidden ).CanManageMembers, "a Chat Administrator manages a private room they are not in" );
                Assert.AreEqual( "ok", scene.Add( admin, hidden, scene.Alias( dee ) ).Code );
                CollectionAssert.Contains( scene.ActiveMembers( hidden ), dee );
            }
        }

        /// <summary>
        /// How many times this database has run the projection procedure, as SQL Server counts a
        /// cached procedure's executions.
        /// </summary>
        private static long ProjectionReads()
        {
            using ( var rockContext = new RockContext() )
            {
                return rockContext.Database.SqlQuery<long>(
                    "SELECT ISNULL( SUM( [execution_count] ), 0 ) FROM sys.dm_exec_procedure_stats WHERE [database_id] = DB_ID() AND [object_id] = OBJECT_ID( 'dbo.spChat_SyncProjection' )" )
                    .Single();
            }
        }

        [TestMethod]
        public void AnInactiveGroupIsNotAChannelAnyDoorChanges()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var bo = scene.AddChatPerson( "Bo" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Ended team", g => g.IsActive = false );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );

                Assert.AreEqual( "door.not_found", scene.Add( lee, room, scene.Alias( bo ) ).Code );
                Assert.AreEqual( "door.not_found", scene.Join( bo, room ).Code );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), bo );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void EveryDoorRefusesACallerTheSessionGatesKeepOut()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var gil = scene.AddChatPerson( "Gil", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var group = scene.Start( gil, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                scene.AddToBanList( gil );

                Assert.AreEqual( "banned", scene.Leave( gil, group ).Code );
                Assert.AreEqual( "banned", scene.Add( gil, group, scene.Alias( dee ) ).Code );
                Assert.AreEqual( "banned", scene.Remove( gil, group, scene.Alias( cy ) ).Code );
                Assert.AreEqual( "banned", scene.Rename( gil, group, "Mine" ).Code );
                Assert.AreEqual( 3, scene.ActiveMemberCount( group ) );
                Assert.AreEqual( "Chat Direct Message", scene.Group( group ).Name );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void EveryDoorAnswersPendingWhenItsPushMissesTheBudgetAndTheChangeStands()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var eve = scene.AddChatPerson( "Eve", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ), scene.Alias( dee ) ).ChannelGuid.Value;
                scene.WaitForPushes();
                scene.Platform.PushDelay = TimeSpan.FromSeconds( 4 );

                var added = scene.Add( ada, group, scene.Alias( eve ) );
                Assert.AreEqual( "ok", added.Code );
                Assert.IsTrue( added.IsPending, "an add" );

                var renamed = scene.Rename( ada, group, "Trip" );
                Assert.AreEqual( "ok", renamed.Code );
                Assert.IsTrue( renamed.IsPending, "a rename" );

                var removed = scene.Remove( ada, group, scene.Alias( eve ) );
                Assert.AreEqual( "ok", removed.Code );
                Assert.IsTrue( removed.IsPending, "a remove" );

                var left = scene.Leave( dee, group );
                Assert.AreEqual( "ok", left.Code );
                Assert.IsTrue( left.IsPending, "a leave" );

                CollectionAssert.AreEquivalent( new[] { ada, bo, cy }, scene.ActiveMembers( group ) );
                Assert.AreEqual( "Trip", scene.Group( group ).Name );
            }
        }

        #region Added to a conversation outside chat

        /// <summary>
        /// Somebody put into a conversation on Rock's own screens, by a workflow or through the API
        /// reads all of it, so the people in it are told, as they are where chat itself adds one.
        /// </summary>
        [TestMethod]
        [DataRow( "a new row", true )]
        [DataRow( "a new row", false )]
        [DataRow( "a row made active again", false )]
        [DataRow( "an archived row restored", false )]
        [DataRow( "a row moved from another group", false )]
        [DataRow( "a room ban lifted", false )]
        public void SomebodyAddedToAConversationOutsideChatIsAnnouncedOnce( string how, bool isRequest )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var (ada, cy, group) = ConversationOfThree( scene );
                var dee = scene.AddChatPerson( "Dee" );
                var other = scene.AddPrivateRoom( "Greeters" );
                if ( how != "a new row" )
                {
                    scene.Fixture.AddMember( how == "a row moved from another group" ? other : group, dee, m =>
                    {
                        m.GroupMemberStatus = how == "a row made active again" ? GroupMemberStatus.Inactive : GroupMemberStatus.Active;
                        m.IsArchived = how == "an archived row restored";
                        m.IsChatBanned = how == "a room ban lifted";
                    } );
                }

                scene.WaitForPushes();
                Assert.AreEqual( 0, scene.Platform.Lines.Count, "the scene: nobody has come in yet" );

                using ( isRequest ? ChatSyncProjectionFixture.InsideRequest() : null )
                using ( var rockContext = new RockContext() )
                {
                    if ( how == "a new row" )
                    {
                        scene.Fixture.AddMember( group, dee );
                    }
                    else
                    {
                        var member = new GroupMemberService( rockContext ).AsNoFilter().Single( m => m.PersonId == dee && ( m.Group.Guid == group || m.Group.Guid == other ) );
                        var conversation = new GroupService( rockContext ).Get( group );
                        member.GroupMemberStatus = GroupMemberStatus.Active;
                        member.IsArchived = false;
                        member.IsChatBanned = false;
                        member.GroupId = conversation.Id;
                        member.GroupTypeId = conversation.GroupTypeId;
                        member.GroupRoleId = GroupTypeCache.Get( conversation.GroupTypeId ).DefaultGroupRoleId.Value;
                        rockContext.SaveChanges();
                    }
                }

                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.Lines.Any(), ChatDoorScene.PushWait ), "nobody in the conversation was told" );
                var line = scene.Platform.Lines.First();
                Assert.AreEqual( scene.Name( dee ) + " was added.", line.Body );
                Assert.AreEqual( "added", line.SystemKind );
                Assert.AreEqual( group, line.ChannelGuid );
                Assert.IsNull( line.SenderAliasGuid );
                CollectionAssert.Contains( scene.Platform.HeldIn( group ), scene.Alias( dee ), "chat has let them in by then" );

                // Another change of the same membership, and one of somebody else's, say nothing more.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    new GroupMemberService( rockContext ).Queryable().Where( m => m.Group.Guid == group ).ToList().ForEach( m => m.Note = "Seen" );
                    rockContext.SaveChanges();
                }

                scene.WaitForPushes();
                Assert.AreEqual( 1, scene.Platform.Lines.Count, "once" );
            }
        }

        /// <summary>
        /// A room ban with an end lets its person in by the clock, where no save says so. So whoever
        /// comes into a conversation under one is announced then, and whoever a ban is lifted from after
        /// its end had been in all along. A ban without an end lets nobody in until it is changed.
        /// </summary>
        [TestMethod]
        [DataRow( "added under a ban that ends", true )]
        [DataRow( "added under a ban without an end", false )]
        [DataRow( "a ban without an end given one", true )]
        [DataRow( "a ban that has ended lifted", false )]
        [DataRow( "a ban that is yet to end lifted", false )]
        public void ABanThatEndsIsNoReasonToSayNothing( string how, bool isAnnounced )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var (ada, cy, group) = ConversationOfThree( scene );
                var person = how.StartsWith( "added" ) ? scene.AddChatPerson( "Dee" ) : cy;
                var ends = RockDateTime.Now.AddHours( 1 );

                void Change( Action<GroupMember> change )
                {
                    using ( var rockContext = new RockContext() )
                    {
                        change( new GroupMemberService( rockContext ).Queryable().Single( m => m.Group.Guid == group && m.PersonId == person ) );
                        rockContext.SaveChanges();
                    }

                    scene.WaitForPushes();
                }

                if ( !how.StartsWith( "added" ) )
                {
                    Change( m =>
                    {
                        m.IsChatBanned = true;
                        m.ChatBannedUntil = how == "a ban that has ended lifted" ? RockDateTime.Now.AddMinutes( -1 ) : how == "a ban that is yet to end lifted" ? ends : ( DateTime? ) null;
                    } );
                    Assert.AreEqual( 0, scene.Platform.Lines.Count, "the scene: a ban announces nobody" );
                }

                switch ( how )
                {
                    case "added under a ban that ends":
                    case "added under a ban without an end":
                        scene.Fixture.AddMember( group, person, m =>
                        {
                            m.IsChatBanned = true;
                            m.ChatBannedUntil = how == "added under a ban that ends" ? ends : ( DateTime? ) null;
                        } );
                        break;

                    case "a ban without an end given one":
                        Change( m => m.ChatBannedUntil = ends );
                        break;

                    default:
                        Change( m =>
                        {
                            m.IsChatBanned = false;
                            m.ChatBannedUntil = null;
                        } );
                        break;
                }

                scene.WaitForPushes();
                SpinWait.SpinUntil( () => scene.Platform.Lines.Any(), isAnnounced ? ChatDoorScene.PushWait : TimeSpan.FromSeconds( 1 ) );
                CollectionAssert.AreEqual( isAnnounced ? new[] { scene.Name( person ) + " was added." } : new string[0], scene.Platform.Lines.Select( l => l.Body ).ToArray() );
            }
        }

        /// <summary>
        /// Chat's own additions name who added whom, and that line stays the only one.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void ChatsOwnAdditionIsNotAnnouncedTwice( bool isReturning )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var (ada, cy, group) = ConversationOfThree( scene );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                if ( isReturning )
                {
                    scene.Fixture.AddMember( group, dee, m => m.IsArchived = true );
                }

                scene.WaitForPushes();
                Assert.AreEqual( "ok", scene.Add( ada, group, scene.Alias( dee ) ).Code );
                scene.WaitForPushes();

                Assert.AreEqual( scene.Name( ada ) + " added " + scene.Name( dee ) + ".", scene.Platform.Lines.Single().Body );
            }
        }

        /// <summary>
        /// Who is in a conversation from its start needs no line, and a channel is not a private
        /// conversation: its list of members is where a church keeps who is in it.
        /// </summary>
        [TestMethod]
        public void ANewConversationAndAChannelAnnounceNobody()
        {
            using ( var scene = new ChatDoorScene() )
            {
                ConversationOfThree( scene );
                var room = scene.AddPrivateRoom( "Greeters" );
                using ( ChatSyncProjectionFixture.InsideRequest() )
                {
                    scene.Fixture.AddMember( room, scene.AddChatPerson( "Dee" ) );
                }

                scene.WaitForPushes();
                Thread.Sleep( 500 );
                Assert.AreEqual( 0, scene.Platform.Lines.Count );
            }
        }

        /// <summary>
        /// Nobody reads along unseen because the platform was out of reach for a while: the line is
        /// kept with the change until chat has let them in, and asked for again until it is posted.
        /// </summary>
        [TestMethod]
        [DataRow( "the change" )]
        [DataRow( "the line" )]
        [DataRow( "the answer to the line" )]
        public void ThePeopleInAConversationAreToldOnceThePlatformIsBack( string lost )
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var (ada, cy, group) = ConversationOfThree( scene );
                var dee = scene.AddChatPerson( "Dee" );
                scene.WaitForPushes();

                scene.Platform.IsPushFailing = lost == "the change";
                scene.Platform.IsPostFailing = lost == "the line";
                scene.Platform.IsPostAnswerLost = lost == "the answer to the line";
                scene.Fixture.AddMember( group, dee );
                Thread.Sleep( 1500 );
                Assert.AreEqual( lost == "the answer to the line" ? 1 : 0, scene.Platform.Lines.Count );

                scene.Platform.IsPushFailing = false;
                scene.Platform.IsPostFailing = false;
                scene.Platform.IsPostAnswerLost = false;
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.Lines.Any(), ChatDoorScene.PushWait ), "it comes once the platform is back" );
                Thread.Sleep( 1500 );
                Assert.AreEqual( scene.Name( dee ) + " was added.", scene.Platform.Lines.Single().Body, "once" );
            }
        }

        /// <summary>
        /// Everybody in a conversation of three, with the pushes that made it landed.
        /// </summary>
        private static (int Ada, int Cy, Guid Group) ConversationOfThree( ChatDoorScene scene )
        {
            var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
            var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
            var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
            var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
            scene.WaitForPushes();

            return (ada, cy, group);
        }

        #endregion Added to a conversation outside chat

        /// <summary>
        /// The others write as if somebody has gone once the room says so, so the line waits until
        /// chat has taken them out.
        /// </summary>
        [TestMethod]
        [DataRow( "leaves" )]
        [DataRow( "is removed" )]
        public void TheLineThatSomebodyHasGoneWaitsUntilChatHasTakenItAndIsPostedOnce( string how )
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ), scene.Alias( dee ) ).ChannelGuid.Value;
                scene.WaitForPushes();
                var line = how == "leaves" ? scene.Name( cy ) + " left the conversation." : scene.Name( ada ) + " removed " + scene.Name( cy ) + ".";

                scene.Platform.IsPushFailing = true;
                var gone = how == "leaves" ? scene.Leave( cy, group ) : scene.Remove( ada, group, scene.Alias( cy ) );
                Assert.AreEqual( "ok", gone.Code, gone.Message );
                Assert.IsTrue( gone.IsPending, "the person is told what they were told before" );
                Thread.Sleep( 1000 );
                CollectionAssert.Contains( scene.Platform.HeldIn( group ), scene.Alias( cy ), "chat still lets them read" );
                Assert.AreEqual( 0, scene.Platform.Lines.Count, "so the room does not say that they have gone" );

                scene.Platform.IsPushFailing = false;
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.Lines.Any(), ChatDoorScene.PushWait ), "it does once chat has taken it" );
                CollectionAssert.DoesNotContain( scene.Platform.HeldIn( group ), scene.Alias( cy ) );

                // Another change of the room and another resend say nothing more of it.
                scene.Platform.IsPushFailing = true;
                Assert.AreEqual( "ok", scene.Rename( ada, group, "Trip" ).Code );
                scene.Platform.IsPushFailing = false;
                Thread.Sleep( 2000 );
                Assert.AreEqual( line, scene.Platform.Lines.Single( l => l.SystemKind != "renamed" ).Body, "once" );
                Assert.AreEqual( how == "leaves" ? "left" : "removed", scene.Platform.Lines.First().SystemKind );
            }
        }

        [TestMethod]
        [DataRow( "is refused" )]
        [DataRow( "is slow" )]
        public void NoLineSaysThatSomebodyHasGoneWhoWasBackBeforeChatTookIt( string push )
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ), scene.Alias( dee ) ).ChannelGuid.Value;
                scene.WaitForPushes();

                scene.Platform.IsPushFailing = push == "is refused";
                scene.Platform.PushDelay = push == "is slow" ? TimeSpan.FromSeconds( 6 ) : TimeSpan.Zero;
                Assert.AreEqual( "ok", scene.Leave( cy, group ).Code );
                scene.Platform.PushDelay = TimeSpan.Zero;
                Assert.AreEqual( "ok", scene.Add( ada, group, scene.Alias( cy ) ).Code );

                scene.Platform.IsPushFailing = false;
                scene.WaitForPushes();
                Thread.Sleep( 3000 );
                Assert.IsFalse( scene.Platform.Lines.Any( l => l.SystemKind == "left" ), "the room never says that somebody who is in it has gone" );
            }
        }

        [TestMethod]
        public void NoLineSaysThatSomebodyHasGoneWhoWasBackWhenTheSlowAnswerCame()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var group = ConversationOfFour( scene, out var ada, out var cy );

                scene.Platform.PushDelay = TimeSpan.FromSeconds( 1.8 );
                var before = scene.Platform.Pushes.Count;
                var leaving = Task.Run( () => scene.Leave( cy, group ) );
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.Pushes.Count > before, ChatDoorScene.PushWait ), "the removal is on its way" );
                scene.Platform.PushDelay = TimeSpan.Zero;
                Assert.AreEqual( "ok", scene.Add( ada, group, scene.Alias( cy ) ).Code );

                var left = leaving.GetAwaiter().GetResult();
                Assert.AreEqual( "ok", left.Code );
                Assert.IsFalse( left.IsPending, "the answer came while the door waited" );
                AssertNobodyIsSaidToHaveLeft( scene );
            }
        }

        [TestMethod]
        public void NoLineSaysThatSomebodyHasGoneByAPushThatStatedThemInTheRoom()
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var group = ConversationOfFour( scene, out var ada, out var cy );

                scene.Platform.IsPushFailing = true;
                Assert.AreEqual( "ok", scene.Leave( cy, group ).Code );
                Assert.AreEqual( "ok", scene.Add( ada, group, scene.Alias( cy ) ).Code );

                // They leave again while the resend that has them in the room is on its way, and the
                // push of that is held.
                var before = scene.Platform.Pushes.Count;
                scene.Platform.PushDelay = TimeSpan.FromSeconds( 1.5 );
                scene.Platform.IsPushFailing = false;
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.Pushes.Skip( before ).Any( p => p.Members.Any( m => ( Guid ) m[1] == scene.Alias( cy ) ) ), ChatDoorScene.PushWait ), "the resend is on its way" );
                scene.Platform.PushDelay = TimeSpan.FromMinutes( 1 );
                Assert.IsTrue( scene.Leave( cy, group ).IsPending );

                Thread.Sleep( 1500 );
                CollectionAssert.Contains( scene.Platform.HeldIn( group ), scene.Alias( cy ), "chat lets them read" );
                AssertNobodyIsSaidToHaveLeft( scene );
            }
        }

        [TestMethod]
        public void NoLineSaysThatSomebodyHasGoneWhoseOtherRecordIsInTheRoom()
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var group = ConversationOfFour( scene, out var ada, out var cy );
                var other = scene.AddChatPerson( "Cyrus", isOpenDmAllowed: true );
                Assert.AreEqual( "ok", scene.Add( ada, group, scene.Alias( other ) ).Code );
                scene.WaitForPushes();

                scene.Platform.IsPushFailing = true;
                Assert.AreEqual( "ok", scene.Leave( cy, group ).Code );
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransaction( () =>
                    {
                        rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", cy, other );
                        ChatPlatformSyncHelper.RecordPersonMerge( rockContext, other );
                    } );
                }

                scene.WaitForPushes();
                scene.Platform.IsPushFailing = false;
                Thread.Sleep( 3000 );
                CollectionAssert.Contains( scene.Platform.HeldIn( group ), scene.Alias( other ) );
                AssertNobodyIsSaidToHaveLeft( scene );
            }
        }

        [TestMethod]
        public void NoLineSaysThatSomebodyHasGoneWhereChatPassedTheRemovalOver()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var group = ConversationOfFour( scene, out _, out var cy );

                scene.Platform.IsPushPassedOver = true;
                Assert.AreEqual( "ok", scene.Leave( cy, group ).Code );
                CollectionAssert.Contains( scene.Platform.HeldIn( group ), scene.Alias( cy ), "chat still lets them read" );
                AssertNobodyIsSaidToHaveLeft( scene );
            }
        }

        [TestMethod]
        public void OneLineThatCannotBeCheckedKeepsNoOtherBack()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // Long enough that both are owed before the first resend, which then sends them in one
                // batch, the one that cannot be checked first.
                scene.Override.ResendDelay = TimeSpan.FromSeconds( 4 );
                var bad = ConversationOfFour( scene, out var ada, out var cy );
                var bo = scene.AddChatPerson( "Bob", isOpenDmAllowed: true );
                var eve = scene.AddChatPerson( "Eve", isOpenDmAllowed: true );
                var good = scene.Start( ada, scene.Alias( bo ), scene.Alias( eve ) ).ChannelGuid.Value;
                scene.WaitForPushes();

                scene.Platform.IsPushFailing = true;
                var before = scene.Platform.Pushes.Count;
                Assert.AreEqual( "ok", scene.Leave( cy, bad ).Code );
                Assert.AreEqual( "ok", scene.Leave( eve, good ).Code );
                scene.WaitForPushes();
                Assert.AreEqual( before + 2, scene.Platform.Pushes.Count, "nothing is sent again yet" );

                using ( var failing = new FailingMembershipRead( bad ) )
                {
                    scene.Platform.IsPushFailing = false;
                    Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.Lines.Any( l => l.ChannelGuid == good && l.SystemKind == "left" ), TimeSpan.FromSeconds( 10 ) ), "the other room's line goes out" );
                    Assert.AreEqual( 1, failing.Count, "the check of the first did fail" );
                    Assert.IsFalse( scene.Platform.Lines.Any( l => l.ChannelGuid == bad && l.SystemKind == "left" ), "and the one that could not be checked does not" );
                }
            }
        }

        /// <summary>
        /// Keeps what a door reads on this thread before it writes.
        /// </summary>
        private sealed class Reads : DbCommandInterceptor, IDisposable
        {
            private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;

            private bool _isSaving;

            public Reads()
            {
                DbInterception.Add( this );
            }

            public List<string> Commands { get; } = new List<string>();

            public override void ReaderExecuting( DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext )
            {
                if ( Thread.CurrentThread.ManagedThreadId != _threadId )
                {
                    return;
                }

                _isSaving |= command.CommandText.StartsWith( "INSERT" ) || command.CommandText.StartsWith( "UPDATE" );
                if ( !_isSaving )
                {
                    Commands.Add( command.CommandText );
                }
            }

            public void Dispose()
            {
                DbInterception.Remove( this );
            }
        }

        /// <summary>
        /// Fails each read of one room's memberships, as a database error on one person's check would.
        /// </summary>
        private sealed class FailingMembershipRead : DbCommandInterceptor, IDisposable
        {
            private readonly Guid _groupGuid;

            private int _count;

            /// <summary>
            /// How many reads were failed.
            /// </summary>
            public int Count => Volatile.Read( ref _count );

            public FailingMembershipRead( Guid groupGuid )
            {
                _groupGuid = groupGuid;
                DbInterception.Add( this );
            }

            public override void ReaderExecuting( DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext )
            {
                if ( command.CommandText.Contains( "[GroupMember]" ) && command.Parameters.Cast<DbParameter>().Any( p => p.Value is Guid guid && guid == _groupGuid ) )
                {
                    Interlocked.Increment( ref _count );
                    throw new InvalidOperationException( "The test fails this read." );
                }
            }

            public void Dispose()
            {
                DbInterception.Remove( this );
            }
        }

        /// <summary>
        /// A conversation of four that chat holds.
        /// </summary>
        private static Guid ConversationOfFour( ChatDoorScene scene, out int ada, out int cy )
        {
            ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
            var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
            cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
            var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
            var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ), scene.Alias( dee ) ).ChannelGuid.Value;
            scene.WaitForPushes();

            return group;
        }

        private static void AssertNobodyIsSaidToHaveLeft( ChatDoorScene scene )
        {
            Assert.IsFalse( scene.Platform.Lines.Any( l => l.SystemKind == "left" ), "the room never says that somebody who is in it has gone" );
        }

        [TestMethod]
        public void AnInactiveRowThatStillCarriesABanIsNotRestoredByAJoin()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, ada, m =>
                {
                    m.GroupMemberStatus = GroupMemberStatus.Inactive;
                    m.IsChatBanned = true;
                } );

                Assert.AreEqual( "door.not_allowed", scene.Join( ada, room ).Code, "a ban is not stepped around by coming back" );
                Assert.AreEqual( GroupMemberStatus.Inactive, scene.Memberships( room, ada ).Single().GroupMemberStatus );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void ADeceasedPersonIsRefusedAsSomeoneChatKeepsOutAndStaysRemovable()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var gone = scene.AddChatPerson( "Gone" );
                var late = scene.AddChatPerson( "Late" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( room, late );
                scene.MakeDeceased( gone );
                scene.MakeDeceased( late );

                var added = scene.Add( lee, room, scene.Alias( gone ) );
                Assert.AreEqual( "door.target_not_eligible", added.Code );
                Assert.AreEqual( scene.Alias( gone ), added.PersonAliasGuid );

                Assert.AreEqual( "ok", scene.Remove( lee, room, scene.Alias( late ) ).Code );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), late );
            }
        }

        [TestMethod]
        public void SomeoneWhoseInactiveRowStillCarriesABanIsNotAdded()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var bea = scene.AddChatPerson( "Bea" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );
                scene.Fixture.AddMember( room, bea, m =>
                {
                    m.GroupMemberStatus = GroupMemberStatus.Inactive;
                    m.IsChatBanned = true;
                } );

                var result = scene.Add( lee, room, scene.Alias( bea ) );

                Assert.AreEqual( "door.target_not_eligible", result.Code );
                Assert.AreEqual( scene.Alias( bea ), result.PersonAliasGuid );
                Assert.AreEqual( GroupMemberStatus.Inactive, scene.Memberships( room, bea ).Single().GroupMemberStatus );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void ABanOnASecondRowIsNotDeletedByLeavingOrRemovingAndKeepsTheMemberFromJoiningAgain()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var ada = scene.AddChatPerson( "Ada" );
                var manager = scene.AddManagerRole();
                var other = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Other", isLeader: false );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );

                // one live row, and a second, inactive one in another role still under a ban
                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, ada, m =>
                {
                    m.GroupRoleId = other;
                    m.GroupMemberStatus = GroupMemberStatus.Inactive;
                    m.IsChatBanned = true;
                } );

                // A ban on any of her rows bans her in the room, on the platform as at every door, so
                // joining again is refused rather than answered as done.
                Assert.AreEqual( "door.not_allowed", scene.Join( ada, room ).Code, "a member banned on another row joining again is refused" );
                Assert.AreEqual( "door.not_allowed", scene.Leave( ada, room ).Code, "leaving would delete the banned row" );
                Assert.AreEqual( "door.not_allowed", scene.Remove( lee, room, scene.Alias( ada ) ).Code, "and so would removing" );
                Assert.AreEqual( 2, scene.Memberships( room, ada ).Count );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        #endregion Every door

        #region A ban on the one managing

        [TestMethod]
        public void ALeaderBannedInTheRoomCannotManageItsMembersWhileABannedChatAdministratorStillCan()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var admin = scene.AddChatPerson( "Admin" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var di = scene.AddChatPerson( "Di" );
                scene.MakeChatAdministrator( admin );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );

                // Lee keeps the role that manages members in Rock; only the room's ban is new.
                scene.Fixture.AddMember( room, lee, m => { m.GroupRoleId = manager; m.IsChatBanned = true; } );
                scene.Fixture.AddMember( room, admin, m => m.IsChatBanned = true );
                scene.Fixture.AddMember( room, bo );

                Assert.IsFalse( scene.Rights( lee, room ).CanManageMembers, "a ban in the room takes away managing it" );
                Assert.AreEqual( "door.not_allowed", scene.Add( lee, room, scene.Alias( cy ) ).Code, "so the add door refuses" );
                Assert.AreEqual( "door.not_allowed", scene.Remove( lee, room, scene.Alias( bo ) ).Code, "and so does the remove door" );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), cy );
                CollectionAssert.Contains( scene.ActiveMembers( room ), bo );

                // The administrator's right is the church's, not the room's.
                Assert.IsTrue( scene.Rights( admin, room ).CanManageMembers, "a Chat Administrator manages a room they are banned from" );
                Assert.AreEqual( "ok", scene.Add( admin, room, scene.Alias( di ) ).Code );
                CollectionAssert.Contains( scene.ActiveMembers( room ), di );
            }
        }

        [TestMethod]
        public void ALeadersBanWhoseTimeHasPassedTakesNothingAway()
        {
            // A guard: a ban ends at its time on both sides, and the door reads the same answer.
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var cy = scene.AddChatPerson( "Cy" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, lee, m =>
                {
                    m.GroupRoleId = manager;
                    m.IsChatBanned = true;
                    m.ChatBannedUntil = RockDateTime.Now.AddHours( -1 );
                } );

                Assert.IsTrue( scene.Rights( lee, room ).CanManageMembers, "a ban whose time has passed is no ban" );
                Assert.AreEqual( "ok", scene.Add( lee, room, scene.Alias( cy ) ).Code );
            }
        }

        #endregion A ban on the one managing

        #region A group that grants a security role

        [TestMethod]
        public void ChatNeverChangesWhoHoldsASecurityRoleExceptByRocksOwnManageMembersRight()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var dee = scene.AddChatPerson( "Dee" );
                var lee = scene.AddChatPerson( "Lee" );
                var admin = scene.AddChatPerson( "Admin" );
                scene.MakeChatAdministrator( admin );
                var manager = scene.AddManagerRole();

                // The fixture's type is public, pinned and leavable; the group grants a role.
                var role = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Staff role", g => g.IsSecurityRole = true );
                scene.Fixture.AddMember( role, bo );
                scene.Fixture.AddMember( role, admin );
                scene.Fixture.AddMember( role, lee, m => m.GroupRoleId = manager );

                Assert.AreEqual( "door.not_found", scene.Join( ada, role ).Code, "a role is never public or pinned, so a stranger cannot know of it" );
                Assert.AreEqual( 0, scene.Memberships( role, ada ).Count, "and no row was written" );

                Assert.AreEqual( "door.not_allowed", scene.Leave( bo, role ).Code, "nor is it left from chat" );
                CollectionAssert.Contains( scene.ActiveMembers( role ), bo );

                // A Chat Administrator's right to manage every channel does not reach a role.
                Assert.IsFalse( scene.Rights( admin, role ).CanManageMembers );
                Assert.AreEqual( "door.not_allowed", scene.Add( admin, role, scene.Alias( cy ) ).Code );
                Assert.AreEqual( "door.not_allowed", scene.Remove( admin, role, scene.Alias( bo ) ).Code );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( role ), cy );
                CollectionAssert.Contains( scene.ActiveMembers( role ), bo );

                // Rock's own Manage Members right still does.
                Assert.IsTrue( scene.Rights( lee, role ).CanManageMembers );
                Assert.AreEqual( "ok", scene.Add( lee, role, scene.Alias( dee ) ).Code );
                CollectionAssert.Contains( scene.ActiveMembers( role ), dee );
            }
        }

        #endregion A group that grants a security role

        #region An archived banned row

        [TestMethod]
        public void LeavingAndRemovingGoPastAnArchivedBannedRowAndLeaveItBannedWhileJoiningAndAddingStillRefuseIt()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var lee = scene.AddChatPerson( "Lee" );
                var ada = scene.AddChatPerson( "Ada" );
                var bea = scene.AddChatPerson( "Bea" );
                var cy = scene.AddChatPerson( "Cy" );
                var manager = scene.AddManagerRole();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Fixture.AddMember( room, lee, m => m.GroupRoleId = manager );

                // Ada and Bea each hold a banned row staff archived and a live row staff added after
                // it; Cy holds the archived banned row alone.
                foreach ( var person in new[] { ada, bea, cy } )
                {
                    scene.Fixture.AddMember( room, person, m => { m.IsChatBanned = true; m.IsArchived = true; } );
                }

                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, bea );

                // Leaving and removing take only rows that are not archived, so the ban stays.
                Assert.AreEqual( "ok", scene.Leave( ada, room ).Code, "the archived banned row is not what leaving takes" );
                Assert.AreEqual( "ok", scene.Remove( lee, room, scene.Alias( bea ) ).Code, "nor what removing takes" );

                foreach ( var person in new[] { ada, bea } )
                {
                    var rows = scene.Memberships( room, person );
                    Assert.AreEqual( 1, rows.Count, "only the live row went, person " + person );
                    Assert.IsTrue( rows[0].IsArchived && rows[0].IsChatBanned, "the archived ban is as staff left it, person " + person );
                }

                // Joining or being added would bring the archived row back, ban and all.
                Assert.AreEqual( "door.not_allowed", scene.Join( cy, room ).Code );
                Assert.AreEqual( "door.target_not_eligible", scene.Add( lee, room, scene.Alias( cy ) ).Code );
                Assert.IsTrue( scene.Memberships( room, cy ).Single().IsArchived );
            }
        }

        #endregion An archived banned row

        #region Support

        /// <summary>
        /// Limits how many people may hold a role at once, saved through Rock so its cache knows.
        /// </summary>
        private static void SetRoleMaxCount( int roleId, int maxCount )
        {
            using ( var rockContext = new Rock.Data.RockContext() )
            {
                rockContext.Set<GroupTypeRole>().Find( roleId ).MaxCount = maxCount;
                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Gives a group a capacity Rock refuses to go past, saved through Rock so its cache knows.
        /// </summary>
        private static void SetHardCapacity( ChatDoorScene scene, Guid groupGuid, int capacity )
        {
            using ( var rockContext = new Rock.Data.RockContext() )
            {
                new GroupTypeService( rockContext ).Get( scene.Fixture.SharedGroupTypeId ).GroupCapacityRule = GroupCapacityRule.Hard;
                new GroupService( rockContext ).Get( groupGuid ).GroupCapacity = capacity;
                rockContext.SaveChanges();
            }
        }

        #endregion Support
    }
}
