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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Utility;

using MissedEmailState = Rock.Communication.Chat.Platform.Events.ChatPlatformEventHelper.MissedEmailState;

namespace Rock.Tests.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// What the Chat Configuration block may show the browser, and what it may accept
    /// back from it.
    /// </summary>
    [TestClass]
    public class ChatConfigurationBlockTests
    {
        private const string PrivateKey = "{\"kty\":\"EC\",\"crv\":\"P-256\",\"kid\":\"kid-1\",\"d\":\"secret-part\"}";

        private TestHelper.RockAppScope _scope;

        /// <summary>
        /// A Rock with nothing in it, where chat's own pages are looked for.
        /// </summary>
        [TestInitialize]
        public void TestInitialize()
        {
            _scope = TestHelper.CreateScopedRockApp();
        }

        [TestCleanup]
        public void TestCleanup()
        {
            _scope.Dispose();
        }

        /// <summary>
        /// An action no screen calls still answers a request made by hand, so none is left that starts a
        /// sync or says how one went: the platform's refused rows name people.
        /// </summary>
        [TestMethod]
        public void NoBlockAnswersARequestForASyncOrForHowOneWent()
        {
            var actions = typeof( Rock.Blocks.Group.GroupTypeDetail ).Assembly.GetTypes()
                .SelectMany( t => t.GetMethods() )
                .Where( m => m.GetCustomAttributes( typeof( Rock.Blocks.BlockActionAttribute ), true ).Any() )
                .Where( m => m.Name.IndexOf( "SyncNow", StringComparison.OrdinalIgnoreCase ) >= 0 )
                .Select( m => m.DeclaringType.Name + "." + m.Name )
                .ToList();

            Assert.AreEqual( 0, actions.Count, string.Join( ", ", actions ) );
        }

        #region What the browser is sent

        [TestMethod]
        public void ToConfigurationBag_CarriesNothingThatWasIssuedToTheOrganization()
        {
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );

            var serialized = bag.ToJson();
            Assert.IsFalse( serialized.Contains( "secret-part" ), "the bag carries the church signing key" );
            Assert.IsFalse( serialized.Contains( "\"kty\"" ), "the bag carries the church signing key" );
            Assert.IsFalse( serialized.Contains( "sb_publishable_test" ) || serialized.Contains( "platform-kid-1" ), "the screen has no use for these" );
        }

        [TestMethod]
        public void ToConfigurationBag_CarriesEveryChurchOwnedSetting()
        {
            var stored = Stored();

            var bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );

            Assert.IsTrue( bag.AreChatProfilesVisible );
            Assert.IsTrue( bag.IsOpenDirectMessagingAllowed );
            Assert.AreEqual( 13, bag.MinimumAge );
            Assert.AreEqual( stored.DirectMessageAccessDataViewGuid.ToString(), bag.DirectMessageAccessDataView.Value );
            Assert.AreEqual( 1, bag.ChatBadgeDataViews.Count );
            Assert.AreEqual( "{{ Person.NickName }}", bag.ProfileCardLavaTemplate );
            Assert.AreEqual( "RockEntity", bag.ProfileCardEnabledLavaCommands.Single().Value );
        }

        #endregion What the browser is sent

        #region Links

        [TestMethod]
        public void Links_AreStoredTrimmedAndShownAsStored()
        {
            var bag = new ChatConfigurationBag
            {
                MinimumAge = 13,
                ViewProfileAddress = " https://example.org/p/{PersonGuid} ",
                MenuLinks = new List<ChatMenuLinkBag>
                {
                    new ChatMenuLinkBag { Title = " Kudos ", Url = " /leaderboard ", IconCssClass = "ti  ti-trophy" },
                    new ChatMenuLinkBag { Title = "", Url = " ", IconCssClass = null },
                    new ChatMenuLinkBag { Title = "Feedback", Url = "https://example.org/f", IconCssClass = " " }
                }
            };

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), true, EveryDataViewIsOfPeople );
            Assert.IsNull( result.RefusalMessage );

            var stored = new ChatPlatformConfiguration();
            ChatPlatformConfigurationService.ChurchSettings["menuLinks"]( stored, result.Configuration );
            ChatPlatformConfigurationService.ChurchSettings["viewProfileAddress"]( stored, result.Configuration );
            var shown = ChatPlatformConfigurationService.ToConfigurationBag( stored.ToJson().FromJsonOrNull<ChatPlatformConfiguration>() );

            Assert.AreEqual( "https://example.org/p/{PersonGuid}", shown.ViewProfileAddress );
            Assert.AreEqual( "Kudos|/leaderboard|ti ti-trophy, Feedback|https://example.org/f|", string.Join( ", ", shown.MenuLinks.Select( l => $"{l.Title}|{l.Url}|{l.IconCssClass}" ) ) );
        }

        [TestMethod]
        public void Links_ABadOneIsRefusedBeforeAnythingChanges()
        {
            var asked = 0;
            void AssertRefused( string says, ChatConfigurationBag bag, string name )
            {
                bag.ArePointsEnabled = true;
                var result = ChatPlatformConfigurationService.SaveConfiguration( Changed( bag, name, "arePointsEnabled" ), true, EveryDataViewIsOfPeople, enabled =>
                {
                    asked++;
                    return enabled;
                } );

                Assert.IsFalse( result.IsSaved );
                StringAssert.Contains( result.RefusalMessage, says );
                Assert.AreEqual( 0, asked, "Chat Points was changed though the save was refused" );
            }

            AssertRefused( "View Profile Address", new ChatConfigurationBag { ViewProfileAddress = "javascript:alert(1)" }, "viewProfileAddress" );
            AssertRefused( "{Person}", new ChatConfigurationBag { ViewProfileAddress = "/p/{Person}" }, "viewProfileAddress" );
            AssertRefused( "{PersonGuid} or {PersonId}", new ChatConfigurationBag { ViewProfileAddress = "https://example.org/people" }, "viewProfileAddress" );
            AssertRefused( "Kudos", new ChatConfigurationBag { MenuLinks = new List<ChatMenuLinkBag> { new ChatMenuLinkBag { Title = "Kudos", Url = "//example.org" } } }, "menuLinks" );
            AssertRefused( "Tabler", new ChatConfigurationBag { MenuLinks = new List<ChatMenuLinkBag> { new ChatMenuLinkBag { Title = "Kudos", Url = "/a", IconCssClass = "fa fa-star" } } }, "menuLinks" );
        }

        #endregion Links

        [TestMethod]
        public void Points_ABadIconOrAttributeIsRefusedBeforeAnythingChanges()
        {
            var bag = new ChatConfigurationBag
            {
                ArePointsEnabled = true,
                PointsIcon = new ListItemBag { Value = Guid.NewGuid().ToString() },
                PointsAttribute = new ListItemBag { Value = Guid.NewGuid().ToString() }
            };
            var asked = 0;
            ChatConfigurationSaveResult Save( params string[] names )
            {
                return ChatPlatformConfigurationService.SaveConfiguration( Changed( bag, names.Append( "arePointsEnabled" ).ToArray() ), true, EveryDataViewIsOfPeople, enabled =>
                {
                    asked++;
                    return enabled;
                }, ensurePointsAttribute: () => true, whyNotPointsIcon: _ => "Not this picture.", whyNotPointsAttribute: _ => "Not this attribute." );
            }

            Assert.AreEqual( "Not this picture.", Save( "pointsIcon", "pointsAttribute" ).RefusalMessage );
            Assert.AreEqual( "Not this attribute.", Save( "pointsAttribute" ).RefusalMessage );
            Assert.AreEqual( 0, asked, "Chat Points was changed though the save was refused" );

            // Ones not changed are not asked about, so an attribute deleted since stops no other setting.
            Assert.IsTrue( Save().IsSaved );
        }

        [TestMethod]
        public void Points_RocksOwnAttributeIsStoredAsNoneChosen()
        {
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( new ChatPlatformConfiguration { MinimumAge = 13 } );
            Assert.AreEqual( Rock.SystemGuid.Attribute.PERSON_CHAT_POINTS.AsGuid(), bag.PointsAttribute.Value.AsGuid() );
            Assert.IsNull( bag.PointsIcon );

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), true, EveryDataViewIsOfPeople, whyNotPointsAttribute: _ => "Not this attribute." );
            Assert.IsNull( result.RefusalMessage );
            Assert.IsNull( result.Configuration.PointsAttributeGuid );
        }

        [TestMethod]
        public void Points_OnlyAnEditorMayChangeTheSwitch()
        {
            var calls = 0;
            bool? Confirm( bool? enabled )
            {
                calls += enabled.HasValue ? 1 : 0;
                return enabled;
            }

            var bag = new ChatConfigurationBag { ArePointsEnabled = true, MinimumAge = 13 };
            Assert.IsFalse( ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), false, EveryDataViewIsOfPeople, Confirm ).IsSaved );
            Assert.AreEqual( 0, calls );
            Assert.IsTrue( ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), true, EveryDataViewIsOfPeople, Confirm, ensurePointsAttribute: () => true ).IsSaved );

            Assert.AreEqual( 1, calls );
            Assert.IsTrue( ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( new ChatConfigurationBag { MinimumAge = 13 } ), true, EveryDataViewIsOfPeople, Confirm ).IsSaved );
            Assert.AreEqual( 1, calls );
            bag.ArePointsEnabled = false;
            Assert.IsTrue( ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), true, EveryDataViewIsOfPeople, Confirm ).IsSaved );
            Assert.AreEqual( 2, calls );
        }

        [TestMethod]
        public void Points_NoConfirmationLeavesEverySettingAlone()
        {
            var bag = new ChatConfigurationBag { ArePointsEnabled = true, MinimumAge = 16 };
            foreach ( var answer in new bool?[] { null, false } )
            {
                var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), true, EveryDataViewIsOfPeople, enabled => answer );
                Assert.IsFalse( result.IsSaved );
                Assert.IsNull( result.Configuration );
                Assert.IsFalse( string.IsNullOrWhiteSpace( result.ErrorMessage ) );
            }
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        [DataRow( null )]
        public void Points_ASaveThatDidNotChangeTheSwitchOnlyReadsIt( bool? onThePlatform )
        {
            // The screen was opened while points were on; somebody may have turned them off since.
            var bag = new ChatConfigurationBag { ArePointsEnabled = true, MinimumAge = 16 };
            var asked = new List<bool?>();

            var result = ChatPlatformConfigurationService.SaveConfiguration( Changed( bag, "minimumAge" ), true, EveryDataViewIsOfPeople, enabled =>
            {
                asked.Add( enabled );
                return onThePlatform;
            }, ensurePointsAttribute: () => true );

            Assert.IsTrue( result.IsSaved, "a platform that does not answer stops no other setting" );
            Assert.AreEqual( onThePlatform, result.ArePointsEnabled );

            CollectionAssert.AreEqual( new List<bool?> { null }, asked );
        }

        #region What the browser may send back

        [TestMethod]
        public void SaveConfiguration_ReturnsTheChurchHalfOnly_SoTheScreenCannotWriteThePlatformHalfOrTheKey()
        {
            // The screen owns the church half and nothing else. The platform half and the
            // signing key belong to Enable Chat, which writes them by name, so what comes
            // out of here carries neither: there is nothing to take away and nothing to
            // overwrite, whatever a modified client sends back.
            var stored = Stored();
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.IsTrue( result.IsSaved );
            Assert.IsNull( result.Configuration.ProjectUrl );
            Assert.IsNull( result.Configuration.PublishableKey );
            Assert.IsNull( result.Configuration.TenantId );
            Assert.IsNull( result.Configuration.Kid );
            Assert.IsNull( result.Configuration.PrivateKey );
        }

        [TestMethod]
        public void SaveConfiguration_WithAnEmptyBadgeEntry_IgnoresItRatherThanThrowing()
        {
            var stored = Stored();
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );
            bag.ChatBadgeDataViews = new List<ListItemBag> { null };

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.AreEqual( 0, result.Configuration.ChatBadgeDataViewGuids.Count );
        }

        [TestMethod]
        public void SaveConfiguration_AppliesEveryChurchOwnedSetting()
        {
            var stored = Stored();
            var newDataView = Guid.NewGuid();
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );
            bag.AreChatProfilesVisible = false;
            bag.IsOpenDirectMessagingAllowed = false;
            bag.MinimumAge = 16;
            bag.DirectMessageAccessDataView = new ListItemBag { Value = newDataView.ToString(), Text = "Members" };
            bag.ChatBadgeDataViews = new List<ListItemBag>();

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.IsFalse( result.Configuration.AreChatProfilesVisible );
            Assert.IsFalse( result.Configuration.IsOpenDirectMessagingAllowed );
            Assert.AreEqual( 16, result.Configuration.MinimumAge );
            Assert.AreEqual( newDataView, result.Configuration.DirectMessageAccessDataViewGuid );
            Assert.AreEqual( 0, result.Configuration.ChatBadgeDataViewGuids.Count );
        }

        [TestMethod]
        public void SaveConfiguration_CarriesTheProfileCardTemplateAndItsCommands()
        {
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            bag.ProfileCardLavaTemplate = "{{ Person.Email }}";
            bag.ProfileCardEnabledLavaCommands = new List<ListItemBag>
            {
                new ListItemBag { Value = "Sql" },
                null,
                new ListItemBag { Value = " " },
                new ListItemBag { Value = "Sql" },
                new ListItemBag { Value = "RockEntity" }
            };

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.AreEqual( "{{ Person.Email }}", result.Configuration.ProfileCardLavaTemplate );
            CollectionAssert.AreEqual( new List<string> { "Sql", "RockEntity" }, result.Configuration.ProfileCardEnabledLavaCommands );
        }

        [TestMethod]
        public void SaveConfiguration_WithABlankProfileCardTemplate_StoresNone()
        {
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            bag.ProfileCardLavaTemplate = "   ";
            bag.ProfileCardEnabledLavaCommands = null;

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.IsNull( result.Configuration.ProfileCardLavaTemplate );
            Assert.AreEqual( 0, result.Configuration.ProfileCardEnabledLavaCommands.Count );
        }

        [TestMethod]
        public void SaveConfiguration_WithABadgeListedTwice_KeepsItOnceInItsFirstPlace()
        {
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            bag.ChatBadgeDataViews = new List<ListItemBag>
            {
                new ListItemBag { Value = first.ToString() },
                new ListItemBag { Value = second.ToString() },
                new ListItemBag { Value = first.ToString().ToUpperInvariant() }
            };

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            CollectionAssert.AreEqual( new List<Guid> { first, second }, result.Configuration.ChatBadgeDataViewGuids );
        }

        [TestMethod]
        public void SaveConfiguration_WithABadgeThatIsNotADataViewOfPeople_DropsIt()
        {
            var people = Guid.NewGuid();
            var groups = Guid.NewGuid();
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            bag.ChatBadgeDataViews = new List<ListItemBag>
            {
                new ListItemBag { Value = groups.ToString() },
                new ListItemBag { Value = people.ToString() }
            };

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, guid => guid == people );

            CollectionAssert.AreEqual( new List<Guid> { people }, result.Configuration.ChatBadgeDataViewGuids );
        }

        [TestMethod]
        public void SaveConfiguration_WhenNotAuthorizedToEdit_Refuses()
        {
            var stored = Stored();
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );
            bag.MinimumAge = 99;

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: false, EveryDataViewIsOfPeople );

            Assert.IsFalse( result.IsSaved );
            Assert.IsNull( result.Configuration );
        }

        #endregion What the browser may send back

        #region Pins

        [TestMethod]
        public void BagAndInitializationBoxes_NameNoGifVendorKey()
        {
            // The church owns one GIF setting, whether GIFs are on. Anything else about GIFs on
            // these would be the vendor's key, which Spark's platform holds and no church ever does.
            var named = new[]
                {
                    typeof( ChatConfigurationBag ),
                    typeof( ChatConfigurationInitializationBox ),
                    typeof( Rock.ViewModels.Blocks.Communication.Chat.ChatShell.ChatShellInitializationBox )
                }
                .SelectMany( type => type.GetProperties().Select( p => $"{type.Name}.{p.Name}" ) )
                .Where( n => n.IndexOf( "klipy", StringComparison.OrdinalIgnoreCase ) >= 0
                    || ( n.IndexOf( "gif", StringComparison.OrdinalIgnoreCase ) >= 0 && !n.EndsWith( ".AreGifsEnabled", StringComparison.Ordinal ) ) )
                .ToList();

            Assert.AreEqual( 0, named.Count, "GIF search is hosted by Spark, so no church ever holds that key: " + string.Join( ", ", named ) );
        }

        [TestMethod]
        public void ToConfigurationBag_CarriesWhetherGifsAreEnabled()
        {
            var stored = Stored();
            stored.AreGifsEnabled = true;

            Assert.IsTrue( ChatPlatformConfigurationService.ToConfigurationBag( stored ).AreGifsEnabled );
        }

        [TestMethod]
        public void SaveConfiguration_TakesWhetherGifsAreEnabled()
        {
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            bag.AreGifsEnabled = true;

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.IsTrue( result.Configuration.AreGifsEnabled );
        }

        [TestMethod]
        public void TheAiSwitch_GoesToTheScreenAndBack()
        {
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            Assert.IsFalse( bag.IsAiConnectionAllowed );

            bag.IsAiConnectionAllowed = true;
            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.IsTrue( result.Configuration.IsAiConnectionAllowed );
            Assert.IsTrue( ChatPlatformConfigurationService.ToConfigurationBag( result.Configuration ).IsAiConnectionAllowed );
        }

        #endregion Pins

        #region The missed chat email

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void TheMissedEmailSwitch_GoesToTheScreenAndBack( bool isOn )
        {
            var stored = Stored();
            stored.IsMissedEmailEnabled = isOn;
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );
            Assert.AreEqual( isOn, bag.IsMissedEmailEnabled );

            bag.IsMissedEmailEnabled = !isOn;
            var saved = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.AreEqual( !isOn, saved.Configuration.IsMissedEmailEnabled );
            CollectionAssert.Contains( saved.Changed, nameof( bag.IsMissedEmailEnabled ) );
        }

        /// <summary>
        /// An age or an address that is refused is refused before Chat Points changes on the platform.
        /// </summary>
        [TestMethod]
        [DataRow( 12, "chat" )]
        [DataRow( null, "chat" )]
        [DataRow( 13, "taken" )]
        public void SaveConfiguration_WithAnAgeOrAddressThatIsRefused_ChangesNothing( int? minimumAge, string address )
        {
            var bag = new ChatConfigurationBag { MinimumAge = minimumAge, ChatAddress = address, ArePointsEnabled = true };
            var isPlatformAsked = false;

            ChatConfigurationSaveResult Save( params string[] names ) => ChatPlatformConfigurationService.SaveConfiguration( Changed( bag, names ), true, EveryDataViewIsOfPeople,
                enabled => { isPlatformAsked = true; return null; }, route => route == "taken" ? "Taken." : null );

            var refused = Save( "minimumAge", "chatAddress", "arePointsEnabled" );
            Assert.IsNotNull( refused.RefusalMessage );
            Assert.IsFalse( refused.IsSaved || isPlatformAsked );

            Assert.IsTrue( Save( "areGifsEnabled" ).IsSaved, "one kept from before stands until it is changed" );
        }

        [TestMethod]
        public void SaveConfiguration_WithNoSwitchSent_KeepsTheStoredOne()
        {
            // A screen opened before the upgrade sends no switch, and its save chooses nothing.
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            bag.IsMissedEmailEnabled = null;

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            CollectionAssert.DoesNotContain( result.Changed, nameof( bag.IsMissedEmailEnabled ) );
            Assert.IsFalse( result.Configuration.IsMissedEmailEnabled, "one never chosen is off" );
        }

        #endregion The missed chat email

        #region A church enabled whose credentials cannot be read

        [TestMethod]
        public void IsCredentialUnreadable_EnabledAndMissingAnythingChatNeeds_IsTrue()
        {
            var noKey = Stored();
            noKey.PrivateKey = null;
            var noProjectUrl = Stored();
            noProjectUrl.ProjectUrl = " ";
            var noPublishableKey = Stored();
            noPublishableKey.PublishableKey = null;

            Assert.IsTrue( noKey.IsEnabledWithoutCredentials, "the signing key cannot be read" );
            Assert.IsTrue( noProjectUrl.IsEnabledWithoutCredentials, "no project address" );
            Assert.IsTrue( noPublishableKey.IsEnabledWithoutCredentials, "no publishable key" );
        }

        [TestMethod]
        public void IsCredentialUnreadable_NeverEnabledOrReadyToChat_IsFalse()
        {
            var neverEnabled = Stored();
            neverEnabled.TenantId = null;
            neverEnabled.PrivateKey = null;

            Assert.IsFalse( neverEnabled.IsEnabledWithoutCredentials, "never enabled" );
            // The settings service reads missing storage as the defaults, so a fresh install shows no warning.
            Assert.IsFalse( new ChatPlatformConfiguration().IsEnabledWithoutCredentials, "nothing stored" );
            Assert.IsFalse( Stored().IsEnabledWithoutCredentials, "ready to chat" );
        }

        #endregion A church enabled whose credentials cannot be read

        #region Helpers

        /// <summary>
        /// What a screen sends when every setting on it was changed.
        /// </summary>
        private static ValidPropertiesBox<ChatConfigurationBag> EverySettingOf( ChatConfigurationBag bag )
        {
            return Changed( bag, ChatPlatformConfigurationService.ChurchSettings.Keys.Append( nameof( bag.ArePointsEnabled ) ).ToArray() );
        }

        /// <summary>
        /// What a screen sends when only the named settings on it were changed.
        /// </summary>
        private static ValidPropertiesBox<ChatConfigurationBag> Changed( ChatConfigurationBag bag, params string[] names )
        {
            return new ValidPropertiesBox<ChatConfigurationBag> { Bag = bag, ValidProperties = names.ToList() };
        }

        private static bool EveryDataViewIsOfPeople( Guid dataViewGuid )
        {
            return true;
        }

        private static ChatPlatformConfiguration Stored()
        {
            return new ChatPlatformConfiguration
            {
                AreChatProfilesVisible = true,
                IsOpenDirectMessagingAllowed = true,
                MinimumAge = 13,
                DirectMessageAccessDataViewGuid = Guid.Parse( "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb" ),
                ChatBadgeDataViewGuids = new List<Guid> { Guid.Parse( "cccccccc-cccc-4ccc-8ccc-cccccccccccc" ) },
                ProfileCardLavaTemplate = "{{ Person.NickName }}",
                ProfileCardEnabledLavaCommands = new List<string> { "RockEntity" },
                PrivateKey = PrivateKey,
                TenantId = Guid.Parse( "11111111-1111-4111-8111-111111111111" ),
                IsWanted = true,
                IsDoorOpen = true,
                ProjectUrl = "https://example.supabase.co",
                PublishableKey = "sb_publishable_test",
                Kid = "platform-kid-1"
            };
        }

        #endregion Helpers
    }
}
