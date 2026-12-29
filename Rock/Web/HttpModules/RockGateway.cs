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
#if REVIEW_NETFRAMEWORK
using System;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Linq;
using System.Web;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Rock.Configuration;
using Rock.Data;
using Rock.Logging;
using Rock.Model;
using Rock.Net;
using Rock.Net.Geolocation;
using Rock.Observability;
using Rock.Security;
using Rock.Utility;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace Rock.Web.HttpModules
{
    /// <summary>
    ///Rock Gateway is a versatile HTTP module for IIS, designed to streamline routing, observability
    ///and configure request/response handling specifically for Rock RMS environments.
    /// </summary>
    /// <seealso cref="Rock.Web.HttpModules.HttpModuleComponent" />
    [Description( "Rock Gateway is a versatile HTTP module for IIS, designed to streamline routing, observability and configure request/response handling specifically for Rock RMS environments." )]
    [Export( typeof( HttpModuleComponent ) )]
    [ExportMetadata( "ComponentName", "Rock Gateway" )]
    [Rock.SystemGuid.EntityTypeGuid( Rock.SystemGuid.EntityType.HTTP_MODULE_ROCK_GATEWAY )]
    public class RockGateway : HttpModuleComponent
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RockGateway"/> class.
        /// </summary>
        public RockGateway()
        {
        }

        /// <summary>
        /// Releases unmanaged and - optionally - managed resources.
        /// </summary>
        public override void Dispose()
        {
        }

        /// <summary>
        /// Initializes the specified context.
        /// </summary>
        /// <param name="context">The context.</param>
        public override void Init( HttpApplication context )
        {
            context.BeginRequest += Application_BeginRequest;
            context.EndRequest += Application_EndRequest;
            context.Error += Application_Error;

            /*
                9/9/26 - CLAUDE

                Re-seat the AsyncLocal-backed RockRequestContext from HttpContext.Items
                at the start of each pipeline step. RockRequestContext.AttachToCurrentRequest
                (called in Application_BeginRequest) sets both stores, but an AsyncLocal
                written during a pipeline event does not flow to later steps once the
                request crosses an async boundary (a real awaited continuation, or a
                thread-agile hand-off under load), so downstream consumers (RockPage, the
                REST ServiceScopeHandler, OWIN middleware) could read null. OnExecuteRequestStep
                (.NET Framework 4.7.1+) runs on the correct ExecutionContext for each step, so
                re-seating here restores the value for the step and everything it flows into.
                It lives on this module rather than Global.asax because the accessor's setter
                is exposed only on the internal RockRequestContextAccessor, which RockWeb
                cannot reach.

                Reason: Fix intermittent "no RockRequestContext was attached" failures from the AsyncLocal not flowing across pipeline steps.
            */
            try
            {
                context.OnExecuteRequestStep( ( httpContext, nextStep ) =>
                {
                    try
                    {
                        RockRequestContext.ReseatCurrentRequestFromItems( httpContext );
                    }
                    catch ( Exception ex )
                    {
                        // Re-seating is best-effort; never let it fault the request. The
                        // consumer's own null guard still handles a genuinely missing context.
                        System.Diagnostics.Debug.WriteLine( ex.Message );
                    }

                    // Always advance the pipeline, even if re-seating threw above.
                    nextStep();
                } );
            }
            catch ( Exception ex )
            {
                // OnExecuteRequestStep requires the app to be running on .NET Framework
                // 4.7.1+. If that is somehow not the case, log and continue rather than
                // failing module initialization; the prior behavior is unchanged.
                System.Diagnostics.Debug.WriteLine( ex.Message );
            }
        }

        /// <summary>
        /// Processes the begin request event.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void Application_BeginRequest( object sender, EventArgs e )
        {
            // Create HttpApplication and HttpContext objects to access request and response properties.
            HttpApplication application = ( HttpApplication ) sender;
            HttpContext context = application.Context;

            BeginAddObservabilityToRequest( context );

            BeginLogRequest( context );

            AddGeolocationToRequest( context );

            // Intercept CSS requests and process them
            if ( context.Request.Url.AbsolutePath.EndsWith( ".css", StringComparison.OrdinalIgnoreCase ) )
            {
                HandleCssRequest( context );
            }
            else if ( context.Request.Url.AbsolutePath.Equals( "/.well-known/security.txt", StringComparison.OrdinalIgnoreCase ) )
            {
                HandleSecurityTxtRequest( context );
            }
        }

        /// <summary>
        /// Handles CSS requests by processing and serving CSS content.
        /// </summary>
        /// <param name="context">The current HTTP context.</param>
        private static void HandleCssRequest( HttpContext context )
        {
            // Determine the root directory for CSS files (e.g., the web app root)
            var relativePath = context.Request.Url.AbsolutePath;

            var cssProcessor = RockApp.Current.GetRequiredService<CssProcessor>();
            var result = cssProcessor.GetCssContent( relativePath );

            // If the processor couldn't find the file, then let the normal pipeline handle it.
            if ( result == null )
            {
                return;
            }

            // Set cache, ETag and Last-Modified headers. Cache is set to match
            // default out of the box values for IIS static file handling.
            context.Response.Cache.SetCacheability( HttpCacheability.Public );
            context.Response.Cache.SetMaxAge( TimeSpan.FromDays( 365 ) );
            context.Response.ContentType = "text/css";
            context.Response.Headers["ETag"] = result.ETag;
            context.Response.Headers["Last-Modified"] = result.LastModified.ToUniversalTime().ToString( "R" );

            // Handle conditional GET (If-None-Match, If-Modified-Since)
            var ifNoneMatch = context.Request.Headers["If-None-Match"];
            var ifModifiedSince = context.Request.Headers["If-Modified-Since"];

            if ( ShouldReturnNotModified( ifNoneMatch, ifModifiedSince, result.ETag, result.LastModified ) )
            {
                context.Response.StatusCode = 304;
                context.Response.SuppressContent = true;
                context.Response.End();
                return;
            }

            context.Response.Write( result.Content );
            context.Response.End();
        }

        /// <summary>
        /// Determines if the response should be a 304 not modified given the
        /// header values and content values.
        /// </summary>
        /// <param name="ifNoneMatch">The If-None-Match header value from the request.</param>
        /// <param name="ifModifiedSince">The If-Modified-Since header value from the request.</param>
        /// <param name="eTag">The ETag value of the content that would be sent.</param>
        /// <param name="lastModified">The last modified date time of the content that would be sent.</param>
        /// <returns><c>true</c> if the content has not been modified.</returns>
        private static bool ShouldReturnNotModified( string ifNoneMatch, string ifModifiedSince, string eTag, DateTime lastModified )
        {
            var etagMatches = !string.IsNullOrEmpty( ifNoneMatch ) && ifNoneMatch.Replace( "W/", "" ).Trim() == eTag;

            if ( etagMatches )
            {
                return true;
            }

            if ( !string.IsNullOrEmpty( ifModifiedSince ) )
            {
                if ( DateTime.TryParse( ifModifiedSince, out var since ) )
                {
                    // HTTP dates are in seconds, so ignore milliseconds
                    return Math.Abs( ( lastModified - since.ToUniversalTime() ).TotalSeconds ) < 1;
                }
            }

            return false;
        }

        /// <summary>
        /// Sends the response to a request for the /.well-known/security.txt
        /// file which provides security contact information and policies.
        /// </summary>
        /// <param name="context">The current HTTP context.</param>
        private static void HandleSecurityTxtRequest( HttpContext context )
        {
            context.Response.ContentType = "text/plain";
            context.Response.Write( """
                Contact: info@sparkdevnetwork.org
                Preferred-Languages: en
                Policy: https://github.com/SparkDevNetwork/Rock/blob/develop/SECURITY.md
                """ );
            context.Response.End();
        }

        /// <summary>
        /// Processes the end request event.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void Application_EndRequest( object sender, EventArgs e )
        {
            // Create HttpApplication and HttpContext objects to access request and response properties.
            HttpApplication application = ( HttpApplication ) sender;
            HttpContext context = application.Context;

            // Intentionally end the log request before the activity so that it
            // gets attached to the activity.
            EndLogRequest( context );

            EndAddObservabilityToRequest( context );
        }

        /// <summary>
        /// Processes any error that happened during execution. This is only
        /// called for unhandled exceptions.
        /// </summary>
        /// <param name="sender">The application that sent the event.</param>
        /// <param name="e">The event arguments.</param>
        private void Application_Error( object sender, EventArgs e )
        {
            var application = ( HttpApplication ) sender;
            var context = application.Context;

            AddErrorToObservability( context );
        }

        #region Observability

        /// <summary>
        /// The key used to store the Activity on the HttpContext.
        /// </summary>
        private const string ObservabilityContextKey = "__AspnetObservabilityContext__";

        /// <summary>
        /// This is used to ensure single access when adding the control adapter
        /// to the browser context.
        /// </summary>
        private static readonly object _controlAdapterLock = new object();

        /// <summary>
        /// Begins the addition of observability data for the current request.
        /// </summary>
        /// <param name="context">The context.</param>
        private void BeginAddObservabilityToRequest( HttpContext context )
        {
            // Register a control adapter for handling Rock block events if we have not already registered one
            if ( !context.Request.Browser.Adapters.Contains( typeof( RockBlock ).FullName ) )
            {
                // Browser.Adapters is not a thread-safe dictionary. Make sure
                // two requests don't modify at the same time.
                lock ( _controlAdapterLock )
                {
                    // Check again since it could have been added before we
                    // acquired the lock.
                    if ( !context.Request.Browser.Adapters.Contains( typeof( RockBlock ).FullName ) )
                    {
                        context.Request.Browser.Adapters.Add( typeof( RockBlock ).FullName, typeof( RockControlAdapter ).FullName );
                    }
                }
            }

            var tracingEnabled = EnableDebugTracing( context );
            var linkedActivity = GetLinkedActivity( context );

            Activity activity;

            // Create activity with the correct prefix
            if ( context.Request.FilePath.EndsWith( ".ashx" ) )
            {
                activity = ObservabilityHelper.StartActivity( $"HANDLER: {context.Request.HttpMethod} {context.Request.Url.AbsolutePath}" );
                activity?.AddTag( "rock.otel_type", "rock-handler" );

                RockMetricSource.HandlerRequestCounter?.Add( 1, RockMetricSource.CommonTags );
            }
            else if ( context.Request.Headers["X-Rock-Mobile-Api-Key"] != null )
            {
                activity = ObservabilityHelper.StartActivity( $"MOBILE: {context.Request.HttpMethod} {context.Request.Url.AbsolutePath}" );
                activity?.AddTag( "rock.otel_type", "rock-mobile" );

                RockMetricSource.MobileAppRequestCounter?.Add( 1, RockMetricSource.CommonTags );
            }
            else if ( context.Request.Url.PathAndQuery.StartsWith( "/api/v2/tv" ) )
            {
                activity = ObservabilityHelper.StartActivity( $"TV: {context.Request.HttpMethod} {context.Request.Url.AbsolutePath}" );
                activity?.AddTag( "rock.otel_type", "rock-tv" );

                RockMetricSource.TvAppRequestCounter?.Add( 1, RockMetricSource.CommonTags );
            }
            else if ( context.Request.Url.PathAndQuery.StartsWith( "/api" ) )
            {
                activity = ObservabilityHelper.StartActivity( $"API: {context.Request.HttpMethod} {context.Request.Url.AbsolutePath}" );
                activity?.AddTag( "rock.otel_type", "rock-api" );

                RockMetricSource.ApiRequestCounter?.Add( 1, RockMetricSource.CommonTags );
            }
            else
            {
                activity = ObservabilityHelper.StartActivity( $"WEB: {context.Request.HttpMethod} {context.Request.Url.AbsolutePath}" );
                activity?.AddTag( "rock.otel_type", "rock-web" );

                RockMetricSource.ApiRequestCounter?.Add( 1, RockMetricSource.CommonTags );
            }

            // Increment the HTTP request metric for all requests
            RockMetricSource.AllRequestCounter?.Add( 1, RockMetricSource.CommonTags );

            if ( activity != null )
            {
                // Set Attributes
                activity?.AddTag( "http.host", context.Request.UrlProxySafe().Host );
                activity?.AddTag( "http.request.method", context.Request.HttpMethod );
                /*
                    12/01/2026 - MSE

                    Traces can go to an outside collector. A person token in the URL
                    (the rckipid links Rock emails, also inside a return URL) would let
                    anyone reading the traces sign in as that person, so only the token
                    is hidden; the rest of the URL is unchanged. A {rckipid} route
                    segment is hidden at the end of the request, once routing has run.

                    Reason: Traces must not store person tokens.
                */
                activity?.AddTag( "http.url", HidePersonToken( context.Request.UrlProxySafe().AbsoluteUri, null ) );
                activity?.AddTag( "http.user_agent", context.Request.UserAgent );
                activity?.AddTag( "server.address", context.Request.ServerVariables["LOCAL_ADDR"] );
                activity?.AddTag( "client.address", Rock.Utility.WebRequestHelper.GetXForwardedForIpAddress( context.Request.ServerVariables["HTTP_X_FORWARDED_FOR"] )
                                                    ?? context.Request.ServerVariables["REMOTE_ADDR"]
                                                    ?? string.Empty );

                var traceObserver = RockApp.Current.GetRequiredService<DebugTraceObserver>();

                // If we have a linked activity from the request headers then
                // link it to the current activity.
                if ( linkedActivity.HasValue )
                {
                    activity.AddLink( linkedActivity.Value );

                    // If the linked activity is being traced by the debug
                    // processor, then start tracing this activity as well.
                    if ( traceObserver.IsValidTrace( linkedActivity.Value.Context.TraceId.ToString() ) )
                    {
                        traceObserver.BeginTracing();
                        traceObserver.LinkTrace( activity.TraceId.ToString(), linkedActivity.Value.Context.TraceId.ToString() );

                        context.AddOrReplaceItem( "Rock:DebugTraceEnabled", true );

                        activity.SetCustomProperty( "rock.full_trace", true );
                    }
                }

                // Begin monitoring for this trace if it was enabled.
                if ( tracingEnabled )
                {
                    traceObserver.MonitorTrace( activity.TraceId.ToString() );
                    activity.SetCustomProperty( "rock.full_trace", true );
                }

                context.Items[ObservabilityContextKey] = activity;
            }
        }

        /// <summary>
        /// Ends the addition of observability data for the current request.
        /// </summary>
        /// <param name="context">The context.</param>
        private void EndAddObservabilityToRequest( HttpContext context )
        {
            if ( context.Items[ObservabilityContextKey] is Activity activity )
            {
                activity.AddTag( "http.status_code", context.Response.StatusCode );

                /*
                    12/01/2026 - MSE

                    A page route can carry a person token as a {rckipid} segment,
                    which is only known after routing. Hide it in the URL tag and the
                    span name before the span is exported. Nothing else changes.

                    Reason: Traces must not store person tokens.
                */
                var routeToken = context.Request.RequestContext?.RouteData?.Values["rckipid"] as string;

                if ( routeToken.IsNotNullOrWhiteSpace() )
                {
                    activity.SetTag( "http.url", HidePersonToken( activity.GetTagItem( "http.url" ) as string, routeToken ) );
                    activity.DisplayName = HidePersonToken( activity.DisplayName, routeToken );
                }

                if ( context.Items[GeolocationContextKey] is IpGeolocation geolocation )
                {
                    activity.AddTag( "client.city", geolocation.City );
                    activity.AddTag( "client.region_code", geolocation.RegionCode );
                    activity.AddTag( "client.region_name", geolocation.RegionName );
                    activity.AddTag( "client.country_code", geolocation.CountryCode );
                }

                if ( activity.Status == ActivityStatusCode.Unset )
                {
                    if ( context.Response.StatusCode >= 500 )
                    {
                        activity.SetStatus( ActivityStatusCode.Error );
                    }
                    else
                    {
                        activity.SetStatus( ActivityStatusCode.Ok );
                    }
                }

                activity.Dispose();
            }

            try
            {
                if ( context.Items.Contains( "Rock:DebugTraceEnabled" ) )
                {
                    RockApp.Current.GetRequiredService<DebugTraceObserver>().EndTracing();
                    context.Items.Remove( "Rock:DebugTraceEnabled" );
                }
            }
            catch
            {
                // Ignore exceptions.
            }
        }

        /// <summary>
        /// Enables debug tracing for this request if it has been properly
        /// configured.
        /// </summary>
        /// <param name="context">The context that describes the current request.</param>
        /// <returns><c>true</c> if tracing was enabled; otherwise <c>false</c>.</returns>
        private bool EnableDebugTracing( HttpContext context )
        {
            /*
                10/29/2026 - MSE

                This runs on every request in BeginRequest. The validated Request.QueryString throws
                HttpRequestValidationException when this value contains markup, so read it unvalidated.
                The value is only used after its HMAC is checked and is never rendered.

                Reason: Debug tracing detection must not be able to fail a request.
            */
            var showDebugTimingsKey = context.Request.Unvalidated.QueryString["ShowDebugTimings"]?.Split( '_' );

            if ( showDebugTimingsKey == null || showDebugTimingsKey.Length != 3 )
            {
                return false;
            }

            var pageIdKey = showDebugTimingsKey[0];
            var personIdKey = showDebugTimingsKey[1];
            var hash = showDebugTimingsKey[2];
            var verificationValue = $"{pageIdKey}_{personIdKey}";
            var expectedHash = verificationValue.HmacSha256Hash( Encryption.GetEphemeralHashingKey() + context.Request.UrlProxySafe().AbsolutePath );

            if ( hash != expectedHash )
            {
                return false;
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var pageCache = PageCache.GetByIdKey( pageIdKey, rockContext );
                var person = new PersonService( rockContext ).Get( personIdKey, false );

                if ( pageCache.IsAuthorized( Authorization.ADMINISTRATE, person ) )
                {
                    RockApp.Current.GetRequiredService<DebugTraceObserver>().BeginTracing();

                    context.AddOrReplaceItem( "Rock:DebugTraceEnabled", pageCache.Id );

                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Adds any unhandled exceptions that occurred during the request to
        /// the observability activity.
        /// </summary>
        /// <param name="context">The context that describes the request.</param>
        private void AddErrorToObservability( HttpContext context )
        {
            if ( context.Items[ObservabilityContextKey] is Activity activity )
            {
                var exception = context.Server.GetLastError();

                if ( exception != null )
                {
                    if ( exception is HttpUnhandledException && exception.InnerException != null )
                    {
                        exception = exception.InnerException;
                    }

                    activity.SetStatus( ActivityStatusCode.Error, exception.Message );
                    activity.AddException( exception );
                }
            }
        }

        /// <summary>
        /// Gets the linked activity from the request headers if available.
        /// </summary>
        /// <param name="context">The context that describes the current request.</param>
        /// <returns>An instance of <see cref="ActivityLink"/> if there was a valid traceparent header, otherwise <c>null</c>.</returns>
        private ActivityLink? GetLinkedActivity( HttpContext context )
        {
            var traceParent = context.Request.Headers["traceparent"]?.Split( '-' );

            if ( traceParent != null && traceParent.Length == 4 )
            {
                var traceId = traceParent[1];
                var spanId = traceParent[2];
                var traceFlags = traceParent[3].ConvertToEnum<ActivityTraceFlags>( ActivityTraceFlags.None );

                return new ActivityLink( new ActivityContext( ActivityTraceId.CreateFromString( traceId.ToArray() ), ActivitySpanId.CreateFromString( spanId.ToArray() ), traceFlags ) );
            }

            return null;
        }

        #endregion Observability

        #region Request Logging

        /// <summary>
        /// The key used to store the RequestDetail on the HttpContext.
        /// </summary>
        private const string RequestDetailContextKey = "__RockRequestDetailContext__";

        /// <summary>
        /// The request log format template.
        /// </summary>
        private const string RequestLogFormat = "{DateTime} {ServerIp} {Method} {Path} {Query} {ServerPort} {Username} {ClientIp} {UserAgent} {Referer} {Status} {Substatus} {Duration} {ClientCity} {ClientRegionName} {ClientCountryCode}";

        /// <summary>
        /// The logger that will be used for logs.
        /// </summary>
        private readonly ILogger _requestLogger = RockLogger.LoggerFactory.CreateLogger( "WebServer.Logs" );

        /// <summary>
        /// The text written in place of a person token. Matches <see cref="Rock.Model.PersonToken.ObfuscateRockMagicToken(string)"/>.
        /// </summary>
        private const string PersonTokenMask = "XXXXXXXXXXXXXXXXXXXXXXXXXXXX";

        /// <summary>
        /// The shortest {rckipid} route value treated as a person token. Rock's tokens are far
        /// longer, so a short value that also appears elsewhere in the URL is left alone.
        /// </summary>
        private const int MinimumRouteTokenLength = 16;

        /// <summary>
        /// Matches the value of an rckipid parameter, in any key case, including one inside
        /// a return URL that is encoded once (%3d) or twice (%253d). The value runs to the
        /// next &amp;, #, %26 or %2526.
        /// </summary>
        private static readonly System.Text.RegularExpressions.Regex _personTokenValueRegex = new System.Text.RegularExpressions.Regex(
            @"(?<=rckipid(?:=|%3d|%253d))(?:(?!%26|%2526)[^&#])+",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant );

        /// <summary>
        /// Replaces person tokens in a URL or part of one with <see cref="PersonTokenMask"/>.
        /// Everything else is left exactly as it was.
        /// </summary>
        /// <param name="text">The URL, path, query string or span name.</param>
        /// <param name="routeToken">The {rckipid} route value of the current request, or <c>null</c>.</param>
        /// <returns>The text with any person token replaced.</returns>
        private static string HidePersonToken( string text, string routeToken )
        {
            if ( string.IsNullOrEmpty( text ) )
            {
                return text;
            }

            text = _personTokenValueRegex.Replace( text, PersonTokenMask );

            if ( routeToken != null && routeToken.Length >= MinimumRouteTokenLength )
            {
                text = text.Replace( routeToken, PersonTokenMask );
            }

            return text;
        }

        /// <summary>
        /// Begins tracking the request. This provides logging details
        /// similar to what IIS would log in its own log files.
        /// </summary>
        /// <param name="context">The context.</param>
        private void BeginLogRequest( HttpContext context )
        {
            if ( !_requestLogger.IsEnabled( LogLevel.Information ) )
            {
                return;
            }

            var clientInfo = new ClientInformation( context.Request );
            var username = context.User?.Identity?.Name ?? string.Empty;

            /*
                The legacy `rckipid=` identity-name sanitization branch is
                gone: under the PersonSession model the `.ROCK` cookie no
                longer carries `rckipid=` in the identity name, so this
                branch only ever matched the legacy auth ticket. New-format
                cookies surface the impersonated person's `UserLogin.UserName`
                directly here, which is the same value the legacy branch was
                substituting toward.
            */

            /*
                10/29/2026 - MSE

                This runs in BeginRequest, before the pipeline. Reading Request.QueryString triggers
                lazy request validation and throws HttpRequestValidationException for any value that
                contains markup, which turned every such request into an unlogged HTTP 500 while this
                logger was enabled. The log is written to a file and is never rendered as HTML, so it
                reads the unvalidated collection. The pipeline still validates whatever it reads.

                Reason: Request logging must never be able to fail a request.
            */
            var queryString = context.Request.Unvalidated.QueryString;

            var request = new RequestDetail
            {
                DateTime = DateTime.Now,
                ClientIp = clientInfo.IpAddress.IfEmpty( "-" ),
                UserAgent = clientInfo.UserAgent.IfEmpty( "-" ),
                Referer = context.Request.UrlReferrer?.ToString() ?? "-",
                Username = username.IfEmpty( "-" ),
                Method = context.Request.HttpMethod,
                Path = context.Request.Path,
                Query = queryString.ToQueryString( false ).IfEmpty( "-" ),
                ServerIp = context.Request.ServerVariables["LOCAL_ADDR"],
                ServerPort = context.Request.ServerVariables["SERVER_PORT"].AsIntegerOrNull() ?? 0,
            };

            context.Items[RequestDetailContextKey] = request;
        }

        /// <summary>
        /// Ends the logging for the current request.
        /// </summary>
        /// <param name="context">The context.</param>
        private void EndLogRequest( HttpContext context )
        {
            if ( !( context.Items[RequestDetailContextKey] is RequestDetail request ) )
            {
                return;
            }

            request.Duration = ( int ) Math.Floor( ( DateTime.Now - request.DateTime ).TotalMilliseconds );
            request.Status = context.Response.StatusCode;
            request.Substatus = context.Response.SubStatusCode;

            var geolocation = context.Items[GeolocationContextKey] as IpGeolocation;

            /*
                12/01/2026 - MSE

                The request log is written to a file and can be sent to an outside
                collector. A person token in the path ({rckipid} route), the query
                string (also inside a return URL) or the referrer would let anyone
                reading the log sign in as that person, so only the token is hidden;
                every other value is logged as before. This runs at the end of the
                request so the route token is known. A referrer with no rckipid key
                also goes through ObfuscateRockMagicToken, which looks up the route of
                the page the person came from to find a {rckipid} segment (one with
                the key is already handled, and an empty rckipid= stays as it was).

                Reason: The request log must not store person tokens.
            */
            var routeToken = context.Request.RequestContext?.RouteData?.Values["rckipid"] as string;

            request.Path = HidePersonToken( request.Path, routeToken );
            request.Query = HidePersonToken( request.Query, routeToken );

            if ( request.Referer != "-" )
            {
                var maskedReferer = HidePersonToken( request.Referer, routeToken );

                try
                {
                    if ( maskedReferer.IndexOf( "rckipid=", StringComparison.OrdinalIgnoreCase ) < 0 )
                    {
                        maskedReferer = Rock.Model.PersonToken.ObfuscateRockMagicToken( maskedReferer );
                    }
                }
                catch
                {
                    /*
                        12/01/2026 - MSE

                        The referrer is sent by the client and the route lookup in
                        ObfuscateRockMagicToken can throw on some of them (for example
                        a path outside the application path on a virtual directory
                        install). Keep the referrer with its rckipid values already
                        hidden and write the log line anyway.

                        Reason: Logging must never fail a request or lose the log line.
                    */
                }

                request.Referer = maskedReferer;
            }

            _requestLogger.LogInformation( RequestLogFormat,
                request.DateTime.ToString( "O" ),
                request.ServerIp,
                request.Method,
                request.Path,
                request.Query,
                request.ServerPort,
                request.Username,
                request.ClientIp,
                request.UserAgent,
                request.Referer,
                request.Status,
                request.Substatus,
                request.Duration,
                geolocation?.City,
                geolocation?.RegionName,
                geolocation?.CountryCode );
        }

        private class RequestDetail
        {
            public DateTime DateTime { get; set; }

            public string ClientIp { get; set; }

            public string Username { get; set; }

            public string ServerIp { get; set; }

            public int ServerPort { get; set; }

            public string Method { get; set; }

            public string Path { get; set; }

            public string Query { get; set; }

            public int Status { get; set; }

            public int Substatus { get; set; }

            public int Duration { get; set; }

            public string UserAgent { get; set; }

            public string Referer { get; set; }
        }

        #endregion Request Logging

        #region Geolocation

        /// <summary>
        /// The key used to store the geolocation for this request on the HttpContext.
        /// </summary>
        internal const string GeolocationContextKey = "__RockGeolocationContext__";

        /// <summary>
        /// Adds geolocation data to the current request.
        /// </summary>
        /// <param name="context">The context.</param>
        private void AddGeolocationToRequest( HttpContext context )
        {
            var ipAddress = WebRequestHelper.GetClientIpAddress( new HttpRequestWrapper( context.Request ) );
            if ( ipAddress.IsNullOrWhiteSpace() )
            {
                return;
            }

            var geolocation = IpGeoLookup.Instance.GetGeolocation( ipAddress );
            if ( geolocation == null )
            {
                return;
            }

            context.Items[GeolocationContextKey] = geolocation;
        }

        #endregion Geolocation
    }
}
#endif
