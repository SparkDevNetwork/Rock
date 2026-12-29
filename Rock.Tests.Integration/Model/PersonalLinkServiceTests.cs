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
using System.Data.Entity;
using System.Linq;
using System.Threading;

#if NET
using Microsoft.EntityFrameworkCore;
#endif
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Model;

/// <summary>
/// Integration tests for the modification hash of <see cref="PersonalLinkService"/>.
/// The browser keeps a copy of a person's links and only loads them again when
/// this hash changes, so these run the real query that finds the last change.
/// </summary>
[TestClass]
public class PersonalLinkServiceTests : DatabaseTestsBase
{
    /// <summary>
    /// The hash changes when the person adds or edits a link, stays the same
    /// when nothing changed, and is not affected by another person's links.
    /// </summary>
    [TestMethod]
    [IsolatedTestDatabase]
    public void GetPersonalLinksModificationHash_ChangesOnlyWhenThePersonsLinksChange()
    {
        var (person, otherPerson) = GetTwoPeople();

        var emptyHash = PersonalLinkService.GetPersonalLinksModificationHash( person );
        var otherPersonHash = PersonalLinkService.GetPersonalLinksModificationHash( otherPerson );

        var linkId = AddPersonalLink( person.PrimaryAliasId.Value );
        var addedHash = PersonalLinkService.GetPersonalLinksModificationHash( person );

        Assert.AreNotEqual( emptyHash, addedHash, "Adding a link must change the hash." );
        Assert.AreEqual( addedHash, PersonalLinkService.GetPersonalLinksModificationHash( person ), "The hash must stay the same when nothing changed." );

        // The modified date is stored to about 3 milliseconds.
        Thread.Sleep( 50 );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            new PersonalLinkService( rockContext ).Get( linkId ).Name = "Renamed Link";
            rockContext.SaveChanges();
        }

        Assert.AreNotEqual( addedHash, PersonalLinkService.GetPersonalLinksModificationHash( person ), "Editing a link must change the hash." );
        Assert.AreEqual( otherPersonHash, PersonalLinkService.GetPersonalLinksModificationHash( otherPerson ), "Another person's links must not change the hash." );
    }

    /// <summary>
    /// Gets two people who have no personal links.
    /// </summary>
    /// <returns>The two people, with their aliases loaded.</returns>
    private static (Person Person, Person OtherPerson) GetTwoPeople()
    {
        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var linkPersonIds = new PersonalLinkService( rockContext ).Queryable()
                .Where( l => l.PersonAliasId.HasValue )
                .Select( l => l.PersonAlias.PersonId );

            var people = new PersonService( rockContext ).Queryable()
                .Include( p => p.Aliases )
                .Where( p => p.Aliases.Any() && !linkPersonIds.Contains( p.Id ) )
                .OrderBy( p => p.Id )
                .Take( 2 )
                .ToList();

            return (people[0], people[1]);
        }
    }

    /// <summary>
    /// Adds a private section with one link for a person.
    /// </summary>
    /// <param name="personAliasId">The person alias that owns the link.</param>
    /// <returns>The identifier of the link.</returns>
    private static int AddPersonalLink( int personAliasId )
    {
        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var section = new PersonalLinkSection
            {
                Name = "Test Section",
                PersonAliasId = personAliasId
            };

            new PersonalLinkSectionService( rockContext ).Add( section );
            rockContext.SaveChanges();

            var link = new PersonalLink
            {
                Name = "Test Link",
                Url = "/page/1",
                PersonAliasId = personAliasId,
                SectionId = section.Id
            };

            new PersonalLinkService( rockContext ).Add( link );
            rockContext.SaveChanges();

            return link.Id;
        }
    }
}
