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
using System.Threading.Tasks;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Connection;
using Rock.Model;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks.Connection.ConnectionTypeNavigation;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace Rock.Blocks.Connection
{
    /// <summary>
    /// Displays connection types that the user is authorized to view and provides easy navigation into each type's connection opportunities and requests.
    /// </summary>
    /// <seealso cref="Rock.Blocks.RockBlockType" />

    [DisplayName( "Connection Type Navigation" )]
    [Category( "Connection" )]
    [Description( "Displays connection types that the user is authorized to view and provides easy navigation into each type's connection opportunities and requests." )]
    [SupportedSiteTypes( SiteType.Web )]
    [ContextAware( typeof( Campus ) )]

    #region Block Attributes

    [LinkedPage( "Configuration Page",
        Key = AttributeKey.ConfigurationPage,
        Description = "Select the page that the configuration button should open to create and modify connection types.",
        DefaultValue = Rock.SystemGuid.Page.CONNECTION_TYPES,
        Order = 0,
        IsRequired = true )]

    [LinkedPage( "Opportunities Page",
        Key = AttributeKey.OpportunitiesPage,
        Description = "Select the page that should open to view opportunities when a connection type is selected.",
        DefaultValue = Rock.SystemGuid.Page.CONNECTIONS_OPPORTUNITIES,
        Order = 1,
        IsRequired = true )]

    [LinkedPage( "Connections Hub Page",
        Key = AttributeKey.ConnectionsHubPage,
        Description = "Select the page that the list, board, and grid buttons should open to view the connections hub.",
        DefaultValue = Rock.SystemGuid.Page.CONNECTIONS_HUB,
        Order = 2,
        IsRequired = true )]

    [LinkedPage( "Operational Snapshot Page",
        Key = AttributeKey.OperationalSnapshotPage,
        Description = "Select the page that the snapshot button should open to view the operational snapshot.",
        DefaultValue = Rock.SystemGuid.Page.CONNECTIONS_OPERATIONAL_SNAPSHOT,
        Order = 3,
        IsRequired = true )]

    [LinkedPage( "My Connections Page",
        Key = AttributeKey.MyConnectionsPage,
        Description = "Select the page that the My Connections button should open to view a personal Connections workspace.",
        DefaultValue = Rock.SystemGuid.Page.MY_CONNECTIONS,
        Order = 4,
        IsRequired = true )]

    [LinkedPage( "Celebrations Report Page",
        Key = AttributeKey.CelebrationsReportPage,
        Description = "Select the page that the celebrations button should open to view the celebrations report.",
        Order = 4,
        IsRequired = false )]

    [ConnectionTypesField( "Connection Types",
        Key = AttributeKey.ConnectionTypes,
        Description = "Optional list of connection types to limit the display to (All will be displayed by default).",
        Order = 5,
        IsRequired = false )]

    #endregion Block Attributes

    [Rock.SystemGuid.EntityTypeGuid( "E8C57557-31B7-4846-8F63-36BDDBB88719" )]
    [Rock.SystemGuid.BlockTypeGuid( "23438CBC-105B-4ADB-8B9A-D5DDDCDD7643" )]
    public class ConnectionTypeNavigation : RockBlockType
    {
        #region Keys

        private static class AttributeKey
        {
            public const string ConfigurationPage = "ConfigurationPage";
            public const string OpportunitiesPage = "OpportunitiesPage";
            public const string ConnectionsHubPage = "ConnectionsHubPage";
            public const string OperationalSnapshotPage = "OperationalSnapshotPage";
            public const string MyConnectionsPage = "MyConnectionsPage";
            public const string CelebrationsReportPage = "CelebrationsReportPage";
            public const string ConnectionTypes = "ConnectionTypes";
        }

        private static class NavigationUrlKey
        {
            // Connection Type-level URLs.
            public const string ConfigurationPage = "ConfigurationPage";
            public const string OpportunitiesPage = "OpportunitiesPage";
            public const string ConnectionsHubListViewPage = "ConnectionsHubListViewPage";
            public const string ConnectionsHubBoardViewPage = "ConnectionsHubBoardViewPage";
            public const string ConnectionsHubGridViewPage = "ConnectionsHubGridViewPage";
            public const string OperationalSnapshotPage = "OperationalSnapshotPage";
            public const string CelebrationsReportPage = "CelebrationsReportPage";

            // Connection Opportunity-level URLs.
            public const string OpportunityConnectionsHubListViewPage = "OpportunityConnectionsHubListViewPage";
            public const string OpportunityConnectionsHubBoardViewPage = "OpportunityConnectionsHubBoardViewPage";
            public const string OpportunityConnectionsHubGridViewPage = "OpportunityConnectionsHubGridViewPage";

            // My Connections-level URLs.
            public const string MyConnectionsPage = "MyConnectionsPage";
        }

        private static class PageParameterKey
        {
            public const string ConnectionType = "ConnectionType";
            public const string ConnectionOpportunity = "ConnectionOpportunity";
            public const string Connector = "Connector";
            public const string IsMyConnectionsView = "IsMyConnectionsView";
        }

        private static class PersonPreferenceKey
        {
            public const string TypeVisibility = "type-visibility";
        }

        #endregion Keys

        #region Fields

        private List<ListItemBag> _typeVisibilityItems;

        #endregion Fields

        #region Properties

        /// <summary>
        /// Gets the list of connection type visibility items the individual may select.
        /// </summary>
        private List<ListItemBag> TypeVisibilityItems
        {
            get
            {
                if ( _typeVisibilityItems == null )
                {
                    _typeVisibilityItems = new List<ListItemBag>
                    {
                        TypeVisibility.MyTypes,
                        TypeVisibility.AllTypes
                    };
                }

                return _typeVisibilityItems;
            }
        }

        /// <summary>
        /// Gets the block person preferences.
        /// </summary>
        private PersonPreferenceCollection BlockPersonPreferences => this.GetBlockPersonPreferences();

        /// <summary>
        /// Gets the current person's connection type visibility preference.
        /// </summary>
        private string TypeVisibilityPreference
        {
            get
            {
                var typeVisibility = BlockPersonPreferences
                    .GetValue( PersonPreferenceKey.TypeVisibility );

                if ( typeVisibility.IsNotNullOrWhiteSpace() )
                {
                    return typeVisibility;
                }

                return TypeVisibility.MyTypesValue;
            }
        }

        /// <summary>
        /// Gets whether the current person is authorized to administrate this block.
        /// </summary>
        public bool CanAdministrate => BlockCache.IsAuthorized( Authorization.ADMINISTRATE, GetCurrentPerson() );

        #endregion Properties

        #region RockBlockType Implementation

        /// <inheritdoc/>
        public override async Task<object> GetObsidianBlockInitializationAsync()
        {
            // RequestContext and BlockPersonPreferences both rely on HttpContext.Current,
            // which is unavailable on thread pool threads. Capture needed values here.
            var currentPerson = GetCurrentPerson();
            var authorizedConnectionTypeIds = GetAuthorizedConnectionTypeIds( currentPerson );
            var campusId = RequestContext.GetContextEntity<Campus>()?.Id;
            var typeVisibilityPreference = TypeVisibilityPreference;

            var loadSummariesTask = Task.Run( () =>
            {
                using var rockContext = RockApp.Current.CreateRockContext();
                return LoadConnectionTypeSummaries( rockContext, currentPerson, authorizedConnectionTypeIds, campusId, typeVisibilityPreference );
            } );

            var loadFavoritesTask = Task.Run( () =>
            {
                using var rockContext = RockApp.Current.CreateRockContext();
                return LoadFavoriteOpportunityGroups( rockContext, currentPerson, authorizedConnectionTypeIds );
            } );

            await Task.WhenAll( loadSummariesTask, loadFavoritesTask );

            var box = new ConnectionTypeNavigationInitializationBox
            {
                TypeVisibilityItems = TypeVisibilityItems,
                ShowConfigureConnectionTypesButton = CanAdministrate,
                ConnectionTypeSummaries = loadSummariesTask.Result,
                FavoriteOpportunityGroups = loadFavoritesTask.Result,
                NavigationUrls = GetBoxNavigationUrls()
            };

            return box;
        }

        #endregion RockBlockType Implementation

        #region Block Actions

        /// <summary>
        /// Gets the connection type summaries.
        /// </summary>
        /// <returns>An object containing information about the connection type summaries.</returns>
        [BlockAction]
        public BlockActionResult GetConnectionTypeSummaries()
        {
            var currentPerson = GetCurrentPerson();
            var authorizedConnectionTypeIds = GetAuthorizedConnectionTypeIds( currentPerson );
            var campusId = RequestContext.GetContextEntity<Campus>()?.Id;

            var response = LoadConnectionTypeSummaries( RockContext, currentPerson, authorizedConnectionTypeIds, campusId, TypeVisibilityPreference );

            return ActionOk( response );
        }

        #endregion Block Actions

        #region Private Methods

        /// <summary>
        /// Gets the list of <see cref="ConnectionType"/> identifiers the current person is authorized
        /// to view or edit, optionally filtered by the block's Connection Types attribute.
        /// Results are drawn from the in-memory cache and involve no database queries.
        /// </summary>
        /// <param name="currentPerson">The currently authenticated person.</param>
        /// <returns>A list of authorized <see cref="ConnectionType"/> identifiers.</returns>
        private List<int> GetAuthorizedConnectionTypeIds( Person currentPerson )
        {
            var connectionTypeFilterGuids = GetAttributeValue( AttributeKey.ConnectionTypes )
                .SplitDelimitedValues()
                .AsGuidList();

            return ConnectionTypeCache.All()
                .Where( ct =>
                    ct.IsActive
                    && (
                        !connectionTypeFilterGuids.Any()
                        || connectionTypeFilterGuids.Contains( ct.Guid )
                    )
                    && (
                        ct.IsAuthorized( Authorization.EDIT, currentPerson )
                        || ct.IsAuthorized( Authorization.VIEW, currentPerson )
                    )
                )
                .Select( ct => ct.Id )
                .ToList();
        }

        /// <summary>
        /// Loads <see cref="ConnectionType"/> data from the database and uses this data to build a list of
        /// <see cref="ConnectionTypeSummaryBag"/>s.
        /// </summary>
        /// <param name="rockContext">The Rock context to use for database queries.</param>
        /// <param name="currentPerson">The currently authenticated person.</param>
        /// <param name="authorizedConnectionTypeIds">The pre-computed list of authorized connection type IDs.</param>
        /// <param name="campusId">The optional campus context to filter requests by.</param>
        /// <param name="typeVisibilityPreference">The current person's type visibility preference value.</param>
        /// <returns>A list of <see cref="ConnectionTypeSummaryBag"/>s.</returns>
        private List<ConnectionTypeSummaryBag> LoadConnectionTypeSummaries( RockContext rockContext, Person currentPerson, List<int> authorizedConnectionTypeIds, int? campusId, string typeVisibilityPreference )
        {
            /*
                1/27/2026 - JPH (Discussed with JME and KBH)

                While the Connection Opportunity Select block had a much more complicated approach to data loading and
                security, this block will instead follow Rock's traditional Entity-based security model while displaying
                all connection types the individual is authorized to view [or edit], rather than digging deeper (e.g.,
                into the type's connection opportunities and requests) to make these determinations.

                Reason: Simplify data loading and follow Rock's traditional Entity-based security model.
            */

            if ( !authorizedConnectionTypeIds.Any() )
            {
                return new List<ConnectionTypeSummaryBag>();
            }

            var personId = currentPerson?.Id ?? 0;
            var today = RockDateTime.Today;
            var limitToMyTypes = typeVisibilityPreference == TypeVisibility.MyTypesValue;

            var requestCountsQry = new ConnectionRequestService( rockContext )
                .Queryable()
                .Where( cr =>
                    cr.ConnectionState == ConnectionState.Active
                    && ( !campusId.HasValue || cr.CampusId == campusId.Value )
                    && authorizedConnectionTypeIds.Contains( cr.ConnectionOpportunity.ConnectionTypeId )
                    && (
                        !limitToMyTypes
                        || (
                            cr.ConnectorPersonAliasId.HasValue
                            && cr.ConnectorPersonAlias.PersonId == personId
                        )
                    )
                )
                .GroupBy( cr => cr.ConnectionOpportunity.ConnectionTypeId )
                .Select( g => new
                {
                    ConnectionTypeId = g.Key,
                    ActiveRequestCount = g.Count(), // They're all active because of the filter above.
                    DueSoonRequestCount = g.Count( r =>
                        r.DueSoonDate.HasValue
#if REVIEW_NETFRAMEWORK
                        && DbFunctions.TruncateTime( r.DueSoonDate.Value ) <= today
#else
                        && r.DueSoonDate.Value.Date <= today
#endif
                        && !(
                            r.DueDate.HasValue
#if REVIEW_NETFRAMEWORK
                            && DbFunctions.TruncateTime( r.DueDate.Value ) < today
#else
                            && r.DueDate.Value.Date < today
#endif
                        )
                    ),
                    OverdueRequestCount = g.Count( r =>
                        r.DueDate.HasValue
#if REVIEW_NETFRAMEWORK
                        && DbFunctions.TruncateTime( r.DueDate.Value ) < today
#else
                        && r.DueDate.Value.Date < today
#endif
                    ),
                    UnassignedRequestCount = g.Count( r => !r.ConnectorPersonAliasId.HasValue ),
                    AssignedToYouRequestCount = g.Count( r =>
                        r.ConnectorPersonAliasId.HasValue
                        && r.ConnectorPersonAlias.PersonId == personId
                    )
                } );

            var summaries = new ConnectionTypeService( rockContext )
                .Queryable()
                .Where( ct =>
                    authorizedConnectionTypeIds.Contains( ct.Id )
                    && (
                        !limitToMyTypes
                        || requestCountsQry.Any( a => a.ConnectionTypeId == ct.Id )
                    )
                )
                .GroupJoin(
                    requestCountsQry,
                    ct => ct.Id,
                    counts => counts.ConnectionTypeId,
                    ( ct, counts ) => new
                    {
                        ConnectionType = ct,
                        RequestCounts = counts
                    }
                )
                .SelectMany(
                    x => x.RequestCounts.DefaultIfEmpty(),
                    ( x, counts ) => new ConnectionTypeSummaryBag
                    {
                        Id = x.ConnectionType.Id,
                        IconCssClass = x.ConnectionType.IconCssClass,
                        Name = x.ConnectionType.Name,
                        Description = x.ConnectionType.Description,
                        Order = x.ConnectionType.Order,
                        ActiveRequestCount = counts == null ? 0 : counts.ActiveRequestCount,
                        DueSoonRequestCount = counts == null ? 0 : counts.DueSoonRequestCount,
                        OverdueRequestCount = counts == null ? 0 : counts.OverdueRequestCount,
                        UnassignedRequestCount = counts == null ? 0 : counts.UnassignedRequestCount,
                        AssignedToYouRequestCount = counts == null ? 0 : counts.AssignedToYouRequestCount,
                        EnabledViews = x.ConnectionType.EnabledViews,
                        IsCelebrationEnabled = x.ConnectionType.EnabledFeatures.HasFlag( EnabledFeatureFlags.Celebration )
                    }
                )
                .OrderBy( s => s.Order )
                .ThenBy( s => s.Name )
                .ToList();

            summaries.ForEach( s => s.TranslateIdToIdKey() );

            return summaries;
        }

        /// <summary>
        /// Loads the favorited connection opportunities for the current person, grouped by
        /// connection type. Groups are ordered by connection type order; opportunities within
        /// each group are ordered alphabetically. Only active opportunities belonging to
        /// connection types the current person is authorized to view are included.
        /// </summary>
        /// <param name="rockContext">The Rock context to use for database queries.</param>
        /// <param name="currentPerson">The currently authenticated person.</param>
        /// <param name="authorizedConnectionTypeIds">The pre-computed list of authorized connection type IDs.</param>
        /// <returns>A list of <see cref="ConnectionFavoriteOpportunityGroupBag"/>s.</returns>
        private List<ConnectionFavoriteOpportunityGroupBag> LoadFavoriteOpportunityGroups( RockContext rockContext, Person currentPerson, List<int> authorizedConnectionTypeIds )
        {
            if ( currentPerson == null || !authorizedConnectionTypeIds.Any() )
            {
                return new List<ConnectionFavoriteOpportunityGroupBag>();
            }

            var connectionOpportunityEntityTypeId = EntityTypeCache.Get( Rock.SystemGuid.EntityType.CONNECTION_OPPORTUNITY.AsGuid() )?.Id;

            if ( !connectionOpportunityEntityTypeId.HasValue )
            {
                return new List<ConnectionFavoriteOpportunityGroupBag>();
            }

            var followedOpportunityIdsQry = new FollowingService( rockContext )
                .Queryable()
                .Where( f =>
                    f.EntityTypeId == connectionOpportunityEntityTypeId.Value
                    && f.PersonAlias.PersonId == currentPerson.Id )
                .Select( f => f.EntityId );

            var opportunities = new ConnectionOpportunityService( rockContext )
                .Queryable()
                .Where( o =>
                    o.IsActive
                    && authorizedConnectionTypeIds.Contains( o.ConnectionTypeId )
                    && followedOpportunityIdsQry.Contains( o.Id ) )
                .Select( o => new
                {
                    o.Id,
                    o.Name,
                    o.IconCssClass,
                    o.ConnectionTypeId,
                    ConnectionTypeName = o.ConnectionType.Name,
                    ConnectionTypeOrder = o.ConnectionType.Order
                } )
                .OrderBy( o => o.ConnectionTypeOrder )
                .ThenBy( o => o.ConnectionTypeName )
                .ThenBy( o => o.Name )
                .ToList();

            return opportunities
                .GroupBy( o => new { o.ConnectionTypeId, o.ConnectionTypeName } )
                .Select( g => new ConnectionFavoriteOpportunityGroupBag
                {
                    ConnectionTypeIdKey = g.Key.ConnectionTypeId.AsIdKey(),
                    ConnectionTypeName = g.Key.ConnectionTypeName,
                    Opportunities = g.Select( o => new ConnectionFavoriteOpportunityBag
                    {
                        IdKey = o.Id.AsIdKey(),
                        Name = o.Name,
                        IconCssClass = o.IconCssClass
                    } ).ToList()
                } )
                .ToList();
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            // The list-view and board-view URLs resolve to the same Connections Hub
            // page; they differ only in the SelectedView query parameter that
            // tells the hub which view to open with.
            var hubListViewQueryParams = new Dictionary<string, string>
            {
                [PageParameterKey.ConnectionType] = "((Key))",
                ["SelectedView"] = EnabledViewFlags.List.ToString().ToLower()
            };

            var hubBoardViewQueryParams = new Dictionary<string, string>
            {
                [PageParameterKey.ConnectionType] = "((Key))",
                ["SelectedView"] = EnabledViewFlags.Board.ToString().ToLower()
            };

            var hubGridViewQueryParams = new Dictionary<string, string>
            {
                [PageParameterKey.ConnectionType] = "((Key))",
                ["SelectedView"] = EnabledViewFlags.Grid.ToString().ToLower()
            };

            return new Dictionary<string, string>
            {
                // Connection Type-level URLs.
                [NavigationUrlKey.ConfigurationPage] = this.GetLinkedPageUrl( AttributeKey.ConfigurationPage ),
                [NavigationUrlKey.OpportunitiesPage] = this.GetLinkedPageUrl( AttributeKey.OpportunitiesPage, PageParameterKey.ConnectionType, "((Key))" ),
                [NavigationUrlKey.ConnectionsHubListViewPage] = this.GetLinkedPageUrl( AttributeKey.ConnectionsHubPage, hubListViewQueryParams ),
                [NavigationUrlKey.ConnectionsHubBoardViewPage] = this.GetLinkedPageUrl( AttributeKey.ConnectionsHubPage, hubBoardViewQueryParams ),
                [NavigationUrlKey.ConnectionsHubGridViewPage] = this.GetLinkedPageUrl( AttributeKey.ConnectionsHubPage, hubGridViewQueryParams ),
                [NavigationUrlKey.OperationalSnapshotPage] = this.GetLinkedPageUrl( AttributeKey.OperationalSnapshotPage, PageParameterKey.ConnectionType, "((Key))" ),
                [NavigationUrlKey.CelebrationsReportPage] = this.GetLinkedPageUrl( AttributeKey.CelebrationsReportPage ),

                // Connection Opportunity-level URLs.
                [NavigationUrlKey.OpportunityConnectionsHubListViewPage] = this.GetLinkedPageUrl(
                    AttributeKey.ConnectionsHubPage,
                    new Dictionary<string, string>( hubListViewQueryParams )
                    {
                        [PageParameterKey.ConnectionType] = "((TypeKey))",
                        [PageParameterKey.ConnectionOpportunity] = "((Key))"
                    }
                ),
                [NavigationUrlKey.OpportunityConnectionsHubBoardViewPage] = this.GetLinkedPageUrl(
                    AttributeKey.ConnectionsHubPage,
                    new Dictionary<string, string>( hubBoardViewQueryParams )
                    {
                        [PageParameterKey.ConnectionType] = "((TypeKey))",
                        [PageParameterKey.ConnectionOpportunity] = "((Key))"
                    }
                ),
                [NavigationUrlKey.OpportunityConnectionsHubGridViewPage] = this.GetLinkedPageUrl(
                    AttributeKey.ConnectionsHubPage,
                    new Dictionary<string, string>( hubGridViewQueryParams )
                    {
                        [PageParameterKey.ConnectionType] = "((TypeKey))",
                        [PageParameterKey.ConnectionOpportunity] = "((Key))"
                    }
                ),

                // My Connections-level URLs.
                [NavigationUrlKey.MyConnectionsPage] = this.GetLinkedPageUrl(
                    AttributeKey.MyConnectionsPage,
                    new Dictionary<string, string>
                    {
                        [PageParameterKey.IsMyConnectionsView] = "true",
                        [PageParameterKey.Connector] = GetCurrentPerson()?.IdKey ?? string.Empty
                    }
                )
            };
        }

        #endregion Private Methods

        #region Supporting Classes

        /// <summary>
        /// A POCO to represent available connection type visibility options.
        /// </summary>
        private class TypeVisibility
        {
            public const string MyTypesValue = "my-types";
            public const string AllTypesValue = "all-types";

            private static readonly ListItemBag _myTypes = new ListItemBag { Text = "My Types", Value = MyTypesValue };
            public static ListItemBag MyTypes => _myTypes;

            private static readonly ListItemBag _allTypes = new ListItemBag { Text = "All Types", Value = AllTypesValue };
            public static ListItemBag AllTypes => _allTypes;
        }

        /// <summary>
        /// A POCO to represent a <see cref="ConnectionRequest"/>'s relevant properties needed for aggregation.
        /// </summary>
        private class ConnectionRequestInfo
        {
            /// <summary>
            /// The identifier of the <see cref="ConnectionType"/> to which this request belongs.
            /// </summary>
            public int ConnectionTypeId { get; set; }

            /// <inheritdoc cref="ConnectionRequest.ConnectionState"/>
            public ConnectionState ConnectionState { get; set; }

            /// <inheritdoc cref="ConnectionRequest.ConnectorPersonAliasId"/>
            public int? ConnectorPersonAliasId { get; set; }

            /// <inheritdoc cref="ConnectionRequest.DueDate"/>
            public DateTime? DueDate { get; set; }

            /// <inheritdoc cref="ConnectionRequest.DueSoonDate"/>
            public DateTime? DueSoonDate { get; set; }
        }

        #endregion Supporting Classes
    }
}
