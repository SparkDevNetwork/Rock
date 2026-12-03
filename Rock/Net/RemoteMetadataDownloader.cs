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
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Rock.Logging;

namespace Rock.Net
{
    /// <summary>
    /// Downloads small JSON documents from URLs supplied by outside parties
    /// without letting the request reach private or internal network addresses.
    /// </summary>
    internal static class RemoteMetadataDownloader
    {
        private const int MaxMetadataBytes = 64 * 1024;

        private static readonly HttpClient _httpClient = new HttpClient( new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        } )
        {
            // The whole body is buffered under this cap, so the timeout
            // covers the entire download rather than only the headers.
            MaxResponseContentBufferSize = MaxMetadataBytes,
            Timeout = TimeSpan.FromSeconds( 5 )
        };

        /// <summary>
        /// Downloads a JSON document from a public HTTPS URL without following redirects.
        /// </summary>
        /// <param name="url">The URL of the JSON document.</param>
        /// <param name="json">On success, the document text.</param>
        /// <returns><c>true</c> if a JSON document was downloaded; otherwise <c>false</c>.</returns>
        internal static bool TryDownloadJson( string url, out string json )
        {
            var task = Task.Run( () => TryDownloadJsonAsync( url ) );

            // This is not ideal, but is a dependable way to wait for the
            // asynchronous task to complete within this synchronous context.
            while ( !task.IsCompleted )
            {
                Thread.Sleep( 50 );
            }

            json = task.IsFaulted || task.IsCanceled ? null : task.Result;

            return json != null;
        }

        /// <summary>
        /// Downloads a JSON document from a public HTTPS URL without following redirects.
        /// </summary>
        /// <param name="url">The URL of the JSON document.</param>
        /// <returns>The document text, or <c>null</c> if the URL or the response was rejected.</returns>
        internal static async Task<string> TryDownloadJsonAsync( string url )
        {
            try
            {
                if ( !Uri.TryCreate( url, UriKind.Absolute, out var uri ) || !await RemoteImageDownloader.IsAllowedUriAsync( uri ) )
                {
                    return null;
                }

                using ( var response = await _httpClient.GetAsync( uri ) )
                {
                    if ( response.StatusCode != HttpStatusCode.OK
                        || !IsJsonMediaType( response.Content.Headers.ContentType?.MediaType ) )
                    {
                        return null;
                    }

                    return await response.Content.ReadAsStringAsync();
                }
            }
            catch ( Exception ex )
            {
                RockLogger.LoggerFactory.CreateLogger( typeof( RemoteMetadataDownloader ).FullName )
                    .LogDebug( ex, "Unable to download remote metadata." );

                return null;
            }
        }

        /// <summary>
        /// Determines whether the media type is <c>application/json</c> or a <c>+json</c> type.
        /// </summary>
        /// <param name="mediaType">The media type from the response.</param>
        /// <returns><c>true</c> if the media type describes JSON; otherwise <c>false</c>.</returns>
        private static bool IsJsonMediaType( string mediaType )
        {
            if ( mediaType == null )
            {
                return false;
            }

            return mediaType.Equals( "application/json", StringComparison.OrdinalIgnoreCase )
                || mediaType.EndsWith( "+json", StringComparison.OrdinalIgnoreCase );
        }
    }
}
