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
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.ServiceModel.Channels;
using System.Text;
#if NETFRAMEWORK
using System.Web;
using System.Web.Http;
#endif

#if REVIEW_NET
using Microsoft.EntityFrameworkCore;
#endif

using Newtonsoft.Json;

using Rock.Configuration;
using Rock;
using Rock.Common.Tv;
using Rock.Data;
using Rock.Model;
using Rock.Rest.Filters;
using Rock.Security;
using Rock.Tv;
using Rock.Tv.Classes;
using Rock.Utility;
using Rock.Web.Cache;

#if NETFRAMEWORK
using FromBodyAttribute = System.Web.Http.FromBodyAttribute;
using HttpGetAttribute = System.Web.Http.HttpGetAttribute;
using HttpPostAttribute = System.Web.Http.HttpPostAttribute;
using IActionResult = System.Web.Http.IHttpActionResult;
using RoutePrefixAttribute = System.Web.Http.RoutePrefixAttribute;
using RouteAttribute = System.Web.Http.RouteAttribute;
#else
using Microsoft.AspNetCore.Mvc;

using RoutePrefixAttribute = Microsoft.AspNetCore.Mvc.RouteAttribute;
#endif

namespace Rock.Rest.v2.Controllers
{
    /// <summary>
    /// Provides API interfaces for TV applications to use when communicating with Rock.
    /// </summary>
    /// <seealso cref="Rock.Rest.ApiControllerBase" />
    [RoutePrefix( "api/v2/tv" )]
    [Rock.SystemGuid.RestControllerGuid( "38541064-21B0-4614-A97C-5C9231EBCB4E" )]
    public class TvController : ApiControllerBase
    {
        // Used for creating random strings
        private static Random random = new Random();

        #region Constants
        private const int _codeReusePeriodInMinutes = 120;
        #endregion

        /// <summary>
        /// Get's the launch packet for the application
        /// </summary>
        /// <returns>The data that describes the application launch details.</returns>
        [HttpGet]
        [Route( "apple/GetLaunchPacket" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( AppleLaunchPacket ) )]
        [Rock.SystemGuid.RestActionGuid( "55D648CD-0533-4FE6-99B1-CE301728DB73" )]
        public IActionResult GetAppleLaunchPacket() => GetCommonLaunchPacket();

        /// <summary>
        /// Get's the launch packet for the application
        /// </summary>
        /// <returns>The data that describes the application launch details.</returns>
        [HttpGet]
        [Route( "roku/GetLaunchPacket" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( AppleLaunchPacket ) )]
        [Rock.SystemGuid.RestActionGuid( "1E8C3F94-98F0-4D2D-A2B3-FA304C77C7C0" )]
        public IActionResult GetRokuLaunchPacket() => GetCommonLaunchPacket();

        /// <summary>
        /// Gets the application JavaScript for the Apple TV App. Note this needs the application id in the
        /// querystring as this is not being called by the default HttpClient in the shell;
        /// </summary>
        /// <param name="applicationId">The application is (site id).</param>
        /// <returns>The JavaScript that will drive the application.</returns>
        [HttpGet]
        [Route( "apple/GetApplicationJavaScript/{applicationId}" )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "A raw string with the application JavaScript." )]
        [Rock.SystemGuid.RestActionGuid( "A3792A52-0F64-4F55-9C9C-7E02AA96D0F9" )]
        public HttpResponseMessage GetApplicationScript( int applicationId )
        {
            var response = new HttpResponseMessage();

            // Get the site and validate the the request is valid (api key is valid)
            var site = SiteCache.Get( applicationId );

            // If the site was not found then return 404
            if ( site == null )
            {
                response.StatusCode = System.Net.HttpStatusCode.NotFound;
                return response;
            }

            // Return the script content
            try
            {
                var applicationSettings = JsonConvert.DeserializeObject<AppleTvApplicationSettings>( site.AdditionalSettings );
                response.Content = new StringContent( applicationSettings.ApplicationScript, Encoding.UTF8, "application/javascript" );
            }
            catch ( Exception )
            {
                // Ooops...
                response.StatusCode = System.Net.HttpStatusCode.InternalServerError;
                return response;
            }

            return response;
        }

