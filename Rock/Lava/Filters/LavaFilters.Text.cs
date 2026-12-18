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
using Rock.Security;

namespace Rock.Lava
{
    /// <summary>
    /// Defines filter methods available for use with the Lava library.
    /// </summary>
    internal static partial class LavaFilters
    {
        /// <summary>
        /// Encrypts a string of text with the encryption key configured for the current Rock instance.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <returns>The encrypted text, or <c>null</c> while a <see cref="PersonTokenScope"/> is active.</returns>
        /// <remarks>
        /// The encryption algorithm uses the DataEncryptionKey configured for the current Rock installation.
        /// Decryption of a string encrypted using this method can only be performed with a matching DataEncryptionKey.
        /// Furthermore, the encryption process includes an initialization vector (IV) to randomize the result,
        /// so subsequent executions of this filter will produce different results for the same input text.
        /// </remarks>
        public static string Encrypt( string input )
        {
            if ( input == null )
            {
                return input;
            }

            /*
                12/17/26 - JMH

                A person token scope is used when the author of the text isn't trusted with credentials,
                so the text can't use the installation's encryption key either.
                Checking the input isn't reliable, so the filter is off for the whole scope.

                Reason: Limited text should not be able to use the encryption key.
            */
            if ( PersonTokenScope.IsActive )
            {
                return null;
            }

            var encryptedString = Rock.Security.Encryption.EncryptString( input );
            return encryptedString;
        }

        /// <summary>
        /// Decrypts a string previously encrypted with the <see cref="Encrypt(string)"/> filter.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <returns>The decrypted text, or <c>null</c> while a <see cref="PersonTokenScope"/> is active.</returns>
        public static string Decrypt( string input )
        {
            if ( input == null )
            {
                return input;
            }

            // Limited text can't use the encryption key, see the note on Encrypt.
            if ( PersonTokenScope.IsActive )
            {
                return null;
            }

            return Rock.Security.Encryption.DecryptString( input );
        }
    }
}
