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
using System.Reflection;
using System.Web.UI;

using Newtonsoft.Json;

using Rock;
using Rock.Attribute;
using Rock.Configuration;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Utility;
using Rock.Web.Cache;
using Rock.Web.UI;
using Rock.Web.UI.Controls;
using Rock.Workflow;
using Attribute = Rock.Model.Attribute;

namespace RockWeb.Blocks.Workflow
{
    [DisplayName( "Workflow Type Detail" )]
    [Category( "Workflow" )]
    [Description( "Displays the details of the given workflow type." )]

    [LinkedPage( "Workflow Launch Page",
        Description = "Page used to launch a workflow.",
        IsRequired = true,
        Order = 0 )]
    [LinkedPage( "Manage Workflows Page",
        Description = "Page used to manage workflows.",
        IsRequired = true,
        Order = 1 )]

    [CodeEditorField( "Default No Action Message",
        Description = "The default No Action Message.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 100,
        IsRequired = false,
        DefaultValue = @"
This {{ Workflow.WorkflowType.WorkTerm }} does not currently require your attention.",
        Order = 2 )]

    [CodeEditorField( "Default Summary View Text",
        Description = "The default Summary View Text.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 500,
        IsRequired = false,
        DefaultValue = @"
<div class='row'>
    <div class='col-sm-6'>
        <dl><dt>Started By</dt><dd>{{ Workflow.InitiatorPersonAlias.Person.FullName }}</dd></dl>
    </div>
    <div class='col-sm-6'>
        <dl><dt>Started On</dt><dd>{{ Workflow.ActivatedDateTime | Date:'MM/dd/yyyy' }} at {{ Workflow.ActivatedDateTime | Date:'hh:mm:ss tt' }}</dd></dl>
    </div>
</div>

{% assign attributeList = '' %}
{% for attribute in Workflow.AttributeValues %}
    {% if attribute.AttributeIsGridColumn %}
        {% assign attributeValue = attribute.ValueFormatted %}
        {% if attributeValue != '' %}
            {% capture item %}<dt>{{ attribute.AttributeName }}</dt><dd>{{ attributeValue }}</dd>{% endcapture %}
            {% assign attributeList = attributeList | Append:item %}
        {% endif %}
    {% endif %}
{% endfor %}

{% if attributeList != '' %}
    <div class='row'>
        <div class='col-sm-6'>
            <dl>
                {{ attributeList }}
            </dl>
        </div>
    </div>
{% endif %}",
        Order = 3 )]

    [LinkedPage( "Export Workflows Page",
        Description = "Page used to export workflows.",
        IsRequired = false,
        Order = 4 )]
    [Rock.SystemGuid.BlockTypeGuid( "E1FF677D-5E52-4259-90C7-5560ECBBD82B" )]
    public partial class WorkflowTypeDetail : RockBlock
    {
        #region Properties

        private List<Attribute> AttributesState { get; set; }
        private List<WorkflowActivityType> ActivityTypesState { get; set; }
        private Dictionary<Guid, List<Attribute>> ActivityAttributesState { get; set; }
        private List<Guid> ExpandedActivities { get; set; }
        private List<Guid> ExpandedActivityAttributes { get; set; }
        private List<Guid> ExpandedActions { get; set; }

        /// <summary>
        /// The identifier of the workflow type that the new workflow type being
        /// edited was copied from, or <c>null</c> if it was not copied.
        /// </summary>
        private int? CopiedFromWorkflowTypeId
        {
            get { return ViewState["CopiedFromWorkflowTypeId"] as int?; }
            set { ViewState["CopiedFromWorkflowTypeId"] = value; }
        }

        #endregion

        #region PageParameter Keys

        private static class PageParameterKey
        {
            public const string WorkflowTypeId = "WorkflowTypeId";
            public const string ParentCategoryId = "ParentCategoryId";
        }

        #endregion

        #region Base Control Methods

        /// <summary>
        /// Restores the view-state information from a previous user control request that was saved by the <see cref="M:System.Web.UI.UserControl.SaveViewState" /> method.
        /// </summary>
        /// <param name="savedState">An <see cref="T:System.Object" /> that represents the user control state to be restored.</param>
        protected override void LoadViewState( object savedState )
        {
            base.LoadViewState( savedState );

            string json = ViewState["AttributesState"] as string;
            if ( string.IsNullOrWhiteSpace( json ) )
            {
                AttributesState = new List<Attribute>();
            }
            else
            {
                AttributesState = RockJsonTextReader.DeserializeObjectInSimpleMode<List<Attribute>>( json );
            }

            json = ViewState["ActivityTypesState"] as string;
            if ( string.IsNullOrWhiteSpace( json ) )
            {
                ActivityTypesState = new List<WorkflowActivityType>();
            }
            else
            {
                ActivityTypesState = RockJsonTextReader.DeserializeObjectInSimpleMode<List<WorkflowActivityType>>( json );
            }

            json = ViewState["ActivityAttributesState"] as string;
            if ( string.IsNullOrWhiteSpace( json ) )
            {
                ActivityAttributesState = new Dictionary<Guid, List<Attribute>>();
            }
            else
            {
                ActivityAttributesState = RockJsonTextReader.DeserializeObjectInSimpleMode<Dictionary<Guid, List<Attribute>>>( json );
            }

            ExpandedActivities = ViewState["ExpandedActivities"] as List<Guid>;
            if ( ExpandedActivities == null )
            {
                ExpandedActivities = new List<Guid>();
            }

            ExpandedActivityAttributes = ViewState["ExpandedActivityAttributes"] as List<Guid>;
            if ( ExpandedActivityAttributes == null )
            {
                ExpandedActivityAttributes = new List<Guid>();
            }

            ExpandedActions = ViewState["ExpandedActions"] as List<Guid>;
            if ( ExpandedActions == null )
            {
                ExpandedActions = new List<Guid>();
            }

            BuildControls( false );
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Init" /> event.
        /// </summary>
        /// <param name="e">An <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );

            // assign attributes grid actions
            gAttributes.AddCssClass( "attribute-grid" );
            gAttributes.DataKeyNames = new string[] { "Guid" };
            gAttributes.Actions.ShowAdd = true;
            gAttributes.Actions.AddClick += gAttributes_Add;
            gAttributes.GridRebind += gAttributes_GridRebind;
            gAttributes.GridReorder += gAttributes_GridReorder;

            LoadDropDowns();

            btnExport.Visible = GetAttributeValue( "ExportWorkflowsPage" ).IsNotNullOrWhiteSpace();
            btnDelete.Attributes["onclick"] = string.Format( "javascript: return Rock.dialogs.confirmDelete(event, '{0}', 'This will also delete all the workflows of this type!');", WorkflowType.FriendlyTypeName );
            btnSecurity.EntityTypeId = EntityTypeCache.Get( typeof( Rock.Model.WorkflowType ) ).Id;
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            nbValidationError.Visible = false;

            if ( !Page.IsPostBack )
            {
                // Prevent the Save button from being clicked if already clicked.
                // This duration ensures the button is only disabled for 5 seconds,
                // in case an exception is thrown from the server.
                var disabledDuration = 5000;

                // This needs to be set in OnLoad since ValidationGroup is not available in the OnInit event handler.
                btnSave.OnClientClick = $"return workflowTypeDetailHelper.onButtonClicked('{btnSave.ClientID}', '{btnSave.ValidationGroup}', {disabledDuration})";

                ShowDetail();
            }
            else
            {
                ShowDialog();

                string postbackArgs = Request.Params["__EVENTARGUMENT"];
                if ( !string.IsNullOrWhiteSpace( postbackArgs ) )
                {
                    string[] nameValue = postbackArgs.Split( new char[] { ':' } );
                    if ( nameValue.Count() == 2 )
                    {
                        string[] values = nameValue[1].Split( new char[] { ';' } );
                        if ( values.Count() == 2 )
                        {
                            Guid guid = values[0].AsGuid();
                            int newIndex = values[1].AsInteger();

                            switch ( nameValue[0] )
                            {
                                case "re-order-activity":
                                    {
                                        SortActivities( guid, newIndex );
                                        break;
                                    }
                                case "re-order-action":
                                    {
                                        SortActions( guid, newIndex );
                                        break;
                                    }
                                case "re-order-formfield":
                                    {
                                        SortFormFields( guid, newIndex );
                                        break;
                                    }
                            }
                        }
                    }
                }
            }

            base.OnLoad( e );
        }

        /// <summary>
        /// Saves any user control view-state changes that have occurred since the last page postback.
        /// </summary>
        /// <returns>
        /// Returns the user control's current view state. If there is no view state associated with the control, it returns null.
        /// </returns>
        protected override object SaveViewState()
        {
            var jsonSetting = new JsonSerializerSettings
            {
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                ContractResolver = new Rock.Utility.BlockStateContractResolver(),
            };

            ViewState["AttributesState"] = RockJsonTextWriter.SerializeObjectInSimpleMode( AttributesState, Formatting.None, jsonSetting );
            var activityTypesState = RockJsonTextWriter.SerializeObjectInSimpleMode( ActivityTypesState, Formatting.None, jsonSetting );
            ViewState["ActivityTypesState"] = activityTypesState;
            ViewState["ActivityAttributesState"] = RockJsonTextWriter.SerializeObjectInSimpleMode( ActivityAttributesState, Formatting.None, jsonSetting );
            ViewState["ExpandedActivities"] = ExpandedActivities;
            ViewState["ExpandedActivityAttributes"] = ExpandedActivityAttributes;
            ViewState["ExpandedActions"] = ExpandedActions;

            return base.SaveViewState();
        }

        #endregion

        #region Events

        #region Edit  events

        /// <summary>
        /// Handles the Click event of the btnEdit control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnEdit_Click( object sender, EventArgs e )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var workflowType = new WorkflowTypeService( rockContext ).Get( hfWorkflowTypeId.Value.AsInteger() );

            // The workflow type id comes from a hidden field, so re-check edit rights before showing the edit form.
            if ( workflowType == null || !CanEditWorkflowType( workflowType ) )
            {
                nbEditModeMessage.Heading = "Information";
                nbEditModeMessage.Text = EditModeMessage.ReadOnlyEditActionNotAllowed( WorkflowType.FriendlyTypeName );
                return;
            }

            LoadStateDetails( workflowType, rockContext );
            ShowEditDetails( workflowType, rockContext );
        }

        /// <summary>
        /// Handles the Click event of the btnDelete control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnDelete_Click( object sender, EventArgs e )
        {
            var rockContext = RockApp.Current.CreateRockContext();

            var service = new WorkflowTypeService( rockContext );
            var workflowType = service.Get( int.Parse( hfWorkflowTypeId.Value ) );

            if ( workflowType != null )
            {
                if ( !workflowType.IsAuthorized( Authorization.ADMINISTRATE, this.CurrentPerson ) )
                {
                    mdDeleteWarning.Show( "You are not authorized to delete this workflow type.", ModalAlertType.Information );
                    return;
                }

                service.Delete( workflowType );

                rockContext.SaveChanges();
            }

            // reload page
            var qryParams = new Dictionary<string, string>();
            NavigateToPage( RockPage.Guid, qryParams );
        }

        /// <summary>
        /// Handles the Click event of the btnCopy control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnCopy_Click( object sender, EventArgs e )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var workflowTypeService = new WorkflowTypeService( rockContext );
            var workflowType = workflowTypeService.Get( hfWorkflowTypeId.Value.AsInteger() );

