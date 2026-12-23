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
using System.Data.Entity.Infrastructure;
using System.Data.SqlClient;
using System.Linq;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Net;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Model;

public partial class PersonSessionService
{
    #region Constants

    /// <summary>
    /// How recently the person must have provided any credential (password,
    /// SMS, TOTP, etc.) for the session to report
    /// <see cref="AuthenticationStrength.Elevated"/>.
    /// </summary>
    private const int ElevatedWindowMinutes = 30;

    /// <summary>
    /// How recently the person must have provided MFA (primary credential plus
    /// a second factor, entered concurrently) for the session to report
    /// <see cref="AuthenticationStrength.MultiFactor"/>.
    /// </summary>
    private const int MultiFactorWindowMinutes = 60;

    /// <summary>
    /// Current schema version stamped into the <c>v</c> field of
    /// <see cref="PersonSessionCookiePayload"/>. Bumps <strong>only</strong>
    /// on breaking changes to existing field meanings. <c>ResolveSessionForRequest</c>
    /// reissues a fresh cookie when a presented cookie's <c>v</c> is older
    /// than this constant.
    /// </summary>
    internal const int CookiePayloadVersion = 1;

    /// <summary>
    /// The purpose the auth cookie is encrypted for. Changing this value signs
    /// everyone out.
    /// </summary>
    internal const string AuthCookieEncryptionPurpose = "Rock.PersonSession.AuthCookie";

    #endregion Constants

    /// <summary>
    /// Overrides the background unregister for this service instance in tests.
    /// </summary>
    internal Action<int, string> StartPushUnregister { get; set; }

    /// <summary>
    /// Tests can model a church's cookie timeout independently of the test host.
    /// </summary>
    internal TimeSpan? ChatCookieTimeout { get; set; }

    #region Auth Cookie Settings

    /// <summary>
    /// The configured <c>.ROCK</c> authentication cookie name.
    /// </summary>
    /// <remarks>
    /// The single seam for the auth cookie name, so the value has one place to
    /// change; use this property anywhere in the service that needs it.
    /// </remarks>
    internal static string AuthCookieName
    {
#if NETFRAMEWORK
        get => System.Web.Security.FormsAuthentication.FormsCookieName;
#else
        get => ".ROCK";
#endif
    }

    /// <summary>
    /// The name of the companion "breadcrumb" cookie that records the
    /// <c>Domain</c> the auth cookie (<see cref="AuthCookieName"/>) was issued
    /// under, so sign-out can delete the auth cookie at that exact scope.
    /// </summary>
    /// <remarks>
    /// A browser never sends a cookie's <c>Domain</c> attribute back to the
    /// server, and a cookie can only be expired by re-stating a matching
    /// (name, domain, path). When the auth cookie is issued for a shared
    /// (cross-subdomain) domain, this companion stores that domain so the
    /// deletion on sign-out matches even if the <c>DOMAINS_SHARING_LOGINS</c>
    /// defined type changes in between.
    /// </remarks>
    internal static string AuthCookieDomainName => $"{AuthCookieName}_DOMAIN";

    /// <summary>
    /// The configured auth cookie timeout, used as the upper bound on the
    /// browser-side <c>Expires</c> attribute under the
    /// <c>MIN( PersonSession.ExpiresDateTime ?? MaxValue, Now + Timeout )</c>
    /// formula. Defaults to 30 days (43200 minutes).
    /// </summary>
    /// <remarks>
    /// The single seam for the auth cookie timeout, so the value has one place
    /// to change.
    /// </remarks>
    internal static TimeSpan AuthCookieTimeout
    {
#if NETFRAMEWORK
        get => System.Web.Security.FormsAuthentication.Timeout;
#else
        get => TimeSpan.FromMinutes( 43200 );
#endif
    }

    #endregion Auth Cookie Settings

    #region Recency Thresholds

    /// <summary>
    /// The cutoff <see cref="DateTime"/> a session's
    /// <c>LastStepUpAuthenticationDateTime</c> must be at or after to report
    /// <see cref="AuthenticationStrength.Elevated"/>.
    /// </summary>
    /// <returns>The threshold <see cref="DateTime"/>.</returns>
    public static DateTime GetElevatedAuthenticationThreshold()
    {
        return RockDateTime.Now.AddMinutes( -ElevatedWindowMinutes );
    }

    /// <summary>
    /// The cutoff <see cref="DateTime"/> a session's
    /// <c>LastMultiFactorAuthenticationDateTime</c> must be at or after to
    /// report <see cref="AuthenticationStrength.MultiFactor"/>.
    /// </summary>
    /// <returns>The threshold <see cref="DateTime"/>.</returns>
    public static DateTime GetMultiFactorAuthenticationThreshold()
    {
        return RockDateTime.Now.AddMinutes( -MultiFactorWindowMinutes );
    }

    #endregion Recency Thresholds

    #region Session Creation

    /// <summary>
    /// Populates and returns a new <see cref="PersonSession"/> entity for the
    /// supplied person, stamped with the shared invariants every creation flow
    /// needs. Does NOT save; callers are expected to <c>Add</c> the result to
    /// the rock context and call <c>SaveChanges</c>.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope.</param>
    /// <param name="personAliasId">The <c>PersonAlias.Id</c> that owns the session.</param>
    /// <param name="creationSource">The creation source to stamp on the new row.</param>
    /// <returns>A populated, unsaved <see cref="PersonSession"/>.</returns>
    private PersonSession PopulateNewSession( RockRequestContext requestContext, int personAliasId, PersonSessionCreationSource creationSource )
    {
        var now = RockDateTime.Now;

        return new PersonSession
        {
            PersonAliasId = personAliasId,
            IsActive = true,
            IsPersistent = false,
            IssuedDateTime = now,
            LastActivityDateTime = now,
            CreationSource = creationSource,
            InteractionDeviceTypeId = ResolveInteractionDeviceTypeId( requestContext ),
        };
    }

    /// <summary>
    /// Resolves the supplied <paramref name="requestContext"/>'s User-Agent to
    /// an <c>InteractionDeviceType.Id</c> via the same find-or-create
    /// pattern <see cref="InteractionService"/> uses. Returns null when
    /// <paramref name="requestContext"/> is null (background job, server-side
    /// test, etc.) or when the User-Agent cannot be parsed into the required
    /// browser / OS / client-type triple.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c>.</param>
    /// <returns>The <c>InteractionDeviceType</c> row's <c>Id</c>, or <c>null</c>.</returns>
    private int? ResolveInteractionDeviceTypeId( RockRequestContext requestContext )
    {
        var clientInformation = requestContext?.ClientInformation;
        var browserInfo = clientInformation?.BrowserInfo;
        var deviceOs = browserInfo?.GetOSFamilyVersion();
        var deviceApplication = browserInfo?.GetBrowserFamilyVersion();
        var deviceClientType = browserInfo?.ClientType;

        if ( browserInfo == null
            || deviceOs.IsNullOrWhiteSpace()
            || deviceApplication.IsNullOrWhiteSpace()
            || deviceClientType.IsNullOrWhiteSpace() )
        {
            return null;
        }

        return new InteractionService( Context as RockContext )
            .GetInteractionDeviceTypeId( deviceApplication, deviceOs, deviceClientType, clientInformation.UserAgent );
    }

    /// <summary>
    /// Populates a new <see cref="PersonSession"/> for a regular
    /// authentication via an <c>AuthenticationComponent</c> (web login,
    /// mobile login, TV login, Auth0, or any other
    /// <c>IExternalRedirectAuthentication</c> provider).
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope.</param>
    /// <param name="personAliasId">The <c>PersonAlias.Id</c> for the authenticating person.</param>
    /// <param name="userLoginId">The <c>UserLogin.Id</c> that performed the authentication.</param>
    /// <param name="authComponentEntityTypeId">The <c>EntityType.Id</c> of the <c>AuthenticationComponent</c> that handled the request.</param>
    /// <param name="isPersistent">Whether the session was created from a "remember me" login.</param>
    /// <param name="mfaRecency">When supplied, the moment the MFA event occurred. Pass <c>null</c> to leave the MFA timestamp null.</param>
    /// <returns>A populated, unsaved <see cref="PersonSession"/>. The caller is responsible for adding it to the context and saving.</returns>
    /// <remarks>
    /// This method is intended to be <c>internal</c>. It is exposed as
    /// <c>public</c> solely so the WebForms <c>AttendanceSelfEntry</c> block in
    /// RockWeb can call it — RockWeb's runtime-generated assembly name cannot be
    /// granted <c>InternalsVisibleTo</c>. It should be reverted to
    /// <c>internal</c> once that block is converted to Obsidian. The
    /// <c>[RockInternal]</c> attribute keeps it out of the documented public API
    /// surface in the meantime.
    /// </remarks>
    [RockInternal( "21.0", keepInternalForever: true )]
    public PersonSession StartComponentSession( RockRequestContext requestContext, int personAliasId, int userLoginId, int authComponentEntityTypeId, bool isPersistent, DateTime? mfaRecency = null )
    {
        /*
            10/28/26 - CLAUDE

            PIN logins only authorize a single action (such as entering the
            check-in supervisor screen); they are never a sign-in. Every sign-in
            entry point already filters them out, but the obsolete public
            helpers (Authorization.GetSimpleAuthCookie and
            MobileHelper.GetAuthenticationToken) accept any username and reach
            this method. Refusing here keeps a PIN login from ever becoming a
            session, whatever the caller.

            Reason: A PIN login must never become a sign-in session.
        */
        if ( IsPinAuthenticationComponent( authComponentEntityTypeId ) )
        {
            throw new InvalidOperationException( "PIN authentication cannot start a sign-in session." );
        }

        var session = PopulateNewSession( requestContext, personAliasId, PersonSessionCreationSource.Component );

        session.UserLoginId = userLoginId;
        session.AuthenticationComponentId = authComponentEntityTypeId;
        session.IsPersistent = isPersistent;
        session.LastStepUpAuthenticationDateTime = RockDateTime.Now;
        session.LastMultiFactorAuthenticationDateTime = mfaRecency;

        return session;
    }

