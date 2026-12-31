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
using System.Data.Common;
using System.Data.Entity.Infrastructure.Interception;
using System.Linq;
using System.Reflection;
using System.Web;
using System.Web.Hosting;
using System.Web.Routing;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// That an address of a page of this Rock reaches only those who may view the page, however
    /// it is written. What an address may be at all is proven in ChatLinkAddressTests.
    /// </summary>
    [TestClass]
    public class ChatLinkAddressDatabaseTests : DatabaseTestsBase
    {
        [TestMethod]
        public void APageOfThisRock_IsGivenOnlyToThoseWhoMayViewIt()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var plain = scene.AddChatPerson( "Plain" );
                var administrator = scene.AddChatPerson( "Administrator" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid(), administrator );
                var people = new PersonService( rockContext );

                var staffPage = PageCache.Get( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES.AsGuid() ).Id;
                var openPage = PageCache.Get( Rock.SystemGuid.Page.EXTERNAL_HOMEPAGE.AsGuid() ).Id;
                var host = SiteCache.GetAllActiveSites().SelectMany( s => s.SiteDomainNames ).First( d => !d.Contains( ":" ) );

                using ( WithRoute( "page/{PageId}" ) )
                using ( WithRoute( "my-staff-page", staffPage ) )
                using ( WithRoute( "my-staff-page/{Tab}", staffPage ) )
                using ( WithRoute( "my-open-page", openPage ) )
                using ( WithRoute( "my-shared-route", openPage, staffPage ) )
                {
                    void AssertGiven( bool toPlain, bool toAdministrator, string address )
                    {
                        Assert.AreEqual( toPlain, ChatLinkAddress.Read( address, people.Get( plain ) ) != null, $"{address} for anyone in chat" );
                        Assert.AreEqual( toAdministrator, ChatLinkAddress.Read( address, people.Get( administrator ) ) != null, $"{address} for an administrator" );
                    }

                    AssertGiven( false, true, $"/page/{staffPage}" );
                    AssertGiven( false, true, "/my-staff-page" );
                    AssertGiven( false, true, "/MY-STAFF-PAGE/?a=b#c" );
                    AssertGiven( false, true, "/my-staff-page/points" );
                    AssertGiven( false, true, $"https://{host}/my-staff-page" );
                    AssertGiven( false, true, $"http://{host}:8080/page/{staffPage}" );
                    AssertGiven( true, true, "/my-open-page" );
                    AssertGiven( true, true, $"/page/{openPage}" );

                    // Which page opens depends on the site, so nobody is sent to one they may not view.
                    AssertGiven( false, true, "/my-shared-route" );

                    // A page that is gone leads nobody anywhere. What is no page is given, as a file is.
                    AssertGiven( false, false, "/page/99999999" );
                    AssertGiven( true, true, "/Content/handbook.pdf" );
                    AssertGiven( true, true, "https://elsewhere.example/my-staff-page" );

                    Assert.IsNull( ChatLinkAddress.Read( "/my-staff-page", null ), "nobody signed in" );
                }
            }
        }

        /// <summary>
        /// A route is matched as Rock receives it, so letters written as percent codes are the same page.
        /// </summary>
        [TestMethod]
        [DataRow( "/l\u00edderes", DisplayName = "as typed" )]
        [DataRow( "/l%C3%ADderes", DisplayName = "in percent codes" )]
        [DataRow( "/%6C\u00edderes/", DisplayName = "a plain letter in percent codes" )]
        [DataRow( "https://{host}/l\u00edderes?a=b", DisplayName = "on this Rock's own host" )]
        [DataRow( "https://staff.{host}/l\u00edderes", DisplayName = "on a host below it, which Rock answers as the same site" )]
        public void AStaffPage_IsKeptFromOthersHoweverItsAddressIsWritten( string address )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var plain = scene.AddChatPerson( "Plain" );
                var administrator = scene.AddChatPerson( "Administrator" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid(), administrator );
                var people = new PersonService( rockContext );
                address = address.Replace( "{host}", OwnHost() );

                using ( WithRoute( "l\u00edderes", PageCache.Get( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES.AsGuid() ).Id ) )
                {
                    Assert.IsNull( ChatLinkAddress.Read( address, people.Get( plain ) ), "for anyone in chat" );
                    Assert.IsNotNull( ChatLinkAddress.Read( address, people.Get( administrator ) ), "for an administrator" );
                }
            }
        }

        /// <summary>
        /// A short link of this Rock is judged by where it leads.
        /// </summary>
        [TestMethod]
        [DataRow( "/my-staff-page", false, DisplayName = "to a staff page" )]
        [DataRow( "https://{host}/my-staff-page", false, DisplayName = "to a staff page by its whole address" )]
        [DataRow( "https://elsewhere.example/a", true, DisplayName = "to somewhere else" )]
        [DataRow( "/chat-test-short", false, DisplayName = "to itself" )]
        public void AShortLink_IsGivenOnlyToThoseWhoMayViewWhereItLeads( string leadsTo, bool isGiven )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var plain = new PersonService( rockContext ).Get( scene.AddChatPerson( "Plain" ) );
                var shortLinks = new PageShortLinkService( rockContext );
                var shortLink = new PageShortLink { SiteId = SiteCache.GetAllActiveSites().First().Id, Token = "chat-test-short", Url = leadsTo.Replace( "{host}", OwnHost() ) };
                shortLinks.Add( shortLink );
                rockContext.SaveChanges();

                try
                {
                    using ( WithRoute( "my-staff-page", PageCache.Get( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES.AsGuid() ).Id ) )
                    {
                        Assert.AreEqual( isGiven, ChatLinkAddress.Read( "/chat-test-short", plain ) != null, "by its path" );
                        Assert.AreEqual( isGiven, ChatLinkAddress.Read( $"https://{OwnHost()}/Chat-Test-Short/?a=b", plain ) != null, "by its whole address" );
                    }
                }
                finally
                {
                    shortLinks.Delete( shortLink );
                    rockContext.SaveChanges();
                }
            }
        }

        /// <summary>
        /// Two sites may each have a short link of one name. Which of them opens depends on the site.
        /// </summary>
        [TestMethod]
        public void AShortLinkOfTwoSites_IsGivenOnlyWhereBothMayBeOpened()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            using ( WithRoute( "my-staff-page", PageCache.Get( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES.AsGuid() ).Id ) )
            {
                var plain = new PersonService( rockContext ).Get( scene.AddChatPerson( "Plain" ) );

                using ( WithShortLinks( ("chat-test-two", "https://elsewhere.example/a"), ("Chat-Test-Two", "https://elsewhere.example/b") ) )
                {
                    Assert.IsNotNull( ChatLinkAddress.Read( "/chat-test-two", plain ), "both lead elsewhere" );
                }

                foreach ( var pair in new[] { new[] { "https://elsewhere.example/a", "/my-staff-page" }, new[] { "/my-staff-page", "https://elsewhere.example/a" } } )
                {
                    using ( WithShortLinks( ("chat-test-two", pair[0]), ("Chat-Test-Two", pair[1]) ) )
                    {
                        Assert.IsNull( ChatLinkAddress.Read( "/chat-test-two", plain ), $"{pair[0]}, then {pair[1]}" );
                    }
                }
            }
        }

        /// <summary>
        /// The menu is part of every answer that opens chat, and a leaderboard has many people.
        /// </summary>
        [TestMethod]
        public void ShortLinks_AreLookedUpOnceForAWholeAnswer()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            using ( WithShortLinks( ("chat-test-one", "https://elsewhere.example/a"), ("chat-test-other", "https://elsewhere.example/b") ) )
            {
                var plain = new PersonService( rockContext ).Get( scene.AddChatPerson( "Plain" ) );
                var people = new PersonService( rockContext ).Queryable().Take( 40 ).ToList();
                var menu = new[] { "/chat-test-one", "/chat-test-other", "/chat-test-none", "https://elsewhere.example/c" }
                    .Select( url => new ChatMenuLink { Title = "Link", Url = url } )
                    .ToList();
                int LinksGiven() => ChatMenuLink.Read( menu, plain ).Count;
                int ProfilesGiven( string address ) => ChatDoorHelper.PersonProfileUrlsOf( new ChatPlatformConfiguration { ViewProfileAddress = address }, plain, people ).Count( url => url != null );

                // What is read once and then cached is not what is counted.
                LinksGiven();
                ProfilesGiven( "/chat-test-one?id={PersonId}" );

                AssertLookups( 1, () => Assert.AreEqual( 4, LinksGiven() ) );
                AssertLookups( 1, () => Assert.AreEqual( 40, ProfilesGiven( "/chat-test-one?id={PersonId}" ) ) );
                AssertLookups( 1, () => Assert.AreEqual( 40, ProfilesGiven( "/{PersonId}" ) ) );
                AssertLookups( 0, () => Assert.AreEqual( 40, ProfilesGiven( "https://elsewhere.example/{PersonGuid}" ) ) );
            }
        }

        /// <summary>
        /// Chat ships one link, to its leaderboard, for as long as nobody saved the links.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        public void TheLinkChatShips_IsThereUntilTheLinksAreSaved_AndStaysGoneOnceDeleted()
        {
            using ( ChatSyncProjectionFixture.KeepRouteTable() )
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var plain = new PersonService( rockContext ).Get( scene.AddChatPerson( "Plain" ) );

                // The scene turned chat on, which gave the page its address. Rock registers it as at a start.
                PageRouteService.RefreshRouteTable();

                string Shown() => string.Join( ", ", ChatPlatformConfigurationService.ToConfigurationBag( ChatPlatformConfigurationService.Read() ).MenuLinks.Select( l => $"{l.Title}|{l.Url}|{l.IconCssClass}" ) );
                string Given() => string.Join( ", ", ChatMenuLink.Read( ChatPlatformConfigurationService.Read().MenuLinks, plain ).Select( l => $"{l.Title}|{l.Url}|{l.IsForPoints}" ) );
                void Save( string name, params ChatMenuLink[] links ) => ChatPlatformConfigurationService.SaveChurchSettings( new ChatPlatformConfiguration { MenuLinks = links.ToList(), AreGifsEnabled = true }, new[] { name } );

                Assert.AreEqual( "Leaderboard|/chat/leaderboard|ti ti-trophy", Shown() );
                Assert.AreEqual( "Leaderboard|/chat/leaderboard|True", Given() );

                Save( "areGifsEnabled" );
                Assert.IsNull( ChatPlatformConfigurationService.Read().MenuLinks );
                Assert.AreEqual( "Leaderboard|/chat/leaderboard|ti ti-trophy", Shown(), "another setting was saved" );

                Save( "menuLinks" );
                Assert.AreEqual( "", Shown() + Given(), "deleted" );
                Save( "areGifsEnabled" );
                Assert.AreEqual( "", Shown() + Given(), "and another setting saved since" );

                Save( "menuLinks", new ChatMenuLink { Title = "Kudos", Url = "/CHAT/Leaderboard?a=b" }, new ChatMenuLink { Title = "Handbook", Url = "/Content/handbook.pdf" } );
                Assert.AreEqual( "Kudos|/CHAT/Leaderboard?a=b|True, Handbook|/Content/handbook.pdf|False", Given(), "it is known by the page, whatever staff write" );

                // A church without the page, as where the update found nothing to put it on.
                rockContext.Database.ExecuteSqlCommand( "DELETE FROM [PageRoute] WHERE [Guid] = @p0", ChatAddress.LeaderboardRouteGuid );
                rockContext.Database.ExecuteSqlCommand( "DELETE FROM [Block] WHERE [PageId] = (SELECT [Id] FROM [Page] WHERE [Guid] = @p0); DELETE FROM [Page] WHERE [Guid] = @p0", ChatAddress.LeaderboardPageGuid );
                PageCache.Clear();
                PageRouteService.RefreshRouteTable();

                Assert.AreEqual( 0, ChatMenuLink.OrShipped( null ).Count, "no link ships to a page that is not there" );
                Assert.AreEqual( 0, ChatMenuLink.Read( null, plain ).Count );
                Assert.AreEqual( "Handbook|/Content/handbook.pdf|False", string.Join( ", ", ChatMenuLink.Read( new List<ChatMenuLink> { new ChatMenuLink { Title = "Handbook", Url = "/Content/handbook.pdf" } }, plain ).Select( l => $"{l.Title}|{l.Url}|{l.IsForPoints}" ) ), "what staff saved stays" );
            }
        }

        /// <summary>
        /// Whom staff shut out of chat's page may not view the leaderboard under it, and is given no link.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        public void TheLinkChatShips_IsGivenOnlyToThoseWhoMayViewThePage_AndAsksTheDatabaseNothing()
        {
            using ( ChatSyncProjectionFixture.KeepRouteTable() )
            using ( var scene = new ChatDoorScene() )
            using ( var rockContext = new RockContext() )
            {
                var plain = new PersonService( rockContext ).Get( scene.AddChatPerson( "Plain" ) );
                PageRouteService.RefreshRouteTable();

                // What is read once and then cached is not what is counted.
                Assert.AreEqual( 1, ChatMenuLink.Read( null, plain ).Count );
                var queries = new List<string>();
                using ( new CountingCommands( queries.Add ) )
                {
                    Assert.AreEqual( 1, ChatMenuLink.Read( null, plain ).Count );
                }

                Assert.AreEqual( "", string.Join( Environment.NewLine, queries ) );
                Assert.AreEqual( 0, ChatMenuLink.Read( null, null ).Count, "nobody signed in" );

                new AuthService( rockContext ).Add( new Auth
                {
                    EntityTypeId = EntityTypeCache.Get<Page>().Id,
                    EntityId = PageCache.Get( ChatAddress.ChatPageGuid.AsGuid() ).Id,
                    Order = -1,
                    Action = Rock.Security.Authorization.VIEW,
                    AllowOrDeny = "D",
                    SpecialRole = SpecialRole.AllUsers
                } );
                rockContext.SaveChanges();
                Rock.Security.Authorization.Clear();

                Assert.AreEqual( 0, ChatMenuLink.Read( null, plain ).Count );
            }
        }

        /// <summary>
        /// ASP.NET asks whether a path is a file before it matches a route, and throws where it cannot
        /// make a file name of it. One such link in the menu would keep everyone out of chat.
        /// </summary>
        [TestMethod]
        [DataRow( "/leaderboard.", true, DisplayName = "a dot at the end" )]
        [DataRow( "/leaderboard%22", true, DisplayName = "a quote" )]
        [DataRow( "/leaderboard%00", false, DisplayName = "a null" )]
        [DataRow( "/leaderboard%1F", false, DisplayName = "a control character" )]
        [DataRow( "/a%2F..%2F..%2Fb", false, DisplayName = "above the root" )]
        [DataRow( "/a%5C..%5Cb", false, DisplayName = "a folder up, with backslashes" )]
        public void APathThatIsNoFileName_NeverThrows( string address, bool isGiven )
        {
            var fileCheck = typeof( RouteCollection ).GetField( "_vpp", BindingFlags.Instance | BindingFlags.NonPublic );
            var before = fileCheck.GetValue( RouteTable.Routes );
            fileCheck.SetValue( RouteTable.Routes, new RefusingFiles() );

            try
            {
                using ( WithRoute( "page/{PageId}" ) )
                {
                    Assert.AreEqual( isGiven, ChatLinkAddress.Read( address, null ) != null );
                }
            }
            finally
            {
                fileCheck.SetValue( RouteTable.Routes, before );
            }
        }

        /// <summary>
        /// Refuses every path, as the web server's files do one they cannot name.
        /// </summary>
        private sealed class RefusingFiles : VirtualPathProvider
        {
            public override bool FileExists( string virtualPath )
            {
                throw new HttpException( $"Failed to map the path '{virtualPath}'." );
            }
        }

        private static void AssertLookups( int expected, Action read )
        {
            var count = 0;
            using ( new CountingCommands( text => count += text.Contains( "[PageShortLink]" ) ? 1 : 0 ) )
            {
                read();
            }

            Assert.AreEqual( expected, count, "queries for short links" );
        }

        /// <summary>
        /// Sees the text of every command Rock sends the database until it is disposed.
        /// </summary>
        private sealed class CountingCommands : DbCommandInterceptor, IDisposable
        {
            private readonly Action<string> _seen;

            public CountingCommands( Action<string> seen )
            {
                _seen = seen;
                DbInterception.Add( this );
            }

            public override void ReaderExecuting( DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext )
            {
                _seen( command.CommandText );
            }

            public void Dispose()
            {
                DbInterception.Remove( this );
            }
        }

        /// <summary>
        /// Has short links, each of a site of its own, until it is disposed.
        /// </summary>
        private static IDisposable WithShortLinks( params (string Token, string Url)[] links )
        {
            var sites = SiteCache.GetAllActiveSites().ToList();
            var added = links.Select( ( link, index ) => new PageShortLink { SiteId = sites[index].Id, Token = link.Token, Url = link.Url } ).ToList();
            using ( var rockContext = new RockContext() )
            {
                new PageShortLinkService( rockContext ).AddRange( added );
                rockContext.SaveChanges();
            }

            return new AddedShortLinks( added.Select( link => link.Id ).ToList() );
        }

        private sealed class AddedShortLinks : IDisposable
        {
            private readonly List<int> _ids;

            public AddedShortLinks( List<int> ids )
            {
                _ids = ids;
            }

            public void Dispose()
            {
                using ( var rockContext = new RockContext() )
                {
                    var shortLinks = new PageShortLinkService( rockContext );
                    shortLinks.DeleteRange( shortLinks.GetByIds( _ids ) );
                    rockContext.SaveChanges();
                }
            }
        }

        private static string OwnHost()
        {
            return SiteCache.GetAllActiveSites().SelectMany( site => site.SiteDomainNames ).First( domain => !domain.Contains( ":" ) );
        }

        /// <summary>
        /// Has Rock answer on a route until it is disposed, as it registers a page's routes on start.
        /// </summary>
        /// <param name="url">The route.</param>
        /// <param name="pageIds">The pages it opens, or none for the route that names its page.</param>
        internal static IDisposable WithRoute( string url, params int[] pageIds )
        {
            var registered = new RouteCollection();
            if ( pageIds.Length == 0 )
            {
                registered.Add( new Route( url, new RockRouteHandler() ) );
            }

            foreach ( var pageId in pageIds )
            {
                registered.AddPageRoute( url, new PageAndRouteId { PageId = pageId, RouteId = 0 } );
            }

            var route = registered.Single();
            RouteTable.Routes.Add( route );

            return new Registered( route );
        }

        private sealed class Registered : IDisposable
        {
            private readonly RouteBase _route;

            public Registered( RouteBase route )
            {
                _route = route;
            }

            public void Dispose()
            {
                RouteTable.Routes.Remove( _route );
            }
        }
    }
}
