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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Blocks;
using Rock.Data;
using Rock.Model;
using Rock.Rest.Filters;
using Rock.Utility.CaptchaApi;
using Rock.ViewModels.Blocks;
using Rock.Web.Cache;
using Rock.Security;
using Rock.Configuration;

#if REVIEW_NET
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
#endif

#if NETFRAMEWORK
using BadRequestErrorMessageResult = System.Web.Http.Results.BadRequestErrorMessageResult;
using FromBodyAttribute = System.Web.Http.FromBodyAttribute;
using HttpPostAttribute = System.Web.Http.HttpPostAttribute;
using IActionResult = System.Web.Http.IHttpActionResult;
using NakedBodyAttribute = System.Web.Http.NakedBodyAttribute;
using NotFoundResult = System.Web.Http.Results.NotFoundResult;
using OkResult = System.Web.Http.Results.OkResult;
using RoutePrefixAttribute = System.Web.Http.RoutePrefixAttribute;
using RouteAttribute = System.Web.Http.RouteAttribute;
using StatusCodeResult = System.Web.Http.Results.StatusCodeResult;
#else
using RoutePrefixAttribute = Microsoft.AspNetCore.Mvc.RouteAttribute;
#endif

namespace Rock.Rest.v2
{
    /// <summary>
    /// API controller for the /api/v2/BlockActions endpoints.
    /// </summary>
    /// <seealso cref="Rock.Rest.ApiControllerBase" />
    [RoutePrefix( "api/v2/blockactions" )]
    [Rock.SystemGuid.RestControllerGuid( "31D6B6FC-7740-483A-81D2-D62283F67C0A")]
    public class BlockActionsController : ApiControllerBase, BlockActionsController.IBlockActionsController
    {
        internal interface IBlockActionsController
        {

        }
        #region Fields

        /// <summary>
        /// The service provider for this instance.
        /// </summary>
        private readonly IServiceProvider _serviceProvider;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="BlockActionsController"/> class.
        /// </summary>
        /// <param name="serviceProvider">The service provider for this instance.</param>
        public BlockActionsController( IServiceProvider serviceProvider )
        {
            _serviceProvider = serviceProvider;
        }

        #endregion

        #region API Methods

