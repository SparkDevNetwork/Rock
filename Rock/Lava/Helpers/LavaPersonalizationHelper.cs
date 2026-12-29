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
using System.Web;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Personalization;
using Rock.Utility;
using Rock.Web.Cache;
using Rock.Web.UI;

#if REVIEW_NETFRAMEWORK
using CurrentRequest = System.Web.HttpContext;
#else
using CurrentRequest = Rock.Net.RockRequestContext;
#endif

namespace Rock.Lava
{
    /// <summary>
    /// A helper that provides functions for working with personalization data in Lava.
    /// </summary>
    internal static class LavaPersonalizationHelper
    {
        private const string PersonalizationSegmentPrefix = "PersonalizationSegmentIdList_";

        /// <summary>
        /// Gets the web request that is being processed.
        /// </summary>
        /// <returns>The current web request, or <c>null</c> if there is none, such as in a job.</returns>
        public static CurrentRequest GetCurrentRequest()
        {
#if REVIEW_NETFRAMEWORK
            return HttpContext.Current;
#else
            // Background work can have a context too, but it has no request address.
            var requestContext = RockRequestContextAccessor.Current;

            return requestContext?.RequestUri != null ? requestContext : null;
#endif
        }

        /// <summary>
        /// Get a list of personalization segment identifiers that apply to a specified person and Lava render context.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="currentRequest">The web request whose cookie can hold the segments, or <c>null</c> to read them from the database.</param>
        /// <param name="person">The person for whom the personalization segments will be retrieved. If not specified, the current user is assumed.</param>
        /// <returns></returns>
        public static List<int> GetPersonalizationSegmentIdListForPersonFromContextCookie( ILavaRenderContext context, CurrentRequest currentRequest = null, Person person = null )
        {
            // Check if the personalization segments exist in the current lava context.
            person = person ?? LavaHelper.GetCurrentPerson( context );
            if ( person == null )
            {
                return new List<int>();
            }

            var key = $"{PersonalizationSegmentPrefix}{person.Guid}";
            var personSegmentIdList = context.GetInternalField( key, null ) as List<int>;

            if ( personSegmentIdList == null )
            {
                var rockContext = LavaHelper.GetRockContextFromLavaContext( context );

                if ( currentRequest != null )
                {
#if REVIEW_NETFRAMEWORK
                    // Try to get the segment list from the HttpContext cookie.
                    var segmentCookie = GetPersonalizationSegmentCookieData( person, currentRequest );

                    if ( segmentCookie != null )
                    {
                        personSegmentIdList = segmentCookie.GetSegmentIds().ToList();
                    }
#else
                    if ( person.PrimaryAliasId.HasValue )
                    {
                        personSegmentIdList = currentRequest.GetPersonalizationSegmentIds( person.PrimaryAliasId.Value ).ToList();
                    }
#endif
                }

                // Retrieve the personalization segments from the database.
                if ( personSegmentIdList == null )
                {
                    personSegmentIdList = GetPersonalizationSegmentIdListForPersonFromDatabase( person, rockContext );
                }

                // Cache the segment list in the render context.
                // It will be available for the remainder of the current template render operation.
                context.SetInternalField( key, personSegmentIdList );
            }

            return personSegmentIdList;
        }

