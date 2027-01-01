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
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Logging;
using Rock.Model;
using Rock.Net;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// The immediate sync: what a save touched, read back after it commits and pushed to the chat
    /// platform at once, so a change made in Rock shows in chat without waiting for the next sync.
    /// </summary>
    public static partial class ChatPlatformSyncHelper
    {
        #region Constants

        // A push reads a handful of keys, and one that gives up is owed and sent again, so it is
        // never worth the full sync's long wait. Every figure here is an estimate. Each part of a
        // background push is two steps with a limit each, this read and then the request below, so
        // the longest one takes is the two added: 20 seconds.
        private const int PushProjectionTimeoutSeconds = 10;

        // The most rows one push carries. A change that touched more, such as a large group made
        // active again, is sent in parts.
        internal const int PushRowCeiling = 5000;

        // The most keys one part names. A key is about two rows, a membership and an alias, and more
        // for a person with several aliases, so a part this size stays under the ceiling. An estimate.
        private const int PushPartKeys = 1000;

        // The request alone, sign-in included; the projection read before it has its own limit.
        internal static readonly TimeSpan BackgroundPushTimeout = TimeSpan.FromSeconds( 10 );

        // Within what a person waiting on a chat action is given.
        internal static readonly TimeSpan AwaitedPushBudget = TimeSpan.FromSeconds( 2 );

        // So a platform that is down for an hour leaves a handful of rows in the exception log
        // rather than one for every save in that hour. An estimate.
        internal static readonly TimeSpan FailureLogInterval = TimeSpan.FromMinutes( 1 );

        // Chat People is added by a startup fix, so a save made before it ran must not hide it for
        // good. An estimate: often enough that the group is found soon after the fix, rarely enough
        // that a missing group costs a cache read a minute, not one a save.
        private const int MissingSystemGroupRetryMilliseconds = 60000;

        private static ImmediateSyncOverride _override;

        // Kept for the process, so its platform token is exchanged once every few minutes rather
        // than once a save.
        private static PlatformClient _transport;

        private static ChatSystemGroups _systemGroups;

        private static long _failureLoggedAtTicks;

        #endregion Constants

        #region Types

        /// <summary>
        /// The keys one save touched, as the save hooks record them, or several saves' keys together
        /// while they are owed.
        /// </summary>
        internal sealed class ImmediateChanges
        {
            /// <summary>
            /// People whose own chat values may have changed.
            /// </summary>
            public HashSet<int> PersonIds { get; } = new HashSet<int>();

            /// <summary>
            /// People whose every membership may have changed as well. Read out into
            /// <see cref="PersonIds"/> and <see cref="MemberKeys"/> when the push is built, after the
            /// commit, so the caller's transaction carries no read of chat's.
            /// </summary>
            public HashSet<int> WholePersonIds { get; } = new HashSet<int>();

            /// <summary>
            /// Groups whose whole membership may have changed, with their channel, by guid so a
            /// deleted group can still be named.
            /// </summary>
            public HashSet<Guid> GroupGuids { get; } = new HashSet<Guid>();

            /// <summary>
            /// Groups whose channel row alone may have changed: a save that left alone everything
            /// that decides who is in the channel, such as a rename.
            /// </summary>
            public HashSet<Guid> ChannelGuids { get; } = new HashSet<Guid>();

            /// <summary>
            /// Single memberships that may have changed, as the group's guid and the person's id.
            /// </summary>
            public HashSet<(Guid GroupGuid, int PersonId)> MemberKeys { get; } = new HashSet<(Guid GroupGuid, int PersonId)>();

            /// <summary>
            /// Lines that wait until the platform has taken somebody out of a room. They stay with
            /// the change that is owed, and are no key: neither joined nor split with the others.
            /// </summary>
            internal List<LineOnceGone> Lines { get; } = new List<LineOnceGone>();

            /// <summary>
            /// People who came into a conversation outside chat, to be announced in it once the platform
            /// has let them in. Like <see cref="Lines"/> they are no key, and stay with what is owed.
            /// </summary>
            internal List<Arrival> Arrivals { get; } = new List<Arrival>();

            /// <summary>
            /// Memberships of the context that a door adds and announces in words of its own.
            /// </summary>
            internal List<GroupMember> AnnouncedMembers { get; } = new List<GroupMember>();

            /// <summary>
            /// The church's chat settings, read for the first key a context records.
            /// </summary>
            internal ChatPlatformConfiguration Configuration { get; set; }

            /// <summary>
            /// Whether the context will push these keys after its next commit.
            /// </summary>
            internal bool IsFlushRegistered { get; set; }

            /// <summary>
            /// Whether the save took somebody out of a room and is not pushed, as a job's is not.
            /// </summary>
            internal bool IsRemovalLeftToFullSync { get; set; }

            /// <summary>
            /// Whether the save changed a setting that only a full copy tells the platform.
            /// </summary>
            internal bool IsSettingLeftToFullSync { get; set; }

            /// <summary>
            /// Whether the save may have changed whom the organization's own rules keep out.
            /// </summary>
            internal bool IsKeptOutChanged { get; set; }

            /// <summary>
            /// The push the context's last committed save began, which a block action may wait on.
            /// </summary>
            internal Task<(PushOutcome Outcome, List<(Guid ChannelGuid, Guid PersonAliasGuid)> Gone)> LastPush { get; set; }

            /// <summary>
            /// Whether nothing is recorded.
            /// </summary>
            internal bool IsEmpty => KeyCount == 0;

            /// <summary>
            /// How many keys are recorded.
            /// </summary>
            internal int KeyCount => PersonIds.Count + WholePersonIds.Count + GroupGuids.Count + ChannelGuids.Count + MemberKeys.Count;

            /// <summary>
            /// Moves the recorded keys into a new set, so the next save on the context records afresh.
            /// </summary>
            /// <returns>The keys recorded until now.</returns>
            internal ImmediateChanges TakeKeys()
            {
                var keys = new ImmediateChanges();
                keys.Add( this );
                keys.Arrivals.AddRange( Arrivals );

                Arrivals.Clear();
                PersonIds.Clear();
                WholePersonIds.Clear();
                GroupGuids.Clear();
                ChannelGuids.Clear();
                MemberKeys.Clear();

                return keys;
            }

            /// <summary>
            /// Adds another set's keys to these, each once.
            /// </summary>
            /// <param name="other">The keys to add.</param>
            internal void Add( ImmediateChanges other )
            {
                PersonIds.UnionWith( other.PersonIds );
                WholePersonIds.UnionWith( other.WholePersonIds );
                GroupGuids.UnionWith( other.GroupGuids );
                ChannelGuids.UnionWith( other.ChannelGuids );
                MemberKeys.UnionWith( other.MemberKeys );
            }

            /// <summary>
            /// Splits the keys into two sets of about the same size, once <see cref="WholePersonIds"/>
            /// has been read out.
            /// </summary>
            /// <returns>The two halves, which together hold every key once.</returns>
            internal ImmediateChanges[] Halves()
            {
                var halves = new[] { new ImmediateChanges(), new ImmediateChanges() };
                var next = 0;

                foreach ( var personId in PersonIds )
                {
                    halves[next++ % 2].PersonIds.Add( personId );
                }

                foreach ( var guid in GroupGuids )
                {
                    halves[next++ % 2].GroupGuids.Add( guid );
                }

                foreach ( var guid in ChannelGuids )
                {
                    halves[next++ % 2].ChannelGuids.Add( guid );
                }

                foreach ( var key in MemberKeys )
                {
                    halves[next++ % 2].MemberKeys.Add( key );
                }

                return halves;
            }
        }

        /// <summary>
        /// The rows a push states and the moment it states them as of.
        /// </summary>
        internal sealed class PushBody
        {
            /// <summary>
            /// The database's own time, taken before any row was read, in UTC.
            /// </summary>
            public DateTime ReadAtUtc { get; set; }

            /// <summary>
            /// The four sections and the keys that no longer exist, as the push sends them.
            /// </summary>
            public JObject Body { get; set; }

            /// <summary>
            /// How many rows the sections carry.
            /// </summary>
            public int RowCount { get; set; }

            /// <summary>
            /// How many keys the push names absent.
            /// </summary>
            public int AbsentCount { get; set; }

            /// <summary>
            /// Whether the platform, which took the push, passed any of it over for a newer reading.
            /// </summary>
            public bool IsAnyPassedOver { get; set; }

            /// <summary>
            /// The memberships the push names as gone, by the channel and the person's primary alias.
            /// </summary>
            /// <returns>The memberships.</returns>
            public IEnumerable<(Guid ChannelGuid, Guid PersonAliasGuid)> Gone()
            {
                return ( ( JArray ) Body["absent"]["members"] ).Cast<JArray>().Select( key => (GuidAt( key, 0 ), GuidAt( key, 1 )) );
            }
        }

        /// <summary>
        /// A scoped projection read back into the rows a caller decides from, rather than sent:
        /// the people asked for, the live channels and their memberships.
        /// </summary>
        internal sealed class ScopedProjection
        {
            /// <summary>
            /// Each person asked for by id, with their primary alias row, or null where the
            /// projection leaves them out of chat.
            /// </summary>
            public Dictionary<int, ProjectedAlias> People { get; } = new Dictionary<int, ProjectedAlias>();

            /// <summary>
            /// Each live channel by its Guid, with the flags a door decides from.
            /// </summary>
            public Dictionary<Guid, ProjectedChannel> Channels { get; } = new Dictionary<Guid, ProjectedChannel>();

            /// <summary>
            /// Each membership of a live channel: the person when they are one of those asked for,
            /// whether a ban on it is in force now, and whether it leads the channel.
            /// </summary>
            public List<(Guid ChannelGuid, int? PersonId, bool IsBanned, bool IsLeader)> Members { get; } = new List<(Guid ChannelGuid, int? PersonId, bool IsBanned, bool IsLeader)>();
        }

        /// <summary>
        /// One channel row as the projection resolved it: the effective values, each group's
        /// override already read against its group type.
        /// </summary>
        internal sealed class ProjectedChannel
        {
            /// <summary>
            /// "shared", "dm" or "livestream".
            /// </summary>
            public string ChannelType { get; set; }

            /// <summary>
            /// Whether it is listed in the public directory.
            /// </summary>
            public bool IsPublic { get; set; }

            /// <summary>
            /// Whether it is pinned into everyone's sidebar.
            /// </summary>
            public bool IsAlwaysShown { get; set; }

            /// <summary>
            /// Whether a member may leave it.
            /// </summary>
            public bool IsLeaveAllowed { get; set; }

            /// <summary>
            /// Whether every member may see who is in it, rather than its leaders alone. Always true
            /// for a direct message.
            /// </summary>
            public bool CanViewMembers { get; set; }
        }

        /// <summary>
        /// One alias row as the projection resolved it.
        /// </summary>
        internal sealed class ProjectedAlias
        {
            /// <summary>
            /// The person's primary alias, whose row alone carries the person's values.
            /// </summary>
            public Guid PrimaryAliasGuid { get; set; }

            /// <summary>
            /// Whether the person takes new direct messages from anyone.
            /// </summary>
            public bool IsOpenDmAllowed { get; set; }

            /// <summary>
            /// Whether the person is on chat's Ban List.
            /// </summary>
            public bool IsGloballyBanned { get; set; }

            /// <summary>
            /// Whether the person's record is inactive.
            /// </summary>
            public bool IsInactive { get; set; }
        }

        /// <summary>
        /// What a block action that waited on its save's push can tell the person.
        /// </summary>
        internal enum PushOutcome
        {
            /// <summary>
            /// The chat platform took the push.
            /// </summary>
            Applied,

            /// <summary>
            /// The push failed or did not answer in time. It may still land, and is sent again until
            /// it does.
            /// </summary>
            Pending,

            /// <summary>
            /// The platform refused the rows themselves, so sending the same ones again would be
            /// refused again. Only the sender sees this; a caller that waits is told Pending.
            /// </summary>
            Refused,

            /// <summary>
            /// The platform refused the push for its header or its read time, so it would refuse fewer
            /// rows as well.
            /// Only the sender sees this, as with <see cref="Refused"/>.
            /// </summary>
            RefusedWhole,

            /// <summary>
            /// The platform could not be reached, or takes nothing from this church at present, so
            /// no other push would land now either. Sent again as Pending is, and only the sender
            /// sees this.
            /// </summary>
            OutOfReach
        }

        /// <summary>
        /// Stands in for the immediate sync's transport while a test holds it, and records the pushes
        /// begun and the warnings logged in that time.
        /// </summary>
        /// <remarks>
        /// Process wide, as the transport it replaces is, so a test waits on the pushes it caused
        /// rather than guessing how long a background push takes. Only one may be held at a time,
        /// because two tests sharing one transport could not tell whose push is whose.
        /// </remarks>
        internal sealed class ImmediateSyncOverride : IDisposable
        {
            private readonly object _sync = new object();

            private readonly List<Task> _pushes = new List<Task>();

            private readonly List<string> _warnings = new List<string>();

            /// <summary>
            /// Creates the override.
            /// </summary>
            /// <param name="handler">The transport every push is sent through while this is held.</param>
            internal ImmediateSyncOverride( HttpMessageHandler handler )
            {
                Handler = handler ?? throw new ArgumentNullException( nameof( handler ) );
            }

            /// <summary>
            /// The transport every push is sent through while this is held.
            /// </summary>
            public HttpMessageHandler Handler { get; }

            /// <summary>
            /// How long a change the platform did not take waits before it is first sent again.
            /// </summary>
            public TimeSpan ResendDelay { get; set; } = FirstResendDelay;

            /// <summary>
            /// Runs the full sync where one is required, in place of asking Rock to run the job. While
            /// it is null, none is run.
            /// </summary>
            public Action RunRequiredSync { get; set; }

            /// <summary>
            /// Every warning the immediate sync logged while this was held.
            /// </summary>
            public IList<string> Warnings
            {
                get
                {
                    lock ( _sync )
                    {
                        return _warnings.ToList();
                    }
                }
            }

            /// <summary>
            /// Waits for every push begun while this was held to finish, however it finishes.
            /// </summary>
            /// <param name="timeout">How long to wait.</param>
            /// <returns>True where every one finished in time.</returns>
            public bool WaitForPushes( TimeSpan timeout )
            {
                Task[] pushes;

                lock ( _sync )
                {
                    // A faulted push is still a finished one, so each is waited on through a
                    // continuation that cannot fault.
                    pushes = _pushes.Select( p => p.ContinueWith( _ => { }, TaskScheduler.Default ) ).ToArray();
                }

                return Task.WaitAll( pushes, timeout );
            }

            /// <summary>
            /// Records a push the immediate sync began.
            /// </summary>
            /// <param name="push">The push's work.</param>
            internal void Began( Task push )
            {
                lock ( _sync )
                {
                    _pushes.Add( push );
                }
            }

            /// <summary>
            /// Records a warning the immediate sync logged.
            /// </summary>
            /// <param name="message">The warning.</param>
            internal void Warned( string message )
            {
                lock ( _sync )
                {
                    _warnings.Add( message );
                }
            }

            /// <inheritdoc />
            public void Dispose()
            {
                Interlocked.CompareExchange( ref _override, null, this );

                // What was owed under this override was owed to its transport.
                ForgetOwed();

                // The client was built over this override's transport, so the next push builds its own.
                Interlocked.Exchange( ref _transport, null );

                // The holder may have added chat's groups to a database the next caller does not
                // share, where those ids can belong to an ordinary group.
                Interlocked.Exchange( ref _systemGroups, null );
            }
        }

        /// <summary>
        /// The ids of the groups that run chat, as they were when last looked up.
        /// </summary>
        private sealed class ChatSystemGroups
        {
            public int? ChatPeopleId { get; set; }

            public int? BanListId { get; set; }

            public int? AdministratorsId { get; set; }

            public int ReadAtTickCount { get; set; }

            public bool IsComplete => ChatPeopleId.HasValue && BanListId.HasValue && AdministratorsId.HasValue;
        }

        #endregion Types

        #region Methods

        /// <summary>
        /// Records a person's save when it changed something chat shows, or their age. Called at the
        /// end of the person save hook's pre-save, on every person save in Rock.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        internal static void RecordPersonSave( IEntitySaveEntry entry )
        {
            // From a job or an import as well: unlike a name, a wrong list lets a child in, or keeps
            // out somebody who may come in.
            if ( IsAgeChanged( entry ) )
            {
                RecordKeptOutChange( entry.DataContext as RockContext, configuration => configuration.MinimumAge > 0 );
            }

            var isRecorded = IsPersonChangeInScope( entry ) && RockRequestContextAccessor.Current != null;
            if ( !isRecorded )
            {
                return;
            }

            ChangesFor( entry.DataContext as RockContext )?.PersonIds.Add( ( ( Person ) entry.Entity ).Id );
        }

        /// <summary>
        /// Records a group's save when the group can be a chat channel. Called at the end of the
        /// group save hook's pre-save, on every group save in Rock, families included.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        internal static void RecordGroupSave( IEntitySaveEntry entry )
        {
            var group = entry?.Entity as Group;
            if ( group == null )
            {
                return;
            }

            // A deleted conversation is pushed from every path, as a ban is: one a workflow the job
            // engine runs deletes would otherwise be read until the next full sync.
            var isConversationDeleted = entry.State == EntityContextState.Deleted
                && group.GroupTypeId == GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() );
            if ( !isConversationDeleted && !IsGroupInChat( group ) )
            {
                return;
            }

            if ( !isConversationDeleted && RockRequestContextAccessor.Current == null )
            {
                // A room that was never one holds nobody to take out.
                if ( group.ChatChannelFirstEnabledDateTime.HasValue && IsGroupMembershipChangeInScope( entry ) )
                {
                    LeaveRemovalToFullSync( entry );
                }

                return;
            }

            var changes = ChangesFor( entry.DataContext as RockContext );
            if ( changes == null )
            {
                return;
            }

            // A rename of a group of thousands would otherwise push every member, in many parts, to
            // say nothing about them.
            if ( IsGroupMembershipChangeInScope( entry ) )
            {
                changes.GroupGuids.Add( group.Guid );
            }
            else
            {
                changes.ChannelGuids.Add( group.Guid );
            }

            // Chat hears that a deleted conversation is gone and that each person in it is, so nobody
            // is left with a place in it. They go with the group, so they are read before it does.
            if ( isConversationDeleted )
            {
                var personIds = new GroupMemberService( ( RockContext ) entry.DataContext ).AsNoFilter()
                    .Where( m => m.GroupId == group.Id )
                    .Select( m => m.PersonId )
                    .Distinct()
                    .ToList();

                changes.MemberKeys.UnionWith( personIds.Select( id => (group.Guid, id) ) );
            }
        }

        /// <summary>
        /// Whether a save of this group made now is pushed: a request makes it, and the group can be
        /// a chat channel or has been one, as when it moves to a type without chat.
        /// </summary>
        /// <param name="group">The group being saved.</param>
        /// <returns>True where the save is one the immediate sync pushes.</returns>
        internal static bool IsGroupSavePushed( Group group )
        {
            return IsGroupInChat( group ) && RockRequestContextAccessor.Current != null;
        }

        /// <summary>
        /// Whether a group can be a chat channel or has been one, as when it moves to a type without
        /// chat.
        /// </summary>
        private static bool IsGroupInChat( Group group )
        {
            // The groups that run chat are never channels, so their own saves say nothing of one.
            return !IsChatSystemGroup( group.Id )
                && ( group.ChatChannelFirstEnabledDateTime.HasValue || IsGroupInScope( group.Id, group.GroupTypeId ) );
        }

        /// <summary>
        /// Records every group of a type that has been a chat channel when the type's save turned
        /// chat on or off, so its rooms close or open at once. Called at the end of the group type
        /// save hook's pre-save.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        /// <remarks>
        /// A group that has never been a channel is left to the full sync, which marks and sends it, and
        /// so is every other setting of a type. That sync follows at once, whoever made the save.
        /// </remarks>
        internal static void RecordGroupTypeSave( IEntitySaveEntry entry )
        {
            var groupType = entry?.Entity as GroupType;
            if ( groupType == null || entry.State != EntityContextState.Modified || !IsGroupTypeChangeInScope( entry ) )
            {
                return;
            }

            var changes = ChangesFor( entry.DataContext as RockContext );
            if ( changes == null )
            {
                return;
            }

            changes.IsSettingLeftToFullSync = true;

            var isSwitched = !IsUnchanged( entry.OriginalValues, nameof( GroupType.IsChatAllowed ), groupType.IsChatAllowed )
                || !IsUnchanged( entry.OriginalValues, nameof( GroupType.IsChatEnabledForAllGroups ), groupType.IsChatEnabledForAllGroups );
            if ( !isSwitched || RockRequestContextAccessor.Current == null )
            {
                return;
            }

            changes.GroupGuids.UnionWith( new GroupService( ( RockContext ) entry.DataContext ).AsNoFilter()
                .Where( g => g.GroupTypeId == groupType.Id && g.ChatChannelFirstEnabledDateTime.HasValue )
                .Select( g => g.Guid )
                .ToList() );
        }

        /// <summary>
        /// Records a membership's save when its group can be a chat channel or is one of the groups
        /// that run chat. Called at the end of the group member save hook's pre-save, after the hook
        /// has set the member's group type.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        internal static void RecordGroupMemberSave( IEntitySaveEntry entry )
        {
            var member = entry?.Entity as GroupMember;
            if ( member == null )
            {
                return;
            }

            // A membership moved to another group or person leaves its old pair behind, so both are
            // weighed and named: whoever held it before is as much changed as whoever holds it now.
            var formerGroupId = OriginalId( entry, nameof( GroupMember.GroupId ) ) ?? member.GroupId;
            var formerPersonId = OriginalId( entry, nameof( GroupMember.PersonId ) ) ?? member.PersonId;
            var isMoved = formerGroupId != member.GroupId || formerPersonId != member.PersonId;
            var isInScope = IsGroupInScope( member.GroupId, member.GroupTypeId );
            var isFormerInScope = isMoved
                && ( formerGroupId == member.GroupId ? isInScope : IsGroupInScope( formerGroupId, GroupCache.Get( formerGroupId )?.GroupTypeId ?? 0 ) );
            if ( !isInScope && !isFormerInScope )
            {
                return;
            }

            // A ban, and a Chat Administrator's powers, are pushed from every path, because a
            // workflow the job engine runs still bans someone or makes them an administrator. That
            // is a ban on the Ban List, and a room's ban set, moved or lifted on a membership, or
            // any change to a row under one, such as the archive a removal now makes of it. So is
            // somebody who comes into a private conversation, since the people in it are told. Every
            // other save is pushed only from a request, so a job or an import is left to the full
            // sync rather than sending a push for each row it writes.
            var isArrival = isInScope && IsArrival( entry, isMoved );
            var isPushedFromEveryPath = IsBanListOrAdministrators( member.GroupId )
                || IsBanListOrAdministrators( formerGroupId )
                || member.IsChatBanned
                || IsBanLifted( entry )
                || isArrival;
            if ( !isPushedFromEveryPath && RockRequestContextAccessor.Current == null )
            {
                if ( IsRemoval( entry, isFormerInScope || ( !isMoved && isInScope ), isMoved ) )
                {
                    LeaveRemovalToFullSync( entry );
                }

                return;
            }

            var changes = ChangesFor( entry.DataContext as RockContext );
            if ( changes == null )
            {
                return;
            }

            if ( isInScope )
            {
                AddMembership( changes, member.Group?.Guid, member.GroupId, member.PersonId );
            }

            if ( isArrival && !changes.AnnouncedMembers.Any( m => ReferenceEquals( m, member ) ) )
            {
                AddArrival( changes, member );
            }

            if ( isFormerInScope )
            {
                AddMembership( changes, null, formerGroupId, formerPersonId );
            }
        }

        /// <summary>
        /// Whether a membership's save takes somebody out of a room they were in, read from the entry
        /// alone so an ordinary save reads and allocates nothing.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        /// <param name="isFormerGroupInScope">Whether the group it was of before is one chat knows.</param>
        /// <param name="isMoved">Whether it moves to another group or person.</param>
        /// <returns>True where somebody leaves.</returns>
        private static bool IsRemoval( IEntitySaveEntry entry, bool isFormerGroupInScope, bool isMoved )
        {
            if ( !isFormerGroupInScope || entry.State == EntityContextState.Added )
            {
                return false;
            }

            var member = ( GroupMember ) entry.Entity;
            var isIn = member.GroupMemberStatus == GroupMemberStatus.Active && !member.IsArchived;
            var isGone = isMoved || !isIn || entry.State == EntityContextState.Deleted;
            if ( !isGone )
            {
                return false;
            }

            if ( entry.State == EntityContextState.Deleted )
            {
                return isIn;
            }

            var original = entry.OriginalValues;
            var wasActive = original.TryGetValue( nameof( GroupMember.GroupMemberStatus ), out var status )
                ? ( status as GroupMemberStatus? ) == GroupMemberStatus.Active
                : member.GroupMemberStatus == GroupMemberStatus.Active;
            var wasArchived = original.TryGetValue( nameof( GroupMember.IsArchived ), out var archived )
                ? ( archived as bool? ) == true
                : member.IsArchived;

            return wasActive && !wasArchived;
        }

        /// <summary>
        /// Whether a membership's save lets somebody into a private conversation that was there before,
        /// read from the entry alone. Whoever is in one from its start is no arrival.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        /// <param name="isMoved">Whether it moves to another group or person.</param>
        /// <returns>True where somebody comes in.</returns>
        private static bool IsArrival( IEntitySaveEntry entry, bool isMoved )
        {
            var member = ( GroupMember ) entry.Entity;
            var mayRead = entry.State != EntityContextState.Deleted
                && MayReadNowOrOnceABanEnds( member.GroupMemberStatus == GroupMemberStatus.Active && !member.IsArchived, member.IsChatBanned, member.ChatBannedUntil.HasValue );

            // A group saved with its members has no id yet.
            if ( !mayRead || member.GroupId == 0 || !IsDirectMessage( member ) )
            {
                return false;
            }

            if ( entry.State == EntityContextState.Added || isMoved )
            {
                return true;
            }

            // A value the entry does not carry is as it was.
            var original = entry.OriginalValues;
            var wasActive = !original.TryGetValue( nameof( GroupMember.GroupMemberStatus ), out var status ) || ( status as GroupMemberStatus? ) == GroupMemberStatus.Active;
            var wasArchived = original.TryGetValue( nameof( GroupMember.IsArchived ), out var archived ) && ( archived as bool? ) == true;
            var wasBanned = original.TryGetValue( nameof( GroupMember.IsChatBanned ), out var banned ) ? ( banned as bool? ) == true : member.IsChatBanned;
            var hadBanEnd = original.TryGetValue( nameof( GroupMember.ChatBannedUntil ), out var until ) ? until != null : member.ChatBannedUntil.HasValue;

            return !MayReadNowOrOnceABanEnds( wasActive && !wasArchived, wasBanned, hadBanEnd );
        }

        /// <summary>
        /// Whether somebody may read a conversation now, or will once a ban ends. The clock lifts a ban
        /// with an end and nothing is saved then, so whoever is under one counts as in from the start.
        /// </summary>
        /// <param name="isMember">Whether they are a live member of it.</param>
        /// <param name="isBanned">Whether they are banned from it.</param>
        /// <param name="hasBanEnd">Whether that ban has an end, passed or not.</param>
        /// <returns>True where they may, or will with nothing more done.</returns>
        private static bool MayReadNowOrOnceABanEnds( bool isMember, bool isBanned, bool hasBanEnd )
        {
            return isMember && ( !isBanned || hasBanEnd );
        }

        /// <summary>
        /// Whether a membership is of a private conversation, by its group, since a row may be saved
        /// without its own copy of the group's type.
        /// </summary>
        private static bool IsDirectMessage( GroupMember member )
        {
            var groupTypeId = member.Group?.GroupTypeId ?? GroupCache.Get( member.GroupId )?.GroupTypeId ?? member.GroupTypeId;

            return groupTypeId == GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() );
        }

        /// <summary>
        /// Records that somebody came into a conversation, once however many rows they hold in it.
        /// </summary>
        private static void AddArrival( ImmediateChanges changes, GroupMember member )
        {
            var channelGuid = member.Group?.Guid ?? GroupCache.Get( member.GroupId )?.Guid;
            if ( channelGuid.HasValue && !changes.Arrivals.Any( a => a.ChannelGuid == channelGuid && a.PersonId == member.PersonId ) )
            {
                changes.Arrivals.Add( new Arrival( channelGuid.Value, member.PersonId ) );
            }
        }

        /// <summary>
        /// Says that a door announces this membership itself, so its save is not announced as well.
        /// </summary>
        /// <param name="rockContext">The context the membership is saved in.</param>
        /// <param name="member">The membership, not yet saved.</param>
        internal static void RecordAnnounced( RockContext rockContext, GroupMember member )
        {
            rockContext.GetOrCreateOptions<ImmediateChanges>().AnnouncedMembers.Add( member );
        }

        /// <summary>
        /// Has a full copy follow the context's next commit, for a removal that is not pushed.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        private static void LeaveRemovalToFullSync( IEntitySaveEntry entry )
        {
            var changes = ChangesFor( entry.DataContext as RockContext );
            if ( changes != null )
            {
                changes.IsRemovalLeftToFullSync = true;
            }
        }

        /// <summary>
        /// Whether a group type's save changed something the full copy carries of its rooms.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        /// <returns>True where only a full copy tells the platform.</returns>
        private static bool IsGroupTypeChangeInScope( IEntitySaveEntry entry )
        {
            var groupType = ( GroupType ) entry.Entity;
            var original = entry.OriginalValues;

            if ( !IsUnchanged( original, nameof( GroupType.IsChatAllowed ), groupType.IsChatAllowed ) )
            {
                return true;
            }

            return groupType.IsChatAllowed
                && ( !IsUnchanged( original, nameof( GroupType.Name ), groupType.Name )
                    || !IsUnchanged( original, nameof( GroupType.IsChatEnabledForAllGroups ), groupType.IsChatEnabledForAllGroups )
                    || !IsUnchanged( original, nameof( GroupType.IsLeavingChatChannelAllowed ), groupType.IsLeavingChatChannelAllowed )
                    || !IsUnchanged( original, nameof( GroupType.IsChatChannelPublic ), groupType.IsChatChannelPublic )
                    || !IsUnchanged( original, nameof( GroupType.IsChatChannelAlwaysShown ), groupType.IsChatChannelAlwaysShown )
                    || !IsUnchanged( original, nameof( GroupType.IsChatChannelReadOnly ), groupType.IsChatChannelReadOnly )
                    || !IsUnchanged( original, nameof( GroupType.CanViewMembers ), groupType.CanViewMembers )
                    || !IsUnchanged( original, nameof( GroupType.IsChatSearchIndexed ), groupType.IsChatSearchIndexed )
                    || ( original.TryGetValue( nameof( GroupType.ChatPushNotificationMode ), out var mode ) && !Equals( mode, groupType.ChatPushNotificationMode ) ) );
        }

        /// <summary>
        /// The group types that exist only for chat, whose memberships a person keeps while their
        /// record is inactive.
        /// </summary>
        /// <returns>The types' ids, or none where the chat provider Rock shipped before this one runs.</returns>
        /// <remarks>
        /// An inactive person is hidden and refused at chat's door, so the membership grants them
        /// nothing here, while it still names a direct conversation's people to everyone else and is
        /// all that brings the person back. The earlier provider decides who reads a channel from
        /// the membership alone, so there it must end with the record.
        /// </remarks>
        internal static List<int> GroupTypesKeptWhileInactive()
        {
            var isKept = !ChatHelper.IsChatEnabled && ChatPlatformConfigurationService.Read().State != ChatState.NotSetUp;

            return isKept
                ? new[] { Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE, Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_SHARED_CHANNEL }
                    .Select( guid => GroupTypeCache.GetId( guid.AsGuid() ) )
                    .Where( id => id.HasValue )
                    .Select( id => id.Value )
                    .ToList()
                : new List<int>();
        }

        /// <summary>
        /// Whether a person's save changed a value chat shows, read from the entry alone so an
        /// ordinary save reads and allocates nothing.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        /// <returns>True where the save is one the immediate sync pushes.</returns>
        internal static bool IsPersonChangeInScope( IEntitySaveEntry entry )
        {
            var person = entry?.Entity as Person;

            // A new person is in no chat group yet, so the membership that brings them in pushes
            // their alias row; a deleted one has no alias left to project.
            if ( person == null || entry.State != EntityContextState.Modified )
            {
                return false;
            }

            var original = entry.OriginalValues;

            return !IsUnchanged( original, nameof( Person.NickName ), person.NickName )
                || !IsUnchanged( original, nameof( Person.LastName ), person.LastName )
                || !IsUnchanged( original, nameof( Person.PhotoId ), person.PhotoId )
                || !IsUnchanged( original, nameof( Person.PrimaryCampusId ), person.PrimaryCampusId )
                || !IsUnchanged( original, nameof( Person.RecordStatusValueId ), person.RecordStatusValueId )
                || !IsUnchanged( original, nameof( Person.IsDeceased ), person.IsDeceased )
                || !IsUnchanged( original, nameof( Person.IsChatProfilePublic ), person.IsChatProfilePublic )
                || !IsUnchanged( original, nameof( Person.IsChatOpenDirectMessageAllowed ), person.IsChatOpenDirectMessageAllowed );
        }

        /// <summary>
        /// Whether a save changed the birthdate of somebody Rock already held, or locked their record
        /// as a child's, read from the entry alone so an ordinary save reads and allocates nothing. A
        /// new person is in no chat yet.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        /// <returns>True where their age, or whether they are a child, may be another now.</returns>
        private static bool IsAgeChanged( IEntitySaveEntry entry )
        {
            var person = entry?.Entity as Person;
            if ( person == null || entry.State != EntityContextState.Modified )
            {
                return false;
            }

            var original = entry.OriginalValues;

            return !IsUnchanged( original, nameof( Person.BirthYear ), person.BirthYear )
                || !IsUnchanged( original, nameof( Person.BirthMonth ), person.BirthMonth )
                || !IsUnchanged( original, nameof( Person.BirthDay ), person.BirthDay )
                || !IsUnchanged( original, nameof( Person.IsLockedAsChild ), person.IsLockedAsChild );
        }

        /// <summary>
        /// Records that Rock classed people anew as adults or children, which it writes past Entity
        /// Framework where no save hook sees it. Somebody of no known age is kept out while they are
        /// a child.
        /// </summary>
        /// <param name="rockContext">The context it was written in.</param>
        /// <param name="personId">The person whose save it was part of, or null where everybody was looked at.</param>
        internal static void RecordAgeClassificationChange( RockContext rockContext, int? personId )
        {
            if ( personId.HasValue )
            {
                // Everybody new to Rock is classed, and hardly any of them are in chat.
                RecordKeptOutChange( rockContext, configuration => configuration.MinimumAge > 0 && MayBeInChat( personId.Value, rockContext ) );
                return;
            }

            // No save follows that would send it.
            var saved = ChatPlatformConfigurationService.Read();
            if ( saved.IsSyncKept && saved.MinimumAge > 0 )
            {
                SendKeptOutInBackground();
            }
        }

        /// <summary>
        /// Whether chat holds the person, or that could not be read. It is asked inside Rock's own save
        /// of a person or a family, which a failure here may not break.
        /// </summary>
        private static bool MayBeInChat( int personId, RockContext rockContext )
        {
            try
            {
                return ChatKeptOut.IsInChat( personId, rockContext );
            }
            catch ( Exception exception )
            {
                // Whether the list is another is not known, so it goes to be sure.
                ExceptionLogService.LogException( exception );

                return true;
            }
        }

        /// <summary>
        /// Records that the list of people kept out may be another once the context commits.
        /// </summary>
        /// <param name="rockContext">The context the save is made in.</param>
        /// <param name="isAnyRule">Whether the settings hold a rule the change matters to. Without one there is no list to change.</param>
        private static void RecordKeptOutChange( RockContext rockContext, Func<ChatPlatformConfiguration, bool> isAnyRule )
        {
            var changes = ChangesFor( rockContext );

            if ( changes != null && isAnyRule( changes.Configuration ) )
            {
                changes.IsKeptOutChanged = true;
            }
        }

        /// <summary>
        /// Records a change of a security rule that says who may view the page that holds chat. Who is
        /// kept out by it reaches the platform with the full sync that then follows. Called for every
        /// rule saved or deleted in Rock.
        /// </summary>
        /// <param name="rockContext">The context the save is made in.</param>
        /// <param name="entityTypeId">The type of what the rule is on.</param>
        /// <param name="entityId">What the rule is on, or null for the type itself.</param>
        /// <param name="action">What the rule is about.</param>
        internal static void RecordSecurityRuleChange( RockContext rockContext, int entityTypeId, int? entityId, string action )
        {
            if ( action != Rock.Security.Authorization.VIEW )
            {
                return;
            }

            var changes = ChangesFor( rockContext );

            if ( changes != null && ChatKeptOut.IsPageRule( changes.Configuration, entityTypeId, entityId, action ) )
            {
                changes.IsSettingLeftToFullSync = true;
            }
        }

        /// <summary>
        /// Whether a group's save could have changed who is in its channel, read from the entry
        /// alone so it reads and allocates nothing.
        /// </summary>
        /// <param name="entry">The save entry.</param>
        /// <returns>True where the push must read the group's whole membership.</returns>
        internal static bool IsGroupMembershipChangeInScope( IEntitySaveEntry entry )
        {
            var group = entry?.Entity as Group;

            // A group added or deleted brings its members into chat or takes them out.
            if ( group == null || entry.State != EntityContextState.Modified )
            {
                return true;
            }

            var original = entry.OriginalValues;

            // What the projection reads to decide whether a group is a channel that takes members.
            return !IsUnchanged( original, nameof( Group.IsChatEnabledOverride ), group.IsChatEnabledOverride )
                || !IsUnchanged( original, nameof( Group.GroupTypeId ), group.GroupTypeId )
                || !IsUnchanged( original, nameof( Group.IsActive ), group.IsActive )
                || !IsUnchanged( original, nameof( Group.IsArchived ), group.IsArchived );
        }

        /// <summary>
        /// Whether a group, or a membership of it, is one the immediate sync pushes: its type allows
        /// chat, or it is one of the groups that run chat. Read from cached values alone, so an
        /// ordinary save never reaches the database here.
        /// </summary>
        /// <param name="groupId">The group.</param>
        /// <param name="groupTypeId">The group's type.</param>
        /// <returns>True where the save is one the immediate sync pushes.</returns>
        internal static bool IsGroupInScope( int groupId, int groupTypeId )
        {
            if ( IsChatSystemGroup( groupId ) )
            {
                return true;
            }

            var groupType = GroupTypeCache.Get( groupTypeId );

            return groupType != null && groupType.IsChatAllowed;
        }

        /// <summary>
        /// Records that a person's aliases and memberships changed where no save hook sees it, so
        /// they are read and pushed after the context's transaction commits.
        /// </summary>
        /// <param name="rockContext">The context whose commit the push follows.</param>
        /// <param name="personId">The person.</param>
        /// <remarks>
        /// The person merge runs a procedure that moves aliases and memberships past Entity
        /// Framework, so it records the surviving person here, inside its transaction. Only the
        /// person is kept then: a read of chat's that failed there would fail the merge.
        /// </remarks>
        [Rock.Attribute.RockInternal( "20.0", true )]
        public static void RecordPersonChange( RockContext rockContext, int personId )
        {
            ChangesFor( rockContext )?.WholePersonIds.Add( personId );
        }

        /// <summary>
        /// Records the person a merge kept, and saves, which starts the push where no transaction
        /// is around the merge.
        /// </summary>
        /// <param name="rockContext">The context the merge runs in.</param>
        /// <param name="personId">The person the merge kept.</param>
        [Rock.Attribute.RockInternal( "20.0", true )]
        public static void RecordPersonMerge( RockContext rockContext, int personId )
        {
            RecordPersonChange( rockContext, personId );

            // The record that is gone may have been on the list, and the one kept takes its rooms.
            RecordKeptOutChange( rockContext, ChatKeptOut.MayKeepAnybodyOut );
            rockContext.SaveChanges();
        }

        /// <summary>
        /// Records that a group's channel and whole membership changed, so they are pushed after
        /// the context's next commit whether or not a request made the save.
        /// </summary>
        /// <param name="rockContext">The context whose commit the push follows.</param>
        /// <param name="groupGuid">The group.</param>
        /// <remarks>
        /// The save hooks push only from a request, so a workflow that must see its conversation on
        /// the platform before it posts names the group here, and so does a bulk update of a group's
        /// members, which no hook sees.
        /// </remarks>
        internal static void RecordGroupChange( RockContext rockContext, Guid groupGuid )
        {
            ChangesFor( rockContext )?.GroupGuids.Add( groupGuid );
        }

        /// <summary>
        /// Waits, within the awaited budget, for the push the context's last save began.
        /// </summary>
        /// <param name="rockContext">The context the block action saved with.</param>
        /// <returns>Applied where the platform took the push or there was nothing to push, and Pending otherwise. Never throws.</returns>
        /// <remarks>
        /// A push that outlasts the budget is abandoned, not cancelled: it may still land, and the
        /// change is owed and sent again if it does not.
        /// </remarks>
        internal static Task<PushOutcome> FlushAsync( RockContext rockContext )
        {
            return FlushAsync( rockContext, AwaitedPushBudget );
        }

        /// <summary>
        /// Waits, within a budget of the caller's, for the push the context's last save began.
        /// </summary>
        /// <param name="rockContext">The context the caller saved with.</param>
        /// <param name="budget">How long to wait; a workflow, with nobody watching, waits longer than a person would.</param>
        /// <returns>Applied where the platform took the push or there was nothing to push, and Pending otherwise. Never throws.</returns>
        internal static async Task<PushOutcome> FlushAsync( RockContext rockContext, TimeSpan budget )
        {
            var push = rockContext?.GetOptions<ImmediateChanges>()?.LastPush;

            // Nothing began means nothing chat shows changed, so there is nothing pending.
            if ( push == null )
            {
                return PushOutcome.Applied;
            }

            try
            {
                var finished = await Task.WhenAny( push, Task.Delay( budget ) ).ConfigureAwait( false );

                return finished == push ? ( await push.ConfigureAwait( false ) ).Outcome : PushOutcome.Pending;
            }
            catch ( Exception exception )
            {
                // The push absorbs its own failures, so this only keeps the promise never to throw.
                LogPushFailure( exception );
                return PushOutcome.Pending;
            }
        }

        /// <summary>
        /// Posts into a channel under the church's sync credential, through the client the pushes
        /// use, so a post made just after a push reuses its sign-in.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="channelGuid">The channel, which is the chat group's Guid.</param>
        /// <param name="body">The message.</param>
        /// <param name="senderAliasGuid">The primary alias the message is under, or null for a system line.</param>
        /// <param name="systemKind">What a system line is about, as the platform names it, or null where it names nothing.</param>
        /// <param name="postKey">The key the platform knows the post by when it is asked for again, or null for none.</param>
        /// <param name="cancellationToken">Ends the post when its time is up.</param>
        /// <returns>The message's id, or the platform's code and sentence for why there is none.</returns>
        internal static Task<(long? Id, string Code, string Message)> SendSystemMessageAsync( ChatPlatformConfiguration configuration, Guid channelGuid, string body, Guid? senderAliasGuid, string systemKind, Guid? postKey, CancellationToken cancellationToken )
        {
            return TransportFor( configuration ).SendSystemMessageAsync( channelGuid, body, senderAliasGuid, systemKind, postKey, cancellationToken );
        }

        /// <summary>
        /// Posts a room's line for a change already made. One the platform does not take is logged, and
        /// not sent again unless the caller does, since the change stands without it.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="line">The line.</param>
        /// <param name="postKey">The key the platform knows the line by when it is asked for again, or null for one never asked for twice.</param>
        /// <returns>False where the platform was out of reach, so the line may be asked for again; true where it took or refused it.</returns>
        internal static async Task<bool> PostLineAsync( ChatPlatformConfiguration configuration, SystemLine line, Guid? postKey )
        {
            using ( var timeout = new CancellationTokenSource( AwaitedPushBudget ) )
            {
                var answer = await SendSystemMessageAsync( configuration, line.ChannelGuid, line.Body, null, line.Kind, postKey, timeout.Token ).ConfigureAwait( false );
                if ( !answer.Id.HasValue )
                {
                    RockLogger.LoggerFactory.CreateLogger( typeof( ChatPlatformSyncHelper ).FullName )
                        .LogWarning( "A chat line was not posted to {ChannelGuid}: {Code} {Message}", line.ChannelGuid, answer.Code, answer.Message );
                }

                return answer.Code != "rpc.unavailable";
            }
        }

        /// <summary>
        /// The client that asks the platform something as one person, over a test's transport while
        /// one is held.
        /// </summary>
        /// <returns>The client.</returns>
        internal static ChatPersonClient PersonClient()
        {
            var handler = Volatile.Read( ref _override )?.Handler;

            return handler == null ? ChatPersonClient.Default : new ChatPersonClient( handler );
        }

        /// <summary>
        /// Sends every immediate push through another transport until the returned override is
        /// disposed. For tests.
        /// </summary>
        /// <param name="handler">The transport.</param>
        /// <returns>The override, which records the pushes begun and the warnings logged while it is held.</returns>
        internal static ImmediateSyncOverride OverrideImmediateSync( HttpMessageHandler handler )
        {
            var replacement = new ImmediateSyncOverride( handler );

            if ( Interlocked.CompareExchange( ref _override, replacement, null ) != null )
            {
                throw new InvalidOperationException( "the immediate sync's transport is already overridden, and two overrides could not tell whose push is whose" );
            }

            // Whatever was owed before is owed to the real platform, never to a test's.
            ForgetOwed();

            // Dropped so the first push under the override signs in through it.
            Interlocked.Exchange( ref _transport, null );

            // Each holder may run against a fresh database, where chat's groups are missing or have
            // other ids, and an id kept from before would hide an ordinary group's members.
            Interlocked.Exchange( ref _systemGroups, null );

            return replacement;
        }

        /// <summary>
        /// The keys the context has recorded, with the push after its next commit registered, or
        /// null where the church has not set chat up.
        /// </summary>
        /// <param name="rockContext">The context the save is made in.</param>
        /// <returns>The context's keys, or null.</returns>
        private static ImmediateChanges ChangesFor( RockContext rockContext )
        {
            if ( rockContext == null )
            {
                return null;
            }

            var changes = rockContext.GetOrCreateOptions<ImmediateChanges>();

            // Read once per context, because the read parses and decrypts a stored setting.
            if ( changes.Configuration == null )
            {
                changes.Configuration = ChatPlatformConfigurationService.Read();
            }

            if ( !changes.Configuration.IsSyncKept )
            {
                return null;
            }

            // One registration per commit: the callback clears the flag. After a rollback the
            // registration and the keys ride along with the context's next commit, which is
            // harmless because a push reads committed truth.
            if ( !changes.IsFlushRegistered )
            {
                changes.IsFlushRegistered = true;
                rockContext.ExecuteAfterCommit( () => Flush( changes ) );
            }

            return changes;
        }

        /// <summary>
        /// Begins the push of what a commit touched, in the background.
        /// </summary>
        /// <param name="changes">The context's keys.</param>
        /// <remarks>
        /// The read runs in the background too, so the save's thread returns at once, and a read
        /// made while the caller still holds a transaction waits for the commit on its own thread
        /// rather than blocking the thread that holds the locks. That wait assumes the database
        /// reads committed data under locks, as SQL Server does by default: with read committed
        /// snapshot on, the read does not wait, and sees the rows as they were before the caller's
        /// transaction, which the next full sync then corrects.
        /// </remarks>
        private static void Flush( ImmediateChanges changes )
        {
            changes.IsFlushRegistered = false;

            if ( changes.IsRemovalLeftToFullSync || changes.IsSettingLeftToFullSync )
            {
                Volatile.Read( ref _requiredSync ).Ask( !changes.IsSettingLeftToFullSync );
                changes.IsRemovalLeftToFullSync = false;
                changes.IsSettingLeftToFullSync = false;
            }

            var isKeptOutChanged = changes.IsKeptOutChanged;
            changes.IsKeptOutChanged = false;

            if ( changes.IsEmpty )
            {
                if ( isKeptOutChanged )
                {
                    SendKeptOutInBackground();
                }

                return;
            }

            var keys = changes.TakeKeys();
            var configuration = changes.Configuration;

            var push = Task.Run( async () =>
            {
                var sent = await PushChangesAsync( configuration, keys ).ConfigureAwait( false );

                // After the push, since the platform keeps out only people it holds.
                if ( isKeptOutChanged )
                {
                    SendKeptOutInBackground();
                }

                return sent;
            } );
            changes.LastPush = push;

            Volatile.Read( ref _override )?.Began( push );
        }

        /// <summary>
        /// Reads back what a commit touched and pushes it, absorbing every failure. What did not
        /// land is owed, and sent again until it does.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="keys">What the commit touched.</param>
        /// <returns>
        /// Applied where the platform took the push or there was nothing to push, and the memberships
        /// it took as gone.
        /// </returns>
        private static async Task<(PushOutcome Outcome, List<(Guid ChannelGuid, Guid PersonAliasGuid)> Gone)> PushChangesAsync( ChatPlatformConfiguration configuration, ImmediateChanges keys )
        {
            var taken = keys.Arrivals.Any() ? new List<PushBody>() : null;
            var sent = await SendAsync( configuration, keys, taken ).ConfigureAwait( false );

            AnnounceInBackground( configuration, keys.Arrivals, taken );

            if ( !sent.Untaken.IsEmpty )
            {
                sent.Untaken.Arrivals.AddRange( keys.Arrivals );
                Owe( sent.Untaken );
            }

            return (sent.Untaken.IsEmpty && !sent.IsAnyRefused ? PushOutcome.Applied : PushOutcome.Pending, sent.Gone);
        }

        /// <summary>
        /// Reads some keys and pushes them, in as many parts as their rows need.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="keys">What to read and push.</param>
        /// <param name="taken">Where each push the platform took is added, for a caller that asks what was in it.</param>
        /// <returns>
        /// The keys the platform did not take, for the caller to send again; whether it refused any,
        /// which are not among them; whether it is out of reach; and the memberships it took as gone.
        /// Never throws.
        /// </returns>
        private static async Task<(ImmediateChanges Untaken, bool IsAnyRefused, bool IsOutOfReach, List<(Guid ChannelGuid, Guid PersonAliasGuid)> Gone)> SendAsync( ChatPlatformConfiguration configuration, ImmediateChanges keys, List<PushBody> taken = null )
        {
            var untaken = new ImmediateChanges();
            var gone = new List<(Guid ChannelGuid, Guid PersonAliasGuid)>();
            var isAnyRefused = false;
            var parts = new Stack<ImmediateChanges>();

            try
            {
                parts.Push( WithGroupsByMember( WithMembershipsOfWholePeople( keys ) ) );
            }
            catch ( Exception exception )
            {
                LogPushFailure( exception );
                return (keys, false, false, gone);
            }

            while ( parts.Count > 0 )
            {
                var part = parts.Pop();
                var outcome = part.KeyCount > PushPartKeys ? null : await SendPartAsync( configuration, part, gone, taken ).ConfigureAwait( false );

                if ( outcome == PushOutcome.OutOfReach )
                {
                    untaken.Add( part );
                    parts.ToList().ForEach( untaken.Add );

                    return (untaken, isAnyRefused, true, gone);
                }

                if ( outcome == PushOutcome.Pending )
                {
                    untaken.Add( part );
                }
                else if ( outcome != PushOutcome.Applied )
                {
                    // Too large, or holding a row the platform refuses. Halved until the parts fit,
                    // or until the refused row is alone and everything beside it has landed. However
                    // many are refused on the way, none is given up while it holds more than one key,
                    // because a removal beside refused rows would be lost with them.
                    if ( part.KeyCount > 1 && outcome != PushOutcome.RefusedWhole )
                    {
                        foreach ( var half in part.Halves() )
                        {
                            parts.Push( half );
                        }
                    }
                    else
                    {
                        isAnyRefused = true;
                        WarnRefused( part );
                    }
                }
            }

            return (untaken, isAnyRefused, false, gone);
        }

        /// <summary>
        /// Reads one part and pushes it.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="part">The part's keys.</param>
        /// <param name="gone">Where the memberships the platform took as gone are added.</param>
        /// <param name="taken">Where the push is added once the platform took it, or null.</param>
        /// <returns>What became of it, or null where its rows are more than one push carries.</returns>
        private static async Task<PushOutcome?> SendPartAsync( ChatPlatformConfiguration configuration, ImmediateChanges part, List<(Guid ChannelGuid, Guid PersonAliasGuid)> gone, List<PushBody> taken )
        {
            try
            {
                PushBody push;

                // Disposed before any request is sent, so a slow platform never holds a connection.
                using ( var rockContext = new RockContext() )
                {
                    push = ProjectChanges( rockContext, configuration, part );
                }

                if ( push.RowCount == 0 && push.AbsentCount == 0 )
                {
                    return PushOutcome.Applied;
                }

                if ( push.RowCount + push.AbsentCount > PushRowCeiling && part.KeyCount > 1 )
                {
                    return null;
                }

                using ( var timeout = new CancellationTokenSource( BackgroundPushTimeout ) )
                {
                    var outcome = await TransportFor( configuration ).PushAsync( push, timeout.Token ).ConfigureAwait( false );

                    // The platform counts what it passed over and never says whose, nor counts a
                    // removal among it. But a removal is sent beside its channel's own row, which is
                    // passed over with it, so where nothing was, every removal here was taken.
                    if ( outcome == PushOutcome.Applied && !push.IsAnyPassedOver )
                    {
                        gone.AddRange( push.Gone() );
                    }

                    if ( outcome == PushOutcome.Applied )
                    {
                        taken?.Add( push );
                        SendKeptOutIfAnyIn( configuration, push );
                    }

                    return outcome;
                }
            }
            catch ( Exception exception )
            {
                LogPushFailure( exception );
                return PushOutcome.Pending;
            }
        }

        /// <summary>
        /// The keys with each person who was named whole named by themselves and their memberships.
        /// </summary>
        /// <param name="keys">The keys.</param>
        /// <returns>The same keys where nobody was named whole.</returns>
        private static ImmediateChanges WithMembershipsOfWholePeople( ImmediateChanges keys )
        {
            if ( keys.WholePersonIds.Count == 0 )
            {
                return keys;
            }

            var personIds = keys.WholePersonIds.ToList();
            var byMember = new ImmediateChanges();
            byMember.Add( keys );
            byMember.WholePersonIds.Clear();
            byMember.PersonIds.UnionWith( personIds );

            using ( var rockContext = new RockContext() )
            {
                // Archived ones count, since a ban outlives the place it was given in.
                var memberships = new GroupMemberService( rockContext ).AsNoFilter()
                    .Where( m => personIds.Contains( m.PersonId ) )
                    .Select( m => new { m.PersonId, m.GroupId, m.GroupTypeId, GroupGuid = m.Group.Guid } )
                    .ToList();

                foreach ( var membership in memberships )
                {
                    if ( !IsChatSystemGroup( membership.GroupId ) && IsGroupInScope( membership.GroupId, membership.GroupTypeId ) )
                    {
                        byMember.MemberKeys.Add( (membership.GroupGuid, membership.PersonId) );
                    }
                }
            }

            return byMember;
        }

        /// <summary>
        /// The keys with every group named by its channel and by everybody in it, so one row the
        /// platform refuses never keeps the rest of the room back, and a large room goes in parts.
        /// A room chat was never sent is named so as well, whichever one change came first, because
        /// the push that makes a room carries everybody in it.
        /// </summary>
        /// <param name="keys">The keys.</param>
        /// <returns>The same keys where they name no group and no new room.</returns>
        private static ImmediateChanges WithGroupsByMember( ImmediateChanges keys )
        {
            var named = keys.MemberKeys.Select( k => k.GroupGuid ).Concat( keys.ChannelGuids ).Except( keys.GroupGuids ).ToList();
            if ( named.Count == 0 && keys.GroupGuids.Count == 0 )
            {
                return keys;
            }

            using ( var rockContext = new RockContext() )
            {
                // The groups the projection is about to mark, asked in its words. A group chat is off
                // for is left out, since it is never marked and would be read whole at every change.
                var groupGuids = named.Count == 0 ? new List<Guid>() : new GroupService( rockContext ).AsNoFilter()
                    .Where( g => named.Contains( g.Guid )
                        && !g.ChatChannelFirstEnabledDateTime.HasValue
                        && g.GroupType.IsChatAllowed
                        && ( g.IsChatEnabledOverride ?? g.GroupType.IsChatEnabledForAllGroups ) )
                    .Select( g => g.Guid )
                    .ToList();

                groupGuids.AddRange( keys.GroupGuids );
                if ( groupGuids.Count == 0 )
                {
                    return keys;
                }

                var byMember = new ImmediateChanges();
                byMember.Add( keys );
                byMember.GroupGuids.Clear();
                byMember.ChannelGuids.UnionWith( groupGuids );

                // Every row counts, inactive and archived included, since a member who has gone is
                // named absent.
                var members = new GroupMemberService( rockContext ).AsNoFilter()
                    .Where( m => groupGuids.Contains( m.Group.Guid ) )
                    .Select( m => new { m.Group.Guid, m.PersonId } )
                    .Distinct();

                foreach ( var member in members )
                {
                    byMember.MemberKeys.Add( (member.Guid, member.PersonId) );
                }

                return byMember;
            }
        }

        /// <summary>
        /// Says that the platform refuses some rows, which only a change to them can mend, naming
        /// the first of what they are about.
        /// </summary>
        /// <param name="key">The keys, one unless they could not be sent apart.</param>
        private static void WarnRefused( ImmediateChanges key )
        {
            var warning = string.Format(
                "The chat platform refused the rows of {0}. They are not sent again until they change; the next full chat sync states them again.",
                key.PersonIds.Select( id => "person " + id )
                    .Concat( key.GroupGuids.Concat( key.ChannelGuids ).Select( guid => "group " + guid ) )
                    .Concat( key.MemberKeys.Select( k => string.Format( "person {0} in group {1}", k.PersonId, k.GroupGuid ) ) )
                    .First() );

            Warn( warning );
        }

        /// <summary>
        /// Says how many rows of a push the platform passed over for a newer reading it holds.
        /// </summary>
        /// <param name="counts">The platform's counts by section, or null where it sent none.</param>
        /// <returns>True where it passed any over.</returns>
        /// <remarks>
        /// Two saves that crossed on the way do this and need nothing. Many in a row mean the
        /// database's clock went back, when every change is passed over until it catches up.
        /// </remarks>
        private static bool WarnPassedOver( JObject counts )
        {
            var passedOver = ( counts?.Properties() ?? Enumerable.Empty<JProperty>() )
                .Select( section => new { section.Name, Count = ( int? ) ( section.Value as JObject )?["skipped_stale"] ?? 0 } )
                .Where( section => section.Count > 0 )
                .Select( section => section.Count + " " + section.Name )
                .ToList();

            if ( passedOver.Count > 0 )
            {
                Warn( string.Format( "The chat platform passed over rows of an immediate chat sync push, because it holds a newer reading of them: {0}. If this repeats, check that the database server's clock did not go back.", string.Join( ", ", passedOver ) ) );
            }

            return passedOver.Count > 0;
        }

        /// <summary>
        /// Logs a warning, and tells a test that is listening.
        /// </summary>
        private static void Warn( string warning )
        {
            RockLogger.LoggerFactory.CreateLogger( typeof( ChatPlatformSyncHelper ).FullName ).LogWarning( warning );
            Volatile.Read( ref _override )?.Warned( warning );
        }

        /// <summary>
        /// The process's client, shared by the pushes, the posts and the events job so a run reuses
        /// its sign-in, built anew when the settings or the test transport changed.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <returns>The client.</returns>
        internal static PlatformClient TransportFor( ChatPlatformConfiguration configuration )
        {
            var handler = Volatile.Read( ref _override )?.Handler;
            var current = Volatile.Read( ref _transport );

            if ( current != null && current.IsFor( configuration, handler ) )
            {
                return current;
            }

            // Two pushes racing to replace it each get a working client, and one of them is kept.
            // The client is replaced only when the church's connection settings change (tenant,
            // project address, publishable key, signing key), which happens once when chat is
            // enabled and otherwise essentially never, so a replaced client is left for the
            // runtime to collect rather than closed under a push that may still be using it.
            var created = new PlatformClient( configuration, handler );
            var previous = Interlocked.CompareExchange( ref _transport, created, current );

            return previous == current ? created : previous ?? created;
        }

        /// <summary>
        /// A client of its own under settings nobody else may send with, such as those of a chat that is
        /// paused. The caller closes it.
        /// </summary>
        /// <param name="configuration">The settings to sign with.</param>
        /// <returns>The client.</returns>
        internal static PlatformClient NewClient( ChatPlatformConfiguration configuration )
        {
            return new PlatformClient( configuration, Volatile.Read( ref _override )?.Handler );
        }

        /// <summary>
        /// Whether a group is one of the groups that run chat.
        /// </summary>
        private static bool IsChatSystemGroup( int groupId )
        {
            var groups = SystemGroups();

            return groupId == groups.ChatPeopleId || groupId == groups.BanListId || groupId == groups.AdministratorsId;
        }

        /// <summary>
        /// The ids of the groups that run chat, looked up again only while one is missing, and then
        /// no more than once a minute.
        /// </summary>
        private static ChatSystemGroups SystemGroups()
        {
            var current = Volatile.Read( ref _systemGroups );
            var isTrusted = current != null
                && ( current.IsComplete || unchecked( Environment.TickCount - current.ReadAtTickCount ) < MissingSystemGroupRetryMilliseconds );

            if ( isTrusted )
            {
                return current;
            }

            var read = new ChatSystemGroups
            {
                ChatPeopleId = GroupCache.GetId( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid() ),
                BanListId = GroupCache.GetId( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid() ),
                AdministratorsId = GroupCache.GetId( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid() ),
                ReadAtTickCount = Environment.TickCount
            };

            Volatile.Write( ref _systemGroups, read );

            return read;
        }

        /// <summary>
        /// Whether a group is the Chat Ban List or Chat Administrators.
        /// </summary>
        private static bool IsBanListOrAdministrators( int groupId )
        {
            var groups = SystemGroups();

            return groupId == groups.BanListId || groupId == groups.AdministratorsId;
        }

        /// <summary>
        /// An id as it was before the save, or null where the entry carries none, as for a new row.
        /// </summary>
        private static int? OriginalId( IEntitySaveEntry entry, string name )
        {
            return entry.State == EntityContextState.Modified && entry.OriginalValues.TryGetValue( name, out var value ) ? value as int? : null;
        }

        /// <summary>
        /// Records what one person's membership of one group changes in chat.
        /// </summary>
        private static void AddMembership( ImmediateChanges changes, Guid? groupGuid, int groupId, int personId )
        {
            // A membership of a group that runs chat changes the person's own alias row, such as
            // whether they are banned, rather than a membership row.
            if ( IsChatSystemGroup( groupId ) )
            {
                changes.PersonIds.Add( personId );
                return;
            }

            // The group's guid names the pair even once the group is gone.
            var guid = groupGuid ?? GroupCache.Get( groupId )?.Guid;

            if ( guid.HasValue )
            {
                changes.MemberKeys.Add( (guid.Value, personId) );
            }
        }

        /// <summary>
        /// Whether a membership's save takes off a room ban it held before, read from the entry
        /// alone. An added row had nothing before it to lift.
        /// </summary>
        private static bool IsBanLifted( IEntitySaveEntry entry )
        {
            return entry.State == EntityContextState.Modified
                && !( ( GroupMember ) entry.Entity ).IsChatBanned
                && !IsUnchanged( entry.OriginalValues, nameof( GroupMember.IsChatBanned ), false );
        }

        /// <summary>
        /// Whether a text value is as it was before the save. A value the entry does not carry is
        /// read as unchanged.
        /// </summary>
        private static bool IsUnchanged( IReadOnlyDictionary<string, object> original, string name, string current )
        {
            return !original.TryGetValue( name, out var value ) || string.Equals( value as string, current, StringComparison.Ordinal );
        }

        /// <summary>
        /// Whether a number is as it was before the save. Unboxed in place, so it allocates nothing.
        /// </summary>
        private static bool IsUnchanged( IReadOnlyDictionary<string, object> original, string name, int? current )
        {
            return !original.TryGetValue( name, out var value ) || ( value as int? ) == current;
        }

        /// <summary>
        /// Whether a flag is as it was before the save. Unboxed in place, so it allocates nothing.
        /// </summary>
        private static bool IsUnchanged( IReadOnlyDictionary<string, object> original, string name, bool? current )
        {
            return !original.TryGetValue( name, out var value ) || ( value as bool? ) == current;
        }

        /// <summary>
        /// Reads whom the organization's own rules keep out, and who owes a birthdate, and gives the platform
        /// both lists. What could not be read is never sent, since an empty list would let everyone in again.
        /// How many people only chat's page keeps out is stored, for Chat Configuration to say.
        /// </summary>
        /// <param name="client">A signed-in client.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="afterSubmissionId">The newest full copy known to be applied, or null where none is.</param>
        /// <returns>What became of the list, and why the platform does not hold it, or null where it does.</returns>
        internal static (KeptOutStatus Status, string Problem) SendKeptOut( PlatformClient client, RockContext rockContext, Guid? afterSubmissionId )
        {
            try
            {
                var keptOut = ChatKeptOut.Read( rockContext );
                var sent = client.SendKeptOut( keptOut.ReadAtUtc, keptOut.PersonAliasGuids, keptOut.BirthDateOwedAliasGuids, afterSubmissionId );
                KeepCountByPage( keptOut.KeptOutByPageCount );

                return sent;
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( exception );

                return (KeptOutStatus.Failed, "it could not be read, so none was sent");
            }
        }

        /// <summary>
        /// Stores the count. Where that fails the list was still sent, and the next one stores it again.
        /// </summary>
        private static void KeepCountByPage( int? count )
        {
            try
            {
                ChatPlatformConfigurationService.SavePeopleKeptOutByPage( count );
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( exception );
            }
        }

        /// <summary>
        /// Tells the platform who is kept out after a save that may change it, without holding up the save.
        /// Where the platform does not take it, a full sync is required, which sends it again.
        /// </summary>
        internal static void SendKeptOutInBackground()
        {
            Volatile.Read( ref _keptOutList ).Ask();
        }

        /// <summary>
        /// Sends the list where a push the platform took holds somebody who may not enter, as when
        /// a child is added to a room: until then the platform does not know them to be refused.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="push">The push.</param>
        private static void SendKeptOutIfAnyIn( ChatPlatformConfiguration configuration, PushBody push )
        {
            if ( !ChatKeptOut.MayKeepAnybodyOut( configuration ) )
            {
                return;
            }

            // Apart from the push, which somebody may be waiting for.
            var looking = Task.Run( () =>
            {
                try
                {
                    var aliasGuids = SectionRows( push.Body, JObject.Parse( ChatWireContract.Json ), "aliases", "chat_aliases", out var column )
                        .Select( row => GuidAt( row, column["person_alias_guid"] ) )
                        .ToList();

                    using ( var rockContext = new RockContext() )
                    {
                        if ( ChatKeptOut.IsAny( aliasGuids, configuration, rockContext ) )
                        {
                            SendKeptOutInBackground();
                        }
                    }
                }
                catch ( Exception exception )
                {
                    // Whether one of them is kept out is not known, so the list goes to be sure.
                    ExceptionLogService.LogException( exception );
                    SendKeptOutInBackground();
                }
            } );

            Volatile.Read( ref _override )?.Began( looking );
        }

        /// <summary>
        /// Logs why a push did not land, at most once a minute, since every save made while the
        /// platform is unreachable fails the same way.
        /// </summary>
        /// <param name="exception">What went wrong. It never carries a token or a key.</param>
        private static void LogPushFailure( Exception exception )
        {
            var now = DateTime.UtcNow.Ticks;
            var last = Interlocked.Read( ref _failureLoggedAtTicks );

            var isDue = now - last >= FailureLogInterval.Ticks
                && Interlocked.CompareExchange( ref _failureLoggedAtTicks, now, last ) == last;

            if ( isDue )
            {
                ExceptionLogService.LogException( exception );
            }
        }

        /// <summary>
        /// Reads back the committed rows a save touched through the one projection.
        /// </summary>
        /// <param name="rockContext">A context the save did not use.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="changes">What the save touched.</param>
        /// <param name="isToBeSent">
        /// Whether the rows go to the platform. Where they do not, the projection's mark on a group
        /// that is a channel for the first time is undone: it says chat was sent the room.
        /// </param>
        /// <returns>The push body.</returns>
        internal static PushBody ProjectChanges( RockContext rockContext, ChatPlatformConfiguration configuration, ImmediateChanges changes, bool isToBeSent = true )
        {
            if ( rockContext == null )
            {
                throw new ArgumentNullException( nameof( rockContext ) );
            }

            if ( configuration == null )
            {
                throw new ArgumentNullException( nameof( configuration ) );
            }

            if ( changes == null )
            {
                throw new ArgumentNullException( nameof( changes ) );
            }

            var parameters = ProjectionParameters( configuration );

            // All four are sent even when empty, because any one of them set is what makes the
            // call scoped, and an unscoped call reads the whole church.
            parameters["@ScopePersonIdsJson"] = new JArray( changes.PersonIds ).ToString( Formatting.None );
            parameters["@ScopeGroupGuidsJson"] = new JArray( changes.GroupGuids.Select( g => g.ToString() ) ).ToString( Formatting.None );
            parameters["@ScopeChannelGuidsJson"] = new JArray( changes.ChannelGuids.Select( g => g.ToString() ) ).ToString( Formatting.None );
            parameters["@ScopeMemberKeysJson"] = new JArray( changes.MemberKeys.Select( k => new JArray( k.GroupGuid.ToString(), k.PersonId ) ) ).ToString( Formatting.None );

            var contract = JObject.Parse( ChatWireContract.Json );

            var push = ReadProjection( rockContext, parameters, PushProjectionTimeoutSeconds, reader => ReadPushBody( reader, contract ), isToBeSent );
            AddMembersOfDeletedGroups( rockContext, changes, push );

            return push;
        }

        /// <summary>
        /// Names absent the memberships asked about of groups that were gone when the projection was
        /// read. It answers only for a group it can read, and the platform keeps a room's people when
        /// it is told that the room is gone.
        /// </summary>
        /// <param name="rockContext">The context the projection was read in.</param>
        /// <param name="changes">What the save touched.</param>
        /// <param name="push">The push body the memberships are added to.</param>
        private static void AddMembersOfDeletedGroups( RockContext rockContext, ImmediateChanges changes, PushBody push )
        {
            var absentChannels = new HashSet<Guid>( push.Body["absent"]["channels"].Select( g => Guid.Parse( ( string ) g ) ) );
            var asked = changes.MemberKeys.Where( k => absentChannels.Contains( k.GroupGuid ) ).ToList();
            if ( !asked.Any() )
            {
                return;
            }

            // A group that is there and is no channel is left as it is: its people are in no room. A
            // direct message is not asked after: once chat no longer has it, nobody is in it.
            var directMessageTypeId = GroupTypeCache.GetId( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid() );
            var groupGuids = asked.Select( k => k.GroupGuid ).Distinct().ToList();
            var kept = new GroupService( rockContext ).AsNoFilter()
                .Where( g => groupGuids.Contains( g.Guid ) && g.GroupTypeId != directMessageTypeId )
                .Select( g => g.Guid )
                .ToList();
            asked.RemoveAll( k => kept.Contains( k.GroupGuid ) );

            var primaryAliases = PrimaryAliasGuidsOf( rockContext, asked.Select( k => k.PersonId ) );
            var absentMembers = ( JArray ) push.Body["absent"]["members"];
            foreach ( var key in asked.Where( k => primaryAliases.ContainsKey( k.PersonId ) ).Select( k => (k.GroupGuid, Alias: primaryAliases[k.PersonId]) ).Distinct() )
            {
                absentMembers.Add( new JArray( key.GroupGuid.ToString(), key.Alias.ToString() ) );
                push.AbsentCount++;
            }
        }

        /// <summary>
        /// The alias chat knows each person by, picked exactly as the projection picks it: the
        /// primary one, or the oldest where the record names none or one that is not theirs. Somebody
        /// merged away is known by the alias of the person who was kept.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="personIds">The people, merged away or not.</param>
        /// <returns>Each person's alias, by the id asked for. A person with no alias left is not in it.</returns>
        internal static Dictionary<int, Guid> PrimaryAliasGuidsOf( RockContext rockContext, IEnumerable<int> personIds )
        {
            var asked = personIds.Distinct().ToList();
            var service = new PersonAliasService( rockContext );
            var keptIds = service.Queryable()
                .Where( a => a.AliasPersonId.HasValue && a.AliasPersonId != a.PersonId && asked.Contains( a.AliasPersonId.Value ) )
                .Select( a => new { MergedId = a.AliasPersonId.Value, a.PersonId } )
                .ToList()
                .GroupBy( a => a.MergedId )
                .ToDictionary( g => g.Key, g => g.First().PersonId );

            var ownerIds = asked.Select( id => keptIds.TryGetValue( id, out var keptId ) ? keptId : id ).Distinct().ToList();
            var aliases = service.Queryable()
                .Where( a => ownerIds.Contains( a.PersonId ) && a.Guid != Guid.Empty )
                .Select( a => new { a.Id, a.Guid, a.PersonId, a.Person.PrimaryAliasId } )
                .ToList()
                .GroupBy( a => a.PersonId )
                .ToDictionary( g => g.Key, g => g.OrderBy( a => a.Id == a.PrimaryAliasId ? 0 : 1 ).ThenBy( a => a.Id ).First().Guid );

            return asked
                .Select( id => (Id: id, OwnerId: keptIds.TryGetValue( id, out var keptId ) ? keptId : id) )
                .Where( p => aliases.ContainsKey( p.OwnerId ) )
                .ToDictionary( p => p.Id, p => aliases[p.OwnerId] );
        }

        /// <summary>
        /// Reads the rows the projection states for some keys, for a caller that decides from them
        /// in Rock rather than pushing them.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="changes">The keys to read.</param>
        /// <returns>The people asked for, the live channels and their memberships.</returns>
        internal static ScopedProjection ReadScopedProjection( RockContext rockContext, ChatPlatformConfiguration configuration, ImmediateChanges changes )
        {
            // The push body itself, so a decision made here reads exactly what the platform is sent.
            var body = ProjectChanges( rockContext, configuration, changes, false ).Body;
            var contract = JObject.Parse( ChatWireContract.Json );
            var read = new ScopedProjection();
            var aliases = new Dictionary<Guid, ProjectedAlias>();
            var nowUtc = DateTime.UtcNow;

            foreach ( var row in SectionRows( body, contract, "aliases", "chat_aliases", out var column ) )
            {
                aliases[GuidAt( row, column["person_alias_guid"] )] = new ProjectedAlias
                {
                    PrimaryAliasGuid = GuidAt( row, column["primary_person_alias_guid"] ),
                    IsOpenDmAllowed = FlagAt( row, column["is_open_dm_allowed"] ),
                    IsGloballyBanned = FlagAt( row, column["is_globally_banned"] ),
                    IsInactive = FlagAt( row, column["is_inactive"] )
                };
            }

            // Any alias of a person leads to their primary row, which alone carries their values.
            var personIds = changes.PersonIds.ToList();
            var aliasGuids = new PersonAliasService( rockContext ).Queryable()
                .Where( a => personIds.Contains( a.PersonId ) )
                .Select( a => new { a.PersonId, a.Guid } )
                .ToList();

            foreach ( var personId in personIds )
            {
                var anyRow = aliasGuids.Where( a => a.PersonId == personId && aliases.ContainsKey( a.Guid ) ).Select( a => aliases[a.Guid] ).FirstOrDefault();
                read.People[personId] = anyRow != null && aliases.TryGetValue( anyRow.PrimaryAliasGuid, out var primary ) ? primary : null;
            }

            // The platform keys a membership by primary alias, so that is how each is matched back.
            var personByAlias = read.People.Where( p => p.Value != null ).ToDictionary( p => p.Value.PrimaryAliasGuid, p => p.Key );

            foreach ( var row in SectionRows( body, contract, "channels", "chat_channels", out var column ) )
            {
                read.Channels[GuidAt( row, column["channel_id"] )] = new ProjectedChannel
                {
                    ChannelType = ( string ) row[column["channel_type"]],
                    IsPublic = FlagAt( row, column["is_public"] ),
                    IsAlwaysShown = FlagAt( row, column["always_shown"] ),
                    IsLeaveAllowed = FlagAt( row, column["leave_allowed"] ),
                    CanViewMembers = FlagAt( row, column["can_view_members"] )
                };
            }

            foreach ( var row in SectionRows( body, contract, "members", "chat_channel_members", out var column ) )
            {
                // A ban with an end that has passed no longer counts, as the platform reads one.
                var expiresAt = ( string ) row[column["ban_expires_at"]];
                var isBanInForce = expiresAt.IsNullOrWhiteSpace()
                    || DateTime.Parse( expiresAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal ) > nowUtc;

                var personId = personByAlias.TryGetValue( GuidAt( row, column["person_alias_guid"] ), out var id ) ? id : ( int? ) null;

                read.Members.Add( (GuidAt( row, column["channel_id"] ), personId, FlagAt( row, column["is_banned"] ) && isBanInForce, FlagAt( row, column["is_leader"] )) );
            }

            return read;
        }

        /// <summary>
        /// A section's rows from a push body, with where each of its columns sits.
        /// </summary>
        /// <param name="body">The push body.</param>
        /// <param name="contract">The parsed wire contract.</param>
        /// <param name="section">The section's key in the body.</param>
        /// <param name="table">The contract's table the section's rows are of.</param>
        /// <param name="column">Each column's position in a row.</param>
        /// <returns>The rows.</returns>
        private static IEnumerable<JArray> SectionRows( JObject body, JObject contract, string section, string table, out Dictionary<string, int> column )
        {
            // Rows are positional, so a column's place is read from the contract, never assumed.
            column = contract["tables"].First( t => ( string ) t["name"] == table )["columns"]
                .Select( ( c, i ) => new { Name = ( string ) c, Index = i } )
                .ToDictionary( c => c.Name, c => c.Index );

            return ( body[section] as JArray ?? new JArray() ).Cast<JArray>().ToList();
        }

        /// <summary>
        /// A Guid cell of a projected row.
        /// </summary>
        private static Guid GuidAt( JArray row, int index )
        {
            return Guid.Parse( ( string ) row[index] );
        }

        /// <summary>
        /// A flag cell of a projected row, where a null reads as false.
        /// </summary>
        private static bool FlagAt( JArray row, int index )
        {
            return row[index].Value<bool?>() == true;
        }

        /// <summary>
        /// Builds the push body from a scoped call's result sets: the moment, the four sections
        /// written by the full sync's own row writer, and the keys named absent.
        /// </summary>
        /// <param name="reader">The reader, on the procedure's first result set.</param>
        /// <param name="contract">The parsed wire contract.</param>
        /// <returns>The push body.</returns>
        internal static PushBody ReadPushBody( DbDataReader reader, JObject contract )
        {
            if ( !reader.Read() )
            {
                throw new InvalidOperationException( "the moment this projection describes could not be taken" );
            }

            var readAtUtc = DateTime.SpecifyKind( reader.GetDateTime( 0 ), DateTimeKind.Utc );
            var rowCounts = new Dictionary<string, int>();
            // The platform refuses a push keyed any other way, so the names are read from the
            // contract rather than typed here.
            var push = contract["push"];
            JObject body;

            // The one row writer, so a push row can never differ from the same row in a restatement.
            using ( var writer = new JTokenWriter() )
            {
                WriteSections( reader, contract, writer, RockDateTime.OrgTimeZoneInfo, rowCounts );
                body = ( JObject ) writer.Token;
            }

            // What was left out, which only the whole restatement reports.
            if ( !reader.NextResult() )
            {
                throw new InvalidOperationException( "the projection returned no result set for what it left out" );
            }

            var absentCount = 0;

            using ( var writer = new JTokenWriter() )
            {
                writer.WriteStartObject();

                foreach ( var set in push["absent"]["sets"] )
                {
                    absentCount += WriteAbsentKeys( reader, writer, set["name"].Value<string>(), set["key_columns"].Select( c => c.Value<string>() ).ToList() );
                }

                writer.WriteEndObject();

                body[push["absent"]["key"].Value<string>()] = writer.Token;
            }

            return new PushBody
            {
                ReadAtUtc = readAtUtc,
                Body = body,
                RowCount = rowCounts.Values.Sum(),
                AbsentCount = absentCount
            };
        }

        /// <summary>
        /// Writes one of the scoped call's absent key sets: a key of one column as that value, and a
        /// key of several as a positional array in the contract's order.
        /// </summary>
        /// <param name="reader">The reader, on the result set before this one.</param>
        /// <param name="writer">Where the keys are written.</param>
        /// <param name="name">The name the contract gives the set.</param>
        /// <param name="keyColumns">The wire columns the contract says the key is made of.</param>
        /// <returns>How many keys were written.</returns>
        private static int WriteAbsentKeys( DbDataReader reader, JsonWriter writer, string name, IList<string> keyColumns )
        {
            // Missing only when the call was not scoped, and then an empty set would say that
            // nothing left chat.
            if ( !reader.NextResult() )
            {
                throw new InvalidOperationException( string.Format( "the projection returned no absent {0}, so it did not read a scope", name ) );
            }

            var section = "absent " + name;

            // Resolved by name, as a section's columns are, so a result set in another order or a
            // contract naming another key fails here rather than sending a key nobody holds.
            var ordinals = keyColumns.Select( column =>
            {
                for ( var i = 0; i < reader.FieldCount; i++ )
                {
                    if ( string.Equals( reader.GetName( i ), column, StringComparison.Ordinal ) )
                    {
                        return i;
                    }
                }

                throw new InvalidOperationException( string.Format( "the projection's {0} result set has no {1} column", section, column ) );
            } ).ToList();

            var written = 0;

            writer.WritePropertyName( name );
            writer.WriteStartArray();

            while ( reader.Read() )
            {
                written++;

                if ( ordinals.Count == 1 )
                {
                    WriteValue( writer, reader.GetValue( ordinals[0] ), section );
                    continue;
                }

                writer.WriteStartArray();

                foreach ( var ordinal in ordinals )
                {
                    WriteValue( writer, reader.GetValue( ordinal ), section );
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();

            return written;
        }

        #endregion Methods
    }
}