            // The workflow type id comes from a hidden field, so re-check the
            // same rights ShowDetail() checks before showing the copy button.
            if ( workflowType == null || !CanCopyWorkflowType( workflowType ) )
            {
                return;
            }

            CopiedFromWorkflowTypeId = workflowType.Id;

            if ( workflowType != null )
            {
                // Load the state objects for the source workflow type
                LoadStateDetails( workflowType, rockContext );

                // clone the workflow type
                var newWorkflowType = workflowType.CloneWithoutIdentity();
                newWorkflowType.IsSystem = false;
                newWorkflowType.Name = workflowType.Name + " - Copy";
                newWorkflowType.Slug = workflowTypeService.GetUniqueSlug( workflowType.Slug );

                // Generate a unique workflow id prefix
                newWorkflowType.WorkflowIdPrefix = GenerateUniqueWorkflowPrefix( rockContext, workflowType.WorkflowIdPrefix );

                // Create temporary state objects for the new workflow type
                var newAttributesState = new List<Attribute>();
                var newActivityTypesState = new List<WorkflowActivityType>();
                var newActivityAttributesState = new Dictionary<Guid, List<Attribute>>();

                // Dictionary to keep the attributes and activity types linked between the source and the target based on their guids
                var guidXref = new Dictionary<Guid, Guid>();

                // Clone the workflow attributes
                foreach ( var attribute in AttributesState )
                {
                    var newAttribute = attribute.Clone( false );
                    newAttribute.Id = 0;
                    newAttribute.Guid = Guid.NewGuid();
                    newAttribute.IsSystem = false;
                    newAttributesState.Add( newAttribute );

                    guidXref.Add( attribute.Guid, newAttribute.Guid );

                    foreach ( var qualifier in attribute.AttributeQualifiers )
                    {
                        var newQualifier = qualifier.Clone( false );
                        newQualifier.Id = 0;
                        newQualifier.Guid = Guid.NewGuid();
                        newQualifier.IsSystem = false;
                        newAttribute.AttributeQualifiers.Add( newQualifier );

                        guidXref.Add( qualifier.Guid, newQualifier.Guid );
                    }
                }

                // Create new guids for all the existing activity types
                foreach ( var activityType in ActivityTypesState )
                {
                    guidXref.Add( activityType.Guid, Guid.NewGuid() );
                }

                foreach ( var activityType in ActivityTypesState )
                {
                    var newActivityType = activityType.Clone( false );
                    newActivityType.WorkflowTypeId = 0;
                    newActivityType.Id = 0;
                    newActivityType.Guid = guidXref[activityType.Guid];
                    newActivityTypesState.Add( newActivityType );

                    var newActivityAttributes = new List<Attribute>();
                    foreach ( var attribute in ActivityAttributesState[activityType.Guid] )
                    {
                        var newAttribute = attribute.Clone( false );
                        newAttribute.Id = 0;
                        newAttribute.Guid = Guid.NewGuid();
                        newAttribute.IsSystem = false;
                        newActivityAttributes.Add( newAttribute );

                        guidXref.Add( attribute.Guid, newAttribute.Guid );

                        foreach ( var qualifier in attribute.AttributeQualifiers )
                        {
                            var newQualifier = qualifier.Clone( false );
                            newQualifier.Id = 0;
                            newQualifier.Guid = Guid.NewGuid();
                            newQualifier.IsSystem = false;
                            newAttribute.AttributeQualifiers.Add( newQualifier );

                            guidXref.Add( qualifier.Guid, newQualifier.Guid );
                        }
                    }
                    newActivityAttributesState.Add( newActivityType.Guid, newActivityAttributes );

                    foreach ( var actionType in activityType.ActionTypes )
                    {
                        var newActionType = actionType.Clone( false );
                        newActionType.ActivityTypeId = 0;
                        newActionType.WorkflowFormId = 0;
                        newActionType.Id = 0;
                        newActionType.Guid = Guid.NewGuid();
                        newActivityType.ActionTypes.Add( newActionType );

                        if ( actionType.CriteriaAttributeGuid.HasValue &&
                            guidXref.ContainsKey( actionType.CriteriaAttributeGuid.Value ) )
                        {
                            newActionType.CriteriaAttributeGuid = guidXref[actionType.CriteriaAttributeGuid.Value];
                        }
                        Guid criteriaAttributeGuid = actionType.CriteriaValue.AsGuid();
                        if ( !criteriaAttributeGuid.IsEmpty() &&
                            guidXref.ContainsKey( criteriaAttributeGuid ) )
                        {
                            newActionType.CriteriaValue = guidXref[criteriaAttributeGuid].ToString();
                        }

                        if ( actionType.WorkflowForm != null )
                        {
                            var newWorkflowForm = actionType.WorkflowForm.Clone( false );
                            newWorkflowForm.Id = 0;
                            newWorkflowForm.Guid = Guid.NewGuid();

                            var newActionButtons = new List<string>();
                            foreach ( var actionButton in actionType.WorkflowForm.Actions.Split( new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries ) )
                            {
                                var details = actionButton.Split( new char[] { '^' } );
                                if ( details.Length > 2 )
                                {
                                    Guid oldGuid = details[2].AsGuid();
                                    if ( !oldGuid.IsEmpty() && guidXref.ContainsKey( oldGuid ) )
                                    {
                                        details[2] = guidXref[oldGuid].ToString();
                                    }
                                }
                                newActionButtons.Add( details.ToList().AsDelimited( "^" ) );
                            }
                            newWorkflowForm.Actions = newActionButtons.AsDelimited( "|" );

                            if ( actionType.WorkflowForm.ActionAttributeGuid.HasValue &&
                                guidXref.ContainsKey( actionType.WorkflowForm.ActionAttributeGuid.Value ) )
                            {
                                newWorkflowForm.ActionAttributeGuid = guidXref[actionType.WorkflowForm.ActionAttributeGuid.Value];
                            }

                            if ( actionType.WorkflowForm.PersonEntryFamilyAttributeGuid.HasValue &&
                                guidXref.ContainsKey( actionType.WorkflowForm.PersonEntryFamilyAttributeGuid.Value ) )
                            {
                                newWorkflowForm.PersonEntryFamilyAttributeGuid = guidXref[actionType.WorkflowForm.PersonEntryFamilyAttributeGuid.Value];
                            }

                            if ( actionType.WorkflowForm.PersonEntryPersonAttributeGuid.HasValue &&
                                guidXref.ContainsKey( actionType.WorkflowForm.PersonEntryPersonAttributeGuid.Value ) )
                            {
                                newWorkflowForm.PersonEntryPersonAttributeGuid = guidXref[actionType.WorkflowForm.PersonEntryPersonAttributeGuid.Value];
                            }

                            if ( actionType.WorkflowForm.PersonEntrySpouseAttributeGuid.HasValue &&
                                guidXref.ContainsKey( actionType.WorkflowForm.PersonEntrySpouseAttributeGuid.Value ) )
                            {
                                newWorkflowForm.PersonEntrySpouseAttributeGuid = guidXref[actionType.WorkflowForm.PersonEntrySpouseAttributeGuid.Value];
                            }

                            newActionType.WorkflowForm = newWorkflowForm;

                            foreach ( var formAttribute in actionType.WorkflowForm.FormAttributes )
                            {
                                if ( guidXref.ContainsKey( formAttribute.Attribute.Guid ) )
                                {
                                    var newFormAttribute = formAttribute.Clone( false );
                                    newFormAttribute.WorkflowActionFormId = 0;
                                    newFormAttribute.Id = 0;
                                    newFormAttribute.Guid = Guid.NewGuid();
                                    newFormAttribute.AttributeId = 0;

                                    newFormAttribute.Attribute = new Rock.Model.Attribute
                                    {
                                        Guid = guidXref[formAttribute.Attribute.Guid],
                                        Name = formAttribute.Attribute.Name,
                                        FieldTypeId = formAttribute.Attribute.FieldTypeId,
                                        AttributeQualifiers = formAttribute.Attribute.AttributeQualifiers
                                    };

                                    if ( newFormAttribute.FieldVisibilityRules != null )
                                    {
                                        var visibilityRules = newFormAttribute.FieldVisibilityRules.Clone();

                                        foreach ( var rule in visibilityRules.RuleList )
                                        {
                                            if ( rule.ComparedToFormFieldGuid != null && guidXref.ContainsKey( rule.ComparedToFormFieldGuid.Value ) )
                                            {
                                                rule.ComparedToFormFieldGuid = guidXref[rule.ComparedToFormFieldGuid.Value];
                                            }
                                        }

                                        newFormAttribute.FieldVisibilityRules = visibilityRules;
                                    }


                                    newWorkflowForm.FormAttributes.Add( newFormAttribute );
                                }
                            }
                        }

                        newActionType.LoadAttributes( rockContext );
                        if ( actionType.Attributes != null && actionType.Attributes.Any() )
                        {
                            foreach ( var attributeKey in actionType.Attributes.Select( a => a.Key ) )
                            {
                                string value = actionType.GetAttributeValue( attributeKey );
                                Guid guidValue = value.AsGuid();
                                if ( !guidValue.IsEmpty() && guidXref.ContainsKey( guidValue ) )
                                {
                                    newActionType.SetAttributeValue( attributeKey, guidXref[guidValue].ToString() );
                                }
                                else
                                {
                                    newActionType.SetAttributeValue( attributeKey, value );
                                }
                            }
                        }
                    }
                }

                workflowType = newWorkflowType;
                AttributesState = newAttributesState;
                ActivityTypesState = newActivityTypesState;
                ActivityAttributesState = newActivityAttributesState;

                hfWorkflowTypeId.Value = workflowType.Id.ToString();
                ShowEditDetails( workflowType, rockContext );
            }
        }

        /// <summary>
        /// Handles the Click event of the btnLaunch control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnLaunch_Click( object sender, EventArgs e )
        {
            var workflowType = new WorkflowTypeService( RockApp.Current.CreateRockContext() ).GetNoTracking( hfWorkflowTypeId.Value.AsInteger() );
            var qryParams = new Dictionary<string, string>();
            if ( workflowType != null )
            {
                qryParams.Add( PageParameterKey.WorkflowTypeId, workflowType.IdKey );
            }
            NavigateToLinkedPage( "WorkflowLaunchPage", qryParams );
        }

        /// <summary>
        /// Handles the Click event of the btnManage control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnManage_Click( object sender, EventArgs e )
        {
            var workflowType = new WorkflowTypeService( RockApp.Current.CreateRockContext() ).GetNoTracking( hfWorkflowTypeId.Value.AsInteger() );
            var qryParams = new Dictionary<string, string>();
            if ( workflowType != null )
            {
                qryParams.Add( PageParameterKey.WorkflowTypeId, workflowType.IdKey );
            }
            NavigateToLinkedPage( "ManageWorkflowsPage", qryParams );
        }

        /// <summary>
        /// Handles the Click event of the btnExport control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnExport_Click( object sender, EventArgs e )
        {
            var workflowType = new WorkflowTypeService( RockApp.Current.CreateRockContext() ).GetNoTracking( hfWorkflowTypeId.Value.AsInteger() );
            var qryParams = new Dictionary<string, string>();
            if ( workflowType != null )
            {
                qryParams.Add( PageParameterKey.WorkflowTypeId, workflowType.IdKey );
            }
            NavigateToLinkedPage( "ExportWorkflowsPage", qryParams );
        }

        /// <summary>
        /// Handles the Click event of the btnSave control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnSave_Click( object sender, EventArgs e )
        {
            try
            {
                SaveWorkflowType();
            }
            catch ( PropertyValidationException ex )
            {
                // Nothing was saved, so leave the edits on screen.
                nbValidationError.Text = ex.Message.EncodeHtml();
                nbValidationError.Visible = true;
            }
        }

        /// <summary>
        /// Saves the workflow type that is being edited.
        /// </summary>
        private void SaveWorkflowType()
        {
            ParseControls( true );

            var rockContext = RockApp.Current.CreateRockContext();
            var service = new WorkflowTypeService( rockContext );

            WorkflowType workflowType = null;

            int? workflowTypeId = hfWorkflowTypeId.Value.AsIntegerOrNull();
            if ( workflowTypeId.HasValue )
            {
                workflowType = service.Get( workflowTypeId.Value );
            }

            // The workflow type id comes from a hidden field, so re-check edit rights on the existing
            // workflow type, copy rights on the workflow type a new one was copied from, or the same
            // rights ShowDetail() checks when adding a new one.
            bool canEdit;

            if ( workflowType != null )
            {
                canEdit = CanEditWorkflowType( workflowType );
            }
            else if ( CopiedFromWorkflowTypeId.HasValue )
            {
                var copiedFromWorkflowType = service.Get( CopiedFromWorkflowTypeId.Value );
                canEdit = copiedFromWorkflowType != null && CanCopyWorkflowType( copiedFromWorkflowType );
            }
            else
            {
                canEdit = CanEditWorkflowType( new WorkflowType { CategoryId = PageParameter( "ParentCategoryId" ).AsIntegerOrNull() } );
            }

            if ( !canEdit )
            {
                nbEditModeMessage.Heading = "Information";
                nbEditModeMessage.Text = EditModeMessage.ReadOnlyEditActionNotAllowed( WorkflowType.FriendlyTypeName );
                return;
            }

            if ( workflowType == null )
            {
                workflowType = new WorkflowType();
            }

            var validationErrors = new List<string>();

            // check for unique prefix
            string prefix = tbNumberPrefix.UntrimmedText;
            if ( !string.IsNullOrWhiteSpace( prefix ) &&
                prefix.ToUpper() != ( workflowType.WorkflowIdPrefix ?? string.Empty ).ToUpper() )
            {
                if ( service.Queryable().AsNoTracking()
                    .Any( w =>
                        w.Id != workflowType.Id &&
                        w.WorkflowIdPrefix == prefix ) )
                {
                    validationErrors.Add( "Workflow Number Prefix is already being used by another workflow type.  Please use a unique prefix." );
                }
                else
                {
                    workflowType.WorkflowIdPrefix = prefix;
                }
            }
            else
            {
                workflowType.WorkflowIdPrefix = prefix;
            }

            workflowType.IsActive = cbIsActive.Checked;
            workflowType.Name = tbName.Text;
            workflowType.Description = tbDescription.Text;
            workflowType.CategoryId = cpCategory.SelectedValueAsInt();

            // The category decides which security rules the workflow type inherits,
            // so only accept a category that belongs to the WorkflowType entity type.
            if ( workflowType.CategoryId.HasValue )
            {
                var selectedCategory = CategoryCache.Get( workflowType.CategoryId.Value );
                if ( selectedCategory == null || selectedCategory.EntityTypeId != EntityTypeCache.GetId<WorkflowType>() )
                {
                    validationErrors.Add( "Category must be a workflow type category." );
                }
            }

            workflowType.WorkTerm = tbWorkTerm.Text;
            workflowType.ModifiedByPersonAliasId = CurrentPersonAliasId;
            workflowType.ModifiedDateTime = RockDateTime.Now;

            int? mins = tbProcessingInterval.Text.AsIntegerOrNull();
            if ( mins.HasValue )
            {
                workflowType.ProcessingIntervalSeconds = mins.Value * 60;
            }
            else
            {
                workflowType.ProcessingIntervalSeconds = null;
            }

            workflowType.MaxWorkflowAgeDays = tbMaximumWorkflowAge.Text.AsIntegerOrNull();
            workflowType.LogRetentionPeriod = tbLogRetention.Text.AsIntegerOrNull();
            workflowType.CompletedWorkflowRetentionPeriod = tbCompletedRetention.Text.AsIntegerOrNull();
            workflowType.IsPersisted = cbIsPersisted.Checked;
            workflowType.LoggingLevel = ddlLoggingLevel.SelectedValueAsEnum<WorkflowLoggingLevel>();
            workflowType.IconCssClass = tbIconCssClass.Text;
            workflowType.SummaryViewText = ceSummaryViewText.Text;
            workflowType.NoActionMessage = ceNoActionMessage.Text;

            if ( workflowTypeId.HasValue )
            {
                workflowType.Slug = service.GetUniqueSlug( tbSlug.Text, workflowTypeId.Value );
            }
            else
            {
                workflowType.Slug = service.GetUniqueSlug( tbSlug.Text );
            }

            if ( validationErrors.Any() )
            {
                nbValidationError.Text = string.Format( "Please correct the following:<ul><li>{0}</li></ul>",
                    validationErrors.AsDelimited( "</li><li>" ) );
                nbValidationError.Visible = true;

                return;
            }

            if ( !Page.IsValid || !workflowType.IsValid )
            {
                return;
            }

            foreach ( var activityType in ActivityTypesState )
            {
                if ( !activityType.IsValid )
                {
                    return;
                }
                foreach ( var actionType in activityType.ActionTypes )
                {
                    if ( !actionType.IsValid )
                    {
                        return;
                    }
                }
            }

            // Everything below should be part of a single save transaction,
            // if anything fails to save, then the whole thing needs to be
            // rolled back.
            rockContext.WrapTransaction( () =>
            {
                // Save the entity field changes to workflow type
                if ( workflowType.Id.Equals( 0 ) )
                {
                    service.Add( workflowType );
                }
                rockContext.SaveChanges();

                // Save the workflow type attributes
                SaveAttributes( new Rock.Model.Workflow().TypeId, "WorkflowTypeId", workflowType.Id.ToString(), AttributesState, rockContext );

                WorkflowActivityTypeService workflowActivityTypeService = new WorkflowActivityTypeService( rockContext );
                WorkflowActivityService workflowActivityService = new WorkflowActivityService( rockContext );
                WorkflowActionService workflowActionService = new WorkflowActionService( rockContext );
                WorkflowActionTypeService workflowActionTypeService = new WorkflowActionTypeService( rockContext );
                WorkflowActionFormService workflowFormService = new WorkflowActionFormService( rockContext );
                WorkflowActionFormAttributeService workflowFormAttributeService = new WorkflowActionFormAttributeService( rockContext );

                // delete WorkflowActionTypes that aren't assigned in the UI anymore
                List<WorkflowActionType> actionTypesInDB = workflowActionTypeService.Queryable().Where( a => a.ActivityType.WorkflowTypeId.Equals( workflowType.Id ) ).ToList();
                List<WorkflowActionType> actionTypesInUI = new List<WorkflowActionType>();

                foreach ( var workflowActivity in ActivityTypesState )
                {
                    foreach ( var workflowAction in workflowActivity.ActionTypes )
                    {
                        actionTypesInUI.Add( workflowAction );
                    }
                }

                var deletedActionTypes = from actionType in actionTypesInDB
                                         where !actionTypesInUI.Select( u => u.Guid ).Contains( actionType.Guid )
                                         select actionType;
                foreach ( var actionType in deletedActionTypes.ToList() )
                {
                    if ( actionType.WorkflowForm != null )
                    {
                        workflowFormService.Delete( actionType.WorkflowForm );
                    }

                    /*
                        12/17/26 - ZK

                        Delete the historical workflow actions of this type with a set-based
                        bulk delete instead of loading and deleting each one through Entity
                        Framework. Loading every action kept them all in the change tracker,
                        so each save got slower and a type with tens of thousands of
                        persisted runs could not finish before the request timed out. The
                        bulk delete runs inside the WrapTransaction above, so a failure
                        still rolls everything back.

                        Reason: Saving a workflow type timed out when removing an action type
                        with many historical actions. (Fixes #7229)
                    */
                    var actionsToDelete = workflowActionService.Queryable().Where( a => a.ActionTypeId == actionType.Id );
                    rockContext.BulkDelete( actionsToDelete );
                    rockContext.SaveChanges();

                    workflowActionTypeService.Delete( actionType );
                }
                rockContext.SaveChanges();

                // delete WorkflowActivityTypes that aren't assigned in the UI anymore
                List<WorkflowActivityType> activityTypesInDB = workflowActivityTypeService.Queryable().Where( a => a.WorkflowTypeId.Equals( workflowType.Id ) ).ToList();
                var deletedActivityTypes = from activityType in activityTypesInDB
                                           where !ActivityTypesState.Select( u => u.Guid ).Contains( activityType.Guid )
                                           select activityType;
                foreach ( var activityType in deletedActivityTypes.ToList() )
                {
                    // Delete any workflow activities of this type with a bulk delete,
                    // for the same reason as the workflow actions above. The database
                    // removes each activity's remaining actions by cascade delete.
                    var activitiesToDelete = workflowActivityService.Queryable().Where( a => a.ActivityTypeId == activityType.Id );
                    rockContext.BulkDelete( activitiesToDelete );
                    rockContext.SaveChanges();

                    workflowActivityTypeService.Delete( activityType );
                }
                rockContext.SaveChanges();

                var formBuilderEntityTypeId = EntityTypeCache.GetId<Rock.Workflow.Action.FormBuilder>();

                // add or update WorkflowActivityTypes(and Actions) that are assigned in the UI
                int workflowActivityTypeOrder = 0;
                foreach ( var editorWorkflowActivityType in ActivityTypesState )
                {
                    // Add or Update the activity type
                    WorkflowActivityType workflowActivityType = workflowType.ActivityTypes.FirstOrDefault( a => a.Guid.Equals( editorWorkflowActivityType.Guid ) );
                    if ( workflowActivityType == null )
                    {
                        workflowActivityType = new WorkflowActivityType();
                        workflowActivityType.Guid = editorWorkflowActivityType.Guid;
                        workflowType.ActivityTypes.Add( workflowActivityType );
                    }
                    workflowActivityType.IsActive = editorWorkflowActivityType.IsActive;
                    workflowActivityType.Name = editorWorkflowActivityType.Name;
                    workflowActivityType.Description = editorWorkflowActivityType.Description;
                    workflowActivityType.IsActivatedWithWorkflow = editorWorkflowActivityType.IsActivatedWithWorkflow;
                    workflowActivityType.Order = workflowActivityTypeOrder++;

                    // Save Activity Type
                    rockContext.SaveChanges();

                    // Save ActivityType Attributes
                    if ( ActivityAttributesState.ContainsKey( workflowActivityType.Guid ) )
                    {
                        SaveAttributes( new WorkflowActivity().TypeId, "ActivityTypeId", workflowActivityType.Id.ToString(), ActivityAttributesState[workflowActivityType.Guid], rockContext );
                    }

                    int workflowActionTypeOrder = 0;
                    foreach ( var editorWorkflowActionType in editorWorkflowActivityType.ActionTypes )
                    {
                        WorkflowActionType workflowActionType = workflowActivityType.ActionTypes.FirstOrDefault( a => a.Guid.Equals( editorWorkflowActionType.Guid ) );
                        if ( workflowActionType == null )
                        {
                            // New action
                            workflowActionType = new WorkflowActionType();
                            workflowActionType.Guid = editorWorkflowActionType.Guid;
                            workflowActivityType.ActionTypes.Add( workflowActionType );
                        }
                        workflowActionType.CriteriaAttributeGuid = editorWorkflowActionType.CriteriaAttributeGuid;
                        workflowActionType.CriteriaComparisonType = editorWorkflowActionType.CriteriaComparisonType;
                        workflowActionType.CriteriaValue = editorWorkflowActionType.CriteriaValue;
                        workflowActionType.IsActionCompletedIfCriteriaUnmet = editorWorkflowActionType.IsActionCompletedIfCriteriaUnmet;
                        workflowActionType.Name = editorWorkflowActionType.Name;
                        workflowActionType.EntityTypeId = editorWorkflowActionType.EntityTypeId;
                        workflowActionType.IsActionCompletedOnSuccess = editorWorkflowActionType.IsActionCompletedOnSuccess;
                        workflowActionType.IsActivityCompletedOnSuccess = editorWorkflowActionType.IsActivityCompletedOnSuccess;
                        workflowActionType.Attributes = editorWorkflowActionType.Attributes;
                        workflowActionType.AttributeValues = editorWorkflowActionType.AttributeValues;
                        workflowActionType.Order = workflowActionTypeOrder++;

                        var isFormBuilderAction = workflowActionType.EntityTypeId == formBuilderEntityTypeId;

                        if ( !isFormBuilderAction && workflowActionType.WorkflowForm != null && editorWorkflowActionType.WorkflowForm == null )
                        {
                            // Form removed
                            workflowFormService.Delete( workflowActionType.WorkflowForm );
                            workflowActionType.WorkflowForm = null;
                        }

                        if ( !isFormBuilderAction && editorWorkflowActionType.WorkflowForm != null )
                        {
                            if ( workflowActionType.WorkflowForm == null )
                            {
                                workflowActionType.WorkflowForm = new WorkflowActionForm();
                            }

                            WorkflowFormEditor.CopyEditableProperties( editorWorkflowActionType.WorkflowForm, workflowActionType.WorkflowForm );

                            var editorGuids = editorWorkflowActionType.WorkflowForm.FormAttributes
                                .Select( a => a.Attribute.Guid )
                                .ToList();

                            foreach ( var formAttribute in workflowActionType.WorkflowForm.FormAttributes
                                .Where( a => !editorGuids.Contains( a.Attribute.Guid ) ).ToList() )
                            {
                                workflowFormAttributeService.Delete( formAttribute );
                            }

                            int attributeOrder = 0;
                            foreach ( var editorAttribute in editorWorkflowActionType.WorkflowForm.FormAttributes.OrderBy( a => a.Order ) )
                            {
                                int attributeId = AttributeCache.Get( editorAttribute.Attribute.Guid, rockContext ).Id;

                                var formAttribute = workflowActionType.WorkflowForm.FormAttributes
                                    .Where( a => a.AttributeId == attributeId )
                                    .FirstOrDefault();

                                if ( formAttribute == null )
                                {
                                    formAttribute = new WorkflowActionFormAttribute();
                                    formAttribute.Guid = editorAttribute.Guid;
                                    formAttribute.AttributeId = attributeId;
                                    workflowActionType.WorkflowForm.FormAttributes.Add( formAttribute );
                                }

                                formAttribute.Order = attributeOrder++;
                                formAttribute.IsVisible = editorAttribute.IsVisible;
                                formAttribute.IsReadOnly = editorAttribute.IsReadOnly;
                                formAttribute.IsRequired = editorAttribute.IsRequired;
                                formAttribute.HideLabel = editorAttribute.HideLabel;
                                formAttribute.PreHtml = editorAttribute.PreHtml;
                                formAttribute.PostHtml = editorAttribute.PostHtml;
                                formAttribute.FieldVisibilityRules = editorAttribute.FieldVisibilityRules;
                            }
                        }
                    }
                }

                rockContext.SaveChanges();

                foreach ( var activityType in workflowType.ActivityTypes )
                {
                    foreach ( var workflowActionType in activityType.ActionTypes )
                    {
                        workflowActionType.SaveAttributeValues( rockContext );
                    }
                }
            } );

            var qryParams = new Dictionary<string, string>();
            qryParams[PageParameterKey.WorkflowTypeId] = workflowType.IdKey;
            NavigateToPage( RockPage.Guid, qryParams );
        }

        /// <summary>
        /// Handles the Click event of the btnCancel control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnCancel_Click( object sender, EventArgs e )
        {
            if ( hfWorkflowTypeId.Value.Equals( "0" ) )
            {
                var parentCategory = CategoryCache.Get( PageParameter( PageParameterKey.ParentCategoryId ), !PageCache.Layout.Site.DisablePredictableIds );
                if ( parentCategory != null )
                {
                    // Cancelling on Add, and we know the parentCategoryId, so we are probably in treeview mode, so navigate to the current page
                    var qryParams = new Dictionary<string, string>();
                    qryParams["CategoryId"] = parentCategory.IdKey;
                    NavigateToPage( RockPage.Guid, qryParams );
                }
                else
                {
                    // Cancelling on Add.  Return to Grid
                    NavigateToParentPage();
                }
            }
            else
            {
                // Cancelling on Edit.  Return to Details
                WorkflowTypeService service = new WorkflowTypeService( RockApp.Current.CreateRockContext() );
                WorkflowType item = service.Get( int.Parse( hfWorkflowTypeId.Value ) );

                // The workflow type id comes from a hidden field, so re-check view rights.
                if ( item == null || !CanViewWorkflowType( item ) )
                {
                    ShowDetail();
                    return;
                }

                ShowReadonlyDetails( item );
            }
        }

        /// <summary>
        /// Handles the TextChanged event of the tbName control.
        /// </summary>
        protected void tbName_TextChanged( object sender, EventArgs e )
        {
            // Auto-update the slug when the name changes if the workflow is new.
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var workflowTypeService = new WorkflowTypeService( rockContext );
                var workflowTypeId = hfWorkflowTypeId.Value.AsInteger();

                if ( workflowTypeId == 0 )
                {
                    tbSlug.Text = workflowTypeService.GetUniqueSlug( tbName.Text );
                }
            }
        }
        
        /// <summary>
        /// Handles the TextChanged event of the tbSlug control.
        /// </summary>
        protected void tbSlug_TextChanged( object sender, EventArgs e )
        {
            // Ensure the manually entered slug is unique anytime it is changed.
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var workflowTypeService = new WorkflowTypeService( rockContext );
                var workflowTypeId = hfWorkflowTypeId.Value.AsIntegerOrNull();

                if ( workflowTypeId.HasValue )
                {
                    tbSlug.Text = workflowTypeService.GetUniqueSlug( tbSlug.Text, workflowTypeId.Value );
                }
                else
                {
                    tbSlug.Text = workflowTypeService.GetUniqueSlug( tbSlug.Text );
                }
            }
        }

        #endregion

        #region Attribute Events

        /// <summary>
        /// Handles the Add event of the gAttributes control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void gAttributes_Add( object sender, EventArgs e )
        {
            ParseControls();

            ShowAttributeEdit( Guid.Empty );
        }

        /// <summary>
        /// Handles the Edit event of the gAttributes control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="RowEventArgs" /> instance containing the event data.</param>
        protected void gAttributes_Edit( object sender, RowEventArgs e )
        {
            ParseControls();

            Guid attributeGuid = ( Guid ) e.RowKeyValue;
            ShowAttributeEdit( attributeGuid );
        }

        /// <summary>
        /// Handles the GridReorder event of the gAttributes control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="GridReorderEventArgs"/> instance containing the event data.</param>
        protected void gAttributes_GridReorder( object sender, GridReorderEventArgs e )
        {
            ParseControls();

            SortAttributes( AttributesState, e.OldIndex, e.NewIndex );
            ReOrderAttributes( AttributesState );
            BindAttributesGrid();
            BuildControls( true );
        }

        /// <summary>
        /// Handles the Delete event of the gAttributes control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="RowEventArgs" /> instance containing the event data.</param>
        /// <exception cref="System.NotImplementedException"></exception>
        protected void gAttributes_Delete( object sender, RowEventArgs e )
        {
            ParseControls();

            Guid attributeGuid = ( Guid ) e.RowKeyValue;
            AttributesState.RemoveEntity( attributeGuid );

            BindAttributesGrid();
            BuildControls();
        }

        /// <summary>
        /// Handles the GridRebind event of the gAttributes control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void gAttributes_GridRebind( object sender, EventArgs e )
        {
            BindAttributesGrid();
        }

        /// <summary>
        /// Handles the SaveClick event of the dlgAttribute control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void dlgAttribute_SaveClick( object sender, EventArgs e )
        {
            SaveAttributeToAttributeState();

            HideDialog();

            BuildControls( true );
        }

        /// <summary>
        /// Handles the SaveThenAddClick event of the dlgAttribute control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void dlgAttribute_SaveThenAddClick( object sender, EventArgs e )
        {
            SaveAttributeToAttributeState();
            SetAttributeEditor( Guid.Empty );
        }

        #endregion

        #region Activity/Action Events

        /// <summary>
        /// Handles the Click event of the lbAddActivity control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void lbAddActivityType_Click( object sender, EventArgs e )
        {
            ParseControls();

            WorkflowActivityType workflowActivityType = new WorkflowActivityType();
            workflowActivityType.Guid = Guid.NewGuid();
            workflowActivityType.IsActive = true;
            workflowActivityType.Order = ActivityTypesState.Any() ? ActivityTypesState.Max( a => a.Order ) + 1 : 0;
            ActivityTypesState.Add( workflowActivityType );

            ActivityAttributesState.Add( workflowActivityType.Guid, new List<Attribute>() );

            ExpandedActivities.Add( workflowActivityType.Guid );

            BuildControls( true, workflowActivityType.Guid );
        }


        /// <summary>
        /// Handles the DeleteActivityClick event of the workflowActivityTypeEditor control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void workflowActivityTypeEditor_DeleteActivityClick( object sender, EventArgs e )
        {
            ParseControls();

            var workflowActivityTypeEditor = sender as WorkflowActivityTypeEditor;
            if ( workflowActivityTypeEditor != null )
            {
                var activityType = ActivityTypesState.Where( a => a.Guid == workflowActivityTypeEditor.ActivityTypeGuid ).FirstOrDefault();
                if ( activityType != null )
                {
                    if ( ExpandedActivities.Contains( activityType.Guid ) )
                    {
                        ExpandedActivities.Remove( activityType.Guid );
                    }

                    if ( ExpandedActivityAttributes.Contains( activityType.Guid ) )
                    {
                        ExpandedActivityAttributes.Remove( activityType.Guid );
                    }

                    ActivityTypesState.Remove( activityType );
                }

                BuildControls( true );
            }
        }

        /// <summary>
        /// Handles the AddActionTypeClick event of the workflowActivityTypeEditor control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        /// <exception cref="System.NotImplementedException"></exception>
        protected void workflowActivityTypeEditor_AddActionTypeClick( object sender, EventArgs e )
        {
            ParseControls();

            var workflowActivityTypeEditor = sender as WorkflowActivityTypeEditor;
            if ( workflowActivityTypeEditor != null )
            {
                var activityType = ActivityTypesState.Where( a => a.Guid == workflowActivityTypeEditor.ActivityTypeGuid ).FirstOrDefault();
                var actionType = new WorkflowActionType();
                actionType.Guid = Guid.NewGuid();
                actionType.IsActionCompletedOnSuccess = true;
                actionType.Order = activityType.ActionTypes.Any() ? activityType.ActionTypes.Max( a => a.Order ) + 1 : 0;
                activityType.ActionTypes.Add( actionType );

                var action = EntityTypeCache.Get( actionType.EntityTypeId );
                if ( action != null )
                {
                    var rockContext = RockApp.Current.CreateRockContext();
                    Rock.Attribute.Helper.UpdateAttributes( action.GetEntityType(), actionType.TypeId, "EntityTypeId", actionType.EntityTypeId.ToString(), rockContext );
                    actionType.LoadAttributes( rockContext );
                }

                ExpandedActions.Add( actionType.Guid );

                BuildControls( true, activityType.Guid, actionType.Guid );
            }
        }

        /// <summary>
        /// Handles the DeleteActionTypeClick event of the workflowActionTypeEditor control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        /// <exception cref="System.NotImplementedException"></exception>
        protected void workflowActionTypeEditor_DeleteActionTypeClick( object sender, EventArgs e )
        {
            ParseControls();

            var workflowActionTypeEditor = sender as WorkflowActionTypeEditor;
            if ( workflowActionTypeEditor != null )
            {
                var workflowActivityTypeEditor = workflowActionTypeEditor.Parent as WorkflowActivityTypeEditor;
                var activityType = ActivityTypesState.Where( a => a.Guid == workflowActivityTypeEditor.ActivityTypeGuid ).FirstOrDefault();
                var actionType = activityType.ActionTypes.Where( a => a.Guid.Equals( workflowActionTypeEditor.ActionTypeGuid ) ).FirstOrDefault();
                if ( activityType != null && actionType != null )
                {
                    if ( ExpandedActions.Contains( actionType.Guid ) )
                    {
                        ExpandedActions.Remove( actionType.Guid );
                    }

                    activityType.ActionTypes.Remove( actionType );
                }

                BuildControls( true, activityType.Guid );
            }
        }

        /// <summary>
        /// Handles the ChangeActionTypeClick event of the workflowActionTypeEditor control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void workflowActionTypeEditor_ChangeActionTypeClick( object sender, EventArgs e )
        {
            ParseControls();

            var workflowActionTypeEditor = sender as WorkflowActionTypeEditor;
            if ( workflowActionTypeEditor != null )
            {
                var workflowActivityTypeEditor = workflowActionTypeEditor.Parent as WorkflowActivityTypeEditor;
                var activityType = ActivityTypesState.Where( a => a.Guid == workflowActivityTypeEditor.ActivityTypeGuid ).FirstOrDefault();
                var actionType = activityType.ActionTypes.Where( a => a.Guid.Equals( workflowActionTypeEditor.ActionTypeGuid ) ).FirstOrDefault();
                if ( actionType != null )
                {
                    var action = EntityTypeCache.Get( actionType.EntityTypeId );
                    if ( action != null )
                    {
                        var rockContext = RockApp.Current.CreateRockContext();
                        Rock.Attribute.Helper.UpdateAttributes( action.GetEntityType(), actionType.TypeId, "EntityTypeId", actionType.EntityTypeId.ToString(), rockContext );
                        actionType.LoadAttributes( rockContext );
                    }

                    BuildControls( true, actionType.Guid, actionType.Guid );
                }
            }
        }

        #endregion

        #region Activity Attribute Events

        void control_RebindAttributeClick( object sender, WorkflowActivityTypeAttributeEventArg e )
        {
            BuildControls( true, e.ActivityTypeGuid );
        }

        void control_AddAttributeClick( object sender, WorkflowActivityTypeAttributeEventArg e )
        {
            ParseControls();

            ShowActivityAttributeEdit( e.ActivityTypeGuid, e.AttributeGuid );
        }

        void control_EditAttributeClick( object sender, WorkflowActivityTypeAttributeEventArg e )
        {
            ParseControls();

            ShowActivityAttributeEdit( e.ActivityTypeGuid, e.AttributeGuid );
        }

        void control_ReorderAttributeClick( object sender, WorkflowActivityTypeAttributeEventArg e )
        {
            ParseControls();

            if ( ActivityAttributesState.ContainsKey( e.ActivityTypeGuid ) )
            {
                SortAttributes( ActivityAttributesState[e.ActivityTypeGuid], e.OldIndex, e.NewIndex );
                ReOrderAttributes( ActivityAttributesState[e.ActivityTypeGuid] );
                BuildControls( true, e.ActivityTypeGuid );
            }
        }

        void control_DeleteAttributeClick( object sender, WorkflowActivityTypeAttributeEventArg e )
        {
            ParseControls();

            if ( ActivityAttributesState.ContainsKey( e.ActivityTypeGuid ) )
            {
                ActivityAttributesState[e.ActivityTypeGuid].RemoveEntity( e.AttributeGuid );
                BuildControls( true, e.ActivityTypeGuid );
            }
        }

        /// <summary>
        /// Handles the SaveClick event of the dlgAttribute control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void dlgActivityAttribute_SaveClick( object sender, EventArgs e )
        {
            var activityTypeGuid = SaveAttributeActivityToActivityAttributesState();

            if ( activityTypeGuid == Guid.Empty )
            {
                return;
            }

            HideDialog();

            BuildControls( true, activityTypeGuid );
        }

        /// <summary>
        /// Handles the SaveThenAddClick event of the dlgAttribute control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void dlgActivityAttribute_SaveThenAddClick( object sender, EventArgs e )
        {
            var activityTypeGuid = SaveAttributeActivityToActivityAttributesState();

            if ( activityTypeGuid == Guid.Empty )
            {
                return;
            }

            BuildControls( true, activityTypeGuid );

            ParseControls();

            ShowActivityAttributeEdit( activityTypeGuid, Guid.Empty );
        }

        #endregion

        #endregion

        #region Methods

        #region Helper

        private string GenerateUniqueWorkflowPrefix( RockContext rockContext, string basePrefix )
        {
            var workflowTypeService = new WorkflowTypeService( RockApp.Current.CreateRockContext() );
            string newPrefix = basePrefix;
            int suffix = 1;

            while ( workflowTypeService.Queryable().Any( w => w.WorkflowIdPrefix == newPrefix ) )
            {
                newPrefix = $"{basePrefix} - {suffix}";
                suffix++;
            }

            return newPrefix;
        }

        #endregion

        #region Show Details

        /// <summary>
        /// Determines whether the current person can edit the workflow type. This mirrors
        /// the check in <see cref="ShowDetail()"/> that decides whether the edit button is shown.
        /// </summary>
        /// <param name="workflowType">The workflow type.</param>
        /// <returns><c>true</c> if the current person can edit the workflow type; otherwise, <c>false</c>.</returns>
        private bool CanEditWorkflowType( WorkflowType workflowType )
        {
            return !workflowType.IsSystem && CanCopyWorkflowType( workflowType );
        }

        /// <summary>
        /// Determines whether the current person can copy the workflow type. This mirrors
        /// the check in <see cref="ShowDetail()"/> that decides whether the copy button is shown,
        /// which also allows system workflow types to be copied.
        /// </summary>
        /// <param name="workflowType">The workflow type.</param>
        /// <returns><c>true</c> if the current person can copy the workflow type; otherwise, <c>false</c>.</returns>
        private bool CanCopyWorkflowType( WorkflowType workflowType )
        {
            return IsUserAuthorized( Authorization.EDIT )
                || workflowType.IsAuthorized( Authorization.EDIT, CurrentPerson )
                || workflowType.IsAuthorized( Authorization.ADMINISTRATE, CurrentPerson );
        }

        /// <summary>
        /// Determines whether the current person can view the workflow type, including system workflow types.
        /// </summary>
        /// <param name="workflowType">The workflow type.</param>
        /// <returns><c>true</c> if the current person can view the workflow type; otherwise, <c>false</c>.</returns>
        private bool CanViewWorkflowType( WorkflowType workflowType )
        {
            return IsUserAuthorized( Authorization.EDIT )
                || workflowType.IsAuthorized( Authorization.VIEW, CurrentPerson )
                || workflowType.IsAuthorized( Authorization.EDIT, CurrentPerson )
                || workflowType.IsAuthorized( Authorization.ADMINISTRATE, CurrentPerson );
        }

        /// <summary>
        /// Shows the detail.
        /// </summary>
        private void ShowDetail()
        {
            nbNotAuthorizedToView.Visible = false;

            var rockContext = RockApp.Current.CreateRockContext();
            var disablePredictableIds = PageCache.Layout.Site.DisablePredictableIds;

            var workflowTypeId = PageParameter( PageParameterKey.WorkflowTypeId );
            var workflowType = new WorkflowTypeService( rockContext ).Get( workflowTypeId, !disablePredictableIds );
            var parentCategory = CategoryCache.Get( PageParameter( PageParameterKey.ParentCategoryId ), !disablePredictableIds );

            if ( workflowType == null && string.IsNullOrEmpty( workflowTypeId ) )
            {
                pnlDetails.Visible = false;
                return;
            }

            if ( workflowType == null && workflowTypeId != "0" )
            {
                // Non-empty identifier that doesn't resolve to an existing WorkflowType (stale link, bad IdKey, deleted row).
                pnlDetails.Visible = false;
                return;
            }

            if ( workflowType == null )
            {
                // Adding a new WorkflowType (WorkflowTypeId == "0").
                workflowType = new WorkflowType();
                workflowType.Id = 0;
                workflowType.IsActive = true;
                workflowType.IsPersisted = true;
                workflowType.IsSystem = false;
                workflowType.CategoryId = parentCategory?.Id;
                workflowType.IconCssClass = "ti ti-list-numbers";
                workflowType.ActivityTypes.Add( new WorkflowActivityType { Name = "Start", Guid = Guid.NewGuid(), IsActive = true, IsActivatedWithWorkflow = true } );
                workflowType.WorkTerm = "Work";
                workflowType.ProcessingIntervalSeconds = 28800; // Default to every 8 hours
                workflowType.SummaryViewText = GetAttributeValue( "DefaultSummaryViewText" );
                workflowType.NoActionMessage = GetAttributeValue( "DefaultNoActionMessage" );
                // hide the panel drawer that show created and last modified dates
                pdAuditDetails.Visible = false;
            }

            if ( workflowType.Id > 0 && !CanViewWorkflowType( workflowType ) )
            {
                pnlDetails.Visible = false;
                nbNotAuthorizedToView.Heading = "Information";
                nbNotAuthorizedToView.Text = "You are not authorized to view this workflow type.";
                nbNotAuthorizedToView.Visible = true;
                return;
            }

            if ( workflowType.Id > 0 )
            {
                pdAuditDetails.SetEntity( workflowType, ResolveRockUrl( "~" ) );
            }

            pnlDetails.Visible = true;
            hfWorkflowTypeId.Value = workflowType.Id.ToString();

            // render UI based on Authorized and IsSystem
            bool readOnly = false;

            nbEditModeMessage.Text = string.Empty;

            bool hasAdministrate = workflowType.IsAuthorized( Authorization.ADMINISTRATE, CurrentPerson );
            bool isBlockEditor = IsUserAuthorized( Authorization.EDIT );

            // User must have 'Edit' rights to block, or 'Administrate' rights to workflow type
            if ( !( isBlockEditor || workflowType.IsAuthorized( Authorization.EDIT, CurrentPerson ) || hasAdministrate ) )
            {
                readOnly = true;
                nbEditModeMessage.Heading = "Information";
                nbEditModeMessage.Text = EditModeMessage.ReadOnlyEditActionNotAllowed( WorkflowType.FriendlyTypeName );
                btnCopy.Visible = false;
            }

            if ( workflowType.IsSystem )
            {
                readOnly = true;
                nbEditModeMessage.Heading = "Information";
                nbEditModeMessage.Text = EditModeMessage.ReadOnlySystem( WorkflowType.FriendlyTypeName );
            }

            // ViewList authorization is also used by WorkflowNavigation and WorkflowList
            if ( !workflowType.IsAuthorized( Rock.Security.Authorization.VIEW_LIST, CurrentPerson ) )
            {
                lbManage.Enabled = false;
            }

            if ( !hasAdministrate )
            {
                btnSecurity.Visible = false;
            }

            if ( readOnly )
            {
                btnEdit.Visible = false;
                btnDelete.Visible = false;
                btnSecurity.Visible = false;
                ShowReadonlyDetails( workflowType );
            }
            else
            {
                btnEdit.Visible = true;

                btnSecurity.Title = "Secure " + workflowType.Name;
                btnSecurity.EntityId = workflowType.Id;

                if ( workflowType.Id > 0 )
                {
                    ShowReadonlyDetails( workflowType );
                }
                else
                {
                    LoadStateDetails( workflowType, rockContext );
                    ShowEditDetails( workflowType, rockContext );
                }
            }
        }

        private void LoadStateDetails( WorkflowType workflowType, RockContext rockContext )
        {
            if ( workflowType != null )
            {
                var attributeService = new AttributeService( rockContext );
                AttributesState = attributeService
                    .GetByEntityTypeId( new Rock.Model.Workflow().TypeId, true ).AsQueryable()
                    .Where( a =>
                        a.EntityTypeQualifierColumn == "WorkflowTypeId" &&
                        a.EntityTypeQualifierValue.Equals( workflowType.Id.ToString() ) )
                    .OrderBy( a => a.Order )
                    .ThenBy( a => a.Name )
                    .ToList();

                ActivityTypesState = workflowType.ActivityTypes.OrderBy( a => a.Order ).ToList();
                ActivityAttributesState = new Dictionary<Guid, List<Attribute>>();

                foreach ( var activityType in ActivityTypesState )
                {
                    var activityTypeAttributes = attributeService
                        .GetByEntityTypeId( new WorkflowActivity().TypeId, true ).AsQueryable()
                        .Where( a =>
                            a.EntityTypeQualifierColumn == "ActivityTypeId" &&
                            a.EntityTypeQualifierValue.Equals( activityType.Id.ToString() ) )
                        .OrderBy( a => a.Order )
                        .ThenBy( a => a.Name )
                        .ToList();

                    ActivityAttributesState.Add( activityType.Guid, activityTypeAttributes );

                    foreach ( var actionType in activityType.ActionTypes )
                    {
                        var action = EntityTypeCache.Get( actionType.EntityTypeId );
                        if ( action != null )
                        {
                            Rock.Attribute.Helper.UpdateAttributes( action.GetEntityType(), actionType.TypeId, "EntityTypeId", actionType.EntityTypeId.ToString(), rockContext );
                            actionType.LoadAttributes( rockContext );
                        }
                    }
                }
            }
            else
            {
                AttributesState = new List<Attribute>();
                ActivityTypesState = new List<WorkflowActivityType>();
                ActivityAttributesState = new Dictionary<Guid, List<Attribute>>();
            }
        }

        /// <summary>
        /// Shows the edit details.
        /// </summary>
        /// <param name="workflowType">Type of the workflow.</param>
        /// <param name="rockContext">The rock context.</param>
        private void ShowEditDetails( WorkflowType workflowType, RockContext rockContext )
        {
            ExpandedActivities = new List<Guid>();
            ExpandedActivityAttributes = new List<Guid>();
            ExpandedActions = new List<Guid>();

            if ( workflowType.Id == 0 )
            {
                lReadOnlyTitle.Text = ActionTitle.Add( WorkflowType.FriendlyTypeName ).FormatAsHtmlTitle();
                foreach ( var activity in workflowType.ActivityTypes )
                {
                    ExpandedActivities.Add( activity.Guid );
                }
                hlInactive.Visible = false;
            }
            else
            {
                pwDetails.Expanded = false;
                
                // Ensure the workflow type has a slug.
                if ( workflowType.Slug.IsNullOrWhiteSpace() )
                {
                    var workflowTypeService = new WorkflowTypeService( rockContext );
                    workflowType.Slug = workflowTypeService.GetUniqueSlug( workflowType.Name, workflowType.Id );

                    // The UI will show the generated slug value, and the logged-in person may expect to be able to use the slug elsewhere.
                    // Save now so the slug will work right away without the person having to manually click the save button.   
                    rockContext.SaveChanges();
                }
            }

            SetEditMode( true );
            nbWarningMessage.Visible = workflowType.IsFormBuilder;
            if ( workflowType.IsFormBuilder )
            {
                nbWarningMessage.Text = "This workflow was created from the Form Builder feature. Care should be taken in editing this as a workflow to ensure that you do not break the native capabilities.";
            }

            cbIsActive.Checked = workflowType.IsActive == true;
            tbName.Text = workflowType.Name;
            tbDescription.Text = workflowType.Description;
            cpCategory.SetValue( workflowType.CategoryId );
            tbWorkTerm.Text = workflowType.WorkTerm;
            tbNumberPrefix.Text = workflowType.WorkflowIdPrefix;

            if ( workflowType.ProcessingIntervalSeconds.HasValue )
            {
                int mins = workflowType.ProcessingIntervalSeconds.Value / 60;
                tbProcessingInterval.Text = mins.ToString();
            }
            else
            {
                tbProcessingInterval.Text = string.Empty;
            }

            tbMaximumWorkflowAge.Text = workflowType.MaxWorkflowAgeDays.ToStringSafe();
            tbLogRetention.Text = workflowType.LogRetentionPeriod.ToStringSafe();
            tbCompletedRetention.Text = workflowType.CompletedWorkflowRetentionPeriod.ToStringSafe();
            cbIsPersisted.Checked = workflowType.IsPersisted;
            ddlLoggingLevel.SetValue( ( int ) workflowType.LoggingLevel );
            tbIconCssClass.Text = workflowType.IconCssClass;
            ceSummaryViewText.Text = workflowType.SummaryViewText;
            ceNoActionMessage.Text = workflowType.NoActionMessage;
            tbSlug.Text = workflowType.Slug;

            // Explicitly mark the Slug field as required since the property is not required.
            tbSlug.Required = true;
                 
            BindAttributesGrid();

            BuildControls( true );
        }

        /// <summary>
        /// Shows the readonly details.
        /// </summary>
        /// <param name="workflowType">Type of the workflow.</param>
        private void ShowReadonlyDetails( WorkflowType workflowType )
        {
            SetEditMode( false );

            hfWorkflowTypeId.SetValue( workflowType.Id );
            AttributesState = null;
            ActivityTypesState = null;
            ActivityAttributesState = null;
            ExpandedActivities = null;
            ExpandedActivityAttributes = null;
            ExpandedActions = null;

            lReadOnlyTitle.Text = workflowType.Name.FormatAsHtmlTitle();
            hlInactive.Visible = workflowType.IsActive == false;
            lblActivitiesReadonlyHeaderLabel.Text = string.Format( "<strong>Activities</strong> ({0})", workflowType.ActivityTypes.Count() );

            if ( workflowType.Category != null )
            {
                hlType.Visible = true;
                hlType.Text = workflowType.Category.Name;
            }
            else
            {
                hlType.Visible = false;
            }

            if ( workflowType.Id != 0 )
            {
                hlType.Visible = true;
                hlType.Text = string.Format( "Id: {0}", workflowType.Id );
            }
            else
            {
                hlType.Visible = false;
            }

            lWorkflowTypeDescription.Text = workflowType.Description.ConvertMarkdownToHtml();

            if ( workflowType.ActivityTypes.Count > 0 )
            {
                // Activities
                lblWorkflowActivitiesReadonly.Text = @"
<div>
    <ol>";

                string activityTypeTextFormat = @"
        <li>
            <strong>{0}</strong>
            {1}
            <br />
            {2}
            <ol>
                {3}
            </ol>
        </li>
";
                foreach ( var activityType in workflowType.ActivityTypes.OrderBy( a => a.Order ) )
                {
                    string actionTypeText = string.Empty;

                    foreach ( var actionType in activityType.ActionTypes.OrderBy( a => a.Order ) )
                    {
                        if ( actionType.WorkflowAction != null )
                        {
                            actionTypeText += string.Format( "<li>{0} <small class='text-muted'>({1})</small></li>" + Environment.NewLine, actionType.Name, Rock.Workflow.ActionContainer.GetComponentName( actionType.WorkflowAction.ToString() ) );
                        }
                        else
                        {
                            actionTypeText += string.Format( "<li>{0} <small class='text-muted'>({1})</small></li>" + Environment.NewLine, actionType.Name, "Missing Component" );
                        }
                    }

                    string actionsTitle = activityType.ActionTypes.Count > 0 ? "Actions:" : "No Actions";

                    lblWorkflowActivitiesReadonly.Text += string.Format( activityTypeTextFormat, activityType.Name, activityType.Description, actionsTitle, actionTypeText );
                }

                lblWorkflowActivitiesReadonly.Text += @"
    </ol>
</div>
";
            }
            else
            {
                lblWorkflowActivitiesReadonly.Text = "<div>" + None.TextHtml + "</div>";
            }
        }

        /// <summary>
        /// Sets the edit mode.
        /// </summary>
        /// <param name="editable">if set to <c>true</c> [editable].</param>
        private void SetEditMode( bool editable )
        {
            pnlEditDetails.Visible = editable;
            fieldsetViewDetails.Visible = !editable;
        }

        /// <summary>
        /// Loads the drop downs.
        /// </summary>
        private void LoadDropDowns()
        {
            ddlLoggingLevel.BindToEnum<WorkflowLoggingLevel>();
        }

        #endregion

        #region Build/Parse Activity and Action controls

        /// <summary>
        /// Builds the controls.
        /// </summary>
        /// <param name="setValues">if set to <c>true</c> [set values].</param>
        /// <param name="activeActivityTypeGuid">The active activity type unique identifier.</param>
        /// <param name="activeActionTypeGuid">The active action type unique identifier.</param>
        private void BuildControls( bool setValues = false, Guid? activeActivityTypeGuid = null, Guid? activeActionTypeGuid = null )
        {
            phActivities.Controls.Clear();

            if ( ActivityTypesState != null )
            {
                // Add a workflowtype object to the Items collection that is used by attribute field types that may get qualifier from
                // the current workflow type (i.e. WorkflowActivityTypeAttribute
                var workflowType = new WorkflowType();
                workflowType.ActivityTypes = ActivityTypesState;
                System.Web.HttpContext.Current.Items["WorkflowType"] = workflowType;

                // Save the current workflow type attributes to state for any action settings that may need them
                var workflowAttributes = new Dictionary<Guid, Attribute>();
                AttributesState.OrderBy( a => a.Order ).ToList().ForEach( a => workflowAttributes.Add( a.Guid, a ) );
                System.Web.HttpContext.Current.Items["WorkflowTypeAttributes"] = workflowAttributes;

                if ( workflowAttributes.Any() )
                {
                    wpAttributes.Title = string.Format( "Attributes <small>Count: {0}</small>", workflowAttributes.Count.ToString( "N0" ) );
                }
                else
                {
                    wpAttributes.Title = "Attributes";
                }

                foreach ( var workflowActivityType in ActivityTypesState.OrderBy( a => a.Order ) )
                {
                    BuildActivityControl( phActivities, setValues, workflowActivityType, workflowAttributes, activeActivityTypeGuid, activeActionTypeGuid );
                }
            }
        }

        /// <summary>
        /// Builds the activity control.
        /// </summary>
        /// <param name="activityType">Type of the activity.</param>
        /// <param name="activeActivityTypeGuid">The active activity type unique identifier.</param>
        /// <param name="activeWorkflowActionTypeGuid">The active workflow action type unique identifier.</param>
        /// <returns></returns>
        private WorkflowActivityTypeEditor BuildActivityControl( Control parentControl, bool setValues, WorkflowActivityType activityType,
            Dictionary<Guid, Attribute> workflowAttributes, Guid? activeActivityTypeGuid = null, Guid? activeWorkflowActionTypeGuid = null, bool showInvalid = false )
        {
            // Save the current activity type attributes to state for any action settings that may need them
            var activityAttributes = new Dictionary<Guid, Attribute>();
            ActivityAttributesState[activityType.Guid].OrderBy( a => a.Order ).ToList().ForEach( a => activityAttributes.Add( a.Guid, a ) );
            System.Web.HttpContext.Current.Items["ActivityTypeAttributes"] = activityAttributes;

            var control = new WorkflowActivityTypeEditor();
            control.ID = activityType.Guid.ToString( "N" );
            parentControl.Controls.Add( control );
            control.ValidationGroup = btnSave.ValidationGroup;

            control.DeleteActivityTypeClick += workflowActivityTypeEditor_DeleteActivityClick;
            control.AddActionTypeClick += workflowActivityTypeEditor_AddActionTypeClick;
            control.RebindAttributeClick += control_RebindAttributeClick;
            control.AddAttributeClick += control_AddAttributeClick;
            control.EditAttributeClick += control_EditAttributeClick;
            control.ReorderAttributeClick += control_ReorderAttributeClick;
            control.DeleteAttributeClick += control_DeleteAttributeClick;

            control.SetWorkflowActivityType( activityType );
            control.BindAttributesGrid( ActivityAttributesState[activityType.Guid] );

            foreach ( WorkflowActionType actionType in activityType.ActionTypes.OrderBy( a => a.Order ) )
            {
                var attributes = new Dictionary<Guid, Attribute>();
                workflowAttributes.ToList().ForEach( a => attributes.Add( a.Key, a.Value ) );
                ActivityAttributesState[activityType.Guid].OrderBy( a => a.Order ).ToList().ForEach( a => attributes.Add( a.Guid, a ) );

                var activities = new Dictionary<string, string>();
                ActivityTypesState.OrderBy( a => a.Order ).ToList().ForEach( a => activities.Add( a.Guid.ToString().ToUpper(), a.Name ) );

                BuildActionControl( control, setValues, actionType, attributes, activities, activeWorkflowActionTypeGuid, showInvalid );
            }

            if ( setValues )
            {
                control.Expanded = ExpandedActivities.Contains( activityType.Guid ) ||
                    activityType.ActionTypes.Any( a => ExpandedActions.Contains( a.Guid ) );

                control.AttributesExpanded = ExpandedActivityAttributes.Contains( activityType.Guid );

                if ( !control.Expanded && showInvalid && !activityType.IsValid )
                {
                    control.Expanded = true;
                }

                if ( !control.Expanded )
                {
                    control.Expanded = activeActivityTypeGuid.HasValue && activeActivityTypeGuid.Equals( activityType.Guid );
                }

            }

            return control;
        }

        /// <summary>
        /// Builds the action control.
        /// </summary>
        /// <param name="actionType">Type of the action.</param>
        /// <param name="activeWorkflowActionTypeGuid">The active workflow action type unique identifier.</param>
        /// <returns></returns>
        private WorkflowActionTypeEditor BuildActionControl( Control parentControl, bool setValues, WorkflowActionType actionType,
            Dictionary<Guid, Attribute> attributes, Dictionary<string, string> activities, Guid? activeWorkflowActionTypeGuid = null,
                bool showInvalid = false )
        {
            var control = new WorkflowActionTypeEditor();
            control.IsEditable = DetermineIfActionIsEditable( actionType );
            parentControl.Controls.Add( control );
            control.ID = actionType.Guid.ToString( "N" );
            control.ValidationGroup = btnSave.ValidationGroup;
            control.ModalManagerId = upDetail.ClientID;

            control.DeleteActionTypeClick += workflowActionTypeEditor_DeleteActionTypeClick;
            control.ChangeActionTypeClick += workflowActionTypeEditor_ChangeActionTypeClick;

            control.WorkflowActivities = activities;

            if ( actionType.WorkflowForm != null )
            {
                var formAttributes = actionType.WorkflowForm.FormAttributes;

                // Remove any fields that were removed
                foreach ( var formAttribute in formAttributes.ToList() )
                {
                    if ( formAttribute.Attribute != null && !attributes.ContainsKey( formAttribute.Attribute.Guid ) )
                    {
                        formAttributes.Remove( formAttribute );
                    }
                }

                // Add any new attributes
                foreach ( var attribute in attributes )
                {
                    var formAttribute = formAttributes.Where( fa => fa.Attribute.Guid == attribute.Key ).FirstOrDefault();
                    if ( formAttribute == null )
                    {
                        formAttribute = new WorkflowActionFormAttribute();
                        formAttribute.Attribute = new Attribute { Guid = attribute.Key, Name = attribute.Value.Name, FieldTypeId = attribute.Value.FieldTypeId };
                        formAttribute.Guid = Guid.NewGuid();
                        formAttribute.Order = formAttributes.Any() ? formAttributes.Max( a => a.Order ) + 1 : 0;
                        formAttribute.IsVisible = false;
                        formAttribute.IsReadOnly = true;
                        formAttribute.IsRequired = false;
                        formAttribute.HideLabel = false;
                        formAttribute.PreHtml = string.Empty;
                        formAttribute.PostHtml = string.Empty;
                        formAttributes.Add( formAttribute );
                    }

                    // make sure formAttribute AttributeQualifiers matches the current qualifiers if they have been added/edited
                    formAttribute.Attribute.AttributeQualifiers = attribute.Value.AttributeQualifiers.ToList();
                }
            }
            control.SetWorkflowActionType( actionType, attributes );

            control.Expanded = ExpandedActions.Contains( actionType.Guid );

            if ( setValues )
            {

                // Set order
                int newOrder = 0;
                foreach ( var attributeRow in control.FormEditor.AttributeRows )
                {
                    attributeRow.Order = newOrder++;
                }

                if ( !control.Expanded && showInvalid && !actionType.IsValid )
                {
                    control.Expanded = true;
                }

                if ( !control.Expanded )
                {
                    control.Expanded = activeWorkflowActionTypeGuid.HasValue && activeWorkflowActionTypeGuid.Equals( actionType.Guid );
                }
            }

            return control;
        }

        /// <summary>
        /// Determines if action type is editable.
        /// </summary>
        /// <param name="actionType">Type of the action.</param>
        private bool DetermineIfActionIsEditable( WorkflowActionType actionType )
        {
            ActionComponent actionComponent = actionType?.WorkflowAction;

            if ( actionComponent == null )
            {
                // probably adding a new workflow action and type hasn't been selected yet
                return true;
            }

            var attr = actionComponent.GetType().GetCustomAttribute<ActionCategoryAttribute>( false );

            if ( attr != null && attr.CategoryName == "HideFromUser" )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Parses the controls.
        /// </summary>
        private void ParseControls( bool expandInvalid = false )
        {
            ExpandedActivities = new List<Guid>();
            ExpandedActions = new List<Guid>();

            ActivityTypesState = new List<WorkflowActivityType>();
            int order = 0;
            foreach ( var activityEditor in phActivities.Controls.OfType<WorkflowActivityTypeEditor>() )
            {
                WorkflowActivityType workflowActivityType = activityEditor.GetWorkflowActivityType( expandInvalid );
                workflowActivityType.Order = order++;

                ActivityTypesState.Add( workflowActivityType );

                if ( activityEditor.Expanded )
                {
                    ExpandedActivities.Add( workflowActivityType.Guid );
                    ExpandedActions.AddRange( activityEditor.ExpandedActions );
                }

                if ( activityEditor.AttributesExpanded )
                {
                    ExpandedActivityAttributes.Add( workflowActivityType.Guid );
                }
            }
        }

        #endregion

        #region Sorting

        /// <summary>
        /// Sorts the activities.
        /// </summary>
        /// <param name="guid">The unique identifier.</param>
        /// <param name="newIndex">The new index.</param>
        private void SortActivities( Guid guid, int newIndex )
        {
            ParseControls();

            Guid? activeWorkflowActivityTypeGuid = null;

            var workflowActivityType = ActivityTypesState.FirstOrDefault( a => a.Guid.Equals( guid ) );
            if ( workflowActivityType != null )
            {
                activeWorkflowActivityTypeGuid = workflowActivityType.Guid;

                ActivityTypesState.Remove( workflowActivityType );
                if ( newIndex >= ActivityTypesState.Count() )
                {
                    ActivityTypesState.Add( workflowActivityType );
                }
                else
                {
                    ActivityTypesState.Insert( newIndex, workflowActivityType );
                }
            }

            int order = 0;
            foreach ( var item in ActivityTypesState )
            {
                item.Order = order++;
            }

            BuildControls( true );
        }

        /// <summary>
        /// Sorts the actions.
        /// </summary>
        /// <param name="guid">The unique identifier.</param>
        /// <param name="newIndex">The new index.</param>
        private void SortActions( Guid guid, int newIndex )
        {
            ParseControls();

            Guid? activeWorkflowActivityTypeGuid = null;
            Guid? activeWorkflowActionTypeGuid = null;

            var workflowActivityType = ActivityTypesState.FirstOrDefault( a => a.ActionTypes.Any( b => b.Guid.Equals( guid ) ) );
            if ( workflowActivityType != null )
            {
                activeWorkflowActivityTypeGuid = workflowActivityType.Guid;

                WorkflowActionType workflowActionType = workflowActivityType.ActionTypes.FirstOrDefault( a => a.Guid.Equals( guid ) );
                if ( workflowActionType != null )
                {
                    activeWorkflowActionTypeGuid = workflowActionType.Guid;

                    var workflowActionTypes = workflowActivityType.ActionTypes.ToList();

                    workflowActionTypes.Remove( workflowActionType );
                    if ( newIndex >= workflowActionTypes.Count() )
                    {
                        workflowActionTypes.Add( workflowActionType );
                    }
                    else
                    {
                        workflowActionTypes.Insert( newIndex, workflowActionType );
                    }

                    int order = 0;
                    foreach ( var item in workflowActionTypes )
                    {
                        item.Order = order++;
                    }

                    workflowActivityType.ActionTypes = workflowActionTypes;
                }
            }

            BuildControls( true, activeWorkflowActivityTypeGuid );

        }

        /// <summary>
        /// Sorts the form fields.
        /// </summary>
        /// <param name="guid">The unique identifier.</param>
        /// <param name="newIndex">The new index.</param>
        private void SortFormFields( Guid guid, int newIndex )
        {
            ParseControls();

            Guid? activeWorkflowActivityTypeGuid = null;
            Guid? activeWorkflowActionTypeGuid = null;

            WorkflowActivityType workflowActivityType = ActivityTypesState
                .FirstOrDefault( a =>
                    a.ActionTypes.Any( b =>
                        b.WorkflowForm != null &&
                        b.WorkflowForm.FormAttributes.Any( c =>
                            c.Guid.Equals( guid ) ) ) );
            if ( workflowActivityType != null )
            {
                activeWorkflowActivityTypeGuid = workflowActivityType.Guid;

                WorkflowActionType workflowActionType = workflowActivityType.ActionTypes
                    .FirstOrDefault( a =>
                        a.WorkflowForm != null &&
                        a.WorkflowForm.FormAttributes != null &&
                        a.WorkflowForm.FormAttributes.Any( b =>
                            b.Guid.Equals( guid ) ) );
                if ( workflowActionType != null )
                {
                    activeWorkflowActionTypeGuid = workflowActionType.Guid;

                    WorkflowActionFormAttribute workflowFormAttribute = workflowActionType.WorkflowForm.FormAttributes
                        .Where( a => a.Guid.Equals( guid ) )
                        .FirstOrDefault();
                    if ( workflowFormAttribute != null )
                    {

                        var workflowFormAttributes = workflowActionType.WorkflowForm.FormAttributes.ToList();

                        workflowFormAttributes.Remove( workflowFormAttribute );
                        if ( newIndex >= workflowFormAttributes.Count() )
                        {
                            workflowFormAttributes.Add( workflowFormAttribute );
                        }
                        else
                        {
                            workflowFormAttributes.Insert( newIndex, workflowFormAttribute );
                        }

                        int order = 0;
                        foreach ( var item in workflowFormAttributes )
                        {
                            item.Order = order++;
                        }

                        workflowActionType.WorkflowForm.FormAttributes = workflowFormAttributes;
                    }
                }
            }

            BuildControls( true, activeWorkflowActivityTypeGuid, activeWorkflowActionTypeGuid );
        }

        /// <summary>
        /// Reorders the attribute list.
        /// </summary>
        /// <param name="itemList">The item list.</param>
        /// <param name="oldIndex">The old index.</param>
        /// <param name="newIndex">The new index.</param>
        private void SortAttributes( List<Attribute> attributeList, int oldIndex, int newIndex )
        {
            var movedItem = attributeList.Where( a => a.Order == oldIndex ).FirstOrDefault();
            if ( movedItem != null )
            {
                if ( newIndex < oldIndex )
                {
                    // Moved up
                    foreach ( var otherItem in attributeList.Where( a => a.Order < oldIndex && a.Order >= newIndex ) )
                    {
                        otherItem.Order = otherItem.Order + 1;
                    }
                }
                else
                {
                    // Moved Down
                    foreach ( var otherItem in attributeList.Where( a => a.Order > oldIndex && a.Order <= newIndex ) )
                    {
                        otherItem.Order = otherItem.Order - 1;
                    }
                }

                movedItem.Order = newIndex;
            }
        }

        /// <summary>
        /// Reorder attributes.
        /// </summary>
        private void ReOrderAttributes( List<Attribute> attributeList )
        {
            attributeList = attributeList.OrderBy( a => a.Order ).ToList();
            int order = 0;
            attributeList.ForEach( a => a.Order = order++ );
        }

        #endregion

        #region Attribute Grid

        /// <summary>
        /// Binds the group type attributes grid.
        /// </summary>
        private void BindAttributesGrid()
        {
            gAttributes.DataSource = AttributesState
                .OrderBy( a => a.Order )
                .ThenBy( a => a.Name )
                .Select( a => new
                {
                    a.Id,
                    a.Guid,
                    a.Name,
                    a.Description,
                    a.Key,
                    FieldType = FieldTypeCache.GetName( a.FieldTypeId ),
                    a.IsRequired
                } )
                .ToList();
            gAttributes.DataBind();
        }

        /// <summary>
        /// Shows the attribute edit.
        /// </summary>
        /// <param name="attributeGuid">The attribute unique identifier.</param>
        private void ShowAttributeEdit( Guid attributeGuid )
        {

            SetAttributeEditor( attributeGuid );

            ShowDialog( "Attributes" );

            BuildControls( true );
        }

        /// <summary>
        /// Saves the attributes.
        /// </summary>
        /// <param name="entityTypeId">The entity type identifier.</param>
        /// <param name="qualifierColumn">The qualifier column.</param>
        /// <param name="qualifierValue">The qualifier value.</param>
        /// <param name="attributes">The attributes.</param>
        /// <param name="rockContext">The rock context.</param>
        private void SaveAttributes( int entityTypeId, string qualifierColumn, string qualifierValue, List<Attribute> attributes, RockContext rockContext )
        {
            // Get the existing attributes for this entity type and qualifier value
            var attributeService = new AttributeService( rockContext );
            var existingAttributes = attributeService.GetByEntityTypeQualifier( entityTypeId, qualifierColumn, qualifierValue, true );

            // Delete any of those attributes that were removed in the UI
            var selectedAttributeGuids = attributes.Select( a => a.Guid );
            foreach ( var attr in existingAttributes.Where( a => !selectedAttributeGuids.Contains( a.Guid ) ).ToList() )
            {
                attributeService.Delete( attr );
                rockContext.SaveChanges();
            }

            // Update the Attributes that were assigned in the UI
            foreach ( var attribute in attributes )
            {
                Helper.SaveAttributeEdits( attribute, entityTypeId, qualifierColumn, qualifierValue, rockContext );
            }
        }

        private void SetAttributeEditor( Guid attributeGuid )
        {
            dlgActivityAttribute.SubTitle = string.Empty;
            Attribute attribute;
            if ( attributeGuid.Equals( Guid.Empty ) )
            {
                attribute = new Attribute();
                attribute.FieldTypeId = FieldTypeCache.Get( Rock.SystemGuid.FieldType.TEXT ).Id;
                edtAttributes.ActionTitle = ActionTitle.Add( "attribute for workflows of workflow type " + tbName.Text );
            }
            else
            {
                attribute = AttributesState.First( a => a.Guid.Equals( attributeGuid ) );
                edtAttributes.ActionTitle = ActionTitle.Edit( "attribute for workflows of workflow type " + tbName.Text );
            }

            edtAttributes.ReservedKeyNames = AttributesState.Where( a => !a.Guid.Equals( attributeGuid ) ).Select( a => a.Key ).ToList();

            edtAttributes.SetAttributeProperties( attribute, typeof( Rock.Model.Workflow ) );
        }

        private void SaveAttributeToAttributeState()
        {
            var attribute = edtAttributes.SaveChangesToStateCollection( AttributesState );

            // Controls will show warnings
            if ( !attribute.IsValid )
            {
                return;
            }

            ReOrderAttributes( AttributesState );
            BindAttributesGrid();
        }

        #endregion

        #region Activity Attribute Grid

        /// <summary>
        /// Shows the attribute edit.
        /// </summary>
        /// <param name="attributeGuid">The attribute unique identifier.</param>
        private void ShowActivityAttributeEdit( Guid activityTypeGuid, Guid attributeGuid )
        {
            dlgActivityAttribute.SubTitle = string.Empty;
            if ( ActivityAttributesState.ContainsKey( activityTypeGuid ) )
            {
                var attributeList = ActivityAttributesState[activityTypeGuid];

                Attribute attribute;
                if ( attributeGuid.Equals( Guid.Empty ) )
                {
                    attribute = new Attribute();
                    attribute.FieldTypeId = FieldTypeCache.Get( Rock.SystemGuid.FieldType.TEXT ).Id;
                    edtActivityAttributes.ActionTitle = ActionTitle.Add( "Add Activity Attribute" );
                }
                else
                {
                    attribute = attributeList.First( a => a.Guid.Equals( attributeGuid ) );
                    edtActivityAttributes.ActionTitle = ActionTitle.Edit( "Edit Activity Attribute" );
                }

                edtActivityAttributes.ReservedKeyNames = attributeList.Where( a => !a.Guid.Equals( attributeGuid ) ).Select( a => a.Key ).ToList();

                edtActivityAttributes.SetAttributeProperties( attribute, typeof( WorkflowActivity ) );

                hfActivityTypeGuid.Value = activityTypeGuid.ToString();

                ShowDialog( "ActivityAttributes" );
            }

            BuildControls( true );
        }

        /// <summary>
        /// Save the current Activity Attribute.
        /// </summary>
        /// <returns></returns>
        protected Guid SaveAttributeActivityToActivityAttributesState()
        {
            var activityTypeGuid = hfActivityTypeGuid.Value.AsGuid();

            if ( ActivityAttributesState.ContainsKey( activityTypeGuid ) )
            {
                var attributesState = ActivityAttributesState[activityTypeGuid];
                var attribute = edtActivityAttributes.SaveChangesToStateCollection( attributesState );

                // Controls will show warnings
                if ( !attribute.IsValid )
                {
                    return Guid.Empty;
                }

                ReOrderAttributes( attributesState );
            }

            hfActivityTypeGuid.Value = string.Empty;

            return activityTypeGuid;
        }

        #endregion

        #region Dialog

        /// <summary>
        /// Shows the dialog.
        /// </summary>
        /// <param name="dialog">The dialog.</param>
        /// <param name="setValues">if set to <c>true</c> [set values].</param>
        private void ShowDialog( string dialog, bool setValues = false )
        {
            hfActiveDialog.Value = dialog.ToUpper().Trim();
            ShowDialog( setValues );
        }

        /// <summary>
        /// Shows the dialog.
        /// </summary>
        /// <param name="setValues">if set to <c>true</c> [set values].</param>
        private void ShowDialog( bool setValues = false )
        {
            switch ( hfActiveDialog.Value )
            {
                case "ATTRIBUTES":
                    dlgAttribute.Show();
                    break;
                case "ACTIVITYATTRIBUTES":
                    dlgActivityAttribute.Show();
                    break;
            }
        }

        /// <summary>
        /// Hides the dialog.
        /// </summary>
        private void HideDialog()
        {
            switch ( hfActiveDialog.Value )
            {
                case "ATTRIBUTES":
                    dlgAttribute.Hide( upDetail.ClientID );
                    break;
                case "ACTIVITYATTRIBUTES":
                    dlgActivityAttribute.Hide( upDetail.ClientID );
                    break;
            }

            hfActiveDialog.Value = string.Empty;
        }

        #endregion

        #endregion
    }
}