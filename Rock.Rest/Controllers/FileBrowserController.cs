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
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web;
using System.Web.Http;

using ImageResizer;
using Rock.Data;
using Rock.Rest.Filters;

namespace Rock.Rest.Controllers
{
    /// <summary>
    ///
    /// </summary>
    [Rock.SystemGuid.RestControllerGuid( "A62C14D8-AF2E-400D-AF2E-546157913014")]
    public class FileBrowserController : ApiController 
    {
        /// <summary>
        /// Gets the file thumbnail
        /// </summary>
        /// <param name="relativeFilePath">The relative file path.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="rootFolder">The encrypted root folder that the file must be in.</param>
        /// <returns></returns>
        /// <example>
        ///   <![CDATA[ <img src='api/FileBrowser/GetFileThumbnail?relativeFilePath=External+Site%5cMarketing%5cFunnyCat.gif&width=100&height=100&rootFolder=EAAAA... ]]>
        /// </example>
        [HttpGet]
        [Authenticate, Secured]
        [System.Web.Http.Route( "api/FileBrowser/GetFileThumbnail" )]
        [Rock.SystemGuid.RestActionGuid( "11495FA9-A0E6-4439-80C6-BF804CB0A584" )]
        public HttpResponseMessage GetFileThumbnail( string relativeFilePath, int? width = 100, int? height = 100, string rootFolder = null )
        {
            /*
                10/6/2026 - MSE

                Thumbnails require a signed-in person, the same as the file browser.

                The thumbnail is only returned for files inside the root folder
                that the file browser was opened with. The root folder is passed
                encrypted, the same way the file browser receives it.

                A file that doesn't exist gets the same file type icon as a file
                that isn't an image.

                Reason: Keep thumbnails consistent with what the file browser shows.
            */
            if ( ApiControllerBase.GetPerson( this, null ) == null )
            {
                throw new HttpResponseException( HttpStatusCode.Unauthorized );
            }

            string fullPath = GetPhysicalFilePath( relativeFilePath, rootFolder );

            if ( fullPath == null )
            {
                throw new HttpResponseException( new System.Net.Http.HttpResponseMessage( HttpStatusCode.NotFound ) );
            }

            // default width/height to 100 if they specified a zero or negative param
            width = width <= 0 ? 100 : width;
            height = height <= 0 ? 100 : height;

            string mimeType = System.Web.MimeMapping.GetMimeMapping( fullPath );
            if ( mimeType.StartsWith( "image/" ) && File.Exists( fullPath ) )
            {
                return ResizeAndSendImage( width, height, fullPath );
            }
            else
            {
                // figure out the extension of the file
                string fileExtension = Path.GetExtension( fullPath ).TrimStart( '.' );
                string virtualThumbnailFilePath = string.Format( "~/Assets/Icons/FileTypes/{0}.png", fileExtension );
                string thumbnailFilePath = HttpContext.Current.Request.MapPath( virtualThumbnailFilePath );
                if ( !File.Exists( thumbnailFilePath ) )
                {
                    virtualThumbnailFilePath = "~/Assets/Icons/FileTypes/other.png";
                    thumbnailFilePath = HttpContext.Current.Request.MapPath( virtualThumbnailFilePath );
                }

                return ResizeAndSendImage( width, height, thumbnailFilePath );
            }
        }

        /// <summary>
        /// Gets the physical path of the file if it is inside the root folder.
        /// </summary>
        /// <param name="relativeFilePath">The relative file path.</param>
        /// <param name="encryptedRootFolder">The encrypted root folder.</param>
        /// <returns>The physical file path, or <c>null</c> if the file is not inside the root folder.</returns>
        private static string GetPhysicalFilePath( string relativeFilePath, string encryptedRootFolder )
        {
            if ( relativeFilePath.IsNullOrWhiteSpace() || encryptedRootFolder.IsNullOrWhiteSpace() )
            {
                return null;
            }

            try
            {
                var rootFolder = Rock.Security.Encryption.DecryptRootFolder( encryptedRootFolder );

                if ( rootFolder.IsNullOrWhiteSpace() )
                {
                    return null;
                }

                if ( !rootFolder.StartsWith( "~/" ) )
                {
                    rootFolder = "~/" + rootFolder.TrimStart( '/', '\\' );
                }

                var physicalRootFolder = Path.GetFullPath( HttpContext.Current.Request.MapPath( rootFolder ) )
                    .TrimEnd( Path.DirectorySeparatorChar ) + Path.DirectorySeparatorChar;
                var physicalFilePath = Path.GetFullPath( HttpContext.Current.Request.MapPath( relativeFilePath ) );

                if ( !physicalFilePath.StartsWith( physicalRootFolder, StringComparison.OrdinalIgnoreCase ) )
                {
                    return null;
                }

                return physicalFilePath;
            }
            catch
            {
                // An invalid root folder or path is treated the same as a path outside the root folder.
                return null;
            }
        }

