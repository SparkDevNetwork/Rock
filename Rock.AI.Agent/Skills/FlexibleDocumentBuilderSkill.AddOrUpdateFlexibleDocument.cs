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
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;
using Rock.Configuration;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class FlexibleDocumentBuilderSkill
{
    #region Tools

    [Description( "Adds a new flexible document to a model or updates an existing one, including its JSON payload, indexed values, and optional primary link. Requires EDIT on the document's model." )]
    [AgentToolPreamble( "Saving the flexible document." )]
    [AgentUsage( "Read the model with GetFlexibleDocumentModel first and shape contentJson and the indexed columns exactly as its documentation says. Values a Lava where: clause will filter on belong in the indexed columns; contentJson cannot be queried. contentJson must be a JSON object; an array or a single value is refused, so put list data in a property of the object. The tool records the model's current documentation version in contentJson as _modelVersion, on add and on any update that supplies contentJson, replacing any value you send." )]
    [AgentUsage( "Nullable fields use setOrClear: omit a field to keep its current value on an update, supply a value to replace it, or send clearValue to set it to null. This tool refuses to move a document to another model. The Lava command allows a move to any model the person can edit, so endpoints must omit FlexibleDocumentModelId on updates and verify model membership themselves." )]
    [AgentUsage( "primaryLink writes the one FLEXIBLE-DOCUMENT-PRIMARY link a document may have. Reapplying the same target changes nothing; a different target replaces the existing link; clearValue removes it. Setting, replacing, or clearing it requires EDIT on RelatedEntity as well as Edit on the model, the same rule as modifyrelatedentity in Lava. Neither the owner nor the link grants anyone access to the document." )]
    [AgentToolGuid( "A2D5210A-7EA5-438F-B670-C3B8CF82E283" )]
    public AgentToolResult AddOrUpdateFlexibleDocument(
        [Description( "Required when editing an existing document. Do not provide when adding a new one." )]
        string flexibleDocumentIdKey = null,

        [Description( "The fields of the document. definition.modelKey is required when adding." )]
        FlexibleDocumentDefinition definition = null )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );

        definition = definition ?? new FlexibleDocumentDefinition();

        var isAdd = flexibleDocumentIdKey.IsNullOrWhiteSpace();
        var documentService = new FlexibleDocumentService( rockContext );
        var modelService = new FlexibleDocumentModelService( rockContext );
        FlexibleDocument document = null;
        FlexibleDocumentModel model = null;

        if ( isAdd )
        {
            if ( definition.ModelKey.IsNullOrWhiteSpace() )
            {
                helper.AddError( "definition.modelKey is required when adding a document." );
                helper.AddInstructions( $"Call {nameof( ListFlexibleDocumentModels )} to see the available models." );
            }
            else
            {
                model = modelService.GetByKey( definition.ModelKey.Trim() );

                if ( model == null )
                {
                    helper.AddError( $"No flexible document model exists with the key '{definition.ModelKey.Trim()}'." );
                    helper.AddInstructions( $"Call {nameof( ListFlexibleDocumentModels )} to see the available models, or create the model with {nameof( AddOrUpdateFlexibleDocumentModel )} first." );
                }
                else if ( !model.IsActive )
                {
                    helper.AddError( $"The '{model.Key}' model is inactive, so documents cannot be added to it." );
                }
            }
        }
        else
        {
            document = helper.GetRequiredEntity<FlexibleDocument>( flexibleDocumentIdKey );

            if ( document != null )
            {
                model = document.FlexibleDocumentModel ?? modelService.Get( document.FlexibleDocumentModelId );

                if ( definition.ModelKey.IsNotNullOrWhiteSpace()
                    && !definition.ModelKey.Trim().Equals( model?.Key, StringComparison.OrdinalIgnoreCase ) )
                {
                    helper.AddError( $"This tool does not move a document to another model. This document belongs to '{model?.Key}'; omit definition.modelKey or restate that key." );
                }
            }
        }

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        // The model, not the unsaved document, is the security boundary. This
        // is the same parent-based check a Group applies to its members.
        if ( !IsAuthorizedOnModel( model, Authorization.EDIT ) )
        {
            helper.AddError( isAdd
                ? $"You are not authorized to add documents to the '{model.Key}' model. Its edit audience is set on the model with {nameof( AddOrUpdateFlexibleDocumentModel )}."
                : $"You are not authorized to edit documents of the '{model.Key}' model." );

            return helper.ErrorResult;
        }

        string normalizedContentJson = null;
        var isContentJsonSupplied = definition.ContentJson != null;

        if ( isContentJsonSupplied && !definition.ContentJson.ClearValue
            && !TryNormalizeContentJson( definition.ContentJson.Value, out normalizedContentJson, out var jsonError ) )
        {
            helper.AddError( jsonError );
        }
        else if ( normalizedContentJson != null )
        {
            /*
                12/14/2026 - CLAUDE

                Each document records the model documentation version it was
                written under, inside ContentJson, so a reader can branch on it
                after the model's contract changes. Nothing rewrites existing
                documents, and a document without the key is read as version 1.
                The tool sets the value itself from the model, replacing any
                value the caller sent, so the record cannot drift from the model
                the document was saved against. A model whose documentation is
                still prose has no version and counts as version 1. The payload
                has already been checked to be a JSON object.

                Reason: Let consumers tell which contract revision a document follows.
            */
            var modelVersion = model.GetDocumentation()?.Version ?? 1;

            normalizedContentJson = FlexibleDocumentModelDocumentation.SetContentModelVersion( normalizedContentJson, modelVersion );
        }

        var existingPrimaryLinks = isAdd ? new List<RelatedEntity>() : GetPrimaryLinks( rockContext, document.Id );
        var isPrimaryLinkSupplied = definition.PrimaryLink != null;
        var isPrimaryLinkClear = definition.PrimaryLink?.ClearValue == true;
        var linkTargetEntityTypeId = 0;
        var linkTargetEntityId = 0;

        if ( isPrimaryLinkSupplied && !isPrimaryLinkClear )
        {
            if ( existingPrimaryLinks.Count > 1 )
            {
                helper.AddError( $"This document has {existingPrimaryLinks.Count} primary links, so the tool cannot tell which to replace. Send primaryLink with clearValue to remove them all, then set the intended link." );
            }
            else
            {
                TryResolveLinkTarget( helper, rockContext, definition.PrimaryLink.Value, out linkTargetEntityTypeId, out linkTargetEntityId );
            }
        }

        /*
            12/16/2026 - CLAUDE

            EDIT on the model covers the document, not the RelatedEntity rows
            around it. The Lava entity commands require EDIT on a RelatedEntity
            to write one, and this skill's guidance says so, so setting,
            replacing, or clearing the primary link is held to the same rule
            before anything is saved.

            Reason: Writing a link needs RelatedEntity EDIT, as in Lava.
        */
        var isAddingPrimaryLink = isPrimaryLinkSupplied && !isPrimaryLinkClear && existingPrimaryLinks.Count == 0;

        if ( isPrimaryLinkSupplied && !helper.HasErrors && !IsAuthorizedToEditLinks( existingPrimaryLinks, isAddingPrimaryLink ) )
        {
            helper.AddError( "You are not authorized to edit RelatedEntity links, so the primary link cannot be set, changed, or removed. Nothing was saved. Send the request without primaryLink to save the document alone." );
        }

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        if ( isAdd )
        {
            document = new FlexibleDocument
            {
                FlexibleDocumentModelId = model.Id,
                FlexibleDocumentModel = model,
                IsActive = definition.IsActive ?? true
            };

            documentService.Add( document );
        }
        else
        {
            helper.UpdateProperty( document, d => d.IsActive, definition.IsActive );
        }

        helper.UpdateProperty( document, d => d.Name, definition.Name );
        helper.UpdateProperty( document, d => d.IndexedText1, definition.IndexedText1 );
        helper.UpdateProperty( document, d => d.IndexedText2, definition.IndexedText2 );
        helper.UpdateProperty( document, d => d.IndexedInteger1, definition.IndexedInteger1 );
        helper.UpdateProperty( document, d => d.IndexedDecimal1, definition.IndexedDecimal1 );
        helper.UpdateProperty( document, d => d.IndexedDate1, definition.IndexedDate1 );
        helper.UpdateProperty( document, d => d.Order, definition.Order );
        helper.UpdateProperty( document, d => d.ExpireDateTime, definition.ExpireDateTime );
        helper.UpdateNavigationProperty( document, d => d.OwnerPersonAlias, definition.OwnerPersonIdKey, checkSecurity: true );
        helper.UpdateNavigationProperty( document, d => d.Category, definition.CategoryIdKey, checkSecurity: true );

        ValidateCategory( helper, document );

        if ( isContentJsonSupplied )
        {
            document.ContentJson = definition.ContentJson.ClearValue ? null : normalizedContentJson;
        }

        if ( !document.IsValid )
        {
            foreach ( var validationResult in document.ValidationResults )
            {
                helper.AddError( validationResult.ErrorMessage );
            }
        }

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        // The document and its link commit together, so a link failure after
        // the document save leaves neither row behind.
        rockContext.WrapTransaction( () =>
        {
            rockContext.SaveChanges();

            if ( isPrimaryLinkSupplied )
            {
                ApplyPrimaryLink( rockContext, document, existingPrimaryLinks, isPrimaryLinkClear, linkTargetEntityTypeId, linkTargetEntityId );
                rockContext.SaveChanges();
            }
        } );

        var result = Success( CreateDocumentDetailResult( rockContext, document ) )
            .WithHistoryContent( KeyNameResult.FromEntity( document ), DocumentHistoryKey )
            .WithInstructions( $"The document has been {( isAdd ? "added to" : "updated in" )} the '{model.Key}' model. Its access is governed by the model's read and edit audiences; the owner and any link grant no access of their own." );

        return result;
    }

    #endregion
}
