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
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web;

#if REVIEW_NETFRAMEWORK
using Goheer.EXIF;
#endif

namespace Rock.Utility
{
    /// <summary>
    /// 
    /// </summary>
    public static class FileUtilities
    {
        /// <summary>
        /// Gets the image mime type of the content by reading its first bytes.
        /// Use this instead of trusting a mime type sent by a client or remote
        /// server. The stream is returned to its original position.
        /// </summary>
        /// <param name="stream">The content stream. It must be able to seek.</param>
        /// <returns>The image mime type, such as "image/jpeg", or <c>null</c> if the stream can't seek or the content is not a supported image.</returns>
        public static string GetImageMimeType( Stream stream )
        {
            // Reading a stream that can't seek would lose the bytes we read,
            // and the caller would then save a file missing its start.
            if ( stream == null || !stream.CanSeek )
            {
                return null;
            }

            var startPosition = stream.Position;

            // This is more than any supported image format needs to be detected.
            var header = new byte[1024];
            var length = 0;
            int read;

            while ( length < header.Length && ( read = stream.Read( header, length, header.Length - length ) ) > 0 )
            {
                length += read;
            }

            stream.Position = startPosition;

            if ( length == 0 )
            {
                return null;
            }

            if ( length < header.Length )
            {
                Array.Resize( ref header, length );
            }

            return SixLabors.ImageSharp.Image.DetectFormat( header )?.DefaultMimeType;
        }

        /// <summary>
        /// Determines whether the path is the folder itself or something inside
        /// of it once both have been fully resolved. This should be used before
        /// accessing any path that was built from untrusted input, such as a
        /// file or folder name that was posted back by the browser.
        /// </summary>
        /// <param name="path">The path to be checked.</param>
        /// <param name="folder">The folder that <paramref name="path"/> must be within.</param>
        /// <returns><c>true</c> if <paramref name="path"/> is <paramref name="folder"/> or is within it; otherwise <c>false</c>.</returns>
        public static bool IsPathWithinFolder( string path, string folder )
        {
            if ( path.IsNullOrWhiteSpace() || folder.IsNullOrWhiteSpace() )
            {
                return false;
            }

            try
            {
                var separators = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
                var fullFolder = Path.GetFullPath( folder ).TrimEnd( separators );
                var fullPath = Path.GetFullPath( path ).TrimEnd( separators );

                return fullPath.Equals( fullFolder, StringComparison.OrdinalIgnoreCase )
                    || fullPath.StartsWith( fullFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase );
            }
            catch
            {
                // Invalid paths (bad characters, unsupported formats, too long)
                // are never considered to be within the folder.
                return false;
            }
        }

