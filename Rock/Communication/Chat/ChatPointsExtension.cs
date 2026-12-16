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
using System.Text.RegularExpressions;

using Rock.Configuration;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;
using Rock.Web;

namespace Rock.Communication.Chat
{
    /// <summary>
    /// Optional artwork and Person attribute supplied by installed code when Rock starts.
    /// </summary>
    public static class ChatPointsExtension
    {
        internal static ChatPointImageBag Image { get; private set; }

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
        /// Only static image paths are accepted. No hosts, query parameters or relative segments.
        /// </summary>
        internal static ChatPointImageBag BuildImage( string smallPath, string largePath, Func<string, string> version )
        {
            const string imagePath = @"\A~/(?:[a-zA-Z0-9_-][a-zA-Z0-9_.-]*/)*[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\.(?:svg|png|webp|gif|jpe?g)\z";
            if ( !Regex.IsMatch( smallPath ?? "", imagePath ) || !Regex.IsMatch( largePath ?? "", imagePath ) )
            {
                return null;
            }

            var small = version( smallPath );
            var large = version( largePath );

            return small.Contains( "?v=" ) && large.Contains( "?v=" )
                ? new ChatPointImageBag { SmallUrl = small, LargeUrl = large }
                : null;
        }
    }
}
