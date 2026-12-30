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
using System.Linq;
using System.Text.RegularExpressions;

using Rock.Model;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// A link the church adds to the menu a person opens on their own name in chat, as it is stored.
    /// </summary>
    internal sealed class ChatMenuLink
    {
        /// <summary>
        /// The most links the menu shows, so that it stays short.
        /// </summary>
        internal const int MaxLinks = 5;

        /// <summary>
        /// The longest title.
        /// </summary>
        internal const int MaxTitleLength = 40;

        /// <summary>
        /// The longest class names of an icon.
        /// </summary>
        internal const int MaxIconLength = 100;

        /// <summary>
        /// Chat draws the Tabler icons alone, whatever else a church's own pages load.
        /// </summary>
        private static readonly Regex TablerIcon = new Regex( @"\A *(ti +ti-[a-z0-9\-]+ *)?\z", RegexOptions.Compiled );

        /// <summary>
        /// What the link says.
        /// </summary>
        public string Title { get; set; }

        /// <summary>
        /// Where it leads, by the rule of <see cref="ChatLinkAddress"/>.
        /// </summary>
        public string Url { get; set; }

        /// <summary>
        /// The CSS class names of its icon, or null for the plain link icon.
        /// </summary>
        public string IconCssClass { get; set; }

        /// <summary>
        /// Says why these links cannot be saved.
        /// </summary>
        /// <param name="links">The links as typed, or null for none.</param>
        /// <returns>A sentence for the administrator, or null where they can.</returns>
        internal static string WhyNot( IReadOnlyCollection<ChatMenuLink> links )
        {
            if ( links == null )
            {
                return null;
            }

            if ( links.Count > MaxLinks )
            {
                return $"The menu can have at most {MaxLinks} links.";
            }

            return links.Select( WhyNot ).FirstOrDefault( refusal => refusal != null );
        }

        /// <summary>
        /// The links one person is shown: those stored well, that lead nowhere the person may not go.
        /// </summary>
        /// <param name="links">The links as stored, or null for none.</param>
        /// <param name="viewer">The person whose menu it is.</param>
        /// <returns>The links in the order the church gave them.</returns>
        internal static List<ChatMenuLinkBag> Read( IEnumerable<ChatMenuLink> links, Person viewer )
        {
            var stored = ( links ?? Enumerable.Empty<ChatMenuLink>() )
                .Take( MaxLinks )
                .Where( link => link != null && IsTitleAllowed( link.Title ) )
                .ToList();

            return stored
                .Zip( ChatLinkAddress.ReadAll( stored.Select( link => (link.Url, ( IDictionary<string, string> ) null) ), viewer ), ( link, url ) => new ChatMenuLinkBag
                {
                    Title = link.Title.Trim(),
                    Url = url,
                    IconCssClass = ReadIcon( link.IconCssClass )
                } )
                .Where( link => link.Url != null )
                .ToList();
        }

        /// <summary>
        /// Whether an icon is one chat can draw, a Tabler one, or is blank.
        /// </summary>
        /// <param name="iconCssClass">The class names as typed.</param>
        /// <returns>True when it may be kept.</returns>
        internal static bool IsIconAllowed( string iconCssClass )
        {
            return iconCssClass == null || ( iconCssClass.Length <= MaxIconLength && TablerIcon.IsMatch( iconCssClass ) );
        }

        /// <summary>
        /// The class names with one space between them, or null for the plain link icon, which one
        /// written as anything else is given too.
        /// </summary>
        /// <param name="iconCssClass">The class names as typed or stored.</param>
        /// <returns>The class names, or null.</returns>
        internal static string ReadIcon( string iconCssClass )
        {
            return IsIconAllowed( iconCssClass ) && iconCssClass.IsNotNullOrWhiteSpace()
                ? string.Join( " ", iconCssClass.Split( ' ' ).Where( name => name.Length > 0 ) )
                : null;
        }

        private static bool IsTitleAllowed( string title )
        {
            return title.IsNotNullOrWhiteSpace() && title.Trim().Length <= MaxTitleLength;
        }

        private static string WhyNot( ChatMenuLink link )
        {
            if ( !IsTitleAllowed( link?.Title ) )
            {
                return $"Each link in the menu needs a title of at most {MaxTitleLength} characters.";
            }

            var refusal = ChatLinkAddress.WhyNot( link.Url );
            if ( refusal != null )
            {
                return $"{link.Title.Trim()}: {refusal}";
            }

            return IsIconAllowed( link.IconCssClass ) ? null : $"{link.Title.Trim()}: choose an icon from the Tabler library, such as ti ti-star. Chat shows no others.";
        }
    }
}
