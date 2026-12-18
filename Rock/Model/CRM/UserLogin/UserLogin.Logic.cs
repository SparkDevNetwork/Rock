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
using System.ComponentModel.DataAnnotations.Schema;
using System.Runtime.Serialization;
using System.Security.Principal;
using System.Threading;
#if REVIEW_NETFRAMEWORK
using System.Web;
using System.Web.Hosting;
#endif

using Rock.Data;
using Rock.Lava;
using Rock.Web.Cache;

namespace Rock.Model
{
    public partial class UserLogin
    {
        /// <summary>
        /// Gets an encrypted confirmation code for the UserLogin.
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing the encrypted confirmation code,
        /// or <c>null</c> if an active <see cref="Rock.Security.PersonTokenScope"/> blocks the login's person.
        /// </value>
        [HideFromReporting]
        [NotMapped]
        [LavaVisible]
        public virtual string ConfirmationCode
        {
            get
            {
                // No person has an Id of 0, so every scope blocks a login that has no person.
                if ( !Rock.Security.PersonTokenScope.IsTokenAllowed( this.PersonId ?? 0 ) )
                {
                    return null;
                }

                string identifier = string.Format( "ROCK|{0}|{1}|{2}", this.EncryptedKey.ToString(), this.UserName, RockDateTime.Now.Ticks );
                string encryptedCode;
                if ( Rock.Security.Encryption.TryEncryptString( identifier, out encryptedCode ) )
                {
                    return encryptedCode;
                }
                else
                {
                    return null;
                }
            }
            private set { }
        }

        /// <summary>
        /// Gets a URL encoded  and encrypted confirmation code.
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing a URL encoded and encrypted confirmation code,
        /// or <c>null</c> if an active <see cref="Rock.Security.PersonTokenScope"/> blocks the login's person.
        /// </value>
        [HideFromReporting]
        [NotMapped]
        [LavaVisible]
        public virtual string ConfirmationCodeEncoded
        {
            get
            {
                return System.Net.WebUtility.UrlEncode( ConfirmationCode );
            }
            private set { }
        }

        /// <summary>
        /// Returns a boolean indicating if this is a passwordless user.
        /// </summary>
        [HideFromReporting]
        [NotMapped]
        [LavaVisible]
        public virtual bool IsPasswordless
        {
            get
            {
                return EntityTypeId == EntityTypeCache.Get( SystemGuid.EntityType.AUTHENTICATION_PASSWORDLESS ).Id;
            }
        }

        /// <summary>
        /// Returns a boolean flag indicating if the provided action is allowed by default
        /// </summary>
        /// <param name="action">A <see cref="System.String"/> representing the action.</param>
        /// <returns>A <see cref="System.Boolean"/> flag indicating if the provided action is allowed by default.</returns>
        public override bool IsAllowedByDefault( string action )
        {
            return false;
        }

        /// <inheritdoc/>
        public override Dictionary<string, object> ToDictionary()
        {
            var dictionary = base.ToDictionary();

            dictionary.Remove( nameof( Password ) );
            dictionary.Remove( nameof( ApiKey ) );

            return dictionary;
        }

        /// <summary>
        /// Gets a flag indicating if the User authenticated with their last interaction with Rock (versus using an impersonation link).
        /// </summary>
        /// <value>
        ///   A <see cref="System.Boolean"/> value that is <c>true</c> if the user actually authenticated; otherwise <c>false</c>.
        /// </value>
        /// <remarks>
        /// Under the PersonSession model authentication strength lives on the
        /// current <see cref="PersonSession"/>.
        /// </remarks>
        [NotMapped]
        [LavaVisible]
        [RockObsolete( "21.0" )]
        [System.Obsolete( "Authentication state now lives on PersonSession. Read RockRequestContext.PersonSession or call RockRequestContext.MeetsRequirement(...) instead." )]
        public virtual bool IsAuthenticated
        {
            get
            {
                var personSession = Rock.Net.RockRequestContextAccessor.Current?.PersonSession;
                if ( personSession == null || !personSession.IsActive )
                {
                    return false;
                }

                return !personSession.IsImpersonated();
            }
        }

        /// <summary>
        /// Gets a flag indicating if the User is two-factor authenticated.
        /// </summary>
        /// <value>
        ///   A <see cref="System.Boolean"/> value that is <c>true</c> if the user is two-factor authenticated; otherwise <c>false</c>.
        /// </value>
        /// <remarks>
        /// Under the PersonSession model two-factor recency lives on the
        /// current <see cref="PersonSession"/>.
        /// </remarks>
        [NotMapped]
        [RockObsolete( "21.0" )]
        [System.Obsolete( "Two-factor state now lives on PersonSession. Call RockRequestContext.MeetsRequirement(AuthenticationRequirement.MultiFactor) instead." )]
        public virtual bool IsTwoFactorAuthenticated
        {
            get
            {
                var requestContext = Rock.Net.RockRequestContextAccessor.Current;
                if ( requestContext == null )
                {
                    return false;
                }

                return requestContext.MeetsRequirement( Rock.Enums.Security.AuthenticationRequirement.MultiFactor );
            }
        }

        #region Static Methods

        /// <summary>
        /// Returns the UserName of the user that is currently logged in.
        /// </summary>
        /// <returns>A <see cref="System.String"/> representing the UserName of the user that is currently logged in.</returns>
        [Obsolete( "Use RockRequestContext.CurrentUser instead." )]
        [RockObsolete( "21.0" )]
        public static string GetCurrentUserName()
        {
#if REVIEW_NETFRAMEWORK
            if ( HostingEnvironment.IsHosted )
            {
                HttpContext current = HttpContext.Current;
                if ( current != null && current.User != null )
                {
                    return current.User.Identity.Name;
                }
            }
#else
            var requestContext = Rock.Net.RockRequestContextAccessor.Current;
            if ( requestContext != null )
            {
                return requestContext.CurrentUser?.UserName ?? string.Empty;
            }
#endif

            IPrincipal currentPrincipal = Thread.CurrentPrincipal;
            if ( currentPrincipal?.Identity == null )
            {
                return string.Empty;
            }

            /*
                The legacy `rckipid=` identity-name parsing branch is gone:
                under the PersonSession model the `.ROCK` cookie no longer
                carries `rckipid=` in the identity name. User-token email
                flows are now established by
                `PersonSessionService.ProcessImpersonationToken`, which
                creates a UserToken `PersonSession` and emits a standard
                new-format cookie; by the time this method runs, the
                identity name is already the impersonated user's UserName
                directly.
            */
            return currentPrincipal.Identity.Name;
        }

        #endregion
    }
}
