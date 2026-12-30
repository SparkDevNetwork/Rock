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
using System.Web.UI;

using Rock;
using Rock.Data;
using Rock.Model;

namespace RockWeb.Blocks.Reminders
{
    [DisplayName( "Reminder Edit" )]
    [Category( "Reminders" )]
    [Description( "Block for editing reminders." )]

    [Rock.SystemGuid.BlockTypeGuid( Rock.SystemGuid.BlockType.REMINDER_EDIT )]
    public partial class ReminderEdit : Rock.Web.UI.RockBlock
    {
        #region Page Parameter Keys

        private static class PageParameterKey
        {
            public const string EntityTypeId = "EntityTypeId";
            public const string EntityId = "EntityId";
            public const string ReminderId = "ReminderId";
        }

        #endregion Page Parameter Keys

        #region Base Control Methods

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Init" /> event.
        /// </summary>
        /// <param name="e">An <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );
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
                InitializeBlock();
            }

            base.OnLoad( e );
        }

        #endregion Base Control Methods

        #region Methods

        /// <summary>
        /// Initialize the block.
        /// </summary>
        private void InitializeBlock()
        {
            var reminderId = PageParameter( PageParameterKey.ReminderId ).AsInteger();
            var entityTypeId = PageParameter( PageParameterKey.EntityTypeId ).AsInteger();
            var entityId = PageParameter( PageParameterKey.EntityId ).AsInteger();
            if ( reminderId == 0 && ( entityTypeId == 0 || entityId == 0 ) )
            {
                NavigateToParentPage();
                return;
            }

            if ( reminderId != 0 )
            {
                LoadExistingReminder( reminderId );
                return;
            }

            // This is a new reminder.
            cbComplete.Visible = false;
            using ( var rockContext = new RockContext() )
            {
                IEntity entity = new EntityTypeService( rockContext ).GetEntity( entityTypeId, entityId );

                var reminderTypeService = new ReminderTypeService( rockContext );
                var reminderTypes = reminderTypeService.GetReminderTypesForEntity( entity, CurrentPerson );
                if ( !reminderTypes.Any() )
                {
                    ShowNotFound();
                    return;
                }

                lEntity.Text = entity.ToString();
                BindReminderTypes( reminderTypes );
            }

            ppPerson.SetValue( CurrentPerson );
        }

        /// <summary>
        /// Display the values of an existing reminder (edit mode).
        /// </summary>
        /// <param name="reminderId">The reminder identifier.</param>
        private void LoadExistingReminder( int reminderId )
        {
            using ( var rockContext = new RockContext() )
            {
                var reminderService = new ReminderService( rockContext );
                var reminder = reminderService.Get( reminderId );

                // Only the reminder's owner may view or edit it.
                if ( !IsReminderOwnedByCurrentPerson( reminder ) )
                {
                    ShowNotFound();
                    return;
                }

                IEntity entity = new EntityTypeService( rockContext ).GetEntity( reminder.ReminderType.EntityTypeId, reminder.EntityId );

                var reminderTypeService = new ReminderTypeService( rockContext );
                var reminderTypes = reminderTypeService.GetReminderTypesForEntity( entity, CurrentPerson );
                if ( !reminderTypes.Any() )
                {
                    ShowNotFound();
                    return;
                }

                hfReminderId.Value = reminderId.ToString();
                lEntity.Text = entity.ToString();
                BindReminderTypes( reminderTypes );

                ddlReminderType.SelectedValue = reminder.ReminderTypeId.ToString();
                dpReminderDate.SelectedDate = reminder.ReminderDate;
                cbComplete.Checked = reminder.IsComplete;
                tbNote.Text = reminder.Note;

                numbRepeatDays.IntegerValue = reminder.RenewPeriodDays;
                numbRepeatTimes.IntegerValue = reminder.RenewMaxCount;

                ppPerson.SetValue( reminder.PersonAlias.Person );
            }

        }

        /// <summary>
        /// Shows the not found message in place of the reminder.
        /// </summary>
        private void ShowNotFound()
        {
            nbNotFound.Visible = true;
            pnlView.Visible = false;
        }

        /// <summary>
        /// Bind the reminder types dropdown list.
        /// </summary>
        /// <param name="reminderTypes">The reminder types.</param>
        private void BindReminderTypes( List<ReminderType> reminderTypes )
        {
            ddlReminderType.DataSource = reminderTypes;
            ddlReminderType.DataTextField = "Name";
            ddlReminderType.DataValueField = "Id";
            ddlReminderType.DataBind();
        }

        /// <summary>
        /// Create a new reminder.
        /// </summary>
        private void CreateNewReminder()
        {
            var reminder = new Reminder
            {
                EntityId = PageParameter( PageParameterKey.EntityId ).AsInteger(),
                ReminderTypeId = ddlReminderType.SelectedValue.AsInteger(),
                ReminderDate = dpReminderDate.SelectedDate.Value,
                Note = tbNote.Text,
                IsComplete = false,
                RenewPeriodDays = numbRepeatDays.IntegerValue,
                RenewMaxCount = numbRepeatTimes.IntegerValue,
                RenewCurrentCount = 0
            };

            using ( var rockContext = new RockContext() )
            {
                // The reminder type must be one of the types that were offered.
                var entityTypeId = PageParameter( PageParameterKey.EntityTypeId ).AsInteger();
                var entity = new EntityTypeService( rockContext ).GetEntity( entityTypeId, reminder.EntityId );
                if ( !IsReminderTypeAllowed( reminder.ReminderTypeId, entity, rockContext ) )
                {
                    return;
                }

                var person = new PersonService( rockContext ).Get( ppPerson.SelectedValue.Value );
                reminder.PersonAliasId = person.PrimaryAliasId.Value;

                var reminderService = new ReminderService( rockContext );
                reminderService.Add( reminder );
                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Update and save an existing reminder.
        /// </summary>
        /// <param name="reminderId">The reminder identifier.</param>
        private void UpdateExistingReminder( int reminderId )
        {
            using ( var rockContext = new RockContext() )
            {
                var reminderService = new ReminderService( rockContext );
                var reminder = reminderService.Get( reminderId );

                if ( !IsReminderOwnedByCurrentPerson( reminder ) )
                {
                    return;
                }

                IEntity entity = new EntityTypeService( rockContext ).GetEntity( reminder.ReminderType.EntityTypeId, reminder.EntityId );

                // The reminder type must be one of the types that were offered.
                var reminderTypeId = ddlReminderType.SelectedValue.AsInteger();
                if ( !IsReminderTypeAllowed( reminderTypeId, entity, rockContext ) )
                {
                    return;
                }

                reminder.ReminderTypeId = reminderTypeId;
                reminder.ReminderDate = dpReminderDate.SelectedDate.Value;
                reminder.Note = tbNote.Text;
                reminder.RenewPeriodDays = numbRepeatDays.IntegerValue;
                reminder.RenewMaxCount = numbRepeatTimes.IntegerValue;

                if ( reminder.IsComplete && !cbComplete.Checked )
                {
                    reminder.ResetCompletedReminder();
                }
                else if ( !reminder.IsComplete && cbComplete.Checked )
                {
                    reminder.CompleteReminder();
                }

                var person = new PersonService( rockContext ).Get( ppPerson.SelectedValue.Value );
                reminder.PersonAliasId = person.PrimaryAliasId.Value;

                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Determines whether the reminder exists and belongs to the current person.
        /// </summary>
        /// <param name="reminder">The reminder.</param>
        /// <returns><c>true</c> if the reminder belongs to the current person; otherwise <c>false</c>.</returns>
        private bool IsReminderOwnedByCurrentPerson( Reminder reminder )
        {
            /*
                10/12/2026 - MSE

                Reminder identifiers are sequential, so the ReminderId page
                parameter (and the hidden reminder Id on save) could be changed
                to read or rewrite another person's reminder. Reminders are
                private to their owner everywhere else in Rock, so the block
                now only loads and saves reminders owned by the current person.
                Missing and not owned reminders get the same answer so Ids can
                not be probed.

                Reason: Prevent viewing and editing other people's reminders.
            */
            if ( reminder == null || !CurrentPersonId.HasValue )
            {
                return false;
            }

            return reminder.PersonAlias?.PersonId == CurrentPersonId.Value;
        }

        /// <summary>
        /// Determines whether the reminder type is one of the types offered
        /// in the reminder type list for the entity.
        /// </summary>
        /// <param name="reminderTypeId">The reminder type identifier.</param>
        /// <param name="entity">The entity the reminder is about.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns><c>true</c> if the reminder type is allowed; otherwise, <c>false</c>.</returns>
        private bool IsReminderTypeAllowed( int reminderTypeId, IEntity entity, RockContext rockContext )
        {
            return new ReminderTypeService( rockContext )
                .GetReminderTypesForEntity( entity, CurrentPerson )
                .Any( t => t.Id == reminderTypeId );
        }

        #endregion Methods

        #region Events

        /// <summary>
        /// Handles the BlockUpdated event of the control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Block_BlockUpdated( object sender, EventArgs e )
        {
            NavigateToCurrentPageReference();
        }

        /// <summary>
        /// Handles the Click event of the btnSave control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnSave_Click( object sender, EventArgs e )
        {
            var reminderId = hfReminderId.Value.AsInteger();

            // The reminder being edited must be the one specified by the page parameter.
            if ( reminderId != PageParameter( PageParameterKey.ReminderId ).AsInteger() )
            {
                return;
            }

            if ( reminderId == 0 )
            {
                CreateNewReminder();
            }
            else
            {
                UpdateExistingReminder( reminderId );
            }

            NavigateToParentPage();
        }

        /// <summary>
        /// Handles the Click event of the btnCancel control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void btnCancel_Click( object sender, EventArgs e )
        {
            NavigateToParentPage();
        }

        #endregion Events
    }
}