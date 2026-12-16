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

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes;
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

    [Description( "Adds a new flexible document model or updates an existing one. A model is the contract for its documents: a unique key and structured documentation stating the JSON properties, indexed-column meanings, links, ownership, and an example payload. Security is configured separately with the authorization tools." )]
    [AgentToolPreamble( "Saving the flexible document model." )]
    [AgentUsage( "When adding, key and documentation are required. The documentation is structured, not prose: list every payload property with its type, whether it is required, and a one-line description; list only the indexed columns the model uses and which property or derived value each holds; declare any RelatedEntity links by purpose key and target entity type; state what the owner means or that it is unused; and give one example payload that satisfies the properties. Anything else, such as the access rules, goes in notes. Every violation is returned at once so correct them in one pass. An existing key is refused, not updated; the error names the existing model so you can read and reuse it." )]
    [AgentUsage( "A new model has no security rules of its own, and Rock's Global Default allows View to everyone, so secure it immediately with the Core Administration skill: ListAuthorizationActionsForEntity, then AddOrUpdateAuthorizationForEntity on the returned entityTypeIdKey and idKey for View and Edit, allowing the Rock Administration role first, then the intended roles, and ending each action with a deny for the AllUsers special role. Rock has no administrator bypass, so a deny on AllUsers without that first allow locks administrators out of the model and its documents. Read the result back with ListAuthorizationForEntity." )]
    [AgentUsage( "Supplying documentation on an update replaces the whole contract, so send the complete documentation rather than a fragment; omit it to keep the stored contract. Changing properties or indexed-column meanings on a model that already has documents changes the contract every existing endpoint and component depends on: increment version and state the compatibility plan before doing so." )]
    [AgentToolGuid( "4A5CA5F5-700D-4694-9DA0-B7AE115DC197" )]
    public AgentToolResult AddOrUpdateFlexibleDocumentModel(
        [Description( "Required when editing an existing model. Do not provide when adding a new one." )]
        string flexibleDocumentModelIdKey = null,

        [Description( "The unique PascalCase key the model is addressed by, such as 'ProjectChecklist'. Letters, digits, underscores, and hyphens only, at most 100 characters. Required when adding; cannot be changed when updating." )]
        string key = null,

        [Description( "The display name of the model, at most 100 characters." )]
        SetOrClear<string> name = null,

        [Description( "A short description of what the model is for." )]
        SetOrClear<string> description = null,

        [Description( "The structured contract for documents of this model: properties, indexedColumns, links, ownership, examplePayloadJson, and notes. Required when adding. On an update it replaces the whole contract; omit it to keep the stored contract. It cannot be cleared." )]
        FlexibleDocumentModelDocumentationDefinition documentation = null,

        [Description( "Whether documents can be created for the model. Defaults to true when adding; omit to keep the current value when updating." )]
        bool? isActive = null )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );

        if ( !IsAdministrator() )
        {
            helper.AddError( "Only Rock Administrators can add or update flexible document models." );

            return helper.ErrorResult;
        }

        var isAdd = flexibleDocumentModelIdKey.IsNullOrWhiteSpace();
        var modelService = new FlexibleDocumentModelService( rockContext );
        FlexibleDocumentModel model = null;
        FlexibleDocumentModelDocumentation documentationContract = null;

        if ( documentation != null )
        {
            TryCreateDocumentation( documentation, helper, out documentationContract );
        }

        if ( isAdd )
        {
            if ( !IsValidModelKey( key ) )
            {
                helper.AddError( "A key is required when adding a model: a letter followed by letters, digits, underscores, or hyphens, at most 100 characters, such as 'ProjectChecklist'." );
            }
            else
            {
                var existingModel = modelService.GetByKey( key.Trim() );

                if ( existingModel != null )
                {
                    helper.AddError( $"A flexible document model already exists with the key '{existingModel.Key}' (IdKey '{existingModel.IdKey}'). Adding did not update it." );
                    helper.AddInstructions( $"Read the existing model with {nameof( GetFlexibleDocumentModel )} and reuse it when its documentation and security fit the feature; otherwise choose a different key. To change the existing model, call this tool again with its flexibleDocumentModelIdKey." );
                }
            }

            if ( documentation == null )
            {
                helper.AddError( "documentation is required when adding a model: its properties, the indexed columns it uses, any links, ownership, and an example payload." );
            }
        }
        else
        {
            model = helper.GetRequiredEntity<FlexibleDocumentModel>( flexibleDocumentModelIdKey, checkSecurity: false );

            if ( model != null )
            {
                if ( model.IsSystem )
                {
                    helper.AddError( $"The '{model.Key}' model is a system model and cannot be changed by this tool." );
                }

                if ( key.IsNotNullOrWhiteSpace() && !key.Trim().Equals( model.Key, StringComparison.OrdinalIgnoreCase ) )
                {
                    helper.AddError( "The key of a flexible document model cannot be changed; endpoints and components address the model by it. Update the name instead, or create a new model." );
                }

                if ( documentationContract != null )
                {
                    var versionError = ApplyStoredDocumentationVersion( model, documentation.Version, documentationContract );

                    if ( versionError != null )
                    {
                        helper.AddError( versionError );
                    }
                }
            }
        }

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        if ( !isAdd && !IsAuthorizedOnModel( model, Authorization.ADMINISTRATE ) )
        {
            helper.AddError( $"You are not authorized to administrate the '{model.Key}' flexible document model." );

            return helper.ErrorResult;
        }

        if ( isAdd )
        {
            model = new FlexibleDocumentModel
            {
                Key = key.Trim(),
                IsActive = isActive ?? true,
                IsSystem = false
            };

            modelService.Add( model );
        }
        else
        {
            helper.UpdateProperty( model, m => m.IsActive, isActive );
        }

        helper.UpdateProperty( model, m => m.Name, name );
        helper.UpdateProperty( model, m => m.Description, description );
        if ( documentationContract != null && !helper.HasErrors )
        {
            model.Documentation = documentationContract.ToDocumentationText();
        }

        if ( !model.IsValid )
        {
            foreach ( var validationResult in model.ValidationResults )
            {
                helper.AddError( validationResult.ErrorMessage );
            }
        }

        helper.SaveChangesIfNoErrors();

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        var detail = CreateModelDetailResult( rockContext, model );

        var result = Success( detail )
            .WithHistoryContent( CreateModelReferenceResult( model ), ModelHistoryKey )
            .WithInstructions( $"The '{model.Key}' flexible document model has been {( isAdd ? "created" : "updated" )}." );

        if ( isAdd )
        {
            /*
                9/15/2026 - CLAUDE

                A model starts with no rules of its own. Its parent authority is
                the entity type, then Global Default, which allows VIEW to
                everyone and EDIT only to whoever holds it on Global Default.
                Security is deliberately not written here: the Core
                Administration skill's authorization tools are the one place
                rules are authored, so the result tells the agent exactly what
                to call next instead of duplicating that surface.

                Reason: Model security is configured through the authorization tools, not this skill.
            */

            /*
                12/14/2026 - CLAUDE

                Rock has no administrator bypass for a model: its own rules are
                read before Global Default, so a deny on AllUsers would lock
                Rock Administrators out unless an allow for their role comes
                first. The role is found by its system Guid rather than its name
                so a renamed role still resolves, and its IdKey is handed to the
                agent so it does not have to look the role up.

                Reason: Keep administrators in when the agent denies AllUsers.
            */
            var administratorRole = GroupCache.Get( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid() );
            var administratorAllow = administratorRole != null
                ? $"allow the {administratorRole.Name} role (groupIdKey '{administratorRole.IdKey}') first"
                : "allow the Rock Administration role first";

            result.WithInstructions( $"Secure the model now, before writing any endpoint. Until you do, everyone can read its documents through any entity-query surface and no one but administrators can create, update, or delete them. Using the Core Administration skill, call AddOrUpdateAuthorizationForEntity with entityTypeIdKey '{detail.EntityTypeIdKey}' and entityIdKey '{detail.IdKey}'. For each of View and Edit, {administratorAllow}, because Rock has no administrator bypass and a deny on AllUsers without it locks administrators out. Then for action View, allow each intended read role (groupIdKey) in order, then deny specialRole AllUsers; for action Edit, allow each role that may create, update, and delete documents, through Lava endpoints or AddOrUpdateFlexibleDocument, then deny specialRole AllUsers. Never allow AllUsers on Edit. Confirm with ListAuthorizationForEntity." );
            result.WithInstructions( $"Endpoints address this model with its key: {{% flexibledocumentmodel where:'Key == \"{model.Key}\" && IsActive == true' %}}. Follow the model's documentation for the JSON shape and indexed columns, and the coding guide route the Community Knowledge Base skill describes before writing any endpoint." );
        }

        return result;
    }

    #endregion
}
