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

using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Obsidian.UI;
using Rock.Security;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Core.DefinedValueList;
using Rock.Web.Cache;

namespace Rock.Blocks.Core
{
    /// <summary>
    /// Displays a list of defined values.
    /// </summary>
    [DisplayName( "Defined Value List" )]
    [Category( "Core" )]
    [Description( "Block for viewing values for a defined type." )]
    [IconCssClass( "ti ti-list" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    [DefinedTypeField( "Defined Type",
        Description = "If a Defined Type is set, only its Defined Values will be displayed (regardless of the querystring parameters).",
        IsRequired = false,
        Key = AttributeKey.DefinedType )]

    [Rock.Cms.DefaultBlockRole( Rock.Enums.Cms.BlockRole.Secondary )]
    [Rock.SystemGuid.EntityTypeGuid( "710916bd-4bc1-4d05-b088-381394351b53" )]
    // Was [Rock.SystemGuid.BlockTypeGuid( "f431f950-f007-493e-81c8-16559fe4c0f0" )]
    [Rock.SystemGuid.BlockTypeGuid( "0AB2D5E9-9272-47D5-90E4-4AA838D2D3EE" )]
    [CustomizedGrid]
    public class DefinedValueList : RockEntityListBlockType<DefinedValue>
    {
        #region Keys

        private static class AttributeKey
        {
            public const string DefinedType = "DefinedType";
        }

        private static class PageParameterKey
        {
            public const string DefinedTypeId = "DefinedTypeId";
        }

        #endregion Keys

        #region Fields

        /// <summary>
        /// Cached value of the current Defined Type, should be access via the <see cref="GetDefinedType(RockContext)"/> method.
        /// </summary>
        private DefinedType _definedType;

        /// <summary>
        /// Indicates if <see cref="_definedType"/> has already been loaded, so
        /// a missing or unauthorized Defined Type is not loaded again.
        /// </summary>
        private bool _isDefinedTypeLoaded;

        #endregion

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = new ListBlockBox<DefinedValueListOptionsBag>();
            var builder = GetGridBuilder();

            var isAddDeleteEnabled = GetIsAddDeleteEnabled();
            box.IsAddEnabled = isAddDeleteEnabled;
            box.IsDeleteEnabled = isAddDeleteEnabled;
            box.ExpectedRowCount = null;
            box.Options = GetBoxOptions();
            box.GridDefinition = builder.BuildDefinition();
            box.SecurityGrantToken = GetSecurityGrantToken();

            return box;
        }

        /// <inheritdoc/>
        protected override string RenewSecurityGrantToken()
        {
            return GetSecurityGrantToken();
        }

        /// <summary>
        /// Gets the security grant token that will be used by UI controls on
        /// this block to ensure they have the proper permissions.
        /// </summary>
        /// <returns>A string that represents the security grant token.</string>
        private string GetSecurityGrantToken()
        {
            var securityGrant = new Rock.Security.SecurityGrant();

            var fieldTypes = FieldTypeCache.All();

            foreach ( var fieldType in fieldTypes )
            {
                if ( fieldType.Field is Rock.Field.ISecurityGrantFieldType grantFieldType )
                {
                    grantFieldType.AddRulesToSecurityGrant( securityGrant, new Dictionary<string, string>() );
                }
            }

            var entity = GetDefinedType();

            if ( entity != null )
            {
                var attributes = AttributeCache.GetByEntityTypeQualifier( new DefinedValue().TypeId, "DefinedTypeId", entity.Id.ToString(), true );
                securityGrant.AddRulesForAttributes( attributes );
            }

            return securityGrant.ToToken();
        }

        /// <summary>
        /// Gets the box options required for the component to render the list.
        /// </summary>
        /// <returns>The options that provide additional details to the block.</returns>
        private DefinedValueListOptionsBag GetBoxOptions()
        {
            var definedType = GetDefinedType();
            var options = new DefinedValueListOptionsBag()
            {
                IsBlockVisible = definedType != null,
                IsCategorizedValuesEnabled = definedType?.CategorizedValuesEnabled == true,
                DefinedTypeName = definedType?.Name,
                IsSecurityOnValuesEnabled = definedType?.EnableSecurityOnValues == true,
                EntityTypeQualifierValue = definedType?.Id.ToString()
            };
            return options;
        }

        /// <summary>
        /// Determines if the add button should be enabled in the grid.
        /// <summary>
        /// <returns>A boolean value that indicates if the add button should be enabled.</returns>
        private bool GetIsAddDeleteEnabled()
        {
            return BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson );
        }

        /// <inheritdoc/>
        protected override IQueryable<DefinedValue> GetListQueryable( RockContext rockContext )
        {
            var definedType = GetDefinedType();
            IEnumerable<DefinedValue> definedValues = new List<DefinedValue>();

            if ( definedType != null )
            {
                definedValues = new DefinedValueService( rockContext ).Queryable()
                    .Include( dv => dv.Category )
                    .Include( dv => dv.DefinedType )
                    .Where( dv => dv.DefinedTypeId == definedType.Id );
            }

            return definedValues.AsQueryable();
        }

        /// <inheritdoc/>
        protected override IQueryable<DefinedValue> GetOrderedListQueryable( IQueryable<DefinedValue> queryable, RockContext rockContext )
        {
            return queryable.OrderBy( dv => dv.Order );
        }

        /// <inheritdoc/>
        protected override List<DefinedValue> GetListItems( IQueryable<DefinedValue> queryable, RockContext rockContext )
        {
            var items = queryable.ToList();
            return items.Where( dv => dv.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) ).ToList();
        }

