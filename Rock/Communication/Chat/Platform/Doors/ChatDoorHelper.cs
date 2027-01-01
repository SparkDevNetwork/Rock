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
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Humanizer;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Rest.Chat;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// The doors that change who is in a conversation: starting a direct message from the Chat
    /// block; joining, leaving, adding and removing people and renaming a group conversation; and
    /// the direct message and channel post a workflow sends.
    /// </summary>
    /// <remarks>
    /// Everything a door decides is read from Rock. Whether a group is a chat channel, who is
    /// enrolled and what each person's Open DM resolves to are read through the one projection,
    /// so no second copy of those rules exists here.
    /// </remarks>
    internal static partial class ChatDoorHelper
    {
        #region Constants

        /// <summary>
        /// The code every door answers with when it did what was asked.
        /// </summary>
        internal const string OkCode = "ok";

        /// <summary>
        /// The sign-in changed since the page or app made the request.
        /// </summary>
        internal const string PersonChangedCode = "person_changed";
        internal const string PersonChangedMessage = "Your chat session has ended. Refresh the page to continue.";

        // The contract's code for a platform that gave no usable answer, so asking again is worth it.
        private const string UnavailableCode = "rpc.unavailable";

        private const string ChannelNotFoundCode = "rpc.channel_not_found";

        // How long a workflow's post is tried again. A message a day late is out of its time.
        private static readonly TimeSpan WorkflowPostPatience = TimeSpan.FromDays( 1 );

        // The platform's names for the kinds of channel a door tells apart.
        private const string SharedChannelType = "shared";

        private const string DirectChannelType = "dm";

        // Rock requires a group name, and the platform treats this one as no name at all, as the
        // missed chat email does.
        internal const string DirectMessageName = "Chat Direct Message";

        // How long a start or a join waits for another of the same, whose save it then finds. Longer
        // than a save of nine people takes, and within a workflow's wait. An estimate.
        private static readonly TimeSpan LockWait = TimeSpan.FromSeconds( 5 );

        // The immediate sync's own background timeout, so a workflow waits as long as a push may take.
        private static readonly TimeSpan WorkflowWait = TimeSpan.FromSeconds( 10 );

        // The least of that wait a post starts with. A line a door posts for a person is given two
        // seconds; a workflow may run again and post twice where only the answer was late, so its
        // post is given one more.
        private static readonly TimeSpan PostReserve = TimeSpan.FromSeconds( 3 );

        // The platform's limits rather than Rock's own, so a door refuses exactly what the platform
        // and every client do: the most people a conversation takes besides the one starting it,
        // and the longest name it carries.
        internal static readonly int MaxOthers = ChatWireContract.Limit( "dm_max_others" );

        internal static readonly int MaxNameLength = ChatWireContract.Limit( "dm_name_max_length" );

        #endregion Constants

        #region System line kinds

        /// <summary>
        /// What a system line a door posts is about, which the platform stores beside the line so
        /// every client draws its mark from the kind rather than from the line's English.
        /// </summary>
        internal enum SystemKind
        {
            /// <summary>
            /// Someone joined a channel.
            /// </summary>
            Joined,

            /// <summary>
            /// Someone left a group conversation.
            /// </summary>
            Left,

            /// <summary>
            /// Someone added people.
            /// </summary>
            Added,

            /// <summary>
            /// Someone removed a person.
            /// </summary>
            Removed,

            /// <summary>
            /// Someone named a group conversation or cleared its name.
            /// </summary>
            Renamed
        }

        /// <summary>
        /// The kind as the platform names it.
        /// </summary>
        /// <param name="kind">The kind.</param>
        /// <returns>The platform's name for it.</returns>
        internal static string ToWire( SystemKind kind )
        {
            return kind.ToString().ToLowerInvariant();
        }

        #endregion System line kinds

        #region The door

        /// <summary>
        /// Starts a direct message as the web's chat block and the mobile app ask, reading the
        /// church's settings and whether the caller may start one.
        /// </summary>
        /// <param name="caller">The person starting it, or null when nobody is signed in.</param>
        /// <param name="personAliasGuids">The other people, one to eight, by any of their aliases.</param>
        /// <param name="rockContext">The context the conversation is created in.</param>
        /// <returns>The conversation, or why there is none.</returns>
        internal static Task<ChatDirectMessageResultBag> StartDirectMessageAsync( Person caller, IEnumerable<Guid> personAliasGuids, RockContext rockContext )
        {
            return StartDirectMessageAsync( caller, personAliasGuids, ReadSessionContext( caller, rockContext ), rockContext );
        }

        /// <summary>
        /// Starts a direct message with the people chosen, or reopens the one those exact people
        /// already have, as the first message sent to a draft asks.
        /// </summary>
        /// <param name="caller">The person starting it.</param>
        /// <param name="personAliasGuids">The other people, one to eight, by any of their aliases.</param>
        /// <param name="context">The church's settings and the caller's direct message access.</param>
        /// <param name="rockContext">The context the conversation is created in.</param>
        /// <returns>The conversation, or why there is none.</returns>
        internal static async Task<ChatDirectMessageResultBag> StartDirectMessageAsync( Person caller, IEnumerable<Guid> personAliasGuids, ChatSessionContext context, RockContext rockContext )
        {
            // The same gates a session obeys, so the door is never a way into chat around them.
            var gate = ChatSessionHelper.Evaluate( caller, context, rockContext );
            if ( !gate.Success )
            {
                return Refuse( ChatSessionHelper.ToGateCode( gate.Gate ), "Chat is not available to you right now." );
            }

            // The button is hidden without the right, but a button is not a control.
            if ( !gate.CanStartDm )
            {
                return Refuse( "door.not_allowed", "You are not able to start new conversations." );
            }

            var requested = ( personAliasGuids ?? Enumerable.Empty<Guid>() ).Distinct().ToList();
            if ( requested.Count == 0 || requested.Count > MaxOthers )
            {
                return Refuse( "door.bad_request", ChooseBetweenSentence() );
            }

            var chosen = new PersonAliasService( rockContext ).Queryable()
                .Where( a => requested.Contains( a.Guid ) )
                .Select( a => new { a.Guid, a.PersonId, a.Person.NickName, a.Person.LastName } )
                .ToList()
                .OrderBy( a => requested.IndexOf( a.Guid ) )
                .ToList();

            // A Guid of anything else, a group's included, names nobody.
            if ( chosen.Count != requested.Count )
            {
                return Refuse( "door.not_found", "One of the people chosen could not be found." );
            }

            if ( chosen.Any( a => a.PersonId == caller.Id ) )
            {
                return Refuse( "door.self", "You are already in every conversation you start." );
            }

            // Two aliases of one person are one person, and the request names each person by the
            // first alias it gave for them.
            var others = chosen.GroupBy( a => a.PersonId ).Select( g => g.First() ).ToList();
            var personIds = others.Select( a => a.PersonId ).Concat( new[] { caller.Id } ).ToList();
            var read = ReadDirectMessage( rockContext, context.Configuration, caller.Id, personIds, true );

            // A bot is an identity people post as, never someone to talk to: a direct message to
            // it would reach nobody, or whoever posts as it.
            var otherPersonIds = others.Select( a => a.PersonId ).ToList();
            var botPersonIds = new ChatBotService( rockContext ).Queryable()
                .Where( b => otherPersonIds.Contains( b.PersonId ) )
                .Select( b => b.PersonId )
                .ToList();

            // The projection sees active rows only, so a ban kept on an inactive or archived row of these
            // people's conversation is asked of Rock, as the other doors ask it, before a new one is
            // started beside it.
            var isNewStart = !read.Existing.Any();
            var keptBanPersonId = isNewStart ? KeptBanInConversationOf( rockContext, caller.Id, personIds ) : null;

            // Deceased people are read too, so the session gates refuse them rather than the read missing them.
            var people = isNewStart ? new PersonService( rockContext ).Queryable( true ).Where( p => otherPersonIds.Contains( p.Id ) ).ToList() : null;
            var gateContext = new ChatSessionContext { Configuration = context.Configuration };

            bool IsKeptOut( Person person ) => ChatKeptOut.IsKeptOut( ChatSessionHelper.Evaluate( person, gateContext, rockContext ).Gate, person );

            // Every reason is worked out for everybody, and then the first refused in the order asked is
            // named. Named by reason, one person beside another would tell why chat refuses them.
            var refused = others.Where( other =>
            {
                // Someone the projection leaves out has no row on the platform to put in a
                // conversation, and chat's own author is not a person to talk to.
                var person = read.People[other.PersonId];
                if ( person == null || person.IsGloballyBanned || person.IsInactive || other.Guid == Rock.SystemGuid.Person.CHAT_SYSTEM_AUTHOR.AsGuid() || botPersonIds.Contains( other.PersonId ) )
                {
                    return true;
                }

                // Nobody chat keeps out would see a new conversation, so none is started with them,
                // whatever their own setting or a room they share says. Somebody who has yet to give
                // a birthdate reads it once they have. It also needs each person's Open DM, or a
                // private room they share.
                return isNewStart
                    && ( other.PersonId == keptBanPersonId
                        || IsKeptOut( people.First( p => p.Id == other.PersonId ) )
                        || ( !person.IsOpenDmAllowed && !read.SharedPersonIds.Contains( other.PersonId ) ) );
            } ).ToList().FirstOrDefault();

            // A kept ban that is none of theirs is the caller's own.
            if ( refused != null || keptBanPersonId.HasValue )
            {
                return NotEligible( refused?.Guid, refused?.NickName, refused?.LastName );
            }

            if ( isNewStart )
            {
                // This door enrols nobody, so no person's own row needs pushing with the conversation.
                var (start, channelGuid) = CreateDirectMessage( rockContext, caller.Id, personIds, read, Enumerable.Empty<int>() );
                if ( start == ConversationStart.Refused )
                {
                    return Refuse( "door.not_allowed", "This conversation can't be started." );
                }

                // No sentence, since asking again helps: the page has its own for that.
                if ( start == ConversationStart.Busy )
                {
                    return Refuse( UnavailableCode, null );
                }

                // One made just now never held anybody else, so chat is asked nothing about it.
                if ( start == ConversationStart.Made )
                {
                    var push = await ChatPlatformSyncHelper.FlushAsync( rockContext ).ConfigureAwait( false );

                    // A push still on its way is no failure: the client waits for the conversation to arrive.
                    return new ChatDirectMessageResultBag
                    {
                        Code = OkCode,
                        ChannelGuid = channelGuid,
                        IsPending = push == ChatPlatformSyncHelper.PushOutcome.Pending
                    };
                }

                read = ReadDirectMessage( rockContext, context.Configuration, caller.Id, personIds, false );
            }

            // An existing conversation is reopened even after someone turned Open DM off, but a
            // ban in it is not stepped around by starting again. Every row of its people is asked,
            // not only the live ones the projection reads, so a ban staff left on an archived row
            // beside one they added back refuses here as it would refuse a new start.
            var bans = read.Existing.Select( c => (Conversation: c, PersonId: FirstBannedPerson( rockContext, new List<int> { c.GroupId }, personIds )) ).ToList();
            var open = bans.Where( b => !b.PersonId.HasValue ).Select( b => b.Conversation ).ToList();
            if ( bans.Any() && !open.Any() )
            {
                var banned = others.FirstOrDefault( o => o.PersonId == bans.First().PersonId );
                return NotEligible( banned?.Guid, banned?.NickName, banned?.LastName );
            }

            // The client sends its message to whichever conversation is answered here, so none is
            // while chat may still hold somebody there who has left it. Each person is asked for by
            // their primary alias, since chat may not know an older one the client chose them by.
            var (existing, refusal) = await ConversationHeldAlikeAsync( rockContext, open, caller, others.Select( o => read.People[o.PersonId].PrimaryAliasGuid ), () => ChatPlatformSyncHelper.AwaitedPushBudget ).ConfigureAwait( false );
            switch ( refusal )
            {
                case null:
                    return new ChatDirectMessageResultBag { Code = OkCode, ChannelGuid = existing.Guid };

                case ConversationRefusal.NotTaken:
                    return Refuse( UnavailableCode, "Chat is still catching up with who is in this conversation. Try again later." );

                case ConversationRefusal.NoneNamed:
                    return await WhyNoneNamedAsync( caller, open.FirstOrDefault(), others.Select( o => read.People[o.PersonId].PrimaryAliasGuid ) ).ConfigureAwait( false );

                default:
                    // No sentence where asking again may help: the page has its own for that.
                    return Refuse( UnavailableCode, null );
            }
        }

        /// <summary>
        /// Saves one of the caller's own chat settings, show my profile details or let anyone
        /// message me, and pushes it before answering.
        /// </summary>
        /// <param name="caller">The person changing their own setting.</param>
        /// <param name="shownPersonAliasGuid">
        /// The person the page shows the settings of, by any of their aliases. Anyone but the
        /// caller means the page outlived its sign-in, and nothing is written.
        /// </param>
        /// <param name="setting">"profile_details" or "open_dm".</param>
        /// <param name="value">On or off.</param>
        /// <param name="context">The church's settings, for the session gates.</param>
        /// <param name="rockContext">The context the person is saved in.</param>
        /// <returns>Whether it was saved, and whether the platform had taken it yet.</returns>
        internal static async Task<ChatPersonSettingResultBag> SavePersonSettingAsync( Person caller, Guid shownPersonAliasGuid, string setting, bool value, ChatSessionContext context, RockContext rockContext )
        {
            // A window left open can send this after another window signed someone else in, and the
            // sign-in travels with the request, so the change would land on the wrong person.
            if ( IsSomeoneElse( caller, shownPersonAliasGuid, rockContext ) )
            {
                return new ChatPersonSettingResultBag { Code = PersonChangedCode, Message = PersonChangedMessage };
            }

            // The same gates a session obeys, so nobody chat refuses can change how chat shows them.
            var gate = ChatSessionHelper.Evaluate( caller, context, rockContext );
            if ( !gate.Success )
            {
                return new ChatPersonSettingResultBag { Code = ChatSessionHelper.ToGateCode( gate.Gate ), Message = "Chat is not available to you right now." };
            }

            var isProfileDetails = setting == "profile_details";
            if ( !isProfileDetails && setting != "open_dm" )
            {
                return new ChatPersonSettingResultBag { Code = "door.bad_request", Message = "That setting can't be changed here." };
            }

            // Only the setting named is written: the other may be null, meaning it follows the
            // church's default, and writing both would turn that into a fixed value.
            var person = new PersonService( rockContext ).Get( caller.Id );
            if ( isProfileDetails )
            {
                person.IsChatProfilePublic = value;
            }
            else
            {
                person.IsChatOpenDirectMessageAllowed = value;
            }

            // The person's save hook records the change for the immediate sync, and this waits for it.
            // On or off is all that changes, so an old value of theirs that Rock would refuse today,
            // such as an email address, does not stop it.
            if ( !TrySave( rockContext, isValidated: false ) )
            {
                return new ChatPersonSettingResultBag { Code = "door.not_allowed", Message = "That setting can't be changed." };
            }

            var push = await ChatPlatformSyncHelper.FlushAsync( rockContext ).ConfigureAwait( false );

            return new ChatPersonSettingResultBag
            {
                Code = OkCode,
                IsPending = push == ChatPlatformSyncHelper.PushOutcome.Pending
            };
        }

        /// <summary>
        /// Saves one of the caller's own chat settings when the app names one, as the web's page
        /// does, and answers how both stand. The app has no page to read them from.
        /// </summary>
        /// <param name="caller">The person signed in to the app.</param>
        /// <param name="callerPersonAliasGuid">The person the app means, by any of their aliases.</param>
        /// <param name="setting">"profile_details" or "open_dm", or null to change nothing.</param>
        /// <param name="value">On or off, or null to change nothing.</param>
        /// <param name="rockContext">The context the person is read and saved in.</param>
        /// <returns>Both settings, or why the caller may not have or change them.</returns>
        internal static async Task<ChatMobilePersonSettingsBag> ReadOrSavePersonSettingsAsync( Person caller, Guid callerPersonAliasGuid, string setting, bool? value, RockContext rockContext )
        {
            // The session gates and nothing more: the Direct Message Access data view is not read,
            // since nothing here starts a conversation.
            var configuration = ChatPlatformConfigurationService.Read();
            var context = new ChatSessionContext { Configuration = configuration };
            var isPending = false;

            if ( setting != null || value.HasValue )
            {
                // Half a change is none: without its value, the setting is refused as an unknown one is.
                var saved = await SavePersonSettingAsync( caller, callerPersonAliasGuid, value.HasValue ? setting : null, value ?? false, context, rockContext ).ConfigureAwait( false );
                if ( saved.Code != OkCode )
                {
                    return new ChatMobilePersonSettingsBag { Code = saved.Code, Message = saved.Message };
                }

                isPending = saved.IsPending;
            }
            else
            {
                var gate = ChatSessionHelper.Evaluate( caller, context, rockContext );
                if ( !gate.Success )
                {
                    return new ChatMobilePersonSettingsBag { Code = ChatSessionHelper.ToGateCode( gate.Gate ), Message = "Chat is not available to you right now." };
                }
            }

            // From the database, since the caller was read before the change. A person who never chose
            // follows the church's default, as the projection tells the platform.
            var chosen = new PersonService( rockContext ).GetSelect( caller.Id, p => new { p.IsChatProfilePublic, p.IsChatOpenDirectMessageAllowed } );

            return new ChatMobilePersonSettingsBag
            {
                Code = OkCode,
                IsPending = isPending,
                IsShowingProfileDetails = IsShowingProfileDetails( chosen.IsChatProfilePublic, configuration.AreChatProfilesVisible ),
                IsOpenDirectMessageAllowed = chosen.IsChatOpenDirectMessageAllowed ?? configuration.IsOpenDirectMessagingAllowed
            };
        }

        /// <summary>
        /// Records the birthdate chat asked the caller for, as the web's page does, and answers
        /// whether chat is open to them now.
        /// </summary>
        /// <param name="caller">The person signed in to the app.</param>
        /// <param name="birthdate">The date given, as "yyyy-MM-dd".</param>
        /// <param name="rockContext">The context the person is read and saved in.</param>
        /// <returns>Ok when chat is open to them, or why it is not.</returns>
        internal static ChatMobileBirthdateBag SaveBirthdate( Person caller, string birthdate, RockContext rockContext )
        {
            // Anything else leaves year 1, which the save refuses.
            DateTime.TryParseExact( birthdate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date );

            var result = ChatSessionHelper.SaveBirthdate( caller, date.Year, date.Month, date.Day, rockContext );

            // As on the web, the session decides once chat no longer asks: staff or another device may
            // have given the birthdate first, and a repeat of a lost answer finds it there.
            var gate = result.Session.Gate;
            if ( gate == ChatSessionHelper.ToGateCode( ChatMintGate.Ok ) )
            {
                return new ChatMobileBirthdateBag { Code = OkCode };
            }

            if ( gate != ChatSessionHelper.ToGateCode( ChatMintGate.AgeVerificationRequired ) )
            {
                return new ChatMobileBirthdateBag
                {
                    Code = gate,
                    Message = gate == ChatSessionHelper.ToGateCode( ChatMintGate.AgeRestricted ) ? "Chat is not available at your age." : "Chat is not available to you right now."
                };
            }

            if ( result.Code == ChatBirthdateCode.NotSaved )
            {
                return new ChatMobileBirthdateBag { Code = "door.not_allowed", Message = "Your birthdate can't be saved. Ask your organization to add it to your profile." };
            }

            return new ChatMobileBirthdateBag
            {
                Code = result.Code,
                Message = result.Code == ChatBirthdateCode.BirthdateRecorded
                    ? "Rock already has part of your birthdate, and this date does not match it. Ask your organization to correct it on your profile."
                    : "That date is incomplete, does not exist, is after today, or is too long ago. Check it and try again."
            };
        }

        #endregion The door

        #region The membership doors

        /// <summary>
        /// Joins the caller to a channel as the web's chat block and the mobile app ask, reading the
        /// church's settings.
        /// </summary>
        /// <param name="caller">The person joining, or null when nobody is signed in.</param>
        /// <param name="channelGuid">The channel, as the browser or the app names it.</param>
        /// <param name="rockContext">The context the membership is saved in.</param>
        /// <returns>Whether the caller is in the channel now, and whether the platform had taken it yet.</returns>
        internal static Task<ChatMembershipResultBag> JoinChannelAsync( Person caller, Guid channelGuid, RockContext rockContext )
        {
            return JoinChannelAsync( caller, channelGuid, ReadSessionContext( caller, rockContext ), rockContext );
        }

        /// <summary>
        /// Joins the caller to a public or pinned channel, as the Join button or a first send into
        /// it asks.
        /// </summary>
        /// <param name="caller">The person joining.</param>
        /// <param name="channelGuid">The channel, as the browser names it.</param>
        /// <param name="context">The church's settings, for the session gates.</param>
        /// <param name="rockContext">The context the membership is saved in.</param>
        /// <returns>Whether the caller is in the channel now, and whether the platform had taken it yet.</returns>
        internal static async Task<ChatMembershipResultBag> JoinChannelAsync( Person caller, Guid channelGuid, ChatSessionContext context, RockContext rockContext )
        {
            var gate = ChatSessionHelper.Evaluate( caller, context, rockContext );
            if ( !gate.Success )
            {
                return Membership( ChatSessionHelper.ToGateCode( gate.Gate ), "Chat is not available to you right now." );
            }

            var room = ReadRoom( rockContext, context.Configuration, channelGuid, caller, Enumerable.Empty<int>() );
            if ( room == null )
            {
                return Membership( "door.not_found", "That channel could not be found." );
            }

            // Only a shared room everyone can read is joined, and a ban is never stepped around by
            // joining again.
            var isJoinable = room.Channel.ChannelType == SharedChannelType && ( room.Channel.IsPublic || room.Channel.IsAlwaysShown );
            if ( !isJoinable || room.BannedPersonIds.Contains( caller.Id ) )
            {
                return Membership( "door.not_allowed", "You can't join this channel." );
            }

            // A join sent twice is done once, and the second posts no second line.
            if ( room.LivePersonIds.Contains( caller.Id ) )
            {
                return Membership( OkCode, null );
            }

            // No sentence where the lock was not had in time, since asking again helps, as for a start.
            var answer = Membership( UnavailableCode, null );

            // The lock, the read and the save are one transaction. Two joins of one person at once, on
            // any of the church's servers, make one membership: the second waits until the first has
            // committed, then finds the person in and posts no second line.
            var isJoined = rockContext.WrapTransactionIf( () =>
            {
                if ( !TryLock( rockContext, "join:" + room.GroupId + "-" + caller.Id ) )
                {
                    return false;
                }

                answer = Membership( "door.not_allowed", "You can't join this channel." );
                if ( HoldsBannedRow( rockContext, room.GroupId, caller.Id ) )
                {
                    return false;
                }

                var isIn = new GroupMemberService( rockContext ).Queryable()
                    .Any( m => m.GroupId == room.GroupId && m.PersonId == caller.Id && m.GroupMemberStatus == GroupMemberStatus.Active );
                if ( isIn )
                {
                    answer = Membership( OkCode, null );
                    return false;
                }

                AddOrRestoreMember( rockContext, room.GroupId, caller.Id );

                return HasCapacityFor( rockContext, room.GroupId, new List<int> { caller.Id } ) && TrySave( rockContext );
            } );

            if ( !isJoined )
            {
                return answer;
            }

            return await FinishAsync( context.Configuration, rockContext, channelGuid, caller.FullName + " joined the channel.", SystemKind.Joined ).ConfigureAwait( false );
        }

        /// <summary>
        /// Takes the caller out of a channel or a group conversation as the web's chat block and the
        /// mobile app ask, reading the church's settings.
        /// </summary>
        /// <param name="caller">The person leaving, or null when nobody is signed in.</param>
        /// <param name="channelGuid">The channel, as the browser or the app names it.</param>
        /// <param name="rockContext">The context the membership is removed in.</param>
        /// <returns>Whether the caller has left, and whether the platform had taken it yet.</returns>
        internal static Task<ChatMembershipResultBag> LeaveChannelAsync( Person caller, Guid channelGuid, RockContext rockContext )
        {
            return LeaveChannelAsync( caller, channelGuid, ReadSessionContext( caller, rockContext ), rockContext );
        }

        /// <summary>
        /// Takes the caller out of a channel that lets them leave, or a group conversation, and out
        /// of the Rock group with it.
        /// </summary>
        /// <param name="caller">The person leaving.</param>
        /// <param name="channelGuid">The channel, as the browser names it.</param>
        /// <param name="context">The church's settings, for the session gates.</param>
        /// <param name="rockContext">The context the membership is removed in.</param>
        /// <returns>Whether the caller has left, and whether the platform had taken it yet.</returns>
        internal static async Task<ChatMembershipResultBag> LeaveChannelAsync( Person caller, Guid channelGuid, ChatSessionContext context, RockContext rockContext )
        {
            var gate = ChatSessionHelper.Evaluate( caller, context, rockContext );
            if ( !gate.Success )
            {
                return Membership( ChatSessionHelper.ToGateCode( gate.Gate ), "Chat is not available to you right now." );
            }

            var room = ReadRoom( rockContext, context.Configuration, channelGuid, caller, Enumerable.Empty<int>() );
            if ( room == null )
            {
                return Membership( "door.not_found", "That channel could not be found." );
            }

            // Leaving takes every row the person holds here that is not archived, so a ban on one of
            // those is staff's to lift, not the person's to walk out of. A banned row staff already
            // archived is not taken and keeps its ban, so it does not stand in the way.
            var taken = RowsARemovalTakes( rockContext, room.GroupId, caller.Id );
            if ( taken.IsBanned )
            {
                return Membership( "door.not_allowed", "You can't leave this channel." );
            }

            if ( !taken.IsMember )
            {
                return Membership( "door.not_member", "You're not in this conversation." );
            }

            // A conversation of two is hidden rather than left, so the other person is never left
            // talking to nobody.
            var isDirect = room.Channel.ChannelType == DirectChannelType;
            var mayLeave = isDirect
                ? room.PersonCount > 2
                : room.Channel.ChannelType == SharedChannelType && room.Channel.IsLeaveAllowed;
            if ( !mayLeave )
            {
                return Membership( "door.not_allowed", isDirect ? "A conversation of two can be hidden but not left." : "This channel can't be left." );
            }

            RemoveMember( rockContext, room.GroupId, caller.Id );
            if ( !TrySave( rockContext ) )
            {
                return Membership( "door.not_allowed", isDirect ? "You can't leave this conversation." : "You can't leave this channel." );
            }

            return await FinishAsync( context.Configuration, rockContext, channelGuid, isDirect ? caller.FullName + " left the conversation." : null, SystemKind.Left, caller ).ConfigureAwait( false );
        }

        /// <summary>
        /// Adds the chosen people under the current chat settings.
        /// </summary>
        internal static Task<ChatMembershipResultBag> AddMembersAsync( Person caller, Guid channelGuid, IEnumerable<Guid> personAliasGuids, RockContext rockContext )
        {
            return AddMembersAsync( caller, channelGuid, personAliasGuids, ReadSessionContext( caller, rockContext ), rockContext );
        }

        /// <summary>
        /// Adds people to a shared channel the caller manages, or to a group conversation the caller
        /// is in.
        /// </summary>
        /// <param name="caller">The person adding.</param>
        /// <param name="channelGuid">The channel, as the browser names it.</param>
        /// <param name="personAliasGuids">The people, one to eight, by any of their aliases.</param>
        /// <param name="context">The church's settings, for the session gates.</param>
        /// <param name="rockContext">The context the memberships are saved in.</param>
        /// <returns>Whether they were added, or who could not be.</returns>
        internal static async Task<ChatMembershipResultBag> AddMembersAsync( Person caller, Guid channelGuid, IEnumerable<Guid> personAliasGuids, ChatSessionContext context, RockContext rockContext )
        {
            var gate = ChatSessionHelper.Evaluate( caller, context, rockContext );
            if ( !gate.Success )
            {
                return Membership( ChatSessionHelper.ToGateCode( gate.Gate ), "Chat is not available to you right now." );
            }

            var requested = ( personAliasGuids ?? Enumerable.Empty<Guid>() ).Distinct().ToList();
            if ( requested.Count == 0 || requested.Count > MaxOthers )
            {
                return Membership( "door.bad_request", ChooseBetweenSentence() );
            }

            var chosen = new PersonAliasService( rockContext ).Queryable()
                .Where( a => requested.Contains( a.Guid ) )
                .Select( a => new { a.Guid, a.PersonId } )
                .ToList()
                // In the order asked, which the database does not keep and the line posted follows.
                .OrderBy( a => requested.IndexOf( a.Guid ) )
                .ToList();
            if ( chosen.Count != requested.Count )
            {
                var missing = requested.First( g => !chosen.Any( a => a.Guid == g ) );
                return PersonNotFound( missing, "One of the people chosen could not be found." );
            }

            // Two aliases of one person are one person, named by the first alias given for them.
            var others = chosen.GroupBy( a => a.PersonId ).Select( g => g.First() ).ToList();
            if ( others.Any( o => o.PersonId == caller.Id ) )
            {
                return Membership( "door.bad_request", "You're already in it." );
            }

            var room = ReadRoom( rockContext, context.Configuration, channelGuid, caller, others.Select( o => o.PersonId ) );
            if ( room == null )
            {
                return Membership( "door.not_found", "That channel could not be found." );
            }

            var refusal = RefuseManaging( rockContext, room, caller, gate, "You can't add people to this channel." );
            if ( refusal != null )
            {
                return refusal;
            }

            var isDirect = room.Channel.ChannelType == DirectChannelType;
            var newcomers = others.Where( o => !room.LivePersonIds.Contains( o.PersonId ) ).ToList();
            if ( isDirect && room.PersonCount + newcomers.Count > MaxOthers + 1 )
            {
                return Membership( "door.bad_request", ConversationHoldsAtMostSentence() );
            }

            // Everyone is checked before anyone is added, so a refusal adds nobody.
            // A list, because Entity Framework translates a list's Contains and not a projection's.
            var newcomerIds = newcomers.Select( n => n.PersonId ).ToList();
            // Deceased people are read too, so the session gates refuse them rather than the read missing them.
            var people = new PersonService( rockContext ).Queryable( true ).Where( p => newcomerIds.Contains( p.Id ) ).ToList();
            var gateContext = new ChatSessionContext { Configuration = context.Configuration };

            // A conversation takes only someone the caller could start one with: their Open DM is
            // on, or the two share a private room.
            var read = isDirect && newcomers.Any()
                ? ReadDirectMessage( rockContext, context.Configuration, caller.Id, newcomerIds.Concat( new[] { caller.Id } ).ToList(), true )
                : null;

            // Asked once, for whether each may be added and whether adding them enrolls them.
            var gates = people.ToDictionary( p => p.Id, p => ChatSessionHelper.Evaluate( p, gateContext, rockContext ) );
            var bannedHere = BannedPeople( rockContext, new List<int> { room.GroupId }, newcomerIds );

            // Every reason is worked out for everybody, and then the first refused in the order asked is
            // named. Named by reason, one person beside another would tell why chat refuses them.
            var refused = newcomers.Where( newcomer =>
            {
                if ( room.BannedPersonIds.Contains( newcomer.PersonId )
                    || bannedHere.Contains( newcomer.PersonId )
                    || ChatKeptOut.IsKeptOut( gates[newcomer.PersonId].Gate, people.First( p => p.Id == newcomer.PersonId ) ) )
                {
                    return true;
                }

                var projected = read?.People[newcomer.PersonId];

                return isDirect
                    && ( projected == null || projected.IsGloballyBanned || projected.IsInactive
                        || ( !projected.IsOpenDmAllowed && !read.SharedPersonIds.Contains( newcomer.PersonId ) ) );
            } ).ToList().FirstOrDefault();

            if ( refused != null )
            {
                return NotAddable( refused.Guid, people.First( p => p.Id == refused.PersonId ).FullName );
            }

            if ( !newcomers.Any() )
            {
                return Membership( OkCode, null );
            }

            // Everyone goes in the one save, so Rock asks its own rules of them all before it writes
            // any of them, and a refusal leaves nobody added or enrolled. Someone who has never opened
            // chat is enrolled, unless they have yet to give a birthdate.
            ChatSessionHelper.StageEnrollment( gates, rockContext );

            foreach ( var person in people )
            {
                // Their own row goes with the push, since a membership needs its person on the platform.
                ChatPlatformSyncHelper.RecordPersonChange( rockContext, person.Id );
                // The line below names the caller as well, so the save posts none of its own.
                ChatPlatformSyncHelper.RecordAnnounced( rockContext, AddOrRestoreMember( rockContext, room.GroupId, person.Id ) );
            }

            if ( !HasCapacityFor( rockContext, room.GroupId, newcomerIds ) || !TrySave( rockContext ) )
            {
                // Rock's own message names the person and the requirement, which not everyone who
                // may add people here is meant to learn, so the sentence names neither.
                return Membership( "door.not_allowed", "Nobody was added. This channel may be full, or someone may not meet its requirements." );
            }

            var names = newcomers.Select( n => people.First( p => p.Id == n.PersonId ).FullName ).ToList();
            return await FinishAsync( context.Configuration, rockContext, channelGuid, caller.FullName + " added " + JoinNames( names ) + ".", SystemKind.Added ).ConfigureAwait( false );
        }

        /// <summary>
        /// Reads the rights the current chat settings give the caller.
        /// </summary>
        internal static ChatMemberRightsBag GetMemberRights( Person caller, Guid channelGuid, RockContext rockContext )
        {
            return GetMemberRights( caller, channelGuid, ReadSessionContext( caller, rockContext ), rockContext );
        }

        /// <summary>
        /// What the caller may change about a room, by the rules the add, remove and rename doors
        /// apply, and for a Chat Administrator which leader the remove door would ask a successor
        /// for, so the screen offers only what those doors would allow.
        /// </summary>
        /// <param name="caller">The person asking.</param>
        /// <param name="channelGuid">The channel, as the browser names it.</param>
        /// <param name="context">The church's settings, for the session gates.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The caller's rights in the room; none where chat refuses them or the room is not a channel.</returns>
        internal static ChatMemberRightsBag GetMemberRights( Person caller, Guid channelGuid, ChatSessionContext context, RockContext rockContext )
        {
            var gate = ChatSessionHelper.Evaluate( caller, context, rockContext );
            if ( !gate.Success )
            {
                return new ChatMemberRightsBag();
            }

            // Only a Chat Administrator may remove a leader, so only they pay for reading the
            // leaders. No person has id zero, so every leader read counts as one the projection
            // confirms, the same few a removal would ask about.
            var leaderIds = ChatSessionHelper.IsChatAdministrator( caller.Id, rockContext )
                ? ReadLeaders( rockContext, channelGuid, 0 ).OtherLeaderIds
                : new List<int>();

            // One projection call, the leaders asked about beside the caller.
            var room = ReadRoom( rockContext, context.Configuration, channelGuid, caller, leaderIds );
            if ( room == null )
            {
                return new ChatMemberRightsBag();
            }

            // Managing membership does not entitle the caller to see a private group's leader.
            var canReadChannel = room.Channel.ChannelType == SharedChannelType
                && !room.BannedPersonIds.Contains( caller.Id )
                && ( room.Channel.IsPublic || room.Channel.IsAlwaysShown || room.LivePersonIds.Contains( caller.Id ) );
            var lastLeaderId = canReadChannel
                ? LastLeaderOf( leaderIds, room.LivePersonIds, room.UnlistedPersonIds )
                : null;

            return new ChatMemberRightsBag
            {
                CanManageMembers = RefuseManaging( rockContext, room, caller, gate, null ) == null,
                CanRename = RefuseRenaming( room, caller ) == null,
                LastLeaderPersonAliasGuid = lastLeaderId.HasValue ? new PersonAliasService( rockContext ).GetPrimaryAliasGuid( lastLeaderId.Value ) : null
            };
        }

        /// <summary>
        /// Renames a conversation under the current chat settings.
        /// </summary>
        internal static Task<ChatMembershipResultBag> RenameConversationAsync( Person caller, Guid channelGuid, string name, RockContext rockContext )
        {
            return RenameConversationAsync( caller, channelGuid, name, ReadSessionContext( caller, rockContext ), rockContext );
        }

        /// <summary>
        /// Renames a group conversation the caller is in, or gives it back its members' names when
        /// the name is blank.
        /// </summary>
        /// <param name="caller">The person renaming.</param>
        /// <param name="channelGuid">The conversation, as the browser names it.</param>
        /// <param name="name">The new name, or blank for none.</param>
        /// <param name="context">The church's settings, for the session gates.</param>
        /// <param name="rockContext">The context the group is saved in.</param>
        /// <returns>Whether it was renamed, and whether the platform had taken it yet.</returns>
        internal static async Task<ChatMembershipResultBag> RenameConversationAsync( Person caller, Guid channelGuid, string name, ChatSessionContext context, RockContext rockContext )
        {
            var gate = ChatSessionHelper.Evaluate( caller, context, rockContext );
            if ( !gate.Success )
            {
                return Membership( ChatSessionHelper.ToGateCode( gate.Gate ), "Chat is not available to you right now." );
            }

            var room = ReadRoom( rockContext, context.Configuration, channelGuid, caller, Enumerable.Empty<int>() );
            if ( room == null )
            {
                return Membership( "door.not_found", "That conversation could not be found." );
            }

            var refusal = RefuseRenaming( room, caller );
            if ( refusal != null )
            {
                return refusal;
            }

            var trimmed = ( name ?? string.Empty ).Trim();
            if ( trimmed.Length > MaxNameLength )
            {
                return Membership( "door.bad_request", $"A name is at most {MaxNameLength} characters." );
            }

            // Typed, it would be announced as the new name and then read as none.
            if ( trimmed == DirectMessageName )
            {
                return Membership( "door.bad_request", $"\"{DirectMessageName}\" is the name of a conversation without one. Choose another name." );
            }

            // Rock requires a name, and chat reads its placeholder as none, showing the members' names.
            var group = new GroupService( rockContext ).Get( room.GroupId );
            group.Name = trimmed.Length == 0 ? DirectMessageName : trimmed;
            ChatPlatformSyncHelper.RecordGroupChange( rockContext, channelGuid );
            if ( !TrySave( rockContext ) )
            {
                return Membership( "door.not_allowed", "This conversation can't be renamed." );
            }

            var line = trimmed.Length == 0
                ? caller.FullName + " removed the conversation's name."
                : caller.FullName + " named the conversation " + trimmed + ".";

            // Clearing the name reads "removed", yet it is a rename like any other.
            return await FinishAsync( context.Configuration, rockContext, channelGuid, line, SystemKind.Renamed ).ConfigureAwait( false );
        }

        #endregion The membership doors

        #region Workflow posts

        /// <summary>
        /// Sends a workflow's direct message from one person to another, the administrator's act:
        /// neither the recipient's Open DM nor the sender's direct message access is asked, both
        /// people are enrolled, a recipient who has yet to give a birthdate only once they do, and
        /// the conversation is made when they have none. It is posted only
        /// where chat holds the same people as Rock, so nobody who has left still reads it.
        /// </summary>
        /// <param name="senderPersonId">The person the message is from.</param>
        /// <param name="recipientPersonId">The person it is to.</param>
        /// <param name="body">The message.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="postKey">The key of this message of the workflow's step, from <see cref="ReadWorkflowPostKey"/>, or null for none.</param>
        /// <returns>The message posted, or the code and text of why it was not.</returns>
        internal static ChatDoorOutcome SendWorkflowDirectMessage( int senderPersonId, int recipientPersonId, string body, ChatPlatformConfiguration configuration, Guid? postKey = null )
        {
            return RunWorkflowPost( configuration, async stopwatch =>
            {
                if ( senderPersonId == recipientPersonId )
                {
                    return Outcome( "door.self", "A direct message needs a sender and a different recipient." );
                }

                using ( var rockContext = new RockContext() )
                {
                    var personService = new PersonService( rockContext );
                    var people = new[] { personService.Get( senderPersonId ), personService.Get( recipientPersonId ) };

                    if ( people.Any( p => p == null ) )
                    {
                        return Outcome( "door.not_found", "The sender or the recipient could not be found." );
                    }

                    var refused = RefusedByGates( people[0], people[1], configuration, rockContext );
                    if ( refused != null )
                    {
                        return refused;
                    }

                    // Open DM and shared rooms are not asked, so the sharing read is skipped.
                    var personIds = people.Select( p => p.Id ).ToList();
                    var read = ReadDirectMessage( rockContext, configuration, senderPersonId, personIds, false );

                    // The administrator's act still does not step around a ban in the conversation,
                    // nor one kept on an inactive or archived row the projection does not read.
                    if ( read.Existing.Any( c => c.IsAnyoneBanned ) || KeptBanInConversationOf( rockContext, senderPersonId, personIds ).HasValue )
                    {
                        return Outcome( "door.target_not_eligible", "Someone in this conversation is banned from it." );
                    }

                    Guid? channelGuid = null;
                    if ( !read.Existing.Any() )
                    {
                        var made = CreateDirectMessage( rockContext, senderPersonId, personIds, read, personIds );
                        if ( made.Start == ConversationStart.Busy )
                        {
                            return Outcome( UnavailableCode, "This conversation is being started by somebody else. Nothing was sent; try again in a few minutes." );
                        }

                        if ( made.Start == ConversationStart.Refused )
                        {
                            return Outcome( "door.not_allowed", "Rock did not save the conversation. A workflow or one of the group type's rules stopped it." );
                        }

                        // One made just now never held anybody else, so it only has to be there.
                        if ( made.Start == ConversationStart.Made )
                        {
                            if ( await ChatPlatformSyncHelper.FlushAsync( rockContext, Remaining( stopwatch ) ).ConfigureAwait( false ) != ChatPlatformSyncHelper.PushOutcome.Applied )
                            {
                                return NotSent( ConversationRefusal.NotTaken );
                            }

                            channelGuid = made.ChannelGuid;
                        }
                        else
                        {
                            read = ReadDirectMessage( rockContext, configuration, senderPersonId, personIds, false );
                        }
                    }

                    if ( !channelGuid.HasValue )
                    {
                        // Both may only just have been enrolled, so their own rows go with the push.
                        personIds.ForEach( id => ChatPlatformSyncHelper.RecordPersonChange( rockContext, id ) );

                        var (conversation, refusal) = await ConversationHeldAlikeAsync( rockContext, read.Existing, people[0], new[] { people[1].PrimaryAliasGuid.Value }, () => Remaining( stopwatch ) ).ConfigureAwait( false );
                        if ( refusal.HasValue )
                        {
                            return NotSent( refusal.Value );
                        }

                        channelGuid = conversation.Guid;
                    }

                    return await PostAsync( configuration, channelGuid.Value, body, people[0].PrimaryAliasGuid, postKey, stopwatch ).ConfigureAwait( false );
                }
            } );
        }

        /// <summary>
        /// What a workflow's log says of a direct message kept back.
        /// </summary>
        /// <param name="refusal">Why no conversation may take it.</param>
        /// <returns>The refusal's code and text.</returns>
        private static ChatDoorOutcome NotSent( ConversationRefusal refusal )
        {
            switch ( refusal )
            {
                case ConversationRefusal.NotTaken:
                    return Outcome( UnavailableCode, "Chat has not taken in who is in this conversation yet. Nothing was sent; try again later." );

                case ConversationRefusal.NoneNamed:
                    return Outcome( "door.not_allowed", "Chat offers no conversation between these two people alone. Nothing was sent; if somebody has just left it, try again later." );

                default:
                    return Outcome( UnavailableCode, "Chat did not say which conversation is between these two people alone. Nothing was sent; try again in a few minutes." );
            }
        }

        /// <summary>
        /// Posts a workflow's message into a channel: under a person's name when a sender is given,
        /// enrolling them first, and as a system line when none is.
        /// </summary>
        /// <param name="groupGuid">The channel's group.</param>
        /// <param name="senderPersonId">The person the message is from, or null for a system line.</param>
        /// <param name="body">The message.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="postKey">The key of this message of the workflow's step, from <see cref="ReadWorkflowPostKey"/>, or null for none.</param>
        /// <returns>The message posted, or the code and text of why it was not.</returns>
        internal static ChatDoorOutcome SendWorkflowChannelMessage( Guid groupGuid, int? senderPersonId, string body, ChatPlatformConfiguration configuration, Guid? postKey = null )
        {
            return RunWorkflowPost( configuration, async stopwatch =>
            {
                // A system line is under nobody, so there is no one to gate or enrol.
                if ( !senderPersonId.HasValue )
                {
                    return await PostAsync( configuration, groupGuid, body, null, postKey, stopwatch ).ConfigureAwait( false );
                }

                using ( var rockContext = new RockContext() )
                {
                    var sender = new PersonService( rockContext ).Get( senderPersonId.Value );
                    if ( sender == null )
                    {
                        return Outcome( "door.not_found", "The sender could not be found." );
                    }

                    var refused = RefusedByGates( sender, null, configuration, rockContext );
                    if ( refused != null )
                    {
                        return refused;
                    }

                    // The platform posts for someone not in the room and knows only the bans on
                    // active rows, so a ban kept on an inactive or archived row is asked here. A
                    // group Rock does not know is left to the platform's not-found.
                    var groupId = GroupCache.GetId( groupGuid );
                    if ( groupId.HasValue && HoldsBannedRow( rockContext, groupId.Value, sender.Id ) )
                    {
                        return Outcome( "door.target_not_eligible", "The sender is banned from this channel." );
                    }

                    // A sender who has never opened chat has no row on the platform to post under.
                    ChatPlatformSyncHelper.RecordPersonChange( rockContext, sender.Id );
                    rockContext.SaveChanges();
                    var introduced = await ChatPlatformSyncHelper.FlushAsync( rockContext, Remaining( stopwatch ) ).ConfigureAwait( false );

                    var outcome = await PostAsync( configuration, groupGuid, body, sender.PrimaryAliasGuid, postKey, stopwatch ).ConfigureAwait( false );

                    // Refused under a name chat may not have heard of yet says nothing of the sender.
                    return outcome.Code == "authz.sender_not_allowed" && introduced != ChatPlatformSyncHelper.PushOutcome.Applied
                        ? Outcome( UnavailableCode, "Chat has not taken in the sender yet. Nothing was sent; try again later." )
                        : outcome;
                }
            } );
        }

        /// <summary>
        /// Runs a workflow post once chat is set up, under one wait for the whole of it.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="post">The post, given the stopwatch its wait is measured on.</param>
        /// <returns>The post's outcome, or why chat could not take it.</returns>
        private static ChatDoorOutcome RunWorkflowPost( ChatPlatformConfiguration configuration, Func<Stopwatch, Task<ChatDoorOutcome>> post )
        {
            if ( configuration == null || !configuration.IsOpenToPeople )
            {
                var state = configuration?.State ?? ChatState.NotSetUp;
                var reason = state == ChatState.NotSetUp ? "Chat is not set up for this organization."
                    : state == ChatState.Paused ? configuration.PausedSentence
                    : configuration.IsAwake ? "Chat is not open right now."
                    : "Chat is turned off.";

                var closed = Outcome( ChatSessionHelper.ToGateCode( ChatMintGate.NotConfigured ), reason );

                // Wanted and this Rock's own, chat is only opening or waiting for the database's
                // name, and both come right without anybody.
                closed.IsWorthRetrying = configuration != null && configuration.IsAwake && configuration.IsSyncKept;

                return closed;
            }

            // A workflow runs on a thread of its own with no request around it, so the awaits run on
            // the pool rather than deadlocking on a context nobody pumps.
            var outcome = Task.Run( () => post( Stopwatch.StartNew() ) ).GetAwaiter().GetResult();
            outcome.IsWorthRetrying = !ChatWireContract.IsFinalRefusal( outcome.Code )
                || ( outcome.Code == ChannelNotFoundCode && outcome.ChannelGuid.HasValue && IsLiveChannel( configuration, outcome.ChannelGuid.Value ) );

            return outcome;
        }

        /// <summary>
        /// Ends a workflow's step with what came of its post. A refusal that can pass leaves the
        /// step to be tried again, for a day. Any other is written to the workflow's log and the
        /// step is done.
        /// </summary>
        /// <param name="action">The step.</param>
        /// <param name="outcome">What came of its post.</param>
        /// <param name="errorMessages">Told why the step is to be tried again.</param>
        /// <returns>True where the step is done.</returns>
        internal static bool IsWorkflowStepDone( WorkflowAction action, ChatDoorOutcome outcome, List<string> errorMessages )
        {
            if ( outcome.Code == OkCode )
            {
                KeepWorkflowPostRun( action, null );
                return true;
            }

            var run = ReadWorkflowPostRun( action );
            var isOutOfTime = run.RefusedDateTime < RockDateTime.Now - WorkflowPostPatience;
            var problem = string.Format( "The chat message was not sent: {0}: {1}", outcome.Code, outcome.Message );

            if ( outcome.IsWorthRetrying && !isOutOfTime )
            {
                run.RefusedDateTime = run.RefusedDateTime ?? RockDateTime.Now;
                KeepWorkflowPostRun( action, run );

                errorMessages.Add( problem );
                return false;
            }

            KeepWorkflowPostRun( action, null );

            // Logged rather than returned: an error a step returns holds back the activities after
            // it, though the step itself is done.
            action.AddLogEntry( outcome.IsWorthRetrying ? problem + " It was tried for a day and is given up." : problem, true );

            return true;
        }

        /// <summary>
        /// Makes the key chat knows a workflow step's message by, the same for every try of it.
        /// </summary>
        /// <param name="action">The step.</param>
        /// <param name="message">What tells the message from another: where it goes, who it is from and its words.</param>
        /// <returns>The key.</returns>
        internal static Guid ReadWorkflowPostKey( WorkflowAction action, params object[] message )
        {
            // The place and the words are in the key, so chat never takes another message for this
            // one, whatever the step has kept. The price is a message whose Lava gives other words at
            // each try, such as the time: where chat's answer was lost it shows twice. That is better
            // than a message lost.
            return new Guid( new object[] { action.Guid, ReadWorkflowPostRun( action ).TurnTicks, message }.ToJson().Md5Hash() );
        }

        /// <summary>
        /// Reads the run a workflow's step is in: the one kept since its first refusal, or a new one.
        /// </summary>
        /// <param name="action">The step.</param>
        /// <returns>The run. Never null.</returns>
        private static WorkflowPostRun ReadWorkflowPostRun( WorkflowAction action )
        {
            // Rock saves the time of a step's last try once the try is over. So the time that stood
            // before this run is the same again after a stop of Rock that saved nothing, and another
            // after a run that ended, which is what tells asking again from posting again.
            var kept = action.Activity.GetAttributeValue( action.ActionTypeCache.Guid.ToString() ).FromJsonOrNull<WorkflowPostRun>();

            // A run can end without being cleared: the step's condition is no longer met, its message
            // is blank, or a later step throws and Rock saves the steps without what they kept. Each
            // moves the step's time on past the last refused try. Rock takes the step's time a moment
            // after the try, so a second is allowed; a longer pause costs a new key, never a message.
            var isOver = kept == null || action.LastProcessedDateTime > kept.TriedDateTime.AddSeconds( 1 );

            return isOver ? new WorkflowPostRun { TurnTicks = action.LastProcessedDateTime?.Ticks } : kept;
        }

        /// <summary>
        /// Keeps a step's run with its activity, as the Delay step keeps its start, or clears it once
        /// the run has ended.
        /// </summary>
        private static void KeepWorkflowPostRun( WorkflowAction action, WorkflowPostRun run )
        {
            var activity = action.Activity;
            var key = action.ActionTypeCache.Guid.ToString();

            if ( run != null && !activity.Attributes.ContainsKey( key ) )
            {
                var typeId = activity.ActivityTypeId.ToString();
                var attribute = AttributeCache.GetByEntityTypeQualifier( activity.TypeId, "ActivityTypeId", typeId, true ).FirstOrDefault( a => a.Key == key );

                if ( attribute == null )
                {
                    var added = new Rock.Model.Attribute
                    {
                        EntityTypeId = activity.TypeId,
                        EntityTypeQualifierColumn = "ActivityTypeId",
                        EntityTypeQualifierValue = typeId,
                        Name = "Chat Message Refused",
                        Key = key,
                        FieldTypeId = FieldTypeCache.Get( Rock.SystemGuid.FieldType.TEXT.AsGuid() ).Id
                    };

                    // In a context of its own, so nothing else of the workflow is saved with it.
                    using ( var rockContext = new RockContext() )
                    {
                        new AttributeService( rockContext ).Add( added );
                        rockContext.SaveChanges();
                    }

                    attribute = AttributeCache.Get( added );
                }

                activity.Attributes.Add( key, attribute );
                activity.AttributeValues.Add( key, new AttributeValueCache { AttributeId = attribute.Id } );
            }

            if ( run != null )
            {
                // Last, since adding the attribute above can take a while.
                run.TriedDateTime = RockDateTime.Now;
            }

            activity.SetAttributeValue( key, run?.ToJson() );
        }

        /// <summary>
        /// One run of a workflow's step that posts to chat: every try of one message.
        /// </summary>
        private sealed class WorkflowPostRun
        {
            /// <summary>
            /// The time that stood on the step before the first try, which tells this run from the
            /// step's others.
            /// </summary>
            public long? TurnTicks { get; set; }

            /// <summary>
            /// When chat last refused the message.
            /// </summary>
            public DateTime TriedDateTime { get; set; }

            /// <summary>
            /// When chat first refused the message, or null where it has not.
            /// </summary>
            public DateTime? RefusedDateTime { get; set; }
        }

        /// <summary>
        /// Whether Rock holds a group as a chat channel now. The platform not knowing one Rock does
        /// has only not been told of it yet.
        /// </summary>
        private static bool IsLiveChannel( ChatPlatformConfiguration configuration, Guid channelGuid )
        {
            var changes = new ChatPlatformSyncHelper.ImmediateChanges();
            changes.ChannelGuids.Add( channelGuid );

            using ( var rockContext = new RockContext() )
            {
                return ChatPlatformSyncHelper.ReadScopedProjection( rockContext, configuration, changes ).Channels.ContainsKey( channelGuid );
            }
        }

        /// <summary>
        /// Refuses a sender chat would not let in now, and a recipient it keeps out, and enrols
        /// whoever may enter.
        /// </summary>
        /// <param name="sender">The person the message is from.</param>
        /// <param name="recipient">The person it is to, or null for a channel's.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context read and enrolled in.</param>
        /// <returns>The refusal, or null where the message may be sent.</returns>
        private static ChatDoorOutcome RefusedByGates( Person sender, Person recipient, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var people = new[] { sender, recipient }.Where( p => p != null ).ToList();

            // A workflow has no session of its own, so only the church's settings frame the gates.
            var context = new ChatSessionContext { Configuration = configuration };

            // Every person is checked before anyone is enrolled, so a refusal enrols nobody.
            foreach ( var person in people )
            {
                var gate = ChatSessionHelper.Evaluate( person, context, rockContext ).Gate;

                // Every gate a session obeys, the minimum age included, or a workflow becomes the
                // way around them: a person chat keeps out is neither written to nor written as, and
                // nobody is written as before they may write themselves.
                if ( person == sender ? gate != ChatMintGate.Ok : ChatKeptOut.IsKeptOut( gate, person ) )
                {
                    return Outcome( "door.target_not_eligible", string.Format( "{0} cannot be messaged in chat ({1}).", person.FullName, ChatSessionHelper.ToGateCode( gate ) ) );
                }
            }

            foreach ( var person in people )
            {
                ChatSessionHelper.EnsureEnrollment( person, context, rockContext );
            }

            return null;
        }

        /// <summary>
        /// Posts through the platform under the church's sync credential, within what is left of
        /// the workflow's wait, or not at all where that is too little to hear the answer in.
        /// </summary>
        private static async Task<ChatDoorOutcome> PostAsync( ChatPlatformConfiguration configuration, Guid channelGuid, string body, Guid? senderAliasGuid, Guid? postKey, Stopwatch stopwatch )
        {
            var remaining = Remaining( stopwatch );
            if ( remaining < PostReserve )
            {
                return Outcome( UnavailableCode, "Chat took too long to answer. Nothing was sent; try again in a few minutes." );
            }

            using ( var timeout = new CancellationTokenSource( remaining ) )
            {
                var answer = await ChatPlatformSyncHelper.SendSystemMessageAsync( configuration, channelGuid, body, senderAliasGuid, null, postKey, timeout.Token ).ConfigureAwait( false );

                // The platform's own code and sentence pass through, so the workflow log says why.
                if ( !answer.Id.HasValue )
                {
                    return new ChatDoorOutcome { Code = answer.Code, Message = answer.Message, ChannelGuid = channelGuid };
                }

                return new ChatDoorOutcome { Code = OkCode, ChannelGuid = channelGuid, MessageId = answer.Id };
            }
        }

        #endregion Workflow posts

        #region The read and the create

        /// <summary>
        /// What one projection read says about a set of people: each person's alias row, the live
        /// direct messages of exactly them, and who shares a private room with the caller.
        /// </summary>
        private sealed class DirectMessageRead
        {
            public Dictionary<int, ChatPlatformSyncHelper.ProjectedAlias> People { get; set; }

            /// <summary>
            /// The live conversations of exactly these people, the oldest first. More than one is what
            /// a merge of two people's records, or the earlier chat, leaves.
            /// </summary>
            public List<ExistingConversation> Existing { get; } = new List<ExistingConversation>();

            /// <summary>
            /// The groups Rock proposed as conversations of these people, whether or not chat counts
            /// each as one.
            /// </summary>
            public HashSet<int> CandidateGroupIds { get; set; }

            /// <summary>
            /// The people who share with the caller a private room whose members the caller may see.
            /// </summary>
            public HashSet<int> SharedPersonIds { get; } = new HashSet<int>();
        }

        /// <summary>
        /// A live direct message some people already have.
        /// </summary>
        private sealed class ExistingConversation
        {
            public int GroupId { get; set; }

            public Guid Guid { get; set; }

            /// <summary>
            /// Whether the projection holds a ban in force on one of its people.
            /// </summary>
            public bool IsAnyoneBanned { get; set; }
        }

        /// <summary>
        /// What came of making some people's conversation.
        /// </summary>
        private enum ConversationStart
        {
            /// <summary>
            /// This call made it.
            /// </summary>
            Made,

            /// <summary>
            /// Another start of the same people made one first, to be used as any that was there
            /// before.
            /// </summary>
            MadeByAnother,

            /// <summary>
            /// The church's own rules do not allow it.
            /// </summary>
            Refused,

            /// <summary>
            /// Another start of the same people had not finished in time, so nothing was made.
            /// </summary>
            Busy
        }

        /// <summary>
        /// Why none of the conversations some people already have may take a message now.
        /// </summary>
        private enum ConversationRefusal
        {
            /// <summary>
            /// Chat has not taken Rock's push of who is in them.
            /// </summary>
            NotTaken,

            /// <summary>
            /// Chat did not answer, or named one Rock does not hold as theirs.
            /// </summary>
            NoAnswer,

            /// <summary>
            /// Chat answered that it has none: it still holds somebody there who has left, the writer
            /// blocked one of the people, or one of them is not available in chat.
            /// </summary>
            NoneNamed
        }

        /// <summary>
        /// The conversation, of those Rock says some people already have, that chat holds with
        /// exactly the same people. Every door that opens a conversation by its people asks this
        /// before any words go there.
        /// </summary>
        /// <param name="rockContext">The context the conversations are pushed from.</param>
        /// <param name="conversations">The conversations Rock holds as theirs.</param>
        /// <param name="writer">The person writing, whom the platform is asked as.</param>
        /// <param name="otherAliasGuids">The other people.</param>
        /// <param name="remaining">How long the caller can still wait, asked before each of the two calls.</param>
        /// <returns>The conversation, or why none may be used.</returns>
        /// <remarks>
        /// Rock's push says who is in a conversation and cannot say who has left it: that is another
        /// save's push, which may not have landed. So once chat has taken this one it is asked the
        /// question every client asks before it opens a conversation. Only it knows whom it still
        /// holds in each and which was written in last. Only the one it names is used, and only where
        /// Rock holds it as theirs too: a guess would put the words where nobody looks for them, or
        /// where somebody who has left still reads.
        /// </remarks>
        private static async Task<(ExistingConversation Conversation, ConversationRefusal? Refusal)> ConversationHeldAlikeAsync( RockContext rockContext, List<ExistingConversation> conversations, Person writer, IEnumerable<Guid> otherAliasGuids, Func<TimeSpan> remaining )
        {
            // Named for this context's commit, because nothing about them changed for a save hook to
            // see and a workflow saves outside any request, which the hooks do not push.
            conversations.ForEach( c => ChatPlatformSyncHelper.RecordGroupChange( rockContext, c.Guid ) );
            rockContext.SaveChanges();
            if ( await ChatPlatformSyncHelper.FlushAsync( rockContext, remaining() ).ConfigureAwait( false ) != ChatPlatformSyncHelper.PushOutcome.Applied )
            {
                return (null, ConversationRefusal.NotTaken);
            }

            var left = remaining();
            using ( var timeout = new CancellationTokenSource( left < ChatPlatformSyncHelper.AwaitedPushBudget ? left : ChatPlatformSyncHelper.AwaitedPushBudget ) )
            {
                try
                {
                    var question = new JObject { ["p_person_alias_guids"] = new JArray( otherAliasGuids.Select( g => g.ToString( "D" ) ) ) };
                    var answer = await ChatPlatformSyncHelper.PersonClient().CallAsync( writer, "chat_find_dm", question, timeout.Token, false, true ).ConfigureAwait( false );
                    var named = answer.IsOk ? ( answer.Value as JObject )?["channel_id"] : null;
                    if ( named?.Type == JTokenType.Null )
                    {
                        return (null, ConversationRefusal.NoneNamed);
                    }

                    var guid = ( ( string ) named ).AsGuidOrNull();
                    var conversation = conversations.FirstOrDefault( c => c.Guid == guid );

                    return (conversation, conversation == null ? ConversationRefusal.NoAnswer : ( ConversationRefusal? ) null);
                }
                catch ( OperationCanceledException )
                {
                    return (null, ConversationRefusal.NoAnswer);
                }
            }
        }

        /// <summary>
        /// Why chat names no conversation of these people, in the words the writer reads.
        /// </summary>
        /// <param name="writer">The person writing, whom the platform is asked as.</param>
        /// <param name="conversation">A conversation Rock holds as theirs, or null.</param>
        /// <param name="otherAliasGuids">The other people, by their primary aliases.</param>
        /// <returns>The refusal.</returns>
        /// <remarks>
        /// Chat's own reason why the writer may not post there comes first. It says that somebody is
        /// blocked only to the person who blocked them. Somebody having just left is said only where
        /// chat does hold another person there.
        /// </remarks>
        private static async Task<ChatDirectMessageResultBag> WhyNoneNamedAsync( Person writer, ExistingConversation conversation, IEnumerable<Guid> otherAliasGuids )
        {
            const string CannotStart = "This conversation can't be started.";
            if ( conversation == null )
            {
                return Refuse( "door.not_allowed", CannotStart );
            }

            using ( var timeout = new CancellationTokenSource( ChatPlatformSyncHelper.AwaitedPushBudget ) )
            {
                try
                {
                    var question = new JObject { ["p_channel_id"] = conversation.Guid.ToString( "D" ) };
                    var answer = await ChatPlatformSyncHelper.PersonClient().CallAsync( writer, "chat_get_channel", question, timeout.Token, false, true ).ConfigureAwait( false );
                    if ( !answer.IsOk || !( answer.Value is JObject room ) )
                    {
                        return Refuse( UnavailableCode, null );
                    }

                    var code = ( string ) room["can_post_code"];
                    if ( code.IsNotNullOrWhiteSpace() )
                    {
                        return Refuse( code, ( string ) room["can_post_reason"] );
                    }

                    var held = ( room["people"] as JArray ?? new JArray() ).Select( p => ( ( string ) p["person_alias_guid"] ).AsGuid() );

                    return Refuse( "door.not_allowed", held.Except( otherAliasGuids ).Any()
                        ? CannotStart + " If somebody has just left it, try again later."
                        : CannotStart );
                }
                catch ( OperationCanceledException )
                {
                    return Refuse( UnavailableCode, null );
                }
            }
        }

        /// <summary>
        /// Reads the people, the candidate conversations and the rooms they share through one
        /// scoped projection call.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="configuration">The church's chat settings, which resolve the Open DM default.</param>
        /// <param name="callerId">The person starting the conversation.</param>
        /// <param name="personIds">Everyone in it, the caller included.</param>
        /// <param name="isSharingRead">Whether to read the rooms the caller shares with each person.</param>
        /// <returns>What the projection says.</returns>
        private static DirectMessageRead ReadDirectMessage( RockContext rockContext, ChatPlatformConfiguration configuration, int callerId, IList<int> personIds, bool isSharingRead )
        {
            var activeMembers = new GroupMemberService( rockContext ).Queryable()
                .Where( m => m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived );
            // A list, because Entity Framework translates a list's Contains and not every collection's.
            var people = personIds.ToList();
            var candidates = LiveDirectMessagesOf( rockContext, callerId, personIds )
                .OrderBy( g => g.Id )
                .Select( g => new { g.Id, g.Guid } )
                .ToList();

            // Rock's membership only proposes; the projection decides which candidate is live and
            // who in it is banned, as the platform will see them.
            var changes = new ChatPlatformSyncHelper.ImmediateChanges();
            changes.PersonIds.UnionWith( personIds );
            changes.GroupGuids.UnionWith( candidates.Select( c => c.Guid ) );

            // Only the caller's and each person's own memberships of the groups they share are read,
            // so a room of thousands costs two rows, not its roster. The chat-allowed filter only
            // narrows the candidates; the projection decides which of them is a chat channel.
            if ( isSharingRead )
            {
                var callerGroupIds = activeMembers.Where( m => m.PersonId == callerId ).Select( m => m.GroupId );
                var shared = activeMembers
                    .Where( m => m.PersonId != callerId && people.Contains( m.PersonId ) && callerGroupIds.Contains( m.GroupId ) )
                    .Select( m => new { m.Group.GroupTypeId, m.Group.Guid, m.PersonId } )
                    .Distinct()
                    .ToList()
                    .Where( m => GroupTypeCache.Get( m.GroupTypeId )?.IsChatAllowed == true );

                foreach ( var membership in shared )
                {
                    changes.MemberKeys.Add( (membership.Guid, callerId) );
                    changes.MemberKeys.Add( (membership.Guid, membership.PersonId) );
                }
            }

            var projection = ChatPlatformSyncHelper.ReadScopedProjection( rockContext, configuration, changes );
            var read = new DirectMessageRead
            {
                People = projection.People,
                CandidateGroupIds = new HashSet<int>( candidates.Select( c => c.Id ) )
            };

            foreach ( var candidate in candidates )
            {
                // Members come only from live channels, but for the people banned from a closed one,
                // and a member who is not one of these people makes it a different conversation.
                var inIt = projection.Members.Where( m => m.ChannelGuid == candidate.Guid ).ToList();
                var isExact = projection.Channels.ContainsKey( candidate.Guid )
                    && inIt.All( m => m.PersonId.HasValue )
                    && new HashSet<int>( inIt.Select( m => m.PersonId.Value ) ).SetEquals( personIds );

                if ( isExact )
                {
                    read.Existing.Add( new ExistingConversation { GroupId = candidate.Id, Guid = candidate.Guid, IsAnyoneBanned = inIt.Any( m => m.IsBanned ) } );
                }
            }

            // A private room counts when the caller and the person are both unbanned members of it and
            // the caller may see who is in it: the room shows its members or the caller leads it. A
            // room that hides its roster would otherwise let a plain member find and message its people
            // one by one. The platform's people search reads the same rule, private.chat_room_shows_people.
            var privateRooms = projection.Channels.Where( c => !c.Value.IsPublic ).ToList();
            foreach ( var room in privateRooms )
            {
                var unbanned = projection.Members.Where( m => m.ChannelGuid == room.Key && !m.IsBanned && m.PersonId.HasValue ).ToList();
                var mayCallerSeeMembers = room.Value.CanViewMembers || unbanned.Any( m => m.PersonId == callerId && m.IsLeader );
                if ( mayCallerSeeMembers && unbanned.Any( m => m.PersonId == callerId ) )
                {
                    read.SharedPersonIds.UnionWith( unbanned.Select( m => m.PersonId.Value ).Where( id => id != callerId ) );
                }
            }

            return read;
        }

        /// <summary>
        /// What the session gates need for one call: the church's settings as cached, and whether
        /// the caller may start a direct message.
        /// </summary>
        /// <param name="caller">The person asking, or null when nobody is signed in.</param>
        /// <param name="rockContext">The context the Direct Message Access data view is read in.</param>
        /// <returns>The session context the gates read.</returns>
        private static ChatSessionContext ReadSessionContext( Person caller, RockContext rockContext )
        {
            return ChatSessionHelper.BuildSessionContext( caller, ChatPlatformConfigurationService.Read(), rockContext );
        }

        /// <summary>
        /// The caller's live direct message groups whose active members are exactly these people.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="callerId">The person starting the conversation.</param>
        /// <param name="personIds">Everyone in it, the caller included.</param>
        /// <returns>The groups.</returns>
        private static IQueryable<Group> LiveDirectMessagesOf( RockContext rockContext, int callerId, IList<int> personIds )
        {
            var directMessageTypeId = GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() ) ?? 0;
            // A list, because Entity Framework translates a list's Contains and not every collection's.
            var people = personIds.ToList();
            var count = people.Count;

            return new GroupService( rockContext ).Queryable()
                .Where( g => g.GroupTypeId == directMessageTypeId && g.IsActive && !g.IsArchived )
                .Where( g => g.Members.Any( m => m.PersonId == callerId && m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived ) )
                .Where( g => g.Members.Where( m => m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived ).Select( m => m.PersonId ).Distinct().Count() == count
                    && !g.Members.Any( m => m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived && !people.Contains( m.PersonId ) ) );
        }

        /// <summary>
        /// Creates the direct message group of these people under a Guid of its own, unless another
        /// start of the same people has made one since they were read, and names it for the
        /// context's next commit.
        /// </summary>
        /// <param name="rockContext">The context the group is saved in, whose push the caller awaits.</param>
        /// <param name="callerId">The person starting it.</param>
        /// <param name="personIds">Everyone in it, the caller included.</param>
        /// <param name="read">What was read of them, which found no conversation to use.</param>
        /// <param name="enrolledPersonIds">People whose own rows the push carries too, having just been enrolled.</param>
        /// <returns>What came of it, and the conversation's Guid where this call made it.</returns>
        /// <remarks>
        /// The Guid says nothing of who is in it, so one deleted in Rock is never met again: the
        /// platform keeps a deleted conversation's messages for a while, and the same Guid would
        /// bring them back.
        /// </remarks>
        private static (ConversationStart Start, Guid? ChannelGuid) CreateDirectMessage( RockContext rockContext, int callerId, IList<int> personIds, DirectMessageRead read, IEnumerable<int> enrolledPersonIds )
        {
            var start = ConversationStart.Busy;
            var channelGuid = Guid.NewGuid();

            // The lock, the read and the save are one transaction. Two people starting the same
            // conversation at once, on any of the church's servers, make one: the second waits until
            // the first has committed, and then finds it.
            rockContext.WrapTransactionIf( () =>
            {
                if ( !TryLock( rockContext, "dm:" + string.Join( "-", personIds.OrderBy( id => id ) ) ) )
                {
                    return false;
                }

                // Only one that was not there at the read counts: the caller has already passed over
                // the others, which chat does not hold as a conversation of these people.
                if ( LiveDirectMessagesOf( rockContext, callerId, personIds ).Select( g => g.Id ).ToList().Except( read.CandidateGroupIds ).Any() )
                {
                    start = ConversationStart.MadeByAnother;
                    return false;
                }

                // Named before the save, so the push follows the commit whether or not a request made it.
                ChatPlatformSyncHelper.RecordGroupChange( rockContext, channelGuid );
                foreach ( var personId in enrolledPersonIds )
                {
                    ChatPlatformSyncHelper.RecordPersonChange( rockContext, personId );
                }

                AddDirectMessageGroup( rockContext, channelGuid, personIds );
                start = TrySave( rockContext ) ? ConversationStart.Made : ConversationStart.Refused;

                return start == ConversationStart.Made;
            } );

            return (start, start == ConversationStart.Made ? channelGuid : ( Guid? ) null);
        }

        /// <summary>
        /// Takes the lock on one change of who is in a room, such as a start of a conversation or a
        /// join, waiting a short while for another of the same that holds it.
        /// </summary>
        /// <param name="rockContext">The context, in the transaction the lock is to end with.</param>
        /// <param name="change">The change, named alike by every request that would make it.</param>
        /// <returns>True when it is held.</returns>
        private static bool TryLock( RockContext rockContext, string change )
        {
            return rockContext.TryLock( typeof( ChatDoorHelper ).FullName + ":" + change, LockWait );
        }

        /// <summary>
        /// Adds a direct message group and one active membership per person, unsaved.
        /// </summary>
        private static void AddDirectMessageGroup( RockContext rockContext, Guid guid, IList<int> personIds )
        {
            var groupType = GroupTypeCache.Get( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() );

            var group = new Group
            {
                Guid = guid,
                GroupTypeId = groupType.Id,
                ParentGroupId = GroupCache.GetId( Rock.SystemGuid.Group.GROUP_CHAT_DIRECT_MESSAGES.AsGuid() ),
                Name = DirectMessageName,
                IsActive = true
            };

            foreach ( var personId in personIds )
            {
                group.Members.Add( new GroupMember
                {
                    Group = group,
                    GroupTypeId = groupType.Id,
                    PersonId = personId,
                    GroupRoleId = groupType.DefaultGroupRoleId ?? 0,
                    GroupMemberStatus = GroupMemberStatus.Active
                } );
            }

            new GroupService( rockContext ).Add( group );
        }

        #endregion The read and the create

        #region The membership read and writes

        /// <summary>
        /// What one projection read says about a channel and some of its people: the channel's
        /// own flags, which of them are in it and which are banned from it.
        /// </summary>
        private sealed class RoomRead
        {
            public int GroupId { get; set; }

            public ChatPlatformSyncHelper.ProjectedChannel Channel { get; set; }

            public HashSet<int> LivePersonIds { get; } = new HashSet<int>();

            public HashSet<int> BannedPersonIds { get; } = new HashSet<int>();

            /// <summary>
            /// The people asked about whom chat does not list: left out of chat, on the Chat Ban
            /// List or inactive.
            /// </summary>
            public HashSet<int> UnlistedPersonIds { get; } = new HashSet<int>();

            /// <summary>
            /// How many people a conversation holds; zero for a channel, which is never counted.
            /// </summary>
            public int PersonCount { get; set; }

            /// <summary>
            /// Whether the caller manages this shared channel's members, once asked; null until then.
            /// </summary>
            public bool? MayCallerManage { get; set; }

            /// <summary>
            /// Whether the group's members hold a Rock security role, by Rock's own test.
            /// </summary>
            public bool IsSecurityRole { get; set; }
        }

        /// <summary>
        /// Reads a channel the browser named, and these people's memberships of it, through one
        /// scoped projection call, but only a channel the caller may know of: one they are in or
        /// banned from, a shared channel everyone can see, or a shared channel they manage.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="channelGuid">The channel.</param>
        /// <param name="caller">The person asking.</param>
        /// <param name="otherPersonIds">The other people whose memberships matter.</param>
        /// <returns>The channel, or null when it is not a live chat channel the caller may know of.</returns>
        /// <remarks>
        /// Any other room is answered exactly as a Guid that names nothing, so no door confirms that
        /// a room exists, nor who shares a conversation: the Guid of one made before each had its own
        /// can be worked out from its people. A conversation the caller holds no row in is refused from
        /// Rock's own rows before the projection is read, so it takes as long as a Guid naming nothing;
        /// a private shared channel still pays the projection call, which decides whether the caller
        /// manages it.
        /// </remarks>
        private static RoomRead ReadRoom( RockContext rockContext, ChatPlatformConfiguration configuration, Guid channelGuid, Person caller, IEnumerable<int> otherPersonIds )
        {
            var directMessageTypeId = GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() ) ?? 0;
            // Any row of the caller's, archived or inactive included, as a ban kept on one makes the
            // room theirs to know of; whether it still counts is the projection's answer below.
            var callerRows = new GroupMemberService( rockContext ).AsNoFilter().Where( m => m.PersonId == caller.Id );

            // An ended group keeps its row on the platform for its history, but nobody joins or is
            // added to it. Whether it grants a security role is Rock's own test, read in the same query.
            var groups = new GroupService( rockContext ).Queryable()
                .Where( g => g.Guid == channelGuid && g.IsActive )
                .Where( g => g.GroupTypeId != directMessageTypeId || callerRows.Any( m => m.GroupId == g.Id ) );
            var securityRoleIds = groups.IsSecurityRoleOrSecurityRoleGroupType().Select( g => g.Id );
            var found = groups
                .Select( g => new { g.Id, IsSecurityRole = securityRoleIds.Contains( g.Id ) } )
                .FirstOrDefault();
            if ( found == null )
            {
                return null;
            }

            var groupId = ( int? ) found.Id;

            var personIds = otherPersonIds.Concat( new[] { caller.Id } ).Distinct().ToList();

            // The channel's own row and these people's memberships of it, never its whole roster,
            // so a room of thousands costs what a room of two does. Whether it is a chat channel at
            // all is the projection's answer, the same one the platform is sent.
            var changes = new ChatPlatformSyncHelper.ImmediateChanges();
            changes.ChannelGuids.Add( channelGuid );
            foreach ( var personId in personIds )
            {
                changes.PersonIds.Add( personId );
                changes.MemberKeys.Add( (channelGuid, personId) );
            }

            var projection = ChatPlatformSyncHelper.ReadScopedProjection( rockContext, configuration, changes );
            if ( !projection.Channels.TryGetValue( channelGuid, out var channel ) )
            {
                return null;
            }

            var room = new RoomRead { GroupId = groupId.Value, Channel = channel, IsSecurityRole = found.IsSecurityRole };
            foreach ( var member in projection.Members.Where( m => m.ChannelGuid == channelGuid && m.PersonId.HasValue ) )
            {
                if ( member.IsBanned )
                {
                    room.BannedPersonIds.Add( member.PersonId.Value );
                }
                else
                {
                    room.LivePersonIds.Add( member.PersonId.Value );
                }
            }

            foreach ( var personId in personIds )
            {
                if ( !projection.People.TryGetValue( personId, out var person ) || person == null || person.IsGloballyBanned || person.IsInactive )
                {
                    room.UnlistedPersonIds.Add( personId );
                }
            }

            // A room the caller may not know of is no room at all to them.
            var isKnown = room.LivePersonIds.Contains( caller.Id )
                || room.BannedPersonIds.Contains( caller.Id )
                || ( channel.ChannelType == SharedChannelType
                    && ( channel.IsPublic || channel.IsAlwaysShown || MayManageSharedChannel( rockContext, room, caller ) ) );
            if ( !isKnown )
            {
                return null;
            }

            // A conversation's size decides what may be done to it; it holds nine at most, so
            // Rock's own count costs nothing.
            if ( channel.ChannelType == DirectChannelType )
            {
                room.PersonCount = new GroupMemberService( rockContext ).Queryable()
                    .Where( m => m.GroupId == groupId.Value && m.GroupMemberStatus == GroupMemberStatus.Active )
                    .Select( m => m.PersonId )
                    .Distinct()
                    .Count();
            }

            return room;
        }

        /// <summary>
        /// Which of some rooms a person may see now: those they are in, and those everyone sees,
        /// but none they are banned from and none that is no longer in chat. Somebody on the Chat Ban
        /// List may see none, though the projection still states the rooms they are in.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="personId">The person.</param>
        /// <param name="channelGuids">The rooms asked about.</param>
        /// <returns>The rooms among them the person may see.</returns>
        internal static HashSet<Guid> RoomsOpenTo( RockContext rockContext, ChatPlatformConfiguration configuration, int personId, IReadOnlyCollection<Guid> channelGuids )
        {
            var changes = new ChatPlatformSyncHelper.ImmediateChanges();
            changes.PersonIds.Add( personId );
            foreach ( var channelGuid in channelGuids )
            {
                changes.ChannelGuids.Add( channelGuid );
                changes.MemberKeys.Add( (channelGuid, personId) );
            }

            var projection = ChatPlatformSyncHelper.ReadScopedProjection( rockContext, configuration, changes );
            if ( projection.People.TryGetValue( personId, out var person ) && person?.IsGloballyBanned == true )
            {
                return new HashSet<Guid>();
            }

            var rows = projection.Members.Where( m => m.PersonId == personId ).ToLookup( m => m.ChannelGuid );

            return new HashSet<Guid>( channelGuids.Where( g => projection.Channels.TryGetValue( g, out var channel )
                && !rows[g].Any( m => m.IsBanned )
                && ( rows[g].Any() || channel.IsPublic || channel.IsAlwaysShown ) ) );
        }

        /// <summary>
        /// Why the caller may not add or remove people here: in a shared channel they need to
        /// manage its members, in a conversation of more than two they need to be in it and to
        /// hold Direct Message Access.
        /// </summary>
        /// <returns>The refusal, or null where they may.</returns>
        private static ChatMembershipResultBag RefuseManaging( RockContext rockContext, RoomRead room, Person caller, ChatMintResult gate, string channelRefusal )
        {
            if ( room.Channel.ChannelType == DirectChannelType )
            {
                if ( !room.LivePersonIds.Contains( caller.Id ) )
                {
                    return Membership( "door.not_member", "You're not in this conversation." );
                }

                // Choosing who is in a conversation is starting one with them, and removing can turn
                // a group into a one-to-one, so both take the right to start conversations. Without
                // it a member still reads, sends, renames and leaves.
                if ( !gate.CanStartDm )
                {
                    return Membership( "door.not_allowed", "You can't change who is in conversations." );
                }

                // A conversation of two stays private; adding someone starts a new one instead.
                return room.PersonCount <= 2
                    ? Membership( "door.not_allowed", "A conversation of two stays as it is; start a new conversation instead." )
                    : null;
            }

            if ( room.Channel.ChannelType != SharedChannelType )
            {
                return Membership( "door.not_allowed", channelRefusal );
            }

            return MayManageSharedChannel( rockContext, room, caller ) ? null : Membership( "door.not_allowed", channelRefusal );
        }

        /// <summary>
        /// Whether the caller manages a shared channel's members, asked once per read and kept on it,
        /// since the room read itself asks it of a private room the caller is not in.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="room">The shared channel.</param>
        /// <param name="caller">The person asking.</param>
        /// <returns>True where they may add and remove its people.</returns>
        private static bool MayManageSharedChannel( RockContext rockContext, RoomRead room, Person caller )
        {
            if ( room.MayCallerManage.HasValue )
            {
                return room.MayCallerManage.Value;
            }

            // A Chat Administrator manages every shared channel, one they are banned from included,
            // since that right is the church's and not the room's; but not a group whose members
            // hold a Rock security role, since chat's own grants never change Rock permissions.
            // Otherwise a ban in the room takes managing it away, whatever Rock lets the person do
            // to the group; it is the projection's answer, the one the platform hides the room by.
            // Past both, Rock's own rule for who manages a group's members: security, or a group
            // role that may manage members or edit.
            room.MayCallerManage = ( !room.IsSecurityRole && ChatSessionHelper.IsChatAdministrator( caller.Id, rockContext ) )
                || ( !room.BannedPersonIds.Contains( caller.Id )
                    && new GroupService( rockContext ).Get( room.GroupId ).IsAuthorized( Rock.Security.Authorization.MANAGE_MEMBERS, caller ) );

            return room.MayCallerManage.Value;
        }

        /// <summary>
        /// Why the caller may not rename this room: only a group conversation of three or more is
        /// renamed here, by someone in it.
        /// </summary>
        /// <returns>The refusal, or null where they may.</returns>
        private static ChatMembershipResultBag RefuseRenaming( RoomRead room, Person caller )
        {
            // A channel's name is staff's, set in Rock.
            if ( room.Channel.ChannelType != DirectChannelType )
            {
                return Membership( "door.not_allowed", "Only a group conversation can be renamed here." );
            }

            if ( !room.LivePersonIds.Contains( caller.Id ) )
            {
                return Membership( "door.not_member", "You're not in this conversation." );
            }

            return room.PersonCount <= 2
                ? Membership( "door.not_allowed", "A conversation of two is named by the other person." )
                : null;
        }

        /// <summary>
        /// Puts a person in a group in the type's default role, using a row they already hold,
        /// archived or inactive, so a return never leaves two side by side. Unsaved.
        /// </summary>
        /// <param name="rockContext">The context to change.</param>
        /// <param name="groupId">The group.</param>
        /// <param name="personId">The person.</param>
        /// <returns>The person's row.</returns>
        internal static GroupMember AddOrRestoreMember( RockContext rockContext, int groupId, int personId )
        {
            var service = new GroupMemberService( rockContext );
            var groupTypeId = new GroupService( rockContext ).GetSelect( groupId, g => g.GroupTypeId );
            var defaultRoleId = GroupTypeCache.Get( groupTypeId ).DefaultGroupRoleId ?? 0;

            // A row already in the default role is preferred, so resetting the role below never
            // leaves two live rows of one person in one role.
            var existing = service.AsNoFilter()
                .Where( m => m.GroupId == groupId && m.PersonId == personId )
                .OrderBy( m => m.GroupRoleId == defaultRoleId ? 0 : 1 )
                .ThenBy( m => m.IsArchived )
                .ThenBy( m => m.Id )
                .FirstOrDefault();

            if ( existing != null )
            {
                if ( existing.IsArchived )
                {
                    service.Restore( existing );
                }

                // The old row may be a removed or demoted leader's. Coming back by joining or being
                // added is not a way back into leading, nor into the group rights a role carries.
                existing.GroupRoleId = defaultRoleId;
                existing.GroupMemberStatus = GroupMemberStatus.Active;
                return existing;
            }

            var added = new GroupMember
            {
                GroupId = groupId,
                GroupTypeId = groupTypeId,
                PersonId = personId,
                GroupRoleId = defaultRoleId,
                GroupMemberStatus = GroupMemberStatus.Active
            };
            service.Add( added );

            return added;
        }

        /// <summary>
        /// Whether a group with a capacity Rock enforces has a place for all of these people at
        /// once. Rock asks this of each membership alone, without the others in the same save, and
        /// does not ask it of one brought back.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="groupId">The group.</param>
        /// <param name="personIds">Everyone who is to be an active member of it.</param>
        /// <returns>True when they all fit, or the group has no such limit.</returns>
        private static bool HasCapacityFor( RockContext rockContext, int groupId, List<int> personIds )
        {
            var group = new GroupService( rockContext ).Get( groupId );
            if ( !group.GroupCapacity.HasValue || GroupTypeCache.Get( group.GroupTypeId ).GroupCapacityRule != GroupCapacityRule.Hard )
            {
                return true;
            }

            // Deceased members are counted, as Rock counts them.
            var others = new GroupMemberService( rockContext ).Queryable( true )
                .Count( m => m.GroupId == groupId && m.GroupMemberStatus == GroupMemberStatus.Active && !personIds.Contains( m.PersonId ) );

            return others + personIds.Count <= group.GroupCapacity.Value;
        }

        /// <summary>
        /// Saves what a door changed, unless the church's own rules refuse it: a group's, such as its
        /// capacity or a requirement, or a workflow that stops the save. A door answers that a change
        /// is made, and says so in the room, only after this has.
        /// </summary>
        /// <param name="rockContext">The context the change is staged in.</param>
        /// <param name="isValidated">
        /// Whether Rock checks every value of what changed. False only where the change itself needs no check.
        /// </param>
        /// <returns>True when it was saved, or there was nothing to change.</returns>
        private static bool TrySave( RockContext rockContext, bool isValidated = true )
        {
            try
            {
                // Rock reports a save a workflow stopped only by writing nothing and leaving the
                // changes unsaved.
                var written = isValidated ? rockContext.SaveChanges() : rockContext.SaveChangesWithoutValidation();
                return written > 0 || !rockContext.ChangeTracker.HasChanges();
            }
            catch ( GroupMemberValidationException )
            {
                return false;
            }
        }

        /// <summary>
        /// Whether the person holds a row in the group, active or not, under a ban still in force.
        /// A ban left on an inactive or archived row is asked here, before that row is brought back.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="groupId">The group.</param>
        /// <param name="personId">The person.</param>
        /// <returns>True when such a row is held.</returns>
        private static bool HoldsBannedRow( RockContext rockContext, int groupId, int personId )
        {
            return FirstBannedPerson( rockContext, new List<int> { groupId }, new List<int> { personId } ).HasValue;
        }

        /// <summary>
        /// What leaving or a removal would take of a person's rows in the group, every row not
        /// archived, read in one query: whether one is an active membership, and whether one carries
        /// a ban still in force.
        /// </summary>
        /// <remarks>
        /// Asked of Rock's rows rather than the projection, since the projection counts a ban on an
        /// archived row as well, as every other door does, and so carries a person added back beside
        /// one as banned rather than as the member whose row leaving would take.
        /// </remarks>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="groupId">The group.</param>
        /// <param name="personId">The person.</param>
        /// <returns>Whether a row taken is a membership, and whether one is banned.</returns>
        private static (bool IsMember, bool IsBanned) RowsARemovalTakes( RockContext rockContext, int groupId, int personId )
        {
            var now = RockDateTime.Now;
            // A deceased person's rows included, as the projection carries them until Rock ends them.
            var rows = new GroupMemberService( rockContext ).Queryable( true )
                .Where( m => m.GroupId == groupId && m.PersonId == personId )
                .Select( m => new
                {
                    IsActive = m.GroupMemberStatus == GroupMemberStatus.Active,
                    IsBanned = m.IsChatBanned && ( !m.ChatBannedUntil.HasValue || m.ChatBannedUntil > now )
                } )
                .ToList();

            return (rows.Any( r => r.IsActive ), rows.Any( r => r.IsBanned ));
        }

        /// <summary>
        /// The first of these people, in their order, who holds a row in any of these groups under
        /// a ban still in force, read in one query over every row state; null when none does.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="groupIds">The groups.</param>
        /// <param name="personIds">The people, in the order a refusal should name them.</param>
        /// <returns>The person, or null.</returns>
        private static int? FirstBannedPerson( RockContext rockContext, List<int> groupIds, IList<int> personIds )
        {
            var banned = BannedPeople( rockContext, groupIds, personIds );

            return personIds.Where( banned.Contains ).Select( id => ( int? ) id ).FirstOrDefault();
        }

        /// <summary>
        /// Everyone of these people who holds a row in any of these groups under a ban still in force,
        /// read in one query over every row state.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="groupIds">The groups.</param>
        /// <param name="personIds">The people.</param>
        /// <returns>Those banned.</returns>
        private static List<int> BannedPeople( RockContext rockContext, List<int> groupIds, IList<int> personIds )
        {
            var now = RockDateTime.Now;
            // A list, because Entity Framework translates a list's Contains and not every collection's.
            var people = personIds.ToList();

            // Read without the archived filter, which would otherwise hide the rows a ban is kept on.
            return new GroupMemberService( rockContext ).AsNoFilter()
                .Where( m => groupIds.Contains( m.GroupId ) && people.Contains( m.PersonId ) && m.IsChatBanned
                    && ( !m.ChatBannedUntil.HasValue || m.ChatBannedUntil > now ) )
                .Select( m => m.PersonId )
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// The person, of these people, who holds a ban still in force on any row, active or not,
        /// of a live direct message whose rows are exactly these people, or null when none does.
        /// </summary>
        private static int? KeptBanInConversationOf( RockContext rockContext, int callerId, IList<int> personIds )
        {
            var directMessageTypeId = GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() ) ?? 0;
            // A list, because Entity Framework translates a list's Contains and not every collection's.
            var people = personIds.ToList();
            var count = people.Count;

            // Every row counts here, inactive and archived included, since those are the rows the
            // candidate read in ReadDirectMessage passes over. Read without the archived filter,
            // which would otherwise hide archived rows from the members read as well.
            var groupIds = new GroupService( rockContext ).AsNoFilter()
                .Where( g => g.GroupTypeId == directMessageTypeId && g.IsActive && !g.IsArchived )
                .Where( g => g.Members.Any( m => m.PersonId == callerId ) )
                .Where( g => g.Members.Select( m => m.PersonId ).Distinct().Count() == count
                    && !g.Members.Any( m => !people.Contains( m.PersonId ) ) )
                .Select( g => g.Id )
                .ToList();

            return groupIds.Any() ? FirstBannedPerson( rockContext, groupIds, people ) : null;
        }

        /// <summary>
        /// Takes a person out of a group, every row they hold in it. Rock decides whether each is
        /// deleted or archived, as it does for any removal from a group. Unsaved.
        /// </summary>
        private static void RemoveMember( RockContext rockContext, int groupId, int personId )
        {
            var service = new GroupMemberService( rockContext );
            foreach ( var member in service.Queryable().Where( m => m.GroupId == groupId && m.PersonId == personId ).ToList() )
            {
                service.Delete( member );
            }
        }

        /// <summary>
        /// Waits for the saved change to reach the platform, then posts the room's line for it.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context the change was saved in, whose push is awaited.</param>
        /// <param name="channelGuid">The channel the line goes to.</param>
        /// <param name="line">The line, or null where this change posts none.</param>
        /// <param name="kind">What the line is about.</param>
        /// <param name="gone">The person the change took out of the channel, or null where it took nobody.</param>
        /// <returns>Done, and whether the platform had taken the change yet.</returns>
        /// <remarks>
        /// The others write as if somebody has gone once the room says so. So while the platform has
        /// not taken them out, and they still read there, the line waits with what is owed to it.
        /// </remarks>
        private static async Task<ChatMembershipResultBag> FinishAsync( ChatPlatformConfiguration configuration, RockContext rockContext, Guid channelGuid, string line, SystemKind kind, Person gone = null )
        {
            var push = await ChatPlatformSyncHelper.FlushAsync( rockContext ).ConfigureAwait( false );

            if ( line != null )
            {
                var systemLine = new ChatPlatformSyncHelper.SystemLine( channelGuid, line, ToWire( kind ) );
                var posting = gone == null
                    ? ChatPlatformSyncHelper.PostLineAsync( configuration, systemLine, null )
                    : ChatPlatformSyncHelper.PostLineOnceGoneAsync( configuration, rockContext, systemLine, gone.Id, gone.PrimaryAliasGuid.Value );

                // Where the push is still owed, so is the line, and the person is not kept waiting.
                if ( gone == null || push == ChatPlatformSyncHelper.PushOutcome.Applied )
                {
                    await posting.ConfigureAwait( false );
                }
            }

            return new ChatMembershipResultBag
            {
                Code = OkCode,
                IsPending = push == ChatPlatformSyncHelper.PushOutcome.Pending
            };
        }

        /// <summary>
        /// Names the people a line lists: "Ada", "Ada and Bo", "Ada, Bo and Cy".
        /// </summary>
        private static string JoinNames( IList<string> names )
        {
            return names.Count == 1
                ? names[0]
                : string.Join( ", ", names.Take( names.Count - 1 ) ) + " and " + names.Last();
        }

        /// <summary>
        /// The sentence refusing an add of nobody, or of more people than a conversation takes at once.
        /// </summary>
        /// <returns>The sentence.</returns>
        internal static string ChooseBetweenSentence()
        {
            // The sentence is English, so its number is too, whatever culture the server runs in.
            return $"Choose between one and {MaxOthers.ToWords( CultureInfo.InvariantCulture )} people.";
        }

        /// <summary>
        /// The sentence refusing an add that would take a conversation past its size.
        /// </summary>
        /// <returns>The sentence.</returns>
        internal static string ConversationHoldsAtMostSentence()
        {
            return $"A conversation holds at most {( MaxOthers + 1 ).ToWords( CultureInfo.InvariantCulture )} people.";
        }

        #endregion The membership read and writes

        #region Support

        /// <summary>
        /// What is left of a workflow's wait, never below zero.
        /// </summary>
        private static TimeSpan Remaining( Stopwatch stopwatch )
        {
            var remaining = WorkflowWait - stopwatch.Elapsed;

            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        /// <summary>
        /// Whether someone other than the person a client names is signed in, so a request made for
        /// one person is not carried out as whoever has signed in since. Any of their aliases will
        /// do, since a merge leaves a client with an older one.
        /// </summary>
        /// <remarks>
        /// Nobody signed in is nobody else: the sign-in only ran out, and the caller's own gates say
        /// so. Answered as a change of person, the page would reload and forget the words not sent.
        /// </remarks>
        /// <param name="caller">The person signed in, or null.</param>
        /// <param name="personAliasGuid">The alias the client names; null and an empty Guid are nobody's.</param>
        /// <param name="rockContext">The context the alias is read in.</param>
        /// <returns><c>true</c> when somebody is signed in and the alias is not theirs.</returns>
        internal static bool IsSomeoneElse( Person caller, Guid? personAliasGuid, RockContext rockContext )
        {
            if ( caller == null )
            {
                return false;
            }

            var named = personAliasGuid ?? Guid.Empty;

            return named == Guid.Empty
                || !new PersonAliasService( rockContext ).Queryable()
                    .Any( a => a.Guid == named && a.PersonId == caller.Id );
        }

        /// <summary>
        /// A door refusal with the sentence the person reads.
        /// </summary>
        internal static ChatDirectMessageResultBag Refuse( string code, string message )
        {
            return new ChatDirectMessageResultBag { Code = code, Message = message };
        }

        /// <summary>
        /// The refusal that names the person who cannot be put in the conversation.
        /// </summary>
        private static ChatDirectMessageResultBag NotEligible( Guid? personAliasGuid, string nickName, string lastName )
        {
            var name = $"{nickName} {lastName}".Trim();

            return new ChatDirectMessageResultBag
            {
                Code = "door.target_not_eligible",
                PersonAliasGuid = personAliasGuid,
                Message = name.IsNullOrWhiteSpace() ? "Someone chosen cannot be messaged." : name + " cannot be messaged."
            };
        }

        /// <summary>
        /// A membership door's answer with the sentence the person reads.
        /// </summary>
        internal static ChatMembershipResultBag Membership( string code, string message )
        {
            return new ChatMembershipResultBag { Code = code, Message = message };
        }

        /// <summary>
        /// The refusal of a person the door could not find, naming the alias the caller sent, so it
        /// tells nothing new and is never read as the room not being found, which names nobody.
        /// </summary>
        private static ChatMembershipResultBag PersonNotFound( Guid personAliasGuid, string message )
        {
            return new ChatMembershipResultBag { Code = "door.not_found", PersonAliasGuid = personAliasGuid, Message = message };
        }

        /// <summary>
        /// The refusal that names the person who cannot be added.
        /// </summary>
        private static ChatMembershipResultBag NotAddable( Guid personAliasGuid, string name )
        {
            return new ChatMembershipResultBag
            {
                Code = "door.target_not_eligible",
                PersonAliasGuid = personAliasGuid,
                Message = name.IsNullOrWhiteSpace() ? "Someone chosen cannot be added." : name + " cannot be added."
            };
        }

        /// <summary>
        /// A workflow refusal with the sentence for its log.
        /// </summary>
        private static ChatDoorOutcome Outcome( string code, string message )
        {
            return new ChatDoorOutcome { Code = code, Message = message };
        }

        #endregion Support
    }

    /// <summary>
    /// What a workflow's post came to: the platform's code and sentence when it was refused, and
    /// the conversation and message when it was made.
    /// </summary>
    internal sealed class ChatDoorOutcome
    {
        /// <summary>
        /// "ok", or the refusal's code: a door's own, or the platform's, such as rpc.channel_not_found.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// The sentence for the workflow log when it was refused.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// The conversation posted to, when there is one.
        /// </summary>
        public Guid? ChannelGuid { get; set; }

        /// <summary>
        /// The message's id on the platform, when it was posted.
        /// </summary>
        public long? MessageId { get; set; }

        /// <summary>
        /// Whether the refusal can pass by itself, so the same post is worth making again later.
        /// </summary>
        public bool IsWorthRetrying { get; set; }
    }
}
