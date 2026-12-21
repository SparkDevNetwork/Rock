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
using System.Linq;

using Rock.Data;
using Rock.Model;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Deletes what Rock's assistant kept of its conversations about chat. Its answers, its summaries
    /// and the name it gives a conversation repeat words from chat, which Rock itself does not keep.
    /// </summary>
    internal static class ChatAssistantSessionHelper
    {
        /// <summary>
        /// The Guid of the agent Rock's assistant uses chat with.
        /// </summary>
        internal const string AgentGuid = "76A5242D-A5C4-4F95-AF09-921D05494D97";

        /// <summary>
        /// The Guid of the assistant's page, the one place it uses chat from.
        /// </summary>
        internal const string PageGuid = "D84127AE-20C3-4737-99E9-E795F2699268";

        /// <summary>
        /// Deletes the conversations that began more than a day ago, with everything in them. It
        /// counts from the start and not from the last word, so that one kept going for a week does
        /// not keep its first answer for a week.
        /// </summary>
        /// <param name="rockContext">The context to delete with.</param>
        /// <param name="now">The church's time.</param>
        /// <returns>How many conversations were deleted.</returns>
        internal static int DeleteOldSessions( RockContext rockContext, DateTime now )
        {
            // The database deletes each conversation's messages with it.
            return rockContext.BulkDelete( OldSessions( rockContext, now ) );
        }

        /// <summary>
        /// The conversations <see cref="DeleteOldSessions"/> deletes.
        /// </summary>
        /// <param name="rockContext">The context to read with.</param>
        /// <param name="now">The church's time.</param>
        /// <returns>The conversations.</returns>
        internal static IQueryable<AIAgentSession> OldSessions( RockContext rockContext, DateTime now )
        {
            var agentGuid = AgentGuid.AsGuid();
            var oldest = now.AddDays( -1 );

            return new AIAgentSessionService( rockContext ).Queryable()
                .Where( s => s.AIAgent.Guid == agentGuid && s.StartDateTime < oldest );
        }
    }
}
