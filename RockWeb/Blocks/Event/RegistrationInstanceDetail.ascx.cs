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

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Web.UI;

using Rock;
using Rock.Attribute;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Web.UI;
using Rock.Web.UI.Controls;

namespace RockWeb.Blocks.Event
{
    /// <summary>
    /// A Block that allows viewing and editing an event registration instance.
    /// </summary>
    [DisplayName( "Registration Instance - Instance Detail" )]
    [Category( "Event" )]
    [Description( "Displays the details of a Registration Instance for viewing and editing." )]

    #region Block Attributes

    [AccountField(
        "Default Account",
        Description = "The default account to use for new registration instances",
        Key = AttributeKey.DefaultAccount,
        IsRequired = false,
        DefaultValue = Rock.SystemGuid.FinancialAccount.EVENT_REGISTRATION,
        Order = 0 )]

    [LinkedPage(
        "Payment Reminder Page",
        Key = AttributeKey.PaymentReminderPage,
        Description = "The page for manually sending payment reminders.",
        IsRequired = false,
        Order = 1 )]

    [LinkedPage(
        "Group Placement Page",
        Key = AttributeKey.GroupPlacementPage,
        DefaultValue = Rock.SystemGuid.Page.GROUP_PLACEMENT + "," + Rock.SystemGuid.PageRoute.GROUP_PLACEMENT,
        Description = "The page for managing group placements.",
        IsRequired = false,
        Order = 2 )]

    #endregion Block Attributes

    [Rock.Cms.DefaultBlockRole( Rock.Enums.Cms.BlockRole.Primary )]
    [Rock.SystemGuid.BlockTypeGuid( "22B67EDB-6D13-4D29-B722-DF45367AA3CB" )]
    public partial class RegistrationInstanceDetail : RegistrationInstanceBlock
    {
        #region Attribute Keys

        /// <summary>
        /// Keys to use for Block Attributes.
        /// </summary>
        private static class AttributeKey
        {
            /// <summary>
            /// The default account for a new Registration Instance.
            /// </summary>
            public const string DefaultAccount = "DefaultAccount";

            public const string PaymentReminderPage = "PaymentReminderPage";

            public const string GroupPlacementPage = "GroupPlacementPage";
        }

        #endregion Attribute Keys

        #region Page Parameter Keys

        private static class PageParameterKey
        {
            /// <summary>
            /// The Registration Instance identifier
            /// </summary>
            public const string RegistrationInstanceId = "RegistrationInstanceId";

            /// <summary>
            /// The Registration Template identifier.
            /// </summary>
            public const string RegistrationTemplateId = "RegistrationTemplateId";
        }

        #endregion Page Parameter Keys

        #region Fields

        #endregion Fields

        #region Properties

        #endregion Properties

        #region Base Control Methods

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Init" /> event.
        /// </summary>
        /// <param name="e">An <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );

            // this event gets fired after block settings are updated. it's nice to repaint the screen if these settings would alter it
            this.BlockUpdated += Block_BlockUpdated;
            this.AddConfigurationUpdateTrigger( upnlContent );

            string deleteScript = @"
    $('a.js-delete-instance').on('click', function( e ){
        e.preventDefault();
        Rock.dialogs.confirm('Are you sure you want to delete this registration instance? All of the registrations and registrants will also be deleted!', function (result) {
            if (result) {
                if ( $('input.js-instance-has-payments').val() && $('input.js-instance-has-payments').val().toLowerCase() === 'true' ) {
                    Rock.dialogs.confirm('This registration instance also has registrations with payments. Are you sure that you want to delete the instance?<br/><small>The payment plan will be deactivated and will no longer be associated with a registration.</small>', function (result) {
                        if (result) {
                            window.location = e.target.href ? e.target.href : e.target.parentElement.href;
                        }
                    });
                } else {
                    window.location = e.target.href ? e.target.href : e.target.parentElement.href;
                }
            }
        });
    });
";
            ScriptManager.RegisterStartupScript( btnDelete, btnDelete.GetType(), "deleteInstanceScript", deleteScript, true );
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            if ( !Page.IsPostBack )
            {
                ShowDetail();
            }
            else
            {
                SetFollowingOnPostback();
            }

