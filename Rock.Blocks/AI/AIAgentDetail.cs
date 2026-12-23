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

using Microsoft.Extensions.DependencyInjection;

using Rock;
using Rock.AI.Agent;
using Rock.AI.Agent.Mcp;
using Rock.Attribute;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Configuration;
using Rock.Constants;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Security;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.AI.AIAgentDetail;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.Cache.Entities;

namespace Rock.Blocks.AI
{
    /// <summary>
    /// Displays the details of a particular ai agent.
    /// </summary>

    [DisplayName( "AI Agent Detail" )]
    [Category( "AI" )]
    [Description( "Displays the details of a particular ai agent." )]
    [IconCssClass( "fa fa-question" )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    #endregion

    [SystemGuid.EntityTypeGuid( "45ae85c7-1370-4c59-8f98-e1b0e268e54d" )]
    [SystemGuid.BlockTypeGuid( "d898e9ce-fe9b-48f7-96bf-2d69de3c8e7c" )]
    public class AIAgentDetail : RockEntityDetailBlockType<AIAgent, AIAgentBag>
    {
        #region Keys

        private static class PageParameterKey
        {
            public const string AIAgentId = "AIAgentId";
        }

        private static class NavigationUrlKey
        {
            public const string ParentPage = "ParentPage";
        }

        #endregion Keys

        #region Fields

        /// <summary>
        /// The container that will be used to access the agent skill components.
        /// </summary>
        private readonly AgentSkillContainer _agentSkillContainer;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="AIAgentDetail"/> class.
        /// </summary>
        /// <param name="serviceProvider">The provider for our required services.</param>
        public AIAgentDetail( IServiceProvider serviceProvider )
        {
            _agentSkillContainer = serviceProvider.GetRequiredService<AgentSkillContainer>();
        }

        #endregion

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            _agentSkillContainer.RegisterComponents();

            var box = new DetailBlockBox<AIAgentBag, AIAgentDetailOptionsBag>();

            SetBoxInitialEntityState( box );

            box.NavigationUrls = GetBoxNavigationUrls();
            box.Options = GetBoxOptions( box.IsEditable );

            return box;
        }

        /// <summary>
        /// Gets the box options required for the component to render the view
        /// or edit the entity.
        /// </summary>
        /// <param name="isEditable"><c>true</c> if the entity is editable; otherwise <c>false</c>.</param>
        /// <returns>The options that provide additional details to the block.</returns>
        private AIAgentDetailOptionsBag GetBoxOptions( bool isEditable )
        {
            var allSkills = AISkillCache.All( RockContext );

            var options = new AIAgentDetailOptionsBag
            {
                AvailableSkills = allSkills
                    .Where( s => ChatShippedObjects.IsOffered( s.Guid ) )
                    .Select( s => new ListItemBag
                    {
                        Value = s.Guid.ToString(),
                        Text = s.Name,
                        Category = s.Description
                    } )
                    .ToList(),
                SystemSkills = allSkills
                    .Where( s => AgentSkillComponent.SystemSkillGuids.Contains( s.Guid ) )
                    .Select( s => new ListItemBag
                    {
                        Value = s.Guid.ToString(),
                        Text = s.Name,
                        Category = s.Description
                    } )
                    .ToList(),
            };

            return options;
        }

        /// <summary>
        /// Validates the AIAgent for any final information that might not be
        /// valid after storing all the data from the client.
        /// </summary>
        /// <param name="aiAgent">The AIAgent to be validated.</param>
        /// <param name="errorMessage">On <c>false</c> return, contains the error message.</param>
        /// <returns><c>true</c> if the AIAgent is valid, <c>false</c> otherwise.</returns>
        private bool ValidateAIAgent( AIAgent aiAgent, out string errorMessage )
        {
            errorMessage = null;

            if ( aiAgent.AgentType == AgentType.Mcp )
            {
                var mcpSettings = aiAgent.GetAdditionalSettings<McpAgentSettings>();

                var hasConflictingSlug = AIAgentCache.All( RockContext )
                    .Any( a => a.Id != aiAgent.Id
                        && a.AgentType == AgentType.Mcp
                        && a.GetAdditionalSettings<McpAgentSettings>().Slug == mcpSettings.Slug );

                if ( hasConflictingSlug )
                {
                    errorMessage = "The slug must be unique across all MCP agents.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Sets the initial entity state of the box. Populates the Entity or
        /// ErrorMessage properties depending on the entity and permissions.
        /// </summary>
        /// <param name="box">The box to be populated.</param>
        private void SetBoxInitialEntityState( DetailBlockBox<AIAgentBag, AIAgentDetailOptionsBag> box )
        {
            var entity = GetInitialEntity();

            if ( entity == null )
            {
                box.ErrorMessage = $"The {AIAgent.FriendlyTypeName} was not found.";
                return;
            }

            var isViewable = entity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson );
            box.IsEditable = entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson );

            if ( entity.Id != 0 )
            {
                // Existing entity was found, prepare for view mode by default.
                if ( isViewable )
                {
                    box.Entity = GetEntityBagForView( entity );
                }
                else
                {
                    box.ErrorMessage = EditModeMessage.NotAuthorizedToView( AIAgent.FriendlyTypeName );
                }
            }
            else
            {
                // New entity is being created, prepare for edit mode by default.
                if ( box.IsEditable )
                {
                    box.Entity = GetEntityBagForEdit( entity );
                }
                else
                {
                    box.ErrorMessage = EditModeMessage.NotAuthorizedToEdit( AIAgent.FriendlyTypeName );
                }
            }

            PrepareDetailBox( box, entity );
        }

        /// <summary>
        /// Gets the entity bag that is common between both view and edit modes.
        /// </summary>
        /// <param name="entity">The entity to be represented as a bag.</param>
        /// <returns>A <see cref="AIAgentBag"/> that represents the entity.</returns>
        private AIAgentBag GetCommonEntityBag( AIAgent entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var chatSettings = entity.GetAdditionalSettings<ChatAgentSettings>();
            var mcpSettings = entity.GetAdditionalSettings<McpAgentSettings>();

            return new AIAgentBag
            {
                IdKey = entity.IdKey,
                AgentType = entity.AgentType,
                AudienceType = entity.AudienceType,
                AutoSummarizeThreshold = chatSettings.AutoSummarizeThreshold,
                AvatarBinaryFile = entity.AvatarBinaryFile.ToListItemBag(),
                Description = entity.Description,
                Name = entity.Name,
                Instructions = entity.Instructions,
                IsExcludingSystemSkills = entity.AgentType == AgentType.Chat
                    ? chatSettings.IsExcludingSystemSkills
                    : mcpSettings.IsExcludingSystemSkills,
                IsSystem = entity.IsSystem,
                Role = chatSettings.Role,
                ReasoningEffort = chatSettings.ReasoningEffort ?? ReasoningEffort.Low,
                CurrentPersonTemplate = chatSettings.CurrentPersonTemplate,
                Slug = mcpSettings.Slug,
            };
        }

        /// <inheritdoc/>
        protected override AIAgentBag GetEntityBagForView( AIAgent entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            bag.Skills = entity.AIAgentSkills
                .Select( s => GetSkillBag( s, false ) )
                .ToList();

            return bag;
        }

        //// <inheritdoc/>
        protected override AIAgentBag GetEntityBagForEdit( AIAgent entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            return bag;
        }

        /// <summary>
        /// Gets the bag that will represent an agent skill in the UI. This is used
        /// when the block is in view mode to allow the configuration of skills that
        /// should be attached to the agent.
        /// </summary>
        /// <param name="agentSkill">The record that links the agent to the skill.</param>
        /// <param name="isEditing"><c>true</c> if we need a bag for editing the linkage data.</param>
        /// <returns>A bag that represents the agent skill.</returns>
        private AgentSkillBag GetSkillBag( AIAgentSkill agentSkill, bool isEditing )
        {
            var bag = new AgentSkillBag
            {
                Guid = agentSkill.Guid,
                SkillGuid = agentSkill.AISkill.Guid,
                Name = agentSkill.AISkill.Name,
                Description = agentSkill.AISkill.Description
            };

            var settings = agentSkill.GetAdditionalSettings<AgentSkillSettings>();

            SetToolCounts( bag, agentSkill.AISkill.AISkillTools, settings.EnabledTools );

            if ( isEditing )
            {
                bag.EnabledTools = settings.EnabledTools;

                if ( agentSkill.AISkill.CodeEntityTypeId.HasValue )
                {
                    var entityType = EntityTypeCache.Get( agentSkill.AISkill.CodeEntityTypeId.Value, RockContext );
                    var skill = _agentSkillContainer.CreateInstance( entityType.Guid );

                    if ( skill != null )
                    {
                        bag.ConfigurationValues = skill.GetPublicConfiguration( settings.ConfigurationValues ?? new Dictionary<string, string>(), RockContext, RequestContext );
                    }
                }
            }

            return bag;
        }

        /// <summary>
        /// Sets the available and enabled tool counts on the skill bag so the
        /// skill grid can show how many of the skill's tools the agent uses.
        /// </summary>
        /// <param name="bag">The bag that will have its tool counts set.</param>
        /// <param name="availableTools">The tools defined on the skill. This is the same list shown when editing the skill.</param>
        /// <param name="enabledToolGuids">The unique identifiers of the tools enabled for the agent.</param>
        private static void SetToolCounts( AgentSkillBag bag, IEnumerable<AISkillTool> availableTools, List<Guid> enabledToolGuids )
        {
            var availableToolGuids = availableTools?
                .Where( t => t != null )
                .Select( t => t.Guid )
                .ToList() ?? new List<Guid>();

            bag.AvailableToolCount = availableToolGuids.Count;

            /*
                11/23/26 - CLAUDE

                The enabled tool list can hold the Guid of a tool that was later
                removed from the skill. Only count enabled tools that still exist
                on the skill so the badge never shows more enabled tools than the
                skill provides.

                Reason: Stale tool Guids must not inflate the enabled count.
            */
            bag.EnabledToolCount = enabledToolGuids == null
                ? 0
                : availableToolGuids.Count( availableGuid => enabledToolGuids.Contains( availableGuid ) );
        }

        /// <inheritdoc/>
        protected override bool UpdateEntityFromBox( AIAgent entity, ValidPropertiesBox<AIAgentBag> box )
        {
            if ( box.ValidProperties == null )
            {
                return false;
            }

            if ( box.IsValidProperty( nameof( box.Bag.AgentType ) ) )
            {
                if ( entity.Id != 0 && entity.AgentType != box.Bag.AgentType )
                {
                    return false;
                }

                entity.AgentType = box.Bag.AgentType;
            }

            box.IfValidProperty( nameof( box.Bag.AudienceType ),
                () => entity.AudienceType = box.Bag.AudienceType );

            box.IfValidProperty( nameof( box.Bag.AvatarBinaryFile ),
                () => entity.AvatarBinaryFileId = box.Bag.AvatarBinaryFile.GetEntityId<BinaryFile>( RockContext ) );

            box.IfValidProperty( nameof( box.Bag.Description ),
                () => entity.Description = box.Bag.Description );

            box.IfValidProperty( nameof( box.Bag.Name ),
                () => entity.Name = box.Bag.Name );

            // The instructions of a system agent are owned by Rock and must
            // not be changed through the UI, so silently ignore any value sent
            // from the client for those agents.
            if ( !entity.IsSystem )
            {
                box.IfValidProperty( nameof( box.Bag.Instructions ),
                    () => entity.Instructions = box.Bag.Instructions );
            }

            if ( entity.AgentType == AgentType.Chat )
            {
                var chatSettings = entity.GetAdditionalSettings<ChatAgentSettings>();

                box.IfValidProperty( nameof( box.Bag.AutoSummarizeThreshold ),
                    () => chatSettings.AutoSummarizeThreshold = box.Bag.AutoSummarizeThreshold );

                box.IfValidProperty( nameof( box.Bag.IsExcludingSystemSkills ),
                    () => chatSettings.IsExcludingSystemSkills = box.Bag.IsExcludingSystemSkills );

                box.IfValidProperty( nameof( box.Bag.Role ),
                    () => chatSettings.Role = box.Bag.Role );

                box.IfValidProperty( nameof( box.Bag.ReasoningEffort ),
                    () => chatSettings.ReasoningEffort = box.Bag.ReasoningEffort );

                box.IfValidProperty( nameof( box.Bag.CurrentPersonTemplate ),
                    () => chatSettings.CurrentPersonTemplate = box.Bag.CurrentPersonTemplate );

                entity.SetAdditionalSettings( chatSettings );
            }
            else if ( entity.AgentType == AgentType.Mcp )
            {
                var mcpSettings = entity.GetAdditionalSettings<McpAgentSettings>();

                box.IfValidProperty( nameof( box.Bag.IsExcludingSystemSkills ),
                    () => mcpSettings.IsExcludingSystemSkills = box.Bag.IsExcludingSystemSkills );

                box.IfValidProperty( nameof( box.Bag.Slug ),
                    () => mcpSettings.Slug = box.Bag.Slug.ToLower() );

                entity.SetAdditionalSettings( mcpSettings );
            }

            return true;
        }

        /// <inheritdoc/>
        protected override AIAgent GetInitialEntity()
        {
            return GetInitialEntity<AIAgent, AIAgentService>( RockContext, PageParameterKey.AIAgentId );
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            return new Dictionary<string, string>
            {
                [NavigationUrlKey.ParentPage] = this.GetParentPageUrl()
            };
        }

        /// <inheritdoc/>
        protected override bool TryGetEntityForEditAction( string idKey, out AIAgent entity, out BlockActionResult error )
        {
            var entityService = new AIAgentService( RockContext );
            error = null;

            // Determine if we are editing an existing entity or creating a new one.
            if ( idKey.IsNotNullOrWhiteSpace() )
            {
                // If editing an existing entity then load it and make sure it
                // was found and can still be edited.
                entity = entityService.Get( idKey, !PageCache.Layout.Site.DisablePredictableIds );
            }
            else
            {
                // Create a new entity.
                entity = new AIAgent();
                entityService.Add( entity );
            }

            if ( entity == null )
            {
                error = ActionBadRequest( $"{AIAgent.FriendlyTypeName} not found." );
                return false;
            }

            if ( !entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                error = ActionBadRequest( $"Not authorized to edit {AIAgent.FriendlyTypeName}." );
                return false;
            }

            return true;
        }

        /// <summary>
        /// Builds the lookup of tool descriptions used by the UI to explain what
        /// each tool lets the agent do. The keys are the tool Guids, which is what
        /// ToListItemBagList() puts in each item's Value, so the UI can pair a
        /// description with its tool without a second lookup.
        /// Tools with no description are omitted rather than mapped to an empty
        /// string, which would render an empty help icon.
        /// </summary>
        /// <param name="tools">The tools defined on the skill.</param>
        /// <returns>A dictionary of tool descriptions keyed by the tool's Guid.</returns>
        private static Dictionary<string, string> GetToolDescriptions( IEnumerable<AISkillTool> tools )
        {
            if ( tools == null )
            {
                return new Dictionary<string, string>();
            }

            return tools
                .Where( t => t != null && t.Description.IsNotNullOrWhiteSpace() )
                .ToDictionary( t => t.Guid.ToString(), t => t.Description );
        }

        /// <summary>
        /// Gets the agent skill for an edit action and makes sure the current
        /// person is allowed to edit the agent that the skill belongs to.
        /// </summary>
        /// <param name="agentSkillGuid">The unique identifier of the agent skill.</param>
        /// <param name="agentSkill">On return, contains the agent skill.</param>
        /// <param name="error">On return, contains the error to send to the client if the skill cannot be edited.</param>
        /// <returns><c>true</c> if the agent skill can be edited; otherwise <c>false</c>.</returns>
        private bool TryGetAgentSkillForEditAction( Guid agentSkillGuid, out AIAgentSkill agentSkill, out BlockActionResult error )
        {
            agentSkill = new AIAgentSkillService( RockContext ).Get( agentSkillGuid );
            error = null;

            if ( agentSkill == null )
            {
                error = ActionNotFound( "That skill was not found." );
                return false;
            }

            if ( agentSkill.AIAgent == null || !agentSkill.AIAgent.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                error = ActionBadRequest( $"Not authorized to edit {AIAgent.FriendlyTypeName}." );
                agentSkill = null;
                return false;
            }

            return true;
        }

        #endregion

        #region Block Actions

        /// <summary>
        /// Gets the box that will contain all the information needed to begin
        /// the edit operation.
        /// </summary>
        /// <param name="key">The identifier of the entity to be edited.</param>
        /// <returns>A box that contains the entity and any other information required.</returns>
        [BlockAction]
        public BlockActionResult Edit( string key )
        {
            if ( !TryGetEntityForEditAction( key, out var entity, out var actionError ) )
            {
                return actionError;
            }

            var bag = GetEntityBagForEdit( entity );

            return ActionOk( new ValidPropertiesBox<AIAgentBag>
            {
                Bag = bag,
                ValidProperties = bag.GetType().GetProperties().Select( p => p.Name ).ToList()
            } );
        }

        /// <summary>
        /// Saves the entity contained in the box.
        /// </summary>
        /// <param name="box">The box that contains all the information required to save.</param>
        /// <returns>A new entity bag to be used when returning to view mode, or the URL to redirect to after creating a new entity.</returns>
        [BlockAction]
        public BlockActionResult Save( ValidPropertiesBox<AIAgentBag> box )
        {
            var entityService = new AIAgentService( RockContext );

            if ( !TryGetEntityForEditAction( box.Bag.IdKey, out var entity, out var actionError ) )
            {
                return actionError;
            }

            // Update the entity instance from the information in the bag.
            if ( !UpdateEntityFromBox( entity, box ) )
            {
                return ActionBadRequest( "Invalid data." );
            }

            // Ensure everything is valid before saving.
            if ( !ValidateAIAgent( entity, out var validationMessage ) )
            {
                return ActionBadRequest( validationMessage );
            }

            var isNew = entity.Id == 0;

            RockContext.SaveChanges();

            if ( isNew )
            {
                return ActionContent( System.Net.HttpStatusCode.Created, this.GetCurrentPageUrl( new Dictionary<string, string>
                {
                    [PageParameterKey.AIAgentId] = entity.IdKey
                } ) );
            }

            // Ensure navigation properties will work now.
            using ( var rockContext2 = RockApp.Current.CreateRockContext() )
            {
                entity = new AIAgentService( rockContext2 ).Get( entity.Id );

                var bag = GetEntityBagForView( entity );

                return ActionOk( new ValidPropertiesBox<AIAgentBag>
                {
                    Bag = bag,
                    ValidProperties = bag.GetType().GetProperties().Select( p => p.Name ).ToList()
                } );
            }
        }

        /// <summary>
        /// Deletes the specified entity.
        /// </summary>
        /// <param name="key">The identifier of the entity to be deleted.</param>
        /// <returns>A string that contains the URL to be redirected to on success.</returns>
        [BlockAction]
        public BlockActionResult Delete( string key )
        {
            var entityService = new AIAgentService( RockContext );

            if ( !TryGetEntityForEditAction( key, out var entity, out var actionError ) )
            {
                return actionError;
            }

            if ( entity.IsSystem )
            {
                return ActionBadRequest( $"This {AIAgent.FriendlyTypeName} is a system agent and cannot be deleted." );
            }

            if ( !entityService.CanDelete( entity, out var errorMessage ) )
            {
                return ActionBadRequest( errorMessage );
            }

            entityService.Delete( entity );
            RockContext.SaveChanges();

            return ActionOk( this.GetParentPageUrl() );
        }

        #endregion

        #region Agent Skill Block Actions

        /// <summary>
        /// Starts an edit operation of an existing agent skill. This will return
        /// the data required to open the UI for editing.
        /// </summary>
        /// <param name="agentSkillGuid">The unique identifier of the agent skill record.</param>
        /// <returns>A bag that contains the data required to edit the skill configuration.</returns>
        [BlockAction]
        public BlockActionResult EditSkill( Guid agentSkillGuid )
        {
            if ( !TryGetAgentSkillForEditAction( agentSkillGuid, out var agentSkill, out var actionError ) )
            {
                return actionError;
            }

            var response = new EditSkillResponseBag();

            if ( agentSkill.AISkill.CodeEntityType != null )
            {
                var component = _agentSkillContainer.CreateInstance( agentSkill.AISkill.CodeEntityType.Guid );
                var definition = component?.GetComponentDefinition( new Dictionary<string, string>(), RockContext, RequestContext );

                response.ComponentDefinition = definition;
            }

            response.Skill = GetSkillBag( agentSkill, true );
            response.AvailableTools = agentSkill.AISkill.AISkillTools
                .ToListItemBagList();
            response.ToolDescriptions = GetToolDescriptions( agentSkill.AISkill.AISkillTools );

            return ActionOk( response );
        }

        /// <summary>
        /// Removes a skill from the agent. This will delete the <see cref="AIAgentSkill"/>
        /// record, not the <see cref="AISkill"/> itself.
        /// </summary>
        /// <param name="agentSkillGuid">The unique identifier of the agent skill to be removed.</param>
        /// <returns>A response that indicates if the skill was removed or not.</returns>
        [BlockAction]
        public BlockActionResult RemoveSkill( Guid agentSkillGuid )
        {
            var agentSkillService = new AIAgentSkillService( RockContext );

            if ( !TryGetAgentSkillForEditAction( agentSkillGuid, out var agentSkill, out var actionError ) )
            {
                return actionError;
            }

            agentSkillService.Delete( agentSkill );
            RockContext.SaveChanges();

            return ActionOk();
        }

        /// <summary>
        /// Saves the skill configuration for the agent. This will create a new
        /// <see cref="AIAgentSkill"/> record if required, otherwise an existing
        /// one will be updated.
        /// </summary>
        /// <param name="key">The key that identifies the agent the skill should be attached to.</param>
        /// <param name="bag">The configuration data for the skill.</param>
        /// <returns>A bag that represents the skill for viewing purposes.</returns>
        [BlockAction]
        public BlockActionResult SaveSkill( string key, AgentSkillBag bag )
        {
            var agentSkillService = new AIAgentSkillService( RockContext );
            var skillService = new AISkillService( RockContext );

            if ( !TryGetEntityForEditAction( key, out var agent, out var actionError ) )
            {
                return actionError;
            }

            var agentSkill = agentSkillService.Get( bag.Guid );

            // An existing skill may only be updated on the agent it belongs to.
            if ( agentSkill != null && agentSkill.AIAgentId != agent.Id )
            {
                return ActionBadRequest( "That skill was not found." );
            }

            if ( agentSkill == null )
            {
                if ( !ChatShippedObjects.IsOffered( bag.SkillGuid ) )
                {
                    return ActionBadRequest( "That skill can be added once chat is on." );
                }

                var skill = skillService.Get( bag.SkillGuid );

                agentSkill = new AIAgentSkill
                {
                    AIAgentId = agent.Id,
                    AISkillId = skill.Id,
                    AISkill = skill
                };

                agentSkillService.Add( agentSkill );
            }

            var settings = agentSkill.GetAdditionalSettings<AgentSkillSettings>();

            settings.EnabledTools = bag.EnabledTools;

            if ( agentSkill.AISkill.CodeEntityTypeId.HasValue )
            {
                var entityType = EntityTypeCache.Get( agentSkill.AISkill.CodeEntityTypeId.Value, RockContext );
                var skill = _agentSkillContainer.CreateInstance( entityType.Guid );

                if ( skill != null )
                {
                    settings.ConfigurationValues = skill.GetPrivateConfiguration( bag.ConfigurationValues ?? new Dictionary<string, string>(), RockContext, RequestContext );
                }
            }

            agentSkill.SetAdditionalSettings( settings );

            RockContext.SaveChanges();

            return ActionOk( GetSkillBag( agentSkill, false ) );
        }

        /// <summary>
        /// Gets the <see cref="DynamicComponentDefinitionBag"/> that describes
        /// the UI component that will handle the configuration of the skill.
        /// </summary>
        /// <param name="agentKey">The key of the agent the skill is being configured on, or empty for a new agent.</param>
        /// <param name="skillGuid">The unique identifier of the skill.</param>
        /// <returns>A bag that contains the component definition.</returns>
        [BlockAction]
        public BlockActionResult GetSkillComponentDefinition( string agentKey, Guid skillGuid )
        {
            if ( !TryGetEntityForEditAction( agentKey, out _, out var actionError ) )
            {
                return actionError;
            }

            var skill = new AISkillService( RockContext ).Get( skillGuid );

            if ( skill == null )
            {
                return ActionNotFound( "That skill was not found." );
            }

            var response = new GetComponentDefinitionResponseBag();

            if ( skill.CodeEntityType != null )
            {
                var component = _agentSkillContainer.CreateInstance( skill.CodeEntityType.Guid );
                var definition = component?.GetComponentDefinition( new Dictionary<string, string>(), RockContext, RequestContext );

                response.ComponentDefinition = definition;
                response.ConfigurationValues = component?.GetPublicConfiguration( new Dictionary<string, string>(), RockContext, RequestContext );
            }

            response.AvailableTools = skill.AISkillTools
                .ToListItemBagList();
            response.ToolDescriptions = GetToolDescriptions( skill.AISkillTools );

            return ActionOk( response );
        }

        /// <summary>
        /// Executes a request from the UI component to be processed by the
        /// server component. This is used to load additional information after
        /// the component has been initialized.
        /// </summary>
        /// <param name="agentKey">The key of the agent the skill is being configured on, or empty for a new agent.</param>
        /// <param name="skillGuid">The unique identifier of the skill.</param>
        /// <param name="request">The object that describes the parameters of the request.</param>
        /// <param name="securityGrantToken">The security grant token that was created when the component was initialized.</param>
        /// <returns>The response from the server component.</returns>
        [BlockAction]
        public BlockActionResult ExecuteSkillComponentRequest( string agentKey, Guid skillGuid, Dictionary<string, string> request, string securityGrantToken )
        {
            if ( !TryGetEntityForEditAction( agentKey, out _, out var actionError ) )
            {
                return actionError;
            }

            var skill = new AISkillService( RockContext ).Get( skillGuid );

            if ( skill == null )
            {
                return ActionNotFound( "That skill was not found." );
            }

            if ( skill.CodeEntityType == null )
            {
                return ActionOk( ( Dictionary<string, string> ) null );
            }

            var securityGrant = SecurityGrant.FromToken( securityGrantToken ) ?? new SecurityGrant();
            var component = _agentSkillContainer.CreateInstance( skill.CodeEntityType.Guid );

            var result = component?.ExecuteComponentRequest( request, securityGrant, RockContext, RequestContext );

            return ActionOk( result );
        }

        #endregion
    }
}
