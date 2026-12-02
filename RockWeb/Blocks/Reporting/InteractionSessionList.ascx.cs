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
using System.Web.UI;
using System.Web.UI.WebControls;

using Rock;
using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Lava;
using Rock.Model;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace RockWeb.Blocks.Reporting
{
    /// <summary>
    /// List all the Interaction Session.
    /// </summary>
    [DisplayName( "Interaction Session List" )]
    [Category( "Reporting" )]
    [Description( "List all the Interaction Session" )]

    [LinkedPage( "Component Detail Page",
        Description = "Page reference to the component detail page. This will be included as a variable in the Lava.",
        IsRequired = false,
        Order = 0 )]
    [LinkedPage( "Interaction Detail Page",
        Description = "Page reference to the interaction detail page. This will be included as a variable in the Lava.",
        IsRequired = false,
        Order = 1 )]

    [CodeEditorField( "Default Template",
        Description = "The Lava template to use as default.",
        EditorMode = Rock.Web.UI.Controls.CodeEditorMode.Lava,
        EditorHeight = 300,
        IsRequired = false,
        Order = 2,
        DefaultValue = @"
{% if InteractionChannel != null and InteractionChannel != '' %}
    {% for session in WebSessions %}
        <div class='panel panel-widget pageviewsession'>
	        <header class='panel-heading'>
	        <div class='pull-left'>
		        <h4 class='panel-title'>
		            {{ session.PersonAlias.Person.FullName }}
			        <small class='d-block d-sm-inline mt-1 mb-2 my-sm-0'>
			            Started {{ session.StartDateTime }} /
			            Duration: {{ session.StartDateTime | HumanizeTimeSpan:session.EndDateTime, 1 }}
			        </small>
		        </h4>
		        <span class='label label-primary'></span>
		        <span class='label label-info'>{{ InteractionChannel.Name }}</span>
		        </div>
		        {% assign icon = '' %}
		        {% case session.InteractionSession.DeviceType.ClientType %}
			        {% when 'Desktop' %}{% assign icon = 'ti-device-desktop' %}
			        {% when 'Tablet' %}{% assign icon = 'ti-device-ipad' %}
			        {% when 'Mobile' %}{% assign icon = 'ti-device-mobile' %}
			        {% else %}{% assign icon = '' %}
		        {% endcase %}
		        {% if icon != '' %}
    		        <div class='pageviewsession-client d-flex align-items-center ml-2 ml-sm-auto'>
                        <div class='pull-left'>
                            <small>{{ session.InteractionSession.DeviceType.Application }} <br>
                            {{ session.InteractionSession.DeviceType.OperatingSystem }} </small>
                        </div>
                        <i class='ti {{ icon }} ti-2x pull-left d-none d-sm-block margin-l-sm'></i>
                    </div>
                {% endif %}
	        </header>
	        <div class='panel-body'>
		        <ol>
		        {% for interaction in session.Interactions %}
    			    <li><a href='{{ interaction.InteractionData }}'>{{ interaction.InteractionSummary }}</a></li>
		        {% endfor %}
		        </ol>
	        </div>
        </div>
    {% endfor %}
{% endif %}" )]

    [IntegerField( "Session Count",
        Description = "The number of sessions to show per page.",
        IsRequired = true,
        DefaultIntegerValue = 20,
        Order = 3 )]

    [ContextAware( typeof( Person ) )]
    [Rock.SystemGuid.BlockTypeGuid( "EA90EF4F-C783-48CD-B575-AD785DE896E9" )]
    public partial class InteractionSessionList : Rock.Web.UI.RockBlock
    {

        #region Keys

        private static class PageParameterKey
        {
            public const string ChannelId = "ChannelId";
            public const string StartDate = "StartDate";
            public const string EndDate = "EndDate";
            public const string Page = "Page";
            public const string PersonId = "PersonId";
            public const string PersonAliasId = "PersonAliasId";
        }

        #endregion Keys

        #region Fields

        private int? _channelId = null;
        private DateTime startDate = DateTime.MinValue;
        private DateTime endDate = DateTime.MaxValue;
        private int pageNumber = 0;
        private int? _personId = null;

        #endregion Fields

        #region Base Control Methods

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Init" /> event.
        /// </summary>
        /// <param name="e">An <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );

            _channelId = new InteractionChannelService( RockApp.Current.CreateRockContext() ).GetSelect(
                PageParameter( PageParameterKey.ChannelId ),
                c => (int?) c.Id,
                !PageCache.Layout.Site.DisablePredictableIds
            );

            if ( !_channelId.HasValue )
            {
                upnlContent.Visible = false;
            }
            else
            {
                upnlContent.Visible = true;
            }

            _personId = GetPersonId();
            ppPerson.Visible = !_personId.HasValue;

            // this event gets fired after block settings are updated. it's nice to repaint the screen if these settings would alter it
            this.BlockUpdated += Block_BlockUpdated;
            this.AddConfigurationUpdateTrigger( upnlContent );
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            if ( !Page.IsPostBack )
            {
                if ( _channelId.HasValue )
                {
                    if ( !string.IsNullOrWhiteSpace( PageParameter( PageParameterKey.StartDate ) ) )
                    {
                        startDate = PageParameter( PageParameterKey.StartDate ).AsDateTime() ?? DateTime.MinValue;
                        if ( startDate != DateTime.MinValue )
                        {
                            drpDateFilter.LowerValue = startDate;
                        }
                    }

                    if ( !string.IsNullOrWhiteSpace( PageParameter( PageParameterKey.EndDate ) ) )
                    {
                        endDate = PageParameter( PageParameterKey.EndDate ).AsDateTime() ?? DateTime.MaxValue;
                        if ( endDate != DateTime.MaxValue )
                        {
                            drpDateFilter.UpperValue = endDate;
                        }
                    }

                    if ( !string.IsNullOrEmpty( PageParameter( PageParameterKey.Page ) ) )
                    {
                        pageNumber = PageParameter( PageParameterKey.Page ).AsInteger();
                    }

                    ShowList();
                }
            }

            base.OnLoad( e );
        }

        #endregion

        #region Events

        /// <summary>
        /// Handles the BlockUpdated event of the control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Block_BlockUpdated( object sender, EventArgs e )
        {
            _personId = GetPersonId();
            ppPerson.Visible = !_personId.HasValue;
            ShowList();
        }

        /// <summary>
        /// Handles the Click event of the btnFilter control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnFilter_Click( object sender, EventArgs e )
        {
            if ( drpDateFilter.LowerValue.HasValue )
            {
                startDate = drpDateFilter.LowerValue.Value;
            }

            if ( drpDateFilter.UpperValue.HasValue )
            {
                endDate = drpDateFilter.UpperValue.Value;
            }

            if ( ppPerson.PersonId.HasValue && ppPerson.Visible )
            {
                _personId = ppPerson.PersonId;
            }

            pageNumber = 0;

            ShowList();
        }

        #endregion

        #region Methods

        /// <summary>
        /// Shows the list.
        /// </summary>
        public void ShowList()
        {
            int sessionCount = GetAttributeValue( "SessionCount" ).AsInteger();

            int skipCount = pageNumber * sessionCount;

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var interactionChannel = new InteractionChannelService( rockContext ).Get( _channelId.Value );
                if ( interactionChannel != null && !interactionChannel.IsAuthorized( Rock.Security.Authorization.VIEW, CurrentPerson ) )
                {
                    lContent.Text = string.Format( "<div class='alert alert-warning'>{0}</div>", Rock.Constants.EditModeMessage.NotAuthorizedToView( InteractionChannel.FriendlyTypeName ) );
                    return;
                }

                if ( interactionChannel != null )
                {
                    var interactionService = new InteractionService( rockContext );

                    // Start the interaction qry to filter on those that belong to selected channel and have a valid person and session
                    var interactionQry = interactionService
                        .Queryable().AsNoTracking()
                        .Where( a =>
                            a.InteractionComponent.InteractionChannelId == _channelId.Value &&
                            a.PersonAliasId.HasValue &&
                            a.InteractionSessionId.HasValue );

                    // Filter by start date
                    if ( startDate != DateTime.MinValue )
                    {
                        interactionQry = interactionQry.Where( s => s.InteractionDateTime > drpDateFilter.LowerValue );
                    }

                    // Filter by end date
                    if ( endDate != DateTime.MaxValue )
                    {
                        interactionQry = interactionQry.Where( s => s.InteractionDateTime < drpDateFilter.UpperValue );
                    }

                    // Filter by person
                    if ( _personId.HasValue )
                    {
                        interactionQry = interactionQry.Where( s => s.PersonAlias.PersonId == _personId.Value );
                    }

                    // Select minimal data to speed up query and group the interactions by the session id
                    var grpInteractions = interactionQry
                        .Select( i => new
                        {
                            i.Id,
                            i.InteractionDateTime,
                            i.InteractionSessionId
                        } )
                        .GroupBy( s => s.InteractionSessionId.Value )
                        .Select( s => new WebSession
                        {
                            InteractionSessionId = s.Key,
                            StartDateTime = s.Min( x => x.InteractionDateTime ),
                            EndDateTime = s.Max( x => x.InteractionDateTime ),
                        } );

                    // Skip/Take only the sessions for the currently selected page number
                    var webSessions = grpInteractions.OrderByDescending( p => p.EndDateTime )
                        .Skip( skipCount )
                        .Take( sessionCount + 1 )
                        .ToList();

                    // Now that we know the sessions, requery for all of the interaction data just for these sessions
                    var pageSessionIds = webSessions.Select( s => s.InteractionSessionId ).ToList();
                    var currentPageInteractions = interactionQry
                        .Where( i => pageSessionIds.Contains( i.InteractionSessionId.Value ) )
                        .ToList();
                    foreach ( var webSession in webSessions )
                    {
                        var sessionInteractions = currentPageInteractions
                            .Where( i =>
                                i.InteractionSessionId.Value == webSession.InteractionSessionId )
                            .ToList();
                        if ( sessionInteractions.Any() )
                        {
                            webSession.Interactions = sessionInteractions;

                            var firstInteraction = sessionInteractions.First();
                            if ( firstInteraction != null )
                            {
                                webSession.PersonAlias = firstInteraction.PersonAlias;
                                webSession.InteractionSession = firstInteraction.InteractionSession;
                            }
                        }
                    }

                    var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( this.RockPage, this.CurrentPerson );
                    mergeFields.Add( "ComponentDetailPage", LinkedPageRoute( "ComponentDetailPage" ) );
                    mergeFields.Add( "InteractionDetailPage", LinkedPageRoute( "InteractionDetailPage" ) );
                    mergeFields.Add( "InteractionChannel", interactionChannel );
                    mergeFields.Add( "WebSessions", webSessions.Take( sessionCount ) );

                    /*
                        10/19/2026 - MSE

                        Interaction data, summaries, person names, device text and component names
                        can be set by anonymous visitors, signed-in people and mobile or TV apps.
                        Render the channel template and the Default Template with {{ }} output values
                        HTML encoded, while keeping the template's own markup. This also covers
                        saved and custom templates without changing any saved setting.

                        Reason: Prevent stored interaction values from rendering as HTML in the session list.
                    */
                    lContent.Text = interactionChannel.SessionListTemplate.IsNotNullOrWhiteSpace() ?
                        interactionChannel.SessionListTemplate.ResolveMergeFields( mergeFields, encodeStrings: true ) :
                        GetAttributeValue( "DefaultTemplate" ).ResolveMergeFields( mergeFields, encodeStrings: true );

                    // set next button
                    if ( webSessions.Count() > sessionCount )
                    {
                        hlNext.Visible = hlNext.Enabled = true;
                        Dictionary<string, string> queryStringNext = new Dictionary<string, string>();
                        queryStringNext.Add( PageParameterKey.ChannelId, _channelId.ToString() );
                        queryStringNext.Add( PageParameterKey.Page, ( pageNumber + 1 ).ToString() );

                        if ( _personId.HasValue )
                        {
                            queryStringNext.Add( PageParameterKey.PersonId, _personId.Value.ToString() );
                        }

                        if ( startDate != DateTime.MinValue )
                        {
                            queryStringNext.Add( PageParameterKey.StartDate, startDate.ToShortDateString() );
                        }

                        if ( endDate != DateTime.MaxValue )
                        {
                            queryStringNext.Add( PageParameterKey.EndDate, endDate.ToShortDateString() );
                        }

                        var pageReferenceNext = new Rock.Web.PageReference( CurrentPageReference.PageId, CurrentPageReference.RouteId, queryStringNext );
                        hlNext.NavigateUrl = pageReferenceNext.BuildUrl();
                    }
                    else
                    {
                        hlNext.Visible = hlNext.Enabled = false;
                    }

                    // set prev button
                    if ( pageNumber == 0 )
                    {
                        hlPrev.Visible = hlPrev.Enabled = false;
                    }
                    else
                    {
                        hlPrev.Visible = hlPrev.Enabled = true;
                        Dictionary<string, string> queryStringPrev = new Dictionary<string, string>();
                        queryStringPrev.Add( PageParameterKey.ChannelId, _channelId.ToString() );
                        queryStringPrev.Add( PageParameterKey.Page, ( pageNumber - 1 ).ToString() );

                        if ( _personId.HasValue )
                        {
                            queryStringPrev.Add( PageParameterKey.PersonId, _personId.Value.ToString() );
                        }

                        if ( startDate != DateTime.MinValue )
                        {
                            queryStringPrev.Add( PageParameterKey.StartDate, startDate.ToShortDateString() );
                        }

                        if ( endDate != DateTime.MaxValue )
                        {
                            queryStringPrev.Add( PageParameterKey.EndDate, endDate.ToShortDateString() );
                        }

                        var pageReferencePrev = new Rock.Web.PageReference( CurrentPageReference.PageId, CurrentPageReference.RouteId, queryStringPrev );
                        hlPrev.NavigateUrl = pageReferencePrev.BuildUrl();
                    }

                }
            }
        }

        /// <summary>
        /// Get the person through query list or context.
        /// </summary>
        public int? GetPersonId()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personId = new PersonService( rockContext ).GetSelect(
                    PageParameter( PageParameterKey.PersonId ),
                    p => (int?) p.Id,
                    !PageCache.Layout.Site.DisablePredictableIds
                );

                if ( !personId.HasValue )
                {
                    var person = ContextEntity<Person>();
                    if ( person != null )
                    {
                        personId = person.Id;
                    }
                }

                if ( !personId.HasValue )
                {
                    var personAliasId = new PersonAliasService( rockContext ).GetSelect(
                        PageParameter( PageParameterKey.PersonAliasId ),
                        pa => (int?) pa.Id,
                        !PageCache.Layout.Site.DisablePredictableIds
                    );

                    if ( personAliasId.HasValue )
                    {
                        personId = new PersonAliasService( rockContext ).GetPersonId( personAliasId.Value );
                    }
                }

                return personId;
            }
        }

        #endregion

    }

    /// <summary>
    /// Helper class for binding sessions
    /// </summary>
    public class WebSession : LavaDataObject
    {
        /// <summary>
        /// Gets or sets the interaction session identifier.
        /// </summary>
        /// <value>
        /// The interaction session identifier.
        /// </value>
        public int InteractionSessionId { get; set; }

        /// <summary>
        /// Gets or sets the page view session.
        /// </summary>
        /// <value>
        /// The page view session.
        /// </value>
        public InteractionSession InteractionSession { get; set; }

        /// <summary>
        /// Gets or sets the start date time.
        /// </summary>
        /// <value>
        /// The start date time.
        /// </value>
        public DateTime? StartDateTime { get; set; }

        /// <summary>
        /// Gets or sets the end date time.
        /// </summary>
        /// <value>
        /// The end date time.
        /// </value>
        public DateTime? EndDateTime { get; set; }

        /// <summary>
        /// Gets or sets the person alias.
        /// </summary>
        /// <value>
        /// The person alias.
        /// </value>
        public PersonAlias PersonAlias { get; set; }

        /// <summary>
        /// Gets or sets the interactions.
        /// </summary>
        /// <value>
        /// The interactions.
        /// </value>
        public ICollection<Interaction> Interactions { get; set; }
    }
}