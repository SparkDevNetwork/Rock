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
using System.ComponentModel;

using Rock.AI.Agent.Annotations;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class FlexibleDocumentBuilderSkill
{
    #region Tools

    [Description( "Reads one flexible document model in full: its documentation, which is the contract for its documents, plus the identifiers needed to read or change its security with the Core Administration skill." )]
    [AgentToolPreamble( "Reading the flexible document model." )]
    [AgentUsage( "Pass exactly one of key or flexibleDocumentModelIdKey. The documentation lists the payload properties, the indexed columns in use, the links, ownership, and an example payload; follow it exactly when writing endpoints and components for the model. A model written before the structured contract returns documentationText instead." )]
    [AgentToolReturnDescription( "The model with its structured documentation (or documentationText for an older model), document count, and entityTypeIdKey. Pair entityTypeIdKey with the model idKey in ListAuthorizationForEntity to see who may view and edit its documents." )]
    [AgentToolGuid( "E14E9F37-E341-4A70-9D9A-A655D570D5B6" )]
    public AgentToolResult GetFlexibleDocumentModel(
        [Description( "The unique key of the model, such as 'ProjectChecklist'. Provide this or flexibleDocumentModelIdKey, not both." )]
        string key = null,

        [Description( "The IdKey or Guid of the model. Provide this or key, not both." )]
        string flexibleDocumentModelIdKey = null )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );
        var rockContext = AgentRequestContext.RockContext;

        var hasKey = key.IsNotNullOrWhiteSpace();
        var hasIdKey = flexibleDocumentModelIdKey.IsNotNullOrWhiteSpace();

        if ( hasKey == hasIdKey )
        {
            helper.AddError( "Provide exactly one of key or flexibleDocumentModelIdKey." );

            return helper.ErrorResult;
        }

        FlexibleDocumentModel model;

        if ( hasKey )
        {
            var cachedModel = FlexibleDocumentModelCache.GetByKey( key, rockContext );

            if ( cachedModel == null || !cachedModel.IsAuthorized( Authorization.VIEW, AgentRequestContext.CurrentPerson ) )
            {
                return NoData()
                    .WithInstructions( $"No flexible document model with the key '{key.Trim()}' is available to you. Call {nameof( ListFlexibleDocumentModels )} to see the available models." );
            }

            model = new FlexibleDocumentModelService( rockContext ).Get( cachedModel.Id );
        }
        else
        {
            model = helper.GetRequiredEntity<FlexibleDocumentModel>( flexibleDocumentModelIdKey );
        }

        if ( helper.HasErrors || model == null )
        {
            return helper.HasErrors ? helper.ErrorResult : NoData();
        }

        var detail = CreateModelDetailResult( rockContext, model );
        var result = Success( detail )
            .WithHistoryContent( CreateModelReferenceResult( model ), ModelHistoryKey );

        if ( detail.DocumentationText != null )
        {
            result.WithInstructions( $"This model's documentation is free text, written before the structured contract existed or not matching it. Read it as the contract for now. When you next change the model, call {nameof( AddOrUpdateFlexibleDocumentModel )} with its flexibleDocumentModelIdKey and the full structured documentation so the model can be rendered and validated." );
        }

        return result;
    }

    #endregion
}
