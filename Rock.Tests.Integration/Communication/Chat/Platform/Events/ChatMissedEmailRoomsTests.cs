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

using Rock.Communication;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Events
{
    /// <summary>
    /// What a missed chat email names once the person may no longer see a room. The platform lists
    /// the rooms as it claims, and Rock reads their names from its own records, so somebody taken
    /// out of a room meanwhile would otherwise read the name it has now.
    /// </summary>
    [TestClass]
    public class ChatMissedEmailRoomsTests : DatabaseTestsBase
    {
        private const string Secret = "Care for the Decker family";

        [TestInitialize]
        public void ForgetEarlierRuns()
        {
            ChatPlatformEventHelper.ForgetHandledIds();
        }

        [TestMethod]
        public void APrivateRoomIsNamedToSomebodyInIt()
        {
            using ( var scene = new Scene() )
            {
                scene.Doors.Fixture.AddMember( scene.Room, scene.Ada );

                StringAssert.Contains( scene.EmailFor( scene.Missed( scene.Room, "channel" ) ), Secret );
            }
        }

        [TestMethod]
        [DataRow( "left" )]
        [DataRow( "inactive" )]
        [DataRow( "banned" )]
        [DataRow( "closed" )]
        public void ARoomThePersonMayNoLongerSeeIsNotNamed( string how )
        {
            using ( var scene = new Scene() )
            {
                scene.Doors.Fixture.AddMember( scene.Room, scene.Ada, m =>
                {
                    m.IsChatBanned = how == "banned";
                    m.GroupMemberStatus = how == "inactive" ? GroupMemberStatus.Inactive : GroupMemberStatus.Active;
                } );

                if ( how == "left" )
                {
                    scene.Doors.Fixture.DeleteMember( scene.Room, scene.Ada );
                }
                else if ( how == "closed" )
                {
                    scene.Doors.Fixture.EditChannel( scene.Room, g => g.IsChatEnabledOverride = false );
                }

                var email = scene.EmailFor( scene.Missed( scene.Room, "channel" ) );

                Assert.IsNull( email, "the email names nothing the person may see, so none goes" );
                Assert.AreEqual( 1, scene.Acknowledged, "and its event is done" );
            }
        }

        /// <summary>
        /// Somebody put on the Chat Ban List after the platform had queued their email reads no more of
        /// chat, a public channel included, and their memberships stay as they were.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void NothingGoesToSomebodyOnTheChatBanList( bool isPublic )
        {
            using ( var scene = new Scene() )
            {
                scene.Doors.Fixture.AddMember( scene.Room, scene.Ada );
                var room = isPublic ? scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "Announcements" ) : scene.Room;
                Assert.IsNotNull( scene.EmailFor( scene.Missed( room, "channel" ) ), "the scene: before the ban the email goes" );

                scene.Doors.AddToBanList( scene.Ada );

                Assert.IsNull( scene.EmailFor( scene.Missed( room, "channel" ) ) );
                Assert.AreEqual( 2, scene.Acknowledged, "and its event is done" );
            }
        }

        /// <summary>
        /// The rooms the person may still see are told as before.
        /// </summary>
        [TestMethod]
        public void TheOtherRoomsAreStillNamed()
        {
            using ( var scene = new Scene() )
            {
                var open = scene.Doors.AddPrivateRoom( "Greeters" );
                scene.Doors.Fixture.AddMember( open, scene.Ada );

                var email = scene.EmailFor( scene.Missed( scene.Room, "channel" ), scene.Missed( open, "channel" ) );

                StringAssert.Contains( email, "Greeters" );
                Assert.IsFalse( email.Contains( Secret ), email );
                Assert.IsFalse( email.Contains( scene.Room.ToString() ), "nor is it linked to" );
            }
        }

        /// <summary>
        /// Anybody in chat may read a public channel without being in it.
        /// </summary>
        [TestMethod]
        public void APublicChannelIsNamedToSomebodyWhoLeftIt()
        {
            using ( var scene = new Scene() )
            {
                var open = scene.Doors.Fixture.AddChannel( scene.Doors.Fixture.SharedGroupTypeId, "Announcements" );

                StringAssert.Contains( scene.EmailFor( scene.Missed( open, "channel" ) ), "Announcements" );
            }
        }

        [TestMethod]
        public void AConversationThePersonLeftIsNotNamed()
        {
            using ( var scene = new Scene() )
            {
                var others = new[] { "Bo", "Cy" }.Select( n => scene.Doors.Alias( scene.Doors.AddGrownUp( n ) ) ).ToArray();
                var conversation = scene.Doors.Start( scene.Ada, others ).ChannelGuid.Value;
                Assert.AreEqual( "ok", scene.Doors.Rename( scene.Ada, conversation, "Surprise party" ).Code );
                StringAssert.Contains( scene.EmailFor( scene.Missed( conversation, "group" ) ), "Surprise party" );

                Assert.AreEqual( "ok", scene.Doors.Leave( scene.Ada, conversation ).Code );

                Assert.IsNull( scene.EmailFor( scene.Missed( conversation, "group" ) ) );
            }
        }

        /// <summary>
        /// A church with a private room, a person with an email address, and the platform's offer of
        /// what the person missed.
        /// </summary>
        private sealed class Scene : IDisposable
        {
            private readonly Offers _offers = new Offers();

            public Scene()
            {
                Doors = new ChatDoorScene();
                Ada = Doors.AddGrownUp( "Ada" );
                Room = Doors.AddPrivateRoom( Secret );

                // The scene's type shows every room to everyone, which opens a private one as well.
                Doors.Fixture.EditChannel( Room, g => g.IsChatChannelAlwaysShownOverride = false );

                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [Email] = 'ada@example.org', [IsEmailActive] = 1, [EmailPreference] = 0 WHERE [Id] = @p0", Ada );
                }
            }

            public ChatDoorScene Doors { get; }

            public int Ada { get; }

            public Guid Room { get; }

            public int Acknowledged => _offers.Acknowledged;

            public JObject Missed( Guid channel, string kind )
            {
                return new JObject
                {
                    ["channel"] = channel,
                    ["kind"] = kind,
                    ["first"] = 7,
                    ["messages"] = 2,
                    ["senders"] = new JArray(),
                    ["title_people"] = new JArray(),
                    ["last_at"] = "2026-12-30T09:00:00+00:00"
                };
            }

            /// <summary>
            /// Runs the job over one event listing these rooms and returns what its email says, or
            /// null where none went.
            /// </summary>
            public string EmailFor( params JObject[] rooms )
            {
                _offers.Next = new JArray( new JObject
                {
                    ["event_id"] = Guid.NewGuid(),
                    ["kind"] = ChatPlatformEventHelper.MissedMessagesKind,
                    ["payload"] = new JObject { ["person"] = Doors.Alias( Ada ), ["conversations"] = new JArray( rooms ), ["more"] = 0 }
                } );

                var sent = new List<RockEmailMessage>();
                var options = new ChatPlatformEventHelper.DeliveryOptions
                {
                    ReadChatPageUrl = () => "https://church.example.org/chat",
                    ReadHandledIds = () => null,
                    SaveHandledIds = value => { },
                    RememberPointsResend = guid => { },
                    IsChatOpen = () => true,
                    Send = message =>
                    {
                        sent.Add( message );
                        return true;
                    }
                };

                using ( var client = new ChatPlatformSyncHelper.PlatformClient( Doors.Configuration, _offers ) { PlatformToken = "stub" } )
                using ( var rockContext = new RockContext() )
                {
                    var report = ChatPlatformEventHelper.Run( rockContext, client, options );
                    Assert.AreEqual( 0, report.Failed, report.Describe() );
                }

                return sent.SingleOrDefault()?.GetRecipients().Single().MergeFields["MissedChat"].ToJson();
            }

            public void Dispose()
            {
                Doors.Dispose();
            }
        }

        /// <summary>
        /// The platform's side of the job: one page of events, then none.
        /// </summary>
        private sealed class Offers : HttpMessageHandler
        {
            public JArray Next { get; set; }

            public int Acknowledged { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var body = JObject.Parse( await request.Content.ReadAsStringAsync() );
                var answer = "{\"enabled\":true}";

                if ( body["p_event_ids"] is JArray ids )
                {
                    Acknowledged += ids.Count;
                    answer = "{\"acked\":" + ids.Count + "}";
                }
                else if ( body["p_kinds"] != null )
                {
                    answer = ( Next ?? new JArray() ).ToString( Newtonsoft.Json.Formatting.None );
                    Next = null;
                }

                return new HttpResponseMessage( HttpStatusCode.OK ) { Content = new StringContent( answer, Encoding.UTF8, "application/json" ) };
            }
        }
    }
}
