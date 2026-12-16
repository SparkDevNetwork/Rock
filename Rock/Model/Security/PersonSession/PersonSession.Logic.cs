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

using Rock.Enums.Security;

namespace Rock.Model;

public partial class PersonSession
{
    /// <summary>
    /// Whether the session represents an impersonated identity — either
    /// admin-initiated impersonation (<see cref="PersonSessionCreationSource.Impersonation"/>)
    /// or a user-token email-link flow (<see cref="PersonSessionCreationSource.UserToken"/>).
    /// </summary>
    /// <returns><c>true</c> when session represents some form of impersonated identity; otherwise <c>false</c>.</returns>
    public bool IsImpersonated()
    {
        return CreationSource == PersonSessionCreationSource.Impersonation
            || CreationSource == PersonSessionCreationSource.UserToken;
    }

    /// <summary>
    /// Ends the session by clearing <see cref="IsActive"/> and stamping
    /// <see cref="InactiveDateTime"/>. A session that has already ended keeps
    /// its original end time. Does NOT save.
    /// </summary>
    /// <remarks>
    /// Setting <see cref="IsActive"/> to <c>false</c> is enough in most code,
    /// because the save hook calls this method. Call it directly from the save
    /// hook of another entity, where this session's own hook may have already run.
    /// </remarks>
    internal void MarkInactive()
    {
        IsActive = false;

        if ( InactiveDateTime == null )
        {
            InactiveDateTime = RockDateTime.Now;
        }
    }

    /// <summary>
    /// Computes the <see cref="AuthenticationStrength"/> of this session from
    /// its recency timestamps. Strongest applicable value wins: when both the
    /// step-up and MFA windows are satisfied, this returns
    /// <see cref="AuthenticationStrength.MultiFactor"/>.
    /// </summary>
    /// <returns>The strongest <see cref="AuthenticationStrength"/> the session can attest to right now.</returns>
    public AuthenticationStrength GetAuthenticationStrength()
    {
        if ( !IsActive )
        {
            return AuthenticationStrength.NotAuthenticated;
        }

        if ( LastMultiFactorAuthenticationDateTime.HasValue
            && LastMultiFactorAuthenticationDateTime.Value >= PersonSessionService.GetMultiFactorAuthenticationThreshold() )
        {
            return AuthenticationStrength.MultiFactor;
        }

        if ( LastStepUpAuthenticationDateTime.HasValue
            && LastStepUpAuthenticationDateTime.Value >= PersonSessionService.GetElevatedAuthenticationThreshold() )
        {
            return AuthenticationStrength.Elevated;
        }

        return AuthenticationStrength.Authenticated;
    }

    /// <summary>
    /// Whether this session satisfies the security setting that requires
    /// two-factor authentication for certain account protection profiles.
    /// The session passes when it was established with a second factor at
    /// any point, or when it is an admin impersonation session.
    /// </summary>
    /// <returns><c>true</c> if the session satisfies the requirement; otherwise <c>false</c>.</returns>
    internal bool IsAccountProtectionTwoFactorRequirementSatisfied()
    {
        /*
            12/10/26 - CLAUDE

            This deliberately does not use the MultiFactor recency window
            from GetAuthenticationStrength. The account protection setting
            asks whether the person signed in with a second factor, the same
            as the legacy IsTwoFactorAuthenticated cookie flag, which lasted
            for the whole cookie lifetime. Using the 60 minute recency window
            signed those people out an hour after every login.

            Admin impersonation is exempt because the admin already signed in
            under their own policy; the legacy flow force-set the two-factor
            flag for it. User-token (email link) sessions are NOT exempt, so
            a person whose profile requires two-factor authentication must
            sign in properly rather than ride an email link.

            Reason: Keep the account protection two-factor check session-wide, not recency based.
        */
        if ( !IsActive )
        {
            return false;
        }

        if ( CreationSource == PersonSessionCreationSource.Impersonation )
        {
            return true;
        }

        return LastMultiFactorAuthenticationDateTime.HasValue;
    }
}
