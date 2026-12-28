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
using System.Linq;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using Rock.Configuration;
using Rock.Data;

#if NET
using Microsoft.EntityFrameworkCore;
#else
using System.Data.Entity;
using System.Data.Entity.Core.Metadata.Edm;
using System.Data.Entity.Core.Objects;
using System.Data.Entity.Infrastructure;
#endif

namespace Rock.SchemaCheck;

/// <summary>
/// Runs a real query for every entity type and navigation in the EF model.
/// The mapping check proves the columns line up with the database. This
/// proves that EF can translate the queries and load the rows.
/// </summary>
internal static class QueryChecker
{
    /// <summary>
    /// The check name used by the findings and the allow list. It differs by
    /// framework because a query can fail on only one of them. With a shared
    /// name, allowing that failure would leave a stale entry on the other.
    /// </summary>
#if NET
    public const string QueriesCheck = "queries-efcore";
#else
    public const string QueriesCheck = "queries-ef6";
#endif

    /// <summary>
    /// The most rows loaded by a query that includes a navigation.
    /// </summary>
    private const int NavigationRowLimit = 10;

    /// <summary>
    /// The generic method that checks one entity type.
    /// </summary>
    private static readonly MethodInfo _checkEntityMethod = typeof( QueryChecker )
        .GetMethod( nameof( CheckEntity ), BindingFlags.NonPublic | BindingFlags.Static );

    /// <summary>
    /// Loads rows of every entity type, and of every navigation of those
    /// entity types. Every query is read-only and uses its own context, so
    /// one failure cannot affect another.
    /// </summary>
    /// <param name="connectionString">The connection string of the database to query.</param>
    /// <param name="rowLimit">The most rows to load of each entity type.</param>
    /// <param name="entityFilter">Text the entity name must contain, or <c>null</c> to check every entity type.</param>
    /// <returns>A failing finding for each failed query, and an informational one for each entity type that has no rows.</returns>
    public static QueryCheckResult Check( string connectionString, int rowLimit, string entityFilter )
    {
#if NETFRAMEWORK
        // Without this, the first query could create or migrate the database.
        Database.SetInitializer<RockContext>( null );
#endif

        InitializeRockApp( connectionString );

        var result = new QueryCheckResult();
        var targets = GetTargets( connectionString )
            .Where( t => entityFilter == null || t.Name.IndexOf( entityFilter, StringComparison.OrdinalIgnoreCase ) >= 0 )
            .OrderBy( t => t.Name, StringComparer.OrdinalIgnoreCase );

        foreach ( var target in targets )
        {
            _checkEntityMethod.MakeGenericMethod( target.ClrType )
                .Invoke( null, new object[] { connectionString, target, rowLimit, result } );
        }

        return result;
    }

    /// <summary>
    /// Sets up the smallest <see cref="RockApp"/> that loading entities needs.
    /// </summary>
    /// <param name="connectionString">The connection string of the database to query.</param>
    private static void InitializeRockApp( string connectionString )
    {
        /*
            12/28/26 - CLAUDE

            Some property setters use the cache while an entity loads. For example,
            BinaryFile.StorageEntityTypeId looks up the storage provider. The cache
            reads the database through RockApp.Current, so without this those
            entities fail to load here even though they load in Rock.

            Reason: Loading some entities uses the cache, which needs a RockApp.
        */
        var services = new ServiceCollection();

        services.AddSingleton<IRockContextFactory>( new ConnectionStringContextFactory( connectionString ) );

        RockApp.Current = new RockApp( services.BuildServiceProvider() );
    }

    /// <summary>
    /// Lists the entity types to query and the navigations each one declares.
    /// The join table of a many-to-many relationship has no entity type of
    /// its own, but the navigations that use it are queried.
    /// </summary>
    /// <param name="connectionString">A connection string EF can use to build the model.</param>
    /// <returns>The entity types to query.</returns>
    private static List<QueryTarget> GetTargets( string connectionString )
    {
        using var rockContext = new RockContext( connectionString );

#if NET
        return rockContext.Model.GetEntityTypes()
            .Where( e => !e.HasSharedClrType && !e.IsOwned() )
            .Select( e => new QueryTarget( e.ClrType, e.GetDeclaredNavigations().Select( n => n.Name )
                .Concat( e.GetDeclaredSkipNavigations().Select( n => n.Name ) ) ) )
            .ToList();
#else
        // The object model (OSpace) links each entity type to its CLR type.
        var workspace = ( ( IObjectContextAdapter ) rockContext ).ObjectContext.MetadataWorkspace;
        workspace.LoadFromAssembly( typeof( RockContext ).Assembly );

        var objectItems = ( ObjectItemCollection ) workspace.GetItemCollection( DataSpace.OSpace );

        return objectItems.GetItems<EntityType>()
            .Select( e => new QueryTarget( objectItems.GetClrType( e ), e.NavigationProperties
                .Where( n => n.DeclaringType == e )
                .Select( n => n.Name ) ) )
            .ToList();
#endif
    }