        /// <summary>
        /// Resizes the and send image.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="fullPath">The full path.</param>
        /// <returns></returns>
        private HttpResponseMessage ResizeAndSendImage( int? width, int? height, string fullPath )
        {
            var extension = Path.GetExtension( fullPath );

            // SVG and WebP cannot be resized by GDI+/ImageResizer on .NET Framework, so
            // stream the original file through unmodified as its own thumbnail.
            if ( extension.Equals( ".svg", StringComparison.OrdinalIgnoreCase ) ||
                extension.Equals( ".webp", StringComparison.OrdinalIgnoreCase ) )
            {
                var contentType = extension.Equals( ".webp", StringComparison.OrdinalIgnoreCase ) ? "image/webp" : "image/svg+xml";
                HttpResponseMessage result = new HttpResponseMessage( HttpStatusCode.OK );
                result.Content = new StreamContent( new FileStream( fullPath, FileMode.Open, FileAccess.Read ) );
                result.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue( contentType );

                /*
                    11/30/2026 - MSE

                    The SVG is sent as is, so script inside it would run if the thumbnail URL
                    were opened directly as a page on the Rock domain. These headers match
                    GetImage.ashx and keep the file inert. Image tags ignore them, so
                    thumbnails display the same.

                    Reason: Stop an uploaded SVG from running script on the Rock domain.
                */
                result.Headers.Add( "Content-Security-Policy", "default-src 'none'; sandbox" );
                result.Headers.Add( "X-Content-Type-Options", "nosniff" );

                return result;
            }
            else
            {
                try
                {
                    using ( Image image = Image.FromFile( fullPath ) )
                    {
                        string mimeType = string.Empty;

                        // try to figure out the MimeType by using the ImageCodeInfo class
                        var codecs = ImageCodecInfo.GetImageEncoders();
                        ImageCodecInfo codecInfo = codecs.FirstOrDefault( a => a.FormatID == image.RawFormat.Guid );
                        if ( codecInfo != null )
                        {
                            mimeType = codecInfo.MimeType;
                        }

                        // load the image into a stream, then use ImageResizer to resize it to the specified width and height (same technique as RockWeb GetImage.ashx.cs)
                        var origImageStream = new MemoryStream();
                        image.Save( origImageStream, image.RawFormat );
                        origImageStream.Position = 0;
                        var resizedStream = new MemoryStream();

                        ImageBuilder.Current.Build( origImageStream, resizedStream, new ResizeSettings { Width = width ?? 100, Height = height ?? 100 } );

                        HttpResponseMessage result = new HttpResponseMessage( HttpStatusCode.OK );
                        resizedStream.Position = 0;
                        result.Content = new StreamContent( resizedStream );
                        result.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue( mimeType );

                        if ( this.Request.GetQueryString( "timeStamp" ) != null )
                        {
                            // set the CacheControl to 365 days since the Request URL timestamp param will change if the file changes
                            result.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue() { Public = true, MaxAge = new TimeSpan( 365, 0, 0, 0 ) };
                        }

                        return result;
                    }
                }
                catch
                {

                    // there was a problem with the image so send the default corrupt image warning back
                    string imagePath = HttpContext.Current.Request.MapPath( "~/Assets/Images/corrupt-image.jpg" );

                    // return a 404 if the file doesn't exist
                    if ( !File.Exists( imagePath ) )
                    {
                        throw new HttpResponseException( new System.Net.Http.HttpResponseMessage( HttpStatusCode.NotFound ) );
                    }

                    using ( Image image = Image.FromFile( imagePath ) )
                    {
                        string mimeType = "image/jpg";
                        var origImageStream = new MemoryStream();
                        image.Save( origImageStream, image.RawFormat );
                        origImageStream.Position = 0;
                        var resizedStream = new MemoryStream();

                        ImageBuilder.Current.Build( origImageStream, resizedStream, new ResizeSettings { Width = width ?? 100, Height = height ?? 100 } );

                        HttpResponseMessage result = new HttpResponseMessage( HttpStatusCode.OK );
                        resizedStream.Position = 0;
                        result.Content = new StreamContent( resizedStream );
                        result.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue( mimeType );

                        return result;
                    }
                }
            }
        }
    }
}