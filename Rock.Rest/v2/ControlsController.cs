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
using System.Collections.Specialized;
using System.Data.Entity;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

#if REVIEW_NET
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
#endif

using Rock.Attribute;
using Rock.Badge;
using Rock.ClientService.Core.Category;
using Rock.ClientService.Core.Category.Options;
using Rock.Communication;
using Rock.Configuration;
using Rock.Constants;
using Rock.Data;
using Rock.Enums.Cms;
using Rock.Enums.Communication;
using Rock.Enums.Controls;
using Rock.Extension;
using Rock.Field;
using Rock.Field.Types;
using Rock.Financial;
using Rock.Lava;
using Rock.Media;
using Rock.Model;
using Rock.Reporting;
#if REVIEW_NETFRAMEWORK
using Rock.Rest.Controllers;
#endif
using Rock.Rest.Filters;
using Rock.Security;
using Rock.Security.SecurityGrantRules;
using Rock.Storage;
using Rock.Storage.AssetStorage;
using Rock.SystemKey;
using Rock.Utility;
using Rock.Utility.CaptchaApi;
using Rock.ViewModels.Blocks.Core.SmartSearch;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Crm;
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Web.Cache.Entities;
using Rock.Web.UI.Controls;
using Rock.Workflow;

using Authorization = Rock.Security.Authorization;

#if NETFRAMEWORK
using FromBodyAttribute = System.Web.Http.FromBodyAttribute;
using FromUriAttribute = System.Web.Http.FromUriAttribute;
using HttpGetAttribute = System.Web.Http.HttpGetAttribute;
using HttpPostAttribute = System.Web.Http.HttpPostAttribute;
using IActionResult = System.Web.Http.IHttpActionResult;
using RouteAttribute = System.Web.Http.RouteAttribute;
using RoutePrefixAttribute = System.Web.Http.RoutePrefixAttribute;
#else
using RoutePrefixAttribute = Microsoft.AspNetCore.Mvc.RouteAttribute;
#endif

namespace Rock.Rest.v2
{
    /// <summary>
    /// Provides API endpoints for the Controls controller.
    /// </summary>
    [RoutePrefix( "api/v2/controls" )]
    [Rock.SystemGuid.RestControllerGuid( "815B51F0-B552-47FD-8915-C653EEDD5B67" )]
    public class ControlsController : ApiControllerBase
    {
        #region Account Picker

        /// <summary>
        /// Gets the accounts that can be displayed in the account picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent the accounts.</returns>
        [HttpPost]
        [Route( "AccountPickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "5052e4a9-8cc3-4937-a2d3-9cfec07ed070" )]
        public IActionResult AccountPickerGetChildren( [FromBody] AccountPickerGetChildrenOptionsBag options )
        {
            if ( options == null )
            {
                return BadRequest();
            }

            var isPublicView = IsAccountPickerPublicView();

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return Ok( AccountPickerGetChildrenData( options, isPublicView, rockContext ) );
            }
        }

        /// <summary>
        /// Gets the accounts that can be displayed in the account picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <param name="isPublicView">If <c>true</c> then only the public view of the accounts is returned.</param>
        /// <param name="rockContext">DB context.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent the accounts.</returns>
        private List<TreeItemBag> AccountPickerGetChildrenData( AccountPickerGetChildrenOptionsBag options, bool isPublicView, RockContext rockContext )
        {
            var financialAccountService = new FinancialAccountService( rockContext );
            var includeInactive = options.IncludeInactive && !isPublicView;

            IQueryable<FinancialAccount> qry;

            if ( options.ParentGuid == Guid.Empty )
            {
                if ( isPublicView )
                {
                    // A public account whose parent is not part of the public
                    // view is shown at the top level, otherwise it could
                    // never be selected.
                    qry = financialAccountService.Queryable().AsNoTracking()
                        .Where( f => f.ParentAccountId.HasValue == false
                            || f.ParentAccount.IsPublic != true
                            || f.ParentAccount.IsActive == false );
                }
                else
                {
                    qry = financialAccountService.Queryable().AsNoTracking()
                        .Where( f => f.ParentAccountId.HasValue == false );
                }
            }
            else
            {
                if ( isPublicView )
                {
                    var parentAccount = FinancialAccountCache.Get( options.ParentGuid );

                    if ( parentAccount == null || !IsAccountInPublicView( parentAccount.IsPublic, parentAccount.IsActive ) )
                    {
                        return new List<TreeItemBag>();
                    }
                }

                qry = financialAccountService.Queryable().AsNoTracking()
                    .Where( f => f.ParentAccount != null && f.ParentAccount.Guid == options.ParentGuid );
            }

            qry = FilterAccountPickerQuery( qry, isPublicView, includeInactive );

            var accountList = OrderAccountPickerResults( qry, isPublicView );

            var accountTreeViewItems = accountList
                .Select( a => new TreeItemBag
                {
                    Value = a.Guid.ToString(),
                    Text = GetAccountPickerText( a.Name, a.PublicName, options.DisplayPublicName, isPublicView ),
                    IsActive = a.IsActive,
                    IconCssClass = "ti ti-file"
                } ).ToList();

            var resultIds = accountList.Select( f => f.Id ).ToList();

            if ( options.LoadFullTree )
            {
                foreach ( var accountTreeViewItem in accountTreeViewItems )
                {
                    var newOptions = new AccountPickerGetChildrenOptionsBag
                    {
                        DisplayPublicName = options.DisplayPublicName,
                        IncludeInactive = options.IncludeInactive,
                        LoadFullTree = options.LoadFullTree,
                        ParentGuid = new Guid( accountTreeViewItem.Value ),
                        SecurityGrantToken = options.SecurityGrantToken
                    };
                    accountTreeViewItem.Children = AccountPickerGetChildrenData( newOptions, isPublicView, rockContext );
                    int childrenCount = accountTreeViewItem.Children.Count;

                    accountTreeViewItem.HasChildren = childrenCount > 0;
                    accountTreeViewItem.IsFolder = accountTreeViewItem.HasChildren;
                    accountTreeViewItem.ChildCount = childrenCount;

                    if ( !accountTreeViewItem.HasChildren )
                    {
                        accountTreeViewItem.Children = null;
                    }
                }
            }
            else
            {
                var childQry = financialAccountService.Queryable().AsNoTracking()
                    .Where( f =>
                    f.ParentAccountId.HasValue && resultIds.Contains( f.ParentAccountId.Value )
                    );

                childQry = FilterAccountPickerQuery( childQry, isPublicView, includeInactive );

                var childrenList = childQry.Select( f => f.ParentAccount.Guid.ToString() )
                    .ToList();

                foreach ( var accountTreeViewItem in accountTreeViewItems )
                {
                    int childrenCount = 0;
                    childrenCount = ( childrenList?.Count( v => v == accountTreeViewItem.Value ) ).GetValueOrDefault( 0 );

                    accountTreeViewItem.HasChildren = childrenCount > 0;
                    accountTreeViewItem.IsFolder = childrenCount > 0;

                    if ( accountTreeViewItem.HasChildren )
                    {
                        accountTreeViewItem.ChildCount = childrenCount;
                    }
                }
            }

            return accountTreeViewItems;
        }

        /// <summary>
        /// Gets the accounts that can be displayed in the account picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A collection of unique identifiers that represent the parent accounts.</returns>
        [HttpPost]
        [Route( "AccountPickerGetParentGuids" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( HashSet<Guid> ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "007512c6-0147-4683-a3fe-3fdd1da275c2" )]
        public IActionResult AccountPickerGetParentGuids( [FromBody] AccountPickerGetParentGuidsOptionsBag options )
        {
            if ( options?.Guids == null )
            {
                return BadRequest();
            }

            var isPublicView = IsAccountPickerPublicView();
            var results = new HashSet<Guid>();

            foreach ( var guid in options.Guids )
            {
                var account = FinancialAccountCache.Get( guid );

                if ( account == null )
                {
                    continue;
                }

                IEnumerable<FinancialAccountCache> ancestors = account.GetAncestorFinancialAccounts();

                if ( isPublicView )
                {
                    if ( !IsAccountInPublicView( account.IsPublic, account.IsActive ) )
                    {
                        continue;
                    }

                    // Only include the ancestors that are part of the path
                    // shown in the public view. The path stops at the first
                    // ancestor that is not in the public view.
                    ancestors = ancestors.TakeWhile( a => IsAccountInPublicView( a.IsPublic, a.IsActive ) );
                }

                foreach ( var resultGuid in ancestors.Reverse().Select( a => a.Guid ) )
                {
                    results.Add( resultGuid );
                }
            }

            return Ok( results );
        }

        /// <summary>
        /// Gets the accounts that match the given search terms.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the accounts that match the search.</returns>
        [HttpPost]
        [Route( "AccountPickerGetSearchedAccounts" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "69fd94cc-f049-4cee-85d1-13e573e30586" )]
        public IActionResult AccountPickerGetSearchedAccounts( [FromBody] AccountPickerGetSearchedAccountsOptionsBag options )
        {
            IQueryable<FinancialAccount> qry;

            if ( options == null || options.SearchTerm.IsNullOrWhiteSpace() )
            {
                return BadRequest( "Search Term is required" );
            }

            var isPublicView = IsAccountPickerPublicView();
            var includeInactive = options.IncludeInactive && !isPublicView;

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var financialAccountService = new FinancialAccountService( rockContext );

                if ( isPublicView )
                {
                    // Only match on the text that is displayed in the public
                    // view, so the search can't be used to discover internal
                    // names or GL codes.
                    var searchTerm = options.SearchTerm;

                    qry = financialAccountService.Queryable()
                        .Where( f => ( f.PublicName != null && f.PublicName.Trim() != string.Empty && f.PublicName.Contains( searchTerm ) )
                            || ( ( f.PublicName == null || f.PublicName.Trim() == string.Empty ) && f.Name != null && f.Name.Contains( searchTerm ) ) );
                }
                else
                {
                    qry = financialAccountService.GetAccountsBySearchTerm( options.SearchTerm );
                }

                qry = FilterAccountPickerQuery( qry, isPublicView, includeInactive );

                var accountList = OrderAccountPickerResults( qry, isPublicView )
                    .Select( a => new ListItemBag
                    {
                        Value = a.Guid.ToString(),
                        Text = GetAccountPickerText( a.Name, a.PublicName, options.DisplayPublicName, isPublicView )
                            + ( !isPublicView && a.GlCode.IsNotNullOrWhiteSpace() ? $" ({a.GlCode})" : "" ),
                        Category = GetAccountPickerHierarchy( a, isPublicView, financialAccountService )
                    } )
                    .ToList();

                return Ok( accountList );
            }
        }

        /// <summary>
        /// Gets the full account information of the selected accounts for the "preview" view
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the selected accounts.</returns>
        [HttpPost]
        [Route( "AccountPickerGetPreviewItems" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "b080e9d6-207a-412d-acf5-d811fdec30a3" )]
        public IActionResult AccountPickerGetPreviewItems( [FromBody] AccountPickerGetPreviewItemsOptionsBag options )
        {
            IQueryable<FinancialAccount> qry;

            if ( options?.SelectedGuids == null || options.SelectedGuids.Count == 0 )
            {
                return Ok( new List<ListItemBag>() );
            }

            var isPublicView = IsAccountPickerPublicView();

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var financialAccountService = new FinancialAccountService( rockContext );
                qry = financialAccountService.Queryable().AsNoTracking()
                    .Where( f => options.SelectedGuids.Contains( f.Guid ) );

                // Selected accounts are shown even if they have since become
                // inactive, the same as before.
                qry = FilterAccountPickerQuery( qry, isPublicView, true );

                var accountList = OrderAccountPickerResults( qry, isPublicView )
                    .Select( a => new ListItemBag
                    {
                        Value = a.Guid.ToString(),
                        Text = GetAccountPickerText( a.Name, a.PublicName, options.DisplayPublicName, isPublicView ),
                        Category = GetAccountPickerHierarchy( a, isPublicView, financialAccountService )
                    } )
                    .ToList();

                return Ok( accountList );
            }
        }

        /// <summary>
        /// Gets whether or not to allow account picker to Select All based on how many accounts exist
        /// </summary>
        /// <returns>A boolean value indicating if there are few enough accounts</returns>
        [HttpPost]
        [Route( "AccountPickerGetAllowSelectAll" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( bool ) )]
        [Rock.SystemGuid.RestActionGuid( "4a13b6ea-3031-48c2-9cdb-be183ccad9a2" )]
        public IActionResult AccountPickerGetAllowSelectAll()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var financialAccountService = new FinancialAccountService( rockContext );
                var count = FilterAccountPickerQuery( financialAccountService.Queryable(), IsAccountPickerPublicView(), true ).Count();

                return Ok( count < 1500 );
            }
        }

        /// <summary>
        /// Determines if the current request should only see the public view
        /// of the account picker. People with the REST action permission, or
        /// with permission to view financial accounts (such as the finance
        /// security roles), see all accounts.
        /// </summary>
        /// <returns><c>true</c> if only the public view should be returned; otherwise <c>false</c>.</returns>
        private bool IsAccountPickerPublicView()
        {
            if ( IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ ) )
            {
                return false;
            }

            var currentPerson = RockRequestContext.CurrentPerson;

            // Check the financial account entity type security, which only
            // allows the finance security roles to view accounts by default.
            // If those rules are changed then the account picker follows
            // whatever the site has configured for viewing accounts.
            if ( currentPerson != null && new FinancialAccount().IsAuthorized( Security.Authorization.VIEW, currentPerson ) )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Orders the accounts for the account picker. The public view is
        /// ordered by the text that is displayed so the order does not reveal
        /// anything about the internal account names.
        /// </summary>
        /// <param name="qry">The account query.</param>
        /// <param name="isPublicView">If <c>true</c> then only the public view of the accounts is returned.</param>
        /// <returns>The ordered list of accounts.</returns>
        private static List<FinancialAccount> OrderAccountPickerResults( IQueryable<FinancialAccount> qry, bool isPublicView )
        {
            if ( !isPublicView )
            {
                return qry
                    .OrderBy( f => f.Order )
                    .ThenBy( f => f.Name )
                    .ToList();
            }

            return qry
                .ToList()
                .OrderBy( f => f.Order )
                .ThenBy( f => GetAccountPickerText( f.Name, f.PublicName, true, true ) )
                .ToList();
        }

        /// <summary>
        /// Determines if an account is part of the public view of the account
        /// picker. Callers without the REST action permission only see the
        /// public view, which is active accounts that are marked as public.
        /// </summary>
        /// <param name="isPublic">The account's public flag.</param>
        /// <param name="isActive">The account's active flag.</param>
        /// <returns><c>true</c> if the account is part of the public view; otherwise <c>false</c>.</returns>
        private static bool IsAccountInPublicView( bool? isPublic, bool isActive )
        {
            return isPublic == true && isActive;
        }

        /// <summary>
        /// Limits the account query to the accounts that can be returned.
        /// </summary>
        /// <param name="qry">The account query.</param>
        /// <param name="isPublicView">If <c>true</c> then only the public view of the accounts is returned.</param>
        /// <param name="includeInactive">If <c>true</c> then inactive accounts are included. Ignored for the public view.</param>
        /// <returns>The filtered query.</returns>
        private static IQueryable<FinancialAccount> FilterAccountPickerQuery( IQueryable<FinancialAccount> qry, bool isPublicView, bool includeInactive )
        {
            if ( isPublicView )
            {
                return qry.Where( f => f.IsPublic == true && f.IsActive == true );
            }

            if ( !includeInactive )
            {
                qry = qry.Where( f => f.IsActive == true );
            }

            return qry;
        }

        /// <summary>
        /// Gets the text to display for an account in the account picker.
        /// </summary>
        /// <param name="name">The account name.</param>
        /// <param name="publicName">The account public name.</param>
        /// <param name="displayPublicName">If <c>true</c> then the caller requested the public name.</param>
        /// <param name="isPublicView">If <c>true</c> then only the public view of the accounts is returned.</param>
        /// <returns>The text to display.</returns>
        private static string GetAccountPickerText( string name, string publicName, bool displayPublicName, bool isPublicView )
        {
            if ( !isPublicView )
            {
                return displayPublicName ? publicName : name;
            }

            // The public view only contains public accounts, so the name can
            // be used when the account does not have a public name.
            return publicName.IsNotNullOrWhiteSpace() ? publicName : name;
        }

        /// <summary>
        /// Gets the '^' delimited names of the account's ancestors.
        /// </summary>
        /// <param name="account">The account.</param>
        /// <param name="isPublicView">If <c>true</c> then only the public view of the accounts is returned.</param>
        /// <param name="financialAccountService">The financial account service.</param>
        /// <returns>The delimited account hierarchy.</returns>
        private static string GetAccountPickerHierarchy( FinancialAccount account, bool isPublicView, FinancialAccountService financialAccountService )
        {
            if ( !isPublicView )
            {
                return financialAccountService.GetDelimitedAccountHierarchy( account, FinancialAccountService.AccountHierarchyDirection.CurrentAccountToParent );
            }

            var ancestors = FinancialAccountCache.Get( account.Id )?.GetAncestorFinancialAccounts() ?? new FinancialAccountCache[0];

            // Only include the ancestors that are part of the path shown in
            // the public view. The path stops at the first ancestor that is
            // not in the public view.
            return ancestors
                .TakeWhile( a => IsAccountInPublicView( a.IsPublic, a.IsActive ) )
                .OrderBy( a => a.Id )
                .Select( a => System.Net.WebUtility.HtmlEncode( GetAccountPickerText( a.Name, a.PublicName, true, true ) ) )
                .JoinStrings( "^" );
        }

        #endregion

        #region Achievement Type Picker

        /// <summary>
        /// Gets the achievement types that can be displayed in the achievement type picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the achievement types.</returns>
        [HttpPost]
        [Route( "AchievementTypePickerGetAchievementTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "F98E3033-C652-4031-94B3-E7C44ECA51AA" )]
        public IActionResult AchievementTypePickerGetAchievementTypes( [FromBody] AchievementTypePickerGetAchievementTypesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var items = AchievementTypeCache.All( rockContext )
                    .Select( t => new ListItemBag
                    {
                        Value = t.Guid.ToString(),
                        Text = t.Name,
                        Category = t.Category?.Name
                    } )
                    .ToList();

                return Ok( items );
            }
        }

        #endregion

        #region Adaptive Message Picker

        /// <summary>
        /// Gets the adaptive messages and their categories that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which data views to load.</param>
        /// <returns>A collection of <see cref="TreeItemBag"/> objects that represent a tree of adaptive messages.</returns>
        [HttpPost]
        [Route( "AdaptiveMessagePickerGetAdaptiveMessages" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "3484A62B-8A52-423A-8154-909D9176E4B6" )]
        public IActionResult AdaptiveMessagePickerGetAdaptiveMessages( [FromBody] UniversalItemTreePickerOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                var parentGuid = options.ParentValue.AsGuidOrNull();

                var queryOptions = new CategoryItemTreeOptions
                {
                    ParentGuid = parentGuid,
                    GetCategorizedItems = parentGuid.HasValue,
                    EntityTypeGuid = EntityTypeCache.Get<Rock.Model.AdaptiveMessageCategory>().Guid,
                    IncludeUnnamedEntityItems = true,
                    IncludeCategoriesWithoutChildren = false,
                    DefaultIconCssClass = "ti ti-list-numbers",
                    LazyLoad = true,
                    SecurityGrant = grant,
                    ExpandToCategoryGuids = AdaptiveMessagePickerGetExpandToCategoryGuids( options.ExpandToValues )
                };

                var items = clientService.GetCategorizedTreeItems( queryOptions );

                return Ok( items );
            }
        }

        /// <summary>
        /// Gets the unique category identifiers that need to be expanded to in order to display the selected adaptive
        /// message values.
        /// </summary>
        /// <param name="selectedValues">The currently selected values in the picker.</param>
        /// <returns>A list of unique identifiers that represent the categories that need to be expanded to.</returns>
        private List<Guid> AdaptiveMessagePickerGetExpandToCategoryGuids( List<string> selectedValues )
        {
            if ( selectedValues == null )
            {
                return new List<Guid>();
            }

            var selectedCategories = selectedValues
                .Select( v => AdaptiveMessageCache.Get( v.AsGuid() ) )
                .Where( am => am != null )
                .SelectMany( am => am.Categories );

            return GetExpandToCategoryGuids( selectedCategories );
        }

        #endregion

        #region Address Control

        /// <summary>
        /// Gets the required information needed to properly display an address control.
        /// </summary>
        /// <param name="options">The options that describe how the address control will be used.</param>
        /// <returns>The configuration data required to display an address control.</returns>
        [HttpPost]
        [Route( "AddressControlGetConfiguration" )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( AddressControlConfigurationBag ) )]
        [Rock.SystemGuid.RestActionGuid( "b477fb6d-4a35-45ec-ac98-b6b5c3727375" )]
        public IActionResult AddressControlGetConfiguration( [FromBody] AddressControlGetConfigurationOptionsBag options )
        {
            var globalAttributesCache = GlobalAttributesCache.Get();
            var showCountrySelection = globalAttributesCache.GetValue( "SupportInternationalAddresses" ).AsBooleanOrNull() ?? false;

            var orgCountryCode = globalAttributesCache.OrganizationCountry;
            var defaultCountryCode = string.IsNullOrWhiteSpace( orgCountryCode ) ? "US" : orgCountryCode;
            var countryCode = options.CountryCode.IsNullOrWhiteSpace() ? defaultCountryCode : options.CountryCode;

            var enableDefaultAddressStateSelection = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.ENABLE_DEFAULT_ADDRESS_STATE_SELECTION ).AsBoolean();
            var orgStateCode = enableDefaultAddressStateSelection ? globalAttributesCache.OrganizationState : string.Empty;
            var defaultStateCode = countryCode == orgCountryCode ? orgStateCode : string.Empty;

            // Generate List of Countries
            var countries = new List<ListItemBag>();
            var countryValues = DefinedTypeCache.Get( SystemGuid.DefinedType.LOCATION_COUNTRIES.AsGuid() )
                .DefinedValues
                .OrderBy( v => v.Order )
                .ThenBy( v => v.Value )
                .ToList();

            // Move default country to the top of the list
            if ( !string.IsNullOrWhiteSpace( defaultCountryCode ) )
            {
                var defaultCountry = countryValues
                    .Where( v => v.Value.Equals( defaultCountryCode, StringComparison.OrdinalIgnoreCase ) )
                    .FirstOrDefault();
                if ( defaultCountry != null )
                {
                    countries.Add( new ListItemBag { Text = "Countries", Value = string.Empty } );
                    countries.Add( new ListItemBag { Text = options.UseCountryAbbreviation ? defaultCountry.Value : defaultCountry.Description, Value = defaultCountry.Value } );
                    countries.Add( new ListItemBag { Text = "------------------------", Value = string.Empty } );
                }
            }

            foreach ( var country in countryValues )
            {
                countries.Add( new ListItemBag { Text = options.UseCountryAbbreviation ? country.Value : country.Description, Value = country.Value } );
            }

            // Generate List of States
            string countryGuid = DefinedTypeCache.Get( new Guid( SystemGuid.DefinedType.LOCATION_COUNTRIES ) )
                .DefinedValues
                .Where( v => v.Value.Equals( countryCode, StringComparison.OrdinalIgnoreCase ) )
                .Select( v => v.Guid )
                .FirstOrDefault()
                .ToString();

            List<ListItemBag> states = null;
            var hasStateList = false;

            if ( countryGuid.IsNotNullOrWhiteSpace() )
            {
                var definedType = DefinedTypeCache.Get( new Guid( SystemGuid.DefinedType.LOCATION_ADDRESS_STATE ) );

                states = definedType
                    .DefinedValues
                    .Where( v =>
                        (
                            v.AttributeValues.ContainsKey( "Country" ) &&
                            v.AttributeValues["Country"] != null &&
                            v.AttributeValues["Country"].Value.Equals( countryGuid, StringComparison.OrdinalIgnoreCase )
                        ) ||
                        (
                            ( !v.AttributeValues.ContainsKey( "Country" ) || v.AttributeValues["Country"] == null ) &&
                            v.Attributes.ContainsKey( "Country" ) &&
                            v.Attributes["Country"].DefaultValue.Equals( countryGuid, StringComparison.OrdinalIgnoreCase )
                        ) )
                    .OrderBy( v => v.Order )
                    .ThenBy( v => v.Value )
                    .Select( v => new ListItemBag { Value = v.Value, Text = v.Value } )
                    .ToList();

                hasStateList = states.Any();
            }

            // Get Labels and Validation Rules
            string cityLabel = null;
            string localityLabel = null;
            string stateLabel = null;
            string postalCodeLabel = null;
            var addressLine1Requirement = RequirementLevel.Optional;
            var addressLine2Requirement = RequirementLevel.Optional;
            var cityRequirement = RequirementLevel.Optional;
            var localityRequirement = RequirementLevel.Optional;
            var stateRequirement = RequirementLevel.Optional;
            var postalCodeRequirement = RequirementLevel.Optional;

            var countryValue = DefinedTypeCache.Get( new Guid( SystemGuid.DefinedType.LOCATION_COUNTRIES ) )
                .DefinedValues
                .Where( v => v.Value.Equals( countryCode, StringComparison.OrdinalIgnoreCase ) )
                .FirstOrDefault();

            if ( countryValue != null )
            {
                cityLabel = countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressCityLabel ).ToStringOrDefault( "City" );
                localityLabel = countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressLocalityLabel ).ToStringOrDefault( "Locality" );
                stateLabel = countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressStateLabel ).ToStringOrDefault( "State" );
                postalCodeLabel = countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressPostalCodeLabel ).ToStringOrDefault( "Postal Code" );

                addressLine1Requirement = Field.Helper.GetEnumDeserializedValue( countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressLine1Requirement ), RequirementLevel.Optional );
                addressLine2Requirement = Field.Helper.GetEnumDeserializedValue( countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressLine2Requirement ), RequirementLevel.Optional );
                cityRequirement = Field.Helper.GetEnumDeserializedValue( countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressCityRequirement ), RequirementLevel.Optional );
                localityRequirement = Field.Helper.GetEnumDeserializedValue( countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressLocalityRequirement ), RequirementLevel.Optional );
                stateRequirement = Field.Helper.GetEnumDeserializedValue( countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressStateRequirement ), RequirementLevel.Optional );
                postalCodeRequirement = Field.Helper.GetEnumDeserializedValue( countryValue.GetAttributeValue( SystemKey.CountryAttributeKey.AddressPostalCodeRequirement ), RequirementLevel.Optional );
            }

            return Ok( new AddressControlConfigurationBag
            {
                ShowCountrySelection = showCountrySelection,
                DefaultCountry = defaultCountryCode,
                DefaultState = defaultStateCode,
                Countries = countries,
                States = states,

                HasStateList = hasStateList,
                SelectedCountry = countryCode,

                CityLabel = cityLabel,
                LocalityLabel = localityLabel,
                StateLabel = stateLabel,
                PostalCodeLabel = postalCodeLabel,

                AddressLine1Requirement = addressLine1Requirement,
                AddressLine2Requirement = addressLine2Requirement,
                CityRequirement = cityRequirement,
                LocalityRequirement = localityRequirement,
                StateRequirement = stateRequirement,
                PostalCodeRequirement = postalCodeRequirement,
            } );
        }

        /// <summary>
        /// Validates the given address and returns the string representation of the address.
        /// </summary>
        /// <param name="options">Address details to validate</param>
        /// <returns>Validation information and a single string representation of the address.</returns>
        [HttpPost]
        [Route( "AddressControlValidateAddress" )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( AddressControlValidateAddressResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "ff879ea7-07dd-43ec-a5de-26f55e9f073a" )]
        public IActionResult AddressControlValidateAddress( [FromBody] AddressControlValidateAddressOptionsBag options )
        {
            var editedLocation = new Location();
            string errorMessage = null;
            string addressString = null;

            var globalAttributesCache = GlobalAttributesCache.Get();
            var orgCountryCode = globalAttributesCache.OrganizationCountry;
            var defaultCountryCode = string.IsNullOrWhiteSpace( orgCountryCode ) ? "US" : orgCountryCode;

            editedLocation.Street1 = options.Street1;
            editedLocation.Street2 = options.Street2;
            editedLocation.City = options.City;
            editedLocation.State = options.State;
            editedLocation.PostalCode = options.PostalCode;
            editedLocation.County = options.Locality;
            editedLocation.Country = options.Country.IsNotNullOrWhiteSpace() ? options.Country : defaultCountryCode;

            string validationMessage;

            var isValid = LocationService.ValidateLocationAddressRequirements( editedLocation, out validationMessage );

            if ( !isValid )
            {
                errorMessage = validationMessage;
            }
            else
            {
                editedLocation.Street1 = editedLocation.Street1.FixCase();
                editedLocation.Street2 = editedLocation.Street2.FixCase();
                editedLocation.City = editedLocation.City.FixCase();

                /*
                    10/19/2026 - MSE

                    The address picker renders this string as HTML, so the address text is
                    encoded before the line breaks become <br>. The Address bag fields stay raw;
                    they fill text inputs.

                    Reason: Address text must not render as HTML.
                */
                addressString = editedLocation.GetFullStreetAddress().EncodeHtml().ConvertCrLfToHtmlBr();
            }

            return Ok( new AddressControlValidateAddressResultsBag
            {
                ErrorMessage = errorMessage,
                IsValid = isValid,
                AddressString = addressString,
                Address = new AddressControlBag
                {
                    Street1 = editedLocation.Street1,
                    Street2 = editedLocation.Street2,
                    City = editedLocation.City,
                    State = editedLocation.State,
                    PostalCode = editedLocation.PostalCode,
                    Locality = editedLocation.County,
                    Country = editedLocation.Country
                }
            } );
        }

        /// <summary>
        /// Converts an address to a human readable format that can be displayed
        /// in HTML.
        /// </summary>
        /// <param name="address">Address to be displayed.</param>
        /// <returns>A single string that represents the HTML to display the address.</returns>
        [HttpPost]
        [Route( "AddressControlGetStreetAddressString" )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( string ) )]
        [Rock.SystemGuid.RestActionGuid( "9258BA75-F922-4607-A2C0-036141621F0E" )]
        public IActionResult AddressControlGetStreetAddressString( [FromBody] AddressControlBag address )
        {
            var globalAttributesCache = GlobalAttributesCache.Get();
            var orgCountryCode = globalAttributesCache.OrganizationCountry;
            var defaultCountryCode = string.IsNullOrWhiteSpace( orgCountryCode ) ? "US" : orgCountryCode;

            var editedLocation = new Location
            {
                Street1 = address.Street1.FixCase(),
                Street2 = address.Street2.FixCase(),
                City = address.City.FixCase(),
                State = address.State,
                County = address.Locality,
                PostalCode = address.PostalCode,
                Country = address.Country.IsNotNullOrWhiteSpace() ? address.Country : defaultCountryCode
            };

            /*
                10/19/2026 - MSE

                The address picker renders this string as HTML, so the address text is
                encoded before the line breaks become <br>.

                Reason: Stored address text must not render as HTML.
            */
            return Ok( editedLocation.GetFullStreetAddress().EncodeHtml().ConvertCrLfToHtmlBr() );
        }

        #endregion

        #region AI Provider Picker

        /// <summary>
        /// Gets the AI providers that can be displayed in the AI provider picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the AI providers.</returns>
        [HttpPost]
        [Route( "AIProviderPickerGetAIProviders" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Obsolete( "This feature has been deprecated and is no longer used by Rock. AI configuration happens automatically." )]
        [RockObsolete( "21.0" )]
        [Rock.SystemGuid.RestActionGuid( "A9403C3A-E66F-4051-B857-30B89C3A65B3" )]
        public IActionResult AIProviderPickerGetAIProviders( [FromBody] AIProviderPickerGetAIProviderOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var items = AIProviderCache.All()
                    .Where( a => a.EntityTypeId.HasValue && a.IsActive )
                    .OrderBy( a => a.Name )
                    .ToListItemBagList();

                return Ok( items );
            }
        }

        #endregion

        #region Assessment Type Picker

        /// <summary>
        /// Gets the assessment types that can be displayed in the assessment type picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the assessment types.</returns>
        [HttpPost]
        [Route( "AssessmentTypePickerGetAssessmentTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "B47DCE1B-89D7-4DD5-88A7-B3C393D49A7C" )]
        public IActionResult AssessmentTypePickerGetEntityTypes( [FromBody] AssessmentTypePickerGetAssessmentTypesOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var items = AssessmentTypeCache.All( rockContext )
                    .Where( at => options.isInactiveIncluded == true || at.IsActive )
                    .Where( at => at.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( at, Authorization.VIEW ) == true )
                    .OrderBy( at => at.Title )
                    .ThenBy( at => at.Id )
                    .Select( at => new ListItemBag
                    {
                        Value = at.Guid.ToString(),
                        Text = at.Title
                    } )
                    .ToList();

                return Ok( items );
            }
        }

        #endregion

        #region Asset Manager

        /// <summary>
        /// Gets the root storage providers and/or the root File Browser folder.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="AssetManagerTreeItemBag"/> objects that represent the asset storage providers/folders.</returns>
        [HttpPost]
        [Route( "AssetManagerGetRootFolders" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<AssetManagerTreeItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to view the asset manager tree information." )]
        [Rock.SystemGuid.RestActionGuid( "9A96E14F-99DB-4F9A-95EB-DF17D3B5EE25" )]
        public IActionResult AssetManagerGetRootFolders( [FromBody] AssetManagerGetRootFoldersOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.VIEW ) ?? false ) )
            {
                return Unauthorized();
            }

            var expandedFolders = new List<string>();
            var tree = new List<TreeItemBag>();
            var updatedExpandedFolders = new List<string>();
            var selectedFolder = options.SelectedFolder.IsNotNullOrWhiteSpace() ? ParseAssetKey( options.SelectedFolder ) : null;

            // Decrypt the root folder of the ExpandedFolders so we actually know which folders to expand
            if ( ( options.ExpandedFolders?.Count ?? 0 ) > 0 )
            {
                foreach ( var folder in options.ExpandedFolders )
                {
                    var parsedAsset = ParseAssetKey( folder );
                    // Only try to add the folder if it parsed OK
                    if ( parsedAsset != null )
                    {
                        expandedFolders.Add( $"{parsedAsset.ProviderId},{parsedAsset.FullPath}" );
                    }
                }
            }

            if ( options.EnableFileManager )
            {
                var (folder, expandedFileFolders) = GetRootFolder( options.RootFolder, expandedFolders, selectedFolder, options.UserSpecificRoot );

                if ( folder == null )
                {
                    return BadRequest( "Invalid root folder." );
                }

                tree.Add( folder );
                if ( expandedFileFolders != null )
                {
                    updatedExpandedFolders.AddRange( expandedFileFolders );
                }

                // If only file manager is enabled, we want the folder expanded immediately
                if ( !options.EnableAssetManager && !( folder.Children?.Any() ?? false ) )
                {
                    var (children, expanded) = GetChildFolders( ParseAssetKey( folder.Value ), expandedFolders );
                    folder.Children = children;
                    updatedExpandedFolders.Add( folder.Value );
                }
            }

            if ( options.EnableAssetManager )
            {
                var (assetTree, expandedAssetFolders) = GetAssetStorageProviders( expandedFolders, selectedFolder );

                tree.AddRange( assetTree );
                updatedExpandedFolders.AddRange( expandedAssetFolders );

                var folder = assetTree?.ElementAt( 0 );

                // If only asset manager is enabled and only one asset provider exists, we want it expanded immediately
                if ( !options.EnableFileManager && ( assetTree?.Count ?? 0 ) == 1 && !( folder.Children?.Any() ?? false ) )
                {
                    var (children, expanded) = GetChildrenOfAsset( ParseAssetKey( folder.Value ), expandedFolders );
                    folder.Children = children;
                    updatedExpandedFolders.Add( folder.Value );
                }
            }

            return Ok( new
            {
                Tree = tree,
                UpdatedExpandedFolders = updatedExpandedFolders,
            } );
        }

        /// <summary>
        /// Gets a list of folders of a given parent folder.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="AssetManagerTreeItemBag"/> objects that represent the asset storage child folders.</returns>
        [HttpPost]
        [Route( "AssetManagerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<AssetManagerTreeItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to view the asset manager tree information." )]
        [Rock.SystemGuid.RestActionGuid( "68C50BAE-C50C-4143-B37F-58C80BF5E1BF" )]
        public IActionResult AssetManagerGetChildren( [FromBody] AssetManagerBaseOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.VIEW ) ?? false ) )
            {
                return Unauthorized();
            }

            var parsedAsset = ParseAssetKey( options.AssetFolderId );

            if ( parsedAsset == null || parsedAsset.ProviderId == null || parsedAsset.FullPath == null )
            {
                return Ok( new List<AssetManagerTreeItemBag>() );
            }

            if ( parsedAsset.IsAssetProviderAsset )
            {
                var (tree, updatedExpandedFolders) = GetChildrenOfAsset( parsedAsset, new List<string>() );
                return Ok( tree );
            }
            else if ( parsedAsset.IsLocalAsset )
            {
                var (tree, updatedExpandedFolders) = GetChildFolders( parsedAsset, new List<string>() );
                return Ok( tree );
            }

            return Ok( new List<AssetManagerTreeItemBag>() );
        }

        /// <summary>
        /// Gets the files present in a asset provider folder
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="Asset"/> objects that represent the files.</returns>
        [HttpPost]
        [Route( "AssetManagerGetFiles" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( Asset ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to view the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "D45422C0-5FCA-44C4-B9E1-4BA05E8D534D" )]
        public IActionResult AssetManagerGetFiles( [FromBody] AssetManagerGetFilesOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.VIEW ) ?? false ) )
            {
                return Unauthorized();
            }

            var asset = ParseAssetKey( options.AssetFolderId );

            if ( asset == null || asset.ProviderId == null || asset.FullPath == null )
            {
                return BadRequest();
            }

            if ( asset.IsLocalAsset )
            {
                var files = GetFilesInFolder( asset, options.BrowseMode );

                return Ok( files );
            }

            if ( asset.IsAssetProviderAsset )
            {
                var (provider, component) = GetAssetStorageProvider( asset.ProviderId.Value );

                if ( provider == null || component == null )
                {
                    return BadRequest();
                }

                List<Asset> files = component.ListFilesInFolder( provider.ToEntity(), new Asset { Key = asset.FullPath, Type = AssetType.Folder, AssetStorageProviderId = asset.ProviderId.Value } );

                // TODO: filter on browse mode

                return Ok( new AssetManagerGetFilesResultsBag<Asset>
                {
                    Files = files,
                    IsFolderUploadRestricted = true
                } );
            }

            return BadRequest();
        }

        /// <summary>
        /// Delete a folder within a asset storage provider
        /// </summary>
        /// <param name="options">The options that describe which folder to delete.</param>
        /// <returns>True if successful, false otherwise.</returns>
        [HttpPost]
        [Route( "AssetManagerDeleteFolder" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( bool ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to view the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "7625091B-D70A-4564-97C8-ED77AE5DB738" )]
        public IActionResult AssetManagerDeleteFolder( [FromBody] AssetManagerBaseOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.DELETE ) ?? false ) )
            {
                return Unauthorized();
            }

            var asset = ParseAssetKey( options.AssetFolderId );

            if ( asset == null || asset.ProviderId == null || asset.FullPath == null )
            {
                return BadRequest();
            }

            if ( asset.IsLocalAsset )
            {
                // The root folder and restricted folders can't be deleted.
                if ( IsLocalRootFolder( asset ) || IsRestrictedLocalFolder( RockApp.Current.MapPath( asset.FullPath ) ) )
                {
                    return BadRequest();
                }

                try
                {
                    var physicalFolder = RockApp.Current.MapPath( asset.FullPath );
                    Directory.Delete( physicalFolder, true );
                }
                catch ( Exception ex )
                {
                    return InternalServerError( ex );
                }

                return Ok( true );
            }
            else if ( asset.IsAssetProviderAsset )
            {
                var (provider, component) = GetAssetStorageProvider( asset.ProviderId.Value );

                if ( provider == null || component == null )
                {
                    return BadRequest();
                }

                // The root folder of a provider can't be deleted.
                var providerRootFolder = component.GetRootFolder( provider.ToEntity() ) ?? string.Empty;

                if ( asset.SubPath.IsNullOrWhiteSpace() || asset.FullPath.TrimEnd( '/' ).Equals( providerRootFolder.TrimEnd( '/' ), StringComparison.OrdinalIgnoreCase ) )
                {
                    return BadRequest();
                }

                try
                {
                    return Ok( component.DeleteAsset( provider.ToEntity(), new Asset { Key = asset.FullPath, Type = AssetType.Folder } ) );
                }
                catch ( Exception ex )
                {
                    return InternalServerError( ex );
                }
            }

            return BadRequest();
        }

        /// <summary>
        /// Creates a new folder in the specified location on the file system or asset provider.
        /// </summary>
        /// <param name="options">The options that describe the name of the new folder and where it should be.</param>
        /// <returns>An <see cref="AssetManagerTreeItemBag"/> object that represents the new folder.</returns>
        [HttpPost]
        [Route( "AssetManagerAddFolder" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( AssetManagerTreeItemBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to view the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "B90D9215-57A4-45D3-9B70-A44AA2C9FE7B" )]
        public IActionResult AssetManagerAddFolder( [FromBody] AssetManagerAddFolderOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.EDIT ) ?? false ) )
            {
                return Unauthorized();
            }

            if ( options.NewFolderName.IsNullOrWhiteSpace() || !IsValidAssetFolderName( options.NewFolderName ) )
            {
                return null;
            }

            var parsedAsset = ParseAssetKey( options.AssetFolderId );

            if ( parsedAsset == null || parsedAsset.ProviderId == null || parsedAsset.FullPath == null )
            {
                return BadRequest();
            }

            if ( parsedAsset.IsLocalAsset )
            {
                var physicalFolder = RockApp.Current.MapPath( parsedAsset.FullPath );
                Directory.CreateDirectory( Path.Combine( physicalFolder, options.NewFolderName ) );

                return Ok( new AssetManagerTreeItemBag
                {
                    Text = options.NewFolderName,
                    Value = $"0,{parsedAsset.EncryptedRoot},{Path.Combine( parsedAsset.SubPath, options.NewFolderName )}",
                    IconCssClass = "ti ti-folder",
                    HasChildren = false,
                    UnencryptedRoot = parsedAsset.Root
                } );
            }
            else if ( parsedAsset.IsAssetProviderAsset )
            {
                var (provider, component) = GetAssetStorageProvider( parsedAsset.ProviderId.Value );

                if ( provider == null || component == null )
                {
                    return BadRequest();
                }

                var asset = new Asset { Type = AssetType.Folder };

                // Selecting the root does not put a value for the selected folder, so we have to make sure
                // if it does not have a value that we use name instead of key so the root folder is used
                // by the component.
                if ( parsedAsset.FullPath.IsNotNullOrWhiteSpace() )
                {
                    asset.Key = parsedAsset.FullPath + options.NewFolderName;
                }
                else
                {
                    asset.Name = options.NewFolderName;
                }

                if ( component.CreateFolder( provider.ToEntity(), asset ) )
                {
                    return Ok( new AssetManagerTreeItemBag
                    {
                        Text = options.NewFolderName,
                        Value = $"{provider.Id},{parsedAsset.EncryptedRoot},{Path.Combine( parsedAsset.SubPath, options.NewFolderName )}/",
                        IconCssClass = "ti ti-folder",
                        HasChildren = false,
                        UnencryptedRoot = parsedAsset.Root
                    } );
                }
            }

            return null;
        }

        /// <summary>
        /// Rename a given folder to the specified name.
        /// </summary>
        /// <param name="options">The options that describe which folder to rename and its new name.</param>
        /// <returns>The new key string for the folder that was renamed.</returns>
        [HttpPost]
        [Route( "AssetManagerRenameFolder" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( string ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to edit the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "8DF6054E-6F52-4A08-A7F5-C11F44B8465C" )]
        public IActionResult AssetManagerRenameFolder( [FromBody] AssetManagerRenameFolderOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.EDIT ) ?? false ) )
            {
                return Unauthorized();
            }

            if ( options.NewFolderName.IsNullOrWhiteSpace() || !IsValidAssetFolderName( options.NewFolderName ) )
            {
                return BadRequest( "Invalid folder name." );
            }

            try
            {
                var asset = ParseAssetKey( options.AssetFolderId );

                // Only local folders inside the root can be renamed, and not
                // the root folder or restricted folders.
                if ( asset == null || !asset.IsLocalAsset || IsLocalRootFolder( asset ) || IsRestrictedLocalFolder( RockApp.Current.MapPath( asset.FullPath ) ) )
                {
                    return BadRequest();
                }

                var physicalPath = RockApp.Current.MapPath( asset.FullPath );
                var renamedPath = Path.Combine( Path.GetDirectoryName( physicalPath.TrimEnd( '/', '\\' ) ), options.NewFolderName );

                if ( !IsPhysicalPathWithinRoot( renamedPath, asset.Root ) || IsUploadRestrictedLocalPath( renamedPath ) )
                {
                    return BadRequest();
                }

                Directory.Move( physicalPath, renamedPath );

                var newKey = $"0,{asset.EncryptedRoot},{Path.Combine( Path.GetDirectoryName( asset.SubPath.TrimEnd( '/', '\\' ) ), options.NewFolderName ).Replace( "\\", "/" ).TrimEnd( '/', '\\' ) + "/"}";

                return Ok( newKey );
            }
            catch ( Exception ex )
            {
                return InternalServerError( ex );
            }
        }

        /// <summary>
        /// Move a folder to another location on the file system.
        /// </summary>
        /// <param name="options">The options that describe which folder to move and where to move it to.</param>
        /// <returns>The new key string for the folder that was moved.</returns>
        [HttpPost]
        [Route( "AssetManagerMoveFolder" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( string ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to edit the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "87A139A7-78B8-4CC9-8A3B-146A338A291F" )]
        public IActionResult AssetManagerMoveFolder( [FromBody] AssetManagerMoveFolderOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.EDIT ) ?? false ) )
            {
                return Unauthorized();
            }

            try
            {
                var asset = ParseAssetKey( options.AssetFolderId );

                // Only local folders inside the root can be moved, and not
                // the root folder or restricted folders.
                if ( asset == null || !asset.IsLocalAsset || options.TargetFolder == null || IsLocalRootFolder( asset ) || IsRestrictedLocalFolder( RockApp.Current.MapPath( asset.FullPath ) ) )
                {
                    return BadRequest();
                }

                var baseFolderName = Path.GetFileName( asset.FullPath.TrimEnd( '/', '\\' ) );
                var currentPhysicalPath = RockApp.Current.MapPath( asset.FullPath );
                var targetRootRelativePath = Path.Combine( asset.Root, options.TargetFolder.TrimStart( '/', '\\' ), baseFolderName );
                var targetPhyicalPath = RockApp.Current.MapPath( targetRootRelativePath );

                if ( !IsPhysicalPathWithinRoot( targetPhyicalPath, asset.Root ) || IsUploadRestrictedLocalPath( targetPhyicalPath ) )
                {
                    return BadRequest( "Invalid target location." );
                }

                if ( !Directory.Exists( targetPhyicalPath ) && !System.IO.File.Exists( targetPhyicalPath ) )
                {
                    Directory.Move( currentPhysicalPath, targetPhyicalPath );
                }
                else
                {
                    return BadRequest( "Invalid target location. Something already exists there with the same name." );
                }

                var newKey = $"0,{asset.EncryptedRoot},{Path.Combine( options.TargetFolder, baseFolderName ).Replace( "\\", "/" ).TrimEnd( '/' ) + "/"}";

                return Ok( newKey );
            }
            catch ( Exception ex )
            {
                return InternalServerError( ex );
            }
        }

        /// <summary>
        /// Deletes the specified file(s) from the server/asset provider
        /// </summary>
        /// <param name="options">The options that describe which file(s) to delete.</param>
        /// <returns>True if every file was deleted successfully.</returns>
        [HttpPost]
        [Route( "AssetManagerDeleteFiles" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( bool ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to delete the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "55ADD16B-0FC1-4F33-BB0A-03C29018866F" )]
        public IActionResult AssetManagerDeleteFiles( [FromBody] AssetManagerDeleteFilesOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.DELETE ) ?? false ) )
            {
                return Unauthorized();
            }

            try
            {
                if ( options.AssetStorageProviderId == 0 )
                {
                    var root = GetLocalAssetRoot( options.EncryptedRoot );

                    // Every file must be inside the root folder and outside the
                    // restricted folders before any are deleted.
                    if ( root == null || options.Files == null || !options.Files.All( f => f.IsNotNullOrWhiteSpace() && IsLocalPathWithinRoot( f, root ) ) )
                    {
                        return BadRequest();
                    }

                    if ( options.Files.Any( f => IsUploadRestrictedLocalPath( RockApp.Current.MapPath( f ) ) ) )
                    {
                        return BadRequest();
                    }

                    foreach ( string file in options.Files )
                    {
                        var physicalPath = RockApp.Current.MapPath( file );
                        System.IO.File.Delete( physicalPath );
                    }
                }
                else
                {
                    var (provider, component) = GetAssetStorageProvider( options.AssetStorageProviderId );

                    if ( provider == null || component == null )
                    {
                        return BadRequest();
                    }

                    foreach ( string file in options.Files )
                    {
                        component.DeleteAsset( provider.ToEntity(), new Asset { Key = file, Type = AssetType.File } );
                    }
                }
            }
            catch ( Exception ex )
            {
                return InternalServerError( ex );
            }

            return Ok( true );
        }

        /// <summary>
        /// Downloads the specified file via a stream.
        /// </summary>
        /// <param name="options">The options that describe which file to download.</param>
        /// <returns>A stream for the download of the specified file.</returns>
        [HttpGet]
        [Route( "AssetManagerDownloadFile" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "The content of the file being requested." )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to view the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "C810774B-8B15-42D0-BAC2-85503AB23BC0" )]
#if REVIEW_NET
        public IActionResult AssetManagerDownloadFile( [FromQuery] AssetManagerDownloadFileOptionsBag options )
#else
        public IActionResult AssetManagerDownloadFile( [FromUri] AssetManagerDownloadFileOptionsBag options )
#endif
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.VIEW ) ?? false ) )
            {
                return Unauthorized();
            }

            Stream stream;
            string fileName;

            try
            {
                if ( options.AssetStorageProviderId == 0 )
                {
                    var root = GetLocalAssetRoot( options.EncryptedRoot );

                    if ( root == null || options.File.IsNullOrWhiteSpace() || !IsLocalPathWithinRoot( options.File, root ) )
                    {
                        return BadRequest( "Invalid file." );
                    }

                    var physicalPath = RockApp.Current.MapPath( options.File );
                    fileName = Path.GetFileName( physicalPath );
                    stream = System.IO.File.Open( physicalPath, FileMode.Open, FileAccess.Read );
                }
                else
                {
                    var (provider, component) = GetAssetStorageProvider( options.AssetStorageProviderId );

                    if ( provider == null || component == null || options.File.IsNullOrWhiteSpace() )
                    {
                        return BadRequest( "Invalid Asset Storage Provider ID or file key." );
                    }

                    Asset asset = component.GetObject( provider.ToEntity(), new Asset { Key = options.File, Type = AssetType.File }, false );
                    fileName = asset.Name;
                    byte[] bytes = asset.AssetStream.ReadBytesToEnd();
                    stream = new MemoryStream( bytes );
                }
            }
            catch ( Exception ex )
            {
                return InternalServerError( ex );
            }

#if NETFRAMEWORK
            var result = new System.Net.Http.HttpResponseMessage( System.Net.HttpStatusCode.OK )
            {
                Content = new System.Net.Http.StreamContent( stream )
            };

            result.Content.Headers.ContentType = new MediaTypeHeaderValue( "application/octet-stream" );
            result.Content.Headers.Add( "content-disposition", "attachment; filename=" + System.Web.HttpUtility.UrlEncode( fileName ) );

            return new System.Web.Http.Results.ResponseMessageResult( result );
#else
            return new Microsoft.AspNetCore.Mvc.FileStreamResult( stream, "application/octet-stream" )
            {
                FileDownloadName = fileName
            };
#endif
        }

        /// <summary>
        /// Rename a file.
        /// </summary>
        /// <param name="options">The options that describe which file to rename and what to rename it.</param>
        /// <returns>True if successful, false otherwise.</returns>
        [HttpPost]
        [Route( "AssetManagerRenameFile" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( bool ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to edit the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "150AAF48-33C5-47F8-BD53-2CF3A75F88FB" )]
        public IActionResult AssetManagerRenameFile( [FromBody] AssetManagerRenameFileOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.EDIT ) ?? false ) )
            {
                return Unauthorized();
            }

            try
            {
                if ( options.AssetStorageProviderId == 0 )
                {
                    var root = GetLocalAssetRoot( options.EncryptedRoot );

                    if ( root == null || options.File.IsNullOrWhiteSpace() || !IsLocalPathWithinRoot( options.File, root ) )
                    {
                        return BadRequest( "Invalid file." );
                    }

                    // The new name can't include a folder and must be an allowed file type.
                    if ( !IsValidAssetFileName( options.NewFileName ) )
                    {
                        return BadRequest( "Invalid file name." );
                    }

                    var physicalPath = RockApp.Current.MapPath( options.File );
                    var renamedPath = Path.Combine( Path.GetDirectoryName( physicalPath ), options.NewFileName );

                    if ( !IsPhysicalPathWithinRoot( renamedPath, root ) || IsUploadRestrictedLocalPath( renamedPath ) )
                    {
                        return BadRequest( "Invalid file name." );
                    }

                    System.IO.File.Move( physicalPath, renamedPath );

                    return Ok( true );
                }
                else
                {
                    var (provider, component) = GetAssetStorageProvider( options.AssetStorageProviderId );

                    if ( provider == null || component == null || options.File.IsNullOrWhiteSpace() || options.NewFileName.IsNullOrWhiteSpace() )
                    {
                        return BadRequest();
                    }

                    if ( !IsValidAssetFileName( options.NewFileName ) )
                    {
                        return BadRequest( "Invalid file name." );
                    }

                    return Ok( component.RenameAsset( provider.ToEntity(), new Asset { Key = options.File, Type = AssetType.File }, options.NewFileName ) );
                }
            }
            catch ( Exception ex )
            {
                return InternalServerError( ex );
            }
        }

        /// <summary>
        /// Extract a given zip archive into its folder.
        /// </summary>
        /// <param name="options">The options that describe which file to extract.</param>
        /// <returns>True if the operation worked.</returns>
        [HttpPost]
        [Route( "AssetManagerExtractFile" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( bool ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to edit the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "07CECA87-B9F9-4130-AC09-584AC9DBBE8C" )]
        public IActionResult AssetManagerExtractFile( [FromBody] AssetManagerExtractFileOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.EDIT ) ?? false ) )
            {
                return Unauthorized();
            }

            if ( options == null || options.EncryptedRoot.IsNullOrWhiteSpace() || options.FileName.IsNullOrWhiteSpace() )
            {
                return BadRequest();
            }

            var root = GetLocalAssetRoot( options.EncryptedRoot );

            if ( root == null )
            {
                return BadRequest();
            }

            string physicalZipFile;

            try
            {
                physicalZipFile = RockApp.Current.MapPath( Path.Combine( root, options.FileName ) );
            }
            catch ( Exception )
            {
                return BadRequest();
            }

            // The zip file must be inside the root folder. Nothing outside of
            // the root is touched, including the delete in the catch below.
            if ( !IsPhysicalPathWithinRoot( physicalZipFile, root ) )
            {
                return BadRequest();
            }

            var directoryPath = Path.GetDirectoryName( physicalZipFile );

            try
            {
                if ( System.IO.File.Exists( physicalZipFile ) )
                {
                    FileInfo fileInfo = new FileInfo( physicalZipFile );
                    if ( fileInfo.Extension.Equals( ".zip", StringComparison.OrdinalIgnoreCase ) )
                    {
                        using ( ZipArchive archive = ZipFile.OpenRead( physicalZipFile ) )
                        {
                            foreach ( ZipArchiveEntry file in archive.Entries )
                            {
                                string completeFileName = Path.Combine( directoryPath, file.FullName );

                                // Skip any entry that would extract outside of the
                                // folder or into a restricted folder.
                                if ( !Rock.Utility.FileUtilities.IsPathWithinFolder( completeFileName, directoryPath ) || IsUploadRestrictedLocalPath( completeFileName ) )
                                {
                                    continue;
                                }

                                if ( file.Name == string.Empty )
                                {
                                    // Assuming Empty for Directory
                                    Directory.CreateDirectory( Path.GetDirectoryName( completeFileName ) );
                                    continue;
                                }

                                // Skip any file type that can't be uploaded directly.
                                if ( !Rock.Utility.FileUtilities.IsFileTypeAllowed( file.Name ) )
                                {
                                    continue;
                                }

                                file.ExtractToFile( completeFileName, true );
                            }
                        }
                    }
                    else
                    {
                        System.IO.File.Delete( physicalZipFile );
                        throw new Exception( "Invalid File Uploaded." );
                    }
                    System.IO.File.Delete( physicalZipFile );
                }
                else
                {
                    throw new Exception( "Error Extracting the File." );
                }

                return Ok( true );
            }
            catch ( Exception ex )
            {
                System.IO.File.Delete( physicalZipFile );
                return InternalServerError( ex );
            }
        }

        /// <summary>
        /// Get a flat list of all the folders and subfolders in a given root folder, excluding a given folder and its children.
        /// </summary>
        /// <param name="options">The options that describe which folders to load and not load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent all the folders.</returns>
        [HttpPost]
        [Route( "AssetManagerGetListOfAllFolders" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Not authorized to view the asset manager tree information." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "1008C9C5-E33E-43F6-BB02-D1BDF2CCE205" )]
        public IActionResult AssetManagerGetListOfAllFolders( [FromBody] AssetManagerGetListOfAllFoldersOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( !( grant?.IsAccessGranted( AssetAndFileManagerSecurityGrantRule.AssetAndFileManagerAccess.Instance, Security.Authorization.VIEW ) ?? false ) )
            {
                return Unauthorized();
            }

            if ( options == null || options.EncryptedRoot.IsNullOrWhiteSpace() || options.SelectedFolder.IsNullOrWhiteSpace() )
            {
                return BadRequest();
            }

            try
            {
                var root = GetLocalAssetRoot( options.EncryptedRoot );

                if ( root == null )
                {
                    return BadRequest();
                }

                if ( options.UserSpecificRoot )
                {
                    var username = RockRequestContext.CurrentUser.UserName;
                    root = root.EnsureTrailingForwardslash() + username.EnsureTrailingForwardslash();
                }

                // The selected folder is the root followed by a sub path. Only
                // the sub path is used, resolved against the decrypted root.
                // Both are normalized the same way because the client also
                // normalizes the root it was given.
                var normalizedRoot = NormalizeVirtualPath( root ).EnsureTrailingForwardslash();
                var selectedFolder = NormalizeVirtualPath( options.SelectedFolder ).EnsureTrailingForwardslash();

                if ( !selectedFolder.StartsWith( normalizedRoot, StringComparison.OrdinalIgnoreCase ) )
                {
                    return BadRequest();
                }

                var selectedSubPath = selectedFolder.Substring( normalizedRoot.Length ).TrimStart( '/' );
                var physicalRootFolder = RockApp.Current.MapPath( root );
                var physicalSelectedFolder = Path.GetFullPath( Path.Combine( physicalRootFolder, selectedSubPath.Replace( '/', Path.DirectorySeparatorChar ) ) ).TrimEnd( '/', '\\' );

                if ( !Rock.Utility.FileUtilities.IsPathWithinFolder( physicalSelectedFolder, physicalRootFolder ) )
                {
                    return BadRequest();
                }

                var folders = GetRecursiveFolders( physicalRootFolder, physicalRootFolder, physicalSelectedFolder );

                if ( folders != null )
                {
                    var folderOptions = folders.Select( folderName => new ListItemBag { Text = folderName, Value = folderName } ).ToList();

                    return Ok( folderOptions );
                }

                return Ok( new List<ListItemBag>() );
            }
            catch ( Exception ex )
            {
                return InternalServerError( ex );
            }
        }

        /// <summary>
        /// Gets the asset storage provider [cache] and associated asset storage component if the current person can view the provider.
        /// </summary>
        /// <param name="assetStorageProviderId">The asset storage provider identifier.</param>
        /// <returns>The asset storage provider and component, or <c>null</c> values if the provider doesn't exist or the current person can't view it.</returns>
        private (AssetStorageProviderCache provider, AssetStorageComponent component) GetAssetStorageProvider( int assetStorageProviderId )
        {
            /*
                12/04/26 - JMH

                The security grant only says the person may use the asset manager. Each asset
                storage provider has its own VIEW rule, so every action that works with a
                provider requires it.

                Reason: Anyone with the asset manager grant could use every provider.
            */
            var provider = AssetStorageProviderCache.Get( assetStorageProviderId );

            if ( provider == null || !provider.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
            {
                return (null, null);
            }

            return (provider, provider.AssetStorageComponent);
        }

        /// <summary>
        /// Parse a string ID in the form of "${assetStorageProviderID},${encryptedRootPath},${subPath}" and pull out its individual parts.
        /// </summary>
        /// <param name="assetItemKey">A key string that identifies an asset in the form of "${assetStorageProviderID},${encryptedRootPath},${subPath}".</param>
        /// <returns>An <see cref="AssetManagerAsset"/> object that represents all the data of an asset.</returns>
        private AssetManagerAsset ParseAssetKey( string assetItemKey )
        {
            try
            {
                var assetParts = assetItemKey.Split( ',' );
                int assetStorageProviderId;

                if ( assetParts.Length < 3 )
                {
                    return null;
                }
                else
                {
                    assetStorageProviderId = assetParts[0].AsInteger();
                    var encryptedRoot = assetParts[1].Trim();
                    string root;

                    // Asset storage providers can have an empty root, which
                    // is never encrypted. Local roots must always decrypt.
                    if ( encryptedRoot == string.Empty && assetStorageProviderId != 0 )
                    {
                        // Only a provider whose root folder really is blank is
                        // issued an empty root.
                        var provider = AssetStorageProviderCache.Get( assetStorageProviderId );
                        var providerRoot = provider?.AssetStorageComponent?.GetRootFolder( provider.ToEntity() );

                        if ( provider == null || providerRoot.IsNotNullOrWhiteSpace() )
                        {
                            return null;
                        }

                        root = string.Empty;
                    }
                    else
                    {
                        root = assetStorageProviderId == 0
                            ? Rock.Security.Encryption.DecryptRootFolder( encryptedRoot )
                            : DecryptAssetStorageProviderRoot( assetStorageProviderId, encryptedRoot );

                        if ( root.IsNullOrWhiteSpace() )
                        {
                            return null;
                        }
                    }

                    // Verify all local roots start with "~/"
                    if ( assetStorageProviderId == 0 && !root.StartsWith( "~/" ) )
                    {
                        root = "~/" + root;
                    }

                    // Verify root ends with "/"
                    root = root.EnsureTrailingForwardslash();

                    var partialPath = assetParts[2].Trim();

                    if ( partialPath != string.Empty )
                    {
                        // Verify path doesn't start with a "/" and does end with a "/"
                        partialPath = partialPath.TrimStart( '/', '\\' ).EnsureTrailingForwardslash();
                    }

                    var asset = new AssetManagerAsset
                    {
                        ProviderId = assetStorageProviderId,
                        EncryptedRoot = encryptedRoot,
                        Root = root,
                        SubPath = partialPath
                    };

                    /*
                        10/6/2026 - MSE

                        Local folders must resolve to a location inside the root
                        folder that was issued with the key.

                        Reason: Keep the file manager inside its root folder.
                    */
                    if ( asset.IsLocalAsset && !IsLocalPathWithinRoot( asset.FullPath, asset.Root ) )
                    {
                        return null;
                    }

                    return asset;
                }
            }
            catch ( Exception )
            {
                return null;
            }
        }

        /// <summary>
        /// The purpose used when encrypting asset storage provider root folders.
        /// </summary>
        private const string AssetStorageProviderRootPurpose = "Rock.AssetStorageProviderRoot";

        /// <summary>
        /// Encrypts the root folder of an asset storage provider so that it
        /// can only be used with that provider.
        /// </summary>
        /// <param name="assetStorageProviderId">The asset storage provider identifier.</param>
        /// <param name="rootFolder">The root folder of the provider.</param>
        /// <returns>The encrypted root folder, or an empty string if <paramref name="rootFolder"/> is empty.</returns>
        private static string EncryptAssetStorageProviderRoot( int assetStorageProviderId, string rootFolder )
        {
            if ( string.IsNullOrEmpty( rootFolder ) )
            {
                return string.Empty;
            }

            return Rock.Security.Encryption.EncryptStringForPurpose( rootFolder, $"{AssetStorageProviderRootPurpose}.{assetStorageProviderId}" );
        }

        /// <summary>
        /// Decrypts the root folder of an asset storage provider that was
        /// encrypted by <see cref="EncryptAssetStorageProviderRoot(int, string)"/>.
        /// </summary>
        /// <param name="assetStorageProviderId">The asset storage provider identifier.</param>
        /// <param name="encryptedRootFolder">The encrypted root folder.</param>
        /// <returns>The root folder; otherwise <c>null</c>.</returns>
        private static string DecryptAssetStorageProviderRoot( int assetStorageProviderId, string encryptedRootFolder )
        {
            /*
                10/6/2026 - MSE

                Provider root folders are encrypted separately from local root
                folders and include the provider identifier.

                Reason: A provider's root folder should only be usable with
                that provider.
            */
            return Rock.Security.Encryption.DecryptStringForPurpose( encryptedRootFolder, $"{AssetStorageProviderRootPurpose}.{assetStorageProviderId}" );
        }

        /// <summary>
        /// Decrypts and normalizes the root folder of a local asset.
        /// </summary>
        /// <param name="encryptedRoot">The encrypted root folder.</param>
        /// <returns>The root folder in the form "~/Folder/", or <c>null</c> if it is not valid.</returns>
        private string GetLocalAssetRoot( string encryptedRoot )
        {
            if ( encryptedRoot.IsNullOrWhiteSpace() )
            {
                return null;
            }

            try
            {
                var root = Rock.Security.Encryption.DecryptRootFolder( encryptedRoot );

                if ( root.IsNullOrWhiteSpace() )
                {
                    return null;
                }

                if ( !root.StartsWith( "~/" ) )
                {
                    root = "~/" + root;
                }

                return root.EnsureTrailingForwardslash();
            }
            catch ( Exception )
            {
                return null;
            }
        }

        /// <summary>
        /// Determines whether a virtual path resolves to a location inside the
        /// virtual root folder.
        /// </summary>
        /// <param name="path">The virtual path to check.</param>
        /// <param name="root">The virtual root folder.</param>
        /// <returns><c>true</c> if the path is the root folder or inside it; otherwise <c>false</c>.</returns>
        private bool IsLocalPathWithinRoot( string path, string root )
        {
            try
            {
                var physicalPath = RockApp.Current.MapPath( path );

                return IsPhysicalPathWithinRoot( physicalPath, root );
            }
            catch ( Exception )
            {
                return false;
            }
        }

        /// <summary>
        /// Determines whether a physical path is inside the virtual root folder.
        /// </summary>
        /// <param name="physicalPath">The physical path to check.</param>
        /// <param name="root">The virtual root folder.</param>
        /// <returns><c>true</c> if the path is the root folder or inside it; otherwise <c>false</c>.</returns>
        private bool IsPhysicalPathWithinRoot( string physicalPath, string root )
        {
            if ( root.IsNullOrWhiteSpace() )
            {
                return false;
            }

            try
            {
                var physicalRoot = RockApp.Current.MapPath( root );

                return Rock.Utility.FileUtilities.IsPathWithinFolder( physicalPath, physicalRoot );
            }
            catch ( Exception )
            {
                return false;
            }
        }

        /// <summary>
        /// Gets the path of a local file or folder relative to the web root,
        /// after the path has been fully resolved.
        /// </summary>
        /// <param name="physicalPath">The physical path.</param>
        /// <returns>The resolved path relative to the web root, or <c>null</c> if it is not inside the web root.</returns>
        private string GetResolvedWebRootRelativePath( string physicalPath )
        {
            try
            {
                var physicalWebRoot = Path.GetFullPath( RockApp.Current.MapPath( "~/" ) ).TrimEnd( '/', '\\' );
                var fullPath = Path.GetFullPath( physicalPath ).TrimEnd( '/', '\\' );

                if ( !Rock.Utility.FileUtilities.IsPathWithinFolder( fullPath, physicalWebRoot ) )
                {
                    return null;
                }

                return fullPath.Substring( physicalWebRoot.Length ).TrimStart( '/', '\\' );
            }
            catch ( Exception )
            {
                return null;
            }
        }

        /// <summary>
        /// Determines whether the resolved local folder is a restricted folder.
        /// </summary>
        /// <param name="physicalPath">The physical path of the folder.</param>
        /// <returns><c>true</c> if the folder is restricted; otherwise <c>false</c>.</returns>
        private bool IsRestrictedLocalFolder( string physicalPath )
        {
            var relativePath = GetResolvedWebRootRelativePath( physicalPath );

            if ( relativePath == null )
            {
                return false;
            }

            // Short (8.3) folder names contain "~" and would not match the
            // restricted folder names, so treat them as restricted.
            return relativePath.Contains( "~" ) || IsRestrictedFolder( relativePath );
        }

        /// <summary>
        /// Determines whether the resolved local path is in a folder that
        /// files and folders can't be placed in.
        /// </summary>
        /// <param name="physicalPath">The physical path.</param>
        /// <returns><c>true</c> if the path is upload restricted; otherwise <c>false</c>.</returns>
        private bool IsUploadRestrictedLocalPath( string physicalPath )
        {
            var relativePath = GetResolvedWebRootRelativePath( physicalPath );

            if ( relativePath == null )
            {
                return false;
            }

            // Short (8.3) folder names contain "~" and would not match the
            // restricted folder names, so treat them as restricted.
            if ( relativePath.Contains( "~" ) )
            {
                return true;
            }

            return new[] { "Bin", "App_Code" }.Any( a => relativePath.Equals( a, StringComparison.OrdinalIgnoreCase )
                || relativePath.StartsWith( a + "\\", StringComparison.OrdinalIgnoreCase ) );
        }

        /// <summary>
        /// Determines whether the local asset is the root folder itself.
        /// </summary>
        /// <param name="asset">The local asset.</param>
        /// <returns><c>true</c> if the asset resolves to its root folder or the path can't be resolved; otherwise <c>false</c>.</returns>
        private bool IsLocalRootFolder( AssetManagerAsset asset )
        {
            try
            {
                var physicalPath = RockApp.Current.MapPath( asset.FullPath );
                var physicalRoot = RockApp.Current.MapPath( asset.Root );

                return Rock.Utility.FileUtilities.IsPathWithinFolder( physicalRoot, physicalPath );
            }
            catch ( Exception )
            {
                return true;
            }
        }

        /// <summary>
        /// Determines whether the name is a valid name for a file in the file
        /// manager. The name cannot include a folder and its type must be
        /// allowed for content files.
        /// </summary>
        /// <param name="fileName">The name of the file.</param>
        /// <returns><c>true</c> if the name is valid; otherwise <c>false</c>.</returns>
        private bool IsValidAssetFileName( string fileName )
        {
            if ( fileName.IsNullOrWhiteSpace() || fileName == "." || fileName == ".." )
            {
                return false;
            }

            if ( fileName.IndexOfAny( Path.GetInvalidFileNameChars() ) >= 0 )
            {
                return false;
            }

            return Rock.Utility.FileUtilities.IsFileTypeAllowed( fileName );
        }

        /// <summary>
        /// Get a (tree) list of all the folders in the given root folder of the local file system, along with their children if they are in the given list of expanded folders.
        /// </summary>
        /// <returns>A (tree) list of all the child folders and an updated version of the given expanded folders list.</returns>
        private (AssetManagerTreeItemBag, List<string> updatedExpandedFolders) GetRootFolder( string encryptedRootFolder, List<string> expandedFolders, AssetManagerAsset selectedFolder, bool userSpecificRoot )
        {
            if ( encryptedRootFolder.IsNullOrWhiteSpace() )
            {
                // Set root to default
                encryptedRootFolder = Rock.Security.Encryption.EncryptRootFolder( "~/Content/" );
            }

            var rootAssetKey = $"0,{encryptedRootFolder},,True";
            var parsedAsset = ParseAssetKey( rootAssetKey );

            if ( parsedAsset == null || parsedAsset.Root.IsNullOrWhiteSpace() )
            {
                return (null, null);
            }

            // ensure that the folder is formatted to be relative to web root
            if ( !parsedAsset.Root.StartsWith( "~/" ) )
            {
                parsedAsset.Root = "~/" + parsedAsset.Root;
            }

            if ( userSpecificRoot )
            {
                var username = RockRequestContext.CurrentUser.UserName;
                parsedAsset.Root = parsedAsset.Root.EnsureTrailingForwardslash() + username.EnsureTrailingForwardslash();
                encryptedRootFolder = Rock.Security.Encryption.EncryptRootFolder( parsedAsset.Root );
                parsedAsset.EncryptedRoot = encryptedRootFolder;
            }

            // If the selected folder is using this asset provider, then use its existing encrypted folder value instead or re-encrypting
            if ( selectedFolder != null && selectedFolder.ProviderId == 0 && selectedFolder.Root == parsedAsset.Root )
            {
                encryptedRootFolder = selectedFolder.EncryptedRoot;
                parsedAsset.EncryptedRoot = selectedFolder.EncryptedRoot;
            }

            var localRoot = RockApp.Current.MapPath( parsedAsset.Root );

            if ( !Directory.Exists( localRoot ) )
            {
                try
                {
                    Directory.CreateDirectory( localRoot );
                }
                catch
                {
                    // intentionally ignore the exception. It'll be handled later.
                }
            }

            if ( Directory.Exists( localRoot ) && !IsHiddenFolder( localRoot ) )
            {
                var updatedExpandedFolders = new List<string>();

                var folder = new DirectoryInfo( localRoot );
                var hasChildren = false;
                var folderKey = $"0,{encryptedRootFolder},,True";

                try
                {
                    var subDirectoryList = Directory.GetDirectories( localRoot )
                        .Where( dir => !IsHiddenFolder( dir ) )
                        .ToList();
                    hasChildren = subDirectoryList.Any();
                }
                catch ( Exception )
                {
                    // Empty. Just mark as having no children.
                }

                var folderBag = new AssetManagerTreeItemBag
                {
                    Text = folder.Name,
                    Value = folderKey,
                    IconCssClass = "ti ti-folder",
                    HasChildren = hasChildren,
                    UnencryptedRoot = parsedAsset.Root
                };

                if ( hasChildren && expandedFolders.Contains( $"0,{parsedAsset.Root}" ) )
                {
                    updatedExpandedFolders.Add( folderKey );
                    var (children, exFolders) = GetChildFolders( parsedAsset, expandedFolders );

                    folderBag.Children = children;

                    if ( exFolders?.Any() ?? false )
                    {
                        updatedExpandedFolders.AddRange( exFolders );
                    }
                }

                return (folderBag, updatedExpandedFolders);
            }

            return (null, null);
        }

        /// <summary>
        /// Get a list of all the folders in the given folder of the local file system, along with their children if they are in the given list of expanded folders.
        /// </summary>
        /// <returns>A list of all the child folders and an updated version of the given expanded folders list.</returns>
        private (List<TreeItemBag>, List<string> updatedExpandedFolders) GetChildFolders( AssetManagerAsset asset, List<string> expandedFolders )
        {
            var tree = new List<TreeItemBag>();
            var updatedExpandedFolders = new List<string>();

            if ( asset.Root.IsNullOrWhiteSpace() )
            {
                return (null, null);
            }

            // ensure that the folder is formatted to be relative to web root
            if ( !asset.Root.StartsWith( "~/" ) )
            {
                asset.Root = "~/" + asset.Root;
            }

            var localRoot = RockApp.Current.MapPath( asset.Root );
            var localPath = RockApp.Current.MapPath( asset.FullDirectoryPath );
            var subDirectories = Directory.GetDirectories( localPath ).OrderBy( a => a ).ToList();

            foreach ( var subDir in subDirectories )
            {
                if ( !IsHiddenFolder( subDir ) )
                {
                    var subDirInfo = new DirectoryInfo( subDir );
                    var hasChildren = false;
                    var subDirKey = $"0,{asset.EncryptedRoot},{subDir.Replace( localRoot, string.Empty ).Replace( "\\", "/" )}/";
                    var subDirAsset = ParseAssetKey( subDirKey );

                    try
                    {
                        var childDirectories = Directory.GetDirectories( subDir )
                            .Where( dir => !IsHiddenFolder( dir ) )
                            .ToList();
                        hasChildren = childDirectories.Any();
                    }
                    catch ( Exception )
                    {
                        // Empty. Just mark as having no children.
                    }

                    var subDirItemBag = new AssetManagerTreeItemBag
                    {
                        Text = subDirInfo.Name,
                        Value = subDirKey,
                        IconCssClass = "ti ti-folder",
                        HasChildren = hasChildren,
                        UnencryptedRoot = asset.Root
                    };

                    if ( hasChildren && subDirAsset != null && expandedFolders.Contains( $"0,{subDirAsset.FullDirectoryPath}" ) )
                    {
                        updatedExpandedFolders.Add( subDirKey );

                        var (children, exFolders) = GetChildFolders( subDirAsset, expandedFolders );

                        subDirItemBag.Children = children;

                        if ( exFolders?.Any() ?? false )
                        {
                            updatedExpandedFolders.AddRange( exFolders );
                        }
                    }

                    tree.Add( subDirItemBag );
                }
            }

            return (tree, updatedExpandedFolders);
        }

        /// <summary>
        /// Get a list of all files in the given folder. If browseMode is "image", only return the images. Also return any restrictions for the folder.
        /// </summary>
        /// <param name="asset">An asset model representing the folder that the files are in.</param>
        /// <param name="browseMode">"image" or "doc", which determines whether to filter for only images or get all files.</param>
        /// <returns>An object containing the list of files as well as flags for restrictions on the folder.</returns>
        private AssetManagerGetFilesResultsBag<Asset> GetFilesInFolder( AssetManagerAsset asset, string browseMode /* image or doc */ )
        {
            var physicalRootFolder = RockApp.Current.MapPath( asset.Root );
            var physicalFolder = RockApp.Current.MapPath( asset.FullDirectoryPath );

            var fileTypeWhiteList = "*.*";
            var fileList = new List<string>();
            var files = new List<Asset>();

            if ( browseMode == "image" )
            {
                string imageFileTypeWhiteList = GlobalAttributesCache.Get().GetValue( "ContentImageFiletypeWhitelist" );
                if ( imageFileTypeWhiteList.IsNotNullOrWhiteSpace() )
                {
                    fileTypeWhiteList = imageFileTypeWhiteList;
                }
            }

            // Directory.GetFiles doesn't support multiple patterns, so we'll do one at a time
            List<string> fileFilters = fileTypeWhiteList.Split( new char[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries )
                .Select( s => s = "*." + s.TrimStart( new char[] { '*', ' ' } ).TrimStart( '.' ) ) // ensure that the filter starts with '*.'
                .ToList();

            foreach ( var filter in fileFilters )
            {
                fileList.AddRange( Directory.GetFiles( physicalFolder, filter ).OrderBy( a => a ).ToList() );
            }

            foreach ( var filePath in fileList )
            {
                var file = new Asset();

                var fileInfo = new FileInfo( Path.Combine( physicalFolder, filePath ) );
                string fileName = Path.GetFileName( filePath ).Replace( "'", "&#39;" );
                string relativeFilePath = filePath.Replace( physicalRootFolder, string.Empty );
                string rootRelativePath = asset.Root.TrimEnd( '/', '\\' ) + "/" + relativeFilePath.TrimStart( '/', '\\' ).Replace( "\\", "/" );
                string thumbUrl = RockApp.Current.ResolveRockUrl( "~/api/FileBrowser/GetFileThumbnail?relativeFilePath=" + System.Web.HttpUtility.UrlEncode( rootRelativePath ) + "&rootFolder=" + System.Web.HttpUtility.UrlEncode( asset.EncryptedRoot ) );
                string downloadUrl = RockApp.Current.ResolveRockUrl( rootRelativePath );

                file = new Asset
                {
                    AssetStorageProviderId = 0,
                    Name = fileInfo.Name,
                    Key = rootRelativePath,
                    Uri = downloadUrl,
                    Type = AssetType.File,
                    IconPath = thumbUrl,
                    LastModifiedDateTime = fileInfo.LastWriteTime,
                    FileSize = fileInfo.Length
                };

                files.Add( file );
            }

            return new AssetManagerGetFilesResultsBag<Asset>
            {
                Files = files,
                IsFolderRestricted = IsRestrictedFolder( asset.FullPath ),
                IsFolderUploadRestricted = IsUploadRestrictedFolder( asset.FullPath )
            };
        }

        /// <summary>
        /// Get a tree of all the asset storage providers
        /// </summary>
        /// <returns>A tree of all the asset storage providers</returns>
        private (List<TreeItemBag>, List<string> updatedExpandedFolders) GetAssetStorageProviders( List<string> expandedFolders, AssetManagerAsset selectedFolder )
        {
            var providers = AssetStorageProviderCache.All()
                .Where( a => a.EntityTypeId.HasValue && a.IsActive && a.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) );
            var tree = new List<TreeItemBag>();
            var updatedExpandedFolders = new List<string>();

            foreach ( var provider in providers )
            {
                var component = provider.AssetStorageComponent;
                var rootFolder = component.GetRootFolder( provider.ToEntity() );
                var encryptedRootFolder = EncryptAssetStorageProviderRoot( provider.Id, rootFolder );

                // If the selected folder is using this asset provider, then use its existing encrypted folder value instead or re-encrypting
                if ( selectedFolder != null && selectedFolder.ProviderId == provider.Id && selectedFolder.Root == rootFolder )
                {
                    encryptedRootFolder = selectedFolder.EncryptedRoot;
                }

                var providerBag = new AssetManagerTreeItemBag
                {
                    Text = provider.Name,
                    Value = $"{provider.Id},{encryptedRootFolder},,{true}",
                    IconCssClass = component.IconCssClass,
                    HasChildren = true,
                    UnencryptedRoot = rootFolder
                };

                if ( expandedFolders.Contains( $"{provider.Id},{rootFolder}" ) )
                {
                    var (children, exFolders) = GetChildrenOfAsset( ParseAssetKey( providerBag.Value ), expandedFolders );
                    providerBag.Children = children;
                    providerBag.ChildCount = children?.Count ?? 0;

                    if ( providerBag.ChildCount == 0 )
                    {
                        providerBag.HasChildren = false;
                    }
                    else
                    {
                        updatedExpandedFolders.Add( providerBag.Value );
                        updatedExpandedFolders.AddRange( exFolders );
                    }
                }

                tree.Add( providerBag );
            }

            return (tree, updatedExpandedFolders);
        }

        /// <summary>
        /// Get the child folders of the given parent folder asset.
        /// </summary>
        /// <param name="parentAsset">Parent of the children we want to get.</param>
        /// <param name="expandedFolders">A list of expanded folders that gets updated with the correct encrypted roots.</param>
        /// <returns>The child folders and a list of folders that got updated from the expandedFolders list.</returns>
        private (List<TreeItemBag> children, List<string> updatedExpandedFolders) GetChildrenOfAsset( AssetManagerAsset parentAsset, List<string> expandedFolders )
        {
            var tree = new List<TreeItemBag>();
            var updatedExpandedFolders = new List<string>();

            var (provider, component) = GetAssetStorageProvider( parentAsset.ProviderId.Value );

            if ( provider == null || component == null )
            {
                return (tree, updatedExpandedFolders);
            }

            var compontentRoot = component.GetRootFolder( provider.ToEntity() );
            compontentRoot = compontentRoot.TrimEnd( '/', '\\' ) + "/";

            // Cannot request assets from a root other than the configured one
            if ( compontentRoot != parentAsset.Root )
            {
                return (tree, updatedExpandedFolders);
            }

            var asset = new Asset { Type = AssetType.Folder, Key = parentAsset.FullPath.TrimStart( '/', '\\' ) ?? string.Empty };
            var folders = component.ListFoldersInFolder( provider.ToEntity(), asset );

            foreach ( Asset folder in folders )
            {
                // If there's a folder with a name that has slashes, exclude it because it causes issues with trying to load its children
                // and it's invalid according to our folder name rules
                if ( folder.Name.Contains( "/" ) )
                {
                    continue;
                }

                var folderBag = new AssetManagerTreeItemBag
                {
                    Text = folder.Name,
                    Value = $"{parentAsset.ProviderId},{parentAsset.EncryptedRoot},{Path.Combine( parentAsset.SubPath, folder.Name ).TrimEnd( '/', '\\' ) + "/"}",
                    IconCssClass = "ti ti-folder",
                    // Verifying if it has any children is slow, so we just say true and it gets fixed
                    // on the client when attempting to expand children
                    HasChildren = true,
                    UnencryptedRoot = parentAsset.Root
                };


                if ( expandedFolders?.Contains( $"{parentAsset.ProviderId},{folder.Key}" ) ?? false )
                {
                    var (children, exFolders) = GetChildrenOfAsset( ParseAssetKey( folderBag.Value ), expandedFolders );
                    folderBag.Children = children;
                    folderBag.ChildCount = children?.Count ?? 0;

                    if ( folderBag.ChildCount == 0 )
                    {
                        folderBag.HasChildren = false;
                    }
                    else
                    {
                        updatedExpandedFolders.Add( folderBag.Value );
                        updatedExpandedFolders.AddRange( exFolders );
                    }
                }

                tree.Add( folderBag );
            }

            return (tree, updatedExpandedFolders);
        }

        /// <summary>
        /// Normalizes a virtual path so that equivalent paths can be compared.
        /// Backslashes become forward slashes, and repeated slashes and "./"
        /// segments are removed.
        /// </summary>
        /// <param name="path">The virtual path.</param>
        /// <returns>The normalized virtual path.</returns>
        private static string NormalizeVirtualPath( string path )
        {
            var segments = path.Replace( '\\', '/' )
                .Split( new[] { '/' }, StringSplitOptions.RemoveEmptyEntries )
                .Where( s => s != "." );

            return string.Join( "/", segments );
        }

        private List<string> GetRecursiveFolders( string directoryPath, string physicalRootFolder, string excludedFolder )
        {
            // If this is a hidden folder, don't show it.
            if ( IsHiddenFolder( directoryPath ) || directoryPath == excludedFolder )
            {
                return new List<string>();
            }

            DirectoryInfo directoryInfo = new DirectoryInfo( directoryPath );
            string relativeFolderPath = directoryPath.Replace( physicalRootFolder, string.Empty );

            var folders = new List<string> { string.IsNullOrEmpty( relativeFolderPath ) ? "/" : relativeFolderPath.Replace( "\\", "/" ) };

            List<string> subDirectoryList = Directory.GetDirectories( directoryPath ).OrderBy( a => a ).ToList();

            foreach ( var subDirectoryPath in subDirectoryList )
            {
                folders.AddRange( GetRecursiveFolders( subDirectoryPath, physicalRootFolder, excludedFolder ) );
            }

            return folders;
        }

        /// <summary>
        /// Determines whether the given folder name is a valid folder name.
        /// </summary>
        /// <param name="folderName">Name of the rename folder.</param>
        /// <returns>True if folderName is valid, false otherwise</returns>
        private bool IsValidAssetFolderName( string folderName )
        {
            Regex regularExpression = new Regex( @"^[^*/><?\\\\|:,~]+$" );
            var isValid = regularExpression.IsMatch( folderName );

            var invalidChars = Path.GetInvalidPathChars().ToList();
            invalidChars.Add( '\\' );
            invalidChars.Add( '/' );
            invalidChars.Add( '~' );

            isValid = isValid && !( folderName.ToList().Any( a => invalidChars.Contains( a ) ) || folderName.StartsWith( ".." ) || folderName.EndsWith( "." ) );

            return isValid;
        }

        /// <summary>
        /// Whether the folder at the given path should be hidden from the file manager.
        /// </summary>
        /// <param name="localPathName"></param>
        /// <returns>True if the folder at the given path should be hidden from the file manager, otherwise false.</returns>
        private bool IsHiddenFolder( string localPathName )
        {
            var hiddenFolders = new List<string> { "Content\\ASM_Thumbnails" };
            return hiddenFolders.Any( a => localPathName.IndexOf( a, StringComparison.OrdinalIgnoreCase ) > -1 );
        }

        /// <summary>
        /// Whether the folder at the given path name is restricted from certain actions.
        /// </summary>
        /// <param name="pathName"></param>
        /// <returns>True if the folder at the given path name is restricted from certain actions, otherwise false.</returns>
        private bool IsRestrictedFolder( string pathName )
        {
            var restrictedFolders = new List<string>()
            {
                "Bin",
                "App_Data",
                "App_Code",
                "App_Browsers",
                "Assets",
                "Blocks",
                "Content",
                "Plugins",
                "Scripts",
                "SqlServerTypes",
                "Styles",
                "Themes",
                "Webhooks"
            };

            pathName = pathName.TrimStart( '~' ).TrimStart( '/', '\\' ).TrimEnd( '/', '\\' );

            return restrictedFolders.Contains( pathName, StringComparer.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Whether the folder at the given path name is restricted from certain types of uploads.
        /// </summary>
        /// <param name="pathName"></param>
        /// <returns>True if the folder at the given path name is restricted from certain types of uploads, otherwise false.</returns>
        private bool IsUploadRestrictedFolder( string pathName )
        {
            var restrictedFolders = new List<string>()
            {
                "Bin",
                "App_Code"
            };

            pathName = pathName.TrimStart( '~' ).TrimStart( '/', '\\' ).TrimEnd( '/', '\\' );

            return restrictedFolders.Any( a => pathName.StartsWith( a, StringComparison.OrdinalIgnoreCase ) );
        }

        #endregion

        #region Asset Storage Provider Picker

        /// <summary>
        /// Gets the asset storage providers that can be displayed in the asset storage provider picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the asset storage providers.</returns>
        [HttpPost]
        [Route( "AssetStorageProviderPickerGetAssetStorageProviders" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [Rock.SystemGuid.RestActionGuid( "665EDE0C-1FEA-4421-B355-4D4F72B7E26E" )]
        public IActionResult AssetStorageProviderPickerGetAssetStorageProviders( [FromBody] AssetStorageProviderPickerGetAssetStorageProvidersOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var items = AssetStorageProviderCache.All()
                    .Where( a => a.EntityTypeId.HasValue && a.IsActive )
                    .OrderBy( a => a.Name )
                    .ToListItemBagList();

                return Ok( items );
            }
        }

        #endregion

        #region Attribute Matrix Editor

        /// <summary>
        /// Take the public edit values for a given matrix item and convert them to public viewing values.
        /// </summary>
        /// <param name="options">The options that describe the attributes and their public edit values.</param>
        /// <returns>The public edit values and the public viewing values.</returns>
        [HttpPost]
        [Route( "AttributeMatrixEditorNormalizeEditValue" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK )]
        [Rock.SystemGuid.RestActionGuid( "1B7BA1CB-6D3F-4DE7-AC02-EAAADF89C7ED" )]
        public IActionResult AttributeMatrixEditorNormalizeEditValue( [FromBody] AttributeMatrixEditorNormalizeEditValueOptionsBag options )
        {
            if ( options?.Attributes == null || options.AttributeValues == null )
            {
                return BadRequest( "Invalid options." );
            }

            // Only matrix item attributes may be converted here. Otherwise any
            // attribute's value conversion, including one that saves data, could
            // be run by an anonymous caller.
            var matrixItemEntityTypeId = EntityTypeCache.GetId<AttributeMatrixItem>();

            foreach ( var attribute in options.Attributes )
            {
                var attributeCache = attribute.Value != null ? AttributeCache.Get( attribute.Value.AttributeGuid ) : null;

                if ( attributeCache == null || attributeCache.EntityTypeId != matrixItemEntityTypeId )
                {
                    return BadRequest( "Invalid attribute." );
                }
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var publicValues = options.Attributes.ToDictionary( a => a.Key, a =>
                {
                    var attr = AttributeCache.Get( a.Value.AttributeGuid );

                    var privateValue = PublicAttributeHelper.GetPrivateValue( attr, options.AttributeValues.GetValueOrDefault( a.Key, "" ) );
                    var publicValue = PublicAttributeHelper.GetPublicValueForView( attr, privateValue );
                    return publicValue;
                } );

                return Ok( new
                {
                    ViewValues = publicValues,
                    EditValues = options.AttributeValues
                } );
            }
        }

        #endregion

        #region Audit Detail

        /// <summary>
        /// Gets the audit details about the entity.
        /// </summary>
        /// <param name="options">The options that describe which entity to be audited.</param>
        /// <returns>A <see cref="EntityAuditBag"/> that contains the requested information.</returns>
        [HttpPost]
        [Route( "AuditDetailGetAuditDetails" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( EntityAuditBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "714D83C9-96E4-49D7-81AF-2EED7D5CCD56" )]
        public IActionResult AuditDetailGetAuditDetails( [FromBody] AuditDetailGetAuditDetailsOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // Get the entity type identifier to use to lookup the entity.
                var entityType = EntityTypeCache.Get( options.EntityTypeGuid )?.GetEntityType();

                if ( entityType == null )
                {
                    return NotFound();
                }

                var entity = Reflection.GetIEntityForEntityType( entityType, options.EntityKey, rockContext ) as IModel;

                if ( entity == null )
                {
                    return NotFound();
                }

                // If the entity can be secured, ensure the person has access to it.
                if ( entity is ISecured securedEntity )
                {
                    // Require EDIT access to the entity itself or VIEW access
                    // to the entity via a security grant token. The EDIT
                    // requirement helps cover situations where the entity type
                    // does not have default security applied and is thus open
                    // to all users. The grant remains at VIEW permissive.
                    var isAuthorized = securedEntity.IsAuthorized( Security.Authorization.EDIT, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( entity, Security.Authorization.VIEW ) == true;

                    if ( !isAuthorized )
                    {
                        return Unauthorized();
                    }
                }

                return Ok( entity.GetEntityAuditBag() );
            }
        }

        #endregion

        #region Badge Component Picker

        /// <summary>
        /// Gets the badge components that can be displayed in the badge component picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the badge components.</returns>
        [HttpPost]
        [Route( "BadgeComponentPickerGetBadgeComponents" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "ABDFC10F-BCCC-4AF1-8DB3-88A26862485D" )]
        public IActionResult BadgeComponentPickerGetEntityTypes( [FromBody] BadgeComponentPickerGetBadgeComponentsOptionsBag options )
        {
            var componentsList = GetComponentListItems( "Rock.Badge.BadgeContainer, Rock", ( Component component ) =>
            {
                var badgeComponent = component as BadgeComponent;
                var entityType = EntityTypeCache.Get( options.EntityTypeGuid.GetValueOrDefault() )?.Name;

                return badgeComponent != null && badgeComponent.DoesApplyToEntityType( entityType );
            } );

            return Ok( componentsList );
        }

        #endregion

        #region Badge Control

        /// <summary>
        /// Get a rendered badge matching the given options
        /// </summary>
        /// <param name="options">The options that describe the badge to load.</param>
        /// <returns>The HTML of a specified badge.</returns>
        [HttpPost]
        [Route( "BadgeControlGetBadge" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( RenderedBadgeBag ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "D9840506-7251-4F41-A1B2-D3168FB3AFDA" )]
        public IActionResult BadgeControlGetBadge( [FromBody] BadgeControlGetBadgeOptionsBag options )
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityTypeCache = EntityTypeCache.Get( options.EntityTypeGuid, rockContext );
                var entityType = entityTypeCache?.GetEntityType();
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // Verify that we found the entity type.
                if ( entityType == null )
                {
                    return BadRequest( "Unknown entity type." );
                }

                // Load the entity and verify we got one.
                var entity = Rock.Reflection.GetIEntityForEntityType( entityType, options.EntityKey, false, rockContext );

                if ( entity == null )
                {
                    return NotFound();
                }

                // If the entity can be secured, ensure the person has access to it.
                if ( entity is ISecured securedEntity )
                {
                    var isAuthorized = securedEntity.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( entity, Security.Authorization.VIEW ) == true;

                    if ( !isAuthorized )
                    {
                        return Unauthorized();
                    }
                }

                if ( entity is Person badgePerson )
                {
                    var isCurrentPerson = badgePerson.Id == RockRequestContext.CurrentPerson.Id;
                    var isPersonGranted = grant?.IsAccessGranted( badgePerson, Security.Authorization.VIEW ) == true;

                    if ( !isCurrentPerson && !isPersonGranted )
                    {
                        return Unauthorized();
                    }
                }

                BadgeCache badge = BadgeCache.Get( options.BadgeTypeGuid );

                if ( badge == null || badge.EntityTypeId.Value != entityTypeCache.Id )
                {
                    return NotFound();
                }

                var isBadgeAuthorized = badge.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson )
                    || grant?.IsAccessGranted( badge, Security.Authorization.VIEW ) == true;

                if ( !isBadgeAuthorized )
                {
                    return Unauthorized();
                }

#if NETFRAMEWORK
                // Make the current person available to Lava so badges that
                // check security (such as the Attribute filter) evaluate it
                // against the person viewing the badge.
                System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif

                return Ok( badge.RenderBadge( entity ) );
            }
        }

        #endregion

        #region Badge List

        /// <summary>
        /// Get the rendered badge information for a specific entity.
        /// </summary>
        /// <param name="options">The options that describe which badges to render.</param>
        /// <returns>A collection of <see cref="RenderedBadgeBag"/> objects.</returns>
        [HttpPost]
        [Route( "BadgeListGetBadges" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( RenderedBadgeBag ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "34387B98-BF7E-4000-A28A-24EA08605285" )]
        public IActionResult BadgeListGetBadges( [FromBody] BadgeListGetBadgesOptionsBag options )
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityTypeCache = EntityTypeCache.Get( options.EntityTypeGuid, rockContext );
                var entityType = entityTypeCache?.GetEntityType();
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // Verify that we found the entity type.
                if ( entityType == null )
                {
                    return BadRequest( "Unknown entity type." );
                }

                // Load the entity and verify we got one.
                var entity = Rock.Reflection.GetIEntityForEntityType( entityType, options.EntityKey, false, rockContext );

                if ( entity == null )
                {
                    return NotFound();
                }

                // If the entity can be secured, ensure the person has access to it.
                if ( entity is ISecured securedEntity )
                {
                    var isAuthorized = securedEntity.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( entity, Security.Authorization.VIEW ) == true;

                    if ( !isAuthorized )
                    {
                        return Unauthorized();
                    }
                }

                if ( entity is Person badgePerson )
                {
                    var isCurrentPerson = badgePerson.Id == RockRequestContext.CurrentPerson.Id;
                    var isPersonGranted = grant?.IsAccessGranted( badgePerson, Security.Authorization.VIEW ) == true;

                    if ( !isCurrentPerson && !isPersonGranted )
                    {
                        return Unauthorized();
                    }
                }

                List<BadgeCache> badges;

                // Load the list of badges that were requested or all badges
                // if no specific badges were requested.
                if ( options.BadgeTypeGuids != null && options.BadgeTypeGuids.Any() )
                {
                    badges = options.BadgeTypeGuids
                        .Select( g => BadgeCache.Get( g ) )
                        .Where( b => b != null )
                        .ToList();
                }
                else
                {
                    badges = BadgeCache.All()
                        .Where( b => !b.EntityTypeId.HasValue || b.EntityTypeId.Value == entityTypeCache.Id )
                        .ToList();
                }

                // Filter out any badges that don't apply to the entity or are not
                // authorized by the person to be viewed.
                badges = badges.Where( b => b.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( b, Security.Authorization.VIEW ) == true )
                    .ToList();

#if NETFRAMEWORK
                // Make the current person available to Lava so badges that
                // check security (such as the Attribute filter) evaluate it
                // against the person viewing the badge.
                System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif

                // Render all the badges and then filter out any that are empty.
                var badgeResults = badges.Select( b => b.RenderBadge( entity ) )
                    .Where( b => b.Html.IsNotNullOrWhiteSpace() || b.JavaScript.IsNotNullOrWhiteSpace() )
                    .ToList();

                return Ok( badgeResults );
            }
        }

        #endregion

        #region Badge Picker

        /// <summary>
        /// Get the list of Badge types for use in a Badge Picker.
        /// </summary>
        /// <returns>A list of badge types.</returns>
        [HttpPost]
        [Route( "BadgePickerGetBadges" )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "6D50B8E4-985E-4AC6-B491-74B827108882" )]
        public IActionResult BadgePickerGetBadges( [FromBody] BadgePickerGetBadgesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var badges = BadgeCache.All().ToList();

                // Filter out any badges that don't apply to the entity or are not
                // authorized by the person to be viewed.
                var badgeList = badges.Where( b => b.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( b, Security.Authorization.VIEW ) == true )
                    .Select( b => new ListItemBag { Text = b.Name, Value = b.Guid.ToString() } )
                    .ToList();

                return Ok( badgeList );
            }
        }

        #endregion

        #region Binary File Picker

        /// <summary>
        /// Gets the binary files that can be displayed in the binary file picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the binary files.</returns>
        [HttpPost]
        [Route( "BinaryFilePickerGetBinaryFiles" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "9E5F190E-91FD-4E50-9F00-8B4F9DBD874C" )]
        public IActionResult BinaryFilePickerGetBinaryFiles( [FromBody] BinaryFilePickerGetBinaryFilesOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                // Check that user has access to view the BinaryFileType.
                var authorizedFileTypeGuids = GetAuthorizedBinaryFileTypes( rockContext ).Select( t => t.Guid );
                if ( !authorizedFileTypeGuids.Contains( options.BinaryFileTypeGuid ) )
                {
                    return NotFound();
                }

                var binaryFileTypeCache = BinaryFileTypeCache.Get( options.BinaryFileTypeGuid, rockContext );

                // For additional security we require an explicit grant rule on
                // the binary file type to enable this picker.
                if ( binaryFileTypeCache == null || grant?.IsAccessGranted( binaryFileTypeCache, Authorization.VIEW ) != true )
                {
                    return Unauthorized();
                }

                var items = new BinaryFileService( rockContext )
                    .Queryable()
                    .Where( f => f.BinaryFileType.Guid == options.BinaryFileTypeGuid && !f.IsTemporary )
                    .OrderBy( f => f.FileName )
                    .Select( t => new ListItemBag
                    {
                        Value = t.Guid.ToString(),
                        Text = t.FileName
                    } )
                    .ToList();

                return Ok( items );
            }
        }

        #endregion

        #region Binary File Type Picker

        /// <summary>
        /// Gets the binary file types that can be displayed in the binary file type picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the binary file types.</returns>
        [HttpPost]
        [Route( "BinaryFileTypePickerGetBinaryFileTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "C93E5A06-82DE-4475-88B8-B173C03BFB50" )]
        public IActionResult BinaryFileTypePickerGetBinaryFileTypes( [FromBody] BinaryFileTypePickerGetBinaryFileTypesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var items = GetAuthorizedBinaryFileTypes( rockContext )
                    .OrderBy( f => f.Name )
                    .Select( t => new ListItemBag
                    {
                        Value = t.Guid.ToString(),
                        Text = t.Name
                    } )
                    .ToList();

                return Ok( items );
            }
        }

        /// <summary>
        /// Gets a list of <see cref="BinaryFileType"/>s that do not require view security and/or the current authenticated user is permitted to view.
        /// </summary>
        /// <param name="rockContext">The <see cref="RockContext"/>.</param>
        /// <returns></returns>
        private List<BinaryFileType> GetAuthorizedBinaryFileTypes( RockContext rockContext )
        {
            var fileTypeQry = new BinaryFileTypeService( rockContext ).Queryable();
            var fileTypesWithoutViewSecurity = fileTypeQry.Where( t => !t.RequiresViewSecurity ).ToList();

            var person = GetPerson( rockContext );
            if ( person == null )
            {
                return fileTypesWithoutViewSecurity;
            }

            var fileTypesWithViewSecurity = fileTypeQry
                .Where( t => t.RequiresViewSecurity )
                .ToList()
                .Where( t => t.IsAuthorized( Authorization.VIEW, person ) )
                .ToList();

            return fileTypesWithViewSecurity.Concat( fileTypesWithoutViewSecurity ).ToList();
        }

        #endregion

        #region Block Template Picker

        /// <summary>
        /// Gets the templates that can be displayed in the block template picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="BlockTemplatePickerGetBlockTemplatesResultsBag"/> objects that represent the block templates.</returns>
        [HttpPost]
        [Route( "BlockTemplatePickerGetBlockTemplates" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<BlockTemplatePickerGetBlockTemplatesResultsBag> ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "f52a9356-9f05-42f4-a568-a2fc4baef2de" )]
        public IActionResult BlockTemplatePickerGetBlockTemplates( [FromBody] BlockTemplatePickerGetBlockTemplatesOptionsBag options )
        {
            if ( !options.TemplateBlockValueGuid.HasValue )
            {
                return BadRequest( "Provide a Template Block Guid" );
            }

            var items = new List<BlockTemplatePickerGetBlockTemplatesResultsBag>();
            var blockTemplateDefinedValue = DefinedValueCache.Get( options.TemplateBlockValueGuid.Value );

            if ( blockTemplateDefinedValue != null )
            {
                var definedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.TEMPLATE );
                definedType.DefinedValues.LoadAttributes();

                foreach ( var item in definedType.DefinedValues )
                {
                    if ( item.GetAttributeValue( "TemplateBlock" ).AsGuid() == blockTemplateDefinedValue.Guid && item.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                    {
                        var iconGuid = item.GetAttributeValue( "Icon" ).AsGuid();
                        var imageUrl = FileUrlHelper.GetImageUrl( iconGuid );

                        items.Add( new BlockTemplatePickerGetBlockTemplatesResultsBag { Guid = item.Guid, Name = item.Value, IconUrl = RockRequestContext.ResolveRockUrl( imageUrl ), Template = item.Description } );
                    }
                }

                return Ok( items );
            }

            return BadRequest( "Provided GUID does not match a Template Block" );
        }

        #endregion

        #region Campus Picker

        /// <summary>
        /// Gets the campuses that can be displayed in the campus picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="CampusPickerItemBag"/> objects that represent the campuses.</returns>
        [HttpPost]
        [Route( "CampusPickerGetCampuses" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( CampusPickerItemBag ) )]
        [Rock.SystemGuid.RestActionGuid( "3D2E0AF9-9E1A-47BD-A1C5-008B6D2A5B22" )]
        public IActionResult CampusPickerGetCampuses( [FromBody] CampusPickerGetCampusesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return Ok( GetCampuses( options, rockContext ) );
            }
        }

        private List<CampusPickerItemBag> GetCampuses( CampusPickerGetCampusesOptionsBag options, RockContext rockContext )
        {
            var items = new CampusService( rockContext )
                .Queryable()
                .OrderBy( f => f.Order )
                .ThenBy( f => f.Name )
                .Select( c => new CampusPickerItemBag
                {
                    Value = c.Guid.ToString(),
                    Text = c.Name,
                    IsActive = c.IsActive ?? true,
                    CampusStatus = c.CampusStatusValue.Guid,
                    CampusType = c.CampusTypeValue.Guid
                } )
                .ToList();

            return items;
        }

        #endregion

        #region Campus Account Amount Picker

        /// <summary>
        /// Gets the accounts that can be displayed in the campus account amount picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="CampusAccountAmountPickerGetAccountsResultItemBag"/> objects that represent the campus accounts.</returns>
        [HttpPost]
        [Route( "CampusAccountAmountPickerGetAccounts" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<CampusAccountAmountPickerGetAccountsResultItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "9833fcd3-30cf-4bab-840a-27ee497ebfb8" )]
        public IActionResult CampusAccountAmountPickerGetAccounts( [FromBody] CampusAccountAmountPickerGetAccountsOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                IQueryable<FinancialAccount> accountsQry;
                var financialAccountService = new FinancialAccountService( rockContext );

                if ( options.SelectableAccountGuids.Any() )
                {
                    accountsQry = financialAccountService.GetByGuids( options.SelectableAccountGuids );
                }
                else
                {
                    accountsQry = financialAccountService.Queryable();
                }

                accountsQry = accountsQry.Where( f =>
                    f.IsActive &&
                    f.IsPublic.HasValue &&
                    f.IsPublic.Value &&
                    ( f.StartDate == null || f.StartDate <= RockDateTime.Today ) &&
                    ( f.EndDate == null || f.EndDate >= RockDateTime.Today ) )
                .OrderBy( f => f.Order );

                var accountsList = accountsQry.AsNoTracking().ToList();

                /*
                    9/29/2025 - N.A.

                    Do not remove these commented lines. They are intentionally left for context and future use.
                    Additional background can be found in the linked task.
                    https://app.asana.com/1/20866866924293/project/1161428632613857/task/1211497216322166?focus=true

                    Reason: Preserved for reference per team decision. See Asana task for details.
                */
                //string accountHeaderTemplate = options.AccountHeaderTemplate;
                //if ( accountHeaderTemplate.IsNullOrWhiteSpace() )
                //{
                //    accountHeaderTemplate = "{{ Account.PublicName }}";
                //}
                string accountHeaderTemplate = "{{ Account.PublicName }}";

                if ( options.OrderBySelectableAccountsIndex )
                {
                    accountsList = accountsList.OrderBy( x => options.SelectableAccountGuids.IndexOf( x.Guid ) ).ToList();
                }

                var items = new List<CampusAccountAmountPickerGetAccountsResultItemBag>();
                var campuses = CampusCache.All();

                foreach ( var account in accountsList )
                {
                    var mergeFields = LavaHelper.GetCommonMergeFields( null, null, new CommonMergeFieldsOptions() );
                    mergeFields.Add( "Account", account );
                    var accountAmountLabel = accountHeaderTemplate.ResolveMergeFields( mergeFields );
                    items.Add( new CampusAccountAmountPickerGetAccountsResultItemBag
                    {
                        Name = accountAmountLabel,
                        Value = account.Guid
                    } );
                }

                return Ok( items );
            }
        }

        #endregion

        #region Captcha

        /// <summary>
        /// Gets the configuration data to use when rendering the Captcha control.
        /// </summary>
        [HttpPost]
        [Route( "CaptchaGetConfiguration" )]
        [Authenticate]
        [ExcludeSecurityActions( Authorization.EXECUTE_READ, Authorization.EXECUTE_WRITE, Authorization.EXECUTE_UNRESTRICTED_READ, Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( CaptchaConfigurationBag ) )]
        [Rock.SystemGuid.RestActionGuid( "A3DC31DC-F568-417A-8E52-F48151D9F2DB" )]
        public IActionResult CaptchaGetConfiguration()
        {
            var mode = SystemSettings.GetValue( SystemSetting.CAPTCHA_MODE )
                .ConvertToEnum<CaptchaMode>( CaptchaMode.Visible );

            var bag = new CaptchaConfigurationBag()
            {
                CaptchaMode = mode
            };

            return Ok( bag );
        }

        /// <summary>
        /// Initializes a new CAPTCHA.
        /// </summary>
        /// <returns>
        /// An <see cref="IActionResult"/> containing a <see cref="CaptchaInitializeResultBag"/> with the CAPTCHA details.
        /// </returns>
        [HttpPost]
        [Route( "CaptchaInitialize" )]
        [Authenticate]
        [ExcludeSecurityActions( Authorization.EXECUTE_READ, Authorization.EXECUTE_WRITE, Authorization.EXECUTE_UNRESTRICTED_READ, Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( CaptchaInitializeResultBag ) )]
        [Rock.SystemGuid.RestActionGuid( "93A2FD36-AEB1-4D95-95C6-668415754238" )]
        public async Task<IActionResult> CaptchaInitialize()
        {
            var result = await RockApp.Current.GetRequiredService<ICaptchaProvider>().InitializeAsync();

            var bag = new CaptchaInitializeResultBag
            {
                Pow = result.Pow == null ? null :
                    new CaptchaInitializeProofOfWorkBag
                    {
                        ChallengeToken = result.Pow.ChallengeToken,
                        ChallengeCount = result.Pow.ChallengeCount,
                        ChallengeDifficulty = result.Pow.ChallengeDifficulty,
                        ChallengeSize = result.Pow.ChallengeSize
                    }
            };

            return Ok( bag );
        }

        /// <summary>
        /// Verifies the CAPTCHA using the provided options and returns the verification result.
        /// </summary>
        /// <param name="options">The options containing the CAPTCHA details to be verified.</param>
        /// <returns>
        /// An <see cref="IActionResult"/> containing a <see cref="CaptchaVerifyResultBag"/> with the verification
        /// status, any error messages, expiration time, and a token if verification is successful.
        /// </returns>
        [HttpPost]
        [Route( "CaptchaVerify" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( CaptchaVerifyResultBag ) )]
        [Rock.SystemGuid.RestActionGuid( "5B81F7C9-461C-4F70-AD04-F2DE203F5763" )]
        public async Task<IActionResult> CaptchaVerify( [FromBody] CaptchaVerifyOptionsBag options )
        {
            var result = await RockApp.Current.GetRequiredService<ICaptchaProvider>().VerifyAsync( new CaptchaVerifyOptions
            {
                PowOptions = options?.PowOptions == null ? null :
                    new CaptchaVerifyProofOfWorkOptions
                    {
                        ChallengeToken = options.PowOptions.ChallengeToken,
                        ChallengeSolutions = options.PowOptions.ChallengeSolutions
                    }
            } );

            var bag = new CaptchaVerifyResultBag
            {
                IsVerified = result.IsVerified,
                Error = result.Error,
                Expires = result.Expires,
                Token = result.Token
            };

            return Ok( bag );
        }

        /// <summary>
        /// Checks a captcha token to see if it is valid.
        /// </summary>
        /// <param name="options">The options that contain the information to be validated.</param>
        [HttpPost]
        [Route( "CaptchaValidateToken" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( CaptchaValidateTokenResultBag ) )]
        [Rock.SystemGuid.RestActionGuid( "3D1EF07D-169A-4394-8871-BCB139818EB5" )]
        public async Task<IActionResult> CaptchaValidateToken( [FromBody] CaptchaValidateTokenOptionsBag options )
        {
            var isTokenValid = await RockApp.Current.GetRequiredService<ICaptchaProvider>().IsTokenValidAsync( options.Token );

            var result = new CaptchaValidateTokenResultBag()
            {
                IsTokenValid = isTokenValid
            };

            return Ok( result );
        }

        #endregion

        #region Categorized Value Picker

        /// <summary>
        /// Gets the child items that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>An object that contains the individual items.</returns>
        [HttpPost]
        [Route( "CategorizedValuePickerGetTree" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( CategorizedValuePickerGetTreeResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "9294f070-e8c8-48da-bd50-076f26200d75" )]
        public IActionResult CategorizedValuePickerGetTree( [FromBody] CategorizedValuePickerGetTreeOptionsBag options )
        {
            // NO Parent -> get roots using DefinedTypeGuid
            // Parent -> get children of ParentGuid
            // Eliminate values not in the LimitTo list

            if ( options.DefinedTypeGuid == null )
            {
                return BadRequest( "Please provide a Defined Type GUID" );
            }

            // Get the Defined Type and associated values.
            var definedType = DefinedTypeCache.Get( options.DefinedTypeGuid );

            if ( definedType == null || !definedType.IsActive )
            {
                return BadRequest( "Please provide a valid Defined Type GUID" );
            }

            if ( !definedType.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var definedValueService = new DefinedValueService( rockContext );
                var definedValues = definedValueService.GetByDefinedTypeGuid( options.DefinedTypeGuid )
                    .Where( x => x.IsActive )
                    .OrderBy( x => x.Order )
                    .ToList();

                // Filter the selectable values.
                if ( options.OnlyIncludeGuids != null && options.OnlyIncludeGuids.Any() )
                {
                    definedValues = definedValues.Where( x => options.OnlyIncludeGuids.Contains( x.Guid ) ).ToList();
                }

                if ( !definedValues.Any() )
                {
                    return NotFound();
                }

                // Get a list of the Categories associated with the Defined Values.
                var categories = new Dictionary<int, Category>();
                var definedValueCategoryIdList = new List<int>();

                foreach ( var definedValue in definedValues )
                {
                    if ( definedValue.CategoryId != null )
                    {
                        if ( !definedValueCategoryIdList.Contains( definedValue.CategoryId.Value ) )
                        {
                            definedValueCategoryIdList.Add( definedValue.CategoryId.Value );
                        }
                    }
                }

                // Retrieve the Category details, including any parent categories required to build the selection tree.
                var categoryService = new CategoryService( rockContext );

                foreach ( var categoryId in definedValueCategoryIdList )
                {
                    // If this category already exists in the categories list, ignore it as an ancestor of a previous category.
                    if ( categories.ContainsKey( categoryId ) )
                    {
                        continue;
                    }

                    var ancestors = categoryService.GetAllAncestors( categoryId ).ToList();
                    foreach ( var ancestor in ancestors )
                    {
                        if ( !categories.ContainsKey( ancestor.Id ) )
                        {
                            categories.Add( ancestor.Id, ancestor );
                        }
                    }
                }

                var categoryItems = new List<CategorizedValuePickerNodeBag>();

                // Create a selection tree structure from the Categories.
                // Categories are created with a placeholder label which will be replaced by applying the naming rules.
                foreach ( var category in categories.Values )
                {
                    var listItem = new CategorizedValuePickerNodeBag
                    {
                        Value = category.Guid.ToString(),
                        Text = category.Name,
                        ChildCategories = new List<CategorizedValuePickerNodeBag>(),
                        ChildValues = new List<CategorizedValuePickerNodeBag>()
                    };

                    categoryItems.Add( listItem );
                }

                var root = new CategorizedValuePickerNodeBag
                {
                    Value = null,
                    Text = definedType.Name,
                    ChildCategories = new List<CategorizedValuePickerNodeBag>(),
                    ChildValues = new List<CategorizedValuePickerNodeBag>()
                };

                // Go through the categories and add child categories as children of their parents
                foreach ( var category in categories.Values )
                {
                    var listItem = categoryItems.Find( c => c.Value == category.Guid.ToString() );

                    // No parent? Throw it at the root of the list
                    if ( category.ParentCategory == null )
                    {
                        root.ChildCategories.Add( listItem );
                    }
                    // Has a parent. Add it as a child of its parent
                    else
                    {
                        var parent = categoryItems.Find( c => c.Value == category.ParentCategory.Guid.ToString() );

                        parent.ChildCategories.Add( listItem );
                    }
                }

                // Go through the defined values and add them as children of their categories
                foreach ( var definedValue in definedValues )
                {
                    var listItem = new CategorizedValuePickerNodeBag
                    {
                        Value = definedValue.Guid.ToString(),
                        Text = definedValue.Value
                    };

                    // No category? Throw it at the root of the list
                    if ( definedValue.Category == null )
                    {
                        AddDefinedValueToCategoryAndChildCategories( listItem, root );
                    }
                    // Has a category. Add it as a child of its category
                    else
                    {
                        var category = categoryItems.Find( c => c.Value == definedValue.Category.Guid.ToString() );
                        AddDefinedValueToCategoryAndChildCategories( listItem, category );
                    }
                }

                return Ok( new CategorizedValuePickerGetTreeResultsBag
                {
                    Tree = root,
                    DefinedType = definedType.Name
                } );
            }
        }

        /// <summary>
        /// Adds the defined value to its category and all child categories of that category. It's added to the children
        /// to facilitate the picker showing values from ancestors.
        /// </summary>
        /// <param name="definedValue">The defined value.</param>
        /// <param name="category">The category node.</param>
        private void AddDefinedValueToCategoryAndChildCategories( CategorizedValuePickerNodeBag definedValue, CategorizedValuePickerNodeBag category )
        {
            category.ChildValues.Add( definedValue );
            foreach ( var childCat in category.ChildCategories )
            {
                AddDefinedValueToCategoryAndChildCategories( definedValue, childCat );
            }
        }

        #endregion

        #region Category Picker

        private static readonly Regex QualifierValueLookupRegex = new Regex( "^{EL:((?:[a-f\\d]{8})-(?:[a-f\\d]{4})-(?:[a-f\\d]{4})-(?:[a-f\\d]{4})-(?:[a-f\\d]{12})):((?:[a-f\\d]{8})-(?:[a-f\\d]{4})-(?:[a-f\\d]{4})-(?:[a-f\\d]{4})-(?:[a-f\\d]{12}))}$", RegexOptions.IgnoreCase );

        /// <summary>
        /// Gets the child items that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A collection of view models that represent the tree items.</returns>
        [HttpPost]
        [Route( "CategoryPickerChildTreeItems" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "A1D07211-6C50-463B-98ED-1622DC4D73DD" )]
        public IActionResult CategoryPickerChildTreeItems( [FromBody] CategoryPickerChildTreeItemsOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // Categorized items are only included for people with access
                // to the REST action. The category picker only requests categories.
                var canViewItems = IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ );

                /*
                    10/12/2026 - MSE

                    The Category Tree View block loads its items through this
                    endpoint. People who can view that block but are not in a
                    role with EXECUTE_READ on this controller still need to see
                    the items, so the block issues a grant for its configured
                    entity type. The grant only allows items, not the item
                    filter, and each item is still checked for VIEW access.

                    Reason: Allow the Category Tree View block to show items to people who can view the block.
                */
                var entityTypeId = options.EntityTypeGuid.HasValue ? EntityTypeCache.GetId( options.EntityTypeGuid.Value ) : null;
                var canViewGrantedItems = entityTypeId.HasValue
                    && grant?.IsAccessGranted( new CategoryTreeItemsSecurityGrantRule.CategoryTreeItemsAccess( entityTypeId.Value ), Security.Authorization.VIEW ) == true;

                var items = clientService.GetCategorizedTreeItems( new CategoryItemTreeOptions
                {
                    ParentGuid = options.ParentGuid,
                    GetCategorizedItems = options.GetCategorizedItems && ( canViewItems || canViewGrantedItems ),
                    EntityTypeGuid = options.EntityTypeGuid,
                    EntityTypeQualifierColumn = options.EntityTypeQualifierColumn,
                    EntityTypeQualifierValue = GetQualifierValueLookupResult( options.EntityTypeQualifierValue, rockContext ),
                    IncludeUnnamedEntityItems = options.IncludeUnnamedEntityItems,
                    IncludeCategoriesWithoutChildren = options.IncludeCategoriesWithoutChildren,
                    DefaultIconCssClass = options.DefaultIconCssClass,
                    IncludeInactiveItems = options.IncludeInactiveItems,
                    ItemFilterPropertyName = canViewItems ? options.ItemFilterPropertyName : null,
                    ItemFilterPropertyValue = canViewItems ? options.ItemFilterPropertyValue : null,
                    LazyLoad = options.LazyLoad,
                    SecurityGrant = grant
                } );

                return Ok( items );
            }
        }

        /// <summary>
        /// Checks if the qualifier value is a lookup and if so translate it to the
        /// identifier from the unique identifier. Otherwise returns the original
        /// value.
        /// </summary>
        /// <remarks>
        /// At some point this needs to be moved into a ClientService layer, but
        /// I'm not sure where since it isn't related to any one service.
        /// </remarks>
        /// <param name="value">The value to be translated.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The qualifier value to use.</returns>
        private static string GetQualifierValueLookupResult( string value, RockContext rockContext )
        {
            if ( value == null )
            {
                return null;
            }

            var m = QualifierValueLookupRegex.Match( value );

            if ( m.Success )
            {
                int? id = null;

                if ( Guid.TryParse( m.Groups[1].Value, out var g1 ) && Guid.TryParse( m.Groups[2].Value, out var g2 ) )
                {
                    id = Rock.Reflection.GetEntityIdForEntityType( g1, g2, rockContext );
                }

                return id?.ToString() ?? "0";
            }
            else
            {
                return value;
            }
        }

        #endregion

        #region Color Picker

        /// <summary>
        /// Retrieves the list of available color swatches for the color picker, filtered by authorization and activity status.
        /// </summary>
        /// <remarks>
        /// Only swatches that are active and for which the current user has view authorization
        /// are included in the result. The response includes display location information for each swatch, which may be
        /// "Custom" if not specified.
        /// </remarks>
        /// <param name="options">An object containing options for retrieving color picker swatches, including security grant information. Cannot be null.</param>
        /// <returns>An HTTP response containing a collection of color picker swatch items if found; otherwise, a NotFound
        /// response.</returns>
        [HttpPost]
        [Route( "ColorPickerGetColorPickerSwatches" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ColorPickerSwatchBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "22F2083E-CB15-4D19-893C-4218C6E06323" )]
        public IActionResult ColorPickerGetColorPickerSwatches( ColorPickerGetColorPickerSwatchesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var definedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.COLOR_PICKER_SWATCHES.AsGuid() );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                if ( definedType == null || !definedType.IsAuthorized( Rock.Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return NotFound();
                }

                var definedValues = definedType.DefinedValues
                    .Where( v => ( v.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || grant?.IsAccessGranted( v, Security.Authorization.VIEW ) == true )
                        && ( v.IsActive ) )
                    .OrderBy( v => v.Order )
                    .ThenBy( v => v.Value )
                    .ToList();

                definedValues.LoadAttributes();

                var displayLocationAttributeKey = AttributeCache.Get( SystemGuid.Attribute.DEFINED_TYPE_COLOR_PICKER_SWATCHES_DISPLAY_LOCATION )?.Key;

                var result = definedValues
                    .Select( dv => new ColorPickerSwatchBag
                    {
                        Value = dv.Value,
                        Description = dv.Description,
                        DisplayLocation = displayLocationAttributeKey.IsNotNullOrWhiteSpace() ? dv.GetAttributeValue( displayLocationAttributeKey ) : "Custom"
                    } )
                    .ToList();

                return Ok( result );
            }
        }

        #endregion Color Picker

        #region Component Picker

        /// <summary>
        /// Gets the components that can be displayed in the component picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the components.</returns>
        [HttpPost]
        [Route( "ComponentPickerGetComponents" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "75DA0671-38E2-4FF9-B334-CC0C88B559D0" )]
        public IActionResult ComponentPickerGetEntityTypes( [FromBody] ComponentPickerGetComponentsOptionsBag options )
        {
            var componentsList = GetComponentListItems( options.ContainerType, options.IncludeInactive );

            return Ok( componentsList );
        }

        #endregion

        #region Connection Request Picker

        /// <summary>
        /// Gets the data views and their categories that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which data views to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent a tree of data views.</returns>
        [HttpPost]
        [Route( "ConnectionRequestPickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "5316914b-cf47-4dac-9e10-71767fdf1eb9" )]
        public IActionResult ConnectionRequestPickerGetChildren( [FromBody] ConnectionRequestPickerGetChildrenOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( ConnectionRequestPickerSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var connectionTypeService = new ConnectionTypeService( rockContext );
                var connectionOpportunityService = new ConnectionOpportunityService( rockContext );
                var connectionRequestService = new ConnectionRequestService( rockContext );

                var expandToConnectionGuids = ConnectionRequestPickerGetAutoExpandGuids(
                    options.ExpandToValues,
                    connectionTypeService,
                    connectionOpportunityService,
                    connectionRequestService );

                var connectionTreeItems = ConnectionRequestPickerGetChildrenInternal(
                    options.ParentGuid,
                    connectionTypeService,
                    connectionOpportunityService,
                    connectionRequestService,
                    expandToConnectionGuids,
                    grant,
                    0 );

                return Ok( connectionTreeItems );
            }
        }

        /// <summary>
        /// A POCO to represent the connection type and opportunity GUIDs to expand to within a tree picker control.
        /// </summary>
        private class ExpandToConnectionGuids
        {
            /// <summary>
            /// The unique identifiers of the connection types to expand to.
            /// </summary>
            public HashSet<Guid> ConnectionTypeGuids { get; } = new HashSet<Guid>();

            /// <summary>
            /// The unique identifiers of the connection opportunities to expand to.
            /// </summary>
            public HashSet<Guid> ConnectionOpportunityGuids { get; } = new HashSet<Guid>();
        }

        /// <summary>
        /// Gets the connection type and opportunity GUIDs to expand to based on the selected values.
        /// </summary>
        /// <param name="selectedValues">The currently selected values in the picker.</param>
        /// <param name="connectionTypeService">The service to use when loading connection types.</param>
        /// <param name="connectionOpportunityService">The service to use when loading connection opportunities.</param>
        /// <param name="connectionRequestService">The service to use when loading connection requests.</param>
        /// <returns>The connection type and opportunity GUIDs to expand to.</returns>
        private ExpandToConnectionGuids ConnectionRequestPickerGetAutoExpandGuids(
            List<string> selectedValues,
            ConnectionTypeService connectionTypeService,
            ConnectionOpportunityService connectionOpportunityService,
            ConnectionRequestService connectionRequestService )
        {
            var expandToConnectionGuids = new ExpandToConnectionGuids();

            var selectedGuids = selectedValues?.AsGuidList();
            if ( selectedGuids?.Any() != true )
            {
                return expandToConnectionGuids;
            }

            var selectedConnectionTypes = connectionTypeService
                .Queryable()
                .AsNoTracking()
                .Where( ct => selectedGuids.Contains( ct.Guid ) )
                .ToList();

            var selectedConnectionOpportunities = connectionOpportunityService
                .Queryable()
                .AsNoTracking()
                .Include( co => co.ConnectionType )
                .Where( co => selectedGuids.Contains( co.Guid ) )
                .ToList();

            var selectedConnectionRequests = connectionRequestService
                .Queryable()
                .AsNoTracking()
                .Include( cr => cr.ConnectionOpportunity.ConnectionType )
                .Where( cr => selectedGuids.Contains( cr.Guid ) )
                .ToList();

            foreach ( var selectedGuid in selectedGuids )
            {
                // Try to find a matching connection type.
                var selectedConnectionType = selectedConnectionTypes
                    .FirstOrDefault( ct => ct.Guid.Equals( selectedGuid ) );

                if ( selectedConnectionType != null )
                {
                    expandToConnectionGuids.ConnectionTypeGuids.Add( selectedConnectionType.Guid );

                    continue;
                }

                // Try to find a matching connection opportunity.
                var selectedConnectionOpportunity = selectedConnectionOpportunities
                    .FirstOrDefault( co => co.Guid.Equals( selectedGuid ) );

                if ( selectedConnectionOpportunity != null )
                {
                    expandToConnectionGuids.ConnectionOpportunityGuids.Add( selectedConnectionOpportunity.Guid );

                    selectedConnectionType = selectedConnectionOpportunity.ConnectionType;
                    expandToConnectionGuids.ConnectionTypeGuids.Add( selectedConnectionType.Guid );

                    continue;
                }

                // Try to find a matching connection request.
                var selectedConnectionRequest = selectedConnectionRequests
                    .FirstOrDefault( cr => cr.Guid.Equals( selectedGuid ) );

                if ( selectedConnectionRequest != null )
                {
                    selectedConnectionOpportunity = selectedConnectionRequest.ConnectionOpportunity;
                    expandToConnectionGuids.ConnectionOpportunityGuids.Add( selectedConnectionOpportunity.Guid );

                    selectedConnectionType = selectedConnectionOpportunity.ConnectionType;
                    expandToConnectionGuids.ConnectionTypeGuids.Add( selectedConnectionType.Guid );
                }
            }

            return expandToConnectionGuids;
        }

        /// <summary>
        /// Gets the recursive child items for the connection request picker.
        /// </summary>
        /// <param name="parentGuid">The unique identifier of the parent (connection type or opportunity).</param>
        /// <param name="connectionTypeService">The service to use when loading connection types.</param>
        /// <param name="connectionOpportunityService">The service to use when loading connection opportunities.</param>
        /// <param name="connectionRequestService">The service to use when loading connection requests.</param>
        /// <param name="expandToConnectionGuids">The unique identifiers of the connection types and opportunities to expand to.</param>
        /// <param name="grant">The security grant to use when checking authorization.</param>
        /// <param name="depth">The current depth for recursion safety.</param>
        /// <returns>A list of tree items.</returns>
        private List<TreeItemBag> ConnectionRequestPickerGetChildrenInternal(
            Guid? parentGuid,
            ConnectionTypeService connectionTypeService,
            ConnectionOpportunityService connectionOpportunityService,
            ConnectionRequestService connectionRequestService,
            ExpandToConnectionGuids expandToConnectionGuids,
            SecurityGrant grant,
            int depth )
        {
            if ( depth > 50 )
            {
                // Null will cause a lazy load to be attempted later.
                return null;
            }

            string level = null;

            // Determine the type of resource for the GUID we received so we know what type of children to query for.
            if ( parentGuid == null )
            {
                // Get the root connection types.
                level = "type";
            }
            else
            {
                var opportunities = connectionOpportunityService
                    .Queryable()
                    .AsNoTracking()
                    .Where( co => co.Guid == parentGuid )
                    .ToList()
                    .Where( co =>
                        co.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( co, Authorization.VIEW ) == true
                    );

                if ( opportunities.Any() )
                {
                    // Get the connection requests.
                    level = "request";
                }
                else
                {
                    var connectionTypes = connectionTypeService
                        .Queryable()
                        .AsNoTracking()
                        .Where( ct => ct.Guid == parentGuid )
                        .ToList()
                        .Where( ct =>
                            ct.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                            || grant?.IsAccessGranted( ct, Authorization.VIEW ) == true
                        );

                    if ( connectionTypes.Any() )
                    {
                        // Get the connection opportunities.
                        level = "opportunity";
                    }
                }
            }

            // Fetch the children.
            var connectionTreeItems = new List<TreeItemBag>();

            if ( level == "type" )
            {
                // Get the connection types.
                var connectionTypes = connectionTypeService
                    .Queryable()
                    .AsNoTracking()
                    .Include( ct => ct.ConnectionOpportunities )
                    .OrderBy( ct => ct.Name )
                    .ToList()
                    .Where( ct =>
                        ct.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( ct, Authorization.VIEW ) == true
                    );

                foreach ( var connectionType in connectionTypes )
                {
                    var connectionTypeTreeItem = new TreeItemBag
                    {
                        Value = connectionType.Guid.ToString(),
                        Text = connectionType.Name,
                        HasChildren = connectionType.ConnectionOpportunities.Any(),
                        IconCssClass = connectionType.IconCssClass,
                        IsFolder = true
                    };

                    connectionTreeItems.Add( connectionTypeTreeItem );

                    if ( expandToConnectionGuids.ConnectionTypeGuids.Contains( connectionType.Guid ) )
                    {
                        connectionTypeTreeItem.Children = ConnectionRequestPickerGetChildrenInternal(
                            connectionType.Guid,
                            connectionTypeService,
                            connectionOpportunityService,
                            connectionRequestService,
                            expandToConnectionGuids,
                            grant,
                            depth + 1 );
                    }
                }
            }
            else if ( level == "opportunity" )
            {
                // Get the connection opportunities.
                var opportunities = connectionOpportunityService
                    .Queryable()
                    .AsNoTracking()
                    .Include( co => co.ConnectionRequests )
                    .Where( co => co.ConnectionType.Guid == parentGuid )
                    .OrderBy( co => co.Name )
                    .ToList()
                    .Where( co =>
                        co.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( co, Authorization.VIEW ) == true
                    );

                foreach ( var opportunity in opportunities )
                {
                    var connectionOpportunityTreeItem = new TreeItemBag
                    {
                        Value = opportunity.Guid.ToString(),
                        Text = opportunity.Name,
                        HasChildren = opportunity.ConnectionRequests
                            .Any( cr =>
                                cr.ConnectionState == ConnectionState.Active
                                || cr.ConnectionState == ConnectionState.FutureFollowUp
                            ),
                        IconCssClass = opportunity.IconCssClass,
                        IsFolder = true
                    };

                    connectionTreeItems.Add( connectionOpportunityTreeItem );

                    if ( expandToConnectionGuids.ConnectionOpportunityGuids.Contains( opportunity.Guid ) )
                    {
                        connectionOpportunityTreeItem.Children = ConnectionRequestPickerGetChildrenInternal(
                            opportunity.Guid,
                            connectionTypeService,
                            connectionOpportunityService,
                            connectionRequestService,
                            expandToConnectionGuids,
                            grant,
                            depth + 1 );
                    }
                }
            }
            else if ( level == "request" )
            {
                // Get the connection requests.
                var requests = connectionRequestService
                    .Queryable()
                    .AsNoTracking()
                    .Where( cr =>
                        cr.ConnectionOpportunity.Guid == parentGuid
                        && cr.PersonAlias != null
                        && cr.PersonAlias.Person != null
                    )
                    .OrderBy( r => r.PersonAlias.Person.LastName )
                    .ThenBy( r => r.PersonAlias.Person.NickName )
                    .ToList()
                    .Where( co =>
                        co.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( co, Authorization.VIEW ) == true
                    );

                foreach ( var request in requests )
                {
                    var connectionRequestTreeItem = new TreeItemBag
                    {
                        Value = request.Guid.ToString(),
                        Text = request.PersonAlias.Person.FullName,
                        HasChildren = false,
                        IconCssClass = "ti ti-user"
                    };

                    connectionTreeItems.Add( connectionRequestTreeItem );
                }
            }

            return connectionTreeItems;
        }

        #endregion

        #region Content Channel Item Picker

        /// <summary>
        /// Gets the content channel items that can be displayed in the content channel item picker.
        /// </summary>
        /// <returns>A collection of <see cref="ListItemBag"/> objects that represent the content channel items.</returns>
        [HttpPost]
        [Route( "ContentChannelItemPickerGetContentChannels" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "2182388d-ccae-44df-a0de-597b8d123666" )]
        public IActionResult ContentChannelItemPickerGetContentChannels()
        {
            var contentChannels = ContentChannelCache.All()
                .Where( cc => cc.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                .OrderBy( cc => cc.Name )
                .Select( cc => new ListItemBag { Text = cc.Name, Value = cc.Guid.ToString() } )
                .ToList();

            return Ok( contentChannels );
        }

        /// <summary>
        /// Gets the content channel items that can be displayed in the content channel item picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent the content channel items.</returns>
        [HttpPost]
        [Route( "ContentChannelItemPickerGetContentChannelItems" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "e1f6ad6b-c3f5-4a1a-abc2-46726732daee" )]
        public IActionResult ContentChannelItemPickerGetContentChannelItems( [FromBody] ContentChannelItemPickerGetContentChannelItemsOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var contentChannel = new ContentChannelService( rockContext ).GetInclude( options.ContentChannelGuid, cc => cc.Items );

                if ( contentChannel == null )
                {
                    return BadRequest( "Invalid content channel." );
                }

                if ( !contentChannel.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) && grant?.IsAccessGranted( contentChannel, Security.Authorization.VIEW ) != true )
                {
                    return Unauthorized();
                }

                return Ok( ContentChannelItemPickerGetContentChannelItemsForContentChannel( contentChannel, options.ExcludeContentChannelItems ) );
            }
        }

        /// <summary>
        /// Gets the content channel items and content channel information based on a selected content channel item.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>All the data for the selected role, selected type, and all of the content channel items</returns>
        [HttpPost]
        [Route( "ContentChannelItemPickerGetAllForContentChannelItem" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ContentChannelItemPickerGetAllForContentChannelItemResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "ef6d055f-38b1-4225-b95f-cfe703f4d425" )]
        public IActionResult ContentChannelItemPickerGetAllForContentChannelItem( [FromBody] ContentChannelItemPickerGetAllForContentChannelItemOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                List<Guid> excludeContentChannelItems = options.ExcludeContentChannelItems;

                var contentChannelItemService = new Rock.Model.ContentChannelItemService( rockContext );
                var contentChannelItem = contentChannelItemService.Queryable()
                    .Where( cc => cc.Guid == options.ContentChannelItemGuid )
                    .First();

                if ( contentChannelItem == null || !contentChannelItem.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return BadRequest( "Invalid content channel item." );
                }

                var contentChannel = contentChannelItem.ContentChannel;

                if ( !contentChannel.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) && grant?.IsAccessGranted( contentChannel, Security.Authorization.VIEW ) != true )
                {
                    return Unauthorized();
                }

                var contentChannelItems = ContentChannelItemPickerGetContentChannelItemsForContentChannel( contentChannel, excludeContentChannelItems );

                return Ok( new ContentChannelItemPickerGetAllForContentChannelItemResultsBag
                {
                    SelectedContentChannelItem = new ListItemBag { Text = contentChannelItem.Title, Value = contentChannelItem.Guid.ToString() },
                    SelectedContentChannel = new ListItemBag { Text = contentChannel.Name, Value = contentChannel.Guid.ToString() },
                    ContentChannelItems = contentChannelItems
                } );
            }
        }

        /// <summary>
        /// Gets the content channel items that can be displayed in the content channel item picker.
        /// </summary>
        /// <param name="contentChannel">The content channel to get the items from.</param>
        /// <param name="excludeContentChannelItems">Do not include these items in the result</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent the content channel items.</returns>
        private List<ListItemBag> ContentChannelItemPickerGetContentChannelItemsForContentChannel( ContentChannel contentChannel, List<Guid> excludeContentChannelItems )
        {
            var contentChannelitems = contentChannel.Items
                .Where( cci => !excludeContentChannelItems.Contains( cci.Guid ) )
                .OrderBy( a => a.Title )
                .Select( cci => new ListItemBag { Text = cci.Title, Value = cci.Guid.ToString() } )
                .ToList();

            return contentChannelitems;
        }

        #endregion

        #region Currency Box

        /// <summary>
        /// Gets the currency info for the currency box matching the given currency code defined value Guid.
        /// </summary>
        /// <param name="options">The options that describe how the currency will be displayed.</param>
        /// <returns>The currency symbol and decimal places.</returns>
        [HttpPost]
        [Route( "CurrencyBoxGetCurrencyInfo" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( CurrencyBoxGetCurrencyInfoResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "6E8D0B48-EB88-4028-B03F-064A690902D4" )]
        public IActionResult CurrencyBoxGetCurrencyInfo( [FromBody] CurrencyBoxGetCurrencyInfoOptionsBag options )
        {
            Guid currencyCodeGuid = options.CurrencyCodeGuid;
            RockCurrencyCodeInfo currencyInfo = null;

            if ( !currencyCodeGuid.IsEmpty() )
            {
                var currencyCodeDefinedValueCache = DefinedValueCache.Get( currencyCodeGuid );
                if ( currencyCodeDefinedValueCache != null )
                {
                    currencyInfo = new RockCurrencyCodeInfo( currencyCodeDefinedValueCache.Id );
                }
            }

            if ( currencyInfo == null )
            {
                currencyInfo = new RockCurrencyCodeInfo();
            }

            return Ok( new CurrencyBoxGetCurrencyInfoResultsBag
            {
                Symbol = currencyInfo.Symbol,
                DecimalPlaces = currencyInfo.DecimalPlaces
            } );
        }

        #endregion

        #region Data Filter

        /// <summary>
        /// Gets the list of available data filter types for an entity.
        /// </summary>
        /// <param name="options">The options that describe the entity being filtered.</param>
        /// <returns>A collection of available filter types.</returns>
        [HttpPost]
        [Route( "DataFilterGetAvailableTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<DataFilterTypeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "780F64B8-C695-44BE-9875-7958C1D420B3" )]
        public IActionResult DataFilterGetAvailableTypes( [FromBody] DataFilterGetAvailableTypesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // We have to check access on the EntityType record because the
                // component is not an IEntity so it will not work.
                if ( grant == null || !grant.IsAccessGranted( options.EntityTypeGuid, Security.Authorization.VIEW ) )
                {
                    return BadRequest( "Security grant token is not valid." );
                }

                var entityType = EntityTypeCache.Get( options.EntityTypeGuid, rockContext );
                var filteredEntityType = entityType?.GetEntityType();

                if ( filteredEntityType == null )
                {
                    return BadRequest( "Invalid request." );
                }

                return Ok( DataFilterObsidianHelper.GetAvailableFilterTypes( filteredEntityType, RockRequestContext.CurrentPerson, options.ExcludedFilterTypeGuids, options.IsObsidianSupported ) );
            }
        }

        /// <summary>
        /// Gets the Obsidian component definition and initial data for a data filter.
        /// </summary>
        /// <param name="options">The options that describe the filter to initialize.</param>
        /// <returns>The component metadata and data for the filter.</returns>
        [HttpPost]
        [Route( "DataFilterGetComponent" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( DataFilterGetComponentResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "36C2AAE0-FE6C-48D3-B31B-B2BD43B97B9E" )]
        public IActionResult DataFilterGetComponent( [FromBody] DataFilterGetComponentOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // We have to check access on the EntityType record because the
                // component is not an IEntity so it will not work.
                if ( grant == null || !grant.IsAccessGranted( options.EntityTypeGuid, Security.Authorization.VIEW ) )
                {
                    return BadRequest( "Security grant token is not valid." );
                }

                if ( !TryGetAuthorizedDataFilterComponent( options.EntityTypeGuid, options.FilterTypeGuid, rockContext, out var filteredEntityType, out var component, out var errorResult ) )
                {
                    return errorResult;
                }

                var isSelectionRestricted = options.Selection.IsNotNullOrWhiteSpace()
                    && !component.IsSelectionAuthorizedForEdit( filteredEntityType, options.Selection, RockRequestContext.CurrentPerson );

                if ( isSelectionRestricted )
                {
                    return BadRequest( "You are not authorized to use this filter selection." );
                }

                var componentData = component.GetObsidianComponentData( filteredEntityType, options.Selection, rockContext, RockRequestContext )
                    ?? new Dictionary<string, string>();

                var effectiveSelection = options.Selection;

                if ( effectiveSelection.IsNullOrWhiteSpace() )
                {
                    effectiveSelection = component.GetSelectionFromObsidianComponentData( filteredEntityType, componentData, rockContext, RockRequestContext );
                }

                var formattedSelection = effectiveSelection.IsNotNullOrWhiteSpace()
                    ? component.FormatSelection( filteredEntityType, effectiveSelection )
                    : null;

                return Ok( new DataFilterGetComponentResultsBag
                {
                    Title = component.GetTitle( filteredEntityType ),
                    Description = component.Description,
                    ComponentDefinition = component.GetComponentDefinition( filteredEntityType, effectiveSelection, rockContext, RockRequestContext ),
                    ComponentData = componentData,
                    Selection = effectiveSelection,
                    FormattedSelection = formattedSelection
                } );
            }
        }

        /// <summary>
        /// Converts a data filter's component data into the persisted selection string.
        /// </summary>
        /// <param name="options">The options that describe the component data.</param>
        /// <returns>The persisted selection string and formatted summary.</returns>
        [HttpPost]
        [Route( "DataFilterGetSelection" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( DataFilterGetSelectionResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "982EF174-890D-44A4-8C8D-5C1CC694174E" )]
        public IActionResult DataFilterGetSelection( [FromBody] DataFilterGetSelectionOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // We have to check access on the EntityType record because the
                // component is not an IEntity so it will not work.
                if ( grant == null || !grant.IsAccessGranted( options.EntityTypeGuid, Security.Authorization.VIEW ) )
                {
                    return BadRequest( "Security grant token is not valid." );
                }

                if ( !TryGetAuthorizedDataFilterComponent( options.EntityTypeGuid, options.FilterTypeGuid, rockContext, out var filteredEntityType, out var component, out var errorResult ) )
                {
                    return errorResult;
                }

                var componentData = options.ComponentData ?? new Dictionary<string, string>();
                var selection = component.GetSelectionFromObsidianComponentData( filteredEntityType, componentData, rockContext, RockRequestContext );

                var isSelectionRestricted = selection.IsNotNullOrWhiteSpace()
                    && !component.IsSelectionAuthorizedForEdit( filteredEntityType, selection, RockRequestContext.CurrentPerson );

                if ( isSelectionRestricted )
                {
                    return BadRequest( "You are not authorized to use this filter selection." );
                }

                var formattedSelection = selection.IsNotNullOrWhiteSpace()
                    ? component.FormatSelection( filteredEntityType, selection )
                    : null;

                return Ok( new DataFilterGetSelectionResultsBag
                {
                    Selection = selection,
                    FormattedSelection = formattedSelection
                } );
            }
        }

        /// <summary>
        /// Executes a dynamic server request for a data filter component.
        /// </summary>
        /// <param name="options">The options that describe the request.</param>
        /// <returns>The results of the component request.</returns>
        [HttpPost]
        [Route( "DataFilterExecuteComponentRequest" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( Dictionary<string, string> ) )]
        [Rock.SystemGuid.RestActionGuid( "FF743B32-D521-4134-BF71-709EC1672552" )]
        public IActionResult DataFilterExecuteComponentRequest( [FromBody] DataFilterExecuteComponentRequestOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // We have to check access on the EntityType record because the
                // component is not an IEntity so it will not work.
                if ( grant == null || !grant.IsAccessGranted( options.EntityTypeGuid, Security.Authorization.VIEW ) )
                {
                    return BadRequest( "Security grant token is not valid." );
                }

                if ( !TryGetAuthorizedDataFilterComponent( options.EntityTypeGuid, options.FilterTypeGuid, rockContext, out _, out var component, out var errorResult ) )
                {
                    return errorResult;
                }

                var response = component.ExecuteComponentRequest( options.Request ?? new Dictionary<string, string>(), null, rockContext, RockRequestContext )
                    ?? new Dictionary<string, string>();

                return Ok( response );
            }
        }

        /// <summary>
        /// Gets the formatted string that describes the data filter from the
        /// selection values.
        /// </summary>
        /// <param name="options">The options that describe the filter and selection.</param>
        /// <returns>A string of text.</returns>
        [HttpPost]
        [Route( "DataFilterFormatSelection" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( string ) )]
        [Rock.SystemGuid.RestActionGuid( "149fcd94-cd27-4017-9d4b-a1bc39e2d575" )]
        public IActionResult DataFilterFormatSelection( [FromBody] DataFilterFormatSelectionOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var componentData = options.ComponentData.FromJsonOrNull<Dictionary<string, string>>() ?? new Dictionary<string, string>();

                if ( options.EntityTypeGuid == Guid.Empty || options.FilterTypeGuid == Guid.Empty )
                {
                    return BadRequest( "Invalid request." );
                }

                var filterEntityType = EntityTypeCache.Get( options.FilterTypeGuid, rockContext );
                var entityType = EntityTypeCache.Get( options.EntityTypeGuid, rockContext );

                if ( filterEntityType == null )
                {
                    return BadRequest( "Invalid request." );
                }

                // We have to check access on the EntityType record because the
                // component is not an IEntity so it will not work.
                if ( !grant.IsAccessGranted( filterEntityType, Security.Authorization.VIEW ) )
                {
                    return BadRequest( "Security grant token is not valid." );
                }

                var filterComponent = Rock.Reporting.DataFilterContainer.GetComponent( filterEntityType.Name );

                if ( filterComponent == null )
                {
                    return BadRequest( "Invalid request." );
                }

                if ( !filterComponent.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return BadRequest( "Not authorized to access this filter." );
                }

                var selection = filterComponent.GetSelectionFromObsidianComponentData( entityType.GetEntityType(), componentData, rockContext, RockRequestContext );

                if ( selection.IsNullOrWhiteSpace() )
                {
                    return Ok( string.Empty );
                }

                if ( !filterComponent.IsSelectionAuthorizedForEdit( entityType.GetEntityType(), selection, RockRequestContext.CurrentPerson ) )
                {
                    return BadRequest( "You are not authorized to use this filter selection." );
                }

                return Ok( filterComponent.FormatSelection( entityType.GetEntityType(), selection ) );
            }
        }

        /// <summary>
        /// Attempts to resolve and authorize a data filter component request.
        /// </summary>
        /// <param name="entityTypeGuid">The filtered entity type guid.</param>
        /// <param name="filterTypeGuid">The data filter type guid.</param>
        /// <param name="rockContext">The context to use for entity lookup.</param>
        /// <param name="filteredEntityType">The resolved filtered entity type.</param>
        /// <param name="component">The resolved and authorized component.</param>
        /// <param name="errorResult">The error result if resolution fails.</param>
        /// <returns><c>true</c> when the request is valid; otherwise <c>false</c>.</returns>
        private bool TryGetAuthorizedDataFilterComponent( Guid entityTypeGuid, Guid filterTypeGuid, RockContext rockContext, out Type filteredEntityType, out DataFilterComponent component, out IActionResult errorResult )
        {
            filteredEntityType = null;
            component = null;
            errorResult = null;

            if ( entityTypeGuid == Guid.Empty || filterTypeGuid == Guid.Empty )
            {
                errorResult = BadRequest( "Invalid request." );
                return false;
            }

            var entityType = EntityTypeCache.Get( entityTypeGuid, rockContext );
            var filterEntityType = EntityTypeCache.Get( filterTypeGuid, rockContext );

            if ( entityType == null || filterEntityType == null )
            {
                errorResult = BadRequest( "Invalid request." );
                return false;
            }

            filteredEntityType = entityType.GetEntityType();
            component = DataFilterContainer.GetComponent( filterEntityType.Name );

            if ( filteredEntityType == null || component == null )
            {
                errorResult = BadRequest( "Invalid request." );
                return false;
            }

            if ( component.AppliesToEntityType.IsNotNullOrWhiteSpace()
                && component.AppliesToEntityType != filteredEntityType.FullName )
            {
                errorResult = BadRequest( "Invalid request." );
                return false;
            }

            if ( !component.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
            {
                errorResult = BadRequest( "Not authorized to access this filter." );
                return false;
            }

            return true;
        }

        #endregion

        #region Data View Picker

        /// <summary>
        /// Gets the data views and their categories that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which data views to load.</param>
        /// <returns>A collection of <see cref="TreeItemBag"/> objects that represent a tree of data views.</returns>
        [HttpPost]
        [Route( "DataViewPickerGetDataViews" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "1E079A57-9B44-4365-9C9C-2383A9A3F45B" )]
        public IActionResult DataViewPickerGetDataViews( [FromBody] DataViewPickerGetDataViewsOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                Func<DataView, bool> filterMethod = null;
                if ( options.DisplayPersistedOnly )
                {
                    filterMethod = d => d.IsPersisted();
                }

                var items = clientService.GetCategorizedTreeItems( new CategoryItemTreeOptions
                {
                    ParentGuid = options.ParentGuid,
                    GetCategorizedItems = options.GetCategorizedItems,
                    EntityTypeGuid = EntityTypeCache.Get<Rock.Model.DataView>().Guid,
                    IncludeUnnamedEntityItems = options.IncludeUnnamedEntityItems,
                    IncludeCategoriesWithoutChildren = options.IncludeCategoriesWithoutChildren,
                    DefaultIconCssClass = options.DefaultIconCssClass,
                    ItemFilterPropertyName = options.EntityTypeGuidFilter.HasValue ? "EntityTypeId" : null,
                    ItemFilterPropertyValue = options.EntityTypeGuidFilter.HasValue ? EntityTypeCache.GetId( options.EntityTypeGuidFilter.Value ).ToString() : "",
                    LazyLoad = options.LazyLoad,
                    SecurityGrant = grant
                }, filterMethod );

                return Ok( items );
            }
        }

        #endregion

        #region Defined Value Editor

        /// <summary>
        /// Get the attributes for the given Defined Type
        /// </summary>
        /// <param name="options">The options needed to find the attributes for the defined type</param>
        /// <returns>A list of attributes in a form the Attribute Values Container can use</returns>
        [HttpPost]
        [Route( "DefinedValueEditorGetAttributes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( DefinedValueEditorGetAttributesResultsBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "E2601583-94D5-4C21-96FA-309B9FB7E11F" )]
        public IActionResult DefinedValueEditorGetAttributes( DefinedValueEditorGetAttributesOptionsBag options )
        {
            var definedType = DefinedTypeCache.Get( options.DefinedTypeGuid );
            var securityGrant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( definedType == null )
            {
                return Unauthorized();
            }

            if ( !definedType.IsAuthorized( Authorization.EDIT, RockRequestContext.CurrentPerson ) )
            {
                return Unauthorized();
            }

            var definedValue = new DefinedValue
            {
                Id = 0,
                DefinedTypeId = definedType.Id
            };

            if ( securityGrant?.IsAccessGranted( definedValue, Authorization.EDIT ) != true )
            {
                return Unauthorized();
            }

            definedValue.LoadAttributes();

            /*
                12/02/2026 - MSE

                The new value form must only list attributes the person may edit.
                The endpoint's own check (REST action or security grant) is the
                record-level gate, so only an explicit deny on the attribute is
                honored here.

                Reason: Do not expose or accept values for attributes the person is denied EDIT on.
            */
            var editableAttributes = definedValue.Attributes.Where( a => IsAttributeEditAllowed( a.Value ) ).ToList();

            var attributes = editableAttributes.ToDictionary( a => a.Key, a =>
            {
                return PublicAttributeHelper.GetPublicAttributeForEdit( a.Value );
            } );

            var defaultValues = editableAttributes.ToDictionary( a => a.Key, a =>
            {
                var config = a.Value.ConfigurationValues;
                var fieldType = a.Value.FieldType.Field;
                return fieldType.GetPublicEditValue( a.Value.DefaultValue, config );
            } );

            return Ok( new DefinedValueEditorGetAttributesResultsBag
            {
                Attributes = attributes,
                DefaultValues = defaultValues
            } );
        }

        /// <summary>
        /// Save a new Defined Value.
        /// </summary>
        /// <param name="options">The options the new defined value.</param>
        /// <returns>A <see cref="ListItemBag"/> representing the new defined value.</returns>
        [HttpPost]
        [Route( "DefinedValueEditorSaveNewValue" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "E1AB17E0-CF28-4032-97A8-2A4279C5815A" )]
        public IActionResult DefinedValueEditorSaveNewValue( DefinedValueEditorSaveNewValueOptionsBag options )
        {
            var securityGrant = SecurityGrant.FromToken( options.SecurityGrantToken );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var definedType = DefinedTypeCache.Get( options.DefinedTypeGuid );

                if ( definedType == null || !definedType.IsAuthorized( Authorization.EDIT, RockRequestContext.CurrentPerson ) )
                {
                    return Unauthorized();
                }

                var definedValue = new DefinedValue
                {
                    Id = 0,
                    DefinedTypeId = definedType.Id,
                    IsSystem = false,
                    Value = options.Value,
                    Description = options.Description
                };

                if ( securityGrant?.IsAccessGranted( definedValue, Authorization.EDIT ) != true )
                {
                    return Unauthorized();
                }

                DefinedValueService definedValueService = new DefinedValueService( rockContext );
                var orders = definedValueService.Queryable()
                    .Where( d => d.DefinedTypeId == definedType.Id )
                    .Select( d => d.Order )
                    .ToList();

                definedValue.Order = orders.Any() ? orders.Max() + 1 : 0;

                // Assign Attributes
                Attribute.Helper.LoadAttributes( definedValue );

                // Only set values for attributes the person may edit (see
                // DefinedValueEditorGetAttributes).
                definedValue.SetPublicAttributeValues( options.AttributeValues ?? new Dictionary<string, string>(), RockRequestContext.CurrentPerson, enforceSecurity: false, attributeFilter: IsAttributeEditAllowed );

                if ( !definedValue.IsValid )
                {
                    return InternalServerError();
                }

                // Save the new value
                rockContext.WrapTransaction( () =>
                {
                    if ( definedValue.Id.Equals( 0 ) )
                    {
                        definedValueService.Add( definedValue );
                    }

                    rockContext.SaveChanges();

                    definedValue.SaveAttributeValues( rockContext );
                } );

                // Update the attribute configuration if requested.
                var updateAttribute = options.UpdateAttributeGuid.HasValue
                    ? AttributeCache.Get( options.UpdateAttributeGuid.Value )
                    : null;

                // Only an attribute built on this defined type and open to adding values may be updated.
                var isAttributeForDefinedType = updateAttribute?.FieldType?.Guid == SystemGuid.FieldType.DEFINED_VALUE.AsGuid()
                    && updateAttribute.ConfigurationValues.GetValueOrNull( "definedtype" ).AsIntegerOrNull() == definedType.Id
                    && updateAttribute.ConfigurationValues.GetValueOrNull( "AllowAddingNewValues" ).AsBoolean();

                if ( isAttributeForDefinedType )
                {
                    var needSave = Field.Helper.AddDefinedValueToAttributeConfiguration( updateAttribute.Id, definedValue.Id, rockContext );

                    if ( needSave )
                    {
                        rockContext.SaveChanges();
                    }
                }

                return Ok( new ListItemBag { Text = definedValue.Value, Value = definedValue.Guid.ToString() } );
            }
        }

        #endregion

        #region Defined Value Picker

        /// <summary>
        /// Gets the defined values and their categories that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which defined values to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent a tree of defined values.</returns>
        [HttpPost]
        [Route( "DefinedValuePickerGetDefinedValues" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "1E4A1812-8A2C-4266-8F39-3004C1DEBC9F" )]
        public IActionResult DefinedValuePickerGetDefinedValues( DefinedValuePickerGetDefinedValuesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var definedType = DefinedTypeCache.Get( options.DefinedTypeGuid );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                if ( definedType == null || !definedType.IsAuthorized( Rock.Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return NotFound();
                }

                var definedValues = definedType.DefinedValues
                    .Where( v => ( v.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || grant?.IsAccessGranted( v, Security.Authorization.VIEW ) == true )
                        && ( options.IncludeInactive || v.IsActive ) )
                    .OrderBy( v => v.Order )
                    .ThenBy( v => v.Value )
                    .Select( v => new ListItemBag
                    {
                        Value = v.Guid.ToString(),
                        Text = v.Value
                    } )
                    .ToList();

                return Ok( definedValues );
            }
        }

        #endregion

        #region Email Editor

        /// <summary>
        /// Determines whether the unique identifier belongs to one of the
        /// starter email sections that the email editor seeds.
        /// </summary>
        /// <param name="guid">The email section unique identifier.</param>
        /// <returns><c>true</c> if the unique identifier is a starter email section; otherwise, <c>false</c>.</returns>
        private static bool IsStarterEmailSectionGuid( Guid guid )
        {
            return guid == Rock.SystemGuid.EmailSection.STARTER_HERO.AsGuid()
                || guid == Rock.SystemGuid.EmailSection.STARTER_STANDARD_PROMO.AsGuid()
                || guid == Rock.SystemGuid.EmailSection.STARTER_3_COLUMN_PROMO.AsGuid();
        }

        /// <summary>
        /// Validates the source markup of an email section.
        /// </summary>
        /// <param name="sourceMarkup">The source markup to validate.</param>
        /// <returns>The validation error message, or <c>null</c> if the markup is valid.</returns>
        private static string GetEmailSectionSourceMarkupError( string sourceMarkup )
        {
            /*
                10/18/2026 - MSE

                Email section markup is shared with every email editor user and
                is inserted into the editor iframe, which runs on the Rock origin.
                Script tags, javascript: URLs and event handler attributes are
                rejected here. This always runs and is not gated on
                DbContext.EnableStringValidation, which is off by default.

                Reason: Prevent stored script in saved email sections.
            */
            try
            {
                StringValueValidator.Validate( sourceMarkup, StringValueValidator.GetEffectiveRules( Rock.Enums.Security.StringValidationProfile.LavaAndBasicHtml ), typeof( EmailSection ), nameof( EmailSection.SourceMarkup ) );

                return null;
            }
            catch ( PropertyValidationException ex )
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// Creates an email section.
        /// </summary>
        /// <param name="options">The email section to create.</param>
        /// <returns>A <see cref="EmailEditorEmailSectionBag"/> that represents the new email section.</returns>
        [HttpPost]
        [Route( "EmailEditorCreateEmailSection" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.Created, Type = typeof( EmailEditorEmailSectionBag ) )]
        [ProducesResponse( HttpStatusCode.Conflict, Description = "The email section already exists." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "67998BF6-CFEE-4740-8C11-195AF9C91F83" )]
        public IActionResult EmailEditorCreateEmailSection( [FromBody] EmailEditorEmailSectionBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( options == null )
                {
                    return BadRequest( "Email Section is required." );
                }

                var emailSectionService = new EmailSectionService( rockContext );

                if ( !options.Guid.IsEmpty() )
                {
                    // Make sure there isn't an email section with the same unique identifier.
                    var isExistingEmailSection = emailSectionService.Queryable().AsNoTracking().Any( es => es.Guid == options.Guid );

                    if ( isExistingEmailSection )
                    {
                        return Conflict();
                    }
                }

                var categoryGuid = options.Category?.Value.AsGuidOrNull();
                var category = categoryGuid.HasValue ? new CategoryService( rockContext ).Get( categoryGuid.Value ) : null;

                var thumbnailBinaryFileGuid = options.ThumbnailBinaryFile?.Value.AsGuidOrNull();
                var thumbnailBinaryFile = thumbnailBinaryFileGuid.HasValue ? new BinaryFileService( rockContext ).Get( thumbnailBinaryFileGuid.Value ) : null;

                /*
                    10/18/2026 - MSE

                    The editor seeds the three starter sections from the browser
                    with IsSystem set, so the flag is still honored for those.
                    Any other section is saved as a normal section so that its
                    creator and administrators can still edit or delete it.

                    Reason: Prevent locking planted sections with IsSystem.
                */
                var emailSection = new EmailSection
                {
                    Category = category,
                    Guid = options.Guid,
                    IsSystem = options.IsSystem && IsStarterEmailSectionGuid( options.Guid ),
                    Name = options.Name,
                    SourceMarkup = options.SourceMarkup,
                    ThumbnailBinaryFile = thumbnailBinaryFile,
                    UsageSummary = options.UsageSummary
                };

                var sourceMarkupError = GetEmailSectionSourceMarkupError( options.SourceMarkup );
                if ( sourceMarkupError != null )
                {
                    return BadRequest( sourceMarkupError );
                }

                if ( !emailSection.IsValid )
                {
                    return BadRequest( string.Join( ", ", emailSection.ValidationResults.Select( r => r.ErrorMessage ) ) );
                }

                emailSectionService.Add( emailSection );

                // Ensure the binary file is no longer temporary.
                if ( emailSection.ThumbnailBinaryFile != null )
                {
                    emailSection.ThumbnailBinaryFile.IsTemporary = false;
                }

#if REVIEW_NETFRAMEWORK
                System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif
                rockContext.SaveChanges();

                // Read the inserted email section before converting to a bag
                // to get its final field values that might have been updated from hooks.
                var query = emailSectionService.Queryable().AsNoTracking()
                    .Where( es => es.Id == emailSection.Id );
                query = SetIncludesForEmailEditorEmailSectionBag( query );

                emailSection = query.FirstOrDefault();

#if REVIEW_NETFRAMEWORK
                return Content( HttpStatusCode.Created, GetEmailSectionBagFromEmailSection( emailSection ) );
#else
                return new ObjectResult( GetEmailSectionBagFromEmailSection( emailSection ) )
                {
                    StatusCode = ( int ) HttpStatusCode.Created
                };
#endif
            }
        }

        /// <summary>
        /// Gets the email section for the given id.
        /// </summary>
        /// <param name="options">The options to get an email section.</param>
        /// <returns>A <see cref="EmailEditorEmailSectionBag"/> that represents the email section.</returns>
        [HttpPost]
        [Route( "EmailEditorGetEmailSection" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( EmailEditorEmailSectionBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "23350465-88EC-472E-80DF-5445D84062EA" )]
        public IActionResult EmailEditorGetEmailSection( [FromBody] EmailEditorGetEmailSectionOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var emailSectionService = new EmailSectionService( rockContext );

                var query = emailSectionService.Queryable().AsNoTracking()
                    .Where( es => es.Guid == options.EmailSectionGuid );
                query = SetIncludesForEmailEditorEmailSectionBag( query );

                var emailSection = query.FirstOrDefault();

                if ( emailSection == null
                     || !emailSection.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return NotFound();
                }
                else
                {
                    return Ok( GetEmailSectionBagFromEmailSection( emailSection ) );
                }
            }
        }

        /// <summary>
        /// Gets all email sections.
        /// </summary>
        /// <returns>A <see cref="List{EmailEditorEmailSectionBag}"/> that represents the email sections.</returns>
        [HttpPost]
        [Route( "EmailEditorGetAllEmailSections" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<EmailEditorEmailSectionBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "4966E119-918B-47A8-AFD0-A6EB01EDD8C9" )]
        public IActionResult EmailEditorGetAllEmailSections( [FromBody] EmailEditorGetAllEmailSectionsOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var emailSectionService = new EmailSectionService( rockContext );

                var query = emailSectionService.Queryable().AsNoTracking();
                query = SetIncludesForEmailEditorEmailSectionBag( query );

                var emailSections = query
                    .ToList()
                    .Where( es => es.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                    .Select( es => GetEmailSectionBagFromEmailSection( es ) )
                    .ToList();

                return Ok( emailSections );
            }
        }

        /// <summary>
        /// Gets a group for the Email Editor control.
        /// </summary>
        /// <returns>A <see cref="ListItemBag"/> that represents the group.</returns>
        [HttpPost]
        [Route( "EmailEditorGetGroup" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "F5BD307A-FC9B-4BC2-ABDA-F338D30264B3" )]
        public IActionResult EmailEditorGetGroup( [FromBody] EmailEditorGetGroupOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security is world view. So we decided
            // to require a custom security grant in order so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = new RockContext() )
            {
                var group = new GroupService( rockContext ).Get( options.GroupGuid );

                if ( group == null )
                {
                    return NotFound();
                }

                if ( !IsGroupAllowedForRsvp( group, GetPerson() ) )
                {
                    return Unauthorized();
                }

                return Ok( group.ToListItemBag() );
            }
        }

        /// <summary>
        /// Updates an email section or creates one if it doesn't exist.
        /// </summary>
        /// <param name="options">The email section to update or create.</param>
        /// <returns>A <see cref="EmailEditorEmailSectionBag"/> that represents the updated or new email section.</returns>
        [HttpPost]
        [Route( "EmailEditorUpdateEmailSection" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( EmailEditorEmailSectionBag ) )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "E2250994-58D5-40BD-AB86-F02C40CB36A9" )]
        public IActionResult EmailEditorUpdateEmailSection( [FromBody] EmailEditorEmailSectionBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( options == null )
                {
                    return BadRequest( "Email Section is required." );
                }

                var emailSectionService = new EmailSectionService( rockContext );
                EmailSection emailSection = null;

                if ( !options.Guid.IsEmpty() )
                {
                    emailSection = emailSectionService.Get( options.Guid );

                    if ( emailSection != null && ( emailSection.IsSystem || !emailSection.IsAuthorized( Rock.Security.Authorization.EDIT, this.RockRequestContext.CurrentPerson ) ) )
                    {
                        // The logged in person is not allowed to edit this email section.
#if REVIEW_NETFRAMEWORK
                        return StatusCode( HttpStatusCode.Forbidden );
#else
                        return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                    }
                }

                var sourceMarkupError = GetEmailSectionSourceMarkupError( options.SourceMarkup );
                if ( sourceMarkupError != null )
                {
                    return BadRequest( sourceMarkupError );
                }

                if ( emailSection == null )
                {
                    // Create a new email section.
                    emailSection = new EmailSection
                    {
                        Guid = options.Guid
                    };

                    emailSectionService.Add( emailSection );
                }

                var categoryGuid = options.Category?.Value.AsGuidOrNull();
                var category = categoryGuid.HasValue ? new CategoryService( rockContext ).Get( categoryGuid.Value ) : null;

                var thumbnailBinaryFileGuid = options.ThumbnailBinaryFile?.Value.AsGuidOrNull();
                var thumbnailBinaryFile = thumbnailBinaryFileGuid.HasValue ? new BinaryFileService( rockContext ).Get( thumbnailBinaryFileGuid.Value ) : null;

                emailSection.Category = category;
                emailSection.Guid = options.Guid;
                emailSection.Name = options.Name;
                emailSection.SourceMarkup = options.SourceMarkup;
                emailSection.ThumbnailBinaryFile = thumbnailBinaryFile;
                emailSection.UsageSummary = options.UsageSummary;

                if ( !emailSection.IsValid )
                {
                    // The email section is invalid.
                    return BadRequest( string.Join( ", ", emailSection.ValidationResults.Select( r => r.ErrorMessage ) ) );
                }

                // Ensure the binary file is no longer temporary.
                emailSection.ThumbnailBinaryFile.IsTemporary = false;

#if REVIEW_NETFRAMEWORK
                System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif
                rockContext.SaveChanges();

                // Read the updated email section before converting to a bag
                // to get its final field values that might have been updated from hooks.
                var query = emailSectionService.Queryable().AsNoTracking()
                    .Where( es => es.Id == emailSection.Id );
                query = SetIncludesForEmailEditorEmailSectionBag( query );

                emailSection = query.FirstOrDefault();

                return Ok( GetEmailSectionBagFromEmailSection( emailSection ) );
            }
        }

        /// <summary>
        /// Deletes the email section for the given id.
        /// </summary>
        /// <param name="options">The options to delete an email section.</param>
        [HttpPost]
        [Route( "EmailEditorDeleteEmailSection" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.NoContent )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [Rock.SystemGuid.RestActionGuid( "66B74F97-85D7-45F5-AD3E-0425903000AF" )]
        public IActionResult EmailEditorDeleteEmailSection( [FromBody] EmailEditorDeleteEmailSectionOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var emailSectionService = new EmailSectionService( rockContext );
                var emailSection = emailSectionService.Get( options.EmailSectionGuid );

                if ( emailSection == null )
                {
                    // The email section was already deleted so return early.
                    return NoContent();
                }

                if ( emailSection.IsSystem || !emailSection.IsAuthorized( Security.Authorization.EDIT, RockRequestContext.CurrentPerson ) )
                {
                    // The logged in person is not allowed to delete the email section.
#if REVIEW_NETFRAMEWORK
                    return StatusCode( HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                }

                emailSectionService.Delete( emailSection );
                rockContext.SaveChanges();

                return NoContent();
            }
        }

        /// <summary>
        /// Creates attendance records if they don't exist for a designated occurrence and list of person IDs.
        /// </summary>
        /// <param name="options">The options to delete an email section.</param>
        [HttpPost]
        [Route( "EmailEditorRegisterRsvpRecipients" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.NoContent )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "FFE635FE-3988-4286-AEC6-0ADFAC162A58" )]
        public IActionResult EmailEditorRegisterRsvpRecipients( [FromBody] EmailEditorRegisterRsvpRecipientsOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var occurrence = new AttendanceOccurrenceService( rockContext ).Get( options.OccurrenceId );

                if ( occurrence?.Group == null )
                {
                    return NotFound();
                }

                if ( !IsGroupAllowedForRsvp( occurrence.Group, GetPerson() ) )
                {
                    return Unauthorized();
                }

                var attendanceService = new AttendanceService( rockContext );

                attendanceService.RegisterRSVPRecipients( options.OccurrenceId, options.PersonIds );

                return NoContent();
            }
        }

        /// <summary>
        /// Creates attendance records if they don't exist for a designated occurrence and list of person IDs.
        /// </summary>
        /// <param name="options">The options to delete an email section.</param>
        [HttpPost]
        [Route( "EmailEditorGetAttendanceOccurrence" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( EmailEditorAttendanceOccurrenceBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "C8450C3D-4DD9-45D3-8020-8980D0E7CA02" )]
        public IActionResult EmailEditorGetAttendanceOccurrence( [FromBody] EmailEditorGetAttendanceOccurrenceOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var attendanceOccurrence = new AttendanceOccurrenceService( rockContext ).Get( options.OccurrenceId );

                if ( attendanceOccurrence?.Group == null )
                {
                    return NotFound();
                }
                else
                {
                    if ( !IsGroupAllowedForRsvp( attendanceOccurrence.Group, GetPerson() ) )
                    {
                        return Unauthorized();
                    }

                    return Ok( OccurrenceAsBag( attendanceOccurrence ) );
                }
            }
        }

        /// <summary>
        /// Gets all the occurrences for a group for the selected dates, location and schedule, sorted by occurrence data in ascending order.
        /// </summary>
        /// <returns></returns>
        [HttpPost]
        [Route( "EmailEditorGetFutureAttendanceOccurrences" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "25C14E2A-36A2-46C6-8B22-848D83A6D2C9" )]
        public IActionResult EmailEditorGetFutureAttendanceOccurrences( EmailEditorGetFutureAttendanceOccurrencesOptionsBag bag )
        {
            var grant = SecurityGrant.FromToken( bag.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                // Load with proxies on so IsAuthorized can walk parent group security.
                var group = new GroupService( rockContext ).Get( bag.GroupGuid );

                if ( !IsGroupAllowedForRsvp( group, GetPerson() ) )
                {
                    return Unauthorized();
                }

#if REVIEW_NETFRAMEWORK
                var previousProxyCreationEnabled = rockContext.Configuration.ProxyCreationEnabled;
                rockContext.Configuration.ProxyCreationEnabled = false;
#endif

                var occurrences = new AttendanceOccurrenceService( rockContext )
                    .GetFutureGroupOccurrences( group, null )
                    .Select( OccurrenceAsListItemBag )
                    .ToList();

#if REVIEW_NETFRAMEWORK
                rockContext.Configuration.ProxyCreationEnabled = previousProxyCreationEnabled;
#endif

                return Ok( occurrences );
            }
        }

        /// <summary>
        /// Creates a new attendance occurrence for a group.
        /// </summary>
        [HttpPost]
        [Route( "EmailEditorCreateAttendanceOccurrence" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( EmailEditorAttendanceOccurrenceBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "2A8A1319-3A64-4449-876D-480FD500EAEC" )]
        public IActionResult EmailEditorCreateAttendanceOccurrence( [FromBody] EmailEditorCreateAttendanceOccurrenceOptionsBag bag )
        {
            var grant = SecurityGrant.FromToken( bag.SecurityGrantToken );

            // Default security for ConnectionRequest is world view. So we decided
            // to require a custom security grant in order to use the picker so that
            // the API was not just open to the world.
            if ( grant?.IsAccessGranted( EmailEditorSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var group = new GroupService( rockContext ).Get( bag.GroupId );

                if ( !IsGroupAllowedForRsvp( group, GetPerson() ) )
                {
                    return Unauthorized();
                }

                var occurrence = new AttendanceOccurrenceService( rockContext )
                    .GetOrAdd( bag.OccurrenceDate, bag.GroupId, bag.LocationId, bag.ScheduleId );

                return Ok( OccurrenceAsBag( occurrence ) );
            }
        }

        private IQueryable<EmailSection> SetIncludesForEmailEditorEmailSectionBag( IQueryable<EmailSection> query )
        {
            return query.Include( es => es.Category )
                .Include( es => es.ThumbnailBinaryFile )
                .Include( es => es.CreatedByPersonAlias );
        }

        private EmailEditorEmailSectionBag GetEmailSectionBagFromEmailSection( EmailSection emailSection )
        {
            var currentPerson = RockRequestContext.CurrentPerson;
            var canEdit = emailSection != null
                && !emailSection.IsSystem
                && emailSection.IsAuthorized( Authorization.EDIT, currentPerson );

            return emailSection == null ? null : new EmailEditorEmailSectionBag
            {
                CanDelete = canEdit,
                CanEdit = canEdit,
                Category = emailSection.Category.ToListItemBag(),
                Guid = emailSection.Guid,
                IsSystem = emailSection.IsSystem,
                Name = emailSection.Name,
                SourceMarkup = emailSection.SourceMarkup,
                ThumbnailBinaryFile = emailSection.ThumbnailBinaryFile.ToListItemBag(),
                UsageSummary = emailSection.UsageSummary
            };
        }

        /// <summary>
        /// Determines whether the person can use the group for email RSVPs, matching the RSVP group picker.
        /// </summary>
        /// <param name="group">The group the RSVP occurrence belongs to.</param>
        /// <param name="person">The signed-in person making the request, or <c>null</c> when no one is signed in.</param>
        /// <returns><c>true</c> if a person is signed in, the group's type has RSVP enabled and the person can view the group; otherwise <c>false</c>.</returns>
        private static bool IsGroupAllowedForRsvp( Rock.Model.Group group, Person person )
        {
            if ( group == null || person == null )
            {
                return false;
            }

            var groupType = GroupTypeCache.Get( group.GroupTypeId );

            return groupType?.EnableRSVP == true && group.IsAuthorized( Authorization.VIEW, person );
        }

        private static ListItemBag OccurrenceAsListItemBag( AttendanceOccurrence attendanceOccurrence )
        {
            return attendanceOccurrence == null ? null : new ListItemBag
            {
                // Need to return the integer ID here to work with the RsvpResponse block.
                Value = $"{attendanceOccurrence.Id}|{attendanceOccurrence.GroupId}|{attendanceOccurrence.LocationId}|{attendanceOccurrence.ScheduleId}|{attendanceOccurrence.OccurrenceDate:s}",
                Text = attendanceOccurrence.OccurrenceDate.ToString( "dddd, MMMM d, yyyy" )
            };
        }

        private static EmailEditorAttendanceOccurrenceBag OccurrenceAsBag( AttendanceOccurrence attendanceOccurrence )
        {
            return attendanceOccurrence == null ? null : new EmailEditorAttendanceOccurrenceBag
            {
                // Need to return the integer ID here to work with the RsvpResponse block.
                OccurrenceId = attendanceOccurrence.Id,
                GroupId = attendanceOccurrence.GroupId,
                LocationId = attendanceOccurrence.LocationId,
                ScheduleId = attendanceOccurrence.ScheduleId,
                OccurrenceDate = $"{attendanceOccurrence.OccurrenceDate:s}"
            };
        }

        #endregion

        #region Entity Tag List

        /// <summary>
        /// Gets the tags that are currently specified for the given entity.
        /// </summary>
        /// <param name="options">The options that describe which tags to load.</param>
        /// <returns>A collection of <see cref="EntityTagListTagBag"/> that represent the tags.</returns>
        [HttpPost]
        [Route( "EntityTagListGetEntityTags" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<EntityTagListTagBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "7542D4B3-17DC-4640-ACBD-F02784130401" )]
        public IActionResult EntityTagListGetEntityTags( [FromBody] EntityTagListGetEntityTagsOptionsBag options )
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityTypeId = EntityTypeCache.GetId( options.EntityTypeGuid );
                var entityGuid = Reflection.GetEntityGuidForEntityType( options.EntityTypeGuid, options.EntityKey, false, rockContext );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                if ( !entityTypeId.HasValue || !entityGuid.HasValue )
                {
                    return NotFound();
                }

                var taggedItemService = new TaggedItemService( rockContext );
                var items = taggedItemService.Get( entityTypeId.Value, options.EntityQualifierColumn, options.EntityQualifierValue, RockRequestContext.CurrentPerson?.Id, entityGuid.Value, options.CategoryGuid, options.ShowInactiveTags )
                    .Include( ti => ti.Tag.Category )
                    .Select( ti => ti.Tag )
                    .ToList()
                    .Where( t => t.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || grant?.IsAccessGranted( t, Security.Authorization.VIEW ) == true )
                    .Select( t => GetTagBagFromTag( t ) )
                    .ToList();

                return Ok( items );
            }
        }

        /// <summary>
        /// Gets the tags that are available for the given entity.
        /// </summary>
        /// <param name="options">The options that describe which tags to load.</param>
        /// <returns>A collection of list item bags that represent the tags.</returns>
        [HttpPost]
        [Route( "EntityTagListGetAvailableTags" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<EntityTagListTagBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "91890D39-6E3E-4623-AAD7-F32E686C784E" )]
        public IActionResult EntityTagListGetAvailableTags( [FromBody] EntityTagListGetAvailableTagsOptionsBag options )
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityTypeId = EntityTypeCache.GetId( options.EntityTypeGuid );
                var entityGuid = Reflection.GetEntityGuidForEntityType( options.EntityTypeGuid, options.EntityKey, false, rockContext );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                if ( !entityTypeId.HasValue || !entityGuid.HasValue )
                {
                    return NotFound();
                }

                var tagService = new TagService( rockContext );
                var items = tagService.Get( entityTypeId.Value, options.EntityQualifierColumn, options.EntityQualifierValue, RockRequestContext.CurrentPerson?.Id, options.CategoryGuid, options.ShowInactiveTags )
                    .Where( t => t.Name.StartsWith( options.Name )
                        && !t.TaggedItems.Any( i => i.EntityGuid == entityGuid ) )
                    .ToList()
                    .Where( t => t.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || grant?.IsAccessGranted( t, Security.Authorization.VIEW ) == true )
                    .Select( t => GetTagBagFromTag( t ) )
                    .ToList();

                return Ok( items );
            }
        }

        /// <summary>
        /// Create a new personal tag for the EntityTagList control.
        /// </summary>
        /// <param name="options">The options that describe the tag to be created.</param>
        /// <returns>An instance of <see cref="EntityTagListTagBag"/> that represents the tag.</returns>
        [HttpPost]
        [Route( "EntityTagListCreatePersonalTag" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.Created, Type = typeof( EntityTagListTagBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Conflict, Type = typeof( EntityTagListTagBag ) )]
        [Rock.SystemGuid.RestActionGuid( "8CCB7B8D-5D5C-4AA6-A12C-ED062C7AFA05" )]
        public IActionResult EntityTagListCreatePersonalTag( [FromBody] EntityTagListCreatePersonalTagOptionsBag options )
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var entityTypeId = EntityTypeCache.GetId( options.EntityTypeGuid );

                if ( !entityTypeId.HasValue )
                {
                    return NotFound();
                }

                var tagService = new TagService( rockContext );
                var tag = tagService.Get( entityTypeId.Value, options.EntityQualifierColumn, options.EntityQualifierValue, RockRequestContext.CurrentPerson?.Id, options.Name, options.CategoryGuid, true );

                // If the personal tag already exists, use a 409 to indicate
                // it already exists and return the existing tag.
                if ( tag != null && tag.OwnerPersonAliasId.HasValue )
                {
                    // If the personal tag isn't active, make it active.
                    if ( !tag.IsActive )
                    {
                        tag.IsActive = true;
#if REVIEW_NETFRAMEWORK
                        System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif
                        rockContext.SaveChanges();
                    }

#if REVIEW_NETFRAMEWORK
                    return Content( System.Net.HttpStatusCode.Conflict, GetTagBagFromTag( tag ) );
#else
                    return new ObjectResult( GetTagBagFromTag( tag ) )
                    {
                        StatusCode = ( int ) System.Net.HttpStatusCode.Conflict
                    };
#endif
                }

                // At this point tag either doesn't exist or was an organization
                // tag so we need to create a new personal tag.
                tag = new Tag
                {
                    EntityTypeId = entityTypeId,
                    OwnerPersonAliasId = new PersonAliasService( rockContext ).GetPrimaryAliasId( RockRequestContext.CurrentPerson.Id ),
                    Name = options.Name
                };

                if ( options.CategoryGuid.HasValue )
                {
                    var category = new CategoryService( rockContext ).Get( options.CategoryGuid.Value );

                    if ( category == null || ( !category.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) && grant?.IsAccessGranted( category, Security.Authorization.VIEW ) != true ) )
                    {
                        return NotFound();
                    }

                    // Set the category as well so we can properly convert to a bag.
                    tag.Category = category;
                    tag.CategoryId = category.Id;
                }

                tagService.Add( tag );

#if REVIEW_NETFRAMEWORK
                System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif
                rockContext.SaveChanges();

#if REVIEW_NETFRAMEWORK
                return Content( System.Net.HttpStatusCode.Created, GetTagBagFromTag( tag ) );
#else
                return new ObjectResult( GetTagBagFromTag( tag ) )
                {
                    StatusCode = ( int ) HttpStatusCode.Created
                };
#endif
            }
        }

        /// <summary>
        /// Adds a tag on the given entity.
        /// </summary>
        /// <param name="options">The options that describe the tag and the entity to be tagged.</param>
        /// <returns>An instance of <see cref="EntityTagListTagBag"/> that represents the tag applied to the entity.</returns>
        [HttpPost]
        [Route( "EntityTagListAddEntityTag" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( EntityTagListTagBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "C9CACC7F-68DE-4765-8967-B50EE2949062" )]
        public IActionResult EntityTagListAddEntityTag( [FromBody] EntityTagListAddEntityTagOptionsBag options )
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityType = EntityTypeCache.Get( options.EntityTypeGuid, rockContext );

                if ( entityType == null )
                {
                    return BadRequest( "Invalid entity type." );
                }

                var entity = Reflection.GetIEntityForEntityType( entityType.GetEntityType(), options.EntityKey, false, rockContext );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                if ( entity == null )
                {
                    return NotFound();
                }

                if ( entity is ISecured secured && !secured.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return Unauthorized();
                }

                var tagService = new TagService( rockContext );
                var tag = tagService.Get( options.TagKey );

                if ( tag == null || ( !tag.IsAuthorized( Security.Authorization.TAG, RockRequestContext.CurrentPerson ) && grant?.IsAccessGranted( tag, Security.Authorization.TAG ) != true ) )
                {
                    return NotFound();
                }

                // If the entity is not already tagged, then tag it.
                var taggedItem = tag.TaggedItems.FirstOrDefault( i => i.EntityGuid.Equals( entity.Guid ) );

                if ( taggedItem == null )
                {
                    taggedItem = new TaggedItem
                    {
                        Tag = tag,
                        EntityTypeId = entityType.Id,
                        EntityGuid = entity.Guid
                    };

                    tag.TaggedItems.Add( taggedItem );

#if REVIEW_NETFRAMEWORK
                    System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif
                    rockContext.SaveChanges();
                }

                return Ok( GetTagBagFromTag( tag ) );
            }
        }

        /// <summary>
        /// Removes a tag from the given entity.
        /// </summary>
        /// <param name="options">The options that describe the tag and the entity to be untagged.</param>
        /// <returns>A response code that indicates success or failure.</returns>
        [HttpPost]
        [Route( "EntityTagListRemoveEntityTag" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "The tag was removed." )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "6A78D538-87DB-43FE-9150-4E9A3F276AFE" )]
        public IActionResult EntityTagListRemoveEntityTag( [FromBody] EntityTagListRemoveEntityTagOptionsBag options )
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityType = EntityTypeCache.Get( options.EntityTypeGuid, rockContext );

                if ( entityType == null )
                {
                    return NotFound();
                }

                var entity = Reflection.GetIEntityForEntityType( entityType.GetEntityType(), options.EntityKey, false, rockContext );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var tagService = new TagService( rockContext );
                var taggedItemService = new TaggedItemService( rockContext );

                if ( entity == null )
                {
                    return NotFound();
                }

                if ( entity is ISecured secured && !secured.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return Unauthorized();
                }

                var tag = tagService.Get( options.TagKey );

                if ( tag == null || ( !tag.IsAuthorized( Security.Authorization.TAG, RockRequestContext.CurrentPerson ) && grant?.IsAccessGranted( tag, Security.Authorization.TAG ) != true ) )
                {
                    return NotFound();
                }

                // If the entity is tagged, then untag it.
                var taggedItem = taggedItemService.Queryable()
                    .FirstOrDefault( ti => ti.TagId == tag.Id && ti.EntityGuid == entity.Guid );

                if ( taggedItem != null )
                {
                    taggedItemService.Delete( taggedItem );

#if REVIEW_NETFRAMEWORK
                    System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif
                    rockContext.SaveChanges();
                }

                return Ok();
            }
        }

        /// <summary>
        /// Removes a tag from the given entity.
        /// </summary>
        /// <param name="options">The options that describe the tag and the entity to be untagged.</param>
        /// <returns>A collection of tags that were created.</returns>
        [HttpPost]
        [Route( "EntityTagListSaveTagValues" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<EntityTagListTagBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "02886e54-6088-40ea-98be-9157ec2a3369" )]
        public IActionResult EntityTagListSaveTagValues( [FromBody] EntityTagListSaveTagValuesOptionsBag options )
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                Person currentPerson = RockRequestContext.CurrentPerson;
                int? currentPersonId = currentPerson.Id;
                var entityTypeId = EntityTypeCache.GetId( options.EntityTypeGuid );
                var entityGuid = Reflection.GetEntityGuidForEntityType( options.EntityTypeGuid, options.EntityKey, false, rockContext );

                if ( entityGuid != Guid.Empty && entityGuid != null )
                {
                    var tagService = new TagService( rockContext );
                    var taggedItemService = new TaggedItemService( rockContext );
                    var person = currentPersonId.HasValue ? new PersonService( rockContext ).Get( currentPersonId.Value ) : null;

                    // Get the existing tagged items for this entity
                    var existingTaggedItems = new List<TaggedItem>();
                    foreach ( var taggedItem in taggedItemService.Get( entityTypeId ?? 0, options.EntityQualifierColumn, options.EntityQualifierValue, currentPersonId, entityGuid.Value, options.CategoryGuid, options.ShowInactiveTags ) )
                    {
                        if ( taggedItem.IsAuthorized( Security.Authorization.VIEW, person ) )
                        {
                            existingTaggedItems.Add( taggedItem );
                        }
                    }

                    // Get tag values after user edit
                    var currentTags = new List<Tag>();
                    foreach ( var tagBag in options.Tags )
                    {
                        var tagName = tagBag.Name;

                        if ( tagName.IsNullOrWhiteSpace() )
                        {
                            continue;
                        }

                        // Only if this is a new tag, create it
                        var tag = tagService.Get( entityTypeId ?? 0, options.EntityQualifierColumn, options.EntityQualifierValue, currentPersonId, tagName, options.CategoryGuid, options.ShowInactiveTags );

                        if ( currentPerson.PrimaryAlias != null && tag == null )
                        {
                            var cat = CategoryCache.Get( options.CategoryGuid ?? Guid.Empty );
                            var categoryId = cat != null ? cat.Id : ( int? ) null;

                            tag = new Tag();
                            tag.EntityTypeId = entityTypeId;
                            tag.CategoryId = categoryId;
                            tag.EntityTypeQualifierColumn = options.EntityQualifierColumn;
                            tag.EntityTypeQualifierValue = options.EntityQualifierValue;
                            tag.OwnerPersonAliasId = currentPerson.PrimaryAlias.Id;
                            tag.Name = tagName;
                            tagService.Add( tag );
                        }

                        if ( tag != null )
                        {
                            currentTags.Add( tag );
                        }
                    }

                    rockContext.SaveChanges();

                    var currentNames = currentTags.Select( t => t.Name ).ToList();
                    var existingNames = existingTaggedItems.Select( t => t.Tag.Name ).ToList();

                    // Delete any tagged items that user removed
                    foreach ( var taggedItem in existingTaggedItems )
                    {
                        if ( !currentNames.Contains( taggedItem.Tag.Name, StringComparer.OrdinalIgnoreCase ) && taggedItem.IsAuthorized( Rock.Security.Authorization.TAG, person ) )
                        {
                            existingNames.Remove( taggedItem.Tag.Name );
                            taggedItemService.Delete( taggedItem );
                        }
                    }
                    rockContext.SaveChanges();

                    // Add any tagged items that user added
                    foreach ( var tag in currentTags )
                    {
                        // If the tagged item was not already there, and (it's their personal tag OR they are authorized to use it) then add it.
                        if ( !existingNames.Contains( tag.Name, StringComparer.OrdinalIgnoreCase ) &&
                             (
                                ( tag.OwnerPersonAliasId != null && tag.OwnerPersonAliasId == currentPerson.PrimaryAlias.Id ) ||
                                tag.IsAuthorized( Rock.Security.Authorization.TAG, person )
                             )
                           )
                        {
                            var taggedItem = new TaggedItem();
                            taggedItem.TagId = tag.Id;
                            taggedItem.EntityTypeId = entityTypeId ?? 0;
                            taggedItem.EntityGuid = entityGuid.Value;
                            taggedItemService.Add( taggedItem );
                        }
                    }
                    rockContext.SaveChanges();

                    var currentTagBags = currentTags.Select( t => GetTagBagFromTag( t ) ).ToList();
                    return Ok( currentTagBags );
                }

                return BadRequest( "Cannot get entity guid from given entity key and entity type GUID." );
            }
        }

        private static EntityTagListTagBag GetTagBagFromTag( Tag tag )
        {
            return new EntityTagListTagBag
            {
                IdKey = tag.IdKey,
                BackgroundColor = tag.BackgroundColor,
                Category = tag.Category != null
                    ? new ListItemBag
                    {
                        Value = tag.Category.Guid.ToString(),
                        Text = tag.Category.ToString()
                    }
                    : null,
                EntityTypeGuid = tag.EntityTypeId.HasValue ? EntityTypeCache.Get( tag.EntityTypeId.Value ).Guid : Guid.Empty,
                IconCssClass = tag.IconCssClass,
                IsPersonal = tag.OwnerPersonAliasId.HasValue,
                Name = tag.Name
            };
        }

        #endregion

        #region Entity Picker

        /// <summary>
        /// Gets the entity type GUIDs to be displayed in the entity type picker part of the entity picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of unique identifiers of the entity types.</returns>
        [HttpPost]
        [Route( "EntityPickerGetEntityTypeGuids" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<string> ) )]
        [Rock.SystemGuid.RestActionGuid( "8E92F72E-235A-4192-9C09-742F94849D62" )]
        public IActionResult EntityPickerGetEntityTypeGuids( [FromBody] EntityPickerGetEntityTypeGuidsOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityTypeGuids = new EntityTypeService( RockApp.Current.CreateRockContext() )
                    .Queryable()
                    .Where( e => e.IsEntity == true && e.SingleValueFieldTypeId.HasValue )
                    .Select( e => e.Guid.ToString() )
                    .ToList();

                return Ok( entityTypeGuids );
            }
        }

        /// <summary>
        /// Gets the single value field type Guid of the given entity type
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A GUID of the field type</returns>
        [HttpPost]
        [Route( "EntityPickerGetFieldTypeConfiguration" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( EntityPickerGetFieldTypeConfigurationResultsBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "6BDA28C3-E6D7-42EB-9011-0C076455D4A7" )]
        public IActionResult EntityPickerGetFieldTypeConfiguration( [FromBody] EntityPickerGetFieldTypeConfigurationOptionsBag options )
        {
            if ( options.EntityTypeGuid == null )
            {
                return NotFound();
            }

            var entityType = EntityTypeCache.Get( options.EntityTypeGuid );

            if ( entityType == null )
            {
                return NotFound();
            }

            var fieldType = entityType.SingleValueFieldType;
            var fieldTypeGuid = fieldType.Guid;

            if ( fieldType == null || fieldTypeGuid == null )
            {
                return NotFound();
            }

            var field = fieldType.Field;

            // The value comes from the request, so it is not passed on. Passing it
            // would let the caller list options they are not allowed to view.
            var configurationValues = field.GetPublicConfigurationValues( new Dictionary<string, string>(), Field.ConfigurationValueUsage.Edit, null );

            return Ok( new EntityPickerGetFieldTypeConfigurationResultsBag
            {
                FieldTypeGuid = fieldTypeGuid,
                FieldTypeName = fieldType.Name.Replace( " ", string.Empty ),
                FieldTypePluralName = fieldType.Name.Replace( " ", string.Empty ).Pluralize(),
                ConfigurationValues = configurationValues
            } );
        }

        #endregion

        #region Entity Type Picker

        /// <summary>
        /// Gets the entity types that can be displayed in the entity type picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the entity types.</returns>
        [HttpPost]
        [Route( "EntityTypePickerGetEntityTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "AFDD3D40-5856-478B-A41A-0539127F0631" )]
        public IActionResult EntityTypePickerGetEntityTypes( [FromBody] EntityTypePickerGetEntityTypesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var itemQuery = EntityTypeCache.All( rockContext )
                    .Where( t => t.IsEntity );

                if ( options.EntityTypeGuids != null && options.EntityTypeGuids.Any() )
                {
                    itemQuery = itemQuery.Where( t => options.EntityTypeGuids.Contains( t.Guid ) );
                }

                if ( options.ExcludedEntityTypeGuids != null && options.ExcludedEntityTypeGuids.Any() )
                {
                    itemQuery = itemQuery.Where( t => !options.ExcludedEntityTypeGuids.Contains( t.Guid ) );
                }

                var items = itemQuery
                    .OrderByDescending( t => t.IsCommon )
                    .ThenBy( t => t.FriendlyName )
                    .Select( t => new ListItemBag
                    {
                        Value = t.Guid.ToString(),
                        Text = t.FriendlyName,
                        Category = t.IsCommon ? "Common" : "All Entities"
                    } )
                    .ToList();

                return Ok( items );
            }
        }

        #endregion

        #region Ethnicity Picker

        /// <summary>
        /// Gets the ethnicities that can be displayed in the ethnicity picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the ethnicities and the label for the control.</returns>
        [HttpPost]
        [Route( "EthnicityPickerGetEthnicities" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( EthnicityPickerGetEthnicitiesResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "a04bddf8-4169-47f8-8b03-ee8e2f110b35" )]
        public IActionResult EthnicityPickerGetEthnicities()
        {
            var ethnicities = DefinedTypeCache.Get( SystemGuid.DefinedType.PERSON_ETHNICITY ).DefinedValues
                .Select( e => new ListItemBag { Text = e.Value, Value = e.Guid.ToString() } )
                .ToList();

            return Ok( new EthnicityPickerGetEthnicitiesResultsBag
            {
                Ethnicities = ethnicities,
                Label = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.PERSON_ETHNICITY_LABEL )
            } );
        }

        #endregion

        #region Event Calendar Picker

        /// <summary>
        /// Gets the event calendars that can be displayed in the event calendar picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag" /> objects that represent the event calendars.</returns>
        [HttpPost]
        [Route( "EventCalendarPickerGetEventCalendars" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "92d88be0-2971-441a-b582-eec304ce4bc9" )]
        public IActionResult EventCalendarPickerGetEventCalendars()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var calendars = EventCalendarCache.All();
                var calendarList = new List<ListItemBag>();

                foreach ( EventCalendarCache eventCalendar in calendars )
                {
                    if ( !eventCalendar.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                    {
                        continue;
                    }

                    calendarList.Add( new ListItemBag { Text = eventCalendar.Name, Value = eventCalendar.Guid.ToString() } );
                }

                return Ok( calendarList );
            }
        }

        #endregion

        #region Event Item Picker

        /// <summary>
        /// Gets the event items that can be displayed in the event item picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the event items.</returns>
        [HttpPost]
        [Route( "EventItemPickerGetEventItems" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "1D558F8A-08C9-4B62-A3A9-853C9F66B748" )]
        public IActionResult EventItemPickerGetEventItems( [FromBody] EventItemPickerGetEventItemsOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var lowerValue = options.DateRangeStart.AsDateTime();
                var upperValue = options.DateRangeEnd.AsDateTime();

                // Swap the values if they are backwards
                if ( lowerValue > upperValue )
                {
                    var temp = lowerValue;
                    lowerValue = upperValue;
                    upperValue = temp;
                }

                var eventItems = new EventCalendarItemService( rockContext ).Queryable()
                    .Include( eci => eci.EventCalendar )
                    .Where( eci => options.RootCalendar == Guid.Empty || eci.EventCalendar.Guid == options.RootCalendar )
                    .Where( eci => options.IncludeInactive || eci.EventItem.IsActive )
                    .ToList()
                    .Where( eci => eci.EventCalendar.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                    .Where( eci => (!lowerValue.HasValue && !upperValue.HasValue) || eci.EventItem.GetStartTimes( lowerValue.Value, upperValue.Value ).Any() )
                    .Select( eci => new ListItemBag
                    {
                        Category = eci.EventCalendar.Name,
                        Value = eci.EventItem.Guid.ToString(),
                        Text = eci.EventItem.Name
                    } )
                    .OrderBy( i => i.Category )
                    .ThenBy( i => i.Text )
                    .ToList();

                return Ok( eventItems );
            }
        }

        #endregion

        #region Event Item Occurrence Picker

        /// <summary>
        /// Gets the event items that can be displayed in the event item picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the event items.</returns>
        [HttpPost]
        [Route( "EventItemOccurrencePickerGetEventItemOccurrences" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "1E837165-A003-4CC7-B870-15D7640826EE" )]
        public IActionResult EventItemOccurrencePickerGetEventItemOccurrences( [FromBody] EventItemOccurrencePickerGetEventItemOccurrencesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var lowerValue = options.DateRangeStart.AsDateTime() ?? RockDateTime.Today.AddYears( -1 ).AddDays( 1 );
                var upperValue = options.DateRangeEnd.AsDateTime() ?? RockDateTime.Today.AddYears( 1 ).AddDays( -1 );

                // Swap the values if they are backwards
                if ( lowerValue > upperValue )
                {
                    var temp = lowerValue;
                    lowerValue = upperValue;
                    upperValue = temp;
                }

                var eventItemOccurences = new EventItemOccurrenceService( rockContext )
                    .Queryable()
                    .Include( eio => eio.EventItem.EventCalendarItems.Select( eci => eci.EventCalendar ) )
                    .Where( eio => eio.EventItem.Guid == options.EventItem )
                    .Where( eio => options.IncludeInactive || eio.EventItem.IsActive )
                    .ToList()
                    .Where( eio => eio.EventItem.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                    .Where( eio => eio.EventItem.GetStartTimes( lowerValue, upperValue ).Any() )
                    .Select( eio => new
                    {
                        eio.Guid,
                        eio.NextStartDateTime,
                        CampusName = eio.Campus != null ? eio.Campus.Name : "All Campuses",
                        Order = eio.CampusId.HasValue ? 1 : 0
                    } )
                    .OrderBy( eio => eio.Order )
                    .ThenBy( eio => eio.CampusName )
                    .ThenBy( eio => eio.NextStartDateTime ?? DateTime.MinValue )
                    .Select( eio => new ListItemBag
                    {
                        Text = eio.NextStartDateTime.HasValue ?
                                string.Format( "{0} - {1}", eio.CampusName, eio.NextStartDateTime.Value.ToShortDateTimeString() ) :
                                eio.CampusName,
                        Value = eio.Guid.ToString()
                    }
                    )
                    .ToList();

                return Ok( eventItemOccurences );
            }
        }

        #endregion

        #region Field Type Editor

        /// <summary>
        /// Gets the available field types for the current person.
        /// </summary>
        /// <param name="options">The options that provide details about the request.</param>
        /// <returns>A collection <see cref="ListItemBag"/> that represents the field types that are available.</returns>
        [HttpPost]
        [Route( "FieldTypeEditorGetAvailableFieldTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "FEDEF3F7-FCB0-4538-9629-177C7D2AE06F" )]
        public IActionResult FieldTypeEditorGetAvailableFieldTypes( [FromBody] FieldTypeEditorGetAvailableFieldTypesOptionsBag options )
        {
            var fieldTypes = FieldTypeCache.All()
                .Where( f => f.Platform.HasFlag( Rock.Utility.RockPlatform.Obsidian ) )
                .ToList();

            var fieldTypeItems = fieldTypes
                .Select( f => new ListItemBag
                {
                    Text = f.Name,
                    Value = f.Guid.ToString(),
                    Category = f.Field?.GetType().GetCustomAttribute<UniversalFieldTypeGuidAttribute>()?.Guid.ToString()
                } )
                .ToList();

            return Ok( fieldTypeItems );
        }

        /// <summary>
        /// Gets the attribute configuration information provided and returns a new
        /// set of configuration data.
        /// </summary>
        /// <remarks>
        /// This is used by the attribute editor control when a field type makes
        /// a change that requires new data to be retrieved in order for it to
        /// continue editing the attribute.
        /// </remarks>
        /// <param name="options">The view model that contains the update request.</param>
        /// <returns>An instance of <see cref="FieldTypeEditorUpdateAttributeConfigurationResultBag"/> that represents the state of the attribute configuration.</returns>
        [HttpPost]
        [Route( "FieldTypeEditorUpdateAttributeConfiguration" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( FieldTypeEditorUpdateAttributeConfigurationResultBag ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "AFDF0EC4-5D17-4278-9FA6-3F859F38E3B5" )]
        public IActionResult FieldTypeEditorUpdateAttributeConfiguration( [FromBody] FieldTypeEditorUpdateAttributeConfigurationOptionsBag options )
        {
            // This is only used by the attribute editor on administrative
            // blocks. The caller supplies arbitrary configuration values and
            // the field type turns them into public edit data, so it must
            // never be available to anonymous or non-staff callers.
            if ( RockRequestContext.CurrentPerson == null || !IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ ) )
            {
                return Unauthorized();
            }

            var fieldType = Rock.Web.Cache.FieldTypeCache.Get( options.FieldTypeGuid )?.Field;

            if ( fieldType == null )
            {
                return BadRequest( "Unknown field type." );
            }

            // Convert the public configuration options into our private
            // configuration options (values).
            var configurationValues = fieldType.GetPrivateConfigurationValues( options.ConfigurationValues );
            configurationValues = Field.Helper.RemoveDynamicListSources( configurationValues, RockRequestContext.CurrentPerson );

            // Convert the default value from the public value into our
            // private internal value.
            var privateDefaultValue = fieldType.GetPrivateEditValue( options.DefaultValue, configurationValues );

            // Get the new configuration properties from the currently selected
            // options.
            var configurationProperties = fieldType.GetPublicEditConfigurationProperties( configurationValues );

            // Get the public configuration options from the internal options (values).
            var publicAdminConfigurationValues = fieldType.GetPublicConfigurationValues( configurationValues, Field.ConfigurationValueUsage.Configure, null );

            // Return the custom values exactly as they were posted so the
            // editor keeps them when the attribute is saved.
            foreach ( var key in publicAdminConfigurationValues.Keys.ToList() )
            {
                var postedKey = options.ConfigurationValues?.Keys
                    .FirstOrDefault( k => k.Equals( key, StringComparison.OrdinalIgnoreCase ) );

                if ( postedKey != null && key.Equals( "customValues", StringComparison.OrdinalIgnoreCase ) )
                {
                    publicAdminConfigurationValues[key] = options.ConfigurationValues[postedKey];
                }
            }

            // Get the public configuration options from the internal options (values).
            // The posted default value is not passed on, so it cannot make
            // options the person is not allowed to view appear in the list.
            var publicEditConfigurationValues = fieldType.GetPublicConfigurationValues( configurationValues, Field.ConfigurationValueUsage.Edit, null );

            string valueFormat = null;

            if ( fieldType is Field.FieldType hintFieldType )
            {
                valueFormat = hintFieldType.GetFieldHints( configurationValues )?.ValueFormat;
            }

            // If the field type contributes security grant rules (e.g. an
            // Asset field that needs the asset/file manager picker to work),
            // mint an attribute-specific token here so the default value
            // editor has the access it needs before the attribute has been
            // saved. Mirrors the per-attribute grant generated in
            // PublicAttributeHelper.GetPublicAttributeForEdit and lets
            // RockField.obs pick it up via the attribute's securityGrantToken.
            string securityGrantToken = null;

            if ( fieldType is ISecurityGrantFieldType securityGrantFieldType )
            {
                var securityGrant = new SecurityGrant();

                securityGrantFieldType.AddRulesToSecurityGrant( securityGrant, configurationValues );

                if ( securityGrant.Rules.Count > 0 )
                {
                    securityGrant.SetLifetime( TimeSpan.FromDays( 1 ) );
                    securityGrantToken = securityGrant.ToToken();
                }
            }

            return Ok( new FieldTypeEditorUpdateAttributeConfigurationResultBag
            {
                ConfigurationProperties = configurationProperties,
                AdminConfigurationValues = publicAdminConfigurationValues,
                EditConfigurationValues = publicEditConfigurationValues,
                ValueFormat = valueFormat,
                DefaultValue = fieldType.GetPublicEditValue( privateDefaultValue, configurationValues ),
                SecurityGrantToken = securityGrantToken
            } );
        }

        #endregion

        #region Field Type Picker

        /// <summary>
        /// Gets the field types that can be displayed in the field type picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the field types.</returns>
        [HttpPost]
        [Route( "FieldTypePickerGetFieldTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "AB53509A-C8A9-481B-839F-DA53232A698A" )]
        public IActionResult FieldTypePickerGetFieldTypes()
        {
            List<ListItemBag> items = new List<ListItemBag> { };

            foreach ( var item in FieldTypeCache.All() )
            {
                items.Add( new ListItemBag { Text = item.Name, Value = item.Guid.ToString() } );
            }

            return Ok( items );
        }

        #endregion

        #region Financial Gateway Picker

        /// <summary>
        /// Gets the financial gateways that can be displayed in the financial gateway picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the financial gateways.</returns>
        [HttpPost]
        [Route( "FinancialGatewayPickerGetFinancialGateways" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "DBF12D3D-09BF-419F-A315-E3B6C0206344" )]
        public IActionResult FinancialGatewayPickerGetFinancialGateways( [FromBody] FinancialGatewayPickerGetFinancialGatewaysOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                List<ListItemBag> items = new List<ListItemBag> { };

                var gateways = new FinancialGatewayService( rockContext )
                    .Queryable()
                    .AsNoTracking()
                    .Where( g => g.EntityTypeId.HasValue )
                    .OrderBy( g => g.Name )
                    .ToList();

                foreach ( var gateway in gateways )
                {
                    var entityType = EntityTypeCache.Get( gateway.EntityTypeId.Value );
                    GatewayComponent component = GatewayContainer.GetComponent( entityType.Name );

                    // TODO: Need to see if the gateway is selected e.g. gateway.Guid == options.selectedGuid
                    // Add the gateway if the control is configured to show all of the gateways.
                    if ( options.IncludeInactive && options.ShowAllGatewayComponents )
                    {
                        items.Add( new ListItemBag { Text = gateway.Name, Value = gateway.Guid.ToString() } );
                        continue;
                    }

                    // Do not add if the component or gateway is not active and the controls has ShowInactive set to false.
                    if ( options.IncludeInactive == false && ( gateway.IsActive == false || component == null || component.IsActive == false ) )
                    {
                        continue;
                    }

                    if ( options.ShowAllGatewayComponents == false && ( component == null || component.SupportsRockInitiatedTransactions == false ) )
                    {
                        continue;
                    }

                    items.Add( new ListItemBag { Text = gateway.Name, Value = gateway.Guid.ToString() } );
                }

                return Ok( items );
            }
        }

        #endregion

        #region Financial Statement Template Picker

        /// <summary>
        /// Gets the financial statement templates that can be displayed in the financial statement template picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the financial statement templates.</returns>
        [HttpPost]
        [Route( "FinancialStatementTemplatePickerGetFinancialStatementTemplates" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "4E10F2DC-BD7C-4F75-919C-B3F71868ED24" )]
        public IActionResult FinancialStatementTemplatePickerGetFinancialStatementTemplates()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                List<ListItemBag> items = new FinancialStatementTemplateService( rockContext )
                    .Queryable()
                    .Where( s => s.IsActive == true )
                    .Select( i => new ListItemBag
                    {
                        Value = i.Guid.ToString(),
                        Text = i.Name
                    } )
                    .OrderBy( a => a.Text )
                    .ToList();

                return Ok( items );
            }
        }

        #endregion

        #region Following

        /// <summary>
        /// Determines if the entity is currently being followed by the logged in person.
        /// </summary>
        /// <param name="options">The options that describe which entity to be checked.</param>
        /// <returns>A <see cref="FollowingGetFollowingResponseBag"/> that contains the followed state of the entity.</returns>
        [HttpPost]
        [Route( "FollowingGetFollowing" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( FollowingGetFollowingResponseBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "FA1CC136-A994-4870-9507-818EA7A70F01" )]
        public IActionResult FollowingGetFollowing( [FromBody] FollowingGetFollowingOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( RockRequestContext.CurrentPerson == null )
                {
                    return Unauthorized();
                }

                // Get the entity type identifier to use to lookup the entity.
                int? entityTypeId = EntityTypeCache.GetId( options.EntityTypeGuid );

                if ( !entityTypeId.HasValue )
                {
                    return NotFound();
                }

                int? entityId = null;

                // Special handling for a person record, need to translate it to
                // a person alias record.
                if ( entityTypeId.Value == EntityTypeCache.GetId<Person>() )
                {
                    entityTypeId = EntityTypeCache.GetId<PersonAlias>();
                    entityId = new PersonService( rockContext ).Get( options.EntityKey, true )?.PrimaryAliasId;
                }
                else
                {
                    // Get the entity identifier to use for the following query.
                    entityId = Reflection.GetEntityIdForEntityType( entityTypeId.Value, options.EntityKey, true, rockContext );
                }

                if ( !entityId.HasValue )
                {
                    return NotFound();
                }

                var purposeKey = options.PurposeKey ?? string.Empty;

                // Look for any following objects that match the criteria.
                var followings = new FollowingService( rockContext ).Queryable()
                    .Where( f =>
                        f.EntityTypeId == entityTypeId.Value &&
                        f.EntityId == entityId.Value &&
                        f.PersonAlias.PersonId == RockRequestContext.CurrentPerson.Id &&
                        ( ( f.PurposeKey == null && purposeKey == "" ) || f.PurposeKey == purposeKey ) );

                return Ok( new FollowingGetFollowingResponseBag
                {
                    IsFollowing = followings.Any()
                } );
            }
        }

        /// <summary>
        /// Sets the following state of the entity for the logged in person.
        /// </summary>
        /// <param name="options">The options that describe which entity to be followed or unfollowed.</param>
        /// <returns>An HTTP status code that indicates if the request was successful.</returns>
        [HttpPost]
        [Route( "FollowingSetFollowing" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "An empty response indicates the following was set successfully." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "8CA2EAFB-E577-4F65-8D96-F42D8D5AAE7A" )]
        public IActionResult FollowingSetFollowing( [FromBody] FollowingSetFollowingOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var followingService = new FollowingService( rockContext );

                if ( RockRequestContext.CurrentPerson == null )
                {
                    return Unauthorized();
                }

                // Get the entity type identifier to use to lookup the entity.
                int? entityTypeId = EntityTypeCache.GetId( options.EntityTypeGuid );

                if ( !entityTypeId.HasValue )
                {
                    return NotFound();
                }

                int? entityId = null;

                // Special handling for a person record, need to translate it to
                // a person alias record.
                if ( entityTypeId.Value == EntityTypeCache.GetId<Person>() )
                {
                    entityTypeId = EntityTypeCache.GetId<PersonAlias>();
                    entityId = new PersonService( rockContext ).Get( options.EntityKey, true )?.PrimaryAliasId;
                }
                else
                {
                    // Get the entity identifier to use for the following query.
                    entityId = Reflection.GetEntityIdForEntityType( entityTypeId.Value, options.EntityKey, true, rockContext );
                }

                if ( !entityId.HasValue )
                {
                    return NotFound();
                }

                var purposeKey = options.PurposeKey ?? string.Empty;

                // Look for any following objects that match the criteria.
                var followings = followingService.Queryable()
                    .Where( f =>
                        f.EntityTypeId == entityTypeId.Value &&
                        f.EntityId == entityId.Value &&
                        f.PersonAlias.PersonId == RockRequestContext.CurrentPerson.Id &&
                        ( ( f.PurposeKey == null && purposeKey == "" ) || f.PurposeKey == purposeKey ) );

                if ( options.IsFollowing )
                {
                    // Already following, don't need to add a new record.
                    if ( followings.Any() )
                    {
                        return Ok();
                    }

                    /*
                        11/16/2026 - MSE

                        Following an entity shows it in the person's followed items and sends
                        following events about it, so the person must be able to view it. People
                        can still follow other people, because person VIEW is allowed by default.
                        Unfollow is not checked, so a person can always stop following.

                        Reason: Do not follow records the caller cannot view.
                    */
                    var followEntityType = EntityTypeCache.Get( options.EntityTypeGuid );
                    var followEntity = followEntityType != null ? Reflection.GetIEntityForEntityType( followEntityType.GetEntityType(), options.EntityKey, true, rockContext ) : null;

                    if ( followEntity is ISecured followSecured && !followSecured.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                    {
                        return Unauthorized();
                    }

                    var following = new Following
                    {
                        EntityTypeId = entityTypeId.Value,
                        EntityId = entityId.Value,
                        PersonAliasId = RockRequestContext.CurrentPerson.PrimaryAliasId.Value,
                        PurposeKey = purposeKey
                    };

                    followingService.Add( following );

                    if ( !following.IsValid )
                    {
                        return BadRequest( string.Join( ", ", following.ValidationResults.Select( r => r.ErrorMessage ) ) );
                    }
                }
                else
                {
                    foreach ( var following in followings )
                    {
                        // Don't check security here because a person is allowed
                        // to un-follow/delete something they previously followed.
                        followingService.Delete( following );
                    }
                }

#if REVIEW_NETFRAMEWORK
                System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif

                rockContext.SaveChanges();

                return Ok();
            }
        }

        #endregion

        #region Geo Picker

        /// <summary>
        /// Retrieve the configuration settings for Google Maps.
        /// </summary>
        /// <returns>The object that describes the configuration required to display a Google Map.</returns>
        [HttpPost]
        [Route( "GeoPickerGetGoogleMapSettings" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( GeoPickerGoogleMapSettingsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "a3e0af9b-36d3-4ec8-a983-0087488c553d" )]
        public IActionResult GeoPickerGetGoogleMapSettings( [FromBody] GeoPickerGetGoogleMapSettingsOptionsBag options )
        {
            // Map Styles
            Guid mapStyleValueGuid = options.MapStyleValueGuid == null || options.MapStyleValueGuid.IsEmpty() ? Rock.SystemGuid.DefinedValue.MAP_STYLE_ROCK.AsGuid() : options.MapStyleValueGuid;
            string mapStyle = "null";
            string markerColor = "";
            string mapId = string.Empty;

            try
            {
                DefinedValueCache dvcMapStyle = DefinedValueCache.Get( mapStyleValueGuid );
                if ( dvcMapStyle != null )
                {
                    var dynamicMapStyle = dvcMapStyle.GetAttributeValue( "DynamicMapStyle" );
                    if ( dynamicMapStyle.IsNotNullOrWhiteSpace() )
                    {
                        mapStyle = dynamicMapStyle;
                    }
                    mapId = dvcMapStyle.GetAttributeValue( "core_GoogleMapId" );
                    var colors = dvcMapStyle.GetAttributeValue( "Colors" ).Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
                    if ( colors.Any() )
                    {
                        markerColor = colors.First().Replace( "#", "" );
                    }
                }
            }
            catch { } // oh well...

            // Google API Key
            string googleApiKey = GlobalAttributesCache.Get().GetValue( "GoogleAPIKey" );

            // Default map location
            double? centerLatitude = null;
            double? centerLongitude = null;
            Guid guid = GlobalAttributesCache.Get().GetValue( "OrganizationAddress" ).AsGuid();

            if ( !guid.Equals( Guid.Empty ) )
            {
                var location = new Rock.Model.LocationService( RockApp.Current.CreateRockContext() ).Get( guid );
#if REVIEW_NETFRAMEWORK
                if ( location != null && location.GeoPoint != null && location.GeoPoint.Latitude != null && location.GeoPoint.Longitude != null )
                {
                    centerLatitude = location.GeoPoint.Latitude;
                    centerLongitude = location.GeoPoint.Longitude;
                }
#else
                if ( location != null && location.Latitude.HasValue && location.Longitude.HasValue )
                {
                    centerLatitude = location.Latitude.Value;
                    centerLongitude = location.Longitude.Value;
                }
#endif
            }

            return Ok( new GeoPickerGoogleMapSettingsBag
            {
                MapStyle = mapStyle,
                MarkerColor = markerColor,
                GoogleApiKey = googleApiKey,
                CenterLatitude = centerLatitude,
                CenterLongitude = centerLongitude,
                GoogleMapId = mapId
            } );
        }

        #endregion

        #region Grade Picker

        /// <summary>
        /// Gets the school grades that can be displayed in the grade picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the grades.</returns>
        [HttpPost]
        [Route( "GradePickerGetGrades" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "2C8F0B8E-F54D-460D-91DB-97B34A9AA174" )]
        public IActionResult GradePickerGetGrades( GradePickerGetGradesOptionsBag options )
        {
            var schoolGrades = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.SCHOOL_GRADES.AsGuid() );

            if ( schoolGrades == null )
            {
                return NotFound();
            }

            var list = new List<ListItemBag>();
            var selectedValues = options.SelectedValues ?? new List<string>();

            foreach ( var schoolGrade in schoolGrades.DefinedValues.OrderByDescending( a => a.Value.AsInteger() ) )
            {
                var value = options.UseGuidAsValue ? schoolGrade.Guid.ToString() : schoolGrade.Value;
                var isSelected = selectedValues.Contains( value, StringComparer.OrdinalIgnoreCase );

                // Hide inactive grades, but keep one that is already selected so that
                // editing a person whose grade was made inactive doesn't clear it.
                if ( !schoolGrade.IsActive && !isSelected )
                {
                    continue;
                }

                ListItemBag listItem = new ListItemBag();
                if ( options.UseAbbreviation )
                {
                    string abbreviation = schoolGrade.GetAttributeValue( "Abbreviation" );
                    listItem.Text = string.IsNullOrWhiteSpace( abbreviation ) ? schoolGrade.Description : abbreviation;
                }
                else
                {
                    listItem.Text = schoolGrade.Description;
                }

                listItem.Value = value;

                list.Add( listItem );
            }

            return Ok( list );
        }

        #endregion

        #region Group and Role Picker

        /// <summary>
        /// Gets the roles that can be displayed in the group and role picker for the specified group.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent the groups.</returns>
        [HttpPost]
        [Route( "GroupAndRolePickerGetRoles" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "285de6f4-0bf0-47e4-bda5-bcaa5a18b990" )]
        public IActionResult GroupAndRolePickerGetRoles( [FromBody] GroupAndRolePickerGetRolesOptionsBag options )
        {
            if ( options == null )
            {
                return BadRequest();
            }

            if ( !IsGroupListPickerAuthorized( options.SecurityGrantToken, out var isGrantOnly ) )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var groupRoles = new List<ListItemBag>();
                var groupType = GroupTypeCache.Get( options.GroupTypeGuid );

                if ( groupType != null && IsGroupTypeAllowedForGroupListPicker( groupType, isGrantOnly ) )
                {
                    var groupTypeRoleService = new Rock.Model.GroupTypeRoleService( rockContext );
                    groupRoles = groupTypeRoleService.Queryable()
                        .Where( r => r.GroupType.Guid == options.GroupTypeGuid )
                        .OrderBy( r => r.Order )
                        .ThenBy( r => r.Name )
                        .Select( r => new ListItemBag { Text = r.Name, Value = r.Guid.ToString() } )
                        .ToList();
                }

                return Ok( groupRoles );
            }
        }

        #endregion

        #region Group Member Picker

        /// <summary>
        /// Gets the group members that can be displayed in the group member picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the group members.</returns>
        [HttpPost]
        [Route( "GroupMemberPickerGetGroupMembers" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "E0A893FD-0275-4251-BA6E-F669F110D179" )]
        public IActionResult GroupMemberPickerGetGroupMembers( [FromBody] GroupMemberPickerGetGroupMembersOptionsBag options )
        {
            var hasRestAccess = IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ );
            var grant = SecurityGrant.FromToken( options?.SecurityGrantToken );

            // Reject callers that have no possible way to be authorized before
            // looking anything up so we don't reveal which groups exist.
            if ( !hasRestAccess && grant == null )
            {
                return Unauthorized();
            }

            if ( options?.GroupGuid.HasValue != true )
            {
                return NotFound();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var group = new GroupService( rockContext ).Get( options.GroupGuid.Value );

                if ( group == null )
                {
                    return hasRestAccess ? ( IActionResult ) NotFound() : Unauthorized();
                }

                // Access requires either the REST action permission along with
                // VIEW access to the group, or a security grant that allows
                // the members of this specific group to be listed.
                var isAuthorized = ( hasRestAccess && group.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                    || grant?.IsAccessGranted( new GroupMemberPickerSecurityGrantRule.Access( group.Id ), Security.Authorization.VIEW ) == true;

                if ( !isAuthorized )
                {
                    return Unauthorized();
                }

                var list = new GroupMemberService( rockContext )
                    .Queryable()
                    .AsNoTracking()
                    .Where( m => m.GroupId == group.Id )
                    .Select( m => new
                    {
                        m.Guid,
                        m.Person.NickName,
                        m.Person.LastName,
                        m.Person.SuffixValueId,
                        m.Person.RecordTypeValueId
                    } )
                    .ToList()
                    .Select( m => new ListItemBag
                    {
                        Text = Person.FormatFullName( m.NickName, m.LastName, m.SuffixValueId, m.RecordTypeValueId ),
                        Value = m.Guid.ToString()
                    } )
                    .OrderBy( m => m.Text )
                    .ToList();

                if ( !list.Any() )
                {
                    return NotFound();
                }

                return Ok( list );
            }
        }

        #endregion

        #region Group Member Requirement Card

        /// <summary>
        /// Get the data needed to properly display the GroupMemberRequirementCard control
        /// </summary>
        /// <param name="options">The options that describe which data to load.</param>
        /// <returns>A <see cref="GroupMemberRequirementCardGetConfigResultsBag"/> containing everything the card needs to be displayed.</returns>
        [HttpPost]
        [Route( "GroupMemberRequirementCardGetConfig" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( GroupMemberRequirementCardGetConfigResultsBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [Rock.SystemGuid.RestActionGuid( "E3981034-6A58-48CB-85ED-F9900AA99934" )]
        public IActionResult GroupMemberRequirementCardGetConfig( [FromBody] GroupMemberRequirementCardGetConfigOptionsBag options )
        {
            if ( options.GroupRequirementGuid.IsEmpty() )
            {
                return BadRequest( "GroupRequirementGuid is required." );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var currentPerson = RockRequestContext.CurrentPerson;

                if ( currentPerson == null )
                {
                    return Unauthorized();
                }

                var groupRequirement = new GroupRequirementService( rockContext ).Get( options.GroupRequirementGuid );

                if ( groupRequirement == null )
                {
                    return NotFound();
                }

                var (groupMember, groupMemberRequirement) = GroupMemberRequirementCardGetGroupMemberAndRequirement( options.GroupMemberRequirementGuid, options.GroupMemberGuid, groupRequirement, rockContext );

                if ( groupMember == null )
                {
                    return NotFound();
                }

                // The card is shown to the member, to someone who can manage the group's members, or to viewers a block has granted access to the person.
                var canViewMember = groupMember.PersonId == currentPerson.Id
                    || groupMember.Group.IsAuthorized( Authorization.EDIT, currentPerson )
                    || groupMember.Group.IsAuthorized( Authorization.MANAGE_MEMBERS, currentPerson )
                    || SecurityGrant.FromToken( options.SecurityGrantToken )?.IsAccessGranted( groupMember.Person, Authorization.VIEW ) == true;

                if ( !canViewMember || !groupRequirement.GroupRequirementType.IsAuthorized( Authorization.VIEW, currentPerson ) )
                {
#if REVIEW_NETFRAMEWORK
                    return StatusCode( HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                }

                var labelKey = new
                {
                    RequirementMet = " Requirement Met",
                    RequirementNotMet = " Requirement Not Met",
                    RequirementMetWithWarning = "Requirement Met With Warning"
                };
                var groupRequirementType = groupRequirement.GroupRequirementType;
                var results = new GroupMemberRequirementCardGetConfigResultsBag();

                if (
                    groupRequirement.GroupRequirementType.RequirementCheckType == RequirementCheckType.Manual
                    && options.MeetsGroupRequirement != MeetsGroupRequirement.Meets
                )
                {
                    results.ManualRequirementControl = new GroupMemberRequirementCardSubControlConfigBag
                    {
                        Enabled = true,
                        Label = groupRequirement.GroupRequirementType.CheckboxLabel.IsNotNullOrWhiteSpace()
                            ? groupRequirement.GroupRequirementType.CheckboxLabel
                            : groupRequirement.GroupRequirementType.Name,
                        Icon = "ti ti-square ti-fw"
                    };
                }

                if ( options.CanOverride && options.MeetsGroupRequirement != MeetsGroupRequirement.Meets )
                {
                    results.OverrideRequirementControl = new GroupMemberRequirementCardSubControlConfigBag
                    {
                        Enabled = true,
                        Label = "Mark as Met",
                        Icon = "ti ti-circle-check ti-fw"
                    };
                }

                var hasNotMetWorkflow = groupRequirementType.WarningWorkflowTypeId.HasValue
                    && !groupRequirementType.ShouldAutoInitiateDoesNotMeetWorkflow
                    && options.MeetsGroupRequirement == MeetsGroupRequirement.NotMet;

                var hasWarningWorkflow = groupRequirementType.WarningWorkflowTypeId.HasValue
                    && !groupRequirementType.ShouldAutoInitiateWarningWorkflow
                    && options.MeetsGroupRequirement == MeetsGroupRequirement.MeetsWithWarning;

                if ( hasNotMetWorkflow )
                {
                    results.NotMetWorkflowControl = new GroupMemberRequirementCardSubControlConfigBag
                    {
                        Enabled = true,
                        Label = groupRequirementType.DoesNotMeetWorkflowLinkText.IsNotNullOrWhiteSpace()
                            ? groupRequirementType.DoesNotMeetWorkflowLinkText
                            : "Requirement Not Met",
                        Icon = "ti ti-player-play ti-fw"
                    };
                }

                if ( hasWarningWorkflow )
                {
                    results.WarningWorkflowControl = new GroupMemberRequirementCardSubControlConfigBag
                    {
                        Enabled = true,
                        Label = groupRequirementType.WarningWorkflowLinkText.IsNotNullOrWhiteSpace() ?
                            groupRequirementType.WarningWorkflowLinkText :
                            "Requirement Met With Warning",
                        Icon = "ti ti-player-play ti-fw"
                    };
                }

                if ( groupMemberRequirement?.WasOverridden == true )
                {
                    results.IsOverridden = true;
                    results.OverriddenBy = groupMemberRequirement.OverriddenByPersonAlias.Person.FullName;
                    results.OverriddenAt = groupMemberRequirement.OverriddenDateTime.ToShortDateString();
                }

                results.Message = "Issue With Requirement.";

                switch ( options.MeetsGroupRequirement )
                {
                    case MeetsGroupRequirement.Meets:
                        results.Message = groupRequirementType.PositiveLabel.IsNotNullOrWhiteSpace() ? groupRequirementType.PositiveLabel : labelKey.RequirementMet;
                        break;
                    case MeetsGroupRequirement.NotMet:
                        results.Message = groupRequirementType.NegativeLabel.IsNotNullOrWhiteSpace() ? groupRequirementType.NegativeLabel : labelKey.RequirementNotMet;
                        break;
                    case MeetsGroupRequirement.MeetsWithWarning:
                        results.Message = groupRequirementType.WarningLabel.IsNotNullOrWhiteSpace() ? groupRequirementType.WarningLabel : labelKey.RequirementMetWithWarning;
                        break;
                }

                results.Summary = groupRequirementType.Summary;

                return Ok( results );
            }
        }

        /// <summary>
        /// Manually mark a GroupMemberRequirement as met
        /// </summary>
        /// <param name="options">The options that describe which item to mark met</param>
        [HttpPost]
        [Route( "GroupMemberRequirementCardMarkMetManually" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "An empty response indicates success." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [Rock.SystemGuid.RestActionGuid( "AE5A418A-645C-4EA5-A870-AA74F7109354" )]
        public IActionResult GroupMemberRequirementCardMarkMetManually( [FromBody] GroupMemberRequirementCardMarkMetManuallyOptionsBag options )
        {
            var currentPerson = RockRequestContext.CurrentPerson;

            if ( currentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var groupRequirement = new GroupRequirementService( rockContext ).Get( options.GroupRequirementGuid );

                if ( groupRequirement == null )
                {
                    return NotFound();
                }

                var (groupMember, groupMemberRequirement) = GroupMemberRequirementCardGetGroupMemberAndRequirement( options.GroupMemberRequirementGuid, options.GroupMemberGuid, groupRequirement, rockContext );

                if ( groupMember == null )
                {
                    return NotFound();
                }

                // Marking a requirement met takes the same access as editing the member, and only manual requirements have a checkbox.
                var canEditMember = groupMember.Group.IsAuthorized( Authorization.EDIT, currentPerson )
                    || groupMember.Group.IsAuthorized( Authorization.MANAGE_MEMBERS, currentPerson )
                    || SecurityGrant.FromToken( options.SecurityGrantToken )?.IsAccessGranted( groupMember, Authorization.EDIT ) == true;

                if ( !canEditMember || !groupRequirement.GroupRequirementType.IsAuthorized( Authorization.VIEW, currentPerson ) )
                {
#if REVIEW_NETFRAMEWORK
                    return StatusCode( HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                }

                if ( groupRequirement.GroupRequirementType.RequirementCheckType != RequirementCheckType.Manual )
                {
                    return BadRequest( "Only manual requirements can be marked as met." );
                }

                if ( groupMemberRequirement == null )
                {
                    // Couldn't find the GroupMemberRequirement, so build a new one and mark it completed
                    groupMemberRequirement = new GroupMemberRequirement
                    {
                        GroupRequirementId = groupRequirement.Id,
                        GroupMemberId = groupMember.Id
                    };
                    new GroupMemberRequirementService( rockContext ).Add( groupMemberRequirement );
                }

                groupMemberRequirement.WasManuallyCompleted = true;
                groupMemberRequirement.ManuallyCompletedByPersonAliasId = currentPerson.PrimaryAliasId;
                groupMemberRequirement.ManuallyCompletedDateTime = RockDateTime.Now;
                groupMemberRequirement.RequirementMetDateTime = RockDateTime.Now;

                rockContext.SaveChanges();

                return Ok();
            }
        }

        /// <summary>
        /// Manually override a GroupMemberRequirement as met
        /// </summary>
        /// <param name="options">The options that describe which item to override</param>
        [HttpPost]
        [Route( "GroupMemberRequirementCardOverrideMarkMet" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "An empty response indicates success." )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "DA54A9CE-840F-4629-B270-7FCBAC86312C" )]
        public IActionResult GroupMemberRequirementCardOverrideMarkMet( [FromBody] GroupMemberRequirementCardMarkMetManuallyOptionsBag options )
        {
            var currentPerson = RockRequestContext.CurrentPerson;

            // Determine if current person is authorized to override
            if ( currentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var groupRequirement = new GroupRequirementService( rockContext ).Get( options.GroupRequirementGuid );

                if ( groupRequirement == null )
                {
                    return NotFound();
                }

                var (groupMember, groupMemberRequirement) = GroupMemberRequirementCardGetGroupMemberAndRequirement( options.GroupMemberRequirementGuid, options.GroupMemberGuid, groupRequirement, rockContext );

                if ( groupMember == null )
                {
                    return NotFound();
                }

                // Group type requirements have no group of their own, so leadership is checked in the member's group.
                var currentPersonIsLeaderOfCurrentGroup = new GroupMemberService( rockContext )
                    .GetByGroupId( groupMember.GroupId )
                    .Where( m => m.GroupRole.IsLeader )
                    .Select( m => m.PersonId )
                    .Contains( currentPerson.Id );

                bool currentPersonCanOverride = groupRequirement.AllowLeadersToOverride && currentPersonIsLeaderOfCurrentGroup;
                var hasPermissionToOverride = groupRequirement.GroupRequirementType.IsAuthorized( Rock.Security.Authorization.OVERRIDE, currentPerson );

                if ( !( currentPersonCanOverride || hasPermissionToOverride ) )
                {
#if REVIEW_NETFRAMEWORK
                    return StatusCode( HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                }

                if ( groupMemberRequirement == null )
                {
                    // Couldn't find the GroupMemberRequirement, so build a new one and mark it completed
                    groupMemberRequirement = new GroupMemberRequirement
                    {
                        GroupRequirementId = groupRequirement.Id,
                        GroupMemberId = groupMember.Id
                    };
                    new GroupMemberRequirementService( rockContext ).Add( groupMemberRequirement );
                }

                groupMemberRequirement.WasOverridden = true;
                groupMemberRequirement.OverriddenByPersonAliasId = currentPerson.PrimaryAliasId;
                groupMemberRequirement.OverriddenDateTime = RockDateTime.Now;
                groupMemberRequirement.RequirementMetDateTime = RockDateTime.Now;

                rockContext.SaveChanges();

                return Ok();
            }
        }

        /// <summary>
        /// Run the "not met" workflow for the given GroupMemberRequirement
        /// </summary>
        /// <param name="options">The options that describe which requirement to run the workflow on</param>
        [HttpPost]
        [Route( "GroupMemberRequirementCardRunNotMetWorkflow" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "Custom result data to indicate what is displayed next." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [Rock.SystemGuid.RestActionGuid( "A9202026-CAF8-4B68-BE95-263FAE77F92D" )]
        public IActionResult GroupMemberRequirementCardRunNotMetWorkflow( [FromBody] GroupMemberRequirementCardRunWorkflowOptionsBag options )
        {
            var currentPerson = RockRequestContext.CurrentPerson;

            if ( currentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var groupRequirement = new GroupRequirementService( rockContext ).Get( options.GroupRequirementGuid );

                if ( groupRequirement == null )
                {
                    return NotFound();
                }

                var groupMemberRequirementService = new GroupMemberRequirementService( rockContext );
                var (groupMember, groupMemberRequirement) = GroupMemberRequirementCardGetGroupMemberAndRequirement( options.GroupMemberRequirementGuid, options.GroupMemberGuid, groupRequirement, rockContext );

                if ( groupMember == null )
                {
                    return NotFound();
                }

                // Starting a workflow acts on the member's requirement, so it takes the same access as marking it met.
                var canEditMember = groupMember.Group.IsAuthorized( Authorization.EDIT, currentPerson )
                    || groupMember.Group.IsAuthorized( Authorization.MANAGE_MEMBERS, currentPerson )
                    || SecurityGrant.FromToken( options.SecurityGrantToken )?.IsAccessGranted( groupMember, Authorization.EDIT ) == true;

                if ( !canEditMember || !groupRequirement.GroupRequirementType.IsAuthorized( Authorization.VIEW, currentPerson ) )
                {
#if REVIEW_NETFRAMEWORK
                    return StatusCode( HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                }

                var groupRequirementType = groupRequirement.GroupRequirementType;

                if ( !groupRequirementType.DoesNotMeetWorkflowTypeId.HasValue )
                {
                    return BadRequest();
                }

                // Begin the workflow.
                var workflowType = WorkflowTypeCache.Get( groupRequirementType.DoesNotMeetWorkflowTypeId.Value );

                // If a workflow type is not persisted, let the user know that it did not work.
                if ( !workflowType.IsPersisted )
                {
                    return Ok( new
                    {
                        Alert = $"The Workflow Type '{workflowType.Name}' is not configured to be automatically persisted, and could not be started."
                    } );
                }

                if ( workflowType != null && ( workflowType.IsActive ?? true ) )
                {
                    // If there is a workflow ID in the group member requirement, navigate to that workflow entry page, otherwise, activate one.
                    Rock.Model.Workflow workflow;
                    if ( groupMemberRequirement != null && groupMemberRequirement.DoesNotMeetWorkflowId.HasValue )
                    {
                        workflow = new Rock.Model.WorkflowService( RockApp.Current.CreateRockContext() ).Get( groupMemberRequirement.DoesNotMeetWorkflowId.Value );
                        var qryParams = new Dictionary<string, string>
                            {
                                { "WorkflowTypeGuid", workflowType.Guid.ToString() },
                                { "WorkflowGuid", workflow.Guid.ToString() }
                            };
                        var workflowLink = new PageReference( options.WorkflowEntryLinkedPageValue, qryParams );

                        return Ok( new
                        {
                            GoTo = workflowLink.BuildUrl()
                        } );
                    }
                    else
                    {
                        if ( groupMemberRequirement == null )
                        {
                            // Couldn't find the GroupMemberRequirement, so build a new one
                            groupMemberRequirement = new GroupMemberRequirement
                            {
                                GroupRequirementId = groupRequirement.Id,
                                GroupMemberId = groupMember.Id
                            };
                            groupMemberRequirementService.Add( groupMemberRequirement );
                        }

                        workflow = Rock.Model.Workflow.Activate( workflowType, workflowType.Name );
                        workflow.SetAttributeValue( "Person", groupMember.Person.PrimaryAlias.Guid );
                        var processed = new Rock.Model.WorkflowService( RockApp.Current.CreateRockContext() ).Process( workflow, groupMemberRequirement, out List<string> workflowErrors );

                        if ( processed )
                        {
                            // Update the group member requirement with the workflow - could potentially overwrite an existing workflow ID, but that is expected.
                            groupMemberRequirement.DoesNotMeetWorkflowId = workflow.Id;
                            groupMemberRequirement.RequirementFailDateTime = RockDateTime.Now;
                            rockContext.SaveChanges();

                            if ( workflow.HasActiveEntryForm( RockRequestContext.CurrentPerson ) )
                            {
                                var message = $"A '{workflowType.Name}' workflow has been started.<br /><br />The new workflow has an active form that is ready for input.";

                                var qryParams = new Dictionary<string, string>
                                {
                                    { "WorkflowTypeGuid", workflowType.Guid.ToString() },
                                    { "WorkflowGuid", workflow.Guid.ToString() }
                                };

                                var workflowLink = new PageReference( options.WorkflowEntryLinkedPageValue, qryParams );

                                return Ok( new
                                {
                                    Open = workflowLink.BuildUrl(),
                                    Alert = message
                                } );
                            }
                            else
                            {
                                return Ok( new
                                {
                                    Alert = $"A '{workflowType.Name}' workflow was started."
                                } );
                            }
                        }
                    }
                }

                return Ok();
            }
        }

        /// <summary>
        /// Run the "warning" workflow for the given GroupMemberRequirement
        /// </summary>
        /// <param name="options">The options that describe which requirement to run the workflow on</param>
        [HttpPost]
        [Route( "GroupMemberRequirementCardRunWarningWorkflow" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "Custom result data to indicate what is displayed next." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [Rock.SystemGuid.RestActionGuid( "CD7F3FAF-975D-4BDA-8A2D-5E236E7942DD" )]
        public IActionResult GroupMemberRequirementCardRunWarningWorkflow( [FromBody] GroupMemberRequirementCardRunWorkflowOptionsBag options )
        {
            var currentPerson = RockRequestContext.CurrentPerson;

            if ( currentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var groupRequirement = new GroupRequirementService( rockContext ).Get( options.GroupRequirementGuid );

                if ( groupRequirement == null )
                {
                    return NotFound();
                }

                var groupMemberRequirementService = new GroupMemberRequirementService( rockContext );
                var (groupMember, groupMemberRequirement) = GroupMemberRequirementCardGetGroupMemberAndRequirement( options.GroupMemberRequirementGuid, options.GroupMemberGuid, groupRequirement, rockContext );

                if ( groupMember == null )
                {
                    return NotFound();
                }

                // Starting a workflow acts on the member's requirement, so it takes the same access as marking it met.
                var canEditMember = groupMember.Group.IsAuthorized( Authorization.EDIT, currentPerson )
                    || groupMember.Group.IsAuthorized( Authorization.MANAGE_MEMBERS, currentPerson )
                    || SecurityGrant.FromToken( options.SecurityGrantToken )?.IsAccessGranted( groupMember, Authorization.EDIT ) == true;

                if ( !canEditMember || !groupRequirement.GroupRequirementType.IsAuthorized( Authorization.VIEW, currentPerson ) )
                {
#if REVIEW_NETFRAMEWORK
                    return StatusCode( HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                }

                var groupRequirementType = groupRequirement.GroupRequirementType;

                if ( !groupRequirementType.WarningWorkflowTypeId.HasValue )
                {
                    return BadRequest();
                }

                // Begin the workflow.
                var workflowType = WorkflowTypeCache.Get( groupRequirementType.WarningWorkflowTypeId.Value );

                // If a workflow type is not persisted, let the user know that it did not work.
                if ( !workflowType.IsPersisted )
                {
                    return Ok( new
                    {
                        Alert = $"The Workflow Type '{workflowType.Name}' is not configured to be automatically persisted, and could not be started."
                    } );
                }

                if ( workflowType != null && ( workflowType.IsActive ?? true ) )
                {
                    // If there is a workflow ID in the group member requirement, navigate to that workflow entry page, otherwise, activate one.
                    Rock.Model.Workflow workflow;
                    if ( groupMemberRequirement != null && groupMemberRequirement.WarningWorkflowId.HasValue )
                    {
                        workflow = new Rock.Model.WorkflowService( RockApp.Current.CreateRockContext() ).Get( groupMemberRequirement.WarningWorkflowId.Value );
                        var qryParams = new Dictionary<string, string>
                            {
                                { "WorkflowTypeGuid", workflowType.Guid.ToString() },
                                { "WorkflowGuid", workflow.Guid.ToString() }
                            };
                        var workflowLink = new PageReference( options.WorkflowEntryLinkedPageValue, qryParams );

                        return Ok( new
                        {
                            GoTo = workflowLink.BuildUrl()
                        } );
                    }
                    else
                    {
                        if ( groupMemberRequirement == null )
                        {
                            // Couldn't find the GroupMemberRequirement, so build a new one
                            groupMemberRequirement = new GroupMemberRequirement
                            {
                                GroupRequirementId = groupRequirement.Id,
                                GroupMemberId = groupMember.Id
                            };
                            groupMemberRequirementService.Add( groupMemberRequirement );
                        }

                        workflow = Rock.Model.Workflow.Activate( workflowType, workflowType.Name );
                        workflow.SetAttributeValue( "Person", groupMember.Person.PrimaryAlias.Guid );
                        var processed = new Rock.Model.WorkflowService( RockApp.Current.CreateRockContext() ).Process( workflow, groupMemberRequirement, out List<string> workflowErrors );

                        if ( processed )
                        {
                            // Update the group member requirement with the workflow - could potentially overwrite an existing workflow ID, but that is expected.
                            groupMemberRequirement.WarningWorkflowId = workflow.Id;
                            groupMemberRequirement.RequirementWarningDateTime = RockDateTime.Now;
                            rockContext.SaveChanges();

                            if ( workflow.HasActiveEntryForm( RockRequestContext.CurrentPerson ) )
                            {
                                var message = $"A '{workflowType.Name}' workflow has been started.<br /><br />The new workflow has an active form that is ready for input.";

                                var qryParams = new Dictionary<string, string>
                                {
                                    { "WorkflowTypeGuid", workflowType.Guid.ToString() },
                                    { "WorkflowGuid", workflow.Guid.ToString() }
                                };

                                var workflowLink = new PageReference( options.WorkflowEntryLinkedPageValue, qryParams );

                                return Ok( new
                                {
                                    Open = workflowLink.BuildUrl(),
                                    Alert = message
                                } );
                            }
                            else
                            {
                                return Ok( new
                                {
                                    Alert = $"A '{workflowType.Name}' workflow was started."
                                } );
                            }
                        }
                    }
                }

                return Ok();
            }
        }

        /// <summary>
        /// Gets the group member and existing group member requirement that the identifiers describe for the group requirement.
        /// </summary>
        /// <param name="groupMemberRequirementGuid">The unique identifier of the group member requirement, or empty when no requirement record exists yet.</param>
        /// <param name="groupMemberGuid">The unique identifier of the group member, used when no requirement record exists yet.</param>
        /// <param name="groupRequirement">The group requirement that the group member requirement must belong to.</param>
        /// <param name="rockContext">The context to load the records with.</param>
        /// <returns>
        /// The group member and their requirement record, which is <c>null</c> when one has not been created yet.
        /// Both are <c>null</c> when the identifiers do not describe a group member that the group requirement applies to.
        /// </returns>
        private static (GroupMember groupMember, GroupMemberRequirement groupMemberRequirement) GroupMemberRequirementCardGetGroupMemberAndRequirement( Guid groupMemberRequirementGuid, Guid groupMemberGuid, GroupRequirement groupRequirement, RockContext rockContext )
        {
            var groupMemberRequirement = new GroupMemberRequirementService( rockContext ).Get( groupMemberRequirementGuid );

            if ( groupMemberRequirement != null )
            {
                var isRequestedRequirement = groupMemberRequirement.GroupRequirementId == groupRequirement.Id
                    && ( groupMemberGuid.IsEmpty() || groupMemberRequirement.GroupMember.Guid == groupMemberGuid );

                if ( !isRequestedRequirement )
                {
                    return (null, null);
                }

                return (groupMemberRequirement.GroupMember, groupMemberRequirement);
            }

            var groupMember = new GroupMemberService( rockContext ).Get( groupMemberGuid );

            // The requirement must apply to the member's group, either directly or through its group type.
            if ( groupMember == null || ( groupRequirement.GroupId != groupMember.GroupId && groupRequirement.GroupTypeId != groupMember.Group.GroupTypeId ) )
            {
                return (null, null);
            }

            // Callers may not have the record's guid yet, so reuse an existing record rather than creating a duplicate.
            var groupMemberId = groupMember.Id;
            var groupRequirementId = groupRequirement.Id;
            var existingGroupMemberRequirement = new GroupMemberRequirementService( rockContext )
                .Queryable()
                .FirstOrDefault( r => r.GroupMemberId == groupMemberId && r.GroupRequirementId == groupRequirementId );

            return (groupMember, existingGroupMemberRequirement);
        }

        #endregion

        #region Group Member Requirements Container

        /// <summary>
        /// Get the data for each of the cards in the GroupMemberRequirementContainer
        /// </summary>
        /// <param name="options">The options that describe which data to load.</param>
        /// <returns>A <see cref="GroupMemberRequirementContainerGetDataResultsBag"/> containing everything the cards need to be displayed.</returns>
        [HttpPost]
        [Route( "GroupMemberRequirementContainerGetData" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( GroupMemberRequirementContainerGetDataResultsBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [Rock.SystemGuid.RestActionGuid( "B1F29337-BD8B-4F62-A68E-F67C32E8CFDE" )]
        public IActionResult GroupMemberRequirementContainerGetData( [FromBody] GroupMemberRequirementContainerGetDataOptionsBag options )
        {
            var currentPerson = RockRequestContext.CurrentPerson;

            if ( currentPerson == null )
            {
                return Unauthorized();
            }

            var results = new GroupMemberRequirementContainerGetDataResultsBag
            {
                Errors = new List<GroupMemberRequirementErrorBag>(),
                CategorizedRequirements = new List<GroupMemberRequirementCategoryBag>()
            };

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var groupRole = new GroupTypeRoleService( rockContext ).Get( options.GroupRoleGuid );
                var person = new PersonService( rockContext ).Get( options.PersonGuid );
                var group = new GroupService( rockContext ).Get( options.GroupGuid );

                if ( group == null || groupRole == null )
                {
                    return NotFound();
                }

                // Statuses are shown to the person themselves, to someone who can manage the group's members, or to viewers a block has granted access to the person.
                var isOwnRequirements = person != null && person.Id == currentPerson.Id;
                var canManageMembers = group.IsAuthorized( Authorization.EDIT, currentPerson )
                    || group.IsAuthorized( Authorization.MANAGE_MEMBERS, currentPerson );
                var isGranted = person != null
                    && SecurityGrant.FromToken( options.SecurityGrantToken )?.IsAccessGranted( person, Authorization.VIEW ) == true;

                if ( !isOwnRequirements && !canManageMembers && !isGranted )
                {
#if REVIEW_NETFRAMEWORK
                    return StatusCode( HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                }

                // Determine whether the current person is a leader of the chosen group.
                var groupMemberQuery = new GroupMemberService( rockContext ).GetByGroupGuid( options.GroupGuid );
                var currentPersonIsLeaderOfCurrentGroup = currentPerson == null ? false :
                    groupMemberQuery.Where( m => m.GroupRole.IsLeader ).Select( m => m.PersonId ).Contains( currentPerson.Id );

                IEnumerable<GroupRequirementStatus> groupRequirementStatuses = group.PersonMeetsGroupRequirements( rockContext, person?.Id ?? 0, groupRole.Id );

                // This collects the statuses by their requirement type category with empty / no category requirement types first, then it is by category name.
                var requirementCategories = groupRequirementStatuses
                .Select( s => new
                {
                    CategoryId = s.GroupRequirement.GroupRequirementType.CategoryId,
                    Name = s.GroupRequirement.GroupRequirementType.CategoryId.HasValue ? s.GroupRequirement.GroupRequirementType.Category.Name : string.Empty,
                    RequirementResults = groupRequirementStatuses.Where( gr => gr.GroupRequirement.GroupRequirementType.CategoryId == s.GroupRequirement.GroupRequirementType.CategoryId ),
                } ).OrderBy( a => a.CategoryId.HasValue ).ThenBy( a => a.Name ).DistinctBy( a => a.CategoryId );

                var requirementsWithErrors = groupRequirementStatuses.Where( a => a.MeetsGroupRequirement == MeetsGroupRequirement.Error ).ToList();

                if ( requirementsWithErrors.Any() )
                {
                    var nbRequirementErrors = new GroupMemberRequirementErrorBag
                    {
                        Text = string.Format( "An error occurred in one or more of the requirement calculations" ),
                        Details = requirementsWithErrors.Select( a => string.Format( "{0}: {1}", a.GroupRequirement.GroupRequirementType.Name, a.CalculationException.Message ) ).ToList().AsDelimited( Environment.NewLine )
                    };
                    results.Errors.Add( nbRequirementErrors );
                }

                foreach ( var requirementCategory in requirementCategories )
                {
                    var newCategory = new GroupMemberRequirementCategoryBag
                    {
                        Id = requirementCategory.CategoryId,
                        Name = requirementCategory.Name,
                        MemberRequirements = new List<GroupMemberRequirementCardConfigBag>()
                    };

                    // Set up Security or Override access.

                    // Add the Group Member Requirement Cards here.
                    foreach ( var requirementStatus in requirementCategory.RequirementResults.OrderBy( r => r.GroupRequirement.GroupRequirementType.Name ) )
                    {
                        bool leaderCanOverride = requirementStatus.GroupRequirement.AllowLeadersToOverride && currentPersonIsLeaderOfCurrentGroup;
                        var hasPermissionToOverride = requirementStatus.GroupRequirement.GroupRequirementType.IsAuthorized( Rock.Security.Authorization.OVERRIDE, currentPerson );
                        var isAuthorized = requirementStatus.GroupRequirement.GroupRequirementType.IsAuthorized( Rock.Security.Authorization.VIEW, currentPerson );
                        var groupMemberRequirement = new GroupMemberRequirementService( rockContext ).Get( requirementStatus.GroupMemberRequirementId ?? 0 );

                        // Do not render cards where the current person is not authorized, or the status is "Not Applicable" or "Error".
                        if ( isAuthorized && requirementStatus.MeetsGroupRequirement != MeetsGroupRequirement.NotApplicable && requirementStatus.MeetsGroupRequirement != MeetsGroupRequirement.Error )
                        {
                            var card = new GroupMemberRequirementCardConfigBag
                            {
                                Title = requirementStatus.GroupRequirement.GroupRequirementType.Name,
                                TypeIconCssClass = requirementStatus.GroupRequirement.GroupRequirementType.IconCssClass,
                                MeetsGroupRequirement = requirementStatus.MeetsGroupRequirement,
                                GroupRequirementGuid = requirementStatus.GroupRequirement.Guid,
                                GroupRequirementTypeGuid = requirementStatus.GroupRequirement.GroupRequirementType.Guid,
                                GroupMemberRequirementGuid = groupMemberRequirement?.Guid ?? Guid.Empty,
                                GroupMemberRequirementDueDate = requirementStatus.RequirementDueDate?.ToShortDateString(),
                                CanOverride = leaderCanOverride || hasPermissionToOverride
                            };

                            newCategory.MemberRequirements.Add( card );
                        }
                    }

                    results.CategorizedRequirements.Add( newCategory );
                }
                return Ok( results );
            }
        }

        #endregion

        #region Group Type Group Picker

        /// <summary>
        /// Gets the groups that can be displayed in the group type group picker for the specified group type.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the groups.</returns>
        [HttpPost]
        [Route( "GroupTypeGroupPickerGetGroups" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "f07ac6f8-128c-4881-a4ec-c245b8f10f9e" )]
        public IActionResult GroupTypeGroupPickerGetGroups( [FromBody] GroupTypeGroupPickerGetGroupsOptionsBag options )
        {
            if ( !IsGroupListPickerAuthorized( options?.SecurityGrantToken, out var isGrantOnly ) )
            {
                return Unauthorized();
            }

            var groups = new List<ListItemBag>();
            var groupType = GroupTypeCache.Get( options?.GroupTypeGuid ?? Guid.Empty );

            if ( groupType != null && IsGroupTypeAllowedForGroupListPicker( groupType, isGrantOnly ) )
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var currentPerson = RockRequestContext.CurrentPerson;
                    var qry = new GroupService( rockContext ).Queryable()
                        .Where( g => g.GroupTypeId == groupType.Id )
                        .OrderBy( g => g.Name );

                    if ( isGrantOnly )
                    {
                        // The security grant authorizes listing the groups of
                        // group types shown in the group list. This matches the
                        // groups offered by the picker on public forms.
                        groups = qry
                            .Select( g => new ListItemBag { Text = g.Name, Value = g.Guid.ToString() } )
                            .ToList();
                    }
                    else
                    {
                        groups = qry
                            .Include( g => g.ParentGroup )
                            .ToList()
                            .Where( g => g.IsAuthorized( Security.Authorization.VIEW, currentPerson ) )
                            .Select( g => new ListItemBag { Text = g.Name, Value = g.Guid.ToString() } )
                            .ToList();
                    }
                }
            }

            return Ok( groups );
        }

        /// <summary>
        /// Gets the groups that can be displayed in the group type group picker for the specified group type.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent the groups.</returns>
        [HttpPost]
        [Route( "GroupTypeGroupPickerGetGroupTypeOfGroup" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "984ce064-6073-4b8d-b670-338a3049e13b" )]
        public IActionResult GroupTypeGroupPickerGetGroupTypeOfGroup( [FromBody] GroupTypeGroupPickerGetGroupTypeOfGroupOptionsBag options )
        {
            if ( !IsGroupListPickerAuthorized( options?.SecurityGrantToken, out var isGrantOnly ) )
            {
                return Unauthorized();
            }

            if ( options != null && options.GroupGuid != Guid.Empty )
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var group = new GroupService( rockContext ).Get( options.GroupGuid );
                    var groupType = group != null ? GroupTypeCache.Get( group.GroupTypeId ) : null;

                    // Treat groups the caller is not allowed to see the same
                    // as groups that do not exist.
                    if ( group == null
                        || groupType == null
                        || !IsGroupTypeAllowedForGroupListPicker( groupType, isGrantOnly )
                        || ( !isGrantOnly && !group.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) ) )
                    {
                        return NotFound();
                    }

                    return Ok( new ListItemBag { Text = groupType.Name, Value = groupType.Guid.ToString() } );
                }
            }

            return NotFound();
        }

        /// <summary>
        /// Determines if the current request is allowed to use the group list
        /// pickers (Group Type Group Picker and Group and Role Picker). This
        /// requires either the EXECUTE_READ permission on the REST action or
        /// a security grant for the group list pickers.
        /// </summary>
        /// <param name="securityGrantToken">The security grant token provided in the request.</param>
        /// <param name="isGrantOnly">On return, contains <c>true</c> if access was only allowed by the security grant.</param>
        /// <returns><c>true</c> if the request is allowed; otherwise <c>false</c>.</returns>
        private bool IsGroupListPickerAuthorized( string securityGrantToken, out bool isGrantOnly )
        {
            isGrantOnly = false;

            if ( IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ ) )
            {
                return true;
            }

            var grant = SecurityGrant.FromToken( securityGrantToken );

            if ( grant?.IsAccessGranted( GroupListPickerSecurityGrantRule.AccessInstance, Security.Authorization.VIEW ) == true )
            {
                isGrantOnly = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Determines if the group type can be used by the group list pickers.
        /// When access was only allowed by a security grant then the group type
        /// must be configured to show in the group list, which matches the
        /// group types offered by the picker. The grant itself authorizes
        /// access, since group types are not viewable by most people by
        /// default. Otherwise the current person must be able to view the
        /// group type.
        /// </summary>
        /// <param name="groupType">The group type to check.</param>
        /// <param name="isGrantOnly"><c>true</c> if access was only allowed by a security grant.</param>
        /// <returns><c>true</c> if the group type can be used; otherwise <c>false</c>.</returns>
        private bool IsGroupTypeAllowedForGroupListPicker( GroupTypeCache groupType, bool isGrantOnly )
        {
            if ( isGrantOnly )
            {
                return groupType.ShowInGroupList;
            }

            return groupType.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson );
        }

        #endregion

        #region Group Type Picker

        /// <summary>
        /// Gets the group types that can be displayed in the group type picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the group types.</returns>
        [HttpPost]
        [Route( "GroupTypePickerGetGroupTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "b0e07419-0e3c-4235-b5d4-4262fd63e050" )]
        public IActionResult GroupTypePickerGetGroupTypes( [FromBody] GroupTypePickerGetGroupTypesOptionsBag options )
        {
            if ( options == null )
            {
                return BadRequest();
            }

            // The group list security grant is accepted here because the
            // Group Type Group Picker and Group and Role Picker use this
            // picker to select the group type.
            if ( !IsGroupListPickerAuthorized( options.SecurityGrantToken, out var isGrantOnly ) )
            {
                return Unauthorized();
            }

            var groupTypes = new List<GroupTypeCache>();
            var results = new List<ListItemBag>();

            if ( options.GroupTypes == null || options.GroupTypes.Count < 1 )
            {
                groupTypes = GroupTypeCache.All();
            }
            else
            {
                foreach ( var groupTypeGuid in options.GroupTypes )
                {
                    var groupType = GroupTypeCache.Get( groupTypeGuid );

                    if ( groupType != null )
                    {
                        groupTypes.Add( groupType );
                    }
                }
            }

            if ( options.ExcludeGroupTypes != null && options.ExcludeGroupTypes.Any() )
            {
                groupTypes = groupTypes.Where( gt => !options.ExcludeGroupTypes.Contains( gt.Guid ) ).ToList();
            }

            groupTypes = groupTypes
                .Where( gt => IsGroupTypeAllowedForGroupListPicker( gt, isGrantOnly ) )
                .ToList();

            if ( options.OnlyGroupListItems )
            {
                // get all group types that have the ShowInGroupList flag set
                groupTypes = groupTypes.Where( a => a.ShowInGroupList ).ToList();
            }

            if ( options.IsSortedByName )
            {
                groupTypes = groupTypes.OrderBy( gt => gt.Name ).ToList();
            }
            else
            {
                groupTypes = groupTypes.OrderBy( gt => gt.Order ).ThenBy( gt => gt.Name ).ToList();
            }

            foreach ( var gt in groupTypes )
            {
                results.Add( new ListItemBag { Text = gt.Name, Value = gt.Guid.ToString() } );
            }

            return Ok( results );
        }

        #endregion

        #region Group Picker

        /// <summary>
        /// Gets the groups that can be displayed in the group picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent the groups.</returns>
        [HttpPost]
        [Route( "GroupPickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "c4f5432a-eb1e-4235-a5cd-bde37cc324f7" )]
        public IActionResult GroupPickerGetChildren( GroupPickerGetChildrenOptionsBag options )
        {
            if ( options == null )
            {
                return BadRequest();
            }

            // Access requires either the REST action permission or a security
            // grant for the group picker.
            var isGrantOnly = false;

            if ( !IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ ) )
            {
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                if ( grant?.IsAccessGranted( GroupPickerSecurityGrantRule.AccessInstance, Security.Authorization.VIEW ) != true )
                {
                    return Unauthorized();
                }

                isGrantOnly = true;
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var groupService = new GroupService( rockContext );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                var includedGroupTypeIds = ( options.IncludedGroupTypeGuids ?? new List<Guid>() )
                    .Select( guid => GroupTypeCache.Get( guid )?.Id ?? 0 )
                    .Where( id => id != 0 )
                    .ToList();

                var excludedGroupTypeIds = ( options.ExcludedGroupTypeGuids ?? new List<Guid>() )
                    .Select( guid => GroupTypeCache.Get( guid )?.Id ?? 0 )
                    .Where( id => id != 0 )
                    .ToList();

                if ( options.ExcludeAllByDefault && !includedGroupTypeIds.Any() )
                {
                    return Ok( new List<TreeItemBag>() );
                }

                var campusId = 0;
                if ( options.CampusGuid.HasValue )
                {
                    campusId = CampusCache.Get( options.CampusGuid.Value )?.Id ?? 0;
                }

                if ( isGrantOnly )
                {
                    // When access was only allowed by a security grant, ignore any
                    // requested group types so that the results are limited to
                    // groups whose group type is shown in navigation.
                    includedGroupTypeIds = new List<int>();

                    // Callers using a security grant can only browse into groups
                    // that they would have been able to see in the tree.
                    var parentGroup = groupService.GetByGuid( options.Guid ?? Guid.Empty );
                    var rootGroup = groupService.GetByGuid( options.RootGroupGuid ?? Guid.Empty );

                    if ( !IsGroupVisibleToGroupPickerGrant( parentGroup ) || !IsGroupVisibleToGroupPickerGrant( rootGroup ) )
                    {
                        return Ok( new List<TreeItemBag>() );
                    }
                }

                // Inactive groups and counts are only available to callers with
                // the REST action permission.
                var groupNameList = GroupPickerGetChildrenInternal(
                    options.Guid,
                    options.RootGroupGuid,
                    includedGroupTypeIds,
                    excludedGroupTypeIds,
                    options.IncludeInactiveGroups && !isGrantOnly,
                    options.LimitToSchedulingEnabled,
                    options.LimitToRSVPEnabled,
                    options.LimitToSecurityRoleGroups,
                    campusId,
                    options.IncludeNoCampus,
                    options.LimitToPublic,
                    isGrantOnly ? 0 : options.CountsType,
                    isGrantOnly,
                    groupService,
                    GroupPickerGetAutoExpandGuids( options.ExpandToValues ),
                    grant,
                    0 );

                return Ok( groupNameList );
            }
        }

        /// <summary>
        /// Gets the items that should be automatically expanded based on the selected values.
        /// </summary>
        /// <param name="selectedValues">The currently selected values in the picker.</param>
        /// <returns>A list of unique identifiers for the items that should be eager loaded.</returns>
        private List<Guid> GroupPickerGetAutoExpandGuids( List<string> selectedValues )
        {
            var autoExpandGuids = new List<Guid>();

            if ( selectedValues == null )
            {
                return autoExpandGuids;
            }

            var autoExpandGroups = selectedValues
                .Select( v => GroupCache.Get( v.AsGuid() ) )
                .Where( g => g != null );

            foreach ( var selectedGroup in autoExpandGroups )
            {
                var depth = 0;

                for ( var group = selectedGroup.ParentGroup; group != null; group = group.ParentGroup )
                {
                    autoExpandGuids.Add( group.Guid );

                    if ( depth++ > 50 )
                    {
                        break;
                    }
                }
            }

            return autoExpandGuids;
        }

        /// <summary>
        /// Loads the child groups recursively.
        /// </summary>
        /// <param name="parentGroupGuid">The unique identifier of the parent group.</param>
        /// <param name="rootGroupGuid">The unique identifier of the root group if no parent group was specified.</param>
        /// <param name="includedGroupTypeIds">The list of group types IDs to limit to groups of those types.</param>
        /// <param name="excludedGroupTypeIds">The list of group type IDs to exclude when no include list is set.</param>
        /// <param name="includeInactiveGroups">Whether to include inactive groups or not.</param>
        /// <param name="limitToSchedulingEnabled">Whether to limit to only groups that have scheduling enabled.</param>
        /// <param name="limitToRSVPEnabled">Whether to limit to only groups that have RSVPs enabled.</param>
        /// <param name="limitToSecurityRoleGroups">Whether to limit to security-role groups only.</param>
        /// <param name="campusId">Optional campus filter; 0 means no campus filter.</param>
        /// <param name="includeNoCampus">When campus filtering, whether to include groups with no campus.</param>
        /// <param name="limitToPublic">Whether to limit to public groups only.</param>
        /// <param name="countsType">0 = None, 1 = Child Groups, 2 = Group Members.</param>
        /// <param name="isGrantOnly">Whether the caller is only authorized by a security grant.</param>
        /// <param name="groupService">The service to use when accessing the database.</param>
        /// <param name="autoExpandGuids">The unique identifiers of the items to automatically expand.</param>
        /// <param name="grant">Optional security grant used to elevate VIEW beyond the person's normal rights.</param>
        /// <param name="depth">The current depth for recursion safety.</param>
        /// <returns>A list of tree items.</returns>
        private List<TreeItemBag> GroupPickerGetChildrenInternal(
            Guid? parentGroupGuid,
            Guid? rootGroupGuid,
            List<int> includedGroupTypeIds,
            List<int> excludedGroupTypeIds,
            bool includeInactiveGroups,
            bool limitToSchedulingEnabled,
            bool limitToRSVPEnabled,
            bool limitToSecurityRoleGroups,
            int campusId,
            bool includeNoCampus,
            bool limitToPublic,
            int countsType,
            bool isGrantOnly,
            GroupService groupService,
            List<Guid> autoExpandGuids,
            SecurityGrant grant,
            int depth )
        {
            if ( depth > 50 )
            {
                // Null will cause a lazy load to be attempted later.
                return null;
            }

            includedGroupTypeIds = includedGroupTypeIds ?? new List<int>();
            excludedGroupTypeIds = excludedGroupTypeIds ?? new List<int>();
            autoExpandGuids = autoExpandGuids ?? new List<Guid>();

            // If specific group types are specified, show the groups regardless of ShowInNavigation.
            var limitToShowInNavigation = !includedGroupTypeIds.Any();

            var parentGroup = groupService.GetByGuid( parentGroupGuid ?? Guid.Empty );
            var rootGroup = groupService.GetByGuid( rootGroupGuid ?? Guid.Empty );

            var qry = groupService
                .GetChildren(
                    id: parentGroup?.Id ?? 0,
                    rootGroupId: rootGroup?.Id ?? 0,
                    limitToSecurityRoleGroups: limitToSecurityRoleGroups,
                    groupTypeIncludedIds: includedGroupTypeIds,
                    groupTypeExcludedIds: excludedGroupTypeIds,
                    includeInactiveGroups,
                    limitToShowInNavigation,
                    campusId: campusId,
                    includeNoCampus: includeNoCampus,
                    limitToPublic: limitToPublic
                )
                .AsNoTracking();

            var groupTreeItems = new List<TreeItemBag>();
            var groupIds = new List<int>();
            var groupIdToItem = new Dictionary<int, TreeItemBag>();

            var person = GetPerson();

            if ( parentGroup == null )
            {
                parentGroup = rootGroup;
            }

            List<int> groupIdsWithSchedulingEnabledWithAncestors = null;
            List<int> groupIdsWithRSVPEnabledWithAncestors = null;

            var childGroups = qry.ToList().OrderBy( g => g.Order ).ThenBy( g => g.Name ).ToList();
            if ( childGroups.Any() )
            {
                if ( limitToSchedulingEnabled )
                {
                    groupIdsWithSchedulingEnabledWithAncestors = groupService.GetGroupIdsWithSchedulingEnabledWithAncestors();
                }

                if ( limitToRSVPEnabled )
                {
                    groupIdsWithRSVPEnabledWithAncestors = groupService.GetGroupIdsWithRSVPEnabledWithAncestors();
                }
            }

            foreach ( var group in childGroups )
            {
                // We already have the ParentGroup record, so lets set it for each group to avoid a database round-trip during Auth.
                group.ParentGroup = parentGroup;

                var groupType = GroupTypeCache.Get( group.GroupTypeId );

                // Before checking Auth, filter based on the limitToSchedulingEnabled and limitToRSVPEnabled option.
                // Auth takes longer to check, so if we can rule the group out sooner, that will save a bunch of time

                if ( limitToSchedulingEnabled )
                {
                    var includeGroup = false;
                    if ( groupType?.IsSchedulingEnabled == true )
                    {
                        // If this group's group type has scheduling enabled, we will include this group.
                        includeGroup = true;
                    }
                    else
                    {
                        // If this group's group type does not have scheduling enabled, we will need to include it if
                        // any of its children have scheduling enabled.
                        if ( groupIdsWithSchedulingEnabledWithAncestors != null )
                        {
                            bool hasChildScheduledEnabledGroups = groupIdsWithSchedulingEnabledWithAncestors.Contains( group.Id );
                            if ( hasChildScheduledEnabledGroups )
                            {
                                includeGroup = true;
                            }
                        }
                    }

                    if ( !includeGroup )
                    {
                        continue;
                    }
                }

                if ( limitToRSVPEnabled )
                {
                    var includeGroup = false;
                    if ( groupType?.EnableRSVP == true )
                    {
                        // If this group's group type has RSVP enabled, we will include this group.
                        includeGroup = true;
                    }
                    else
                    {
                        if ( groupIdsWithRSVPEnabledWithAncestors != null )
                        {
                            bool hasChildRSVPEnabledGroups = groupIdsWithRSVPEnabledWithAncestors.Contains( group.Id );
                            if ( hasChildRSVPEnabledGroups )
                            {
                                includeGroup = true;
                            }
                        }
                    }

                    if ( !includeGroup )
                    {
                        continue;
                    }
                }

                // Honor normal person security, or temporary VIEW rights from a security grant token.
                var groupIsAuthorized = group.IsAuthorized( Rock.Security.Authorization.VIEW, person )
                    || grant?.IsAccessGranted( group, Rock.Security.Authorization.VIEW ) == true;
                if ( !groupIsAuthorized )
                {
                    continue;
                }

                var groupTreeItem = new TreeItemBag
                {
                    Value = group.Guid.ToString(),
                    Text = group.Name,
                    IsActive = group.IsActive,
                    IconCssClass = groupType?.IconCssClass
                };

                groupTreeItems.Add( groupTreeItem );
                groupIds.Add( group.Id );
                groupIdToItem[group.Id] = groupTreeItem;

                if ( autoExpandGuids.Contains( group.Guid ) )
                {
                    groupTreeItem.Children = GroupPickerGetChildrenInternal(
                        group.Guid,
                        Guid.Empty,
                        includedGroupTypeIds,
                        excludedGroupTypeIds,
                        includeInactiveGroups,
                        limitToSchedulingEnabled,
                        limitToRSVPEnabled,
                        limitToSecurityRoleGroups,
                        campusId,
                        includeNoCampus,
                        limitToPublic,
                        countsType,
                        isGrantOnly,
                        groupService,
                        autoExpandGuids,
                        grant,
                        depth + 1 );
                }
            }

            if ( !groupIds.Any() )
            {
                return groupTreeItems;
            }

            /*
                7/13/26 - MSE

                Child-group counts and HasChildren share one structural query so badges and
                expand chevrons agree with the filters used when children are loaded: GetChildren
                columns (inactive, public, security-role, campus, show-in-navigation, group types)
                plus the same scheduling/RSVP inclusion rules as the per-node loop (group type
                enabled, or the group is on the "enabled with ancestors" list). VIEW authorization
                is still not applied here — that remains a per-node check when children are loaded.
                Member counts stay active-only.

                Reason: Align count badges and expand affordance with tree filters used on load.
            */
            var groupIdSet = new HashSet<int>( groupIds );
            var structuralChildrenQry = groupService
                .Queryable()
                .AsNoTracking()
                .Where( g =>
                    g.ParentGroupId.HasValue &&
                    groupIdSet.Contains( g.ParentGroupId.Value )
                );

            if ( !includeInactiveGroups )
            {
                structuralChildrenQry = structuralChildrenQry.Where( g => g.IsActive );
            }

            if ( limitToPublic )
            {
                structuralChildrenQry = structuralChildrenQry.Where( g => g.IsPublic );
            }

            if ( limitToSecurityRoleGroups )
            {
                structuralChildrenQry = structuralChildrenQry.Where( g => g.IsSecurityRole );
            }

            if ( campusId > 0 )
            {
                if ( includeNoCampus )
                {
                    structuralChildrenQry = structuralChildrenQry.Where( g => g.CampusId == campusId || g.Campus == null );
                }
                else
                {
                    structuralChildrenQry = structuralChildrenQry.Where( g => g.CampusId == campusId );
                }
            }

            if ( includedGroupTypeIds.Any() )
            {
                structuralChildrenQry = structuralChildrenQry.Where( a => includedGroupTypeIds.Contains( a.GroupTypeId ) );
            }
            else if ( excludedGroupTypeIds.Any() )
            {
                structuralChildrenQry = structuralChildrenQry.Where( a => !excludedGroupTypeIds.Contains( a.GroupTypeId ) );
            }

            if ( limitToShowInNavigation )
            {
                structuralChildrenQry = structuralChildrenQry.Where( a => a.GroupType.ShowInNavigation == true );
            }

            // Make sure callers using a security grant only see that a
            // group has children if those children could be shown to them.
            if ( isGrantOnly )
            {
                structuralChildrenQry = structuralChildrenQry.Where( a => a.IsActive && a.GroupType.ShowInNavigation );
            }

            /*
                Scheduling / RSVP inclusion matches the per-node load loop:
                include if the group type has the feature, or the group Id is on the
                "enabled with ancestors" list. Those Id lists can be large (org-wide),
                so they are applied in memory after materializing only direct children of
                the current page nodes — never as a SQL IN with thousands of parameters.
            */
            HashSet<int> schedulingEnabledGroupTypeIdSet = null;
            HashSet<int> schedulingEnabledGroupIdSet = null;
            HashSet<int> rsvpEnabledGroupTypeIdSet = null;
            HashSet<int> rsvpEnabledGroupIdSet = null;

            if ( limitToSchedulingEnabled )
            {
                if ( groupIdsWithSchedulingEnabledWithAncestors == null )
                {
                    groupIdsWithSchedulingEnabledWithAncestors = groupService.GetGroupIdsWithSchedulingEnabledWithAncestors();
                }

                schedulingEnabledGroupTypeIdSet = new HashSet<int>(
                    GroupTypeCache.All().Where( gt => gt.IsSchedulingEnabled ).Select( gt => gt.Id ) );
                schedulingEnabledGroupIdSet = new HashSet<int>( groupIdsWithSchedulingEnabledWithAncestors );
            }

            if ( limitToRSVPEnabled )
            {
                if ( groupIdsWithRSVPEnabledWithAncestors == null )
                {
                    groupIdsWithRSVPEnabledWithAncestors = groupService.GetGroupIdsWithRSVPEnabledWithAncestors();
                }

                rsvpEnabledGroupTypeIdSet = new HashSet<int>(
                    GroupTypeCache.All().Where( gt => gt.EnableRSVP ).Select( gt => gt.Id ) );
                rsvpEnabledGroupIdSet = new HashSet<int>( groupIdsWithRSVPEnabledWithAncestors );
            }

            var applySchedulingOrRsvpFilter = limitToSchedulingEnabled || limitToRSVPEnabled;

            List<Guid> groupIdentifiersWithChildren;

            if ( applySchedulingOrRsvpFilter )
            {
                // One materialization of direct children for this page, then scheduling/RSVP
                // filters in memory (same rules as the load loop).
                var structuralChildRows = structuralChildrenQry
                    .Select( g => new
                    {
                        g.Id,
                        ParentGroupId = g.ParentGroupId.Value,
                        g.GroupTypeId,
                        ParentGuid = g.ParentGroup.Guid
                    } )
                    .ToList()
                    .Where( g =>
                        ( !limitToSchedulingEnabled
                            || schedulingEnabledGroupTypeIdSet.Contains( g.GroupTypeId )
                            || schedulingEnabledGroupIdSet.Contains( g.Id ) )
                        && ( !limitToRSVPEnabled
                            || rsvpEnabledGroupTypeIdSet.Contains( g.GroupTypeId )
                            || rsvpEnabledGroupIdSet.Contains( g.Id ) ) )
                    .ToList();

                if ( countsType == 1 )
                {
                    var childCountLookup = structuralChildRows
                        .GroupBy( g => g.ParentGroupId )
                        .ToDictionary( g => g.Key, g => g.Count() );

                    foreach ( var pair in groupIdToItem )
                    {
                        pair.Value.ChildCount = childCountLookup.TryGetValue( pair.Key, out var count ) ? count : 0;
                    }
                }

                groupIdentifiersWithChildren = structuralChildRows
                    .Select( g => g.ParentGuid )
                    .Distinct()
                    .ToList();
            }
            else
            {
                // Default path (including Group Tree View and normal Group Picker): SQL only.
                if ( countsType == 1 )
                {
                    var childCountLookup = structuralChildrenQry
                        .GroupBy( g => g.ParentGroupId.Value )
                        .Select( g => new { ParentGroupId = g.Key, Count = g.Count() } )
                        .ToDictionary( x => x.ParentGroupId, x => x.Count );

                    foreach ( var pair in groupIdToItem )
                    {
                        pair.Value.ChildCount = childCountLookup.TryGetValue( pair.Key, out var count ) ? count : 0;
                    }
                }

                groupIdentifiersWithChildren = structuralChildrenQry
                    .Select( g => g.ParentGroup.Guid )
                    .Distinct()
                    .ToList();
            }

            if ( countsType == 2 )
            {
                var memberCountLookup = new GroupMemberService( ( RockContext ) groupService.Context )
                    .Queryable()
                    .Where( m =>
                        groupIds.Contains( m.GroupId ) &&
                        m.GroupMemberStatus == GroupMemberStatus.Active )
                    .GroupBy( m => m.GroupId )
                    .Select( g => new { GroupId = g.Key, Count = g.Count() } )
                    .ToDictionary( x => x.GroupId, x => x.Count );

                foreach ( var pair in groupIdToItem )
                {
                    pair.Value.ChildCount = memberCountLookup.TryGetValue( pair.Key, out var count ) ? count : 0;
                }
            }

            foreach ( var item in groupTreeItems )
            {
                item.HasChildren = groupIdentifiersWithChildren.Contains( item.Value.AsGuid() );
            }

            return groupTreeItems;
        }

        /// <summary>
        /// Determines if the group could be displayed by the group picker to
        /// a caller that is only authorized by a security grant. A
        /// <c>null</c> group is considered visible since it means the top
        /// level of the tree.
        /// </summary>
        /// <param name="group">The group to check.</param>
        /// <returns><c>true</c> if the group is visible; otherwise <c>false</c>.</returns>
        private bool IsGroupVisibleToGroupPickerGrant( Rock.Model.Group group )
        {
            if ( group == null )
            {
                return true;
            }

            var groupType = GroupTypeCache.Get( group.GroupTypeId );

            return group.IsActive
                && groupType != null
                && groupType.ShowInNavigation
                && group.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson );
        }

        #endregion

        #region Group Role Picker

        /// <summary>
        /// Gets the group types that can be displayed in the group role picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the group types.</returns>
        [HttpPost]
        [Route( "GroupRolePickerGetGroupTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "56891c9b-f714-4083-8252-4c73b358aa02" )]
        public IActionResult GroupRolePickerGetGroupTypes( [FromBody] GroupRolePickerGetGroupTypesOptionsBag options )
        {
            if ( !IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ ) )
            {
                var grant = SecurityGrant.FromToken( options?.SecurityGrantToken );

                if ( grant?.IsAccessGranted( GroupRolePickerSecurityGrantRule.GroupTypeListInstance, Security.Authorization.VIEW ) != true )
                {
                    return Unauthorized();
                }
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var groupTypeService = new Rock.Model.GroupTypeService( rockContext );

                // get all group types that have at least one role
                var groupTypes = groupTypeService.Queryable()
                    .Where( a => a.Roles.Any() )
                    .OrderBy( a => a.Order )
                    .ThenBy( a => a.Name )
                    .Select( g => new ListItemBag { Text = g.Name, Value = g.Guid.ToString() } )
                    .ToList();

                return Ok( groupTypes );
            }
        }

        /// <summary>
        /// Gets the group roles that can be displayed in the group role picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the group roles.</returns>
        [HttpPost]
        [Route( "GroupRolePickerGetGroupRoles" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "968033ab-2596-4b0c-b06e-2c9cf59949c5" )]
        public IActionResult GroupRolePickerGetGroupRoles( [FromBody] GroupRolePickerGetGroupRolesOptionsBag options )
        {
            if ( options == null )
            {
                return BadRequest();
            }

            var groupType = GroupTypeCache.Get( options.GroupTypeGuid );

            if ( !IsGroupRolePickerAuthorized( groupType, options.SecurityGrantToken ) )
            {
                return Unauthorized();
            }

            return Ok( GroupRolePickerGetGroupRolesForGroupType( options.GroupTypeGuid, options.ExcludeGroupRoles ) );
        }

        /// <summary>
        /// Gets the group roles and group type information based on a selected group role.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>All the data for the selected role, selected type, and all of the group roles</returns>
        [HttpPost]
        [Route( "GroupRolePickerGetAllForGroupRole" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( GroupRolePickerGetAllForGroupRoleResultsBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "e55374dd-7715-4392-a162-c40f09d25fc9" )]
        public IActionResult GroupRolePickerGetAllForGroupRole( [FromBody] GroupRolePickerGetAllForGroupRoleOptionsBag options )
        {
            if ( options == null )
            {
                return BadRequest();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                List<Guid> excludeGroupRoles = options.ExcludeGroupRoles;

                var groupRoleService = new Rock.Model.GroupTypeRoleService( rockContext );
                var groupRole = groupRoleService.Queryable()
                    .Where( r => r.Guid == options.GroupRoleGuid )
                    .FirstOrDefault();

                if ( groupRole == null )
                {
                    // Don't reveal which roles exist to callers without the
                    // REST action permission.
                    return IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ ) ? ( IActionResult ) NotFound() : Unauthorized();
                }

                if ( !IsGroupRolePickerAuthorized( GroupTypeCache.Get( groupRole.GroupTypeId ?? 0 ), options.SecurityGrantToken ) )
                {
                    return Unauthorized();
                }

                var groupType = groupRole.GroupType;

                if ( groupType == null )
                {
                    return NotFound();
                }

                var groupRoles = GroupRolePickerGetGroupRolesForGroupType( groupType.Guid, excludeGroupRoles, rockContext );

                return Ok( new GroupRolePickerGetAllForGroupRoleResultsBag
                {
                    SelectedGroupRole = new ListItemBag { Text = groupRole.Name, Value = groupRole.Guid.ToString() },
                    SelectedGroupType = new ListItemBag { Text = groupType.Name, Value = groupType.Guid.ToString() },
                    GroupRoles = groupRoles
                } );
            }
        }

        /// <summary>
        /// Gets the group roles that can be displayed in the group role picker.
        /// </summary>
        /// <param name="groupTypeGuid">Load group roles of this type</param>
        /// <param name="excludeGroupRoles">Do not include these roles in the result</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the group roles.</returns>
        private List<ListItemBag> GroupRolePickerGetGroupRolesForGroupType( Guid groupTypeGuid, List<Guid> excludeGroupRoles )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return GroupRolePickerGetGroupRolesForGroupType( groupTypeGuid, excludeGroupRoles, rockContext );
            }
        }

        /// <summary>
        /// Gets the group roles that can be displayed in the group role picker.
        /// </summary>
        /// <param name="groupTypeGuid">Load group roles of this type</param>
        /// <param name="excludeGroupRoles">Do not include these roles in the result</param>
        /// <param name="rockContext">DB context</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the group roles.</returns>
        private List<ListItemBag> GroupRolePickerGetGroupRolesForGroupType( Guid groupTypeGuid, List<Guid> excludeGroupRoles, RockContext rockContext )
        {
            var groupRoleService = new Rock.Model.GroupTypeRoleService( rockContext );

            var groupRoles = groupRoleService.Queryable()
                .Where( r =>
                    r.GroupType.Guid == groupTypeGuid &&
                    !excludeGroupRoles.Contains( r.Guid ) )
                .OrderBy( r => r.Name )
                .Select( r => new ListItemBag { Text = r.Name, Value = r.Guid.ToString() } )
                .ToList();

            return groupRoles;
        }

        /// <summary>
        /// Determines if the current request is allowed to load the roles of
        /// the group type in the group role picker. This requires either the
        /// EXECUTE_READ permission on the REST action or a security grant for
        /// the group role picker that covers the group type.
        /// </summary>
        /// <param name="groupType">The group type whose roles will be loaded.</param>
        /// <param name="securityGrantToken">The security grant token provided in the request.</param>
        /// <returns><c>true</c> if the request is allowed; otherwise <c>false</c>.</returns>
        private bool IsGroupRolePickerAuthorized( GroupTypeCache groupType, string securityGrantToken )
        {
            if ( IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_READ ) )
            {
                return true;
            }

            if ( groupType == null )
            {
                return false;
            }

            var grant = SecurityGrant.FromToken( securityGrantToken );

            return grant?.IsAccessGranted( new GroupRolePickerSecurityGrantRule.Access( groupType.Id ), Security.Authorization.VIEW ) == true;
        }

        #endregion

        #region Icon Picker

        /// <summary>
        /// Gets the icon libraries (defined values) that match the options sent in the request body.
        /// </summary>
        /// <param name="options">The options that describe which icon libraries to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent a tree of icon libraries.</returns>
        [HttpPost]
        [Route( "IconPickerGetIconLibraries" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "2ED04DE5-EBE2-48E1-AED0-ACE8EEB9C84D" )]
        public IActionResult IconPickerGetIconLibraries( IconPickerGetIconLibrariesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var definedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.ICON_LIBRARIES );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                if ( definedType == null || ( !definedType.IsAuthorized( Rock.Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) && grant?.IsAccessGranted( definedType, Security.Authorization.VIEW ) != true ) )
                {
                    return NotFound();
                }

                var definedValues = definedType.DefinedValues
                    .Where( v =>
                        (
                            v.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson )
                            || grant?.IsAccessGranted( v, Security.Authorization.VIEW ) == true
                        )
                        && v.IsActive )
                    .OrderBy( v => v.Order )
                    .ThenBy( v => v.Value )
                    .Select( v => new ListItemBag
                    {
                        Value = v.Description,
                        Text = v.Value
                    } )
                    .ToList();

                return Ok( definedValues );
            }
        }

        #endregion

        #region Interaction Channel Interaction Component Picker

        /// <summary>
        /// Gets the interaction channel that the given interaction component is a part of.
        /// </summary>
        /// <returns>A <see cref="ListItemBag"/> object that represents the interaction channel.</returns>
        [HttpPost]
        [Route( "InteractionChannelInteractionComponentPickerGetChannelFromComponent" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "ebef7cb7-f20d-40d9-9f70-1f30aff1cd8f" )]
        public IActionResult InteractionChannelInteractionComponentPickerGetChannelFromComponent( [FromBody] InteractionChannelInteractionComponentPickerGetChannelFromComponentOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var interactionComponentService = new InteractionComponentService( rockContext );
                var component = interactionComponentService.Get( options.InteractionComponentGuid );

                if ( component == null )
                {
                    return NotFound();
                }

                var channel = component.InteractionChannel;

                return Ok( new ListItemBag { Text = $"{channel.Name} ({channel.ChannelTypeMediumValue.Value ?? string.Empty})", Value = channel.Guid.ToString() } );
            }
        }

        #endregion

        #region Interaction Channel Picker

        /// <summary>
        /// Gets the interaction channels that can be displayed in the interaction channel picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the interaction channels.</returns>
        [HttpPost]
        [Route( "InteractionChannelPickerGetInteractionChannels" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "2F855DC7-7C20-4C09-9CB1-FFC1E022385B" )]
        public IActionResult InteractionChannelPickerGetInteractionChannels()
        {
            var items = new List<ListItemBag>();
            var rockContext = RockApp.Current.CreateRockContext();
            var interactionChannelService = new InteractionChannelService( rockContext );
            var channels = interactionChannelService.Queryable().AsNoTracking()
                .Include( "ChannelTypeMediumValue" )
                .Where( ic => ic.IsActive )
                .OrderBy( ic => ic.Name )
                .Select( ic => new
                {
                    ic.Name,
                    ic.Guid,
                    Medium = ic.ChannelTypeMediumValue.Value
                } )
                .ToList();

            foreach ( var channel in channels )
            {
                ListItemBag li;

                if ( channel.Medium.IsNullOrWhiteSpace() )
                {
                    li = new ListItemBag { Text = channel.Name, Value = channel.Guid.ToString() };
                }
                else
                {
                    li = new ListItemBag { Text = $"{channel.Name} ({channel.Medium ?? string.Empty})", Value = channel.Guid.ToString() };
                }

                items.Add( li );
            }

            return Ok( items );
        }

        #endregion

        #region Interaction Component Picker

        /// <summary>
        /// Gets the interection components that can be displayed in the interection component picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the interection components.</returns>
        [HttpPost]
        [Route( "InteractionComponentPickerGetInteractionComponents" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "BD61A390-39F9-4FDE-B9AD-02E53B5F2073" )]
        public IActionResult InteractionComponentPickerGetInteractionComponents( [FromBody] InteractionComponentPickerGetInteractionComponentsOptionsBag options )
        {
            if ( !options.InteractionChannelGuid.HasValue )
            {
                return NotFound();
            }

            int interactionChannelId = InteractionChannelCache.GetId( options.InteractionChannelGuid.Value ) ?? 0;
            var rockContext = RockApp.Current.CreateRockContext();
            var interactionComponentService = new InteractionComponentService( rockContext );

            var components = interactionComponentService.Queryable().AsNoTracking()
                .Where( ic => ic.InteractionChannelId == interactionChannelId )
                .OrderBy( ic => ic.Name )
                .Select( ic => new ListItemBag
                {
                    Text = ic.Name,
                    Value = ic.Guid.ToString()
                } )
                .ToList();

            return Ok( components );
        }

        #endregion

        #region Lava Command Picker

        /// <summary>
        /// Gets the lava commands that can be displayed in the lava command picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the lava commands.</returns>
        [HttpPost]
        [Route( "LavaCommandPickerGetLavaCommands" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "9FD03EE7-49E8-4C64-AC25-648422579F28" )]
        public IActionResult LavaCommandPickerGetLavaCommands()
        {
            var items = new List<ListItemBag>();

            items.Add( new ListItemBag { Text = "All", Value = "All" } );

            foreach ( var command in Rock.Lava.LavaHelper.GetLavaCommands() )
            {
                items.Add( new ListItemBag { Text = command.SplitCase(), Value = command } );
            }

            return Ok( items );
        }

        #endregion

        #region Learning Class Activity Picker

        /// <summary>
        /// Gets the lava commands that can be displayed in the lava command picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the lava commands.</returns>
        [HttpPost]
        [Route( "LearningClassActivityPickerGetLearningClassActivities" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "C37F74D9-BB42-4544-AC3B-F48543F497E1" )]
        public IActionResult LearningClassActivityPickerGetLearningClassActivities( [FromBody] LearningClassActivityPickerGetLearningClassActivitiesOptionsBag options )
        {
            if ( !options.LearningClassGuid.HasValue )
            {
                return NotFound();
            }

            var selectedClassGuid = options.LearningClassGuid.Value;
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
            var items = new List<ListItemBag>();

            var learningClasses = new LearningClassActivityService( RockApp.Current.CreateRockContext() )
                .Queryable()
                .Where( lca => lca.LearningClass.Guid == selectedClassGuid )
                .OrderBy( lca => lca.Order )
                .ToList();

            foreach ( var lca in learningClasses )
            {
                if ( lca.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || ( grant?.IsAccessGranted( lca, Security.Authorization.VIEW ) == true ) )
                {
                    items.Add( new ListItemBag { Text = lca.Name, Value = lca.Guid.ToString() } );
                }
            }

            return Ok( items );
        }

        #endregion

        #region Learning Class Picker

        /// <summary>
        /// Gets the lava commands that can be displayed in the lava command picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the lava commands.</returns>
        [HttpPost]
        [Route( "LearningClassPickerGetLearningClasses" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "C5739387-B814-4ED5-9182-CD204529E8BB" )]
        public IActionResult LearningClassPickerGetLearningClasses( [FromBody] LearningClassPickerGetLearningClassesOptionsBag options )
        {
            if ( !options.LearningCourseGuid.HasValue )
            {
                return NotFound();
            }

            var selectedCourseGuid = options.LearningCourseGuid.Value;
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
            var items = new List<ListItemBag>();

            var learningClasses = new LearningClassService( RockApp.Current.CreateRockContext() )
                .Queryable()
                .Where( lc => lc.LearningCourse.Guid == selectedCourseGuid )
                .OrderBy( lc => lc.Order )
                .ToList();

            foreach ( var lc in learningClasses )
            {
                if ( lc.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || ( grant?.IsAccessGranted( lc, Security.Authorization.VIEW ) == true ) )
                {
                    items.Add( new ListItemBag { Text = lc.Name, Value = lc.Guid.ToString() } );
                }
            }

            return Ok( items );
        }

        #endregion

        #region Location Item Picker

        /// <summary>
        /// Gets the child locations, excluding inactive items.
        /// </summary>
        /// <param name="options">The options that describe which child locations to retrieve.</param>
        /// <returns>A collection of <see cref="TreeItemBag"/> objects that represent the child locations.</returns>
        [HttpPost]
        [Route( "LocationItemPickerGetActiveChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "E57312EC-92A7-464C-AA7E-5320DDFAEF3D" )]
        public IActionResult LocationItemPickerGetActiveChildren( [FromBody] LocationItemPickerGetActiveChildrenOptionsBag options )
        {
            var isReadAllowed = IsCurrentPersonAuthorized( Authorization.EXECUTE_READ );
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            // If they were granted access to the API endpoint or if they were
            // granted access via the security grant, then allow them to get a
            // list of named locations.
            if ( !isReadAllowed && grant?.IsAccessGranted( LocationItemPickerSecurityGrantRule.AccessInstance, Authorization.VIEW ) != true )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var locationService = new LocationService( rockContext );

                var locationNameList = LocationItemPickerGetChildrenInternal(
                    options.Guid,
                    options.RootLocationGuid,
                    grant,
                    locationService,
                    LocationItemPickerGetAutoExpandGuids( options.ExpandToValues ),
                    0,
                    options.IncludeInactive );

                return Ok( locationNameList );
            }
        }

        /// <summary>
        /// Gets the items that should be automatically expanded based on the
        /// selected values.
        /// </summary>
        /// <param name="selectedValues">The currently selected values in the picker.</param>
        /// <returns>A list of unique identifiers for the items that should be eager loaded.</returns>
        private List<Guid> LocationItemPickerGetAutoExpandGuids( List<string> selectedValues )
        {
            var autoExpandGuids = new List<Guid>();

            if ( selectedValues == null )
            {
                return autoExpandGuids;
            }

            var autoExpandLocations = selectedValues
                .Select( v => NamedLocationCache.Get( v.AsGuid() ) )
                .Where( l => l != null );

            foreach ( var selectedLocation in autoExpandLocations )
            {
                int depth = 0;

                for ( var location = selectedLocation.ParentLocation; location != null; location = location.ParentLocation )
                {
                    autoExpandGuids.Add( location.Guid );

                    if ( depth++ > 50 )
                    {
                        break;
                    }
                }
            }

            return autoExpandGuids;
        }

        /// <summary>
        /// Loads the child locations recursively.
        /// </summary>
        /// <param name="parentLocationGuid">The unique identifier of the parent location.</param>
        /// <param name="rootLocationGuid">The unique identifier of the root location if no parent location was specified.</param>
        /// <param name="grant">The security grant to use for additional authorization checks.</param>
        /// <param name="locationService">The service to use when accessing the database.</param>
        /// <param name="autoExpandGuids">The unique identifiers of the items to automatically expand.</param>
        /// <param name="depth">The current depth for recursion safety.</param>
        /// <param name="includeInactive">Whether to include inactive locations.</param>
        /// <returns>A list of tree items.</returns>
        private List<TreeItemBag> LocationItemPickerGetChildrenInternal( Guid parentLocationGuid, Guid rootLocationGuid, SecurityGrant grant, LocationService locationService, List<Guid> autoExpandGuids, int depth, bool includeInactive )
        {
            if ( depth > 50 )
            {
                // Null will cause a lazy load to be attempted later.
                return null;
            }

            IQueryable<Location> qry;

            if ( parentLocationGuid == Guid.Empty )
            {
                if ( rootLocationGuid != Guid.Empty )
                {
                    // Ignore ParentLocationId when a root location is supplied,
                    // since the root location may itself have a parent (#4705).
                    qry = locationService.Queryable().AsNoTracking().Where( a => a.Guid == rootLocationGuid );
                }
                else
                {
                    // Look for top-level named locations when no root location is supplied.
                    qry = locationService.Queryable().AsNoTracking().Where( a => a.ParentLocationId == null );
                }
            }
            else
            {
                qry = locationService.Queryable().AsNoTracking().Where( a => a.ParentLocation.Guid == parentLocationGuid );
            }

            // limit to only active locations.
            if ( !includeInactive )
            {
                qry = qry.Where( a => a.IsActive );
            }

            // limit to only Named Locations (don't show home addresses, etc)
            qry = qry.Where( a => a.Name != null && a.Name != string.Empty );

            List<Location> locationList = new List<Location>();
            List<TreeItemBag> locationNameList = new List<TreeItemBag>();

            var person = GetPerson();

            foreach ( var location in qry.OrderBy( l => l.Name ) )
            {
                if ( location.IsAuthorized( Security.Authorization.VIEW, person ) || grant?.IsAccessGranted( location, Security.Authorization.VIEW ) == true )
                {
                    locationList.Add( location );
                    var treeViewItem = new TreeItemBag();
                    treeViewItem.Value = location.Guid.ToString();
                    treeViewItem.Text = location.Name;
                    treeViewItem.IsActive = location.IsActive;
                    locationNameList.Add( treeViewItem );

                    if ( autoExpandGuids.Contains( location.Guid ) )
                    {
                        treeViewItem.Children = LocationItemPickerGetChildrenInternal( location.Guid, Guid.Empty, grant, locationService, autoExpandGuids, depth + 1, includeInactive );
                    }
                }
            }

            // try to quickly figure out which items have Children
            List<int> resultIds = locationList.Select( a => a.Id ).ToList();

            var qryHasChildren = locationService.Queryable().AsNoTracking()
                .Where( l =>
                    l.ParentLocationId.HasValue &&
                    resultIds.Contains( l.ParentLocationId.Value ) &&
                    ( includeInactive || l.IsActive )
                )
                .Select( l => l.ParentLocation.Guid )
                .Distinct()
                .ToList();

            var qryHasChildrenList = qryHasChildren.ToList();

            foreach ( var item in locationNameList )
            {
                var locationGuid = item.Value.AsGuid();
                item.IsFolder = qryHasChildrenList.Any( a => a == locationGuid );
                item.HasChildren = item.IsFolder;
            }

            return locationNameList;
        }

        #endregion

        #region Location List

        /// <summary>
        /// Gets the child locations, excluding inactive items.
        /// </summary>
        /// <param name="options">The options that describe which child locations to retrieve.</param>
        /// <returns>A collection of <see cref="ListItemBag"/> objects that represent the child locations.</returns>
        [HttpPost]
        [Route( "LocationListGetLocations" )]
        [Authenticate]
        [Secured( Security.Authorization.EXECUTE_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "DA17BFF5-B9B8-4CD1-AAB4-2F703EDBEF46" )]
        public IActionResult LocationListGetLocations( [FromBody] LocationListGetLocationsOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                List<ListItemBag> locations = null;
                var locationService = new LocationService( rockContext );
                int parentLocationId = 0;
                int locationTypeValueId = 0;

                if ( options.ParentLocationGuid != null )
                {
                    var parentLocation = locationService.Get( options.ParentLocationGuid );
                    parentLocationId = parentLocation == null ? 0 : parentLocation.Id;
                }

                if ( options.LocationTypeValueGuid != null )
                {
                    var locationTypeDefinedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.LOCATION_TYPE.AsGuid() );
                    var locationTypeValue = DefinedValueCache.Get( options.LocationTypeValueGuid );

                    // Verify the given GUID is a LocationType GUID
                    if ( locationTypeValue != null && locationTypeDefinedType.Equals( locationTypeValue.DefinedType ) )
                    {
                        locationTypeValueId = locationTypeValue.Id;
                    }
                }

                var locationQuery = locationService
                    .Queryable()
                    .AsNoTracking()
                    .Where( l => l.IsActive )
                    .Where( l => locationTypeValueId == 0 || l.LocationTypeValueId == locationTypeValueId )
                    .Where( l => parentLocationId == 0 || l.ParentLocationId == parentLocationId )
                    .Select( l => new { l.Name, l.City, l.State, l.Guid } )
                    .ToList()
                    .OrderBy( l => l.Name );

                if ( options.ShowCityState )
                {
                    locations = locationQuery
                        .Select( l => new ListItemBag { Text = $"{l.Name} ({l.City}, {l.State})", Value = l.Guid.ToString() } )
                        .ToList();
                }
                else
                {
                    locations = locationQuery
                        .Where( l => l.Name.IsNotNullOrWhiteSpace() )
                        .Select( l => new ListItemBag { Text = $"{l.Name}", Value = l.Guid.ToString() } )
                        .ToList();
                }

                return Ok( locations );
            }
        }

        /// <summary>
        /// Get the attributes for Locations
        /// </summary>
        /// <returns>A list of attributes in a form the Attribute Values Container can use</returns>
        [HttpPost]
        [Route( "LocationListGetAttributes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<PublicAttributeBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "e2b28b2f-a46d-40cd-a48d-7e5351383de5" )]
        public IActionResult LocationListGetAttributes()
        {
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            return Ok( GetAttributes( new Location { Id = 0 } ) );
        }

        /// <summary>
        /// Save a new Location
        /// </summary>
        /// <param name="options">The data for the new Location</param>
        /// <returns>A <see cref="ListItemBag"/> representing the new Location.</returns>
        [HttpPost]
        [Route( "LocationListSaveNewLocation" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [Rock.SystemGuid.RestActionGuid( "f8342fdb-3e19-4f17-804c-c14fdee87a2b" )]
        public IActionResult LocationListSaveNewLocation( LocationListSaveNewLocationOptionsBag options )
        {
            var currentPerson = RockRequestContext.CurrentPerson;

            if ( currentPerson == null )
            {
                return Unauthorized();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var locationService = new LocationService( rockContext );

                var location = new Location
                {
                    Name = options.Name,
                    IsActive = true,
                };

                if ( options.Address != null )
                {
                    location.Street1 = options.Address.Street1;
                    location.Street2 = options.Address.Street2;
                    location.City = options.Address.City;
                    location.County = options.Address.Locality;
                    location.State = options.Address.State;
                    location.Country = options.Address.Country;
                    location.PostalCode = options.Address.PostalCode;
                }

                Location parentLocation = null;

                if ( !options.ParentLocationGuid.IsEmpty() )
                {
                    parentLocation = locationService.Get( options.ParentLocationGuid );

                    if ( parentLocation == null )
                    {
                        return BadRequest( "Parent location not found." );
                    }

                    location.ParentLocation = parentLocation;
                    location.ParentLocationId = parentLocation.Id;
                }

                if ( options.LocationTypeValueGuid != null )
                {
                    var locationTypeDefinedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.LOCATION_TYPE.AsGuid() );
                    var locationTypeValue = DefinedValueCache.Get( options.LocationTypeValueGuid );

                    // Verify the given GUID is a LocationType GUID
                    if ( locationTypeValue != null && locationTypeDefinedType.Equals( locationTypeValue.DefinedType ) )
                    {
                        location.LocationTypeValueId = locationTypeValue.Id;
                    }
                }

                // An unnamed location does not inherit security from its parent, so the parent is checked on its own as well.
                var canEditLocation = location.IsAuthorized( Authorization.EDIT, currentPerson );
                var canEditParent = parentLocation == null
                    || parentLocation.IsAuthorized( Authorization.EDIT, currentPerson );

                if ( !canEditLocation || !canEditParent )
                {
#if REVIEW_NETFRAMEWORK
                    return StatusCode( HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) HttpStatusCode.Forbidden );
#endif
                }

                location.LoadAttributes( rockContext );

                // Only set values for attributes the person may edit (see
                // LocationListGetAttributes).
                location.SetPublicAttributeValues( options.AttributeValues ?? new Dictionary<string, string>(), currentPerson, enforceSecurity: false, attributeFilter: IsAttributeEditAllowed );

                if ( !location.IsValid )
                {
                    return BadRequest( string.Join( ", ", location.ValidationResults.Select( r => r.ErrorMessage ) ) );
                }

                rockContext.WrapTransaction( () =>
                {
                    locationService.Add( location );
                    rockContext.SaveChanges();

                    location.SaveAttributeValues( rockContext );
                } );

                // Return a representation of the location so it can be used right away on the client
                return Ok( new ListItemBag
                {
                    Text = options.ShowCityState ? $"{location.Name} ({location.City}, {location.State})" : location.Name,
                    Value = location.Guid.ToString()
                } );
            }
        }

        #endregion

        #region Media Element Picker

        /// <summary>
        /// Gets the media accounts that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <returns>A collection of <see cref="ListItemBag" /> objects that represent media accounts.</returns>
        [HttpPost]
        [Route( "MediaElementPickerGetMediaAccounts" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "849e3ac3-f1e1-4efa-b0c8-1a79c4a666c7" )]
        public IActionResult MediaElementPickerGetMediaAccounts()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return Ok( GetMediaAccounts( rockContext ) );
            }
        }

        /// <summary>
        /// Gets the media folders that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which media folders to load.</param>
        /// <returns>A collection of <see cref="ListItemBag"/> objects that represent media folders.</returns>
        [HttpPost]
        [Route( "MediaElementPickerGetMediaFolders" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "a68493aa-8f41-404f-90dd-fbb2df0309a0" )]
        public IActionResult MediaElementPickerGetMediaFolders( [FromBody] MediaElementPickerGetMediaFoldersOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var mediaAccount = GetMediaAccountByGuid( options.MediaAccountGuid, rockContext );

                if ( mediaAccount == null )
                {
                    return NotFound();
                }

                return Ok( GetMediaFoldersForAccount( mediaAccount, rockContext ) );
            }
        }

        /// <summary>
        /// Gets the media elements that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which media elements to load.</param>
        /// <returns>A collection of <see cref="ListItemBag"/> objects that represent media elements.</returns>
        [HttpPost]
        [Route( "MediaElementPickerGetMediaElements" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "9b922b7e-95b4-4ecf-a6ec-f61b45f5e210" )]
        public IActionResult MediaElementPickerGetMediaElements( [FromBody] MediaElementPickerGetMediaElementsOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var mediaFolder = GetMediaFolderByGuid( options.MediaFolderGuid, rockContext );

                if ( mediaFolder == null )
                {
                    return NotFound();
                }

                return Ok( GetMediaElementsForFolder( mediaFolder, rockContext ) );
            }
        }

        /// <summary>
        /// Get all of the list items and the account/folder/element, depending on what the deepest given item is.
        /// </summary>
        /// <param name="options">The options that describe which media element picker data to load.</param>
        /// <returns>All of the picker lists, and individual picker selections that could be derived from the given options.</returns>
        [HttpPost]
        [Route( "MediaElementPickerGetMediaTree" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( MediaElementPickerGetMediaTreeResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "2cc15018-201e-4f22-b116-06846c70ad0b" )]
        public IActionResult MediaElementPickerGetMediaTree( [FromBody] MediaElementPickerGetMediaTreeOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var accounts = new List<ListItemBag>();
                var folders = new List<ListItemBag>();
                var elements = new List<ListItemBag>();

                MediaAccount mediaAccount = null;
                MediaFolder mediaFolder = null;
                MediaElement mediaElement = null;

                ListItemBag mediaAccountItem = null;
                ListItemBag mediaFolderItem = null;
                ListItemBag mediaElementItem = null;

                // Always fetch the list of media accounts
                accounts = GetMediaAccounts( rockContext );

                if ( options.MediaElementGuid.HasValue )
                {
                    mediaElement = GetMediaElementByGuid( ( Guid ) options.MediaElementGuid, rockContext );
                    if ( mediaElement != null )
                    {
                        mediaFolder = mediaElement.MediaFolder;
                        mediaAccount = mediaFolder.MediaAccount;

                        mediaAccountItem = new ListItemBag { Text = mediaAccount.Name, Value = mediaAccount.Guid.ToString() };
                        mediaFolderItem = new ListItemBag { Text = mediaFolder.Name, Value = mediaFolder.Guid.ToString() };
                        mediaElementItem = new ListItemBag { Text = mediaElement.Name, Value = mediaElement.Guid.ToString() };

                        folders = GetMediaFoldersForAccount( mediaAccount, rockContext );
                        elements = GetMediaElementsForFolder( mediaFolder, rockContext );
                    }
                }
                // Otherwise, if a media folder is specified, get everything based on that, not getting a media element
                else if ( options.MediaFolderGuid.HasValue )
                {
                    mediaFolder = GetMediaFolderByGuid( ( Guid ) options.MediaFolderGuid, rockContext );
                    if ( mediaFolder != null )
                    {
                        mediaAccount = mediaFolder.MediaAccount;

                        mediaAccountItem = new ListItemBag { Text = mediaAccount.Name, Value = mediaAccount.Guid.ToString() };
                        mediaFolderItem = new ListItemBag { Text = mediaFolder.Name, Value = mediaFolder.Guid.ToString() };

                        accounts = GetMediaAccounts( rockContext );
                        folders = GetMediaFoldersForAccount( mediaAccount, rockContext );
                        elements = GetMediaElementsForFolder( mediaFolder, rockContext );
                    }
                }
                else if ( options.MediaAccountGuid.HasValue )
                {
                    mediaAccount = GetMediaAccountByGuid( ( Guid ) options.MediaAccountGuid, rockContext );
                    if ( mediaAccount != null )
                    {
                        mediaAccountItem = new ListItemBag { Text = mediaAccount.Name, Value = mediaAccount.Guid.ToString() };

                        accounts = GetMediaAccounts( rockContext );
                        folders = GetMediaFoldersForAccount( mediaAccount, rockContext );
                    }
                }

                // Some things might be null, but we pass back everything we have
                return Ok( new MediaElementPickerGetMediaTreeResultsBag
                {
                    MediaAccount = mediaAccountItem,
                    MediaFolder = mediaFolderItem,
                    MediaElement = mediaElementItem,
                    MediaAccounts = accounts,
                    MediaFolders = folders,
                    MediaElements = elements
                } );
            }
        }

        /// <summary>
        /// Retrieve a MediaAccount object based on its Guid
        /// </summary>
        /// <param name="guid">The Media Account's Guid</param>
        /// <param name="rockContext">DB context</param>
        /// <returns>The MediaAccount with that Guid</returns>
        private MediaAccount GetMediaAccountByGuid( Guid guid, RockContext rockContext )
        {
            // Get the media folder from the given GUID so we can filter elements by folder
            var mediaAccountService = new Rock.Model.MediaAccountService( rockContext );
            var mediaAccount = mediaAccountService.Queryable()
                .Where( a => a.Guid == guid )
                .FirstOrDefault();

            return mediaAccount;
        }

        /// <summary>
        /// Retrieve a MediaFolder object based on its Guid
        /// </summary>
        /// <param name="guid">The Media Folder's Guid</param>
        /// <param name="rockContext">DB context</param>
        /// <returns>The MediaFolder with that Guid</returns>
        private MediaFolder GetMediaFolderByGuid( Guid guid, RockContext rockContext )
        {
            // Get the media folder from the given GUID so we can filter elements by folder
            var mediaFolderService = new Rock.Model.MediaFolderService( rockContext );
            var mediaFolder = mediaFolderService.Queryable()
                .Where( a => a.Guid == guid )
                .FirstOrDefault();

            return mediaFolder;
        }

        /// <summary>
        /// Retrieve a MediaElement object based on its Guid
        /// </summary>
        /// <param name="guid">The Media Element's Guid</param>
        /// <param name="rockContext">DB context</param>
        /// <returns>The MediaElement with that Guid</returns>
        private MediaElement GetMediaElementByGuid( Guid guid, RockContext rockContext )
        {
            // Get the media folder from the given GUID so we can filter elements by folder
            var mediaElementService = new Rock.Model.MediaElementService( rockContext );
            var mediaElement = mediaElementService.Queryable()
                .Where( a => a.Guid == guid )
                .FirstOrDefault();

            return mediaElement;
        }

        /// <summary>
        /// Get a list of all the Media Accounts
        /// </summary>
        /// <param name="rockContext">DB context</param>
        /// <returns>List of ListItemBags representing all of the Media Accounts</returns>
        private List<ListItemBag> GetMediaAccounts( RockContext rockContext )
        {
            var mediaAccountService = new Rock.Model.MediaAccountService( rockContext );

            // Get all media accounts that are active.
            var mediaAccounts = mediaAccountService.Queryable()
                .Where( ma => ma.IsActive )
                .OrderBy( ma => ma.Name )
                .Select( ma => new ListItemBag { Text = ma.Name, Value = ma.Guid.ToString() } )
                .ToList();

            return mediaAccounts;
        }

        /// <summary>
        /// Get a list of all the Media Folders for the given Media Account
        /// </summary>
        /// <param name="mediaAccount">MediaAccount object we want to get the child Media Folders of</param>
        /// <param name="rockContext">DB context</param>
        /// <returns>List of ListItemBags representing all of the Media Folders for the given Media Account</returns>
        private List<ListItemBag> GetMediaFoldersForAccount( MediaAccount mediaAccount, RockContext rockContext )
        {
            // Get all media folders
            var mediaFolderService = new Rock.Model.MediaFolderService( rockContext );
            var mediaFolders = mediaFolderService.Queryable()
                .Where( mf => mf.MediaAccountId == mediaAccount.Id )
                .OrderBy( mf => mf.Name )
                .Select( mf => new ListItemBag
                {
                    Text = mf.Name,
                    Value = mf.Guid.ToString()
                } )
                .ToList();

            return mediaFolders;
        }

        /// <summary>
        /// Get a list of all the Media Elements for the given Media Account
        /// </summary>
        /// <param name="mediaFolder">The media folder.</param>
        /// <param name="rockContext">DB context</param>
        /// <returns>List of ListItemBags representing all of the Media Elements for the given Media Folder</returns>
        private List<ListItemBag> GetMediaElementsForFolder( MediaFolder mediaFolder, RockContext rockContext )
        {
            var mediaElementService = new Rock.Model.MediaElementService( rockContext );
            var mediaElements = mediaElementService.Queryable()
                .Where( me => me.MediaFolderId == mediaFolder.Id )
                .OrderBy( me => me.Name )
                .Select( me => new ListItemBag
                {
                    Text = me.Name,
                    Value = me.Guid.ToString()
                } )
                .ToList();

            return mediaElements;
        }

        #endregion

        #region Media Player

        /// <summary>
        /// Gets the media accounts that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <returns>An object that contains all the options that should be used when playing the media item.</returns>
        [HttpPost]
        [Route( "MediaPlayerGetPlayerOptions" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( MediaPlayerOptions ) )]
        [Rock.SystemGuid.RestActionGuid( "85EF9540-0B5E-4816-9A13-9B09BF1ECA4F" )]
        public IActionResult MediaPlayerGetPlayerOptions( [FromBody] MediaPlayerGetPlayerOptionsOptionsBag options )
        {
            if ( options.PlayerOptions == null || options.MediaElementGuid == null )
            {
                return BadRequest( "Player Options and MediaElementGuid are Required." );
            }

            var playerOptions = new MediaPlayerOptions
            {
                Autoplay = options.PlayerOptions.Autoplay,
                Autopause = options.PlayerOptions.Autopause,
                ClickToPlay = options.PlayerOptions.ClickToPlay,
                Controls = options.PlayerOptions.Controls,
                Debug = options.PlayerOptions.Debug,
                HideControls = options.PlayerOptions.HideControls,
                MediaUrl = options.PlayerOptions.MediaUrl,
                Muted = options.PlayerOptions.Muted,
                PosterUrl = options.PlayerOptions.PosterUrl,
                RelatedEntityId = options.PlayerOptions.RelatedEntityId,
                RelatedEntityTypeId = options.PlayerOptions.RelatedEntityTypeId,
                SeekTime = options.PlayerOptions.SeekTime,
                TrackProgress = options.PlayerOptions.TrackProgress,
                Type = options.PlayerOptions.Type,
                Volume = options.PlayerOptions.Volume,
                WriteInteraction = options.PlayerOptions.WriteInteraction
            };

            playerOptions.UpdateValuesFromMedia( null, options.MediaElementGuid, options.AutoResumeInDays ?? 0, options.CombinePlayStatisticsInDays ?? 0, RockRequestContext.CurrentPerson, RockRequestContext.CurrentVisitorId );

            return Ok( playerOptions );
        }

        #endregion

        #region Merge Field Picker

        /// <summary>
        /// Gets the merge fields and their categories that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which merge fields to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of merge fields.</returns>
        [HttpPost]
        [Route( "MergeFieldPickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "f6722f7a-64ed-401a-9dea-c64fa9738b75" )]
        public IActionResult MergeFieldPickerGetChildren( [FromBody] MergeFieldPickerGetChildrenOptionsBag options )
        {
            var children = MergeFieldPickerGetChildren( options.Id, options.AdditionalFields, RockRequestContext.CurrentPerson );

            var treeItemChildren = children?.Select( convertTreeViewItemToTreeItemBag ).ToList();

            return Ok( treeItemChildren );
        }

        /// <summary>
        /// Gets the merge fields that match the given search terms.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the merge fields that match the search.</returns>
        [HttpPost]
        [Route( "MergeFieldPickerGetSearchedMergeFields" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "f7dd9588-9eff-4f08-ae0e-674de8dcb592" )]
        public IActionResult MergePickerGetSearchedMergeFields( [FromBody] MergeFieldPickerGetSearchedMergedFieldsOptionsBag options )
        {
            if ( options.SearchTerm.IsNullOrWhiteSpace() )
            {
                return BadRequest( "Search Term is required" );
            }

            var searchedFields = GetMergeFields( options.AdditionalFields, GetPerson() )
                .Where( mf => mf.Text.IndexOf( options.SearchTerm, StringComparison.OrdinalIgnoreCase ) >= 0 )
                .ToList();

            return Ok( searchedFields );
        }

        /// <summary>
        /// Formats a selected Merge Field value as Lava.
        /// </summary>
        /// <remarks>
        /// This endpoint returns items formatted for use in a tree view control.
        /// ***NOTE***: Also implemented in Rock.Web.UI.Controls.MergeFieldPicker's FormatSelectedValue method.
        /// Any changes here should also be made there
        /// </remarks>
        /// <param name="options">The options that contain the selected value</param>
        /// <returns>A string of Lava</returns>
        [HttpPost]
        [Route( "MergeFieldPickerFormatSelectedValue" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( string ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "ffe018c4-c088-4057-b28b-4980541f16d5" )]
        public IActionResult MergeFieldPickerFormatSelectedValue( [FromBody] MergeFieldPickerFormatSelectedValueOptionsBag options )
        {
            if ( options.SelectedValue == null )
            {
                return BadRequest();
            }

            var idParts = options.SelectedValue.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
            if ( idParts.Count > 0 )
            {
                if ( idParts.Count == 2 && idParts[0] == "GlobalAttribute" )
                {
                    return Ok( string.Format( "{{{{ 'Global' | Attribute:'{0}' }}}}", idParts[1] ) );
                }

                if ( idParts.Count == 1 && idParts[0].StartsWith( "AdditionalMergeField" ) )
                {
                    string mFields = idParts[0].Replace( "AdditionalMergeField_", "" ).Replace( "AdditionalMergeFields_", "" );
                    if ( mFields.IsNotNullOrWhiteSpace() )
                    {
                        string beginFor = "{% for field in AdditionalFields %}";
                        string endFor = "{% endfor %}";
                        var mergeFields = String.Join( "", mFields.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries )
                            .Select( f => "{{ field." + f + "}}" ) );

                        return Ok( $"{beginFor}{mergeFields}{endFor}" );
                    }
                }

                if ( idParts.Count == 1 )
                {
                    if ( idParts[0] == "Campuses" )
                    {
                        return Ok( @"
{% for campus in Campuses %}
<p>
    Name: {{ campus.Name }}<br/>
    Description: {{ campus.Description }}<br/>
    Is Active: {{ campus.IsActive }}<br/>
    Short Code: {{ campus.ShortCode }}<br/>
    Url: {{ campus.Url }}<br/>
    Phone Number: {{ campus.PhoneNumber }}<br/>
    Service Times:
    {% for campusSchedule in campus.CampusSchedules %}
        {{ campusSchedule.Schedule.FriendlyScheduleText }},
    {% endfor %}
    <br/>
{% endfor %}
" );
                    }

                    if ( idParts[0] == "Date" )
                    {
                        return Ok( "{{ 'Now' | Date:'MM/dd/yyyy' }}" );
                    }

                    if ( idParts[0] == "Time" )
                    {
                        return Ok( "{{ 'Now' | Date:'hh:mm:ss tt' }}" );
                    }

                    if ( idParts[0] == "DayOfWeek" )
                    {
                        return Ok( "{{ 'Now' | Date:'dddd' }}" );
                    }

                    if ( idParts[0] == "PageParameter" )
                    {
                        return Ok( "{{ PageParameter.[Enter Page Parameter Name Here] }}" );
                    }
                }

                var workingParts = new List<string>();

                // Get the root type
                int pathPointer = 0;
                EntityTypeCache entityType = null;
                while ( entityType == null && pathPointer < idParts.Count() )
                {
                    string item = idParts[pathPointer];
                    string[] itemParts = item.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries );

                    string itemName = itemParts.Length > 1 ? itemParts[0] : string.Empty;
                    string mergeFieldId = itemParts.Length > 1 ? itemParts[1] : item;

                    var entityTypeInfo = MergeFieldPicker.GetEntityTypeInfoFromMergeFieldId( mergeFieldId );
                    entityType = entityTypeInfo?.EntityType;

                    workingParts.Add( entityType != null ?
                        ( itemName != string.Empty ? itemName : entityType.FriendlyName.Replace( " ", string.Empty ) ) :
                        idParts[pathPointer] );
                    pathPointer++;
                }

                if ( entityType != null )
                {
                    Type type = entityType.GetEntityType();

                    var formatString = "{0}";

                    // Traverse the Property path
                    bool itemIsCollection = false;
                    bool lastItemIsProperty = true;

                    while ( idParts.Count > pathPointer )
                    {
                        string propertyName = idParts[pathPointer];
                        workingParts.Add( propertyName );

                        var childProperty = type.GetProperty( propertyName );
                        if ( childProperty != null )
                        {
                            lastItemIsProperty = true;
                            type = childProperty.PropertyType;

                            if ( type.IsGenericType &&
                                type.GetGenericTypeDefinition() == typeof( ICollection<> ) &&
                                type.GetGenericArguments().Length == 1 )
                            {
                                string propertyNameSingularized = propertyName.Singularize();
                                string forString = string.Format( "<% for {0} in {1} %> {{0}} <% endfor %>", propertyNameSingularized, workingParts.AsDelimited( "." ) );
                                workingParts.Clear();
                                workingParts.Add( propertyNameSingularized );
                                formatString = string.Format( formatString, forString );

                                type = type.GetGenericArguments()[0];

                                itemIsCollection = true;
                            }
                            else
                            {
                                itemIsCollection = false;
                            }
                        }
                        else
                        {
                            lastItemIsProperty = false;
                        }

                        pathPointer++;
                    }

                    string itemString = string.Empty;
                    if ( !itemIsCollection )
                    {
                        if ( lastItemIsProperty )
                        {
                            itemString = string.Format( "<< {0} >>", workingParts.AsDelimited( "." ) );
                        }
                        else
                        {
                            string partPath = workingParts.Take( workingParts.Count - 1 ).ToList().AsDelimited( "." );
                            var partItem = workingParts.Last();
                            if ( type == typeof( Rock.Model.Person ) && partItem == "Campus" )
                            {
                                itemString = string.Format( "{{{{ {0} | Campus | Property:'Name' }}}}", partPath );
                            }
                            else
                            {
                                itemString = string.Format( "{{{{ {0} | Attribute:'{1}' }}}}", partPath, partItem );
                            }
                        }
                    }

                    return Ok( string.Format( formatString, itemString ).Replace( "<", "{" ).Replace( ">", "}" ) );
                }

                return Ok( string.Format( "{{{{ {0} }}}}", idParts.AsDelimited( "." ) ) );
            }

            return Ok( string.Empty );
        }

        /// <summary>
        /// Gets the child merge fields available to the given user.
        /// NOTE: This is used by the legacy MergeFieldsController and was copied from there
        /// </summary>
        /// <param name="id">The identifier.</param>
        /// <param name="additionalFields">The additional fields.</param>
        /// <param name="person">The current user</param>
        /// <returns></returns>
        internal static IQueryable<TreeViewItem> MergeFieldPickerGetChildren( string id, string additionalFields, Person person )
        {
            List<TreeViewItem> items = new List<TreeViewItem>();

            switch ( id )
            {
                case "0":
                    {
                        if ( !string.IsNullOrWhiteSpace( additionalFields ) )
                        {
                            foreach ( string fieldInfo in additionalFields.Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ) )
                            {
                                string[] parts = fieldInfo.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries );

                                string fieldId = parts.Length > 0 ? parts[0] : string.Empty;

                                if ( fieldId == "AdditionalMergeFields" )
                                {
                                    if ( parts.Length > 1 )
                                    {
                                        var fieldsTv = new TreeViewItem
                                        {
                                            Id = $"AdditionalMergeFields_{parts[1]}",
                                            Name = "Additional Fields",
                                            HasChildren = true,
                                            Children = new List<TreeViewItem>()
                                        };

                                        foreach ( string fieldName in parts[1].Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries ) )
                                        {
                                            fieldsTv.Children.Add( new TreeViewItem
                                            {
                                                Id = $"AdditionalMergeField_{fieldName}",
                                                Name = fieldName.SplitCase(),
                                                HasChildren = false
                                            } );
                                        }
                                        items.Add( fieldsTv );
                                    }
                                }
                                else
                                {
                                    string[] idParts = fieldId.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries );

                                    string mergeFieldId = idParts.Length > 1 ? idParts[1] : fieldId;

                                    var entityTypeInfo = MergeFieldPicker.GetEntityTypeInfoFromMergeFieldId( mergeFieldId );
                                    if ( entityTypeInfo?.EntityType != null )
                                    {
                                        items.Add( new TreeViewItem
                                        {
                                            Id = fieldId.UrlEncode(),
                                            Name = parts.Length > 1 ? parts[1] : entityTypeInfo.EntityType.FriendlyName,
                                            HasChildren = true
                                        } );
                                    }
                                    else
                                    {
                                        items.Add( new TreeViewItem
                                        {
                                            Id = fieldId,
                                            Name = parts.Length > 1 ? parts[1] : mergeFieldId.SplitCase(),
                                            HasChildren = mergeFieldId == "GlobalAttribute"
                                        } );
                                    }
                                }
                            }
                        }

                        break;
                    }

                case "GlobalAttribute":
                    {
                        var globalAttributes = GlobalAttributesCache.Get();

                        foreach ( var attributeCache in globalAttributes.Attributes.OrderBy( a => a.Key ) )
                        {
                            if ( attributeCache.IsAuthorized( Security.Authorization.VIEW, person ) )
                            {
                                items.Add( new TreeViewItem
                                {
                                    Id = "GlobalAttribute|" + attributeCache.Key,
                                    Name = attributeCache.Name,
                                    HasChildren = false
                                } );
                            }
                        }

                        break;
                    }

                default:
                    {
                        // In this scenario, the id should be a concatenation of a root qualified entity name and then the property path
                        var idParts = id.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
                        if ( idParts.Count > 0 )
                        {
                            // Get the root type
                            int pathPointer = 0;
                            EntityTypeCache entityType = null;
                            MergeFieldPicker.EntityTypeInfo.EntityTypeQualifier[] entityTypeQualifiers = null;
                            while ( entityType == null && pathPointer < idParts.Count() )
                            {
                                string item = idParts[pathPointer];
                                string[] itemParts = item.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries );
                                string entityTypeMergeFieldId = itemParts.Length > 1 ? itemParts[1] : item;
                                MergeFieldPicker.EntityTypeInfo entityTypeInfo = MergeFieldPicker.GetEntityTypeInfoFromMergeFieldId( entityTypeMergeFieldId );
                                entityType = entityTypeInfo?.EntityType;
                                entityTypeQualifiers = entityTypeInfo?.EntityTypeQualifiers;
                                pathPointer++;
                            }

                            if ( entityType != null )
                            {
                                Type type = entityType.GetEntityType();

                                // Traverse the Property path
                                while ( idParts.Count > pathPointer )
                                {
                                    var childProperty = type.GetProperty( idParts[pathPointer] );
                                    if ( childProperty != null )
                                    {
                                        type = childProperty.PropertyType;

                                        if ( type.IsGenericType &&
                                            type.GetGenericTypeDefinition() == typeof( ICollection<> ) &&
                                            type.GetGenericArguments().Length == 1 )
                                        {
                                            type = type.GetGenericArguments()[0];
                                        }
                                    }

                                    pathPointer++;
                                }

                                entityType = EntityTypeCache.Get( type );

                                // Add the tree view items
                                foreach ( var propInfo in Rock.Lava.LavaHelper.GetLavaProperties( type ) )
                                {
                                    var treeViewItem = new TreeViewItem
                                    {
                                        Id = id + "|" + propInfo.Name,
                                        Name = propInfo.Name.SplitCase()
                                    };

                                    Type propertyType = propInfo.PropertyType;

                                    if ( propertyType.IsGenericType &&
                                        propertyType.GetGenericTypeDefinition() == typeof( ICollection<> ) &&
                                        propertyType.GetGenericArguments().Length == 1 )
                                    {
                                        treeViewItem.Name += " (Collection)";
                                        propertyType = propertyType.GetGenericArguments()[0];
                                    }

                                    bool hasChildren = false;
                                    if ( EntityTypeCache.Get( propertyType.FullName, false ) != null )
                                    {
                                        hasChildren = Rock.Lava.LavaHelper.GetLavaProperties( propertyType ).Any();
                                    }

                                    treeViewItem.HasChildren = hasChildren;

                                    items.Add( treeViewItem );
                                }

                                if ( type == typeof( Rock.Model.Person ) )
                                {
                                    items.Add( new TreeViewItem
                                    {
                                        Id = id + "|" + "Campus",
                                        Name = "Campus"
                                    } );
                                }

                                if ( entityType.IsEntity )
                                {
                                    var attributeList = new AttributeService( RockApp.Current.CreateRockContext() ).GetByEntityTypeId( entityType.Id, false ).ToAttributeCacheList();
                                    if ( entityTypeQualifiers?.Any() == true )
                                    {
                                        var qualifiedAttributeList = new List<AttributeCache>();
                                        foreach ( var entityTypeQualifier in entityTypeQualifiers )
                                        {
                                            var qualifierAttributes = attributeList.Where( a =>
                                                 a.EntityTypeQualifierColumn.Equals( entityTypeQualifier.Column, StringComparison.OrdinalIgnoreCase )
                                                 && a.EntityTypeQualifierValue.Equals( entityTypeQualifier.Value, StringComparison.OrdinalIgnoreCase ) ).ToList();

                                            qualifiedAttributeList.AddRange( qualifierAttributes );
                                        }

                                        attributeList = qualifiedAttributeList;
                                    }
                                    else
                                    {
                                        // Only include attributes without a qualifier since we weren't specified a qualifiercolumn/value
                                        attributeList = attributeList.Where( a => a.EntityTypeQualifierColumn.IsNullOrWhiteSpace() && a.EntityTypeQualifierValue.IsNullOrWhiteSpace() ).ToList();
                                    }

                                    foreach ( var attribute in attributeList )
                                    {
                                        if ( attribute.IsAuthorized( Security.Authorization.VIEW, person ) )
                                        {
                                            items.Add( new TreeViewItem
                                            {
                                                Id = id + "|" + attribute.Key,
                                                Name = attribute.Name
                                            } );
                                        }
                                    }
                                }
                            }
                        }

                        break;
                    }
            }

            return items.OrderBy( i => i.Name ).AsQueryable();
        }

        internal static IQueryable<ListItemBag> GetMergeFields( string additionalFields, Person person )
        {
            var rootItems = new List<ListItemBag>();
            var items = new List<ListItemBag>();

            if ( !string.IsNullOrWhiteSpace( additionalFields ) )
            {
                foreach ( string fieldInfo in additionalFields.Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ) )
                {
                    string[] parts = fieldInfo.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries );

                    string fieldId = parts.Length > 0 ? parts[0] : string.Empty;

                    if ( fieldId == "AdditionalMergeFields" )
                    {
                        if ( parts.Length > 1 )
                        {
                            var fieldsTv = new ListItemBag
                            {
                                Value = $"AdditionalMergeFields_{parts[1]}",
                                Text = "Additional Fields"
                            };

                            foreach ( string fieldName in parts[1].Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries ) )
                            {
                                items.Add( new ListItemBag
                                {
                                    Value = $"AdditionalMergeField_{fieldName}",
                                    Text = fieldName.SplitCase()
                                } );
                            }

                            rootItems.Add( fieldsTv );
                        }
                    }
                    else
                    {
                        string[] idParts = fieldId.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries );

                        string mergeFieldId = idParts.Length > 1 ? idParts[1] : fieldId;

                        var entityTypeInfo = MergeFieldPicker.GetEntityTypeInfoFromMergeFieldId( mergeFieldId );
                        if ( entityTypeInfo?.EntityType != null )
                        {
                            rootItems.Add( new ListItemBag
                            {
                                Value = fieldId.UrlEncode(),
                                Text = parts.Length > 1 ? parts[1] : entityTypeInfo.EntityType.FriendlyName
                            } );
                        }
                        else
                        {
                            rootItems.Add( new ListItemBag
                            {
                                Value = fieldId,
                                Text = parts.Length > 1 ? parts[1] : mergeFieldId.SplitCase()
                            } );
                        }
                    }
                }
            }

            foreach ( var id in rootItems.ConvertAll( i => i.Value ) )
            {
                var category = rootItems.FirstOrDefault( i => i.Value == id )?.Text;

                if ( id == "GlobalAttribute" )
                {
                    var globalAttributes = GlobalAttributesCache.Get();

                    foreach ( var attributeCache in globalAttributes.Attributes.Where( a => a.IsAuthorized( Security.Authorization.VIEW, person ) ).OrderBy( a => a.Key ) )
                    {
                        items.Add( new ListItemBag
                        {
                            Value = "GlobalAttribute|" + attributeCache.Key,
                            Text = attributeCache.Name,
                            Category = category
                        } );
                    }
                }
                else
                {
                    // In this scenario, the id should be a concatenation of a root qualified entity name and then the property path
                    var idParts = id.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ).ToList();
                    if ( idParts.Count > 0 )
                    {
                        // Get the root type
                        int pathPointer = 0;
                        EntityTypeCache entityType = null;
                        MergeFieldPicker.EntityTypeInfo.EntityTypeQualifier[] entityTypeQualifiers = null;
                        while ( entityType == null && pathPointer < idParts.Count() )
                        {
                            string item = idParts[pathPointer];
                            string[] itemParts = item.Split( new char[] { '^' }, StringSplitOptions.RemoveEmptyEntries );
                            string entityTypeMergeFieldId = itemParts.Length > 1 ? itemParts[1] : item;
                            MergeFieldPicker.EntityTypeInfo entityTypeInfo = MergeFieldPicker.GetEntityTypeInfoFromMergeFieldId( entityTypeMergeFieldId );
                            entityType = entityTypeInfo?.EntityType;
                            entityTypeQualifiers = entityTypeInfo?.EntityTypeQualifiers;
                            pathPointer++;
                        }

                        if ( entityType != null )
                        {
                            Type type = entityType.GetEntityType();

                            // Traverse the Property path
                            while ( idParts.Count > pathPointer )
                            {
                                var childProperty = type.GetProperty( idParts[pathPointer] );
                                if ( childProperty != null )
                                {
                                    type = childProperty.PropertyType;

                                    if ( type.IsGenericType &&
                                        type.GetGenericTypeDefinition() == typeof( ICollection<> ) &&
                                        type.GetGenericArguments().Length == 1 )
                                    {
                                        type = type.GetGenericArguments()[0];
                                    }
                                }

                                pathPointer++;
                            }

                            entityType = EntityTypeCache.Get( type );

                            // Add the tree view items
                            foreach ( var propInfo in Rock.Lava.LavaHelper.GetLavaProperties( type ) )
                            {
                                GetPropertyMergeFields( items, id, category, propInfo, new List<Type>() );
                            }

                            if ( type == typeof( Rock.Model.Person ) )
                            {
                                items.Add( new ListItemBag
                                {
                                    Value = $"{id}|Campus",
                                    Text = "Campus",
                                    Category = category
                                } );
                            }

                            if ( entityType.IsEntity )
                            {
                                var attributeList = new AttributeService( RockApp.Current.CreateRockContext() ).GetByEntityTypeId( entityType.Id, false ).ToAttributeCacheList();
                                if ( entityTypeQualifiers?.Any() == true )
                                {
                                    var qualifiedAttributeList = new List<AttributeCache>();
                                    foreach ( var entityTypeQualifier in entityTypeQualifiers )
                                    {
                                        var qualifierAttributes = attributeList.Where( a =>
                                             a.EntityTypeQualifierColumn.Equals( entityTypeQualifier.Column, StringComparison.OrdinalIgnoreCase )
                                             && a.EntityTypeQualifierValue.Equals( entityTypeQualifier.Value, StringComparison.OrdinalIgnoreCase ) ).ToList();

                                        qualifiedAttributeList.AddRange( qualifierAttributes );
                                    }

                                    attributeList = qualifiedAttributeList;
                                }
                                else
                                {
                                    // Only include attributes without a qualifier since we weren't specified a qualifiercolumn/value
                                    attributeList = attributeList.Where( a => a.EntityTypeQualifierColumn.IsNullOrWhiteSpace() && a.EntityTypeQualifierValue.IsNullOrWhiteSpace() ).ToList();
                                }

                                foreach ( var attribute in attributeList )
                                {
                                    if ( attribute.IsAuthorized( Security.Authorization.VIEW, person ) )
                                    {
                                        items.Add( new ListItemBag
                                        {
                                            Value = $"{id}|{attribute.Key}",
                                            Text = attribute.Name,
                                            Category = category
                                        } );
                                    }
                                }
                            }
                        }
                    }
                }
            }

            items.AddRange( rootItems );

            return items.OrderBy( i => i.Text ).AsQueryable();
        }

        private static void GetPropertyMergeFields( List<ListItemBag> items, string parentId, string category, PropertyInfo propInfo, List<Type> parentTypes )
        {
            var id = parentId + "|" + propInfo.Name;
            if ( !parentTypes.Contains( propInfo.DeclaringType ) )
            {
                parentTypes.Add( propInfo.DeclaringType );
            }

            var mergeFieldItem = new ListItemBag
            {
                Value = id,
                Text = propInfo.Name.SplitCase(),
                Category = category
            };

            Type propertyType = propInfo.PropertyType;

            if ( propertyType.IsGenericType &&
                propertyType.GetGenericTypeDefinition() == typeof( ICollection<> ) &&
                propertyType.GetGenericArguments().Length == 1 )
            {
                mergeFieldItem.Text += " (Collection)";
                mergeFieldItem.Category = $"{category} > {mergeFieldItem.Text}";
                propertyType = propertyType.GetGenericArguments()[0];
            }

            List<PropertyInfo> childProperties = Rock.Lava.LavaHelper.GetLavaProperties( propertyType ).Where( p => !parentTypes.Contains( p.PropertyType ) ).ToList();

            if ( childProperties.Count > 0 && !parentTypes.Contains( propertyType ) )
            {
                foreach ( var item in childProperties )
                {
                    GetPropertyMergeFields( items, id, $"{category} > {mergeFieldItem.Text}", item, parentTypes );
                }
            }

            items.Add( mergeFieldItem );
        }

        #endregion

        #region Merge Template Picker

        /// <summary>
        /// Gets the merge templates and their categories that match the options sent in the request body.
        /// </summary>
        /// <remarks>
        /// This endpoint returns items formatted for use in a tree view control.
        /// </remarks>
        /// <param name="options">The options that describe which merge templates to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of merge templates.</returns>
        [HttpPost]
        [Route( "MergeTemplatePickerGetMergeTemplates" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "2e486da8-927f-4474-8ba8-00a68d261403" )]
        public IActionResult MergeTemplatePickerGetMergeTemplates( [FromBody] MergeTemplatePickerGetMergeTemplatesOptionsBag options )
        {
            List<Guid> include = null;
            List<Guid> exclude = null;

            if ( options.MergeTemplateOwnership == Rock.Enums.Controls.MergeTemplateOwnership.Global )
            {
                exclude = new List<Guid>();
                exclude.Add( Rock.SystemGuid.Category.PERSONAL_MERGE_TEMPLATE.AsGuid() );
            }
            else if ( options.MergeTemplateOwnership == Rock.Enums.Controls.MergeTemplateOwnership.Personal )
            {
                include = new List<Guid>();
                include.Add( Rock.SystemGuid.Category.PERSONAL_MERGE_TEMPLATE.AsGuid() );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var selectedMergeTemplateGuids = options.ExpandToValues?.AsGuidList();
                var expandToCategoryGuids = selectedMergeTemplateGuids?.Any() == true
                    ? GetExpandToCategoryGuids(
                        new MergeTemplateService( rockContext )
                            .Queryable()
                            .AsNoTracking()
                            .Where( mt => selectedMergeTemplateGuids.Contains( mt.Guid ) )
                            .ToList()
                            .Select( mt => mt as ICategorized )
                    )
                    : null;

                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var queryOptions = new CategoryItemTreeOptions
                {
                    ParentGuid = options.ParentGuid,
                    GetCategorizedItems = options.ParentGuid.HasValue,
                    EntityTypeGuid = EntityTypeCache.Get<MergeTemplate>().Guid,
                    IncludeUnnamedEntityItems = false,
                    IncludeCategoriesWithoutChildren = false,
                    IncludeCategoryGuids = include,
                    ExcludeCategoryGuids = exclude,
                    DefaultIconCssClass = options.DefaultIconCssClass,
                    ItemFilterPropertyName = null,
                    ItemFilterPropertyValue = "",
                    LazyLoad = true,
                    SecurityGrant = grant,
                    ExpandToCategoryGuids = expandToCategoryGuids
                };

                var items = clientService.GetCategorizedTreeItems( queryOptions );

                return Ok( items );
            }
        }

        #endregion

        #region Metric Category Picker

        /// <summary>
        /// Gets the metric categories and their categories that match the options sent in the request body.
        /// </summary>
        /// <remarks>
        /// This endpoint returns items formatted for use in a tree view control.
        /// </remarks>
        /// <param name="options">The options that describe which metric categories to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of metric categories.</returns>
        [HttpPost]
        [Route( "MetricCategoryPickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "92a11376-6bcd-4299-a54d-946cbde7566b" )]
        public IActionResult MetricCategoryPickerGetChildren( [FromBody] MetricCategoryPickerGetChildrenOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var selectedMetricCategoryGuids = options.ExpandToValues?.AsGuidList();
                var expandToCategoryGuids = selectedMetricCategoryGuids?.Any() == true
                    ? GetExpandToCategoryGuids(
                        new MetricCategoryService( rockContext )
                            .Queryable()
                            .AsNoTracking()
                            .Where( mt => selectedMetricCategoryGuids.Contains( mt.Guid ) )
                            .ToList()
                            .Select( mt => mt as ICategorized )
                    )
                    : null;

                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var queryOptions = new CategoryItemTreeOptions
                {
                    ParentGuid = options.ParentGuid,
                    GetCategorizedItems = options.ParentGuid.HasValue,
                    EntityTypeGuid = EntityTypeCache.Get<MetricCategory>().Guid,
                    IncludeUnnamedEntityItems = true,
                    IncludeCategoriesWithoutChildren = false,
                    DefaultIconCssClass = options.DefaultIconCssClass,
                    ItemFilterPropertyName = null,
                    ItemFilterPropertyValue = "",
                    LazyLoad = true,
                    SecurityGrant = grant,
                    ExpandToCategoryGuids = expandToCategoryGuids
                };

                var items = clientService.GetCategorizedTreeItems( queryOptions );

                return Ok( items );
            }
        }

        #endregion

        #region Metric Item Picker

        /// <summary>
        /// Gets the metric items and their categories that match the options sent in the request body.
        /// </summary>
        /// <remarks>
        /// This endpoint returns items formatted for use in a tree view control.
        /// </remarks>
        /// <param name="options">The options that describe which metric items to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of metric items.</returns>
        [HttpPost]
        [Route( "MetricItemPickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "c8e8f26e-a7cd-445a-8d72-6d4484a8ee59" )]
        public IActionResult MetricItemPickerGetChildren( [FromBody] MetricItemPickerGetChildrenOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var items = GetMetricItemPickerChildren( options, rockContext );

                if ( items == null || items.Count == 0 )
                {
                    return NotFound();
                }

                return Ok( items );
            }
        }

        /// <summary>
        /// Gets the metric items and their categories that match the options given.
        /// </summary>
        /// <param name="options">The options that describe which metric items to load.</param>
        /// <param name="rockContext">Context for performing DB queries.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of metric items.</returns>
        private List<TreeItemBag> GetMetricItemPickerChildren( [FromBody] MetricItemPickerGetChildrenOptionsBag options, RockContext rockContext )
        {
            var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
            var queryOptions = new CategoryItemTreeOptions
            {
                ParentGuid = options.ParentGuid,
                GetCategorizedItems = options.ParentGuid.HasValue,
                EntityTypeGuid = EntityTypeCache.Get<MetricCategory>().Guid,
                IncludeUnnamedEntityItems = true,
                IncludeCategoriesWithoutChildren = false,
                DefaultIconCssClass = options.DefaultIconCssClass,
                LazyLoad = true,
                SecurityGrant = grant,
                IncludeCategoryGuids = options.IncludeCategoryGuids
            };

            var metricCategories = clientService.GetCategorizedTreeItems( queryOptions );
            var metricCategoryService = new MetricCategoryService( RockApp.Current.CreateRockContext() );
            var convertedMetrics = new List<TreeItemBag>();

            // Translate from MetricCategory to Metric.
            foreach ( var categoryItem in metricCategories )
            {
                if ( !categoryItem.IsFolder )
                {
                    // Load the MetricCategory.
                    var metricCategory = metricCategoryService.Get( categoryItem.Value.AsGuid() );
                    if ( metricCategory != null )
                    {
                        // Swap the Id to the Metric Guid (instead of MetricCategory.Guid).
                        categoryItem.Value = metricCategory.Metric.Guid.ToString();
                    }
                }

                if ( categoryItem.HasChildren )
                {
                    categoryItem.Children = new List<TreeItemBag>();
                    categoryItem.Children.AddRange( GetMetricItemPickerChildren( new MetricItemPickerGetChildrenOptionsBag
                    {
                        ParentGuid = categoryItem.Value.AsGuid(),
                        DefaultIconCssClass = options.DefaultIconCssClass,
                        SecurityGrantToken = options.SecurityGrantToken,
                        IncludeCategoryGuids = options.IncludeCategoryGuids
                    }, rockContext ) );
                }

                convertedMetrics.Add( categoryItem );
            }

            return convertedMetrics;
        }

        #endregion

        #region Note Editor

        /// <summary>
        /// Searches for possible mention candidates to display that match the request.
        /// </summary>
        /// <param name="options">The options that describe the mention sources to search for.</param>
        /// <returns>An instance of <see cref="NoteEditorMentionSearchResultsBag"/> that contains the possible matches.</returns>
        [HttpPost]
        [Route( "NoteEditorMentionSearch" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( NoteEditorMentionSearchResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "dca338b6-9749-427e-8238-1686c9587d16" )]
        public IActionResult NoteEditorMentionSearch( [FromBody] NoteEditorMentionSearchOptionsBag options )
        {
            var isFullSearchAllowed = IsCurrentPersonAuthorized( Security.Authorization.EXECUTE_UNRESTRICTED_READ );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var searchComponent = Rock.Search.SearchContainer.GetComponent( typeof( Rock.Search.Person.Name ).FullName );
                var allowFirstNameOnly = searchComponent?.GetAttributeValue( "FirstNameSearch" ).AsBoolean() ?? false;
                var personService = new PersonService( rockContext );

                var personSearchOptions = new PersonService.PersonSearchOptions
                {
                    Name = options.Name,
                    AllowFirstNameOnly = allowFirstNameOnly,
                    IncludeBusinesses = false,
                    IncludeDeceased = false
                };

                // Prepare the basic person search filter that wil be used
                // for both the "full database" search as well as the priority
                // list search.
                var basicPersonSearchQry = personService.Search( personSearchOptions ).AsNoTracking();

                // Get the query to run for a full-database search. The where
                // clause will make it so we get no results unless full search
                // is allowed.
                var searchQry = basicPersonSearchQry
                    .Where( p => isFullSearchAllowed || p.Id == 0 )
                    .Select( p => new
                    {
                        Person = p,
                        Priority = false
                    } );

                // This is intentionally commented out since we don't support
                // this just yet. But it is here to see the pattern of how to
                // provide priority search results based on values in the token.
                //if ( DecryptedToken.GroupId.HasValue )
                //{
                //    var groupPersonIdQry = new GroupMemberService( rockContext ).Queryable()
                //        .Where( gm => gm.GroupId == DecryptedToken.GroupId.Value )
                //        .Select( gm => gm.PersonId );

                //    var prioritySearchQry = basicPersonSearchQry
                //        .Where( p => groupPersonIdQry.Contains( p.Id ) )
                //        .Select( p => new
                //        {
                //            Person = p,
                //            Priority = true
                //        } );

                //    searchQry = searchQry.Union( prioritySearchQry );
                //}

                // We want the priority people first and then after that sort by
                // view count in descending order.
                //
                // Then take 50 total items, put it in C# memory and then get the
                // distinct ones and finally limit to our final 25 people. This
                // is done because if we do a Distinct() in SQL it will lose the
                // sorting, but we can't do the sorting after a SQL .Distinct().
                var people = searchQry
                    .OrderByDescending( p => p.Priority )
                    .ThenByDescending( p => p.Person.ViewedCount )
                    .ThenBy( p => p.Person.Id )
                    .Select( p => p.Person )
                    .Take( 50 )
                    .ToList()
                    .DistinctBy( p => p.Id )
                    .Take( 25 )
                    .ToList();

                var hasMultipleCampuses = CampusCache.All().Count( c => c.IsActive == true ) > 1;

                // Convert the list of people into a collection of mention items.
                var items = people
                    .Select( p => new NoteMentionItemBag
                    {
                        CampusName = p.PrimaryCampusId.HasValue && hasMultipleCampuses
                            ? CampusCache.Get( p.PrimaryCampusId.Value )?.CondensedName
                            : string.Empty,
                        DisplayName = p.FullName,
                        Email = p.Email,
                        Identifier = IdHasher.Instance.GetHash( p.PrimaryAliasId ?? 0 ),
                        ImageUrl = p.PhotoUrl
                    } )
                    .ToList();

                return Ok( new NoteEditorMentionSearchResultsBag
                {
                    Items = items
                } );
            }
        }

        #endregion

        #region Page Picker

        /// <summary>
        /// Gets the tree list of pages
        /// </summary>
        /// <param name="options">The options that describe which pages to retrieve.</param>
        /// <returns>A collection of <see cref="TreeItemBag"/> objects that represent the pages.</returns>
        [HttpPost]
        [Route( "PagePickerGetChildren" )]
        [Authenticate]
        [Secured( Security.Authorization.EXECUTE_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "EE9AB2EA-EE01-4D0F-B626-02D1C8D1ABF4" )]
        public IActionResult PagePickerGetChildren( [FromBody] PagePickerGetChildrenOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var siteType = options.SiteType;
                var hidePageGuids = options.HidePageGuids ?? new List<Guid>();
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                var pageService = new PageService( rockContext );

                var pageTreeItems = PagePickerGetChildrenInternal(
                    options.Guid,
                    options.RootPageGuid,
                    siteType,
                    hidePageGuids,
                    grant,
                    pageService,
                    PagePickerGetAutoExpandGuids( options.ExpandToValues ),
                    0 );

                return Ok( pageTreeItems );
            }
        }

        /// <summary>
        /// Gets the items that should be automatically expanded based on the selected values.
        /// </summary>
        /// <param name="selectedValues">The currently selected values in the picker.</param>
        /// <returns>A list of unique identifiers for the items that should be eager loaded.</returns>
        private List<Guid> PagePickerGetAutoExpandGuids( List<string> selectedValues )
        {
            var autoExpandGuids = new List<Guid>();

            if ( selectedValues == null )
            {
                return autoExpandGuids;
            }

            var autoExpandPages = selectedValues
                .Select( v => PageCache.Get( v.AsGuid() ) )
                .Where( p => p != null );

            foreach ( var selectedPage in autoExpandPages )
            {
                var depth = 0;

                for ( var page = selectedPage.ParentPage; page != null; page = page.ParentPage )
                {
                    autoExpandGuids.Add( page.Guid );

                    if ( depth++ > 50 )
                    {
                        break;
                    }
                }
            }

            return autoExpandGuids;
        }

        /// <summary>
        /// Loads the child pages recursively.
        /// </summary>
        /// <param name="parentPageGuid">The unique identifier of the parent page.</param>
        /// <param name="rootPageGuid">The unique identifier of the root page.</param>
        /// <param name="siteType">The site type.</param>
        /// <param name="hidePageGuids">The unique identifiers of the pages to hide.</param>
        /// <param name="grant">The security grant to use for additional authorization checks.</param>
        /// <param name="pageService">The service to use when accessing the database.</param>
        /// <param name="autoExpandGuids">The unique identifiers of the items to automatically expand.</param>
        /// <param name="depth">The current depth for recursion safety.</param>
        /// <returns>A list of tree items.</returns>
        private List<TreeItemBag> PagePickerGetChildrenInternal(
            Guid parentPageGuid,
            Guid? rootPageGuid,
            int? siteType,
            List<Guid> hidePageGuids,
            SecurityGrant grant,
            PageService pageService,
            List<Guid> autoExpandGuids,
            int depth )
        {
            if ( depth > 50 )
            {
                // Null will cause a lazy load to be attempted later.
                return null;
            }

            var pageQry = pageService.Queryable().AsNoTracking();

            if ( parentPageGuid.IsEmpty() )
            {
                pageQry = pageQry.Where( p => p.ParentPage.Guid == rootPageGuid );
            }
            else
            {
                pageQry = pageQry.Where( p => p.ParentPage.Guid == parentPageGuid );
            }

            if ( siteType.HasValue )
            {
                pageQry = pageQry.Where( p => ( int ) p.Layout.Site.SiteType == siteType.Value );
            }

            var pages = pageQry
                .Where( p => !hidePageGuids.Contains( p.Guid ) )
                .OrderBy( p => p.Order )
                .ThenBy( p => p.InternalName )
                .ToList()
                .Where( p =>
                    p.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson )
                    || grant?.IsAccessGranted( p, Security.Authorization.VIEW ) == true
                )
                .ToList();

            var pageTreeItems = new List<TreeItemBag>();
            var pageIds = new HashSet<int>();

            foreach ( var page in pages )
            {
                var pageTreeItem = new TreeItemBag
                {
                    Value = page.Guid.ToString(),
                    Text = page.InternalName
                };

                pageTreeItems.Add( pageTreeItem );

                if ( autoExpandGuids.Contains( page.Guid ) )
                {
                    pageTreeItem.Children = PagePickerGetChildrenInternal(
                        page.Guid,
                        Guid.Empty,
                        siteType,
                        hidePageGuids,
                        grant,
                        pageService,
                        autoExpandGuids,
                        depth + 1 );
                }

                pageIds.Add( page.Id );
            }

            // Try to quickly figure out which items have Children.
            var hasChildrenQry = pageService
                .Queryable()
                .AsNoTracking()
                .Where( p =>
                    p.ParentPageId.HasValue &&
                    pageIds.Contains( p.ParentPageId.Value )
                );

            var pageIdentifiersWithChildren = hasChildrenQry
                .Select( p => p.ParentPage.Guid.ToString() )
                .Distinct()
                .ToList();

            foreach ( var item in pageTreeItems )
            {
                var hasChildren = pageIdentifiersWithChildren.Any( a => a == item.Value );
                item.HasChildren = hasChildren;
                item.IsFolder = hasChildren;
                item.IconCssClass = "ti ti-file";
            }

            return pageTreeItems;
        }

        /// <summary>
        /// Gets the list of pages in the hierarchy going from the root to the given page
        /// </summary>
        /// <param name="options">The options that describe which pages to retrieve.</param>
        /// <returns>A collection of unique identifiers that represent the pages.</returns>
        [HttpPost]
        [Route( "PagePickerGetSelectedPageHierarchy" )]
        [Authenticate]
        [Secured( Security.Authorization.EXECUTE_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<string> ) )]
        [Rock.SystemGuid.RestActionGuid( "e74611a0-1711-4a0b-b3bd-df242d344679" )]
        public IActionResult PagePickerGetSelectedPageHierarchy( [FromBody] PagePickerGetSelectedPageHierarchyOptionsBag options )
        {
            var parentPageGuids = new List<string>();
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            foreach ( Guid pageGuid in options.SelectedPageGuids )
            {
                var page = PageCache.Get( pageGuid );

                if ( page == null )
                {
                    continue;
                }

                var parentPage = page.ParentPage;

                while ( parentPage != null )
                {
                    if ( !parentPageGuids.Contains( parentPage.Guid.ToString() ) && ( parentPage.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || ( grant?.IsAccessGranted( parentPage, Security.Authorization.VIEW ) == true ) ) )
                    {
                        parentPageGuids.Insert( 0, parentPage.Guid.ToString() );
                    }
                    else
                    {
                        // infinite recursion
                        break;
                    }

                    parentPage = parentPage.ParentPage;
                }
            }

            return Ok( parentPageGuids );
        }

        /// <summary>
        /// Gets the internal name of the page with the given Guid
        /// </summary>
        /// <param name="options">The options that contains the Guid of the page</param>
        /// <returns>A string internal name of the page with the given Guid.</returns>
        [HttpPost]
        [Route( "PagePickerGetPageName" )]
        [Authenticate]
        [Secured( Security.Authorization.EXECUTE_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( string ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "20d219bd-3635-4cbc-b79f-250972ae6b97" )]
        public IActionResult PagePickerGetPageName( [FromBody] PagePickerGetPageNameOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
            var page = PageCache.Get( options.PageGuid );

            if ( page == null )
            {
                return NotFound();
            }

            var isAuthorized = page.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || grant?.IsAccessGranted( page, Security.Authorization.VIEW ) == true;

            if ( !isAuthorized )
            {
                return Unauthorized();
            }

            return Ok( page.InternalName );
        }

        /// <summary>
        /// Gets the list of routes to the given page
        /// </summary>
        /// <param name="options">The options that describe which routes to retrieve.</param>
        /// <returns>A collection of <see cref="ListItemBag"/> that represent the routes.</returns>
        [HttpPost]
        [Route( "PagePickerGetPageRoutes" )]
        [Authenticate]
        [Secured( Security.Authorization.EXECUTE_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "858209a4-7715-43e6-aff5-00b82773f241" )]
        public IActionResult PagePickerGetPageRoutes( [FromBody] PagePickerGetPageRoutesOptionsBag options )
        {
            var page = PageCache.Get( options.PageGuid );
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            if ( page == null )
            {
                return NotFound();
            }

            var isAuthorized = page.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) || grant?.IsAccessGranted( page, Security.Authorization.VIEW ) == true;

            if ( !isAuthorized )
            {
                return Unauthorized();
            }

            var routes = page.PageRoutes
                .Select( r => new ListItemBag
                {
                    Text = r.Route,
                    Value = r.Guid.ToString()
                } )
                .ToList();

            return Ok( routes );
        }

        #endregion

        #region Page Nav Buttons

        /// <summary>
        /// Gets the tree list of pages
        /// </summary>
        /// <param name="options">The options that describe which pages to retrieve.</param>
        /// <returns>A collection of <see cref="ListItemBag"/> objects that represent the links.</returns>
        [HttpPost]
        [Route( "PageNavButtonsGetLinks" )]
        [Authenticate]
        [Secured( Security.Authorization.EXECUTE_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [Rock.SystemGuid.RestActionGuid( "49F4C35C-5528-44F3-9057-DCD3C387C8A5" )]
        public IActionResult PageNavButtonsGetLinks( [FromBody] PageNavButtonsGetLinksOptionsBag options )
        {
            if ( options.RootPageGuid == null || options.RootPageGuid.IsEmpty() )
            {
                return BadRequest( "Please provide a valid Root Page Guid." );
            }

            Person currentPerson = RockRequestContext.CurrentPerson;
            PageCache rootPage = PageCache.Get( options.RootPageGuid );
            List<ListItemBag> linkList = new List<ListItemBag>();

            if ( rootPage == null )
            {
                return BadRequest( "Root Page Does Not Exist" );
            }

            foreach ( PageCache page in GetPageNavButtonsChildPages( rootPage, currentPerson ) )
            {
                // href
                var pageReference = new PageReference( page.Id );
                if ( options.Parameters != null )
                {
                    pageReference.Parameters = options.Parameters;
                }

                if ( options.QueryString != null )
                {
                    var nvcQueryString = new NameValueCollection();

                    foreach ( var kvp in options.QueryString )
                    {
                        nvcQueryString.Add( kvp.Key.ToString(), kvp.Value.ToString() );
                    }

                    pageReference.QueryString = nvcQueryString;
                }

                var item = new ListItemBag
                {
                    Value = pageReference.BuildUrl(),
                    Text = page.PageTitle,
                };

                // class
                if ( page.Guid.Equals( options.CurrentPageGuid ) )
                {
                    item.Category = "active";
                }

                linkList.Add( item );
            }

            return Ok( linkList );
        }

        /// <summary>
        /// Gets the child pages of the given root.
        /// </summary>
        /// <param name="rootPage">The root page.</param>
        /// <param name="currentPerson">The current person.</param>
        private List<PageCache> GetPageNavButtonsChildPages( PageCache rootPage, Person currentPerson )
        {
            var pages = new List<PageCache>();

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                foreach ( PageCache page in rootPage.GetPages( rockContext ) )
                {
                    // IsAuthorized() knows how to handle a null person argument.
                    if ( page.DisplayInNavWhen == DisplayInNavWhen.WhenAllowed && !page.IsAuthorized( Security.Authorization.VIEW, currentPerson ) )
                    {
                        continue;
                    }

                    if ( page.DisplayInNavWhen == DisplayInNavWhen.Never )
                    {
                        continue;
                    }

                    pages.Add( page );
                }
            }

            return pages;
        }

        #endregion

        #region Person Link

        /// <summary>
        /// Gets the popup HTML for the selected person.
        /// </summary>
        /// <param name="options">The data needed to get the person's popup HTML.</param>
        /// <returns>A string containing the popup markups.</returns>
        [HttpPost]
        [Route( "PersonLinkGetPopupHtml" )]
        [Authenticate]
        [Secured( Security.Authorization.EXECUTE_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( string ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "39f44203-9944-4dbd-87ca-d23657e0daa5" )]
        public IActionResult PersonLinkGetPopupHtml( [FromBody] PersonLinkGetPopupHtmlOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var result = "No Details Available";
                var html = new StringBuilder();
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                // Create new service (need ProxyServiceEnabled)
                var person = new PersonService( rockContext ).Queryable( "ConnectionStatusValue, PhoneNumbers" )
                    .Where( p => p.Id == options.PersonId )
                    .FirstOrDefault();

                if ( person != null )
                {
                    // If the entity can be secured, ensure the person has access to it.
                    if ( person is ISecured securedEntity )
                    {
                        var isAuthorized = securedEntity.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson )
                            || grant?.IsAccessGranted( person, Security.Authorization.VIEW ) == true;

                        if ( !isAuthorized )
                        {
                            return Unauthorized();
                        }
                    }

                    /*
                        10/19/2026 - MSE

                        The person link control renders this popup with v-html, so the person and
                        spouse names are encoded before they are placed in the markup.

                        Reason: Stored names must not render as HTML.
                    */
                    var appPath = RockRequestContext.ResolveRockUrl( "~" );
                    html.AppendFormat(
                        "<header>{0} <h3>{1}<small>{2}</small></h3></header>",
                        Person.GetPersonPhotoImageTag( person, 65, 65 ),
                        person.FullName.EncodeHtml(),
                        person.ConnectionStatusValue != null ? person.ConnectionStatusValue.Value : string.Empty );

                    html.Append( "<div class='body'>" );

                    var spouse = person.GetSpouse( rockContext );
                    if ( spouse != null )
                    {
                        html.AppendFormat(
                            "<div><strong>Spouse</strong> {0}</div>",
                            ( spouse.LastName == person.LastName ? spouse.FirstName : spouse.FullName ).EncodeHtml() );
                    }

                    int? age = person.Age;
                    if ( age.HasValue )
                    {
                        html.AppendFormat( "<div><strong>Age</strong> {0}</div>", age );
                    }

                    if ( !string.IsNullOrWhiteSpace( person.Email ) )
                    {
                        html.AppendFormat( "<div style='text-overflow: ellipsis; white-space: nowrap; overflow:hidden; width: 245px;'><strong>Email</strong> {0}</div>", person.GetEmailTag( RockRequestContext.ResolveRockUrl( "~/" ) ) );
                    }

                    foreach ( var phoneNumber in person.PhoneNumbers.Where( n => n.IsUnlisted == false && n.NumberTypeValueId.HasValue ).OrderBy( n => n.NumberTypeValue.Order ) )
                    {
                        html.AppendFormat( "<div><strong>{0}</strong> {1}</div>", phoneNumber.NumberTypeValue.Value, phoneNumber.ToString() );
                    }

                    html.Append( "</div>" );

                    result = html.ToString();
                }

                return Ok( result );
            }
        }

        #endregion

        #region Person Picker

#if REVIEW_NETFRAMEWORK
        // This depends on the v1 API controller code.

        /// <summary>
        /// Searches for people that match the given search options and returns
        /// those matches.
        /// </summary>
        /// <param name="options">The options that describe how the search should be performed.</param>
        /// <returns>A collection of <see cref="PersonSearchResult"/> objects.</returns>
        [HttpPost]
        [Route( "PersonPickerSearch" )]
        [Authenticate]
        [Secured( Security.Authorization.EXECUTE_READ )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( PersonSearchResult ) )]
        [Rock.SystemGuid.RestActionGuid( "1947578D-B28F-4956-8666-DCC8C0F2B945" )]
        public IActionResult PersonPickerSearch( [FromBody] PersonPickerSearchOptionsBag options )
        {
            var rockContext = RockApp.Current.CreateRockContext();

            // Chain to the v1 controller.
            var results = Rock.Rest.Controllers.PeopleController.SearchForPeople( rockContext, options.Name, options.Address, options.Phone, options.Email, options.IncludeDetails, options.IncludeBusinesses, options.IncludeDeceased, false );

            return Ok( results.ToList() );
        }
#endif

        #endregion

        #region Phone Number Box

        /// <summary>
        /// Get the phone number configuration related to country codes and number formats
        /// </summary>
        /// <returns>The configurations in the form of <see cref="ViewModels.Rest.Controls.PhoneNumberBoxGetConfigurationResultsBag"/>.</returns>
        [HttpPost]
        [Route( "PhoneNumberBoxGetConfiguration" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( PhoneNumberBoxGetConfigurationResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "2f15c4a2-92c7-4bd3-bf48-7eb11a644142" )]
        public IActionResult PhoneNumberBoxGetConfiguration( [FromBody] PhoneNumberBoxGetConfigurationOptionsBag options )
        {
            var countryCodeRules = new Dictionary<string, List<PhoneNumberCountryCodeRulesConfigurationBag>>();
            var definedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.COMMUNICATION_PHONE_COUNTRY_CODE.AsGuid() );
            string defaultCountryCode = null;
            var countryCodes = new List<string>();

            if ( definedType != null )
            {
                var definedValues = definedType.DefinedValues;

                foreach ( var countryCode in definedValues.Where( v => v.IsActive ).OrderBy( v => v.Order ).Select( v => v.Value ).Distinct() )
                {
                    var rules = new List<PhoneNumberCountryCodeRulesConfigurationBag>();

                    if ( defaultCountryCode == null )
                    {
                        defaultCountryCode = countryCode;
                    }

                    foreach ( var definedValue in definedValues.Where( v => v.Value == countryCode ).OrderBy( v => v.Order ) )
                    {
                        string match = definedValue.GetAttributeValue( "MatchRegEx" );
                        string replace = definedValue.GetAttributeValue( "FormatRegEx" );
                        if ( !string.IsNullOrWhiteSpace( match ) && !string.IsNullOrWhiteSpace( replace ) )
                        {
                            rules.Add( new PhoneNumberCountryCodeRulesConfigurationBag { Match = match, Format = replace } );
                        }
                    }

                    countryCodeRules.Add( countryCode, rules );
                    countryCodes.Add( countryCode );
                }
            }

            if ( options?.ShowSmsOptIn ?? false )
            {
                return Ok( new PhoneNumberBoxGetConfigurationResultsBag
                {
                    Rules = countryCodeRules,
                    DefaultCountryCode = defaultCountryCode,
                    CountryCodes = countryCodes,
                    SmsOptInText = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.SMS_OPT_IN_MESSAGE_LABEL )
                } );
            }

            return Ok( new PhoneNumberBoxGetConfigurationResultsBag
            {
                Rules = countryCodeRules,
                CountryCodes = countryCodes,
                DefaultCountryCode = defaultCountryCode
            } );
        }

        #endregion

        #region Race Picker

        /// <summary>
        /// Gets the races that can be displayed in the race picker.
        /// </summary>
        /// <returns>A object that represents the races and the label for the control.</returns>
        [HttpPost]
        [Route( "RacePickerGetRaces" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( RacePickerGetRacesResultsBag ) )]
        [Rock.SystemGuid.RestActionGuid( "126eec10-7a19-49af-9646-909bd92ea516" )]
        public IActionResult RacePickerGetRaces()
        {
            var races = DefinedTypeCache.Get( SystemGuid.DefinedType.PERSON_RACE ).DefinedValues
                .Select( e => new ListItemBag { Text = e.Value, Value = e.Guid.ToString() } )
                .ToList();

            return Ok( new RacePickerGetRacesResultsBag
            {
                Races = races,
                Label = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.PERSON_RACE_LABEL )
            } );
        }

        #endregion

        #region Registration Instance Picker

        /// <summary>
        /// Gets the instances that can be displayed in the registration instance picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the registration instances for the control.</returns>
        [HttpPost]
        [Route( "RegistrationInstancePickerGetRegistrationInstances" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "26ecd3a7-9c55-4052-afc9-b59e84ab890b" )]
        public IActionResult RegistrationInstancePickerGetRegistrationInstances( [FromBody] RegistrationInstancePickerGetRegistrationInstancesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var registrationInstanceService = new Rock.Model.RegistrationInstanceService( RockApp.Current.CreateRockContext() );
                var registrationInstances = registrationInstanceService.Queryable()
                    .Where( ri => ri.RegistrationTemplate.Guid == options.RegistrationTemplateGuid && ri.IsActive )
                    .OrderBy( ri => ri.Name )
                    .ToList()
                    .Where( ri => ri.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                    .Select( ri => new ListItemBag { Text = ri.Name, Value = ri.Guid.ToString() } )
                    .ToList();

                return Ok( registrationInstances );
            }
        }

        /// <summary>
        /// Gets the registration template that the given instance uses.
        /// </summary>
        /// <returns>A <see cref="ListItemBag"/> object that represents the registration template.</returns>
        [HttpPost]
        [Route( "RegistrationInstancePickerGetRegistrationTemplateForInstance" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "acbccf4f-54d6-4c7c-8201-07fdefe87352" )]
        public IActionResult RegistrationInstancePickerGetRegistrationTemplateForInstance( [FromBody] RegistrationInstancePickerGetRegistrationTemplateForInstanceOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var registrationInstance = new Rock.Model.RegistrationInstanceService( rockContext ).Get( options.RegistrationInstanceGuid );
                if ( registrationInstance == null || !registrationInstance.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return NotFound();
                }

                return Ok( new ListItemBag { Text = registrationInstance.RegistrationTemplate.Name, Value = registrationInstance.RegistrationTemplate.Guid.ToString() } );
            }
        }

        #endregion

        #region Registration Template Picker

        /// <summary>
        /// Gets the registration templates and their categories that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which registration templates to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of registration templates.</returns>
        [HttpPost]
        [Route( "RegistrationTemplatePickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "41eac873-20f3-4456-9fb4-746a1363807e" )]
        public IActionResult RegistrationTemplatePickerGetChildren( [FromBody] RegistrationTemplatePickerGetChildrenOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var selectedRegistrationTemplateGuids = options.ExpandToValues?.AsGuidList();
                var expandToCategoryGuids = selectedRegistrationTemplateGuids?.Any() == true
                    ? GetExpandToCategoryGuids(
                        new RegistrationTemplateService( rockContext )
                            .Queryable()
                            .AsNoTracking()
                            .Where( mt => selectedRegistrationTemplateGuids.Contains( mt.Guid ) )
                            .ToList()
                            .Select( mt => mt as ICategorized )
                    )
                    : null;

                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var queryOptions = new CategoryItemTreeOptions
                {
                    ParentGuid = options.ParentGuid,
                    GetCategorizedItems = options.ParentGuid.HasValue,
                    EntityTypeGuid = EntityTypeCache.Get<RegistrationTemplate>().Guid,
                    IncludeUnnamedEntityItems = false,
                    IncludeCategoriesWithoutChildren = false,
                    DefaultIconCssClass = "ti ti-list-numbers",
                    LazyLoad = true,
                    SecurityGrant = grant,
                    ExpandToCategoryGuids = expandToCategoryGuids
                };

                var items = clientService.GetCategorizedTreeItems( queryOptions );

                return Ok( items );
            }
        }

        #endregion

        #region Reminder Button

        /// <summary>
        /// Gets the data needed for the initial state of the Reminder modal.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A Bag of data useful to initialize the Reminder Button.</returns>
        [HttpPost]
        [Route( "ReminderButtonGetReminders" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ReminderButtonGetRemindersResultsBag ) )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "4D015951-9B44-4E70-99AD-8D52728ADF3E" )]
        public IActionResult ReminderButtonGetReminders( [FromBody] ReminderButtonGetRemindersOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var currentPerson = GetPerson();
                var currentPersonId = currentPerson?.Id;

                if ( currentPersonId == null || options.EntityTypeGuid.IsEmpty() || options.EntityGuid.IsEmpty() )
                {
                    return BadRequest();
                }

                var entityType = EntityTypeCache.Get( options.EntityTypeGuid );

                if ( entityType == null )
                {
                    return BadRequest();
                }

                var contextEntity = Rock.Reflection.GetIEntityForEntityType( entityType.GetEntityType(), options.EntityGuid );

                if ( contextEntity == null )
                {
                    return BadRequest();
                }

                /*
                    11/16/2026 - MSE

                    The response includes the entity's display name, so a caller must be able
                    to view the entity. Entities without record security (such as person
                    aliases) are not checked here, as before.

                    Reason: Do not return the name of a record the caller cannot view.
                */
                if ( contextEntity is ISecured secured && !secured.IsAuthorized( Authorization.VIEW, currentPerson ) )
                {
                    return Unauthorized();
                }

                var reminderViewModels = ReminderButtonGetReminders( options.EntityTypeGuid, options.EntityGuid, rockContext );

                // Load reminder types for this context entity.
                var reminderTypeService = new ReminderTypeService( rockContext );
                var reminderTypes = reminderTypeService.GetReminderTypesForEntityType( contextEntity.TypeId, currentPerson ).ToListItemBagList();

                var entityTypeName = EntityTypeCache.Get( contextEntity.TypeId ).FriendlyName;
                if ( contextEntity.TypeId == EntityTypeCache.GetId<PersonAlias>() )
                {
                    // Show "Person" instead of "Person Alias".
                    entityTypeName = EntityTypeCache.Get<Person>().FriendlyName;
                }

                var viewUrl = "";
                var editUrl = "";

                var pageReference = new PageReference( options.ViewRemindersPage.ToStringSafe() );
                if ( pageReference.PageId > 0 )
                {
                    viewUrl = pageReference.BuildUrl();
                }

                pageReference = new PageReference( options.EditReminderPage.ToStringSafe() );
                if ( pageReference.PageId > 0 )
                {
                    editUrl = pageReference.BuildUrl();
                }


                return Ok( new ReminderButtonGetRemindersResultsBag
                {
                    Reminders = reminderViewModels,
                    EntityName = contextEntity.ToString(),
                    EntityTypeName = entityTypeName,
                    ReminderTypes = reminderTypes,
                    ViewUrl = viewUrl,
                    EditUrl = editUrl,
                } );
            }
        }

        /// <summary>
        /// Add a new reminder.
        /// </summary>
        /// <param name="options">The data for the reminder to save.</param>
        /// <returns>The status of the insertion: successful or failed.</returns>
        [HttpPost]
        [Route( "ReminderButtonAddReminder" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "A 200 response indicates the reminder was added." )]
        [ProducesResponse( HttpStatusCode.BadRequest )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "58DC4454-ED33-4871-9BD1-2AC9118340E2" )]
        public IActionResult ReminderButtonAddReminder( [FromBody] ReminderButtonAddReminderOptionsBag options )
        {
            /*
                11/16/2026 - MSE

                The reminder button is only shown to signed in people, and a reminder is
                always owned by a person. Without this check an anonymous caller could create
                reminders assigned to any person whose Guid they hold.

                Reason: Adding a reminder requires a signed in person.
            */
            if ( RockRequestContext.CurrentPerson == null )
            {
                return Unauthorized();
            }

            if ( options.EntityTypeGuid.IsEmpty() || options.EntityGuid.IsEmpty() || options.ReminderTypeGuid.IsEmpty() )
            {
                return BadRequest();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityType = EntityTypeCache.Get( options.EntityTypeGuid );

                if ( entityType == null )
                {
                    return BadRequest();
                }

                var contextEntity = Rock.Reflection.GetIEntityForEntityType( entityType.GetEntityType(), options.EntityGuid );

                var reminderTypeService = new ReminderTypeService( RockApp.Current.CreateRockContext() );
                var reminderType = reminderTypeService.Get( options.ReminderTypeGuid );

                if ( reminderType == null )
                {
                    return BadRequest();
                }

                if ( !reminderType.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return Unauthorized();
                }

                if ( contextEntity == null )
                {
                    return BadRequest();
                }

                /*
                    11/16/2026 - MSE

                    A reminder type only applies to its own entity type, the same rule
                    ReminderButtonGetReminders uses when it lists the types for the entity, and
                    the caller must be able to view the entity the reminder is about.

                    Reason: Do not add reminders to records the caller cannot view.
                */
                if ( reminderType.EntityTypeId != contextEntity.TypeId )
                {
                    return BadRequest();
                }

                if ( contextEntity is ISecured secured && !secured.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    return Unauthorized();
                }

                var reminder = new Reminder
                {
                    EntityId = contextEntity.Id,
                    ReminderTypeId = reminderType.Id,
                    ReminderDate = DateTime.Parse( options.ReminderDate ),
                    Note = options.Note,
                    IsComplete = false,
                    RenewPeriodDays = options.RenewPeriodDays,
                    RenewMaxCount = options.RenewMaxCount,
                    RenewCurrentCount = 0
                };

                var person = GetPerson();
                PersonAlias personAlias = null;

                if ( !options.AssignedToGuid.IsEmpty() )
                {
                    person = new PersonService( rockContext ).Get( options.AssignedToGuid );
                }
                // Person might not be found because the given Guid might be a PersonAlias Guid
                if ( person == null && !options.AssignedToGuid.IsEmpty() )
                {
                    personAlias = new PersonAliasService( rockContext ).Get( options.AssignedToGuid );
                }

                // An unknown assignee Guid matches neither a person nor an alias.
                if ( personAlias == null && person?.PrimaryAliasId == null )
                {
                    return BadRequest();
                }

                if ( personAlias != null )
                {
                    reminder.PersonAliasId = personAlias.Id;
                }
                else
                {
                    reminder.PersonAliasId = person.PrimaryAliasId.Value;
                }

                var reminderService = new ReminderService( rockContext );
                reminderService.Add( reminder );
                rockContext.SaveChanges();

                return Ok( "ok" );
            }

        }

        /// <summary>
        /// Mark a reminder as complete.
        /// </summary>
        /// <param name="options">The data to determine which reminder to mark complete.</param>
        /// <returns>The list of reminders.</returns>
        [HttpPost]
        [Route( "ReminderButtonCompleteReminder" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ReminderButtonGetRemindersReminderBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "D0720DE1-8417-4E01-8163-A17AB5D7F0BF" )]
        public IActionResult ReminderButtonCompleteReminder( [FromBody] ReminderButtonReminderActionOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var reminderService = new ReminderService( rockContext );
                var reminder = reminderService.GetInclude( options.ReminderGuid, r => r.PersonAlias );

                if ( reminder.PersonAlias.PersonId != RockRequestContext.CurrentPerson?.Id )
                {
                    return Unauthorized();
                }

                reminder.CompleteReminder();
                rockContext.SaveChanges();

                var reminders = ReminderButtonGetReminders( options.EntityTypeGuid, options.EntityGuid, rockContext );

                return Ok( reminders );
            }
        }

        /// <summary>
        /// Delete a reminder.
        /// </summary>
        /// <param name="options">The data to determine which reminder to delete.</param>
        /// <returns>The list of reminders.</returns>
        [HttpPost]
        [Route( "ReminderButtonDeleteReminder" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ReminderButtonGetRemindersReminderBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "52CF7D4D-E604-4B2E-B64E-DE865E2E0DF9" )]
        public IActionResult ReminderButtonDeleteReminder( [FromBody] ReminderButtonReminderActionOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var reminderService = new ReminderService( rockContext );
                var reminder = reminderService.GetInclude( options.ReminderGuid, r => r.PersonAlias );

                if ( reminder.PersonAlias.PersonId != RockRequestContext.CurrentPerson?.Id )
                {
                    return Unauthorized();
                }

                reminderService.Delete( reminder );
                rockContext.SaveChanges();

                var reminders = ReminderButtonGetReminders( options.EntityTypeGuid, options.EntityGuid, rockContext );

                return Ok( reminders );
            }
        }

        /// <summary>
        /// Cancel the reoccurance of a reminder.
        /// </summary>
        /// <param name="options">The data to determine which reminder to cancel.</param>
        /// <returns>The list of reminders.</returns>
        [HttpPost]
        [Route( "ReminderButtonCancelReminder" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ReminderButtonGetRemindersReminderBag> ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [Rock.SystemGuid.RestActionGuid( "2B3F7D40-2AD2-432E-8B77-C9F40AC45D2D" )]
        public IActionResult ReminderButtonCancelReminder( [FromBody] ReminderButtonReminderActionOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var reminderService = new ReminderService( rockContext );
                var reminder = reminderService.GetInclude( options.ReminderGuid, r => r.PersonAlias );

                if ( reminder.PersonAlias.PersonId != RockRequestContext.CurrentPerson?.Id )
                {
                    return Unauthorized();
                }

                reminder.CancelReoccurrence();
                rockContext.SaveChanges();

                var reminders = ReminderButtonGetReminders( options.EntityTypeGuid, options.EntityGuid, rockContext );

                return Ok( reminders );
            }
        }

        /// <summary>
        /// Fetch a list of the current person's 3 most pressing reminders for the given entity.
        /// </summary>
        /// <param name="entityTypeGuid"></param>
        /// <param name="entityGuid"></param>
        /// <param name="rockContext"></param>
        /// <returns>A List of <see cref="ReminderButtonGetRemindersReminderBag"/> objects that represent the reminders.</returns>
        private List<ReminderButtonGetRemindersReminderBag> ReminderButtonGetReminders( Guid entityTypeGuid, Guid entityGuid, RockContext rockContext )
        {
            var reminderViewModels = new List<ReminderButtonGetRemindersReminderBag>();
            var currentPerson = GetPerson();
            var currentPersonId = currentPerson?.Id;

            var entityType = EntityTypeCache.Get( entityTypeGuid );
            var contextEntity = Rock.Reflection.GetIEntityForEntityType( entityType.GetEntityType(), entityGuid );

            var reminderService = new ReminderService( rockContext );

            if ( contextEntity is PersonAlias personAlias )
            {
                var personAliasService = new PersonAliasService( rockContext );
                var personAliasIds = personAlias.Person.Aliases.Select( a => a.Id ).ToList();

                var reminders = reminderService
                    .GetReminders( currentPersonId.Value, contextEntity.TypeId, null, null )
                    .Where( r => personAliasIds.Contains( r.EntityId ) && !r.IsComplete && r.ReminderDate < RockDateTime.Now ) // only get active reminders for this person.
                    .OrderByDescending( r => r.ReminderDate )
                    .Take( 3 ); // We're only interested in two reminders plus one more just to determine if there are more than 2.

                foreach ( var reminder in reminders.ToList() )
                {
                    reminderViewModels.Add( new ReminderButtonGetRemindersReminderBag
                    {
                        Guid = reminder.Guid,
                        Id = reminder.Id,
                        ReminderDate = reminder.ReminderDate.ToShortDateString(),
                        HighlightColor = reminder.ReminderType.HighlightColor,
                        ReminderTypeName = reminder.ReminderType.Name,
                        Note = reminder.Note,
                        IsRenewing = reminder.IsRenewing
                    } );
                }
            }
            else
            {
                var entityTypeService = new EntityTypeService( rockContext );
                var reminders = reminderService
                    .GetReminders( currentPersonId.Value, contextEntity.TypeId, contextEntity.Id, null )
                    .Where( r => !r.IsComplete && r.ReminderDate < RockDateTime.Now ) // only get active reminders.
                    .OrderByDescending( r => r.ReminderDate )
                    .Take( 3 ); // We're only interested in two reminders plus one more just to determine if there are more than 2.

                foreach ( var reminder in reminders.ToList() )
                {
                    reminderViewModels.Add( new ReminderButtonGetRemindersReminderBag
                    {
                        Guid = reminder.Guid,
                        Id = reminder.Id,
                        ReminderDate = reminder.ReminderDate.ToShortDateString(),
                        HighlightColor = reminder.ReminderType.HighlightColor,
                        ReminderTypeName = reminder.ReminderType.Name,
                        Note = reminder.Note,
                        IsRenewing = reminder.IsRenewing
                    } );
                }
            }

            return reminderViewModels;
        }

        #endregion

        #region Reminder Type Picker

        /// <summary>
        /// Gets the reminder types that can be displayed in the reminder type picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the reminder types.</returns>
        [HttpPost]
        [Route( "ReminderTypePickerGetReminderTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "c1c338d2-6364-4217-81ec-7fc34e9218b6" )]
        public IActionResult ReminderTypePickerGetReminderTypes( [FromBody] ReminderTypePickerGetReminderTypesOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var reminderTypesQuery = new ReminderTypeService( rockContext ).Queryable();

                if ( options.EntityTypeGuid != null )
                {
                    reminderTypesQuery = reminderTypesQuery.Where( t => t.EntityType.Guid == options.EntityTypeGuid );
                }

                var orderedReminderTypes = reminderTypesQuery
                    .OrderBy( t => t.EntityType.FriendlyName )
                    .ThenBy( t => t.Name )
                    .ToList()
                    .Where( t => t.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                        || grant?.IsAccessGranted( t, Authorization.VIEW ) == true )
                    .Select( t => new ListItemBag
                    {
                        Value = t.Guid.ToString(),
                        Text = t.EntityType.FriendlyName + " - " + t.Name
                    } )
                    .ToList();

                return Ok( orderedReminderTypes );
            }
        }

        #endregion

        #region Remote Auths Picker

        /// <summary>
        /// Gets the remote auths that can be displayed in the remote auths picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the remote auths.</returns>
        [HttpPost]
        [Route( "RemoteAuthsPickerGetRemoteAuths" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "844D17E3-45FF-4A63-8BC7-32956A11CC94" )]
        public IActionResult RemoteAuthsPickerGetRemoteAuths()
        {
            var items = new List<ListItemBag>();

            foreach ( var serviceEntry in AuthenticationContainer.Instance.Components )
            {
                var component = serviceEntry.Value.Value;

                if ( component.IsActive && component.RequiresRemoteAuthentication )
                {
                    var entityType = EntityTypeCache.Get( component.GetType() );
                    if ( entityType != null )
                    {
                        items.Add( new ListItemBag { Text = entityType.FriendlyName, Value = entityType.Guid.ToString() } );
                    }
                }
            }

            return Ok( items );
        }

        #endregion

        #region Report Picker

        /// <summary>
        /// Gets the reports and their categories that match the options sent in the request body.
        /// </summary>
        /// <remarks>
        /// This endpoint returns items formatted for use in a tree view control.
        /// </remarks>
        /// <param name="options">The options that describe which reports to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of reports.</returns>
        [HttpPost]
        [Route( "ReportPickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "59545f7f-a27b-497c-8376-c85dfc360c11" )]
        public IActionResult ReportPickerGetChildren( [FromBody] ReportPickerGetChildrenOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var selectedReportGuids = options.ExpandToValues?.AsGuidList();
                var expandToCategoryGuids = selectedReportGuids?.Any() == true
                    ? GetExpandToCategoryGuids(
                        new ReportService( rockContext )
                            .Queryable()
                            .AsNoTracking()
                            .Where( mt => selectedReportGuids.Contains( mt.Guid ) )
                            .ToList()
                            .Select( mt => mt as ICategorized )
                    )
                    : null;

                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var queryOptions = new CategoryItemTreeOptions
                {
                    ParentGuid = options.ParentGuid,
                    GetCategorizedItems = options.ParentGuid.HasValue,
                    EntityTypeGuid = EntityTypeCache.Get<Report>().Guid,
                    IncludeUnnamedEntityItems = false,
                    IncludeCategoriesWithoutChildren = false,
                    IncludeCategoryGuids = options.IncludeCategoryGuids == null || options.IncludeCategoryGuids.Count == 0 ? null : options.IncludeCategoryGuids,
                    ItemFilterPropertyName = options.EntityTypeGuid.HasValue ? "EntityTypeId" : null,
                    ItemFilterPropertyValue = options.EntityTypeGuid.HasValue ? EntityTypeCache.Get( options.EntityTypeGuid.Value ).Id.ToString() : "",
                    DefaultIconCssClass = "ti ti-list-numbers",
                    LazyLoad = true,
                    SecurityGrant = grant,
                    ExpandToCategoryGuids = expandToCategoryGuids
                };

                var items = clientService.GetCategorizedTreeItems( queryOptions );

                return Ok( items );
            }
        }

        #endregion

        #region Save Financial Account Form

        /// <summary>
        /// Saves the financial account.
        /// </summary>
        /// <param name="options">The options that describe what account should be saved.</param>
        /// <returns>An object that represents the result of the operation.</returns>
        [HttpPost]
        [Route( "SaveFinancialAccountFormSaveAccount" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( SaveFinancialAccountFormSaveAccountResultBag ) )]
        [Rock.SystemGuid.RestActionGuid( "544B6302-A9E0-430E-A1C1-7BCBC4A6230C" )]
        public SaveFinancialAccountFormSaveAccountResultBag SaveFinancialAccountFormSaveAccount( [FromBody] SaveFinancialAccountFormSaveAccountOptionsBag options )
        {
            // Validate the arguments
            if ( options?.TransactionCode.IsNullOrWhiteSpace() != false )
            {
                return new SaveFinancialAccountFormSaveAccountResultBag
                {
                    Title = "Sorry",
                    Detail = "The account information cannot be saved as there's not a valid transaction code to reference",
                    IsSuccess = false
                };
            }

            if ( options.SavedAccountName.IsNullOrWhiteSpace() )
            {
                return new SaveFinancialAccountFormSaveAccountResultBag
                {
                    Title = "Missing Account Name",
                    Detail = "Please enter a name to use for this account",
                    IsSuccess = false
                };
            }

            // The account can only be saved for the transaction that the
            // security grant was issued for.
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
            var saveAccess = new Rock.Security.SecurityGrantRules.SaveFinancialAccountSecurityGrantRule.SaveFinancialAccountAccess( options.GatewayGuid, options.TransactionCode, options.GatewayPersonIdentifier, options.ScheduledTransactionGuid );

            if ( grant?.IsAccessGranted( saveAccess, Security.Authorization.EDIT ) != true )
            {
                return new SaveFinancialAccountFormSaveAccountResultBag
                {
                    Title = "Invalid Transaction",
                    Detail = "Sorry, the account information cannot be saved as there's not a valid transaction to reference",
                    IsSuccess = false
                };
            }

            var currentPerson = GetPerson();
            var isAnonymous = currentPerson == null;

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( isAnonymous )
                {
                    /*
                        06/16/26 - JMH

                        Saving anonymously creates a Database (username/password) login. If Database
                        authentication is not active, that login can never be used to sign in, so refuse
                        rather than create an orphaned, unusable credential. The Registration Entry UI
                        hides this case; this enforces it for callers that bypass the UI.

                        Reason: Prevent unusable Database logins on Passwordless-only sites.
                    */
                    if ( AuthenticationContainer.GetComponent( SystemGuid.EntityType.AUTHENTICATION_DATABASE )?.IsActive != true )
                    {
                        return new SaveFinancialAccountFormSaveAccountResultBag
                        {
                            Title = "Cannot Save Account",
                            Detail = "Saving a payment method requires an account login, which is not available on this site.",
                            IsSuccess = false
                        };
                    }

                    if ( options.Username.IsNullOrWhiteSpace() || options.Password.IsNullOrWhiteSpace() )
                    {
                        return new SaveFinancialAccountFormSaveAccountResultBag
                        {
                            Title = "Missing Information",
                            Detail = "A username and password are required when saving an account",
                            IsSuccess = false
                        };
                    }

                    var userLoginService = new UserLoginService( rockContext );

                    if ( userLoginService.GetByUserName( options.Username ) != null )
                    {
                        return new SaveFinancialAccountFormSaveAccountResultBag
                        {
                            Title = "Invalid Username",
                            Detail = "The selected Username is already being used. Please select a different Username",
                            IsSuccess = false
                        };
                    }

                    if ( !UserLoginService.IsPasswordValid( options.Password ) )
                    {
                        return new SaveFinancialAccountFormSaveAccountResultBag
                        {
                            Title = "Invalid Password",
                            Detail = UserLoginService.FriendlyPasswordRules(),
                            IsSuccess = false
                        };
                    }
                }

                // Load the gateway from the database
                var financialGatewayService = new FinancialGatewayService( rockContext );
                var financialGateway = financialGatewayService.Get( options.GatewayGuid );
                var gateway = financialGateway?.GetGatewayComponent();

                if ( gateway is null )
                {
                    return new SaveFinancialAccountFormSaveAccountResultBag
                    {
                        Title = "Invalid Gateway",
                        Detail = "Sorry, the financial gateway information is not valid.",
                        IsSuccess = false
                    };
                }

                // A scheduled gift has no completed one-time transaction yet, so resolve the scheduled
                // transaction it created instead.
                PersonAlias transactionPersonAlias;
                FinancialPaymentDetail paymentDetail;

                if ( options.ScheduledTransactionGuid.HasValue )
                {
                    var scheduledTransaction = new FinancialScheduledTransactionService( rockContext ).Get( options.ScheduledTransactionGuid.Value );
                    transactionPersonAlias = scheduledTransaction?.AuthorizedPersonAlias;
                    paymentDetail = scheduledTransaction?.FinancialPaymentDetail;
                }
                else
                {
                    var transaction = new FinancialTransactionService( rockContext ).GetByTransactionCode( financialGateway.Id, options.TransactionCode );
                    transactionPersonAlias = transaction?.AuthorizedPersonAlias;
                    paymentDetail = transaction?.FinancialPaymentDetail;
                }

                var transactionPerson = transactionPersonAlias?.Person;

                if ( transactionPerson is null || paymentDetail is null )
                {
                    return new SaveFinancialAccountFormSaveAccountResultBag
                    {
                        Title = "Invalid Transaction",
                        Detail = "Sorry, the account information cannot be saved as there's not a valid transaction to reference",
                        IsSuccess = false
                    };
                }

                // Only one saved account can be created from a transaction.
                var financialPersonSavedAccountService = new FinancialPersonSavedAccountService( rockContext );

                if ( financialPersonSavedAccountService.Queryable().Any( a => a.FinancialGatewayId == financialGateway.Id && a.TransactionCode == options.TransactionCode ) )
                {
                    return new SaveFinancialAccountFormSaveAccountResultBag
                    {
                        Title = "Account Already Saved",
                        Detail = "The account information for this transaction has already been saved",
                        IsSuccess = false
                    };
                }

                // Create the login if needed
                if ( isAnonymous )
                {
                    var user = UserLoginService.Create(
                        rockContext,
                        transactionPerson,
                        AuthenticationServiceType.Internal,
                        EntityTypeCache.Get( SystemGuid.EntityType.AUTHENTICATION_DATABASE.AsGuid() ).Id,
                        options.Username,
                        options.Password,
                        false );

                    var mergeFields = Lava.LavaHelper.GetCommonMergeFields( null, currentPerson );
                    mergeFields.Add( "ConfirmAccountUrl", $"{RockRequestContext.RootUrlPath}/ConfirmAccount" );
                    mergeFields.Add( "Person", transactionPerson );
                    mergeFields.Add( "User", user );

                    // Use the caller-supplied confirmation system communication when one is given; otherwise
                    // fall back to the built-in Confirm Account communication.
                    var confirmAccountTemplateGuid = options.ConfirmationEmailTemplateGuid.HasValue && options.ConfirmationEmailTemplateGuid.Value != Guid.Empty
                        ? options.ConfirmationEmailTemplateGuid.Value
                        : SystemGuid.SystemCommunication.SECURITY_CONFIRM_ACCOUNT.AsGuid();

                    var emailMessage = new RockEmailMessage( confirmAccountTemplateGuid );
                    emailMessage.AddRecipient( new RockEmailMessageRecipient( transactionPerson, mergeFields ) );

                    // AppRoot and ThemeRoot are intentionally left unset: this shared endpoint has no page or site
                    // theme context to resolve ~/ and ~~/, and the default Confirm Account communication does not
                    // reference theme-relative assets. They must not be accepted from the caller either, since a
                    // client-supplied root URL could redirect the outbound email's asset and link URLs to an
                    // attacker-controlled domain.
                    //emailMessage.AppRoot = ResolveRockUrl( "~/" );
                    //emailMessage.ThemeRoot = ResolveRockUrl( "~~/" );

                    emailMessage.CreateCommunicationRecord = false;
                    emailMessage.Send();
                }

                var savedAccount = new FinancialPersonSavedAccount
                {
                    PersonAliasId = transactionPersonAlias.Id,
                    ReferenceNumber = options.TransactionCode,
                    GatewayPersonIdentifier = options.GatewayPersonIdentifier,
                    Name = options.SavedAccountName,
                    TransactionCode = options.TransactionCode,
                    FinancialGatewayId = financialGateway.Id,
                    FinancialPaymentDetail = new FinancialPaymentDetail
                    {
                        AccountNumberMasked = paymentDetail.AccountNumberMasked,
                        CurrencyTypeValueId = paymentDetail.CurrencyTypeValueId,
                        CreditCardTypeValueId = paymentDetail.CreditCardTypeValueId,
                        NameOnCard = paymentDetail.NameOnCard,
                        ExpirationMonth = paymentDetail.ExpirationMonth,
                        ExpirationYear = paymentDetail.ExpirationYear,
                        BillingLocationId = paymentDetail.BillingLocationId
                    }
                };

                financialPersonSavedAccountService.Add( savedAccount );

#if REVIEW_NETFRAMEWORK
                System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", RockRequestContext.CurrentPerson );
#endif
                rockContext.SaveChanges();

                return new SaveFinancialAccountFormSaveAccountResultBag
                {
                    Title = "Success",
                    Detail = "The account has been saved for future use",
                    IsSuccess = true
                };
            }
        }

        #endregion

        #region Schedule Picker

        /// <summary>
        /// Gets the schedules and their categories that match the options sent in the request body.
        /// This endpoint returns items formatted for use in a tree view control.
        /// </summary>
        /// <param name="options">The options that describe which schedules to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of schedules.</returns>
        [HttpPost]
        [Route( "SchedulePickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "60447abf-18f5-4ad1-a191-3a614408653b" )]
        public IActionResult SchedulePickerGetChildren( [FromBody] SchedulePickerGetChildrenOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var selectedScheduleGuids = options.ExpandToValues?.AsGuidList();
                var expandToCategoryGuids = selectedScheduleGuids?.Any() == true
                    ? GetExpandToCategoryGuids(
                        new ScheduleService( rockContext )
                            .Queryable()
                            .AsNoTracking()
                            .Where( mt => selectedScheduleGuids.Contains( mt.Guid ) )
                            .ToList()
                            .Select( mt => mt as ICategorized )
                    )
                    : null;

                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );
                var queryOptions = new CategoryItemTreeOptions
                {
                    ParentGuid = options.ParentGuid,
                    GetCategorizedItems = options.ParentGuid.HasValue,
                    EntityTypeGuid = EntityTypeCache.Get<Schedule>().Guid,
                    IncludeUnnamedEntityItems = false,
                    IncludeCategoriesWithoutChildren = false,
                    IncludeInactiveItems = options.IncludeInactiveItems,
                    DefaultIconCssClass = "ti ti-list-numbers",
                    LazyLoad = true,
                    SecurityGrant = grant,
                    IncludeCategoryGuids = options.IncludeCategoryGuids,
                    ExpandToCategoryGuids = expandToCategoryGuids
                };

                if ( options.includePublicItemsOnly )
                {
                    queryOptions.ItemFilterPropertyName = "IsPublic";
                    queryOptions.ItemFilterPropertyValue = true.ToTrueFalse();
                }

                var items = clientService.GetCategorizedTreeItems( queryOptions );

                // When the caller wants only check-in-eligible schedules,
                // prune leaf items that don't have a CheckInStartOffsetMinutes
                // value AND category folders that contain no eligible
                // descendants anywhere below them. Both sets are computed
                // from cache — no Schedule table scan required — so this is
                // a memory-only pass no matter how big Schedule gets.
                //
                // The category set is built bottom-up: for every eligible
                // schedule, walk its CategoryId chain up to the root through
                // CategoryCache and mark each ancestor's Guid as eligible.
                // The chain short-circuits when we hit a category we've
                // already visited (because if it's in the set, everything
                // above it is too).
                if ( options.IncludeCheckInSchedulesOnly )
                {
                    var eligibleSchedules = NamedScheduleCache.All()
                        .Where( s => s.CheckInStartOffsetMinutes.HasValue )
                        .ToList();

                    var eligibleLeafGuids = new HashSet<Guid>( eligibleSchedules.Select( s => s.Guid ) );

                    var eligibleCategoryGuids = new HashSet<Guid>();
                    foreach ( var schedule in eligibleSchedules )
                    {
                        var categoryId = schedule.CategoryId;
                        while ( categoryId.HasValue )
                        {
                            var category = CategoryCache.Get( categoryId.Value );
                            if ( category == null || !eligibleCategoryGuids.Add( category.Guid ) )
                            {
                                break;
                            }
                            categoryId = category.ParentCategoryId;
                        }
                    }

                    items = FilterTreeItems( items, eligibleLeafGuids, eligibleCategoryGuids );
                }

                return Ok( items );
            }
        }

        /// <summary>
        /// Walks the tree-item results, dropping leaf items whose Guid is not
        /// in <paramref name="allowedLeafGuids"/> and folder items whose Guid
        /// is not in <paramref name="allowedFolderGuids"/>. Categories that
        /// have no eligible descendants therefore vanish from the tree
        /// entirely rather than showing an expander that resolves to
        /// nothing.
        /// </summary>
        /// <param name="items">The tree items returned from the category tree fetch.</param>
        /// <param name="allowedLeafGuids">The set of leaf-item Guids to keep.</param>
        /// <param name="allowedFolderGuids">The set of folder-item Guids to keep.</param>
        /// <returns>The filtered tree.</returns>
        private static List<TreeItemBag> FilterTreeItems( List<TreeItemBag> items, HashSet<Guid> allowedLeafGuids, HashSet<Guid> allowedFolderGuids )
        {
            if ( items == null )
            {
                return items;
            }

            var kept = new List<TreeItemBag>( items.Count );

            foreach ( var item in items )
            {
                if ( !Guid.TryParse( item.Value, out var itemGuid ) )
                {
                    continue;
                }

                if ( item.IsFolder )
                {
                    if ( !allowedFolderGuids.Contains( itemGuid ) )
                    {
                        continue;
                    }

                    item.Children = FilterTreeItems( item.Children, allowedLeafGuids, allowedFolderGuids );
                    kept.Add( item );
                    continue;
                }

                if ( allowedLeafGuids.Contains( itemGuid ) )
                {
                    kept.Add( item );
                }
            }

            return kept;
        }

        #endregion

        #region Search Field

        /// <summary>
        /// Gets the search filters available for the Search Field control.
        /// </summary>
        /// <returns>A list of <see cref="SearchFilterBag"/> objects that represent all of the available filters.</returns>
        [HttpPost]
        [Route( "SearchFieldGetSearchFilters" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<SearchFilterBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "6FF52C9E-985B-46C3-B5A5-E69312D189CB" )]
        public IActionResult SearchFieldGetSearchFilters()
        {
            var searchFilters = new List<SearchFilterBag>();

            var currentPerson = RockRequestContext.CurrentPerson;
            foreach ( KeyValuePair<int, Lazy<Rock.Search.SearchComponent, Rock.Extension.IComponentData>> service in Rock.Search.SearchContainer.Instance.Components )
            {
                var searchComponent = service.Value.Value;
                if ( searchComponent.IsAuthorized( Security.Authorization.VIEW, currentPerson ) )
                {
                    if ( !searchComponent.AttributeValues.ContainsKey( "Active" ) || bool.Parse( searchComponent.AttributeValues["Active"].Value ) )
                    {
                        searchFilters.Add( new SearchFilterBag
                        {
                            Key = service.Key.ToString(),
                            Label = searchComponent.SearchLabel,
                            ResultUrl = searchComponent.ResultUrl,
                        } );
                    }
                }
            }

            return Ok( searchFilters );
        }

        #endregion

        #region Step Program Picker

        /// <summary>
        /// Gets the step programs that can be displayed in the step program picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the step programs.</returns>
        [HttpPost]
        [Route( "StepProgramPickerGetStepPrograms" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "6C7816B0-D41D-4081-B998-0B42B542111F" )]
        public IActionResult StepProgramPickerGetStepPrograms()
        {
            var items = new List<ListItemBag>();

            var stepProgramService = new StepProgramService( RockApp.Current.CreateRockContext() );
            var stepPrograms = stepProgramService.Queryable().AsNoTracking()
                .Where( sp => sp.IsActive )
                .OrderBy( sp => sp.Order )
                .ThenBy( sp => sp.Name )
                .ToList()
                .Where( sp => sp.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) );

            foreach ( var stepProgram in stepPrograms )
            {
                var li = new ListItemBag { Text = stepProgram.Name, Value = stepProgram.Guid.ToString() };
                items.Add( li );
            }

            return Ok( items );
        }

        #endregion

        #region Step Status Picker

        /// <summary>
        /// Gets the step statuses that can be displayed in the step status picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the step statuses.</returns>
        [HttpPost]
        [Route( "StepStatusPickerGetStepStatuses" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "5B4E7419-266C-4235-93B7-8D0DE0E80D2B" )]
        public IActionResult StepStatusPickerGetStepStatuses( [FromBody] StepStatusPickerGetStepStatusesOptionsBag options )
        {
            if ( !options.StepProgramGuid.HasValue )
            {
                return NotFound();
            }

            var items = new List<ListItemBag>();
            int stepProgramId = StepProgramCache.GetId( options.StepProgramGuid.Value ) ?? 0;
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            var stepStatusService = new StepStatusService( RockApp.Current.CreateRockContext() );
            var statuses = stepStatusService.Queryable().AsNoTracking()
                .Where( ss =>
                    ss.StepProgramId == stepProgramId &&
                    ss.IsActive )
                .OrderBy( ss => ss.Order )
                .ThenBy( ss => ss.Name )
                .ToList()
                .Where( ss => ss.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                    || grant?.IsAccessGranted( ss, Authorization.VIEW ) == true );

            foreach ( var status in statuses )
            {
                var li = new ListItemBag { Text = status.Name, Value = status.Guid.ToString() };
                items.Add( li );
            }

            return Ok( items );
        }

        #endregion

        #region Step Type Picker

        /// <summary>
        /// Gets the step types that can be displayed in the step type picker.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the step types.</returns>
        [HttpPost]
        [Route( "StepTypePickerGetStepTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "9BC4C3BA-573E-4FB4-A4FC-938D40BED2BE" )]
        public IActionResult StepTypePickerGetStepTypes( [FromBody] StepTypePickerGetStepTypesOptionsBag options )
        {
            if ( !options.StepProgramGuid.HasValue )
            {
                return NotFound();
            }

            var items = new List<ListItemBag>();
            int stepProgramId = StepProgramCache.GetId( options.StepProgramGuid.Value ) ?? 0;
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            var stepTypeService = new StepTypeService( RockApp.Current.CreateRockContext() );
            var stepTypes = stepTypeService.Queryable().AsNoTracking()
                .Where( st =>
                    st.StepProgramId == stepProgramId &&
                    st.IsActive )
                .OrderBy( st => st.Order )
                .ThenBy( st => st.Name )
                .ToList()
                .Where( st => st.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson )
                    || grant?.IsAccessGranted( st, Authorization.VIEW ) == true );

            foreach ( var stepType in stepTypes )
            {
                var li = new ListItemBag { Text = stepType.Name, Value = stepType.Guid.ToString() };
                items.Add( li );
            }

            return Ok( items );
        }

        #endregion

        #region Streak Type Picker

        /// <summary>
        /// Gets the streak types that can be displayed in the streak type picker.
        /// </summary>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent the streak types.</returns>
        [HttpPost]
        [Route( "StreakTypePickerGetStreakTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "78D0A6D1-317E-4CB7-98BB-AF9194AD3C94" )]
        public IActionResult StreakTypePickerGetStreakTypes()
        {
            var items = new List<ListItemBag>();

            var streakTypes = StreakTypeCache.All()
                .Where( st => st.IsActive )
                .OrderBy( st => st.Name )
                .ThenBy( st => st.Id )
                .ToList()
                .Where( st => st.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) );

            foreach ( var streakType in streakTypes )
            {
                var li = new ListItemBag { Text = streakType.Name, Value = streakType.Guid.ToString() };
                items.Add( li );
            }

            return Ok( items );
        }

        #endregion

        #region Structured Content Editor

        /// <summary>
        /// Gets the structured content editor configuration.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>The structured content editor configuration.</returns>
        [HttpPost]
        [Route( "StructuredContentEditorGetConfiguration" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( StructuredContentEditorConfigurationBag ) )]
        [Rock.SystemGuid.RestActionGuid( "71AD8E7A-3B38-4FC0-A4C7-95DB77F070F6" )]
        public IActionResult StructuredContentEditorGetConfiguration( [FromBody] StructuredContentEditorGetConfigurationOptionsBag options )
        {
            var structuredContentToolsConfiguration = string.Empty;
            if ( options.StructuredContentToolsValueGuid.HasValue )
            {
                var structuredContentToolsValue = DefinedValueCache.Get( options.StructuredContentToolsValueGuid.Value );
                if ( structuredContentToolsValue != null && structuredContentToolsValue.DefinedType?.Guid == SystemGuid.DefinedType.STRUCTURED_CONTENT_EDITOR_TOOLS.AsGuid() && structuredContentToolsValue.IsAuthorized( Security.Authorization.VIEW, RockRequestContext.CurrentPerson ) )
                {
                    structuredContentToolsConfiguration = structuredContentToolsValue.Description;
                }
            }

            if ( structuredContentToolsConfiguration.IsNullOrWhiteSpace() )
            {
                var structuredContentToolsValue = DefinedValueCache.Get( SystemGuid.DefinedValue.STRUCTURE_CONTENT_EDITOR_DEFAULT );
                if ( structuredContentToolsValue != null )
                {
                    structuredContentToolsConfiguration = structuredContentToolsValue.Description;
                }
            }

            return Ok( new StructuredContentEditorConfigurationBag
            {
                ToolsScript = structuredContentToolsConfiguration
            } );
        }

        #endregion

        #region Universal Item Search Picker

        /// <summary>
        /// Gets the items for the universal item search picker that match
        /// the options sent in the request body.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A collection of <see cref="UniversalItemSearchPickerItemBag"/> objects that represent the matched items.</returns>
        [HttpPost]
        [Route( "UniversalItemSearchPickerGetItems" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<UniversalItemSearchPickerItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "6b39600f-3037-48d8-861e-6e7d0bb5972f" )]
        public IActionResult UniversalItemSearchPickerGetItems( [FromBody] UniversalItemSearchPickerOptionsBag options )
        {
            var data = UniversalItemSearchPickerFieldType.DecryptContextData( options.Context );

            if ( data == null )
            {
                return BadRequest( "Invalid option data." );
            }

            var fieldType = FieldTypeCache.Get( data.FieldTypeGuid );
            if ( fieldType == null || !( fieldType.Field is UniversalItemSearchPickerFieldType searchPickerField ) )
            {
                return BadRequest( "Invalid field type." );
            }

            options.Context = data.Context;

            var getItemsOptions = new UniversalItemSearchPickerGetItemsOptions
            {
                PickerOptions = options,
                RequestContext = RockRequestContext,
                PrivateConfigurationValues = data.ConfigurationValues ?? new Dictionary<string, string>()
            };

            var items = searchPickerField.GetSearchItemsInternal( getItemsOptions );

            return Ok( items );
        }

        #endregion

        #region Universal Item Tree Picker

        /// <summary>
        /// Gets the tree items for the universal item tree picker that match
        /// the options sent in the request body.
        /// </summary>
        /// <param name="options">The options that describe which items to load.</param>
        /// <returns>A collection of <see cref="TreeItemBag"/> objects that represent a tree of items.</returns>
        [HttpPost]
        [Route( "UniversalItemTreePickerGetItems" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "529df00f-2338-4d9b-a947-aa0ec5459f35" )]
        public IActionResult UniversalItemTreePickerGetItems( [FromBody] UniversalItemTreePickerOptionsBag options )
        {
            var data = UniversalItemTreePickerFieldType.DecryptContextData( options.Context );

            if ( data == null )
            {
                return BadRequest( "Invalid option data." );
            }

            var fieldType = FieldTypeCache.Get( data.FieldTypeGuid );
            if ( fieldType == null || !( fieldType.Field is UniversalItemTreePickerFieldType treePickerField ) )
            {
                return BadRequest( "Invalid field type." );
            }

            options.Context = data.Context;

            var getItemsOptions = new UniversalItemTreePickerGetItemsOptions
            {
                PickerOptions = options,
                RequestContext = RockRequestContext,
                PrivateConfigurationValues = data.ConfigurationValues ?? new Dictionary<string, string>()
            };

            var items = treePickerField.GetTreeItemsInternal( getItemsOptions );

            return Ok( items );
        }

        #endregion

        #region Workflow Action Type Picker

        /// <summary>
        /// Gets the workflow action types and their categories that match the options sent in the request body.
        /// </summary>
        /// <remarks>
        /// This endpoint returns items formatted for use in a tree view control.
        /// </remarks>
        /// <param name="options">The options that describe which workflow action types to load.</param>
        /// <returns>A List of <see cref="TreeItemBag"/> objects that represent a tree of workflow action types.</returns>
        [HttpPost]
        [Route( "WorkflowActionTypePickerGetChildren" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "4275ae7f-16ab-4720-a79f-bf7b5ca979e8" )]
        public IActionResult WorkflowActionTypePickerGetChildren( [FromBody] WorkflowActionTypePickerGetChildrenOptionsBag options )
        {
            var categorizedActions = GetCategorizedWorkflowActions();

            // A local function to get action type tree items by category name.
            List<TreeItemBag> GetActionTypeTreeItems( string categoryName )
            {
                var actionTypeTreeItems = new List<TreeItemBag>();

                if ( !categorizedActions.ContainsKey( categoryName ) )
                {
                    return actionTypeTreeItems;
                }

                foreach ( var actionEntityType in categorizedActions[categoryName] )
                {
                    var item = new TreeItemBag
                    {
                        Value = actionEntityType.Guid.ToString(),
                        Text = ActionContainer.GetComponentName( actionEntityType.Name ),
                        HasChildren = false,
                        IconCssClass = "ti ti-cube"
                    };

                    actionTypeTreeItems.Add( item );
                }

                return actionTypeTreeItems
                    .OrderBy( i => i.Text )
                    .ToList();
            }

            var treeItems = new List<TreeItemBag>();

            // Initial picker load.
            if ( options.ParentId == 0 )
            {
                var categoryNameByWorkflowActionGuids = GetCategoryNameByWorkflowActionGuids( categorizedActions );
                var autoExpandCategoryNames = WorkflowActionTypePickerGetAutoExpandCategoryNames( options.ExpandToValues, categoryNameByWorkflowActionGuids );
                var categoryTreeItems = new List<TreeItemBag>();

                foreach ( var category in ActionContainer.Instance.Categories )
                {
                    var item = new TreeItemBag
                    {
                        Value = category.Key.ToString(),
                        Text = category.Value,
                        HasChildren = true,
                        IconCssClass = "ti ti-folder"
                    };

                    categoryTreeItems.Add( item );
                }

                // Sort the category tree items by name and add any children for the selected item(s).
                foreach ( var categoryTreeItem in categoryTreeItems.OrderBy( i => i.Text ) )
                {
                    treeItems.Add( categoryTreeItem );

                    if ( autoExpandCategoryNames.Contains( categoryTreeItem.Text ) )
                    {
                        // Auto-expand this category as at least one of its children has been selected.
                        treeItems.AddRange( GetActionTypeTreeItems( categoryTreeItem.Text ) );
                    }
                }
            }
            // Category selected (lazy load).
            else if ( options.ParentId < 0 && ActionContainer.Instance.Categories.ContainsKey( options.ParentId ) )
            {
                treeItems.AddRange( GetActionTypeTreeItems( ActionContainer.Instance.Categories[options.ParentId] ) );
            }

            return Ok( treeItems );
        }

        /// <summary>
        /// Gets the categorized workflow actions.
        /// </summary>
        /// <returns></returns>
        private Dictionary<string, List<EntityTypeCache>> GetCategorizedWorkflowActions()
        {
            var categorizedActions = new Dictionary<string, List<EntityTypeCache>>();

            foreach ( var action in ActionContainer.Instance.Dictionary.Select( d => d.Value.Value ) )
            {
                string categoryName = "Uncategorized";

                var actionType = action.GetType();
                var obj = actionType.GetCustomAttributes( typeof( ActionCategoryAttribute ), true ).FirstOrDefault();
                if ( obj != null )
                {
                    var actionCategory = obj as ActionCategoryAttribute;
                    if ( actionCategory != null )
                    {
                        categoryName = actionCategory.CategoryName;
                    }
                }

                // "HideFromUser" is a special category name that is used to hide
                // workflow actions from showing up to the user. System user only.
                if ( !categoryName.Equals( "HideFromUser", System.StringComparison.OrdinalIgnoreCase ) )
                {
                    categorizedActions.TryAdd( categoryName, new List<EntityTypeCache>() );
                    categorizedActions[categoryName].Add( action.EntityType );
                }
            }

            return categorizedActions;
        }

        /// <summary>
        /// Gets the mappings between workflow action GUIDs and their respective category names.
        /// </summary>
        /// <param name="categorizedActions">The categorized workflow actions.</param>
        /// <returns>A dictionary where the key is the workflow action GUID and the value is the category name.</returns>
        private Dictionary<Guid, string> GetCategoryNameByWorkflowActionGuids( Dictionary<string, List<EntityTypeCache>> categorizedActions )
        {
            var categoryNameByWorkflowActionGuids = new Dictionary<Guid, string>();

            foreach ( var kvp in categorizedActions )
            {
                var categoryName = kvp.Key;
                foreach ( var workflowAction in kvp.Value )
                {
                    categoryNameByWorkflowActionGuids.TryAdd( workflowAction.Guid, categoryName );
                }
            }

            return categoryNameByWorkflowActionGuids;
        }

        /// <summary>
        /// Gets the items that should be automatically expanded based on the selected values.
        /// </summary>
        /// <param name="selectedValues">The currently selected values in the picker.</param>
        /// <param name="categoryNameByWorkflowActionGuids">The mappings between selected values and their respective category names.</param>
        /// <returns>A list of category names that should be automatically expanded.</returns>
        private HashSet<string> WorkflowActionTypePickerGetAutoExpandCategoryNames( List<string> selectedValues, Dictionary<Guid, string> categoryNameByWorkflowActionGuids )
        {
            var autoExpandCategoryNames = new HashSet<string>();

            var selectedValueGuids = selectedValues?.AsGuidList();
            if ( selectedValueGuids?.Any() != true )
            {
                return autoExpandCategoryNames;
            }

            foreach ( var selectedValueGuid in selectedValueGuids )
            {
                if ( categoryNameByWorkflowActionGuids.TryGetValue( selectedValueGuid, out var categoryName ) )
                {
                    autoExpandCategoryNames.Add( categoryName );
                }
            }

            return autoExpandCategoryNames;
        }

        #endregion

        #region Workflow Picker

        /// <summary>
        /// Gets the workflows and their categories that match the options sent in the request body.
        /// </summary>
        /// <remarks>
        /// This endpoint returns items formatted for use in a tree view control.
        /// </remarks>
        /// <param name="options">The options that describe which workflows to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent a tree of workflows.</returns>
        [HttpPost]
        [Route( "WorkflowPickerGetWorkflows" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<ListItemBag> ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "93024bbe-4941-4f84-a5e7-754cf30c03d3" )]
        public IActionResult WorkflowPickerGetWorkflows( [FromBody] WorkflowPickerGetWorkflowsOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( options.WorkflowTypeGuid == null )
                {
                    return NotFound();
                }

                var workflowType = WorkflowTypeCache.Get( options.WorkflowTypeGuid );

                if ( workflowType == null )
                {
                    return Ok( Array.Empty<ListItemBag>() );
                }

                // Default security for WorkflowType is world view. And a person needs
                // to have view access to launch a workflow. So require that an explicit
                // security grant exists for the workflow type.
                if ( !workflowType.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) || grant?.IsAccessGranted( workflowType, Authorization.VIEW ) != true )
                {
                    return Unauthorized();
                }

                var workflowService = new Rock.Model.WorkflowService( rockContext );
                var workflows = workflowService.Queryable()
                    .Where( w =>
                        w.WorkflowType.Guid == options.WorkflowTypeGuid &&
                        w.ActivatedDateTime.HasValue &&
                        !w.CompletedDateTime.HasValue )
                    .OrderBy( w => w.Name )
                    .Select( w => new ListItemBag { Value = w.Guid.ToString(), Text = w.Name } )
                    .ToList();

                return Ok( workflows );
            }
        }

        /// <summary>
        /// Gets the workflow type that the given instance uses.
        /// </summary>
        /// <returns>A <see cref="ListItemBag"/> object that represents the workflow type.</returns>
        [HttpPost]
        [Route( "WorkflowPickerGetWorkflowTypeForWorkflow" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ListItemBag ) )]
        [ProducesResponse( HttpStatusCode.NotFound )]
        [Rock.SystemGuid.RestActionGuid( "a41c755c-ffcb-459c-a67a-f0311158976a" )]
        public IActionResult WorkflowPickerGetWorkflowTypeForWorkflow( [FromBody] WorkflowPickerGetWorkflowTypeForWorkflowOptionsBag options )
        {
            var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var workflow = new Rock.Model.WorkflowService( rockContext ).Get( options.WorkflowGuid );
                if ( workflow == null )
                {
                    return NotFound();
                }

                // Default security for WorkflowType is world view. And a person needs
                // to have view access to launch a workflow. So require that an explicit
                // security grant exists for the workflow type.
                if ( !workflow.IsAuthorized( Authorization.VIEW, RockRequestContext.CurrentPerson ) || grant?.IsAccessGranted( workflow.WorkflowType, Authorization.VIEW ) != true )
                {
                    return Unauthorized();
                }

                return Ok( new ListItemBag { Text = workflow.WorkflowType.Name, Value = workflow.WorkflowType.Guid.ToString() } );
            }
        }

        #endregion

        #region Workflow Type Picker

        /// <summary>
        /// Gets the workflow types and their categories that match the options sent in the request body.
        /// </summary>
        /// <remarks>
        /// This endpoint returns items formatted for use in a tree view control.
        /// </remarks>
        /// <param name="options">The options that describe which workflow types to load.</param>
        /// <returns>A List of <see cref="ListItemBag"/> objects that represent a tree of workflow types.</returns>
        [HttpPost]
        [Route( "WorkflowTypePickerGetWorkflowTypes" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( List<TreeItemBag> ) )]
        [Rock.SystemGuid.RestActionGuid( "622EE929-7A18-46BE-9AEA-9E0725293612" )]
        public IActionResult WorkflowTypePickerGetWorkflowTypes( [FromBody] WorkflowTypePickerGetWorkflowTypesOptionsBag options )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var clientService = new CategoryClientService( rockContext, GetPerson( rockContext ) );
                var grant = SecurityGrant.FromToken( options.SecurityGrantToken );

                var items = clientService.GetCategorizedTreeItems( new CategoryItemTreeOptions
                {
                    ParentGuid = options.ParentGuid,
                    GetCategorizedItems = true,
                    EntityTypeGuid = Rock.SystemGuid.EntityType.WORKFLOW_TYPE.AsGuid(),
                    IncludeUnnamedEntityItems = true,
                    IncludeCategoriesWithoutChildren = false,
                    IncludeInactiveItems = options.IncludeInactiveItems,
                    LazyLoad = false,
                    SecurityGrant = grant
                } );

                return Ok( items );
            }
        }

        #endregion

        #region Helper Methods

        /// <summary>
        /// Retrieve a list of ListItems representing components for the given container type
        /// </summary>
        /// <param name="containerType"></param>
        /// <param name="includeInactive">if set to <c>true</c> includes inactive items.</param>
        /// <returns>A list of ListItems representing components</returns>
        private List<ListItemBag> GetComponentListItems( string containerType, bool includeInactive )
        {
            return GetComponentListItems( containerType, ( x ) => true, includeInactive );
        }

        /// <summary>
        /// Retrieve a list of ListItemBags representing components for the given container type. Filters any components
        /// out that don't pass the given validator
        /// </summary>
        /// <param name="containerType"></param>
        /// <param name="isValidComponentChecker"></param>
        /// <param name="includeInactive">if set to <c>true</c> includes inactive items.</param>
        /// <returns>A list of ListItemBags representing components</returns>
        private List<ListItemBag> GetComponentListItems( string containerType, Func<Component, bool> isValidComponentChecker, bool includeInactive = false )
        {
            if ( containerType.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var resolvedContainerType = Container.ResolveContainer( containerType );

            if ( resolvedContainerType == null )
            {
                return null;
            }

            var instanceProperty = resolvedContainerType.GetProperty( "Instance" );

            if ( instanceProperty == null )
            {
                return null;
            }

            var container = instanceProperty.GetValue( null, null ) as IContainer;
            var componentDictionary = container?.Dictionary;

            var items = new List<ListItemBag>();

            foreach ( var component in componentDictionary )
            {
                var componentValue = component.Value.Value;
                var entityType = EntityTypeCache.Get( componentValue.GetType() );
                if ( ( !componentValue.IsActive && !includeInactive ) || entityType == null || !isValidComponentChecker( componentValue ) )
                {
                    continue;
                }

                var componentName = Rock.Reflection.GetDisplayName( entityType.GetEntityType() );

                // If it has a DisplayName use it as is, otherwise use the original logic
                if ( string.IsNullOrWhiteSpace( componentName ) )
                {
                    componentName = component.Value.Key;
                    // If the component name already has a space then trust
                    // that they are using the exact name formatting they want.
                    if ( !componentName.Contains( ' ' ) )
                    {
                        componentName = componentName.SplitCase();
                    }
                }

                var itemText = componentValue.IsActive ? componentName : $"{componentName} (inactive)";

                /*
                     5/13/2026 - NA

                     Append a "(plugin)" suffix when the component is implemented in a non-Rock assembly
                     so administrators can distinguish core components from third-party plugins in the picker.
                     Failures here must never break the list, so any reflection is guarded.

                     Reason: Temporary solution for v19
                */
                try
                {
                    var componentAssemblyName = componentValue?.GetType()?.Assembly?.GetName()?.Name;
                    if ( !string.IsNullOrEmpty( componentAssemblyName )
                         && componentAssemblyName != "Rock"
                         && !componentAssemblyName.StartsWith( "Rock.", StringComparison.Ordinal ) )
                    {
                        itemText = $"{itemText} (plugin)";
                    }
                }
                catch
                {
                    // Intentionally ignored: plugin-suffix detection is cosmetic and
                    // must never prevent a component from appearing in the picker.
                }

                items.Add( new ListItemBag
                {
                    Text = itemText,
                    Value = entityType.Guid.ToString().ToUpper()
                } );
            }

            return items.OrderBy( a => a.Text ).ToList();
        }

        /// <summary>
        /// Get the attributes for the given object
        /// </summary>
        /// <param name="model">The object to find the attributes of</param>
        /// <returns>A list of attributes in a form the Attribute Values Container can use</returns>
        private List<PublicAttributeBag> GetAttributes( IHasInheritedAttributes model )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                Type entityType = model.GetType();
                if ( entityType.IsDynamicProxyType() )
                {
                    entityType = entityType.BaseType;
                }

                var attributes = new List<AttributeCache>();

                var entityTypeCache = EntityTypeCache.Get( entityType );

                List<AttributeCache> allAttributes = null;
                Dictionary<int, List<int>> inheritedAttributes = null;

                // If this entity can provide inherited attribute information then
                // load that data now. If they don't provide any then generate empty lists.
                if ( model is IHasInheritedAttributes entityWithInheritedAttributes )
                {
                    allAttributes = entityWithInheritedAttributes.GetInheritedAttributes( rockContext );
                    inheritedAttributes = entityWithInheritedAttributes.GetAlternateEntityIdsByType( rockContext );
                }

                allAttributes = allAttributes ?? new List<AttributeCache>();
                inheritedAttributes = inheritedAttributes ?? new Dictionary<int, List<int>>();

                // Get all the attributes that apply to this entity type and this entity's
                // properties match any attribute qualifiers.
                var entityTypeId = entityTypeCache?.Id;

                if ( entityTypeCache != null )
                {
                    var entityTypeAttributesList = AttributeCache.GetByEntityType( entityTypeCache.Id );
                    if ( entityTypeAttributesList.Any() )
                    {
                        var entityTypeQualifierColumnPropertyNames = entityTypeAttributesList.Select( a => a.EntityTypeQualifierColumn ).Distinct().Where( a => !string.IsNullOrWhiteSpace( a ) ).ToList();
                        Dictionary<string, object> propertyValues = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase );
                        foreach ( var propertyName in entityTypeQualifierColumnPropertyNames )
                        {
                            System.Reflection.PropertyInfo propertyInfo = entityType.GetProperty( propertyName ) ?? entityType.GetProperties().Where( a => a.Name.Equals( propertyName, StringComparison.OrdinalIgnoreCase ) ).FirstOrDefault();
                            if ( propertyInfo != null )
                            {
                                propertyValues.TryAdd( propertyName, propertyInfo.GetValue( model, null ) );
                            }
                        }

                        var entityTypeAttributesForQualifier = entityTypeAttributesList.Where( x =>
                          string.IsNullOrEmpty( x.EntityTypeQualifierColumn ) ||
                                 ( propertyValues.ContainsKey( x.EntityTypeQualifierColumn ) &&
                                 ( string.IsNullOrEmpty( x.EntityTypeQualifierValue ) ||
                                 ( propertyValues[x.EntityTypeQualifierColumn] ?? "" ).ToString() == x.EntityTypeQualifierValue ) ) );

                        attributes.AddRange( entityTypeAttributesForQualifier );
                    }
                }

                // Append these attributes to our inherited attributes, in order.
                foreach ( var attribute in attributes.OrderBy( a => a.Order ) )
                {
                    allAttributes.Add( attribute );
                }
                /*
                    12/02/2026 - MSE

                    LocationListGetAttributes only requires a signed-in person, so
                    the bags must not carry the per-field security grant token that
                    GetPublicAttributeForEdit creates. On later versions that token
                    can grant asset and file manager access.

                    Reason: Do not hand a security grant to any signed-in person.
                */
                var attributeList = allAttributes
                    .Where( a => a.IsActive && IsAttributeEditAllowed( a ) )
                    .Select( a =>
                    {
                        var bag = PublicAttributeHelper.GetPublicAttributeForEdit( a );

                        bag.SecurityGrantToken = null;

                        return bag;
                    } )
                    .ToList();

                return attributeList;
            }
        }

        /// <summary>
        /// Determines whether the current person is not explicitly denied
        /// EDIT on the attribute. An attribute without an explicit rule is
        /// allowed so the calling endpoint's own check remains the record-level gate.
        /// </summary>
        /// <param name="attribute">The attribute to check.</param>
        /// <returns><c>true</c> if the attribute may be listed and set; otherwise <c>false</c>.</returns>
        private bool IsAttributeEditAllowed( AttributeCache attribute )
        {
            return Authorization.AuthorizedForEntity( attribute, Authorization.EDIT, RockRequestContext.CurrentPerson ) != false;
        }

        /// <summary>
        /// Converts the TreeViewItem to TreeItemBag.
        /// </summary>
        /// <param name="item">The TreeViewItem to be converted.</param>
        /// <returns>The item as a TreeItemBag</returns>
        private TreeItemBag convertTreeViewItemToTreeItemBag( TreeViewItem item )
        {
            return new TreeItemBag
            {
                Value = item.Id,
                Text = item.Name,
                IsFolder = item.HasChildren,
                HasChildren = item.HasChildren,
                IconCssClass = item.IconCssClass,
                IsActive = item.IsActive,
                Children = item.Children?.Select( convertTreeViewItemToTreeItemBag ).ToList()
            };
        }

#if REVIEW_NET
        /// <summary>
        /// Returns an internal server error response with no body.
        /// </summary>
        /// <returns>A result that represents an internal server error.</returns>
        private IActionResult InternalServerError()
        {
            return StatusCode( 500 );
        }

        /// <summary>
        /// Returns an internal server error response for an exception. The
        /// details of the exception are only included for an active
        /// administrator, everyone else gets a generic message.
        /// </summary>
        /// <param name="exception">The exception that caused the error.</param>
        /// <returns>A result that represents an internal server error.</returns>
        internal IActionResult InternalServerError( Exception exception )
        {
            if ( !Rock.Web.ErrorDetailsAccess.IsActiveAdministrator() )
            {
                return StatusCode( 500, new { Message = "An error has occurred." } );
            }

            return StatusCode( 500, new
            {
                Message = "An error has occurred.",
                ExceptionMessage = exception.Message,
                ExceptionType = exception.GetType().FullName,
                exception.StackTrace
            } );
        }
#endif

        /// <summary>
        /// Gets the unique identifiers of the <see cref="Category"/> items that should be automatically expanded to
        /// within the tree, based on the <see cref="ICategorized"/> selections.
        /// </summary>
        /// <param name="categorizedSelections">The currently selected values in the picker.</param>
        /// <returns>A list of unique identifiers for the categories that should be eager loaded.</returns>
        private List<Guid> GetExpandToCategoryGuids( IEnumerable<ICategorized> categorizedSelections )
        {
            var autoExpandedGuids = new List<Guid>();

            categorizedSelections = categorizedSelections
                ?.Where( c => c.CategoryId.HasValue )
                .ToList();

            if ( categorizedSelections?.Any() != true )
            {
                return autoExpandedGuids;
            }

            foreach ( var categorized in categorizedSelections )
            {
                var depth = 0;

                for ( var category = CategoryCache.Get( categorized.CategoryId.Value ); category != null; category = category.ParentCategory )
                {
                    autoExpandedGuids.Add( category.Guid );

                    if ( depth++ > 50 )
                    {
                        break;
                    }
                }
            }

            return autoExpandedGuids;
        }

        /// <summary>
        /// Gets the unique identifiers of the <see cref="Category"/> items that should be automatically expanded to
        /// within the tree, based on the given <see cref="CategoryCache"/> items.
        /// </summary>
        /// <param name="categoryCaches">The currently selected categories in the picker.</param>
        /// <returns>A list of unique identifiers for the categories that should be eager loaded.</returns>
        private List<Guid> GetExpandToCategoryGuids( IEnumerable<CategoryCache> categoryCaches )
        {
            var autoExpandedGuids = new List<Guid>();

            foreach ( var categoryCache in categoryCaches )
            {
                var depth = 0;

                for ( var category = categoryCache; category != null; category = category.ParentCategory )
                {
                    autoExpandedGuids.Add( category.Guid );

                    if ( depth++ > 50 )
                    {
                        break;
                    }
                }
            }

            return autoExpandedGuids;
        }

        #endregion
    }
}
