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
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web;
using System.Web.Http;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Rest.Filters;
using Rock.Utility;

namespace Rock.Rest.Controllers
{
    /// <summary>
    ///
    /// </summary>
    public partial class BinaryFilesController
    {
        /// <summary>
        /// Uploads a file and stores it as a binary file
        /// </summary>
        /// <param name="binaryFileTypeGuid">The binary file type unique identifier.</param>
        /// <returns></returns>
        [Authenticate, Secured]
        [HttpPost]
        [System.Web.Http.Route( "api/BinaryFiles/Upload" )]
        [Rock.SystemGuid.RestActionGuid( "966630A2-9A43-4CD9-80B9-663B0A8D4D24" )]
        public HttpResponseMessage Upload( Guid binaryFileTypeGuid )
        {
            try
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var binaryFileType = new BinaryFileTypeService( rockContext ).Get( binaryFileTypeGuid );

                if ( binaryFileType == null )
                {
                    GenerateResponse( HttpStatusCode.BadRequest, "Invalid binary file type guid" );
                }

                return Upload( binaryFileType.Id );
            }
            catch ( HttpResponseException exception )
            {
                return exception.Response;
            }
            catch
            {
                return new HttpResponseMessage( HttpStatusCode.InternalServerError )
                {
                    Content = new StringContent( "Unhandled exception" )
                };
            }
        }

        /// <summary>
        /// Uploads a file and stores it as a binary file
        /// </summary>
        /// <param name="binaryFileTypeId"></param>
        /// <returns></returns>
        [Authenticate, Secured]
        [HttpPost]
        [System.Web.Http.Route( "api/BinaryFiles/Upload" )]
        [Rock.SystemGuid.RestActionGuid( "0419E557-B417-42A1-82CD-E72640858386" )]
        public HttpResponseMessage Upload( int binaryFileTypeId )
        {
            try
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var context = HttpContext.Current;
                var files = context.Request.Files;
                var uploadedFile = files.AllKeys.Select( fk => files[fk] ).FirstOrDefault();
                var binaryFileType = new BinaryFileTypeService( rockContext ).Get( binaryFileTypeId );

                if ( uploadedFile == null )
                {
                    GenerateResponse( HttpStatusCode.BadRequest, "No file was sent" );
                }

                if ( binaryFileType == null )
                {
                    GenerateResponse( HttpStatusCode.InternalServerError, "Invalid binary file type" );
                }

                if ( !binaryFileType.IsAuthorized( Rock.Security.Authorization.EDIT, GetPerson() ) )
                {
                    GenerateResponse( HttpStatusCode.Unauthorized, "Not authorized to upload this type of file" );
                }

                var scrubbedFileName = FileUtilities.ScrubFileName( uploadedFile.FileName );

                /*
                    11/30/2026 - MSE

                    Apply the same ContentFiletypeBlacklist and ContentFiletypeWhitelist
                    rules that FileUploader.ashx uses, so this endpoint cannot be used
                    to store file types the site has blocked.

                    Reason: Keep REST uploads consistent with the site's file type rules.
                */
                if ( !FileUtilities.IsFileTypeAllowed( scrubbedFileName ) )
                {
                    GenerateResponse( HttpStatusCode.NotAcceptable, "File not allowed." );
                }

                var binaryFileService = new BinaryFileService( rockContext );
                var binaryFile = new BinaryFile();
                binaryFileService.Add( binaryFile );

                binaryFile.IsTemporary = false;
                binaryFile.BinaryFileTypeId = binaryFileType.Id;
                // Clients often send images as application/octet-stream, which
                // GetImage.ashx refuses to serve. When the client did not send an
                // image type, use the type from the file's contents. Image types
                // are kept because GetFileContentStream re-encodes the image in
                // that format.
                var isImageContentType = uploadedFile.ContentType?.StartsWith( "image/" ) == true;
                binaryFile.MimeType = isImageContentType
                    ? uploadedFile.ContentType
                    : FileUtilities.GetImageMimeType( uploadedFile.InputStream ) ?? uploadedFile.ContentType;
                binaryFile.FileName = scrubbedFileName;
                binaryFile.FileSize = uploadedFile.ContentLength;
                binaryFile.ContentStream = FileUtilities.GetFileContentStream( uploadedFile );

                rockContext.SaveChanges();

                return new HttpResponseMessage( HttpStatusCode.Created )
                {
                    Content = new StringContent( binaryFile.Id.ToString() )
                };
            }
            catch ( HttpResponseException exception )
            {
                return exception.Response;
            }
            catch
            {
                return new HttpResponseMessage( HttpStatusCode.InternalServerError )
                {
                    Content = new StringContent( "Unhandled exception" )
                };
            }
        }

        /// <summary>
        /// Generates the response.
        /// </summary>
        /// <param name="code">The code.</param>
        /// <param name="message">The message.</param>
        /// <exception cref="System.Web.Http.HttpResponseException"></exception>
        private void GenerateResponse( HttpStatusCode code, string message = null )
        {
            var response = new HttpResponseMessage( code );

            if ( !string.IsNullOrWhiteSpace( message ) )
            {
                response.Content = new StringContent( message );
            }

            throw new HttpResponseException( response );
        }
    }
}