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
using System.Collections.Generic;
using System.Linq;
using System.Web.UI;
using System.Web.UI.WebControls;
using Rock;
using Rock.Attribute;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Web.UI;
using Rock.Web.UI.Controls;
using Rock.Security;

namespace RockWeb.Blocks.Core
{
    [DisplayName( "Category Detail" )]
    [Category( "Core" )]
    [Description( "Displays the details of a given category." )]

    [EntityTypeField( "Entity Type",
        Description = "The type of entity to associate category with",
        Key = AttributeKey.EntityType )]

    [TextField( "Entity Type Qualifier Property",
        IsRequired = false,
        Key = AttributeKey.EntityTypeQualifierProperty )]

    [TextField( "Entity Type Qualifier Value",
        IsRequired = false,
        Key = AttributeKey.EntityTypeQualifierValue )]

    [CategoryField( "Root Category",
        Description = "Select the root category to use as a starting point for the parent category picker.",
        AllowMultiple = false,
        IsRequired = false,
        Category = "CustomSetting",
        Key = AttributeKey.RootCategory )]

    [CategoryField( "Exclude Categories",
        Description = "Select any category that you need to exclude from the parent category picker",
        AllowMultiple = true,
        IsRequired = false,
        Category = "CustomSetting",
        Key = AttributeKey.ExcludeCategories )]

    [Rock.Cms.DefaultBlockRole( Rock.Enums.Cms.BlockRole.Primary )]
    [Rock.SystemGuid.BlockTypeGuid( "7BC54887-21C2-4688-BD1D-C1C8B9C86F7C" )]
    public partial class CategoryDetail : RockBlockCustomSettings
    {
        public static class AttributeKey
        {
            public const string EntityType = "EntityType";
            public const string EntityTypeQualifierProperty = "EntityTypeQualifierProperty";
            public const string EntityTypeQualifierValue = "EntityTypeQualifierValue";
            public const string RootCategory = "RootCategory";
            public const string ExcludeCategories = "ExcludeCategories";
        }

        #region Control Methods

        private int entityTypeId = 0;
        private string entityTypeQualifierProperty = string.Empty;
        private string entityTypeQualifierValue = string.Empty;

