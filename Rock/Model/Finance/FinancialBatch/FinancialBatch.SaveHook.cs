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

using Rock.Data;

namespace Rock.Model
{
    public partial class FinancialBatch
    {
        /// <summary>
        /// Save hook implementation for <see cref="FinancialBatch"/>.
        /// </summary>
        /// <seealso cref="Rock.Data.EntitySaveHook{TEntity}" />
        internal class SaveHook : EntitySaveHook<FinancialBatch>
        {
            /// <summary>
            /// Called before the save operation is executed.
            /// </summary>
            protected override void PreSave()
            {
                if ( State == EntityContextState.Modified )
                {
                    EnsureReopenIsAuthorized();
                }

                base.PreSave();
            }

            /// <summary>
            /// Throws when the current person reopens a closed batch without the ReopenBatch action. Saves with no
            /// current person, such as jobs, are allowed.
            /// </summary>
            private void EnsureReopenIsAuthorized()
            {
                var originalStatus = Entry.OriginalValues[nameof( FinancialBatch.Status )].ToStringSafe().ConvertToEnum<BatchStatus>();
                var isReopening = originalStatus == BatchStatus.Closed && Entity.Status != BatchStatus.Closed;

                if ( !isReopening )
                {
                    return;
                }

                var currentPersonAliasId = DbContext.GetCurrentPersonAliasId();

                if ( !currentPersonAliasId.HasValue )
                {
                    return;
                }

                var person = new PersonAliasService( RockContext ).GetPerson( currentPersonAliasId.Value );

                if ( person != null && !Entity.IsAuthorized( "ReopenBatch", person ) )
                {
                    throw new UnauthorizedAccessException( "User is not authorized to reopen a closed batch" );
                }
            }
        }
    }
}
