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
using System.IO;
using System.Linq;
using System.ServiceModel.Web;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.SessionState;

using Microsoft.Extensions.DependencyInjection;

using Rock;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Security.SecurityGrantRules;
using Rock.Web.Cache;
using Rock.Web.Cache.Entities;

namespace RockWeb
{
    /// <summary>
    /// Handles retrieving file data from storage
    /// </summary>
    public class FileUploader : IHttpHandler, IRequiresSessionState
    {
        #region Constants

        private const string DEFAULT_ROOT_PATH = "~/Content";

        /// <summary>
        /// Parameter Key Constants.
        /// </summary>
        protected class ParameterKey
        {
            public const string ApiKey = "apikey";
            public const string IsBinaryFile = "isBinaryFile";
            public const string IsAssetStorageProviderAsset = "IsAssetStorageProviderAsset";
            public const string StorageId = "StorageId";
            public const string Key = "Key";
            public const string FolderPath = "folderPath";
            public const string RootFolder = "rootFolder";
            public const string FileTypeGuid = "fileTypeGuid";
            public const string IsTemporary = "IsTemporary";
            public const string ParentEntityTypeId = "ParentEntityTypeId";
            public const string ParentEntityId = "ParentEntityId";
            public const string SecurityGrantToken = "SecurityGrantToken";
        }

        #endregion Constants

        /// <summary>
        /// Gets a value indicating whether another request can use the <see cref="T:System.Web.IHttpHandler" /> instance.
        /// </summary>
        /// <returns>true if the <see cref="T:System.Web.IHttpHandler" /> instance is reusable; otherwise, false.</returns>
        public bool IsReusable
        {
            get { return false; }
        }

        /// <summary>
        /// Enables processing of HTTP Web requests by a custom HttpHandler that implements the <see cref="T:System.Web.IHttpHandler" /> interface.
        /// </summary>
        /// <param name="context">An <see cref="T:System.Web.HttpContext" /> object that provides references to the intrinsic server objects (for example, Request, Response, Session, and Server) used to service HTTP requests.</param>
        /// <exception cref="WebFaultException">Must be logged in</exception>
        public virtual void ProcessRequest( HttpContext context )
        {
            var requestContext = RockApp.Current.GetRequiredService<IRockRequestContextAccessor>().RockRequestContext;

            // The current person comes from the PersonSession on RockRequestContext,
            // which is authoritative for every authenticated session, including
            // Impersonation and UserToken sessions that have no backing UserLogin and
            // therefore never populate Context.User. Gate on this rather than on the
            // principal so those sessions are not incorrectly treated as anonymous.
            var currentPerson = requestContext?.CurrentPerson;

            if ( currentPerson == null )
            {
                // No authenticated session; fall back to this handler's own API-key
                // authentication. PersonSessionService applies the same rules as the
                // REST API (unconfirmed, locked-out and revoked REST keys are refused),
                // attaches the ApiKey session and records activity. MCP keys are never
                // valid here. HttpContext.Items is still written for plugins that read it.
                string authToken = context.Request.Headers[Rock.Rest.HeaderTokens.AuthorizationToken];
                if ( string.IsNullOrWhiteSpace( authToken ) )
                {
                    authToken = context.Request.Params[ParameterKey.ApiKey];
                }

                if ( !string.IsNullOrWhiteSpace( authToken ) && requestContext != null )
                {
                    // The RockContext is intentionally not disposed: the resolved Person
                    // must remain usable (including navigation) for the rest of the
                    // request, matching the auth pipeline's own pattern.
                    var personSessionService = new PersonSessionService( RockApp.Current.CreateRockContext() );
                    var userLogin = personSessionService.GetApiKeyUserLogin( authToken );

                    if ( userLogin?.Person != null && userLogin.ApiKeyPurpose != Rock.Enums.Security.ApiKeyPurpose.Mcp )
                    {
                        personSessionService.SignInWithApiKey( requestContext, userLogin );
                        context.Items["CurrentPerson"] = userLogin.Person;
                        context.Items["CurrentUser"] = userLogin;
                        currentPerson = userLogin.Person;
                    }
                }
            }

            try
            {
                HttpFileCollection hfc = context.Request.Files;
                HttpPostedFile uploadedFile = hfc.AllKeys.Select( fk => hfc[fk] ).FirstOrDefault();

                // No file or no data?  No good.
                if ( uploadedFile == null || uploadedFile.ContentLength == 0 )
                {
                    throw new Rock.Web.FileUploadException( "No file specified.", System.Net.HttpStatusCode.BadRequest );
                }

                /*
                    7/27/2022 - SMC
                    Validate the file here before proceeding with any upload processing.

                    Reason: https://app.asana.com/0/1121505495628584/1202592611130311/f
                */

                // validate file type (child FileUploader classes, like ImageUploader, can do additional validation);
                this.ValidateFileType( context, uploadedFile );

                // Check to see if this is a BinaryFileType/BinaryFile or just a plain content file
                bool isBinaryFile = context.Request.QueryString[ParameterKey.IsBinaryFile].AsBoolean();

                if ( isBinaryFile )
                {
                    ProcessBinaryFile( context, uploadedFile, currentPerson );
                }
                else
                {
                    if ( currentPerson == null )
                    {
                        throw new Rock.Web.FileUploadException( "Must be logged in.", System.Net.HttpStatusCode.Forbidden );
                    }
                    else
                    {
                        var isAssetStorageProviderAsset = context.Request.Form[ParameterKey.IsAssetStorageProviderAsset].AsBoolean();

                        if ( !IsContentUploadAuthorized( context, isAssetStorageProviderAsset ) )
                        {
                            throw new Rock.Web.FileUploadException( "Not authorized to upload this file.", System.Net.HttpStatusCode.Forbidden );
                        }

                        if ( isAssetStorageProviderAsset )
                        {
                            ProcessAssetStorageProviderAsset( context, uploadedFile );
                        }
                        else
                        {
                            ProcessContentFile( context, uploadedFile );
                        }
                    }
                }
            }
            catch ( Rock.Web.FileUploadException fex )
            {
                ExceptionLogService.LogException( fex, context );
                context.Response.TrySkipIisCustomErrors = true;
                context.Response.StatusCode = ( int ) fex.StatusCode;
                context.Response.Write( fex.Detail );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex, context );
                context.Response.StatusCode = ( int ) System.Net.HttpStatusCode.InternalServerError;
                // The details are in the Exception Log; do not send them to the browser.
                context.Response.Write( "error: An unexpected error occurred while uploading the file." );
            }
        }

