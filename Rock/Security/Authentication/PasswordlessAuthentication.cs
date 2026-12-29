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
using System.Data.Entity;
using System.Linq;
using System.Web;

using Rock.Communication;
using Rock.Configuration;
using Rock.Data;
using Rock.Lava;
using Rock.Model;
using Rock.Security.Authentication.OneTimePasscode;
using Rock.Security.Authentication.Passwordless;
using Rock.Utility.Enums;
using Rock.Web.Cache;

namespace Rock.Security.Authentication
{
    /// <summary>
    /// Authenticates a user using Google
    /// </summary>
    /// <seealso cref="Rock.Security.AuthenticationComponent" />
    [Description( "Passwordless Authentication Provider" )]
    [Export( typeof( AuthenticationComponent ) )]
    [ExportMetadata( "ComponentName", "Passwordless Authentication" )]

    [SystemGuid.EntityTypeGuid( SystemGuid.EntityType.AUTHENTICATION_PASSWORDLESS )]
    internal class PasswordlessAuthentication : AuthenticationComponent, IOneTimePasscodeAuthentication
    {
        /// <summary>
        /// The purpose used when encrypting the passwordless authentication state.
        /// </summary>
        private const string AuthenticationStateEncryptionPurpose = "Rock.Security.PasswordlessAuthenticationState";

        /// <summary>
        /// The purpose used when encrypting the passwordless matching person state.
        /// </summary>
        private const string MatchingPersonStateEncryptionPurpose = "Rock.Security.PasswordlessMatchingPersonState";

        /// <inheritdoc/>
        public override bool RequiresRemoteAuthentication
        {
            get
            {
                return false;
            }
        }

        /// <inheritdoc/>
        public override AuthenticationServiceType ServiceType
        {
            get
            {
                // This must be external to allow passwordless UserLogins.
                return AuthenticationServiceType.External;
            }
        }

        /// <inheritdoc/>
        public override bool SupportsChangePassword
        {
            get
            {
                return false;
            }
        }

        /// <inheritdoc/>
        public override bool Authenticate( UserLogin user, string password )
        {
            throw new NotImplementedException();
        }

#if REVIEW_NETFRAMEWORK
        /// <inheritdoc/>
        public override bool Authenticate( HttpRequest request, out string userName, out string returnUrl )
        {
            throw new NotImplementedException();
        }
#endif

        /// <inheritdoc/>
        public override bool ChangePassword( UserLogin user, string oldPassword, string newPassword, out string warningMessage )
        {
            throw new NotImplementedException();
        }

        /// <inheritdoc/>
        public override string EncodePassword( UserLogin user, string password )
        {
            throw new NotImplementedException();
        }

#if REVIEW_NETFRAMEWORK
        /// <inheritdoc/>
        public override Uri GenerateLoginUrl( HttpRequest request )
        {
            throw new NotImplementedException();
        }
#endif

        /*
            12/10/2026 - JPH

            Wrong codes are counted per code request. An attempt is counted
            before the code is compared, in the same step as the limit check,
            so a burst of parallel guesses cannot go over the limit. A correct
            code gives its attempt back. Counts are kept in memory on each web
            node, so the code request is also ended in the database once the
            limit is reached, which makes every node refuse it. Until then each
            node counts on its own, and a count lost to a restart or cache
            clear starts over, so this is not a hard limit across a web farm.

            Reason: Prevent passwordless sign-in codes from being guessed by brute force.
        */
        /// <summary>
        /// Limits the number of wrong codes that can be entered for a single
        /// passwordless code request, or for a single confirmation code emailed
        /// by the Account Entry block to an existing person.
        /// </summary>
        internal static class AttemptLimiter
        {
            /// <summary>
            /// The rate limiter key shared by every passwordless code request.
            /// </summary>
            private const string Key = "passwordless-code-failures";

            /// <summary>
            /// The maximum number of wrong codes allowed for a single code request.
            /// </summary>
            internal const int MaxFailuresPerChallenge = 5;

            /// <summary>
            /// Checks whether another code attempt is allowed for the code request
            /// and, if it is, counts it as a wrong code in the same step. Call this
            /// before comparing the code.
            /// </summary>
            /// <param name="challengeKey">The key from <see cref="GetChallengeKey(PasswordlessAuthenticationState)"/> or <see cref="GetConfirmationChallengeKey(PasswordlessAuthenticationState)"/>.</param>
            /// <param name="codeLifetime">How long the code is valid, which is how long its count is kept.</param>
            /// <returns><c>true</c> if the attempt is allowed; <c>false</c> if too many wrong codes have been entered.</returns>
            internal static bool TryReserveAttempt( string challengeKey, TimeSpan codeLifetime )
            {
                return RateLimiterCache.TryRecordAction( Key, challengeKey, codeLifetime, MaxFailuresPerChallenge );
            }

