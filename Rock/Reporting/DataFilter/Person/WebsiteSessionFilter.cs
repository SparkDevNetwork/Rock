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
using System.ComponentModel.Composition;
using System.Linq;
using System.Linq.Expressions;
using System.Web.UI;
using System.Web.UI.WebControls;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;
using Rock.Web.Utilities;

namespace Rock.Reporting.DataFilter.Interaction
{
    /// <summary>
    /// Operates against Interaction, InteractionComponent, InteractionChannel, InteractionSession.
    /// </summary>
    [Description( "Filter people based on their website session interaction" )]
    [Export( typeof( DataFilterComponent ) )]
    [ExportMetadata( "ComponentName", "Site Session Filter" )]
    [Rock.SystemGuid.EntityTypeGuid( "50FDC068-D943-4673-B656-DFC2792BEEF7" )]
    public class WebsiteSessionFilter : DataFilterComponent
    {
        #region Properties

        /// <summary>
        /// Gets the entity type that filter applies to.
        /// </summary>
        /// <value>
        /// The entity that filter applies to.
        /// </value>
        public override string AppliesToEntityType
        {
            get { return "Rock.Model.Person"; }
        }

        /// <summary>
        /// Gets the section.
        /// </summary>
        /// <value>
        /// The section.
        /// </value>
        public override string Section
        {
            get { return "Additional Filters"; }
        }

        #endregion

        #region Configuration

