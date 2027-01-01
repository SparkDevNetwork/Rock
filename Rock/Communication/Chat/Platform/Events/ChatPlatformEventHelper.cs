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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Logging;
using Rock.Model;
using Rock.Web;
using Rock.Web.Cache;

using ChatPlatformSyncHelper = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper;
using ClaimedEvents = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.ClaimedEvents;
using ModerationCaseRead = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.ModerationCaseRead;
using PlatformClient = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.PlatformClient;
using PlatformEvent = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.PlatformEvent;

namespace Rock.Communication.Chat.Platform.Events
{
    /// <summary>
    /// Delivers the events the chat platform holds for this church: claims them, hands each to what
    /// handles its kind, and acknowledges the ones that are done.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The platform never calls Rock, since many installations accept no inbound calls, so it keeps
    /// its events for Rock to collect. A claim hides an event for a lease rather than handing it
    /// over for good, and an event is deleted only when Rock acknowledges it. That makes delivery
    /// at least once: an email sent whose acknowledgement is lost comes back after the lease. Rock
    /// remembers the ids it has handled until their acknowledgement lands, in memory and in a
    /// setting that outlives a restart, so that repeat is acknowledged without a second email.
    /// </para>
    /// <para>
    /// Nothing an event carries is text a person wrote. The email names who wrote and where, from
    /// the people and channels the event lists and Rock's own records of them, never what was said,
    /// so neither Rock nor the mail provider holds a copy of a conversation. Log lines carry event
    /// ids and counts, never a name or a payload.
    /// </para>
    /// </remarks>
    public static class ChatPlatformEventHelper
    {
        #region Constants

        /// <summary>
        /// The kind the platform gives the event for a person's missed chat messages.
        /// </summary>
        internal const string MissedMessagesKind = "chat.missed";

        /// <summary>
        /// The kind the platform gives the event for a report that opened a case, which alerts
        /// the church's Chat Administrators.
        /// </summary>
        internal const string ReportedKind = "chat.reported";

        private const string PointsKind = "chat.points";

        /// <summary>
        /// What is said where no Chat Administrator could be emailed about any report. It follows from who
        /// they are and never from a report, as does <see cref="OneToAlert"/>: whoever reads it may be who
        /// a report is about.
        /// </summary>
        internal const string NobodyToAlert = "No Chat Administrator can be emailed about chat reports. Check that the Chat Administrators group has active people with an email address, and that they may view the Chat Report Detail page and its block.";

        /// <summary>
        /// What is said where only one could, whether or not there is a report.
        /// </summary>
        internal const string OneToAlert = "Only one Chat Administrator can be emailed about chat reports, and nobody is emailed about a report on that person. Add another one.";

        /// <summary>
        /// The type of the block that shows a case, Chat Report Detail.
        /// </summary>
        private static readonly Guid _caseBlockType = new Guid( "9C2742D3-6C2C-4F29-9253-8DB9F17A6A74" );

        /// <summary>
        /// How many pages one run claims at most. Four pages of the platform's largest claim is
        /// two hundred events a minute, far past the missed emails of any church we know of, so a
        /// backlog clears in a few runs. An estimate.
        /// </summary>
        internal const int PagesPerRun = 4;

        /// <summary>
        /// How long a handled event's id is remembered after the platform last offered it, while its
        /// acknowledgement has not landed. An event offered and not acknowledged is held back for
        /// some minutes, so one missing from a run may still come; two days is far longer than that.
        /// </summary>
        /// <remarks>
        /// No age alone is enough: the platform keeps a report for as long as chat is closed, and
        /// offers it again once it is open. So an id is only ever forgotten by a run that saw all
        /// the platform holds.
        /// </remarks>
        internal static readonly TimeSpan HandledMemory = TimeSpan.FromDays( 2 );

        // A call that hangs ends inside the minute between runs. An estimate.
        private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds( 30 );

        // The platform lists at most this many conversations, senders and title people; read no
        // further whatever arrives, so a malformed event cannot make a long email.
        private const int MostConversations = 5;

        private const int MostSenders = 3;

        private const int MostTitlePeople = 4;

        // The chat's avatar colours in its light theme, so a face in the email is the face the
        // person sees in chat: the same hue from the same name, at these saturations and lightnesses.
        private const double FaceSaturation = 0.70;

        private const double FaceLightness = 0.90;

        private const double FaceTextSaturation = 0.42;

        private const double FaceTextLightness = 0.31;

        /// <summary>
        /// What was handled and whose event the platform still holds, with when it was last offered and
        /// whether the stored setting holds it too: a whole event, or the one person of an alert to
        /// several who was mailed, so that trying again for the others never mails them twice.
        /// </summary>
        private static readonly ConcurrentDictionary<(Guid EventId, int? PersonId), (DateTime OfferedAt, bool IsStored)> _handledUnacknowledged = new ConcurrentDictionary<(Guid EventId, int? PersonId), (DateTime OfferedAt, bool IsStored)>();

        #endregion Constants

        #region Types

        /// <summary>
        /// What a run needs beyond the database and the platform: where links go, how times are
        /// shown, and the parts a test replaces.
        /// </summary>
        internal sealed class DeliveryOptions
        {
            /// <summary>
            /// The Person attribute totals are written to in place of the one chat creates, or null.
            /// </summary>
            public Guid? PointsAttributeGuid { get; set; }

            /// <summary>
            /// The destination for which the platform last confirmed a resend.
            /// </summary>
            public Guid? LastResentPointsAttributeGuid { get; set; }

            /// <summary>
            /// Keeps the next run from requesting the same totals again.
            /// </summary>
            public Action<Guid?> RememberPointsResend { get; set; } = ChatPlatformConfigurationService.RememberPointsResend;

            /// <summary>
            /// Resolves the current attribute or returns null if it no longer accepts totals.
            /// </summary>
            public Func<Guid, Action<int, int>> ResolvePointsWriter { get; set; } = PointsWriter;

            /// <summary>
            /// Reads the absolute address of the chat page the email's links open, or null while
            /// missed chat emails are off. Read before each page's claim; the church's stored switch
            /// unless a test replaces it.
            /// </summary>
            public Func<string> ReadChatPageUrl { get; set; } = () => ReadMissedEmailSwitch( ChatPlatformConfigurationService.Read() ).ChatPageUrl;

            /// <summary>
            /// Reads the absolute address of one case's page, which a report's alert links to, or
            /// null where the page or Rock's public address is missing. Rock's page unless a test
            /// replaces it.
            /// </summary>
            public Func<long, string> ReadCasePageUrl { get; set; } = ReadCasePageAddress;

            /// <summary>
            /// Whether a person may read a case on its page: the alert goes to nobody the page or the
            /// block on it would refuse. Rock's own security unless a test replaces it.
            /// </summary>
            public Func<Person, RockContext, bool> MayReadCases { get; set; } = MayReadCasesOnTheirPage;

            /// <summary>
            /// The zone times are shown in, the organization's.
            /// </summary>
            public TimeZoneInfo TimeZone { get; set; } = RockDateTime.OrgTimeZoneInfo;

            /// <summary>
            /// The youngest age the church lets into chat, or null for any. A person chat would refuse
            /// at its door is not emailed a link to it.
            /// </summary>
            public int? MinimumAge { get; set; }

            /// <summary>
            /// Whether a person may see the page that holds chat. A person barred from it is not
            /// emailed a link to it.
            /// </summary>
            public Func<Person, RockContext, bool> MayOpenChatPage { get; set; } = ( person, rockContext ) => true;

            /// <summary>
            /// Which of some rooms a person may see now, by Rock's own records. The email names no
            /// other: the platform listed them when it was asked, and the person may have been taken
            /// out of one since.
            /// </summary>
            public Func<RockContext, int, IReadOnlyCollection<Guid>, HashSet<Guid>> ReadRoomsOpenTo { get; set; } = ( rockContext, personId, channelGuids ) =>
                ChatDoorHelper.RoomsOpenTo( rockContext, ChatPlatformConfigurationService.Read(), personId, channelGuids );

            /// <summary>
            /// The organization's email address, whose domain a no-reply sender is made at where the
            /// template names no sender.
            /// </summary>
            public string OrganizationEmail { get; set; }

            /// <summary>
            /// The domains the church sends its email from, Rock's Safe Sender Domains. A no-reply
            /// sender is made only at one of these.
            /// </summary>
            public IReadOnlyCollection<string> SafeSenderDomains { get; set; } = new string[0];

            /// <summary>
            /// Reads the stored ids of handled events. From the database rather than the cache,
            /// since another server may have run the job last.
            /// </summary>
            public Func<string> ReadHandledIds { get; set; } = () =>
            {
                using ( var rockContext = new RockContext() )
                {
                    return new AttributeService( rockContext ).GetSystemSettingValue( SystemKey.SystemSetting.CHAT_PLATFORM_HANDLED_EVENTS );
                }
            };

            /// <summary>
            /// Stores the ids of handled events, in a setting nothing else is kept in.
            /// </summary>
            public Action<string> SaveHandledIds { get; set; } = value => SystemSettings.SetValue( SystemKey.SystemSetting.CHAT_PLATFORM_HANDLED_EVENTS, value );

            /// <summary>
            /// Sends one email; true where it went.
            /// </summary>
            public Func<RockEmailMessage, bool> Send { get; set; } = message => message.Send( out _ );

