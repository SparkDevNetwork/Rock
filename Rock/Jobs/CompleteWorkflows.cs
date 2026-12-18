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
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;

namespace Rock.Jobs
{
    /// <summary>
    /// This job closes workflows.
    /// </summary>
    [DisplayName( "Complete Workflows" )]
    [Description( "This job closes workflows." )]

    [WorkflowTypeField( "Workflow Types",
        Description = "The type of workflows to close.",
        AllowMultiple = true,
        IsRequired = true,
        Order = 0 )]
    [TextField( "Close Status",
        Description = "The status to set the workflow to when closed.",
        IsRequired = true,
        DefaultValue = "Completed",
        Order = 1 )]
    [IntegerField( "Expiration Age",
        Description = "The age in minutes that a workflow needs to be in order to close them.",
        IsRequired = false,
        Order = 2 )]
    public class CompleteWorkflows : RockJob
    {
        /// <summary> 
        /// Empty constructor for job initialization
        /// <para>
        /// Jobs require a public empty constructor so that the
        /// scheduler can instantiate the class whenever it needs.
        /// </para>
        /// </summary>
        public CompleteWorkflows()
        {
        }

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Marks active workflows of the chosen types as complete, in bulk. This cannot be undone. Warning: when ExpirationAge is blank, it closes every active workflow of those types.

                Settings:
                - WorkflowTypes: Guids of workflow types separated by commas, from LookupWorkflowTypes.
                - CloseStatus: the status text to set on each closed workflow.
                - ExpirationAge: minutes since the workflow was created. Only older workflows are closed. Blank closes all of them.

                Example settings (replace each Guid that starts with 00000000 with a real one):
                [
                    { "key": "WorkflowTypes", "value": "00000000-0000-0000-0000-000000000001,00000000-0000-0000-0000-000000000002" },
                    { "key": "CloseStatus", "value": "Completed" },
                    { "key": "ExpirationAge", "value": "43200" }
                ]
                """;
        }

        /// <inheritdoc cref="RockJob.Execute()"/>
        public override void Execute()
        {
            var workflowTypeGuids = GetAttributeValue( "WorkflowTypes" ).Split(',').Select(Guid.Parse).ToList();
            int? expirationAge = GetAttributeValue( "ExpirationAge" ).AsIntegerOrNull();
            string closeStatus = GetAttributeValue( "CloseStatus" );

            var rockContext = RockApp.Current.CreateRockContext();
            var workflowService = new WorkflowService( rockContext );

            var qry = workflowService.Queryable().AsNoTracking()
                        .Where( w => workflowTypeGuids.Contains( w.WorkflowType.Guid )
                                     && w.ActivatedDateTime.HasValue
                                     && !w.CompletedDateTime.HasValue );

            if ( expirationAge.HasValue )
            {
                var expirationDate = RockDateTime.Now.AddMinutes( 0 - expirationAge.Value );
                qry = qry.Where(w => w.CreatedDateTime <= expirationDate );
            }

            // Get a list of workflows to expire so we can open a new context in the loop
            var workflowIds = qry.Select( w => w.Id ).ToList();

            foreach(var workflowId in workflowIds )
            {
                rockContext = RockApp.Current.CreateRockContext();
                workflowService = new WorkflowService( rockContext );

                var workflow = workflowService.Get( workflowId );

                if ( workflow == null )
                {
                    continue;
                }

                workflow.MarkComplete();
                workflow.Status = closeStatus;

                rockContext.SaveChanges();
            }

            this.Result = string.Format("{0} workflows were closed", workflowIds.Count);
        }

    }
}
