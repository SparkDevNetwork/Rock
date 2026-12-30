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
using System.IO;
using System.Linq;

using Rock.Data;
using Rock.Model;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// The picture the church shows beside each point in chat. The settings screen redraws what was
    /// chosen as a small PNG before it uploads it, and only such a file is kept here, so everyone in
    /// chat fetches a few kilobytes whatever the church picked.
    /// </summary>
    internal static class ChatPointsIcon
    {
        /// <summary>
        /// The widest and tallest the picture may be, in pixels: as large as the sharpest screens draw it.
        /// </summary>
        internal const int MaxSide = 96;

        /// <summary>
        /// The most bytes the picture may take.
        /// </summary>
        internal const int MaxBytes = 64 * 1024;

        private const string RefusalMessage = "The Chat Points icon could not be used. Choose the picture again.";

        /// <summary>
        /// What every PNG begins with: its own mark, then the length and name of the part that holds its size.
        /// </summary>
        private static readonly byte[] PngStart = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 };

        /// <summary>
        /// The address chat shows the picture from.
        /// </summary>
        /// <param name="fileGuid">The binary file, or null for none.</param>
        /// <returns>The address, or null for the plain point.</returns>
        internal static string UrlOf( Guid? fileGuid )
        {
            return fileGuid.HasValue ? FileUrlHelper.GetImageUrl( fileGuid.Value ) : null;
        }

        /// <summary>
        /// Says why a file cannot be the icon. Everyone in chat sees it and Rock then keeps it, so it
        /// is only one just uploaded that nothing else keeps yet.
        /// </summary>
        /// <param name="fileGuid">The binary file.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>A sentence for the administrator, or null where it can.</returns>
        internal static string WhyNot( Guid fileGuid, RockContext rockContext )
        {
            var file = new BinaryFileService( rockContext ).Get( fileGuid );
            var isUpload = file != null
                && file.IsTemporary
                && file.FileSize <= MaxBytes
                && file.BinaryFileTypeId == BinaryFileTypeCache.Get( Rock.SystemGuid.BinaryFiletype.DEFAULT.AsGuid() )?.Id
                && string.Equals( file.MimeType, "image/png", StringComparison.OrdinalIgnoreCase );

            return isUpload && IsSmallPng( file.ContentStream ) ? null : RefusalMessage;
        }

        /// <summary>
        /// Whether a file is a PNG with no more pixels than chat needs, by its own first bytes rather
        /// than its name.
        /// </summary>
        /// <param name="content">The file, read from where it stands, or null.</param>
        /// <returns><c>true</c> when it is.</returns>
        internal static bool IsSmallPng( Stream content )
        {
            if ( content == null )
            {
                return false;
            }

            using ( var reader = new BinaryReader( content, System.Text.Encoding.ASCII, leaveOpen: true ) )
            {
                return reader.ReadBytes( PngStart.Length ).SequenceEqual( PngStart )
                    && IsSmall( reader.ReadBytes( 4 ) )
                    && IsSmall( reader.ReadBytes( 4 ) );
            }
        }

        /// <summary>
        /// Keeps the file of the icon now stored, and gives the one before back to Rock's cleanup, which
        /// removes what nothing keeps.
        /// </summary>
        /// <param name="before">The binary file stored until now, or null for none.</param>
        /// <param name="after">The binary file stored now, or null for none.</param>
        /// <param name="rockContext">The context to save in, in whose transaction the settings are stored.</param>
        internal static void Keep( Guid? before, Guid? after, RockContext rockContext )
        {
            if ( before == after )
            {
                return;
            }

            var service = new BinaryFileService( rockContext );
            foreach ( var file in new[] { before, after }.Where( guid => guid.HasValue ).Select( guid => service.Get( guid.Value ) ).Where( file => file != null ) )
            {
                file.IsTemporary = file.Guid != after;
            }

            rockContext.SaveChanges();
        }

        /// <summary>
        /// Whether one side, as a PNG writes it, is between one pixel and the most.
        /// </summary>
        private static bool IsSmall( byte[] side )
        {
            return side.Length == 4 && side[0] == 0 && side[1] == 0 && side[2] == 0 && side[3] > 0 && side[3] <= MaxSide;
        }
    }
}
