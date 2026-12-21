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
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Communication.Chat.Platform.Session;

namespace Rock.Tests.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Who may let their own AI use chat: only at a church that allows it, only a person known to
    /// be an adult, and only once they turned it on themselves.
    /// </summary>
    [TestClass]
    public class ChatAiAccessTests
    {
        private RockContext _rockContext;
        private Person _person;
        private ChatPlatformConfiguration _configuration;

        [TestInitialize]
        public void TestInitialize()
        {
            _rockContext = ChatSessionFixture.CreateRockContextMock().Object;
            _person = ChatSessionFixture.Adult();
            _person.PrimaryAliasId = 100;
            _configuration = ChatSessionFixture.ValidConfig().Configuration;
            _configuration.IsAiConnectionAllowed = true;
        }

        [TestMethod]
        public void ChurchSwitch_IsOffUntilTheChurchTurnsItOn()
        {
            Assert.IsFalse( new ChatPlatformConfiguration().IsAiConnectionAllowed );
        }

        [TestMethod]
        public void ChurchSwitchOff_HidesItAndRefuses_EvenForAPersonWhoTurnedItOn()
        {
            TurnOn();
            _configuration.IsAiConnectionAllowed = false;

            AssertRefused( "hidden", "ai.church_off" );
        }

        [TestMethod]
        public void PersonSwitch_IsOffUntilThePersonTurnsItOn()
        {
            AssertRefused( "off", "ai.person_off" );
        }

        [TestMethod]
        public void PersonSwitchOn_Passes()
        {
            TurnOn();

            Assert.AreEqual( "on", ChatAiAccess.ReadPersonState( _person, _configuration, _rockContext ) );
            Assert.IsNull( ChatAiAccess.RefusePerson( _person, _configuration, _rockContext ) );
        }

        [TestMethod]
        public void AnAppsRow_NeverCountsAsThePersonsSwitch()
        {
            _rockContext.Set<ChatAiPermission>().Add( new ChatAiPermission { Id = 1, PersonAliasId = 100, ClientId = "app", IsEnabled = true } );

            AssertRefused( "off", "ai.person_off" );
        }

        [TestMethod]
        public void AnotherPersonsSwitch_NeverCounts()
        {
            _rockContext.Set<ChatAiPermission>().Add( new ChatAiPermission { Id = 1, PersonAliasId = 101, IsEnabled = true } );

            AssertRefused( "off", "ai.person_off" );
        }

        [TestMethod]
        public void UnknownAge_IsAskedForABirthDate()
        {
            TurnOn();
            _person.BirthYear = null;

            AssertRefused( "birth_date_needed", "ai.birth_date_needed" );
        }

        [TestMethod]
        public void Seventeen_IsAMinor_EvenClassedAsAnAdult()
        {
            TurnOn();
            _person.BirthYear = RockDateTime.Now.Year - 17;
            _person.AgeClassification = AgeClassification.Adult;

            AssertRefused( "hidden", "ai.minor" );
        }

        [TestMethod]
        public void AnAdultAge_ClassedAsAChild_IsAMinor()
        {
            TurnOn();
            _person.AgeClassification = AgeClassification.Child;

            AssertRefused( "hidden", "ai.minor" );
        }

        [TestMethod]
        public void AnAdultAge_LockedAsAChild_IsAMinor()
        {
            TurnOn();
            _person.IsLockedAsChild = true;

            AssertRefused( "hidden", "ai.minor" );
        }

        [TestMethod]
        public void UnknownAge_ClassedAsAChild_IsAMinor()
        {
            _person.BirthYear = null;
            _person.AgeClassification = AgeClassification.Child;

            AssertRefused( "hidden", "ai.minor" );
        }

        [TestMethod]
        public void ARequestWithNobodySignedIn_IsRefused()
        {
            Assert.AreEqual( "ai.sign_in_unknown", ChatAiAccess.RefusePerson( null, _configuration, _rockContext ).Code );
            Assert.IsFalse( ChatAiAccess.IsKnownAdult( null ) );
        }

        private void TurnOn()
        {
            _rockContext.Set<ChatAiPermission>().Add( new ChatAiPermission { Id = 1, PersonAliasId = 100, IsEnabled = true } );
        }

        private void AssertRefused( string state, string code )
        {
            var refusal = ChatAiAccess.RefusePerson( _person, _configuration, _rockContext );

            Assert.AreEqual( state, ChatAiAccess.ReadPersonState( _person, _configuration, _rockContext ) );
            Assert.IsNotNull( refusal );
            Assert.AreEqual( code, refusal.Code );
            Assert.IsFalse( refusal.IsAllowed );
        }
    }
}
