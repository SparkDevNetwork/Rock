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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;
using Rock.Workflow;
using Rock.Workflow.Action.Communications;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Workflow
{
    /// <summary>
    /// The workflow actions that post a chat message: what reaches the room when the message is
    /// typed into the action and when it is taken from a workflow attribute.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Text typed into the action is the administrator's own template, so its Lava runs. An
    ///         attribute's value can hold text from outside the church, such as a GitHub title or a
    ///         chat message, so it is posted exactly as it is held and never run: a filter needs no
    ///         command to read any person's record or make a login token, and the result would be
    ///         shown to everyone in the room.
    ///     </para>
    ///     <para>
    ///         Each test builds a workflow type of the action and a last step, and runs the action the way
    ///         the workflow engine does, or the whole workflow through the engine, against a stand-in
    ///         for the chat platform that records every line.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class ChatPlatformMessageSendTests : DatabaseTestsBase
    {
        #region Constants

        /// <summary>
        /// Lava a member might paste into chat: an output tag, commands, a shortcode and a raw block.
        /// Run, the first part would read "LAVA RAN" and the execute block would print "ran".
        /// </summary>
        private const string PastedLava = "{{ 'Lava ran' | Upcase }} {% execute %}return \"ran\";{% endexecute %} {% sql %}SELECT 1{% endsql %} {[ panel ]}{[ endpanel ]} {% raw %}x{% endraw %}";

        private const string MessageAttributeKey = "Message";

        #endregion Constants

        #region A channel post

        [TestMethod]
        public void AChannelPostFromAnAttributeIsItsValueAsWrittenAndNeverRun()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                var action = MessageAction<ChatPlatformChannelMessageSend>( new Dictionary<string, string> { ["Channel"] = room.ToString() }, fromAttribute: true );

                var body = Run( scene, action, PastedLava );

                Assert.AreEqual( PastedLava, body );
            }
        }

        [TestMethod]
        public void AChannelPostTypedIntoTheActionRunsItsLavaAndWritesAnAttributeItReadsAsWritten()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                var typed = "{{ 'Typed' | Upcase }}: {{ Workflow | Attribute:'" + MessageAttributeKey + "' }}";
                var action = MessageAction<ChatPlatformChannelMessageSend>( new Dictionary<string, string> { ["Channel"] = room.ToString() }, fromAttribute: false, typed: typed );

                var body = Run( scene, action, PastedLava );

                Assert.AreEqual( "TYPED: " + PastedLava, body );
            }
        }

        #endregion A channel post

        #region A direct message

        [TestMethod]
        public void ADirectMessageFromAnAttributeIsItsValueAsWrittenAndNeverRun()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var action = DirectMessageAction( scene, fromAttribute: true );

                var body = Run( scene, action, PastedLava );

                Assert.AreEqual( PastedLava, body );
            }
        }

        [TestMethod]
        public void ADirectMessageTypedIntoTheActionRunsItsLavaAndWritesAnAttributeItReadsAsWritten()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var typed = "{{ 'Typed' | Upcase }}: {{ Workflow | Attribute:'" + MessageAttributeKey + "' }}";
                var action = DirectMessageAction( scene, fromAttribute: false, typed: typed );

                var body = Run( scene, action, PastedLava );

                Assert.AreEqual( "TYPED: " + PastedLava, body );
            }
        }

        #endregion A direct message

        #region A message that cannot be posted

        /// <summary>
        /// Refused for good, a post is not tried again: the workflow's log says why and the rest of
        /// the workflow runs, as after a text message that could not be sent.
        /// </summary>
        [TestMethod]
        [DataRow( "authz.sender_not_allowed", "Only leaders can post here." )]
        [DataRow( "rpc.bad_body", "This message is too long." )]
        [DataRow( "rpc.channel_not_found", "This channel could not be found." )]
        public void ALastingRefusalIsLoggedAndTheWorkflowGoesOn( string code, string sentence )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                scene.Platform.PostRefusal = (code, sentence);
                var workflow = Start( rockContext, ChannelAction( Guid.NewGuid() ), "Hello" );

                AssertWentOn( rockContext, workflow, code );
                StringAssert.Contains( LogOf( workflow ), sentence );
            }
        }

        /// <summary>
        /// Refused by a platform that is out of reach, not ready or asks to wait, the same post is
        /// made the next time the workflow runs, and what comes after it waits.
        /// </summary>
        [TestMethod]
        [DataRow( null )]
        [DataRow( "rpc.system_author_missing" )]
        [DataRow( "rpc.rate_limited" )]
        [DataRow( "rpc.maintenance" )]
        [DataRow( "rpc.read_only" )]
        [DataRow( "rpc.a_code_added_later" )]
        public void ARefusalThatCanPassIsTriedAgain( string code )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                scene.Platform.IsPostFailing = code == null;
                scene.Platform.PostRefusal = code == null ? ( (string, string)? ) null : (code, "Not now.");
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                var workflow = Start( rockContext, ChannelAction( room ), "Hello" );

                AssertWaits( rockContext, workflow );

                scene.Platform.IsPostFailing = false;
                scene.Platform.PostRefusal = null;

                WaitForAnotherRun( workflow );
                AssertWentOn( rockContext, workflow, null );
                Assert.AreEqual( "Hello", scene.Platform.Lines.Single().Body );
            }
        }

        /// <summary>
        /// A chat channel the platform has not heard of yet is one Rock is about to tell it of.
        /// </summary>
        [TestMethod]
        public void AChannelChatHasNotTakenInYetIsTriedAgain()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                scene.Platform.PostRefusal = ("rpc.channel_not_found", "This channel could not be found.");
                var workflow = Start( rockContext, ChannelAction( room ), "Hello" );

                AssertWaits( rockContext, workflow );
            }
        }

        /// <summary>
        /// A sender chat has never heard of is introduced first. Where that push did not land, the
        /// platform not knowing them says nothing of what they may do.
        /// </summary>
        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void ASenderChatHasNotTakenInYetIsTriedAgain( bool isPushFailing )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                var sender = scene.AddChatPerson( "Ada" );
                scene.Platform.IsPushFailing = isPushFailing;
                scene.Platform.PostRefusal = ("authz.sender_not_allowed", "You can't post here.");
                var settings = new Dictionary<string, string> { ["Channel"] = room.ToString(), ["Sender"] = scene.Alias( sender ).ToString() };
                var workflow = Start( rockContext, MessageAction<ChatPlatformChannelMessageSend>( settings, true ), "Hello" );

                if ( isPushFailing )
                {
                    AssertWaits( rockContext, workflow );
                }
                else
                {
                    AssertWentOn( rockContext, workflow, "authz.sender_not_allowed" );
                }
            }
        }

        /// <summary>
        /// Chat that is opening, or whose settings wait for the database's name, comes right without
        /// anybody doing anything.
        /// </summary>
        [TestMethod]
        [DataRow( "opening" )]
        [DataRow( "unreadable" )]
        public void ChatThatIsNotReadyYetIsTriedAgain( string state )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                var workflow = Start( rockContext, ChannelAction( room ), "Hello" );
                if ( state == "opening" )
                {
                    ChatPlatformConfigurationService.Change( rockContext, saved => saved.IsDoorOpen = false );
                }

                using ( state == "unreadable" ? ChatPlatformConfigurationService.OverrideDatabaseIdentity( string.Empty ) : null )
                {
                    AssertWaits( rockContext, workflow );
                }
            }
        }

        /// <summary>
        /// No message is tried without end: a day after chat first refused it, it is out of its time.
        /// However long the step waited before that, for its condition or a step before it, it is
        /// tried for the whole day.
        /// </summary>
        [TestMethod]
        [DataRow( 25, true )]
        [DataRow( 23, false )]
        [DataRow( 0, false )]
        public void ARefusalThatDoesNotPassIsGivenUpADayAfterTheFirst( int hoursSinceRefusal, bool isGivenUp )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                scene.Platform.PostRefusal = ("rpc.maintenance", "Not now.");
                var workflow = Start( rockContext, ChannelAction( Guid.NewGuid() ), "Hello" );
                var activity = workflow.Activities.Single( a => a.ActivityTypeCache.Name == "Start" );
                var step = activity.Actions.Single();
                activity.ActivatedDateTime = RockDateTime.Now.AddDays( -3 );

                AssertWaits( rockContext, workflow );

                if ( hoursSinceRefusal > 0 )
                {
                    // As if that first refusal had been so long ago.
                    var key = step.ActionTypeCache.Guid.ToString();
                    var run = Newtonsoft.Json.Linq.JObject.Parse( activity.GetAttributeValue( key ) );
                    run["RefusedDateTime"] = RockDateTime.Now.AddHours( -hoursSinceRefusal );
                    activity.SetAttributeValue( key, run.ToString() );
                }

                WaitForAnotherRun( workflow );
                if ( isGivenUp )
                {
                    AssertWentOn( rockContext, workflow, "rpc.maintenance" );
                    StringAssert.Contains( LogOf( workflow ), "given up" );
                }
                else
                {
                    AssertWaits( rockContext, workflow );
                }
            }
        }

        [TestMethod]
        [DataRow( "rpc.rate_limited", true )]
        [DataRow( "authz.sender_not_allowed", false )]
        public void ABotsRefusalFollowsTheSameRule( string code, bool isWaiting )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                scene.Platform.BotRefusal = (code, "Not like this.");
                var bot = AddBot( scene );
                var workflow = Start( rockContext, ChannelAction( room, bot ), "Hello" );

                if ( isWaiting )
                {
                    AssertWaits( rockContext, workflow );
                }
                else
                {
                    AssertWentOn( rockContext, workflow, code );
                }
            }
        }

        /// <summary>
        /// A bot just made or turned on is told to chat by a push of its own. Where that push did not
        /// land, the platform not knowing the bot says nothing of what it may do: it is introduced
        /// again, and the message waits for that.
        /// </summary>
        [TestMethod]
        public void ABotChatHasNotTakenInYetIsIntroducedAndTriedAgain()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" );
                scene.Platform.IsUnknownBotRefused = true;
                scene.Platform.IsPushFailing = true;
                var workflow = Start( rockContext, ChannelAction( room, AddBot( scene ) ), "Hello" );

                AssertWaits( rockContext, workflow );

                scene.Platform.IsPushFailing = false;
                WaitForAnotherRun( workflow );

                AssertWentOn( rockContext, workflow, null );
                CollectionAssert.AreEqual( new[] { "Hello" }, scene.Platform.BotPosts );
            }
        }

        /// <summary>
        /// Chat turned off may stay off for good, and a message posted when somebody turns it on
        /// again months later would be out of its time.
        /// </summary>
        [TestMethod]
        public void WithChatOffTheWorkflowGoesOn()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                ChatPlatformConfigurationService.Change( rockContext, saved => saved.IsWanted = false );
                var workflow = Start( rockContext, ChannelAction( Guid.NewGuid() ), "Hello" );

                AssertWentOn( rockContext, workflow, "Chat is turned off." );
            }
        }

        [TestMethod]
        public void SettingsThatNameNothingAreLoggedAndTheWorkflowGoesOn()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                AssertWentOn( rockContext, Start( rockContext, MessageAction<ChatPlatformChannelMessageSend>( new Dictionary<string, string>(), true ), "Hello" ), "A valid channel group was not provided." );
                AssertWentOn( rockContext, Start( rockContext, ChannelAction( Guid.NewGuid() ), " " ), "A message was not provided." );
                AssertWentOn( rockContext, Start( rockContext, MessageAction<ChatPlatformDirectMessageSend>( new Dictionary<string, string>(), true ), "Hello" ), "A valid recipient person was not provided." );
            }
        }

        /// <summary>
        /// A person chat keeps out stays out, whoever writes to them.
        /// </summary>
        [TestMethod]
        public void ADirectMessageToSomeoneChatKeepsOutIsLoggedAndTheWorkflowGoesOn()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                scene.AddToBanList( bo );
                var settings = new Dictionary<string, string> { ["Sender"] = scene.Alias( ada ).ToString(), ["Recipient"] = scene.Alias( bo ).ToString() };

                AssertWentOn( rockContext, Start( rockContext, MessageAction<ChatPlatformDirectMessageSend>( settings, true ), "Hello" ), "door.target_not_eligible" );
            }
        }

        #endregion A message that cannot be posted

        #region A message posted once

        /// <summary>
        /// Chat took the message and its answer was lost, so Rock has to ask again. It asks under the
        /// same key, and the room is shown the message once.
        /// </summary>
        [TestMethod]
        [DataRow( "channel" )]
        [DataRow( "direct" )]
        [DataRow( "bot" )]
        public void AMessageWhoseAnswerWasLostIsPostedOnce( string kind )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var workflow = StartOf( scene, rockContext, kind, out var posted );
                var before = posted().Count;
                scene.Platform.IsPostAnswerLost = true;
                scene.Platform.IsBotAnswerLost = true;

                AssertWaits( rockContext, workflow );
                WaitForAnotherRun( workflow );
                AssertWaits( rockContext, workflow );

                scene.Platform.IsPostAnswerLost = false;
                scene.Platform.IsBotAnswerLost = false;
                WaitForAnotherRun( workflow );
                AssertWentOn( rockContext, workflow, null );

                CollectionAssert.AreEqual( new[] { "Hello" }, posted().Skip( before ).ToList() );
            }
        }

        /// <summary>
        /// A step run again on purpose is a new message, whether its activity was started once more,
        /// its own row was made active again, or it never ends and runs each time; and so it is after
        /// a run that was refused at first.
        /// </summary>
        [TestMethod]
        [DataRow( "activity", false )]
        [DataRow( "activity", true )]
        [DataRow( "step", false )]
        [DataRow( "step", true )]
        public void AStepRunAgainOnPurposePostsAgain( string again, bool isRefusedFirst )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var workflow = StartOf( scene, rockContext, "channel", out var posted );
                var activity = workflow.Activities.Single( a => a.ActivityTypeCache.Name == "Start" );
                var step = activity.Actions.Single();

                for ( var run = 1; run <= 3; run++ )
                {
                    if ( isRefusedFirst )
                    {
                        scene.Platform.PostRefusal = ("rpc.maintenance", "Not now.");
                        Assert.IsFalse( step.Process( rockContext, null, out _ ) );
                        scene.Platform.PostRefusal = null;
                    }

                    Assert.IsTrue( step.Process( rockContext, null, out var errorMessages ), string.Join( "; ", errorMessages ) );
                    Assert.AreEqual( run, posted().Count );

                    if ( again == "activity" )
                    {
                        activity = WorkflowActivity.Activate( activity.ActivityTypeCache, workflow, rockContext );
                        step = activity.Actions.Single();
                    }
                    else
                    {
                        step.CompletedDateTime = null;
                    }
                }

                Assert.AreEqual( 3, scene.Platform.PostKeys.Distinct().Count() );
                CollectionAssert.DoesNotContain( scene.Platform.PostKeys, null );
            }
        }

        /// <summary>
        /// The next try is another run of Rock's job, which reads the workflow back from the database:
        /// after a try that was saved, and after a stop of Rock that saved nothing of it.
        /// </summary>
        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void AWorkflowReadBackFromTheDatabasePostsOnce( bool isTrySaved )
        {
            using ( var scene = new ChatDoorScene() )
            {
                int workflowId;
                using ( var rockContext = new RockContext() )
                {
                    var workflow = StartOf( scene, rockContext, "channel", out _ );
                    new WorkflowService( rockContext ).PersistImmediately( workflow.Activities.First().Actions.First() );
                    workflowId = workflow.Id;
                }

                scene.Platform.IsPostAnswerLost = true;
                using ( var rockContext = new RockContext() )
                {
                    var workflow = new WorkflowService( rockContext ).Get( workflowId );
                    if ( isTrySaved )
                    {
                        AssertWaits( rockContext, workflow );
                    }
                    else
                    {
                        var activity = workflow.Activities.Single( a => a.ActivityTypeCache.Name == "Start" );
                        workflow.LoadAttributes( rockContext );
                        activity.LoadAttributes( rockContext );
                        Assert.IsFalse( activity.Actions.Single().Process( rockContext, null, out _ ) );
                    }
                }

                scene.Platform.IsPostAnswerLost = false;
                using ( var rockContext = new RockContext() )
                {
                    AssertWentOn( rockContext, new WorkflowService( rockContext ).Get( workflowId ), null );
                }

                Assert.AreEqual( 2, scene.Platform.Posts, "asked twice" );
                Assert.AreEqual( "Hello", scene.Platform.Lines.Single().Body );
            }
        }

        /// <summary>
        /// A message for another room, with other words or by another sender is another message, however
        /// soon after a try whose answer was lost.
        /// </summary>
        [TestMethod]
        [DataRow( "room" )]
        [DataRow( "words" )]
        [DataRow( "sender" )]
        public void AnotherMessageIsPostedThoughTheFirstWasNotHeardOf( string changed )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var type = ChannelAction( scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" ) );
                var workflow = Start( rockContext, type, "Hello" );
                scene.Platform.IsPostAnswerLost = true;
                AssertWaits( rockContext, workflow );
                scene.Platform.IsPostAnswerLost = false;

                if ( changed == "room" )
                {
                    ChangeSetting( type, "Channel", scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Youth" ) );
                }
                else if ( changed == "sender" )
                {
                    ChangeSetting( type, "Sender", scene.Alias( scene.AddChatPerson( "Ada" ) ) );
                }
                else
                {
                    workflow.SetAttributeValue( MessageAttributeKey, "Good evening" );
                }

                WaitForAnotherRun( workflow );
                AssertWentOn( rockContext, workflow, null );

                Assert.AreEqual( 2, scene.Platform.Lines.Count(), "posted" );
            }
        }

        /// <summary>
        /// A step in a loop posts its next message, with the same words or others, however the turn
        /// before it ended: chat took the first message and its answer was lost, and then the message
        /// was blank or the step's condition unmet; or the message was posted at the second try and a
        /// later step threw, which keeps Rock from saving that it was.
        /// </summary>
        [TestMethod]
        [DataRow( "heard", "First" )]
        [DataRow( "heard", "Second" )]
        [DataRow( "blank", "First" )]
        [DataRow( "blank", "Second" )]
        [DataRow( "unmet", "First" )]
        [DataRow( "unmet", "Second" )]
        [DataRow( "unmet and left open", "Second" )]
        [DataRow( "threw", "First" )]
        [DataRow( "threw", "Second" )]
        public void TheNextMessageOfALoopIsPosted( string ending, string next )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var type = ChannelAction( scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" ) );
                MakeLoop( type, isDoneWhenUnmet: ending != "unmet and left open", isThrowing: ending == "threw" );

                int workflowId;
                using ( var rockContext = new RockContext() )
                {
                    var workflow = Start( rockContext, type, "First" );
                    new WorkflowService( rockContext ).PersistImmediately( workflow.Activities.First().Actions.First() );
                    workflowId = workflow.Id;
                }

                if ( ending == "threw" )
                {
                    scene.Platform.PostRefusal = ("rpc.maintenance", "Not now.");
                    RunLoop( workflowId, "First" );
                    scene.Platform.PostRefusal = null;
                    Assert.ThrowsExactly<SystemException>( () => RunLoop( workflowId, "First" ) );
                    RepairLoop( type );
                    RunLoop( workflowId, SkippedMessage );
                }
                else
                {
                    scene.Platform.IsPostAnswerLost = ending != "heard";
                    RunLoop( workflowId, "First" );
                    scene.Platform.IsPostAnswerLost = false;
                    RunLoop( workflowId, ending == "blank" ? string.Empty : SkippedMessage );
                }

                RunLoop( workflowId, next );

                CollectionAssert.AreEqual( new[] { "First", next }, scene.Platform.Lines.Select( l => l.Body ).ToList() );
            }
        }

        #endregion A message posted once

        #region Support

        private const string LastStatus = "The last step ran";

        /// <summary>
        /// The message a loop's chat step has a condition against.
        /// </summary>
        private const string SkippedMessage = "skip";

        /// <summary>
        /// Makes the chat step's activity a loop: Activate Actions, its last step, makes every step of it
        /// active again. The chat step runs unless the message is the skipped one. A step that throws may
        /// stand between them while the message is "First".
        /// </summary>
        private static void MakeLoop( MessageActionType type, bool isDoneWhenUnmet, bool isThrowing )
        {
            using ( var rockContext = new RockContext() )
            {
                var workflowType = new WorkflowTypeService( rockContext ).Get( type.WorkflowTypeId );
                var typeId = workflowType.Id.ToString();
                var messageGuid = new AttributeService( rockContext ).Queryable().Single( a => a.EntityTypeQualifierColumn == "WorkflowTypeId" && a.EntityTypeQualifierValue == typeId ).Guid;
                workflowType.ActivityTypes.Single( a => a.Name == "Finish" ).IsActivatedWithWorkflow = false;

                var start = workflowType.ActivityTypes.Single( a => a.Name == "Start" );
                var send = start.ActionTypes.Single();
                send.CriteriaAttributeGuid = messageGuid;
                send.CriteriaComparisonType = ComparisonType.NotEqualTo;
                send.CriteriaValue = SkippedMessage;
                send.IsActionCompletedIfCriteriaUnmet = isDoneWhenUnmet;

                if ( isThrowing )
                {
                    // Not an action at all, so the engine throws, as for an action whose plugin is gone.
                    start.ActionTypes.Add( new WorkflowActionType
                    {
                        Name = "Throws",
                        Order = 1,
                        IsActionCompletedOnSuccess = true,
                        EntityTypeId = EntityTypeCache.Get<Person>().Id,
                        CriteriaAttributeGuid = messageGuid,
                        CriteriaComparisonType = ComparisonType.EqualTo,
                        CriteriaValue = "First"
                    } );
                }

                start.ActionTypes.Add( new WorkflowActionType { Name = "Again", Order = 2, EntityTypeId = EntityTypeCache.Get( typeof( Rock.Workflow.Action.ActivateActions ), true, rockContext ).Id } );
                rockContext.SaveChanges();
            }

            ClearWorkflowTypes();
        }

        /// <summary>
        /// Puts a real action in the place of the one that throws.
        /// </summary>
        private static void RepairLoop( MessageActionType type )
        {
            using ( var rockContext = new RockContext() )
            {
                new WorkflowActionTypeService( rockContext ).Queryable()
                    .Single( a => a.Name == "Throws" && a.ActivityType.WorkflowTypeId == type.WorkflowTypeId )
                    .EntityTypeId = EntityTypeCache.Get( typeof( Rock.Workflow.Action.ActivateActions ), true, rockContext ).Id;
                rockContext.SaveChanges();
            }

            ClearWorkflowTypes();
        }

        /// <summary>
        /// Runs a loop once with the message, reading the workflow back from the database as Rock's job
        /// does, whose runs are never within a second of each other.
        /// </summary>
        private static void RunLoop( int workflowId, string message )
        {
            Thread.Sleep( 1100 );

            using ( var rockContext = new RockContext() )
            {
                var workflow = new WorkflowService( rockContext ).Get( workflowId );
                workflow.LoadAttributes( rockContext );
                workflow.SetAttributeValue( MessageAttributeKey, message );
                workflow.SaveAttributeValues( rockContext );

                new WorkflowService( rockContext ).Process( workflow, out _ );
            }
        }

        /// <summary>
        /// Changes a setting of the chat action, as an administrator does while workflows wait.
        /// </summary>
        private static void ChangeSetting( MessageActionType type, string key, Guid value )
        {
            using ( var rockContext = new RockContext() )
            {
                var actionType = new WorkflowActionTypeService( rockContext ).Queryable().Single( a => a.Name == "Send" && a.ActivityType.WorkflowTypeId == type.WorkflowTypeId );
                actionType.LoadAttributes( rockContext );
                actionType.SetAttributeValue( key, value.ToString() );
                actionType.SaveAttributeValues( rockContext );
            }

            ClearWorkflowTypes();
        }

        private static void ClearWorkflowTypes()
        {
            WorkflowTypeCache.Clear();
            WorkflowActivityTypeCache.Clear();
            WorkflowActionTypeCache.Clear();
        }

        private static MessageActionType ChannelAction( Guid room, Guid? bot = null )
        {
            return MessageAction<ChatPlatformChannelMessageSend>( new Dictionary<string, string> { ["Channel"] = room.ToString(), ["Bot"] = bot?.ToString() }, fromAttribute: true );
        }

        /// <summary>
        /// A bot that is on, made under the fixture's mark so its person goes with the fixture.
        /// </summary>
        private static Guid AddBot( ChatDoorScene scene )
        {
            var personId = scene.Fixture.AddPerson( "Herald" );

            using ( var rockContext = new RockContext() )
            {
                var bot = new ChatBot { Guid = Guid.NewGuid(), PersonId = personId, IsActive = true };
                new ChatBotService( rockContext ).Add( bot );
                rockContext.SaveChanges();

                return bot.Guid;
            }
        }

        /// <summary>
        /// A workflow that says Hello in a channel, in a direct message or as a bot, and what has been
        /// posted that way so far.
        /// </summary>
        private static Rock.Model.Workflow StartOf( ChatDoorScene scene, RockContext rockContext, string kind, out Func<List<string>> posted )
        {
            var isBot = kind == "bot";
            posted = () => isBot ? scene.Platform.BotPosts : scene.Platform.Lines.Select( l => l.Body ).ToList();

            return Start(
                rockContext,
                kind == "direct"
                    ? DirectMessageAction( scene, fromAttribute: true )
                    : ChannelAction( scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Announcements" ), isBot ? AddBot( scene ) : ( Guid? ) null ),
                "Hello" );
        }

        private static Rock.Model.Workflow Start( RockContext rockContext, MessageActionType actionType, string attributeValue )
        {
            var workflow = Rock.Model.Workflow.Activate( WorkflowTypeCache.Get( actionType.WorkflowTypeId ), "Chat message", rockContext );
            workflow.SetAttributeValue( MessageAttributeKey, attributeValue );

            return workflow;
        }

        private static string LogOf( Rock.Model.Workflow workflow )
        {
            return string.Join( Environment.NewLine, workflow.GetUnsavedLogEntries().Select( e => e.LogText ) );
        }

        /// <summary>
        /// Runs the workflow as Rock does and checks that it ended, its log saying why the message
        /// did not go where one is given.
        /// </summary>
        private static void AssertWentOn( RockContext rockContext, Rock.Model.Workflow workflow, string logged )
        {
            new WorkflowService( rockContext ).Process( workflow, out var errorMessages );

            Assert.AreEqual( LastStatus, workflow.Status, string.Join( "; ", errorMessages ) );
            Assert.IsFalse( workflow.IsActive );
            if ( logged != null )
            {
                StringAssert.Contains( LogOf( workflow ), logged );
            }
        }

        /// <summary>
        /// The engine passes over an activity it processed at this very moment, which two runs of
        /// its job never are.
        /// </summary>
        private static void WaitForAnotherRun( Rock.Model.Workflow workflow )
        {
            var last = workflow.Activities.Max( a => a.LastProcessedDateTime );
            Assert.IsTrue( SpinWait.SpinUntil( () => RockDateTime.Now > last, 1000 ) );
        }

        /// <summary>
        /// Runs the workflow as Rock does and checks that its chat step is still to be done.
        /// </summary>
        private static void AssertWaits( RockContext rockContext, Rock.Model.Workflow workflow )
        {
            Assert.IsFalse( new WorkflowService( rockContext ).Process( workflow, out var errorMessages ) );

            Assert.IsTrue( errorMessages.Any() );
            Assert.IsTrue( workflow.IsActive );
            Assert.AreNotEqual( LastStatus, workflow.Status );
            Assert.IsNull( workflow.Activities.Single( a => a.ActivityTypeCache.Name == "Start" ).Actions.First().CompletedDateTime );
        }

        /// <summary>
        /// A direct message action between two people who already share a conversation, so the
        /// scene, which made it, also takes it away.
        /// </summary>
        private static MessageActionType DirectMessageAction( ChatDoorScene scene, bool fromAttribute, string typed = null )
        {
            var ada = scene.AddChatPerson( "Ada" );
            var bo = scene.AddChatPerson( "Bo" );
            Assert.AreEqual( "ok", scene.SendWorkflowDirectMessage( ada, bo, "Hello" ).Code );

            var settings = new Dictionary<string, string>
            {
                ["Sender"] = scene.Alias( ada ).ToString(),
                ["Recipient"] = scene.Alias( bo ).ToString()
            };

            return MessageAction<ChatPlatformDirectMessageSend>( settings, fromAttribute, typed );
        }

        /// <summary>
        /// Builds a workflow type with a text attribute and one action of the given kind, its Message
        /// setting either pointing at that attribute or holding the typed text.
        /// </summary>
        private static MessageActionType MessageAction<T>( Dictionary<string, string> settings, bool fromAttribute, string typed = null ) where T : ActionComponent
        {
            using ( var rockContext = new RockContext() )
            {
                var componentEntityTypeId = EntityTypeCache.Get( typeof( T ), true, rockContext ).Id;
                Rock.Attribute.Helper.UpdateAttributes( typeof( T ), EntityTypeCache.Get<WorkflowActionType>().Id, "EntityTypeId", componentEntityTypeId.ToString(), rockContext );

                var actionType = new WorkflowActionType
                {
                    Name = "Send",
                    IsActionCompletedOnSuccess = true,
                    EntityTypeId = componentEntityTypeId
                };

                var activityType = new WorkflowActivityType
                {
                    Name = "Start",
                    IsActive = true,
                    IsActivatedWithWorkflow = true
                };
                activityType.ActionTypes.Add( actionType );

                // Another activity rather than another action: an error an action reports holds back
                // every later activity, though the action itself is done.
                var finishEntityTypeId = EntityTypeCache.Get( typeof( Rock.Workflow.Action.CompleteWorkflow ), true, rockContext ).Id;
                Rock.Attribute.Helper.UpdateAttributes( typeof( Rock.Workflow.Action.CompleteWorkflow ), EntityTypeCache.Get<WorkflowActionType>().Id, "EntityTypeId", finishEntityTypeId.ToString(), rockContext );
                var finish = new WorkflowActionType { Name = "Finish", IsActionCompletedOnSuccess = true, EntityTypeId = finishEntityTypeId };
                var finishActivity = new WorkflowActivityType { Name = "Finish", IsActive = true, IsActivatedWithWorkflow = true, Order = 1 };
                finishActivity.ActionTypes.Add( finish );

                var workflowType = new WorkflowType
                {
                    Guid = Guid.NewGuid(),
                    Name = "Chat message " + Guid.NewGuid().ToString( "N" ),
                    IsActive = true,
                    IsPersisted = false,
                    WorkTerm = "Message"
                };
                workflowType.ActivityTypes.Add( activityType );
                workflowType.ActivityTypes.Add( finishActivity );

                new WorkflowTypeService( rockContext ).Add( workflowType );
                rockContext.SaveChanges();

                var messageAttribute = new Rock.Model.Attribute
                {
                    Guid = Guid.NewGuid(),
                    Key = MessageAttributeKey,
                    Name = MessageAttributeKey,
                    FieldTypeId = FieldTypeCache.GetId( SystemGuid.FieldType.TEXT.AsGuid() ).Value,
                    EntityTypeId = EntityTypeCache.GetId<Rock.Model.Workflow>(),
                    EntityTypeQualifierColumn = "WorkflowTypeId",
                    EntityTypeQualifierValue = workflowType.Id.ToString()
                };
                new AttributeService( rockContext ).Add( messageAttribute );
                rockContext.SaveChanges();

                actionType.LoadAttributes( rockContext );
                foreach ( var setting in settings )
                {
                    actionType.SetAttributeValue( setting.Key, setting.Value );
                }

                actionType.SetAttributeValue( "Message", fromAttribute ? messageAttribute.Guid.ToString() : typed );
                actionType.SaveAttributeValues( rockContext );

                finish.LoadAttributes( rockContext );
                finish.SetAttributeValue( "Status", LastStatus );
                finish.SaveAttributeValues( rockContext );

                return new MessageActionType
                {
                    Component = ( ActionComponent ) Activator.CreateInstance( typeof( T ) ),
                    WorkflowTypeId = workflowType.Id
                };
            }
        }

        /// <summary>
        /// Starts a workflow holding the value in its attribute, runs the action as the workflow
        /// engine does, and returns the line it posted, the last the stand-in received.
        /// </summary>
        private static string Run( ChatDoorScene scene, MessageActionType actionType, string attributeValue )
        {
            using ( var rockContext = new RockContext() )
            {
                var workflow = Rock.Model.Workflow.Activate( WorkflowTypeCache.Get( actionType.WorkflowTypeId ), "Chat message", rockContext );
                workflow.SetAttributeValue( MessageAttributeKey, attributeValue );

                var action = workflow.Activities.Single( a => a.ActivityTypeCache.Name == "Start" ).Actions.Single();
                var isPosted = actionType.Component.Execute( rockContext, action, null, out var errorMessages );

                Assert.IsTrue( isPosted, string.Join( "; ", errorMessages ) );

                return scene.Platform.Lines.Last().Body;
            }
        }

        /// <summary>
        /// A built action: the component that runs it and the workflow type that holds it.
        /// </summary>
        private sealed class MessageActionType
        {
            public ActionComponent Component { get; set; }

            public int WorkflowTypeId { get; set; }
        }

        #endregion Support
    }
}
