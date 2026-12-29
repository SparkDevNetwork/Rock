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
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
#if NET
using Rock.Enums.Crm;
#endif
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web;

namespace Rock.Tests.Integration.Model;

/// <summary>
/// Integration tests for <see cref="Person"/>.
/// </summary>
[TestClass]
public class PersonTests : DatabaseTestsBase
{
    /// <summary>
    /// When a communication page is given, the email link goes to that page
    /// with the person in the query string.
    /// </summary>
    [TestMethod]
    public void GetEmailTag_WithCommunicationPage_LinksToThePage()
    {
        int pageId;

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            pageId = new PageService( rockContext ).Queryable()
                .Where( p => !p.PageRoutes.Any() )
                .OrderBy( p => p.Id )
                .Select( p => p.Id )
                .First();
        }

        var person = new Person
        {
            Id = 42,
            Email = "ted@rocksolidchurchdemo.com",
            IsEmailActive = true,
            EmailPreference = EmailPreference.EmailAllowed
        };

        var tag = person.GetEmailTag( "/", new PageReference( pageId ), "text-link" );

        Assert.Contains( $"href='/page/{pageId}?person=42'", tag );
    }
}
