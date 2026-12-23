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
using System.Globalization;
using System.Linq;

using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.ViewModels.Blocks.Communication.Chat.ChatBots;

using TimeZoneConverter;

using BotQueuedPost = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.BotQueuedPost;

namespace Rock.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// Posting as a bot later: what the Chat Bots page shows as coming up, and scheduling, changing
    /// and canceling a post.
    /// </summary>
    /// <remarks>
    /// A time chosen on the church's wall clock, "2026-12-16T09:00", becomes a posting instant
    /// here alone. The page also receives the instants it needs to keep time between readings.
    /// </remarks>
    internal static partial class ChatDoorHelper
    {
        #region Posting later sentences

        // A time to the minute as the page's date and time fields hold it.
        private const string WallTimeFormat = "yyyy-MM-ddTHH:mm";

        private const string NoTimeMessage = "Pick a date and a time.";

        private const string ScheduleLostMessageFormat = "We could not tell whether it was {0}. Look under Coming up before trying again.";

        #endregion Posting later sentences

        #region The church's time

        /// <summary>
        /// A time picked on the church's wall clock, as the moment it names. A time the clocks skip
        /// going forward is refused, since no moment is that time; of the two a time names when they
        /// go back, the first is meant.
        /// </summary>
        /// <param name="wallTime">The time picked, to the minute and with no zone.</param>
        /// <param name="zone">The church's time zone.</param>
        /// <returns>The moment in UTC, or the refusal.</returns>
        internal static BotAnswer<DateTimeOffset> ChurchTimeToUtc( string wallTime, TimeZoneInfo zone )
        {
            if ( !DateTime.TryParseExact( wallTime, WallTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var picked ) )
            {
                return BotAnswer<DateTimeOffset>.Refused( NoTimeMessage );
            }

            if ( zone.IsInvalidTime( picked ) )
            {
                return BotAnswer<DateTimeOffset>.Refused( string.Format( "The clocks go forward on {0:MMMM d}, so there is no {0:h:mm tt} that day. Pick another time.", picked ) );
            }

            // Before the clocks go back the zone is further ahead than after, so the larger offset is
            // the first time round.
            var offset = zone.IsAmbiguousTime( picked ) ? zone.GetAmbiguousTimeOffsets( picked ).Max() : zone.GetUtcOffset( picked );

            return BotAnswer<DateTimeOffset>.Ok( new DateTimeOffset( picked, offset ).ToUniversalTime() );
        }

        /// <summary>
        /// The time an edit of a scheduled post asks for. None keeps the exact moment it has, which
        /// its wall clock time cannot always name: of an hour the clocks repeat, it names only one.
        /// </summary>
        /// <param name="wallTime">The time picked, to the minute and with no zone, or null where none was.</param>
        /// <param name="zone">The church's time zone.</param>
        /// <returns>The moment in UTC or null to keep its own, or the refusal.</returns>
        internal static BotAnswer<DateTimeOffset?> EditTimeToUtc( string wallTime, TimeZoneInfo zone )
        {
            if ( wallTime == null )
            {
                return BotAnswer<DateTimeOffset?>.Ok( null );
            }

            var sendAt = ChurchTimeToUtc( wallTime, zone );

            return sendAt.IsOk ? BotAnswer<DateTimeOffset?>.Ok( sendAt.Value ) : BotAnswer<DateTimeOffset?>.From( sendAt );
        }

        /// <summary>
        /// A moment on the church's wall clock, to the minute.
        /// </summary>
        /// <param name="at">The moment.</param>
        /// <param name="zone">The church's time zone.</param>
        /// <returns>The time.</returns>
        internal static string ToChurchTime( DateTimeOffset at, TimeZoneInfo zone )
        {
            return TimeZoneInfo.ConvertTime( at, zone ).ToString( WallTimeFormat, CultureInfo.InvariantCulture );
        }

        /// <summary>
        /// The line that names the church's time zone under the page's date and time.
        /// </summary>
        /// <param name="zoneName">The zone's display name, as "(UTC-07:00) Arizona".</param>
        /// <returns>The line.</returns>
        internal static string ChurchZoneNote( string zoneName )
        {
            // The offset is dropped: it is the winter's all year round, so in summer it would be wrong.
            var name = zoneName.Substring( zoneName.IndexOf( ')' ) + 1 ).Trim();

            return ( name.IndexOf( "time", StringComparison.OrdinalIgnoreCase ) >= 0 ? name : name + " time" ) + ", the organization's time zone";
        }

        #endregion The church's time

        #region Coming up

        /// <summary>
        /// Gives a bot's detail what is coming up for the person, and the church's time it is read
        /// against.
        /// </summary>
        /// <param name="detail">The detail.</param>
        /// <param name="rights">The person's rights.</param>
        /// <param name="rows">What the platform answered, or null on an older page.</param>
        /// <param name="viewer">The signed-in person.</param>
        /// <param name="rockContext">The context names are read in.</param>
        private static void AddComingUp( ChatBotDetailBag detail, BotRights rights, List<BotQueuedPost> rows, Person viewer, RockContext rockContext )
        {
            var zone = RockDateTime.OrgTimeZoneInfo;
            var now = new DateTimeOffset( RockDateTime.SystemDateTime ).ToUniversalTime();
            detail.ChurchNow = TimeZoneInfo.ConvertTime( now, zone ).ToString( "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture );
            detail.NowUtcMs = now.ToUnixTimeMilliseconds();
            detail.ChurchTimeZone = TZConvert.TryWindowsToIana( zone.Id, out var name ) ? name : zone.Id;
            detail.ChurchZoneNote = ChurchZoneNote( zone.DisplayName );

            if ( rows == null )
            {
                return;
            }

            var names = PersonNamesByAlias( rows.Where( r => r.ScheduledByAlias.HasValue ).Select( r => r.ScheduledByAlias.Value ), rockContext );
            detail.ComingUp = ComingUpRows( rights, rows, AliasesOfViewer( rights, rows, viewer, rockContext ), names, zone );
        }

        /// <summary>
        /// What is coming up as the person may see it. Someone who may post as the bot sees the whole
        /// queue in the channels they can read; anyone else only what they scheduled themselves, which
        /// they may cancel and not edit, whatever the platform sent, since Rock alone knows the rights.
        /// </summary>
        /// <param name="rights">The person's rights.</param>
        /// <param name="rows">What the platform answered, in its order.</param>
        /// <param name="viewerAliases">Every alias the person holds.</param>
        /// <param name="names">The schedulers' names by alias.</param>
        /// <param name="zone">The church's time zone.</param>
        /// <returns>The rows.</returns>
        internal static List<ChatBotQueuedPostBag> ComingUpRows( BotRights rights, IEnumerable<BotQueuedPost> rows, IReadOnlyCollection<Guid> viewerAliases, IReadOnlyDictionary<Guid, string> names, TimeZoneInfo zone )
        {
            return rows
                .Where( row => rights.CanPost || IsScheduledBy( row, viewerAliases ) )
                .Select( row => new ChatBotQueuedPostBag
                {
                    Id = row.Id,
                    Revision = row.Revision,
                    Channel = row.Channel,
                    Body = row.Body,
                    Pieces = row.Pieces,
                    At = ToChurchTime( row.SendAt, zone ),
                    SendAtUtcMs = row.SendAt.ToUnixTimeMilliseconds(),
                    ScheduledBy = row.ScheduledByAlias.HasValue && names.TryGetValue( row.ScheduledByAlias.Value, out var name ) ? name : "Someone no longer in Rock",
                    NotPostedReason = row.NotPostedReason,

                    // Nobody can post where they cannot read, so an edit there could only be refused.
                    CanEdit = rights.CanPost && row.Channel != null
                } )
                .ToList();
        }

        private static bool IsScheduledBy( BotQueuedPost row, IReadOnlyCollection<Guid> aliases )
        {
            return row.ScheduledByAlias.HasValue && aliases.Contains( row.ScheduledByAlias.Value );
        }

        /// <summary>
        /// Every alias the person holds, a merge's included, where telling their own rows from anyone
        /// else's needs them.
        /// </summary>
        private static List<Guid> AliasesOfViewer( BotRights rights, List<BotQueuedPost> rows, Person viewer, RockContext rockContext )
        {
            if ( rights.CanPost || !rows.Any() )
            {
                return new List<Guid>();
            }

            return new PersonAliasService( rockContext ).Queryable().AsNoTracking()
                .Where( a => a.PersonId == viewer.Id )
                .Select( a => a.Guid )
                .ToList();
        }

        #endregion Coming up

        #region The page's calls on the queue

        /// <summary>
        /// Schedules a post as the bot, under the same rights as posting now, the person enrolled in
        /// chat at their first as there.
        /// </summary>
        /// <param name="bot">The bot.</param>
        /// <param name="viewer">The signed-in person.</param>
        /// <param name="scheduledId">The post's own id, made by the page once for each post meant, so the same one asked for again is never made twice.</param>
        /// <param name="channelGuid">The channel, which is the chat group's Guid.</param>
        /// <param name="body">The message.</param>
        /// <param name="at">When it posts, on the church's wall clock.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context the enrolment is saved in.</param>
        /// <returns>The scheduled post's id, or the refusal.</returns>
        internal static BotAnswer<Guid> ScheduleBotPost( ChatBot bot, Person viewer, Guid scheduledId, Guid channelGuid, string body, string at, ChatSessionContext context, RockContext rockContext )
        {
            // A request that names no id arrives as all zeros, which every other such post would share and be answered as the first.
            if ( scheduledId == Guid.Empty )
            {
                return BotAnswer<Guid>.Refused( "This post could not be scheduled. Reload the page and try again." );
            }

            var refused = RefusalToPost( bot, BotRightsOf( bot, viewer, context, rockContext ) );
            if ( refused != null )
            {
                return BotAnswer<Guid>.From( refused );
            }

            var sendAt = ChurchTimeToUtc( at, RockDateTime.OrgTimeZoneInfo );
            if ( !sendAt.IsOk )
            {
                return BotAnswer<Guid>.From( sendAt );
            }

            if ( !EnsureEnrolledToPost( viewer, context, rockContext ) )
            {
                return BotAnswer<Guid>.Refused( BotUnreachableMessage );
            }

            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).ScheduleBotPostAsync( bot.Person.PrimaryAliasGuid.Value, scheduledId, channelGuid, body, sendAt.Value, viewer.PrimaryAliasGuid.Value, token ) );

            return ToScheduleAnswer( answer, "scheduled" );
        }

        /// <summary>
        /// Changes a scheduled post's words and time, under the same rights as posting: whoever saves
        /// it becomes the one it posts for.
        /// </summary>
        /// <param name="bot">The bot.</param>
        /// <param name="viewer">The signed-in person.</param>
        /// <param name="scheduledId">The scheduled post.</param>
        /// <param name="revision">The revision of it the person saw.</param>
        /// <param name="body">Its new words.</param>
        /// <param name="at">When it posts, on the church's wall clock, or null to keep the moment it has.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context the rights are read in.</param>
        /// <returns>The scheduled post's id, or the refusal.</returns>
        internal static BotAnswer<Guid> EditScheduledBotPost( ChatBot bot, Person viewer, Guid scheduledId, int revision, string body, string at, ChatSessionContext context, RockContext rockContext )
        {
            var refused = RefusalToPost( bot, BotRightsOf( bot, viewer, context, rockContext ) );
            if ( refused != null )
            {
                return BotAnswer<Guid>.From( refused );
            }

            var sendAt = EditTimeToUtc( at, RockDateTime.OrgTimeZoneInfo );
            if ( !sendAt.IsOk )
            {
                return BotAnswer<Guid>.From( sendAt );
            }

            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).EditScheduledBotPostAsync( bot.Person.PrimaryAliasGuid.Value, scheduledId, revision, body, sendAt.Value, viewer.PrimaryAliasGuid.Value, token ) );

            return ToScheduleAnswer( answer, "changed" );
        }

        /// <summary>
        /// Cancels a scheduled post. Taken for an off bot too, whose posts stay in the queue until
        /// someone takes them out, and from someone who may no longer post as the bot for a post they
        /// scheduled themselves.
        /// </summary>
        /// <param name="bot">The bot.</param>
        /// <param name="viewer">The signed-in person.</param>
        /// <param name="scheduledId">The scheduled post.</param>
        /// <param name="revision">The revision of it the person saw.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context the rights are read in.</param>
        /// <returns>The scheduled post's id, or the refusal.</returns>
        internal static BotAnswer<Guid> CancelScheduledBotPost( ChatBot bot, Person viewer, Guid scheduledId, int revision, ChatSessionContext context, RockContext rockContext )
        {
            var rights = BotRightsOf( bot, viewer, context, rockContext );
            if ( !rights.CanView || bot.Person?.PrimaryAliasGuid == null || !viewer.PrimaryAliasGuid.HasValue )
            {
                return BotAnswer<Guid>.NotFound();
            }

            // Whose the post is, the platform asks of the row it has locked: read here first, a poster
            // could take it over in between.
            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).CancelScheduledBotPostAsync( bot.Person.PrimaryAliasGuid.Value, scheduledId, revision, viewer.PrimaryAliasGuid.Value, !rights.CanPost, token ) );

            return ToScheduleAnswer( answer, "canceled" );
        }

        /// <summary>
        /// A call on the queue as the page is answered. One whose answer was lost is never made again
        /// here: the person is told to look first, and the page's id makes their own second press safe.
        /// </summary>
        /// <param name="answer">The platform's answer.</param>
        /// <param name="done">What the call would have done to the post, as "scheduled".</param>
        /// <returns>The scheduled post's id, or the refusal.</returns>
        internal static BotAnswer<Guid> ToScheduleAnswer( ChatPlatformSyncHelper.BotCall<Guid> answer, string done )
        {
            if ( answer.IsOk )
            {
                return BotAnswer<Guid>.Ok( answer.Value );
            }

            if ( answer.IsLost )
            {
                return LostAnswer<Guid>( answer.Failure, string.Format( ScheduleLostMessageFormat, done ) );
            }

            var what = $"The post could not be {done}";
            var sentence = answer.Code != null ? ScheduleRefusalSentence( answer.Code, answer.Sentence ) ?? what + "." : SentenceFor( answer, what );

            return answer.Code == "rpc.message_changed" ? BotAnswer<Guid>.Changed( sentence ) : BotAnswer<Guid>.Refused( sentence );
        }

        /// <summary>
        /// The sentence a refused call on the queue reads as. Where the code alone does not say what
        /// is wrong, a time out of range, a full queue or a post already gone, the platform's own
        /// sentence for it does; every other code reads as it does for a post made now, one only the
        /// queue has, as a post changed since it was opened, in the platform's words too.
        /// </summary>
        /// <param name="code">The platform's refusal code.</param>
        /// <param name="platformSentence">The platform's sentence for it, or null.</param>
        /// <returns>The sentence, or null where there is none.</returns>
        internal static string ScheduleRefusalSentence( string code, string platformSentence )
        {
            var isSaidByThePlatform = code == "rpc.bad_request" || code == "rpc.message_not_found";

            return isSaidByThePlatform && platformSentence.IsNotNullOrWhiteSpace() ? platformSentence : BotRefusalSentence( code, platformSentence );
        }

        #endregion The page's calls on the queue
    }
}
