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

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Configuration;

namespace Rock.Tests.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Brings chat's stored settings where a test starts from.
    /// </summary>
    internal static class ChatSettingsForTests
    {
        /// <summary>
        /// Stores what enabling chat returned, and opens chat as the platform would once it holds a copy.
        /// </summary>
        /// <param name="entry">The credentials.</param>
        internal static void EnableAndOpen( ConnectedServicesChatEntry entry )
        {
            if ( ChatPlatformConfigurationService.SavePlatformCredentials( RockApp.Current.CreateRockContext(), entry ) )
            {
                Rock.Web.Cache.RockCache.ClearAllCachedItems( false );
                Open();
            }
        }

        /// <summary>
        /// Opens chat as the platform would once it holds a copy.
        /// </summary>
        internal static void Open()
        {
            ChatPlatformConfigurationService.Change( RockApp.Current.CreateRockContext(), stored =>
            {
                stored.IsDoorOpen = true;
                stored.OpeningSince = null;
                stored.SyncRequiredSince = null;
            } );
        }
    }
}
