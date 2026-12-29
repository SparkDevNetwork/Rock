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
using System.Configuration;
using System.Linq;
using System.Web.Configuration;
using System.Web.UI;
using System.Web.UI.HtmlControls;
using System.Web.UI.WebControls;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Utility;

namespace Rock.Web.UI.Controls
{
    /// <summary>
    /// A control to select a file and set any attributes
    /// </summary>
    [ToolboxData( "<{0}:FileUploader runat=server></{0}:FileUploader>" )]
    public class FileUploader : CompositeControl, IPostBackEventHandler, IRockControl
    {
        #region IRockControl implementation

        /// <summary>
        /// Gets or sets the label text.
        /// </summary>
        /// <value>
        /// The label text.
        /// </value>
        [
        Bindable( true ),
        Category( "Appearance" ),
        DefaultValue( "" ),
        Description( "The text for the label." )
        ]
        public string Label
        {
            get { return ViewState["Label"] as string ?? string.Empty; }
            set { ViewState["Label"] = value; }
        }

        /// <summary>
        /// Gets or sets the form group class.
        /// </summary>
        /// <value>
        /// The form group class.
        /// </value>
        [
        Bindable( true ),
        Category( "Appearance" ),
        Description( "The CSS class to add to the form-group div." )
        ]
        public string FormGroupCssClass
        {
            get { return ViewState["FormGroupCssClass"] as string ?? string.Empty; }
            set { ViewState["FormGroupCssClass"] = value; }
        }

        /// <summary>
        /// Gets or sets the help text.
        /// </summary>
        /// <value>
        /// The help text.
        /// </value>
        [
        Bindable( true ),
        Category( "Appearance" ),
        DefaultValue( "" ),
        Description( "The help block." )
        ]
        public string Help
        {
            get
            {
                return HelpBlock != null ? HelpBlock.Text : string.Empty;
            }

            set
            {
                if ( HelpBlock != null )
                {
                    HelpBlock.Text = value;
                }
            }
        }