            base.OnLoad( e );
        }

        /// <summary>
        /// Gets the breadcrumbs for the page on which this block resides.
        /// </summary>
        /// <param name="pageReference">The page reference.</param>
        /// <returns></returns>
        public override List<BreadCrumb> GetBreadCrumbs( PageReference pageReference )
        {
            var breadCrumbs = new List<BreadCrumb>();

            int? registrationInstanceId = GetIdFromPageParameter( PageParameterKey.RegistrationInstanceId );

            if ( registrationInstanceId.HasValue )
            {
                var registrationInstance = GetSharedRegistrationInstance( registrationInstanceId.Value );

                if ( registrationInstance != null && registrationInstance.IsAuthorized( Authorization.VIEW, CurrentPerson ) )
                {
                    var breadCrumbReference = new PageReference( pageReference );
                    breadCrumbReference.Parameters.AddOrReplace( PageParameterKey.RegistrationInstanceId, registrationInstanceId.ToString() );
                    breadCrumbs.Add( new BreadCrumb( registrationInstance.ToString(), breadCrumbReference ) );

                    return breadCrumbs;
                }
            }

            if ( registrationInstanceId == 0 )
            {
                breadCrumbs.Add( new BreadCrumb( "New Registration Instance", pageReference ) );
                return breadCrumbs;
            }

            return breadCrumbs;
        }

        /// <summary>
        /// Handles the BlockUpdated event of the control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Block_BlockUpdated( object sender, EventArgs e )
        {
        }

        #endregion Base Control Methods

        #region Events

        /// <summary>
        /// Handles the Click event of the btnEdit control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnEdit_Click( object sender, EventArgs e )
        {
            using ( var rockContext = new RockContext() )
            {
                var registrationInstance = new RegistrationInstanceService( rockContext ).Get( hfRegistrationInstanceId.Value.AsInteger() );

                // The instance id comes from a hidden field, so re-check edit rights before showing the edit form.
                if ( registrationInstance == null || !CanEditRegistrationInstance( registrationInstance ) )
                {
                    nbEditModeMessage.Heading = "Information";
                    nbEditModeMessage.Text = EditModeMessage.NotAuthorizedToEdit( RegistrationInstance.FriendlyTypeName );
                    return;
                }

                ShowEditDetails( registrationInstance, rockContext );
            }
        }