        /// <summary>
        /// Gets the TVML for the provided page.
        /// </summary>
        /// <param name="pageGuid">The page unique identifier.</param>
        /// <returns>The TV Markup Language content for the requested page.</returns>
        [HttpGet]
        [Route( "apple/GetTvmlForPage/{pageGuid}" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( AppleTvPageSettings ) )]
        [Rock.SystemGuid.RestActionGuid( "AE76F738-7380-48EB-85BD-C42102E2A4A0" )]
        public HttpResponseMessage GetTvmlForPage( Guid pageGuid )
        {
            var response = new HttpResponseMessage();

            var currentPerson = GetPerson();

            var page = PageCache.Get( pageGuid );

            // If page is null return 404
            if ( page == null )
            {
                response.StatusCode = HttpStatusCode.NotFound;
                return response;
            }

            // Check security
            if ( !page.IsAuthorized( Rock.Security.Authorization.VIEW, currentPerson ) )
            {
                response.StatusCode = HttpStatusCode.Unauthorized;
                return response;
            }

            // Get requested cache control from client (client trumps server. We'll use this to set the response header to help inform any CDNs
#if REVIEW_NETFRAMEWORK
            var cacheRequest = this.Request.GetHeader( "X-Rock-Tv-RequestedCacheControl" );
#else
            var cacheRequest = this.Request.Headers.TryGetValue( "X-Rock-Tv-RequestedCacheControl", out var cacheRequestValues ) ? cacheRequestValues.FirstOrDefault() : null;
#endif
            if ( cacheRequest.IsNotNullOrWhiteSpace() )
            {
                var cacheParts = cacheRequest.Split( ':' );

                switch ( cacheParts[0] )
                {
                    case "public":
                        {
                            var maxAgeInSeconds = cacheParts[1] != null ? cacheParts[1].AsInteger() : 777;
                            response.Headers.CacheControl = new CacheControlHeaderValue()
                            {
                                Public = true,
                                MaxAge = new TimeSpan( 0, 0, maxAgeInSeconds )
                            };
                            break;
                        }
                    case "private":
                        {
                            response.Headers.CacheControl = new CacheControlHeaderValue()
                            {
                                Private = true
                            };
                            break;
                        }
                }
            }
            else
            {
                // Use cache from database
                if ( page.CacheControlHeaderSettings.IsNotNullOrWhiteSpace() )
                {
                    switch ( page.CacheControlHeader.RockCacheablityType )
                    {
                        case Rock.Utility.RockCacheablityType.Public:
                            {
                                response.Headers.CacheControl = new CacheControlHeaderValue()
                                {
                                    Public = true,
                                    MaxAge = new TimeSpan( 0, 0, page.CacheControlHeader.MaxAge.ToSeconds() ),
                                    SharedMaxAge = new TimeSpan( 0, 0, page.CacheControlHeader.SharedMaxAge.ToSeconds() )
                                };
                                break;
                            }
                        case Rock.Utility.RockCacheablityType.Private:
                            {
                                response.Headers.CacheControl = new CacheControlHeaderValue()
                                {
                                    Private = true
                                };
                                break;
                            }
                    }
                }
            }

            // Get content and return it
            try
            {
                var site = SiteCache.Get( page.SiteId );
                var applicationSettings = JsonConvert.DeserializeObject<AppleTvApplicationSettings>( site.AdditionalSettings );

                var mergeFields = RockRequestContext.GetCommonMergeFields();
                mergeFields.Add( "SiteStyles", applicationSettings.ApplicationStyles );
                mergeFields.Add( "CurrentPage", page );
                mergeFields.Add( "CurrentPersonCanEdit", page.IsAuthorized( Rock.Security.Authorization.EDIT, currentPerson ) );
                mergeFields.Add( "CurrentPersonCanAdministrate", page.IsAuthorized( Rock.Security.Authorization.ADMINISTRATE, currentPerson ) );
                //mergeFields.Add( "PageParameter", this.Request.GetQueryNameValuePairs() );
                mergeFields.Add( "TvShellVersion", RockRequestContext.GetHeader( "X-Rock-TvShellVersion" ) );
                mergeFields.Add( "TvAppTheme", RockRequestContext.GetHeader( "X-Rock-AppTheme" ) );
                mergeFields.Add( "IsDemoModeEnabled", RockRequestContext.GetHeader( "X-Rock-IsDemoModeEnabled" ) );

                // Get device data
#if REVIEW_NETFRAMEWORK
                var deviceData = this.Request.GetHeader( "X-Rock-DeviceData" );
#else
                var deviceData = this.Request.Headers.TryGetValue( "X-Rock-DeviceData", out var deviceDataValues ) ? deviceDataValues.FirstOrDefault() : null;
#endif

                if ( deviceData.IsNotNullOrWhiteSpace() )
                {
                    mergeFields.Add( "DeviceData", JsonConvert.DeserializeObject<DeviceData>( deviceData ) );
                }

                // Get the page response content from the AdditionalSettings property
                var pageResponse = page.GetAdditionalSettings<AppleTvPageSettings>();

                // Run Lava across the content
                pageResponse.Content = pageResponse.Content.ResolveMergeFields( mergeFields, currentPerson, "All" );

                response.Content = new StringContent( pageResponse.ToJson(), System.Text.Encoding.UTF8, "application/json" );
                response.StatusCode = HttpStatusCode.OK;

                return response;
            }
            catch
            {
                // Ooops...
                response.StatusCode = HttpStatusCode.InternalServerError;
                return response;
            }
        }

