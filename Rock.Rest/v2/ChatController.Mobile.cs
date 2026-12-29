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
using System.Net;
using System.Threading.Tasks;

using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Mobile;
using Rock.Rest.Filters;
using Rock.Security;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Rest.Chat;

#if NETFRAMEWORK
using FromBodyAttribute = System.Web.Http.FromBodyAttribute;
using HttpPostAttribute = System.Web.Http.HttpPostAttribute;
using IActionResult = System.Web.Http.IHttpActionResult;
using RouteAttribute = System.Web.Http.RouteAttribute;
#endif

namespace Rock.Rest.v2
{
    /// <summary>
    /// The routes the Rock Mobile app uses for chat. They do not depend on any page or block, so a
    /// notification tap, a background token refresh or a sign-out works with no chat page open.
    /// </summary>
    public sealed partial class ChatController
    {
        /// <summary>
        /// Runs the chat gates for the person signed in to the app, enrols them on their first
        /// open, and answers what the web's chat block is given plus the first church token.
        /// </summary>
        /// <returns>The session, the church's name and campuses, and the first token when the gates passed.</returns>
        [HttpPost]
        [Route( "mobile/session" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMobileSessionBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "2BD9EF73-7AC4-4029-835F-1E1CA14434B2" )]
        public IActionResult MobileSession()
        {
            var refusal = CheckMobileRequest();
            if ( refusal != HttpStatusCode.OK )
            {
                return StatusCode( refusal );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return Ok( ChatSessionHelper.OpenMobileSession( RockRequestContext.CurrentPerson, rockContext ) );
            }
        }

        /// <summary>
        /// Signs a fresh church token for the person signed in to the app, after running every
        /// chat gate again, so a person who lost access since chat opened gets no new token.
        /// </summary>
        /// <returns>The token and its expiry, or the gate that refused it.</returns>
        [HttpPost]
        [Route( "mobile/token" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatChurchTokenBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "CAE2AD74-6AA4-4DF5-A3C5-57888F8B217B" )]
        public IActionResult MobileToken()
        {
            var refusal = CheckMobileRequest();
            if ( refusal != HttpStatusCode.OK )
            {
                return StatusCode( refusal );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return Ok( ChatSessionHelper.MintToken( RockRequestContext.CurrentPerson, rockContext ) );
            }
        }

        /// <summary>
        /// Starts a direct message with the people chosen, or reopens the one they already have.
        /// Only people cross: the conversation is worked out by Rock, never named by the app.
        /// </summary>
        /// <param name="options">The people chosen.</param>
        /// <returns>The conversation, or why there is none.</returns>
        [HttpPost]
        [Route( "mobile/direct-message" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatDirectMessageResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "42AEC5A7-AFAC-42CF-B247-692AFA56F38D" )]
        public async Task<IActionResult> MobileDirectMessage( [FromBody] ChatMobileDirectMessageOptionsBag options )
        {
            var refusal = CheckMobileRequest();
            if ( refusal != HttpStatusCode.OK )
            {
                return StatusCode( refusal );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return Ok( await ChatDoorHelper.StartDirectMessageAsync( RockRequestContext.CurrentPerson, options?.PersonAliasGuids, rockContext ) );
            }
        }

        /// <summary>
        /// Joins the person to a public or pinned channel, and waits for chat to take it.
        /// </summary>
        /// <param name="options">The channel.</param>
        /// <returns>Whether the person is in it now, or why not.</returns>
        [HttpPost]
        [Route( "mobile/join" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMembershipResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "8695B05C-8B8E-4EA2-849A-55D2AA3E7017" )]
        public async Task<IActionResult> MobileJoin( [FromBody] ChatMobileChannelOptionsBag options )
        {
            var refusal = CheckMobileRequest();
            if ( refusal != HttpStatusCode.OK )
            {
                return StatusCode( refusal );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return Ok( await ChatDoorHelper.JoinChannelAsync( RockRequestContext.CurrentPerson, options?.ChannelGuid ?? Guid.Empty, rockContext ) );
            }
        }

        /// <summary>
        /// Takes the person out of a channel that lets them leave, or a group conversation.
        /// </summary>
        /// <param name="options">The channel.</param>
        /// <returns>Whether the person has left, or why not.</returns>
        [HttpPost]
        [Route( "mobile/leave" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMembershipResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "D0636C71-2160-4A03-A25D-BBAEFEE3671F" )]
        public async Task<IActionResult> MobileLeave( [FromBody] ChatMobileChannelOptionsBag options )
        {
            var refusal = CheckMobileRequest();
            if ( refusal != HttpStatusCode.OK )
            {
                return StatusCode( refusal );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                return Ok( await ChatDoorHelper.LeaveChannelAsync( RockRequestContext.CurrentPerson, options?.ChannelGuid ?? Guid.Empty, rockContext ) );
            }
        }

        /// <summary>
        /// Reads the facts the mobile request guard decides on from this request.
        /// </summary>
        /// <returns><see cref="HttpStatusCode.OK"/> when the request may proceed, else the status to refuse it with.</returns>
        private HttpStatusCode CheckMobileRequest()
        {
            // An Origin header that is present but empty still came from a browser.
            var origin = Request.Headers.TryGetValues( "Origin", out var origins ) ? origins.FirstOrDefault() ?? string.Empty : null;
            var isMobileSite = MobileHelper.GetCurrentApplicationSite()?.SiteType == Model.SiteType.Mobile;

            return ChatSessionHelper.CheckMobileRequest(
                Request.Method.Method,
                origin,
                Request.Content?.Headers?.ContentType?.ToString(),
                isMobileSite,
                RequestContext.Principal,
                RockRequestContext );
        }
    }
}
