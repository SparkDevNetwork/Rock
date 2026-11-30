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

using Rock.Configuration;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Tests.Communication.Chat.Platform.Events
{
    /// <summary>
    /// A chat page Rock's page cache can find, and Rock's public address, as the missed chat
    /// email's switch reads them. Used inside a scoped Rock app, whose mocked context the cache
    /// reads; both the switch's own tests and the session's claim tests need it.
    /// </summary>
    internal static class ChatPageFixture
    {
        /// <summary>
        /// The chat page's id, which its address is written from where it has no route.
        /// </summary>
        public const int ChatPageId = 4242;

        /// <summary>
        /// The public address the fixture sets.
        /// </summary>
        public const string PublicApplicationRoot = "https://church.example.org/";

        /// <summary>
        /// Adds a page the cache can find and sets the public address, inside the current scoped app.
        /// </summary>
        /// <param name="publicApplicationRoot">The public address to set, blank for none.</param>
        /// <returns>The page's guid.</returns>
        public static Guid AddChatPage( string publicApplicationRoot = PublicApplicationRoot )
        {
            var pageGuid = Guid.NewGuid();
            var rockContext = RockApp.Current.CreateRockContext();

            rockContext.Set<Page>().Add( new Page
            {
                Id = ChatPageId,
                Guid = pageGuid,
                InternalName = "Chat",
                PageTitle = "Chat",
                BrowserTitle = "Chat",
                LayoutId = 1,
                PageRoutes = new List<PageRoute>(),
                PageContexts = new List<PageContext>()
            } );

            GlobalAttributesCache.Get().SetValue( "PublicApplicationRoot", publicApplicationRoot, false );

            return pageGuid;
        }
    }
}
