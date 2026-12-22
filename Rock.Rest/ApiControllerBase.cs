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
using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.ServiceModel.Channels;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Http;
using System.Web.Http.Controllers;
using System.Web.Http.OData;

using Microsoft.Extensions.DependencyInjection;

#if REVIEW_NET
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
#endif

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Web.Cache;

#if NETFRAMEWORK
using System.Web.Http.Results;

using IActionResult = System.Web.Http.IHttpActionResult;
#endif

namespace Rock.Rest
{
    /*
     * NOTE: We could have inherited from System.Web.Http.OData.ODataController, but that changes
     * the response format from vanilla REST to OData format. That breaks existing Rock Rest clients.
     *
     */

    /// <summary>
    /// Base ApiController for Rock REST endpoints
    /// Supports ODataV3 Queries and ODataRouting
    /// </summary>
    /// <seealso cref="System.Web.Http.ApiController" />
#if REVIEW_NET
    public class ApiControllerBase : ControllerBase
#else
    [ODataRouting]
    public class ApiControllerBase : ApiController
#endif
    {
        /// <summary>
        /// Gets the rock request context that describes the current request
        /// being made.
        /// </summary>
        /// <value>
        /// The rock request context that describes the current request
        /// being made.
        /// </value>
#if REVIEW_NET
        public RockRequestContext RockRequestContext => RockRequestContextAccessor.Current;
#else
        public RockRequestContext RockRequestContext { get; private set; }

        /// <inheritdoc/>
        public override Task<HttpResponseMessage> ExecuteAsync( HttpControllerContext controllerContext, CancellationToken cancellationToken )
        {
            if ( controllerContext.Request.Properties["RockServiceProvider"] is IServiceProvider serviceProvider )
            {
                RockRequestContext = serviceProvider.GetRequiredService<IRockRequestContextAccessor>().RockRequestContext;
            }

            return base.ExecuteAsync( controllerContext, cancellationToken );
        }
#endif

        /// <summary>
        /// Gets the currently logged in Person
        /// </summary>
        /// <returns></returns>
        protected virtual Rock.Model.Person GetPerson()
        {
            return GetPerson( null );
        }

        /// <summary>
        /// Gets the currently logged in Person.
        /// </summary>
        /// <remarks>
        /// Resolves the current person from the request's
        /// <see cref="RockRequestContext"/>, which is the canonical authority
        /// under the PersonSession model. The legacy `rckipid=`
        /// identity-prefix branch is gone (under the new model the `.ROCK`
        /// cookie no longer embeds the rckipid in the identity name; the
        /// user-token flow is handled by
        /// `PersonSessionService.ProcessImpersonationToken`, which converts
        /// the token into a UserToken `PersonSession` and a standard
        /// new-format cookie). A separate manual follow-up updates
        /// `RockRequestContext.CurrentPerson` to source from the resolved
        /// `PersonSession` rather than from `CurrentUser?.Person`, after
        /// which this method works correctly for all session types including
        /// UserToken sessions that have no concrete `UserLogin`.
        /// </remarks>
        /// <param name="controller">The ApiController instance that is looking up the current person.</param>
        /// <param name="rockContext">The rock context. Retained for signature compatibility; no longer used by this method.</param>
        /// <returns>The current <see cref="Person"/>, or <c>null</c> when the request is anonymous.</returns>
#if REVIEW_NETFRAMEWORK
        internal static Rock.Model.Person GetPerson( ApiController controller, RockContext rockContext )
#else
        internal static Rock.Model.Person GetPerson( ControllerBase controller, RockContext rockContext )
#endif
        {
#if REVIEW_NETFRAMEWORK
            if ( controller.Request.Properties.Keys.Contains( "Person" ) )
            {
                return controller.Request.Properties["Person"] as Person;
            }
#endif

            var person = ( controller as ApiControllerBase )?.RockRequestContext?.CurrentPerson;
            if ( person != null )
            {
#if REVIEW_NETFRAMEWORK
                controller.Request.Properties.Add( "Person", person );
#endif
                return person;
            }

            return null;
        }

        /// <summary>
        /// Gets the currently logged in Person
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns></returns>
        protected virtual Rock.Model.Person GetPerson( RockContext rockContext )
        {
            return GetPerson( this, rockContext );
        }

        /// <summary>
        /// Gets the primary person alias of the currently logged in person
        /// </summary>
        /// <returns></returns>
        protected virtual Rock.Model.PersonAlias GetPersonAlias()
        {
            return GetPersonAlias( null );
        }

        /// <summary>
        /// Gets the primary person alias of the currently logged in person
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns></returns>
        protected virtual Rock.Model.PersonAlias GetPersonAlias( RockContext rockContext )
        {
            var person = GetPerson( rockContext );
            if ( person != null )
            {
                return person.PrimaryAlias;
            }

            return null;
        }

        /// <summary>
        /// Gets the primary person alias ID of the currently logged in person
        /// </summary>
        /// <returns></returns>
        protected virtual int? GetPersonAliasId()
        {
            return GetPersonAliasId( null );
        }

        /// <summary>
        /// Gets the primary person alias ID of the currently logged in person
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns></returns>
        protected virtual int? GetPersonAliasId( RockContext rockContext )
        {
            var currentPersonAlias = GetPersonAlias( rockContext );
            return currentPersonAlias == null ? ( int? ) null : currentPersonAlias.Id;
        }

        /// <summary>
        /// Determines whether the current person has is authorized for the
        /// security action on the current controller action. This will return
        /// <c>false</c> if the current rest action does not have a
        /// <see cref="SystemGuid.RestActionGuidAttribute"/>.
        /// </summary>
        /// <param name="securityAction">The security action to be authorized.</param>
        /// <returns><c>true</c> if the current person has access; otherwise, <c>false</c>.</returns>
        protected bool IsCurrentPersonAuthorized( string securityAction )
        {
#if REVIEW_NETFRAMEWORK
            if ( ActionContext.ActionDescriptor is ReflectedHttpActionDescriptor actionDescriptor )
            {
                var restGuid = actionDescriptor.MethodInfo.GetCustomAttribute<SystemGuid.RestActionGuidAttribute>()?.Guid;

                if ( restGuid.HasValue )
                {
                    var restAction = RestActionCache.Get( restGuid.Value );

                    return restAction?.IsAuthorized( securityAction, RockRequestContext.CurrentPerson ) ?? false;
                }
            }
#else
            var restGuid = ControllerContext.ActionDescriptor.MethodInfo.GetCustomAttribute<SystemGuid.RestActionGuidAttribute>()?.Guid;

            if ( restGuid.HasValue )
            {
                var restAction = RestActionCache.Get( restGuid.Value );

                return restAction?.IsAuthorized( securityAction, RockRequestContext.CurrentPerson ) ?? false;
            }
#endif

            return false;
        }

        /// <summary>
        /// Determines whether the person may launch workflows of the workflow type.
        /// VIEW on the workflow type (or its category) is the launch right, the same
        /// rule used by the Workflow Entry and Workflow Launch blocks.
        /// </summary>
        /// <param name="workflowType">The workflow type to be launched.</param>
        /// <param name="person">The person launching the workflow, or <c>null</c> for an anonymous caller.</param>
        /// <returns><c>true</c> if the person may launch the workflow type; otherwise, <c>false</c>.</returns>
        protected static bool CanLaunchWorkflowType( Rock.Security.ISecured workflowType, Rock.Model.Person person )
        {
            return workflowType != null && workflowType.IsAuthorized( Rock.Security.Authorization.VIEW, person );
        }

        /// <summary>
        /// The navigation properties of each entity type that can carry related records, cached
        /// because they are read on every POST.
        /// </summary>
        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _relatedRecordPropertiesByType = new ConcurrentDictionary<Type, PropertyInfo[]>();

        /// <summary>
        /// Gets the name of the first navigation property on the entity that holds a related
        /// record which is not tracked by the context. Adding the entity to the context would
        /// insert that related record too, without any authorization check of its own.
        /// </summary>
        /// <param name="entity">The posted entity that is about to be added.</param>
        /// <param name="context">The context the entity will be added to, or <c>null</c> if it will be added to a new context.</param>
        /// <param name="isCollectionAllowed">Returns <c>true</c> if the related records in the named collection may be inserted with the entity. May be <c>null</c>.</param>
        /// <returns>The property name, or <c>null</c> if no untracked related records were found.</returns>
        internal static string GetUntrackedRelatedEntityPropertyName( object entity, DbContext context, Func<string, bool> isCollectionAllowed )
        {
            // Only a top level collection may be allowed, and nothing below it.
            return GetUntrackedRelatedEntityPath( entity, context, ( path, isCollection ) => isCollection
                && !path.Contains( "." )
                && isCollectionAllowed?.Invoke( path ) == true );
        }

        /// <summary>
        /// Gets the path of the first navigation property in the entity's graph that holds a
        /// related record which is not tracked by the context. Adding the entity to the context
        /// would insert that related record too, without any authorization check of its own.
        /// </summary>
        /// <param name="entity">The posted entity that is about to be added.</param>
        /// <param name="context">The context the entity will be added to, or <c>null</c> if it will be added to a new context.</param>
        /// <param name="isRelatedEntityAllowed">
        /// Returns <c>true</c> if the related records at the path (such as <c>FinancialTransaction.TransactionDetails</c>)
        /// may be inserted with the entity. The second argument is <c>true</c> if the property is a collection.
        /// Allowed records are checked the same way with this predicate. May be <c>null</c>.
        /// </param>
        /// <returns>The property path, or <c>null</c> if no untracked related records were found.</returns>
        internal static string GetUntrackedRelatedEntityPath( object entity, DbContext context, Func<string, bool, bool> isRelatedEntityAllowed )
        {
            return GetUntrackedRelatedEntityPath( entity, context, isRelatedEntityAllowed, string.Empty );
        }

        /// <summary>
        /// Gets the path of the first navigation property in the entity's graph that holds a
        /// related record which is not tracked by the context.
        /// </summary>
        /// <param name="entity">The entity to check.</param>
        /// <param name="context">The context the entity will be added to, or <c>null</c> if it will be added to a new context.</param>
        /// <param name="isRelatedEntityAllowed">Returns <c>true</c> if the related records at the path may be inserted. May be <c>null</c>.</param>
        /// <param name="pathPrefix">The path of the entity from the posted entity, ending with a period, or empty for the posted entity.</param>
        /// <returns>The property path, or <c>null</c> if no untracked related records were found.</returns>
        private static string GetUntrackedRelatedEntityPath( object entity, DbContext context, Func<string, bool, bool> isRelatedEntityAllowed, string pathPrefix )
        {
            if ( entity == null )
            {
                return null;
            }

            foreach ( var property in GetRelatedRecordProperties( entity.GetType() ) )
            {
                var value = property.GetValue( entity );

                if ( value == null )
                {
                    continue;
                }

                var path = pathPrefix + property.Name;

                if ( IsMappedEntityType( property.PropertyType ) )
                {
                    if ( IsTrackedEntity( value, context ) )
                    {
                        continue;
                    }

                    if ( isRelatedEntityAllowed?.Invoke( path, false ) != true )
                    {
                        return path;
                    }

                    // An allowed record may still not carry related records of its own.
                    var childPath = GetUntrackedRelatedEntityPath( value, context, isRelatedEntityAllowed, path + "." );
                    if ( childPath != null )
                    {
                        return childPath;
                    }

                    continue;
                }

                var isAllowed = isRelatedEntityAllowed?.Invoke( path, true ) == true;

                foreach ( var relatedItem in ( ( IEnumerable ) value ).Cast<object>() )
                {
                    if ( relatedItem == null || IsTrackedEntity( relatedItem, context ) )
                    {
                        continue;
                    }

                    if ( !isAllowed )
                    {
                        return path;
                    }

                    // An allowed child may still not carry related records of its own.
                    var childPath = GetUntrackedRelatedEntityPath( relatedItem, context, isRelatedEntityAllowed, path + "." );
                    if ( childPath != null )
                    {
                        return childPath;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Clears the created and modified person and date values, and the already updated flag,
        /// on a posted entity and on every related record posted with it that is not tracked by
        /// the context. Rock then sets them from the signed-in person when the records are saved.
        /// Call this after the related records have been checked, so only allowed records remain.
        /// </summary>
        /// <param name="entity">The posted entity that is about to be added.</param>
        /// <param name="context">The context the entity will be added to, or <c>null</c> if it will be added to a new context.</param>
        protected static void ClearAuditValues( object entity, DbContext context )
        {
            /*
                11/16/2026 - MSE

                Rock keeps the created and modified values a client posted, for the posted record
                and for every related record inserted with it (such as TransactionDetails or
                PhoneNumbers). This walks the posted graph the same way the related record check
                does. Records already tracked by the context are not inserted, so they are left alone.

                Reason: Clients must not choose who authored or modified a record, or when.
            */
            if ( entity == null )
            {
                return;
            }

            if ( entity is IModel model )
            {
                model.CreatedByPersonAliasId = null;
                model.ModifiedByPersonAliasId = null;
                model.CreatedDateTime = null;
                model.ModifiedDateTime = null;
                model.ModifiedAuditValuesAlreadyUpdated = false;
            }

            foreach ( var property in GetRelatedRecordProperties( entity.GetType() ) )
            {
                var value = property.GetValue( entity );

                if ( value == null )
                {
                    continue;
                }

                if ( IsMappedEntityType( property.PropertyType ) )
                {
                    if ( !IsTrackedEntity( value, context ) )
                    {
                        ClearAuditValues( value, context );
                    }

                    continue;
                }

                foreach ( var relatedItem in ( ( IEnumerable ) value ).Cast<object>() )
                {
                    if ( relatedItem != null && !IsTrackedEntity( relatedItem, context ) )
                    {
                        ClearAuditValues( relatedItem, context );
                    }
                }
            }
        }

        /// <summary>
        /// Determines whether the property is a navigation property that holds a related
        /// record or a collection of related records.
        /// </summary>
        /// <remarks>
        /// This is broader than <see cref="Utility.ExcludeNavigationPropertiesContractResolver.IsNavigationPropertyType(Type)"/>,
        /// which only looks for <see cref="IEntity"/> and cache types.
        /// </remarks>
        /// <param name="property">The property.</param>
        /// <returns><c>true</c> if the property is a navigation property; otherwise <c>false</c>.</returns>
        internal static bool IsNavigationProperty( PropertyInfo property )
        {
            if ( property == null || !property.CanWrite || property.GetIndexParameters().Length != 0 )
            {
                return false;
            }

            return IsMappedEntityType( property.PropertyType )
                || IsMappedEntityType( GetCollectionItemType( property.PropertyType ) );
        }

        /// <summary>
        /// Determines whether the type is a database entity, which EF inserts when it is
        /// reachable from an entity being added.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <returns><c>true</c> if the type is a database entity; otherwise <c>false</c>.</returns>
        internal static bool IsMappedEntityType( Type type )
        {
            /*
                10/15/2026 - MSE

                Some mapped tables (such as GroupLocationScheduleConfig and AnalyticsSourceDate)
                do not implement IEntity, so any class with a [Table] attribute is also treated
                as an entity. EF metadata is not used because the v2 API has no context at this
                point and the check must stay cheap.

                Reason: Catch every related record that EF would insert.
            */
            return type != null
                && type.IsClass
                && ( typeof( IEntity ).IsAssignableFrom( type ) || System.Attribute.IsDefined( type, typeof( TableAttribute ), true ) );
        }

        /// <summary>
        /// Gets the navigation properties of the entity type that are saved to the database.
        /// </summary>
        /// <param name="type">The entity type.</param>
        /// <returns>The navigation properties.</returns>
        private static PropertyInfo[] GetRelatedRecordProperties( Type type )
        {
            return _relatedRecordPropertiesByType.GetOrAdd( type, t => t.GetProperties( BindingFlags.Public | BindingFlags.Instance )
                .Where( p => IsNavigationProperty( p ) && !System.Attribute.IsDefined( p, typeof( NotMappedAttribute ), true ) )
                .ToArray() );
        }

        /// <summary>
        /// Gets the item type of a generic collection or array type.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <returns>The item type, or <c>null</c> if the type is not a collection.</returns>
        private static Type GetCollectionItemType( Type type )
        {
            if ( type.IsArray )
            {
                return type.GetElementType();
            }

            if ( type.IsGenericType && typeof( IEnumerable ).IsAssignableFrom( type ) && type.GetGenericArguments().Length == 1 )
            {
                return type.GetGenericArguments()[0];
            }

            return null;
        }

        /// <summary>
        /// Determines whether the entity is tracked by the context, which means adding a
        /// related entity will not insert it.
        /// </summary>
        /// <param name="entity">The entity.</param>
        /// <param name="context">The context, or <c>null</c>.</param>
        /// <returns><c>true</c> if the entity is tracked by the context; otherwise <c>false</c>.</returns>
        private static bool IsTrackedEntity( object entity, DbContext context )
        {
#if REVIEW_NETFRAMEWORK
            return context != null && context.Entry( entity ).State != System.Data.Entity.EntityState.Detached;
#else
            return context != null && context.Entry( entity ).State != Microsoft.EntityFrameworkCore.EntityState.Detached;
#endif
        }

        #region .NET Core compatible methods

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Returns a response object to indicate that no content was generated.
        /// </summary>
        /// <returns>The response object.</returns>
        protected IActionResult NoContent()
        {
            return new StatusCodeResult( HttpStatusCode.NoContent, this );
        }

        /// <summary>
        /// Creates a not found response with the given error message.
        /// </summary>
        /// <param name="errorMessage">The error message.</param>
        /// <returns>The response object.</returns>
        protected IActionResult NotFound( string errorMessage )
        {
            var error = new HttpError( errorMessage );

            return new NegotiatedContentResult<HttpError>( HttpStatusCode.NotFound, error, this );
        }

        /// <summary>
        /// Creates an unauthorized response with the given error message.
        /// </summary>
        /// <param name="errorMessage">The error message.</param>
        /// <returns>The response object.</returns>
        protected IActionResult Unauthorized( string errorMessage )
        {
            var error = new HttpError( errorMessage );

            return new NegotiatedContentResult<HttpError>( HttpStatusCode.Unauthorized, error, this );
        }

        /// <summary>
        /// Creates an internals erver error response with the given error message.
        /// </summary>
        /// <param name="errorMessage">The error message.</param>
        /// <returns>The response object.</returns>
        protected IActionResult InternalServerError( string errorMessage )
        {
            var error = new HttpError( errorMessage );

            return new NegotiatedContentResult<HttpError>( HttpStatusCode.InternalServerError, error, this );
        }
#endif

        #endregion
    }
}
