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
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Web;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat;
using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web.Cache;

using static Rock.Tests.Communication.Chat.Platform.Session.ChatSessionFixture;

namespace Rock.Tests.Communication.Chat.Platform.Session
{
    /// <summary>
    /// What a chat block tells the browser when it opens and when it is asked for a token.
    /// The gates themselves are proven in ChatSessionHelperTests; these prove the helper passes
    /// every outcome through, never hands the browser a key, and asks the gates again each time.
    /// </summary>
    [TestClass]
    public class ChatSessionHelperBagTests
    {
        private RockContext _rockContext;

        [TestInitialize]
        public void TestInitialize()
        {
            _rockContext = CreateRockContextMock().Object;
        }

        #region Gate codes

        [TestMethod]
        public void ToGateCode_EveryGate_HasItsOwnSnakeCaseCode()
        {
            var gates = Enum.GetValues( typeof( ChatMintGate ) ).Cast<ChatMintGate>().ToList();
            var codes = gates.Select( ChatSessionHelper.ToGateCode ).ToList();

            Assert.AreEqual( gates.Count, codes.Distinct().Count(), "two gates share a code, so the browser cannot tell them apart" );
            foreach ( var code in codes )
            {
                Assert.IsTrue( System.Text.RegularExpressions.Regex.IsMatch( code, "^[a-z]+(_[a-z]+)*$" ), $"'{code}' is not snake_case" );
            }

            Assert.AreEqual( "ok", ChatSessionHelper.ToGateCode( ChatMintGate.Ok ) );
            Assert.AreEqual( "age_verification_required", ChatSessionHelper.ToGateCode( ChatMintGate.AgeVerificationRequired ) );
            Assert.AreEqual( "age_restricted", ChatSessionHelper.ToGateCode( ChatMintGate.AgeRestricted ) );
        }

        #endregion

        #region OpenSession

        [TestMethod]
        public void OpenSession_Ok_CarriesThePublicSettingsAndTheDirectMessageRight()
        {
            var person = Adult();
            var config = SigningConfig();

            var bag = ChatSessionHelper.OpenSession( person, config, _rockContext );

            Assert.AreEqual( "ok", bag.Gate );
            Assert.AreEqual( config.Configuration.ProjectUrl, bag.ProjectUrl );
            Assert.AreEqual( config.Configuration.PublishableKey, bag.PublishableKey );
            Assert.AreEqual( config.Configuration.TenantId, bag.TenantId );
            Assert.AreEqual( person.PrimaryAliasGuid, bag.PersonAliasGuid );
            Assert.IsTrue( bag.CanStartDm, "no Direct Message Access data view means anyone may start one" );
        }

        [TestMethod]
        public void OpenSession_Ok_AnActiveChatAdministrator_IsToldSo()
        {
            // The screen offers a Chat Administrator what only they may do, such as removing a
            // leader; the doors still decide every change.
            AddChatAdministrator( _rockContext, PersonId );

            var bag = ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext );

            Assert.AreEqual( "ok", bag.Gate );
            Assert.IsTrue( bag.IsChatAdministrator );
        }

        [TestMethod]
        public void OpenSession_Ok_SomeoneNotActiveInChatAdministrators_IsNotOne()
        {
            Assert.IsFalse( ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext ).IsChatAdministrator, "not in the group" );

            AddChatAdministrator( _rockContext, PersonId, GroupMemberStatus.Inactive );
            AddChatAdministrator( _rockContext, PersonId, isArchived: true );
            AddChatAdministrator( _rockContext, PersonId + 1 );

