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
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// The words that pass between chat and a person's AI, kept to what a person can see: nothing
    /// invisible either way, and nothing but plain words in a message an AI prepares.
    /// </summary>
    internal static class ChatAiText
    {
        #region Constants

        /// <summary>
        /// The longest message an AI may prepare, short enough that the box shows every word.
        /// </summary>
        internal const int MaxPreparedLength = 500;

        /// <summary>
        /// The most lines of a message an AI may prepare, blank ones counted, for the same reason.
        /// </summary>
        internal const int MaxPreparedLines = 10;

        private const int ZeroWidthJoiner = 0x200D;

        // The platform turns this into a mention of a person, or of everybody.
        private static readonly Regex MentionToken = new Regex( @"<\s*@", RegexOptions.Compiled );

        // Two blank lines or more, which would push what follows out of sight.
        private static readonly Regex BlankLines = new Regex( @"\n(?:[^\S\n]*\n){2,}", RegexOptions.Compiled );

        private static readonly Regex LabelledLink = new Regex( @"\]\s*[\(\[<]", RegexOptions.Compiled );

        // Any scheme with something after it, a bare name with a dot between its parts, or numbers
        // written as an address. The last part of a bare name has two letters or more, so "e.g." and
        // "5.30" are words.
        private static readonly Regex Address = new Regex(
            @"[a-z][a-z0-9+.\-]*\s*:\s*//|\b(?:javascript|data|mailto|tel|sms|file)\s*:\s*\S|(?<![\p{L}\p{N}])(?:[\p{L}\p{N}_\-]+\.)+(?<last>[\p{L}][\p{L}\p{N}\-]+)(?![\p{L}\p{N}])|\b\d{1,3}(?:\.\d{1,3}){3}\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant );

        // Files a person writes about by name. None of these is the end of a web address.
        private static readonly Regex FileEnding = new Regex( "^(?:pdf|docx?|xlsx?|pptx?|txt|csv|jpe?g|png|gif|heic|mp3|mp4)$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant );

        #endregion Constants

        #region Methods

        /// <summary>
        /// Takes out every character a person would not see, or that turns text around, so hidden
        /// words reach neither the AI nor the person.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The text a person sees. Never null.</returns>
        internal static string RemoveInvisible( string text )
        {
            if ( text.IsNullOrWhiteSpace() )
            {
                return string.Empty;
            }

            var visible = new StringBuilder( text.Length );
            var previous = 0;

            for ( var i = 0; i < text.Length; i++ )
            {
                // Half of a pair on its own is no character.
                if ( char.IsSurrogate( text[i] ) && !( char.IsHighSurrogate( text[i] ) && i + 1 < text.Length && char.IsLowSurrogate( text[i + 1] ) ) )
                {
                    continue;
                }

                var code = char.ConvertToUtf32( text, i );
                var width = code > 0xFFFF ? 2 : 1;

                if ( IsShown( text, i, code, previous, i + width < text.Length ? text[i + width] : '\0' ) )
                {
                    visible.Append( text, i, width );
                    previous = code;
                }

                i += width - 1;
            }

            return visible.ToString().Trim();
        }

        /// <summary>
        /// A name on one line: people and apps choose their own, and a line break in one could pass
        /// for the end of a message and the start of an instruction.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The name a person sees. Never null.</returns>
        internal static string ToOneLine( string name )
        {
            return Regex.Replace( RemoveInvisible( name ), @"\s+", " " );
        }

        /// <summary>
        /// Checks the words of a message an AI prepares.
        /// </summary>
        /// <param name="text">The words, as the AI gave them.</param>
        /// <param name="plain">The words with everything invisible taken out, and one blank line where there were several.</param>
        /// <returns>What the AI must change, or null where they are plain words.</returns>
        internal static string RefusePrepared( string text, out string plain )
        {
            plain = BlankLines.Replace( RemoveInvisible( text ).Replace( "\r\n", "\n" ).Replace( '\r', '\n' ), "\n\n" );

            if ( plain.Length == 0 )
            {
                return "The message has no words.";
            }

            if ( plain.Length > MaxPreparedLength )
            {
                return $"The message has {plain.Length:N0} characters and may have {MaxPreparedLength:N0} at most. Make it shorter.";
            }

            var lines = plain.Split( '\n' ).Length;
            if ( lines > MaxPreparedLines )
            {
                return $"The message has {lines:N0} lines and may have {MaxPreparedLines:N0} at most, blank ones counted. Use fewer lines.";
            }

            // Looked for in the plainest spelling, so wide letters and other dots hide nothing.
            var folded = plain.Normalize( NormalizationForm.FormKC ).Replace( '\u3002', '.' );

            if ( MentionToken.IsMatch( folded ) )
            {
                return "Mentions cannot be prepared. Write the person's name as plain words.";
            }

            if ( LabelledLink.IsMatch( folded ) || HasAddress( folded ) )
            {
                return "Links and addresses cannot be prepared. Leave the address out; the person can add it themselves.";
            }

            return null;
        }

        private static bool HasAddress( string text )
        {
            foreach ( Match match in Address.Matches( text ) )
            {
                if ( !match.Groups["last"].Success || !FileEnding.IsMatch( match.Groups["last"].Value ) )
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsShown( string text, int index, int code, int previous, char next )
        {
            if ( code == '\n' || code == '\t' || code == '\r' )
            {
                return true;
            }

            // Joins two emoji into one picture, and hides nothing there.
            if ( code == ZeroWidthJoiner )
            {
                return IsPicture( previous ) && ( char.IsSurrogate( next ) || IsPicture( next ) );
            }

            // The two that choose how an emoji is drawn, one at a time. The others, and a run of
            // these, can spell out hidden words.
            if ( code == 0xFE0E || code == 0xFE0F )
            {
                return previous != 0 && !IsSelector( previous );
            }

            if ( IsSelector( code ) || IsBlank( code ) )
            {
                return false;
            }

            switch ( CharUnicodeInfo.GetUnicodeCategory( text, index ) )
            {
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                case UnicodeCategory.PrivateUse:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                    return false;
                default:
                    // The tag characters, which repeat the alphabet unseen, whatever this framework
                    // knows of them.
                    return code < 0xE0000 || code > 0xE0FFF;
            }
        }

        private static bool IsPicture( int code )
        {
            return code > 0xFFFF || ( code >= 0x2190 && code <= 0x2BFF ) || code == 0xFE0F;
        }

        private static bool IsSelector( int code )
        {
            return ( code >= 0xFE00 && code <= 0xFE0F ) || ( code >= 0xE0100 && code <= 0xE01EF ) || ( code >= 0x180B && code <= 0x180F );
        }

        /// <summary>
        /// Letters that are drawn as nothing.
        /// </summary>
        private static bool IsBlank( int code )
        {
            return code == 0x034F || code == 0x115F || code == 0x1160 || code == 0x17B4 || code == 0x17B5 || code == 0x2800 || code == 0x3164 || code == 0xFFA0;
        }

        #endregion Methods
    }
}