        /// <summary>
        /// Executes an action handler on a specific block.
        /// </summary>
        /// <param name="pageGuid">The page unique identifier.</param>
        /// <param name="blockGuid">The block unique identifier.</param>
        /// <param name="actionName">Name of the action.</param>
        /// <param name="parameters">The parameters.</param>
        /// <returns></returns>
        [HttpPost]
        [Route( "{pageGuid:guid}/{blockGuid:guid}/{actionName}" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [Rock.SystemGuid.RestActionGuid( "05EAF919-0D36-496E-8924-88DC50A9CD8E" )]
#if REVIEW_NETFRAMEWORK
        public async Task<IActionResult> BlockActionAsPost( Guid pageGuid, Guid blockGuid, string actionName, [NakedBody] string parameters )
        {
#else
        public async Task<IActionResult> BlockActionAsPost( Guid pageGuid, Guid blockGuid, string actionName )
        {
            string parameters;

            using ( var reader = new StreamReader( HttpContext.Request.Body ) )
            {
                parameters = await reader.ReadToEndAsync();
            }
#endif
            if ( parameters == string.Empty )
            {
                return await ProcessAction( this, pageGuid, blockGuid, actionName, null, _serviceProvider );
            }

            //
            // We have to manually parse the JSON data, otherwise any strings
            // that look like dates get converted to Date objects. This causes
            // problems because then when we later stuff that Date object into
            // an actual string, the format has been changed. This happens, for
            // example, with Attribute Values.
            //
            using ( var stringReader = new StringReader( parameters ) )
            {
                using ( var jsonReader = new JsonTextReader( stringReader ) { DateParseHandling = DateParseHandling.None } )
                {
                    var parameterToken = JToken.ReadFrom( jsonReader );

                    return await ProcessAction( this, pageGuid, blockGuid, actionName, parameterToken, _serviceProvider );
                }
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Processes the action.
        /// </summary>
        /// <param name="controller">The API controller that initiated this action.</param>
        /// <param name="pageGuid">The page unique identifier.</param>
        /// <param name="blockGuid">The block unique identifier.</param>
        /// <param name="actionName">Name of the action.</param>
        /// <param name="parameters">The parameters.</param>
        /// <param name="serviceProvider">The provider of the services that will be used to process the action.</param>
        /// <returns>The result of the block action method.</returns>
        internal static async Task<IActionResult> ProcessAction( ApiControllerBase controller, Guid? pageGuid, Guid? blockGuid, string actionName, JToken parameters, IServiceProvider serviceProvider )
        {
            /*
                10/13/2026 - MSE

                Block actions only run from a POST. A GET can be started by a
                link or redirect from another site, and the browser still sends
                the SameSite=Lax authentication cookie with it, so a GET would
                run the action with the signed in person's rights. The GET
                routes were removed; this check also covers any route added later.

                Reason: Block actions could be run from a cross-site GET link (CSRF).
            */
#if REVIEW_NETFRAMEWORK
            if ( controller.Request.Method != HttpMethod.Post )
            {
                return new StatusCodeResult( HttpStatusCode.MethodNotAllowed, controller );
            }
#else
            if ( !HttpMethods.IsPost( controller.Request.Method ) )
            {
                return controller.StatusCode( StatusCodes.Status405MethodNotAllowed );
            }
#endif

            try
            {
                BlockCache blockCache = null;
                PageCache pageCache = null;

                //
                // Find the block.
                //
                if ( blockGuid.HasValue )
                {
                    blockCache = BlockCache.Get( blockGuid.Value );
                }

                if ( blockCache == null )
                {
#if REVIEW_NETFRAMEWORK
                    return new NotFoundResult( controller );
#else
                    return controller.NotFound();
#endif
                }

                // Find the page.
                if ( pageGuid.HasValue )
                {
                    pageCache = PageCache.Get( pageGuid.Value );
                }
                else
                {
                    // This can be removed once the obsolete API endpoints
                    // that allowed for sending an action to a block identifier
                    // without a page identifier are removed.
                    pageCache = blockCache.Page;
                }

                if ( blockCache == null || pageCache == null )
                {
#if REVIEW_NETFRAMEWORK
                    return new NotFoundResult( controller );
#else
                    return controller.NotFound();
#endif
                }
                
                // Matches how PageCache.Blocks gathers page, layout and site blocks.
                var isBlockOnPage = blockCache.PageId == pageCache.Id
                    || ( blockCache.LayoutId.HasValue && blockCache.LayoutId.Value == pageCache.LayoutId )
                    || ( blockCache.SiteId.HasValue && blockCache.SiteId.Value == pageCache.SiteId );

                if ( !isBlockOnPage )
                {
#if REVIEW_NETFRAMEWORK
                    return new NotFoundResult( controller );
#else
                    return controller.NotFound();
#endif
                }

                /*
                    10/28/26 - CLAUDE

                    A page-scoped UserToken (rckipid) session is checked against
                    its token's page on page loads only, so it could run the
                    block actions of any page its person can view. A block action
                    carries its page, so check it here. A miss ends the session
                    and clears the identity, and the permission checks below then
                    run the action as an anonymous visitor, the same as loading
                    that page would.

                    Reason: A page-scoped token must not reach another page's block actions.
                */
                var requestSession = controller.RockRequestContext?.PersonSession;

                if ( requestSession?.CreationSource == Enums.Security.PersonSessionCreationSource.UserToken )
                {
                    using ( var rockContext = RockApp.Current.CreateRockContext() )
                    {
                        new PersonSessionService( rockContext ).RevalidateUserTokenSession( controller.RockRequestContext, pageCache.Id );
                    }
                }

                if ( controller.RockRequestContext?.IsClientForbidden( pageCache ) == true )
                {
#if REVIEW_NETFRAMEWORK
                    return new StatusCodeResult( HttpStatusCode.Forbidden, controller );
#else
                    return controller.StatusCode( StatusCodes.Status403Forbidden );
#endif
                }

                //
                // Get the authenticated person and make sure it's cached.
                //
                var person = GetPerson( controller, null );
#if NETFRAMEWORK
                System.Web.HttpContext.Current.AddOrReplaceItem( "CurrentPerson", person );
#endif

                // Ensure the user has access to both the page and block. For
                // block permissions, we accept VIEW, EDIT, or ADMINISTRATE.
                // This is done on purpose so that we match the behavior of the
                // page rendering, which does the same.
                var canViewBlock = blockCache.IsAuthorized( Security.Authorization.VIEW, person )
                    || blockCache.IsAuthorized( Security.Authorization.EDIT, person )
                    || blockCache.IsAuthorized( Security.Authorization.ADMINISTRATE, person );

                if ( !pageCache.IsAuthorized( Security.Authorization.VIEW, person ) || !canViewBlock )
                {
#if REVIEW_NETFRAMEWORK
                    return new StatusCodeResult( HttpStatusCode.Unauthorized, controller );
#else
                    return controller.Unauthorized();
#endif
                }

                // Check if we need to apply rate limiting to this request.
                if ( pageCache.IsRateLimited )
                {
                    var canProcess = RateLimiterCache.CanProcessPage( pageCache.Id,
                        controller.RockRequestContext.ClientInformation.IpAddress,
                        TimeSpan.FromSeconds( pageCache.RateLimitPeriodDurationSeconds.Value ),
                        pageCache.RateLimitRequestPerPeriod.Value );

                    if ( !canProcess )
                    {
#if REVIEW_NETFRAMEWORK
                        return new StatusCodeResult( ( HttpStatusCode ) 429, controller );
#else
                        return controller.StatusCode( StatusCodes.Status429TooManyRequests );
#endif
                    }
                }

                //
                // Get the class that handles the logic for the block.
                //
                var blockCompiledType = blockCache.BlockType.GetCompiledType();
                var block = ActivatorUtilities.CreateInstance( serviceProvider, blockCompiledType );

                if ( !( block is Blocks.IRockBlockType rockBlock ) )
                {
#if REVIEW_NETFRAMEWORK
                    return new NotFoundResult( controller );
#else
                    return controller.NotFound();
#endif
                }

                var requestContext = controller.RockRequestContext;

                //
                // Set the basic block parameters.
                //
                rockBlock.BlockCache = blockCache;
                rockBlock.PageCache = pageCache;
                rockBlock.RequestContext = requestContext;

                if ( rockBlock is RockBlockType rockBlockType )
                {
                    rockBlockType.RockContext = serviceProvider.GetRequiredService<RockContext>();
                }

                var actionParameters = new Dictionary<string, JToken>( StringComparer.InvariantCultureIgnoreCase );

                //
                // Parse any posted parameter data.
                //
                if ( parameters != null )
                {
                    try
                    {
                        foreach ( var kvp in parameters.ToObject<Dictionary<string, JToken>>() )
                        {
                            if ( kvp.Key == "__context" )
                            {
                                var actionContext = kvp.Value.ToObject<BlockActionContextBag>();

                                // If we are given any page parameters then
                                // override the query string parameters. This
                                // is what allows mobile and obsidian blocks to
                                // pass in the original page parameters.
                                if ( actionContext?.PageParameters != null )
                                {
                                    rockBlock.RequestContext.SetPageParameters( actionContext.PageParameters );
                                }

                                // Restore the interaction session if we have one.
                                if ( actionContext?.SessionGuid != null )
                                {
                                    requestContext.SessionGuid = actionContext.SessionGuid.Value;
                                }

                                if ( ( actionContext?.InteractionGuid ).HasValue )
                                {
                                    requestContext.RelatedInteractionGuid = actionContext.InteractionGuid.Value;
                                }

                                /*
                                    02/22/2024 - JSC

                                    It's important that we perform the captcha
                                    validation even when the actionContext.Captcha
                                    is whitespace. Null indicates the captcha is
                                    not in use by the block, but an empty string
                                    indicates that the global configuration is missing.
                                    In the latter case we still need to return true
                                    so captcha doesn't fail when it's not configured.
                                */
                                if ( actionContext?.Captcha != null )
                                {
                                    rockBlock.RequestContext.IsCaptchaValid = await RockApp.Current.GetRequiredService<ICaptchaProvider>().IsTokenValidAsync( actionContext.Captcha );
                                }
                            }
                            else
                            {
                                actionParameters.AddOrReplace( kvp.Key, kvp.Value );
                            }
                        }
                    }
                    catch
                    {
#if REVIEW_NETFRAMEWORK
                        return new BadRequestErrorMessageResult( "Invalid parameter data.", controller );
#else
                        return controller.BadRequest( "Invalid parameter data." );
#endif
                    }
                }

                //
                // Parse any query string parameter data.
                //
#if REVIEW_NETFRAMEWORK
                foreach ( var q in controller.Request.GetQueryNameValuePairs() )
                {
                    actionParameters.AddOrReplace( q.Key, JToken.FromObject( q.Value.ToString() ) );
                }
#else
                foreach ( var q in controller.Request.Query )
                {
                    actionParameters.AddOrReplace( q.Key, JToken.FromObject( q.Value.ToString() ) );
                }
#endif

                /*
                    8/24/2026 - NA

                    Block-action requests don't go through RockPage, so the RockRequestContext
                    has no idea which named route (if any) was used to originally load the page
                    that hosts this block. Use the HTTP Referrer header, when present, to
                    reconstruct a PageReference for the page URL and carry its RouteId forward.
                    We only trust the referring reference when it resolves to the same page as
                    this block so a stale or unrelated referrer cannot poison the route lookup.

                    Reason: Allow GetCurrentPageUrl() to preserve the page's friendly
                    named route when rebuilding the current page URL from a block action.
                    https://github.com/SparkDevNetwork/Rock/issues/6988
                */
                Rock.Web.PageReference pageReference = null;
#if REVIEW_NETFRAMEWORK
                var referringUri = controller.Request?.Headers?.Referrer;
#else
                Uri.TryCreate( controller.Request?.Headers?.Referer.ToString(), UriKind.RelativeOrAbsolute, out var referringUri );
#endif
                if ( referringUri != null )
                {
                    try
                    {
#if REVIEW_NETFRAMEWORK
                        var applicationPath = System.Web.HttpContext.Current?.Request?.ApplicationPath;
#else
                        var applicationPath = "/";
#endif
                        var referringReference = new Rock.Web.PageReference( referringUri, applicationPath );

                        if ( referringReference.PageId == pageCache.Id && referringReference.RouteId > 0 )
                        {
                            pageReference = new Rock.Web.PageReference(
                                pageCache.Id,
                                referringReference.RouteId,
                                requestContext.GetPageParameters() as Dictionary<string, string> ?? new Dictionary<string, string>( requestContext.GetPageParameters() ) );
                        }
                    }
                    catch
                    {
                        // A malformed or unresolvable referer should not fail the block
                        // action; fall through and use the default page reference.
                    }
                }

                requestContext.PrepareRequestForPage( pageCache, pageReference );

                return await InvokeAction( controller, rockBlock, actionName, actionParameters, parameters );
            }
            catch ( Exception ex )
            {
#if REVIEW_NETFRAMEWORK
                ExceptionLogService.LogApiException( ex, controller.Request, GetPerson( controller, null )?.PrimaryAlias );

                return new System.Web.Http.Results.NegotiatedContentResult<System.Web.Http.HttpError>( HttpStatusCode.InternalServerError, new System.Web.Http.HttpError( ex.Message ), controller );
#else
                ExceptionLogService.LogException( ex );

                return new ObjectResult( ex.Message )
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
#endif
            }
        }

        /// <summary>
        /// Processes the specified block action.
        /// </summary>
        /// <param name="controller">The API controller that initiated this action.</param>
        /// <param name="block">The block.</param>
        /// <param name="actionName">Name of the action.</param>
        /// <param name="actionParameters">The action parameters.</param>
        /// <param name="bodyParameters">The posted body parameters.</param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException">actionName
        /// or
        /// actionData</exception>
        internal static async Task<IActionResult> InvokeAction( ApiControllerBase controller, Blocks.IRockBlockType block, string actionName, Dictionary<string, JToken> actionParameters, JToken bodyParameters )
        {
            // Parse the body content into our normal parameters.
            if ( bodyParameters != null )
            {
                try
                {
                    // Parse any posted parameter data, existing query string
                    // parameters take precedence.
                    foreach ( var kvp in bodyParameters.ToObject<Dictionary<string, JToken>>() )
                    {
                        actionParameters.TryAdd( kvp.Key, kvp.Value );
                    }
                }
                catch
                {
#if REVIEW_NETFRAMEWORK
                    return new BadRequestErrorMessageResult( "Invalid parameter data.", controller );
#else
                    return controller.BadRequest( "Invalid parameter data." );
#endif
                }
            }

            //
            // Find the action they requested. First search by name
            // and then further filter by any method constraint attributes.
            //
            var actions = block.GetType().GetMethods( BindingFlags.Instance | BindingFlags.Public )
                .Where( m => m.GetCustomAttribute<Blocks.BlockActionAttribute>()?.ActionName == actionName )
                .ToList();

            if ( actions.Count == 0 )
            {
#if REVIEW_NETFRAMEWORK
                return new NotFoundResult( controller );
#else
                return controller.NotFound();
#endif
            }

            var action = FindBestActionForParameters( actions, actionParameters );

            if ( action == null )
            {
                // This is an actual configuration error, so throw an error.
                throw new AmbiguousMatchException( "The request matched multiple actions." );
            }

            var methodParameters = action.GetParameters();
            var parameters = new List<object>();

            //
            // Go through each parameter and convert it to the proper type.
            //
            for ( int i = 0; i < methodParameters.Length; i++ )
            {
                // Check if this parameter is requesting it's content from the body.
                if ( methodParameters[i].GetCustomAttribute<FromBodyAttribute>() != null )
                {
                    if ( bodyParameters != null )
                    {
                        parameters.Add( bodyParameters.ToObject( methodParameters[i].ParameterType ) );
                    }
                    else if ( methodParameters[i].IsOptional )
                    {
                        parameters.Add( Type.Missing );
                    }
                    else
                    {
#if REVIEW_NETFRAMEWORK
                        return new BadRequestErrorMessageResult( $"Parameter '{methodParameters[i].Name}' is required.", controller );
#else
                        return controller.BadRequest( $"Parameter '{methodParameters[i].Name}' is required." );
#endif
                    }

                    continue;
                }

                var key = actionParameters.Keys.SingleOrDefault( k => k.ToLowerInvariant() == methodParameters[i].Name.ToLower() );

                if ( key != null )
                {
                    try
                    {
                        //
                        // If the target type is nullable and the action parameter is an empty
                        // string then consider it null. A GET query cannot have null values.
                        //
                        if ( Nullable.GetUnderlyingType( methodParameters[i].ParameterType ) != null )
                        {
                            if ( actionParameters[key].Type == JTokenType.String && actionParameters[key].ToString() == string.Empty )
                            {
                                parameters.Add( null );

                                continue;
                            }
                        }

                        parameters.Add( actionParameters[key].ToObject( methodParameters[i].ParameterType ) );
                    }
                    catch ( Exception ex )
                    {
                        System.Diagnostics.Debug.WriteLine( ex.Message );

#if REVIEW_NETFRAMEWORK
                        return new BadRequestErrorMessageResult( $"Parameter type mismatch for '{methodParameters[i].Name}'.", controller );
#else
                        return controller.BadRequest( $"Parameter type mismatch for '{methodParameters[i].Name}'." );
#endif
                    }
                }
                else if ( methodParameters[i].IsOptional )
                {
                    parameters.Add( Type.Missing );
                }
                else
                {
#if REVIEW_NETFRAMEWORK
                    return new BadRequestErrorMessageResult( $"Parameter '{methodParameters[i].Name}' is required.", controller );
#else
                    return controller.BadRequest( $"Parameter '{methodParameters[i].Name}' is required." );
#endif
                }
            }

            object result;
            try
            {
                result = action.Invoke( block, parameters.ToArray() );

                // Check if the result type is a Task.
                if ( result is Task resultTask )
                {
                    await resultTask;

                    // Task<T> is not covariant, so we can't just cast to Task<object>.
                    if ( resultTask.GetType().GetProperty( "Result" ) != null )
                    {
                        result = ( ( dynamic ) resultTask ).Result;
                    }
                    else
                    {
                        result = null;
                    }
                }
            }
            catch ( TargetInvocationException ex )
            {
#if REVIEW_NETFRAMEWORK
                ExceptionLogService.LogApiException( ex.InnerException, controller.Request, GetPerson( controller, null )?.PrimaryAlias );
#else
                ExceptionLogService.LogException( ex.InnerException );
#endif
                Activity.Current?.AddException( ex );
                Activity.Current?.SetStatus( ActivityStatusCode.Error, ex.Message );
                result = new BlockActionResult( HttpStatusCode.InternalServerError, GetMessageForClient( ex ) );
            }
            catch ( Exception ex )
            {
#if REVIEW_NETFRAMEWORK
                ExceptionLogService.LogApiException( ex, controller.Request, GetPerson( controller, null )?.PrimaryAlias );
#else
                ExceptionLogService.LogException( ex );
#endif
                Activity.Current?.AddException( ex );
                Activity.Current?.SetStatus( ActivityStatusCode.Error, ex.Message );
                result = new BlockActionResult( HttpStatusCode.InternalServerError, GetMessageForClient( ex ) );
            }

#if REVIEW_NETFRAMEWORK
            var defaultContentNegotiator = new System.Net.Http.Formatting.DefaultContentNegotiator();
            var validFormatters = new List<System.Net.Http.Formatting.MediaTypeFormatter>()
            {
                new Rock.Rest.Utility.ApiPickerJsonMediaTypeFormatter(),
                new System.Net.Http.Formatting.JsonMediaTypeFormatter(),
                new System.Net.Http.Formatting.FormUrlEncodedMediaTypeFormatter(),
                new System.Web.Http.ModelBinding.JQueryMvcFormUrlEncodedFormatter()
            };
#endif

            // Handle the result type.
            if ( result is IActionResult httpActionResult )
            {
                return httpActionResult;
            }
            else if ( result is BlockActionResult actionResult )
            {
#if REVIEW_NETFRAMEWORK
                return await actionResult.ExecuteAsync( controller, defaultContentNegotiator, validFormatters, System.Threading.CancellationToken.None );
#else
                return await actionResult.ExecuteAsync( System.Threading.CancellationToken.None );
#endif
            }
            else if ( action.ReturnType == typeof( void ) )
            {
#if REVIEW_NETFRAMEWORK
                return new OkResult( controller );
#else
                return controller.Ok();
#endif
            }
            else
            {
#if NETFRAMEWORK
                return new System.Web.Http.Results.OkNegotiatedContentResult<object>( result, defaultContentNegotiator, controller.Request, validFormatters );
#else
                return controller.Ok( result );
#endif
            }
        }

        /// <summary>
        /// Gets the message for client.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <returns></returns>
        private static string GetMessageForClient( Exception exception )
        {
            if ( exception is null )
            {
                return "An unknown error occurred";
            }

            if ( exception.InnerException != null )
            {
                return GetMessageForClient( exception.InnerException );
            }

            if ( exception.Message.IsNullOrWhiteSpace() )
            {
                return "An unknown error occurred";
            }

            return exception.Message;
        }

        /// <summary>
        /// Finds the best action that matches the parameters we have.
        /// </summary>
        /// <param name="actions">The actions to be checked.</param>
        /// <param name="parameters">The parameters.</param>
        /// <returns>The single best match or <c>null</c> if it could not be determined.</returns>
        private static MethodInfo FindBestActionForParameters( IList<MethodInfo> actions, Dictionary<string, JToken> parameters )
        {
            if ( actions.Count == 0 )
            {
                return null;
            }

            // If we have just one action then return it as further error
            // checking will be performed to make sure we are not missing
            // any method parameters later.
            if ( actions.Count == 1 )
            {
                return actions[0];
            }

            // We have multiple actions that pass the initial screening.
            // Determine the best match based on parameters we are given
            // by the request.
            var methodActions = actions
                .Select( a => new
                {
                    Method = a,
                    Parameters = a.GetParameters()
                } )
                .ToList();

            var matchedActions = new List<MethodInfo>();
            var parameterNames = parameters.Keys.Select( k => k.ToLowerInvariant() ).ToList();

            // Look for all methods that we have enough parameters to
            // properly call.
            foreach ( var action in methodActions )
            {
                var matchedParameterCount = action.Parameters
                    .Where( p => parameterNames.Contains( p.Name.ToLowerInvariant() ) || p.IsOptional )
                    .Count();

                if ( matchedParameterCount == action.Parameters.Length )
                {
                    matchedActions.Add( action.Method );
                }
            }

            // If we are left with exactly one method that matches then return
            // it to the caller. Otherwise return null to indicate we could
            // not determine a good match.
            if ( matchedActions.Count == 1 )
            {
                return matchedActions[0];
            }

            return null;
        }

        #endregion
    }
}