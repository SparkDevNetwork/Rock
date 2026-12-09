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
using Rock.Enums.Cms;
using Rock.Model;
using Rock.Security;
using Rock.Security.SecurityGrantRules;
using Rock.Utility;
using Rock.ViewModels.Blocks.CheckIn.Manager.CheckInContextSetter;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Blocks.CheckIn.Manager
{
    /// <summary>
    /// Block that can be used to set the various context values for the check-in manager pages.
    /// </summary>
    [DisplayName( "Check-in Context Setter" )]
    [Category( "Check-in > Manager" )]
    [Description( "Block that can be used to set the various context values for the check-in manager pages." )]
    [IconCssClass( "ti ti-building" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    #region Block Attributes

    #region Campus Block Attributes

    [BooleanField( "Include Inactive Campuses",
        Description = "Should inactive campuses be listed as well?",
        DefaultValue = "false",
        Order = 4,
        Category = AttributeCategoryKey.Campus,
        Key = AttributeKey.IncludeInactiveCampuses )]

    [CampusField( "Default Campus",
        IncludeInactive = true,
        Description = "When there is no campus value, what campus should be displayed?",
        IsRequired = false,
        Order = 5,
        Category = AttributeCategoryKey.Campus,
        Key = AttributeKey.DefaultCampus )]

    [DefinedValueField( "Campus Types",
        Description = "This setting filters the list of campuses by type that are displayed in the campus drop-down.",
        IsRequired = false,
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.CAMPUS_TYPE,
        AllowMultiple = true,
        Order = 6,
        Category = AttributeCategoryKey.Campus,
        Key = AttributeKey.CampusTypes )]

    [DefinedValueField( "Campus Statuses",
        Description = "This setting filters the list of campuses by statuses that are displayed in the campus drop-down.",
        IsRequired = false,
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.CAMPUS_STATUS,
        AllowMultiple = true,
        Order = 7,
        Category = AttributeCategoryKey.Campus,
        Key = AttributeKey.CampusStatuses )]

    #endregion

    #endregion

    [ConfigurationChangedReload( BlockReloadMode.Block )]
    [Rock.Cms.DefaultBlockRole( BlockRole.System )]
    [SystemGuid.EntityTypeGuid( "a8256bb8-66c8-4038-ad0c-041678ba7278" )]
    [Rock.SystemGuid.BlockTypeGuid( "3364aabf-0c5b-4bfb-8cf3-b1a80fd3ed10" )]
    public class CheckInContextSetter : RockBlockType
    {
        #region Keys

        private static class AttributeCategoryKey
        {
            public const string Campus = "Campus";
        }

        private static class AttributeKey
        {
            public const string IncludeInactiveCampuses = "IncludeInactiveCampuses";
            public const string DefaultCampus = "DefaultCampus";
            public const string CampusTypes = "CampusTypes";
            public const string CampusStatuses = "CampusStatuses";
        }

        private static class PageParameterKey
        {
            public const string CampusId = "CampusId";
            public const string LocationId = "LocationId";
            public const string ScheduleId = "ScheduleId";
        }

        #endregion

        #region Fields

        /// <summary>
        /// This is a private variable used by <see cref="GetConfigurationOptionsBag"/>
        /// to return a cached version of the options during startup.
        /// </summary>
        private CheckInContextSetterOptionsBag _options;

        #endregion

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            return GetConfigurationOptionsBag();
        }

        /// <inheritdoc/>
        protected override string GetInitialHtmlContent()
        {
            // Since this block is expected to be placed on a public facing
            // site, we want to avoid any potential snapping or loading
            // issues by rendering the initial HTML server-side.
            var options = GetConfigurationOptionsBag();

            /*
                10/16/2026 - MSE

                The campus, location and schedule labels are written into raw
                HTML here. A location label can be a street address that anyone
                can type on a public form, so encode every label before it is
                added to the markup.

                Reason: Stored text rendered as HTML in the Check-in Context Setter.
            */
            var sb = new StringBuilder();

            sb.Append( @"
<div class=""context-setters-container"">" );

            if ( options.Campuses?.Count > 1 )
            {
                sb.Append( $@"
    <ul class=""nav navbar-nav contextsetter contextsetter-campus"">
        <li class=""dropdown"">
            <a class=""dropdown-toggle navbar-link"" href=""#"" data-toggle=""dropdown"">
                {options.SelectedCampus?.Text.EncodeHtml()}
                <b class=""ti ti-caret-down-filled""></b>
            </a>
        </li>
    </ul>
" );
            }

            sb.Append( $@"
    <ul class=""nav navbar-nav contextsetter contextsetter-location"">
        <div class=""control-wrapper"">
            <div>
                <div class=""picker picker-obsidian picker-select rollover-container picker-show-clear"">
                    <a class=""picker-label"" href=""#"">
                        <span class=""selected-names"">{options.SelectedLocation?.Text.EncodeHtml() ?? "Select Location"}</span>
                        <b class=""ti ti-caret-down-filled""></b>
                    </a>
                </div>
            </div>
        </div>
    </ul>

    <ul class=""nav navbar-nav contextsetter contextsetter-schedule"">
        <li class=""dropdown"">
            <a class=""dropdown-toggle navbar-link"" href=""#"" data-toggle=""dropdown"">
                {options.SelectedSchedule?.Text.EncodeHtml() ?? "All Schedules"}
                <b class=""ti ti-caret-down-filled""></b>
            </a>
        </li>
    </ul>
</div>" );

            return sb.ToString();
        }

        /// <inheritdoc/>
        protected override string RenewSecurityGrantToken()
        {
            var grant = new SecurityGrant();

            grant.AddRule( new LocationItemPickerSecurityGrantRule() );

            return grant.ToToken();
        }

        /// <summary>
        /// Get the configuration options that will be sent down to the client.
        /// </summary>
        /// <returns>The configuration options.</returns>
        private CheckInContextSetterOptionsBag GetConfigurationOptionsBag()
        {
            if ( _options != null )
            {
                return _options;
            }

            var options = new CheckInContextSetterOptionsBag
            {
                // Temporary. This will be used to redirect to the same page
                // for WebForms blocks. Once they have all been converted to
                // Obsidian, this can be removed.
                IsRedirectRequired = PageCache.Guid != new Guid( "ba04bf01-5244-4637-b12d-7a962d2a9e77" ),
                SecurityGrantToken = RenewSecurityGrantToken(),
            };

            var context = GetContextEntities();

            if ( context.Redirected )
            {
                // If the context entities had to be updated based on the query
                // string, then we need to return early since a redirect has been
                // triggered and the options will be reloaded on the next request.
                // Campuses is left null here, so callers must allow for that.
                _options = options;

                return options;
            }

            InitializeCampusOptions( options, context.Campus );

            options.SelectedLocation = context.Location?.ToListItemBag();
            options.SelectedSchedule = context.Schedule?.ToListItemBag();
            options.Schedules = context.Location != null ? GetScheduleBagsByLocation( context.Location.Guid ) : new List<ListItemBag>();

            _options = options;

            return options;
        }

        /// <summary>
        /// Initializes the campus selections in <paramref name="options"/>.
        /// </summary>
        /// <param name="options">The options to be updated.</param>
        /// <param name="currentCampus">The current campus context.</param>
        private void InitializeCampusOptions( CheckInContextSetterOptionsBag options, Campus currentCampus )
        {
            var includeInactive = GetAttributeValue( AttributeKey.IncludeInactiveCampuses ).AsBoolean();
            var defaultCampusGuid = GetAttributeValue( AttributeKey.DefaultCampus ).AsGuidOrNull();

            var campusTypeIds = GetAttributeValues( AttributeKey.CampusTypes )
                .AsGuidOrNullList()
                .Where( g => g.HasValue )
                .Select( g => DefinedValueCache.GetId( g.Value ) )
                .Where( id => id.HasValue )
                .Select( id => id.Value )
                .ToList();

            var campusStatusIds = GetAttributeValues( AttributeKey.CampusStatuses )
                .AsGuidOrNullList()
                .Where( g => g.HasValue )
                .Select( g => DefinedValueCache.GetId( g.Value ) )
                .Where( id => id.HasValue )
                .Select( id => id.Value )
                .ToList();

            var campusList = CampusCache.All( includeInactive )
                .Where( c => !campusTypeIds.Any() || ( c.CampusTypeValueId.HasValue && campusTypeIds.Contains( c.CampusTypeValueId.Value ) ) )
                .Where( c => !campusStatusIds.Any() || ( c.CampusStatusValueId.HasValue && campusStatusIds.Contains( c.CampusStatusValueId.Value ) ) )
                .ToList();

            if ( currentCampus != null )
            {
                // If the current campus is not in the available list, then unset it.
                if ( !campusList.Any( c => c.Guid == currentCampus.Guid ) )
                {
                    currentCampus = null;
                }
            }

            // If currentCampus still isn't already set, and DefaultCampus is
            // defined, use that as the campus context.
            if ( currentCampus == null && defaultCampusGuid.HasValue )
            {
                var defaultCampus = new CampusService( RockContext ).Get( defaultCampusGuid.Value );
                if ( defaultCampus != null )
                {
                    SetCampusContext( defaultCampus );
                    currentCampus = defaultCampus;

                    RequestContext.Response.RedirectToUrl( RequestContext.RequestUri.ToString() );
                }
            }

            options.Campuses = campusList.ToListItemBagList();
            options.SelectedCampus = currentCampus?.ToListItemBag();
            options.RootLocations = CampusCache.All( RockContext )
                .Where( c => c.LocationId.HasValue )
                .Select( c => new
                {
                    CampusGuid = c.Guid,
                    LocationGuid = NamedLocationCache.Get( c.LocationId.Value, RockContext )?.Guid
                } )
                .Where( c => c.LocationGuid.HasValue )
                .ToDictionary( c => c.CampusGuid, c => c.LocationGuid.Value );
        }

        /// <summary>
        /// Sets the campus context.
        /// </summary>
        /// <param name="campusId">The campus identifier.</param>
        /// <param name="refreshPage">If true, then the <paramref name="redirectUrl"/> will be set with the URL to redirect to.</param>
        /// <param name="redirectUrl">On exit, contains the URL to redirect to.</param>
        /// <returns>The campus object.</returns>
        private void SetCampusContext( Campus campus )
        {
            if ( campus != null )
            {
                RequestContext.SetContextEntity( campus, pageSpecific: false );
            }
            else
            {
                RequestContext.RemoveContextEntity( typeof( Campus ) );
            }
        }

        private List<ListItemBag> GetScheduleBagsByLocation( Guid locationGuid )
        {
            return new GroupLocationService( RockContext )
                .Queryable()
                .Where( gl => gl.Location.Guid == locationGuid && gl.Schedules.Any() )
                .SelectMany( gl => gl.Schedules )
                .Where( s => !string.IsNullOrEmpty( s.Name ) && s.IsActive )
                .Select( s => new
                {
                    s.Guid,
                    s.Name
                } )
                .Distinct()
                .Select( s => new ListItemBag
                {
                    Value = s.Guid.ToString(),
                    Text = s.Name
                } )
                .ToList();
        }

        /// <summary>
        /// Gets the context entities based on the current query string
        /// parameters, and updates the context accordingly. If any of the
        /// query string parameters are not in sync with the current context,
        /// then the context will be updated and a redirect will be triggered
        /// to remove the out-of-sync parameters.
        /// </summary>
        /// <returns>A tuple containing the current context entities and a flag indicating if a redirect was triggered.</returns>
        private (Campus Campus, Location Location, Schedule Schedule, bool Redirected) GetContextEntities()
        {
            var redirectRequired = false;

            var campus = GetContextCampus( ref redirectRequired );
            var location = GetContextLocation( ref redirectRequired );
            var schedule = GetContextSchedule( ref redirectRequired );

            campus = GetCampusFromLocationParameter( campus, location );

            if ( redirectRequired )
            {
                // We also need to redirect back to the current page without
                // the any of the query parameters so that everything on the
                // page is in sync with the new context values. This prevents
                // block actions from picking up stale query string values
                // that might override what was set in the dropdowns.
                var queryParams = RequestContext.QueryString.ToSimpleQueryStringDictionary();

                queryParams.Remove( PageParameterKey.CampusId );
                queryParams.Remove( PageParameterKey.LocationId );
                queryParams.Remove( PageParameterKey.ScheduleId );

                RequestContext.Response.RedirectToUrl( this.GetCurrentPageUrl( queryParams, skipExistingParameters: true ) );
            }

            return (campus, location, schedule, redirectRequired);
        }

        /// <summary>
        /// Get the context campus, taking into account that the query string
        /// might have provided a custom campus that should be used instead.
        /// </summary>
        /// <param name="redirectRequired">This will be set to <c>true</c> if a redirect is required to fix the query string.</param>
        /// <returns>An instance of <see cref="Campus"/> or <c>null</c>.</returns>
        private Campus GetContextCampus( ref bool redirectRequired )
        {
            var campus = RequestContext.GetContextEntity<Campus>();
            var campusIdParameter = RequestContext.GetPageParameter( PageParameterKey.CampusId );

            if ( campusIdParameter.IsNullOrWhiteSpace() )
            {
                return campus;
            }

            int? campusId = IdHasher.Instance.GetId( campusIdParameter );

            if ( !campusId.HasValue && !PageCache.Layout.Site.DisablePredictableIds )
            {
                campusId = campusIdParameter.AsIntegerOrNull();
            }

            if ( !campusId.HasValue )
            {
                return campus;
            }

            campus = new CampusService( RockContext ).Get( campusId.Value );

            if ( campus != null )
            {
                RequestContext.SetContextEntity( campus, pageSpecific: false );
            }

            redirectRequired = true;

            return campus;
        }

        /// <summary>
        /// Get the context location, taking into account that the query string
        /// might have provided a custom location that should be used instead.
        /// </summary>
        /// <param name="redirectRequired">This will be set to <c>true</c> if a redirect is required to fix the query string.</param>
        /// <returns>An instance of <see cref="Location"/> or <c>null</c>.</returns>
        private Location GetContextLocation( ref bool redirectRequired )
        {
            var location = RequestContext.GetContextEntity<Location>();
            var locationIdParameter = RequestContext.GetPageParameter( PageParameterKey.LocationId );

            if ( locationIdParameter.IsNullOrWhiteSpace() )
            {
                return location;
            }

            int? locationId = IdHasher.Instance.GetId( locationIdParameter );

            if ( !locationId.HasValue && !PageCache.Layout.Site.DisablePredictableIds )
            {
                locationId = locationIdParameter.AsIntegerOrNull();
            }

            if ( !locationId.HasValue )
            {
                return location;
            }

            location = new LocationService( RockContext ).Get( locationId.Value );

            if ( location != null )
            {
                RequestContext.SetContextEntity( location, pageSpecific: false );
            }

            redirectRequired = true;

            return location;
        }

        /// <summary>
        /// Gets the campus of the location provided in the LocationId query
        /// string parameter and updates the campus context to match. This
        /// keeps the campus picker in sync with the location, since the
        /// location picker only shows locations for the selected campus. A
        /// CampusId query string parameter always takes priority over the
        /// campus of the location.
        /// </summary>
        /// <param name="campus">The current campus context.</param>
        /// <param name="location">The current location context.</param>
        /// <returns>The campus that should be used as the campus context.</returns>
        private Campus GetCampusFromLocationParameter( Campus campus, Location location )
        {
            var hasCampusParameter = RequestContext.GetPageParameter( PageParameterKey.CampusId ).IsNotNullOrWhiteSpace();
            var hasLocationParameter = RequestContext.GetPageParameter( PageParameterKey.LocationId ).IsNotNullOrWhiteSpace();

            if ( hasCampusParameter || !hasLocationParameter || location == null )
            {
                return campus;
            }

            // CampusId walks up the parent locations until it finds the one
            // that belongs to a campus.
            var locationCampusId = NamedLocationCache.Get( location.Id, RockContext )?.CampusId;

            if ( !locationCampusId.HasValue || campus?.Id == locationCampusId.Value )
            {
                return campus;
            }

            var locationCampus = new CampusService( RockContext ).Get( locationCampusId.Value );

            if ( locationCampus == null )
            {
                return campus;
            }

            SetCampusContext( locationCampus );

            return locationCampus;
        }

        /// <summary>
        /// Get the context schedule, taking into account that the query string
        /// might have provided a custom schedule that should be used instead.
        /// </summary>
        /// <param name="redirectRequired">This will be set to <c>true</c> if a redirect is required to fix the query string.</param>
        /// <returns>An instance of <see cref="Schedule"/> or <c>null</c>.</returns>
        private Schedule GetContextSchedule( ref bool redirectRequired )
        {
            var schedule = RequestContext.GetContextEntity<Schedule>();
            var scheduleIdParameter = RequestContext.GetPageParameter( PageParameterKey.ScheduleId );

            if ( scheduleIdParameter.IsNullOrWhiteSpace() )
            {
                return schedule;
            }

            int? scheduleId = IdHasher.Instance.GetId( scheduleIdParameter );

            if ( !scheduleId.HasValue && !PageCache.Layout.Site.DisablePredictableIds )
            {
                scheduleId = scheduleIdParameter.AsIntegerOrNull();
            }

            if ( !scheduleId.HasValue )
            {
                return schedule;
            }

            schedule = new ScheduleService( RockContext ).Get( scheduleId.Value );

            if ( schedule != null )
            {
                RequestContext.SetContextEntity( schedule, pageSpecific: false );
            }

            redirectRequired = true;

            return schedule;
        }

        #endregion

        #region Block Actions

        [BlockAction]
        public BlockActionResult GetSchedulesByLocation( Guid locationGuid )
        {
            // The location picker is scoped to the selected campus, so only
            // return schedules for locations that belong to a campus.
            var location = NamedLocationCache.Get( locationGuid, RockContext );

            if ( location == null || !location.CampusId.HasValue )
            {
                return ActionOk( new List<ListItemBag>() );
            }

            return ActionOk( GetScheduleBagsByLocation( locationGuid ) );
        }

        #endregion
    }
}
