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
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

namespace Rock.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// Erasing one person's chat data, and the list of those erased, under Rock's sync credential.
    /// </summary>
    /// <remarks>
    /// The platform takes the call and erases in the background. It does not ask who may do this:
    /// the caller checks that.
    /// </remarks>
    public static partial class ChatPlatformSyncHelper
    {
        internal sealed partial class PlatformClient
        {
            private const string ErasePersonPath = "/rest/v1/rpc/chat_erase_person";

            private const string ErasedPeoplePath = "/rest/v1/rpc/chat_erased_people";

            /// <summary>
            /// Lists the erasures under way and those of the last 90 days, newest first.
            /// </summary>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The erasures, or null where the platform gave no list. Never an exception.</returns>
            public async Task<List<ChatErasure>> ReadErasuresAsync( CancellationToken cancellationToken )
            {
                var answer = await PostAsync( ErasedPeoplePath, new JObject(), cancellationToken ).ConfigureAwait( false );
                var erasures = ( answer.Body as JArray )?.Select( row => ReadErasure( row as JObject ) ).ToList();

                // A list shown in part would read as somebody not being erased.
                return erasures?.Contains( null ) == true ? null : erasures;
            }

            /// <summary>
            /// Asks the platform to erase one person's chat data. Asked again, it starts again.
            /// </summary>
            /// <param name="primaryAlias">The person's primary alias.</param>
            /// <param name="aliases">Every alias Rock has for them. The platform refuses where it knows another.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>
            /// The erasure that began, or the code the platform refused with, which means that nothing
            /// changed. Neither means that no answer came and it may have begun. Never an exception.
            /// </returns>
            public async Task<(ChatErasure Erasure, string RefusalCode)> ErasePersonAsync( Guid primaryAlias, IEnumerable<Guid> aliases, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_person"] = primaryAlias.ToString( "D" ),
                    ["p_aliases"] = new JArray( aliases.Select( alias => alias.ToString( "D" ) ) )
                };

                var answer = await PostAsync( ErasePersonPath, request, cancellationToken ).ConfigureAwait( false );

                // Only the platform's own codes undo the call whole. A gateway that stopped waiting
                // also answers with a message, and proves nothing.
                var isRefusedByPlatform = answer.RefusalCode?.StartsWith( "rpc." ) == true || answer.RefusalCode?.StartsWith( "sync." ) == true;

                return (ReadErasure( answer.Body as JObject ), isRefusedByPlatform ? answer.RefusalCode : null);
            }

            /// <summary>
            /// One erasure as the platform writes it, or null where it is not one.
            /// </summary>
            private static ChatErasure ReadErasure( JObject row )
            {
                var personAlias = ReadGuid( row?["person_alias_guid"] );

                return personAlias.HasValue
                    ? new ChatErasure { PersonAlias = personAlias.Value, FinishedAt = ReadTime( row["finished_at"] ) }
                    : null;
            }
        }

        /// <summary>
        /// The erasing of one person's chat data.
        /// </summary>
        internal sealed class ChatErasure
        {
            /// <summary>
            /// The primary alias the person had when it was asked for.
            /// </summary>
            public Guid PersonAlias { get; set; }

            /// <summary>
            /// When everything was gone, or null while it is under way.
            /// </summary>
            public DateTimeOffset? FinishedAt { get; set; }
        }
    }
}
