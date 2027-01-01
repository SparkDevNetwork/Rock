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

using Rock.Communication.Chat.Platform.Doors;
using Rock.Data;
using Rock.Lava;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Configuration;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Doors
{
    /// <summary>
    /// The door behind a profile card's contact details and the church's template: whom it answers
    /// for, what it reads from Rock, and what of a template's output reaches another person's page.
    /// </summary>
    /// <remarks>
    /// The browser names a person and nothing else, so each case is one a person could ask for by
    /// passing someone's alias guid. The scene's church shows details by default.
    /// </remarks>
    [TestClass]
    public class ChatProfileDoorTests : DatabaseTestsBase
    {
        #region Whom it answers for

        [TestMethod]
        public void AViewerChatRefusesIsToldNothing()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                scene.AddToBanList( viewer );

                AssertNothingShown( Details( scene, viewer, scene.Alias( target ) ) );
            }
        }

        [TestMethod]
        public void NobodySignedInIsToldNothing()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var target = AddReachablePerson( scene, "Target" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    AssertNothingShown( ChatDoorHelper.GetProfileDetailsAsync( null, scene.Alias( target ), scene.Configuration, null, rockContext ).GetAwaiter().GetResult() );
                }
            }
        }

        [TestMethod]
        public void SomeoneShowingDetailsIsShown()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );

                var details = Details( scene, viewer, scene.Alias( target ) );

                Assert.IsTrue( details.IsShown );
                Assert.AreEqual( "target@example.org", details.Email );
                StringAssert.Contains( details.MobilePhone, "555-0142" );
                Assert.AreEqual( "tel:+16025550142", details.MobilePhoneUri );
            }
        }

        [TestMethod]
        public void SomeoneWhoTurnedDetailsOffIsNotShownWhateverTheChurchSays()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                SetProfilePublic( target, false );

                AssertNothingShown( Details( scene, viewer, scene.Alias( target ) ) );
            }
        }

        [TestMethod]
        public void SomebodyThePersonBlockedGetsTheCardOfDetailsTurnedOff()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var other = scene.AddChatPerson( "Other" );
                var target = AddReachablePerson( scene, "Target" );
                GiveContactDetails( viewer );
                MakeRockAdministrator( scene, viewer );
                scene.Configuration.ProfileCardLavaTemplate = "<p>{{ Person.Email }}</p>";

                SetProfilePublic( target, false );
                var off = Details( scene, viewer, scene.Alias( target ) ).ToJson();
                Assert.AreEqual( 1, scene.Platform.ShowsDetailsCalls.Count, "asked with the setting off too, so neither answer comes sooner" );

                SetProfilePublic( target, true );
                StringAssert.Contains( Details( scene, viewer, scene.Alias( target ) ).LavaHtml, "target@example.org" );

                scene.Platform.Blocks.Add( (scene.Alias( target ), scene.Alias( viewer )) );
                var blocked = Details( scene, viewer, scene.Alias( target ) );

                Assert.AreEqual( off, blocked.ToJson() );
                Assert.IsFalse( blocked.IsShown );
                Assert.IsFalse( blocked.IsCheckFailed );
                Assert.AreEqual( ProfileUrlOf( target ), blocked.PersonProfileUrl, "staff may open the person's record in Rock as before" );
                Assert.AreEqual( (scene.Alias( viewer ), scene.Alias( target )), scene.Platform.ShowsDetailsCalls.Last(), "asked as the person looking" );

                Assert.IsTrue( Details( scene, other, scene.Alias( target ) ).IsShown, "anybody else" );
                Assert.IsTrue( Details( scene, target, scene.Alias( viewer ) ).IsShown, "the one who blocked still sees the other's" );
            }
        }

        [TestMethod]
        [DataRow( false, DisplayName = "It answers that it is down" )]
        [DataRow( true, DisplayName = "It does not answer in time" )]
        public void WhereThePlatformGivesNoAnswerTheCardSaysSoAlikeForEverybody( bool isSilent )
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                Assert.IsFalse( Details( scene, viewer, scene.Alias( target ) ).IsCheckFailed );

                scene.Platform.IsShowsDetailsFailing = !isSilent;
                scene.Platform.IsShowsDetailsSilent = isSilent;
                var shown = Details( scene, viewer, scene.Alias( target ) );
                AssertNothingShown( shown );
                Assert.IsTrue( shown.IsCheckFailed );

                scene.Platform.Blocks.Add( (scene.Alias( target ), scene.Alias( viewer )) );
                Assert.AreEqual( shown.ToJson(), Details( scene, viewer, scene.Alias( target ) ).ToJson(), "a block" );

                SetProfilePublic( target, false );
                Assert.AreEqual( shown.ToJson(), Details( scene, viewer, scene.Alias( target ) ).ToJson(), "details off" );
            }
        }

        [TestMethod]
        public void SomeoneWhoNeverChoseFollowsTheChurchBothWays()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                SetProfilePublic( target, null );

                Assert.IsTrue( Details( scene, viewer, scene.Alias( target ) ).IsShown, "the church shows details by default" );

                scene.Configuration.AreChatProfilesVisible = false;
                AssertNothingShown( Details( scene, viewer, scene.Alias( target ) ) );

                SetProfilePublic( target, true );
                Assert.IsTrue( Details( scene, viewer, scene.Alias( target ) ).IsShown, "their own choice wins over the church's" );
            }
        }

        [TestMethod]
        public void SomeoneChatHasNeverSeenIsNotShown()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );

                // In Rock, with contact details, and in no group chat reads.
                var stranger = scene.Fixture.AddPerson( "Stranger" );
                GiveContactDetails( stranger );

                AssertNothingShown( Details( scene, viewer, scene.Alias( stranger ) ) );
            }
        }

        [TestMethod]
        public void SomeoneChatRefusesIsNotShown()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                scene.SetAge( viewer, 30 );

                var banned = AddReachablePerson( scene, "Banned" );
                scene.SetAge( banned, 30 );
                scene.AddToBanList( banned );

                var deceased = AddReachablePerson( scene, "Deceased" );
                scene.SetAge( deceased, 30 );
                scene.MakeDeceased( deceased );

                var inactive = AddReachablePerson( scene, "Inactive" );
                scene.SetAge( inactive, 30 );
                scene.MakeInactive( inactive );

                var young = AddReachablePerson( scene, "Young" );
                scene.SetAge( young, 12 );

                // Others find somebody with no birthdate, and still see none of their contact details:
                // chat cannot tell how old they are.
                var unknownAge = AddReachablePerson( scene, "UnknownAge" );

                var adult = AddReachablePerson( scene, "Adult" );
                scene.SetAge( adult, 30 );

                AssertNothingShown( Details( scene, viewer, scene.Alias( banned ) ), "on the Ban List" );
                AssertNothingShown( Details( scene, viewer, scene.Alias( deceased ) ), "deceased" );
                AssertNothingShown( Details( scene, viewer, scene.Alias( inactive ) ), "inactive" );
                AssertNothingShown( Details( scene, viewer, scene.Alias( young ) ), "under the church's minimum age" );
                AssertNothingShown( Details( scene, viewer, scene.Alias( unknownAge ) ), "no birthdate where there is a minimum age" );
                Assert.IsTrue( Details( scene, viewer, scene.Alias( adult ) ).IsShown, "an adult in the same scene is shown" );
            }
        }

        [TestMethod]
        public void AnAliasMergedAwayFindsThePersonItBelongsToNow()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                var mergedAlias = scene.Fixture.AddExtraAlias( target );

                var details = Details( scene, viewer, mergedAlias );

                Assert.IsTrue( details.IsShown );
                Assert.AreEqual( "target@example.org", details.Email );
            }
        }

        [TestMethod]
        public void AnAliasThatIsNobodysIsToldNothing()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );

                AssertNothingShown( Details( scene, viewer, Guid.NewGuid() ) );
            }
        }

        [TestMethod]
        public void OneViewerReadsOnlySoManyDifferentPeopleAMinute()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );

                // Names that are nobody count as people read, so guessing is bounded too.
                for ( var i = 0; i < ChatDoorHelper.MaxProfilesReadPerMinute - 1; i++ )
                {
                    Details( scene, viewer, Guid.NewGuid() );
                }

                Assert.IsTrue( Details( scene, viewer, scene.Alias( target ) ).IsShown, "the last person allowed" );
                Assert.IsTrue( Details( scene, viewer, scene.Alias( target ) ).IsShown, "the same person again" );

                var another = AddReachablePerson( scene, "Another" );
                AssertNothingShown( Details( scene, viewer, scene.Alias( another ) ), "one more person in the same minute" );

                var otherViewer = scene.AddChatPerson( "OtherViewer" );
                Assert.IsTrue( Details( scene, otherViewer, scene.Alias( another ) ).IsShown, "another viewer has a minute of their own" );
            }
        }

        #endregion Whom it answers for

        #region What it reads

        [TestMethod]
        public void AnUnlistedMobileIsLeftOutAndAHomePhoneIsNeverShown()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = scene.AddChatPerson( "Target" );
                SetEmail( target, "target@example.org", isActive: true, EmailPreference.EmailAllowed );
                AddPhone( target, Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE, "6025550142", isUnlisted: true );
                AddPhone( target, Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_HOME, "6025550199", isUnlisted: false );

                var details = Details( scene, viewer, scene.Alias( target ) );

                Assert.IsTrue( details.IsShown );
                Assert.IsNull( details.MobilePhone );
                Assert.IsNull( details.MobilePhoneUri );
            }
        }

        [TestMethod]
        public void AnEmailRockKnowsIsDeadIsLeftOutAndDoNotEmailIsStillShown()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );

                var dead = scene.AddChatPerson( "Dead" );
                SetEmail( dead, "dead@example.org", isActive: false, EmailPreference.EmailAllowed );

                var doNotEmail = scene.AddChatPerson( "DoNotEmail" );
                SetEmail( doNotEmail, "quiet@example.org", isActive: true, EmailPreference.DoNotEmail );

                Assert.IsNull( Details( scene, viewer, scene.Alias( dead ) ).Email );
                Assert.AreEqual( "quiet@example.org", Details( scene, viewer, scene.Alias( doNotEmail ) ).Email, "do not email governs bulk mail, not being reached one to one" );
            }
        }

        #endregion What it reads

        #region The church's template

        [TestMethod]
        public void TheTemplateSeesThePersonOnTheCardAndThePersonLooking()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                scene.Configuration.ProfileCardLavaTemplate = "<p>{{ Person.LastName }} for {{ CurrentPerson.LastName }}</p>";

                Assert.AreEqual( "<p>Target for Viewer</p>", Details( scene, viewer, scene.Alias( target ) ).LavaHtml );
            }
        }

        [TestMethod]
        public void NoTemplateRunsForSomeoneNotShown()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                SetProfilePublic( target, false );
                scene.Configuration.ProfileCardLavaTemplate = "<p>{{ Person.LastName }}</p>";

                Assert.IsNull( Details( scene, viewer, scene.Alias( target ) ).LavaHtml );
            }
        }

        [TestMethod]
        public void ThePagesMergeFieldsAreMadeOnlyWhenTheTemplateRuns()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                var hidden = AddReachablePerson( scene, "Hidden" );
                SetProfilePublic( hidden, false );

                var made = 0;
                Func<IDictionary<string, object>> fields = () =>
                {
                    made++;
                    return new Dictionary<string, object>();
                };

                Details( scene, viewer, scene.Alias( target ), fields );
                Assert.AreEqual( 0, made, "no template" );

                scene.Configuration.ProfileCardLavaTemplate = "<p>{{ Person.LastName }}</p>";
                Details( scene, viewer, scene.Alias( hidden ), fields );
                Details( scene, viewer, Guid.NewGuid(), fields );
                Assert.AreEqual( 0, made, "someone not shown, and nobody at all" );

                Assert.AreEqual( "<p>Target</p>", Details( scene, viewer, scene.Alias( target ), fields ).LavaHtml );
                Assert.AreEqual( 1, made, "once, for the template that ran" );
            }
        }

        [TestMethod]
        public void AnImageLoadsOnlyFromTheChurchsOwnSite()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                var host = new Uri( GlobalAttributesCache.Value( "PublicApplicationRoot" ) ).Host;
                scene.Configuration.ProfileCardLavaTemplate = $"<img src=\"/GetImage.ashx?id=1\"><img src=\"https://{host}/a.png\"><img src=\"https://a.example/pixel.png\"><img src=\"//a.example/pixel.png\">";

                Assert.AreEqual( $"<img src=\"/GetImage.ashx?id=1\"><img src=\"https://{host}/a.png\">", Details( scene, viewer, scene.Alias( target ) ).LavaHtml );
            }
        }

        [TestMethod]
        public void ACommandRunsOnlyWhenTheChurchEnabledIt()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                scene.Configuration.ProfileCardLavaTemplate = "{% sql %}SELECT 'RAN' + 'MARKER' AS [V]{% endsql %}{% for row in results %}<b>{{ row.V }}</b>{% endfor %}";

                var refused = Details( scene, viewer, scene.Alias( target ) ).LavaHtml ?? string.Empty;
                Assert.IsFalse( refused.Contains( "RANMARKER" ), refused );

                scene.Configuration.ProfileCardEnabledLavaCommands = new List<string> { "Sql" };
                Assert.AreEqual( "<b>RANMARKER</b>", Details( scene, viewer, scene.Alias( target ) ).LavaHtml );
            }
        }

        [TestMethod]
        public void ABrokenTemplateShowsNoErrorAndTheRestStillShows()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                scene.Configuration.ProfileCardLavaTemplate = "{% if %}<p>never</p>";

                var details = Details( scene, viewer, scene.Alias( target ) );

                Assert.IsTrue( details.IsShown );
                Assert.AreEqual( "target@example.org", details.Email );
                Assert.IsNull( details.LavaHtml, "an error's text is for the template's author, not everyone who opens a card" );
            }
        }

        [TestMethod]
        public void APersonsOwnMarkupCannotScriptThePeopleWhoOpenTheirCard()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                // Short enough for the column, and a script link a blocklist would read as plain text.
                scene.Fixture.SetNickNameDirectly( target, "<a href=java&#9;script:x onclick=y>Ann</a>" );
                scene.Configuration.ProfileCardLavaTemplate = "<p>{{ Person.NickName }}</p>";

                Assert.AreEqual( "<p><a rel=\"noopener noreferrer\">Ann</a></p>", Details( scene, viewer, scene.Alias( target ) ).LavaHtml );
            }
        }

        /// <summary>
        /// A person's own fields are values the church's template writes, never a template of their
        /// own, so Lava a person puts in their name shows as typed even with Sql enabled for the
        /// card. Run, the first tag would read "LAVA RAN" and the sql block would print a row. The
        /// template members paste elsewhere is longer than a name column, so it is split across the
        /// nickname, the first name and the last name.
        /// </summary>
        [TestMethod]
        public void LavaInAPersonsNameShowsAsTypedAndNeverRuns()
        {
            const string nickName = "{{ 'Lava ran' | Upcase }} {% raw %}x{% endraw %}";
            const string firstName = "{[ panel ]}{[ endpanel ]}";
            const string lastName = "{% sql %}SELECT 1{% endsql %}";

            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                scene.Fixture.SetNickNameDirectly( target, nickName );
                scene.Fixture.SetLastNameDirectly( target, lastName );
                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [FirstName] = @p1 WHERE [Id] = @p0", target, firstName );
                }

                scene.Configuration.ProfileCardLavaTemplate = "<p>{{ Person.NickName }} {{ Person.FirstName }} {{ Person.LastName }}</p>";
                scene.Configuration.ProfileCardEnabledLavaCommands = new List<string> { "Sql" };

                var html = Details( scene, viewer, scene.Alias( target ) ).LavaHtml;

                // The card's sanitizer writes a quote as an entity; the text a viewer reads is the name as typed.
                Assert.AreEqual( "<p>" + nickName + " " + firstName + " " + lastName + "</p>", System.Net.WebUtility.HtmlDecode( html ) );
                Assert.IsFalse( html.Contains( "LAVA RAN" ), html );
            }
        }

        #endregion The church's template

        #region The person's page in Rock

        [TestMethod]
        public void AViewerThePersonProfilePageLetsViewIsGivenItsLink()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                MakeRockAdministrator( scene, viewer );
                var target = AddReachablePerson( scene, "Target" );

                var details = Details( scene, viewer, scene.Alias( target ) );

                Assert.IsTrue( details.IsShown );
                Assert.AreEqual( ProfileUrlOf( target ), details.PersonProfileUrl );
            }
        }

        [TestMethod]
        public void AViewerThePersonProfilePageRefusesIsNotGivenItsLink()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // Anyone who can chat, with no place on Rock's staff pages.
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );

                var details = Details( scene, viewer, scene.Alias( target ) );

                Assert.IsTrue( details.IsShown, "the card itself still shows" );
                Assert.IsNull( details.PersonProfileUrl );
            }
        }

        [TestMethod]
        public void TheLinkIsGivenWhenThePersonHidesTheirDetails()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // The page asks its own security, so a person's chat setting cannot hide them from
                // staff who may open their record anyway.
                var viewer = scene.AddChatPerson( "Viewer" );
                MakeRockAdministrator( scene, viewer );
                var target = AddReachablePerson( scene, "Target" );
                SetProfilePublic( target, false );

                var details = Details( scene, viewer, scene.Alias( target ) );

                Assert.IsFalse( details.IsShown );
                Assert.IsNull( details.Email );
                Assert.IsNull( details.LavaHtml );
                Assert.AreEqual( ProfileUrlOf( target ), details.PersonProfileUrl );
            }
        }

        [TestMethod]
        public void NoLinkIsGivenToSomeoneChatWouldNotShow()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                MakeRockAdministrator( scene, viewer );

                var stranger = scene.Fixture.AddPerson( "Stranger" );
                var banned = AddReachablePerson( scene, "Banned" );
                scene.AddToBanList( banned );

                // The card is the only way the browser names a person here, so an alias guessed or
                // leaked from another page must not become a way to find a record.
                AssertNothingShown( Details( scene, viewer, scene.Alias( stranger ) ), "never in chat" );
                AssertNothingShown( Details( scene, viewer, scene.Alias( banned ) ), "banned" );
            }
        }

        [TestMethod]
        public void NoLinkIsGivenToAViewerChatRefuses()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var viewer = scene.AddChatPerson( "Viewer" );
                MakeRockAdministrator( scene, viewer );
                scene.AddToBanList( viewer );
                var target = AddReachablePerson( scene, "Target" );

                AssertNothingShown( Details( scene, viewer, scene.Alias( target ) ) );
            }
        }

        [TestMethod]
        public void NoLinkIsGivenToStaffPastTheirReadsForTheMinute()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // The page would let this viewer open the record, but the read limit is counted
                // before anything about the person is read, the link included, so the limit bounds
                // finding records through the card for staff as for anyone.
                var viewer = scene.AddChatPerson( "Viewer" );
                MakeRockAdministrator( scene, viewer );
                var target = AddReachablePerson( scene, "Target" );

                for ( var i = 0; i < ChatDoorHelper.MaxProfilesReadPerMinute; i++ )
                {
                    Details( scene, viewer, Guid.NewGuid() );
                }

                AssertNothingShown( Details( scene, viewer, scene.Alias( target ) ), "one more person in the same minute" );
            }
        }

        [TestMethod]
        public void TheChurchsOwnAddressIsFilledInForEveryone()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // Anyone who can chat, with no place on Rock's staff pages.
                var viewer = scene.AddChatPerson( "Viewer" );
                var target = AddReachablePerson( scene, "Target" );
                SetProfilePublic( target, false );
                Guid personGuid;
                using ( var rockContext = new RockContext() )
                {
                    personGuid = new PersonService( rockContext ).Get( target ).Guid;
                }

                Assert.AreEqual( $"https://example.org/p/{personGuid}?id={target}", Details( scene, viewer, scene.Alias( target ), viewProfileAddress: "https://example.org/p/{PersonGuid}?id={PersonId}" ).PersonProfileUrl );
                Assert.IsNull( Details( scene, viewer, scene.Alias( target ), viewProfileAddress: "javascript:alert(1)" ).PersonProfileUrl, "one stored past the screen" );
            }
        }

        [TestMethod]
        public void TheChurchsOwnPageAsksItsOwnSecurity()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var plain = scene.AddChatPerson( "Plain" );
                var administrator = scene.AddChatPerson( "Administrator" );
                MakeRockAdministrator( scene, administrator );
                var target = AddReachablePerson( scene, "Target" );
                var page = PageCache.Get( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES.AsGuid() );

                using ( ChatLinkAddressDatabaseTests.WithRoute( "page/{PageId}" ) )
                {
                    var address = $"/page/{page.Id}?PersonId={{PersonId}}";
                    Assert.AreEqual( $"/page/{page.Id}?PersonId={target}", Details( scene, administrator, scene.Alias( target ), viewProfileAddress: address ).PersonProfileUrl );
                    Assert.IsNull( Details( scene, plain, scene.Alias( target ), viewProfileAddress: address ).PersonProfileUrl );
                }
            }
        }

        #endregion The person's page in Rock

        #region Who chat has seen

        [TestMethod]
        public void WhoChatHasSeenAgreesWithTheProjectionOnEveryArm()
        {
            using ( var scene = new ChatDoorScene() )
            {
                // On for everybody, so the projection turns it off only for whom chat does not know.
                scene.Configuration.IsOpenDirectMessagingAllowed = true;
                scene.Fixture.StoreConfiguration( scene.Configuration );

                var fixture = scene.Fixture;
                fixture.EnsureChatPeopleGroup();

                // The marker counts in any state; enrolment is never withdrawn.
                var marked = fixture.AddPerson( "Marked" );
                fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid(), marked, m => m.GroupMemberStatus = GroupMemberStatus.Inactive );

                var administrator = fixture.AddPerson( "Administrator" );
                scene.MakeChatAdministrator( administrator );

                var inactiveAdministrator = fixture.AddPerson( "InactiveAdministrator" );
                fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid(), inactiveAdministrator, m => m.GroupMemberStatus = GroupMemberStatus.Inactive );

                var banned = fixture.AddPerson( "Banned" );
                scene.AddToBanList( banned );

                // Chat is on for the group's type and the group has never been marked a channel.
                var unmarkedRoom = fixture.AddChannel( fixture.SharedGroupTypeId, "Unmarked" );
                ClearChannelMark( unmarkedRoom );
                var inUnmarkedRoom = fixture.AddPerson( "InUnmarkedRoom" );
                fixture.AddMember( unmarkedRoom, inUnmarkedRoom );

                var archivedMember = fixture.AddPerson( "ArchivedMember" );
                fixture.AddMember( unmarkedRoom, archivedMember, m => m.IsArchived = true );

                // A group chat is off for, never marked.
                var offRoom = fixture.AddChannel( fixture.SharedGroupTypeId, "Off", g => g.IsChatEnabledOverride = false );
                ClearChannelMark( offRoom );
                var inOffRoom = fixture.AddPerson( "InOffRoom" );
                fixture.AddMember( offRoom, inOffRoom );

                // A group that was a channel once and has chat turned off since keeps its mark. Its
                // people keep their names in chat, but nobody finds them through it.
                var stampedOffRoom = fixture.AddChannel( fixture.SharedGroupTypeId, "StampedOff", g => g.IsChatEnabledOverride = false );
                SetChannelMark( stampedOffRoom );
                var inStampedOffRoom = fixture.AddPerson( "InStampedOffRoom" );
                fixture.AddMember( stampedOffRoom, inStampedOffRoom );

                var nobody = fixture.AddPerson( "Nobody" );

                var people = new[] { marked, administrator, inactiveAdministrator, banned, inUnmarkedRoom, archivedMember, inOffRoom, inStampedOffRoom, nobody };
                var expected = new Dictionary<int, bool>
                {
                    [marked] = true,
                    [administrator] = true,
                    [inactiveAdministrator] = false,
                    [banned] = true,
                    [inUnmarkedRoom] = true,
                    [archivedMember] = false,
                    [inOffRoom] = false,
                    [inStampedOffRoom] = false,
                    [nobody] = false
                };

                // Asked before the projection runs, since a run marks the groups that are channels.
                Dictionary<int, bool> answered;
                using ( var rockContext = new RockContext() )
                {
                    answered = people.ToDictionary( id => id, id => ChatDoorHelper.IsEnrolledInChat( id, rockContext ) );
                }

                var payload = fixture.Project();

                foreach ( var id in people )
                {
                    var row = payload.Row( "aliases", "person_alias_guid", scene.Alias( id ) );
                    var projected = row != null && ( bool ) payload.Value( "aliases", row, "is_open_dm_allowed" );
                    Assert.AreEqual( expected[id], answered[id], $"the door on {scene.Name( id )}" );
                    Assert.AreEqual( projected, answered[id], $"the door and the projection on {scene.Name( id )}" );
                }

                Assert.IsNotNull( payload.Row( "aliases", "person_alias_guid", scene.Alias( inStampedOffRoom ) ), "their name stays on what they wrote" );
            }
        }

        #endregion Who chat has seen

        #region Helpers

        /// <summary>
        /// The door's answer, with Rock's own person page behind View Profile unless a case names
        /// an address.
        /// </summary>
        private static ChatProfileDetailsBag Details( ChatDoorScene scene, int viewerId, Guid personAliasGuid, Func<IDictionary<string, object>> mergeFields = null, string viewProfileAddress = null )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var viewer = new PersonService( rockContext ).Get( viewerId );
                scene.Configuration.ViewProfileAddress = viewProfileAddress;

                return ChatDoorHelper.GetProfileDetailsAsync( viewer, personAliasGuid, scene.Configuration, mergeFields ?? ( () => LavaHelper.GetCommonMergeFields( null, viewer ) ), rockContext ).GetAwaiter().GetResult();
            }
        }

        /// <summary>
        /// Puts a person in Rock's administrators, a role every page lets view, so the person
        /// profile page does too.
        /// </summary>
        private static void MakeRockAdministrator( ChatDoorScene scene, int personId )
        {
            scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid(), personId );
        }

        /// <summary>
        /// Rock's own link to a person on its person profile page, by their key, as Rock's lists
        /// build it. Outside a web request no route is registered, so it reads "/?PersonId=key"
        /// here and "/Person/key" on a site.
        /// </summary>
        private static string ProfileUrlOf( int personId )
        {
            return new PageReference( Rock.SystemGuid.Page.PERSON_PROFILE_PERSON_PAGES, new Dictionary<string, string> { ["PersonId"] = IdHasher.Instance.GetHash( personId ) } ).BuildUrl();
        }

        private static void AssertNothingShown( ChatProfileDetailsBag details, string because = null )
        {
            Assert.IsFalse( details.IsShown, because );
            Assert.IsNull( details.Email, because );
            Assert.IsNull( details.MobilePhone, because );
            Assert.IsNull( details.MobilePhoneUri, because );
            Assert.IsNull( details.LavaHtml, because );
            Assert.IsNull( details.PersonProfileUrl, because );
        }

        /// <summary>
        /// A chat person with an email and a listed mobile phone.
        /// </summary>
        internal static int AddReachablePerson( ChatDoorScene scene, string lastName )
        {
            var personId = scene.AddChatPerson( lastName );
            GiveContactDetails( personId );
            return personId;
        }

        private static void GiveContactDetails( int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                var lastName = new PersonService( rockContext ).Get( personId ).LastName.ToLowerInvariant();
                SetEmail( personId, lastName + "@example.org", isActive: true, EmailPreference.EmailAllowed );
            }

            AddPhone( personId, Rock.SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE, "6025550142", isUnlisted: false );
        }

        private static void SetEmail( int personId, string email, bool isActive, EmailPreference preference )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [Person] SET [Email] = @p1, [IsEmailActive] = @p2, [EmailPreference] = @p3 WHERE [Id] = @p0", personId, email, isActive, ( int ) preference );
            }
        }

        private static void SetProfilePublic( int personId, bool? isPublic )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [Person] SET [IsChatProfilePublic] = @p1 WHERE [Id] = @p0", personId, ( object ) isPublic ?? DBNull.Value );
            }
        }

        private static void AddPhone( int personId, string typeGuid, string number, bool isUnlisted )
        {
            using ( var rockContext = new RockContext() )
            {
                new PhoneNumberService( rockContext ).Add( new PhoneNumber
                {
                    PersonId = personId,
                    NumberTypeValueId = DefinedValueCache.GetId( typeGuid.AsGuid() ),
                    CountryCode = "1",
                    Number = number,
                    IsUnlisted = isUnlisted
                } );
                rockContext.SaveChanges();
            }
        }

        private static void SetChannelMark( Guid groupGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [Group] SET [ChatChannelFirstEnabledDateTime] = @p1 WHERE [Guid] = @p0", groupGuid, RockDateTime.Now.AddDays( -30 ) );
            }
        }

        private static void ClearChannelMark( Guid groupGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [Group] SET [ChatChannelFirstEnabledDateTime] = NULL WHERE [Guid] = @p0", groupGuid );
            }
        }

        #endregion Helpers
    }
}
