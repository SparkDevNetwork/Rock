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
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Web;

using Microsoft.Extensions.Logging;

using Rock.Logging;
using Rock.Net;
using Rock.Net.Geolocation;
using Rock.Observability;
using Rock.Utility;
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

            // TODO: Handle error like this: https://github.com/open-telemetry/opentelemetry-dotnet-contrib/blob/main/src/OpenTelemetry.Instrumentation.AspNet.TelemetryHttpModule/TelemetryHttpModule.cs#L127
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

                activity.Dispose();
            }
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

            if ( username.StartsWith( "rckipid" ) )
            {
                username = "<ImpersonationToken>";
            }

            var request = new RequestDetail
            {
                DateTime = DateTime.Now,
                ClientIp = clientInfo.IpAddress.IfEmpty( "-" ),
                UserAgent = clientInfo.UserAgent.IfEmpty( "-" ),
                Referer = context.Request.UrlReferrer?.ToString() ?? "-",
                Username = username.IfEmpty( "-" ),
                Method = context.Request.HttpMethod,
                Path = context.Request.Path,
                Query = context.Request.QueryString.ToQueryString( false ).IfEmpty( "-" ),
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
