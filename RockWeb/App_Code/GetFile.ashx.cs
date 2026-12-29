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
using Rock;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Utility;
using Rock.Web.Cache;

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web;

namespace RockWeb
{
    /// <summary>
    /// Handles retrieving file data from storage
    /// </summary>
    public class GetFile : IHttpAsyncHandler
    {
        /// <summary>
        /// Called to initialize an asynchronous call to the HTTP handler. 
        /// </summary>
        /// <param name="context">An HttpContext that provides references to intrinsic server objects used to service HTTP requests.</param>
        /// <param name="cb">The AsyncCallback to call when the asynchronous method call is complete.</param>
        /// <param name="extraData">Any state data needed to process the request.</param>
        /// <returns>An IAsyncResult that contains information about the status of the process.</returns>
        public IAsyncResult BeginProcessRequest( HttpContext context, AsyncCallback cb, object extraData )
        {
            var securitySettings = new SecuritySettingsService().SecuritySettings;
            var disablePredictableIds = securitySettings.DisablePredictableIds;

            if ( disablePredictableIds )
            {
                var fileIdKey = context.Request.QueryString["fileIdKey"];
                if ( !string.IsNullOrEmpty( fileIdKey ) )
                {
                    int? fileId = IdHasher.Instance.GetId( fileIdKey );
                    if ( fileId.HasValue )
                    {
                        return new BinaryFileService( RockApp.Current.CreateRockContext() ).BeginGet( cb, context, fileId.Value );
                    }
                }

                var fileGuidString = context.Request.QueryString["guid"];
                if ( !string.IsNullOrEmpty( fileGuidString ) )
                {
                    Guid fileGuid = new Guid( fileGuidString );
                    return new BinaryFileService( RockApp.Current.CreateRockContext() ).BeginGet( cb, context, fileGuid );
                }

            }
            else
            {
                int fileId = context.Request.QueryString["id"].AsInteger();
                Guid fileGuid = context.Request.QueryString["guid"].AsGuid();

                if ( fileGuid != Guid.Empty )
                {
                    return new BinaryFileService( RockApp.Current.CreateRockContext() ).BeginGet( cb, context, fileGuid );
                }
                else if ( fileId != 0 )
                {
                    return new BinaryFileService( RockApp.Current.CreateRockContext() ).BeginGet( cb, context, fileId );
                }
            }

            return new SendErrorDelegate( SendError ).BeginInvoke( context, 400, "File id key must be a guid or an int.", cb, extraData );
        }

