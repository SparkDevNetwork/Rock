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
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;
using Rock.Configuration;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class FlexibleDocumentBuilderSkill
{
    #region Tools

    [Description( "Deletes an empty, non-system flexible document model and its authorization rules. A model that still has documents is refused." )]
    [AgentToolPreamble( "Deleting the flexible document model." )]
    [AgentUsage( "Delete the model's documents first with DeleteFlexibleDocument; this tool refuses while any document, active or inactive, remains and names the count. Confirm with the user before deleting a model other endpoints may address by key." )]
    [AgentToolGuid( "32204150-E62F-4C0F-BD68-4718D9E6779E" )]
    public AgentToolResult DeleteFlexibleDocumentModel(
        [Description( "The IdKey or Guid of the model to delete." )]
        string flexibleDocumentModelIdKey )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );

        if ( !IsAdministrator() )
        {
            helper.AddError( "Only Rock Administrators can delete flexible document models." );

            return helper.ErrorResult;
        }

        var modelService = new FlexibleDocumentModelService( rockContext );
        var model = helper.GetRequiredEntity<FlexibleDocumentModel>( flexibleDocumentModelIdKey, checkSecurity: false );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        if ( !IsAuthorizedOnModel( model, Authorization.ADMINISTRATE ) )
        {
            helper.AddError( $"You are not authorized to administrate the '{model.Key}' flexible document model." );

            return helper.ErrorResult;
        }

        if ( model.IsSystem )
        {
            helper.AddError( $"The '{model.Key}' model is a system model and cannot be deleted." );

            return helper.ErrorResult;
        }

        var documentCount = new FlexibleDocumentService( rockContext )
            .Queryable()
            .Count( d => d.FlexibleDocumentModelId == model.Id );

        if ( documentCount > 0 )
        {
            helper.AddError( $"The '{model.Key}' model still has {documentCount} document{( documentCount == 1 ? "" : "s" )}, counting inactive ones, and cannot be deleted." );
            helper.AddInstructions( $"List them with {nameof( ListFlexibleDocuments )} and remove each with {nameof( DeleteFlexibleDocument )} before deleting the model." );

            return helper.ErrorResult;
        }

        var key = model.Key;
        var entityTypeId = model.TypeId;
        var modelId = model.Id;

        // Auth rows reference their entity by loose id and would otherwise
        // survive the delete as orphans that a reused id could inherit.
        rockContext.WrapTransaction( () =>
        {
            var authService = new AuthService( rockContext );
            authService.DeleteRange( authService.Get( entityTypeId, modelId ).ToList() );
            modelService.Delete( model );
            rockContext.SaveChanges();
        } );

        foreach ( var action in new[] { Authorization.VIEW, Authorization.EDIT, Authorization.ADMINISTRATE } )
        {
            Authorization.RefreshAction( entityTypeId, modelId, action, rockContext );
        }

        return Success( new FlexibleDocumentModelDeleteResult
        {
            IsDeleted = true,
            Key = key
        } );
    }

    #endregion
}
