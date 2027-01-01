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

using System;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Routing;

using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Configuration;
using Rock.Data;
using Rock.Data.Migrations;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks;

/// <summary>
/// Checks what chat's migrations leave: asleep on a new Rock and beside an organization's own page at
/// /chat, awake where chat already runs, and asleep again where an earlier preview left it awake.
/// </summary>
[TestClass]
public class ChatSiteTests : DatabaseTestsBase
{
    private const string AgentGuid = "9E243883-0814-4BD3-A37E-192010400469";
    private const string AgentAllowGuid = "62273140-6112-495B-AF6B-F8171809FE1C";
    private const string ChatRouteGuid = "F2268A12-159F-464D-BDEA-FE428101C887";
    private const string LoginRouteGuid = "2470CB0E-3D72-44B4-BEFE-A995B84AD175";
    private const string OwnPageGuid = "0E5A1C7B-5D0E-4D0B-9C0B-6E6A7B1F2A10";
    private const string OwnRouteGuid = "0E5A1C7B-5D0E-4D0B-9C0B-6E6A7B1F2A11";
    private const string TenantId = "11111111-1111-4111-8111-111111111111";

    private static readonly string Jobs = $"'{SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB}', '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}'";
    private static readonly string MenuPages = $"'{SystemGuid.Page.CHAT_REPORTS}', '{SystemGuid.Page.CHAT_BOTS}'";

    #region A new Rock

