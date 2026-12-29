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
    /// RegistrationTemplates REST API
    /// </summary>
    public partial class RegistrationTemplatesController
    {
        /// <inheritdoc/>
        protected override void CheckCanEdit( RegistrationTemplate entity )
        {
            base.CheckCanEdit( entity );

            // A stored registration template is authorized as it is stored,
            // so only a new one needs its category checked here.
            var isNewTemplate = entity != null && entity.Id == 0;
            if ( isNewTemplate && IsCategoryCheckRequired( null, entity.CategoryId ) )
            {
                CheckCategoryIsRegistrationTemplateCategory( entity.CategoryId.Value );
            }
        }

        /// <inheritdoc/>
        protected override void CheckCanEditAfterUpdate( RegistrationTemplate entity )
        {
            base.CheckCanEditAfterUpdate( entity );

            var storedCategoryId = Service.Context.Entry( entity ).Property( t => t.CategoryId ).OriginalValue;
            if ( IsCategoryCheckRequired( storedCategoryId, entity.CategoryId ) )
            {
                CheckCategoryIsRegistrationTemplateCategory( entity.CategoryId.Value );
            }
        }

        /// <summary>
        /// Determines whether the category a request puts a registration template in has to be checked.
        /// </summary>
        /// <param name="storedCategoryId">The category the registration template is stored in, or <c>null</c> for a new one.</param>
        /// <param name="categoryId">The category the request puts the registration template in.</param>
        /// <returns><c>true</c> if the request names a category the registration template is not already stored in; otherwise <c>false</c>.</returns>
        private static bool IsCategoryCheckRequired( int? storedCategoryId, int? categoryId )
        {
            return categoryId.HasValue && categoryId != storedCategoryId;
        }

        /// <summary>
        /// Rejects the request when the category is not a registration template category.
        /// </summary>
        /// <param name="categoryId">The category the request puts the registration template in.</param>
        /// <exception cref="HttpResponseException">The category does not exist or belongs to another entity type.</exception>
        private void CheckCategoryIsRegistrationTemplateCategory( int categoryId )
        {
            /*
                12/16/26 - JMH

                A registration template takes its security from its category, so Edit on a category
                of another entity type, such as a workflow category that staff can edit, must not
                allow a registration template to be added to it or moved into it. The category is
                only checked when a template is added or its category changes, so a client that
                updates other values of a template already stored under another type of category
                keeps working.

                Reason: Edit on a category of another type must not allow adding a registration template to it.
            */
            var category = CategoryCache.Get( categoryId );
            var isRegistrationTemplateCategory = category != null && category.EntityTypeId == EntityTypeCache.GetId<RegistrationTemplate>();
            if ( !isRegistrationTemplateCategory )
            {
                var response = ControllerContext.Request.CreateErrorResponse( HttpStatusCode.BadRequest, "Invalid category." );
                throw new HttpResponseException( response );
            }
        }
    }
}
