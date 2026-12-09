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

using Microsoft.VisualStudio.TestTools.UnitTesting;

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
    ///         Each test builds a one-action workflow type and runs the action the way the workflow
    ///         engine does, against a stand-in for the chat platform that records every line.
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

        #region Support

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

                var workflowType = new WorkflowType
                {
                    Guid = Guid.NewGuid(),
                    Name = "Chat message " + Guid.NewGuid().ToString( "N" ),
                    IsActive = true,
                    IsPersisted = false,
                    WorkTerm = "Message"
                };
                workflowType.ActivityTypes.Add( activityType );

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

                var action = workflow.Activities.Single().Actions.Single();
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
