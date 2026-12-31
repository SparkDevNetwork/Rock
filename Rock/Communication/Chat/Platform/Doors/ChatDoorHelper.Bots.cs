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
using System.Collections.Specialized;
using System.Data.Entity;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatBots;
using Rock.Web;
using Rock.Web.Cache;

using BotPost = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.BotPost;
using BotWorkflowPost = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.BotWorkflowPost;

namespace Rock.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// The chat bot doors: what the Chat Bots page reads and does, and the workflow action's post
    /// as a bot. Rock decides every right here under Rock security, then makes the platform's call
    /// under the church's sync credential, naming the signed-in person so the platform starts every
    /// read from what they can read and posts only where they could post themselves.
    /// </summary>
    /// <remarks>
    /// A partial of its own because the bot doors share nothing with the membership doors but the
    /// workflow post's wait, and the page is their only caller besides the action. The rules a
    /// person's rights come to, the answer a viewer may see, and the workflow rows are separate
    /// methods so each is decided in one place and tested without the platform.
    /// </remarks>
    internal static partial class ChatDoorHelper
    {
        #region Bot sentences

        // Said for a bot that is gone or that the person may not see alike, so a key tells nothing.
        internal const string BotNotFoundMessage = "That bot could not be found.";

        internal const string BotNotAllowedMessage = "You are not allowed to do that with this bot.";

        internal const string BotNameRequiredMessage = "A bot needs a name.";

        internal const string BotNotSavedMessage = "The bot could not be saved.";

        // Said for any call that failed, so nothing but a refusal's own sentence reaches the screen.
        internal const string BotUnreachableMessage = "Chat could not be reached. Try again in a few minutes.";

        // Said where a post or an edit went out and its answer never came back: told only to try
        // again, a person would post it twice.
        internal const string BotPostLostMessage = "We could not tell whether that went through. Look at the posts above before trying again.";

        internal const string BotOffMessageFormat = "{0} is turned off. Turn it on to post.";

        internal const string SenderAndBotMessage = "Choose a sender or a bot, not both.";

        // The words for each refusal a bot call can meet, said the same on the page and in the
        // workflow action. The platform's own sentences are written for someone posting as
        // themselves in chat, so a bot's are kept here, once; never the platform's log text.
        private static readonly Dictionary<string, string> BotRefusalSentences = new Dictionary<string, string>
        {
            ["authz.not_member"] = "You can't post in that channel.",
            ["authz.sender_not_allowed"] = "The bot can't post in that channel.",
            ["authz.no_mention_all_right"] = "A bot can't mention everyone.",
            ["rpc.channel_not_found"] = "That channel no longer exists.",
            ["rpc.rate_limited"] = "Too many posts too quickly. Wait a moment and try again.",
            ["rpc.word_not_allowed"] = "This post has a word that isn't allowed in chat. Change it and try again.",
            ["rpc.bad_body"] = "A post needs some words, up to 5,000 characters.",
            ["rpc.bad_request"] = "That could not be done as asked.",
            ["rpc.message_not_found"] = "That post no longer exists.",
            ["rpc.message_deleted"] = "That post was deleted.",
            ["rpc.message_hidden"] = "That post was hidden by a moderator, so it can't be changed.",
            ["rpc.not_editable"] = "This post can't be edited.",
            ["rpc.read_only"] = "Chat is read only right now. You can read posts but not post.",
            ["rpc.maintenance"] = "Chat is down for maintenance. Try again soon."
        };

        /// <summary>
        /// The codes Rock's own security roles are named with.
        /// </summary>
        private static readonly Regex RoleCode = new Regex( "^(RSR|APP|WEB) - ", RegexOptions.Compiled );

        // Every page call's wait, the platform's own reads well under it.
        private static readonly TimeSpan BotCallWait = TimeSpan.FromSeconds( 10 );

        #endregion Bot sentences

        #region Rights

        /// <summary>
        /// What one person may do with one bot, once Rock security and chat's own gates are asked.
        /// </summary>
        internal sealed class BotRights
        {
            /// <summary>
            /// Reads the bot's posts in channels they can read, and its card.
            /// </summary>
            public bool CanView { get; set; }

            /// <summary>
            /// Posts as it where they could post themselves, and sees who posted each post.
            /// </summary>
            public bool CanPost { get; set; }

            /// <summary>
            /// Changes it, turns it on or off, and sees the workflows posting as it.
            /// </summary>
            public bool CanEdit { get; set; }
        }

        /// <summary>
        /// What Rock security and chat's gates come to. Post is held only by someone chat itself lets
        /// in: a person banned from chat or under its age gate who holds Post sees the bot as a
        /// viewer does, or the page would be a way to post around the gates. Edit and Post each imply
        /// View, since nobody changes or speaks as what they cannot see.
        /// </summary>
        /// <param name="mayView">Whether Rock security grants View.</param>
        /// <param name="mayPost">Whether Rock security grants Post.</param>
        /// <param name="mayEdit">Whether Rock security grants Edit.</param>
        /// <param name="posterGate">Chat's session gate for the person.</param>
        /// <returns>The rights.</returns>
        internal static BotRights RightsFrom( bool mayView, bool mayPost, bool mayEdit, ChatMintGate posterGate )
        {
            return new BotRights
            {
                CanView = mayView || mayPost || mayEdit,
                CanPost = mayPost && posterGate == ChatMintGate.Ok,
                CanEdit = mayEdit
            };
        }

        /// <summary>
        /// One person's rights on one bot.
        /// </summary>
        /// <param name="bot">The bot.</param>
        /// <param name="person">The person, or null for nobody signed in.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context the gates read in.</param>
        /// <returns>The rights.</returns>
        internal static BotRights BotRightsOf( ChatBot bot, Person person, ChatSessionContext context, RockContext rockContext )
        {
            return BotRightsOf( bot, person, PosterGateOf( person, context, rockContext ) );
        }

        /// <summary>
        /// One person's rights on one bot, with chat's gates for the person asked through the one
        /// answer given, so a page of many bots asks them once.
        /// </summary>
        /// <param name="bot">The bot.</param>
        /// <param name="person">The person, or null for nobody signed in.</param>
        /// <param name="posterGate">Chat's session gate for the person, asked only when first needed.</param>
        /// <returns>The rights.</returns>
        internal static BotRights BotRightsOf( ChatBot bot, Person person, Lazy<ChatMintGate> posterGate )
        {
            if ( person == null )
            {
                return new BotRights();
            }

            var mayPost = bot.IsAuthorized( ChatBot.PostAction, person );

            // The gates read the database, so they run only for someone who would post.
            var gate = mayPost ? posterGate.Value : ChatMintGate.SignInRequired;

            return RightsFrom( bot.IsAuthorized( Authorization.VIEW, person ), mayPost, bot.IsAuthorized( Authorization.EDIT, person ), gate );
        }

        /// <summary>
        /// Chat's session gate for the person, asked once when first read: it depends on the person
        /// alone, whatever bot asks.
        /// </summary>
        private static Lazy<ChatMintGate> PosterGateOf( Person person, ChatSessionContext context, RockContext rockContext )
        {
            return new Lazy<ChatMintGate>( () => ChatSessionHelper.Evaluate( person, context, rockContext ).Gate );
        }

        /// <summary>
        /// Whether the person may make a bot: Edit as a new bot would inherit it from the bot
        /// entity type's rules.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <returns>Whether they may.</returns>
        internal static bool MayCreateBot( Person person )
        {
            return person != null && new ChatBot().IsAuthorized( Authorization.EDIT, person );
        }

        /// <summary>
        /// The key Rock's security dialog opens a bot by, where who may post as it is changed, or
        /// null for a person that dialog would refuse: it asks for Administrate, which Edit does
        /// not imply. For a new bot, one not yet saved answers as the new bot would inherit.
        /// </summary>
        /// <param name="bot">The bot, or one not yet saved for a new bot.</param>
        /// <param name="person">The person, or null for nobody signed in.</param>
        /// <returns>The bot entity type's key, or null.</returns>
        internal static string SecurityEntityTypeIdKeyOf( ChatBot bot, Person person )
        {
            return person != null && bot.IsAuthorized( Authorization.ADMINISTRATE, person ) ? EntityTypeCache.Get<ChatBot>()?.IdKey : null;
        }

        #endregion Rights

        #region Ways in

        /// <summary>
        /// The Chat Bots page's parameter that names the bot it opens, by the bot's key.
        /// </summary>
        internal const string BotPageParameter = "ChatBotId";

        /// <summary>
        /// The address that opens a bot on the Chat Bots page, which a bot's card in chat links to
        /// as its Details, or null when the person may not edit the bot or the page keeps them out.
        /// </summary>
        /// <remarks>
        /// Answered with the card, as it opens, rather than with chat's first load: Rock security is
        /// asked for the one bot whose card is open, on the bot row the card already reads, so a
        /// chat that never opens a bot's card asks nothing, and a right given or taken away shows
        /// at the next card rather than the next reload. The link is only a way in: the page asks
        /// Edit again for itself before it shows or changes anything.
        /// </remarks>
        /// <param name="bot">The bot.</param>
        /// <param name="viewer">The person looking, or null for nobody signed in.</param>
        /// <returns>The address on this site, or null.</returns>
        internal static string BotPageUrlOf( ChatBot bot, Person viewer )
        {
            if ( viewer == null || !bot.IsAuthorized( Authorization.EDIT, viewer ) )
            {
                return null;
            }

            return PageUrlFor( Rock.SystemGuid.Page.CHAT_BOTS, viewer, new NameValueCollection { [BotPageParameter] = bot.IdKey } );
        }

        /// <summary>
        /// The address of Rock's Workflow Configuration page, where a workflow is set to post as a
        /// bot, for the Chat Bots page's How it works; null for someone that page keeps out.
        /// </summary>
        /// <param name="viewer">The person reading, or null for nobody signed in.</param>
        /// <returns>The address on this site, or null.</returns>
        internal static string WorkflowHelpUrlOf( Person viewer )
        {
            return PageUrlFor( Rock.SystemGuid.Page.WORKFLOW_CONFIGURATION, viewer, null );
        }

        /// <summary>
        /// The bot the Chat Bots page opens first: the one its address names, as a bot's card
        /// links to it, only when the page lists that bot for the person; null otherwise, and the
        /// page opens its first.
        /// </summary>
        /// <param name="listed">The bots the page lists for the person.</param>
        /// <param name="named">The bot's key the address names, or null for none.</param>
        /// <returns>The key of the bot to open, or null.</returns>
        internal static string BotToOpen( IEnumerable<ChatBotBag> listed, string named )
        {
            return named.IsNullOrWhiteSpace() ? null : listed.FirstOrDefault( bot => bot.IdKey == named )?.IdKey;
        }

        /// <summary>
        /// A page's address at its route, as Rock links to it, for someone the page lets view it;
        /// null for a page since deleted, nobody signed in, or someone the page keeps out.
        /// </summary>
        private static string PageUrlFor( string pageGuid, Person viewer, NameValueCollection query )
        {
            var page = PageCache.Get( pageGuid.AsGuid() );
            if ( page == null || viewer == null || !page.IsAuthorized( Authorization.VIEW, viewer ) )
            {
                return null;
            }

            return new PageReference( page.Id, 0, null, query ).BuildUrl();
        }

        #endregion Ways in

        #region The page's reads

        /// <summary>
        /// Every bot the person may view, with each one's last post in a channel they can read.
        /// The list is the bots' own; the last posts are asked once for all of them, and a list
        /// without them is still the list.
        /// </summary>
        /// <param name="viewer">The signed-in person.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The bots, on first, then by name.</returns>
        internal static List<ChatBotBag> ListBots( Person viewer, ChatSessionContext context, RockContext rockContext )
        {
            return ListBots( viewer, context, rockContext, () => ChatSessionHelper.Evaluate( viewer, context, rockContext ).Gate );
        }

        /// <summary>
        /// Every bot the person may view, with chat's gates for the person asked through the one
        /// question given.
        /// </summary>
        /// <param name="viewer">The signed-in person.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="askPosterGate">Asks chat's session gate for the person, which reads the database.</param>
        /// <returns>The bots, on first, then by name.</returns>
        internal static List<ChatBotBag> ListBots( Person viewer, ChatSessionContext context, RockContext rockContext, Func<ChatMintGate> askPosterGate )
        {
            // One gate for the viewer, asked at most once however many bots the church has.
            var posterGate = new Lazy<ChatMintGate>( askPosterGate );
            var bots = new ChatBotService( rockContext ).Queryable().Include( b => b.Person ).ToList()
                .Select( b => new { Bot = b, Rights = BotRightsOf( b, viewer, posterGate ) } )
                .Where( b => b.Rights.CanView )
                .OrderByDescending( b => b.Bot.IsActive )
                .ThenBy( b => b.Bot.Person.LastName )
                .ToList();

            var lastPosts = new Dictionary<Guid, ChatPlatformSyncHelper.BotLastPost>();
            var aliases = bots.Where( b => b.Bot.Person.PrimaryAliasGuid.HasValue ).Select( b => b.Bot.Person.PrimaryAliasGuid.Value ).ToList();

            if ( aliases.Any() && viewer.PrimaryAliasGuid.HasValue && context.Configuration.IsOpenToPeople )
            {
                var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).ReadBotLastPostsAsync( viewer.PrimaryAliasGuid.Value, aliases, token ) );
                if ( answer.IsOk )
                {
                    lastPosts = answer.Value.GroupBy( p => p.BotAlias ).ToDictionary( g => g.Key, g => g.First() );
                }
                else
                {
                    ExceptionLogService.LogException( new InvalidOperationException( "The chat bots' last posts could not be read: " + ( answer.Failure ?? answer.Code ) ) );
                }
            }

            return bots.Select( b =>
            {
                var bag = ToBotBag( b.Bot, b.Rights );
                if ( b.Bot.Person.PrimaryAliasGuid.HasValue && lastPosts.TryGetValue( b.Bot.Person.PrimaryAliasGuid.Value, out var last ) )
                {
                    bag.LastPostAt = last.At;
                    bag.LastPostPreview = last.Preview;
                }

                return bag;
            } ).ToList();
        }

        /// <summary>
        /// Opens one bot: a page of its posts in the channels the person can read, who may post as
        /// it and, for those allowed, who posted each post and the workflows posting as it. The
        /// newest page opens it; each older page is read the same way from the last page's cursor,
        /// as chat pages a conversation's history. Opening never enrols the person in chat: it only reads.
        /// </summary>
        /// <param name="bot">The bot.</param>
        /// <param name="viewer">The signed-in person.</param>
        /// <param name="cursor">The cursor of the older page wanted, from the last page's answer; null for the newest.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The detail, or the refusal.</returns>
        internal static BotAnswer<ChatBotDetailBag> OpenBot( ChatBot bot, Person viewer, long? cursor, ChatSessionContext context, RockContext rockContext )
        {
            var rights = BotRightsOf( bot, viewer, context, rockContext );
            if ( !rights.CanView )
            {
                return BotAnswer<ChatBotDetailBag>.NotFound();
            }

            var timeline = new ChatPlatformSyncHelper.BotTimeline();
            if ( viewer.PrimaryAliasGuid.HasValue && bot.Person.PrimaryAliasGuid.HasValue )
            {
                var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).ReadBotTimelineAsync( bot.Person.PrimaryAliasGuid.Value, viewer.PrimaryAliasGuid.Value, cursor, token ) );
                if ( !answer.IsOk )
                {
                    return BotAnswer<ChatBotDetailBag>.Refused( SentenceFor( answer, "The bot's posts could not be read" ) );
                }

                timeline = answer.Value;
            }

            var configured = rights.CanEdit ? ConfiguredWorkflowTypeIds( bot.Guid, rockContext ) : new List<int>();

            var detail = ShapeDetail( rights, ToBotBag( bot, rights ), timeline, PosterNames( bot.Id, rockContext ), configured, rockContext );
            detail.SecurityEntityTypeIdKey = SecurityEntityTypeIdKeyOf( bot, viewer );
            AddComingUp( detail, rights, timeline.ComingUp, viewer, rockContext );

            return BotAnswer<ChatBotDetailBag>.Ok( detail );
        }

        /// <summary>
        /// The detail a person may see: posts for everyone who may view; who posted each and the
        /// workflows only for those the rights name. A viewer's answer never carries a poster or a
        /// workflow, whatever the platform sent, since Rock alone knows the rights.
        /// </summary>
        /// <param name="rights">The person's rights.</param>
        /// <param name="bot">The bot as listed.</param>
        /// <param name="timeline">The platform's page of posts and workflow rows.</param>
        /// <param name="posterNames">Who may post as the bot.</param>
        /// <param name="configuredWorkflowTypeIds">The workflow types whose send action is set to this bot.</param>
        /// <param name="rockContext">The context names are read in.</param>
        /// <returns>The detail.</returns>
        internal static ChatBotDetailBag ShapeDetail( BotRights rights, ChatBotBag bot, ChatPlatformSyncHelper.BotTimeline timeline, List<string> posterNames, IEnumerable<int> configuredWorkflowTypeIds, RockContext rockContext )
        {
            var names = rights.CanPost ? PersonNamesByAlias( timeline.Posts.Where( p => p.ActorAlias.HasValue ).Select( p => p.ActorAlias.Value ), rockContext ) : new Dictionary<Guid, string>();

            return new ChatBotDetailBag
            {
                Bot = bot,
                Posts = timeline.Posts
                    .OrderBy( p => p.MessageId )
                    .Select( p => ToPostBag( p, rights.CanPost, names ) )
                    .ToList(),
                NextCursor = timeline.NextCursor,
                PosterNames = posterNames,
                Workflows = rights.CanEdit ? WorkflowRows( configuredWorkflowTypeIds, timeline.Workflows, DescribeWorkflowType ) : new List<ChatBotWorkflowBag>()
            };
        }

        /// <summary>
        /// One post as the page draws it, with its poster only where the person may see who posted.
        /// </summary>
        internal static ChatBotPostBag ToPostBag( BotPost post, bool showsPoster, IReadOnlyDictionary<Guid, string> personNames )
        {
            ChatBotPosterBag poster = null;

            if ( showsPoster && post.WorkflowTypeId.HasValue )
            {
                poster = new ChatBotPosterBag { Kind = "workflow", Name = WorkflowTypeCache.Get( post.WorkflowTypeId.Value )?.Name ?? "A workflow" };
            }
            else if ( showsPoster && post.ActorAlias.HasValue )
            {
                poster = new ChatBotPosterBag { Kind = "person", Name = personNames.TryGetValue( post.ActorAlias.Value, out var name ) ? name : "Someone no longer in Rock" };
            }

            return new ChatBotPostBag { Message = post.Message, Channel = post.Channel, Poster = poster };
        }

        /// <summary>
        /// The panel's workflow rows: every workflow type whose send action is set to the bot, and
        /// every type the record shows posting as it though no longer set to it, each with its last
        /// post in a channel the person can read; set types first by name, then the rest.
        /// </summary>
        /// <param name="configuredWorkflowTypeIds">The types whose send action is set to the bot.</param>
        /// <param name="recordRows">The record's rows, already cut to readable channels by the platform.</param>
        /// <param name="describe">A type's name and configuration address, or null for a type Rock no longer has.</param>
        /// <returns>The rows.</returns>
        internal static List<ChatBotWorkflowBag> WorkflowRows( IEnumerable<int> configuredWorkflowTypeIds, IEnumerable<BotWorkflowPost> recordRows, Func<int, (string Name, string Url)?> describe )
        {
            var lastPosted = recordRows.GroupBy( r => r.WorkflowTypeId ).ToDictionary( g => g.Key, g => g.Max( r => r.LastPostedAt ) );
            var configured = configuredWorkflowTypeIds.Distinct().ToList();

            return configured
                .Concat( lastPosted.Keys.Where( id => !configured.Contains( id ) ) )
                .Select( id => new { Id = id, Described = describe( id ), IsConfigured = configured.Contains( id ) } )
                .Where( w => w.Described.HasValue )
                .OrderByDescending( w => w.IsConfigured )
                .ThenBy( w => w.Described.Value.Name )
                .Select( w => new ChatBotWorkflowBag
                {
                    Name = w.Described.Value.Name,
                    Url = w.Described.Value.Url,
                    LastPostedAt = lastPosted.TryGetValue( w.Id, out var at ) ? at : null
                } )
                .ToList();
        }

        /// <summary>
        /// The workflow types whose send action is set to the bot. The one Attribute row of the
        /// action's Bot setting is found first, then its values are read by that attribute's id,
        /// which the AttributeValue table's own index on the attribute serves; a filter on the value
        /// without the attribute would scan every value in the database.
        /// </summary>
        /// <param name="botGuid">The bot's Guid, which the setting stores.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The workflow type ids.</returns>
        internal static List<int> ConfiguredWorkflowTypeIds( Guid botGuid, RockContext rockContext )
        {
            var actionTypeEntityTypeId = EntityTypeCache.GetId<WorkflowActionType>();
            var sendActionEntityTypeId = EntityTypeCache.GetId<Rock.Workflow.Action.Communications.ChatPlatformChannelMessageSend>();

            if ( !actionTypeEntityTypeId.HasValue || !sendActionEntityTypeId.HasValue )
            {
                return new List<int>();
            }

            const string sql = @"
DECLARE @AttributeId int = (
    SELECT TOP 1 [Id] FROM [Attribute]
    WHERE [EntityTypeId] = @ActionTypeEntityTypeId
        AND [EntityTypeQualifierColumn] = 'EntityTypeId'
        AND [EntityTypeQualifierValue] = @SendActionEntityTypeId
        AND [Key] = 'Bot');

SELECT DISTINCT wat.[WorkflowTypeId]
FROM [AttributeValue] av
INNER JOIN [WorkflowActionType] ac ON ac.[Id] = av.[EntityId]
INNER JOIN [WorkflowActivityType] wat ON wat.[Id] = ac.[ActivityTypeId]
WHERE av.[AttributeId] = @AttributeId
    AND av.[ValueChecksum] = CHECKSUM(@Value)
    AND av.[Value] = @Value;";

            return rockContext.Database.SqlQuery<int>( sql,
                new SqlParameter( "@ActionTypeEntityTypeId", actionTypeEntityTypeId.Value ),
                new SqlParameter( "@SendActionEntityTypeId", sendActionEntityTypeId.Value.ToString() ),
                new SqlParameter( "@Value", botGuid.ToString() ) ).ToList();
        }

        /// <summary>
        /// The channels the person could post in themselves, which are the only ones they may
        /// post in as the bot.
        /// </summary>
        internal static BotAnswer<JArray> GetBotChannels( ChatBot bot, Person viewer, ChatSessionContext context, RockContext rockContext )
        {
            var refused = RefusalToPost( bot, BotRightsOf( bot, viewer, context, rockContext ) );
            if ( refused != null )
            {
                return BotAnswer<JArray>.From( refused );
            }

            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).ReadBotChannelsAsync( bot.Person.PrimaryAliasGuid.Value, viewer.PrimaryAliasGuid.Value, token ) );

            return answer.IsOk ? BotAnswer<JArray>.Ok( answer.Value ) : BotAnswer<JArray>.Refused( SentenceFor( answer, "The channels could not be read" ) );
        }

        /// <summary>
        /// The people the person may mention in a post as the bot, under the same rights as posting.
        /// </summary>
        internal static BotAnswer<JArray> GetBotMentionable( ChatBot bot, Person viewer, Guid channelGuid, string query, ChatSessionContext context, RockContext rockContext )
        {
            var refused = RefusalToPost( bot, BotRightsOf( bot, viewer, context, rockContext ) );
            if ( refused != null )
            {
                return BotAnswer<JArray>.From( refused );
            }

            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).ReadBotMentionableAsync( bot.Person.PrimaryAliasGuid.Value, channelGuid, viewer.PrimaryAliasGuid.Value, query, token ) );

            return answer.IsOk ? BotAnswer<JArray>.Ok( answer.Value ) : BotAnswer<JArray>.Refused( SentenceFor( answer, "The people could not be read" ) );
        }

        /// <summary>
        /// The church's emoji for the box's picker, to someone who may post as the bot, as the box
        /// is theirs alone. The list is the church's, the one chat gives its people.
        /// </summary>
        internal static BotAnswer<JArray> GetBotEmojis( ChatBot bot, Person viewer, ChatSessionContext context, RockContext rockContext )
        {
            var refused = RefusalToPost( bot, BotRightsOf( bot, viewer, context, rockContext ) );
            if ( refused != null )
            {
                return BotAnswer<JArray>.From( refused );
            }

            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).ReadRockEmojisAsync( token ) );

            return answer.IsOk ? BotAnswer<JArray>.Ok( answer.Value ) : BotAnswer<JArray>.Refused( SentenceFor( answer, "The emoji could not be read" ) );
        }

        #endregion The page's reads

        #region The page's writes

        /// <summary>
        /// Posts as the bot now. The person is enrolled in chat at their first post, once its gates
        /// have passed, so the platform knows the actor it checks the right to post against.
        /// </summary>
        internal static BotAnswer<ChatBotPostBag> PostAsBot( ChatBot bot, Person viewer, Guid channelGuid, string body, ChatSessionContext context, RockContext rockContext )
        {
            var refused = RefusalToPost( bot, BotRightsOf( bot, viewer, context, rockContext ) );
            if ( refused != null )
            {
                return BotAnswer<ChatBotPostBag>.From( refused );
            }

            if ( !EnsureEnrolledToPost( viewer, context, rockContext ) )
            {
                return BotAnswer<ChatBotPostBag>.Refused( BotUnreachableMessage );
            }

            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).PostAsBotAsync( bot.Person.PrimaryAliasGuid.Value, channelGuid, body, viewer.PrimaryAliasGuid.Value, null, null, null, token ) );

            return ToPostAnswer( bot, viewer, context, rockContext, answer, "The post could not be made" );
        }

        /// <summary>
        /// Edits one of the bot's posts, under the same rights as posting.
        /// </summary>
        internal static BotAnswer<ChatBotPostBag> EditBotPost( ChatBot bot, Person viewer, long messageId, string body, ChatSessionContext context, RockContext rockContext )
        {
            var refused = RefusalToPost( bot, BotRightsOf( bot, viewer, context, rockContext ) );
            if ( refused != null )
            {
                return BotAnswer<ChatBotPostBag>.From( refused );
            }

            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).EditBotPostAsync( bot.Person.PrimaryAliasGuid.Value, messageId, body, viewer.PrimaryAliasGuid.Value, token ) );

            return ToPostAnswer( bot, viewer, context, rockContext, answer, "The post could not be changed" );
        }

        /// <summary>
        /// Removes one of the bot's posts, under the same rights as posting.
        /// </summary>
        internal static BotAnswer<object> RemoveBotPost( ChatBot bot, Person viewer, long messageId, ChatSessionContext context, RockContext rockContext )
        {
            var refused = RefusalToPost( bot, BotRightsOf( bot, viewer, context, rockContext ) );
            if ( refused != null )
            {
                return BotAnswer<object>.From( refused );
            }

            var answer = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).RemoveBotPostAsync( bot.Person.PrimaryAliasGuid.Value, messageId, viewer.PrimaryAliasGuid.Value, token ) );

            return answer.IsOk ? BotAnswer<object>.Ok( null ) : BotAnswer<object>.Refused( SentenceFor( answer, "The post could not be deleted" ) );
        }

        /// <summary>
        /// Makes a bot, or saves what changed of an existing bot's name, description and photo, then
        /// pushes its person so chat shows the new name and face at once.
        /// </summary>
        /// <param name="bot">The bot, or null to make one.</param>
        /// <param name="viewer">The signed-in person.</param>
        /// <param name="name">The name; null keeps the one an existing bot has.</param>
        /// <param name="description">The description; null keeps the one an existing bot has.</param>
        /// <param name="isPhotoChanged">Whether the photo changed.</param>
        /// <param name="photoFileGuid">The new photo's binary file, or null for none.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context saved in.</param>
        /// <returns>The bot as listed, or the refusal.</returns>
        internal static BotAnswer<ChatBotBag> SaveBot( ChatBot bot, Person viewer, string name, string description, bool isPhotoChanged, Guid? photoFileGuid, ChatSessionContext context, RockContext rockContext )
        {
            var mayEdit = bot == null ? MayCreateBot( viewer ) : BotRightsOf( bot, viewer, context, rockContext ).CanEdit;
            if ( !mayEdit )
            {
                return BotAnswer<ChatBotBag>.Forbidden();
            }

            name = name?.Trim();
            if ( name == string.Empty || ( name == null && bot == null ) )
            {
                return BotAnswer<ChatBotBag>.Refused( BotNameRequiredMessage );
            }

            int? photoId = null;
            if ( isPhotoChanged && photoFileGuid.HasValue )
            {
                var photo = new BinaryFileService( rockContext ).Get( photoFileGuid.Value );
                if ( !MayBeBotFace( photo, bot ) )
                {
                    return BotAnswer<ChatBotBag>.Refused( BotNotSavedMessage );
                }

                // An upload is temporary until something keeps it, and the cleanup job would
                // otherwise remove the bot's face.
                photo.IsTemporary = false;
                photoId = photo.Id;
            }

            if ( bot == null )
            {
                bot = new ChatBotService( rockContext ).Create( name, description?.Trim(), photoId );
            }
            else
            {
                ApplyBotFacts( bot, name, description, isPhotoChanged, photoId );
            }

            if ( !TrySave( rockContext ) )
            {
                return BotAnswer<ChatBotBag>.Refused( BotNotSavedMessage );
            }

            PushPerson( bot.PersonId, rockContext );

            return BotAnswer<ChatBotBag>.Ok( ToBotBag( bot, BotRightsOf( bot, viewer, context, rockContext ) ) );
        }

        /// <summary>
        /// Whether a file may become a bot's face, which everyone in chat sees and Rock then keeps:
        /// an image uploaded as a person's photo that nothing else keeps yet, or the face it has.
        /// </summary>
        /// <param name="photo">The file, or null where there is none.</param>
        /// <param name="bot">The bot, or null for a new one.</param>
        private static bool MayBeBotFace( BinaryFile photo, ChatBot bot )
        {
            return photo != null
                && photo.BinaryFileTypeId == BinaryFileTypeCache.Get( Rock.SystemGuid.BinaryFiletype.PERSON_IMAGE.AsGuid() )?.Id
                && photo.MimeType?.StartsWith( "image/", StringComparison.OrdinalIgnoreCase ) == true
                && ( photo.IsTemporary || photo.Id == bot?.Person.PhotoId );
        }

        /// <summary>
        /// Puts an edit's facts on a bot. One the editor left alone keeps what Rock holds, which
        /// somebody else may have changed since the dialog opened.
        /// </summary>
        /// <param name="bot">The bot, with its person.</param>
        /// <param name="name">The new name, or null to keep the one it has.</param>
        /// <param name="description">The new description, or null to keep the one it has.</param>
        /// <param name="isPhotoChanged">Whether the photo changed.</param>
        /// <param name="photoId">The new photo's binary file, or null for none.</param>
        internal static void ApplyBotFacts( ChatBot bot, string name, string description, bool isPhotoChanged, int? photoId )
        {
            if ( name != null )
            {
                bot.Person.LastName = name;
            }

            if ( description != null )
            {
                bot.Description = description.Trim();
            }

            if ( isPhotoChanged )
            {
                bot.Person.PhotoId = photoId;
            }
        }

        /// <summary>
        /// Turns the bot on or off. Saved first, since Rock is the truth and refuses every post as
        /// an off bot itself, then pushed and waited on, so the platform knows before the page
        /// answers and its own refusal holds for any post already on its way.
        /// </summary>
        internal static BotAnswer<ChatBotBag> SetBotActive( ChatBot bot, Person viewer, bool isActive, ChatSessionContext context, RockContext rockContext )
        {
            var rights = BotRightsOf( bot, viewer, context, rockContext );
            if ( !rights.CanEdit )
            {
                return BotAnswer<ChatBotBag>.Forbidden();
            }

            bot.IsActive = isActive;
            if ( !TrySave( rockContext ) )
            {
                return BotAnswer<ChatBotBag>.Refused( BotNotSavedMessage );
            }

            PushPerson( bot.PersonId, rockContext );

            return BotAnswer<ChatBotBag>.Ok( ToBotBag( bot, rights ) );
        }

        #endregion The page's writes

        #region The workflow's post

        /// <summary>
        /// Posts a workflow's message as a bot. The bot is the action's own setting, never a value a
        /// workflow carries, so nothing that starts a workflow can choose which bot speaks; the
        /// post takes the bot's own room limit, and an off bot posts nothing.
        /// </summary>
        /// <param name="groupGuid">The channel's group.</param>
        /// <param name="botGuid">The bot the action is set to.</param>
        /// <param name="body">The message, which the action has already resolved.</param>
        /// <param name="workflowTypeId">The workflow's type, which the bot's panel lists.</param>
        /// <param name="workflowId">The workflow.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="postKey">The key of this message of the workflow's step, from <see cref="ReadWorkflowPostKey"/>, or null for none.</param>
        /// <returns>The message posted, or the code and text of why it was not.</returns>
        internal static ChatDoorOutcome SendWorkflowBotMessage( Guid groupGuid, Guid botGuid, string body, int? workflowTypeId, int? workflowId, ChatPlatformConfiguration configuration, Guid? postKey = null )
        {
            return RunWorkflowPost( configuration, async stopwatch =>
            {
                using ( var rockContext = new RockContext() )
                {
                    var bot = new ChatBotService( rockContext ).Queryable().Include( b => b.Person ).FirstOrDefault( b => b.Guid == botGuid );
                    if ( bot == null || !bot.Person.PrimaryAliasGuid.HasValue )
                    {
                        return Outcome( "door.not_found", "The bot could not be found." );
                    }

                    if ( !bot.IsActive )
                    {
                        return Outcome( "authz.sender_not_allowed", string.Format( "{0} is turned off.", bot.Person.LastName ) );
                    }

                    var outcome = await PostAsync().ConfigureAwait( false );
                    if ( outcome.Code != "authz.sender_not_allowed" )
                    {
                        return outcome;
                    }

                    // On in Rock and refused, chat may not have taken in the push that says so. A post
                    // that goes well costs no push.
                    ChatPlatformSyncHelper.RecordPersonChange( rockContext, bot.PersonId );
                    rockContext.SaveChanges();
                    var introduced = await ChatPlatformSyncHelper.FlushAsync( rockContext, Remaining( stopwatch ) ).ConfigureAwait( false );

                    return introduced == ChatPlatformSyncHelper.PushOutcome.Applied
                        ? await PostAsync().ConfigureAwait( false )
                        : Outcome( UnavailableCode, "Chat has not taken in the bot yet. Nothing was sent; try again later." );

                    async Task<ChatDoorOutcome> PostAsync()
                    {
                        using ( var timeout = new CancellationTokenSource( Remaining( stopwatch ) ) )
                        {
                            var answer = await ChatPlatformSyncHelper.BotTransportFor( configuration )
                                .PostAsBotAsync( bot.Person.PrimaryAliasGuid.Value, groupGuid, body, null, workflowTypeId ?? 0, workflowId, postKey, timeout.Token )
                                .ConfigureAwait( false );

                            if ( !answer.IsOk )
                            {
                                // A refusal in the page's words; a call that found no answer keeps its
                                // failure, which is for whoever reads the workflow's log.
                                var message = answer.Code != null ? BotRefusalSentence( answer.Code, answer.Sentence ) ?? "The post could not be made." : answer.Failure;

                                return new ChatDoorOutcome { Code = answer.Code ?? ( answer.IsTurnedAway ? "rpc.bad_request" : UnavailableCode ), Message = message, ChannelGuid = groupGuid };
                            }

                            return new ChatDoorOutcome { Code = OkCode, ChannelGuid = groupGuid, MessageId = answer.Value };
                        }
                    }
                }
            } );
        }

        /// <summary>
        /// The send action's refusal of its settings: a sender and a bot together.
        /// </summary>
        /// <param name="hasSender">Whether a sender is set.</param>
        /// <param name="hasBot">Whether a bot is set.</param>
        /// <returns>The refusal, or null.</returns>
        internal static string RefusalOfSenderAndBot( bool hasSender, bool hasBot )
        {
            return hasSender && hasBot ? SenderAndBotMessage : null;
        }

        #endregion The workflow's post

        #region Support

        /// <summary>
        /// Why the person may not post as the bot now, or null where they may.
        /// </summary>
        internal static BotAnswer<object> RefusalToPost( ChatBot bot, BotRights rights )
        {
            if ( !rights.CanView )
            {
                return BotAnswer<object>.NotFound();
            }

            if ( !rights.CanPost )
            {
                return BotAnswer<object>.Forbidden();
            }

            if ( !bot.IsActive )
            {
                return BotAnswer<object>.Refused( string.Format( BotOffMessageFormat, bot.Person?.LastName ) );
            }

            if ( bot.Person?.PrimaryAliasGuid == null )
            {
                return BotAnswer<object>.NotFound();
            }

            return null;
        }

        /// <summary>
        /// Enrols the person in chat at their first post as a bot, after its gates pass, and pushes
        /// them then, so the platform has the poster it checks the right to post against.
        /// </summary>
        private static bool EnsureEnrolledToPost( Person viewer, ChatSessionContext context, RockContext rockContext )
        {
            return EnsureEnrolledToPost( viewer, context, rockContext, () => PushPerson( viewer.Id, rockContext ) );
        }

        /// <summary>
        /// Enrols the person in chat at their first post as a bot, after its gates pass, and pushes
        /// them then through the push given.
        /// </summary>
        /// <param name="viewer">The person posting.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context the enrolment is saved in.</param>
        /// <param name="pushPoster">Pushes the person to chat and waits for it.</param>
        /// <returns>Whether they may post now.</returns>
        internal static bool EnsureEnrolledToPost( Person viewer, ChatSessionContext context, RockContext rockContext, Action pushPoster )
        {
            if ( !viewer.PrimaryAliasGuid.HasValue )
            {
                return false;
            }

            var enrolment = ChatSessionHelper.EnsureEnrollment( viewer, context, rockContext );
            if ( enrolment.Gate != ChatMintGate.Ok )
            {
                return false;
            }

            // Someone enrolled just now has no row on the platform to post under until it is
            // pushed, so only their first post waits for the push; a later post goes straight on.
            if ( enrolment.IsNewlyEnrolled )
            {
                pushPoster();
            }

            return true;
        }

        /// <summary>
        /// Pushes one person, and waits for it: a bot's person so chat has its name, face and on
        /// or off, and a poster so the platform has the row it checks their right to post against.
        /// </summary>
        private static void PushPerson( int personId, RockContext rockContext )
        {
            ChatPlatformSyncHelper.RecordPersonChange( rockContext, personId );
            rockContext.SaveChanges();
            ChatPlatformSyncHelper.FlushAsync( rockContext, BotCallWait ).ConfigureAwait( false ).GetAwaiter().GetResult();
        }

        /// <summary>
        /// A post or an edit's answer as the page draws it. The platform answers with the message's
        /// id alone, so the post is read back through the feed's own read, from just above it so it
        /// heads the page: the page then shows it exactly as the feed and members do, masks and all,
        /// with whoever made it as its poster.
        /// </summary>
        /// <param name="bot">The bot.</param>
        /// <param name="viewer">The person who posted or edited.</param>
        /// <param name="context">The church's chat settings.</param>
        /// <param name="rockContext">The context the poster's name is read in.</param>
        /// <param name="answer">The post or edit's answer.</param>
        /// <param name="what">What failed, for a refusal with no sentence of its own.</param>
        /// <returns>The post, or the refusal.</returns>
        private static BotAnswer<ChatBotPostBag> ToPostAnswer( ChatBot bot, Person viewer, ChatSessionContext context, RockContext rockContext, ChatPlatformSyncHelper.BotCall<long> answer, string what )
        {
            if ( answer.IsLost )
            {
                return LostAnswer<ChatBotPostBag>( answer.Failure, BotPostLostMessage );
            }

            if ( !answer.IsOk )
            {
                return BotAnswer<ChatBotPostBag>.Refused( SentenceFor( answer, what ) );
            }

            var read = RunBotCall( token => ChatPlatformSyncHelper.BotTransportFor( context.Configuration ).ReadBotTimelineAsync( bot.Person.PrimaryAliasGuid.Value, viewer.PrimaryAliasGuid.Value, answer.Value + 1, token ) );
            if ( !read.IsOk )
            {
                ExceptionLogService.LogException( new InvalidOperationException( "A bot's post was made but could not be read back: " + ( read.Failure ?? read.Code ) ) );
            }

            return ReadBack( answer.Value, read, rockContext );
        }

        /// <summary>
        /// The answer to a post or an edit that was made, from the read of it back. A read that
        /// failed or missed it still answers as made, with no post: the words went out, so the page
        /// must never offer them again, and reads its newest page to show them.
        /// </summary>
        /// <param name="messageId">The message the post or edit made.</param>
        /// <param name="read">The read of the feed from just above it.</param>
        /// <param name="rockContext">The context the poster's name is read in.</param>
        /// <returns>The post as the page draws it, or null where it could not be read back.</returns>
        internal static BotAnswer<ChatBotPostBag> ReadBack( long messageId, ChatPlatformSyncHelper.BotCall<ChatPlatformSyncHelper.BotTimeline> read, RockContext rockContext )
        {
            var post = read.IsOk ? read.Value.Posts.FirstOrDefault( p => p.MessageId == messageId ) : null;

            if ( post == null )
            {
                return BotAnswer<ChatBotPostBag>.Ok( null );
            }

            // Whoever edits a post need not be the one who made it.
            var names = post.ActorAlias.HasValue ? PersonNamesByAlias( new[] { post.ActorAlias.Value }, rockContext ) : new Dictionary<Guid, string>();

            return BotAnswer<ChatBotPostBag>.Ok( ToPostBag( post, true, names ) );
        }

        /// <summary>
        /// The answer to a write whose own answer was lost: logged, and said as unsure in the words given.
        /// </summary>
        private static BotAnswer<T> LostAnswer<T>( string failure, string sentence )
        {
            ExceptionLogService.LogException( new InvalidOperationException( "The answer to a chat bot's call was lost: " + failure ) );

            return BotAnswer<T>.Unsure( sentence );
        }

        /// <summary>
        /// The sentence a refusal shows: the platform's own for a refusal, which is written for the
        /// person posting; never a transport failure's text, which is logged instead.
        /// </summary>
        private static string SentenceFor<T>( ChatPlatformSyncHelper.BotCall<T> answer, string what )
        {
            if ( answer.Code != null )
            {
                return BotRefusalSentence( answer.Code, answer.Sentence ) ?? what + ".";
            }

            ExceptionLogService.LogException( new InvalidOperationException( what + ": " + answer.Failure ) );

            return BotUnreachableMessage;
        }

        /// <summary>
        /// The sentence a refusal of a bot call reads as, on the page and in the workflow action.
        /// </summary>
        /// <param name="code">The platform's refusal code.</param>
        /// <param name="platformSentence">The platform's sentence for it, or null.</param>
        /// <returns>The sentence, or null where there is none.</returns>
        internal static string BotRefusalSentence( string code, string platformSentence )
        {
            // A closed chat says what the church said in its banner, which chat itself shows.
            if ( ( code == "rpc.read_only" || code == "rpc.maintenance" ) && platformSentence.IsNotNullOrWhiteSpace() )
            {
                return platformSentence;
            }

            if ( code != null && BotRefusalSentences.TryGetValue( code, out var sentence ) )
            {
                return sentence;
            }

            // A refusal the platform added after this release, in the words it gives a person.
            return platformSentence.IsNotNullOrWhiteSpace() ? platformSentence : null;
        }

        /// <summary>
        /// Runs one bot call within the page call's wait, without capturing the request's context.
        /// </summary>
        private static ChatPlatformSyncHelper.BotCall<T> RunBotCall<T>( Func<CancellationToken, Task<ChatPlatformSyncHelper.BotCall<T>>> call )
        {
            using ( var timeout = new CancellationTokenSource( BotCallWait ) )
            {
                return Task.Run( () => call( timeout.Token ) ).GetAwaiter().GetResult();
            }
        }

        /// <summary>
        /// The bot as the page lists it.
        /// </summary>
        internal static ChatBotBag ToBotBag( ChatBot bot, BotRights rights )
        {
            return new ChatBotBag
            {
                IdKey = bot.IdKey,
                Name = bot.Person?.LastName,
                PhotoUrl = bot.Person?.PhotoId.HasValue == true ? bot.Person.PhotoUrl : null,
                Description = bot.Description ?? string.Empty,
                IsActive = bot.IsActive,
                CanPost = rights.CanPost,
                CanEdit = rights.CanEdit
            };
        }

        /// <summary>
        /// Who may post as the bot, named by the rules that allow Post: the bot's own rules, else
        /// the defaults every bot takes from its entity type.
        /// </summary>
        /// <param name="botId">The bot, or null for a new bot.</param>
        /// <param name="rockContext">The context the names are read in.</param>
        /// <returns>The names.</returns>
        internal static List<string> PosterNames( int? botId, RockContext rockContext )
        {
            var entityTypeId = EntityTypeCache.GetId<ChatBot>() ?? 0;
            var rules = botId.HasValue ? Authorization.AuthRules( entityTypeId, botId.Value, ChatBot.PostAction ) : new List<AuthRule>();
            if ( !rules.Any() )
            {
                rules = Authorization.AuthRules( entityTypeId, 0, ChatBot.PostAction );
            }

            return PosterNames( rules, rockContext );
        }

        /// <summary>
        /// The plain names of the rules that allow, in their order, each once: a role's or group's
        /// name, a person's full name, or a special role's words. Never Rock's own display name for
        /// a rule, which is markup ("&lt;small&gt;(Role)&lt;/small&gt;") a page would show as text; a
        /// sentence reads the name alone, without the code Rock puts before its roles' names
        /// ("RSR - "). A rule for someone Rock no longer has names nobody.
        /// </summary>
        /// <param name="rules">The rules, in Rock security's order.</param>
        /// <param name="rockContext">The context the names are read in.</param>
        /// <returns>The names.</returns>
        internal static List<string> PosterNames( IEnumerable<AuthRule> rules, RockContext rockContext )
        {
            var allowing = rules.Where( r => r.AllowOrDeny == 'A' ).ToList();
            var personIds = allowing.Where( r => r.SpecialRole == SpecialRole.None && r.PersonId.HasValue ).Select( r => r.PersonId.Value ).Distinct().ToList();
            var groupIds = allowing.Where( r => r.SpecialRole == SpecialRole.None && !r.PersonId.HasValue && r.GroupId.HasValue ).Select( r => r.GroupId.Value ).Distinct().ToList();

            // One read for the people and one for the roles, however many rules name them; the people
            // unfiltered, so a rule still names whoever Rock security holds it for, as its own list does.
            var people = personIds.Any()
                ? new PersonService( rockContext ).AsNoFilter().AsNoTracking()
                    .Where( p => personIds.Contains( p.Id ) )
                    .Select( p => new { p.Id, p.NickName, p.LastName } )
                    .ToList()
                    .ToDictionary( p => p.Id, p => $"{p.NickName} {p.LastName}".Trim() )
                : new Dictionary<int, string>();
            var groups = groupIds.Any()
                ? new GroupService( rockContext ).Queryable().AsNoTracking()
                    .Where( g => groupIds.Contains( g.Id ) )
                    .Select( g => new { g.Id, g.Name } )
                    .ToList()
                    .ToDictionary( g => g.Id, g => RoleCode.Replace( g.Name ?? string.Empty, string.Empty ) )
                : new Dictionary<int, string>();

            string NameOf( AuthRule rule )
            {
                switch ( rule.SpecialRole )
                {
                    case SpecialRole.AllUsers:
                        return "All Users";
                    case SpecialRole.AllAuthenticatedUsers:
                        return "All Authenticated Users";
                    case SpecialRole.AllUnAuthenticatedUsers:
                        return "All Un-Authenticated Users";
                }

                if ( rule.PersonId.HasValue )
                {
                    return people.TryGetValue( rule.PersonId.Value, out var person ) ? person : null;
                }

                return rule.GroupId.HasValue && groups.TryGetValue( rule.GroupId.Value, out var group ) ? group : null;
            }

            return allowing.Select( NameOf ).Where( n => n.IsNotNullOrWhiteSpace() ).Distinct().ToList();
        }

        /// <summary>
        /// The full names of the people holding these aliases, by alias.
        /// </summary>
        private static Dictionary<Guid, string> PersonNamesByAlias( IEnumerable<Guid> aliases, RockContext rockContext )
        {
            var wanted = aliases.Distinct().ToList();
            if ( !wanted.Any() )
            {
                return new Dictionary<Guid, string>();
            }

            return new PersonAliasService( rockContext ).Queryable().AsNoTracking()
                .Where( a => wanted.Contains( a.Guid ) )
                .Select( a => new { a.Guid, a.Person.NickName, a.Person.LastName } )
                .ToList()
                .ToDictionary( a => a.Guid, a => $"{a.NickName} {a.LastName}".Trim() );
        }

        /// <summary>
        /// A workflow type's name and the address of its configuration, or null for one Rock no
        /// longer has. Read from the cache by id, so a rename never splits its rows.
        /// </summary>
        private static (string Name, string Url)? DescribeWorkflowType( int workflowTypeId )
        {
            var workflowType = WorkflowTypeCache.Get( workflowTypeId );
            if ( workflowType == null )
            {
                return null;
            }

            var pageId = PageCache.GetId( Rock.SystemGuid.Page.WORKFLOW_CONFIGURATION.AsGuid() );

            return (workflowType.Name, pageId.HasValue ? $"/page/{pageId.Value}?workflowTypeId={workflowTypeId}" : null);
        }

        #endregion Support
    }

    /// <summary>
    /// What a Chat Bots page call came to: its value, or the reason it was refused in the words the
    /// page shows, and whether that is because the bot is not the person's to see or to act on.
    /// </summary>
    /// <typeparam name="T">The value's type.</typeparam>
    internal sealed class BotAnswer<T>
    {
        /// <summary>
        /// The value, where the call was answered.
        /// </summary>
        public T Value { get; private set; }

        /// <summary>
        /// The sentence the page shows, or null where the call was answered.
        /// </summary>
        public string Refusal { get; private set; }

        /// <summary>
        /// Whether the bot is gone or not the person's to see, which says nothing more.
        /// </summary>
        public bool IsNotFound { get; private set; }

        /// <summary>
        /// Whether the person may see the bot but not do this.
        /// </summary>
        public bool IsForbidden { get; private set; }

        /// <summary>
        /// Whether what was asked may have been done all the same, since its answer was lost: the
        /// page reads again and never calls it refused.
        /// </summary>
        public bool IsUnsure { get; private set; }

        /// <summary>
        /// Whether it was refused only because what it names has changed since the person saw it.
        /// </summary>
        public bool IsChanged { get; private set; }

        /// <summary>
        /// Whether the call was answered.
        /// </summary>
        public bool IsOk => Refusal == null;

        /// <summary>
        /// An answer.
        /// </summary>
        public static BotAnswer<T> Ok( T value ) => new BotAnswer<T> { Value = value };

        /// <summary>
        /// A refusal in the page's words.
        /// </summary>
        public static BotAnswer<T> Refused( string sentence ) => new BotAnswer<T> { Refusal = sentence };

        /// <summary>
        /// The answer was lost, so it may have been done, in the page's words.
        /// </summary>
        public static BotAnswer<T> Unsure( string sentence ) => new BotAnswer<T> { Refusal = sentence, IsUnsure = true };

        /// <summary>
        /// What was named has changed since the person saw it, in the page's words.
        /// </summary>
        public static BotAnswer<T> Changed( string sentence ) => new BotAnswer<T> { Refusal = sentence, IsChanged = true };

        /// <summary>
        /// The bot is gone or not the person's to see.
        /// </summary>
        public static BotAnswer<T> NotFound() => new BotAnswer<T> { Refusal = ChatDoorHelper.BotNotFoundMessage, IsNotFound = true };

        /// <summary>
        /// The person may not do this with the bot.
        /// </summary>
        public static BotAnswer<T> Forbidden() => new BotAnswer<T> { Refusal = ChatDoorHelper.BotNotAllowedMessage, IsForbidden = true };

        /// <summary>
        /// Another answer's refusal, carried over.
        /// </summary>
        public static BotAnswer<T> From<TOther>( BotAnswer<TOther> other ) => new BotAnswer<T> { Refusal = other.Refusal, IsNotFound = other.IsNotFound, IsForbidden = other.IsForbidden, IsUnsure = other.IsUnsure, IsChanged = other.IsChanged };
    }
}