        /// <summary>
        /// Provides an end method for an asynchronous process. 
        /// </summary>
        /// <param name="result">An IAsyncResult that contains information about the status of the process.</param>
        public void EndProcessRequest( IAsyncResult result )
        {
            // restore the context from the asyncResult.AsyncState 
            HttpContext context = ( HttpContext ) result.AsyncState;

            if ( context != null )
            {
                context.Response.Clear();

                var rockContext = RockApp.Current.CreateRockContext();

                bool requiresViewSecurity;
                BinaryFile binaryFile = new BinaryFileService( rockContext ).EndGet( result, context, out requiresViewSecurity );
                if ( binaryFile != null )
                {
                    binaryFile.BinaryFileType = binaryFile.BinaryFileType ?? new BinaryFileTypeService( rockContext ).Get( binaryFile.BinaryFileTypeId.Value );

                    /*
                        9/14/26 - CLAUDE

                        Resolve the current person from the RockRequestContext stored on the
                        request's HttpContext.Items (attached in Application_BeginRequest under
                        RockRequestContext.HttpContextItemsKey), NOT from the ambient
                        IRockRequestContextAccessor. This runs in EndProcessRequest, the async
                        completion of the IHttpAsyncHandler, which executes on an APM completion
                        thread. The accessor is AsyncLocal-backed and its value is not guaranteed
                        to flow across that raw completion boundary (OnExecuteRequestStep re-seats
                        it per pipeline step, but the ADO.NET completion is not a pipeline step),
                        so reading the accessor here can return null and deny an authorized user.
                        `context` (from IAsyncResult.AsyncState) is the real request HttpContext,
                        and Items survives the boundary because it lives on that object.

                        When this handler is converted to OWIN / HttpTaskAsyncHandler, resolve
                        from IRockRequestContextAccessor instead: an awaited continuation restores
                        the ExecutionContext (and the AsyncLocal), and OWIN endpoints do not
                        populate HttpContext.Items the same way.

                        Reason: AsyncLocal accessor is unreliable in the APM completion; read the context from Items.
                    */
                    var currentPerson = ( context.Items[RockRequestContext.HttpContextItemsKey] as RockRequestContext )?.CurrentPerson;
                    var parentEntityAllowsView = binaryFile.ParentEntityAllowsView( currentPerson );

                    // If no parent entity is specified then check if there is security on the BinaryFileType
                    // Use BinaryFileType.RequiresViewSecurity because checking security for every file is slow (~40ms+ per request)
                    if ( parentEntityAllowsView == null && requiresViewSecurity )
                    {
                        var securityGrant = SecurityGrant.FromToken( context.Request.QueryString["securityGrant"] );

                        if ( !binaryFile.IsAuthorized( Authorization.VIEW, currentPerson ) && securityGrant?.IsAccessGranted( binaryFile, Authorization.VIEW ) != true )
                        {
                            SendError( context, 403, "Not authorized to view file." );
                            return;
                        }
                    }

                    // Since this has a value use it
                    if ( parentEntityAllowsView == false )
                    {
                        SendError( context, 403, "Not authorized to view file." );
                        return;
                    }

                    // Security checks pass so send the file
                    var binaryFileType = BinaryFileTypeCache.Get( binaryFile.BinaryFileTypeId.Value );
                    SendFile( context, binaryFile.ContentStream, binaryFile.MimeType, binaryFile.FileName, binaryFile.Guid.ToString( "N" ), binaryFileType.CacheControlHeader );
                    return;
                }

                SendError( context, 404, "File could not be found." );
            }
        }

