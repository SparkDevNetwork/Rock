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
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Threading;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Model;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// The church's own settings for chat. Chat is switched on from Spark Connected
    /// Services rather than here, so a church that has not done that sees how to,
    /// and nothing else.
    /// </summary>

    [DisplayName( "Chat Configuration" )]
    [Category( "Communication > Chat" )]
    [Description( "Settings for chat: who is visible to whom, who may be messaged, the youngest age that may take part, the badges members carry, and the missed message email." )]
    [SupportedSiteTypes( SiteType.Web )]

    [Rock.SystemGuid.EntityTypeGuid( "4E1EF8E8-8984-47EA-A6FC-31125C3B6153" )]
    [Rock.SystemGuid.BlockTypeGuid( "D5BE6AAE-70A2-4021-93F7-DD66A09B08CB" )]
    public class ChatConfiguration : RockBlockType
    {
        #region Keys

        private static class NavigationUrlKey
        {
            public const string ParentPage = "ParentPage";
        }

        /// <summary>
        /// Where chat is enabled. Not a page reference the administrator can repoint,
        /// because there is exactly one place this can happen.
        /// </summary>
        private const string ConnectedServicesRoute = "~/admin/settings/spark-connected-services";

        #endregion Keys

        #region RockBlockType Implementation

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var configuration = ChatPlatformConfigurationService.Read();

            var box = new ChatConfigurationInitializationBox
            {
                IsChatConfigured = configuration.AreSettingsShown,
                IsEditable = BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ),
                IsCredentialUnreadable = configuration.IsEnabledWithoutCredentials,
                IsOnAnotherDatabase = configuration.IsOnAnotherDatabase,
                IsRestoredFromBackup = configuration.IsPausedAfterRestore,
                MayConfirmRock = IsRockAdministrator(),
                ConnectedServicesUrl = RequestContext.ResolveRockUrl( ConnectedServicesRoute ),
                ReportsUrl = GetReportsUrl(),
                NavigationUrls = new System.Collections.Generic.Dictionary<string, string>
                {
                    [NavigationUrlKey.ParentPage] = this.GetParentPageUrl()
                }
            };

            if ( configuration.AreSettingsShown )
            {
                var bag = ToScreenBag( configuration );
                var person = GetCurrentPerson();
                if ( BlockCache.IsAuthorized( Authorization.EDIT, person ) )
                {
                    bag.ArePointsEnabled = PointsSetting( configuration, null );
                }
                else
                {
                    bag.PointsUnavailableReason = "You need permission to edit chat settings.";
                }

                box.Configuration = bag;
            }

            return box;
        }

        #endregion RockBlockType Implementation

        #region Block Actions

        /// <summary>
        /// Lets a Rock administrator end a person's desktop logins without ending their browser sessions.
        /// </summary>
        [BlockAction]
        public BlockActionResult EndDesktopSignIns( Guid personGuid )
        {
            if ( !BlockCache.IsAuthorized( Authorization.ADMINISTRATE, RequestContext.CurrentPerson ) || !IsRockAdministrator() )
            {
                return ActionForbidden( "You are not authorized to end desktop sign-ins." );
            }

            var person = new PersonService( RockContext ).Get( personGuid );
            if ( person == null )
            {
                return ActionBadRequest( "Person not found." );
            }

            ChatDesktopSignInHelper.EndSignIns( RockContext, person.Id );
            return ActionOk();
        }

        /// <summary>
        /// Stores the church-owned settings changed on the screen, and leaves every other one as
        /// somebody else may have saved it since the screen was opened. The half issued when chat
        /// was enabled, and the signing key, cannot be reached, whatever the browser sends.
        /// </summary>
        /// <param name="box">The changed settings and their names.</param>
        /// <returns>All the settings as they are now stored, or a refusal.</returns>
        [BlockAction]
        public BlockActionResult SaveConfiguration( ValidPropertiesBox<ChatConfigurationBag> box )
        {
            if ( box?.Bag == null || box.ValidProperties == null )
            {
                return ActionBadRequest( "No settings were supplied." );
            }

            var person = RequestContext.CurrentPerson;
            var isAuthorizedToEdit = BlockCache.IsAuthorized( Authorization.EDIT, person );
            var result = ChatPlatformConfigurationService.SaveConfiguration( box, isAuthorizedToEdit, IsPersonDataView,
                enabled => PointsSetting( ChatPlatformConfigurationService.Read(), enabled ) );

            if ( result.ErrorMessage != null )
            {
                // Chat Points may have changed on the platform, so its own status: the page then sends
                // the switch again and never takes this for a refusal.
                return new BlockActionResult( HttpStatusCode.GatewayTimeout ) { Error = result.ErrorMessage };
            }

            if ( !result.IsSaved )
            {
                return ActionForbidden( "You are not authorized to change these settings." );
            }

            ChatPlatformConfigurationService.SaveChurchSettings( result.Configuration, result.Changed );
            ChatPlatformSyncHelper.SendKeptOutInBackground();

            // Read back from storage as the next opening of the screen would read it, so the screen
            // never goes on showing a setting somebody else has changed.
            var saved = ToScreenBag( ChatPlatformConfigurationService.Read() );
            saved.ArePointsEnabled = result.ArePointsEnabled;

            return ActionOk( saved );
        }

        /// <summary>
        /// Turns chat on again after a church moves its Rock to another database, which until then
        /// is read as a copy of the church and sends nothing, or restores it from a backup. A wrong
        /// answer lets removed people back in, so editing the settings is not enough to give it.
        /// </summary>
        /// <returns>Success, or a refusal.</returns>
        [BlockAction]
        public BlockActionResult ConfirmRockMoved()
        {
            if ( !IsRockAdministrator() )
            {
                return ActionForbidden( "Only a Rock administrator can turn chat back on." );
            }

            var refusal = ChatPlatformSyncHelper.ConfirmRock();

            return refusal == null ? ActionOk() : ActionBadRequest( refusal );
        }

        /// <summary>
        /// Whether a Rock administrator is signed in, and not somebody who came by one's emailed link
        /// or impersonates one.
        /// </summary>
        private bool IsRockAdministrator()
        {
            var person = RequestContext.CurrentPerson;

            return person != null && ChatSessionHelper.MayUseChat( RequestContext ) && RoleCache.Get( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid() )?.IsPersonInRole( person.Guid ) == true;
        }

        /// <summary>
        /// Reads or changes the switch under the church's sync credential.
        /// </summary>
        private static bool? PointsSetting( ChatPlatformConfiguration configuration, bool? enabled )
        {
            if ( !configuration.MaySync )
            {
                return null;
            }

            using ( var timeout = new CancellationTokenSource( ChatPlatformSyncHelper.PlatformClient.PointsSettingTimeout( enabled, false ) ) )
            {
                return ChatPlatformSyncHelper.TransportFor( configuration )
                    .PointsSettingAsync( enabled, timeout.Token ).GetAwaiter().GetResult();
            }
        }

        /// <summary>
        /// Asks Rock to run the chat platform sync now, so saved settings reach chat without waiting
        /// for the schedule. Returns at once; the screen then checks on the run with
        /// <see cref="GetSyncNowStatus(int)"/>.
        /// </summary>
        /// <returns>Where the press has got to, or a refusal.</returns>
        [BlockAction]
        public BlockActionResult RequestSyncNow()
        {
            return ChatPlatformSyncHelper.RequestSyncNow( RockContext, BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) );
        }

        /// <summary>
        /// Reports where a Sync Now press has got to.
        /// </summary>
        /// <param name="runMarker">The marker the press returned.</param>
        /// <returns>Where the press has got to, or a refusal.</returns>
        [BlockAction]
        public BlockActionResult GetSyncNowStatus( int runMarker )
        {
            return ChatPlatformSyncHelper.GetSyncNowStatus( RockContext, BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ), runMarker );
        }

        #endregion Block Actions

        #region Private Methods

        /// <summary>
        /// Gets the Chat Reports address for a person who may open the queue.
        /// </summary>
        /// <returns>The page's address, or null.</returns>
        private string GetReportsUrl()
        {
            var page = PageCache.Get( Rock.SystemGuid.Page.CHAT_REPORTS.AsGuid() );

            if ( page == null || !ChatSessionHelper.MayOpenStaffPage( page, RequestContext, RockContext ) )
            {
                return null;
            }

            return new Rock.Web.PageReference( page.Guid.ToString() ).BuildUrl();
        }

        /// <summary>
        /// The stored settings as the screen shows them, all but Chat Points, which only the
        /// platform knows.
        /// </summary>
        /// <param name="configuration">The settings as stored.</param>
        /// <returns>The settings, with the names of what they point at.</returns>
        private ChatConfigurationBag ToScreenBag( ChatPlatformConfiguration configuration )
        {
            var bag = WithDataViewNames( ChatPlatformConfigurationService.ToConfigurationBag( configuration ) );
            bag = WithChatPageName( bag );
            bag.MissedEmailStatus = MissedEmailStatus( configuration );

            return bag;
        }

        /// <summary>
        /// Fills in the names of the Data Views the settings point at. The stored value
        /// is the identifier alone, so the screen would otherwise show a picker with
        /// something selected and no label on it.
        /// </summary>
        /// <param name="bag">The settings, carrying Data View identifiers.</param>
        /// <returns>The same settings, with names where a Data View still exists.</returns>
        private static ChatConfigurationBag WithDataViewNames( ChatConfigurationBag bag )
        {
            if ( bag.DirectMessageAccessDataView != null )
            {
                bag.DirectMessageAccessDataView.Text = NameOf( bag.DirectMessageAccessDataView.Value );
            }

            foreach ( var badge in bag.ChatBadgeDataViews ?? Enumerable.Empty<Rock.ViewModels.Utility.ListItemBag>() )
            {
                badge.Text = NameOf( badge.Value );
            }

            return bag;
        }

        /// <summary>
        /// Fills in the name of the chat page the missed chat email links to, which the stored
        /// value names by its identifier alone.
        /// </summary>
        /// <param name="bag">The settings, carrying the page's identifier.</param>
        /// <returns>The same settings, with the page's name where it still exists.</returns>
        private static ChatConfigurationBag WithChatPageName( ChatConfigurationBag bag )
        {
            var page = bag.ChatPage?.Page;
            var guid = page?.Value.AsGuidOrNull();

            if ( guid.HasValue )
            {
                page.Text = PageCache.Get( guid.Value )?.InternalName ?? string.Empty;
            }

            return bag;
        }

        /// <summary>
        /// The line under the missed chat email's settings, from the switch as stored and the
        /// job that sends the emails, so the administrator sees why none go out.
        /// </summary>
        /// <param name="configuration">The settings as stored.</param>
        /// <returns>The line.</returns>
        private ChatMissedEmailStatusBag MissedEmailStatus( ChatPlatformConfiguration configuration )
        {
            var jobGuid = Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid();
            var job = new ServiceJobService( RockContext ).Get( jobGuid );

            return ChatPlatformConfigurationService.ToMissedEmailStatus(
                ChatPlatformEventHelper.ReadMissedEmailSwitch( configuration ).State,
                job,
                RockDateTime.Now );
        }

        /// <summary>
        /// Whether a Data View exists and lists people. The picker offers only those, but a
        /// badge is read by person id, so one of anything else would badge the wrong people.
        /// </summary>
        /// <param name="dataViewGuid">The Data View.</param>
        /// <returns><c>true</c> when it is a Data View of people.</returns>
        private static bool IsPersonDataView( Guid dataViewGuid )
        {
            var dataView = DataViewCache.Get( dataViewGuid );

            return dataView != null && dataView.EntityTypeId == EntityTypeCache.GetId<Rock.Model.Person>();
        }

        private static string NameOf( string dataViewGuid )
        {
            var guid = dataViewGuid.AsGuidOrNull();

            return guid.HasValue
                ? DataViewCache.Get( guid.Value )?.Name ?? string.Empty
                : string.Empty;
        }

        #endregion Private Methods
    }
}
