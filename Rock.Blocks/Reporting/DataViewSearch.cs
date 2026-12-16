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
using Rock.ViewModels.Blocks.Reporting.DataViewSearch;
using Rock.Web.Cache;

namespace Rock.Blocks.Reporting
{
    /// <summary>
    /// Handles displaying data view search results and redirects to the data view result page when only one match was found.
    /// </summary>
    [DisplayName( "DataView Search" )]
    [Category( "Reporting" )]
    [Description( "Handles displaying dataview search results and redirects to the dataview result page (via route ~/reporting/dataViews?) when only one match was found." )]
    [IconCssClass( "ti ti-search" )]
    [SupportedSiteTypes( SiteType.Web )]

    [CodeEditorField( "DataView URL Format",
        Description = "The URL to use for linking to a dataView. <span class='tip tip-lava'></span>",
        EditorMode = Rock.Web.UI.Controls.CodeEditorMode.Lava,
        EditorHeight = 200,
        IsRequired = false,
        DefaultValue = "/reporting/dataViews?DataViewId={{ DataView.Id }}",
        Key = AttributeKey.DataViewUrlFormat )]

    [Rock.SystemGuid.EntityTypeGuid( "4B84B6E2-488E-4ECB-BDFE-CED2A4FDAF5F" )]
    [Rock.SystemGuid.BlockTypeGuid( "BFB625F7-75CA-48FE-9C82-90E47374242B" )]
    [CustomizedGrid]
    public class DataViewSearch : RockListBlockType<DataViewSearchResultBag>
    {
        #region Keys

        private static class AttributeKey
        {
            public const string DataViewUrlFormat = "DataViewURLFormat";
        }

        private static class PageParameterKey
        {
            public const string SearchType = "SearchType";
            public const string SearchTerm = "SearchTerm";
        }

        #endregion Keys

        #region Methods

        /// <summary>
        /// Gets the initialization information required by the Obsidian block.
        /// </summary>
        /// <returns>The block initialization data.</returns>
        public override object GetObsidianBlockInitialization()
        {
            return new ListBlockBox<DataViewSearchOptionsBag>
            {
                IsAddEnabled = false,
                IsDeleteEnabled = false,
                ExpectedRowCount = null,
                Options = new DataViewSearchOptionsBag(),
                GridDefinition = GetGridBuilder().BuildDefinition()
            };
        }

        /// <inheritdoc/>
        protected override IQueryable<DataViewSearchResultBag> GetListQueryable( RockContext rockContext )
        {
            return GetSearchResults( rockContext ).AsQueryable();
        }

        /// <inheritdoc/>
        protected override IQueryable<DataViewSearchResultBag> GetOrderedListQueryable( IQueryable<DataViewSearchResultBag> queryable, RockContext rockContext )
        {
            return queryable.OrderBy( dv => dv.Name );
        }

        /// <inheritdoc/>
        protected override GridBuilder<DataViewSearchResultBag> GetGridBuilder()
        {
            return new GridBuilder<DataViewSearchResultBag>()
                .WithBlock( this )
                .AddField( "id", dv => dv.Id )
                .AddTextField( "name", dv => dv.Name )
                .AddTextField( "structure", dv => dv.Structure )
                .AddTextField( "structureText", dv => dv.StructureText )
                .AddTextField( "url", dv => dv.Url );
        }

        /// <inheritdoc/>
        protected override GridEntityKeyOptions GetGridEntityKeyOptions()
        {
            return new GridEntityKeyOptions
            {
                EntityTypeId = EntityTypeCache.GetId<DataView>()
            };
        }

