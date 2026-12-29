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
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Configuration;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security.Authentication.CredentialAuthentication;

namespace Rock.Security.Authentication
{
    /// <summary>
    /// Authenticates a username/password using the Rock database
    /// </summary>
    [Description( "Database Authentication Provider" )]
    [Export( typeof( AuthenticationComponent ) )]
    [ExportMetadata( "ComponentName", "Database" )]
    [IntegerField( "BCrypt Cost Factor",
        Description = "The higher this number, the more secure BCrypt can be. However it also will be slower.",
        IsRequired = false,
        DefaultIntegerValue = 11 )]
    [Rock.SystemGuid.EntityTypeGuid( Rock.SystemGuid.EntityType.AUTHENTICATION_DATABASE )]
    public class Database : AuthenticationComponent, ICredentialAuthentication
    {
        #region Fields

        private readonly static byte[] _encryptionKey;
        private readonly static List<byte[]> _oldEncryptionKeys;

        #endregion

        #region Properties

        /// <summary>
        /// Gets the type of the service.
        /// </summary>
        /// <value>
        /// The type of the service.
        /// </value>
        public override AuthenticationServiceType ServiceType
        {
            get { return AuthenticationServiceType.Internal; }
        }

        /// <summary>
        /// Determines if user is directed to another site (i.e. Facebook, Gmail, Twitter, etc) to confirm approval of using
        /// that site's credentials for authentication.
        /// </summary>
        /// <value>
        /// The requires remote authentication.
        /// </value>
        public override bool RequiresRemoteAuthentication
        {
            get { return false; }
        }

