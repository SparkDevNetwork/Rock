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
#if NET
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.Internal;

namespace Rock.Tests.Shared.TestFramework
{
    /*
        11/17/26 - CLAUDE

        In EF6, Include() and AsNoTracking() are virtual methods on DbSet, so
        the mocked sets set them up with Moq. In EF Core they are extension
        methods, which Moq cannot set up. They only add to the query when its
        provider is an EntityQueryProvider; otherwise they hand back the
        source unchanged, which would lose the fresh copies the EF6 mocks
        return from AsNoTracking(). This provider derives from
        EntityQueryProvider so those extension methods add their calls to the
        query, then runs every query in memory after rewriting it: EF-only
        calls such as Include are removed, and AsNoTracking becomes a step that
        returns a shallow copy of each item, like the EF6 mocks.

        Reason: Keep the EF6 mock behavior for Include and AsNoTracking on EF Core.
    */
#pragma warning disable EF1001 // EntityQueryProvider is an EF Core internal API.

    /// <summary>
    /// A query provider for mocked <see cref="DbSet{TEntity}"/> instances that
    /// runs queries in memory against a source queryable and understands the
    /// EF Core query extension methods.
    /// </summary>
    internal class MockEntityQueryProvider : EntityQueryProvider
    {
        /// <summary>
        /// The protected <see cref="object.MemberwiseClone"/> method, used to
        /// make the fresh copies returned by <c>AsNoTracking()</c>.
        /// </summary>
        private static readonly MethodInfo _memberwiseCloneMethod = typeof( object )
            .GetMethod( "MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic );

        /// <summary>
        /// The generic method that makes the no-tracking copies.
        /// </summary>
        private static readonly MethodInfo _copyItemsMethod = typeof( MockEntityQueryProvider )
            .GetMethod( nameof( CopyItems ), BindingFlags.Static | BindingFlags.NonPublic );

        /// <summary>
        /// The in-memory provider that actually runs the queries.
        /// </summary>
        private readonly IQueryProvider _innerProvider;

        /// <summary>
        /// Initializes a new instance of the <see cref="MockEntityQueryProvider"/> class.
        /// </summary>
        /// <param name="innerProvider">The in-memory provider that runs the rewritten queries.</param>
        public MockEntityQueryProvider( IQueryProvider innerProvider )
            : base( null )
        {
            _innerProvider = innerProvider;
        }

        /// <inheritdoc/>
        public override IQueryable CreateQuery( Expression expression )
        {
            var elementType = expression.Type.GetGenericArguments().FirstOrDefault()
                ?? throw new ArgumentException( "The expression is not a generic sequence.", nameof( expression ) );

            return ( IQueryable ) Activator.CreateInstance( typeof( MockEntityQueryable<> ).MakeGenericType( elementType ), this, expression );
        }

        /// <inheritdoc/>
        public override IQueryable<TElement> CreateQuery<TElement>( Expression expression )
        {
            return new MockEntityQueryable<TElement>( this, expression );
        }

        /// <inheritdoc/>
        public override object Execute( Expression expression )
        {
            return _innerProvider.Execute( Rewrite( expression ) );
        }

        /// <inheritdoc/>
        public override TResult Execute<TResult>( Expression expression )
        {
            return _innerProvider.Execute<TResult>( Rewrite( expression ) );
        }

        /// <inheritdoc/>
        public override TResult ExecuteAsync<TResult>( Expression expression, CancellationToken cancellationToken = default )
        {
            throw new NotSupportedException( "Async queries are not supported by the mocked DbSet." );
        }

        /// <summary>
        /// Enumerates a query by running its rewritten form in memory.
        /// </summary>
        /// <typeparam name="TElement">The element type.</typeparam>
        /// <param name="expression">The query expression.</param>
        /// <returns>The enumerator over the results.</returns>
        internal IEnumerator<TElement> GetEnumerator<TElement>( Expression expression )
        {
            return _innerProvider.CreateQuery<TElement>( Rewrite( expression ) ).GetEnumerator();
        }

        /// <summary>
        /// Rewrites a query so the in-memory provider can run it.
        /// </summary>
        /// <param name="expression">The query expression.</param>
        /// <returns>The rewritten expression.</returns>
        private static Expression Rewrite( Expression expression )
        {
            return new EntityFrameworkCallRewriter().Visit( expression );
        }

        /// <summary>
        /// Returns a shallow copy of each item, like the fresh instances EF
        /// materializes for an <c>AsNoTracking()</c> query.
        /// </summary>
        /// <typeparam name="T">The element type.</typeparam>
        /// <param name="source">The items to copy.</param>
        /// <returns>The copies.</returns>
        private static IEnumerable<T> CopyItems<T>( IEnumerable<T> source )
        {
            return source.Select( item => item == null ? item : ( T ) _memberwiseCloneMethod.Invoke( item, null ) );
        }

        /// <summary>
        /// Replaces the calls to <see cref="EntityFrameworkQueryableExtensions"/>
        /// methods with what they mean for an in-memory query.
        /// </summary>
        private class EntityFrameworkCallRewriter : ExpressionVisitor
        {
            /// <inheritdoc/>
            protected override Expression VisitMethodCall( MethodCallExpression node )
            {
                if ( node.Method.DeclaringType != typeof( EntityFrameworkQueryableExtensions ) )
                {
                    return base.VisitMethodCall( node );
                }

                var source = Visit( node.Arguments[0] );

                if ( node.Method.Name == nameof( EntityFrameworkQueryableExtensions.AsNoTracking )
                    || node.Method.Name == nameof( EntityFrameworkQueryableExtensions.AsNoTrackingWithIdentityResolution ) )
                {
                    var elementType = node.Method.GetGenericArguments()[0];
                    var copies = Expression.Call( _copyItemsMethod.MakeGenericMethod( elementType ), source );

                    return Expression.Call( typeof( Queryable ), nameof( Queryable.AsQueryable ), new[] { elementType }, copies );
                }

                // Include, ThenInclude, AsTracking, TagWith, IgnoreQueryFilters,
                // AsSplitQuery and the like do not change an in-memory result.
                return source;
            }
        }
    }

    /// <summary>
    /// A query whose provider is a <see cref="MockEntityQueryProvider"/>, so
    /// further query operators and EF Core extension methods route back to it.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    internal class MockEntityQueryable<T> : IOrderedQueryable<T>
    {
        /// <summary>
        /// The provider that created this query.
        /// </summary>
        private readonly MockEntityQueryProvider _provider;

        /// <summary>
        /// Initializes a new instance of the <see cref="MockEntityQueryable{T}"/> class.
        /// </summary>
        /// <param name="provider">The provider that created this query.</param>
        /// <param name="expression">The query expression.</param>
        public MockEntityQueryable( MockEntityQueryProvider provider, Expression expression )
        {
            _provider = provider;
            Expression = expression;
        }

        /// <inheritdoc/>
        public Type ElementType => typeof( T );

        /// <inheritdoc/>
        public Expression Expression { get; }

        /// <inheritdoc/>
        public IQueryProvider Provider => _provider;

        /// <inheritdoc/>
        public IEnumerator<T> GetEnumerator()
        {
            return _provider.GetEnumerator<T>( Expression );
        }

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

#pragma warning restore EF1001
}
#endif