        /// <summary>
        /// Posts the interactions.
        /// </summary>
        /// <param name="sessions">The sessions that need to be recorded as interactions..</param>
        /// <param name="personalDeviceGuid">The personal device unique identifier.</param>
        /// <returns>An empty response.</returns>
        [HttpPost]
        [Route( "SaveInteractions/{personalDeviceGuid}" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "An empty response indicates the interactions were recorded." )]
        [Rock.SystemGuid.RestActionGuid( "624CDFBB-4688-4312-BCCD-4AEAABB49523" )]
        public IActionResult PostInteractions( [FromBody] List<TvInteractionSession> sessions, Guid? personalDeviceGuid = null )
        {
            var person = GetPerson();
#if REVIEW_NETFRAMEWORK
            var ipAddress = System.Web.HttpContext.Current?.Request?.UserHostAddress;
#else
            var ipAddress = RockRequestContext.ClientInformation.IpAddress;
#endif
            var personSessionId = InteractionService.GetPersonSessionIdForInteraction( RockRequestContext );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var interactionChannelService = new InteractionChannelService( rockContext );
                var interactionComponentService = new InteractionComponentService( rockContext );
                var interactionSessionService = new InteractionSessionService( rockContext );
                var interactionService = new InteractionService( rockContext );
                var userLoginService = new UserLoginService( rockContext );
                var channelMediumTypeValue = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.INTERACTIONCHANNELTYPE_WEBSITE );
                var pageEntityTypeId = EntityTypeCache.Get( typeof( Rock.Model.Page ) ).Id;

                // Check to see if we have a site and the API key is valid.
                if ( TvHelper.GetCurrentApplicationSite() == null )
                {
#if REVIEW_NETFRAMEWORK
                    return StatusCode( System.Net.HttpStatusCode.Forbidden );
#else
                    return StatusCode( ( int ) System.Net.HttpStatusCode.Forbidden );
#endif
                }

                // Get the personal device identifier if they provided it's unique identifier.
                int? personalDeviceId = null;
                if ( personalDeviceGuid.HasValue )
                {
                    personalDeviceId = new PersonalDeviceService( rockContext ).GetId( personalDeviceGuid.Value );
                }

                // Create a quick way to cache data since we have to loop twice.
                var interactionComponentLookup = new Dictionary<string, int>();

                //
                // Helper method to get a cache key for looking up the component Id.
                //
                string GetComponentCacheKey( TvInteraction mi )
                {
                    return $"{mi.AppId}:{mi.PageGuid}:{mi.ChannelGuid}:{mi.ChannelId}:{mi.ComponentId}:{mi.ComponentName}";
                }

                //
                // Interactions Components will now try to load from cache which
                // causes problems if we are inside a transaction. So first loop through
                // everything and make sure all our components and channels exist.
                //
                var prePassInteractions = sessions.SelectMany( a => a.Interactions )
                    .DistinctBy( a => GetComponentCacheKey( a ) );

                //
                // It's safe to do this pre-pass outside the transaction since we are just creating
                // the channels and components (if necessary), which is going to have to be done at
                // at some point no matter what.
                //
                foreach ( var mobileInteraction in prePassInteractions )
                {
                    //
                    // Lookup the interaction channel, and create it if it doesn't exist
                    //
                    if ( mobileInteraction.AppId.HasValue && mobileInteraction.PageGuid.HasValue )
                    {
                        var site = SiteCache.Get( mobileInteraction.AppId.Value );
                        var page = PageCache.Get( mobileInteraction.PageGuid.Value );

                        if ( site == null || page == null )
                        {
                            continue;
                        }

                        //
                        // Try to find an existing interaction channel.
                        //
                        var interactionChannelId = InteractionChannelCache.GetChannelIdByTypeIdAndEntityId( channelMediumTypeValue.Id, site.Id, site.Name, pageEntityTypeId, null );

                        //
                        // Get an existing or create a new component.
                        //
                        var interactionComponentId = InteractionComponentCache.GetComponentIdByChannelIdAndEntityId( interactionChannelId, page.Id, page.InternalName );

                        interactionComponentLookup.AddOrReplace( GetComponentCacheKey( mobileInteraction ), interactionComponentId );
                    }
                    else if ( mobileInteraction.ChannelId.HasValue || mobileInteraction.ChannelGuid.HasValue )
                    {
                        int? interactionChannelId = null;

                        if ( mobileInteraction.ChannelId.HasValue )
                        {
                            interactionChannelId = mobileInteraction.ChannelId.Value;
                        }
                        else if ( mobileInteraction.ChannelGuid.HasValue )
                        {
                            interactionChannelId = InteractionChannelCache.Get( mobileInteraction.ChannelGuid.Value )?.Id;
                        }

                        if ( interactionChannelId.HasValue )
                        {
                            if ( mobileInteraction.ComponentId.HasValue )
                            {
                                // Use the provided component identifier.
                                interactionComponentLookup.AddOrReplace( GetComponentCacheKey( mobileInteraction ), mobileInteraction.ComponentId.Value );
                            }
                            else if ( mobileInteraction.ComponentName.IsNotNullOrWhiteSpace() )
                            {
                                int interactionComponentId;

                                // Get or create a new component with the details we have.
                                if ( mobileInteraction.ComponentEntityId.HasValue )
                                {
                                    // The client may name a new component but must not rename an existing one.
                                    interactionComponentId = InteractionComponentCache.GetComponentIdByChannelIdAndEntityId( interactionChannelId.Value, mobileInteraction.ComponentEntityId, mobileInteraction.ComponentName, false );
                                }
                                else
                                {
                                    var interactionComponent = interactionComponentService.GetComponentByComponentName( interactionChannelId.Value, mobileInteraction.ComponentName );

                                    rockContext.SaveChanges();

                                    interactionComponentId = interactionComponent.Id;
                                }

                                interactionComponentLookup.AddOrReplace( GetComponentCacheKey( mobileInteraction ), interactionComponentId );
                            }
                        }
                    }
                }