        /// <summary>
        /// Handles the Click event of the btnDelete control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnDelete_Click( object sender, EventArgs e )
        {
            using ( var rockContext = new RockContext() )
            {
                var service = new RegistrationInstanceService( rockContext );
                var financialScheduledTransactionService = new FinancialScheduledTransactionService( rockContext );
                var registrationInstance = service.Get( hfRegistrationInstanceId.Value.AsInteger() );

                if ( registrationInstance != null )
                {
                    int registrationTemplateId = registrationInstance.RegistrationTemplateId;

                    if ( UserCanEdit ||
                         registrationInstance.IsAuthorized( Authorization.EDIT, CurrentPerson ) ||
                         registrationInstance.IsAuthorized( Authorization.ADMINISTRATE, this.CurrentPerson ) )
                    {
                        var registrationService = new RegistrationService( rockContext );
                        var errors = new List<string>();
                        var warnings = new List<string>();
                        
                        foreach ( var registration in registrationInstance.Registrations.ToList() )
                        {
                            var success = registrationService.TryCancelPaymentPlan( registration, financialScheduledTransactionService, out var error, out var warning );
                            string registrationInfo = $"Registration Id {registration.Id} ({registration.FirstName} {registration.LastName})";
                            if ( !success )
                            {
                                errors.Add( $"{registrationInfo}: {error ?? "Unknown error"}" );
                            }
                            if ( !string.IsNullOrWhiteSpace( warning ) )
                            {
                                warnings.Add( $"{registrationInfo}: {warning}" );
                            }
                        }

                        if ( errors.Any() )
                        {
                            mdDeleteWarning.Show( "The following registrations could not have their payment plans cancelled:<br/>" + string.Join( "<br/>", errors ), ModalAlertType.Warning );
                            return;
                        }
                        if ( warnings.Any() )
                        {
                            mdDeleteWarning.Show( "Warnings occurred for the following registrations:<br/>" + string.Join( "<br/>", warnings ), ModalAlertType.Warning );
                            return;
                        }

                        /*
                            7/7/2025 - MSE

                            If we get here, then all payment plans are marked as cancelled in-memory via TryCancelPaymentPlan.

                            The reason the database save operation was lifted out of TryCancelPaymentPlan and placed here is to ensure transactional consistency.
                            If ANY payment plan fails to cancel (due to an error or warning), we skip saving everything --- preventing a scenario where some payment plans 
                            are cancelled in the database, but the associated registration records are not removed (since we return early 
                            if errors or warnings are present).

                        */

                        rockContext.SaveChanges();

                        rockContext.WrapTransaction( () =>
                        {
                            registrationService.DeleteRange( registrationInstance.Registrations );
                            service.Delete( registrationInstance );
                            rockContext.SaveChanges();
                        } );

                        var qryParams = new Dictionary<string, string> { { PageParameterKey.RegistrationTemplateId, registrationTemplateId.ToString() } };
                        NavigateToParentPage( qryParams );
                    }
                    else
                    {
                        mdDeleteWarning.Show( "You are not authorized to delete this registration instance.", ModalAlertType.Information );
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// Handles the Click event of the btnSendPaymentReminder control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnSendPaymentReminder_Click( object sender, EventArgs e )
        {
            Dictionary<string, string> queryParms = new Dictionary<string, string>();
            queryParms.Add( PageParameterKey.RegistrationInstanceId, GetIdFromPageParameter( PageParameterKey.RegistrationInstanceId ).ToString() );
            NavigateToLinkedPage( AttributeKey.PaymentReminderPage, queryParms );
        }

        /// <summary>
        /// Handles the Click event of the btnSave control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnSave_Click( object sender, EventArgs e )
        {
            RegistrationInstance registrationInstance = null;

            bool newInstance = false;

            int? existingRegistrationTemplateId = PageParameter( PageParameterKey.RegistrationTemplateId ).AsIntegerOrNull() ?? hfRegistrationTemplateId.Value.AsIntegerOrNull();

            using ( var rockContext = new RockContext() )
            {
                var registrationInstanceService = new RegistrationInstanceService( rockContext );

                int? registrationInstanceId = hfRegistrationInstanceId.Value.AsIntegerOrNull();
                if ( registrationInstanceId.HasValue )
                {
                    registrationInstance = registrationInstanceService.Get( registrationInstanceId.Value );

                    // The instance id comes from a hidden field, so re-check edit rights on the existing instance.
                    if ( registrationInstance != null && !CanEditRegistrationInstance( registrationInstance ) )
                    {
                        nbEditModeMessage.Heading = "Information";
                        nbEditModeMessage.Text = EditModeMessage.NotAuthorizedToEdit( RegistrationInstance.FriendlyTypeName );
                        return;
                    }
                }

                if ( registrationInstance == null )
                {
                    registrationInstance = new RegistrationInstance();
                    if ( existingRegistrationTemplateId.HasValue )
                    {
                        registrationInstance.RegistrationTemplateId = existingRegistrationTemplateId.Value;
                        registrationInstance.RegistrationTemplate = new RegistrationTemplateService( rockContext ).Get( existingRegistrationTemplateId.Value );
                    }

                    // Instance security comes from the template, so check edit rights on the new instance.
                    if ( !CanEditRegistrationInstance( registrationInstance ) )
                    {
                        nbEditModeMessage.Heading = "Information";
                        nbEditModeMessage.Text = EditModeMessage.NotAuthorizedToEdit( RegistrationInstance.FriendlyTypeName );
                        return;
                    }

                    registrationInstanceService.Add( registrationInstance );
                    newInstance = true;
                }

                rieDetails.GetValue( registrationInstance );

                if ( !Page.IsValid )
                {
                    return;
                }

                rockContext.SaveChanges();
            }

            if ( newInstance )
            {
                var qryParams = new Dictionary<string, string>();
                if ( existingRegistrationTemplateId.HasValue )
                {
                    qryParams.Add( PageParameterKey.RegistrationTemplateId, existingRegistrationTemplateId.ToString() );
                }

                qryParams.Add( PageParameterKey.RegistrationInstanceId, registrationInstance.Id.ToString() );
                NavigateToCurrentPage( qryParams );
            }
            else
            {
                // Reload instance and show readonly view
                using ( var rockContext = new RockContext() )
                {
                    registrationInstance = new RegistrationInstanceService( rockContext ).Get( registrationInstance.Id );
                    ShowReadonlyDetails( registrationInstance );

                    // show send payment reminder link
                    if ( !string.IsNullOrWhiteSpace( GetAttributeValue( AttributeKey.PaymentReminderPage ) ) &&
                        ( ( registrationInstance.RegistrationTemplate.SetCostOnInstance.HasValue && registrationInstance.RegistrationTemplate.SetCostOnInstance == true && registrationInstance.Cost.HasValue && registrationInstance.Cost.Value > 0 ) ||
                            registrationInstance.RegistrationTemplate.Cost > 0 ||
                            registrationInstance.RegistrationTemplate.Fees.Count > 0 ) )
                    {
                        btnSendPaymentReminder.Visible = true;
                    }
                    else
                    {
                        btnSendPaymentReminder.Visible = false;
                    }
                }
            }
        }

        /// <summary>
        /// Handles the Click event of the btnCancel control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnCancel_Click( object sender, EventArgs e )
        {
            if ( hfRegistrationInstanceId.Value.Equals( "0" ) )
            {
                var qryParams = new Dictionary<string, string>();

                int? parentTemplateId = PageParameter( PageParameterKey.RegistrationTemplateId ).AsIntegerOrNull();
                if ( parentTemplateId.HasValue )
                {
                    qryParams[PageParameterKey.RegistrationTemplateId] = parentTemplateId.ToString();
                }

                // Cancelling on Add.  Return to Grid
                NavigateToParentPage( qryParams );
            }
            else
            {
                // Cancelling on Edit.  Return to Details
                using ( var rockContext = new RockContext() )
                {
                    RegistrationInstanceService service = new RegistrationInstanceService( rockContext );
                    RegistrationInstance item = service.Get( int.Parse( hfRegistrationInstanceId.Value ) );
                    ShowReadonlyDetails( item );
                }
            }
        }

        /// <summary>
        /// Handles the Click event of the lbTemplate control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void lbTemplate_Click( object sender, EventArgs e )
        {
            var qryParams = new Dictionary<string, string>();
            using ( var rockContext = new RockContext() )
            {
                var service = new RegistrationInstanceService( rockContext );
                var registrationInstance = service.Get( hfRegistrationInstanceId.Value.AsInteger() );
                if ( registrationInstance != null )
                {
                    qryParams.Add( PageParameterKey.RegistrationTemplateId, registrationInstance.RegistrationTemplateId.ToString() );
                }
            }

            NavigateToParentPage( qryParams );
        }

        protected void btnCopy_Click( object sender, EventArgs e )
        {
            // The instance id comes from a hidden field, so it must match the instance on the page.
            var registrationInstanceId = hfRegistrationInstanceId.Value.AsIntegerOrNull();
            if ( !registrationInstanceId.HasValue || registrationInstanceId != GetIdFromPageParameter( PageParameterKey.RegistrationInstanceId ) )
            {
                return;
            }

            var rockContext = new RockContext();
            var registrationInstance = new RegistrationInstanceService( rockContext ).Get( registrationInstanceId.Value );
            if ( registrationInstance != null )
            {
                // Clone the Registration Instance without the old Id.
                var newRegistrationInstance = registrationInstance.CloneWithoutIdentity();

                // delete account from registration if account is inactive
                if( !registrationInstance.Account.IsActive )
                {
                    newRegistrationInstance.Account = null;
                    newRegistrationInstance.AccountId = 0;
                }
                
                newRegistrationInstance.ReminderSent = false;
                newRegistrationInstance.SendReminderDateTime = null;

                newRegistrationInstance.Name = registrationInstance.Name + " - Copy";
                newRegistrationInstance.IsActive = true;

                if ( newRegistrationInstance.RegistrationTemplateId > 0 )
                {
                    newRegistrationInstance.RegistrationTemplate = new RegistrationTemplateService( rockContext ).Get( newRegistrationInstance.RegistrationTemplateId );
                }

                // Copying creates a new instance, so require the same edit rights as adding one.
                if ( !CanEditRegistrationInstance( newRegistrationInstance ) )
                {
                    nbEditModeMessage.Heading = "Information";
                    nbEditModeMessage.Text = EditModeMessage.NotAuthorizedToEdit( RegistrationInstance.FriendlyTypeName );
                    return;
                }

                hfRegistrationInstanceId.Value = newRegistrationInstance.Id.ToString();
                hfRegistrationTemplateId.Value = newRegistrationInstance.RegistrationTemplateId.ToString();

                registrationInstance.LoadAttributes();
                newRegistrationInstance.CopyAttributesFrom( registrationInstance );

                ShowEditDetails( newRegistrationInstance, rockContext );
            }
        }

        #endregion Events

        #region Methods

        /// <summary>
        /// Gets the registration instance.
        /// </summary>
        /// <param name="registrationInstanceId">The registration instance identifier.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns></returns>
        private RegistrationInstance GetRegistrationInstance( int registrationInstanceId, RockContext rockContext = null )
        {
            return base.GetRegistrationInstance( registrationInstanceId, rockContext );
        }

        /// <summary>
        /// Determines whether the current person can edit the registration instance. This is
        /// the same check used by <see cref="ShowDetail()"/> to decide whether to show the edit button.
        /// </summary>
        /// <param name="registrationInstance">The registration instance.</param>
        /// <returns><c>true</c> if the current person can edit the registration instance; otherwise, <c>false</c>.</returns>
        private bool CanEditRegistrationInstance( RegistrationInstance registrationInstance )
        {
            return UserCanEdit
                || registrationInstance.IsAuthorized( Authorization.EDIT, CurrentPerson )
                || registrationInstance.IsAuthorized( Authorization.ADMINISTRATE, CurrentPerson );
        }

        /// <summary>
        /// Shows the detail.
        /// </summary>
        /// <param name="itemId">The item id value.</param>
        public void ShowDetail( int itemId )
        {
            ShowDetail();
        }

        /// <summary>
        /// Shows the detail.
        /// </summary>
        private void ShowDetail()
        {
            int? registrationInstanceId = GetIdFromPageParameter( PageParameterKey.RegistrationInstanceId );
            int? parentTemplateId = PageParameter( PageParameterKey.RegistrationTemplateId ).AsIntegerOrNull();

            if ( !registrationInstanceId.HasValue )
            {
                pnlDetails.Visible = false;
                return;
            }

            using ( var rockContext = new RockContext() )
            {
                RegistrationInstance registrationInstance = null;
                if ( registrationInstanceId.HasValue )
                {
                    registrationInstance = GetRegistrationInstance( registrationInstanceId.Value, rockContext );
                }

                if ( registrationInstance == null && registrationInstanceId.HasValue && registrationInstanceId.Value > 0 )
                {
                    nbEntityNotFound.Text = "The specified Registration Instance could not be found.";
                    nbEntityNotFound.Visible = true;
                    pnlMainContent.Visible = false;
                    return;
                }

                /*
                    10/12/2026 - MSE

                    The instance is loaded from the page parameter and was shown
                    read only to anyone without Edit, so a person could read an
                    instance in a template or category they can not view. VIEW
                    falls back to the template and its category.

                    Reason: Enforce registration template security on this block.
                */
                if ( registrationInstance != null && !registrationInstance.IsAuthorized( Authorization.VIEW, CurrentPerson ) )
                {
                    nbEntityNotFound.Text = EditModeMessage.NotAuthorizedToView( Rock.Model.RegistrationInstance.FriendlyTypeName );
                    nbEntityNotFound.Visible = true;
                    pnlMainContent.Visible = false; 
                    return;
                }

                if ( registrationInstance == null )
                {
                    registrationInstance = new RegistrationInstance();
                    registrationInstance.Id = 0;
                    registrationInstance.IsActive = true;
                    registrationInstance.RegistrationTemplateId = parentTemplateId ?? 0;

                    Guid? accountGuid = GetAttributeValue( AttributeKey.DefaultAccount ).AsGuidOrNull();
                    if ( accountGuid.HasValue )
                    {
                        var account = FinancialAccountCache.Get( accountGuid.Value );
                        registrationInstance.AccountId = account != null && account.IsActive ? account.Id : 0;
                    }

                    // Do not allow copying an empty Registration Instance.
                    btnCopy.Visible = false;
                }

                if ( registrationInstance.RegistrationTemplate == null && registrationInstance.RegistrationTemplateId > 0 )
                {
                    registrationInstance.RegistrationTemplate = new RegistrationTemplateService( rockContext )
                        .Get( registrationInstance.RegistrationTemplateId );
                }

                hlType.Visible = registrationInstance.RegistrationTemplate != null;
                hlType.Text = registrationInstance.RegistrationTemplate != null ? registrationInstance.RegistrationTemplate.Name : string.Empty;

                // Display the status of whether the registration is open or not
                var registrationIsOpen = ( registrationInstance.StartDateTime == null || registrationInstance.StartDateTime.Value <= RockDateTime.Now )
                                            && ( registrationInstance.EndDateTime == null || registrationInstance.EndDateTime.Value >= RockDateTime.Now );

                if ( registrationIsOpen )
                {
                    hlStatus.Text = "Open";
                    hlStatus.LabelType = LabelType.Success;
                }
                else
                {
                    hlStatus.Text = "Closed";
                    hlStatus.LabelType = LabelType.Type;
                }

                lWizardTemplateName.Text = hlType.Text;

                pnlDetails.Visible = true;
                hfRegistrationInstanceId.Value = registrationInstance.Id.ToString();
                hfRegistrationTemplateId.Value = registrationInstance.RegistrationTemplateId.ToString();

                FollowingsHelper.SetFollowing( registrationInstance, pnlFollowing, this.CurrentPerson );

                // render UI based on Authorized
                bool readOnly = false;

                bool canEdit = UserCanEdit ||
                    registrationInstance.IsAuthorized( Authorization.EDIT, CurrentPerson ) ||
                    registrationInstance.IsAuthorized( Authorization.ADMINISTRATE, CurrentPerson );

                nbEditModeMessage.Text = string.Empty;

                // User must have 'Edit' rights to block, or 'Edit' or 'Administrate' rights to instance
                if ( !canEdit )
                {
                    readOnly = true;
                    nbEditModeMessage.Heading = "Information";
                    nbEditModeMessage.Text = EditModeMessage.NotAuthorizedToEdit( RegistrationInstance.FriendlyTypeName );
                }

                if ( readOnly )
                {
                    btnEdit.Visible = false;
                    btnDelete.Visible = false;
                    btnCopy.Visible = false;

                    ShowReadonlyDetails( registrationInstance, false );
                }
                else
                {
                    btnEdit.Visible = true;
                    btnDelete.Visible = true;

                    if ( registrationInstance.Id > 0 )
                    {
                        ShowReadonlyDetails( registrationInstance, false );
                    }
                    else
                    {
                        ShowEditDetails( registrationInstance, rockContext );
                    }
                }

                // show send payment reminder link
                if ( !string.IsNullOrWhiteSpace( GetAttributeValue( AttributeKey.PaymentReminderPage ) ) &&
                    ( ( registrationInstance.RegistrationTemplate.SetCostOnInstance.HasValue && registrationInstance.RegistrationTemplate.SetCostOnInstance == true && registrationInstance.Cost.HasValue && registrationInstance.Cost.Value > 0 ) ||
                    registrationInstance.RegistrationTemplate.Cost > 0 ||
                    registrationInstance.RegistrationTemplate.Fees.Count > 0 ) )
                {
                    btnSendPaymentReminder.Visible = true;
                }
                else
                {
                    btnSendPaymentReminder.Visible = false;
                }
            }
        }

        /// <summary>
        /// Gets the entity identifier from a page parameter that contains either an integer Id or an IdKey.
        /// </summary>
        /// <param name="pageParameterKey">The page parameter key.</param>
        /// <returns>The entity identifier, or <c>null</c> if the page parameter is not a valid Id or IdKey.</returns>
        private int? GetIdFromPageParameter( string pageParameterKey )
        {
            var id = PageParameter( pageParameterKey ).AsIntegerOrNull();

            // See if it's an IdKey...
            if ( id == null )
            {
                id = Rock.Utility.IdHasher.Instance.GetId( PageParameter( pageParameterKey ) );
            }

            return id;
        }

        /// <summary>
        /// Sets the following on postback.
        /// </summary>
        private void SetFollowingOnPostback()
        {
            int? registrationInstanceId = GetIdFromPageParameter( PageParameterKey.RegistrationInstanceId );
            if ( registrationInstanceId.HasValue )
            {
                using ( var rockContext = new RockContext() )
                {
                    RegistrationInstance registrationInstance = GetRegistrationInstance( registrationInstanceId.Value, rockContext );
                    if ( registrationInstance != null )
                    {
                        FollowingsHelper.SetFollowing( registrationInstance, pnlFollowing, this.CurrentPerson );
                    }
                }
            }
        }

        /// <summary>
        /// Shows the edit details.
        /// </summary>
        /// <param name="RegistrationTemplate">The registration template.</param>
        /// <param name="rockContext">The rock context.</param>
        private void ShowEditDetails( RegistrationInstance instance, RockContext rockContext )
        {
            if ( instance.Id == 0 )
            {
                lReadOnlyTitle.Text = ActionTitle.Add( RegistrationInstance.FriendlyTypeName ).FormatAsHtmlTitle();
                hlInactive.Visible = false;
                lWizardInstanceName.Text = "New Instance";
            }
            else
            {
                lWizardInstanceName.Text = instance.Name;
            }

            pdAuditDetails.Visible = false;
            SetEditMode( true );

            rieDetails.SetValue( instance );
        }

        /// <summary>
        /// Shows the readonly details.
        /// </summary>
        /// <param name="registrationInstance">The registration template.</param>
        /// <param name="setTab">if set to <c>true</c> [set tab].</param>
        private void ShowReadonlyDetails( RegistrationInstance registrationInstance, bool setTab = true )
        {
            SetEditMode( false );

            pdAuditDetails.SetEntity( registrationInstance, ResolveRockUrl( "~" ) );

            hfRegistrationInstanceId.SetValue( registrationInstance.Id );

            lReadOnlyTitle.Text = registrationInstance.Name.FormatAsHtmlTitle();
            hlInactive.Visible = registrationInstance.IsActive == false;

            lWizardInstanceName.Text = registrationInstance.Name;
            lName.Text = registrationInstance.Name;

            if ( registrationInstance.RegistrationTemplate.SetCostOnInstance ?? false )
            {
                lCost.Text = registrationInstance.Cost.FormatAsCurrency();
                lMinimumInitialPayment.Visible = registrationInstance.MinimumInitialPayment.HasValue;
                lMinimumInitialPayment.Text = registrationInstance.MinimumInitialPayment.HasValue ? registrationInstance.MinimumInitialPayment.Value.FormatAsCurrency() : string.Empty;
                lDefaultPaymentAmount.Visible = registrationInstance.DefaultPayment.HasValue;
                lDefaultPaymentAmount.Text = registrationInstance.DefaultPayment.HasValue ? registrationInstance.DefaultPayment.Value.FormatAsCurrency() : string.Empty;
            }
            else
            {
                lCost.Visible = false;
                lMinimumInitialPayment.Visible = false;
                lDefaultPaymentAmount.Visible = false;
            }

            // Display the status of whether the registration is open or not
            var registrationIsOpen = ( registrationInstance.StartDateTime == null || registrationInstance.StartDateTime.Value <= RockDateTime.Now )
                                        && ( registrationInstance.EndDateTime == null || registrationInstance.EndDateTime.Value >= RockDateTime.Now );

            if ( registrationIsOpen )
            {
                hlStatus.Text = "Open";
                hlStatus.LabelType = LabelType.Success;
            }
            else
            {
                hlStatus.Text = "Closed";
                hlStatus.LabelType = LabelType.Type;
            }

            lAccount.Visible = registrationInstance.Account != null;
            lAccount.Text = registrationInstance.Account != null ? registrationInstance.Account.Name : string.Empty;

            lMaxAttendees.Visible = registrationInstance.MaxAttendees >= 0;
            lMaxAttendees.Text = registrationInstance.MaxAttendees >= 0 ?
                    registrationInstance.MaxAttendees.Value.ToString( "N0" ) :
                    string.Empty;
            lWorkflowType.Text = registrationInstance.RegistrationWorkflowType != null ?
                registrationInstance.RegistrationWorkflowType.Name : string.Empty;
            lWorkflowType.Visible = !string.IsNullOrWhiteSpace( lWorkflowType.Text );

            lStartDate.Text = registrationInstance.StartDateTime.HasValue ?
                registrationInstance.StartDateTime.Value.ToShortDateString() : string.Empty;
            lStartDate.Visible = registrationInstance.StartDateTime.HasValue;
            lEndDate.Text = registrationInstance.EndDateTime.HasValue ?
            registrationInstance.EndDateTime.Value.ToShortDateString() : string.Empty;
            lEndDate.Visible = registrationInstance.EndDateTime.HasValue;

            lDetails.Visible = !string.IsNullOrWhiteSpace( registrationInstance.Details );
            lDetails.Text = registrationInstance.Details;
            btnCopy.ToolTip = $"Copy { registrationInstance.Name }";

            bool hasPayments = registrationInstance.Registrations.Any( r => r.PaymentPlanFinancialScheduledTransaction != null && r.PaymentPlanFinancialScheduledTransaction.IsActive );
            hfHasPayments.Value = hasPayments.ToString();

            using ( var rockContext = new RockContext() )
            {
                var placementService = new RegistrationTemplatePlacementService( rockContext );

                var rawPlacements = placementService
                    .Queryable()
                    .Where( p => p.RegistrationTemplateId == registrationInstance.RegistrationTemplateId )
                    .Select( p => new { p.Id, p.Name } )
                    .ToList();

                var templatePlacements = rawPlacements
                    .Select( p => new
                    {
                        Name = p.Name,
                        Url = LinkedPageUrl( AttributeKey.GroupPlacementPage, new Dictionary<string, string>
                        {
                { PageParameterKey.RegistrationInstanceId, registrationInstance.Id.ToString() },
                { "RegistrationTemplatePlacementId", p.Id.ToString() },
                { "ReturnUrl", GetCurrentPageUrl() }
                        } )
                    } )
                    .Where( p => !string.IsNullOrWhiteSpace( p.Url ) )
                    .ToList();

                if ( templatePlacements.Count == 0 )
                {
                    lGroupPlacements.Visible = false;
                }
                rptGroupPlacements.DataSource = templatePlacements;
                rptGroupPlacements.DataBind();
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
            HideSecondaryBlocks( editable );
        }

        #endregion Methods
    }
}