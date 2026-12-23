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
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Jobs;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// Direct messages and workflow posts against a real chat platform: the conversation Rock makes,
    /// on the platform before the door answers, and the message a workflow posts, read back as the
    /// platform stored it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Every other test of these paths stops at a stand-in, which can agree with Rock about a
    ///         call the real platform refuses. These make the real calls: the push the door awaits,
    ///         and the post under the church's sync credential. Each test provisions its own church.
    ///     </para>
    ///     <para>
    ///         They run only when a chat platform is named in the environment, as
    ///         <see cref="LocalChatPlatform"/> describes.
    ///     </para>
    /// </remarks>
    [TestClass]
    [TestCategory( "ChatPlatformEndToEnd" )]
    public class DirectMessageEndToEndTests : DatabaseTestsBase
    {
        #region The door

        [TestMethod]
        public void TheDoorsConversationsAreOnThePlatformWhenItAnswers()
        {
            using ( var scene = new Scene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );

                foreach ( var people in new[] { new[] { bo }, new[] { bo, cy } } )
                {
                    ChatDirectMessageResultBag result;

                    using ( ChatSyncProjectionFixture.InsideRequest() )
                    using ( var rockContext = new RockContext() )
                    {
                        var caller = new PersonService( rockContext ).Get( ada );
                        var context = ChatSessionHelper.BuildSessionContext( caller, scene.Configuration, rockContext );
                        result = ChatDoorHelper.StartDirectMessageAsync( caller, people.Select( scene.Fixture.PrimaryAliasGuid ), context, rockContext )
                            .GetAwaiter().GetResult();
                    }

                    scene.Made( result.ChannelGuid );
                    Assert.AreEqual( "ok", result.Code, result.Message );
                    Assert.IsFalse( result.IsPending, "the push landed within the door's budget" );

                    // Read at once, not waited for: the door's answer is the promise that it is there.
                    var channel = scene.Platform.WaitForChannel( scene.TenantId, result.ChannelGuid.Value, r => true );
                    Assert.IsNotNull( channel, "the conversation is on the platform when the door answers" );
                    Assert.AreEqual( "dm", ( string ) channel["channel_type"] );

                    foreach ( var personId in people.Concat( new[] { ada } ) )
                    {
                        var member = scene.Platform.WaitForMember( scene.TenantId, result.ChannelGuid.Value, scene.Fixture.PrimaryAliasGuid( personId ), r => true );
                        Assert.IsNotNull( member, "every person in it is a member there, person " + personId );
                    }
                }
            }
        }

        /// <summary>
        /// Somebody who has left a conversation in Rock still reads it until chat has taken that in,
        /// so nobody's words go there meanwhile. By the steps the page takes: chat is asked for the
        /// conversation, then Rock's door, and the words go where the door says.
        /// </summary>
        [TestMethod]
        [DataRow( "every push is refused" )]
        [DataRow( "only the leave is slow" )]
        public void ANewMessageIsNeverReadBySomebodyWhoHasJustLeftTheConversation( string platform )
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var ann = scene.AddChatPerson( "Ann" );
                var ben = scene.AddChatPerson( "Ben" );
                var cara = scene.AddChatPerson( "Cara" );
                var room = scene.Start( ann, ben, cara );
                CollectionAssert.AreEquivalent( new[] { ann, ben, cara }, scene.HeldIn( room ), "chat holds all three to begin with" );

                scene.Pushes.Hold( platform == "only the leave is slow" );
                Assert.AreEqual( "ok", scene.Leave( cara, room ).Code );

                var held = scene.NewMessage( ann, ben, "For Ben alone" );
                var inRock = scene.ActiveIn( room );
                var inChat = scene.HeldIn( room );
                var isReadByCara = scene.Read( cara, room ).Contains( "For Ben alone" );
                TestContext.WriteLine( "[held] " + platform
                    + ": Rock holds " + string.Join( ", ", inRock.Select( scene.Name ) )
                    + "; chat holds " + string.Join( ", ", inChat.Select( scene.Name ) )
                    + "; chat named " + ( held.Named.HasValue ? "a conversation" : "none" )
                    + "; the door answered " + held.Door?.Code + " '" + held.Door?.Message + "', the old conversation: " + ( held.Door?.ChannelGuid == room ) + ", pending: " + held.Door?.IsPending
                    + "; posted: " + held.IsPosted
                    + "; Cara reads it: " + isReadByCara );

                CollectionAssert.AreEquivalent( new[] { ann, ben }, inRock, "Rock has taken Cara out" );
                CollectionAssert.AreEquivalent( new[] { ann, ben, cara }, inChat, "and chat has not yet" );
                Assert.IsFalse( isReadByCara, "somebody who has left read words meant for Ben alone" );
                Assert.IsFalse( held.IsPosted, "nothing was sent anywhere" );
                Assert.IsNull( held.Door.ChannelGuid, "the door names no conversation the page could send to" );
                Assert.IsFalse( string.IsNullOrWhiteSpace( held.Door.Message ), "and says why" );

                scene.Pushes.Release();
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.HeldIn( room ).Count == 2, TimeSpan.FromSeconds( 30 ) ), "chat takes Cara out in the end" );

                var sent = scene.NewMessage( ann, ben, "For Ben alone" );
                Assert.IsTrue( sent.IsPosted, "the next try is sent" );
                StringAssert.Contains( scene.Read( ben, room ), "For Ben alone", "in the same conversation, where Ben reads it" );
                Assert.IsFalse( scene.Read( cara, room ).Contains( "For Ben alone" ), "and Cara does not" );
            }
        }

        /// <summary>
        /// Staff or a workflow delete a conversation and the same people write again: nobody reads
        /// the deleted one from then on, whether they were in it to the end or had left, and the new
        /// one is empty and holds only the people who started it.
        /// </summary>
        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void ADeletedConversationIsReadByNobodyAndTheNextOneIsNewAndEmpty( bool isInsideARequest )
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var ann = scene.AddChatPerson( "Ann" );
                var ben = scene.AddChatPerson( "Ben" );
                var dee = scene.AddChatPerson( "Dee" );
                var cara = scene.AddChatPerson( "Cara" );
                var deleted = scene.Start( ann, ben, dee );
                Assert.AreEqual( "ok", scene.Add( ann, deleted, cara ).Code );
                Assert.AreEqual( "ok", scene.Leave( dee, deleted ).Code );
                scene.SettlePushes();
                CollectionAssert.AreEquivalent( new[] { ann, ben, cara }, scene.HeldIn( deleted ), "chat holds the three left to begin with" );
                Assert.IsTrue( scene.Send( ann, deleted, "Said before the zebra" ) );
                StringAssert.Contains( scene.Read( ben, deleted ), "Said before the zebra" );
                StringAssert.Contains( scene.Search( ben, "zebra" ), "Said before the zebra" );

                using ( isInsideARequest ? ChatSyncProjectionFixture.InsideRequest() : null )
                using ( var rockContext = new RockContext() )
                {
                    var service = new GroupService( rockContext );
                    Assert.IsTrue( service.Delete( service.Queryable().Single( g => g.Guid == deleted ) ), "staff may delete the group" );
                    rockContext.SaveChanges();
                }

                scene.SettlePushes();
                foreach ( var person in new[] { ann, ben, dee, cara } )
                {
                    Assert.AreEqual( "authz.not_readable", scene.Read( person, deleted ), scene.Name( person ) + " opens the deleted conversation" );
                    Assert.IsFalse( scene.Search( person, "zebra" ).Contains( "Said before" ), scene.Name( person ) + " finds its words" );
                }

                Assert.IsFalse( scene.Send( ann, deleted, "Into the deleted one" ) );

                var next = scene.Start( ann, ben, dee );
                scene.SettlePushes();
                TestContext.WriteLine( "[held] the same conversation: " + ( next == deleted ) + "; Dee, who had left, reads in it: " + scene.Read( dee, next ).Contains( "zebra" ) );
                Assert.AreNotEqual( deleted, next, "a new conversation" );
                Assert.IsTrue( scene.Send( ann, next, "For the three alone" ) );
                CollectionAssert.AreEquivalent( new[] { ann, ben, dee }, scene.HeldIn( next ) );
                foreach ( var person in new[] { ann, ben, dee } )
                {
                    var read = scene.Read( person, next );
                    StringAssert.Contains( read, "For the three alone" );
                    Assert.IsFalse( read.Contains( "zebra" ), "and nothing said before" );
                    Assert.AreEqual( "authz.not_readable", scene.Read( person, deleted ), "the deleted one stays closed" );
                }

                Assert.AreEqual( "authz.not_readable", scene.Read( cara, next ), "somebody of the deleted conversation alone is not in the new one" );
            }
        }

        /// <summary>
        /// Somebody who blocked a person reads that they did. The person blocked is never told,
        /// neither while somebody who left is still held nor after.
        /// </summary>
        [TestMethod]
        public void OnlyTheOneWhoBlockedReadsOfTheBlockWhenTheyStartANewMessage()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var ann = scene.AddChatPerson( "Ann" );
                var ben = scene.AddChatPerson( "Ben" );
                var cara = scene.AddChatPerson( "Cara" );
                var room = scene.Start( ann, ben, cara );
                scene.Block( ann, ben );

                scene.Pushes.Hold( true );
                Assert.AreEqual( "ok", scene.Leave( cara, room ).Code );
                var whileHeld = scene.NewMessage( ben, ann, "For Ann alone" );
                TestContext.WriteLine( "[held] the one blocked, while Cara is held: " + whileHeld.Door?.Code + " '" + whileHeld.Door?.Message + "'" );
                Assert.IsFalse( whileHeld.IsPosted );
                StringAssert.Contains( whileHeld.Door.Message, "somebody has just left", "chat still holds Cara" );
                Assert.IsFalse( whileHeld.Door.Message.Contains( "block" ), "nobody is told that they were blocked" );

                scene.Pushes.Release();
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.HeldIn( room ).Count == 2, TimeSpan.FromSeconds( 30 ) ), "chat takes Cara out in the end" );

                var blocker = scene.NewMessage( ann, ben, "For Ben alone" );
                TestContext.WriteLine( "[held] the one who blocked: " + blocker.Door?.Code + " '" + blocker.Door?.Message + "'" );
                Assert.IsFalse( blocker.IsPosted );
                Assert.AreEqual( "authz.dm_blocked", blocker.Door.Code );
                StringAssert.StartsWith( blocker.Door.Message, "You blocked this person." );

                var blocked = scene.StartAgain( ben, ann );
                TestContext.WriteLine( "[held] the one blocked, afterwards: " + blocked.Code + " '" + blocked.Message + "'" );
                Assert.IsFalse( ( blocked.Code + blocked.Message ).Contains( "block" ), "nobody is told that they were blocked" );
            }
        }

        /// <summary>
        /// The others write as if somebody has gone once the room says so, so it says so only when
        /// chat no longer lets that person read there, and does say it once chat has taken it in.
        /// </summary>
        [TestMethod]
        [DataRow( "leaves", "only that push is slow" )]
        [DataRow( "leaves", "every push is refused" )]
        [DataRow( "is removed", "only that push is slow" )]
        [DataRow( "is removed", "every push is refused" )]
        public void TheRoomSaysThatSomebodyHasGoneOnlyOnceTheyCanNoLongerReadIt( string how, string platform )
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var ann = scene.AddChatPerson( "Ann" );
                var ben = scene.AddChatPerson( "Ben" );
                var cara = scene.AddChatPerson( "Cara" );
                var dee = scene.AddChatPerson( "Dee" );
                var room = scene.Start( ann, ben, cara, dee );
                scene.SettlePushes();
                CollectionAssert.AreEquivalent( new[] { ann, ben, cara, dee }, scene.HeldIn( room ), "chat holds all four to begin with" );
                var line = how == "leaves"
                    ? scene.Name( cara ) + " left the conversation."
                    : scene.Name( ben ) + " removed " + scene.Name( cara ) + ".";

                scene.Pushes.Hold( platform == "only that push is slow" );
                var gone = how == "leaves" ? scene.Leave( cara, room ) : scene.Remove( ben, room, cara );
                Assert.AreEqual( "ok", gone.Code, gone.Message );
                Assert.IsTrue( gone.IsPending, "chat has not taken it" );

                var isSaid = scene.Read( ann, room ).Contains( line );
                var isSent = scene.Send( ann, room, "Now that Cara has gone" );
                var isReadByCara = scene.Read( cara, room ).Contains( "Now that Cara has gone" );
                TestContext.WriteLine( "[held] Cara " + how + ", " + platform
                    + ": chat holds " + string.Join( ", ", scene.HeldIn( room ).Select( scene.Name ) )
                    + "; Ann reads '" + line + "': " + isSaid
                    + "; Ann then writes: " + isSent
                    + "; Cara reads that: " + isReadByCara );
                Assert.IsFalse( isSaid, "the room says that somebody has gone who still reads it" );

                scene.Pushes.Release();
                Assert.IsTrue( SpinWait.SpinUntil( () => scene.Read( ann, room ).Contains( line ), TimeSpan.FromSeconds( 30 ) ), "the room says it in the end" );
                CollectionAssert.AreEquivalent( new[] { ann, ben, dee }, scene.HeldIn( room ), "and by then Cara is out" );

                Assert.AreEqual( "ok", scene.Rename( ann, room, "Trip" ).Code );
                scene.SettlePushes();
                Assert.AreEqual( 1, Regex.Matches( scene.Read( ann, room ), Regex.Escape( "\"body\": \"" + line ) ).Count, "and says it once" );
            }
        }

        /// <summary>
        /// Chat answers that it took a push it passed over for a newer reading, as after Rock's
        /// database clock went back. The person still reads the room then.
        /// </summary>
        [TestMethod]
        public void TheRoomDoesNotSayThatSomebodyHasGoneWhoseRemovalWasPassedOver()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var ann = scene.AddChatPerson( "Ann" );
                var ben = scene.AddChatPerson( "Ben" );
                var cara = scene.AddChatPerson( "Cara" );
                var room = scene.Start( ann, ben, cara );
                scene.SettlePushes();

                var ahead = scene.Fixture.ProjectChanges( new ChatPlatformSyncHelper.ImmediateChanges { MemberKeys = { (room, cara) } } );
                ahead.ReadAtUtc = ahead.ReadAtUtc.AddSeconds( 30 );
                using ( var client = new ChatPlatformSyncHelper.PlatformClient( scene.Configuration ) )
                {
                    Assert.AreEqual( ChatPlatformSyncHelper.PushOutcome.Applied, client.PushAsync( ahead, CancellationToken.None ).GetAwaiter().GetResult() );
                }

                Assert.AreEqual( "ok", scene.Leave( cara, room ).Code );
                CollectionAssert.Contains( scene.HeldIn( room ), cara, "chat passed the removal over" );
                Assert.IsFalse( scene.Read( ann, room ).Contains( scene.Name( cara ) + " left the conversation." ), "the room says that somebody has gone who still reads it" );
            }
        }

        #endregion The door

        #region The membership doors

        [TestMethod]
        public void AJoinThroughTheDoorIsOnThePlatformWithItsLineWhenItAnswers()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var ada = scene.AddChatPerson( "Ada" );
                var pip = scene.AddChatPerson( "Pip" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Push( room, pip );
                Assert.IsNotNull( scene.Platform.WaitForChannel( scene.TenantId, room, r => r != null ), "the room is on the platform" );

                var result = scene.Join( ada, room );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.IsFalse( result.IsPending, "the push landed within the door's budget" );

                // Read at once, not waited for: the door's answer is the promise that it is there.
                var member = scene.Platform.WaitForMember( scene.TenantId, room, scene.Fixture.PrimaryAliasGuid( ada ), r => true );
                Assert.IsNotNull( member, "the person is a member on the platform when the door answers" );
                Assert.IsTrue( member["absent_since"].Type == Newtonsoft.Json.Linq.JTokenType.Null );

                var name = new PersonService( new RockContext() ).Get( ada ).FullName;
                var line = scene.Platform.WaitForSystemLine( scene.TenantId, room, name + " joined the channel." );
                Assert.IsNotNull( line, "the join line is in the room" );
                Assert.IsTrue( line["person_alias_guid"].Type == Newtonsoft.Json.Linq.JTokenType.Null || ( Guid ) line["person_alias_guid"] == Rock.SystemGuid.Person.CHAT_SYSTEM_AUTHOR.AsGuid(),
                    "under nobody but chat itself" );

                // How long a person waits on a join: twenty more, each after a leave, timed from
                // the call to its answer, the awaited push and the line included.
                var elapsed = new List<double>();
                var pending = 0;
                for ( var i = 0; i < 20; i++ )
                {
                    Assert.AreEqual( "ok", scene.Leave( ada, room ).Code );

                    var stopwatch = Stopwatch.StartNew();
                    var again = scene.Join( ada, room );
                    elapsed.Add( stopwatch.Elapsed.TotalMilliseconds );

                    Assert.AreEqual( "ok", again.Code, again.Message );
                    pending += again.IsPending ? 1 : 0;
                }

                elapsed.Sort();
                TestContext.WriteLine( string.Join( Environment.NewLine,
                    $"joins timed: {elapsed.Count}, from the call to its answer, the awaited push and the line included; pending: {pending}",
                    $"p50 ms: {Percentile( elapsed, 0.50 ).ToString( "F1", CultureInfo.InvariantCulture )}",
                    $"p95 ms: {Percentile( elapsed, 0.95 ).ToString( "F1", CultureInfo.InvariantCulture )}",
                    $"max ms: {elapsed.Last().ToString( "F1", CultureInfo.InvariantCulture )}" ) );
            }
        }

        [TestMethod]
        public void AGroupConversationsNewNameIsOnThePlatformWhenTheDoorAnswers()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var group = scene.Start( ada, bo, cy );

                var result = scene.Rename( bo, group, "Trip planning" );

                Assert.AreEqual( "ok", result.Code, result.Message );
                var channel = scene.Platform.WaitForChannel( scene.TenantId, group, r => true );
                Assert.AreEqual( "Trip planning", ( string ) channel["name"], "the name is on the platform when the door answers" );
            }
        }

        [TestMethod]
        public void RemovingTheLastLeaderWithAReplacementLeavesTheRoomLedOnThePlatformWhenTheDoorAnswers()
        {
            using ( var scene = new Scene() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid(), admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Pastor", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Push( room, ada, m => m.GroupRoleId = leader );
                scene.Push( room, bo );
                Assert.IsNotNull( scene.Platform.WaitForMember( scene.TenantId, room, scene.Fixture.PrimaryAliasGuid( ada ), r => r != null && ( bool? ) r["is_leader"] == true ),
                    "the room's one leader is on the platform before the removal" );

                var result = scene.Remove( admin, room, ada, bo );

                Assert.AreEqual( "ok", result.Code, result.Message );
                Assert.IsFalse( result.IsPending, "the push landed within the door's budget" );

                // Read at once, not waited for: the door's answer is the promise that it is there.
                var removed = scene.Platform.WaitForMember( scene.TenantId, room, scene.Fixture.PrimaryAliasGuid( ada ), r => true );
                Assert.IsTrue( removed == null || removed["absent_since"].Type != Newtonsoft.Json.Linq.JTokenType.Null,
                    "the leader removed is gone from the room on the platform" );

                var next = scene.Platform.WaitForMember( scene.TenantId, room, scene.Fixture.PrimaryAliasGuid( bo ), r => true );
                Assert.IsNotNull( next, "the person named to lead next is still in the room" );
                Assert.IsTrue( next["absent_since"].Type == Newtonsoft.Json.Linq.JTokenType.Null );
                Assert.AreEqual( true, ( bool ) next["is_leader"], "the platform has the room led by the person named, in the same push as the removal" );
            }
        }

        [TestMethod]
        public void EachDoorsLineCarriesItsKindOnThePlatform()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var cy = scene.AddChatPerson( "Cy" );
                var dee = scene.AddChatPerson( "Dee" );
                var eve = scene.AddChatPerson( "Eve" );
                var pip = scene.AddChatPerson( "Pip" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                scene.Push( room, pip );
                Assert.IsNotNull( scene.Platform.WaitForChannel( scene.TenantId, room, r => r != null ), "the room is on the platform" );
                var group = scene.Start( ada, bo, cy, dee );

                Assert.IsTrue( scene.Rights( bo, group ).CanRename, "the screen offers the rename the door then makes" );

                Assert.AreEqual( "ok", scene.Join( ada, room ).Code );
                Assert.AreEqual( "ok", scene.Add( ada, group, eve ).Code );
                Assert.AreEqual( "ok", scene.Leave( dee, group ).Code );
                Assert.AreEqual( "ok", scene.Remove( ada, group, eve ).Code );
                Assert.AreEqual( "ok", scene.Rename( bo, group, "Trip" ).Code );
                Assert.AreEqual( "ok", scene.Rename( bo, group, " " ).Code );

                // Each line as the platform stored it: the kind the door sent, taken by the real call.
                var expected = new[]
                {
                    (room, $"{scene.Name( ada )} joined the channel.", "joined"),
                    (group, $"{scene.Name( ada )} added {scene.Name( eve )}.", "added"),
                    (group, $"{scene.Name( dee )} left the conversation.", "left"),
                    (group, $"{scene.Name( ada )} removed {scene.Name( eve )}.", "removed"),
                    (group, $"{scene.Name( bo )} named the conversation Trip.", "renamed"),
                    (group, $"{scene.Name( bo )} removed the conversation's name.", "renamed")
                };

                foreach ( var (channel, body, kind) in expected )
                {
                    var line = scene.Platform.WaitForSystemLine( scene.TenantId, channel, body );
                    Assert.IsNotNull( line, "the line is in the room: " + body );
                    Assert.AreEqual( kind, ( string ) line["system_kind"], body );
                }

                // A workflow's notice names no kind, and the platform stores none.
                var notice = ChatDoorHelper.SendWorkflowChannelMessage( room, null, "The service starts at ten", scene.Configuration );
                Assert.AreEqual( "ok", notice.Code, notice.Message );
                Assert.AreEqual( Newtonsoft.Json.Linq.JTokenType.Null, scene.Platform.WaitForSystemLine( scene.TenantId, room, "The service starts at ten" )["system_kind"].Type );
            }
        }

        #endregion The membership doors

        #region Workflow posts

        [TestMethod]
        public void AWorkflowsDirectMessageEnrolsARecipientWhoNeverOpenedChatAndPostsAsTheSender()
        {
            using ( var scene = new Scene() )
            {
                var sender = scene.Fixture.AddPerson( "Sender" );
                var recipient = scene.Fixture.AddPerson( "Recipient" );

                var outcome = ChatDoorHelper.SendWorkflowDirectMessage( sender, recipient, "Welcome to the church", scene.Configuration );
                scene.Made( outcome.ChannelGuid );

                Assert.AreEqual( "ok", outcome.Code, outcome.Message );
                var message = scene.Platform.ReadMessage( scene.TenantId, outcome.MessageId.Value );
                Assert.IsNotNull( message, "the message the platform answered with is stored" );
                Assert.AreEqual( "text", ( string ) message["message_type"], "a message under a person's name is an ordinary message" );
                Assert.AreEqual( outcome.ChannelGuid.Value, ( Guid ) message["channel_id"] );
                Assert.AreEqual( scene.Fixture.PrimaryAliasGuid( sender ), ( Guid ) message["person_alias_guid"] );
                Assert.AreEqual( "Welcome to the church", ( string ) message["body"] );
                Assert.IsNotNull( scene.Platform.WaitForMember( scene.TenantId, outcome.ChannelGuid.Value, scene.Fixture.PrimaryAliasGuid( recipient ), r => r != null ),
                    "the recipient, enrolled on the way, is in the conversation" );
            }
        }

        [TestMethod]
        public void AWorkflowsChannelPostIsASystemLineWithNoSenderAndAnOrdinaryMessageWithOne()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Workflow room", g => g.IsChatChannelPublicOverride = false );
                var member = scene.Fixture.AddPerson( "Member" );

                // The room reaches the platform the ordinary way, through a save inside a request.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var group = new GroupService( rockContext ).Queryable( "GroupType" ).Single( g => g.Guid == room );
                    new GroupMemberService( rockContext ).Add( new GroupMember
                    {
                        GroupId = group.Id,
                        GroupTypeId = group.GroupTypeId,
                        PersonId = member,
                        GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                        GroupMemberStatus = GroupMemberStatus.Active
                    } );
                    rockContext.SaveChanges();
                    ChatPlatformSyncHelper.FlushAsync( rockContext ).GetAwaiter().GetResult();
                }

                Assert.IsNotNull( scene.Platform.WaitForChannel( scene.TenantId, room, r => r != null ), "the room is on the platform" );

                var line = ChatDoorHelper.SendWorkflowChannelMessage( room, null, "The service starts at ten", scene.Configuration );
                Assert.AreEqual( "ok", line.Code, line.Message );
                Assert.AreEqual( "system", ( string ) scene.Platform.ReadMessage( scene.TenantId, line.MessageId.Value )["message_type"] );

                // A staff member who is not in the room and has never opened chat.
                var staff = scene.Fixture.AddPerson( "Staff" );
                var post = ChatDoorHelper.SendWorkflowChannelMessage( room, staff, "Reminder from the office", scene.Configuration );
                Assert.AreEqual( "ok", post.Code, post.Message );

                var stored = scene.Platform.ReadMessage( scene.TenantId, post.MessageId.Value );
                Assert.AreEqual( "text", ( string ) stored["message_type"] );
                Assert.AreEqual( scene.Fixture.PrimaryAliasGuid( staff ), ( Guid ) stored["person_alias_guid"] );
            }
        }

        [TestMethod]
        public void AWorkflowPostToAGroupThePlatformHasNeverSeenIsRefusedWithItsCode()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );

                // Made outside a request, so no push carried it.
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Never synced room" );

                var outcome = ChatDoorHelper.SendWorkflowChannelMessage( room, null, "Anyone there?", scene.Configuration );

                Assert.AreEqual( "rpc.channel_not_found", outcome.Code );
                Assert.IsFalse( string.IsNullOrWhiteSpace( outcome.Message ), "with the platform's sentence for the workflow log" );
                Assert.IsNull( outcome.MessageId );
            }
        }

        /// <summary>
        /// A workflow's post under a person's name is held to the words chat allows, as the
        /// person's own message would be, so a workflow is no way around them. A system line has
        /// no sender and is the church's own words, so it is not held to them.
        /// </summary>
        [TestMethod]
        public void AWorkflowPostUnderAPersonWithAWordChatDoesNotAllowIsRefusedAndNothingIsPosted()
        {
            using ( var scene = new Scene() )
            {
                scene.Platform.AddSystemAuthor( scene.TenantId );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Word room", g => g.IsChatChannelPublicOverride = false );
                var member = scene.Fixture.AddPerson( "Member" );

                // The room reaches the platform the ordinary way, through a save inside a request.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var group = new GroupService( rockContext ).Queryable( "GroupType" ).Single( g => g.Guid == room );
                    new GroupMemberService( rockContext ).Add( new GroupMember
                    {
                        GroupId = group.Id,
                        GroupTypeId = group.GroupTypeId,
                        PersonId = member,
                        GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                        GroupMemberStatus = GroupMemberStatus.Active
                    } );
                    rockContext.SaveChanges();
                    ChatPlatformSyncHelper.FlushAsync( rockContext ).GetAwaiter().GetResult();
                }

                Assert.IsNotNull( scene.Platform.WaitForChannel( scene.TenantId, room, r => r != null ), "the room is on the platform" );

                // A word on the platform's message list, which every route refuses.
                const string body = "Reminder: this shit starts at ten";
                var staff = scene.Fixture.AddPerson( "Staff" );
                var post = ChatDoorHelper.SendWorkflowChannelMessage( room, staff, body, scene.Configuration );

                Assert.AreEqual( "rpc.word_not_allowed", post.Code, post.Message );
                Assert.IsFalse( string.IsNullOrWhiteSpace( post.Message ), "with the platform's sentence for the workflow log" );
                Assert.IsFalse( post.Message.Contains( "shit" ), "the sentence never names the word" );
                Assert.IsNull( post.MessageId );
                Assert.AreEqual( 0, scene.Platform.WaitForMessageCount( scene.TenantId, room, n => n == 0 ), "nothing was posted" );

                var line = ChatDoorHelper.SendWorkflowChannelMessage( room, null, body, scene.Configuration );
                Assert.AreEqual( "ok", line.Code, line.Message );
                Assert.AreEqual( "system", ( string ) scene.Platform.ReadMessage( scene.TenantId, line.MessageId.Value )["message_type"] );
            }
        }

        #endregion Workflow posts

        #region Person merge

        [TestMethod]
        public void APersonMergeLeavesEachConversationItsOwnHistoryAndKeepsTheBan()
        {
            using ( var scene = new Scene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var lou = scene.AddChatPerson( "Lou" );
                var cal = scene.AddChatPerson( "Cal" );
                var adaAlias = scene.Fixture.PrimaryAliasGuid( ada );
                var louAlias = scene.Fixture.PrimaryAliasGuid( lou );

                // A room Lou is banned from and Ada is not, both members.
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Merge room" );
                scene.Push( room, ada );
                scene.Push( room, lou, m => m.IsChatBanned = true );

                // One message in each of Cal's conversations with the two.
                var withLou = scene.Start( cal, lou );
                var withAda = scene.Start( cal, ada );
                var first = ChatDoorHelper.SendWorkflowDirectMessage( lou, cal, "Before the merge, from Lou", scene.Configuration );
                var second = ChatDoorHelper.SendWorkflowDirectMessage( ada, cal, "Before the merge, from Ada", scene.Configuration );
                Assert.AreEqual( withLou, first.ChannelGuid, "the workflow reused Lou's conversation" );
                Assert.AreEqual( withAda, second.ChannelGuid, "and Ada's" );

                // The Person Merge block's path, then the full sync that restates the church.
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransaction( () =>
                    {
                        rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", lou, ada );
                        ChatPlatformSyncHelper.RecordPersonMerge( rockContext, ada );
                    } );
                }

                using ( var rockContext = new RockContext() )
                {
                    var run = ChatPlatformSync.Run( rockContext, scene.Configuration, true );
                    Assert.IsFalse( run.IsFailure, run.Message );
                }

                foreach ( var conversation in new[] { withLou, withAda } )
                {
                    Assert.AreEqual( 1, scene.Platform.WaitForMessageCount( scene.TenantId, conversation, n => n == 1 ), "each conversation keeps its own message" );
                    Assert.IsNotNull( scene.Platform.WaitForMember( scene.TenantId, conversation, adaAlias, r => r != null && r["absent_since"].Type == Newtonsoft.Json.Linq.JTokenType.Null ),
                        "and Ada is in both" );
                }

                var member = scene.Platform.WaitForMember( scene.TenantId, room, adaAlias, r => r != null && ( bool ) r["is_banned"] );
                Assert.IsNotNull( member, "the one membership left in the room carries the ban Lou held" );
                Assert.IsNotNull( scene.Platform.WaitForMember( scene.TenantId, room, louAlias, r => r != null && r["absent_since"].Type != Newtonsoft.Json.Linq.JTokenType.Null ),
                    "and Lou's old membership is gone" );

                var stamp = scene.Platform.ReadMessage( scene.TenantId, first.MessageId.Value );
                Assert.AreEqual( louAlias, ( Guid ) stamp["person_alias_guid"], "Lou's message keeps the alias it was written under" );
                Assert.IsNotNull( scene.Platform.WaitForAlias( scene.TenantId, louAlias, r => r != null && ( Guid ) r["primary_person_alias_guid"] == adaAlias ),
                    "and that alias now names Ada, so the message reads as hers" );
            }
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void AfterAMergeAMessageGoesToTheConversationWrittenInLast( bool isNewerLast )
        {
            using ( var scene = new Scene() )
            {
                var ben = scene.AddChatPerson( "Ben" );
                var formerAnn = scene.AddChatPerson( "Ann" );
                var ann = scene.AddChatPerson( "Ann" );
                var older = scene.Start( ben, formerAnn );
                var newer = scene.Start( ben, ann );
                foreach ( var other in isNewerLast ? new[] { formerAnn, ann } : new[] { ann, formerAnn } )
                {
                    Assert.AreEqual( "ok", ChatDoorHelper.SendWorkflowDirectMessage( ben, other, "Before the merge", scene.Configuration ).Code );
                }

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransaction( () =>
                    {
                        rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", formerAnn, ann );
                        ChatPlatformSyncHelper.RecordPersonMerge( rockContext, ann );
                    } );
                    Assert.AreEqual( ChatPlatformSyncHelper.PushOutcome.Applied, ChatPlatformSyncHelper.FlushAsync( rockContext, TimeSpan.FromSeconds( 20 ) ).GetAwaiter().GetResult() );
                }

                var writtenInLast = isNewerLast ? newer : older;
                Assert.AreEqual( writtenInLast, scene.Start( ben, ann ), "New message" );

                var sent = ChatDoorHelper.SendWorkflowDirectMessage( ben, ann, "After the merge", scene.Configuration );
                Assert.AreEqual( "ok", sent.Code, sent.Message );
                Assert.AreEqual( writtenInLast, sent.ChannelGuid, "a workflow's message" );
            }
        }

        #endregion Person merge

        #region Support

        /// <summary>
        /// The nearest-rank percentile of values already sorted.
        /// </summary>
        private static double Percentile( IList<double> sorted, double fraction )
        {
            var rank = ( int ) Math.Ceiling( fraction * sorted.Count );

            return sorted[Math.Max( 0, rank - 1 )];
        }

        /// <summary>
        /// A church provisioned on the platform, its settings stored in Rock, a public lobby that
        /// enrols people, and the immediate sync sending to the real platform.
        /// </summary>
        private sealed class Scene : IDisposable
        {
            private readonly ChatPlatformSyncHelper.ImmediateSyncOverride _override;

            private readonly Guid _lobby;

            private readonly List<Guid> _made = new List<Guid>();

            public Scene()
            {
                Platform = LocalChatPlatform.FromEnvironment();
                Fixture = new ChatSyncProjectionFixture();
                Configuration = Platform.ProvisionChurch();
                Fixture.StoreConfiguration( Configuration );
                Fixture.EnsureChatPeopleGroup();
                _override = ChatPlatformSyncHelper.OverrideImmediateSync( Pushes );
                _lobby = Fixture.AddChannel( Fixture.SharedGroupTypeId, "Lobby" );
            }

            public LocalChatPlatform Platform { get; }

            public ChatSyncProjectionFixture Fixture { get; }

            public ChatPlatformConfiguration Configuration { get; }

            public Guid TenantId => Configuration.TenantId.Value;

            /// <summary>
            /// The way to the platform, on which Rock's pushes can be held back.
            /// </summary>
            public HeldPushes Pushes { get; } = new HeldPushes();

            /// <summary>
            /// Waits until no push that has begun is still on its way, so the next one is the next
            /// save's.
            /// </summary>
            public void SettlePushes()
            {
                Assert.IsTrue( _override.WaitForPushes( TimeSpan.FromSeconds( 30 ) ), "a push was still running when its wait ran out" );
            }

            /// <summary>
            /// The people Rock has in a group now.
            /// </summary>
            public List<int> ActiveIn( Guid groupGuid )
            {
                using ( var rockContext = new RockContext() )
                {
                    return new GroupMemberService( rockContext ).Queryable()
                        .Where( m => m.Group.Guid == groupGuid && m.GroupMemberStatus == GroupMemberStatus.Active )
                        .Select( m => m.PersonId )
                        .ToList();
                }
            }

            /// <summary>
            /// The people the platform has in a room now.
            /// </summary>
            public List<int> HeldIn( Guid channelGuid )
            {
                var aliases = Platform.LiveMembers( TenantId, channelGuid );

                using ( var rockContext = new RockContext() )
                {
                    return new PersonAliasService( rockContext ).Queryable()
                        .Where( a => aliases.Contains( a.Guid ) )
                        .Select( a => a.PersonId )
                        .ToList();
                }
            }

            /// <summary>
            /// Writes to one person as the page's New message does: in the conversation the platform
            /// names, or else in the one Rock's door answers with.
            /// </summary>
            public (Guid? Named, ChatDirectMessageResultBag Door, bool IsPosted) NewMessage( int callerId, int otherId, string body )
            {
                var other = Fixture.PrimaryAliasGuid( otherId );
                var found = Call( callerId, "chat_find_dm", new JObject { ["p_person_alias_guids"] = new JArray( other.ToString() ) } );
                Assert.IsTrue( found.IsOk, "the platform did not answer which conversation: " + found.Code );

                var named = ( ( string ) found.Value["channel_id"] ).AsGuidOrNull();
                var door = named.HasValue
                    ? null
                    : AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.StartDirectMessageAsync( caller, new[] { other }, context, rockContext ) );
                Made( door?.ChannelGuid );

                var channelGuid = named ?? door.ChannelGuid;
                var isPosted = channelGuid.HasValue
                    && Call( callerId, "chat_send_message", new JObject { ["p_channel_id"] = channelGuid.ToString(), ["p_body"] = body } ).IsOk;

                return (named, door, isPosted);
            }

            /// <summary>
            /// Rock's door alone, asked for a conversation that is already there.
            /// </summary>
            public ChatDirectMessageResultBag StartAgain( int callerId, int otherId )
            {
                return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.StartDirectMessageAsync( caller, new[] { Fixture.PrimaryAliasGuid( otherId ) }, context, rockContext ) );
            }

            /// <summary>
            /// Writes into a room that is open on the page.
            /// </summary>
            public bool Send( int personId, Guid channelGuid, string body )
            {
                return Call( personId, "chat_send_message", new JObject { ["p_channel_id"] = channelGuid.ToString(), ["p_body"] = body } ).IsOk;
            }

            /// <summary>
            /// Blocks a person, as the page does.
            /// </summary>
            public void Block( int personId, int otherId )
            {
                var answer = Call( personId, "chat_block_person", new JObject { ["p_person_alias_guid"] = Fixture.PrimaryAliasGuid( otherId ).ToString() } );
                Assert.IsTrue( answer.IsOk, "the platform did not take the block: " + answer.Code );
            }

            /// <summary>
            /// What the platform answers a person who opens a room: its messages, or its refusal.
            /// </summary>
            public string Read( int personId, Guid channelGuid )
            {
                var answer = Call( personId, "chat_get_history", new JObject { ["p_channel_id"] = channelGuid.ToString() } );

                return answer.IsOk ? answer.Value.ToString() : answer.Code;
            }

            /// <summary>
            /// What the platform finds for a person who searches all their messages.
            /// </summary>
            public string Search( int personId, string words )
            {
                var answer = Call( personId, "chat_search_messages", new JObject { ["p_query"] = words } );
                Assert.IsTrue( answer.IsOk, "the platform did not search: " + answer.Code );

                return answer.Value.ToString();
            }

            private ChatPersonAnswer Call( int personId, string name, JObject arguments )
            {
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( personId );

                    return ChatPlatformSyncHelper.PersonClient().CallAsync( person, name, arguments, CancellationToken.None, false ).GetAwaiter().GetResult();
                }
            }

            /// <summary>
            /// A person enrolled in chat through the lobby, with Open DM on so any of them can be
            /// put in a conversation.
            /// </summary>
            public int AddChatPerson( string lastName )
            {
                var personId = Fixture.AddPerson( lastName );
                Fixture.AddMember( _lobby, personId );

                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [IsChatOpenDirectMessageAllowed] = 1 WHERE [Id] = @p0", personId );
                }

                return personId;
            }

            /// <summary>
            /// Puts a person in a room inside a request and waits for the push, so the room is on
            /// the platform the ordinary way.
            /// </summary>
            public void Push( Guid groupGuid, int personId, Action<GroupMember> edit = null )
            {
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var group = new GroupService( rockContext ).Queryable( "GroupType" ).Single( g => g.Guid == groupGuid );
                    var member = new GroupMember
                    {
                        GroupId = group.Id,
                        GroupTypeId = group.GroupTypeId,
                        PersonId = personId,
                        GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                        GroupMemberStatus = GroupMemberStatus.Active
                    };
                    edit?.Invoke( member );
                    new GroupMemberService( rockContext ).Add( member );
                    rockContext.SaveChanges();
                    ChatPlatformSyncHelper.FlushAsync( rockContext ).GetAwaiter().GetResult();
                }
            }

            /// <summary>
            /// Starts a group conversation through its door and answers its Guid.
            /// </summary>
            public Guid Start( int callerId, params int[] others )
            {
                var result = AsCaller( callerId, ( caller, context, rockContext ) =>
                    ChatDoorHelper.StartDirectMessageAsync( caller, others.Select( Fixture.PrimaryAliasGuid ), context, rockContext ) );
                Made( result.ChannelGuid );
                Assert.AreEqual( "ok", result.Code, result.Message );

                return result.ChannelGuid.Value;
            }

            public ChatMembershipResultBag Join( int callerId, Guid channelGuid )
            {
                return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.JoinChannelAsync( caller, channelGuid, context, rockContext ) );
            }

            public ChatMembershipResultBag Leave( int callerId, Guid channelGuid )
            {
                return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.LeaveChannelAsync( caller, channelGuid, context, rockContext ) );
            }

            public ChatMembershipResultBag Remove( int callerId, Guid channelGuid, int personId, int? replacementPersonId = null )
            {
                var replacement = replacementPersonId.HasValue ? Fixture.PrimaryAliasGuid( replacementPersonId.Value ) : ( Guid? ) null;

                return AsCaller( callerId, ( caller, context, rockContext ) =>
                    ChatDoorHelper.RemoveMemberAsync( caller, channelGuid, Fixture.PrimaryAliasGuid( personId ), replacement, context, rockContext ) );
            }

            public ChatMembershipResultBag Add( int callerId, Guid channelGuid, params int[] personIds )
            {
                return AsCaller( callerId, ( caller, context, rockContext ) =>
                    ChatDoorHelper.AddMembersAsync( caller, channelGuid, personIds.Select( Fixture.PrimaryAliasGuid ), context, rockContext ) );
            }

            public ChatMemberRightsBag Rights( int callerId, Guid channelGuid )
            {
                return AsCaller( callerId, ( caller, context, rockContext ) =>
                    System.Threading.Tasks.Task.FromResult( ChatDoorHelper.GetMemberRights( caller, channelGuid, context, rockContext ) ) );
            }

            public string Name( int personId )
            {
                using ( var rockContext = new RockContext() )
                {
                    return new PersonService( rockContext ).Get( personId ).FullName;
                }
            }

            public ChatMembershipResultBag Rename( int callerId, Guid channelGuid, string name )
            {
                return AsCaller( callerId, ( caller, context, rockContext ) => ChatDoorHelper.RenameConversationAsync( caller, channelGuid, name, context, rockContext ) );
            }

            /// <summary>
            /// Runs a door as the caller inside a request of its own, as the block does.
            /// </summary>
            private T AsCaller<T>( int callerId, Func<Person, ChatSessionContext, RockContext, System.Threading.Tasks.Task<T>> door )
            {
                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    var caller = new PersonService( rockContext ).Get( callerId );
                    var context = ChatSessionHelper.BuildSessionContext( caller, Configuration, rockContext );

                    return door( caller, context, rockContext ).GetAwaiter().GetResult();
                }
            }

            public void Made( Guid? channelGuid )
            {
                if ( channelGuid.HasValue )
                {
                    _made.Add( channelGuid.Value );
                }
            }

            public void Dispose()
            {
                _override.Dispose();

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
        /// Sends every request on to the real platform, but for the pushes held back: every one
        /// refused as by a platform out of reach, or the next one alone kept waiting while others pass.
        /// </summary>
        private sealed class HeldPushes : DelegatingHandler
        {
            private TaskCompletionSource<bool> _release;

            private bool _isOnlyTheNext;

            private int _held;

            public HeldPushes()
                : base( new HttpClientHandler() )
            {
            }

            public void Hold( bool isOnlyTheNext )
            {
                _isOnlyTheNext = isOnlyTheNext;
                _held = 0;
                Volatile.Write( ref _release, new TaskCompletionSource<bool>() );
            }

            public void Release()
            {
                Interlocked.Exchange( ref _release, null )?.TrySetResult( true );
            }

            protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var release = Volatile.Read( ref _release );
                if ( release != null && request.RequestUri.AbsolutePath == "/rest/v1/rpc/sync_push" )
                {
                    if ( !_isOnlyTheNext )
                    {
                        return new HttpResponseMessage( HttpStatusCode.ServiceUnavailable ) { Content = new StringContent( string.Empty ) };
                    }

                    if ( Interlocked.Increment( ref _held ) == 1 )
                    {
                        await Task.WhenAny( release.Task, Task.Delay( Timeout.Infinite, cancellationToken ) );
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                }

                return await base.SendAsync( request, cancellationToken );
            }
        }

        #endregion Support
    }
}
