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
using System.Linq;
using System.Security.Cryptography;

using Microsoft.Extensions.Logging;

using Rock.Configuration;
using Rock.Data;
using Rock.Logging;

namespace Rock.Model
{
    /// <summary>
    /// Data access/service class for <see cref="Rock.Model.IdentityVerificationCode"/> entities.
    /// </summary>
    [RockLoggingCategory]
    public partial class IdentityVerificationCodeService
    {
        private static readonly object _obj = new object();

        /// <summary>
        /// Gets the random identity verification code.
        /// </summary>
        /// <returns></returns>
        public static IdentityVerificationCode GetRandomIdentityVerificationCode()
        {
            lock ( _obj )
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    IdentityVerificationCode verificationCode = null;
                    rockContext.WrapTransaction( () =>
                    {
                        var identityVerificationService = new IdentityVerificationCodeService( rockContext );
                        var availableCodeCount = identityVerificationService
                                                    .Queryable()
                                                    .Where( pvc => pvc.LastIssueDateTime < RockDateTime.Today || pvc.LastIssueDateTime == null )
                                                    .Count();

                        var hasUsableRecords = availableCodeCount > 0;

                        if ( !hasUsableRecords )
                        {
                            RockLogger.LoggerFactory.CreateLogger<IdentityVerificationCodeService>()
                                .LogWarning( "All of the available phone verification codes have been used." );
                            ExceptionLogService.LogException( "All of the available phone verification codes have been used." );

                            availableCodeCount = identityVerificationService
                                                    .Queryable()
                                                    .Count();
                        }

                        var itemIndex = availableCodeCount > 1 ? GetRandomIndex( availableCodeCount ) : 0;

                        verificationCode = identityVerificationService
                                .Queryable()
                                .OrderBy( pvc => pvc.LastIssueDateTime )
                                .Where( pvc => !hasUsableRecords || pvc.LastIssueDateTime < RockDateTime.Today || pvc.LastIssueDateTime == null )
                                .Skip( itemIndex )
                                .FirstOrDefault();

                        if ( verificationCode != null )
                        {
                            verificationCode.LastIssueDateTime = RockDateTime.Now;
                            rockContext.SaveChanges();
                        }
                    } );

                    return verificationCode;
                }
            }
        }

        /// <summary>
        /// Gets a random index that is greater than or equal to 0 and less than
        /// <paramref name="exclusiveUpperBound"/>.
        /// </summary>
        /// <param name="exclusiveUpperBound">The exclusive upper bound.</param>
        /// <returns>The random index.</returns>
        private static int GetRandomIndex( int exclusiveUpperBound )
        {
            // Discard values above the largest multiple of the bound so
            // every index is equally likely.
            var limit = uint.MaxValue - ( uint.MaxValue % ( uint ) exclusiveUpperBound );
            var bytes = new byte[4];
            uint value;

            using ( var rng = RandomNumberGenerator.Create() )
            {
                do
                {
                    rng.GetBytes( bytes );
                    value = BitConverter.ToUInt32( bytes, 0 );
                } while ( value >= limit );
            }

            return ( int ) ( value % ( uint ) exclusiveUpperBound );
        }
    }
}
