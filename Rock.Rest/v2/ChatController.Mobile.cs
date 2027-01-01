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
using Rock.Web.Cache;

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
        /// Reads the plain facts on a profile card without rendering the web page.
        /// </summary>
        /// <param name="options">The intended viewer and the person on the card.</param>
        /// <returns>The contact details or bot description the viewer may see.</returns>
        [HttpPost]
        [Route( "mobile/profile-details" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMobileProfileDetailsBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "2CD7BFAD-930C-4497-986A-CA4989A19EC0" )]
        public Task<IActionResult> MobileProfileDetails( [FromBody] ChatMobileProfileOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                async ( caller, rockContext ) =>
                {
                    var answer = await ChatDoorHelper.GetProfileDetailsAsync( caller, options.PersonAliasGuid, rockContext );
                    return new ChatMobileProfileDetailsBag
                    {
                        Code = ChatDoorHelper.OkCode,
                        IsShown = answer.IsShown,
                        IsCheckFailed = answer.IsCheckFailed,
                        Email = answer.Email,
                        MobilePhone = answer.MobilePhone,
                        MobilePhoneUri = answer.MobilePhoneUri,
                        IsBot = answer.IsBot,
                        BotDescription = answer.BotDescription,
                        PersonProfileUrl = ChatSessionHelper.ToPublicUrl( GlobalAttributesCache.Value( "PublicApplicationRoot" ), answer.PersonProfileUrl )
                    };
                },
                ( code, message ) => new ChatMobileProfileDetailsBag { Code = code, Message = message } );
        }

        /// <summary>
        /// Reads the person's own two chat settings, whether their profile details show and whether
        /// anyone may message them, after saving the one the app names, if any.
        /// </summary>
        /// <param name="options">The intended caller, and the setting and value to save, or neither to only read.</param>
        /// <returns>How both settings stand, or why the person may not have or change them.</returns>
        [HttpPost]
        [Route( "mobile/person-settings" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMobilePersonSettingsBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "D26E7C20-7236-4ECA-87F2-1C2DB9333727" )]
        public Task<IActionResult> MobilePersonSettings( [FromBody] ChatMobilePersonSettingsOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => ChatDoorHelper.ReadOrSavePersonSettingsAsync( caller, options.CallerPersonAliasGuid.Value, options.Setting, options.Value, rockContext ),
                ( code, message ) => new ChatMobilePersonSettingsBag { Code = code, Message = message } );
        }

        /// <summary>
        /// Records the birthdate chat asked the person for, where Rock holds none, so that chat can
        /// open. It is asked before the person has a chat session.
        /// </summary>
        /// <param name="options">The intended caller, and the date they gave.</param>
        /// <returns>Whether chat is open to them now, or why not.</returns>
        [HttpPost]
        [Route( "mobile/birthdate" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMobileBirthdateBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "3106FECC-5E22-4E0F-9325-B1BEE9C387C2" )]
        public Task<IActionResult> MobileBirthdate( [FromBody] ChatMobileBirthdateOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => Task.FromResult( ChatDoorHelper.SaveBirthdate( caller, options.Birthdate, rockContext ) ),
                ( code, message ) => new ChatMobileBirthdateBag { Code = code, Message = message } );
        }

        /// <summary>
        /// Reads the changes the caller may make and any last leader they must replace.
        /// </summary>
        /// <param name="options">The intended caller and the room.</param>
        /// <returns>The caller's rights and any leader who needs a successor.</returns>
        [HttpPost]
        [Route( "mobile/member-rights" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMobileMemberRightsBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "FD55845C-75C7-4D36-9676-B33002CBD9ED" )]
        public Task<IActionResult> MobileMemberRights( [FromBody] ChatMobileChannelOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) =>
                {
                    var answer = ChatDoorHelper.GetMemberRights( caller, options.ChannelGuid, rockContext );
                    return Task.FromResult( new ChatMobileMemberRightsBag
                    {
                        Code = ChatDoorHelper.OkCode,
                        CanManageMembers = answer.CanManageMembers,
                        CanRename = answer.CanRename,
                        LastLeaderPersonAliasGuid = answer.LastLeaderPersonAliasGuid
                    } );
                },
                ( code, message ) => new ChatMobileMemberRightsBag { Code = code, Message = message } );
        }

        /// <summary>
        /// Adds the people chosen to a channel or group conversation.
        /// </summary>
        /// <param name="options">The intended caller, room and people chosen.</param>
        /// <returns>Whether they were added, or who could not be.</returns>
        [HttpPost]
        [Route( "mobile/add-members" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMembershipResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "179C6D0B-49E1-4088-BF14-0282D1A045EC" )]
        public Task<IActionResult> MobileAddMembers( [FromBody] ChatMobileAddMembersOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => ChatDoorHelper.AddMembersAsync( caller, options.ChannelGuid, options.PersonAliasGuids, rockContext ),
                ChatDoorHelper.Membership );
        }

        /// <summary>
        /// Removes one member and, when needed, gives the next leader their role.
        /// </summary>
        /// <param name="options">The intended caller, room, member and any successor.</param>
        /// <returns>Whether the member was removed, or why not.</returns>
        [HttpPost]
        [Route( "mobile/remove-member" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMembershipResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "F3FF7513-9AC6-4189-9C65-19E220618A30" )]
        public Task<IActionResult> MobileRemoveMember( [FromBody] ChatMobileRemoveMemberOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => ChatDoorHelper.RemoveMemberAsync( caller, options.ChannelGuid, options.PersonAliasGuid, options.ReplacementPersonAliasGuid, rockContext ),
                ChatDoorHelper.Membership );
        }

        /// <summary>
        /// Names a group conversation or clears its name.
        /// </summary>
        /// <param name="options">The intended caller, group conversation and new name.</param>
        /// <returns>Whether the name was changed, or why not.</returns>
        [HttpPost]
        [Route( "mobile/rename-conversation" )]
        [Authenticate]
        [ExcludeSecurityActions( Security.Authorization.EXECUTE_READ, Security.Authorization.EXECUTE_WRITE, Security.Authorization.EXECUTE_UNRESTRICTED_READ, Security.Authorization.EXECUTE_UNRESTRICTED_WRITE )]
        [ProducesResponse( HttpStatusCode.OK, Type = typeof( ChatMembershipResultBag ) )]
        [ProducesResponse( HttpStatusCode.Unauthorized )]
        [ProducesResponse( HttpStatusCode.Forbidden )]
        [SystemGuid.RestActionGuid( "41FB59AA-3C4D-4FCB-B9C4-411B47E5F11B" )]
        public Task<IActionResult> MobileRenameConversation( [FromBody] ChatMobileRenameConversationOptionsBag options )
        {
            return RunMobileDoorAsync(
                options?.CallerPersonAliasGuid,
                ( caller, rockContext ) => ChatDoorHelper.RenameConversationAsync( caller, options.ChannelGuid, options.Name, rockContext ),
                ChatDoorHelper.Membership );
        }

        /// <summary>
        /// Runs a door for the person signed in to the app, once they are known to be the person the
        /// app means. Only opening a session and refreshing a token allow earlier apps to omit the alias.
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
                    && ChatDoorHelper.IsSomeoneElse( caller, callerPersonAliasGuid, rockContext ) )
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