    /// <summary>
    /// Populates a new <see cref="PersonSession"/> for an admin-initiated
    /// impersonation handoff. Copies the impersonator's recency timestamps so
    /// MFA-required pages continue to grant access during impersonation, and
    /// stamps the impersonator's prior <c>PersonSession.Guid</c> and
    /// prior browser-session id onto the new row via
    /// <see cref="PersonSessionAdminImpersonationSettings"/> so
    /// <see cref="EndImpersonationAndRestore"/> can revert both later.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope.</param>
    /// <param name="targetPersonAliasId">The <c>PersonAlias.Id</c> of the person being impersonated.</param>
    /// <param name="impersonatorSession">The admin's prior <see cref="PersonSession"/>.</param>
    /// <param name="impersonatorBrowserSessionId">The admin's browser-session id (<see cref="RockRequestContext.SessionGuid"/>) before impersonation started. This is the <c>InteractionSession.Guid</c> the admin's activity is tracked under, whether or not that row exists yet.</param>
    /// <returns>A populated, unsaved <see cref="PersonSession"/>. The caller is responsible for adding it to the context and saving.</returns>
    internal PersonSession StartImpersonationSession( RockRequestContext requestContext, int targetPersonAliasId, PersonSession impersonatorSession, Guid impersonatorBrowserSessionId )
    {
        if ( impersonatorSession == null )
        {
            throw new ArgumentNullException( nameof( impersonatorSession ) );
        }

        var session = PopulateNewSession( requestContext, targetPersonAliasId, PersonSessionCreationSource.Impersonation );

        // Copy recency from the impersonator's prior session. Null source
        // values stay null on the new session - the spec intentionally avoids
        // a "stamp to now" fallback so admins who haven't recently
        // authenticated do not get a fresh recency window for free.
        session.LastStepUpAuthenticationDateTime = impersonatorSession.LastStepUpAuthenticationDateTime;
        session.LastMultiFactorAuthenticationDateTime = impersonatorSession.LastMultiFactorAuthenticationDateTime;

        session.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = impersonatorSession.Guid,
            ImpersonatorInteractionSessionGuid = impersonatorBrowserSessionId,
        } );

        // Spec's InteractionSession sync table calls for a fresh
        // InteractionSession on impersonation start. Regenerate the
        // browser-session identifier so the next interaction-tracking call
        // creates a new InteractionSession row tied to the impersonation
        // PersonSession, leaving the impersonator's prior row queryable
        // via PersonSessionAdminImpersonationSettings.ImpersonatorInteractionSessionGuid
        // for EndImpersonationAndRestore to re-point to later.
        requestContext?.RegenerateBrowserSessionId();

        return session;
    }

    /// <summary>
    /// Populates a new <see cref="PersonSession"/> for a user-token
    /// (<c>rckipid</c> email-link) flow. Stamps the originating
    /// <c>PersonToken.Guid</c> via <see cref="PersonSessionUserTokenSettings"/>
    /// so per-request page-scope re-validation can check the source token on
    /// every page load.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope.</param>
    /// <param name="targetPersonAliasId">The <c>PersonAlias.Id</c> of the token's target person.</param>
    /// <param name="token">The source <see cref="PersonToken"/>.</param>
    /// <returns>A populated, unsaved <see cref="PersonSession"/>. The caller is responsible for adding it to the context and saving.</returns>
    internal PersonSession StartUserTokenSession( RockRequestContext requestContext, int targetPersonAliasId, PersonToken token )
    {
        if ( token == null )
        {
            throw new ArgumentNullException( nameof( token ) );
        }

        var session = PopulateNewSession( requestContext, targetPersonAliasId, PersonSessionCreationSource.UserToken );

        session.SetAdditionalSettings( new PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = token.Guid,
        } );

        return session;
    }

    /// <summary>
    /// Finds the <see cref="UserLogin"/> whose API key matches
    /// <paramref name="apiKey"/>, when that login may sign in. A login is
    /// refused when it is not confirmed, is locked out, or is a REST key
    /// that has been turned off (its person record is inactive).
    /// </summary>
    /// <remarks>
    /// Callers apply their own purpose rules (for example, MCP keys are only
    /// valid on actions that accept the MCP scope) before calling
    /// <see cref="SignInWithApiKey(RockRequestContext, UserLogin)"/>.
    /// <c>public</c> only because the upload handlers in RockWeb call it.
    /// </remarks>
    /// <param name="apiKey">The API key sent with the request.</param>
    /// <returns>The <see cref="UserLogin"/> with its <c>Person</c> loaded, or <c>null</c> if no usable login matches.</returns>
    [RockInternal( "21.0", keepInternalForever: true )]
    public UserLogin GetApiKeyUserLogin( string apiKey )
    {
        if ( apiKey.IsNullOrWhiteSpace() )
        {
            return null;
        }

        var userLogin = new UserLoginService( ( RockContext ) Context )
            .Queryable( "Person" )
            .Where( u => u.ApiKey == apiKey )
            .FirstOrDefault();

        if ( userLogin == null
            || userLogin.IsConfirmed == false
            || userLogin.IsLockedOut == true
            || IsRevokedRestKey( userLogin ) )
        {
            return null;
        }

        return userLogin;
    }

    /// <summary>
    /// Signs the request in as an API key <see cref="UserLogin"/> returned by
    /// <see cref="GetApiKeyUserLogin(string)"/>: sets the identity on
    /// <paramref name="requestContext"/>, attaches the long-lived
    /// <see cref="PersonSessionCreationSource.ApiKey"/> session (created on
    /// first use) and records activity on it.
    /// </summary>
    /// <remarks>
    /// <c>public</c> only because the upload handlers in RockWeb call it.
    /// </remarks>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <param name="userLogin">The API key <see cref="UserLogin"/>.</param>
    /// <returns>The attached <see cref="PersonSession"/>, or <c>null</c> when the login has no person.</returns>
    [RockInternal( "21.0", keepInternalForever: true )]
    public PersonSession SignInWithApiKey( RockRequestContext requestContext, UserLogin userLogin )
    {
        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        if ( userLogin == null )
        {
            throw new ArgumentNullException( nameof( userLogin ) );
        }

        requestContext.SetCurrentIdentity( userLogin.Person, userLogin );

        if ( !userLogin.PersonId.HasValue )
        {
            return null;
        }

        var session = FindOrCreateApiKeySession( requestContext, userLogin );
        requestContext.SetPersonSession( session );

        new Rock.Tasks.UpdatePersonSessionLastActivity.Message
        {
            PersonSessionId = session.Id,
            LastActivityDateTime = RockDateTime.Now,
        }.SendIfNeeded();

        return session;
    }

    /// <summary>
    /// Determines whether the login belongs to a REST key whose person
    /// record has been set to inactive, which is what turning off the Active
    /// switch on the REST Key page does.
    /// </summary>
    /// <param name="userLogin">The login to check.</param>
    /// <returns><c>true</c> if the login is an inactive REST key; otherwise <c>false</c>.</returns>
    private static bool IsRevokedRestKey( UserLogin userLogin )
    {
        var person = userLogin.Person;

        return person != null
            && person.RecordTypeValueId == DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_RESTUSER.AsGuid() )
            && person.RecordStatusValueId == DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE.AsGuid() );
    }

    /// <summary>
    /// Finds the active <see cref="PersonSession"/> for the supplied
    /// <see cref="UserLogin"/>'s <c>ApiKey</c>, or creates one if none exists.
    /// Saves the new row internally on a create. <c>SaveChanges</c> is called
    /// when a new session is created.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope.</param>
    /// <param name="userLogin">The <see cref="UserLogin"/> whose API key authenticated the request. Must have a non-null <c>PersonId</c> with a primary alias.</param>
    /// <returns>The active <c>ApiKey</c>-source <see cref="PersonSession"/>.</returns>
    internal PersonSession FindOrCreateApiKeySession( RockRequestContext requestContext, UserLogin userLogin )
    {
        if ( userLogin == null )
        {
            throw new ArgumentNullException( nameof( userLogin ) );
        }

        if ( userLogin.PersonId == null )
        {
            throw new ArgumentException( $"UserLogin {userLogin.Id} has no associated Person.", nameof( userLogin ) );
        }

        var rockContext = Context as RockContext;

        var existing = FindActiveApiKeySession( userLogin.Id );
        if ( existing != null )
        {
            return existing;
        }

        var personAliasId = ( userLogin.Person?.PrimaryAliasId )
            ?? throw new InvalidOperationException( $"Person {userLogin.PersonId.Value} has no primary alias; cannot create ApiKey PersonSession." );

        var session = PopulateNewSession( requestContext, personAliasId, PersonSessionCreationSource.ApiKey );
        session.UserLoginId = userLogin.Id;
        session.IsPersistent = true;

        Add( session );

        try
        {
            rockContext.SaveChanges();
            return session;
        }
        catch ( DbUpdateException ex ) when ( IsUniqueConstraintViolation( ex ) )
        {
            rockContext.Entry( session ).State = System.Data.Entity.EntityState.Detached;

            return FindActiveApiKeySession( userLogin.Id );
        }
    }

    /// <summary>
    /// Finds the <see cref="PersonSession"/> created during a previous legacy
    /// <c>FormsAuthenticationTicket</c> upgrade for the supplied
    /// <paramref name="userLoginId"/> and <paramref name="ticketIssueDate"/>,
    /// or creates one if none exists. <c>SaveChanges</c> is called
    /// when a new session is created.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope.</param>
    /// <param name="userLoginId">The <c>UserLogin.Id</c> resolved from the legacy ticket's <c>Name</c> field.</param>
    /// <param name="ticketIssueDate">The legacy ticket's issue date in organization time. Truncated to whole seconds and stored as the new row's <see cref="PersonSession.IssuedDateTime"/> so repeated presentations resolve to the same row and the <c>RejectAuthenticationCookiesIssuedBefore</c> kill switch stays correct for upgraded sessions. See the engineering note in the method body for why the sub-second precision is dropped.</param>
    /// <returns>The <see cref="PersonSession"/> matching the composite key, or a newly created one.</returns>
    internal PersonSession FindOrCreateLegacyUpgradeSession( RockRequestContext requestContext, int userLoginId, DateTime ticketIssueDate )
    {
        return FindOrCreateLegacyUpgradeSession( requestContext, userLoginId, ticketIssueDate, false );
    }

    /// <summary>
    /// Finds the <see cref="PersonSession"/> created during a previous legacy
    /// <c>FormsAuthenticationTicket</c> upgrade, or creates one if none exists.
    /// See <see cref="FindOrCreateLegacyUpgradeSession(RockRequestContext, int, DateTime)"/>.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope.</param>
    /// <param name="userLoginId">The <c>UserLogin.Id</c> resolved from the legacy ticket's <c>Name</c> field.</param>
    /// <param name="ticketIssueDate">The legacy ticket's issue date in organization time.</param>
    /// <param name="isTwoFactorAuthenticated"><c>true</c> if the legacy ticket's <c>IsTwoFactorAuthenticated</c> flag was set; a newly created session then records that a second factor was completed.</param>
    /// <returns>The <see cref="PersonSession"/> matching the composite key, or a newly created one.</returns>
    internal PersonSession FindOrCreateLegacyUpgradeSession( RockRequestContext requestContext, int userLoginId, DateTime ticketIssueDate, bool isTwoFactorAuthenticated )
    {
        var rockContext = Context as RockContext;

        /*
            9/9/26 - CLAUDE

            Truncate the ticket's IssueDate to whole seconds before it is used
            as a lookup key or an insert value. PersonSession.IssuedDateTime is
            a SQL `datetime` column, which rounds stored values to a ~3.33 ms
            grid, but FormsAuthenticationTicket.IssueDate carries full DateTime
            tick precision. Matching the grid-rounded stored value against the
            raw high-precision value with `==` (see FindLegacyUpgradeSession)
            failed whenever the sub-grid remainder was non-zero, which is why
            the concurrent-insert recovery re-find below resolved only
            intermittently. Whole seconds are exactly representable on the
            `datetime` grid, so the C# value and the stored value are identical
            and the equality is stable. Two distinct legacy tickets for the
            same UserLogin issued within the same second collapse to one row,
            which is acceptable for an idempotent upgrade, and truncating
            toward the past keeps the RejectAuthenticationCookiesIssuedBefore
            kill switch on the safe side.

            Reason: Prevent intermittent legacy-cookie upgrade failures from datetime precision loss.
        */
        ticketIssueDate = ticketIssueDate.AddTicks( -( ticketIssueDate.Ticks % TimeSpan.TicksPerSecond ) );

        var existing = FindLegacyUpgradeSession( userLoginId, ticketIssueDate );
        if ( existing != null )
        {
            return existing;
        }

        var userLogin = new UserLoginService( rockContext ).GetInclude( userLoginId, u => u.Person );
        if ( userLogin?.PersonId == null )
        {
            throw new InvalidOperationException( $"UserLogin {userLoginId} not found or has no associated Person; cannot upgrade legacy session." );
        }

        var personAliasId = userLogin.Person?.PrimaryAliasId
            ?? throw new InvalidOperationException( $"Person {userLogin.PersonId.Value} has no primary alias; cannot upgrade legacy session." );

        var session = PopulateNewSession( requestContext, personAliasId, PersonSessionCreationSource.Legacy );
        session.UserLoginId = userLoginId;
        session.IsPersistent = true;
        session.IssuedDateTime = ticketIssueDate;

        /*
            12/10/26 - CLAUDE

            Honor the legacy ticket's IsTwoFactorAuthenticated flag so people
            whose account protection profile requires two-factor
            authentication are not signed out at rollout. That check only asks
            whether the session ever completed a second factor (see
            PersonSession.IsAccountProtectionTwoFactorRequirementSatisfied).

            The flag carries no time, and the ticket's IssueDate may be a
            sliding-expiration renewal rather than the login itself, so the
            stamp is kept just outside the MultiFactor recency window. The
            upgraded session therefore never reports MultiFactor strength.

            Reason: Keep two-factor sign-ins valid across the legacy cookie upgrade.
        */
        if ( isTwoFactorAuthenticated )
        {
            var outsideRecencyWindow = GetMultiFactorAuthenticationThreshold().AddMinutes( -1 );

            session.LastMultiFactorAuthenticationDateTime = ticketIssueDate < outsideRecencyWindow
                ? ticketIssueDate
                : outsideRecencyWindow;
        }

        Add( session );

        try
        {
            rockContext.SaveChanges();
            return session;
        }
        catch ( DbUpdateException ex ) when ( IsUniqueConstraintViolation( ex ) )
        {
            rockContext.Entry( session ).State = System.Data.Entity.EntityState.Detached;

            return FindLegacyUpgradeSession( userLoginId, ticketIssueDate );
        }
    }

    /// <summary>
    /// Finds the active <see cref="PersonSession"/> for the supplied Api Key
    /// <see cref="UserLogin"/>.
    /// </summary>
    /// <remarks>
    /// Filters out sessions whose <see cref="PersonSession.ExpiresDateTime"/>
    /// has passed even when their <c>IsActive</c> flag is still true (Rock
    /// Cleanup is the canonical writer that flips <c>IsActive = false</c>
    /// on expiration; until that job runs there can be expired-but-active
    /// rows). Returning one of those would cause the caller's next request
    /// to hit <c>ResolveSessionForRequest</c>'s expiration check and
    /// immediately log the device out — the exact regression the
    /// find-or-create path is supposed to prevent. Excluding them here
    /// pushes the caller into the "create new" branch instead. Today
    /// ApiKey sessions are documented as durable (no
    /// <c>ExpiresDateTime</c>); the filter is a defensive guarantee
    /// against future changes that introduce one.
    /// </remarks>
    /// <param name="userLoginId">The identifier of the <see cref="UserLogin"/> representing the Api Key.</param>
    /// <returns>The first matching active session for the Api Key.</returns>
    private PersonSession FindActiveApiKeySession( int userLoginId )
    {
        var now = RockDateTime.Now;
        return Queryable()
            .Where( s => s.UserLoginId == userLoginId
                && s.CreationSource == PersonSessionCreationSource.ApiKey
                && s.IsActive
                && ( s.ExpiresDateTime == null || s.ExpiresDateTime > now ) )
            .FirstOrDefault();
    }

    /// <summary>
    /// Makes <paramref name="session"/> the session of the current request and
    /// of the browser that sent it. Saves the session, writes the auth cookie
    /// and attaches the session to <paramref name="requestContext"/>. Any other
    /// session the request carried is ended because its cookie is replaced, and
    /// the browser-session identifier is regenerated when the person changes.
    /// </summary>
    /// <remarks>
    /// Every interactive sign-in should use this so that none of them leaves
    /// the replaced session active.
    /// </remarks>
    /// <param name="session">The session to use. Either one that was just returned by <see cref="StartComponentSession"/>, or one that is already tracked by this service's context.</param>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    [RockInternal( "21.0", keepInternalForever: true )]
    public void SignInWithSession( PersonSession session, RockRequestContext requestContext )
    {
        if ( session == null )
        {
            throw new ArgumentNullException( nameof( session ) );
        }

        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        var rockContext = Context as RockContext;
        var priorSession = requestContext.PersonSession;

        if ( priorSession != null && priorSession.Guid != session.Guid )
        {
            OriginalSession( Get( priorSession.Guid ), endChain: true );
        }

        if ( session.Id == 0 )
        {
            Add( session );
        }

        rockContext.SaveChanges();

        SetAuthCookie( session, requestContext );

        if ( priorSession != null && priorSession.PersonAliasId != session.PersonAliasId )
        {
            requestContext.RegenerateBrowserSessionId();
        }

        // CurrentPerson and CurrentUser derive from the session, and a new
        // session has no PersonAlias or UserLogin loaded yet.
        EnsureSessionIdentityLoaded( session, rockContext );
        requestContext.SetPersonSession( session );
    }

    /// <summary>
    /// Signs the named <see cref="UserLogin"/> in on the current request by
    /// starting a new <see cref="PersonSessionCreationSource.Component"/>
    /// session, saving it, writing the auth cookie and attaching the session
    /// to <paramref name="requestContext"/>. This backs the obsolete
    /// <c>Authorization.SetAuthCookie</c> overloads that plugins still call.
    /// Any prior session the request carried is marked inactive because its
    /// cookie is being replaced.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <param name="userName">The <see cref="UserLogin.UserName"/> to sign in.</param>
    /// <param name="isPersistent"><c>true</c> for a "remember me" session.</param>
    /// <param name="isTwoFactorAuthenticated"><c>true</c> if the caller completed a second factor; stamps <see cref="PersonSession.LastMultiFactorAuthenticationDateTime"/>.</param>
    /// <returns>The new <see cref="PersonSession"/>, or <c>null</c> when the login does not exist, is locked out, is not confirmed, is a PIN login, or has no person.</returns>
    [Obsolete( "Exists only to back the obsolete Authorization.SetAuthCookie. Use StartComponentSession + RockContext.SaveChanges + SetAuthCookie( session, requestContext ) instead." )]
    [RockObsolete( "21.0" )]
    internal PersonSession StartSessionForUserName(RockRequestContext requestContext, string userName, bool isPersistent, bool isTwoFactorAuthenticated )
    {
        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        var rockContext = Context as RockContext;
        var userLogin = new UserLoginService( rockContext ).GetByUserName( userName );

        // Refuse the same logins the legacy cookie upgrade refuses, which is
        // what happened to cookies written by the old SetAuthCookie body.
        var isUsableLogin = userLogin != null
            && userLogin.EntityTypeId.HasValue
            && userLogin.IsConfirmed == true
            && userLogin.IsLockedOut != true
            && !IsPinAuthenticationComponent( userLogin.EntityTypeId.Value );

        var personAliasId = isUsableLogin ? userLogin.Person?.PrimaryAliasId : null;

        if ( !personAliasId.HasValue )
        {
            return null;
        }

        var session = StartComponentSession(
            requestContext,
            personAliasId.Value,
            userLogin.Id,
            userLogin.EntityTypeId.Value,
            isPersistent,
            isTwoFactorAuthenticated ? RockDateTime.Now : ( DateTime? ) null );

        SignInWithSession( session, requestContext );

        return session;
    }

    /// <summary>
    /// Finds or creates the active <see cref="PersonSessionCreationSource.Component"/>
    /// <see cref="PersonSession"/> for a Mobile or TV device login. Reuses an
    /// existing active session when the device's <see cref="UserLogin"/>
    /// already has one (the "device token refresh" / "same-person re-login"
    /// case). Marks any prior <see cref="PersonSession"/> on
    /// <paramref name="requestContext"/> for a different <see cref="UserLogin"/>
    /// inactive (the "different person on the same device" case). Otherwise
    /// builds a new persistent session via <see cref="StartComponentSession"/>
    /// using the <see cref="UserLogin.EntityTypeId"/> as the authenticating
    /// component, and saves it. <c>SaveChanges</c> is called when this method
    /// mutates state.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope.</param>
    /// <param name="userLogin">The <see cref="UserLogin"/> that authenticated the device. Must have <c>EntityTypeId</c> (the authentication component) populated and a Person with a primary alias.</param>
    /// <returns>The reused or newly created <see cref="PersonSession"/>.</returns>
    internal PersonSession FindOrCreateDeviceComponentSession( RockRequestContext requestContext, UserLogin userLogin )
    {
        if ( userLogin == null )
        {
            throw new ArgumentNullException( nameof( userLogin ) );
        }

        if ( userLogin.PersonId == null )
        {
            throw new ArgumentException( $"UserLogin {userLogin.Id} has no associated Person.", nameof( userLogin ) );
        }

        if ( userLogin.EntityTypeId == null )
        {
            throw new ArgumentException( $"UserLogin {userLogin.Id} has no authentication component (EntityTypeId is null).", nameof( userLogin ) );
        }

        var rockContext = Context as RockContext;

        /*
            9/11/26 - DH

            Reuse is scoped to the device's OWN session - the one the current
            request resolved from the cookie IT presented
            (RockRequestContext.PersonSession) - never a UserLogin-wide lookup.
            Mobile / TV and web share the same Database UserLogin, so a
            UserLogin-wide "find any active Component session" reused a session
            belonging to a different client (e.g. the person's web session, even
            one created 30+ minutes earlier). Keying reuse on the presented
            cookie's PersonSession Guid mirrors the web Login flow, so each
            client keeps its own session. Component sessions carry no uniqueness
            constraint (see the AddPersonSessionModel migration), so multiple
            concurrent sessions per UserLogin - one per device / browser - are
            legitimate.

            Reason: A device login reuses only THIS device's session, never
            another client's.
        */
        var requestSession = requestContext?.PersonSession;
        var priorSession = ( requestSession != null && requestSession.Guid != Guid.Empty )
            ? Get( requestSession.Guid )
            : null;

        // Reuse the device's own session - the one the current request resolved
        // from the cookie it presented - REGARDLESS of its CreationSource, when
        // it is still an active, non-expired session for this UserLogin. This
        // covers device token refresh, same-person re-login, AND a legacy-cookie
        // client: the legacy upgrade already resolved the request to a Legacy
        // PersonSession and already emitted a new-format cookie for it, so
        // returning THAT session hands back a token for the same row. Creating a
        // new Component session here instead (and deactivating the Legacy one)
        // split the identity across two rows and left the response's .ROCK
        // cookie pointing at the now-inactive Legacy session, signing the device
        // out on its next request. Only an active, non-expired row is reusable -
        // Rock Cleanup is the canonical writer that flips IsActive on expiration,
        // so until it runs there can be expired-but-active rows; returning one
        // would fail ResolveSessionForRequest's expiration check on the next
        // request.
        if ( priorSession != null
            && priorSession.UserLoginId == userLogin.Id
            && priorSession.IsActive
            && ( priorSession.ExpiresDateTime == null || priorSession.ExpiresDateTime > RockDateTime.Now ) )
        {
            return priorSession;
        }

        // A prior session for a DIFFERENT person (account switch on this device)
        // is superseded by the new session: mark it inactive so it does not
        // linger active. A same-person prior that fell through above
        // (inactive / expired) is left alone for Rock Cleanup - deactivating a
        // same-person Legacy session here would break the composite-key
        // idempotency a non-migrating client (Rock TV) relies on.
        if ( priorSession != null && priorSession.IsActive && priorSession.UserLoginId != userLogin.Id )
        {
            priorSession.IsActive = false;
        }

        var personAliasId = ( userLogin.Person?.PrimaryAliasId )
            ?? throw new InvalidOperationException( $"Person {userLogin.PersonId.Value} has no primary alias; cannot create device PersonSession." );

        var session = StartComponentSession(
            requestContext,
            personAliasId,
            userLogin.Id,
            userLogin.EntityTypeId.Value,
            isPersistent: true );

        Add( session );
        rockContext.SaveChanges();

        return session;
    }

    /// <summary>
    /// Finds an active session created from a legacy <c>FormsAuthenticationTicket</c>
    /// upgrade path.
    /// </summary>
    /// <param name="userLoginId">The identifier of the <see cref="UserLogin"/> that was used in the ticket.</param>
    /// <param name="ticketIssueDate">The date the ticket was issued.</param>
    /// <returns>The first matching active session for the legacy ticket.</returns>
    private PersonSession FindLegacyUpgradeSession( int userLoginId, DateTime ticketIssueDate )
    {
        return Queryable()
            .Where( s => s.UserLoginId == userLoginId
                && s.CreationSource == PersonSessionCreationSource.Legacy
                && s.IssuedDateTime == ticketIssueDate )
            .FirstOrDefault();
    }

    /// <summary>
    /// Returns <c>true</c> when the supplied <see cref="DbUpdateException"/>
    /// wraps a SQL Server unique-constraint violation (error 2601 or 2627).
    /// </summary>
    /// <param name="ex">The exception to check.</param>
    /// <returns><c>true</c> if the exception is a unique-constraint violation; otherwise, <c>false</c>.</returns>
    internal static bool IsUniqueConstraintViolation( DbUpdateException ex )
    {
        if ( ex.GetBaseException() is not SqlException sqlException )
        {
            return false;
        }

        foreach ( SqlError error in sqlException.Errors )
        {
            if ( error.Number == 2601 || error.Number == 2627 )
            {
                return true;
            }
        }

        return false;
    }

    #endregion Session Creation

    #region Impersonation Query Helpers

    /// <summary>
    /// Returns the impersonator's prior <see cref="PersonSession"/> for an
    /// admin-impersonation session, or <c>null</c> if the session is not an
    /// admin-impersonation session or the restore reference is dangling.
    /// </summary>
    /// <param name="session">The <see cref="PersonSession"/> to look up.</param>
    /// <returns>The impersonator's prior session, or <c>null</c>.</returns>
    public PersonSession GetImpersonatorSession( PersonSession session )
    {
        if ( session == null || session.CreationSource != PersonSessionCreationSource.Impersonation )
        {
            return null;
        }

        var settings = session.GetAdditionalSettingsOrNull<PersonSessionAdminImpersonationSettings>();

        if ( settings == null || settings.ImpersonatorPersonSessionGuid == Guid.Empty )
        {
            return null;
        }

        // UserLogin is included because ResolveSessionForRequest checks it on
        // every impersonated request.
        return Queryable( "UserLogin" )
            .FirstOrDefault( s => s.Guid == settings.ImpersonatorPersonSessionGuid );
    }

    /// <summary>
    /// Ends an admin-impersonation session by marking the supplied
    /// <paramref name="session"/> inactive and resolving the impersonator's
    /// prior <see cref="PersonSession"/>. On a successful restore, the
    /// browser-session identifier (<c>RockSessionId</c>) on
    /// <paramref name="requestContext"/> is re-pointed at the impersonator's
    /// prior browser-session id so subsequent interaction tracking resumes
    /// against the admin's pre-impersonation <c>InteractionSession</c> row
    /// (or creates it, if the admin had no tracked interactions yet). The
    /// caller is responsible for reissuing the <c>.ROCK</c> cookie to point
    /// at the returned session. <c>SaveChanges</c> is called to mark the
    /// current session as inactive.
    /// </summary>
    /// <param name="session">The impersonation <see cref="PersonSession"/> to end.</param>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>, or <c>null</c> when no request is in scope (in which case browser-session restoration is skipped).</param>
    /// <returns>The impersonator's prior session, or <c>null</c> if it could not be found.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="session"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="session"/>'s <see cref="PersonSession.CreationSource"/> is anything other than <see cref="PersonSessionCreationSource.Impersonation"/>.</exception>
    internal PersonSession EndImpersonationAndRestore( PersonSession session, RockRequestContext requestContext )
    {
        if ( session == null )
        {
            throw new ArgumentNullException( nameof( session ) );
        }

        if ( session.CreationSource != PersonSessionCreationSource.Impersonation )
        {
            throw new InvalidOperationException( $"EndImpersonationAndRestore requires CreationSource = Impersonation; got {session.CreationSource}." );
        }

        var rockContext = Context as RockContext;
        var settings = session.GetAdditionalSettingsOrNull<PersonSessionAdminImpersonationSettings>();

        PersonSession priorSession = null;

        if ( settings != null && settings.ImpersonatorPersonSessionGuid != Guid.Empty )
        {
            priorSession = Get( settings.ImpersonatorPersonSessionGuid );
        }

        // Mark the current impersonation session inactive regardless of the
        // restore outcome. The SaveHook stamps InactiveDateTime.
        session.IsActive = false;
        rockContext.SaveChanges();

        if ( priorSession == null )
        {
            // The restore reference is dangling. Fail closed: the user
            // becomes anonymous rather than silently continuing as the
            // impersonated person OR silently dropping back to the admin.
            // Clear the `.ROCK` cookie so the NEXT request resolves
            // anonymously, and clear the session on THIS request's context so
            // the remainder of the current request is anonymous too. With the
            // unified identity invariant, clearing the session clears
            // CurrentPerson / CurrentUser as well - no separate identity reset
            // is needed.
            if ( requestContext != null )
            {
                UpdateBrowserChat( requestContext, prior: session );
                ExpireAuthCookie( requestContext );
                requestContext.SetPersonSession( null );
                requestContext.SetCurrentIdentity( null, null );
            }

            return null;
        }

        // Write the new auth cookie pointing at the restored session and
        // attach it to the request context so the remainder of this request
        // observes the admin's restored identity. CurrentPerson / CurrentUser
        // derive from the effective session, so loading the restored session's
        // PersonAlias.Person + UserLogin first is what makes the request
        // observe the admin (not the impersonated person) for the rest of the
        // request. Mirrors the start-side `ImpersonatePerson` shape so every
        // caller of either method gets the cookie + context write for free
        // without duplicating the follow-ups at each site.
        if ( requestContext != null )
        {
            /*
                10/28/26 - CLAUDE

                Re-point the browser-session identifier so interaction tracking
                resumes against the admin's pre-impersonation InteractionSession
                rather than the impersonation-period one, which stays in the
                database as a historical record.

                Only the id is restored, never a looked-up InteractionSession
                row. The admin's pre-impersonation id may not have a row yet
                (no tracked interaction had been written on it when they
                clicked Impersonate), and the next tracked interaction creates
                the row for that id anyway. Requiring the row made
                impersonation fail to start, and made a missing row sign the
                admin out on restore.

                Reason: The restore needs the browser-session id, not the row.
            */
            var priorBrowserSessionId = settings.ImpersonatorInteractionSessionGuid;

            if ( priorBrowserSessionId != Guid.Empty )
            {
                requestContext.SetBrowserSessionId( priorBrowserSessionId );
            }
            else
            {
                requestContext.RegenerateBrowserSessionId();
            }

            SetAuthCookie( priorSession, requestContext );
            EnsureSessionIdentityLoaded( priorSession, rockContext );
            requestContext.SetPersonSession( priorSession );
        }

        return priorSession;
    }

    /// <summary>
    /// Server-side orchestration of an admin-initiated impersonation handoff.
    /// Reads the admin's current <see cref="PersonSession"/> and
    /// browser-session id from <paramref name="context"/>,
    /// builds a new <see cref="PersonSessionCreationSource.Impersonation"/>
    /// session targeting <paramref name="targetPersonAliasId"/>, writes the
    /// new <c>.ROCK</c> cookie, attaches the new session to the request
    /// context, and records the impersonation start in
    /// <see cref="HistoryLogin"/>. No <see cref="PersonToken"/> row is
    /// written; the entire handoff is cookie-based.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lives on the service rather than on the Bio block's code-behind so
    /// the orchestration is mocked-database testable; Bio.ascx.cs is
    /// compiled at runtime and cannot be exercised from Rock.Tests. The
    /// caller (block) is reduced to a thin shim: call this method, then
    /// redirect to the configured target URL.
    /// </para>
    /// <para>
    /// Owns its own <see cref="RockContext"/> via
    /// <c>RockApp.Current.CreateRockContext()</c> so the test harness's
    /// mocked context factory can intercept; that pattern is the same one
    /// <c>UserLoginService.UpdateLastLogin</c> uses. The redirect to the
    /// configured target URL is intentionally NOT in this method, since
    /// the target URL is a block setting and the service should not know
    /// about it; with no <c>rckipid</c>-appending in this flow, the
    /// "no token in URL" property holds by construction.
    /// </para>
    /// </remarks>
    /// <param name="context">The current <see cref="RockRequestContext"/>.</param>
    /// <param name="targetPersonAliasId">The <c>PersonAlias.Id</c> of the person to impersonate.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the request has no active <see cref="PersonSession"/> (e.g., the admin's session expired between rendering the Impersonate button and clicking it).</exception>
    [RockInternal( "21.0", keepInternalForever: true )]
    public static void ImpersonatePerson( RockRequestContext context, int targetPersonAliasId )
    {
        if ( context == null )
        {
            throw new ArgumentNullException( nameof( context ) );
        }

        var impersonatorSession = context.PersonSession;
        if ( impersonatorSession == null || !impersonatorSession.IsActive )
        {
            // Defensive backstop: the Bio block's rendering check prevents
            // this from happening in normal flow, but the admin's session
            // could have expired between render and click. The caller is
            // responsible for surfacing this through the existing
            // session-expired error path rather than crashing.
            throw new InvalidOperationException( "Cannot impersonate: the current request has no active PersonSession." );
        }

        /*
            12/15/26 - CLAUDE

            An impersonation session has no page limit, does not follow the
            token's expiration and always satisfies the two-factor requirement.
            Those are only safe to grant to someone who signed in themselves and
            met their own two-factor requirement.

            Reason: Impersonation must not grant more than the current session already has.
        */
        if ( impersonatorSession.CreationSource == PersonSessionCreationSource.UserToken )
        {
            throw new InvalidOperationException( "You must log in before you can impersonate someone." );
        }

        var impersonator = context.CurrentPerson;
        var isTwoFactorRequired = impersonator != null
            && new SecuritySettingsService().SecuritySettings.RequireTwoFactorAuthenticationForAccountProtectionProfiles?.Contains( impersonator.AccountProtectionProfile ) == true;

        if ( isTwoFactorRequired && !impersonatorSession.IsAccountProtectionTwoFactorRequirementSatisfied() )
        {
            throw new InvalidOperationException( "You must log in with two-factor authentication before you can impersonate someone." );
        }

        {
            /*
                9/15/26 - CLAUDE

                This RockContext is intentionally NOT wrapped in a `using`. The impersonation
                session created below is handed to context.SetPersonSession, and CurrentPerson /
                CurrentUser derive from it for the rest of the request. Disposing the context here
                would sever lazy loading for that session - per the Rock rule "do not dispose
                RockContext prematurely; it kills lazy loading for any entities retrieved from that
                context" - so a later walk of the impersonated person's navigation properties would
                throw ObjectDisposedException. The context is released by GC once the request (and
                the session it holds) is gone. Mirrors the same treatment in Login.Authenticate;
                the enclosing braces are kept to scope the session-building locals. This becomes
                unnecessary once full-request DI provides a request-scoped RockContext.

                Reason: Keep the impersonation session's context alive for the rest of the request so lazy loading survives.
            */
            var rockContext = RockApp.Current.CreateRockContext();

            // Capture the admin's browser-session identifier (RockSessionId)
            // before StartImpersonationSession regenerates it, so
            // EndImpersonationAndRestore can re-point the browser back at the
            // admin's pre-impersonation InteractionSession.
            var impersonatorBrowserSessionId = context.SessionGuid;

            var service = new PersonSessionService( rockContext );

            var newSession = service.StartImpersonationSession(
                context,
                targetPersonAliasId,
                impersonatorSession,
                impersonatorBrowserSessionId );

            service.Add( newSession );
            rockContext.SaveChanges();

            // Write the new-format auth cookie via the request context.
            // SetAuthCookie reads the new session's Guid for the cookie's
            // sid field, and the cookie's Expires attribute is computed
            // from the new session's IsPersistent + ExpiresDateTime.
            service.SetAuthCookie( newSession, context );

            // Replace the cached PersonSession on the request context so the
            // remainder of this request observes the impersonated identity.
            // CurrentPerson / CurrentUser derive from the effective session
            // (see the identity invariant on RockRequestContext), so loading
            // the new session's PersonAlias.Person first is what makes the
            // request observe the impersonated person - an Impersonation
            // session has no UserLogin, so CurrentUser is correctly null. The
            // cookie alone takes effect on the NEXT request; this is the
            // in-request bridge.
            EnsureSessionIdentityLoaded( newSession, rockContext );
            context.SetPersonSession( newSession );

            // HistoryLogin audit trail. Mirrors the relevant fields from
            // the legacy UpdateLastLogin impersonation branch: PersonAliasId
            // points at the impersonated person, LoginContext = "Impersonation",
            // and ImpersonatedByPersonFullName carries the admin's name.
            // The legacy UserName field stored an obfuscated rckipid; under
            // the new model there is no rckipid, so the field is left null
            // (the admin / target identity is recoverable from PersonAliasId
            // + RelatedData).
            BuildImpersonationHistoryLogin( rockContext, newSession, impersonatorSession )
                .SaveAfterDelay();
        }
    }

    /// <summary>
    /// Materializes the <see cref="PersonSession.PersonAlias"/> (with its
    /// <see cref="PersonAlias.Person"/>) and <see cref="PersonSession.UserLogin"/>
    /// navigation properties on a session that is about to be handed to
    /// <see cref="RockRequestContext.SetPersonSession(PersonSession)"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="RockRequestContext.CurrentPerson"/> / <see cref="RockRequestContext.CurrentUser"/>
    /// derive from the effective <see cref="PersonSession"/> (see the identity
    /// invariant documented on <c>RockRequestContext</c>), so a freshly-created
    /// session - which carries only the <c>PersonAliasId</c> / <c>UserLoginId</c>
    /// foreign keys - must have these loaded or the current person / user would
    /// resolve to <c>null</c>. The request-entry factory
    /// (<see cref="ResolveSessionForRequest(RockRequestContext)"/>) eager-loads
    /// them; this does the same for sessions created mid-request (login,
    /// impersonation, restore). Idempotent: already-loaded navigations are left
    /// alone, and a session with no <c>UserLoginId</c> (impersonation / user-token)
    /// keeps a null <see cref="PersonSession.UserLogin"/>.
    /// </remarks>
    /// <param name="session">The session to populate; a <c>null</c> session is ignored.</param>
    /// <param name="rockContext">The context to load the navigation properties from.</param>
    internal static void EnsureSessionIdentityLoaded( PersonSession session, RockContext rockContext )
    {
        if ( session == null )
        {
            return;
        }

        if ( session.PersonAlias?.Person == null )
        {
            session.PersonAlias = new PersonAliasService( rockContext ).GetInclude( session.PersonAliasId, a => a.Person );
        }

        if ( session.UserLoginId.HasValue && session.UserLogin == null )
        {
            session.UserLogin = new UserLoginService( rockContext ).Get( session.UserLoginId.Value );
        }
    }

    /// <summary>
    /// Determines whether the specified authentication component entity type
    /// is <see cref="Rock.Security.Authentication.PINAuthentication"/>. PIN
    /// logins authorize a single action and must never start a session.
    /// </summary>
    /// <param name="authComponentEntityTypeId">The <c>EntityType.Id</c> of the authentication component.</param>
    /// <returns><c>true</c> if the component is PIN authentication; otherwise <c>false</c>.</returns>
    private static bool IsPinAuthenticationComponent( int authComponentEntityTypeId )
    {
        var entityType = EntityTypeCache.Get( authComponentEntityTypeId );

        return entityType?.Guid == SystemGuid.EntityType.AUTHENTICATION_PIN.AsGuid();
    }

    /// <summary>
    /// Builds (but does not save) the <see cref="HistoryLogin"/> audit row
    /// for an admin impersonation start. Resolves the impersonator's
    /// display name from the impersonator's <see cref="PersonSession.PersonAlias"/>.
    /// </summary>
    /// <remarks>
    /// Split from the call to <see cref="HistoryLogin.SaveAfterDelay"/> so
    /// mocked-database tests can assert on the built entity without
    /// running the real <c>Task.Run</c> background save path (which uses a
    /// non-mocked <c>RockContext</c>).
    /// </remarks>
    /// <param name="rockContext">The rock context to read the impersonator's <see cref="Person"/> through.</param>
    /// <param name="impersonationSession">The newly created <see cref="PersonSessionCreationSource.Impersonation"/> session.</param>
    /// <param name="impersonatorSession">The admin's prior <see cref="PersonSession"/>.</param>
    /// <returns>A populated <see cref="HistoryLogin"/> ready for <c>SaveAfterDelay</c>.</returns>
    internal static HistoryLogin BuildImpersonationHistoryLogin( RockContext rockContext, PersonSession impersonationSession, PersonSession impersonatorSession )
    {
        // Resolve the impersonator's full name through PersonAliasService so
        // we do not depend on a nav property being lazily loaded.
        // An admin can start an impersonation while already impersonating
        // someone. Follow the chain back so the admin who actually signed in is
        // recorded, not the person they were impersonating.
        var personSessionService = new PersonSessionService( rockContext );
        var originalSession = impersonatorSession;

        while ( personSessionService.GetImpersonatorSession( originalSession ) is PersonSession priorSession )
        {
            originalSession = priorSession;
        }

        var personAliasService = new PersonAliasService( rockContext );
        var impersonatorAlias = personAliasService.Get( originalSession.PersonAliasId );
        var impersonatorFullName = impersonatorAlias?.Person?.FullName;

        var historyLogin = new HistoryLogin
        {
            UserName = null,
            UserLoginId = null,
            PersonAliasId = impersonationSession.PersonAliasId,
            WasLoginSuccessful = true,
        };

        // Always stamp LoginContext = "Impersonation" so audit consumers can
        // filter by that field even when the impersonator's name cannot be
        // resolved (PersonAlias deleted between impersonation start and the
        // service's read, etc.).
        historyLogin.SetRelatedDataJson( new HistoryLoginRelatedData
        {
            ImpersonatedByPersonFullName = impersonatorFullName,
            LoginContext = "Impersonation",
        } );

        return historyLogin;
    }

    /// <summary>
    /// Builds (but does not save) the <see cref="HistoryLogin"/> audit row for
    /// a session that was started from a person token, such as an email link.
    /// </summary>
    /// <param name="userTokenSession">The new <see cref="PersonSessionCreationSource.UserToken"/> session.</param>
    /// <returns>A populated <see cref="HistoryLogin"/> ready for <c>SaveAfterDelay</c>.</returns>
    internal static HistoryLogin BuildPersonTokenHistoryLogin( PersonSession userTokenSession )
    {
        return new HistoryLogin
        {
            PersonAliasId = userTokenSession.PersonAliasId,
            WasLoginSuccessful = true,
        }.WithContext( "Person Token" );
    }

    #endregion Impersonation Query Helpers

    #region Impersonation Token Processing

    /// <summary>
    /// <para>
    /// Single Pattern B seam for every code path that inspects an <c>rckipid</c>
    /// query parameter on an incoming request. Applies the user-token
    /// impersonation matrix from the spec ("Test Plan / Impersonation:
    /// <c>ProcessImpersonationToken</c> matrix"):
    /// </para>
    /// <list type="number">
    ///     <item>Invalid, expired, revoked, over-<c>UsageLimit</c>, or out-of-page-scope token: mark any current session inactive, expire the cookie, return redirect-required.</item>
    ///     <item>Current session is <see cref="PersonSessionCreationSource.UserToken"/> and references this same <c>PersonToken</c>: no session change, no <c>TimesUsed</c> increment, return redirect-required.</item>
    ///     <item>Current session is <see cref="PersonSessionCreationSource.Component"/> for the token's target person: no session change, return redirect-required. <c>TimesUsed</c> still increments per the strict literal spec wording: Component sessions reference no token, so the incoming token "differs."</item>
    ///     <item>All other cases (Anonymous, Impersonation, ApiKey, Legacy, mismatched Component, mismatched UserToken): mark any current session inactive, create a new <see cref="PersonSessionCreationSource.UserToken"/> session for the token's target, write the new cookie, return redirect-required.</item>
    /// </list>
    /// <para>
    /// Redirect-required is always <c>true</c> on return: anywhere this helper
    /// is called, the <c>rckipid</c> MUST come out of the URL so it does not
    /// persist in browser history, get re-processed on the next page load, or
    /// leak via referer.
    /// </para>
    /// </summary>
    /// <param name="rckipidToken">The <c>rckipid</c> token value lifted from the request's query string.</param>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <param name="currentPageId">The <c>Page.Id</c> the request is targeting, used to enforce a page-scoped token. Pass <c>null</c> when called from a non-page context (e.g. an API controller).</param>
    /// <returns>An <see cref="ImpersonationProcessResult"/> capturing the resulting session and the redirect signal.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="requestContext"/> is null.</exception>
    internal ImpersonationProcessResult ProcessImpersonationToken( string rckipidToken, RockRequestContext requestContext, int? currentPageId = null )
    {
        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        var rockContext = Context as RockContext;
        var personToken = new PersonTokenService( rockContext ).GetByImpersonationToken( rckipidToken );

        // Token validity. The rules below collapse into matrix rule 1 ("token
        // not usable"): mark any current session inactive, expire the cookie,
        // and return the redirect signal so the caller can strip rckipid from
        // the URL. The usage limit is checked separately, after the same-token
        // rule (see the note there). A page-scoped
        // token presented to a non-page context (currentPageId == null, e.g.
        // an API request) is also rejected: the scope's intent is to confine
        // the token to one page, so absence of a page identifier fails the
        // check rather than passes it.
        var now = RockDateTime.Now;
        var isTokenInvalid =
            personToken == null
            || personToken.PersonAlias == null
            || ( personToken.ExpireDateTime.HasValue && personToken.ExpireDateTime.Value < now )
            || ( personToken.PageId.HasValue && personToken.PageId.Value != currentPageId );

        if ( isTokenInvalid )
        {
            return EndSessionForUnusableToken( requestContext );
        }

        var currentSession = requestContext.PersonSession;

        // Rule 2: current session is a UserToken session AND references this
        // same source PersonToken. No new session row, no TimesUsed
        // increment, since the token has already done its work for this browser.
        // Returning the unchanged session lets the caller redirect to the
        // clean URL without disturbing the existing identity.
        if ( currentSession != null
            && currentSession.CreationSource == PersonSessionCreationSource.UserToken )
        {
            var currentSettings = currentSession.GetAdditionalSettingsOrNull<PersonSessionUserTokenSettings>();
            if ( currentSettings != null && currentSettings.OriginatingPersonTokenGuid == personToken.Guid )
            {
                return new ImpersonationProcessResult
                {
                    IsRedirectRequired = true,
                    Session = currentSession,
                };
            }
        }

        /*
            12/10/26 - CLAUDE

            The usage limit is checked only after the same-token rule above. A
            UsageLimit = 1 token has TimesUsed = 1 after the click that started
            the session, so checking it first ended the session when the person
            clicked the same email link again. Before PersonSession, a re-click
            while signed in through that token was a no-op, and the spec keeps
            that: the link works until the person signs out.

            Reason: Re-clicking a single-use email link must not sign the person out.
        */
        if ( personToken.UsageLimit.HasValue && personToken.TimesUsed >= personToken.UsageLimit.Value )
        {
            return EndSessionForUnusableToken( requestContext );
        }

        // Past this point the rckipid is treated as "different from the token
        // referenced by the current session," so the spec calls for a
        // TimesUsed increment. The persistence happens below alongside any
        // session writes so a single SaveChanges covers both.
        personToken.TimesUsed++;
        personToken.LastUsedDateTime = now;

        var personAliasService = new PersonAliasService( rockContext );
        var tokenTargetPersonId = personToken.PersonAlias.PersonId;
        var targetPersonAliasId = personToken.PersonAliasId;

        // Rule 3 (matrix row "Component-for-X | Token for X"): the user is
        // already logged in as the token's target person. Don't create a
        // second session for the same identity, but DO increment TimesUsed
        // (the current session references no PersonToken, so the incoming
        // token "differs from the token referenced by the current session").
        // PersonId comparison is on the underlying Person, not the alias,
        // because the same person can have multiple aliases. The token
        // could legitimately target a different alias than the one the
        // current session was created against.
        var currentSessionPersonId = ( currentSession != null )
            ? personAliasService.Get( currentSession.PersonAliasId )?.PersonId
            : null;

        if ( currentSession != null
            && currentSession.CreationSource == PersonSessionCreationSource.Component
            && currentSessionPersonId == tokenTargetPersonId )
        {
            rockContext.SaveChanges();

            return new ImpersonationProcessResult
            {
                IsRedirectRequired = true,
                Session = currentSession,
            };
        }

        // Rule 4 (every other current-session shape): abandon the current
        // session (Impersonation, mismatched Component, mismatched UserToken,
        // ApiKey, Legacy) and start a new UserToken session for the token's
        // target person.
        DeactivateCurrentSessionIfActive( requestContext );

        var newSession = StartUserTokenSession( requestContext, targetPersonAliasId, personToken );
        Add( newSession );
        rockContext.SaveChanges();

        SetAuthCookie( newSession, requestContext );

        BuildPersonTokenHistoryLogin( newSession ).SaveAfterDelay();

        // Load the new session's PersonAlias.Person so the remainder of this
        // request observes the token's target person (CurrentPerson / CurrentUser
        // derive from the effective session). A UserToken session has no
        // UserLogin, so CurrentUser is correctly null.
        EnsureSessionIdentityLoaded( newSession, rockContext );
        requestContext.SetPersonSession( newSession );

        // Spec's InteractionSession sync table calls for a fresh
        // InteractionSession on the auth transition. Regenerating the
        // browser-session identifier here means the next interaction-tracking
        // call creates a new InteractionSession row tied to the new
        // UserToken PersonSession rather than continuing to write activity
        // against the prior session's row.
        requestContext.RegenerateBrowserSessionId();

        return new ImpersonationProcessResult
        {
            IsRedirectRequired = true,
            Session = newSession,
        };
    }

    /// <summary>
    /// Per-request page-scope re-validation hook for active
    /// <see cref="PersonSessionCreationSource.UserToken"/> sessions. Re-reads
    /// the source <c>PersonToken</c> on every request and applies the spec's
    /// "fail closed" rules: revocation, expiration, and over-<c>UsageLimit</c>
    /// mark the session inactive, and so does a page-scoped token used
    /// outside its configured page.
    /// </summary>
    /// <remarks>
    /// Called from <see cref="Rock.Web.UI.RockPage"/> on every page load so
    /// the page-scope check the legacy <c>ProcessImpersonation</c> performed
    /// for <c>rckipid=</c>-in-identity requests continues to run under the
    /// new model. The cookie no longer carries <c>rckipid</c>, so this hook
    /// is how the check stays effective. Also called for cookie-authenticated
    /// REST requests (with no page) and for block actions (with the block
    /// action's page), so a revoked or expired token stops working there
    /// too and a page-scoped token cannot run another page's block actions.
    /// On failure the session is ended and the request's identity is cleared.
    /// No-op, with no database read, for non-UserToken sessions and for
    /// anonymous requests.
    /// </remarks>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <param name="currentPageId">The <c>Page.Id</c> the request is targeting, or <c>null</c> when called from a non-page context.</param>
    /// <returns>The revalidation outcome.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="requestContext"/> is null.</exception>
    internal UserTokenRevalidationResult RevalidateUserTokenSession( RockRequestContext requestContext, int? currentPageId )
    {
        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        var currentSession = requestContext.PersonSession;
        if ( currentSession == null
            || !currentSession.IsActive
            || currentSession.CreationSource != PersonSessionCreationSource.UserToken )
        {
            return UserTokenRevalidationResult.Ok;
        }

        var settings = currentSession.GetAdditionalSettingsOrNull<PersonSessionUserTokenSettings>();
        if ( settings == null || settings.OriginatingPersonTokenGuid == Guid.Empty )
        {
            // UserToken session with no token reference is structurally broken;
            // treat as revoked rather than silently continuing.
            EndCurrentUserTokenSession( requestContext );
            return UserTokenRevalidationResult.SessionRevoked;
        }

        var rockContext = Context as RockContext;
        var personToken = new PersonTokenService( rockContext ).Get( settings.OriginatingPersonTokenGuid );

        // UsageLimit is intentionally NOT checked here: it governs whether
        // a token can establish a NEW session (enforced in
        // ProcessImpersonationToken), not whether an already-established
        // session can continue. Per the spec deliverable, the per-request
        // hook checks page-scope, expiration, and revocation. Token
        // deletion is the "revocation" signal.
        var now = RockDateTime.Now;
        var isRevoked =
            personToken == null
            || ( personToken.ExpireDateTime.HasValue && personToken.ExpireDateTime.Value < now );

        if ( isRevoked )
        {
            EndCurrentUserTokenSession( requestContext );
            return UserTokenRevalidationResult.SessionRevoked;
        }

        // A null currentPageId means the caller is not in a page context
        // (e.g., a REST or control API call made from JavaScript running
        // inside the in-scope page). The request carries no page we can
        // trust, so those calls are not blocked by the page-scope check: an
        // in-scope page can need to fetch campuses, accounts, etc. via the
        // REST API to render itself. Page loads and block actions do carry
        // a concrete page and are checked against it. The sister check in
        // ProcessImpersonationToken treats null differently because that
        // path decides whether to START a new session, not whether to permit
        // a request under an existing one.
        if ( personToken.PageId.HasValue
            && currentPageId.HasValue
            && personToken.PageId.Value != currentPageId.Value )
        {
            /*
                10/28/26 - CLAUDE

                Leaving the token's page ends the session, as it did before
                PersonSession. Keeping the session and refusing the page sent
                the browser to the login page, which is itself outside the
                token's scope and refused again, so the browser looped. Ending
                the session lets the requested page load anonymously.

                Reason: A page-scoped token session ends when the person leaves its page.
            */
            EndCurrentUserTokenSession( requestContext );
            return UserTokenRevalidationResult.PageScopeMiss;
        }

        return UserTokenRevalidationResult.Ok;
    }

    /// <summary>
    /// Ends the request's <see cref="PersonSessionCreationSource.UserToken"/>
    /// session when it fails revalidation: marks it inactive, expires the
    /// <c>.ROCK</c> cookie, and clears the identity on
    /// <paramref name="requestContext"/> so the rest of the request runs
    /// anonymously.
    /// </summary>
    /// <remarks>
    /// Clearing the identity is what makes a failed check effective for API
    /// requests and block actions, which continue processing in the same
    /// request rather than reloading the page the way <c>RockPage</c> does.
    /// </remarks>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    private void EndCurrentUserTokenSession( RockRequestContext requestContext )
    {
        UpdateBrowserChat( requestContext, prior: DeactivateCurrentSessionIfActive( requestContext ) );
        ExpireAuthCookie( requestContext );
        requestContext.SetPersonSession( null );
        requestContext.SetCurrentIdentity( null, null );
    }

    /// <summary>
    /// Marks any active <see cref="PersonSession"/> on
    /// <paramref name="requestContext"/> inactive (refetched through this
    /// service's context so the <c>SaveHook</c> can stamp
    /// <see cref="PersonSession.InactiveDateTime"/> correctly). Used by
    /// <see cref="ProcessImpersonationToken"/> and
    /// <see cref="RevalidateUserTokenSession"/> when an auth event abandons
    /// the existing session.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <summary>
    /// Applies matrix rule 1 for an rckipid that cannot be used: marks any
    /// current session inactive, expires the auth cookie, and returns the
    /// redirect signal so the caller strips the token from the URL.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <returns>A result that requires a redirect and carries no session.</returns>
    private ImpersonationProcessResult EndSessionForUnusableToken( RockRequestContext requestContext )
    {
        UpdateBrowserChat( requestContext, prior: DeactivateCurrentSessionIfActive( requestContext ) );
        ExpireAuthCookie( requestContext );

        return new ImpersonationProcessResult
        {
            IsRedirectRequired = true,
            Session = null,
        };
    }

    private PersonSession DeactivateCurrentSessionIfActive( RockRequestContext requestContext )
    {
        var existingGuid = requestContext?.PersonSession?.Guid;
        if ( !existingGuid.HasValue || existingGuid.Value == Guid.Empty )
        {
            return null;
        }

        var attached = Get( existingGuid.Value );
        if ( attached == null || !attached.IsActive )
        {
            return null;
        }

        var original = OriginalSession( attached, endChain: true );
        ( Context as RockContext ).SaveChanges();
        return original;
    }

    #endregion Impersonation Token Processing

    #region Cookie I/O

    /// <summary>
    /// Encodes the supplied <paramref name="session"/> into the opaque,
    /// encrypted cookie value the auth pipeline transmits.
    /// </summary>
    /// <param name="session">The <see cref="PersonSession"/> to encode.</param>
    /// <returns>The opaque encrypted cookie value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="session"/> is null.</exception>
    public string GetCookieValue( PersonSession session )
    {
        if ( session == null )
        {
            throw new ArgumentNullException( nameof( session ) );
        }

        var payload = new PersonSessionCookiePayload
        {
            Version = CookiePayloadVersion,
            SessionGuid = session.Guid,
            IssuedAt = RockDateTime.Now,
        };

        // System.Text.Json (not Rock's .ToJson() / Newtonsoft) on purpose:
        // the cookie payload is a black box owned end-to-end by this service,
        // nothing external touches it, and STJ is faster than Newtonsoft.
        var plaintext = JsonSerializer.Serialize( payload );

        /*
            12/15/26 - CLAUDE

            The cookie is encrypted for its own purpose. Other features encrypt
            arbitrary text with EncryptString, so a value from one of them must
            never be accepted as a cookie.

            Reason: Only this service can produce an auth cookie.
        */
        return Encryption.EncryptStringForPurpose( plaintext, AuthCookieEncryptionPurpose );
    }

    /// <summary>
    /// Decodes a previously-encoded cookie value back into its payload and
    /// metadata. Returns <c>false</c> for non-new-format cookies (legacy
    /// <c>FormsAuthenticationTicket</c>, tampered, or otherwise undecodable);
    /// legacy-format cookies are intentionally left alone for the cookie
    /// upgrade path to pickup and deal with.
    /// </summary>
    /// <param name="cookieValue">The opaque cookie value to decode.</param>
    /// <param name="payload">The parsed payload on success; <c>null</c> on failure.</param>
    /// <param name="metadata">The decode metadata on success; <c>null</c> on failure.</param>
    /// <returns><c>true</c> when the cookie is a valid new-format payload; otherwise <c>false</c>.</returns>
    internal static bool TryDecodeCookie( string cookieValue, out PersonSessionCookiePayload payload, out PersonSessionCookieDecodeMetadata metadata )
    {
        payload = null;
        metadata = null;

        if ( cookieValue.IsNullOrWhiteSpace() )
        {
            return false;
        }

        // A legacy FormsAuthenticationTicket value has no purpose separator, so
        // it returns null here without expensive crypto work.
        string plaintext;
        bool decryptedWithCurrentKey;
        try
        {
            plaintext = Encryption.DecryptStringForPurpose( cookieValue, AuthCookieEncryptionPurpose, out decryptedWithCurrentKey );
        }
        catch
        {
            return false;
        }

        if ( plaintext.IsNullOrWhiteSpace() )
        {
            return false;
        }

        // Try to decode the JSON payload. Failure here most likely means that
        // the cookie was tampered with.
        PersonSessionCookiePayload decoded;
        try
        {
            decoded = JsonSerializer.Deserialize<PersonSessionCookiePayload>( plaintext );
        }
        catch ( JsonException )
        {
            return false;
        }

        if ( decoded == null || decoded.SessionGuid == Guid.Empty )
        {
            return false;
        }

        payload = decoded;
        metadata = new PersonSessionCookieDecodeMetadata
        {
            DecryptedWithOldKey = !decryptedWithCurrentKey,
            PayloadVersion = decoded.Version,
        };

        return true;
    }

    /// <summary>
    /// Writes the supplied <paramref name="session"/>'s opaque cookie value to
    /// the response via <paramref name="requestContext"/>.
    /// </summary>
    /// <param name="session">The <see cref="PersonSession"/> whose cookie should be written.</param>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when either argument is null.</exception>
    public void SetAuthCookie( PersonSession session, RockRequestContext requestContext )
    {
        WriteAuthCookie( session, requestContext );
        // The legacy upgrade runs inside the session factory and retains the same person.
        var prior = session.CreationSource == PersonSessionCreationSource.Legacy ? session : requestContext.ResolvedPersonSession;
        UpdateBrowserChat( requestContext, prior, session );
    }

    /// <summary>
    /// A sliding renewal or key rotation writes only the auth cookie.
    /// </summary>
    private void WriteAuthCookie( PersonSession session, RockRequestContext requestContext )
    {
        if ( session == null )
        {
            throw new ArgumentNullException( nameof( session ) );
        }

        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        var cookieValue = GetCookieValue( session );

        // Computed once so the breadcrumb companion records the exact same
        // domain the auth cookie is issued under (see ExpireAuthCookie).
        var cookieDomain = GetCookieDomain( requestContext );

        var cookie = new BrowserCookie
        {
            Name = AuthCookieName,
            Value = cookieValue,
            Path = "/",
            HttpOnly = true,
            IsEssential = true,
            Domain = cookieDomain,
        };

        if ( session.IsPersistent )
        {
            var cap = RockDateTime.Now.Add( AuthCookieTimeout );

            cookie.Expires = ( session.ExpiresDateTime.HasValue && session.ExpiresDateTime.Value < cap )
                ? session.ExpiresDateTime.Value
                : cap;
        }

        requestContext.Response.AddCookie( cookie );

        // Record the domain (only when shared / non-host-only) so sign-out can
        // delete the auth cookie at this exact scope without recomputing it.
        WriteAuthCookieDomainBreadcrumb( requestContext, cookieDomain, cookie.Expires );
    }

    /// <summary>
    /// Writes the companion breadcrumb cookie (<see cref="AuthCookieDomainName"/>)
    /// recording the <paramref name="cookieDomain"/> the auth cookie was issued
    /// under. No-ops when <paramref name="cookieDomain"/> is empty: a host-only
    /// auth cookie needs no breadcrumb, and that absence is exactly what tells
    /// <see cref="ExpireAuthCookie(RockRequestContext)"/> to clear host-only.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <param name="cookieDomain">The <c>Domain</c> the auth cookie was issued under, or <c>null</c>/empty for a host-only cookie.</param>
    /// <param name="expires">The auth cookie's expiration, so the breadcrumb shares its lifetime (<c>null</c> for a session cookie).</param>
    private static void WriteAuthCookieDomainBreadcrumb( RockRequestContext requestContext, string cookieDomain, DateTime? expires )
    {
        if ( cookieDomain.IsNullOrWhiteSpace() )
        {
            return;
        }

        requestContext.Response.AddCookie( new BrowserCookie
        {
            Name = AuthCookieDomainName,
            Value = cookieDomain,
            Path = "/",
            HttpOnly = true,
            IsEssential = true,
            Domain = cookieDomain,
            Expires = expires,
        } );
    }

    /// <summary>
    /// <para>
    /// Owns the full read-side cookie lifecycle: read the cookie value off
    /// the request, decode it, validate the session, enforce the
    /// <c>RejectAuthenticationCookiesIssuedBefore</c> kill switch, apply
    /// reissue triggers, and return the resolved session. Legacy-format
    /// cookies are intentionally left alone here; the legacy upgrade path
    /// picks them up and creates new-format sessions for them.
    /// </para>
    /// <para>
    /// A cookie older than the auth cookie timeout, or one whose session is
    /// missing, inactive or expired, is cleared via the response and
    /// <c>null</c> is returned without writing to the database (Rock Cleanup
    /// marks expired rows inactive). A session issued before the kill-switch
    /// threshold is marked inactive and saved. A session whose
    /// <see cref="UserLogin"/> is locked out, unconfirmed or deleted is signed out,
    /// and so is an impersonation session whose admin could no longer use their own.
    /// </para>
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <returns>The resolved <see cref="PersonSession"/>, or <c>null</c> when no valid session is present.</returns>
    [RockInternal( "21.0", keepInternalForever: true )]
    public PersonSession ResolveSessionForRequest( RockRequestContext requestContext )
    {
        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        var cookieValue = requestContext.GetCookieValue( AuthCookieName );
        if ( cookieValue.IsNullOrWhiteSpace() )
        {
            // A browser drops a cookie that has run out by itself, so this is how most sign-ins that
            // expire arrive. A visit from another site is no such sign: where the auth cookie is set
            // to SameSite Strict, the browser holds it back from that one request alone.
            if ( !requestContext.GetHeader( "Sec-Fetch-Site" ).Contains( "cross-site", StringComparer.OrdinalIgnoreCase ) )
            {
                ReleaseAlerts( requestContext, () => null );
            }

            return null;
        }

        if ( !TryDecodeCookie( cookieValue, out var payload, out var metadata ) )
        {
            /*
                12/10/26 - CLAUDE

                An undecodable cookie (legacy format, tampered, or written by
                another Rock site) is left alone rather than cleared. This method
                cannot tell a legacy ticket from garbage without System.Web, and
                the lazy factory can run before the legacy upgrade, so clearing
                here could throw away a legacy cookie that should be upgraded.
                With Domains Sharing Logins, another Rock site on the same parent
                domain may also set a .ROCK cookie this site cannot decrypt;
                clearing it would sign the person out of that site. The request
                is simply anonymous, as it was before PersonSession.

                Reason: Clearing an unreadable cookie could destroy a cookie that belongs to someone else.
            */
            return null;
        }

        /*
            10/28/26 - CLAUDE

            A cookie older than the auth cookie timeout is rejected. Sessions
            without an ExpiresDateTime would otherwise never end on the server,
            so a non-persistent login or a copied cookie value would keep
            working until the person signed out. Cookies are reissued at half
            the timeout, so anyone using the site stays signed in; only a
            cookie left unused for the whole timeout stops working, the same
            as the legacy FormsAuthenticationTicket expiration. The session row
            is left alone, so this check never writes to the database.

            Reason: Bound how long an unused auth cookie stays valid on the server.
        */
        if ( RockDateTime.Now - payload.IssuedAt > AuthCookieTimeout )
        {
            RejectAuthCookie( requestContext, () => OriginalOwner( Get( payload.SessionGuid ) ) );
            return null;
        }

        // Eager-load UserLogin and the session's person. UserLogin.Person is
        // intentionally not included: EF relationship fixup resolves it from
        // the already-loaded PersonAlias.Person (same person id) without a
        // second query. These are loaded up front because an authenticated
        // request virtually always needs the current person/user.
        var session = Queryable( "UserLogin,PersonAlias.Person" )
            .FirstOrDefault( s => s.Guid == payload.SessionGuid );

        if ( session == null
            || !session.IsActive
            || ( session.ExpiresDateTime.HasValue && session.ExpiresDateTime.Value <= RockDateTime.Now ) )
        {
            // Not found, inactive, or expired: clear the stale cookie.
            RejectAuthCookie( requestContext, () => OriginalOwner( session ) );
            return null;
        }

        // Kill-switch check. Always compares against PersonSession.IssuedDateTime,
        // never the cookie's iat, which closes the prior bypass-via-reissue
        // weakness.
        var killSwitchThreshold = new SecuritySettingsService()
            .SecuritySettings?
            .RejectAuthenticationCookiesIssuedBefore;

        if ( IsRejectedByIssueDate( session, killSwitchThreshold ) )
        {
            // Mark inactive (SaveHook stamps InactiveDateTime) and clear the cookie.
            session.IsActive = false;
            ( Context as RockContext ).SaveChanges();
            RejectAuthCookie( requestContext, () => OriginalOwner( session ) );
            return null;
        }

        // If the session's backing UserLogin was deleted, is locked out or is no
        // longer confirmed, sign out. An impersonation session has no UserLogin of
        // its own, so it lives or dies with the session of the admin who started it.
        // The session is passed explicitly because it has not yet been attached to
        // the request context at this point, so the parameterless overload would not
        // know which session to mark inactive.
        // An email link session likewise depends on the token it was started with.
        if ( IsUserLoginRevoked( session ) || IsPersonTokenRevoked( session ) || !IsImpersonatorSessionValid( session ) )
        {
            SignOut( requestContext, session );
            return null;
        }

        // Reissue triggers (any one fires reissue). Reissue MUST NOT touch
        // PersonSession.IssuedDateTime - only the cookie's iat changes. It is
        // best-effort: a cookie-write failure (a late identity read after the
        // response has started, or an OWIN response that cannot take a Set-Cookie)
        // must NOT discard the resolved session, so the refresh is swallowed on
        // failure and happens on a later request instead.
        var halfLife = TimeSpan.FromTicks( AuthCookieTimeout.Ticks / 2 );
        var halfLifeReached = ( RockDateTime.Now - payload.IssuedAt ) >= halfLife;
        var olderPayloadVersion = payload.Version < CookiePayloadVersion;

        if ( halfLifeReached || metadata.DecryptedWithOldKey || olderPayloadVersion )
        {
            try
            {
                WriteAuthCookie( session, requestContext );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        return session;
    }

    /// <summary>
    /// A future threshold takes effect only when the scheduled time arrives.
    /// </summary>
    internal static bool IsRejectedByIssueDate( PersonSession session, DateTime? threshold )
    {
        return threshold.HasValue && threshold.Value <= RockDateTime.Now && session.IssuedDateTime < threshold.Value;
    }

    /// <summary>
    /// Determines whether the <see cref="UserLogin"/> that started the session
    /// may no longer be used, because it was deleted, is locked out or is not
    /// confirmed.
    /// </summary>
    /// <param name="session">The <see cref="PersonSession"/> to check, with its <see cref="PersonSession.UserLogin"/> loaded.</param>
    /// <returns><c>true</c> if the session must be rejected; otherwise <c>false</c>.</returns>
    internal static bool IsUserLoginRevoked( PersonSession session )
    {
        /*
            12/15/26 - CLAUDE

            Every session except an Impersonation or UserToken one is created
            with a UserLogin. The foreign key is ON DELETE SET NULL, so a missing
            UserLoginId on any other session means the login was deleted, which is
            a common way to revoke someone's access. The UserLogin save hook also
            ends these sessions, but it does not see a SQL delete, a save with
            hooks disabled, or a sign-in that lands while the login is being
            deleted, so this check is the one that must hold.

            Reason: Deleting a login must end every session that was started with it.
        */
        if ( !session.IsImpersonated() && !session.UserLoginId.HasValue )
        {
            return true;
        }

        return session.UserLogin != null
            && ( session.UserLogin.IsConfirmed != true || session.UserLogin.IsLockedOut == true );
    }

    /// <summary>
    /// Determines whether an impersonated session may no longer be used, either
    /// because the token that started it was deleted or has expired, or because
    /// the person's account protection profile no longer allows tokens. Any
    /// other kind of session is never revoked by this check.
    /// </summary>
    /// <param name="session">The <see cref="PersonSession"/> to check, with its <see cref="PersonSession.PersonAlias"/> and person loaded.</param>
    /// <returns><c>true</c> if the session must be rejected; otherwise <c>false</c>.</returns>
    private bool IsPersonTokenRevoked( PersonSession session )
    {
        if ( !session.IsImpersonated() )
        {
            return false;
        }

        /*
            12/15/26 - CLAUDE

            This is checked where every request resolves its session, not only on
            page loads, so that file handlers, webhooks and RealTime connections
            stop working too. It costs one query, and only for email link sessions.

            The usage limit is not checked because it only governs starting a new
            session. The page limit is not checked because only page loads and
            block actions know their page. See RevalidateUserTokenSession.

            Reason: Deleting a token, or disabling tokens for a profile, must end its sessions everywhere.
        */
        var person = session.PersonAlias?.Person;

        if ( person != null && !person.IsPersonTokenUsageAllowed() )
        {
            return true;
        }

        if ( session.CreationSource != PersonSessionCreationSource.UserToken )
        {
            return false;
        }

        var personTokenGuid = session.GetAdditionalSettingsOrNull<PersonSessionUserTokenSettings>()?.OriginatingPersonTokenGuid;
        var personToken = personTokenGuid.HasValue
            ? new PersonTokenService( Context as RockContext ).Get( personTokenGuid.Value )
            : null;

        return personToken == null || personToken.ExpireDateTime < RockDateTime.Now;
    }

    /// <summary>
    /// Determines whether the admin who started an impersonation session could
    /// still use their own session. Any other kind of session is always valid.
    /// </summary>
    /// <param name="session">The <see cref="PersonSession"/> to check.</param>
    /// <returns><c>true</c> if the session is not an admin impersonation or the admin's session is still valid; otherwise <c>false</c>.</returns>
    private bool IsImpersonatorSessionValid( PersonSession session )
    {
        /*
            12/15/26 - CLAUDE

            An admin whose login is locked or deleted must not keep acting as the
            person they are impersonating. This costs one query on the unique Guid
            index, and only on impersonated requests. It loops because an admin
            can impersonate someone while already impersonating, and then the
            login to check is the one at the start of that chain.

            Reason: Revoking an admin's access must also end their impersonations.
        */
        while ( session.CreationSource == PersonSessionCreationSource.Impersonation )
        {
            session = GetImpersonatorSession( session );

            // An email link session cannot start an impersonation, so one found
            // here is not valid. See ImpersonatePerson.
            var isValid = session != null
                && session.IsActive
                && session.CreationSource != PersonSessionCreationSource.UserToken
                && ( !session.ExpiresDateTime.HasValue || session.ExpiresDateTime.Value > RockDateTime.Now )
                && !IsUserLoginRevoked( session );

            if ( !isValid )
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Signs the current request out of its <see cref="PersonSession"/>. Clears
    /// the unsecured (check-in self-identification) person identifier cookie,
    /// marks the session inactive, clears the <c>.ROCK</c> cookie, and detaches
    /// the session from <paramref name="requestContext"/> so the remainder of
    /// this request observes the anonymous state without re-resolving from the
    /// cookie. The post-condition "this request is anonymous" holds whether or
    /// not a session was attached.
    /// </summary>
    /// <remarks>
    /// This is the single seam every logout path migrates onto. It deliberately
    /// does NOT regenerate the browser-session identifier — that stays the
    /// caller's responsibility (mirroring <c>Logout.cs</c>, which calls
    /// <c>RequestContext.RegenerateBrowserSessionId()</c> after sign-out), so a
    /// "re-login expected, keep the trail" caller (e.g. an MFA bounce-out) can
    /// opt out of regeneration while an explicit logout opts in.
    /// </remarks>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    [RockInternal( "21.0", keepInternalForever: true )]
    public void SignOut( RockRequestContext requestContext )
    {
        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        SignOut( requestContext, requestContext.PersonSession );
    }

    /// <summary>
    /// Signs the supplied <paramref name="personSession"/> out of the request:
    /// clears the unsecured and <c>.ROCK</c> cookies, marks the session
    /// inactive, and detaches the session and identity from
    /// <paramref name="requestContext"/>. Split from the public
    /// <see cref="SignOut(RockRequestContext)"/> so callers that have already
    /// resolved a session but have not yet attached it to the request context
    /// (notably <see cref="ResolveSessionForRequest(RockRequestContext)"/> when
    /// it rejects a locked-out / unconfirmed login) can pass that session
    /// explicitly and have it marked inactive.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <param name="personSession">The session to sign out, or <c>null</c> when the request is anonymous (cookies are still cleared).</param>
    private void SignOut( RockRequestContext requestContext, PersonSession personSession )
    {
        // Clear the unsecured (check-in self-identification) cookie first, and
        // unconditionally — a person can be "anonymous" (no PersonSession) yet
        // still recognized by legacy check-in flows via this cookie, so
        // sign-out must forget that identity too.
        ExpireUnsecuredPersonIdentifierCookie( requestContext );

        ExpireAuthCookie( requestContext );

        // This can run inside the session factory. Use the supplied session
        // without resolving the request identity again, and reload it for tracking.
        var attached = personSession == null ? null : Get( personSession.Guid );
        UpdateBrowserChat( requestContext, prior: OriginalSession( attached, endChain: true ) );
        if ( attached != null )
        {
            ( Context as RockContext ).SaveChanges();
        }

        // Detach the session and clear the resolved identity so downstream code
        // in the same request observes the anonymous state without re-resolving
        // from the (now-expired) cookie.
        requestContext.SetPersonSession( null );
        requestContext.SetCurrentIdentity( null, null );
    }

    /// <summary>
    /// Only the original administrator can own the browser's device. Ending the
    /// chain is reserved for logout and replacement, never impersonation.
    /// </summary>
    private PersonSession OriginalSession( PersonSession session, bool endChain )
    {
        while ( session != null )
        {
            if ( endChain )
            {
                session.IsActive = false;
            }

            if ( session.CreationSource != PersonSessionCreationSource.Impersonation )
            {
                break;
            }

            session = GetImpersonatorSession( session );
        }
        return session;
    }

    /// <summary>
    /// The person a browser's device is registered to under a session, or null
    /// where there is no session.
    /// </summary>
    private int? OriginalOwner( PersonSession session )
    {
        var original = OriginalSession( session, endChain: false );
        if ( original == null )
        {
            return null;
        }

        return original.PersonAlias?.PersonId
            ?? new PersonAliasService( Context as RockContext ).GetSelect( original.PersonAliasId, a => ( int? ) a.PersonId );
    }

    /// <summary>
    /// Clears an auth cookie that no longer signs anybody in, and lets go of the
    /// alerts the browser was sent for whoever it did.
    /// </summary>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <param name="readOwner">Reads whose sign-in it was; asked only where the browser has alerts.</param>
    private void RejectAuthCookie( RockRequestContext requestContext, Func<int?> readOwner )
    {
        ExpireAuthCookie( requestContext );
        ReleaseAlerts( requestContext, readOwner );
    }

    /// <summary>
    /// Takes the browser out of chat's alerts, which show a person's messages
    /// with no page open. The mark of who was signed in stays, since the same
    /// person's drafts are kept by it and nobody else has signed in.
    /// </summary>
    private void ReleaseAlerts( RockRequestContext requestContext, Func<int?> readOwner )
    {
        if ( requestContext.GetCookieValue( ChatSessionHelper.PushCookieName ).IsNullOrWhiteSpace() )
        {
            return;
        }

        int? owner = null;
        try
        {
            owner = readOwner();
        }
        catch ( Exception ex )
        {
            // Without its owner the browser still lets go; only the platform's own row is left.
            ExceptionLogService.LogException( ex );
        }

        try
        {
            ChatSessionHelper.ReleaseDevice( requestContext, owner, StartPushUnregister );
        }
        catch ( Exception ex )
        {
            // A chat failure must never change the outcome of authentication.
            ExceptionLogService.LogException( ex );
        }
    }

    private void UpdateBrowserChat( RockRequestContext request, PersonSession prior, PersonSession login = null )
    {
        var hasPush = request.GetCookieValue( ChatSessionHelper.PushCookieName ).IsNotNullOrWhiteSpace();
        if ( !hasPush && request.GetCookieValue( ChatSessionHelper.SignedInCookieName ) == null )
        {
            return;
        }

        Guid? owner = null;
        int? previousOwner = null;
        try
        {
            previousOwner = hasPush ? OriginalOwner( prior ) : null;
            owner = ChatSessionHelper.BrowserOwner( login, Context as RockContext );
        }
        catch ( Exception ex )
        {
            // An unknown outgoing owner cannot retain a registration.
            ExceptionLogService.LogException( ex );
        }

        try
        {
            var kept = ChatSessionHelper.SetBrowserMark( request, login, owner, ChatCookieTimeout ?? AuthCookieTimeout );
            if ( !kept || ( hasPush && previousOwner != login.UserLogin.PersonId ) )
            {
                ChatSessionHelper.ReleaseDevice( request, previousOwner ?? login?.UserLogin?.PersonId, StartPushUnregister );
            }
        }
        catch ( Exception ex )
        {
            // A chat failure must never change the outcome of authentication.
            ExceptionLogService.LogException( ex );
        }
    }

    /// <summary>
    /// Marks every active <see cref="PersonSession"/> whose
    /// <see cref="PersonSession.ExpiresDateTime"/> has passed as inactive. Rows
    /// are flipped through the save pipeline (not a bulk SQL update) so the
    /// <c>PersonSession</c> save hook stamps <c>InactiveDateTime</c> in lockstep
    /// with <c>IsActive</c>. Rows are never deleted, preserving session history.
    /// Intended to be driven by the Rock Cleanup job; the work runs in batches
    /// against fresh <see cref="RockContext"/> instances so a large backlog does
    /// not accumulate in a single change tracker or exceed the command timeout.
    /// </summary>
    /// <param name="batchSize">The maximum number of rows to process per batch.</param>
    /// <param name="commandTimeout">The command timeout, in seconds, applied to each batch's <see cref="RockContext"/>.</param>
    /// <returns>The number of <see cref="PersonSession"/> rows marked inactive.</returns>
    internal static int MarkExpiredSessionsInactive( int batchSize, int commandTimeout )
    {
        var recordsUpdated = 0;

        // Capture "now" once so a row that expires while this run is in progress
        // is picked up by the next run rather than extending this one.
        var asOfDateTime = RockDateTime.Now;

        var keepGoing = true;
        while ( keepGoing )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                rockContext.Database.SetCommandTimeout( commandTimeout );

                var expiredSessions = new PersonSessionService( rockContext )
                    .Queryable()
                    .Where( s => s.IsActive
                        && s.ExpiresDateTime.HasValue
                        && s.ExpiresDateTime.Value < asOfDateTime )
                    .OrderBy( s => s.Id )
                    .Take( batchSize )
                    .ToList();

                if ( !expiredSessions.Any() )
                {
                    break;
                }

                foreach ( var personSession in expiredSessions )
                {
                    // The save hook stamps InactiveDateTime when IsActive flips
                    // false. The row is intentionally not deleted.
                    personSession.IsActive = false;
                }

                rockContext.SaveChanges();
                recordsUpdated += expiredSessions.Count;

                // If we filled the batch there may be more expired rows.
                keepGoing = expiredSessions.Count == batchSize;
            }
        }

        return recordsUpdated;
    }

    /// <summary>
    /// Removes the <c>.ROCK</c> auth cookie from the client via
    /// <paramref name="requestContext"/>. Used on explicit sign-out and when a
    /// resolved session is rejected (inactive, expired, kill-switch fire).
    /// </summary>
    /// <remarks>
    /// The <c>Domain</c> used for the deletion comes from the
    /// <see cref="AuthCookieDomainName"/> breadcrumb written at issuance, not
    /// from recomputing <see cref="GetCookieDomain(RockRequestContext)"/>. A
    /// browser only deletes a cookie when the replacement's (name, domain,
    /// path) match and it never sends the <c>Domain</c> back, so re-stating the
    /// recorded domain is the only reliable way to clear a shared-domain
    /// cookie. Reading the breadcrumb instead of recomputing keeps the deletion
    /// correct even if <c>DOMAINS_SHARING_LOGINS</c> changed between issuance
    /// and now; when no breadcrumb is present the auth cookie was issued
    /// host-only, so it is cleared host-only (the domain is never recomputed
    /// here).
    /// </remarks>
    private static void ExpireAuthCookie( RockRequestContext requestContext )
    {
        // The breadcrumb value (when present) is the exact Domain the auth
        // cookie was issued under. Its absence means the auth cookie was issued
        // host-only, so clear it host-only (Domain = null) — never recompute.
        var issuedDomain = requestContext.GetCookieValue( AuthCookieDomainName );
        var clearDomain = issuedDomain.IsNotNullOrWhiteSpace() ? issuedDomain : null;

        requestContext.Response.RemoveCookie( new BrowserCookie
        {
            Name = AuthCookieName,
            Path = "/",
            Domain = clearDomain,
        } );

        // Clear the breadcrumb companion too, at its own matching Domain, so it
        // does not linger after the auth cookie is gone.
        if ( issuedDomain.IsNotNullOrWhiteSpace() )
        {
            requestContext.Response.RemoveCookie( new BrowserCookie
            {
                Name = AuthCookieDomainName,
                Path = "/",
                Domain = issuedDomain,
            } );
        }
    }

    /// <summary>
    /// Expires the unsecured person identifier cookie
    /// (<see cref="Authorization.COOKIE_UNSECURED_PERSON_IDENTIFIER"/>) when it
    /// is present on the request. This cookie is not an authentication
    /// credential — it records a <c>PersonAlias.Guid</c> so check-in
    /// self-service flows can recognize a person who never logged in. Sign-out
    /// clears it so a "full reset on sign-out" forgets that identity too,
    /// matching legacy <c>Authorization.SignOut</c>.
    /// </summary>
    /// <remarks>
    /// The cookie is written host-only by <c>Authorization.SetUnsecurePersonIdentifier</c>
    /// (no <c>Domain</c>), so it is cleared host-only. The presence check
    /// mirrors the legacy guard and avoids emitting a needless <c>Set-Cookie</c>
    /// on every sign-out.
    /// </remarks>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    private static void ExpireUnsecuredPersonIdentifierCookie( RockRequestContext requestContext )
    {
        var unsecuredIdentifier = requestContext.GetCookieValue( Authorization.COOKIE_UNSECURED_PERSON_IDENTIFIER );
        if ( unsecuredIdentifier.IsNullOrWhiteSpace() )
        {
            return;
        }

        requestContext.Response.RemoveCookie( new BrowserCookie
        {
            Name = Authorization.COOKIE_UNSECURED_PERSON_IDENTIFIER,
            Path = "/",
        } );
    }

    /// <summary>
    /// Computes the cookie <c>Domain</c> attribute from the current request's
    /// host and the <c>DOMAINS_SHARING_LOGINS</c> defined type. Returns
    /// <c>null</c> when no configured cross-subdomain entry matches (the
    /// cookie is then host-only).
    /// </summary>
    private static string GetCookieDomain( RockRequestContext requestContext )
    {
        var host = requestContext?.RequestUri?.Host;
        if ( host.IsNullOrWhiteSpace() )
        {
            return null;
        }

        var definedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.DOMAINS_SHARING_LOGINS.AsGuid() );
        var sharedDomains = definedType?.DefinedValues.Select( v => v.Value ).ToList() ?? [];

        // Get the first domain in the list that the current request's host
        // name ends with.
        var matchingDomain = sharedDomains.FirstOrDefault( d => host.ToLower().EndsWith( d.ToLower() ) );
        if ( matchingDomain.IsNullOrWhiteSpace() )
        {
            return null;
        }

        // Ensure the domain is prefixed with a '.' (required for cross-subdomain cookies).
        if ( !matchingDomain.StartsWith( "." ) )
        {
            matchingDomain = $".{matchingDomain}";
        }

        // Browsers require at least two '.' characters in a cookie Domain.
        return matchingDomain.Count( c => c == '.' ) >= 2 ? matchingDomain : null;
    }

    #endregion Cookie I/O

    #region Legacy Cookie Upgrade

    /// <summary>
    /// Upgrades a legacy <c>FormsAuthenticationTicket</c> on the current
    /// request to a new-format <see cref="PersonSession"/>. Called from
    /// <c>Application_PostAuthenticateRequest</c> after
    /// <c>FormsAuthenticationModule</c> has validated the legacy cookie and
    /// populated <c>HttpContext.Current.User</c> as a <c>FormsIdentity</c>;
    /// returns <c>null</c> when no legacy ticket is present (the common case
    /// once the dual-reader window has been open for a while).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Bridge code introduced specifically to ferry legacy cookies forward
    /// into the <see cref="PersonSession"/> model during the dual-reader
    /// window. The method is <c>public</c> because <c>RockWeb</c>'s
    /// <c>Global.asax.cs</c> calls it across the assembly boundary; it is
    /// <c>[RockInternal]</c> (so plugins do not take a dependency on it)
    /// and <c>[Obsolete]</c> from day one. Removal is targeted around
    /// Rock v23 once the default forms-authentication cookie lifetime
    /// (30 days) has elapsed since the last release that issued legacy
    /// cookies.
    /// </para>
    /// <para>
    /// The body is fully wrapped in <c>#if NETFRAMEWORK</c>: .NET Core has no
    /// <c>FormsAuthenticationTicket</c> to upgrade from, so the .NET Core
    /// branch returns <c>null</c> unconditionally. System.Web types are
    /// fully qualified inline to keep the rest of this file free of a
    /// <c>using System.Web;</c> directive (per the spec's "no System.Web
    /// in PersonSessionService" rule, of which this method is the one
    /// accepted deviation).
    /// </para>
    /// </remarks>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <returns>The upgraded <see cref="PersonSession"/>, or <c>null</c> when no legacy ticket was present or the ticket could not be upgraded.</returns>
    [Obsolete( "Bridge code for the legacy FormsAuthenticationTicket cookie format. Will be removed once legacy cookie support is sunset (targeted around Rock v23)." )]
    [RockObsolete( "21.0" )]
    [RockInternal( "21.0", keepInternalForever: true )]
    public PersonSession UpgradeLegacyCookieForRequest( RockRequestContext requestContext )
    {
        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

#if NETFRAMEWORK
        var formsIdentity = System.Web.HttpContext.Current?.User?.Identity as System.Web.Security.FormsIdentity;
        if ( formsIdentity?.Ticket == null )
        {
            return null;
        }

        /*
            12/15/26 - CLAUDE

            The identity's ticket only proves that the cookie is valid. Once a
            ticket is past half its lifetime, FormsAuthenticationModule renews
            it and the identity carries a new IssueDate. The Legacy session is
            found by IssueDate, so that ticket would not match the session it
            already has, and each request from a client that ignores Set-Cookie
            would create another one. The cookie the client sent never changes.

            Reason: The same legacy cookie must always find the same session, including one that was signed out.
        */
        var sentTicket = System.Web.Security.FormsAuthentication.Decrypt( requestContext.GetCookieValue( AuthCookieName ) );

        return sentTicket != null
            ? UpgradeLegacyTicket( sentTicket, requestContext )
            : null;
#else
        return null;
#endif
    }

#if NETFRAMEWORK

    /// <summary>
    /// Gets the date and time a legacy ticket was issued, in the organization's
    /// time zone.
    /// </summary>
    /// <param name="ticket">The legacy <c>FormsAuthenticationTicket</c>.</param>
    /// <returns>The issue date and time, comparable to <see cref="RockDateTime.Now"/>.</returns>
    [Obsolete( "Bridge code for the legacy FormsAuthenticationTicket cookie format. Will be removed once legacy cookie support is sunset (targeted around Rock v23)." )]
    [RockObsolete( "21.0" )]
    [RockInternal( "21.0", keepInternalForever: true )]
    public static DateTime GetLegacyTicketIssuedDateTime( System.Web.Security.FormsAuthenticationTicket ticket )
    {
        /*
            12/15/26 - CLAUDE

            Web sign-ins stamped the ticket with the server's clock, but mobile
            and TV apps stamped it with the organization's clock. They can be told
            apart by UserData: web tickets hold JSON, and mobile and TV tickets
            hold only "True" or "False".

            Web tickets from before two-factor authentication also hold only
            "True" or "False". They cannot be told apart from mobile tickets, so
            their issue date is used as it is.

            Reason: Issue dates are compared to settings and sessions that use organization time.
        */
        var isOrganizationTime = bool.TryParse( ticket.UserData, out _ );

        return isOrganizationTime
            ? ticket.IssueDate
            : RockDateTime.ConvertLocalDateTimeToRockDateTime( ticket.IssueDate );
    }

    /// <summary>
    /// Performs the legacy-cookie upgrade against a supplied
    /// <see cref="System.Web.Security.FormsAuthenticationTicket"/>. Carries
    /// the real upgrade logic so tests can synthesize a ticket directly
    /// without booting <c>HttpContext</c>; the public
    /// <see cref="UpgradeLegacyCookieForRequest"/> shim is a trivial
    /// wrapper around this helper.
    /// </summary>
    /// <remarks>
    /// Bridge code; removed alongside <see cref="UpgradeLegacyCookieForRequest"/>
    /// when legacy cookie support is sunset (targeted around Rock v23).
    /// The whole declaration is wrapped in <c>#if NETFRAMEWORK</c> because the
    /// <c>FormsAuthenticationTicket</c> parameter type can only exist on
    /// the WebForms build.
    /// </remarks>
    /// <param name="ticket">The legacy <c>FormsAuthenticationTicket</c> to upgrade.</param>
    /// <param name="requestContext">The current <see cref="RockRequestContext"/>.</param>
    /// <returns>The upgraded <see cref="PersonSession"/>, or <c>null</c> when the ticket is impersonated, its <c>Name</c> does not resolve to a <see cref="UserLogin"/>, or upgrade is otherwise refused.</returns>
    [Obsolete( "Bridge code for the legacy FormsAuthenticationTicket cookie format. Will be removed once legacy cookie support is sunset (targeted around Rock v23)." )]
    [RockObsolete( "21.0" )]
    internal PersonSession UpgradeLegacyTicket( System.Web.Security.FormsAuthenticationTicket ticket, RockRequestContext requestContext )
    {
        if ( ticket == null )
        {
            throw new ArgumentNullException( nameof( ticket ) );
        }

        if ( requestContext == null )
        {
            throw new ArgumentNullException( nameof( requestContext ) );
        }

        // Step 1: Refuse impersonation tickets. Silently upgrading them
        // into long-lived PersonSession rows would extend impersonation
        // past its intended ("let me impersonate Ted real quick") lifetime.
        // The impersonator can simply re-impersonate after the rollout.
        var userData = Authorization.GetUserData( ticket );
        if ( userData?.IsImpersonated == true )
        {
            RejectAuthCookie( requestContext, () => null );
            return null;
        }

        // Step 2: Refuse non-persistent tickets. The user unchecked
        // "remember me" at login, so the legacy cookie was a transient
        // session cookie that would have died with the browser. Every
        // PersonSession created by FindOrCreateLegacyUpgradeSession is
        // stamped IsPersistent = true, so silently upgrading would
        // promote a transient session to a long-lived one and contradict
        // the user's original choice. Drop the cookie and let the user
        // re-authenticate on the new format with whatever persistence
        // they prefer at that point.
        if ( !ticket.IsPersistent )
        {
            RejectAuthCookie( requestContext, () => new UserLoginService( Context as RockContext ).GetByUserName( ticket.Name )?.PersonId );
            return null;
        }

        // Step 3: Resolve UserLoginId from the ticket's Name. The Name
        // field is the only identity carried on the wire by the legacy
        // ticket. If the user has been deleted since the cookie was
        // issued, refuse the upgrade and clear the stale cookie.
        var rockContext = Context as RockContext;
        var userLogin = new UserLoginService( rockContext ).GetByUserName( ticket.Name );
        if ( userLogin == null )
        {
            RejectAuthCookie( requestContext, () => null );
            return null;
        }

        // Step 3.5: Refuse locked-out or unconfirmed logins. FormsAuthentication
        // validated the legacy ticket without knowing about lockout state, so a
        // user locked out (or unconfirmed) after the cookie was issued would
        // otherwise be upgraded into a valid PersonSession on this first request.
        // ResolveSessionForRequest enforces this same gate for new-format cookies,
        // so enforcing it here keeps the legacy upgrade symmetric and closes the
        // one-request window on every entry point (previously only mobile
        // GetLaunchPacket checked it, and only for itself).
        if ( userLogin.IsConfirmed != true || userLogin.IsLockedOut == true )
        {
            RejectAuthCookie( requestContext, () => userLogin.PersonId );
            return null;
        }

        // Refuse PIN logins. A PIN login is never a sign-in, so a legacy
        // ticket for one (only possible through a plugin calling the old
        // SetAuthCookie with a PIN username) must not become a session.
        if ( userLogin.EntityTypeId.HasValue && IsPinAuthenticationComponent( userLogin.EntityTypeId.Value ) )
        {
            RejectAuthCookie( requestContext, () => userLogin.PersonId );
            return null;
        }

        // Step 4: Find or create the Legacy PersonSession via the
        // composite key (UserLoginId, IssuedDateTime = ticket issue date,
        // CreationSource = Legacy). Repeated presentations of the same
        // legacy cookie (notably from clients that do not honor Set-Cookie)
        // resolve to the same row across requests rather than spamming
        // new rows. Using the ticket's own IssueDate as the session's
        // IssuedDateTime also makes the RejectAuthenticationCookiesIssuedBefore
        // kill switch correct for upgraded sessions for free.
        var session = FindOrCreateLegacyUpgradeSession( requestContext, userLogin.Id, GetLegacyTicketIssuedDateTime( ticket ), userData?.IsTwoFactorAuthenticated == true );

        /*
            10/28/26 - CLAUDE

            The composite key also matches a row that has since been signed out,
            killed or expired, and the unique index keeps a new row from being
            created for the same ticket. A ticket that was already upgraded
            once and whose session has ended must stay ended, otherwise
            presenting the legacy cookie again (a client that ignores
            Set-Cookie, or a copied cookie) would sign the person back in after
            they signed out.

            Reason: Signing out must also end a legacy ticket that was already upgraded.
        */
        var isSessionEnded = session == null
            || !session.IsActive
            || ( session.ExpiresDateTime.HasValue && session.ExpiresDateTime.Value <= RockDateTime.Now );

        if ( isSessionEnded )
        {
            RejectAuthCookie( requestContext, () => userLogin.PersonId );
            return null;
        }

        // A row created on this request is not a lazy-loading proxy, so its
        // PersonAlias is not populated. The caller attaches this session to
        // the request context, where CurrentPerson derives from it.
        EnsureSessionIdentityLoaded( session, rockContext );

        // Step 5: Emit the new-format cookie unconditionally. The standard
        // reissue-trigger logic (half-life, key rotation, payload version)
        // does not apply here because the source cookie is not new-format
        // — there is nothing to compare against.
        SetAuthCookie( session, requestContext );

        // Step 6: Return the upgraded session so the caller can replace
        // the FormsIdentity principal with one backed by the upgraded
        // session.
        return session;
    }

#endif

    #endregion Legacy Cookie Upgrade
}
