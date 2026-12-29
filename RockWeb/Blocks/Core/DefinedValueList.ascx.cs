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
using System.ComponentModel;
using System.Linq;
using Rock;
using Rock.Attribute;
using Rock.Configuration;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Web.Cache;
using Rock.Web.UI;
using Rock.Web.UI.Controls;

namespace RockWeb.Blocks.Core
{
    /// <summary>
    /// User controls for managing defined values
    /// </summary>
    [DisplayName( "Defined Value List" )]
    [Category( "Core" )]
    [Description( "Block for viewing values for a defined type." )]

    [DefinedTypeField( "Defined Type",
        Description = "If a Defined Type is set, only its Defined Values will be displayed (regardless of the querystring parameters).",
        IsRequired = false,
        Key = AttributeKey.DefinedType )]

    [Rock.Cms.DefaultBlockRole( Rock.Enums.Cms.BlockRole.Secondary )]
    [Rock.SystemGuid.BlockTypeGuid( "0E7C1A29-CD6C-4D2D-BC82-80985C9736FA" )]
    public partial class DefinedValueList : RockBlock, ISecondaryBlock, ICustomGridColumns
    {
        public static class AttributeKey
        {
            public const string DefinedType = "DefinedType";
        }

        #region Private Variables

        private DefinedType _definedType = null;

        #endregion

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
            this.AddConfigurationUpdateTrigger( upnlSettings );

            int definedTypeId = InitForDefinedType();

            _definedType = new DefinedTypeService( RockApp.Current.CreateRockContext() ).Get( definedTypeId );

            if ( _definedType != null && !_definedType.IsAuthorized( Authorization.VIEW, CurrentPerson ) )
            {
                _definedType = null;
            }

            if ( _definedType != null )
            {
                gDefinedValues.DataKeyNames = new string[] { "Id" };
                gDefinedValues.Actions.ShowAdd = true;
                gDefinedValues.Actions.AddClick += gDefinedValues_Add;
                gDefinedValues.GridRebind += gDefinedValues_GridRebind;
                gDefinedValues.GridReorder += gDefinedValues_GridReorder;

                bool canAddEditDelete = IsUserAuthorized( Authorization.EDIT );
                gDefinedValues.Actions.ShowAdd = canAddEditDelete;
                gDefinedValues.IsDeleteEnabled = canAddEditDelete;

                // Only allow editing and reordering values when the user can edit.
                if ( !canAddEditDelete )
                {
                    gDefinedValues.RowSelected -= gDefinedValues_Edit;

                    var reorderField = gDefinedValues.ColumnsOfType<ReorderField>().FirstOrDefault();
                    if ( reorderField != null )
                    {
                        reorderField.Visible = false;
                    }
                }

                AddAttributeColumns();

                if ( _definedType.EnableSecurityOnValues )
                {
                    var securityField = new SecurityField();
                    securityField.ButtonCssClass = "btn btn-security btn-xs";
                    securityField.ToolTip = "Secure Defined Value";
                    securityField.EntityTypeId = EntityTypeCache.GetId( Rock.SystemGuid.EntityType.DEFINED_VALUE ).Value;
                    gDefinedValues.Columns.Add( securityField );
                }

                var deleteField = new DeleteField();
                gDefinedValues.Columns.Add( deleteField );
                deleteField.Click += gDefinedValues_Delete;

                modalValue.SaveClick += btnSaveValue_Click;
                modalValue.OnCancelScript = string.Format( "$('#{0}').val('');", hfDefinedValueId.ClientID );

                lTitle.Text = _definedType.Name;
            }
            else
            {
                lTitle.Text = "Values";
            }
        }

        /// <summary>
        /// Initialize items for the grid based on the configured or given defined type.
        /// </summary>
        private int InitForDefinedType()
        {
            Guid definedTypeGuid;
            int definedTypeId = 0;

            // A configured defined type takes precedence over any definedTypeId param value that is passed in.
            if ( Guid.TryParse( GetAttributeValue( AttributeKey.DefinedType ), out definedTypeGuid ) )
            {
                definedTypeId = DefinedTypeCache.Get( definedTypeGuid ).Id;
            }
            else
            {
                definedTypeId = GetIdFromPageParameter( "DefinedTypeId" ).ToIntSafe();
            }

            return definedTypeId;
        }