                //
                // Now wrap the actual interaction creation inside a transaction. We should
                // probably move this so it uses the InteractionTransaction class for better
                // performance. This is so we can inform the client that either everything
                // saved or that nothing saved. No partial saves here.
                //
                rockContext.WrapTransaction( () =>
                {
                    foreach ( var tvSession in sessions )
                    {
                        var interactionGuids = tvSession.Interactions.Select( i => i.Guid ).ToList();
                        var existingInteractionGuids = interactionService.Queryable()
                            .Where( i => interactionGuids.Contains( i.Guid ) )
                            .Select( i => i.Guid )
                            .ToList();

                        //
                        // Loop through all interactions that don't already exist and add each one.
                        //
                        foreach ( var tvInteraction in tvSession.Interactions.Where( i => !existingInteractionGuids.Contains( i.Guid ) ) )
                        {
                            string cacheKey = GetComponentCacheKey( tvInteraction );

                            if ( !interactionComponentLookup.ContainsKey( cacheKey ) )
                            {
                                // Shouldn't happen, but just in case.
                                continue;
                            }

                            var interactionComponentId = interactionComponentLookup[cacheKey];

                            //
                            // Add the interaction
                            //
                            var interaction = interactionService.CreateInteraction( interactionComponentId,
                                tvInteraction.EntityId,
                                tvInteraction.Operation,
                                tvInteraction.Summary,
                                tvInteraction.Data,
                                person?.PrimaryAliasId,
                                RockDateTime.ConvertLocalDateTimeToRockDateTime( tvInteraction.DateTime.LocalDateTime ),
                                tvSession.Application,
                                tvSession.OperatingSystem,
                                tvSession.ClientType,
                                null,
                                ipAddress,
                                tvSession.Guid,
                                personSessionId );

                            interaction.Guid = tvInteraction.Guid;
                            interaction.PersonalDeviceId = personalDeviceId;
                            interaction.RelatedEntityTypeId = tvInteraction.RelatedEntityTypeId;
                            interaction.RelatedEntityId = tvInteraction.RelatedEntityId;
                            interaction.ChannelCustom1 = tvInteraction.ChannelCustom1;
                            interaction.ChannelCustom2 = tvInteraction.ChannelCustom2;
                            interaction.ChannelCustomIndexed1 = tvInteraction.ChannelCustomIndexed1;
                            interaction.InteractionTimeToServe = tvInteraction.InteractionTimeToServe;

                            interactionService.Add( interaction );
                        }
                    }

                    rockContext.SaveChanges();
                } );
            }

            return Ok();
        }

        /// <summary>
        /// Starts the authentication session.
        /// </summary>
        /// <param name="siteId">The identifier of the site/application that the authentication will be completed on.</param>
        /// <returns>An object that can be used to start an authentication session.</returns>
        [HttpGet]
        [Route( "StartAuthenticationSession/{siteId}" )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( AuthCodeResponse ) )]
        [Rock.SystemGuid.RestActionGuid( "0747D3BF-8BCF-4C4D-A022-4158694DDB1B" )]
        public HttpResponseMessage StartAuthenicationSession( int siteId )
        {
            var response = new HttpResponseMessage();
            var authCode = string.Empty;

#if REVIEW_NETFRAMEWORK
            var deviceData = JsonConvert.DeserializeObject<DeviceData>( this.Request.GetHeader( "X-Rock-DeviceData" ) );
#else
            var deviceData = JsonConvert.DeserializeObject<DeviceData>( this.Request.Headers["X-Rock-DeviceData"] );
#endif
            var site = SiteCache.Get( siteId );

            var authGenerationCount = 0;
            var maxAuthGenerationAttempts = 50;

            var rockContext = RockApp.Current.CreateRockContext();
            var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );

            // Get client IP
#if REVIEW_NETFRAMEWORK
            var clientIp = WebRequestHelper.GetClientIpAddress( new HttpRequestWrapper( HttpContext.Current?.Request ) );
#else
            var clientIp = RockRequestContext.ClientInformation.IpAddress;
