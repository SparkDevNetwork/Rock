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
using System.Threading;
using System.Threading.Tasks;

using Rock.Communication.Chat.Platform.Configuration;

namespace Rock.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// What the immediate sync still owes the chat platform: changes it could not deliver, read
    /// again and sent again until they are taken.
    /// </summary>
    /// <remarks>
    /// Only the keys are held, never the rows, so what is sent is always what Rock says now. They
    /// are held in memory: a restart of Rock loses them, and the next full sync states them.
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

        private static OwedChanges _owed = new OwedChanges();

        #endregion Owed Fields

        #region Owed Types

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
                        if ( !configuration.IsConfigured )
                        {
                            return (false, false);
                        }

                        var sent = await SendAsync( configuration, untaken ).ConfigureAwait( false );
                        untaken = sent.Untaken;
                        isOutOfReach = sent.IsOutOfReach;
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
                        ( pack.Count == 1 ? new List<ImmediateChanges> { untaken } : pack ).ForEach( _changes.Enqueue );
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
        /// Drops what is owed, when a test changes where pushes go.
        /// </summary>
        private static void ForgetOwed()
        {
            Interlocked.Exchange( ref _owed, new OwedChanges() ).Forget();
        }

        #endregion Owed Methods
    }
}
