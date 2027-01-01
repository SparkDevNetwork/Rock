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
    /// One chat moderation case: whom it is about, where, the conversation its first reporter saw,
    /// each report, what moderators did, and the moderator's actions: remove or restore the
    /// message, dismiss the case, or ban its person from chat on Rock's Chat Ban List.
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

        private const string NotAllowedToActMessage = "You are not authorized to change chat reports.";

        private const string NotConfiguredMessage = "Chat is not set up for this organization, so there are no reports to show.";

        // The same words for a case that never was, another church's, and one about the person
        // looking, so the page says nothing about a case they may not see.
        private const string NotFoundMessage = "This report could not be found.";

        // Said for any failed call, so nothing the platform says reaches the screen.
        private const string LoadFailedMessage = "The report could not be loaded from chat. Try again in a few minutes.";

        private const string ActFailedMessage = "The report could not be changed in chat. Try again in a few minutes.";

        private const string FileGoneMessage = "This file is no longer kept.";

        private const string FileFailedMessage = "This file could not be opened. Try again in a few minutes.";

        private const string NotRemovableMessage = "This can't be done to the message now: it was deleted by its author, or it is already removed or restored.";

        private const string AlreadyRemovedMessage = "This message is already removed, under another report. Find it under Chat Reports.";

        private const string RemovedElsewhereMessage = "This message was last removed under another report, so it can only be restored from that one. Find it under Chat Reports.";

        // One call each. An estimate: a case is read in well under a second.
        private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds( 15 );

        /// <summary>
        /// The actions a moderator takes, by the platform's names.
        /// </summary>
        private static readonly HashSet<string> Actions = new HashSet<string> { "remove", "restore", "dismiss" };

        private bool? _isViewer;

        #endregion Fields

        #region Properties

        /// <summary>
        /// Whether the person asking may read cases here: this is the block on the case page, and
        /// they may open it through that block, never through the page a request names.
        /// </summary>
        private bool IsViewer => _isViewer ?? ( _isViewer = BlockCache.PageId.HasValue
            && BlockCache.PageId == PageCache.GetId( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL.AsGuid() )
            && ChatSessionHelper.MayOpenStaffPage( BlockCache, RequestContext, RockContext ) ).Value;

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
                box.ErrorMessage = ChatReports.RefusalFor( RequestContext );
                return box;
            }

            if ( !ChatPlatformConfigurationService.Read().IsOpenToPeople )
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

            if ( read.Case == null || read.Case.IsAbout( ChatReports.AliasesOf( GetCurrentPerson(), RockContext ) ) )
            {
                return (null, ActionNotFound( NotFoundMessage ));
            }

            return (read.Case, null);
        }

        /// <summary>
        /// The one conversation a case shows: what the first reporter saw, so the case is judged as
        /// it was first brought; a moderator's first removal keeps its own where nobody reported.
        /// </summary>
        private static JArray ConversationOf( ChatPlatformSyncHelper.ModerationCase moderationCase )
        {
            return moderationCase.Reports.Select( r => r.Snapshot ).FirstOrDefault( s => s != null && s.Count > 0 )
                ?? moderationCase.Snapshot;
        }

        /// <summary>
        /// The message a case is about, as a snapshot kept it, or null where it kept none.
        /// </summary>
        private static JObject SubjectOf( ChatPlatformSyncHelper.ModerationCase moderationCase, JArray snapshot )
        {
            return ( snapshot ?? new JArray() )
                .OfType<JObject>()
                .FirstOrDefault( row => moderationCase.MessageId.HasValue && row["id"]?.Type == JTokenType.Integer && ( long ) row["id"] == moderationCase.MessageId.Value );
        }

        /// <summary>
        /// The message as a moderator last removed it, where its author edited it since the
        /// conversation was kept: restoring brings those words back. Null where they are the same.
        /// </summary>
        private static JObject RemovedMessageOf( ChatPlatformSyncHelper.ModerationCase moderationCase )
        {
            var kept = SubjectOf( moderationCase, ConversationOf( moderationCase ) );
            var removed = SubjectOf( moderationCase, moderationCase.Events.LastOrDefault( e => e.Action == "removed" )?.Snapshot );

            return kept == null || removed == null || IsSameEdit( kept, removed ) ? null : removed;
        }

        /// <summary>
        /// Whether two kept copies of one message hold the same words: it was not edited in between.
        /// </summary>
        private static bool IsSameEdit( JObject one, JObject other )
        {
            return ( string ) one["edited_at"] == ( string ) other["edited_at"];
        }

        /// <summary>
        /// Whether a snapshot's message was there to be seen when it was kept.
        /// </summary>
        private static bool IsShown( JObject message )
        {
            return message["deleted_at"]?.Type != JTokenType.String && ( ( string ) message["visibility"] ?? "visible" ) == "visible";
        }

        /// <summary>
        /// A file the page shows with the message a case is about, its own or one it forwards, or
        /// null for any other: the messages before it keep only their files' names.
        /// </summary>
        private static JObject FileOf( ChatPlatformSyncHelper.ModerationCase moderationCase, Guid fileId )
        {
            var message = SubjectOf( moderationCase, ConversationOf( moderationCase ) );

            if ( message == null || !IsShown( message ) )
            {
                return null;
            }

            var forwarded = message["quoted"] as JObject;
            var files = ( message["attachments"] as JArray ?? new JArray() )
                .Concat( ( string ) forwarded?["kind"] == "forward" ? forwarded["attachments"] as JArray ?? new JArray() : new JArray() );

            return files.OfType<JObject>().FirstOrDefault( file => Guid.TryParse( ( string ) file["id"], out var id ) && id == fileId );
        }

        /// <summary>
        /// A case as its page shows it, every alias named by the person who holds it now and every
        /// time the organization's, as the Chat Reports list shows them.
        /// </summary>
        private ChatReportCaseBag ToBag( ChatPlatformSyncHelper.ModerationCase moderationCase )
        {
            var conversation = ConversationOf( moderationCase );
            var removedMessage = RemovedMessageOf( moderationCase );
            var bans = BansSince( moderationCase );
            var aliases = new[] { moderationCase.SubjectAlias }
                .Concat( moderationCase.Reports.Select( r => r.Reporter ) )
                .Concat( moderationCase.Events.Where( e => e.ByAlias.HasValue ).Select( e => e.ByAlias.Value ) )
                .Concat( bans.Where( b => b.ByAlias.HasValue ).Select( b => b.ByAlias.Value ) )
                .Concat( SenderAliases( conversation ) )
                .Concat( moderationCase.Writers )
                .Concat( new[] { moderationCase.BotPost?.ActorAlias }.Where( a => a.HasValue ).Select( a => a.Value ) );
            var people = ChatReports.PeopleByAlias( aliases, RockContext );
            var rooms = ChatReports.RoomsByChannel( new[] { moderationCase.ChannelId }, RockContext );
            var hasRoom = rooms.TryGetValue( moderationCase.ChannelId, out var room );

            // The message's state is the last removal or restore: the case's status stays actioned
            // after a restore, so it cannot say.
            var lastChange = moderationCase.Events.LastOrDefault( e => e.Action == "removed" || e.Action == "restored" );
            var isRemoved = lastChange?.Action == "removed";

            // The case is handled by its own last act. A ban from chat is in its history but acts
            // on the person, not the case, so the case stays open until a moderator answers it.
            var lastAct = moderationCase.Events.LastOrDefault( e => EventLabel( e.Action ) != null );

            // The message as a removal hid it, where the conversation does not show those words, for its line of the history.
            var shown = new[] { SubjectOf( moderationCase, conversation ), removedMessage }.Where( m => m != null ).ToList();
            ChatReportMessageBag HiddenBy( JArray snapshot )
            {
                var message = SubjectOf( moderationCase, snapshot );

                return message == null || shown.Any( m => IsSameEdit( m, message ) ) ? null : ToMessages( new JArray( message ), moderationCase.MessageId, people ).Single();
            }

            var events = moderationCase.Events
                .Where( e => EventLabel( e.Action ) != null )
                .Select( e => new ChatReportEventBag
                {
                    Action = EventLabel( e.Action ),
                    By = e.ByAlias.HasValue ? PersonOf( e.ByAlias.Value, people ) : ChatReports.UnknownPerson(),
                    At = e.At.ToOrganizationDateTime(),
                    RemovedMessage = HiddenBy( e.Snapshot )
                } )
                .Concat( bans.Select( b => new ChatReportEventBag
                {
                    Action = "Banned",
                    By = b.ByAlias.HasValue ? PersonOf( b.ByAlias.Value, people ) : ChatReports.UnknownPerson(),
                    At = b.At
                } ) )
                .OrderBy( e => e.At )
                .ToList();

            return new ChatReportCaseBag
            {
                Id = moderationCase.Id,
                IsMessage = moderationCase.SubjectKind == "message",
                Subject = PersonOf( moderationCase.SubjectAlias, people ),
                SubjectUrl = ProfileUrl( moderationCase.SubjectAlias ),
                Room = hasRoom ? room.Name : "A deleted conversation",
                IsChannel = hasRoom && room.IsChannel,
                Status = StatusOf( moderationCase.Status, isRemoved ),
                IsOpen = moderationCase.Status == "open",
                IsFromModerator = moderationCase.Source == "moderator",
                OpenedAt = moderationCase.OpenedAt.ToOrganizationDateTime(),
                IsRemoved = isRemoved,
                Snapshot = ToMessages( conversation, moderationCase.MessageId, people ),
                RemovedMessage = removedMessage == null ? null : ToMessages( new JArray( removedMessage ), moderationCase.MessageId, people ).Single(),
                Reports = moderationCase.Reports
                    .Select( r => new ChatReportBag
                    {
                        Reporter = PersonOf( r.Reporter, people ),
                        Reason = ChatReports.ReasonLabel( r.Reason ),
                        Note = r.Note,
                        CreatedAt = r.CreatedAt.ToOrganizationDateTime()
                    } )
                    .ToList(),
                Events = events,
                HandledBy = lastAct == null ? null : lastAct.ByAlias.HasValue ? PersonOf( lastAct.ByAlias.Value, people ) : ChatReports.UnknownPerson(),
                HandledAt = lastAct?.At.ToOrganizationDateTime(),
                BotPostedBy = BotPostedBy( moderationCase, people ),
                BanListUrl = BanListUrl( moderationCase.SubjectAlias, moderationCase.Id )
            };
        }

        /// <summary>
        /// For a message posted as a bot, who really wrote it, as the moderator reads it: the case
        /// page is opened only by those who moderate chat, the one place the hidden poster is told.
        /// </summary>
        private static string BotPostedBy( ChatPlatformSyncHelper.ModerationCase moderationCase, Dictionary<Guid, Rock.ViewModels.Core.Grid.PersonFieldBag> people )
        {
            // Every alias of one person finds the same person, so a writer is named once whichever
            // alias they wrote under; someone Rock no longer has is told apart by their alias.
            (string Key, string Name) PersonNamed( Guid alias )
            {
                return people.TryGetValue( alias, out var person )
                    ? (person.IdKey, $"{person.NickName} {person.LastName}".Trim())
                    : (alias.ToString(), ChatReports.UnknownPerson().NickName);
            }

            return moderationCase.BotPostedBy( PersonNamed, id => WorkflowTypeCache.Get( id )?.Name );
        }

        private static Rock.ViewModels.Core.Grid.PersonFieldBag PersonOf( Guid alias, Dictionary<Guid, Rock.ViewModels.Core.Grid.PersonFieldBag> people )
        {
            return people.TryGetValue( alias, out var person ) ? person : ChatReports.UnknownPerson();
        }

        /// <summary>
        /// Where the case stands, in plain words: a removal holds until a restore, so an actioned
        /// case reads Removed or Restored by what became of the message.
        /// </summary>
        private static string StatusOf( string status, bool isRemoved )
        {
            switch ( status )
            {
                case "open":
                    return "Open";

                case "dismissed":
                    return "Dismissed";

                case "actioned":
                    return isRemoved ? "Removed" : "Restored";

                default:
                    return ChatReports.StatusLabel( status );
            }
        }

        /// <summary>
        /// A moderator's act as the case's history says it, or null for one the page leaves out:
        /// a reopen, which the page no longer offers, kept by older cases.
        /// </summary>
        private static string EventLabel( string action )
        {
            switch ( action )
            {
                case "removed":
                    return "Removed";

                case "restored":
                    return "Restored";

                case "dismissed":
                    return "Dismissed";

                default:
                    return null;
            }
        }

        /// <summary>
        /// Each time the case's person was put on the Chat Ban List since the case opened, and who
        /// put them there. A ban is Rock's own act on its own list, so Rock's record of it is the
        /// history; the chat platform never hears which case it answered.
        /// </summary>
        private List<(DateTime At, Guid? ByAlias)> BansSince( ChatPlatformSyncHelper.ModerationCase moderationCase )
        {
            var banListGuid = Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid();
            var opened = moderationCase.OpenedAt.ToOrganizationDateTime();
            var personId = new PersonAliasService( RockContext ).Queryable()
                .Where( a => a.Guid == moderationCase.SubjectAlias )
                .Select( a => ( int? ) a.PersonId )
                .FirstOrDefault();

            if ( !personId.HasValue )
            {
                return new List<(DateTime At, Guid? ByAlias)>();
            }

            return new GroupMemberService( RockContext ).Queryable().AsNoTracking()
                .Where( m => m.Group.Guid == banListGuid
                    && m.PersonId == personId.Value
                    && m.CreatedDateTime.HasValue
                    && m.CreatedDateTime >= opened )
                .Select( m => new { m.CreatedDateTime, By = ( Guid? ) m.CreatedByPersonAlias.Guid } )
                .ToList()
                .Select( m => (m.CreatedDateTime.Value, m.By) )
                .ToList();
        }

        /// <summary>
        /// The person's profile, or null where Rock no longer has them.
        /// </summary>
        private string ProfileUrl( Guid alias )
        {
            var personId = new PersonAliasService( RockContext ).Queryable()
                .Where( a => a.Guid == alias )
                .Select( a => ( int? ) a.PersonId )
                .FirstOrDefault();

            return personId.HasValue
                ? new Rock.Web.PageReference( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES, new Dictionary<string, string> { ["PersonId"] = personId.Value.ToString() } ).BuildUrl()
                : null;
        }

        /// <summary>
        /// The aliases a snapshot's messages were sent under, for their photos.
        /// </summary>
        private static IEnumerable<Guid> SenderAliases( JArray snapshot )
        {
            return ( snapshot ?? new JArray() )
                .OfType<JObject>()
                .Select( row => Guid.TryParse( ( string ) row["person_alias_guid"], out var alias ) ? alias : ( Guid? ) null )
                .Where( alias => alias.HasValue )
                .Select( alias => alias.Value );
        }

        /// <summary>
        /// A snapshot as the page draws it, oldest first as a conversation reads. The platform
        /// keeps it newest first. The name is the one members saw; the photo is Rock's. The
        /// structured parts go on as the chat wrote them, since the chat's own parts read them; a
        /// file is its summary only, never a link. A forward's card goes too, since its words are
        /// not the forward's own and the moderator must see what was forwarded.
        /// </summary>
        private static List<ChatReportMessageBag> ToMessages( JArray snapshot, long? subjectMessageId, Dictionary<Guid, Rock.ViewModels.Core.Grid.PersonFieldBag> people )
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
                    var isShown = IsShown( row );
                    var sender = Guid.TryParse( ( string ) row["person_alias_guid"], out var alias ) && people.TryGetValue( alias, out var person ) ? person : null;

                    return new ChatReportMessageBag
                    {
                        Id = id,
                        SenderName = $"{( string ) row["sender_nick_name"]} {( string ) row["sender_last_name"]}".Trim(),
                        SenderPhotoUrl = sender?.PhotoUrl,
                        CreatedAt = ReadTime( row["created_at"] )?.ToOrganizationDateTime(),
                        Text = isShown ? ( string ) row["body"] : ( ( string ) row["visibility_notice"] ?? "This message was deleted." ),
                        IsSubject = subjectMessageId.HasValue && id == subjectMessageId.Value,
                        IsBot = row["sender_is_bot"]?.Type == JTokenType.Boolean && ( bool ) row["sender_is_bot"],
                        PiecesJson = isShown ? JsonOf( row["pieces"] ) : null,
                        BlocksJson = isShown ? JsonOf( row["blocks"] ) : null,
                        AttachmentsJson = isShown ? JsonOf( row["attachments"] ) : null,
                        QuotedJson = isShown ? ForwardCardJson( row["quoted"] ) : null
                    };
                } )
                .ToList();
        }

        /// <summary>
        /// The message a forward carries, as the chat's forward card draws it, without where the
        /// original opens: the case page is no room it could open in. Null for any other message,
        /// a quote of the same room included, as the page draws no quote.
        /// </summary>
        private static string ForwardCardJson( JToken quoted )
        {
            if ( !( quoted is JObject card ) || ( string ) card["kind"] != "forward" )
            {
                return null;
            }

            var drawn = ( JObject ) card.DeepClone();
            drawn.Remove( "channel_id" );
            drawn.Remove( "parent_id" );

            return drawn.ToString( Formatting.None );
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
        /// Rock's new member screen for the Chat Ban List with the case's person chosen, where a
        /// moderator bans them from chat altogether by saving; Save and Cancel both come back to
        /// the case. Keys rather than ids, so a site that refuses predictable ids opens it too.
        /// </summary>
        /// <param name="subjectAlias">The alias the case is about.</param>
        /// <param name="caseId">The case, to come back to.</param>
        /// <returns>The address, or null where Rock has no such list or page, where the viewer may not manage that list, or for a bot, which is never a member of chat to ban.</returns>
        private string BanListUrl( Guid subjectAlias, long caseId )
        {
            var banList = new GroupService( RockContext ).Get( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid() );
            var viewer = RequestContext.CurrentPerson;
            var mayBan = banList != null && ( banList.IsAuthorized( Authorization.MANAGE_MEMBERS, viewer ) || banList.IsAuthorized( Authorization.EDIT, viewer ) );

            if ( !mayBan || PageCache.Get( Rock.SystemGuid.Page.CHAT_BAN.AsGuid() ) == null )
            {
                return null;
            }

            var parameters = new Dictionary<string, string>
            {
                ["GroupMemberId"] = "0",
                ["GroupId"] = Rock.Utility.IdHasher.Instance.GetHash( banList.Id )
            };

            // Someone Rock no longer has opens the screen with nobody chosen, as a plain add does.
            var personId = new PersonAliasService( RockContext ).Queryable()
                .Where( a => a.Guid == subjectAlias )
                .Select( a => ( int? ) a.PersonId )
                .FirstOrDefault();
            if ( personId.HasValue && new ChatBotService( RockContext ).IsBotPerson( personId.Value ) )
            {
                return null;
            }

            if ( personId.HasValue )
            {
                parameters["PersonId"] = Rock.Utility.IdHasher.Instance.GetHash( personId.Value );
            }

            var caseUrl = ChatReports.CaseUrl( caseId.ToString() );
            if ( caseUrl != null )
            {
                parameters["returnUrl"] = caseUrl;
            }

            return new Rock.Web.PageReference( Rock.SystemGuid.Page.CHAT_BAN, parameters ).BuildUrl();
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
                return ActionForbidden( ChatReports.RefusalFor( RequestContext ) );
            }

            var configuration = ChatPlatformConfigurationService.Read();
            if ( !configuration.IsOpenToPeople )
            {
                return ActionBadRequest( NotConfiguredMessage );
            }

            var read = ReadVisibleCase( configuration, caseId );

            return read.Refusal ?? ActionOk( ToBag( read.Case ) );
        }

        /// <summary>
        /// Gives a link to one file of a case, for the press that asked, to somebody who may read
        /// the case now.
        /// </summary>
        /// <param name="caseId">The case.</param>
        /// <param name="fileId">The file.</param>
        /// <returns>The link, which opens a photo and downloads any other file, or a refusal or error.</returns>
        [BlockAction]
        public BlockActionResult GetFileLink( long caseId, Guid fileId )
        {
            if ( !IsViewer )
            {
                return ActionForbidden( ChatReports.RefusalFor( RequestContext ) );
            }

            var configuration = ChatPlatformConfigurationService.Read();
            if ( !configuration.IsOpenToPeople )
            {
                return ActionBadRequest( NotConfiguredMessage );
            }

            var read = ReadVisibleCase( configuration, caseId );
            if ( read.Refusal != null )
            {
                return read.Refusal;
            }

            var file = FileOf( read.Case, fileId );
            if ( file == null )
            {
                return ActionNotFound( FileGoneMessage );
            }

            using ( var timeout = new CancellationTokenSource( CallTimeout ) )
            {
                var signed = ChatPlatformSyncHelper.TransportFor( configuration ).SignCaseFileAsync( fileId, timeout.Token ).ConfigureAwait( false ).GetAwaiter().GetResult();

                if ( signed.IsGone )
                {
                    return ActionNotFound( FileGoneMessage );
                }

                if ( signed.Failure != null )
                {
                    ExceptionLogService.LogException( new InvalidOperationException( "A chat report's file could not be opened: " + signed.Failure ) );
                    return ActionInternalServerError( FileFailedMessage );
                }

                return ActionOk( ( string ) file["kind"] == "image"
                    ? signed.Link
                    : $"{signed.Link}&download={Uri.EscapeDataString( ( string ) file["name"] ?? string.Empty )}" );
            }
        }

        /// <summary>
        /// Acts on one case as the person asking, and answers the case as it is after.
        /// </summary>
        /// <param name="caseId">The case.</param>
        /// <param name="action">remove, restore or dismiss.</param>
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
                return ActionForbidden( ChatReports.RefusalFor( RequestContext ) );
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
            if ( !configuration.IsOpenToPeople )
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
                    return ActionBadRequest( action == "remove" ? AlreadyRemovedMessage : RemovedElsewhereMessage );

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
