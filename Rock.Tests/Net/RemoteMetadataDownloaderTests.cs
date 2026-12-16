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
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Net;

namespace Rock.Tests.Net
{
    /// <summary>
    /// Unit tests for the <see cref="RemoteMetadataDownloader"/> class. Every
    /// URL here is rejected before a request is sent, so no network access
    /// is needed.
    /// </summary>
    [TestClass]
    public class RemoteMetadataDownloaderTests
    {
        [TestMethod]
        [DataRow( null )]
        [DataRow( "" )]
        [DataRow( "not a url" )]
        [DataRow( "/relative/client.json" )]
        [DataRow( "http://example.com/client.json" )]
        [DataRow( "https://example.com:8443/client.json" )]
        [DataRow( "https://user:pass@example.com/client.json" )]
        [DataRow( "https://127.0.0.1/client.json" )]
        [DataRow( "https://localhost/client.json" )]
        [DataRow( "https://10.0.0.1/client.json" )]
        [DataRow( "https://192.168.1.1/client.json" )]
        [DataRow( "https://169.254.169.254/latest/meta-data/" )]
        [DataRow( "https://[::1]/client.json" )]
        [DataRow( "https://[fe80::1]/client.json" )]
        [DataRow( "https://[64:ff9b::a9fe:a9fe]/client.json" )]
        public void TryDownloadJson_WithDisallowedUrl_ReturnsFalse( string url )
        {
            var result = RemoteMetadataDownloader.TryDownloadJson( url, out var json );

            Assert.IsFalse( result );
            Assert.IsNull( json );
        }
    }
}