        /// <summary>
        /// Determines whether the request is allowed to upload a content file
        /// or an asset storage provider file.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="isAssetStorageProviderAsset"><c>true</c> if the file is being uploaded to an asset storage provider.</param>
        /// <returns><c>true</c> if the upload is allowed; otherwise, <c>false</c>.</returns>
        private bool IsContentUploadAuthorized( HttpContext context, bool isAssetStorageProviderAsset )
        {
            /*
                10/6/2026 - MSE

                Content uploads require a security grant from the control that
                rendered the uploader. The grant is checked against the root
                folder the upload is going to. Asset storage provider uploads
                don't use a root folder, so they require a grant that was
                issued for asset storage provider uploads.

                Reason: Uploads should only be allowed by the control that is
                configured to accept them.
            */
            var grant = SecurityGrant.FromToken( GetSecurityGrantToken( context ) );

            if ( grant == null )
            {
                return false;
            }

            if ( isAssetStorageProviderAsset )
            {
                return grant.IsAccessGranted( FileUploadSecurityGrantRule.FileUploadAccess.AssetStorageProvider, Authorization.EDIT );
            }

            var rootFolder = string.Empty;
            var encryptedRootFolder = context.Request.QueryString[ParameterKey.RootFolder];

            if ( encryptedRootFolder.IsNotNullOrWhiteSpace() )
            {
                rootFolder = Encryption.DecryptRootFolder( encryptedRootFolder );
            }

            var access = new FileUploadSecurityGrantRule.FileUploadAccess( rootFolder );

            return grant.IsAccessGranted( access, Authorization.EDIT );
        }

        /// <summary>
        /// Gets the security grant token sent with the upload request.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <returns>The security grant token or <c>null</c> if one was not provided.</returns>
        private static string GetSecurityGrantToken( HttpContext context )
        {
            /*
                10/6/2026 - MSE

                The token should be sent as a form field so it doesn't end up
                in server or proxy logs. The query string is still checked so
                that existing callers keep working.
            */
            var token = context.Request.Form[ParameterKey.SecurityGrantToken];

            if ( token.IsNullOrWhiteSpace() )
            {
                token = context.Request.QueryString[ParameterKey.SecurityGrantToken];
            }

            return token;
        }