        /// <summary>
        /// Sends the file.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="fileContents">The file contents.</param>
        /// <param name="mimeType">Type of the MIME.</param>
        /// <param name="fileName">Name of the file.</param>
        /// <param name="eTag">The e tag.</param>
        private void SendFile( HttpContext context, Stream fileContents, string mimeType, string fileName, string eTag, RockCacheability rockCacheability )
        {
            /* 
                9/23/2021 - JME - Range Support
                The original implementation of range support did not take into account the size of the file compared to the requested range in bytes. For
                example if the Azure CDN requested 8MB of bytes starting at the 8MB byte (the second chunk 8MB chunk) and the file is only 12MB is size the
                "Content-Range" response header was being sent as: "bytes 8388608-16777215/12582912". Basically saying "I'm going to send you 8MB but only
                sending ~4MB.

                Also, if the file was quite large (say 50MB) and the Azure CDN made the same request it would send back the correct "Content-Range" header
                ("bytes 8388608-16777215/52428800") but would send the contents of the file starting at 8MB all the way to the end of the file (instead of
                stopping at the 16MB point).

                The logic had to be updated to send the correct header if the file does not have the full range available and to send only the requested range
                of content.

                More Details: https://developer.mozilla.org/en-US/docs/Web/HTTP/Range_requests

                Worries:
                Little nervous of some of the +1 -1 logic from the SO article. Worried that when there is more content than requested in the range we could be
                off by one byte. Used the curl below to does the size of the output. Looks correct.

                In the Azure CDN example above the request header from Azure for the range is:
                "Range: bytes=8388608-16777215"

                curl -so curl.bin -i --location --request GET 'http://{server_name}/GetFile.ashx?Id=538' --header 'Range: bytes=8388608-16777215' -w '%{size_download}'
                Outputs: 8388608

                According to the documentation here: https://developer.mozilla.org/en-US/docs/Web/HTTP/Range_requests this is correct. In their example of
                "Range: bytes=0-1023" the response length should be 1024 (inclusive of start and end).
                so
                "Range: bytes=8388608-16777215" = 16777215 - 8388608 + 1 = 8388608
            */

            const int _defaultBufferSize = 4096;

            var rangeStartIndex = 0;
            var rangeEndIndex = 0;
            var fileLength = ( int ) fileContents.Length;
            var responseLength = fileLength;
            var isRangeRequest = false;
            var numberOfBytesSent = 0;

            // Rresumable logic from http://stackoverflow.com/a/6475414/1755417
            if ( context.Request.Headers["Range"] != null && ( context.Request.Headers["If-Range"] == null ) )
            {
                isRangeRequest = true;
                var match = Regex.Match( context.Request.Headers["Range"], @"bytes=(\d*)-(\d*)" );
                rangeStartIndex = match.Groups[1].Value.AsInteger();
                rangeEndIndex = match.Groups[2].Value.AsIntegerOrNull() + 1 ?? fileLength;

                var requestedRangeSize = rangeEndIndex - rangeStartIndex;
                var rangeAvailable = fileLength - rangeStartIndex;

                // Response length will be the range requested or the remaining file content size
                responseLength = Math.Min( requestedRangeSize, rangeAvailable );

                // Send the Content-Range header
                context.Response.Headers["Content-Range"] = "bytes " + rangeStartIndex + "-" + ( rangeStartIndex + responseLength - 1 ) + "/" + fileLength;

                // Send 209 status code 'Partial Content'
                context.Response.StatusCode = ( int ) System.Net.HttpStatusCode.PartialContent;
            }

            context.Response.Clear();
            context.Response.Buffer = false;
            context.Response.Headers["Accept-Ranges"] = "bytes";

            bool sendAsAttachment = context.Request.QueryString["attachment"].AsBooleanOrNull() ?? false;

            context.Response.AddHeader( "content-disposition", string.Format( "{1};filename={0}", fileName.MakeValidFileName(), sendAsAttachment ? "attachment" : "inline" ) );
            context.Response.AddHeader( "content-length", responseLength.ToString() );

            AddResponseSecurityHeaders( context, mimeType );

            rockCacheability.SetupHttpCachePolicy( context.Response.Cache );

            context.Response.Cache.SetETag( eTag ); // required for IE9 resumable downloads
            context.Response.ContentType = mimeType;
            byte[] buffer = new byte[_defaultBufferSize];

            if ( context.Response.IsClientConnected )
            {
                using ( var fileStream = fileContents )
                {
                    if ( fileStream.CanSeek )
                    {
                        fileStream.Seek( rangeStartIndex, SeekOrigin.Begin );
                    }

                    while ( true )
                    {
                        // If range request we may need to adjust the size of the buffer if we don't need to read the entire 4k default size
                        if ( isRangeRequest )
                        {
                            var amountLeftToRead = responseLength - numberOfBytesSent;
                            if ( amountLeftToRead < _defaultBufferSize )
                            {
                                buffer = new byte[amountLeftToRead];
                            }
                        }

                        var bytesRead = fileStream.Read( buffer, 0, buffer.Length );
                        if ( bytesRead == 0 )
                        {
                            break;
                        }

                        if ( !context.Response.IsClientConnected )
                        {
                            // quit sending if the client isn't connected
                            break;
                        }

                        try
                        {
                            context.Response.OutputStream.Write( buffer, 0, bytesRead );
                            numberOfBytesSent = numberOfBytesSent + bytesRead;
                        }
                        catch ( HttpException ex )
                        {
                            if ( !context.Response.IsClientConnected )
                            {
                                // if client disconnected during the .write, ignore
                            }
                            else
                            {
                                throw ex;
                            }
                        }
                    }
                }
            }

            context.ApplicationInstance.CompleteRequest();
        }


        private delegate void SendErrorDelegate( HttpContext context, int code, string message );

        /// <summary>
        /// Sends an error code response and completes the request.
        /// </summary>
        /// <param name="context">THe HttpContext for this request.</param>
        /// <param name="code">The response code to send.</param>
        /// <param name="message">The response message to send.</param>
        private void SendError( HttpContext context, int code, string message )
        {
            context.Response.Clear();
            context.Response.StatusCode = code;
            context.Response.StatusDescription = message;
            context.ApplicationInstance.CompleteRequest();
        }