#endif

            var expireDateTime = RockDateTime.Now.AddMinutes( _codeReusePeriodInMinutes );

            // Get random code
            while ( authCode == string.Empty && authGenerationCount < maxAuthGenerationAttempts )
            {
                authCode = RandomString( 6 );

                // Remove characters that could be confusing for clarity
                authCode.Replace( '0', '2' );
                authCode.Replace( 'O', 'P' );

                // Check that the code is not already being used in the last 5 days
                var codeReuseWindow = RockDateTime.Now.AddDays( -5 );
                var usedCodes = remoteAuthenticationSessionService.Queryable()
                                    .Where( s => s.Code == authCode
                                        && s.SessionStartDateTime > expireDateTime )
                                    .Any();

                // If matching code was found try again
                if ( usedCodes )
                {
                    authCode = string.Empty;
                }

                // Remove bad sequences
                foreach ( var badSequence in AttendanceCodeService.NoGood )
                {
                    if ( authCode.Contains( badSequence ) )
                    {
                        authCode = string.Empty;
                    }
                }

                authGenerationCount++;
            }

            // Check that we were able to generate an auth code
            if ( authGenerationCount >= maxAuthGenerationAttempts )
            {
                response.StatusCode = HttpStatusCode.InternalServerError;
                return response;
            }

            // Create authentication session
            var remoteSession = new RemoteAuthenticationSession();
            remoteAuthenticationSessionService.Add( remoteSession );

            remoteSession.SiteId = siteId;
            remoteSession.ClientIpAddress = clientIp;
            remoteSession.Code = authCode;
            remoteSession.SessionStartDateTime = ( DateTime ) RockDateTime.Now;
            remoteSession.DeviceUniqueIdentifier = deviceData.DeviceIdentifier;

            rockContext.SaveChanges();

            var authReturn = new AuthCodeResponse();
            authReturn.Code = authCode;
            authReturn.ExpireDateTime = expireDateTime;

            var loginPageReference = site.LoginPageReference;
            loginPageReference.Parameters.AddOrReplace( "AuthCode", authCode );

#if REVIEW_NETFRAMEWORK
            var qrData = HttpUtility.UrlEncode( $"{GlobalAttributesCache.Value( "PublicApplicationRoot" ).TrimEnd( '/' )}{loginPageReference.BuildUrl()}" );
#else
            var qrData = $"{GlobalAttributesCache.Value( "PublicApplicationRoot" ).TrimEnd( '/' )}{loginPageReference.BuildUrl()}".UrlEncode();
