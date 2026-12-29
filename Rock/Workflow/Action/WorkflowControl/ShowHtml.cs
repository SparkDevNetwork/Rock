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
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Linq;
using System.Web;

using Rock;
using Rock.Attribute;
using Rock.Data;
using Rock.Enums.Workflow;
using Rock.Model;
using Rock.Net;
using Rock.ViewModels.Workflow;

namespace Rock.Workflow.Action
{
    /// <summary>
    /// Shows HTML in the WorkflowEntry block
    /// </summary>
    [ActionCategory( "Workflow Control" )]
    [Description( "Shows HTML in the WorkflowEntry block." )]
    [Export( typeof( ActionComponent ) )]
    [ExportMetadata( "ComponentName", "Workflow Entry Show HTML" )]

    [CodeEditorField( "HTML",
        Description = "The HTML to show. <span class='tip tip-lava'></span>",
        EditorMode = Rock.Web.UI.Controls.CodeEditorMode.Html,
        IsRequired = true,
        Order = 0 )]
    [BooleanField( "Hide Status Message",
        Description = "Whether or not to hide the built-in status message.",
        DefaultBooleanValue = false,
        Order = 1 )]

    [Rock.SystemGuid.EntityTypeGuid( "FDDAE78D-B7B3-4DA2-9A92-CC129AAF15DE")]
    public class ShowHtml : ActionComponent, IInteractiveAction
    {
        /// <summary>
        /// Executes the specified workflow.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="action">The action.</param>
        /// <param name="entity">The entity.</param>
        /// <param name="errorMessages">The error messages.</param>
        /// <returns></returns>
        public override bool Execute( RockContext rockContext, WorkflowAction action, object entity, out List<string> errorMessages )
        {
            errorMessages = new List<string>();

            // If we are being processed by the new Obsidian Workflow Entry
            // block, then don't continue processing this action as it will be
            // handled by the block. This specific case handles the scenario of
            // a block action submitting a form and then eventually hitting
            // this action.
            if ( RockRequestContextAccessor.Current?.RequestUri?.AbsolutePath?.StartsWith( "/api/v2/BlockActions", StringComparison.OrdinalIgnoreCase ) == true )
            {
                return false;
            }

#if REVIEW_NETFRAMEWORK
            HttpContext httpContext = HttpContext.Current;
            if ( httpContext != null )
            {
                System.Web.UI.Page page = httpContext.Handler as System.Web.UI.Page;
                if ( page != null )
                {
                    var obsidianWorkflowEntryBlock = page.ControlsOfTypeRecursive<Rock.Web.UI.RockBlockTypeWrapper>()
                        .Where( bw => bw.BlockCache?.BlockType?.Guid == Rock.SystemGuid.BlockType.WORKFLOW_ENTRY.AsGuid() )
                        .FirstOrDefault();

                    // If we are being processed by the new Obsidian Workflow
                    // Entry block, then don't continue processing this action
                    // as it will be handled by the block. This specific case
                    // handles the scenario of an initial page load causing the
                    // workflow to process and hit here.
                    if ( obsidianWorkflowEntryBlock != null )
                    {
                        return false;
                    }

                    var workflowEntryBlock = page.ControlsOfTypeRecursive<Rock.Web.UI.RockBlock>().Where( x => x.BlockCache?.BlockType?.Guid == Rock.SystemGuid.BlockType.WORKFLOW_ENTRY.AsGuid() ).FirstOrDefault();
                    if ( workflowEntryBlock != null )
                    {
                        workflowEntryBlock.PreRender += ( sender, args ) =>
                        {
                            var notificationBox = workflowEntryBlock.ControlsOfTypeRecursive<Rock.Web.UI.Controls.NotificationBox>().Where( a => a.CssClass?.Contains( "js-workflow-entry-message-notification-box" ) == true ).FirstOrDefault();
                            if ( notificationBox != null )
                            {
                                notificationBox.Visible = notificationBox.Visible && !GetAttributeValue( action, "HideStatusMessage" ).AsBoolean();
                                var index = notificationBox.Parent.Controls.IndexOf( notificationBox );
                                if ( index > -1 )
                                {
                                    notificationBox.Parent.Controls.AddAt( index + 1, new System.Web.UI.LiteralControl( GetAttributeValue( action, "HTML" ).ResolveMergeFields( GetMergeFields( action ) ) ) );
                                }
                            }
                        };
                    }
                }
            }
#endif

            return true;
        }

        #region IInteractiveAction

        /// <inheritdoc/>
        InteractiveActionResult IInteractiveAction.StartAction( WorkflowAction action, RockContext rockContext, RockRequestContext requestContext )
        {
            var mergeFields = GetMergeFields( action, requestContext );
            var content = GetAttributeValue( action, "HTML" ).ResolveMergeFields( mergeFields );

            return new InteractiveActionResult
            {
                IsSuccess = true,
                ProcessingType = InteractiveActionContinueMode.Continue,
                ActionData = new InteractiveActionDataBag
                {
                    Message = new InteractiveMessageBag
                    {
                        Type = InteractiveMessageType.Html,
                        Content = content
                    }
                }
            };
        }

        /// <inheritdoc/>
        InteractiveActionResult IInteractiveAction.UpdateAction( WorkflowAction action, Dictionary<string, string> componentData, RockContext rockContext, RockRequestContext requestContext )
        {
            throw new NotSupportedException();
        }

        #endregion
    }
}