        /// <summary>
        /// Adds the security headers that prevent an uploaded file from executing script in the
        /// context of the Rock domain. Uploaded files are stored and served with a client-supplied
        /// mime type, so a text file can be served as text/html or image/svg+xml and would then
        /// execute its script as an active document on the Rock domain. The sandbox directive places
        /// the response in an opaque origin with scripting disabled (even on direct top-level
        /// navigation), so script inside an uploaded file cannot run, read the Rock auth cookie, or
        /// call Rock's API as the viewing user. default-src 'none' additionally blocks the file from
        /// making any outbound request, preventing data exfiltration and hardening the response if the
        /// sandbox is ever relaxed. nosniff is included so a file with a benign declared type cannot be
        /// sniffed into a dangerous one. PDF files are the one exception to the sandbox directive,
        /// and audio and video files get a relaxed policy so they can play when opened directly.
        /// See the comments in the method body.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="mimeType">The mime type the file is being sent with.</param>
        private void AddResponseSecurityHeaders( HttpContext context, string mimeType )
        {
            /*
                11/16/2026 - KH

                PDF files are sent without the sandbox directive. Some PDF viewer browser extensions
                (such as Adobe Acrobat for Chrome) block a sandboxed PDF opened directly, showing
                ERR_BLOCKED_BY_CLIENT. A response sent as application/pdf is displayed by the browser's
                PDF viewer, never as an HTML or SVG document, so the sandbox is not what keeps script
                from running in it. default-src 'none' and nosniff are still sent.

                Reason: Issue #7153 (PDFs blocked in Chrome since the sandbox header was added).
            */

            /*
                12/16/2026 - ZK

                Audio and video files keep the sandbox but get media-src 'self' and allow-same-origin.
                When a browser opens a media file directly, it wraps the file in a generated media
                document that then requests the same URL. Without media-src, default-src 'none' blocks
                that request. Without allow-same-origin, the sandbox gives the document a null origin,
                so the request is blocked as cross-origin. allow-scripts is still not granted, so no
                script can run in the document, and default-src 'none' still blocks every other request.

                The stored mime type comes from the client, so only a plain audio/<name> or video/<name>
                value gets this policy. A value with a comma (which a browser can read as a list of
                types and use the last one), a structured suffix such as +xml (which a browser can
                display as a document), or any other character keeps the strict policy.

                Reason: Issue #7239 (audio and video files don't play when opened directly).
            */
            var mediaType = mimeType?.Split( ';' )[0].Trim();
            var isPdf = string.Equals( mediaType, "application/pdf", StringComparison.OrdinalIgnoreCase );
            var isAudioOrVideo = mediaType != null
                && !mimeType.Contains( "," )
                && Regex.IsMatch( mediaType, @"^(audio|video)/[a-z0-9][a-z0-9!#$&^_.-]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant );

            // allow-downloads keeps the attachment download path working without re-enabling scripting.
            var contentSecurityPolicy = "default-src 'none'; sandbox allow-downloads";

            if ( isPdf )
            {
                contentSecurityPolicy = "default-src 'none'";
            }
            else if ( isAudioOrVideo )
            {
                contentSecurityPolicy = "default-src 'none'; media-src 'self'; sandbox allow-downloads allow-same-origin";
            }

            context.Response.AddHeader( "Content-Security-Policy", contentSecurityPolicy );
            context.Response.AddHeader( "X-Content-Type-Options", "nosniff" );
        }

        /// <summary>
        /// Enables processing of HTTP Web requests by a custom HttpHandler that implements the <see cref="T:System.Web.IHttpHandler" /> interface.
        /// </summary>
        /// <param name="context">An <see cref="T:System.Web.HttpContext" /> object that provides references to the intrinsic server objects (for example, Request, Response, Session, and Server) used to service HTTP requests.</param>
        /// <exception cref="System.NotImplementedException"></exception>
        public void ProcessRequest( HttpContext context )
        {
            throw new NotImplementedException( "The method or operation is not implemented. This is an asynchronous file handler." );
        }

        /// <summary>
        /// Gets a value indicating whether another request can use the <see cref="T:System.Web.IHttpHandler" /> instance.
        /// </summary>
        /// <returns>true if the <see cref="T:System.Web.IHttpHandler" /> instance is reusable; otherwise, false.</returns>
        public bool IsReusable
        {
            get
            {
                return true;
            }
        }
    }
}