        /// <summary>
        /// Gets the settings tool tip.
        /// </summary>
        /// <value>
        /// The settings tool tip.
        /// </value>
        public override string SettingsToolTip
        {
            get
            {
                return "Set Category Options";
            }
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Init" /> event.
        /// </summary>
        /// <param name="e">An <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnInit( EventArgs e )
        {
            base.OnInit( e );

            Guid entityTypeGuid = Guid.Empty;
            if ( Guid.TryParse( GetAttributeValue( AttributeKey.EntityType ), out entityTypeGuid ) )
            {
                entityTypeId = EntityTypeCache.Get( entityTypeGuid ).Id;
            }
            entityTypeQualifierProperty = GetAttributeValue( AttributeKey.EntityTypeQualifierProperty );
            entityTypeQualifierValue = GetAttributeValue( AttributeKey.EntityTypeQualifierValue );

            btnSecurity.EntityTypeId = EntityTypeCache.Get( typeof( Rock.Model.Category ) ).Id;

            // this event gets fired after block settings are updated. it's nice to repaint the screen if these settings would alter it
            this.BlockUpdated += Block_BlockUpdated;
            this.AddConfigurationUpdateTrigger( upDetail );

            mdCategoryDetailConfig.Visible = false;
        }

        /// <summary>
        /// Handles the BlockUpdated event of the Block control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Block_BlockUpdated( object sender, EventArgs e )
        {
            NavigateToPage( this.RockPage.Guid, new Dictionary<string, string>() );
        }

        /// <summary>
        /// Raises the <see cref="E:System.Web.UI.Control.Load" /> event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.EventArgs" /> object that contains the event data.</param>
        protected override void OnLoad( EventArgs e )
        {
            if ( !Page.IsPostBack )
            {
                var categoryId = GetCategoryIdFromPageParameter();
                var parentCategoryId = GetParentCategoryIdFromPageParameter();

                if ( categoryId.HasValue )
                {
                    ShowDetail( categoryId.Value, parentCategoryId );
                }
                else
                {
                    pnlDetails.Visible = false;
                }
            }

            base.OnLoad( e );
        }

        #endregion

        #region Edit Events

        /// <summary>
        /// Handles the Click event of the btnCancel control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnCancel_Click( object sender, EventArgs e )
        {
            if ( hfCategoryId.Value.Equals( "0" ) )
            {
                int? parentCategoryId = GetParentCategoryIdFromPageParameter();
                // Canceling on Add, and we know the parentCategoryId, so we are probably in treeview mode, so navigate to the current page
                var qryParams = new Dictionary<string, string>();
                qryParams["CategoryId"] = parentCategoryId.ToString();
                qryParams["ExpandedIds"] = PageParameter( "ExpandedIds" );
                NavigateToPage( RockPage.Guid, qryParams );
            }
            else
            {
                // Cancelling on Edit.  Return to Details
                CategoryService service = new CategoryService( new RockContext() );
                Category category = GetAuthorizedCategory( service, hfCategoryId.ValueAsInt(), Authorization.VIEW );
                if ( category == null )
                {
                    return;
                }

                ShowReadonlyDetails( category );
            }
        }

        /// <summary>
        /// Handles the Click event of the btnEdit control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnEdit_Click( object sender, EventArgs e )
        {
            CategoryService service = new CategoryService( new RockContext() );
            Category category = GetAuthorizedCategory( service, hfCategoryId.ValueAsInt(), Authorization.EDIT );
            if ( category == null )
            {
                return;
            }

            ShowEditDetails( category );
        }

        /// <summary>
        /// Handles the Click event of the btnDelete control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnDelete_Click( object sender, EventArgs e )
        {
            int? parentCategoryId = null;

            var rockContext = new RockContext();
            var categoryService = new CategoryService( rockContext );
            var category = GetAuthorizedCategory( categoryService, hfCategoryId.ValueAsInt(), Authorization.EDIT );

            if ( category != null )
            {
                string errorMessage;
                if ( !categoryService.CanDelete( category, out errorMessage ) )
                {
                    ShowReadonlyDetails( category );
                    mdDeleteWarning.Show( errorMessage, ModalAlertType.Information );
                }
                else
                {
                    parentCategoryId = category.ParentCategoryId;

                    categoryService.Delete( category );
                    rockContext.SaveChanges();

                    // reload page, selecting the deleted category's parent
                    var qryParams = new Dictionary<string, string>();
                    if ( parentCategoryId != null )
                    {
                        qryParams["CategoryId"] = parentCategoryId.ToString();
                    }

                    qryParams["ExpandedIds"] = PageParameter( "ExpandedIds" );

                    NavigateToPage( RockPage.Guid, qryParams );
                }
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
            this.HideSecondaryBlocks( editable );
        }

        /// <summary>
        /// Handles the Click event of the btnSave control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void btnSave_Click( object sender, EventArgs e )
        {
            Category category;

            var rockContext = new RockContext();
            CategoryService categoryService = new CategoryService( rockContext );

            int categoryId = hfCategoryId.ValueAsInt();

            if ( categoryId == 0 )
            {
                category = new Category();
                category.IsSystem = false;
                category.EntityTypeId = entityTypeId;
                category.EntityTypeQualifierColumn = entityTypeQualifierProperty;
                category.EntityTypeQualifierValue = entityTypeQualifierValue;
                category.Order = 0;
                categoryService.Add( category );
            }
            else
            {
                category = GetAuthorizedCategory( categoryService, categoryId, Authorization.EDIT );
                if ( category == null )
                {
                    cvCategory.IsValid = false;
                    cvCategory.ErrorMessage = EditModeMessage.ReadOnlyEditActionNotAllowed( Category.FriendlyTypeName );
                    return;
                }
            }

            // The parent category is posted by the client, so make sure it is
            // for the same entity type as the category being saved.
            var parentCategoryId = cpParentCategory.SelectedValueAsInt();
            if ( parentCategoryId.HasValue )
            {
                var parentCategory = CategoryCache.Get( parentCategoryId.Value );
                if ( parentCategory == null || parentCategory.EntityTypeId != category.EntityTypeId )
                {
                    cvCategory.IsValid = false;
                    cvCategory.ErrorMessage = "The selected parent category is not valid.";
                    return;
                }
            }

            category.Name = tbName.Text;
            category.Description = tbDescription.Text;
            category.ParentCategoryId = parentCategoryId;
            category.IconCssClass = tbIconCssClass.Text;
            category.HighlightColor = cpHightlightColor.Text;            

            List<int> orphanedBinaryFileIdList = new List<int>();

            if ( !Page.IsValid )
            {
                return;
            }

            // if the category IsValid is false, and the UI controls didn't report any errors, it is probably because the custom rules of category didn't pass.
            // So, make sure a message is displayed in the validation summary
            cvCategory.IsValid = category.IsValid;

            if ( !cvCategory.IsValid )
            {
                cvCategory.ErrorMessage = category.ValidationResults.Select( a => a.ErrorMessage ).ToList().AsDelimited( "<br />" );
                return;
            }

            BinaryFileService binaryFileService = new BinaryFileService( rockContext );
            foreach ( int binaryFileId in orphanedBinaryFileIdList )
            {
                var binaryFile = binaryFileService.Get( binaryFileId );
                if ( binaryFile != null )
                {
                    // marked the old images as IsTemporary so they will get cleaned up later
                    binaryFile.IsTemporary = true;
                }
            }

            rockContext.SaveChanges();

            var qryParams = new Dictionary<string, string>();
            qryParams["CategoryId"] = category.Id.ToString();
            qryParams["ExpandedIds"] = PageParameter( "ExpandedIds" );
            NavigateToPage( RockPage.Guid, qryParams );
        }

        #endregion

        #region Internal Methods

        /// <summary>
        /// Gets the category with the specified identifier if it belongs to the
        /// entity type configured for this block and the current person is
        /// authorized to perform the action. This mirrors the checks in
        /// <see cref="ShowDetail(int, int?)"/> and is used to re-validate the
        /// category identifier posted in the hidden field.
        /// </summary>
        /// <param name="categoryService">The category service.</param>
        /// <param name="categoryId">The category identifier.</param>
        /// <param name="action">The security action, either VIEW or EDIT. VIEW is always required.</param>
        /// <returns>The <see cref="Category"/> or <c>null</c> if not found, not authorized, or a system category requested for EDIT.</returns>
        private Category GetAuthorizedCategory( CategoryService categoryService, int categoryId, string action )
        {
            var category = categoryService.Get( categoryId );

            if ( category == null || category.EntityTypeId != entityTypeId || !category.IsAuthorized( Authorization.VIEW, CurrentPerson ) )
            {
                return null;
            }

            if ( action == Authorization.EDIT
                && !category.IsAuthorized( Authorization.EDIT, CurrentPerson )
                && !this.IsUserAuthorized( Authorization.EDIT ) )
            {
                return null;
            }

            /*
                12/02/2026 - MSE

                ShowDetail makes system categories read only (no Edit or Delete
                button), but the category id is posted in a hidden field, so an
                edit or delete postback can name a system category. Refuse it here
                so Edit, Save and Delete all enforce the same lock.

                Reason: Prevent changing or deleting system categories by posting their id.
            */
            if ( action == Authorization.EDIT && category.IsSystem )
            {
                return null;
            }

            return category;
        }

        /// <summary>
        /// Shows the detail.
        /// </summary>
        /// <param name="categoryId">The category identifier.</param>
        public void ShowDetail( int categoryId )
        {
            ShowDetail( categoryId, null );
        }

        /// <summary>
        /// Shows the detail.
        /// </summary>
        /// <param name="categoryId">The category identifier.</param>
        /// <param name="parentCategoryId">The parent category id.</param>
        public void ShowDetail( int categoryId, int? parentCategoryId )
        {
            pnlDetails.Visible = false;

            var categoryService = new CategoryService( new RockContext() );
            Category category = null;

            if ( !categoryId.Equals( 0 ) )
            {
                category = categoryService.Get( categoryId );
                pdAuditDetails.SetEntity( category, ResolveRockUrl( "~" ) );
            }

            if ( category == null )
            {
                category = new Category { Id = 0, IsSystem = false, ParentCategoryId = parentCategoryId };

                // fetch the ParentCategory (if there is one) so that security can check it
                category.ParentCategory = categoryService.Get( parentCategoryId ?? 0 );
                category.EntityTypeId = entityTypeId;
                category.EntityTypeQualifierColumn = entityTypeQualifierProperty;
                category.EntityTypeQualifierValue = entityTypeQualifierValue;
                // hide the panel drawer that show created and last modified dates
                pdAuditDetails.Visible = false;
            }

            if ( category.EntityTypeId != entityTypeId || !category.IsAuthorized( Authorization.VIEW, CurrentPerson ) )
            {
                pnlDetails.Visible = false;
                return;
            }

            pnlDetails.Visible = true;
            hfCategoryId.Value = category.Id.ToString();

            // render UI based on Authorized and IsSystem
            bool readOnly = false;

            nbEditModeMessage.Text = string.Empty;

            // if the person is Authorized to EDIT the category, or has EDIT for the block
            var canEdit = category.IsAuthorized( Authorization.EDIT, CurrentPerson ) || this.IsUserAuthorized( Authorization.EDIT );
            if ( !canEdit )
            {
                readOnly = true;
                nbEditModeMessage.Text = EditModeMessage.ReadOnlyEditActionNotAllowed( Category.FriendlyTypeName );
            }

            if ( category.IsSystem )
            {
                readOnly = true;
                nbEditModeMessage.Text = EditModeMessage.ReadOnlySystem( Category.FriendlyTypeName );
            }

            btnSecurity.Visible = category.IsAuthorized( Authorization.ADMINISTRATE, CurrentPerson );
            btnSecurity.Title = category.Name;
            btnSecurity.EntityId = category.Id;

            if ( readOnly )
            {
                btnEdit.Visible = false;
                btnDelete.Visible = false;
                ShowReadonlyDetails( category );
            }
            else
            {
                btnEdit.Visible = true;
                string errorMessage = string.Empty;
                btnDelete.Visible = true;
                btnDelete.Enabled = categoryService.CanDelete( category, out errorMessage );
                btnDelete.ToolTip = btnDelete.Enabled ? string.Empty : errorMessage;

                if ( category.Id > 0 )
                {
                    ShowReadonlyDetails( category );
                }
                else
                {
                    ShowEditDetails( category );
                }
            }

            if ( btnDelete.Visible && btnDelete.Enabled )
            {
                btnDelete.Attributes["onclick"] = string.Format( "javascript: return Rock.dialogs.confirmDelete(event, '{0}');", Category.FriendlyTypeName.ToLower() );
            }
        }

        /// <summary>
        /// Shows the edit details.
        /// </summary>
        /// <param name="category">The category.</param>
        private void ShowEditDetails( Category category )
        {
            if ( category.Id > 0 )
            {
                lTitle.Text = ActionTitle.Edit( Category.FriendlyTypeName ).FormatAsHtmlTitle();
                lIcon.Text = "<i class='ti ti-square'></i>";
            }
            else
            {
                lTitle.Text = ActionTitle.Add( Category.FriendlyTypeName ).FormatAsHtmlTitle();

                if ( !string.IsNullOrEmpty( category.IconCssClass ) )
                {
                    lIcon.Text = String.Format( "<i class='{0}'></i>", category.IconCssClass );
                }
                else
                {
                    lIcon.Text = "<i class='ti ti-square'></i>";
                }
            }

            SetEditMode( true );

            tbName.Text = category.Name;
            tbDescription.Text = category.Description;

            var excludeCategoriesGuids = this.GetAttributeValue( AttributeKey.ExcludeCategories ).SplitDelimitedValues().AsGuidList();
            List<int> excludedCategoriesIds = new List<int>();
            if ( excludeCategoriesGuids != null && excludeCategoriesGuids.Any() )
            {
                foreach ( var excludeCategoryGuid in excludeCategoriesGuids )
                {
                    var excludedCategory = CategoryCache.Get( excludeCategoryGuid );
                    if ( excludedCategory != null )
                    {
                        excludedCategoriesIds.Add( excludedCategory.Id );
                    }
                }
            }

            cpParentCategory.EntityTypeId = category.EntityTypeId;
            cpParentCategory.EntityTypeQualifierColumn = category.EntityTypeQualifierColumn;
            cpParentCategory.EntityTypeQualifierValue = category.EntityTypeQualifierValue;
            cpParentCategory.ExcludedCategoryIds = excludedCategoriesIds.AsDelimited( "," );
            var rootCategory = CategoryCache.Get( this.GetAttributeValue( AttributeKey.RootCategory ).AsGuid() );

            cpParentCategory.RootCategoryId = rootCategory != null ? rootCategory.Id : ( int? ) null;
            cpParentCategory.SetValue( category.ParentCategoryId );

            tbIconCssClass.Text = category.IconCssClass;
            cpHightlightColor.Text = category.HighlightColor;
        }

        /// <summary>
        /// Shows the readonly details.
        /// </summary>
        /// <param name="category">The category.</param>
        private void ShowReadonlyDetails( Category category )
        {
            SetEditMode( false );

            string categoryIconHtml = !string.IsNullOrWhiteSpace( category.IconCssClass ) ?
                categoryIconHtml = string.Format( "<i class='{0} ti-2x' ></i>", category.IconCssClass ) : "";

            hfCategoryId.SetValue( category.Id );
            lTitle.Text = category.Name.FormatAsHtmlTitle();
            if ( !string.IsNullOrEmpty( category.IconCssClass ) )
            {
                lIcon.Text = String.Format( "<i class='{0}'></i>", category.IconCssClass );
            }
            else
            {
                lIcon.Text = "<i class='ti ti-square'></i>";
            }

            lblMainDetails.Text = new DescriptionList()
                .Add( "Description", category.Description )
                .Html;

        }

        /// <summary>
        /// Shows the settings.
        /// </summary>
        protected override void ShowSettings()
        {
            var entityType = EntityTypeCache.Get( this.GetAttributeValue( AttributeKey.EntityType ).AsGuid() );
            var rootCategory = new CategoryService( new RockContext() ).Get( this.GetAttributeValue( AttributeKey.RootCategory ).AsGuid() );

            cpRootCategoryDetail.EntityTypeId = entityType != null ? entityType.Id : 0;

            // make sure the rootCategory matches the EntityTypeId (just in case they changed the EntityType after setting RootCategory
            if ( rootCategory != null && cpRootCategoryDetail.EntityTypeId == rootCategory.EntityTypeId )
            {
                cpRootCategoryDetail.SetValue( rootCategory );
            }
            else
            {
                cpRootCategoryDetail.SetValue( null );
            }

            cpRootCategoryDetail.Enabled = entityType != null;
            nbRootCategoryEntityTypeWarning.Visible = entityType == null;

            var excludedCategories = new CategoryService( new RockContext() ).GetByGuids( this.GetAttributeValue( AttributeKey.ExcludeCategories ).SplitDelimitedValues().AsGuidList() );
            cpExcludeCategoriesDetail.EntityTypeId = entityType != null ? entityType.Id : 0;

            // make sure the excluded categories matches the EntityTypeId (just in case they changed the EntityType after setting excluded categories
            if ( excludedCategories != null && excludedCategories.All( a => a.EntityTypeId == cpExcludeCategoriesDetail.EntityTypeId ) )
            {
                cpExcludeCategoriesDetail.SetValues( excludedCategories );
            }
            else
            {
                cpExcludeCategoriesDetail.SetValue( null );
            }

            mdCategoryDetailConfig.Visible = true;
            mdCategoryDetailConfig.Show();
        }

        /// <summary>
        /// Handles the SaveClick event of the mdCategoryDetailConfig control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void mdCategoryDetailConfig_SaveClick( object sender, EventArgs e )
        {
            var selectedCategory = CategoryCache.Get( cpRootCategoryDetail.SelectedValue.AsInteger() );
            this.SetAttributeValue( AttributeKey.RootCategory, selectedCategory != null ? selectedCategory.Guid.ToString() : string.Empty );

            var excludedCategoryIds = cpExcludeCategoriesDetail.SelectedValuesAsInt();
            var excludedCategoryGuids = new List<Guid>();
            foreach ( int excludedCategoryId in excludedCategoryIds )
            {
                var excludedCategory = CategoryCache.Get( excludedCategoryId );
                if ( excludedCategory != null )
                {
                    excludedCategoryGuids.Add( excludedCategory.Guid );
                }
            }

            this.SetAttributeValue( AttributeKey.ExcludeCategories, excludedCategoryGuids.AsDelimited( "," ) );

            this.SaveAttributeValues();

            mdCategoryDetailConfig.Visible = false;
            mdCategoryDetailConfig.Hide();
            Block_BlockUpdated( sender, e );
        }

        private int? GetCategoryIdFromPageParameter()
        {
            var categoryId = PageParameter( "CategoryId" ).AsIntegerOrNull();

            // See if it's an IdKey...
            if ( categoryId == null )
            {
                categoryId = Rock.Utility.IdHasher.Instance.GetId( PageParameter( "CategoryId" ) );
            }
            return categoryId;
        }

        private int? GetParentCategoryIdFromPageParameter()
        {
            var parentCategoryId = PageParameter( "ParentCategoryId" ).AsIntegerOrNull();

            // See if it's an IdKey...
            if ( parentCategoryId == null )
            {
                parentCategoryId = Rock.Utility.IdHasher.Instance.GetId( PageParameter( "ParentCategoryId" ) );
            }
            return parentCategoryId;
        }

        #endregion
    }
}