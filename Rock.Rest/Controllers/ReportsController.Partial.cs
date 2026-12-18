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
using System.Net;
using System.Net.Http;
using System.Web.Http;

using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Rest.Controllers
{
    /// <summary>
    /// Reports REST API
    /// </summary>
    public partial class ReportsController
    {
        /// <inheritdoc/>
        protected override void CheckCanEdit( Report entity )
        {
            base.CheckCanEdit( entity );

            // A stored report is authorized as it is stored,
            // so only a new one needs its category checked here.
            var isNewReport = entity != null && entity.Id == 0;
            if ( isNewReport && IsCategoryCheckRequired( null, entity.CategoryId ) )
            {
                CheckCategoryIsReportCategory( entity.CategoryId.Value );
            }
        }

        /// <inheritdoc/>
        protected override void CheckCanEditAfterUpdate( Report entity )
        {
            base.CheckCanEditAfterUpdate( entity );

            var storedCategoryId = Service.Context.Entry( entity ).Property( r => r.CategoryId ).OriginalValue;
            if ( IsCategoryCheckRequired( storedCategoryId, entity.CategoryId ) )
            {
                CheckCategoryIsReportCategory( entity.CategoryId.Value );
            }
        }

        /// <summary>
        /// Determines whether the category a request puts a report in has to be checked.
        /// </summary>
        /// <param name="storedCategoryId">The category the report is stored in, or <c>null</c> for a new one.</param>
        /// <param name="categoryId">The category the request puts the report in.</param>
        /// <returns><c>true</c> if the request names a category the report is not already stored in; otherwise <c>false</c>.</returns>
        private static bool IsCategoryCheckRequired( int? storedCategoryId, int? categoryId )
        {
            return categoryId.HasValue && categoryId != storedCategoryId;
        }

        /// <summary>
        /// Rejects the request when the category is not a report category.
        /// </summary>
        /// <param name="categoryId">The category the request puts the report in.</param>
        /// <exception cref="HttpResponseException">The category does not exist or belongs to another entity type.</exception>
        private void CheckCategoryIsReportCategory( int categoryId )
        {
            /*
                12/17/26 - JMH

                A report takes its security from its category, so it may only be added to or moved into a report category.
                The category is checked only when a report is added or its category changes,
                so a client that updates other values of a report already stored under another type of category keeps working.

                Reason: Only a report category may hold a report.
            */
            var category = CategoryCache.Get( categoryId );
            var isReportCategory = category != null && category.EntityTypeId == EntityTypeCache.GetId<Report>();
            if ( !isReportCategory )
            {
                var response = ControllerContext.Request.CreateErrorResponse( HttpStatusCode.BadRequest, "Invalid category." );
                throw new HttpResponseException( response );
            }
        }
    }
}
