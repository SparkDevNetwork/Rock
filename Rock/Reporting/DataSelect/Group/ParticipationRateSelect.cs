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
using System.Web.UI.WebControls;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Reporting.DataSelect.Group
{
    /// <summary>
    /// A Report Field that shows the number of Group Members that also exist in a population defined by a Person Data View.
    /// </summary>
    [Description( "Shows the number of Group Members that are participating from a set of candidates defined by a Person Data View" )]
    [Export( typeof( DataSelectComponent ) )]
    [ExportMetadata( "ComponentName", "Participation Rate" )]
    [Rock.SystemGuid.EntityTypeGuid( "A09DEA74-82ED-41F7-8A1E-AAC771DEC692" )]
    public class ParticipationRateSelect : DataSelectComponent
    {
        #region Properties

        /// <summary>
        /// Gets the name of the entity type. Filter should be an empty string
        /// if it applies to all entities
        /// </summary>
        /// <value>
        /// The name of the entity type.
        /// </value>
        public override string AppliesToEntityType
        {
            get
            {
                return typeof( Rock.Model.Group ).FullName;
            }
        }

        /// <summary>
        /// Gets the section that this will appear in in the Field Selector
        /// </summary>
        /// <value>
        /// The section.
        /// </value>
        public override string Section
        {
            get
            {
                return "Statistics";
            }
        }

        /// <summary>
        /// The PropertyName of the property in the anonymous class returned by the SelectExpression
        /// </summary>
        /// <value>
        /// The name of the column property.
        /// </value>
        public override string ColumnPropertyName
        {
            get
            {
                return "Participation Rate";
            }
        }

        /// <summary>
        /// Gets the type of the column field.
        /// </summary>
        /// <value>
        /// The type of the column field.
        /// </value>
        public override Type ColumnFieldType
        {
            get { return typeof( decimal? ); }
        }

        /// <summary>
        /// Gets the default column header text.
        /// </summary>
        /// <value>
        /// The default column header text.
        /// </value>
        public override string ColumnHeaderText
        {
            get
            {
                return "Participation Rate";
            }
        }

        #endregion

        #region Configuration

        /// <inheritdoc/>
        public override DynamicComponentDefinitionBag GetComponentDefinition( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            var options = new Dictionary<string, string>();

            var measureTypeOptions = new List<ListItemBag>
            {
                new ListItemBag{ Text = "Number of Participants in Group", Value = MeasureTypeSpecifier.NumberOfParticipants.ToString() },
                new ListItemBag{ Text = "Participation Rate of Group", Value = MeasureTypeSpecifier.ParticipationRateOfGroup.ToString() },
                new ListItemBag{ Text = "Participation Rate of Candidates", Value = MeasureTypeSpecifier.ParticipationRateOfCandidates.ToString() },
            };

            options.AddOrReplace( "measureTypeOptions", measureTypeOptions.ToCamelCaseJson( false, true ) );

            return new DynamicComponentDefinitionBag
            {
                Url = requestContext.ResolveRockUrl( "~/Obsidian/Reporting/DataSelects/Group/participationRateSelect.obs" ),
                Options = options,
            };
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetObsidianComponentData( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            var selectionSettings = new ParticipationRateSelectSettings( selection );

            var dataViewGuid = selectionSettings.DataViewGuid;
            var dataView = new ListItemBag();

            if ( dataViewGuid.HasValue )
            {
                dataView = DataViewCache.Get( dataViewGuid.Value )?.ToListItemBag();
            }

            var data = new Dictionary<string, string>
            {
                ["dataView"] = dataView?.ToCamelCaseJson( false, true ),
                ["measureType"] = selectionSettings.MeasureType.ToString()
            };

            return data;
        }

        /// <inheritdoc/>
        public override string GetSelectionFromObsidianComponentData( Type entityType, Dictionary<string, string> data, RockContext rockContext, RockRequestContext requestContext )
        {
            var selectionSettings = new ParticipationRateSelectSettings();

            selectionSettings.DataViewGuid = data.GetValueOrNull( "dataView" )?.FromJsonOrNull<ListItemBag>()?.Value?.AsGuidOrNull();
            selectionSettings.ParseMeasureType( data.GetValueOrNull( "measureType" ) );

            return selectionSettings.ToSelectionString();
        }

        #endregion

        #region Methods

        /// <summary>
        /// Gets the title.
        /// </summary>
        /// <param name="entityType"></param>
        /// <returns></returns>
        /// <value>
        /// The title.
        /// </value>
        public override string GetTitle( Type entityType )
        {
            return "Participation Rate";
        }

        /// <summary>
        /// Gets the expression.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="entityIdProperty">The entity identifier property.</param>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        /// <exception cref="System.Exception">
        /// Filter issue(s): One of the filters contains a circular reference to the Data View itself.
        /// or
        /// Filter issue(s):  + errorMessages.AsDelimited( ;  )
        /// </exception>
        public override Expression GetExpression( RockContext context, MemberExpression entityIdProperty, string selection )
        {
            var settings = new ParticipationRateSelectSettings( selection );

            if ( !settings.IsValid() )
            {
                return this.GetDefaultSelectExpression( context, entityIdProperty );
            }

            // Get the Person Data View that defines the set of candidates from which matching Group Members can be selected.
            DataView dataView = null;

            if ( settings.DataViewGuid.HasValue )
            {
                var dsService = new DataViewService( context );

                dataView = dsService.Get( settings.DataViewGuid.Value );

                // Verify that there is not a child filter that uses this view (would result in stack-overflow error)
                if ( dsService.IsViewInFilter( dataView.Id, dataView.DataViewFilter ) )
                {
                    throw new Exception( "Filter issue(s): One of the filters contains a circular reference to the Data View itself." );
                }
            }

            if ( dataView == null
                || dataView.DataViewFilter == null )
            {
                return this.GetDefaultSelectExpression( context, entityIdProperty );
            }

            // Evaluate the Data View that defines the candidate population.
            var personService = new PersonService( context );

            var personQuery = personService.Queryable();

            var paramExpression = personService.ParameterExpression;

            var whereExpression = dataView.GetExpression( personService, paramExpression );

            personQuery = personQuery.Where( paramExpression, whereExpression, null );

            var populationIds = personQuery.Select( x => x.Id );

            // Construct the Query to return the measure of matches for each Group.
            IQueryable<decimal> resultQuery;

            switch ( settings.MeasureType )
            {
                case MeasureTypeSpecifier.ParticipationRateOfGroup:
                    {
                        // Percentage of Group Members that are also in the candidate population.
                        resultQuery = new GroupService( context ).Queryable()
                                                                 .Select( p => ( p.Members.Count == 0 ) ? 0 : ( ( decimal ) p.Members.Count( a => ( populationIds.Contains( a.PersonId ) ) ) / ( decimal ) p.Members.Count ) * 100 );
                    }
                    break;
                case MeasureTypeSpecifier.ParticipationRateOfCandidates:
                    {
                        // Percentage of candidate population that are also Group Members.
                        decimal populationCount = populationIds.Count();

                        resultQuery = new GroupService( context ).Queryable()
                                                                 .Select( p => ( p.Members.Count == 0 ) ? 0 : ( ( decimal ) p.Members.Count( a => ( populationIds.Contains( a.PersonId ) ) ) / populationCount ) * 100 );
                    }
                    break;
                case MeasureTypeSpecifier.NumberOfParticipants:
                default:
                    {
                        // Number
                        resultQuery = new GroupService( context ).Queryable()
                                                                 .Select( p => ( decimal ) p.Members.Count( a => populationIds.Contains( a.PersonId ) ) );
                    }
                    break;
            }

            var selectExpression = SelectExpressionExtractor.Extract( resultQuery, entityIdProperty, "p" );

            return selectExpression;
        }

        private Expression GetDefaultSelectExpression( RockContext context, MemberExpression entityIdProperty )
        {
            var resultQuery = new GroupService( context ).Queryable().Select( p => ( decimal ) 0 );

            var selectExpression = SelectExpressionExtractor.Extract( resultQuery, entityIdProperty, "p" );

            return selectExpression;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Creates the child controls.
        /// </summary>
        /// <param name="parentControl"></param>
        /// <returns></returns>
        public override System.Web.UI.Control[] CreateChildControls( System.Web.UI.Control parentControl )
        {
            // Define Control: Person Data View Picker
            int entityTypeId = EntityTypeCache.Get( typeof( Rock.Model.Person ) ).Id;

            var dvpDataView = new DataViewItemPicker();
            dvpDataView.ID = string.Format( "{0}_ddlDataView", parentControl.ID );
            dvpDataView.Label = "Candidate Data View";
            dvpDataView.Help = "The Data View that returns the set of people from which participation in the Group is measured.";

            parentControl.Controls.Add( dvpDataView );

            dvpDataView.EntityTypeId = entityTypeId;

            RockDropDownList ddlFormat = new RockDropDownList();
            ddlFormat.ID = string.Format( "{0}_ddlFormat", parentControl.ID );
            ddlFormat.Label = "Measure Type";
            ddlFormat.Items.Add( new ListItem( "Number of Participants in Group", MeasureTypeSpecifier.NumberOfParticipants.ToString() ) );
            ddlFormat.Items.Add( new ListItem( "Participation Rate of Group", MeasureTypeSpecifier.ParticipationRateOfGroup.ToString() ) );
            ddlFormat.Items.Add( new ListItem( "Participation Rate of Candidates", MeasureTypeSpecifier.ParticipationRateOfCandidates.ToString() ) );
            parentControl.Controls.Add( ddlFormat );

            return new System.Web.UI.Control[] { dvpDataView, ddlFormat };
        }

        /// <summary>
        /// Gets the Guid of the data view that is referenced by a selection.
        /// </summary>
        /// <param name="selection">The selection.</param>
        /// <returns>The data view Guid, or <c>null</c>.</returns>
        [Rock.Attribute.RockInternal( "17.13" )]
        public Guid? GetRelatedDataViewGuid( string selection )
        {
            return new ParticipationRateSelectSettings( selection ?? string.Empty ).DataViewGuid;
        }

        /// <summary>
        /// Gets the selection.
        /// This is typically a string that contains the values selected with the Controls
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <returns></returns>
        public override string GetSelection( System.Web.UI.Control[] controls )
        {
            var dvpDataView = ( DataViewItemPicker ) controls[0];
            var ddlFormat = ( DropDownList ) controls[1];

            var settings = new ParticipationRateSelectSettings();

            settings.ParseMeasureType( ddlFormat.SelectedValue );
            settings.ParseDataViewId( dvpDataView.SelectedValue );

            return settings.ToSelectionString();
        }

        /// <summary>
        /// Sets the selection.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <param name="selection">The selection.</param>
        public override void SetSelection( System.Web.UI.Control[] controls, string selection )
        {
            var settings = new ParticipationRateSelectSettings( selection );

            if ( !settings.IsValid() )
            {
                return;
            }

            var dvpDataView = ( DataViewItemPicker ) controls[0];
            var ddlFormat = ( DropDownList ) controls[1];

            if ( settings.DataViewGuid.HasValue )
            {
                var dsService = new DataViewService( RockApp.Current.CreateRockContext() );

                var dataView = dsService.Get( settings.DataViewGuid.Value );

                dvpDataView.SetValue( dataView );
            }

            ddlFormat.SelectedValue = settings.MeasureType.ToString();
        }
#endif

        #endregion

        #region Settings

        private enum MeasureTypeSpecifier
        {
            NumberOfParticipants = 0,
            ParticipationRateOfGroup = 1,
            ParticipationRateOfCandidates = 2
        }

        /// <summary>
        ///     Settings for the Data Select Component "Group Participation Rate".
        /// </summary>
        private class ParticipationRateSelectSettings
        {
            public MeasureTypeSpecifier MeasureType = MeasureTypeSpecifier.NumberOfParticipants;
            public Guid? DataViewGuid;

            public ParticipationRateSelectSettings()
            {
                //
            }

            public ParticipationRateSelectSettings( string settingsString )
            {
                FromSelectionString( settingsString );
            }

            public bool IsValid()
            {
                return ( DataViewGuid.HasValue );
            }

            /// <summary>
            ///     Set values from a string representation of the settings.
            /// </summary>
            /// <param name="selectionString"></param>
            public void FromSelectionString( string selectionString )
            {
                var selectionValues = selectionString.Split( '|' );

                // If selection string is invalid, ignore.
                if ( selectionValues.Length < 2 )
                {
                    return;
                }

                DataViewGuid = selectionValues[0].AsGuidOrNull();

                this.ParseMeasureType( selectionValues[1] );
            }

            public void ParseMeasureType( string measureTypeName )
            {
                if ( measureTypeName != null )
                {
                    Enum.TryParse( measureTypeName, true, out MeasureType );
                }
                else
                {
                    MeasureType = MeasureTypeSpecifier.NumberOfParticipants;
                }
            }

            public void ParseDataViewId( string dataViewId )
            {
                var id = dataViewId.AsIntegerOrNull();

                if ( id != null )
                {
                    var dsService = new DataViewService( RockApp.Current.CreateRockContext() );

                    var dataView = dsService.Get( id.Value );

                    DataViewGuid = dataView.Guid;
                }
                else
                {
                    DataViewGuid = null;
                }
            }

            public string ToSelectionString()
            {
                return DataViewGuid + "|" + ( ( int ) MeasureType );
            }
        }

        #endregion
    }
}
