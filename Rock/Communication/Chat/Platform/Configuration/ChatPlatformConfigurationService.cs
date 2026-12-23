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
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;

using ConnectedServicesChatBag = Rock.ViewModels.Blocks.Administration.SparkConnectedServices.ChatConfigurationBag;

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
                [nameof( ChatConfigurationBag.ChatPage )] = ( stored, sent ) => stored.ChatPageGuid = sent.ChatPageGuid,
                [nameof( ChatConfigurationBag.AreLinkPreviewsEnabled )] = ( stored, sent ) => stored.AreLinkPreviewsEnabled = sent.AreLinkPreviewsEnabled,
                [nameof( ChatConfigurationBag.IsAiConnectionAllowed )] = ( stored, sent ) => stored.IsAiConnectionAllowed = sent.IsAiConnectionAllowed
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
        /// Ties the chat settings to the database Rock is running on now: when staff say Rock moved, or
        /// that chat may go on from a restored backup, and once for a church that turned chat on
        /// before this was kept.
        /// </summary>
        /// <returns>False where the database could not be named, and nothing was changed.</returns>
        public static bool SaveDatabaseIdentity()
        {
            var identity = ReadDatabaseIdentity();
            if ( identity.IsNullOrWhiteSpace() )
            {
                return false;
            }

            Change( stored =>
            {
                stored.DatabaseIdentity = identity;
                stored.IsPausedAfterRestore = false;
            } );

            return true;
        }

        /// <summary>
        /// Stores the settings an administrator changed. Every other one is left exactly as it
        /// sits in storage, so a save from a screen opened earlier cannot undo what somebody
        /// saved since, nor the enabling of chat.
        /// </summary>
        /// <param name="configuration">The settings to take the changed ones from.</param>
        /// <param name="changed">The names of the changed settings, as <see cref="ChurchSettings"/> has them.</param>
        public static void SaveChurchSettings( ChatPlatformConfiguration configuration, IEnumerable<string> changed )
        {
            using ( var context = RockApp.Current.CreateRockContext() )
            {
                Change( context, stored =>
                {
                    var before = SettingsInFullCopy( stored );

                    foreach ( var name in changed )
                    {
                        if ( ChurchSettings.TryGetValue( name, out var store ) )
                        {
                            store( stored, configuration );
                        }
                    }

                    if ( SettingsInFullCopy( stored ) != before )
                    {
                        StampSyncRequired( context, stored, false );
                    }
                } );
            }

            ChatPlatformSyncHelper.FollowRequiredSync();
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
        /// Stores what the platform issued when chat was enabled, encrypting the signing
        /// key on the way, lets people in and wakes what chat ships, all or nothing. The church's own
        /// settings are left exactly as they are. Where somebody else finished setting chat up
        /// meanwhile, theirs stays and nothing is changed.
        /// </summary>
        /// <param name="entry">The credentials enabling chat returned.</param>
        /// <exception cref="InvalidOperationException">The database could not be named. Stored without its name, a copy of it could not be told from the church's own.</exception>
        public static void SavePlatformCredentials( ConnectedServicesChatEntry entry )
        {
            if ( entry == null )
            {
                return;
            }

            var identity = ReadDatabaseIdentity();
            if ( identity.IsNullOrWhiteSpace() )
            {
                throw new InvalidOperationException( "Rock could not read which database it runs on." );
            }

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                context.WrapTransaction( () =>
                {
                    var isFirst = false;

                    Change( context, stored =>
                    {
                        // Asked under the lock: two people may press Enable at once, and the platform
                        // gives each a tenant and a key of their own.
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
                        stored.IsDoorOpen = true;
                    } );

                    if ( isFirst )
                    {
                        ChatShippedObjects.Wake( context );
                    }
                } );
            }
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
                    copy.BeganAt = After( After( context.ReadDatabaseTime(), stored.LastSyncCopy?.BeganAt ), stored.SyncRequiredSince );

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
        /// Notes a full copy about to be sent while the platform still refuses them after a restore, so
        /// that it is known as this Rock's own even where its answer never arrives.
        /// </summary>
        /// <param name="submissionId">The copy's id.</param>
        internal static void NoteSubmissionSinceRestore( Guid submissionId )
        {
            Change( stored => stored.SubmissionsSinceRestore?.Add( submissionId ) );
        }

        /// <summary>
        /// Pauses chat where the platform refused a full copy because this Rock went back in time, as
        /// restoring a backup does, unless somebody already said that chat may go on from this restore.
        /// </summary>
        /// <param name="tenantId">The tenant the copy was sent for.</param>
        /// <param name="submissionId">The refused copy's id.</param>
        /// <param name="previousSubmissionId">The copy the platform had before it, or null where it named none.</param>
        /// <returns><c>true</c> when chat is paused.</returns>
        internal static bool PauseAfterRestore( Guid? tenantId, Guid submissionId, Guid? previousSubmissionId )
        {
            return Change( stored =>
            {
                if ( stored.TenantId != tenantId )
                {
                    return;
                }

                var isAnswered = previousSubmissionId.HasValue && stored.SubmissionsSinceRestore?.Contains( previousSubmissionId.Value ) == true;

                stored.IsPausedAfterRestore |= !isAnswered;
                stored.SubmissionsSinceRestore = new List<Guid> { submissionId };
            } ).IsPausedAfterRestore;
        }

        /// <summary>
        /// Notes that the platform takes this Rock's full copies again, so a later restore pauses
        /// chat anew.
        /// </summary>
        internal static void ForgetRestore()
        {
            Change( stored => stored.SubmissionsSinceRestore = null );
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
                ChatPage = configuration.ChatPageGuid.HasValue
                    ? new PageRouteValueBag { Page = new ListItemBag { Value = configuration.ChatPageGuid.Value.ToString() } }
                    : null,
                AreLinkPreviewsEnabled = configuration.AreLinkPreviewsEnabled,
                IsAiConnectionAllowed = configuration.IsAiConnectionAllowed,
                ProjectUrl = configuration.ProjectUrl,
                PublishableKey = configuration.PublishableKey,
                TenantId = configuration.TenantId?.ToString(),
                Kid = configuration.Kid,
                IsChurchKeyPresent = configuration.PrivateKey.IsNotNullOrWhiteSpace()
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
        /// <returns>The outcome, carrying the settings to store when the save is allowed.</returns>
        public static ChatConfigurationSaveResult SaveConfiguration( ValidPropertiesBox<ChatConfigurationBag> box, bool isAuthorizedToEdit, Func<Guid, bool> isPersonDataView,
            Func<bool?, bool?> pointsSetting = null )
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

            var result = new ChatConfigurationSaveResult
            {
                IsSaved = true,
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
                    IsMissedEmailEnabled = sent.IsMissedEmailEnabled ?? true,
                    ChatPageGuid = sent.ChatPage?.Page?.Value.AsGuidOrNull(),
                    AreLinkPreviewsEnabled = sent.AreLinkPreviewsEnabled,
                    IsAiConnectionAllowed = sent.IsAiConnectionAllowed
                }
            };

            var points = changed.Contains( nameof( sent.ArePointsEnabled ), StringComparer.OrdinalIgnoreCase ) ? sent.ArePointsEnabled : null;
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
            // while points are on and none turns them back on.
            if ( result.ArePointsEnabled == true && !ChatPointsExtension.PersonAttributeGuid.HasValue && !EnsurePointsAttribute() )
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
        /// The line the Chat Configuration block shows under the missed chat email's settings:
        /// why no email is sent, or what the job last did.
        /// </summary>
        /// <param name="state">Whether missed chat emails go out, and if not, why.</param>
        /// <param name="job">The Chat Platform Events job, or null where it is missing.</param>
        /// <param name="now">The organization's time now, which says whether the last run was today.</param>
        /// <returns>The line.</returns>
        public static ChatMissedEmailStatusBag ToMissedEmailStatus( ChatPlatformEventHelper.MissedEmailState state, ServiceJob job, DateTime now )
        {
            const string noEmail = "No email is sent.";

            // The job does the sending, so a job that cannot run outranks everything else.
            if ( job == null )
            {
                return new ChatMissedEmailStatusBag { Heading = noEmail, Message = "The Chat Platform Events job is missing.", IsWarning = true };
            }

            if ( job.IsActive != true )
            {
                return new ChatMissedEmailStatusBag { Heading = noEmail, Message = "The Chat Platform Events job is inactive.", IsWarning = true };
            }

            // Asked for only while the switch is on: off is the church's choice, and the job's own
            // last line already says what became of the events.
            if ( state == ChatPlatformEventHelper.MissedEmailState.NoChatPage )
            {
                return new ChatMissedEmailStatusBag { Heading = noEmail, Message = "Choose a chat page to send these emails.", IsWarning = true };
            }

            if ( state == ChatPlatformEventHelper.MissedEmailState.NoPublicAddress )
            {
                return new ChatMissedEmailStatusBag { Heading = noEmail, Message = "Set the Public Application Root global attribute to send these emails.", IsWarning = true };
            }

            if ( !job.LastRunDateTime.HasValue )
            {
                return new ChatMissedEmailStatusBag { Message = "The Chat Platform Events job has not run yet." };
            }

            var lastRun = job.LastRunDateTime.Value;
            var when = lastRun.Date == now.Date
                ? lastRun.ToString( "h:mm tt", CultureInfo.InvariantCulture )
                : lastRun.ToString( "MMM d 'at' h:mm tt", CultureInfo.InvariantCulture );

            return new ChatMissedEmailStatusBag
            {
                Heading = $"Last run {when}:",
                Message = job.LastStatusMessage,
                // The job warns only where someone must act, such as a template that is missing or
                // inactive; a run under way says Running and is no warning.
                IsWarning = job.LastStatus == "Warning" || job.LastStatus == "Exception"
            };
        }

        /// <summary>
        /// The chat card's state on the Connected Services page as the browser may see it.
        /// The signing key that arrived with these settings is absent, because a bag that
        /// carries a key is a bag that can leak one; nothing on the card needs it.
        /// </summary>
        /// <remarks>
        /// This and <see cref="MayEnable"/> read whether the organization has been set up,
        /// never whether chat can run. The two disagree on the organization whose stored
        /// signing key this installation cannot decrypt, and reading the second would offer
        /// that organization an Enable that mints a new key and strands the tenant it
        /// already has.
        /// </remarks>
        /// <param name="stored">The settings as stored.</param>
        /// <returns>A bag safe to hand to a browser.</returns>
        public static ConnectedServicesChatBag ToCardBag( ChatPlatformConfiguration stored )
        {
            var configuration = stored ?? new ChatPlatformConfiguration();

            if ( configuration.State == ChatState.NotSetUp )
            {
                return new ConnectedServicesChatBag { IsEnabled = false };
            }

            return new ConnectedServicesChatBag
            {
                IsEnabled = true,
                TenantId = configuration.TenantId?.ToString(),
                ProjectUrl = configuration.ProjectUrl,
                IsCredentialUnreadable = configuration.IsEnabledWithoutCredentials
            };
        }

        /// <summary>
        /// Whether this organization may be set up on the chat platform. False once it
        /// has been, because enabling a second time mints a second signing key and
        /// orphans the first, and nothing here can rotate or retire one.
        /// </summary>
        /// <param name="stored">The settings as stored.</param>
        /// <returns><c>true</c> when Enable may be offered and acted on.</returns>
        public static bool MayEnable( ChatPlatformConfiguration stored )
        {
            return ( stored ?? new ChatPlatformConfiguration() ).State == ChatState.NotSetUp;
        }

        /// <summary>
        /// The minimum age as the database holds it, for a caller that acts on it for everyone at
        /// once: this server's cached settings may be older than a save made on another.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The minimum age, or null where the church has none.</returns>
        /// <exception cref="InvalidOperationException">The settings are missing or unreadable, which is not the same as no minimum age.</exception>
        internal static int? ReadSavedMinimumAge( RockContext rockContext )
        {
            var stored = ParseSaved( new AttributeService( rockContext ).GetSystemSettingValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION ) );

            return stored != null ? stored.MinimumAge : throw new InvalidOperationException( "The chat settings could not be read from the database." );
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
