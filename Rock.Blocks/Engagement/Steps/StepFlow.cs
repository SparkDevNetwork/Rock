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
using System.Data;
using System.Linq;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.ViewModels.Blocks.Engagement.Steps;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Blocks.Engagement.Steps
{
    /// <summary>
    /// An example block.
    /// </summary>
    /// <seealso cref="Rock.Blocks.RockBlockType" />

    [DisplayName( "Step Flow" )]
    [Category( "Steps" )]
    [Description( "Show the flow of individuals as they move through different steps in a given step program." )]
    [IconCssClass( "ti ti-users" )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    [IntegerField(
        "Node Width",
        Key = AttributeKey.NodeWidth,
        Description = "How many pixels wide should the nodes be?",
        DefaultValue = "12",
        Order = 1 )]

    [IntegerField(
        "Node Vertical Spacing",
        Key = AttributeKey.NodeVerticalSpacing,
        Description = "How many pixels should separate the nodes vertically?",
        DefaultValue = "12",
        Order = 2 )]

    [IntegerField(
        "Chart Width",
        Key = AttributeKey.ChartWidth,
        Description = "How many pixels wide should the chart be?",
        DefaultValue = "1200",
        Order = 3 )]

    [IntegerField(
        "Chart Height",
        Key = AttributeKey.ChartHeight,
        Description = "How many pixels tall should the chart be?",
        DefaultValue = "900",
        Order = 4 )]

    [LavaField(
        "Chart Footer Lava Template",
        Key = AttributeKey.FooterLavaTemplate,
        Description = "Format the labels for each legend item at the foot of the chart using Lava.",
        DefaultValue = "<div class=\"flow-legend\">\n" +
            "{% for stepItem in Steps %}\n" +
            "    <div class=\"flow-key\">\n" +
            "        <span class=\"color\" style=\"background-color:{{stepItem.Color | Escape}};\"></span>\n" +
            "        <span>{{forloop.index}}. {{stepItem.StepName | Escape}}</span>\n" +
            "    </div>\n" +
            "{% endfor %}\n" +
            "</div>",
        Order = 5 )]

    #endregion Block Attributes

    [Rock.SystemGuid.EntityTypeGuid( "308D8252-7712-4A45-8DE4-737C3EEAEA8F" )]
    [Rock.SystemGuid.BlockTypeGuid( "2B4E0128-BCDF-48BF-AEC9-85001169DA3E" )]
    public class StepFlow : RockBlockType
    {
        #region Attribute Keys

        private static class AttributeKey
        {
            public const string NodeWidth = "NodeWidth";
            public const string NodeVerticalSpacing = "NodeVerticalSpacing";
            public const string ChartWidth = "ChartWidth";
            public const string ChartHeight = "ChartHeight";
            public const string FooterLavaTemplate = "FooterLavaTemplate";
        }

        #endregion Attribute Keys

        #region PageParameterKeys

        private static class PageParameterKey
        {
            public const string StepProgramId = "ProgramId";
        }

        #endregion PageParameterKeys

        public List<ListItemBag> Campuses { get; set; }
        private int currentColorIndex = 0;

        // Fallback colors for step types that don't have their own configured HighlightColor. Each node in
        // this flow diagram is only distinguishable by color, so this cycles through the categorical
        // palette in sequence rather than a single flat color.
        private string[] defaultColors = { "--color-categorical-1", "--color-categorical-2", "--color-categorical-3", "--color-categorical-4", "--color-categorical-5", "--color-categorical-6", "--color-categorical-7", "--color-categorical-8" };

        #region Base Overrides

        /// <summary>
        /// Gets the property values that will be sent to the browser and available to the client side code as it initializes.
        /// </summary>
        /// <returns>
        /// A collection of string/object pairs.
        /// </returns>
        public override object GetObsidianBlockInitialization()
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var campusClientService = new Rock.ClientService.Core.Campus.CampusClientService( rockContext, RequestContext.CurrentPerson );
            Campuses = campusClientService.GetCampusesAsListItems();

            var Program = GetViewableStepProgram();
            var ProgramName = Program?.Name ?? "";
            var StepTypeCount = Program?.StepTypes?.Count;

            List<StepTypeCache> stepTypes = Program?.StepTypes ?? new List<StepTypeCache>();
            var lavaNodes = new List<Object>();
            int order = 0;

            foreach ( StepTypeCache step in stepTypes )
            {
                lavaNodes.Add( new
                {
                    Key = ++order,
                    StepName = step.Name,
                    Color = step.HighlightColor.IsNotNullOrWhiteSpace() ? step.HighlightColor : GetNextDefaultColor()
                } );
            }

            string lavaTemplate = GetAttributeValue( AttributeKey.FooterLavaTemplate );
            var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( null );
            mergeFields.Add( "Steps", lavaNodes );
            var legendHtml = lavaTemplate.ResolveMergeFields( mergeFields );

            return new StepFlowInitializationBox
            {
                Campuses = Campuses,
                NodeWidth = GetAttributeValue( AttributeKey.NodeWidth ).AsInteger(),
                NodeVerticalSpacing = GetAttributeValue( AttributeKey.NodeVerticalSpacing ).AsInteger(),
                ChartWidth = GetAttributeValue( AttributeKey.ChartWidth ).AsInteger(),
                ChartHeight = GetAttributeValue( AttributeKey.ChartHeight ).AsInteger(),
                ProgramName = ProgramName,
                StepTypeCount = StepTypeCount,
                LegendHtml = legendHtml
            };
        }

        #endregion Base Overloads

        #region Block Actions

        /// <summary>
        /// Block action to get the data for the diagram
        /// </summary>
        /// <param name="dateRange">Filter dataset to only include steps that took place within this date range.</param>
        /// <param name="maxLevels">The maximum number of levels for any one person to complete</param>
        /// <param name="campus">The campus where the steps take place</param>
        /// <returns></returns>
        [BlockAction]
        public BlockActionResult GetData( SlidingDateRangeBag dateRange, int maxLevels, Guid campus )
        {
            var program = GetViewableStepProgram();

            if ( program == null )
            {
                return ActionForbidden( "Not authorized to view this Step Program." );
            }

            List<StepTypeCache> stepTypes = program.StepTypes;
            var nodeResults = new List<SankeyDiagramNodeBag>();
            int order = 0;

            foreach ( StepTypeCache step in stepTypes )
            {
                nodeResults.Add( new SankeyDiagramNodeBag
                {
                    Id = step.Id,
                    Order = ++order,
                    Name = step.Name,
                    Color = step.HighlightColor.IsNotNullOrWhiteSpace() ? step.HighlightColor : GetNextDefaultColor()
                } );
            }

            var parameters = GetParameters( program.Id, maxLevels, dateRange, campus );
            var flowEdgeData = new DbService( RockApp.Current.CreateRockContext() ).GetDataTableFromSqlCommand( "spSteps_StepFlow", System.Data.CommandType.StoredProcedure, parameters );
            var flowEdgeResults = new List<SankeyDiagramEdgeBag>();

            foreach ( DataRow flowEdgeRow in flowEdgeData.Rows )
            {
                int level = flowEdgeRow["Level"].ToIntSafe();
                int units = flowEdgeRow["StepCount"].ToIntSafe();
                int sourceId = flowEdgeRow["SourceStepTypeId"].ToIntSafe();
                int targetId = flowEdgeRow["TargetStepTypeId"].ToIntSafe();

                var source = stepTypes.FirstOrDefault( stepType => stepType.Id == sourceId );
                var target = stepTypes.FirstOrDefault( stepType => stepType.Id == targetId );

                flowEdgeResults.Add( new SankeyDiagramEdgeBag
                {
                    TargetId = targetId,
                    SourceId = sourceId,
                    Level = level,
                    Units = units,
                    Tooltip = level > 1 ? BuildTooltip( source, target, units, flowEdgeRow["AvgNumberOfDaysBetweenSteps"].ToIntSafe() ) : ""
                } );
            }

            return ActionOk( new StepFlowGetDataBag
            {
                Edges = flowEdgeResults,
                Nodes = nodeResults
            } );
        }

        #endregion Block Actions

        /// <summary>
        /// Gets the step program named by the page parameter when the current person may view it.
        /// </summary>
        /// <returns>The step program, or <c>null</c> if it does not exist or the current person is not authorized to view it.</returns>
        private StepProgramCache GetViewableStepProgram()
        {
            var program = StepProgramCache.Get( PageParameter( PageParameterKey.StepProgramId ), !PageCache.Layout.Site.DisablePredictableIds );

            return program != null && program.IsAuthorized( Rock.Security.Authorization.VIEW, RequestContext.CurrentPerson )
                ? program
                : null;
        }

        /// <summary>
        /// Get the parameters dictionary for sending in to the DB query
        /// </summary>
        /// <param name="stepProgramId">The identifier of the step program to show.</param>
        /// <param name="maxLevels">The maximum number of levels for any one person to complete</param>
        /// <param name="dateRangeStartDate">Filter dataset to only include steps that took place after this date.</param>
        /// <param name="dateRangeEndDate">Filter dataset to only include steps that took place before this date.</param>
        /// <param name="campusGuid">The campus where the steps take place</param>
        /// <returns></returns>
        private Dictionary<string, object> GetParameters( int stepProgramId, int maxLevels, SlidingDateRangeBag date, Guid campusGuid )
        {
            var parameters = new Dictionary<string, object>();

            // Generate a date range from the SlidingDateRangePicker's value
#if REVIEW_NETFRAMEWORK
            var testRange = new SlidingDateRangePicker
            {
                SlidingDateRangeMode = ( SlidingDateRangePicker.SlidingDateRangeType ) ( int ) date.RangeType,
                TimeUnit = ( SlidingDateRangePicker.TimeUnitType ) ( int ) ( date.TimeUnit ?? 0 ),
                NumberOfTimeUnits = date.TimeValue ?? 1,
                DateRangeModeStart = date.LowerDate?.DateTime,
                DateRangeModeEnd = date.UpperDate?.DateTime
            };

            var dateRange = testRange.SelectedDateRange;
#else
            var delimitedValues = SlidingDateRangePicker.GetDelimitedValues( ( SlidingDateRangePicker.SlidingDateRangeType ) ( int ) date.RangeType,
                ( SlidingDateRangePicker.TimeUnitType ) ( int ) ( date.TimeUnit ?? 0 ),
                date.TimeValue ?? 1,
                date.LowerDate?.DateTime,
                date.UpperDate?.DateTime );

            var dateRange = SlidingDateRangePicker.CalculateDateRangeFromDelimitedValues( delimitedValues );
#endif

            if ( dateRange.Start != null )
            {
                parameters.Add( "DateRangeStartDate", dateRange.Start );
            }
            else
            {
                parameters.Add( "DateRangeStartDate", DBNull.Value );
            }

            if ( dateRange.End != null )
            {
                parameters.Add( "DateRangeEndDate", dateRange.End );
            }
            else
            {
                parameters.Add( "DateRangeEndDate", DBNull.Value );
            }

            if ( maxLevels > 0 )
            {
                parameters.Add( "MaxLevels", maxLevels );
            }

            if ( campusGuid != null && campusGuid != Guid.Empty )
            {
                parameters.Add( "CampusId", CampusCache.GetId( campusGuid ) );
            }
            else
            {
                parameters.Add( "CampusId", DBNull.Value );
            }

            parameters.Add( "StepProgramId", stepProgramId );
            parameters.Add( "DataViewId", DBNull.Value );

            return parameters;
        }

        private string GetNextDefaultColor()
        {
            if ( currentColorIndex >= defaultColors.Length )
            {
                currentColorIndex = 0;
            }

            return defaultColors[currentColorIndex++];
        }

        private string BuildTooltip( StepTypeCache source, StepTypeCache target, int units, int? days )
        {
            string sourceName = ( source?.Name ?? "Unknown Source" ).EncodeHtml();
            string targetName = ( target?.Name ?? "Unknown Target" ).EncodeHtml();
            string dayString = days.HasValue ? days.Value.ToString() : "Unknown";

            return $"<p><strong>{sourceName} > {targetName}</strong></p>" +
                $"Steps Taken: {units}<br/>" +
                $"Avg Days Between Steps: {dayString}";
        }
    }
}
