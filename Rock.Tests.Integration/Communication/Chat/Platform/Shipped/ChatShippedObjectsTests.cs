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
using System.Threading.Tasks;
using System.Web.Routing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent;
using Rock.Blocks;
using Rock.Blocks.AI;
using Rock.Blocks.Core;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Cms;
using Rock.Extension;
using Rock.Jobs;
using Rock.Model;
using Rock.Rest.Controllers;
using Rock.Rest.v2;
using Rock.Security;
using Rock.SystemKey;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.AI.AIAgentDetail;
using Rock.ViewModels.Blocks.Core.McpServerList;
using Rock.ViewModels.Core.Grid;
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Workflow;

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

        /// <summary>
        /// Rock emails a job's failure only to an address on the job, and nobody thinks of typing one in.
        /// </summary>
        [TestMethod]
        [DataRow( null, "first@example.org" )]
        [DataRow( "ours@example.org", "ours@example.org" )]
        public void AChatAdministratorIsEmailedWhenTheSyncFailsUnlessStaffChoseWhom( string before, string expected )
        {
            InATransaction( scene =>
            {
                scene.Job( SyncJob ).NotificationEmails = before;
                scene.MakeOnlyChatAdministrators( null, "first@example.org", "second@example.org" );

                scene.TurnOn();
                Assert.AreEqual( expected, scene.Job( SyncJob ).NotificationEmails );
                Assert.AreEqual( JobNotificationStatus.Error, scene.Job( SyncJob ).NotificationStatus );
                Assert.IsTrue( scene.Job( EventsJob ).NotificationEmails.IsNullOrWhiteSpace(), "it runs every minute, and would email as often" );

                scene.Job( SyncJob ).NotificationEmails = string.Empty;
                scene.Context.SaveChanges();
                ChatShippedObjects.Reconcile( scene.Context );
                scene.TurnOff();
                scene.TurnOn();
                Assert.AreEqual( string.Empty, scene.Job( SyncJob ).NotificationEmails, "taken away by staff it stays away" );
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
        [DataRow( true, DisplayName = "closed to everybody while chat was on" )]
        [DataRow( false, DisplayName = "opened to staff before chat was first turned on" )]
        public void WhoStaffLetIntoTheAssistantIsLeftToThem( bool isClosed )
        {
            InATransaction( scene =>
            {
                if ( isClosed )
                {
                    scene.TurnOn();
                    scene.Context.Database.ExecuteSqlCommand( "DELETE a FROM [Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = @p0 WHERE g.[Guid] = @p1 AND a.[AllowOrDeny] = 'A'", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid );
                    ChatShippedObjects.Reconcile( scene.Context );
                }
                else
                {
                    scene.Context.Database.ExecuteSqlCommand( @"INSERT INTO [Auth] ( [EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny], [SpecialRole], [GroupId], [Guid] )
SELECT @p0, a.[Id], -5, 'View', 'A', 0, g.[Id], NEWID() FROM [AIAgent] a, [Group] g WHERE a.[Guid] = @p1 AND g.[Guid] = @p2", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid, SystemGuid.Group.GROUP_STAFF_MEMBERS );
                    scene.TurnOn();
                }

                Assert.IsFalse( scene.MayOpenTheAssistant(), "not everybody signed in" );
            } );
        }

        [TestMethod]
        public void WhomStaffShutOutOfTheAssistantBeforeChatWasTurnedOnStaysOut()
        {
            InATransaction( scene =>
            {
                scene.Context.Database.ExecuteSqlCommand( @"INSERT INTO [Auth] ( [EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny], [SpecialRole], [GroupId], [Guid] )
SELECT @p0, a.[Id], 0, 'View', 'D', 0, g.[Id], NEWID() FROM [AIAgent] a, [Group] g WHERE a.[Guid] = @p1 AND g.[Guid] = @p2", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid, SystemGuid.Group.GROUP_STAFF_MEMBERS );

                scene.TurnOn();

                Assert.AreEqual( 0, scene.Count( "[Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = @p0 WHERE g.[Guid] = @p1 AND a.[AllowOrDeny] = 'A'", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid ), "chat puts no rule in front of theirs" );
                Assert.IsFalse( scene.MayOpenTheAssistant() );
            } );
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void ChatTurnedOffWhileAnotherServerStartsIsNotWokenAgain()
        {
            using ( ChatSyncProjectionFixture.KeepRouteTable() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            using ( var context = new RockContext() )
            {
                var scene = new Scene( context );
                scene.TurnOn();

                Task start = null;
                context.WrapTransaction( () =>
                {
                    scene.TurnOff();
                    start = Task.Run( () => ChatShippedObjects.Reconcile() );
                    Assert.IsFalse( start.Wait( TimeSpan.FromSeconds( 2 ) ), "the starting server did not wait" );
                } );

                Assert.IsTrue( start.Wait( TimeSpan.FromSeconds( 30 ) ), "the starting server never got its turn" );
                new Scene( new RockContext() ).AssertAsleep( areAddressesKept: true );
            }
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
        public void TheLeaderboardHasAnAddressOnceChatIsOnAndKeepsIt()
        {
            InATransaction( scene =>
            {
                Assert.AreEqual( "", scene.LeaderboardRoutes() );

                scene.TurnOn();
                Assert.AreEqual( "chat/leaderboard", scene.LeaderboardRoutes() );
                Assert.AreEqual( 1, scene.Count( "[PageRoute] WHERE [Guid] = @p0 AND [IsGlobal] = 1", ChatAddress.LeaderboardRouteGuid ), "it answers on every domain" );

                scene.TurnOff();
                Assert.AreEqual( "chat/leaderboard", scene.LeaderboardRoutes() );

                Assert.IsNull( scene.ChangeAddress( "community" ) );
                Assert.AreEqual( "chat/leaderboard", scene.LeaderboardRoutes(), "links that staff saved go on working" );
            } );
        }

        [TestMethod]
        public void WhereChatIsOnAlreadyTheLeaderboardsAddressComesAtTheNextStartAndOnlyOnce()
        {
            InATransaction( scene =>
            {
                scene.TurnOn();
                scene.Context.Database.ExecuteSqlCommand( "DELETE FROM [PageRoute] WHERE [Guid] = @p0", ChatAddress.LeaderboardRouteGuid );
                ChatPlatformConfigurationService.Change( scene.Context, stored => stored.WokenObjectGuids.Remove( ChatAddress.LeaderboardRouteGuid.AsGuid() ) );

                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( "chat/leaderboard", scene.LeaderboardRoutes() );

                scene.Context.Database.ExecuteSqlCommand( "DELETE FROM [PageRoute] WHERE [Guid] = @p0", ChatAddress.LeaderboardRouteGuid );
                ChatShippedObjects.Reconcile( scene.Context );
                Assert.AreEqual( "", scene.LeaderboardRoutes(), "staff took it away" );
            } );
        }

        [TestMethod]
        [DataRow( "chat/leaderboard", "rock-chat/leaderboard", DisplayName = "the same address" )]
        [DataRow( "chat/{Slug}", "rock-chat/leaderboard", DisplayName = "one that answers there" )]
        [DataRow( "leaderboard", "chat/leaderboard", DisplayName = "an organization's own /leaderboard" )]
        public void TheLeaderboardTakesNobodysAddress( string held, string expected )
        {
            InATransaction( scene =>
            {
                scene.Hold( held, false );

                scene.TurnOn();

                Assert.AreEqual( expected, scene.LeaderboardRoutes() );
                Assert.AreEqual( 1, scene.Count( "[PageRoute] WHERE [Route] = @p0", held ), "the other page keeps its address" );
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
        public void AJobStaffGaveOtherWorkIsNeitherStartedNorStopped()
        {
            InATransaction( scene =>
            {
                scene.Job( EventsJob ).Class = "Rock.Jobs.RockCleanup";
                scene.Context.SaveChanges();

                scene.TurnOn();
                Assert.AreEqual( false, scene.Job( EventsJob ).IsActive, "it is not chat's any more" );
                Assert.AreEqual( true, scene.Job( SyncJob ).IsActive );

                scene.Job( EventsJob ).IsActive = true;
                scene.Context.SaveChanges();
                scene.TurnOff();
                Assert.AreEqual( true, scene.Job( EventsJob ).IsActive );
            } );
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void AJobStaffGaveOtherWorkIsReportedAtTheNextStart()
        {
            using ( ChatSyncProjectionFixture.KeepRouteTable() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            using ( var context = new RockContext() )
            {
                var scene = new Scene( context );
                scene.Job( EventsJob ).Class = "Rock.Jobs.RockCleanup";
                context.SaveChanges();
                scene.TurnOn();

                ChatShippedObjects.Reconcile();

                var isReported = System.Threading.SpinWait.SpinUntil( () => scene.Count( "[ExceptionLog] WHERE [Description] LIKE '%chat%' + @p0 + '%'", EventsJob.ToString() ) > 0, TimeSpan.FromSeconds( 20 ) );
                Assert.IsTrue( isReported, "nobody was told that chat's job does something else" );
            }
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

        #region Rock's lists

        [TestMethod]
        [IsolatedTestDatabase]
        public void StaffFindWhatChatShipsInRocksListsOnlyWhileChatIsAwake()
        {
            using ( ChatSyncProjectionFixture.KeepRouteTable() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                var chats = new[]
                {
                    "Block: Communication > Chat > Chat", "Block: Communication > Chat > Chat Bots",
                    "Block: Communication > Chat > Chat Report Detail", "Block: Communication > Chat > Chat Reports",
                    "Action: Chat Platform Channel Message Send", "Action: Chat Platform Direct Message Send",
                    "Older action list: Chat Platform Channel Message Send", "Older action list: Chat Platform Direct Message Send",
                    "Agent: Rock Chat Assistant", "App agent: Rock Chat Assistant",
                    "Skill: Rock Chat Skill", "Skill for an agent: Rock Chat Skill"
                };
                var settings = "Block: Communication > Chat > Chat Configuration";

                var asleep = Offered();
                AssertSame( new string[0], chats.Append( settings ).Intersect( asleep ), "chat was never set up" );

                SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, "{\"ApiKey\":\"key\"}" );
                AssertSame( new[] { settings }, Offered().Except( asleep ), "Stream's settings are on the same block" );
                SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, string.Empty );

                using ( var context = new RockContext() )
                {
                    var scene = new Scene( context );

                    scene.TurnOn();
                    AssertSame( chats.Append( settings ), Offered().Except( asleep ), "chat is on, and nothing else changed" );

                    scene.TurnOff();
                    AssertSame( asleep, Offered(), "chat was turned off" );
                }
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void ChatsSkillIsGivenToNoAgentWhileChatIsAsleep()
        {
            using ( var context = new RockContext() )
            {
                var other = new AIAgent { Name = "Other", Description = "Another agent." };
                new AIAgentService( context ).Add( other );
                context.SaveChanges();

                var result = CreateBlock<AIAgentDetail>( context ).SaveSkill( other.IdKey, new AgentSkillBag { Guid = Guid.NewGuid(), SkillGuid = ChatShippedObjects.SkillGuid } );

                Assert.AreEqual( System.Net.HttpStatusCode.BadRequest, result.StatusCode );
                Assert.AreEqual( 0, new AIAgentSkillService( context ).Queryable().Count( s => s.AIAgentId == other.Id ) );
            }
        }

        private static void AssertSame( IEnumerable<string> expected, IEnumerable<string> found, string when )
        {
            var missing = string.Join( ", ", expected.Except( found ) );
            var extra = string.Join( ", ", found.Except( expected ) );

            Assert.IsTrue( missing.Length == 0 && extra.Length == 0, $"{when}. Missing: {missing}. Not expected: {extra}." );
        }

        /// <summary>
        /// The name of everything Rock's lists offer staff, each with the list it is in.
        /// </summary>
        private static List<string> Offered()
        {
            using ( var context = new RockContext() )
            {
                var category = ActionContainer.Instance.Categories.Single( c => c.Value == "Communications" ).Key;
                dynamic picker = new ControlsController().WorkflowActionTypePickerGetChildren( new WorkflowActionTypePickerGetChildrenOptionsBag { ParentId = category } );
                var actions = ( List<TreeItemBag> ) picker.Content;
                var skills = ( AIAgentDetailOptionsBag ) ( ( DetailBlockBox<AIAgentBag, AIAgentDetailOptionsBag> ) CreateBlock<AIAgentDetail>( context ).GetObsidianBlockInitialization() ).Options;
                var servers = ( ( InitializationBox ) CreateBlock<McpServerList>( context ).GetObsidianBlockInitialization() ).Items;

                return BlockTypeService.BlockTypesToDisplay( SiteType.Web, true ).Select( b => $"Block: {b.Category} > {b.Name}" )
                    .Concat( actions.Select( a => "Action: " + a.Text ) )
                    .Concat( new WorkflowActionTypesController().GetChildren( category.ToString() ).ToList().Select( a => "Older action list: " + a.Name ) )
                    .Concat( Rows( CreateBlock<AIAgentList>( context ).GetGridData() ).Select( n => "Agent: " + n ) )
                    .Concat( servers.Select( s => "App agent: " + s.Name ) )
                    .Concat( Rows( CreateBlock<AISkillList>( context ).GetGridData() ).Select( n => "Skill: " + n ) )
                    .Concat( skills.AvailableSkills.Select( s => "Skill for an agent: " + s.Text ) )
                    .ToList();
            }
        }

        private static IEnumerable<string> Rows( BlockActionResult result )
        {
            return ( ( GridDataBag ) result.Content ).Rows.Select( r => r["name"].ToString() );
        }

        /// <summary>
        /// Builds a block as a page request does, for a Rock administrator.
        /// </summary>
        private static TBlock CreateBlock<TBlock>( RockContext context )
            where TBlock : RockBlockType
        {
            var services = new ServiceCollection()
                .AddSingleton( RockApp.Current.GetRequiredService<IRockContextFactory>() )
                .AddSingleton( typeof( LightComponentLoader<> ), typeof( LightComponentLoader<> ) )
                .AddScoped<AgentSkillContainer>()
                .BuildServiceProvider();
            var blockTypeGuid = typeof( TBlock ).GetCustomAttribute<SystemGuid.BlockTypeGuidAttribute>().Guid;
            var administratorsGuid = SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();
            var block = BlockCache.Get( new BlockService( context ).Queryable().Where( b => b.PageId.HasValue ).OrderByDescending( b => b.BlockType.Guid == blockTypeGuid ).ThenBy( b => b.Id ).Select( b => b.Id ).First() );
            var administrator = new GroupMemberService( context ).Queryable().Where( m => m.Group.Guid == administratorsGuid ).OrderBy( m => m.Id ).Select( m => m.Person ).First();

            var built = ActivatorUtilities.CreateInstance<TBlock>( services );
            built.RockContext = context;
            built.RequestContext = ChatSyncProjectionFixture.RequestFor( administrator );
            built.BlockCache = block;
            built.PageCache = block.Page;

            return built;
        }

        #endregion Rock's lists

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

                scene.Store( SystemSetting.CHAT_CONFIGURATION, "{\"ApiKey\":\"key\"}" );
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
                scene.Store( SystemSetting.CHAT_PLATFORM_CONFIGURATION, "{ not json" );
                var before = scene.Everything();

                Assert.ThrowsExactly<InvalidOperationException>( () => ChatShippedObjects.Reconcile( scene.Context ) );

                Assert.AreEqual( before, scene.Everything() );
            } );
        }

        [TestMethod]
        public void SettingsRepairedAfterTheUpdateHaveChatOnAndEverythingAwake()
        {
            InATransaction( scene =>
            {
                scene.Store( SystemSetting.CHAT_PLATFORM_CONFIGURATION, new
                {
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test",
                    PrivateKey = Encryption.EncryptString( "made-up" ),
                    DatabaseIdentity = "LIVE-SQL/Rock"
                }.ToJson() );

                Assert.AreEqual( ChatState.On, ChatPlatformConfigurationService.ReadSaved( scene.Context ).State );
                ChatShippedObjects.Reconcile( scene.Context );
                scene.AssertAwake( "chat", "chat/login" );
            } );
        }

        #endregion Without Rock Chat

        #region Addresses

        [TestMethod]
        [DataRow( "chat", false, "a page" )]
        [DataRow( "Chat/Login", false, "a page at the sign-in address alone" )]
        [DataRow( "chat/{Topic}", false, "a page that answers to any word after chat" )]
        [DataRow( "ch{Rest}", false, "a page whose address has a variable inside a word" )]
        [DataRow( "ch{Rest}/login", false, "the same at the sign-in address alone" )]
        [DataRow( "chat", true, "a short link" )]
        public void BothAddressesAreTakenOrNeither( string route, bool isShortLink, string holder )
        {
            InATransaction( scene =>
            {
                var held = scene.Hold( route, isShortLink );

                Assert.AreEqual( held.ToString(), scene.HolderOf( route.Replace( "{Topic}", "login" ).Replace( "{Rest}", "at" ) )?.Value, holder );
                scene.TurnOn();

                scene.AssertAwake( "rock-chat", "rock-chat/login" );
                Assert.AreEqual( isShortLink ? 0 : 1, scene.Count( "[PageRoute] WHERE [Route] = @p0", route ), "the other page keeps its address" );
            } );
        }

        [TestMethod]
        [DataRow( "chat/{Topic}/{Id}" )]
        [DataRow( "{Slug}" )]
        [DataRow( "{Slug}/{Id}" )]
        [DataRow( "{Chat}" )]
        [DataRow( "{*Path}" )]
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
        public void ARouteWithAVariableKeepsTheSecondAddressToo()
        {
            InATransaction( scene =>
            {
                scene.Hold( "chat", false );
                scene.Hold( "rock-{Name}", false );

                scene.TurnOn();
                Assert.AreEqual( "", scene.Routes(), "the site answers there already, and chat's own route would come first" );
            } );
        }

        [TestMethod]
        public void ARouteThatBeginsWithAVariableHoldsTheAddressesItsFixedPartAnswers()
        {
            InATransaction( scene =>
            {
                var held = scene.Hold( "{Campus}/login", false );
                Assert.AreEqual( held.ToString(), scene.HolderOf( "chat/login" )?.Value );
                Assert.IsNull( scene.HolderOf( "chat" ) );

                scene.TurnOn();
                Assert.AreEqual( "", scene.Routes(), "it answers at both of the sign-in addresses chat asks for" );
            } );
        }

        [TestMethod]
        public void RoutesWithAVariableAreReadOnceForAllTheAddressesChatAsksFor()
        {
            InATransaction( scene =>
            {
                scene.Hold( "chat/login", false );
                scene.Hold( "rock-chat/login", false );

                using ( var reads = new VariableRouteReads() )
                {
                    Assert.IsNull( ChatAddress.Reserve( scene.Context ) );
                    Assert.AreEqual( 1, reads.Count );
                }
            } );
        }

        /// <summary>
        /// Counts what this thread reads of the routes with a variable.
        /// </summary>
        private sealed class VariableRouteReads : DbCommandInterceptor, IDisposable
        {
            private readonly int _threadId = System.Threading.Thread.CurrentThread.ManagedThreadId;

            public VariableRouteReads()
            {
                DbInterception.Add( this );
            }

            public int Count { get; private set; }

            public override void ReaderExecuting( DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext )
            {
                if ( System.Threading.Thread.CurrentThread.ManagedThreadId == _threadId && command.CommandText.Contains( "N'%{%'" ) )
                {
                    Count++;
                }
            }

            public void Dispose()
            {
                DbInterception.Remove( this );
            }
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
        public void ChatsAddressIsChangedAndItsSignInPageGoesAlong()
        {
            InATransaction( scene =>
            {
                scene.TurnOn();
                Assert.IsNull( scene.ChangeAddress( "talk" ) );
                scene.AssertAwake( "talk", "talk/login" );

                foreach ( var bad in new[] { "", "a b", "{page}", "chat?x=1", "api", "page/12", "Page" } )
                {
                    Assert.IsNotNull( scene.ChangeAddress( bad ), bad );
                }

                scene.Hold( "rooms/login", false );
                StringAssert.Contains( scene.ChangeAddress( "rooms" ), "/rooms/login", "the two move together or not at all" );
                scene.Hold( "hello", true );
                StringAssert.Contains( scene.ChangeAddress( "Hello" ), "short link" );
                scene.AssertAwake( "talk", "talk/login" );

                Assert.IsNull( scene.ChangeAddress( "Talk" ), "its own address in other letters" );
                new PageRouteService( scene.Context ).Get( ChatAddress.LoginRouteGuid.AsGuid() ).Route = "our-sign-in";
                scene.Context.SaveChanges();
                Assert.IsNotNull( scene.ChangeAddress( "our-sign-in" ), "chat's sign-in page is there" );
                Assert.IsNull( scene.ChangeAddress( "chat" ) );
                Assert.AreEqual( "chat, our-sign-in", scene.Routes(), "one that staff named themselves stays" );
            } );
        }

        [TestMethod]
        public void TheFirstAddressIsOfferedOnceItIsFreeAndAPageWithNoneIsGivenOne()
        {
            InATransaction( scene =>
            {
                scene.Hold( "chat", false );
                scene.TurnOn();
                Assert.AreEqual( "rock-chat, rock-chat/login", scene.Routes() );
                Assert.IsFalse( scene.IsFirstAddressFree() );

                scene.Context.Database.ExecuteSqlCommand( "DELETE FROM [PageRoute] WHERE [Route] = 'chat'" );
                Assert.IsTrue( scene.IsFirstAddressFree() );
                Assert.IsNull( scene.ChangeAddress( "chat" ) );
                scene.AssertAwake( "chat", "chat/login" );
                Assert.IsFalse( scene.IsFirstAddressFree(), "it has it" );
            } );

            InATransaction( scene =>
            {
                scene.TurnOn();
                scene.Context.Database.ExecuteSqlCommand( "UPDATE [Site] SET [DefaultPageRouteId] = NULL, [LoginPageRouteId] = NULL WHERE [Guid] = @p0", ChatAddress.SiteGuid );
                scene.Context.Database.ExecuteSqlCommand( "DELETE FROM [PageRoute] WHERE [Guid] IN ( @p0, @p1 )", ChatAddress.ChatRouteGuid, ChatAddress.LoginRouteGuid );

                Assert.IsNull( scene.ChangeAddress( "talk" ) );
                scene.AssertAwake( "talk", "talk/login" );
            } );
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void EnablingChatWakesItAndItsAddressesAnswerWithoutARestart()
        {
            using ( ChatSyncProjectionFixture.KeepRouteTable() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                ChatSyncProjectionFixture.Enable( new ConnectedServicesChatEntry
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

                GlobalAttributesCache.Get().SetValue( "PublicApplicationRoot", "https://rock.example.org/", true );
                var email = ChatPlatformEventHelper.ReadMissedEmailSwitch( new ChatPlatformConfiguration { IsMissedEmailEnabled = true } );
                Assert.AreEqual( ChatPlatformEventHelper.MissedEmailState.On, email.State );
                StringAssert.EndsWith( email.ChatPageUrl, "/chat", "an email leads to the page chat ships" );

                email = ChatPlatformEventHelper.ReadMissedEmailSwitch( new ChatPlatformConfiguration { IsMissedEmailEnabled = true, ChatPageGuid = Guid.NewGuid() } );
                StringAssert.EndsWith( email.ChatPageUrl, "/chat", "and does so again once a page chosen instead is deleted" );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void EnablingWhoseWakingFailsStoresNothing()
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            using ( var context = new RockContext() )
            {
                context.Database.ExecuteSqlCommand( "CREATE TRIGGER [NoAddress] ON [PageRoute] AFTER INSERT AS THROW 50000, 'No address today.', 1;" );

                try
                {
                    ChatSyncProjectionFixture.Enable( new ConnectedServicesChatEntry
                    {
                        TenantId = Guid.NewGuid(),
                        ProjectUrl = "https://example.supabase.co",
                        PublishableKey = "sb_publishable_test",
                        PrivateKey = "made-up"
                    } );
                    Assert.Fail( "enabling said nothing of the failure" );
                }
                catch ( Exception exception ) when ( !( exception is AssertFailedException ) )
                {
                    Assert.AreEqual( ChatState.NotSetUp, ChatPlatformConfigurationService.ReadSaved( context ).State );
                    new Scene( context ).AssertAsleep();
                }
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void EnablingThatFailsWakesNothing()
        {
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                SystemSettings.SetValue( SystemSetting.CHAT_CONFIGURATION, "{\"ApiKey\":\"key\"}" );

                Assert.ThrowsExactly<InvalidOperationException>( () => ChatSyncProjectionFixture.Enable( new ConnectedServicesChatEntry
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

            /// <summary>
            /// Makes one new person for each address the only active Chat Administrators, in that order.
            /// </summary>
            public void MakeOnlyChatAdministrators( params string[] emails )
            {
                var administrators = new GroupService( Context ).Get( SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid() );
                var roleId = new GroupTypeRoleService( Context ).Queryable().Where( r => r.GroupTypeId == administrators.GroupTypeId ).Select( r => r.Id ).First();
                var service = new GroupMemberService( Context );

                foreach ( var member in service.Queryable( true ).Where( m => m.GroupId == administrators.Id ).ToList() )
                {
                    member.GroupMemberStatus = GroupMemberStatus.Inactive;
                }

                foreach ( var email in emails )
                {
                    var person = new Person { FirstName = "Looks", LastName = "After chat", Email = email, IsEmailActive = true };
                    PersonService.SaveNewPerson( person, Context );
                    service.Add( new GroupMember { GroupId = administrators.Id, GroupTypeId = administrators.GroupTypeId, PersonId = person.Id, GroupRoleId = roleId, GroupMemberStatus = GroupMemberStatus.Active } );
                    Context.SaveChanges();
                }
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

            public string LeaderboardRoutes()
            {
                return Text( "SELECT STRING_AGG( r.[Route], ', ' ) FROM [PageRoute] r JOIN [Page] p ON p.[Id] = r.[PageId] WHERE p.[Guid] = @p0", ChatAddress.LeaderboardPageGuid );
            }

            public string ChangeAddress( string route )
            {
                return ChatAddress.Change( route, new ChatPlatformConfiguration(), Context );
            }

            public bool IsFirstAddressFree()
            {
                return ChatAddress.IsFirstChoiceFree( new ChatPlatformConfiguration(), Context );
            }

            public string Everything()
            {
                return string.Join( Environment.NewLine,
                    Text( "SELECT CAST( ( SELECT [Guid], [IsActive], [CronExpression] FROM [ServiceJob] WHERE [Guid] IN ( @p0, @p1 ) ORDER BY [Guid] FOR JSON PATH ) AS NVARCHAR(MAX) )", SyncJob, EventsJob ),
                    Text( "SELECT CAST( ( SELECT [Guid], [DisplayInNavWhen] FROM [Page] WHERE [Guid] IN ( @p0, @p1, @p2 ) ORDER BY [Guid] FOR JSON PATH ) AS NVARCHAR(MAX) )", Reports, Bots, ConfigurationPage ),
                    Text( "SELECT CAST( ( SELECT a.[Guid], a.[Order], a.[AllowOrDeny], a.[SpecialRole], a.[GroupId] FROM [Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = @p0 WHERE g.[Guid] = @p1 ORDER BY a.[Order], a.[Guid] FOR JSON PATH ) AS NVARCHAR(MAX) )", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid ),
                    Text( "SELECT CAST( ( SELECT [DefaultPageRouteId], [LoginPageRouteId] FROM [Site] WHERE [Guid] = @p0 FOR JSON PATH ) AS NVARCHAR(MAX) )", ChatAddress.SiteGuid ),
                    Routes(),
                    LeaderboardRoutes() );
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
            public bool MayOpenTheAssistant()
            {
                return Text( @"SELECT TOP 1 a.[AllowOrDeny] FROM [Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = @p0
WHERE g.[Guid] = @p1 AND a.[Action] = 'View' AND a.[SpecialRole] IN ( 1, 2 ) ORDER BY a.[Order]", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid ) == "A";
            }

            public void OnlyStaffMayUseTheAssistant()
            {
                Context.Database.ExecuteSqlCommand( @"UPDATE a SET [SpecialRole] = 0, [GroupId] = ( SELECT [Id] FROM [Group] WHERE [Guid] = @p2 )
FROM [Auth] a JOIN [AIAgent] g ON g.[Id] = a.[EntityId] AND a.[EntityTypeId] = @p0 WHERE g.[Guid] = @p1 AND a.[AllowOrDeny] = 'A'", EntityTypeCache.GetId<AIAgent>(), ChatAiAccess.AppAgentGuid, SystemGuid.Group.GROUP_STAFF_MEMBERS );
            }

            public void Store( string setting, string value )
            {
                SystemSettings.SetValue( setting, value, Guid.NewGuid(), Context, Context.LockSystemSetting( setting ) );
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
