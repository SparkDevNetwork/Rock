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
using Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;
using Rock.Configuration;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class FlexibleDocumentBuilderSkill
{
    #region Tools

    [Description( "Deletes a flexible document and every RelatedEntity link it participates in, in one transaction. Requires EDIT on the document's model and, when the document has links, EDIT on each RelatedEntity link it removes." )]
    [AgentToolPreamble( "Deleting the flexible document." )]
    [AgentUsage( "Confirm with the user before deleting. Links in both directions are removed with the document so no orphaned RelatedEntity rows remain." )]
    [AgentToolGuid( "EECC30F1-44E2-4897-9E98-99E4DD4CD323" )]
    public AgentToolResult DeleteFlexibleDocument(
        [Description( "The IdKey or Guid of the document to delete." )]
        string flexibleDocumentIdKey )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );

        var documentService = new FlexibleDocumentService( rockContext );
        var document = helper.GetRequiredEntity<FlexibleDocument>( flexibleDocumentIdKey );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        var model = document.FlexibleDocumentModel ?? new FlexibleDocumentModelService( rockContext ).Get( document.FlexibleDocumentModelId );
        var modelKey = model?.Key ?? FlexibleDocumentModelCache.Get( document.FlexibleDocumentModelId )?.Key;

        if ( !IsAuthorizedOnModel( model, Authorization.EDIT ) )
        {
            helper.AddError( $"You are not authorized to delete documents of the '{modelKey}' model." );

            return helper.ErrorResult;
        }

        /*
            12/16/2026 - CLAUDE

            Deleting a document removes the links in both directions, and an
            incoming link usually belongs to another feature, such as a
            workflow or group that points at the document. Deleting only the
            outgoing links would leave those rows pointing at nothing, so the
            safe choice is to keep removing every link but require RelatedEntity
            EDIT on each one, the rule the Lava entity commands apply. A
            document with no links still needs only EDIT on its model.

            Reason: Removing another feature's links needs RelatedEntity EDIT.
        */
        var links = GetLinks( rockContext, document.Id );

        if ( !IsAuthorizedToEditLinks( links, isAddingLink: false ) )
        {
            helper.AddError( $"This document has {links.Count} RelatedEntity link(s), and you are not authorized to edit RelatedEntity links, so it was not deleted. A person with that right must delete it." );

            return helper.ErrorResult;
        }

        var linkCount = links.Count;

        rockContext.WrapTransaction( () =>
        {
            documentService.RelatedEntities.DeleteRelatedEntities( document );
            documentService.Delete( document );
            rockContext.SaveChanges();
        } );

        return Success( new FlexibleDocumentDeleteResult
        {
            IsDeleted = true,
            ModelKey = modelKey,
            DeletedLinkCount = linkCount
        } );
    }

    #endregion
}
