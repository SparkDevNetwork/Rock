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
using System.Data;
using System.Linq;

#if NET
using Microsoft.EntityFrameworkCore;
#endif
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;

using ConnectionState = System.Data.ConnectionState;
using SqlParameter = System.Data.SqlClient.SqlParameter;

namespace Rock.Tests.Integration.Data;

/// <summary>
/// Tests for running raw SQL with Database.SqlQuery. EF6 has this method and
/// Rock adds it to EF Core, so the same tests run on both to prove that the
/// two behave the same.
/// </summary>
[TestClass]
public class SqlQueryTests : DatabaseTestsBase
{
    [TestMethod]
    public void SqlQuery_WithEnumColumns_ReadsEnumValues()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var rows = rockContext.Database.SqlQuery<EnumRow>( @"
SELECT 2 AS [Required], 1 AS [Optional]
UNION ALL
SELECT 1, NULL" ).ToList();

        Assert.AreEqual( SampleValue.Two, rows[0].Required );
        Assert.AreEqual( SampleValue.One, rows[0].Optional );
        Assert.AreEqual( SampleValue.One, rows[1].Required );
        Assert.IsNull( rows[1].Optional );
    }

    [TestMethod]
    public void SqlQuery_WithInheritedProperties_ReadsEveryProperty()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var row = rockContext.Database.SqlQuery<DerivedRow>( "SELECT 42 AS [Id], 'Ted' AS [Name]" ).Single();

        Assert.AreEqual( 42, row.Id );
        Assert.AreEqual( "Ted", row.Name );
    }

    [TestMethod]
    public void SqlQuery_WithDifferentColumnCase_ReadsColumn()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var row = rockContext.Database.SqlQuery<DerivedRow>( "SELECT 42 AS [id], 'Ted' AS [NAME]" ).Single();

        Assert.AreEqual( 42, row.Id );
        Assert.AreEqual( "Ted", row.Name );
    }

    [TestMethod]
    public void SqlQuery_WithMissingColumn_LeavesPropertyNull()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var row = rockContext.Database.SqlQuery<DerivedRow>( "SELECT 42 AS [Id]" ).Single();

        Assert.AreEqual( 42, row.Id );
        Assert.IsNull( row.Name );
    }

    [TestMethod]
    public void SqlQuery_WithPlaceholders_SendsValuesAsParameters()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var row = rockContext.Database.SqlQuery<DerivedRow>( "SELECT {1} AS [Id], {0} AS [Name]", "O'Neil", 42 ).Single();

        Assert.AreEqual( 42, row.Id );
        Assert.AreEqual( "O'Neil", row.Name );
    }

    [TestMethod]
    public void SqlQuery_WithNullPlaceholder_SendsDatabaseNull()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var value = rockContext.Database.SqlQuery<int>( "SELECT CASE WHEN {0} IS NULL THEN 1 ELSE 0 END", new object[] { null } ).Single();

        Assert.AreEqual( 1, value );
    }

    [TestMethod]
    public void SqlQuery_WithNamedParameter_LeavesBracesAlone()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var value = rockContext.Database.SqlQuery<string>( "SELECT '{\"Name\":\"' + @Name + '\"}'", new SqlParameter( "@Name", "Ted" ) ).Single();

        Assert.AreEqual( "{\"Name\":\"Ted\"}", value );
    }

    [TestMethod]
    public void SqlQuery_AfterEnumerating_ClosesConnection()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        rockContext.Database.SqlQuery<int>( "SELECT 1 UNION ALL SELECT 2" ).ToList();
        Assert.AreEqual( ConnectionState.Closed, GetConnectionState( rockContext ), "Reading every row must close the connection." );

        rockContext.Database.SqlQuery<int>( "SELECT 1 UNION ALL SELECT 2" ).First();
        Assert.AreEqual( ConnectionState.Closed, GetConnectionState( rockContext ), "Reading only the first row must close the connection." );
    }

    [TestMethod]
    public void SqlQuery_ThatFails_ClosesConnection()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var hasFailed = false;

        try
        {
            rockContext.Database.SqlQuery<int>( "SELECT [Missing] FROM [Person]" ).ToList();
        }
        catch
        {
            // The type of exception is different on each platform.
            hasFailed = true;
        }

        Assert.IsTrue( hasFailed );
        Assert.AreEqual( ConnectionState.Closed, GetConnectionState( rockContext ) );
    }

    [TestMethod]
    public void SqlQuery_InTransaction_KeepsTransactionOpen()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        using var transaction = rockContext.Database.BeginTransaction();

        rockContext.Database.ExecuteSqlCommand( "CREATE TABLE [#SqlQueryTest] ( [Id] INT )" );
        rockContext.Database.ExecuteSqlCommand( "INSERT INTO [#SqlQueryTest] VALUES ( 42 )" );

        Assert.AreEqual( 42, rockContext.Database.SqlQuery<int>( "SELECT [Id] FROM [#SqlQueryTest]" ).First() );
        Assert.AreEqual( 42, rockContext.Database.SqlQuery<int>( "SELECT [Id] FROM [#SqlQueryTest]" ).First(), "The first query must not close the connection that the transaction uses." );

        transaction.Rollback();
    }

    [TestMethod]
    public void FinancialAccountGetTree_ReturnsSameAccountsAsLinq()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var service = new FinancialAccountService( rockContext );

        var expected = service.Queryable()
            .Select( a => new { a.Id, a.Guid, a.Name, a.CreatedDateTime } )
            .ToList()
            .OrderBy( a => a.Id )
            .ToList();

        var actual = service.GetTree()
            .Select( a => new { a.Id, a.Guid, a.Name, a.CreatedDateTime } )
            .OrderBy( a => a.Id )
            .ToList();

        Assert.AreNotEqual( 0, expected.Count );
        CollectionAssert.AreEqual( expected, actual );
    }

    /// <summary>
    /// Gets whether the context's connection is open.
    /// </summary>
    /// <param name="rockContext">The context.</param>
    /// <returns>The state of the connection.</returns>
    private static ConnectionState GetConnectionState( RockContext rockContext )
    {
#if NET
        return rockContext.Database.GetDbConnection().State;
#else
        return rockContext.Database.Connection.State;
#endif
    }

    private enum SampleValue
    {
        One = 1,

        Two = 2
    }

    private class EnumRow
    {
        public SampleValue Required { get; set; }

        public SampleValue? Optional { get; set; }
    }

    private class BaseRow
    {
        public int Id { get; set; }
    }

    private class DerivedRow : BaseRow
    {
        public string Name { get; set; }
    }
}