            /// <summary>
            /// Gives back an attempt counted by <see cref="TryReserveAttempt(string, TimeSpan)"/>
            /// for a code that was correct.
            /// </summary>
            /// <param name="challengeKey">The key the attempt was counted under.</param>
            internal static void ReleaseAttempt( string challengeKey )
            {
                RateLimiterCache.ReleaseAction( Key, challengeKey );
            }

            /// <summary>
            /// Determines whether the code request has used up all of its allowed wrong codes.
            /// </summary>
            /// <param name="challengeKey">The key the attempts were counted under.</param>
            /// <returns><c>true</c> if no more code attempts are allowed; otherwise <c>false</c>.</returns>
            internal static bool IsLimitReached( string challengeKey )
            {
                return RateLimiterCache.IsActionLimitReached( Key, challengeKey );
            }

            /// <summary>
            /// Clears the wrong codes counted for the code request. Call this after
            /// a successful sign in.
            /// </summary>
            /// <param name="challengeKey">The key the attempts were counted under.</param>
            internal static void Reset( string challengeKey )
            {
                RateLimiterCache.ResetAction( Key, challengeKey );
            }

            /// <summary>
            /// Gets the key that identifies the passwordless code request. It is a
            /// hash, so the email address or phone number is never used as a cache key.
            /// </summary>
            /// <param name="state">The passwordless authentication state.</param>
            /// <returns>The key to count attempts under.</returns>
            internal static string GetChallengeKey( PasswordlessAuthenticationState state )
            {
                return GetHash( $"{state.UniqueIdentifier}|{state.CodeIssueDate.Ticks}" );
            }

            /// <summary>
            /// Gets the key that identifies the confirmation code emailed to an
            /// existing person by the Account Entry block.
            /// </summary>
            /// <param name="state">The passwordless authentication state that holds the confirmation code.</param>
            /// <returns>The key to count attempts under.</returns>
            internal static string GetConfirmationChallengeKey( PasswordlessAuthenticationState state )
            {
                return GetHash( $"confirmation|{state.ConfirmationPersonId}|{state.ConfirmationCodeIssueDate?.Ticks}" );
            }

            /// <summary>
            /// Gets the SHA-256 hash of the value as a hexadecimal string.
            /// </summary>
            /// <param name="value">The value to hash.</param>
            /// <returns>The hash.</returns>
            private static string GetHash( string value )
            {
                using ( var sha256 = System.Security.Cryptography.SHA256.Create() )
                {
                    var bytes = sha256.ComputeHash( System.Text.Encoding.UTF8.GetBytes( value ) );

                    return BitConverter.ToString( bytes ).Replace( "-", string.Empty );
                }
            }
        }

        /// <summary>
        /// Gets the decrypted passwordless authentication state from <paramref name="state"/>.
        /// </summary>
        /// <param name="state">The state to decrypt.</param>
        /// <returns>The decrypted state.</returns>
        internal static PasswordlessAuthenticationState GetDecryptedAuthenticationState( string state )
        {
            return Encryption.DecryptStringForPurpose( state, AuthenticationStateEncryptionPurpose )?.FromJsonOrNull<PasswordlessAuthenticationState>();
        }

        /// <summary>
        /// Gets the encrypted authentication state.
        /// </summary>
        /// <param name="state">The passwordless authentication state.</param>
        /// <returns>The encrypted authentication state.</returns>
        internal static string GetEncryptedAuthenticationState( PasswordlessAuthenticationState state )
        {
            /*
                10/7/2026 - MSE

                The state holds one-time passcodes, so it is encrypted with a
                key that is only used for this state.

                Reason: Keep the passwordless state private.
            */
            return Encryption.EncryptStringForPurpose( state?.ToJson(), AuthenticationStateEncryptionPurpose );
        }

        /// <summary>
        /// Gets the passwordless username given a <paramref name="userIdentifier"/>.
        /// </summary>
        /// <param name="userIdentifier">The user identifier to use when generating the passwordless username.</param>
        /// <returns>The passwordless username.</returns>
        public static string GetUsername( string userIdentifier )
        {
            return $"PASSWORDLESS_{userIdentifier}";
        }

