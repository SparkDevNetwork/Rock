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

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.SystemKey;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Shipped
{
    /// <summary>
    /// The jobs, pages, addresses and assistant chat ships, which are made asleep by the update: whether
    /// they show and run. Each is known by its Guid and never by its address or type, so nothing of the
    /// organization's is ever touched.
    /// </summary>
    /// <remarks>
    /// An object is woken once. What staff then stopped, hid or closed stays so, because
    /// <see cref="ChatPlatformConfiguration.WokenObjectGuids"/> remembers that it was. Putting chat to
    /// sleep remembers what each was in <see cref="ChatPlatformConfiguration.StatesBeforeSleep"/>, and
    /// waking gives exactly that back. So all of this may run any number of times.
    /// </remarks>
    internal static class ChatShippedObjects
    {
        #region What chat ships

        /// <summary>
        /// The page of chat's settings. Older than Rock Chat: it holds Stream's settings where an
        /// organization uses Stream.
        /// </summary>
        internal const string ConfigurationPageGuid = "03FA9A18-545E-4158-AEA8-2C78AE582C50";

        private const string ConfigurationBlockTypeGuid = "D5BE6AAE-70A2-4021-93F7-DD66A09B08CB";

        /// <summary>
        /// The rule that lets everybody signed in open the assistant.
        /// </summary>
        private const string AssistantAllowGuid = "62273140-6112-495B-AF6B-F8171809FE1C";

        /// <summary>
        /// The rule behind all others that keeps everybody else out. Chat ships it, so it says nothing
        /// of what staff want.
        /// </summary>
        private const string AssistantClosedGuid = "F8352F86-65CC-4BA3-81BB-2B075CA49DD5";

        /// <summary>
        /// The rule in front of all others that closes the assistant while chat is asleep. The rules
        /// behind it, staff's own among them, wait untouched.
        /// </summary>
        private const string AssistantAsleepGuid = "B3C1A0D4-6E0F-4C0B-9C35-0F5E7B7C2D61";

        /// <summary>
        /// The jobs, each with the class it runs. Staff can give either another one, and it is then
        /// theirs and no longer chat's.
        /// </summary>
        private static readonly Dictionary<Guid, string> _jobs = new Dictionary<Guid, string>
        {
            [SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB.AsGuid()] = typeof( Jobs.ChatPlatformSync ).FullName,
            [SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid()] = typeof( Jobs.ChatPlatformEvents ).FullName
        };

        /// <summary>
        /// The pages in a menu. The others are reached from these or by address.
        /// </summary>
        private static readonly Guid[] _menuPages =
        {
            SystemGuid.Page.CHAT_REPORTS.AsGuid(),
            SystemGuid.Page.CHAT_BOTS.AsGuid()
        };

        private static readonly Guid _syncJob = SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB.AsGuid();

        private static readonly Guid _configurationPage = ConfigurationPageGuid.AsGuid();

        private static readonly Guid _assistant = ChatAiAccess.AppAgentGuid.AsGuid();

        /// <summary>
        /// What staff can choose in one of Rock's lists, and only while chat is awake.
        /// </summary>
        private static readonly HashSet<Guid> _choices = new HashSet<Guid>
        {
            // Block types: Chat, Chat Reports, Chat Report Detail and Chat Bots.
            ChatDesktopSignInHelper.ChatBlockTypeGuid.AsGuid(),
            new Guid( "17958D8F-340F-4C60-9B34-A87CE33CE6A6" ),
            new Guid( "9C2742D3-6C2C-4F29-9253-8DB9F17A6A74" ),
            new Guid( "9BC2C1FC-2CF0-49F3-ADB7-348ACD528A71" ),

            // Workflow actions: Chat Platform Channel Message Send and Chat Platform Direct Message Send.
            new Guid( "776E2094-DC16-4F93-94BE-572FF12260D8" ),
            new Guid( "DFFDB2B7-FF3C-487B-9CAF-7D57E7FADC44" ),

            // The assistant and its skill.
            _assistant,
            SkillGuid
        };

        /// <summary>
        /// The skill an AI agent uses chat with.
        /// </summary>
        internal static Guid SkillGuid => new Guid( "9F4B6927-F441-416C-974A-DD5B490EEC19" );

        #endregion What chat ships

        #region Waking and sleeping

        /// <summary>
        /// Shows and starts everything chat ships: what was put to sleep as it was before, and what was
        /// never shown here for the first time. Part of the caller's transaction where it has one.
        /// </summary>
        /// <param name="context">The context to save in. Anything else it holds unsaved is saved too.</param>
        internal static void Wake( RockContext context )
        {
            ChatPlatformConfigurationService.Change( context, stored =>
            {
                var woken = stored.WokenObjectGuids ?? new List<Guid>();
                var before = stored.StatesBeforeSleep ?? new Dictionary<Guid, int>();

                foreach ( var job in ShippedJobs( context ).Where( IsChatsOwn ) )
                {
                    if ( job.Guid == _syncJob && !woken.Contains( job.Guid ) && job.NotificationEmails.IsNullOrWhiteSpace() )
                    {
                        job.NotificationEmails = FirstAdministratorEmail( context );
                    }

                    if ( before.Remove( job.Guid ) || !woken.Contains( job.Guid ) )
                    {
                        job.IsActive = true;
                    }

                    Remember( woken, job.Guid );
                }

                foreach ( var page in MenuPages( context ) )
                {
                    if ( before.ContainsKey( page.Guid ) )
                    {
                        ShowAgain( page, before );
                    }
                    else if ( !woken.Contains( page.Guid ) && page.Guid != _configurationPage )
                    {
                        page.DisplayInNavWhen = DisplayInNavWhen.WhenAllowed;
                    }

                    Remember( woken, page.Guid );
                }

                OpenAssistant( context, woken );
                MendChatPeople( context );

                // Asked again at the next start where every address was taken.
                if ( !woken.Contains( ChatAddress.ChatRouteGuid.AsGuid() ) && ChatAddress.Reserve( context ) != null )
                {
                    Remember( woken, ChatAddress.ChatRouteGuid.AsGuid() );
                    Remember( woken, ChatAddress.LoginRouteGuid.AsGuid() );
                }

                if ( !woken.Contains( ChatAddress.LeaderboardRouteGuid.AsGuid() ) && ChatAddress.ReserveLeaderboard( context ) != null )
                {
                    Remember( woken, ChatAddress.LeaderboardRouteGuid.AsGuid() );
                }

                context.SaveChanges();

                stored.WokenObjectGuids = woken;
                stored.StatesBeforeSleep = before.Any() ? before : null;
            } );
        }

        /// <summary>
        /// Hides and stops everything chat ships, and remembers what each was. The addresses stay, so
        /// that nobody else's page takes the place of a link people have. Part of the caller's
        /// transaction where it has one.
        /// </summary>
        /// <param name="context">The context to save in. Anything else it holds unsaved is saved too.</param>
        internal static void Sleep( RockContext context )
        {
            ChatPlatformConfigurationService.Change( context, stored =>
            {
                var before = stored.StatesBeforeSleep ?? new Dictionary<Guid, int>();

                foreach ( var job in ShippedJobs( context ).Where( j => IsChatsOwn( j ) && j.IsActive == true && !before.ContainsKey( j.Guid ) ) )
                {
                    before[job.Guid] = 1;
                    job.IsActive = false;
                }

                foreach ( var page in MenuPages( context ).Where( p => p.Guid != _configurationPage || !ChatHelper.HasStoredKeys( context ) ) )
                {
                    Hide( page, before );
                }

                CloseAssistant( context );
                context.SaveChanges();

                stored.StatesBeforeSleep = before.Any() ? before : null;
            } );
        }

        /// <summary>
        /// Puts right what an update or an interrupted change left behind, at every start of Rock: what
        /// an update added is woken where chat is on, and chat's settings are in the menu only for an
        /// organization that has a chat. Never stops Rock from starting.
        /// </summary>
        internal static void Reconcile()
        {
            try
            {
                using ( var context = new RockContext() )
                {
                    Reconcile( context );
                }
            }
            catch ( Exception exception )
            {
                // Settings that cannot be read end here too: whether chat runs cannot be told, so
                // nothing is shown and nothing is stopped.
                ExceptionLogService.LogException( new Exception( "Chat could not check the pages and jobs it ships. It tries again at the next start.", exception ) );
            }
        }

        /// <inheritdoc cref="Reconcile()"/>
        /// <param name="context">The context to work in.</param>
        internal static void Reconcile( RockContext context )
        {
            context.WrapTransaction( () =>
            {
                // Held until this is done, so that chat turned off meanwhile on another server is not
                // woken again, and two servers starting at once do this one after the other.
                context.LockSystemSetting( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

                var configuration = ChatPlatformConfigurationService.ReadSaved( context );

                if ( configuration.State == ChatState.On || configuration.State == ChatState.Opening )
                {
                    Wake( context );
                    ReportMissing( context );
                }
                else if ( configuration.State == ChatState.NotSetUp )
                {
                    PlaceConfigurationPage( context, configuration );
                }
            } );
        }

        /// <summary>
        /// Shows chat's settings in the menu to an organization that uses Stream, and hides them from
        /// one that has no chat at all.
        /// </summary>
        private static void PlaceConfigurationPage( RockContext context, ChatPlatformConfiguration configuration )
        {
            var page = new PageService( context ).Get( _configurationPage );
            var isHiddenByUs = configuration.StatesBeforeSleep?.ContainsKey( _configurationPage ) == true;
            var isStreamUsed = ChatHelper.HasStoredKeys( context );

            // Asked first, since a Rock without chat starts far more often than anything changes here.
            if ( page == null || ( isStreamUsed ? !isHiddenByUs : isHiddenByUs || page.DisplayInNavWhen == DisplayInNavWhen.Never ) )
            {
                return;
            }

            ChatPlatformConfigurationService.Change( context, stored =>
            {
                var before = stored.StatesBeforeSleep ?? new Dictionary<Guid, int>();

                if ( isStreamUsed )
                {
                    ShowAgain( page, before );
                }
                else
                {
                    Hide( page, before );
                }

                context.SaveChanges();
                stored.StatesBeforeSleep = before.Any() ? before : null;
            } );
        }

        /// <summary>
        /// Says which of chat's own pages are gone. They are not made anew, since the rules for who may
        /// open them would be guessed at. A job staff deleted is their choice and is not named. One they
        /// gave other work is, since chat then goes without it and the list of jobs still shows it.
        /// </summary>
        private static void ReportMissing( RockContext context )
        {
            var pages = _menuPages.Concat( new[] { SystemGuid.Page.CHAT_REPORT_DETAIL.AsGuid(), SystemGuid.Page.CHAT_BAN.AsGuid(), ChatAddress.ChatPageGuid.AsGuid(), ChatAddress.LoginPageGuid.AsGuid(), ChatAddress.LeaderboardPageGuid.AsGuid() } ).ToList();
            var found = new PageService( context ).Queryable().Where( p => pages.Contains( p.Guid ) ).Select( p => p.Guid ).ToList();
            var missing = pages.Except( found ).ToList();

            if ( missing.Any() )
            {
                ExceptionLogService.LogException( new Exception( "Chat is on, and pages it ships are missing from this Rock: " + missing.AsDelimited( ", " ) + "." ) );
            }

            foreach ( var job in ShippedJobs( context ).Where( j => !IsChatsOwn( j ) ) )
            {
                ExceptionLogService.LogException( new Exception( $"Chat is on, and a job it ships, {job.Guid}, was set to run {job.Class} in place of {_jobs[job.Guid]}. Chat leaves that job alone and goes without it." ) );
            }
        }

        private static List<ServiceJob> ShippedJobs( RockContext context )
        {
            return new ServiceJobService( context ).Queryable().Where( j => _jobs.Keys.Contains( j.Guid ) ).ToList();
        }

        /// <summary>
        /// Who is emailed when the sync fails, which Rock does only for an address on the job. The sync
        /// speaks for the events job too, since that one would email every minute.
        /// </summary>
        /// <param name="context">The context to read in.</param>
        /// <returns>The address of the Chat Administrator there longest who has one, or null.</returns>
        private static string FirstAdministratorEmail( RockContext context )
        {
            var administrators = SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid();

            return new GroupMemberService( context ).Queryable()
                .Where( m => m.Group.Guid == administrators && m.GroupMemberStatus == GroupMemberStatus.Active
                    && m.Person.IsEmailActive && m.Person.Email != null && m.Person.Email != "" )
                .OrderBy( m => m.Id )
                .Select( m => m.Person.Email )
                .FirstOrDefault();
        }

        private static bool IsChatsOwn( ServiceJob job )
        {
            return job.Class == _jobs[job.Guid];
        }

        private static List<Page> MenuPages( RockContext context )
        {
            var guids = _menuPages.Append( _configurationPage ).ToList();

            return new PageService( context ).Queryable().Where( p => guids.Contains( p.Guid ) ).ToList();
        }

        private static void Hide( Page page, Dictionary<Guid, int> before )
        {
            if ( page.DisplayInNavWhen != DisplayInNavWhen.Never && !before.ContainsKey( page.Guid ) )
            {
                before[page.Guid] = ( int ) page.DisplayInNavWhen;
                page.DisplayInNavWhen = DisplayInNavWhen.Never;
            }
        }

        private static void ShowAgain( Page page, Dictionary<Guid, int> before )
        {
            // Staff may have shown it themselves meanwhile.
            if ( page.DisplayInNavWhen == DisplayInNavWhen.Never )
            {
                page.DisplayInNavWhen = ( DisplayInNavWhen ) before[page.Guid];
            }

            before.Remove( page.Guid );
        }

        private static void Remember( List<Guid> woken, Guid guid )
        {
            if ( !woken.Contains( guid ) )
            {
                woken.Add( guid );
            }
        }

        #endregion Waking and sleeping

        #region The assistant

        private static void OpenAssistant( RockContext context, List<Guid> woken )
        {
            var rules = AssistantRules( context, out var assistantId );
            if ( !assistantId.HasValue )
            {
                return;
            }

            var service = new AuthService( context );
            service.DeleteRange( rules.Where( r => r.Guid == AssistantAsleepGuid.AsGuid() ) );

            // Where staff made a rule of their own already, theirs decide.
            if ( !woken.Contains( _assistant ) && !rules.Any( r => r.Guid != AssistantAsleepGuid.AsGuid() && r.Guid != AssistantClosedGuid.AsGuid() ) )
            {
                service.Add( AssistantRule( assistantId.Value, rules, "A", SpecialRole.AllAuthenticatedUsers, AssistantAllowGuid ) );
            }

            Remember( woken, _assistant );
        }

        private static void CloseAssistant( RockContext context )
        {
            var rules = AssistantRules( context, out var assistantId );

            if ( assistantId.HasValue && !rules.Any( r => r.Guid == AssistantAsleepGuid.AsGuid() ) )
            {
                new AuthService( context ).Add( AssistantRule( assistantId.Value, rules, "D", SpecialRole.AllUsers, AssistantAsleepGuid ) );
            }
        }

        /// <summary>
        /// The rules for who may open the assistant, first to last.
        /// </summary>
        private static List<Auth> AssistantRules( RockContext context, out int? assistantId )
        {
            var id = new AIAgentService( context ).GetId( _assistant );
            assistantId = id;

            if ( !id.HasValue )
            {
                return new List<Auth>();
            }

            var entityTypeId = EntityTypeCache.GetId<AIAgent>();

            return new AuthService( context ).Queryable()
                .Where( a => a.EntityTypeId == entityTypeId && a.EntityId == id.Value && a.Action == Authorization.VIEW )
                .OrderBy( a => a.Order )
                .ToList();
        }

        /// <summary>
        /// A rule in front of all the others.
        /// </summary>
        private static Auth AssistantRule( int assistantId, List<Auth> rules, string allowOrDeny, SpecialRole role, string guid )
        {
            return new Auth
            {
                EntityTypeId = EntityTypeCache.GetId<AIAgent>().Value,
                EntityId = assistantId,
                Order = rules.Select( r => r.Order ).DefaultIfEmpty( 1 ).Min() - 1,
                Action = Authorization.VIEW,
                AllowOrDeny = allowOrDeny,
                SpecialRole = role,
                Guid = guid.AsGuid()
            };
        }

        #endregion The assistant

        #region Chat People

        /// <summary>
        /// Makes sure that somebody opening chat can be noted in the Chat People group. Without the
        /// group, or without a default role in its type, they are let in and never reach the platform.
        /// </summary>
        private static void MendChatPeople( RockContext context )
        {
            var type = new GroupTypeService( context ).Get( SystemGuid.GroupType.GROUPTYPE_APPLICATION_GROUP.AsGuid() );
            if ( type == null )
            {
                return;
            }

            if ( !type.DefaultGroupRoleId.HasValue )
            {
                var roles = new GroupTypeRoleService( context );
                var role = roles.Queryable().Where( r => r.GroupTypeId == type.Id ).OrderBy( r => r.IsLeader ).ThenBy( r => r.Order ).FirstOrDefault();

                if ( role == null )
                {
                    role = new GroupTypeRole { GroupTypeId = type.Id, Name = "Member" };
                    roles.Add( role );
                    context.SaveChanges();
                }

                type.DefaultGroupRoleId = role.Id;
            }

            // Asked past the filter on archived groups, as the enrolment itself asks.
            var guid = SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid();
            if ( !context.Set<Group>().Any( g => g.Guid == guid ) )
            {
                new GroupService( context ).Add( new Group
                {
                    GroupTypeId = type.Id,
                    Name = "Chat People",
                    Description = "Marker for people who have opened chat or otherwise received a durable stamp on the chat platform. Membership is sticky and is not a security role.",
                    IsSystem = true,
                    IsActive = true,
                    IsChatEnabledOverride = false,
                    Guid = guid
                } );
            }
        }

        #endregion Chat People

        #region What Rock's lists offer

        /// <summary>
        /// Whether one of Rock's lists may offer a block type, a workflow action, an AI skill or an AI
        /// agent. What an organization already uses keeps its place and answers that chat is off.
        /// </summary>
        /// <param name="shippedGuid">The Guid of any of them, chat's or not. A workflow action's is its entity type's.</param>
        /// <returns>False only for one of chat's while chat is asleep.</returns>
        internal static bool IsOffered( Guid shippedGuid )
        {
            if ( _choices.Contains( shippedGuid ) )
            {
                return ChatPlatformConfigurationService.Read().IsAwake;
            }

            if ( shippedGuid != ConfigurationBlockTypeGuid.AsGuid() || ChatPlatformConfigurationService.Read().IsAwake )
            {
                return true;
            }

            // Stream's settings are on the same block.
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                return ChatHelper.HasStoredKeys( context );
            }
        }

        #endregion What Rock's lists offer
    }
}
