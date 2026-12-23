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
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Rest.Controls;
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

        #region What the browser is sent

        [TestMethod]
        public void ToConfigurationBag_CarriesNoPrivateKey_ButSaysWhetherOneIsPresent()
        {
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );

            Assert.IsTrue( bag.IsChurchKeyPresent );

            var serialized = bag.ToJson();
            Assert.IsFalse( serialized.Contains( "secret-part" ), "the bag carries the church signing key" );
            Assert.IsFalse( serialized.Contains( "\"kty\"" ), "the bag carries the church signing key" );
        }

        [TestMethod]
        public void ToConfigurationBag_WithNoKeyStored_SaysSo()
        {
            var stored = Stored();
            stored.PrivateKey = null;

            Assert.IsFalse( ChatPlatformConfigurationService.ToConfigurationBag( stored ).IsChurchKeyPresent );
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

        [TestMethod]
        public void Points_OnlyAnEditorMayChangeTheSwitch()
        {
            var calls = 0;
            bool? Confirm( bool? enabled )
            {
                calls += enabled.HasValue ? 1 : 0;
                return enabled;
            }

            var bag = new ChatConfigurationBag { ArePointsEnabled = true };
            Assert.IsFalse( ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), false, EveryDataViewIsOfPeople, Confirm ).IsSaved );
            Assert.AreEqual( 0, calls );
            // A plugin destination needs no database setup, even on the first save.
            try
            {
                ChatPointsExtension.Register( null, null, Guid.NewGuid() );
                Assert.IsTrue( ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), true, EveryDataViewIsOfPeople, Confirm ).IsSaved );
            }
            finally
            {
                ChatPointsExtension.Register( null, null );
            }

            Assert.AreEqual( 1, calls );
            Assert.IsTrue( ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( new ChatConfigurationBag() ), true, EveryDataViewIsOfPeople, Confirm ).IsSaved );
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

            try
            {
                ChatPointsExtension.Register( null, null, Guid.NewGuid() );
                var result = ChatPlatformConfigurationService.SaveConfiguration( Changed( bag, "minimumAge" ), true, EveryDataViewIsOfPeople, enabled =>
                {
                    asked.Add( enabled );
                    return onThePlatform;
                } );

                Assert.IsTrue( result.IsSaved, "a platform that does not answer stops no other setting" );
                Assert.AreEqual( onThePlatform, result.ArePointsEnabled );
            }
            finally
            {
                ChatPointsExtension.Register( null, null );
            }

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
            bag.ProjectUrl = "https://attacker.example";
            bag.PublishableKey = "sb_publishable_attacker";
            bag.TenantId = Guid.NewGuid().ToString();
            bag.Kid = "attacker-kid";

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
        public void ToConfigurationBag_CarriesWhetherLinkPreviewsAreEnabled()
        {
            var stored = Stored();
            stored.AreLinkPreviewsEnabled = true;

            Assert.IsTrue( ChatPlatformConfigurationService.ToConfigurationBag( stored ).AreLinkPreviewsEnabled );
        }

        [TestMethod]
        public void SaveConfiguration_TakesWhetherLinkPreviewsAreEnabled()
        {
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            bag.AreLinkPreviewsEnabled = true;

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.IsTrue( result.Configuration.AreLinkPreviewsEnabled );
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
        public void ToConfigurationBag_CarriesTheMissedEmailSwitchAndTheChatPage()
        {
            var stored = Stored();
            stored.IsMissedEmailEnabled = false;
            stored.ChatPageGuid = Guid.Parse( "dddddddd-dddd-4ddd-8ddd-dddddddddddd" );

            var bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );

            Assert.AreEqual( false, bag.IsMissedEmailEnabled );
            Assert.AreEqual( "dddddddd-dddd-4ddd-8ddd-dddddddddddd", bag.ChatPage?.Page?.Value );

            stored.IsMissedEmailEnabled = true;
            stored.ChatPageGuid = null;
            bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );

            Assert.AreEqual( true, bag.IsMissedEmailEnabled );
            Assert.IsNull( bag.ChatPage );
        }

        [TestMethod]
        public void SaveConfiguration_TakesTheMissedEmailSwitchAndTheChatPage()
        {
            var page = Guid.NewGuid();
            var stored = Stored();
            stored.IsMissedEmailEnabled = false;
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( stored );
            bag.IsMissedEmailEnabled = true;
            bag.ChatPage = new PageRouteValueBag { Page = new ListItemBag { Value = page.ToString(), Text = "Chat" } };

            var on = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.IsTrue( on.Configuration.IsMissedEmailEnabled );
            CollectionAssert.Contains( on.Changed, nameof( bag.IsMissedEmailEnabled ) );
            Assert.AreEqual( page, on.Configuration.ChatPageGuid );

            bag.IsMissedEmailEnabled = false;
            bag.ChatPage = null;

            var off = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            Assert.IsFalse( off.Configuration.IsMissedEmailEnabled );
            CollectionAssert.Contains( off.Changed, nameof( bag.IsMissedEmailEnabled ) );
            Assert.IsNull( off.Configuration.ChatPageGuid );
        }

        [TestMethod]
        public void SaveConfiguration_WithNoSwitchSent_KeepsTheStoredOne()
        {
            // A screen opened before the upgrade sends no switch, and its save must not turn
            // every person's missed chat email off.
            var bag = ChatPlatformConfigurationService.ToConfigurationBag( Stored() );
            bag.IsMissedEmailEnabled = null;

            var result = ChatPlatformConfigurationService.SaveConfiguration( EverySettingOf( bag ), isAuthorizedToEdit: true, EveryDataViewIsOfPeople );

            CollectionAssert.DoesNotContain( result.Changed, nameof( bag.IsMissedEmailEnabled ) );
        }

        [TestMethod]
        public void MissedEmailStatus_TheJobInactiveOrMissing_SaysNoEmailIsSent()
        {
            var inactive = ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.On, Job( isActive: false ), Now );
            var missing = ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.On, null, Now );

            AssertStatus( inactive, "No email is sent.", "The Chat Platform Events job is inactive.", isWarning: true );
            AssertStatus( missing, "No email is sent.", "The Chat Platform Events job is missing.", isWarning: true );
        }

        [TestMethod]
        public void MissedEmailStatus_OnWithNoPageOrNoPublicAddress_SaysWhatToSet()
        {
            AssertStatus( ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.NoChatPage, Job(), Now ),
                "No email is sent.", "Choose a chat page to send these emails.", isWarning: true );
            AssertStatus( ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.NoPublicAddress, Job(), Now ),
                "No email is sent.", "Set the Public Application Root global attribute to send these emails.", isWarning: true );
        }

        [TestMethod]
        public void MissedEmailStatus_OnOrOff_SaysWhatTheLastRunDid()
        {
            var ranToday = Job( lastRun: new DateTime( 2026, 11, 30, 9, 41, 0 ), lastStatus: "Success", lastMessage: "3 claimed: 3 sent, 0 not sent, 0 repeated, 0 of an unhandled kind, 0 failed." );
            var ranBefore = Job( lastRun: new DateTime( 2026, 11, 28, 16, 5, 0 ), lastStatus: "Success", lastMessage: "Missed message emails are off; 2 were dropped unsent." );
            var warned = Job( lastRun: new DateTime( 2026, 11, 30, 9, 41, 0 ), lastStatus: "Warning", lastMessage: "The Chat Missed Messages system communication is inactive. Missed message emails are off; 0 were dropped unsent." );

            AssertStatus( ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.On, ranToday, Now ),
                "Last run 9:41 AM:", "3 claimed: 3 sent, 0 not sent, 0 repeated, 0 of an unhandled kind, 0 failed.", isWarning: false );
            AssertStatus( ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.SwitchedOff, ranBefore, Now ),
                "Last run Nov 28 at 4:05 PM:", "Missed message emails are off; 2 were dropped unsent.", isWarning: false );
            AssertStatus( ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.SwitchedOff, warned, Now ),
                "Last run 9:41 AM:", "The Chat Missed Messages system communication is inactive. Missed message emails are off; 0 were dropped unsent.", isWarning: true );
            AssertStatus( ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.On, Job(), Now ),
                null, "The Chat Platform Events job has not run yet.", isWarning: false );
        }

        [TestMethod]
        public void MissedEmailStatus_SwitchedOffWithNoPage_SaysWhatTheLastRunDid()
        {
            // Off is the church's choice, so the missing page it would also need is not asked for.
            var ran = Job( lastRun: new DateTime( 2026, 11, 30, 9, 41, 0 ), lastStatus: "Success", lastMessage: "Missed message emails are off; 0 were dropped unsent." );

            AssertStatus( ChatPlatformConfigurationService.ToMissedEmailStatus( MissedEmailState.SwitchedOff, ran, Now ),
                "Last run 9:41 AM:", "Missed message emails are off; 0 were dropped unsent.", isWarning: false );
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

        // The organization's time when the screen opens.
        private static readonly DateTime Now = new DateTime( 2026, 11, 30, 10, 0, 0 );

        private static ServiceJob Job( bool isActive = true, DateTime? lastRun = null, string lastStatus = null, string lastMessage = null )
        {
            return new ServiceJob
            {
                IsActive = isActive,
                LastRunDateTime = lastRun,
                LastStatus = lastStatus,
                LastStatusMessage = lastMessage
            };
        }

        private static void AssertStatus( ChatMissedEmailStatusBag status, string heading, string message, bool isWarning )
        {
            Assert.IsNotNull( status, "no status line" );
            Assert.AreEqual( heading, status.Heading );
            Assert.AreEqual( message, status.Message );
            Assert.AreEqual( isWarning, status.IsWarning );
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
