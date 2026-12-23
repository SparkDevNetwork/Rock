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
using System.Diagnostics;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// Somebody's first visit to chat: the platform holds them before the page reads from it.
    /// </summary>
    [TestClass]
    public class FirstVisitTests : DatabaseTestsBase
    {
        [TestMethod]
        public void TheFirstVisitWaitsUntilChatHoldsThePersonAndALaterOneAsksNothing()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.Fixture.AddPerson( "Ada" );
                scene.Platform.PushDelay = TimeSpan.FromMilliseconds( 500 );

                Assert.AreEqual( "ok", scene.OpenSession( ada ).Gate );
                Assert.IsTrue( scene.Platform.HasTaken( scene.Alias( ada ) ), "the page is given to somebody chat holds" );

                var pushes = scene.WaitForPushes().Count;
                Assert.AreEqual( "ok", scene.OpenSession( ada ).Gate );
                Assert.AreEqual( pushes, scene.WaitForPushes().Count );
            }
        }

        [TestMethod]
        public void AFirstVisitOpensWhereChatIsSlow()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var ada = scene.Fixture.AddPerson( "Ada" );
                scene.Platform.PushDelay = TimeSpan.FromMinutes( 1 );

                var watch = Stopwatch.StartNew();
                Assert.AreEqual( "ok", scene.OpenSession( ada ).Gate );
                Assert.IsTrue( watch.Elapsed < TimeSpan.FromSeconds( 20 ), "the page waited " + watch.Elapsed );
                scene.Platform.PushDelay = TimeSpan.Zero;
            }
        }

        [TestMethod]
        public void ThePageLearnsWhetherChatHoldsItsPerson()
        {
            using ( var scene = new ChatDoorScene() )
            {
                scene.Override.ResendDelay = TimeSpan.FromMilliseconds( 200 );
                var ada = scene.Fixture.AddPerson( "Ada" );
                var banned = scene.Fixture.AddPerson( "Banned" );
                scene.AddToBanList( banned );

                Assert.IsTrue( scene.EnsurePerson( ada ), "enrolled and sent, though no page was opened before" );
                Assert.IsTrue( scene.EnsurePerson( ada ), "and again, since only chat knows whom it holds" );
                Assert.IsFalse( scene.EnsurePerson( banned ) );

                scene.Platform.IsPushFailing = true;
                Assert.IsFalse( scene.EnsurePerson( ada ) );
                scene.Platform.IsPushFailing = false;

                using ( var rockContext = new RockContext() )
                {
                    Assert.IsFalse( Rock.Communication.Chat.Platform.Session.ChatSessionHelper.EnsurePersonAsync( null, rockContext ).GetAwaiter().GetResult(), "nobody is signed in" );
                }
            }
        }
    }
}
