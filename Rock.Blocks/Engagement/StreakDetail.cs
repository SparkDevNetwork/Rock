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
using System.Text;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Engagement.StreakDetail;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Blocks.Engagement
{
    /// <summary>
    /// Displays the details of a particular streak.
    /// </summary>
    /// <seealso cref="Rock.Blocks.RockDetailBlockType" />

    [DisplayName( "Streak Detail" )]
    [Category( "Engagement" )]
    [Description( "Displays the details of a particular streak." )]
    [IconCssClass( "ti ti-question-mark" )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    #endregion

    [Rock.Cms.DefaultBlockRole( Rock.Enums.Cms.BlockRole.Primary )]
    [Rock.SystemGuid.EntityTypeGuid( "867abce8-47a9-46fa-8a35-47ebbc60c4fe" )]
    [Rock.SystemGuid.BlockTypeGuid( "EA9857FF-6703-4E4E-A6FF-65C23EBD2216" )]
    // was [Rock.SystemGuid.BlockTypeGuid( "1c98107f-dfbf-44bd-a860-0c9df2e6c495" )]
    public class StreakDetail : RockDetailBlockType, IBreadCrumbBlock
    {
        private readonly int ChartBitsToShow = 350;
        #region Keys

        private static class PageParameterKey
        {
            public const string StreakId = "StreakId";
            public const string StreakTypeId = "StreakTypeId";
            public const string PersonId = "PersonId";
        }

        private static class NavigationUrlKey
        {
            public const string ParentPage = "ParentPage";
            public const string CancelLink = "CancelLink";
        }

        #endregion Keys

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var box = new DetailBlockBox<StreakBag, StreakDetailOptionsBag>();

                SetBoxInitialEntityState( box, rockContext );
                if ( box.Entity == null )
                {
                    return box;
                }

                box.NavigationUrls = GetBoxNavigationUrls( StreakTypeCache.Get( box.Entity.StreakType.Value.AsGuid() )?.IdKey ?? string.Empty );
                box.Options = GetBoxOptions( box.IsEditable, box.Entity, rockContext );
                box.QualifiedAttributeProperties = AttributeCache.GetAttributeQualifiedColumns<Streak>();

                return box;
            }
        }

        /// <summary>
        /// Gets the box options required for the component to render the view
        /// or edit the entity.
        /// </summary>
        /// <param name="isEditable"><c>true</c> if the entity is editable; otherwise <c>false</c>.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The options that provide additional details to the block.</returns>
        private StreakDetailOptionsBag GetBoxOptions( bool isEditable, StreakBag entity, RockContext rockContext )
        {
            var options = new StreakDetailOptionsBag
            {
                CurrentStreak = GetStreakStateString( entity.CurrentStreakCount, entity.CurrentStreakStartDate ),
                LongestStreak = GetStreakStateString( entity.LongestStreakCount, entity.LongestStreakStartDate, entity.LongestStreakEndDate ),
                ChartHTML = StreakChartHTML( rockContext, entity ),
                PersonHtml = GetPersonHtml( rockContext, entity )
            };

            return options;
        }

        /// <summary>
        /// Validates the Streak for any final information that might not be
        /// valid after storing all the data from the client.
        /// </summary>
        /// <param name="streak">The Streak to be validated.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="errorMessage">On <c>false</c> return, contains the error message.</param>
        /// <returns><c>true</c> if the Streak is valid, <c>false</c> otherwise.</returns>
        private bool ValidateStreak( Streak streak, RockContext rockContext, out string errorMessage )
        {
            errorMessage = "";
            if ( streak != null && streak.IsValid )
            {
                return true;
            }
            var validationResult = streak?.ValidationResults.FirstOrDefault();
            var message = validationResult == null ? "The values entered are not valid." : validationResult.ErrorMessage;
            errorMessage = message;
            return false;
        }

        /// <summary>
        /// Sets the initial entity state of the box. Populates the Entity or
        /// ErrorMessage properties depending on the entity and permissions.
        /// </summary>
        /// <param name="box">The box to be populated.</param>
        /// <param name="rockContext">The rock context.</param>
        private void SetBoxInitialEntityState( DetailBlockBox<StreakBag, StreakDetailOptionsBag> box, RockContext rockContext )
        {
            var entity = GetInitialEntity( rockContext );

            if ( entity == null )
            {
                box.ErrorMessage = $"The {Streak.FriendlyTypeName} was not found.";
                return;
            }

            if ( entity.Id == 0 )
            {
                var presetPersonId = GetInitialEntity<Rock.Model.Person, PersonService>( rockContext, PageParameterKey.PersonId )?.Id ?? 0;
                if ( presetPersonId > 0 )
                {
                    var streakTypeId = entity.StreakType?.Id ?? entity.StreakTypeId;
                    if ( streakTypeId == 0 )
                    {
                        streakTypeId = GetInitialEntity<Rock.Model.StreakType, StreakTypeService>( rockContext, PageParameterKey.StreakTypeId )?.Id ?? 0;
                    }
                    var streakService = new StreakService( rockContext );
                    var enrollments = streakService.GetByStreakTypeAndPerson( streakTypeId, presetPersonId );
                    if ( enrollments.Any() )
                    {
                        entity = enrollments.First();
                    }
                }
            }

            var isViewable = entity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson );
            box.IsEditable = entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson );

            entity.LoadAttributes( rockContext );

            if ( entity.Id != 0 )
            {
                // Existing entity was found, prepare for view mode by default.
                if ( isViewable )
                {
                    box.Entity = GetEntityBagForView( entity );
                    box.SecurityGrantToken = GetSecurityGrantToken( entity );
                }
                else
                {
                    box.ErrorMessage = EditModeMessage.NotAuthorizedToView( Streak.FriendlyTypeName );
                }
            }
            else
            {
                // New entity is being created, prepare for edit mode by default.
                if ( box.IsEditable )
                {
                    box.Entity = GetEntityBagForEdit( entity, rockContext );
                    box.SecurityGrantToken = GetSecurityGrantToken( entity );
                    box.Entity.IsAddMode = true;
                }
                else
                {
                    box.ErrorMessage = EditModeMessage.NotAuthorizedToEdit( Streak.FriendlyTypeName );
                }
            }
        }

        /// <summary>
        /// Gets the entity bag that is common between both view and edit modes.
        /// </summary>
        /// <param name="entity">The entity to be represented as a bag.</param>
        /// <returns>A <see cref="StreakBag"/> that represents the entity.</returns>
        private StreakBag GetCommonEntityBag( Streak entity )
        {
            if ( entity == null )
            {
                return null;
            }
            var streakTypeId = entity.StreakTypeId;
            if ( streakTypeId == 0 )
            {
                streakTypeId = GetInitialEntity<Rock.Model.StreakType, StreakTypeService>( RockApp.Current.CreateRockContext(), PageParameterKey.StreakTypeId )?.Id ?? 0;
            }
            ListItemBag streakType = entity.StreakType?.ToListItemBag() ?? StreakTypeCache.Get( streakTypeId ).ToListItemBag() ?? new ListItemBag();
            return new StreakBag
            {
                IdKey = entity.IdKey,
                EnrollmentDate = entity.EnrollmentDate,
                Location = entity.Location.ToListItemBag(),
                PersonAlias = entity.PersonAlias.ToListItemBag(),
                CurrentStreakCount = entity.CurrentStreakCount,
                CurrentStreakStartDate = entity.CurrentStreakStartDate,
                IsActive = entity.IsActive,
                LongestStreakCount = entity.LongestStreakCount,
                LongestStreakEndDate = entity.LongestStreakEndDate,
                LongestStreakStartDate = entity.LongestStreakStartDate,
                StreakType = streakType
            };
        }

        /// <summary>
        /// Gets the bag for viewing the specified entity.
        /// </summary>
        /// <param name="entity">The entity to be represented for view purposes.</param>
        /// <returns>A <see cref="StreakBag"/> that represents the entity.</returns>
        private StreakBag GetEntityBagForView( Streak entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            /*
                11/25/2026 - MSE

                Attribute values shown in the view bag must respect each attribute's
                own view security, so the person only receives values they may view.

                Reason: Attribute-level security on the streak detail view.
            */
            bag.LoadAttributesAndValuesForPublicView( entity, RequestContext.CurrentPerson, enforceSecurity: true );

            return bag;
        }

        /// <summary>
        /// Gets the bag for editing the specified entity.
        /// </summary>
        /// <param name="entity">The entity to be represented for edit purposes.</param>
        /// <returns>A <see cref="StreakBag"/> that represents the entity.</returns>
        private StreakBag GetEntityBagForEdit( Streak entity, RockContext rockContext )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            var presetPersonId = GetInitialEntity<Rock.Model.Person, PersonService>( rockContext, PageParameterKey.PersonId )?.Id ?? 0;
            if ( presetPersonId > 0 )
            {
                bag.PersonAlias = new PersonAliasService( rockContext ).GetPrimaryAlias( presetPersonId ).ToListItemBag();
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
        private bool UpdateEntityFromBox( Streak entity, DetailBlockBox<StreakBag, StreakDetailOptionsBag> box, RockContext rockContext )
        {
            if ( box.ValidProperties == null )
            {
                return false;
            }

            box.IfValidProperty( nameof( box.Entity.EnrollmentDate ),
                () => entity.EnrollmentDate = box.Entity.EnrollmentDate );

            box.IfValidProperty( nameof( box.Entity.Location ),
                () => entity.LocationId = GetAllowedLocationId( box.Entity.Location.GetEntityId<Location>( rockContext ), entity.LocationId, rockContext ) );

            /*
                12/03/2026 - MSE

                The person is shown read-only when editing an enrollment and is
                only chosen when enrolling (see Save). Do not read it from the
                box here, or a posted value could move the enrollment to
                another person.

                Reason: Saves must not trust posted references.
            */

            return true;
        }

        /*
            12/03/2026 - MSE

            The location picker only offers active, named locations that the
            person can view. The save repeats that check so a posted value
            cannot store a location the picker would not offer. A value that
            is not changed is kept, so re-saving a streak never loses its
            stored location.

            Reason: Saves must not trust posted references.
        */

        /// <summary>
        /// Gets the location identifier to store for a posted location.
        /// </summary>
        /// <param name="postedLocationId">The location identifier sent by the client.</param>
        /// <param name="currentLocationId">The location identifier currently stored.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The posted identifier if it is empty, unchanged or one the picker would offer; otherwise the current identifier.</returns>
        private int? GetAllowedLocationId( int? postedLocationId, int? currentLocationId, RockContext rockContext )
        {
            if ( !postedLocationId.HasValue || postedLocationId == currentLocationId )
            {
                return postedLocationId;
            }

            var location = new LocationService( rockContext ).Get( postedLocationId.Value );
            var isOffered = location != null
                && location.IsActive
                && location.Name.IsNotNullOrWhiteSpace()
                && location.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson );

            return isOffered ? postedLocationId : currentLocationId;
        }

        /// <summary>
        /// Gets the initial entity from page parameters or creates a new entity
        /// if page parameters requested creation.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The <see cref="Streak"/> to be viewed or edited on the page.</returns>
        private Streak GetInitialEntity( RockContext rockContext )
        {
            return GetInitialEntity<Streak, StreakService>( rockContext, PageParameterKey.StreakId );
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls( string streakTypeId )
        {
            return new Dictionary<string, string>
            {
                [NavigationUrlKey.ParentPage] = this.GetParentPageUrl(),
                [NavigationUrlKey.CancelLink] = this.GetParentPageUrl( new Dictionary<string, string>
                {
                    { PageParameterKey.StreakTypeId, streakTypeId }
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
        /// <returns>A string that represents the security grant token.</string>
        private string GetSecurityGrantToken( Streak entity )
        {
            var securityGrant = new Rock.Security.SecurityGrant();

            securityGrant.AddRulesForAttributes( entity, RequestContext.CurrentPerson );

            return securityGrant.ToToken();
        }

        /// <summary>
        /// Attempts to load an entity to be used for an edit action.
        /// </summary>
        /// <param name="idKey">The identifier key of the entity to load.</param>
        /// <param name="rockContext">The database context to load the entity from.</param>
        /// <param name="entity">Contains the entity that was loaded when <c>true</c> is returned.</param>
        /// <param name="error">Contains the action error result when <c>false</c> is returned.</param>
        /// <returns><c>true</c> if the entity was loaded and passed security checks.</returns>
        private bool TryGetEntityForEditAction( string idKey, RockContext rockContext, out Streak entity, out BlockActionResult error )
        {
            var entityService = new StreakService( rockContext );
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
                entity = new Streak();
            }

            if ( entity == null )
            {
                error = ActionBadRequest( $"{Streak.FriendlyTypeName} not found." );
                return false;
            }

            if ( !entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                error = ActionBadRequest( $"Not authorized to edit {Streak.FriendlyTypeName}." );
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
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( !TryGetEntityForEditAction( key, rockContext, out var entity, out var actionError ) )
                {
                    return actionError;
                }

                entity.LoadAttributes( rockContext );

                var box = new DetailBlockBox<StreakBag, StreakDetailOptionsBag>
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
        public BlockActionResult Save( DetailBlockBox<StreakBag, StreakDetailOptionsBag> box )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityService = new StreakService( rockContext );

                if ( !TryGetEntityForEditAction( box.Entity.IdKey, rockContext, out var entity, out var actionError ) )
                {
                    return actionError;
                }

                var isNew = entity.Id == 0;
                string errorMessage = "";

                if ( isNew )
                {
                    var personId = new PersonAliasService( rockContext ).GetPersonId( box.Entity.PersonAlias.Value.AsGuid() ).ToIntSafe();
                    var streakTypeCache = StreakTypeCache.Get( box.Entity.StreakType.Value.AsGuid() );
                    var streakTypeService = new StreakTypeService( rockContext );
                    var locationId = GetAllowedLocationId( box.Entity.Location.GetEntityId<Location>( rockContext ), null, rockContext );
                    entity = streakTypeService.Enroll( streakTypeCache, personId, out errorMessage, box.Entity.EnrollmentDate, locationId );
                    if ( !string.IsNullOrEmpty( errorMessage ) )
                    {
                        return ActionBadRequest( errorMessage );
                    }
                }
                else
                {
                    // Update the entity instance from the information in the bag.
                    if ( !UpdateEntityFromBox( entity, box, rockContext ) )
                    {
                        return ActionBadRequest( "Invalid data." );
                    }
                }

                // Ensure everything is valid before saving.
                string validationMessage = "";
                if ( !ValidateStreak( entity, rockContext, out validationMessage ) )
                {
                    return ActionBadRequest( validationMessage );
                }

                rockContext.SaveChanges();

                // Copied over the authorization logic from webforms block.
                if ( !entity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
                {
                    entity.AllowPerson( Authorization.VIEW, RequestContext.CurrentPerson, rockContext );
                }

                if ( !entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
                {
                    entity.AllowPerson( Authorization.EDIT, RequestContext.CurrentPerson, rockContext );
                }

                if ( !entity.IsAuthorized( Authorization.ADMINISTRATE, RequestContext.CurrentPerson ) )
                {
                    entity.AllowPerson( Authorization.ADMINISTRATE, RequestContext.CurrentPerson, rockContext );
                }

                if ( isNew )
                {
                    return ActionContent( System.Net.HttpStatusCode.Created, this.GetCurrentPageUrl( new Dictionary<string, string>
                    {
                        [PageParameterKey.StreakId] = entity.IdKey
                    } ) );
                }

                // Ensure navigation properties will work now.
                entity = entityService.Get( entity.Id );
                entity.LoadAttributes( rockContext );

                return ActionOk( GetEntityBagForView( entity ) );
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
                var entityService = new StreakService( rockContext );

                if ( !TryGetEntityForEditAction( key, rockContext, out var entity, out var actionError ) )
                {
                    return actionError;
                }

                if ( !entityService.CanDelete( entity, RequestContext.CurrentPerson, out var errorMessage ) )
                {
                    return ActionBadRequest( errorMessage );
                }

                var streakTypeId = entity.StreakType.IdKey;

                entityService.Delete( entity );
                rockContext.SaveChanges();

                return ActionOk( this.GetParentPageUrl( new Dictionary<string, string> {
                    { PageParameterKey.StreakTypeId, streakTypeId }
                } ) );
            }
        }

        /// <summary>
        /// Gets the streak state string.
        /// </summary>
        /// <param name="streakCount">The streak count.</param>
        /// <param name="start">The start.</param>
        /// <param name="end">The end.</param>
        /// <returns></returns>
        private string GetStreakStateString( int streakCount, DateTime? start, DateTime? end = null )
        {
            var dateString = GetStreakDateRangeString( start, end );

            if ( dateString.IsNullOrWhiteSpace() )
            {
                return streakCount.ToString();
            }

            return string.Format( "{0} <small>{1}</small>", streakCount, dateString );
        }

        /// <summary>
        /// Gets the streak date range string.
        /// </summary>
        /// <param name="start">The start.</param>
        /// <param name="end">The end.</param>
        /// <returns></returns>
        private string GetStreakDateRangeString( DateTime? start, DateTime? end = null )
        {
            if ( !start.HasValue && !end.HasValue )
            {
                return string.Empty;
            }

            if ( !start.HasValue )
            {
                return string.Format( "Ended on {0}", end.ToShortDateString() );
            }

            if ( !end.HasValue )
            {
                return string.Format( "Started on {0}", start.ToShortDateString() );
            }

            return string.Format( "Ranging from {0} - {1}", start.ToShortDateString(), end.ToShortDateString() );
        }

        /// <summary>
        /// Gets the person HTML.
        /// </summary>
        /// <returns></returns>
        private string GetPersonHtml( RockContext rockContext, StreakBag entity )
        {
            var personImageStringBuilder = new StringBuilder();
            if ( entity.PersonAlias == null )
            {
                return "";
            }
            var person = new PersonAliasService( rockContext ).GetPerson( entity.PersonAlias.Value.AsGuid() );
            const string photoFormat = "<div class=\"photo-icon photo-round photo-round-sm pull-left margin-r-sm js-person-popover\" personid=\"{0}\" data-original=\"{1}&w=50\" style=\"background-image: url({1}); background-size: cover; background-repeat: no-repeat;\"></div>";
            const string nameLinkFormat = @"
    {0}
    <p><small><a href='/Person/{1}'>View Profile</a></small></p>
";
            if ( person == null )
            {
                return "";
            }

            /*
                10/19/2026 - MSE

                This HTML is shown with v-html. A person can set their own name (and the photo
                URL carries their initials), so both are encoded before they go into the markup.

                Reason: Prevent stored XSS through a person's name in Streak Detail.
            */
            personImageStringBuilder.AppendFormat( photoFormat, person.Id, person.PhotoUrl.EncodeHtml() );
            personImageStringBuilder.AppendFormat( nameLinkFormat, person.FullName.EncodeHtml(), person.Id );

            if ( person.TopSignalColor.IsNotNullOrWhiteSpace() )
            {
                personImageStringBuilder.Append( person.GetSignalMarkup() );
            }

            return personImageStringBuilder.ToString();
        }

        /// <summary>
        /// The Streak Chart in HTML
        /// </summary>
        private string StreakChartHTML( RockContext rockContext, StreakBag entity )
        {
            var occurrenceEngagement = GetOccurrenceEngagement( rockContext, entity );

            if ( occurrenceEngagement == null )
            {
                return "";
            }

            var stringBuilder = new StringBuilder();
            var bitItemFormat = @"<li class=""binary-state-graph-bit {2} {3}"" title=""{0}""><span style=""height: {1}%""></span></li>";

            for ( var i = 0; i < occurrenceEngagement.Length; i++ )
            {
                var occurrence = occurrenceEngagement[i];
                var hasEngagement = occurrence != null && occurrence.HasEngagement;
                var hasExclusion = occurrence != null && occurrence.HasExclusion;
                var title = occurrence != null ? occurrence.DateTime.ToShortDateString() : string.Empty;

                stringBuilder.AppendFormat( bitItemFormat,
                    title, // 0
                    hasEngagement ? 100 : 5, // 1
                    hasEngagement ? "has-engagement" : string.Empty, // 2
                    hasExclusion ? "has-exclusion" : string.Empty ); // 3
            }

            return stringBuilder.ToString();
        }

        /// <summary>
        /// Get the recent bits data for the chart
        /// </summary>
        /// <returns></returns>
        private OccurrenceEngagement[] GetOccurrenceEngagement( RockContext rockContext, StreakBag entity )
        {
            if ( entity.StreakType == null || entity.PersonAlias == null )
            {
                return null;
            }
            OccurrenceEngagement[] occurrenceEngagement = null;
            var streakTypeId = 0;
            var personId = 0;
            if ( entity.StreakType != null )
            {
                streakTypeId = StreakTypeCache.Get( entity.StreakType.Value )?.Id ?? 0;
            }
            else
            {
                streakTypeId = GetInitialEntity<Rock.Model.StreakType, StreakTypeService>( rockContext, PageParameterKey.StreakTypeId )?.Id ?? 0;
            }
            if ( entity.PersonAlias != null )
            {
                personId = new PersonAliasService( rockContext ).GetPerson( entity.PersonAlias.Value.AsGuid() )?.Id ?? 0;
            }
            else
            {
                personId = GetInitialEntity<Rock.Model.Person, PersonService>( rockContext, PageParameterKey.PersonId )?.Id ?? 0;
            }

            if ( personId > 0 && streakTypeId > 0 )
            {
                var errorMessage = string.Empty;
                var streakTypeService = new StreakTypeService( rockContext );
                occurrenceEngagement = streakTypeService.GetRecentEngagementBits( streakTypeId, personId, ChartBitsToShow, out errorMessage );
            }

            return occurrenceEngagement;
        }

        /// <summary>
        /// Performs the rebuild action on the Streak
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        [BlockAction]
        public BlockActionResult Rebuild( string key )
        {
            if ( key.IsNullOrWhiteSpace() )
            {
                return ActionNotFound();
            }
            using ( RockContext rockContext = RockApp.Current.CreateRockContext() )
            {
                var streakService = new StreakService( rockContext );
                var streak = streakService.Get( key, !PageCache.Layout.Site.DisablePredictableIds );

                if ( !streak.IsAuthorized( Authorization.ADMINISTRATE, RequestContext.CurrentPerson ) )
                {
                    return ActionUnauthorized( "You are not authorized to rebuild this item." );
                }

                var errorMessage = string.Empty;
                StreakTypeService.RebuildStreakFromAttendance( streak.StreakTypeId, streak.PersonAlias.PersonId, out errorMessage );
                if ( !errorMessage.IsNullOrWhiteSpace() )
                {
                    return ActionBadRequest( errorMessage );
                }

                return ActionOk( "The streak rebuild was successful!" );
            }
        }

        #endregion

        public BreadCrumbResult GetBreadCrumbs( PageReference pageReference )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var enrollmentId = pageReference.GetPageParameter( PageParameterKey.StreakId );
                var enrollment = new StreakService( rockContext ).Get( enrollmentId );
                var breadCrumbPageRef = new PageReference( pageReference.PageId, 0, pageReference.Parameters );
                var breadCrumbName = "";
                var currentPerson = RequestContext?.CurrentPerson ?? Rock.Net.RockRequestContextAccessor.Current?.CurrentPerson;

                if ( enrollment == null || enrollment.Id == 0 )
                {
                    breadCrumbName = "New Enrollment";
                }
                else if ( !enrollment.IsAuthorized( Authorization.VIEW, currentPerson ) )
                {
                    breadCrumbName = "Streak";
                }
                else
                {
                    breadCrumbName = new PersonAliasService( rockContext ).GetPersonNoTracking( enrollment.PersonAliasId )?.FullName ?? "";
                }
                /*
                    11/25/2026 - MSE

                    The breadcrumb name is written to the page as HTML, so the person's name must be encoded.

                    Reason: Prevent stored HTML in a person name from rendering in the breadcrumb.
                */
                var breadCrumb = new BreadCrumbLink( breadCrumbName.EncodeHtml(), breadCrumbPageRef );

                return new BreadCrumbResult
                {
                    BreadCrumbs = new List<IBreadCrumb>
                   {
                       breadCrumb
                   }
                };
            }
        }
    }
}
