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
using System.Linq.Dynamic.Core;
using System.Linq.Expressions;

using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Core.EntitySearch
{
    /// <summary>
    /// Expression visitor that handles translating our custom Entity Search
    /// methods into ones that SQL will be able to parse.
    /// </summary>
    class CustomExtensionMethodsExpressionVisitor : ExpressionVisitor
    {
        #region Fields

        /// <summary>
        /// The rock context to use when we need to access the database to
        /// get additionald ata.
        /// </summary>
        private readonly RockContext _rockContext;

        /// <summary>
        /// The current person identifier to use when filtering things for
        /// the current person.
        /// </summary>
        private readonly int? _currentPersonId;

        /// <summary>
        /// The person running the search, used to check access to the
        /// data views the query references.
        /// </summary>
        private readonly Person _currentPerson;

        /// <summary>
        /// The data view identifiers found in the system query, which run
        /// without checking whether the current person may view them.
        /// </summary>
        private readonly HashSet<int> _trustedDataViewIds = new HashSet<int>();

        /// <summary>
        /// The cached data view identifier queryables for this query. This
        /// allows us to re-use the same queryable if it is used in different
        /// parts of the Where or Select clauses.
        /// </summary>
        private readonly Dictionary<(Type, int), IQueryable<int>> _dataViewIdQueryables = new Dictionary<(Type, int), IQueryable<int>>();

        /// <summary>
        /// The cached following queryables for this query. This allows us
        /// to re-use the same queryable if it is used in different parts
        /// of the Where or Select clauses.
        /// </summary>
        private readonly Dictionary<Type, IQueryable<int>> _followedIdQueryables = new Dictionary<Type, IQueryable<int>>();

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="CustomExtensionMethodsExpressionVisitor"/> class.
        /// </summary>
        /// <param name="rockContext">The rock context to use when accessing the database.</param>
        /// <param name="currentPerson">The person running the search.</param>
        public CustomExtensionMethodsExpressionVisitor( RockContext rockContext, Person currentPerson )
        {
            _rockContext = rockContext;
            _currentPerson = currentPerson;
            _currentPersonId = currentPerson?.Id;
        }

        #endregion

        #region Methods

        /// <inheritdoc />
        protected override Expression VisitMethodCall( MethodCallExpression node )
        {
            if ( node.Method.Name == nameof( DynamicLinqQueryExtensionMethods.IsInDataView ) )
            {
                return VisitIsInDataView( node );
            }
            else if ( node.Method.Name == nameof( DynamicLinqQueryExtensionMethods.IsFollowed ) )
            {
                return VisitIsFollowed( node );
            }

            return base.VisitMethodCall( node );
        }

        /// <summary>
        /// Visits the method call for <see cref="DynamicLinqQueryExtensionMethods.IsInDataView(IEntity, int)"/>.
        /// </summary>
        /// <param name="node">The method call node.</param>
        /// <returns>The expression to use for this node.</returns>
        private Expression VisitIsInDataView( MethodCallExpression node )
        {
            var entityExpression = node.Arguments[0];
            var dataViewIdExpression = node.Arguments[1];

            if ( !( dataViewIdExpression is ConstantExpression constExpression ) || !( constExpression.Value is int dataViewId ) )
            {
                throw new Exception( $"{nameof( DynamicLinqQueryExtensionMethods.IsInDataView )}() must take a constant integer value." );
            }

            var idQry = GetDataViewIdQueryable( entityExpression.Type, dataViewId );

            // Get the method to be called: idQry.Contains( a.Id )
            var containsMethod = typeof( Queryable ).GetMethods()
                .Where( m => m.Name == nameof( Queryable.Contains ) && m.GetParameters().Length == 2 )
                .Single();
            var containsGenericMethod = containsMethod.MakeGenericMethod( typeof( int ) );

            // Define the parameters for the method call.
            var idQryExpression = Expression.Constant( idQry );
            var entityIdExpression = Expression.Property( entityExpression, "Id" );

            return Expression.Call( containsGenericMethod, idQryExpression, entityIdExpression );
        }

        /// <summary>
        /// Visits the method call for <see cref="DynamicLinqQueryExtensionMethods.IsFollowed(IEntity)"/>.
        /// </summary>
        /// <param name="node">The method call node.</param>
        /// <returns>The expression to use for this node.</returns>
        private Expression VisitIsFollowed( MethodCallExpression node )
        {
            if ( !_currentPersonId.HasValue )
            {
                return Expression.Constant( false );
            }

            var entityExpression = node.Arguments[0];

            var idQry = GetFollowedIdQueryable( entityExpression.Type );

            // Get the method to be called: idQry.Contains( a.Id )
            var containsMethod = typeof( Queryable ).GetMethods()
                .Where( m => m.Name == nameof( Queryable.Contains ) && m.GetParameters().Length == 2 )
                .Single();
            var containsGenericMethod = containsMethod.MakeGenericMethod( typeof( int ) );

            // Define the parameters for the method call.
            var idQryExpression = Expression.Constant( idQry );
            var entityIdExpression = Expression.Property( entityExpression, "Id" );

            return Expression.Call( containsGenericMethod, idQryExpression, entityIdExpression );
        }

        /// <summary>
        /// Marks every data view named by an IsInDataView call in the
        /// expression as trusted, so it runs for people who cannot view it.
        /// </summary>
        /// <param name="expression">The system query expression, before any user refinement is applied.</param>
        public void TrustDataViewsIn( Expression expression )
        {
            new DataViewIdCollector( _trustedDataViewIds ).Visit( expression );
        }

        /// <summary>
        /// Gets the data view identifier queryable. This will use the cache
        /// if possible, otherwise it attempts to hit the database.
        /// </summary>
        /// <param name="entityType">Type of the entity to be checked against the data view.</param>
        /// <param name="dataViewId">The data view identifier.</param>
        /// <returns>A queryable of the Id values in the data view.</returns>
        private IQueryable<int> GetDataViewIdQueryable( Type entityType, int dataViewId )
        {
            if ( _dataViewIdQueryables.TryGetValue( (entityType, dataViewId), out var idQry ) )
            {
                return idQry;
            }

            var dataView = new DataViewService( _rockContext ).Get( dataViewId );

            if ( dataView == null )
            {
                throw new Exception( $"Data view '{dataViewId}' was not found." );
            }

            // A denied data view gets the not found message, and is checked
            // before the type checks, so the response doesn't reveal it exists.
            var isDataViewAllowed = _trustedDataViewIds.Contains( dataViewId )
                || dataView.IsAuthorized( Rock.Security.Authorization.VIEW, _currentPerson );

            if ( !isDataViewAllowed )
            {
                throw new Exception( $"Data view '{dataViewId}' was not found." );
            }

            if ( !dataView.EntityTypeId.HasValue )
            {
                throw new Exception( $"Data view '{dataViewId}' was expected to be for type '{entityType.Name}' but was not specified by the data view." );
            }

            var dataViewEntityType = EntityTypeCache.Get( dataView.EntityTypeId.Value )?.GetEntityType();

            if ( dataViewEntityType != entityType )
            {
                throw new Exception( $"Data view '{dataViewId}' was expected to be for type '{entityType.Name}' but was actually for type '{dataViewEntityType?.Name}'." );
            }

            var qry = dataView.GetQuery( new DataViewGetQueryArgs
            {
                DbContext = _rockContext
            } );

            idQry = qry.Select( a => a.Id );
            _dataViewIdQueryables.Add( (entityType, dataViewId), idQry );

            return idQry;
        }

        /// <summary>
        /// Gets the followed identifier queryable. This will use the cache
        /// if possible, otherwise it attempts to hit the database.
        /// </summary>
        /// <param name="entityType">Type of the followed entity.</param>
        /// <returns>A queryable of the Id values in the followed items for the entity type.</returns>
        private IQueryable<int> GetFollowedIdQueryable( Type entityType )
        {
            if ( _followedIdQueryables.TryGetValue( entityType, out var idQry ) )
            {
                return idQry;
            }

            var entityTypeId = EntityTypeCache.Get( entityType, false )?.Id;

            if ( !entityTypeId.HasValue )
            {
                throw new Exception( $"Type '{entityType.Name}' is not valid for {nameof( DynamicLinqQueryExtensionMethods.IsFollowed )}()." );
            }

            var followingQry = new FollowingService( _rockContext ).Queryable()
                .Where( f => f.EntityTypeId == entityTypeId.Value
                    && string.IsNullOrEmpty( f.PurposeKey )
                    && f.PersonAlias.PersonId == _currentPersonId.Value );

            // When the EntitTypeId is for Person, then translate it to PersonAlias
            if ( entityTypeId == EntityTypeCache.GetId( Rock.SystemGuid.EntityType.PERSON ) )
            {
                entityTypeId = EntityTypeCache.GetId( Rock.SystemGuid.EntityType.PERSON_ALIAS );

                // In this case, the EntityId (followee) represents a PersonAlias.Id; to get the 
                // actual person,join to PersonAlias and select the corresponding PersonAlias.PersonId.
                var personAliasService = new PersonAliasService( _rockContext );
                idQry = followingQry
                    .Join(
                        personAliasService.Queryable(),
                        f => f.EntityId,
                        pa => pa.Id,
                        ( f, pa ) => pa.PersonId
                    );
            }
            else
            {
                idQry = followingQry.Select( f => f.EntityId );
            }

            _followedIdQueryables.Add( entityType, idQry );

            return idQry;
        }

        #endregion

        #region Support Classes

        /// <summary>
        /// Collects the data view identifiers named by IsInDataView calls
        /// anywhere in an expression, including inside lambdas.
        /// </summary>
        private class DataViewIdCollector : ExpressionVisitor
        {
            /// <summary>
            /// The set that receives the data view identifiers.
            /// </summary>
            private readonly HashSet<int> _dataViewIds;

            /// <summary>
            /// Initializes a new instance of the <see cref="DataViewIdCollector"/> class.
            /// </summary>
            /// <param name="dataViewIds">The set that receives the data view identifiers.</param>
            public DataViewIdCollector( HashSet<int> dataViewIds )
            {
                _dataViewIds = dataViewIds;
            }

            /// <inheritdoc />
            protected override Expression VisitMethodCall( MethodCallExpression node )
            {
                if ( node.Method.Name == nameof( DynamicLinqQueryExtensionMethods.IsInDataView )
                    && node.Arguments.Count == 2
                    && node.Arguments[1] is ConstantExpression constExpression
                    && constExpression.Value is int dataViewId )
                {
                    _dataViewIds.Add( dataViewId );
                }

                return base.VisitMethodCall( node );
            }
        }

        #endregion
    }
}
