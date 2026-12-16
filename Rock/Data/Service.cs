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
using System.Data.Entity;
using System.Linq;
using System.Linq.Expressions;

using Microsoft.Extensions.Logging;

using Rock.Logging;
using Rock.Web.Cache;

using Z.EntityFramework.Plus;

namespace Rock.Data
{
    /// <summary>
    /// Generic POCO service class
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class Service<T> : IService where T : class, Rock.Data.IEntity, new()
    {

        #region Fields

        private DbContext _context;
        internal DbSet<T> _objectSet;

        /// <summary>
        /// The logger for this instance.
        /// </summary>
        private ILogger _logger;

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the context.
        /// </summary>
        /// <value>
        /// The context.
        /// </value>
        public DbContext Context
        {
            get { return _context; }
            set { _context = value; }
        }

        /// <summary>
        /// Gets or sets the save messages.
        /// </summary>
        /// <value>
        /// The save messages.
        /// </value>
        public virtual List<string> ErrorMessages { get; set; }

        /// <summary>
        /// Returns a new instance of a LINQ expression parameter for this service.
        /// </summary>
        /// <value>
        /// The parameter expression.
        /// </value>
        public ParameterExpression ParameterExpression
        {
            get
            {
                return Expression.Parameter( typeof( T ), "p" );
            }
        }

        /// <summary>
        /// Gets the logger for this instance.
        /// </summary>
        /// <value>The logger for this instance.</value>
        protected ILogger Logger
        {
            get
            {
                if ( _logger == null )
                {
                    _logger = RockLogger.LoggerFactory.CreateLogger( GetType().FullName );
                }

                return _logger;
            }
        }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="Service{T}"/> class.
        /// </summary>
        /// <param name="dbContext">The db context.</param>
        public Service( Rock.Data.DbContext dbContext )
        {
            _context = dbContext;
            _objectSet = _context.Set<T>();
            RelatedEntities = new RelatedEntityHelper<T>( this );
        }

        #endregion

        #region Methods

        #region Queryable

        /// <summary>
        /// Gets an <see cref="IQueryable{T}"/> list of all models
        /// Note: You can sometimes improve performance by using Queryable().AsNoTracking(), but be careful. Lazy-Loading doesn't always work with AsNoTracking  https://stackoverflow.com/a/20290275/1755417
        /// </summary>
        /// <returns></returns>
        public virtual IQueryable<T> Queryable()
        {
            return _objectSet;
        }

        /// <summary>
        /// Gets an <see cref="IQueryable{T}"/> list of all models, optionally excluding those that are in the specified <see cref="EntityState"/>s within the <see cref="DbContext"/>.
        /// Note: You can sometimes improve performance by using Queryable().AsNoTracking(), but be careful. Lazy-Loading doesn't always work with AsNoTracking  https://stackoverflow.com/a/20290275/1755417
        /// <para>
        /// Important: This call should only be used when expecting a small handful of <see cref="Entity{T}"/>s to be excluded, as the resulting SQL will include a 'WHERE [Entity].[Id] NOT IN(x,y,z)' clause,
        /// which has a limitation: https://stackoverflow.com/questions/1069415/limit-on-the-where-col-in-condition
        /// </para>
        /// </summary>
        /// <returns></returns>
        public virtual IQueryable<T> Queryable( params EntityState[] statesToExclude )
        {
            /*
             * 2020-06-15 - JH
             *
             * Find the IDs for all Entity<T>s within the Context that are in the specified EntityState(s).
             * Keep in mind that the Context might currently be referencing Entities of a different
             * type than the one this call is targeting, hence the implicit type cast check below.
             */
            IList<int> excludedIds = statesToExclude?.Any() == true
                ? Context.ChangeTracker
                    .Entries()
                    .Where( a => statesToExclude.Contains( a.State ) )
                    .Where( a => a.Entity as IEntity != null )
                    .Select( a => ( ( IEntity ) a.Entity ).Id )
                    .ToList()
                : new List<int>();

            return _objectSet.Where( a => !excludedIds.Contains( a.Id ) );
        }

        /// <summary>
        /// Gets an <see cref="IQueryable{T}"/> list of all models ensuring that any EntityFramework.Plus Filter or service specific filter is not applied
        /// </summary>
        /// <returns></returns>
        public IQueryable<T> AsNoFilter()
        {
            return _objectSet.AsNoFilter();
        }

        /// <summary>
        /// Gets an <see cref="IQueryable{T}"/> list of all models ensuring that any EntityFramework.Plus Filter or service specific filter is not applied
        /// with eager loading of the comma-delimited properties specified in includes
        /// </summary>
        /// <returns></returns>
        public IQueryable<T> AsNoFilter( string includes )
        {
            return QueryableIncludes( _objectSet.AsNoFilter(), includes );
        }

        /// <summary>
        /// Gets an <see cref="IQueryable{T}"/> list of all models
        /// with eager loading of the comma-delimited properties specified in includes
        /// </summary>
        /// <returns></returns>
        public virtual IQueryable<T> Queryable( string includes )
        {
            return QueryableIncludes( _objectSet as IQueryable<T>, includes );
        }

        /// <summary>
        /// Applies a comma-delimited list of includes to the Queryable
        /// </summary>
        /// <param name="query">The query.</param>
        /// <param name="includes">The includes.</param>
        /// <returns></returns>
        private static IQueryable<T> QueryableIncludes( IQueryable<T> query, string includes )
        {
            if ( !String.IsNullOrEmpty( includes ) )
            {
                foreach ( var include in includes.SplitDelimitedValues() )
                {
                    query = query.Include( include );
                }
            }
            return query;
        }

        /// <summary>
        /// Gets a queryable that returns an <see cref="IQueryable{T}"/> for the
        /// single item with the specified key. This allows for chaining to other
        /// EF statements but handles the decoding of the key for you.
        /// </summary>
        /// <remarks>
        /// The key is a string representation of either an integer identifier,
        /// a unique identifier, or a hashed identifier.
        /// </remarks>
        /// <param name="key">The key to be parsed and used to load the model.</param>
        /// <param name="allowIntegerIdentifier">if set to <c>true</c> integer identifiers will be allowed; otherwise <c>null</c> will be returned if an integer identifier is provided.</param>
        /// <returns>A queryable limited to the single model matching the key.</returns>
        public virtual IQueryable<T> GetQueryableByKey( string key, bool allowIntegerIdentifier = true )
        {
            int? id = allowIntegerIdentifier ? key.AsIntegerOrNull() : null;

            // Note: Don't use Queryable() as some classes override this to put
            // additional filters in place. That makes it incompatible with the
            // intended purpose of this method since we are trying to get a single
            // specific item.

            if ( !id.HasValue )
            {
                var guid = key.AsGuidOrNull();

                if ( guid.HasValue )
                {
                    return _objectSet.Where( e => e.Guid == guid.Value );
                }

                id = Rock.Utility.IdHasher.Instance.GetId( key );
            }

            return id.HasValue ? _objectSet.Where( e => e.Id == id.Value ) : _objectSet.Where( e => false );
        }

        #endregion

        #region Get Methods

        /// <summary>
        /// Gets the model with the id value
        /// </summary>
        /// <param name="id">id</param>
        /// <returns></returns>
        public virtual T Get( int id )
        {
            return AsNoFilter().FirstOrDefault( t => t.Id == id );
        }

        /// <summary>
        /// Gets the model with the Guid value
        /// </summary>
        /// <param name="guid">The GUID.</param>
        /// <returns></returns>
        public virtual T Get( Guid guid )
        {
            return AsNoFilter().FirstOrDefault( t => t.Guid == guid );
        }

        /// <summary>
        /// Gets the model with the key value.
        /// </summary>
        /// <remarks>
        /// The key is a string representation of either an integer identifier,
        /// a unique identifier, or a hashed identifier.
        /// </remarks>
        /// <param name="key">The key to be parsed and used to load the model.</param>
        /// <param name="allowIntegerIdentifier">if set to <c>true</c> integer identifiers will be allowed; otherwise <c>null</c> will be returned if an integer identifier is provided.</param>
        /// <returns>The model <typeparamref name="T"/> loaded from the database or <c>null</c> if not found.</returns>
        public virtual T Get( string key, bool allowIntegerIdentifier = true )
        {
            int? id = allowIntegerIdentifier ? key.AsIntegerOrNull() : null;

            if ( !id.HasValue )
            {
                var guid = key.AsGuidOrNull();

                if ( guid.HasValue )
                {
                    return Get( guid.Value );
                }

                id = Rock.Utility.IdHasher.Instance.GetId( key );
            }

            return id.HasValue ? Get( id.Value ) : null;
        }

        /// <summary>
        /// Gets the model with the Guid value, with any related objects to include in the query results (Eager-Loading)
        /// </summary>
        /// <typeparam name="TProperty">The type of the property.</typeparam>
        /// <param name="guid">The GUID.</param>
        /// <param name="path">The path.</param>
        /// <returns></returns>
        public virtual T GetInclude<TProperty>( Guid guid, Expression<Func<T, TProperty>> path )
        {
            return AsNoFilter().Include( path ).FirstOrDefault( t => t.Guid == guid );
        }

        /// <summary>
        /// Gets the model with the id value, with any related objects to include in the query results (Eager-Loading)
        /// </summary>
        /// <typeparam name="TProperty">The type of the property.</typeparam>
        /// <param name="id">id</param>
        /// <param name="path">The path.</param>
        /// <returns></returns>
        public virtual T GetInclude<TProperty>( int id, Expression<Func<T, TProperty>> path )
        {
            return AsNoFilter().Include( path ).FirstOrDefault( t => t.Id == id );
        }

        /// <summary>
        /// Gets the model with the key value, with any related objects to
        /// include in the query results (Eager-Loading).
        /// </summary>
        /// <remarks>
        /// The key is a string representation of either an integer identifier,
        /// a unique identifier, or a hashed identifier.
        /// </remarks>
        /// <param name="key">The key to be parsed and used to load the model.</param>
        /// <param name="path">The path to the property to be eager loaded.</param>
        /// <param name="allowIntegerIdentifier">if set to <c>true</c> integer identifiers will be allowed; otherwise <c>null</c> will be returned if an integer identifier is provided.</param>
        /// <returns>The model <typeparamref name="T"/> loaded from the database or <c>null</c> if not found.</returns>
        public virtual T GetInclude<TProperty>( string key, Expression<Func<T, TProperty>> path, bool allowIntegerIdentifier = true )
        {
            int? id = allowIntegerIdentifier ? key.AsIntegerOrNull() : null;

            if ( !id.HasValue )
            {
                var guid = key.AsGuidOrNull();

                if ( guid.HasValue )
                {
                    return GetInclude( guid.Value, path );
                }

                id = Rock.Utility.IdHasher.Instance.GetId( key );
            }

            return id.HasValue ? GetInclude( id.Value, path ) : null;
        }

        /// <summary>
        /// Gets the model with the id value but doesn't load it into the EF ChangeTracker.
        /// Use this if you won't be making any changes to the record and don't need lazy loading
        /// Note: Lazy-Loading doesn't always work with AsNoTracking  https://stackoverflow.com/a/20290275/1755417
        /// </summary>
        /// <param name="id">id</param>
        /// <returns></returns>
        public virtual T GetNoTracking( int id )
        {
            return AsNoFilter().AsNoTracking().FirstOrDefault( t => t.Id == id );
        }

        /// <summary>
        /// Gets the model with the Guid value but doesn't load it into the EF ChangeTracker.
        /// Use this if you won't be making any changes to the record and don't need lazy loading
        /// Note: Lazy-Loading doesn't always work with AsNoTracking  https://stackoverflow.com/a/20290275/1755417
        /// </summary>
        /// <param name="guid">The GUID.</param>
        /// <returns></returns>
        public virtual T GetNoTracking( Guid guid )
        {
            return AsNoFilter().AsNoTracking().FirstOrDefault( t => t.Guid == guid );
        }

        /// <summary>
        /// Gets the model with the key value but doesn't load it into the EF ChangeTracker.
        /// Use this if you won't be making any changes to the record and don't need lazy loading
        /// Note: Lazy-Loading doesn't always work with AsNoTracking  https://stackoverflow.com/a/20290275/1755417
        /// </summary>
        /// <remarks>
        /// The key is a string representation of either an integer identifier,
        /// a unique identifier, or a hashed identifier.
        /// </remarks>
        /// <param name="key">The key to be parsed and used to load the model.</param>
        /// <param name="allowIntegerIdentifier">if set to <c>true</c> integer identifiers will be allowed; otherwise <c>null</c> will be returned if an integer identifier is provided.</param>
        /// <returns>The model <typeparamref name="T"/> loaded from the database or <c>null</c> if not found.</returns>
        public virtual T GetNoTracking( string key, bool allowIntegerIdentifier = true )
        {
            int? id = allowIntegerIdentifier ? key.AsIntegerOrNull() : null;

            if ( !id.HasValue )
            {
                var guid = key.AsGuidOrNull();

                if ( guid.HasValue )
                {
                    return GetNoTracking( guid.Value );
                }

                id = Rock.Utility.IdHasher.Instance.GetId( key );
            }

            return id.HasValue ? GetNoTracking( id.Value ) : null;
        }

        /// <summary>
        /// Gets the model with the id value into the selected form
        /// </summary>
        /// <typeparam name="TResult">The type of the result.</typeparam>
        /// <param name="id">The identifier.</param>
        /// <param name="selector">The selector.</param>
        /// <returns></returns>
        public TResult GetSelect<TResult>( int id, System.Linq.Expressions.Expression<Func<T, TResult>> selector )
        {
            return AsNoFilter().Where( a => a.Id == id ).Select( selector ).FirstOrDefault();
        }

        /// <summary>
        /// Gets the model with the Guid value into the selected form
        /// </summary>
        /// <typeparam name="TResult">The type of the result.</typeparam>
        /// <param name="guid">The unique identifier.</param>
        /// <param name="selector">The selector.</param>
        /// <returns></returns>
        public TResult GetSelect<TResult>( Guid guid, System.Linq.Expressions.Expression<Func<T, TResult>> selector )
        {
            return AsNoFilter().Where( a => a.Guid == guid ).Select( selector ).FirstOrDefault();
        }

        /// <remarks>
        /// The key is a string representation of either an integer identifier,
        /// a unique identifier, or a hashed identifier.
        /// </remarks>
        /// <param name="key">The key to be parsed and used to load the model.</param>
        /// <param name="selector">The LINQ expression that defines the format of the result object.</param>
        /// <param name="allowIntegerIdentifier">if set to <c>true</c> integer identifiers will be allowed; otherwise <c>null</c> will be returned if an integer identifier is provided.</param>
        /// <returns>The model <typeparamref name="T"/> loaded from the database or <c>null</c> if not found.</returns>
        public TResult GetSelect<TResult>( string key, Expression<Func<T, TResult>> selector, bool allowIntegerIdentifier = true )
        {
            int? id = allowIntegerIdentifier ? key.AsIntegerOrNull() : null;

            if ( !id.HasValue )
            {
                var guid = key.AsGuidOrNull();

                if ( guid.HasValue )
                {
                    return GetSelect( guid.Value, selector );
                }

                id = Rock.Utility.IdHasher.Instance.GetId( key );
            }

            return id.HasValue ? GetSelect( id.Value, selector ) : default;
        }

        /// <summary>
        /// Gets a list of items that match the specified expression.
        /// </summary>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="whereExpression">The where expression.</param>
        /// <returns></returns>
        public IQueryable<T> Get( ParameterExpression parameterExpression, Expression whereExpression )
        {
            return Get( parameterExpression, whereExpression, null, null );
        }

        /// <summary>
        /// Gets a list of items that match the specified expression with EF tracking disabled.
        /// Use this if you won't be making any changes to the records and don't need lazy loading
        /// Note: Lazy-Loading doesn't always work with AsNoTracking  https://stackoverflow.com/a/20290275/1755417
        /// </summary>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="whereExpression">The where expression.</param>
        /// <returns></returns>
        public IQueryable<T> GetNoTracking( ParameterExpression parameterExpression, Expression whereExpression )
        {
            return Get( parameterExpression, whereExpression, null, null ).AsNoTracking();
        }

        /// <summary>
        /// Gets a list of items that match the specified expression.
        /// </summary>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="whereExpression">The where expression.</param>
        /// <param name="sortProperty">The sort property.</param>
        /// <returns></returns>
        public IQueryable<T> Get( ParameterExpression parameterExpression, Expression whereExpression, Rock.Web.UI.Controls.SortProperty sortProperty )
        {
            return Get( parameterExpression, whereExpression, sortProperty, null );
        }

        /// <summary>
        /// Gets the specified parameter expression with no tracking.
        /// Use this if you won't be making any changes to the records and don't need lazy loading
        /// Note: Lazy-Loading doesn't always work with AsNoTracking  https://stackoverflow.com/a/20290275/1755417/// </summary>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="whereExpression">The where expression.</param>
        /// <param name="sortProperty">The sort property.</param>
        /// <param name="fetchTop">The fetch top.</param>
        /// <returns></returns>
        public IQueryable<T> GetNoTracking( ParameterExpression parameterExpression, Expression whereExpression, Rock.Web.UI.Controls.SortProperty sortProperty, int? fetchTop = null )
        {
            return this.Queryable().AsNoTracking().Where( parameterExpression, whereExpression, sortProperty, fetchTop );
        }

        /// <summary>
        /// Gets the specified parameter expression.
        /// </summary>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="whereExpression">The where expression.</param>
        /// <param name="sortProperty">The sort property.</param>
        /// <param name="fetchTop">The fetch top.</param>
        /// <returns></returns>
        public IQueryable<T> Get( ParameterExpression parameterExpression, Expression whereExpression, Rock.Web.UI.Controls.SortProperty sortProperty, int? fetchTop = null )
        {
            return this.Queryable().Where( parameterExpression, whereExpression, sortProperty, fetchTop );
        }

        /// <summary>
        /// Gets the ids.
        /// </summary>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="whereExpression">The where expression.</param>
        /// <returns></returns>
        public IQueryable<int> GetIds( ParameterExpression parameterExpression, Expression whereExpression )
        {
#if REVIEW_NET
            /*
                12/3/26 - CLAUDE

                Data transforms (FamilyMembersTransform and the other person
                transforms) call this to build an inner id query, then return
                an outer expression over the same parameterExpression. With the
                caller's parameter, the inner Where lambda declares the same
                ParameterExpression object that the outer expression uses. EF6
                accepted that. EF Core's navigation expansion rewrites the outer
                parameter everywhere, including the inner lambda's declaration,
                and throws "rewriting a node of type ParameterExpression must
                return a non-null value of the same type". Rebinding the where
                expression to a fresh parameter gives the inner query its own.

                Reason: EF Core cannot nest a lambda that redeclares an outer parameter.

                12/8/26 - CLAUDE

                The .NET Framework build keeps the original develop code until
                the fresh parameter has been tested with EF6. The rebinding
                should work there too, and once it is confirmed the #if can be
                removed so both builds use it.

                Reason: Keep the EF6 code path unchanged until it is tested.
            */
            var idParameterExpression = Expression.Parameter( parameterExpression.Type, parameterExpression.Name );
            var idWhereExpression = whereExpression == null
                ? null
                : LinqPredicateBuilder.ParameterRebinder.ReplaceParameters(
                    new Dictionary<ParameterExpression, ParameterExpression> { { parameterExpression, idParameterExpression } },
                    whereExpression );

            return Get( idParameterExpression, idWhereExpression, null ).Select( t => t.Id );
#else
            return Get( parameterExpression, whereExpression, null ).Select( t => t.Id );
#endif
        }

        /// <summary>
        /// Gets the Guid for the entity that has the specified Id
        /// </summary>
        /// <param name="id">The identifier.</param>
        /// <returns></returns>
        public virtual Guid? GetGuid( int id )
        {
            return this.AsNoFilter().Where( a => a.Id == id ).Select( a => ( Guid? ) a.Guid ).FirstOrDefault();
        }

        /// <summary>
        /// Gets the Id for the entity that has the specified Guid
        /// </summary>
        /// <param name="guid">The unique identifier.</param>
        /// <returns></returns>
        public virtual int? GetId( Guid guid )
        {
            return this.AsNoFilter().Where( a => a.Guid == guid ).Select( a => ( int? ) a.Id ).FirstOrDefault();
        }

        /// <summary>
        /// Trys to get the model with the id value
        /// </summary>
        /// <returns></returns>
        public virtual bool TryGet( int id, out T item )
        {
            item = Get( id );
            if ( item == null )
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Gets entities from a list of ids.
        /// Note: This could throw a SQL complexity exception if the list of ids is longer than a couple of thousand
        /// </summary>
        /// <param name="ids">The ids.</param>
        /// <returns></returns>
        public virtual IQueryable<T> GetByIds( List<int> ids )
        {
            if ( ids.Count == 1 )
            {
                // if we only have 1 Id in our list, we don't have to use Contains
                // Contains is less efficient, since Linq has to Recompile the SQL everytime. See https://docs.microsoft.com/en-us/ef/ef6/fundamentals/performance/perf-whitepaper#41-using-ienumerabletcontainstt-value
                int id = ids[0];
                return Queryable().Where( t => t.Id == id );
            }
            else
            {
                return Queryable().Where( t => ids.Contains( t.Id ) );
            }
        }

        /// <summary>
        /// Gets entities from a list of guids
        /// Note: This could throw a SQL complexity exception if the list of guids is longer than a couple of thousand
        /// </summary>
        /// <param name="guids">The guids.</param>
        /// <returns></returns>
        public virtual IQueryable<T> GetByGuids( List<Guid> guids )
        {
            if ( guids.Count == 1 )
            {
                // if we only have 1 Guid in our list, we don't have to use Contains
                // Contains is less efficient, since Linq has to Recompile the SQL everytime. See https://docs.microsoft.com/en-us/ef/ef6/fundamentals/performance/perf-whitepaper#41-using-ienumerabletcontainstt-value
                Guid guid = guids[0];
                return Queryable().Where( t => t.Guid == guid );
            }
            else
            {
                return Queryable().Where( t => guids.Contains( t.Guid ) );
            }
        }


        /// <summary>
        /// Gets a list of entities by ids.
        /// </summary>
        /// <param name="ids">The ids.</param>
        /// <returns></returns>
        public virtual List<T> GetListByIds( List<int> ids )
        {
            return GetByIds( ids ).ToList();
        }


        /// <summary>
        /// Gets a list of entities by guids.
        /// </summary>
        /// <param name="guids">The guids.</param>
        /// <returns></returns>
        public virtual List<T> GetListByGuids( List<Guid> guids )
        {
            return GetByGuids( guids ).ToList();
        }

        /// <summary>
        /// Gets the model by the public encrypted key.
        /// </summary>
        /// <param name="encryptedKey">The encrypted key.</param>
        /// <returns></returns>
        public virtual T GetByEncryptedKey( string encryptedKey )
        {
            string publicKey = Rock.Security.Encryption.DecryptString( encryptedKey );
            return GetByPublicKey( publicKey );
        }

        /// <summary>
        /// Gets the model by URL encoded key.
        /// </summary>
        /// <param name="encodedKey">The encoded key.</param>
        /// <returns></returns>
        public virtual T GetByUrlEncodedKey( string encodedKey )
        {
            string key = encodedKey.Replace( '!', '%' );
            return GetByEncryptedKey( System.Web.HttpUtility.UrlDecode( key ) );
        }

        /// <summary>
        /// Gets the model by the public un-encrypted key.
        /// </summary>
        /// <param name="publicKey">The public key.</param>
        /// <returns></returns>
        public virtual T GetByPublicKey( string publicKey )
        {
            try
            {
                if ( publicKey.IsNullOrWhiteSpace() )
                {
                    return null;
                }

                string[] idParts = publicKey.Split( '>' );
                if ( idParts.Length == 2 )
                {
                    int id = Int32.Parse( idParts[0] );
                    Guid guid = new Guid( idParts[1] );

                    T model = Get( id );

                    if ( model != null && model.Guid.CompareTo( guid ) == 0 )
                    {
                        return model;
                    }
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region Attach

        /// <summary>
        /// Attaches the specified item.
        /// </summary>
        /// <param name="item">The item.</param>
        public virtual void Attach( T item )
        {
            _objectSet.Attach( item );
        }

        #endregion

        #region Add

        /// <summary>
        /// Adds the specified item.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <returns></returns>
        public virtual void Add( T item )
        {
            _objectSet.Add( item );
        }

        /// <summary>
        /// Calls _objectSet.AddRange which adds the given collection of items
        /// NOTE: Consider doing a SaveChanges(true) if there could be large number of items
        /// </summary>
        /// <param name="items">The items.</param>
        /// <remarks>
        ///   AddRange still ends up doing an INSERT statement for each item, but it's much faster than doing Add()
        /// </remarks>
        /// <returns></returns>
        public virtual bool AddRange( IEnumerable<T> items )
        {
            _objectSet.AddRange( items );
            return true;
        }

        #endregion

        #region Reorder

        /// <summary>
        /// Reorders the specified items.
        /// </summary>
        /// <param name="items">The items.</param>
        /// <param name="oldIndex">The old index.</param>
        /// <param name="newIndex">The new index.</param>
        /// <returns>List of Ids who's order changed</returns>
        public virtual List<int> Reorder( List<T> items, int oldIndex, int newIndex )
        {
            var Ids = new List<int>();

            T movedItem = items[oldIndex];
            if ( movedItem != null )
            {
                Ids.Add( movedItem.Id );

                items.RemoveAt( oldIndex );
                if ( newIndex >= items.Count )
                {
                    items.Add( movedItem );
                }
                else
                {
                    items.Insert( newIndex, movedItem );
                }

                int order = 0;
                foreach ( T item in items )
                {
                    IOrdered orderedItem = item as IOrdered;
                    if ( orderedItem != null )
                    {
                        if ( orderedItem.Order != order )
                        {
                            Ids.Add( item.Id );
                            orderedItem.Order = order;
                        }
                    }
                    order++;
                }
            }

            return Ids;
        }

        #endregion

        #region Delete

        /// <summary>
        /// Deletes the specified item.  Will try to determine current person 
        /// alias from HttpContext.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <returns></returns>
        public virtual bool Delete( T item )
        {
            _objectSet.Remove( item );
            return true;
        }

        /// <summary>
        /// Calls _objectSet.RemoveRange which removes the given collection of items
        /// NOTE: Consider doing a SaveChanges(true) if there could be large number of items
        /// </summary>
        /// <param name="items">The items.</param>
        /// <remarks>
        ///   DeleteRange still ends up doing a DELETE statement for each item, but it's much faster than doing Delete()
        /// </remarks>
        /// <returns></returns>
        public virtual bool DeleteRange( IEnumerable<T> items )
        {
            if ( items == null )
                return false;

            _objectSet.RemoveRange( items );
            return true;
        }

        #endregion

        #region Related Entities

        /// <summary>
        /// Helper for Related Entities of this Service's type T
        /// </summary>
        /// <value>
        /// The related entities.
        /// </value>
        public RelatedEntityHelper<T> RelatedEntities { get; private set; }

        #endregion Related Entities

        #region Following

        /// <summary>
        /// Gets a quety of the followers of a particular item
        /// </summary>
        /// <param name="id">The identifier.</param>
        /// <returns></returns>
        public IQueryable<Rock.Model.Person> GetFollowers( int id )
        {
            var rockContext = this.Context as RockContext;

            var entityType = EntityTypeCache.Get( typeof( T ), false, rockContext );
            if ( entityType != null )
            {
                var followerPersonIds = new Rock.Model.FollowingService( rockContext )
                    .Queryable()
                    .Where( f =>
                        f.EntityTypeId == entityType.Id &&
                        f.EntityId == id &&
                        string.IsNullOrEmpty( f.PurposeKey ) )
                    .Select( f => f.PersonAlias.PersonId );

                return new Rock.Model.PersonService( rockContext )
                    .Queryable()
                    .Where( p => followerPersonIds.Contains( p.Id ) );
            }

            return null;
        }

        /// <summary>
        /// Gets a query of the items that are followed by a specific person id 
        /// </summary>
        /// <param name="personId">The person identifier.</param>
        /// <returns></returns>
        public IQueryable<T> GetFollowed( int personId )
        {
            var rockContext = this.Context as RockContext;

            var entityTypeId = EntityTypeCache.Get( typeof( T ), false, rockContext )?.Id;
            if ( !entityTypeId.HasValue )
            {
                return null;
            }

            var query = new Rock.Model.FollowingService( rockContext ).GetFollowedItems( entityTypeId.Value, personId ).Cast<T>();
            return query;
        }

        #endregion

        #region Other

        /// <summary>
        /// Creates a raw sql query that will return entities
        /// </summary>
        /// <param name="query">The query.</param>
        /// <param name="parameters">The parameters.</param>
        /// <returns></returns>
        public IEnumerable<T> ExecuteQuery( string query, params object[] parameters )
        {
#if REVIEW_NET
            return _objectSet.FromSqlRaw( query, parameters );
#else
            return _objectSet.SqlQuery( query, parameters );
#endif
        }

        /// <summary>
        /// Gets the query using data view.
        /// </summary>
        /// <param name="dataview">The dataview.</param>
        /// <returns>IQueryable&lt;T&gt;.</returns>
        public IQueryable<T> GetQueryUsingDataView( Rock.Model.DataView dataview )
        {
            var paramExpression = this.ParameterExpression;
            var whereExpression = dataview.GetExpression( this, paramExpression );

            var lambda = Expression.Lambda<Func<T, bool>>( whereExpression, paramExpression );
            return this.Queryable().Where( lambda );
        }

        /// <summary>
        /// Anies the specified parameter expression.
        /// </summary>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="whereExpression">The where expression.</param>
        /// <returns></returns>
        public bool Any( ParameterExpression parameterExpression, Expression whereExpression )
        {
            var lambda = Expression.Lambda<Func<T, bool>>( whereExpression, parameterExpression );
            return this.Queryable().Any( lambda );
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Transforms the specified source.
        /// </summary>
        /// <param name="source">The source.</param>
        /// <param name="transformation">The transformation.</param>
        /// <param name="sortProperty">The sort property.</param>
        /// <returns></returns>
        public IQueryable<T> Transform( IQueryable<T> source, Rock.Reporting.DataTransformComponent<T> transformation, Rock.Web.UI.Controls.SortProperty sortProperty = null )
        {
            var paramExpression = Expression.Parameter( source.ElementType, "p" );
            var whereExpression = transformation.GetExpression( this, source, paramExpression );
            return Get( paramExpression, whereExpression, sortProperty );
        }
#endif

        /// <summary>
        /// Copies the Values from a Source Entity into a Target Entity
        /// </summary>
        /// <param name="sourceItem">The source item.</param>
        /// <param name="targetItem">The target item.</param>
        public virtual void SetValues( T sourceItem, T targetItem )
        {
            _context.Entry( targetItem ).CurrentValues.SetValues( sourceItem );

            if ( ( targetItem is IModel ) && ( sourceItem is IModel ) )
            {
                // manually set the value of ModifiedAuditValuesAlreadyUpdated since it isn't a Database field
                ( targetItem as IModel ).ModifiedAuditValuesAlreadyUpdated = ( sourceItem as IModel ).ModifiedAuditValuesAlreadyUpdated;
            }
        }

        #endregion

        #endregion
    }
}