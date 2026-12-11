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
using System.Data.Entity;
using System.Data.SqlClient;
using System.Linq;

using Rock.Data;

namespace Rock.Model
{
    public partial class IdentityVerificationService
    {
        /// <summary>
        /// Verifies the identity verification code.
        /// </summary>
        /// <param name="referenceNumber">The reference number.</param>
        /// <param name="timeLimit">The time limit.</param>
        /// <param name="verificationCode">The verification code.</param>
        /// <returns></returns>
        [Obsolete("This method has been replaced by the method with four parameters.")]
        [RockObsolete("1.12.2")]
        public bool VerifyIdentityVerificationCode( string referenceNumber, int timeLimit, string verificationCode )
        {
            var minDateTime = RockDateTime.Now.AddMinutes( -timeLimit );
            var identityVerification = Queryable()
                                        .Include( c => c.IdentityVerificationCode )
                                        .Where( ivs => ivs.ReferenceNumber == referenceNumber )
                                        .Where( ivs => ivs.IssueDateTime > minDateTime )
                                        .OrderByDescending( ivs => ivs.IssueDateTime )
                                        .FirstOrDefault();

            return identityVerification != null
                    && identityVerification.IdentityVerificationCode.Code == verificationCode;
        }

        /// <summary>
        /// Verifies the identity verification code.
        /// </summary>
        /// <param name="identityVerificationId">The identity verification identifier.</param>
        /// <param name="timeLimit">The time limit.</param>
        /// <param name="verificationCode">The verification code.</param>
        /// <param name="validationAttempts">The validation attempts.</param>
        /// <returns></returns>
        public bool VerifyIdentityVerificationCode( int identityVerificationId, int timeLimit, string verificationCode, int validationAttempts )
        {
            var minDateTime = RockDateTime.Now.AddMinutes( -timeLimit );
            var identityVerification = Queryable()
                                        .AsNoTracking()
                                        .Include( c => c.IdentityVerificationCode )
                                        .Where( ivs => ivs.Id == identityVerificationId )
                                        .Where( ivs => ivs.IssueDateTime > minDateTime )
                                        .OrderByDescending( ivs => ivs.IssueDateTime )
                                        .FirstOrDefault();

            if ( identityVerification == null )
            {
                return false;
            }

            if ( validationAttempts <= 0 )
            {
                validationAttempts = IdentityVerification.DefaultMaxFailedMatchAttemptCount;
            }

            // Reserve an attempt in a single statement so simultaneous guesses can never exceed the limit.
            var attemptsReserved = Context.Database.ExecuteSqlCommand( @"
UPDATE [IdentityVerification]
SET [FailedMatchAttemptCount] = ISNULL([FailedMatchAttemptCount], 0) + 1
WHERE [Id] = @id
    AND ISNULL([FailedMatchAttemptCount], 0) < @max;",
                new SqlParameter( "@id", identityVerificationId ),
                new SqlParameter( "@max", validationAttempts ) );

            if ( attemptsReserved == 0 )
            {
                return false;
            }

            var isMatch = string.Equals( identityVerification.IdentityVerificationCode.Code, verificationCode, StringComparison.Ordinal );

            if ( isMatch )
            {
                // A correct code does not count against the limit, so give the reserved attempt back,
                // unless the code was retired in the meantime.
                Context.Database.ExecuteSqlCommand( @"
UPDATE [IdentityVerification]
SET [FailedMatchAttemptCount] = [FailedMatchAttemptCount] - 1
WHERE [Id] = @id
    AND [FailedMatchAttemptCount] > 0
    AND [FailedMatchAttemptCount] < 2147483647;",
                    new SqlParameter( "@id", identityVerificationId ) );
            }

            ReloadTrackedIdentityVerification( identityVerificationId );

            return isMatch;
        }