        private int? GetIdFromPageParameter(string pageParameterKey )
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
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            if ( !Page.IsPostBack )
            {
                if ( _definedType != null )
                {
                    ShowDetail();
                }
                else
                {
                    pnlList.Visible = false;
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
            InitForDefinedType();

            if ( _definedType != null )
            {
                ShowDetail();
            }
            else
            {
                pnlList.Visible = false;
            }
        }

        /// <summary>
        /// Handles the Add event of the gDefinedValues control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void gDefinedValues_Add( object sender, EventArgs e )
        {
            if ( !IsUserAuthorized( Authorization.EDIT ) )
            {
                return;
            }

            gDefinedValues_ShowEdit( 0 );
        }

        /// <summary>
        /// Handles the Edit event of the gDefinedValues control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="RowEventArgs" /> instance containing the event data.</param>
        protected void gDefinedValues_Edit( object sender, RowEventArgs e )
        {
            if ( !IsUserAuthorized( Authorization.EDIT ) )
            {
                return;
            }

            gDefinedValues_ShowEdit( e.RowKeyId );
        }

        /// <summary>
        /// Handles the Delete event of the gDefinedValues control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="RowEventArgs" /> instance containing the event data.</param>
        protected void gDefinedValues_Delete( object sender, RowEventArgs e )
        {
            if ( !IsUserAuthorized( Authorization.EDIT ) )
            {
                mdGridWarningValues.Show( EditModeMessage.NotAuthorizedToEdit( DefinedValue.FriendlyTypeName ), ModalAlertType.Warning );
                return;
            }

            var rockContext = RockApp.Current.CreateRockContext();
            var definedValueService = new DefinedValueService( rockContext );

            DefinedValue value = definedValueService.Get( e.RowKeyId );

            if ( value != null && _definedType != null && value.DefinedTypeId == _definedType.Id )
            {
                string errorMessage;
                if ( !definedValueService.CanDelete( value, out errorMessage ) )
                {
                    mdGridWarningValues.Show( errorMessage, ModalAlertType.Information );
                    return;
                }

                definedValueService.Delete( value );
                rockContext.SaveChanges();
            }

            BindDefinedValuesGrid();
        }

        /// <summary>
        /// Handles the Click event of the btnSaveDefinedValue control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnSaveValue_Click( object sender, EventArgs e )
        {
            DefinedValue definedValue;
            var rockContext = RockApp.Current.CreateRockContext();
            DefinedValueService definedValueService = new DefinedValueService( rockContext );

            int definedValueId = hfDefinedValueId.ValueAsInt();

            // Use the server determined defined type rather than the posted
            // hidden field values so only values of this type can be saved.
            if ( _definedType == null )
            {
                return;
            }

            // Adding and editing values requires the same block EDIT permission that shows the add button.
            if ( !IsUserAuthorized( Authorization.EDIT ) )
            {
                hfDefinedValueId.Value = string.Empty;
                modalValue.Hide();
                return;
            }

            if ( definedValueId.Equals( 0 ) )
            {
                int definedTypeId = _definedType.Id;
                definedValue = new DefinedValue { Id = 0 };
                definedValue.DefinedTypeId = definedTypeId;
                definedValue.IsSystem = false;

                var orders = definedValueService.Queryable()
                    .Where( d => d.DefinedTypeId == definedTypeId )
                    .Select( d => d.Order )
                    .ToList();

                definedValue.Order = orders.Any() ? orders.Max() + 1 : 0;
            }
            else
            {
                definedValue = definedValueService.Get( definedValueId );

                if ( definedValue == null || definedValue.DefinedTypeId != _definedType.Id || !definedValue.IsAuthorized( Authorization.VIEW, CurrentPerson ) )
                {
                    hfDefinedValueId.Value = string.Empty;
                    modalValue.Hide();
                    return;
                }
            }

            definedValue.Value = tbValueName.Text;
            definedValue.Description = tbValueDescription.Text;
            definedValue.IsActive = cbValueActive.Checked;
            definedValue.CategoryId = cpCategory.SelectedValueAsInt();
            avcDefinedValueAttributes.GetEditValues( definedValue );

            if ( !Page.IsValid )
            {
                return;
            }

            if ( !definedValue.IsValid )
            {
                // Controls will render the error messages                    
                return;
            }

            rockContext.WrapTransaction( () =>
            {
                if ( definedValue.Id.Equals( 0 ) )
                {
                    definedValueService.Add( definedValue );
                }

                rockContext.SaveChanges();

                definedValue.SaveAttributeValues( rockContext );

            } );

            BindDefinedValuesGrid();

            hfDefinedValueId.Value = string.Empty;
            modalValue.Hide();
        }

        #endregion

        #region Internal Methods

        /// <summary>
        /// Shows the detail.
        /// </summary>
        public void ShowDetail()
        {
            pnlList.Visible = true;

            hfDefinedTypeId.SetValue( _definedType.Id );
            BindDefinedValuesGrid();
        }

        /// <summary>
        /// Handles the GridRebind event of the gDefinedValues control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void gDefinedValues_GridRebind( object sender, EventArgs e )
        {
            BindDefinedValuesGrid();
        }

        /// <summary>
        /// Handles the GridReorder event of the gDefinedValues control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="GridReorderEventArgs"/> instance containing the event data.</param>
        private void gDefinedValues_GridReorder( object sender, GridReorderEventArgs e )
        {
            if ( _definedType == null || !IsUserAuthorized( Authorization.EDIT ) )
            {
                return;
            }

            // Use the server determined defined type rather than the posted hidden field.
            int definedTypeId = _definedType.Id;

            var rockContext = RockApp.Current.CreateRockContext();
            var definedValueService = new DefinedValueService( rockContext );
            var definedValues = definedValueService.Queryable().Where( a => a.DefinedTypeId == definedTypeId ).OrderBy( a => a.Order ).ThenBy( a => a.Value );

            // The grid's row positions are positions in the list of values the person can view.
            var allDefinedValues = definedValues.ToList();
            var visibleDefinedValues = allDefinedValues.Where( v => v.IsAuthorized( Authorization.VIEW, CurrentPerson ) ).ToList();

            if ( e.OldIndex < 0 || e.OldIndex >= visibleDefinedValues.Count || e.NewIndex < 0 )
            {
                return;
            }

            // Find the visible value it is dropped before (none means the end).
            var movedValue = visibleDefinedValues[e.OldIndex];
            visibleDefinedValues.RemoveAt( e.OldIndex );
            var beforeValue = e.NewIndex < visibleDefinedValues.Count ? visibleDefinedValues[e.NewIndex] : null;

            // Reorder the full list, so the values hidden from this person keep
            // their place instead of tying with a visible value's new Order.
            var oldIndex = allDefinedValues.IndexOf( movedValue );
            var newIndex = allDefinedValues.Count;

            if ( beforeValue != null )
            {
                newIndex = allDefinedValues.IndexOf( beforeValue );

                if ( newIndex > oldIndex )
                {
                    newIndex--;
                }
            }

            var changedIds = definedValueService.Reorder( allDefinedValues, oldIndex, newIndex );
            rockContext.SaveChanges();
            BindDefinedValuesGrid();
        }

        /// <summary>
        /// Binds the defined values grid.
        /// </summary>
        protected void AddAttributeColumns()
        {
            // Remove attribute columns
            foreach ( var column in gDefinedValues.Columns.OfType<AttributeField>().ToList() )
            {
                gDefinedValues.Columns.Remove( column );
            }

            if ( _definedType != null )
            {
                // Add attribute columns
                int entityTypeId = new DefinedValue().TypeId;
                string qualifier = _definedType.Id.ToString();
                foreach ( var attribute in new AttributeService( RockApp.Current.CreateRockContext() ).Queryable()
                    .Where( a =>
                        a.EntityTypeId == entityTypeId &&
                        a.IsGridColumn &&
                        a.EntityTypeQualifierColumn == "DefinedTypeId" &&
                        a.EntityTypeQualifierValue.Equals( qualifier ) )
                    .OrderBy( a => a.Order )
                    .ThenBy( a => a.Name ) )
                {
                    string dataFieldExpression = attribute.Key;
                    bool columnExists = gDefinedValues.Columns.OfType<AttributeField>().FirstOrDefault( a => a.DataField.Equals( dataFieldExpression ) ) != null;
                    if ( !columnExists )
                    {
                        AttributeField boundField = new AttributeField();
                        boundField.DataField = dataFieldExpression;
                        boundField.AttributeId = attribute.Id;
                        boundField.HeaderText = attribute.Name;

                        var attributeCache = Rock.Web.Cache.AttributeCache.Get( attribute.Id );
                        if ( attributeCache != null )
                        {
                            boundField.HeaderStyle.HorizontalAlign = attributeCache.FieldType.Field.AlignValue;
                            boundField.ItemStyle.HorizontalAlign = attributeCache.FieldType.Field.AlignValue;
                        }

                        gDefinedValues.Columns.Add( boundField );
                    }
                }
            }
        }

        /// <summary>
        /// Binds the defined values grid.
        /// </summary>
        protected void BindDefinedValuesGrid()
        {
            if ( _definedType != null )
            {
                var categoryColumn = gDefinedValues.ColumnsOfType<RockBoundField>().FirstOrDefault( x => x.DataField == "Category" );

                if ( categoryColumn != null )
                {
                    categoryColumn.Visible = _definedType.CategorizedValuesEnabled.GetValueOrDefault( false );
                }

                var queryable = new DefinedValueService( RockApp.Current.CreateRockContext() ).Queryable().Where( a => a.DefinedTypeId == _definedType.Id ).OrderBy( a => a.Order );
                var result = queryable.ToList();
                result = result.Where( v => v.IsAuthorized( Authorization.VIEW, CurrentPerson ) ).ToList();

                gDefinedValues.DataSource = result;
                gDefinedValues.DataBind();
            }
        }

        /// <summary>
        /// Shows the edit value.
        /// </summary>
        /// <param name="valueId">The value id.</param>
        protected void gDefinedValues_ShowEdit( int valueId )
        {
            ShowDefinedValueEdit( valueId );
        }

        private void ShowDefinedValueEdit( int valueId )
        {
            var definedType = _definedType != null ? DefinedTypeCache.Get( _definedType.Id ) : null;
            DefinedValue definedValue;

            modalValue.SubTitle = String.Format( "Id: {0}", valueId );

            if ( !valueId.Equals( 0 ) )
            {
                definedValue = new DefinedValueService( RockApp.Current.CreateRockContext() ).Get( valueId );
                if ( definedType != null )
                {
                    lActionTitleDefinedValue.Text = ActionTitle.Edit( "defined value for " + definedType.Name );
                }
            }
            else
            {
                definedValue = new DefinedValue { Id = 0 };
                definedValue.DefinedTypeId = definedType != null ? definedType.Id : 0;
                if ( definedType != null )
                {
                    lActionTitleDefinedValue.Text = ActionTitle.Add( "defined value for " + definedType.Name );
                }
            }

            hfDefinedValueId.SetValue( definedValue.Id );
            tbValueName.Text = definedValue.Value;
            tbValueDescription.Text = definedValue.Description;
            cbValueActive.Checked = definedValue.IsActive;

            // If the Defined Type has categorized values, show the category picker and 
            // filter for only categories of that type.
            var hasCategorizedValues = definedType?.CategorizedValuesEnabled ?? false;

            cpCategory.Visible = hasCategorizedValues;
            if ( hasCategorizedValues )
            {
                cpCategory.EntityTypeQualifierColumn = "DefinedTypeId";
                cpCategory.EntityTypeQualifierValue = definedType.Id.ToString();
            }

            cpCategory.SetValue( definedValue.CategoryId );

            avcDefinedValueAttributes.ValidationGroup = modalValue.ValidationGroup;
            avcDefinedValueAttributes.AddEditControls( definedValue );

            modalValue.Show();
        }

        #endregion

        #region ISecondaryBlock

        /// <summary>
        /// Sets the visible.
        /// </summary>
        /// <param name="visible">if set to <c>true</c> [visible].</param>
        public void SetVisible( bool visible )
        {
            pnlContent.Visible = visible;
        }

        #endregion
    }
}