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
using System.Linq;
using System.Net.Http;
using System.Web.Http;
using System.Web.Security;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Pbx;
using Rock.Rest.Filters;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Rest.Controllers
{
    /// <summary>
    /// Controller of misc utility functions that are used by Rock controls
    /// </summary>
    [Rock.SystemGuid.RestControllerGuid( "C17ADB11-3233-4CE9-B867-8322BD20F41B")]
    public class PbxController : ApiControllerBase
    {
        #region Constants

        private const string OriginateFromPhoneActionGuid = "179FB0CE-E2B1-41ED-9275-4B31F73460A3";

        private const string OriginateFromPersonActionGuid = "266ADF21-63D8-411E-9BA4-1CEE3B533853";

        private const string OriginateFromPhoneByPostActionGuid = "87C5FF7C-1DA1-468D-B681-AA8CAB66AE43";

        private const string OriginateFromPersonByPostActionGuid = "40C30F7E-90C3-4CE3-BEEC-7C713E1DC4F7";

        private static readonly TimeSpan OriginateRateLimitPeriod = TimeSpan.FromMinutes( 1 );

        private static readonly int OriginateRateLimitMaxCalls = 10;

        #endregion Constants

        /// <summary>
        /// Originates the specified source phone.
        /// </summary>
        /// <param name="sourcePhone">The source phone.</param>
        /// <param name="destinationPhone">The destination phone.</param>
        /// <param name="callerId">The caller identifier.</param>
        /// <returns></returns>
        [System.Web.Http.Route( "api/Pbx/Originate" )]
        [HttpGet]
        [Authenticate, Secured]
        [Rock.SystemGuid.RestActionGuid( OriginateFromPhoneActionGuid )]
        public OriginateResponse Originate( string sourcePhone, string destinationPhone, string callerId = null )
        {
            return OriginateFromPhone( sourcePhone, destinationPhone, callerId );
        }

        /// <summary>
        /// Originates a call from the specified source phone.
        /// </summary>
        /// <param name="sourcePhone">The phone number the call is placed from.</param>
        /// <param name="destinationPhone">The phone number to call.</param>
        /// <param name="callerId">The caller ID shown to the person being called.</param>
        /// <returns>The outcome of the call request.</returns>
        [System.Web.Http.Route( "api/Pbx/Originate" )]
        [HttpPost]
        [Authenticate, Secured( Authorization.VIEW )]
        [Rock.SystemGuid.RestActionGuid( OriginateFromPhoneByPostActionGuid )]
        public OriginateResponse OriginateByPost( string sourcePhone, string destinationPhone, string callerId = null )
        {
            return OriginateFromPhone( sourcePhone, destinationPhone, callerId );
        }

        /// <summary>
        /// Originates a call from a source phone number for a caller with ADMINISTRATE on the phone version of the action.
        /// </summary>
        /// <param name="sourcePhone">The phone number the call is placed from.</param>
        /// <param name="destinationPhone">The phone number to call.</param>
        /// <param name="callerId">The caller ID shown to the person being called.</param>
        /// <returns>The outcome of the call request.</returns>
        private OriginateResponse OriginateFromPhone( string sourcePhone, string destinationPhone, string callerId )
        {
            if ( IsBlockedBrowserRequest() )
            {
                return BlockedBrowserRequestResponse();
            }

            var response = new OriginateResponse();

            // get the current person
            var currentPerson = GetPerson();
            if ( currentPerson == null )
            {
                response.Success = false;
                response.Message = "You must be logged in to originate a call.";
                return response;
            }

            var pbxComponent = Rock.Pbx.PbxContainer.GetAllowedActiveComponentWithOriginationSupport( currentPerson );
            if ( pbxComponent == null )
            {
                response.Success = false;
                response.Message = "An active PBX component supporting call origination is secured to allow access.";
                return response;
            }

            // A typed source number can't be tied to the caller, so other callers use the person version.
            if ( !IsAuthorizedForAction( Authorization.ADMINISTRATE, currentPerson, OriginateFromPhoneActionGuid ) )
            {
                response.Success = false;
                response.Message = "You are not allowed to place a call from that number.";
                return response;
            }

            string message = null;
            response.Success = pbxComponent.Originate( sourcePhone, destinationPhone, callerId, out message );
            response.Message = message;

            return response;
        }

        /// <summary>
        /// Originates a call using a person guid as the source and a specific destination phone number. This
        /// allows the system to select the source person's preferred source phone number. For instance they
        /// may currently have their mobile number selected as the origination number.
        /// </summary>
        /// <param name="sourcePersonGuid">The source person unique identifier.</param>
        /// <param name="destinationPhone">The destination phone.</param>
        /// <param name="callerId">The caller identifier. Ignored for callers without ADMINISTRATE, whose own name is used.</param>
        /// <returns></returns>
        [System.Web.Http.Route( "api/Pbx/Originate" )]
        [HttpGet]
        [Authenticate, Secured]
        [Rock.SystemGuid.RestActionGuid( OriginateFromPersonActionGuid )]
        public OriginateResponse Originate( Guid sourcePersonGuid, string destinationPhone, string callerId = null )
        {
            return OriginateFromPerson( sourcePersonGuid, destinationPhone, callerId );
        }

        /// <summary>
        /// Originates a call from the source person's preferred phone number to the destination phone number.
        /// </summary>
        /// <param name="sourcePersonGuid">The unique identifier of the person the call is placed from.</param>
        /// <param name="destinationPhone">The phone number to call.</param>
        /// <param name="callerId">The caller ID shown to the person being called. Ignored for callers without ADMINISTRATE, whose own name is used.</param>
        /// <returns>The outcome of the call request.</returns>
        [System.Web.Http.Route( "api/Pbx/Originate" )]
        [HttpPost]
        [Authenticate, Secured( Authorization.VIEW )]
        [Rock.SystemGuid.RestActionGuid( OriginateFromPersonByPostActionGuid )]
        public OriginateResponse OriginateByPost( Guid sourcePersonGuid, string destinationPhone, string callerId = null )
        {
            return OriginateFromPerson( sourcePersonGuid, destinationPhone, callerId );
        }

        /// <summary>
        /// Originates a call from the source person's preferred phone number.
        /// </summary>
        /// <param name="sourcePersonGuid">The unique identifier of the person the call is placed from.</param>
        /// <param name="destinationPhone">The phone number to call.</param>
        /// <param name="callerId">The caller ID shown to the person being called.</param>
        /// <returns>The outcome of the call request.</returns>
        private OriginateResponse OriginateFromPerson( Guid sourcePersonGuid, string destinationPhone, string callerId )
        {
            if ( IsBlockedBrowserRequest() )
            {
                return BlockedBrowserRequestResponse();
            }

            var response = new OriginateResponse();

            // get the current person
            var currentPerson = GetPerson();
            if ( currentPerson == null )
            {
                response.Success = false;
                response.Message = "You must be logged in to originate a call.";
                return response;
            }

            var pbxComponent = Rock.Pbx.PbxContainer.GetAllowedActiveComponentWithOriginationSupport( currentPerson );
            if ( pbxComponent == null )
            {
                response.Success = false;
                response.Message = "An active PBX component supporting call origination is secured to allow access.";
                return response;
            }

            // The POST action also needs the access a church set on the GET action.
            if ( !IsAuthorizedForAction( Authorization.VIEW, currentPerson, OriginateFromPersonActionGuid ) )
            {
                response.Success = false;
                response.Message = "You are not allowed to place calls.";
                return response;
            }

            var canAdministrate = IsAuthorizedForAction( Authorization.ADMINISTRATE, currentPerson, OriginateFromPersonActionGuid );

            if ( sourcePersonGuid != currentPerson.Guid && !canAdministrate )
            {
                response.Success = false;
                response.Message = "You are not allowed to place a call for another person.";
                return response;
            }

            if ( !canAdministrate )
            {
                /*
                    12/07/26 - JMH

                    Callers without ADMINISTRATE can only call from their own phone, so the
                    caller ID is set to their own name, which is what Rock's own click-to-call
                    sends. The limit is per person and per web node, enough to stop a script
                    without getting in the way of someone clicking numbers.

                    Reason: Keep callers without ADMINISTRATE from setting any caller ID or placing calls in bulk.
                */
                callerId = currentPerson.FullName;

                if ( !RateLimiterCache.TryRecordAction( $"pbx-originate-{currentPerson.Id}", string.Empty, OriginateRateLimitPeriod, OriginateRateLimitMaxCalls ) )
                {
                    response.Success = false;
                    response.Message = "Too many calls have been placed. Please wait a minute and try again.";
                    return response;
                }
            }

            // get the source person object ( the source could be different from the current person)
            var sourcePerson = new PersonService( RockApp.Current.CreateRockContext() ).Get( sourcePersonGuid );

            if ( sourcePerson == null )
            {
                response.Success = false;
                response.Message = "The source person was not found.";
                return response;
            }

            string message = null;
            response.Success = pbxComponent.Originate( sourcePerson, destinationPhone, callerId, out message );
            response.Message = message;

            return response;
        }

        /// <summary>
        /// Determines whether the browser reports the request as anything other than a script call from this site.
        /// </summary>
        /// <returns><c>true</c> if the request must not place a call; <c>false</c> if it is a script call from this site, or comes from a client that doesn't report it and isn't a GET signed in only with the cookie.</returns>
        private bool IsBlockedBrowserRequest()
        {
            /*
                12/07/26 - JMH

                Placing a call changes something, so it should only run from a script on this
                site. A link, redirect, form or image, whether on another site, in an email or
                in content shown inside Rock, can carry the signed-in person's cookie. Browsers
                report these through Sec-Fetch-Site and Sec-Fetch-Dest. The GET actions stay for
                API key integrations, which don't send these headers, and POST is checked too
                because a church can set its cookies to SameSite=None.

                Older browsers send neither header. A GET from one of them that signs in only
                with the cookie is refused, since a link or image can send it. POST from them
                still works, because the cookie isn't sent on a cross-site POST by default.

                Reason: Stop links and pages from placing calls with the signed-in person's cookie.
            */
            var site = GetHeaderValue( "Sec-Fetch-Site" );
            if ( site == null )
            {
                var isCookieOnlyGet = Request.Method == HttpMethod.Get
                    && new HttpRequestMessageWrapper( Request ).Cookies.ContainsKey( FormsAuthentication.FormsCookieName )
                    && GetHeaderValue( HeaderTokens.AuthorizationToken ) == null
                    && GetHeaderValue( HeaderTokens.JWT ) == null;

                if ( isCookieOnlyGet )
                {
                    return true;
                }
            }
            else if ( !site.Equals( "same-origin", StringComparison.OrdinalIgnoreCase ) )
            {
                return true;
            }

            var destination = GetHeaderValue( "Sec-Fetch-Dest" );
            if ( destination != null && !destination.Equals( "empty", StringComparison.OrdinalIgnoreCase ) )
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Gets the first value of a request header.
        /// </summary>
        /// <param name="name">The name of the header.</param>
        /// <returns>The header value, or <c>null</c> if the request doesn't have the header.</returns>
        private string GetHeaderValue( string name )
        {
            return Request.Headers.TryGetValues( name, out var values ) ? values.FirstOrDefault() : null;
        }

        /// <summary>
        /// Creates the response returned when the browser reports that a request didn't come from a script on this site.
        /// </summary>
        /// <returns>A failed call response.</returns>
        private static OriginateResponse BlockedBrowserRequestResponse()
        {
            return new OriginateResponse
            {
                Success = false,
                Message = "Calls can only be placed from Rock's click-to-call."
            };
        }

        /// <summary>
        /// Determines whether the person is authorized for an action on the specified REST action.
        /// </summary>
        /// <param name="action">The security action to check, such as VIEW or ADMINISTRATE.</param>
        /// <param name="person">The person making the request, including one identified by an API key.</param>
        /// <param name="restActionGuid">The unique identifier of the REST action whose security applies.</param>
        /// <returns><c>true</c> if the person is authorized; otherwise, <c>false</c>.</returns>
        private static bool IsAuthorizedForAction( string action, Person person, string restActionGuid )
        {
            /*
                12/01/26 - JMH

                IsCurrentPersonAuthorized reads the person from the request context, which is empty
                for a caller that signs in with an API key. Checking the person this controller
                already resolved keeps API key integrations with ADMINISTRATE working.

                Reason: Allow API key callers with ADMINISTRATE to place calls for other people.

                12/07/26 - JMH

                The POST actions are checked against the matching GET action, so the security
                a church already set on the GET actions applies to both.

                Reason: Keep one place to configure who may place calls.
            */
            return RestActionCache.Get( restActionGuid.AsGuid() )?.IsAuthorized( action, person ) ?? false;
        }

        /// <summary>
        /// Return object of the Originate action
        /// </summary>
        public class OriginateResponse
        {
            /// <summary>
            /// Gets or sets a value indicating whether this <see cref="OriginateResponse"/> is success.
            /// </summary>
            /// <value>
            ///   <c>true</c> if success; otherwise, <c>false</c>.
            /// </value>
            public bool Success { get; set; }

            /// <summary>
            /// Gets or sets the message.
            /// </summary>
            /// <value>
            /// The message.
            /// </value>
            public string Message { get; set; }
        }

        /// <summary>
        /// Gets the PBX component.
        /// </summary>
        /// <param name="currentPerson">The current person.</param>
        /// <returns></returns>
        private PbxComponent GetPbxComponent( Person currentPerson )
        {
            // check that a pbx component is active
            var pbxComponent = Rock.Pbx.PbxContainer.GetActiveComponent();
            if ( pbxComponent == null )
            {
                return null;
            }

            // check that this person is allowed to access this component
            if ( !Rock.Security.Authorization.Authorized( pbxComponent, Authorization.VIEW, currentPerson ) )
            {
                return pbxComponent;
            }

            return null;
        }
    }
}