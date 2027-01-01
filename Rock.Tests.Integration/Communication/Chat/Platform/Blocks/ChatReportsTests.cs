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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Blocks;
using Rock.Blocks.Communication.Chat;
using Rock.Communication;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Communication.Chat.ChatReportDetail;
using Rock.ViewModels.Core.Grid;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// Chat Reports and its case page: nobody moderates a case about themselves, whichever alias
    /// the case names, in the list, on the case page, in an act or in the alert; reading needs the
    /// page's View, acting its Edit as well.
    /// </summary>
    /// <remarks>
    /// The platform sends ids only, so a stand-in platform answers with the cases a test needs and
    /// records each call. The blocks are driven directly, as Rock's block action endpoint drives
    /// them, and the alert by the events job's own run.
    /// </remarks>
    [TestClass]
    public class ChatReportsTests : DatabaseTestsBase
    {
        #region A case about the person looking

        /// <summary>
        /// A Chat Administrator never sees a case about themselves in the queue, though it names
        /// an alias of theirs that is not their primary one; another moderator sees it.
        /// </summary>
        [TestMethod]
        public void ACaseAboutTheViewerIsNeverListedToThem()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "ReportedModerator" );
                var otherAlias = scene.Fixture.AddExtraAlias( moderator );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[]
                {
                    Case( 1, otherAlias, scene.Channel ),
                    Case( 2, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel )
                };

                var theirs = scene.Rows( scene.CreateList( moderator ).GetGridData() );
                CollectionAssert.AreEqual( new[] { "2" }, theirs.Select( r => ( string ) r["key"] ).ToArray(), "a case about the moderator was listed to them" );

                var anothers = scene.Rows( scene.CreateList( scene.RockAdministratorId ).GetGridData() );
                CollectionAssert.AreEquivalent( new[] { "1", "2" }, anothers.Select( r => ( string ) r["key"] ).ToArray() );
            }
        }

        /// <summary>
        /// What a moderator removed with nobody reporting it says so in the queue, where a reported
        /// message names its reasons.
        /// </summary>
        [TestMethod]
        public void AModeratorsOwnRemovalSaysSoInTheQueue()
        {
            using ( var scene = new ReportsScene() )
            {
                var someone = scene.Fixture.PrimaryAliasGuid( scene.Fixture.AddPerson( "ReportedMember" ) );
                var removed = Case( 1, someone, scene.Channel );
                removed["source"] = "moderator";
                var reported = Case( 2, someone, scene.Channel );
                reported["reports"] = new JArray { Report( someone, "2026-12-04T15:00:00+00:00", "reported" ) };
                scene.Platform.Cases = new[] { removed, reported };

                var rows = scene.Rows( scene.CreateList( scene.RockAdministratorId ).GetGridData() ).ToDictionary( r => ( string ) r["key"], r => ( string ) r["reasons"] );

                Assert.AreEqual( "Removed by a moderator", rows["1"] );
                Assert.IsTrue( rows["2"].IsNotNullOrWhiteSpace() && rows["2"] != rows["1"], rows["2"] );
            }
        }

        /// <summary>
        /// The case page answers a case about the person looking exactly as a case that is not
        /// there, so it says nothing about one.
        /// </summary>
        [TestMethod]
        public void ACaseAboutTheViewerOpensAsNoCase()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "ReportedModerator" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( moderator ), scene.Channel ) };

                var theirs = scene.CreateDetail( moderator ).GetCase( 1 );
                var absent = scene.CreateDetail( moderator ).GetCase( 99 );

                Assert.AreEqual( HttpStatusCode.NotFound, theirs.StatusCode, "a case about the moderator opened for them" );
                Assert.AreEqual( absent.StatusCode, theirs.StatusCode );
                Assert.AreEqual( absent.Error, theirs.Error, "the case about them answers in other words than no case" );

                var anothers = scene.CreateDetail( scene.RockAdministratorId ).GetCase( 1 );
                Assert.AreEqual( HttpStatusCode.OK, anothers.StatusCode, anothers.Error );
                Assert.AreEqual( 1L, ( ( ChatReportCaseBag ) anothers.Content ).Id );
            }
        }

        /// <summary>
        /// A moderator cannot act on a case about themselves: the act is refused as no case, and
        /// the platform is never asked to act.
        /// </summary>
        [TestMethod]
        public void ACaseAboutTheViewerIsNeverActedOnByThem()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "ReportedModerator" );
                var otherAlias = scene.Fixture.AddExtraAlias( moderator );
                scene.Platform.Cases = new[] { Case( 1, otherAlias, scene.Channel ) };

                foreach ( var action in new[] { "dismiss", "remove", "restore" } )
                {
                    var result = scene.CreateDetail( moderator ).Act( 1, action );
                    Assert.AreEqual( HttpStatusCode.NotFound, result.StatusCode, action + " was not refused" );
                }

                Assert.AreEqual( 0, scene.Platform.Acts.Count, "the platform was asked to act on a case about the moderator" );
            }
        }

        #endregion A case about the person looking

        #region Who may read and who may act

        /// <summary>
        /// A moderator acts through the case page's Edit; the act names them by their primary alias.
        /// </summary>
        [TestMethod]
        public void AChatAdministratorActsAsThemselves()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };

                var result = scene.CreateDetail( moderator ).Act( 1, "dismiss" );

                Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );
                var act = scene.Platform.Acts.Single();
                Assert.AreEqual( 1L, ( long ) act["p_case_id"] );
                Assert.AreEqual( "dismiss", ( string ) act["p_action"] );
                Assert.AreEqual( scene.Fixture.PrimaryAliasGuid( moderator ).ToString( "D" ), ( string ) act["p_moderator_alias"] );
            }
        }

        /// <summary>
        /// Someone given View on the case page's block, as anyone with Administrate there could,
        /// reads cases and changes none: acting needs Edit.
        /// </summary>
        [TestMethod]
        public void ViewAloneReadsACaseAndNeverActs()
        {
            using ( var scene = new ReportsScene() )
            {
                var reader = scene.Fixture.AddPerson( "ViewOnly" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Allow( scene.DetailBlock, Authorization.VIEW, reader );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };

                Assert.AreEqual( HttpStatusCode.OK, scene.CreateDetail( reader ).GetCase( 1 ).StatusCode );
                Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateDetail( reader ).Act( 1, "dismiss" ).StatusCode );
                Assert.AreEqual( 0, scene.Platform.Acts.Count );
            }
        }

        /// <summary>
        /// Anyone else, a Chat Administrator on the Chat Ban List included, opens neither page.
        /// </summary>
        [TestMethod]
        public void NobodyElseOpensEitherPage()
        {
            using ( var scene = new ReportsScene() )
            {
                var staff = scene.Fixture.AddPerson( "Staff" );
                var banned = scene.AddChatAdministrator( "Banned" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), banned );

                foreach ( var personId in new[] { staff, banned } )
                {
                    Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateList( personId ).GetGridData().StatusCode );
                    Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateDetail( personId ).GetCase( 1 ).StatusCode );
                    Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateDetail( personId ).Act( 1, "dismiss" ).StatusCode );
                }

                Assert.AreEqual( 0, scene.Platform.Calls, "the platform is never asked" );
            }
        }

        /// <summary>
        /// Neither page opens for somebody who is not the person themselves: whoever holds an
        /// emailed link of a Chat Administrator, or a Rock administrator impersonating one. They
        /// are asked to sign in, read no reported words and act in nobody's name; the same Chat
        /// Administrator signed in opens both.
        /// </summary>
        /// <param name="road">How the session began.</param>
        [TestMethod]
        [DataRow( PersonSessionCreationSource.UserToken )]
        [DataRow( PersonSessionCreationSource.Impersonation )]
        public void NobodyOpensEitherPageAsAChatAdministratorWhoDidNotSignIn( PersonSessionCreationSource road )
        {
            const string SignInMessage = "Sign in to see the chat reports.";

            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };

                var request = scene.RequestAs( moderator, road );
                Assert.AreEqual( moderator, request.CurrentPerson?.Id, "Rock takes the request for the Chat Administrator" );
                Assert.AreEqual( road, request.PersonSession.CreationSource );

                var answers = new[]
                {
                    scene.CreateList( request ).GetGridData(),
                    scene.CreateDetail( request ).GetCase( 1 ),
                    scene.CreateDetail( request ).Act( 1, "remove" ),
                    scene.CreateDetail( request ).Act( 1, "restore" ),
                    scene.CreateDetail( request ).Act( 1, "dismiss" )
                };

                foreach ( var answer in answers )
                {
                    Assert.AreEqual( HttpStatusCode.Forbidden, answer.StatusCode );
                    Assert.AreEqual( SignInMessage, answer.Error );
                }

                var opened = ( BlockBox ) scene.CreateList( request ).GetObsidianBlockInitialization();
                Assert.AreEqual( SignInMessage, opened.ErrorMessage );
                Assert.AreEqual( 0, scene.Platform.Calls, "the platform is never asked" );

                scene.Rows( scene.CreateList( moderator ).GetGridData() );
                Assert.AreEqual( HttpStatusCode.OK, scene.CreateDetail( moderator ).GetCase( 1 ).StatusCode, "the Chat Administrator signed in" );
            }
        }

        /// <summary>
        /// Nobody known to be under the minimum age reads reports, a Chat Administrator or a Rock
        /// administrator included, and no alert reaches them. Somebody whose birthdate Rock does not
        /// hold is let in, since most staff records have none, unless Rock marks them as a child.
        /// </summary>
        [TestMethod]
        public void NobodyKnownToBeUnderTheMinimumAgeReadsReports()
        {
            using ( var scene = new ReportsScene( minimumAge: 13 ) )
            {
                var young = scene.AddChatAdministrator( "Young" );
                var unknown = scene.AddChatAdministrator( "Unknown" );
                var adult = scene.AddChatAdministrator( "Adult" );
                var youngRockAdministrator = scene.Fixture.AddPerson( "YoungRockAdministrator" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid(), youngRockAdministrator );
                var marked = scene.AddChatAdministrator( "Marked" );
                scene.SetAge( young, 12 );
                scene.SetAge( youngRockAdministrator, 12 );
                scene.LockAsChild( marked );
                scene.SetAge( adult, 40 );
                Authorization.Clear();

                foreach ( var personId in new[] { young, youngRockAdministrator, marked } )
                {
                    Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateList( personId ).GetGridData().StatusCode );
                    Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateDetail( personId ).GetCase( 1 ).StatusCode );
                    Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateDetail( personId ).Act( 1, "dismiss" ).StatusCode );
                }

                Assert.AreEqual( 0, scene.Platform.Calls, "the platform is never asked" );

                foreach ( var personId in new[] { unknown, adult } )
                {
                    scene.Rows( scene.CreateList( personId ).GetGridData() );
                }

                using ( var rockContext = new RockContext() )
                {
                    var page = PageCache.Get( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL.AsGuid() );
                    bool MayRead( int personId ) => ChatSessionHelper.MayOpenStaffPage( page, new PersonService( rockContext ).Get( personId ), rockContext );

                    Assert.IsFalse( MayRead( young ), "the alert's own question" );
                    Assert.IsFalse( MayRead( marked ), "a child whose age nobody knows" );
                    Assert.IsTrue( MayRead( unknown ) );
                }
            }
        }

        #endregion Who may read and who may act

        #region The alert

        /// <summary>
        /// The alert reaches the Chat Administrators the case page lets in, by Rock's own page
        /// security: never the person the case is about, nor one on the Chat Ban List.
        /// </summary>
        [TestMethod]
        public void TheAlertReachesOnlyChatAdministratorsTheCasePageLetsIn()
        {
            using ( var scene = new ReportsScene() )
            {
                var subject = scene.AddChatAdministrator( "AlertSubject" );
                var banned = scene.AddChatAdministrator( "AlertBanned" );
                var moderator = scene.AddChatAdministrator( "AlertModerator" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), banned );
                scene.SetEmail( subject, "subject@example.org" );
                scene.SetEmail( banned, "banned@example.org" );
                scene.SetEmail( moderator, "moderator@example.org" );

                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( subject ), scene.Channel ) };
                scene.Platform.Claims.Enqueue( new JArray( new JObject
                {
                    ["event_id"] = Guid.NewGuid().ToString(),
                    ["kind"] = "chat.reported",
                    ["payload"] = new JObject { ["case_id"] = 1, ["subject_kind"] = "message" },
                    ["attempts"] = 1
                } ).ToString( Formatting.None ) );

                var sent = scene.RunAlerts();

                var addresses = sent.SelectMany( m => m.GetRecipients().Select( r => r.To ) ).ToList();
                CollectionAssert.Contains( addresses, "moderator@example.org" );
                CollectionAssert.DoesNotContain( addresses, "subject@example.org", "the alert reached the person the case is about" );
                CollectionAssert.DoesNotContain( addresses, "banned@example.org", "the alert reached someone the case page refuses" );
            }
        }

        /// <summary>
        /// A rule on the page or on the block that shows the case shuts somebody out of it, and then out
        /// of its alert too.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void TheAlertReachesNobodyShutOutByTheCasePageOrItsBlock( bool isByThePage )
        {
            using ( var scene = new ReportsScene() )
            {
                var refused = scene.AddChatAdministrator( "AlertRefused" );
                var moderator = scene.AddChatAdministrator( "AlertLetIn" );
                scene.SetEmail( refused, "refused@example.org" );
                scene.SetEmail( moderator, "moderator@example.org" );
                scene.Deny( isByThePage ? ( Rock.Security.ISecured ) scene.DetailBlock.Page : scene.DetailBlock, Authorization.VIEW, refused );

                var someone = scene.Fixture.AddPerson( "AlertReported" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };
                scene.Platform.Claims.Enqueue( new JArray( new JObject
                {
                    ["event_id"] = Guid.NewGuid().ToString(),
                    ["kind"] = "chat.reported",
                    ["payload"] = new JObject { ["case_id"] = 1, ["subject_kind"] = "message" },
                    ["attempts"] = 1
                } ).ToString( Formatting.None ) );

                Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateDetail( refused ).GetCase( 1 ).StatusCode, "the case page refuses them" );
                Assert.AreEqual( HttpStatusCode.OK, scene.CreateDetail( moderator ).GetCase( 1 ).StatusCode );

                var addresses = scene.RunAlerts().SelectMany( m => m.GetRecipients().Select( r => r.To ) ).ToList();

                CollectionAssert.AreEqual( new[] { "moderator@example.org" }, addresses );
            }
        }

        /// <summary>
        /// The only Chat Administrator may get the sync's email and open the jobs and Chat Configuration. A
        /// report about them waits, and all of these say, whenever they are asked, what they say with no
        /// report at all. What they do say follows from who could be emailed.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        [DataRow( false )]
        [DataRow( true )]
        public void NothingTellsTheOnlyChatAdministratorOfAReportAboutThem( bool isRefusedByThePage )
        {
            using ( var scene = new ReportsScene() )
            {
                var only = scene.AddChatAdministrator( "AlertOnly" );
                var someone = scene.Fixture.AddPerson( "AlertSomeone" );
                scene.SetEmail( only, "only@example.org" );
                if ( isRefusedByThePage )
                {
                    scene.Deny( scene.DetailBlock, Authorization.VIEW, only );
                }

                (string Job, bool IsFailure, string Sync, string Page, bool IsFailing, int Emails) Said( int? reported )
                {
                    if ( reported.HasValue )
                    {
                        scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( reported.Value ), scene.Channel ) };
                        scene.Platform.Claims.Enqueue( new JArray( new JObject
                        {
                            ["event_id"] = Guid.NewGuid().ToString(),
                            ["kind"] = "chat.reported",
                            ["payload"] = new JObject { ["case_id"] = 1, ["subject_kind"] = "message" },
                            ["attempts"] = 1
                        } ).ToString( Formatting.None ) );
                    }

                    var emails = scene.RunAlerts( out var report ).Count;
                    using ( var rockContext = new RockContext() )
                    {
                        var page = ChatAttention.Read( ChatPlatformConfigurationService.Read(), null, rockContext );
                        return (report.Describe(), report.IsFailure, ChatAttention.EventsJobFailure( rockContext ), page.ReportEmailProblem, page.IsEventsJobFailing, emails);
                    }
                }

                var none = Said( null );
                Assert.AreEqual( isRefusedByThePage ? ChatPlatformEventHelper.NobodyToAlert : null, none.Sync );
                Assert.AreEqual( isRefusedByThePage ? ChatPlatformEventHelper.NobodyToAlert : ChatPlatformEventHelper.OneToAlert, none.Page );
                Assert.IsFalse( none.IsFailure );

                Assert.AreEqual( none, Said( only ), "a report about them shows" );

                var other = Said( someone );
                Assert.AreEqual( (none.IsFailure, none.Sync, none.Page, none.IsFailing), (other.IsFailure, other.Sync, other.Page, other.IsFailing) );
                Assert.AreEqual( isRefusedByThePage ? 0 : 1, other.Emails, "only their own email tells of a report on somebody else" );
            }
        }

        #endregion The alert

        #region What the case page shows

        /// <summary>
        /// A case keeps one conversation, the first report's snapshot, so moderators judge the
        /// message as the first person to report it saw it; the reports carry none of their own.
        /// </summary>
        [TestMethod]
        public void TheCasePageShowsTheFirstReportsConversation()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                var theCase = Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel );
                theCase["reports"] = new JArray
                {
                    Report( scene.Fixture.PrimaryAliasGuid( moderator ), "2026-12-04T15:00:00+00:00", "first sight" ),
                    Report( scene.Fixture.PrimaryAliasGuid( moderator ), "2026-12-04T15:10:00+00:00", "second sight" )
                };
                scene.Platform.Cases = new[] { theCase };

                var result = scene.CreateDetail( moderator ).GetCase( 1 );

                Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );
                var bag = ( ChatReportCaseBag ) result.Content;
                CollectionAssert.AreEqual( new[] { "first sight" }, bag.Snapshot.Select( m => m.Text ).ToArray() );
            }
        }

        /// <summary>
        /// Each removal's words are on the page: the last one's beside the kept conversation, since
        /// restoring brings those back, and any other's in the history where neither shows them. A
        /// message nobody edited is shown once.
        /// </summary>
        [TestMethod]
        [DataRow( true, "one, two, three", "reported", "three", "one, two, " )]
        [DataRow( false, "one, two, three", "one", "three", ", two, " )]
        [DataRow( true, "reported", "reported", null, "" )]
        [DataRow( true, "reported, one", "reported", "one", ", " )]
        public void TheCasePageShowsTheWordsOfEveryRemoval( bool isReported, string removed, string shown, string restored, string history )
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                var theCase = Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel );
                var removals = removed.Split( new[] { ", " }, StringSplitOptions.None );
                JArray Kept( string words ) => new JArray
                {
                    new JObject
                    {
                        ["id"] = 101,
                        ["body"] = words,
                        ["visibility"] = "visible",
                        ["created_at"] = "2026-12-04T14:59:00+00:00",
                        ["edited_at"] = words == "reported" ? null : $"edited to {words}"
                    }
                };
                theCase["source"] = isReported ? "report" : "moderator";
                theCase["reports"] = isReported
                    ? new JArray { Report( scene.Fixture.PrimaryAliasGuid( moderator ), "2026-12-04T15:00:00+00:00", "reported" ) }
                    : new JArray();
                theCase["snapshot"] = Kept( removals[0] );
                theCase["events"] = new JArray( removals.Select( ( words, index ) => new JObject
                {
                    ["action"] = "removed",
                    ["by_alias"] = scene.Fixture.PrimaryAliasGuid( moderator ).ToString(),
                    ["at"] = $"2026-12-04T15:0{index + 1}:00+00:00",
                    ["snapshot"] = Kept( words )
                } ) );
                scene.Platform.Cases = new[] { theCase };

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                Assert.AreEqual( shown, bag.Snapshot.Single().Text );
                Assert.AreEqual( restored, bag.RemovedMessage?.Text );
                Assert.AreEqual( history, string.Join( ", ", bag.Events.Select( e => e.RemovedMessage?.Text ) ) );
            }
        }

        /// <summary>
        /// A forward's words are another message's, frozen in its card, so a forward reported with
        /// no note of its own still shows the moderator what was forwarded: the card goes to the
        /// page as the chat drew it, without where the original opens, since the case page is no
        /// room it could open in. Any other quote goes as before, as nothing.
        /// </summary>
        [TestMethod]
        public void TheCasePageShowsWhatAReportedForwardCarried()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                var theCase = Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel );
                var report = Report( scene.Fixture.PrimaryAliasGuid( moderator ), "2026-12-04T15:00:00+00:00", "unused" );
                report["snapshot"] = new JArray
                {
                    new JObject
                    {
                        ["id"] = 101,
                        ["body"] = null,
                        ["visibility"] = "visible",
                        ["created_at"] = "2026-12-04T14:59:00+00:00",
                        ["quoted"] = new JObject
                        {
                            ["id"] = 40,
                            ["kind"] = "forward",
                            ["channel_id"] = "c0000009-0000-4000-8000-000000000000",
                            ["parent_id"] = null,
                            ["room_name"] = null,
                            ["sender_nick_name"] = "Ted",
                            ["sender_last_name"] = "Decker",
                            ["body"] = "the words that were forwarded",
                            ["visibility"] = "visible"
                        }
                    },
                    new JObject
                    {
                        ["id"] = 100,
                        ["body"] = "a plain quote",
                        ["visibility"] = "visible",
                        ["created_at"] = "2026-12-04T14:58:00+00:00",
                        ["quoted"] = new JObject
                        {
                            ["id"] = 99,
                            ["body"] = "the room's own message",
                            ["visibility"] = "visible"
                        }
                    }
                };
                theCase["reports"] = new JArray { report };
                scene.Platform.Cases = new[] { theCase };

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                var forward = bag.Snapshot.Single( m => m.Id == 101 );
                Assert.IsNotNull( forward.QuotedJson, "the forward's card was not sent to the page" );
                var card = JObject.Parse( forward.QuotedJson );
                Assert.AreEqual( "the words that were forwarded", ( string ) card["body"] );
                Assert.AreEqual( "Ted", ( string ) card["sender_nick_name"] );
                Assert.IsFalse( card.ContainsKey( "channel_id" ) || card.ContainsKey( "parent_id" ), "the card says where the original opens" );
                Assert.IsNull( bag.Snapshot.Single( m => m.Id == 100 ).QuotedJson );
            }
        }

        /// <summary>
        /// A moderator opens the reported message's own file and one it forwards. Nobody who may not
        /// read the case gets a link, nor does the person it is about, nor anybody to a file that is
        /// not this case's: Storage is then never asked.
        /// </summary>
        [TestMethod]
        public void AReportedFileOpensOnlyForWhoMayReadItsCase()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var reported = scene.AddChatAdministrator( "ReportedModerator" );
                var stranger = scene.Fixture.AddPerson( "Stranger" );
                Guid photo = Guid.NewGuid(), forwarded = Guid.NewGuid(), before = Guid.NewGuid(), another = Guid.NewGuid();
                scene.Platform.Cases = new[]
                {
                    CaseWithFiles( scene, 1, reported, photo, forwarded, before ),
                    CaseWithFiles( scene, 2, reported, another, Guid.NewGuid(), Guid.NewGuid() )
                };

                Assert.AreEqual( HttpStatusCode.Forbidden, scene.CreateDetail( stranger ).GetFileLink( 1, photo ).StatusCode );
                Assert.AreEqual( HttpStatusCode.NotFound, scene.CreateDetail( reported ).GetFileLink( 1, photo ).StatusCode, "the case is about them" );
                Assert.AreEqual( HttpStatusCode.NotFound, scene.CreateDetail( moderator ).GetFileLink( 1, another ).StatusCode, "another case's file" );
                Assert.AreEqual( HttpStatusCode.NotFound, scene.CreateDetail( moderator ).GetFileLink( 1, before ).StatusCode, "a message before the reported one keeps no file" );
                Assert.AreEqual( 0, scene.Platform.Signed.Count );

                var tenant = ChatPlatformConfigurationService.Read().TenantId;
                var opened = scene.CreateDetail( moderator ).GetFileLink( 1, photo );
                Assert.AreEqual( HttpStatusCode.OK, opened.StatusCode, opened.Error );
                Assert.AreEqual( $"https://example.supabase.co/storage/v1/object/sign/chat-attachments/{tenant}/{photo}?token=made-up", opened.Content );

                var downloaded = scene.CreateDetail( moderator ).GetFileLink( 1, forwarded );
                StringAssert.EndsWith( ( string ) downloaded.Content, $"/{forwarded}?token=made-up&download=Plan%20%26%20map.pdf" );
                CollectionAssert.AreEqual( new[] { 300, 300 }, scene.Platform.Signed.ToArray(), "a link outlives the press by minutes, no more" );
            }
        }

        [TestMethod]
        public void AReportedFileThatIsGoneSaysSo()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var photo = Guid.NewGuid();
                scene.Platform.Cases = new[] { CaseWithFiles( scene, 1, scene.Fixture.AddPerson( "ReportedMember" ), photo, Guid.NewGuid(), Guid.NewGuid() ) };

                scene.Platform.SignRefusal = (HttpStatusCode.BadRequest, "{\"statusCode\":\"404\",\"error\":\"not_found\",\"message\":\"Object not found\"}");
                var gone = scene.CreateDetail( moderator ).GetFileLink( 1, photo );
                Assert.AreEqual( HttpStatusCode.NotFound, gone.StatusCode );
                Assert.AreEqual( "This file is no longer kept.", gone.Error );

                scene.Platform.SignRefusal = (HttpStatusCode.BadGateway, string.Empty);
                var failed = scene.CreateDetail( moderator ).GetFileLink( 1, photo );
                Assert.AreEqual( HttpStatusCode.InternalServerError, failed.StatusCode );
                Assert.IsFalse( failed.Error.Contains( "no longer" ), "a Storage that does not answer says nothing about the file" );
            }
        }

        /// <summary>
        /// The case page's times are the organization's, as the Chat Reports list shows them, never
        /// the platform's UTC.
        /// </summary>
        [TestMethod]
        public void TheCasePagesTimesAreTheOrganizations()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                object opened = bag.OpenedAt;
                Assert.IsInstanceOfType( opened, typeof( DateTime ), "the page was sent the platform's time with its offset" );
                Assert.AreEqual( DateTimeOffset.Parse( "2026-12-04T15:00:00+00:00" ).ToOrganizationDateTime(), opened );
            }
        }

        /// <summary>
        /// A case once dismissed stays dismissed: reopening is not something the page offers or
        /// does, and the platform is never asked.
        /// </summary>
        [TestMethod]
        public void ACaseIsNeverReopened()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };

                var result = scene.CreateDetail( moderator ).Act( 1, "reopen" );

                Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
                Assert.AreEqual( 0, scene.Platform.Acts.Count, "the platform was asked to reopen a case" );
            }
        }

        /// <summary>
        /// A case page left open neither restores nor removes what another case removed since, and says
        /// what happened by what was pressed.
        /// </summary>
        [TestMethod]
        [DataRow( "restore", "last removed under another report" )]
        [DataRow( "remove", "already removed, under another report" )]
        public void ARemovalUnderAnotherReportIsSaidPlainly( string action, string expected )
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };
                scene.Platform.ActRefusal = "rpc.case_conflict";

                var result = scene.CreateDetail( moderator ).Act( 1, action );

                Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
                StringAssert.Contains( result.Error, expected );
            }
        }

        /// <summary>
        /// A ban from chat since the case opened is a moderator's act on it, so the case's history
        /// lists it, with who banned and when.
        /// </summary>
        [TestMethod]
        public void ABanSinceTheCaseOpenedIsInItsHistory()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), someone );

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                CollectionAssert.AreEqual( new[] { "Banned" }, bag.Events.Select( e => e.Action ).ToArray() );
            }
        }

        /// <summary>
        /// A ban made before the case opened answered something else, so the case's history
        /// leaves it out.
        /// </summary>
        [TestMethod]
        public void ABanBeforeTheCaseOpenedIsNotInItsHistory()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                var theCase = Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel );
                scene.Platform.Cases = new[] { theCase };
                var opened = DateTimeOffset.Parse( ( string ) theCase["opened_at"] ).ToOrganizationDateTime();
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), someone, m => m.CreatedDateTime = opened.AddDays( -1 ) );

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                Assert.AreEqual( 0, bag.Events.Count, "a ban from before the case opened is in its history" );
            }
        }

        /// <summary>
        /// A ban is a moderator's act on the person, not the case's answer: the case stays open,
        /// the ban is in its history, and nobody has handled the case yet.
        /// </summary>
        [TestMethod]
        public void ABanLeavesTheCaseOpenAndUnhandled()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), someone );

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                Assert.IsTrue( bag.IsOpen );
                Assert.AreEqual( "Open", bag.Status );
                CollectionAssert.AreEqual( new[] { "Banned" }, bag.Events.Select( e => e.Action ).ToArray() );
                Assert.IsNull( bag.HandledBy, "a ban was taken for the case's answer" );
                Assert.IsNull( bag.HandledAt );
            }
        }

        /// <summary>
        /// The case's own last act says who handled it and when, a later ban from chat
        /// notwithstanding.
        /// </summary>
        [TestMethod]
        public void TheCasesOwnLastActSaysWhoHandledIt()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                var theCase = Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel );
                theCase["status"] = "dismissed";
                theCase["events"] = new JArray
                {
                    new JObject
                    {
                        ["action"] = "dismissed",
                        ["by_alias"] = scene.Fixture.PrimaryAliasGuid( moderator ).ToString(),
                        ["at"] = "2026-12-04T15:05:00+00:00"
                    }
                };
                scene.Platform.Cases = new[] { theCase };
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), someone );

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                CollectionAssert.AreEqual( new[] { "Dismissed", "Banned" }, bag.Events.Select( e => e.Action ).ToArray() );
                Assert.IsNotNull( bag.HandledBy, "nobody handled a dismissed case" );
                Assert.AreEqual( "Moderator", bag.HandledBy.LastName );
                Assert.AreEqual( DateTimeOffset.Parse( "2026-12-04T15:05:00+00:00" ).ToOrganizationDateTime(), bag.HandledAt );
            }
        }

        /// <summary>
        /// Ban from Chat opens Rock's new member screen for the Chat Ban List with the case's
        /// person already chosen, so the moderator confirms the ban there with Save or leaves it
        /// with Cancel, either way back on the case.
        /// </summary>
        [TestMethod]
        public void BanFromChatOpensTheBanListsNewMemberWithTheCasesPersonChosen()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                Assert.IsNotNull( bag.BanListUrl );
                var url = bag.BanListUrl;
                var query = System.Web.HttpUtility.ParseQueryString( url.Contains( "?" ) ? url.Substring( url.IndexOf( '?' ) ) : string.Empty );
                var banListKey = GroupCache.Get( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid() ).IdKey;
                var caseUrl = new Rock.Web.PageReference( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, new Dictionary<string, string> { ["CaseId"] = "1" } ).BuildUrl();

                // Built as Rock builds any page link: a page with routes and no route table, as here, is
                // an address without its id, so the page is judged by the same builder, not by its id.
                var expected = new Rock.Web.PageReference( Rock.SystemGuid.Page.CHAT_BAN, new Dictionary<string, string>
                {
                    ["GroupMemberId"] = "0",
                    ["GroupId"] = banListKey,
                    ["PersonId"] = Rock.Utility.IdHasher.Instance.GetHash( someone ),
                    ["returnUrl"] = caseUrl
                } ).BuildUrl();
                Assert.AreEqual( expected, url, "the page chat administrators may open" );
                Assert.AreEqual( "0", query["GroupMemberId"], "a new member" );
                StringAssert.Contains( url, banListKey, "of the Chat Ban List" );
                Assert.AreEqual( Rock.Utility.IdHasher.Instance.GetHash( someone ), query["PersonId"], "with the case's person chosen" );
                Assert.AreEqual( caseUrl, query["returnUrl"], "and Save or Cancel comes back to the case" );
            }
        }

        /// <summary>
        /// An organization may keep its Chat Ban List to others than its Chat Administrators, and then
        /// the case offers them no button that would only refuse them.
        /// </summary>
        [TestMethod]
        public void ACaseOffersNoBanToAModeratorWhoMayNotManageTheBanList()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                var someone = scene.Fixture.AddPerson( "ReportedMember" );
                scene.Platform.Cases = new[] { Case( 1, scene.Fixture.PrimaryAliasGuid( someone ), scene.Channel ) };
                var rule = new Auth
                {
                    EntityTypeId = EntityTypeCache.GetId<Rock.Model.Group>().Value,
                    EntityId = GroupCache.GetId( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid() ).Value,
                    Order = -1,
                    Action = Authorization.MANAGE_MEMBERS,
                    AllowOrDeny = "D",
                    SpecialRole = SpecialRole.AllUsers
                };

                using ( var rockContext = new RockContext() )
                {
                    var rules = new AuthService( rockContext );
                    rules.Add( rule );
                    rockContext.SaveChanges();
                    Authorization.Clear();

                    try
                    {
                        Assert.IsNull( ( ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content ).BanListUrl );
                    }
                    finally
                    {
                        rules.Delete( rule );
                        rockContext.SaveChanges();
                        Authorization.Clear();
                    }
                }
            }
        }

        /// <summary>
        /// A case on a bot's post draws the bot as chat does: its face carries the first letters of
        /// its name's first and last words, as chat's face does, not Rock's one letter for a person
        /// with no first name; its messages are tagged a bot's; it has no connection status, which
        /// is a person's; and nothing offers to ban it, since a bot is never a member of chat.
        /// </summary>
        [TestMethod]
        public void ACaseOnABotsPostDrawsTheBotAsChatDoesAndOffersNoBan()
        {
            using ( var scene = new ReportsScene() )
            {
                var moderator = scene.AddChatAdministrator( "Moderator" );
                int botPersonId;
                using ( var rockContext = new RockContext() )
                {
                    var created = new ChatBotService( rockContext ).Create( "Deploy Check Bot", "Checks deploys.", null );

                    // The fixture's own key, so it takes the bot and its person away with everyone else's.
                    created.Person.ForeignKey = scene.Fixture.ForeignKey;
                    rockContext.SaveChanges();
                    botPersonId = created.PersonId;
                }

                var botAlias = scene.Fixture.PrimaryAliasGuid( botPersonId );
                var theCase = Case( 1, botAlias, scene.Channel );
                theCase["snapshot"] = new JArray
                {
                    new JObject
                    {
                        ["id"] = 101,
                        ["person_alias_guid"] = botAlias.ToString(),
                        ["sender_last_name"] = "Deploy Check Bot",
                        ["sender_is_bot"] = true,
                        ["body"] = "Sandbox deploy check",
                        ["visibility"] = "visible",
                        ["created_at"] = "2026-12-04T14:59:00+00:00"
                    }
                };
                scene.Platform.Cases = new[] { theCase };

                var bag = ( ChatReportCaseBag ) scene.CreateDetail( moderator ).GetCase( 1 ).Content;

                Assert.IsNull( bag.BanListUrl, "no ban for a bot" );
                StringAssert.Contains( bag.Subject.PhotoUrl, "Text=DB", "the face's initials as chat draws them" );
                Assert.IsNull( bag.Subject.ConnectionStatus, "no connection status" );
                Assert.IsTrue( bag.Snapshot.Single().IsBot, "the bot's message is tagged" );
            }
        }

        #endregion What the case page shows

        #region Support

        private static JObject Case( long id, Guid subjectAlias, Guid channel )
        {
            return new JObject
            {
                ["id"] = id,
                ["subject_kind"] = "message",
                ["message_id"] = 100 + id,
                ["channel_id"] = channel.ToString(),
                ["subject_alias"] = subjectAlias.ToString(),
                ["status"] = "open",
                ["opened_at"] = "2026-12-04T15:00:00+00:00",
                ["resolved_at"] = null,
                ["resolved_by"] = null,
                ["source"] = "report",
                ["snapshot"] = null,
                ["reports"] = new JArray()
            };
        }

        /// <summary>
        /// One report on case 1's message, its snapshot that one message saying what it says.
        /// </summary>
        private static JObject Report( Guid reporter, string createdAt, string says )
        {
            return new JObject
            {
                ["reporter"] = reporter.ToString(),
                ["reason"] = "spam",
                ["note"] = null,
                ["created_at"] = createdAt,
                ["snapshot"] = new JArray
                {
                    new JObject
                    {
                        ["id"] = 101,
                        ["body"] = says,
                        ["visibility"] = "visible",
                        ["created_at"] = "2026-12-04T14:59:00+00:00"
                    }
                }
            };
        }

        /// <summary>
        /// A case on a message with a photo of its own and a file it forwards, and one message
        /// before it with a file.
        /// </summary>
        private static JObject CaseWithFiles( ReportsScene scene, long id, int subject, Guid photo, Guid forwarded, Guid before )
        {
            JArray Files( Guid file, string kind, string name ) => new JArray { new JObject { ["id"] = file, ["kind"] = kind, ["name"] = name, ["size"] = 1024 } };

            var theCase = Case( id, scene.Fixture.PrimaryAliasGuid( subject ), scene.Channel );
            theCase["message_id"] = 101;
            theCase["snapshot"] = new JArray
            {
                new JObject
                {
                    ["id"] = 101,
                    ["visibility"] = "visible",
                    ["attachments"] = Files( photo, "image", "Beach.jpg" ),
                    ["quoted"] = new JObject { ["id"] = 40, ["kind"] = "forward", ["attachments"] = Files( forwarded, "file", "Plan & map.pdf" ) }
                },
                new JObject { ["id"] = 100, ["visibility"] = "visible", ["attachments"] = Files( before, "file", "Before.pdf" ) }
            };

            return theCase;
        }

        /// <summary>
        /// Both pages, a channel, the people a test adds and a stand-in platform; everything put
        /// back when disposed.
        /// </summary>
        private sealed class ReportsScene : IDisposable
        {
            private readonly IDisposable _override;

            private readonly string _platform = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION );

            private readonly List<int> _authIds = new List<int>();

            private readonly List<int> _grantedAliasIds = new List<int>();

            public ReportsScene( int? minimumAge = null )
            {
                ListBlock = BlockOf<ChatReports>( Rock.SystemGuid.Page.CHAT_REPORTS );
                DetailBlock = BlockOf<ChatReportDetail>( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL );

                Fixture = new ChatSyncProjectionFixture();
                Platform = new StandInPlatform();
                _override = ChatPlatformSyncHelper.OverrideImmediateSync( Platform );

                const string kid = "kid-chat-reports";
                Fixture.StoreConfiguration( new ChatPlatformConfiguration
                {
                    TenantId = Guid.NewGuid(),
                    IsWanted = true,
                    IsDoorOpen = true,
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test",
                    MinimumAge = minimumAge,
                    Kid = kid,
                    PrivateKey = ChatSyncProjectionFixture.CreateSigningKey( kid ).PrivateJwk
                } );

                using ( var rockContext = new RockContext() )
                {
                    var administratorsGuid = Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();
                    RockAdministratorId = new GroupMemberService( rockContext ).Queryable()
                        .Where( m => m.Group.Guid == administratorsGuid && m.GroupMemberStatus == GroupMemberStatus.Active )
                        .OrderBy( m => m.Id )
                        .Select( m => m.PersonId )
                        .First();
                }

                Channel = Fixture.AddChannel( Fixture.SharedGroupTypeId, "Reports Channel" );
            }

            public ChatSyncProjectionFixture Fixture { get; }

            public StandInPlatform Platform { get; }

            public int RockAdministratorId { get; }

            public BlockCache ListBlock { get; }

            public BlockCache DetailBlock { get; }

            /// <summary>
            /// A shared channel the cases are in.
            /// </summary>
            public Guid Channel { get; }

            private static BlockCache BlockOf<T>( string pageGuid )
            {
                var page = PageCache.Get( pageGuid.AsGuid() );
                Assert.IsNotNull( page, "the migration adds the page " + pageGuid );
                var blockTypeGuid = typeof( T ).GetCustomAttributes( typeof( Rock.SystemGuid.BlockTypeGuidAttribute ), false )
                    .Cast<Rock.SystemGuid.BlockTypeGuidAttribute>().Single().Guid;

                return page.Blocks.Single( b => b.BlockType.Guid == blockTypeGuid );
            }

            public int AddChatAdministrator( string lastName )
            {
                var personId = Fixture.AddPerson( lastName );
                Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid(), personId );
                Authorization.Clear();

                return personId;
            }

            public void SetAge( int personId, int years )
            {
                using ( var rockContext = new RockContext() )
                {
                    new PersonService( rockContext ).Get( personId ).SetBirthDate( RockDateTime.Today.AddYears( -years ) );
                    rockContext.SaveChanges();
                }
            }

            public void LockAsChild( int personId )
            {
                using ( var rockContext = new RockContext() )
                {
                    new PersonService( rockContext ).Get( personId ).IsLockedAsChild = true;
                    rockContext.SaveChanges();
                }
            }

            public void SetEmail( int personId, string email )
            {
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( personId );
                    person.Email = email;
                    person.IsEmailActive = true;
                    person.EmailPreference = EmailPreference.EmailAllowed;
                    rockContext.SaveChanges();
                }
            }

            /// <summary>
            /// Gives one person an action on an entity, taken away again when disposed.
            /// </summary>
            public void Allow( Rock.Security.ISecured entity, string action, int personId )
            {
                AddRule( entity, action, personId, "A" );
            }

            /// <summary>
            /// Refuses one person an action on an entity before any other rule is asked, until disposed.
            /// </summary>
            public void Deny( Rock.Security.ISecured entity, string action, int personId )
            {
                AddRule( entity, action, personId, "D" );
            }

            private void AddRule( Rock.Security.ISecured entity, string action, int personId, string allowOrDeny )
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

                    foreach ( var rule in new AuthService( rockContext ).Queryable().Where( a => _authIds.Contains( a.Id ) && a.EntityTypeId == entityTypeId && a.EntityId == entity.Id && a.Action == action && aliasIds.Contains( a.PersonAliasId.Value ) ) )
                    {
                        rule.AllowOrDeny = allowOrDeny;
                    }

                    rockContext.SaveChanges();
                }

                Authorization.Clear();
            }

            public List<Dictionary<string, object>> Rows( BlockActionResult result )
            {
                Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );

                return ( ( GridDataBag ) result.Content ).Rows;
            }

            /// <summary>
            /// A request Rock takes for the person though they did not sign in, by the road a
            /// browser takes: the link in an email, or a Rock administrator's Impersonate.
            /// </summary>
            public RockRequestContext RequestAs( int personId, PersonSessionCreationSource road )
            {
                var http = new Mock<IRequest>( MockBehavior.Loose );
                http.Setup( r => r.Cookies ).Returns( new Dictionary<string, string>() );
                http.Setup( r => r.RouteData ).Returns( new Dictionary<string, object>() );
                http.Setup( r => r.Headers ).Returns( new NameValueCollection() );
                http.Setup( r => r.QueryString ).Returns( new NameValueCollection() );
                http.Setup( r => r.RemoteAddress ).Returns( IPAddress.Loopback );
                var request = new RockRequestContext( http.Object, new TrackingResponseContext(), null );

                // Not disposed: the request reads its person through it.
                var rockContext = new RockContext();
                var service = new PersonSessionService( rockContext );
                var person = new PersonService( rockContext ).Get( personId );

                if ( road == PersonSessionCreationSource.UserToken )
                {
                    service.ProcessImpersonationToken( person.GetImpersonationToken(), request );
                    return request;
                }

                var administrator = new PersonService( rockContext ).Get( Fixture.AddPerson( "Administrator" ) );
                var login = new UserLogin
                {
                    UserName = Fixture.ForeignKey,
                    PersonId = administrator.Id,
                    EntityTypeId = EntityTypeCache.Get( Rock.SystemGuid.EntityType.AUTHENTICATION_DATABASE.AsGuid() ).Id,
                    IsConfirmed = true
                };
                new UserLoginService( rockContext ).Add( login );
                rockContext.SaveChanges();

                service.SignInWithSession( service.StartComponentSession( request, administrator.PrimaryAliasId.Value, login.Id, login.EntityTypeId.Value, false ), request );
                PersonSessionService.ImpersonatePerson( request, person.PrimaryAliasId.Value );

                return request;
            }

            public ChatReports CreateList( int personId )
            {
                return CreateList( ChatSyncProjectionFixture.RequestFor( new PersonService( new RockContext() ).Get( personId ) ) );
            }

            public ChatReports CreateList( RockRequestContext request )
            {
                return new ChatReports
                {
                    RockContext = new RockContext(),
                    RequestContext = request,
                    BlockCache = ListBlock,
                    PageCache = ListBlock.Page
                };
            }

            public ChatReportDetail CreateDetail( int personId )
            {
                return CreateDetail( ChatSyncProjectionFixture.RequestFor( new PersonService( new RockContext() ).Get( personId ) ) );
            }

            public ChatReportDetail CreateDetail( RockRequestContext request )
            {
                return new ChatReportDetail
                {
                    RockContext = new RockContext(),
                    RequestContext = request,
                    BlockCache = DetailBlock,
                    PageCache = DetailBlock.Page
                };
            }

            /// <summary>
            /// Runs the events job once against the stand-in platform, keeping the emails it sends.
            /// </summary>
            public List<RockEmailMessage> RunAlerts()
            {
                return RunAlerts( out _ );
            }

            public List<RockEmailMessage> RunAlerts( out ChatPlatformEventHelper.RunReport report )
            {
                var sent = new List<RockEmailMessage>();

                using ( var rockContext = new RockContext() )
                {
                    var options = new ChatPlatformEventHelper.DeliveryOptions
                    {
                        ReadChatPageUrl = () => null,
                        ReadCasePageUrl = caseId => "https://church.example.org/communications/chat-reports/" + caseId,
                        OrganizationEmail = "office@church.example.org",
                        Send = message =>
                        {
                            sent.Add( message );
                            return true;
                        }
                    };

                    report = ChatPlatformEventHelper.Run( rockContext, ChatPlatformSyncHelper.TransportFor( ChatPlatformConfigurationService.Read() ), options );
                }

                return sent;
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
                }

                Authorization.Clear();
                ChatPlatformEventHelper.ForgetHandledIds();

                _override.Dispose();
                Rock.Web.SystemSettings.SetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION, _platform );
                Fixture.Dispose();
            }
        }

        /// <summary>
        /// A chat platform that signs the church in, answers the case list, one case and an act
        /// from the cases a test gives it, hands out the claims queued, and records every call.
        /// </summary>
        private sealed class StandInPlatform : HttpMessageHandler
        {
            private readonly object _sync = new object();

            public JObject[] Cases { get; set; } = new JObject[0];

            public Queue<string> Claims { get; } = new Queue<string>();

            public List<JObject> Acts { get; } = new List<JObject>();

            /// <summary>
            /// The code the platform refuses an act with, or null where it acts.
            /// </summary>
            public string ActRefusal { get; set; }

            /// <summary>
            /// How many seconds each file's link was asked for, in order.
            /// </summary>
            public List<int> Signed { get; } = new List<int>();

            /// <summary>
            /// What Storage refuses a link with, or null where it signs.
            /// </summary>
            public (HttpStatusCode Status, string Body)? SignRefusal { get; set; }

            /// <summary>
            /// The calls about cases and events, the sign-in and the sync's own pushes not counted.
            /// </summary>
            public int Calls { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var path = request.RequestUri.AbsolutePath;

                if ( path.EndsWith( "/functions/v1/token-exchange" ) )
                {
                    return Respond( "{\"access_token\":\"stand.in.token\",\"token_type\":\"bearer\",\"expires_in\":300}" );
                }

                var text = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                var body = string.IsNullOrEmpty( text ) ? new JObject() : JObject.Parse( text );

                lock ( _sync )
                {
                    if ( path.StartsWith( "/storage/v1/object/sign/" ) )
                    {
                        Signed.Add( ( int ) body["expiresIn"] );

                        return SignRefusal.HasValue
                            ? Respond( SignRefusal.Value.Body, SignRefusal.Value.Status )
                            : Respond( new JObject { ["signedURL"] = path.Substring( "/storage/v1".Length ) + "?token=made-up" }.ToString( Formatting.None ) );
                    }

                    if ( path.EndsWith( "/rpc/chat_rock_cases" ) )
                    {
                        Calls++;
                        return Respond( new JObject { ["cases"] = new JArray( Cases.Select( c => c.DeepClone() ) ) }.ToString( Formatting.None ) );
                    }

                    if ( path.EndsWith( "/rpc/chat_rock_case" ) || path.EndsWith( "/rpc/chat_rock_case_act" ) )
                    {
                        Calls++;
                        if ( path.EndsWith( "_act" ) )
                        {
                            Acts.Add( body );

                            if ( ActRefusal != null )
                            {
                                return Respond( new JObject { ["code"] = "PT409", ["message"] = ActRefusal }.ToString( Formatting.None ), HttpStatusCode.Conflict );
                            }
                        }

                        var found = Cases.FirstOrDefault( c => ( long ) c["id"] == ( long ) body["p_case_id"] );
                        if ( found == null )
                        {
                            return path.EndsWith( "_act" )
                                ? Respond( "{\"code\":\"PT404\",\"message\":\"rpc.case_not_found\"}", HttpStatusCode.NotFound )
                                : Respond( "{\"case\":null,\"reports\":[],\"events\":[]}" );
                        }

                        var theCase = ( JObject ) found.DeepClone();
                        var reports = theCase["reports"];
                        var events = theCase["events"] ?? new JArray();
                        theCase.Remove( "reports" );
                        theCase.Remove( "events" );

                        return Respond( new JObject { ["case"] = theCase, ["reports"] = reports, ["events"] = events }.ToString( Formatting.None ) );
                    }

                    if ( path.EndsWith( "/rpc/chat_rock_events_claim" ) )
                    {
                        Calls++;
                        return Respond( Claims.Count > 0 ? Claims.Dequeue() : "[]" );
                    }

                    if ( path.EndsWith( "/rpc/chat_rock_events_ack" ) )
                    {
                        Calls++;
                        return Respond( "{\"acked\":1}" );
                    }
                }

                // A push a fixture's save began, taken.
                return Respond( "{\"aliases\":{},\"channels\":{},\"members\":{}}" );
            }

            private static Task<HttpResponseMessage> Respond( string body, HttpStatusCode code = HttpStatusCode.OK )
            {
                return Task.FromResult( new HttpResponseMessage( code ) { Content = new StringContent( body, System.Text.Encoding.UTF8, "application/json" ) } );
            }
        }

        #endregion Support
    }
}