            Assert.IsFalse( ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext ).IsChatAdministrator, "an inactive or archived membership, or someone else's, does not count" );
        }

        [TestMethod]
        public void OpenSession_Ok_SaysWhetherTheChurchHasAProfileCardTemplate()
        {
            var config = SigningConfig();
            Assert.IsFalse( ChatSessionHelper.OpenSession( Adult(), config, _rockContext ).IsProfileLavaConfigured, "no template" );

            config.Configuration.ProfileCardLavaTemplate = "  ";
            Assert.IsFalse( ChatSessionHelper.OpenSession( Adult(), config, _rockContext ).IsProfileLavaConfigured, "a blank template is none" );

            config.Configuration.ProfileCardLavaTemplate = "{{ Person.NickName }}";
            var bag = ChatSessionHelper.OpenSession( Adult(), config, _rockContext );
            Assert.IsTrue( bag.IsProfileLavaConfigured );
            Assert.IsFalse( JsonConvert.SerializeObject( bag ).Contains( "Person.NickName" ), "the template itself never reaches the browser" );
        }

        [TestMethod]
        public void OpenSession_Ok_CarriesThePersonsOwnNameForTheirOwnMessages()
        {
            var person = Adult();
            person.NickName = "Jordan";
            person.LastName = "Lee";

            var bag = ChatSessionHelper.OpenSession( person, SigningConfig(), _rockContext );

            Assert.AreEqual( "Jordan", bag.PersonNickName );
            Assert.AreEqual( "Lee", bag.PersonLastName );
        }

        [TestMethod]
        public void OpenSession_Ok_PersonWithoutAPhoto_CarriesNoPhotoSoTheirInitialsAreDrawn()
        {
            var person = Adult();
            person.NickName = "Jordan";
            person.LastName = "Lee";
            person.PhotoId = null;

            var bag = ChatSessionHelper.OpenSession( person, SigningConfig(), _rockContext );

            Assert.IsNull( bag.PersonPhotoUrl, "Rock's placeholder avatar would hide the initials the chat draws" );
        }

        [TestMethod]
        public void OpenSession_Ok_CarriesThePersonsOwnCampus()
        {
            // The chat names the person's campus first among the directory's campus filters.
            using var app = TestHelper.CreateScopedRockApp();
            _rockContext.Set<Campus>().Add( TestCampus( 9201, "c9201000-0000-4000-8000-000000000001", "North Campus", "NTH", true ) );

            var person = Adult();
            person.PrimaryCampusId = 9201;

            var bag = ChatSessionHelper.OpenSession( person, SigningConfig(), _rockContext );

            Assert.AreEqual( Guid.Parse( "c9201000-0000-4000-8000-000000000001" ), bag.PersonCampusGuid );
        }

        [TestMethod]
        public void OpenSession_Ok_PersonWhoseCampusIsInactive_CarriesNone()
        {
            // The box lists only active campuses, so a closed one would reach the chat as a campus
            // it cannot name.
            using var app = TestHelper.CreateScopedRockApp();
            _rockContext.Set<Campus>().Add( TestCampus( 9202, "c9202000-0000-4000-8000-000000000001", "Closed Campus", "OLD", false ) );

            var person = Adult();
            person.PrimaryCampusId = 9202;

            var bag = ChatSessionHelper.OpenSession( person, SigningConfig(), _rockContext );

            Assert.IsNull( bag.PersonCampusGuid );
        }

        [TestMethod]
        public void OpenSession_Ok_PersonWithNoCampus_CarriesNone()
        {
            var person = Adult();
            person.PrimaryCampusId = null;

            var bag = ChatSessionHelper.OpenSession( person, SigningConfig(), _rockContext );

            Assert.IsNull( bag.PersonCampusGuid );
        }

        [TestMethod]
        public void ListActiveCampuses_ListsEachActiveCampusByItsGuidNameAndShortCode_InTheChurchsOrder_AndNoInactiveOne()
        {
            // The chat resolves every campus a room or a person names from this list, so a
            // closed campus is left out rather than offered as a filter. East comes first in the
            // church's own order, though it is given last.
            using var app = TestHelper.CreateScopedRockApp();
            _rockContext.Set<Campus>().Add( TestCampus( 9301, "c9301000-0000-4000-8000-000000000001", "Main Campus", "MAIN", true, 2 ) );
            _rockContext.Set<Campus>().Add( TestCampus( 9302, "c9302000-0000-4000-8000-000000000001", "Closed Campus", "OLD", false, 0 ) );
            _rockContext.Set<Campus>().Add( TestCampus( 9303, "c9303000-0000-4000-8000-000000000001", "East Campus", null, true, 1 ) );

            var campuses = new[] { 9301, 9302, 9303 }.Select( id => CampusCache.Get( id, _rockContext ) ).ToList();

            var listed = ChatSessionHelper.ListActiveCampuses( campuses );

            CollectionAssert.AreEqual(
                new[] { "c9303000-0000-4000-8000-000000000001|East Campus|", "c9301000-0000-4000-8000-000000000001|Main Campus|MAIN" },
                listed.Select( c => $"{c.Guid}|{c.Name}|{c.ShortCode}" ).ToArray() );
        }

        [TestMethod]
        public void ListActiveCampuses_OneActiveCampus_ListsNone()
        {
            using var app = TestHelper.CreateScopedRockApp();
            _rockContext.Set<Campus>().Add( TestCampus( 9311, "c9311000-0000-4000-8000-000000000001", "Main Campus", "MAIN", true, 0 ) );
            _rockContext.Set<Campus>().Add( TestCampus( 9312, "c9312000-0000-4000-8000-000000000001", "Closed Campus", "OLD", false, 1 ) );

            var campuses = new[] { 9311, 9312 }.Select( id => CampusCache.Get( id, _rockContext ) ).ToList();

            Assert.AreEqual( 0, ChatSessionHelper.ListActiveCampuses( campuses ).Count );
        }

        [TestMethod]
        public void IsSignInPersisted_ReadsTheSessionAndCookieTimeout()
        {
            var session = new PersonSession { IsPersistent = true, CreationSource = Rock.Enums.Security.PersonSessionCreationSource.Component, UserLoginId = 7 };
            var timeout = TimeSpan.FromDays( 30 );
            Assert.IsTrue( ChatSessionHelper.IsSignInPersisted( session, timeout ) );
            Assert.IsFalse( ChatSessionHelper.IsSignInPersisted( session, TimeSpan.FromHours( 2 ) ) );
            session.IsPersistent = false;
            Assert.IsFalse( ChatSessionHelper.IsSignInPersisted( session, timeout ) );
            session.IsPersistent = true;
            session.CreationSource = Rock.Enums.Security.PersonSessionCreationSource.ApiKey;
            Assert.IsFalse( ChatSessionHelper.IsSignInPersisted( session, timeout ) );
            Assert.IsFalse( ChatSessionHelper.IsSignInPersisted( null, timeout ) );
        }

        [TestMethod]
        public void IsSignInPersisted_APersistedSessionThatEndsWithinADayIsNotKept()
        {
            var issued = RockDateTime.Now;
            bool IsKept( TimeSpan life ) => ChatSessionHelper.IsSignInPersisted( new PersonSession
            {
                CreationSource = Rock.Enums.Security.PersonSessionCreationSource.Component,
                UserLoginId = 7,
                IsPersistent = true,
                IssuedDateTime = issued,
                ExpiresDateTime = issued.Add( life )
            }, TimeSpan.FromDays( 30 ) );

            Assert.IsFalse( IsKept( TimeSpan.FromMinutes( 120 ) ), "a code sign-in" );
            Assert.IsFalse( IsKept( TimeSpan.FromDays( 1 ).Subtract( TimeSpan.FromMinutes( 1 ) ) ), "just under a day" );
            Assert.IsTrue( IsKept( TimeSpan.FromDays( 1 ) ), "a day" );
        }

        [TestMethod]
        public void IsSignInPersisted_UsesTheLatestLoginOnAReusedSession()
        {
            var login = RockDateTime.Now;
            var session = new PersonSession
            {
                CreationSource = Rock.Enums.Security.PersonSessionCreationSource.Component,
                UserLoginId = 7,
                IsPersistent = true,
                IssuedDateTime = login.AddDays( -3 ),
                LastStepUpAuthenticationDateTime = login,
                ExpiresDateTime = login.AddHours( 2 )
            };

            Assert.IsFalse( ChatSessionHelper.IsSignInPersisted( session, TimeSpan.FromDays( 30 ) ) );
            session.ExpiresDateTime = login.AddDays( 1 );
            Assert.IsTrue( ChatSessionHelper.IsSignInPersisted( session, TimeSpan.FromDays( 30 ) ) );
        }

        [TestMethod]
        public void BuildInitializationBox_CarriesTheSessionAndTheChurchName()
        {
            var session = ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext );

            var box = ChatSessionHelper.BuildInitializationBox( session, "Cedar Hill Church" );

            Assert.AreSame( session, box.Session );
            Assert.AreEqual( "Cedar Hill Church", box.OrganizationName );
        }

        [TestMethod]
        public void PointImage_TheShellReceivesBothVersionedAddressesOnlyAfterAdmission()
        {
            const string small = "/Plugins/ChatTest/point-small.svg";
            const string large = "/Plugins/ChatTest/point-large.svg";
            using ( TestHelper.CreateScopedRockApp() )
            {
                try
                {
                    // A unit test has no ASP.NET file host. Seed its two fingerprint cache entries.
                    HttpRuntime.Cache.Insert( small, small + "?v=11" );
                    HttpRuntime.Cache.Insert( large, large + "?v=22" );
                    ChatPointsExtension.Register( "~" + small, "~" + large );
                    var session = new ChatShellSessionBag { Gate = "ok" };
                    var box = ChatSessionHelper.BuildInitializationBox( session, "Church" );
                    var image = JObject.Parse( box.ToCamelCaseJson( false, false ) )["pointImage"] as JObject;
                    Assert.IsNotNull( image );
                    Assert.AreEqual( small + "?v=11", ( string ) image["smallUrl"] );
                    Assert.AreEqual( large + "?v=22", ( string ) image["largeUrl"] );
                    Assert.AreEqual( 2, image.Count );

                    session.Gate = "age_verification_required";
                    Assert.IsNull( ChatSessionHelper.BuildInitializationBox( session, "Church" ).PointImage );
                }
                finally
                {
                    ChatPointsExtension.Register( null, null );
                    HttpRuntime.Cache.Remove( small );
                    HttpRuntime.Cache.Remove( large );
                }

                var admitted = new ChatShellSessionBag { Gate = "ok" };
                Assert.IsNull( ChatSessionHelper.BuildInitializationBox( admitted, "Church" ).PointImage );
            }
        }

        [TestMethod]
        public void PointPage_TheShellReceivesTheVersionedComponentAndTitleOnlyAfterAdmission()
        {
            const string component = "/Plugins/ChatTest/points.obs.js";
            using ( TestHelper.CreateScopedRockApp() )
            {
                try
                {
                    // A unit test has no ASP.NET file host. Seed its fingerprint cache entry.
                    HttpRuntime.Cache.Insert( component, component + "?v=33" );
                    ChatPointsExtension.RegisterPage( "~" + component, " Points " );
                    var session = new ChatShellSessionBag { Gate = "ok" };
                    var box = ChatSessionHelper.BuildInitializationBox( session, "Church" );
                    var page = JObject.Parse( box.ToCamelCaseJson( false, false ) )["pointPage"] as JObject;
                    Assert.IsNotNull( page );
                    Assert.AreEqual( component + "?v=33", ( string ) page["componentUrl"] );
                    Assert.AreEqual( "Points", ( string ) page["title"] );
                    Assert.AreEqual( 2, page.Count );

                    session.Gate = "age_verification_required";
                    Assert.IsNull( ChatSessionHelper.BuildInitializationBox( session, "Church" ).PointPage );
                }
                finally
                {
                    ChatPointsExtension.RegisterPage( null, null );
                    HttpRuntime.Cache.Remove( component );
                }

                var admitted = new ChatShellSessionBag { Gate = "ok" };
                Assert.IsNull( ChatSessionHelper.BuildInitializationBox( admitted, "Church" ).PointPage );
            }
        }

        [TestMethod]
        public void PointPage_OnlyAnInstalledLocalScriptWithATitleIsAPage()
        {
            string Version( string path ) => path.Substring( 1 ) + "?v=123";
            const string component = "~/Plugins/Local/points.obs.js";

            Assert.AreEqual( "/Plugins/Local/points.obs.js?v=123", ChatPointsExtension.BuildPage( component, "Points", Version ).ComponentUrl );
            Assert.IsNull( ChatPointsExtension.BuildPage( component, "Points", path => path.Substring( 1 ) ) );
            Assert.IsNull( ChatPointsExtension.BuildPage( component, " ", Version ) );

            foreach ( var invalid in new[] { null, "https://other.example/a.js", "~//other.example/a.js", "~/Plugins/../a.js",
                "~/Plugins/a.js?x=1", "~/Plugins/a.obs", "~/Plugins/a.svg", "~/Plugins/\\a.js" } )
            {
                Assert.IsNull( ChatPointsExtension.BuildPage( invalid, "Points", Version ) );
            }
        }

        [TestMethod]
        public void PluginWindow_TheShellReceivesItOnlyAfterAdmission()
        {
            const string component = "/Plugins/ChatTest/window.obs.js";
            using ( TestHelper.CreateScopedRockApp() )
            {
                try
                {
                    // A unit test has no ASP.NET file host. Seed its fingerprint cache entry.
                    HttpRuntime.Cache.Insert( component, component + "?v=33" );
                    ChatPluginWindow.Register( "~" + component, new ChatPluginWindowBag { Title = "Ask the team", Label = "Ask", Tag = "New" } );
                    var session = new ChatShellSessionBag { Gate = "ok" };
                    var window = ChatSessionHelper.BuildInitializationBox( session, "Church" ).PluginWindow;
                    Assert.IsNotNull( window );
                    Assert.AreEqual( component + "?v=33", window.ComponentUrl );

                    session.Gate = "age_verification_required";
                    Assert.IsNull( ChatSessionHelper.BuildInitializationBox( session, "Church" ).PluginWindow );
                }
                finally
                {
                    ChatPluginWindow.Register( null, null );
                    HttpRuntime.Cache.Remove( component );
                }

                var admitted = new ChatShellSessionBag { Gate = "ok" };
                Assert.IsNull( ChatSessionHelper.BuildInitializationBox( admitted, "Church" ).PluginWindow );
            }
        }

        [TestMethod]
        public void PluginWindow_OnlyAnInstalledLocalScriptWithATitleAndALabelIsAWindow()
        {
            string Version( string path ) => path.Substring( 1 ) + "?v=123";
            const string component = "~/Plugins/Local/window.obs.js";

            // An address given with the words is never used: the registered path alone says what is loaded.
            var words = new ChatPluginWindowBag { ComponentUrl = "https://other.example/a.js", Title = " Ask the team ", Label = " Ask ", Tag = " ", Tooltip = "Ask away" };
            var window = ChatPluginWindow.Build( component, words, Version );

            Assert.AreEqual( "/Plugins/Local/window.obs.js?v=123", window.ComponentUrl );
            Assert.AreEqual( "Ask the team", window.Title );
            Assert.AreEqual( "Ask", window.Label );
            Assert.AreEqual( "", window.Tag );
            Assert.IsNull( window.Description );
            Assert.AreEqual( "Ask away", window.Tooltip );

            Assert.IsNull( ChatPluginWindow.Build( component, words, path => path.Substring( 1 ) ) );
            Assert.IsNull( ChatPluginWindow.Build( component, null, Version ) );
            Assert.IsNull( ChatPluginWindow.Build( component, new ChatPluginWindowBag { Title = "Ask the team" }, Version ) );
            Assert.IsNull( ChatPluginWindow.Build( component, new ChatPluginWindowBag { Label = "Ask" }, Version ) );
            Assert.IsNull( ChatPluginWindow.Build( "https://other.example/a.js", words, Version ) );
            Assert.IsNull( ChatPluginWindow.Build( "~/Plugins/../a.js", words, Version ) );
        }

        [TestMethod]
        public void Points_OnlyAPluginCanRegisterTheOptionalDestination()
        {
            var guid = Guid.NewGuid();
            try
            {
                ChatPointsExtension.Register( null, null, guid );
                Assert.AreEqual( guid, ChatPointsExtension.PersonAttributeGuid );
                Assert.IsNull( ChatPointsExtension.Image );
                Assert.IsFalse( JsonConvert.SerializeObject( ChatSessionHelper.BuildInitializationBox( null, "Church" ) ).Contains( guid.ToString() ) );
            }
            finally
            {
                ChatPointsExtension.Register( null, null );
            }

            Assert.IsNull( ChatPointsExtension.PersonAttributeGuid );
        }

        [TestMethod]
        public void PointImage_OnlyInstalledLocalFilesWithVersionsReachTheShell()
        {
            var box = ChatSessionHelper.BuildInitializationBox( null, "Church", null, null, null, "https://example.org/icon.svg" );
            Assert.IsNull( box.PointImage );

            string Version( string path ) => path.Substring( 1 ) + "?v=123";
            const string small = "~/Plugins/Local/Images/point.svg";
            const string large = "~/Plugins/Local/Images/large.png";
            var image = ChatPointsExtension.BuildImage( small, large, Version );
            Assert.AreEqual( "/Plugins/Local/Images/point.svg?v=123", image.SmallUrl );
            Assert.AreEqual( "/Plugins/Local/Images/large.png?v=123", image.LargeUrl );
            Assert.IsNull( ChatPointsExtension.BuildImage( small, large, path => path.Substring( 1 ) ) );

            foreach ( var invalid in new[] { null, "//other.example/a.svg", "https://other.example/a.svg", "~//other.example/a.svg",
                "~/Plugins/../a.svg", "~/Plugins/a.svg?x=1", "~/Plugins/a.svg#x", "~/Plugins/a.aspx", "~/Plugins/%2fother/a.png", "~/Plugins/\\a.svg" } )
            {
                Assert.IsNull( ChatPointsExtension.BuildImage( invalid, large, Version ) );
                Assert.IsNull( ChatPointsExtension.BuildImage( small, invalid, Version ) );
            }
        }

        [TestMethod]
        public void BuildInitializationBox_LinkToAReply_CarriesTheChannelTheThreadRootAndTheMessageAsNumbers()
        {
            // A tap on a thread reply's push opens the page at that reply in its thread.
            var session = ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext );

            var box = ChatSessionHelper.BuildInitializationBox( session, "Cedar Hill Church", "6f1c2a9e-0000-4000-8000-000000000001", "970", "981", null );

            Assert.AreSame( session, box.Session );
            Assert.AreEqual( "Cedar Hill Church", box.OrganizationName );
            Assert.AreEqual( Guid.Parse( "6f1c2a9e-0000-4000-8000-000000000001" ), box.ChannelGuid );
            Assert.AreEqual( 970L, box.ThreadRootId );
            Assert.AreEqual( 981L, box.MessageId );
        }

        [TestMethod]
        public void BuildInitializationBox_MalformedThreadRootOrMessage_IsDropped()
        {
            // A message id is a positive whole number; anything else in the link names no message,
            // so the page opens the channel alone rather than failing.
            var session = ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext );

            foreach ( var malformed in new[] { null, "", " ", "abc", "0", "-5", "1.5", "970abc", "99999999999999999999999" } )
            {
                var box = ChatSessionHelper.BuildInitializationBox( session, "Cedar Hill Church", "6f1c2a9e-0000-4000-8000-000000000001", malformed, malformed, null );

                Assert.IsNull( box.ThreadRootId, $"'{malformed}' reached the box as a thread root" );
                Assert.IsNull( box.MessageId, $"'{malformed}' reached the box as a message" );
                Assert.AreEqual( Guid.Parse( "6f1c2a9e-0000-4000-8000-000000000001" ), box.ChannelGuid, $"'{malformed}' lost the channel" );
            }
        }

        [TestMethod]
        public void BuildInitializationBox_MalformedChannel_IsDropped()
        {
            var session = ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext );

            var box = ChatSessionHelper.BuildInitializationBox( session, "Cedar Hill Church", "not-a-guid", "970", "981", null );

            Assert.IsNull( box.ChannelGuid );
        }

        [TestMethod]
        public void BuildInitializationBox_LinkToAMessage_CarriesTheChannelAndTheMessageWithNoThreadRoot()
        {
            // A missed-message email's button opens the page at a message in its conversation.
            var session = ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext );

            var box = ChatSessionHelper.BuildInitializationBox( session, "Cedar Hill Church", "6f1c2a9e-0000-4000-8000-000000000001", null, "981", null );

            Assert.AreEqual( Guid.Parse( "6f1c2a9e-0000-4000-8000-000000000001" ), box.ChannelGuid );
            Assert.IsNull( box.ThreadRootId );
            Assert.AreEqual( 981L, box.MessageId );
        }

        [TestMethod]
        public void BuildInitializationBox_LinkToNotificationSettings_CarriesTheSectionInOneSpelling()
        {
            // The email's foot opens Chat settings at Notifications. Rock's page parameters are
            // matched without regard to case, so the value is too, and the chat reads one spelling.
            var session = ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext );

            foreach ( var spelled in new[] { "notifications", "Notifications", "NOTIFICATIONS" } )
            {
                var box = ChatSessionHelper.BuildInitializationBox( session, "Cedar Hill Church", null, null, null, spelled );

                Assert.AreEqual( "notifications", box.ChatSettingsSection, $"'{spelled}' did not open Notifications" );
            }
        }

        [TestMethod]
        public void BuildInitializationBox_AnyOtherSettingsSection_IsDropped()
        {
            // Only the parts the chat knows are passed on; anything else a link carries, markup
            // included, never reaches the page, which opens as it would without it.
            var session = ChatSessionHelper.OpenSession( Adult(), SigningConfig(), _rockContext );

            foreach ( var other in new[] { null, "", " ", "sounds", "privacy", " notifications", "notifications ", "notification", "notifications2", "<script>alert(1)</script>" } )
            {
                var box = ChatSessionHelper.BuildInitializationBox( session, "Cedar Hill Church", null, null, null, other );

                Assert.IsNull( box.ChatSettingsSection, $"'{other}' reached the box as a settings section" );
            }
        }

        [TestMethod]
        public void InitializationBox_CarriesNoLayout()
        {
            // The chat draws a channel and a direct message each in its own look, so nothing Rock
            // sends may choose one for the whole block.
            Assert.IsNull( typeof( ChatShellInitializationBox ).GetProperty( "Layout" ) );
        }

        [TestMethod]
        public void OpenSession_PersonOutsideTheDirectMessageDataView_MayNotStartOne()
        {
            // A church that names a Direct Message Access data view which resolved to someone else.
            var config = SigningConfig();
            config.Configuration.DirectMessageAccessDataViewGuid = Guid.Parse( "dddddddd-dddd-4ddd-8ddd-dddddddddddd" );
            config.DirectMessageAccessPersonIds = new System.Collections.Generic.HashSet<int> { 999 };

            var bag = ChatSessionHelper.OpenSession( Adult(), config, _rockContext );

            Assert.AreEqual( "ok", bag.Gate );
            Assert.IsFalse( bag.CanStartDm );
        }

        [TestMethod]
        public void OpenSession_RefusedGates_CarryTheGateAndNoPlatformSettings()
        {
            var deceased = Adult();
            deceased.IsDeceased = true;

            var noBirthdate = Adult();
            noBirthdate.BirthYear = null;
            noBirthdate.BirthMonth = null;
            noBirthdate.BirthDay = null;

            var child = Adult();
            child.BirthYear = RockDateTime.Now.Year - 8;

            var notConfigured = SigningConfig();
            notConfigured.Configuration.TenantId = null;

            var cases = new[]
            {
                (Person: (Person) null, Config: SigningConfig(), Gate: "sign_in_required"),
                (Person: Adult(), Config: notConfigured, Gate: "not_configured"),
                (Person: deceased, Config: SigningConfig(), Gate: "deceased"),
                (Person: noBirthdate, Config: SigningConfig(), Gate: "age_verification_required"),
                (Person: child, Config: SigningConfig(), Gate: "age_restricted")
            };

            foreach ( var c in cases )
            {
                var bag = ChatSessionHelper.OpenSession( c.Person, c.Config, _rockContext );

                Assert.AreEqual( c.Gate, bag.Gate );
                Assert.IsNull( bag.ProjectUrl, $"{c.Gate} was told where the platform is" );
                Assert.IsNull( bag.PublishableKey, $"{c.Gate} was given the publishable key" );
                Assert.IsNull( bag.TenantId, $"{c.Gate} was told the church's platform id" );
                Assert.IsNull( bag.PersonAliasGuid, $"{c.Gate} was told their platform identity" );
                Assert.IsFalse( bag.CanStartDm, $"{c.Gate} was offered direct messages" );
                Assert.IsNull( bag.PersonNickName, $"{c.Gate} was told their name" );
                Assert.IsNull( bag.PersonLastName, $"{c.Gate} was told their name" );
                Assert.IsNull( bag.PersonPhotoUrl, $"{c.Gate} was given their photo" );
            }
        }

        [TestMethod]
        public void OpenSession_Ok_SerialisesNoTokenAndNoPartOfTheSigningKey()
        {
            var config = SigningConfig();
            var privatePart = Newtonsoft.Json.Linq.JObject.Parse( config.Configuration.PrivateKey )
                .GetValue( "d", StringComparison.OrdinalIgnoreCase )
                .ToString();
            Assert.IsFalse( string.IsNullOrEmpty( privatePart ), "the fixture key has no private part to look for" );

            var box = new ChatShellInitializationBox { Session = ChatSessionHelper.OpenSession( Adult(), config, _rockContext ) };
            var json = JsonConvert.SerializeObject( box );

            Assert.IsFalse( json.Contains( privatePart ), "the private key reached the browser" );
            Assert.IsFalse( json.Contains( Kid ), "the key id reached the browser" );
            // The box's own SecurityGrantToken is Rock's and is not ours to judge, so the session
            // bag alone is read for a token.
            var sessionJson = JsonConvert.SerializeObject( box.Session );
            Assert.IsFalse( sessionJson.IndexOf( "token", StringComparison.OrdinalIgnoreCase ) >= 0, "the session bag carries a token" );
        }

        [TestMethod]
        public void OpenSession_Ok_EnrolsThePersonOnceAcrossTwoOpens()
        {
            var person = Adult();

            ChatSessionHelper.OpenSession( person, SigningConfig(), _rockContext );
            ChatSessionHelper.OpenSession( person, SigningConfig(), _rockContext );

            Assert.AreEqual( 1, MarkerCount( _rockContext, person.Id ) );
        }

        [TestMethod]
        public void OpenSession_RefusedGate_EnrolsNobody()
        {
            var person = Adult();
            person.IsDeceased = true;

            ChatSessionHelper.OpenSession( person, SigningConfig(), _rockContext );

            Assert.AreEqual( 0, MarkerCount( _rockContext, person.Id ) );
        }

        #endregion

        #region Token

        [TestMethod]
        public void MintToken_Ok_ReturnsASignedSessionTokenAndItsExpiry()
        {
            var person = Adult();

            var bag = ChatSessionHelper.MintToken( person, SigningConfig(), _rockContext );

            Assert.AreEqual( "ok", bag.Gate );
            Assert.IsFalse( string.IsNullOrWhiteSpace( bag.ChurchToken ) );
            var token = new JwtSecurityTokenHandler().ReadJwtToken( bag.ChurchToken );
            Assert.AreEqual( person.PrimaryAliasGuid.ToString(), token.Subject );
            Assert.AreEqual( "chat.session", token.Payload["scp"].ToString() );
            Assert.AreEqual( token.ValidTo, bag.ExpiresAt?.UtcDateTime );
        }

        [TestMethod]
        public void MintToken_PersonBannedBetweenTwoAsks_IsRefusedOnTheSecond()
        {
            var person = Adult();

            var first = ChatSessionHelper.MintToken( person, SigningConfig(), _rockContext );
            AddBanListMember( _rockContext, person.Id, GroupMemberStatus.Active, isArchived: false );
            var second = ChatSessionHelper.MintToken( person, SigningConfig(), _rockContext );

            Assert.AreEqual( "ok", first.Gate );
            Assert.AreEqual( "banned", second.Gate );
            Assert.IsNull( second.ChurchToken );
            Assert.IsNull( second.ExpiresAt );
        }

        [TestMethod]
        public void MintToken_UnusableKey_CarriesTheGateAndNoExceptionText()
        {
            var config = SigningConfig();
            config.Configuration.PrivateKey = "{\"kty\":\"EC\"}";

            var bag = ChatSessionHelper.MintToken( Adult(), config, _rockContext );
            var json = JsonConvert.SerializeObject( bag );

            Assert.AreEqual( "invalid_key", bag.Gate );
            Assert.IsNull( bag.ChurchToken );
            Assert.IsFalse( json.IndexOf( "exception", StringComparison.OrdinalIgnoreCase ) >= 0 );
        }

        #endregion

        #region Mobile session

        [TestMethod]
        public void OpenMobileSession_Ok_CarriesWhatTheWebIsGivenAndTheFirstToken()
        {
            // The app pays one Rock round trip before it reaches the platform, so the session, the
            // church's name and campuses and the first token all come back together.
            var person = Adult();
            var campuses = new System.Collections.Generic.List<ChatCampusBag> { new ChatCampusBag { Guid = Guid.NewGuid(), Name = "Main Campus", ShortCode = "MAIN" } };

            var bag = ChatSessionHelper.OpenMobileSession( person, SigningConfig(), "Cedar Hill Church", campuses, "https://church.example/", _rockContext );

            Assert.AreEqual( "ok", bag.Session.Gate );
            Assert.AreEqual( person.PrimaryAliasGuid, bag.Session.PersonAliasGuid );
            Assert.AreEqual( "Cedar Hill Church", bag.OrganizationName );
            Assert.AreSame( campuses, bag.Campuses );
            Assert.AreEqual( "ok", bag.Token.Gate );
            var token = new JwtSecurityTokenHandler().ReadJwtToken( bag.Token.ChurchToken );
            Assert.AreEqual( person.PrimaryAliasGuid.ToString(), token.Subject );
            Assert.AreEqual( token.ValidTo, bag.Token.ExpiresAt?.UtcDateTime );
        }

        [TestMethod]
        public void OpenMobileSession_Ok_EnrolsThePersonAsTheWebDoes()
        {
            var person = Adult();

            ChatSessionHelper.OpenMobileSession( person, SigningConfig(), "Cedar Hill Church", null, "https://church.example/", _rockContext );

            Assert.AreEqual( 1, MarkerCount( _rockContext, person.Id ) );
        }

        [TestMethod]
        public void OpenMobileSession_Refused_CarriesTheGateAndNoToken()
        {
            var child = Adult();
            child.BirthYear = RockDateTime.Now.Year - 8;

            var bag = ChatSessionHelper.OpenMobileSession( child, SigningConfig(), "Cedar Hill Church", null, "https://church.example/", _rockContext );

            Assert.AreEqual( "age_restricted", bag.Session.Gate );
            Assert.IsNull( bag.Session.ProjectUrl );
            Assert.IsNull( bag.Token, "a person the gates refused was signed a token" );
            Assert.AreEqual( 0, MarkerCount( _rockContext, child.Id ) );
        }

        [TestMethod]
        public void ToPublicUrl_ARelativePhotoAddress_IsMadeWholeOnTheChurchsPublicSite()
        {
            // The web resolves Rock's relative photo address against its own page; the app has no
            // page to resolve it against.
            using ( TestHelper.CreateScopedRockApp() )
            {
                Assert.AreEqual( "https://church.example/GetImage.ashx?id=42", ChatSessionHelper.ToPublicUrl( "https://church.example/", "/GetImage.ashx?id=42" ) );
                Assert.AreEqual( "https://church.example/GetImage.ashx?id=42", ChatSessionHelper.ToPublicUrl( "https://church.example", "GetImage.ashx?id=42" ) );
                Assert.AreEqual( "https://cdn.example/p.jpg", ChatSessionHelper.ToPublicUrl( "https://church.example/", "https://cdn.example/p.jpg" ) );
                Assert.IsNull( ChatSessionHelper.ToPublicUrl( "https://church.example/", null ) );
            }
        }

        [TestMethod]
        public void ToPublicUrl_WhereRockIsInAFolderOfItsSite_NamesTheFolderOnce()
        {
            var hosting = new Mock<IHostingSettings>();
            hosting.Setup( h => h.VirtualRootPath ).Returns( "/rock/" );

            using ( TestHelper.CreateScopedRockApp( services => services.AddSingleton( hosting.Object ) ) )
            {
                Assert.AreEqual( "https://church.example/rock/chat", ChatSessionHelper.ToPublicUrl( "https://church.example/rock/", "/rock/chat" ) );
                Assert.AreEqual( "https://church.example/rock/rocket", ChatSessionHelper.ToPublicUrl( "https://church.example/rock", "/rocket" ) );
            }
        }

        [TestMethod]
        public void ToPublicUrl_NoPublicAddressSet_GivesNoPhoto()
        {
            // A relative address is of no use to the app, which then draws the person's initials.
            Assert.IsNull( ChatSessionHelper.ToPublicUrl( null, "/GetImage.ashx?id=42" ) );
            Assert.IsNull( ChatSessionHelper.ToPublicUrl( " ", "/GetImage.ashx?id=42" ) );
            Assert.AreEqual( "https://cdn.example/p.jpg", ChatSessionHelper.ToPublicUrl( null, "https://cdn.example/p.jpg" ) );
        }

        [TestMethod]
        public void OpenMobileSession_NoPhoto_CarriesNone()
        {
            var person = Adult();
            person.PhotoId = null;

            var bag = ChatSessionHelper.OpenMobileSession( person, SigningConfig(), "Cedar Hill Church", null, "https://church.example/", _rockContext );

            Assert.IsNull( bag.Session.PersonPhotoUrl );
        }

        #endregion

        #region Support

        private static Campus TestCampus( int id, string guid, string name, string shortCode, bool isActive, int order = 0 )
        {
            return new Campus
            {
                Id = id,
                Guid = Guid.Parse( guid ),
                Name = name,
                ShortCode = shortCode,
                IsActive = isActive,
                Order = order
            };
        }

        #endregion Support
    }
}
