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
using Rock.Configuration;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Security.SecurityGrantRules;
using Rock.Tasks;
using Rock.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Event.EventItemDetail;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Blocks.Event
{
    /// <summary>
    /// Displays the details of a particular event item.
    /// </summary>

    [DisplayName( "Calendar Event Item Detail" )]
    [Category( "Event" )]
    [Description( "Displays the details of the given calendar event item." )]
    [IconCssClass( "ti ti-question-mark" )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    #endregion

    [Rock.SystemGuid.EntityTypeGuid( "e09743b1-cc81-4d00-b3e1-5825a178a473" )]
    [Rock.SystemGuid.BlockTypeGuid( "39E3476D-1BA1-438D-887F-03DD23639221" )]
    // was [Rock.SystemGuid.BlockTypeGuid( "63d0dfb8-1f9e-464a-a603-2252034bc6af" )]
    public class EventItemDetail : RockDetailBlockType, IBreadCrumbBlock
    {
        #region Keys

        private static class PageParameterKey
        {
            public const string EventItemId = "EventItemId";
            public const string EventCalendarId = "EventCalendarId";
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
                var box = new DetailBlockBox<EventItemBag, EventItemDetailOptionsBag>();

                SetBoxInitialEntityState( box, rockContext );

                box.NavigationUrls = GetBoxNavigationUrls();
                box.Options = GetBoxOptions();
                box.QualifiedAttributeProperties = AttributeCache.GetAttributeQualifiedColumns<EventItem>();

                return box;
            }
        }

        /// <summary>
        /// Gets the box options required for the component to render the view
        /// or edit the entity.
        /// </summary>
        /// <returns>The options that provide additional details to the block.</returns>
        private EventItemDetailOptionsBag GetBoxOptions()
        {
            var audiences = new List<ListItemBag>();

            var definedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.MARKETING_CAMPAIGN_AUDIENCE_TYPE.AsGuid() );

            if ( definedType != null )
            {
                audiences = definedType.DefinedValues.Where( a => a.IsActive ).ToList().ConvertAll( dv => dv.ToListItemBag() );
            }

            var options = new EventItemDetailOptionsBag()
            {
                Audiences = audiences,
                // Only offer the segments the current person is allowed to view.
                SegmentOptions = PersonalizationSegmentCache.All()
                    .Where( s => s.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
                    .OrderBy( s => s.Name )
                    .ToListItemBagList(),
                RequestFilterOptions = RequestFilterCache.All()
                    .OrderBy( f => f.Name )
                    .ToListItemBagList()
            };

            return options;
        }

        /// <summary>
        /// Validates the EventItem for any final information that might not be
        /// valid after storing all the data from the client.
        /// </summary>
        /// <param name="eventItem">The EventItem to be validated.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="errorMessage">On <c>false</c> return, contains the error message.</param>
        /// <returns><c>true</c> if the EventItem is valid, <c>false</c> otherwise.</returns>
        private bool ValidateEventItem( EventItem eventItem, RockContext rockContext, out string errorMessage )
        {
            errorMessage = null;

            return true;
        }

        /// <summary>
        /// Resolves the calendar that the block is operating within, mirroring the legacy
        /// Web Forms "_calendarId" logic. This is the calendar indicated by the page parameter,
        /// or - when no page parameter is supplied - the first calendar (ordered by name) that
        /// the current person is authorized to edit.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The resolved calendar identifier, or <c>null</c> if none could be determined.</returns>
        private int? GetEditContextCalendarId( RockContext rockContext )
        {
            var idParam = PageParameter( PageParameterKey.EventCalendarId );
            var calendarId = IdHasher.Instance.GetId( idParam ) ?? idParam.AsIntegerOrNull();

            if ( calendarId.HasValue )
            {
                return calendarId;
            }

            // No calendar was specified on the page, so fall back to the first calendar (by name)
            // that the current person is authorized to edit.
            var currentPerson = RequestContext.CurrentPerson;
            foreach ( var calendar in new EventCalendarService( rockContext )
                .Queryable().AsNoTracking()
                .OrderBy( c => c.Name ) )
            {
                if ( calendar.IsAuthorized( Authorization.EDIT, currentPerson ) )
                {
                    return calendar.Id;
                }
            }

            return null;
        }

        /// <summary>
        /// Determines whether the current person is authorized to add, edit, or delete the event
        /// item. This mirrors the legacy Web Forms block exactly: edit rights are granted by either
        /// block-level Edit security or Edit security on the calendar the block is operating within
        /// (see <see cref="GetEditContextCalendarId"/>). In addition, an existing item may only be
        /// edited from a calendar it actually belongs to. Event items are not
        /// secured individually; they inherit their edit authorization from their calendars.
        /// </summary>
        /// <param name="entity">The event item being added, edited, or deleted.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns><c>true</c> if the current person is authorized to edit the event item; otherwise <c>false</c>.</returns>
        private bool IsAuthorizedToEdit( EventItem entity, RockContext rockContext )
        {
            var currentPerson = RequestContext.CurrentPerson;
            var contextCalendarId = GetEditContextCalendarId( rockContext );

            // Edit rights come from block-level Edit security or Edit security on the context calendar.
            var canEdit = BlockCache.IsAuthorized( Authorization.EDIT, currentPerson );

            if ( !canEdit && contextCalendarId.HasValue )
            {
                var contextCalendar = new EventCalendarService( rockContext ).Get( contextCalendarId.Value );
                canEdit = contextCalendar != null && contextCalendar.IsAuthorized( Authorization.EDIT, currentPerson );
            }

            if ( !canEdit )
            {
                return false;
            }

            // An existing item may only be edited from a calendar it belongs to.
            if ( entity.Id != 0 && !entity.EventCalendarItems.Any( i => i.EventCalendarId == ( contextCalendarId ?? 0 ) ) )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether the current person is authorized to approve (or unapprove) the event
        /// item. This mirrors the legacy Web Forms "_canApprove": block-level Administrate rights, or
        /// Approve/Administrate rights on the calendar the block is operating within. Edit rights alone
        /// do not grant approval.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns><c>true</c> if the current person is authorized to approve the event item; otherwise <c>false</c>.</returns>
        private bool IsAuthorizedToApprove( RockContext rockContext )
        {
            var currentPerson = RequestContext.CurrentPerson;

            // Block-level Administrate rights always allow approving.
            if ( BlockCache.IsAuthorized( Authorization.ADMINISTRATE, currentPerson ) )
            {
                return true;
            }

            // Otherwise approving requires Approve or Administrate rights on the context calendar.
            var contextCalendarId = GetEditContextCalendarId( rockContext );
            if ( !contextCalendarId.HasValue )
            {
                return false;
            }

            var contextCalendar = new EventCalendarService( rockContext ).Get( contextCalendarId.Value );
            return contextCalendar != null
                && ( contextCalendar.IsAuthorized( Authorization.APPROVE, currentPerson )
                    || contextCalendar.IsAuthorized( Authorization.ADMINISTRATE, currentPerson ) );
        }

        /// <summary>
        /// Sets the initial entity state of the box. Populates the Entity or
        /// ErrorMessage properties depending on the entity and permissions.
        /// </summary>
        /// <param name="box">The box to be populated.</param>
        /// <param name="rockContext">The rock context.</param>
        private void SetBoxInitialEntityState( DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box, RockContext rockContext )
        {
            var entity = GetInitialEntity( rockContext );

            if ( entity == null )
            {
                box.ErrorMessage = $"The {EventItem.FriendlyTypeName} was not found.";
                return;
            }

            // The legacy Web Forms block applied no entity-level View check: it rendered the event item
            // read-only to anyone who could see the block.
            var isViewable = true;
            box.IsEditable = IsAuthorizedToEdit( entity, rockContext );

            entity.LoadAttributes( rockContext );

            if ( entity.Id != 0 )
            {
                // Existing entity was found, prepare for view mode by default.
                if ( isViewable )
                {
                    box.Entity = GetEntityBagForView( entity, rockContext );
                    box.SecurityGrantToken = GetSecurityGrantToken( entity, rockContext );
                }
                else
                {
                    box.ErrorMessage = EditModeMessage.NotAuthorizedToView( EventItem.FriendlyTypeName );
                }
            }
            else
            {
                // New entity is being created, prepare for edit mode by default.
                if ( box.IsEditable )
                {
                    box.Entity = GetEntityBagForEdit( entity, rockContext );
                    box.SecurityGrantToken = GetSecurityGrantToken( entity, rockContext );
                }
                else
                {
                    box.ErrorMessage = EditModeMessage.NotAuthorizedToEdit( EventItem.FriendlyTypeName );
                }
            }
        }

        /// <summary>
        /// Gets the entity bag that is common between both view and edit modes.
        /// </summary>
        /// <param name="entity">The entity to be represented as a bag.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>A <see cref="EventItemBag"/> that represents the entity.</returns>
        private EventItemBag GetCommonEntityBag( EventItem entity, RockContext rockContext )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = new EventItemBag
            {
                IdKey = entity.IdKey,
                ApprovedByPersonAlias = entity.ApprovedByPersonAlias.ToListItemBag(),
                ApprovedOnDateTime = entity.ApprovedOnDateTime,
                Description = entity.Description,
                DetailsUrl = entity.DetailsUrl,
                IsActive = entity.IsActive,
                IsApproved = entity.IsApproved,
                IsApprovalConfigurable = IsAuthorizedToApprove( rockContext ),
                Name = entity.Name,
                Photo = entity.Photo.ToListItemBag(),
                Summary = entity.Summary,
                Audiences = entity.EventItemAudiences.Select( ea => new ListItemBag() { Text = ea.DefinedValue.Value, Value = ea.DefinedValue.Guid.ToString() } ).ToList()
            };

            if ( entity.EventCalendarItems != null )
            {
                bag.Calendars = entity.EventCalendarItems.Select( ec => ec.EventCalendar?.Guid.ToString() ).ToList();
                bag.SelectedCalendarNames = entity.EventCalendarItems.Select( ec => ec.EventCalendar?.Name ).ToList();
            }

            return bag;
        }

        /// <summary>
        /// Preloads the personalization segment and request filter Guids for an existing item.
        /// </summary>
        /// <param name="entity">The event item.</param>
        /// <param name="bag">The bag to populate.</param>
        /// <param name="rockContext">The rock context.</param>
        private void LoadPersonalizationSelections( EventItem entity, EventItemBag bag, RockContext rockContext )
        {
            if ( entity.Id == 0 )
            {
                bag.SelectedSegmentGuids = new List<Guid>();
                bag.SelectedRequestFilterGuids = new List<Guid>();

                return;
            }

            var entityTypeId = entity.TypeId;

            bag.SelectedSegmentGuids = new PersonalizationSegmentService( rockContext )
                .GetPersonalizedEntitySegmentQuery( entityTypeId, entity.Id )
                .Select( pe => pe.PersonalizationEntityId )
                .ToList()
                .Select( id => PersonalizationSegmentCache.Get( id )?.Guid )
                .Where( guid => guid.HasValue )
                .Select( guid => guid.Value )
                .ToList();

            bag.SelectedRequestFilterGuids = new RequestFilterService( rockContext )
                .GetPersonalizedEntityRequestFilterQuery( entityTypeId, entity.Id )
                .Select( pe => pe.PersonalizationEntityId )
                .ToList()
                .Select( id => RequestFilterCache.Get( id )?.Guid )
                .Where( guid => guid.HasValue )
                .Select( guid => guid.Value )
                .ToList();
        }

        /// <summary>
        /// Gets the bag for viewing the specified entity.
        /// </summary>
        /// <param name="entity">The entity to be represented for view purposes.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>A <see cref="EventItemBag"/> that represents the entity.</returns>
        private EventItemBag GetEntityBagForView( EventItem entity, RockContext rockContext )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity, rockContext );

            if ( entity.PhotoId.HasValue )
            {
                bag.PhotoUrl = FileUrlHelper.GetImageUrl( entity.PhotoId.Value );
            }
            else
            {
                bag.PhotoUrl = string.Empty;
            }

            bag.LoadAttributesAndValuesForPublicView( entity, RequestContext.CurrentPerson, enforceSecurity: true );

            return bag;
        }

        /// <summary>
        /// Gets the bag for editing the specified entity.
        /// </summary>
        /// <param name="entity">The entity to be represented for edit purposes.</param>
        /// /// <param name="rockContext">The rock context</param>
        /// <returns>A <see cref="EventItemBag"/> that represents the entity.</returns>
        private EventItemBag GetEntityBagForEdit( EventItem entity, RockContext rockContext )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity, rockContext );

            LoadPersonalizationSelections( entity, bag, rockContext );

            bag.LoadAttributesAndValuesForPublicEdit( entity, RequestContext.CurrentPerson, enforceSecurity: true );

            var eventAttributes = GetEventAttributes( rockContext, entity.Id.ToString() );
            bag.EventOccurenceAttributes = eventAttributes.ConvertAll( e => new EventItemOccurenceAttributeBag()
            {
                Attribute = PublicAttributeHelper.GetPublicEditableAttribute( e ),
                FieldType = FieldTypeCache.Get( e.FieldTypeId )?.Name,
            } );

            bag.IsApproved = entity.Id == 0 ? entity.IsAuthorized( Authorization.ADMINISTRATE, GetCurrentPerson() ) : entity.IsApproved;
            SetCalendars( rockContext, bag );
            bag.EventCalendarItemAttributes = GetEventItemAttributes( entity, rockContext );

            if ( entity.IsApproved &&
                entity.ApprovedOnDateTime.HasValue &&
                entity.ApprovedByPersonAlias?.Person != null )
            {
                bag.ApprovalText = string.Format(
                    "Approved at {0} on {1} by {2}.",
                    entity.ApprovedOnDateTime.Value.ToShortTimeString(),
                    entity.ApprovedOnDateTime.Value.ToShortDateString(),
                    entity.ApprovedByPersonAlias.Person.FullName );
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
        private bool UpdateEntityFromBox( EventItem entity, DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box, RockContext rockContext )
        {
            if ( box.ValidProperties == null )
            {
                return false;
            }

            // Make sure a new photo is one the current person is allowed to use.
            if ( box.IsValidProperty( nameof( box.Entity.Photo ) ) )
            {
                var photoId = box.Entity.Photo.GetEntityId<BinaryFile>( rockContext );

                if ( !new BinaryFileService( rockContext ).IsUploadedBinaryFileAllowedForPerson( photoId, entity.PhotoId, RequestContext.CurrentPerson ) )
                {
                    return false;
                }
            }

            box.IfValidProperty( nameof( box.Entity.Description ),
                () => entity.Description = box.Entity.Description );

            box.IfValidProperty( nameof( box.Entity.DetailsUrl ),
                () => entity.DetailsUrl = box.Entity.DetailsUrl );

            box.IfValidProperty( nameof( box.Entity.IsActive ),
                () => entity.IsActive = box.Entity.IsActive );

            box.IfValidProperty( nameof( box.Entity.Name ),
                () => entity.Name = box.Entity.Name );

            box.IfValidProperty( nameof( box.Entity.Summary ),
                () => entity.Summary = box.Entity.Summary );

            box.IfValidProperty( nameof( box.Entity.IsApproved ),
                () => SaveApprovalDetails( box, entity ) );

            box.IfValidProperty( nameof( box.Entity.Photo ),
                () => SavePhoto( box, rockContext, entity ) );

            box.IfValidProperty( nameof( box.Entity.Audiences ),
                () => SaveAudiences( box, rockContext, entity ) );

            box.IfValidProperty( nameof( box.Entity.Calendars ),
                () => SaveEventCalendars( box, rockContext, entity ) );

            box.IfValidProperty( nameof( box.Entity.AttributeValues ),
                () =>
                {
                    entity.LoadAttributes( rockContext );

                    entity.SetPublicAttributeValues( box.Entity.AttributeValues, RequestContext.CurrentPerson, enforceSecurity: true );
                } );

            return true;
        }

        /// <summary>
        /// Gets the initial entity from page parameters or creates a new entity
        /// if page parameters requested creation.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The <see cref="EventItem"/> to be viewed or edited on the page.</returns>
        private EventItem GetInitialEntity( RockContext rockContext )
        {
            var entity = GetInitialEntity<EventItem, EventItemService>( rockContext, PageParameterKey.EventItemId );

            if ( entity?.Id == 0 )
            {
                var idParam = PageParameter( PageParameterKey.EventCalendarId );
                var calendarId = IdHasher.Instance.GetId( idParam ) ?? PageParameter( PageParameterKey.EventCalendarId ).AsIntegerOrNull();

                if ( calendarId.HasValue )
                {
                    var eventCalendarService = new EventCalendarService( rockContext );
                    var eventCalendar = eventCalendarService.Get( calendarId.Value );

                    if ( eventCalendar != null )
                    {
                        entity.EventCalendarItems.Add( new EventCalendarItem() { EventCalendarId = eventCalendar.Id, EventCalendar = eventCalendar } );
                    }
                }
            }

            return entity;
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            var calendarId = PageParameter( PageParameterKey.EventCalendarId );
            var qryParams = new Dictionary<string, string>();

            if ( !string.IsNullOrWhiteSpace( calendarId ) )
            {
                qryParams.Add( "EventCalendarId", calendarId );
            }

            return new Dictionary<string, string>
            {
                [NavigationUrlKey.ParentPage] = this.GetParentPageUrl( qryParams )
            };
        }

        /// <inheritdoc/>
        public BreadCrumbResult GetBreadCrumbs( PageReference pageReference )
        {
            var key = pageReference.GetPageParameter( PageParameterKey.EventItemId );
            var pageParameters = new Dictionary<string, string>();

            string name = null;

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                name = new EventItemService( rockContext )
                   .GetSelect( key, e => e.Name );
            }

            if ( name != null )
            {
                pageParameters.Add( PageParameterKey.EventItemId, key );
            }

            var eventCalendarIdKey = pageReference.GetPageParameter( PageParameterKey.EventCalendarId );
            if ( !string.IsNullOrWhiteSpace( eventCalendarIdKey ) )
            {
                pageParameters.Add( PageParameterKey.EventCalendarId, eventCalendarIdKey );
            }

            var breadCrumbPageRef = new PageReference( pageReference.PageId, 0, pageParameters );
            var breadCrumb = new BreadCrumbLink( name ?? "New Calendar Item", breadCrumbPageRef );

            return new BreadCrumbResult
            {
                BreadCrumbs = new List<IBreadCrumb> { breadCrumb }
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

                return GetSecurityGrantToken( entity, rockContext );
            }
        }

        /// <summary>
        /// Gets the security grant token that will be used by UI controls on
        /// this block to ensure they have the proper permissions.
        /// </summary>
        /// <param name="entity">The event item being viewed or edited.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>A string that represents the security grant token.</string>
        private string GetSecurityGrantToken( EventItem entity, RockContext rockContext )
        {
            var securityGrant = new Rock.Security.SecurityGrant();

            securityGrant.AddRulesForAttributes( entity, RequestContext.CurrentPerson );

            /*
                6/16/2026 - MSE

                The Event Calendar Item attributes are edited from this block as well, so
                their field type rules must also be added to the grant. Without them, inline
                controls such as the Defined Value editor (used when an attribute allows
                adding new values) are denied with an HTTP 401 when calling their REST endpoints.

                Reason: https://github.com/SparkDevNetwork/Rock/issues/6881
            */
            if ( entity?.EventCalendarItems != null )
            {
                foreach ( var eventCalendarItem in entity.EventCalendarItems )
                {
                    eventCalendarItem.LoadAttributes();
                    securityGrant.AddRulesForAttributes( eventCalendarItem, RequestContext.CurrentPerson );
                }
            }

            // The asset manager endpoints trust this token alone. The HTML
            // editor is only shown to people who can edit the event item, so
            // only they may browse and select existing files. Only block
            // editors may upload, rename, move or delete files and folders.
            var isEditable = entity != null && IsAuthorizedToEdit( entity, rockContext );

            if ( isEditable && IsAssetManagerViewAuthorized() )
            {
                securityGrant.AddRule( new AssetAndFileManagerSecurityGrantRule( Authorization.VIEW ) );
            }

            if ( isEditable && IsAssetManagerEditAuthorized() )
            {
                securityGrant.AddRule( new AssetAndFileManagerSecurityGrantRule( Authorization.EDIT ) );
                securityGrant.AddRule( new AssetAndFileManagerSecurityGrantRule( Authorization.DELETE ) );

                // Uploads are checked separately from the asset manager, so
                // allow uploads to the default folder the editor uses.
                securityGrant.AddRule( new FileUploadSecurityGrantRule( "~/Content" ) );
            }

            return securityGrant.ToToken();
        }

        /// <summary>
        /// Determines whether the current person may browse and select
        /// existing files with the asset manager. Requires VIEW, EDIT or
        /// ADMINISTRATE on the block.
        /// </summary>
        /// <returns><c>true</c> if the current person may browse the asset manager; otherwise <c>false</c>.</returns>
        private bool IsAssetManagerViewAuthorized()
        {
            var currentPerson = GetCurrentPerson();

            return currentPerson != null
                && ( BlockCache.IsAuthorized( Authorization.VIEW, currentPerson )
                    || IsAssetManagerEditAuthorized() );
        }

        /// <summary>
        /// Determines whether the current person may upload, rename, move
        /// and delete files and folders with the asset manager. Requires EDIT
        /// or ADMINISTRATE on the block.
        /// </summary>
        /// <returns><c>true</c> if the current person may manage files in the asset manager; otherwise <c>false</c>.</returns>
        private bool IsAssetManagerEditAuthorized()
        {
            var currentPerson = GetCurrentPerson();

            return currentPerson != null
                && ( BlockCache.IsAuthorized( Authorization.EDIT, currentPerson )
                    || BlockCache.IsAuthorized( Authorization.ADMINISTRATE, currentPerson ) );
        }

        /// <summary>
        /// Attempts to load an entity to be used for an edit action.
        /// </summary>
        /// <param name="idKey">The identifier key of the entity to load.</param>
        /// <param name="rockContext">The database context to load the entity from.</param>
        /// <param name="entity">Contains the entity that was loaded when <c>true</c> is returned.</param>
        /// <param name="error">Contains the action error result when <c>false</c> is returned.</param>
        /// <returns><c>true</c> if the entity was loaded and passed security checks.</returns>
        private bool TryGetEntityForEditAction( string idKey, RockContext rockContext, out EventItem entity, out BlockActionResult error )
        {
            var entityService = new EventItemService( rockContext );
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
                entity = new EventItem();
                entityService.Add( entity );
            }

            if ( entity == null )
            {
                error = ActionBadRequest( $"{EventItem.FriendlyTypeName} not found." );
                return false;
            }

            if ( !IsAuthorizedToEdit( entity, rockContext ) )
            {
                error = ActionBadRequest( $"Not authorized to edit {EventItem.FriendlyTypeName}." );
                return false;
            }

            return true;
        }

        /// <summary>
        /// Gets the site attributes.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="eventIdQualifierValue">The site identifier qualifier value.</param>
        /// <returns></returns>
        private static List<Model.Attribute> GetEventAttributes( RockContext rockContext, string eventIdQualifierValue )
        {
            return new AttributeService( rockContext ).GetByEntityTypeId( new EventItemOccurrence().TypeId, true ).AsQueryable()
                .Where( a =>
                    a.EntityTypeQualifierColumn == "EventItemId" &&
                    a.EntityTypeQualifierValue.Equals( eventIdQualifierValue ) )
                .OrderBy( a => a.Order )
                .ThenBy( a => a.Name )
                .ToList();
        }

        /// <summary>
        /// Gets the calendars.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns></returns>
        private void SetCalendars( RockContext rockContext, EventItemBag bag )
        {
            var idParam = PageParameter( PageParameterKey.EventCalendarId );
            var calendarId = IdHasher.Instance.GetId( idParam ) ?? idParam.AsInteger();
            bag.AvailableCalendars = new List<ListItemBag>();

            foreach ( var calendar in new EventCalendarService( rockContext )
                .Queryable().AsNoTracking()
                .OrderBy( c => c.Name ) )
            {
                if ( calendar.Id == calendarId && string.IsNullOrEmpty( bag.IdKey ) )
                {
                    bag.IsApproved = bag.IsApproved ||
                        calendar.IsAuthorized( Authorization.APPROVE, GetCurrentPerson() ) ||
                        calendar.IsAuthorized( Authorization.ADMINISTRATE, GetCurrentPerson() );
                }

                if ( BlockCache.IsAuthorized( Authorization.EDIT, GetCurrentPerson() ) || calendar.IsAuthorized( Authorization.EDIT, GetCurrentPerson() ) )
                {
                    bag.AvailableCalendars.Add( new ListItemBag() { Text = calendar.Name, Value = calendar.Guid.ToString() } );
                }
            }
        }

        /// <summary>
        /// Marks the old image as temporary.
        /// </summary>
        /// <param name="oldBinaryFileId">The binary file identifier.</param>
        /// <param name="rockContext">The rock context.</param>
        private void MarkOldImageAsTemporary( int? oldBinaryFileId, int? newBinaryFileId, RockContext rockContext )
        {
            var binaryFileService = new BinaryFileService( rockContext );

            if ( oldBinaryFileId != newBinaryFileId )
            {
                var oldImageTemplatePreview = binaryFileService.Get( oldBinaryFileId ?? 0 );
                if ( oldImageTemplatePreview != null )
                {
                    // the old image won't be needed anymore, so make it IsTemporary and have it get cleaned up later
                    oldImageTemplatePreview.IsTemporary = true;
                }
            }
        }

        /// <summary>
        /// Ensures the current image is not marked as temporary.
        /// </summary>
        /// <param name="binaryFileId">The binary file identifier.</param>
        /// <param name="rockContext">The rock context.</param>
        private static void EnsureCurrentImageIsNotMarkedAsTemporary( int? binaryFileId, RockContext rockContext )
        {
            var binaryFileService = new BinaryFileService( rockContext );

            if ( binaryFileId.HasValue )
            {
                var imageTemplatePreview = binaryFileService.Get( binaryFileId.Value );
                if ( imageTemplatePreview != null && imageTemplatePreview.IsTemporary )
                {
                    imageTemplatePreview.IsTemporary = false;
                }
            }
        }

        /// <summary>
        /// Save attributes associated with this Event Item.
        /// </summary>
        /// <param name="entityTypeId"></param>
        /// <param name="qualifierColumn"></param>
        /// <param name="qualifierValue"></param>
        /// <param name="eventAttributes"></param>
        /// <param name="rockContext"></param>
        private void SaveAttributes( int entityTypeId, string qualifierColumn, string qualifierValue, List<PublicEditableAttributeBag> eventAttributes, RockContext rockContext )
        {
            // Get the existing attributes for this entity type and qualifier value
            var attributeService = new AttributeService( rockContext );
            var attributes = attributeService.GetByEntityTypeQualifier( entityTypeId, qualifierColumn, qualifierValue, true );

            // Delete any of those attributes that were removed in the UI
            var selectedAttributeGuids = eventAttributes.Select( a => a.Guid );
            foreach ( var attr in attributes.Where( a => !selectedAttributeGuids.Contains( a.Guid ) ) )
            {
                attributeService.Delete( attr );
                rockContext.SaveChanges();
            }

            // The attributes are coming from the frontend already sorted in the correct order.
            int attributeOrder = 0;
            foreach ( var attributeState in eventAttributes )
            {
                var attr = Helper.SaveAttributeEdits( attributeState, entityTypeId, qualifierColumn, qualifierValue, rockContext );
                if ( attr != null )
                {
                    attr.Order = attributeOrder++;
                }
            }

            rockContext.SaveChanges();
        }

        /// <summary>
        /// Gets the event item attributes.
        /// </summary>
        /// <param name="entity">The entity.</param>
        /// <param name="rockContext">The rock context.</param>
        private List<EventCalendarItemAttributeBag> GetEventItemAttributes( EventItem entity, RockContext rockContext )
        {
            var attributeBags = new List<EventCalendarItemAttributeBag>();
            var eventCalendarService = new EventCalendarService( rockContext );

            foreach ( var eventCalendarItem in entity.EventCalendarItems )
            {
                eventCalendarItem.LoadAttributes();

                if ( eventCalendarItem.Attributes.Count > 0 )
                {
                    var attributeBag = new EventCalendarItemAttributeBag
                    {
                        EventCalendarGuid = eventCalendarItem.EventCalendar?.Guid ?? eventCalendarService.Get( eventCalendarItem.EventCalendarId ).Guid,
                        EventCalendarName = eventCalendarItem.EventCalendar?.Name ?? eventCalendarService.Get( eventCalendarItem.EventCalendarId ).Name,
                        Attributes = eventCalendarItem.GetPublicAttributesForEdit( GetCurrentPerson(), enforceSecurity: true ),
                        AttributeValues = eventCalendarItem.GetPublicAttributeValuesForEdit( GetCurrentPerson(), enforceSecurity: true )
                    };

                    attributeBags.Add( attributeBag );
                }
            }

            return attributeBags;
        }

        /// <summary>
        /// Saves the event calendars.
        /// </summary>
        /// <param name="box">The box.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="entity">The entity.</param>
        private void SaveEventCalendars( DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box, RockContext rockContext, EventItem entity )
        {
            var eventCalendarService = new EventCalendarService( rockContext );
            var eventCalendarItemService = new EventCalendarItemService( rockContext );
            // Remove existing Calendar Items that are not selected
            var removeCalendars = entity.EventCalendarItems
                .Where( ec => !box.Entity.Calendars.Exists( a => a == ec.EventCalendar.Guid.ToString() ) ).ToList();

            foreach ( var eventCalendarItem in removeCalendars )
            {
                // Make sure user is authorized to remove calendar (they may not have seen every calendar due to security)
                if ( BlockCache.IsAuthorized( Authorization.EDIT, GetCurrentPerson() ) || eventCalendarItem.EventCalendar.IsAuthorized( Authorization.EDIT, GetCurrentPerson() ) )
                {
                    entity.EventCalendarItems.Remove( eventCalendarItem );
                    eventCalendarItemService.Delete( eventCalendarItem );
                }
            }

            // Add selected Calendars that are not existing
            var addCalendarsGuids = box.Entity.Calendars
                .Where( cGuid => !entity.EventCalendarItems.Any( ec => ec.EventCalendar.Guid.ToString() == cGuid ) )
                .Select( cGuid => cGuid.AsGuid() )
                .ToList();

            foreach ( var eventCalendar in eventCalendarService.GetByGuids( addCalendarsGuids ) )
            {
                // Make sure user is authorized to add the calendar, the same check used to build the list of available calendars.
                if ( !BlockCache.IsAuthorized( Authorization.EDIT, GetCurrentPerson() ) && !eventCalendar.IsAuthorized( Authorization.EDIT, GetCurrentPerson() ) )
                {
                    continue;
                }

                entity.EventCalendarItems.Add( new EventCalendarItem
                {
                    EventCalendarId = eventCalendar.Id,
                } );
            }
        }

        /// <summary>
        /// Saves the approval details such as the PersonAlias of the approver and the date it was approved.
        /// </summary>
        /// <param name="box">The box.</param>
        /// <param name="entity">The entity.</param>
        private void SaveApprovalDetails( DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box, EventItem entity )
        {
            // Only a user authorized to approve ( block-level Administrate, or Approve/Administrate on
            // the context calendar ) may change the approval state. This mirrors the legacy "_canApprove"
            // gating and prevents Edit-only users from approving or unapproving an event item.
            if ( !IsAuthorizedToApprove( RockContext ) )
            {
                return;
            }

            if ( !entity.IsApproved && box.Entity.IsApproved )
            {
                entity.ApprovedByPersonAliasId = GetCurrentPerson().PrimaryAliasId;
                entity.ApprovedOnDateTime = RockDateTime.Now;
            }

            entity.IsApproved = box.Entity.IsApproved;
            if ( !entity.IsApproved )
            {
                entity.ApprovedByPersonAliasId = null;
                entity.ApprovedByPersonAlias = null;
                entity.ApprovedOnDateTime = null;
            }
        }

        /// <summary>
        /// Saves the event item photo.
        /// </summary>
        /// <param name="box">The box.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="entity">The entity.</param>
        private void SavePhoto( DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box, RockContext rockContext, EventItem entity )
        {
            var binaryFileId = box.Entity.Photo?.GetEntityId<BinaryFile>( rockContext );
            if ( entity.PhotoId != binaryFileId )
            {
                MarkOldImageAsTemporary( entity.PhotoId, binaryFileId, rockContext );
                entity.PhotoId = binaryFileId;
                // Ensure that the Image is not set as IsTemporary=True
                EnsureCurrentImageIsNotMarkedAsTemporary( entity.PhotoId, rockContext );
            }
        }

        /// <summary>
        /// Saves the audience details.
        /// </summary>
        /// <param name="box">The box.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="entity">The entity.</param>
        private static void SaveAudiences( DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box, RockContext rockContext, EventItem entity )
        {
            var eventItemAudienceService = new EventItemAudienceService( rockContext );
            // Remove existing EventItemAudiences that are not selected
            var removeEventItemAudience = entity.EventItemAudiences
                .Where( ea => !box.Entity.Audiences.Exists( a => a.Value == ea.DefinedValue.Guid.ToString() ) ).ToList();

            foreach ( var eventItemAudience in removeEventItemAudience )
            {
                entity.EventItemAudiences.Remove( eventItemAudience );
                eventItemAudienceService.Delete( eventItemAudience );
            }

            // Add selected EventItemAudiences that are not existing
            var addEventItemAudiencesDefinedValueGuids = box.Entity.Audiences
                .Where( lb => !entity.EventItemAudiences.Any( eia => eia.DefinedValue.Guid.ToString() == lb.Value ) )
                .Select( statGuid => statGuid.Value.AsGuid() )
                .ToList();

            foreach ( var definedValueGuid in addEventItemAudiencesDefinedValueGuids )
            {
                var eventItemAudience = new EventItemAudience
                {
                    DefinedValueId = DefinedValueCache.Get( definedValueGuid ).Id,
                };
                entity.EventItemAudiences.Add( eventItemAudience );
            }
        }

        /// <summary>
        /// Reconciles the event item's personalization segment and request filter associations
        /// from the selected Guids in the box. Associations are stored in the generic
        /// PersonalizedEntity table, so this must run after the entity has a valid Id.
        /// </summary>
        /// <param name="entity">The event item.</param>
        /// <param name="box">The box containing the selected personalization Guids.</param>
        /// <param name="rockContext">The rock context.</param>
        private void ApplyPersonalization( EventItem entity, DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box, RockContext rockContext )
        {
            var entityTypeId = entity.TypeId;

            box.IfValidProperty( nameof( box.Entity.SelectedSegmentGuids ), () =>
            {
                var segmentIds = ( box.Entity.SelectedSegmentGuids ?? new List<Guid>() )
                    .Select( guid => PersonalizationSegmentCache.Get( guid ) )
                    .Where( s => s != null && s.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
                    .Select( s => s.Id )
                    .ToList();

                /*
                    10/30/2026 - MSE

                    The segment picker only lists the segments the current person can view, so a
                    person who cannot view a segment cannot see or remove it. Keep the segments that
                    are already attached and not viewable by the person, and only accept posted
                    segments the person can view. Otherwise saving would silently remove an attached
                    segment the person cannot see, or let a posted Guid attach one they cannot view.

                    Reason: Preserve segments the person cannot view and block attaching them.
                */
                var unviewableExistingSegmentIds = new PersonalizationSegmentService( rockContext )
                    .GetPersonalizedEntitySegmentQuery( entityTypeId, entity.Id )
                    .Select( a => a.PersonalizationEntityId )
                    .ToList()
                    .Where( id => !( PersonalizationSegmentCache.Get( id )?.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) ?? true ) );

                segmentIds = segmentIds.Union( unviewableExistingSegmentIds ).ToList();

                new PersonalizationSegmentService( rockContext ).UpdatePersonalizedEntityForSegments( entityTypeId, entity.Id, segmentIds );
            } );

            box.IfValidProperty( nameof( box.Entity.SelectedRequestFilterGuids ), () =>
            {
                var requestFilterIds = ( box.Entity.SelectedRequestFilterGuids ?? new List<Guid>() )
                    .Select( guid => RequestFilterCache.Get( guid )?.Id )
                    .Where( id => id.HasValue )
                    .Select( id => id.Value )
                    .ToList();

                new RequestFilterService( rockContext ).UpdatePersonalizedEntityForRequestFilters( entityTypeId, entity.Id, requestFilterIds );
            } );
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

                var box = new DetailBlockBox<EventItemBag, EventItemDetailOptionsBag>
                {
                    Entity = GetEntityBagForEdit( entity, rockContext )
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
        public BlockActionResult Save( DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box )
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

                // Ensure everything is valid before saving.
                if ( !ValidateEventItem( entity, rockContext, out var validationMessage ) )
                {
                    return ActionBadRequest( validationMessage );
                }

                // Make sure the occurrence attributes are either new or already
                // belong to this event item.
                if ( !PublicAttributeHelper.AreAttributeEditsAllowed( box.Entity.EventOccurenceAttributes?.ConvertAll( e => e.Attribute ), new EventItemOccurrence().TypeId, "EventItemId", entity.Id == 0 ? null : entity.Id.ToString(), rockContext ) )
                {
                    return ActionBadRequest( "Invalid attribute." );
                }

                rockContext.WrapTransaction( () =>
                {
                    rockContext.SaveChanges();

                    /*
                        8/6/26 - NA

                        This block previously called entity.SaveAttributeValues( rockContext )
                        here, but that call was removed as part of the fix for issue #6962.
                        The original WebForms EventItemDetail block did not call it either;
                        it was added by mistake when the block was rewritten in Obsidian.

                        EventItem implements IHasInheritedAttributes and its Attributes
                        collection includes EventCalendarItem-scoped attributes, so
                        Helper.SaveAttributeValues wrote those inherited values back with
                        EntityId = EventItem.Id instead of the EventCalendarItem.Id, which
                        corrupted attribute values on unrelated events and caused the Index
                        Content Collections job to fail with a duplicate key error. Calendar-
                        item attribute values are persisted correctly by the per-
                        EventCalendarItem loop below and must not be persisted here.

                        Reason: https://github.com/SparkDevNetwork/Rock/issues/6962
                    */
                    foreach ( EventCalendarItem eventCalendarItem in entity.EventCalendarItems )
                    {
                        var eventCalendarAttribute = box.Entity.EventCalendarItemAttributes.Find( a => a.EventCalendarGuid == eventCalendarItem.EventCalendar?.Guid );

                        if ( eventCalendarAttribute != null )
                        {
                            eventCalendarItem.LoadAttributes();
                            eventCalendarItem.SetPublicAttributeValues( eventCalendarAttribute.AttributeValues, RequestContext.CurrentPerson );
                            eventCalendarItem.SaveAttributeValues();
                        }
                    }

                    var eventAttributes = box.Entity.EventOccurenceAttributes.ConvertAll( e => e.Attribute );
                    SaveAttributes( new EventItemOccurrence().TypeId, "EventItemId", entity.Id.ToString(), eventAttributes, rockContext );
                } );

                // Personalization writes are managed by their own SaveChanges/BulkDelete, so
                // they run after the transaction once the entity has a valid Id.
                ApplyPersonalization( entity, box, rockContext );

                // Update the content collection index.
                new ProcessContentCollectionDocument.Message
                {
                    EntityTypeId = entity.TypeId,
                    EntityId = entity.Id
                }.Send();

                return ActionOk( this.GetCurrentPageUrl( new Dictionary<string, string>
                {
                    [PageParameterKey.EventItemId] = entity.IdKey,
                    [PageParameterKey.EventCalendarId] = PageParameter( PageParameterKey.EventCalendarId )
                } ) );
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
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityService = new EventItemService( rockContext );

                if ( !TryGetEntityForEditAction( key, rockContext, out var entity, out var actionError ) )
                {
                    return actionError;
                }

                if ( !entityService.CanDelete( entity, out var errorMessage ) )
                {
                    return ActionBadRequest( errorMessage );
                }

                entityService.Delete( entity );
                rockContext.SaveChanges();

                return ActionOk( this.GetParentPageUrl( new Dictionary<string, string>
                {
                    [PageParameterKey.EventCalendarId] = PageParameter( PageParameterKey.EventCalendarId )
                } ) );
            }
        }

        /// <summary>
        /// Refreshes the list of attributes that can be displayed for editing
        /// purposes based on any modified values on the entity.
        /// </summary>
        /// <param name="box">The box that contains all the information about the entity being edited.</param>
        /// <returns>A box that contains the entity and attribute information.</returns>
        [BlockAction]
        public BlockActionResult RefreshAttributes( DetailBlockBox<EventItemBag, EventItemDetailOptionsBag> box )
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

                var refreshedBox = new DetailBlockBox<EventItemBag, EventItemDetailOptionsBag>
                {
                    Entity = GetEntityBagForEdit( entity, rockContext )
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

        /// <summary>
        /// Gets the attribute to be edited or created.
        /// </summary>
        /// <param name="attributeGuid">The attribute identifier.</param>
        /// <returns></returns>
        [BlockAction]
        public BlockActionResult GetAttribute( Guid? attributeGuid )
        {
            PublicEditableAttributeBag editableAttribute;
            var rockContext = RockApp.Current.CreateRockContext();

            var entity = GetInitialEntity( rockContext );

            /*
                11/25/2026 - MSE

                This action returns the event's attribute definitions for the
                edit panel, so it needs the same EDIT check the edit panel uses.

                Reason: View-only people must not read the attribute editor.
            */
            if ( entity == null || !IsAuthorizedToEdit( entity, rockContext ) )
            {
                return ActionForbidden( $"Not authorized to edit {EventItem.FriendlyTypeName}." );
            }

            var eventIdQualifierValue = entity.Id.ToString();
            var attributes = GetEventAttributes( rockContext, eventIdQualifierValue );

            if ( !attributeGuid.HasValue )
            {
                editableAttribute = new PublicEditableAttributeBag
                {
                    FieldTypeGuid = FieldTypeCache.Get( Rock.SystemGuid.FieldType.TEXT ).Guid
                };
            }
            else
            {
                var attribute = attributes.Find( a => a.Guid == attributeGuid );
                editableAttribute = PublicAttributeHelper.GetPublicEditableAttribute( attribute );
            }

            var reservedKeyNames = new List<string>();
            attributes.Where( a => !a.Guid.Equals( attributeGuid ) ).Select( a => a.Key ).ToList().ForEach( a => reservedKeyNames.Add( a ) );

            return ActionOk( new { editableAttribute, reservedKeyNames } );
        }

        #endregion
    }
}
