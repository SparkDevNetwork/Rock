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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Blocks.Communication.Chat;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Communication.Chat.ChatLeaderboard;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// What one person is shown of who has points: the platform's list, with Rock's photos and
    /// profile addresses, and nothing else of the people on it.
    /// </summary>
    [TestClass]
    public class ChatLeaderboardDatabaseTests : DatabaseTestsBase
    {
        private const string PlainTemplate = "{{ Period }}|{% for person in People %}{{ person.Place }} {{ person.Name | Escape }} {{ person.Points }} [{{ person.ProfileUrl }}] {{ person.PhotoUrl }};{% endfor %}|{{ Mine.Place }} {{ Mine.Points }} {{ Mine.IsTied }}|{{ PeopleCount }}|{{ PointsIconUrl }}";

        [TestMethod]
        [DataRow( "week", "7", DisplayName = "the last 7 days" )]
        [DataRow( "month", "30", DisplayName = "the last 30 days" )]
        [DataRow( "all", "null", DisplayName = "all time" )]
        public async Task TheTemplateReadsThePeopleInThePlatformsOrder( string period, string days )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var first = scene.AddChatPerson( "First" );
                var gone = Guid.NewGuid();
                scene.Configuration.ViewProfileAddress = "/people/{PersonId}";
                var platform = new Standings( Listed( 1, 12, scene.Alias( first ), "Ana", "<b>Diaz</b>", "https://church.example/GetImage.ashx?guid=1" ), Listed( 2, 5, gone, "Lee", "Gone" ) );

                var leaderboard = await ReadAsync( scene, viewer, platform, period, 50, PlainTemplate );

                Assert.IsNull( leaderboard.Notice );
                Assert.AreEqual( $"{period}|1 Ana &lt;b&gt;Diaz&lt;/b&gt; 12 [/people/{first}] https://church.example/GetImage.ashx?guid=1;2 Lee Gone 5 [] /GetAvatar.ashx?Text=LG;|2 5 true|9|", leaderboard.Html );
                Assert.AreEqual( "{\"p_days\":" + days + ",\"p_limit\":50}", platform.Asked );
            }
        }

        /// <summary>
        /// Rock's own photo address names a person's gender and age. Everyone on the page would read it.
        /// </summary>
        [TestMethod]
        public async Task APhotoAddressSaysNothingOfAPerson()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var child = scene.AddChatPerson( "Child" );
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( child );
                    person.Gender = Gender.Female;
                    person.AgeClassification = AgeClassification.Child;
                    rockContext.SaveChanges();
                }

                var platform = new Standings( Listed( 1, 3, scene.Alias( child ), "\u00c9l\u00e9a", "&Co" ), Listed( 2, 1, scene.Alias( child ), "", "" ) );
                var leaderboard = await ReadAsync( scene, scene.AddChatPerson( "Viewer" ), platform, "week", 50, "{% for person in People %}{{ person.PhotoUrl }};{% endfor %}" );

                Assert.AreEqual( "/GetAvatar.ashx?Text=%C3%89%26;/GetAvatar.ashx?Text=;", leaderboard.Html );
            }
        }

        /// <summary>
        /// The page's request is still there when the template is drawn, after the platform answered.
        /// </summary>
        [TestMethod]
        public void TheBlockDrawsATemplateThatReadsTheRequest()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var page = PageCache.Get( Rock.SystemGuid.Page.EXTERNAL_HOMEPAGE.AsGuid() );
                var request = ChatSyncProjectionFixture.RequestFor( new PersonService( rockContext ).Get( viewer ) );
                request.PrepareRequestForPage( page );
                var settings = new BlockCache();
                settings.SetFromEntity( new Block { Guid = Guid.NewGuid(), Name = "Chat Leaderboard", PageId = page.Id } );
                settings.AttributeValues = new Dictionary<string, AttributeValueCache>
                {
                    ["Template"] = new AttributeValueCache { Value = "{{ 'Global' | Page:'Path' }} {{ 'Global' | Page:'Host' }} {{ People[0].Name }}" }
                };
                var block = new ChatLeaderboard
                {
                    RockContext = rockContext,
                    RequestContext = request,
                    PageCache = page,
                    BlockCache = settings,
                    Client = ClientOf( scene, new Standings( Listed( 1, 3, Guid.NewGuid(), "Ana", "Diaz" ) ), rockContext )
                };

                var answer = InsideHttpRequest( "https://church.example/leaderboard", () => block.GetLeaderboard( "week" ) );

                Assert.AreEqual( HttpStatusCode.OK, answer.StatusCode, answer.Error );
                Assert.AreEqual( "/leaderboard church.example Ana Diaz", ( ( ChatLeaderboardBag ) answer.Content ).Html );
            }
        }

        [TestMethod]
        [DataRow( 0, 1 )]
        [DataRow( 9000, 2000 )]
        public async Task ANumberOfPeopleThePlatformRefusesIsBroughtWithinIt( int setting, int asked )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var platform = new Standings();

                var leaderboard = await ReadAsync( scene, scene.AddChatPerson( "Viewer" ), platform, "week", setting, PlainTemplate );

                Assert.AreEqual( asked, ( int ) JObject.Parse( platform.Asked )["p_limit"] );
                Assert.IsNull( leaderboard.Html, "nobody has a point" );
                Assert.IsNull( leaderboard.Notice );
            }
        }

        [TestMethod]
        public async Task ATemplateReachesNothingElseOfAPerson()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var other = scene.AddChatPerson( "Other" );
                var platform = new Standings( Listed( 1, 3, scene.Alias( other ), "Ana", "Diaz" ) );

                var leaderboard = await ReadAsync( scene, scene.AddChatPerson( "Viewer" ), platform, "week", 50, "[{% for person in People %}{{ person.Id }}{{ person.Guid }}{{ person.Email }}{{ person.PersonAliasGuid }}{{ person.Person.LastName }}{% endfor %}]" );

                Assert.AreEqual( "[]", leaderboard.Html );
            }
        }

        [TestMethod]
        public async Task LookingEnrolsNobodyAndAsksNothingForThem()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var stranger = scene.Fixture.AddPerson( "Stranger" );
                var platform = new Standings();

                var leaderboard = await ReadAsync( scene, stranger, platform, "week", 50, PlainTemplate );

                Assert.AreEqual( ChatDoorHelper.LeaderboardOpenChatNotice, leaderboard.Notice );
                Assert.IsNull( platform.Asked );
                using ( var rockContext = new RockContext() )
                {
                    Assert.IsFalse( ChatDoorHelper.IsEnrolledInChat( stranger, rockContext ) );
                }
            }
        }

        [TestMethod]
        public async Task SomeoneBannedIsShownNothing()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var banned = scene.AddChatPerson( "Banned" );
                scene.AddToBanList( banned );
                var platform = new Standings();

                var leaderboard = await ReadAsync( scene, banned, platform, "week", 50, PlainTemplate );

                Assert.AreEqual( ChatDoorHelper.LeaderboardClosedNotice, leaderboard.Notice );
                Assert.IsNull( platform.Asked );
            }
        }

        [TestMethod]
        [DataRow( "rpc.bad_request", ChatDoorHelper.LeaderboardOffNotice, DisplayName = "points are off" )]
        [DataRow( "authz.not_live_person", ChatDoorHelper.LeaderboardClosedNotice, DisplayName = "the platform does not admit them" )]
        [DataRow( "rate.limited", null, DisplayName = "anything else is no answer" )]
        public async Task ARefusalIsSaidInOneSentence( string code, string notice )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var leaderboard = await ReadAsync( scene, scene.AddChatPerson( "Viewer" ), new Standings { Refusal = code }, "week", 50, PlainTemplate );

                Assert.AreEqual( notice, leaderboard?.Notice );
                Assert.AreEqual( notice == null, leaderboard == null );
            }
        }

        /// <summary>
        /// The template Rock ships draws every period, with a link only where the person may follow it.
        /// </summary>
        [TestMethod]
        [DataRow( "week" )]
        [DataRow( "all" )]
        public async Task TheShippedTemplateDrawsAndEscapesItsPeople( string period )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var people = Enumerable.Range( 1, 50 ).Select( place => (place, id: scene.AddChatPerson( "Person" + place )) ).ToList();
                scene.Configuration.ViewProfileAddress = "/people/{PersonGuid}";
                var platform = new Standings( people.Select( person => Listed( person.place, 60 - person.place, scene.Alias( person.id ), "<i>Ana", "Diaz" ) )
                    .Append( Listed( 51, 1, Guid.NewGuid(), "Lee", "Gone" ) ).ToArray() );
                var viewer = scene.AddChatPerson( "Viewer" );
                var template = System.IO.File.ReadAllText( ShippedTemplatePath() );

                var leaderboard = await ReadAsync( scene, viewer, platform, period, 51, template );

                Assert.IsFalse( leaderboard.Html.Contains( "<i>" ), "a name is never markup" );
                Assert.IsFalse( leaderboard.Html.Contains( "Lava Error" ), leaderboard.Html );
                Assert.AreEqual( 50, leaderboard.Html.Split( new[] { "<a class=\"lb-name\" href=\"/people/" }, StringSplitOptions.None ).Length - 1 );
                StringAssert.Contains( leaderboard.Html, "<span class=\"lb-name\">Lee Gone</span>" );
                StringAssert.Contains( leaderboard.Html, "You have 5 points. Tied for 2nd." );
            }
        }

        private static string ShippedTemplatePath()
        {
            var folder = new System.IO.DirectoryInfo( AppDomain.CurrentDomain.BaseDirectory );
            while ( !System.IO.Directory.Exists( System.IO.Path.Combine( folder.FullName, "RockWeb" ) ) )
            {
                folder = folder.Parent;
            }

            return System.IO.Path.Combine( folder.FullName, "RockWeb", "Assets", "Lava", "ChatLeaderboard.lava" );
        }

        private static JObject Listed( int place, int points, Guid aliasGuid, string nickName, string lastName, string avatarUrl = null )
        {
            return new JObject
            {
                ["person_alias_guid"] = aliasGuid,
                ["nick_name"] = nickName,
                ["last_name"] = lastName,
                ["avatar_url"] = avatarUrl,
                ["points"] = points,
                ["place"] = place
            };
        }

        private static async Task<ChatLeaderboardBag> ReadAsync( ChatDoorScene scene, int viewerId, Standings platform, string period, int count, string template )
        {
            using ( var rockContext = new RockContext() )
            {
                var client = ClientOf( scene, platform, rockContext );
                var viewer = new PersonService( rockContext ).Get( viewerId );

                return await ChatDoorHelper.ReadLeaderboardAsync( viewer, period, count, fields => template.ResolveMergeFields( fields, null, string.Empty ), scene.Configuration, client, rockContext, CancellationToken.None );
            }
        }

        private static ChatPersonClient ClientOf( ChatDoorScene scene, Standings platform, RockContext rockContext )
        {
            return new ChatPersonClient( platform )
            {
                ReadConfiguration = () => scene.Configuration,
                SignToken = ( person, configuration ) => ChatSessionHelper.MintToken( person, new ChatSessionContext { Configuration = configuration }, rockContext )
            };
        }

        /// <summary>
        /// Runs something as ASP.NET runs a block action: what follows an await is run on the request's
        /// own thread, where alone its HttpContext is, unless the code said it does not need that.
        /// </summary>
        private static T InsideHttpRequest<T>( string url, Func<Task<T>> run )
        {
            var context = System.Web.HttpContext.Current;
            var synchronization = SynchronizationContext.Current;
            using ( var simulator = new RockHttpSimulator() )
            {
                try
                {
                    simulator.SimulateRequest( new Uri( url ) );
                    var request = new RequestThread( System.Web.HttpContext.Current );
                    SynchronizationContext.SetSynchronizationContext( request );
                    var task = run();
                    task.ContinueWith( done => request.Finish(), TaskScheduler.Default );
                    request.RunUntilFinished();

                    return task.GetAwaiter().GetResult();
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext( synchronization );
                    System.Web.HttpContext.Current = context;
                }
            }
        }

        private sealed class RequestThread : SynchronizationContext
        {
            private readonly BlockingCollection<Action> _work = new BlockingCollection<Action>();

            private readonly System.Web.HttpContext _context;

            public RequestThread( System.Web.HttpContext context )
            {
                _context = context;
            }

            public override void Post( SendOrPostCallback callback, object state )
            {
                _work.Add( () =>
                {
                    System.Web.HttpContext.Current = _context;
                    callback( state );
                } );
            }

            public void Finish()
            {
                _work.CompleteAdding();
            }

            public void RunUntilFinished()
            {
                foreach ( var action in _work.GetConsumingEnumerable() )
                {
                    action();
                }
            }
        }

        /// <summary>
        /// The platform's answer to who has points, with the arguments it was asked with.
        /// </summary>
        private sealed class Standings : HttpMessageHandler
        {
            private readonly JObject[] _people;

            public Standings( params JObject[] people )
            {
                _people = people;
            }

            public string Refusal { get; set; }

            public string Asked { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                if ( request.RequestUri.AbsolutePath == ChatDoorScene.ExchangePath )
                {
                    return Answer( HttpStatusCode.OK, new JObject { ["access_token"] = "person-token", ["expires_in"] = 300 } );
                }

                Assert.AreEqual( "/rest/v1/rpc/chat_list_points", request.RequestUri.AbsolutePath );
                Asked = await request.Content.ReadAsStringAsync();

                return Refusal != null
                    ? Answer( HttpStatusCode.BadRequest, new JObject { ["code"] = "P0001", ["message"] = Refusal } )
                    : Answer( HttpStatusCode.OK, new JObject
                    {
                        ["points"] = 17,
                        ["people_count"] = _people.Length == 0 ? 0 : 9,
                        ["people"] = new JArray( _people.Cast<object>().ToArray() ),
                        ["mine"] = new JObject { ["points"] = 5, ["place"] = 2, ["is_tied"] = true }
                    } );
            }

            private static HttpResponseMessage Answer( HttpStatusCode status, JObject body )
            {
                return new HttpResponseMessage( status ) { Content = new StringContent( body.ToString(), Encoding.UTF8, "application/json" ) };
            }
        }
    }
}
