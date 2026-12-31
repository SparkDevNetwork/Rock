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
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;
using System.Threading;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Obsidian.UI;
using Rock.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Communication.Chat.ChatReports;
using Rock.ViewModels.Core.Grid;
using Rock.Web.Cache;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// The queue of chat reports a moderator works: one row a case, a reported message or person,
    /// open ones first by default. The chat platform keeps the cases and sends only its ids; every
    /// name here is Rock's, and no case about the person looking is ever listed to them.
    /// </summary>
    /// <remarks>
    /// Rock's block action endpoint lets a person through with the block's Edit or Administrate in
    /// place of its View, so every action here asks for View itself, through the block on the
    /// reports page only.
    /// </remarks>

    [DisplayName( "Chat Reports" )]
    [Category( "Communication > Chat" )]
    [Description( "Lists the chat messages and people members reported, and the messages moderators removed, for a moderator to review." )]
    [IconCssClass( "ti ti-flag" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    [Rock.SystemGuid.EntityTypeGuid( "7A4A9223-FAE4-4B3F-9957-4E503A86B24A" )]
    [Rock.SystemGuid.BlockTypeGuid( "17958D8F-340F-4C60-9B34-A87CE33CE6A6" )]
    public class ChatReports : RockListBlockType<ChatReports.CaseRow>
    {
        #region Keys

        private static class PreferenceKey
        {
            public const string FilterStatus = "filter-status";
        }

        private static class NavigationUrlKey
        {
            public const string DetailPage = "DetailPage";
        }

        /// <summary>
        /// The page parameter the case page reads its case from.
        /// </summary>
        internal const string CaseIdParameter = "CaseId";

        /// <summary>
        /// The status filter's value for every status; the platform's own name for it is null.
        /// </summary>
        internal const string AllStatuses = "all";

        #endregion Keys

        #region Fields

        private const string NotConfiguredMessage = "Chat is not set up for this organization, so there are no reports to list.";

        // Said for any failed call, so nothing the platform says reaches the screen.
        private const string LoadFailedMessage = "The reports could not be loaded from chat. Try again in a few minutes.";

        // Every page of the list together. An estimate: a few pages, each well under a second.
        private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds( 30 );

        private static readonly string[] KnownStatuses = { "open", "dismissed", "actioned", AllStatuses };

        private PersonPreferenceCollection _personPreferences;

        private bool? _isViewer;

        #endregion Fields

        #region Properties

        private PersonPreferenceCollection PersonPreferences => _personPreferences ?? ( _personPreferences = this.GetBlockPersonPreferences() );

        /// <summary>
        /// The status the list shows: open unless the person chose another, or every status.
        /// </summary>
        private string FilterStatus
        {
            get
            {
                var status = PersonPreferences.GetValue( PreferenceKey.FilterStatus );
                return KnownStatuses.Contains( status ) ? status : "open";
            }
        }

        /// <summary>
        /// Whether the person asking may read the list here: this is the block on the reports page,
        /// and they may open it through that block, never through the page a request names.
        /// </summary>
        private bool IsViewer => _isViewer ?? ( _isViewer = BlockCache.PageId.HasValue
            && BlockCache.PageId == PageCache.GetId( Rock.SystemGuid.Page.CHAT_REPORTS.AsGuid() )
            && ChatSessionHelper.MayOpenStaffPage( BlockCache, RequestContext, RockContext ) ).Value;

        #endregion Properties

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = new ListBlockBox<ChatReportsOptionsBag>();

            if ( !IsViewer )
            {
                box.ErrorMessage = RefusalFor( RequestContext );
                return box;
            }

            if ( !ChatPlatformConfigurationService.Read().IsOpenToPeople )
            {
                box.ErrorMessage = NotConfiguredMessage;
                return box;
            }

            box.Options = new ChatReportsOptionsBag
            {
                MaximumCases = ChatPlatformSyncHelper.PlatformClient.MaximumCases
            };
            box.GridDefinition = GetGridBuilder().BuildDefinition();
            box.NavigationUrls = new Dictionary<string, string>
            {
                [NavigationUrlKey.DetailPage] = CaseUrl( "((Key))" )
            };

            return box;
        }

        /// <inheritdoc/>
        protected override string RenewSecurityGrantToken()
        {
            return IsViewer ? base.RenewSecurityGrantToken() : string.Empty;
        }

        /// <inheritdoc/>
        protected override IQueryable<CaseRow> GetListQueryable( RockContext rockContext )
        {
            // The rows are the chat platform's, not this database's; GetGridData reads them.
            return Enumerable.Empty<CaseRow>().AsQueryable();
        }

        /// <inheritdoc/>
        protected override GridBuilder<CaseRow> GetGridBuilder()
        {
            // Not WithBlock: its merge, bulk update and communication actions have no place on a
            // moderation queue, and the grid offers none of them without it.
            return new GridBuilder<CaseRow>()
                .AddTextField( "key", r => r.Key )
                .AddDateTimeField( "openedAt", r => r.OpenedAt )
                .AddField( "subject", r => r.Subject )
                .AddTextField( "subjectKind", r => r.SubjectKind )
                .AddTextField( "room", r => r.Room )
                .AddTextField( "reasons", r => r.Reasons )
                .AddField( "reports", r => r.Reports )
                .AddTextField( "source", r => r.Source )
                .AddTextField( "status", r => r.Status );
        }

        /// <inheritdoc/>
        protected override bool IsAllowedToCreateEntitySet( GridEntitySetBag entitySetBag )
        {
            return false;
        }

        /// <inheritdoc/>
        protected override bool IsAllowedToCreateCommunication( GridCommunicationBag communicationBag )
        {
            return false;
        }

        /// <summary>
        /// What somebody the reports refuse is told: to sign in, where they came in by a link or
        /// an impersonation, which chat takes for nobody, or else that they lack the right.
        /// </summary>
        /// <param name="request">The request refused.</param>
        /// <returns>The sentence.</returns>
        internal static string RefusalFor( RockRequestContext request )
        {
            return ChatSessionHelper.MayUseChat( request )
                ? "You are not authorized to view chat reports."
                : "Sign in to see the chat reports.";
        }

        /// <summary>
        /// The address of one case's page, by its route where the page has one.
        /// </summary>
        /// <param name="caseId">The case's id, or a placeholder the grid fills in.</param>
        /// <returns>The address, or null where the page is missing.</returns>
        internal static string CaseUrl( string caseId )
        {
            var page = PageCache.Get( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL.AsGuid() );
            if ( page == null )
            {
                return null;
            }

            return new Rock.Web.PageReference( page.Guid.ToString(), new Dictionary<string, string> { [CaseIdParameter] = caseId } ).BuildUrl();
        }

        /// <summary>
        /// Every alias of a person, which is how a case about them is known whichever alias it names.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>Their aliases.</returns>
        internal static HashSet<Guid> AliasesOf( Person person, RockContext rockContext )
        {
            return new HashSet<Guid>( new PersonAliasService( rockContext ).Queryable()
                .Where( a => a.PersonId == person.Id )
                .Select( a => a.Guid ) );
        }

        /// <summary>
        /// A report's reason as the report dialog words it.
        /// </summary>
        internal static string ReasonLabel( string reason )
        {
            return ChatPlatformSyncHelper.ReportReasonLabel( reason );
        }

        /// <summary>
        /// A case's status as the screens word it.
        /// </summary>
        internal static string StatusLabel( string status )
        {
            switch ( status )
            {
                case "open":
                    return "Open";

                case "dismissed":
                    return "Dismissed";

                case "actioned":
                    return "Action taken";

                default:
                    return status ?? string.Empty;
            }
        }

        /// <summary>
        /// The people behind these aliases as the person column shows them, by alias; a bot's own
        /// person as chat draws the bot, in the same read.
        /// </summary>
        internal static Dictionary<Guid, PersonFieldBag> PeopleByAlias( IEnumerable<Guid> aliasGuids, RockContext rockContext )
        {
            var guids = aliasGuids.Distinct().ToList();
            var bots = new ChatBotService( rockContext ).Queryable();

            return new PersonAliasService( rockContext ).Queryable().AsNoTracking()
                .Where( a => guids.Contains( a.Guid ) )
                .Select( a => new
                {
                    a.Guid,
                    a.Person.Id,
                    a.Person.NickName,
                    a.Person.LastName,
                    a.Person.PhotoId,
                    a.Person.Age,
                    a.Person.Gender,
                    a.Person.RecordTypeValueId,
                    a.Person.AgeClassification,
                    a.Person.ConnectionStatusValueId,
                    IsBot = bots.Any( b => b.PersonId == a.PersonId )
                } )
                .ToList()
                .ToDictionary( p => p.Guid, p => ToPersonField( p.Id, p.NickName, p.LastName, p.PhotoId, p.Age, p.Gender, p.RecordTypeValueId, p.AgeClassification, p.ConnectionStatusValueId, p.IsBot ) );
        }

        /// <summary>
        /// Someone Rock no longer has, as the person column shows them.
        /// </summary>
        internal static PersonFieldBag UnknownPerson()
        {
            return new PersonFieldBag { NickName = "Unknown person", LastName = string.Empty };
        }

        /// <summary>
        /// What each room is called on these screens, by channel: a channel by its group's name, a
        /// direct message or group conversation by what it is, since its name is its people.
        /// </summary>
        internal static Dictionary<Guid, (string Name, bool IsChannel)> RoomsByChannel( IEnumerable<Guid> channelGuids, RockContext rockContext )
        {
            var guids = channelGuids.Distinct().ToList();
            var directMessageTypeId = GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() ) ?? 0;

            // Archived groups included: an archived channel still has its name.
            var groups = new GroupService( rockContext ).AsNoFilter().AsNoTracking()
                .Where( g => guids.Contains( g.Guid ) )
                .Select( g => new
                {
                    g.Guid,
                    g.Name,
                    IsConversation = g.GroupTypeId == directMessageTypeId,
                    People = g.Members.Count()
                } )
                .ToList();

            return groups.ToDictionary(
                g => g.Guid,
                g => g.IsConversation
                    ? ( g.People <= 2 ? "Direct message" : "Group conversation", false )
                    : ( g.Name, true ) );
        }

        /// <summary>
        /// A person as the grid's person column shows them, as Audit List builds it.
        /// </summary>
        private static PersonFieldBag ToPersonField( int id, string nickName, string lastName, int? photoId, int? age, Gender gender, int? recordTypeValueId, AgeClassification ageClassification, int? connectionStatusValueId, bool isBot )
        {
            // A bot's whole name is its last name, so a person's two initials would be one letter;
            // its face takes the first letters of its name's first and last words, as chat draws it.
            // A connection status is a person's, never a bot's.
            var words = isBot ? ( lastName ?? string.Empty ).Split( new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries ) : new string[0];
            var initials = isBot
                ? words.Length == 0 ? string.Empty : $"{words[0].Truncate( 1, false )}{( words.Length > 1 ? words[words.Length - 1].Truncate( 1, false ) : string.Empty )}".ToUpperInvariant()
                : $"{nickName.Truncate( 1, false )}{lastName.Truncate( 1, false )}";

            return new PersonFieldBag
            {
                IdKey = IdHasher.Instance.GetHash( id ),
                NickName = nickName,
                LastName = lastName,
                PhotoUrl = Person.GetPersonPhotoUrl( initials, photoId, age, gender, recordTypeValueId, ageClassification ),
                ConnectionStatus = !isBot && connectionStatusValueId.HasValue ? DefinedValueCache.Get( connectionStatusValueId.Value )?.Value : null
            };
        }

        /// <summary>
        /// Names the platform's ids and drops every case about the person looking.
        /// </summary>
        private static List<CaseRow> ToRows( List<ChatPlatformSyncHelper.ModerationCase> cases, HashSet<Guid> viewerAliases, RockContext rockContext )
        {
            var shown = cases.Where( c => !c.IsAbout( viewerAliases ) ).ToList();
            var people = PeopleByAlias( shown.Select( c => c.SubjectAlias ), rockContext );
            var rooms = RoomsByChannel( shown.Select( c => c.ChannelId ), rockContext );

            return shown
                .Select( c => new CaseRow
                {
                    Key = c.Id.ToString(),
                    OpenedAt = c.OpenedAt.ToOrganizationDateTime(),
                    Subject = people.TryGetValue( c.SubjectAlias, out var person ) ? person : UnknownPerson(),
                    SubjectKind = c.SubjectKind == "message" ? "Message" : "Person",
                    Room = rooms.TryGetValue( c.ChannelId, out var room ) ? room.Name : "A deleted conversation",

                    // A moderator's own removal in chat opens a case nobody reported.
                    Reasons = c.Source == "moderator" && !c.Reports.Any()
                        ? "Removed by a moderator"
                        : string.Join( ", ", c.Reports.Select( r => r.Reason ).Distinct().Select( ReasonLabel ) ),

                    // One report a person a case, so the reports are the people.
                    Reports = c.Reports.Select( r => r.Reporter ).Distinct().Count(),
                    Source = c.Source == "moderator" ? "Moderator" : "Report",
                    Status = StatusLabel( c.Status )
                } )
                .ToList();
        }

        #endregion Methods

        #region Block Actions

        /// <summary>
        /// Gets the cases of the status the person chose. A failed load is an error, never an
        /// empty grid: an empty queue would read as nothing to review.
        /// </summary>
        /// <returns>The grid's rows, or a refusal or error.</returns>
        public override BlockActionResult GetGridData()
        {
            if ( !IsViewer )
            {
                return ActionForbidden( RefusalFor( RequestContext ) );
            }

            var configuration = ChatPlatformConfigurationService.Read();
            if ( !configuration.IsOpenToPeople )
            {
                return ActionBadRequest( NotConfiguredMessage );
            }

            var query = new ChatPlatformSyncHelper.CasesQuery
            {
                Status = FilterStatus == AllStatuses ? null : FilterStatus
            };

            ChatPlatformSyncHelper.ModerationCases cases;

            // The grid asks synchronously, so the list is waited on here, without capturing the
            // request's context, as the token exchange is.
            using ( var timeout = new CancellationTokenSource( ReadTimeout ) )
            {
                cases = ChatPlatformSyncHelper.ReadCasesAsync( configuration, query, timeout.Token ).ConfigureAwait( false ).GetAwaiter().GetResult();
            }

            if ( cases.Failure != null )
            {
                // The failure names a code or a transport error, never the platform's sentence.
                ExceptionLogService.LogException( new InvalidOperationException( "Chat Reports could not be listed: " + cases.Failure ) );
                return ActionInternalServerError( LoadFailedMessage );
            }

            var viewerAliases = AliasesOf( GetCurrentPerson(), RockContext );

            return ActionOk( GetGridBuilder().Build( ToRows( cases.Cases, viewerAliases, RockContext ) ) );
        }

        /// <inheritdoc/>
        public override BlockActionResult CreateGridEntitySet( GridEntitySetBag entitySet )
        {
            return IsViewer ? base.CreateGridEntitySet( entitySet ) : ActionForbidden( RefusalFor( RequestContext ) );
        }

        /// <inheritdoc/>
        public override BlockActionResult CreateGridCommunication( GridCommunicationBag communication )
        {
            return IsViewer ? base.CreateGridCommunication( communication ) : ActionForbidden( RefusalFor( RequestContext ) );
        }

        #endregion Block Actions

        #region Helper Classes

        /// <summary>
        /// One case as the grid shows it.
        /// </summary>
        public class CaseRow
        {
            /// <summary>
            /// Gets or sets the case's id, which opens its page.
            /// </summary>
            public string Key { get; set; }

            /// <summary>
            /// Gets or sets when the case opened, in the organization's time.
            /// </summary>
            public DateTime OpenedAt { get; set; }

            /// <summary>
            /// Gets or sets whom the case is about: the reported person, or the message's author.
            /// </summary>
            public PersonFieldBag Subject { get; set; }

            /// <summary>
            /// Gets or sets Message or Person.
            /// </summary>
            public string SubjectKind { get; set; }

            /// <summary>
            /// Gets or sets the room: a channel's name, or what kind of conversation it is.
            /// </summary>
            public string Room { get; set; }

            /// <summary>
            /// Gets or sets the reasons given, each once.
            /// </summary>
            public string Reasons { get; set; }

            /// <summary>
            /// Gets or sets how many people reported it.
            /// </summary>
            public int Reports { get; set; }

            /// <summary>
            /// Gets or sets Report, or Moderator for a removal a moderator made in chat.
            /// </summary>
            public string Source { get; set; }

            /// <summary>
            /// Gets or sets Open, Dismissed or Action taken.
            /// </summary>
            public string Status { get; set; }
        }

        #endregion Helper Classes
    }
}
