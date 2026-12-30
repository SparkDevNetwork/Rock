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
using System.Linq;
using System.Text.RegularExpressions;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Data;
using Rock.Net;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web;

namespace Rock.Communication.Chat
{
    /// <summary>
    /// Optional artwork, page and Person attribute supplied by installed code when Rock starts.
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
    public static class ChatPointsExtension
    {
        internal static ChatPointImageBag Image { get; private set; }

        internal static ChatPointPageBag Page { get; private set; }

        internal static Guid? PersonAttributeGuid { get; private set; }

        /// <summary>
        /// Registers local images and an optional destination for totals from a plugin's IRockStartup.OnStartup method.
        /// Rock adds the file versions. Without both files chat uses the plain point sign.
        /// </summary>
        /// <param name="smallPath">An application-relative image path beginning with ~/.</param>
        /// <param name="largePath">An application-relative image path beginning with ~/.</param>
        /// <param name="personAttributeGuid">An existing whole number Person attribute to use instead of the one created by chat.</param>
        public static void Register( string smallPath, string largePath, Guid? personAttributeGuid = null )
        {
            PersonAttributeGuid = personAttributeGuid;
            Image = BuildImage( smallPath, largePath, path => Fingerprint.Tag( RockApp.Current.ResolveRockUrl( path ) ) );
        }

        /// <summary>
        /// Registers the one page about points chat offers while points are on, from a plugin's IRockStartup.OnStartup
        /// method. The component takes the chat prop in Obsidian's Types/Communication/chatPointPage. Without the file or
        /// a title chat offers no page.
        /// </summary>
        /// <param name="componentPath">An application-relative path to a compiled component, beginning with ~/ and ending with .js.</param>
        /// <param name="title">The words the page's header and the ways to it say.</param>
        public static void RegisterPage( string componentPath, string title )
        {
            Page = BuildPage( componentPath, title, path => Fingerprint.Tag( RockApp.Current.ResolveRockUrl( path ) ) );
        }

        /// <summary>
        /// Whether chat would open for a request now, by the checks its own page makes: signed in as the person, not
        /// through an emailed person link or an API key, not on the Chat Ban List, not inactive or deceased, and old
        /// enough. The server half of a points page asks this before it answers.
        /// </summary>
        /// <param name="request">The request being answered.</param>
        /// <param name="rockContext">The context the gates read in.</param>
        /// <returns>True when chat admits them. False as well where Rock cannot say.</returns>
        public static bool IsAdmitted( RockRequestContext request, RockContext rockContext )
        {
            return IsAdmitted( request, ChatPlatformConfigurationService.Read(), rockContext );
        }

        /// <summary>
        /// Whether chat set up this way would open for a request now.
        /// </summary>
        internal static bool IsAdmitted( RockRequestContext request, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var person = ChatSessionHelper.MayUseChat( request ) ? request.CurrentPerson : null;

            return ChatSessionHelper.Evaluate( person, new ChatSessionContext { Configuration = configuration }, rockContext ).Success;
        }

        /// <summary>
        /// The people on the Chat Ban List, whom a points page must not name.
        /// </summary>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The person ids, to run or to build on, or null where the list is missing. Nobody is admitted then.</returns>
        public static IQueryable<int> GetBannedPersonIds( RockContext rockContext )
        {
            return ChatSessionHelper.GetBannedPersonIds( rockContext );
        }

        /// <summary>
        /// Only static image paths are accepted. No hosts, query parameters or relative segments.
        /// </summary>
        internal static ChatPointImageBag BuildImage( string smallPath, string largePath, Func<string, string> version )
        {
            const string imageTypes = "svg|png|webp|gif|jpe?g";
            if ( !IsLocalFile( smallPath, imageTypes ) || !IsLocalFile( largePath, imageTypes ) )
            {
                return null;
            }

            var small = version( smallPath );
            var large = version( largePath );

            return small.Contains( "?v=" ) && large.Contains( "?v=" )
                ? new ChatPointImageBag { SmallUrl = small, LargeUrl = large }
                : null;
        }

        /// <summary>
        /// Only an installed script with a title is a page, its path held to the same rule as an image's.
        /// </summary>
        internal static ChatPointPageBag BuildPage( string componentPath, string title, Func<string, string> version )
        {
            var component = VersionedScript( componentPath, version );

            return component != null && title.IsNotNullOrWhiteSpace()
                ? new ChatPointPageBag { ComponentUrl = component, Title = title.Trim() }
                : null;
        }

        /// <summary>
        /// The versioned address of an installed script a plugin registers for chat to load, or null where the path is
        /// not one or the file is not there.
        /// </summary>
        internal static string VersionedScript( string path, Func<string, string> version )
        {
            var script = IsLocalFile( path, "js" ) ? version( path ) : null;

            return script?.Contains( "?v=" ) == true ? script : null;
        }

        /// <summary>
        /// Whether a path names a static file of this site, of one of the types given.
        /// </summary>
        private static bool IsLocalFile( string path, string types )
        {
            return Regex.IsMatch( path ?? "", $@"\A~/(?:[a-zA-Z0-9_-][a-zA-Z0-9_.-]*/)*[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\.(?:{types})\z" );
        }
    }
}
