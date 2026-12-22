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
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Bus.Locking;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Configuration;
using Rock.Model;
using Rock.SystemKey;
using Rock.Tests.Shared.TestFramework;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Utility;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Tests.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// The church's chat settings: how they are stored, what is encrypted, when they
    /// are complete enough for chat to run, and which writer owns which field.
    /// </summary>
    [TestClass]
    public class ChatPlatformConfigurationTests
    {
        private const string PrivateKey = "{\"kty\":\"EC\",\"crv\":\"P-256\",\"kid\":\"kid-1\",\"d\":\"secret-part\"}";
        private const string Undecryptable = "not-something-this-installation-can-decrypt";

        // Chat's credentials are only ever stored with the name of the database they are stored in.
        private IDisposable _database;

        [TestInitialize]
        public void NameTheDatabase()
        {
            _database = ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" );
        }

        [TestCleanup]
        public void ForgetTheDatabase()
        {
            _database.Dispose();
        }

        #region Round trip

        [TestMethod]
        public void SaveBothHalves_ThenRead_RoundTripsEverySetting()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var badgeOne = Guid.NewGuid();
                var badgeTwo = Guid.NewGuid();
                var dmAccess = Guid.NewGuid();
                var tenantId = Guid.NewGuid();

                SaveChurchSettings( new ChatPlatformConfiguration
                {
                    AreChatProfilesVisible = true,
                    IsOpenDirectMessagingAllowed = true,
                    MinimumAge = 13,
                    DirectMessageAccessDataViewGuid = dmAccess,
                    ChatBadgeDataViewGuids = new List<Guid> { badgeOne, badgeTwo },
                    ProfileCardLavaTemplate = "{{ Person.NickName }}",
                    ProfileCardEnabledLavaCommands = new List<string> { "RockEntity", "Sql" }
                } );

                SavePlatformCredentials( Credentials( tenantId ) );

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsTrue( read.AreChatProfilesVisible );
                Assert.IsTrue( read.IsOpenDirectMessagingAllowed );
                Assert.AreEqual( 13, read.MinimumAge );
                Assert.AreEqual( dmAccess, read.DirectMessageAccessDataViewGuid );
                CollectionAssert.AreEqual( new List<Guid> { badgeOne, badgeTwo }, read.ChatBadgeDataViewGuids );
                Assert.AreEqual( "{{ Person.NickName }}", read.ProfileCardLavaTemplate );
                CollectionAssert.AreEqual( new List<string> { "RockEntity", "Sql" }, read.ProfileCardEnabledLavaCommands );
                Assert.AreEqual( tenantId, read.TenantId );
                Assert.AreEqual( "https://example.supabase.co", read.ProjectUrl );
                Assert.AreEqual( "sb_publishable_test", read.PublishableKey );
                Assert.AreEqual( "platform-kid-1", read.Kid );
                Assert.AreEqual( PrivateKey, read.PrivateKey );
            }
        }

        [TestMethod]
        public void SavePlatformCredentials_StoresNoReadablePrivateKey_AndReadReturnsItDecrypted()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                SavePlatformCredentials( Credentials() );

                var stored = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

                Assert.IsFalse( stored.Contains( "secret-part" ), "the stored settings carry the key in the clear" );
                Assert.AreEqual( PrivateKey, ChatPlatformConfigurationService.Read().PrivateKey );
            }
        }

        [TestMethod]
        public void Read_WhenTheStoredKeyCannotBeDecrypted_ReportsNoKey()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                // A database restored onto an installation with a different encryption key
                // decrypts to nothing. The church genuinely cannot sign anything, so reading
                // the key as absent is right.
                SeedStored( new ChatPlatformConfiguration
                {
                    PrivateKey = Undecryptable,
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test"
                } );

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsNull( read.PrivateKey );
                Assert.IsFalse( read.IsConfigured );
            }
        }

        [TestMethod]
        public void Read_WhenNothingWasEverSaved_IsNotConfiguredAndDoesNotThrow()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsNotNull( read );
                Assert.IsFalse( read.IsConfigured );
            }
        }

        [TestMethod]
        public void Stored_CarriesNothingThatIsNotStored()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                SavePlatformCredentials( Credentials() );

                var json = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

                Assert.IsFalse( json.Contains( "IsConfigured" ) );
                Assert.IsFalse( json.Contains( "HasBeenEnabled" ) );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_WithGifsEnabled_ReadsBackEnabled()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                SaveChurchSettings( new ChatPlatformConfiguration { AreGifsEnabled = true } );

                Assert.IsTrue( ChatPlatformConfigurationService.Read().AreGifsEnabled );
            }
        }

        [TestMethod]
        public void Read_WhenNothingWasEverSaved_HasGifsOff()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                Assert.IsFalse( ChatPlatformConfigurationService.Read().AreGifsEnabled, "GIFs are off until a church turns them on" );
            }
        }

        [TestMethod]
        public void Read_SettingsStoredBeforeTheMissedEmailSwitch_ReadItOn()
        {
            // Every church that upgrades holds settings written before the switch existed, so its
            // absence must read as on, the default the church turns off.
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, "{\"AreGifsEnabled\":true,\"MinimumAge\":13}" );
                RockCache.ClearAllCachedItems( false );

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsTrue( read.AreGifsEnabled, "the stored settings were read" );
                Assert.IsTrue( read.IsMissedEmailEnabled, "an absent switch reads on" );
                Assert.IsNull( read.ChatPageGuid );
            }
        }

        [TestMethod]
        public void Read_WhenNothingWasEverSaved_HasMissedEmailsOnAndNoChatPage()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsTrue( read.IsMissedEmailEnabled );
                Assert.IsNull( read.ChatPageGuid );
            }
        }

        [TestMethod]
        public void Points_OnlyAnActiveWholeNumberAttributeForAllPeopleGetsAWriter()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var context = RockApp.Current.CreateRockContext();
                context.Set<EntityType>().Add( new EntityType { Id = 11, Name = typeof( Person ).FullName, AssemblyName = typeof( Person ).AssemblyQualifiedName } );
                context.Set<FieldType>().Add( new FieldType { Id = 13, Guid = Rock.SystemGuid.FieldType.INTEGER.AsGuid() } );
                var options = new Rock.Communication.Chat.Platform.Events.ChatPlatformEventHelper.DeliveryOptions();
                Guid Add( int id, int fieldType, int entityType, bool active, string qualifier = "" )
                {
                    var attribute = new Rock.Model.Attribute
                    {
                        Id = id,
                        Guid = Guid.NewGuid(),
                        Key = "Total" + id,
                        Name = "Points",
                        FieldTypeId = fieldType,
                        EntityTypeId = entityType,
                        EntityTypeQualifierColumn = qualifier,
                        IsActive = active,
                        Categories = new List<Category>(),
                        AttributeQualifiers = new List<AttributeQualifier>()
                    };
                    context.Set<Rock.Model.Attribute>().Add( attribute );
                    return attribute.Guid;
                }

                var valid = Add( 1, 13, 11, true );
                var wrongType = Add( 2, 14, 11, true );
                var wrongEntity = Add( 3, 13, 12, true );
                var inactive = Add( 4, 13, 11, false );
                var restricted = Add( 5, 13, 11, true, "Id" );
                Assert.IsNotNull( options.ResolvePointsWriter( valid ) );
                Assert.IsNull( options.ResolvePointsWriter( wrongType ) );
                Assert.IsNull( options.ResolvePointsWriter( wrongEntity ) );
                Assert.IsNull( options.ResolvePointsWriter( inactive ) );
                Assert.IsNull( options.ResolvePointsWriter( restricted ) );
                Assert.IsNull( options.ResolvePointsWriter( Guid.NewGuid() ) );
            }
        }

        [TestMethod]
        public void Points_SimultaneousEnablesCreateOneProtectedAttributeAndAReplacementNeedsNewTotals()
        {
            using ( TestHelper.CreateScopedRockApp( services => services.AddSingleton<IDistributedLockProvider>( new NoOpDistributedLockProvider() ) ) )
            {
                PrimeSettingKey();
                var context = RockApp.Current.CreateRockContext();
                var guid = Rock.SystemGuid.Attribute.PERSON_CHAT_POINTS.AsGuid();
                context.Set<EntityType>().Add( new EntityType { Id = 11, Name = typeof( Person ).FullName, AssemblyName = typeof( Person ).AssemblyQualifiedName } );
                context.Set<EntityType>().Add( new EntityType { Id = 12, Name = typeof( Rock.Model.Attribute ).FullName, AssemblyName = typeof( Rock.Model.Attribute ).AssemblyQualifiedName } );
                context.Set<FieldType>().Add( new FieldType { Id = 13, Guid = Rock.SystemGuid.FieldType.INTEGER.AsGuid() } );
                var attributes = context.Set<Rock.Model.Attribute>();

                ChatConfigurationSaveResult Save()
                {
                    return ChatPlatformConfigurationService.SaveConfiguration( new ValidPropertiesBox<ChatConfigurationBag>
                    {
                        Bag = new ChatConfigurationBag { ArePointsEnabled = true },
                        ValidProperties = new List<string> { "arePointsEnabled" }
                    }, true, _ => true, enabled => enabled );
                }

                Parallel.Invoke( () => Assert.IsTrue( Save().IsSaved ), () => Assert.IsTrue( Save().IsSaved ) );
                var attribute = attributes.Single( a => a.Guid == guid );
                Assert.AreEqual( "ChatPoints", attribute.Key );
                Assert.AreEqual( "Chat Points", attribute.Name );
                Assert.AreEqual( 11, attribute.EntityTypeId );
                Assert.AreEqual( 13, attribute.FieldTypeId );
                Assert.IsTrue( attribute.IsSystem && attribute.IsActive );
                Assert.IsFalse( attribute.ShowOnBulk || attribute.IsPublic || attribute.Categories?.Any() == true );
                var rule = context.Set<Auth>().Single( a => a.EntityTypeId == 12 && a.EntityId == attribute.Id );
                Assert.AreEqual( Rock.Security.Authorization.EDIT, rule.Action );
                Assert.AreEqual( "D", rule.AllowOrDeny );
                Assert.AreEqual( SpecialRole.AllUsers, rule.SpecialRole );

                ChatPlatformConfigurationService.RememberPointsResend( guid );
                // The mock omits Rock's cache invalidation on system setting writes.
                RockCache.ClearAllCachedItems( false );
                Assert.IsTrue( Save().IsSaved );
                Assert.AreEqual( guid, ChatPlatformConfigurationService.Read().LastResentPointsAttributeGuid );
                attributes.Remove( attribute );
                Assert.IsTrue( Save().IsSaved );
                Assert.AreNotSame( attribute, attributes.Single( a => a.Guid == guid ) );
                RockCache.ClearAllCachedItems( false );
                Assert.IsNull( ChatPlatformConfigurationService.Read().LastResentPointsAttributeGuid );

                attributes.Remove( attributes.Single( a => a.Guid == guid ) );
                attributes.Add( new Rock.Model.Attribute { Id = 99, EntityTypeId = 11, Key = "ChatPoints", Guid = Guid.NewGuid() } );
                StringAssert.Contains( Save().ErrorMessage, "ChatPoints" );
                Assert.IsFalse( attributes.Any( a => a.Guid == guid ) );
            }
        }

        [TestMethod]
        public void Points_JobRemembersTheConfirmedDestinationAcrossSettingsSaves()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                SaveChurchSettings( new ChatPlatformConfiguration { MinimumAge = 13 } );
                var destination = Guid.NewGuid();
                ChatPlatformConfigurationService.RememberPointsResend( destination );
                RockCache.ClearAllCachedItems( false );
                Assert.AreEqual( 13, ChatPlatformConfigurationService.Read().MinimumAge );

                SaveChurchSettings( new ChatPlatformConfiguration { MinimumAge = 14 } );
                var stored = ChatPlatformConfigurationService.Read();
                Assert.AreEqual( destination, stored.LastResentPointsAttributeGuid );
                Assert.AreEqual( 14, stored.MinimumAge );
                Assert.IsFalse( ChatPlatformConfigurationService.ToConfigurationBag( stored ).ToJson().Contains( destination.ToString() ) );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_StoresTheMissedEmailSwitchAndTheChatPage()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var chatPage = Guid.NewGuid();

                SaveChurchSettings( new ChatPlatformConfiguration { IsMissedEmailEnabled = false, ChatPageGuid = chatPage } );

                var read = ChatPlatformConfigurationService.Read();
                Assert.IsFalse( read.IsMissedEmailEnabled );
                Assert.AreEqual( chatPage, read.ChatPageGuid );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_WhenTheScreenSentNoMissedEmailSection_KeepsTheStoredSwitchAndChatPage()
        {
            // A screen that changed neither the switch nor the chat page names neither; its save
            // must not turn emails off, nor back on once the church turned them off, nor take away
            // the page, which would stop every email as surely as the switch.
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var storedPage = Guid.NewGuid();
                SeedStored( new ChatPlatformConfiguration { IsMissedEmailEnabled = false, ChatPageGuid = storedPage } );

                ChatPlatformConfigurationService.SaveChurchSettings( new ChatPlatformConfiguration { IsMissedEmailEnabled = true, ChatPageGuid = null, MinimumAge = 16 }, new[] { "minimumAge" } );
                RockCache.ClearAllCachedItems( false );

                var read = ChatPlatformConfigurationService.Read();
                Assert.IsFalse( read.IsMissedEmailEnabled, "the stored switch was overwritten" );
                Assert.AreEqual( storedPage, read.ChatPageGuid, "the stored chat page was cleared" );
                Assert.AreEqual( 16, read.MinimumAge, "the rest of the church half was still saved" );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_WithLinkPreviewsEnabled_ReadsBackEnabled()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                SaveChurchSettings( new ChatPlatformConfiguration { AreLinkPreviewsEnabled = true } );

                Assert.IsTrue( ChatPlatformConfigurationService.Read().AreLinkPreviewsEnabled );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_WithAiAllowed_ReadsBackAllowed()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                SaveChurchSettings( new ChatPlatformConfiguration { IsAiConnectionAllowed = true } );

                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsAiConnectionAllowed );
            }
        }

        [TestMethod]
        public void Read_WhenNothingWasEverSaved_HasLinkPreviewsOff()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                Assert.IsFalse( ChatPlatformConfigurationService.Read().AreLinkPreviewsEnabled, "link previews are off until a church turns them on" );
            }
        }

        #endregion Round trip

        #region Who owns which field

        [TestMethod]
        public void SaveChurchSettings_LeavesThePlatformHalfAndTheKeyExactlyAsStored()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var tenantId = Guid.NewGuid();
                SavePlatformCredentials( Credentials( tenantId ) );
                var storedKey = StoredForm().PrivateKey;

                // The screen has no business writing any of this, so it is given a
                // configuration that names all of it wrongly and must ignore every field.
                SaveChurchSettings( new ChatPlatformConfiguration
                {
                    MinimumAge = 16,
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://attacker.example",
                    PublishableKey = "sb_publishable_attacker",
                    Kid = "attacker-kid",
                    PrivateKey = "{\"kty\":\"EC\",\"d\":\"attacker-part\"}"
                } );

                var read = ChatPlatformConfigurationService.Read();

                Assert.AreEqual( 16, read.MinimumAge );
                Assert.AreEqual( tenantId, read.TenantId );
                Assert.AreEqual( "https://example.supabase.co", read.ProjectUrl );
                Assert.AreEqual( "sb_publishable_test", read.PublishableKey );
                Assert.AreEqual( "platform-kid-1", read.Kid );
                Assert.AreEqual( PrivateKey, read.PrivateKey );
                Assert.AreEqual( storedKey, StoredForm().PrivateKey, "the church half's writer re-encrypted the signing key" );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_NeverTurnsTheTestAppSwitchOn()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                SaveChurchSettings( new ChatPlatformConfiguration { IsDesktopTestAppAllowed = true } );

                Assert.IsFalse( StoredForm().IsDesktopTestAppAllowed );
            }
        }

        [TestMethod]
        [DataRow( "church settings" )]
        [DataRow( "platform credentials" )]
        [DataRow( "database identity" )]
        [DataRow( "sync backoff" )]
        [DataRow( "points resend" )]
        public void EverySave_KeepsTheTestAppSwitchTheAiSwitchAndTheDatabase( string save )
        {
            using ( TestHelper.CreateScopedRockApp() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                PrimeSettingKey();
                SeedStored( new ChatPlatformConfiguration
                {
                    IsDesktopTestAppAllowed = true,
                    IsAiConnectionAllowed = true,
                    DatabaseIdentity = "LIVE-SQL/Rock"
                } );
                var before = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

                switch ( save )
                {
                    case "church settings":
                        // The screen sends the AI switch it shows, and knows nothing of the other two.
                        ChatPlatformConfigurationService.SaveChurchSettings( new ChatPlatformConfiguration { IsAiConnectionAllowed = true, MinimumAge = 16 }, ChatPlatformConfigurationService.ChurchSettings.Keys );
                        break;
                    case "platform credentials":
                        ChatPlatformConfigurationService.SavePlatformCredentials( Credentials() );
                        break;
                    case "database identity":
                        // The same database again would write what is there and prove nothing, so this one also moves.
                        using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "NEW-SQL/Rock" ) )
                        {
                            ChatPlatformConfigurationService.SaveDatabaseIdentity();
                        }
                        break;
                    case "sync backoff":
                        ChatPlatformConfigurationService.SaveSyncBackoff( DateTimeOffset.UtcNow.AddMinutes( 5 ) );
                        break;
                    case "points resend":
                        ChatPlatformConfigurationService.RememberPointsResend( Guid.NewGuid() );
                        break;
                }

                RockCache.ClearAllCachedItems( false );
                var stored = StoredForm();

                Assert.AreNotEqual( before, SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION ), "nothing was saved" );
                Assert.IsTrue( stored.IsDesktopTestAppAllowed );
                Assert.IsTrue( stored.IsAiConnectionAllowed );
                Assert.AreEqual( save == "database identity" ? "NEW-SQL/Rock" : "LIVE-SQL/Rock", stored.DatabaseIdentity );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_WhenTheStoredKeyCannotBeDecrypted_LeavesItByteIdentical()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                // On a database restored onto an installation with a different encryption
                // key the settings screen reads no key at all. It must still not be the
                // thing that takes the church's signing key away.
                SeedStored( new ChatPlatformConfiguration
                {
                    PrivateKey = Undecryptable,
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test"
                } );

                SaveChurchSettings( ChatPlatformConfigurationService.Read() );

                Assert.AreEqual( Undecryptable, StoredForm().PrivateKey, "saving from the configuration screen destroyed the stored signing key" );
            }
        }

        [TestMethod]
        public void AiSwitchAndTheDatabaseChatIsTiedTo_EachSaveKeepsTheOther()
        {
            using ( TestHelper.CreateScopedRockApp() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                PrimeSettingKey();
                SavePlatformCredentials( Credentials() );

                SaveChurchSettings( new ChatPlatformConfiguration { IsAiConnectionAllowed = true } );
                Assert.AreEqual( "LIVE-SQL/Rock", StoredForm().DatabaseIdentity );

                ChatPlatformConfigurationService.OverrideDatabaseIdentity( "NEW-SQL/Rock" );
                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsOnAnotherDatabase );
                Assert.IsTrue( ChatPlatformConfigurationService.SaveDatabaseIdentity() );
                RockCache.ClearAllCachedItems( false );

                var read = ChatPlatformConfigurationService.Read();
                Assert.AreEqual( "NEW-SQL/Rock", read.DatabaseIdentity );
                Assert.IsTrue( read.IsConfigured );
                Assert.IsTrue( read.IsAiConnectionAllowed );

                SavePlatformCredentials( Credentials() );
                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsAiConnectionAllowed );
            }
        }

        [TestMethod]
        public void SavePlatformCredentials_LeavesTheChurchHalfExactlyAsStored()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var dmAccess = Guid.NewGuid();
                var badge = Guid.NewGuid();

                SaveChurchSettings( new ChatPlatformConfiguration
                {
                    AreChatProfilesVisible = true,
                    IsOpenDirectMessagingAllowed = true,
                    MinimumAge = 13,
                    DirectMessageAccessDataViewGuid = dmAccess,
                    ChatBadgeDataViewGuids = new List<Guid> { badge },
                    ProfileCardLavaTemplate = "{{ Person.NickName }}",
                    ProfileCardEnabledLavaCommands = new List<string> { "RockEntity" }
                } );

                SavePlatformCredentials( Credentials() );

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsTrue( read.AreChatProfilesVisible );
                Assert.IsTrue( read.IsOpenDirectMessagingAllowed );
                Assert.AreEqual( 13, read.MinimumAge );
                Assert.AreEqual( dmAccess, read.DirectMessageAccessDataViewGuid );
                CollectionAssert.AreEqual( new List<Guid> { badge }, read.ChatBadgeDataViewGuids );
                Assert.AreEqual( "{{ Person.NickName }}", read.ProfileCardLavaTemplate );
                CollectionAssert.AreEqual( new List<string> { "RockEntity" }, read.ProfileCardEnabledLavaCommands );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_FromAReadingTakenBeforeEnable_DoesNotRevertThePlatformHalf()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                // An administrator opens the settings screen on a church that has not
                // enabled chat, Enable Chat lands while the form is open, and the save
                // carries a reading that predates it.
                SaveChurchSettings( new ChatPlatformConfiguration { MinimumAge = 13 } );
                var beforeEnable = ChatPlatformConfigurationService.Read();

                var tenantId = Guid.NewGuid();
                SavePlatformCredentials( Credentials( tenantId ) );

                beforeEnable.MinimumAge = 16;
                SaveChurchSettings( beforeEnable );

                var read = ChatPlatformConfigurationService.Read();

                Assert.AreEqual( 16, read.MinimumAge );
                Assert.AreEqual( tenantId, read.TenantId, "a save from a stale reading reverted the platform half" );
                Assert.AreEqual( PrivateKey, read.PrivateKey, "a save from a stale reading took the signing key away" );
            }
        }

        [TestMethod]
        [DataRow( "AI in chat" )]
        [DataRow( "the database chat is tied to" )]
        [DataRow( "the desktop test app" )]
        public void ASaveFromAPageOpenedEarlier_KeepsWhatWasSavedSince( string feature )
        {
            using ( TestHelper.CreateScopedRockApp() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                PrimeSettingKey();
                SeedStored( new ChatPlatformConfiguration
                {
                    AreGifsEnabled = true,
                    IsAiConnectionAllowed = true,
                    IsDesktopTestAppAllowed = true,
                    DatabaseIdentity = "LIVE-SQL/Rock"
                } );
                var opened = ChatPlatformConfigurationService.ToConfigurationBag( ChatPlatformConfigurationService.Read() );

                var since = StoredForm();
                switch ( feature )
                {
                    case "AI in chat":
                        since.IsAiConnectionAllowed = false;
                        break;
                    case "the database chat is tied to":
                        since.DatabaseIdentity = "NEW-SQL/Rock";
                        break;
                    case "the desktop test app":
                        since.IsDesktopTestAppAllowed = false;
                        break;
                }
                SeedStored( since );

                // The page still shows everything as it was and changes only GIFs.
                opened.AreGifsEnabled = false;
                var result = ChatPlatformConfigurationService.SaveConfiguration(
                    new ValidPropertiesBox<ChatConfigurationBag> { Bag = opened, ValidProperties = new List<string> { "areGifsEnabled" } }, true, _ => true );
                ChatPlatformConfigurationService.SaveChurchSettings( result.Configuration, result.Changed );
                RockCache.ClearAllCachedItems( false );

                since.AreGifsEnabled = false;
                Assert.AreEqual( since.ToJson(), StoredForm().ToJson(), $"a save from a page opened earlier undid {feature}" );
            }
        }

        [TestMethod]
        public void SaveChurchSettings_StoresTheNamedSettingAndNoOther()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var sent = new ChatPlatformConfiguration
                {
                    AreChatProfilesVisible = true,
                    IsOpenDirectMessagingAllowed = true,
                    MinimumAge = 13,
                    DirectMessageAccessDataViewGuid = Guid.NewGuid(),
                    ChatBadgeDataViewGuids = new List<Guid> { Guid.NewGuid() },
                    ProfileCardLavaTemplate = "{{ Person.NickName }}",
                    ProfileCardEnabledLavaCommands = new List<string> { "RockEntity" },
                    AreGifsEnabled = true,
                    IsMissedEmailEnabled = false,
                    ChatPageGuid = Guid.NewGuid(),
                    AreLinkPreviewsEnabled = true,
                    IsAiConnectionAllowed = true
                };
                var before = new ChatPlatformConfiguration();

                foreach ( var name in ChatPlatformConfigurationService.ChurchSettings.Keys )
                {
                    SeedStored( before );
                    ChatPlatformConfigurationService.SaveChurchSettings( sent, new[] { name } );
                    RockCache.ClearAllCachedItems( false );

                    var stored = StoredForm();
                    var changed = typeof( ChatPlatformConfiguration ).GetProperties()
                        .Where( p => p.CanWrite && p.GetValue( stored ).ToJson() != p.GetValue( before ).ToJson() )
                        .ToList();

                    Assert.AreEqual( 1, changed.Count, $"{name} changed: {string.Join( ", ", changed.Select( p => p.Name ) )}" );
                    StringAssert.StartsWith( changed[0].Name.Replace( "Guids", "s" ), name.TrimEnd( 's' ) );
                    Assert.AreEqual( changed[0].GetValue( sent ).ToJson(), changed[0].GetValue( stored ).ToJson() );
                }
            }
        }

        #endregion Who owns which field

        #region IsConfigured

        [TestMethod]
        public void IsConfigured_WithEveryPartTheGatesNeed_IsTrue()
        {
            Assert.IsTrue( Complete().IsConfigured );
        }

        [TestMethod]
        public void HasBeenEnabled_WhenTheStoredKeyCannotBeDecrypted_IsStillTrue()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                // A database restored onto an installation with a different encryption key.
                // The church cannot chat, but it is live on the chat platform: asking it to
                // enable again would set it up a second time and strand the first.
                SeedStored( new ChatPlatformConfiguration
                {
                    PrivateKey = Undecryptable,
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test"
                } );

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsTrue( read.HasBeenEnabled, "a church that is live on the platform would be offered Enable again" );
                Assert.IsFalse( read.IsConfigured );
            }
        }

        [TestMethod]
        public void HasBeenEnabled_WhenNothingWasEverSaved_IsFalse()
        {
            Assert.IsFalse( new ChatPlatformConfiguration().HasBeenEnabled );
        }

        [TestMethod]
        public void IsConfigured_MissingTenant_IsFalse()
        {
            var configuration = Complete();
            configuration.TenantId = null;

            Assert.IsFalse( configuration.IsConfigured );
        }

        [TestMethod]
        public void IsConfigured_MissingProjectUrl_IsFalse()
        {
            var configuration = Complete();
            configuration.ProjectUrl = null;

            Assert.IsFalse( configuration.IsConfigured );
        }

        [TestMethod]
        public void IsConfigured_MissingPublishableKey_IsFalse()
        {
            var configuration = Complete();
            configuration.PublishableKey = null;

            Assert.IsFalse( configuration.IsConfigured );
        }

        [TestMethod]
        public void IsConfigured_MissingPrivateKey_IsFalse()
        {
            var configuration = Complete();
            configuration.PrivateKey = null;

            Assert.IsFalse( configuration.IsConfigured );
        }

        [TestMethod]
        public void IsConfigured_IsTrueOnlyWhenThisPlatformCanRun()
        {
            var unreadable = Complete();
            unreadable.PrivateKey = null;

            Assert.IsTrue( Complete().IsConfigured );
            Assert.IsFalse( unreadable.IsConfigured );
            Assert.IsFalse( new ChatPlatformConfiguration().IsConfigured );
        }

        #endregion IsConfigured

        #region Group Type Detail

        [TestMethod]
        public void ChatSection_IsShownWhenEitherChatProviderIsConfigured()
        {
            Assert.IsTrue( new ChatPlatformConfiguration().IsChatSectionShown( true ), "a church on the previous provider lost its chat settings" );
            Assert.IsTrue( Complete().IsChatSectionShown( false ), "a church on this platform sees no chat settings on a group type" );
            Assert.IsFalse( new ChatPlatformConfiguration().IsChatSectionShown( false ) );
        }

        #endregion Group Type Detail

        #region Helpers

        private static ChatPlatformConfiguration Complete()
        {
            return new ChatPlatformConfiguration
            {
                PrivateKey = PrivateKey,
                TenantId = Guid.NewGuid(),
                ProjectUrl = "https://example.supabase.co",
                PublishableKey = "sb_publishable_test",
                Kid = "platform-kid-1"
            };
        }

        private static ConnectedServicesChatEntry Credentials( Guid? tenantId = null )
        {
            return new ConnectedServicesChatEntry
            {
                TenantId = tenantId ?? Guid.NewGuid(),
                ProjectUrl = "https://example.supabase.co",
                PublishableKey = "sb_publishable_test",
                Kid = "platform-kid-1",
                PrivateKey = PrivateKey
            };
        }

        /// <summary>
        /// Stores the whole church half, then flushes the settings cache. On a live
        /// installation the attribute save hook does that flush, which is what lets
        /// the next write read what the last one left. The mock context these tests
        /// run against never fires the hook, so without this a writer's own re-read
        /// sees the settings as they were before the previous write.
        /// </summary>
        private static void SaveChurchSettings( ChatPlatformConfiguration configuration )
        {
            ChatPlatformConfigurationService.SaveChurchSettings( configuration, ChatPlatformConfigurationService.ChurchSettings.Keys );
            RockCache.ClearAllCachedItems( false );
        }

        /// <inheritdoc cref="SaveChurchSettings" />
        private static void SavePlatformCredentials( ConnectedServicesChatEntry entry )
        {
            ChatPlatformConfigurationService.SavePlatformCredentials( entry );
            RockCache.ClearAllCachedItems( false );
        }

        /// <summary>
        /// The settings exactly as storage holds them, signing key still encrypted.
        /// </summary>
        private static ChatPlatformConfiguration StoredForm()
        {
            return SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION )
                .FromJsonOrNull<ChatPlatformConfiguration>();
        }

        private static void SeedStored( ChatPlatformConfiguration stored )
        {
            SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, stored.ToJson() );
            RockCache.ClearAllCachedItems( false );
        }

        /// <summary>
        /// Inserts the placeholder Attribute row the setting is stored in. Without it
        /// the first write takes the insert branch, which resolves a field type the mock
        /// context does not have.
        /// </summary>
        private static void PrimeSettingKey()
        {
            var rockContext = RockApp.Current.CreateRockContext();

            rockContext.Set<Rock.Model.Attribute>().Add( new Rock.Model.Attribute
            {
                Id = 1,
                EntityTypeId = null,
                EntityTypeQualifierColumn = Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER,
                EntityTypeQualifierValue = string.Empty,
                Key = SystemSetting.CHAT_PLATFORM_CONFIGURATION,
                Name = SystemSetting.CHAT_PLATFORM_CONFIGURATION.SplitCase(),
                DefaultValue = string.Empty,
                Guid = Guid.NewGuid(),
                Categories = new List<Category>(),
                AttributeQualifiers = new List<AttributeQualifier>()
            } );

            SystemSettings.Remove();
        }

        #endregion Helpers
    }
}
