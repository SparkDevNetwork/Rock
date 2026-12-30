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
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using Rock.Communication.Chat;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Configuration;
using Rock.Model;
using Rock.Security;
using Rock.Security.SecurityGrantRules;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// The organization's own settings for chat, its Chat Administrators and whom it banned. Chat
    /// is set up from Spark Connected Services rather than here, so an organization that has not
    /// done that sees how to, and one that uses Stream chat sees the settings of that.
    /// </summary>

    [DisplayName( "Chat Configuration" )]
    [Category( "Communication > Chat" )]
    [Description( "Settings for chat, its administrators, the people banned from it, and what keeps part of it from working." )]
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

        /// <summary>
        /// Shown for Stream's secret, which never leaves the server. Sent back, it keeps the one stored.
        /// </summary>
        private const string ApiSecretMask = "********";

        /// <summary>
        /// What the history of a person calls the erasing of their chat data.
        /// </summary>
        private const string ErasedHistoryName = "Chat Data";

        /// <summary>
        /// What it is called until chat has answered, and for good where the answer never comes.
        /// </summary>
        private const string UnconfirmedErasedHistoryName = ErasedHistoryName + " (chat did not confirm it)";

        #endregion Keys

        #region RockBlockType Implementation

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var configuration = ChatPlatformConfigurationService.Read();

            var box = new ChatConfigurationInitializationBox
            {
                State = configuration.State.ToString(),
                IsChatConfigured = configuration.AreSettingsShown,
                IsEditable = BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ),
                IsCredentialUnreadable = configuration.IsEnabledWithoutCredentials,
                IsOnAnotherDatabase = configuration.IsOnAnotherDatabase || configuration.IsHeldByAnotherRock,
                IsRestoredFromBackup = configuration.IsPausedAfterRestore,
                MayConfirmRock = IsRockAdministrator(),
                MayEraseChatData = IsRockAdministrator(),
                ConnectedServicesUrl = RequestContext.ResolveRockUrl( ConnectedServicesRoute ),
                ReportsUrl = GetReportsUrl(),
                NavigationUrls = new Dictionary<string, string>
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
                box.SecurityGrantToken = GetIconLibrariesGrant();
                box.Administrators = PeopleList( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS ).Read();
                box.BannedPeople = PeopleList( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST ).Read();
            }
            else if ( configuration.State == ChatState.NotSetUp && ChatHelper.HasStoredKeys( RockContext ) )
            {
                box.StreamConfiguration = ReadStreamConfiguration();
            }

            return box;
        }

        /// <inheritdoc/>
        protected override string RenewSecurityGrantToken()
        {
            return GetIconLibrariesGrant();
        }

        /// <summary>
        /// Lets somebody who may edit these settings choose an icon for a link, though they may not
        /// view the defined type Rock lists its icon libraries in.
        /// </summary>
        private string GetIconLibrariesGrant()
        {
            var iconLibraries = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.ICON_LIBRARIES );
            if ( iconLibraries == null || !BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                return null;
            }

            var grant = new SecurityGrant().AddRule( new EntitySecurityGrantRule( iconLibraries.CachedEntityTypeId, iconLibraries.Id ) );
            foreach ( var library in iconLibraries.DefinedValues )
            {
                grant.AddRule( new EntitySecurityGrantRule( library.CachedEntityTypeId, library.Id ) );
            }

            return grant.ToToken();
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
                enabled => PointsSetting( ChatPlatformConfigurationService.Read(), enabled ),
                address => ChatAddress.WhyNot( address, ChatPlatformConfigurationService.Read(), RockContext ),
                whyNotPointsIcon: fileGuid => ChatPointsIcon.WhyNot( fileGuid, RockContext ),
                whyNotPointsAttribute: attributeGuid => ChatPointsAttribute.WhyNot( attributeGuid, person ) );

            if ( result.RefusalMessage != null )
            {
                return ActionBadRequest( result.RefusalMessage );
            }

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

            var refusal = ChatPlatformConfigurationService.SaveChurchSettings( result.Configuration, result.Changed, result.ChatAddress );
            if ( refusal != null )
            {
                return ActionBadRequest( refusal );
            }

            ChatPlatformSyncHelper.SendKeptOutInBackground();

            // Read back from storage as the next opening of the screen would read it, so the screen
            // never goes on showing a setting somebody else has changed.
            var saved = ToScreenBag( ChatPlatformConfigurationService.Read() );
            saved.ArePointsEnabled = result.ArePointsEnabled;

            return ActionOk( saved );
        }

        /// <summary>
        /// Makes somebody a Chat Administrator.
        /// </summary>
        /// <param name="personAliasGuid">The person.</param>
        /// <returns>The Chat Administrators as they are now, or a refusal.</returns>
        [BlockAction]
        public Task<BlockActionResult> AddChatAdministrator( Guid personAliasGuid )
        {
            return ChangePeople( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, list => list.Add( personAliasGuid, null ) );
        }

        /// <summary>
        /// Takes somebody off the Chat Administrators.
        /// </summary>
        /// <param name="key">The person's key on the list.</param>
        /// <returns>The Chat Administrators as they are now, or a refusal.</returns>
        [BlockAction]
        public Task<BlockActionResult> RemoveChatAdministrator( string key )
        {
            return ChangePeople( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, list => list.Remove( key ) );
        }

        /// <summary>
        /// Bans somebody from chat altogether.
        /// </summary>
        /// <param name="personAliasGuid">The person.</param>
        /// <param name="note">Why, for staff alone, or blank.</param>
        /// <returns>The banned people as they are now, or a refusal.</returns>
        [BlockAction]
        public Task<BlockActionResult> BanPerson( Guid personAliasGuid, string note )
        {
            return ChangePeople( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST, list => list.Add( personAliasGuid, note ) );
        }

        /// <summary>
        /// Lets somebody back into chat.
        /// </summary>
        /// <param name="key">The person's key on the list.</param>
        /// <returns>The banned people as they are now, or a refusal.</returns>
        [BlockAction]
        public Task<BlockActionResult> UnbanPerson( string key )
        {
            return ChangePeople( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST, list => list.Remove( key ) );
        }

        /// <summary>
        /// Stores the settings of Stream chat, for an organization that uses it.
        /// </summary>
        /// <param name="bag">The settings.</param>
        /// <returns>Success, or a refusal.</returns>
        [BlockAction]
        public BlockActionResult SaveChatConfiguration( StreamChatConfigurationBag bag )
        {
            if ( bag == null )
            {
                return ActionBadRequest( "No settings were supplied." );
            }

            if ( !BlockCache.IsAuthorized( Authorization.EDIT, RequestContext.CurrentPerson ) )
            {
                return ActionForbidden( "You are not authorized to edit the chat configuration." );
            }

            // Asked past this server's cache, since Rock Chat may just have been set up on another.
            if ( ChatPlatformConfigurationService.ReadSaved( RockContext ).State != ChatState.NotSetUp )
            {
                return ActionBadRequest( ChatHelper.RockChatIsSetUpSentence );
            }

            var stored = ChatHelper.GetChatConfiguration();

            ChatHelper.SaveChatConfiguration( new Rock.Communication.Chat.ChatConfiguration
            {
                ApiKey = bag.ApiKey,
                ApiSecret = bag.ApiSecret == ApiSecretMask ? stored.ApiSecret : bag.ApiSecret,
                AreChatProfilesVisible = bag.AreChatProfilesVisible,
                DirectMessageAccessDataViewGuid = DataViewCache.Get( bag.DirectMessageAccessDataView?.Value.AsGuidOrNull() ?? Guid.Empty )?.Guid,
                IsOpenDirectMessagingAllowed = bag.IsOpenDirectMessagingAllowed,
                ChatBadgeDataViewGuids = bag.ChatBadgeDataViews?
                    .Select( d => DataViewCache.Get( d?.Value.AsGuidOrNull() ?? Guid.Empty )?.Guid )
                    .Where( guid => guid.HasValue )
                    .Select( guid => guid.Value )
                    .ToList(),

                // Not on the screen, so it is carried over as stored.
                SystemUserGuid = stored.SystemUserGuid
            } );

            // Stream is told in the background, as it could take some time.
            Task.Run( SendSettingsToStream );

            return ActionOk();
        }

        /// <summary>
        /// Turns chat on again after a church moves its Rock to another database, which until then
        /// is read as a copy of the church and sends nothing, or restores it from a backup. A wrong
        /// answer lets removed people back in, so editing the settings is not enough to give it.
        /// </summary>
        /// <returns>Success, or a refusal.</returns>
        [BlockAction]
        public async Task<BlockActionResult> ConfirmRockMoved()
        {
            if ( !IsRockAdministrator() )
            {
                return ActionForbidden( "Only a Rock administrator can turn chat back on." );
            }

            var result = await ChatLifecycle.ConfirmMovedAsync( RequestContext.CurrentPerson );

            return result.IsSuccess ? ActionOk() : ActionBadRequest( result.Message );
        }

        /// <summary>
        /// Lists the people whose chat data is being erased, or was in the last 90 days.
        /// </summary>
        /// <returns>The people, newest first, or a refusal.</returns>
        [BlockAction]
        public async Task<BlockActionResult> GetErasedPeople()
        {
            if ( !IsRockAdministrator() )
            {
                return ActionForbidden( "Only a Rock administrator can see whose chat data was erased." );
            }

            var erasures = await ReadErasuresAsync( ChatPlatformConfigurationService.Read() );

            return erasures == null ? ActionBadRequest( "Chat could not be reached." ) : ActionOk( ToErasureBags( erasures ) );
        }

        /// <summary>
        /// Erases one person's chat data for good. Their Rock record stays as it is.
        /// </summary>
        /// <param name="personAliasGuid">The person.</param>
        /// <returns>
        /// The people erased, this one first; a refusal, which says that this press erased nothing; or
        /// a gateway timeout where chat did not answer and the erasing may have begun.
        /// </returns>
        [BlockAction]
        public async Task<BlockActionResult> ErasePerson( Guid personAliasGuid )
        {
            if ( !IsRockAdministrator() )
            {
                return ActionForbidden( "Only a Rock administrator can erase a person's chat data." );
            }

            // Read first, because a chat that cannot be reached is then known before anything is asked of it.
            var configuration = ChatPlatformConfigurationService.Read();
            var erasures = await ReadErasuresAsync( configuration );

            // Looked up only now, since somebody merged while the list was read is another person by now,
            // with more aliases.
            var person = new PersonAliasService( RockContext ).GetPerson( personAliasGuid );
            if ( person?.PrimaryAliasGuid == null )
            {
                return ActionBadRequest( "Rock could not find that person." );
            }

            if ( erasures == null )
            {
                return ActionBadRequest( $"Chat could not be reached. {NothingWasErased( person.Id )}" );
            }

            // Kept before chat is asked, so that a press whose answer never comes leaves a trace.
            var entry = RecordErasing( person.Id );

            using ( var timeout = new CancellationTokenSource( TimeSpan.FromSeconds( 30 ) ) )
            {
                var (erasure, refusalCode) = await ChatPlatformSyncHelper.TransportFor( configuration )
                    .ErasePersonAsync( person.PrimaryAliasGuid.Value, ChatReports.AliasesOf( person, RockContext ), timeout.Token );

                if ( refusalCode != null )
                {
                    new HistoryService( RockContext ).Delete( entry );
                    RockContext.SaveChanges();
                    ExceptionLogService.LogException( new InvalidOperationException( "Chat refused to erase a person's chat data: " + refusalCode ) );

                    return ActionBadRequest( $"{WhyNotErased( refusalCode )} {NothingWasErased( person.Id )}" );
                }

                if ( erasure == null )
                {
                    return new BlockActionResult( HttpStatusCode.GatewayTimeout );
                }

                entry.ValueName = ErasedHistoryName;
                RockContext.SaveChanges();

                return ActionOk( ToErasureBags( erasures.Where( e => e.PersonAlias != erasure.PersonAlias ).Prepend( erasure ) ) );
            }
        }

        /// <summary>
        /// Whether a Rock administrator is signed in, and not somebody who came by one's emailed link
        /// or impersonates one.
        /// </summary>
        private bool IsRockAdministrator()
        {
            return ChatLifecycle.MayManage( RequestContext.CurrentPerson ) && ChatSessionHelper.MayUseChat( RequestContext );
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

        private ChatPeopleList PeopleList( string groupGuid )
        {
            return new ChatPeopleList( groupGuid, RequestContext.CurrentPerson, RockContext );
        }

        /// <summary>
        /// Changes one of the two lists of people, which is up to whoever may edit its group in Rock,
        /// whatever their rights on this screen.
        /// </summary>
        /// <param name="groupGuid">The group that keeps the list.</param>
        /// <param name="change">Makes the change, and answers why not or null.</param>
        /// <returns>The list as it is now, or a refusal.</returns>
        private async Task<BlockActionResult> ChangePeople( string groupGuid, Func<ChatPeopleList, string> change )
        {
            var list = PeopleList( groupGuid );

            if ( !ChatPlatformConfigurationService.Read().AreSettingsShown || !list.IsEditable )
            {
                return ActionForbidden( "Only somebody who may edit this group in Rock can change the list." );
            }

            if ( list.IsSynced )
            {
                return ActionBadRequest( "A group sync keeps this list, so it is changed there." );
            }

            var refusal = change( list );
            if ( refusal != null )
            {
                return ActionBadRequest( refusal );
            }

            // The change is sent as it is saved. Waited for shortly, so that it counts when the list
            // shows it; where chat is slow, it is sent all the same.
            await ChatPlatformSyncHelper.FlushAsync( RockContext );

            return ActionOk( list.Read() );
        }

        /// <summary>
        /// Reads the erasures from the platform.
        /// </summary>
        /// <returns>The erasures, newest first, or null where chat cannot be reached.</returns>
        private static async Task<List<ChatPlatformSyncHelper.ChatErasure>> ReadErasuresAsync( ChatPlatformConfiguration configuration )
        {
            if ( !configuration.MaySync )
            {
                return null;
            }

            using ( var timeout = new CancellationTokenSource( TimeSpan.FromSeconds( 15 ) ) )
            {
                return await ChatPlatformSyncHelper.TransportFor( configuration ).ReadErasuresAsync( timeout.Token );
            }
        }

        /// <summary>
        /// The erasures with the people as Rock knows them now.
        /// </summary>
        private List<ChatConfigurationErasureBag> ToErasureBags( IEnumerable<ChatPlatformSyncHelper.ChatErasure> erasures )
        {
            var rows = erasures.ToList();
            var people = ChatReports.PeopleByAlias( rows.Select( e => e.PersonAlias ), RockContext );

            return rows
                .Select( e => new ChatConfigurationErasureBag
                {
                    Person = people.TryGetValue( e.PersonAlias, out var person ) ? person : ChatReports.UnknownPerson(),
                    FinishedDateTime = e.FinishedAt?.ToOrganizationDateTime()
                } )
                .ToList();
        }

        /// <summary>
        /// Why chat refused to erase somebody, as the screen words it.
        /// </summary>
        private static string WhyNotErased( string refusalCode )
        {
            switch ( refusalCode )
            {
                case "rpc.aliases_missing":
                    return "Chat knows this person by another record that Rock does not count as theirs. Try again after the next chat sync.";

                case "rpc.person_not_found":
                    return "Chat does not know this person.";

                default:
                    return "Chat refused.";
            }
        }

        /// <summary>
        /// What to say of a press that erased nothing. An earlier one may have begun, with or without
        /// its answer arriving, and then it would be wrong to say that nothing was erased.
        /// </summary>
        private string NothingWasErased( int personId )
        {
            var personEntityTypeId = EntityTypeCache.GetId<Rock.Model.Person>();
            var categoryId = CategoryCache.GetId( Rock.SystemGuid.Category.HISTORY_PERSON_CHAT_DATA.AsGuid() );
            var earlier = new HistoryService( RockContext ).Queryable()
                .Where( h => h.EntityTypeId == personEntityTypeId && h.EntityId == personId && h.CategoryId == categoryId )
                .Select( h => h.ValueName )
                .ToList();

            if ( !earlier.Any() )
            {
                return "Nothing was erased.";
            }

            return earlier.Contains( ErasedHistoryName )
                ? "This press erased nothing, but chat took an earlier one."
                : "This press erased nothing, but Rock does not know whether an earlier one did.";
        }

        /// <summary>
        /// Keeps who had whose chat data erased, and when, in the person's history, as not confirmed
        /// yet. A church that restores a backup finds there whom to erase again.
        /// </summary>
        /// <param name="personId">The person to erase.</param>
        /// <returns>The entry, saved, in a category that only Rock administrators may view.</returns>
        private History RecordErasing( int personId )
        {
            var changes = new History.HistoryChangeList();
            changes.AddChange( History.HistoryVerb.Delete, History.HistoryChangeType.Record, UnconfirmedErasedHistoryName );

            // None where the category is missing, and then nothing may be erased either.
            var entry = HistoryService.GetChanges( typeof( Rock.Model.Person ), Rock.SystemGuid.Category.HISTORY_PERSON_CHAT_DATA.AsGuid(), personId, changes, null, null, null, RequestContext.CurrentPerson.PrimaryAliasId ).Single();

            new HistoryService( RockContext ).Add( entry );
            RockContext.SaveChanges();

            return entry;
        }

        /// <summary>
        /// The settings of Stream chat as the screen shows them, without the secret.
        /// </summary>
        /// <returns>The settings.</returns>
        private static StreamChatConfigurationBag ReadStreamConfiguration()
        {
            var stored = ChatHelper.GetChatConfiguration();

            return new StreamChatConfigurationBag
            {
                ApiKey = stored.ApiKey,
                ApiSecret = stored.ApiSecret.IsNotNullOrWhiteSpace() ? ApiSecretMask : string.Empty,
                AreChatProfilesVisible = stored.AreChatProfilesVisible,
                IsOpenDirectMessagingAllowed = stored.IsOpenDirectMessagingAllowed,
                ChatBadgeDataViews = stored.ChatBadgeDataViewGuids?
                    .Select( guid => DataViewCache.Get( guid )?.ToListItemBag() )
                    .Where( item => item != null )
                    .ToList(),
                DirectMessageAccessDataView = stored.DirectMessageAccessDataViewGuid.HasValue
                    ? DataViewCache.Get( stored.DirectMessageAccessDataViewGuid.Value )?.ToListItemBag()
                    : null
            };
        }

        /// <summary>
        /// Gives Stream the settings just stored and the group types that chat. Ones that no longer
        /// do are left to the job, since nobody could be warned here that their channels go.
        /// </summary>
        private static async Task SendSettingsToStream()
        {
            try
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                using ( var chatHelper = new ChatHelper( rockContext ) )
                {
                    chatHelper.Reinitialize();

                    var isSetUpResult = await chatHelper.EnsureChatProviderAppIsSetUpAsync();
                    if ( isSetUpResult?.IsSetUp == true )
                    {
                        await chatHelper.SyncGroupTypesToChatProviderAsync( new GroupTypeService( rockContext ).GetChatEnabledGroupTypes().ToList() );
                    }
                }
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( exception );
            }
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
            bag.ChatAddress = ChatAddress.Read( configuration, RockContext );
            bag.ChatAddressRoot = ( ChatAddress.PublicRoot() ?? RequestContext.RootUrlPath ?? string.Empty ).TrimEnd( '/' ) + "/";
            bag.IsChatAddressFree = ChatAddress.IsFirstChoiceFree( configuration, RockContext );
            bag.PointsAttributes = ChatPointsAttribute.List( configuration.PointsAttributeGuid, RequestContext.CurrentPerson );
            bag.Attention = ChatAttention.Read( configuration, RequestContext.CurrentPerson, RockContext );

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
