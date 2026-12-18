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

using System.ComponentModel;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class EventCalendarSkill
{
    #region Tool(s)

    [Description( "Retrieves the audiences that an event item can be assigned to." )]
    [AgentToolGuid( "B71CCFD6-756F-40AB-8A09-0902757415AD" )]
    public AgentToolResult LookupEventAudiences()
    {
        var audiences = DefinedTypeCache.Get( SystemGuid.DefinedType.MARKETING_CAMPAIGN_AUDIENCE_TYPE.AsGuid() )
            ?.DefinedValues
            .Where( dv => dv.IsActive )
            .OrderBy( dv => dv.Order )
            .ThenBy( dv => dv.Value )
            .Select( dv => KeyNameResult.FromCache( dv ) )
            .ToList();

        if ( audiences == null || audiences.Count == 0 )
        {
            return NoData().WithInstructions( "There are no active event audiences." );
        }

        return Success( audiences ).WithHistoryKey( "event-audiences" );
    }

    #endregion
}
