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
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks.Communication.Chat;
using Rock.Net;

namespace Rock.Tests.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// What the Chat block sends with the page, before its script has arrived.
    /// </summary>
    [TestClass]
    public class ChatShellBlockTests
    {
        /// <summary>
        /// The page starts on chat's own ground and nothing more, so Rock draws no loading box of
        /// another shade over part of it. The desktop app's approval is no chat page and has none.
        /// </summary>
        [TestMethod]
        [DataRow( null, "<div class=\"chat-shell chat-page\"></div>" )]
        [DataRow( "a-request", "" )]
        public void ThePageStartsOnChatsOwnGround( string desktopSignIn, string expected )
        {
            var request = new RockRequestContext();
            request.SetPageParameters( new Dictionary<string, string> { ["DesktopSignIn"] = desktopSignIn } );

            Assert.AreEqual( expected, new Shell { RequestContext = request }.Ground );
        }

        private class Shell : ChatShell
        {
            public string Ground => GetInitialHtmlContent();
        }
    }
}
