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
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.Bus;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;

namespace Rock.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// What the immediate sync still owes the chat platform: changes it could not deliver, read
    /// again and sent again until they are taken.
    /// </summary>
    /// <remarks>
    /// Only the keys are held, never the rows, so what is sent is always what Rock says now. They
    /// are held in memory: a restart of Rock loses them, and the full sync that every start requires
    /// states them. A required full sync is stored, and is followed here until it is applied.
    /// </remarks>
    public static partial class ChatPlatformSyncHelper
    {
        #region Owed Fields

        // The first wait is a person's patience with a room that still shows someone removed; the
        // longest keeps a platform that is down for hours to a dozen requests an hour. Estimates.
        private static readonly TimeSpan FirstResendDelay = TimeSpan.FromSeconds( 5 );

        private static readonly TimeSpan LongestResendDelay = TimeSpan.FromMinutes( 5 );

        // The most keys small changes are sent together by. Small enough that chat takes a pack in
        // well under a push's wait, and large enough that an outage does not end in a push for each
        // save made during it. An estimate.
        private const int OwedPackKeys = 100;

        // The first wait is short, because the job may only have been busy with the copy before. The
        // longest is well under the hour after which the schedule sends a copy anyway. Estimates.
        private static readonly TimeSpan LongestRequiredSyncDelay = TimeSpan.FromMinutes( 15 );

        // How old a copy may get before a new one is sent though the platform still says it waits, since
        // the platform can lose one. The shorter waits take 21 minutes, so the next look after them, one
        // longest wait later, is the first past this. Counted from the copy, so any server can tell.
        internal static readonly TimeSpan LongestWaitForCopy = LongestRequiredSyncDelay + LongestRequiredSyncDelay;

        // Whether this process is a Rock that runs jobs, which a tool or a test is not.
        private static volatile bool _isRockUp;

        private static RequiredSync _requiredSync = new RequiredSync();

        private static OwedChanges _owed = new OwedChanges();

        private static KeptOutList _keptOutList = new KeptOutList();

        #endregion Owed Fields

        #region Owed Types

        /// <summary>
        /// A line a door posts into a room, under nobody's name.
        /// </summary>
        internal sealed class SystemLine
        {
            /// <summary>
            /// Creates the line.
            /// </summary>
            /// <param name="channelGuid">The channel, which is the chat group's Guid.</param>
            /// <param name="body">The line's text.</param>
            /// <param name="kind">What it is about, as the platform names it.</param>
            internal SystemLine( Guid channelGuid, string body, string kind )
            {
                ChannelGuid = channelGuid;
                Body = body;
                Kind = kind;
            }

            /// <summary>
            /// The channel, which is the chat group's Guid.
            /// </summary>
            public Guid ChannelGuid { get; }

            /// <summary>
            /// The line's text.
            /// </summary>
            public string Body { get; }

            /// <summary>
            /// What it is about, as the platform names it.
            /// </summary>
            public string Kind { get; }
        }

        /// <summary>
        /// A line that says somebody has gone, kept until the platform has taken them out.
        /// </summary>
        internal sealed class LineOnceGone
        {
            private int _isTaken;

            /// <summary>
            /// The line.
            /// </summary>
            public SystemLine Line { get; set; }

            /// <summary>
            /// The person who has gone, by the alias that was their primary one then. A merge moves it
            /// to the record that is kept.
            /// </summary>
            public Guid PersonAliasGuid { get; set; }

            /// <summary>
            /// Takes the line to be posted. Changes sent together are sent again whole where the
            /// platform took only some of them, so the same line can come by twice.
            /// </summary>
            /// <returns>True the first time only.</returns>
            public bool TryTake()
            {
                return Interlocked.Exchange( ref _isTaken, 1 ) == 0;
            }
        }

        /// <summary>
        /// Somebody who came into a conversation outside chat, on Rock's own screens, by a workflow or
        /// through the API, and is still to be announced in it.
        /// </summary>
        internal sealed class Arrival
        {
            private int _isTaken;

            /// <summary>
            /// Creates the arrival.
            /// </summary>
            /// <param name="channelGuid">The conversation, which is the chat group's Guid.</param>
            /// <param name="personId">Who came in.</param>
            internal Arrival( Guid channelGuid, int personId )
            {
                ChannelGuid = channelGuid;
                PersonId = personId;
            }

            /// <summary>
            /// The conversation, which is the chat group's Guid.
            /// </summary>
            public Guid ChannelGuid { get; }

            /// <summary>
            /// Who came in.
            /// </summary>
            public int PersonId { get; }

            /// <summary>
            /// The key the platform knows the line by, so one asked for again after a lost answer
            /// stands in the conversation once.
            /// </summary>
            public Guid PostKey { get; } = Guid.NewGuid();

            /// <summary>
            /// Whether the platform has let them in. From then on they could read, so the line is
            /// owed even where they were taken out again since.
            /// </summary>
            public bool IsIn { get; set; }

            /// <summary>
            /// Takes the line to be posted, as <see cref="LineOnceGone.TryTake"/> does.
            /// </summary>
            /// <returns>True where nobody else is posting it or has.</returns>
            public bool TryTake()
            {
                return Interlocked.Exchange( ref _isTaken, 1 ) == 0;
            }

            /// <summary>
            /// Gives the line back to be asked for again.
            /// </summary>
            public void GiveBack()
            {
                Interlocked.Exchange( ref _isTaken, 0 );
            }
        }

        /// <summary>
        /// The changes owed and the one loop that sends them.
        /// </summary>
        private sealed class OwedChanges
        {
            private readonly ConcurrentQueue<ImmediateChanges> _changes = new ConcurrentQueue<ImmediateChanges>();

            private int _isSending;

            private volatile bool _isForgotten;

            /// <summary>
            /// Adds changes the platform did not take, and starts sending them unless that is under way.
            /// </summary>
            /// <param name="changes">The changes' keys.</param>
            public void Add( ImmediateChanges changes )
            {
                _changes.Enqueue( changes );

                if ( Interlocked.CompareExchange( ref _isSending, 1, 0 ) == 0 )
                {
                    Task.Run( () => SendUntilTakenAsync() );
                }
            }

            /// <summary>
            /// Stops sending and drops what is owed.
            /// </summary>
            public void Forget()
            {
                _isForgotten = true;
            }

            /// <summary>
            /// Sends what is owed after a wait, and again while any is left: after a longer wait
            /// each time nothing was taken, and after the first one again once something was.
            /// </summary>
            private async Task SendUntilTakenAsync()
            {
                var firstDelay = Volatile.Read( ref _override )?.ResendDelay ?? FirstResendDelay;
                var delay = firstDelay;

                while ( true )
                {
                    await Task.Delay( delay ).ConfigureAwait( false );

                    var sent = await SendOnceAsync().ConfigureAwait( false );
                    if ( sent.IsAnyLeft )
                    {
                        delay = sent.IsAnyTaken ? firstDelay : TimeSpan.FromTicks( Math.Min( delay.Ticks * 2, LongestResendDelay.Ticks ) );
                        continue;
                    }

                    delay = firstDelay;

                    // A change added after the queue was read, but before the flag was cleared, found
                    // a loop running and started none, so the queue is asked once more.
                    Interlocked.Exchange( ref _isSending, 0 );
                    if ( _changes.IsEmpty || Interlocked.CompareExchange( ref _isSending, 1, 0 ) != 0 )
                    {
                        return;
                    }
                }
            }

            /// <summary>
            /// Sends everything owed now, smallest first and small ones together. What the platform
            /// does not take keeps nothing else back, so a removal never waits for a change that is
            /// too slow to land, and a platform that is out of reach is asked once.
            /// </summary>
            /// <returns>Whether some of it is still owed, and whether the platform took any.</returns>
            private async Task<(bool IsAnyLeft, bool IsAnyTaken)> SendOnceAsync()
            {
                var owed = new List<ImmediateChanges>();
                while ( _changes.TryDequeue( out var changes ) )
                {
                    owed.Add( changes );
                }

                var packs = new Queue<List<ImmediateChanges>>( Packed( owed ) );
                var isAnyLeft = false;
                var isAnyTaken = false;
                var isOutOfReach = false;

                while ( !isOutOfReach && packs.Count > 0 && !_isForgotten )
                {
                    var pack = packs.Dequeue();
                    var untaken = Joined( pack );

                    try
                    {
                        // Read each time, because what stopped the push may be a setting since mended.
                        var configuration = ChatPlatformConfigurationService.Read();

                        // Nothing may be sent from here any more, and turning chat on again starts with
                        // a full sync.
                        if ( !configuration.IsSyncKept )
                        {
                            return (false, false);
                        }

                        var arrivals = pack.SelectMany( c => c.Arrivals ).ToList();
                        var taken = arrivals.Any() ? new List<PushBody>() : null;
                        var sent = await SendAsync( configuration, untaken, taken ).ConfigureAwait( false );
                        untaken = sent.Untaken;
                        isOutOfReach = sent.IsOutOfReach;

                        // Not waited for, so a slow post never keeps the next person's removal back.
                        var lines = pack.SelectMany( c => c.Lines ).ToList();
                        if ( lines.Any() )
                        {
                            _ = Task.Run( () => PostLinesOfThoseGoneAsync( configuration, lines, sent.Gone ) );
                        }

                        AnnounceInBackground( configuration, arrivals, taken );
                    }
                    catch ( Exception exception )
                    {
                        LogPushFailure( exception );
                    }

                    if ( untaken.IsEmpty )
                    {
                        isAnyTaken = true;
                    }
                    else
                    {
                        isAnyLeft = true;

                        // Each stays a change of its own, so the next round sorts and packs them
                        // afresh: owed as one pack, a removal would count as large as all it was
                        // sent with. Sending again one that did land is harmless, since it is read
                        // again. A change sent alone keeps only what is left of it.
                        if ( pack.Count == 1 )
                        {
                            untaken.Lines.AddRange( pack[0].Lines );
                            untaken.Arrivals.AddRange( pack[0].Arrivals );
                            _changes.Enqueue( untaken );
                        }
                        else
                        {
                            pack.ForEach( _changes.Enqueue );
                        }
                    }
                }

                if ( _isForgotten )
                {
                    return (false, false);
                }

                packs.SelectMany( p => p ).ToList().ForEach( _changes.Enqueue );

                return (isAnyLeft, isAnyTaken);
            }

            /// <summary>
            /// The changes in the order to send them: smallest first, small ones in one pack, so a
            /// person changed ten times is read once.
            /// </summary>
            /// <param name="owed">The changes owed.</param>
            /// <returns>The packs, which together hold every change.</returns>
            private static List<List<ImmediateChanges>> Packed( List<ImmediateChanges> owed )
            {
                var packs = new List<List<ImmediateChanges>>();
                var joined = new ImmediateChanges();

                foreach ( var changes in owed.Where( c => !c.IsEmpty ).OrderBy( c => c.KeyCount ) )
                {
                    if ( packs.Count == 0 || joined.KeyCount + changes.KeyCount > OwedPackKeys )
                    {
                        packs.Add( new List<ImmediateChanges>() );
                        joined = new ImmediateChanges();
                    }

                    packs.Last().Add( changes );
                    joined.Add( changes );
                }

                return packs;
            }

            /// <summary>
            /// The keys of a pack's changes, each once.
            /// </summary>
            /// <param name="pack">The changes sent together.</param>
            /// <returns>Their keys.</returns>
            private static ImmediateChanges Joined( List<ImmediateChanges> pack )
            {
                var joined = new ImmediateChanges();
                pack.ForEach( joined.Add );

                return joined;
            }
        }

        /// <summary>
        /// Sends the list of people who are kept out, one at a time: asked for again and
        /// again meanwhile, as by an import of birthdates, it is read and sent once more. One the
        /// platform did not take requires a full sync, which ends only once a list was taken after it.
        /// What is required is stored, so that also holds where Rock restarts before.
        /// </summary>
        private sealed class KeptOutList
        {
            private readonly object _asking = new object();

            private bool _isAsked;

            private bool _isSending;

            private volatile bool _isForgotten;

            /// <summary>
            /// Has the list read after this moment and sent, in the background.
            /// </summary>
            public void Ask()
            {
                lock ( _asking )
                {
                    _isAsked = true;

                    if ( _isSending )
                    {
                        return;
                    }

                    _isSending = true;
                }

                var replacement = Volatile.Read( ref _override );
                replacement?.Began( Task.Run( () => SendWhileAsked( replacement.Handler ) ) );

                if ( replacement == null )
                {
                    Task.Run( () => SendWhileAsked( null ) );
                }
            }

            /// <summary>
            /// Stops sending.
            /// </summary>
            public void Forget()
            {
                _isForgotten = true;
            }

            private void SendWhileAsked( HttpMessageHandler handler )
            {
                while ( true )
                {
                    lock ( _asking )
                    {
                        if ( !_isAsked || _isForgotten )
                        {
                            _isSending = false;
                            return;
                        }

                        _isAsked = false;
                    }

                    SendOnce( handler );
                }
            }

            private static void SendOnce( HttpMessageHandler handler )
            {
                try
                {
                    var configuration = ChatPlatformConfigurationService.Read();
                    if ( !configuration.IsSyncKept )
                    {
                        return;
                    }

                    using ( var rockContext = new RockContext() )
                    using ( var client = new PlatformClient( configuration, handler ) )
                    {
                        // Read before the list is, which is what makes the list one read after it.
                        var applied = ChatPlatformConfigurationService.ReadSaved( rockContext ).AppliedSyncCopy;
                        var problem = client.SignIn( out var failure ) ? SendKeptOut( client, rockContext, applied?.SubmissionId ).Problem : failure;
                        if ( problem != null )
                        {
                            ExceptionLogService.LogException( new Exception( "The list of people kept out of chat: " + problem ) );
                            Volatile.Read( ref _requiredSync ).Ask( false );
                        }
                    }
                }
                catch ( Exception exception )
                {
                    ExceptionLogService.LogException( exception );
                    Volatile.Read( ref _requiredSync ).Ask( false );
                }
            }
        }

        /// <summary>
        /// The one loop that has full syncs follow each other while the settings say that one is
        /// required. What is required is stored, and every start of Rock requires one more, so a
        /// restart loses nothing.
        /// </summary>
        private sealed class RequiredSync
        {
            private readonly object _asking = new object();

            private readonly SemaphoreSlim _news = new SemaphoreSlim( 0 );

            private bool _isAskLoopRunning;

            private bool _isAsked;

            private bool _isAskedAtOnce;

            private int _isFollowing;

            private volatile bool _isRunEnded;

            private volatile bool _isForgotten;

            /// <summary>
            /// Stores that a full copy is required for a save that has just committed, in the
            /// background and once for the many a job makes in a row.
            /// </summary>
            /// <param name="isForRemovalByJob">Whether the copy may wait its turn.</param>
            public void Ask( bool isForRemovalByJob )
            {
                lock ( _asking )
                {
                    _isAsked = true;
                    _isAskedAtOnce |= !isForRemovalByJob;

                    if ( _isAskLoopRunning )
                    {
                        return;
                    }

                    _isAskLoopRunning = true;
                }

                var first = Task.Run( () => StoreAsked() );
                Volatile.Read( ref _override )?.Began( first );
                Task.Run( () => StoreWhileAskedAsync( first ) );
            }

            /// <summary>
            /// Looks again whether a full copy is required, and runs the sync until none is.
            /// </summary>
            /// <param name="isRunEnded">Whether a run has just ended.</param>
            public void Follow( bool isRunEnded )
            {
                _isRunEnded |= isRunEnded;
                _news.Release();

                if ( Interlocked.CompareExchange( ref _isFollowing, 1, 0 ) == 0 )
                {
                    Task.Run( () => RunUntilAppliedAsync() );
                }
            }

            /// <summary>
            /// Stops running syncs. What is required stays stored.
            /// </summary>
            public void Forget()
            {
                _isForgotten = true;
                _news.Release();
            }

            private void StoreAsked()
            {
                bool isAtOnce;

                lock ( _asking )
                {
                    isAtOnce = _isAskedAtOnce;
                    _isAsked = false;
                    _isAskedAtOnce = false;
                }

                try
                {
                    using ( var rockContext = RockApp.Current.CreateRockContext() )
                    {
                        RequireSync( rockContext, !isAtOnce );
                    }
                }
                catch ( Exception exception )
                {
                    LogPushFailure( exception );

                    lock ( _asking )
                    {
                        _isAsked = true;
                        _isAskedAtOnce |= isAtOnce;
                    }
                }
            }

            private async Task StoreWhileAskedAsync( Task first )
            {
                var delay = Volatile.Read( ref _override )?.ResendDelay ?? FirstResendDelay;

                await first.ConfigureAwait( false );

                while ( !_isForgotten )
                {
                    await Task.Delay( delay ).ConfigureAwait( false );

                    lock ( _asking )
                    {
                        if ( !_isAsked || _isForgotten )
                        {
                            _isAskLoopRunning = false;
                            return;
                        }
                    }

                    StoreAsked();
                }
            }

            private async Task RunUntilAppliedAsync()
            {
                var firstDelay = Volatile.Read( ref _override )?.ResendDelay ?? FirstResendDelay;
                var delay = firstDelay;
                var sinceRun = new Stopwatch();
                DateTimeOffset? runFor = null;
                DateTimeOffset? lastEndedAt = null;

                while ( !_isForgotten )
                {
                    // Taken before the settings are read, so news that comes after is not missed.
                    while ( _news.Wait( 0 ) )
                    {
                    }

                    var wait = delay;

                    try
                    {
                        var isRunEnded = _isRunEnded;
                        _isRunEnded = false;

                        var required = ReadRequired();
                        if ( !required.Since.HasValue )
                        {
                            // News after the read found a loop running and started none.
                            Interlocked.Exchange( ref _isFollowing, 0 );
                            if ( _news.CurrentCount == 0 || Interlocked.CompareExchange( ref _isFollowing, 1, 0 ) != 0 )
                            {
                                return;
                            }

                            continue;
                        }

                        // A new change is copied at once. One whose run was turned away, because the
                        // job was still busy with the copy before, soon after that one ends. A run that
                        // ended before it began a copy, as one that could not sign in, failed.
                        var isNew = required.Since != runFor;
                        var isCopyEnded = isRunEnded && required.LastBeganAt != lastEndedAt;
                        lastEndedAt = isRunEnded ? required.LastBeganAt : lastEndedAt;

                        if ( isNew || ( isCopyEnded && !( required.LastBeganAt > required.Since ) ) )
                        {
                            delay = firstDelay;
                        }

                        var untilNext = isNew ? TimeSpan.Zero : delay - sinceRun.Elapsed;
                        wait = untilNext > required.Wait ? untilNext : required.Wait;

                        if ( wait <= TimeSpan.Zero )
                        {
                            delay = isNew ? firstDelay : Shorter( delay + delay, LongestRequiredSyncDelay );
                            runFor = required.Since;
                            sinceRun.Restart();

                            RunOnce();
                            continue;
                        }
                    }
                    catch ( Exception exception )
                    {
                        LogPushFailure( exception );
                        delay = Shorter( delay + delay, LongestRequiredSyncDelay );
                    }

                    // Never longer than that, since another server may change what is waited for.
                    await _news.WaitAsync( Shorter( wait, LongestRequiredSyncDelay ) ).ConfigureAwait( false );
                }
            }

            /// <summary>
            /// Reads since when a full copy is required, when the last one began, and how long the next
            /// must still wait. None is required where nothing may be sent: that ends with a
            /// request of its own.
            /// </summary>
            private static (DateTimeOffset? Since, DateTimeOffset? LastBeganAt, TimeSpan Wait) ReadRequired()
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var configuration = ChatPlatformConfigurationService.ReadSaved( rockContext );
                    if ( !configuration.SyncRequiredSince.HasValue || !configuration.IsSyncKept || !configuration.IsAwake )
                    {
                        return (null, null, TimeSpan.Zero);
                    }

                    var untilDue = configuration.SyncDueAt.HasValue ? configuration.SyncDueAt.Value - rockContext.ReadDatabaseTime() : TimeSpan.Zero;
                    var untilAdvised = configuration.SyncBackoffUntil.HasValue ? configuration.SyncBackoffUntil.Value - DateTimeOffset.UtcNow : TimeSpan.Zero;

                    return (configuration.SyncRequiredSince,
                        configuration.LastSyncCopy?.BeganAt,
                        untilDue > untilAdvised ? untilDue : untilAdvised);
                }
            }

            /// <summary>
            /// Has the job run now, as a run of its own that its history shows. Rock turns it away where
            /// a run is under way on any server, and it is asked again after a wait.
            /// </summary>
            private static void RunOnce()
            {
                var held = Volatile.Read( ref _override );
                if ( held != null )
                {
                    held.RunRequiredSync?.Invoke();
                    return;
                }

                // Rock starts its message bus some time after this loop.
                if ( !RockMessageBus.IsReady() )
                {
                    return;
                }

                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var jobId = new ServiceJobService( rockContext ).GetId( SyncJobGuid );
                    if ( jobId.HasValue )
                    {
                        QueueRunNow( jobId.Value );
                    }
                }
            }

            private static TimeSpan Shorter( TimeSpan one, TimeSpan other )
            {
                return one < other ? one : other;
            }
        }

        /// <summary>
        /// Where the full sync stands. Its times are all the one database's, so they may be compared.
        /// </summary>
        internal sealed class SyncProgress
        {
            /// <summary>
            /// When something last changed that only a full copy tells the platform, or null where the
            /// platform has applied a copy read after it and holds the age list that belongs to it.
            /// </summary>
            public DateTimeOffset? RequiredSince { get; set; }

            /// <summary>
            /// When Rock began to read the newest copy known to be applied, or null where none is.
            /// </summary>
            public DateTimeOffset? AppliedReadAt { get; set; }

            /// <summary>
            /// The id of that copy.
            /// </summary>
            public Guid? SubmissionId { get; set; }

            /// <summary>
            /// Whether the platform holds an age list read after it had applied that copy.
            /// </summary>
            public bool IsAgeListTaken { get; set; }

            /// <summary>
            /// Why the last run failed, or null where it did not.
            /// </summary>
            public string Failure { get; set; }
        }

        #endregion Owed Types

        #region Owed Methods

        /// <summary>
        /// Keeps changes the platform did not take, to be sent again until it does.
        /// </summary>
        /// <param name="changes">The changes' keys.</param>
        private static void Owe( ImmediateChanges changes )
        {
            Volatile.Read( ref _owed ).Add( changes );
        }

        /// <summary>
        /// Posts a line that says somebody has gone once the platform has taken them out: when the
        /// push of the context's last save lands, or else with their membership, which is sent again
        /// until it is taken. Held in memory, so a restart of Rock or a row the platform refuses loses
        /// the line: none is better than one that is untrue.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context they were taken out in.</param>
        /// <param name="line">The line.</param>
        /// <param name="personId">The person who has gone.</param>
        /// <param name="personAliasGuid">Their primary alias.</param>
        /// <returns>The work, which ends when the line is posted, dropped or owed.</returns>
        internal static Task PostLineOnceGoneAsync( ChatPlatformConfiguration configuration, RockContext rockContext, SystemLine line, int personId, Guid personAliasGuid )
        {
            var push = rockContext.GetOptions<ImmediateChanges>()?.LastPush;
            if ( push == null )
            {
                return Task.CompletedTask;
            }

            var changes = new ImmediateChanges();
            changes.MemberKeys.Add( (line.ChannelGuid, personId) );
            changes.Lines.Add( new LineOnceGone { Line = line, PersonAliasGuid = personAliasGuid } );

            var posting = Task.Run( async () =>
            {
                var sent = await push.ConfigureAwait( false );
                if ( sent.Outcome == PushOutcome.Applied )
                {
                    await PostLinesOfThoseGoneAsync( configuration, changes.Lines, sent.Gone ).ConfigureAwait( false );
                }
                else
                {
                    Owe( changes );
                }
            } );

            Volatile.Read( ref _override )?.Began( posting );

            return posting;
        }

        /// <summary>
        /// Posts each line whose person is gone, by the one rule for it. One that cannot be checked
        /// is not posted, and keeps no other back.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="lines">The lines that waited on a push.</param>
        /// <param name="gone">The memberships the platform took as gone with it.</param>
        /// <returns>The work. Never throws.</returns>
        private static async Task PostLinesOfThoseGoneAsync( ChatPlatformConfiguration configuration, List<LineOnceGone> lines, List<(Guid ChannelGuid, Guid PersonAliasGuid)> gone )
        {
            foreach ( var line in lines )
            {
                try
                {
                    if ( IsGone( line, gone ) && line.TryTake() )
                    {
                        await PostLineAsync( configuration, line.Line, null ).ConfigureAwait( false );
                    }
                }
                catch ( Exception exception )
                {
                    LogPushFailure( exception );
                }
            }
        }

        /// <summary>
        /// Whether a line that says somebody has gone is true: the push that landed named that person
        /// as gone from that room, and Rock does not hold them in it now.
        /// </summary>
        /// <param name="line">The line.</param>
        /// <param name="gone">The memberships the platform took as gone.</param>
        /// <returns>True where the line may be posted.</returns>
        private static bool IsGone( LineOnceGone line, List<(Guid ChannelGuid, Guid PersonAliasGuid)> gone )
        {
            var channelGuid = line.Line.ChannelGuid;
            var aliasGuids = gone.Where( g => g.ChannelGuid == channelGuid ).Select( g => g.PersonAliasGuid ).ToList();
            if ( aliasGuids.Count == 0 )
            {
                return false;
            }

            using ( var rockContext = new RockContext() )
            {
                var aliases = new PersonAliasService( rockContext ).Queryable();
                var personId = aliases.Where( a => a.Guid == line.PersonAliasGuid ).Select( a => ( int? ) a.PersonId ).FirstOrDefault();

                return aliases.Any( a => a.PersonId == personId && aliasGuids.Contains( a.Guid ) )
                    && !new GroupMemberService( rockContext ).Queryable().Any( m => m.Group.Guid == channelGuid && m.PersonId == personId );
            }
        }

        /// <summary>
        /// Announces those the platform has now let into a conversation, without holding up the push.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="arrivals">Who came in, announced or not.</param>
        /// <param name="taken">The pushes the platform took, or null where nobody came in.</param>
        private static void AnnounceInBackground( ChatPlatformConfiguration configuration, List<Arrival> arrivals, List<PushBody> taken )
        {
            if ( arrivals.Any() )
            {
                var announcing = Task.Run( () => AnnounceAsync( configuration, arrivals, taken ) );
                Volatile.Read( ref _override )?.Began( announcing );
            }
        }

        /// <summary>
        /// Posts "was added" for each arrival the platform has let in. A line it could not take is owed
        /// with the membership and asked for again; one it refuses is logged, as any other line is.
        /// Held in memory like all that is owed, so a restart of Rock loses it.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="arrivals">Who came in, announced or not.</param>
        /// <param name="taken">The pushes the platform took.</param>
        /// <returns>The work. Never throws.</returns>
        private static async Task AnnounceAsync( ChatPlatformConfiguration configuration, List<Arrival> arrivals, List<PushBody> taken )
        {
            foreach ( var arrival in arrivals )
            {
                var isTaken = false;
                bool isOwed;

                try
                {
                    var name = ReadArrival( arrival, taken );
                    isTaken = arrival.IsIn && arrival.TryTake();
                    isOwed = isTaken && name.IsNotNullOrWhiteSpace()
                        && !await PostLineAsync( configuration, new SystemLine( arrival.ChannelGuid, name + " was added.", ChatDoorHelper.ToWire( ChatDoorHelper.SystemKind.Added ) ), arrival.PostKey ).ConfigureAwait( false );
                }
                catch ( Exception exception )
                {
                    // Rock could not tell whether they are in, so the change is sent and looked at again.
                    LogPushFailure( exception );
                    isOwed = true;
                }

                if ( isTaken && isOwed )
                {
                    arrival.GiveBack();
                }

                if ( isOwed )
                {
                    var changes = new ImmediateChanges();
                    changes.MemberKeys.Add( (arrival.ChannelGuid, arrival.PersonId) );
                    changes.Arrivals.Add( arrival );
                    Owe( changes );
                }
            }
        }

        /// <summary>
        /// Notes whether the platform has let somebody in, which it has where a push it took states their
        /// membership without a ban, or with one that ends, and reads their name.
        /// </summary>
        /// <param name="arrival">Who came in.</param>
        /// <param name="taken">The pushes the platform took.</param>
        /// <returns>Their full name, or null where Rock no longer has them.</returns>
        private static string ReadArrival( Arrival arrival, List<PushBody> taken )
        {
            using ( var rockContext = new RockContext() )
            {
                if ( !PrimaryAliasGuidsOf( rockContext, new[] { arrival.PersonId } ).TryGetValue( arrival.PersonId, out var aliasGuid ) )
                {
                    return null;
                }

                var contract = JObject.Parse( ChatWireContract.Json );
                arrival.IsIn = arrival.IsIn || taken.Any( push => SectionRows( push.Body, contract, "members", "chat_channel_members", out var column )
                    .Any( row => GuidAt( row, column["channel_id"] ) == arrival.ChannelGuid
                        && GuidAt( row, column["person_alias_guid"] ) == aliasGuid
                        && MayReadNowOrOnceABanEnds( true, FlagAt( row, column["is_banned"] ), ( ( string ) row[column["ban_expires_at"]] ).IsNotNullOrWhiteSpace() ) ) );

                return new PersonAliasService( rockContext ).Queryable().Where( a => a.Guid == aliasGuid ).Select( a => a.Person ).FirstOrDefault()?.FullName;
            }
        }

        /// <summary>
        /// Drops what is owed, and stops following what is required, when a test changes where pushes go.
        /// </summary>
        private static void ForgetOwed()
        {
            Interlocked.Exchange( ref _owed, new OwedChanges() ).Forget();
            Interlocked.Exchange( ref _requiredSync, new RequiredSync() ).Forget();
            Interlocked.Exchange( ref _keptOutList, new KeptOutList() ).Forget();
        }

        /// <summary>
        /// Says, in the caller's own transaction, that the platform must read a full copy of what Rock
        /// holds once it commits, for a change nothing else tells it. Full syncs then follow each other
        /// until a copy read after it is applied. Asked many times before that copy begins, it leads
        /// to one.
        /// </summary>
        /// <param name="context">
        /// The context to save in. Where it is inside a transaction, every other writer of chat's
        /// settings waits until that ends, so nothing slow may follow in it.
        /// </param>
        internal static void RequireSync( RockContext context )
        {
            RequireSync( context, false );
        }

        private static void RequireSync( RockContext context, bool isForRemovalByJob )
        {
            context.ExecuteAfterCommit( () => FollowRequiredSync() );
            ChatPlatformConfigurationService.RequireSync( context, isForRemovalByJob );
        }

        /// <summary>
        /// Reads where the full sync stands, from the database rather than this server's cache.
        /// </summary>
        /// <returns>Where it stands.</returns>
        internal static SyncProgress ReadProgress()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var configuration = ChatPlatformConfigurationService.ReadSaved( rockContext );
                var applied = configuration.AppliedSyncCopy;

                return new SyncProgress
                {
                    RequiredSince = configuration.SyncRequiredSince,
                    AppliedReadAt = applied?.BeganAt,
                    SubmissionId = applied?.SubmissionId,
                    IsAgeListTaken = applied?.IsAgeListTaken == true,
                    Failure = configuration.SyncFailure
                };
            }
        }

        /// <summary>
        /// Whether this process may go on with chat's work by itself: a Rock that has started, and not a
        /// test, which takes each step when it wants it.
        /// </summary>
        internal static bool MayRunInBackground => _isRockUp && Volatile.Read( ref _override ) == null;

        /// <summary>
        /// Has full syncs follow each other while one is required. Called after each change that
        /// requires one, at the end of each run, and at every start of Rock. Returns at once.
        /// </summary>
        /// <param name="isRockStarting">Whether Rock is starting, which requires a full sync of its own.</param>
        /// <param name="isRunEnded">Whether a run has just ended.</param>
        internal static void FollowRequiredSync( bool isRockStarting = false, bool isRunEnded = false )
        {
            var held = Volatile.Read( ref _override );
            _isRockUp |= isRockStarting && held == null;

            var canRun = held == null ? _isRockUp : held.RunRequiredSync != null;
            if ( !canRun )
            {
                return;
            }

            if ( isRockStarting )
            {
                // Whatever is stored, since what the process before held in memory went with it: a
                // removal just saved, or a change it was still sending. The loop follows once stored.
                Volatile.Read( ref _requiredSync ).Ask( false );
            }
            else
            {
                Volatile.Read( ref _requiredSync ).Follow( isRunEnded );
            }
        }

        /// <summary>
        /// Sends one person to the platform with everything chat holds of them, also where Rock has
        /// noted that it knows them: the platform may have been emptied or restored since.
        /// </summary>
        /// <param name="person">The person, as saved.</param>
        /// <param name="context">The context to read in.</param>
        /// <param name="budget">How long to wait.</param>
        /// <returns>
        /// True where the platform took them within that time. Otherwise they may still arrive, and are
        /// sent again until they do. Never throws.
        /// </returns>
        internal static async Task<bool> EnsurePersonAsync( Person person, RockContext context, TimeSpan budget )
        {
            try
            {
                var configuration = ChatPlatformConfigurationService.ReadForSession( context );
                if ( !configuration.IsSyncKept || !PrimaryAliasGuidsOf( context, new[] { person.Id } ).TryGetValue( person.Id, out var aliasGuid ) )
                {
                    return false;
                }

                var keys = new ImmediateChanges();
                keys.WholePersonIds.Add( person.Id );

                var sending = Task.Run( async () =>
                {
                    var taken = new List<PushBody>();
                    var sent = await SendAsync( configuration, keys, taken ).ConfigureAwait( false );
                    if ( !sent.Untaken.IsEmpty )
                    {
                        Owe( sent.Untaken );
                    }

                    // The projection leaves out somebody who is not in chat, and a push without them
                    // lands as well as any other.
                    var contract = JObject.Parse( ChatWireContract.Json );

                    return taken.Any( push => SectionRows( push.Body, contract, "aliases", "chat_aliases", out var column )
                        .Any( row => GuidAt( row, column["person_alias_guid"] ) == aliasGuid ) );
                } );

                Volatile.Read( ref _override )?.Began( sending );

                var finished = await Task.WhenAny( sending, Task.Delay( budget ) ).ConfigureAwait( false );

                return finished == sending && await sending.ConfigureAwait( false );
            }
            catch ( Exception exception )
            {
                LogPushFailure( exception );
                return false;
            }
        }

        #endregion Owed Methods
    }
}
