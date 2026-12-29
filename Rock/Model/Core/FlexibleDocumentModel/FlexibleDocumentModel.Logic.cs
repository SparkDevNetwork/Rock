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
using System.Data.Entity;

using Rock.Web.Cache;

namespace Rock.Model
{
    public partial class FlexibleDocumentModel : ICacheable
    {
        #region Methods

        /// <summary>
        /// Gets the structured contract stored in <see cref="Documentation"/>.
        /// </summary>
        /// <returns>
        /// The parsed <see cref="FlexibleDocumentModelDocumentation"/>, or
        /// <c>null</c> when the column holds prose written before the
        /// structured contract existed, in which case callers render
        /// <see cref="Documentation"/> as plain text.
        /// </returns>
        public FlexibleDocumentModelDocumentation GetDocumentation()
        {
            return FlexibleDocumentModelDocumentation.Parse( Documentation );
        }

        #endregion Methods

        #region ICacheable

        /// <summary>
        /// Gets the cache object associated with this entity.
        /// </summary>
        /// <returns>The <see cref="FlexibleDocumentModelCache"/> for this model.</returns>
        public IEntityCache GetCacheObject()
        {
            return FlexibleDocumentModelCache.Get( this.Id );
        }

        /// <summary>
        /// Updates any cached information after this entity is saved, so a model
        /// changed by any caller (the agent tools, a Lava entity command, or an
        /// administrator) is reflected on every web farm node.
        /// </summary>
        /// <param name="entityState">The state of the entity after the save.</param>
        /// <param name="dbContext">The context the save ran in.</param>
        public void UpdateCache( EntityState entityState, Rock.Data.DbContext dbContext )
        {
            FlexibleDocumentModelCache.UpdateCachedEntity( this.Id, entityState );
        }

        #endregion ICacheable
    }
}
