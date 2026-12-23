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
using System.Linq;

using Rock.AI.Agent;
using Rock.Attribute;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Obsidian.UI;
using Rock.Security;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.AI.AIAgentList;
using Rock.Web.Cache;

namespace Rock.Blocks.AI
{
    /// <summary>
    /// Displays a list of ai agents.
    /// </summary>

    [DisplayName( "AI Agent List" )]
    [Category( "AI" )]
    [Description( "Displays a list of ai agents." )]
    [IconCssClass( "fa fa-list" )]
    [SupportedSiteTypes( SiteType.Web )]

    [LinkedPage( "Detail Page",
        Description = "The page that will show the ai agent details.",
        Key = AttributeKey.DetailPage )]

    [SystemGuid.EntityTypeGuid( "35f161d4-de63-49ef-af8a-b67cd7a755c6" )]
    [SystemGuid.BlockTypeGuid( "4831074f-7b99-404e-b842-776b74765de5" )]
    [CustomizedGrid]
    public class AIAgentList : RockEntityListBlockType<AIAgent>
    {
        #region Keys

        private static class AttributeKey
        {
            public const string DetailPage = "DetailPage";
        }

        private static class NavigationUrlKey
        {
            public const string DetailPage = "DetailPage";
        }

        #endregion Keys

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = new ListBlockBox<AIAgentListOptionsBag>();
            var builder = GetGridBuilder();

            box.IsAddEnabled = GetIsAddEnabled();
            box.IsDeleteEnabled = true;
            box.ExpectedRowCount = null;
            box.NavigationUrls = GetBoxNavigationUrls();
            box.Options = GetBoxOptions();
            box.GridDefinition = builder.BuildDefinition();

            return box;
        }

        /// <summary>
        /// Gets the box options required for the component to render the list.
        /// </summary>
        /// <returns>The options that provide additional details to the block.</returns>
        private AIAgentListOptionsBag GetBoxOptions()
        {
            var options = new AIAgentListOptionsBag();

            return options;
        }

        /// <summary>
        /// Determines if the add button should be enabled in the grid.
        /// <summary>
        /// <returns>A boolean value that indicates if the add button should be enabled.</returns>
        private bool GetIsAddEnabled()
        {
            var entity = new AIAgent();

            return entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson );
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            return new Dictionary<string, string>
            {
                [NavigationUrlKey.DetailPage] = this.GetLinkedPageUrl( AttributeKey.DetailPage, "AIAgentId", "((Key))" )
            };
        }

        /// <inheritdoc/>
        protected override IQueryable<AIAgent> GetListQueryable( RockContext rockContext )
        {
            var agents = base.GetListQueryable( rockContext );
            var chatAssistantGuid = ChatAiAccess.AppAgentGuid.AsGuid();

            return ChatShippedObjects.IsOffered( chatAssistantGuid )
                ? agents
                : agents.Where( a => a.Guid != chatAssistantGuid );
        }

        /// <inheritdoc/>
        protected override IQueryable<AIAgent> GetOrderedListQueryable( IQueryable<AIAgent> queryable, RockContext rockContext )
        {
            return queryable.OrderBy( a => a.Name );
        }

        /// <inheritdoc/>
        protected override GridBuilder<AIAgent> GetGridBuilder()
        {
            return new GridBuilder<AIAgent>()
                .WithBlock( this )
                .AddTextField( "idKey", a => a.IdKey )
                .AddTextField( "name", a => a.Name )
                .AddTextField( "description", a => a.Description )
                .AddTextField( "role", a => a.AgentType == AgentType.Chat ? a.GetAdditionalSettings<ChatAgentSettings>().Role.ToString() : string.Empty )
                .AddTextField( "type", a => a.AgentType.GetDisplayName() )
                .AddTextField( "audience", a => a.AudienceType.GetDisplayName() )
                .AddField( "isSystem", a => a.IsSystem )
                .AddField( "isSecurityDisabled", a => !a.IsAuthorized( Authorization.ADMINISTRATE, RequestContext.CurrentPerson ) );
        }

        #endregion

        #region Block Actions

        /// <summary>
        /// Deletes the specified entity.
        /// </summary>
        /// <param name="key">The identifier of the entity to be deleted.</param>
        /// <returns>An empty result that indicates if the operation succeeded.</returns>
        [BlockAction]
        public BlockActionResult Delete( string key )
        {
            var entityService = new AIAgentService( RockContext );
            var entity = entityService.Get( key, !PageCache.Layout.Site.DisablePredictableIds );

            if ( entity == null )
            {
                return ActionBadRequest( $"{AIAgent.FriendlyTypeName} not found." );
            }

            if ( !entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( $"Not authorized to delete {AIAgent.FriendlyTypeName}." );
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

            return ActionOk();
        }

        #endregion
    }
}
