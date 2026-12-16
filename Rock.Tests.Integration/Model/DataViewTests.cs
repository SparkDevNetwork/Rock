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
using Rock.Enums.Reporting;
#endif
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Model;

/// <summary>
/// Integration tests for the query built by <see cref="DataView"/>.
/// </summary>
[TestClass]
public class DataViewTests : DatabaseTestsBase
{
    /// <summary>
    /// A person data view only returns deceased people when it is set to
    /// include them, with or without query arguments.
    /// </summary>
    /// <param name="isDeceasedIncluded">The value of the data view's include deceased setting.</param>
    [TestMethod]
    [IsolatedTestDatabase]
    [DataRow( false )]
    [DataRow( true )]
    public void GetQuery_ForPersonDataView_RespectsIncludeDeceased( bool isDeceasedIncluded )
    {
        var deceasedPersonId = MarkOnePersonDeceased();
        var dataViewId = AddPersonDataView( isDeceasedIncluded );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var dataView = new DataViewService( rockContext ).Get( dataViewId );
            var people = dataView.GetQuery() as IQueryable<Person>;
            var peopleWithArgs = dataView.GetQuery( new DataViewGetQueryArgs { DbContext = rockContext } ) as IQueryable<Person>;

            Assert.IsNotNull( people, "The query must be usable as a person query." );
            Assert.IsNotNull( peopleWithArgs, "The query must be usable as a person query." );
            Assert.IsTrue( people.Any( p => p.Id != deceasedPersonId ), "Living people must be returned." );
            Assert.AreEqual( isDeceasedIncluded, people.Any( p => p.Id == deceasedPersonId ) );
            Assert.AreEqual( isDeceasedIncluded, peopleWithArgs.Any( p => p.Id == deceasedPersonId ) );
        }
    }

    /// <summary>
    /// Marks one person as deceased.
    /// </summary>
    /// <returns>The identifier of the person.</returns>
    private static int MarkOnePersonDeceased()
    {
        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var person = new PersonService( rockContext ).Queryable()
                .Where( p => !p.IsSystem )
                .OrderBy( p => p.Id )
                .First();

            // The save hook sets IsDeceased from the record status and reason.
            person.RecordStatusValueId = DefinedValueCache.GetId( SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE.AsGuid() );
            person.RecordStatusReasonValueId = DefinedValueCache.GetId( SystemGuid.DefinedValue.PERSON_RECORD_STATUS_REASON_DECEASED.AsGuid() );
            rockContext.SaveChanges();

            return person.Id;
        }
    }

    /// <summary>
    /// Adds a data view of every person.
    /// </summary>
    /// <param name="isDeceasedIncluded">Whether the data view includes deceased people.</param>
    /// <returns>The identifier of the data view.</returns>
    private static int AddPersonDataView( bool isDeceasedIncluded )
    {
        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var filter = new DataViewFilter { ExpressionType = FilterExpressionType.GroupAll };

            new DataViewFilterService( rockContext ).Add( filter );
            rockContext.SaveChanges();

            var dataView = new DataView
            {
                Name = "Test People",
                EntityTypeId = EntityTypeCache.GetId<Person>(),
                IncludeDeceased = isDeceasedIncluded,
                DataViewFilterId = filter.Id
            };

            new DataViewService( rockContext ).Add( dataView );
            rockContext.SaveChanges();

            return dataView.Id;
        }
    }
}
