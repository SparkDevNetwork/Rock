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
using System.Data.Common;
using System.Data.Entity.Infrastructure.Interception;
using System.Linq;
using System.Threading;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// Whom chat keeps out, and how soon it knows: the list the minimum age makes follows every
    /// change of who is on it at once, and the right to view chat's page holds on every way in.
    /// </summary>
    [TestClass]
    public class KeptOutListTests : DatabaseTestsBase
    {
        #region The minimum age

        /// <summary>
        /// A birthdate changed anywhere in Rock, as by an import with no request around it.
        /// </summary>
        [TestMethod]
        [DataRow( true, DisplayName = "in a request" )]
        [DataRow( false, DisplayName = "in a job" )]
        public void AChangedBirthDateReachesChatAtOnce( bool isInRequest )
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo );
                SetAge( scene, bo, 40, isInRequest );
                var before = Sent( scene );

                SetAge( scene, bo, 12, isInRequest );
                scene.WaitForKeptOut( before, bo, true, "chat was not told that they are kept out" );

                before = Sent( scene );
                SetAge( scene, bo, 14, isInRequest );
                scene.WaitForKeptOut( before, bo, false, "nor that they are let in again" );
            }
        }

        /// <summary>
        /// A birthdate staff take away leaves an age nobody knows: they are found again, and asked
        /// for it before they enter. A child stays one to Rock, by the role their age gave them in
        /// their family, and stays kept out.
        /// </summary>
        [TestMethod]
        [DataRow( 21, 19, false, DisplayName = "a grown-up's" )]
        [DataRow( 13, 12, true, DisplayName = "a child's" )]
        public void ABirthDateTakenAwayReachesChatAtOnce( int minimumAge, int age, bool isStillKeptOut )
        {
            using ( var scene = new ChatDoorScene( minimumAge: minimumAge ) )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo );
                var before = Sent( scene );
                scene.SetAge( bo, age );
                scene.WaitForKeptOut( before, bo, true, "chat was not told that they are kept out" );

                before = Sent( scene );
                scene.SetAge( bo, null );
                scene.WaitForKeptOut( before, bo, isStillKeptOut, "nor that nobody knows their age any more" );
                Assert.AreEqual( !isStillKeptOut, scene.Platform.BirthDateOwed.Last().Contains( scene.Alias( bo ) ), "whether they owe a birthdate" );
                Assert.AreEqual( isStillKeptOut ? 1 : 0, scene.Platform.KeptOut.Last().Count, "the minimum age alone sends who owes one, where it keeps nobody out" );
                Assert.AreEqual( "age_verification_required", scene.OpenSession( bo ).Gate );
            }
        }

        /// <summary>
        /// Somebody Rock marks as a child is not of unknown age. They are kept out until a birthdate
        /// says that they are old enough, and the door asks them for one.
        /// </summary>
        [TestMethod]
        [DataRow( true, DisplayName = "by their role in the family" )]
        [DataRow( false, DisplayName = "by the lock on their record" )]
        public void AChildOfNoKnownAgeIsKeptOutAndEveryChangeOfTheMarkReachesChatAtOnce( bool isByRole )
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo );
                var before = Sent( scene );

                scene.MarkAsChild( bo, true, isByRole );
                scene.WaitForKeptOut( before, bo, true, "chat was not told that they are a child" );
                Assert.AreEqual( "age_verification_required", scene.OpenSession( bo ).Gate );

                before = Sent( scene );
                scene.MarkAsChild( bo, false, isByRole );
                scene.WaitForKeptOut( before, bo, false, "nor that they are none" );

                scene.MarkAsChild( bo, true, isByRole );
                before = Sent( scene );
                scene.SetAge( bo, 14 );
                scene.WaitForKeptOut( before, bo, false, "nor that they are old enough" );
                Assert.AreEqual( "ok", scene.OpenSession( bo ).Gate );
            }
        }

        /// <summary>
        /// Rock's nightly cleanup and its imports mark everybody at once, with no save of anybody.
        /// </summary>
        [TestMethod]
        public void AMarkRockGivesEverybodyAtOnceReachesChatAtOnce()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var rockContext = new RockContext() )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo );
                PersonService.UpdatePersonAgeClassificationAll( rockContext );
                var before = Sent( scene );

                PersonService.UpdatePersonAgeClassificationAll( rockContext );
                Assert.AreEqual( before, Sent( scene ), "nobody was marked anew" );

                rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [IsLockedAsChild] = 1 WHERE [Id] = @p0", bo );
                PersonService.UpdatePersonAgeClassificationAll( rockContext );
                scene.WaitForKeptOut( before, bo, true, "chat was not told that they are a child" );
            }
        }

        [TestMethod]
        public void AMarkOfSomebodyWhoIsNotInChatSendsNoList()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var before = Sent( scene );
                scene.MarkAsChild( scene.Fixture.AddPerson( "Outsider" ), true, true );

                Assert.AreEqual( before, Sent( scene ) );
            }
        }

        /// <summary>
        /// Rock classes people inside the save of a person or a family, which chat may not break.
        /// </summary>
        [TestMethod]
        public void AMarkIsSavedAndReachesChatWhereWhetherTheyAreInChatCouldNotBeRead()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo );
                var before = Sent( scene );

                using ( var failing = new FailingChatPeopleRead() )
                {
                    scene.MarkAsChild( bo, true, true );
                    Assert.AreEqual( 1, failing.Count, "the read did fail" );
                }

                Assert.AreEqual( AgeClassification.Child, scene.Person( bo ).AgeClassification, "the save went through" );
                scene.WaitForKeptOut( before, bo, true, "chat was not told that they are a child" );
            }
        }

        [TestMethod]
        public void SomebodyNewToChatWhomTheAgeKeepsOutIsOnTheListAtOnce()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var room = scene.AddPrivateRoom( "Small group" );
                var child = scene.Fixture.AddPerson( "Child" );
                var adult = scene.Fixture.AddPerson( "Adult" );
                var unknown = scene.Fixture.AddPerson( "Unknown" );
                SetAge( scene, child, 12, true );
                SetAge( scene, adult, 40, true );
                var before = Sent( scene );

                Join( room, adult );
                Assert.AreEqual( before, Sent( scene ), "somebody chat lets in changes nothing on the list" );

                Join( room, unknown );
                scene.WaitForKeptOut( before, unknown, false, "chat was sent no list" );
                CollectionAssert.Contains( scene.Platform.BirthDateOwed.Last(), scene.Alias( unknown ), "chat was not told that they owe a birthdate" );

                before = Sent( scene );
                Join( room, child );
                scene.WaitForKeptOut( before, child, true, "chat was not told that they are kept out" );
            }
        }

        [TestMethod]
        [DataRow( 12, 40, true, DisplayName = "the one kept is too young" )]
        [DataRow( 40, 12, false, DisplayName = "the one merged away was too young" )]
        public void AMergeReachesTheListAtOnce( int survivorAge, int loserAge, bool isKeptOut )
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var survivor = scene.Fixture.AddPerson( "Survivor" );
                var loser = scene.Fixture.AddPerson( "Merged" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), loser );
                SetAge( scene, survivor, survivorAge, true );
                SetAge( scene, loser, loserAge, true );
                var before = Sent( scene );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransaction( () =>
                    {
                        rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", loser, survivor );
                        ChatPlatformSyncHelper.RecordPersonMerge( rockContext, survivor );
                    } );
                }

                scene.WaitForKeptOut( before, survivor, isKeptOut, "chat goes on with the list from before the merge" );
            }
        }

        [TestMethod]
        public void NoListIsSentWhereNoMinimumAgeIsSet()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.AddPrivateRoom( "Small group" );
                var child = scene.Fixture.AddPerson( "Child" );
                SetAge( scene, child, 12, true );
                Join( room, child );

                Assert.AreEqual( 0, Sent( scene ) );
            }
        }

        /// <summary>
        /// The full sync sends the list after its copy, and what requires one is stored, so the list
        /// comes also where Rock restarts before.
        /// </summary>
        [TestMethod]
        [DataRow( "refused" )]
        [DataRow( "passed over for a newer one" )]
        public void AListChatDidNotTakeRequiresAFullSync( string answer )
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var bo = scene.Fixture.AddPerson( "Bo" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), bo );
                SetAge( scene, bo, 40, true );
                Sent( scene );
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince, "a list that was taken needs no full sync" );

                scene.Platform.IsKeptOutRefused = answer == "refused";
                scene.Platform.IsKeptOutSuperseded = answer != "refused";
                SetAge( scene, bo, 12, true );
                Sent( scene );
                scene.WaitForPushes();
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        #endregion The minimum age

        #region Known from closed groups alone

        /// <summary>
        /// Somebody whose every room is closed keeps their name on what they wrote, and nobody finds
        /// them or starts a conversation with them.
        /// </summary>
        [TestMethod]
        [DataRow( "chat turned off" )]
        [DataRow( "inactive" )]
        [DataRow( "archived" )]
        public void SomebodyKnownFromClosedGroupsAloneIsSentNoNewConversation( string how )
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Configuration.IsOpenDirectMessagingAllowed = true;
                scene.Fixture.StoreConfiguration( scene.Configuration );

                var ada = scene.AddChatPerson( "Ada" );
                var open = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open" );
                var closed = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Closed", g => g.ChatChannelFirstEnabledDateTime = RockDateTime.Now );
                var past = scene.Fixture.AddPerson( "Past" );
                var both = scene.Fixture.AddPerson( "Both" );
                scene.Fixture.AddMember( closed, past );
                scene.Fixture.AddMember( closed, both );
                scene.Fixture.AddMember( open, both );

                // Banned from the closed one, so a change of that group alone sends them too.
                var bannedThere = scene.Fixture.AddPerson( "BannedThere" );
                scene.Fixture.AddMember( closed, bannedThere, m => m.IsChatBanned = true );
                scene.Fixture.AddMember( open, bannedThere );

                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [Group] SET "
                        + ( how == "inactive" ? "[IsActive] = 0" : how == "archived" ? "[IsArchived] = 1" : "[IsChatEnabledOverride] = 0" ) + " WHERE [Guid] = @p0", closed );
                }

                var whole = scene.Fixture.Project();
                bool MayBeWritten( ProjectedPayload payload, int personId ) => ( bool ) payload.Value( "aliases", payload.Row( "aliases", "person_alias_guid", scene.Alias( personId ) ), "is_open_dm_allowed" );

                Assert.IsFalse( MayBeWritten( whole, past ), "their row still goes, for what they wrote" );
                Assert.IsTrue( MayBeWritten( whole, both ) );
                Assert.IsTrue( MayBeWritten( whole, bannedThere ) );

                using ( var rockContext = new RockContext() )
                {
                    var changes = new ChatPlatformSyncHelper.ImmediateChanges();
                    changes.GroupGuids.Add( closed );
                    var push = ChatPlatformSyncHelper.ProjectChanges( rockContext, scene.Configuration, changes );
                    var row = push.Body["aliases"].Single( r => ( System.Guid ) r[0] == scene.Alias( bannedThere ) );
                    var column = whole.ColumnIndex( "aliases", "is_open_dm_allowed" );
                    Assert.IsTrue( ( bool ) row[column], "read for the closed group alone, they are still known from the open one" );
                }

                Assert.AreEqual( "door.target_not_eligible", scene.Start( ada, scene.Alias( past ) ).Code );
                Assert.AreEqual( "ok", scene.Start( ada, scene.Alias( both ) ).Code );
            }
        }

        #endregion Known from closed groups alone

        #region Chat's page

        [TestMethod]
        public void WhoMayNotViewChatsPageIsKeptOutOnEveryWayIn()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var barred = scene.AddChatPerson( "Barred", isOpenDmAllowed: true );
                scene.SetAge( ada, 40 );
                scene.Fixture.BarFromChatPage( barred );

                var session = scene.OpenSession( barred );
                Assert.AreEqual( "no_page_access", session.Gate, "asked before their birthdate, which chat has no use for" );

                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( barred );
                    Assert.IsNull( ChatSessionHelper.OpenMobileSession( person, rockContext ).Token, "the mobile app" );
                    Assert.IsNull( ChatSessionHelper.MintToken( person, rockContext )?.ChurchToken, "a page left open" );
                }

                Assert.AreEqual( "door.target_not_eligible", scene.Start( ada, scene.Alias( barred ) ).Code, "and nobody starts a conversation they could not read" );
                Assert.AreEqual( "ok", scene.OpenSession( ada ).Gate );
            }
        }

        /// <summary>
        /// The list, a session and Rock's own security agree about everybody, however the page is
        /// secured, and the list never says why. Somebody of no known age is not on it for that,
        /// unless Rock marks them as a child, and a session still asks them for a birthdate.
        /// </summary>
        [TestMethod]
        [DataRow( "a person is refused" )]
        [DataRow( "a role is refused" )]
        [DataRow( "only a role is let in" )]
        [DataRow( "a role is let in before a person in it is refused" )]
        [DataRow( "nobody is let in" )]
        [DataRow( "everybody is let in" )]
        public void TheListHoldsWhomeverThePageOrTheAgeKeepsOut( string security )
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var rockContext = new RockContext() )
            {
                var role = new Group { Name = "Page role", ForeignKey = scene.Fixture.ForeignKey, IsSecurityRole = true, GroupTypeId = Rock.Web.Cache.GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_SECURITY_ROLE.AsGuid() ).Value };
                new GroupService( rockContext ).Add( role );
                rockContext.SaveChanges();

                try
                {
                    var people = new[] { "Named", "InRole", "NamedInRole", "Neither", "Child", "Unknown", "Marked" }.ToDictionary( n => n, n => scene.AddChatPerson( n ) );
                    foreach ( var person in people )
                    {
                        scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), person.Value );
                        scene.SetAge( person.Value, person.Key == "Child" ? 12 : person.Key == "Unknown" || person.Key == "Marked" ? ( int? ) null : 40 );
                    }

                    scene.MarkAsChild( people["Marked"] );

                    scene.Fixture.AddMember( role.Guid, people["InRole"] );
                    scene.Fixture.AddMember( role.Guid, people["NamedInRole"] );
                    Rock.Web.Cache.RoleCache.Remove( role.Id );

                    string[] barred;
                    switch ( security )
                    {
                        case "a person is refused":
                            scene.Fixture.AddChatPageRule( -9, "D", people["Named"] );
                            barred = new[] { "Named" };
                            break;
                        case "a role is refused":
                            scene.Fixture.AddChatPageRule( -9, "D", groupId: role.Id );
                            barred = new[] { "InRole", "NamedInRole" };
                            break;
                        case "only a role is let in":
                            scene.Fixture.AddChatPageRule( -9, "A", groupId: role.Id );
                            scene.Fixture.AddChatPageRule( -8, "D" );
                            barred = new[] { "Named", "Neither", "Child", "Unknown", "Marked" };
                            break;
                        case "a role is let in before a person in it is refused":
                            scene.Fixture.AddChatPageRule( -9, "A", groupId: role.Id );
                            scene.Fixture.AddChatPageRule( -8, "D", people["NamedInRole"] );
                            scene.Fixture.AddChatPageRule( -7, "D", people["Named"] );
                            barred = new[] { "Named" };
                            break;
                        case "nobody is let in":
                            scene.Fixture.AddChatPageRule( -9, "D" );
                            barred = people.Keys.ToArray();
                            break;
                        default:
                            scene.Fixture.AddChatPageRule( -9, "A" );
                            barred = new string[0];
                            break;
                    }

                    var expected = people.Keys.Where( n => n == "Child" || n == "Marked" || barred.Contains( n ) ).OrderBy( n => n );
                    var read = ChatKeptOut.Read( rockContext );
                    var list = read.PersonAliasGuids;
                    var page = Rock.Web.Cache.PageCache.Get( Rock.Communication.Chat.Platform.Shipped.ChatAddress.ChatPageGuid.AsGuid() );

                    Assert.AreEqual( string.Join( ", ", expected ), string.Join( ", ", people.Where( p => list.Contains( scene.Alias( p.Value ) ) ).Select( p => p.Key ).OrderBy( n => n ) ) );

                    var owing = new[] { "Unknown" }.Where( n => !barred.Contains( n ) );
                    Assert.AreEqual( string.Join( ", ", owing ), string.Join( ", ", people.Where( p => read.BirthDateOwedAliasGuids.Contains( scene.Alias( p.Value ) ) ).Select( p => p.Key ).OrderBy( n => n ) ), "whom only a birthdate keeps from entering, and nobody else" );

                    foreach ( var person in people )
                    {
                        Assert.AreEqual( !barred.Contains( person.Key ), page.IsAuthorized( Rock.Security.Authorization.VIEW, scene.Person( person.Value ) ), person.Key + ": as Rock's own security has it" );
                        var gate = barred.Contains( person.Key ) ? "no_page_access" : person.Key == "Child" ? "age_restricted" : person.Key == "Unknown" || person.Key == "Marked" ? "age_verification_required" : "ok";
                        Assert.AreEqual( gate, scene.OpenSession( person.Value ).Gate, person.Key );
                    }
                }
                finally
                {
                    Rock.Web.Cache.RoleCache.Remove( role.Id );
                }
            }
        }

        /// <summary>
        /// Chat Configuration warns of whom only the page keeps out, so somebody chat refuses for
        /// another reason as well is not counted. A missing birthdate is no such reason: others find
        /// them and write to them like anybody.
        /// </summary>
        [TestMethod]
        [DataRow( 13, "Adult, Unknown" )]
        [DataRow( null, "Adult, Child, Marked, Unknown" )]
        public void OnlyWhomThePageAloneKeepsOutAreCountedAndTheCountIsKeptWithTheList( int? minimumAge, string expected )
        {
            using ( var scene = new ChatDoorScene( minimumAge: minimumAge ) )
            using ( var rockContext = new RockContext() )
            {
                int? Kept()
                {
                    var before = scene.Platform.KeptOut.Count;
                    ChatPlatformSyncHelper.SendKeptOutInBackground();
                    Assert.IsTrue( Sent( scene ) > before );

                    return ChatPlatformConfigurationService.ReadSaved( new RockContext() ).PeopleKeptOutByPageCount;
                }

                var people = new[] { "Adult", "Banned", "Child", "Deceased", "Inactive", "Marked", "Unknown" }.ToDictionary( n => n, n => scene.AddChatPerson( n ) );
                foreach ( var person in people )
                {
                    scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), person.Value );
                    scene.SetAge( person.Value, person.Key == "Child" ? 12 : person.Key == "Unknown" || person.Key == "Marked" ? ( int? ) null : 40 );
                }

                scene.MarkAsChild( people["Marked"] );
                scene.AddToBanList( people["Banned"] );
                scene.MakeDeceased( people["Deceased"] );
                scene.MakeInactive( people["Inactive"] );
                Sent( scene );

                scene.Fixture.StoreConfiguration( scene.Configuration );
                Assert.IsNull( ChatPlatformConfigurationService.ReadSaved( rockContext ).PeopleKeptOutByPageCount, "not known before a list was read" );
                Assert.AreEqual( 0, Kept(), "the page keeps out nobody" );

                var count = 0;
                foreach ( var person in people )
                {
                    scene.Fixture.BarFromChatPage( person.Value );
                    count += expected.Split( ',' ).Any( n => n.Trim() == person.Key ) ? 1 : 0;
                    Assert.AreEqual( count, ChatKeptOut.Read( rockContext ).KeptOutByPageCount, person.Key );
                }

                Assert.AreEqual( count, Kept() );

                scene.Fixture.AddChatPageRule( -9, "A" );
                Assert.AreEqual( 0, Kept(), "the page is open again" );
            }
        }

        /// <summary>
        /// The page an earlier preview made closes itself only to whoever is not signed in, so the rules
        /// over it decide for everybody else.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        public void ARuleOverChatsPageCountsLikeOneOfItsOwn()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.AddGrownUp( "Ada" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), ada );
                var layoutId = Rock.Web.Cache.PageCache.Get( Rock.SystemGuid.Page.EXTERNAL_HOMEPAGE.AsGuid() ).LayoutId;
                Page AddPage( string name, int? parentId )
                {
                    var page = new Page { InternalName = name, PageTitle = name, BrowserTitle = name, LayoutId = layoutId, ParentPageId = parentId };
                    new PageService( rockContext ).Add( page );
                    rockContext.SaveChanges();
                    return page;
                }

                void AddRule( Page page, string allowOrDeny, SpecialRole role )
                {
                    new AuthService( rockContext ).Add( new Auth { EntityTypeId = Rock.Web.Cache.EntityTypeCache.GetId<Page>().Value, EntityId = page.Id, Action = Rock.Security.Authorization.VIEW, AllowOrDeny = allowOrDeny, SpecialRole = role } );
                    rockContext.SaveChanges();
                    Rock.Security.Authorization.Clear();
                }

                var over = AddPage( "Over chat", null );
                var chat = AddPage( "Talk with us", over.Id );
                AddRule( chat, "D", SpecialRole.AllUnAuthenticatedUsers );
                AddRule( over, "A", SpecialRole.AllAuthenticatedUsers );
                scene.Configuration.ChatPageGuid = chat.Guid;
                scene.Fixture.StoreConfiguration( scene.Configuration );
                Assert.AreEqual( 0, ChatKeptOut.Read( rockContext ).KeptOutByPageCount );

                rockContext.Database.ExecuteSqlCommand( "UPDATE [Auth] SET [AllowOrDeny] = 'D' WHERE [EntityId] = @p0 AND [EntityTypeId] = @p1", over.Id, Rock.Web.Cache.EntityTypeCache.GetId<Page>().Value );
                Rock.Security.Authorization.Clear();

                var list = ChatKeptOut.Read( rockContext );
                CollectionAssert.Contains( list.PersonAliasGuids, scene.Alias( ada ) );
                Assert.AreEqual( 1, list.KeptOutByPageCount );
            }
        }

        [TestMethod]
        public void SomebodyNewToChatWhomThePageKeepsOutIsOnTheListAtOnce()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var room = scene.AddPrivateRoom( "Small group" );
                var barred = scene.Fixture.AddPerson( "Barred" );
                scene.Fixture.BarFromChatPage( barred );
                var before = Sent( scene );

                Join( room, barred );
                scene.WaitForKeptOut( before, barred, true, "chat was not told that they are kept out" );
            }
        }

        [TestMethod]
        [DataRow( true, DisplayName = "the page's security" )]
        [DataRow( false, DisplayName = "which page holds chat" )]
        public void AChangeOfThePageRequiresAFullSync( bool isSecurity )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var other = Rock.Web.Cache.PageCache.Get( Rock.SystemGuid.Page.EXTERNAL_HOMEPAGE.AsGuid() );
                var person = scene.AddChatPerson( "Barred" );
                scene.WaitForPushes();
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );

                // A rule on a page that has nothing to do with chat, or on what else may be done there.
                var rule = new Auth { EntityTypeId = other.TypeId, EntityId = other.Id, Order = 99, Action = "View", AllowOrDeny = "A", PersonAliasId = scene.Person( person ).PrimaryAliasId };
                new AuthService( rockContext ).Add( rule );
                rockContext.SaveChanges();
                new AuthService( rockContext ).Delete( rule );
                rockContext.SaveChanges();
                scene.WaitForPushes();
                Assert.IsNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );

                if ( isSecurity )
                {
                    scene.Fixture.BarFromChatPage( person );
                }
                else
                {
                    Rock.Communication.Chat.Platform.Configuration.ChatPlatformConfigurationService.Change( rockContext, s => s.ChatPageGuid = other.Guid );
                }

                scene.WaitForPushes();
                Assert.IsNotNull( ChatPlatformSyncHelper.ReadProgress().RequiredSince );
            }
        }

        /// <summary>
        /// Whoever is named first of those refused says nothing of why.
        /// </summary>
        [TestMethod]
        public void TheFirstRefusedInTheOrderAskedIsNamedWhateverTheReason()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var barred = scene.AddChatPerson( "Barred", isOpenDmAllowed: true );
                var banned = scene.AddChatPerson( "Banned", isOpenDmAllowed: true );
                var messagesOff = scene.AddChatPerson( "MessagesOff", isOpenDmAllowed: false );
                scene.Fixture.BarFromChatPage( barred );
                scene.AddToBanList( banned );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;

                foreach ( var asked in new[] { new[] { messagesOff, barred, banned }, new[] { barred, banned, messagesOff }, new[] { banned, messagesOff, barred } } )
                {
                    var aliases = asked.Select( scene.Alias ).ToArray();
                    Assert.AreEqual( aliases[0], scene.Start( ada, aliases ).PersonAliasGuid, "a new conversation" );
                    Assert.AreEqual( aliases[0], scene.Add( ada, group, aliases ).PersonAliasGuid, "one there is" );
                }
            }
        }

        /// <summary>
        /// What the whole list costs an organization of some thousands of people in chat, against the
        /// time a page load may take.
        /// </summary>
        [TestMethod]
        public void TheListOfThousandsIsReadInUnderASecond()
        {
            const int count = 5000;

            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var rockContext = new RockContext() )
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Everybody" );
                var barred = scene.AddChatPerson( "Barred" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), barred );
                scene.Fixture.BarFromChatPage( barred );
                rockContext.Database.CommandTimeout = 120;

                try
                {
                    rockContext.Database.ExecuteSqlCommand( @"
DECLARE @People TABLE ( [Id] INT );
INSERT INTO [Person] ( [IsSystem], [IsDeceased], [FirstName], [NickName], [LastName], [Gender], [IsEmailActive], [EmailPreference], [CommunicationPreference], [Guid], [BirthYear], [BirthMonth], [BirthDay], [BirthDate], [Age], [AgeClassification], [GivingLeaderId], [AccountProtectionProfile], [IsLockedAsChild], [PrimaryAliasGuid] )
OUTPUT inserted.[Id] INTO @People
SELECT TOP ( @p0 ) 0, 0, 'Many', 'Many', 'ChatKeptOutMany', 0, 0, 0, 0, NEWID(), 1980, 1, 1, '1980-01-01', 46, 0, 0, 0, 0, NEWID()
FROM sys.all_columns AS [A] CROSS JOIN sys.all_columns AS [B];
INSERT INTO [GroupMember] ( [IsSystem], [GroupId], [GroupTypeId], [PersonId], [GroupRoleId], [GroupMemberStatus], [IsArchived], [Guid], [DateTimeAdded], [CommunicationPreference], [IsNotified], [IsChatMuted], [IsChatBanned] )
SELECT 0, [G].[Id], [G].[GroupTypeId], [P].[Id], [GT].[DefaultGroupRoleId], 1, 0, NEWID(), GETDATE(), 0, 0, 0, 0
FROM @People AS [P] CROSS JOIN [Group] AS [G] INNER JOIN [GroupType] AS [GT] ON [GT].[Id] = [G].[GroupTypeId]
WHERE [G].[Guid] = @p1;
UPDATE [Group] SET [ChatChannelFirstEnabledDateTime] = GETDATE() WHERE [Guid] = @p1;", count, room );

                    ChatKeptOut.Read( rockContext );
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var list = ChatKeptOut.Read( rockContext ).PersonAliasGuids;
                    watch.Stop();

                    Console.WriteLine( $"{count} people in chat: the list was read in {watch.ElapsedMilliseconds} ms." );
                    CollectionAssert.Contains( list, scene.Alias( barred ) );
                    Assert.IsTrue( watch.ElapsedMilliseconds < 1000, $"it took {watch.ElapsedMilliseconds} ms" );
                }
                finally
                {
                    rockContext.Database.ExecuteSqlCommand( "DELETE [GM] FROM [GroupMember] AS [GM] INNER JOIN [Person] AS [P] ON [P].[Id] = [GM].[PersonId] WHERE [P].[LastName] = 'ChatKeptOutMany'; DELETE FROM [Person] WHERE [LastName] = 'ChatKeptOutMany';" );
                }
            }
        }

        #endregion Chat's page

        #region On the platform

        /// <summary>
        /// What a real platform does with the list Rock makes, for each reason chat has to keep
        /// somebody out: their account carries the flag every alert and every scheduled post asks,
        /// and a message they scheduled before is not posted. Somebody else's still is.
        /// </summary>
        /// <remarks>
        /// The scheduled rows are written straight into the platform's table, since who may schedule
        /// is the platform's own test; this one is about what the list does to them.
        /// </remarks>
        [TestMethod]
        [TestCategory( "ChatPlatformEndToEnd" )]
        [DataRow( "age" )]
        [DataRow( "page" )]
        public void AScheduledMessageOfSomebodyKeptOutIsNotPostedWhateverTheReason( string reason )
        {
            var platform = LocalChatPlatform.FromEnvironment();

            using ( var fixture = new ChatSyncProjectionFixture() )
            using ( var sync = ChatPlatformSyncHelper.OverrideImmediateSync( new SharedRoad() ) )
            {
                var configuration = platform.ProvisionChurch();
                configuration.MinimumAge = 13;
                fixture.StoreConfiguration( configuration );
                var tenantId = configuration.TenantId.Value;
                var room = fixture.AddChannel( fixture.SharedGroupTypeId, "Scheduled room" );
                var barred = fixture.AddPerson( "Barred" );
                var welcome = fixture.AddPerson( "Welcome" );

                // Of a known age that is let in, so each reason is the only one there is.
                SetBirthDate( barred, 40 );
                SetBirthDate( welcome, 40 );
                Join( room, barred );
                Join( room, welcome );

                foreach ( var personId in new[] { barred, welcome } )
                {
                    var alias = fixture.PrimaryAliasGuid( personId );
                    Assert.IsNotNull( platform.WaitForMember( tenantId, room, alias, r => r != null ), "the member never reached the platform" );
                    platform.RunSql( $"insert into private.chat_scheduled_messages ( attempt_id, tenant_id, channel_id, author_kind, author_alias, scheduled_by_alias, writer_aliases, body, send_at ) values ( gen_random_uuid(), '{tenantId}', '{room}', 'person', '{alias}', '{alias}', array['{alias}'::uuid], 'Good morning', now() )" );
                }

                using ( var rockContext = new RockContext() )
                {
                    if ( reason == "age" )
                    {
                        SetBirthDate( barred, 12 );
                    }
                    else
                    {
                        fixture.BarFromChatPage( barred );
                    }

                    // The changed birthdate sends the list itself, and the later of the two stands.
                    Assert.IsTrue( sync.WaitForPushes( ChatDoorScene.PushWait ) );

                    var list = ChatKeptOut.Read( rockContext );
                    using ( var client = new ChatPlatformSyncHelper.PlatformClient( configuration ) )
                    {
                        Assert.IsTrue( client.SignIn( out var failure ), failure );
                        Assert.AreEqual( null, client.SendKeptOut( list.ReadAtUtc, list.PersonAliasGuids, list.BirthDateOwedAliasGuids ).Problem );
                    }
                }

                Assert.AreEqual( "True, cannot_post", KeptOutAndPosted( platform, tenantId, fixture.PrimaryAliasGuid( barred ) ) );
                Assert.AreEqual( "False, posted", KeptOutAndPosted( platform, tenantId, fixture.PrimaryAliasGuid( welcome ) ) );
            }
        }

        /// <summary>
        /// Whether the platform holds somebody as kept out, and what became of the message they
        /// scheduled when its time came.
        /// </summary>
        private static string KeptOutAndPosted( LocalChatPlatform platform, Guid tenantId, Guid aliasGuid )
        {
            var isKeptOut = ( bool ) platform.RunSql( $"select is_kept_out from public.chat_aliases where tenant_id = '{tenantId}' and person_alias_guid = '{aliasGuid}'" ).Single()["is_kept_out"];
            var outcome = ( string ) platform.RunSql( $"select private.chat_scheduled_post_one( s.id ) as outcome from private.chat_scheduled_messages s where s.tenant_id = '{tenantId}' and s.author_alias = '{aliasGuid}'" ).Single()["outcome"];

            return $"{isKeptOut}, {outcome}";
        }

        #endregion On the platform

        #region Helpers

        /// <summary>
        /// How many lists chat has been sent, once everything under way has ended.
        /// </summary>
        private static int Sent( ChatDoorScene scene )
        {
            scene.WaitForPushes();

            // A push may have asked for a list as it ended.
            scene.WaitForPushes();

            return scene.Platform.KeptOut.Count;
        }

        private static void SetAge( ChatDoorScene scene, int personId, int years, bool isInRequest )
        {
            using ( isInRequest ? ChatSyncProjectionFixture.InsideRequest() : null )
            {
                scene.SetAge( personId, years );
            }
        }

        /// <summary>
        /// The ordinary transport, left open. The list goes through a client of its own, which closes
        /// its transport, and the pushes after it share this one.
        /// </summary>
        private sealed class SharedRoad : System.Net.Http.DelegatingHandler
        {
            public SharedRoad() : base( new System.Net.Http.HttpClientHandler() )
            {
            }

            protected override void Dispose( bool disposing )
            {
            }
        }

        /// <summary>
        /// Fails what this thread reads of who is in chat, as a database error inside a save would.
        /// </summary>
        private sealed class FailingChatPeopleRead : DbCommandInterceptor, IDisposable
        {
            private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;

            public FailingChatPeopleRead()
            {
                DbInterception.Add( this );
            }

            public int Count { get; private set; }

            public override void ReaderExecuting( DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext )
            {
                var chatPeopleGuid = Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid();

                if ( Thread.CurrentThread.ManagedThreadId == _threadId
                    && command.CommandText.Contains( "[GroupMember]" )
                    && command.Parameters.Cast<DbParameter>().Any( p => p.Value is Guid guid && guid == chatPeopleGuid ) )
                {
                    Count++;
                    throw new InvalidOperationException( "The test fails this read." );
                }
            }

            public void Dispose()
            {
                DbInterception.Remove( this );
            }
        }

        private static void SetBirthDate( int personId, int years )
        {
            using ( var rockContext = new RockContext() )
            {
                new PersonService( rockContext ).Get( personId ).SetBirthDate( RockDateTime.Today.AddYears( -years ) );
                rockContext.SaveChanges();
            }
        }

        private static void Join( Guid room, int personId )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var group = new GroupService( rockContext ).Get( room );
                new GroupMemberService( rockContext ).Add( new GroupMember
                {
                    GroupId = group.Id,
                    PersonId = personId,
                    GroupRoleId = Rock.Web.Cache.GroupTypeCache.Get( group.GroupTypeId ).DefaultGroupRoleId.Value,
                    GroupMemberStatus = GroupMemberStatus.Active
                } );
                rockContext.SaveChanges();
            }
        }

        #endregion Helpers
    }
}