    /// <summary>
    /// Loads rows of one entity type, then includes each of its navigations
    /// on a few rows.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="connectionString">The connection string of the database to query.</param>
    /// <param name="target">The entity type to query.</param>
    /// <param name="rowLimit">The most rows to load of the entity type.</param>
    /// <param name="result">The result to add the queries to.</param>
    private static void CheckEntity<T>( string connectionString, QueryTarget target, int rowLimit, QueryCheckResult result )
        where T : class
    {
        var rowCount = RunQuery( target.Name, result, () =>
        {
            using var rockContext = new RockContext( connectionString );

            return rockContext.Set<T>().AsNoTracking().Take( rowLimit ).ToList().Count;
        } );

        if ( rowCount == 0 )
        {
            result.Findings.Add( SchemaFinding.Informational( QueriesCheck, "NoRows", target.Name, "There are no rows, so only the SQL was checked." ) );
        }

        foreach ( var navigation in target.Navigations )
        {
            RunQuery( $"{target.Name}.{navigation}", result, () =>
            {
                using var rockContext = new RockContext( connectionString );

                return rockContext.Set<T>().AsNoTracking().Include( navigation ).Take( NavigationRowLimit ).ToList().Count;
            } );
        }
    }

    /// <summary>
    /// Runs one query and adds a finding if it fails.
    /// </summary>
    /// <param name="name">The name of what is queried, such as <c>Group.Members</c>.</param>
    /// <param name="result">The result to add the query to.</param>
    /// <param name="query">The query, which returns the number of rows it loaded.</param>
    /// <returns>The number of rows loaded, or <c>null</c> if the query failed.</returns>
    private static int? RunQuery( string name, QueryCheckResult result, Func<int> query )
    {
        result.QueryCount++;

        try
        {
            return query();
        }
        catch ( Exception ex )
        {
            // The innermost exception is where EF or SQL Server says what went
            // wrong. Findings are printed on one line each.
            var cause = ex.GetBaseException();
            var message = string.Join( " ", cause.Message.Split( new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries ) );

            result.Findings.Add( SchemaFinding.Failure( QueriesCheck, "QueryFailed", name, $"{cause.GetType().Name}: {message}" ) );

            return null;
        }
    }

    /// <summary>
    /// One entity type to query.
    /// </summary>
    private class QueryTarget
    {
        /// <summary>
        /// The CLR type of the entity.
        /// </summary>
        public Type ClrType { get; }

        /// <summary>
        /// The name used in the findings. It is the same on both frameworks
        /// so that their output can be compared.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The names of the navigations the entity type declares.
        /// </summary>
        public List<string> Navigations { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="QueryTarget"/> class.
        /// </summary>
        /// <param name="clrType">The CLR type of the entity.</param>
        /// <param name="navigations">The names of the navigations the entity type declares.</param>
        public QueryTarget( Type clrType, IEnumerable<string> navigations )
        {
            ClrType = clrType;
            Name = clrType.DeclaringType != null ? $"{clrType.DeclaringType.Name}.{clrType.Name}" : clrType.Name;
            Navigations = navigations.OrderBy( n => n, StringComparer.OrdinalIgnoreCase ).ToList();
        }
    }

    /// <summary>
    /// Creates contexts for one connection string.
    /// </summary>
    private class ConnectionStringContextFactory : IRockContextFactory
    {
        private readonly string _connectionString;

        /// <summary>
        /// Initializes a new instance of the <see cref="ConnectionStringContextFactory"/> class.
        /// </summary>
        /// <param name="connectionString">The connection string the contexts use.</param>
        public ConnectionStringContextFactory( string connectionString )
        {
            _connectionString = connectionString;
        }

        /// <inheritdoc/>
        public RockContext CreateRockContext()
        {
            return new RockContext( _connectionString );
        }
    }
}

/// <summary>
/// The result of <see cref="QueryChecker"/>.
/// </summary>
internal class QueryCheckResult
{
    /// <summary>
    /// The number of queries that ran.
    /// </summary>
    public int QueryCount { get; set; }

    /// <summary>
    /// The failed queries and the entity types that have no rows.
    /// </summary>
    public List<SchemaFinding> Findings { get; } = new List<SchemaFinding>();
}
