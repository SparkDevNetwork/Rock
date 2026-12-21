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

using System.Collections.Generic;
using System.Linq;

using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.AI.Agent
{
    /// <summary>
    /// Keeps the groups behind chat's direct messages out of the AI skills.
    /// Each one is a private conversation: its title and members are nobody
    /// else's business, and adding someone to the group gives that person the
    /// conversation. Group security does not protect them, since it lets
    /// staff see and manage groups.
    /// </summary>
    internal static class DirectMessageGroups
    {
        /// <summary>
        /// Checks if the entity is a direct message group, one of its members,
        /// or the group type of direct messages.
        /// </summary>
        /// <param name="entity">The entity to check. May be <c>null</c>.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns><c>true</c> if no skill may show or change the entity.</returns>
        public static bool IsDirectMessage( IEntity entity, RockContext rockContext )
        {
            int? groupTypeId;

            switch ( entity )
            {
                case Group group:
                    groupTypeId = group.GroupTypeId;
                    break;

                case GroupMember groupMember:
                    groupTypeId = groupMember.GroupTypeId;
                    break;

                case GroupType groupType:
                    groupTypeId = groupType.Id;
                    break;

                default:
                    return false;
            }

            return groupTypeId == GetGroupTypeId( rockContext );
        }

        /// <summary>
        /// Leaves direct message groups out of the query.
        /// </summary>
        /// <param name="groups">The groups to filter.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns>The query without direct message groups.</returns>
        public static IQueryable<Group> ExceptDirectMessages( this IQueryable<Group> groups, RockContext rockContext )
        {
            var directMessageTypeId = GetGroupTypeId( rockContext );

            return directMessageTypeId.HasValue
                ? groups.Where( g => g.GroupTypeId != directMessageTypeId.Value )
                : groups;
        }

        /// <summary>
        /// Leaves the members of direct message groups out of the query.
        /// </summary>
        /// <param name="groupMembers">The group members to filter.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns>The query without members of direct message groups.</returns>
        public static IQueryable<GroupMember> ExceptDirectMessages( this IQueryable<GroupMember> groupMembers, RockContext rockContext )
        {
            var directMessageTypeId = GetGroupTypeId( rockContext );

            return directMessageTypeId.HasValue
                ? groupMembers.Where( gm => gm.GroupTypeId != directMessageTypeId.Value )
                : groupMembers;
        }

        /// <summary>
        /// Leaves the group type of direct messages out of the list.
        /// </summary>
        /// <param name="groupTypes">The group types to filter.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns>The group types without the one of direct messages.</returns>
        public static IEnumerable<GroupTypeCache> ExceptDirectMessages( this IEnumerable<GroupTypeCache> groupTypes, RockContext rockContext )
        {
            var directMessageTypeId = GetGroupTypeId( rockContext );

            return groupTypes.Where( gt => gt.Id != directMessageTypeId );
        }

        /// <summary>
        /// Leaves direct message groups and their members out of a query whose
        /// type of record is only known when it runs.
        /// </summary>
        /// <param name="entities">The records to filter.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns>The query without direct message groups or their members.</returns>
        public static IQueryable<IEntity> ExceptDirectMessages( this IQueryable<IEntity> entities, RockContext rockContext )
        {
            switch ( entities )
            {
                case IQueryable<Group> groups:
                    return groups.ExceptDirectMessages( rockContext );

                case IQueryable<GroupMember> groupMembers:
                    return groupMembers.ExceptDirectMessages( rockContext );

                default:
                    return entities;
            }
        }

        /// <summary>
        /// Gets the Ids of the direct message groups, or of their members, for
        /// results that carry nothing but the Id of a record.
        /// </summary>
        /// <param name="entityTypeId">The type of record the results are.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns>The Ids to leave out, which is empty for any other type of record.</returns>
        public static HashSet<int> GetIds( int? entityTypeId, RockContext rockContext )
        {
            var directMessageTypeId = GetGroupTypeId( rockContext );

            if ( !directMessageTypeId.HasValue )
            {
                return new HashSet<int>();
            }

            // Archived groups and members are included, since a report can include them.
            if ( entityTypeId == EntityTypeCache.Get<Group>( true, rockContext ).Id )
            {
                return new HashSet<int>( new GroupService( rockContext ).AsNoFilter()
                    .Where( g => g.GroupTypeId == directMessageTypeId.Value )
                    .Select( g => g.Id ) );
            }

            if ( entityTypeId == EntityTypeCache.Get<GroupMember>( true, rockContext ).Id )
            {
                return new HashSet<int>( new GroupMemberService( rockContext ).AsNoFilter()
                    .Where( gm => gm.GroupTypeId == directMessageTypeId.Value )
                    .Select( gm => gm.Id ) );
            }

            return new HashSet<int>();
        }

        private static int? GetGroupTypeId( RockContext rockContext )
        {
            return GroupTypeCache.Get( SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid(), rockContext )?.Id;
        }
    }
}
