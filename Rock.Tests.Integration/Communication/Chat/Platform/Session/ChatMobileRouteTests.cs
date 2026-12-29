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
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Dispatcher;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Blocks.Communication.Chat;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Mobile;
using Rock.Model;
using Rock.Net;
using Rock.Rest.Filters;
using Rock.Rest.Utility;
using Rock.Rest.v2;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Session
{
    /// <summary>
    /// The mobile app's chat routes, called by their addresses with the app's own headers and JSON,
    /// so the address, the guard, the body, the rules behind them and the answer's shape are all the
    /// ones the app meets. What each rule decides is tested where the rule lives.
    /// </summary>
    [TestClass]
    public class ChatMobileRouteTests : DatabaseTestsBase
    {
        [TestMethod]
        public void TheAppStartsADirectMessage()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var closed = scene.AddChatPerson( "Closed", isOpenDmAllowed: false );

                var refused = app.Post( ada, "direct-message", new { PersonAliasGuids = new[] { scene.Alias( closed ) } } );
                Assert.AreEqual( "door.target_not_eligible", ( string ) refused["code"] );
                Assert.AreEqual( scene.Alias( closed ), ( Guid? ) refused["personAliasGuid"], "the app is told who it is about" );
                Assert.IsNotNull( ( string ) refused["message"] );

                Assert.AreEqual( "door.bad_request", ( string ) app.Post( ada, "direct-message", new { } )["code"], "nobody named" );

                var started = app.Post( ada, "direct-message", new { PersonAliasGuids = new[] { scene.Alias( bo ) } } );
                Assert.AreEqual( "ok", ( string ) started["code"], ( string ) started["message"] );
                Assert.AreEqual( false, ( bool? ) started["isPending"], "the stand-in answered the push at once" );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( ( Guid ) started["channelGuid"] ) );

                Assert.AreEqual( ( Guid ) started["channelGuid"], scene.Start( ada, scene.Alias( bo ) ).ChannelGuid, "the web reopens the same conversation" );
            }
        }

        [TestMethod]
        public void TheAppJoinsAndLeavesAChannel()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                // The fixture's type pins every room, so this one is made neither public nor pinned.
                var hidden = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = false;
                } );

                Assert.AreEqual( "door.not_found", ( string ) app.Post( ada, "join", new { ChannelGuid = hidden } )["code"], "a room Ada may not know of" );
                Assert.AreEqual( "door.not_found", ( string ) app.Post( ada, "join", new { } )["code"], "no channel named" );

                var joined = app.Post( ada, "join", new { ChannelGuid = room } );
                Assert.AreEqual( "ok", ( string ) joined["code"], ( string ) joined["message"] );
                Assert.AreEqual( false, ( bool? ) joined["isPending"], "the stand-in answered the push at once" );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );

                var left = app.Post( ada, "leave", new { ChannelGuid = room } );
                Assert.AreEqual( "ok", ( string ) left["code"], ( string ) left["message"] );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada );

                Assert.AreEqual( "door.not_member", ( string ) app.Post( ada, "leave", new { ChannelGuid = room } )["code"] );
            }
        }

        [TestMethod]
        public void SomebodyWhoseAccessWasWithdrawnIsRefusedOnEveryRoute()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var barred = scene.AddChatPerson( "Barred" );
                var banned = scene.AddChatPerson( "Banned" );
                var open = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                var theirs = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Their room" );
                scene.Fixture.AddMember( theirs, barred );
                scene.Fixture.AddMember( theirs, banned );

                scene.Fixture.BarFromChatPage( barred );
                scene.AddToBanList( banned );

                foreach ( var (person, gate) in new[] { (barred, "no_page_access"), (banned, "banned") } )
                {
                    Assert.AreEqual( gate, ( string ) app.Post( person, "direct-message", new { PersonAliasGuids = new[] { scene.Alias( bo ) } } )["code"], "starting a direct message" );
                    Assert.AreEqual( gate, ( string ) app.Post( person, "join", new { ChannelGuid = open } )["code"], "joining" );
                    Assert.AreEqual( gate, ( string ) app.Post( person, "leave", new { ChannelGuid = theirs } )["code"], "leaving" );

                    Assert.AreEqual( 0, scene.DirectMessagesWithExactly( person, bo ).Count );
                    CollectionAssert.DoesNotContain( scene.ActiveMembers( open ), person );
                    CollectionAssert.Contains( scene.ActiveMembers( theirs ), person );
                }
            }
        }

        [TestMethod]
        public void ARequestThatIsNotTheAppsOwnChangesNothing()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var open = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                var hers = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Her room" );
                scene.Fixture.AddMember( hers, ada );

                var calls = new (string Route, object Body)[]
                {
                    ("direct-message", new { PersonAliasGuids = new[] { scene.Alias( bo ) } }),
                    ("join", new { ChannelGuid = open }),
                    ("leave", new { ChannelGuid = hers })
                };

                foreach ( var (route, body) in calls )
                {
                    Assert.AreEqual( HttpStatusCode.Forbidden, app.Send( ada, route, body, origin: "https://evil.example" ).StatusCode, route + " from a browser" );
                    Assert.AreEqual( HttpStatusCode.Forbidden, app.Send( ada, route, body, isFromApp: false ).StatusCode, route + " without the app's headers" );
                    Assert.AreEqual( HttpStatusCode.Unauthorized, app.Send( null, route, body ).StatusCode, route + " with nobody signed in" );
                }

                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, bo ).Count );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( open ), ada );
                CollectionAssert.Contains( scene.ActiveMembers( hers ), ada );
            }
        }

        [TestMethod]
        [DataRow( "join", "{ \"ChannelGuid\": \"not a guid\" }" )]
        [DataRow( "leave", "{ \"ChannelGuid\": " )]
        [DataRow( "direct-message", "{ \"PersonAliasGuids\": [ \"not a guid\" ] }" )]
        public void ABodyThatCannotBeReadIsABadRequest( string route, string body )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                Assert.AreEqual( HttpStatusCode.BadRequest, app.Send( scene.AddChatPerson( "Ada" ), route, body ).StatusCode );
            }
        }

        [TestMethod]
        public void TheSessionSaysWhatTheWebIsToldAboutFilteringByCampus()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );

                foreach ( var isFiltered in new[] { true, false } )
                {
                    SetFilteredByCampus( isFiltered );

                    Assert.AreEqual( isFiltered, OpenOnTheWeb( ada ).AreSharedChannelsFilteredByCampus, "the web's chat block" );
                    Assert.AreEqual( isFiltered, ( bool? ) app.Post( ada, "session", new { } )["areSharedChannelsFilteredByCampus"], "the app" );
                }
            }
        }

        #region Support

        /// <summary>
        /// Sets the setting on the chat block of the page chat ships, as staff do in its settings.
        /// </summary>
        private static void SetFilteredByCampus( bool isFiltered )
        {
            using ( var rockContext = new RockContext() )
            {
                var block = ChatBlock( rockContext );

                // Rock writes a block type's settings to the database the first time a page shows it.
                Rock.Attribute.Helper.UpdateAttributes( typeof( ChatShell ), EntityTypeCache.GetId<Block>(), "BlockTypeId", block.BlockTypeId.ToString(), rockContext );

                block.LoadAttributes( rockContext );
                block.SetAttributeValue( "FilterSharedChannelsByCampus", isFiltered.ToString() );
                block.SaveAttributeValue( "FilterSharedChannelsByCampus", rockContext );
                BlockCache.Clear();
            }
        }

        private static ChatShellInitializationBox OpenOnTheWeb( int personId )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var blockCache = BlockCache.Get( ChatBlock( rockContext ).Id );
                var block = new ChatShell
                {
                    RockContext = rockContext,
                    RequestContext = ChatSyncProjectionFixture.RequestFor( new PersonService( rockContext ).Get( personId ), new TrackingResponseContext() ),
                    BlockCache = blockCache,
                    PageCache = blockCache.Page
                };

                return ( ChatShellInitializationBox ) block.GetObsidianBlockInitialization();
            }
        }

        private static Block ChatBlock( RockContext rockContext )
        {
            var pageGuid = ChatAddress.ChatPageGuid.AsGuid();
            var blockTypeGuid = ChatDesktopSignInHelper.ChatBlockTypeGuid.AsGuid();

            return new BlockService( rockContext ).Queryable().Single( b => b.Page.Guid == pageGuid && b.BlockType.Guid == blockTypeGuid );
        }

        /// <summary>
        /// A church's mobile application, and the chat routes to call as it.
        /// </summary>
        private sealed class MobileApp : IHttpControllerTypeResolver, IDisposable
        {
            private const string Root = "https://church.example/api/v2/chat/mobile/";

            private readonly string _apiKey = Guid.NewGuid().ToString();

            private readonly HashSet<int> _callerIds = new HashSet<int>();

            private readonly HttpMessageInvoker _client;

            private readonly int _loginId;

            private readonly int _siteId;

            public MobileApp()
            {
                using ( var rockContext = new RockContext() )
                {
                    var login = new UserLogin { UserName = Guid.NewGuid().ToString(), ApiKey = _apiKey, IsConfirmed = true, EntityTypeId = EntityTypeCache.Get( Rock.SystemGuid.EntityType.AUTHENTICATION_DATABASE.AsGuid() ).Id };
                    new UserLoginService( rockContext ).Add( login );
                    rockContext.SaveChanges();
                    _loginId = login.Id;

                    var site = new Site
                    {
                        Name = "Chat routes test app",
                        SiteType = SiteType.Mobile,
                        IsActive = true,
                        AdditionalSettings = new AdditionalSiteSettings { ApiKeyId = login.Id }.ToJson()
                    };
                    new SiteService( rockContext ).Add( site );
                    rockContext.SaveChanges();
                    _siteId = site.Id;
                }

                var config = new HttpConfiguration { IncludeErrorDetailPolicy = IncludeErrorDetailPolicy.Always };
                config.Services.Replace( typeof( IHttpControllerTypeResolver ), this );
                config.Filters.Add( new ValidateAttribute() );
                config.Services.Replace( typeof( IActionValueBinder ), new RockActionValueBinder() );
                config.Formatters.Insert( 0, new ApiPickerJsonMediaTypeFormatter() );
                config.MapHttpAttributeRoutes();
                _client = new HttpMessageInvoker( new HttpServer( config ) );
            }

            public ICollection<Type> GetControllerTypes( IAssembliesResolver assembliesResolver )
            {
                return new[] { typeof( ChatController ) };
            }

            /// <summary>
            /// Calls a route as the app does, and reads its answer.
            /// </summary>
            public JObject Post( int personId, string route, object body )
            {
                var (statusCode, content) = Send( personId, route, body );
                Assert.AreEqual( HttpStatusCode.OK, statusCode, route + ": " + content );

                return JObject.Parse( content );
            }

            /// <summary>
            /// Sends a route a body, an object as JSON and a string as it stands.
            /// </summary>
            public (HttpStatusCode StatusCode, string Content) Send( int? personId, string route, object body, string origin = null, bool isFromApp = true )
            {
                var accessor = new RockRequestContextAccessor();
                if ( personId.HasValue )
                {
                    _callerIds.Add( personId.Value );
                }

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                using ( var simulator = new RockHttpSimulator() )
                using ( var services = new ServiceCollection().AddSingleton<IRockRequestContextAccessor>( accessor ).BuildServiceProvider() )
                using ( var request = new HttpRequestMessage( HttpMethod.Post, Root + route ) )
                {
                    if ( isFromApp )
                    {
                        simulator.SetHeader( "X-Rock-App-Id", _siteId.ToString() ).SetHeader( "X-Rock-Mobile-Api-Key", _apiKey );
                    }

                    simulator.SimulateRequest( new Uri( Root + route ), HttpVerb.POST );

                    accessor.RockRequestContext = personId.HasValue
                        ? ChatSyncProjectionFixture.RequestFor( new PersonService( rockContext ).Get( personId.Value ) )
                        : new RockRequestContext();
                    request.Properties["RockServiceProvider"] = services;

                    // Rock signs the request in from the cookie before a route is chosen.
                    var userName = accessor.RockRequestContext.CurrentUser?.UserName ?? string.Empty;
                    request.SetRequestContext( new HttpRequestContext { Principal = new GenericPrincipal( new GenericIdentity( userName ), null ) } );
                    request.Content = new StringContent( body as string ?? JsonConvert.SerializeObject( body ), Encoding.UTF8, "application/json" );

                    if ( origin != null )
                    {
                        request.Headers.Add( "Origin", origin );
                    }

                    using ( var response = _client.SendAsync( request, CancellationToken.None ).GetAwaiter().GetResult() )
                    {
                        return (response.StatusCode, response.Content?.ReadAsStringAsync().GetAwaiter().GetResult());
                    }
                }
            }

            public void Dispose()
            {
                _client.Dispose();

                using ( var rockContext = new RockContext() )
                {
                    // Rock keeps a history of what each caller changed, which would hold on to them.
                    foreach ( var callerId in _callerIds )
                    {
                        rockContext.Database.ExecuteSqlCommand( "DELETE FROM [History] WHERE [CreatedByPersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 )", callerId );
                    }

                    rockContext.Database.ExecuteSqlCommand( "DELETE FROM [Site] WHERE [Id] = @p0; DELETE FROM [UserLogin] WHERE [Id] = @p1;", _siteId, _loginId );
                }

                SiteCache.Clear();
            }
        }

        #endregion Support
    }
}