        /// <inheritdoc/>
        public override string ImageUrl()
        {
            throw new NotImplementedException();
        }

#if REVIEW_NETFRAMEWORK
        /// <inheritdoc/>
        public override bool IsReturningFromAuthentication( HttpRequest request )
        {
            throw new NotImplementedException();
        }
#endif

        /// <inheritdoc/>
        public override void SetPassword( UserLogin user, string password )
        {
            throw new NotImplementedException();
        }

        #region IOneTimePasscodeAuthentication Implementation

        /// <inheritdoc/>
        public OneTimePasscodeAuthenticationResult Authenticate( OneTimePasscodeAuthenticationOptions options )
        {
            var state = options?.State.IsNullOrWhiteSpace() == false ? GetDecryptedAuthenticationState( options.State ) : null;

            if ( state == null )
            {
                return new OneTimePasscodeAuthenticationResult
                {
                    ErrorMessage = "Code invalid or expired",
                    State = options?.State
                };
            }

            var challengeKey = AttemptLimiter.GetChallengeKey( state );

            if ( !AttemptLimiter.TryReserveAttempt( challengeKey, state.CodeLifetime ) )
            {
                // Ends it again in case ending it on the last allowed wrong code failed.
                EndRemoteAuthenticationSession( state );

                return new OneTimePasscodeAuthenticationResult
                {
                    ErrorMessage = "Too many incorrect codes. Please request a new code.",
                    State = options.State,
                    UniqueIdentifier = state.UniqueIdentifier
                };
            }

            if ( !IsRequestValid( options, out _ ) )
            {
                // The last allowed wrong code ends the code request, so every web node refuses it from now on.
                if ( AttemptLimiter.IsLimitReached( challengeKey ) )
                {
                    EndRemoteAuthenticationSession( state );
                }

                return new OneTimePasscodeAuthenticationResult
                {
                    ErrorMessage = "Code invalid or expired",
                    State = options.State,
                    UniqueIdentifier = state.UniqueIdentifier
                };
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( !IsOneTimePasscodeValid( rockContext, state, out var remoteAuthenticationSession ) )
                {
                    return new OneTimePasscodeAuthenticationResult
                    {
                        ErrorMessage = "Code is invalid",
                        State = options.State,
                        UniqueIdentifier = state.UniqueIdentifier
                    };
                }

                // A correct code is not a wrong guess, so it gives its attempt back.
                AttemptLimiter.ReleaseAttempt( challengeKey );

                var user = GetExistingPasswordlessUser( rockContext, state.UniqueIdentifier );

                OneTimePasscodeAuthenticationResult result;

                if ( user != null )
                {
                    result = AuthenticateExistingPasswordlessUser( rockContext, options, remoteAuthenticationSession, user );
                }
                else
                {
                    result = AuthenticateNewPasswordlessUser( rockContext, options, state, remoteAuthenticationSession );
                }

                if ( result.IsAuthenticated )
                {
                    AttemptLimiter.Reset( challengeKey );
                }

                // Append the attempted unique identifier to all results so failures properly identify the individual.
                result.UniqueIdentifier = state.UniqueIdentifier;

                return result;
            }
        }

        /// <summary>
        /// Sends a one time passcode (OTP) via email or SMS.
        /// </summary>
        /// <param name="sendOneTimePasscodeOptions">The OTP options.</param>
        /// <param name="rockContext">The Rock context.</param>
        /// <returns>A result containing the encrypted passwordless state, if successful.</returns>
        public SendOneTimePasscodeResult SendOneTimePasscode( SendOneTimePasscodeOptions sendOneTimePasscodeOptions, RockContext rockContext )
        {
            if ( !IsRequestValid( sendOneTimePasscodeOptions ) )
            {
                return new SendOneTimePasscodeResult
                {
                    IsSuccessful = false,
                    ErrorMessage = "Please provide Email or Phone for passwordless login.",
                    State = null
                };
            }

            // The address pattern allows braces and pipes, so IsValid alone
            // still lets a Lava output expression through.
            var isEmailRequested = sendOneTimePasscodeOptions.ShouldSendEmailCode || sendOneTimePasscodeOptions.ShouldSendEmailLink;
            if ( isEmailRequested && ( sendOneTimePasscodeOptions.Email.IsLavaTemplate() || !EmailAddressFieldValidator.IsValid( sendOneTimePasscodeOptions.Email ) ) )
            {
                return new SendOneTimePasscodeResult
                {
                    IsSuccessful = false,
                    ErrorMessage = "Please provide a valid email address.",
                    State = null
                };
            }

            var securitySettings = new SecuritySettingsService().SecuritySettings;

            var passwordlessSystemCommunication = new SystemCommunicationService( rockContext ).Get( securitySettings.PasswordlessConfirmationCommunicationTemplateGuid );

            if ( passwordlessSystemCommunication.IsActive == false )
            {
                return new SendOneTimePasscodeResult
                {
                    IsSuccessful = false,
                    ErrorMessage = "The Passwordless Login Confirmation system communication needs to be active to use passwordless login.",
                    State = null
                };
            }

            var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );

