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

using Newtonsoft.Json.Linq;

using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// A chat bot as the projection sends it: an identity with its on or off, which takes no direct
    /// message and belongs to nothing, whatever group rows Rock holds for its person.
    /// </summary>
    /// <remarks>
    /// On and off travel in a field of their own, never as inactive, so an off bot keeps its name
    /// and face on every old post while the platform refuses anything new as it.
    /// </remarks>
    [TestClass]
    public class ProjectionBotTests : DatabaseTestsBase
    {
        [TestMethod]
        public void ABotIsProjectedOnWithNoOpenDirectMessages()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                // The fixture's church opens direct messages to everyone by default, and still
                // opens none to a bot.
                var botPersonId = AddBot( fixture, "Chip", isActive: true );

                var payload = fixture.Project();
                var row = payload.Row( "aliases", "person_alias_guid", fixture.PrimaryAliasGuid( botPersonId ) );

                Assert.IsNotNull( row, "the bot's person is projected though it belongs to no channel" );
                Assert.AreEqual( true, ( bool ) payload.Value( "aliases", row, "is_bot" ) );
                Assert.AreEqual( true, ( bool ) payload.Value( "aliases", row, "bot_on" ) );
                Assert.AreEqual( false, ( bool ) payload.Value( "aliases", row, "is_open_dm_allowed" ) );
                Assert.AreEqual( false, ( bool ) payload.Value( "aliases", row, "is_inactive" ) );
                Assert.AreEqual( "Chip", ( string ) payload.Value( "aliases", row, "last_name" ) );
            }
        }

        [TestMethod]
        public void AnOffBotIsProjectedOffAndNeverInactive()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var botPersonId = AddBot( fixture, "Chip", isActive: false );

                var payload = fixture.Project();
                var row = payload.Row( "aliases", "person_alias_guid", fixture.PrimaryAliasGuid( botPersonId ) );

                Assert.IsNotNull( row, "an off bot keeps its row, so its old posts keep its name and face" );
                Assert.AreEqual( false, ( bool ) payload.Value( "aliases", row, "bot_on" ) );
                Assert.AreEqual( false, ( bool ) payload.Value( "aliases", row, "is_inactive" ), "off is not inactive" );
                Assert.AreEqual( true, ( bool ) payload.Value( "aliases", row, "is_bot" ) );
            }
        }

        [TestMethod]
        public void APersonsRowSaysNotABotAndCarriesNoOn()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Room" );
                var personId = fixture.AddPerson( "Ada" );
                fixture.AddMember( channel, personId );
                var extra = fixture.AddExtraAlias( personId );

                var payload = fixture.Project();
                var primary = payload.Row( "aliases", "person_alias_guid", fixture.PrimaryAliasGuid( personId ) );
                var second = payload.Row( "aliases", "person_alias_guid", extra );

                Assert.AreEqual( false, ( bool ) payload.Value( "aliases", primary, "is_bot" ) );
                Assert.AreEqual( JTokenType.Null, payload.Value( "aliases", primary, "bot_on" ).Type, "on belongs to a bot alone" );
                Assert.AreEqual( JTokenType.Null, payload.Value( "aliases", second, "is_bot" ).Type, "a second alias carries the two ids alone" );
                Assert.AreEqual( JTokenType.Null, payload.Value( "aliases", second, "bot_on" ).Type );
            }
        }

        [TestMethod]
        public void ABotBelongsToNothingWhateverRockHoldsForItsPerson()
        {
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                var botPersonId = AddBot( fixture, "Chip", isActive: true );
                var channel = fixture.AddChannel( fixture.SharedGroupTypeId, "Room" );
                var member = fixture.AddPerson( "Member" );
                fixture.AddMember( channel, member );

                // Rows a church could make by hand on the bot's person.
                fixture.AddMember( channel, botPersonId );
                fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid(), botPersonId );
                fixture.AddMember( Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), botPersonId );
                var badge = fixture.AddBadge( "Volunteer" );
                fixture.GiveBadge( badge, botPersonId );

                var payload = fixture.Project();
                var botAlias = fixture.PrimaryAliasGuid( botPersonId ).ToString();
                var row = payload.Row( "aliases", "person_alias_guid", fixture.PrimaryAliasGuid( botPersonId ) );

                Assert.IsFalse( payload.Rows( "members" ).Any( r => string.Equals( ( string ) payload.Value( "members", r, "person_alias_guid" ), botAlias, StringComparison.OrdinalIgnoreCase ) ),
                    "a bot is a member of no channel" );
                Assert.IsTrue( payload.Rows( "members" ).Any( r => string.Equals( ( string ) payload.Value( "members", r, "channel_id" ), channel.ToString(), StringComparison.OrdinalIgnoreCase ) ),
                    "the room itself is still projected with its people" );
                Assert.AreEqual( false, ( bool ) payload.Value( "aliases", row, "is_chat_administrator" ) );
                Assert.AreEqual( false, ( bool ) payload.Value( "aliases", row, "is_globally_banned" ) );
                Assert.AreEqual( 0, ( ( JArray ) payload.Value( "aliases", row, "badge_keys" ) ).Count );
            }
        }

        #region Support

        /// <summary>
        /// A bot whose person is a fixture person, so the fixture takes both away, the bot first.
        /// </summary>
        private static int AddBot( ChatSyncProjectionFixture fixture, string name, bool isActive )
        {
            var personId = fixture.AddPerson( name );

            using ( var rockContext = new RockContext() )
            {
                new ChatBotService( rockContext ).Add( new ChatBot { PersonId = personId, IsActive = isActive } );
                rockContext.SaveChanges();
            }

            return personId;
        }

        #endregion Support
    }
}