        /// <summary>
        /// Processes the asset storage provider asset.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="uploadedFile">The uploaded file.</param>
        /// <exception cref="Rock.Web.FileUploadException">
        /// Insufficient info to upload a file of this type.
        /// or
        /// Unable to upload file
        /// </exception>
        private void ProcessAssetStorageProviderAsset( HttpContext context, HttpPostedFile uploadedFile )
        {
            int? assetStorageId = context.Request.Form[ParameterKey.StorageId].AsIntegerOrNull();
            /*
                10/19/2026 - MSE

                The asset storage provider upload grant does not name a provider
                or a key, so the provider and key posted by the browser have to
                be checked here. The file name is scrubbed the same way as
                content uploads, the provider must be active and have a
                component, keys with a backslash or a segment made only of dots
                and spaces are refused, and cloud provider keys must stay inside
                the provider's root folder. The file system component already
                keeps keys inside its root folder when it uploads. Its root
                folder may be typed with backslashes, which it maps the same as
                forward slashes, so backslashes in its keys are turned into
                forward slashes instead of being refused.

                Reason: A grant holder could write to an inactive provider or to
                any object in a cloud bucket outside the provider's root folder.
            */
            string assetKey = ( context.Request.Form[ParameterKey.Key] ?? string.Empty ) + ScrubFileName( uploadedFile.FileName );

            if ( assetStorageId == null || assetKey.IsNullOrWhiteSpace() )
            {
                throw new Rock.Web.FileUploadException( "Insufficient info to upload a file of this type.", System.Net.HttpStatusCode.Forbidden );
            }

            var assetStorageProviderCache = AssetStorageProviderCache.Get( assetStorageId.Value );
            var component = assetStorageProviderCache?.AssetStorageComponent;

            if ( assetStorageProviderCache == null
                || !assetStorageProviderCache.IsActive
                || !assetStorageProviderCache.EntityTypeId.HasValue
                || component == null )
            {
                throw new Rock.Web.FileUploadException( "Invalid storage provider.", System.Net.HttpStatusCode.BadRequest );
            }

            if ( component is Rock.Storage.AssetStorage.FileSystemComponent )
            {
                assetKey = assetKey.Replace( '\\', '/' );
            }

            if ( !IsValidAssetKey( assetKey ) )
            {
                throw new Rock.Web.FileUploadException( "Invalid key.", System.Net.HttpStatusCode.BadRequest );
            }

            var assetStorageProvider = assetStorageProviderCache.ToEntity();

            if ( !( component is Rock.Storage.AssetStorage.FileSystemComponent )
                && !IsKeyWithinRoot( assetKey, component.GetRootFolder( assetStorageProvider ) ) )
            {
                throw new Rock.Web.FileUploadException( "Invalid key.", System.Net.HttpStatusCode.BadRequest );
            }

            var asset = new Rock.Storage.AssetStorage.Asset();
            asset.Key = assetKey;
            asset.Type = Rock.Storage.AssetStorage.AssetType.File;
            asset.AssetStream = uploadedFile.InputStream;

            if ( component.UploadObject( assetStorageProvider, asset ) )
            {
                context.Response.Write( new { Id = string.Empty, FileName = assetKey }.ToJson() );
            }
            else
            {
                throw new Rock.Web.FileUploadException( "Unable to upload file.", System.Net.HttpStatusCode.BadRequest );
            }
        }

