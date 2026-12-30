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

using Rock.Attribute;
using Rock.Configuration;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web;

namespace Rock.Communication.Chat
{
    /// <summary>
    /// The one optional window supplied by installed code when Rock starts. With none, chat shows nothing of it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <strong>This is an internal API</strong> that supports the Rock
    ///         infrastructure and not subject to the same compatibility standards
    ///         as public APIs. It may be changed or removed without notice in any
    ///         release and should therefore not be directly used in any plug-ins.
    ///     </para>
    /// </remarks>
    [RockInternal( "21.0" )]
    public static class ChatPluginWindow
    {
        internal static ChatPluginWindowBag Window { get; private set; }

        /// <summary>
        /// Registers the one window chat offers beside the person's name, in their own menu and in the About settings,
        /// from a plugin's IRockStartup.OnStartup method. The component takes the chat prop in Obsidian's
        /// Types/Communication/chatPluginWindow. Without the file, a title or a label chat offers no window.
        /// </summary>
        /// <param name="componentPath">An application-relative path to a compiled component, beginning with ~/ and ending with .js.</param>
        /// <param name="words">The words of the window and of the ways to it. Rock sets the component's address itself.</param>
        public static void Register( string componentPath, ChatPluginWindowBag words )
        {
            Window = Build( componentPath, words, path => Fingerprint.Tag( RockApp.Current.ResolveRockUrl( path ) ) );
        }

        /// <summary>
        /// Only an installed script with a title and a label is a window, its path held to the same rule as a page's.
        /// </summary>
        internal static ChatPluginWindowBag Build( string componentPath, ChatPluginWindowBag words, Func<string, string> version )
        {
            if ( words == null || words.Title.IsNullOrWhiteSpace() || words.Label.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var component = ChatPointsExtension.VersionedScript( componentPath, version );
            if ( component == null )
            {
                return null;
            }

            return new ChatPluginWindowBag
            {
                ComponentUrl = component,
                Title = words.Title.Trim(),
                Label = words.Label.Trim(),
                Tag = words.Tag?.Trim(),
                Description = words.Description?.Trim(),
                Tooltip = words.Tooltip?.Trim()
            };
        }
    }
}
