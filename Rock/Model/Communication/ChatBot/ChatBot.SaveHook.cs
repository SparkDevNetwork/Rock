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
    public partial class ChatBot
    {
        /// <summary>
        /// Save hook implementation for <see cref="ChatBot"/>.
        /// </summary>
        /// <seealso cref="Rock.Data.EntitySaveHook{TEntity}" />
        internal class SaveHook : EntitySaveHook<ChatBot>
        {
            /// <summary>
            /// Called before the save operation is executed.
            /// </summary>
            protected override void PreSave()
            {
                // Every post the bot ever made is under its person's alias, and chat keeps the
                // session and direct message refusals on that person alone. Moving the bot to
                // another person would hand a real person's name to its old posts, or turn a real
                // person into one nobody may message, so the person is fixed once the bot exists.
                if ( State == EntityContextState.Modified && IsPersonChanged( OriginalValues[nameof( PersonId )], Entity.PersonId ) )
                {
                    throw new InvalidOperationException( "A chat bot's person cannot be changed." );
                }

                base.PreSave();
            }
        }

        /// <summary>
        /// Whether a save would move the bot to another person.
        /// </summary>
        /// <param name="originalPersonId">The person the bot had when it was read, as the context recorded it.</param>
        /// <param name="personId">The person it is being saved with.</param>
        /// <returns><c>true</c> where the person differs.</returns>
        internal static bool IsPersonChanged( object originalPersonId, int personId )
        {
            return originalPersonId?.ToString().AsIntegerOrNull() != personId;
        }
    }
}
