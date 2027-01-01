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
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Rock.Communication.Chat.Platform.Shipped;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Configuration;
using Rock.Configuration.ConnectedServices;
using Rock.Data;
using Rock.Enums.Configuration;
using Rock.Model;
using Rock.SystemKey;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// What became of a press that enables chat, turns it off or on, or confirms this Rock.
    /// </summary>
    internal sealed class LifecycleResult
    {
        /// <summary>
        /// Whether Rock did what was asked. Chat may still be opening or closing: see <see cref="State"/>.
        /// </summary>
        public bool IsSuccess { get; set; }

        /// <summary>
        /// Why nothing was done, for the person who pressed, or null.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Where chat stands now.
        /// </summary>
        public ChatState State { get; set; }
    }

    /// <summary>
    /// Enables chat, turns it off and on, and has it go on after a move or a restore. It only puts the
    /// steps in order: the settings, what chat ships, the sync and the platform's door each have their
    /// own owner.
    /// </summary>
    /// <remarks>
    /// Each press saves what is wanted in one transaction and then tells the platform, which alone
    /// decides whether people may come in. Where the platform cannot be told, or is not ready,
    /// <see cref="Continue"/> goes on until it is, also after Rock starts again.
    /// </remarks>
    internal static class ChatLifecycle
    {
        #region Constants

        internal const string NotAdministratorMessage = "A Rock administrator can do this.";

        /// <summary>
        /// The refusal of the platform that says how many seconds the sessions from before a closing
        /// still have.
        /// </summary>
        private const string SessionsEndingCode = "sync.sessions_ending";

        private const string EndedCode = "rpc.chat_ended";

        // How long a press waits for the platform before it says that chat is still closing.
        private static readonly TimeSpan PressBudget = TimeSpan.FromSeconds( 10 );

        private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds( 1 );

        // Also how often an ended subscription is asked about, since nothing else runs then.
        private static readonly TimeSpan LongestDelay = TimeSpan.FromMinutes( 15 );

        // How long after chat was asked to open a copy must begin to open it although Rock has changed
        // since. A person's patience; an estimate.
        private static readonly TimeSpan LongestWaitForQuiet = TimeSpan.FromMinutes( 30 );

        #endregion Constants

        #region Fields

        private static readonly object _enableLock = new object();

        private static readonly SemaphoreSlim _news = new SemaphoreSlim( 0 );

        private static Task<LifecycleResult> _enabling;

        private static int _isContinuing;

        #endregion Fields

        #region What a person presses

        /// <summary>
        /// Whether somebody may enable chat, turn it off or on, or confirm this Rock. A caller with a
        /// request also asks that they signed in themselves.
        /// </summary>
        /// <param name="person">The person, or null for nobody.</param>
        /// <returns>True for a Rock administrator.</returns>
        internal static bool MayManage( Person person )
        {
            return person != null && RoleCache.Get( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid() )?.IsPersonInRole( person.Guid ) == true;
        }

        /// <summary>
        /// Why chat cannot be enabled on this Rock, whoever asks, or null where it can.
        /// </summary>
        internal static string CannotEnableReason()
        {
            if ( IsMarkedForTesting() )
            {
                return "This Rock is marked as a copy for testing, so chat cannot be enabled on it.";
            }

            return ChatAddress.PublicRoot() == null
                ? "Rock has no public web address, so chat could not be opened. Set it in Global Attributes first."
                : null;
        }

        /// <summary>
        /// Whether this Rock's web.config marks it as a copy for testing. Such a Rock never takes chat,
        /// neither for the first time nor from the Rock that runs it.
        /// </summary>
        private static bool IsMarkedForTesting()
        {
            return RockApp.Current.InitializationSettings.DeploymentEnvironment != DeploymentEnvironment.Production;
        }

        /// <summary>
        /// Counts what enabling chat would make. Writes nothing.
        /// </summary>
        /// <param name="setup">What the form holds now.</param>
        /// <returns>The counts.</returns>
        internal static SetupPreview Preview( ChatSetup setup )
        {
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                return new ChatSetupSelection( context, setup ).Preview();
            }
        }

        /// <summary>
        /// Enables chat: Spark sets the organization up, Rock saves everything at once, and the first
        /// full copy follows by itself. Pressed again while it runs, it joins the press before.
        /// </summary>
        /// <param name="setup">What the form holds.</param>
        /// <param name="by">Who presses.</param>
        /// <param name="token">Ends the call to Spark.</param>
        /// <returns>What became of it. Where it fails, nothing in Rock has changed and it may be pressed again.</returns>
        internal static Task<LifecycleResult> EnableAsync( ChatSetup setup, Person by, CancellationToken token )
        {
            if ( !MayManage( by ) )
            {
                return Task.FromResult( Refuse( NotAdministratorMessage ) );
            }

            lock ( _enableLock )
            {
                if ( _enabling == null || _enabling.IsCompleted )
                {
                    _enabling = Task.Run( () => EnableOnceAsync( setup, by, token ) );
                }

                return _enabling;
            }
        }

        private static async Task<LifecycleResult> EnableOnceAsync( ChatSetup setup, Person by, CancellationToken token )
        {
            string identity;

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                var saved = ChatPlatformConfigurationService.ReadSaved( context );
                if ( saved.State != ChatState.NotSetUp )
                {
                    return Joined( saved );
                }

                if ( ChatHelper.HasStoredKeys( context ) )
                {
                    return Refuse( ChatHelper.OtherProviderHasKeysSentence );
                }

                var reason = CannotEnableReason();
                if ( reason != null )
                {
                    return Refuse( reason );
                }

                // Asked before Spark is, because the credentials cannot be stored without it. Once
                // read, the name is kept, so the save has it too.
                identity = ChatPlatformConfigurationService.ReadDatabaseIdentity();
                if ( identity.IsNullOrWhiteSpace() )
                {
                    return Refuse( "Chat was not enabled, because Rock could not read which database it runs on. Try again in a moment. If this keeps happening, open Exception List for the cause, and check that the login Rock uses for SQL Server may read sys.databases." );
                }

                var refusal = new ChatSetupSelection( context, setup ).Refusal( by );
                if ( refusal != null )
                {
                    return Refuse( refusal );
                }
            }

            ConnectedServicesChatEntry entry;

            try
            {
                var answer = await RockApp.Current.GetRequiredService<ConnectedServicesProvider>()
                    .EnableChatAsync( setup.OperationId, identity, token ).ConfigureAwait( false );

                if ( !answer.IsSuccess )
                {
                    return Refuse( answer.ErrorMessage );
                }

                entry = ConnectedServicesChatEntry.FromEntry( answer.Data );
            }
            catch ( OperationCanceledException )
            {
                return Refuse( "Spark has not answered yet. Nothing was changed in Rock. Press Enable Chat again: your organization is still set up only once." );
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( new Exception( "Chat was not enabled, because Spark could not be asked.", exception ) );

                return Refuse( "Chat was not enabled: " + ( exception is HttpRequestException ? exception.GetBaseException() : exception ).Message );
            }

            if ( entry == null )
            {
                return Refuse( "Chat was not enabled, because Rock could not use what Spark answered. Nothing was changed in Rock. Try again, and contact support if this keeps happening." );
            }

            try
            {
                using ( var context = RockApp.Current.CreateRockContext() )
                {
                    context.WrapTransaction( () => SaveSetup( context, setup, by, entry ) );
                }
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( new Exception( "Chat was not enabled, because its setup could not be saved.", exception ) );

                return Refuse( "Chat was not enabled, because its setup could not be saved: " + exception.GetBaseException().Message + " Nothing was changed in Rock, and it is safe to try again." );
            }

            Continue();

            return Joined( ReadSaved() );
        }

        /// <summary>
        /// Saves everything enabling chat changes in Rock, in the caller's transaction. Changes nothing
        /// where somebody else finished first.
        /// </summary>
        private static void SaveSetup( RockContext context, ChatSetup setup, Person by, ConnectedServicesChatEntry entry )
        {
            if ( !ChatPlatformConfigurationService.SavePlatformCredentials( context, entry ) )
            {
                return;
            }

            // What a new organization starts with. Its administrators change it in Chat Configuration.
            ChatPlatformConfigurationService.Change( context, stored =>
            {
                stored.MinimumAge = setup.MinimumAge;
                stored.AreChatProfilesVisible = true;
                stored.IsOpenDirectMessagingAllowed = true;
                stored.AreLinkPreviewsEnabled = true;
                stored.IsMissedEmailEnabled = false;
                stored.AreGifsEnabled = false;
                stored.IsAiConnectionAllowed = false;
            } );

            new ChatSetupSelection( context, setup ).Save( by );
            ChatShippedObjects.Wake( context );

            context.ExecuteAfterCommit( () => ChatPlatformSyncHelper.FollowRequiredSync() );
        }

        /// <summary>
        /// Turns chat off. Nobody can use it from the moment this is saved, on any of Rock's servers.
        /// Everything is kept.
        /// </summary>
        /// <param name="by">Who presses.</param>
        /// <returns>
        /// What became of it. <see cref="ChatState.Off"/> once the platform has confirmed that nothing
        /// begun before is left; until then <see cref="ChatState.Closing"/>, which goes on by itself.
        /// </returns>
        internal static Task<LifecycleResult> TurnOffAsync( Person by )
        {
            return PressAsync( by, ( context, saved ) =>
            {
                if ( !saved.IsWanted )
                {
                    return null;
                }

                ChatPlatformConfigurationService.Change( context, stored =>
                {
                    stored.IsWanted = false;
                    stored.OpeningSince = null;
                    stored.DoorFailure = null;

                    // Whatever Rock believed, an opening may be on its way to the platform, and only a
                    // closing keeps it out.
                    stored.IsDoorOpen = true;
                    stored.IsClosingOwed = true;
                } );

                ChatShippedObjects.Sleep( context );

                return null;
            } );
        }

        /// <summary>
        /// Turns chat on again. It opens once the platform holds a full copy read after this, so that
        /// nobody removed while it was off comes back in, and once the sessions from before have ended.
        /// </summary>
        /// <param name="by">Who presses.</param>
        /// <returns>What became of it.</returns>
        internal static async Task<LifecycleResult> TurnOnAsync( Person by )
        {
            if ( MayManage( by ) )
            {
                // A subscription renewed while chat was off is learned here.
                await StepAsync().ConfigureAwait( false );
            }

            return await PressAsync( by, ( context, saved ) =>
            {
                if ( saved.ServiceEndsAt <= DateTimeOffset.UtcNow )
                {
                    return "Your chat subscription has ended. Renew it with Spark to turn chat on.";
                }

                if ( saved.IsWanted )
                {
                    return null;
                }

                ChatPlatformConfigurationService.Change( context, stored =>
                {
                    stored.IsWanted = true;
                    stored.DoorFailure = null;

                    // A closing the platform was not told of yet stays owed, and comes first.
                    ChatPlatformConfigurationService.BeginOpening( context, stored );
                } );

                ChatShippedObjects.Wake( context );
                context.ExecuteAfterCommit( () => ChatPlatformSyncHelper.FollowRequiredSync() );

                return null;
            } ).ConfigureAwait( false );
        }

        /// <summary>
        /// Has chat go on once a Rock administrator said that this Rock moved, or that it may go on from a
        /// restored backup.
        /// </summary>
        /// <remarks>
        /// In this order. The platform is told this Rock's name, forgets how far Rock had come and stops
        /// listening to any other Rock; before that it would not take a closing from this one. It closes
        /// chat, so that nobody reads and nothing is sent on what it held before. Then a full copy is
        /// required, and chat opens only with one read after that. Until both calls were answered this
        /// Rock stays paused and sends nothing.
        /// </remarks>
        /// <param name="by">Who presses.</param>
        /// <returns>What became of it. Safe to repeat.</returns>
        internal static async Task<LifecycleResult> ConfirmMovedAsync( Person by )
        {
            if ( !MayManage( by ) )
            {
                return Refuse( NotAdministratorMessage );
            }

            // Before anything is asked of the platform, which would close the live organization's chat and
            // stop listening to its Rock.
            if ( IsMarkedForTesting() )
            {
                return Refuse( "This Rock is marked as a copy for testing, so chat cannot be turned on from it. Your live chat is not affected." );
            }

            var identity = ChatPlatformConfigurationService.ReadDatabaseIdentity();
            if ( identity.IsNullOrWhiteSpace() )
            {
                return Refuse( "Rock could not read which database it runs on, so nothing was changed. Try again." );
            }

            var saved = ReadSaved();

            using ( var client = ClientFor( saved ) )
            using ( var timeout = new CancellationTokenSource( ChatPlatformSyncHelper.PlatformClient.DoorTimeout ) )
            {
                if ( client != null && !saved.IsPaused )
                {
                    // Rock may not have heard yet that the platform names another.
                    var look = await client.ReadDoorAsync( timeout.Token ).ConfigureAwait( false );
                    saved = look.Failure == null ? NoteDoor( saved, look.Door ) : saved;
                }

                // Somebody else confirmed it since this screen was opened. Telling the platform again would
                // make it forget the copy it took since, and with it what a later restore is measured against.
                if ( !saved.IsPaused )
                {
                    return Joined( saved );
                }

                if ( client == null )
                {
                    return Refuse( "Chat is still paused, because this Rock cannot read the signing key it was given for chat. That happens when Rock moves without its encryption key." );
                }

                var failure = await client.SetRockAsync( identity, timeout.Token ).ConfigureAwait( false );
                var closed = failure == null ? await client.CloseDoorAsync( timeout.Token ).ConfigureAwait( false ) : null;
                failure = failure ?? closed.Failure;

                if ( failure != null )
                {
                    ExceptionLogService.LogException( new InvalidOperationException( "Chat was not turned back on, because " + failure ) );

                    return Refuse( "Chat is still paused, because the chat platform did not confirm the change. Try again." );
                }

                using ( var context = RockApp.Current.CreateRockContext() )
                {
                    context.WrapTransaction( () =>
                    {
                        context.ExecuteAfterCommit( () => ChatPlatformSyncHelper.FollowRequiredSync() );
                        ChatPlatformConfigurationService.ConfirmDatabaseIdentity( context, identity, closed.Door );
                    } );
                }
            }

            Continue();

            return Joined( ReadSaved() );
        }

        /// <summary>
        /// Saves what a press asks for under the lock on chat's settings, and then waits a little for the
        /// platform.
        /// </summary>
        /// <param name="by">Who presses.</param>
        /// <param name="save">Saves in the context it is given, and says why it does not, or null.</param>
        private static async Task<LifecycleResult> PressAsync( Person by, Func<RockContext, ChatPlatformConfiguration, string> save )
        {
            if ( !MayManage( by ) )
            {
                return Refuse( NotAdministratorMessage );
            }

            string refusal = null;

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                context.WrapTransaction( () =>
                {
                    context.LockSystemSetting( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

                    var saved = ChatPlatformConfigurationService.ReadSaved( context );
                    refusal = saved.State == ChatState.NotSetUp ? "Chat is not set up for this organization."
                        : saved.State == ChatState.Paused ? saved.PausedSentence
                        : saved.IsEnabledWithoutCredentials ? "Chat is set up for this organization, but this Rock cannot read the signing key it was given."
                        : saved.State == ChatState.Unreadable ? ChatPlatformConfiguration.DatabaseUnreadableSentence
                        : save( context, saved );
                } );
            }

            if ( refusal != null )
            {
                return Refuse( refusal );
            }

            var until = DateTime.UtcNow + PressBudget;
            var step = await StepAsync().ConfigureAwait( false );

            while ( !step.IsDone && ReadSaved().State == ChatState.Closing && DateTime.UtcNow < until )
            {
                await Task.Delay( step.After ?? FirstDelay ).ConfigureAwait( false );
                step = await StepAsync().ConfigureAwait( false );
            }

            Continue();

            // The platform may have answered that chat belongs to another Rock by now.
            var now = ReadSaved();

            return now.State == ChatState.Paused ? Refuse( now.PausedSentence ) : Joined( now );
        }

        #endregion What a person presses

        #region What goes on by itself

        /// <summary>
        /// Finishes an opening or a closing the platform has not confirmed, and learns that a
        /// subscription ended or was renewed. Called at every start of Rock, after every full sync and by
        /// the chat card. Returns at once.
        /// </summary>
        internal static void Continue()
        {
            if ( !ChatPlatformSyncHelper.MayRunInBackground )
            {
                return;
            }

            _news.Release();

            if ( Interlocked.CompareExchange( ref _isContinuing, 1, 0 ) == 0 )
            {
                Task.Run( () => ContinueUntilDoneAsync() );
            }
        }

        private static async Task ContinueUntilDoneAsync()
        {
            var delay = FirstDelay;

            while ( true )
            {
                // Taken before the settings are read, so news that comes after is not missed.
                while ( _news.Wait( 0 ) )
                {
                }

                var step = await StepAsync().ConfigureAwait( false );
                if ( step.IsDone )
                {
                    // News after the read found this running and started nothing.
                    Interlocked.Exchange( ref _isContinuing, 0 );
                    if ( _news.CurrentCount == 0 || Interlocked.CompareExchange( ref _isContinuing, 1, 0 ) != 0 )
                    {
                        return;
                    }

                    delay = FirstDelay;
                    continue;
                }

                await _news.WaitAsync( step.After ?? delay ).ConfigureAwait( false );

                delay = step.After.HasValue ? FirstDelay : delay + delay < LongestDelay ? delay + delay : LongestDelay;
            }
        }

        /// <summary>
        /// Takes the next step towards what the settings say is wanted.
        /// </summary>
        /// <returns>
        /// Whether nothing is left to do here for now, and otherwise when to take the one after, or null
        /// for later each time. Never throws.
        /// </returns>
        internal static async Task<(bool IsDone, TimeSpan? After)> StepAsync()
        {
            try
            {
                var saved = ReadSaved();

                // Another Rock's chat is not touched, and a name that cannot be read may be another's.
                if ( saved.State == ChatState.NotSetUp || saved.IsOnAnotherDatabase || saved.IsHeldByAnotherRock || saved.IsEnabledWithoutCredentials )
                {
                    return (true, null);
                }

                if ( saved.IsDatabaseUnreadable )
                {
                    return (false, null);
                }

                using ( var client = ClientFor( saved ) )
                using ( var timeout = new CancellationTokenSource( ChatPlatformSyncHelper.PlatformClient.DoorTimeout ) )
                {
                    if ( client == null )
                    {
                        return (true, null);
                    }

                    if ( saved.IsClosingOwed )
                    {
                        return await CloseAsync( client, saved, timeout.Token ).ConfigureAwait( false );
                    }

                    switch ( saved.State )
                    {
                        case ChatState.Opening:
                            return await OpenAsync( client, saved, timeout.Token ).ConfigureAwait( false );

                        case ChatState.Closing:
                        case ChatState.Off:
                        case ChatState.Ended:
                            return await LookAsync( client, saved, timeout.Token ).ConfigureAwait( false );

                        default:
                            return (true, null);
                    }
                }
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( new Exception( "Chat could not go on opening or closing. It tries again by itself.", exception ) );

                return (false, null);
            }
        }

        private static async Task<(bool IsDone, TimeSpan? After)> CloseAsync( ChatPlatformSyncHelper.PlatformClient client, ChatPlatformConfiguration saved, CancellationToken token )
        {
            var closed = await client.CloseDoorAsync( token ).ConfigureAwait( false );
            if ( closed.Failure != null )
            {
                return Failed( saved, "Chat could not be closed on the chat platform yet: " + closed.Failure );
            }

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                ChatPlatformConfigurationService.Change( context, stored =>
                {
                    if ( stored.TenantId != saved.TenantId )
                    {
                        return;
                    }

                    stored.DoorEpoch = closed.Door.Epoch;
                    stored.DoorFailure = null;
                    stored.IsClosingOwed = false;

                    // Off is only said once nothing begun before the closing is left.
                    if ( !stored.IsWanted && !saved.IsWanted && closed.Door.IsSettled )
                    {
                        stored.IsDoorOpen = false;
                    }
                } );
            }

            var state = ReadSaved().State;

            return state == ChatState.Closing ? (false, ( TimeSpan? ) null)
                : (state == ChatState.Off || state == ChatState.Paused, TimeSpan.Zero);
        }

        private static async Task<(bool IsDone, TimeSpan? After)> OpenAsync( ChatPlatformSyncHelper.PlatformClient client, ChatPlatformConfiguration saved, CancellationToken token )
        {
            var applied = saved.AppliedSyncCopy;
            var isReady = applied != null && applied.IsAgeListTaken && !( applied.BeganAt <= saved.OpeningSince );

            // Somebody removed since that copy began is still in it, so the next one is waited for. A Rock
            // that changes during every copy would wait for ever: a copy begun this long after chat was
            // asked to open does open it, and what changed since follows with the next, as it does
            // whenever chat is on.
            var isCovered = !( applied?.BeganAt <= saved.SyncRequiredSince )
                || applied.BeganAt >= saved.OpeningSince + LongestWaitForQuiet;

            if ( !isReady || !isCovered )
            {
                // The sync calls again when a run ends.
                return (true, null);
            }

            var opened = await client.OpenDoorAsync( applied.SubmissionId, token ).ConfigureAwait( false );
            if ( opened.Door?.IsOpen == true )
            {
                NoteOpened( saved, opened.Door );

                return (ReadSaved().State == ChatState.On, TimeSpan.Zero);
            }

            if ( opened.RefusalCode == SessionsEndingCode && int.TryParse( opened.RefusalDetail, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds ) )
            {
                return (false, TimeSpan.FromSeconds( Math.Min( Math.Max( seconds, 1 ), LongestDelay.TotalSeconds ) ));
            }

            if ( opened.RefusalCode == EndedCode )
            {
                return await LookAsync( client, saved, token ).ConfigureAwait( false );
            }

            if ( opened.RefusalCode == "sync.not_applied" || opened.RefusalCode == "sync.age_list_missing" )
            {
                // Chat was closed once more, or another copy came after this one. Only a new copy with
                // its own list answers either.
                using ( var context = RockApp.Current.CreateRockContext() )
                {
                    ChatPlatformSyncHelper.RequireSync( context );
                }

                return (true, null);
            }

            return Failed( saved, "Chat could not be opened on the chat platform yet: " + ( opened.Failure ?? "it did not say that chat is open" ) );
        }

        /// <summary>
        /// Stores that the platform opened chat, unless what was asked for has changed since: then it is
        /// closed again.
        /// </summary>
        private static void NoteOpened( ChatPlatformConfiguration asked, ChatDoorAnswer door )
        {
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                ChatPlatformConfigurationService.Change( context, stored =>
                {
                    // The second is an answer from before the last closing, which ended what it opened.
                    if ( stored.TenantId != asked.TenantId || door.Epoch < stored.DoorEpoch )
                    {
                        return;
                    }

                    stored.DoorEpoch = door.Epoch;
                    stored.DoorFailure = null;

                    if ( stored.IsWanted && !stored.IsPaused && !stored.IsClosingOwed && stored.OpeningSince == asked.OpeningSince )
                    {
                        stored.IsDoorOpen = true;
                        stored.OpeningSince = null;
                    }
                    else if ( stored.IsWanted )
                    {
                        // Another server may have stored this same opening already.
                        stored.IsClosingOwed |= !stored.IsDoorOpen || stored.IsPaused;
                    }
                    else
                    {
                        stored.IsDoorOpen = true;
                        stored.IsClosingOwed = true;
                    }
                } );
            }
        }

        /// <summary>
        /// Asks the platform where chat stands while it closes, is off or its subscription has ended.
        /// </summary>
        private static async Task<(bool IsDone, TimeSpan? After)> LookAsync( ChatPlatformSyncHelper.PlatformClient client, ChatPlatformConfiguration saved, CancellationToken token )
        {
            var look = await client.ReadDoorAsync( token ).ConfigureAwait( false );
            if ( look.Failure != null )
            {
                return Failed( saved, "The chat platform could not be asked where chat stands: " + look.Failure );
            }

            var noted = NoteDoor( saved, look.Door );
            var state = noted.State;

            // Something begun before the closing is not finished, and may not be for minutes.
            var isSettling = state == ChatState.Closing && !noted.IsClosingOwed;

            return state == ChatState.Ended ? (false, LongestDelay)
                : isSettling ? (false, ( TimeSpan? ) null)
                : (state == ChatState.Off || state == ChatState.On || state == ChatState.Paused, TimeSpan.Zero);
        }

        /// <summary>
        /// Stores what the platform answered of its door, for everything else in Rock that asks whether
        /// chat is open. It never opens chat here: only <see cref="OpenAsync"/> does, with its proof.
        /// </summary>
        /// <param name="asked">The settings as they were when the platform was asked.</param>
        /// <param name="door">The answer.</param>
        /// <returns>The settings as now stored.</returns>
        internal static ChatPlatformConfiguration NoteDoor( ChatPlatformConfiguration asked, ChatDoorAnswer door )
        {
            var identity = ChatPlatformConfigurationService.ReadDatabaseIdentity();

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                ChatPlatformConfiguration noted = null;

                context.WrapTransaction( () =>
                {
                    var wasEnded = false;
                    var isOpening = false;

                    noted = ChatPlatformConfigurationService.Change( context, stored =>
                    {
                        if ( stored.TenantId != asked.TenantId )
                        {
                            return;
                        }

                        if ( door.RockIdentity.IsNotNullOrWhiteSpace() && identity.IsNotNullOrWhiteSpace()
                            && !string.Equals( door.RockIdentity, identity, StringComparison.OrdinalIgnoreCase ) )
                        {
                            // Everything below is the other Rock's to know.
                            stored.IsHeldByAnotherRock = true;
                            return;
                        }

                        // An answer from before the last closing says nothing of what came after it.
                        var isCurrent = door.Epoch >= stored.DoorEpoch;

                        wasEnded = stored.State == ChatState.Ended;
                        stored.DoorEpoch = door.Epoch;
                        stored.ServiceEndsAt = door.ServiceEndsAt;
                        stored.DoorFailure = null;

                        if ( !stored.IsWanted )
                        {
                            if ( door.IsOpen && isCurrent )
                            {
                                stored.IsDoorOpen = true;
                                stored.IsClosingOwed = true;
                            }
                            else if ( door.IsSettled && isCurrent && !stored.IsClosingOwed )
                            {
                                // Off is only said once nothing begun before the closing is left.
                                stored.IsDoorOpen = false;
                            }
                        }
                        else if ( wasEnded ? !door.IsEnded : !door.IsOpen && asked.IsDoorOpen && stored.IsDoorOpen )
                        {
                            // The subscription was renewed, or the platform closed chat by itself. People
                            // removed in between must not come back on the copy it holds.
                            ChatPlatformConfigurationService.BeginOpening( context, stored );
                            isOpening = true;
                        }
                    } );

                    if ( noted.State == ChatState.Ended )
                    {
                        ChatShippedObjects.Sleep( context );
                    }
                    else if ( isOpening && noted.State == ChatState.Opening )
                    {
                        ChatShippedObjects.Wake( context );
                        context.ExecuteAfterCommit( () => ChatPlatformSyncHelper.FollowRequiredSync() );
                    }
                } );

                return noted;
            }
        }

        private static (bool IsDone, TimeSpan? After) Failed( ChatPlatformConfiguration saved, string failure )
        {
            if ( saved.DoorFailure != failure )
            {
                using ( var context = RockApp.Current.CreateRockContext() )
                {
                    ChatPlatformConfigurationService.Change( context, stored =>
                    {
                        if ( stored.TenantId == saved.TenantId )
                        {
                            stored.DoorFailure = failure;
                        }
                    } );
                }
            }

            return (false, null);
        }

        #endregion What goes on by itself

        #region Support

        /// <summary>
        /// A client that signs with these settings although chat is paused, which nothing else may. Null
        /// where they hold no usable key.
        /// </summary>
        private static ChatPlatformSyncHelper.PlatformClient ClientFor( ChatPlatformConfiguration saved )
        {
            // The same settings as they are to be. Never stored.
            var settings = new ChatPlatformConfiguration
            {
                TenantId = saved.TenantId,
                ProjectUrl = saved.ProjectUrl,
                PublishableKey = saved.PublishableKey,
                Kid = saved.Kid,
                PrivateKey = saved.PrivateKey
            };

            return settings.MaySync && ChatSigningKey.IsUsable( settings.PrivateKey ) ? ChatPlatformSyncHelper.NewClient( settings ) : null;
        }

        private static ChatPlatformConfiguration ReadSaved()
        {
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                return ChatPlatformConfigurationService.ReadSaved( context );
            }
        }

        private static LifecycleResult Joined( ChatPlatformConfiguration saved )
        {
            return new LifecycleResult { IsSuccess = true, State = saved.State };
        }

        private static LifecycleResult Refuse( string message )
        {
            return new LifecycleResult { Message = message, State = ReadSaved().State };
        }

        #endregion Support
    }
}
