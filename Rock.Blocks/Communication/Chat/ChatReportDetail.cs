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
using System.Linq;
using System.Threading;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Utility.ExtensionMethods;
using Rock.ViewModels.Blocks.Communication.Chat.ChatReportDetail;
using Rock.Web.Cache;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// One chat moderation case: whom it is about, where, each report with what its reporter saw,
    /// what moderators did, and the moderator's actions: remove or restore the message, dismiss
    /// the case or open it again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The chat platform keeps the case and sends ids and snapshots only; every name is Rock's. A
    /// case about the person looking answers as no case at all, for reading and for acting, so
    /// nobody moderates themselves; the platform refuses that act too.
    /// </para>
    /// <para>
    /// Rock's block action endpoint lets a person through with the block's Edit in place of its
    /// View, so reading asks for View itself through the block on the case page, and acting asks
    /// for both View and Edit: View is who may see a case, Edit who may change one.
    /// </para>
    /// </remarks>

    [DisplayName( "Chat Report Detail" )]
    [Category( "Communication > Chat" )]
    [Description( "One chat report's case, with its reports and history, and the moderator's actions on it." )]
    [IconCssClass( "ti ti-flag" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    [Rock.SystemGuid.EntityTypeGuid( "68963F69-E03D-4A20-A2F4-CEB2461770D3" )]
    [Rock.SystemGuid.BlockTypeGuid( "9C2742D3-6C2C-4F29-9253-8DB9F17A6A74" )]
    public class ChatReportDetail : RockBlockType
    {
        #region Fields

        private const string NotAuthorizedMessage = "You are not authorized to view chat reports.";

        private const string NotAllowedToActMessage = "You are not authorized to change chat reports.";

        private const string NotConfiguredMessage = "Chat is not set up for this organization, so there are no reports to show.";

        // The same words for a case that never was, another church's, and one about the person
        // looking, so the page says nothing about a case they may not see.
        private const string NotFoundMessage = "This report could not be found.";

        // Said for any failed call, so nothing the platform says reaches the screen.
        private const string LoadFailedMessage = "The report could not be loaded from chat. Try again in a few minutes.";

        private const string ActFailedMessage = "The report could not be changed in chat. Try again in a few minutes.";

        private const string NotRemovableMessage = "This can't be done to the message now: it was deleted by its author, or it is already removed or restored.";

        private const string ConflictMessage = "Another open report holds this message or person, so this one can't be reopened. Work that one instead.";

        // One call each. An estimate: a case is read in well under a second.
        private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds( 15 );

        /// <summary>
        /// The actions a moderator takes, by the platform's names.
        /// </summary>
        private static readonly HashSet<string> Actions = new HashSet<string> { "remove", "restore", "dismiss", "reopen" };

        private bool? _isViewer;

        #endregion Fields

        #region Properties

        /// <summary>
        /// Whether the person asking may read cases here: this is the block on the case page, and
        /// they may open it through that block, never through the page a request names.
        /// </summary>
        private bool IsViewer => _isViewer ?? ( _isViewer = BlockCache.PageId.HasValue
            && BlockCache.PageId == PageCache.GetId( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL.AsGuid() )
            && ChatSessionHelper.MayOpenStaffPage( BlockCache, GetCurrentPerson(), RockContext ) ).Value;

        /// <summary>
        /// Whether the person may act on a case as well as read it.
        /// </summary>
        private bool MayAct => IsViewer && BlockCache.IsAuthorized( Authorization.EDIT, GetCurrentPerson() );

        #endregion Properties

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            // The chat's token sheet, which the chat's own message parts draw the snapshots with.
            RequestContext.Response.AddCssLink( RequestContext.ResolveRockUrl( "~/Styles/Blocks/Communication/Chat/chat.css" ), true );

            var box = new ChatReportDetailInitializationBox
            {
                ListUrl = ListUrl()
            };

            if ( !IsViewer )
            {
                box.ErrorMessage = NotAuthorizedMessage;
                return box;
            }

            if ( !ChatPlatformConfigurationService.Read().IsConfigured )
            {
                box.ErrorMessage = NotConfiguredMessage;
                return box;
            }

            if ( !long.TryParse( PageParameter( ChatReports.CaseIdParameter ), out var caseId ) )
            {
                box.ErrorMessage = NotFoundMessage;
                return box;
            }

            box.CaseId = caseId;
            box.CanAct = MayAct;

            return box;
        }

        /// <inheritdoc/>
        protected override string RenewSecurityGrantToken()
        {
            return IsViewer ? base.RenewSecurityGrantToken() : string.Empty;
        }

        /// <summary>
        /// The Chat Reports list's address.
        /// </summary>
        private static string ListUrl()
        {
            var page = PageCache.Get( Rock.SystemGuid.Page.CHAT_REPORTS.AsGuid() );

            return page == null ? null : new Rock.Web.PageReference( page.Guid.ToString() ).BuildUrl();
        }

        /// <summary>
        /// Reads a case and keeps it from the person looking where it is about them.
        /// </summary>
        /// <returns>The case, or the result to answer with instead.</returns>
        private (ChatPlatformSyncHelper.ModerationCase Case, BlockActionResult Refusal) ReadVisibleCase( ChatPlatformConfiguration configuration, long caseId )
        {
            ChatPlatformSyncHelper.ModerationCaseRead read;

            using ( var timeout = new CancellationTokenSource( CallTimeout ) )
            {
                read = ChatPlatformSyncHelper.ReadCaseAsync( configuration, caseId, timeout.Token ).ConfigureAwait( false ).GetAwaiter().GetResult();
            }

            if ( read.Failure != null )
            {
                ExceptionLogService.LogException( new InvalidOperationException( "A chat report could not be read: " + read.Failure ) );
                return (null, ActionInternalServerError( LoadFailedMessage ));
            }

            if ( read.Case == null || ChatReports.IsAbout( read.Case, ChatReports.AliasesOf( GetCurrentPerson(), RockContext ) ) )
            {
                return (null, ActionNotFound( NotFoundMessage ));
            }

            return (read.Case, null);
        }

        /// <summary>
        /// A case as its page shows it, every alias named by the person who holds it now.
        /// </summary>
        private ChatReportCaseBag ToBag( ChatPlatformSyncHelper.ModerationCase moderationCase )
        {
            var aliases = new[] { moderationCase.SubjectAlias }
                .Concat( moderationCase.Reports.Select( r => r.Reporter ) )
                .Concat( moderationCase.Events.Where( e => e.ByAlias.HasValue ).Select( e => e.ByAlias.Value ) );
            var people = ChatReports.PeopleByAlias( aliases, RockContext );
            var rooms = ChatReports.RoomsByChannel( new[] { moderationCase.ChannelId }, RockContext );
            var hasRoom = rooms.TryGetValue( moderationCase.ChannelId, out var room );

            // The message's state is the last removal or restore: the case's status stays actioned
            // after a restore, so it cannot say.
            var lastChange = moderationCase.Events.LastOrDefault( e => e.Action == "removed" || e.Action == "restored" );

            return new ChatReportCaseBag
            {
                Id = moderationCase.Id,
                IsMessage = moderationCase.SubjectKind == "message",
                Subject = PersonOf( moderationCase.SubjectAlias, people ),
                Room = hasRoom ? room.Name : "A deleted conversation",
                IsChannel = hasRoom && room.IsChannel,
                Status = ChatReports.StatusLabel( moderationCase.Status ),
                IsOpen = moderationCase.Status == "open",
                Source = moderationCase.Source == "moderator" ? "Moderator" : "Report",
                OpenedAt = moderationCase.OpenedAt,
                IsRemoved = lastChange?.Action == "removed",
                Snapshot = ToMessages( moderationCase.Snapshot, moderationCase.MessageId ),
                Reports = moderationCase.Reports
                    .Select( r => new ChatReportBag
                    {
                        Reporter = PersonOf( r.Reporter, people ),
                        Reason = ChatReports.ReasonLabel( r.Reason ),
                        Note = r.Note,
                        CreatedAt = r.CreatedAt,
                        Snapshot = ToMessages( r.Snapshot, moderationCase.MessageId )
                    } )
                    .ToList(),
                Events = moderationCase.Events
                    .Select( e => new ChatReportEventBag
                    {
                        Action = EventLabel( e.Action ),
                        By = e.ByAlias.HasValue ? PersonOf( e.ByAlias.Value, people ) : ChatReports.UnknownPerson(),
                        At = e.At
                    } )
                    .ToList(),
                RoomBanUrl = hasRoom && room.IsChannel ? RoomBanUrl( moderationCase ) : null,
                BanListUrl = BanListUrl()
            };
        }

        private static Rock.ViewModels.Core.Grid.PersonFieldBag PersonOf( Guid alias, Dictionary<Guid, Rock.ViewModels.Core.Grid.PersonFieldBag> people )
        {
            return people.TryGetValue( alias, out var person ) ? person : ChatReports.UnknownPerson();
        }

        /// <summary>
        /// A moderator's act as the case's history says it.
        /// </summary>
        private static string EventLabel( string action )
        {
            switch ( action )
            {
                case "removed":
                    return "Removed the message";

                case "restored":
                    return "Restored the message";

                case "dismissed":
                    return "Dismissed the report";

                case "reopened":
                    return "Reopened the report";

                default:
                    return action;
            }
        }

        /// <summary>
        /// A snapshot as the chat's parts draw it, oldest first as a conversation reads. The
        /// platform keeps it newest first. The structured parts go on as the chat wrote them,
        /// since the chat's own parts read them; a file is its summary only, never a link.
        /// </summary>
        private static List<ChatReportMessageBag> ToMessages( JArray snapshot, long? subjectMessageId )
        {
            if ( snapshot == null )
            {
                return new List<ChatReportMessageBag>();
            }

            return snapshot
                .OfType<JObject>()
                .Reverse()
                .Select( row =>
                {
                    var id = row["id"]?.Type == JTokenType.Integer ? ( long ) row["id"] : 0;
                    var isShown = row["deleted_at"]?.Type != JTokenType.String && ( ( string ) row["visibility"] ?? "visible" ) == "visible";

                    return new ChatReportMessageBag
                    {
                        Id = id,
                        SenderName = $"{( string ) row["sender_nick_name"]} {( string ) row["sender_last_name"]}".Trim(),
                        CreatedAt = ReadTime( row["created_at"] ),
                        Text = isShown ? ( string ) row["body"] : ( ( string ) row["visibility_notice"] ?? "This message was deleted." ),
                        IsSubject = subjectMessageId.HasValue && id == subjectMessageId.Value,
                        PiecesJson = isShown ? JsonOf( row["pieces"] ) : null,
                        BlocksJson = isShown ? JsonOf( row["blocks"] ) : null,
                        AttachmentsJson = isShown ? JsonOf( row["attachments"] ) : null
                    };
                } )
                .ToList();
        }

        private static string JsonOf( JToken token )
        {
            return token == null || token.Type == JTokenType.Null ? null : token.ToString( Formatting.None );
        }

        private static DateTimeOffset? ReadTime( JToken token )
        {
            var value = token != null && token.Type == JTokenType.String ? ( string ) token : null;

            return value != null && DateTimeOffset.TryParse( value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed ) ? parsed : ( DateTimeOffset? ) null;
        }

        /// <summary>
        /// Where the subject is banned from the room: their membership's own screen, where the
        /// room's ban is set, or the room's group where they hold no membership of it.
        /// </summary>
        private string RoomBanUrl( ChatPlatformSyncHelper.ModerationCase moderationCase )
        {
            var group = new GroupService( RockContext ).Queryable()
                .Where( g => g.Guid == moderationCase.ChannelId )
                .Select( g => new { g.Id } )
                .FirstOrDefault();
            if ( group == null )
            {
                return null;
            }

            var subjectPersonId = new PersonAliasService( RockContext ).Queryable()
                .Where( a => a.Guid == moderationCase.SubjectAlias )
                .Select( a => ( int? ) a.PersonId )
                .FirstOrDefault();
            var memberId = subjectPersonId.HasValue
                ? new GroupMemberService( RockContext ).Queryable()
                    .Where( m => m.GroupId == group.Id && m.PersonId == subjectPersonId.Value )
                    .Select( m => ( int? ) m.Id )
                    .FirstOrDefault()
                : null;

            if ( memberId.HasValue )
            {
                return new Rock.Web.PageReference( Rock.SystemGuid.Page.GROUP_MEMBER_DETAIL_GROUP_VIEWER, new Dictionary<string, string>
                {
                    ["GroupMemberId"] = memberId.Value.ToString(),
                    ["GroupId"] = group.Id.ToString()
                } ).BuildUrl();
            }

            return new Rock.Web.PageReference( Rock.SystemGuid.Page.GROUP_VIEWER, new Dictionary<string, string> { ["GroupId"] = group.Id.ToString() } ).BuildUrl();
        }

        /// <summary>
        /// The Chat Ban List's screen, where a person is banned from chat altogether.
        /// </summary>
        private string BanListUrl()
        {
            var banListGuid = Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid();
            var groupId = new GroupService( RockContext ).Queryable()
                .Where( g => g.Guid == banListGuid )
                .Select( g => ( int? ) g.Id )
                .FirstOrDefault();

            return groupId.HasValue
                ? new Rock.Web.PageReference( Rock.SystemGuid.Page.GROUP_VIEWER, new Dictionary<string, string> { ["GroupId"] = groupId.Value.ToString() } ).BuildUrl()
                : null;
        }

        #endregion Methods

        #region Block Actions

        /// <summary>
        /// Gets one case as its page shows it.
        /// </summary>
        /// <param name="caseId">The case.</param>
        /// <returns>The case, or a refusal or error.</returns>
        [BlockAction]
        public BlockActionResult GetCase( long caseId )
        {
            if ( !IsViewer )
            {
                return ActionForbidden( NotAuthorizedMessage );
            }

            var configuration = ChatPlatformConfigurationService.Read();
            if ( !configuration.IsConfigured )
            {
                return ActionBadRequest( NotConfiguredMessage );
            }

            var read = ReadVisibleCase( configuration, caseId );

            return read.Refusal ?? ActionOk( ToBag( read.Case ) );
        }

        /// <summary>
        /// Acts on one case as the person asking, and answers the case as it is after.
        /// </summary>
        /// <param name="caseId">The case.</param>
        /// <param name="action">remove, restore, dismiss or reopen.</param>
        /// <returns>The case after the act, or a refusal or error.</returns>
        /// <remarks>
        /// The case is read first, so one about the person asking is refused as no case before
        /// anything changes; the platform refuses it again by the acting alias.
        /// </remarks>
        [BlockAction]
        public BlockActionResult Act( long caseId, string action )
        {
            if ( !IsViewer )
            {
                return ActionForbidden( NotAuthorizedMessage );
            }

            if ( !MayAct )
            {
                return ActionForbidden( NotAllowedToActMessage );
            }

            if ( action == null || !Actions.Contains( action ) )
            {
                return ActionBadRequest( "That is not something a moderator can do to a report." );
            }

            var configuration = ChatPlatformConfigurationService.Read();
            if ( !configuration.IsConfigured )
            {
                return ActionBadRequest( NotConfiguredMessage );
            }

            var read = ReadVisibleCase( configuration, caseId );
            if ( read.Refusal != null )
            {
                return read.Refusal;
            }

            var moderatorAlias = GetCurrentPerson().PrimaryAlias?.Guid;
            if ( !moderatorAlias.HasValue )
            {
                return ActionForbidden( NotAllowedToActMessage );
            }

            ChatPlatformSyncHelper.ModerationCaseRead acted;

            using ( var timeout = new CancellationTokenSource( CallTimeout ) )
            {
                acted = ChatPlatformSyncHelper.ActOnCaseAsync( configuration, caseId, action, moderatorAlias.Value, timeout.Token ).ConfigureAwait( false ).GetAwaiter().GetResult();
            }

            switch ( acted.RefusalCode )
            {
                case null:
                    break;

                case "rpc.case_not_found":
                    return ActionNotFound( NotFoundMessage );

                case "rpc.not_removable":
                    return ActionBadRequest( NotRemovableMessage );

                case "rpc.case_conflict":
                    return ActionBadRequest( ConflictMessage );

                default:
                    ExceptionLogService.LogException( new InvalidOperationException( "A chat report could not be changed: " + acted.Failure ) );
                    return ActionInternalServerError( ActFailedMessage );
            }

            if ( acted.Failure != null )
            {
                ExceptionLogService.LogException( new InvalidOperationException( "A chat report could not be changed: " + acted.Failure ) );
                return ActionInternalServerError( ActFailedMessage );
            }

            // The platform answers absent for a case gone between the read and the act.
            return acted.Case == null ? ActionNotFound( NotFoundMessage ) : ActionOk( ToBag( acted.Case ) );
        }

        #endregion Block Actions
    }
}
