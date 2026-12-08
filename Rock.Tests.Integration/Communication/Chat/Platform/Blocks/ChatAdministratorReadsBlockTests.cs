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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Blocks;
using Rock.Blocks.Communication.Chat;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Jobs;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Communication.Chat.ChatAdministratorReads;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Core.Grid;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// Chat Administrator Reads: the page who may open it, the block that refuses anyone else
    /// however they reach it, and the names Rock gives the platform's ids.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Rock's block action endpoint accepts a block's Edit or Administrate in place of its View, and
    /// Edit can come from a rule on the block itself, which the page's rules never reach. So the
    /// block asks for View itself, and these drive its actions directly as that endpoint does.
    /// </para>
    /// <para>
    /// The platform sends ids only, so every name here is Rock's: a stand-in platform answers with
    /// the rows a test needs. The last test makes the real calls, for two churches restored from
    /// one Rock and so sharing its Guids.
    /// </para>
    /// </remarks>
    [TestClass]
    public class ChatAdministratorReadsBlockTests : DatabaseTestsBase
    {
        #region Who may open it

        [TestMethod]
        public void ChatAdministratorsAndRockAdministratorsMayOpenThePageAndNobodyElse()
        {
            using ( var scene = new ReadsScene() )
            {
                var chatAdministrator = scene.AddChatAdministrator( "ChatAdmin" );
                var staff = scene.Fixture.AddPerson( "Staff" );

                Assert.IsTrue( scene.MayView( scene.RockAdministratorId ), "a Rock administrator holds the signing key, so seeing this reveals nothing new" );
                Assert.IsTrue( scene.MayView( chatAdministrator ), "Chat Administrators are who the reads are about" );
                Assert.IsFalse( scene.MayView( staff ), "anyone else is denied" );

                Assert.AreEqual( HttpStatusCode.OK, scene.Load( chatAdministrator ).StatusCode );
                Assert.AreEqual( HttpStatusCode.Forbidden, scene.Load( staff ).StatusCode );
            }
        }

        [TestMethod]
        public void EditOnAnAncestorPageReachesNeitherThePageNorItsBlock()
        {
            using ( var scene = new ReadsScene() )
            {
                var staff = scene.Fixture.AddPerson( "AncestorEditor" );
                scene.Allow( PageCache.Get( Rock.SystemGuid.Page.COMMUNICATIONS_ROCK_SETTINGS.AsGuid() ), Authorization.EDIT, staff );

                Assert.IsFalse( scene.ReadsBlock.IsAuthorized( Authorization.EDIT, scene.Person( staff ) ), "the page's own Edit rules stop what its ancestors grant" );
                Assert.IsFalse( scene.ReadsBlock.IsAuthorized( Authorization.ADMINISTRATE, scene.Person( staff ) ) );
                Assert.AreEqual( HttpStatusCode.Forbidden, scene.Load( staff ).StatusCode );
                Assert.AreEqual( 0, scene.Platform.ReadRequests.Count, "the platform is never asked" );
            }
        }

        /// <summary>
        /// The endpoint lets a person with Edit on the block through as if they could view it, so
        /// the block refuses every action itself without View.
        /// </summary>
        [TestMethod]
        public void EditOnTheBlockWithoutViewIsRefusedEveryAction()
        {
            using ( var scene = new ReadsScene() )
            {
                var staff = scene.Fixture.AddPerson( "BlockEditor" );
                scene.Allow( scene.ReadsBlock, Authorization.EDIT, staff );

                Assert.IsTrue( scene.ReadsBlock.IsAuthorized( Authorization.EDIT, scene.Person( staff ) ), "the endpoint would let this person through" );
                Assert.IsFalse( scene.ReadsBlock.IsAuthorized( Authorization.VIEW, scene.Person( staff ) ) );

                var block = scene.CreateBlock( staff );
                Assert.AreEqual( HttpStatusCode.Forbidden, block.GetGridData().StatusCode );
                Assert.AreEqual( 0, scene.Platform.ReadRequests.Count, "the platform is never asked" );

                var box = ( ListBlockBox<ChatAdministratorReadsOptionsBag> ) scene.CreateBlock( staff ).GetObsidianBlockInitialization();
                Assert.IsNotNull( box.ErrorMessage, "nor does the block open for them" );
                Assert.IsNull( box.GridDefinition );
            }
        }

        [TestMethod]
        public void NobodyMakesAnEntitySetOrACommunicationFromTheList()
        {
            using ( var scene = new ReadsScene() )
            {
                var block = scene.CreateBlock( scene.RockAdministratorId );

                var set = block.CreateGridEntitySet( new GridEntitySetBag { EntityTypeKey = EntityTypeCache.Get<Person>().IdKey, Items = new List<GridEntitySetItemBag>() } );
                var communication = block.CreateGridCommunication( new GridCommunicationBag { Recipients = new List<GridEntitySetItemBag>() } );

                Assert.AreEqual( HttpStatusCode.Forbidden, set.StatusCode );
                Assert.AreEqual( HttpStatusCode.Forbidden, communication.StatusCode );
            }
        }

        [TestMethod]
        public void ChatConfigurationLinksToThePageOnlyForWhoMayOpenIt()
        {
            using ( var scene = new ReadsScene() )
            {
                var staff = scene.Fixture.AddPerson( "ConfigurationViewer" );

                var administratorBox = scene.LoadChatConfiguration( scene.RockAdministratorId );
                var staffBox = scene.LoadChatConfiguration( staff );

                // The route where the web server has registered routes, as a running Rock has; this
                // process has none, so the page's own address.
                var page = PageCache.Get( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS.AsGuid() );
                Assert.IsTrue( administratorBox.AdministratorReadsUrl == "/page/" + page.Id || administratorBox.AdministratorReadsUrl?.EndsWith( "/communications/chat-administrator-reads" ) == true,
                    "the link leads to the reads page: " + administratorBox.AdministratorReadsUrl );
                Assert.IsNull( staffBox.AdministratorReadsUrl, "a link to a page that refuses them would only lead to a refusal" );
            }
        }

        /// <summary>
        /// Anyone with Administrate on a page may add a block to it, and the block's View then
        /// follows that page. The list is only ever read through the block on the reads page.
        /// </summary>
        [TestMethod]
        public void TheBlockPlacedOnAnotherPageListsNothing()
        {
            using ( var scene = new ReadsScene() )
            {
                var staff = scene.Fixture.AddPerson( "OtherPageViewer" );
                var otherPage = PageCache.Get( Rock.SystemGuid.Page.COMMUNICATIONS_ROCK_SETTINGS.AsGuid() );
                scene.Allow( otherPage, Authorization.VIEW, staff );
                var placed = scene.AddReadsBlockTo( otherPage );

                Assert.IsTrue( placed.IsAuthorized( Authorization.VIEW, scene.Person( staff ) ), "the placed block's View follows the page it is on" );

                Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateBlock( staff, placed, otherPage ).GetGridData().StatusCode );
                Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateBlock( scene.RockAdministratorId, placed, otherPage ).GetGridData().StatusCode,
                    "not even for a Rock administrator, so no copy of the list lives anywhere else" );
                Assert.AreEqual( 0, scene.Platform.ReadRequests.Count, "the platform is never asked" );

                var box = ( ListBlockBox<ChatAdministratorReadsOptionsBag> ) scene.CreateBlock( staff, placed, otherPage ).GetObsidianBlockInitialization();
                Assert.IsNotNull( box.ErrorMessage, "nor does the placed block open" );
                Assert.IsNull( box.GridDefinition );
            }
        }

        /// <summary>
        /// The block action endpoint takes any page the person may view, so the block's own View is
        /// asked, never that of the page the request names.
        /// </summary>
        [TestMethod]
        public void ViewIsTheBlocksOwnNeverThatOfThePageTheRequestNames()
        {
            using ( var scene = new ReadsScene() )
            {
                var staff = scene.Fixture.AddPerson( "NamedPageViewer" );
                var namedPage = PageCache.Get( Rock.SystemGuid.Page.COMMUNICATIONS_ROCK_SETTINGS.AsGuid() );
                scene.Allow( namedPage, Authorization.VIEW, staff );

                Assert.IsTrue( namedPage.IsAuthorized( Authorization.VIEW, scene.Person( staff ) ), "the request names a page they may view" );

                Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateBlock( staff, scene.ReadsBlock, namedPage ).GetGridData().StatusCode );
                Assert.AreEqual( 0, scene.Platform.ReadRequests.Count, "the platform is never asked" );

                var box = ( ListBlockBox<ChatAdministratorReadsOptionsBag> ) scene.CreateBlock( staff, scene.ReadsBlock, namedPage ).GetObsidianBlockInitialization();
                Assert.IsNotNull( box.ErrorMessage );
            }
        }

        /// <summary>
        /// Chat refuses a person on the Chat Ban List, Chat Administrators included, so the list of
        /// what Chat Administrators read does too, as chat's own list of reads did.
        /// </summary>
        [TestMethod]
        public void AChatAdministratorOnTheChatBanListIsRefused()
        {
            using ( var scene = new ReadsScene() )
            {
                var banned = scene.AddChatAdministrator( "Banned" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), banned );

                Assert.IsTrue( scene.MayView( banned ), "the page's rules still admit the role" );

                Assert.AreEqual( HttpStatusCode.Forbidden, scene.Load( banned ).StatusCode );
                Assert.AreEqual( 0, scene.Platform.ReadRequests.Count, "the platform is never asked" );

                var box = ( ListBlockBox<ChatAdministratorReadsOptionsBag> ) scene.CreateBlock( banned ).GetObsidianBlockInitialization();
                Assert.IsNotNull( box.ErrorMessage, "nor does the block open for them" );
                Assert.IsNull( box.GridDefinition );

                Assert.IsNull( scene.LoadChatConfiguration( banned ).AdministratorReadsUrl, "nor does Chat Configuration link them to it" );
            }
        }

        #endregion Who may open it

        #region Names

        [TestMethod]
        public void TheNamesAreRocksMergedReadersShownAsTheSurvivorAndDeletedChannelsByTheirStoredName()
        {
            using ( var scene = new ReadsScene() )
            {
                var survivor = scene.Fixture.AddPerson( "Survivor" );
                var mergedAlias = scene.Fixture.AddExtraAlias( survivor );
                var unknownAlias = Guid.NewGuid();
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Elders" );
                var deletedRoom = Guid.NewGuid();
                var readAt = new DateTimeOffset( 2026, 11, 30, 16, 5, 9, TimeSpan.Zero );

                scene.Platform.Answer( ReadsBody(
                    Read( mergedAlias, room, "Elders before the rename", readAt ),
                    Read( unknownAlias, deletedRoom, "Youth leaders", readAt.AddMinutes( -1 ) ) ) );

                var rows = scene.Rows( scene.Load( scene.RockAdministratorId ) );

                Assert.AreEqual( 2, rows.Count );

                var merged = ( PersonFieldBag ) rows[0]["person"];
                Assert.AreEqual( "Survivor", merged.LastName, "a read under a merged alias shows the person who holds it now" );
                Assert.AreEqual( scene.Person( survivor ).IdKey, merged.IdKey );
                Assert.AreEqual( "Elders", rows[0]["channel"], "a channel still in Rock shows its current name" );
                Assert.AreEqual( readAt, ( DateTimeOffset ) rows[0]["readAt"], "the instant the platform recorded" );
                Assert.AreEqual( RockDateTime.OrgTimeZoneInfo.GetUtcOffset( readAt ), ( ( DateTimeOffset ) rows[0]["readAt"] ).Offset, "shown in the organization's time" );

                var unknown = ( PersonFieldBag ) rows[1]["person"];
                Assert.AreEqual( "Unknown person", $"{unknown.NickName} {unknown.LastName}".Trim(), "an alias Rock no longer has" );
                Assert.IsNull( unknown.IdKey, "and no link to anyone" );
                Assert.AreEqual( "Youth leaders (deleted)", rows[1]["channel"], "a channel Rock no longer has keeps the name it had when read" );

                Assert.AreNotEqual( rows[0]["key"], rows[1]["key"], "each row has its own key" );
            }
        }

        #endregion Names

        #region Filters

        [TestMethod]
        public void ThePersonFilterAsksForEveryAliasThatPersonHolds()
        {
            using ( var scene = new ReadsScene() )
            {
                var reader = scene.Fixture.AddPerson( "Reader" );
                var mergedAlias = scene.Fixture.AddExtraAlias( reader );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Deacons" );

                scene.SetFilters( scene.RockAdministratorId,
                    person: scene.Fixture.PrimaryAliasGuid( reader ),
                    channel: room,
                    dateRange: "DateRange|||2026-01-01|2026-01-31" );

                Assert.AreEqual( HttpStatusCode.OK, scene.Load( scene.RockAdministratorId ).StatusCode );

                var request = scene.Platform.ReadRequests.Single();
                CollectionAssert.AreEquivalent(
                    new[] { scene.Fixture.PrimaryAliasGuid( reader ), mergedAlias },
                    request["p_reader_aliases"].Select( a => ( Guid ) a ).ToArray(),
                    "a read is recorded under whichever alias the reader held then" );
                Assert.AreEqual( room, ( Guid ) request["p_channel_id"] );

                // Bounds go as instants with the organization's offset, the end the start of the day after the last.
                Assert.AreEqual( new DateTime( 2026, 1, 1 ).ToRockDateTimeOffset().ToString( "o" ), ( string ) request["p_from"] );
                Assert.AreEqual( new DateTime( 2026, 2, 1 ).ToRockDateTimeOffset().ToString( "o" ), ( string ) request["p_to"] );
            }
        }

        [TestMethod]
        public void WithNoFiltersSetTheListIsTheLastTwelveMonths()
        {
            using ( var scene = new ReadsScene() )
            {
                scene.SetFilters( scene.RockAdministratorId, person: null, channel: null, dateRange: null );

                scene.CreateBlock( scene.RockAdministratorId ).GetObsidianBlockInitialization();
                Assert.AreEqual( HttpStatusCode.OK, scene.Load( scene.RockAdministratorId ).StatusCode );

                var request = scene.Platform.ReadRequests.Single();
                Assert.IsNull( request["p_reader_aliases"], "no person filter is sent as none, never as an empty list" );
                Assert.IsNull( request["p_channel_id"] );

                var from = DateTimeOffset.Parse( ( string ) request["p_from"] );
                var to = DateTimeOffset.Parse( ( string ) request["p_to"] );
                Assert.IsTrue( to > RockDateTime.Now.ToRockDateTimeOffset(), "the range runs to now" );

                // Rock's Last 12 Months is this month and the eleven before it, and never runs past
                // today, so it ends at the start of tomorrow. Counting whole months between those
                // bounds gives twelve only on a month's last day, so the bounds are read exactly.
                var today = RockDateTime.Today;
                Assert.AreEqual( new DateTime( today.Year, today.Month, 1 ).AddMonths( -11 ).ToRockDateTimeOffset(), from, "and back to the first of the month eleven before this one" );
                Assert.AreEqual( today.AddDays( 1 ).ToRockDateTimeOffset(), to, "through the end of today" );
            }
        }

        #endregion Filters

        #region Failure

        /// <summary>
        /// A page that fails fails the list with the block's own sentence: an empty or partial grid
        /// would read as an audit with nothing, or less, in it.
        /// </summary>
        [TestMethod]
        public void APageThatFailsShowsTheErrorAndNoRows()
        {
            using ( var scene = new ReadsScene() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Elders" );
                var fullPage = ReadsBody( Enumerable.Range( 0, 500 )
                    .Select( i => Read( Guid.NewGuid(), room, "Elders", new DateTimeOffset( 2026, 11, 30, 12, 0, 0, TimeSpan.Zero ).AddSeconds( -i ) ) )
                    .ToArray() );

                scene.Platform.Answer( fullPage, Respond( HttpStatusCode.BadRequest,
                    "{\"code\":\"PT400\",\"message\":\"rpc.bad_request\",\"hint\":\"the platform's own sentence\"}" ) );

                var result = scene.Load( scene.RockAdministratorId );

                Assert.AreNotEqual( HttpStatusCode.OK, result.StatusCode, "a failed load is an error, not a grid" );
                Assert.IsNull( result.Content as GridDataBag, "with no rows at all" );
                Assert.IsFalse( ( result.Error ?? string.Empty ).Contains( "own sentence" ) || ( result.Error ?? string.Empty ).Contains( "rpc.bad_request" ),
                    "the platform's words are not shown" );
                Assert.IsFalse( string.IsNullOrWhiteSpace( result.Error ), "the block says the reads could not be loaded" );
                Assert.AreEqual( 2, scene.Platform.ReadRequests.Count );
            }
        }

        [TestMethod]
        public void WithChatNotSetUpTheListSaysSoRatherThanShowingNothing()
        {
            using ( var scene = new ReadsScene( isPlatformConfigured: false ) )
            {
                var result = scene.Load( scene.RockAdministratorId );

                Assert.AreNotEqual( HttpStatusCode.OK, result.StatusCode );
                Assert.IsFalse( string.IsNullOrWhiteSpace( result.Error ) );
                Assert.AreEqual( 0, scene.Platform.ReadRequests.Count );

                // Nothing changes by asking again, so it is neither a server fault nor "try again".
                Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
                StringAssert.Contains( result.Error, "not set up" );
                Assert.IsFalse( result.Error.Contains( "Try again" ), result.Error );

                var box = ( ListBlockBox<ChatAdministratorReadsOptionsBag> ) scene.CreateBlock( scene.RockAdministratorId ).GetObsidianBlockInitialization();
                Assert.AreEqual( result.Error, box.ErrorMessage, "the page says so in place of an empty grid" );
                Assert.IsNull( box.GridDefinition );
            }
        }

        /// <summary>
        /// The platform filters by at most 100 aliases. A person merged past that is a fact of the
        /// filter, not a fault to retry, so the list says what to do instead.
        /// </summary>
        [TestMethod]
        public void APersonWithMoreAliasesThanTheFilterTakesIsToldSoNotToTryAgain()
        {
            using ( var scene = new ReadsScene() )
            {
                var reader = scene.Fixture.AddPerson( "ManyMerges" );
                for ( var i = 0; i < 100; i++ )
                {
                    scene.Fixture.AddExtraAlias( reader );
                }

                scene.SetFilters( scene.RockAdministratorId, person: scene.Fixture.PrimaryAliasGuid( reader ), channel: null, dateRange: null );

                var result = scene.Load( scene.RockAdministratorId );

                Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
                StringAssert.Contains( result.Error, "more than 100" );
                StringAssert.Contains( result.Error, "Person filter" );
                Assert.IsFalse( result.Error.Contains( "Try again" ), result.Error );
                Assert.AreEqual( 0, scene.Platform.ReadRequests.Count, "a call the platform would refuse is not made" );
            }
        }

        #endregion Failure

        #region Another church

        /// <summary>
        /// Two churches restored from one Rock share its Guids, so the same reader and channel exist
        /// in both. A read in one is never listed by the other's Rock, filtered by that very reader
        /// and channel.
        /// </summary>
        /// <remarks>
        /// Against a real platform, named as <see cref="LocalChatPlatform"/> describes; Inconclusive
        /// without one.
        /// </remarks>
        [TestMethod]
        [TestCategory( "ChatPlatformEndToEnd" )]
        public void AnotherChurchsReadUnderTheSameGuidsIsNeverListed()
        {
            var platform = LocalChatPlatform.FromEnvironment();

            using ( var scene = new ReadsScene( new HttpClientHandler() ) )
            {
                var here = platform.ProvisionChurch();
                var there = platform.ProvisionChurch();

                scene.Fixture.EnsureChatPeopleGroup();
                var lobby = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Lobby" );
                // The fixture's type pins every room and makes it public, so only the chat overrides
                // make one a private room an administrator reads; the group's own IsPublic is not chat's.
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Elders", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = false;
                } );
                var reader = scene.AddChatAdministrator( "Reader" );
                var member = scene.Fixture.AddPerson( "Member" );
                scene.Fixture.AddMember( lobby, reader );
                scene.Fixture.AddMember( room, member );

                foreach ( var church in new[] { here, there } )
                {
                    scene.Fixture.StoreConfiguration( church );
                    using ( var rockContext = new RockContext() )
                    {
                        var run = ChatPlatformSync.Run( rockContext, church, true );
                        Assert.IsFalse( run.IsFailure, run.Message );
                    }

                    Assert.IsNotNull( platform.WaitForMember( church.TenantId.Value, room, scene.Fixture.PrimaryAliasGuid( member ), r => r != null ),
                        "the room is on the platform for both churches, under the same Guid" );
                }

                ReadAsChatAdministrator( there, scene.Person( reader ), room );

                scene.SetFilters( scene.RockAdministratorId, person: scene.Fixture.PrimaryAliasGuid( reader ), channel: room, dateRange: null );

                scene.Fixture.StoreConfiguration( here );
                Assert.AreEqual( 0, scene.Rows( scene.Load( scene.RockAdministratorId ) ).Count, "the other church's read is never listed here" );

                scene.Fixture.StoreConfiguration( there );
                var listed = scene.Rows( scene.Load( scene.RockAdministratorId ) );
                Assert.AreEqual( 1, listed.Count, "and is listed by its own church, so the empty list above is not an empty platform" );
                Assert.AreEqual( "Elders", listed[0]["channel"] );
            }
        }

        #endregion Another church

        #region Support

        private static JObject Read( Guid readerAlias, Guid channelId, string channelName, DateTimeOffset readAt )
        {
            return new JObject
            {
                ["reader_alias"] = readerAlias.ToString(),
                ["channel_id"] = channelId.ToString(),
                ["channel_name"] = channelName,
                ["read_at"] = readAt.ToUniversalTime().ToString( "yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'" )
            };
        }

        private static Func<HttpResponseMessage> ReadsBody( params JObject[] reads )
        {
            var body = new JObject { ["reads"] = new JArray( reads ) }.ToString( Newtonsoft.Json.Formatting.None );

            return Respond( HttpStatusCode.OK, body );
        }

        private static Func<HttpResponseMessage> Respond( HttpStatusCode status, string body )
        {
            return () => new HttpResponseMessage( status ) { Content = new StringContent( body, Encoding.UTF8, "application/json" ) };
        }

        /// <summary>
        /// A Chat Administrator's Read of a private room, made on the platform under their own
        /// person token, as Browse channels makes it.
        /// </summary>
        private static void ReadAsChatAdministrator( ChatPlatformConfiguration church, Person reader, Guid room )
        {
            using ( var http = new HttpClient() )
            using ( var rockContext = new RockContext() )
            {
                var context = ChatSessionHelper.BuildSessionContext( reader, church, rockContext );
                var minted = ChatSessionHelper.TryMintChurchToken( reader, context, rockContext );
                Assert.AreEqual( ChatMintGate.Ok, minted.Gate, "the reader may use chat" );

                string platformToken;
                using ( var exchange = new HttpRequestMessage( HttpMethod.Post, church.ProjectUrl.TrimEnd( '/' ) + "/functions/v1/token-exchange" ) )
                {
                    exchange.Headers.TryAddWithoutValidation( "apikey", church.PublishableKey );
                    exchange.Headers.TryAddWithoutValidation( "Authorization", "Bearer " + minted.ChurchToken );

                    using ( var response = http.SendAsync( exchange ).GetAwaiter().GetResult() )
                    {
                        var text = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        Assert.IsTrue( response.IsSuccessStatusCode, $"the exchange refused the reader: HTTP {( int ) response.StatusCode} {text}" );
                        platformToken = ( string ) JObject.Parse( text )["access_token"];
                    }
                }

                using ( var read = new HttpRequestMessage( HttpMethod.Post, church.ProjectUrl.TrimEnd( '/' ) + "/rest/v1/rpc/chat_read_as_administrator" ) )
                {
                    read.Headers.TryAddWithoutValidation( "apikey", church.PublishableKey );
                    read.Headers.TryAddWithoutValidation( "Authorization", "Bearer " + platformToken );
                    read.Content = new StringContent( new JObject { ["p_channel_id"] = room.ToString() }.ToString(), Encoding.UTF8, "application/json" );

                    using ( var response = http.SendAsync( read ).GetAwaiter().GetResult() )
                    {
                        var text = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        Assert.IsTrue( response.IsSuccessStatusCode, $"the Read was refused: HTTP {( int ) response.StatusCode} {text}" );
                        Assert.AreNotEqual( JTokenType.Null, JObject.Parse( text )["read_at"]?.Type ?? JTokenType.Null, "the Read was recorded: " + text );
                    }
                }
            }
        }

        /// <summary>
        /// The reads page as the migration made it, chat set up against a stand-in platform unless a
        /// test brings its own transport, and the rows a test adds taken away again when disposed.
        /// </summary>
        private sealed class ReadsScene : IDisposable
        {
            private readonly IDisposable _override;

            private readonly string _platform = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION );

            private readonly List<int> _blockIds = new List<int>();

            private readonly List<int> _authIds = new List<int>();

            // The grant is audited under the person it names, and the audit must go before them.
            private readonly List<int> _grantedAliasIds = new List<int>();

            public ReadsScene( HttpMessageHandler transport = null, bool isPlatformConfigured = true )
            {
                // Found before anything is changed, so a missing page leaves nothing to put back.
                var page = PageCache.Get( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS.AsGuid() );
                Assert.IsNotNull( page, "the migration adds the reads page" );
                var blockTypeGuid = typeof( ChatAdministratorReads ).GetCustomAttributes( typeof( Rock.SystemGuid.BlockTypeGuidAttribute ), false )
                    .Cast<Rock.SystemGuid.BlockTypeGuidAttribute>().Single().Guid;
                ReadsBlock = page.Blocks.Single( b => b.BlockType.Guid == blockTypeGuid );

                Fixture = new ChatSyncProjectionFixture();
                Platform = new StandInPlatform();
                _override = ChatPlatformSyncHelper.OverrideImmediateSync( transport ?? Platform );

                if ( isPlatformConfigured && transport == null )
                {
                    const string kid = "kid-administrator-reads";
                    Fixture.StoreConfiguration( new ChatPlatformConfiguration
                    {
                        TenantId = Guid.NewGuid(),
                        ProjectUrl = "https://example.supabase.co",
                        PublishableKey = "sb_publishable_test",
                        Kid = kid,
                        PrivateKey = ChatSyncProjectionFixture.CreateSigningKey( kid ).PrivateJwk
                    } );
                }
                else if ( !isPlatformConfigured )
                {
                    Rock.Web.SystemSettings.SetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION, string.Empty );
                }

                using ( var rockContext = new RockContext() )
                {
                    var administratorsGuid = Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();
                    RockAdministratorId = new GroupMemberService( rockContext ).Queryable()
                        .Where( m => m.Group.Guid == administratorsGuid && m.GroupMemberStatus == GroupMemberStatus.Active )
                        .OrderBy( m => m.Id )
                        .Select( m => m.PersonId )
                        .First();
                }
            }

            public ChatSyncProjectionFixture Fixture { get; }

            public StandInPlatform Platform { get; }

            public int RockAdministratorId { get; }

            /// <summary>
            /// The reads block on the reads page.
            /// </summary>
            public BlockCache ReadsBlock { get; }

            /// <summary>
            /// A person in the Chat Administrators security role.
            /// </summary>
            public int AddChatAdministrator( string lastName )
            {
                var personId = Fixture.AddPerson( lastName );
                Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid(), personId );
                Authorization.Clear();

                return personId;
            }

            public Person Person( int personId )
            {
                var rockContext = new RockContext();
                return new PersonService( rockContext ).Get( personId );
            }

            /// <summary>
            /// Whether a person may open the reads page and its block, by the rules the migration added.
            /// </summary>
            public bool MayView( int personId )
            {
                var person = Person( personId );
                var page = PageCache.Get( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS.AsGuid() );

                Assert.AreEqual( page.IsAuthorized( Authorization.VIEW, person ), ReadsBlock.IsAuthorized( Authorization.VIEW, person ),
                    "the block takes its View from its page" );

                return page.IsAuthorized( Authorization.VIEW, person );
            }

            /// <summary>
            /// Gives one person an action on an entity, taken away again when disposed.
            /// </summary>
            public void Allow( ISecured entity, string action, int personId )
            {
                using ( var rockContext = new RockContext() )
                {
                    Authorization.AllowPerson( entity, action, new PersonService( rockContext ).Get( personId ), rockContext );

                    var entityTypeId = entity.TypeId;
                    var aliasIds = new PersonAliasService( rockContext ).Queryable().Where( a => a.PersonId == personId ).Select( a => a.Id ).ToList();
                    _authIds.AddRange( new AuthService( rockContext ).Queryable()
                        .Where( a => a.EntityTypeId == entityTypeId && a.EntityId == entity.Id && a.PersonAliasId.HasValue && aliasIds.Contains( a.PersonAliasId.Value ) )
                        .Select( a => a.Id ) );
                    _grantedAliasIds.AddRange( aliasIds );
                }

                Authorization.Clear();
            }

            /// <summary>
            /// Sets the filters a person keeps on the list, as its settings would.
            /// </summary>
            public void SetFilters( int personId, Guid? person, Guid? channel, string dateRange )
            {
                var preferences = CreateBlock( personId ).GetBlockPersonPreferences();

                preferences.SetValue( "filter-person", person.HasValue ? new ListItemBag { Value = person.Value.ToString() }.ToJson() : string.Empty );
                preferences.SetValue( "filter-channel", channel.HasValue ? new ListItemBag { Value = channel.Value.ToString() }.ToJson() : string.Empty );
                preferences.SetValue( "filter-read-date-range", dateRange ?? string.Empty );
                preferences.Save();
            }

            /// <summary>
            /// Loads the list as the grid asks for it.
            /// </summary>
            public BlockActionResult Load( int personId )
            {
                return CreateBlock( personId ).GetGridData();
            }

            /// <summary>
            /// The rows of a list that loaded.
            /// </summary>
            public List<Dictionary<string, object>> Rows( BlockActionResult result )
            {
                Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );

                return ( ( GridDataBag ) result.Content ).Rows;
            }

            /// <summary>
            /// Builds the block as a request from this person would: the reads block on the reads
            /// page unless a test names another block, or another page as the request's own.
            /// </summary>
            public ChatAdministratorReads CreateBlock( int personId, BlockCache block = null, PageCache page = null )
            {
                var rockContext = new RockContext();
                var person = new PersonService( rockContext ).Get( personId );

                return new ChatAdministratorReads
                {
                    RockContext = rockContext,
                    RequestContext = new RockRequestContext { CurrentUser = new UserLogin { Person = person, PersonId = person.Id } },
                    BlockCache = block ?? ReadsBlock,
                    PageCache = page ?? ( block ?? ReadsBlock ).Page
                };
            }

            /// <summary>
            /// Adds a reads block to another page, as anyone with Administrate on that page may,
            /// taken away again when disposed.
            /// </summary>
            public BlockCache AddReadsBlockTo( PageCache page )
            {
                using ( var rockContext = new RockContext() )
                {
                    var block = new Block
                    {
                        Guid = Guid.NewGuid(),
                        PageId = page.Id,
                        BlockTypeId = ReadsBlock.BlockTypeId,
                        Zone = "Main",
                        Name = "Chat Administrator Reads",
                        Order = 99
                    };

                    new BlockService( rockContext ).Add( block );
                    rockContext.SaveChanges();
                    _blockIds.Add( block.Id );

                    return BlockCache.Get( block.Id );
                }
            }

            /// <summary>
            /// Opens Chat Configuration as this person.
            /// </summary>
            public ChatConfigurationInitializationBox LoadChatConfiguration( int personId )
            {
                var rockContext = new RockContext();
                var person = new PersonService( rockContext ).Get( personId );
                var blockTypeGuid = typeof( ChatConfiguration ).GetCustomAttributes( typeof( Rock.SystemGuid.BlockTypeGuidAttribute ), false )
                    .Cast<Rock.SystemGuid.BlockTypeGuidAttribute>().Single().Guid;
                var blockId = new BlockService( rockContext ).Queryable()
                    .Where( b => b.BlockType.Guid == blockTypeGuid && b.PageId.HasValue )
                    .Select( b => b.Id )
                    .First();
                var blockCache = BlockCache.Get( blockId );

                var block = new ChatConfiguration
                {
                    RockContext = rockContext,
                    RequestContext = new RockRequestContext { CurrentUser = new UserLogin { Person = person, PersonId = person.Id } },
                    BlockCache = blockCache,
                    PageCache = blockCache.Page
                };

                return ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization();
            }

            public void Dispose()
            {
                using ( var rockContext = new RockContext() )
                {
                    var service = new AuthService( rockContext );
                    service.DeleteRange( service.Queryable().Where( a => _authIds.Contains( a.Id ) ) );
                    rockContext.SaveChanges();

                    var audits = new AuthAuditLogService( rockContext );
                    audits.DeleteRange( audits.Queryable().Where( a => a.PersonAliasId.HasValue && _grantedAliasIds.Contains( a.PersonAliasId.Value ) ) );
                    rockContext.SaveChanges();

                    var blocks = new BlockService( rockContext );
                    blocks.DeleteRange( blocks.Queryable().Where( b => _blockIds.Contains( b.Id ) ) );
                    rockContext.SaveChanges();
                }

                Authorization.Clear();

                // The administrator's filters are put back, so the next test starts from none.
                SetFilters( RockAdministratorId, null, null, null );

                _override.Dispose();
                Rock.Web.SystemSettings.SetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION, _platform );
                Fixture.Dispose();
            }
        }

        /// <summary>
        /// A chat platform that signs the church in and answers the reads list from a script,
        /// recording each list request's body.
        /// </summary>
        private sealed class StandInPlatform : HttpMessageHandler
        {
            private readonly object _sync = new object();

            private Func<HttpResponseMessage>[] _answers = { ReadsBody() };

            private int _calls;

            public List<JObject> ReadRequests { get; } = new List<JObject>();

            /// <summary>
            /// Answers the list's pages in turn, repeating the last.
            /// </summary>
            public void Answer( params Func<HttpResponseMessage>[] answers )
            {
                _answers = answers;
            }

            protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var path = request.RequestUri.AbsolutePath;

                if ( path.EndsWith( "/functions/v1/token-exchange" ) )
                {
                    return Task.FromResult( Respond( HttpStatusCode.OK, "{\"access_token\":\"stand.in.token\",\"token_type\":\"bearer\",\"expires_in\":300}" )() );
                }

                if ( path.EndsWith( "/rpc/chat_rock_admin_reads" ) )
                {
                    lock ( _sync )
                    {
                        // Dates left as sent, so a bound reads back exactly as Rock wrote it.
                        using ( var reader = new Newtonsoft.Json.JsonTextReader( new System.IO.StringReader( request.Content.ReadAsStringAsync().GetAwaiter().GetResult() ) ) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None } )
                        {
                            ReadRequests.Add( JObject.Load( reader ) );
                        }

                        var answer = _answers[Math.Min( _calls, _answers.Length - 1 )];
                        _calls++;

                        return Task.FromResult( answer() );
                    }
                }

                // A push a fixture's save began; nothing here reads its answer.
                return Task.FromResult( Respond( HttpStatusCode.OK, "{}" )() );
            }
        }

        #endregion Support
    }
}
