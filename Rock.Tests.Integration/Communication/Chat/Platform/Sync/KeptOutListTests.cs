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

using Microsoft.VisualStudio.TestTools.UnitTesting;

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

        [TestMethod]
        public void SomebodyNewToChatWhomTheAgeKeepsOutIsOnTheListAtOnce()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var room = scene.AddPrivateRoom( "Small group" );
                var child = scene.Fixture.AddPerson( "Child" );
                var adult = scene.Fixture.AddPerson( "Adult" );
                SetAge( scene, child, 12, true );
                SetAge( scene, adult, 40, true );
                var before = Sent( scene );

                Join( room, adult );
                Assert.AreEqual( before, Sent( scene ), "somebody chat lets in changes nothing on the list" );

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

        #endregion The minimum age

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

        #endregion Chat's page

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
