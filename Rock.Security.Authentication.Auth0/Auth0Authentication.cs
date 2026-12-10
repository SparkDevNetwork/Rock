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
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Net;
using System.Web;

using RestSharp;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security.Authentication.ExternalRedirectAuthentication;
using Rock.Web.Cache;

namespace Rock.Security.Authentication.Auth0
{
    /// <summary>
    ///
    /// </summary>
    /// <seealso cref="Rock.Security.AuthenticationComponent" />
    [Description( "Auth0 Authentication Provider" )]
    [Export( typeof( AuthenticationComponent ) )]
    [ExportMetadata( "ComponentName", "Auth0" )]

    [TextField( "Tenant Domain",
        Description = "The tenant domain of your Auth0 application.",
        Key = AttributeKey.ClientDomain,
        Order = 0 )]

    [TextField( "Custom Domain",
        Description = "If utilizing a custom domain in your Auth0 application, set that here.",
        Key = AttributeKey.CustomDomain,
        IsRequired = false,
        Order = 1 )]

    [TextField( "Client ID",
        Description = "The Auth0 Client ID.",
        Key = AttributeKey.ClientID,
        Order = 2 )]

    [EncryptedTextField( "Client Secret",
        Description = "The Auth0 Client Secret.",
        IsPassword = true,
        Key = AttributeKey.ClientSecret,
        Order = 3 )]

    [TextField( "Login Button Text",
        Description = "The text shown on the log in button.",
        Key = AttributeKey.LoginButtonText,
        DefaultValue = "Auth0 Login",
        IsRequired = false,
        Order = 4 )]

    [TextField( "Login Button CSS Class",
        Description = "The CSS class applied to the log in button.",
        Key = AttributeKey.LoginButtonCSSClass,
        IsRequired = false,
        Order = 5 )]

    [DefinedValueField( "Connection Status",
        Key = AttributeKey.ConnectionStatus,
        Description = "The connection status that should be used when adding new people.",
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_CONNECTION_STATUS,
        IsRequired = false,
        AllowMultiple = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_VISITOR,
        Order = 6 )]


    [DefinedValueField( "Record Status",
        Key = AttributeKey.RecordStatus,
        Description = "The record status that should be used when adding new people.",
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_RECORD_STATUS,
        IsRequired = false,
        AllowMultiple = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING,
        Order = 7 )]

    [BooleanField( "Require Verified Email",
        Key = AttributeKey.RequireVerifiedEmail,
        Description = "When enabled, a first sign-in is matched to an existing person only if Auth0 reports the email address as verified. Otherwise a new person is created. Disable this only if every email address in your Auth0 tenant is verified by other means.",
        DefaultBooleanValue = true,
        Order = 8 )]

    [Rock.SystemGuid.EntityTypeGuid( "9D2EDAC7-1051-40A1-BE28-32C0ABD1B28F" )]
    public class Auth0Authentication : AuthenticationComponent, IExternalRedirectAuthentication
    {
        #region Keys

        private static class AttributeKey
        {
            public const string ClientDomain = "ClientDomain";
            public const string CustomDomain = "CustomDomain";
            public const string ClientID = "ClientID";
            public const string ClientSecret = "ClientSecret";
            public const string LoginButtonText = "LoginButtonText";
            public const string LoginButtonCSSClass = "LoginButtonCSSClass";
            public const string ConnectionStatus = "ConnectionStatus";
            public const string RecordStatus = "RecordStatus";
            public const string RequireVerifiedEmail = "RequireVerifiedEmail";
        }

        #endregion

        /// <summary>
        /// Gets the type of the service.
        /// </summary>
        /// <value>
        /// The type of the service.
        /// </value>
        public override AuthenticationServiceType ServiceType => AuthenticationServiceType.External;

        /// <summary>
        /// Determines if user is directed to another site (i.e. Facebook, Gmail, Twitter, etc) to confirm approval of using
        /// that site's credentials for authentication.
        /// </summary>
        /// <value>
        /// The requires remote authentication.
        /// </value>
        public override bool RequiresRemoteAuthentication => true;

        /// <summary>
        /// Tests the Http Request to determine if authentication should be tested by this
        /// authentication provider.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns></returns>
        public override bool IsReturningFromAuthentication( System.Web.HttpRequest request )
        {
            return IsReturningFromExternalAuthentication( request.QueryString.ToSimpleQueryStringDictionary() );
        }

