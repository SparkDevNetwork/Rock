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
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes.Common;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

internal sealed partial class FlexibleDocumentBuilderSkill
{
    #region Tools

    [Description( "Lists the documents of one flexible document model, filtered by its indexed columns, owner, or active state. Rows carry the indexed values but not the JSON payload." )]
    [AgentToolPreamble( "Listing the flexible documents." )]
    [AgentUsage( "modelKey is required; the model's documentation says what each indexed column means, so filter on the column the documentation assigns. Read a row's payload and links with GetFlexibleDocument." )]
    [AgentToolGuid( "271B0AD1-F92E-402C-85DF-964EB9EEB818" )]
    public AgentToolResult ListFlexibleDocuments(
        [Description( "The key of the model whose documents to list, such as 'ProjectChecklist'. Required." )]
        string modelKey,

        [Description( "Only documents whose IndexedText1 equals this value." )]
        string indexedText1 = null,

        [Description( "Only documents whose IndexedText2 equals this value." )]
        string indexedText2 = null,

        [Description( "Only documents whose IndexedInteger1 equals this value." )]
        int? indexedInteger1 = null,

        [Description( "Only documents whose IndexedDecimal1 equals this value." )]
        decimal? indexedDecimal1 = null,

        [Description( "Only documents whose IndexedDate1 equals this value." )]
        DateTime? indexedDate1 = null,

        [Description( "Only documents on behalf of this person, by Person IdKey or Guid." )]
        string ownerPersonIdKey = null,

        [Description( "Only active (true) or only inactive (false) documents. Omit to list both." )]
        bool? isActive = null,

        string cursor = null )
    {
        var helper = new AgentToolHelper( AgentRequestContext, _logger );
        var rockContext = AgentRequestContext.RockContext;

        if ( modelKey.IsNullOrWhiteSpace() )
        {
            helper.AddError( "modelKey is required." );

            return helper.ErrorResult;
        }

        var model = FlexibleDocumentModelCache.GetByKey( modelKey, rockContext );

        if ( model == null || !model.IsAuthorized( Authorization.VIEW, AgentRequestContext.CurrentPerson ) )
        {
            helper.AddError( $"No flexible document model with the key '{modelKey.Trim()}' is available to you." );
            helper.AddInstructions( $"Call {nameof( ListFlexibleDocumentModels )} to see the available models." );

            return helper.ErrorResult;
        }

        var query = new FlexibleDocumentService( rockContext )
            .Queryable()
            .Include( d => d.OwnerPersonAlias.Person )
            .Include( d => d.Category )
            .Where( d => d.FlexibleDocumentModelId == model.Id );

        query = helper.WhereOptionalProperty( query, d => d.IndexedText1, indexedText1 );
        query = helper.WhereOptionalProperty( query, d => d.IndexedText2, indexedText2 );
        query = helper.WhereOptionalProperty( query, d => d.IndexedInteger1, indexedInteger1 );
        query = helper.WhereOptionalProperty( query, d => d.IndexedDecimal1, indexedDecimal1 );
        query = helper.WhereOptionalProperty( query, d => d.IndexedDate1, indexedDate1 );
        query = helper.WhereOptionalProperty( query, d => d.IsActive, isActive );

        if ( ownerPersonIdKey.IsNotNullOrWhiteSpace() )
        {
            var owner = helper.GetRequiredEntity<Model.Person>( ownerPersonIdKey );

            if ( owner != null )
            {
                query = query.Where( d => d.OwnerPersonAlias != null && d.OwnerPersonAlias.PersonId == owner.Id );
            }
        }

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        // The paginator checks VIEW on each document, which resolves through
        // the model, so the page is filtered by the same rules as the model
        // check above.
        var paginator = new CursorPaginator<FlexibleDocument>( AgentRequestContext.CurrentPerson, qry => qry
            .OrderBy( d => d.Order )
            .ThenBy( d => d.Id ) );

        var cursorPage = helper.GetCursorPaginatedItems( query, paginator, cursor );

        var resultPage = cursorPage.WithItems( cursorPage.Items
            .Select( d => CreateDocumentSummaryResult( d, model.Key ) )
            .ToList() );

        var historyPage = cursorPage.WithItems( cursorPage.Items
            .Select( d => KeyNameResult.FromEntity( d ) )
            .ToList() );

        return helper.GetPaginatedResult( resultPage, historyPage );
    }

    #endregion
}
