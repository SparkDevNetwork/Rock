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
    /// Sends a direct message in chat from one person to another, making the conversation when
    /// they have none.
    /// </summary>
    /// <remarks>
    /// The administrator who built the workflow is the one acting, so the recipient's Open DM
    /// setting and the sender's right to start conversations are not asked; anyone chat itself
    /// keeps out, such as someone on the Ban List, inactive or under the minimum age, is still
    /// refused. The action waits for the message to land. When chat is out of reach, not ready or asks
    /// to wait, the action fails and is tried again when the workflow next runs, for a day. Any other
    /// refusal is written to the workflow's log and the workflow goes on.
    /// </remarks>
    [ActionCategory( "Communications" )]
    [Description( "Sends a direct message in chat from one person to another, making the conversation when they have none." )]
    [Export( typeof( ActionComponent ) )]
    [ExportMetadata( "ComponentName", "Chat Platform Direct Message Send" )]

    #region Attributes

    [WorkflowAttribute( "Recipient",
        Description = "The person who should receive the message.",
        Key = AttributeKey.Recipient,
        IsRequired = true,
        FieldTypeClassNames = new string[] { "Rock.Field.Types.PersonFieldType" },
        Order = 0 )]

    [WorkflowAttribute( "Sender",
        Description = "The person the message is from.",
        Key = AttributeKey.Sender,
        IsRequired = true,
        FieldTypeClassNames = new string[] { "Rock.Field.Types.PersonFieldType" },
        Order = 1 )]

    [WorkflowTextOrAttribute( "Message", "Attribute Value",
        Description = "The message to send. Lava runs in text typed here; a message taken from an attribute is posted exactly as it is and never run as Lava. <span class='tip tip-lava'></span>",
        IsRequired = true,
        Order = 2,
        Key = AttributeKey.Message,
        FieldTypeClassNames = new string[] { "Rock.Field.Types.TextFieldType", "Rock.Field.Types.MemoFieldType" } )]

    #endregion Attributes

    [Rock.SystemGuid.EntityTypeGuid( "DFFDB2B7-FF3C-487B-9CAF-7D57E7FADC44" )]
    public class ChatPlatformDirectMessageSend : ActionComponent
    {
        #region Attribute Keys

        private static class AttributeKey
        {
            public const string Recipient = "Recipient";
            public const string Sender = "Sender";
            public const string Message = "Message";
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

            var recipient = GetPersonFromAttributeValue( action, AttributeKey.Recipient, true, rockContext );
            if ( recipient == null )
            {
                action.AddLogEntry( "A valid recipient person was not provided.", true );
                return true;
            }

            var sender = GetPersonFromAttributeValue( action, AttributeKey.Sender, true, rockContext );
            if ( sender == null )
            {
                action.AddLogEntry( "A valid sender person was not provided.", true );
                return true;
            }

            var message = GetTextOrAttributeValueWithLavaInTextOnly( action, AttributeKey.Message, GetMergeFields( action ) );

            if ( message.IsNullOrWhiteSpace() )
            {
                action.AddLogEntry( "A message was not provided.", true );
                return true;
            }

            var postKey = ChatDoorHelper.ReadWorkflowPostKey( action, sender.Id, recipient.Id, message );
            var outcome = ChatDoorHelper.SendWorkflowDirectMessage( sender.Id, recipient.Id, message, ChatPlatformConfigurationService.Read(), postKey );

            return ChatDoorHelper.IsWorkflowStepDone( action, outcome, errorMessages );
        }
    }
}