        /// <inheritdoc/>
        public override DynamicComponentDefinitionBag GetComponentDefinition( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            var websiteGuid = SystemGuid.DefinedValue.INTERACTIONCHANNELTYPE_WEBSITE.AsGuid();
            var activeSiteIds = SiteCache.All().Where( s => s.IsActive ).Select( s => s.Id );

            var siteOptions = new InteractionChannelService( rockContext )
                .Queryable()
                .Where( ic => ic.ChannelTypeMediumValue.Guid == websiteGuid && ic.IsActive && activeSiteIds.Contains( ic.ChannelEntityId.Value ) )
                .Select( x => new ListItemBag() { Text = x.Name, Value = x.Guid.ToString() } )
                .OrderBy( m => m.Text )
                .ToList();

            return new DynamicComponentDefinitionBag
            {
                Url = requestContext.ResolveRockUrl( "~/Obsidian/Reporting/DataFilters/Person/websiteSessionFilter.obs" ),
                Options = new Dictionary<string, string>
                {
                    { "siteOptions", siteOptions.ToCamelCaseJson( false, true ) },
                }
            };
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetObsidianComponentData( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            var config = SelectionConfig.Parse( selection );

            if ( config == null )
            {
                return new Dictionary<string, string>();
            }

            var sites = InteractionChannelCache.GetMany( config.WebsiteIds ).Select( dv => dv.Guid );

            var pages = PageCache.GetMany( config.PageIds )
                .Select( dv => new PageRouteValueBag
                {
                    Page = new ListItemBag { Text = dv.InternalName, Value = dv.Guid.ToString() }
                } );

            return new Dictionary<string, string>
            {
                { "sites", sites.ToCamelCaseJson( false, true ) },
                { "comparisonType", config.ComparisonValue },
                { "count", selection.IsNullOrWhiteSpace() ? "" : config.ViewsCount.ToString() },
                { "dateRange", config.DelimitedDateRangeValues },
                { "pages", pages.ToCamelCaseJson( false, true ) },
            };
        }

        /// <inheritdoc/>
        public override string GetSelectionFromObsidianComponentData( Type entityType, Dictionary<string, string> data, RockContext rockContext, RockRequestContext requestContext )
        {
            var count = data.GetValueOrNull( "count" );
            if ( count.IsNullOrWhiteSpace() )
            {
                count = "1";
            }

            var siteGuids = data.GetValueOrNull( "sites" )?.FromJsonOrNull<List<Guid>>() ?? new List<Guid>();
            var siteIds = InteractionChannelCache.GetMany( siteGuids ).Select( dv => dv.Id ).ToList();

            var pageBags = data.GetValueOrNull( "pages" )?.FromJsonOrNull<List<PageRouteValueBag>>() ?? new List<PageRouteValueBag>();
            var pageGuids = pageBags.Select( x => x.Page?.Value?.AsGuid() ?? Guid.Empty ).ToList();
            var pageIds = PageCache.GetMany( pageGuids ).Select( dv => dv.Id ).ToList();

            var selectionConfig = new SelectionConfig
            {
                WebsiteIds = siteIds,
                ComparisonValue = data.GetValueOrDefault( "comparisonType", ComparisonType.EqualTo.ConvertToInt().ToString() ),
                ViewsCount = count.AsInteger(),
                DelimitedDateRangeValues = data.GetValueOrDefault( "dateRange", "All||||" ),
                PageIds = pageIds
            };

            return selectionConfig.ToJson();
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Gets the user-friendly title used to identify the filter component.
        /// </summary>
        /// <param name="entityType">The System Type of the entity to which the filter will be applied.</param>
        /// <returns>
        /// The name of the filter.
        /// </returns>
        /// <exception cref="System.NotImplementedException"></exception>
        public override string GetTitle( Type entityType )
        {
            return "Site Session";
        }

        /// <summary>
        /// Formats the selection on the client-side.  When the filter is collapsed by the user, the Filterfield control
        /// will set the description of the filter to whatever is returned by this property.  If including script, the
        /// controls parent container can be referenced through a '$content' variable that is set by the control before
        /// referencing this property.
        /// </summary>
        /// <param name="entityType">The System Type of the entity to which the filter will be applied.</param>
        /// <returns>
        /// The client format script.
        /// </returns>
        public override string GetClientFormatSelection( Type entityType )
        {
            return @"
function() {

    var result = 'Interactions';

    var websiteNames = $('.js-websites', $content).find(':selected');
    if ( websiteNames.length > 0 ) {
        var websiteNamesDelimitedList = websiteNames.map(function() {{ return $(this).text() }}).get().join(', ');
        result += "" with: "" + websiteNamesDelimitedList +""."";
    }

    var dateRangeText = $('.js-slidingdaterange-text-value', $content).val();
    if( dateRangeText ) {{
        result +=  "" Date Range: "" + dateRangeText
    }}

    let pagePicker = document.querySelector('.js-pages');
    let selectedNames = pagePicker.querySelector('.js-item-name-value').value;

    if(selectedNames){
        result += "" on pages: "" + selectedNames +""."";
    }

    return result;
}
";
        }

        /// <summary>
        /// Provides a user-friendly description of the specified filter values.
        /// </summary>
        /// <param name="entityType">The System Type of the entity to which the filter will be applied.</param>
        /// <param name="selection">A formatted string representing the filter settings.</param>
        /// <returns>
        /// A string containing the user-friendly description of the settings.
        /// </returns>
        public override string FormatSelection( Type entityType, string selection )
        {
            var selectionConfig = SelectionConfig.Parse( selection );

            var result = "Interactions";

            if ( selectionConfig != null )
            {
                var comparisonType = selectionConfig.ComparisonValue.ConvertToEnumOrNull<ComparisonType>();
                result = comparisonType == null ? "Interactions" : $"{comparisonType.ConvertToString()} {selectionConfig.ViewsCount} Interactions";

                if ( selectionConfig.WebsiteIds != null && selectionConfig.WebsiteIds.Count > 0 )
                {
                    var websiteNames = new List<string>();
                    foreach ( var websiteId in selectionConfig.WebsiteIds )
                    {
                        var interactionChannel = InteractionChannelCache.Get( websiteId );
                        if ( interactionChannel != null )
                        {
                            websiteNames.Add( interactionChannel.Name );
                        }
                    }

                    result += string.Format( " with : {0}.", websiteNames.AsDelimited( "," ) );
                }

                if ( selectionConfig.DelimitedDateRangeValues.IsNotNullOrWhiteSpace() )
                {
                    var dateRangeString = SlidingDateRangePicker.FormatDelimitedValues( selectionConfig.DelimitedDateRangeValues );
                    if ( dateRangeString.IsNotNullOrWhiteSpace() )
                    {
                        result += $" Date Range: {dateRangeString}";
                    }
                }

                if ( selectionConfig.PageIds != null && selectionConfig.PageIds.Count > 0 )
                {
                    var pages = new List<string>();
                    foreach ( var pageId in selectionConfig.PageIds )
                    {
                        var page = PageCache.Get( pageId );
                        if ( page != null )
                        {
                            pages.Add( page.InternalName );
                        }
                    }

                    result += string.Format( " on pages: {0}.", pages.AsDelimited( "," ) );
                }
            }

            return result;
        }

#if NETFRAMEWORK

        /// <summary>
        /// Creates the model representation of the child controls used to display and edit the filter settings.
        /// Implement this version of CreateChildControls if your DataFilterComponent works the same in all filter modes
        /// </summary>
        /// <param name="entityType">The System Type of the entity to which the filter will be applied.</param>
        /// <param name="filterControl">The control that serves as the container for the filter controls.</param>
        /// <returns>
        /// The array of new controls created to implement the filter.
        /// </returns>
        public override Control[] CreateChildControls( Type entityType, FilterField filterControl )
        {
            var controls = new List<Control>();
            var rockContext = RockApp.Current.CreateRockContext();

            var ddlIntegerCompare = ComparisonHelper.ComparisonControl( ComparisonHelper.NumericFilterComparisonTypes | ComparisonType.StartsWith );
            ddlIntegerCompare.ID = string.Format( "{0}_{1}", filterControl.ID, "ddlIntegerCompare" );
            ddlIntegerCompare.AddCssClass( "js-filter-compare" );
            filterControl.Controls.Add( ddlIntegerCompare );
            controls.Add( ddlIntegerCompare );

            var numberBox = new NumberBox();
            numberBox.ID = string.Format( "{0}_{1}", filterControl.ID, "numberBox" );
            numberBox.AddCssClass( "js-filter-control" );
            filterControl.Controls.Add( numberBox );
            controls.Add( numberBox );

            numberBox.FieldName = "Count";

            var sessionsLabel = new Label();
            sessionsLabel.Text = " sessions on the ";
            filterControl.Controls.Add( sessionsLabel );
            controls.Add( sessionsLabel );

            var rlbWebsites = new RockListBox();
            rlbWebsites.ID = filterControl.GetChildControlInstanceName( "rlbWebsites" );
            rlbWebsites.CssClass = "js-websites";
            rlbWebsites.Items.Clear();
            rlbWebsites.Items.AddRange( GetInteractionChannelListItems( rockContext ).ToArray() );
            filterControl.Controls.Add( rlbWebsites );
            controls.Add( rlbWebsites );

            var websitesLabel = new Label();
            websitesLabel.Text = " site(s) ";
            filterControl.Controls.Add( websitesLabel );
            controls.Add( websitesLabel );

            var dateRangeLabel = new Label();
            dateRangeLabel.Text = " in the following date range ";
            filterControl.Controls.Add( dateRangeLabel );
            controls.Add( dateRangeLabel );

            // Date Started
            var slidingDateRangePicker = new SlidingDateRangePicker();
            slidingDateRangePicker.ID = filterControl.GetChildControlInstanceName( "slidingDateRangePicker" );
            slidingDateRangePicker.AddCssClass( "js-sliding-date-range" );
            slidingDateRangePicker.Label = "Date Started";
            slidingDateRangePicker.Help = "The date range within which the site page was viewed";
            slidingDateRangePicker.Required = false;
            filterControl.Controls.Add( slidingDateRangePicker );
            controls.Add( slidingDateRangePicker );

            var optionallyLabel = new Label();
            optionallyLabel.Text = " optionally limited to the following pages ";
            filterControl.Controls.Add( optionallyLabel );
            controls.Add( optionallyLabel );

            var ppPages = new PagePicker();
            ppPages.ID = filterControl.GetChildControlInstanceName( "ppPages" );
            ppPages.AllowMultiSelect = true;
            ppPages.CssClass = "js-pages";
            filterControl.Controls.Add( ppPages );
            controls.Add( ppPages );

            return controls.ToArray();
        }

        private List<ListItem> GetInteractionChannelListItems( RockContext rockContext )
        {
            var websiteGuid = SystemGuid.DefinedValue.INTERACTIONCHANNELTYPE_WEBSITE.AsGuid();
            var activeSiteIds = SiteCache.All().Where( s => s.IsActive ).Select( s => s.Id );

            var channels = new InteractionChannelService( rockContext )
                .Queryable()
                .Where( ic => ic.ChannelTypeMediumValue.Guid == websiteGuid && ic.IsActive && activeSiteIds.Contains( ic.ChannelEntityId.Value ) )
                .Select( ic => new ListItem() { Text = ic.Name, Value = ic.Id.ToString() } )
                .ToList();

            return channels.OrderBy( m => m.Text ).ToList();
        }

        /// <summary>
        /// Renders the child controls used to display and edit the filter settings for HTML presentation.
        /// Implement this version of RenderControls if your DataFilterComponent works the same in all FilterModes
        /// </summary>
        /// <param name="entityType">The System Type of the entity to which the filter will be applied.</param>
        /// <param name="filterControl">The control that serves as the container for the controls being rendered.</param>
        /// <param name="writer">The writer being used to generate the HTML for the output page.</param>
        /// <param name="controls">The model representation of the child controls for this component.</param>
        public override void RenderControls( Type entityType, FilterField filterControl, HtmlTextWriter writer, Control[] controls )
        {
            DropDownList ddlCompare = controls[0] as DropDownList;
            NumberBox nbValue = controls[1] as NumberBox;
            Label sessionsLabel = controls[2] as Label;
            RockListBox rlbWebsites = controls[3] as RockListBox;
            Label websitesLabel = controls[4] as Label;
            Label dateRangeLabel = controls[5] as Label;
            SlidingDateRangePicker slidingDateRangePicker = controls[6] as SlidingDateRangePicker;
            Label optionallyLabel = controls[7] as Label;
            PagePicker ppPages = controls[8] as PagePicker;

            writer.AddAttribute( "class", "row" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div ); // row

            writer.AddAttribute( "class", "col-md-3" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div ); // ddlCompare
            ddlCompare.RenderControl( writer );
            writer.RenderEndTag();

            writer.AddAttribute( "class", "col-md-1" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div ); // nbValue
            nbValue.RenderControl( writer );
            writer.RenderEndTag();

            writer.AddAttribute( "class", "col-md-2 mt-1" );
            sessionsLabel.RenderControl( writer ); // sessionsLabel

            writer.AddAttribute( "class", "col-md-5" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div ); // websites
            rlbWebsites.RenderControl( writer );
            writer.RenderEndTag();

            writer.AddAttribute( "class", "col-md-1 mt-1" );
            websitesLabel.RenderControl( writer ); // websitesLabel

            writer.RenderEndTag();  // row

            writer.AddAttribute( "class", "row mt-3" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div ); // second row

            writer.AddAttribute( "class", "col-md-3 mt-4" );
            dateRangeLabel.RenderControl( writer ); // dateRangeLabel

            slidingDateRangePicker.RenderControl( writer ); // dateRange

            writer.RenderEndTag();  // third row

            writer.AddAttribute( "class", "row mt-3" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div ); // second row

            writer.AddAttribute( "class", "col-md-4 mt-1" );
            optionallyLabel.RenderControl( writer ); // optionallyLabel

            writer.AddAttribute( "class", "col-md-6" );
            writer.RenderBeginTag( HtmlTextWriterTag.Div ); // websites
            ppPages.RenderControl( writer );
            writer.RenderEndTag();

            writer.RenderEndTag();  // third row
        }

        /// <summary>
        /// Gets the selection.
        /// Implement this version of GetSelection if your DataFilterComponent works the same in all FilterModes
        /// </summary>
        /// <param name="entityType">The System Type of the entity to which the filter will be applied.</param>
        /// <param name="controls">The collection of controls used to set the filter values.</param>
        /// <returns>
        /// A formatted string representing the filter settings.
        /// </returns>
        public override string GetSelection( Type entityType, Control[] controls )
        {
            DropDownList ddlCompare = controls[0] as DropDownList;
            NumberBox nbValue = controls[1] as NumberBox;
            RockListBox rlbWebsites = controls[3] as RockListBox;
            SlidingDateRangePicker dateRange = controls[6] as SlidingDateRangePicker;
            PagePicker ppPages = controls[8] as PagePicker;

            var selectionConfig = new SelectionConfig();
            selectionConfig.ComparisonValue = ddlCompare.SelectedValue;
            selectionConfig.DelimitedDateRangeValues = dateRange.DelimitedValues;
            selectionConfig.PageIds = ppPages.SelectedIds.ToList();
            selectionConfig.ViewsCount = nbValue.IntegerValue ?? 1;
            selectionConfig.WebsiteIds = rlbWebsites.SelectedValuesAsInt;

            return selectionConfig.ToJson();
        }

        /// <summary>
        /// Sets the selection.
        /// Implement this version of SetSelection if your DataFilterComponent works the same in all FilterModes
        /// </summary>
        /// <param name="entityType">Type of the entity.</param>
        /// <param name="controls">The controls.</param>
        /// <param name="selection">A formatted string representing the filter settings.</param>
        public override void SetSelection( Type entityType, Control[] controls, string selection )
        {
            var selectionConfig = SelectionConfig.Parse( selection );

            DropDownList ddlCompare = controls[0] as DropDownList;
            NumberBox nbValue = controls[1] as NumberBox;
            RockListBox rlbWebsites = controls[3] as RockListBox;
            SlidingDateRangePicker dateRange = controls[6] as SlidingDateRangePicker;
            PagePicker ppPages = controls[8] as PagePicker;

            ddlCompare.SelectedValue = selectionConfig.ComparisonValue;
            nbValue.IntegerValue = selectionConfig.ViewsCount;
            rlbWebsites.SetValues( selectionConfig.WebsiteIds );
            dateRange.DelimitedValues = selectionConfig.DelimitedDateRangeValues;
            ppPages.SetValues( selectionConfig.PageIds );
        }

#endif

        /// <inheritdoc/>
        public override bool IsSelectionAuthorizedForEdit( Type entityType, string selection, Rock.Model.Person person )
        {
            if ( selection.IsNullOrWhiteSpace() )
            {
                return true;
            }

            var selectionConfig = SelectionConfig.Parse( selection );

            if ( !AreWebsitesViewable( selectionConfig.WebsiteIds, person ) )
            {
                return false;
            }

            foreach ( var pageId in selectionConfig.PageIds ?? new List<int>() )
            {
                var page = PageCache.Get( pageId );

                if ( page != null && !page.IsAuthorized( Rock.Security.Authorization.VIEW, person ) )
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Determines whether the person may view every website the selection names.
        /// </summary>
        /// <param name="websiteIds">The website identifiers from the selection.</param>
        /// <param name="person">The person who is editing the filter.</param>
        /// <returns><c>true</c> if every website that still exists is one the person is authorized to view; otherwise <c>false</c>.</returns>
        private static bool AreWebsitesViewable( List<int> websiteIds, Rock.Model.Person person )
        {
            var websiteMediumValueId = DefinedValueCache.Get( SystemGuid.DefinedValue.INTERACTIONCHANNELTYPE_WEBSITE.AsGuid() )?.Id;

            /*
                12/08/26 - JMH

                The picker stores interaction channel ids, but GetExpression matches them against
                site ids. Each id is checked both ways, as the site with that id and as a website
                channel and its site, so whichever reading the expression uses is covered.

                Reason: The stored ids are read as two different record types.
            */
            foreach ( var websiteId in websiteIds ?? new List<int>() )
            {
                var siteWithSameId = SiteCache.Get( websiteId );

                if ( siteWithSameId != null && !siteWithSameId.IsAuthorized( Rock.Security.Authorization.VIEW, person ) )
                {
                    return false;
                }

                var channel = InteractionChannelCache.Get( websiteId );

                if ( channel == null )
                {
                    continue;
                }

                if ( channel.ChannelTypeMediumValueId != websiteMediumValueId )
                {
                    return false;
                }

                var site = channel.ChannelEntityId.HasValue ? SiteCache.Get( channel.ChannelEntityId.Value ) : null;

                if ( site != null && !site.IsAuthorized( Rock.Security.Authorization.VIEW, person ) )
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Creates a Linq Expression that can be applied to an IQueryable to filter the result set.
        /// </summary>
        /// <param name="entityType">The type of entity in the result set.</param>
        /// <param name="serviceInstance">A service instance that can be queried to obtain the result set.</param>
        /// <param name="parameterExpression">The input parameter that will be injected into the filter expression.</param>
        /// <param name="selection">A formatted string representing the filter settings.</param>
        /// <returns>
        /// A Linq Expression that can be used to filter an IQueryable.
        /// </returns>
        /// <exception cref="System.NotImplementedException"></exception>
        public override Expression GetExpression( Type entityType, IService serviceInstance, ParameterExpression parameterExpression, string selection )
        {
            var selectionConfig = SelectionConfig.Parse( selection );
            var comparisonType = selectionConfig.ComparisonValue.ConvertToEnumOrNull<ComparisonType>();
            var rockContext = ( RockContext ) serviceInstance.Context;

            IQueryable<Rock.Model.Interaction> interactionQry;

            /*
                10/30/2025 - NA

                This filter, along with the WebsitePageViewFilter, stores InteractionChannelIds
                ("WebsiteIds") in its configuration. However, the methods GetPageViewsByPage()
                and GetPageViewsBySite() expect Site.Id values, not InteractionChannelIds.
                Therefore, we convert the stored ChannelIds to SiteIds using the ChannelEntityId
                of each InteractionChannel.

                Reason: Ensures compatibility with existing DataViewFilter configuration data.
            */
            var siteIds = InteractionChannelCache.GetMany( selectionConfig.WebsiteIds )
                .Select( ic => ic.ChannelEntityId )
                .Where( id => id.HasValue )
                .Select( id => id.Value )
                .Distinct()
                .ToArray();

            if ( selectionConfig.PageIds.Count > 0 )
            {
                interactionQry = new InteractionService( rockContext ).GetPageViewsByPage( siteIds, selectionConfig.PageIds.ToArray() );
            }
            else
            {
                interactionQry = new InteractionService( rockContext ).GetPageViewsBySite( siteIds );
            }

            if ( selectionConfig.DelimitedDateRangeValues.IsNotNullOrWhiteSpace() )
            {
                var dateRange = SlidingDateRangePicker.CalculateDateRangeFromDelimitedValues( selectionConfig.DelimitedDateRangeValues );
                if ( dateRange.Start.HasValue )
                {
                    interactionQry = interactionQry.Where( n => n.InteractionDateTime >= dateRange.Start.Value );
                }

                if ( dateRange.End.HasValue )
                {
                    interactionQry = interactionQry.Where( n => n.InteractionDateTime <= dateRange.End.Value );
                }
            }

            var personQry = new PersonService( rockContext ).Queryable();

            if ( comparisonType != null )
            {
                switch ( comparisonType )
                {
                    case ComparisonType.EqualTo:
                        personQry = personQry.Where( p => interactionQry.Where( i => i.PersonAlias.PersonId == p.Id ).GroupBy( a => a.InteractionSessionId ).Count() == selectionConfig.ViewsCount );
                        break;
                    case ComparisonType.LessThan:
                        personQry = personQry.Where( p => interactionQry.Where( i => i.PersonAlias.PersonId == p.Id ).GroupBy( a => a.InteractionSessionId ).Count() < selectionConfig.ViewsCount );
                        break;
                    case ComparisonType.LessThanOrEqualTo:
                        personQry = personQry.Where( p => interactionQry.Where( i => i.PersonAlias.PersonId == p.Id ).GroupBy( a => a.InteractionSessionId ).Count() <= selectionConfig.ViewsCount );
                        break;
                    case ComparisonType.GreaterThan:
                        personQry = personQry.Where( p => interactionQry.Where( i => i.PersonAlias.PersonId == p.Id ).GroupBy( a => a.InteractionSessionId ).Count() > selectionConfig.ViewsCount );
                        break;
                    case ComparisonType.GreaterThanOrEqualTo:
                        personQry = personQry.Where( p => interactionQry.Where( i => i.PersonAlias.PersonId == p.Id ).GroupBy( a => a.InteractionSessionId ).Count() >= selectionConfig.ViewsCount );
                        break;
                }
            }

            return FilterExpressionExtractor.Extract<Rock.Model.Person>( personQry, parameterExpression, "p" );
        }

        #endregion

        /// <summary>
        /// Get and set the filter settings from DataViewFilter.Selection
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         <strong>
        ///         You CANNOT change these property names unless you also
        ///         write a migration to change them for all the saved values in
        ///         the Selection column of the DataViewFilter table.
        ///         </strong>
        ///     </para>
        /// </remarks>
        protected class SelectionConfig
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="SelectionConfig"/> class.
            /// </summary>
            public SelectionConfig()
            {
            }

            /// <summary>
            /// Gets or sets the InteractionChannel Ids for the corresponding
            /// SiteIds.
            /// </summary>
            /// <value>
            /// A list of InteractionChannelIds
            /// </value>
            /// <remarks>
            /// FYI: The InteractionChannel.ChannelEntityId holds the value of the SiteId.
            /// </remarks>
            public List<int> WebsiteIds { get; set; }

            /// <summary>
            /// Gets or sets list of PageIds to match.
            /// </summary>
            /// <value>
            /// A list of PageIds
            /// </value>
            public List<int> PageIds { get; set; }

            /// <summary>
            /// Gets a pipe delimited string of the property values. This is to use the SlidingDateRangePicker's existing logic.
            /// </summary>
            /// <value>
            /// The delimited values.
            /// </value>
            public string DelimitedDateRangeValues { get; set; }

            /// <summary>
            /// Gets or sets the minimum count.
            /// </summary>
            /// <value>
            /// The minimum count.
            /// </value>
            public int ViewsCount { get; set; }

            /// <summary>
            /// The date range comparison value
            /// </summary>
            public string ComparisonValue { get; set; }

            /// <summary>
            /// Parses the specified selection from a JSON or delimited string.
            /// </summary>
            /// <param name="selection">The selection.</param>
            /// <returns></returns>
            public static SelectionConfig Parse( string selection )
            {
                return selection.FromJsonOrNull<SelectionConfig>() ?? new SelectionConfig();
            }
        }
    }
}
