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

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Web;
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
    /// The church turns the missed chat email off by making this job or the Chat Missed Messages
    /// system communication inactive, and edits that communication to change what it says.
    /// </para>
    /// </remarks>
    [DisplayName( "Chat Platform Events" )]
    [Description( "Takes the events the chat platform holds for this church and delivers them, such as the email for chat messages a person missed while away." )]

    [LinkedPage( "Chat Page",
        Description = "The page that holds the chat block. Every link in a missed chat email opens this page, at the message or at Chat settings.",
        IsRequired = false,
        Key = AttributeKey.ChatPage,
        Order = 0 )]
    public class ChatPlatformEvents : RockJob
    {
        #region Attribute Keys

        private static class AttributeKey
        {
            public const string ChatPage = "ChatPage";
        }

        #endregion Attribute Keys

        #region Execute

        /// <inheritdoc />
        public override void Execute()
        {
            var configuration = ChatPlatformConfigurationService.Read();

            // Nothing is claimed until chat can run, so a church that never sets chat up pays one
            // cached settings read a minute.
            if ( !configuration.IsConfigured )
            {
                Result = "Nothing was claimed. Chat is not set up for this church.";
                return;
            }

            var chatPageUrl = ChatPageUrl( GetAttributeValue( AttributeKey.ChatPage ), GlobalAttributesCache.Get().GetValue( "PublicApplicationRoot" ) );
            if ( chatPageUrl == null )
            {
                // Claimed events would be sent with no link to open, so they are left on the platform.
                Result = "Nothing was claimed. Choose this job's Chat Page, the page every missed chat email links to.";
                throw new RockJobWarningException( Result );
            }

            ChatPlatformEventHelper.RunReport report;
            using ( var rockContext = new RockContext() )
            {
                report = ChatPlatformEventHelper.Run(
                    rockContext,
                    ChatPlatformSyncHelper.TransportFor( configuration ),
                    new ChatPlatformEventHelper.DeliveryOptions
                    {
                        ReadChatPageUrl = () => chatPageUrl,
                        OrganizationEmail = GlobalAttributesCache.Get().GetValue( "OrganizationEmail" ),
                        SafeSenderDomains = SafeSenderDomains()
                    } );
            }

            Result = report.Describe();

            if ( report.IsFailure )
            {
                // Thrown because the scheduler records a failure only from an exception.
                throw new RockJobWarningException( Result );
            }
        }

        #endregion Execute

        #region Links

        /// <summary>
        /// The chat page's absolute address, or null where no page is chosen or the public address
        /// is not set.
        /// </summary>
        /// <param name="linkedPageValue">The Chat Page attribute's value.</param>
        /// <param name="publicApplicationRoot">The public address of this Rock.</param>
        /// <returns>The address, or null.</returns>
        internal static string ChatPageUrl( string linkedPageValue, string publicApplicationRoot )
        {
            if ( linkedPageValue.IsNullOrWhiteSpace() || publicApplicationRoot.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var pageReference = new PageReference( linkedPageValue );
            if ( !pageReference.IsValid )
            {
                return null;
            }

            return publicApplicationRoot.TrimEnd( '/' ) + "/" + pageReference.BuildUrl().TrimStart( '/' );
        }

        /// <summary>
        /// The domains the church sends its email from, its Safe Sender Domains.
        /// </summary>
        /// <returns>The domains, or none.</returns>
        private static IReadOnlyCollection<string> SafeSenderDomains()
        {
            var domains = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.COMMUNICATION_SAFE_SENDER_DOMAINS.AsGuid() )?.DefinedValues;

            return domains?.Select( v => v.Value ).Where( v => v.IsNotNullOrWhiteSpace() ).ToList() ?? new List<string>();
        }

        #endregion Links
    }
}
