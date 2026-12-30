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
using Rock.Communication.Chat;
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

        #region Settings from before it was kept whether chat is wanted

        [TestMethod]
        [DataRow( "{\"TenantId\":\"11111111-1111-4111-8111-111111111111\"}", true, DisplayName = "set up, and nothing said" )]
        [DataRow( "{\"TenantId\":\"11111111-1111-4111-8111-111111111111\",\"IsWanted\":false,\"IsDoorOpen\":false}", false, DisplayName = "turned off" )]
        [DataRow( "{\"MinimumAge\":13}", false, DisplayName = "never set up" )]
        public void SettingsThatSayNothingOfBeingWanted_AreOnOnlyWhereChatWasSetUp( string stored, bool isOn )
        {
            var settings = stored.FromJsonOrThrow<ChatPlatformConfiguration>();

            Assert.AreEqual( isOn, settings.IsWanted );
            Assert.AreEqual( isOn, settings.IsDoorOpen );
            Assert.AreEqual( isOn, settings.IsAwake );

            var again = settings.ToJson().FromJsonOrThrow<ChatPlatformConfiguration>();
            Assert.AreEqual( isOn, again.IsWanted, "and saving something else keeps it" );
        }

        [TestMethod]
        public void WhatChatShipsIsOfferedThroughAPauseAndNoLongerOnceTheServiceHasEnded()
        {
            ChatPlatformConfiguration Settings() => new ChatPlatformConfiguration { TenantId = Guid.NewGuid(), ProjectUrl = "https://example.supabase.co", PublishableKey = "sb_publishable_test", PrivateKey = "made-up" };

            var paused = Settings();
            paused.IsPausedAfterRestore = true;
            Assert.AreEqual( ChatState.Paused, paused.State );
            Assert.IsTrue( paused.IsAwake );

            var ended = Settings();
            ended.ServiceEndsAt = DateTimeOffset.UtcNow.AddMinutes( -1 );
            Assert.AreEqual( ChatState.Ended, ended.State );
            Assert.IsFalse( ended.IsAwake );
        }

        #endregion Settings from before it was kept whether chat is wanted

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
                    IsWanted = true,
                    IsDoorOpen = true,
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test"
                } );

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsNull( read.PrivateKey );
                Assert.AreEqual( ChatState.Unreadable, read.State );
            }
        }

        [TestMethod]
        public void Read_WhenNothingWasEverSaved_IsNotSetUpAndDoesNotThrow()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsNotNull( read );
                Assert.AreEqual( ChatState.NotSetUp, read.State );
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

                foreach ( var derived in typeof( ChatPlatformConfiguration ).GetProperties().Where( p => !p.CanWrite ) )
                {
                    Assert.IsFalse( json.Contains( $"\"{derived.Name}\"" ), derived.Name );
                }

                Assert.IsFalse( json.Contains( "IsOnAnotherDatabase" ) );
                Assert.IsFalse( json.Contains( "IsDatabaseUnreadable" ) );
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
        public void Read_SettingsStoredBeforeTheMissedEmailSwitch_ReadItOff()
        {
            // An update must not start sending email by itself, so a switch nobody ever chose is off.
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, "{\"AreGifsEnabled\":true,\"MinimumAge\":13}" );
                RockCache.ClearAllCachedItems( false );

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsTrue( read.AreGifsEnabled, "the stored settings were read" );
                Assert.IsFalse( read.IsMissedEmailEnabled, "an absent switch reads off" );
                Assert.IsNull( read.ChatPageGuid );
            }
        }

        [TestMethod]
        public void Read_WhenNothingWasEverSaved_HasMissedEmailsOffAndNoChatPage()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                var read = ChatPlatformConfigurationService.Read();

                Assert.IsFalse( read.IsMissedEmailEnabled );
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
        public void Points_WithAnotherAttributeChosenRocksOwnIsNotMade()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var context = RockApp.Current.CreateRockContext();
                ChatConfigurationSaveResult Save( Guid? chosen, params string[] changed )
                {
                    return ChatPlatformConfigurationService.SaveConfiguration( new ValidPropertiesBox<ChatConfigurationBag>
                    {
                        Bag = new ChatConfigurationBag { ArePointsEnabled = true, PointsAttribute = new ListItemBag { Value = chosen.ToString() } },
                        ValidProperties = changed.ToList()
                    }, true, _ => true, enabled => true );
                }

                Assert.IsTrue( Save( Guid.NewGuid(), "arePointsEnabled", "pointsAttribute" ).IsSaved );

                // One chosen earlier counts as well, on a save that does not name it.
                SaveChurchSettings( new ChatPlatformConfiguration { PointsAttributeGuid = Guid.NewGuid() } );
                Assert.IsTrue( Save( null, "arePointsEnabled" ).IsSaved );
                Assert.IsFalse( context.Set<Rock.Model.Attribute>().Any( a => a.Key == "ChatPoints" ) );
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
        public void SaveChurchSettings_StoresTheMissedEmailSwitch()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                SaveChurchSettings( new ChatPlatformConfiguration { IsMissedEmailEnabled = true } );

                Assert.IsTrue( ChatPlatformConfigurationService.Read().IsMissedEmailEnabled );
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

        /// <summary>
        /// The screen has no switch for link previews and no choice of page, so no save from it
        /// changes what an earlier version stored, whatever a browser names.
        /// </summary>
        [TestMethod]
        public void SaveChurchSettings_KeepsLinkPreviewsAndTheChatPageAsStored()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var page = Guid.NewGuid();
                SeedStored( new ChatPlatformConfiguration { AreLinkPreviewsEnabled = true, ChatPageGuid = page } );

                ChatPlatformConfigurationService.SaveChurchSettings( new ChatPlatformConfiguration(), ChatPlatformConfigurationService.ChurchSettings.Keys.Concat( new[] { "chatPage", "areLinkPreviewsEnabled" } ) );
                RockCache.ClearAllCachedItems( false );

                Assert.IsTrue( ChatPlatformConfigurationService.Read().AreLinkPreviewsEnabled );
                Assert.AreEqual( page, ChatPlatformConfigurationService.Read().ChatPageGuid );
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
                    IsWanted = true,
                    IsDoorOpen = true,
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

                Assert.IsFalse( ChatPlatformConfigurationService.Read().IsDesktopTestAppAllowed );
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
                        ChatPlatformConfigurationService.SavePlatformCredentials( RockApp.Current.CreateRockContext(), Credentials() );
                        break;
                    case "database identity":
                        // The same database again would write what is there and prove nothing, so this one also moves.
                        ConfirmDatabaseIdentity( "NEW-SQL/Rock" );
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
                    IsWanted = true,
                    IsDoorOpen = true,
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
                ConfirmDatabaseIdentity( "NEW-SQL/Rock" );
                RockCache.ClearAllCachedItems( false );

                var read = ChatPlatformConfigurationService.Read();
                Assert.AreEqual( "NEW-SQL/Rock", read.DatabaseIdentity );
                Assert.AreEqual( ChatState.Opening, read.State, "it opens with a copy read after somebody confirmed it" );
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
                    IsMissedEmailEnabled = true,
                    ChatPageGuid = Guid.NewGuid(),
                    AreLinkPreviewsEnabled = true,
                    IsAiConnectionAllowed = true,
                    ViewProfileAddress = "https://example.org/p/{PersonGuid}",
                    MenuLinks = new List<ChatMenuLink> { new ChatMenuLink { Title = "Kudos", Url = "/leaderboard", IconCssClass = "ti ti-trophy" } },
                    PointsIconGuid = Guid.NewGuid(),
                    PointsAttributeGuid = Guid.NewGuid()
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

        #region State

        private static readonly DateTimeOffset Past = DateTimeOffset.UtcNow.AddMinutes( -1 );
        private static readonly DateTimeOffset Future = DateTimeOffset.UtcNow.AddDays( 1 );

        private static IEnumerable<object[]> States()
        {
            // name, what is stored, state, may send, may keep a change for later, shows its settings
            object[] Row( string name, Action<ChatPlatformConfiguration> change, ChatState state, bool maySync, bool isSyncKept, bool areSettingsShown )
            {
                return new object[] { name, change, state, maySync, isSyncKept, areSettingsShown };
            }

            yield return Row( "nothing stored", c => { c.TenantId = null; c.PrivateKey = null; c.IsWanted = false; c.IsDoorOpen = false; }, ChatState.NotSetUp, false, false, false );
            yield return Row( "wanted, but never set up", c => c.TenantId = null, ChatState.NotSetUp, false, false, false );
            yield return Row( "wanted and open", c => { }, ChatState.On, true, true, true );
            yield return Row( "wanted, door not yet open", c => c.IsDoorOpen = false, ChatState.Opening, true, true, true );
            yield return Row( "turned off, door not yet closed", c => c.IsWanted = false, ChatState.Closing, true, true, false );
            yield return Row( "turned off", c => { c.IsWanted = false; c.IsDoorOpen = false; }, ChatState.Off, true, true, false );
            yield return Row( "paid until later", c => c.ServiceEndsAt = Future, ChatState.On, true, true, true );
            yield return Row( "subscription over", c => c.ServiceEndsAt = Past, ChatState.Ended, true, true, true );
            yield return Row( "subscription over, door closed", c => { c.ServiceEndsAt = Past; c.IsDoorOpen = false; }, ChatState.Ended, true, true, true );
            yield return Row( "turned off, then the subscription ended", c => { c.ServiceEndsAt = Past; c.IsWanted = false; c.IsDoorOpen = false; }, ChatState.Off, true, true, false );
            yield return Row( "waits for a full copy", c => c.SyncRequiredSince = Past, ChatState.On, true, true, true );
            yield return Row( "on another database", c => c.IsOnAnotherDatabase = true, ChatState.Paused, false, false, false );
            yield return Row( "restored from a backup", c => c.IsPausedAfterRestore = true, ChatState.Paused, false, false, false );
            yield return Row( "a copy while turned off", c => { c.IsOnAnotherDatabase = true; c.IsWanted = false; }, ChatState.Paused, false, false, false );
            yield return Row( "a copy with a key it cannot read", c => { c.IsOnAnotherDatabase = true; c.PrivateKey = null; }, ChatState.Paused, false, false, false );
            yield return Row( "database not named", c => c.IsDatabaseUnreadable = true, ChatState.Unreadable, false, true, true );
            yield return Row( "no signing key", c => c.PrivateKey = null, ChatState.Unreadable, false, false, false );
            yield return Row( "no project address", c => c.ProjectUrl = null, ChatState.Unreadable, false, false, false );
            yield return Row( "no publishable key", c => c.PublishableKey = " ", ChatState.Unreadable, false, false, false );
        }

        [TestMethod]
        public void State_ForEverythingThatCanBeStored()
        {
            foreach ( var row in States() )
            {
                var name = ( string ) row[0];
                var configuration = Complete();
                ( ( Action<ChatPlatformConfiguration> ) row[1] )( configuration );

                Assert.AreEqual( ( ChatState ) row[2], configuration.State, name );
                Assert.AreEqual( ( ChatState ) row[2] == ChatState.On, configuration.IsOpenToPeople, name );
                Assert.AreEqual( ( bool ) row[3], configuration.MaySync, name + ": may send" );
                Assert.AreEqual( ( bool ) row[4], configuration.IsSyncKept, name + ": keeps what changed" );
                Assert.AreEqual( ( bool ) row[5], configuration.AreSettingsShown, name + ": shows its settings" );
            }

            CollectionAssert.AreEquivalent( Enum.GetValues( typeof( ChatState ) ), States().Select( r => ( ChatState ) r[2] ).Distinct().ToList(), "a state nothing leads to" );
        }

        [TestMethod]
        public void State_WhenTheStoredKeyCannotBeDecrypted_IsUnreadableAndNeverNotSetUp()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();

                // A database restored onto an installation with a different encryption key.
                var stored = Complete();
                stored.PrivateKey = Undecryptable;
                SeedStored( stored );

                Assert.AreEqual( ChatState.Unreadable, ChatPlatformConfigurationService.Read().State, "an organization that is live on the platform would be offered Enable again" );
            }
        }

        #endregion State

        #region One way to change what is stored

        [TestMethod]
        public void Change_GivesTheKeyInTheClear_StoresItUntouched_AndReturnsWhatIsStored()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                SavePlatformCredentials( Credentials() );
                var encrypted = StoredForm().PrivateKey;
                string given = null;

                var returned = Change( stored =>
                {
                    given = stored.PrivateKey;
                    stored.DoorEpoch = 7;
                } );

                Assert.AreEqual( PrivateKey, given );
                Assert.AreEqual( encrypted, StoredForm().PrivateKey, "a key nobody touched was written anew" );
                Assert.AreEqual( 7, StoredForm().DoorEpoch );
                Assert.AreEqual( 7, returned.DoorEpoch );
                Assert.AreEqual( PrivateKey, returned.PrivateKey );
                Assert.AreEqual( 7, ChatPlatformConfigurationService.ReadSaved( RockApp.Current.CreateRockContext() ).DoorEpoch );
            }
        }

        [TestMethod]
        public void Change_OfSettingsThatCannotBeRead_ThrowsAndLeavesThem()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, "{ not json" );
                RockCache.ClearAllCachedItems( false );

                Assert.ThrowsExactly<InvalidOperationException>( () => Change( stored => stored.IsWanted = true ) );
                Assert.ThrowsExactly<InvalidOperationException>( () => ChatPlatformConfigurationService.ReadSaved( RockApp.Current.CreateRockContext() ) );
                Assert.AreEqual( "{ not json", SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION ) );
            }
        }

        [TestMethod]
        public void PauseAfterRestore_PausesOnEveryRefusal_ForItsOwnTenantOnly()
        {
            using ( TestHelper.CreateScopedRockApp() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                PrimeSettingKey();
                var tenantId = Guid.NewGuid();
                SavePlatformCredentials( Credentials( tenantId ) );

                Assert.IsFalse( ChatPlatformConfigurationService.PauseAfterRestore( Guid.NewGuid() ), "the answer was for another tenant" );

                for ( var i = 0; i < 2; i++ )
                {
                    Assert.IsTrue( ChatPlatformConfigurationService.PauseAfterRestore( tenantId ) );
                    RockCache.ClearAllCachedItems( false );
                    Assert.AreEqual( ChatState.Paused, ChatPlatformConfigurationService.Read().State );

                    ConfirmDatabaseIdentity( "LIVE-SQL/Rock" );
                    RockCache.ClearAllCachedItems( false );
                    Assert.AreEqual( ChatState.Opening, ChatPlatformConfigurationService.Read().State, "it opens with a copy read after somebody confirmed it" );

                    var copy = new ChatSyncCopy { SubmissionId = Guid.NewGuid() };
                    ChatPlatformConfigurationService.BeginSyncCopy( tenantId, copy );
                    Assert.IsTrue( copy.BeganAt > StoredForm().OpeningSince && copy.BeganAt > StoredForm().SyncRequiredSince, "the next copy answers both" );
                }
            }
        }

        [TestMethod]
        public void SaveDatabaseIdentity_FillsInAMissingOneAndAnswersNothingForStaff()
        {
            using ( TestHelper.CreateScopedRockApp() )
            using ( ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" ) )
            {
                PrimeSettingKey();
                SavePlatformCredentials( Credentials() );
                Change( stored =>
                {
                    stored.DatabaseIdentity = null;
                    stored.IsPausedAfterRestore = true;
                } );

                ChatPlatformConfigurationService.SaveDatabaseIdentity();
                RockCache.ClearAllCachedItems( false );
                Assert.AreEqual( "LIVE-SQL/Rock", StoredForm().DatabaseIdentity );
                Assert.IsTrue( StoredForm().IsPausedAfterRestore, "another server saw the restore, and nobody has answered" );

                ChatPlatformConfigurationService.OverrideDatabaseIdentity( "TEST-SQL/Rock" );
                ChatPlatformConfigurationService.SaveDatabaseIdentity();
                RockCache.ClearAllCachedItems( false );
                Assert.AreEqual( "LIVE-SQL/Rock", StoredForm().DatabaseIdentity, "a copy stays a copy until somebody says that Rock moved" );
            }
        }

        private static ChatPlatformConfiguration Change( Action<ChatPlatformConfiguration> change )
        {
            var changed = ChatPlatformConfigurationService.Change( RockApp.Current.CreateRockContext(), change );
            RockCache.ClearAllCachedItems( false );

            return changed;
        }

        [TestMethod]
        public void SavePlatformCredentials_WhereChatIsSetUpAlready_KeepsTheFirstTenantAndKey()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                var first = Guid.NewGuid();
                SavePlatformCredentials( Credentials( first ) );
                var stored = SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION );

                var second = Credentials();
                second.PrivateKey = "{\"kty\":\"EC\",\"kid\":\"kid-2\"}";
                SavePlatformCredentials( second );

                Assert.AreEqual( first, ChatPlatformConfigurationService.Read().TenantId, "somebody pressed Enable at the same time" );
                Assert.AreEqual( stored, SystemSettings.GetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION ) );
            }
        }

        #endregion One way to change what is stored

        #region Stream and Rock Chat

        [TestMethod]
        public void StreamAndRockChat_EachRefusesWhereTheOtherIsSetUp()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                PrimeSettingKey( SystemSetting.CHAT_CONFIGURATION, 2 );

                ChatHelper.SaveChatConfiguration( new ChatConfiguration { ApiKey = "key", ApiSecret = "secret" } );
                RockCache.ClearAllCachedItems( false );

                var refused = Assert.ThrowsExactly<InvalidOperationException>( () => ChatPlatformConfigurationService.SavePlatformCredentials( RockApp.Current.CreateRockContext(), Credentials() ) );
                StringAssert.Contains( refused.Message, "Stream" );
                RockCache.ClearAllCachedItems( false );
                Assert.AreEqual( ChatState.NotSetUp, ChatPlatformConfigurationService.Read().State );

                ChatHelper.SaveChatConfiguration( new ChatConfiguration() );
                RockCache.ClearAllCachedItems( false );
                SavePlatformCredentials( Credentials() );

                Assert.ThrowsExactly<InvalidOperationException>( () => ChatHelper.SaveChatConfiguration( new ChatConfiguration { ApiKey = "key", ApiSecret = "secret" } ) );
                RockCache.ClearAllCachedItems( false );
                Assert.IsFalse( ChatHelper.HasStoredKeys( RockApp.Current.CreateRockContext() ) );

                ChatHelper.SaveChatConfiguration( new ChatConfiguration { AreChatProfilesVisible = true } );
            }
        }

        [TestMethod]
        public void WhereBothAreAlreadyStored_StreamsKeysMayBeKeptOrCleared()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                PrimeSettingKey( SystemSetting.CHAT_CONFIGURATION, 2 );

                ChatHelper.SaveChatConfiguration( new ChatConfiguration { ApiKey = "key", ApiSecret = "secret" } );
                SeedStored( new ChatPlatformConfiguration { TenantId = Guid.NewGuid() } );

                ChatHelper.SaveChatConfiguration( new ChatConfiguration { ApiKey = "key", ApiSecret = "secret", AreChatProfilesVisible = true } );
                RockCache.ClearAllCachedItems( false );
                Assert.IsTrue( ChatHelper.HasStoredKeys( RockApp.Current.CreateRockContext() ) );

                ChatHelper.SaveChatConfiguration( new ChatConfiguration() );
                RockCache.ClearAllCachedItems( false );
                Assert.IsFalse( ChatHelper.HasStoredKeys( RockApp.Current.CreateRockContext() ) );
            }
        }

        [TestMethod]
        public void SaveStreamsKeys_WhereRockChatsSettingsCannotBeRead_IsRefused()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                PrimeSettingKey();
                PrimeSettingKey( SystemSetting.CHAT_CONFIGURATION, 2 );
                SystemSettings.SetValue( SystemSetting.CHAT_PLATFORM_CONFIGURATION, "{ not json" );
                RockCache.ClearAllCachedItems( false );

                Assert.ThrowsExactly<InvalidOperationException>( () => ChatHelper.SaveChatConfiguration( new ChatConfiguration { ApiKey = "key", ApiSecret = "secret" } ) );
                RockCache.ClearAllCachedItems( false );
                Assert.IsFalse( ChatHelper.HasStoredKeys( RockApp.Current.CreateRockContext() ), "Rock Chat may be set up here, so Stream is not set up beside it" );
            }
        }

        #endregion Stream and Rock Chat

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
                IsWanted = true,
                IsDoorOpen = true,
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

        private static void ConfirmDatabaseIdentity( string identity )
        {
            ChatPlatformConfigurationService.ConfirmDatabaseIdentity( RockApp.Current.CreateRockContext(), identity, new ChatDoorAnswer { Epoch = 1 } );
        }

        /// <inheritdoc cref="SaveChurchSettings" />
        private static void SavePlatformCredentials( ConnectedServicesChatEntry entry )
        {
            ChatSettingsForTests.EnableAndOpen( entry );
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
        private static void PrimeSettingKey( string key = SystemSetting.CHAT_PLATFORM_CONFIGURATION, int id = 1 )
        {
            var rockContext = RockApp.Current.CreateRockContext();

            rockContext.Set<Rock.Model.Attribute>().Add( new Rock.Model.Attribute
            {
                Id = id,
                EntityTypeId = null,
                EntityTypeQualifierColumn = Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER,
                EntityTypeQualifierValue = string.Empty,
                Key = key,
                Name = key.SplitCase(),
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
