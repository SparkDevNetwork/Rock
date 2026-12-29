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
using System.Web;
using System.Web.UI.WebControls;
using Rock;
using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace RockWeb.Blocks.Core
{
    /// <summary>
    /// Block that can be used to set the default group context for the site or page
    /// </summary>
    [DisplayName( "Group Context Setter" )]
    [Category( "Core" )]
    [Description( "Block that can be used to set the default group context for the site or page." )]

    [GroupTypeGroupField( "Group Filter",
        Description = "Select group type and root group to filter groups by root group. Leave root group blank to filter by group type.",
        GroupPickerLabel = "Root Group",
        Order = 0,
        Key = AttributeKey.GroupFilter )]

    [CustomRadioListField( "Context Scope",
        Description = "The scope of context to set",
        ListSource = "Site,Page",
        IsRequired = true,
        DefaultValue = "Site",
        Order = 1,
        Key = AttributeKey.ContextScope )]

    [TextField( "No Group Text",
        Description = "The text to show when there is no group in the context.",
        IsRequired = true,
        DefaultValue = "Select Group",
        Order = 2,
        Key = AttributeKey.NoGroupText )]

    [TextField( "Clear Selection Text",
        Description = "The text displayed when a group can be unselected. This will not display when the text is empty.",
        IsRequired = false,
        Order = 3,
        Key = AttributeKey.ClearSelectionText )]

    [BooleanField( "Display Query Strings",
        Description = "Select to always display query strings. Default behavior will only display the query string when it's passed to the page.",
        DefaultValue = "false",
        Order = 4,
        Key = AttributeKey.DisplayQueryStrings )]

    [BooleanField( "Include GroupType Children",
        Description = "Include all children of the grouptype selected",
        DefaultValue = "false",
        Order = 5,
        Key = AttributeKey.IncludeGroupTypeChildren )]

    [BooleanField( "Respect Campus Context",
        Description = "Filter groups by the Campus Context block if it exists",
        DefaultValue = "false",
        Order = 6,
        Key = AttributeKey.RespectCampusContext )]

    [Rock.SystemGuid.BlockTypeGuid( "62F749F7-67DF-4A84-B7DD-84CA8E10E205" )]
    public partial class GroupContextSetter : RockBlock
    {
        public static class AttributeKey
        {
            public const string GroupFilter = "GroupFilter";
            public const string ContextScope = "ContextScope";
            public const string NoGroupText = "NoGroupText";
            public const string ClearSelectionText = "ClearSelectionText";
            public const string DisplayQueryStrings = "DisplayQueryStrings";
            public const string IncludeGroupTypeChildren = "IncludeGroupTypeChildren";
            public const string RespectCampusContext = "RespectCampusContext";
        }

        #region Base Control Methods

        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );

            // repaint the screen after block settings are updated
            this.BlockUpdated += Block_BlockUpdated;
            this.AddConfigurationUpdateTrigger( upnlContent );
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            LoadDropDowns();

            base.OnLoad( e );
        }

        /// <summary>
        /// Handles the BlockUpdated event of the Block control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Block_BlockUpdated( object sender, EventArgs e )
        {
            LoadDropDowns();
        }

        #endregion

        #region Methods

        /// <summary>
        /// Loads the groups.
        /// </summary>
        private void LoadDropDowns()
        {
            var groupEntityType = EntityTypeCache.Get( typeof( Group ) );
            var currentGroup = RockPage.GetCurrentContext( groupEntityType ) as Group;

            var groupIdString = Request.QueryString["GroupId"];
            if ( groupIdString != null )
            {
                var groupId = groupIdString.AsIntegerOrNull() ?? Rock.Utility.IdHasher.Instance.GetId( groupIdString ) ?? 0;

                // if there is a query parameter, ensure that the Group Context cookie is set (and has an updated expiration)
                // note, the Group Context might already match due to the query parameter, but has a different cookie context, so we still need to ensure the cookie context is updated
                currentGroup = SetGroupContext( groupId, false ) ?? currentGroup;
            }

            GetGroupFilterGuids( out var groupTypeGuid, out var rootGroupGuid );

            if ( !rootGroupGuid.HasValue && groupTypeGuid.HasValue )
            {
                SetGroupTypeContext( groupTypeGuid );
            }

            var rockContext = RockApp.Current.CreateRockContext();
            var qryGroups = GetConfiguredGroupQuery( rockContext );

            // no results
            if ( qryGroups == null )
            {
                nbSelectGroupTypeWarning.Visible = true;
                lCurrentSelection.Text = string.Empty;
                rptGroups.Visible = false;
            }
            else
            {
                nbSelectGroupTypeWarning.Visible = false;
                rptGroups.Visible = true;

                // The clear path returns a placeholder group named from the admin-written No Group Text, which may hold HTML.
                lCurrentSelection.Text = currentGroup != null && currentGroup.Guid != Guid.Empty
                    ? currentGroup.ToString().EncodeHtml()
                    : GetAttributeValue( AttributeKey.NoGroupText );

                var groupList = qryGroups.OrderBy( a => a.Name ).ToList()
                    .Where( a => a.IsAuthorized( Authorization.VIEW, CurrentPerson ) )
                    .Select( a => new GroupItem() { Name = a.Name.EncodeHtml(), Id = a.Id } )
                    .ToList();

                // check if the group can be unselected
                if ( !string.IsNullOrEmpty( GetAttributeValue( AttributeKey.ClearSelectionText ) ) )
                {
                    var blankGroup = new GroupItem
                    {
                        Name = GetAttributeValue( AttributeKey.ClearSelectionText ),
                        Id = Rock.Constants.All.Id
                    };

                    groupList.Insert( 0, blankGroup );
                }

                rptGroups.DataSource = groupList;
                rptGroups.DataBind();
            }
        }

        /// <summary>
        /// Reads the group type and root group from the Group Filter setting.
        /// </summary>
        /// <param name="groupTypeGuid">The configured group type, or <c>null</c> when none is set.</param>
        /// <param name="rootGroupGuid">The configured root group, or <c>null</c> when none is set.</param>
        private void GetGroupFilterGuids( out Guid? groupTypeGuid, out Guid? rootGroupGuid )
        {
            var parts = ( GetAttributeValue( AttributeKey.GroupFilter ) ?? string.Empty ).Split( '|' );
            groupTypeGuid = null;
            rootGroupGuid = null;

            if ( parts.Length >= 1 )
            {
                groupTypeGuid = parts[0].AsGuidOrNull();
                if ( parts.Length >= 2 )
                {
                    rootGroupGuid = parts[1].AsGuidOrNull();
                }
            }
        }

        /// <summary>
        /// Gets the groups this block offers, from its Group Filter, Include Group Type Children and Respect Campus Context settings.
        /// </summary>
        /// <param name="rockContext">The database context.</param>
        /// <returns>The configured groups, or <c>null</c> when the block has no group filter configured.</returns>
        private IQueryable<Group> GetConfiguredGroupQuery( RockContext rockContext )
        {
            GetGroupFilterGuids( out var groupTypeGuid, out var rootGroupGuid );

            var groupService = new GroupService( rockContext );
            var groupTypeService = new GroupTypeService( rockContext );
            IQueryable<Group> qryGroups = null;

            // if rootGroup is set, use that as the filter.  Otherwise, use GroupType as the filter
            if ( rootGroupGuid.HasValue )
            {
                var rootGroup = groupService.Get( rootGroupGuid.Value );
                if ( rootGroup != null )
                {
                    qryGroups = groupService.GetAllDescendentGroups( rootGroup.Id, false ).AsQueryable();
                }
            }
            else if ( groupTypeGuid.HasValue )
            {
                if ( GetAttributeValue( AttributeKey.IncludeGroupTypeChildren ).AsBoolean() )
                {
                    var childGroupTypeGuids = groupTypeService.Queryable().Where( t => t.ParentGroupTypes.Select( p => p.Guid ).Contains( groupTypeGuid.Value ) )
                        .Select( t => t.Guid ).ToList();

                    qryGroups = groupService.Queryable().Where( a => childGroupTypeGuids.Contains( a.GroupType.Guid ) );
                }
                else
                {
                    qryGroups = groupService.Queryable().Where( a => a.GroupType.Guid == groupTypeGuid.Value );
                }
            }

            if ( GetAttributeValue( AttributeKey.RespectCampusContext ).AsBoolean() )
            {
                var campusContext = RockPage.GetCurrentContext( EntityTypeCache.Get( typeof( Campus ) ) );

                if ( campusContext != null )
                {
                    qryGroups = qryGroups.Where( g => g.CampusId == campusContext.Id );
                }
            }

            return qryGroups;
        }

        /// <summary>
        /// Sets the group context.
        /// </summary>
        /// <param name="groupId">The group identifier.</param>
        /// <param name="refreshPage">if set to <c>true</c> [refresh page].</param>
        /// <returns>The selected group, a placeholder group when the selection was cleared, or <c>null</c> when the group is not one this block offers to the current person.</returns>
        protected Group SetGroupContext( int groupId, bool refreshPage = false )
        {
            bool pageScope = GetAttributeValue( AttributeKey.ContextScope ) == "Page";
            var rockContext = RockApp.Current.CreateRockContext();
            var group = new GroupService( rockContext ).Get( groupId );

            if ( group != null )
            {
                var isGroupOffered = group.IsAuthorized( Authorization.VIEW, CurrentPerson )
                    && ( GetConfiguredGroupQuery( rockContext )?.Any( g => g.Id == group.Id ) ?? false );

                if ( !isGroupOffered )
                {
                    return null;
                }
            }

            if ( group == null )
            {
                // clear the current group context
                group = new Group()
                {
                    Name = GetAttributeValue( AttributeKey.NoGroupText ),
                    Guid = Guid.Empty
                };
            }

            // set context and refresh below with the correct query string if needed
            RockPage.SetContextCookie( group, pageScope, false );

            if ( refreshPage )
            {
                // Only redirect if refreshPage is true
                if ( !string.IsNullOrWhiteSpace( PageParameter( "GroupId" ) ) || GetAttributeValue( AttributeKey.DisplayQueryStrings ).AsBoolean() )
                {
                    var queryString = HttpUtility.ParseQueryString( Request.QueryString.ToStringSafe() );
                    queryString.Set( "GroupId", groupId.ToString() );
                    Response.Redirect( string.Format( "{0}?{1}", Request.UrlProxySafe().AbsolutePath, queryString ), false );
                }
                else
                {
                    Response.Redirect( Request.RawUrl, false );
                }

                Context.ApplicationInstance.CompleteRequest();
            }

            return group;
        }

        /// <summary>
        /// Sets the group type context.
        /// </summary>
        /// <param name="groupTypeGuid">The group type unique identifier.</param>
        /// <returns></returns>
        protected GroupType SetGroupTypeContext( Guid? groupTypeGuid )
        {
            bool pageScope = GetAttributeValue( AttributeKey.ContextScope ) == "Page";
            var groupTypeService = new GroupTypeService( RockApp.Current.CreateRockContext() );

            // check if a grouptype parameter exists to set
            var groupType = groupTypeService.Get( ( Guid ) groupTypeGuid );

            if ( groupType == null )
            {
                groupType = new GroupType()
                {
                    Name = GetAttributeValue( AttributeKey.NoGroupText ),
                    Guid = Guid.Empty
                };
            }

            RockPage.SetContextCookie( groupType, pageScope, false );

            return groupType;
        }

        /// <summary>
        /// Handles the ItemCommand event of the rptGroups control.
        /// </summary>
        /// <param name="source">The source of the event.</param>
        /// <param name="e">The <see cref="RepeaterCommandEventArgs"/> instance containing the event data.</param>
        protected void rptGroups_ItemCommand( object source, RepeaterCommandEventArgs e )
        {
            var groupId = e.CommandArgument.ToString();

            if ( groupId != null )
            {
                SetGroupContext( groupId.AsInteger(), true );
            }
        }

        #endregion

        /// <summary>
        /// Schedule Item
        /// </summary>
        public class GroupItem
        {
            /// <summary>
            /// Gets or sets the name.
            /// </summary>
            /// <value>
            /// The name.
            /// </value>
            public string Name { get; set; }

            /// <summary>
            /// Gets or sets the identifier.
            /// </summary>
            /// <value>
            /// The identifier.
            /// </value>
            public int Id { get; set; }
        }
    }
}