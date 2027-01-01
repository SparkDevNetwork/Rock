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
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Communication.Chat;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Model;
using Rock.SystemKey;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// What Chat Configuration's tabs show and change, driven through the block: the two lists of
    /// people, chat's address, what needs attention, and Stream's own settings.
    /// </summary>
    [TestClass]
    public class ChatConfigurationTabsTests : DatabaseTestsBase
    {
        #region People

        [TestMethod]
        public void ABanAndItsEndCountAtOnce()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );

                var banned = People( scene, block => block.BanPerson( scene.Alias( ada ), " Rude to everybody " ) );
                var row = banned.People.Single( p => p.Person.LastName == "Ada" );
                Assert.AreEqual( "Rude to everybody", row.Note );
                Assert.AreEqual( RockDateTime.Today, row.AddedDateTime?.Date );
                Assert.AreEqual( "banned", scene.OpenSession( ada ).Gate );
                Assert.IsTrue( scene.Platform.Pushes.Count > 0, "the answer waited for the platform to have it" );

                Assert.IsFalse( People( scene, block => block.UnbanPerson( row.Key ) ).People.Any( p => p.Person.LastName == "Ada" ) );
                Assert.AreEqual( "ok", scene.OpenSession( ada ).Gate );

                row = People( scene, block => block.BanPerson( scene.Alias( ada ), null ) ).People.Single( p => p.Person.LastName == "Ada" );
                Assert.IsTrue( row.Note.IsNullOrWhiteSpace(), "why they were banned before is not why they are now" );
            }
        }

        [TestMethod]
        public void AChatAdministratorIsAddedOnceAndTakenAway()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var ben = scene.AddChatPerson( "Ben" );
                scene.AddToBanList( ben );

                People( scene, block => block.AddChatAdministrator( scene.Alias( ada ) ) );
                var row = People( scene, block => block.AddChatAdministrator( scene.Alias( ada ) ) ).People.Single( p => p.Person.LastName == "Ada" );

                using ( var rockContext = new RockContext() )
                {
                    Assert.IsTrue( Rock.Communication.Chat.Platform.Session.ChatSessionHelper.IsChatAdministrator( ada, rockContext ) );
                }

                // A key of the other list names nobody on this one.
                var ban = Open( scene ).BannedPeople.People.Single( p => p.Person.LastName == "Ben" );
                People( scene, block => block.RemoveChatAdministrator( ban.Key ) );
                Assert.AreEqual( "banned", scene.OpenSession( ben ).Gate );

                Assert.IsFalse( People( scene, block => block.RemoveChatAdministrator( row.Key ) ).People.Any( p => p.Person.LastName == "Ada" ) );
            }
        }

        /// <summary>
        /// The right to edit this screen is not the right to edit the group, nor the other way round.
        /// </summary>
        [TestMethod]
        public void OnlyWhoMayEditTheGroupChangesItsList()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var editor = new PersonService( rockContext ).Get( scene.AddChatPerson( "Editor" ) );
                var block = ChatConfigurationSaveTests.CreateBlock( rockContext, editor );
                Authorization.AllowPerson( block.BlockCache, Authorization.EDIT, editor, rockContext );
                Authorization.Clear();

                try
                {
                    var box = ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization();
                    Assert.IsTrue( box.IsEditable );
                    Assert.AreNotEqual( true, box.BannedPeople?.IsEditable );
                    Assert.AreEqual( HttpStatusCode.Forbidden, block.BanPerson( scene.Alias( ada ), null ).Result.StatusCode );
                    Assert.AreEqual( HttpStatusCode.Forbidden, block.AddChatAdministrator( scene.Alias( editor.Id ) ).Result.StatusCode );
                    Assert.AreEqual( "ok", scene.OpenSession( ada ).Gate );

                    var banList = new GroupService( rockContext ).Get( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid() );
                    Authorization.AllowPerson( banList, Authorization.VIEW, editor, rockContext );
                    Authorization.AllowPerson( banList, Authorization.EDIT, editor, rockContext );
                    Authorization.Clear();

                    Assert.AreEqual( HttpStatusCode.OK, block.BanPerson( scene.Alias( ada ), null ).Result.StatusCode );
                    Assert.AreEqual( HttpStatusCode.Forbidden, block.AddChatAdministrator( scene.Alias( editor.Id ) ).Result.StatusCode, "one group's right is not the other's" );
                }
                finally
                {
                    ForgetRulesOf( rockContext, editor );
                }
            }
        }

        [TestMethod]
        public void AListThatAGroupSyncKeepsIsNotChangedByHand()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var banList = new GroupService( rockContext ).Get( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid() );
                var sync = new GroupSync
                {
                    GroupId = banList.Id,
                    GroupTypeRoleId = GroupTypeCache.Get( banList.GroupTypeId ).DefaultGroupRoleId.Value,
                    SyncDataViewId = new DataViewService( rockContext ).Queryable().Select( d => d.Id ).First()
                };
                new GroupSyncService( rockContext ).Add( sync );
                rockContext.SaveChanges();

                try
                {
                    Assert.IsTrue( Open( scene ).BannedPeople.IsSynced );
                    Assert.IsFalse( Open( scene ).Administrators.IsSynced );
                    Assert.AreEqual( HttpStatusCode.BadRequest, ChatConfigurationSaveTests.CreateBlock( rockContext ).BanPerson( scene.Alias( ada ), null ).Result.StatusCode );
                    Assert.AreEqual( "ok", scene.OpenSession( ada ).Gate );
                }
                finally
                {
                    rockContext.Database.ExecuteSqlCommand( "DELETE FROM [GroupSync] WHERE [Id] = @p0", sync.Id );
                }
            }
        }

        #endregion People

        #region Erasing a person's chat data

        [TestMethod]
        public void OnlyARockAdministratorMayEraseOrSeeWhoWasErased()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var editor = new PersonService( rockContext ).Get( scene.AddChatPerson( "Editor" ) );
                var block = ChatConfigurationSaveTests.CreateBlock( rockContext, editor );
                Authorization.AllowPerson( block.BlockCache, Authorization.EDIT, editor, rockContext );
                Authorization.AllowPerson( block.BlockCache, Authorization.ADMINISTRATE, editor, rockContext );
                Authorization.Clear();

                try
                {
                    Assert.IsTrue( Open( scene ).MayEraseChatData );
                    Assert.IsFalse( ( ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization() ).MayEraseChatData );
                    Assert.AreEqual( HttpStatusCode.Forbidden, block.ErasePerson( scene.Alias( ada ) ).Result.StatusCode );
                    Assert.AreEqual( HttpStatusCode.Forbidden, block.GetErasedPeople().Result.StatusCode );
                    Assert.AreEqual( 0, scene.Platform.EraseCalls.Count );
                    Assert.AreEqual( 0, EraseHistory( ada ).Count );
                }
                finally
                {
                    ForgetRulesOf( rockContext, editor );
                }
            }
        }

        [TestMethod]
        public void ErasingSendsEveryAliasAndRecordsWhoAskedForWhom()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var ben = scene.AddChatPerson( "Ben" );
                var merged = scene.Fixture.AddExtraAlias( ada );
                scene.Platform.Erasures = new Newtonsoft.Json.Linq.JArray
                {
                    Erasure( scene.Alias( ben ), "2026-12-29T12:00:00.000000+00:00" ),
                    Erasure( scene.Alias( ada ), "2026-12-01T12:00:00.000000+00:00" ),
                    Erasure( Guid.NewGuid(), "2026-11-30T12:00:00.000000+00:00" )
                };
                var block = ChatConfigurationSaveTests.CreateBlock( rockContext );

                // Named by an alias of theirs that is not the primary one.
                var result = block.ErasePerson( merged ).Result;

                Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );
                var call = scene.Platform.EraseCalls.Single();
                Assert.AreEqual( scene.Alias( ada ), ( Guid ) call["p_person"] );
                CollectionAssert.AreEquivalent( new[] { scene.Alias( ada ), merged }, call["p_aliases"].Select( a => ( Guid ) a ).ToArray() );

                var list = ( List<ChatConfigurationErasureBag> ) result.Content;
                CollectionAssert.AreEqual( new[] { "Ada", "Ben", string.Empty }, list.Select( e => e.Person.LastName ).ToArray(), "one row a person, the newest first" );
                Assert.IsNull( list[0].FinishedDateTime );
                Assert.AreEqual( DateTimeOffset.Parse( "2026-12-29T12:00:00Z" ).ToOrganizationDateTime(), list[1].FinishedDateTime );

                var entry = EraseHistory( ada ).Single();
                Assert.AreEqual( block.RequestContext.CurrentPerson.PrimaryAliasId, entry.CreatedByPersonAliasId );
                Assert.AreEqual( RockDateTime.Today, entry.CreatedDateTime?.Date );
            }
        }

        [TestMethod]
        public void AnAliasOnlyChatKnowsErasesNothingAndSaysSo()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                scene.Platform.EraseRefusal = (HttpStatusCode.Conflict, "rpc.aliases_missing");

                var result = ChatConfigurationSaveTests.CreateBlock( rockContext ).ErasePerson( scene.Alias( ada ) ).Result;

                Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
                StringAssert.Contains( result.Error, "another record" );
                StringAssert.Contains( result.Error, "Nothing was erased." );
                Assert.AreEqual( 0, EraseHistory( ada ).Count );
            }
        }

        /// <summary>
        /// The screen has no words for every refusal, so the exception log names the code.
        /// </summary>
        [TestMethod]
        public void ARefusalTheScreenHasNoWordsForIsLoggedByItsCode()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var code = "rpc.made_up_" + Guid.NewGuid().ToString( "N" );
                scene.Platform.EraseRefusal = (HttpStatusCode.Conflict, code);

                var result = ChatConfigurationSaveTests.CreateBlock( rockContext ).ErasePerson( scene.Alias( ada ) ).Result;

                Assert.AreEqual( "Chat refused. Nothing was erased.", result.Error );
                Assert.AreEqual( 0, EraseHistory( ada ).Count );
                Assert.IsTrue( SpinWait.SpinUntil( () => IsLogged( code ), TimeSpan.FromSeconds( 20 ) ), "the reason was not logged" );
            }
        }

        /// <summary>
        /// Whoever presses while the answer to another press is still out is not told that nothing
        /// was erased, because chat may have begun.
        /// </summary>
        [TestMethod]
        public void APressStillWithoutAnAnswerIsInTheHistoryAndKnownToTheNext()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var one = new RockContext() )
            using ( var two = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var answer = new TaskCompletionSource<bool>();
                scene.Platform.EraseHold = answer.Task;

                var first = Task.Run( () => ChatConfigurationSaveTests.CreateBlock( one ).ErasePerson( scene.Alias( ada ) ) );
                try
                {
                    Assert.IsTrue( SpinWait.SpinUntil( () => scene.Platform.EraseCalls.Count == 1, TimeSpan.FromSeconds( 20 ) ) );
                    StringAssert.Contains( EraseHistory( ada ).SingleOrDefault()?.ValueName ?? "nothing", "did not confirm" );

                    scene.Platform.Erasures = null;
                    var second = ChatConfigurationSaveTests.CreateBlock( two ).ErasePerson( scene.Alias( ada ) ).Result;
                    Assert.AreEqual( "Chat could not be reached. This press erased nothing, but Rock does not know whether an earlier one did.", second.Error );
                }
                finally
                {
                    answer.SetResult( true );
                    first.Wait();
                }

                Assert.AreEqual( HttpStatusCode.OK, first.Result.StatusCode );
                Assert.AreEqual( "Chat Data", EraseHistory( ada ).Single().ValueName, "chat has confirmed it" );
            }
        }

        /// <summary>
        /// A person merged into another while the list is read is erased as the person they are now,
        /// with every alias of both.
        /// </summary>
        [TestMethod]
        public void AMergeWhileTheListIsReadErasesUnderEveryAlias()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var ben = scene.AddChatPerson( "Ben" );
                var picked = scene.Alias( ada );
                scene.Platform.WhileErasuresAreRead = () => MoveAliases( ada, ben );

                try
                {
                    var result = ChatConfigurationSaveTests.CreateBlock( rockContext ).ErasePerson( picked ).Result;

                    Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );
                    var call = scene.Platform.EraseCalls.Single();
                    Assert.AreEqual( scene.Alias( ben ), ( Guid ) call["p_person"] );
                    CollectionAssert.AreEquivalent( new[] { scene.Alias( ben ), picked }, call["p_aliases"].Select( a => ( Guid ) a ).ToArray() );
                    Assert.AreEqual( 1, EraseHistory( ben ).Count );
                }
                finally
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [PersonAlias] SET [PersonId] = @p0 WHERE [Guid] = @p1", ada, picked );
                }
            }
        }

        /// <summary>
        /// Staff read a person's history, but not that their chat data was erased, by whom or when.
        /// </summary>
        [TestMethod]
        public void OnlyRockAdministratorsFindAnErasureInAPersonsHistory()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var block = ChatConfigurationSaveTests.CreateBlock( rockContext );
                Assert.AreEqual( HttpStatusCode.OK, block.ErasePerson( scene.Alias( ada ) ).Result.StatusCode );
                var entryId = EraseHistory( ada ).Single().Id;

                foreach ( var role in new[] { Rock.SystemGuid.Group.GROUP_STAFF_MEMBERS, Rock.SystemGuid.Group.GROUP_STAFF_LIKE_MEMBERS, Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS } )
                {
                    var reader = scene.AddChatPerson( "Reader" );
                    var group = new GroupService( rockContext ).Get( role.AsGuid() );
                    var member = new GroupMember { GroupId = group.Id, PersonId = reader, GroupRoleId = group.GroupType.DefaultGroupRoleId.Value, GroupMemberStatus = GroupMemberStatus.Active };
                    new GroupMemberService( rockContext ).Add( member );
                    rockContext.SaveChanges();

                    try
                    {
                        Assert.IsFalse( FindsInHistory( reader, ada, entryId ), group.Name );
                    }
                    finally
                    {
                        new GroupMemberService( rockContext ).Delete( member );
                        rockContext.SaveChanges();
                    }
                }

                Assert.IsTrue( FindsInHistory( block.RequestContext.CurrentPerson.Id, ada, entryId ), "a Rock administrator" );
            }
        }

        [TestMethod]
        public void WhereChatCannotBeReachedNothingIsSentAndNothingWasErased()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                scene.Platform.Erasures = null;
                var block = ChatConfigurationSaveTests.CreateBlock( rockContext );

                var result = block.ErasePerson( scene.Alias( ada ) ).Result;

                Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
                Assert.AreEqual( "Chat could not be reached. Nothing was erased.", result.Error );
                Assert.AreEqual( 0, scene.Platform.EraseCalls.Count );
                Assert.AreEqual( 0, EraseHistory( ada ).Count );
                Assert.AreEqual( HttpStatusCode.BadRequest, block.GetErasedPeople().Result.StatusCode );
            }
        }

        /// <summary>
        /// A gateway's own words are no refusal by chat, so they prove nothing about what was erased.
        /// </summary>
        [TestMethod]
        public void ALostAnswerIsNeverSaidToHaveErasedNothing()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                scene.Platform.EraseRefusal = (HttpStatusCode.GatewayTimeout, "The upstream server did not answer");
                var block = ChatConfigurationSaveTests.CreateBlock( rockContext );

                var lost = block.ErasePerson( scene.Alias( ada ) ).Result;

                Assert.AreEqual( HttpStatusCode.GatewayTimeout, lost.StatusCode );
                Assert.IsNull( lost.Error );
                Assert.AreEqual( 1, EraseHistory( ada ).Count, "it may have begun, so who asked is kept" );

                // Nor may the next try say it, since the first one may be under way.
                scene.Platform.Erasures = null;
                var unreached = block.ErasePerson( scene.Alias( ada ) ).Result;
                StringAssert.StartsWith( unreached.Error, "Chat could not be reached." );
                Assert.IsFalse( unreached.Error.Contains( "Nothing was erased" ), unreached.Error );
            }
        }

        private static Newtonsoft.Json.Linq.JObject Erasure( Guid personAlias, string finishedAt )
        {
            return new Newtonsoft.Json.Linq.JObject
            {
                ["person_alias_guid"] = personAlias,
                ["requested_at"] = "2026-11-30T10:00:00.000000+00:00",
                ["finished_at"] = finishedAt
            };
        }

        private static bool IsLogged( string words )
        {
            using ( var rockContext = new RockContext() )
            {
                return new ExceptionLogService( rockContext ).Queryable().Any( e => e.Description.Contains( words ) );
            }
        }

        private static void MoveAliases( int fromPersonId, int toPersonId )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [PersonAlias] SET [PersonId] = @p0 WHERE [PersonId] = @p1", toPersonId, fromPersonId );
            }
        }

        /// <summary>
        /// Whether somebody finds an entry of a person's history, both in Rock's own History Log and
        /// as one entity, which is what the API and Lava ask.
        /// </summary>
        private static bool FindsInHistory( int readerId, int personId, int entryId )
        {
            using ( var rockContext = new RockContext() )
            {
                var reader = new PersonService( rockContext ).Get( readerId );
                var blockTypeId = BlockTypeCache.GetId( typeof( Rock.Blocks.Core.HistoryLog ).GetCustomAttribute<Rock.SystemGuid.BlockTypeGuidAttribute>().Guid );
                var blockCache = BlockCache.Get( new BlockService( rockContext ).Queryable().Where( b => b.BlockTypeId == blockTypeId && b.PageId.HasValue ).Select( b => b.Id ).First() );
                var log = new Rock.Blocks.Core.HistoryLog
                {
                    RockContext = rockContext,
                    RequestContext = ChatSyncProjectionFixture.RequestFor( reader ),
                    BlockCache = blockCache,
                    PageCache = blockCache.Page
                };

                var query = typeof( Rock.Blocks.Core.HistoryLog ).GetMethod( "GetFilteredHistoryQuery", BindingFlags.Instance | BindingFlags.NonPublic );
                var listed = ( IQueryable<History> ) query.Invoke( log, new object[] { rockContext, new PersonService( rockContext ).Get( personId ) } );
                var isListed = listed.Any( h => h.Id == entryId );

                Assert.AreEqual( isListed, new HistoryService( rockContext ).Get( entryId ).IsAuthorized( Authorization.VIEW, reader ), "the log and the entry itself disagree" );

                return isListed;
            }
        }

        private static List<History> EraseHistory( int personId )
        {
            var personEntityTypeId = EntityTypeCache.GetId<Person>();

            using ( var rockContext = new RockContext() )
            {
                return new HistoryService( rockContext ).Queryable().AsNoTracking()
                    .Where( h => h.EntityTypeId == personEntityTypeId && h.EntityId == personId && h.ValueName.StartsWith( "Chat Data" ) )
                    .ToList();
            }
        }

        #endregion Erasing a person's chat data

        #region Chat's address and the lowest age

        [TestMethod]
        [IsolatedTestDatabase]
        public void AnAddressIsSavedWithTheOtherSettingsAndARefusalStoresNone()
        {
            using ( ChatSyncProjectionFixture.KeepRouteTable() )
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                Assert.AreEqual( "chat", Open( scene ).Configuration.ChatAddress );
                Assert.IsFalse( Open( scene ).Configuration.IsChatAddressFree, "chat has it" );

                var home = PageCache.Get( Rock.SystemGuid.Page.EXTERNAL_HOMEPAGE.AsGuid() );
                new PageRouteService( rockContext ).Add( new PageRoute { PageId = home.Id, Route = "welcome-here" } );
                rockContext.SaveChanges();

                var held = Save( rockContext, new ChatConfigurationBag { ChatAddress = "/Welcome-Here/", AreGifsEnabled = true }, "chatAddress", "areGifsEnabled" );
                Assert.AreEqual( HttpStatusCode.BadRequest, held.StatusCode );
                StringAssert.Contains( held.Error, home.InternalName );
                Assert.IsFalse( ChatPlatformConfigurationService.Read().AreGifsEnabled );

                var young = Save( rockContext, new ChatConfigurationBag { MinimumAge = 12, AreGifsEnabled = true }, "minimumAge", "areGifsEnabled" );
                Assert.AreEqual( HttpStatusCode.BadRequest, young.StatusCode );
                Assert.AreEqual( HttpStatusCode.BadRequest, Save( rockContext, new ChatConfigurationBag(), "minimumAge" ).StatusCode, "nor is any age no age" );
                Assert.IsFalse( ChatPlatformConfigurationService.Read().AreGifsEnabled );

                var saved = Save( rockContext, new ChatConfigurationBag { ChatAddress = " /talk ", AreGifsEnabled = true }, "chatAddress", "areGifsEnabled" );
                Assert.AreEqual( HttpStatusCode.OK, saved.StatusCode, saved.Error );
                var bag = ( ChatConfigurationBag ) saved.Content;
                Assert.AreEqual( "talk", bag.ChatAddress );
                Assert.IsTrue( bag.AreGifsEnabled );
                Assert.IsTrue( bag.IsChatAddressFree, "/chat may be taken back" );
                StringAssert.EndsWith( bag.ChatAddressRoot, "/" );
            }
        }

        #endregion Chat's address and the lowest age

        #region What needs attention

        [TestMethod]
        [IsolatedTestDatabase]
        public void EachWarningComesFromItsOwnCauseAlone()
        {
            using ( ChatSyncProjectionFixture.KeepRouteTable() )
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var level = rockContext.Database.SqlQuery<int>( "SELECT CAST( [compatibility_level] AS INT ) FROM sys.databases WHERE [name] = DB_NAME()" ).Single();
                var administrator = ChatConfigurationSaveTests.CreateBlock( rockContext ).RequestContext.CurrentPerson;
                var now = DateTimeOffset.UtcNow;

                // What is broken, how, and how it is mended.
                var causes = new List<(string Warning, Action Break, Action Mend)>
                {
                    (nameof( ChatConfigurationAttentionBag.EndsOnText ), () => Store( rockContext, s => s.ServiceEndsAt = now.AddDays( 20 ) ), () => Store( rockContext, s => s.ServiceEndsAt = null )),
                    (nameof( ChatConfigurationAttentionBag.IsSyncLate ), () => Store( rockContext, s => s.SyncFailure = "made up" ), () => Store( rockContext, s => s.SyncFailure = null )),
                    (nameof( ChatConfigurationAttentionBag.IsSyncLate ), () => Store( rockContext, s => s.SyncRequiredSince = now.AddHours( -2 ) ), () => Store( rockContext, s => s.SyncRequiredSince = null )),
                    (nameof( ChatConfigurationAttentionBag.IsSyncLate ), () => Store( rockContext, s => s.AppliedSyncCopy.BeganAt = now.AddHours( -4 ) ), () => Store( rockContext, s => s.AppliedSyncCopy.BeganAt = now )),
                    (nameof( ChatConfigurationAttentionBag.PeopleKeptOutByPageCount ), () => Store( rockContext, s => s.PeopleKeptOutByPageCount = 1 ), () => Store( rockContext, s => s.PeopleKeptOutByPageCount = 0 )),
                    (nameof( ChatConfigurationAttentionBag.PeopleKeptOutByPageCount ), () => Store( rockContext, s => s.PeopleKeptOutByPageCount = 291 ), () => Store( rockContext, s => s.PeopleKeptOutByPageCount = null )),
                    (nameof( ChatConfigurationAttentionBag.IsSyncJobOff ), () => SetJob( rockContext, Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, "[IsActive] = 0" ), () => SetJob( rockContext, Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, "[IsActive] = 1" )),
                    (nameof( ChatConfigurationAttentionBag.IsEventsJobOff ), () => SetJob( rockContext, Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, "[IsActive] = 0" ), () => SetJob( rockContext, Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, "[IsActive] = 1" )),
                    (nameof( ChatConfigurationAttentionBag.IsEventsJobFailing ), () => SetEventsJobRuns( rockContext, 0, -11, -11 ), () => SetEventsJobRuns( rockContext, 0, 0, -11 )),
                    (nameof( ChatConfigurationAttentionBag.IsEventsJobFailing ), () => SetEventsJobRuns( rockContext, 0, null, -11 ), () => SetEventsJobRuns( rockContext, null, null, null )),
                    (nameof( ChatConfigurationAttentionBag.IsJobEngineOff ), () => SetPulse( rockContext, -20 ), () => SetPulse( rockContext, 0 )),
                    (nameof( ChatConfigurationAttentionBag.MissedEmailProblem ), () => SetTemplate( rockContext, false ), () => SetTemplate( rockContext, true )),
                    (nameof( ChatConfigurationAttentionBag.IsPublicAddressMissing ), () => SetPublicAddress( string.Empty ), () => SetPublicAddress( "https://rock.example.org/" )),
                    (nameof( ChatConfigurationAttentionBag.IsDatabaseTooOld ), () => SetLevel( rockContext, 120 ), () => SetLevel( rockContext, level ))
                };

                Store( rockContext, s =>
                {
                    s.AppliedSyncCopy = new ChatSyncCopy { BeganAt = now };
                    s.IsMissedEmailEnabled = true;
                } );

                // Without one the list is never empty.
                scene.MakeChatAdministrator( scene.AddChatPerson( "Looks after it" ) );

                string Warnings()
                {
                    var bag = ChatAttention.Read( ChatPlatformConfigurationService.Read(), administrator, new RockContext() );

                    // The chat card warns when this list has something on it, and only then.
                    var isAny = causes.Any( c => c.Warning != nameof( ChatConfigurationAttentionBag.EndsOnText )
                        && !Equals( typeof( ChatConfigurationAttentionBag ).GetProperty( c.Warning ).GetValue( bag ) ?? false, false ) );
                    Assert.AreEqual( isAny, ChatCard.Read( new RockContext(), true ).NeedsAttention, "the card says what the list says" );

                    return string.Join( ", ", causes.Select( c => c.Warning ).Distinct().Where( name =>
                    {
                        var value = typeof( ChatConfigurationAttentionBag ).GetProperty( name ).GetValue( bag );
                        return value is bool isWrong ? isWrong : value != null;
                    } ) );
                }

                causes.ForEach( c => c.Mend() );
                Assert.AreEqual( string.Empty, Warnings(), "nothing is wrong" );

                foreach ( var cause in causes )
                {
                    cause.Break();
                    Assert.AreEqual( cause.Warning, Warnings() );
                    cause.Mend();
                    Assert.AreEqual( string.Empty, Warnings(), cause.Warning + " goes away with its cause" );
                }

                Store( rockContext, s => s.ServiceEndsAt = now.AddDays( 200 ) );
                Assert.AreEqual( string.Empty, Warnings(), "an end that is far off is no warning" );

                // Whoever turned the emails off is not told that they do not go out.
                SetTemplate( rockContext, false );
                Store( rockContext, s => s.IsMissedEmailEnabled = false );
                Assert.AreEqual( string.Empty, Warnings() );

                var links = ChatAttention.Read( ChatPlatformConfigurationService.Read(), administrator, rockContext );
                Assert.IsNotNull( links.SyncJobUrl );
                Assert.IsNotNull( links.EventsJobUrl );
                Assert.IsNotNull( links.PublicAddressUrl );
                Assert.IsNotNull( links.RenewUrl );
                StringAssert.EndsWith( links.ChatPageUrl, "?Page=" + PageCache.Get( ChatAddress.ChatPageGuid.AsGuid() ).IdKey, "Rock's list of pages, with chat's chosen" );

                var stranger = new PersonService( rockContext ).Get( scene.AddChatPerson( "Stranger" ) );
                var linksOfStranger = ChatAttention.Read( ChatPlatformConfigurationService.Read(), stranger, rockContext );
                Assert.IsNull( linksOfStranger.SyncJobUrl, "no link to a page they may not open" );
                Assert.IsNull( linksOfStranger.ChatPageUrl );
            }
        }

        /// <summary>
        /// Rock answers with the setting's default where no value is stored, and an organization may have
        /// put its address there. Only the one Rock ships there is nobody's.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        [DataRow( "http://www.organization.com/", null, true, DisplayName = "as Rock ships it" )]
        [DataRow( "http://www.organization.com/", "http://www.organization.com/", true, DisplayName = "Rock's own, saved" )]
        [DataRow( "", null, true, DisplayName = "none at all" )]
        [DataRow( "https://rock.example.org/", null, false, DisplayName = "in the default" )]
        [DataRow( "https://rock.example.org/", "https://rock.example.org/", false, DisplayName = "in both" )]
        [DataRow( "http://www.organization.com/", "https://rock.example.org/", false, DisplayName = "in the value" )]
        public void ThePublicAddressIsReadAsRockReadsIt( string byDefault, string stored, bool isMissing )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                const string whichOne = "[Key] = 'PublicApplicationRoot' AND [EntityTypeId] IS NULL";
                rockContext.Database.ExecuteSqlCommand( "DELETE v FROM [AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId] WHERE a." + whichOne );
                Assert.AreEqual( 1, rockContext.Database.ExecuteSqlCommand( "UPDATE [Attribute] SET [DefaultValue] = @p0 WHERE " + whichOne, byDefault ) );
                RockCache.ClearAllCachedItems( false );

                if ( stored != null )
                {
                    SetPublicAddress( stored );
                }

                Assert.AreEqual( isMissing, ChatAttention.Read( ChatPlatformConfigurationService.Read(), null, rockContext ).IsPublicAddressMissing );
                Assert.AreEqual( isMissing, ChatLifecycle.CannotEnableReason() != null, "setup needs the address" );
                Assert.AreEqual( isMissing, ChatCard.Read( rockContext, true ).ChatUrl == null, "a link to it would lead nobody to this church" );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void TheFirstCopyIsLateOnceItWasWaitedForAsLong()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                bool IsLate() => ChatAttention.Read( ChatPlatformConfigurationService.Read(), null, rockContext ).IsSyncLate;

                Store( rockContext, s => { s.AppliedSyncCopy = null; s.SyncRequiredSince = DateTimeOffset.UtcNow.AddMinutes( -5 ); } );
                Assert.IsFalse( IsLate() );

                Store( rockContext, s => s.SyncRequiredSince = DateTimeOffset.UtcNow.AddHours( -4 ) );
                Assert.IsTrue( IsLate() );
                Assert.IsNull( ChatAttention.Read( ChatPlatformConfigurationService.Read(), null, rockContext ).LastSyncedText );
            }
        }

        private static void Store( RockContext rockContext, Action<ChatPlatformConfiguration> change )
        {
            ChatPlatformConfigurationService.Change( rockContext, change );
        }

        private static void SetJob( RockContext rockContext, string guid, string set )
        {
            Assert.AreEqual( 1, rockContext.Database.ExecuteSqlCommand( "UPDATE [ServiceJob] SET " + set + " WHERE [Guid] = @p0", guid ) );
        }

        /// <summary>
        /// One failed run among good ones is no warning, and neither is the first after chat was turned on,
        /// whatever became of the job before. A job that stands still has failed at nothing.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        [DataRow( 0, -2, -1, false, DisplayName = "failed for two minutes" )]
        [DataRow( 0, -12, -11, true, DisplayName = "failed for eleven minutes" )]
        [DataRow( 0, null, -11, true, DisplayName = "never worked, for eleven minutes" )]
        [DataRow( -600, -600, null, false, DisplayName = "not run since it worked" )]
        [DataRow( -600, -700, -610, false, DisplayName = "failed before chat was turned off, not run since" )]
        [DataRow( 0, -700, -610, false, DisplayName = "failed before chat was turned off, and once since" )]
        [DataRow( 0, null, 0, false, DisplayName = "failed once, never run before" )]
        public void TheEventsJobIsFailingOnceItHasNotWorkedForAWhile( int lastRun, int? lastSuccess, int? failedAt, bool isFailing )
        {
            using ( new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                SetJob( rockContext, Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, "[IsActive] = 1" );
                SetEventsJobRuns( rockContext, lastRun, lastSuccess, failedAt );

                Assert.AreEqual( isFailing, ChatAttention.Read( ChatPlatformConfigurationService.Read(), null, rockContext ).IsEventsJobFailing );
                Assert.AreEqual( isFailing, ChatAttention.EventsJobFailure( new RockContext() ) != null, "the sync job says what the page says" );
            }
        }

        /// <summary>
        /// The job succeeds between two offers of a report that has nobody to go to, so its last run says
        /// nothing of it. The page and the sync job, which emails, still do until the offers end.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        [DataRow( -61, true )]
        [DataRow( -80, false )]
        public void AReportWithNobodyToGoToIsSaidBetweenItsOffers( int offeredAt, bool isSaid )
        {
            using ( new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                SetJob( rockContext, Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, "[IsActive] = 1" );
                SetEventsJobRuns( rockContext, 0, 0, offeredAt );
                var jobId = new ServiceJobService( rockContext ).Get( Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid() ).Id;
                new ServiceJobHistoryService( rockContext ).Queryable().Single( h => h.ServiceJobId == jobId ).StatusMessage
                    = new ChatPlatformEventHelper.RunReport { Problem = ChatPlatformEventHelper.NobodyToAlert }.Describe();
                rockContext.SaveChanges();

                Assert.AreEqual( isSaid, ChatAttention.Read( ChatPlatformConfigurationService.Read(), null, rockContext ).IsEventsJobFailing );
                Assert.AreEqual( isSaid ? ChatPlatformEventHelper.NobodyToAlert : null, ChatAttention.EventsJobFailure( rockContext ) );
            }
        }

        private static void SetEventsJobRuns( RockContext rockContext, int? lastRun, int? lastSuccess, int? failedAt )
        {
            var job = new ServiceJobService( rockContext ).Get( Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid() );
            var now = RockDateTime.Now;
            job.LastRunDateTime = lastRun.HasValue ? now.AddMinutes( lastRun.Value ) : ( DateTime? ) null;
            job.LastSuccessfulRunDateTime = lastSuccess.HasValue ? now.AddMinutes( lastSuccess.Value ) : ( DateTime? ) null;

            var history = new ServiceJobHistoryService( rockContext );
            history.DeleteRange( history.Queryable().Where( h => h.ServiceJobId == job.Id ) );
            if ( failedAt.HasValue )
            {
                history.Add( new ServiceJobHistory { ServiceJobId = job.Id, StartDateTime = now.AddMinutes( failedAt.Value ), StopDateTime = now.AddMinutes( failedAt.Value ), Status = "Warning" } );
            }

            rockContext.SaveChanges();
        }

        private static void SetPulse( RockContext rockContext, int minutes )
        {
            Assert.AreEqual( 1, rockContext.Database.ExecuteSqlCommand( "UPDATE [ServiceJob] SET [IsActive] = 1, [LastRunDateTime] = @p1 WHERE [Guid] = @p0",
                Rock.SystemGuid.ServiceJob.JOB_PULSE, RockDateTime.Now.AddMinutes( minutes ) ) );
        }

        private static void SetTemplate( RockContext rockContext, bool isActive )
        {
            Assert.AreEqual( 1, rockContext.Database.ExecuteSqlCommand( "UPDATE [SystemCommunication] SET [IsActive] = @p1 WHERE [Guid] = @p0",
                Rock.SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES, isActive ) );
        }

        private static void SetPublicAddress( string address )
        {
            GlobalAttributesCache.Get().SetValue( "PublicApplicationRoot", address, true );
        }

        private static void SetLevel( RockContext rockContext, int level )
        {
            rockContext.Database.ExecuteSqlCommand( System.Data.Entity.TransactionalBehavior.DoNotEnsureTransaction, "ALTER DATABASE CURRENT SET COMPATIBILITY_LEVEL = " + level );
        }

        #endregion What needs attention

        #region Stream chat

        /// <summary>
        /// An organization on Stream sees and keeps the settings of that, without its secret.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        public void AnOrganizationOnStreamHasItsOwnScreen()
        {
            using ( var rockContext = new RockContext() )
            {
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, string.Empty );

                // With a secret and no key nothing is sent to Stream, which a test must not reach.
                ChatHelper.SaveChatConfiguration( new Rock.Communication.Chat.ChatConfiguration { ApiSecret = "stream-secret", AreChatProfilesVisible = true } );

                var block = ChatConfigurationSaveTests.CreateBlock( rockContext );
                var box = ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization();
                Assert.IsFalse( box.IsChatConfigured );
                Assert.AreEqual( "********", box.StreamConfiguration.ApiSecret );
                Assert.IsFalse( box.ToJson().Contains( "stream-secret" ) );

                box.StreamConfiguration.AreChatProfilesVisible = false;
                Assert.AreEqual( HttpStatusCode.OK, block.SaveChatConfiguration( box.StreamConfiguration ).StatusCode );
                var stored = ChatHelper.GetChatConfiguration();
                Assert.AreEqual( "stream-secret", stored.ApiSecret, "the mask keeps the one stored" );
                Assert.IsFalse( stored.AreChatProfilesVisible );

                var stranger = new Person { FirstName = "Stream", LastName = "Stranger" };
                PersonService.SaveNewPerson( stranger, rockContext );
                Assert.AreEqual( HttpStatusCode.Forbidden, ChatConfigurationSaveTests.CreateBlock( rockContext, stranger ).SaveChatConfiguration( box.StreamConfiguration ).StatusCode );

                box.StreamConfiguration.ApiSecret = string.Empty;
                Assert.AreEqual( HttpStatusCode.OK, block.SaveChatConfiguration( box.StreamConfiguration ).StatusCode );
                Assert.IsNull( ( ( ChatConfigurationInitializationBox ) block.GetObsidianBlockInitialization() ).StreamConfiguration, "with no keys left it uses Stream no more" );
            }
        }

        [TestMethod]
        public void WhereRockChatIsSetUpStreamsKeysAreRefused()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                Assert.IsNull( Open( scene ).StreamConfiguration );
                Assert.AreEqual( "On", Open( scene ).State );

                var refused = ChatConfigurationSaveTests.CreateBlock( rockContext ).SaveChatConfiguration( new StreamChatConfigurationBag { ApiKey = "key", ApiSecret = "secret" } );
                Assert.AreEqual( HttpStatusCode.BadRequest, refused.StatusCode );
                Assert.IsFalse( ChatHelper.HasStoredKeys( rockContext ) );
            }
        }

        #endregion Stream chat

        #region Support

        /// <summary>
        /// Makes one change as a Rock administrator does, on a request of its own.
        /// </summary>
        /// <returns>The list the change answered with.</returns>
        private static ChatConfigurationPeopleBag People( ChatDoorScene scene, Func<Rock.Blocks.Communication.Chat.ChatConfiguration, System.Threading.Tasks.Task<BlockActionResult>> change )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var result = change( ChatConfigurationSaveTests.CreateBlock( rockContext ) ).GetAwaiter().GetResult();
                Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );

                return ( ChatConfigurationPeopleBag ) result.Content;
            }
        }

        private static ChatConfigurationInitializationBox Open( ChatDoorScene scene )
        {
            using ( var rockContext = new RockContext() )
            {
                return ( ChatConfigurationInitializationBox ) ChatConfigurationSaveTests.CreateBlock( rockContext ).GetObsidianBlockInitialization();
            }
        }

        private static BlockActionResult Save( RockContext rockContext, ChatConfigurationBag bag, params string[] names )
        {
            return ChatConfigurationSaveTests.CreateBlock( rockContext ).SaveConfiguration( new ValidPropertiesBox<ChatConfigurationBag> { Bag = bag, ValidProperties = names.ToList() } );
        }

        private static void ForgetRulesOf( RockContext rockContext, Person person )
        {
            rockContext.Database.ExecuteSqlCommand( @"DELETE FROM [Auth] WHERE [PersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 );
DELETE FROM [AuthAuditLog] WHERE [PersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 );", person.Id );
            Authorization.Clear();
        }

        #endregion Support
    }
}