        /// <inheritdoc/>
        protected override GridBuilder<DefinedValue> GetGridBuilder()
        {
            var definedType = GetDefinedType();

            return new GridBuilder<DefinedValue>()
                .WithBlock( this )
                .AddTextField( "idKey", a => a.IdKey )
                .AddTextField( "value", a => a.Value )
                .AddTextField( "description", a => a.Description )
                .AddField( "isActive", a => a.IsActive )
                .AddTextField( "category", a => a.Category?.Name )
                .AddField( "isSystem", a => a.IsSystem )
                .AddField( "isSecurityDisabled", _ => definedType?.EnableSecurityOnValues != true )
                .AddAttributeFields( GetGridAttributes() );
        }

        /// <inheritdoc/>
        protected override List<AttributeCache> BuildGridAttributes()
        {
            var entityTypeId = EntityTypeCache.Get<DefinedValue>( false )?.Id;

            if ( entityTypeId.HasValue )
            {
                var definedType = GetDefinedType();
                return AttributeCache.GetOrderedGridAttributes( entityTypeId, "DefinedTypeId", definedType?.Id.ToString() );
            }

            return new List<AttributeCache>();
        }

        /// <summary>
        /// Gets the specified Defined Type either from the block settings or query params.
        /// </summary>
        /// <returns></returns>
        private DefinedType GetDefinedType()
        {
            if ( !_isDefinedTypeLoaded )
            {
                var definedTypeService = new DefinedTypeService( RockContext );
                DefinedType definedType;

                // A configured defined type takes precedence over any definedTypeId param value that is passed in.
                if ( Guid.TryParse( GetAttributeValue( AttributeKey.DefinedType ), out Guid definedTypeGuid ) )
                {
                    definedType = definedTypeService.GetInclude( definedTypeGuid, dt => dt.Category );
                }
                else
                {
                    definedType = definedTypeService.GetInclude( PageParameter( PageParameterKey.DefinedTypeId ), dt => dt.Category );
                }

                if ( definedType != null && definedType.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
                {
                    _definedType = definedType;
                }

                _isDefinedTypeLoaded = true;
            }

            return _definedType;
        }

        /// <summary>
        /// Gets the bag for editing the Defined Value.
        /// </summary>
        /// <param name="entity">The entity to be represented for editing purposes.</param>
        /// <returns>A <see cref="DefinedValueBag"/> that represents the entity.</returns>
        private DefinedValueBag GetEntityBagForEdit( DefinedValue entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = new DefinedValueBag()
            {
                Category = entity.Category.ToListItemBag(),
                Description = entity.Description,
                IdKey = entity.IdKey,
                IsActive = entity.IsActive,
                Value = entity.Value,
                Id = entity.Id,
            };

            bag.LoadAttributesAndValuesForPublicEdit( entity, RequestContext.CurrentPerson, enforceSecurity: false );

            return bag;
        }

        /// <summary>
        /// Determines whether the defined value belongs to the defined type
        /// that this block is displaying and the current person can view it.
        /// </summary>
        /// <param name="definedValue">The defined value to check.</param>
        /// <returns><c>true</c> if the defined value belongs to the defined type and can be viewed; otherwise, <c>false</c>.</returns>
        private bool IsValueOfDefinedType( DefinedValue definedValue )
        {
            var definedType = GetDefinedType();

            /*
                12/03/2026 - MSE

                The list hides values the person cannot view, so the edit, save
                and delete actions must not act on one either.

                Reason: A hidden value's key must not reveal or change it.
            */
            return definedType != null
                && definedValue.DefinedTypeId == definedType.Id
                && definedValue.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson );
        }

        #endregion

        #region Block Actions

        /// <summary>
        /// Changes the ordered position of a single item.
        /// </summary>
        /// <param name="key">The identifier of the item that will be moved.</param>
        /// <param name="beforeKey">The identifier of the item it will be placed before.</param>
        /// <returns>An empty result that indicates if the operation succeeded.</returns>
        [BlockAction]
        public BlockActionResult ReorderItem( string key, string beforeKey )
        {
            if ( !GetIsAddDeleteEnabled() )
            {
                return ActionBadRequest( "Not authorized to reorder items." );
            }

            // Get the queryable and make sure it is ordered correctly.
            var qry = GetListQueryable( RockContext );
            qry = GetOrderedListQueryable( qry, RockContext );

            // Get the entities from the database.
            var allItems = qry.ToList();
            var items = GetListItems( allItems.AsQueryable(), RockContext );

            // Both keys must be values the person can view.
            if ( !items.ReorderEntity( key, beforeKey ) )
            {
                return ActionBadRequest( "Invalid reorder attempt." );
            }

            // Renumber every value, so the values hidden from this person keep
            // their place instead of tying with a visible value's new Order.
            allItems.ReorderEntity( key, beforeKey );

            RockContext.SaveChanges();

            return ActionOk();
        }