            if ( sendOneTimePasscodeOptions.ShouldSendSmsCode )
            {
                var uniqueIdentifier = PhoneNumber.CleanNumber( sendOneTimePasscodeOptions.PhoneNumber );
                var codeIssueDate = RockDateTime.Now;
                var remoteAuthenticationSession = remoteAuthenticationSessionService.StartRemoteAuthenticationSession( sendOneTimePasscodeOptions.IpAddress, securitySettings.PasswordlessSignInDailyIpThrottle, uniqueIdentifier, codeIssueDate, sendOneTimePasscodeOptions.OtpLifetime );

                var state = new PasswordlessAuthenticationState
                {
                    Code = remoteAuthenticationSession.Code,
                    CodeIssueDate = codeIssueDate,
                    CodeLifetime = sendOneTimePasscodeOptions.OtpLifetime,
                    Email = sendOneTimePasscodeOptions.Email,
                    PhoneNumber = sendOneTimePasscodeOptions.PhoneNumber,
                    UniqueIdentifier = uniqueIdentifier,
                };

                var smsMessage = new RockSMSMessage( passwordlessSystemCommunication )
                {
                    CreateCommunicationRecord = false
                };

                smsMessage.SetRecipients(
                    new List<RockSMSMessageRecipient>
                    {
                        RockSMSMessageRecipient.CreateAnonymous(
                            sendOneTimePasscodeOptions.PhoneNumber,
                            CombineMergeFields(
                                sendOneTimePasscodeOptions.CommonMergeFields,
                                new Dictionary<string, object>
                                {
                                    { "Code", state.Code }
                                } ) )
                    } );

                List<string> errorMessages;
                if ( smsMessage.Send( out errorMessages ) )
                {
                    rockContext.SaveChanges();

                    return new SendOneTimePasscodeResult()
                    {
                        IsSuccessful = true,
                        ErrorMessage = null,
                        State = GetEncryptedAuthenticationState( state )
                    };
                }
                else
                {
                    var errorMessage = "Unable to send confirmation code. Make sure to use a mobile phone that can receive text messages.";
                    if ( errorMessages?.Count() == 1 && errorMessages.First().Contains( TransportComponent.UnsubscribedSmsRecipientMessage ) )
                    {
                        errorMessage = $"We're unable to send a confirmation code to the number provided. {errorMessages.First()}";
                    }

                    return new SendOneTimePasscodeResult()
                    {
                        IsSuccessful = false,
                        ErrorMessage = errorMessage,
                        State = null
                    };
                }
            }

            if ( sendOneTimePasscodeOptions.ShouldSendEmailCode || sendOneTimePasscodeOptions.ShouldSendEmailLink )
            {
                var uniqueIdentifier = sendOneTimePasscodeOptions.Email;
                var codeIssueDate = RockDateTime.Now;
                var remoteAuthenticationSession = remoteAuthenticationSessionService.StartRemoteAuthenticationSession( sendOneTimePasscodeOptions.IpAddress, securitySettings.PasswordlessSignInDailyIpThrottle, uniqueIdentifier, codeIssueDate, sendOneTimePasscodeOptions.OtpLifetime );

                var state = new PasswordlessAuthenticationState
                {
                    Code = remoteAuthenticationSession.Code,
                    CodeIssueDate = codeIssueDate,
                    CodeLifetime = sendOneTimePasscodeOptions.OtpLifetime,
                    Email = sendOneTimePasscodeOptions.Email,
                    PhoneNumber = sendOneTimePasscodeOptions.PhoneNumber,
                    UniqueIdentifier = uniqueIdentifier,
                };

                var encryptedState = GetEncryptedAuthenticationState( state );

                var emailMessage = new RockEmailMessage( passwordlessSystemCommunication )
                {
                    CreateCommunicationRecord = false
                };

                var isExistingPerson = GetMatchingPeopleQuery( rockContext, sendOneTimePasscodeOptions.PhoneNumber, sendOneTimePasscodeOptions.Email ).Any();

                var mergeFields = CombineMergeFields(
                    sendOneTimePasscodeOptions.CommonMergeFields,
                    new Dictionary<string, object>
                    {
                        { "IsNewPerson", !isExistingPerson },
                        { "LinkExpiration", LavaFilters.HumanizeTimeSpan(codeIssueDate, codeIssueDate + sendOneTimePasscodeOptions.OtpLifetime, 2 ) }
                    } );

                if ( sendOneTimePasscodeOptions.ShouldSendEmailCode )
                {
                    mergeFields.Add( "Code", state.Code );
                }

                if ( sendOneTimePasscodeOptions.ShouldSendEmailLink )
                {
                    var queryParams = new Dictionary<string, string>
                    {
                        { "Code", state.Code },
                        { "State", encryptedState },
                        { "IsPasswordless", true.ToString() }
                    };

                    if ( sendOneTimePasscodeOptions.PostAuthenticationRedirectUrl.IsNotNullOrWhiteSpace() )
                    {
                        queryParams.Add( "ReturnUrl", sendOneTimePasscodeOptions.PostAuthenticationRedirectUrl );
                    }

                    mergeFields.Add( "Link", sendOneTimePasscodeOptions.GetLink( queryParams ) );
                }

                emailMessage.SetRecipients( new List<RockEmailMessageRecipient>
                {
                    RockEmailMessageRecipient.CreateAnonymous( sendOneTimePasscodeOptions.Email, mergeFields )
                } );

                if ( emailMessage.Send() )
                {
                    rockContext.SaveChanges();

                    return new SendOneTimePasscodeResult()
                    {
                        IsSuccessful = true,
                        ErrorMessage = null,
                        State = encryptedState
                    };
                }
            }