    [TestMethod]
    public void OnANewRockChatIsAsleep()
    {
        using var scene = new Scene();

        scene.AssertAsleep();
        Assert.AreEqual( 1, scene.Count( $@"[Site] s JOIN [Page] p ON p.[Id] = s.[DefaultPageId] JOIN [Page] l ON l.[Id] = s.[LoginPageId]
WHERE s.[Guid] = '{AddChatSite.SiteGuid}' AND s.[Theme] = 'RockChatFullWindow' AND p.[Guid] = '{AddChatSite.ChatPageGuid}' AND l.[Guid] = '{AddChatSite.LoginPageGuid}'" ) );
        Assert.AreEqual( 1, scene.Count( $"[Block] b JOIN [Page] p ON p.[Id] = b.[PageId] WHERE b.[Guid] = '{AddChatSite.ChatBlockGuid}' AND p.[Guid] = '{AddChatSite.ChatPageGuid}'" ) );

        var before = scene.Everything();
        scene.Correct();
        scene.Correct();
        Assert.AreEqual( before, scene.Everything(), "there is nothing to correct" );
    }

    /// <summary>
    /// The first text and the update of it were written with another word, so a new Rock kept the first.
    /// </summary>
    [TestMethod]
    public void OnANewRockTheAssistantLooksBeforeItAsksAndGivesTheLatestWord()
    {
        using var scene = new Scene();
        var instructions = scene.Instructions();

        StringAssert.StartsWith( instructions, "# Who you are" );
        StringAssert.Contains( instructions, "their own chat at their organization." );
        StringAssert.Contains( instructions, "# Look first" );
        StringAssert.Contains( instructions, "The latest word counts." );
    }

    [TestMethod]
    [DataRow( AddChatSite.ChatPageGuid, "/chat", DisplayName = "chat" )]
    [DataRow( AddChatLeaderboardPage.PageGuid, "/chat/leaderboard", DisplayName = "the leaderboard" )]
    public void AnonymousChatRequestReturnsThroughChatLogin( string pageGuid, string address )
    {
        using var context = new RockContext();
        var site = SiteCache.Get( new Guid( AddChatSite.SiteGuid ) );
        var page = PageCache.Get( new Guid( pageGuid ) );
        var login = PageCache.Get( site.LoginPageId.Value );
        Assert.IsFalse( PageCache.Get( site.DefaultPageId.Value ).IncludeAdminFooter );
        Assert.IsFalse( page.IsAuthorized( Authorization.VIEW, null ) );
        Assert.IsTrue( login.IsAuthorized( Authorization.VIEW, null ) );

        // Turning chat on gives the sign-in page its address, and ASP.NET registers it. The rest is
        // the redirect RockPage makes for a denied view.
        var service = new PageRouteService( context );
        var added = new PageRoute { PageId = login.Id, Route = "chat/login", IsGlobal = true };
        service.Add( added );
        context.SaveChanges();
        var routed = context.Set<Site>().Find( site.Id );
        routed.LoginPageRouteId = added.Id;
        context.SaveChanges();

        var registered = new RouteCollection();
        registered.AddPageRoute( added.Route, new PageAndRouteId { PageId = login.Id, RouteId = added.Id } );
        var route = registered.Single();
        var previous = HttpContext.Current;
        RouteTable.Routes.Add( route );
        try
        {
            HttpContext.Current = new HttpContext( new HttpRequest( "", "https://church.example" + address, "" ), new HttpResponse( new StringWriter() ) );
            var request = new RockRequestContext();
            request.SetPersonSession( null );
            request.PrepareRequestForPage( PageCache.Get( page.Id ) );
            var redirect = RockPageHelper.GetLoginPageUrl( request );
            StringAssert.StartsWith( redirect, "/chat/login?returnurl=" );
            var query = HttpUtility.ParseQueryString( redirect.Substring( redirect.IndexOf( '?' ) + 1 ) );
            Assert.AreEqual( address, HttpUtility.UrlDecode( query["returnurl"] ) );
        }
        finally
        {
            HttpContext.Current = previous;
            RouteTable.Routes.Remove( route );
            routed.LoginPageRouteId = null;
            context.SaveChanges();
            service.Delete( added );
            context.SaveChanges();
        }
    }

    [TestMethod]
    public void OnANewRockTheLeaderboardHasAPageOfChatsSiteAndNoAddress()
    {
        using var scene = new Scene();

        Assert.AreEqual( 1, scene.LeaderboardPages() );
        Assert.AreEqual( 0, scene.Count( $"[PageRoute] r JOIN [Page] p ON p.[Id] = r.[PageId] WHERE p.[Guid] = '{AddChatLeaderboardPage.PageGuid}'" ) );
    }

    [TestMethod]
    public void WhoMayViewTheLeaderboardFollowsChatsPage()
    {
        using var context = new RockContext();
        var chat = PageCache.Get( new Guid( AddChatSite.ChatPageGuid ) );
        var leaderboard = PageCache.Get( new Guid( AddChatLeaderboardPage.PageGuid ) );
        var person = new PersonService( context ).Queryable().First( p => !p.IsSystem );

        Assert.IsTrue( leaderboard.IsAuthorized( Authorization.VIEW, person ) );
        Assert.IsFalse( leaderboard.IsAuthorized( Authorization.VIEW, null ), "nobody signed in" );

        var rule = new Auth { EntityTypeId = EntityTypeCache.Get<Page>().Id, EntityId = chat.Id, Order = -1, Action = Authorization.VIEW, AllowOrDeny = "D", SpecialRole = SpecialRole.AllUsers };
        var rules = new AuthService( context );
        rules.Add( rule );
        context.SaveChanges();
        Authorization.Clear();
        try
        {
            Assert.IsFalse( leaderboard.IsAuthorized( Authorization.VIEW, person ), "whom staff shut out of chat's page" );
        }
        finally
        {
            rules.Delete( rule );
            context.SaveChanges();
            Authorization.Clear();
        }
    }

    #endregion A new Rock

    #region An update that brings the leaderboard

    [TestMethod]
    public void AChatSiteWithoutTheLeaderboardIsGivenItOnceAndWhatStaffChangedStays()
    {
        using var scene = new Scene();
        scene.RemoveLeaderboardPage();
        Assert.AreEqual( 0, scene.LeaderboardPages() );

        scene.AddLeaderboard();
        Assert.AreEqual( 1, scene.LeaderboardPages() );

        scene.Migration.Sql( $@"
UPDATE [Page] SET [PageTitle] = 'Kudos', [IncludeAdminFooter] = 0 WHERE [Guid] = '{AddChatLeaderboardPage.PageGuid}';
DELETE FROM [Block] WHERE [Guid] = '{AddChatLeaderboardPage.BlockGuid}';" );
        var changed = scene.LeaderboardPage();

        scene.AddLeaderboard();
        Assert.AreEqual( changed, scene.LeaderboardPage(), "a second run changes nothing" );
    }

    /// <summary>
    /// An organization may have taken chat's site apart. The page would then fail the whole update, or
    /// stand at a site's root, open to everyone.
    /// </summary>
    [TestMethod]
    [DataRow( "page", DisplayName = "chat's page is gone" )]
    [DataRow( "moved", DisplayName = "chat's page stands on another site, whose rules it would follow" )]
    [DataRow( "layout", DisplayName = "chat's layout is gone" )]
    [DataRow( "site", DisplayName = "chat's site is gone" )]
    [DataRow( "theme", DisplayName = "chat's site has another theme, which has no such layout" )]
    public void WhereWhatTheLeaderboardStandsOnIsMissingTheUpdateGoesOnAndAddsNothing( string missing )
    {
        using var scene = new Scene();
        scene.RemoveLeaderboardPage();
        scene.TakeApart( missing );
        var before = scene.PagesAndLayouts();

        scene.AddLeaderboard();
        scene.AddLeaderboard();

        Assert.AreEqual( before, scene.PagesAndLayouts() );
        Assert.AreEqual( 0, scene.Count( $"[Block] WHERE [Guid] = '{AddChatLeaderboardPage.BlockGuid}'" ) );
    }

    #endregion An update that brings the leaderboard

    #region An organization's own page at /chat

    [TestMethod]
    public void AnOrganizationsOwnPageAtChatIsNeverTouched()
    {
        using var scene = new Scene();
        scene.AddOwnPage( SystemGuid.Page.EXTERNAL_HOMEPAGE, null );
        scene.RemoveChatPage();
        var before = scene.OwnPage();

        new AddChatSite { Connection = scene.Migration.Connection, Transaction = scene.Migration.Transaction }.Up();
        scene.Correct();

        Assert.AreEqual( before, scene.OwnPage() );
        Assert.AreEqual( 1, scene.Count( "[PageRoute] WHERE [Route] = 'chat'" ) );
        Assert.AreEqual( 1, scene.Count( $"[Site] s JOIN [Page] p ON p.[Id] = s.[DefaultPageId] WHERE s.[Guid] = '{AddChatSite.SiteGuid}' AND p.[Guid] = '{AddChatSite.ChatPageGuid}'" ) );
        scene.AssertAsleep();
    }

    #endregion An organization's own page at /chat

    #region Where chat runs

    [TestMethod]
    [DataRow( false )]
    [DataRow( true )]
    public void WhereChatRunsItStaysAwakeWithEverySettingAsItWas( bool isPageAdopted )
    {
        using var scene = new Scene();
        scene.MakeEarlierShape();
        if ( isPageAdopted )
        {
            scene.AdoptOwnPage();
        }

        var chosenPage = isPageAdopted ? OwnPageGuid : AddChatSite.ChatPageGuid;
        scene.Store( $@"{{""MinimumAge"":13,""AreGifsEnabled"":true,""IsMissedEmailEnabled"":false,""ChatPageGuid"":""{chosenPage.ToLowerInvariant()}"",""TenantId"":""{TenantId}"",
""PrivateKey"":""it's encrypted"",""SyncBackoffUntil"":""2026-12-20T01:02:03.4567+00:00"",""SomethingNewer"":""kept""}}" );

        scene.Correct();
        var once = scene.Everything() + scene.Stored();
        scene.Correct();
        Assert.AreEqual( once, scene.Everything() + scene.Stored(), "a second run changes nothing" );

        Assert.AreEqual( 2, scene.Count( $"[ServiceJob] WHERE [IsActive] = 1 AND [Guid] IN ({Jobs})" ) );
        Assert.AreEqual( 2, scene.Count( $"[Page] WHERE [DisplayInNavWhen] = {( int ) DisplayInNavWhen.WhenAllowed} AND [Guid] IN ({MenuPages})" ) );
        Assert.AreEqual( 1, scene.Count( $"[Auth] WHERE [Guid] = '{AgentAllowGuid}'" ) );
        Assert.AreEqual( 1, scene.Count( $@"[Site] s JOIN [Page] p ON p.[Id] = s.[DefaultPageId] JOIN [PageRoute] r ON r.[PageId] = p.[Id] AND r.[Id] = s.[DefaultPageRouteId]
WHERE s.[Theme] = 'RockChatFullWindow' AND p.[Guid] = '{AddChatSite.ChatPageGuid}' AND r.[Guid] = '{ChatRouteGuid}' AND r.[Route] = 'chat'" ), "the address people know leads to the page chat ships" );
        Assert.AreEqual( 1, scene.Count( $"[Theme] WHERE [Guid] = '{AddChatSite.ThemeGuid}' AND [Name] = 'RockChatFullWindow' AND [RootPath] = '/Themes/RockChatFullWindow'" ) );
        Assert.AreEqual( 0, scene.Count( $"[Page] WHERE [Guid] = '{OwnPageGuid}'" ) );

        var json = scene.Stored();
        StringAssert.Contains( json, "2026-12-20T01:02:03.4567+00:00", "a stored time is not written anew" );
        StringAssert.Contains( json, "\"SomethingNewer\":\"kept\"" );
        StringAssert.Contains( json, "it's encrypted" );
        var settings = json.FromJsonOrThrow<ChatPlatformConfiguration>();
        Assert.IsTrue( settings.IsWanted && settings.IsDoorOpen );
        Assert.AreEqual( 13, settings.MinimumAge );
        Assert.IsTrue( settings.AreGifsEnabled );
        Assert.IsFalse( settings.IsMissedEmailEnabled );
        Assert.AreEqual( new Guid( AddChatSite.ChatPageGuid ), settings.ChatPageGuid );
        CollectionAssert.IsSubsetOf( new[] { "AreChatProfilesVisible", "IsOpenDirectMessagingAllowed", "AreLinkPreviewsEnabled", "IsAiConnectionAllowed", "IsDesktopTestAppAllowed" },
            JObject.Parse( json ).Properties().Select( p => p.Name ).ToList(), "a setting with none stored is written down" );

        CollectionAssert.AreEquivalent( new[]
        {
            SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, SystemGuid.Page.CHAT_REPORTS, SystemGuid.Page.CHAT_BOTS,
            AddChatSite.ChatPageGuid, AddChatSite.LoginPageGuid, ChatRouteGuid, LoginRouteGuid, AgentGuid
        }.Select( g => new Guid( g ) ).ToList(), settings.WokenObjectGuids );
    }

    [TestMethod]
    public void WhereNoSwitchWasStoredMissedMessageEmailsStayOnAndTheAgeStaysUnset()
    {
        using var scene = new Scene();
        scene.MakeEarlierShape();
        scene.Store( $@"{{""TenantId"":""{TenantId}""}}" );

        scene.Correct();

        var settings = scene.Stored().FromJsonOrThrow<ChatPlatformConfiguration>();
        Assert.IsTrue( settings.IsMissedEmailEnabled );
        Assert.IsNull( settings.MinimumAge );
        Assert.IsFalse( scene.Stored().Contains( "MinimumAge" ), "no age was ever chosen, and that is kept" );
    }

    [TestMethod]
    public void WhatStaffStoppedOrRewordedStaysSo()
    {
        using var scene = new Scene();
        scene.MakeEarlierShape();
        scene.Store( $@"{{""TenantId"":""{TenantId}""}}" );
        scene.Migration.Sql( $@"
UPDATE [ServiceJob] SET [IsActive] = 0, [Description] = 'Ours, for this church' WHERE [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}';
UPDATE [Page] SET [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never} WHERE [Guid] = '{SystemGuid.Page.CHAT_BOTS}';" );

        scene.Correct();

        Assert.AreEqual( 1, scene.Count( $"[ServiceJob] WHERE [IsActive] = 0 AND [Description] = 'Ours, for this church' AND [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}'" ) );
        Assert.AreEqual( 1, scene.Count( $"[ServiceJob] WHERE [Description] LIKE 'Sends this organization''s people%' AND [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB}'" ) );
        Assert.AreEqual( 1, scene.Count( $"[Page] WHERE [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never} AND [Guid] = '{SystemGuid.Page.CHAT_BOTS}'" ) );
        CollectionAssert.IsSubsetOf( new[] { new Guid( SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB ), new Guid( SystemGuid.Page.CHAT_BOTS ) },
            scene.Stored().FromJsonOrThrow<ChatPlatformConfiguration>().WokenObjectGuids, "so neither is brought back later" );
    }

    [TestMethod]
    public void WhereChatRanBeforeItHadASiteTheSiteIsLeftToBeWoken()
    {
        using var scene = new Scene();
        scene.WakeJobsAndMenus();
        scene.Store( $@"{{""TenantId"":""{TenantId}""}}" );

        scene.Correct();

        CollectionAssert.AreEquivalent( new[] { SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, SystemGuid.Page.CHAT_REPORTS, SystemGuid.Page.CHAT_BOTS }
            .Select( g => new Guid( g ) ).ToList(), scene.Stored().FromJsonOrThrow<ChatPlatformConfiguration>().WokenObjectGuids );
    }

    [TestMethod]
    public void WhereTheSettingsCannotBeReadNothingIsStopped()
    {
        using var scene = new Scene();
        scene.MakeEarlierShape();
        scene.Store( "{ not json" );

        scene.Correct();

        Assert.AreEqual( 2, scene.Count( $"[ServiceJob] WHERE [IsActive] = 1 AND [Guid] IN ({Jobs})" ) );
        Assert.AreEqual( 1, scene.Count( "[PageRoute] WHERE [Route] = 'chat'" ) );
        Assert.AreEqual( "{ not json", scene.Stored() );
    }

    /// <summary>
    /// The update makes, asleep, whatever an earlier preview had not made yet. Those are the rows as
    /// this database has them, and only what was there before is given its earlier shape.
    /// </summary>
    [TestMethod]
    [DataRow( 1, DisplayName = "only the sync" )]
    [DataRow( 2, DisplayName = "no reports or bots" )]
    [DataRow( 3, DisplayName = "no bots" )]
    public void WhatAnEarlierPreviewHadNotMadeYetIsLeftToBeWoken( int made )
    {
        var inOrder = new[] { SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, SystemGuid.Page.CHAT_REPORTS, SystemGuid.Page.CHAT_BOTS };
        using var scene = new Scene();
        scene.WakeJobsAndMenus( inOrder.Take( made ).ToArray() );
        scene.Store( $@"{{""TenantId"":""{TenantId}""}}" );

        scene.Correct();

        CollectionAssert.AreEquivalent( inOrder.Take( made ).Select( g => new Guid( g ) ).ToList(), scene.Stored().FromJsonOrThrow<ChatPlatformConfiguration>().WokenObjectGuids );
    }

    [TestMethod]
    public void AJobStaffStoppedBeforeThereWereReportsIsNotLeftToBeWoken()
    {
        using var scene = new Scene();
        scene.WakeJobsAndMenus( SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB );
        scene.Migration.Sql( $"UPDATE [ServiceJob] SET [IsActive] = 0 WHERE [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}';" );
        scene.Store( $@"{{""TenantId"":""{TenantId}""}}" );

        scene.Correct();

        CollectionAssert.AreEquivalent( new[] { SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB }
            .Select( g => new Guid( g ) ).ToList(), scene.Stored().FromJsonOrThrow<ChatPlatformConfiguration>().WokenObjectGuids );
    }

    [TestMethod]
    public void WhatStaffStoppedOrHidBeforeChatHadASiteIsNotLeftToBeWoken()
    {
        using var scene = new Scene();
        scene.WakeJobsAndMenus( SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, SystemGuid.Page.CHAT_REPORTS );
        scene.Migration.Sql( $@"
UPDATE [ServiceJob] SET [IsActive] = 0 WHERE [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}';
UPDATE [Page] SET [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never}, [ModifiedDateTime] = GETDATE() WHERE [Guid] = '{SystemGuid.Page.CHAT_REPORTS}';
UPDATE [AIAgent] SET [Instructions] = 'Ours', [ModifiedDateTime] = GETDATE() WHERE [Guid] = '{AgentGuid}';" );
        scene.Store( $@"{{""TenantId"":""{TenantId}""}}" );

        scene.Correct();

        CollectionAssert.AreEquivalent( new[] { SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB, SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB, SystemGuid.Page.CHAT_REPORTS, AgentGuid }
            .Select( g => new Guid( g ) ).ToList(), scene.Stored().FromJsonOrThrow<ChatPlatformConfiguration>().WokenObjectGuids );
    }

    #endregion Where chat runs

    #region What the update may not start

    private const string SettingsBeforeTheSwitch = "{\"MinimumAge\":13,\"TenantId\":\"" + TenantId + "\",\"PrivateKey\":\"it's encrypted\",\"SyncBackoffUntil\":\"2026-12-20T01:02:03.4567+00:00\",\"SomethingNewer\":\"kept\"";

    [TestMethod]
    [DataRow( "", ",\"IsMissedEmailEnabled\":false", DisplayName = "never chosen" )]
    [DataRow( ",\"IsMissedEmailEnabled\":true", ",\"IsMissedEmailEnabled\":false", DisplayName = "on, which may only be the default an earlier update wrote down" )]
    [DataRow( ",\"isMissedEmailEnabled\":true", ",\"isMissedEmailEnabled\":false", DisplayName = "on, in the case Rock reads just as well" )]
    [DataRow( ",\"IsMissedEmailEnabled\":false", ",\"IsMissedEmailEnabled\":false", DisplayName = "off" )]
    public void MissedMessageEmailsAreOffAfterTheUpdateAndNoOtherSettingChanges( string stored, string expected )
    {
        using var scene = new Scene();
        scene.Store( SettingsBeforeTheSwitch + stored + "}" );
        var before = scene.Everything();

        scene.TurnMissedEmailsOff();
        Assert.AreEqual( SettingsBeforeTheSwitch + expected + "}", scene.Stored() );
        Assert.AreEqual( before, scene.Everything() );

        scene.TurnMissedEmailsOff();
        Assert.AreEqual( SettingsBeforeTheSwitch + expected + "}", scene.Stored(), "a second run changes nothing" );
    }

    [TestMethod]
    public void TheUpdateOfARockWhereChatRunsStartsNoEmails()
    {
        using var scene = new Scene();
        scene.MakeEarlierShape();
        scene.Store( $@"{{""TenantId"":""{TenantId}""}}" );

        scene.Correct();
        scene.TurnMissedEmailsOff();

        Assert.IsFalse( scene.Stored().FromJsonOrThrow<ChatPlatformConfiguration>().IsMissedEmailEnabled );
    }

    [TestMethod]
    [DataRow( null, DisplayName = "no settings" )]
    [DataRow( "{\"MinimumAge\":13,\"IsMissedEmailEnabled\":true}", DisplayName = "settings and no tenant" )]
    [DataRow( "{ not json", DisplayName = "settings that cannot be read" )]
    public void WhereChatIsNotKnownToBeSetUpNothingChanges( string stored )
    {
        using var scene = new Scene();
        scene.Store( stored );
        var before = scene.Everything();

        scene.TurnMissedEmailsOff();

        Assert.AreEqual( before, scene.Everything() );
        Assert.AreEqual( stored ?? string.Empty, scene.Stored() ?? string.Empty );
    }

    #endregion What the update may not start

    #region Where an earlier preview left it awake

    [TestMethod]
    [DataRow( null )]
    [DataRow( "{\"MinimumAge\":13}" )]
    public void WhereAnEarlierPreviewRanAndChatWasNeverSetUpItGoesToSleep( string stored )
    {
        using var scene = new Scene();
        var asleep = scene.Everything();
        scene.MakeEarlierShape();
        scene.Store( stored );
        Assert.AreEqual( 2, scene.Count( "[PageRoute] WHERE [Route] IN ( 'chat', 'chat/login' )" ) );

        scene.Correct();

        scene.AssertAsleep();
        Assert.AreEqual( asleep, scene.Everything(), "the same as a new Rock" );
        Assert.AreEqual( stored ?? string.Empty, scene.Stored() ?? string.Empty );
    }

    [TestMethod]
    public void AJobStaffGaveOtherWorkKeepsRunning()
    {
        using var scene = new Scene();
        scene.MakeEarlierShape();
        scene.Migration.Sql( $"UPDATE [ServiceJob] SET [Class] = 'Rock.Jobs.RockCleanup' WHERE [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}';" );
        scene.Store( null );

        scene.Correct();

        Assert.AreEqual( 1, scene.Count( $"[ServiceJob] WHERE [IsActive] = 1 AND [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}'" ), "it is not chat's any more" );
        Assert.AreEqual( 1, scene.Count( $"[ServiceJob] WHERE [IsActive] = 0 AND [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB}'" ) );
    }

    [TestMethod]
    public void APageAnEarlierPreviewPutChatOnKeepsItsAddressAndLosesOnlyWhatIsChats()
    {
        using var scene = new Scene();
        scene.MakeEarlierShape();
        scene.AdoptOwnPage();
        scene.Migration.Sql( $"UPDATE [Block] SET [Guid] = '{AddChatSite.ChatBlockGuid}' WHERE [PageId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '{OwnPageGuid}')" );
        scene.Store( null );

        scene.Correct();

        Assert.AreEqual( 1, scene.Count( $"[PageRoute] r JOIN [Page] p ON p.[Id] = r.[PageId] WHERE r.[Route] = 'chat' AND r.[Guid] = '{OwnRouteGuid}' AND p.[Guid] = '{OwnPageGuid}'" ) );
        Assert.AreEqual( 0, scene.Count( $"[Block] b JOIN [Page] p ON p.[Id] = b.[PageId] WHERE p.[Guid] = '{OwnPageGuid}'" ) );
        Assert.AreEqual( 1, scene.Count( $"[Block] b JOIN [Page] p ON p.[Id] = b.[PageId] WHERE p.[Guid] = '{AddChatSite.ChatPageGuid}'" ) );
        Assert.AreEqual( 1, scene.Count( $"[Site] s JOIN [Page] p ON p.[Id] = s.[DefaultPageId] WHERE s.[Guid] = '{AddChatSite.SiteGuid}' AND p.[Guid] = '{AddChatSite.ChatPageGuid}'" ) );
    }

    #endregion Where an earlier preview left it awake

    /// <summary>
    /// The migrated database in a transaction that is never kept.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private readonly SqlConnection _connection;
        private readonly SqlTransaction _transaction;

        public Scene()
        {
            var settings = new SqlConnectionStringBuilder( RockApp.Current.InitializationSettings.ConnectionString ) { TrustServerCertificate = true };
            _connection = new SqlConnection( settings.ConnectionString );
            _connection.Open();
            _transaction = _connection.BeginTransaction();
            Migration = new KeepChatAwakeWhereItRuns { Connection = _connection, Transaction = _transaction };
            Store( null );
        }

        public KeepChatAwakeWhereItRuns Migration { get; }

        public void Correct()
        {
            Migration.Up();
        }

        public void TurnMissedEmailsOff()
        {
            new TurnMissedChatEmailsOff { Connection = _connection, Transaction = _transaction }.Up();
        }

        public void AddLeaderboard()
        {
            new AddChatLeaderboardPage { Connection = _connection, Transaction = _transaction }.Up();
        }

        /// <summary>
        /// How many pages are as the update makes the leaderboard's: on chat's site, under chat's page,
        /// in no menu, with the block on it and no rule of its own.
        /// </summary>
        public int LeaderboardPages()
        {
            return Count( $@"[Page] p JOIN [Page] c ON c.[Id] = p.[ParentPageId] JOIN [Layout] l ON l.[Id] = p.[LayoutId] JOIN [Site] s ON s.[Id] = l.[SiteId] AND s.[Id] = p.[SiteId]
JOIN [Block] b ON b.[PageId] = p.[Id] AND b.[Zone] = 'Main' AND l.[FileName] = 'Page' JOIN [BlockType] t ON t.[Id] = b.[BlockTypeId]
WHERE p.[Guid] = '{AddChatLeaderboardPage.PageGuid}' AND c.[Guid] = '{AddChatSite.ChatPageGuid}' AND s.[Guid] = '{AddChatSite.SiteGuid}' AND t.[Guid] = '{AddChatLeaderboardPage.BlockTypeGuid}'
    AND p.[PageTitle] = 'Leaderboard' AND p.[AllowIndexing] = 0 AND p.[DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never}
    AND NOT EXISTS (SELECT 1 FROM [Auth] a WHERE a.[EntityId] = p.[Id] AND a.[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Page'))" );
        }

        public string LeaderboardPage()
        {
            return Rows( $"SELECT p.*, (SELECT * FROM [Block] b WHERE b.[PageId] = p.[Id] FOR JSON PATH) AS [Blocks] FROM [Page] p WHERE p.[Guid] = '{AddChatLeaderboardPage.PageGuid}'" );
        }

        public void RemoveLeaderboardPage()
        {
            Migration.Sql( $@"
DECLARE @PageId int = (SELECT [Id] FROM [Page] WHERE [Guid] = '{AddChatLeaderboardPage.PageGuid}');
DELETE FROM [Block] WHERE [PageId] = @PageId;
DELETE FROM [Page] WHERE [Id] = @PageId;
DELETE FROM [Layout] WHERE [Guid] = '{AddChatLeaderboardPage.LayoutGuid}';" );
        }

        /// <summary>
        /// Removes or moves one thing the leaderboard stands on, with what the database asks to go before it.
        /// </summary>
        public void TakeApart( string part )
        {
            var site = $"(SELECT [Id] FROM [Site] WHERE [Guid] = '{AddChatSite.SiteGuid}')";
            var elsewhere = $"(SELECT TOP 1 [Id] FROM [Layout] WHERE [SiteId] <> {site} ORDER BY [Id])";

            if ( part == "page" )
            {
                RemoveChatPage();
            }
            else if ( part == "theme" )
            {
                Migration.Sql( $"UPDATE [Site] SET [Theme] = 'Stark' WHERE [Id] = {site};" );
            }
            else if ( part == "layout" )
            {
                // Chat's page takes the site's other layout, so that it still stands on chat's site.
                Migration.Sql( $@"
DECLARE @LayoutId int = (SELECT [LayoutId] FROM [Page] WHERE [Guid] = '{AddChatSite.ChatPageGuid}');
UPDATE [Page] SET [LayoutId] = (SELECT [LayoutId] FROM [Page] WHERE [Guid] = '{AddChatSite.LoginPageGuid}') WHERE [LayoutId] = @LayoutId;
DELETE FROM [Layout] WHERE [Id] = @LayoutId;" );
            }
            else
            {
                // Chat's pages move to another site, and chat's own may then go.
                Migration.Sql( $@"
UPDATE [Page] SET [LayoutId] = {elsewhere}, [SiteId] = (SELECT [SiteId] FROM [Layout] WHERE [Id] = {elsewhere}) WHERE [LayoutId] IN (SELECT [Id] FROM [Layout] WHERE [SiteId] = {site});
IF '{part}' = 'site'
BEGIN
    DELETE FROM [Layout] WHERE [SiteId] = {site};
    DELETE FROM [Site] WHERE [Id] = {site};
END" );
            }
        }

        public string PagesAndLayouts()
        {
            return Rows( "SELECT [Guid], [ParentPageId], [LayoutId] FROM [Page] ORDER BY [Id]" ) + Rows( "SELECT [Guid], [SiteId], [FileName] FROM [Layout] ORDER BY [Id]" );
        }

        public string Instructions()
        {
            return ( string ) Migration.SqlScalar( $"SELECT [Instructions] FROM [AIAgent] WHERE [Guid] = '{AgentGuid}'" );
        }

        public int Count( string from )
        {
            return ( int ) Migration.SqlScalar( "SELECT COUNT(*) FROM " + from );
        }

        public void Store( string json )
        {
            Migration.RockMigrationHelper.UpdateSystemSetting( SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION, json ?? string.Empty );
        }

        public string Stored()
        {
            return Migration.SqlScalar( $"SELECT [DefaultValue] FROM [Attribute] WHERE [EntityTypeId] IS NULL AND [Key] = '{SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION}'" ) as string;
        }

        /// <summary>
        /// Everything of chat's a person or staff could see change, as one text.
        /// </summary>
        public string Everything()
        {
            return string.Join( Environment.NewLine,
                Rows( $"SELECT [Guid], [IsActive], [Description] FROM [ServiceJob] WHERE [Guid] IN ({Jobs}) ORDER BY [Guid]" ),
                Rows( $"SELECT [Guid], [DisplayInNavWhen], [Description] FROM [Page] WHERE [Guid] IN ({MenuPages}) ORDER BY [Guid]" ),
                Rows( $"SELECT p.[Guid], p.[LayoutId], p.[ParentPageId], b.[Guid] AS [Block] FROM [Page] p LEFT JOIN [Block] b ON b.[PageId] = p.[Id] WHERE p.[SiteId] = (SELECT [Id] FROM [Site] WHERE [Guid] = '{AddChatSite.SiteGuid}') ORDER BY p.[Guid]" ),
                Rows( $"SELECT [Theme], [DefaultPageId], [DefaultPageRouteId], [LoginPageId], [LoginPageRouteId] FROM [Site] WHERE [Guid] = '{AddChatSite.SiteGuid}'" ),
                Rows( "SELECT [Guid], [PageId], [Route], [IsGlobal] FROM [PageRoute] WHERE [Route] LIKE 'chat%' ORDER BY [Guid]" ),
                Rows( "SELECT [Name], [RootPath], [Guid] FROM [Theme] WHERE [Name] IN ( 'Chat', 'RockChatFullWindow' ) ORDER BY [Guid]" ),
                Rows( $"SELECT a.[Guid], a.[Order], a.[AllowOrDeny], a.[SpecialRole] FROM [Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.AIAgent') WHERE g.[Guid] = '{AgentGuid}' ORDER BY a.[Order]" ),
                Rows( $"SELECT [Instructions] FROM [AIAgent] WHERE [Guid] = '{AgentGuid}'" ) );
        }

        public string OwnPage()
        {
            return Rows( $@"SELECT p.*, (SELECT * FROM [PageRoute] r WHERE r.[PageId] = p.[Id] FOR JSON PATH) AS [Routes], (SELECT * FROM [Block] b WHERE b.[PageId] = p.[Id] FOR JSON PATH) AS [Blocks]
FROM [Page] p WHERE p.[Guid] = '{OwnPageGuid}'" );
        }

        private string Rows( string select )
        {
            return Migration.SqlScalar( $"SELECT CAST( ( {select} FOR JSON PATH, INCLUDE_NULL_VALUES ) AS NVARCHAR(MAX) )" ) as string;
        }

        public void AssertAsleep()
        {
            Assert.AreEqual( 0, Count( $"[ServiceJob] WHERE [IsActive] = 1 AND [Guid] IN ({Jobs})" ), "no job runs" );
            Assert.AreEqual( 2, Count( $"[Page] WHERE [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never} AND [Guid] IN ({MenuPages})" ), "no menu shows chat" );
            Assert.AreEqual( 0, Count( $"[PageRoute] r JOIN [Page] p ON p.[Id] = r.[PageId] WHERE p.[Guid] IN ('{AddChatSite.ChatPageGuid}', '{AddChatSite.LoginPageGuid}')" ), "no address leads to chat" );
            Assert.AreEqual( 0, Count( $"[Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.AIAgent') WHERE g.[Guid] = '{AgentGuid}' AND a.[AllowOrDeny] = 'A'" ), "nobody may open the assistant" );
            Assert.AreEqual( 1, Count( $"[Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.AIAgent') WHERE g.[Guid] = '{AgentGuid}' AND a.[AllowOrDeny] = 'D'" ) );
        }

        /// <summary>
        /// Gives the jobs and menu pages the shape the earlier previews made them in, or only those named.
        /// </summary>
        public void WakeJobsAndMenus( params string[] guids )
        {
            var only = guids.Any() ? "'" + string.Join( "', '", guids ) + "'" : $"{Jobs}, {MenuPages}";

            Migration.Sql( $@"
UPDATE [ServiceJob] SET [IsActive] = 1, [Description] = REPLACE( [Description], 'this organization', 'this church' ) WHERE [Guid] IN ({Jobs}) AND [Guid] IN ({only});
UPDATE [Page] SET [DisplayInNavWhen] = {( int ) DisplayInNavWhen.WhenAllowed} WHERE [Guid] IN ({MenuPages}) AND [Guid] IN ({only});
UPDATE [Page] SET [Description] = REPLACE( [Description], 'The organization''s', 'The church''s' ) WHERE [Guid] = '{SystemGuid.Page.CHAT_BOTS}' AND [Guid] IN ({only});" );
        }

        /// <summary>
        /// What the earlier previews' migrations left on a Rock with no page of its own at /chat.
        /// </summary>
        public void MakeEarlierShape()
        {
            WakeJobsAndMenus();
            Migration.Sql( $@"
UPDATE [Theme] SET [Name] = 'Chat', [RootPath] = '/Themes/Chat' WHERE [Guid] = '{AddChatSite.ThemeGuid}';
UPDATE [AIAgent] SET [Instructions] = REPLACE( [Instructions], 'at their organization.', 'at their church.' ) WHERE [Guid] = '{AgentGuid}';" );
            Migration.RockMigrationHelper.AddSecurityAuthForAIAgent( AgentGuid, 0, Authorization.VIEW, true, null, ( int ) SpecialRole.AllAuthenticatedUsers, AgentAllowGuid );
            Migration.RockMigrationHelper.AddOrUpdatePageRoute( AddChatSite.ChatPageGuid, "chat", ChatRouteGuid );
            Migration.RockMigrationHelper.AddOrUpdatePageRoute( AddChatSite.LoginPageGuid, "chat/login", LoginRouteGuid );
            Migration.Sql( $@"
UPDATE [PageRoute] SET [IsGlobal] = 1 WHERE [Guid] IN ('{ChatRouteGuid}', '{LoginRouteGuid}');
UPDATE [Site] SET [Theme] = 'Chat', [DefaultPageRouteId] = (SELECT [Id] FROM [PageRoute] WHERE [Guid] = '{ChatRouteGuid}'),
    [LoginPageRouteId] = (SELECT [Id] FROM [PageRoute] WHERE [Guid] = '{LoginRouteGuid}') WHERE [Guid] = '{AddChatSite.SiteGuid}';" );
        }

        /// <summary>
        /// An organization's page with the address /chat, on the layout of another page.
        /// </summary>
        public void AddOwnPage( string layoutOfPageGuid, string blockTypeGuid )
        {
            var layout = Migration.SqlScalar( $"SELECT l.[Guid] FROM [Layout] l JOIN [Page] p ON p.[LayoutId] = l.[Id] WHERE p.[Guid] = '{layoutOfPageGuid}'" ).ToString();
            Migration.RockMigrationHelper.AddPage( true, null, layout, "Talk with us", "Ours", OwnPageGuid );
            Migration.Sql( $"INSERT INTO [PageRoute] ([IsSystem], [PageId], [Route], [Guid], [IsGlobal]) VALUES (0, (SELECT [Id] FROM [Page] WHERE [Guid] = '{OwnPageGuid}'), 'chat', '{OwnRouteGuid}', 0);" );

            if ( blockTypeGuid != null )
            {
                Migration.RockMigrationHelper.AddBlock( true, OwnPageGuid, "", blockTypeGuid, "Chat", "Main", "", "", 0, Guid.NewGuid().ToString() );
            }
        }

        /// <summary>
        /// The earlier shape where chat already had a page: that one is the site's, and chat's own was never made.
        /// </summary>
        public void AdoptOwnPage()
        {
            Migration.Sql( $"UPDATE [Site] SET [DefaultPageRouteId] = NULL WHERE [Guid] = '{AddChatSite.SiteGuid}'; DELETE FROM [PageRoute] WHERE [Guid] = '{ChatRouteGuid}';" );
            AddOwnPage( AddChatSite.ChatPageGuid, AddChatSite.ChatBlockTypeGuid );
            RemoveChatPage();
            Migration.Sql( $@"
UPDATE [PageRoute] SET [IsGlobal] = 1 WHERE [Guid] = '{OwnRouteGuid}';
UPDATE [Site] SET [DefaultPageId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '{OwnPageGuid}'),
    [DefaultPageRouteId] = (SELECT [Id] FROM [PageRoute] WHERE [Guid] = '{OwnRouteGuid}') WHERE [Guid] = '{AddChatSite.SiteGuid}';" );
        }

        public void RemoveChatPage()
        {
            Migration.Sql( $@"
DECLARE @PageId int = (SELECT [Id] FROM [Page] WHERE [Guid] = '{AddChatSite.ChatPageGuid}');
UPDATE [Site] SET [DefaultPageId] = NULL WHERE [DefaultPageId] = @PageId;
UPDATE [Page] SET [ParentPageId] = NULL WHERE [ParentPageId] = @PageId;
DELETE FROM [Auth] WHERE [EntityId] = @PageId AND [EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Page');
DELETE FROM [Block] WHERE [PageId] = @PageId;
DELETE FROM [Page] WHERE [Id] = @PageId;" );
        }

        public void Dispose()
        {
            _transaction.Dispose();
            _connection.Dispose();
        }
    }
}