        /// <summary>
        /// Deletes the specified entity.
        /// </summary>
        /// <param name="key">The identifier of the entity to be deleted.</param>
        /// <returns>An empty result that indicates if the operation succeeded.</returns>
        [BlockAction]
        public BlockActionResult Delete( string key )
        {
            var entityService = new DefinedValueService( RockContext );
            var entity = entityService.Get( key, !PageCache.Layout.Site.DisablePredictableIds );

            // Only allow values of the defined type being displayed to be deleted.
            if ( entity == null || !IsValueOfDefinedType( entity ) )
            {
                return ActionBadRequest( $"{DefinedValue.FriendlyTypeName} not found." );
            }

            if ( !BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( $"Not authorized to delete {DefinedValue.FriendlyTypeName}." );
            }

            if ( !entityService.CanDelete( entity, out var errorMessage ) )
            {
                return ActionBadRequest( errorMessage );
            }

            entityService.Delete( entity );
            RockContext.SaveChanges();

            return ActionOk();
        }

        /// <summary>
        /// Gets the specified entity for editing.
        /// </summary>
        /// <param name="key">The identifier of the entity to be edited.</param>
        [BlockAction]
        public BlockActionResult Edit( string key )
        {
            if ( !BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( $"Not authorized to edit ${DefinedValue.FriendlyTypeName}." );
            }

            var entityService = new DefinedValueService( RockContext );
            var entity = entityService.Get( key, !PageCache.Layout.Site.DisablePredictableIds );

            // Only allow values of the defined type being displayed to be edited.
            if ( entity != null && !IsValueOfDefinedType( entity ) )
            {
                return ActionBadRequest( $"{DefinedValue.FriendlyTypeName} not found." );
            }

            if ( entity == null )
            {
                var definedType = GetDefinedType();

                if ( definedType == null )
                {
                    return ActionBadRequest( $"{DefinedType.FriendlyTypeName} not found." );
                }

                entity = new DefinedValue
                {
                    Id = 0,
                    DefinedTypeId = definedType.Id,
                    IsSystem = false
                };
            }

            entity.LoadAttributes();

            return ActionOk( GetEntityBagForEdit( entity ) );
        }

        /// <summary>
        /// Saves the specified entity.
        /// </summary>
        /// <param name="bag">The bag that contains all the information required to save.</param>
        /// <returns>An empty result that indicates if the operation succeeded.</returns>
        [BlockAction]
        public BlockActionResult Save( DefinedValueBag bag )
        {
            var definedType = GetDefinedType();
            var entityService = new DefinedValueService( RockContext );
            DefinedValue entity;

            if ( !BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( $"Not authorized to edit ${DefinedValue.FriendlyTypeName}." );
            }

            if ( definedType == null )
            {
                return ActionBadRequest( $"{DefinedType.FriendlyTypeName} not found." );
            }

            if ( bag.IdKey.IsNullOrWhiteSpace() )
            {
                entity = new DefinedValue
                {
                    Id = 0,
                    DefinedTypeId = definedType.Id,
                    IsSystem = false
                };

                var orders = entityService.Queryable()
                    .Where( d => d.DefinedTypeId == definedType.Id )
                    .Select( d => d.Order )
                    .ToList();

                entity.Order = orders.Any() ? orders.Max() + 1 : 0;
            }
            else
            {
                entity = entityService.Get( bag.IdKey, !PageCache.Layout.Site.DisablePredictableIds );
            }

            // Only allow values of the defined type being displayed to be saved.
            if ( entity == null || !IsValueOfDefinedType( entity ) )
            {
                return ActionBadRequest( $"{DefinedValue.FriendlyTypeName} not found." );
            }

            entity.LoadAttributes( RockContext );

            entity.Value = bag.Value;
            entity.Description = bag.Description;
            entity.IsActive = bag.IsActive;
            entity.CategoryId = bag.Category.GetEntityId<Category>( RockContext );

            if ( bag.AttributeValues != null )
            {
                entity.SetPublicAttributeValues( bag.AttributeValues, RequestContext.CurrentPerson, enforceSecurity: false );
            }

            if ( !entity.IsValid )
            {
                return ActionBadRequest( entity.ValidationResults.Select( r => r.ErrorMessage ).FirstOrDefault() );
            }

            RockContext.WrapTransaction( () =>
            {
                if ( entity.Id.Equals( 0 ) )
                {
                    entityService.Add( entity );
                }

                RockContext.SaveChanges();

                entity.SaveAttributeValues( RockContext );
            } );

            return ActionOk();
        }

        #endregion
    }
}