#endif
            authReturn.AuthenticationUrlQrCode = $"{GlobalAttributesCache.Value( "PublicApplicationRoot" )}GetQRCode.ashx?data={qrData}&outputType=png";

            response.Content = new StringContent( authReturn.ToJson(), System.Text.Encoding.UTF8, "application/json" );

            response.StatusCode = HttpStatusCode.OK;
            return response;
        }

        /// <summary>
        /// Gets the Scenegraph Component Library that represents a page.
        /// </summary>
        /// <param name="pageGuid">The Guid of the page to load.</param>
        /// <returns>A compressed ZIP file that contains the component library.</returns>
        [HttpGet]
        [Route( "GetRokuPageComponent/{pageGuid}" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Description = "A zip-file that contains the components required for the page to load." )]
        [ProducesResponse( HttpStatusCode.NotFound, Description = "The requested page was not found." )]
        [ProducesResponse( HttpStatusCode.Unauthorized, Description = "Authenticated user does not have access tot he requested page." )]
        [Rock.SystemGuid.RestActionGuid( "103BA971-E7BB-41DE-A12A-1C8B8BF85AD7" )]
        public HttpResponseMessage GetRokuPageComponent( Guid pageGuid )
        {
            var response = new HttpResponseMessage();

            var currentPerson = GetPerson();
            if( currentPerson == null )
            {
                var rokuToken = RockRequestContext.GetPageParameter( "RokuToken" )?.AsGuidOrNull();
                if ( rokuToken.HasValue )
                {
                    currentPerson = new UserLoginService( RockApp.Current.CreateRockContext() ).Get( rokuToken.Value )?.Person;
                }
            }

            var page = PageCache.Get( pageGuid );

            // If page is null return 404
            if ( page == null )
            {
                response.StatusCode = HttpStatusCode.NotFound;
                return response;
            }

            // Check security
            if ( !page.IsAuthorized( Rock.Security.Authorization.VIEW, currentPerson ) )
            {
                response.StatusCode = HttpStatusCode.Unauthorized;
                return response;
            }

            // Get requested cache control from client (client trumps server. We'll use this to set the response header to help inform any CDNs
#if REVIEW_NETFRAMEWORK
            var cacheRequest = this.Request.GetHeader( "X-Rock-Tv-RequestedCacheControl" );
#else
            var cacheRequest = this.Request.Headers.TryGetValue( "X-Rock-Tv-RequestedCacheControl", out var cacheRequestValues ) ? cacheRequestValues.FirstOrDefault() : null;
#endif

            if ( cacheRequest.IsNotNullOrWhiteSpace() )
            {
                var cacheParts = cacheRequest.Split( ':' );

                switch ( cacheParts[0] )
                {
                    case "public":
                        {
                            var maxAgeInSeconds = cacheParts[1] != null ? cacheParts[1].AsInteger() : 777;
                            response.Headers.CacheControl = new CacheControlHeaderValue()
                            {
                                Public = true,
                                MaxAge = new TimeSpan( 0, 0, maxAgeInSeconds )
                            };
                            break;
                        }
                    case "private":
                        {
                            response.Headers.CacheControl = new CacheControlHeaderValue()
                            {
                                Private = true
                            };
                            break;
                        }
                }
            }
            else
            {
                // Use cache from database
                if ( page.CacheControlHeaderSettings.IsNotNullOrWhiteSpace() )
                {
                    switch ( page.CacheControlHeader.RockCacheablityType )
                    {
                        case Rock.Utility.RockCacheablityType.Public:
                            {
                                response.Headers.CacheControl = new CacheControlHeaderValue()
                                {
                                    Public = true,
                                    MaxAge = new TimeSpan( 0, 0, page.CacheControlHeader.MaxAge?.ToSeconds() ?? 777 ),
                                    SharedMaxAge = new TimeSpan( 0, 0, page.CacheControlHeader.SharedMaxAge?.ToSeconds() ?? 777 )
                                };
                                break;
                            }
                        case Rock.Utility.RockCacheablityType.Private:
                            {
                                response.Headers.CacheControl = new CacheControlHeaderValue()
                                {
                                    Private = true
                                };
                                break;
                            }
                    }
                }
            }

            // Get content and return it
            try
            {
                var site = SiteCache.Get( page.SiteId );
                var applicationSettings = JsonConvert.DeserializeObject<RokuTvApplicationSettings>( site.AdditionalSettings );

                var mergeFields = RockRequestContext.GetCommonMergeFields( currentPersonOverride: currentPerson );

                mergeFields.Add( "CurrentPage", page );
                mergeFields.Add( "CurrentPersonCanEdit", page.IsAuthorized( Rock.Security.Authorization.EDIT, currentPerson ) );
                mergeFields.Add( "CurrentPersonCanAdministrate", page.IsAuthorized( Rock.Security.Authorization.ADMINISTRATE, currentPerson ) );
                // mergeFields.Add( "PageParameter", this.Request.GetQueryNameValuePairs() );
                mergeFields.Add( "TvShellVersion", RockRequestContext.GetHeader( "X-Rock-TvShellVersion" ) );
                // mergeFields.Add( "TvAppTheme", RockRequestContext.GetHeader( "X-Rock-AppTheme" ) );
                mergeFields.Add( "IsDemoModeEnabled", RockRequestContext.GetHeader( "X-Rock-IsDemoModeEnabled" ) );

                // Get device data
#if REVIEW_NETFRAMEWORK
                var deviceData = this.Request.GetHeader( "X-Rock-DeviceData" );
#else
                var deviceData = this.Request.Headers.TryGetValue( "X-Rock-DeviceData", out var deviceDataValues ) ? deviceDataValues.FirstOrDefault() : null;
#endif

                if ( deviceData.IsNotNullOrWhiteSpace() )
                {
                    mergeFields.Add( "DeviceData", JsonConvert.DeserializeObject<DeviceData>( deviceData ) );
                }

                // Get the page response content from the AdditionalSettings property
                var sceneGraph = page.GetAdditionalSettings<RokuTvPageSettings>()?.ScenegraphContent;

                if ( sceneGraph.IsNullOrWhiteSpace() )
                {
                    return new HttpResponseMessage( HttpStatusCode.NoContent );
                }

                sceneGraph = sceneGraph.ResolveMergeFields( mergeFields, currentPerson, "All" );

                var componentLibraryZipContent = TvHelper.GetPageAsRokuComponentLibrary( page.Guid, sceneGraph, applicationSettings.RockComponents );

                response.Content = componentLibraryZipContent;
                response.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue( "attachment" )
                {
                    FileName = $"RokuPage-{page.Id}.zip"
                };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue( "application/zip" );
                response.StatusCode = HttpStatusCode.OK;

                return response;

            }
            catch
            {
                response.StatusCode = HttpStatusCode.InternalServerError;
                return response;
            }
        }

        /// <summary>
        /// Checks the authenication session.
        /// </summary>
        /// <param name="siteId">The site identifier.</param>
        /// <param name="code">The code.</param>
        /// <returns>An object that describes if the authentication was successful or not.</returns>
        [HttpGet]
        [Route( "CheckAuthenticationSession/{siteId}/{code}" )]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( AuthCodeCheckResponse ) )]
        [Rock.SystemGuid.RestActionGuid( "35C60489-936F-42F9-8617-18C959ABDB0C" )]
        public HttpResponseMessage CheckAuthenticationSession( int siteId, string code )
        {
            var response = new HttpResponseMessage();
            var authCheckResponse = new AuthCodeCheckResponse();

#if REVIEW_NETFRAMEWORK
            var deviceData = JsonConvert.DeserializeObject<DeviceData>( this.Request.GetHeader( "X-Rock-DeviceData" ) );
#else
            var deviceData = JsonConvert.DeserializeObject<DeviceData>( this.Request.Headers["X-Rock-DeviceData"] );
#endif

            var rockContext = RockApp.Current.CreateRockContext();
            var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );

            // Get client Ip address
#if REVIEW_NETFRAMEWORK
            var clientIp = WebRequestHelper.GetClientIpAddress( new HttpRequestWrapper( HttpContext.Current?.Request ) );
#else
            var clientIp = RockRequestContext.ClientInformation.IpAddress;
