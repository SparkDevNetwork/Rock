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

using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Workflow.Action
{
    /// <summary>
    /// Runs Lava and sets an attribute's value to the result.
    /// </summary>
    [ActionCategory( "Utility" )]
    [Description( "Runs the provided Lava template and sets an attribute's value to the result." )]
    [Export( typeof( ActionComponent ) )]
    [ExportMetadata( "ComponentName", "Lava Run" )]

    [CodeEditorField( "Lava",
        Description = "The <span class='tip tip-lava'></span> to run.",
        EditorMode = Web.UI.Controls.CodeEditorMode.Lava,
        EditorHeight = 300,
        IsRequired = true,
        Order = 0,
        Key = "Value" )]
    [WorkflowAttribute( "Attribute",
        Description = "The attribute to store the result in.",
        IsRequired = false,
        Order = 1 )]
    [LavaCommandsField( "Enabled Lava Commands",
        Description = "The Lava commands that should be enabled for this action.",
        IsRequired = false,
        Order = 2 )]
    [Rock.SystemGuid.EntityTypeGuid( "BC21E57A-1477-44B3-A7C2-61A806118945")]
    public class RunLava : ActionComponent
    {
        /// <summary>
        /// Executes the specified workflow.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="action">The action.</param>
        /// <param name="entity">The entity.</param>
        /// <param name="errorMessages">The error messages.</param>
        /// <returns></returns>
        public override bool Execute( RockContext rockContext, WorkflowAction action, Object entity, out List<string> errorMessages )
        {
            errorMessages = new List<string>();

            var attribute = AttributeCache.Get( GetAttributeValue( action, "Attribute" ).AsGuid(), rockContext );
            if ( attribute != null )
            {
                string value = GetAttributeValue( action, "Value" ).ResolveMergeFields( GetMergeFields( action ), GetAttributeValue( action, "EnabledLavaCommands" ) ).Trim();
                SetWorkflowAttributeValue( action, attribute.Guid, value );
                action.AddLogEntry( string.Format( "Set '{0}' attribute to '{1}'.", attribute.Name, GetLoggableAttributeValue( attribute, value ) ) );
            }

            return true;
        }

    }
}