            /// <summary>
            /// Whether chat is open, asked as saved now before each email: a run of many takes minutes,
            /// and chat may be turned off on another server meanwhile.
            /// </summary>
            public Func<bool> IsChatOpen { get; set; } = () =>
            {
                using ( var rockContext = new RockContext() )
                {
                    return ChatPlatformConfigurationService.ReadSaved( rockContext ).IsOpenToPeople;
                }
            };

            private ILogger _logger;

            /// <summary>
            /// Where the run logs. Ids and counts only. Rock's own logger unless replaced, made on
            /// first use so a test that replaces it never starts Rock's logging.
            /// </summary>
            public ILogger Logger
            {
                get => _logger ?? ( _logger = RockLogger.LoggerFactory.CreateLogger( typeof( ChatPlatformEventHelper ).FullName ) );
                set => _logger = value;
            }

            /// <summary>
            /// The clock, in UTC: remembered ids are aged by it, and a time before its today carries its day.
            /// </summary>
            public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;
        }

        /// <summary>
        /// What one run did, in counts.
        /// </summary>
        internal sealed class RunReport
        {
            /// <summary>
            /// Events claimed, repeats included. A report with nobody to go to is not, since a count that
            /// fits no email could tell the only Chat Administrator of a report about them.
            /// </summary>
            public int Claimed { get; set; }

            /// <summary>
            /// Emails sent.
            /// </summary>
            public int Sent { get; set; }

            /// <summary>
            /// Points events handled, including those with no destination.
            /// </summary>
            public int PointsHandled { get; set; }

            /// <summary>
            /// Events acknowledged without an email: no usable address, an inactive or deceased
            /// record, or a person or event Rock cannot read.
            /// </summary>
            public int NotSent { get; set; }

            /// <summary>
            /// Events already handled by an earlier claim, acknowledged again without an email.
            /// </summary>
            public int Repeated { get; set; }

            /// <summary>
            /// Events of a kind this Rock does not handle, left for the platform to drop.
            /// </summary>
            public int Unhandled { get; set; }

            /// <summary>
            /// Events that could not be delivered, left unacknowledged so they come back after the lease.
            /// </summary>
            public int Failed { get; set; }

            /// <summary>
            /// Events acknowledged unread and unsent because missed chat emails were off.
            /// </summary>
            public int Dropped { get; set; }

            /// <summary>
            /// Whether any page of the run found missed chat emails off and drained what it claimed.
            /// </summary>
            public bool WereEmailsOff { get; set; }

            /// <summary>
            /// Whether an earlier page found missed chat emails on.
            /// </summary>
            public bool WereEmailsOn { get; set; }

            /// <summary>
            /// Why the run stopped short or did nothing, or null.
            /// </summary>
            public string Problem { get; set; }

            /// <summary>
            /// Whether the run needs someone's attention.
            /// </summary>
            public bool IsFailure { get; set; }

            /// <summary>
            /// The run's result as the job reports it.
            /// </summary>
            /// <returns>One or two sentences, counts only.</returns>
            public string Describe()
            {
                var counts = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} claimed: {1} sent, {2} not sent, {3} repeated, {4} of an unhandled kind, {5} failed.",
                    Claimed,
                    Sent,
                    NotSent,
                    Repeated,
                    Unhandled,
                    Failed );

                // A failed points write or report alert says nothing about the email switch.
                var dropped = string.Format( CultureInfo.InvariantCulture, "{0} {1} dropped unsent.", Dropped, Dropped == 1 ? "was" : "were" );
                var others = Claimed - Dropped;
                var body = !WereEmailsOff
                    ? counts
                    : !WereEmailsOn
                        ? ( others == 0 ? string.Empty : counts + " " ) + "Missed message emails are off; " + dropped
                        : counts + " Then missed message emails were turned off; " + dropped;

                if ( PointsHandled > 0 )
                {
                    body += $" Chat Points events handled: {PointsHandled}.";
                }

                return Problem == null ? body : Problem + " " + body;
            }