            return new SendOneTimePasscodeResult
            {
                IsSuccessful = false,
                ErrorMessage = "Verification code failed to send",
                State = null
            };
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Authenticates an existing passwordless user.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="options">The verify one time passcode options.</param>
        /// <param name="remoteAuthenticationSession">The remote authentication session.</param>
        /// <param name="user">The user.</param>
        /// <returns><c>true</c> if authenticated; otherwise, <c>false</c> is returned.</returns>
        private static OneTimePasscodeAuthenticationResult AuthenticateExistingPasswordlessUser( RockContext rockContext, OneTimePasscodeAuthenticationOptions options, RemoteAuthenticationSession remoteAuthenticationSession, UserLogin user )
        {
            if ( !IsPasswordlessAuthenticationAllowedForProtectionProfile( user.Person ) )
            {
                var securitySettings = new SecuritySettingsService().SecuritySettings;

                return new OneTimePasscodeAuthenticationResult
                {
                    ErrorMessage = securitySettings.MessageForDisabledPasswordlessSignIn
                };
            }

            CompleteRemoteAuthenticationSession( rockContext, remoteAuthenticationSession, user.Person );

            return new OneTimePasscodeAuthenticationResult
            {
                IsAuthenticated = true,
                State = options.State,
                AuthenticatedUser = user,
            };
        }

