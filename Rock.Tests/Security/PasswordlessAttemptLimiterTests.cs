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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Security.Authentication;
using Rock.Security.Authentication.Passwordless;
using Rock.Tests.Shared;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.Security
{
    /// <summary>
    /// This suite checks that wrong confirmation codes emailed by the Account
    /// Entry block are limited per confirmation.
    /// </summary>
    [TestClass]
    public class PasswordlessAttemptLimiterTests
    {
        private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes( 10 );

        [TestMethod]
        public void TryReserveAttempt_AfterMaxConfirmationFailures_IsRefused()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var key = PasswordlessAuthentication.AttemptLimiter.GetConfirmationChallengeKey( CreateConfirmationState( 1 ) );

                for ( int i = 0; i < PasswordlessAuthentication.AttemptLimiter.MaxFailuresPerChallenge; i++ )
                {
                    Assert.IsTrue( PasswordlessAuthentication.AttemptLimiter.TryReserveAttempt( key, CodeLifetime ), $"Attempt {i + 1} should be allowed." );
                }

                Assert.IsTrue( PasswordlessAuthentication.AttemptLimiter.IsLimitReached( key ) );
                Assert.IsFalse( PasswordlessAuthentication.AttemptLimiter.TryReserveAttempt( key, CodeLifetime ) );

                PasswordlessAuthentication.AttemptLimiter.Reset( key );
            }
        }

        [TestMethod]
        public void TryReserveAttempt_WithReleasedCorrectCodes_IsNotRefused()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var key = PasswordlessAuthentication.AttemptLimiter.GetConfirmationChallengeKey( CreateConfirmationState( 2 ) );

                for ( int i = 0; i < PasswordlessAuthentication.AttemptLimiter.MaxFailuresPerChallenge + 2; i++ )
                {
                    Assert.IsTrue( PasswordlessAuthentication.AttemptLimiter.TryReserveAttempt( key, CodeLifetime ), $"Attempt {i + 1} should be allowed." );
                    PasswordlessAuthentication.AttemptLimiter.ReleaseAttempt( key );
                }

                PasswordlessAuthentication.AttemptLimiter.Reset( key );
            }
        }

        [TestMethod]
        public void GetConfirmationChallengeKey_ForNewConfirmationCode_IsNotLimited()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var state = CreateConfirmationState( 3 );
                var key = PasswordlessAuthentication.AttemptLimiter.GetConfirmationChallengeKey( state );

                for ( int i = 0; i < PasswordlessAuthentication.AttemptLimiter.MaxFailuresPerChallenge; i++ )
                {
                    PasswordlessAuthentication.AttemptLimiter.TryReserveAttempt( key, CodeLifetime );
                }

                state.ConfirmationCodeIssueDate = state.ConfirmationCodeIssueDate.Value.AddMinutes( 1 );
                var newKey = PasswordlessAuthentication.AttemptLimiter.GetConfirmationChallengeKey( state );

                Assert.IsFalse( PasswordlessAuthentication.AttemptLimiter.TryReserveAttempt( key, CodeLifetime ) );
                Assert.IsTrue( PasswordlessAuthentication.AttemptLimiter.TryReserveAttempt( newKey, CodeLifetime ) );

                PasswordlessAuthentication.AttemptLimiter.Reset( key );
                PasswordlessAuthentication.AttemptLimiter.Reset( newKey );
            }
        }

        [TestMethod]
        public void GetConfirmationChallengeKey_IsNotTheSignInCodeKey()
        {
            var state = CreateConfirmationState( 4 );

            Assert.AreNotEqual( PasswordlessAuthentication.AttemptLimiter.GetChallengeKey( state ), PasswordlessAuthentication.AttemptLimiter.GetConfirmationChallengeKey( state ) );
        }

        /// <summary>
        /// Creates a state holding a confirmation code that no other test uses,
        /// so tests do not share counts.
        /// </summary>
        private static PasswordlessAuthenticationState CreateConfirmationState( int personId )
        {
            var issueDate = new DateTime( 2026, 1, 1 ).AddTicks( Guid.NewGuid().GetHashCode() & int.MaxValue );

            return new PasswordlessAuthenticationState
            {
                UniqueIdentifier = "6235550100",
                PhoneNumber = "6235550100",
                Code = "BCDFGH",
                CodeIssueDate = issueDate,
                CodeLifetime = CodeLifetime,
                ConfirmationPersonId = personId,
                ConfirmationCode = "JKLMNP",
                ConfirmationCodeIssueDate = issueDate
            };
        }
    }
}
