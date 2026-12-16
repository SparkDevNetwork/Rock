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

using System;
using System.Security.Cryptography;
using System.Text;

namespace Rock.Mailgun
{
    /// <summary>
    /// Static utilities needed to make the mailgun experience more pleasant
    /// </summary>
    public static class MailgunUtilities
    {
        /// <summary>
        /// Authenticates the mailgun request.
        /// </summary>
        /// <param name="timestamp">The timestamp.</param>
        /// <param name="token">The token.</param>
        /// <param name="signature">The signature.</param>
        /// <param name="apiKey">The Mailgun API key.</param>
        /// <returns></returns>
        public static bool AuthenticateMailgunRequest( int timestamp, string token, string signature, string apiKey )
        {
            var key = timestamp.ToString() + token;
            var result = GenerateNewHMAC( apiKey, key );

            return FixedTimeEquals( result.ToLowerInvariant(), signature?.ToLowerInvariant() );
        }

        /// <summary>
        /// Determines whether the Mailgun request timestamp is within the
        /// allowed window of the current time, in either direction.
        /// </summary>
        /// <param name="timestamp">The timestamp, in Unix seconds.</param>
        /// <param name="maxAge">The maximum allowed difference from the current time.</param>
        /// <returns><c>true</c> if the timestamp is within the window; otherwise <c>false</c>.</returns>
        public static bool IsTimestampFresh( int timestamp, TimeSpan maxAge )
        {
            DateTimeOffset sent;

            try
            {
                sent = DateTimeOffset.FromUnixTimeSeconds( timestamp );
            }
            catch ( ArgumentOutOfRangeException )
            {
                return false;
            }

            return Math.Abs( ( DateTimeOffset.UtcNow - sent ).TotalSeconds ) <= maxAge.TotalSeconds;
        }

        /// <summary>
        /// Compares two strings in a way that takes the same amount of time
        /// regardless of where they differ.
        /// </summary>
        /// <param name="a">The first string.</param>
        /// <param name="b">The second string.</param>
        /// <returns><c>true</c> if the strings are equal; otherwise <c>false</c>.</returns>
        private static bool FixedTimeEquals( string a, string b )
        {
            if ( a == null || b == null || a.Length != b.Length )
            {
                return false;
            }

            var difference = 0;

            for ( var i = 0; i < a.Length; i++ )
            {
                difference |= a[i] ^ b[i];
            }

            return difference == 0;
        }

        /// <summary>
        /// Generates a signature for hash-based message authentication
        /// </summary>
        /// <param name="password">The password.</param>
        /// <param name="challenge">The challenge.</param>
        /// <returns></returns>
        private static string GenerateNewHMAC( string password, string challenge )
        {
            // https://github.com/adimoraret/MailgunWebhooks
            var hmac = new HMACSHA256( Encoding.ASCII.GetBytes( password ) );
            var signature = hmac.ComputeHash( Encoding.ASCII.GetBytes( challenge ) );
            return BitConverter.ToString( signature ).Replace( "-", "" );
        }
    }
}
