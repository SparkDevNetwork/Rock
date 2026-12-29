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
using Rock.Data;
using Rock.Mobile;
using Rock.Model;
using Rock.Rest.Filters;
using Rock.Security;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Rest.Chat;

#if NETFRAMEWORK
using FromBodyAttribute = System.Web.Http.FromBodyAttribute;
using HttpPostAttribute = System.Web.Http.HttpPostAttribute;
using IActionResult = System.Web.Http.IHttpActionResult;
using NonActionAttribute = System.Web.Http.NonActionAttribute;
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
        /// Keeps the original entry point for callers without an intended alias.
        /// </summary>
        [NonAction]
        public IActionResult MobileSession()
        {
            return MobileSession( null ).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Runs the chat gates for the person signed in to the app, enrols them on their first
        /// open, and answers what the web's chat block is given plus the first church token.
        /// </summary>
        /// <param name="options">The intended caller, if the app supplied one.</param>
        /// <returns>The session, the church's name and campuses, and the first token when the gates passed.</returns>
        [HttpPost]
        [Route( "mobile/session" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMobileSessionBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "2BD9EF73-7AC4-4029-835F-1E1CA14434B2" )]
        public Task<IActionResult> MobileSession( [FromBody] ChatMobileSessionOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => Task.FromResult( ChatSessionHelper.OpenMobileSession( caller, rockContext ) ),
                ( code, message ) => new ChatMobileSessionBag { Session = new ChatShellSessionBag { Gate = code } },
                isCallerRequired: false );
        }

        /// <summary>
        /// Keeps the original entry point for callers without an intended alias.
        /// </summary>
        [NonAction]
        public IActionResult MobileToken()
        {
            return MobileToken( null ).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Signs a fresh church token for the person signed in to the app, after running every
        /// chat gate again, so a person who lost access since chat opened gets no new token.
        /// </summary>
        /// <param name="options">The intended caller, if the app supplied one.</param>
        /// <returns>The token and its expiry, or the gate that refused it.</returns>
        [HttpPost]
        [Route( "mobile/token" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatChurchTokenBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "CAE2AD74-6AA4-4DF5-A3C5-57888F8B217B" )]
        public Task<IActionResult> MobileToken( [FromBody] ChatMobileSessionOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => Task.FromResult( ChatSessionHelper.MintToken( caller, rockContext ) ),
                ( code, message ) => new ChatChurchTokenBag { Gate = code },
                isCallerRequired: false );
        }

        /// <summary>
        /// Starts a direct message with the people chosen, or reopens the one they already have.
        /// Only people cross: the conversation is worked out by Rock, never named by the app.
        /// </summary>
        /// <param name="options">The person the app means to act as, and the people chosen.</param>
        /// <returns>The conversation, or why there is none.</returns>
        [HttpPost]
        [Route( "mobile/direct-message" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatDirectMessageResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "42AEC5A7-AFAC-42CF-B247-692AFA56F38D" )]
        public Task<IActionResult> MobileDirectMessage( [FromBody] ChatMobileDirectMessageOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => ChatDoorHelper.StartDirectMessageAsync( caller, options?.PersonAliasGuids, rockContext ),
                ChatDoorHelper.Refuse );
        }

        /// <summary>
        /// Joins the person to a public or pinned channel, and waits for chat to take it.
        /// </summary>
        /// <param name="options">The person the app means to act as, and the channel.</param>
        /// <returns>Whether the person is in it now, or why not.</returns>
        [HttpPost]
        [Route( "mobile/join" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMembershipResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "8695B05C-8B8E-4EA2-849A-55D2AA3E7017" )]
        public Task<IActionResult> MobileJoin( [FromBody] ChatMobileChannelOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => ChatDoorHelper.JoinChannelAsync( caller, options?.ChannelGuid ?? Guid.Empty, rockContext ),
                ChatDoorHelper.Membership );
        }

        /// <summary>
        /// Takes the person out of a channel that lets them leave, or a group conversation.
        /// </summary>
        /// <param name="options">The person the app means to act as, and the channel.</param>
        /// <returns>Whether the person has left, or why not.</returns>
        [HttpPost]
        [Route( "mobile/leave" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMembershipResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "D0636C71-2160-4A03-A25D-BBAEFEE3671F" )]
        public Task<IActionResult> MobileLeave( [FromBody] ChatMobileChannelOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => ChatDoorHelper.LeaveChannelAsync( caller, options?.ChannelGuid ?? Guid.Empty, rockContext ),
                ChatDoorHelper.Membership );
        }

        /// <summary>
        /// Runs a door for the person signed in to the app, once they are known to be the person the
        /// app means. Starting a conversation, joining and leaving require an alias. Earlier apps
        /// open a session and refresh a token without one.
        /// </summary>
        /// <typeparam name="TResult">The door's answer.</typeparam>
        /// <param name="callerPersonAliasGuid">The person the app means to act as, or null when it named nobody.</param>
        /// <param name="door">The door, given the caller and the context to work in.</param>
        /// <param name="refuse">Makes the door's own kind of refusal from a code and a sentence.</param>
        /// <param name="isCallerRequired">Whether a missing alias must be refused too.</param>
        /// <returns>The door's answer, or why it was not asked.</returns>
        private async Task<IActionResult> RunMobileDoorAsync<TResult>( Guid? callerPersonAliasGuid, Func<Person, RockContext, Task<TResult>> door, Func<string, string, TResult> refuse, bool isCallerRequired = true )
        {
            var refusal = CheckMobileRequest();
            if ( refusal != HttpStatusCode.OK )
            {
                return StatusCode( refusal );
            }

            var caller = RockRequestContext.CurrentPerson;

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                // A request can wait on the phone while one person signs out and another signs in, and
                // the sign-in travels with it. This comes before the door's own gates, whose refusal
                // would tell the first person's app about the second.
                if ( ( isCallerRequired || callerPersonAliasGuid.HasValue )
                    && !ChatDoorHelper.IsCaller( caller, callerPersonAliasGuid ?? Guid.Empty, rockContext ) )
                {
                    return Ok( refuse( ChatDoorHelper.PersonChangedCode, "Your chat session has ended. Open chat again to continue." ) );
                }

                return Ok( await door( caller, rockContext ) );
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
