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
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Composition;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Data;
using Rock.Model;

namespace Rock.Workflow.Action.Communications
{
    /// <summary>
    /// Posts a message into a chat channel, under a person's name, as a bot, or as a system line.
    /// </summary>
    /// <remarks>
    /// A post under a person's name follows that person's rules in the channel, and they are
    /// enrolled in chat first if they have never opened it. Without a sender the post is a system
    /// line. A post as a bot names the bot in the action's own settings, never in a workflow
    /// attribute, so nothing that starts a workflow can choose which bot speaks. The action waits
    /// for the message to land. When chat is out of reach, not ready or asks to wait, such as for a
    /// group it has not seen yet, the action fails and is tried again when the workflow
    /// next runs, for a day. Any other refusal is written to the workflow's log and the workflow goes on.
    /// </remarks>
    [ActionCategory( "Communications" )]
    [Description( "Posts a message into a chat channel, under a person's name, as a bot, or as a system line." )]
    [Export( typeof( ActionComponent ) )]
    [ExportMetadata( "ComponentName", "Chat Platform Channel Message Send" )]

    #region Attributes

    [WorkflowAttribute( "Channel",
        Description = "The group whose chat channel the message is posted in.",
        Key = AttributeKey.Channel,
        IsRequired = true,
        FieldTypeClassNames = new string[] { "Rock.Field.Types.GroupFieldType" },
        Order = 0 )]

    [WorkflowAttribute( "Sender",
        Description = "The person the message is from. Leave blank to post a system line.",
        Key = AttributeKey.Sender,
        IsRequired = false,
        FieldTypeClassNames = new string[] { "Rock.Field.Types.PersonFieldType" },
        Order = 1 )]

    [CustomDropdownListField( "Bot",
        "Posts as this bot. Leave Sender blank when a bot is chosen.",
        @"SELECT b.[Guid] AS [Value], p.[LastName] AS [Text]
FROM [ChatBot] b
INNER JOIN [Person] p ON p.[Id] = b.[PersonId]
ORDER BY p.[LastName]",
        false,
        "",
        "",
        2,
        AttributeKey.Bot )]

    [WorkflowTextOrAttribute( "Message", "Attribute Value",
        Description = "The message to send. Lava runs in text typed here; a message taken from an attribute is posted exactly as it is and never run as Lava. <span class='tip tip-lava'></span>",
        IsRequired = true,
        Order = 3,
        Key = AttributeKey.Message,
        FieldTypeClassNames = new string[] { "Rock.Field.Types.TextFieldType", "Rock.Field.Types.MemoFieldType" } )]

    #endregion Attributes

    [Rock.SystemGuid.EntityTypeGuid( "776E2094-DC16-4F93-94BE-572FF12260D8" )]
    public class ChatPlatformChannelMessageSend : ActionComponent
    {
        #region Attribute Keys

        private static class AttributeKey
        {
            public const string Channel = "Channel";
            public const string Sender = "Sender";
            public const string Message = "Message";
            public const string Bot = "Bot";
        }

        #endregion Attribute Keys

        /// <summary>
        /// Executes the specified workflow.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="action">The action.</param>
        /// <param name="entity">The entity.</param>
        /// <param name="errorMessages">The error messages.</param>
        /// <returns>
        /// <see langword="false"/> if the message was not posted and trying again can help;
        /// <see langword="true"/> otherwise.
        /// </returns>
        public override bool Execute( RockContext rockContext, WorkflowAction action, object entity, out List<string> errorMessages )
        {
            errorMessages = new List<string>();

            var groupGuid = GetAttributeValue( action, AttributeKey.Channel, true ).AsGuidOrNull();
            if ( !groupGuid.HasValue )
            {
                action.AddLogEntry( "A valid channel group was not provided.", true );
                return true;
            }

            // A sender is optional, so a blank one is a system line rather than an error.
            var sender = GetPersonFromAttributeValue( action, AttributeKey.Sender, true, rockContext );

            var message = GetTextOrAttributeValueWithLavaInTextOnly( action, AttributeKey.Message, GetMergeFields( action ) );

            if ( message.IsNullOrWhiteSpace() )
            {
                action.AddLogEntry( "A message was not provided.", true );
                return true;
            }

            // The bot is read from the action's settings alone: never from a workflow attribute, so
            // a webhook's form or any other trigger cannot pick it.
            var botGuid = GetAttributeValue( action, AttributeKey.Bot, false ).AsGuidOrNull();

            var refusal = ChatDoorHelper.RefusalOfSenderAndBot( sender != null, botGuid.HasValue );
            if ( refusal != null )
            {
                action.AddLogEntry( refusal, true );
                return true;
            }

            var postKey = ChatDoorHelper.ReadWorkflowPostKey( action, groupGuid, botGuid, sender?.Id, message );
            var outcome = botGuid.HasValue
                ? ChatDoorHelper.SendWorkflowBotMessage( groupGuid.Value, botGuid.Value, message, action.Activity?.Workflow?.WorkflowTypeId, action.Activity?.Workflow?.Id, ChatPlatformConfigurationService.Read(), postKey )
                : ChatDoorHelper.SendWorkflowChannelMessage( groupGuid.Value, sender?.Id, message, ChatPlatformConfigurationService.Read(), postKey );

            return ChatDoorHelper.IsWorkflowStepDone( action, outcome, errorMessages );
        }
    }
}
