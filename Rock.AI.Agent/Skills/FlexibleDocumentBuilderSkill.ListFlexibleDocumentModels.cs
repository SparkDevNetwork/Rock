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
using Rock.Data;
using Rock.Model;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class FlexibleDocumentBuilderSkill
{
    #region Tools

    [Description( "Lists the flexible document models the current person can view, with a document count for each, so an existing model can be reused instead of duplicated." )]
    [AgentToolPreamble( "Listing the flexible document models." )]
    [AgentUsage( "Call this before creating a model. Read a candidate in full with GetFlexibleDocumentModel and reuse it only when its documentation and audiences fit the feature." )]
    [AgentToolGuid( "9903408F-7012-4CA6-B3D2-1B2F2B2F2329" )]
    public AgentToolResult ListFlexibleDocumentModels(
        [Description( "Text the model key must contain, matched case-insensitively. Omit to list every model." )]
        string partialKey = null,

        [Description( "Whether to list only active (true) or only inactive (false) models. Omit to list both." )]
        bool? isActive = null,

        string cursor = null )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );
        var rockContext = AgentRequestContext.RockContext;

        var query = new FlexibleDocumentModelService( rockContext ).Queryable();

        if ( partialKey.IsNotNullOrWhiteSpace() )
        {
            var trimmedKey = partialKey.Trim();
            query = query.Where( m => m.Key.Contains( trimmedKey ) );
        }

        query = helper.WhereOptionalProperty( query, m => m.IsActive, isActive );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        var paginator = new CursorPaginator<FlexibleDocumentModel>( AgentRequestContext.CurrentPerson, qry => qry
            .OrderBy( m => m.Key )
            .ThenBy( m => m.Id ) );

        var cursorPage = helper.GetCursorPaginatedItems( query, paginator, cursor );

        // Counts are read live rather than cached: they change with every
        // document write and are cheap for one page of models.
        var documentCounts = GetDocumentCounts( rockContext, cursorPage.Items.Select( m => m.Id ).ToList() );

        var resultPage = cursorPage.WithItems( cursorPage.Items
            .Select( m => CreateModelSummaryResult( m, documentCounts.GetValueOrDefault( m.Id, 0 ) ) )
            .ToList() );

        var historyPage = cursorPage.WithItems( cursorPage.Items
            .Select( m => new KeyNameResult( m.Id, m.Guid, m.Key ) )
            .ToList() );

        return helper.GetPaginatedResult( resultPage, historyPage );
    }

    #endregion
}
