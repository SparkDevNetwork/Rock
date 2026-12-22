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
using System.IO;
using System.Linq;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Cms.LayoutDetail;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace Rock.Blocks.Cms
{
    /// <summary>
    /// Displays the details of a particular layout.
    /// </summary>
    /// <seealso cref="Rock.Blocks.RockDetailBlockType" />

    [DisplayName( "Layout Detail" )]
    [Category( "CMS" )]
    [Description( "Displays the details of a particular layout." )]
    [IconCssClass( "ti ti-question-mark" )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    #endregion

    [Rock.SystemGuid.EntityTypeGuid( "b85c080a-f645-430a-b0d4-8eee689f4265" )]
    [Rock.SystemGuid.BlockTypeGuid( "68B9D63D-D714-473A-89F2-62EB1602E00A" )]
    // was [Rock.SystemGuid.BlockTypeGuid( "64c3b64a-cdb3-4e5f-bc54-0e3d50aac564" )]
    public class LayoutDetail : RockDetailBlockType, IBreadCrumbBlock
    {
        #region Keys

        private static class PageParameterKey
        {
            public const string LayoutId = "LayoutId";
            public const string SiteId = "SiteId";
        }

        private static class NavigationUrlKey
        {
            public const string ParentPage = "ParentPage";
        }

        #endregion Keys

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var box = new DetailBlockBox<LayoutBag, LayoutDetailOptionsBag>();

                SetBoxInitialEntityState( box, true, rockContext );

                box.NavigationUrls = GetBoxNavigationUrls();
                box.Options = GetBoxOptions( box.IsEditable, rockContext );
                box.QualifiedAttributeProperties = AttributeCache.GetAttributeQualifiedColumns<Layout>();

                return box;
            }
        }

        /// <inheritdoc/>
        public BreadCrumbResult GetBreadCrumbs( PageReference pageReference )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var key = pageReference.GetPageParameter( PageParameterKey.LayoutId );
                var siteKey = pageReference.GetPageParameter( PageParameterKey.SiteId );
                var pageParameters = new Dictionary<string, string>();
                var additionalParameters = new Dictionary<string, string>();

                var data = new LayoutService( rockContext )
                    .GetSelect( key, l => new
                    {
                        l.Name,
                        l.SiteId
                    } );

                if ( data != null )
                {
                    pageParameters.Add( PageParameterKey.LayoutId, key );
                    siteKey = IdHasher.Instance.GetHash( data.SiteId );
                }

                // The parent page needs to know which site to link to.
                if ( siteKey.IsNotNullOrWhiteSpace() )
                {
                    additionalParameters.Add( PageParameterKey.SiteId, siteKey );
                }

                var breadCrumbPageRef = new PageReference( pageReference.PageId, 0, pageParameters );
                var breadCrumb = new BreadCrumbLink( data?.Name ?? "New Layout", breadCrumbPageRef );

                return new BreadCrumbResult
                {
                    BreadCrumbs = new List<IBreadCrumb> { breadCrumb },
                    AdditionalParameters = additionalParameters
                };
            }
        }

        /// <summary>
        /// Gets the box options required for the component to render the view
        /// or edit the entity.
        /// </summary>
        /// <param name="isEditable"><c>true</c> if the entity is editable; otherwise <c>false</c>.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The options that provide additional details to the block.</returns>
        private LayoutDetailOptionsBag GetBoxOptions( bool isEditable, RockContext rockContext )
        {
            var options = new LayoutDetailOptionsBag();
            options.LayoutFileOptions = new List<ViewModels.Utility.ListItemBag>();
            var entity = GetInitialEntity( rockContext );

            var site = SiteCache.Get( entity.SiteId );
            if ( site != null && isEditable )
            {
                var physicalRootFolder = AppDomain.CurrentDomain.BaseDirectory;
                var virtualThemeLayoutFolder = $"~/Themes/{site.Theme}/Layouts";
                string physicalFolder = Path.Combine( physicalRootFolder, $"Themes\\{site.Theme}\\Layouts" );

                DirectoryInfo di = new DirectoryInfo( physicalFolder );
                if ( di.Exists )
                {
                    foreach ( var file in di.GetFiles( "*.aspx", SearchOption.AllDirectories ) )
                    {
                        options.LayoutFileOptions.Add( new ListItemBag
                        {
                            Text = file.FullName.Replace( physicalFolder, virtualThemeLayoutFolder ).Replace( @"\", "/" ),
                            Value = Path.GetFileNameWithoutExtension( file.Name )
                        } );
                    }
                }
            }

            return options;
        }

        /// <summary>
        /// Validates the Layout for any final information that might not be
        /// valid after storing all the data from the client.
        /// </summary>
        /// <param name="layout">The Layout to be validated.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="errorMessage">On <c>false</c> return, contains the error message.</param>
        /// <returns><c>true</c> if the Layout is valid, <c>false</c> otherwise.</returns>
        private bool ValidateLayout( Layout layout, RockContext rockContext, out string errorMessage )
        {
            errorMessage = null;

            return true;
        }

        /// <summary>
        /// Sets the initial entity state of the box. Populates the Entity or
        /// ErrorMessage properties depending on the entity and permissions.
        /// </summary>
        /// <param name="box">The box to be populated.</param>
        /// <param name="loadAttributes"><c>true</c> if attributes and values should be loaded; otherwise <c>false</c>.</param>
        /// <param name="rockContext">The rock context.</param>
        private void SetBoxInitialEntityState( DetailBlockBox<LayoutBag, LayoutDetailOptionsBag> box, bool loadAttributes, RockContext rockContext )
        {
            var entity = GetInitialEntity( rockContext );

            if ( entity != null )
            {
                var isViewable = entity.IsAuthorized( Rock.Security.Authorization.VIEW, RequestContext.CurrentPerson );
                box.IsEditable = entity.IsAuthorized( Rock.Security.Authorization.EDIT, RequestContext.CurrentPerson );

                if ( loadAttributes )
                {
                    entity.LoadAttributes( rockContext );
                }

                if ( entity.Id != 0 )
                {
                    // Existing entity was found, prepare for view mode by default.
                    if ( isViewable )
                    {
                        box.Entity = GetEntityBagForView( entity, loadAttributes );
                        box.SecurityGrantToken = GetSecurityGrantToken( entity );
                    }
                    else
                    {
                        box.ErrorMessage = EditModeMessage.NotAuthorizedToView( Layout.FriendlyTypeName );
                    }
                }
                else
                {
                    // New entity is being created, prepare for edit mode by default.
                    if ( box.IsEditable )
                    {
                        box.Entity = GetEntityBagForEdit( entity, loadAttributes );
                        box.SecurityGrantToken = GetSecurityGrantToken( entity );
                    }
                    else
                    {
                        box.ErrorMessage = EditModeMessage.NotAuthorizedToEdit( Layout.FriendlyTypeName );
                    }
                }
            }
            else
            {
                box.ErrorMessage = $"The {Layout.FriendlyTypeName} was not found.";
            }
        }

        /// <summary>
        /// Gets the entity bag that is common between both view and edit modes.
        /// </summary>
        /// <param name="entity">The entity to be represented as a bag.</param>
        /// <returns>A <see cref="LayoutBag"/> that represents the entity.</returns>
        private LayoutBag GetCommonEntityBag( Layout entity )
        {
            if ( entity == null )
            {
                return null;
            }

            return new LayoutBag
            {
                IdKey = entity.IdKey,
                Description = entity.Description,
                FileName = entity.FileName,
                IsSystem = entity.IsSystem,
                Name = entity.Name,
                SiteId = entity.SiteId
            };
        }

        /// <summary>
        /// Gets the bag for viewing the specied entity.
        /// </summary>
        /// <param name="entity">The entity to be represented for view purposes.</param>
        /// <param name="loadAttributes"><c>true</c> if attributes and values should be loaded; otherwise <c>false</c>.</param>
        /// <returns>A <see cref="LayoutBag"/> that represents the entity.</returns>
        private LayoutBag GetEntityBagForView( Layout entity, bool loadAttributes )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            if ( loadAttributes )
            {
                bag.LoadAttributesAndValuesForPublicView( entity, RequestContext.CurrentPerson, enforceSecurity: false, attributeFilter: IsAttributeViewable );
            }

            return bag;
        }

        /// <summary>
        /// Gets the bag for editing the specied entity.
        /// </summary>
        /// <param name="entity">The entity to be represented for edit purposes.</param>
        /// <param name="loadAttributes"><c>true</c> if attributes and values should be loaded; otherwise <c>false</c>.</param>
        /// <returns>A <see cref="LayoutBag"/> that represents the entity.</returns>
        private LayoutBag GetEntityBagForEdit( Layout entity, bool loadAttributes )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            if ( loadAttributes )
            {
                bag.LoadAttributesAndValuesForPublicEdit( entity, RequestContext.CurrentPerson, enforceSecurity: false, attributeFilter: IsAttributeEditable );
            }

            return bag;
        }

        /// <summary>
        /// Updates the entity from the data in the save box.
        /// </summary>
        /// <param name="entity">The entity to be updated.</param>
        /// <param name="box">The box containing the information to be updated.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns><c>true</c> if the box was valid and the entity was updated, <c>false</c> otherwise.</returns>
        private bool UpdateEntityFromBox( Layout entity, DetailBlockBox<LayoutBag, LayoutDetailOptionsBag> box, RockContext rockContext )
        {
            if ( box.ValidProperties == null )
            {
                return false;
            }

            box.IfValidProperty( nameof( box.Entity.Description ),
                () => entity.Description = box.Entity.Description );

            box.IfValidProperty( nameof( box.Entity.FileName ),
                () => entity.FileName = box.Entity.FileName );

            box.IfValidProperty( nameof( box.Entity.IsSystem ),
                () => entity.IsSystem = box.Entity.IsSystem );

            box.IfValidProperty( nameof( box.Entity.Name ),
                () => entity.Name = box.Entity.Name );

            // Only allow UI to set SiteId if hasn't been set yet.
            if ( entity.SiteId == 0 )
            {
                box.IfValidProperty( nameof( box.Entity.SiteId ),
                    () => entity.SiteId = box.Entity.SiteId );
            }

            box.IfValidProperty( nameof( box.Entity.AttributeValues ),
                () =>
                {
                    entity.LoadAttributes( rockContext );

                    entity.SetPublicAttributeValues( box.Entity.AttributeValues, RequestContext.CurrentPerson, enforceSecurity: false, attributeFilter: IsAttributeEditable );
                } );

            return true;
        }

        /// <summary>
        /// Gets the initial entity from page parameters or creates a new entity
        /// if page parameters requested creation.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The <see cref="Layout"/> to be viewed or edited on the page.</returns>
        private Layout GetInitialEntity( RockContext rockContext )
        {
            var layout = GetInitialEntity<Layout, LayoutService>( rockContext, PageParameterKey.LayoutId );

            if ( layout.Id == 0 )
            {
                var siteIdParam = PageParameter( PageParameterKey.SiteId );
                var siteId = Rock.Utility.IdHasher.Instance.GetId( siteIdParam ) ?? siteIdParam.AsIntegerOrNull();
                if ( siteId.HasValue )
                {
                    layout.SiteId = siteId.Value;
                }
            }

            return layout;
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            var siteId = RequestContext.GetPageParameter( PageParameterKey.SiteId );
            return new Dictionary<string, string>
            {
                [NavigationUrlKey.ParentPage] = this.GetParentPageUrl( new Dictionary<string, string>
                {
                    [PageParameterKey.SiteId] = siteId
                } )
            };
        }

        /// <inheritdoc/>
        protected override string RenewSecurityGrantToken()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entity = GetInitialEntity( rockContext );

                if ( entity != null )
                {
                    entity.LoadAttributes( rockContext );
                }

                return GetSecurityGrantToken( entity );
            }
        }

        /// <summary>
        /// Gets the security grant token that will be used by UI controls on
        /// this block to ensure they have the proper permissions.
        /// </summary>
        /// <param name="entity">The entity being viewed or edited on this block.</param>
        /// <returns>A string that represents the security grant token.</string>
        private string GetSecurityGrantToken( IHasAttributes entity )
        {
            return new Rock.Security.SecurityGrant()
                .AddRulesForAttributes( entity, RequestContext.CurrentPerson )
                .ToToken();
        }

        /// <summary>
        /// Attempts to load an entity to be used for an edit action.
        /// </summary>
        /// <param name="idKey">The identifier key of the entity to load.</param>
        /// <param name="rockContext">The database context to load the entity from.</param>
        /// <param name="entity">Contains the entity that was loaded when <c>true</c> is returned.</param>
        /// <param name="error">Contains the action error result when <c>false</c> is returned.</param>
        /// <returns><c>true</c> if the entity was loaded and passed security checks.</returns>
        private bool TryGetEntityForEditAction( string idKey, RockContext rockContext, out Layout entity, out BlockActionResult error )
        {
            var entityService = new LayoutService( rockContext );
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
                entity = new Layout();
                entityService.Add( entity );
            }

            if ( entity == null )
            {
                error = ActionBadRequest( $"{Layout.FriendlyTypeName} not found." );
                return false;
            }

            if ( !entity.IsAuthorized( Rock.Security.Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                error = ActionBadRequest( $"Not authorized to edit {Layout.FriendlyTypeName}." );
                return false;
            }

            return true;
        }

        /*
            12/03/2026 - MSE

            This block is secured by block security, not entity security, so the
            attribute helpers are called with enforceSecurity: false. Turning it on
            would fall back to entity and Global Default security when an attribute
            has no rule of its own, which would hide attributes from people the
            block already allows. Instead these filters apply only the rules set
            explicitly on the attribute itself (AuthorizedForEntity without the
            parent authority walk). When the attribute has no rule for the action
            the block security that was already checked decides. Attributes that
            are viewable but not editable are left out of the edit form, and their
            stored values are kept on save.

            Reason: Honor attribute-level View and Edit security.
        */

        /// <summary>
        /// Determines if the current person is allowed to view the attribute
        /// on this block. Only security rules defined directly on the attribute
        /// are considered; otherwise the block security applies.
        /// </summary>
        /// <param name="attribute">The attribute to check.</param>
        /// <returns><c>true</c> if the attribute can be viewed; otherwise <c>false</c>.</returns>
        private bool IsAttributeViewable( AttributeCache attribute )
        {
            return Rock.Security.Authorization.AuthorizedForEntity( attribute, Rock.Security.Authorization.VIEW, RequestContext.CurrentPerson ) ?? true;
        }

        /// <summary>
        /// Determines if the current person is allowed to edit the attribute
        /// on this block. The attribute must also be viewable. Only security
        /// rules defined directly on the attribute are considered; otherwise
        /// the block security applies.
        /// </summary>
        /// <param name="attribute">The attribute to check.</param>
        /// <returns><c>true</c> if the attribute can be edited; otherwise <c>false</c>.</returns>
        private bool IsAttributeEditable( AttributeCache attribute )
        {
            if ( !IsAttributeViewable( attribute ) )
            {
                return false;
            }

            return Rock.Security.Authorization.AuthorizedForEntity( attribute, Rock.Security.Authorization.EDIT, RequestContext.CurrentPerson ) ?? true;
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
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( !TryGetEntityForEditAction( key, rockContext, out var entity, out var actionError ) )
                {
                    return actionError;
                }

                entity.LoadAttributes( rockContext );

                var box = new DetailBlockBox<LayoutBag, LayoutDetailOptionsBag>
                {
                    Entity = GetEntityBagForEdit( entity, true )
                };

                return ActionOk( box );
            }
        }

        /// <summary>
        /// Saves the entity contained in the box.
        /// </summary>
        /// <param name="box">The box that contains all the information required to save.</param>
        /// <returns>A new entity bag to be used when returning to view mode, or the URL to redirect to after creating a new entity.</returns>
        [BlockAction]
        public BlockActionResult Save( DetailBlockBox<LayoutBag, LayoutDetailOptionsBag> box )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityService = new LayoutService( rockContext );

                if ( !TryGetEntityForEditAction( box.Entity.IdKey, rockContext, out var entity, out var actionError ) )
                {
                    return actionError;
                }

                // Update the entity instance from the information in the bag.
                if ( !UpdateEntityFromBox( entity, box, rockContext ) )
                {
                    return ActionBadRequest( "Invalid data." );
                }

                // The site of a new layout comes from the posted bag, so check Edit on that site.
                if ( entity.Id == 0 )
                {
                    var site = SiteCache.Get( entity.SiteId );
                    if ( site == null || !site.IsAuthorized( Rock.Security.Authorization.EDIT, RequestContext.CurrentPerson ) )
                    {
                        return ActionBadRequest( "Not authorized to add a layout to this site." );
                    }
                }

                // Ensure everything is valid before saving.
                if ( !ValidateLayout( entity, rockContext, out var validationMessage ) )
                {
                    return ActionBadRequest( validationMessage );
                }

                var isNew = entity.Id == 0;

                rockContext.WrapTransaction( () =>
                {
                    rockContext.SaveChanges();
                    entity.SaveAttributeValues( rockContext );
                } );

                if ( isNew )
                {
                    return ActionContent( System.Net.HttpStatusCode.Created, this.GetCurrentPageUrl( new Dictionary<string, string>
                    {
                        [PageParameterKey.LayoutId] = entity.IdKey
                    } ) );
                }

                // Ensure navigation properties will work now.
                entity = entityService.Get( entity.Id );
                entity.LoadAttributes( rockContext );

                return ActionOk( GetEntityBagForView( entity, true ) );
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
            return ActionBadRequest( "Layout deletion is not allowed." );
        }

        /// <summary>
        /// Refreshes the list of attributes that can be displayed for editing
        /// purposes based on any modified values on the entity.
        /// </summary>
        /// <param name="box">The box that contains all the information about the entity being edited.</param>
        /// <returns>A box that contains the entity and attribute information.</returns>
        [BlockAction]
        public BlockActionResult RefreshAttributes( DetailBlockBox<LayoutBag, LayoutDetailOptionsBag> box )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( !TryGetEntityForEditAction( box.Entity.IdKey, rockContext, out var entity, out var actionError ) )
                {
                    return actionError;
                }

                // Update the entity instance from the information in the bag.
                if ( !UpdateEntityFromBox( entity, box, rockContext ) )
                {
                    return ActionBadRequest( "Invalid data." );
                }

                // Reload attributes based on the new property values.
                entity.LoadAttributes( rockContext );

                var refreshedBox = new DetailBlockBox<LayoutBag, LayoutDetailOptionsBag>
                {
                    Entity = GetEntityBagForEdit( entity, true )
                };

                var oldAttributeGuids = box.Entity.Attributes.Values.Select( a => a.AttributeGuid ).ToList();
                var newAttributeGuids = refreshedBox.Entity.Attributes.Values.Select( a => a.AttributeGuid );

                // If the attributes haven't changed then return a 204 status code.
                if ( oldAttributeGuids.SequenceEqual( newAttributeGuids ) )
                {
                    return ActionStatusCode( System.Net.HttpStatusCode.NoContent );
                }

                // Replace any values for attributes that haven't changed with
                // the value sent by the client. This ensures any unsaved attribute
                // value changes are not lost.
                foreach ( var kvp in refreshedBox.Entity.Attributes )
                {
                    if ( oldAttributeGuids.Contains( kvp.Value.AttributeGuid ) )
                    {
                        refreshedBox.Entity.AttributeValues[kvp.Key] = box.Entity.AttributeValues[kvp.Key];
                    }
                }

                return ActionOk( refreshedBox );
            }
        }

        #endregion
    }
}