        /// <summary>
        /// Generates the login URL.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns></returns>
        public override Uri GenerateLoginUrl( HttpRequest request )
        {
            return GenerateExternalLoginUrl( GetRedirectUrl( request ), request.QueryString["returnurl"] );
        }

        /// <summary>
        /// Authenticates the user based on a request from a third-party provider.  Will set the username and returnUrl values.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="userName">Name of the user.</param>
        /// <param name="returnUrl">The return URL.</param>
        /// <returns></returns>
        public override bool Authenticate( HttpRequest request, out string userName, out string returnUrl )
        {
            var options = new ExternalRedirectAuthenticationOptions
            {
                RedirectUrl = GetRedirectUrl( request ),
                Parameters = request.QueryString.ToSimpleQueryStringDictionary()
            };

            var result = Authenticate( options );

            userName = result.UserName;
            returnUrl = result.ReturnUrl;

            return result.IsAuthenticated;
        }

        /// <summary>
        /// Creates or Finds a Person and UserLogin record, and returns the userLogin.UserName
        /// </summary>
        /// <param name="auth0UserInfo">The auth0 user information.</param>
        /// <param name="personConnectionStatusValueId">The person connection status identifier to use when creating a new person.</param>
        /// <param name="personRecordStatusValueId">The person record status identifier to use when creating a new person.</param>
        /// <returns></returns>
        public static string GetAuth0UserName( Auth0UserInfo auth0UserInfo, int? personConnectionStatusValueId = null, int? personRecordStatusValueId = null )
        {
            return GetAuth0UserName( auth0UserInfo, personConnectionStatusValueId, personRecordStatusValueId, true );
        }

        /// <summary>
        /// Creates or Finds a Person and UserLogin record, and returns the userLogin.UserName
        /// </summary>
        /// <param name="auth0UserInfo">The auth0 user information.</param>
        /// <param name="personConnectionStatusValueId">The person connection status identifier to use when creating a new person.</param>
        /// <param name="personRecordStatusValueId">The person record status identifier to use when creating a new person.</param>
        /// <param name="requireVerifiedEmail">If <c>true</c>, a first sign-in is only linked to an existing person when Auth0 reports the email as verified.</param>
        /// <returns></returns>
        public static string GetAuth0UserName( Auth0UserInfo auth0UserInfo, int? personConnectionStatusValueId, int? personRecordStatusValueId, bool requireVerifiedEmail )
        {
            string username = string.Empty;

            string userName = "AUTH0_" + auth0UserInfo.sub;
            UserLogin user = null;

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                // Query for an existing user
                var userLoginService = new UserLoginService( rockContext );
                user = userLoginService.GetByUserName( userName );

                // If no user was found, see if we can find a match in the person table
                if ( user == null )
                {
                    // Get name/email from auth0 userinfo
                    string lastName = auth0UserInfo.family_name?.Trim()?.FixCase();
                    string firstName = auth0UserInfo.given_name?.Trim()?.FixCase();
                    string nickName = auth0UserInfo.nickname?.Trim()?.FixCase();
                    string email = auth0UserInfo.email;

                    Person person = null;

                    /*
                        10/19/2026 - MSE

                        An email that Auth0 has not verified is not proof that the caller owns
                        the matched record, so only look for an existing person when Auth0 reports
                        the email as verified (unless an admin turned off Require Verified Email).
                        Otherwise a new pending person is created below.

                        Reason: Link a first sign-in to an existing person only by a verified email.
                    */

                    // If person had an email, get the first person with the same name and email address.
                    if ( !string.IsNullOrWhiteSpace( email ) && ( auth0UserInfo.email_verified || !requireVerifiedEmail ) )
                    {
                        var personService = new PersonService( rockContext );
                        person = personService.FindPerson( firstName, lastName, email, true );
                    }

                    var personRecordTypeId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() ).Id;

                    if( !personRecordStatusValueId.HasValue )
                    {
                        personRecordStatusValueId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING.AsGuid() ).Id;
                    }

                    if( !personConnectionStatusValueId.HasValue )
                    {
                        personConnectionStatusValueId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_VISITOR.AsGuid() ).Id;
                    }
                    
