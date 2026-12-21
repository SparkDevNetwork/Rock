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
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Microsoft.Extensions.Logging;

using Rock.AI.Agent.Annotations;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Utility;

namespace Rock.AI.Agent.Skills;

[Description( "This skill provides access to attendance related data." )]
[AgentUsage( "The term 'room' is synonymous with 'location' for attendance data." )]
[AgentSkillGuid( "79beff06-9ae4-402e-a29a-9f2d0c53a592" )]
[EntityTypeGuid( "7b6a564f-49bf-4005-9173-97d97e3da02c" )]
internal sealed partial class AttendanceSkill : AgentSkillComponent
{
    #region Fields

    /// <summary>
    /// The logger for this instance.
    /// </summary>
    private readonly ILogger _logger;

    #endregion

    #region Constructors

    /// <summary>
    /// The constructor for the Attendance Skill.
    /// </summary>
    /// <param name="logger">Logger for diagnostics and error reporting.</param>
    public AttendanceSkill( ILogger<AttendanceSkill> logger )
    {
        _logger = logger ?? throw new ArgumentNullException( nameof( logger ) );
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets the names of the groups the current person can view, keyed by
    /// group Id. Archived groups are included.
    /// </summary>
    /// <param name="groupIds">The Ids of the groups to check.</param>
    /// <returns>A dictionary of group names keyed by Id, for only the groups the current person can view.</returns>
    private Dictionary<int, string> GetViewableGroupNames( List<int> groupIds )
    {
        /*
            12/14/2026 - ZK

            Load the groups from the database with AsNoFilter() instead of
            GroupCache.GetMany(). Group has a global filter that hides archived
            groups, so GetMany() only returned an archived group if it was
            already cached. That left archived groups out of the attendance
            results, or crashed the summary when a group made it into the
            counts but not into the name lookup. Every group, archived or not,
            still has to pass the VIEW check.

            Reason: Attendance in archived groups should still be counted.
        */
        var currentPerson = AgentRequestContext.CurrentPerson;
        var personActiveRoleIdsByGroupId = GetPersonActiveRoleIdsByGroupId( currentPerson, groupIds );

        return new GroupService( AgentRequestContext.RockContext )
            .AsNoFilter()
            .ExceptDirectMessages( AgentRequestContext.RockContext )
            .AsNoTracking()
            .Where( g => groupIds.Contains( g.Id ) )
            .ToList()
            .Where( g => g.IsAuthorized( Authorization.VIEW, currentPerson, personActiveRoleIdsByGroupId ) )
            .ToDictionary( g => g.Id, g => g.Name );
    }

    /// <summary>
    /// Gets the person's active group member role ids for the specified
    /// groups, keyed by GroupId, using a single query. This lets the VIEW
    /// check run on many groups without a database query for each one.
    /// </summary>
    /// <param name="currentPerson">The person whose memberships are loaded. May be <c>null</c>.</param>
    /// <param name="groupIds">The Ids of the groups to include.</param>
    /// <returns>The active role ids keyed by GroupId, or an empty dictionary when there is no person.</returns>
    private Dictionary<int, List<int>> GetPersonActiveRoleIdsByGroupId( Rock.Model.Person currentPerson, List<int> groupIds )
    {
        if ( currentPerson == null )
        {
            return new Dictionary<int, List<int>>();
        }

        return new GroupMemberService( AgentRequestContext.RockContext )
            .Queryable()
            .AsNoTracking()
            .Where( m => m.PersonId == currentPerson.Id
                && groupIds.Contains( m.GroupId )
                && m.GroupMemberStatus == GroupMemberStatus.Active )
            .Select( m => new { m.GroupId, m.GroupRoleId } )
            .ToList()
            .GroupBy( m => m.GroupId )
            .ToDictionary( g => g.Key, g => g.Select( m => m.GroupRoleId ).ToList() );
    }

    /// <summary>
    /// Validates the optional group IdKey parameter. Records an error on the
    /// helper if the group does not exist or the current person cannot view
    /// it. Archived groups are allowed.
    /// </summary>
    /// <param name="helper">The helper that will record any error.</param>
    /// <param name="groupIdKey">The IdKey of the requested group, or <c>null</c> if no group was requested.</param>
    private void ValidateOptionalGroupIdKey( AgentToolHelper helper, string groupIdKey )
    {
        if ( groupIdKey.IsNullOrWhiteSpace() )
        {
            return;
        }

        // An IdKey that can't be decoded has already been reported by
        // WhereOptionalIdKey().
        var groupId = IdHasher.Instance.GetId( groupIdKey );

        if ( !groupId.HasValue )
        {
            return;
        }

        if ( !GetViewableGroupNames( [groupId.Value] ).ContainsKey( groupId.Value ) )
        {
            helper.AddError( $"The {nameof( groupIdKey )} is not valid." );
        }
    }

    #endregion
}
