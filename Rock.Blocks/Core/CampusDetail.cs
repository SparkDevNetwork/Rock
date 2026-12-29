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
using System.Text.RegularExpressions;

using Rock.Attribute;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Core.CampusDetail;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Blocks.Core
{
    /// <summary>
    /// Displays the details of a particular campus.
    /// </summary>
    /// <seealso cref="Rock.Blocks.RockDetailBlockType" />

    [DisplayName( "Campus Detail" )]
    [Category( "Core" )]
    [Description( "Displays the details of a particular campus." )]
    [IconCssClass( "ti ti-building" )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    #endregion

    [Rock.SystemGuid.EntityTypeGuid( "A61EAF51-5DB4-451E-9F88-9D4C6ACCE73B" )]
    [Rock.SystemGuid.BlockTypeGuid( "507F5108-FB55-48F0-A66E-CC3D5185D35D" )]
    public class CampusDetail : RockEntityDetailBlockType<Campus, CampusBag>
    {
        #region Keys

        private static class PageParameterKey
        {
            public const string CampusId = "CampusId";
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
            var box = new DetailBlockBox<CampusBag, CampusDetailOptionsBag>();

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
        private CampusDetailOptionsBag GetBoxOptions( bool isEditable )
        {
            var options = new CampusDetailOptionsBag
            {
                IsMultiTimeZoneSupported = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.ENABLE_MULTI_TIME_ZONE_SUPPORT ).AsBoolean()
            };

            // Get all the time zone options that will be available for the
            // individual to make their selection from. This is also used
            // when viewing to render the friendly time zone name.
            if ( options.IsMultiTimeZoneSupported )
            {
                options.TimeZoneOptions = TimeZoneInfo.GetSystemTimeZones()
                    .Select( tz => new ListItemBag
                    {
                        Value = tz.Id,
                        Text = tz.DisplayName
                    } )
                    .ToList();
            }

            return options;
        }

        /// <summary>
        /// Parses the <see cref="Campus.ServiceTimes"/> value into a format that
        /// can be used by the client.
        /// </summary>
        /// <param name="serviceTimes">The campus service times.</param>
        /// <returns>A collection of <see cref="ListItemBag"/> objects that represent the service times.</returns>
        private static List<ListItemBag> ConvertServiceTimesToBags( string serviceTimes )
        {
            if ( serviceTimes.IsNullOrWhiteSpace() )
            {
                return new List<ListItemBag>();
            }

            var bags = new List<ListItemBag>();

            // Format is "Day 1^Time 1|Day 2^Time 2"
            var services = serviceTimes.Split( new[] { '|' }, StringSplitOptions.RemoveEmptyEntries );
            foreach ( var service in services )
            {
                var segments = service.Split( '^' );

                if ( segments.Length >= 2 )
                {
                    bags.Add( new ListItemBag
                    {
                        Value = segments[0],
                        Text = segments[1]
                    } );
                }
            }

            return bags;
        }

        /// <summary>
        /// Converts the service times from bags into the text string
        /// stored in <see cref="Campus.ServiceTimes"/>.
        /// </summary>
        /// <param name="bags">The packs that represent the service times.</param>
        /// <returns>A custom formatted <see cref="string"/> that contains the service times.</returns>
        private static string ConvertServiceTimesFromBags( List<ListItemBag> bags )
        {
            return bags
                .Select( s => $"{s.Value}^{s.Text}" )
                .JoinStrings( "|" );
        }

        /// <summary>
        /// Converts the campus schedules to bags to represent the custom
        /// data that needs to be included.
        /// </summary>
        /// <param name="campusSchedules">The campus schedules.</param>
        /// <returns>A collection of <see cref="CampusScheduleBag"/> objects that represent the schedules.</returns>
        private static List<CampusScheduleBag> ConvertCampusSchedulesToBags( IEnumerable<CampusSchedule> campusSchedules )
        {
            if ( campusSchedules == null )
            {
                return new List<CampusScheduleBag>();
            }

            return campusSchedules
                .Select( cs => new CampusScheduleBag
                {
                    Guid = cs.Guid,
                    Schedule = cs.Schedule.ToListItemBag(),
                    ScheduleTypeValue = cs.ScheduleTypeValue.ToListItemBag()
                } )
                .ToList();
        }

        /// <summary>
        /// Converts the campus topics to bags to represent the custom
        /// data that needs to be included.
        /// </summary>
        /// <param name="campusTopics">The campus schedules.</param>
        /// <returns>A collection of <see cref="CampusTopicBag"/> objects that represent the campus topics.</returns>
        private static List<CampusTopicBag> ConvertCampusTopicsToBags( IEnumerable<CampusTopic> campusTopics )
        {
            if ( campusTopics == null )
            {
                return new List<CampusTopicBag>();
            }

            return campusTopics
                .Select( ct => new CampusTopicBag
                {
                    Guid = ct.Guid,
                    Type = ct.TopicTypeValue.ToListItemBag(),
                    Email = ct.Email,
                    IsPublic = ct.IsPublic
                } )
                .ToList();
        }

        /// <summary>
        /// Updates the campus schedules from the data contained in the bags.
        /// </summary>
        /// <param name="campus">The campus instance to be updated.</param>
        /// <param name="bags">The bags that represent the schedules.</param>
        /// <returns><c>true</c> if the schedules were valid and updated; otherwise <c>false</c>.</returns>
        private bool UpdateCampusSchedulesFromBags( Campus campus, IEnumerable<CampusScheduleBag> bags )
        {
            if ( bags == null )
            {
                return false;
            }

            // Remove any CampusSchedules that were removed in the UI.
            var selectedSchedules = bags.Select( s => s.Guid );
            var locationsToRemove = campus.CampusSchedules.Where( s => !selectedSchedules.Contains( s.Guid ) ).ToList();

            if ( locationsToRemove.Any() )
            {
                var campusScheduleService = new CampusScheduleService( RockContext );

                foreach ( var campusSchedule in locationsToRemove )
                {
                    campus.CampusSchedules.Remove( campusSchedule );
                    campusScheduleService.Delete( campusSchedule );
                }
            }

            // Add or update any schedules that are still selected in the UI.
            int order = 0;
            foreach ( var campusScheduleViewModel in bags )
            {
                var scheduleId = campusScheduleViewModel.Schedule.GetEntityId<Schedule>( RockContext );

                if ( !scheduleId.HasValue )
                {
                    return false;
                }

                var campusSchedule = campus.CampusSchedules.Where( s => s.Guid == campusScheduleViewModel.Guid ).FirstOrDefault();

                if ( campusSchedule == null )
                {
                    campusSchedule = new CampusSchedule()
                    {
                        CampusId = campus.Id,
                        Guid = Guid.NewGuid()
                    };
                    campus.CampusSchedules.Add( campusSchedule );
                }

                campusSchedule.ScheduleId = scheduleId.Value;
                campusSchedule.ScheduleTypeValueId = campusScheduleViewModel.ScheduleTypeValue.GetEntityId<DefinedValue>( RockContext );
                campusSchedule.Order = order++;
            }

            return true;
        }

        /// <summary>
        /// Updates the campus topics from the data contained in the bags.
        /// </summary>
        /// <param name="campus">The campus instance to be updated.</param>
        /// <param name="bags">The bags that represent the schedules.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns><c>true</c> if the schedules were valid and updated; otherwise <c>false</c>.</returns>
        private bool UpdateCampusTopicsFromBags( Campus campus, IEnumerable<CampusTopicBag> bags, RockContext rockContext )
        {
            if ( bags == null )
            {
                return false;
            }

            // Remove any CampusTopics that were removed in the UI.
            var selectedTopics = bags.Select( s => s.Guid );
            var topicsToRemove = campus.CampusTopics.Where( s => !selectedTopics.Contains( s.Guid ) ).ToList();

            if ( topicsToRemove.Any() )
            {
                var campusTopicsService = new CampusTopicService( rockContext );
                campus.CampusTopics.RemoveAll( topicsToRemove );
                campusTopicsService.DeleteRange( topicsToRemove );
            }

            // Add or update any schedules that are still selected in the UI.
            foreach ( var campusTopicsViewModel in bags )
            {
                var topicId = campusTopicsViewModel.Type.GetEntityId<DefinedValue>( rockContext );

                if ( !topicId.HasValue )
                {
                    return false;
                }

                var campusTopics = campus.CampusTopics
                    .Where( s => s.Guid == campusTopicsViewModel.Guid )
                    .FirstOrDefault();

                if ( campusTopics == null )
                {
                    campusTopics = new CampusTopic()
                    {
                        CampusId = campus.Id,
                        Guid = Guid.NewGuid()
                    };
                    campus.CampusTopics.Add( campusTopics );
                }

                campusTopics.Email = campusTopicsViewModel.Email;
                campusTopics.IsPublic = ( bool ) campusTopicsViewModel.IsPublic;
                campusTopics.TopicTypeValue = new DefinedValueService( rockContext )
                    .Get( campusTopicsViewModel.Type.Value.AsGuid() );
            }

            return true;
        }

        /// <summary>
        /// Validates the Campus for any final information that might not be
        /// valid after storing all the data from the client.
        /// </summary>
        /// <param name="campus">The Campus to be validated.</param>
        /// <param name="errorMessage">On <c>false</c> return, contains the error message.</param>
        /// <returns><c>true</c> if the Campus is valid, <c>false</c> otherwise.</returns>
        private bool ValidateCampus( Campus campus, out string errorMessage )
        {
            // Verify the location is selected and a valid location type.
            var campusLocationType = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.LOCATION_TYPE_CAMPUS.AsGuid() );
            var location = new LocationService( RockContext ).Get( campus.LocationId ?? 0 );

            if ( location == null || campusLocationType.Id != location.LocationTypeValueId )
            {
                errorMessage = $"The named location \"{location?.Name}\" is not a 'Campus' location type.";
                return false;
            }

            // Verify the campus name is unique.
            var existingCampus = campus.Id == 0
                ? CampusCache.All( true ).Where( c => c.Name == campus.Name ).FirstOrDefault()
                : CampusCache.All( true ).Where( c => c.Name == campus.Name && c.Id != campus.Id ).FirstOrDefault();

            if ( existingCampus != null )
            {
                var activeString = existingCampus.IsActive ?? false ? "active" : "inactive";

                errorMessage = $"The campus name \"{campus.Name}\" is already in use for an existing {activeString} campus.";
                return false;
            }

            // Verify the campus URL is valid.
            if ( !IsUrlValid( campus.Url ) )
            {
                errorMessage = $"The URL '{campus.Url}' is not a valid URL.";
                return false;
            }

            errorMessage = null;

            return true;
        }

        /// <summary>
        /// Determines whether the string is a valid URL.
        /// </summary>
        /// <param name="url">The URL to be validated.</param>
        /// <returns><c>true</c> if the url is valid; otherwise, <c>false</c>.</returns>
        private static bool IsUrlValid( string url )
        {
            if ( url.IsNullOrWhiteSpace() )
            {
                return true;
            }

            var urlRegex = @"^(http[s]?:\/\/)?[^\s([" + '"' + @" <,>]*\.?[^\s[" + '"' + @",><]*$";

            return Regex.IsMatch( url, urlRegex );
        }

        /// <summary>
        /// Sets the initial entity state of the box. Populates the Entity or
        /// ErrorMessage properties depending on the entity and permissions.
        /// </summary>
        /// <param name="box">The box to be populated.</param>
        private void SetBoxInitialEntityState( DetailBlockBox<CampusBag, CampusDetailOptionsBag> box )
        {
            var entity = GetInitialEntity();

            if ( entity != null )
            {
                var isViewable = entity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson );
                box.IsEditable = entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson );

                entity.LoadAttributes( RockContext );

                if ( entity.Id != 0 )
                {
                    // Existing entity was found, prepare for view mode by default.
                    if ( isViewable )
                    {
                        box.Entity = GetEntityBagForView( entity );
                    }
                    else
                    {
                        box.ErrorMessage = EditModeMessage.NotAuthorizedToView( Campus.FriendlyTypeName );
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
                        box.ErrorMessage = EditModeMessage.NotAuthorizedToEdit( Campus.FriendlyTypeName );
                    }
                }
            }
            else
            {
                box.ErrorMessage = $"The {Campus.FriendlyTypeName} was not found.";
            }

            PrepareDetailBox( box, entity );
        }

        /// <summary>
        /// Gets the entity bag that is common between both view and edit modes.
        /// </summary>
        /// <param name="entity">The entity to be represented as a bag.</param>
        /// <returns>A <see cref="CampusBag"/> that represents the entity.</returns>
        private CampusBag GetCommonEntityBag( Campus entity )
        {
            if ( entity == null )
            {
                return null;
            }

            // If new campus, set default values for Campus Status and Type
            var defaultCampusStatusValue = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.CAMPUS_STATUS_OPEN );
            var defaultCampusTypeValue = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.CAMPUS_TYPE_PHYSICAL );

            return new CampusBag
            {
                IdKey = entity.IdKey,
                CampusSchedules = ConvertCampusSchedulesToBags( entity.CampusSchedules ),
                CampusTopics = ConvertCampusTopicsToBags( entity.CampusTopics ),
                CampusStatusValue = entity.Id != 0 ? entity.CampusStatusValue.ToListItemBag() : new ViewModels.Utility.ListItemBag() { Text = defaultCampusStatusValue?.Value, Value = defaultCampusStatusValue?.Guid.ToString() },
                CampusTypeValue = entity.Id != 0 ? entity.CampusTypeValue.ToListItemBag() : new ViewModels.Utility.ListItemBag() { Text = defaultCampusTypeValue?.Value, Value = defaultCampusTypeValue?.Guid.ToString() },
                Description = entity.Description,
                IsActive = !entity.IsActive.HasValue || entity.IsActive.Value,
                IsSystem = entity.IsSystem,
                LeaderPersonAlias = entity.LeaderPersonAlias.ToListItemBag(),
                Location = entity.Location.ToListItemBag( entity.Location?.Name ),
                Name = entity.Name,
#pragma warning disable CS0612, CS0618
                ServiceTimes = ConvertServiceTimesToBags( entity.ServiceTimes ),
#pragma warning restore CS0612, CS0618
                ShortCode = entity.ShortCode,
                TimeZoneId = entity.TimeZoneId,
                Url = entity.Url,
                ClosedDate = entity.ClosedDate,
                OpenedDate = entity.OpenedDate,
                AverageWeekendAttendance = entity.AverageWeekendAttendance,
                PhotoBinaryFile = BuildBinaryFileRef( entity.Photo, entity.PhotoId ),
                PhotoUrl = entity.PhotoUrl
            };
        }

        /// <summary>
        /// Builds a <see cref="ListItemBag"/> for an
        /// <c>&lt;ImageUploader&gt;</c>-bound BinaryFile, using the loaded
        /// navigation property when available and falling back to a
        /// service lookup by Id.
        /// </summary>
        /// <param name="attachedFile">The navigation property value, which may not be loaded.</param>
        /// <param name="binaryFileId">The identifier of the attached BinaryFile.</param>
        /// <returns>A <see cref="ListItemBag"/> that represents the file, or <c>null</c> when no file is attached.</returns>
        private ListItemBag BuildBinaryFileRef( BinaryFile attachedFile, int? binaryFileId )
        {
            if ( attachedFile != null )
            {
                return new ListItemBag
                {
                    Value = attachedFile.Guid.ToString(),
                    Text = attachedFile.FileName
                };
            }

            if ( !binaryFileId.HasValue )
            {
                return null;
            }

            var file = new BinaryFileService( RockContext ).GetSelect( binaryFileId.Value, bf => new { bf.Guid, bf.FileName } );
            if ( file == null )
            {
                return null;
            }

            return new ListItemBag
            {
                Value = file.Guid.ToString(),
                Text = file.FileName
            };
        }

        /// <summary>
        /// Toggles the <see cref="BinaryFile.IsTemporary"/> flag so the
        /// orphaned file is marked temporary (eligible for cleanup) and
        /// the current file is marked permanent. No work is performed
        /// when <paramref name="oldId"/> equals <paramref name="newId"/>.
        /// </summary>
        /// <param name="oldId">The identifier of the BinaryFile attached before the save.</param>
        /// <param name="newId">The identifier of the BinaryFile attached after the save.</param>
        private void ToggleBinaryFileIsTemporary( int? oldId, int? newId )
        {
            var binaryFileService = new BinaryFileService( RockContext );

            // Orphan the old file only when it differs from the new.
            if ( oldId.HasValue && oldId != newId )
            {
                var orphanedFile = binaryFileService.Get( oldId.Value );
                if ( orphanedFile != null )
                {
                    orphanedFile.IsTemporary = true;
                }
            }

            if ( newId.HasValue )
            {
                var currentFile = binaryFileService.Get( newId.Value );
                if ( currentFile != null )
                {
                    currentFile.IsTemporary = false;
                }
            }
        }

        /// <inheritdoc/>
        protected override CampusBag GetEntityBagForView( Campus entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            bag.PhoneNumber = entity.PhoneNumber;

            bag.LoadAttributesAndValuesForPublicView( entity, RequestContext.CurrentPerson, enforceSecurity: true );

            return bag;
        }

        /// <inheritdoc/>
        protected override CampusBag GetEntityBagForEdit( Campus entity )
        {
            if ( entity == null )
            {
                return null;
            }

            var bag = GetCommonEntityBag( entity );

            var countryCodePart = "";
            var numberPart = "";
            var hasCountryCode = PhoneNumber.TryParseNumber( entity.PhoneNumber, out countryCodePart, out numberPart );
            if ( hasCountryCode )
            {
                // Reformat the number according to the country code.
                var formattedNumber = PhoneNumber.FormattedNumber( countryCodePart, numberPart, false );
                if ( !string.IsNullOrWhiteSpace( formattedNumber ) )
                {
                    numberPart = formattedNumber;
                }
                bag.PhoneNumberCountryCode = countryCodePart;
                bag.PhoneNumber = numberPart;
            }
            else
            {
                bag.PhoneNumber = entity.PhoneNumber;
            }

            var currentPerson = RequestContext.CurrentPerson;

            // Exclude the core core attributes (such as "core_CampusColor") since we'll bind those elsewhere
            bag.LoadAttributesAndValuesForPublicEdit( entity, currentPerson, enforceSecurity: true, attributeFilter: a=> !IsCoreAttributeIncluded( a ) );

            bag.CoreAttributes = entity.GetPublicAttributesForEdit( currentPerson, enforceSecurity: true, attributeFilter: IsCoreAttributeIncluded );
            bag.CoreAttributeValues = entity.GetPublicAttributeValuesForEdit( currentPerson, enforceSecurity: true, attributeFilter: IsCoreAttributeIncluded );

            return bag;
        }

        /// <inheritdoc/>
        protected override bool UpdateEntityFromBox( Campus entity, ValidPropertiesBox<CampusBag> box )
        {
            if ( box.ValidProperties == null )
            {
                return false;
            }

            var isSchedulesValid = box.IfValidProperty( nameof( box.Bag.CampusSchedules ),
                () => UpdateCampusSchedulesFromBags( entity, box.Bag.CampusSchedules ),
                true );

            if ( !isSchedulesValid )
            {
                return false;
            }

            var isTopicsValid = box.IfValidProperty( nameof( box.Bag.CampusTopics ),
                () => UpdateCampusTopicsFromBags( entity, box.Bag.CampusTopics, RockContext ),
                true );

            if ( !isTopicsValid )
            {
                return false;
            }

            box.IfValidProperty( nameof( box.Bag.CampusStatusValue ),
                () => entity.CampusStatusValueId = box.Bag.CampusStatusValue.GetEntityId<DefinedValue>( RockContext ) );

            box.IfValidProperty( nameof( box.Bag.CampusTypeValue ),
                () => entity.CampusTypeValueId = box.Bag.CampusTypeValue.GetEntityId<DefinedValue>( RockContext ) );

            box.IfValidProperty( nameof( box.Bag.Description ),
                () => entity.Description = box.Bag.Description );

            box.IfValidProperty( nameof( box.Bag.IsActive ),
                () => entity.IsActive = box.Bag.IsActive );

            box.IfValidProperty( nameof( box.Bag.LeaderPersonAlias ),
                () => entity.LeaderPersonAliasId = box.Bag.LeaderPersonAlias.GetEntityId<PersonAlias>( RockContext ) );

            box.IfValidProperty( nameof( box.Bag.Location ),
                () => entity.LocationId = box.Bag.Location.GetEntityId<Location>( RockContext ) );

            box.IfValidProperty( nameof( box.Bag.Name ),
                () => entity.Name = box.Bag.Name );

            box.IfValidProperty( nameof( box.Bag.PhoneNumber ),
                () =>
                {
                    if ( box.IsValidProperty( nameof( box.Bag.PhoneNumberCountryCode ) ) && !box.Bag.PhoneNumberCountryCode.IsNullOrWhiteSpace() )
                    {
                        entity.PhoneNumber = PhoneNumber.FormattedNumber( box.Bag.PhoneNumberCountryCode, box.Bag.PhoneNumber, box.Bag.PhoneNumberCountryCode != PhoneNumber.DefaultCountryCode() );
                    }
                    else
                    {
                        entity.PhoneNumber = PhoneNumber.FormattedNumber( PhoneNumber.DefaultCountryCode(), box.Bag.PhoneNumber, false );
                    }
                } );
#pragma warning disable CS0612, CS0618
            box.IfValidProperty( nameof( box.Bag.ServiceTimes ),
                () => entity.ServiceTimes = ConvertServiceTimesFromBags( box.Bag.ServiceTimes ) );
#pragma warning restore CS0612, CS0618

            box.IfValidProperty( nameof( box.Bag.ShortCode ),
                () => entity.ShortCode = box.Bag.ShortCode );

            box.IfValidProperty( nameof( box.Bag.TimeZoneId ),
                () => entity.TimeZoneId = box.Bag.TimeZoneId );

            box.IfValidProperty( nameof( box.Bag.Url ),
                () => entity.Url = box.Bag.Url );

            box.IfValidProperty( nameof( box.Bag.OpenedDate ),
                () => entity.OpenedDate = box.Bag.OpenedDate );

            box.IfValidProperty( nameof( box.Bag.ClosedDate ),
                () => entity.ClosedDate = box.Bag.ClosedDate );

            box.IfValidProperty( nameof( box.Bag.PhotoBinaryFile ),
                () =>
                {
                    var photoGuid = box.Bag.PhotoBinaryFile?.Value.AsGuidOrNull();
                    entity.PhotoId = photoGuid.HasValue
                        ? new BinaryFileService( RockContext ).GetSelect( photoGuid.Value, bf => ( int? ) bf.Id )
                        : null;
                } );

            box.IfValidProperty( nameof( box.Bag.AttributeValues ),
                () =>
                {
                    box.IfValidProperty( nameof( box.Bag.CoreAttributeValues ),
                        () =>
                        {
                            // Combine custom and core attributes for validating and saving once.
                            // Merge into a new dictionary where CoreAttributeValues overwrite AttributeValues on key conflicts.
                            var mergedAttributeValues = new Dictionary<string, string>( box.Bag.AttributeValues ?? new Dictionary<string, string>() );
                            if ( box.Bag.CoreAttributeValues != null )
                            {
                                foreach ( var kv in box.Bag.CoreAttributeValues )
                                {
                                    mergedAttributeValues.AddOrReplace( kv.Key, kv.Value );
                                }
                            }

                            entity.LoadAttributes( RockContext );

                            entity.SetPublicAttributeValues( mergedAttributeValues, RequestContext.CurrentPerson, enforceSecurity: true );
                        } );
                } );

            return true;
        }

        /// <inheritdoc/>
        protected override Campus GetInitialEntity()
        {
            return GetInitialEntity<Campus, CampusService>( RockContext, PageParameterKey.CampusId );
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

        /// <summary>
        /// Attempts to load an entity to be used for an edit action.
        /// </summary>
        /// <param name="idKey">The identifier key of the entity to load.</param>
        /// <param name="entity">Contains the entity that was loaded when <c>true</c> is returned.</param>
        /// <param name="error">Contains the action error result when <c>false</c> is returned.</param>
        /// <returns><c>true</c> if the entity was loaded and passed security checks.</returns>
        protected override bool TryGetEntityForEditAction( string idKey, out Campus entity, out BlockActionResult error )
        {
            var entityService = new CampusService( RockContext );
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
                entity = new Campus();
                entityService.Add( entity );

                var maxOrder = entityService.Queryable()
                    .Select( t => ( int? ) t.Order )
                    .Max();

                entity.Order = maxOrder.HasValue ? maxOrder.Value + 1 : 0;
            }

            if ( entity == null )
            {
                error = ActionBadRequest( $"{Campus.FriendlyTypeName} not found." );
                return false;
            }

            if ( !entity.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                error = ActionBadRequest( $"Not authorized to edit {Campus.FriendlyTypeName}." );
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether if the attribute is a core attribute.
        /// </summary>
        /// <param name="attribute">The attribute to be checked.</param>
        /// <returns><c>true</c> if the attribute is an core attribute; otherwise, <c>false</c>.</returns>
        private static bool IsCoreAttributeIncluded( AttributeCache attribute )
        {
            return attribute.Key.StartsWith( "core_" );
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

            if ( entity.Id != 0 && entity.IsSystem )
            {
                return ActionBadRequest( "System campuses cannot be edited." );
            }

            entity.LoadAttributes( RockContext );

            var bag = GetEntityBagForEdit( entity );

            return ActionOk( new ValidPropertiesBox<CampusBag>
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
        public BlockActionResult Save( ValidPropertiesBox<CampusBag> box )
        {
            var entityService = new CampusService( RockContext );

            if ( !TryGetEntityForEditAction( box.Bag.IdKey, out var entity, out var actionError ) )
            {
                return actionError;
            }

            /*
                12/02/2026 - MSE

                The screen hides Edit for system campuses and the edit panel has no
                IsSystem field, but block actions can be posted directly. Enforce the
                lock on the server, and never take IsSystem from the bag.

                Reason: Prevent changing or unlocking system campuses by calling the block directly.
            */
            if ( entity.Id != 0 && entity.IsSystem )
            {
                return ActionBadRequest( "System campuses cannot be edited." );
            }

            // Capture the current photo so the replaced or cleared file can
            // be marked temporary after the save.
            var oldPhotoId = entity.PhotoId;

            // Update the entity instance from the information in the bag.
            if ( !UpdateEntityFromBox( entity, box ) )
            {
                return ActionBadRequest( "Invalid data." );
            }

            // Make sure the photo is either the current file or a file newly
            // uploaded by this person. Otherwise a tampered value could attach
            // an unrelated file, which would be marked temporary and cleaned
            // up when it is later replaced.
            if ( !new BinaryFileService( RockContext ).IsUploadedBinaryFileAllowedForPerson( entity.PhotoId, oldPhotoId, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( "Invalid file." );
            }

            // Ensure everything is valid before saving.
            if ( !ValidateCampus( entity, out var validationMessage ) )
            {
                return ActionBadRequest( validationMessage );
            }

            var isNew = entity.Id == 0;

            RockContext.WrapTransaction( () =>
            {
                // Keep the new photo and let the replaced or cleared photo
                // become eligible for cleanup.
                ToggleBinaryFileIsTemporary( oldPhotoId, entity.PhotoId );

                RockContext.SaveChanges();
                entity.SaveAttributeValues( RockContext );
            } );

            if ( isNew )
            {
                return ActionContent( System.Net.HttpStatusCode.Created, this.GetCurrentPageUrl( new Dictionary<string, string>
                {
                    [PageParameterKey.CampusId] = entity.IdKey
                } ) );
            }

            // Ensure navigation properties will work now.
            entity = entityService
                .AsNoFilter()
                .Include( "CampusSchedules.Schedule" )
                .FirstOrDefault( t => t.Id == entity.Id );
            entity.LoadAttributes( RockContext );

            var bag = GetEntityBagForView( entity );

            return ActionOk( new ValidPropertiesBox<CampusBag>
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
            var entityService = new CampusService( RockContext );

            if ( !TryGetEntityForEditAction( key, out var entity, out var actionError ) )
            {
                return actionError;
            }

            if ( entity.IsSystem )
            {
                return ActionBadRequest( "System campuses cannot be deleted." );
            }

            // Don't allow deleting the last campus.
            if ( !entityService.Queryable().Where( c => c.Id != entity.Id ).Any() )
            {
                return ActionBadRequest( $"{entity.Name} is the only campus and cannot be deleted (Rock requires at least one campus)." );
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
    }
}
