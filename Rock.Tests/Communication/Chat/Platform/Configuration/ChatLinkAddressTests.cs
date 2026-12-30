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

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Which addresses an administrator may have chat lead people to. Whether a page of this Rock is
    /// given to a person is proven against a database in ChatLinkAddressDatabaseTests.
    /// </summary>
    [TestClass]
    public class ChatLinkAddressTests
    {
        private static readonly string[] PersonNames = { "PersonGuid", "PersonId" };

        [TestMethod]
        [DataRow( "https://example.org/profile" )]
        [DataRow( "http://example.org" )]
        [DataRow( "HTTPS://Example.org/a?b=c&d=e#f" )]
        [DataRow( "https://example.org:8443/a" )]
        [DataRow( "/leaderboard" )]
        [DataRow( "/" )]
        [DataRow( "/page/12?Tab=points" )]
        [DataRow( "/a?next=https://example.org" )]
        [DataRow( "  /leaderboard  " )]
        public void WhyNot_AWebAddressOrAPathOfThisRock_IsTaken( string address )
        {
            Assert.IsNull( ChatLinkAddress.WhyNot( address ), address );
        }

        [TestMethod]
        [DataRow( null )]
        [DataRow( "" )]
        [DataRow( "   " )]
        [DataRow( "leaderboard" )]
        [DataRow( "~/leaderboard" )]
        [DataRow( "javascript:alert(1)" )]
        [DataRow( "JaVaScRiPt:alert(1)" )]
        [DataRow( "java\tscript:alert(1)" )]
        [DataRow( "data:text/html,x" )]
        [DataRow( "vbscript:x" )]
        [DataRow( "file:///c:/x" )]
        [DataRow( "ftp://example.org/x" )]
        [DataRow( "mailto:ted@example.org" )]
        [DataRow( "//example.org/x" )]
        [DataRow( "/\\example.org/x" )]
        [DataRow( "\\\\example.org\\x" )]
        [DataRow( "/\t/example.org" )]
        [DataRow( "/a b" )]
        [DataRow( "/a\nb" )]
        [DataRow( "https://example.org/a b" )]
        [DataRow( "https://" )]
        [DataRow( "https:/example.org" )]
        [DataRow( "https:example.org" )]
        [DataRow( "https://ted:secret@example.org/" )]
        [DataRow( "https://example.org@evil.example/" )]
        [DataRow( "https://exa\\mple.org/" )]
        [DataRow( "https://example.org/\u202Egro" )]
        public void WhyNot_AnythingElse_IsRefusedAndNeverRead( string address )
        {
            Assert.IsNotNull( ChatLinkAddress.WhyNot( address ), address );
            Assert.IsNotNull( ChatLinkAddress.WhyNot( address, PersonNames ), address );
            Assert.IsNull( ChatLinkAddress.Read( address, null ), address );
        }

        [TestMethod]
        public void WhyNot_TooLong_IsRefused()
        {
            Assert.IsNull( ChatLinkAddress.WhyNot( "/" + new string( 'a', ChatLinkAddress.MaxLength - 1 ) ) );
            Assert.IsNotNull( ChatLinkAddress.WhyNot( "/" + new string( 'a', ChatLinkAddress.MaxLength ) ) );
        }

        [TestMethod]
        public void WhyNot_ANameInBraces_IsTakenOnlyWhereItIsFilledIn()
        {
            Assert.IsNull( ChatLinkAddress.WhyNot( "https://example.org/profile/{PersonGuid}", PersonNames ) );
            Assert.IsNull( ChatLinkAddress.WhyNot( "/person/{personid}?from=chat", PersonNames ), "case is no matter" );

            StringAssert.Contains( ChatLinkAddress.WhyNot( "https://example.org/{PersonGuid}" ), "{PersonGuid}" );
            StringAssert.Contains( ChatLinkAddress.WhyNot( "https://example.org/{Person}", PersonNames ), "{Person}" );
            Assert.IsNotNull( ChatLinkAddress.WhyNot( "https://example.org/{PersonGuid", PersonNames ) );
            Assert.IsNotNull( ChatLinkAddress.WhyNot( "https://example.org/PersonGuid}", PersonNames ) );
            Assert.IsNotNull( ChatLinkAddress.WhyNot( "https://{PersonGuid}/", PersonNames ), "a person is never the site" );
            Assert.IsNotNull( ChatLinkAddress.WhyNot( "https://{PersonId}.example.org/", PersonNames ), "a person is never the site" );
        }

        [TestMethod]
        [DataRow( "https://example.org/profile" )]
        [DataRow( "/person" )]
        public void WhyNot_AnAddressForAPersonThatNamesNone_IsRefused( string address )
        {
            StringAssert.Contains( ChatLinkAddress.WhyNot( address, PersonNames ), "{PersonGuid} or {PersonId}" );
        }

        [TestMethod]
        public void Read_FillsInTheNamesAndKeepsAnAddressElsewhereForEveryone()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var values = new Dictionary<string, string> { ["PersonGuid"] = "8fedc6ee-8630-41ed-9fc5-c7157fd1eaa4", ["PersonId"] = "12" };

                Assert.AreEqual( "https://example.org/p/8fedc6ee-8630-41ed-9fc5-c7157fd1eaa4?id=12", ChatLinkAddress.Read( " https://example.org/p/{PersonGuid}?id={personid} ", null, values ) );
                Assert.AreEqual( "https://example.org/gr%C3%BC%C3%9Fe", ChatLinkAddress.Read( "https://example.org/grüße", null ), "whole, as the phone needs it" );
            }
        }

        [TestMethod]
        [DataRow( "ti ti-trophy", "ti ti-trophy" )]
        [DataRow( "  ti   ti-star-filled ", "ti ti-star-filled" )]
        [DataRow( "ti ti-3d-cube-sphere", "ti ti-3d-cube-sphere" )]
        [DataRow( "  ", null )]
        [DataRow( "", null )]
        [DataRow( null, null )]
        public void ReadIcon_ATablerIcon_IsKept( string typed, string kept )
        {
            Assert.IsTrue( ChatMenuLink.IsIconAllowed( typed ) );
            Assert.AreEqual( kept, ChatMenuLink.ReadIcon( typed ) );
        }

        [TestMethod]
        [DataRow( "fa fa-star" )]
        [DataRow( "ti" )]
        [DataRow( "ti-star" )]
        [DataRow( "ti ti-" )]
        [DataRow( "ti ti-star fa-spin" )]
        [DataRow( "ti\" onclick=\"alert(1)" )]
        [DataRow( "<i class=x>" )]
        [DataRow( "ti;ti" )]
        [DataRow( "ti\tti-star" )]
        [DataRow( "ti_star" )]
        [DataRow( "tï" )]
        public void ReadIcon_AnythingElse_IsRefusedAndReadAsNone( string typed )
        {
            Assert.IsFalse( ChatMenuLink.IsIconAllowed( typed ), typed );
            Assert.IsNull( ChatMenuLink.ReadIcon( typed ), typed );
        }

        [TestMethod]
        public void ReadIcon_TooLong_IsRefused()
        {
            Assert.IsTrue( ChatMenuLink.IsIconAllowed( "ti ti-" + new string( 'a', ChatMenuLink.MaxIconLength - 6 ) ) );
            Assert.IsFalse( ChatMenuLink.IsIconAllowed( "ti ti-" + new string( 'a', ChatMenuLink.MaxIconLength - 5 ) ) );
        }

        [TestMethod]
        public void WhyNotLinks_SaysWhichLinkIsWrong()
        {
            ChatMenuLink Link( string title, string url, string icon = null ) => new ChatMenuLink { Title = title, Url = url, IconCssClass = icon };

            Assert.IsNull( ChatMenuLink.WhyNot( null ) );
            Assert.IsNull( ChatMenuLink.WhyNot( new List<ChatMenuLink> { Link( new string( 'a', 40 ), "/a" ), Link( "B", "https://example.org", "ti ti-star" ) } ) );
            StringAssert.Contains( ChatMenuLink.WhyNot( new List<ChatMenuLink> { Link( "Good", "/a" ), Link( "Bad", "javascript:x" ) } ), "Bad" );
            Assert.IsNotNull( ChatMenuLink.WhyNot( new List<ChatMenuLink> { Link( " ", "/a" ) } ) );
            Assert.IsNotNull( ChatMenuLink.WhyNot( new List<ChatMenuLink> { Link( new string( 'a', 41 ), "/a" ) } ) );
            Assert.IsNotNull( ChatMenuLink.WhyNot( new List<ChatMenuLink> { Link( "A", "/a", "fa fa-star" ) } ) );
            Assert.IsNotNull( ChatMenuLink.WhyNot( new List<ChatMenuLink> { Link( "A", "/a/{PersonGuid}" ) } ), "a link is the same for everyone" );
            Assert.IsNull( ChatMenuLink.WhyNot( Enumerable.Repeat( Link( "A", "/a" ), 5 ).ToList() ) );
            Assert.IsNotNull( ChatMenuLink.WhyNot( Enumerable.Repeat( Link( "A", "/a" ), 6 ).ToList() ) );
        }

        [TestMethod]
        public void ReadLinks_WhatIsStoredBadly_IsLeftOut()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                // Settings can be written past the screen, so what is read is judged again.
                var stored = new List<ChatMenuLink>
                {
                    null,
                    new ChatMenuLink { Title = "Script", Url = "javascript:x" },
                    new ChatMenuLink { Title = " ", Url = "https://example.org/blank" },
                    new ChatMenuLink { Title = " Kudos ", Url = "https://example.org/kudos", IconCssClass = "\"><script>" },
                    new ChatMenuLink { Title = "Fame", Url = "https://example.org/fame", IconCssClass = "ti ti-trophy" }
                };

                var links = ChatMenuLink.Read( stored, null );

                CollectionAssert.AreEqual( new[] { "Kudos", "Fame" }, links.Select( l => l.Title ).ToList() );
                CollectionAssert.AreEqual( new[] { null, "ti ti-trophy" }, links.Select( l => l.IconCssClass ).ToList() );
                Assert.AreEqual( 0, ChatMenuLink.Read( null, null ).Count );
                Assert.AreEqual( 5, ChatMenuLink.Read( Enumerable.Repeat( stored.Last(), 9 ).ToList(), null ).Count );
            }
        }
    }
}