        /// <summary>
        /// Sets the personalization segments for the current context.
        /// </summary>
        /// <param name="segmentIdList">The list of personalization segment identifiers to be set on the context.</param>
        /// <param name="lavaContext">The current lava context that is handling rendering.</param>
        /// <param name="currentRequest">The web request to store the segments in a cookie for, or <c>null</c> if there is none.</param>
        /// <param name="person"></param>
        /// <returns></returns>
        public static void SetPersonalizationSegmentsForContext( List<int> segmentIdList, ILavaRenderContext lavaContext, CurrentRequest currentRequest, Person person )
        {
            // If no target person is specified, get the current person from the Lava context.
            person = person ?? LavaHelper.GetCurrentPerson( lavaContext );

            var personalizationPersonAliasId = person?.PrimaryAliasId;
            if ( !personalizationPersonAliasId.HasValue )
            {
                return;
            }

            var key = $"{PersonalizationSegmentPrefix}{person.Guid}";

            lavaContext.SetInternalField( key, segmentIdList );

            if ( currentRequest != null )
            {
#if REVIEW_NETFRAMEWORK
                var segmentFilterCookieData = new SegmentFilterCookieData();
                segmentFilterCookieData.PersonAliasIdKey = IdHasher.Instance.GetHash( personalizationPersonAliasId.Value );
                segmentFilterCookieData.LastUpdateDateTime = RockDateTime.Now;

                var rockContext = LavaHelper.GetRockContextFromLavaContext( lavaContext );
                var personalizationService = new PersonalizationSegmentService( rockContext );

                var segmentIdKeys = segmentIdList
                    .Select( a => IdHasher.Instance.GetHash( a ) )
                    .ToArray();
                segmentFilterCookieData.SegmentIdKeys = segmentIdKeys;

                var newCookie = new HttpCookie( Rock.Personalization.RequestCookieKey.ROCK_SEGMENT_FILTERS, segmentFilterCookieData.ToCookieValue() );

                SetCookie( currentRequest, newCookie );
#else
                currentRequest.SetPersonalizationSegmentIds( personalizationPersonAliasId.Value, segmentIdList );
#endif
            }
        }

        /// <summary>
        /// Get a list of personalization segment identifiers that apply to the specified person.
        /// </summary>
        /// <param name="person">A person object.</param>
        /// <param name="rockContext"></param>
        /// <returns></returns>
        private static List<int> GetPersonalizationSegmentIdListForPersonFromDatabase( Person person, RockContext rockContext )
        {
            List<int> personSegmentIdList = null;

            if ( person == null )
            {
                personSegmentIdList = new List<int>();
            }
            else
            {
                // Get the active segments associated with the current person.
                var segmentService = new PersonalizationSegmentService( rockContext );

                var allPersonSegmentIdList = segmentService.GetPersonAliasPersonalizationSegmentQuery()
                    .Where( pap => pap.PersonAliasId == person.PrimaryAliasId.Value )
                    .Select( pap => pap.PersonalizationEntityId );

                personSegmentIdList = segmentService.Queryable()
                    .Where( s => s.IsActive && allPersonSegmentIdList.Contains( s.Id ) )
                    .Select( s => s.Id )
                    .ToList();
            }

            return personSegmentIdList;
        }

