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
using System.Net;
using System.Net.Http;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Dispatcher;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Blocks.Communication.Chat;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Mobile;
using Rock.Model;
using Rock.Net;
using Rock.Rest.Filters;
using Rock.Rest.Utility;
using Rock.Rest.v2;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.ViewModels.Controls;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Session
{
    /// <summary>
    /// The mobile app's chat routes, called by their addresses with the app's own headers and JSON,
    /// so the address, the guard, the body, the rules behind them and the answer's shape are all the
    /// ones the app meets. What each rule decides is tested where the rule lives.
    /// </summary>
    [TestClass]
    public class ChatMobileRouteTests : DatabaseTestsBase
    {
        [TestMethod]
        public void TheAppStartsADirectMessage()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var closed = scene.AddChatPerson( "Closed", isOpenDmAllowed: false );

                var refused = app.Post( ada, "direct-message", new { CallerPersonAliasGuid = scene.Alias( ada ), PersonAliasGuids = new[] { scene.Alias( closed ) } } );
                Assert.AreEqual( "door.target_not_eligible", ( string ) refused["code"] );
                Assert.AreEqual( scene.Alias( closed ), ( Guid? ) refused["personAliasGuid"], "the app is told who it is about" );
                Assert.IsNotNull( ( string ) refused["message"] );

                Assert.AreEqual( "door.bad_request", ( string ) app.Post( ada, "direct-message", new { CallerPersonAliasGuid = scene.Alias( ada ) } )["code"], "nobody named" );

                var started = app.Post( ada, "direct-message", new { CallerPersonAliasGuid = scene.Alias( ada ), PersonAliasGuids = new[] { scene.Alias( bo ) } } );
                Assert.AreEqual( "ok", ( string ) started["code"], ( string ) started["message"] );
                Assert.AreEqual( false, ( bool? ) started["isPending"], "the stand-in answered the push at once" );
                CollectionAssert.AreEquivalent( new[] { ada, bo }, scene.ActiveMembers( ( Guid ) started["channelGuid"] ) );

                Assert.AreEqual( ( Guid ) started["channelGuid"], scene.Start( ada, scene.Alias( bo ) ).ChannelGuid, "the web reopens the same conversation" );
            }
        }

        [TestMethod]
        public void TheAppJoinsAndLeavesAChannel()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                // The fixture's type pins every room, so this one is made neither public nor pinned.
                var hidden = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Private room", g =>
                {
                    g.IsChatChannelPublicOverride = false;
                    g.IsChatChannelAlwaysShownOverride = false;
                } );

                Assert.AreEqual( "door.not_found", ( string ) app.Post( ada, "join", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = hidden } )["code"], "a room Ada may not know of" );
                Assert.AreEqual( "door.not_found", ( string ) app.Post( ada, "join", new { CallerPersonAliasGuid = scene.Alias( ada ) } )["code"], "no channel named" );

                var joined = app.Post( ada, "join", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = room } );
                Assert.AreEqual( "ok", ( string ) joined["code"], ( string ) joined["message"] );
                Assert.AreEqual( false, ( bool? ) joined["isPending"], "the stand-in answered the push at once" );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );

                var left = app.Post( ada, "leave", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = room } );
                Assert.AreEqual( "ok", ( string ) left["code"], ( string ) left["message"] );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada );

                Assert.AreEqual( "door.not_member", ( string ) app.Post( ada, "leave", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = room } )["code"] );
            }
        }

        [TestMethod]
        public void TheAppReadsOnlyTheContactDetailsThePersonShows()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = ChatProfileDoorTests.AddReachablePerson( scene, "Bo" );
                scene.Configuration.ProfileCardLavaTemplate = "<p>Web only</p>";
                scene.Fixture.StoreConfiguration( scene.Configuration );
                var body = new { CallerPersonAliasGuid = scene.Alias( ada ), PersonAliasGuid = scene.Alias( bo ) };

                var shown = app.Post( ada, "profile-details", body );
                Assert.AreEqual( "ok", ( string ) shown["code"] );
                Assert.AreEqual( true, ( bool? ) shown["isShown"] );
                Assert.AreEqual( "bo@example.org", ( string ) shown["email"] );
                StringAssert.Contains( ( string ) shown["mobilePhone"], "555-0142" );
                Assert.AreEqual( "tel:+16025550142", ( string ) shown["mobilePhoneUri"] );
                Assert.IsNull( shown["lavaHtml"] );
                Assert.IsNull( ( string ) shown["personProfileUrl"], "Rock's own person page is for staff" );

                Assert.AreEqual( "ok", scene.SaveSetting( bo, "profile_details", false ).Code );
                var hidden = app.Post( ada, "profile-details", body );
                Assert.AreEqual( false, ( bool? ) hidden["isShown"] );
                Assert.IsNull( ( string ) hidden["email"] );
                Assert.IsNull( ( string ) hidden["mobilePhone"] );
                Assert.IsNull( ( string ) hidden["mobilePhoneUri"] );
                var unknown = app.Post( ada, "profile-details", new { body.CallerPersonAliasGuid, PersonAliasGuid = Guid.NewGuid() } );
                Assert.IsTrue( JToken.DeepEquals( hidden, unknown ) );

                Assert.AreEqual( false, ( bool? ) hidden["isCheckFailed"] );
                scene.Platform.IsShowsDetailsFailing = true;
                Assert.AreEqual( true, ( bool? ) app.Post( ada, "profile-details", body )["isCheckFailed"], "the app can say that it could not tell" );
                scene.Platform.IsShowsDetailsFailing = false;

                scene.Configuration.ViewProfileAddress = "https://example.org/p/{PersonId}";
                scene.Fixture.StoreConfiguration( scene.Configuration );
                var elsewhere = app.Post( ada, "profile-details", body );
                Assert.AreEqual( false, ( bool? ) elsewhere["isShown"] );
                Assert.AreEqual( $"https://example.org/p/{bo}", ( string ) elsewhere["personProfileUrl"], "the church's own address, though Bo hides their details" );
            }
        }

        [TestMethod]
        public void TheAppReadsAndSavesThePersonsOwnSettings()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                var caller = scene.Alias( ada );

                // It has nothing to do with the settings, so it neither stops a save nor is changed by one.
                var email = GiveInvalidEmail( ada );

                void Stand( JObject answer, bool isShowing, bool isOpen )
                {
                    Assert.AreEqual( "ok", ( string ) answer["code"], ( string ) answer["message"] );
                    Assert.AreEqual( isShowing, ( bool? ) answer["isShowingProfileDetails"] );
                    Assert.AreEqual( isOpen, ( bool? ) answer["isOpenDirectMessageAllowed"] );
                }

                Stand( app.Post( ada, "person-settings", new { CallerPersonAliasGuid = caller } ), true, false );
                Assert.IsNull( scene.Person( ada ).IsChatProfilePublic, "reading the church's default chooses nothing" );

                scene.WaitForPushes();
                var opened = app.Post( ada, "person-settings", new { CallerPersonAliasGuid = caller, Setting = "open_dm", Value = true } );
                Stand( opened, true, true );
                Assert.AreEqual( false, ( bool? ) opened["isPending"], "the stand-in answered the push at once" );
                Assert.IsTrue( scene.WaitForPushes().SelectMany( p => p.Aliases ).Any( r => ( Guid ) r[0] == caller && ( bool ) r[8] ), "chat was told" );
                Assert.IsNull( scene.Person( ada ).IsChatProfilePublic, "the setting not named still follows the church" );

                Stand( app.Post( ada, "person-settings", new { CallerPersonAliasGuid = caller, Setting = "profile_details", Value = false } ), false, true );
                Stand( app.Post( ada, "person-settings", new { CallerPersonAliasGuid = caller } ), false, true );

                scene.WaitForPushes();
                scene.Platform.PushDelay = TimeSpan.FromSeconds( 4 );
                var late = app.Post( ada, "person-settings", new { CallerPersonAliasGuid = caller, Setting = "open_dm", Value = false } );
                Stand( late, false, false );
                Assert.AreEqual( true, ( bool? ) late["isPending"], "Rock saved it, and chat had not taken it yet" );
                Assert.AreEqual( email, scene.Person( ada ).Email );

                Assert.IsNull( scene.Person( bo ).IsChatProfilePublic );
                Assert.IsNull( scene.Person( bo ).IsChatOpenDirectMessageAllowed );

                // Bo never chose, so follows the church when it changes its mind. An import may leave a
                // record type empty until Rock next saves the person, and chat lets them in all the same.
                using ( var rockContext = new RockContext() )
                {
                    rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [RecordTypeValueId] = NULL WHERE [Id] = @p0", bo );
                    ChatPlatformConfigurationService.Change( rockContext, stored =>
                    {
                        stored.AreChatProfilesVisible = false;
                        stored.IsOpenDirectMessagingAllowed = true;
                    } );
                }

                Stand( app.Post( bo, "person-settings", new { CallerPersonAliasGuid = scene.Alias( bo ) } ), false, true );
            }
        }

        [TestMethod]
        public void TheAppIsToldWhyASettingIsNotThePersonsToChange()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                scene.SetAge( ada, 40 );
                var child = scene.AddChatPerson( "Child" );
                scene.SetAge( child, 12 );

                void Refused( int person, string setting, bool? value, string code )
                {
                    var answer = app.Post( person, "person-settings", new { CallerPersonAliasGuid = scene.Alias( person ), Setting = setting, Value = value } );
                    Assert.AreEqual( code, ( string ) answer["code"] );
                    Assert.IsFalse( ( ( string ) answer["message"] ).IsNullOrWhiteSpace(), "a sentence to show" );
                    Assert.IsNull( ( bool? ) answer["isShowingProfileDetails"] );
                    Assert.IsNull( ( bool? ) answer["isOpenDirectMessageAllowed"] );
                    Assert.IsNull( scene.Person( person ).IsChatProfilePublic );
                    Assert.IsNull( scene.Person( person ).IsChatOpenDirectMessageAllowed );
                }

                Refused( ada, "is_favorite", true, "door.bad_request" );
                Refused( ada, "open_dm", null, "door.bad_request" );
                Refused( ada, null, true, "door.bad_request" );

                foreach ( var (setting, value) in new (string, bool?)[] { (null, null), ("open_dm", true), ("profile_details", true) } )
                {
                    Refused( child, setting, value, "age_restricted" );
                }

                // A church's own workflow may stop the save, which the web's page is told in the same words.
                scene.Fixture.StopSaves<Person>( "Id", ada );
                Refused( ada, "open_dm", true, "door.not_allowed" );

                using ( var rockContext = new RockContext() )
                {
                    ChatPlatformConfigurationService.Change( rockContext, stored => stored.IsWanted = stored.IsDoorOpen = false );
                }

                Refused( ada, null, null, "chat_off" );
                Refused( ada, "open_dm", true, "chat_off" );
            }
        }

        [TestMethod]
        public void TheAppGivesTheBirthdateChatAskedForAndChatOpens()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var app = new MobileApp() )
            {
                var ada = scene.Fixture.AddPerson( "Ada" );
                var birthdate = RockDateTime.Today.AddYears( -40 );

                // The first call comes from somebody with no chat session, who is not in chat yet.
                Assert.AreEqual( "age_verification_required", ( string ) app.Post( ada, "session", new { CallerPersonAliasGuid = scene.Alias( ada ) } )["session"]["gate"] );

                var saved = GiveBirthdate( app, scene, ada, birthdate );
                Assert.AreEqual( "ok", ( string ) saved["code"], ( string ) saved["message"] );
                Assert.AreEqual( birthdate, scene.Person( ada ).BirthDate );
                Assert.AreEqual( "ok", ( string ) app.Post( ada, "session", new { CallerPersonAliasGuid = scene.Alias( ada ) } )["session"]["gate"] );

                using ( var rockContext = new RockContext() )
                {
                    var change = new HistoryService( rockContext ).Queryable().Single( h => h.EntityId == ada && h.ValueName == "Birth Date" );
                    Assert.AreEqual( scene.Alias( ada ), change.CreatedByPersonAlias.Guid, "their profile's history says that they gave it themselves" );
                }

                // Bob signs in on Ada's phone while her request waits.
                var bob = scene.Fixture.AddPerson( "Bob" );
                Assert.AreEqual( "person_changed", ( string ) app.Post( bob, "birthdate", new { CallerPersonAliasGuid = scene.Alias( ada ), Birthdate = "1980-04-12" } )["code"] );
                Assert.IsNull( scene.Person( bob ).BirthDate, "he was asked too, and hers is not his" );

                // The phone asks again when the first answer was lost, and may not use that to change it.
                foreach ( var again in new[] { birthdate, birthdate.AddYears( 5 ) } )
                {
                    Assert.AreEqual( "ok", ( string ) GiveBirthdate( app, scene, ada, again )["code"], "chat is open, whatever they give now" );
                    Assert.AreEqual( birthdate, scene.Person( ada ).BirthDate, "Rock had one, and it stands" );
                }
            }
        }

        /// <summary>
        /// An old import may have left an email Rock would not take today. It has nothing to do with
        /// the date, so it neither stops the save nor is changed by it.
        /// </summary>
        [TestMethod]
        [DataRow( true, DisplayName = "On the web" )]
        [DataRow( false, DisplayName = "In the app" )]
        public void SomebodyWithAnInvalidEmailGivesTheirBirthdateAndChatOpens( bool isWeb )
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var app = new MobileApp() )
            {
                var ada = scene.Fixture.AddPerson( "Ada" );
                var email = GiveInvalidEmail( ada );
                var birthdate = RockDateTime.Today.AddYears( -40 );

                if ( isWeb )
                {
                    using ( ChatSyncProjectionFixture.InsideRequest() )
                    using ( var rockContext = new RockContext() )
                    {
                        var block = new ChatShell
                        {
                            RockContext = rockContext,
                            RequestContext = ChatSyncProjectionFixture.RequestFor( new PersonService( rockContext ).Get( ada ), new TrackingResponseContext() )
                        };
                        var date = new DatePartsPickerValueBag { Year = birthdate.Year, Month = birthdate.Month, Day = birthdate.Day };
                        var saved = ( ChatBirthdateResultBag ) block.SaveBirthdate( date, scene.Alias( ada ) ).Content;

                        Assert.AreEqual( "saved", saved.Code );
                        Assert.AreEqual( "ok", saved.Session.Gate );
                    }
                }
                else
                {
                    var saved = GiveBirthdate( app, scene, ada, birthdate );
                    Assert.AreEqual( "ok", ( string ) saved["code"], ( string ) saved["message"] );
                }

                Assert.AreEqual( birthdate, scene.Person( ada ).BirthDate );
                Assert.AreEqual( email, scene.Person( ada ).Email );

                using ( var rockContext = new RockContext() )
                {
                    Assert.AreEqual( 1, new HistoryService( rockContext ).Queryable().Count( h => h.EntityId == ada && h.ValueName == "Birth Date" ), "it is an ordinary save, so the profile's history has it" );
                }
            }
        }

        [TestMethod]
        public void SomebodyTooYoungCannotTryAnotherBirthdateFromTheApp()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var app = new MobileApp() )
            {
                var child = scene.Fixture.AddPerson( "Child" );
                var birthdate = RockDateTime.Today.AddYears( -13 ).AddDays( 1 );

                foreach ( var given in new[] { birthdate, RockDateTime.Today.AddYears( -13 ), RockDateTime.Today.AddYears( -40 ) } )
                {
                    var refused = GiveBirthdate( app, scene, child, given );
                    Assert.AreEqual( "age_restricted", ( string ) refused["code"] );
                    Assert.AreEqual( "Chat is not available at your age.", ( string ) refused["message"] );
                    Assert.AreEqual( birthdate, scene.Person( child ).BirthDate, "the first one stands" );
                }

                CollectionAssert.DoesNotContain( scene.ActiveMembers( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid() ), child );
            }
        }

        [TestMethod]
        public void TheAppIsToldWhyABirthdateWasNotTaken()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var app = new MobileApp() )
            {
                var ada = scene.Fixture.AddPerson( "Ada" );
                var year = RockDateTime.Now.Year - 40;

                void Refused( int person, object birthdate, string code )
                {
                    var answer = app.Post( person, "birthdate", new { CallerPersonAliasGuid = scene.Alias( person ), Birthdate = birthdate } );
                    Assert.AreEqual( code, ( string ) answer["code"], "given " + birthdate );
                    Assert.IsFalse( ( ( string ) answer["message"] ).IsNullOrWhiteSpace(), "a sentence to show" );
                    Assert.AreEqual( code == "invalid_date", ( ( string ) answer["message"] ).Contains( "is after today, or is too long ago" ) );
                    Assert.IsFalse( answer.ToString().Contains( year.ToString() ), "the answer repeats the date: " + answer );
                    Assert.IsNull( scene.Person( person ).BirthYear );
                }

                foreach ( var bad in new object[] { null, "", "soon", $"{year}-02-30", $"{year}-13-01", $"{year}-4-12", $"{year}-04-12T00:00:00", $"04/12/{year}", "0001-04-12", "1700-04-12", "1899-12-31", year, RockDateTime.Today.AddDays( 1 ).ToString( "yyyy-MM-dd" ) } )
                {
                    Refused( ada, bad, "invalid_date" );
                }

                // Rock often holds a birthday whose year nobody gave. Only a date that agrees completes it.
                var partly = scene.Fixture.AddPerson( "Partly" );
                using ( var rockContext = new RockContext() )
                {
                    var person = new PersonService( rockContext ).Get( partly );
                    person.BirthMonth = 4;
                    person.BirthDay = 12;
                    rockContext.SaveChanges();
                }

                Refused( partly, $"{year}-05-12", "birthdate_recorded" );
                Assert.AreEqual( "ok", ( string ) GiveBirthdate( app, scene, partly, new DateTime( year, 4, 12 ) )["code"] );
                Assert.AreEqual( new DateTime( year, 4, 12 ), scene.Person( partly ).BirthDate );

                var banned = scene.Fixture.AddPerson( "Banned" );
                scene.AddToBanList( banned );
                Refused( banned, $"{year}-04-12", "banned" );

                var barred = scene.Fixture.AddPerson( "Barred" );
                scene.Fixture.BarFromChatPage( barred );
                Refused( barred, $"{year}-04-12", "no_page_access" );

                // A church's own workflow may stop the save, and then nobody may be told that chat is open.
                scene.Fixture.StopSaves<Person>( "Id", ada );
                Refused( ada, $"{year}-04-12", "door.not_allowed" );

                using ( var rockContext = new RockContext() )
                {
                    ChatPlatformConfigurationService.Change( rockContext, stored => stored.IsWanted = stored.IsDoorOpen = false );
                }

                Refused( ada, $"{year}-04-12", "chat_off" );
            }
        }

        /// <summary>
        /// Something of the church's own may correct the date as it is saved. Another date than the
        /// given one is then stored, and it lets the person in as any other does.
        /// </summary>
        [TestMethod]
        public void ABirthdateTheChurchCorrectsAsItIsSavedOpensChat()
        {
            using ( var scene = new ChatDoorScene( minimumAge: 13 ) )
            using ( var app = new MobileApp() )
            using ( var rockContext = new RockContext() )
            {
                var ada = scene.Fixture.AddPerson( "Ada" );
                rockContext.Database.ExecuteSqlCommand( "CREATE TRIGGER [ChatTestCorrectsBirthdate] ON [Person] AFTER UPDATE AS BEGIN SET NOCOUNT ON; "
                    + "UPDATE [Person] SET [BirthDay] = 2, [BirthDate] = DATEFROMPARTS( [BirthYear], [BirthMonth], 2 ) WHERE [Id] = " + ada + " AND [BirthDay] = 1; END" );

                try
                {
                    var answer = GiveBirthdate( app, scene, ada, new DateTime( 1980, 1, 1 ) );
                    Assert.AreEqual( new DateTime( 1980, 1, 2 ), scene.Person( ada ).BirthDate );
                    Assert.AreEqual( "ok", ( string ) answer["code"], ( string ) answer["message"] );
                }
                finally
                {
                    rockContext.Database.ExecuteSqlCommand( "DROP TRIGGER [ChatTestCorrectsBirthdate]" );
                }
            }
        }

        [TestMethod]
        public void AChurchWithNoMinimumAgeTakesNoBirthdateFromTheApp()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.Fixture.AddPerson( "Ada" );

                Assert.AreEqual( "ok", ( string ) GiveBirthdate( app, scene, ada, RockDateTime.Today.AddYears( -40 ) )["code"] );
                Assert.IsNull( scene.Person( ada ).BirthDate, "chat did not ask, so nothing is written" );
            }
        }

        [TestMethod]
        public void TheAppReadsRightsAddsPeopleAndNamesAGroupConversation()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var di = scene.AddChatPerson( "Di", isOpenDmAllowed: true );
                var group = scene.Start( ada, scene.Alias( bo ), scene.Alias( cy ) ).ChannelGuid.Value;
                var body = new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = group };

                var rights = app.Post( ada, "member-rights", body );
                Assert.AreEqual( "ok", ( string ) rights["code"] );
                Assert.AreEqual( true, ( bool? ) rights["canManageMembers"] );
                Assert.AreEqual( true, ( bool? ) rights["canRename"] );

                var added = app.Post( ada, "add-members", new { body.CallerPersonAliasGuid, body.ChannelGuid, PersonAliasGuids = new[] { scene.Alias( di ) } } );
                Assert.AreEqual( "ok", ( string ) added["code"], ( string ) added["message"] );
                Assert.AreEqual( false, ( bool? ) added["isPending"] );
                CollectionAssert.Contains( scene.ActiveMembers( group ), di );

                var renamed = app.Post( ada, "rename-conversation", new { body.CallerPersonAliasGuid, body.ChannelGuid, Name = "  Trip  " } );
                Assert.AreEqual( "ok", ( string ) renamed["code"], ( string ) renamed["message"] );
                Assert.AreEqual( "Trip", scene.Group( group ).Name );
            }
        }

        [TestMethod]
        public void TheAppAsksWhoLeadsNextBeforeRemovingTheLastLeader()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var admin = scene.AddChatPerson( "Admin" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo" );
                scene.MakeChatAdministrator( admin );
                var leader = scene.Fixture.AddRole( scene.Fixture.SharedGroupTypeId, "Pastor", isLeader: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                scene.Fixture.AddMember( room, ada, m => m.GroupRoleId = leader );
                scene.Fixture.AddMember( room, bo );
                var body = new { CallerPersonAliasGuid = scene.Alias( admin ), ChannelGuid = room };

                var member = app.Post( bo, "member-rights", new { CallerPersonAliasGuid = scene.Alias( bo ), ChannelGuid = room } );
                Assert.IsNull( ( Guid? ) member["lastLeaderPersonAliasGuid"] );
                var rights = app.Post( admin, "member-rights", body );
                Assert.AreEqual( scene.Alias( ada ), ( Guid? ) rights["lastLeaderPersonAliasGuid"] );
                Assert.AreEqual( false, ( bool? ) rights["canRename"] );
                Assert.AreEqual( "door.not_allowed", ( string ) app.Post( admin, "rename-conversation", new { body.CallerPersonAliasGuid, body.ChannelGuid, Name = "Mine" } )["code"] );

                var refused = app.Post( admin, "remove-member", new { body.CallerPersonAliasGuid, body.ChannelGuid, PersonAliasGuid = scene.Alias( ada ) } );
                Assert.AreEqual( "door.bad_request", ( string ) refused["code"] );
                StringAssert.Contains( ( string ) refused["message"], "Choose who leads" );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );

                var removed = app.Post( admin, "remove-member", new { body.CallerPersonAliasGuid, body.ChannelGuid, PersonAliasGuid = scene.Alias( ada ), ReplacementPersonAliasGuid = scene.Alias( bo ) } );
                Assert.AreEqual( "ok", ( string ) removed["code"], ( string ) removed["message"] );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada );
                Assert.AreEqual( leader, scene.Memberships( room, bo ).Single().GroupRoleId );
            }
        }

        [TestMethod]
        public void SomebodyWhoseAccessWasWithdrawnIsRefusedOnEveryRoute()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var barred = scene.AddChatPerson( "Barred" );
                var banned = scene.AddChatPerson( "Banned" );
                var open = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                var theirs = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Their room" );
                scene.Fixture.AddMember( theirs, barred );
                scene.Fixture.AddMember( theirs, banned );

                scene.Fixture.BarFromChatPage( barred );
                scene.AddToBanList( banned );

                foreach ( var (person, gate) in new[] { (barred, "no_page_access"), (banned, "banned") } )
                {
                    Assert.AreEqual( gate, ( string ) app.Post( person, "direct-message", new { CallerPersonAliasGuid = scene.Alias( person ), PersonAliasGuids = new[] { scene.Alias( bo ) } } )["code"], "starting a direct message" );
                    Assert.AreEqual( gate, ( string ) app.Post( person, "join", new { CallerPersonAliasGuid = scene.Alias( person ), ChannelGuid = open } )["code"], "joining" );
                    Assert.AreEqual( gate, ( string ) app.Post( person, "leave", new { CallerPersonAliasGuid = scene.Alias( person ), ChannelGuid = theirs } )["code"], "leaving" );

                    var body = new { CallerPersonAliasGuid = scene.Alias( person ), ChannelGuid = theirs };
                    Assert.AreEqual( gate, ( string ) app.Post( person, "add-members", new { body.CallerPersonAliasGuid, body.ChannelGuid, PersonAliasGuids = new[] { scene.Alias( bo ) } } )["code"] );
                    Assert.AreEqual( gate, ( string ) app.Post( person, "remove-member", new { body.CallerPersonAliasGuid, body.ChannelGuid, PersonAliasGuid = scene.Alias( bo ) } )["code"] );
                    Assert.AreEqual( gate, ( string ) app.Post( person, "rename-conversation", new { body.CallerPersonAliasGuid, body.ChannelGuid, Name = "Mine" } )["code"] );
                    Assert.AreEqual( false, ( bool? ) app.Post( person, "member-rights", body )["canManageMembers"] );
                    Assert.AreEqual( false, ( bool? ) app.Post( person, "profile-details", new { body.CallerPersonAliasGuid, PersonAliasGuid = scene.Alias( bo ) } )["isShown"] );
                    Assert.AreEqual( gate, ( string ) app.Post( person, "person-settings", new { body.CallerPersonAliasGuid } )["code"], "reading their settings" );
                    Assert.AreEqual( gate, ( string ) app.Post( person, "person-settings", new { body.CallerPersonAliasGuid, Setting = "open_dm", Value = true } )["code"], "saving one" );
                    Assert.IsNull( scene.Person( person ).IsChatOpenDirectMessageAllowed );

                    Assert.AreEqual( 0, scene.DirectMessagesWithExactly( person, bo ).Count );
                    CollectionAssert.DoesNotContain( scene.ActiveMembers( open ), person );
                    CollectionAssert.Contains( scene.ActiveMembers( theirs ), person );
                }
            }
        }

        [TestMethod]
        public void ARequestThatIsNotTheAppsOwnChangesNothing()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var open = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                var hers = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Her room" );
                scene.Fixture.AddMember( hers, ada );

                var calls = new (string Route, object Body)[]
                {
                    ("direct-message", new { CallerPersonAliasGuid = scene.Alias( ada ), PersonAliasGuids = new[] { scene.Alias( bo ) } }),
                    ("join", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = open }),
                    ("profile-details", new { CallerPersonAliasGuid = scene.Alias( ada ), PersonAliasGuid = scene.Alias( bo ) }),
                    ("person-settings", new { CallerPersonAliasGuid = scene.Alias( ada ), Setting = "open_dm", Value = true }),
                    ("birthdate", new { CallerPersonAliasGuid = scene.Alias( ada ), Birthdate = "1980-04-12" }),
                    ("member-rights", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = hers }),
                    ("add-members", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = hers, PersonAliasGuids = new[] { scene.Alias( bo ) } }),
                    ("remove-member", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = hers, PersonAliasGuid = scene.Alias( bo ) }),
                    ("rename-conversation", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = hers, Name = "Mine" }),
                    ("leave", new { CallerPersonAliasGuid = scene.Alias( ada ), ChannelGuid = hers })
                };

                foreach ( var (route, body) in calls )
                {
                    Assert.AreEqual( HttpStatusCode.Forbidden, app.Send( ada, route, body, origin: "https://evil.example" ).StatusCode, route + " from a browser" );
                    Assert.AreEqual( HttpStatusCode.Forbidden, app.Send( ada, route, body, isFromApp: false ).StatusCode, route + " without the app's headers" );
                    Assert.AreEqual( HttpStatusCode.Unauthorized, app.Send( null, route, body ).StatusCode, route + " with nobody signed in" );
                }

                Assert.AreEqual( 0, scene.DirectMessagesWithExactly( ada, bo ).Count );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( open ), ada );
                CollectionAssert.Contains( scene.ActiveMembers( hers ), ada );
                Assert.IsNull( scene.Person( ada ).IsChatOpenDirectMessageAllowed );
            }
        }

        [TestMethod]
        public void ARequestMeantForSomebodyElseChangesNothing()
        {
            // Ann's app waits with a request while she signs out and Bob signs in on the same phone:
            // it goes out with Bob's sign-in, and names Ann.
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ann = scene.AddChatPerson( "Ann" );
                var bob = scene.AddChatPerson( "Bob" );
                var banned = scene.AddChatPerson( "Banned" );
                var cy = scene.AddChatPerson( "Cy", isOpenDmAllowed: true );
                var di = scene.AddChatPerson( "Di", isOpenDmAllowed: true );
                var open = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                var theirs = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Their room" );
                scene.Fixture.AddMember( theirs, bob );
                scene.Fixture.AddMember( theirs, banned );
                scene.AddToBanList( banned );
                Assert.AreEqual( "ok", scene.Start( bob, scene.Alias( di ) ).Code, "Bob and Di have a conversation, which a start would ask chat about" );

                var pushes = scene.WaitForPushes().Count;
                var finds = scene.Platform.FindCalls.Count;
                var posts = scene.Platform.Posts;
                var answers = new List<string>();

                (string Route, Dictionary<string, object> Body)[] Calls() => new[]
                {
                    ("join", new Dictionary<string, object> { ["ChannelGuid"] = open }),
                    ("direct-message", new Dictionary<string, object> { ["PersonAliasGuids"] = new[] { scene.Alias( cy ) } }),
                    ("direct-message", new Dictionary<string, object> { ["PersonAliasGuids"] = new[] { scene.Alias( di ) } }),
                    ("profile-details", new Dictionary<string, object> { ["PersonAliasGuid"] = scene.Alias( cy ) }),
                    ("person-settings", new Dictionary<string, object>()),
                    ("person-settings", new Dictionary<string, object> { ["Setting"] = "open_dm", ["Value"] = true }),
                    ("birthdate", new Dictionary<string, object> { ["Birthdate"] = "1980-04-12" }),
                    ("member-rights", new Dictionary<string, object> { ["ChannelGuid"] = theirs }),
                    ("add-members", new Dictionary<string, object> { ["ChannelGuid"] = theirs, ["PersonAliasGuids"] = new[] { scene.Alias( cy ) } }),
                    ("remove-member", new Dictionary<string, object> { ["ChannelGuid"] = theirs, ["PersonAliasGuid"] = scene.Alias( banned ) }),
                    ("rename-conversation", new Dictionary<string, object> { ["ChannelGuid"] = theirs, ["Name"] = "Mine" }),
                    ("leave", new Dictionary<string, object> { ["ChannelGuid"] = theirs })
                };

                foreach ( var (meant, because) in new (object, string)[] { (scene.Alias( ann ), "Ann"), (null, "nobody"), (Guid.Empty, "an empty id"), (Guid.NewGuid(), "an id Rock does not know") } )
                {
                    foreach ( var signedIn in new[] { bob, banned } )
                    {
                        foreach ( var (route, body) in Calls() )
                        {
                            body["CallerPersonAliasGuid"] = meant;
                            var answer = app.Post( signedIn, route, body );
                            Assert.AreEqual( "person_changed", ( string ) answer["code"], route + " naming " + because + ", signed in as " + scene.Name( signedIn ) );
                            answers.Add( ( string ) answer["message"] );
                            var facts = answer.Properties().Where( p => p.Name != "code" && p.Name != "message" );
                            Assert.IsTrue( facts.All( p => p.Value.Type == JTokenType.Null || ( p.Value.Type == JTokenType.Boolean && !( bool ) p.Value ) ), "no facts or rights: " + answer );
                            Assert.IsFalse( answer.Properties().Any( p => p.Name.EndsWith( "Guid" ) && p.Value.Type != JTokenType.Null ), "no person or conversation is named: " + answer );
                        }
                    }
                }

                foreach ( var (route, body) in Calls() )
                {
                    Assert.AreEqual( "person_changed", ( string ) app.Post( bob, route, body )["code"], route + " with the field left out" );

                    body["CallerPersonAliasGuid"] = "not a guid";
                    Assert.AreEqual( HttpStatusCode.BadRequest, app.Send( bob, route, body ).StatusCode, route + " with an id that cannot be read" );
                }

                Assert.AreEqual( "Your chat session has ended. Open chat again to continue.", answers.Distinct().Single(), "the sentence is the same whoever is signed in or named" );

                foreach ( var person in new[] { ann, bob, banned } )
                {
                    Assert.AreEqual( 0, scene.DirectMessagesWithExactly( person, cy ).Count );
                    CollectionAssert.DoesNotContain( scene.ActiveMembers( open ), person );
                    Assert.IsNull( scene.Person( person ).IsChatOpenDirectMessageAllowed );
                }

                CollectionAssert.AreEquivalent( new[] { bob, banned }, scene.ActiveMembers( theirs ) );
                Assert.AreEqual( pushes, scene.WaitForPushes().Count, "nothing was sent to chat" );
                Assert.AreEqual( finds, scene.Platform.FindCalls.Count, "chat was asked nothing" );
                Assert.AreEqual( posts, scene.Platform.Posts, "no line was posted" );
            }
        }

        [TestMethod]
        [DataRow( "session" )]
        [DataRow( "token" )]
        public void OnlyTheIntendedPersonMayOpenOrRefreshChat( string route )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                // Open the original person's page first. This also initializes Rock's attributes
                // outside the simulated phone request, so they do not retain its temporary login.
                var ann = scene.AddChatPerson( "Ann" );
                var original = OpenOnTheWeb( ann ).Session;
                Assert.AreEqual( "ok", original.Gate );
                var bob = scene.Fixture.AddPerson( "Bob" );
                var banned = scene.Fixture.AddPerson( "Banned" );
                scene.AddToBanList( banned );

                string Gate( JObject answer ) => ( string ) ( route == "session" ? answer["session"]["gate"] : answer["gate"] );

                foreach ( var signedIn in new[] { bob, banned } )
                {
                    foreach ( var alias in new[] { original.PersonAliasGuid.Value, Guid.Empty, Guid.NewGuid() } )
                    {
                        var answer = app.Post( signedIn, route, new { CallerPersonAliasGuid = alias } );
                        Assert.AreEqual( "person_changed", Gate( answer ) );
                        Assert.IsNull( ( string ) answer["churchToken"] );
                        Assert.IsNull( ( string ) answer["session"]?["personAliasGuid"] );
                        Assert.IsTrue( answer["token"] == null || answer["token"].Type == JTokenType.Null );
                    }
                }

                CollectionAssert.DoesNotContain( scene.ActiveMembers( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid() ), bob );
                Assert.IsFalse( scene.Platform.HasTaken( scene.Alias( bob ) ) );
                Assert.AreEqual( HttpStatusCode.BadRequest, app.Send( bob, route, new { CallerPersonAliasGuid = "invalid" } ).StatusCode );
                Assert.AreEqual( "ok", Gate( app.Post( bob, route, new { CallerPersonAliasGuid = scene.Alias( bob ) } ) ) );
                Assert.AreEqual( "ok", Gate( app.Post( ann, route, new { } ) ), "earlier app" );
                Assert.AreEqual( "ok", Gate( app.Post( ann, route, string.Empty ) ), "earlier app with no body" );
            }
        }

        [TestMethod]
        [DataRow( "token" )]
        [DataRow( "join" )]
        [DataRow( "desktop" )]
        public void AnExpiredSignInIsNotAnotherPerson( string action )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var block = new ChatShell { RockContext = rockContext, RequestContext = new RockRequestContext() };
                var owner = Guid.NewGuid();

                if ( action == "desktop" )
                {
                    Assert.AreEqual( HttpStatusCode.Forbidden, block.EndMyDesktopSignIns( owner ).StatusCode );
                    return;
                }

                var gate = action == "token"
                    ? ( ( ChatChurchTokenBag ) block.MintChurchToken( owner ).Content ).Gate
                    : ( ( ChatMembershipResultBag ) block.JoinChannel( Guid.NewGuid(), owner ).GetAwaiter().GetResult().Content ).Code;
                Assert.AreEqual( "sign_in_required", gate, "person_changed reloads the page and loses the draft" );
            }
        }

        [TestMethod]
        public void AStaleChatPageCannotWriteAsTheNewPerson()
        {
            using ( var scene = new ChatDoorScene() )
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var ann = scene.AddChatPerson( "Ann" );
                var bob = scene.Fixture.AddPerson( "Bob" );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                var block = new ChatShell
                {
                    RockContext = rockContext,
                    RequestContext = ChatSyncProjectionFixture.RequestFor( new PersonService( rockContext ).Get( bob ), new TrackingResponseContext() )
                };
                var others = new List<Guid> { scene.Alias( ann ) };

                void Refused( Rock.Blocks.BlockActionResult action )
                {
                    Assert.AreEqual( "person_changed", ( string ) JObject.FromObject( action.Content )["Code"] );
                }

                foreach ( var owner in new Guid?[] { scene.Alias( ann ), Guid.Empty, null } )
                {
                    Refused( block.JoinChannel( room, owner ).GetAwaiter().GetResult() );
                    Refused( block.LeaveChannel( room, owner ).GetAwaiter().GetResult() );
                    Refused( block.StartDirectMessage( others, owner ).GetAwaiter().GetResult() );
                    Refused( block.AddMembers( room, others, owner ).GetAwaiter().GetResult() );
                    Refused( block.RemoveMember( room, others[0], null, owner ).GetAwaiter().GetResult() );
                    Refused( block.RenameConversation( room, "New name", owner ).GetAwaiter().GetResult() );
                    Refused( block.SavePersonSetting( "open_dm", true, owner ?? Guid.Empty ).GetAwaiter().GetResult() );
                    Refused( block.EnsurePerson( owner ).GetAwaiter().GetResult() );
                    Refused( block.EndMyDesktopSignIns( owner ) );
                    Refused( block.SaveBirthdate( null, owner ) );
                    Assert.AreEqual( "person_changed", ( ( ChatChurchTokenBag ) block.MintChurchToken( owner ).Content ).Gate );
                }

                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), bob );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid() ), bob );
                Assert.IsNull( scene.Person( bob ).IsChatOpenDirectMessageAllowed );
                Assert.IsFalse( scene.Platform.HasTaken( scene.Alias( bob ) ) );

                var joined = ( ChatMembershipResultBag ) block.JoinChannel( room, scene.Alias( bob ) ).GetAwaiter().GetResult().Content;
                Assert.AreEqual( "ok", joined.Code );
                CollectionAssert.Contains( scene.ActiveMembers( room ), bob );
            }
        }

        [TestMethod]
        public void AStaleChatPageIsNotToldWhatTheNewPersonMaySee()
        {
            using ( var scene = new ChatDoorScene() )
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var ann = scene.AddChatPerson( "Ann" );
                var bob = scene.AddChatPerson( "Bob" );
                var target = scene.Alias( scene.AddChatPerson( "Target" ) );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Team" );
                var manager = scene.AddManagerRole();
                scene.Fixture.AddMember( room, bob, m => m.GroupRoleId = manager );

                var block = new ChatShell
                {
                    BlockCache = BlockCache.Get( ChatBlock( rockContext ).Id ),
                    RockContext = rockContext,
                    RequestContext = ChatSyncProjectionFixture.RequestFor( new PersonService( rockContext ).Get( bob ), new TrackingResponseContext() )
                };

                bool MayManage( Guid? owner ) => ( ( ChatMemberRightsBag ) block.GetMemberRights( room, owner ).Content ).CanManageMembers;
                bool IsShown( Guid? owner ) => ( ( ChatProfileDetailsBag ) block.GetProfileDetails( target, owner ).GetAwaiter().GetResult().Content ).IsShown;

                foreach ( var owner in new Guid?[] { scene.Alias( ann ), Guid.Empty, null } )
                {
                    Assert.IsFalse( MayManage( owner ), "the new person's rights" );
                    Assert.IsFalse( IsShown( owner ), "a profile as the new person sees it" );
                }

                Assert.IsTrue( MayManage( scene.Alias( bob ) ) );
                Assert.IsTrue( IsShown( scene.Alias( bob ) ) );
            }
        }

        [TestMethod]
        public void AnAliasFromBeforeAMergeIsStillThePerson()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var former = scene.AddChatPerson( "Former" );
                var ada = scene.AddChatPerson( "Ada" );
                var bo = scene.AddChatPerson( "Bo", isOpenDmAllowed: true );
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Open room" );
                var known = OpenOnTheWeb( former ).Session.PersonAliasGuid.Value;

                Assert.AreEqual( "person_changed", ( string ) app.Post( ada, "join", new { CallerPersonAliasGuid = known, ChannelGuid = room } )["code"], "two people before the merge" );

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                {
                    rockContext.WrapTransaction( () =>
                    {
                        rockContext.Database.ExecuteSqlCommand( "EXEC dbo.spCrm_PersonMerge @p0, @p1", former, ada );
                        ChatPlatformSyncHelper.RecordPersonMerge( rockContext, ada );
                    } );
                }

                scene.WaitForPushes();
                Assert.AreEqual( "ok", ( string ) app.Post( ada, "session", new { CallerPersonAliasGuid = known } )["session"]["gate"] );
                Assert.AreEqual( "ok", ( string ) app.Post( ada, "token", new { CallerPersonAliasGuid = known } )["gate"] );
                Assert.AreNotEqual( known, scene.Alias( ada ), "the app holds an alias that is not the primary one" );

                Assert.AreEqual( "ok", ( string ) app.Post( ada, "join", new { CallerPersonAliasGuid = known, ChannelGuid = room } )["code"] );
                CollectionAssert.Contains( scene.ActiveMembers( room ), ada );

                Assert.AreEqual( "ok", ( string ) app.Post( ada, "leave", new { CallerPersonAliasGuid = known, ChannelGuid = room } )["code"] );
                CollectionAssert.DoesNotContain( scene.ActiveMembers( room ), ada );

                var started = app.Post( ada, "direct-message", new { CallerPersonAliasGuid = known, PersonAliasGuids = new[] { scene.Alias( bo ) } } );
                Assert.AreEqual( "ok", ( string ) started["code"], ( string ) started["message"] );
                Assert.AreEqual( ( Guid ) started["channelGuid"], scene.Start( ada, scene.Alias( bo ) ).ChannelGuid, "the web reopens the same conversation" );
            }
        }

        [TestMethod]
        [DataRow( "join", "{ \"ChannelGuid\": \"not a guid\" }" )]
        [DataRow( "leave", "{ \"ChannelGuid\": " )]
        [DataRow( "direct-message", "{ \"PersonAliasGuids\": [ \"not a guid\" ] }" )]
        [DataRow( "birthdate", "{ \"Birthdate\": { \"Year\": 1980 } }" )]
        public void ABodyThatCannotBeReadIsABadRequest( string route, string body )
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                Assert.AreEqual( HttpStatusCode.BadRequest, app.Send( scene.AddChatPerson( "Ada" ), route, body ).StatusCode );
            }
        }

        [TestMethod]
        public void TheSessionSaysWhatTheWebIsToldAboutFilteringByCampus()
        {
            using ( var scene = new ChatDoorScene() )
            using ( var app = new MobileApp() )
            {
                var ada = scene.AddChatPerson( "Ada" );

                foreach ( var isFiltered in new[] { true, false } )
                {
                    SetFilteredByCampus( isFiltered );

                    Assert.AreEqual( isFiltered, OpenOnTheWeb( ada ).AreSharedChannelsFilteredByCampus, "the web's chat block" );
                    Assert.AreEqual( isFiltered, ( bool? ) app.Post( ada, "session", new { } )["areSharedChannelsFilteredByCampus"], "the app" );
                }
            }
        }

        #region Support

        /// <summary>
        /// Leaves a person an email Rock would not take today, as an old import may have.
        /// </summary>
        /// <returns>The email.</returns>
        private static string GiveInvalidEmail( int personId )
        {
            const string email = "ada at example";

            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [Email] = @p0 WHERE [Id] = @p1", email, personId );
            }

            return email;
        }

        private static JObject GiveBirthdate( MobileApp app, ChatDoorScene scene, int personId, DateTime birthdate )
        {
            return app.Post( personId, "birthdate", new { CallerPersonAliasGuid = scene.Alias( personId ), Birthdate = birthdate.ToString( "yyyy-MM-dd" ) } );
        }

        /// <summary>
        /// Sets the setting on the chat block of the page chat ships, as staff do in its settings.
        /// </summary>
        private static void SetFilteredByCampus( bool isFiltered )
        {
            using ( var rockContext = new RockContext() )
            {
                var block = ChatBlock( rockContext );

                // Rock writes a block type's settings to the database the first time a page shows it.
                Rock.Attribute.Helper.UpdateAttributes( typeof( ChatShell ), EntityTypeCache.GetId<Block>(), "BlockTypeId", block.BlockTypeId.ToString(), rockContext );

                block.LoadAttributes( rockContext );
                block.SetAttributeValue( "FilterSharedChannelsByCampus", isFiltered.ToString() );
                block.SaveAttributeValue( "FilterSharedChannelsByCampus", rockContext );
                BlockCache.Clear();
            }
        }

        private static ChatShellInitializationBox OpenOnTheWeb( int personId )
        {
            using ( ChatSyncProjectionFixture.InsideRequest() )
            using ( var rockContext = new RockContext() )
            {
                var blockCache = BlockCache.Get( ChatBlock( rockContext ).Id );
                var block = new ChatShell
                {
                    RockContext = rockContext,
                    RequestContext = ChatSyncProjectionFixture.RequestFor( new PersonService( rockContext ).Get( personId ), new TrackingResponseContext() ),
                    BlockCache = blockCache,
                    PageCache = blockCache.Page
                };

                return ( ChatShellInitializationBox ) block.GetObsidianBlockInitialization();
            }
        }

        private static Block ChatBlock( RockContext rockContext )
        {
            var pageGuid = ChatAddress.ChatPageGuid.AsGuid();
            var blockTypeGuid = ChatDesktopSignInHelper.ChatBlockTypeGuid.AsGuid();

            return new BlockService( rockContext ).Queryable().Single( b => b.Page.Guid == pageGuid && b.BlockType.Guid == blockTypeGuid );
        }

        /// <summary>
        /// A church's mobile application, and the chat routes to call as it.
        /// </summary>
        private sealed class MobileApp : IHttpControllerTypeResolver, IDisposable
        {
            private const string Root = "https://church.example/api/v2/chat/mobile/";

            private readonly string _apiKey = Guid.NewGuid().ToString();

            private readonly HashSet<int> _callerIds = new HashSet<int>();

            private readonly HttpMessageInvoker _client;

            private readonly int _loginId;

            private readonly int _siteId;

            public MobileApp()
            {
                using ( var rockContext = new RockContext() )
                {
                    var login = new UserLogin { UserName = Guid.NewGuid().ToString(), ApiKey = _apiKey, IsConfirmed = true, EntityTypeId = EntityTypeCache.Get( Rock.SystemGuid.EntityType.AUTHENTICATION_DATABASE.AsGuid() ).Id };
                    new UserLoginService( rockContext ).Add( login );
                    rockContext.SaveChanges();
                    _loginId = login.Id;

                    var site = new Site
                    {
                        Name = "Chat routes test app",
                        SiteType = SiteType.Mobile,
                        IsActive = true,
                        AdditionalSettings = new AdditionalSiteSettings { ApiKeyId = login.Id }.ToJson()
                    };
                    new SiteService( rockContext ).Add( site );
                    rockContext.SaveChanges();
                    _siteId = site.Id;
                }

                var config = new HttpConfiguration { IncludeErrorDetailPolicy = IncludeErrorDetailPolicy.Always };
                config.Services.Replace( typeof( IHttpControllerTypeResolver ), this );
                config.Filters.Add( new ValidateAttribute() );
                config.Services.Replace( typeof( IActionValueBinder ), new RockActionValueBinder() );
                config.Formatters.Insert( 0, new ApiPickerJsonMediaTypeFormatter() );
                config.MapHttpAttributeRoutes();
                _client = new HttpMessageInvoker( new HttpServer( config ) );
            }

            public ICollection<Type> GetControllerTypes( IAssembliesResolver assembliesResolver )
            {
                return new[] { typeof( ChatController ) };
            }

            /// <summary>
            /// Calls a route as the app does, and reads its answer.
            /// </summary>
            public JObject Post( int personId, string route, object body )
            {
                var (statusCode, content) = Send( personId, route, body );
                Assert.AreEqual( HttpStatusCode.OK, statusCode, route + ": " + content );

                return JObject.Parse( content );
            }

            /// <summary>
            /// Sends a route a body, an object as JSON and a string as it stands.
            /// </summary>
            public (HttpStatusCode StatusCode, string Content) Send( int? personId, string route, object body, string origin = null, bool isFromApp = true )
            {
                var accessor = new RockRequestContextAccessor();
                if ( personId.HasValue )
                {
                    _callerIds.Add( personId.Value );
                }

                using ( ChatSyncProjectionFixture.InsideRequest() )
                using ( var rockContext = new RockContext() )
                using ( var simulator = new RockHttpSimulator() )
                using ( var services = new ServiceCollection().AddSingleton<IRockRequestContextAccessor>( accessor ).BuildServiceProvider() )
                using ( var request = new HttpRequestMessage( HttpMethod.Post, Root + route ) )
                {
                    if ( isFromApp )
                    {
                        simulator.SetHeader( "X-Rock-App-Id", _siteId.ToString() ).SetHeader( "X-Rock-Mobile-Api-Key", _apiKey );
                    }

                    simulator.SimulateRequest( new Uri( Root + route ), HttpVerb.POST );

                    accessor.RockRequestContext = personId.HasValue
                        ? ChatSyncProjectionFixture.RequestFor( new PersonService( rockContext ).Get( personId.Value ) )
                        : new RockRequestContext();
                    request.Properties["RockServiceProvider"] = services;

                    // Rock signs the request in from the cookie before a route is chosen.
                    var userName = accessor.RockRequestContext.CurrentUser?.UserName ?? string.Empty;
                    request.SetRequestContext( new HttpRequestContext { Principal = new GenericPrincipal( new GenericIdentity( userName ), null ) } );
                    request.Content = new StringContent( body as string ?? JsonConvert.SerializeObject( body ), Encoding.UTF8, "application/json" );

                    if ( origin != null )
                    {
                        request.Headers.Add( "Origin", origin );
                    }

                    using ( var response = _client.SendAsync( request, CancellationToken.None ).GetAwaiter().GetResult() )
                    {
                        return (response.StatusCode, response.Content?.ReadAsStringAsync().GetAwaiter().GetResult());
                    }
                }
            }

            public void Dispose()
            {
                _client.Dispose();

                using ( var rockContext = new RockContext() )
                {
                    // Rock keeps a history of what each caller changed, and their name on the person they
                    // saved and on settings it first made during their call. Each would hold on to them.
                    foreach ( var callerId in _callerIds )
                    {
                        rockContext.Database.ExecuteSqlCommand( "DELETE FROM [History] WHERE [CreatedByPersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 );"
                            + "UPDATE [Person] SET [ModifiedByPersonAliasId] = NULL WHERE [ModifiedByPersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 );"
                            + "UPDATE [Attribute] SET [CreatedByPersonAliasId] = NULL WHERE [CreatedByPersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 );"
                            + "UPDATE [Attribute] SET [ModifiedByPersonAliasId] = NULL WHERE [ModifiedByPersonAliasId] IN ( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] = @p0 );", callerId );
                    }

                    rockContext.Database.ExecuteSqlCommand( "DELETE FROM [Site] WHERE [Id] = @p0; DELETE FROM [UserLogin] WHERE [Id] = @p1;", _siteId, _loginId );
                }

                SiteCache.Clear();
            }
        }

        #endregion Support
    }
}
