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
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Web.Cache;

namespace Rock.Jobs
{
    /// <summary>
    /// Takes the events the chat platform holds for this church and delivers them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A job of its own, apart from the Chat Platform Sync job, because it runs every minute where
    /// the sync runs hourly, and because it delivers what the platform decided rather than sending
    /// Rock's picture of the church. A run that is skipped costs nothing: the events wait on the
    /// platform until a run claims them or they pass their life there.
    /// </para>
    /// <para>
    /// The church turns the missed chat email on and off, and chooses the chat page its links open,
    /// in Chat Configuration, and edits the Chat Missed Messages system communication to change what
    /// it says. While the emails are off, or that communication is missing or inactive, the job still
    /// claims the events and acknowledges them unsent, so turning the emails back on never sends
    /// what waited meanwhile; a missing or inactive communication also warns every run.
    /// </para>
    /// </remarks>
    [DisplayName( "Chat Platform Events" )]
    [Description( "Takes the events the chat platform holds for this organization and delivers them, such as the email for chat messages a person missed while away." )]
    public class ChatPlatformEvents : RockJob
    {
        #region Execute

        /// <inheritdoc />
        public override void Execute()
        {
            var configuration = ChatPlatformConfigurationService.Read();

            // Nothing is claimed until chat can run, so a church that never sets chat up pays one
            // cached settings read a minute.
            if ( configuration.IsSyncKept && configuration.IsDatabaseUnreadable )
            {
                Result = "Nothing was claimed. " + ChatPlatformConfiguration.DatabaseUnreadableSentence;
                throw new RockJobWarningException( Result );
            }

            if ( !configuration.IsOpenToPeople )
            {
                Result = "Nothing was claimed. " + ( configuration.State == ChatState.Paused ? configuration.PausedSentence
                    : configuration.State == ChatState.NotSetUp || configuration.IsEnabledWithoutCredentials ? "Chat is not set up for this organization."
                    : "Chat is closed to people." );
                return;
            }

            ChatPlatformEventHelper.RunReport report;
            using ( var rockContext = new RockContext() )
            {
                report = ChatPlatformEventHelper.Run(
                    rockContext,
                    ChatPlatformSyncHelper.TransportFor( configuration ),
                    new ChatPlatformEventHelper.DeliveryOptions
                    {
                        PointsAttributeGuid = configuration.PointsAttributeGuid,
                        LastResentPointsAttributeGuid = configuration.LastResentPointsAttributeGuid,
                        MinimumAge = configuration.MinimumAge,
                        MayOpenChatPage = ( person, context ) => ChatKeptOut.MayOpenChatPage( person, configuration, context ),
                        OrganizationEmail = GlobalAttributesCache.Get().GetValue( "OrganizationEmail" ),
                        SafeSenderDomains = SafeSenderDomains()
                    } );
            }

            if ( report.IsFailure && ChatPlatformConfigurationService.Read().IsHeldByAnotherRock )
            {
                // Learned from the platform's answer just now. The events are the other Rock's to deliver.
                Result = ChatPlatformConfiguration.HeldByAnotherRockSentence;
                return;
            }

            Result = report.Describe();

            if ( report.IsFailure )
            {
                // Thrown because the scheduler records a failure only from an exception.
                throw new RockJobWarningException( Result );
            }
        }

        #endregion Execute

        #region Sending

        /// <summary>
        /// The domains the church sends its email from, its Safe Sender Domains.
        /// </summary>
        /// <returns>The domains, or none.</returns>
        private static IReadOnlyCollection<string> SafeSenderDomains()
        {
            var domains = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.COMMUNICATION_SAFE_SENDER_DOMAINS.AsGuid() )?.DefinedValues;

            return domains?.Select( v => v.Value ).Where( v => v.IsNotNullOrWhiteSpace() ).ToList() ?? new List<string>();
        }

        #endregion Sending
    }
}
