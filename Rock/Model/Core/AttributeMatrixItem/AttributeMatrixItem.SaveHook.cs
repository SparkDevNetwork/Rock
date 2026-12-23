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

using Rock.Data;

namespace Rock.Model
{
    public partial class AttributeMatrixItem
    {
        /// <summary>
        /// Save hook implementation for <see cref="AttributeMatrixItem"/>.
        /// </summary>
        internal class SaveHook : EntitySaveHook<AttributeMatrixItem>
        {
            /// <summary>
            /// Method that will be called on an entity immediately before the item is saved by context.
            /// </summary>
            protected override void PreSave()
            {
                // The template always comes from the matrix, so get it again when
                // an existing item is moved to another matrix.
                var isMatrixChanged = State == EntityContextState.Modified
                    && Entity.AttributeMatrixId != ( int ) OriginalValues[nameof( Entity.AttributeMatrixId )];

                if ( State == EntityContextState.Added || isMatrixChanged )
                {
                    if ( Entity.AttributeMatrixId != 0 )
                    {
                        Entity.AttributeMatrixTemplateId = new AttributeMatrixService( RockContext ).GetSelect( Entity.AttributeMatrixId, am => am.AttributeMatrixTemplateId );
                    }
                }

                base.PreSave();
            }
        }
    }
}