        /// <summary>
        /// Retires the identity verification so its code can't be used again. The failed attempt
        /// count is set to <see cref="int.MaxValue"/>, which marks the record as used and fails
        /// every later call to <see cref="VerifyIdentityVerificationCode(int, int, string, int)"/>.
        /// </summary>
        /// <param name="identityVerificationId">The identity verification identifier.</param>
        public void ConsumeIdentityVerification( int identityVerificationId )
        {
            TryConsumeIdentityVerification( identityVerificationId );
        }

        /// <summary>
        /// Retires the identity verification so its code can't be used again, the same way as
        /// <see cref="ConsumeIdentityVerification(int)"/>, and reports whether this call is the one
        /// that retired it. Only one of several simultaneous calls for the same record returns
        /// <c>true</c>, so callers should sign the person in only when it does.
        /// </summary>
        /// <param name="identityVerificationId">The identity verification identifier.</param>
        /// <returns><c>true</c> if this call retired the code; <c>false</c> if it was already used.</returns>
        public bool TryConsumeIdentityVerification( int identityVerificationId )
        {
            var rowsUpdated = Context.Database.ExecuteSqlCommand( @"
UPDATE [IdentityVerification]
SET [FailedMatchAttemptCount] = 2147483647
WHERE [Id] = @id
    AND ISNULL([FailedMatchAttemptCount], 0) < 2147483647;",
                new SqlParameter( "@id", identityVerificationId ) );

            ReloadTrackedIdentityVerification( identityVerificationId );

            return rowsUpdated == 1;
        }

        /// <summary>
        /// Reloads the identity verification from the database when this context is already
        /// tracking it, so the tracked entity reflects the attempt count changed by SQL.
        /// </summary>
        /// <param name="identityVerificationId">The identity verification identifier.</param>
        private void ReloadTrackedIdentityVerification( int identityVerificationId )
        {
            var trackedIdentityVerification = Context.Set<IdentityVerification>()
                .Local
                .FirstOrDefault( iv => iv.Id == identityVerificationId );

            if ( trackedIdentityVerification != null )
            {
                Context.Entry( trackedIdentityVerification ).Reload();
            }
        }

        /// <summary>
        /// Creates the identity verification record.
        /// </summary>
        /// <param name="ipAddress">The IP address.</param>
        /// <param name="ipLimit">The IP limit.</param>
        /// <param name="phoneNumber">The phone number.</param>
        /// <returns></returns>
        public IdentityVerification CreateIdentityVerificationRecord( string ipAddress, int ipLimit, string phoneNumber )
        {
            ValidateIpCountWithinLimits( ipAddress, ipLimit );

            var verificationCode = IdentityVerificationCodeService.GetRandomIdentityVerificationCode();
            if ( verificationCode != null )
            {
                var identityVerification = new IdentityVerification
                {
                    ReferenceNumber = phoneNumber,
                    IssueDateTime = RockDateTime.Now,
                    IdentityVerificationCode = verificationCode,
                    RequestIpAddress = ipAddress
                };
                Add( identityVerification );
                new IdentityVerificationCodeService( ( RockContext ) Context ).Attach( verificationCode );
                Context.SaveChanges();
                return identityVerification;
            }

            return null;
        }

        private void ValidateIpCountWithinLimits( string ipAddress, int ipLimit )
        {
            int currentCount = Queryable()
                .Where( pv => pv.RequestIpAddress == ipAddress )
                .Where( pv => pv.IssueDateTime >= RockDateTime.Today )
                .Count();

            if ( currentCount >= ipLimit )
            {
                throw new IdentityVerificationIpLimitReachedException();
            }
        }
    }

    /// <summary>
    /// This exception is thrown when the Phone Verification IP throttle limit has been reached.
    /// </summary>
    /// <seealso cref="System.ArgumentOutOfRangeException" />
    public class IdentityVerificationIpLimitReachedException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="IdentityVerificationIpLimitReachedException"/> class.
        /// </summary>
        public IdentityVerificationIpLimitReachedException() :
            base( "Your IP address is over the maximum number of requests per day. Please request assistance from the organization administrator." )
        {
        }
    }
}
