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
using Rock.Enums.Connection;
using Rock.Model;
using Rock.Model.Connection.ConnectionType.Options;
using Rock.Obsidian.UI;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Engagement.ConnectionOperationalSnapshot;
using Rock.ViewModels.Core.Grid;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace Rock.Blocks.Engagement
{
    [DisplayName( "Connection Operational Snapshot" )]
    [Category( "Engagement" )]
    [Description( "Displays analytics and operational metrics for Connection Requests and Connectors." )]
    [SupportedSiteTypes( SiteType.Web )]
    [ContextAware( typeof( Campus ) )]

    #region Block Attributes

    [LinkedPage( "Connections Hub Page",
        Key = AttributeKey.ConnectionsHubPage,
        DefaultValue = SystemGuid.Page.CONNECTIONS_HUB,
        Description = "The page to navigate to if a Connectors grid row is clicked.",
        IsRequired = true,
        Order = 0 )]

    #endregion Block Attributes

    [SystemGuid.EntityTypeGuid( "92236EAD-C18C-4484-9685-6792B51FB7F7" )]
    [SystemGuid.BlockTypeGuid( "B5FAF2A4-8195-4972-AA09-F65615939EA8" )]

    public class ConnectionOperationalSnapshot : RockBlockType
    {
        #region Keys

        private static class AttributeKey
        {
            public const string ConnectionsHubPage = "ConnectionsHubPage";
        }

        private static class PageParameterKey
        {
            public const string ConnectionType = "ConnectionType";
        }

        private static class PreferenceKey
        {
            public const string ConnectionOpportunityFilterTemplate = "ConnectionOpportunityFilter_ForConnectionTypeIdKey_{0}";
            public const string SelectedDateRangeFilter = "SelectedDateRangeFilter";
        }

        private static class NavigationUrlKey
        {
            public const string ConnectionsHub = "ConnectionsHub";
        }

        #endregion Keys

        #region Properties

        private ConnectionType _connectionType = null;
        /// <summary>
        /// Gets the connection type based on the current page parameter.
        /// <para>This entity is used in multiple places in a request, especially on load,
        /// so it is cached in a private variable to avoid multiple queries.</para>
        /// </summary>
        private ConnectionType ConnectionType
        {
            get
            {
                _connectionType ??= ConnectionTypeQuery.FirstOrDefault();

                return _connectionType;
            }
        }

        private IQueryable<ConnectionType> _connectionTypeQuery = null;
        /// <summary>
        /// Gets a queryable that returns the connection type based on the current page parameter.
        /// <para>This is used in cases where we want to further filter or shape the connection type query before executing it,
        /// such as when getting the list of filtered connection opportunities.</para>
        /// </summary>
        private IQueryable<ConnectionType> ConnectionTypeQuery
        {
            get
            {
                if ( _connectionTypeQuery is null )
                {
                    var connectionTypeService = new ConnectionTypeService( RockContext );
                    _connectionTypeQuery = connectionTypeService.GetQueryableByKey( PageParameter( PageParameterKey.ConnectionType ), !RequestContext.Page.Layout.Site.DisablePredictableIds );
                }

                return _connectionTypeQuery;
            }
        }

        private HashSet<int> _selfAssignedOpportunityIds = null;
        /// <summary>
        /// Gets the identifiers of opportunities within the connection type for which the current person is a connector.
        /// Empty unless the connection type has request security enabled.
        /// </summary>
        private HashSet<int> SelfAssignedOpportunityIds
        {
            get
            {
                if ( _selfAssignedOpportunityIds == null )
                {
                    var personId = GetCurrentPerson()?.Id;

                    if ( ConnectionType?.EnableRequestSecurity != true || !personId.HasValue )
                    {
                        _selfAssignedOpportunityIds = new HashSet<int>();
                    }
                    else
                    {
                        var connectionTypeId = ConnectionType.Id;

                        _selfAssignedOpportunityIds = new ConnectionRequestService( RockContext )
                            .Queryable()
                            .Where( cr =>
                                cr.ConnectionOpportunity.ConnectionTypeId == connectionTypeId
                                && cr.ConnectorPersonAlias.PersonId == personId.Value
                            )
                            .Select( cr => cr.ConnectionOpportunityId )
                            .Distinct()
                            .ToHashSet();
                    }
                }

                return _selfAssignedOpportunityIds;
            }
        }

        private bool? _isConnectionTypeViewable = null;
        /// <summary>
        /// Gets a value indicating whether the current person may view the connection
        /// type from the page parameter. This is true when the person has VIEW on the
        /// type or is the connector on a request in a type with request security enabled.
        /// </summary>
        private bool IsConnectionTypeViewable
        {
            get
            {
                if ( !_isConnectionTypeViewable.HasValue )
                {
                    _isConnectionTypeViewable = ConnectionType != null
                        && new ConnectionTypeService( RockContext )
                            .GetViewAuthorizedConnectionTypes( new[] { ConnectionType }, GetCurrentPerson() )
                            .Any();
                }

                return _isConnectionTypeViewable.Value;
            }
        }

        private List<int> _viewAuthorizedOpportunityIds = null;
        /// <summary>
        /// Gets the identifiers of every opportunity (active or not) within the connection
        /// type that the current person may view. Used to limit the metrics and the
        /// Connectors grid to requests the person is allowed to see.
        /// </summary>
        private List<int> ViewAuthorizedOpportunityIds
        {
            get
            {
                if ( _viewAuthorizedOpportunityIds == null )
                {
                    // Load the connection type first so it is tracked by EF and gets
                    // wired up to each opportunity for the inherited security checks.
                    if ( ConnectionType == null )
                    {
                        _viewAuthorizedOpportunityIds = new List<int>();
                    }
                    else
                    {
                        _viewAuthorizedOpportunityIds = ConnectionTypeQuery
                            // Don't add .AsNoTracking() here or the type won't get wired up to the opportunities.
                            .SelectMany( ct => ct.ConnectionOpportunities )
                            .ToList()
                            .Where( CanViewOpportunity )
                            .Select( co => co.Id )
                            .ToList();
                    }
                }

                return _viewAuthorizedOpportunityIds;
            }
        }

        #endregion

        public override object GetObsidianBlockInitialization()
        {
            /*
                11/23/2026 - MSE

                Block VIEW only lets the person open the page. The connection type
                comes from the page parameter, so the person must also be allowed
                to view that type before its name, opportunities or metrics are built.

                Reason: Do not show data for a connection type the person cannot view.
            */
            if ( ConnectionType != null && !IsConnectionTypeViewable )
            {
                return new ListBlockBox<OptionsBag>
                {
                    ErrorMessage = Rock.Constants.EditModeMessage.NotAuthorizedToView( Rock.Model.ConnectionType.FriendlyTypeName )
                };
            }

            var builder = GetGridBuilder();

            var box = new ListBlockBox<OptionsBag>
            {
                Options = GetOptions(),
                GridDefinition = builder.BuildDefinition(),
                NavigationUrls = GetBoxNavigationUrls()
            };

            // Validate the box and return any errors to the client
            // so they can be displayed in the UI and addressed.
            if ( !IsBoxValid( box, out var errorMessage ) )
            {
                // Return an empty box with just the error message if the box is not valid
                // to avoid leaking invalid data that may be displayed incorrectly.
                return new ListBlockBox<OptionsBag>
                {
                    ErrorMessage = errorMessage
                };
            }

            return box;
        }

        #region Block Actions

        [BlockAction]
        public BlockActionResult GetRowData( GetMetricsBag bag )
        {
            if ( !IsConnectionOpportunityAllowed( bag ) )
            {
                return ActionBadRequest( "Connection opportunity not found." );
            }

            var builder = GetGridBuilder();
            var gridDataBag = builder.Build( GetConnectors( bag ) );

            return ActionOk( gridDataBag );
        }

        [BlockAction]
        public BlockActionResult GetMetrics( GetMetricsBag bag )
        {
            if ( !IsConnectionOpportunityAllowed( bag ) )
            {
                return ActionBadRequest( "Connection opportunity not found." );
            }

            var metrics = new MetricsBag
            {
                CompletionMetrics = GetCompletionMetrics( bag ),
                RequestState = GetRequestState( bag ),
                RequestTimeline = GetRequestTimeline( bag )
            };

            return ActionOk( metrics );
        }

        [BlockAction( "GetCompletionMetrics" )]
        public BlockActionResult GetCompletionMetricsBlockAction()
        {
            if ( !IsConnectionTypeViewable )
            {
                return ActionBadRequest( "Connection opportunity not found." );
            }

            var completionMetrics = GetCompletionMetrics();
            return ActionOk( completionMetrics );
        }

        /// <summary>
        /// Creates an entity set for the subset of selected rows in the grid.
        /// </summary>
        /// <remarks>
        /// This block derives from <see cref="RockBlockType"/> rather than
        /// <see cref="RockListBlockType{T}"/>, so it does not inherit the standard
        /// entity-set action. It is provided here so grid actions such as Launch
        /// Workflow and Merge Template can operate on the selected rows.
        /// </remarks>
        /// <param name="entitySet">The bag that describes the entity set to create.</param>
        /// <returns>An action result that contains the identifier of the entity set.</returns>
        [BlockAction]
        public BlockActionResult CreateGridEntitySet( GridEntitySetBag entitySet )
        {
            if ( entitySet == null )
            {
                return ActionBadRequest( "No entity set data was provided." );
            }

            /*
                12/02/2026 - MSE

                An entity set built from posted keys lets the person read those people in other
                blocks. Limit the keys to the connectors this grid shows the person.

                Reason: Prevent creating an entity set of people the person may not view.
            */
            var allowedEntityKeys = entitySet.EntityTypeKey.IsNotNullOrWhiteSpace()
                ? GetAuthorizedConnectorEntityKeys()
                : null;
            var rockEntitySet = GridHelper.CreateEntitySet( entitySet, allowedEntityKeys );

            if ( rockEntitySet == null )
            {
                return ActionBadRequest( "No entities were found to create the set." );
            }

            return ActionOk( rockEntitySet.Id.ToString() );
        }

        #endregion Block Actions

        #region Private Methods

        /// <summary>
        /// Determines whether the connection opportunity filter posted in the bag
        /// is one the current person was offered when the block was initialized.
        /// This keeps the block actions from returning connector and metric data
        /// for opportunities that <see cref="GetConnectionOpportunities"/> filters
        /// out of the opportunity picker.
        /// </summary>
        /// <param name="bag">The bag that contains the posted filter values.</param>
        /// <returns><c>true</c> if the connection type is viewable and no opportunity was posted or the posted opportunity is allowed; otherwise <c>false</c>.</returns>
        private bool IsConnectionOpportunityAllowed( GetMetricsBag bag )
        {
            // Every action re-checks the connection type from the page parameter,
            // independent of what the block returned on initialization.
            if ( !IsConnectionTypeViewable )
            {
                return false;
            }

            var connectionOpportunityGuid = bag?.ConnectionOpportunityGuid;

            // No opportunity filter means the data for every opportunity in the
            // type that the person can view, which is what the block shows on
            // initialization.
            if ( !connectionOpportunityGuid.HasValue )
            {
                return true;
            }

            var connectionOpportunityGuidText = connectionOpportunityGuid.Value.ToString();

            return GetConnectionOpportunities()
                .Any( co => co.Value.Equals( connectionOpportunityGuidText, StringComparison.OrdinalIgnoreCase ) );
        }

        /// <summary>
        /// Determines whether the specified box is valid and provides an error message if it is not.
        /// </summary>
        /// <param name="box">The box to validate. Must not be null.</param>
        /// <param name="errorMessage">When this method returns, contains an error message describing why the box is invalid; otherwise, null if
        /// the box is valid.</param>
        /// <returns>true if the box is valid; otherwise, false.</returns>
        private bool IsBoxValid( ListBlockBox<OptionsBag> box, out string errorMessage )
        {
            errorMessage = null;

            if ( box.Options.ConnectionTypeIdKey.IsNullOrWhiteSpace() )
            {
                errorMessage = "The Connection Type page parameter is missing.";
                return false;
            }

            if ( !box.NavigationUrls.TryGetValue( NavigationUrlKey.ConnectionsHub, out var connectionTypeUrl )
                 || connectionTypeUrl.IsNullOrWhiteSpace() )
            {
                if ( this.BlockCache.IsAuthorized( Authorization.ADMINISTRATE, GetCurrentPerson() ) )
                {
                    errorMessage = "The block is not configured correctly. Please select a Connections Hub Page in the block settings.";
                }
                else
                {
                    errorMessage = "The block is not configured correctly. Please contact an administrator.";
                }

                return false;
            }

            return true;
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            return new Dictionary<string, string>
            {
                {
                    // Setup the partial navigation URL that is used when
                    // a connector is clicked in the Connectors grid.
                    // The ConnectionType from this current page will be
                    // passed, and the Connector's ID Key "((Key))" will be
                    // replaced with the idKey of the selected grid row.
                    NavigationUrlKey.ConnectionsHub,
                    this.GetLinkedPageUrl(
                        AttributeKey.ConnectionsHubPage,
                        new Dictionary<string, string>
                        {
                            { "ConnectionType", ConnectionType?.IdKey },
                            { "Connector", "((Key))" },
                            { "ConnectionOpportunity", "((ConnectionOpportunityKey))" },
                            { "SelectedView", EnabledViewFlags.List.ToString().ToLower() }
                        }
                    )
                }
            };
        }

        /// <summary>
        /// Creates and returns a new instance of the options bag containing the current configuration values.
        /// </summary>
        /// <returns>An <see cref="OptionsBag"/> object populated with the current completion metrics, filters, request state,
        /// and request timeline.</returns>
        private OptionsBag GetOptions()
        {
            return new OptionsBag
            {
                ConnectionTypeIdKey = ConnectionType?.IdKey,
                ConnectionTypeName = ConnectionType?.Name,
                ConnectionOpportunities = GetConnectionOpportunities(),
                CompletionMetrics = GetCompletionMetrics(),
                Filters = GetFilters(),
                IsFutureFollowUpEnabled = ConnectionType?.EnableFutureFollowup == true,
                RequestState = GetRequestState(),
                RequestTimeline = GetRequestTimeline(),
            };
        }

        /// <summary>
        /// Determines whether the current person may view the connection opportunity.
        /// This is the one rule used by the opportunity picker, the metrics and the
        /// Connectors grid.
        /// </summary>
        /// <param name="connectionOpportunity">The connection opportunity, loaded with its connection type tracked.</param>
        /// <returns><c>true</c> if the person has VIEW or EDIT on the opportunity or is a connector in it on a type with request security; otherwise <c>false</c>.</returns>
        private bool CanViewOpportunity( ConnectionOpportunity connectionOpportunity )
        {
            var currentPerson = GetCurrentPerson();

            return connectionOpportunity.IsAuthorized( Authorization.VIEW, currentPerson )
                || connectionOpportunity.IsAuthorized( Authorization.EDIT, currentPerson )
                || SelfAssignedOpportunityIds.Contains( connectionOpportunity.Id );
        }

        private List<IdKeyListItemBag> GetConnectionOpportunities()
        {
            // Ensure the connection type is tracked by EF so it'll get wired up
            // to each opportunity for the inherited security checks below.
            if ( ConnectionType == null )
            {
                return new List<IdKeyListItemBag>();
            }

            return ConnectionTypeQuery
                // Don't add .AsNoTracking() here or the type won't get wired up to the opportunities.
                .SelectMany( ct => ct.ConnectionOpportunities )
                .Where( co => co.IsActive )
                .OrderBy( co => co.Order )
                .ThenBy( co => co.PublicName )
                .ToList()
                // Only include opportunities that the current person is authorized to view.
                .Where( CanViewOpportunity )
                .Select( co => new IdKeyListItemBag
                {
                    // Use IdKeys instead of guid so they can be used as page parameters when navigating to the Connections Hub
                    // instead of having to IdKeys by Guid later.
                    Value = co.Guid.ToString(),
                    Text = co.PublicName,
                    IdKey = co.IdKey
                } )
                .ToList();
        }

        private CompletionMetricsBag GetCompletionMetrics( GetMetricsBag bag = null )
        {
            var blockPersonPreferences = GetBlockPersonPreferences();
            var lastNDays = blockPersonPreferences.GetValue( PreferenceKey.SelectedDateRangeFilter ).AsIntegerOrNull() ?? 7;
            var connectionOpportunityGuid = bag?.ConnectionOpportunityGuid;

            var connectionTypeService = new ConnectionTypeService( RockContext );
            var completionMetricsComparison = connectionTypeService
                .GetConnectionRequestCompletionMetricsComparison(
                    ConnectionTypeQuery,
                    RockDateTime.Today.AddDays( -lastNDays ),
                    RockDateTime.Today,
                    new ConnectionRequestCompletionMetricsQueryOptions
                    {
                        CampusGuid = RequestContext.GetContextEntity<Campus>()?.Guid,
                        ConnectionOpportunityGuid = connectionOpportunityGuid,
                        ConnectionOpportunityIds = ViewAuthorizedOpportunityIds
                    } )
                .Select( c => new CompletionMetricsBag
                {
                    AverageCompletionDays = c.Current.AverageCompletionDays,
                    AverageCompletionDaysDelta = c.AverageCompletionDaysDelta,

                    RequestsCompletedCount = c.Current.RequestsCompletedCount,
                    RequestsCompletedCountDelta = c.RequestsCompletedCountDelta,

                    AverageResponsivenessDays = c.Current.AverageResponsivenessDays,
                    AverageResponsivenessDaysDelta = c.AverageResponsivenessDaysDelta,

                    TimelinessPercent = c.Current.TimelinessPercent,
                    TimelinessPercentDelta = c.TimelinessPercentDelta
                } )
                .FirstOrDefault();

            return completionMetricsComparison;
        }

        private FiltersBag GetFilters()
        {
            var blockPersonPreferences = GetBlockPersonPreferences();
            var lastNDays = blockPersonPreferences.GetValue( PreferenceKey.SelectedDateRangeFilter ).AsIntegerOrNull() ?? 7;

            return new FiltersBag
            {
                DateRanges = new List<ListItemBag>
                    {
                        new ListItemBag { Value = "7", Text = "Last 7 Days" },
                        new ListItemBag { Value = "28", Text = "Last 28 Days" },
                    },
                DefaultDateRangeValue = lastNDays.ToString()
            };
        }

        private RequestStateBag GetRequestState( GetMetricsBag bag = null )
        {
            var connectionTypeService = new ConnectionTypeService( RockContext );
            var connectionStatusService = new ConnectionStatusService( RockContext );
            var connectionOpportunityGuid = bag?.ConnectionOpportunityGuid;

            var connectionRequestHealthSnapshot = connectionTypeService
                .GetConnectionRequestHealthSnapshot(
                    ConnectionTypeQuery,
                    new ConnectionRequestHealthSnapshotQueryOptions
                    {
                        CampusGuid = RequestContext.GetContextEntity<Campus>()?.Guid,
                        ConnectionOpportunityGuid = connectionOpportunityGuid,
                        ConnectionOpportunityIds = ViewAuthorizedOpportunityIds
                    }
                )
                .FirstOrDefault();

            var connectionRequestStatusDistributions = connectionTypeService
                .GetConnectionRequestStatusDistributions(
                    ConnectionTypeQuery,
                    new ConnectionRequestStatusDistributionQueryOptions
                    {
                        CampusGuid = RequestContext.GetContextEntity<Campus>()?.Guid,
                        ConnectionOpportunityGuid = connectionOpportunityGuid,
                        ConnectionOpportunityIds = ViewAuthorizedOpportunityIds
                    }
                )
                .Select( sd => new RequestStatusCountBag
                {
                    Status = sd.Status,
                    Color = sd.Color,
                    Count = sd.Count
                } )
                .ToList();

            return new RequestStateBag
            {
                ByStatus = connectionRequestStatusDistributions,

                TotalActive = connectionRequestHealthSnapshot?.ActiveCount ?? 0,
                TotalUnassigned = connectionRequestHealthSnapshot?.UnassignedCount ?? 0,
                TotalDueSoon = connectionRequestHealthSnapshot?.DueSoonCount ?? 0,
                TotalOverdue = connectionRequestHealthSnapshot?.OverdueCount ?? 0,
                TotalOnTrack = connectionRequestHealthSnapshot?.OnTrackCount ?? 0
            };
        }

        private RequestTimelineBag GetRequestTimeline( GetMetricsBag bag = null )
        {
            var connectionOpportunityGuid = bag?.ConnectionOpportunityGuid;

            var connectionTypeService = new ConnectionTypeService( RockContext );
            var upcomingFollowUps = connectionTypeService
                .GetConnectionRequestUpcomingFollowUpWindows(
                    ConnectionTypeQuery,
                    new ConnectionRequestUpcomingFollowUpWindowQueryOptions
                    {
                        CampusGuid = RequestContext.GetContextEntity<Campus>()?.Guid,
                        ConnectionOpportunityGuid = connectionOpportunityGuid,
                        ConnectionOpportunityIds = ViewAuthorizedOpportunityIds
                    }
                )
                .Select( w => new UpcomingFollowUpBag
                {
                    DaysAhead = w.EndOffsetDays,
                    Count = w.Count
                } )
                .ToList();

            return new RequestTimelineBag
            {
                UpcomingFollowUps = upcomingFollowUps
            };
        }

        /// <summary>
        /// Gets the entity keys of the rows the Connectors grid shows the current person.
        /// </summary>
        /// <returns>The keys an entity set may hold.</returns>
        private GridEntityKeys GetAuthorizedConnectorEntityKeys()
        {
            var keys = new GridEntityKeys();

            /*
                12/02/2026 - MSE

                The grid posts its selection as PersonAlias (connectionOperationalSnapshot.obs),
                and each row's IdKey is the connector's primary PersonAlias key (GetConnectors),
                so the row keys are typed to PersonAlias. Untyped keys are accepted for every
                entity type, and IdKeys are not tied to a type, so a row's key posted with
                another entity type would add that type's record with the same Id to the set.
                The Person field keys are added as Person keys by AddGridEntityKeys.

                Reason: Do not let a connector's key select a record of another entity type.
            */
            var keyOptions = new GridEntityKeyOptions
            {
                EntityTypeId = EntityTypeCache.Get<PersonAlias>().Id
            };

            GridHelper.AddGridEntityKeys( keys, GetGridBuilder().Build( GetConnectors() ), keyOptions );

            return keys;
        }

        private GridBuilder<ConnectorBag> GetGridBuilder()
        {
            return new GridBuilder<ConnectorBag>()
                .WithBlock( this )
                .AddField( nameof( ConnectorBag.IdKey ).ToCamelCase(), row => row.IdKey )

                // Don't use AddPersonField here because we want to hijack the connection status field to show campus name instead.
                .AddField( nameof( ConnectorBag.Person ).ToCamelCase(), row => row.Person )

                .AddField( nameof( ConnectorBag.ActiveRequestCount ).ToCamelCase(), row => row.ActiveRequestCount )
                .AddField( nameof( ConnectorBag.OverdueRequestCount ).ToCamelCase(), row => row.OverdueRequestCount )

                // These 2 are not actually grid columns.
                // They will be displayed as a custom column that will display metrics stacked vertically in a single row.
                .AddField( nameof( ConnectorBag.CompletedRequestCount ).ToCamelCase(), row => row.CompletedRequestCount )
                .AddField( nameof( ConnectorBag.AverageCompletionDays ).ToCamelCase(), row => row.AverageCompletionDays );
        }

        private List<ConnectorBag> GetConnectors( GetMetricsBag bag = null )
        {
            var today = RockDateTime.Today;
            var twentyEightDaysAgo = today.AddDays( -28 );
            var campusGuid = RequestContext.GetContextEntity<Campus>()?.Guid;
            var connectionOpportunityGuid = bag?.ConnectionOpportunityGuid;

            // Only count requests in opportunities the person can view. Use a
            // local list so EF can translate it to SQL.
            var viewableOpportunityIds = ViewAuthorizedOpportunityIds;

            // 1. Aggregate metrics per connector in SQL
            var metrics = ConnectionTypeQuery
                .SelectMany( ct => ct.ConnectionOpportunities
                    .Where( co => viewableOpportunityIds.Contains( co.Id )
                        && ( !connectionOpportunityGuid.HasValue || co.Guid == connectionOpportunityGuid.Value ) )
                    .SelectMany( co => co.ConnectionRequests )
                )
                .Where( cr =>
                    cr.ConnectionState == ConnectionState.Active
                    || cr.ConnectionState == ConnectionState.Connected
                    || cr.ConnectionState == ConnectionState.FutureFollowUp )
                .Where( cr => cr.ConnectorPersonAliasId.HasValue )
                .Where( cr => !campusGuid.HasValue
                    || cr.Campus.Guid == campusGuid.Value )
                .GroupBy( cr => cr.ConnectorPersonAlias.PersonId )
                .Select( crGrouping => new
                {
                    PersonId = crGrouping.Key,

                    // The total number of Connection Requests for this connector
                    // that are currently in the active state.
                    ActiveRequestCount = crGrouping.Count( cr =>
                        cr.ConnectionState == ConnectionState.Active ),

                    // The total number of Connection Requests for this connector
                    // that are overdue and still need to be connected.
                    OverdueRequestCount = crGrouping.Count( cr =>
                        cr.ConnectionState != ConnectionState.Connected
                        && cr.ConnectionState != ConnectionState.Inactive
                        && cr.DueDate.HasValue
#if REVIEW_NETFRAMEWORK
                        && DbFunctions.TruncateTime( cr.DueDate.Value ) < today ),
#else
                        && cr.DueDate.Value.Date < today ),
#endif

                    // The total number of Connection Requests for this connector
                    // that have been connected in the last 28 days.
                    CompletedRequestCount = crGrouping.Count( cr =>
                        cr.ConnectionState == ConnectionState.Connected
                        && cr.ConnectedDateTime >= twentyEightDaysAgo ),

                    // The average number of days it takes this connector
                    // to connect its Connection Requests created in the last 28 days.
                    AverageCompletionDays = crGrouping
                        .Where( cr =>
                            cr.ConnectionState == ConnectionState.Connected
                            && cr.ConnectedDateTime.HasValue
                            && cr.CreatedDateTime.HasValue
                            && cr.CreatedDateTime.Value >= twentyEightDaysAgo )
#if REVIEW_NETFRAMEWORK
                        .Average( cr => ( decimal? ) DbFunctions.DiffDays(
#else
                        .Average( cr => ( decimal? ) EF.Functions.DateDiffDay(
#endif
                            cr.CreatedDateTime.Value,
                            cr.ConnectedDateTime.Value ) )
                } )
                // Include connectors who currently have active requests as well as those
                // who have connected at least one request in the last 28 days. This ensures
                // that quick-moving connectors who have recently completed work are still
                // represented in the grid even when they have no remaining active requests.
                .Where( m => m.ActiveRequestCount > 0 || m.CompletedRequestCount > 0 )
                .ToList();

            if ( !metrics.Any() )
            {
                return new List<ConnectorBag>();
            }

            // 2. Load all people in one query
            var personIds = metrics.Select( m => m.PersonId ).Distinct().ToList();

            var people = new PersonService( RockContext )
                .Queryable()
                .Include( p => p.PrimaryCampus ) // This is needed to get the primary campus of the connector person to display under their name.
                .Where( p => personIds.Contains( p.Id ) )
                .AsNoTracking()
                .ToDictionary( p => p.Id );

            // 3. Compose ConnectorBags in memory
            var connectors = metrics
                .Where( m => people.ContainsKey( m.PersonId ) )
                .Select( m =>
                {
                    var person = people[m.PersonId];

                    /*
                        12/02/2026 - MSE

                        The grid posts the selected row keys as PersonAlias keys, so the row key
                        is the connector's primary alias key. A Person Id read as a PersonAlias Id
                        can name another person. The Person field keeps the Person key, which the
                        grid uses to open the Connections Hub.

                        Reason: Make a selection of connectors hold those connectors' aliases.
                    */
                    return new ConnectorBag
                    {
                        IdKey = person.PrimaryAliasId.HasValue
                            ? IdHasher.Instance.GetHash( person.PrimaryAliasId.Value )
                            : null,

                        Person = new PersonFieldBag
                        {
                            IdKey = person.IdKey,
                            // Hijack the connection status text to display campus name
                            ConnectionStatus = person.GetCampus()?.Name,
                            LastName = person.LastName,
                            NickName = person.NickName,
                            PhotoUrl = person.PhotoUrl
                        },
                        ActiveRequestCount = m.ActiveRequestCount,
                        OverdueRequestCount = m.OverdueRequestCount,
                        CompletedRequestCount = m.CompletedRequestCount,
                        AverageCompletionDays = m.AverageCompletionDays ?? 0m
                    };
                } )
                .OrderByDescending( c => c.OverdueRequestCount )
                .ThenBy( c => c.Person.NickName )
                .ThenBy( c => c.Person.LastName )
                .ToList();

            return connectors;
        }

        #endregion Private Methods
    }
}