        /// <summary>
        /// Authenticates a new passwordless user.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="options">The verify one time passcode options.</param>
        /// <param name="state">The state.</param>
        /// <param name="remoteAuthenticationSession">The remote authentication session.</param>
        /// <returns><c>true</c> if authenticated; otherwise, <c>false</c> is returned.</returns>
        private static OneTimePasscodeAuthenticationResult AuthenticateNewPasswordlessUser( RockContext rockContext, OneTimePasscodeAuthenticationOptions options, PasswordlessAuthenticationState state, RemoteAuthenticationSession remoteAuthenticationSession )
        {
            /*
               12/21/2022 - JMH

               If there are no existing people who match the phone number or email provided, then redirect the individual to the registration page.
               If there is exactly one person who matches, then authenticate the individual.
               If there are multiple people who match, then return the list of people for the individual to select from.
                   Once the individual selects the intended person, the request should contain a person id and this block action should run through the authentication process.

               Reason: Passwordless Sign In
             */

            var matchingPeople = GetMatchingPeople( rockContext, state.PhoneNumber, state.Email );

            if ( !matchingPeople.Any() )
            {
                /*
                    10/15/2026 - MSE

                    The individual entered the correct code, so the mobile
                    number or email is now verified. The session gets a new
                    code that is only returned inside the encrypted state of
                    this response, as the registration code. Account Entry
                    only accepts a state with a registration code that matches
                    the session, so the state returned when the code was sent
                    (before anyone entered it) can no longer be used to
                    register.

                    Reason: Passwordless state is not proof the code was entered.
                */
                var registrationCode = new RemoteAuthenticationSessionService( rockContext ).GenerateUsableCode( state.CodeIssueDate, state.CodeLifetime );
                remoteAuthenticationSession.Code = registrationCode;
                rockContext.SaveChanges();

                state.Code = registrationCode;
                state.RegistrationCode = registrationCode;

                return new OneTimePasscodeAuthenticationResult
                {
                    IsRegistrationRequired = true,
                    State = GetEncryptedAuthenticationState( state )
                };
            }

            var personService = new PersonService( rockContext );

            Person person = null;

            // If a matching person parameter was passed in, then verify that it is one of the matched people to prevent hijacking.
            if ( options.MatchingPersonValue.IsNotNullOrWhiteSpace() )
            {
                var matchingPersonState = GetDecryptedMatchingPersonState( options.MatchingPersonValue );

                person = matchingPersonState == null
                    ? null
                    : matchingPeople.FirstOrDefault( p => p.Id == matchingPersonState.PersonId );

                if ( person == null )
                {
                    return new OneTimePasscodeAuthenticationResult
                    {
                        ErrorMessage = "The selected person is invalid"
                    };
                }
            }
            else if ( matchingPeople.Count == 1 )
            {
                person = matchingPeople[0];
            }
            else
            {
                // Multiple people match phone number or email provided.
                // Individual must select the person they want to authenticate as.
                var matchingPersonResults = matchingPeople
                    .Select( p => new PasswordlessMatchingPersonState
                    {
                        PersonId = p.Id,
                        FullName = p.FullName
                    } )
                    .Select( p => new MatchingPersonResult
                    {
                        State = GetEncryptedMatchingPersonState( p ),
                        FullName = p.FullName
                    } )
                    .ToList();

                var providedValues = new List<string>();

                if ( state.Email.IsNotNullOrWhiteSpace() )
                {
                    providedValues.Add( "email" );
                }

                if ( state.PhoneNumber.IsNotNullOrWhiteSpace() )
                {
                    providedValues.Add( "phone number" );
                }

                return new OneTimePasscodeAuthenticationResult
                {
                    IsPersonSelectionRequired = true,
                    MatchingPeopleResults = matchingPersonResults
                };
            }

            // If we made it here, we know who is attempting to authenticate.

            // Check if passwordless authentication is allowed.
            if ( !IsPasswordlessAuthenticationAllowedForProtectionProfile( person ) )
            {
                var securitySettings = new SecuritySettingsService().SecuritySettings;

                return new OneTimePasscodeAuthenticationResult
                {
                    ErrorMessage = securitySettings.MessageForDisabledPasswordlessSignIn
                };
            }

            var username = GetUsername( state.UniqueIdentifier );
            var user = person?.Users.FirstOrDefault( u => u.UserName == username );
            if ( user == null )
            {
                user = UserLoginService.Create( rockContext, person, AuthenticationServiceType.External, EntityTypeCache.Get( typeof( PasswordlessAuthentication ) ).Id, username, null, true );
            }

            CompleteRemoteAuthenticationSession( rockContext, remoteAuthenticationSession, person );

            return new OneTimePasscodeAuthenticationResult
            {
                IsAuthenticated = true,
                State = options.State,
                AuthenticatedUser = user,
            };
        }

        /// <summary>
        /// Combines the merge field dictionaries into a new dictionary.
        /// </summary>
        /// <param name="mergeFields">The merge fields.</param>
        /// <param name="additionalMergeFields">The additional merge fields.</param>
        /// <returns>The new dictionary with combined merge fields.</returns>
        private static Dictionary<string, object> CombineMergeFields( IDictionary<string, object> mergeFields, IDictionary<string, object> additionalMergeFields )
        {
            if ( mergeFields == null && additionalMergeFields == null )
            {
                return null;
            }

            if ( mergeFields == null )
            {
                return additionalMergeFields.ToDictionary( kvp => kvp.Key, kvp => kvp.Value );
            }

            if ( additionalMergeFields == null )
            {
                return mergeFields.ToDictionary( kvp => kvp.Key, kvp => kvp.Value );
            }

            var combinedMergeFields = mergeFields.ToDictionary( kvp => kvp.Key, kvp => kvp.Value );

            foreach ( var additionalMergeField in additionalMergeFields )
            {
                combinedMergeFields.Add( additionalMergeField.Key, additionalMergeField.Value );
            }

            return combinedMergeFields;
        }

        /// <summary>
        /// Completes the remote authentication session and saves the context.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="remoteAuthenticationSession">The remote authentication session.</param>
        /// <param name="person">The person.</param>
        private static void CompleteRemoteAuthenticationSession( RockContext rockContext, RemoteAuthenticationSession remoteAuthenticationSession, Person person )
        {
            var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );
            remoteAuthenticationSessionService.CompleteRemoteAuthenticationSession( remoteAuthenticationSession, person.PrimaryAliasId.Value );
            rockContext.SaveChanges();
        }