        /// <summary>
        /// Processes the content file.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="uploadedFile">The uploaded file.</param>
        private void ProcessContentFile( HttpContext context, HttpPostedFile uploadedFile )
        {
            // NEVER TRUST THE CLIENT!!!!
            string untrustedFileName = uploadedFile.FileName;
            string untrustedFolderPath = context.Request.Form[ParameterKey.FolderPath] ?? string.Empty;
            string encryptedRootFolder = context.Request.QueryString[ParameterKey.RootFolder];

            string scrubbedFileName = ScrubFileName( untrustedFileName );
            string scrubbedFolderPath = ScrubFilePath( untrustedFolderPath );

            string trustedRootFolder = string.Empty;

            // If a rootFolder was specified in the URL, try decrypting it (It is encrypted to help prevent direct access to file system).
            if ( !string.IsNullOrWhiteSpace( encryptedRootFolder ) )
            {
                trustedRootFolder = Encryption.DecryptRootFolder( encryptedRootFolder );
            }

            // If we don't have a rootFolder, default to the ~/Content folder.
            if ( string.IsNullOrWhiteSpace( trustedRootFolder ) )
            {
                trustedRootFolder = DEFAULT_ROOT_PATH;
            }

            // Get the absolute path for our trusted root.
            string trustedPhysicalRootFolder = Path.GetFullPath( RockApp.Current.MapPath( trustedRootFolder ) );

            // Treat rooted folder paths as relative.
            string untrustedRelativeFolderPath = "";
            if ( !string.IsNullOrWhiteSpace( scrubbedFolderPath ) )
            {
                untrustedRelativeFolderPath = scrubbedFolderPath.TrimStart( Path.GetPathRoot( scrubbedFolderPath ).ToCharArray() );
            }

            // Combine the root and folder paths to get the real physical location.
            string untrustedPhysicalFolderPath = Path.GetFullPath( Path.Combine( trustedPhysicalRootFolder, untrustedRelativeFolderPath ) );

            // Make sure the physical location is valid. This compares whole
            // folder names so a sibling folder that starts with the same
            // name as the root is not allowed.
            if ( !Rock.Utility.FileUtilities.IsPathWithinFolder( untrustedPhysicalFolderPath, trustedPhysicalRootFolder ) )
            {
                // If the untrusted folder is outside our trusted root folder, something's fishy.
                throw new Rock.Web.FileUploadException( "Invalid folder path.", System.Net.HttpStatusCode.BadRequest );
            }

            // Yay! We now have a trusted physical path and a safe filename, let's put those together and upload our file.
            string trustedPhysicalFolderPath = untrustedPhysicalFolderPath;
            string physicalFilePath = Path.Combine( trustedPhysicalFolderPath, scrubbedFileName );

            // If the file already exists, bail.
            if ( File.Exists( physicalFilePath ) )
            {
                throw new Rock.Web.FileUploadException( "File already exists.", System.Net.HttpStatusCode.BadRequest );
            }

            // Make sure the physical path exists.
            if ( !Directory.Exists( trustedPhysicalFolderPath ) )
            {
                Directory.CreateDirectory( trustedPhysicalFolderPath );
            }

            // Write the file contents to a new file.
            using ( var fileContent = GetFileContentStream( context, uploadedFile ) )
            using ( var writeStream = File.OpenWrite( physicalFilePath ) )
            {
                if ( fileContent.CanSeek )
                {
                    fileContent.Seek( 0, SeekOrigin.Begin );
                }

                fileContent.CopyTo( writeStream );
            }

            // Generate the response data and write it to the HTTP response.
            var response = new
            {
                Id = string.Empty,
                Guid = new Guid(),
                FileName = Path.Combine( untrustedRelativeFolderPath, scrubbedFileName )
            };

            context.Response.Write( response.ToJson() );
        }

        /// <summary>
        /// Dictionary of deprecated or incorrect mime types and what they should be mapped to instead
        /// </summary>
        private readonly Dictionary<string, string> _mimeTypeRemap = new Dictionary<string, string>
        {
            { "text/directory", "text/vcard" },
            { "text/directory; profile=vCard", "text/vcard" },
            { "text/x-vcard", "text/vcard" }
        };

        /// <summary>
        /// The generic mime type that indicates the client did not know the type of the file.
        /// </summary>
        private const string UnknownMimeType = "application/octet-stream";

        /// <summary>
        /// The longest mime type that can be stored on a <see cref="BinaryFile"/>.
        /// </summary>
        private const int MaxMimeTypeLength = 255;

        /// <summary>
        /// The mime types that clients and remote servers send when they do not know the type
        /// of the file.
        /// </summary>
        private static readonly HashSet<string> _unknownMimeTypes = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
        {
            UnknownMimeType,
            "binary/octet-stream",
            "application/x-octet-stream"
        };

