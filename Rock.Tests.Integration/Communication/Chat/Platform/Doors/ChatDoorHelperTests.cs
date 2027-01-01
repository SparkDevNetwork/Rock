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
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Bus.Locking;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// The door that starts a direct message: who may be put in one, which conversation an existing
    /// set of people reopens, and the one group Rock makes for a new one.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The browser names the people and nothing else. Everything the door decides it reads
    ///         from Rock: the caller's right to start a conversation, each person's Open DM setting,
    ///         the private rooms they share, and any conversation those exact people already have.
    ///         Picking people creates nothing; this door is called by the first message sent.
    ///     </para>
    ///     <para>
    ///         A new group's Guid is its own and says nothing of its people, so a conversation deleted
    ///         in Rock is never met again. Two people starting the same one at once wait on a lock in
    ///         the database, and the second finds the first's. These tests run against a stand-in for
    ///         the chat platform, which answers every push at once unless a test slows it.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class ChatDoorHelperTests : DatabaseTestsBase
    {
        #region Only people cross the door

        [TestMethod]
        public void TheBlockActionTakesOnlyPeopleAndTheIntendedCaller()
        {
            var action = typeof( Rock.Blocks.Communication.Chat.ChatShell ).GetMethod( "StartDirectMessage" );

            Assert.IsNotNull( action, "the Chat block has a StartDirectMessage action" );

            var parameters = action.GetParameters();
            Assert.AreEqual( 2, parameters.Length, "only the people chosen and the intended caller" );
            Assert.AreEqual( "personAliasGuids", parameters[0].Name );
            Assert.AreEqual( typeof( List<Guid> ), parameters[0].ParameterType,
                "a list of the people chosen, and no channel or group of any kind" );
            Assert.AreEqual( "callerPersonAliasGuid", parameters[1].Name );
            Assert.AreEqual( typeof( Guid? ), parameters[1].ParameterType );
        }

        [TestMethod]
        public void AGroupGuidPassedAsAPersonFindsNobodyAndAddsNobodyToThatGroup()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var caller = scene.AddChatPerson( "Caller" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Somebody else's room", g => g.IsChatChannelPublicOverride = false );
                var stranger = scene.AddChatPerson( "Stranger" );
                scene.Fixture.AddMember( room, stranger );

                var result = scene.Start( caller, room );

                Assert.AreEqual( "door.not_found", result.Code );
                Assert.IsNull( result.ChannelGuid );
                Assert.AreEqual( 1, scene.ActiveMemberCount( room ), "the room the Guid named gained nobody" );
            }
        }

        #endregion Only people cross the door

        #region Create

        [TestMethod]
        public void ANewOneToOneIsOneGroupWithBothPeople()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var caller = scene.AddChatPerson( "Caller" );
                var other = scene.AddChatPerson( "Other", isOpenDmAllowed: true );

                var result = scene.Start( caller, scene.Alias( other ) );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.IsFalse( result.IsPending, "the stand-in answered the push at once" );

                var group = scene.Group( result.ChannelGuid.Value );
                Assert.AreEqual( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid(), GroupTypeCache.Get( group.GroupTypeId ).Guid );
                CollectionAssert.AreEquivalent( new[] { caller, other }, scene.ActiveMembers( result.ChannelGuid.Value ) );

                var pushed = scene.WaitForPushes().SelectMany( p => p.ChannelGuids ).ToList();
                CollectionAssert.Contains( pushed, result.ChannelGuid.Value, "the new conversation was pushed before the door answered" );
            }
        }

        [TestMethod]
        public void ANewGroupConversationHoldsEveryoneChosen()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var caller = scene.AddChatPerson( "Caller" );
                var people = Enumerable.Range( 1, 8 ).Select( i => scene.AddChatPerson( "Other" + i, isOpenDmAllowed: true ) ).ToList();

                var result = scene.Start( caller, people.Select( scene.Alias ).ToArray() );

                Assert.AreEqual( "ok", result.Code, result.Message );
                CollectionAssert.AreEquivalent( people.Concat( new[] { caller } ).ToList(), scene.ActiveMembers( result.ChannelGuid.Value ),
                    "nine people, the most a conversation holds" );
            }
        }

        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void TwoStartingTheSameConversationAtOnceMakeOneGroup( bool isRockLockingOff )
        {
            using ( var scene = new ChatDoorScene() )
            using ( isRockLockingOff ? new RockLockingOff() : null )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );

                // Each side three times, all released together, each in its own request and context.
                // Each on a thread of its own too: a start here blocks its thread while it waits for its
                // push, which needs one of the pool's. Rock awaits that push and blocks none. Six starts on
                // the pool of a small machine left the pushes none until the wait was over.
                var gate = new ManualResetEventSlim( false );
                var starts = Enumerable.Range( 0, 6 )
                    .Select( i => Task.Factory.StartNew( () =>
                    {
                        gate.Wait();
                        return i % 2 == 0 ? scene.Start( ada, scene.Alias( bo ) ) : scene.Start( bo, scene.Alias( ada ) );
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default ) )
                    .ToList();
                gate.Set();
                Task.WaitAll( starts.ToArray() );

                var answers = starts.Select( t => t.Result ).ToList();
                Assert.IsTrue( answers.All( a => a.Code == "ok" ), string.Join( "; ", answers.Select( a => a.Code + " " + a.Message ) ) );
                Assert.AreEqual( 1, answers.Select( a => a.ChannelGuid ).Distinct().Count(), "every caller was given the same conversation" );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( ada, bo ).Count, "and Rock holds one group for it" );
            }
        }

        /// <summary>
        /// A start that was read before another one saved waits for it and answers the one it made,
        /// and one that waits too long makes nothing, also where the church switched Rock's own
        /// locking off.
        /// </summary>
        [TestMethod]
        [Timeout( 60000 )]
        [DataRow( true, false )]
        [DataRow( false, false )]
        [DataRow( true, true )]
        [DataRow( false, true )]
        public void AStartBehindAnotherOfTheSamePeopleUsesItsConversationOrMakesNone( bool isOtherFinished, bool isRockLockingOff )
        {
            using ( var scene = new ChatDoorScene() )
            using ( isRockLockingOff ? new RockLockingOff() : null )
            using ( var other = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );

                // A separate SQL session stands for another server that is starting the same one.
                var key = typeof( ChatDoorHelper ).FullName + ":dm:" + Math.Min( ada, bo ) + "-" + Math.Max( ada, bo );
                other.Database.Connection.Open();
                Assert.IsTrue( other.Database.SqlQuery<int>(
                    "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource = @p0,"
                    + " @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @result;", key ).Single() >= 0 );

                var start = Task.Run( () => scene.Start( ada, scene.Alias( bo ) ) );
                Assert.IsTrue( SpinWait.SpinUntil( () => start.IsCompleted || other.Database.SqlQuery<int>(
                    "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = 'APPLICATION'"
                    + " AND resource_database_id = DB_ID() AND request_status = 'WAIT'"
                    + " AND resource_description LIKE '%Rock.Communication.Chat.Platform%'" ).Single() > 0, TimeSpan.FromSeconds( 20 ) ) );
                Assert.IsFalse( start.IsCompleted, "the start waits for the other" );

                if ( !isOtherFinished )
                {
                    Assert.AreEqual( "rpc.unavailable", start.Result.Code, "worth asking again" );
                    Assert.IsNull( start.Result.ChannelGuid );
                    Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, bo ).Count, "nothing was made without the lock" );
                    return;
                }

                var made = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( made, ada );
                scene.Fixture.AddMember( made, bo );
                other.Database.ExecuteSqlCommand( "EXEC sys.sp_releaseapplock @Resource = @p0, @LockOwner = 'Session'", key );

                Assert.AreEqual( "ok", start.Result.Code, start.Result.Message );
                Assert.AreEqual( made, start.Result.ChannelGuid, "the one the other start made" );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( ada, bo ).Count, "and no second one" );
            }
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void AConversationDeletedInRockIsNotTheOneTheSamePeopleStartNext( bool isStartedByAPerson )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                Guid Next()
                {
                    var answer = isStartedByAPerson ? scene.Start( ada, scene.Alias( bo ) ).ChannelGuid : scene.SendWorkflowDirectMessage( ada, bo, "Hello" ).ChannelGuid;
                    Assert.IsNotNull( answer );
                    return answer.Value;
                }

                var deleted = Next();
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupService( rockContext );
                    Assert.IsTrue( service.Delete( service.Queryable().Single( g => g.Guid == deleted ) ), "staff may delete the group" );
                    rockContext.SaveChanges();
                }

                var next = Next();
                Assert.AreNotEqual( deleted, next, "chat still keeps the deleted one's messages under its Guid" );
                Assert.AreNotEqual( deleted, scene.DirectMessagesWithExactly( ada, bo ).Single() );

                var pushes = scene.WaitForPushes();
                Assert.AreEqual( 1, pushes.Count( p => p.AbsentChannels.Contains( deleted ) ), "chat is told that the deleted one is gone" );
                var later = pushes.SkipWhile( p => !p.AbsentChannels.Contains( deleted ) ).SelectMany( p => p.ChannelGuids ).ToList();
                CollectionAssert.Contains( later, next, "and of the next one" );
                CollectionAssert.DoesNotContain( later, deleted, "and never of the deleted one again" );
            }
        }

        [TestMethod]
        public void AConversationWhosePeopleChangedIsLeftAloneAndANewOneMade()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );

                // Ada and Bo's conversation, which Cy has since been added to.
                var changed = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;
                scene.Fixture.AddMember( changed, cy );

                var result = scene.Start( ada, scene.Alias( bo ) );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.AreNotEqual( changed, result.ChannelGuid, "a new conversation, under a Guid of its own" );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( result.ChannelGuid.Value ) );
                CollectionAssert.AreEquivalent( new[] { ada, bo, cy }, scene.ActiveMembers( changed ), "the group of three is untouched" );
            }
        }

        [TestMethod]
        public void AnInactiveConversationOfTheSamePeopleIsLeftAloneAndANewOneMade()
        {
            AssertAnEndedOneIsLeftAlone( "[IsActive] = 0" );
        }

        [TestMethod]
        public void AnArchivedConversationOfTheSamePeopleIsLeftAloneAndANewOneMade()
        {
            AssertAnEndedOneIsLeftAlone( "[IsArchived] = 1" );
        }

        /// <summary>
        /// Starts Ada and Bo's conversation while the one they had, with exactly them as active
        /// members, is one the platform does not hold as live.
        /// </summary>
        /// <param name="ending">The column assignment that ends the group.</param>
        private static void AssertAnEndedOneIsLeftAlone( string ending )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );

                var ended = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;

                // Ended in SQL, past the save hook that would end its members too: the group's own
                // state is what the platform reads, whatever its members still say.
                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( $"UPDATE [Group] SET {ending} WHERE [Guid] = @p0", ended );
                }

                var before = scene.AnyGroup( ended );

                var result = scene.Start( ada, scene.Alias( bo ) );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.AreNotEqual( ended, result.ChannelGuid, "a new conversation, since the platform holds the old one as gone" );
                Assert.IsTrue( scene.Group( result.ChannelGuid.Value ).IsActive, "the new conversation is live" );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( result.ChannelGuid.Value ) );

                var after = scene.AnyGroup( ended );
                Assert.AreEqual( before.IsActive, after.IsActive, "the old group is untouched" );
                Assert.AreEqual( before.IsArchived, after.IsArchived, "the old group is untouched" );
                Assert.AreEqual( before.ModifiedDateTime, after.ModifiedDateTime, "the old group is untouched" );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( ended ), "its members are untouched" );
            }
        }

        #endregion Create

        #region Reuse

        [TestMethod]
        public void AnExistingConversationIsReopenedWhateverItsGuid()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );

                // As the earlier chat made them: a random Guid and Rock's placeholder name.
                var existing = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( existing, ada );
                scene.Fixture.AddMember( existing, bo );

                var result = scene.Start( ada, scene.Alias( bo ) );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.AreEqual( existing, result.ChannelGuid );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( ada, bo ).Count, "no second group" );
            }
        }

        [TestMethod]
        public void OfTwoConversationsOfTheSamePeopleTheOneChatOpensIsUsed()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var (ada, bo, _, newer) = TwoConversations( scene );
                scene.Platform.FoundConversation = newer;

                Assert.AreEqual( newer, scene.Start( ada, scene.Alias( bo ) ).ChannelGuid, "New message" );

                var sent = scene.SendWorkflowDirectMessage( ada, bo, "Hello" );
                Assert.AreEqual( "ok", sent.Code, sent.Message );
                Assert.AreEqual( newer, sent.ChannelGuid, "a workflow's message" );
                Assert.AreEqual( newer, scene.Platform.Lines.Single().ChannelGuid );
                Assert.AreEqual( 2, scene.Platform.FindCalls.Count );
                Assert.IsTrue( scene.Platform.FindCalls.All( people => people.Single() == scene.Alias( bo ) ), "the question names the other person" );
            }
        }

        [TestMethod]
        [DataRow( "fails", "rpc.unavailable", null )]
        [DataRow( "answers too late", "rpc.unavailable", null )]
        [DataRow( "names one Rock does not hold as theirs", "rpc.unavailable", null )]
        [DataRow( "offers none", "door.not_allowed", "This conversation can't be started." )]
        public void OfTwoConversationsOfTheSamePeopleNoneIsGuessedWhereChat( string answer, string code, string sentence )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var (ada, bo, _, newer) = TwoConversations( scene );
                scene.Platform.FoundConversation = answer == "offers none" ? ( Guid? ) null : answer.StartsWith( "names" ) ? Guid.NewGuid() : newer;
                scene.Platform.IsFindFailing = answer == "fails";
                scene.Platform.FindDelay = answer == "answers too late" ? TimeSpan.FromMinutes( 1 ) : TimeSpan.Zero;

                var started = scene.Start( ada, scene.Alias( bo ) );
                Assert.AreEqual( code, started.Code, "only a missing answer is worth asking again" );
                Assert.AreEqual( sentence, started.Message, "without one the page asks the person to try again" );
                Assert.IsNull( started.ChannelGuid );

                var watch = System.Diagnostics.Stopwatch.StartNew();
                var sent = scene.SendWorkflowDirectMessage( ada, bo, "Hello" );
                Assert.AreEqual( code, sent.Code );
                StringAssert.Contains( sent.Message, "Nothing was sent" );
                Assert.IsTrue( watch.Elapsed < TimeSpan.FromSeconds( 8 ), "the question never takes the whole of a workflow's wait: " + watch.Elapsed );
                Assert.AreEqual( 0, scene.Platform.Posts, "nothing was written anywhere" );
            }
        }

        [TestMethod]
        public void ChatIsAskedWhichConversationOnlyOfOneThatWasThereBefore()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );

                var cy = scene.AddChatPerson( "Cy" );

                Assert.AreEqual( "ok", scene.Start( ada, scene.Alias( bo ) ).Code );
                Assert.AreEqual( "ok", scene.SendWorkflowDirectMessage( ada, cy, "Hello" ).Code );
                Assert.AreEqual( 0, scene.Platform.FindCalls.Count, "a new conversation never held anybody else, whether a person or a workflow makes it" );

                Assert.AreEqual( "ok", scene.Start( ada, scene.Alias( bo ) ).Code );
                Assert.AreEqual( 1, scene.Platform.FindCalls.Count, "a person's into one that was there, whose people may have changed" );
                Assert.AreEqual( "ok", scene.SendWorkflowDirectMessage( ada, bo, "Hello" ).Code );
                Assert.AreEqual( 2, scene.Platform.FindCalls.Count, "and a workflow's" );
            }
        }

        [TestMethod]
        [DataRow( "every push is refused", "rpc.unavailable" )]
        [DataRow( "every push is slow", "rpc.unavailable" )]
        [DataRow( "only the leave is slow", "door.not_allowed" )]
        public void NoConversationIsOpenedForAPersonWhileChatStillHoldsSomebodyWhoLeft( string platform, string code )
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var cara = scene.AddChatPerson( "Cara", isOpenDmAllowed: true );
                var others = new[] { scene.Alias( ben ), scene.Alias( dee ) };
                var room = scene.Start( ann, others.Concat( new[] { scene.Alias( cara ) } ).ToArray() ).ChannelGuid.Value;
                scene.WaitForPushes();
                Assert.AreEqual( 4, scene.Platform.HeldIn( room ).Count, "chat holds all four to begin with" );

                scene.Platform.IsPushFailing = platform == "every push is refused";
                scene.Platform.PushDelay = platform == "every push is slow" ? TimeSpan.FromMinutes( 1 )
                    : platform == "only the leave is slow" ? TimeSpan.FromSeconds( 8 ) : TimeSpan.Zero;
                Assert.AreEqual( "ok", scene.Leave( cara, room ).Code );
                if ( platform == "only the leave is slow" )
                {
                    scene.Platform.PushDelay = TimeSpan.Zero;
                }

                var held = scene.Start( ann, others );
                CollectionAssert.Contains( scene.Platform.HeldIn( room ), scene.Alias( cara ), "chat still holds Cara, so what is sent there would reach them" );
                Assert.AreEqual( code, held.Code, held.Message );
                Assert.IsNull( held.ChannelGuid, "no conversation is named, so no client can send to it" );
                Assert.IsFalse( held.IsPending, "and none is told to wait for it" );
                StringAssert.Contains( held.Message, "ry again later" );
                Assert.AreEqual( platform == "only the leave is slow", held.Message.Contains( "somebody has just left" ), "somebody leaving is named only where chat said it holds them" );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( ann, ben, dee ).Count, "and no second one is made beside it" );

                scene.Platform.IsPushFailing = false;
                scene.Platform.PushDelay = TimeSpan.Zero;
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.HeldIn( room ).Count == 3, ChatDoorScene.PushWait ), "chat takes Cara out in the end" );

                var opened = scene.Start( ann, others );
                Assert.AreEqual( "ok", opened.Code, opened.Message );
                Assert.AreEqual( room, opened.ChannelGuid, "then the old conversation opens" );
            }
        }

        /// <summary>
        /// Chat offers no conversation for other reasons than somebody who has just left, and says
        /// which. The person reads that reason, and nothing about anybody leaving.
        /// </summary>
        [TestMethod]
        [DataRow( "they blocked the other", "authz.dm_blocked", "You blocked this person." )]
        [DataRow( "the other is not available", "authz.dm_unavailable", "This person isn't available in chat." )]
        [DataRow( "no reason", "door.not_allowed", "This conversation can't be started." )]
        [DataRow( "no answer", "rpc.unavailable", null )]
        public void WhereChatOffersNoConversationThePersonReadsTheReasonChatGives( string reason, string code, string sentence )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                Assert.AreEqual( "ok", scene.Start( ann, scene.Alias( ben ) ).Code );
                scene.WaitForPushes();

                scene.Platform.FoundConversation = null;
                scene.Platform.PostingRefusal = code.StartsWith( "authz." ) ? (code, sentence) : ( (string, string)? ) null;
                scene.Platform.IsRoomFailing = reason == "no answer";

                var refused = scene.Start( ann, scene.Alias( ben ) );
                Assert.AreEqual( sentence, refused.Message );
                Assert.AreEqual( code, refused.Code );
                Assert.IsNull( refused.ChannelGuid );
            }
        }

        /// <summary>
        /// Two live conversations of the same two people, as a merge of two records leaves them.
        /// </summary>
        private static (int Ada, int Bo, Guid Older, Guid Newer) TwoConversations( ChatDoorScene scene )
        {
            var ada = scene.AddChatPerson( "Ada" );
            var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
            var made = new[] { "Older", "Newer" }.Select( _ => Conversation( scene, (ada, null), (bo, null) ) ).ToList();

            return (ada, bo, made[0], made[1]);
        }

        /// <summary>
        /// A conversation saved with its people at once, as chat makes one: whoever comes in later is
        /// announced in it.
        /// </summary>
        private static Guid Conversation( ChatDoorScene scene, params (int PersonId, Action<GroupMember> Edit)[] people )
        {
            var type = GroupTypeCache.Get( scene.Fixture.DirectMessageGroupTypeId );

            return scene.Fixture.AddChannel( type.Id, "Chat Direct Message", conversation =>
            {
                foreach ( var (personId, edit) in people )
                {
                    var member = new GroupMember { Group = conversation, GroupTypeId = type.Id, PersonId = personId, GroupRoleId = type.DefaultGroupRoleId.Value, GroupMemberStatus = GroupMemberStatus.Active };
                    edit?.Invoke( member );
                    conversation.Members.Add( member );
                }
            } );
        }

        [TestMethod]
        public void AConversationAWorkflowStopsIsRefusedToAPersonAndToAWorkflow()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                scene.Fixture.StopMembershipSavesOf( bo );

                var started = scene.Start( ada, scene.Alias( bo ) );
                Assert.AreEqual( "door.not_allowed", started.Code, "a save Rock stopped was answered as done" );
                Assert.AreEqual( "This conversation can't be started.", started.Message );
                Assert.IsNull( started.ChannelGuid );

                var sent = scene.SendWorkflowDirectMessage( ada, bo, "Hello" );
                Assert.AreEqual( "door.not_allowed", sent.Code );
                Assert.AreEqual( 0, scene.Platform.Posts );
                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, bo ).Count );
            }
        }

        [TestMethod]
        public void ASettingAWorkflowStopsIsRefusedAndStaysAsItWas()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: false );
                scene.Fixture.StopSaves<Person>( "Id", ada );

                var result = scene.SaveSetting( ada, "open_dm", true );

                Assert.AreEqual( "door.not_allowed", result.Code, "a save Rock stopped was answered as done" );
                Assert.AreEqual( "That setting can't be changed.", result.Message );
                Assert.AreEqual( false, scene.Person( ada ).IsChatOpenDirectMessageAllowed );
            }
        }

        [TestMethod]
        public void AGroupConversationIsReopenedByItsExactPeopleInAnyOrder()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );

                var existing = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Book Club" );
                scene.Fixture.AddMember( existing, ada );
                scene.Fixture.AddMember( existing, bo );
                scene.Fixture.AddMember( existing, cy );

                Assert.AreEqual( existing, scene.Start( ada, scene.Alias( cy ), scene.Alias( bo ) ).ChannelGuid );
                Assert.AreEqual( existing, scene.Start( bo, scene.Alias( ada ), scene.Alias( cy ) ).ChannelGuid,
                    "whichever of them starts it" );

                var fewer = scene.Start( ada, scene.Alias( bo ) );
                var more = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ), scene.Alias( dee ) );
                Assert.AreNotEqual( existing, fewer.ChannelGuid, "fewer people is another conversation" );
                Assert.AreNotEqual( existing, more.ChannelGuid, "and so is more" );
            }
        }

        [TestMethod]
        public void APersonChosenByAnotherOfTheirAliasesIsTheSamePerson()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var boEarlierAlias = scene.Fixture.AddExtraAlias( bo );

                var existing = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( existing, ada );
                scene.Fixture.AddMember( existing, bo );

                var result = scene.Start( ada, boEarlierAlias );

                Assert.AreEqual( existing, result.ChannelGuid, "a client holding an alias from before a merge still reaches the person" );
            }
        }

        [TestMethod]
        public void AConversationCarriesOnAfterTheOtherPersonTurnsOpenDmOff()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: false );

                var existing = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( existing, ada );
                scene.Fixture.AddMember( existing, bo );

                var result = scene.Start( ada, scene.Alias( bo ) );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.AreEqual( existing, result.ChannelGuid );
            }
        }

        #endregion Reuse

        #region Who may be put in a conversation

        [TestMethod]
        public void OpenDmOffAndAPrivateRoomSharedIsAllowed()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: false );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Shared private room", g => g.IsChatChannelPublicOverride = false );
                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, bo );

                Assert.AreEqual( "ok", scene.Start( ada, scene.Alias( bo ) ).Code );
            }
        }

        [TestMethod]
        public void OpenDmOffAndOnlyAPrivateRoomThatHidesItsRosterSharedIsRefusedNamingThatPerson()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: false );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Hidden private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.CanViewMembersOverride = false;
                } );
                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, bo );

                var result = scene.Start( ada, scene.Alias( bo ) );

                Assert.AreEqual( "door.target_not_eligible", result.Code, "a plain member may not see who is in the room, so it gives no reach" );
                Assert.AreEqual( scene.Alias( bo ), result.PersonAliasGuid, "the answer names who could not be added" );
                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, bo ).Count, "and nothing was made" );
            }
        }

        [TestMethod]
        public void OpenDmOffAndOnlyAPrivateRoomWhoseGroupTypeHidesItsRosterSharedIsRefused()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: false );

                // A church mostly hides a roster by the group type, a support group's for one, and
                // leaves the group's own override unset, so the room takes the type's value.
                using ( var rockContext = new RockContext() )
                {
                    new GroupTypeService( rockContext ).Get( scene.Fixture.SharedGroupTypeId ).CanViewMembers = false;
                    rockContext.SaveChanges();
                }

                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Hidden by its type", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.CanViewMembersOverride = null;
                } );
                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, bo );

                var result = scene.Start( ada, scene.Alias( bo ) );

                Assert.AreEqual( "door.target_not_eligible", result.Code, "the type hides who is in the room from a plain member, so it gives no reach" );
                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, bo ).Count, "and nothing was made" );
            }
        }

        [TestMethod]
        public void OpenDmOffAndAPrivateRoomThatHidesItsRosterIsAllowedForItsLeader()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: false );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Leader", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Hidden private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.CanViewMembersOverride = false;
                } );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bo );

                // The plain member first, since the leader's start below makes a conversation the two
                // would then carry on whatever the room says.
                Assert.AreEqual( "door.target_not_eligible", scene.Start( bo, scene.Alias( ada ) ).Code,
                    "the room gives a plain member no reach to its leader" );
                Assert.AreEqual( "ok", scene.Start( ada, scene.Alias( bo ) ).Code, "but the leader may see the roster, so the room gives them reach" );
            }
        }

        [TestMethod]
        public void OpenDmOffAndAPrivateRoomThatShowsItsMembersBesideAHiddenOneIsAllowed()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: false );
                var hidden = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Hidden private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.CanViewMembersOverride = false;
                } );
                var shown = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Shown private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.CanViewMembersOverride = true;
                } );
                foreach ( var room in new[] { hidden, shown } )
                {
                    scene.Fixture.AddMember( room, ada );
                    scene.Fixture.AddMember( room, bo );
                }

                Assert.AreEqual( "ok", scene.Start( ada, scene.Alias( bo ) ).Code, "the room that shows its members gives reach" );
            }
        }

        [TestMethod]
        public void OpenDmOffWithNothingPrivateSharedIsRefusedNamingThatPerson()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: false );

                // The lobby every chat person here is in is public, which shares nothing.
                var result = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) );

                Assert.AreEqual( "door.target_not_eligible", result.Code );
                Assert.AreEqual( scene.Alias( cy ), result.PersonAliasGuid, "the answer names who could not be added" );
                Assert.IsNull( result.ChannelGuid );
                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, bo, cy ).Count, "and nothing was made" );
            }
        }

        [TestMethod]
        public void NobodyOnTheBanListInactiveOrOutsideChatCanBePutInAConversation()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var banned = scene.AddChatPerson( "Banned", isOpenDmAllowed: true );
                scene.AddToBanList( banned );
                var inactive = scene.AddChatPerson( "Inactive", isOpenDmAllowed: true );
                scene.MakeInactive( inactive );
                var outsider = scene.Fixture.AddPerson( "Outsider" );
                scene.SetOpenDm( outsider, true );

                foreach ( var person in new[] { banned, inactive, outsider } )
                {
                    var result = scene.Start( ada, scene.Alias( person ) );

                    Assert.AreEqual( "door.target_not_eligible", result.Code, "person " + person );
                    Assert.AreEqual( scene.Alias( person ), result.PersonAliasGuid );
                }
            }
        }

        [TestMethod]
        [DataRow( false, DisplayName = "under the minimum age" )]
        [DataRow( true, DisplayName = "marked as a child, with no birthdate" )]
        public void NobodyStartsAConversationWithSomebodyTheMinimumAgeKeepsOut( bool isMarked )
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var kept = scene.AddChatPerson( "Kept", isOpenDmAllowed: true );
                scene.SetAge( ada, 40 );
                scene.SetAge( bo, 40 );
                if ( isMarked )
                {
                    scene.MarkAsChild( kept );
                }
                else
                {
                    scene.SetAge( kept, 12 );
                }

                // Neither their own setting nor a private room the two share opens a way to them.
                var room = scene.AddPrivateRoom( "Small group" );
                scene.Fixture.AddMember( room, ada );
                scene.Fixture.AddMember( room, kept );

                foreach ( var others in new[] { new[] { scene.Alias( kept ) }, new[] { scene.Alias( bo ), scene.Alias( kept ) } } )
                {
                    var result = scene.Start( ada, others );

                    Assert.AreEqual( "door.target_not_eligible", result.Code, others.Length + " others" );
                    Assert.AreEqual( scene.Alias( kept ), result.PersonAliasGuid, "the answer names who cannot be messaged" );
                }

                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, kept ).Count + scene.DirectMessagesWithExactly( ada, bo, kept ).Count, "and nothing was made" );
                Assert.AreEqual( "door.target_not_eligible", scene.SendWorkflowDirectMessage( ada, kept, "Hello" ).Code, "nor does a workflow" );
                var held = scene.Start( ada, scene.Alias( bo ) );
                Assert.AreEqual( "ok", held.Code );

                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( scene.AddGrownUp( "Cy" ) ) ).ChannelGuid.Value;
                Assert.AreNotEqual( "ok", scene.Add( ada, group, scene.Alias( kept ) ).Code, "nor are they added to one" );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( group ), kept );
            }
        }

        /// <summary>
        /// Somebody whose birthdate Rock does not know is written to as anybody is, and gives the
        /// birthdate before they read or write a word of it.
        /// </summary>
        [TestMethod]
        public void SomebodyOfUnknownAgeIsWrittenToAndEntersOnlyWithABirthdate()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var unknown = scene.AddChatPerson( "Unknown", isOpenDmAllowed: true );
                scene.SetAge( ada, 40 );
                scene.SetAge( bo, 40 );
                scene.SetAge( cy, 40 );

                Assert.AreEqual( "ok", scene.Start( ada, scene.Alias( unknown ) ).Code, "a conversation of two" );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                Assert.AreEqual( "ok", scene.Add( ada, group, scene.Alias( unknown ) ).Code, "one there is" );
                CollectionAssert.Contains( scene.ActiveMembers( group ), unknown );

                void AssertRefused( string gate )
                {
                    var session = scene.OpenSession( unknown );
                    Assert.AreEqual( gate, session.Gate, "the page" );
                    Assert.IsNull( session.ProjectUrl, "and it is not told where chat is" );
                    Assert.IsFalse( scene.EnsurePerson( unknown ), "a page that asks to be known to chat" );

                    using ( var rockContext = new RockContext() )
                    {
                        var person = new PersonService( rockContext ).Get( unknown );
                        Assert.IsNull( ChatSessionHelper.OpenMobileSession( person, rockContext ).Token, "the mobile app" );
                        Assert.IsNull( ChatSessionHelper.MintToken( person, rockContext ).ChurchToken, "a page left open" );
                    }

                    Assert.AreEqual( gate, scene.Start( unknown, scene.Alias( bo ) ).Code, "starting a conversation" );
                    Assert.AreEqual( gate, scene.Add( unknown, group, scene.Alias( bo ) ).Code, "adding somebody" );
                    Assert.AreEqual( gate, scene.Leave( unknown, group ).Code, "leaving" );
                }

                AssertRefused( "age_verification_required" );
                Assert.AreEqual( 0, scene.Memberships( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), unknown ).Count, "and nobody opened chat for them" );

                scene.SetAge( unknown, 12 );
                AssertRefused( "age_restricted" );

                scene.SetAge( unknown, 13 );
                Assert.AreEqual( "ok", scene.OpenSession( unknown ).Gate );
            }
        }

        [TestMethod]
        public void AConversationHeldBeforeSomebodyWasKeptOutIsStillReached()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                scene.SetAge( ada, 40 );
                scene.SetAge( bo, 40 );
                var held = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid;

                scene.SetAge( bo, 12 );

                Assert.AreEqual( held, scene.Start( ada, scene.Alias( bo ) ).ChannelGuid, "what was said in it stays theirs to read" );
            }
        }

        [TestMethod]
        public void AConversationWhereSomeoneIsBannedIsNotReopenedOrStartedAgain()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );

                var existing = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( existing, ada );
                scene.Fixture.AddMember( existing, bo, m => m.IsChatBanned = true );

                var result = scene.Start( ada, scene.Alias( bo ) );

                Assert.AreEqual( "door.target_not_eligible", result.Code, "a ban is not stepped around by starting again" );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( ada, bo ).Count );
            }
        }

        [TestMethod]
        public void ABanKeptOnAnInactiveOrArchivedRowIsNotSteppedAroundByStartingAgain()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var di = scene.AddChatPerson( "Di", isOpenDmAllowed: true );

                var withBo = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( withBo, ada );
                scene.Fixture.AddMember( withBo, bo, m => { m.IsChatBanned = true; m.GroupMemberStatus = GroupMemberStatus.Inactive; } );

                var withCy = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( withCy, ada );
                scene.Fixture.AddMember( withCy, cy, m => { m.IsChatBanned = true; m.IsArchived = true; } );

                // The caller's own ban counts the same way.
                var withDi = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( withDi, ada, m => { m.IsChatBanned = true; m.GroupMemberStatus = GroupMemberStatus.Inactive; } );
                scene.Fixture.AddMember( withDi, di );

                foreach ( var person in new[] { bo, cy } )
                {
                    var result = scene.Start( ada, scene.Alias( person ) );

                    Assert.AreEqual( "door.target_not_eligible", result.Code, "person " + person );
                    Assert.AreEqual( scene.Alias( person ), result.PersonAliasGuid );
                    Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, person ).Count, "no new conversation beside the banned one, person " + person );
                }

                Assert.AreEqual( "door.target_not_eligible", scene.Start( ada, scene.Alias( di ) ).Code, "the caller's own kept ban" );
                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, di ).Count );
            }
        }

        [TestMethod]
        public void AConversationIsNotReopenedPastAnArchivedBanBesideAnActiveRow()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );

                // Staff archived Bo's banned row and added him back with a new one, outside the
                // doors, so the conversation's live rows hold no ban at all.
                var existing = scene.Fixture.AddChannel( scene.Fixture.DirectMessageGroupTypeId, "Chat Direct Message" );
                scene.Fixture.AddMember( existing, bo, m => { m.IsChatBanned = true; m.IsArchived = true; } );
                scene.Fixture.AddMember( existing, ada );
                scene.Fixture.AddMember( existing, bo );

                var started = scene.Start( ada, scene.Alias( bo ) );
                Assert.AreEqual( "door.target_not_eligible", started.Code, "reopening says what a new start would" );
                Assert.AreEqual( scene.Alias( bo ), started.PersonAliasGuid );

                Assert.AreEqual( "door.target_not_eligible", scene.Start( bo, scene.Alias( ada ) ).Code, "and so it does for the banned person" );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( ada, bo ).Count, "and no new conversation starts beside it" );
            }
        }

        [TestMethod]
        public void AConversationTheCallerLeftIsNotTheirsToReopenSoANewOneStarts()
        {
            // A guard on a chosen edge: a ban stays on the conversation it was set in, and one the
            // caller has left is not found through their row, so a new conversation of the same
            // people starts beside it. Only the banned person's own start finds it through theirs.
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada", isOpenDmAllowed: true );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var left = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;

                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand(
                        "UPDATE [GroupMember] SET [IsChatBanned] = 1 WHERE [PersonId] = @p0 AND [GroupId] IN ( SELECT [Id] FROM [Group] WHERE [Guid] = @p1 )", cy, left );
                }

                Assert.AreEqual( "ok", scene.Leave( ada, left ).Code );

                var started = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) );
                Assert.AreEqual( "ok", started.Code, started.Message );
                Assert.AreNotEqual( left, started.ChannelGuid, "the conversation Ada left is not reopened" );
                Assert.IsTrue( scene.Memberships( left, cy ).Single().IsChatBanned, "and its ban stays where it was set" );
            }
        }

        [TestMethod]
        public void ACallerWithoutTheRightToStartConversationsIsRefused()
        {
            // A Direct Message Access data view that no longer exists admits nobody.
            using ( var scene = new ChatDoorScene( directMessageAccess: Guid.NewGuid() ) )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );

                Assert.AreEqual( "door.not_allowed", scene.Start( ada, scene.Alias( bo ) ).Code );
            }
        }

        [TestMethod]
        public void TheShapeOfTheRequestIsChecked()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var nine = Enumerable.Range( 1, 9 ).Select( i => scene.Alias( scene.AddChatPerson( "Other" + i, isOpenDmAllowed: true ) ) ).ToArray();

                Assert.AreEqual( "door.bad_request", scene.Start( ada ).Code, "nobody chosen" );
                Assert.AreEqual( "door.bad_request", scene.Start( ada, nine ).Code, "nine others, one more than a conversation holds" );
                Assert.AreEqual( "door.self", scene.Start( ada, scene.Alias( ada ) ).Code, "the caller among the people" );
                Assert.AreEqual( "door.not_found", scene.Start( ada, Guid.NewGuid() ).Code, "an alias Rock does not have" );
            }
        }

        #endregion Who may be put in a conversation

        #region The push

        [TestMethod]
        public void APushThatMissesItsBudgetAnswersPendingAndTheGroupStands()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                scene.Platform.PushDelay = TimeSpan.FromSeconds( 4 );

                var result = scene.Start( ada, scene.Alias( bo ) );

                Assert.AreEqual( "ok", result.Code, "Rock committed the conversation, so the door succeeded" );
                Assert.IsTrue( result.IsPending, "but the platform had not taken it yet" );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( ada, bo ).Count );
            }
        }

        #endregion The push

        #region A person's own settings

        [TestMethod]
        public void TheSettingsActionTakesOneSettingOneValueAndThePersonShown()
        {
            var action = typeof( Rock.Blocks.Communication.Chat.ChatShell ).GetMethod( "SavePersonSetting" );

            Assert.IsNotNull( action, "the Chat block has a SavePersonSetting action" );

            var parameters = action.GetParameters();
            Assert.AreEqual( 3, parameters.Length, "the action takes three arguments" );
            Assert.AreEqual( "setting", parameters[0].Name );
            Assert.AreEqual( typeof( string ), parameters[0].ParameterType );
            Assert.AreEqual( "value", parameters[1].Name );
            Assert.AreEqual( typeof( bool ), parameters[1].ParameterType, "on or off, never a default" );
            Assert.AreEqual( "personAliasGuid", parameters[2].Name );
            Assert.AreEqual( typeof( Guid ), parameters[2].ParameterType, "always named, so a page that names nobody changes nobody" );
        }

        [TestMethod]
        public void APageShowingSomeoneElseChangesNeitherPersonsSettings()
        {
            // Ann's Settings stay open while Bob signs in through another window of the same
            // browser: the request carries Bob's sign-in and Ann's alias.
            using ( var scene = new ChatDoorScene() )
            {
                var ann = scene.AddChatPerson( "Ann" );
                var bob = scene.AddChatPerson( "Bob" );

                foreach ( var setting in new[] { "profile_details", "open_dm" } )
                {
                    var result = scene.SaveSetting( bob, scene.Alias( ann ), setting, true );

                    Assert.AreEqual( "person_changed", result.Code, setting );
                    Assert.AreEqual( "Your chat session has ended. Refresh the page to continue.", result.Message, setting );
                }

                var refusedNobody = scene.SaveSetting( bob, Guid.Empty, "open_dm", true );
                Assert.AreEqual( "person_changed", refusedNobody.Code, "a page that names nobody is refused too" );

                foreach ( var person in new[] { scene.Person( ann ), scene.Person( bob ) } )
                {
                    Assert.IsNull( person.IsChatProfilePublic, person.LastName + "'s profile setting still follows the church" );
                    Assert.IsNull( person.IsChatOpenDirectMessageAllowed, person.LastName + "'s Open DM still follows the church" );
                }

                Assert.AreEqual( "ok", scene.SaveSetting( bob, scene.Alias( bob ), "profile_details", true ).Code, "Bob's own page still saves" );
            }
        }

        [TestMethod]
        public void SavingOneSettingWritesItAndLeavesTheOtherAtTheChurchDefault()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );

                Assert.AreEqual( "ok", scene.SaveSetting( ada, "open_dm", true ).Code );
                Assert.AreEqual( true, scene.Person( ada ).IsChatOpenDirectMessageAllowed );
                Assert.IsNull( scene.Person( ada ).IsChatProfilePublic, "the setting not named still follows the church" );

                Assert.AreEqual( "ok", scene.SaveSetting( ada, "profile_details", false ).Code );
                Assert.AreEqual( false, scene.Person( ada ).IsChatProfilePublic );
                Assert.AreEqual( true, scene.Person( ada ).IsChatOpenDirectMessageAllowed, "and the first is kept" );
            }
        }

        [TestMethod]
        public void ASavedSettingIsPushedBeforeTheDoorAnswers()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                scene.WaitForPushes();

                var result = scene.SaveSetting( ada, "open_dm", true );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.IsFalse( result.IsPending, "the stand-in answered the push at once" );

                var row = scene.WaitForPushes().SelectMany( p => p.Aliases ).LastOrDefault( r => ( Guid ) r[0] == scene.Alias( ada ) );
                Assert.IsNotNull( row, "the person was pushed" );
                Assert.AreEqual( true, ( bool ) row[8], "carrying Open DM on" );
            }
        }

        [TestMethod]
        public void ASettingWhosePushMissesItsBudgetAnswersPendingAndStaysSaved()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                scene.Platform.PushDelay = TimeSpan.FromSeconds( 4 );

                var result = scene.SaveSetting( ada, "profile_details", false );

                Assert.AreEqual( "ok", result.Code, "Rock saved the setting, so the door succeeded" );
                Assert.IsTrue( result.IsPending, "but the platform had not taken it yet" );
                Assert.AreEqual( false, scene.Person( ada ).IsChatProfilePublic );
            }
        }

        [TestMethod]
        public void AnUnknownSettingIsRefusedAndNothingIsWritten()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );

                Assert.AreEqual( "door.bad_request", scene.SaveSetting( ada, "is_favorite", true ).Code );
                Assert.AreEqual( "door.bad_request", scene.SaveSetting( ada, null, true ).Code );
                Assert.IsNull( scene.Person( ada ).IsChatProfilePublic );
                Assert.IsNull( scene.Person( ada ).IsChatOpenDirectMessageAllowed );
            }
        }

        [TestMethod]
        public void ACallerTheSessionGatesRefuseChangesNothing()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var banned = scene.AddChatPerson( "Banned" );
                scene.SetAge( banned, 40 );
                scene.AddToBanList( banned );
                var child = scene.AddChatPerson( "Child" );
                scene.SetAge( child, 12 );

                Assert.AreEqual( "banned", scene.SaveSetting( banned, "open_dm", true ).Code );
                Assert.AreEqual( "age_restricted", scene.SaveSetting( child, "open_dm", true ).Code );
                Assert.IsNull( scene.Person( banned ).IsChatOpenDirectMessageAllowed );
                Assert.IsNull( scene.Person( child ).IsChatOpenDirectMessageAllowed );
            }
        }

        #endregion A person's own settings

        #region A workflow's direct message

        [TestMethod]
        public void AWorkflowMessagesSomeoneWithOpenDmOffBecauseTheAdminIsTheOneActing()
        {
            using ( var scene = new ChatDoorScene( directMessageAccess: Guid.NewGuid() ) )
            {
                // Neither has opened chat, the sender may not start conversations, and the
                // recipient has Open DM off with nothing shared.
                var sender = scene.Fixture.AddPerson( "Sender" );
                var recipient = scene.Fixture.AddPerson( "Recipient" );
                scene.SetOpenDm( recipient, false );

                var outcome = scene.SendWorkflowDirectMessage( sender, recipient, "Welcome" );

                Assert.AreEqual( "ok", outcome.Code, outcome.Message );
                CollectionAssert.AreEquivalent( new[] { sender, recipient }, scene.ActiveMembers( outcome.ChannelGuid.Value ) );
                Assert.AreEqual( 1, scene.Platform.Posts, "and the message was posted" );
            }
        }

        [TestMethod]
        [DataRow( "every push is refused", "rpc.unavailable" )]
        [DataRow( "every push is slow", "rpc.unavailable" )]
        [DataRow( "only the leave is slow", "door.not_allowed" )]
        public void AWorkflowsMessageWaitsUntilChatHasTakenOutSomebodyWhoLeft( string platform, string code )
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                var cara = scene.AddChatPerson( "Cara", isOpenDmAllowed: true );
                var room = scene.Start( ann, scene.Alias( ben ), scene.Alias( cara ) ).ChannelGuid.Value;
                scene.WaitForPushes();
                Assert.AreEqual( 3, scene.Platform.HeldIn( room ).Count, "chat holds all three to begin with" );

                scene.Platform.IsPushFailing = platform == "every push is refused";
                scene.Platform.PushDelay = platform == "every push is slow" ? TimeSpan.FromMinutes( 1 )
                    : platform == "only the leave is slow" ? TimeSpan.FromSeconds( 8 ) : TimeSpan.Zero;
                Assert.AreEqual( "ok", scene.Leave( cara, room ).Code );
                CollectionAssert.AreEquivalent( new[] { ann, ben }, scene.ActiveMembers( room ), "Rock has taken Cara out" );
                if ( platform == "only the leave is slow" )
                {
                    scene.Platform.PushDelay = TimeSpan.Zero;
                }

                var held = scene.SendWorkflowDirectMessage( ann, ben, "For Ben alone" );
                CollectionAssert.Contains( scene.Platform.HeldIn( room ), scene.Alias( cara ), "chat still holds Cara, so the message would have reached them" );
                Assert.AreEqual( 0, scene.Platform.Lines.Count( l => l.Body == "For Ben alone" ), "nothing was posted" );
                Assert.AreEqual( code, held.Code, held.Message );
                StringAssert.Contains( held.Message, "Nothing was sent" );
                StringAssert.Contains( held.Message, "try again" );

                scene.Platform.IsPushFailing = false;
                scene.Platform.PushDelay = TimeSpan.Zero;
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.HeldIn( room ).Count == 2, ChatDoorScene.PushWait ), "chat takes Cara out in the end" );

                var sent = scene.SendWorkflowDirectMessage( ann, ben, "For Ben alone" );
                Assert.AreEqual( "ok", sent.Code, sent.Message );
                Assert.AreEqual( room, sent.ChannelGuid );
                Assert.AreEqual( 1, scene.Platform.Lines.Count( l => l.Body == "For Ben alone" ), "the next try posts it, once" );
            }
        }

        [TestMethod]
        [DataRow( "a direct message", 6.5, 1.5 )]
        [DataRow( "a post into a channel", 8.0, 0.0 )]
        public void AWorkflowPostsNothingWithTooLittleTimeLeftToHearTheAnswer( string kind, double pushSeconds, double questionSeconds )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                scene.Fixture.AddMember( room, ann );
                Assert.AreEqual( "ok", scene.Start( ann, scene.Alias( ben ) ).Code );
                scene.WaitForPushes();
                Func<ChatDoorOutcome> send = () => kind == "a direct message"
                    ? scene.SendWorkflowDirectMessage( ann, ben, "Hello" )
                    : scene.SendWorkflowChannelMessage( room, ann, "Hello" );

                // Everything before the post succeeds, and the post's own answer would come late.
                scene.Platform.PushDelay = TimeSpan.FromSeconds( pushSeconds );
                scene.Platform.FindDelay = TimeSpan.FromSeconds( questionSeconds );
                scene.Platform.PostDelay = TimeSpan.FromSeconds( 2.5 );

                var held = send();
                Assert.AreEqual( questionSeconds > 0 ? 1 : 0, scene.Platform.FindCalls.Count, "the push was taken in time" );
                Assert.AreEqual( 0, scene.Platform.Posts, "a message said not to be sent is not in chat, or the next try would double it" );
                Assert.AreEqual( "rpc.unavailable", held.Code, held.Message );
                StringAssert.Contains( held.Message, "Nothing was sent; try again in a few minutes" );

                scene.Platform.PushDelay = scene.Platform.FindDelay = scene.Platform.PostDelay = TimeSpan.Zero;
                var sent = send();
                Assert.AreEqual( "ok", sent.Code, sent.Message );
                Assert.AreEqual( 1, scene.Platform.Posts, "the next try posts it, once" );
            }
        }

        /// <summary>
        /// Everything a workflow's message waits for comes out of one wait of ten seconds, chat's
        /// answer about the conversation included.
        /// </summary>
        [TestMethod]
        public void AWorkflowWaitsNoLongerThanItsWaitWhereTheAnswerAboutTheConversationNeverComes()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                Assert.AreEqual( "ok", scene.Start( ann, scene.Alias( ben ) ).Code );
                scene.WaitForPushes();

                scene.Platform.PushDelay = TimeSpan.FromSeconds( 9 );
                scene.Platform.FindDelay = TimeSpan.FromMinutes( 1 );

                var watch = System.Diagnostics.Stopwatch.StartNew();
                var held = scene.SendWorkflowDirectMessage( ann, ben, "Hello" );
                watch.Stop();

                Assert.AreEqual( 1, scene.Platform.FindCalls.Count, "the push was taken in time and chat was asked" );
                Assert.AreEqual( "rpc.unavailable", held.Code, held.Message );
                Assert.AreEqual( 0, scene.Platform.Posts );
                Assert.IsTrue( watch.Elapsed < TimeSpan.FromSeconds( 10.5 ), "the workflow waited " + watch.Elapsed.TotalSeconds.ToString( "0.0" ) + " seconds" );
            }
        }

        /// <summary>
        /// The same people get a new conversation after staff deleted theirs: nobody is left in the
        /// deleted one, and somebody who was added to it later is not in the new one.
        /// </summary>
        [TestMethod]
        public void SomebodyAddedToADeletedConversationIsNotInItWhenItIsStartedAgain()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var cara = scene.AddChatPerson( "Cara", isOpenDmAllowed: true );
                var room = scene.Start( ann, scene.Alias( ben ), scene.Alias( dee ) ).ChannelGuid.Value;
                Assert.AreEqual( "ok", scene.Add( ann, room, scene.Alias( cara ) ).Code );
                scene.WaitForPushes();
                CollectionAssert.Contains( scene.Platform.HeldIn( room ), scene.Alias( cara ) );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupService( rockContext );
                    Assert.IsTrue( service.Delete( service.Queryable().Single( g => g.Guid == room ) ), "staff may delete the group" );
                    rockContext.SaveChanges();
                }

                scene.WaitForPushes();
                Assert.AreEqual( 0, scene.Platform.HeldIn( room ).Count, "nobody is left in a deleted conversation" );

                var next = scene.Start( ann, scene.Alias( ben ), scene.Alias( dee ) ).ChannelGuid.Value;
                Assert.AreNotEqual( room, next, "the same people have a new conversation" );
                scene.WaitForPushes();
                CollectionAssert.AreEquivalent( new[] { scene.Alias( ann ), scene.Alias( ben ), scene.Alias( dee ) }, scene.Platform.HeldIn( next ) );
                Assert.AreEqual( 0, scene.Platform.HeldIn( room ).Count, "and still nobody is in the deleted one" );
            }
        }

        /// <summary>
        /// The same, where the conversation is started again while the deletion's push is being
        /// built: after the projection was read, and before the push is whole.
        /// </summary>
        [TestMethod]
        public void SomebodyOfADeletedConversationIsNamedGoneThoughItIsStartedAgainMeanwhile()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                var dee = scene.AddChatPerson( "Dee", isOpenDmAllowed: true );
                var cara = scene.AddChatPerson( "Cara", isOpenDmAllowed: true );
                var room = scene.Start( ann, scene.Alias( ben ), scene.Alias( dee ) ).ChannelGuid.Value;
                Assert.AreEqual( "ok", scene.Add( ann, room, scene.Alias( cara ) ).Code );
                scene.WaitForPushes();
                DeleteGroup( room );

                var changes = new ChatPlatformSyncHelper.ImmediateChanges();
                changes.ChannelGuids.Add( room );
                changes.MemberKeys.UnionWith( new[] { ann, ben, dee, cara }.Select( id => (room, id) ) );

                using ( var rockContext = new RockContext() )
                {
                    // The projection is no Entity Framework command, so the first one is what follows it.
                    var isStartedAgain = false;
                    rockContext.Database.Log = text =>
                    {
                        if ( !isStartedAgain && text.Contains( "SELECT" ) )
                        {
                            isStartedAgain = true;
                            Assert.AreNotEqual( room, scene.Start( ann, scene.Alias( ben ), scene.Alias( dee ) ).ChannelGuid.Value );
                        }
                    };

                    var push = ChatPlatformSyncHelper.ProjectChanges( rockContext, scene.Configuration, changes );

                    Assert.IsTrue( isStartedAgain, "it was started again before the push was whole" );
                    CollectionAssert.Contains( push.Gone().ToList(), (room, scene.Alias( cara )) );
                }
            }
        }

        /// <summary>
        /// A person whose record names no primary alias, or one that is not theirs, is known in chat
        /// by their oldest alias, and is named gone by it.
        /// </summary>
        [TestMethod]
        [DataRow( "none" )]
        [DataRow( "another person's" )]
        public void SomebodyWithNoGoodPrimaryAliasIsNotLeftInADeletedConversation( string primary )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                var cara = scene.AddChatPerson( "Cara", isOpenDmAllowed: true );
                var room = scene.Start( ann, scene.Alias( ben ), scene.Alias( cara ) ).ChannelGuid.Value;
                scene.WaitForPushes();
                CollectionAssert.Contains( scene.Platform.HeldIn( room ), scene.Alias( cara ) );

                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( primary == "none"
                        ? "UPDATE [Person] SET [PrimaryAliasId] = NULL WHERE [Id] = @p0"
                        : "UPDATE [Person] SET [PrimaryAliasId] = ( SELECT [PrimaryAliasId] FROM [Person] WHERE [Id] = @p1 ) WHERE [Id] = @p0", cara, ann );
                }

                using ( ChatSyncProjectionFixture.InsideRequest() )
                {
                    DeleteGroup( room );
                }

                scene.WaitForPushes();
                Assert.AreEqual( 0, scene.Platform.HeldIn( room ).Count );
            }
        }

        private static void DeleteGroup( Guid groupGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                var service = new GroupService( rockContext );
                Assert.IsTrue( service.Delete( service.Queryable().Single( g => g.Guid == groupGuid ) ), "staff may delete the group" );
                rockContext.SaveChanges();
            }
        }

        [TestMethod]
        public void AWorkflowsMessageStillGoesWhereEveryAnswerIsSlowButInTime()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ann = scene.AddChatPerson( "Ann", isOpenDmAllowed: true );
                var ben = scene.AddChatPerson( "Ben", isOpenDmAllowed: true );
                Assert.AreEqual( "ok", scene.Start( ann, scene.Alias( ben ) ).Code );
                scene.WaitForPushes();

                scene.Platform.PushDelay = TimeSpan.FromSeconds( 2 );
                scene.Platform.FindDelay = TimeSpan.FromSeconds( 1 );
                scene.Platform.PostDelay = TimeSpan.FromSeconds( 2.5 );

                var sent = scene.SendWorkflowDirectMessage( ann, ben, "Hello" );
                Assert.AreEqual( "ok", sent.Code, sent.Message );
                Assert.AreEqual( 1, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void AWorkflowsMessageIsNotPostedWhereItsNewConversationHasNotReachedChat()
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var ann = scene.AddChatPerson( "Ann" );
                var ben = scene.AddChatPerson( "Ben" );

                scene.Platform.IsPushFailing = true;
                var held = scene.SendWorkflowDirectMessage( ann, ben, "Hello" );
                Assert.AreEqual( "rpc.unavailable", held.Code, held.Message );
                Assert.AreEqual( 0, scene.Platform.Posts );

                scene.Platform.IsPushFailing = false;
                var sent = scene.SendWorkflowDirectMessage( ann, ben, "Hello" );
                Assert.AreEqual( "ok", sent.Code, sent.Message );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( ann, ben ).Count, "the next try uses the conversation the first one made" );
                Assert.AreEqual( 1, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void AWorkflowCannotMessageSomeoneOnTheBanListOrInactive()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var sender = scene.AddChatPerson( "Sender" );
                var banned = scene.AddChatPerson( "Banned", isOpenDmAllowed: true );
                scene.AddToBanList( banned );
                var inactive = scene.AddChatPerson( "Inactive", isOpenDmAllowed: true );
                scene.MakeInactive( inactive );

                foreach ( var person in new[] { banned, inactive } )
                {
                    var outcome = scene.SendWorkflowDirectMessage( sender, person, "Hello" );

                    Assert.AreEqual( "door.target_not_eligible", outcome.Code, "person " + person );
                    Assert.AreEqual( 0, scene.DirectMessagesWithExactly( sender, person ).Count );
                }

                var asBanned = scene.SendWorkflowDirectMessage( banned, sender, "Hello" );
                Assert.AreEqual( "door.target_not_eligible", asBanned.Code, "nor send as someone on the Ban List" );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void AWorkflowDoesNotStepAroundABanKeptOnAnInactiveOrArchivedRow()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var sender = scene.AddChatPerson( "Sender" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var di = scene.AddChatPerson( "Di" );

                Conversation( scene, (sender, null), (bo, m => { m.IsChatBanned = true; m.GroupMemberStatus = GroupMemberStatus.Inactive; }) );
                Conversation( scene, (sender, null), (cy, m => { m.IsChatBanned = true; m.IsArchived = true; }) );

                // The sender's own ban counts the same way.
                Conversation( scene, (sender, m => { m.IsChatBanned = true; m.GroupMemberStatus = GroupMemberStatus.Inactive; }), (di, null) );

                foreach ( var person in new[] { bo, cy, di } )
                {
                    var outcome = scene.SendWorkflowDirectMessage( sender, person, "Hello" );

                    Assert.AreEqual( "door.target_not_eligible", outcome.Code, "person " + person );
                    Assert.AreEqual( 0, scene.DirectMessagesWithExactly( sender, person ).Count, "no new conversation beside the banned one, person " + person );
                }

                Assert.AreEqual( 0, scene.Platform.Posts, "and nothing was posted" );
            }
        }

        [TestMethod]
        public void AWorkflowCannotMessageSomeoneUnderTheMinimumAge()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 18 ) )
            {
                var sender = scene.AddChatPerson( "Sender" );
                scene.SetAge( sender, 40 );
                var child = scene.AddChatPerson( "Child", isOpenDmAllowed: true );
                scene.SetAge( child, 12 );

                var outcome = scene.SendWorkflowDirectMessage( sender, child, "Hello" );

                Assert.AreEqual( "door.target_not_eligible", outcome.Code, "chat itself would refuse this person a session, so a workflow cannot reach them" );
                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( sender, child ).Count, "and no conversation was made" );
                Assert.AreEqual( 0, scene.Platform.Posts, "and nothing was posted" );
            }
        }

        [TestMethod]
        public void AWorkflowMessagesSomeoneOfUnknownAgeAndNeverSendsAsThem()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 18 ) )
            {
                var sender = scene.AddChatPerson( "Sender" );
                scene.SetAge( sender, 40 );
                var unknown = scene.AddChatPerson( "Unknown", isOpenDmAllowed: true );

                var outcome = scene.SendWorkflowDirectMessage( sender, unknown, "Hello" );

                Assert.AreEqual( "ok", outcome.Code, outcome.Message );
                Assert.AreEqual( 1, scene.Platform.Posts );

                // Chat would not let them write themselves, so nothing is written under their name.
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                Assert.AreEqual( "door.target_not_eligible", scene.SendWorkflowDirectMessage( unknown, sender, "Hello" ).Code );
                Assert.AreEqual( "door.target_not_eligible", scene.SendWorkflowChannelMessage( room, unknown, "Hello" ).Code );
                Assert.AreEqual( 1, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void AWorkflowCannotSendAsSomeoneUnderTheMinimumAge()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 18 ) )
            {
                var child = scene.AddChatPerson( "Child" );
                scene.SetAge( child, 12 );
                var recipient = scene.AddChatPerson( "Recipient", isOpenDmAllowed: true );
                scene.SetAge( recipient, 40 );

                var outcome = scene.SendWorkflowDirectMessage( child, recipient, "Hello" );

                Assert.AreEqual( "door.target_not_eligible", outcome.Code, "nor put a message under the name of someone chat keeps out" );
                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( child, recipient ).Count );
                Assert.AreEqual( 0, scene.Platform.Posts );
            }
        }

        [TestMethod]
        public void AWorkflowStillMessagesSomeoneAtOrOverTheMinimumAge()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 18 ) )
            {
                // Open DM off on both, so only the age gates stand between them and the message.
                var sender = scene.AddChatPerson( "Sender", isOpenDmAllowed: false );
                scene.SetAge( sender, 40 );
                var recipient = scene.AddChatPerson( "Recipient", isOpenDmAllowed: false );
                scene.SetAge( recipient, 18 );

                var outcome = scene.SendWorkflowDirectMessage( sender, recipient, "Welcome" );

                Assert.AreEqual( "ok", outcome.Code, outcome.Message );
                Assert.AreEqual( 1, scene.DirectMessagesWithExactly( sender, recipient ).Count );
                Assert.AreEqual( 1, scene.Platform.Posts, "a person exactly the minimum age may be messaged" );
            }
        }

        #endregion A workflow's direct message

        #region A workflow's channel post

        [TestMethod]
        public void AWorkflowCannotPostInAChannelAsSomeoneUnderTheMinimumAge()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 18 ) )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                var child = scene.AddChatPerson( "Child" );
                scene.SetAge( child, 12 );

                var outcome = scene.SendWorkflowChannelMessage( room, child, "Hello" );

                Assert.AreEqual( "door.target_not_eligible", outcome.Code, "a named sender chat keeps out cannot post through a workflow" );
                Assert.AreEqual( 0, scene.Platform.Posts, "and nothing was posted" );
            }
        }

        [TestMethod]
        public void AWorkflowCannotPostInAChannelAsSomeoneBannedFromIt()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                var active = scene.AddChatPerson( "Active" );
                var inactive = scene.AddChatPerson( "Inactive" );
                var archived = scene.AddChatPerson( "Archived" );
                var member = scene.AddChatPerson( "Member" );

                // The platform posts for someone not in the room, and the projection never reads an
                // inactive or archived row, so only Rock can see the last two bans.
                scene.Fixture.AddMember( room, active, m => m.IsChatBanned = true );
                scene.Fixture.AddMember( room, inactive, m => { m.IsChatBanned = true; m.GroupMemberStatus = GroupMemberStatus.Inactive; } );
                scene.Fixture.AddMember( room, archived, m => { m.IsChatBanned = true; m.IsArchived = true; } );
                scene.Fixture.AddMember( room, member );

                foreach ( var sender in new[] { active, inactive, archived } )
                {
                    var outcome = scene.SendWorkflowChannelMessage( room, sender, "Hello" );

                    Assert.AreEqual( "door.target_not_eligible", outcome.Code, "sender " + sender );
                }

                Assert.AreEqual( 0, scene.Platform.Posts, "and nothing was posted" );

                var allowed = scene.SendWorkflowChannelMessage( room, member, "Hello" );

                Assert.AreEqual( "ok", allowed.Code, allowed.Message );
                Assert.AreEqual( 1, scene.Platform.Posts, "a member with no ban still posts" );
            }
        }

        [TestMethod]
        public void AWorkflowsPostsSayNoKindOfLine()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                scene.Fixture.AddMember( room, ada );

                Assert.AreEqual( "ok", scene.SendWorkflowChannelMessage( room, ada, "Hello" ).Code );
                Assert.AreEqual( "ok", scene.SendWorkflowChannelMessage( room, null, "Notice" ).Code );
                Assert.AreEqual( "ok", scene.SendWorkflowDirectMessage( ada, bo, "Hi" ).Code );

                // A kind names a change in who is in a room or what it is called, which a workflow's
                // message never is, so its line draws as a plain notice.
                Assert.AreEqual( 3, scene.Platform.Lines.Count );
                Assert.IsTrue( scene.Platform.Lines.All( l => l.SystemKind == null ) );
            }
        }

        #endregion A workflow's channel post

        /// <summary>
        /// Rock as it runs with its DisableDistributedLocking setting on: the same services, but
        /// every distributed lock is granted to everyone.
        /// </summary>
        private sealed class RockLockingOff : IServiceProvider, IDisposable
        {
            private readonly RockApp _app = RockApp.Current;

            public RockLockingOff()
            {
                RockApp.Current = new RockApp( this );
            }

            public object GetService( Type serviceType )
            {
                return serviceType == typeof( IDistributedLockProvider ) ? new NoOpDistributedLockProvider() : _app.GetService( serviceType );
            }

            public void Dispose()
            {
                RockApp.Current = _app;
            }
        }

    }
}