        /// <summary>
        /// Ends the active remote authentication session for the state, if there
        /// is one, so its code is refused on every web node from now on.
        /// </summary>
        /// <param name="state">The passwordless authentication state.</param>
        private static void EndRemoteAuthenticationSession( PasswordlessAuthenticationState state )
        {
            using ( var rockContext = new RockContext() )
            {
                var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );
                var remoteAuthenticationSession = remoteAuthenticationSessionService.VerifyRemoteAuthenticationSession( state.UniqueIdentifier, state.Code, state.CodeIssueDate, state.CodeLifetime );

                if ( remoteAuthenticationSession == null )
                {
                    return;
                }

                remoteAuthenticationSessionService.EndRemoteAuthenticationSession( remoteAuthenticationSession );
                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Gets the decrypted passwordless matching person state from <paramref name="state"/>.
        /// </summary>
        /// <param name="state">The state to decrypt.</param>
        /// <returns>The decrypted state.</returns>
        private static PasswordlessMatchingPersonState GetDecryptedMatchingPersonState( string state )
        {
            return Encryption.DecryptStringForPurpose( state, MatchingPersonStateEncryptionPurpose )?.FromJsonOrNull<PasswordlessMatchingPersonState>();
        }

        /// <summary>
        /// Gets the encrypted matching person state.
        /// </summary>
        /// <param name="state">The matching person state.</param>
        /// <returns>The encrypted matching person state.</returns>
        private static string GetEncryptedMatchingPersonState( PasswordlessMatchingPersonState state )
        {
            return Encryption.EncryptStringForPurpose( state?.ToJson(), MatchingPersonStateEncryptionPurpose );
        }

        /// <summary>
        /// Gets the existing passwordless user.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="uniqueIdentifier">The unique identifier (phone or email).</param>
        /// <returns>The existing passwordless user or <c>null</c>.</returns>
        private static UserLogin GetExistingPasswordlessUser( RockContext rockContext, string uniqueIdentifier )
        {
            var userLoginService = new UserLoginService( rockContext );
            var username = GetUsername( uniqueIdentifier );
            return userLoginService.GetByUserName( username );
        }

        /// <summary>
        /// Gets the people who match phone or email with duplicates removed.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="phoneNumber">The phone number.</param>
        /// <param name="email">The email.</param>
        /// <returns>The list of matching people.</returns>
        private static List<Person> GetMatchingPeople( RockContext rockContext, string phoneNumber, string email )
        {
            var peopleQuery = GetMatchingPeopleQuery( rockContext, phoneNumber, email );

            var allPeople = peopleQuery.ToList();
            var peopleWithoutDuplicates = allPeople
                .GroupBy( p => new
                {
                    FirstishName = p.NickName + p.FirstName,
                    p.LastName,
                    p.BirthDate,
                    Role = p.GetFamilyRole()?.Id
                } )
                .Select( g => g.OrderBy( p => p.Id ).First() )
                .ToList();
            return peopleWithoutDuplicates;
        }

        /// <summary>
        /// Gets the matching people query.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="phoneNumber">The phone number.</param>
        /// <param name="email">The email.</param>
        /// <returns>The matching people query.</returns>
        private static IQueryable<Person> GetMatchingPeopleQuery( RockContext rockContext, string phoneNumber, string email )
        {
            var personService = new PersonService( rockContext );
            var phoneNumberService = new PhoneNumberService( rockContext );
            IQueryable<Person> peopleQuery = null;

            if ( email.IsNotNullOrWhiteSpace() )
            {
                peopleQuery = personService.GetByEmail( email ).AsNoTracking();
            }

            if ( phoneNumber.IsNotNullOrWhiteSpace() )
            {
                if ( peopleQuery == null )
                {
                    peopleQuery = personService.Queryable().AsNoTracking();
                }

                var personIdsByPhoneNumber = phoneNumberService.GetPersonIdsByExactDigits( phoneNumber );

                peopleQuery = peopleQuery.Where( p => personIdsByPhoneNumber.Contains( p.Id ) );
            }

            return peopleQuery ?? Enumerable.Empty<Person>().AsQueryable();
        }

        /// <summary>
        /// Determines if the one-time passcode is valid.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="state">The state.</param>
        /// <param name="remoteAuthenticationSession">The remote authentication session set if the one-time passcode is valid.</param>
        private static bool IsOneTimePasscodeValid( RockContext rockContext, PasswordlessAuthenticationState state, out RemoteAuthenticationSession remoteAuthenticationSession )
        {
            var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );
            remoteAuthenticationSession = remoteAuthenticationSessionService.VerifyRemoteAuthenticationSession( state.UniqueIdentifier, state.Code, state.CodeIssueDate, state.CodeLifetime );

            return remoteAuthenticationSession != null;
        }

