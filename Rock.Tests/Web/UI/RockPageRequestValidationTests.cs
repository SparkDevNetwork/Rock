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
#if REVIEW_NETFRAMEWORK
using System.Web;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Web.UI;

namespace Rock.Tests.Web.UI;

/// <summary>
/// Tests for the request validation that <see cref="RockPage"/> runs before it
/// processes a page.
/// </summary>
[TestClass]
public class RockPageRequestValidationTests
{
    /// <summary>
    /// Markup in a query string value is rejected.
    /// </summary>
    [TestMethod]
    [DataRow( "test=%3Cscript%3E" )]
    [DataRow( "first=ok&test=%3Cscript%3E" )]
    [DataRow( "%3Cscript%3E" )]
    public void ValidateRequestInput_QueryStringWithMarkup_Throws( string queryString )
    {
        Assert.ThrowsExactly<HttpRequestValidationException>( () => RockPage.ValidateRequestInput( BuildRequest( queryString ) ) );
    }

    /// <summary>
    /// Markup in a cookie is rejected.
    /// </summary>
    [TestMethod]
    public void ValidateRequestInput_CookieWithMarkup_Throws()
    {
        var request = BuildRequest( string.Empty, "<script>" );

        Assert.ThrowsExactly<HttpRequestValidationException>( () => RockPage.ValidateRequestInput( request ) );
    }

    /// <summary>
    /// Ordinary values are accepted.
    /// </summary>
    [TestMethod]
    public void ValidateRequestInput_PlainValues_DoesNotThrow()
    {
        var request = BuildRequest( "PersonId=5&Name=Ted+%26+Cindy", "value" );

        RockPage.ValidateRequestInput( request );
    }

    /// <summary>
    /// Builds a request with validation enabled, the way ASP.NET does at the
    /// start of every request.
    /// </summary>
    private static HttpRequest BuildRequest( string queryString, string cookieValue = "value" )
    {
        var request = new HttpRequest( string.Empty, "http://localhost/page/12", queryString );

        // Add the cookie first, because values are validated the first time
        // the collection is read after validation is enabled.
        request.Cookies.Add( new HttpCookie( "test", cookieValue ) );
        request.ValidateInput();

        return request;
    }
}
#endif
