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
using System.Globalization;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.DependencyInjection;

using Rock.Bus.Locking;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.SystemKey;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;


namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Reads and writes the church's chat settings. They live as one JSON value in
    /// system settings with the signing key encrypted inside it, so the key is at rest
    /// wherever that value is backed up, copied or read by hand. It also answers what
    /// the Chat Configuration block and the Connected Services card may show and accept,
    /// so those questions can be answered by a test while the blocks supply only the
    /// stored settings and the caller's authority.
    /// </summary>
    /// <remarks>
    /// Every write goes through <see cref="Change"/>, which reads the settings from the database under
    /// a lock on their row and stores them before it lets go, in the caller's transaction. So no
    /// writer, on this server or another, can carry back what somebody else changed meanwhile, and a
    /// writer changes only what it means to.
    /// </remarks>
    internal static class ChatPlatformConfigurationService
    {
        // One server's own guard around making the points attribute, where distributed locks are off.
        private static readonly object _pointsAttributeLock = new object();

        /// <summary>
        /// The youngest age an administrator may set.
        /// </summary>
        internal const int LowestMinimumAge = 13;

        // How long after one full copy began a removal made by a job may begin the next. A copy reads
        // the whole organization, and a job can remove people one by one for hours.
        private static readonly TimeSpan RemovalSyncInterval = TimeSpan.FromMinutes( 5 );

        // Kept for the process, which cannot change its database without starting again. Only an
        // answer is kept, so a failed read is asked again.
        private static string _databaseIdentity;

        /// <summary>
        /// The settings an administrator owns, each under the name the screen sends it by, with how
        /// it is stored. A name that is not here changes nothing, so no save from the screen can
        /// reach what belongs to another writer.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, Action<ChatPlatformConfiguration, ChatPlatformConfiguration>> ChurchSettings
            = new Dictionary<string, Action<ChatPlatformConfiguration, ChatPlatformConfiguration>>( StringComparer.OrdinalIgnoreCase )
            {
                [nameof( ChatConfigurationBag.AreChatProfilesVisible )] = ( stored, sent ) => stored.AreChatProfilesVisible = sent.AreChatProfilesVisible,
                [nameof( ChatConfigurationBag.IsOpenDirectMessagingAllowed )] = ( stored, sent ) => stored.IsOpenDirectMessagingAllowed = sent.IsOpenDirectMessagingAllowed,
                [nameof( ChatConfigurationBag.MinimumAge )] = ( stored, sent ) => stored.MinimumAge = sent.MinimumAge,
                [nameof( ChatConfigurationBag.DirectMessageAccessDataView )] = ( stored, sent ) => stored.DirectMessageAccessDataViewGuid = sent.DirectMessageAccessDataViewGuid,
                [nameof( ChatConfigurationBag.ChatBadgeDataViews )] = ( stored, sent ) => stored.ChatBadgeDataViewGuids = sent.ChatBadgeDataViewGuids,
                [nameof( ChatConfigurationBag.ProfileCardLavaTemplate )] = ( stored, sent ) => stored.ProfileCardLavaTemplate = sent.ProfileCardLavaTemplate,
                [nameof( ChatConfigurationBag.ProfileCardEnabledLavaCommands )] = ( stored, sent ) => stored.ProfileCardEnabledLavaCommands = sent.ProfileCardEnabledLavaCommands,
                [nameof( ChatConfigurationBag.AreGifsEnabled )] = ( stored, sent ) => stored.AreGifsEnabled = sent.AreGifsEnabled,
                [nameof( ChatConfigurationBag.IsMissedEmailEnabled )] = ( stored, sent ) => stored.IsMissedEmailEnabled = sent.IsMissedEmailEnabled,
                [nameof( ChatConfigurationBag.IsAiConnectionAllowed )] = ( stored, sent ) => stored.IsAiConnectionAllowed = sent.IsAiConnectionAllowed,
                [nameof( ChatConfigurationBag.ViewProfileAddress )] = ( stored, sent ) => stored.ViewProfileAddress = sent.ViewProfileAddress,
                [nameof( ChatConfigurationBag.MenuLinks )] = ( stored, sent ) => stored.MenuLinks = sent.MenuLinks,
                [nameof( ChatConfigurationBag.PointsIcon )] = ( stored, sent ) => stored.PointsIconGuid = sent.PointsIconGuid,
                [nameof( ChatConfigurationBag.PointsAttribute )] = ( stored, sent ) => stored.PointsAttributeGuid = sent.PointsAttributeGuid
            };

        /// <summary>
        /// The settings as stored, with the signing key decrypted. A church that has
        /// never saved any gets an empty configuration rather than null, so every caller
        /// can ask <see cref="ChatPlatformConfiguration.State"/> without a null check first.
        /// </summary>
        public static ChatPlatformConfiguration Read()
        {
            return ToRead( SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION ).FromJsonOrNull<ChatPlatformConfiguration>() );
        }

        /// <summary>
        /// The settings as the database holds them now, for a caller about to do something it cannot
        /// take back, such as sending an email: this server's cached settings may be older than a
        /// save made on another.
        /// </summary>
        /// <param name="context">The context read in.</param>
        /// <returns>The settings as <see cref="Read"/> gives them.</returns>
        /// <exception cref="InvalidOperationException">Something is stored and cannot be read, which is not the same as nothing stored.</exception>
        internal static ChatPlatformConfiguration ReadSaved( RockContext context )
        {
            return ToRead( ParseSaved( new AttributeService( context ).GetSystemSettingValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION ) ) );
        }

        /// <summary>
        /// The settings as the database holds them now, for letting a person in: another server may
        /// have paused or closed chat, and this one's cached settings not know it yet. Asked once for
        /// each page load and each renewal of a session, never for a message.
        /// </summary>
        /// <param name="context">The context read in.</param>
        /// <returns>The settings as <see cref="Read"/> gives them. Ones that cannot be read let nobody in.</returns>
        internal static ChatPlatformConfiguration ReadForSession( RockContext context )
        {
            return ToRead( new AttributeService( context ).GetSystemSettingValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION ).FromJsonOrNull<ChatPlatformConfiguration>() );
        }

        /// <summary>
        /// Changes chat's settings. The only way they are written.
        /// </summary>
        /// <param name="context">
        /// The context to save in. Where it is inside <see cref="Rock.Data.DbContext.WrapTransaction(Action)"/>
        /// the change belongs to that transaction, and every other writer waits until it ends, so
        /// nothing slow, such as a call to another service, may follow in it. Anything else the
        /// context holds unsaved is saved with it.
        /// </param>
        /// <param name="change">
        /// Changes the settings it is given, which are the ones stored now, with the signing key
        /// decrypted. One it does not touch is stored again exactly as it was.
        /// </param>
        /// <returns>The settings as now stored, as <see cref="Read"/> gives them once the transaction ends.</returns>
        /// <exception cref="InvalidOperationException">
        /// Something is stored and cannot be read, or the change sets chat up while the chat provider
        /// Rock shipped before it still holds keys.
        /// </exception>
        internal static ChatPlatformConfiguration Change( RockContext context, Action<ChatPlatformConfiguration> change )
        {
            ChatPlatformConfiguration stored = null;

            context.WrapTransaction( () =>
            {
                var setting = context.LockSystemSetting( SystemSetting.CHAT_PLATFORM_CONFIGURATION );
                stored = ParseSaved( setting?.DefaultValue ) ?? new ChatPlatformConfiguration();

                var before = stored.ToJson();
                var wasSetUp = stored.State != ChatState.NotSetUp;
                var chatPageGuid = stored.ChatPageGuid;
                var encryptedKey = stored.PrivateKey;
                var key = Decrypt( encryptedKey );

                stored.PrivateKey = key;
                change( stored );

                // A key this server cannot decrypt reads as none, and must not be lost by saving
                // something else.
                stored.PrivateKey = stored.PrivateKey == key ? encryptedKey
                    : stored.PrivateKey.IsNotNullOrWhiteSpace() ? Encryption.EncryptString( stored.PrivateKey ) : null;

                if ( !wasSetUp && stored.State != ChatState.NotSetUp && ChatHelper.HasStoredKeys( context ) )
                {
                    throw new InvalidOperationException( ChatHelper.OtherProviderHasKeysSentence );
                }

                // Another page lets other people in, whom only a full copy's list tells the platform.
                if ( wasSetUp && stored.ChatPageGuid != chatPageGuid )
                {
                    context.ExecuteAfterCommit( () => ChatPlatformSyncHelper.FollowRequiredSync() );
                    StampSyncRequired( context, stored, false );
                }

                var after = stored.ToJson();
                if ( after != before )
                {
                    SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, after, Guid.NewGuid(), context, setting );
                }
            } );

            return ToRead( stored );
        }

        /// <summary>
        /// Changes chat's settings in a transaction of their own.
        /// </summary>
        private static ChatPlatformConfiguration Change( Action<ChatPlatformConfiguration> change )
        {
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                return Change( context, change );
            }
        }

        /// <summary>
        /// Settings as a caller may use them: the signing key decrypted, and whether this is the
        /// database they belong to.
        /// </summary>
        private static ChatPlatformConfiguration ToRead( ChatPlatformConfiguration stored )
        {
            var configuration = stored ?? new ChatPlatformConfiguration();
            configuration.PrivateKey = Decrypt( configuration.PrivateKey );

            if ( configuration.TenantId.HasValue )
            {
                // One that could not be read is neither the same nor different, or a moment's trouble
                // with the database would have staff told that this is a copy.
                var current = ReadDatabaseIdentity();
                configuration.IsDatabaseUnreadable = current.IsNullOrWhiteSpace();
                configuration.IsOnAnotherDatabase = !configuration.IsDatabaseUnreadable
                    && configuration.DatabaseIdentity.IsNotNullOrWhiteSpace()
                    && !string.Equals( current, configuration.DatabaseIdentity, StringComparison.OrdinalIgnoreCase );
            }

            return configuration;
        }

        /// <summary>
        /// The signing key in the clear, or null. A value this installation cannot decrypt, because
        /// the database came from one with a different encryption key, reads as absent: the church
        /// genuinely cannot sign anything.
        /// </summary>
        private static string Decrypt( string privateKey )
        {
            return privateKey.IsNotNullOrWhiteSpace() ? Encryption.DecryptString( privateKey ) : null;
        }

        /// <summary>
        /// The settings in a stored value, signing key still encrypted, or null where none is stored.
        /// </summary>
        private static ChatPlatformConfiguration ParseSaved( string json )
        {
            if ( json.IsNullOrWhiteSpace() )
            {
                return null;
            }

            return json.FromJsonOrNull<ChatPlatformConfiguration>()
                ?? throw new InvalidOperationException( "The chat settings could not be read from the database." );
        }

        /// <summary>
        /// Names the database Rock is running on: the server, or the availability group, and the
        /// database's name there.
        /// </summary>
        /// <returns>The name, or null where it could not be read.</returns>
        /// <remarks>
        /// Chosen for what it survives. Upgrading Rock or SQL Server, restoring a backup over the
        /// church's own database and failing over inside an availability group all keep it, and a
        /// copy restored beside the original or on another server changes it. SQL Server's own ids
        /// do not serve: the service broker's is the same in a copy, and the recovery ids change
        /// when a church restores its own backup in place. It cannot tell a whole server cloned
        /// under the same name.
        /// </remarks>
        internal static string ReadDatabaseIdentity()
        {
            var known = Volatile.Read( ref _databaseIdentity );
            if ( known != null )
            {
                return known;
            }

            try
            {
                using ( var rockContext = new RockContext() )
                {
                    // A developer's LocalDB takes a new instance name each time it starts. The row is
                    // found by name, because on Azure SQL a database's id there is not DB_ID(), and
                    // the name stands without it where the login may not see the row.
                    known = rockContext.Database.SqlQuery<string>( @"
SELECT COALESCE(
        ( SELECT CAST( [group_database_id] AS NVARCHAR(128) ) FROM sys.databases WHERE [name] = DB_NAME() ),
        CAST( CASE WHEN SERVERPROPERTY( 'IsLocalDB' ) = 1 THEN SERVERPROPERTY( 'MachineName' ) ELSE SERVERPROPERTY( 'ServerName' ) END AS NVARCHAR(128) )
    ) + N'/' + DB_NAME()" ).FirstOrDefault();
                }

                if ( known.IsNullOrWhiteSpace() )
                {
                    throw new InvalidOperationException( "SQL Server named neither its server nor its availability group." );
                }
            }
            catch ( Exception exception )
            {
                ExceptionLogService.LogException( new Exception( "Chat could not read which database Rock is running on.", exception ) );
                return null;
            }

            Volatile.Write( ref _databaseIdentity, known );

            return known;
        }

        /// <summary>
        /// Stands in for the database Rock is running on until disposed. For tests.
        /// </summary>
        /// <param name="identity">What the database is to be named.</param>
        /// <returns>The stand-in, ended when disposed.</returns>
        internal static IDisposable OverrideDatabaseIdentity( string identity )
        {
            Volatile.Write( ref _databaseIdentity, identity );

            return new DatabaseIdentityOverride();
        }

        private sealed class DatabaseIdentityOverride : IDisposable
        {
            /// <inheritdoc />
            public void Dispose()
            {
                Volatile.Write( ref _databaseIdentity, null );
            }
        }

        /// <summary>
        /// Ties the chat settings to the database Rock is running on now, for a church that turned chat
        /// on before this was kept. One already tied stays as it is, and so does a pause.
        /// </summary>
        public static void SaveDatabaseIdentity()
        {
            var identity = ReadDatabaseIdentity();
            if ( identity.IsNullOrWhiteSpace() )
            {
                return;
            }

            Change( stored =>
            {
                if ( stored.DatabaseIdentity.IsNullOrWhiteSpace() )
                {
                    stored.DatabaseIdentity = identity;
                }
            } );
        }

        /// <summary>
        /// Ties the chat settings to this database and ends the pause, once staff said that Rock moved
        /// or that chat may go on from a restored backup, and the platform has closed chat and knows it.
        /// Where chat is wanted, it opens again with a copy read from now on.
        /// </summary>
        /// <param name="context">The context to save in.</param>
        /// <param name="identity">The database, as the platform was told it.</param>
        /// <param name="door">What the platform answered when it was told to close.</param>
        internal static void ConfirmDatabaseIdentity( RockContext context, string identity, ChatDoorAnswer door )
        {
            Change( context, stored =>
            {
                // Somebody else confirmed it meanwhile, and what they began goes on.
                if ( !stored.IsPausedAfterRestore && !stored.IsHeldByAnotherRock && string.Equals( stored.DatabaseIdentity, identity, StringComparison.OrdinalIgnoreCase ) )
                {
                    return;
                }

                stored.DatabaseIdentity = identity;
                stored.IsPausedAfterRestore = false;
                stored.IsHeldByAnotherRock = false;
                stored.DoorEpoch = door.Epoch;
                stored.DoorFailure = null;
                stored.IsClosingOwed = false;

                if ( stored.IsWanted )
                {
                    BeginOpening( context, stored );
                }
                else
                {
                    stored.IsDoorOpen = true;
                }
            } );
        }

        /// <summary>
        /// Stores the settings an administrator changed. Every other one is left exactly as it
        /// sits in storage, so a save from a screen opened earlier cannot undo what somebody
        /// saved since, nor the enabling of chat.
        /// </summary>
        /// <param name="configuration">The settings to take the changed ones from.</param>
        /// <param name="changed">The names of the changed settings, as <see cref="ChurchSettings"/> has them.</param>
        /// <param name="chatAddress">The address chat's page is to have, or null to leave it.</param>
        /// <returns>Null, or why the address could not be given, and then nothing was stored.</returns>
        public static string SaveChurchSettings( ChatPlatformConfiguration configuration, IEnumerable<string> changed, string chatAddress = null )
        {
            string refusal = null;

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                Change( context, stored =>
                {
                    // Asked again under the lock, since somebody may have taken the address meanwhile.
                    refusal = chatAddress == null ? null : ChatAddress.Change( chatAddress, stored, context );
                    if ( refusal != null )
                    {
                        return;
                    }

                    var before = SettingsInFullCopy( stored );
                    var pointsIconGuid = stored.PointsIconGuid;

                    foreach ( var name in changed )
                    {
                        if ( ChurchSettings.TryGetValue( name, out var store ) )
                        {
                            store( stored, configuration );
                        }
                    }

                    ChatPointsIcon.Keep( pointsIconGuid, stored.PointsIconGuid, context );

                    if ( SettingsInFullCopy( stored ) != before )
                    {
                        StampSyncRequired( context, stored, false );
                    }
                } );
            }

            ChatPlatformSyncHelper.FollowRequiredSync();

            return refusal;
        }

        /// <summary>
        /// The settings that only a full copy tells the platform, as one value to compare. The minimum
        /// age is not among them: its list is sent as it is saved.
        /// </summary>
        private static string SettingsInFullCopy( ChatPlatformConfiguration settings )
        {
            return string.Join( ",", new object[] { settings.AreChatProfilesVisible, settings.IsOpenDirectMessagingAllowed }
                .Concat( ( settings.ChatBadgeDataViewGuids ?? new List<Guid>() ).Cast<object>() ) );
        }

        /// <summary>
        /// Records a confirmed resend without overwriting settings changed during the request.
        /// </summary>
        internal static void RememberPointsResend( Guid? destination )
        {
            Change( stored => stored.LastResentPointsAttributeGuid = destination );
        }

        /// <summary>
        /// Stores what the platform issued when chat was enabled, encrypting the signing key on the way,
        /// and asks for chat to open. The church's own settings are left exactly as they are. Where
        /// somebody else finished setting chat up meanwhile, theirs stays and nothing is changed.
        /// </summary>
        /// <param name="context">The context to save in, in whose transaction the rest of the setup follows.</param>
        /// <param name="entry">The credentials enabling chat returned.</param>
        /// <returns>True where these are the ones stored.</returns>
        /// <exception cref="InvalidOperationException">The database could not be named. Stored without its name, a copy of it could not be told from the church's own.</exception>
        internal static bool SavePlatformCredentials( RockContext context, ConnectedServicesChatEntry entry )
        {
            var identity = ReadDatabaseIdentity();
            if ( identity.IsNullOrWhiteSpace() )
            {
                throw new InvalidOperationException( "Rock could not read which database it runs on." );
            }

            var isFirst = false;

            Change( context, stored =>
            {
                // Asked under the lock: two people may press Enable at once.
                isFirst = stored.State == ChatState.NotSetUp;
                if ( !isFirst )
                {
                    return;
                }

                stored.DatabaseIdentity = identity;
                stored.TenantId = entry.TenantId;
                stored.ProjectUrl = entry.ProjectUrl;
                stored.PublishableKey = entry.PublishableKey;
                stored.Kid = entry.Kid;
                stored.PrivateKey = entry.PrivateKey;
                stored.IsWanted = true;
                BeginOpening( context, stored );
            } );

            return isFirst;
        }

        /// <summary>
        /// Marks settings held under their lock as waiting to open. The door stays shut until a full copy
        /// begun after this is applied, whatever the platform holds already.
        /// </summary>
        /// <param name="context">The context to save in.</param>
        /// <param name="stored">The settings.</param>
        internal static void BeginOpening( RockContext context, ChatPlatformConfiguration stored )
        {
            stored.IsDoorOpen = false;
            stored.OpeningSince = After( context.ReadDatabaseTime(), stored.LastSyncCopy?.BeganAt );
            StampSyncRequired( context, stored, false );
        }

        /// <summary>
        /// Stores the backoff the chat platform last advised. Everything else is left exactly as it
        /// sits in storage, so a run finishing while an administrator saves the settings screen
        /// cannot carry back the settings as they were when the run started.
        /// </summary>
        /// <param name="until">The time it would rather not hear from this church before, or null to clear it.</param>
        public static void SaveSyncBackoff( DateTimeOffset? until )
        {
            Change( stored => stored.SyncBackoffUntil = until );
        }

        /// <summary>
        /// Stores, in the caller's transaction, that the platform must read a full copy of what Rock
        /// holds once it commits.
        /// </summary>
        /// <param name="context">The context to save in.</param>
        /// <param name="isForRemovalByJob">Whether the copy may wait its turn, as <see cref="RemovalSyncInterval"/> says.</param>
        internal static void RequireSync( RockContext context, bool isForRemovalByJob )
        {
            Change( context, stored => StampSyncRequired( context, stored, isForRemovalByJob ) );
        }

        /// <summary>
        /// Marks settings held under their lock as waiting for a full copy.
        /// </summary>
        /// <remarks>
        /// A copy takes its own time under the same lock before it reads, and each time is later than
        /// the one before whatever the clock did. So a copy with a later time than this one began after
        /// this transaction ended, and holds what it saved.
        /// </remarks>
        private static void StampSyncRequired( RockContext context, ChatPlatformConfiguration stored, bool isForRemovalByJob )
        {
            // Turning chat on begins with a full copy anyway.
            if ( stored.State == ChatState.NotSetUp )
            {
                return;
            }

            var lastBeganAt = stored.LastSyncCopy?.BeganAt;
            var isAlreadyWaitedFor = stored.SyncRequiredSince.HasValue && !( lastBeganAt > stored.SyncRequiredSince );

            if ( !isAlreadyWaitedFor )
            {
                stored.SyncRequiredSince = After( context.ReadDatabaseTime(), lastBeganAt );
                stored.SyncDueAt = isForRemovalByJob ? lastBeganAt + RemovalSyncInterval : null;
            }
            else if ( !isForRemovalByJob )
            {
                stored.SyncDueAt = null;
            }
        }

        /// <summary>
        /// Stores that a full copy begins, before anything of it is read.
        /// </summary>
        /// <param name="tenantId">The tenant it is for.</param>
        /// <param name="copy">The copy, which is given the time it begins.</param>
        /// <returns>
        /// The settings the copy is to be read with, taken in the same step, so that none saved before
        /// it began is missing from it, and the copy begun before it, or null where there was none.
        /// The settings are null where they are another tenant's by now, and nothing was stored.
        /// </returns>
        internal static (ChatPlatformConfiguration Settings, ChatSyncCopy Previous) BeginSyncCopy( Guid? tenantId, ChatSyncCopy copy )
        {
            ChatPlatformConfiguration settings;
            ChatSyncCopy previous = null;

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                settings = Change( context, stored =>
                {
                    copy.BeganAt = After( After( After( context.ReadDatabaseTime(), stored.LastSyncCopy?.BeganAt ), stored.SyncRequiredSince ), stored.OpeningSince );

                    if ( stored.TenantId == tenantId )
                    {
                        previous = stored.LastSyncCopy;
                        stored.LastSyncCopy = copy;
                    }
                } );
            }

            return (settings.TenantId == tenantId ? settings : null, previous);
        }

        /// <summary>
        /// Stores that the platform has applied a full copy, unless a newer one is known to be.
        /// </summary>
        /// <param name="tenantId">The tenant it was for.</param>
        /// <param name="copy">The copy, or null where none was seen applied.</param>
        /// <returns>The newest copy known to be applied, or null where none is.</returns>
        internal static ChatSyncCopy SaveSyncApplied( Guid? tenantId, ChatSyncCopy copy )
        {
            var newest = copy;

            Change( stored =>
            {
                if ( stored.TenantId != tenantId )
                {
                    return;
                }

                if ( copy != null && !( stored.AppliedSyncCopy?.BeganAt >= copy.BeganAt ) )
                {
                    stored.AppliedSyncCopy = copy;
                }

                newest = stored.AppliedSyncCopy;
            } );

            return newest;
        }

        /// <summary>
        /// Stores how many people only chat's page keeps out, for Chat Configuration to warn of.
        /// </summary>
        /// <param name="count">How many, or null where that is not known.</param>
        internal static void SavePeopleKeptOutByPage( int? count )
        {
            Change( stored => stored.PeopleKeptOutByPageCount = count );
        }

        /// <summary>
        /// Stores how a full sync ended. Nothing waits for a full copy any more once the newest one,
        /// read after the last request, is applied and the platform holds the age list that belongs to it.
        /// </summary>
        /// <param name="tenantId">The tenant it was for.</param>
        /// <param name="listedAfter">The copy the platform's age list was read after, or null where it took none.</param>
        /// <param name="failure">Why the sync failed, or null where it did not.</param>
        internal static void SaveSyncEnd( Guid? tenantId, Guid? listedAfter, string failure )
        {
            Change( stored =>
            {
                if ( stored.TenantId != tenantId )
                {
                    return;
                }

                stored.SyncFailure = failure;

                var applied = stored.AppliedSyncCopy;
                if ( applied == null )
                {
                    return;
                }

                applied.IsAgeListTaken |= applied.SubmissionId == listedAfter;

                // Not while a newer copy may still be applied: the list would then belong to the one before.
                var isNewest = applied.SubmissionId == stored.LastSyncCopy?.SubmissionId;
                if ( isNewest && applied.IsAgeListTaken && applied.BeganAt > stored.SyncRequiredSince )
                {
                    stored.SyncRequiredSince = null;
                    stored.SyncDueAt = null;
                }
            } );
        }

        /// <summary>
        /// The time, or the first moment after an earlier one where the clock is not past that yet.
        /// </summary>
        private static DateTimeOffset After( DateTimeOffset now, DateTimeOffset? earlier )
        {
            return earlier >= now ? earlier.Value.AddTicks( 1 ) : now;
        }

        /// <summary>
        /// Pauses chat where the platform refused a full copy because this Rock went back in time, as
        /// restoring a backup does. Every such refusal does, since the platform forgets what came
        /// before once somebody says that chat may go on. The platform is to close chat meanwhile, so
        /// that nothing scheduled goes out to somebody removed since the backup.
        /// </summary>
        /// <param name="tenantId">The tenant the copy was sent for.</param>
        /// <returns><c>true</c> when chat is paused.</returns>
        internal static bool PauseAfterRestore( Guid? tenantId )
        {
            return Change( stored =>
            {
                if ( stored.TenantId == tenantId && !stored.IsPausedAfterRestore )
                {
                    stored.IsPausedAfterRestore = true;
                    stored.IsClosingOwed = true;
                }
            } ).IsPausedAfterRestore;
        }

        /// <summary>
        /// Pauses chat where the platform refused a call because the organization's chat belongs to another
        /// Rock. Nothing is owed to the platform from then on, a closing included: it is the other's.
        /// </summary>
        /// <param name="tenantId">The tenant the call was made for.</param>
        internal static void PauseForAnotherRock( Guid? tenantId )
        {
            Change( stored => stored.IsHeldByAnotherRock |= stored.TenantId == tenantId );
        }

        /// <summary>
        /// The settings as the Chat Configuration block may see them. The signing key is
        /// reduced to the fact that there is one, because a screen that receives a key is
        /// a screen that can leak it, and the shipped chat screen this replaces put its
        /// secret in a plain text box.
        /// </summary>
        /// <param name="stored">The settings as stored.</param>
        /// <returns>A bag safe to hand to a browser.</returns>
        public static ChatConfigurationBag ToConfigurationBag( ChatPlatformConfiguration stored )
        {
            var configuration = stored ?? new ChatPlatformConfiguration();

            return new ChatConfigurationBag
            {
                AreChatProfilesVisible = configuration.AreChatProfilesVisible,
                IsOpenDirectMessagingAllowed = configuration.IsOpenDirectMessagingAllowed,
                MinimumAge = configuration.MinimumAge,
                DirectMessageAccessDataView = ToListItem( configuration.DirectMessageAccessDataViewGuid ),
                ChatBadgeDataViews = ( configuration.ChatBadgeDataViewGuids ?? new List<Guid>() )
                    .Select( guid => ToListItem( guid ) )
                    .ToList(),
                ProfileCardLavaTemplate = configuration.ProfileCardLavaTemplate,
                ProfileCardEnabledLavaCommands = ( configuration.ProfileCardEnabledLavaCommands ?? new List<string>() )
                    .Select( command => new ListItemBag { Value = command, Text = command } )
                    .ToList(),
                AreGifsEnabled = configuration.AreGifsEnabled,
                IsMissedEmailEnabled = configuration.IsMissedEmailEnabled,
                IsAiConnectionAllowed = configuration.IsAiConnectionAllowed,
                ViewProfileAddress = configuration.ViewProfileAddress,
                MenuLinks = ( configuration.MenuLinks ?? new List<ChatMenuLink>() )
                    .Select( link => new ChatMenuLinkBag { Title = link.Title, Url = link.Url, IconCssClass = link.IconCssClass } )
                    .ToList(),
                PointsIcon = ToListItem( configuration.PointsIconGuid ),
                PointsAttribute = ToListItem( configuration.PointsAttributeGuid ?? ChatPointsAttribute.Own )
            };
        }

        /// <summary>
        /// Reads the church-owned settings out of what the Chat Configuration block sent
        /// back. The half the platform issued when chat was enabled, and the signing key,
        /// are not here at all: an administrator does not type them, the writer that
        /// stores this reaches only the fields below, and so a bag that carries them
        /// changes nothing.
        /// </summary>
        /// <param name="box">What the screen sent back, with the names of the settings changed on it.</param>
        /// <param name="isAuthorizedToEdit">Whether the caller may change this block's settings.</param>
        /// <param name="isPersonDataView">Whether a Data View exists and is a Data View of people.</param>
        /// <param name="pointsSetting">Sets the platform's switch, or only reads it when given null, and returns its confirmed state.</param>
        /// <param name="whyNotAddress">Why chat's page cannot have an address, or null where it can.</param>
        /// <param name="ensurePointsAttribute">Makes Rock's own attribute for totals where it is missing. Chat's own way unless a test replaces it.</param>
        /// <param name="whyNotPointsIcon">Why a file cannot be the picture of a point, or null where it can.</param>
        /// <param name="whyNotPointsAttribute">Why totals cannot be written to an attribute, or null where they can.</param>
        /// <returns>The outcome, carrying the settings to store when the save is allowed.</returns>
        public static ChatConfigurationSaveResult SaveConfiguration( ValidPropertiesBox<ChatConfigurationBag> box, bool isAuthorizedToEdit, Func<Guid, bool> isPersonDataView,
            Func<bool?, bool?> pointsSetting = null, Func<string, string> whyNotAddress = null, Func<bool> ensurePointsAttribute = null,
            Func<Guid, string> whyNotPointsIcon = null, Func<Guid, string> whyNotPointsAttribute = null )
        {
            if ( !isAuthorizedToEdit )
            {
                return new ChatConfigurationSaveResult { IsSaved = false };
            }

            var sent = box.Bag;

            // A switch named without a value says nothing, and storing it as on or off would be a guess.
            var changed = box.ValidProperties
                .Where( name => name != null && ( sent.IsMissedEmailEnabled.HasValue || !name.Equals( nameof( sent.IsMissedEmailEnabled ), StringComparison.OrdinalIgnoreCase ) ) )
                .ToList();

            bool IsChanged( string name ) => changed.Contains( name, StringComparer.OrdinalIgnoreCase );

            // Asked before Chat Points changes on the platform, so a refusal has changed nothing. An
            // age or address kept from before there were rules for them stands until it is changed.
            var address = IsChanged( nameof( sent.ChatAddress ) ) ? ( sent.ChatAddress ?? string.Empty ).Trim( ' ', '/' ) : null;
            var refusal = IsChanged( nameof( sent.MinimumAge ) ) && !( sent.MinimumAge >= LowestMinimumAge )
                ? $"The minimum age has to be {LowestMinimumAge} or older."
                : address != null ? whyNotAddress?.Invoke( address ) : null;

            // A row left empty is no link.
            var links = ( sent.MenuLinks ?? new List<ChatMenuLinkBag>() )
                .Where( link => link != null && ( link.Title.IsNotNullOrWhiteSpace() || link.Url.IsNotNullOrWhiteSpace() || link.IconCssClass.IsNotNullOrWhiteSpace() ) )
                .Select( link => new ChatMenuLink { Title = link.Title?.Trim(), Url = link.Url?.Trim(), IconCssClass = link.IconCssClass } )
                .ToList();
            var viewProfileAddress = sent.ViewProfileAddress.IsNotNullOrWhiteSpace() ? sent.ViewProfileAddress.Trim() : null;

            if ( refusal == null && viewProfileAddress != null && IsChanged( nameof( sent.ViewProfileAddress ) ) )
            {
                refusal = ChatLinkAddress.WhyNot( viewProfileAddress, ChatLinkAddress.PersonGuidName, ChatLinkAddress.PersonIdName );
                refusal = refusal == null ? null : "View Profile Address: " + refusal;
            }

            if ( refusal == null && IsChanged( nameof( sent.MenuLinks ) ) )
            {
                refusal = ChatMenuLink.WhyNot( links );
            }

            // Rock's own attribute is stored as none chosen, so that it is made again where it is missing.
            var pointsIconGuid = sent.PointsIcon?.Value.AsGuidOrNull();
            var pointsAttributeGuid = sent.PointsAttribute?.Value.AsGuidOrNull();
            pointsAttributeGuid = pointsAttributeGuid == ChatPointsAttribute.Own ? null : pointsAttributeGuid;

            if ( refusal == null && pointsIconGuid.HasValue && IsChanged( nameof( sent.PointsIcon ) ) )
            {
                refusal = whyNotPointsIcon?.Invoke( pointsIconGuid.Value );
            }

            if ( refusal == null && pointsAttributeGuid.HasValue && IsChanged( nameof( sent.PointsAttribute ) ) )
            {
                refusal = whyNotPointsAttribute?.Invoke( pointsAttributeGuid.Value );
            }

            if ( refusal != null )
            {
                return new ChatConfigurationSaveResult { RefusalMessage = refusal };
            }

            var result = new ChatConfigurationSaveResult
            {
                IsSaved = true,
                ChatAddress = address,
                Changed = changed,
                Configuration = new ChatPlatformConfiguration
                {
                    AreChatProfilesVisible = sent.AreChatProfilesVisible,
                    IsOpenDirectMessagingAllowed = sent.IsOpenDirectMessagingAllowed,
                    MinimumAge = sent.MinimumAge,
                    DirectMessageAccessDataViewGuid = sent.DirectMessageAccessDataView?.Value.AsGuidOrNull(),
                    // Once each, in its first place, and people only: a badge is matched to its
                    // holders by person id, and the picker's own limits hold in the browser alone.
                    ChatBadgeDataViewGuids = ( sent.ChatBadgeDataViews ?? new List<ListItemBag>() )
                        .Select( item => item?.Value.AsGuidOrNull() )
                        .Where( guid => guid.HasValue )
                        .Select( guid => guid.Value )
                        .Distinct()
                        .Where( guid => isPersonDataView( guid ) )
                        .ToList(),
                    ProfileCardLavaTemplate = sent.ProfileCardLavaTemplate.IsNotNullOrWhiteSpace() ? sent.ProfileCardLavaTemplate : null,
                    ProfileCardEnabledLavaCommands = ( sent.ProfileCardEnabledLavaCommands ?? new List<ListItemBag>() )
                        .Select( item => item?.Value?.Trim() )
                        .Where( command => command.IsNotNullOrWhiteSpace() )
                        .Distinct()
                        .ToList(),
                    AreGifsEnabled = sent.AreGifsEnabled,
                    IsMissedEmailEnabled = sent.IsMissedEmailEnabled ?? false,
                    IsAiConnectionAllowed = sent.IsAiConnectionAllowed,
                    ViewProfileAddress = viewProfileAddress,
                    MenuLinks = links.Select( link => new ChatMenuLink { Title = link.Title, Url = link.Url, IconCssClass = ChatMenuLink.ReadIcon( link.IconCssClass ) } ).ToList(),
                    PointsIconGuid = pointsIconGuid,
                    PointsAttributeGuid = pointsAttributeGuid
                }
            };

            var points = IsChanged( nameof( sent.ArePointsEnabled ) ) ? sent.ArePointsEnabled : null;
            result.ArePointsEnabled = pointsSetting?.Invoke( points );

            // A timeout can mean the answer was lost. Never infer a switch value from it.
            if ( points.HasValue && result.ArePointsEnabled != points )
            {
                return new ChatConfigurationSaveResult
                {
                    ErrorMessage = "The chat platform did not confirm Chat Points. Rock settings were not saved. Reload to check the switch and try again."
                };
            }

            // From the platform's answer, not the screen's, so any save restores a missing attribute
            // while points are on and none turns them back on. One the church chose is its own to keep.
            bool EnsureOwn() => ( IsChanged( nameof( sent.PointsAttribute ) ) ? pointsAttributeGuid : Read().PointsAttributeGuid ).HasValue || EnsurePointsAttribute();
            if ( result.ArePointsEnabled == true && !( ensurePointsAttribute ?? EnsureOwn )() )
            {
                return new ChatConfigurationSaveResult
                {
                    ErrorMessage = "Chat Points is on, but Rock could not prepare the Person attribute for reports. Check for an existing ChatPoints key and save again."
                };
            }

            return result;
        }

        /// <summary>
        /// Creates the reporting attribute only after the platform confirms points are on.
        /// Serialize the lookup and creation across requests and Rock nodes.
        /// </summary>
        private static bool EnsurePointsAttribute()
        {
            const string key = "ChatPoints";
            var guid = Rock.SystemGuid.Attribute.PERSON_CHAT_POINTS.AsGuid();
            var locks = RockApp.Current.GetRequiredService<IDistributedLockProvider>();

            using ( var handle = locks.TryAcquire( typeof( ChatPlatformConfigurationService ), key, TimeSpan.FromSeconds( 10 ) ) )
            {
                if ( !handle.IsAcquired )
                {
                    return false;
                }

                // Keep the local guarantee when distributed locking is disabled.
                lock ( _pointsAttributeLock )
                using ( var context = RockApp.Current.CreateRockContext() )
                {
                    var personTypeId = EntityTypeCache.GetId<Person>();
                    var integerTypeId = FieldTypeCache.GetId( Rock.SystemGuid.FieldType.INTEGER.AsGuid() );
                    var attributes = new AttributeService( context );
                    var existing = attributes.Queryable().FirstOrDefault( a => a.Guid == guid );

                    if ( existing != null )
                    {
                        return existing.IsActive && existing.Key == key && existing.EntityTypeId == personTypeId
                            && existing.EntityTypeQualifierColumn.IsNullOrWhiteSpace() && existing.FieldTypeId == integerTypeId;
                    }

                    // A church may already use this key for unrelated data. Never take it over.
                    if ( !personTypeId.HasValue || !integerTypeId.HasValue
                        || attributes.GetByEntityTypeId( personTypeId ).Any( a => a.Key == key ) )
                    {
                        return false;
                    }

                    context.WrapTransaction( () =>
                    {
                        // A deleted attribute loses all its values even though its replacement has the same Guid.
                        Change( context, stored =>
                        {
                            if ( stored.LastResentPointsAttributeGuid == guid )
                            {
                                stored.LastResentPointsAttributeGuid = null;
                            }
                        } );

                        var attribute = new Rock.Model.Attribute
                        {
                            Guid = guid,
                            EntityTypeId = personTypeId,
                            FieldTypeId = integerTypeId.Value,
                            IsSystem = true,
                            Name = "Chat Points",
                            Key = key,
                            Description = "Each person's total is written by chat. Never edit this value by hand.",
                            DefaultValue = "0"
                        };
                        attributes.Add( attribute );
                        context.SaveChanges();

                        var rule = new Auth
                        {
                            EntityTypeId = EntityTypeCache.GetId<Rock.Model.Attribute>().Value,
                            EntityId = attribute.Id,
                            Action = Authorization.EDIT,
                            AllowOrDeny = "D",
                            SpecialRole = SpecialRole.AllUsers
                        };
                        new AuthService( context ).Add( rule );
                        context.SaveChanges();
                        Authorization.RefreshAction( rule.EntityTypeId, attribute.Id, rule.Action, context );
                    } );

                    return true;
                }
            }
        }

        /// <summary>
        /// The settings as the database holds them, for a caller that acts on them for everyone at
        /// once: this server's cached settings may be older than a save made on another. The signing
        /// key stays encrypted.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The settings.</returns>
        /// <exception cref="InvalidOperationException">They are missing or unreadable, which is not the same as rules that keep nobody out.</exception>
        internal static ChatPlatformConfiguration ReadSavedOrThrow( RockContext rockContext )
        {
            return ParseSaved( new AttributeService( rockContext ).GetSystemSettingValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION ) )
                ?? throw new InvalidOperationException( "The chat settings could not be read from the database." );
        }

        /// <summary>
        /// A Data View reference the screen can render. The text is filled in by the
        /// block, which has the cache; the value alone is what is stored and sent back.
        /// </summary>
        private static ListItemBag ToListItem( Guid? guid )
        {
            return guid.HasValue
                ? new ListItemBag { Value = guid.Value.ToString() }
                : null;
        }
    }
}