        /// <summary>
        /// Determines whether passwordless authentication is allowed for <paramref name="person"/>.
        /// </summary>
        /// <param name="person">The person to check.</param>
        internal static bool IsPasswordlessAuthenticationAllowedForProtectionProfile( Person person )
        {
            var securitySettings = new SecuritySettingsService().SecuritySettings;

            if ( securitySettings.DisablePasswordlessSignInForAccountProtectionProfiles.Contains( person.AccountProtectionProfile ) )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether the passwordless login start request is valid.
        /// </summary>
        /// <param name="sendOneTimePasscodeRequest">The passwordless login request.</param>
        /// <returns>
        ///   <c>true</c> if the request is valid; otherwise, <c>false</c>.
        /// </returns>
        private static bool IsRequestValid( SendOneTimePasscodeOptions sendOneTimePasscodeRequest )
        {
            if ( sendOneTimePasscodeRequest == null )
            {
                return false;
            }

            // Individual must opt in to sending a code or a link via SMS or Email.
            if ( !sendOneTimePasscodeRequest.ShouldSendEmailCode
                 && !sendOneTimePasscodeRequest.ShouldSendEmailLink
                 && !sendOneTimePasscodeRequest.ShouldSendSmsCode )
            {
                return false;
            }

            if ( sendOneTimePasscodeRequest.ShouldSendSmsCode && sendOneTimePasscodeRequest.PhoneNumber.IsNullOrWhiteSpace() )
            {
                return false;
            }

            if ( ( sendOneTimePasscodeRequest.ShouldSendEmailCode || sendOneTimePasscodeRequest.ShouldSendEmailLink ) && sendOneTimePasscodeRequest.Email.IsNullOrWhiteSpace() )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether the passwordless login start request is valid.
        /// </summary>
        /// <param name="verifyOneTimePasscodeOptions">The verify OTP options.</param>
        /// <param name="state">The passwordless authentication state that will be set if the request is valid.</param>
        /// <returns>
        ///   <c>true</c> if the request is valid; otherwise, <c>false</c>.
        /// </returns>
        private static bool IsRequestValid( OneTimePasscodeAuthenticationOptions verifyOneTimePasscodeOptions, out PasswordlessAuthenticationState state )
        {
            if ( verifyOneTimePasscodeOptions?.State.IsNullOrWhiteSpace() == true )
            {
                state = null;
                return false;
            }

            state = GetDecryptedAuthenticationState( verifyOneTimePasscodeOptions.State );

            if ( state == null )
            {
                return false;
            }

            if ( verifyOneTimePasscodeOptions.Code != state.Code )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether two-factor authentication is required for <paramref name="person"/>.
        /// </summary>
        /// <param name="person">The person to check.</param>
        private static bool IsTwoFactorAuthenticationRequiredForProtectionProfile( Person person )
        {
            if ( person == null )
            {
                return false;
            }

            return IsTwoFactorAuthenticationRequiredForProtectionProfile( person.AccountProtectionProfile );
        }

        /// <summary>
        /// Determines whether two-factor authentication is required for <paramref name="protectionProfile"/>.
        /// </summary>
        /// <param name="protectionProfile">The protection profile to check.</param>
        private static bool IsTwoFactorAuthenticationRequiredForProtectionProfile( AccountProtectionProfile protectionProfile )
        {
            var securitySettings = new SecuritySettingsService().SecuritySettings;

            return securitySettings?.RequireTwoFactorAuthenticationForAccountProtectionProfiles?.Contains( protectionProfile ) == true;
        }

        #endregion

        #region Helper Classes

        /// <summary>
        /// The state for a passwordless matching person.
        /// </summary>
        private class PasswordlessMatchingPersonState
        {
            /// <summary>
            /// Gets or sets the person identifier.
            /// </summary>
            /// <value>
            /// The person identifier.
            /// </value>
            public int PersonId { get; set; }

            /// <summary>
            /// Gets or sets the full name.
            /// </summary>
            /// <value>
            /// The full name.
            /// </value>
            public string FullName { get; set; }
        }

        #endregion
    }
}