                    rockContext.WrapTransaction( () =>
                    {
                        if ( person == null )
                        {
                            person = new Person();
                            person.IsSystem = false;
                            person.RecordTypeValueId = personRecordTypeId;
                            person.RecordStatusValueId = personRecordStatusValueId;
                            person.ConnectionStatusValueId = personConnectionStatusValueId;
                            person.FirstName = firstName;
                            person.LastName = lastName;
                            person.Email = email;
                            person.IsEmailActive = true;
                            person.EmailPreference = EmailPreference.EmailAllowed;
                            if ( auth0UserInfo.gender == "male" )
                            {
                                person.Gender = Gender.Male;
                            }
                            else if ( auth0UserInfo.gender == "female" )
                            {
                                person.Gender = Gender.Female;
                            }
                            else
                            {
                                person.Gender = Gender.Unknown;
                            }

                            if ( person != null )
                            {
                                PersonService.SaveNewPerson( person, rockContext, null, false );
                            }
                        }

                        if ( person != null )
                        {
                            int typeId = EntityTypeCache.Get( typeof( Auth0Authentication ) ).Id;
                            user = UserLoginService.Create( rockContext, person, AuthenticationServiceType.External, typeId, userName, "auth0", true );
                            user.ForeignKey = auth0UserInfo.sub;
                        }
                    } );
                }

                if ( user != null )
                {
                    username = user.UserName;

                    if ( user.PersonId.HasValue )
                    {
                        var personService = new PersonService( rockContext );
                        var person = personService.Get( user.PersonId.Value );
                        if ( person != null )
                        {
                            // If person does not have a photo, try to get the photo return with auth0
                            if ( !person.PhotoId.HasValue && !string.IsNullOrWhiteSpace( auth0UserInfo.picture ) )
                            {
                                // Download the photo from the url provided
                                if ( Rock.Net.RemoteImageDownloader.TryDownloadImage( auth0UserInfo.picture, out var bytes, out var mimeType, out var fileExtension ) )
                                {
                                    // Create and save the image
                                    BinaryFileType fileType = new BinaryFileTypeService( rockContext ).Get( Rock.SystemGuid.BinaryFiletype.PERSON_IMAGE.AsGuid() );
                                    if ( fileType != null )
                                    {
                                        var binaryFileService = new BinaryFileService( rockContext );
                                        var binaryFile = new BinaryFile();
                                        binaryFileService.Add( binaryFile );
                                        binaryFile.IsTemporary = false;
                                        binaryFile.BinaryFileType = fileType;
                                        binaryFile.MimeType = mimeType;
                                        binaryFile.FileName = user.Person.NickName + user.Person.LastName + "." + fileExtension;
                                        binaryFile.FileSize = bytes.Length;
                                        binaryFile.ContentStream = new System.IO.MemoryStream( bytes );

                                        rockContext.SaveChanges();

                                        person.PhotoId = binaryFile.Id;
                                        rockContext.SaveChanges();
                                    }
                                }
                            }
                        }
                    }
                }

                return username;
            }
        }

        /// <summary>
        /// Gets the log in button CSS class.
        /// </summary>
        /// <value>
        /// The log in button CSS class.
        /// </value>
        public override string LoginButtonCssClass => this.GetAttributeValue( AttributeKey.LoginButtonCSSClass ); 

        /// <summary>
        /// Gets the log in button text.
        /// </summary>
        /// <value>
        /// The log in button text.
        /// </value>
        public override string LoginButtonText => this.GetAttributeValue( AttributeKey.LoginButtonText );

        /// <summary>
        /// Gets the redirect URL.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns></returns>
        private string GetRedirectUrl( HttpRequest request )
        {
            Uri uri = new Uri( request.UrlProxySafe().ToString() );
            return uri.Scheme + "://" + uri.GetComponents( UriComponents.HostAndPort, UriFormat.UriEscaped ) + uri.LocalPath;
        }

        /// <summary>
        /// Gets a value indicating whether [supports change password].
        /// </summary>
        /// <value>
        /// <c>true</c> if [supports change password]; otherwise, <c>false</c>.
        /// </value>
        public override bool SupportsChangePassword => false;

        /// <summary>
        /// Authenticates the user based on user name and password
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="password">The password.</param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public override bool Authenticate( UserLogin user, string password )
        {
            // don't implement
            throw new NotImplementedException();
        }

        /// <summary>
        /// Changes the password.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="oldPassword">The old password.</param>
        /// <param name="newPassword">The new password.</param>
        /// <param name="warningMessage">The warning message.</param>
        /// <returns></returns>
        public override bool ChangePassword( UserLogin user, string oldPassword, string newPassword, out string warningMessage )
        {
            warningMessage = "not supported";
            return false;
        }

        /// <summary>
        /// Encodes the password.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="password">The password.</param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public override string EncodePassword( UserLogin user, string password )
        {
            // don't implement
            throw new NotImplementedException();
        }

        /// <summary>
        /// Gets the URL of an image that should be displayed.
        /// </summary>
        /// <returns></returns>
        public override string ImageUrl()
        {
            // no image
            return string.Empty;
        }

        /// <summary>
        /// Sets the password.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="password">The password.</param>
        /// <exception cref="NotImplementedException"></exception>
        public override void SetPassword( UserLogin user, string password )
        {
            // don't implement
            throw new NotImplementedException();
        }
        #region IExternalRedirectAuthentication Implementation

        /// <inheritdoc/>
        public ExternalRedirectAuthenticationResult Authenticate( ExternalRedirectAuthenticationOptions options )
        {
            var authDomain = this.GetAttributeValue( AttributeKey.ClientDomain );
            var customDomain = this.GetAttributeValue( AttributeKey.CustomDomain );

            var clientId = this.GetAttributeValue( AttributeKey.ClientID );

            // A plain text value is still stored until start-up encrypts it.
            var storedClientSecret = this.GetAttributeValue( AttributeKey.ClientSecret );
            var clientSecret = Rock.Security.Encryption.DecryptString( storedClientSecret ) ?? storedClientSecret;

            var result = new ExternalRedirectAuthenticationResult
            {
                UserName = string.Empty
            };

            if ( !ExternalRedirectStateCookie.TryValidate( "Auth0", options.Parameters.GetValueOrNull( "state" ), out var returnUrl, out _ ) )
            {
                return result;
            }

            result.ReturnUrl = returnUrl;

            // If there is a custom domain set, use that instead of the
            // tenant domain.
            string requestDomain = customDomain.IsNullOrWhiteSpace() ? authDomain : customDomain;

            // see: https://auth0.com/docs/api/authentication#support
            var restClient = new RestClient( $"https://{requestDomain}" );
            var authTokenRequest = new RestRequest( "oauth/token", Method.POST );
            var authTokenRequestBody = new
            {
                grant_type = "authorization_code",
                client_id = clientId,
                client_secret = clientSecret,
                code = options.Parameters.GetValueOrNull( "code" ),
                redirect_uri = options.RedirectUrl
            };

            authTokenRequest.AddJsonBody( authTokenRequestBody );

            var authTokenRestResponse = restClient.Execute( authTokenRequest );

            if ( authTokenRestResponse.StatusCode == HttpStatusCode.OK )
            {
                Auth0TokenResponse authTokenResponse = authTokenRestResponse.Content.FromJsonOrNull<Auth0TokenResponse>();
                if ( authTokenResponse != null )
                {
                    var userInfoRequest = new RestRequest( $"userinfo?access_token={authTokenResponse.access_token}", Method.GET );
                    var userInfoRestResponse = restClient.Execute( userInfoRequest );
                    if ( userInfoRestResponse.StatusCode == HttpStatusCode.OK )
                    {
                        Auth0UserInfo auth0UserInfo = userInfoRestResponse.Content.FromJsonOrNull<Auth0UserInfo>();

                        var managementTokenRequest = new RestRequest( "oauth/token", Method.POST );
                        var managementTokenRequestBody = new
                        {
                            grant_type = "client_credentials",
                            client_id = clientId,
                            client_secret = clientSecret,

                            // The audience value should always use the tenant domain, not the custom domain.
                            audience = $"https://{authDomain}/api/v2/"
                        };

                        managementTokenRequest.AddJsonBody( managementTokenRequestBody );

                        var managementTokenRestResponse = restClient.Execute( managementTokenRequest );
                        if ( managementTokenRestResponse.StatusCode == HttpStatusCode.OK )
                        {
                            Auth0TokenResponse managementTokenResponse = managementTokenRestResponse.Content.FromJsonOrNull<Auth0TokenResponse>();
                            var managementUserLookupRequest = new RestRequest( $"api/v2/users/{auth0UserInfo.sub}", Method.GET );
                            managementUserLookupRequest.AddHeader( "authorization", $"Bearer {managementTokenResponse?.access_token}" );
                            var managementUserLookupResponse = restClient.Execute( managementUserLookupRequest );

                            if ( managementUserLookupResponse.StatusCode == HttpStatusCode.OK )
                            {
                                // if we were able to look up the user using the management api, fill in null given_name from user_metadata or app_metadata;
                                var managementUserInfo = managementUserLookupResponse.Content.FromJsonOrNull<Auth0ManagementUserInfo>();

                                if ( managementUserInfo != null )
                                {
                                    if ( auth0UserInfo.given_name == null )
                                    {
                                        auth0UserInfo.given_name = managementUserInfo.user_metadata?.given_name ?? managementUserInfo.app_metadata?.given_name;

                                        // if we had to get given_name from user_metadata/app_metadata, then the nickname that we got back might not be correct, so just have it be given_name
                                        auth0UserInfo.nickname = auth0UserInfo.given_name;
                                    }

                                    if ( auth0UserInfo.family_name == null )
                                    {
                                        auth0UserInfo.family_name = managementUserInfo.user_metadata?.family_name ?? managementUserInfo.app_metadata?.family_name;
                                    }
                                }
                            }
                        }

                        var personConnectionStatusValueGuid = this.GetAttributeValue( AttributeKey.ConnectionStatus ).AsGuidOrNull();
                        var personRecordStatusValueGuid = this.GetAttributeValue( AttributeKey.RecordStatus ).AsGuidOrNull();

                        int? personConnectionStatusValueId = null;
                        int? personRecordStatusValueId = null;

                        if( personConnectionStatusValueGuid.HasValue )
                        {
                            personConnectionStatusValueId = DefinedValueCache.Get( personConnectionStatusValueGuid.Value ).Id;
                        }

                        if( personRecordStatusValueGuid.HasValue )
                        {
                            personRecordStatusValueId = DefinedValueCache.Get( personRecordStatusValueGuid.Value ).Id;
                        }

                        var requireVerifiedEmail = this.GetAttributeValue( AttributeKey.RequireVerifiedEmail ).AsBooleanOrNull() ?? true;

                        result.UserName = GetAuth0UserName( auth0UserInfo, personConnectionStatusValueId, personRecordStatusValueId, requireVerifiedEmail );
                        result.IsAuthenticated = true;
                    }
                }
            }

            return result;
        }

        /// <inheritdoc/>
        public Uri GenerateExternalLoginUrl( string externalProviderReturnUrl, string successfulAuthenticationRedirectUrl )
        {
            // see: https://auth0.com/docs/api/authentication#support
            successfulAuthenticationRedirectUrl = successfulAuthenticationRedirectUrl ?? System.Web.Security.FormsAuthentication.DefaultUrl;
            var state = ExternalRedirectStateCookie.Start( "Auth0", successfulAuthenticationRedirectUrl );
            var authDomain = this.GetAttributeValue( AttributeKey.ClientDomain );
            var customDomain = this.GetAttributeValue( AttributeKey.CustomDomain );

            // If there is a custom domain set, use that instead of the
            // tenant domain.
            string requestDomain = customDomain.IsNullOrWhiteSpace() ? authDomain : customDomain;

            var scope = HttpUtility.UrlEncode( "openid profile email phone_number birthdate" );
            var audience = $"https://{authDomain}/userinfo";
            var clientId = this.GetAttributeValue( AttributeKey.ClientID );

            var authorizeUrl = $"https://{requestDomain}/authorize?response_type=code&scope={scope}&audience={audience}&client_id={clientId}&redirect_uri={Uri.EscapeDataString( externalProviderReturnUrl )}&state={Uri.EscapeDataString( state )}";

            return new Uri( authorizeUrl );
        }

        /// <inheritdoc/>
        public bool IsReturningFromExternalAuthentication( IDictionary<string, string> parameters )
        {
            return !string.IsNullOrWhiteSpace( parameters.GetValueOrNull( "code" ) )
                && !string.IsNullOrWhiteSpace( parameters.GetValueOrNull( "state" ) );
        }

        #endregion
    }
}
