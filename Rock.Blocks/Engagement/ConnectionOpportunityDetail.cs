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
using System.Data.Entity;
using System.Linq;

using Rock;
using Rock.Attribute;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Enums.Connection;
using Rock.Security;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Engagement.ConnectionOpportunityDetail;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Blocks.Engagement
{
    /// <summary>
    /// Displays the details of a particular connection opportunity.
    /// </summary>

    [DisplayName( "Connection Opportunity Detail" )]
    [Category( "Engagement" )]
    [Description( "Displays the details of a particular connection opportunity." )]
    [IconCssClass( "ti ti-question-mark" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    #region Block Attributes

    #endregion

    [Rock.SystemGuid.EntityTypeGuid( "B51A4229-1C36-4D62-8EC6-97BB300BCDB2" )]
    // was [Rock.SystemGuid.BlockTypeGuid( "81567935-EFF8-4B19-B140-6F14FE0B896F" )]
    [Rock.SystemGuid.BlockTypeGuid( "216E2EE6-4E2D-4D0F-AA36-AB808F565C48" )]
    public class ConnectionOpportunityDetail : RockEntityDetailBlockType<ConnectionOpportunity, ConnectionOpportunityBag>, IBreadCrumbBlock
    {
        #region Keys

        private static class PageParameterKey
        {
            public const string ConnectionOpportunityId = "ConnectionOpportunityId";
            public const string ConnectionTypeId = "ConnectionTypeId";
        }

        private static class NavigationUrlKey
        {
            public const string ParentPage = "ParentPage";
        }

        private static class EntityKey
        {
            public const string PlacementGroupConfig = "PlacementGroupConfig";
            public const string PlacementGroup = "PlacementGroup";
            public const string ConnectorGroup = "ConnectorGroup";
            public const string ConnectionWorkflow = "ConnectionWorkflow";
        }

        #endregion Keys

        #region Fields

        private bool _hasAnyDefaultConnectors;
        private ConnectionTypeCache _connectionTypeCache;

        #endregion Fields

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = new DetailBlockBox<ConnectionOpportunityBag, ConnectionOpportunityDetailOptionsBag>();

            var initialEntity = SetBoxInitialEntityState( box );

            box.NavigationUrls = GetBoxNavigationUrls();
            box.Options = GetBoxOptions( box.IsEditable );

            // Only show the Delete button to people the Delete action will allow.
            box.Options.IsDeleteVisible = box.IsEditable
                && initialEntity != null
                && initialEntity.Id != 0
                && IsAuthorizedToDelete( initialEntity );

            return box;
        }

        /// <summary>
        /// Gets the box options required for the component to render the view
        /// or edit the entity.
        /// </summary>
        /// <param name="isEditable"><c>true</c> if the entity is editable; otherwise <c>false</c>.</param>
        /// <returns>The options that provide additional details to the block.</returns>
        private ConnectionOpportunityDetailOptionsBag GetBoxOptions( bool isEditable )
        {
            var options = new ConnectionOpportunityDetailOptionsBag();

            var connectionType = GetConnectionType();

            options.IsFutureFollowupEnabled = connectionType?.EnableFutureFollowup ?? false;
            options.DueDateCalculationMode = connectionType?.DueDateCalculationMode;
            options.IsGroupPlacementEnabled = connectionType?.EnabledFeatures.HasFlag( EnabledFeatureFlags.GroupPlacement ) ?? false;
            options.IsReOrderColumnVisible = BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson );

            options.AllActiveCampuses = CampusCache.All()
                .Where( c => c.IsActive ?? true )
                .OrderBy( c => c.Order )
                .ThenBy( c => c.Name )
                .ToListItemBagList();

            return options;
        }

        /// <summary>
        /// Gets the connection type cache based on the current page parameter.
        /// </summary>
        /// <returns>The connection type cache, or <c>null</c> if not found.</returns>
        private ConnectionTypeCache GetConnectionType()
        {
            if ( _connectionTypeCache == null )
            {
                _connectionTypeCache = ConnectionTypeCache.Get( PageParameter( PageParameterKey.ConnectionTypeId ), !PageCache.Layout.Site.DisablePredictableIds );
            }

            return _connectionTypeCache;
        }

        /// <summary>
        /// Determines whether the connection type from the page parameter is
        /// missing or can be viewed by the current person.
        /// </summary>
        /// <returns><c>true</c> if there is no connection type or the person can view it; otherwise <c>false</c>.</returns>
        private bool IsConnectionTypeViewable()
        {
            var connectionType = GetConnectionType();

            return connectionType == null
                || connectionType.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson );
        }

        /// <summary>
        /// Gets the connection request attributes that are scoped to the specified connection opportunity.
        /// </summary>
        /// <param name="connectionOpportunityId">The identifier of the connection opportunity.</param>
        /// <returns>A list of <see cref="Model.Attribute"/> entities ordered for display.</returns>
        private List<Model.Attribute> GetConnectionRequestAttributes( string connectionOpportunityId )
        {
            return new AttributeService( RockContext ).GetByEntityTypeId( new ConnectionRequest().TypeId, true ).AsQueryable()
                .Where( a =>
                    a.EntityTypeQualifierColumn.Equals( "ConnectionOpportunityId", StringComparison.OrdinalIgnoreCase ) &&
                    a.EntityTypeQualifierValue.Equals( connectionOpportunityId ) )
                .OrderBy( a => a.Order )
                .ThenBy( a => a.Name )
                .ToList();
        }

		/// <summary>
		/// Gets the connection request attributes that are inherited from the specified connection type.
		/// </summary>
		/// <param name="connectionTypeId">The identifier of the connection type.</param>
		/// <returns>A list of inherited attribute bags describing the attributes.</returns>
        private List<InheritedAttributeBag> GetInheritedConnectionRequestAttributes( string connectionTypeId )
        {
            var entityTypeId = new ConnectionRequest().TypeId;

            var inheritedAttributes = new AttributeService( RockContext ).GetByEntityTypeId( new ConnectionRequest().TypeId, true ).AsQueryable()
                .Where( a =>
                    a.EntityTypeQualifierColumn.Equals( "ConnectionTypeId", StringComparison.OrdinalIgnoreCase ) &&
                    a.EntityTypeQualifierValue.Equals( connectionTypeId ) )
                .OrderBy( a => a.Order )
                .ThenBy( a => a.Name )
                .Select( a => new InheritedAttributeBag
                {
                    Name = a.Name,
                    Description = a.Description,
                    Key = a.Key,
                    Guid = a.Guid
                } )
                .ToList();

            return inheritedAttributes;
        }

		/// <summary>
		/// Gets the campuses configured for the specified connection opportunity and notes if any have a default connector assigned.
		/// </summary>
		/// <param name="connectionOpportunityId">The identifier of the connection opportunity.</param>
		/// <returns>A list of campus list items.</returns>
        private List<ListItemBag> GetConnectionOpportunityCampuses( int connectionOpportunityId )
        {
            var campusData = new ConnectionOpportunityCampusService( RockContext ).Queryable()
                .Include( coc => coc.Campus )
                .Where( coc => coc.ConnectionOpportunityId == connectionOpportunityId )
                .Select( coc => new
                {
                    Campus = coc.Campus != null
                        ? new ListItemBag { Value = coc.Campus.Guid.ToString(), Text = coc.Campus.Name }
                        : null,
                    DefaultConnectorPersonAliasId = coc.DefaultConnectorPersonAliasId
                } )
                .ToList();

            _hasAnyDefaultConnectors = campusData.Any( c => c.DefaultConnectorPersonAliasId.HasValue );

            return campusData.Select( c => c.Campus ).Where( c => c != null ).ToList();
        }
		/// <summary>
		/// Gets the existing default connectors for campuses, filtered to ensure they are active members
		/// of a connector group associated to this connection opportunity.
		/// </summary>
		/// <param name="connectionOpportunityId">The identifier of the connection opportunity.</param>
		/// <returns>A dictionary mapping campus Guid string to the default connector person alias as a <see cref="ListItemBag"/>.</returns>
        private Dictionary<Guid, ListItemBag> GetDefaultConnectors( int connectionOpportunityId )
        {
            var connectorGroupIds = new ConnectionOpportunityConnectorGroupService( RockContext ).Queryable()
                .Where( cg => cg.ConnectionOpportunityId == connectionOpportunityId )
                .Select( cg => cg.ConnectorGroupId )
                .ToList();

            var query = new ConnectionOpportunityCampusService( RockContext ).Queryable()
                .Include( coc => coc.Campus )
                .Include( coc => coc.DefaultConnectorPersonAlias.Person )
                .Where( coc =>
                    coc.ConnectionOpportunityId == connectionOpportunityId &&
                    coc.DefaultConnectorPersonAliasId.HasValue &&
                    coc.DefaultConnectorPersonAlias.Person != null )
                .Join(
                    new GroupMemberService( RockContext ).Queryable(),
                    coc => coc.DefaultConnectorPersonAlias.PersonId,
                    gm => gm.PersonId,
                    ( coc, gm ) => new { coc, gm } )
                .Where( j =>
                    connectorGroupIds.Contains( j.gm.GroupId ) &&
                    j.gm.GroupMemberStatus == GroupMemberStatus.Active )
                .Select( j => new
                {
                    CampusGuid = j.coc.Campus.Guid,
                    AliasId = j.coc.DefaultConnectorPersonAlias.Id,
                    j.coc.DefaultConnectorPersonAlias.Person.NickName,
                    j.coc.DefaultConnectorPersonAlias.Person.FirstName,
                    j.coc.DefaultConnectorPersonAlias.Person.LastName
                } )
                .Distinct()
                .ToList()
                .ToDictionary(
                    k => k.CampusGuid,
                    v => new ListItemBag
                    {
                        Value = v.AliasId.ToString(),
                        Text = $"{( v.NickName ?? v.FirstName ?? "" )} {v.LastName ?? ""}"
                    } );

            return query;
        }

        /// <summary>
        /// Saves the connection request attributes for this connection opportunity
        /// </summary>
        /// <param name="entityTypeId">The entity type identifier whose attributes are being edited.</param>
        /// <param name="qualifierColumn">The attribute qualifier column.</param>
        /// <param name="qualifierValue">The qualifier value.</param>
        /// <param name="connectionRequestAttributes">The attributes as edited in the UI.</param>
        private void SaveConnectionRequestAttributes( int entityTypeId, string qualifierColumn, string qualifierValue, List<PublicEditableAttributeBag> connectionRequestAttributes )
        {
            // Get the existing attributes for this entity type and qualifier value
            var attributeService = new AttributeService( RockContext );
            var attributes = attributeService.GetByEntityTypeQualifier( entityTypeId, qualifierColumn, qualifierValue, true ).ToList();

            // Delete any of those attributes that were removed in the UI
            var remainingAttributeGuids = connectionRequestAttributes.Select( a => a.Guid );
            foreach ( var attr in attributes.Where( a => !remainingAttributeGuids.Contains( a.Guid ) ) )
            {
                attributeService.Delete( attr );
                RockContext.SaveChanges();
            }

            // The attributes are coming from the frontend already sorted in the correct order. 
            int attributeOrder = 0;
            foreach ( var attrBag in connectionRequestAttributes )
            {
                var attr = Helper.SaveAttributeEdits( attrBag, entityTypeId, qualifierColumn, qualifierValue, RockContext );
                if ( attr != null )
                {
                    attr.Order = attributeOrder++;
                }
            }

            RockContext.SaveChanges();
        }

        /// <summary>
        /// Determines whether a posted reference to another entity is allowed.
        /// An empty value and the value the row already stores are always allowed;
        /// anything else requires the current person to be authorized for one of the
        /// actions, or to be able to view the entity when no actions are given.
        /// </summary>
        /// <typeparam name="T">The type of entity the reference points to.</typeparam>
        /// <param name="posted">The reference posted by the client.</param>
        /// <param name="currentId">The identifier the existing row already stores, if any.</param>
        /// <param name="actions">The actions that allow the reference, any one is enough. Defaults to <see cref="Authorization.VIEW"/>.</param>
        /// <returns><c>true</c> if the reference is allowed; otherwise <c>false</c>.</returns>
        private bool IsPostedReferenceAllowed<T>( ListItemBag posted, int? currentId, params string[] actions ) where T : Model<T>, new()
        {
            var guid = posted?.Value.AsGuidOrNull();

            if ( !guid.HasValue )
            {
                return true;
            }

            var item = new Service<T>( RockContext ).Get( guid.Value );

            if ( item == null )
            {
                return false;
            }

            if ( item.Id == currentId )
            {
                return true;
            }

            if ( actions == null || actions.Length == 0 )
            {
                actions = new[] { Authorization.VIEW };
            }

            return actions.Any( action => item.IsAuthorized( action, RequestContext.CurrentPerson ) );
        }

        /// <summary>
        /// Validates the workflow types and data views posted by the client
        /// against what the current person is allowed to select.
        /// </summary>
        /// <param name="box">The box that contains the posted values.</param>
        /// <param name="entity">The connection opportunity being saved.</param>
        /// <param name="errorMessage">On <c>false</c> return, contains the error message.</param>
        /// <returns><c>true</c> if every posted reference is allowed; otherwise <c>false</c>.</returns>
        private bool TryValidatePostedWorkflowReferences( ValidPropertiesBox<ConnectionOpportunityBag> box, ConnectionOpportunity entity, out string errorMessage )
        {
            errorMessage = null;

            if ( !box.IsValidProperty( nameof( box.Bag.ConnectionWorkflows ) ) )
            {
                return true;
            }

            var currentWorkflows = new ConnectionWorkflowService( RockContext ).Queryable()
                .Where( wf => wf.ConnectionOpportunityId == entity.Id )
                .ToList()
                .ToDictionary( wf => wf.Guid );

            foreach ( var bag in ( box.Bag.ConnectionWorkflows ?? new List<ConnectionWorkflowBag>() ).Where( b => b != null ) )
            {
                currentWorkflows.TryGetValue( bag.Guid, out var current );

                var isAllowed = IsPostedReferenceAllowed<WorkflowType>( bag.WorkflowType, current?.WorkflowTypeId );

                // The save ignores the data views for any trigger other than Manual.
                if ( isAllowed && bag.TriggerType == ConnectionWorkflowTriggerType.Manual )
                {
                    isAllowed = IsPostedReferenceAllowed<DataView>( bag.IncludeDataViewId, current?.IncludeDataViewId )
                        && IsPostedReferenceAllowed<DataView>( bag.ExcludeDataViewId, current?.ExcludeDataViewId );
                }

                if ( !isAllowed )
                {
                    errorMessage = "One or more selected workflow types or data views are not available.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Validates the placement groups and connector groups posted by the client
        /// against what the current person is allowed to select and the placement
        /// group types the opportunity is configured for.
        /// </summary>
        /// <param name="box">The box that contains the posted values.</param>
        /// <param name="entity">The connection opportunity being saved.</param>
        /// <param name="errorMessage">On <c>false</c> return, contains the error message.</param>
        /// <returns><c>true</c> if every posted group is allowed; otherwise <c>false</c>.</returns>
        private bool TryValidatePostedGroups( ValidPropertiesBox<ConnectionOpportunityBag> box, ConnectionOpportunity entity, out string errorMessage )
        {
            errorMessage = null;

            if ( box.IsValidProperty( nameof( box.Bag.ConnectorGroups ) ) )
            {
                var currentConnectorGroups = new ConnectionOpportunityConnectorGroupService( RockContext ).Queryable()
                    .Where( g => g.ConnectionOpportunityId == entity.Id )
                    .ToList()
                    .ToDictionary( g => g.Guid );

                foreach ( var bag in ( box.Bag.ConnectorGroups ?? new List<ConnectorGroupBag>() ).Where( b => b != null ) )
                {
                    currentConnectorGroups.TryGetValue( bag.Guid, out var current );

                    if ( !IsPostedReferenceAllowed<Rock.Model.Group>( bag.ConnectorGroup, current?.ConnectorGroupId ) )
                    {
                        errorMessage = "One or more selected groups are not available.";
                        return false;
                    }
                }
            }

            // The save only stores placement groups when the connection type has group placement enabled.
            var connectionType = ConnectionTypeCache.Get( entity.ConnectionTypeId );
            var isGroupPlacementEnabled = connectionType?.EnabledFeatures.HasFlag( EnabledFeatureFlags.GroupPlacement ) ?? false;

            // The configs are checked before the placement groups so they are still checked when posted alone.
            if ( isGroupPlacementEnabled && box.IsValidProperty( nameof( box.Bag.PlacementGroupConfigs ) ) )
            {
                var currentConfigs = new ConnectionOpportunityGroupConfigService( RockContext ).Queryable()
                    .Where( c => c.ConnectionOpportunityId == entity.Id )
                    .ToList()
                    .ToDictionary( c => c.Guid );

                foreach ( var bag in ( box.Bag.PlacementGroupConfigs ?? new List<PlacementGroupConfigBag>() ).Where( b => b != null && b.UseAllGroupsOfType ) )
                {
                    currentConfigs.TryGetValue( bag.Guid, out var current );

                    // Same type resolution as the save: the posted type, else the stored one.
                    var groupTypeId = bag.GroupType?.GetEntityId<GroupType>( RockContext ) ?? current?.GroupTypeId;

                    if ( current != null && current.UseAllGroupsOfType && current.GroupTypeId == groupTypeId )
                    {
                        continue;
                    }

                    var groupType = groupTypeId.HasValue ? GroupTypeCache.Get( groupTypeId.Value ) : null;
                    var person = RequestContext.CurrentPerson;

                    if ( groupType == null
                        || !( groupType.IsAuthorized( Authorization.EDIT, person ) || groupType.IsAuthorized( Authorization.MANAGE_MEMBERS, person ) ) )
                    {
                        errorMessage = "One or more selected group types are not available to use all groups of the type.";
                        return false;
                    }
                }
            }

            if ( !isGroupPlacementEnabled || !box.IsValidProperty( nameof( box.Bag.PlacementGroups ) ) )
            {
                return true;
            }

            // Specific groups are only allowed for the group types that do not use all groups of the type.
            List<int> allowedGroupTypeIds;

            if ( box.IsValidProperty( nameof( box.Bag.PlacementGroupConfigs ) ) )
            {
                allowedGroupTypeIds = ( box.Bag.PlacementGroupConfigs ?? new List<PlacementGroupConfigBag>() )
                    .Where( c => c != null && !c.UseAllGroupsOfType )
                    .Select( c => c.GroupType?.GetEntityId<GroupType>( RockContext ) )
                    .Where( id => id.HasValue )
                    .Select( id => id.Value )
                    .ToList();
            }
            else
            {
                allowedGroupTypeIds = new ConnectionOpportunityGroupConfigService( RockContext ).Queryable()
                    .Where( c => c.ConnectionOpportunityId == entity.Id && !c.UseAllGroupsOfType )
                    .Select( c => c.GroupTypeId )
                    .ToList();
            }

            var currentPlacementGroups = new ConnectionOpportunityGroupService( RockContext ).Queryable()
                .Where( g => g.ConnectionOpportunityId == entity.Id )
                .ToList()
                .ToDictionary( g => g.Guid );

            var groupService = new GroupService( RockContext );

            foreach ( var bag in ( box.Bag.PlacementGroups ?? new List<PlacementGroupBag>() ).Where( b => b != null ) )
            {
                var groupGuid = bag.Group?.Value.AsGuidOrNull();

                if ( !groupGuid.HasValue )
                {
                    continue;
                }

                currentPlacementGroups.TryGetValue( bag.Guid, out var current );

                if ( !IsPostedReferenceAllowed<Rock.Model.Group>( bag.Group, current?.GroupId, Authorization.EDIT, Authorization.MANAGE_MEMBERS ) )
                {
                    errorMessage = "One or more selected groups are not available.";
                    return false;
                }

                // Only new or changed groups are checked so an opportunity that already lists a
                // group keeps saving. The group's own type is used, never the type in the posted bag.
                var group = groupService.Get( groupGuid.Value );

                if ( group.Id != current?.GroupId && !allowedGroupTypeIds.Contains( group.GroupTypeId ) )
                {
                    errorMessage = "One or more of the selected groups is not one of the configured group types that allow specifying a group.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Validates the ConnectionOpportunity for any final information that might not be
        /// valid after storing all the data from the client.
        /// </summary>
        /// <param name="connectionOpportunity">The ConnectionOpportunity to be validated.</param>
        /// <param name="errorMessage">On <c>false</c> return, contains the error message.</param>
        /// <returns><c>true</c> if the ConnectionOpportunity is valid, <c>false</c> otherwise.</returns>
        private bool ValidateConnectionOpportunity( ConnectionOpportunity connectionOpportunity, out string errorMessage )
        {
            errorMessage = null;
            var connectionType = GetConnectionType();

            if ( connectionType?.DueDateCalculationMode == DueDateCalculationMode.FixedDaysFromStartOpportunityLevel )
            {
                if ( connectionOpportunity.RequestDueDateOffsetInDays.HasValue && connectionOpportunity.RequestDueDateOffsetInDays <= 0 )
                {
                    errorMessage = "The 'Request Due Duration' must be greater than 0.";
                    return false;
                }

                if ( connectionOpportunity.RequestDueSoonOffsetInDays.HasValue && connectionOpportunity.RequestDueSoonOffsetInDays <= 0 )
                {
                    errorMessage = "The 'Due Soon Window' must be greater than 0.";
                    return false;
                }

                if ( connectionOpportunity.RequestDueSoonOffsetInDays.HasValue &&
                     connectionOpportunity.RequestDueDateOffsetInDays.HasValue &&
                     connectionOpportunity.RequestDueSoonOffsetInDays.Value > connectionOpportunity.RequestDueDateOffsetInDays.Value )
                {
                    errorMessage = "The 'Due Soon Window' cannot be greater than the 'Request Due Duration'.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Synchronizes related entities for a connection opportunity by comparing existing entities
        /// with incoming data, deleting removed items, and adding or updating entities as needed.
        /// </summary>
        /// <typeparam name="TEntity">The entity type being synchronized.</typeparam>
        /// <typeparam name="TBag">The bag type containing the incoming data.</typeparam>
        /// <typeparam name="TKey">The key type used to identify entities.</typeparam>
        /// <param name="service">The Rock service for the entity type.</param>
        /// <param name="existingEntitiesQuery">Query to retrieve existing entities (already filtered by ConnectionOpportunityId).</param>
        /// <param name="incomingBags">The collection of incoming bag objects from the UI.</param>
        /// <param name="existingKeySelector">Function to extract the key from existing entities.</param>
        /// <param name="incomingKeySelector">Function to extract the key from incoming bags.</param>
        /// <param name="createNew">Function to create a new entity instance from a bag.</param>
        /// <param name="updateEntity">Action to update an entity's properties from a bag.</param>
        private void SyncRelatedEntities<TEntity, TBag, TKey>(
            Service<TEntity> service,
            IQueryable<TEntity> existingEntitiesQuery,
            IEnumerable<TBag> incomingBags,
            Func<TEntity, TKey> existingKeySelector,
            Func<TBag, TKey> incomingKeySelector,
            Func<TBag, TEntity> createNew,
            Action<TEntity, TBag> updateEntity )
            where TEntity : Entity<TEntity>, new()
        {
            // Load existing entities from database
            var existingEntities = existingEntitiesQuery.ToList();

            var existingByKey = existingEntities.ToDictionary( existingKeySelector );

            var incomingList = ( incomingBags ?? Enumerable.Empty<TBag>() ).ToList();
            var incomingKeys = incomingList.Select( incomingKeySelector ).ToHashSet();

            // Delete entities that are no longer in the incoming set
            foreach ( var entity in existingEntities.Where( e => !incomingKeys.Contains( existingKeySelector( e ) ) ).ToList() )
            {
                service.Delete( entity );
            }

            // Add or update entities based on incoming data
            foreach ( var bag in incomingList )
            {
                var key = incomingKeySelector( bag );
                TEntity entity;

                if ( !existingByKey.TryGetValue( key, out entity ) )
                {
                    entity = createNew( bag );
                    service.Add( entity );
                }

                updateEntity( entity, bag );
            }
        }

        /// <summary>
        /// Updates the default connector person alias for campuses based on the incoming data.
        /// Validates that the default connector is an active member of a connector group.
        /// </summary>
        /// <param name="entity">The connection opportunity entity.</param>
        /// <param name="defaultConnectors">Dictionary mapping campus Guid strings to person alias ListItemBags.</param>
        /// <param name="existingCampusesByCampusGuid">Dictionary of existing ConnectionOpportunityCampus entities keyed by Campus Guid.</param>
        private void UpdateDefaultConnectors(
            ConnectionOpportunity entity,
            Dictionary<Guid, ListItemBag> defaultConnectors,
            Dictionary<Guid, ConnectionOpportunityCampus> existingCampusesByCampusGuid )
        {
            if ( defaultConnectors == null || !defaultConnectors.Any() )
            {
                return;
            }

            // Get connector group IDs for validation
            var connectorGroupIds = new ConnectionOpportunityConnectorGroupService( RockContext ).Queryable()
                .Where( cg => cg.ConnectionOpportunityId == entity.Id )
                .Select( cg => cg.ConnectorGroupId )
                .ToList();

            foreach ( var kvp in defaultConnectors )
            {
                var campusGuid = kvp.Key;

                if ( !existingCampusesByCampusGuid.TryGetValue( campusGuid, out var opportunityCampus ) )
                {
                    continue;
                }

                var personAliasId = kvp.Value?.Value.AsIntegerOrNull();
                if ( personAliasId.HasValue )
                {
                    // Validate that the default connector is an active member of a connector group
                    // ( Should always be true from the initial dropdown options population )
                    var isValidConnector = new GroupMemberService( RockContext ).Queryable()
                        .Include( gm => gm.Person )
                        .Any( gm => gm.Person.PrimaryAliasId == personAliasId
                                && connectorGroupIds.Contains( gm.GroupId )
                                && gm.GroupMemberStatus == GroupMemberStatus.Active );

                    if ( !isValidConnector )
                    {
                        continue;
                    }
                }

                opportunityCampus.DefaultConnectorPersonAliasId = personAliasId;
            }
        }

        /// <summary>
        /// Sets the initial entity state of the box. Populates the Entity or
        /// ErrorMessage properties depending on the entity and permissions.
        /// </summary>
        /// <param name="box">The box to be populated.</param>
        /// <returns>The initial entity that was loaded, or <c>null</c> if it was not found.</returns>
        private ConnectionOpportunity SetBoxInitialEntityState( DetailBlockBox<ConnectionOpportunityBag, ConnectionOpportunityDetailOptionsBag> box )
        {
            var entity = GetInitialEntity();

            if ( entity == null )
            {
                box.ErrorMessage = $"The {ConnectionOpportunity.FriendlyTypeName} was not found.";
                return null;
            }

            /*
                11/23/2026 - MSE

                Block VIEW only lets the person open the page. An existing opportunity
                also needs block EDIT or VIEW on the opportunity itself, the rule the
                WebForms block used before showing details. This is kept separate from
                IsEditable below so a later change to the edit rule does not hide the
                view from block viewers.

                Reason: Do not show a connection opportunity the person is denied.
            */
            var isViewable = BlockCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson )
                && ( entity.Id == 0
                    || BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson )
                    || entity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) );

            // Match the WebForms behavior: editing is allowed by block-level Edit rights or View
            // rights on the connection opportunity itself.
            // A new opportunity also needs VIEW on the page parameter connection
            // type, the same rule the Edit and Save actions use.
            box.IsEditable = ( BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson )
                    || entity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
                && ( entity.Id != 0 || IsConnectionTypeViewable() );

            if ( entity.Id != 0 )
            {
                // Existing entity was found, prepare for view mode by default.
                if ( isViewable )
                {
                    box.Entity = GetEntityBagForView( entity );
                }
                else
                {
                    box.ErrorMessage = EditModeMessage.NotAuthorizedToView( ConnectionOpportunity.FriendlyTypeName );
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
                    box.ErrorMessage = EditModeMessage.NotAuthorizedToEdit( ConnectionOpportunity.FriendlyTypeName );
                }
            }

            PrepareDetailBox( box, entity );

            return entity;
        }

        /// <summary>
        /// Gets the entity bag that is common between both view and edit modes.
        /// </summary>
        /// <param name="entity">The entity to be represented as a bag.</param>
        /// <returns>A <see cref="ConnectionOpportunityBag"/> that represents the entity.</returns>
        private ConnectionOpportunityBag GetCommonEntityBag( ConnectionOpportunity entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var connectionType = new ConnectionTypeService( RockContext ).Get( entity.ConnectionTypeId );
            string connectionTypeName = null;
            string connectionTypeUrl = null;
            int? requestDueDateOffsetInDays = entity.RequestDueDateOffsetInDays;
            int? requestDueSoonOffsetInDays = entity.RequestDueSoonOffsetInDays;
            if ( connectionType != null )
            {
                connectionTypeName = connectionType.Name;
                var urlTemplate = EntityTypeCache.Get( typeof( ConnectionType ) )?.LinkUrlLavaTemplate;
                if ( !string.IsNullOrWhiteSpace( urlTemplate ) )
                {
                    connectionTypeUrl = urlTemplate.ResolveMergeFields( new Dictionary<string, object>
                    {
                        { "Entity", connectionType }
                    } );

                    connectionTypeUrl = this.RequestContext.ResolveRockUrl( connectionTypeUrl );
                }

                // Fallback if no LinkUrl template is configured.
                // Navigate to the parent page (Connection Type detail) in auto-edit mode.
                if ( connectionTypeUrl.IsNullOrWhiteSpace() )
                {
                    connectionTypeUrl = this.GetParentPageUrl( new Dictionary<string, string>
                    {
                        [PageParameterKey.ConnectionTypeId] = connectionType.IdKey,
                        ["autoEdit"] = "true"
                    } );
                }

                var additionalSettings = connectionType.GetConnectionTypeAdditionalSettings();
                if ( !requestDueDateOffsetInDays.HasValue || requestDueDateOffsetInDays.Value <= 0 )
                {
                    requestDueDateOffsetInDays = additionalSettings?.DefaultOpportunityDueDateOffsetInDays;
                }
                if ( !requestDueSoonOffsetInDays.HasValue || requestDueSoonOffsetInDays.Value <= 0)
                {
                    requestDueSoonOffsetInDays = additionalSettings?.DefaultOpportunityDueSoonOffsetInDays;
                }
            }

            return new ConnectionOpportunityBag
            {
                IdKey = entity.IdKey,
                ConnectionTypeName = connectionTypeName,
                ConnectionTypeUrl = connectionTypeUrl,
                Description = entity.Description,
                IconCssClass = entity.IconCssClass,
                IsActive = entity.IsActive,
                Name = entity.Name,
                Photo = entity.Photo.ToListItemBag(),
                PublicName = entity.PublicName,
                ShowCampusOnTransfer = entity.ShowCampusOnTransfer,
                ShowStatusOnTransfer = entity.ShowStatusOnTransfer,
                Summary = entity.Summary,
                RequestDueDateOffsetInDays = requestDueDateOffsetInDays,
                RequestDueSoonOffsetInDays = requestDueSoonOffsetInDays
            };
        }

        /// <inheritdoc/>
        protected override ConnectionOpportunityBag GetEntityBagForView( ConnectionOpportunity entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            if ( entity.Attributes == null )
            {
                entity.LoadAttributes( RockContext );
            }

            bag.LoadAttributesAndValuesForPublicView( entity, RequestContext.CurrentPerson, enforceSecurity: true );

            return bag;
        }

		/// <inheritdoc/>
        protected override ConnectionOpportunityBag GetEntityBagForEdit( ConnectionOpportunity entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            if ( entity.Attributes == null )
            {
                entity.LoadAttributes( RockContext );
            }

            bag.LoadAttributesAndValuesForPublicEdit( entity, RequestContext.CurrentPerson, enforceSecurity: true );

            bag.ConnectionRequestAttributes = GetConnectionRequestAttributes( entity.Id.ToString() ).ConvertAll( attr => PublicAttributeHelper.GetPublicEditableAttribute( attr ) );

            bag.InheritedConnectionRequestAttributes = GetInheritedConnectionRequestAttributes( entity.ConnectionTypeId.ToString() );

            bag.Campuses = GetConnectionOpportunityCampuses( entity.Id );

            bag.PlacementGroupConfigs = new ConnectionOpportunityGroupConfigService( RockContext ).Queryable()
                .Where( cfg => cfg.ConnectionOpportunityId == entity.Id )
                .OrderBy( cfg => cfg.GroupType.Name )
                .Select( cfg => new PlacementGroupConfigBag
                {
                    Guid = cfg.Guid,
                    GroupType = cfg.GroupType != null ? new ListItemBag { Value = cfg.GroupType.Guid.ToString(), Text = cfg.GroupType.Name } : null,
                    GroupMemberRole = cfg.GroupMemberRole != null ? new ListItemBag { Value = cfg.GroupMemberRole.Guid.ToString(), Text = cfg.GroupMemberRole.Name } : null,
                    GroupMemberStatus = ( int ) cfg.GroupMemberStatus,
                    UseAllGroupsOfType = cfg.UseAllGroupsOfType
                } )
                .ToList();

            bag.PlacementGroups = new ConnectionOpportunityGroupService( RockContext ).Queryable()
                .Where( pg => pg.ConnectionOpportunityId == entity.Id )
                .OrderBy( pg => pg.Group.Name )
                .Select( pg => new PlacementGroupBag
                {
                    Guid = pg.Guid,
                    GroupType = pg.Group.GroupType != null ? new ListItemBag { Value = pg.Group.GroupType.Guid.ToString(), Text = pg.Group.GroupType.Name } : null,
                    Group = pg.Group != null ? new ListItemBag { Value = pg.Group.Guid.ToString(), Text = pg.Group.Name } : null,
                    Campus = pg.Group.Campus != null ? new ListItemBag { Value = pg.Group.Campus.Guid.ToString(), Text = pg.Group.Campus.Name } : null,
                    IsArchived = pg.Group.IsArchived
                } )
                .ToList();

            bag.ConnectorGroups = new ConnectionOpportunityConnectorGroupService( RockContext ).Queryable()
                .Where( cg => cg.ConnectionOpportunityId == entity.Id )
                .OrderBy( cg => cg.Campus.Name )
                .ThenBy( cg => cg.ConnectorGroup.Name )
                .Select( cg => new ConnectorGroupBag
                {
                    Guid = cg.Guid,
                    ConnectorGroup = cg.ConnectorGroup != null ? new ListItemBag { Value = cg.ConnectorGroup.Guid.ToString(), Text = cg.ConnectorGroup.Name } : null,
                    Campus = cg.Campus != null ? new ListItemBag { Value = cg.Campus.Guid.ToString(), Text = cg.Campus.Name } : null
                } )
                .ToList();

            bag.DefaultConnectors = _hasAnyDefaultConnectors
                ? ( GetDefaultConnectors( entity.Id ) ?? new Dictionary<Guid, ListItemBag>() )
                : new Dictionary<Guid, ListItemBag>();

            bag.InheritedConnectionWorkflows = new ConnectionWorkflowService( RockContext ).Queryable()
                .Where( wf => wf.ConnectionTypeId == entity.ConnectionTypeId && wf.WorkflowTypeId.HasValue )
                .OrderBy( wf => wf.WorkflowType.Name )
                .Select( wf => new InheritedConnectionWorkflowBag
                {
                    Guid = wf.Guid,
                    WorkflowType = wf.WorkflowType != null ? new ListItemBag { Value = wf.WorkflowType.Guid.ToString(), Text = wf.WorkflowType.Name } : null,
                    TriggerType = wf.TriggerType,
                } )
                .ToList();

            // The Activity Type qualifier dropdown uses ConnectionActivityType Guid values,
            // but the QualifierValue column stores the integer Id (which is what the workflow
            // launch transaction matches on), so map Ids to Guids for display.
            var activityTypeIdToGuidMap = new ConnectionActivityTypeService( RockContext ).Queryable()
                .Where( a => a.ConnectionTypeId == entity.ConnectionTypeId )
                .Select( a => new { a.Id, a.Guid } )
                .ToList()
                .ToDictionary( a => a.Id, a => a.Guid );

            var workflows = new ConnectionWorkflowService( RockContext ).Queryable()
                .AsNoTracking()
                .Where( wf => wf.ConnectionOpportunityId == entity.Id && wf.WorkflowTypeId.HasValue )
                .ToList()
                .Select( wf => new
                {
                    wf.WorkflowTypeId,
                    Bag = new ConnectionWorkflowBag
                    {
                        Guid = wf.Guid,
                        WorkflowType = wf.WorkflowType != null ? new ListItemBag { Value = wf.WorkflowType.Guid.ToString(), Text = wf.WorkflowType.Name } : null,
                        TriggerType = wf.TriggerType,
                        QualifierValue = ConvertPrimaryQualifierIdToGuid( wf.TriggerType, wf.QualifierValue, activityTypeIdToGuidMap ),
                        ManualTriggerFilterConnectionStatusId = wf.ManualTriggerFilterConnectionStatusId,
                        AppliesToAgeClassification = ( int ) wf.AppliesToAgeClassification,
                        IncludeDataViewId = wf.IncludeDataView != null ? new ListItemBag { Value = wf.IncludeDataView.Guid.ToString(), Text = wf.IncludeDataView.Name } : null,
                        ExcludeDataViewId = wf.ExcludeDataView != null ? new ListItemBag { Value = wf.ExcludeDataView.Guid.ToString(), Text = wf.ExcludeDataView.Name } : null
                    }
                } )
                .ToList();

            var workflowTypeOrder = entity.GetAdditionalSettingsOrNull<List<int>>( "WorkflowTypeOrder" );
            if ( workflowTypeOrder != null && workflowTypeOrder.Any() )
            {
                workflows = workflows
                    .OrderBy( wf =>
                    {
                        var id = wf.WorkflowTypeId ?? -1;
                        var idx = workflowTypeOrder.IndexOf( id );
                        return idx == -1 ? int.MaxValue : idx;
                    } )
                    .ToList();
            }
            else
            {
                workflows = workflows.OrderBy( wf => wf.Bag.WorkflowType.Text ).ToList();
            }

            bag.ConnectionWorkflows = workflows
                .Select( wf => wf.Bag )
                .ToList();

            return bag;
        }

        /// <summary>
        /// Parses the stored qualifier value ("|Primary|Secondary|") into a structured bag.
        /// </summary>
        /// <param name="qualifierValue">The stored qualifier value.</param>
        /// <returns>A structured qualifier value bag.</returns>
        private ConnectionWorkflowQualifierValueBag ParseQualifierValue( string qualifierValue )
        {
            if ( string.IsNullOrWhiteSpace( qualifierValue ) )
            {
                return new ConnectionWorkflowQualifierValueBag
                {
                    PrimaryQualifier = string.Empty,
                    SecondaryQualifier = string.Empty
                };
            }

            var parts = qualifierValue.Split( '|' );

            return new ConnectionWorkflowQualifierValueBag
            {
                PrimaryQualifier = parts.Length > 1 ? parts[1] ?? string.Empty : string.Empty,
                SecondaryQualifier = parts.Length > 2 ? parts[2] ?? string.Empty : string.Empty
            };
        }

        /// <summary>
        /// Converts a structured qualifier value into the delimited storage format ("|Primary|Secondary|").
        /// </summary>
        /// <param name="qualifierValue">The structured qualifier value.</param>
        /// <returns>The delimited qualifier string.</returns>
        private string ToDelimitedQualifierValue( ConnectionWorkflowQualifierValueBag qualifierValue )
        {
            if ( qualifierValue == null )
            {
                return string.Empty;
            }

            var primary = qualifierValue.PrimaryQualifier ?? string.Empty;
            var secondary = qualifierValue.SecondaryQualifier ?? string.Empty;

            return $"|{primary}|{secondary}|";
        }

        /*
             8/20/2026 - MSE

             The Activity Type qualifier dropdown for the Activity Added trigger uses
             ConnectionActivityType Guid values, but the QualifierValue column stores the
             integer Id because that is what ConnectionRequestActivityChangeTransaction
             matches on when launching workflows. The two methods below translate between
             those representations, mirroring the same conversion in ConnectionTypeDetail.
             Status based triggers are not converted because their dropdowns in this block
             already use Id values end-to-end.

             Reason: Opportunity-level "Activity Added" workflows never fired when the
             qualifier was stored as a Guid. (Fixes #6986)
        */

        /// <summary>
        /// Converts the stored qualifier value into a structured bag, translating the primary
        /// qualifier from a ConnectionActivityType Id to its Guid for Activity Added triggers
        /// so the Activity Type dropdown can display the saved selection.
        /// </summary>
        /// <param name="triggerType">The workflow trigger type.</param>
        /// <param name="qualifierValue">The stored qualifier value.</param>
        /// <param name="activityTypeIdToGuidMap">Map of activity type Ids to their Guids.</param>
        /// <returns>A structured qualifier value bag.</returns>
        private ConnectionWorkflowQualifierValueBag ConvertPrimaryQualifierIdToGuid( ConnectionWorkflowTriggerType triggerType, string qualifierValue, Dictionary<int, Guid> activityTypeIdToGuidMap )
        {
            var qualifierValueBag = ParseQualifierValue( qualifierValue );

            if ( triggerType == ConnectionWorkflowTriggerType.ActivityAdded
                && int.TryParse( qualifierValueBag.PrimaryQualifier, out var activityTypeId )
                && activityTypeIdToGuidMap.TryGetValue( activityTypeId, out var activityTypeGuid ) )
            {
                qualifierValueBag.PrimaryQualifier = activityTypeGuid.ToString();
            }

            return qualifierValueBag;
        }

        /// <summary>
        /// Converts a structured qualifier value into the delimited storage format, translating
        /// the primary qualifier from a ConnectionActivityType Guid to its Id for Activity Added
        /// triggers so the workflow launch transaction can match it.
        /// </summary>
        /// <param name="triggerType">The workflow trigger type.</param>
        /// <param name="qualifierValue">The structured qualifier value.</param>
        /// <param name="activityTypeGuidToIdMap">Map of activity type Guids to their Ids.</param>
        /// <returns>The delimited qualifier string.</returns>
        private string ConvertPrimaryQualifierGuidToId( ConnectionWorkflowTriggerType triggerType, ConnectionWorkflowQualifierValueBag qualifierValue, Dictionary<Guid, int> activityTypeGuidToIdMap )
        {
            if ( qualifierValue == null )
            {
                return string.Empty;
            }

            if ( triggerType == ConnectionWorkflowTriggerType.ActivityAdded
                && Guid.TryParse( qualifierValue.PrimaryQualifier, out var activityTypeGuid )
                && activityTypeGuidToIdMap.TryGetValue( activityTypeGuid, out var activityTypeId ) )
            {
                var secondary = qualifierValue.SecondaryQualifier ?? string.Empty;

                return $"|{activityTypeId}|{secondary}|";
            }

            return ToDelimitedQualifierValue( qualifierValue );
        }

        /// <summary>
        /// Validates that any activity type referenced by an Activity Added workflow trigger
        /// still exists on this opportunity's connection type. Mirrors the equivalent
        /// validation in ConnectionTypeDetail so a save cannot persist a qualifier that
        /// references a deleted activity type, which would result in a trigger that never fires.
        /// </summary>
        /// <param name="box">The box containing the incoming workflow values.</param>
        /// <param name="entity">The connection opportunity being saved.</param>
        /// <param name="errorMessage">The validation error message, if validation fails.</param>
        /// <returns><c>true</c> if the workflows are valid; otherwise <c>false</c>.</returns>
        private bool TryValidateConnectionWorkflows( ValidPropertiesBox<ConnectionOpportunityBag> box, ConnectionOpportunity entity, out string errorMessage )
        {
            errorMessage = null;

            if ( !box.IsValidProperty( nameof( box.Bag.ConnectionWorkflows ) ) )
            {
                return true;
            }

            var activityAddedWorkflows = ( box.Bag.ConnectionWorkflows ?? new List<ConnectionWorkflowBag>() )
                .Where( wf => wf != null && wf.TriggerType == ConnectionWorkflowTriggerType.ActivityAdded )
                .ToList();

            if ( !activityAddedWorkflows.Any() )
            {
                return true;
            }

            var activityTypeGuids = new HashSet<Guid>( new ConnectionActivityTypeService( RockContext ).Queryable()
                .Where( a => a.ConnectionTypeId == entity.ConnectionTypeId )
                .Select( a => a.Guid )
                .ToList() );

            var workflowErrors = new List<string>();

            foreach ( var workflow in activityAddedWorkflows )
            {
                var workflowName = workflow.WorkflowType?.Text ?? "Workflow";

                if ( IsInvalidActivityGuid( workflow.QualifierValue?.PrimaryQualifier, activityTypeGuids ) )
                {
                    workflowErrors.Add( $"• Workflow <strong>{workflowName}</strong> references an activity type that does not exist." );
                }
            }

            if ( workflowErrors.Any() )
            {
                errorMessage = "One or more workflows are invalid:<br>" + string.Join( "<br>", workflowErrors );
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether the given value is an invalid or non-existent activity type GUID.
        /// </summary>
        /// <param name="value">The string value to check (expected to be a GUID).</param>
        /// <param name="activityTypeGuids">The set of valid activity type GUIDs.</param>
        /// <returns><c>true</c> if the value is non-empty and either not a valid GUID or not in the activity type set; otherwise <c>false</c>.</returns>
        private bool IsInvalidActivityGuid( string value, HashSet<Guid> activityTypeGuids )
        {
            if ( string.IsNullOrWhiteSpace( value ) )
            {
                return false;
            }

            return !Guid.TryParse( value, out var guid ) || !activityTypeGuids.Contains( guid );
        }

        /// <inheritdoc/>
        protected override bool UpdateEntityFromBox( ConnectionOpportunity entity, ValidPropertiesBox<ConnectionOpportunityBag> box )
        {
            if ( box.ValidProperties == null )
            {
                return false;
            }

            box.IfValidProperty( nameof( box.Bag.Description ),
                () => entity.Description = box.Bag.Description );

            box.IfValidProperty( nameof( box.Bag.IconCssClass ),
                () => entity.IconCssClass = box.Bag.IconCssClass );

            box.IfValidProperty( nameof( box.Bag.IsActive ),
                () => entity.IsActive = box.Bag.IsActive );

            box.IfValidProperty( nameof( box.Bag.Name ),
                () => entity.Name = box.Bag.Name );

            box.IfValidProperty( nameof( box.Bag.Photo ), () =>
            {
                var photoId = box.Bag.Photo.GetEntityId<BinaryFile>( RockContext );

                // Only accept the current photo or a new upload by the current person, otherwise keep the current photo.
                if ( new BinaryFileService( RockContext ).IsUploadedBinaryFileAllowedForPerson( photoId, entity.PhotoId, RequestContext.CurrentPerson ) )
                {
                    entity.PhotoId = photoId;
                }
            } );

            box.IfValidProperty( nameof( box.Bag.PublicName ),
                () => entity.PublicName = box.Bag.PublicName );

            box.IfValidProperty( nameof( box.Bag.ShowCampusOnTransfer ),
                () => entity.ShowCampusOnTransfer = box.Bag.ShowCampusOnTransfer );

            box.IfValidProperty( nameof( box.Bag.ShowStatusOnTransfer ),
                () => entity.ShowStatusOnTransfer = box.Bag.ShowStatusOnTransfer );

            box.IfValidProperty( nameof( box.Bag.Summary ),
                () => entity.Summary = box.Bag.Summary );

            box.IfValidProperty( nameof( box.Bag.RequestDueDateOffsetInDays ),
                () => entity.RequestDueDateOffsetInDays = box.Bag.RequestDueDateOffsetInDays );

            box.IfValidProperty( nameof( box.Bag.RequestDueSoonOffsetInDays ),
                () => entity.RequestDueSoonOffsetInDays = box.Bag.RequestDueSoonOffsetInDays );

            box.IfValidProperty( nameof( box.Bag.AttributeValues ),
                () =>
                {
                    entity.LoadAttributes( RockContext );

                    entity.SetPublicAttributeValues( box.Bag.AttributeValues, RequestContext.CurrentPerson, enforceSecurity: true );
                } );

            return true;
        }

        /// <inheritdoc/>
        protected override ConnectionOpportunity GetInitialEntity()
        {
            return GetInitialEntity<ConnectionOpportunity, ConnectionOpportunityService>( RockContext, PageParameterKey.ConnectionOpportunityId );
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
        public BreadCrumbResult GetBreadCrumbs( PageReference pageReference )
        {
            var connectionOpportunityKey = pageReference.GetPageParameter( PageParameterKey.ConnectionOpportunityId );
            var connectionTypeKey = pageReference.GetPageParameter( PageParameterKey.ConnectionTypeId );
            var pageParameters = new Dictionary<string, string>();

            if ( connectionTypeKey.IsNotNullOrWhiteSpace() )
            {
                pageParameters.Add( PageParameterKey.ConnectionTypeId, connectionTypeKey );
            }

            var opportunity = connectionOpportunityKey.IsNotNullOrWhiteSpace()
                ? new ConnectionOpportunityService( RockContext ).Get( connectionOpportunityKey, !PageCache.Layout.Site.DisablePredictableIds )
                : null;
            string name = null;

            if ( opportunity != null )
            {
                // Only show the name of an opportunity the person can view, the
                // same rule the detail view uses. RequestContext is not set when
                // breadcrumbs are built, so fall back to the current request.
                var currentPerson = RequestContext?.CurrentPerson ?? Rock.Net.RockRequestContextAccessor.Current?.CurrentPerson;
                var canView = BlockCache.IsAuthorized( Authorization.EDIT, currentPerson )
                    || opportunity.IsAuthorized( Authorization.VIEW, currentPerson );

                name = canView ? opportunity.Name : ConnectionOpportunity.FriendlyTypeName;

                pageParameters.Add( PageParameterKey.ConnectionOpportunityId, connectionOpportunityKey );
            }

            var breadCrumbPageRef = new PageReference( pageReference.PageId, 0, pageParameters );
            var breadCrumb = new BreadCrumbLink( name ?? "New Connection Opportunity", breadCrumbPageRef );

            return new BreadCrumbResult
            {
                BreadCrumbs = new List<IBreadCrumb> { breadCrumb }
            };
        }

        /// <summary>
        /// Determines whether the current person may edit the connection opportunity
        /// from the page parameter. This is the same rule used for <c>IsEditable</c>
        /// when the block is initialized and by <see cref="TryGetEntityForEditAction"/>.
        /// Used by the lookup actions the editor calls; Save keeps its own check.
        /// </summary>
        /// <returns><c>true</c> if the person has block EDIT or VIEW on the opportunity; otherwise <c>false</c>.</returns>
        private bool IsEditAllowed()
        {
            var entity = GetInitialEntity();

            /*
                11/23/2026 - MSE

                A new opportunity has no ConnectionType loaded, so the opportunity
                VIEW check falls back to the default and passes for any block viewer.
                Require VIEW on the page parameter connection type for a new
                opportunity, the same rule IsEditable and TryGetEntityForEditAction use.

                Reason: Do not let the editor lookups run for a connection type the person cannot view.
            */
            return entity != null
                && ( BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson )
                    || entity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
                && ( entity.Id != 0 || IsConnectionTypeViewable() );
        }

        /// <inheritdoc/>
        protected override bool TryGetEntityForEditAction( string idKey, out ConnectionOpportunity entity, out BlockActionResult error )
        {
            var entityService = new ConnectionOpportunityService( RockContext );
            error = null;

            // Determine if we are editing an existing entity or creating a new one.
            if ( idKey.IsNotNullOrWhiteSpace() )
            {
                // If editing an existing entity then load it and make sure it
                // was found and can still be edited.
                entity = entityService.Get( idKey, !PageCache.Layout.Site.DisablePredictableIds );

                // The posted key must be the opportunity from the page parameter
                // so the authorization check below applies to the same entity
                // that was evaluated when the block was initialized.
                var initialEntity = GetInitialEntity();
                var isInitialEntity = entity != null
                    && initialEntity != null
                    && initialEntity.Id == entity.Id;

                if ( !isInitialEntity )
                {
                    entity = null;
                    error = ActionBadRequest( $"{ConnectionOpportunity.FriendlyTypeName} not found." );
                    return false;
                }
            }
            else
            {
                /*
                    11/23/2026 - MSE

                    A new opportunity takes its connection type from the page parameter,
                    which the client supplies. The new entity has no ConnectionType
                    loaded, so the opportunity VIEW check below falls back to the
                    default and passes. Require VIEW on that type here so Edit and Save
                    with an empty key cannot read the type's details or create an
                    opportunity in a type the person is denied.

                    Reason: Do not expose or write to a connection type the person cannot view.
                */
                if ( !IsConnectionTypeViewable() )
                {
                    entity = null;
                    error = ActionBadRequest( $"Not authorized to edit {ConnectionOpportunity.FriendlyTypeName}." );
                    return false;
                }

                // Create a new entity.
                entity = new ConnectionOpportunity();
                entityService.Add( entity );

                var maxOrder = entityService.Queryable()
                    .Select( t => ( int? ) t.Order )
                    .Max();

                entity.Order = maxOrder.HasValue ? maxOrder.Value + 1 : 0;

                var connectionTypeId = GetConnectionType()?.Id ?? 0;
                if ( connectionTypeId > 0 )
                {
                    entity.ConnectionTypeId = connectionTypeId;
                }
            }

            if ( entity == null )
            {
                error = ActionBadRequest( $"{ConnectionOpportunity.FriendlyTypeName} not found." );
                return false;
            }

            // Match the WebForms behavior: editing is allowed by block-level Edit rights or View
            // rights on the connection opportunity itself.
            if ( !BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson )
                && !entity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                error = ActionBadRequest( $"Not authorized to edit {ConnectionOpportunity.FriendlyTypeName}." );
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether the current person is authorized to delete the
        /// specified connection opportunity. This matches the rule used by the
        /// Connection Opportunity List block.
        /// </summary>
        /// <param name="entity">The connection opportunity being deleted.</param>
        /// <returns><c>true</c> if the current person is authorized to delete the opportunity; otherwise <c>false</c>.</returns>
        private bool IsAuthorizedToDelete( ConnectionOpportunity entity )
        {
            /*
                10/16/2026 - MSE

                Editing is allowed with only VIEW on the opportunity to match the
                WebForms block, but deleting is not. Delete requires block EDIT, EDIT
                on the opportunity's own connection type, or EDIT on the opportunity,
                the same as the Connection Opportunity List block. The connection type
                comes from the opportunity, not from the page parameter, because the
                page parameter is supplied by the client.

                Reason: Prevent people with only VIEW from deleting opportunities.
            */
            var currentPerson = RequestContext.CurrentPerson;

            if ( BlockCache.IsAuthorized( Authorization.EDIT, currentPerson ) )
            {
                return true;
            }

            var connectionType = ConnectionTypeCache.Get( entity.ConnectionTypeId );

            if ( connectionType?.IsAuthorized( Authorization.EDIT, currentPerson ) == true )
            {
                return true;
            }

            return entity.IsAuthorized( Authorization.EDIT, currentPerson );
        }

        #endregion Methods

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

            entity.LoadAttributes( RockContext );

            var bag = GetEntityBagForEdit( entity );

            return ActionOk( new ValidPropertiesBox<ConnectionOpportunityBag>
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
        public BlockActionResult Save( ValidPropertiesBox<ConnectionOpportunityBag> box )
        {
            var entityService = new ConnectionOpportunityService( RockContext );

            if ( !TryGetEntityForEditAction( box.Bag.IdKey, out var entity, out var actionError ) )
            {
                return actionError;
            }

            /*
                11/10/2026 - MSE

                The workflow types and data views come from the browser as Guids and the
                Save below turns them straight into database ids. The pickers only offer
                items the person can view, so repeat that filter here. A value the row
                already stores is accepted so an unchanged opportunity keeps saving. This
                runs before anything is written.

                Reason: Prevent saving workflow types and data views the person was not offered.
            */
            if ( !TryValidatePostedWorkflowReferences( box, entity, out var workflowReferenceError ) )
            {
                return ActionBadRequest( workflowReferenceError );
            }

            /*
                11/10/2026 - MSE

                The placement groups and connector groups come from the browser as Guids
                and the Save below turns them straight into database ids. The group
                picker only offers groups the person can view, and the browser only
                accepts a placement group of a configured group type that does not use
                all groups of the type, so repeat both checks here. A group the row
                already stores is accepted so an unchanged opportunity keeps saving. The
                group's own type is used, not the type in the posted bag. This runs
                before anything is written.

                Reason: Prevent saving groups the person was not offered as placement or connector groups.
            */

            /*
                12/08/2026 - MSE

                People are placed into the placement groups as members, so a new or
                changed placement group needs Edit or Manage Members on that group, not
                just View. A new or changed placement group config that uses all groups
                of its type does the same for every group of the type, so it needs Edit
                or Manage Members on the group type (each group's parent authority).
                Connector groups stay at View. Rows the opportunity already stores, with
                the same group, or the same group type and still using all groups, pass
                so an opportunity keeps saving.

                Reason: Prevent placing people into groups the person may not manage.
            */
            if ( !TryValidatePostedGroups( box, entity, out var groupReferenceError ) )
            {
                return ActionBadRequest( groupReferenceError );
            }

            int? originalPhotoId = entity.PhotoId;

            // Update the entity instance from the information in the bag.
            if ( !UpdateEntityFromBox( entity, box ) )
            {
                return ActionBadRequest( "Invalid data." );
            }

            // Ensure everything is valid before saving.
            if ( !ValidateConnectionOpportunity( entity, out var validationMessage ) )
            {
                return ActionBadRequest( validationMessage );
            }

            if ( !TryValidateConnectionWorkflows( box, entity, out var workflowValidationMessage ) )
            {
                return ActionBadRequest( workflowValidationMessage );
            }

            var isNew = entity.Id == 0;

            /*
                10/16/2026 - MSE

                The connection request attributes may only reference attributes that
                are new or already belong to this opportunity. The attribute Guids come
                from the browser, and Helper.SaveAttributeEdits() would otherwise load
                any attribute by Guid and move it under this opportunity. This must run
                before the transaction because the request attributes are saved after
                it commits.

                Reason: Prevent taking over unrelated attributes through a tampered Save.
            */
            if ( !PublicAttributeHelper.AreAttributeEditsAllowed( box.Bag.ConnectionRequestAttributes, new ConnectionRequest().TypeId, "ConnectionOpportunityId", isNew ? null : entity.Id.ToString(), RockContext ) )
            {
                return ActionBadRequest( "Invalid attribute." );
            }

            // A new photo is uploaded as a temporary file, so keep it now that it is in use.
            if ( entity.PhotoId.HasValue && entity.PhotoId != originalPhotoId )
            {
                var newPhoto = new BinaryFileService( RockContext ).Get( entity.PhotoId.Value );

                if ( newPhoto != null )
                {
                    newPhoto.IsTemporary = false;
                }
            }

            RockContext.WrapTransaction( () =>
            {
                // Save the connection opportunity first so newly-created entities
                // have a valid Id for related records.
                RockContext.SaveChanges();

                var connectionType = ConnectionTypeCache.Get( entity.ConnectionTypeId );
                var isGroupPlacementEnabled = connectionType?.EnabledFeatures.HasFlag( EnabledFeatureFlags.GroupPlacement ) ?? false;

                // Campuses
                box.IfValidProperty( nameof( box.Bag.Campuses ), () =>
                {
                    var connectionOpportunityCampusService = new ConnectionOpportunityCampusService( RockContext );
                    var incomingCampusIds = ( box.Bag.Campuses ?? new List<ListItemBag>() )
                        .Select( c => c.GetEntityId<Campus>( RockContext ) )
                        .Where( id => id.HasValue )
                        .Select( id => id.Value )
                        .ToList();

                    /*
                        5/27/26 - MSE

                        When the user leaves the Campuses selection empty, fall back to all active
                        campuses. This preserves the pre-v19 ( WebForms ) behavior where "no campuses
                        selected" implicitly meant "all campuses", which is what makes the per-campus
                        Default Connector dropdowns persistable.

                        Without this, the user can pick a Default Connector for a campus but it gets
                        silently dropped because no ConnectionOpportunityCampus row exists to hang it on.

                        Reason: https://github.com/SparkDevNetwork/Rock/issues/6840
                    */
                    if ( !incomingCampusIds.Any() )
                    {
                        incomingCampusIds = CampusCache.All()
                            .Where( c => c.IsActive ?? true )
                            .Select( c => c.Id )
                            .ToList();
                    }

                    SyncRelatedEntities(
                        connectionOpportunityCampusService,
                        connectionOpportunityCampusService.Queryable().Where( c => c.ConnectionOpportunityId == entity.Id ),
                        incomingCampusIds,
                        existingKeySelector: ec => ec.CampusId,
                        incomingKeySelector: id => id,
                        createNew: id => new ConnectionOpportunityCampus { CampusId = id, ConnectionOpportunityId = entity.Id },
                        updateEntity: ( ec, id ) =>
                        {
                            // There is nothing to update on a ConnectionOpportunityCampus record if it already exists.
                        } );
                } );

                // Placement Group Configs
                if ( isGroupPlacementEnabled )
                {
                    box.IfValidProperty( nameof( box.Bag.PlacementGroupConfigs ), () =>
                    {
                        var configService = new ConnectionOpportunityGroupConfigService( RockContext );
                        var placementGroupConfigs = ( box.Bag.PlacementGroupConfigs ?? new List<PlacementGroupConfigBag>() ).ToList();
                        foreach ( var bag in placementGroupConfigs.Where( b => b.Guid == Guid.Empty ) )
                        {
                            bag.Guid = Guid.NewGuid();
                        }

                        SyncRelatedEntities(
                            configService,
                            configService.Queryable().Where( c => c.ConnectionOpportunityId == entity.Id ),
                            placementGroupConfigs,
                            existingKeySelector: cfg => cfg.Guid,
                            incomingKeySelector: bag => bag.Guid,
                            createNew: bag => new ConnectionOpportunityGroupConfig { Guid = bag.Guid },
                            updateEntity: ( cfg, bag ) =>
                            {
                                cfg.ConnectionOpportunityId = entity.Id;
                                cfg.GroupTypeId = bag.GroupType.GetEntityId<GroupType>( RockContext ) ?? cfg.GroupTypeId;
                                cfg.GroupMemberRoleId = bag.GroupMemberRole?.GetEntityId<GroupTypeRole>( RockContext );
                                cfg.GroupMemberStatus = ( GroupMemberStatus ) bag.GroupMemberStatus;
                                cfg.UseAllGroupsOfType = bag.UseAllGroupsOfType;
                            } );
                    } );
                }

                // Placement Groups
                if ( isGroupPlacementEnabled )
                {
                    box.IfValidProperty( nameof( box.Bag.PlacementGroups ), () =>
                    {
                        var groupService = new ConnectionOpportunityGroupService( RockContext );
                        var placementGroups = ( box.Bag.PlacementGroups ?? new List<PlacementGroupBag>() ).ToList();
                        foreach ( var bag in placementGroups.Where( b => b.Guid == Guid.Empty ) )
                        {
                            bag.Guid = Guid.NewGuid();
                        }

                        SyncRelatedEntities(
                            groupService,
                            groupService.Queryable().Where( g => g.ConnectionOpportunityId == entity.Id ),
                            placementGroups,
                            existingKeySelector: pg => pg.Guid,
                            incomingKeySelector: bag => bag.Guid,
                            createNew: bag => new ConnectionOpportunityGroup { Guid = bag.Guid },
                            updateEntity: ( pg, bag ) =>
                            {
                                pg.ConnectionOpportunityId = entity.Id;
                                pg.GroupId = bag.Group.GetEntityId<Rock.Model.Group>( RockContext ) ?? pg.GroupId;
                            } );
                    } );
                }

                // Connector Groups
                box.IfValidProperty( nameof( box.Bag.ConnectorGroups ), () =>
                {
                    var connGroupService = new ConnectionOpportunityConnectorGroupService( RockContext );
                    var connectorGroups = ( box.Bag.ConnectorGroups ?? new List<ConnectorGroupBag>() ).ToList();
                    foreach ( var bag in connectorGroups.Where( b => b.Guid == Guid.Empty ) )
                    {
                        bag.Guid = Guid.NewGuid();
                    }

                    SyncRelatedEntities(
                        connGroupService,
                        connGroupService.Queryable().Where( g => g.ConnectionOpportunityId == entity.Id ),
                        connectorGroups,
                        existingKeySelector: cg => cg.Guid,
                        incomingKeySelector: bag => bag.Guid,
                        createNew: bag => new ConnectionOpportunityConnectorGroup { Guid = bag.Guid },
                        updateEntity: ( cg, bag ) =>
                        {
                            cg.ConnectionOpportunityId = entity.Id;
                            cg.ConnectorGroupId = bag.ConnectorGroup.GetEntityId<Rock.Model.Group>( RockContext ) ?? cg.ConnectorGroupId;
                            cg.CampusId = bag.Campus?.GetEntityId<Campus>( RockContext );
                        } );
                } );

                // Default Connectors
                box.IfValidProperty( nameof( box.Bag.DefaultConnectors ), () =>
                {
                    // Persist any ConnectionOpportunityCampus changes before loading current
                    // campuses so deleted campuses are no longer considered.
                    RockContext.SaveChanges();

                    var connectionOpportunityCampusService = new ConnectionOpportunityCampusService( RockContext );
                    var existingCampusesByCampusGuid = connectionOpportunityCampusService.Queryable()
                        .Include( c => c.Campus )
                        .Where( c => c.ConnectionOpportunityId == entity.Id && c.Campus != null )
                        .ToList()
                        .ToDictionary( c => c.Campus.Guid );

                    UpdateDefaultConnectors( entity, box.Bag.DefaultConnectors, existingCampusesByCampusGuid );
                } );

                // Workflows
                box.IfValidProperty( nameof( box.Bag.ConnectionWorkflows ), () =>
                {
                    var workflowService = new ConnectionWorkflowService( RockContext );
                    var incomingWorkflows = box.Bag.ConnectionWorkflows ?? new List<ConnectionWorkflowBag>();
                    foreach ( var bag in incomingWorkflows.Where( b => b.Guid == Guid.Empty ) )
                    {
                        bag.Guid = Guid.NewGuid();
                    }

                    // The Activity Type qualifier dropdown uses ConnectionActivityType Guid
                    // values, but the QualifierValue column must store the integer Id because
                    // that is what the workflow launch transaction matches on.
                    var activityTypeGuidToIdMap = new ConnectionActivityTypeService( RockContext ).Queryable()
                        .Where( a => a.ConnectionTypeId == entity.ConnectionTypeId )
                        .Select( a => new { a.Id, a.Guid } )
                        .ToList()
                        .ToDictionary( a => a.Guid, a => a.Id );

                    SyncRelatedEntities(
                        workflowService,
                        workflowService.Queryable().Where( wf => wf.ConnectionOpportunityId == entity.Id ),
                        incomingWorkflows,
                        existingKeySelector: wf => wf.Guid,
                        incomingKeySelector: bag => bag.Guid,
                        createNew: bag => new ConnectionWorkflow { Guid = bag.Guid },
                        updateEntity: ( wf, bag ) =>
                        {
                            wf.ConnectionOpportunityId = entity.Id;
                            wf.WorkflowTypeId = bag.WorkflowType.GetEntityId<WorkflowType>( RockContext );
                            wf.TriggerType = bag.TriggerType;
                            wf.QualifierValue = ConvertPrimaryQualifierGuidToId( bag.TriggerType, bag.QualifierValue, activityTypeGuidToIdMap );

                            if ( bag.TriggerType != ConnectionWorkflowTriggerType.Manual )
                            {
                                // Clear out any filter values associated with the Manual trigger type
                                // if the trigger type is not Manual.
                                wf.ManualTriggerFilterConnectionStatusId = null;
                                wf.AppliesToAgeClassification = AppliesToAgeClassification.All;
                                wf.IncludeDataViewId = null;
                                wf.ExcludeDataViewId = null;
                            }
                            else
                            {
                                wf.ManualTriggerFilterConnectionStatusId = bag.ManualTriggerFilterConnectionStatusId;
                                wf.AppliesToAgeClassification = ( AppliesToAgeClassification ) bag.AppliesToAgeClassification;
                                wf.IncludeDataViewId = bag.IncludeDataViewId.GetEntityId<DataView>( RockContext );
                                wf.ExcludeDataViewId = bag.ExcludeDataViewId.GetEntityId<DataView>( RockContext );
                            }
                        } );

                    /*
                         12/19/2025 - MSE

                         The order of the Connection Workflows is stored as a list of wf.WorkflowTypeId
                         in the AdditionalSettingsJson column on the Connection Opportunity.

                         The frontend already applies the correct sort order when sending the bag, so this logic
                         preserves that order when saving the values rather than re-sorting them on the server.
                    */
                    if ( incomingWorkflows.Any() )
                    {
                        entity.SetAdditionalSettings( "WorkflowTypeOrder", incomingWorkflows.Select( wf => wf.WorkflowType.GetEntityId<WorkflowType>( RockContext ) ).ToList() );
                    }
                } );

                // Delete orphaned previous photo if it changed.
                if ( originalPhotoId.HasValue && originalPhotoId != entity.PhotoId )
                {
                    var binaryFileService = new BinaryFileService( RockContext );
                    var oldPhoto = binaryFileService.Get( originalPhotoId.Value );
                    if ( oldPhoto != null )
                    {
                        string errorMessage;
                        if ( binaryFileService.CanDelete( oldPhoto, out errorMessage ) )
                        {
                            binaryFileService.Delete( oldPhoto );
                        }
                    }
                }

                RockContext.SaveChanges();
                entity.SaveAttributeValues( RockContext );
            } );

            ConnectionWorkflowService.RemoveCachedTriggers();

            // Save Connection Request Attributes
            var connectionRequestAttributes = box.Bag.ConnectionRequestAttributes;
            if ( connectionRequestAttributes != null )
            {
                SaveConnectionRequestAttributes( new ConnectionRequest().TypeId, "ConnectionOpportunityId", entity.Id.ToString(), connectionRequestAttributes );
            }

            if ( isNew )
            {
                return ActionContent( System.Net.HttpStatusCode.Created, this.GetCurrentPageUrl( new Dictionary<string, string>
                {
                    [PageParameterKey.ConnectionOpportunityId] = entity.IdKey
                } ) );
            }

            // Ensure navigation properties will work now.
            entity = entityService.Get( entity.Id );
            entity.LoadAttributes( RockContext );

            var bag = GetEntityBagForEdit( entity );

            return ActionOk( new ValidPropertiesBox<ConnectionOpportunityBag>
            {
                Bag = bag,
                ValidProperties = bag.GetType().GetProperties().Select( p => p.Name ).ToList()
            } );
        }

        /// <summary>
        /// Deletes the specified entity.
        /// </summary>
        /// <param name="key">The identifier of the entity to be deleted.</param>
        /// <returns>A string that contains the URL to be redirected to on success.</returns>
        [BlockAction]
        public BlockActionResult Delete( string key )
        {
            var entityService = new ConnectionOpportunityService( RockContext );

            if ( !TryGetEntityForEditAction( key, out var entity, out var actionError ) )
            {
                return actionError;
            }

            // An empty key creates a new, unsaved entity; there is nothing to delete.
            if ( entity.Id == 0 )
            {
                return ActionBadRequest( $"{ConnectionOpportunity.FriendlyTypeName} not found." );
            }

            if ( !IsAuthorizedToDelete( entity ) )
            {
                return ActionBadRequest( $"Not authorized to delete {ConnectionOpportunity.FriendlyTypeName}." );
            }

            if ( !entityService.CanDelete( entity, out var errorMessage ) )
            {
                return ActionBadRequest( errorMessage );
            }

            entityService.Delete( entity );
            RockContext.SaveChanges();

            return ActionOk( this.GetParentPageUrl() );
        }

        /// <summary>
        /// Determines whether a specific entity can be deleted.
        /// </summary>
        /// <param name="request">The request bag containing the entity key and unique identifier.</param>
        /// <returns>A dictionary containing the deletion status and any error messages.</returns>
        [BlockAction]
        public BlockActionResult CanDeleteEntity( CanDeleteRequestBag request )
        {
            if ( request == null || request.EntityGuid == Guid.Empty || request.EntityKey.IsNullOrWhiteSpace() )
            {
                return ActionBadRequest( "Invalid entity." );
            }

            var entityKey = request.EntityKey;
            string errorMessage;
            bool canDelete;

            if ( entityKey == EntityKey.PlacementGroupConfig )
            {
                var service = new ConnectionOpportunityGroupConfigService( RockContext );
                var entity = service.Get( request.EntityGuid );

                if ( entity == null )
                {
                    return ActionOk( new CanDeleteResponseBag { CanDelete = true } );
                }

                canDelete = service.CanDelete( entity, out errorMessage );
            }
            else if ( entityKey == EntityKey.PlacementGroup )
            {
                var service = new ConnectionOpportunityGroupService( RockContext );
                var entity = service.Get( request.EntityGuid );

                if ( entity == null )
                {
                    return ActionOk( new CanDeleteResponseBag { CanDelete = true } );
                }

                canDelete = service.CanDelete( entity, out errorMessage );
            }
            else if ( entityKey == EntityKey.ConnectorGroup )
            {
                var service = new ConnectionOpportunityConnectorGroupService( RockContext );
                var entity = service.Get( request.EntityGuid );

                if ( entity == null )
                {
                    return ActionOk( new CanDeleteResponseBag { CanDelete = true } );
                }

                canDelete = service.CanDelete( entity, out errorMessage );
            }
            else if ( entityKey == EntityKey.ConnectionWorkflow )
            {
                var service = new ConnectionWorkflowService( RockContext );
                var entity = service.Get( request.EntityGuid );

                if ( entity == null )
                {
                    return ActionOk( new CanDeleteResponseBag { CanDelete = true } );
                }

                canDelete = service.CanDelete( entity, out errorMessage );
            }
            else
            {
                return ActionBadRequest( $"Unknown entity: {entityKey}" );
            }

            return ActionOk( new CanDeleteResponseBag
            {
                CanDelete = canDelete,
                ErrorMessage = errorMessage
            } );
        }

        /// <summary>
        /// Gets the supplemental data for a new placement group, which we need in order to apply proper filtering logic.
        /// </summary>
        /// <param name="groupGuid">The group unique identifier.</param>
        /// <returns>A PlacementGroupBag containing the group type, campus, and archived status.</returns>
        [BlockAction]
        public BlockActionResult GetSupplementalDataForNewPlacementGroup( Guid groupGuid )
        {
            if ( !IsEditAllowed() )
            {
                return ActionForbidden( "Not authorized to edit connection opportunities." );
            }

            var group = new GroupService( RockContext ).Get( groupGuid );

            // Same rule the group picker used to offer the group.
            if ( group == null || !group.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionNotFound( "Group not found." );
            }

            var bag = new PlacementGroupBag
            {
                GroupType = group.GroupType != null ? new ListItemBag { Value = group.GroupType.Guid.ToString(), Text = group.GroupType.Name } : null,
                Campus = group.Campus != null ? new ListItemBag { Value = group.Campus.Guid.ToString(), Text = group.Campus.Name } : null,
                IsArchived = group.IsArchived
            };

            return ActionOk( bag );
        }

        [BlockAction]
		/// <summary>
		/// Gets the qualifier options for the specified workflow trigger type, scoped to the current connection type.
		/// </summary>
		/// <param name="triggerType">The trigger type.</param>
		/// <returns>A result containing a list of qualifier options as <see cref="ListItemBag"/> values.</returns>
        public BlockActionResult GetConnectionWorkflowQualifierOptions( ConnectionWorkflowTriggerType triggerType )
        {
            if ( !IsEditAllowed() )
            {
                return ActionForbidden( "Not authorized to edit connection opportunities." );
            }

            var connectionType = GetConnectionType();
            var connectionTypeId = connectionType?.Id;
            var qualifierOptions = new List<ListItemBag>();

            // The connection type comes from the page parameter, so do not return
            // its status or activity names unless the person can view it.
            if ( connectionType != null && !connectionType.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionOk( new ConnectionWorkflowQualifierOptionsResponseBag
                {
                    QualifierOptions = qualifierOptions
                } );
            }

            switch ( triggerType )
            {
                case ConnectionWorkflowTriggerType.StatusChanged:
                case ConnectionWorkflowTriggerType.StatusBecomesDue:
                case ConnectionWorkflowTriggerType.StatusBecomesDueSoon:
                case ConnectionWorkflowTriggerType.StatusBecomesOverdue:
                // we don't use the QualifierValue DB column for manual trigger type, but we need the connection status options
                // to populate the dropdown for ManualTriggerFilterConnectionStatusId
                case ConnectionWorkflowTriggerType.Manual:
                    if ( !connectionTypeId.HasValue )
                    {
                        break;
                    }

                    qualifierOptions = new ConnectionStatusService( RockContext ).Queryable()
                        .Where( stat => stat.ConnectionTypeId == connectionTypeId.Value || stat.ConnectionTypeId == null )
                        .OrderBy( stat => stat.Name )
                        .Select( stat => new ListItemBag { Text = stat.Name, Value = stat.Id.ToString() } )
                        .ToList();

                    break;

                case ConnectionWorkflowTriggerType.ActivityAdded:
                    if ( !connectionTypeId.HasValue )
                    {
                        break;
                    }

                    qualifierOptions = new ConnectionActivityTypeService( RockContext ).Queryable()
                        .Where( a => a.ConnectionTypeId == connectionTypeId.Value )
                        .OrderBy( a => a.Name )
                        .Select( a => new ListItemBag { Text = a.Name, Value = a.Guid.ToString() } )
                        .ToList();

                    break;
            }

            var response = new ConnectionWorkflowQualifierOptionsResponseBag
            {
                QualifierOptions = qualifierOptions
            };

            return ActionOk( response );
        }

        [BlockAction]
		/// <summary>
		/// Gets the list of valid default connector options (people) for the supplied connector group GUIDs.
		/// </summary>
		/// <param name="bag">The request bag that contains connector group Guid values.</param>
		/// <returns>A list of distinct person options eligible to be default connectors.</returns>
        public BlockActionResult GetDefaultConnectorOptions( DefaultConnectorOptionsRequestBag bag )
        {
            if ( !IsEditAllowed() )
            {
                return ActionForbidden( "Not authorized to edit connection opportunities." );
            }

            if ( bag?.GroupGuids == null || !bag.GroupGuids.Any() )
            {
                return ActionOk( new List<ListItemBag>() );
            }

            var validGroupGuids = bag.GroupGuids
                .Where( g => Guid.TryParse( g, out _ ) )
                .Select( Guid.Parse )
                .ToList();

            if ( !validGroupGuids.Any() )
            {
                return ActionOk( new List<ListItemBag>() );
            }

            /*
                11/23/2026 - MSE

                The group Guids are posted by the client. Only list members of groups
                the person can view, the same rule the group picker uses to offer them.
                The edit check above is not enough on its own because VIEW on the
                opportunity is allowed by default.

                Reason: Do not list members of a group the person cannot view.
            */
            var groupService = new GroupService( RockContext );
            var groupIds = groupService.Queryable()
                .Where( g => validGroupGuids.Contains( g.Guid ) && g.IsActive )
                .ToList()
                .Where( g => g.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
                .Select( g => g.Id )
                .ToList();

            if ( !groupIds.Any() )
            {
                return ActionOk( new List<ListItemBag>() );
            }

            var defaultConnectorOptions = new GroupMemberService( RockContext ).Queryable()
                .Include( gm => gm.Person )
                .Where( gm =>
                    groupIds.Contains( gm.GroupId ) &&
                    gm.GroupMemberStatus == GroupMemberStatus.Active &&
                    gm.Person != null )
                .Select( gm => new ListItemBag
                {
                    Value = gm.Person.PrimaryAliasId.ToString(),
                    Text = ( gm.Person.NickName ?? gm.Person.FirstName ?? "" ) + " " + ( gm.Person.LastName ?? "" )
                } )
                .DistinctBy( p => p.Value )
                .ToList();

            return ActionOk( defaultConnectorOptions );
        }

        #endregion Block Actions
    }
}