            /// <summary>
            /// Adds a reason the run stopped short or did nothing, after any already given.
            /// </summary>
            /// <param name="problem">One sentence.</param>
            public void AddProblem( string problem )
            {
                Problem = Problem == null ? problem : Problem + " " + problem;
            }
        }

        /// <summary>
        /// Whether missed chat emails go out here, and if not, why.
        /// </summary>
        internal enum MissedEmailState
        {
            /// <summary>
            /// They go out.
            /// </summary>
            On,

            /// <summary>
            /// The church turned them off.
            /// </summary>
            SwitchedOff,

            /// <summary>
            /// There is no page that holds chat.
            /// </summary>
            NoChatPage,

            /// <summary>
            /// Rock's public address is not set, so no link could be written.
            /// </summary>
            NoPublicAddress
        }

        /// <summary>
        /// What became of one event.
        /// </summary>
        internal enum EventOutcome
        {
            /// <summary>
            /// A points total that needs no further work.
            /// </summary>
            PointsHandled,

            /// <summary>
            /// Delivered; acknowledged.
            /// </summary>
            Sent,

            /// <summary>
            /// Nothing to deliver to; acknowledged.
            /// </summary>
            NotSent,

            /// <summary>
            /// A kind this Rock does not handle; left for the platform's purge.
            /// </summary>
            Unhandled,

            /// <summary>
            /// Delivery failed; left to come back after the lease.
            /// </summary>
            Failed,

            /// <summary>
            /// Nobody may have it now; left to come back after the lease, and neither counted nor logged.
            /// </summary>
            Waiting
        }

        /// <summary>
        /// A person's name as chat shows it, from Rock's record.
        /// </summary>
        internal sealed class ChatName
        {
            /// <summary>
            /// The nick name.
            /// </summary>
            public string NickName { get; set; }

            /// <summary>
            /// The last name.
            /// </summary>
            public string LastName { get; set; }

            /// <summary>
            /// The name in full, as a conversation of two is titled.
            /// </summary>
            public string FullName => $"{NickName} {LastName}".Trim();

            /// <summary>
            /// The first name alone, as a group is titled.
            /// </summary>
            public string ShortName => NickName.IsNotNullOrWhiteSpace() ? NickName.Trim() : ( LastName ?? string.Empty ).Trim();
        }

        /// <summary>
        /// The missed messages email for one person, as its template reads it.
        /// </summary>
        internal sealed class MissedEmail
        {
            /// <summary>
            /// The subject line.
            /// </summary>
            public string Subject { get; set; }

            /// <summary>
            /// The heading.
            /// </summary>
            public string Heading { get; set; }

            /// <summary>
            /// The sentence under the heading.
            /// </summary>
            public string Lead { get; set; }

            /// <summary>
            /// One row a conversation, newest first.
            /// </summary>
            public List<MissedRow> Conversations { get; set; } = new List<MissedRow>();

            /// <summary>
            /// How many more conversations there are than are listed.
            /// </summary>
            public int MoreCount { get; set; }

            /// <summary>
            /// The sentence that counts them, or empty where there are none. The template follows it
            /// with a link to chat.
            /// </summary>
            public string More { get; set; }

            /// <summary>
            /// The link that opens Chat settings at Notifications, where these emails are turned off.
            /// </summary>
            public string SettingsLink { get; set; }

            /// <summary>
            /// The chat page itself.
            /// </summary>
            public string ChatLink { get; set; }

            /// <summary>
            /// The email as merge fields, in dictionaries Lava reads.
            /// </summary>
            /// <returns>The merge fields.</returns>
            public Dictionary<string, object> ToMergeFields()
            {
                return new Dictionary<string, object>
                {
                    ["Subject"] = Subject,
                    ["Heading"] = Heading,
                    ["Lead"] = Lead,
                    ["Conversations"] = Conversations.Select( row => row.ToMergeFields() ).ToList(),
                    ["MoreCount"] = MoreCount,
                    ["More"] = More,
                    ["SettingsLink"] = SettingsLink,
                    ["ChatLink"] = ChatLink
                };
            }
        }

        /// <summary>
        /// One conversation's row in the email.
        /// </summary>
        internal sealed class MissedRow
        {
            /// <summary>
            /// The conversation's title: the other person, a group's people, or the channel's name.
            /// </summary>
            public string Title { get; set; }

            /// <summary>
            /// What happened there, emphasised: "Mentioned you", or empty.
            /// </summary>
            public string Label { get; set; }

            /// <summary>
            /// The rest of the line under the title.
            /// </summary>
            public string Detail { get; set; }

            /// <summary>
            /// The link that opens the first missed message.
            /// </summary>
            public string Link { get; set; }

            /// <summary>
            /// person, pair or channel: one face, a group's two, or the channel mark.
            /// </summary>
            public string FaceKind { get; set; }

            /// <summary>
            /// The faces drawn, initials on a colour from the name.
            /// </summary>
            public List<MissedFace> Faces { get; set; } = new List<MissedFace>();

            /// <summary>
            /// The row as merge fields.
            /// </summary>
            /// <returns>The merge fields.</returns>
            public Dictionary<string, object> ToMergeFields()
            {
                return new Dictionary<string, object>
                {
                    ["Title"] = Title,
                    ["Label"] = Label,
                    ["Detail"] = Detail,
                    ["Link"] = Link,
                    ["FaceKind"] = FaceKind,
                    ["Faces"] = Faces.Select( face => new Dictionary<string, object>
                    {
                        ["Initials"] = face.Initials,
                        ["Background"] = face.Background,
                        ["Color"] = face.Color
                    } ).ToList()
                };
            }
        }

        /// <summary>
        /// One face: initials, never a photo, since a photo's address would carry a Rock file
        /// link out to the mail provider and render only where the reader is signed in.
        /// </summary>
        internal sealed class MissedFace
        {
            /// <summary>
            /// The initials.
            /// </summary>
            public string Initials { get; set; }

            /// <summary>
            /// The disc's colour, as a hex value every mail client reads.
            /// </summary>
            public string Background { get; set; }

            /// <summary>
            /// The initials' colour.
            /// </summary>
            public string Color { get; set; }
        }

        /// <summary>
        /// A missed messages event as the platform writes it.
        /// </summary>
        internal sealed class MissedPayload
        {
            /// <summary>
            /// The person's primary alias.
            /// </summary>
            public Guid Person { get; set; }

            /// <summary>
            /// The conversations listed, at most five.
            /// </summary>
            public List<MissedConversation> Conversations { get; set; } = new List<MissedConversation>();

            /// <summary>
            /// How many more conversations there were.
            /// </summary>
            public int More { get; set; }
        }

        /// <summary>
        /// One conversation in a missed messages event.
        /// </summary>
        internal sealed class MissedConversation
        {
            /// <summary>
            /// The channel, which is a chat group's Guid or a direct message's id.
            /// </summary>
            public Guid Channel { get; set; }

            /// <summary>
            /// pair, group or channel.
            /// </summary>
            public string Kind { get; set; }

            /// <summary>
            /// The first missed message's id.
            /// </summary>
            public long First { get; set; }

            /// <summary>
            /// The thread the first missed message is in, or null in the main conversation.
            /// </summary>
            public long? Root { get; set; }

            /// <summary>
            /// How many messages were missed.
            /// </summary>
            public int Messages { get; set; }

            /// <summary>
            /// How many of them named the person.
            /// </summary>
            public int Mentions { get; set; }

            /// <summary>
            /// Who wrote them, at most three, by primary alias.
            /// </summary>
            public List<Guid> Senders { get; set; } = new List<Guid>();

            /// <summary>
            /// The people a direct message is titled by, at most four, by the sidebar's rule.
            /// </summary>
            public List<Guid> TitlePeople { get; set; } = new List<Guid>();

            /// <summary>
            /// How many more people a group holds than its title names.
            /// </summary>
            public int Others { get; set; }

            /// <summary>
            /// When the last missed message arrived.
            /// </summary>
            public DateTimeOffset? LastAt { get; set; }
        }

        #endregion Types

        #region Running

        /// <summary>
        /// Whether missed chat emails go out here.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <returns>True when they go out.</returns>
        /// <remarks>
        /// The one answer, read by the job before each page's claim and by every person token's
        /// signing, so a person's switch is never live while the job would send nothing. Cached
        /// reads only: the token is signed every few minutes for every person in chat.
        /// </remarks>
        internal static bool IsMissedEmailOn( ChatPlatformConfiguration configuration )
        {
            return ReadMissedEmailSwitch( configuration ).State == MissedEmailState.On;
        }

        /// <summary>
        /// Whether missed chat emails go out here, and the chat page's address while they do.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <returns>The state, and the address, which is null unless they go out.</returns>
        internal static (MissedEmailState State, string ChatPageUrl) ReadMissedEmailSwitch( ChatPlatformConfiguration configuration )
        {
            if ( configuration == null || !configuration.IsMissedEmailEnabled )
            {
                return (MissedEmailState.SwitchedOff, null);
            }

            // Links lead where chat is, which is the page chat ships once a chosen one is deleted.
            var page = ChatAddress.Page( configuration, out _ );
            if ( page == null )
            {
                return (MissedEmailState.NoChatPage, null);
            }

            // An email is read away from Rock, so its links need Rock's public address.
            var url = ChatAddress.Url( new ChatLink { Page = page, IsPublic = true } );

            return url == null ? (MissedEmailState.NoPublicAddress, null) : (MissedEmailState.On, url);
        }

        /// <summary>
        /// Why the missed message email's template sends nothing.
        /// </summary>
        /// <param name="template">The template, or null where it is missing.</param>
        /// <returns>A sentence, or null where nothing is wrong with it.</returns>
        internal static string MissedEmailTemplateProblem( SystemCommunication template )
        {
            return template == null ? "The Chat Missed Messages system communication is missing."
                : template.IsActive != true ? "The Chat Missed Messages system communication is inactive."
                : null;
        }

        /// <summary>
        /// Whether a person may open the case page and the block on it. The block has rules of its own, and
        /// it is the one that shows a case.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="rockContext">The context the ban is read in.</param>
        /// <returns>True where neither refuses them.</returns>
        private static bool MayReadCasesOnTheirPage( Person person, RockContext rockContext )
        {
            var page = PageCache.Get( SystemGuid.Page.CHAT_REPORT_DETAIL.AsGuid() );
            var block = page?.Blocks.FirstOrDefault( b => b.PageId == page.Id && b.BlockType.Guid == _caseBlockType );

            return block != null
                && page.IsAuthorized( Rock.Security.Authorization.VIEW, person )
                && ChatSessionHelper.MayOpenStaffPage( block, person, rockContext );
        }

        /// <summary>
        /// The public address of one case's page, so an alert's link opens that case.
        /// </summary>
        /// <param name="caseId">The case the link opens.</param>
        /// <returns>The address, or null where the page or Rock's public address is missing.</returns>
        internal static string ReadCasePageAddress( long caseId )
        {
            // A missing page or public address gives no link rather than one that leads nowhere.
            return ChatAddress.Url( new ChatLink
            {
                Page = PageCache.Get( SystemGuid.Page.CHAT_REPORT_DETAIL.AsGuid() ),
                Parameters = new Dictionary<string, string> { ["CaseId"] = caseId.ToString() },
                IsPublic = true
            } );
        }

        /// <summary>
        /// Claims this church's events a page at a time, handles each and acknowledges the ones
        /// that are done, up to <see cref="PagesPerRun"/> pages.
        /// </summary>
        /// <param name="rockContext">The context people, channels and the template are read in.</param>
        /// <param name="client">The process's client to the chat platform.</param>
        /// <param name="options">Where links go, how times are shown, and the parts a test replaces.</param>
        /// <returns>What the run did, in counts.</returns>
        internal static RunReport Run( RockContext rockContext, PlatformClient client, DeliveryOptions options )
        {
            var report = new RunReport();
            var isAllSeen = false;

            try
            {
                Deliver( rockContext, client, options, report, out isAllSeen );
            }
            finally
            {
                // However the run ended, what it handled and could not confirm outlives a restart.
                StoreHandledIds( options, report, isAllSeen );
            }

            return report;
        }

        /// <summary>
        /// Claims, handles and acknowledges the pages of one run, counting into its report.
        /// </summary>
        /// <param name="rockContext">The context people, channels and the template are read in.</param>
        /// <param name="client">The process's client to the chat platform.</param>
        /// <param name="options">Where links go, how times are shown, and the parts a test replaces.</param>
        /// <param name="report">What the run did, in counts.</param>
        /// <param name="isAllSeen">Whether the run was offered everything the platform had to offer.</param>
        private static void Deliver( RockContext rockContext, PlatformClient client, DeliveryOptions options, RunReport report, out bool isAllSeen )
        {
            isAllSeen = false;
            var templateGuid = Rock.SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES.AsGuid();
            var template = rockContext.Set<SystemCommunication>().FirstOrDefault( c => c.Guid == templateGuid );

            // A template missing or inactive sends nothing, as the switch off does, so its events
            // drain the same way. It warns every run, since a person's switch cannot see it and
            // still says the emails are on.
            var templateProblem = MissedEmailTemplateProblem( template );

            if ( templateProblem != null )
            {
                report.AddProblem( templateProblem );
                report.IsFailure = true;
            }

            var caseTemplateGuid = Rock.SystemGuid.SystemCommunication.CHAT_CASE_OPENED.AsGuid();
            var caseTemplate = rockContext.Set<SystemCommunication>().FirstOrDefault( c => c.Guid == caseTemplateGuid );

            // Said by every run, since said only with a report it would tell of one.
            if ( caseTemplate?.IsActive != true )
            {
                report.AddProblem( "The Chat Report Needs Review system communication is missing or inactive." );
            }

            var receivePoints = PreparePoints( rockContext, client, options, report );
            var kinds = new[] { MissedMessagesKind, ReportedKind, PointsKind };
            var handledThisRun = new HashSet<Guid>();
            var isRecalled = false;

            for ( var page = 0; page < PagesPerRun; page++ )
            {
                // Read before each page's claim, so an off saved during a run stops its later pages:
                // nothing claimed while off is emailed.
                var chatPageUrl = templateProblem == null ? options.ReadChatPageUrl() : null;

                ClaimedEvents claimed;
                using ( var timeout = new CancellationTokenSource( CallTimeout ) )
                {
                    claimed = client.ClaimEventsAsync( kinds, PlatformClient.MaximumClaim, timeout.Token ).GetAwaiter().GetResult();
                }

                if ( claimed.Failure != null )
                {
                    report.AddProblem( "The claim failed: " + claimed.Failure + "." );
                    report.IsFailure = true;
                    break;
                }

                report.Claimed += claimed.Events.Count;

                // A short page means the platform holds no more right now.
                isAllSeen = claimed.Events.Count < PlatformClient.MaximumClaim;

                if ( claimed.Events.Any() && !isRecalled )
                {
                    RecallHandledIds( options, report );
                    isRecalled = true;
                }

                RememberOffered( claimed.Events, options.Clock() );

                report.WereEmailsOff |= chatPageUrl == null;
                report.WereEmailsOn |= !report.WereEmailsOff;

                var done = new List<Guid>();
                var dropped = 0;

                foreach ( var platformEvent in claimed.Events )
                {
                    // Off, a missed email's event is acknowledged by its id alone: neither read nor
                    // logged, so turning the emails back on later never sends what waited meanwhile.
                    // The switch is this kind's alone; any other kind goes on to be handled.
                    if ( chatPageUrl == null && platformEvent.Kind == MissedMessagesKind )
                    {
                        dropped++;
                        done.Add( platformEvent.EventId );
                        continue;
                    }

                    // An event Rock already handled, whose acknowledgement was lost, is
                    // acknowledged again and nothing more.
                    // Points are snapshots taken at claim time, even when the id is repeated.
                    if ( platformEvent.Kind != PointsKind
                        && ( _handledUnacknowledged.ContainsKey( (platformEvent.EventId, null) ) || handledThisRun.Contains( platformEvent.EventId ) ) )
                    {
                        report.Repeated++;
                        done.Add( platformEvent.EventId );
                        continue;
                    }

                    var outcome = platformEvent.Kind == PointsKind
                        ? receivePoints( platformEvent )
                        : Handle( rockContext, client, platformEvent, template, chatPageUrl, caseTemplate, report, options );

                    switch ( outcome )
                    {
                        case EventOutcome.PointsHandled:
                            report.PointsHandled++;
                            done.Add( platformEvent.EventId );
                            continue;

                        case EventOutcome.Sent:
                            report.Sent++;
                            break;

                        case EventOutcome.NotSent:
                            report.NotSent++;
                            break;

                        case EventOutcome.Unhandled:
                            report.Unhandled++;
                            continue;

                        case EventOutcome.Waiting:
                            report.Claimed--;
                            continue;

                        default:
                            report.Failed++;
                            report.IsFailure = true;
                            continue;
                    }

                    // Remembered before the acknowledgement is sent, so a lost one is still known.
                    _handledUnacknowledged[(platformEvent.EventId, null)] = (options.Clock(), false);
                    handledThisRun.Add( platformEvent.EventId );
                    done.Add( platformEvent.EventId );
                }

                if ( !Acknowledge( client, done, report, options ) )
                {
                    break;
                }

                // Counted once acknowledged, since only then is it gone unsent.
                report.Dropped += dropped;

                foreach ( var handled in _handledUnacknowledged.Keys.Where( k => done.Contains( k.EventId ) ) )
                {
                    _handledUnacknowledged.TryRemove( handled, out _ );
                }

                if ( isAllSeen )
                {
                    break;
                }
            }
        }

        /// <summary>
        /// Acknowledges events by id, saying so in the report when the platform did not take it.
        /// </summary>
        /// <returns>True where the acknowledgement landed.</returns>
        private static bool Acknowledge( PlatformClient client, List<Guid> eventIds, RunReport report, DeliveryOptions options )
        {
            string ackFailure;
            using ( var timeout = new CancellationTokenSource( CallTimeout ) )
            {
                ackFailure = client.AckEventsAsync( eventIds, timeout.Token ).GetAwaiter().GetResult();
            }

            if ( ackFailure == null )
            {
                return true;
            }

            options.Logger.LogWarning( "Chat events were handled but not acknowledged ({Count}); they come back after their lease and are acknowledged then.", eventIds.Count );
            report.AddProblem( "The acknowledgement failed: " + ackFailure + "." );
            report.IsFailure = true;

            return false;
        }

        /// <summary>
        /// Counts the memory of a handled event from its latest offer, which shows that the platform
        /// still holds it, so it is known again should this run's acknowledgement fail as well.
        /// </summary>
        private static void RememberOffered( IEnumerable<PlatformEvent> events, DateTime now )
        {
            var offered = new HashSet<Guid>( events.Select( e => e.EventId ) );

            foreach ( var handled in _handledUnacknowledged.Keys.Where( k => offered.Contains( k.EventId ) ) )
            {
                _handledUnacknowledged[handled] = (now, false);
            }
        }

        /// <summary>
        /// Takes the stored ids into memory, so an event handled before Rock restarted is known. A
        /// store that cannot be read is reported and stops nothing.
        /// </summary>
        private static void RecallHandledIds( DeliveryOptions options, RunReport report )
        {
            try
            {
                foreach ( var entry in ReadStoredHandledIds( options ) )
                {
                    _handledUnacknowledged.TryAdd( entry.Key, (entry.Value, true) );
                }
            }
            catch ( Exception exception )
            {
                options.Logger.LogWarning( "Could not read the chat events already handled ({ExceptionType}).", exception.GetType().Name );
                report.AddProblem( "Rock could not read which chat events it had already handled." );
                report.IsFailure = true;
            }
        }

        /// <summary>
        /// Stores the ids that memory alone holds, beside those stored before. Nothing is written
        /// where every acknowledgement landed, and a save that failed is tried again by the next run.
        /// </summary>
        /// <param name="options">Where the ids are kept, and the clock.</param>
        /// <param name="report">What the run did, which says a save failed.</param>
        /// <param name="isAllSeen">Whether the run was offered everything the platform had to offer, so an id not offered for <see cref="HandledMemory"/> is forgotten.</param>
        private static void StoreHandledIds( DeliveryOptions options, RunReport report, bool isAllSeen )
        {
            var oldest = isAllSeen ? options.Clock() - HandledMemory : DateTime.MinValue;
            var forgotten = _handledUnacknowledged.Where( e => e.Value.OfferedAt < oldest ).Select( e => e.Key ).ToList();
            forgotten.ForEach( k => _handledUnacknowledged.TryRemove( k, out _ ) );

            var unstored = _handledUnacknowledged.Where( e => !e.Value.IsStored ).ToList();
            if ( !unstored.Any() && !forgotten.Any() )
            {
                return;
            }

            try
            {
                var stored = ReadStoredHandledIds( options );
                forgotten.ForEach( k => stored.Remove( k ) );
                unstored.ForEach( e => stored[e.Key] = e.Value.OfferedAt );
                options.SaveHandledIds( JsonConvert.SerializeObject( stored.ToDictionary( e => e.Key.PersonId.HasValue ? e.Key.EventId + ":" + e.Key.PersonId : e.Key.EventId.ToString(), e => new DateTimeOffset( e.Value ).ToUnixTimeSeconds() ) ) );

                unstored.ForEach( e => _handledUnacknowledged[e.Key] = (e.Value.OfferedAt, true) );
            }
            catch ( Exception exception )
            {
                options.Logger.LogWarning( "Could not store the chat events already handled ({ExceptionType}).", exception.GetType().Name );
                report.AddProblem( "Rock could not store which chat events it has handled and will try again." );
                report.IsFailure = true;
            }
        }

        /// <summary>
        /// The stored ids, with when each was last offered in UTC. An entry
        /// that cannot be read is left out and said, and the others are kept.
        /// </summary>
        private static Dictionary<(Guid EventId, int? PersonId), DateTime> ReadStoredHandledIds( DeliveryOptions options )
        {
            var handled = new Dictionary<(Guid EventId, int? PersonId), DateTime>();
            var value = options.ReadHandledIds();
            if ( value.IsNullOrWhiteSpace() )
            {
                return handled;
            }

            var entries = value.FromJsonOrNull<JObject>();
            var latest = DateTimeOffset.MaxValue.ToUnixTimeSeconds();
            var unread = entries == null ? 1 : 0;

            foreach ( var entry in entries?.Properties() ?? Enumerable.Empty<JProperty>() )
            {
                // The event's id, and after a colon the person's where only they were mailed.
                var ids = entry.Name.Split( ':' );
                var personId = ids.Length == 2 ? ids[1].AsIntegerOrNull() : null;

                if ( !Guid.TryParse( ids[0], out var eventId ) || ids.Length != ( personId.HasValue ? 2 : 1 )
                    || !long.TryParse( entry.Value.ToString(), out var seconds ) || seconds < 0 || seconds > latest )
                {
                    unread++;
                }
                else
                {
                    handled[(eventId, personId)] = DateTimeOffset.FromUnixTimeSeconds( seconds ).UtcDateTime;
                }
            }

            if ( unread > 0 )
            {
                options.Logger.LogWarning( "Some of the stored chat events already handled could not be read and are left out ({Count}).", unread );
            }

            return handled;
        }

        /// <summary>
        /// Forgets every handled id. For tests, which each start from a process that has handled
        /// nothing.
        /// </summary>
        internal static void ForgetHandledIds()
        {
            _handledUnacknowledged.Clear();
        }

        /// <summary>
        /// Request existing totals before the first claim, even when the queue is empty.
        /// A missing destination must never keep the same rows ahead of other kinds.
        /// </summary>
        private static Func<PlatformEvent, EventOutcome> PreparePoints( RockContext rockContext, PlatformClient client, DeliveryOptions options, RunReport report )
        {
            var destination = options.PointsAttributeGuid ?? Rock.SystemGuid.Attribute.PERSON_CHAT_POINTS.AsGuid();
            Action<int, int> write;
            try
            {
                write = options.ResolvePointsWriter( destination );
            }
            catch ( Exception exception )
            {
                options.Logger.LogWarning( "Could not look up the Chat Points attribute ({ExceptionType}).", exception.GetType().Name );
                report.AddProblem( "Rock could not look up the Chat Points Person attribute and will try again." );
                report.IsFailure = true;
                return row => EventOutcome.Failed;
            }

            if ( write == null )
            {
                if ( options.PointsAttributeGuid.HasValue )
                {
                    report.AddProblem( "The Chat Points Person attribute chosen under Where Totals Are Kept is missing, inactive or no longer a whole number." );
                }

                // The totals drained from here on are written nowhere, so no confirmation of an
                // earlier resend holds: not for this attribute, which can return with the same
                // Guid, nor for the one used before it, which can be chosen again.
                if ( options.LastResentPointsAttributeGuid.HasValue )
                {
                    UpdatePointsResend( client, options, report, null );
                }

                return row => EventOutcome.PointsHandled;
            }

            if ( destination != options.LastResentPointsAttributeGuid )
            {
                UpdatePointsResend( client, options, report, destination );
            }

            return row =>
            {
                try
                {
                    return ReceivePoints( rockContext, row, options, write );
                }
                catch ( Exception exception )
                {
                    options.Logger.LogWarning( "A Chat Points event failed and will be retried: {EventId} ({ExceptionType}).", row.EventId, exception.GetType().Name );
                    return EventOutcome.Failed;
                }
            };
        }

        /// <summary>
        /// Record a destination only after the platform accepts the request.
        /// A failed request or settings write leaves the next run free to retry.
        /// </summary>
        private static void UpdatePointsResend( PlatformClient client, DeliveryOptions options, RunReport report, Guid? destination )
        {
            try
            {
                if ( !destination.HasValue )
                {
                    options.RememberPointsResend( null );
                    return;
                }

                using ( var timeout = new CancellationTokenSource( PlatformClient.PointsSettingTimeout( null, true ) ) )
                {
                    // The boolean says whether points are on. Either value confirms the resend.
                    if ( client.PointsSettingAsync( null, timeout.Token, resend: true ).GetAwaiter().GetResult().HasValue )
                    {
                        options.RememberPointsResend( destination );
                        return;
                    }
                }
            }
            catch ( Exception exception )
            {
                options.Logger.LogWarning( "Could not request or record the Chat Points resend ({ExceptionType}).", exception.GetType().Name );
            }

            report.AddProblem( "Rock could not confirm the resend of Chat Points totals and will try again." );
            report.IsFailure = true;
        }

        /// <summary>
        /// Hands one event to what handles its kind.
        /// </summary>
        private static EventOutcome Handle( RockContext rockContext, PlatformClient client, PlatformEvent platformEvent, SystemCommunication template, string chatPageUrl, SystemCommunication caseTemplate, RunReport report, DeliveryOptions options )
        {
            if ( platformEvent.Kind == ReportedKind )
            {
                return SendCaseAlert( rockContext, client, platformEvent, caseTemplate, report, options );
            }

            if ( platformEvent.Kind != MissedMessagesKind )
            {
                options.Logger.LogWarning( "A chat event of a kind this Rock does not handle was left for the platform to drop: {Kind} {EventId}.", platformEvent.Kind, platformEvent.EventId );
                return EventOutcome.Unhandled;
            }

            try
            {
                return SendMissedEmail( rockContext, platformEvent, template, chatPageUrl, options );
            }
            catch ( Exception exception )
            {
                // The exception's own text is not logged, since a mail transport's can quote the
                // address it was sending to.
                options.Logger.LogWarning( "A missed chat email failed and comes back after its lease: {EventId} ({ExceptionType}).", platformEvent.EventId, exception.GetType().Name );
                return EventOutcome.Failed;
            }
        }

        /// <summary>
        /// The platform reads the person's current total on every claim. A smaller total is just
        /// as authoritative as a larger one, including zero after a withdrawal.
        /// </summary>
        private static EventOutcome ReceivePoints( RockContext rockContext, PlatformEvent platformEvent, DeliveryOptions options, Action<int, int> write )
        {
            var alias = ReadGuid( platformEvent.Payload?["person_alias_guid"] );
            var total = platformEvent.Payload?["total"];
            if ( !alias.HasValue || alias.Value == Guid.Empty || total?.Type != JTokenType.Integer
                || !int.TryParse( total.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var points ) )
            {
                options.Logger.LogWarning( "A Chat Points event could not be read: {EventId}.", platformEvent.EventId );
                return EventOutcome.Failed;
            }

            var personId = rockContext.Set<PersonAlias>().Where( a => a.Guid == alias.Value ).Select( a => a.PersonId ).FirstOrDefault();
            if ( personId == 0 )
            {
                options.Logger.LogWarning( "A Chat Points event is waiting for its person: {EventId}.", platformEvent.EventId );
                return EventOutcome.Failed;
            }

            // Chat names a person by their primary alias. Any other means it has not heard of a merge
            // yet, and the total is the merged-away record's alone. The next claim asks chat again.
            if ( ChatPlatformSyncHelper.PrimaryAliasGuidsOf( rockContext, new[] { personId } )[personId] != alias.Value )
            {
                options.Logger.LogWarning( "A Chat Points event is waiting for chat to hear of a merge: {EventId}.", platformEvent.EventId );
                return EventOutcome.Failed;
            }

            write( personId, points );
            return EventOutcome.PointsHandled;
        }

        /// <summary>
        /// Rock's attribute helper compares the stored value before saving. Each person's write
        /// has its own context so a failed save can never be committed with the next person's.
        /// </summary>
        private static Action<int, int> PointsWriter( Guid attributeGuid )
        {
            var attribute = AttributeCache.Get( attributeGuid );
            if ( !ChatPointsAttribute.CanHoldTotals( attribute ) )
            {
                return null;
            }

            return ( personId, total ) =>
            {
                using ( var context = new RockContext() )
                {
                    Rock.Attribute.Helper.SaveAttributeValue( personId, attribute, total.ToString( CultureInfo.InvariantCulture ), context );
                }
            };
        }

        #endregion Running

        #region The missed messages email

        /// <summary>
        /// Sends the missed messages email one event asks for, or says why none goes.
        /// </summary>
        private static EventOutcome SendMissedEmail( RockContext rockContext, PlatformEvent platformEvent, SystemCommunication template, string chatPageUrl, DeliveryOptions options )
        {
            var payload = ReadMissedPayload( platformEvent.Payload );
            if ( payload == null )
            {
                options.Logger.LogWarning( "A missed chat email was not sent: its event could not be read. {EventId}", platformEvent.EventId );
                return EventOutcome.NotSent;
            }

            var recipient = ReadPeople( rockContext, new[] { payload.Person } ).TryGetValue( payload.Person, out var person ) ? person : null;

            var refusal = WhyNotSent( rockContext, recipient )
                ?? ( ChatKeptOut.IsKeptOut( ChatSessionHelper.EvaluateAge( recipient, options.MinimumAge ), recipient ) ? "chat is not open to someone of the person's age" : null )
                ?? ( options.MayOpenChatPage( recipient, rockContext ) ? null : "the person may not view the page that holds chat" );
            if ( refusal != null )
            {
                options.Logger.LogInformation( "A missed chat email was not sent: {Reason}. {EventId}", refusal, platformEvent.EventId );
                return EventOutcome.NotSent;
            }

            // Before any name is read, so a room closed to the person puts nothing in the email.
            var open = options.ReadRoomsOpenTo( rockContext, recipient.Id, payload.Conversations.Select( c => c.Channel ).Distinct().ToList() );
            payload.Conversations.RemoveAll( c => !open.Contains( c.Channel ) );
            if ( !payload.Conversations.Any() )
            {
                options.Logger.LogInformation( "A missed chat email was not sent: the person may no longer see what it lists. {EventId}", platformEvent.EventId );
                return EventOutcome.NotSent;
            }

            // Names only for the people the event lists: the platform has already applied the
            // sidebar's rule to a group, so someone it leaves out is never named here.
            var listed = payload.Conversations.SelectMany( c => c.Senders.Concat( c.TitlePeople ) ).Distinct().ToList();
            var names = ReadPeople( rockContext, listed ).ToDictionary( p => p.Key, p => new ChatName { NickName = p.Value.NickName, LastName = p.Value.LastName } );

            // A channel is titled by its name, and so is a group conversation someone renamed, as
            // in the sidebar; a conversation of two never is.
            var namedGuids = payload.Conversations.Where( c => c.Kind != "pair" ).Select( c => c.Channel ).Distinct().ToList();
            var groupNames = rockContext.Set<Group>()
                .Where( g => namedGuids.Contains( g.Guid ) )
                .Select( g => new { g.Guid, g.Name } )
                .ToList()
                .ToDictionary( g => g.Guid, g => g.Name );

            var now = new DateTimeOffset( DateTime.SpecifyKind( options.Clock(), DateTimeKind.Utc ) );
            var email = ComposeMissedEmail( payload, names, groupNames, chatPageUrl, options.TimeZone, now );

            var mergeFields = new Dictionary<string, object>
            {
                ["MissedChat"] = email.ToMergeFields()
            };

            // Its own checks have been made above, so its logger, which names the person, has
            // nothing to say.
            var created = CommunicationHelper.CreateEmailMessage( recipient, mergeFields, template, NullLogger.Instance );
            if ( !( created?.Message is RockEmailMessage message ) )
            {
                options.Logger.LogInformation( "A missed chat email was not sent: it could not be made. {EventId}", platformEvent.EventId );
                return EventOutcome.NotSent;
            }

            PrepareMissedMessage( message, template, options.OrganizationEmail, options.SafeSenderDomains );

            if ( !options.IsChatOpen() )
            {
                options.Logger.LogInformation( "A missed chat email was not sent, because chat is not open: {EventId}.", platformEvent.EventId );
                return EventOutcome.Failed;
            }

            if ( !options.Send( message ) )
            {
                options.Logger.LogWarning( "A missed chat email failed and comes back after its lease: {EventId}.", platformEvent.EventId );
                return EventOutcome.Failed;
            }

            return EventOutcome.Sent;
        }

        /// <summary>
        /// Makes the email go to the one person and nowhere else, and leave no copy in Rock.
        /// </summary>
        /// <param name="message">The email as made from the template.</param>
        /// <param name="template">The template.</param>
        /// <param name="organizationEmail">The organization's address, for a no-reply sender's domain.</param>
        /// <param name="safeSenderDomains">The domains the church sends its email from.</param>
        internal static void PrepareMissedMessage( RockEmailMessage message, SystemCommunication template, string organizationEmail, IReadOnlyCollection<string> safeSenderDomains )
        {
            // No communication record: Rock's history would keep who wrote to whom and when, a
            // copy of chat activity outside chat that no one reading chat can see or remove.
            message.CreateCommunicationRecord = false;
            message.CreateCommunicationRecordImmediately = false;

            // A copy to anyone the template names would tell them who is writing to this person.
            message.CCEmails = new List<string>();
            message.BCCEmails = new List<string>();

            // Replies cannot reach chat, so a template with no sender gets one that says so, at
            // the organization's domain, but only where the church has declared it sends from that
            // domain. An organization address at a shared or free mail provider would otherwise
            // name a mailbox someone else holds, where a reply would land. Elsewhere the sender is
            // left blank, and Rock sends from the organization's address as it does any email. A
            // listed domain matches as Rock's own safe sender check matches it, exactly but for
            // case, so Rock never swaps the sender made here behind a Reply-To.
            if ( template.From.IsNullOrWhiteSpace() )
            {
                var at = organizationEmail?.LastIndexOf( '@' ) ?? -1;
                var domain = at > 0 ? organizationEmail.Substring( at + 1 ).Trim() : string.Empty;

                if ( domain.Length > 0 && safeSenderDomains != null && safeSenderDomains.Any( d => string.Equals( d, domain, StringComparison.OrdinalIgnoreCase ) ) )
                {
                    message.FromEmail = "no-reply@" + domain;
                }
            }
        }

        /// <summary>
        /// Why no email goes to this person, or null where one may.
        /// </summary>
        /// <returns>A reason without a name in it, or null.</returns>
        private static string WhyNotSent( RockContext rockContext, Person person )
        {
            if ( person == null )
            {
                return "the person is not in Rock";
            }

            switch ( ChatSessionHelper.EvaluateRecord( person, rockContext ) )
            {
                case ChatMintGate.Deceased:
                    return "the record is deceased";
                case ChatMintGate.Inactive:
                    return "the record is inactive";
                case ChatMintGate.GateUnavailable:
                    return "the record status could not be verified";
            }

            if ( person.Email.IsNullOrWhiteSpace() )
            {
                return "the record has no email address";
            }

            if ( !person.IsEmailActive )
            {
                return "the email address is inactive";
            }

            if ( person.EmailPreference == EmailPreference.DoNotEmail )
            {
                return "the record is marked do not email";
            }

            return null;
        }

        /// <summary>
        /// The people behind these aliases, by alias.
        /// </summary>
        private static Dictionary<Guid, Person> ReadPeople( RockContext rockContext, IReadOnlyCollection<Guid> aliasGuids )
        {
            if ( aliasGuids.Count == 0 )
            {
                return new Dictionary<Guid, Person>();
            }

            var aliases = rockContext.Set<PersonAlias>()
                .Where( a => aliasGuids.Contains( a.Guid ) )
                .Select( a => new { a.Guid, a.PersonId } )
                .ToList();

            var personIds = aliases.Select( a => a.PersonId ).Distinct().ToList();
            var people = rockContext.Set<Person>()
                .Where( p => personIds.Contains( p.Id ) )
                .ToList()
                .ToDictionary( p => p.Id );

            return aliases
                .Where( a => people.ContainsKey( a.PersonId ) )
                .ToDictionary( a => a.Guid, a => people[a.PersonId] );
        }

        /// <summary>
        /// Reads a missed messages event, or null where it is not one this Rock can read.
        /// </summary>
        /// <param name="payload">The event's payload.</param>
        /// <returns>The event, or null.</returns>
        internal static MissedPayload ReadMissedPayload( JObject payload )
        {
            var person = ReadGuid( payload?["person"] );
            if ( !person.HasValue )
            {
                return null;
            }

            var missed = new MissedPayload
            {
                Person = person.Value,
                More = ReadCount( payload["more"] )
            };

            foreach ( var item in ( payload["conversations"] as JArray ?? new JArray() ).OfType<JObject>().Take( MostConversations ) )
            {
                var channel = ReadGuid( item["channel"] );
                var kind = ( string ) item["kind"];
                var first = item["first"]?.Type == JTokenType.Integer ? ( long? ) item["first"] : null;

                if ( !channel.HasValue || !first.HasValue || ( kind != "pair" && kind != "group" && kind != "channel" ) )
                {
                    continue;
                }

                missed.Conversations.Add( new MissedConversation
                {
                    Channel = channel.Value,
                    Kind = kind,
                    First = first.Value,
                    Root = item["root"]?.Type == JTokenType.Integer ? ( long? ) item["root"] : null,
                    Messages = Math.Max( 1, ReadCount( item["messages"] ) ),
                    Mentions = ReadCount( item["mentions"] ),
                    Senders = ReadGuids( item["senders"] ).Take( MostSenders ).ToList(),
                    TitlePeople = ReadGuids( item["title_people"] ).Where( g => g != person.Value ).Take( MostTitlePeople ).ToList(),
                    Others = ReadCount( item["others"] ),
                    LastAt = ReadTime( item["last_at"] )
                } );
            }

            if ( missed.Conversations.Count == 0 )
            {
                return null;
            }

            // Newest first, whatever order they arrived in.
            missed.Conversations = missed.Conversations
                .OrderByDescending( c => c.LastAt ?? DateTimeOffset.MinValue )
                .ToList();

            return missed;
        }

        /// <summary>
        /// Writes the email for one event from its people's, channels' and groups' names.
        /// </summary>
        /// <param name="payload">The event.</param>
        /// <param name="names">The names of the people the event lists, by alias.</param>
        /// <param name="groupNames">Rock's names for the channels and group conversations the event lists, by channel.</param>
        /// <param name="chatPageUrl">The chat page's absolute address.</param>
        /// <param name="timeZone">The zone times are shown in.</param>
        /// <param name="now">When the email is written, which decides whether a time needs its day.</param>
        /// <returns>The email.</returns>
        internal static MissedEmail ComposeMissedEmail( MissedPayload payload, IReadOnlyDictionary<Guid, ChatName> names, IReadOnlyDictionary<Guid, string> groupNames, string chatPageUrl, TimeZoneInfo timeZone, DateTimeOffset now )
        {
            var email = new MissedEmail
            {
                Heading = "You have unread messages in chat",
                MoreCount = payload.More,
                More = payload.More > 0
                    ? $"And {payload.More} more {Plural( payload.More, "conversation", "conversations" )}."
                    : string.Empty,
                SettingsLink = AddQuery( chatPageUrl, "ChatSettings=notifications" ),
                ChatLink = chatPageUrl
            };

            foreach ( var conversation in payload.Conversations )
            {
                email.Conversations.Add( ComposeRow( conversation, names, groupNames, chatPageUrl, timeZone, now ) );
            }

            var total = payload.Conversations.Count + payload.More;
            if ( total > 1 )
            {
                email.Subject = $"You have messages in {total} conversations";
                email.Lead = "These came in while you were away.";
                return email;
            }

            var only = payload.Conversations[0];
            var sender = NameOf( only.Senders.FirstOrDefault(), names )?.FullName ?? "Someone";

            switch ( only.Kind )
            {
                case "pair":
                    var other = NameOf( only.TitlePeople.FirstOrDefault(), names )?.FullName ?? sender;
                    email.Subject = only.Messages == 1
                        ? $"{other} sent you a message"
                        : $"{other} sent you {only.Messages} messages";
                    email.Lead = $"{other} wrote to you while you were away.";
                    break;

                case "group":
                    email.Subject = "New messages in " + ( GroupConversationName( only, groupNames ) ?? GroupSubjectTitle( only, names ) );
                    email.Lead = "Your group conversation has new messages.";
                    break;

                default:
                    var channel = ChannelName( only, groupNames );
                    email.Subject = only.Root.HasValue
                        ? $"{sender} mentioned you in a thread in {channel}"
                        : $"{sender} mentioned you in {channel}";
                    email.Lead = "You were mentioned while you were away.";
                    break;
            }

            return email;
        }

        /// <summary>
        /// One conversation's row.
        /// </summary>
        private static MissedRow ComposeRow( MissedConversation conversation, IReadOnlyDictionary<Guid, ChatName> names, IReadOnlyDictionary<Guid, string> groupNames, string chatPageUrl, TimeZoneInfo timeZone, DateTimeOffset now )
        {
            var time = conversation.LastAt.HasValue ? TimeLabel( conversation.LastAt.Value, now, timeZone ) : null;

            var link = $"ChannelGuid={conversation.Channel:D}&Message={conversation.First.ToString( CultureInfo.InvariantCulture )}";
            if ( conversation.Root.HasValue )
            {
                link += "&ThreadRoot=" + conversation.Root.Value.ToString( CultureInfo.InvariantCulture );
            }

            var row = new MissedRow { Link = AddQuery( chatPageUrl, link ), Label = string.Empty };
            var count = $"{conversation.Messages} new {Plural( conversation.Messages, "message", "messages" )}";

            switch ( conversation.Kind )
            {
                case "pair":
                    var other = NameOf( conversation.TitlePeople.FirstOrDefault(), names ) ?? NameOf( conversation.Senders.FirstOrDefault(), names );
                    row.Title = other?.FullName ?? "A direct message";
                    row.Detail = JoinDetail( count, time );
                    row.FaceKind = "person";
                    row.Faces.Add( Face( other ) );
                    break;

                case "group":
                    var people = conversation.TitlePeople.Select( g => NameOf( g, names ) ).Where( n => n != null ).ToList();
                    row.Title = GroupConversationName( conversation, groupNames ) ?? GroupRowTitle( people, conversation.Others );

                    var senders = conversation.Senders.Select( g => NameOf( g, names )?.ShortName ).Where( n => n.IsNotNullOrWhiteSpace() ).ToList();
                    row.Detail = JoinDetail( senders.Count > 0 ? count + " from " + JoinNames( senders ) : count, time );
                    row.FaceKind = "pair";
                    // A group's face is two small discs, each with one letter, as in the sidebar.
                    foreach ( var person in people.Take( 2 ) )
                    {
                        var face = Face( person );
                        face.Initials = FirstLetter( person.ShortName );
                        row.Faces.Add( face );
                    }

                    break;

                default:
                    row.Title = ChannelName( conversation, groupNames );
                    row.Label = conversation.Root.HasValue ? "Mentioned you in a thread" : "Mentioned you";
                    row.Detail = JoinDetail( NameOf( conversation.Senders.FirstOrDefault(), names )?.FullName, time );
                    row.FaceKind = "channel";
                    break;
            }

            return row;
        }

        /// <summary>
        /// A group's title as the sidebar draws it from its people: "Anna", "Anna and Ben",
        /// "Anna, Ben and Cara", or "Anna, Ben, Cara, Dee and 2 more".
        /// </summary>
        private static string GroupRowTitle( List<ChatName> people, int others )
        {
            var labels = people.Select( p => p.ShortName ).Where( n => n.IsNotNullOrWhiteSpace() ).ToList();

            if ( labels.Count == 0 )
            {
                return "A group conversation";
            }

            if ( others > 0 )
            {
                return string.Join( ", ", labels ) + $" and {others} more";
            }

            return JoinNames( labels );
        }

        /// <summary>
        /// A group's title cut short for a subject line: two names, and the rest counted.
        /// </summary>
        private static string GroupSubjectTitle( MissedConversation conversation, IReadOnlyDictionary<Guid, ChatName> names )
        {
            var labels = conversation.TitlePeople
                .Select( g => NameOf( g, names )?.ShortName )
                .Where( n => n.IsNotNullOrWhiteSpace() )
                .ToList();

            if ( labels.Count == 0 )
            {
                return "a group conversation";
            }

            var rest = labels.Count - 2 + conversation.Others;
            if ( rest <= 0 )
            {
                return JoinNames( labels );
            }

            return string.Join( ", ", labels.Take( 2 ) ) + $" and {rest} {Plural( rest, "other", "others" )}";
        }

        /// <summary>
        /// When a message arrived, as chat's own day labels read: the time alone today, and before
        /// today the day as well, since an email held while the person was Busy can go out the day
        /// after. Yesterday, the weekday within the past six days, then the date, with the year only
        /// when it is not this year.
        /// </summary>
        private static string TimeLabel( DateTimeOffset at, DateTimeOffset now, TimeZoneInfo timeZone )
        {
            var local = TimeZoneInfo.ConvertTime( at, timeZone );
            var today = TimeZoneInfo.ConvertTime( now, timeZone );
            var time = local.ToString( "h:mm tt", CultureInfo.InvariantCulture );

            // Calendar days in the church's zone, not elapsed hours.
            var daysAgo = ( today.Date - local.Date ).Days;

            if ( daysAgo <= 0 )
            {
                return time;
            }

            if ( daysAgo == 1 )
            {
                return "Yesterday " + time;
            }

            var day = daysAgo <= 6
                ? local.ToString( "dddd", CultureInfo.InvariantCulture )
                : local.ToString( local.Year == today.Year ? "MMMM d" : "MMMM d, yyyy", CultureInfo.InvariantCulture );

            return day + " " + time;
        }

        /// <summary>
        /// A group conversation's own name, as the sidebar titles it, or null where it has none:
        /// blank, or the placeholder Rock creates every direct message group with, which the
        /// platform's title rule also reads as no name.
        /// </summary>
        private static string GroupConversationName( MissedConversation conversation, IReadOnlyDictionary<Guid, string> groupNames )
        {
            var name = groupNames.TryGetValue( conversation.Channel, out var held ) ? ( held ?? string.Empty ).Trim() : string.Empty;

            return name.Length == 0 || name == ChatDoorHelper.DirectMessageName ? null : name;
        }

        /// <summary>
        /// A channel's name from Rock, or a stand-in where its group is gone.
        /// </summary>
        private static string ChannelName( MissedConversation conversation, IReadOnlyDictionary<Guid, string> groupNames )
        {
            return groupNames.TryGetValue( conversation.Channel, out var name ) && name.IsNotNullOrWhiteSpace() ? name : "a chat channel";
        }

        /// <summary>
        /// The face for a person: initials on the colour chat gives their name.
        /// </summary>
        private static MissedFace Face( ChatName name )
        {
            var fullName = name?.FullName ?? string.Empty;
            var hue = AvatarHue( fullName );

            return new MissedFace
            {
                Initials = Initials( name ),
                Background = HslToHex( hue, FaceSaturation, FaceLightness ),
                Color = HslToHex( hue, FaceTextSaturation, FaceTextLightness )
            };
        }

        /// <summary>
        /// A name's initials, the first letter of each part it has.
        /// </summary>
        private static string Initials( ChatName name )
        {
            if ( name == null )
            {
                return "?";
            }

            var initials = FirstLetter( name.NickName ) + FirstLetter( name.LastName );

            return initials.Length > 0 ? initials : "?";
        }

        /// <summary>
        /// A word's first letter, upper case, whole even where it takes two characters.
        /// </summary>
        private static string FirstLetter( string word )
        {
            var trimmed = ( word ?? string.Empty ).Trim();

            return trimmed.Length == 0 ? string.Empty : StringInfo.GetNextTextElement( trimmed ).ToUpper( CultureInfo.InvariantCulture );
        }

        /// <summary>
        /// The hue chat gives a name, by the same FNV-1a over its code points as the chat page.
        /// </summary>
        /// <param name="name">The name as chat shows it.</param>
        /// <returns>A hue from 0 to 359.</returns>
        internal static int AvatarHue( string name )
        {
            var trimmed = ( name ?? string.Empty ).Trim();
            var hash = 2166136261u;

            for ( var i = 0; i < trimmed.Length; i++ )
            {
                int codePoint = trimmed[i];
                if ( char.IsHighSurrogate( trimmed[i] ) && i + 1 < trimmed.Length && char.IsLowSurrogate( trimmed[i + 1] ) )
                {
                    codePoint = char.ConvertToUtf32( trimmed[i], trimmed[i + 1] );
                    i++;
                }

                hash = unchecked( ( hash ^ ( uint ) codePoint ) * 16777619u );
            }

            return ( int ) ( hash % 360 );
        }

        /// <summary>
        /// A colour as a hex value, from hue, saturation and lightness.
        /// </summary>
        internal static string HslToHex( int hue, double saturation, double lightness )
        {
            var chroma = ( 1 - Math.Abs( 2 * lightness - 1 ) ) * saturation;
            var sector = hue / 60.0;
            var x = chroma * ( 1 - Math.Abs( sector % 2 - 1 ) );

            double r = 0, g = 0, b = 0;
            if ( sector < 1 ) { r = chroma; g = x; }
            else if ( sector < 2 ) { r = x; g = chroma; }
            else if ( sector < 3 ) { g = chroma; b = x; }
            else if ( sector < 4 ) { g = x; b = chroma; }
            else if ( sector < 5 ) { r = x; b = chroma; }
            else { r = chroma; b = x; }

            var m = lightness - chroma / 2;

            int Channel( double value ) => ( int ) Math.Round( ( value + m ) * 255 );

            return string.Format( CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", Channel( r ), Channel( g ), Channel( b ) );
        }

        #endregion The missed messages email

        #region The report alert

        /// <summary>
        /// Emails the church's Chat Administrators that a report opened a case, or says why none goes.
        /// </summary>
        private static EventOutcome SendCaseAlert( RockContext rockContext, PlatformClient client, PlatformEvent platformEvent, SystemCommunication template, RunReport report, DeliveryOptions options )
        {
            var caseId = platformEvent.Payload?["case_id"];
            if ( caseId == null || caseId.Type != JTokenType.Integer )
            {
                options.Logger.LogWarning( "A chat report alert was not sent: its event could not be read. {EventId}", platformEvent.EventId );
                return EventOutcome.NotSent;
            }

            ModerationCaseRead read;
            using ( var timeout = new CancellationTokenSource( CallTimeout ) )
            {
                read = client.ReadCaseAsync( ( long ) caseId, timeout.Token ).GetAwaiter().GetResult();
            }

            // Unread, the event is not acknowledged and comes back after its lease.
            if ( read.Failure != null )
            {
                options.Logger.LogWarning( "A chat report alert's case could not be read and comes back after its lease: {EventId}.", platformEvent.EventId );
                return EventOutcome.Failed;
            }

            // A case worked before its alert went needs no review; one the church lacks is nobody's.
            var theCase = read.Case;
            if ( theCase == null || theCase.Status != "open" )
            {
                options.Logger.LogInformation( "A chat report alert was not sent: the case is closed or absent. {EventId}", platformEvent.EventId );
                return EventOutcome.NotSent;
            }

            if ( template == null || template.IsActive != true )
            {
                return EventOutcome.NotSent;
            }

            var candidates = ChatAdministratorIds( rockContext );

            // Nobody is alerted to a case about themselves, under any alias of theirs: its
            // subject, nor anyone whose words the message holds, a bot's hidden poster included.
            // The same rule the case list and page ask, over a handful of administrators' aliases.
            var aliasesByPerson = rockContext.Set<PersonAlias>()
                .Where( a => candidates.Contains( a.PersonId ) )
                .Select( a => new { a.PersonId, a.Guid } )
                .ToList()
                .GroupBy( a => a.PersonId )
                .ToDictionary( g => g.Key, g => new HashSet<Guid>( g.Select( a => a.Guid ) ) );
            var recipients = candidates
                .Where( id => !theCase.IsAbout( aliasesByPerson.TryGetValue( id, out var aliases ) ? aliases : new HashSet<Guid>() ) )
                .ToList();
            var people = rockContext.Set<Person>().Where( p => recipients.Contains( p.Id ) ).ToList();

            var mergeFields = new Dictionary<string, object>
            {
                ["ChatCase"] = new Dictionary<string, object>
                {
                    ["IsMessage"] = theCase.SubjectKind == "message",
                    ["Room"] = CaseRoomWords( rockContext, theCase.ChannelId ),
                    ["Reasons"] = string.Join( ", ", theCase.Reports.Select( r => r.Reason ).Distinct().Select( ChatPlatformSyncHelper.ReportReasonLabel ) ),
                    ["Link"] = options.ReadCasePageUrl( theCase.Id )
                }
            };

            var sent = 0;
            var unsent = 0;
            foreach ( var person in people )
            {
                // Mailed by an earlier attempt, which failed for somebody else.
                if ( _handledUnacknowledged.ContainsKey( (platformEvent.EventId, person.Id) ) )
                {
                    sent++;
                    continue;
                }

                if ( !MayBeAlerted( rockContext, person, options.MayReadCases ) )
                {
                    continue;
                }

                unsent++;
                var created = CommunicationHelper.CreateEmailMessage( person, mergeFields, template, NullLogger.Instance );
                if ( !( created?.Message is RockEmailMessage message ) )
                {
                    continue;
                }

                PrepareMissedMessage( message, template, options.OrganizationEmail, options.SafeSenderDomains );

                if ( !options.IsChatOpen() )
                {
                    break;
                }

                if ( options.Send( message ) )
                {
                    unsent--;
                    sent++;
                    _handledUnacknowledged[(platformEvent.EventId, person.Id)] = (options.Clock(), false);
                }
            }

            if ( unsent > 0 )
            {
                options.Logger.LogWarning( "A chat report alert did not reach every Chat Administrator and comes back after its lease for the others: {EventId}.", platformEvent.EventId );
                return EventOutcome.Failed;
            }

            if ( sent > 0 )
            {
                return EventOutcome.Sent;
            }

            // It waits, without a word, for somebody who may receive it or until the case is handled.
            return EventOutcome.Waiting;
        }

        /// <summary>
        /// How many Chat Administrators could be emailed about a report on somebody else, which no report
        /// has any part in.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>None, one, or two for any more.</returns>
        internal static int CountWhoMayBeAlerted( RockContext rockContext )
        {
            var ids = ChatAdministratorIds( rockContext );

            return rockContext.Set<Person>().Where( p => ids.Contains( p.Id ) ).ToList()
                .Where( p => MayBeAlerted( rockContext, p, MayReadCasesOnTheirPage ) )
                .Take( 2 )
                .Count();
        }

        private static List<int> ChatAdministratorIds( RockContext rockContext )
        {
            var administratorsGuid = Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid();
            var administratorsId = rockContext.Set<Group>().Where( g => g.Guid == administratorsGuid ).Select( g => ( int? ) g.Id ).FirstOrDefault();

            return rockContext.Set<GroupMember>()
                .Where( m => m.GroupId == administratorsId && m.GroupMemberStatus == GroupMemberStatus.Active )
                .Select( m => m.PersonId )
                .Distinct()
                .ToList();
        }

        private static bool MayBeAlerted( RockContext rockContext, Person person, Func<Person, RockContext, bool> mayReadCases )
        {
            return WhyNotSent( rockContext, person ) == null && mayReadCases( person, rockContext );
        }

        /// <summary>
        /// Where a case is, as its alert says it: a channel by its name, as plain text the alert's
        /// template escapes, as the missed chat email's does; a direct message or a group
        /// conversation never by name, since those names are people's.
        /// </summary>
        private static string CaseRoomWords( RockContext rockContext, Guid channelId )
        {
            var room = rockContext.Set<Group>().Where( g => g.Guid == channelId ).Select( g => new { g.Id, g.Name, g.GroupTypeId } ).FirstOrDefault();
            if ( room == null )
            {
                return "a chat conversation";
            }

            var directMessageGuid = Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid();
            var directMessageTypeId = rockContext.Set<GroupType>().Where( t => t.Guid == directMessageGuid ).Select( t => ( int? ) t.Id ).FirstOrDefault();
            if ( room.GroupTypeId != directMessageTypeId )
            {
                return room.Name;
            }

            var people = rockContext.Set<GroupMember>().Count( m => m.GroupId == room.Id );

            return people <= 2 ? "a direct message" : "a group conversation";
        }

        #endregion The report alert

        #region Wire and words

        private static ChatName NameOf( Guid aliasGuid, IReadOnlyDictionary<Guid, ChatName> names )
        {
            return aliasGuid != Guid.Empty && names.TryGetValue( aliasGuid, out var name ) ? name : null;
        }

        private static string JoinNames( IReadOnlyList<string> names )
        {
            if ( names.Count <= 1 )
            {
                return names.FirstOrDefault() ?? string.Empty;
            }

            return string.Join( ", ", names.Take( names.Count - 1 ) ) + " and " + names[names.Count - 1];
        }

        private static string JoinDetail( string first, string time )
        {
            return string.Join( " · ", new[] { first, time }.Where( part => part.IsNotNullOrWhiteSpace() ) );
        }

        private static string Plural( int count, string one, string many )
        {
            return count == 1 ? one : many;
        }

        private static string AddQuery( string url, string query )
        {
            var page = url ?? string.Empty;

            return page + ( page.Contains( "?" ) ? "&" : "?" ) + query;
        }

        private static Guid? ReadGuid( JToken token )
        {
            return token != null && token.Type == JTokenType.String && Guid.TryParse( ( string ) token, out var parsed ) ? parsed : ( Guid? ) null;
        }

        private static IEnumerable<Guid> ReadGuids( JToken token )
        {
            return ( token as JArray ?? new JArray() ).Select( ReadGuid ).Where( g => g.HasValue ).Select( g => g.Value ).Distinct();
        }

        private static int ReadCount( JToken token )
        {
            return token != null && token.Type == JTokenType.Integer ? Math.Max( 0, ( int ) token ) : 0;
        }

        private static DateTimeOffset? ReadTime( JToken token )
        {
            var value = token != null && token.Type == JTokenType.String ? ( string ) token : null;

            return value != null && DateTimeOffset.TryParse( value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed ) ? parsed : ( DateTimeOffset? ) null;
        }

        #endregion Wire and words
    }
}
