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
using System.Web.Routing;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Data;
using Rock.Enums.Cms;
using Rock.Jobs;
using Rock.Model;
using Rock.Security;
using Rock.SystemKey;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Shipped
{
    /// <summary>
    /// Everything chat ships, walked by its Guid: asleep nothing shows or runs, awake all of it does,
    /// and what staff changed stays changed.
    /// </summary>
    [TestClass]
    public class ChatShippedObjectsTests : DatabaseTestsBase
    {
        private const string ConfigurationPageGuid = "03FA9A18-545E-4158-AEA8-2C78AE582C50";
        private const string ConfigurationBlockTypeGuid = "D5BE6AAE-70A2-4021-93F7-DD66A09B08CB";

        private static readonly Guid SyncJob = SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB.AsGuid();
        private static readonly Guid EventsJob = SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid();
        private static readonly Guid Reports = SystemGuid.Page.CHAT_REPORTS.AsGuid();
        private static readonly Guid Bots = SystemGuid.Page.CHAT_BOTS.AsGuid();
        private static readonly Guid ConfigurationPage = ConfigurationPageGuid.AsGuid();

        /// <summary>
        /// What staff choose in a list: Chat's four block types, two workflow actions, the assistant and its skill.
        /// </summary>
        private static readonly Guid[] Choices = new[]
        {
            "079E31A8-F2EF-4A1B-A0F7-23AA0E28CF90", "17958D8F-340F-4C60-9B34-A87CE33CE6A6", "9C2742D3-6C2C-4F29-9253-8DB9F17A6A74", "9BC2C1FC-2CF0-49F3-ADB7-348ACD528A71",
            "776E2094-DC16-4F93-94BE-572FF12260D8", "DFFDB2B7-FF3C-487B-9CAF-7D57E7FADC44",
            ChatAiAccess.AppAgentGuid, "9F4B6927-F441-416C-974A-DD5B490EEC19"
        }.Select( g => new Guid( g ) ).ToArray();

        #region Every shipped object

        [TestMethod]
        public void AsleepNothingShowsOrRunsAndAwakeAllOfItDoes()
        {
            InATransaction( scene =>
            {
                scene.AssertAsleep();

                scene.TurnOn();
                scene.AssertAwake( "chat", "chat/login" );

                scene.TurnOff();
                scene.AssertAsleep( areAddressesKept: true );

                scene.TurnOn();
                scene.AssertAwake( "chat", "chat/login" );
            } );
        }

        [TestMethod]
        public void RepeatingAnyOfItChangesNothing()
        {
            InATransaction( scene =>
            {
                scene.TurnOn();
                var awake = scene.Everything();
                ChatShippedObjects.Wake( scene.Context );
                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( awake, scene.Everything() );

                scene.TurnOff();
                var asleep = scene.Everything();
                ChatShippedObjects.Sleep( scene.Context );
                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( asleep, scene.Everything() );

                scene.TurnOn();
                Assert.AreEqual( awake, scene.Everything() );
            } );
        }

        [TestMethod]
        public void WhatStaffChangedStaysChanged()
        {
            InATransaction( scene =>
            {
                scene.TurnOn();

                scene.Job( SyncJob ).CronExpression = "0 0 3 * * ?";
                scene.Job( EventsJob ).IsActive = false;
                scene.Page( Reports ).DisplayInNavWhen = DisplayInNavWhen.Always;
                scene.Page( Bots ).DisplayInNavWhen = DisplayInNavWhen.Never;
                scene.Page( ConfigurationPage ).DisplayInNavWhen = DisplayInNavWhen.Never;
                scene.OnlyStaffMayUseTheAssistant();
                scene.Context.SaveChanges();
                var changed = scene.Everything();

                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( changed, scene.Everything(), "at the next start" );

                scene.TurnOff();
                scene.AssertAsleep( areAddressesKept: true );
                scene.TurnOn();
                Assert.AreEqual( changed, scene.Everything(), "after a pause" );
            } );
        }

        [TestMethod]
        public void AnAddressStaffTookAwayOrRenamedIsNotGivenAgain()
        {
            InATransaction( scene =>
            {
                scene.TurnOn();
                scene.Context.Database.ExecuteSqlCommand( "UPDATE [Site] SET [DefaultPageRouteId] = NULL, [LoginPageRouteId] = NULL WHERE [Guid] = @p0", ChatAddress.SiteGuid );
                scene.Context.Database.ExecuteSqlCommand( "DELETE FROM [PageRoute] WHERE [Guid] IN ( @p0, @p1 )", ChatAddress.ChatRouteGuid, ChatAddress.LoginRouteGuid );

                ChatShippedObjects.Reconcile( scene.Context );

                Assert.AreEqual( "", scene.Routes() );
            } );
        }

        [TestMethod]
        public void AJobStaffDeletedStaysDeleted()
        {
            InATransaction( scene =>
            {
                scene.TurnOn();
                scene.Context.Database.ExecuteSqlCommand( "DELETE FROM [ServiceJob] WHERE [Guid] = @p0", EventsJob );

                ChatShippedObjects.Reconcile( scene.Context );

                Assert.AreEqual( 0, scene.Count( "[ServiceJob] WHERE [Guid] = @p0", EventsJob ) );
            } );
        }

        [TestMethod]
        public void WhatAnUpdateAddedIsWokenAtTheNextStartOnlyWhereChatIsOn()
        {
            InATransaction( scene =>
            {
                scene.TurnOn();
                scene.Page( Bots ).DisplayInNavWhen = DisplayInNavWhen.Never;
                scene.Context.SaveChanges();
                ChatPlatformConfigurationService.Change( scene.Context, stored => stored.WokenObjectGuids.Remove( Bots ) );

                ChatPlatformConfigurationService.Change( scene.Context, stored => stored.IsWanted = false );
                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( DisplayInNavWhen.Never, scene.Page( Bots ).DisplayInNavWhen, "chat is off" );

                ChatPlatformConfigurationService.Change( scene.Context, stored => stored.IsWanted = true );
                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( DisplayInNavWhen.WhenAllowed, scene.Page( Bots ).DisplayInNavWhen, "chat is on" );
            } );
        }

        #endregion Every shipped object

        #region Without Rock Chat

        [TestMethod]
        public void ChatConfigurationIsInTheMenuOnlyOfAnOrganizationThatHasAChat()
        {
            InATransaction( scene =>
            {
                var shown = scene.Page( ConfigurationPage ).DisplayInNavWhen;
                Assert.AreNotEqual( DisplayInNavWhen.Never, shown, "Rock ships it in the menu" );

                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( DisplayInNavWhen.Never, scene.Page( ConfigurationPage ).DisplayInNavWhen, "no chat" );
                Assert.AreEqual( ChatState.NotSetUp, ChatPlatformConfigurationService.ReadSaved( scene.Context ).State );

                scene.StoreStreamsKeys( "key" );
                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( shown, scene.Page( ConfigurationPage ).DisplayInNavWhen, "Stream" );
                scene.AssertAsleep( isConfigurationShown: true );
            } );
        }

        [TestMethod]
        public void StaffWhoShowOrHideChatConfigurationThemselvesKeepIt()
        {
            InATransaction( scene =>
            {
                ChatShippedObjects.Reconcile( scene.Context );
                scene.Page( ConfigurationPage ).DisplayInNavWhen = DisplayInNavWhen.Always;
                scene.Context.SaveChanges();

                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( DisplayInNavWhen.Always, scene.Page( ConfigurationPage ).DisplayInNavWhen );
            } );
        }

        [TestMethod]
        public void SettingsThatCannotBeReadStopAndHideNothing()
        {
            InATransaction( scene =>
            {
                scene.TurnOn();
                scene.Context.Database.ExecuteSqlCommand( "UPDATE [Attribute] SET [DefaultValue] = '{ not json' WHERE [EntityTypeId] IS NULL AND [Key] = @p0", SystemSetting.CHAT_PLATFORM_CONFIGURATION );
                var before = scene.Everything();

                Assert.ThrowsExactly<InvalidOperationException>( () => ChatShippedObjects.Reconcile( scene.Context ) );

                Assert.AreEqual( before, scene.Everything() );
            } );
        }

        #endregion Without Rock Chat

        #region Addresses

        [TestMethod]
        [DataRow( "chat", false, "a page" )]
        [DataRow( "Chat/Login", false, "a page at the sign-in address alone" )]
        [DataRow( "chat/{Topic}", false, "a page that answers to any word after chat" )]
        [DataRow( "chat", true, "a short link" )]
        public void BothAddressesAreTakenOrNeither( string route, bool isShortLink, string holder )
        {
            InATransaction( scene =>
            {
                var held = scene.Hold( route, isShortLink );

                Assert.AreEqual( held.ToString(), scene.HolderOf( route.Replace( "{Topic}", "login" ) )?.Value, holder );
                scene.TurnOn();

                scene.AssertAwake( "rock-chat", "rock-chat/login" );
                Assert.AreEqual( isShortLink ? 0 : 1, scene.Count( "[PageRoute] WHERE [Route] = @p0", route ), "the other page keeps its address" );
            } );
        }

        [TestMethod]
        [DataRow( "chat/{Topic}/{Id}" )]
        [DataRow( "{Slug}" )]
        [DataRow( "chatter" )]
        [DataRow( "our/chat" )]
        public void AnAddressThatOnlyLooksAlikeIsNoHolder( string route )
        {
            InATransaction( scene =>
            {
                scene.Hold( route, false );
                scene.TurnOn();
                scene.AssertAwake( "chat", "chat/login" );
            } );
        }

        [TestMethod]
        public void WhereEveryAddressIsTakenChatHasNoneAndAsksAgainAtTheNextStart()
        {
            InATransaction( scene =>
            {
                scene.Hold( "chat", false );
                scene.Hold( "rock-chat/login", false );

                scene.TurnOn();
                Assert.AreEqual( "", scene.Routes() );
                Assert.AreEqual( true, scene.Job( SyncJob ).IsActive, "chat runs all the same" );

                scene.Context.Database.ExecuteSqlCommand( "DELETE FROM [PageRoute] WHERE [Route] = 'rock-chat/login'" );
                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( "rock-chat, rock-chat/login", scene.Routes() );
            } );
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void EnablingChatWakesItAndItsAddressesAnswerWithoutARestart()
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                ChatPlatformConfigurationService.SavePlatformCredentials( new ConnectedServicesChatEntry
                {
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test",
                    PrivateKey = "made-up"
                } );

                using ( var context = new RockContext() )
                {
                    new Scene( context ).AssertAwake( "chat", "chat/login" );
                }

                var answered = RouteTable.Routes.OfType<Route>().Where( r => r.DataTokens?.ContainsKey( "PageRoutes" ) == true ).Select( r => r.Url ).ToList();
                CollectionAssert.IsSubsetOf( new[] { "chat", "chat/login" }, answered );

                var page = ChatAddress.Page( ChatPlatformConfigurationService.Read(), out var isGone );
                Assert.AreEqual( ChatAddress.ChatPageGuid.AsGuid(), page.Guid, "with no page chosen it is the one chat ships" );
                Assert.IsFalse( isGone );
                Assert.AreEqual( "/chat", ChatAddress.Url( new ChatLink { Page = page } ) );

                ChatAddress.Page( new ChatPlatformConfiguration { ChatPageGuid = Guid.NewGuid() }, out isGone );
                Assert.IsTrue( isGone, "a chosen page that was deleted is told apart" );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void EnablingThatFailsWakesNothing()
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, "{\"ApiKey\":\"key\"}" );

                Assert.ThrowsExactly<InvalidOperationException>( () => ChatPlatformConfigurationService.SavePlatformCredentials( new ConnectedServicesChatEntry
                {
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test",
                    PrivateKey = "made-up"
                } ) );

                using ( var context = new RockContext() )
                {
                    new Scene( context ).AssertAsleep( isConfigurationShown: true );
                }
            }
        }

        #endregion Addresses

        #region Chat People

        [TestMethod]
        public void WakingMendsTheGroupThatNotesWhoOpenedChat()
        {
            InATransaction( scene =>
            {
                var type = SystemGuid.GroupType.GROUPTYPE_APPLICATION_GROUP;
                scene.Context.Database.ExecuteSqlCommand( "UPDATE [GroupType] SET [DefaultGroupRoleId] = NULL WHERE [Guid] = @p0; DELETE FROM [Group] WHERE [Guid] = @p1", type, SystemGuid.Group.GROUP_CHAT_PEOPLE );

                scene.TurnOn();

                Assert.AreEqual( 1, scene.Count( "[Group] g JOIN [GroupType] t ON t.[Id] = g.[GroupTypeId] JOIN [GroupTypeRole] r ON r.[Id] = t.[DefaultGroupRoleId] AND r.[GroupTypeId] = t.[Id] WHERE g.[Guid] = @p0 AND g.[IsChatEnabledOverride] = 0", SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid() ) );
            } );
        }

        [TestMethod]
        public void ANewGroupTypeShowsItsMemberList()
        {
            Assert.IsTrue( new GroupType().CanViewMembers );
        }

        #endregion Chat People

        #region The assistant's old answers

        [TestMethod]
        [IsolatedTestDatabase]
        public void TheAssistantsOldAnswersAreDeletedThoughChatIsAsleep()
        {
            using ( var context = new RockContext() )
            {
                var agent = new AIAgentService( context ).Get( ChatAssistantSessionHelper.AgentGuid.AsGuid() );
                if ( agent == null )
                {
                    agent = new AIAgent { Name = "Assistant", Guid = ChatAssistantSessionHelper.AgentGuid.AsGuid() };
                    new AIAgentService( context ).Add( agent );
                    context.SaveChanges();
                }

                var person = new PersonService( context ).Queryable().Select( p => p.Aliases.FirstOrDefault().Id ).First();
                foreach ( var hours in new[] { 25, 2 } )
                {
                    new AIAgentSessionService( context ).Add( new AIAgentSession { AIAgentId = agent.Id, PersonAliasId = person, StartDateTime = RockDateTime.Now.AddHours( -hours ), LastMessageDateTime = RockDateTime.Now } );
                }

                context.SaveChanges();

                new RockCleanup().Execute( new RockCleanup.RockCleanupActionArgs { EnabledTaskKeys = new List<string> { RockCleanup.JobTaskKey.ChatAssistantSessionCleanup } } );

                Assert.AreEqual( 1, new AIAgentSessionService( context ).Queryable().Count( s => s.AIAgentId == agent.Id ) );
            }
        }

        #endregion The assistant's old answers

        #region Support

        /// <summary>
        /// Runs on the migrated database, and keeps nothing.
        /// </summary>
        private static void InATransaction( Action<Scene> test )
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            using ( var context = new RockContext() )
            {
                context.WrapTransactionIf( () =>
                {
                    test( new Scene( context ) );
                    return false;
                } );
            }

            RockCache.ClearAllCachedItems( false );
        }

        private sealed class Scene
        {
            public Scene( RockContext context )
            {
                Context = context;
            }

            public RockContext Context { get; }

            public void TurnOn()
            {
                ChatPlatformConfigurationService.Change( Context, stored =>
                {
                    stored.TenantId = stored.TenantId ?? Guid.NewGuid();
                    stored.ProjectUrl = "https://example.supabase.co";
                    stored.PublishableKey = "sb_publishable_test";
                    stored.PrivateKey = "made-up";
                    stored.DatabaseIdentity = "LIVE-SQL/Rock";
                    stored.IsWanted = true;
                    stored.IsDoorOpen = true;
                } );
                ChatShippedObjects.Wake( Context );
            }

            public void TurnOff()
            {
                ChatPlatformConfigurationService.Change( Context, stored =>
                {
                    stored.IsWanted = false;
                    stored.IsDoorOpen = false;
                } );
                ChatShippedObjects.Sleep( Context );
            }

            public ServiceJob Job( Guid guid )
            {
                return new ServiceJobService( Context ).Get( guid );
            }

            public Page Page( Guid guid )
            {
                return new PageService( Context ).Get( guid );
            }

            public int Count( string from, params object[] values )
            {
                return Context.Database.SqlQuery<int>( "SELECT COUNT(*) FROM " + from, values ).Single();
            }

            public string Routes()
            {
                return Text( "SELECT STRING_AGG( r.[Route], ', ' ) WITHIN GROUP ( ORDER BY r.[Route] ) FROM [PageRoute] r JOIN [Page] p ON p.[Id] = r.[PageId] WHERE p.[Guid] IN ( @p0, @p1 )", ChatAddress.ChatPageGuid, ChatAddress.LoginPageGuid );
            }

            public string Everything()
            {
                return string.Join( Environment.NewLine,
                    Text( "SELECT CAST( ( SELECT [Guid], [IsActive], [CronExpression] FROM [ServiceJob] WHERE [Guid] IN ( @p0, @p1 ) ORDER BY [Guid] FOR JSON PATH ) AS NVARCHAR(MAX) )", SyncJob, EventsJob ),
                    Text( "SELECT CAST( ( SELECT [Guid], [DisplayInNavWhen] FROM [Page] WHERE [Guid] IN ( @p0, @p1, @p2 ) ORDER BY [Guid] FOR JSON PATH ) AS NVARCHAR(MAX) )", Reports, Bots, ConfigurationPage ),
                    Text( "SELECT CAST( ( SELECT a.[Guid], a.[Order], a.[AllowOrDeny], a.[SpecialRole], a.[GroupId] FROM [Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = @p0 WHERE g.[Guid] = @p1 ORDER BY a.[Order], a.[Guid] FOR JSON PATH ) AS NVARCHAR(MAX) )", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid ),
                    Text( "SELECT CAST( ( SELECT [DefaultPageRouteId], [LoginPageRouteId] FROM [Site] WHERE [Guid] = @p0 FOR JSON PATH ) AS NVARCHAR(MAX) )", ChatAddress.SiteGuid ),
                    Routes() );
            }

            public void AssertAsleep( bool areAddressesKept = false, bool? isConfigurationShown = null )
            {
                Assert.AreEqual( 0, Count( "[ServiceJob] WHERE [IsActive] = 1 AND [Guid] IN ( @p0, @p1 )", SyncJob, EventsJob ), "no job runs" );
                Assert.AreEqual( 0, Count( "[Page] WHERE [DisplayInNavWhen] <> 2 AND [Guid] IN ( @p0, @p1 )", Reports, Bots ), "no menu shows chat" );
                Assert.IsFalse( MayOpenTheAssistant(), "nobody opens the assistant" );
                Assert.AreEqual( areAddressesKept ? "chat, chat/login" : "", Routes() );

                if ( isConfigurationShown.HasValue || areAddressesKept )
                {
                    Assert.AreEqual( isConfigurationShown == true, Page( ConfigurationPage ).DisplayInNavWhen != DisplayInNavWhen.Never, "Chat Configuration" );
                }

                AssertOffered( false );
            }

            public void AssertAwake( string chat, string login )
            {
                Assert.AreEqual( 2, Count( "[ServiceJob] WHERE [IsActive] = 1 AND [Guid] IN ( @p0, @p1 )", SyncJob, EventsJob ), "the jobs run" );
                Assert.AreEqual( 3, Count( "[Page] WHERE [DisplayInNavWhen] = 0 AND [Guid] IN ( @p0, @p1, @p2 )", Reports, Bots, ConfigurationPage ), "the menu shows chat" );
                Assert.IsTrue( MayOpenTheAssistant(), "everybody signed in opens the assistant" );
                Assert.AreEqual( chat + ", " + login, Routes() );
                Assert.AreEqual( 1, Count( @"[Site] s JOIN [PageRoute] c ON c.[Id] = s.[DefaultPageRouteId] AND c.[PageId] = s.[DefaultPageId] AND c.[IsGlobal] = 1
JOIN [PageRoute] l ON l.[Id] = s.[LoginPageRouteId] AND l.[PageId] = s.[LoginPageId] AND l.[IsGlobal] = 1 WHERE s.[Guid] = @p0 AND c.[Route] = @p1 AND l.[Route] = @p2", ChatAddress.SiteGuid, chat, login ), "chat's site leads there" );
                AssertOffered( true );
            }

            /// <summary>
            /// What the lists ask reads the cached settings, which a transaction not yet committed does
            /// not reach, so they are given the saved ones.
            /// </summary>
            private void AssertOffered( bool isOffered )
            {
                var saved = new AttributeService( Context ).GetSystemSettingValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );
                var configuration = saved.FromJsonOrNull<ChatPlatformConfiguration>() ?? new ChatPlatformConfiguration();
                Assert.AreEqual( isOffered, configuration.IsAwake, "the lists offer chat" );
            }

            /// <summary>
            /// The first rule that speaks of everybody signed in decides.
            /// </summary>
            private bool MayOpenTheAssistant()
            {
                return Text( @"SELECT TOP 1 a.[AllowOrDeny] FROM [Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = @p0
WHERE g.[Guid] = @p1 AND a.[Action] = 'View' AND a.[SpecialRole] IN ( 1, 2 ) ORDER BY a.[Order]", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid ) == "A";
            }

            public void OnlyStaffMayUseTheAssistant()
            {
                Context.Database.ExecuteSqlCommand( @"UPDATE a SET [SpecialRole] = 0, [GroupId] = ( SELECT [Id] FROM [Group] WHERE [Guid] = @p2 )
FROM [Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = @p0 WHERE g.[Guid] = @p1 AND a.[AllowOrDeny] = 'A'", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid, SystemGuid.Group.GROUP_STAFF_MEMBERS );
            }

            public void StoreStreamsKeys( string key )
            {
                SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, $"{{\"ApiKey\":\"{key}\"}}", Guid.NewGuid(), Context, Context.LockSystemSetting( SystemSetting.CHAT_CONFIGURATION ) );
                Context.SaveChanges();
            }

            /// <summary>
            /// Gives an address to somebody else.
            /// </summary>
            /// <returns>The holder's Guid.</returns>
            public Guid Hold( string route, bool isShortLink )
            {
                var home = Page( SystemGuid.Page.EXTERNAL_HOMEPAGE.AsGuid() );

                if ( isShortLink )
                {
                    var link = new PageShortLink { SiteId = home.Layout.SiteId, Token = route, Url = "https://example.org/talk" };
                    new PageShortLinkService( Context ).Add( link );
                    Context.SaveChanges();
                    return link.Guid;
                }

                new PageRouteService( Context ).Add( new PageRoute { PageId = home.Id, Route = route } );
                Context.SaveChanges();
                return home.Guid;
            }

            public ViewModels.Utility.ListItemBag HolderOf( string route )
            {
                return ChatAddress.HolderOf( route, Context );
            }

            private string Text( string sql, params object[] values )
            {
                return Context.Database.SqlQuery<string>( sql, values ).SingleOrDefault() ?? string.Empty;
            }
        }

        #endregion Support
    }
}