        /// <summary>
        /// Matches a well-formed mime type, a type and subtype with optional parameters.
        /// </summary>
        private static readonly Regex _validMimeTypeRegex = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*/[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*(\s*;\s*[A-Za-z0-9!#$&^_.+-]+=([A-Za-z0-9!#$&^_.+-]+|""[^""\\\r\n]*""))*\z",
            RegexOptions.Compiled );

        /// <summary>
        /// The image mime types that can be inferred from the file's contents when the client
        /// did not supply a usable mime type.
        /// </summary>
        private static readonly HashSet<string> _inferableMimeTypes = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
        {
            "image/png",
            "image/jpeg",
            "image/gif",
            "image/bmp",
            "image/tiff",
            "image/webp"
        };

        /// <summary>
        /// The image file extensions whose types cannot be detected from the file's contents,
        /// so they are inferred from the file name instead.
        /// </summary>
        private static readonly Dictionary<string, string> _imageExtensionMimeTypes = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
        {
            { ".heic", "image/heic" },
            { ".heif", "image/heif" }
        };

        /// <summary>
        /// The inferable image mime types that System.Drawing can decode to check dimensions.
        /// </summary>
        private static readonly HashSet<string> _decodableMimeTypes = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
        {
            "image/png",
            "image/jpeg",
            "image/gif",
            "image/bmp",
            "image/tiff"
        };

        /// <summary>
        /// Gets the mime type to use for the uploaded file. If the client did not supply a
        /// specific mime type then an attempt is made to infer an image type from the file's
        /// contents, and then from the file name for image types that cannot be detected.
        /// </summary>
        /// <param name="uploadedFile">The uploaded file.</param>
        /// <param name="isInferred">Set to <c>true</c> if the returned mime type was inferred rather than supplied by the client.</param>
        /// <returns>The mime type to use for the uploaded file.</returns>
        private static string GetUploadedFileMimeType( HttpPostedFile uploadedFile, out bool isInferred )
        {
            /*
                10/5/2026 - DSH

                RFC 7578 (section 4.4) says a file part should be labeled with an appropriate
                media type if known, or "application/octet-stream". So octet-stream means the
                client did not know the type, not that the file is a specific type. RFC 2046
                (section 4.5.1) defines it as arbitrary binary data. A missing type is treated
                the same way.

                The Check Scanner (via RestSharp) uploads its PNG images this way, which stores
                them with a mime type that GetImage.ashx refuses to serve. In that case we infer
                the type from the file name, but only for raster image types. Active types such
                as text/html or image/svg+xml are never inferred.

                Do not remove this once the Check Scanner is updated to send a content type.
                Older scanner installs will keep uploading this way, and any other client may
                legitimately send octet-stream for a file whose type it does not know. This is
                general handling of an unknown type, not a workaround for the scanner alone.

                Reason: Issue #7083
            */

            /*
                10/13/2026 - CH

                The type is detected from the file's contents before the file name is
                considered, the same way api/BinaryFiles/Upload does. A real image with
                no extension is then stored with its image type, and a non-image named
                with an image extension is not stored as an image.

                HEIC and HEIF cannot be detected from their contents by the image library
                we use, so those two types are still inferred from the file name.

                Reason: Issue #7089 follow-up (DEV-16466)
            */
            isInferred = false;

            var mimeType = uploadedFile.ContentType?.Trim();

            // A malformed or oversized type is handled like a missing one rather than failing the upload.
            if ( mimeType.IsNotNullOrWhiteSpace()
                && mimeType.Length <= MaxMimeTypeLength
                && !_unknownMimeTypes.Contains( mimeType )
                && _validMimeTypeRegex.IsMatch( mimeType ) )
            {
                return mimeType;
            }

            var detectedMimeType = Rock.Utility.FileUtilities.GetImageMimeType( uploadedFile.InputStream );

            if ( detectedMimeType != null && _inferableMimeTypes.Contains( detectedMimeType ) )
            {
                isInferred = true;

                return detectedMimeType;
            }

            if ( _imageExtensionMimeTypes.TryGetValue( Path.GetExtension( uploadedFile.FileName ?? string.Empty ), out var inferredMimeType ) )
            {
                isInferred = true;

                return inferredMimeType;
            }

            return UnknownMimeType;
        }

        /// <summary>
        /// Processes the binary file.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="uploadedFile">The uploaded file.</param>
        private void ProcessBinaryFile( HttpContext context, HttpPostedFile uploadedFile, Person currentPerson )
        {
            // get BinaryFileType info
            Guid fileTypeGuid = context.Request.QueryString[ParameterKey.FileTypeGuid].AsGuid();

            RockContext rockContext = RockApp.Current.CreateRockContext();
            BinaryFileType binaryFileType = new BinaryFileTypeService( rockContext ).Get( fileTypeGuid );

            var grant = SecurityGrant.FromToken( GetSecurityGrantToken( context ) );

            if ( binaryFileType == null )
            {
                throw new Rock.Web.FileUploadException( "Binary file type must be specified.", System.Net.HttpStatusCode.Forbidden );
            }

            /*
                10/6/2026 - MSE

                A security grant is an additional way to be allowed to upload.
                When no grant is provided, the person must be allowed by the
                file type itself.

                Reason: Keep the upload check the same as before grants were supported.
            */
            if ( !binaryFileType.AllowAnonymous && !binaryFileType.IsAuthorized( Authorization.EDIT, currentPerson ) && grant?.IsAccessGranted( binaryFileType, Authorization.EDIT ) != true )
            {
                throw new Rock.Web.FileUploadException( "Not authorized to upload this type of file.", System.Net.HttpStatusCode.Forbidden );
            }

            var mimeType = GetUploadedFileMimeType( uploadedFile, out var isMimeTypeInferred );

            if ( binaryFileType.PreferredRequired )
            {
                // Check Max Size
                if ( binaryFileType.MaxFileSizeBytes.HasValue && uploadedFile.ContentLength > binaryFileType.MaxFileSizeBytes.Value )
                {
                    throw new Rock.Web.FileUploadException(
                        $"The maximum file size for file type \"{binaryFileType.Name}\" is {Rock.Utility.FileUtilities.FileSizeSuffixFormatter( binaryFileType.MaxFileSizeBytes.Value )}",
                        System.Net.HttpStatusCode.Forbidden );
                }

                // Check Max Width/Height for images
                if ( mimeType.StartsWith( "image/" ) )
                {
                    System.Drawing.Image image = null;

                    try
                    {
                        image = System.Drawing.Image.FromStream( uploadedFile.InputStream );
                    }
                    catch ( ArgumentException ) when ( isMimeTypeInferred )
                    {
                        // The inferred image type could not be decoded, so store the
                        // file as an unknown type rather than failing the upload.
                        // System.Drawing cannot decode webp, heic or heif, so those
                        // keep their inferred type without a size check.
                        if ( _decodableMimeTypes.Contains( mimeType ) )
                        {
                            mimeType = UnknownMimeType;
                        }
                    }

                    if ( image != null )
                    {
                        using ( image )
                        {
                            if ( binaryFileType.MaxWidth.HasValue && binaryFileType.MaxWidth > 0 && image.Width > binaryFileType.MaxWidth.Value )
                            {
                                throw new Rock.Web.FileUploadException(
                                    $"The maximum width for file type \"{binaryFileType.Name}\" is {binaryFileType.MaxWidth.Value} pixels", System.Net.HttpStatusCode.Forbidden
                                    );
                            }
                            if ( binaryFileType.MaxHeight.HasValue && binaryFileType.MaxHeight > 0 && image.Height > binaryFileType.MaxHeight.Value )
                            {
                                throw new Rock.Web.FileUploadException(
                                    $"The maximum height for file type \"{binaryFileType.Name}\" is {binaryFileType.MaxHeight.Value} pixels", System.Net.HttpStatusCode.Forbidden
                                    );
                            }
                        }
                    }
                }
            }

            char[] illegalCharacters = new char[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };

            if ( uploadedFile.FileName.IndexOfAny( illegalCharacters ) >= 0 || uploadedFile.FileName.EndsWith( "." ) )
            {
                throw new Rock.Web.FileUploadException( "Invalid Filename.  Please remove any special characters (" + string.Join( " ", illegalCharacters ) + ").", System.Net.HttpStatusCode.UnsupportedMediaType );
            }

            // always create a new BinaryFile record of IsTemporary when a file is uploaded
            var binaryFileService = new BinaryFileService( rockContext );
            var binaryFile = new BinaryFile();
            binaryFileService.Add( binaryFile );

            // assume file is temporary unless specified otherwise so that files that don't end up getting used will get cleaned up
            binaryFile.IsTemporary = context.Request.QueryString[ParameterKey.IsTemporary].AsBooleanOrNull() ?? true;

            /*
                10/13/2026 - MSE

                Uploads from people who are not signed in are always temporary,
                even if the request asks for a permanent file. The block that
                saves the file marks it permanent.

                Reason: Permanent files are never cleaned up, so anonymous
                uploads that are never saved would stay in the database forever.
            */
            if ( currentPerson == null )
            {
                binaryFile.IsTemporary = true;
            }
            binaryFile.ParentEntityTypeId = context.Request.QueryString[ParameterKey.ParentEntityTypeId].AsIntegerOrNull();
            binaryFile.ParentEntityId = context.Request.QueryString[ParameterKey.ParentEntityId].AsIntegerOrNull();
            binaryFile.BinaryFileTypeId = binaryFileType.Id;
            binaryFile.MimeType = mimeType;
            binaryFile.FileSize = uploadedFile.ContentLength;

            // Record who uploaded the file. The handler does not provide the
            // current person to RockContext, so it would otherwise be left
            // empty. Blocks use this to make sure a posted file was uploaded
            // by the person saving it.
            binaryFile.CreatedByPersonAliasId = currentPerson?.PrimaryAliasId;

            /*
	            2020-02-11 BJW
	            The ReplaceSpecialCharacters extension call was added to remove characters that are outside the legal character range.
	            For example, if a file is moved from a Linux system, it might have a colon that manifests as a char with int value
	            in the thousands range (far outside typical character range. This causes unpredictable behavior with the various file
	            storage providers (GCP might handle it differently than the database storage provider). In order to add consistency
	            we simply replace any of these characters with an underscore. This includes spaces, which are normal, but are security
	            risks if they fall in certain parts of the filename.
             */
            binaryFile.FileName = ScrubFileName( uploadedFile.FileName ).ReplaceSpecialCharacters( "_" );

            if ( _mimeTypeRemap.ContainsKey( binaryFile.MimeType ) )
            {
                binaryFile.MimeType = _mimeTypeRemap[binaryFile.MimeType];
            }

            binaryFile.ContentStream = GetFileContentStream( context, uploadedFile );
            rockContext.SaveChanges();

            var response = new
            {
                Id = binaryFile.Id,
                Guid = binaryFile.Guid,
                FileName = binaryFile.FileName.UrlEncode()
            };

            context.Response.Write( response.ToJson() );
        }

        /// <summary>
        /// Gets the file bytes
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="uploadedFile">The uploaded file.</param>
        /// <returns></returns>
        public virtual Stream GetFileContentStream( HttpContext context, HttpPostedFile uploadedFile )
        {
            // NOTE: GetFileBytes can get overridden by a child class (ImageUploader.ashx.cs for example)
            return uploadedFile.InputStream;
        }

        /// <summary>
        /// Validates the type of the file.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="uploadedFile">The uploaded file.</param>
        /// <exception cref="WebFaultException{System.String}">File type not allowed</exception>
        public virtual void ValidateFileType( HttpContext context, HttpPostedFile uploadedFile )
        {
            // validate file type (applies to all uploaded files)

            string scrubbedFileName = ScrubFileName( uploadedFile.FileName );

            if ( scrubbedFileName.IsNullOrWhiteSpace() || scrubbedFileName.EndsWith( "." ) )
            {
                throw new Rock.Web.FileUploadException( "Invalid or illegal file name.", System.Net.HttpStatusCode.UnsupportedMediaType );
            }

            // Get file extension and then trim any trailing spaces (to catch any nefarious stuff).
            string fileExtension = Path.GetExtension( scrubbedFileName ).ToLower().TrimStart( new char[] { '.' } ).Trim();

            var globalAttributesCache = GlobalAttributesCache.Get();

            // Check file extension against blacklist.
            IEnumerable<string> contentFileTypeBlackList = ( globalAttributesCache.GetValue( "ContentFiletypeBlacklist" ) ?? string.Empty ).Split( new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries );
            contentFileTypeBlackList = contentFileTypeBlackList.Select( a => a.ToLower().TrimStart( new char[] { '.', ' ' } ) );
            if ( contentFileTypeBlackList.Contains( fileExtension ) || scrubbedFileName.EndsWith( "." ) )
            {
                throw new Rock.Web.FileUploadException( "File not allowed.", System.Net.HttpStatusCode.NotAcceptable );
            }

            // If a whitelist exists, ensure that the file extension is in it.
            IEnumerable<string> contentFileTypeWhiteList = ( globalAttributesCache.GetValue( "ContentFiletypeWhitelist" ) ?? string.Empty ).Split( new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries );
            contentFileTypeWhiteList = contentFileTypeWhiteList.Select( a => a.ToLower().TrimStart( new char[] { '.', ' ' } ) );
            if ( contentFileTypeWhiteList.Any() && !contentFileTypeWhiteList.Contains( fileExtension ) )
            {
                throw new Rock.Web.FileUploadException( "File not allowed.", System.Net.HttpStatusCode.NotAcceptable );
            }

            // Check file name for any illegal characters.
            char[] illegalCharacters = new char[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
            if ( scrubbedFileName.IndexOfAny( illegalCharacters ) >= 0 )
            {
                throw new Rock.Web.FileUploadException( "Invalid file name.  Please remove any special characters (" + string.Join( " ", illegalCharacters ) + ").", System.Net.HttpStatusCode.UnsupportedMediaType );
            }
        }

        /// <summary>
        /// Scrubs a filename to make sure it doesn't have any directories, invalid characters, or spaces.
        /// </summary>
        /// <param name="untrustedFileName">The filename.</param>
        /// <returns>A scrubbed filename.</returns>
        public string ScrubFileName( string untrustedFileName )
        {
            // Scrub invalid path characters.
            string scrubbedFileName = ScrubFilePath( untrustedFileName );

            // Get the file name (without path).
            scrubbedFileName = Path.GetFileName( scrubbedFileName );

            /*
	            2020-03-25 JME
	            While C# has a listing of invalid file characters (used below), we added a few more of our own to help
	            with dealing with linking easily to files that have been uploaded.

	            Specific Use Case: Theme Editor was having issues when using uploaded files from the Image Upload control
             */

            // Scrub characters identified by .NET as invalid for file names.
            scrubbedFileName = Regex.Replace( scrubbedFileName, "[" + Regex.Escape( string.Concat( Path.GetInvalidFileNameChars() ) ) + "]", string.Empty, RegexOptions.CultureInvariant );

            /*
	            3/17/2020 - JME
	            And remove spaces, I did not add the removal of spaces to the scrub as the scrub logic
                has existed for a while and is used in other places that may not want that. We can move
                this to the scrub should we desire in the future.

                Reason: The theme editor needs files with no spaces to be used in CSS

                7/27/2022 - SMC
                Moved to ScrubFileName() for consistent naming of all uploaded files.
            */
            scrubbedFileName = scrubbedFileName.Replace( " ", "_" );

            // Remove Illegal Filename Characters
            char[] illegalChars = { '#', '(', ')', '&', '%' };
            scrubbedFileName = string.Concat( scrubbedFileName.Split( illegalChars ) );

            return scrubbedFileName;
        }

        /// <summary>
        /// Determines whether an asset storage provider key is safe to use. A key
        /// is not safe if it contains a backslash or a path segment made only of
        /// dots and spaces, such as "." or "..". Empty segments are allowed.
        /// </summary>
        /// <param name="key">The asset key.</param>
        /// <returns><c>true</c> if the key is safe to use; otherwise, <c>false</c>.</returns>
        private static bool IsValidAssetKey( string key )
        {
            if ( key.IndexOf( '\\' ) >= 0 )
            {
                return false;
            }

            return !key.Split( '/' ).Any( s => s.Length > 0 && s.Trim( '.', ' ' ).Length == 0 );
        }

        /// <summary>
        /// Determines whether an asset storage provider key is inside the
        /// provider's root folder. A blank root folder or a root folder of "/"
        /// means the whole storage location, so every key is inside it.
        /// </summary>
        /// <param name="key">The asset key.</param>
        /// <param name="rootFolder">The provider's root folder.</param>
        /// <returns><c>true</c> if the key is inside the root folder; otherwise, <c>false</c>.</returns>
        private static bool IsKeyWithinRoot( string key, string rootFolder )
        {
            var root = rootFolder?.Trim() ?? string.Empty;

            if ( root.Length == 0 || root == "/" )
            {
                return true;
            }

            if ( !root.EndsWith( "/" ) )
            {
                root += "/";
            }

            return key.StartsWith( root, StringComparison.Ordinal );
        }

        /// <summary>
        /// Scrubs a file path to make sure it doesn't have any invalid characters
        /// </summary>
        /// <param name="untrustedFilePath">The file path.</param>
        /// <returns>A scrubbed file path.</returns>
        public string ScrubFilePath( string untrustedFilePath )
        {
            // Scrub characters identified by .NET as invalid.
            return Regex.Replace( untrustedFilePath.Trim(), "[" + Regex.Escape( string.Concat( Path.GetInvalidPathChars() ) ) + "]", string.Empty, RegexOptions.CultureInvariant );
        }

    }
}