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

using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.UI.Controls;

namespace Rock.Reporting.DataSelect.Group
{
    /// <summary>
    /// A Report Field that shows the number of Members in the Group with a specified Status or Role type.
    /// </summary>
    [Description( "Shows the number of Members in the Group with a specified Status or Role type" )]
    [Export( typeof( DataSelectComponent ) )]
    [ExportMetadata( "ComponentName", "Member Count" )]
    [Rock.SystemGuid.EntityTypeGuid( "45786F38-F50B-4FB2-8CEB-AFDCF42C5EB5" )]
    public class MemberCountSelect : DataSelectComponent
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
                return "Member Count";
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
            get { return typeof( int? ); }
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
                return "Member Count";
            }
        }

        #endregion

        #region Configuration

        /// <inheritdoc/>
        public override DynamicComponentDefinitionBag GetComponentDefinition( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            var memberTypes = new List<ListItemBag>
            {
                new ListItemBag { Text = "Leader", Value = "true" },
                new ListItemBag { Text = "Not Leader", Value = "false" }
            };

            var memberStatuses = new List<ListItemBag>();

            foreach ( GroupMemberStatus memberStatus in Enum.GetValues( typeof( GroupMemberStatus ) ) )
            {
                memberStatuses.Add( new ListItemBag { Text = memberStatus.ConvertToString(), Value = memberStatus.ConvertToInt().ToString() } );
            }

            var options = new Dictionary<string, string>
            {
                { "memberTypes", memberTypes.ToCamelCaseJson( false, true ) },
                { "memberStatuses", memberStatuses.ToCamelCaseJson( false, true ) },
            };

            return new DynamicComponentDefinitionBag
            {
                Url = requestContext.ResolveRockUrl( "~/Obsidian/Reporting/DataSelects/Group/memberCountSelect.obs" ),
                Options = options,
            };
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetObsidianComponentData( Type entityType, string selection, RockContext rockContext, RockRequestContext requestContext )
        {
            string[] selectionValues = selection.Split( '|' );

            return new Dictionary<string, string>
            {
                { "memberType", selectionValues.Length > 0 ? selectionValues[0] : string.Empty },
                { "memberStatus", selectionValues.Length > 1 ? selectionValues[1] : string.Empty }
            };
        }

        /// <inheritdoc/>
        public override string GetSelectionFromObsidianComponentData( Type entityType, Dictionary<string, string> data, RockContext rockContext, RockRequestContext requestContext )
        {
            return $"{data.GetValueOrDefault( "memberType", string.Empty )}|{data.GetValueOrDefault( "memberStatus", string.Empty )}";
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
            return "Member Count";
        }

        /// <summary>
        /// Gets the expression.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="entityIdProperty">The entity identifier property.</param>
        /// <param name="selection">The selection.</param>
        /// <returns></returns>
        public override Expression GetExpression( RockContext context, MemberExpression entityIdProperty, string selection )
        {
            var values = selection.Split( '|' );

            IQueryable<int> memberCountQuery;

            if ( values.Length >= 2 )
            {
                bool? isLeader = values[0].AsBooleanOrNull();
                GroupMemberStatus? memberStatusValue = ( GroupMemberStatus? ) values[1].AsIntegerOrNull();

                memberCountQuery = new GroupService( context ).Queryable()
                                                            .Select( p => p.Members.Where( a => !a.IsArchived ).Count( a =>
                                                                                         ( !memberStatusValue.HasValue || a.GroupMemberStatus == memberStatusValue )
                                                                                         && ( !isLeader.HasValue || ( a.GroupRole.IsLeader == isLeader.Value ) ) ) );
            }
            else
            {
                memberCountQuery = new GroupService( context ).Queryable().Select( p => ( int ) 0 );
            }

            var selectExpression = SelectExpressionExtractor.Extract( memberCountQuery, entityIdProperty, "p" );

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
            // Define Control: Is Leader?
            RockDropDownList ddlLeader = new RockDropDownList();
            ddlLeader.ID = string.Format( "{0}_ddlMemberType", parentControl.ID );
            ddlLeader.AddCssClass( "js-filter-control js-member-is-leader" );
            ddlLeader.Label = "Member Type";
            ddlLeader.Items.Add( new ListItem( string.Empty, string.Empty ) );
            ddlLeader.Items.Add( new ListItem( "Leader", "true" ) );
            ddlLeader.Items.Add( new ListItem( "Not Leader", "false" ) );
            parentControl.Controls.Add( ddlLeader );

            // Define Control: Member Status
            RockDropDownList ddlMemberStatus = new RockDropDownList();
            ddlMemberStatus.ID = string.Format( "{0}_ddlMemberStatus", parentControl.ID );
            ddlMemberStatus.AddCssClass( "js-filter-control js-member-status" );
            ddlMemberStatus.Label = "Member Status";
            ddlMemberStatus.Items.Add( new ListItem( string.Empty, string.Empty ) );
            foreach ( GroupMemberStatus memberStatus in Enum.GetValues( typeof( GroupMemberStatus ) ) )
            {
                ddlMemberStatus.Items.Add( new ListItem( memberStatus.ConvertToString(), memberStatus.ConvertToInt().ToString() ) );
            }

            parentControl.Controls.Add( ddlMemberStatus );

            return new System.Web.UI.Control[] { ddlLeader, ddlMemberStatus };
        }

        /// <summary>
        /// Gets the selection.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <returns></returns>
        public override string GetSelection( System.Web.UI.Control[] controls )
        {
            var ddlLeader = ( DropDownList ) controls[0];
            var ddlMemberStatus = ( DropDownList ) controls[1];

            return string.Format( "{0}|{1}", ddlLeader.SelectedValue, ddlMemberStatus.SelectedValue );
        }

        /// <summary>
        /// Sets the selection.
        /// </summary>
        /// <param name="controls">The controls.</param>
        /// <param name="selection">The selection.</param>
        public override void SetSelection( System.Web.UI.Control[] controls, string selection )
        {
            var values = selection.Split( '|' );

            var ddlLeader = ( DropDownList ) controls[0];
            var ddlMemberStatus = ( DropDownList ) controls[1];

            if ( values.Length >= 2 )
            {
                ddlLeader.SelectedValue = values[0];
                ddlMemberStatus.SelectedValue = values[1];
            }
        }
#endif

        #endregion
    }
}