        /// <summary>
        /// Gets or sets the warning text.
        /// </summary>
        /// <value>
        /// The warning text.
        /// </value>
        [
        Bindable( true ),
        Category( "Appearance" ),
        DefaultValue( "" ),
        Description( "The warning block." )
        ]
        public string Warning
        {
            get
            {
                return WarningBlock != null ? WarningBlock.Text : string.Empty;
            }

            set
            {
                if ( WarningBlock != null )
                {
                    WarningBlock.Text = value;
                }
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether this <see cref="RockTextBox"/> is required.
        /// </summary>
        /// <value>
        ///   <c>true</c> if required; otherwise, <c>false</c>.
        /// </value>
        [
        Bindable( true ),
        Category( "Behavior" ),
        DefaultValue( "false" ),
        Description( "Is the value required?" )
        ]
        public bool Required
        {
            get { return ViewState["Required"] as bool? ?? false; }
            set { ViewState["Required"] = value; }
        }

        /// <summary>
        /// Gets or sets the required error message.  If blank, the LabelName name will be used
        /// </summary>
        /// <value>
        /// The required error message.
        /// </value>
        public string RequiredErrorMessage
        {
            get
            {
                return RequiredFieldValidator != null ? RequiredFieldValidator.ErrorMessage : string.Empty;
            }

            set
            {
                if ( RequiredFieldValidator != null )
                {
                    RequiredFieldValidator.ErrorMessage = value;
                }
            }
        }

        /// <summary>
        /// Gets or sets an optional validation group to use.
        /// </summary>
        /// <value>
        /// The validation group.
        /// </value>
        public string ValidationGroup
        {
            get
            {
                return RequiredFieldValidator.ValidationGroup;
            }
            set
            {
                RequiredFieldValidator.ValidationGroup = value;
            }
        }

        /// <summary>
        /// Gets a value indicating whether this instance is valid.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is valid; otherwise, <c>false</c>.
        /// </value>
        public virtual bool IsValid
        {
            get
            {
                return !Required || RequiredFieldValidator == null || RequiredFieldValidator.IsValid;
            }
        }

        /// <summary>
        /// Gets or sets the help block.
        /// </summary>
        /// <value>
        /// The help block.
        /// </value>
        public HelpBlock HelpBlock { get; set; }

        /// <summary>
        /// Gets or sets the warning block.
        /// </summary>
        /// <value>
        /// The warning block.
        /// </value>
        public WarningBlock WarningBlock { get; set; }

        /// <summary>
        /// Gets or sets the required field validator.
        /// </summary>
        /// <value>
        /// The required field validator.
        /// </value>
        public RequiredFieldValidator RequiredFieldValidator { get; set; }

        #endregion

        #region UI Controls

        private HiddenField _hfBinaryFileId;
        private HiddenField _hfBinaryFileTypeGuid;
        private HtmlAnchor _aFileName;
        private HtmlAnchor _aRemove;
        private FileUpload _fileUpload;

        #endregion

        #region Fields

        /// <summary>
        /// The posted binary file identifier that has already been checked during this request.
        /// </summary>
        private int? _checkedBinaryFileId;

        /// <summary>
        /// Whether the posted binary file identifier in <see cref="_checkedBinaryFileId"/> may be used.
        /// </summary>
        private bool _isCheckedBinaryFileAllowed;

        #endregion

        #region Constructor

        /// <summary>
        /// Initializes a new instance of the <see cref="FileUploader" /> class.
        /// </summary>
        public FileUploader()
            : base()
        {
            RequiredFieldValidator = new HiddenFieldValidator();
            HelpBlock = new HelpBlock();
            WarningBlock = new WarningBlock();
            _hfBinaryFileId = new HiddenField();
            _hfBinaryFileTypeGuid = new HiddenField();
        }

        #endregion

        #region Properties


        /// <summary>
        /// Gets or sets the text displayed when the mouse pointer hovers over the Web server control.
        /// </summary>
        public override string ToolTip
        {
            get
            {
                return ViewState["ToolTip"] as string;
            }

            set
            {
                ViewState["ToolTip"] = value;
            }
        }

        /// <summary>
        /// Gets or sets the binary file id.
        /// </summary>
        /// <value>
        /// The binary file id.
        /// </value>
        public int? BinaryFileId
        {
            get
            {
                EnsureChildControls();
                int? result = _hfBinaryFileId.ValueAsInt();
                if ( result > 0 )
                {
                    return IsPostedBinaryFileAllowed( result.Value ) ? result : null;
                }
                else
                {
                    // BinaryFileId of 0 means no file, so just return null instead
                    return null;
                }
            }

            set
            {
                EnsureChildControls();

                OriginalBinaryFileId = value;

                if ( value.HasValue )
                {
                    _hfBinaryFileId.Value = value.ToString();
                }
                else
                {
                    _hfBinaryFileId.Value = "0";
                }
            }
        }

        /// <summary>
        /// Gets or sets the binary file identifier last set by server code.
        /// </summary>
        /// <value>
        /// The binary file identifier the control was loaded with, or <c>null</c> if none.
        /// </value>
        private int? OriginalBinaryFileId
        {
            get
            {
                return ViewState["OriginalBinaryFileId"] as int?;
            }

            set
            {
                ViewState["OriginalBinaryFileId"] = value;
            }
        }

        /// <summary>
        /// Determines whether the binary file identifier posted by the browser may be used.
        /// </summary>
        /// <param name="postedBinaryFileId">The binary file identifier read from the hidden field.</param>
        /// <returns><c>true</c> if the file is the one the control was loaded with or an upload the person may attach; otherwise, <c>false</c>.</returns>
        private bool IsPostedBinaryFileAllowed( int postedBinaryFileId )
        {
            if ( postedBinaryFileId == OriginalBinaryFileId )
            {
                return true;
            }

            if ( _checkedBinaryFileId == postedBinaryFileId )
            {
                return _isCheckedBinaryFileAllowed;
            }

            var person = ( this.Page as RockPage )?.CurrentPerson;
            var binaryFileService = new BinaryFileService( new RockContext() );

            _checkedBinaryFileId = postedBinaryFileId;
            _isCheckedBinaryFileAllowed = binaryFileService.IsUploadedBinaryFileAllowedForPerson( postedBinaryFileId, OriginalBinaryFileId, person );

            // Signed-in uploads are saved as permanent files when UploadAsTemporary is false,
            // so a permanent file is also allowed when this person uploaded it.
            if ( !_isCheckedBinaryFileAllowed && !UploadAsTemporary && person != null )
            {
                _isCheckedBinaryFileAllowed = binaryFileService.Queryable()
                    .Any( f => f.Id == postedBinaryFileId && f.CreatedByPersonAlias.PersonId == person.Id );
            }

            return _isCheckedBinaryFileAllowed;
        }

        /// <summary>
        /// Gets or sets the binary file type GUID.
        /// </summary>
        /// <value>
        /// The binary file type GUID.
        /// </value>
        public Guid BinaryFileTypeGuid
        {
            get
            {
                EnsureChildControls();
                var result = _hfBinaryFileTypeGuid.Value.AsGuid();
                if ( result.IsEmpty() )
                {
                    result = SystemGuid.BinaryFiletype.DEFAULT.AsGuid();
                }

                return result;
            }

            set
            {
                EnsureChildControls();
                _hfBinaryFileTypeGuid.Value = value.ToString();
            }
        }

        /// <summary>
        /// Determines if the file should be stored with the 'Temporary' flag (defaults to true)
        /// </summary>
        /// <value>
        ///   <c>true</c> if [upload as temporary]; otherwise, <c>false</c>.
        /// </value>
        [
        Bindable( true ),
        Category( "Behavior" ),
        DefaultValue( "" ),
        Description( "Determines if the file should be stored with the 'Temporary' flag." )
        ]
        public bool UploadAsTemporary
        {
            get
            {
                return ViewState["UploadAsTemporary"] as bool? ?? true;
            }

            set
            {
                ViewState["UploadAsTemporary"] = value;
            }
        }

        /// <summary>
        /// Gets or sets the parent entity type identifier.
        /// </summary>
        /// <value>The parent entity type identifier.</value>
        public int? ParentEntityTypeId
        {
            get
            {
                return ViewState["ParentEntityTypeId"] as int?;
            }

            set
            {
                ViewState["ParentEntityTypeId"] = value;
            }
        }

        /// <summary>
        /// Gets or sets the parent entity identifier.
        /// </summary>
        /// <value>The parent entity identifier.</value>
        public int? ParentEntityId
        {
            get
            {
                return ViewState["ParentEntityId"] as int?;
            }

            set
            {
                ViewState["ParentEntityId"] = value;
            }
        }

        /// <summary>
        /// Gets the uploaded content file path.
        /// </summary>
        /// <value>
        /// The uploaded content file path.
        /// </value>
        public string UploadedContentFilePath
        {
            get
            {
                if ( IsBinaryFile || string.IsNullOrWhiteSpace( _hfBinaryFileId.Value ) )
                {
                    return null;
                }
                else
                {
                    // When IsBinaryFile=False, _hfBinaryFileId.Value will be the name of the uploaded file (see fileUploader.js)
                    if ( _hfBinaryFileId.Value == "0" || string.IsNullOrEmpty( _hfBinaryFileId.Value ) )
                    {
                        return string.Empty;
                    }
                    else
                    {
                        return this.RootFolder.EnsureTrailingForwardslash() + _hfBinaryFileId.Value;
                    }
                }
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether [is binary file].
        /// </summary>
        /// <value>
        ///   <c>true</c> if [is binary file]; otherwise, <c>false</c>.
        /// </value>
        [
        Bindable( true ),
        Category( "Behavior" ),
        DefaultValue( "true" ),
        Description( "Does this use the BinaryFile framework?" )
        ]
        public bool IsBinaryFile
        {
            get
            {
                return ViewState["IsBinaryFile"] as bool? ?? true;
            }

            set
            {
                ViewState["IsBinaryFile"] = value;
            }
        }

        /// <summary>
        /// Gets or sets the root folder.
        /// </summary>
        /// <value>
        /// The root folder.
        /// </value>
        [
        Bindable( true ),
        Category( "Behavior" ),
        DefaultValue( "true" ),
        Description( "The RootFolder where NonBinaryFile files will be uploaded to" )
        ]
        public string RootFolder
        {
            get
            {
                return ViewState["RootFolder"] as string;
            }

            set
            {
                ViewState["RootFolder"] = value;
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether non-binary files are
        /// uploaded to an asset storage provider instead of the root folder.
        /// </summary>
        /// <value>
        /// <c>true</c> if non-binary files are uploaded to an asset storage provider; otherwise, <c>false</c>.
        /// </value>
        [
        Bindable( true ),
        Category( "Behavior" ),
        DefaultValue( "false" ),
        Description( "Determines if NonBinaryFile files will be uploaded to an asset storage provider instead of the RootFolder" )
        ]
        public bool IsAssetStorageProviderUpload
        {
            get
            {
                return ViewState["IsAssetStorageProviderUpload"] as bool? ?? false;
            }

            set
            {
                ViewState["IsAssetStorageProviderUpload"] = value;
            }
        }


        /// <summary>
        /// Gets or sets the upload URL.
        /// </summary>
        /// <value>
        /// The upload URL.
        /// </value>
        [
        Bindable( true ),
        Category( "Behavior" ),
        DefaultValue( "true" ),
        Description( "The URL where files will be uploaded to" )
        ]
        public string UploadUrl
        {
            get
            {
                string result = ViewState["UploadUrl"] as string;
                if ( string.IsNullOrWhiteSpace( result ) )
                {
                    result = "FileUploader.ashx";
                }

                return result;
            }

            set
            {
                ViewState["UploadUrl"] = value;
            }
        }

        /// <summary>
        /// Gets or sets the upload button text.
        /// </summary>
        /// <value>
        /// The upload button text.
        /// </value>
        public string UploadButtonText
        {
            get
            {
                string text = ( string ) ViewState["UploadButtonText"];
                if ( text.IsNullOrWhiteSpace())
                {
                    text = this.DisplayMode == UploaderDisplayMode.Button ? "Upload File" : "Upload";
                }

                return text;
            }
            set
            {
                ViewState["UploadButtonText"] = value;
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether [show delete button].
        /// Defaults to true
        /// </summary>
        /// <value>
        ///   <c>true</c> if [show delete button]; otherwise, <c>false</c>.
        /// </value>
        public bool ShowDeleteButton
        {
            get
            {
                return ViewState["ShowDeleteButton"] as bool? ?? true;
            }

            set
            {
                ViewState["ShowDeleteButton"] = value;
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether [allow multiple uploads].
        /// </summary>
        /// <value>
        ///   <c>true</c> if [allow multiple uploads]; otherwise, <c>false</c>.
        /// </value>
        public bool AllowMultipleUploads
        {
            get
            {
                EnsureChildControls();
                return _fileUpload.AllowMultiple;
            }

            set
            {
                EnsureChildControls();
                _fileUpload.AllowMultiple = value;
            }
        }

        /// <summary>
        /// Gets or sets the submit function client script.
        /// </summary>
        /// <value>
        /// The submit function client script.
        /// </value>
        [
        Bindable( true ),
        Category( "Behavior" ),
        DefaultValue( "" ),
        Description( "The optional javascript to run in the file uploader's submitFunction" )
        ]
        public string SubmitFunctionClientScript
        {
            get
            {
                return ViewState["SubmitFunctionClientScript"] as string;
            }

            set
            {
                ViewState["SubmitFunctionClientScript"] = value;
            }
        }

        /// <summary>
        /// Gets or sets the done function client script.
        /// </summary>
        /// <value>
        /// The done function client script.
        /// </value>
        [
        Bindable( true ),
        Category( "Behavior" ),
        DefaultValue( "" ),
        Description( "The optional javascript to run in the file uploader's doneFunction" )
        ]
        public string DoneFunctionClientScript
        {
            get
            {
                return ViewState["DoneFunctionClientScript"] as string;
            }

            set
            {
                ViewState["DoneFunctionClientScript"] = value;
            }
        }

        /// <summary>
        ///
        /// </summary>
        public enum UploaderDisplayMode
        {
            /// <summary>
            /// As a dropzone
            /// </summary>
            DropZone,

            /// <summary>
            /// As a primary button
            /// </summary>
            Button,

            /// <summary>
            /// As a default button
            /// </summary>
            DefaultButton
        }

        /// <summary>
        /// Gets or sets the display mode.
        /// </summary>
        /// <value>
        /// The display mode.
        /// </value>
        public FileUploader.UploaderDisplayMode DisplayMode
        {
            get
            {
                var mode = ViewState["DisplayMode"];
                return mode != null ? (FileUploader.UploaderDisplayMode)mode : FileUploader.UploaderDisplayMode.DropZone;
            }

            set
            {
                ViewState["DisplayMode"] = value;
            }
        }

        #endregion

        /// <summary>
        /// Called by the ASP.NET page framework to notify server controls that use composition-based implementation to create any child controls they contain in preparation for posting back or rendering.
        /// </summary>
        protected override void CreateChildControls()
        {
            base.CreateChildControls();
            Controls.Clear();
            RockControlHelper.CreateChildControls( this, Controls );

            Controls.Add( _hfBinaryFileId );
            _hfBinaryFileId.ID = this.ID + "_hfBinaryFileId";
            _hfBinaryFileId.Value = "0";

            Controls.Add( _hfBinaryFileTypeGuid );
            _hfBinaryFileTypeGuid.ID = this.ID + "_hfBinaryFileTypeGuid";

            _aFileName = new HtmlAnchor();
            Controls.Add( _aFileName );
            _aFileName.ID = "fn";
            _aFileName.Target = "_blank";
            _aFileName.AddCssClass( "file-link" );

            _aRemove = new HtmlAnchor();
            Controls.Add( _aRemove );
            _aRemove.ID = "rmv";
            _aRemove.HRef = "#";
            _aRemove.InnerHtml = "<i class='ti ti-x'></i>";
            _aRemove.Attributes["class"] = "remove-file";
            _aRemove.Attributes["title"] = "Remove File";

            _fileUpload = new FileUpload();
            Controls.Add( _fileUpload );
            _fileUpload.ID = this.ID + "_fu";

            RequiredFieldValidator.InitialValue = "0";
            RequiredFieldValidator.ControlToValidate = _hfBinaryFileId.ID;
            RequiredFieldValidator.Display = ValidatorDisplay.Dynamic;
            RequiredFieldValidator.CssClass = "validation-error help-inline";
            RequiredFieldValidator.ErrorMessage = this.RequiredErrorMessage;
        }

        /// <summary>
        /// Outputs server control content to a provided <see cref="T:System.Web.UI.HtmlTextWriter" /> object and stores tracing information about the control if tracing is enabled.
        /// </summary>
        /// <param name="writer">The <see cref="T:System.Web.UI.HtmlTextWriter" /> object that receives the control content.</param>
        public override void RenderControl( HtmlTextWriter writer )
        {
            if ( this.Visible )
            {
                RockControlHelper.RenderControl( this, writer );
            }
        }

        /// <summary>
        /// This is where you implement the simple aspects of rendering your control.  The rest
        /// will be handled by calling RenderControlHelper's RenderControl() method.
        /// </summary>
        /// <param name="writer">The writer.</param>
        public void RenderBaseControl( HtmlTextWriter writer )
        {
            writer.AddAttribute( "class", "fileupload-group" );
            writer.AddAttribute( "id", this.ClientID );

            if ( ToolTip.IsNotNullOrWhiteSpace() )
            {
                writer.AddAttribute( "title", ToolTip );
            }

            writer.RenderBeginTag( HtmlTextWriterTag.Div );

            if ( BinaryFileId != null || !string.IsNullOrWhiteSpace( this.UploadedContentFilePath ) )
            {
                var securitySettings = new SecuritySettingsService().SecuritySettings;
                bool disablePredictableIds = securitySettings.DisablePredictableIds;

                if ( IsBinaryFile )
                {
                    if ( disablePredictableIds )
                    {
                        _aFileName.HRef = string.Format( "{0}GetFile.ashx?fileIdKey={1}", ResolveUrl( "~" ), IdHasher.Instance.GetHash( BinaryFileId.Value ) );
                    }
                    else
                    {
                        _aFileName.HRef = string.Format( "{0}GetFile.ashx?id={1}", ResolveUrl( "~" ), BinaryFileId );
                    }

                    _aFileName.InnerText = new BinaryFileService( RockApp.Current.CreateRockContext() ).Queryable().Where( f => f.Id == BinaryFileId ).Select( f => f.FileName ).FirstOrDefault();
                }
                else
                {
                    _aFileName.HRef = ResolveUrl( this.UploadedContentFilePath );
                    _aFileName.InnerText = this.UploadedContentFilePath;
                }

                _aFileName.AddCssClass( "file-exists" );
                _aRemove.Style[HtmlTextWriterStyle.Display] = "block";
            }
            else
            {
                _aFileName.HRef = string.Empty;
                _aFileName.InnerText = string.Empty;
                _aFileName.RemoveCssClass( "file-exists" );
                _aRemove.Style[HtmlTextWriterStyle.Display] = "none";
            }

            if ( this.Enabled )
            {
                if ( this.DisplayMode == UploaderDisplayMode.DropZone )
                {
                    writer.AddAttribute( "class", "fileupload-thumbnail" );
                    writer.RenderBeginTag( HtmlTextWriterTag.Div );
                    _hfBinaryFileId.RenderControl( writer );
                    _hfBinaryFileTypeGuid.RenderControl( writer );
                    _aFileName.RenderControl( writer );


                    writer.AddAttribute( "class", "fileupload-remove" );
                    if ( !ShowDeleteButton )
                    {
                        writer.AddStyleAttribute( HtmlTextWriterStyle.Visibility, "hidden" );
                    }

                    writer.RenderBeginTag( HtmlTextWriterTag.Div );
                    _aRemove.RenderControl( writer );
                    writer.RenderEndTag();

                    writer.RenderEndTag();
                }

                string uploadClass = this.DisplayMode == UploaderDisplayMode.DefaultButton ? "upload-progress-sm" : "upload-progress";
                string spinnerSize = this.DisplayMode == UploaderDisplayMode.DefaultButton ? "ti-lg" : "ti-3x";

                writer.Write( $@"
                    <div class='js-upload-progress {uploadClass}' style='display:none;'>
                        <i class='ti ti-refresh {spinnerSize} ti-spin'></i>
                        <div class='js-upload-progress-percent'></div>
                    </div>" );

                if (this.DisplayMode == UploaderDisplayMode.Button)
                {
                    writer.AddAttribute(HtmlTextWriterAttribute.Class, "fileupload-button");
                }
                else if ( this.DisplayMode == UploaderDisplayMode.DefaultButton )
                {
                    writer.AddAttribute( HtmlTextWriterAttribute.Class, "fileuploaddefault-button" );
                }
                else
                {
                    writer.AddAttribute(HtmlTextWriterAttribute.Class, "fileupload-dropzone");
                }

                writer.RenderBeginTag( HtmlTextWriterTag.Div );

                writer.RenderBeginTag( HtmlTextWriterTag.Span );
                writer.Write( this.UploadButtonText );
                writer.RenderEndTag();

                _fileUpload.Attributes["name"] = string.Format( "{0}[]", this.ID );
                _fileUpload.RenderControl( writer );
                writer.RenderEndTag();
            }

            RegisterStartupScript();

            writer.RenderEndTag();
        }

        /// <summary>
        /// Registers the startup script.
        /// </summary>
        private void RegisterStartupScript()
        {
            int? maxUploadBytes = null;
            var securitySettings = new SecuritySettingsService().SecuritySettings;
            bool disablePredictableIds = securitySettings.DisablePredictableIds;

            try
            {
                HttpRuntimeSection section = ConfigurationManager.GetSection( "system.web/httpRuntime" ) as HttpRuntimeSection;
                if ( section != null )
                {
                    // MaxRequestLength is in KB
                    maxUploadBytes = section.MaxRequestLength * 1024;
                }
            }
            catch
            {
                // intentionally ignore and don't tell the fileUploader the limit
            }

            var postBackScript = this.FileUploaded != null ? this.Page.ClientScript.GetPostBackEventReference( new PostBackOptions( this, "FileUploaded" ), true ) : "";
            postBackScript = postBackScript.Replace( '\'', '"' );

            var postBackRemovedScript = this.FileRemoved != null ? this.Page.ClientScript.GetPostBackEventReference( new PostBackOptions( this, "FileRemoved" ), true ) : "";
            postBackRemovedScript = postBackRemovedScript.Replace( '\'', '"' );

            // Content files need a grant that allows uploads to the root folder
            // or to asset storage providers.
            var securityGrantToken = string.Empty;

            if ( !this.IsBinaryFile )
            {
                var uploadRule = this.IsAssetStorageProviderUpload
                    ? Rock.Security.SecurityGrantRules.FileUploadSecurityGrantRule.ForAssetStorageProviders()
                    : new Rock.Security.SecurityGrantRules.FileUploadSecurityGrantRule( this.RootFolder );

                securityGrantToken = new Rock.Security.SecurityGrant().AddRule( uploadRule ).ToToken();
            }

            var script = $@"
                Rock.controls.fileUploader.initialize({{
                    controlId: '{_fileUpload.ClientID}',
                    fileId: '{this.BinaryFileId}',
                    fileTypeGuid: '{this.BinaryFileTypeGuid}',
                    hfFileId: '{_hfBinaryFileId.ClientID}',
                    aFileName: '{_aFileName.ClientID}',
                    aRemove: '{_aRemove.ClientID}',
                    postbackScript: '{postBackScript}',
                    fileType: 'file',
                    isBinaryFile: '{(this.IsBinaryFile ? "T" : "F")}',
                    rootFolder: '{Rock.Security.Encryption.EncryptRootFolder( this.RootFolder )}',
                    uploadUrl: '{this.UploadUrl}',
                    securityGrantToken: '{securityGrantToken}',
                    disablePredictableIds: {disablePredictableIds.ToString().ToLower()},
                    submitFunction: function (e, data) {{
                        {this.SubmitFunctionClientScript}
                    }},
                    doneFunction: function (e, data) {{
                        {this.DoneFunctionClientScript}
                    }},
                    postbackRemovedScript: '{postBackRemovedScript}',
                    maxUploadBytes: {(maxUploadBytes.HasValue ? maxUploadBytes.Value.ToString() : "null")},
                    isTemporary: '{(this.UploadAsTemporary ? "T" : "F")}',
                    parentEntityTypeId: '{( this.ParentEntityTypeId.HasValue ? this.ParentEntityTypeId.Value.ToString() : "null")}',
                    parentEntityId: '{( this.ParentEntityId.HasValue ? this.ParentEntityId.ToString() : "null" )}',
                }});";

            ScriptManager.RegisterStartupScript( _fileUpload, _fileUpload.GetType(), "FileUploaderScript_" + this.ClientID, script, true );
        }

        /// <summary>
        /// Gets or sets a value indicating whether the Web server control is enabled.
        /// </summary>
        /// <returns>true if control is enabled; otherwise, false. The default is true.</returns>
        public override bool Enabled
        {
            get
            {
                return base.Enabled;
            }

            set
            {
                base.Enabled = value;
                EnsureChildControls();
                _fileUpload.Visible = value;
                _aRemove.Visible = value;
            }
        }

        /// <summary>
        /// Occurs when a file is uploaded.
        /// </summary>
        public event EventHandler<FileUploaderEventArgs> FileUploaded;

        /// <summary>
        /// Occurs when a file is removed.
        /// </summary>
        public event EventHandler<FileUploaderEventArgs> FileRemoved;

        /// <summary>
        /// When implemented by a class, enables a server control to process an event raised when a form is posted to the server.
        /// </summary>
        /// <param name="eventArgument">A <see cref="T:System.String" /> that represents an optional event argument to be passed to the event handler.</param>
        public void RaisePostBackEvent( string eventArgument )
        {
            if ( eventArgument == "FileUploaded" && FileUploaded != null )
            {
                EnsureChildControls();

                // grab the _hfBinaryFileId value of the Request.Params
                _hfBinaryFileId.Value = System.Web.HttpContext.Current?.Request?.Params[_hfBinaryFileId.UniqueID];

                if ( IsBinaryFile )
                {
                    FileUploaded( this, new FileUploaderEventArgs( this.BinaryFileId ) );
                }
                else
                {
                    FileUploaded( this, new FileUploaderEventArgs( this.UploadedContentFilePath ) );
                }
            }

            if ( eventArgument == "FileRemoved" )
            {
                int? deletedBinaryFileId = this.BinaryFileId;
                this.BinaryFileId = 0;

                if ( FileRemoved != null )
                {
                    FileRemoved( this, new FileUploaderEventArgs( deletedBinaryFileId ) );
                }
            }
        }
    }

    /// <summary>
    ///
    /// </summary>
    public class FileUploaderEventArgs : EventArgs
    {
        /// <summary>
        /// Gets BinaryFileId of the File (If IsBinaryFile=True)
        /// </summary>
        /// <value>
        /// The field value.
        /// </value>
        public int? BinaryFileId { get; private set; }

        /// <summary>
        /// Gets the name of the file (If IsBinaryFile=False)
        /// </summary>
        /// <value>
        /// The name of the file.
        /// </value>
        public string FileName { get; private set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="FileUploaderEventArgs"/> class.
        /// </summary>
        /// <param name="binaryFileId">The binary file identifier.</param>
        public FileUploaderEventArgs( int? binaryFileId ) : base()
        {
            BinaryFileId = binaryFileId;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="FileUploaderEventArgs" /> class.
        /// </summary>
        /// <param name="fileName">Name of the file.</param>
        public FileUploaderEventArgs( string fileName ) : base()
        {
            FileName = fileName;
        }
    }
}