        /// <summary>
        /// Gets the data views that match the search page parameters and
        /// that the current person is allowed to view.
        /// </summary>
        /// <param name="rockContext">The context used to access the database.</param>
        /// <returns>The search results.</returns>
        private List<DataViewSearchResultBag> GetSearchResults( RockContext rockContext )
        {
            var searchType = PageParameter( PageParameterKey.SearchType );
            var searchTerm = PageParameter( PageParameterKey.SearchTerm );

            if ( searchType.IsNullOrWhiteSpace() || searchTerm.IsNullOrWhiteSpace() )
            {
                return new List<DataViewSearchResultBag>();
            }

            var dataViews = new List<DataView>();

            switch ( searchType.ToLowerInvariant() )
            {
                case "name":
                    // Category is included because the data view inherits
                    // its security from it.
                    dataViews = new DataViewService( rockContext )
                        .Queryable()
                        .Include( dv => dv.Category )
                        .Where( dv => dv.Name.Contains( searchTerm ) )
                        .ToList();
                    break;
            }

            /*
                12/9/2026 - MSE

                Search results only include data views the current person is
                allowed to view. The search term comes from the URL, so without
                this check anyone with access to the page could list the names
                and categories of every data view.

                Reason: Bound the search page parameters by authorization.
            */
            var currentPerson = RequestContext.CurrentPerson;
            var authorizedDataViews = dataViews
                .Where( dv => dv.IsAuthorized( Authorization.VIEW, currentPerson ) )
                .ToList();

            var commonMergeFields = RequestContext.GetCommonMergeFields( currentPerson );

            /*
                12/9/2026 - MSE

                When the search finds exactly one data view the person is sent
                straight to it. Server-side redirects are not supported at this
                stage of an Obsidian block's rendering, so the client performs
                the redirect when the grid data contains a single row.

                Reason: Single-match redirect is handled in the browser.
            */

            return authorizedDataViews
                .Select( dv =>
                {
                    var categoryPath = GetCategoryPath( dv.CategoryId );

                    return new DataViewSearchResultBag
                    {
                        Id = dv.Id,
                        Name = dv.Name,
                        Structure = string.Join( " <i class='ti ti-chevron-right'></i> ", categoryPath.Select( categoryName => categoryName.EncodeHtml() ) ),
                        StructureText = string.Join( " > ", categoryPath ),
                        Url = ResolveDataViewDetailsUrl( dv, commonMergeFields )
                    };
                } )
                .ToList();
        }

        /// <summary>
        /// Gets the category names shown before the data view link, starting
        /// with the data view's own category and walking up through its parents.
        /// </summary>
        /// <param name="categoryId">The identifier of the data view's category.</param>
        /// <returns>The raw (not encoded) category names.</returns>
        private static List<string> GetCategoryPath( int? categoryId )
        {
            var names = new List<string>();
            var visitedIds = new HashSet<int>();
            var category = categoryId.HasValue ? CategoryCache.Get( categoryId.Value ) : null;

            while ( category != null )
            {
                // A category that appears twice means the parent chain loops,
                // so end the path with a marker instead of walking forever.
                if ( !visitedIds.Add( category.Id ) )
                {
                    names.Add( "#Invalid-Parent-Reference#" );
                    break;
                }

                names.Add( category.Name );
                category = category.ParentCategory;
            }

            return names;
        }

        /// <summary>
        /// Resolves the data view details URL from the block's Lava URL format.
        /// </summary>
        /// <param name="dataView">The data view that will be linked to.</param>
        /// <param name="commonMergeFields">The merge fields shared across all rows.</param>
        /// <returns>The resolved data view details URL, or <c>null</c> if the template rendered nothing.</returns>
        private string ResolveDataViewDetailsUrl( DataView dataView, Dictionary<string, object> commonMergeFields )
        {
            var mergeFields = new Dictionary<string, object>( commonMergeFields )
            {
                ["DataView"] = dataView
            };

            var url = ( GetAttributeValue( AttributeKey.DataViewUrlFormat ).ResolveMergeFields( mergeFields ) ?? string.Empty ).Trim();

            // A blank URL must stay blank: the browser treats it as the current
            // page, so a single match would redirect to itself forever.
            if ( url.IsNullOrWhiteSpace() )
            {
                return null;
            }

            // The browser can't expand app-relative URLs, so resolve them here.
            if ( url.StartsWith( "~/" ) || url.StartsWith( "~~/" ) )
            {
                return RequestContext.ResolveRockUrl( url );
            }

            return url;
        }

        #endregion Methods
    }
}
