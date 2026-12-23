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
using System.Data.Entity;
using System.Linq;

using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Which groups become rooms when chat is enabled. Counts and saves by the same rule, so what is
    /// saved is what the form showed.
    /// </summary>
    internal sealed class ChatSetupSelection
    {
        #region Fields

        private static readonly Guid _directMessageType = Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid();

        private static readonly Guid _sharedChannelType = Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_SHARED_CHANNEL.AsGuid();

        // Chat itself runs on these, and none of them is ever a room.
        private static readonly List<Guid> _systemGroups = new List<Guid>
        {
            Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(),
            Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(),
            Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid()
        };

        private readonly RockContext _context;

        private readonly ChatSetup _setup;

        private readonly List<int> _typeIds;

        private readonly List<int> _groupIds;

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Reads what the form holds, and what chat was already switched on for where it holds nothing yet.
        /// </summary>
        /// <param name="context">The context to read and save in.</param>
        /// <param name="setup">What the form holds.</param>
        internal ChatSetupSelection( RockContext context, ChatSetup setup )
        {
            _context = context;
            _setup = setup;

            // Only what may be chosen, whatever the browser sent.
            var typeIds = setup.GroupTypeIds;
            _typeIds = ( typeIds == null ? LeftoverTypes() : OrdinaryTypes().Where( t => typeIds.Contains( t.Id ) ) ).Select( t => t.Id ).ToList();

            var groupIds = setup.GroupIds;
            _groupIds = ( groupIds == null ? LeftoverGroups() : ChoosableGroups().Where( g => groupIds.Contains( g.Id ) ) ).Select( g => g.Id ).ToList();
        }

        #endregion Constructors

        #region Methods

        /// <summary>
        /// Why chat cannot be enabled with this, or null where it can.
        /// </summary>
        /// <param name="by">Who enables chat.</param>
        internal string Refusal( Person by )
        {
            if ( _setup.OperationId == Guid.Empty )
            {
                return "Chat was not enabled, because the form was not complete. Open it again.";
            }

            if ( !( _setup.MinimumAge >= ChatSetup.LowestMinimumAge ) )
            {
                return $"The minimum age has to be at least {ChatSetup.LowestMinimumAge}.";
            }

            var administratorId = AdministratorToAdd( AdministratorsGroup(), by );
            if ( !administratorId.HasValue )
            {
                return null;
            }

            var administrator = new PersonService( _context ).Get( administratorId.Value );

            return administrator == null || ChatSessionHelper.EvaluateRecord( administrator, _context ) != ChatMintGate.Ok
                ? "The person chosen as Chat Administrator cannot use chat. Choose somebody whose record is active."
                : null;
        }

        /// <summary>
        /// Counts what enabling chat would make.
        /// </summary>
        internal SetupPreview Preview()
        {
            var rooms = Rooms();
            var people = PeopleIn( rooms );
            var administrators = AdministratorsGroup();

            return new SetupPreview
            {
                RoomCount = rooms.Count(),
                PersonCount = people.Count(),
                MayEnterCount = ChatSessionHelper.CountMayEnter( people, _setup.MinimumAge, _context ),
                PublicRoomCount = rooms.Count( g => g.IsChatChannelPublicOverride ?? g.GroupType.IsChatChannelPublic ),
                GroupsStayingOffCount = ChoosableGroups().Count( g => _typeIds.Contains( g.GroupTypeId ) && g.IsChatEnabledOverride == false && !_groupIds.Contains( g.Id ) ),
                LeftoverGroupTypes = LeftoverTypes().OrderBy( t => t.Name ).Select( t => new ChatSetupChoice { Id = t.Id, Guid = t.Guid, Name = t.Name } ).ToList(),
                LeftoverGroups = LeftoverGroups().OrderBy( g => g.Name ).Select( g => new ChatSetupChoice { Id = g.Id, Guid = g.Guid, Name = g.Name } ).ToList(),
                AdministratorPersonIds = ActiveMembers( administrators ).Select( m => m.PersonId ).Distinct().ToList(),
                IsAdministratorsRunBySync = IsRunBySync( administrators )
            };
        }

        /// <summary>
        /// Counts the rooms and the people in them.
        /// </summary>
        internal (int Rooms, int People) CountRooms()
        {
            var rooms = Rooms();

            return (rooms.Count(), PeopleIn( rooms ).Count());
        }

        /// <summary>
        /// Switches chat on for exactly the chosen groups, off for every other one, and makes the first
        /// Chat Administrator. Nothing is sent from here: the first full copy holds it all.
        /// </summary>
        /// <param name="by">Who enables chat.</param>
        internal void Save( Person by )
        {
            var groups = new GroupService( _context ).AsNoFilter();

            // The type of a single chosen group allows chat, and gives it to no other group.
            var typeIdsOfGroups = groups.Where( g => _groupIds.Contains( g.Id ) ).Select( g => g.GroupTypeId ).Distinct().ToList();
            var types = OrdinaryTypes();

            _context.BulkUpdate( types.Where( t => _typeIds.Contains( t.Id ) && !( t.IsChatAllowed && t.IsChatEnabledForAllGroups ) ),
                t => new GroupType { IsChatAllowed = true, IsChatEnabledForAllGroups = true } );

            _context.BulkUpdate( types.Where( t => !_typeIds.Contains( t.Id ) && typeIdsOfGroups.Contains( t.Id ) && ( !t.IsChatAllowed || t.IsChatEnabledForAllGroups ) ),
                t => new GroupType { IsChatAllowed = true, IsChatEnabledForAllGroups = false } );

            _context.BulkUpdate( types.Where( t => !_typeIds.Contains( t.Id ) && !typeIdsOfGroups.Contains( t.Id ) && ( t.IsChatAllowed || t.IsChatEnabledForAllGroups ) ),
                t => new GroupType { IsChatAllowed = false, IsChatEnabledForAllGroups = false } );

            // The conversations and channels people make in chat are groups of two types that stay on,
            // so the ones left from before are switched off one by one.
            _context.BulkUpdate( groups.Where( g => ( g.GroupType.Guid == _directMessageType || ( g.GroupType.Guid == _sharedChannelType && !_groupIds.Contains( g.Id ) ) )
                    && ( g.IsChatEnabledOverride ?? true ) ),
                g => new Group { IsChatEnabledOverride = false } );

            // Archived and inactive ones too, or one brought back would become a room nobody chose.
            _context.BulkUpdate( groups.Where( g => g.GroupType.Guid != _directMessageType && g.GroupType.Guid != _sharedChannelType
                    && g.IsChatEnabledOverride == true && !_groupIds.Contains( g.Id ) ),
                g => new Group { IsChatEnabledOverride = null } );

            _context.BulkUpdate( groups.Where( g => _groupIds.Contains( g.Id ) && g.IsChatEnabledOverride != true ),
                g => new Group { IsChatEnabledOverride = true } );

            _context.ExecuteAfterCommit( () =>
            {
                GroupTypeCache.Clear();
                GroupCache.Clear();
            } );

            AddAdministrator( by );
        }

        /// <summary>
        /// Who becomes a Chat Administrator, or null where nobody has to.
        /// </summary>
        private int? AdministratorToAdd( Group administrators, Person by )
        {
            if ( administrators == null || IsRunBySync( administrators ) )
            {
                return null;
            }

            var memberIds = ActiveMembers( administrators ).Select( m => m.PersonId ).ToList();
            var personId = _setup.AdministratorPersonId ?? ( memberIds.Any() ? ( int? ) null : by.Id );

            return personId.HasValue && !memberIds.Contains( personId.Value ) ? personId : null;
        }

        private void AddAdministrator( Person by )
        {
            var administrators = AdministratorsGroup();
            var toAdd = AdministratorToAdd( administrators, by );
            if ( !toAdd.HasValue )
            {
                return;
            }

            var personId = toAdd.Value;

            var roleId = administrators.GroupType.DefaultGroupRoleId
                ?? new GroupTypeRoleService( _context ).Queryable().Where( r => r.GroupTypeId == administrators.GroupTypeId ).OrderBy( r => r.IsLeader ).ThenBy( r => r.Order ).Select( r => r.Id ).First();
            var service = new GroupMemberService( _context );

            // Somebody who left the group is still in it, inactive, and it takes nobody twice.
            var member = service.Queryable( true ).FirstOrDefault( m => m.GroupId == administrators.Id && m.PersonId == personId && m.GroupRoleId == roleId && !m.IsArchived )
                ?? service.AddOrRestoreGroupMember( administrators, personId, roleId );

            member.GroupMemberStatus = GroupMemberStatus.Active;
            _context.SaveChanges();
        }

        #endregion Methods

        #region Queries

        /// <summary>
        /// The groups that are rooms once this is saved. The same rule as the full copy's.
        /// </summary>
        private IQueryable<Group> Rooms()
        {
            return ChoosableGroups().Where( g => _groupIds.Contains( g.Id )
                || ( _typeIds.Contains( g.GroupTypeId ) && ( g.IsChatEnabledOverride ?? true ) ) );
        }

        private IQueryable<int> PeopleIn( IQueryable<Group> rooms )
        {
            return new GroupMemberService( _context ).Queryable( true )
                .Where( m => m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived && rooms.Any( g => g.Id == m.GroupId ) )
                .Select( m => m.PersonId )
                .Distinct();
        }

        /// <summary>
        /// The groups that may be a room: not a conversation, and none that chat itself runs on.
        /// </summary>
        private IQueryable<Group> ChoosableGroups()
        {
            return new GroupService( _context ).AsNoFilter()
                .Where( g => g.IsActive && !g.IsArchived && g.GroupType.Guid != _directMessageType && !_systemGroups.Contains( g.Guid ) );
        }

        /// <summary>
        /// The group types an organization chooses from: not the two that chat makes groups of itself.
        /// </summary>
        private IQueryable<GroupType> OrdinaryTypes()
        {
            return new GroupTypeService( _context ).Queryable().Where( t => t.Guid != _directMessageType && t.Guid != _sharedChannelType );
        }

        private IQueryable<GroupType> LeftoverTypes()
        {
            return OrdinaryTypes().Where( t => t.IsChatAllowed && t.IsChatEnabledForAllGroups );
        }

        private IQueryable<Group> LeftoverGroups()
        {
            return ChoosableGroups().Where( g => g.GroupType.IsChatAllowed
                && ( g.GroupType.Guid == _sharedChannelType
                    ? g.IsChatEnabledOverride ?? g.GroupType.IsChatEnabledForAllGroups
                    : g.IsChatEnabledOverride == true && !g.GroupType.IsChatEnabledForAllGroups ) );
        }

        private Group AdministratorsGroup()
        {
            var guid = Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid();

            return new GroupService( _context ).Queryable().Include( g => g.GroupType ).FirstOrDefault( g => g.Guid == guid );
        }

        private IQueryable<GroupMember> ActiveMembers( Group group )
        {
            var groupId = group?.Id ?? 0;

            return new GroupMemberService( _context ).Queryable( true ).Where( m => m.GroupId == groupId && m.GroupMemberStatus == GroupMemberStatus.Active && !m.IsArchived );
        }

        private bool IsRunBySync( Group group )
        {
            var groupId = group?.Id ?? 0;

            return new GroupSyncService( _context ).Queryable().Any( s => s.GroupId == groupId );
        }

        #endregion Queries
    }
}