        /// <summary>
        /// Determines whether the file name's extension is allowed by the
        /// ContentFiletypeBlacklist and ContentFiletypeWhitelist global
        /// attributes. These are the same lists used when content files are
        /// uploaded.
        /// </summary>
        /// <param name="fileName">The name of the file, which may include a path.</param>
        /// <returns><c>true</c> if the file type is allowed; otherwise <c>false</c>.</returns>
        public static bool IsFileTypeAllowed( string fileName )
        {
            if ( fileName.IsNullOrWhiteSpace() )
            {
                return false;
            }

            // Windows removes trailing dots and spaces from file names, so
            // they could be used to hide the real extension.
            if ( fileName.EndsWith( "." ) || fileName != fileName.TrimEnd() )
            {
                return false;
            }

            var fileExtension = Path.GetExtension( fileName ).ToLower().TrimStart( '.' ).Trim();
            var globalAttributesCache = Rock.Web.Cache.GlobalAttributesCache.Get();

            var blackList = ( globalAttributesCache.GetValue( "ContentFiletypeBlacklist" ) ?? string.Empty )
                .Split( new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries )
                .Select( a => a.ToLower().TrimStart( '.', ' ' ).Trim() );

            if ( blackList.Contains( fileExtension ) )
            {
                return false;
            }

            var whiteList = ( globalAttributesCache.GetValue( "ContentFiletypeWhitelist" ) ?? string.Empty )
                .Split( new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries )
                .Select( a => a.ToLower().TrimStart( '.', ' ' ).Trim() )
                .ToList();

            if ( whiteList.Any() && !whiteList.Contains( fileExtension ) )
            {
                return false;
            }

            return true;
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Gets the file bytes.
        /// </summary>
        /// <param name="uploadedFile">The uploaded file.</param>
        /// <param name="resizeIfImage">if set to <c>true</c> [resize if image].</param>
        /// <returns></returns>
        public static Stream GetFileContentStream( HttpPostedFile uploadedFile, bool resizeIfImage = true )
        {
            if ( uploadedFile.ContentType == "image/svg+xml" || uploadedFile.ContentType == "image/tiff" || !uploadedFile.ContentType.StartsWith( "image/" ) )
            {
                return uploadedFile.InputStream;
            }

            try
            {
                var bmp = new Bitmap( uploadedFile.InputStream );

                // Check to see if we should flip the image.
                var exif = new EXIFextractor( ref bmp, "\n" );
                if ( exif["Orientation"] != null )
                {
                    var flip = OrientationToFlipType( exif["Orientation"].ToString() );

                    // don't flip if orientation is correct
                    if ( flip != RotateFlipType.RotateNoneFlipNone )
                    {
                        bmp.RotateFlip( flip );
                        exif.setTag( 0x112, "1" ); // reset orientation tag
                    }
                }

                if ( resizeIfImage )
                {
                    bmp = RoughResize( bmp, 1024, 768 );
                }

                var stream = new MemoryStream();
                bmp.Save( stream, ContentTypeToImageFormat( uploadedFile.ContentType ) );
                return stream;
            }
            catch
            {
                // if it couldn't be converted to a bitmap or if the exif or resize thing failed, just return the original stream
                return uploadedFile.InputStream;
            }
        }
#endif

        /// <summary>
        /// Gets the type of the file extension from content. If you need to go the other way use System.Web.MimeMapping.GetMimeMapping(String)
        /// </summary>
        /// <returns></returns>
        public static string GetFileExtensionFromContentType(string contentType)
        {
            // Add to this list as needed.
            var mapping = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
            {
                { "bmp", "image/bmp" },
                { "gif", "image/gif" },
                { "jpeg", "image/jpeg" },
                { "jpg", "image/jpeg" },
                { "jpe", "image/jpeg" },
                { "png", "image/png" },
                { "sgi", "image/sgi" },
                { "svg", "image/svg+xml" },
                { "svgz", "image/svg+xml" },
                { "tiff", "image/tiff" },
                { "tif", "image/tiff" }
            };

            return mapping.FirstOrDefault( x => x.Value.Contains( contentType ) ).Key ?? string.Empty;
        }


#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Returns the ImageFormat for the given ContentType string.
        /// Throws NotSupportedException if given an unknown/unsupported content type.
        /// </summary>
        /// <param name="contentType">the content type</param>
        /// <returns>ImageFormat</returns>
        private static ImageFormat ContentTypeToImageFormat( string contentType )
        {
            switch ( contentType )
            {
                case "image/jpg":
                case "image/jpeg":
                    return ImageFormat.Jpeg;

                case "image/png":
                    return ImageFormat.Png;

                case "image/gif":
                    return ImageFormat.Gif;

                case "image/bmp":
                    return ImageFormat.Bmp;

                case "image/tiff":
                    return ImageFormat.Tiff;

                default:
                    throw new NotSupportedException( string.Format( "unknown ImageFormat for {0}", contentType ) );
            }
        }

        /// <summary>
        /// Orientations the type of to flip.
        /// </summary>
        /// <param name="orientation">The orientation.</param>
        /// <returns></returns>
        private static RotateFlipType OrientationToFlipType( string orientation )
        {
            switch ( int.Parse( orientation ) )
            {
                case 1:
                    return RotateFlipType.RotateNoneFlipNone;

                case 2:
                    return RotateFlipType.RotateNoneFlipX;

                case 3:
                    return RotateFlipType.Rotate180FlipNone;

                case 4:
                    return RotateFlipType.Rotate180FlipX;

                case 5:
                    return RotateFlipType.Rotate90FlipX;

                case 6:
                    return RotateFlipType.Rotate90FlipNone;

                case 7:
                    return RotateFlipType.Rotate270FlipX;

                case 8:
                    return RotateFlipType.Rotate270FlipNone;

                default:
                    return RotateFlipType.RotateNoneFlipNone;
            }
        }

        /// <summary>
        /// Roughes the resize.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="maxWidth">The maximum width.</param>
        /// <param name="maxHeight">The maximum height.</param>
        /// <returns></returns>
        private static Bitmap RoughResize( Bitmap input, int maxWidth, int maxHeight )
        {
            // ensure resize is even needed
            if ( input.Width > maxWidth || input.Height > maxHeight )
            {
                // determine which is dimension difference is larger
                if ( ( input.Width - maxWidth ) > ( input.Height - maxHeight ) )
                {
                    // width difference is larger
                    double resizeRatio = maxWidth / ( double ) input.Width;
                    int newHeight = Convert.ToInt32( input.Height * resizeRatio );
                    input = ( Bitmap ) ResizeImage( ( Image ) input, new Size( maxWidth, newHeight ) );
                }
                else
                {
                    double resizeRatio = maxHeight / ( double ) input.Height;
                    int newWidth = Convert.ToInt32( input.Width * resizeRatio );
                    input = ( Bitmap ) ResizeImage( ( Image ) input, new Size( newWidth, maxHeight ) );
                }
            }

            return input;
        }

        /// <summary>
        /// Resizes the image.
        /// </summary>
        /// <param name="imgToResize">The img to resize.</param>
        /// <param name="size">The size.</param>
        /// <returns></returns>
        private static Image ResizeImage( Image imgToResize, Size size )
        {
            int sourceWidth = imgToResize.Width;
            int sourceHeight = imgToResize.Height;

            float nPercentW = ( float ) size.Width / ( float ) sourceWidth;
            float nPercentH = ( float ) size.Height / ( float ) sourceHeight;

            float nPercent = ( nPercentH < nPercentW ) ? nPercentH : nPercentW;

            int destWidth = ( int ) ( sourceWidth * nPercent );
            int destHeight = ( int ) ( sourceHeight * nPercent );

            Bitmap b = new Bitmap( destWidth, destHeight );
            Graphics g = Graphics.FromImage( ( Image ) b );
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            g.DrawImage( imgToResize, 0, 0, destWidth, destHeight );
            g.Dispose();

            return ( Image ) b;
        }
#endif

        /// <summary>
        /// Returns the string representation of the file size in MB, KB, or B depending on the number of bytes entered.
        /// </summary>
        /// <param name="bytes">The bytes.</param>
        /// <returns>System.String.</returns>
        public static string FileSizeSuffixFormatter(int bytes)
        {
            decimal d = ( decimal ) bytes;
            if ( bytes > 1000000 )
            {
                return ( d / 1000000m ) + " MB";
            }

            if ( bytes > 1000 )
            {
                return ( d / 1000m ) + " KB";
            }

            return bytes + " B";
        }

        /// <summary>
        /// Scrubs a filename to make sure it doesn't have any directories, invalid characters, or spaces.
        /// </summary>
        /// <param name="untrustedFileName">The filename.</param>
        /// <returns>A scrubbed filename.</returns>
        public static string ScrubFileName( string untrustedFileName )
        {
            // Scrub characters identified by .NET as invalid for file names.
            string scrubbedFileName = Regex.Replace( untrustedFileName, "[" + Regex.Escape( string.Concat( Path.GetInvalidFileNameChars() ) ) + "]", string.Empty, RegexOptions.CultureInvariant );

            // Get the file name (without path).
            scrubbedFileName = Path.GetFileName( scrubbedFileName );

            scrubbedFileName = scrubbedFileName.Replace( " ", "_" );

            // Remove Illegal Filename Characters
            char[] illegalChars = { '#', '(', ')', '&', '%' };
            scrubbedFileName = string.Concat( scrubbedFileName.Split( illegalChars ) );

            return scrubbedFileName;
        }
    }
}
