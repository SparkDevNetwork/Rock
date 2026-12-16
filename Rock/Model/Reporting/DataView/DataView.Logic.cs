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
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Web.UI.WebControls;

#if REVIEW_NETFRAMEWORK
using EF6.TagWith;
#endif

using Microsoft.EntityFrameworkCore;

using Rock.Configuration;

#if NET
using EFDbContext = Microsoft.EntityFrameworkCore.DbContext;
#else
using EFDbContext = System.Data.Entity.DbContext;
#endif

using Rock.Data;
using Rock.Reporting;
using Rock.Security;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Model
{
    /// <summary>
    /// Represents a filterable DataView in Rock.
    /// </summary>
    public partial class DataView : Model<DataView>, ICategorized, ICacheable
    {
        #region ISecured

        /*
             3/12/2026 - NA

             ⚠ SECURITY NOTICE ⚠

             If the model implements custom ISecured behavior, the corresponding
             {Entity}Cache class MUST implement the same security logic.

             ModelCache<T>.SetFromEntity() only snapshots SupportedActions. Security
             methods such as ParentAuthority, ParentAuthorityPre, IsAuthorized, and
             IsAllowedByDefault are NOT copied automatically. If the cache does not
             override them, it will fall back to ModelCache defaults and may evaluate
             permissions differently than the model.

             Reason: Prevent security mismatches between model entities and cache objects.
        */

        /// <summary>
        /// Gets the parent security authority for the DataView which is its Category
        /// </summary>
        /// <value>
        /// The parent authority of the DataView.
        /// </value>
        public override Security.ISecured ParentAuthority
        {
            get
            {
                if ( this.Category != null )
                {
                    return this.Category;
                }

                return base.ParentAuthority;
            }
        }

        #endregion ISecured

        /// <summary>
        /// Returns true if this DataView is configured to be Persisted.
        /// </summary>
        /// <returns><c>true</c> if this instance is persisted; otherwise, <c>false</c>.</returns>
        public bool IsPersisted()
        {
            return this.PersistedScheduleIntervalMinutes.HasValue || this.PersistedScheduleId.HasValue;
        }

        /// <summary>
        /// Determines whether [is authorized for all data view components] [the specified data view].
        /// </summary>
        /// <param name="dataViewAction">The data view action.</param>
        /// <param name="person">The person.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="authorizationMessage">The authorization message.</param>
        /// <returns></returns>
        public bool IsAuthorizedForAllDataViewComponents( string dataViewAction, Person person, RockContext rockContext, out string authorizationMessage )
        {
            bool isAuthorized = true;
            authorizationMessage = string.Empty;

            // can't edit an existing DataView if not authorized for that DataView
            if ( this.Id != 0 && !this.IsAuthorized( dataViewAction, person ) )
            {
                isAuthorized = false;
                authorizationMessage = Rock.Constants.EditModeMessage.ReadOnlyEditActionNotAllowed( DataView.FriendlyTypeName );
            }

            if ( this.EntityType != null && !this.EntityType.IsAuthorized( Authorization.VIEW, person ) )
            {
                isAuthorized = false;
                authorizationMessage = "INFO: Data view uses an entity type that you do not have access to view.";
            }

            if ( this.DataViewFilter != null && !this.DataViewFilter.IsAuthorized( Authorization.VIEW, person ) )
            {
                isAuthorized = false;
                authorizationMessage = "INFO: Data view contains a filter that you do not have access to view.";
            }

            var restrictedFilterTitles = GetRestrictedFilterTitles( person );
            if ( restrictedFilterTitles.Any() )
            {
                isAuthorized = false;
                authorizationMessage = $"INFO: Data view contains filters that use information you do not have access to view: {string.Join( ", ", restrictedFilterTitles )}.";
            }

            if ( this.TransformEntityTypeId != null )
            {
                string dataTransformationComponentTypeName = EntityTypeCache.Get( this.TransformEntityTypeId ?? 0 ).GetEntityType().FullName;
                var dataTransformationComponent = Rock.Reporting.DataTransformContainer.GetComponent( dataTransformationComponentTypeName );
                if ( dataTransformationComponent != null )
                {
                    if ( !dataTransformationComponent.IsAuthorized( Authorization.VIEW, person ) )
                    {
                        isAuthorized = false;
                        authorizationMessage = "INFO: Data view contains a data transformation that you do not have access to view.";
                    }
                }
            }

            return isAuthorized;
        }

        /// <summary>
        /// Gets the titles of the filter components whose current selection
        /// the person is not authorized to edit.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <returns>The distinct component titles, or an empty list.</returns>
        private List<string> GetRestrictedFilterTitles( Person person )
        {
            var titles = new List<string>();
            var entityType = this.EntityTypeId.HasValue ? EntityTypeCache.Get( this.EntityTypeId.Value )?.GetEntityType() : null;

            if ( entityType == null || this.DataViewFilter == null )
            {
                return titles;
            }

            var filters = new Queue<DataViewFilter>();
            filters.Enqueue( this.DataViewFilter );

            while ( filters.Count > 0 )
            {
                var filter = filters.Dequeue();

                if ( filter.ExpressionType == FilterExpressionType.Filter && filter.EntityTypeId.HasValue )
                {
                    var component = DataFilterContainer.GetComponent( EntityTypeCache.Get( filter.EntityTypeId.Value )?.Name );

                    if ( component != null && !component.IsSelectionAuthorizedForEdit( entityType, filter.Selection, person ) )
                    {
                        titles.Add( component.GetTitle( entityType ) );
                    }
                }

                foreach ( var childFilter in filter.ChildFilters ?? new List<DataViewFilter>() )
                {
                    filters.Enqueue( childFilter );
                }
            }

            return titles.Distinct().ToList();
        }

        /// <summary>
        /// Gets the most appropriate database context for this DataView's EntityType
        /// </summary>
        /// <returns></returns>
        public EFDbContext GetDbContext()
        {
            if ( this.DisableUseOfReadOnlyContext )
            {
                return RockApp.Current.CreateRockContext();
            }
            else
            {
#if REVIEW_NET
                return new RockContext();
#else
                return new RockContextReadOnly();
#endif
            }
        }

        /// <summary>
        /// Gets the most appropriate service instance for this DataView's EntityType
        /// </summary>
        /// <param name="dbContext">The database context.</param>
        /// <returns></returns>
        public IService GetServiceInstance( EFDbContext dbContext )
        {
            if ( EntityTypeId.HasValue )
            {
                var cachedEntityType = EntityTypeCache.Get( EntityTypeId.Value );
                if ( cachedEntityType != null && cachedEntityType.AssemblyName != null )
                {
                    Type entityType = cachedEntityType.GetEntityType();

                    if ( entityType != null )
                    {
                        if ( dbContext != null )
                        {
                            return Reflection.GetServiceForEntityType( entityType, dbContext );
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Returns a <see cref="System.String"/> that represents this instance.
        /// </summary>
        /// <returns>
        /// A <see cref="System.String"/> that represents this instance.
        /// </returns>
        public override string ToString()
        {
            return this.Name;
        }

        /// <summary>
        /// Gets the expression.
        /// </summary>
        /// <param name="serviceInstance">The service instance.</param>
        /// <param name="paramExpression">The parameter expression.</param>
        /// <returns></returns>
        public Expression GetExpression( IService serviceInstance, ParameterExpression paramExpression )
        {
            return this.GetExpression( serviceInstance, paramExpression, null );
        }

        /// <summary>
        /// Gets the expression.
        /// </summary>
        /// <param name="serviceInstance">The service instance.</param>
        /// <param name="paramExpression">The parameter expression.</param>
        /// <param name="dataViewFilterOverrides">The data view filter overrides.</param>
        /// <returns></returns>
        /// <exception cref="Rock.Reporting.RockReportingException">
        /// Unable to determine Assembly for EntityTypeId { EntityTypeId }
        /// or
        /// Unable to determine DataView EntityType for { dataViewEntityTypeCache }.
        /// or
        /// Unable to determine transform expression for TransformEntityTypeId: {TransformEntityTypeId}
        /// </exception>
        public Expression GetExpression( IService serviceInstance, ParameterExpression paramExpression, DataViewFilterOverrides dataViewFilterOverrides )
        {
            var dataViewEntityTypeCache = EntityTypeCache.Get( EntityTypeId.Value );

            if ( dataViewEntityTypeCache?.AssemblyName == null )
            {
                throw new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) this.DataViewFilter, $"Unable to determine DataView Assembly for EntityTypeId { EntityTypeId }" );
            }

            Type dataViewEntityTypeType = dataViewEntityTypeCache.GetEntityType();
            if ( dataViewEntityTypeType == null )
            {
                throw new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) this.DataViewFilter, $"Unable to determine DataView EntityType for { dataViewEntityTypeCache }." );
            }

            // DataViews must have a DataViewFilter (something has gone wrong it doesn't have one)
            // Note that DataViewFilterId might be null even though DataViewFilter is not null
            // This is because the DataViewFilter might be just in memory and not saved to the database (for example, a Preview or a DynamicReport)
            if ( this.DataViewFilter == null )
            {
                throw new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) this.DataViewFilter, $"DataViewFilter is null for DataView { this.Name } ({this.Id})." );
            }

            var usePersistedValues = this.IsPersisted() && this.PersistedLastRefreshDateTime.HasValue;
            if ( dataViewFilterOverrides != null )
            {
                // don't use persisted values if this DataView in the list of DataViews that should not be persisted due to override
                usePersistedValues = usePersistedValues && !dataViewFilterOverrides.IgnoreDataViewPersistedValues.Contains( this.Id );
            }

            // If dataViewFilterOverrides is null assume true in order to preserve current functionality.
            // RockLogger.Log.Debug( RockLogDomains.Reporting, "{methodName} dataViewFilterOverrides: {@dataViewFilterOverrides} DataviewId: {DataviewId}", nameof( GetExpression ), dataViewFilterOverrides, DataViewFilter.DataViewId );
            if ( dataViewFilterOverrides == null || dataViewFilterOverrides.ShouldUpdateStatics )
            {
                DataViewService.AddRunDataViewTransaction( Id );
            }

            // We need to call GetExpression regardless of whether or not usePresistedValues is true so the child queries get their stats updated.
            var filterExpression = DataViewFilter != null ? DataViewFilter.GetExpression( dataViewEntityTypeType, serviceInstance, paramExpression, dataViewFilterOverrides ) : null;

            if ( usePersistedValues )
            {
                // If this is a persisted DataView, get the ids for the expression by querying DataViewPersistedValue instead of evaluating all the filters
                var rockContext = serviceInstance.Context as RockContext;
                if ( rockContext == null )
                {
                    rockContext = RockApp.Current.CreateRockContext();
                }

                var persistedValuesQuery = rockContext.Set<DataViewPersistedValue>().Where( a => a.DataViewId == this.Id );
                var ids = persistedValuesQuery.Select( v => v.EntityId );
                MemberExpression propertyExpression = Expression.Property( paramExpression, "Id" );
                if ( !( serviceInstance.Context is RockContext ) )
                {
                    // if this DataView doesn't use a RockContext get the EntityIds into memory as a List<int> then back into IQueryable<int> so that we aren't use multiple dbContexts
                    ids = ids.ToList().AsQueryable();
                }

                var idsExpression = Expression.Constant( ids.AsQueryable(), typeof( IQueryable<int> ) );

                Expression expression = Expression.Call( typeof( Queryable ), "Contains", new Type[] { typeof( int ) }, idsExpression, propertyExpression );

                return expression;
            }
            else
            {
                if ( this.TransformEntityTypeId.HasValue )
                {

                    Expression transformedExpression = GetTransformExpression( this.TransformEntityTypeId.Value, serviceInstance, paramExpression, filterExpression );
                    if ( transformedExpression == null )
                    {
                        // if TransformEntityTypeId is defined, but we got null back, we'll get unexpected results, so throw an exception
                        throw new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) this.DataViewFilter, $"Unable to determine transform expression for TransformEntityTypeId: {TransformEntityTypeId}" );
                    }

                    return transformedExpression;
                }

                return filterExpression;
            }
        }

        /// <summary>
        /// Persists the DataView to the database by updating the DataViewPersistedValues for this DataView.
        /// </summary>
        /// <param name="databaseTimeoutSeconds">The database timeout seconds.</param>
        public void PersistResult( int? databaseTimeoutSeconds = null )
        {
            /* 
                12/15/2022 - CWR

                This PersistResult database context needs to be writable (not read-only), so that the persisted values for the dataview will delete / insert.
                
            */
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var dataViewService = new DataViewService( rockContext );
                var persistStopwatch = Stopwatch.StartNew();

                dataViewService.UpdateDataViewPersistedValues( this, databaseTimeoutSeconds );

                persistStopwatch.Stop();

                // Update the Persisted Refresh information.
                PersistedLastRefreshDateTime = RockDateTime.Now;
                PersistedLastRunDurationMilliseconds = Convert.ToInt32( persistStopwatch.Elapsed.TotalMilliseconds );
            }
        }

        /// <summary>
        /// Gets the transform expression.
        /// </summary>
        /// <param name="transformEntityTypeId">The transform entity type identifier.</param>
        /// <param name="service">The service.</param>
        /// <param name="parameterExpression">The parameter expression.</param>
        /// <param name="whereExpression">The where expression.</param>
        /// <returns></returns>
        private Expression GetTransformExpression( int transformEntityTypeId, IService service, ParameterExpression parameterExpression, Expression whereExpression )
        {
            var entityType = EntityTypeCache.Get( transformEntityTypeId );

            if ( entityType == null )
            {
                // if we can't determine EntityType, throw an exception so we don't return incorrect results
                throw new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) this.DataViewFilter, $"Unable to determine TransformEntityType {entityType.Name}" );
            }


            var component = Rock.Reporting.DataTransformContainer.GetComponent( entityType.Name );
            if ( component == null )
            {
                // if we can't determine component, throw an exception so we don't return incorrect results
                throw new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) this.DataViewFilter, $"Unable to determine transform component for {entityType.Name}" );
            }

            return component.GetExpression( service, parameterExpression, whereExpression );
        }

        /// <summary>
        /// Gets the query.
        /// </summary>
        /// <returns></returns>
        public IQueryable<IEntity> GetQuery()
        {
            return GetQuery( null );
        }

        /// <summary>
        /// Gets the query.
        /// </summary>
        /// <param name="dataViewGetQueryArgs">The data view get query arguments.</param>
        /// <returns></returns>
        /// <exception cref="Rock.Reporting.RockReportingException">
        /// Unable to determine DbContext for {this}
        /// or
        /// Unable to determine ServiceInstance for {this}
        /// or
        /// Unable to determine IService.Get for {this}
        /// </exception>
        public IQueryable<IEntity> GetQuery( DataViewGetQueryArgs dataViewGetQueryArgs )
        {
            dataViewGetQueryArgs = dataViewGetQueryArgs ?? new DataViewGetQueryArgs();

            var dbContext = dataViewGetQueryArgs.DbContext;
            if ( dbContext == null )
            {
                dbContext = this.GetDbContext();
            }

            IService serviceInstance = this.GetServiceInstance( dbContext );
            if ( serviceInstance == null )
            {
                var entityTypeCache = EntityTypeCache.Get( this.EntityTypeId ?? 0 );
                throw new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) this.DataViewFilter, $"Unable to determine ServiceInstance from DataView EntityType {entityTypeCache} for {this}" );
            }

            var databaseTimeoutSeconds = dataViewGetQueryArgs.DatabaseTimeoutSeconds;
            if ( databaseTimeoutSeconds.HasValue )
            {
                dbContext.Database.SetCommandTimeout( databaseTimeoutSeconds.Value );
            }

            var dataViewFilterOverrides = dataViewGetQueryArgs.DataViewFilterOverrides;
            ParameterExpression paramExpression = serviceInstance.ParameterExpression;
            Expression whereExpression = GetExpression( serviceInstance, paramExpression, dataViewFilterOverrides );

            var sortProperty = dataViewGetQueryArgs.SortProperty;

            if ( sortProperty == null )
            {
                // if no sorting is specified, just sort by Id
                sortProperty = new SortProperty { Direction = SortDirection.Ascending, Property = "Id" };
            }

            Type returnType = null;
            IQueryable<IEntity> dataViewQuery;
            var personEntityTypeId = EntityTypeCache.GetId<Rock.Model.Person>();
            if ( this.EntityTypeId.HasValue && this.EntityTypeId.Value == personEntityTypeId && serviceInstance is PersonService personService )
            {
                /* 05/25/2022 MDP

                We have a option in DataViews that are based on Person on whether Deceased individuals should be included. That requires the
                PersonService.Querable( bool includeDeceased ) method, so we'll use that.

                */

                returnType = typeof( Person );
                dataViewQuery = personService.Queryable( this.IncludeDeceased ).Where( paramExpression, whereExpression, sortProperty );
            }
            else
            {
                MethodInfo getMethod = serviceInstance.GetType().GetMethod( "Get", new Type[] { typeof( ParameterExpression ), typeof( Expression ), typeof( SortProperty ) } );
                if ( getMethod == null )
                {
                    throw new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) this.DataViewFilter, $"Unable to determine IService.Get for Report: {this}" );
                }

                // Get the specific, underlying IEntity type implementation (i.e. Group).
                var genericArgs = getMethod.ReturnType.GetGenericArguments();
                if ( genericArgs.Length > 0 )
                {
                    returnType = genericArgs.First();
                }

                dataViewQuery = getMethod.Invoke( serviceInstance, new object[] { paramExpression, whereExpression, sortProperty } ) as IQueryable<IEntity>;
            }

            // Add a comment to the query with the data view id for debugging.
            /*
                6/21/2023 - JPH

                When calling the TagWith() method without explicitly specifying the underlying IEntity implementation type,
                it will add a ParameterExpression of type IEntity to the query, which prevents the successful casting of the
                returned IQueryable<IEntity> to a specific IEntity implementation (i.e. IQueryable<Group>). Many callers of
                this GetQuery() method have a tendency to do exactly that: cast the resulting IQueryable to a specific type.
                Rather than change all of those callers' handling of this return type, we'll use reflection below to ensure
                we're passing the correct underlying type to the TagWith() method, so it doesn't handcuff our usage of the
                returned IQueryable.

                Reason: TagWith() in certain situations is causing query to be null
                (https://app.asana.com/0/474497188512037/1204855716691596/f)
             */
            if ( returnType != null )
            {
#if REVIEW_NET
                var tagWithMethod = typeof( EntityFrameworkQueryableExtensions ).GetMethod( nameof( EntityFrameworkQueryableExtensions.TagWith ) );
#else
                var tagWithMethod = typeof( TagWithExtensions ).GetMethod( "TagWith" );
#endif
                if ( tagWithMethod != null )
                {
                    tagWithMethod = tagWithMethod.MakeGenericMethod( returnType );
                    dataViewQuery = tagWithMethod.Invoke( null, new object[]
                    {
                        dataViewQuery,
                        $"Data View Id: {this.Id}" // Here is where we're specifying the "tag" to be added.
                    } ) as IQueryable<IEntity>;
                }
            }

            return dataViewQuery;
        }

        #region ICacheable

        /// <inheritdoc/>
        public void UpdateCache( EntityState entityState, Data.DbContext dbContext )
        {
            DataViewCache.UpdateCachedEntity( Id, entityState );
        }

        /// <inheritdoc/>
        public IEntityCache GetCacheObject()
        {
            return DataViewCache.Get( Id );
        }

        #endregion ICacheable
    }
}
