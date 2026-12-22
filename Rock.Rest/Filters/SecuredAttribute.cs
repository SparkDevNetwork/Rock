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
using System.Net;
using System.Net.Http;
using System.ServiceModel.Channels;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;

#if REVIEW_NET
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

using HttpActionContext = Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext;
#endif

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Rest.Filters
{
    /// <summary>
    /// <para>
    /// Checks to see if the logged-in person has authorization to access the
    /// API endpoint. If no security action is specified, then it will be
    /// determined by the HTTP verb (GET = VIEW, all others = EDIT).
    /// </para>
    /// <para>
    /// If multipile security actions are specified, then the person only needs
    /// to have authorization for one of the actions to access the endpoint.
    /// </para>
    /// </summary>
#if REVIEW_NET
    public class SecuredAttribute : System.Attribute, IAsyncActionFilter
    {
#else
    public class SecuredAttribute : ActionFilterAttribute
    {
#endif
        /// <summary>
        /// The security actions that will be checked when authorizing the request.
        /// If this is empty then it will be automatically determined by the HTTP verb.
        /// </summary>
        public IReadOnlyCollection<string> SecurityActions { get; }

        /// <summary>
        /// The security action that will be checked when authorizing the request.
        /// If this is null or an empty string then it will be automatically
        /// determined by the HTTP verb.
        /// </summary>
        [Obsolete( "Use SecurityActions instead." )]
        [RockObsolete( "19.0" )]
        public string SecurityAction => SecurityActions.FirstOrDefault();

        /// <summary>
        /// Creates a new instance of <see cref="SecuredAttribute"/> that
        /// automatically detects the security action based on the HTTP verb
        /// of the request.
        /// </summary>
        public SecuredAttribute()
        {
            SecurityActions = Array.Empty<string>();
        }

        /// <summary>
        /// Creates a new instance of <see cref="SecuredAttribute"/> that
        /// uses the specified security action when authorizing the request.
        /// </summary>
        /// <param name="securityAction">The security action such as VIEW or EDIT.</param>
        public SecuredAttribute( string securityAction )
        {
            SecurityActions = new[] { securityAction };
        }

        /// <summary>
        /// Creates a new instance of <see cref="SecuredAttribute"/> that
        /// uses the specified security actions when authorizing the request.
        /// If any one of the actions is authorized then the request will proceed.
        /// </summary>
        /// <param name="securityActions">The security actions such as VIEW or EDIT.</param>
        public SecuredAttribute( params string[] securityActions )
        {
            SecurityActions = securityActions ?? Array.Empty<string>();
        }

#if REVIEW_NET
        /// <summary>
        /// Called before the action method is invoked.
        /// </summary>
        /// <param name="actionContext">The action context.</param>
        /// <param name="next">The delegate that executes the rest of the pipeline.</param>
        /// <returns>A task that represents the operation.</returns>
        public async Task OnActionExecutionAsync( ActionExecutingContext actionContext, ActionExecutionDelegate next )
        {
            var person = RockRequestContextAccessor.Current?.CurrentPerson;
            var actionMethod = actionContext.HttpContext.Request.Method;
            var item = GetSecuredItem( actionContext, actionMethod );
            var authorized = IsAuthorized( item, person, actionMethod, actionContext );

            if ( !authorized )
            {
                actionContext.Result = new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                return;
            }

            await next();
        }

#else
        /// <summary>
        /// Occurs before the action method is invoked.
        /// </summary>
        /// <param name="actionContext">The action context.</param>
        public override void OnActionExecuting( HttpActionContext actionContext )
        {
            var person = GetPerson( actionContext );
            var actionMethod = actionContext.Request.Method.Method;
            var item = GetSecuredItem( actionContext, actionMethod );
            var authorized = IsAuthorized( item, person, actionMethod, actionContext );

            if ( !authorized )
            {
                actionContext.Response = new HttpResponseMessage( HttpStatusCode.Unauthorized );
            }
        }

        /// <summary>
        /// Gets the <see cref="Person"/> that the current request is authorized as.
        /// Returns the person already attached to the request when one is present;
        /// otherwise resolves it from the <see cref="RockRequestContext"/> (established
        /// earlier in the pipeline by the PersonSession resolution), caches it on the
        /// request, and mirrors it onto the current <see cref="System.Web.HttpContext"/>
        /// so the model save hooks can attribute changes to the correct person.
        /// </summary>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <returns>The current <see cref="Person"/>, or <c>null</c> when the request is anonymous.</returns>
        private static Person GetPerson( HttpActionContext actionContext )
        {
            if ( actionContext.Request.Properties.Keys.Contains( "Person" ) )
            {
                return actionContext.Request.Properties["Person"] as Person;
            }

            /*
                9/4/26 - CLAUDE

                Under the PersonSession model the current person is resolved earlier in
                the pipeline - from the .ROCK cookie in Application_PostMapRequestHandler,
                or from the apikey/JWT/OIDC credential in AuthenticateAttribute - and
                exposed on the RockRequestContext. Sourcing it here, rather than
                re-resolving from the request principal as this filter previously did,
                also covers impersonation and UserToken sessions, which set CurrentPerson
                without setting a principal. The legacy rckipid identity-name branch is
                gone; impersonation tokens are converted to sessions by
                PersonSessionService.ProcessImpersonationToken. The PIN-authentication
                guard that lived here moved to AuthenticateAttribute, alongside the
                credential resolution it protects.

                Reason: Person resolution is now owned by the PersonSession pipeline.
            */
            var person = AuthenticateAttribute.TryGetRequestContext( actionContext )?.CurrentPerson;

            actionContext.Request.Properties.Add( "Person", person );

            /* 12/12/2019 BJW
             *
             * Setting this current person item was only done in put, post, and patch in the ApiController
             * class. Set it here so that it is always set for all methods, including delete. This enhances
             * history logging done in the pre and post save model hooks (when the pre-save event is called
             * we can access DbContext.GetCurrentPersonAlias and log who deleted the record).
             *
             * Task: https://app.asana.com/0/1120115219297347/1153140643799337/f
             */
            System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", person );

            return person;
        }
#endif

        /// <summary>
        /// Gets the <see cref="ISecured"/> item that authorization is checked against
        /// for the current request. This is the matching <see cref="RestAction"/> when
        /// one exists in the database, falling back to the <see cref="RestController"/>,
        /// and finally to a new empty <see cref="RestController"/> when neither is found.
        /// </summary>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <param name="actionMethod">The HTTP method of the request (e.g. GET, POST) used to identify the action.</param>
        /// <returns>The <see cref="ISecured"/> item to authorize against. Never <c>null</c>.</returns>
        private static ISecured GetSecuredItem( HttpActionContext actionContext, string actionMethod )
        {
#if REVIEW_NET
            var reflectedHttpActionDescriptor = ( ControllerActionDescriptor ) actionContext.ActionDescriptor;

            var controller = reflectedHttpActionDescriptor;
            var controllerClassName = controller.ControllerTypeInfo.FullName;
#else
            var reflectedHttpActionDescriptor = ( ReflectedHttpActionDescriptor ) actionContext.ActionDescriptor;

            var controller = actionContext.ActionDescriptor.ControllerDescriptor;
            var controllerClassName = controller.ControllerType.FullName;
#endif

            var apiId = RestControllerService.GetApiId( reflectedHttpActionDescriptor.MethodInfo, actionMethod, controller.ControllerName, out Guid? restActionGuid );
            ISecured item;
            if ( restActionGuid.HasValue )
            {
                item = RestActionCache.Get( restActionGuid.Value );
            }
            else
            {
#pragma warning disable CS0618 // Type or member is obsolete
                item = RestActionCache.Get( apiId );
#pragma warning restore CS0618 // Type or member is obsolete
            }

            if ( item == null )
            {
                // if there isn't a RestAction in the database, use the Controller as the secured item
                item = RestControllerCache.Get( controllerClassName );
                if ( item == null )
                {
                    item = new RestController();
                }
            }

            return item;
        }

        /// <summary>
        /// Determines whether the specified <paramref name="person"/> is authorized for
        /// the request. When no <see cref="SecurityActions"/> were specified, the action
        /// is inferred from the HTTP verb (GET = VIEW, all others = EDIT). The person is
        /// authorized when they are authorized for any one of the actions. As a fallback,
        /// a Mobile App request (identified by its headers) is authorized when the
        /// application itself has been granted access.
        /// </summary>
        /// <param name="item">The <see cref="ISecured"/> item to authorize against.</param>
        /// <param name="person">The <see cref="Person"/> to authorize, or <c>null</c> for an anonymous request.</param>
        /// <param name="actionMethod">The HTTP method of the request, used to infer the security action when none is specified.</param>
        /// <param name="actionContext">The context that describes the API action request.</param>
        /// <returns><c>true</c> if the request is authorized; otherwise, <c>false</c>.</returns>
        private bool IsAuthorized( ISecured item, Person person, string actionMethod, HttpActionContext actionContext )
        {
            var actions = SecurityActions;

            if ( actions.Count == 0 )
            {
                var action = actionMethod.Equals( "GET", StringComparison.OrdinalIgnoreCase ) ?
                    Security.Authorization.VIEW : Security.Authorization.EDIT;

                actions = new[] { action };
            }

            if ( actions.Any( action => item.IsAuthorized( action, person ) ) )
            {
                return true;
            }

#if REVIEW_NET
            if ( actionContext.HttpContext.Request.Headers.ContainsKey( "X-Rock-App-Id" ) && actionContext.HttpContext.Request.Headers.ContainsKey( "X-Rock-Mobile-Api-Key" ) )
#else
            if ( actionContext.Request.Headers.Contains( "X-Rock-App-Id" ) && actionContext.Request.Headers.Contains( "X-Rock-Mobile-Api-Key" ) )
#endif
            {
                // Normal authorization failed, but this is a Mobile App request so check
                // if the application itself has been given permission.
#if REVIEW_NET
                var appId = actionContext.HttpContext.Request.Headers["X-Rock-App-Id"].First().AsIntegerOrNull();
                var mobileApiKey = actionContext.HttpContext.Request.Headers["X-Rock-Mobile-Api-Key"].First();
#else
                var appId = actionContext.Request.Headers.GetValues( "X-Rock-App-Id" ).First().AsIntegerOrNull();
                var mobileApiKey = actionContext.Request.Headers.GetValues( "X-Rock-Mobile-Api-Key" ).First();
#endif

                if ( appId.HasValue )
                {
                    using ( var rockContext = RockApp.Current.CreateRockContext() )
                    {
                        var appUser = Mobile.MobileHelper.GetMobileApplicationUser( appId.Value, mobileApiKey, rockContext );

                        if ( appUser != null && actions.Any( action => item.IsAuthorized( action, appUser.Person ) ) )
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }
}