        /// <summary>
        /// Gets a value indicating whether [supports change password].
        /// </summary>
        /// <value>
        /// <c>true</c> if [supports change password]; otherwise, <c>false</c>.
        /// </value>
        public override bool SupportsChangePassword
        {
            get
            {
                return true;
            }
        }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes the <see cref="Database" /> class.
        /// </summary>
        /// <exception cref="System.Configuration.ConfigurationErrorsException">Authentication requires a 'PasswordKey' app setting</exception>
        static Database()
        {
#if REVIEW_NETFRAMEWORK
            var passwordKey = ConfigurationManager.AppSettings["PasswordKey"];
#else
            var passwordKey = Rock.Configuration.RockApp.Current.InitializationSettings.PasswordKey;
#endif
            if ( String.IsNullOrWhiteSpace( passwordKey ) )
            {
                throw new ConfigurationErrorsException( "Authentication requires a 'PasswordKey' app setting" );
            }

            _encryptionKey = Encryption.HexToByte( passwordKey );

            // Check for any old encryption keys
            _oldEncryptionKeys = new List<byte[]>();
#if REVIEW_NET
            // ConfigurationManager.AppSettings is empty on .NET Core.
            foreach ( var oldPasswordKey in Rock.Configuration.RockApp.Current.InitializationSettings.OldPasswordKeys ?? new List<string>() )
            {
                _oldEncryptionKeys.Add( Encryption.HexToByte( oldPasswordKey ) );
            }
#else
            int i = 0;
            passwordKey = ConfigurationManager.AppSettings["OldPasswordKey" + ( i > 0 ? i.ToString() : "" )];
            while ( !string.IsNullOrWhiteSpace( passwordKey ) )
            {
                _oldEncryptionKeys.Add( Encryption.HexToByte( passwordKey ) );
                i++;
                passwordKey = ConfigurationManager.AppSettings["OldPasswordKey" + ( i > 0 ? i.ToString() : "" )];
            }
#endif
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Encodes the password.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="password">The password.</param>
        /// <returns>The encrypted password.</returns>
        public override string EncodePassword( UserLogin user, string password )
        {
            return EncryptPassword( password );
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Authenticates the user based on a request from a third-party provider.  Will set the username and returnUrl values.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="userName">Name of the user.</param>
        /// <param name="returnUrl">The return URL.</param>
        /// <returns></returns>
        /// <exception cref="System.NotImplementedException"></exception>
        public override bool Authenticate( HttpRequest request, out string userName, out string returnUrl )
        {
            throw new NotImplementedException();
        }
#endif

        /// <inheritdoc/>
        public override bool Authenticate( UserLogin user, string password )
        {
            var options = new CredentialAuthenticationOptions
            {
                User = user,
                Password = password
            };

            return Authenticate( options );
        }

#if REVIEW_NETFRAMEWORK
        /// <summary>
        /// Generates the log in URL.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns></returns>
        /// <exception cref="System.NotImplementedException"></exception>
        public override Uri GenerateLoginUrl( HttpRequest request )
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Tests the Http Request to determine if authentication should be tested by this
        /// authentication provider.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns></returns>
        /// <exception cref="System.NotImplementedException"></exception>
        public override bool IsReturningFromAuthentication( HttpRequest request )
        {
            throw new NotImplementedException();
        }
#endif

        /// <summary>
        /// Gets the URL of an image that should be displayed.
        /// </summary>
        /// <returns></returns>
        /// <exception cref="System.NotImplementedException"></exception>
        public override string ImageUrl()
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Changes the password.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="oldPassword">The old password.</param>
        /// <param name="newPassword">The new password.</param>
        /// <param name="warningMessage">The warning message.</param>
        /// <returns>
        /// A <see cref="System.Boolean" /> value that indicates if the password change was successful. <c>true</c> if successful; otherwise <c>false</c>.
        /// </returns>
        /// <exception cref="System.Exception">Cannot change password on external service type</exception>
        public override bool ChangePassword( UserLogin user, string oldPassword, string newPassword, out string warningMessage )
        {
            warningMessage = null;

            if ( !Authenticate( user, oldPassword ) )
            {
                return false;
            }

            SetPassword( user, newPassword );
            return true;
        }

        /// <summary>
        /// Sets the password.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="password">The password.</param>
        public override void SetPassword( UserLogin user, string password )
        {
            user.Password = EncodePassword( user, password );
            user.LastPasswordChangedDateTime = RockDateTime.Now;
            user.IsPasswordChangeRequired = false;
        }

        /// <summary>
        /// Generates the username.
        /// </summary>
        /// <param name="firstName">The first name.</param>
        /// <param name="lastName">The last name.</param>
        /// <param name="tryCount">The try count.</param>
        /// <returns></returns>
        public static string GenerateUsername( string firstName, string lastName, int tryCount = 0 )
        {
            // create username
            string username = ( firstName.Substring( 0, 1 ) + lastName ).ToLower();

            if ( tryCount != 0 )
            {
                username = username + tryCount.ToString();
            }

            // check if username exists
            UserLoginService userService = new UserLoginService( RockApp.Current.CreateRockContext() );
            var loginExists = userService.Queryable().Where( l => l.UserName == username ).Any();
            if ( !loginExists )
            {
                return username;
            }
            else
            {
                return Database.GenerateUsername( firstName, lastName, tryCount + 1 );
            }
        }

        /// <summary>
        /// Determines whether the hash matches the password using the same hash.
        /// </summary>
        /// <param name="hash">The hash.</param>
        /// <param name="password">The password.</param>
        /// <returns>
        ///   <c>true</c> if the hash and hashed password match; otherwise, <c>false</c>.
        /// </returns>
        public bool IsBcryptMatch( string hash, string password )
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify( password, hash );
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Encrypts the string.
        /// </summary>
        /// <param name="valueToEncrypt">The value to encrypt.</param>
        /// <returns></returns>
        public string EncryptString( string valueToEncrypt )
        {
            return EncodeBcrypt( valueToEncrypt );
        }

        #endregion

        #region ICredentialAuthentication Implementation

        /// <inheritdoc/>
        public bool Authenticate( CredentialAuthenticationOptions options )
        {
            try
            {
                if ( AuthenticateBcrypt( options.User, options.Password ) )
                {
                    return true;
                }

                return AuthenticateSha1( options.User, options.Password );
            }
            catch
            {
                return false;
            }
        }

        /// <inheritdoc/>
        public string EncryptPassword( string password )
        {
            return EncodeBcrypt( password );
        }

        #endregion

        #region Private Methods

        private bool AuthenticateBcrypt( UserLogin user, string password )
        {
            try
            {
                var hash = user.Password;
                var currentCost = hash.Substring( 4, 2 ).AsInteger();
                var matches = IsBcryptMatch( hash, password );

                if ( matches && ( currentCost != ( GetAttributeValue( "BCryptCostFactor" ).AsIntegerOrNull() ?? 11 ) ) )
                {
                    SetNewPassword( user, password );
                }

                return matches;
            }
            catch
            {
                return false;
            }
        }

        private bool AuthenticateSha1( UserLogin user, string password )
        {
            try
            {
                if ( EncodeSha1( user.Guid, password, _encryptionKey ) == user.Password )
                {
                    SetNewPassword( user, password );
                    return true;
                }
            }
            catch { }

            foreach ( var encryptionKey in _oldEncryptionKeys )
            {
                try
                {
                    if ( EncodeSha1( user.Guid, password, encryptionKey ) == user.Password )
                    {
                        SetNewPassword( user, password );
                        return true;
                    }
                }
                catch { }
            }

            return false;
        }

        private string EncodeBcrypt( string password )
        {
            var workFactor = ( GetAttributeValue( "BCryptCostFactor" ).AsIntegerOrNull() ?? 11 );
            var salt = BCrypt.Net.BCrypt.GenerateSalt( workFactor );
            return BCrypt.Net.BCrypt.HashPassword( password, salt );
        }

        private string EncodeSha1( Guid userGuid, string password, byte[] encryptionKey )
        {
            var hash = new HMACSHA1();
            hash.Key = encryptionKey;

            var uniqueHash = new HMACSHA1();
            uniqueHash.Key = Encryption.HexToByte( userGuid.ToString().Replace( "-", "" ) );

            return Convert.ToBase64String( uniqueHash.ComputeHash( hash.ComputeHash( Encoding.Unicode.GetBytes( password ) ) ) );
        }

        private UserLogin SetNewPassword( UserLogin user, string rawPassword )
        {
            string hash = EncodeBcrypt( rawPassword );
            if ( hash == null )
            {
                throw new NotImplementedException( "Could not generate hash from password." );
            }

            using ( var context = RockApp.Current.CreateRockContext() )
            {
                var userService = new UserLoginService( context );
                var contextUser = userService.Get( user.Id );
                contextUser.Password = hash;
                context.SaveChanges();
                return contextUser;
            }
        }

        #endregion
    }
}