#endif

            var expireDateTime = RockDateTime.Now.AddMinutes( _codeReusePeriodInMinutes );

            // Check for validated account
            var validatedSession = remoteAuthenticationSessionService.Queryable()
                                    .Include( s => s.AuthorizedPersonAlias.Person )
                                    .Where( s => s.Code == code
                                        && s.SiteId == siteId
                                        && s.SessionStartDateTime < expireDateTime
                                        && s.AuthorizedPersonAliasId.HasValue
                                        && s.DeviceUniqueIdentifier == deviceData.DeviceIdentifier
                                        && s.ClientIpAddress == clientIp )
                                    .OrderByDescending( s => s.SessionStartDateTime )
                                    .FirstOrDefault();

            if ( validatedSession != null )
            {
                // Mark the auth session as ended
                validatedSession.SessionEndDateTime = RockDateTime.Now;
                rockContext.SaveChanges();

#if REVIEW_NETFRAMEWORK
                authCheckResponse.CurrentPerson = TvHelper.GetTvPerson( validatedSession.AuthorizedPersonAlias.Person );
#else
                throw new NotImplementedException();
#endif

                // Obsolete property because of incorrect spelling.
#pragma warning disable
                authCheckResponse.IsAuthenciated = true;
#pragma warning restore

                authCheckResponse.IsAuthenticated = true;

                // Link personal device
                var tvDeviceTypeValueId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSONAL_DEVICE_TYPE_TV ).Id;
                var personalDeviceService = new PersonalDeviceService( rockContext );
                var personalDevice = personalDeviceService.Queryable()
                    .Where( a => a.DeviceUniqueIdentifier == deviceData.DeviceIdentifier && a.PersonalDeviceTypeValueId == tvDeviceTypeValueId && a.SiteId == siteId )
                    .FirstOrDefault();

                if ( personalDevice != null )
                {
                    personalDevice.PersonAliasId = validatedSession.AuthorizedPersonAliasId;
                }

                var site = SiteCache.Get( siteId );
                var applicationSettings = JsonConvert.DeserializeObject<AppleTvApplicationSettings>( site.AdditionalSettings );
                if ( applicationSettings.TvApplicationType == TvApplicationType.Roku )
                {
                    authCheckResponse.RokuToken = validatedSession.AuthorizedPersonAlias.Person.Users.FirstOrDefault( a => ( a.IsConfirmed ?? true ) && !( a.IsLockedOut ?? false ) )?.Guid.ToString();
                }
            }
            else
            {
                authCheckResponse.IsAuthenticated = false;

                // Obsolete property because of incorrect spelling.
#pragma warning disable
                authCheckResponse.IsAuthenciated = false;
#pragma warning restore
            }

            rockContext.SaveChanges();

            // Return
            response.Content = new StringContent( authCheckResponse.ToJson(), System.Text.Encoding.UTF8, "application/json" );
            response.StatusCode = HttpStatusCode.OK;

            return response;
        }

        #region Private Methods

        /// <summary>
        /// Get's the launch packet for the application
        /// </summary>
        private IActionResult GetCommonLaunchPacket()
        {
            // Read site Id from the request header
#if REVIEW_NETFRAMEWORK
            var siteId = this.Request.GetHeader( "X-Rock-App-Id" ).AsIntegerOrNull();
#else
            var siteId = this.Request.Headers.TryGetValue( "X-Rock-App-Id", out var siteIdValues ) ? siteIdValues.FirstOrDefault().AsIntegerOrNull() : null;
#endif

            // Get device data from the request header
            // Get device data
#if REVIEW_NETFRAMEWORK
            var deviceData = JsonConvert.DeserializeObject<DeviceData>( this.Request.GetHeader( "X-Rock-DeviceData" ) );
#else
            var deviceData = JsonConvert.DeserializeObject<DeviceData>( this.Request.Headers["X-Rock-DeviceData"] );
#endif
            if ( deviceData == null )
            {
#if REVIEW_NETFRAMEWORK
                StatusCode( HttpStatusCode.InternalServerError );
#else
                StatusCode( ( int ) HttpStatusCode.InternalServerError );
#endif
            }

            if ( !siteId.HasValue )
            {
                return NotFound();
            }

            var site = SiteCache.Get( siteId.Value );

            // If the site was not found then return 404
            if ( site == null )
            {
                return NotFound();
            }

            // Return the launch packet
            try
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var person = GetPerson( rockContext );

                var launchPacket = new AppleLaunchPacket();
                launchPacket.EnablePageViews = site.EnablePageViews;

                if ( person != null )
                {
#if REVIEW_NETFRAMEWORK
                    // TODO: Reading identity from the Web API principal (GetUserPrincipal /
                    // Identity.Name) is the legacy pattern; this should resolve the current
                    // person / user from RockRequestContext / PersonSession instead. Left as-is
                    // for now because the passwordless AuthToken generated below for the TV client
                    // is keyed off the principal's user name, so switching the source also means
                    // reworking how those device logins are generated.
                    var principal = ControllerContext.Request.GetUserPrincipal();

                    /*
                        12/10/26 - CLAUDE

                        The launch packet only hands out a sign-in token to a session
                        backed by a login (the principal below), and mints it from that
                        session's own login. GetTvPerson used to mint one from the
                        person's first login for any session REST accepts, so someone
                        holding only an email link (a UserToken session, possibly
                        limited to one page or a few uses) could trade it here for a
                        full, long-lived sign-in. It also replaced the device's own
                        session whenever the person had more than one login. The mobile
                        launch packet already refuses these sessions the same way.

                        Reason: A launch packet must not turn a limited session into a full sign-in.
                    */
                    launchPacket.CurrentPerson = TvHelper.GetTvPerson( person, false );

                    /*
                        9/14/26 - CLAUDE

                        person and principal are resolved by independent mechanisms: person comes
                        from RockRequestContext.CurrentPerson (the PersonSession authority), while
                        principal is set only when the session is UserLogin-backed. So person != null
                        does not guarantee a non-null principal. Read the identity name defensively so
                        a person-without-principal session (a UserToken or Impersonation session)
                        degrades gracefully - the launch packet simply carries no AuthToken - rather
                        than throwing a NullReferenceException on principal.Identity.

                        Reason: Guard principal.Identity.Name at the launch packet against NRE.
                    */
                    var authUserName = principal?.Identity?.Name;
                    if ( authUserName.IsNotNullOrWhiteSpace() )
                    {
                        launchPacket.CurrentPerson.AuthToken = TvHelper.GetAuthenticationTokenFromUsername( authUserName, RockRequestContext );

                        UserLoginService.UpdateLastLogin(
                            new UpdateLastLoginArgs {
                                UserName = authUserName,
                                SourceSiteIdOverride = site.Id,
                                ShouldSkipWritingHistoryLog = true
                            }
                        );
                    }
#else
                    throw new NotImplementedException();
#endif
                }

                // Get or create the personal device.
                var tvDeviceTypeValueId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSONAL_DEVICE_TYPE_TV ).Id;
                var personalDeviceService = new PersonalDeviceService( rockContext );
                var personalDevice = personalDeviceService.Queryable()
                    .Where( a => a.DeviceUniqueIdentifier == deviceData.DeviceIdentifier && a.PersonalDeviceTypeValueId == tvDeviceTypeValueId && a.SiteId == site.Id )
                    .FirstOrDefault();

                if ( personalDevice == null )
                {
                    personalDevice = new PersonalDevice
                    {
                        DeviceUniqueIdentifier = deviceData.DeviceIdentifier,
                        PersonalDeviceTypeValueId = tvDeviceTypeValueId,
                        SiteId = site.Id,
                        PersonAliasId = person?.PrimaryAliasId,
                        NotificationsEnabled = true,
                        Manufacturer = deviceData.Manufacturer,
                        Model = deviceData.Model,
                        Name = deviceData.Name,
                        IsActive = true,
                        LastSeenDateTime = RockDateTime.Now,
                        DeviceVersion = deviceData.Version
                    };

                    personalDeviceService.Add( personalDevice );
                    rockContext.SaveChanges();
                }
                else
                {
                    // A change is determined as one of the following:
                    // 1) A change in Name, Manufacturer, Model, or NotificationsEnabled.
                    // 2) Device not being active.
                    // 3) Not seen in 24 hours.
                    // 4) Signed in with a different person.
                    var hasDeviceChanged = !personalDevice.IsActive
                        || personalDevice.Name != deviceData.Name
                        || personalDevice.Manufacturer != deviceData.Manufacturer
                        || personalDevice.Model != deviceData.Model
                        || !personalDevice.LastSeenDateTime.HasValue
                        || personalDevice.LastSeenDateTime.Value.AddDays( 1 ) < RockDateTime.Now
                        || ( person != null && personalDevice.PersonAliasId != person.PrimaryAliasId );

                    if ( hasDeviceChanged )
                    {
                        personalDevice.IsActive = true;
                        personalDevice.Manufacturer = deviceData.Manufacturer;
                        personalDevice.Model = deviceData.Model;
                        personalDevice.Name = deviceData.Name;
                        personalDevice.LastSeenDateTime = RockDateTime.Now;

                        // Update the person tied to the device, but never blank it out. 
                        if ( person != null && personalDevice.PersonAliasId != person.PrimaryAliasId )
                        {
                            personalDevice.PersonAliasId = person.PrimaryAliasId;
                        }

                        rockContext.SaveChanges();
                    }
                }

                launchPacket.PersonalDeviceGuid = personalDevice.Guid;
                launchPacket.HomepageGuid = site.DefaultPage.Guid;

                launchPacket.RockVersion = VersionInfo.VersionInfo.GetRockProductVersionNumber();

                return Ok( launchPacket );
            }
            catch ( Exception )
            {
                // Ooops...
#if REVIEW_NETFRAMEWORK
                return StatusCode( HttpStatusCode.InternalServerError );
#else
                return StatusCode( ( int ) HttpStatusCode.InternalServerError );
#endif
            }
        }

        /// <summary>
        /// Randoms the string.
        /// </summary>
        /// <param name="length">The length.</param>
        /// <returns></returns>
        private static string RandomString( int length )
        {
            // Removed vowels to prevent bad words and the letter nine to prevent other immature references
            const string chars = "BCDFGHJKLMNPQRSTVWXYZ012345678";
            return new string( Enumerable.Repeat( chars, length )
                .Select( s => s[random.Next( s.Length )] ).ToArray() );
        }

        #endregion
    }
}