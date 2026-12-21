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
using System.Linq;

using AspNet.Security.OpenIdConnect.Primitives;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Model;
using Rock.Oidc.Authorization;

namespace Rock.Tests.Integration.Security
{
    /// <summary>
    /// Tests that a choice on the Authorize page counts for one person and one
    /// request only.
    /// </summary>
    [TestClass]
    public class AuthorizationPageTokenTests
    {
        private static readonly UserLogin Ted = new UserLogin { Id = 42 };

        [TestMethod]
        public void IsValid_AcceptsThePageItWasMadeFor()
        {
            var pageToken = new AuthorizationPageToken( CreateRequest(), Ted );

            // The address of the choice carries the choice as well.
            var request = CreateRequest();
            request.SetParameter( "action", "approve" );
            request.SetParameter( "token", pageToken.Token );

            Assert.IsTrue( AuthorizationPageToken.IsValid( pageToken.Token, pageToken.CookieValue, request, Ted ) );
        }

        [TestMethod]
        public void IsValid_RefusesAnotherPersonTokenOrMissingProof()
        {
            var pageToken = new AuthorizationPageToken( CreateRequest(), Ted );
            var other = new AuthorizationPageToken( CreateRequest(), Ted );

            Assert.IsFalse( AuthorizationPageToken.IsValid( pageToken.Token, pageToken.CookieValue, CreateRequest(), new UserLogin { Id = 43 } ) );
            Assert.IsFalse( AuthorizationPageToken.IsValid( pageToken.Token, other.CookieValue, CreateRequest(), Ted ) );
            Assert.IsFalse( AuthorizationPageToken.IsValid( pageToken.Token, null, CreateRequest(), Ted ) );
            Assert.IsFalse( AuthorizationPageToken.IsValid( pageToken.Token, "not a proof", CreateRequest(), Ted ) );
            Assert.IsFalse( AuthorizationPageToken.IsValid( null, pageToken.CookieValue, CreateRequest(), Ted ) );
            Assert.AreNotEqual( pageToken.CookieName, other.CookieName );
        }

        [TestMethod]
        [DataRow( "client_id", "app-2" )]
        [DataRow( "scope", "profile mcp:invoke" )]
        [DataRow( "redirect_uri", "https://app.example/other" )]
        [DataRow( "code_challenge", "other" )]
        [DataRow( "state", "other" )]
        [DataRow( "resource", "https://rock.example/api/v2/mcp/two" )]
        [DataRow( "Resource", "https://rock.example/api/v2/mcp/two" )]
        public void IsValid_RefusesAChangedRequest( string name, string value )
        {
            var pageToken = new AuthorizationPageToken( CreateRequest(), Ted );
            var request = CreateRequest();
            request.SetParameter( name, value );

            Assert.IsFalse( AuthorizationPageToken.IsValid( pageToken.Token, pageToken.CookieValue, request, Ted ) );
        }

        [TestMethod]
        public void IsValid_SeesASecondResource()
        {
            var pageToken = new AuthorizationPageToken( CreateRequest(), Ted );
            var request = CreateRequest();
            request.Resources = new[] { "https://rock.example/api/v2/mcp/one", "https://rock.example/api/v2/mcp/two" };

            Assert.IsFalse( AuthorizationPageToken.IsValid( pageToken.Token, pageToken.CookieValue, request, Ted ) );

            var both = new AuthorizationPageToken( request, Ted );
            Assert.IsTrue( AuthorizationPageToken.IsValid( both.Token, both.CookieValue, request, Ted ) );
            Assert.IsFalse( AuthorizationPageToken.IsValid( both.Token, both.CookieValue, CreateRequest(), Ted ) );
        }

        [TestMethod]
        public void GetChoiceUrl_ReplacesAnEarlierChoice()
        {
            var pageToken = new AuthorizationPageToken( CreateRequest(), Ted );

            Assert.AreEqual(
                $"/Auth/Authorize?client_id=app-1&resource=a%26b&resource=c&action=approve&token={pageToken.Token}",
                pageToken.GetChoiceUrl( "/Auth/Authorize?client_id=app-1&action=approve&resource=a%26b&%74oken=old&resource=c&Action=deny", "approve" ) );
        }

        [TestMethod]
        public void GetExcessCookieNames_KeepsAFewPagesWaiting()
        {
            var names = Enumerable.Range( 0, 10 ).Select( n => AuthorizationPageToken.GetCookieName( n.ToString() ) ).ToList();

            Assert.AreEqual( 0, AuthorizationPageToken.GetExcessCookieNames( names.Take( 9 ).Append( ".ROCK" ) ).Count );
            CollectionAssert.AreEquivalent( names, AuthorizationPageToken.GetExcessCookieNames( names.Append( ".ROCK" ) ) );
        }

        private static OpenIdConnectRequest CreateRequest()
        {
            return new OpenIdConnectRequest
            {
                ClientId = "app-1",
                Scope = "mcp:invoke",
                RedirectUri = "https://app.example/back",
                CodeChallenge = "challenge",
                State = "state",
                Resources = new[] { "https://rock.example/api/v2/mcp/one" }
            };
        }
    }
}