        /// <summary>
        /// Get a list of request filter identifiers that apply to the current request.
        /// </summary>
        /// <returns></returns>
        public static List<int> GetPersonalizationRequestFilterIdList()
        {
            var requestFilterIdList = new List<int>();

#if REVIEW_NETFRAMEWORK
            var httpRequest = System.Web.HttpContext.Current?.Request;
            if ( httpRequest != null )
            {
                var rockPage = System.Web.HttpContext.Current?.CurrentHandler as RockPage;

                // Get Request Filters.
                // Prefer any previously determined filters if we are executing in the context of a RockPage,
                // otherwise evaluate the filters for the current request.
                if ( rockPage?.PersonalizationRequestFilterIds != null )
                {
                    requestFilterIdList = rockPage.PersonalizationRequestFilterIds.ToList();
                }
                else
                {
                    // Get the matching filters for the request.
                    var requestFilters = RequestFilterCache.All().Where( a => a.IsActive );
                    foreach ( var requestFilter in requestFilters )
                    {
                        try
                        {
                            if ( requestFilter.RequestMeetsCriteria( httpRequest, null ) )
                            {
                                requestFilterIdList.Add( requestFilter.Id );
                            }
                        }
                        catch ( Exception ex )
                        {
                            ExceptionLogService.LogException( new Exception( $"Error processing personalization request filter: {requestFilter.Name ?? requestFilter.RequestFilterKey}.", ex ) );
                            throw;
                        }
                    }
                }
            }
#else
            var currentRequest = GetCurrentRequest();

            if ( currentRequest != null )
            {
                requestFilterIdList = currentRequest.GetMatchingPersonalizationRequestFilterIds().ToList();
            }
#endif

            return requestFilterIdList;
        }

#if REVIEW_NETFRAMEWORK
        private static SegmentFilterCookieData GetPersonalizationSegmentCookieData( Person currentPerson, HttpContext httpContext )
        {
            var rockSegmentFiltersCookie = GetCookie( httpContext, RequestCookieKey.ROCK_SEGMENT_FILTERS );
            var personalizationPersonAliasId = currentPerson.PrimaryAliasId;
            if ( !personalizationPersonAliasId.HasValue )
            {
                // no visitor or person logged in
                return new SegmentFilterCookieData();
            }

            var cookieValueJson = rockSegmentFiltersCookie?.Value;
            SegmentFilterCookieData segmentFilterCookieData = null;
            if ( cookieValueJson != null )
            {
                segmentFilterCookieData = SegmentFilterCookieData.FromCookieValue( cookieValueJson, false );
                bool isCookieDataValid = false;
                if ( segmentFilterCookieData != null )
                {
                    if ( segmentFilterCookieData.IsSamePersonAlias( personalizationPersonAliasId.Value ) && segmentFilterCookieData.SegmentIdKeys != null )
                    {
                        isCookieDataValid = true;
                    }

                    if ( segmentFilterCookieData.IsStale( RockDateTime.Now ) )
                    {
                        isCookieDataValid = false;
                    }
                }

                if ( !isCookieDataValid )
                {
                    segmentFilterCookieData = null;
                }
            }

            if ( segmentFilterCookieData == null )
            {
                segmentFilterCookieData = new SegmentFilterCookieData();
                segmentFilterCookieData.PersonAliasIdKey = IdHasher.Instance.GetHash( personalizationPersonAliasId.Value );
                segmentFilterCookieData.LastUpdateDateTime = RockDateTime.Now;
                var segmentIdKeys = new PersonalizationSegmentService( RockApp.Current.CreateRockContext() ).GetPersonalizationSegmentIdKeysForPersonAliasId( personalizationPersonAliasId.Value );
                segmentFilterCookieData.SegmentIdKeys = segmentIdKeys;
            }

            return segmentFilterCookieData;
        }

        /// <summary>
        /// Gets the specified cookie. If the cookie is not found in the Request then it checks the Response, otherwise it will return null.
        /// </summary>
        /// <param name="httpContext">The context.</param>
        /// <param name="name">The name.</param>
        /// <returns></returns>
        private static HttpCookie GetCookie( HttpContext httpContext, string name )
        {
            // Make sure the Cookies AllKeys contains a cookie with that name first,
            // otherwise it will automatically create the cookie.
            var request = httpContext.Request;
            if ( request != null && request.Cookies.AllKeys.Contains( name ) )
            {
                return request.Cookies[name];
            }

            var response = httpContext.Response;
            if ( response != null && response.Cookies.AllKeys.Contains( name ) )
            {
                return response.Cookies[name];
            }

            return null;
        }

        /// <summary>
        /// Sets the specified cookie in the active HttpContext.
        /// </summary>
        /// <param name="httpContext">The context.</param>
        /// <param name="cookie">The cookie.</param>
        /// <returns></returns>
        private static void SetCookie( HttpContext httpContext, HttpCookie cookie )
        {
            // Make sure the Cookies AllKeys contains a cookie with that name first,
            // otherwise it will automatically create the cookie.
            var request = httpContext.Request;
            if ( request != null )
            {
                request.Cookies.Set( cookie );
            }

            var response = httpContext.Response;
            if ( response != null )
            {
                response.Cookies.Set( cookie );
            }
        }
#endif
    }
}
