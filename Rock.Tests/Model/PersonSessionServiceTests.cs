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
using System.Collections.Specialized;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.Json;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Communication.Chat.Platform.Session;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;

namespace Rock.Tests.Model;

/// <summary>
/// Mocked-database and plain-unit tests for <see cref="PersonSessionService"/>,
/// covering the full surface: session creation (<c>StartComponentSession</c>,
/// <c>StartImpersonationSession</c>, <c>StartUserTokenSession</c>,
/// <c>FindOrCreateApiKeySession</c>, <c>FindOrCreateDeviceComponentSession</c>),
/// the cookie I/O round-trip and <c>ResolveSessionForRequest</c> lifecycle,
/// the <c>ProcessImpersonationToken</c> / <c>RevalidateUserTokenSession</c>
/// user-token flow, admin impersonation (<c>ImpersonatePerson</c> /
/// <c>EndImpersonationAndRestore</c>), browser-session id reset, <c>SignOut</c>,
/// the Rock Cleanup <c>MarkExpiredSessionsInactive</c> seam, and (on WebForms
/// builds) the legacy <c>FormsAuthenticationTicket</c> upgrade path.
/// </summary>
/// <remarks>
/// Tests that need real save semantics (PreSave hook, raw-SQL upsert,
/// <c>InactiveDateTime</c> stamping, etc.) live in
/// <c>Rock.Tests.Integration.Security.PersonSessionTests</c>.
/// </remarks>
[TestClass]
public class PersonSessionServiceTests
{
    #region GetImpersonatorSession

    /// <summary>
    /// An admin-impersonation session whose
    /// <see cref="PersonSessionAdminImpersonationSettings.ImpersonatorPersonSessionGuid"/>
    /// resolves to a real <see cref="PersonSession"/> returns that prior
    /// session.
    /// </summary>
    [TestMethod]
    public void GetImpersonatorSession_ReturnsPriorSession_ForValidImpersonationRestoreReference()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var impersonator = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( impersonator );

        var impersonationSession = new PersonSession
        {
            Id = 2,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };
        impersonationSession.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = impersonator.Guid,
            ImpersonatorInteractionSessionGuid = Guid.NewGuid(),
        } );

        var service = new PersonSessionService( rockContext );

        var restored = service.GetImpersonatorSession( impersonationSession );

        Assert.IsNotNull( restored );
        Assert.AreEqual( impersonator.Guid, restored.Guid );
    }

    /// <summary>
    /// A <see cref="PersonSessionCreationSource.UserToken"/> session never has
    /// a restorable impersonator (the recipient is the legitimate owner of the
    /// data, not an admin), so <c>GetImpersonatorSession</c> returns null even
    /// when the session was incorrectly stamped with admin-impersonation
    /// settings.
    /// </summary>
    [TestMethod]
    public void GetImpersonatorSession_ReturnsNull_ForUserTokenSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        session.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = Guid.NewGuid(),
            ImpersonatorInteractionSessionGuid = Guid.NewGuid(),
        } );

        var service = new PersonSessionService( rockContext );

        Assert.IsNull( service.GetImpersonatorSession( session ) );
    }

    /// <summary>
    /// A <see cref="PersonSessionCreationSource.Component"/> session has no
    /// impersonator and returns null.
    /// </summary>
    [TestMethod]
    public void GetImpersonatorSession_ReturnsNull_ForComponentSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };

        var service = new PersonSessionService( rockContext );

        Assert.IsNull( service.GetImpersonatorSession( session ) );
    }

    /// <summary>
    /// An impersonation session whose stamped
    /// <see cref="PersonSessionAdminImpersonationSettings.ImpersonatorPersonSessionGuid"/>
    /// does not resolve to any <see cref="PersonSession"/> row (deleted, or
    /// never existed) returns null. This is the dangling-reference branch
    /// — the impersonation does not silently continue.
    /// </summary>
    [TestMethod]
    public void GetImpersonatorSession_ReturnsNull_WhenImpersonatorReferenceIsDangling()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var impersonationSession = new PersonSession
        {
            Id = 2,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };
        impersonationSession.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = Guid.NewGuid(), // not seeded
            ImpersonatorInteractionSessionGuid = Guid.NewGuid(),
        } );

        var service = new PersonSessionService( rockContext );

        Assert.IsNull( service.GetImpersonatorSession( impersonationSession ) );
    }

    /// <summary>
    /// <c>GetImpersonatorSession( null )</c> returns null without throwing.
    /// Defensive guard; the spec's strength mapping says "no PersonSession"
    /// is conceptual, but a service that takes a parameter must still tolerate
    /// the caller passing null.
    /// </summary>
    [TestMethod]
    public void GetImpersonatorSession_ReturnsNull_WhenSessionArgumentIsNull()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        Assert.IsNull( service.GetImpersonatorSession( null ) );
    }

    #endregion GetImpersonatorSession

    #region StartComponentSession

    /// <summary>
    /// A regular login always stamps <c>LastStepUpAuthenticationDateTime</c>
    /// — the user has just provided a primary credential — and stamps
    /// <c>LastMultiFactorAuthenticationDateTime</c> when the caller supplies
    /// an <c>mfaRecency</c> (i.e., the authenticating component is configured
    /// for two-factor authentication).
    /// </summary>
    [TestMethod]
    public void StartComponentSession_StampsStepUp_AndMfaWhenSupplied()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var mfaInstant = RockDateTime.Now;
        var session = service.StartComponentSession( requestContext: null, personAliasId: 100, userLoginId: 7, authComponentEntityTypeId: 42, isPersistent: true, mfaRecency: mfaInstant );

        Assert.AreEqual( PersonSessionCreationSource.Component, session.CreationSource );
        Assert.AreEqual( 100, session.PersonAliasId );
        Assert.AreEqual( 7, session.UserLoginId );
        Assert.AreEqual( 42, session.AuthenticationComponentId );
        Assert.IsTrue( session.IsPersistent );
        Assert.IsTrue( session.IsActive );
        Assert.IsNotNull( session.LastStepUpAuthenticationDateTime );
        Assert.AreEqual( mfaInstant, session.LastMultiFactorAuthenticationDateTime );
    }

    /// <summary>
    /// When <c>mfaRecency</c> is not supplied, <c>LastMultiFactorAuthenticationDateTime</c>
    /// stays null. The login stamps <c>LastStepUpAuthenticationDateTime</c>
    /// either way.
    /// </summary>
    [TestMethod]
    public void StartComponentSession_LeavesMfaRecencyNull_WhenNotSupplied()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = service.StartComponentSession( requestContext: null, personAliasId: 100, userLoginId: 7, authComponentEntityTypeId: 42, isPersistent: false );

        Assert.IsNotNull( session.LastStepUpAuthenticationDateTime );
        Assert.IsNull( session.LastMultiFactorAuthenticationDateTime );
    }

    /// <summary>
    /// A <c>Component</c> session never carries impersonation or user-token
    /// settings. Prevents accidental cross-pollination through the shared
    /// <c>PopulateNewSession</c> helper.
    /// </summary>
    [TestMethod]
    public void StartComponentSession_HasNoImpersonationOrUserTokenSettings()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = service.StartComponentSession( requestContext: null, personAliasId: 100, userLoginId: 7, authComponentEntityTypeId: 42, isPersistent: false );

        Assert.IsNull( session.GetAdditionalSettingsOrNull<PersonSessionAdminImpersonationSettings>() );
        Assert.IsNull( session.GetAdditionalSettingsOrNull<PersonSessionUserTokenSettings>() );
    }

    /// <summary>
    /// A PIN login can never start a sign-in session, whatever the caller.
    /// PIN logins authorize a single action (such as the check-in supervisor
    /// screen) and are not a sign-in.
    /// </summary>
    [TestMethod]
    public void StartComponentSession_PinAuthentication_Throws()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var pinEntityTypeId = SeedPinAuthenticationEntityType( rockContext );
        var service = new PersonSessionService( rockContext );

        Assert.Throws<InvalidOperationException>( () => service.StartComponentSession( requestContext: null, personAliasId: 100, userLoginId: 7, authComponentEntityTypeId: pinEntityTypeId, isPersistent: false ) );
    }

    #endregion StartComponentSession

    #region StartImpersonationSession

    /// <summary>
    /// Admin impersonation copies both recency timestamps from the
    /// impersonator's prior session so MFA-required pages continue to grant
    /// access during impersonation.
    /// </summary>
    [TestMethod]
    public void StartImpersonationSession_CopiesRecencyFromImpersonator()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var stepUpInstant = RockDateTime.Now.AddMinutes( -2 );
        var mfaInstant = RockDateTime.Now.AddMinutes( -4 );
        var impersonator = new PersonSession
        {
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            LastStepUpAuthenticationDateTime = stepUpInstant,
            LastMultiFactorAuthenticationDateTime = mfaInstant,
        };
        var impersonatorBrowserSessionId = Guid.NewGuid();

        var session = service.StartImpersonationSession( requestContext: null, targetPersonAliasId: 200, impersonator, impersonatorBrowserSessionId );

        Assert.AreEqual( stepUpInstant, session.LastStepUpAuthenticationDateTime );
        Assert.AreEqual( mfaInstant, session.LastMultiFactorAuthenticationDateTime );
    }

    /// <summary>
    /// Null recency timestamps on the impersonator stay null on the new
    /// session — no "stamp to now" fallback. Prevents an admin who has not
    /// recently authenticated from getting a fresh recency window for free
    /// by clicking "Impersonate".
    /// </summary>
    [TestMethod]
    public void StartImpersonationSession_LeavesRecencyNull_WhenImpersonatorHasNullRecency()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var impersonator = new PersonSession
        {
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            LastStepUpAuthenticationDateTime = null,
            LastMultiFactorAuthenticationDateTime = null,
        };
        var impersonatorBrowserSessionId = Guid.NewGuid();

        var session = service.StartImpersonationSession( requestContext: null, targetPersonAliasId: 200, impersonator, impersonatorBrowserSessionId );

        Assert.IsNull( session.LastStepUpAuthenticationDateTime );
        Assert.IsNull( session.LastMultiFactorAuthenticationDateTime );
    }

    /// <summary>
    /// Admin impersonation stamps <see cref="PersonSessionAdminImpersonationSettings"/>
    /// with both the impersonator's prior <c>PersonSession.Guid</c> AND prior
    /// <c>InteractionSession.Guid</c> so <c>EndImpersonationAndRestore</c>
    /// can revert both.
    /// </summary>
    [TestMethod]
    public void StartImpersonationSession_StampsAdminImpersonationSettings()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var impersonator = new PersonSession
        {
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        var impersonatorBrowserSessionId = Guid.NewGuid();

        var session = service.StartImpersonationSession( requestContext: null, targetPersonAliasId: 200, impersonator, impersonatorBrowserSessionId );

        var settings = session.GetAdditionalSettingsOrNull<PersonSessionAdminImpersonationSettings>();
        Assert.IsNotNull( settings );
        Assert.AreEqual( impersonator.Guid, settings.ImpersonatorPersonSessionGuid );
        Assert.AreEqual( impersonatorBrowserSessionId, settings.ImpersonatorInteractionSessionGuid );

        // And no user-token settings should have leaked through PopulateNewSession.
        Assert.IsNull( session.GetAdditionalSettingsOrNull<PersonSessionUserTokenSettings>() );
    }

    #endregion StartImpersonationSession

    #region StartUserTokenSession

    /// <summary>
    /// User-token sessions leave both recency timestamps null. Explicit
    /// divergence from the legacy <c>ProcessImpersonation</c> behavior, which
    /// force-stamped MFA recency and let recipients of <c>rckipid</c> links
    /// bypass MFA-required pages just by following the link.
    /// </summary>
    [TestMethod]
    public void StartUserTokenSession_LeavesBothRecencyTimestampsNull()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var token = new PersonToken { Guid = Guid.NewGuid() };

        var session = service.StartUserTokenSession( requestContext: null, targetPersonAliasId: 200, token );

        Assert.IsNull( session.LastStepUpAuthenticationDateTime );
        Assert.IsNull( session.LastMultiFactorAuthenticationDateTime );
    }

    /// <summary>
    /// User-token sessions stamp <see cref="PersonSessionUserTokenSettings"/>
    /// with the originating <c>PersonToken.Guid</c> so per-request page-scope
    /// re-validation can check the source token on every page load.
    /// </summary>
    [TestMethod]
    public void StartUserTokenSession_StampsUserTokenSettings()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var token = new PersonToken { Guid = Guid.NewGuid() };

        var session = service.StartUserTokenSession( requestContext: null, targetPersonAliasId: 200, token );

        var settings = session.GetAdditionalSettingsOrNull<PersonSessionUserTokenSettings>();
        Assert.IsNotNull( settings );
        Assert.AreEqual( token.Guid, settings.OriginatingPersonTokenGuid );

        // And no admin-impersonation settings should have leaked through PopulateNewSession.
        Assert.IsNull( session.GetAdditionalSettingsOrNull<PersonSessionAdminImpersonationSettings>() );
    }

    #endregion StartUserTokenSession

    #region FindOrCreateApiKeySession

    /// <summary>
    /// A second call to <c>FindOrCreateApiKeySession</c> for a UserLogin that
    /// already has an active <see cref="PersonSessionCreationSource.ApiKey"/>
    /// session reuses the existing row rather than creating a duplicate.
    /// Mocked-db complement of the integration test
    /// <c>FindOrCreateApiKeySession_SecondCall_ReusesExistingRow</c>.
    /// </summary>
    [TestMethod]
    public void FindOrCreateApiKeySession_SecondCall_ReturnsExistingActiveSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var existing = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 7,
            CreationSource = PersonSessionCreationSource.ApiKey,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( existing );

        var userLogin = new UserLogin
        {
            Id = 7,
            UserName = "ted-decker-apikey",
            PersonId = 50,
            Person = new Person { Id = 50, PrimaryAliasId = 100 },
        };

        var service = new PersonSessionService( rockContext );
        var resolved = service.FindOrCreateApiKeySession( requestContext: null, userLogin );

        Assert.IsNotNull( resolved );
        Assert.AreEqual( existing.Id, resolved.Id );
        Assert.AreEqual( PersonSessionCreationSource.ApiKey, resolved.CreationSource );
    }

    #endregion FindOrCreateApiKeySession

    #region FindOrCreateDeviceComponentSession

    /// <summary>
    /// When the prior session on the request belongs to the SAME
    /// <see cref="UserLogin"/>, it must NOT be marked inactive — that's
    /// the device-token-refresh case, where the existing session is
    /// reused as-is.
    /// </summary>
    [TestMethod]
    public void FindOrCreateDeviceComponentSession_SameUserLoginOnRequest_LeavesPriorActive()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var existing = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 7,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( existing );

        var userLogin = new UserLogin
        {
            Id = 7,
            UserName = "same-person",
            EntityTypeId = 42,
            PersonId = 50,
            Person = new Person { Id = 50, PrimaryAliasId = 100 },
        };

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( existing );

        var service = new PersonSessionService( rockContext );
        var resolved = service.FindOrCreateDeviceComponentSession( requestContext, userLogin );

        Assert.AreEqual( existing.Id, resolved.Id );
        Assert.IsTrue( existing.IsActive,
            "Same-UserLogin re-login is a token refresh and must NOT mark the prior session inactive." );
    }

    /// <summary>
    /// <c>FindOrCreateDeviceComponentSession</c> throws when the supplied
    /// <see cref="UserLogin"/> has no <c>EntityTypeId</c>. The
    /// AuthenticationComponent is required to stamp
    /// <c>PersonSession.AuthenticationComponentId</c>.
    /// </summary>
    [TestMethod]
    public void FindOrCreateDeviceComponentSession_ThrowsWhenUserLoginHasNoEntityType()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var userLogin = new UserLogin
        {
            Id = 7,
            UserName = "no-component",
            EntityTypeId = null,
            PersonId = 50,
            Person = new Person { Id = 50, PrimaryAliasId = 100 },
        };

        Assert.Throws<ArgumentException>(
            () => service.FindOrCreateDeviceComponentSession( requestContext: null, userLogin ) );
    }

    /// <summary>
    /// <c>GetCookieValue</c> is pure with respect to ASP.NET — it must not
    /// touch <c>System.Web.HttpContext.Current</c>. The test confirms by
    /// invoking it without an HttpContext attached to the current thread
    /// and asserting it returns a non-empty opaque string.
    /// </summary>
    [TestMethod]
    public void GetCookieValue_DoesNotRequireHttpContext()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
            IssuedDateTime = RockDateTime.Now,
        };

        // Defensively force HttpContext.Current to null on this thread to
        // make the "no HttpContext available" property explicit. Mocked-db
        // tests typically already run without an HttpContext, but pinning
        // it here makes the assertion deterministic.
        var savedContext = System.Web.HttpContext.Current;
        try
        {
            System.Web.HttpContext.Current = null;
            var cookieValue = service.GetCookieValue( session );

            Assert.IsFalse( string.IsNullOrEmpty( cookieValue ),
                "GetCookieValue should produce a non-empty opaque cookie value without HttpContext." );
        }
        finally
        {
            System.Web.HttpContext.Current = savedContext;
        }
    }

    /// <summary>
    /// When the device presents a <see cref="PersonSessionCreationSource.Legacy"/>
    /// upgrade session (its legacy cookie was upgraded on an earlier request),
    /// a device login REUSES that Legacy session rather than minting a new
    /// Component row. The legacy upgrade already resolved the request to the
    /// Legacy session and already issued a new-format cookie for it, so handing
    /// back a token for the same row keeps a single active session; creating a
    /// new Component row (and deactivating the Legacy one) would leave the
    /// response's cookie pointing at an inactive row and sign the device out.
    /// </summary>
    [TestMethod]
    public void FindOrCreateDeviceComponentSession_LegacyPriorSession_IsReused()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var legacy = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 7,
            CreationSource = PersonSessionCreationSource.Legacy,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( legacy );

        var userLogin = new UserLogin
        {
            Id = 7,
            UserName = "ted-decker-mobile",
            EntityTypeId = 42,
            PersonId = 50,
            Person = new Person { Id = 50, PrimaryAliasId = 100 },
        };

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( legacy );

        var service = new PersonSessionService( rockContext );
        var resolved = service.FindOrCreateDeviceComponentSession( requestContext, userLogin );

        // The Legacy session is reused as-is: same row, still active, and no
        // new (Component) row was created.
        Assert.AreEqual( legacy.Id, resolved.Id );
        Assert.IsTrue( legacy.IsActive, "The reused Legacy session must remain active." );
        Assert.HasCount( 1, rockContext.Set<PersonSession>().ToList() );
    }

    #endregion FindOrCreateDeviceComponentSession

    #region EndImpersonationAndRestore

    /// <summary>
    /// <c>EndImpersonationAndRestore</c> on a <c>Component</c> session is a
    /// caller bug — only admin-impersonation sessions are restorable. The
    /// method throws rather than silently doing nothing.
    /// </summary>
    [TestMethod]
    public void EndImpersonationAndRestore_ThrowsOnComponentSource()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };

        Assert.Throws<InvalidOperationException>( () => service.EndImpersonationAndRestore( session, requestContext: null ) );
    }

    /// <summary>
    /// <c>EndImpersonationAndRestore</c> on a <c>UserToken</c> session throws
    /// — user-token sessions are intentionally not restorable.
    /// </summary>
    [TestMethod]
    public void EndImpersonationAndRestore_ThrowsOnUserTokenSource()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };

        Assert.Throws<InvalidOperationException>( () => service.EndImpersonationAndRestore( session, requestContext: null ) );
    }

    /// <summary>
    /// A dangling <c>ImpersonatorPersonSessionGuid</c> (the impersonator's
    /// prior <see cref="PersonSession"/> was deleted, or never existed)
    /// returns null and marks the current session inactive. The
    /// impersonation does not silently continue.
    /// </summary>
    [TestMethod]
    public void EndImpersonationAndRestore_ReturnsNullAndMarksInactive_WhenPersonSessionRestoreReferenceIsDangling()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var impersonationSession = new PersonSession
        {
            Id = 2,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };
        impersonationSession.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = Guid.NewGuid(), // not seeded
            ImpersonatorInteractionSessionGuid = Guid.NewGuid(), // not seeded
        } );
        rockContext.Set<PersonSession>().Add( impersonationSession );

        var service = new PersonSessionService( rockContext );

        var result = service.EndImpersonationAndRestore( impersonationSession, requestContext: null );

        Assert.IsNull( result );
        Assert.IsFalse( impersonationSession.IsActive );
    }

    /// <summary>
    /// A stored browser-session id with no <c>InteractionSession</c> row
    /// behind it still restores the admin. Only the id is needed: the next
    /// tracked interaction creates the row for it.
    /// </summary>
    [TestMethod]
    public void EndImpersonationAndRestore_Restores_WhenInteractionSessionRowIsMissing()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var priorBrowserSessionId = Guid.NewGuid();

        var impersonator = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( impersonator );

        var impersonationSession = new PersonSession
        {
            Id = 2,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };
        impersonationSession.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = impersonator.Guid,
            ImpersonatorInteractionSessionGuid = priorBrowserSessionId, // no InteractionSession row
        } );
        rockContext.Set<PersonSession>().Add( impersonationSession );

        var requestContext = new RockRequestContext( new TrackingResponseContext() );
        var service = new PersonSessionService( rockContext );

        var result = service.EndImpersonationAndRestore( impersonationSession, requestContext );

        Assert.IsNotNull( result );
        Assert.AreEqual( impersonator.Guid, result.Guid );
        Assert.IsFalse( impersonationSession.IsActive );
        Assert.AreEqual( priorBrowserSessionId, requestContext.SessionGuid,
            "Browser-session id should be re-pointed at the stored id even without an InteractionSession row." );
    }

    #endregion EndImpersonationAndRestore

    #region Browser-session id reset / restore

    /// <summary>
    /// <see cref="PersonSessionService.StartImpersonationSession"/> regenerates
    /// the browser-session identifier on the supplied
    /// <see cref="RockRequestContext"/> so the next interaction-tracking call
    /// creates a fresh <see cref="InteractionSession"/> row tied to the
    /// impersonation session rather than continuing to write activity against
    /// the impersonator's prior row.
    /// </summary>
    [TestMethod]
    public void StartImpersonationSession_RegeneratesBrowserSessionId()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var requestContext = new RockRequestContext();
        var priorBrowserSessionId = requestContext.SessionGuid;

        var impersonator = new PersonSession
        {
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        var impersonatorBrowserSessionId = Guid.NewGuid();

        service.StartImpersonationSession( requestContext, targetPersonAliasId: 200, impersonator, impersonatorBrowserSessionId );

        Assert.AreNotEqual( priorBrowserSessionId, requestContext.SessionGuid,
            "Browser-session id should be regenerated so the impersonation session gets a fresh InteractionSession." );
        Assert.AreNotEqual( impersonatorBrowserSessionId, requestContext.SessionGuid,
            "Regenerated browser-session id must not collide with the impersonator's prior InteractionSession.Guid." );
    }

    /// <summary>
    /// <see cref="PersonSessionService.EndImpersonationAndRestore"/> re-points
    /// the browser-session identifier at the impersonator's prior
    /// <c>InteractionSession.Guid</c> on a successful restore. This is the
    /// seam that re-attaches the admin's pre-impersonation activity trail.
    /// </summary>
    [TestMethod]
    public void EndImpersonationAndRestore_RePointsBrowserSessionId_OnSuccessfulRestore()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var impersonator = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( impersonator );

        var priorInteractionSession = new InteractionSession { Id = 1, Guid = Guid.NewGuid() };
        rockContext.Set<InteractionSession>().Add( priorInteractionSession );

        var impersonationSession = new PersonSession
        {
            Id = 2,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };
        impersonationSession.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = impersonator.Guid,
            ImpersonatorInteractionSessionGuid = priorInteractionSession.Guid,
        } );
        rockContext.Set<PersonSession>().Add( impersonationSession );

        var response = new TrackingResponseContext();
        var requestContext = new RockRequestContext( response );
        var service = new PersonSessionService( rockContext );

        var restored = service.EndImpersonationAndRestore( impersonationSession, requestContext );

        Assert.IsNotNull( restored );
        Assert.AreEqual( impersonator.Guid, restored.Guid );
        Assert.IsFalse( impersonationSession.IsActive );
        Assert.AreEqual( priorInteractionSession.Guid, requestContext.SessionGuid,
            "Browser-session id should be re-pointed at the impersonator's prior InteractionSession on restore." );

        // Symmetric with ImpersonatePerson: the end-side method writes the
        // new auth cookie pointing at the restored session and updates the
        // request context's PersonSession so the rest of the request sees
        // the admin's restored identity.
        // Filter to the auth cookie: restore also re-points the browser-session
        // id, which now writes a .ROCK_SESSION_ID cookie.
        Assert.HasCount( 1, response.AddedCookies.Where( c => c.Name == PersonSessionService.AuthCookieName ).ToList(),
            "EndImpersonationAndRestore must write the new auth cookie for the restored session." );
        Assert.AreEqual( restored.Guid, requestContext.PersonSession.Guid,
            "EndImpersonationAndRestore must attach the restored session to the request context." );
    }

    /// <summary>
    /// When restore fails (either prior-session reference is dangling),
    /// <see cref="PersonSessionService.EndImpersonationAndRestore"/> does NOT
    /// touch the request's browser-session identifier. The user becomes
    /// anonymous; the next interaction-tracking call writes against whatever
    /// the current browser-session id resolves to (which, having no
    /// PersonSession, means a NULL <c>PersonSessionId</c> on insert / no
    /// adoption on update).
    /// </summary>
    [TestMethod]
    public void EndImpersonationAndRestore_DoesNotTouchBrowserSessionId_OnDanglingRestore()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var impersonationSession = new PersonSession
        {
            Id = 2,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };
        impersonationSession.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = Guid.NewGuid(), // not seeded
            ImpersonatorInteractionSessionGuid = Guid.NewGuid(), // not seeded
        } );
        rockContext.Set<PersonSession>().Add( impersonationSession );

        var response = new TrackingResponseContext();
        var requestContext = new RockRequestContext( response );
        var priorBrowserSessionId = requestContext.SessionGuid;
        var service = new PersonSessionService( rockContext );

        var restored = service.EndImpersonationAndRestore( impersonationSession, requestContext );

        Assert.IsNull( restored );
        Assert.AreEqual( priorBrowserSessionId, requestContext.SessionGuid,
            "Browser-session id should not be re-pointed when the restore is refused." );

        // Symmetric failure handling: the dangling-restore path must expire
        // the auth cookie so the next request resolves anonymously instead
        // of trying to use the now-inactive impersonation session.
        Assert.HasCount( 1, response.RemovedCookies,
            "EndImpersonationAndRestore must expire the auth cookie when the restore reference is dangling." );
        Assert.HasCount( 0, response.AddedCookies,
            "No new auth cookie should be written when the restore is refused." );
    }

    /// <summary>
    /// <see cref="RockRequestContext.RegenerateBrowserSessionId"/> assigns a
    /// fresh <see cref="Guid"/> and exposes it via <c>SessionGuid</c> so
    /// downstream code in the same request observes the new identifier.
    /// </summary>
    [TestMethod]
    public void RegenerateBrowserSessionId_AssignsFreshGuid()
    {
        var requestContext = new RockRequestContext();
        var prior = requestContext.SessionGuid;

        var regenerated = requestContext.RegenerateBrowserSessionId();

        Assert.AreNotEqual( prior, regenerated );
        Assert.AreEqual( regenerated, requestContext.SessionGuid,
            "SessionGuid should reflect the regenerated value for the rest of the request." );
    }

    /// <summary>
    /// <see cref="RockRequestContext.SetBrowserSessionId(Guid)"/> writes the
    /// supplied <see cref="Guid"/> through to <c>SessionGuid</c> and persists it
    /// as the <see cref="Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID"/>
    /// cookie (a session cookie, no expiration) so subsequent requests carry it.
    /// </summary>
    [TestMethod]
    public void SetBrowserSessionId_WritesSuppliedGuid_AndSessionCookie()
    {
        var response = new TrackingResponseContext();
        var requestContext = new RockRequestContext( response );
        var target = Guid.NewGuid();

        requestContext.SetBrowserSessionId( target );

        Assert.AreEqual( target, requestContext.SessionGuid );

        var sessionCookie = response.AddedCookies.Single( c => c.Name == Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID );
        Assert.AreEqual( target.ToString(), sessionCookie.Value );
        Assert.IsNull( sessionCookie.Expires, "The browser-session cookie should be a session cookie (no expiration)." );
    }

    #endregion Browser-session id reset / restore

    #region ImpersonatePerson

    /// <summary>
    /// <see cref="PersonSessionService.ImpersonatePerson"/> on a request
    /// with an active admin <see cref="PersonSession"/> and matching
    /// <see cref="InteractionSession"/> creates exactly one new
    /// <see cref="PersonSessionCreationSource.Impersonation"/> session,
    /// writes NO <see cref="PersonToken"/> row, and writes one cookie via
    /// the request context.
    /// </summary>
    [TestMethod]
    public void ImpersonatePerson_ActiveAdminSession_CreatesImpersonationSession_NoPersonToken()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedAdminImpersonatorEnvironment(
            rockContext,
            out var adminSession,
            out var adminInteractionSession,
            out var targetPersonAliasId );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( new Dictionary<string, string>
        {
            [ChatSessionHelper.SignedInCookieName] = "1"
        }, response );
        requestContext.SetPersonSession( adminSession );
        requestContext.SetBrowserSessionId( adminInteractionSession.Guid );

        PersonSessionService.ImpersonatePerson( requestContext, targetPersonAliasId );

        Assert.IsTrue( response.AddedCookies.Any( c => c.Name == "rock_chat_dismiss" ) );
        Assert.AreEqual( 1, response.RemovedCookies.Count( c => c.Name == ChatSessionHelper.SignedInCookieName ) );
        var newSessions = rockContext.Set<PersonSession>()
            .Where( s => s.CreationSource == PersonSessionCreationSource.Impersonation )
            .ToList();
        Assert.HasCount( 1, newSessions, "ImpersonatePerson must create exactly one Impersonation session." );

        var newSession = newSessions.Single();
        Assert.AreEqual( targetPersonAliasId, newSession.PersonAliasId );
        Assert.IsTrue( newSession.IsActive );

        Assert.HasCount( 0, rockContext.Set<PersonToken>().ToList(),
            "ImpersonatePerson must not write a PersonToken row." );

        // Filter to the auth cookie: impersonation also regenerates the
        // browser-session id, which now writes a .ROCK_SESSION_ID cookie.
        Assert.HasCount( 1, response.AddedCookies.Where( c => c.Name == PersonSessionService.AuthCookieName ).ToList(),
            "ImpersonatePerson must write the new-format auth cookie via the request context." );

        Assert.AreEqual( newSession.Guid, requestContext.PersonSession.Guid,
            "ImpersonatePerson must replace the request context's PersonSession with the new impersonation session." );
    }

    /// <summary>
    /// An email link session cannot start an impersonation, because the new
    /// session would not follow the token's limits.
    /// </summary>
    [TestMethod]
    public void ImpersonatePerson_EmailLinkSession_ThrowsAndCreatesNothing()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedAdminImpersonatorEnvironment( rockContext, out var adminSession, out _, out var targetPersonAliasId );
        adminSession.CreationSource = PersonSessionCreationSource.UserToken;

        AssertImpersonatePersonIsRefused( rockContext, adminSession, targetPersonAliasId );
    }

    /// <summary>
    /// Someone whose profile requires two-factor authentication must complete
    /// it before impersonating, because an impersonation session always
    /// satisfies that requirement.
    /// </summary>
    [TestMethod]
    public void ImpersonatePerson_RequiredTwoFactorNotCompleted_ThrowsAndCreatesNothing()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedAdminImpersonatorEnvironment( rockContext, out var adminSession, out _, out var targetPersonAliasId );

        SeedSecuritySettings( settings => settings.RequireTwoFactorAuthenticationForAccountProtectionProfiles = new List<Rock.Utility.Enums.AccountProtectionProfile>
        {
            Rock.Utility.Enums.AccountProtectionProfile.High,
        } );

        adminSession.LastMultiFactorAuthenticationDateTime = null;
        adminSession.PersonAlias = new PersonAlias
        {
            Person = new Person { AccountProtectionProfile = Rock.Utility.Enums.AccountProtectionProfile.High },
        };

        AssertImpersonatePersonIsRefused( rockContext, adminSession, targetPersonAliasId );

        adminSession.LastMultiFactorAuthenticationDateTime = RockDateTime.Now.AddDays( -1 );
        var requestContext = new RockRequestContext( new TrackingResponseContext() );
        requestContext.SetPersonSession( adminSession );

        PersonSessionService.ImpersonatePerson( requestContext, targetPersonAliasId );

        Assert.AreEqual( PersonSessionCreationSource.Impersonation, requestContext.PersonSession.CreationSource,
            "Impersonation must be allowed once two-factor was completed." );
    }

    /// <summary>
    /// Asserts that the session may not start an impersonation and that nothing changes.
    /// </summary>
    private static void AssertImpersonatePersonIsRefused( RockContext rockContext, PersonSession session, int targetPersonAliasId )
    {
        var response = new TrackingResponseContext();
        var requestContext = new RockRequestContext( response );
        requestContext.SetPersonSession( session );

        Assert.ThrowsExactly<InvalidOperationException>( () => PersonSessionService.ImpersonatePerson( requestContext, targetPersonAliasId ) );

        Assert.IsFalse( rockContext.Set<PersonSession>().Any( ps => ps.CreationSource == PersonSessionCreationSource.Impersonation ) );
        Assert.IsEmpty( response.AddedCookies );
        Assert.AreEqual( session.Guid, requestContext.PersonSession.Guid );
        Assert.IsTrue( session.IsActive );
    }

    /// <summary>
    /// <see cref="PersonSessionService.ImpersonatePerson"/> stamps the
    /// impersonator's prior <see cref="PersonSession.Guid"/> and prior
    /// <see cref="InteractionSession.Guid"/> onto the new session via
    /// <see cref="PersonSessionAdminImpersonationSettings"/> so
    /// <see cref="PersonSessionService.EndImpersonationAndRestore"/> can
    /// later revert.
    /// </summary>
    [TestMethod]
    public void ImpersonatePerson_StampsAdminImpersonationSettings_OnNewSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedAdminImpersonatorEnvironment(
            rockContext,
            out var adminSession,
            out var adminInteractionSession,
            out var targetPersonAliasId );

        var requestContext = new RockRequestContext( new TrackingResponseContext() );
        requestContext.SetPersonSession( adminSession );
        requestContext.SetBrowserSessionId( adminInteractionSession.Guid );

        PersonSessionService.ImpersonatePerson( requestContext, targetPersonAliasId );

        var newSession = rockContext.Set<PersonSession>()
            .Single( s => s.CreationSource == PersonSessionCreationSource.Impersonation );

        var settings = newSession.GetAdditionalSettingsOrNull<PersonSessionAdminImpersonationSettings>();
        Assert.IsNotNull( settings );
        Assert.AreEqual( adminSession.Guid, settings.ImpersonatorPersonSessionGuid );
        Assert.AreEqual( adminInteractionSession.Guid, settings.ImpersonatorInteractionSessionGuid );
    }

    /// <summary>
    /// <see cref="PersonSessionService.ImpersonatePerson"/> does not require an
    /// <see cref="InteractionSession"/> row for the admin's browser-session id.
    /// An admin whose browser has no tracked interaction yet can still
    /// impersonate, and the id is stamped for the later restore.
    /// </summary>
    [TestMethod]
    public void ImpersonatePerson_NoInteractionSessionRow_StillImpersonates()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedAdminImpersonatorEnvironment(
            rockContext,
            out var adminSession,
            out _,
            out var targetPersonAliasId );

        var adminBrowserSessionId = Guid.NewGuid(); // no InteractionSession row
        var requestContext = new RockRequestContext( new TrackingResponseContext() );
        requestContext.SetPersonSession( adminSession );
        requestContext.SetBrowserSessionId( adminBrowserSessionId );

        PersonSessionService.ImpersonatePerson( requestContext, targetPersonAliasId );

        var newSession = rockContext.Set<PersonSession>()
            .Single( s => s.CreationSource == PersonSessionCreationSource.Impersonation );

        var settings = newSession.GetAdditionalSettingsOrNull<PersonSessionAdminImpersonationSettings>();
        Assert.IsNotNull( settings );
        Assert.AreEqual( adminBrowserSessionId, settings.ImpersonatorInteractionSessionGuid );
        Assert.AreEqual( newSession.Guid, requestContext.PersonSession.Guid );
    }

    /// <summary>
    /// <see cref="PersonSessionService.ImpersonatePerson"/> throws
    /// <see cref="InvalidOperationException"/> when the request has no
    /// active <see cref="PersonSession"/>. No <see cref="PersonSession"/>,
    /// no cookie write, and no <see cref="PersonToken"/> mutation occur.
    /// </summary>
    [TestMethod]
    public void ImpersonatePerson_NoActiveSession_ThrowsAndMutatesNothing()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var response = new TrackingResponseContext();
        var requestContext = new RockRequestContext( response );
        // Intentionally no PersonSession on the request context.

        Assert.Throws<InvalidOperationException>(
            () => PersonSessionService.ImpersonatePerson( requestContext, targetPersonAliasId: 200 ) );

        Assert.HasCount( 0, rockContext.Set<PersonSession>().ToList(),
            "No PersonSession should be created when ImpersonatePerson throws." );
        Assert.HasCount( 0, response.AddedCookies,
            "No cookie should be written when ImpersonatePerson throws." );
    }

    /// <summary>
    /// <see cref="PersonSessionService.ImpersonatePerson"/> does not touch
    /// any <see cref="PersonToken"/> row's <see cref="PersonToken.TimesUsed"/>.
    /// Guards against future code accidentally re-coupling admin
    /// impersonation to the legacy <c>PersonToken</c> path.
    /// </summary>
    [TestMethod]
    public void ImpersonatePerson_DoesNotMutatePersonTokenTimesUsed()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedAdminImpersonatorEnvironment(
            rockContext,
            out var adminSession,
            out var adminInteractionSession,
            out var targetPersonAliasId );

        // Seed an unrelated PersonToken so we can verify TimesUsed unchanged.
        var unrelatedToken = new PersonToken
        {
            Id = 99,
            Guid = Guid.NewGuid(),
            PersonAliasId = targetPersonAliasId,
            TimesUsed = 0,
        };
        rockContext.Set<PersonToken>().Add( unrelatedToken );

        var requestContext = new RockRequestContext( new TrackingResponseContext() );
        requestContext.SetPersonSession( adminSession );
        requestContext.SetBrowserSessionId( adminInteractionSession.Guid );

        PersonSessionService.ImpersonatePerson( requestContext, targetPersonAliasId );

        Assert.AreEqual( 0, unrelatedToken.TimesUsed,
            "ImpersonatePerson must not increment any PersonToken.TimesUsed." );
    }

    /// <summary>
    /// <see cref="PersonSessionService.BuildImpersonationHistoryLogin"/>
    /// stamps the impersonated person on <see cref="HistoryLogin.PersonAliasId"/>,
    /// leaves <see cref="HistoryLogin.UserName"/> null (the legacy obfuscated
    /// rckipid value is gone in the new model), marks the event successful,
    /// and writes <c>LoginContext = "Impersonation"</c> plus the impersonator's
    /// full name into the related data. Tests the audit-row construction
    /// directly because <see cref="HistoryLogin.SaveAfterDelay"/> uses a
    /// background <c>Task.Run</c> with its own non-mocked <c>RockContext</c>
    /// and cannot be observed through the mocked save path.
    /// </summary>
    [TestMethod]
    public void BuildImpersonationHistoryLogin_PopulatesExpectedFields()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // Admin "Ted Decker" impersonating target person.
        var admin = new Person
        {
            Id = 50,
            FirstName = "Ted",
            LastName = "Decker",
            NickName = "Ted",
            PrimaryAliasId = 100,
        };
        var adminAlias = new PersonAlias { Id = 100, PersonId = 50, Person = admin };
        rockContext.Set<Person>().Add( admin );
        rockContext.Set<PersonAlias>().Add( adminAlias );

        var adminSession = new PersonSession
        {
            Id = 10,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        var impersonationSession = new PersonSession
        {
            Id = 11,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };

        var historyLogin = PersonSessionService.BuildImpersonationHistoryLogin(
            rockContext, impersonationSession, adminSession );

        Assert.IsNotNull( historyLogin );
        Assert.IsNull( historyLogin.UserName, "UserName must be null under the new model (no rckipid to obfuscate)." );
        Assert.IsNull( historyLogin.UserLoginId );
        Assert.AreEqual( 200, historyLogin.PersonAliasId,
            "PersonAliasId must point at the impersonated person." );
        Assert.IsTrue( historyLogin.WasLoginSuccessful );

        var relatedData = historyLogin.GetRelatedDataOrNull();
        Assert.IsNotNull( relatedData );
        Assert.AreEqual( "Impersonation", relatedData.LoginContext );
        Assert.AreEqual( admin.FullName, relatedData.ImpersonatedByPersonFullName );
    }

    /// <summary>
    /// Seeds a minimum set of entities (impersonator Person + PersonAlias +
    /// active Component PersonSession + InteractionSession + target
    /// PersonAlias) so the <see cref="PersonSessionService.ImpersonatePerson"/>
    /// tests can run end-to-end through the mocked context.
    /// </summary>
    private static void SeedAdminImpersonatorEnvironment(
        RockContext rockContext,
        out PersonSession adminSession,
        out InteractionSession adminInteractionSession,
        out int targetPersonAliasId )
    {
        // Admin (Ted Decker).
        var admin = new Person
        {
            Id = 50,
            FirstName = "Ted",
            LastName = "Decker",
            NickName = "Ted",
            PrimaryAliasId = 100,
        };
        var adminAlias = new PersonAlias { Id = 100, PersonId = 50, Person = admin };
        rockContext.Set<Person>().Add( admin );
        rockContext.Set<PersonAlias>().Add( adminAlias );

        // Target (impersonated person).
        var target = new Person { Id = 51, PrimaryAliasId = 200 };
        var targetAlias = new PersonAlias { Id = 200, PersonId = 51, Person = target };
        rockContext.Set<Person>().Add( target );
        rockContext.Set<PersonAlias>().Add( targetAlias );
        targetPersonAliasId = 200;

        // Admin's active Component session.
        adminSession = new PersonSession
        {
            Id = 10,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( adminSession );

        // Admin's current InteractionSession (keyed by browser-session id).
        adminInteractionSession = new InteractionSession
        {
            Id = 20,
            Guid = Guid.NewGuid(),
        };
        rockContext.Set<InteractionSession>().Add( adminInteractionSession );
    }

    #endregion ImpersonatePerson

    #region Cookie I/O — Encode / Decode

    /// <summary>
    /// A payload encoded via <c>GetCookieValue</c> + the internal
    /// <c>TryDecodeCookie</c> round-trips back to the same session Guid and
    /// payload version. The <c>iat</c> field captures the encode-time
    /// timestamp.
    /// </summary>
    [TestMethod]
    public void GetCookieValue_TryDecodeCookie_RoundTripsPayload()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };

        var before = RockDateTime.Now;
        var cookieValue = service.GetCookieValue( session );
        var after = RockDateTime.Now;

        Assert.IsFalse( cookieValue.IsNullOrWhiteSpace() );

        PersonSessionService.TryDecodeCookie( cookieValue, out var decoded, out var metadata );
        Assert.IsNotNull( decoded );
        Assert.AreEqual( session.Guid, decoded.SessionGuid );
        Assert.AreEqual( PersonSessionService.CookiePayloadVersion, decoded.Version );
        Assert.IsTrue( decoded.IssuedAt >= before && decoded.IssuedAt <= after,
            "Cookie iat should fall in the window between encode start and end." );

        Assert.IsNotNull( metadata );
        Assert.IsFalse( metadata.DecryptedWithOldKey, "Fresh cookie should decrypt with the current key." );
        Assert.AreEqual( PersonSessionService.CookiePayloadVersion, metadata.PayloadVersion );
    }

    /// <summary>
    /// A tampered cookie value (one character mutated mid-string) decrypts
    /// to <c>null</c> via the encrypt-then-MAC authentication step, and
    /// <c>TryDecodeCookie</c> returns false. The auth pipeline silently
    /// treats this as an absent cookie.
    /// </summary>
    [TestMethod]
    public void TryDecodeCookie_ReturnsFalse_ForTamperedCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };

        var cookieValue = service.GetCookieValue( session );

        // Flip a character roughly in the middle of the base64 payload to
        // hit the ciphertext (not the V2 footer or the trailing tag).
        var midpoint = cookieValue.Length / 2;
        var tamperedChar = cookieValue[midpoint] == 'A' ? 'B' : 'A';
        var tamperedCookie = cookieValue.Substring( 0, midpoint ) + tamperedChar + cookieValue.Substring( midpoint + 1 );

        PersonSessionService.TryDecodeCookie( tamperedCookie, out var decoded, out var metadata );
        Assert.IsNull( decoded, "Tampered ciphertext should fail HMAC verification and decode to null." );
        Assert.IsNull( metadata );
    }

    /// <summary>
    /// A correct payload that was encrypted by any other feature is not an
    /// auth cookie. Only a value encrypted for the cookie's own purpose decodes.
    /// </summary>
    [TestMethod]
    public void TryDecodeCookie_ReturnsFalse_ForPayloadEncryptedByAnotherFeature()
    {
        var payload = $"{{\"v\":1,\"sid\":\"{Guid.NewGuid()}\",\"iat\":\"{RockDateTime.Now:s}\"}}";

        var generalValue = Encryption.EncryptString( payload );
        var otherPurposeValue = Encryption.EncryptStringForPurpose( payload, "Rock.Tests.OtherPurpose" );
        var cookieValue = Encryption.EncryptStringForPurpose( payload, PersonSessionService.AuthCookieEncryptionPurpose );

        Assert.IsFalse( PersonSessionService.TryDecodeCookie( generalValue, out _, out _ ) );
        Assert.IsFalse( PersonSessionService.TryDecodeCookie( otherPurposeValue, out _, out _ ) );
        Assert.IsTrue( PersonSessionService.TryDecodeCookie( cookieValue, out _, out _ ), "The same payload must decode when it is encrypted as a cookie." );
    }

    /// <summary>
    /// The plaintext payload emitted by <c>GetCookieValue</c> is a pure
    /// System.Text.Json object with exactly three short-named properties
    /// (<c>v</c>, <c>sid</c>, <c>iat</c>) and no Newtonsoft.Json-style type
    /// discriminator (<c>$type</c>) or property casing override. Locks down
    /// the wire format so a future Newtonsoft re-introduction would visibly
    /// break the test.
    /// </summary>
    [TestMethod]
    public void GetCookieValue_WireFormat_HasNoNewtonsoftArtifacts()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };

        var cookieValue = service.GetCookieValue( session );

        // Decrypt directly to inspect the plaintext wire bytes.
        var plaintext = Rock.Security.Encryption.DecryptStringForPurpose( cookieValue, PersonSessionService.AuthCookieEncryptionPurpose );
        Assert.IsFalse( plaintext.IsNullOrWhiteSpace() );

        using var document = JsonDocument.Parse( plaintext );
        var root = document.RootElement;
        Assert.AreEqual( JsonValueKind.Object, root.ValueKind );

        var propertyNames = root.EnumerateObject().Select( p => p.Name ).ToList();
        CollectionAssert.AreEquivalent( new[] { "v", "sid", "iat" }, propertyNames,
            "Cookie payload should contain exactly v/sid/iat with no extras." );

        Assert.DoesNotContain( "$type", plaintext, "Cookie payload should not contain Newtonsoft type discriminators." );
        Assert.DoesNotContain( "Version", plaintext, "Cookie payload should use short key names, not PascalCase property names." );
        Assert.DoesNotContain( "SessionGuid", plaintext, "Cookie payload should use short key names, not PascalCase property names." );
        Assert.DoesNotContain( "IssuedAt", plaintext, "Cookie payload should use short key names, not PascalCase property names." );
    }

    #endregion Cookie I/O — Encode / Decode

    #region ResolveSessionForRequest — absent / undecodable / inactive

    /// <summary>
    /// A request with no <c>.ROCK</c> cookie present returns null and does
    /// not mutate the response.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_AbsentCookie_ReturnsNullAndDoesNotMutateResponse()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue: null, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNull( result );
        Assert.IsEmpty( response.AddedCookies );
        Assert.IsEmpty( response.RemovedCookies );
    }

    /// <summary>
    /// A request bearing a legacy <c>FormsAuthenticationTicket</c>-format
    /// cookie (no <c>"V2"</c> footer) is returned as null without mutating
    /// the response.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_LegacyFormatCookie_ReturnsNullAndLeavesCookieAlone()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // A legacy FormsAuthenticationTicket value is base64 but has no V2
        // footer; the decoder bails before any session lookup.
        var legacyLookingValue = Convert.ToBase64String( [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08] );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( legacyLookingValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNull( result );
        Assert.IsEmpty( response.AddedCookies );
        Assert.IsEmpty( response.RemovedCookies );
    }

    /// <summary>
    /// A request whose cookie decodes to a <see cref="PersonSession"/> that
    /// is marked inactive returns null and expires the cookie on the
    /// response.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_InactiveSession_ReturnsNullAndExpiresCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = false, // inactive
            IsPersistent = false,
        };
        rockContext.Set<PersonSession>().Add( session );

        var cookieValue = service.GetCookieValue( session );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNull( result );
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// A request whose cookie decodes to a <see cref="PersonSession"/> past
    /// its <c>ExpiresDateTime</c> returns null and expires the cookie.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_ExpiredSession_ReturnsNullAndExpiresCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            ExpiresDateTime = RockDateTime.Now.AddHours( -1 ), // expired one hour ago
            IsPersistent = false,
        };
        rockContext.Set<PersonSession>().Add( session );

        var cookieValue = service.GetCookieValue( session );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNull( result );
        Assert.HasCount( 1, response.RemovedCookies );
    }

    /// <summary>
    /// A session whose <see cref="UserLogin"/> has been locked out is rejected:
    /// resolution returns null, the session is marked inactive, and the auth
    /// cookie is cleared. (Replaces the locked-out sign-out that the obsolete
    /// <c>UserLoginService.GetCurrentUser</c> used to perform.)
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_LockedOutUserLogin_SignsOutAndReturnsNull()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // ResolveSessionForRequest reaches the security-settings (kill-switch)
        // check, which needs the Text FieldType available to persist settings.
        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );

        var userLogin = new UserLogin
        {
            Id = 50,
            UserName = "locked",
            PersonId = 100,
            IsConfirmed = true,
            IsLockedOut = true,
        };
        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            UserLoginId = 50,
            UserLogin = userLogin,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = false,
        };
        rockContext.Set<UserLogin>().Add( userLogin );
        rockContext.Set<PersonSession>().Add( session );

        var cookieValue = service.GetCookieValue( session );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNull( result );
        Assert.IsFalse( session.IsActive, "A locked-out login's session must be marked inactive." );
        Assert.IsTrue( response.RemovedCookies.Any( c => c.Name == PersonSessionService.AuthCookieName ),
            "The auth cookie must be cleared for a locked-out login." );
    }

    /// <summary>
    /// A session whose <see cref="UserLogin"/> is no longer confirmed is
    /// rejected the same way a locked-out login is.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_UnconfirmedUserLogin_SignsOutAndReturnsNull()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // ResolveSessionForRequest reaches the security-settings (kill-switch)
        // check, which needs the Text FieldType available to persist settings.
        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );

        var userLogin = new UserLogin
        {
            Id = 51,
            UserName = "unconfirmed",
            PersonId = 100,
            IsConfirmed = false,
            IsLockedOut = false,
        };
        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            UserLoginId = 51,
            UserLogin = userLogin,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = false,
        };
        rockContext.Set<UserLogin>().Add( userLogin );
        rockContext.Set<PersonSession>().Add( session );

        var cookieValue = service.GetCookieValue( session );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNull( result );
        Assert.IsFalse( session.IsActive, "An unconfirmed login's session must be marked inactive." );
        Assert.IsTrue( response.RemovedCookies.Any( c => c.Name == PersonSessionService.AuthCookieName ),
            "The auth cookie must be cleared for an unconfirmed login." );
    }

    /// <summary>
    /// A session backed by a confirmed, non-locked-out <see cref="UserLogin"/>
    /// resolves normally (regression guard for the locked-out / unconfirmed
    /// check above).
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_ConfirmedActiveUserLogin_ReturnsSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // ResolveSessionForRequest reaches the security-settings (kill-switch)
        // check, which needs the Text FieldType available to persist settings.
        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );

        var userLogin = new UserLogin
        {
            Id = 52,
            UserName = "good",
            PersonId = 100,
            IsConfirmed = true,
            IsLockedOut = false,
        };
        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            UserLoginId = 52,
            UserLogin = userLogin,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = false,
        };
        rockContext.Set<UserLogin>().Add( userLogin );
        rockContext.Set<PersonSession>().Add( session );

        var cookieValue = service.GetCookieValue( session );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNotNull( result, "A confirmed, non-locked-out login should resolve normally." );
        Assert.IsTrue( session.IsActive, "The session should remain active." );
    }

    /// <summary>
    /// A session whose <see cref="PersonSession.IssuedDateTime"/> precedes the
    /// <c>RejectAuthenticationCookiesIssuedBefore</c> kill-switch threshold is
    /// rejected on the next request: the helper returns null, the session is
    /// marked inactive, and the stale cookie is expired. The cookie carries a
    /// RECENT <c>IssuedAt</c> (<see cref="PersonSessionService.GetCookieValue"/>
    /// always stamps it with "now"), yet the session is still rejected — proving
    /// the kill switch keys off <see cref="PersonSession.IssuedDateTime"/>, not the
    /// cookie's <c>iat</c>, which is what closes the reissue-bypass weakness.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_SessionIssuedBeforeKillSwitchThreshold_IsRejectedAndCookieExpired()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // Building the default security settings goes through SystemSettings, which
        // needs the Text FieldType available.
        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );

        // Kill switch: reject any session issued before 5 minutes ago. The service
        // reads SecuritySettings from RockCache first, so publish the threshold there
        // for ResolveSessionForRequest to read deterministically (the test scope clears
        // RockCache on dispose, so this does not leak to other tests).
        var settingsService = new SecuritySettingsService();
        settingsService.SecuritySettings.RejectAuthenticationCookiesIssuedBefore = RockDateTime.Now.AddMinutes( -5 );
        // The mock seeds no roles, so the default AccountProtectionProfileSecurityGroup
        // entries resolve to null RoleCache; clear them so the cache-hit
        // RefreshSecurityGroups (which the kill-switch path does not use) does not NRE.
        settingsService.SecuritySettings.AccountProtectionProfileSecurityGroup.Clear();
        Rock.Web.Cache.RockCache.AddOrUpdate( SecuritySettingsService.SecuritySettingsCacheKey, settingsService.SecuritySettings );

        var userLogin = new UserLogin
        {
            Id = 52,
            UserName = "good",
            PersonId = 100,
            IsConfirmed = true,
            IsLockedOut = false,
        };
        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            UserLoginId = 52,
            UserLogin = userLogin,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = false,
            // The row value the kill switch inspects - issued BEFORE the threshold.
            IssuedDateTime = RockDateTime.Now.AddMinutes( -10 ),
        };
        rockContext.Set<UserLogin>().Add( userLogin );
        rockContext.Set<PersonSession>().Add( session );

        // GetCookieValue stamps IssuedAt = now, so the cookie's iat is recent even
        // though the session's IssuedDateTime is older - the reissued-cookie case.
        var cookieValue = service.GetCookieValue( session );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNull( result, "A session issued before the kill-switch threshold must be rejected." );
        Assert.IsFalse( session.IsActive, "The rejected session must be marked inactive." );
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// Regression guard against over-rejection: a session whose
    /// <see cref="PersonSession.IssuedDateTime"/> is after the
    /// <c>RejectAuthenticationCookiesIssuedBefore</c> threshold resolves normally
    /// and is left active.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_SessionIssuedAfterKillSwitchThreshold_Resolves()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );

        var settingsService = new SecuritySettingsService();
        settingsService.SecuritySettings.RejectAuthenticationCookiesIssuedBefore = RockDateTime.Now.AddMinutes( -5 );
        // See the before-threshold test: clear the role-backed dictionary the mock
        // cannot populate so the cache-hit RefreshSecurityGroups does not NRE.
        settingsService.SecuritySettings.AccountProtectionProfileSecurityGroup.Clear();
        Rock.Web.Cache.RockCache.AddOrUpdate( SecuritySettingsService.SecuritySettingsCacheKey, settingsService.SecuritySettings );

        var userLogin = new UserLogin
        {
            Id = 52,
            UserName = "good",
            PersonId = 100,
            IsConfirmed = true,
            IsLockedOut = false,
        };
        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            UserLoginId = 52,
            UserLogin = userLogin,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = false,
            // Issued AFTER the threshold - must NOT be rejected.
            IssuedDateTime = RockDateTime.Now.AddMinutes( -1 ),
        };
        rockContext.Set<UserLogin>().Add( userLogin );
        rockContext.Set<PersonSession>().Add( session );

        var cookieValue = service.GetCookieValue( session );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNotNull( result, "A session issued after the kill-switch threshold must resolve normally." );
        Assert.IsTrue( session.IsActive, "The session must remain active." );
    }

    /// <summary>
    /// An impersonation session resolves while the admin who started it could
    /// still use their own session, including when the impersonation was started
    /// from another impersonation.
    /// </summary>
    /// <param name="isNested">Whether the admin was already impersonating someone.</param>
    [TestMethod]
    [DataRow( false )]
    [DataRow( true )]
    public void ResolveSessionForRequest_ImpersonationWithValidAdmin_ResolvesNormally( bool isNested )
    {
        var (result, session, response) = ResolveImpersonationSession( ( admin, _ ) => { }, isNested );

        Assert.IsNotNull( result );
        Assert.AreEqual( session.Guid, result.Guid );
        Assert.IsTrue( session.IsActive );
        Assert.IsEmpty( response.RemovedCookies );
    }

    /// <summary>
    /// An impersonation session is signed out once the admin who started it
    /// could no longer use their own session, including when the impersonation
    /// was started from another impersonation.
    /// </summary>
    /// <param name="reason">Why the admin's session is no longer valid.</param>
    /// <param name="isNested">Whether the admin was already impersonating someone.</param>
    [TestMethod]
    [DataRow( "LockedOut", false )]
    [DataRow( "LockedOut", true )]
    [DataRow( "Unconfirmed", false )]
    [DataRow( "Deleted", false )]
    [DataRow( "Deleted", true )]
    [DataRow( "Inactive", false )]
    [DataRow( "Expired", false )]
    [DataRow( "Missing", false )]
    [DataRow( "EmailLink", false )]
    [DataRow( "TargetProfileDisabled", false )]
    public void ResolveSessionForRequest_ImpersonationWithInvalidAdmin_SignsOutAndReturnsNull( string reason, bool isNested )
    {
        var (result, session, response) = ResolveImpersonationSession( ( admin, rockContext ) =>
        {
            switch ( reason )
            {
                case "LockedOut":
                    admin.UserLogin.IsLockedOut = true;
                    break;

                case "Unconfirmed":
                    admin.UserLogin.IsConfirmed = false;
                    break;

                case "Deleted":
                    admin.UserLogin = null;
                    admin.UserLoginId = null;
                    break;

                case "Inactive":
                    admin.IsActive = false;
                    break;

                case "Expired":
                    admin.ExpiresDateTime = RockDateTime.Now.AddMinutes( -1 );
                    break;

                case "Missing":
                    rockContext.Set<PersonSession>().Remove( admin );
                    break;

                case "EmailLink":
                    admin.CreationSource = PersonSessionCreationSource.UserToken;
                    break;

                case "TargetProfileDisabled":
                    SeedSecuritySettings();

                    // Tokens are disabled for the Extreme profile by default.
                    rockContext.Set<PersonSession>()
                        .Single( ps => ps.CreationSource == PersonSessionCreationSource.Impersonation )
                        .PersonAlias = new PersonAlias
                        {
                            Person = new Person { AccountProtectionProfile = Rock.Utility.Enums.AccountProtectionProfile.Extreme },
                        };
                    break;

                default:
                    throw new ArgumentOutOfRangeException( nameof( reason ) );
            }
        }, isNested );

        Assert.IsNull( result );
        Assert.IsFalse( session.IsActive, "The impersonation session must be marked inactive." );
        Assert.IsTrue( response.RemovedCookies.Any( c => c.Name == PersonSessionService.AuthCookieName ),
            "The auth cookie must be cleared." );
    }

    /// <summary>
    /// Resolves the cookie of an active impersonation session.
    /// </summary>
    /// <param name="configureAdmin">Changes the admin's own session before the cookie is resolved.</param>
    /// <param name="isNested">Whether the admin was already impersonating someone when the session started.</param>
    /// <returns>The resolved session, the impersonation session and the response.</returns>
    private static (PersonSession Result, PersonSession Session, TrackingResponseContext Response) ResolveImpersonationSession( Action<PersonSession, RockContext> configureAdmin, bool isNested )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // ResolveSessionForRequest reaches the security-settings (kill-switch)
        // check, which needs the Text FieldType available to persist settings.
        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );

        var admin = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 50,
            UserLogin = new UserLogin { Id = 50, UserName = "admin", PersonId = 10, IsConfirmed = true },
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( admin );

        var session = AddImpersonationSession( rockContext, 2, admin );

        if ( isNested )
        {
            session = AddImpersonationSession( rockContext, 3, session );
        }

        configureAdmin( admin, rockContext );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( service.GetCookieValue( session ), response );

        return (service.ResolveSessionForRequest( requestContext ), session, response);
    }

    /// <summary>
    /// Adds an active impersonation session that was started from another session.
    /// </summary>
    /// <param name="rockContext">The context to add the session to.</param>
    /// <param name="id">The identifier of the new session.</param>
    /// <param name="impersonatorSession">The session that started the impersonation.</param>
    /// <returns>The new session.</returns>
    private static PersonSession AddImpersonationSession( RockContext rockContext, int id, PersonSession impersonatorSession )
    {
        var session = new PersonSession
        {
            Id = id,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200 + id,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };
        session.SetAdditionalSettings( new PersonSessionAdminImpersonationSettings
        {
            ImpersonatorPersonSessionGuid = impersonatorSession.Guid,
            ImpersonatorInteractionSessionGuid = Guid.NewGuid(),
        } );
        rockContext.Set<PersonSession>().Add( session );

        return session;
    }

    /// <summary>
    /// A session that was started with a <see cref="UserLogin"/> but no longer
    /// has one belongs to a deleted login (the foreign key is
    /// <c>ON DELETE SET NULL</c>). It is signed out instead of resolving.
    /// </summary>
    /// <param name="creationSource">The creation source of the session.</param>
    [TestMethod]
    [DataRow( PersonSessionCreationSource.Unknown )]
    [DataRow( PersonSessionCreationSource.Component )]
    [DataRow( PersonSessionCreationSource.Legacy )]
    [DataRow( PersonSessionCreationSource.ApiKey )]
    public void ResolveSessionForRequest_DeletedUserLogin_SignsOutAndReturnsNull( PersonSessionCreationSource creationSource )
    {
        var (result, session, response) = ResolveSessionWithoutUserLogin( creationSource );

        Assert.IsNull( result );
        Assert.IsFalse( session.IsActive, "A deleted login's session must be marked inactive." );
        Assert.IsTrue( response.RemovedCookies.Any( c => c.Name == PersonSessionService.AuthCookieName ),
            "The auth cookie must be cleared for a deleted login." );
    }

    /// <summary>
    /// An email link session follows its token on every request. It never has a
    /// <see cref="UserLogin"/>, so a missing one does not matter.
    /// </summary>
    /// <param name="tokenState">The state of the token that started the session.</param>
    /// <param name="isAllowed">Whether the session should still resolve.</param>
    [TestMethod]
    [DataRow( "Valid", true )]
    [DataRow( "UsedUp", true )]
    [DataRow( "Expired", false )]
    [DataRow( "Deleted", false )]
    [DataRow( "ProfileDisabled", false )]
    public void ResolveSessionForRequest_UserTokenSession_FollowsItsToken( string tokenState, bool isAllowed )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );
        var tokenGuid = Guid.NewGuid();

        SeedSystemData( rockContext );
        SeedSecuritySettings();
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        if ( tokenState != "Deleted" )
        {
            SeedPersonToken(
                rockContext,
                personAliasId: 100,
                tokenId: 7,
                tokenGuid: tokenGuid,
                expireDateTime: RockDateTime.Now.AddMinutes( tokenState == "Expired" ? -1 : 60 ),
                usageLimit: 1,
                timesUsed: tokenState == "UsedUp" ? 1 : 0 );
        }

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            PersonAlias = rockContext.Set<PersonAlias>().Single( pa => pa.Id == 100 ),
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        session.SetAdditionalSettings( new PersonSessionUserTokenSettings { OriginatingPersonTokenGuid = tokenGuid } );
        rockContext.Set<PersonSession>().Add( session );

        if ( tokenState == "ProfileDisabled" )
        {
            // Tokens are disabled for the Extreme profile by default.
            session.PersonAlias.Person.AccountProtectionProfile = Rock.Utility.Enums.AccountProtectionProfile.Extreme;
        }

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( service.GetCookieValue( session ), response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.AreEqual( isAllowed, result != null );
        Assert.AreEqual( isAllowed, session.IsActive );
        Assert.AreEqual( !isAllowed, response.RemovedCookies.Any( c => c.Name == PersonSessionService.AuthCookieName ) );
    }

    /// <summary>
    /// Resolves the cookie of an active session that has no <see cref="UserLogin"/>.
    /// </summary>
    /// <param name="creationSource">The creation source of the session.</param>
    /// <returns>The resolved session, the seeded session and the response.</returns>
    private static (PersonSession Result, PersonSession Session, TrackingResponseContext Response) ResolveSessionWithoutUserLogin( PersonSessionCreationSource creationSource )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // ResolveSessionForRequest reaches the security-settings (kill-switch)
        // check, which needs the Text FieldType available to persist settings.
        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 200,
            UserLoginId = null,
            CreationSource = creationSource,
            IsActive = true,
            IsPersistent = false,
        };
        rockContext.Set<PersonSession>().Add( session );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( service.GetCookieValue( session ), response );

        return (service.ResolveSessionForRequest( requestContext ), session, response);
    }

    #endregion ResolveSessionForRequest — absent / undecodable / inactive

    #region ResolveSessionForRequest — happy path + reissue

    /// <summary>
    /// A young cookie (iat just stamped, well inside the half-life window)
    /// against a valid active session returns the session AND does NOT
    /// reissue the cookie on the response.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_YoungCookie_ReturnsSessionWithNoReissue()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // ResolveSessionForRequest will trigger an attempt to create an Attribute
        // of field type Text to save the security settings.
        rockContext.Set<FieldType>().Add( new FieldType
        {
            Id = 1,
            Guid = SystemGuid.FieldType.TEXT.AsGuid(),
        } );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 50,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( session );

        var cookieValue = service.GetCookieValue( session );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNotNull( result );
        Assert.AreEqual( session.Guid, result.Guid );
        Assert.IsEmpty( response.AddedCookies, "Young cookie should not trigger a reissue." );
        Assert.IsEmpty( response.RemovedCookies );
    }

    /// <summary>
    /// A cookie at or past the half-life (default 15 days for the 30-day
    /// PersonSessionService.AuthCookieTimeout) triggers a reissue: the response gets a
    /// fresh <c>Set-Cookie</c> with a new <c>iat</c>, the same <c>sid</c>,
    /// and a refreshed <c>Expires</c>. <see cref="PersonSession.IssuedDateTime"/>
    /// is left untouched.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_CookiePastHalfLife_TriggersReissueWithoutChangingIssuedDateTime()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // ResolveSessionForRequest will trigger an attempt to create an Attribute
        // of field type Text to save the security settings.
        rockContext.Set<FieldType>().Add( new FieldType
        {
            Id = 1,
            Guid = SystemGuid.FieldType.TEXT.AsGuid(),
        } );

        EnableChat();
        SeedPerson( rockContext, 42, 100 );
        rockContext.Set<Person>().Single().PrimaryAliasGuid = Guid.NewGuid();
        rockContext.Set<UserLogin>().Add( new UserLogin { Id = 50, UserName = "first", PersonId = 42, IsConfirmed = true } );
        var originalIssuedDateTime = RockDateTime.Now.AddDays( -20 );
        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 50,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
            IssuedDateTime = originalIssuedDateTime,
        };
        rockContext.Set<PersonSession>().Add( session );

        // Manually mint a cookie whose iat is past the half-life — the
        // half-life of PersonSessionService.AuthCookieTimeout.
        var stalePayload = new PersonSessionCookiePayload
        {
            Version = PersonSessionService.CookiePayloadVersion,
            SessionGuid = session.Guid,
            IssuedAt = RockDateTime.Now.Add( -TimeSpan.FromTicks( PersonSessionService.AuthCookieTimeout.Ticks * 3 / 4 ) ),
        };
        var stalePlaintext = JsonSerializer.Serialize( stalePayload );
        var staleCookieValue = Rock.Security.Encryption.EncryptStringForPurpose( stalePlaintext, PersonSessionService.AuthCookieEncryptionPurpose );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( new Dictionary<string, string>
        {
            [PersonSessionService.AuthCookieName] = staleCookieValue,
            [ChatSessionHelper.SignedInCookieName] = "existing"
        }, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNotNull( result );
        Assert.AreEqual( session.Guid, result.Guid );
        Assert.HasCount( 1, response.AddedCookies, "Stale cookie should trigger exactly one reissue." );
        Assert.IsEmpty( response.RemovedCookies );

        // Decode the reissued cookie and verify its iat advanced AND its sid
        // matches the original session.
        var reissued = response.AddedCookies[0];
        PersonSessionService.TryDecodeCookie( reissued.Value, out var reissuedDecoded, out _ );
        Assert.IsNotNull( reissuedDecoded );
        Assert.AreEqual( session.Guid, reissuedDecoded.SessionGuid, "Reissue must preserve the same sid." );
        Assert.IsTrue( reissuedDecoded.IssuedAt > stalePayload.IssuedAt, "Reissue must advance iat." );

        // PersonSession.IssuedDateTime must NOT have changed (kill-switch
        // correctness is preserved across reissue).
        Assert.AreEqual( originalIssuedDateTime, session.IssuedDateTime,
            "Reissue must not touch PersonSession.IssuedDateTime." );

        requestContext.SetPersonSession( result );
        var owner = rockContext.Set<Person>().Single().PrimaryAliasGuid.Value;
        RenderChat( requestContext, owner );
        Assert.AreEqual( $"{owner:D}.kept", requestContext.GetCookieValue( ChatSessionHelper.SignedInCookieName ) );
    }

    /// <summary>
    /// A cookie older than <see cref="PersonSessionService.AuthCookieTimeout"/>
    /// is rejected even though its session is still active: the request is
    /// anonymous, the cookie is expired and the session row is left alone.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_CookiePastTimeout_ReturnsNullAndExpiresCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IssuedDateTime = RockDateTime.Now.AddDays( -60 ),
        };
        rockContext.Set<PersonSession>().Add( session );

        var expiredPayload = new PersonSessionCookiePayload
        {
            Version = PersonSessionService.CookiePayloadVersion,
            SessionGuid = session.Guid,
            IssuedAt = RockDateTime.Now.Add( -PersonSessionService.AuthCookieTimeout ).AddMinutes( -1 ),
        };
        var expiredCookieValue = Rock.Security.Encryption.EncryptStringForPurpose( JsonSerializer.Serialize( expiredPayload ), PersonSessionService.AuthCookieEncryptionPurpose );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( expiredCookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNull( result );
        Assert.IsTrue( session.IsActive );
        Assert.HasCount( 0, response.AddedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// A cookie whose payload <c>v</c> is older than the current
    /// <see cref="PersonSessionService.CookiePayloadVersion"/> triggers a
    /// reissue regardless of <c>iat</c> age, migrating the payload forward.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_OlderPayloadVersion_TriggersReissue()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        // ResolveSessionForRequest will trigger an attempt to create an Attribute
        // of field type Text to save the security settings.
        rockContext.Set<FieldType>().Add( new FieldType
        {
            Id = 1,
            Guid = SystemGuid.FieldType.TEXT.AsGuid(),
        } );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 50,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( session );

        // Mint a cookie at version 0 (one less than the current version).
        // The iat is fresh so half-life is not what's triggering reissue.
        var oldVersionPayload = new PersonSessionCookiePayload
        {
            Version = PersonSessionService.CookiePayloadVersion - 1,
            SessionGuid = session.Guid,
            IssuedAt = RockDateTime.Now,
        };
        var oldVersionPlaintext = JsonSerializer.Serialize( oldVersionPayload );
        var oldVersionCookie = Rock.Security.Encryption.EncryptStringForPurpose( oldVersionPlaintext, PersonSessionService.AuthCookieEncryptionPurpose );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( oldVersionCookie, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNotNull( result );
        Assert.HasCount( 1, response.AddedCookies, "Older payload version should trigger reissue." );

        PersonSessionService.TryDecodeCookie( response.AddedCookies[0].Value, out var reissuedDecoded, out _ );

        Assert.AreEqual( PersonSessionService.CookiePayloadVersion, reissuedDecoded.Version,
            "Reissued cookie must use the current payload version." );
    }

    /// <summary>
    /// A non-persistent (session-cookie) <see cref="PersonSession"/> emits a
    /// cookie with no <c>Expires</c> attribute. The cookie dies with the
    /// browser, matching the legacy behavior.
    /// </summary>
    [TestMethod]
    public void SetAuthCookie_NonPersistentSession_HasNoExpiresAttribute()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = false,
        };

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue: null, response );

        service.SetAuthCookie( session, requestContext );

        Assert.HasCount( 1, response.AddedCookies );
        Assert.IsNull( response.AddedCookies[0].Expires,
            "A non-persistent session's cookie should have no Expires attribute." );
    }

    /// <summary>
    /// A persistent <see cref="PersonSession"/> emits a cookie with an
    /// <c>Expires</c> attribute capped by the MIN-formula:
    /// <c>MIN(session.ExpiresDateTime ?? MaxValue, Now + AuthCookieTimeout)</c>.
    /// When <see cref="PersonSession.ExpiresDateTime"/> is null, the cap is
    /// just <c>Now + AuthCookieTimeout</c>.
    /// </summary>
    [TestMethod]
    public void SetAuthCookie_PersistentSession_HasExpiresFromMinFormula()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
            ExpiresDateTime = null, // no session-level expiry, so the cap = Now + Timeout
        };

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue: null, response );

        var before = RockDateTime.Now;
        service.SetAuthCookie( session, requestContext );
        var after = RockDateTime.Now;

        Assert.HasCount( 1, response.AddedCookies );
        var expires = response.AddedCookies[0].Expires;
        Assert.IsNotNull( expires );

        var expectedLow = before.Add( PersonSessionService.AuthCookieTimeout );
        var expectedHigh = after.Add( PersonSessionService.AuthCookieTimeout );
        Assert.IsTrue( expires.Value >= expectedLow && expires.Value <= expectedHigh,
            $"Expires {expires.Value:o} should be in window [{expectedLow:o}, {expectedHigh:o}]." );
    }

    /// <summary>
    /// A host-only session (no shared domain resolved) writes only the auth
    /// cookie and NO <c>.ROCK_DOMAIN</c> breadcrumb. The breadcrumb's absence
    /// is the signal that tells sign-out to clear the cookie host-only, so it
    /// is important that host-only issuance never emits one.
    /// </summary>
    [TestMethod]
    public void SetAuthCookie_HostOnlySession_WritesNoDomainBreadcrumb()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };

        var response = new TrackingResponseContext();

        // BuildRequestContext mocks RequestUri as null, so GetCookieDomain
        // resolves to host-only (no breadcrumb expected).
        var requestContext = BuildRequestContext( cookieValue: null, response );

        service.SetAuthCookie( session, requestContext );

        Assert.HasCount( 1, response.AddedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.AddedCookies[0].Name );
        Assert.IsFalse(
            response.AddedCookies.Any( c => c.Name == PersonSessionService.AuthCookieDomainName ),
            "A host-only session must not emit a domain breadcrumb cookie." );
    }

    /// <summary>
    /// When the auth cookie is issued for a shared domain (the request host
    /// matches a <c>DOMAINS_SHARING_LOGINS</c> entry), the auth cookie is scoped
    /// to that domain AND a <c>.ROCK_DOMAIN</c> breadcrumb is written recording
    /// the same domain, scoped to it, sharing the auth cookie's expiration. This
    /// is the end-to-end issuance path that sign-out relies on to delete the
    /// cookie at its exact scope.
    /// </summary>
    [TestMethod]
    public void SetAuthCookie_SharedDomain_WritesDomainBreadcrumbAndScopesAuthCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // Seed the DOMAINS_SHARING_LOGINS defined type with "xyz.org" so
        // GetCookieDomain resolves a real shared domain for an admin.xyz.org
        // request (the cache reads through the same mocked database).
        SeedSharedLoginDomain( rockContext, definedTypeId: 5000, definedValueId: 5001, domain: "xyz.org" );

        var service = new PersonSessionService( rockContext );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( cookieValue: null, response, host: "admin.xyz.org" );

        service.SetAuthCookie( session, requestContext );

        // The auth cookie is scoped to the shared domain (leading dot, per the
        // GetCookieDomain rule).
        var authCookie = response.AddedCookies.Single( c => c.Name == PersonSessionService.AuthCookieName );
        Assert.AreEqual( ".xyz.org", authCookie.Domain, "The auth cookie should be scoped to the shared domain." );

        // ...and the breadcrumb companion records that exact domain.
        var breadcrumb = response.AddedCookies.Single( c => c.Name == PersonSessionService.AuthCookieDomainName );
        Assert.AreEqual( ".xyz.org", breadcrumb.Value, "The breadcrumb value records the issued domain." );
        Assert.AreEqual( ".xyz.org", breadcrumb.Domain, "The breadcrumb must be scoped to the same domain it records." );
        Assert.AreEqual( authCookie.Expires, breadcrumb.Expires, "The breadcrumb shares the auth cookie's expiration." );
    }

    #endregion ResolveSessionForRequest — happy path + reissue

    #region ResolveSessionForRequest — best-effort reissue

    /// <summary>
    /// Reissue is best-effort: when the cookie write fails - simulated here by a
    /// response context whose <c>AddCookie</c> throws (e.g. a late identity read
    /// after the response has started, or an OWIN response that cannot take a
    /// <c>Set-Cookie</c>) - <c>ResolveSessionForRequest</c> must still return the
    /// resolved session rather than discarding it.
    /// </summary>
    [TestMethod]
    public void ResolveSessionForRequest_ReissueWriteFailure_StillReturnsSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var service = new PersonSessionService( rockContext );

        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 50,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( session );

        // A cookie past the half-life forces a reissue attempt, which will throw.
        var stalePayload = new PersonSessionCookiePayload
        {
            Version = PersonSessionService.CookiePayloadVersion,
            SessionGuid = session.Guid,
            IssuedAt = RockDateTime.Now.Add( -TimeSpan.FromTicks( PersonSessionService.AuthCookieTimeout.Ticks * 3 / 4 ) ),
        };
        var staleCookieValue = Rock.Security.Encryption.EncryptStringForPurpose( JsonSerializer.Serialize( stalePayload ), PersonSessionService.AuthCookieEncryptionPurpose );

        var response = new ThrowOnAddCookieResponseContext();
        var requestContext = BuildRequestContext( staleCookieValue, response );

        var result = service.ResolveSessionForRequest( requestContext );

        Assert.IsNotNull( result, "A failed reissue write must not discard the resolved session." );
        Assert.AreEqual( session.Guid, result.Guid );
    }

    /// <summary>
    /// An <see cref="IRockResponseContext"/> whose <c>AddCookie</c> throws, used to
    /// exercise the best-effort reissue path.
    /// </summary>
    private sealed class ThrowOnAddCookieResponseContext : IRockResponseContext
    {
        public void AddCookie( BrowserCookie cookie ) => throw new InvalidOperationException( "Simulated cookie-write failure (response already started)." );

        public void RemoveCookie( BrowserCookie cookie )
        {
        }

        public void AddBreadCrumb( Rock.Web.IBreadCrumb breadcrumb )
        {
        }

        public void AddHtmlElement( string id, string name, string content, Dictionary<string, string> attributes, Rock.Enums.Net.ResponseElementLocation location )
        {
        }

        public void RedirectToUrl( string url, bool permanent = false )
        {
        }

        public void SetHttpHeader( string name, string value )
        {
        }

        public void SetPageTitle( string title )
        {
        }

        public void SetBrowserTitle( string title )
        {
        }
    }

    #endregion ResolveSessionForRequest — best-effort reissue

    #region ProcessImpersonationToken matrix

    /// <summary>
    /// Matrix row 1: anonymous request with a valid token creates a new
    /// <see cref="PersonSessionCreationSource.UserToken"/> session for the
    /// token's target person and asks the caller to redirect.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_Anonymous_ValidToken_CreatesUserTokenSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var rckipid = SeedPersonToken( rockContext, personAliasId: 100, tokenId: 7 );

        var requestContext = new RockRequestContext();
        var service = new PersonSessionService( rockContext );

        var result = service.ProcessImpersonationToken( rckipid, requestContext );

        Assert.IsNotNull( result );
        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNotNull( result.Session );
        Assert.AreEqual( PersonSessionCreationSource.UserToken, result.Session.CreationSource );
        Assert.AreEqual( 100, result.Session.PersonAliasId );
    }

    /// <summary>
    /// Matrix row 2: anonymous request with an invalid token leaves the
    /// caller anonymous and asks for redirect-required (so the rckipid still
    /// comes out of the URL).
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_Anonymous_InvalidToken_NoSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // Encrypt a random token string that has no matching PersonToken row.
        var rckipid = Encryption.EncryptString( "no-matching-token" );

        var requestContext = new RockRequestContext();
        var service = new PersonSessionService( rockContext );

        var result = service.ProcessImpersonationToken( rckipid, requestContext );

        Assert.IsNotNull( result );
        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNull( result.Session );
    }

    /// <summary>
    /// Matrix row 3: current session is <see cref="PersonSessionCreationSource.UserToken"/>
    /// for X and the incoming token matches the source token of that session.
    /// No new session row is created, <c>TimesUsed</c> is NOT incremented,
    /// and the caller is asked to redirect to a clean URL.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_UserTokenForSamePerson_SameToken_NoChange()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var tokenGuid = Guid.NewGuid();
        var rckipid = SeedPersonToken( rockContext, personAliasId: 100, tokenId: 7, tokenGuid: tokenGuid );
        var personToken = rockContext.Set<PersonToken>().Single( pt => pt.Id == 7 );
        var initialTimesUsed = personToken.TimesUsed;

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        currentSession.SetAdditionalSettings( new PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = tokenGuid,
        } );
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.ProcessImpersonationToken( rckipid, requestContext );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNotNull( result.Session );
        Assert.AreEqual( currentSession.Guid, result.Session.Guid );
        Assert.AreEqual( initialTimesUsed, personToken.TimesUsed, "TimesUsed must not increment when the incoming token matches the current session's source token." );
    }

    /// <summary>
    /// Matrix row 4: current session is <see cref="PersonSessionCreationSource.UserToken"/>
    /// for X but the incoming token is for Y. The current session is marked
    /// inactive and a new <see cref="PersonSessionCreationSource.UserToken"/>
    /// session is created for Y.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_UserTokenForDifferentPerson_MarksInactiveAndCreatesNew()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );
        SeedPerson( rockContext, personId: 51, personAliasId: 200 );

        var rckipidForY = SeedPersonToken( rockContext, personAliasId: 200, tokenId: 7 );

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        currentSession.SetAdditionalSettings( new PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = Guid.NewGuid(),
        } );
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.ProcessImpersonationToken( rckipidForY, requestContext );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNotNull( result.Session );
        Assert.AreEqual( PersonSessionCreationSource.UserToken, result.Session.CreationSource );
        Assert.AreEqual( 200, result.Session.PersonAliasId );
        Assert.IsFalse( currentSession.IsActive, "The prior UserToken session must be marked inactive when the token targets a different person." );
    }

    /// <summary>
    /// Matrix rows 5, 6, 7: an active <see cref="PersonSessionCreationSource.Impersonation"/>
    /// session is abandoned (marked inactive) regardless of whether the
    /// incoming token targets the admin, the impersonated person, or a
    /// third person.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_FromImpersonationSession_AbandonsImpersonation()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );
        SeedPerson( rockContext, personId: 52, personAliasId: 300 );

        var rckipidForThird = SeedPersonToken( rockContext, personAliasId: 300, tokenId: 7 );

        var impersonationSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Impersonation,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( impersonationSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( impersonationSession );

        var service = new PersonSessionService( rockContext );
        var result = service.ProcessImpersonationToken( rckipidForThird, requestContext );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNotNull( result.Session );
        Assert.AreEqual( PersonSessionCreationSource.UserToken, result.Session.CreationSource );
        Assert.AreEqual( 300, result.Session.PersonAliasId );
        Assert.IsFalse( impersonationSession.IsActive, "Impersonation must be abandoned (session marked inactive) when an rckipid arrives." );
    }

    /// <summary>
    /// Matrix row 8: current session is <see cref="PersonSessionCreationSource.Component"/>
    /// for X and the incoming token targets the same person. The session is
    /// unchanged, but <c>TimesUsed</c> still increments per the strict
    /// literal spec wording (the Component session references no token, so
    /// the incoming token "differs from the token referenced by the current
    /// session").
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_ComponentForSamePerson_NoSessionChange_TimesUsedIncrements()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var rckipid = SeedPersonToken( rockContext, personAliasId: 100, tokenId: 7 );
        var personToken = rockContext.Set<PersonToken>().Single( pt => pt.Id == 7 );
        var initialTimesUsed = personToken.TimesUsed;

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.ProcessImpersonationToken( rckipid, requestContext );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.AreEqual( currentSession.Guid, result.Session.Guid );
        Assert.IsTrue( currentSession.IsActive, "Component session for the same person must remain active." );
        Assert.AreEqual( initialTimesUsed + 1, personToken.TimesUsed, "TimesUsed must increment when the current session references no token." );
    }

    /// <summary>
    /// Matrix row 9: current session is <see cref="PersonSessionCreationSource.Component"/>
    /// for X but the incoming token targets Y. The Component session is
    /// marked inactive and a new <see cref="PersonSessionCreationSource.UserToken"/>
    /// session is created for Y.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_ComponentForDifferentPerson_MarksInactiveAndCreatesNew()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );
        SeedPerson( rockContext, personId: 51, personAliasId: 200 );

        var rckipidForY = SeedPersonToken( rockContext, personAliasId: 200, tokenId: 7 );

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.ProcessImpersonationToken( rckipidForY, requestContext );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNotNull( result.Session );
        Assert.AreEqual( PersonSessionCreationSource.UserToken, result.Session.CreationSource );
        Assert.AreEqual( 200, result.Session.PersonAliasId );
        Assert.IsFalse( currentSession.IsActive );
    }

    /// <summary>
    /// Matrix row 10: an expired token marks any current session inactive
    /// (regardless of CreationSource) and leaves the caller anonymous.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_ExpiredToken_MarksCurrentInactive_NoNewSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var rckipid = SeedPersonToken(
            rockContext,
            personAliasId: 100,
            tokenId: 7,
            expireDateTime: RockDateTime.Now.AddMinutes( -5 ) );

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.ProcessImpersonationToken( rckipid, requestContext );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNull( result.Session );
        Assert.IsFalse( currentSession.IsActive, "Expired token must mark the current session inactive." );
    }

    /// <summary>
    /// A token that has been used up to (or beyond) its <c>UsageLimit</c> is
    /// rejected by <c>ProcessImpersonationToken</c> the same way an expired
    /// token is. <c>TimesUsed &gt;= UsageLimit</c> is the rejection
    /// threshold, not <c>&gt;</c>: a <c>UsageLimit=1</c> token with
    /// <c>TimesUsed=1</c> is exhausted, not still usable for one more click.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_OverUsageLimitToken_MarksCurrentInactive_NoNewSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var rckipid = SeedPersonToken(
            rockContext,
            personAliasId: 100,
            tokenId: 7,
            usageLimit: 1,
            timesUsed: 1 );

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.ProcessImpersonationToken( rckipid, requestContext );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNull( result.Session );
        Assert.IsFalse( currentSession.IsActive );
    }

    /// <summary>
    /// Re-clicking a single-use email link while still signed in through it
    /// keeps the session. The token has <c>TimesUsed = UsageLimit = 1</c> from
    /// the click that started the session, but the same-token rule runs before
    /// the usage-limit check, so the session stays active and the token is not
    /// counted again. The link works until the person signs out.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_ExhaustedToken_SameTokenSession_KeepsSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var tokenGuid = Guid.NewGuid();
        var rckipid = SeedPersonToken( rockContext, personAliasId: 100, tokenId: 7, usageLimit: 1, timesUsed: 1, tokenGuid: tokenGuid );
        var personToken = rockContext.Set<PersonToken>().Single( pt => pt.Id == 7 );

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        currentSession.SetAdditionalSettings( new PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = tokenGuid,
        } );
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.ProcessImpersonationToken( rckipid, requestContext );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.AreSame( currentSession, result.Session );
        Assert.IsTrue( currentSession.IsActive, "Re-clicking the same single-use link must not end the session." );
        Assert.AreEqual( 1, personToken.TimesUsed, "The re-click must not count as another use." );
    }

    /// <summary>
    /// A page-scoped token presented on a different page during the rckipid
    /// arrival flow is treated as invalid (matrix rule 1): current session
    /// marked inactive, no new session, redirect required.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_PageScopedToken_OnWrongPage_TreatedAsInvalid()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var rckipid = SeedPersonToken(
            rockContext,
            personAliasId: 100,
            tokenId: 7,
            pageId: 42 );

        var requestContext = new RockRequestContext();
        var service = new PersonSessionService( rockContext );

        // Token is scoped to page 42; request targets page 99.
        var result = service.ProcessImpersonationToken( rckipid, requestContext, currentPageId: 99 );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNull( result.Session );
    }

    /// <summary>
    /// A page-scoped token presented to a non-page context (such as an API
    /// endpoint, where <c>currentPageId</c> is null) is treated as invalid.
    /// The scope's intent is to confine the token to a specific page;
    /// "no page at all" must fail the check rather than bypass it.
    /// </summary>
    [TestMethod]
    public void ProcessImpersonationToken_PageScopedToken_OnNonPageContext_TreatedAsInvalid()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var rckipid = SeedPersonToken(
            rockContext,
            personAliasId: 100,
            tokenId: 7,
            pageId: 42 );

        var requestContext = new RockRequestContext();
        var service = new PersonSessionService( rockContext );

        // Token is scoped to page 42; caller passes no page (API request).
        var result = service.ProcessImpersonationToken( rckipid, requestContext, currentPageId: null );

        Assert.IsTrue( result.IsRedirectRequired );
        Assert.IsNull( result.Session );
    }

    #endregion ProcessImpersonationToken matrix

    #region RevalidateUserTokenSession

    /// <summary>
    /// A non-UserToken current session is a no-op for the per-request
    /// re-validation hook: there is no source token to check.
    /// </summary>
    [TestMethod]
    public void RevalidateUserTokenSession_ComponentSession_ReturnsOk()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.RevalidateUserTokenSession( requestContext, currentPageId: null );

        Assert.AreEqual( UserTokenRevalidationResult.Ok, result );
    }

    /// <summary>
    /// The per-request hook marks the session inactive when the source
    /// <c>PersonToken</c> row has been deleted between requests
    /// (revocation), and signals <c>SessionRevoked</c> to the caller.
    /// </summary>
    [TestMethod]
    public void RevalidateUserTokenSession_TokenDeleted_MarksInactiveAndReturnsRevoked()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // No PersonToken row in the database; the session's
        // OriginatingPersonTokenGuid refers to a nonexistent token.
        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        currentSession.SetAdditionalSettings( new PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = Guid.NewGuid(),
        } );
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.RevalidateUserTokenSession( requestContext, currentPageId: null );

        Assert.AreEqual( UserTokenRevalidationResult.SessionRevoked, result );
        Assert.IsFalse( currentSession.IsActive );
        Assert.IsNull( requestContext.PersonSession, "A revoked session should be cleared from the request so the rest of it runs anonymously." );
        Assert.IsNull( requestContext.CurrentPerson );
    }

    /// <summary>
    /// The per-request hook returns <c>PageScopeMiss</c> and ends the
    /// session when the source token is page-scoped and the current request
    /// targets a different page, so the requested page loads anonymously.
    /// </summary>
    [TestMethod]
    public void RevalidateUserTokenSession_PageScopeMismatch_ReturnsPageScopeMiss_AndEndsSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var tokenGuid = Guid.NewGuid();
        SeedPersonToken( rockContext, personAliasId: 100, tokenId: 7, tokenGuid: tokenGuid, pageId: 42 );

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        currentSession.SetAdditionalSettings( new PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = tokenGuid,
        } );
        rockContext.Set<PersonSession>().Add( currentSession );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( response );
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.RevalidateUserTokenSession( requestContext, currentPageId: 99 );

        Assert.AreEqual( UserTokenRevalidationResult.PageScopeMiss, result );
        Assert.IsFalse( currentSession.IsActive );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
        Assert.IsNull( requestContext.PersonSession, "An out-of-scope session should be cleared from the request so a block action runs anonymously." );
        Assert.IsNull( requestContext.CurrentPerson );
    }

    /// <summary>
    /// A page-scoped UserToken session re-validated with no current page
    /// (such as an API call made from JavaScript or an Obsidian block on
    /// the in-scope page) returns <c>Ok</c>. The page-scope check is for
    /// navigation between pages, not for API calls a legitimate in-scope
    /// page makes to render itself.
    /// </summary>
    [TestMethod]
    public void RevalidateUserTokenSession_PageScopedToken_NoCurrentPage_ReturnsOk()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var tokenGuid = Guid.NewGuid();
        SeedPersonToken( rockContext, personAliasId: 100, tokenId: 7, tokenGuid: tokenGuid, pageId: 42 );

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        currentSession.SetAdditionalSettings( new PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = tokenGuid,
        } );
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.RevalidateUserTokenSession( requestContext, currentPageId: null );

        Assert.AreEqual( UserTokenRevalidationResult.Ok, result );
        Assert.IsTrue( currentSession.IsActive );
    }

    /// <summary>
    /// The per-request hook marks the session inactive and signals
    /// <c>SessionRevoked</c> when the source token's <c>ExpireDateTime</c>
    /// has passed since the session was issued.
    /// </summary>
    [TestMethod]
    public void RevalidateUserTokenSession_TokenExpired_MarksInactiveAndReturnsRevoked()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedPerson( rockContext, personId: 50, personAliasId: 100 );

        var tokenGuid = Guid.NewGuid();
        SeedPersonToken(
            rockContext,
            personAliasId: 100,
            tokenId: 7,
            tokenGuid: tokenGuid,
            expireDateTime: RockDateTime.Now.AddMinutes( -5 ) );

        var currentSession = new PersonSession
        {
            Id = 30,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.UserToken,
            IsActive = true,
        };
        currentSession.SetAdditionalSettings( new PersonSessionUserTokenSettings
        {
            OriginatingPersonTokenGuid = tokenGuid,
        } );
        rockContext.Set<PersonSession>().Add( currentSession );

        var requestContext = new RockRequestContext();
        requestContext.SetPersonSession( currentSession );

        var service = new PersonSessionService( rockContext );
        var result = service.RevalidateUserTokenSession( requestContext, currentPageId: null );

        Assert.AreEqual( UserTokenRevalidationResult.SessionRevoked, result );
        Assert.IsFalse( currentSession.IsActive );
    }

    #endregion RevalidateUserTokenSession

    #region SignOut

    private static void RenderChat( RockRequestContext request, Guid? owner )
    {
        ChatSessionHelper.SetBrowserMark( request, request.PersonSession, owner, TimeSpan.FromDays( 30 ) );
    }

    [TestMethod]
    public void SetAuthCookie_ChatMustNotResolveAndReissueAnUnreadOldCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var context = scope.App.CreateRockContext();
        SeedPerson( context, 42, 100 );
        var response = new TrackingResponseContext();
        var request = BuildRequestContext( new Dictionary<string, string> { [ChatSessionHelper.PushCookieName] = "device" }, response );
        request.SetPersonSessionFactory( () =>
        {
            response.AddCookie( new BrowserCookie { Name = PersonSessionService.AuthCookieName, Value = "old" } );
            return null;
        } );
        var service = new PersonSessionService( context ) { StartPushUnregister = ( id, token ) => { } };
        var login = new PersonSession
        {
            Guid = Guid.NewGuid(), PersonAliasId = 100, UserLoginId = 50, CreationSource = PersonSessionCreationSource.Component,
            UserLogin = new UserLogin { Id = 50, UserName = "new", PersonId = 42, IsConfirmed = true }
        };
        service.SetAuthCookie( login, request );
        var written = response.AddedCookies.Single( c => c.Name == PersonSessionService.AuthCookieName );
        Assert.IsTrue( PersonSessionService.TryDecodeCookie( written.Value, out var payload, out _ ) );
        Assert.AreEqual( login.Guid, payload.SessionGuid );
    }

#if NETFRAMEWORK
    [TestMethod]
    public void ChatPage_WebFormsCannotCacheASetCookieResponse()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var http = new System.Web.HttpContext( new System.Web.HttpRequest( "", "https://chat.example.org/", "" ),
            new System.Web.HttpResponse( System.IO.TextWriter.Null ) );
        var request = BuildRequestContext( ( string ) null, new HttpContextRockResponseContext( http ) );
        request.SetPersonSession( new PersonSession { UserLoginId = 7, CreationSource = PersonSessionCreationSource.Component, IsPersistent = true } );
        var owner = Guid.NewGuid();
        RenderChat( request, owner );
        Assert.IsTrue( http.Response.Cache.GetNoStore() );
        Assert.AreEqual( $"{owner:D}.kept", http.Response.Cookies[ChatSessionHelper.SignedInCookieName].Value );
    }
#endif

    [TestMethod]
    [DataRow( "already signed in", true )]
    [DataRow( "old mark", true )]
    [DataRow( "sister site", false )]
    [DataRow( "another person", true )]
    [DataRow( "second tab", true )]
    [DataRow( "refused", false )]
    public void ChatPage_UsesTheLiveSessionAndForbidsReplay( string path, bool remembered )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var owner = Guid.NewGuid();
        var previous = path == "another person" ? Guid.NewGuid() : owner;
        var cookies = new Dictionary<string, string>();
        if ( path != "already signed in" )
        {
            cookies[ChatSessionHelper.SignedInCookieName] = path == "old mark" ? "1" : $"{previous:D}.kept";
        }

        var response = new Mock<IRockResponseContext>();
        var request = BuildRequestContext( cookies, response.Object, "chat.example.org" );
        request.SetPersonSession( new PersonSession
        {
            CreationSource = PersonSessionCreationSource.Component,
            UserLoginId = 7, IsActive = true, IsPersistent = remembered
        } );
        RenderChat( request, path == "refused" ? null : ( Guid? ) owner );

        var expected = path == "refused" ? null : $"{owner:D}." + ( remembered ? "kept" : "session" );
        Assert.AreEqual( expected, request.GetCookieValue( ChatSessionHelper.SignedInCookieName ) );
        response.Verify( r => r.SetHttpHeader( "Cache-Control", "no-store" ), Times.Once );
        response.Verify( r => r.AddCookie( It.Is<BrowserCookie>( c => c.Name == ChatSessionHelper.SignedInCookieName && c.Expires.HasValue == remembered ) ),
            path == "second tab" || path == "refused" ? Times.Never() : Times.Once() );
    }

    private static void EnableChat()
    {
        Rock.Web.SystemSettings.SetValue( SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION,
            new { TenantId = Guid.NewGuid() }.ToJson() );
        Assert.IsTrue( Rock.Web.SystemSettings.GetValue( SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION ).IsNotNullOrWhiteSpace() );
    }

    /// <summary>
    /// An existing chat mark must change immediately. A new browser waits
    /// for chat to render, even if it already has a Rock login.
    /// </summary>
    [TestMethod]
    [DataRow( "after sign-out", false )]
    [DataRow( "settings evicted", true )]
    [DataRow( "no chat", true )]
    [DataRow( "direct cookie", false )]
    [DataRow( "same request logout", true )]
    [DataRow( "lapsed", true )]
    [DataRow( "external", true )]
    [DataRow( "two-factor", false )]
    [DataRow( "passwordless", true )]
    [DataRow( "restore", true )]
    [DataRow( "locked", true )]
    public void CompletedLogin_StatesOwnerAndLifetimeWithoutPriorSession( string path, bool persistent )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var context = scope.App.CreateRockContext();
        SeedSystemData( context );
        if ( path != "no chat" )
        {
            EnableChat();
        }
        if ( path == "settings evicted" || path == "no chat" )
        {
            Rock.Web.SystemSettings.Remove();
        }
        SeedPerson( context, 42, 100 );
        var person = context.Set<Person>().Single();
        person.PrimaryAliasGuid = Guid.NewGuid();
        context.Set<UserLogin>().Add( new UserLogin { Id = 50, UserName = "first", PersonId = 42, Person = person, IsConfirmed = true, IsLockedOut = path == "locked" } );
        var cookies = new Dictionary<string, string>();
        if ( path == "lapsed" || path == "locked" )
        {
            cookies[ChatSessionHelper.SignedInCookieName] = $"{person.PrimaryAliasGuid:D}.session";
        }

        var response = new TrackingResponseContext();
        var request = BuildRequestContext( cookies, response );
        var service = new PersonSessionService( context ) { ChatCookieTimeout = TimeSpan.FromDays( 30 ) };
        if ( path == "restore" )
        {
            var (admin, first, _, _) = SeedImpersonationChain( context );
            admin.IsPersistent = true;
            request.SetPersonSession( first );
            service.EndImpersonationAndRestore( first, request );
        }
        else
        {
            var session = service.StartComponentSession( request, 100, 50, 1, persistent,
                path == "two-factor" ? RockDateTime.Now : ( DateTime? ) null );
            if ( path == "passwordless" )
            {
                session.ExpiresDateTime = RockDateTime.Now.AddHours( 2 );
            }
            if ( path == "direct cookie" )
            {
                service.Add( session );
                context.SaveChanges();
                service.SetAuthCookie( session, request );
                request.SetPersonSession( session );
            }
            else
            {
                service.SignInWithSession( session, request );
            }
        }

        if ( path != "no chat" && path != "lapsed" && path != "locked" )
        {
            Assert.IsFalse( response.AddedCookies.Any( c => c.Name == ChatSessionHelper.SignedInCookieName ), "A browser without chat state waits for the chat page." );
            RenderChat( request, person.PrimaryAliasGuid );
        }
        var mark = response.AddedCookies.SingleOrDefault( c => c.Name == ChatSessionHelper.SignedInCookieName );
        if ( path == "no chat" )
        {
            Assert.AreEqual( PersonSessionService.AuthCookieName, response.AddedCookies.Single().Name );
            Assert.IsEmpty( response.RemovedCookies );
            Assert.IsFalse( Rock.Web.SystemSettings.TryGetCachedValue( SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION, out _ ) );
            return;
        }
        if ( path == "locked" )
        {
            Assert.IsNull( mark );
            Assert.AreEqual( ChatSessionHelper.SignedInCookieName, response.RemovedCookies.Single().Name );
            return;
        }

        Assert.IsNotNull( mark );
        var keep = persistent && path != "passwordless";
        Assert.AreEqual( $"{person.PrimaryAliasGuid:D}." + ( keep ? "kept" : "session" ), mark.Value );
        Assert.AreEqual( keep, mark.Expires.HasValue );
        Assert.AreEqual( "/", mark.Path );
        Assert.IsFalse( mark.HttpOnly );
        Assert.IsNull( mark.Domain );
        Assert.AreEqual( Rock.Enums.Net.CookieSameSiteMode.Lax, mark.SameSite );
        if ( path == "same request logout" )
        {
            service.SignOut( request );
            Assert.AreEqual( 1, response.RemovedCookies.Count( c => c.Name == ChatSessionHelper.SignedInCookieName ) );
        }
    }

    /// <summary>
    /// The login block updates the tracked row before handing it back.
    /// The new cookie replaces the old one even though both name that row.
    /// </summary>
    [TestMethod]
    [DataRow( true, false, false, true )]
    [DataRow( true, false, false, false )]
    [DataRow( false, false, false, false )]
    [DataRow( true, true, true, true )]
    [DataRow( true, true, false, true )]
    [DataRow( false, true, false, false )]
    public void SignInWithSession_ReusedSessionKeepsDraftsAndLimitsPushToRememberedLogins( bool wasPersistent, bool persistent, bool shortLogin, bool hasPush )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedSystemData( rockContext );
        EnableChat();
        SeedSecuritySettings();
        SeedPerson( rockContext, personId: 42, personAliasId: 100 );
        var (session, _, _, _) = SeedImpersonationChain( rockContext );
        var owner = Guid.NewGuid();
        rockContext.Set<Person>().Single().PrimaryAliasGuid = owner;
        session.UserLogin = new UserLogin { Id = 50, UserName = "first", PersonId = 42, IsConfirmed = true };
        session.IsPersistent = wasPersistent;
        session.IssuedDateTime = RockDateTime.Now.AddDays( -3 );
        var started = new List<(int PersonId, string Token)>();
        var service = new PersonSessionService( rockContext )
        {
            ChatCookieTimeout = TimeSpan.FromDays( 30 ),
            StartPushUnregister = ( id, token ) => started.Add( (id, token) )
        };
        var cookies = new Dictionary<string, string>
        {
            [PersonSessionService.AuthCookieName] = service.GetCookieValue( session ),
            [ChatSessionHelper.SignedInCookieName] = wasPersistent ? "1" : "session"
        };
        if ( hasPush )
        {
            cookies[ChatSessionHelper.PushCookieName] = "fcm%3Adevice";
        }

        var response = new TrackingResponseContext();
        var request = BuildRequestContext( cookies, response );
        request.SetPersonSession( service.ResolveSessionForRequest( request ) );
        Assert.AreEqual( session.Guid, request.PersonSession.Guid );
        session.IsPersistent = persistent;
        session.LastStepUpAuthenticationDateTime = RockDateTime.Now;
        session.ExpiresDateTime = shortLogin ? RockDateTime.Now.AddHours( 2 ) : ( DateTime? ) null;
        service.SignInWithSession( session, request );

        // A fresh browser session sends only a cookie with a future expiry.
        var auth = response.AddedCookies.Single( c => c.Name == PersonSessionService.AuthCookieName );
        Assert.AreEqual( persistent, auth.Expires.HasValue );
        var reopened = BuildRequestContext( auth.Expires > RockDateTime.Now ? auth.Value : null, new TrackingResponseContext() );
        Assert.AreEqual( persistent ? session.Guid : ( Guid? ) null, service.ResolveSessionForRequest( reopened )?.Guid );
        Assert.IsTrue( session.IsActive );
        var keep = persistent && !shortLogin;
        Assert.AreEqual( keep || !hasPush ? 0 : 1, started.Count );
        if ( !keep && hasPush )
        {
            Assert.AreEqual( (42, "fcm:device"), started.Single() );
        }

        Assert.IsFalse( response.RemovedCookies.Any( c => c.Name == ChatSessionHelper.SignedInCookieName ) );
        var mark = response.AddedCookies.Single( c => c.Name == ChatSessionHelper.SignedInCookieName );
        Assert.AreEqual( $"{owner:D}." + ( keep ? "kept" : "session" ), mark.Value );
        Assert.AreEqual( "/", mark.Path );
        Assert.IsFalse( mark.HttpOnly );
        Assert.AreEqual( keep, mark.Expires.HasValue );
        var afterClose = BuildRequestContext( response.AddedCookies.Where( c => c.Expires > RockDateTime.Now )
            .ToDictionary( c => c.Name, c => c.Value ), new TrackingResponseContext() );
        Assert.AreEqual( keep, afterClose.GetCookieValue( ChatSessionHelper.SignedInCookieName ) != null );

        Assert.AreEqual( !keep && hasPush, response.RemovedCookies.Any( c => c.Name == ChatSessionHelper.PushCookieName ) );
        Assert.AreEqual( !keep, response.AddedCookies.Any( c => c.Name == "rock_chat_dismiss" ) );
    }

    /// <summary>
    /// Replacing a remembered sign-in with another one for the same person
    /// must preserve drafts and notifications, even across different aliases.
    /// </summary>
    [TestMethod]
    [DataRow( 42, true, true )]
    [DataRow( 42, true, false )]
    [DataRow( 42, false, true )]
    [DataRow( 42, false, false )]
    [DataRow( 43, true, true )]
    [DataRow( 43, false, true )]
    [DataRow( 43, false, false )]
    public void SignInWithSession_ReplacesLegacySessionKeepingDraftsForSamePersonAndPushOnlyWhenRemembered( int newPersonId, bool remember, bool hasPush )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedSystemData( rockContext );
        EnableChat();
        SeedPerson( rockContext, personId: 42, personAliasId: 100 );
        SeedPerson( rockContext, personId: 43, personAliasId: 200 );
        var person = rockContext.Set<Person>().Single( p => p.Id == newPersonId );
        person.PrimaryAliasGuid = Guid.NewGuid();
        rockContext.Set<PersonAlias>().Add( new PersonAlias { Id = 300, PersonId = person.Id, Person = person } );
        rockContext.Set<UserLogin>().Add( new UserLogin { Id = 51, UserName = "next", PersonId = person.Id, Person = person, IsConfirmed = true } );
        var (prior, _, _, _) = SeedImpersonationChain( rockContext );
        prior.CreationSource = PersonSessionCreationSource.Legacy;
        prior.IsPersistent = true;
        var response = new TrackingResponseContext();
        var cookies = new Dictionary<string, string> { [ChatSessionHelper.SignedInCookieName] = "1" };
        if ( hasPush )
        {
            cookies[ChatSessionHelper.PushCookieName] = "device";
        }

        var request = BuildRequestContext( cookies, response );
        request.SetPersonSession( prior );
        var started = new List<int>();
        var service = new PersonSessionService( rockContext ) { ChatCookieTimeout = TimeSpan.FromDays( 30 ), StartPushUnregister = ( id, token ) => started.Add( id ) };
        var next = service.StartComponentSession( request, 300, 51, 1, remember );

        service.SignInWithSession( next, request );

        Assert.IsFalse( prior.IsActive );
        Assert.IsTrue( next.IsActive );
        Assert.AreSame( next, request.PersonSession );
        var keep = newPersonId == 42 && remember;
        var mark = response.AddedCookies.Single( c => c.Name == ChatSessionHelper.SignedInCookieName );
        Assert.AreEqual( $"{person.PrimaryAliasGuid:D}." + ( remember ? "kept" : "session" ), mark.Value );
        Assert.AreEqual( remember, mark.Expires.HasValue );
        Assert.AreEqual( keep && hasPush, request.GetCookieValue( ChatSessionHelper.PushCookieName ) == "device" );
        CollectionAssert.AreEqual( !keep && hasPush ? new[] { 42 } : Array.Empty<int>(), started );
        Assert.IsFalse( response.RemovedCookies.Any( c => c.Name == ChatSessionHelper.SignedInCookieName ) );
        Assert.AreEqual( !keep && hasPush, response.RemovedCookies.Any( c => c.Name == ChatSessionHelper.PushCookieName ) );
        if ( keep )
        {
            Assert.IsFalse( response.AddedCookies.Any( c => c.Name == "rock_chat_dismiss" ) );
        }
    }

    /// <summary>
    /// The device belongs to the person who signed in, even when the
    /// current session has no login or belongs to an impersonated person.
    /// </summary>
    [TestMethod]
    [DataRow( "logout" )]
    [DataRow( "impersonated logout" )]
    [DataRow( "email session logout" )]
    [DataRow( "expired link" )]
    [DataRow( "used link" )]
    [DataRow( "different person link" )]
    [DataRow( "new login" )]
    [DataRow( "restore" )]
    public void BrowserSessionChange_ClearsChatOnceForOriginalPerson( string transition )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedSystemData( rockContext );
        SeedPerson( rockContext, personId: 42, personAliasId: 100 );
        SeedPerson( rockContext, personId: 43, personAliasId: 200 );
        SeedPerson( rockContext, personId: 44, personAliasId: 300 );
        var (admin, _, second, _) = SeedImpersonationChain( rockContext );
        admin.UserLogin = new UserLogin { Id = 50, PersonId = 42 };

        var response = new TrackingResponseContext();
        var request = BuildRequestContext( new Dictionary<string, string>
        {
            [ChatSessionHelper.PushCookieName] = "fcm%3Adevice",
            [ChatSessionHelper.SignedInCookieName] = "1"
        }, response );
        request.SetPersonSession( transition == "impersonated logout" || transition == "restore" ? second : admin );

        var started = new List<(int PersonId, string Token)>();
        var service = new PersonSessionService( rockContext )
        {
            StartPushUnregister = ( id, token ) => started.Add( (id, token) )
        };

        switch ( transition )
        {
            case "email session logout":
                admin.UserLogin = null;
                admin.UserLoginId = null;
                admin.CreationSource = PersonSessionCreationSource.UserToken;
                service.SignOut( request );
                break;
            case "logout":
            case "impersonated logout":
                service.SignOut( request );
                break;
            case "restore":
                service.EndImpersonationAndRestore( second, request );
                Assert.HasCount( 1, started );
                // A second transition in this request must not reuse the device cookie.
                service.SignOut( request );
                break;
            case "new login":
                service.SignInWithSession( service.StartComponentSession( request, 200, 51, 1, false ), request );
                break;
            default:
                var link = SeedPersonToken( rockContext, 200, 7,
                    expireDateTime: transition == "expired link" ? RockDateTime.Now.AddMinutes( -5 ) : ( DateTime? ) null,
                    usageLimit: 1, timesUsed: transition == "used link" ? 1 : 0 );
                var result = service.ProcessImpersonationToken( link, request );
                Assert.AreEqual( transition == "different person link", result.Session != null );
                break;
        }

        Assert.HasCount( 1, started );
        Assert.AreEqual( (42, "fcm:device"), started.Single() );
        Assert.AreEqual( 1, response.AddedCookies.Count( c => c.Name == "rock_chat_dismiss" && c.Value == "1" && c.Path == "/" ) );
        Assert.AreEqual( 1, response.RemovedCookies.Count( c => c.Name == ChatSessionHelper.PushCookieName && c.Path == "/" ) );
        Assert.AreEqual( 1, response.RemovedCookies.Count( c => c.Name == ChatSessionHelper.SignedInCookieName && c.Path == "/" ) );
    }

    /// <summary>
    /// A browser whose sign-in is over is let go of chat's alerts at its next request, however the
    /// sign-in ended, since they show the words of a person who is no longer signed in here.
    /// </summary>
    [TestMethod]
    [DataRow( "expired", 42 )]
    [DataRow( "ended by an administrator", 42 )]
    [DataRow( "cookie past its timeout", 42 )]
    [DataRow( "refused by its issue date", 42 )]
    public void ResolveSessionForRequest_SignInIsOver_LetsGoOfTheBrowsersAlerts( string end, int owner )
    {
        var (response, started) = ResolveWithAlerts( end );

        AssertAlertsLetGo( response, started, owner );
    }

    /// <summary>
    /// Where nobody can say whose sign-in it was, the push cookie is the only trace of the alerts,
    /// so an answer that may run no script does not use it up.
    /// </summary>
    [TestMethod]
    [DataRow( "session no longer there" )]
    [DataRow( "the browser dropped the cookie" )]
    public void ResolveSessionForRequest_SignInIsOverAndNobodyKnowsWhose_LeavesTheAlertsToAPage( string end )
    {
        var (response, started) = ResolveWithAlerts( end );

        Assert.IsFalse( response.RemovedCookies.Any( c => c.Name == ChatSessionHelper.PushCookieName ), "the only trace is kept" );
        Assert.HasCount( 0, response.AddedCookies );
        Assert.HasCount( 0, started );
    }

    private static (TrackingResponseContext Response, List<(int PersonId, string Token)> Started) ResolveWithAlerts( string end )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedPerson( rockContext, personId: 42, personAliasId: 100 );
        rockContext.Set<FieldType>().Add( new FieldType { Id = 1, Guid = SystemGuid.FieldType.TEXT.AsGuid() } );
        var settingsService = new SecuritySettingsService();
        settingsService.SecuritySettings.RejectAuthenticationCookiesIssuedBefore = end == "refused by its issue date" ? RockDateTime.Now.AddMinutes( -5 ) : ( DateTime? ) null;
        settingsService.SecuritySettings.AccountProtectionProfileSecurityGroup.Clear();
        Rock.Web.Cache.RockCache.AddOrUpdate( SecuritySettingsService.SecuritySettingsCacheKey, settingsService.SecuritySettings );

        var session = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = end != "ended by an administrator",
            ExpiresDateTime = end == "expired" ? RockDateTime.Now.AddHours( -1 ) : ( DateTime? ) null,
            IssuedDateTime = RockDateTime.Now.AddDays( -1 )
        };
        if ( end != "session no longer there" )
        {
            rockContext.Set<PersonSession>().Add( session );
        }

        var started = new List<(int PersonId, string Token)>();
        var service = new PersonSessionService( rockContext ) { StartPushUnregister = ( id, token ) => started.Add( (id, token) ) };
        var payload = new PersonSessionCookiePayload
        {
            Version = PersonSessionService.CookiePayloadVersion,
            SessionGuid = session.Guid,
            IssuedAt = end == "cookie past its timeout" ? RockDateTime.Now.Add( -PersonSessionService.AuthCookieTimeout ).AddMinutes( -1 ) : RockDateTime.Now
        };
        var cookies = new Dictionary<string, string>
        {
            [ChatSessionHelper.PushCookieName] = "fcm%3Adevice",
            [ChatSessionHelper.SignedInCookieName] = "1"
        };
        if ( end != "the browser dropped the cookie" )
        {
            cookies[PersonSessionService.AuthCookieName] = Rock.Security.Encryption.EncryptStringForPurpose( JsonSerializer.Serialize( payload ), PersonSessionService.AuthCookieEncryptionPurpose );
        }

        var response = new TrackingResponseContext();
        Assert.IsNull( service.ResolveSessionForRequest( BuildRequestContext( cookies, response ) ) );

        return (response, started);
    }

    /// <summary>
    /// A page that renders with nobody signed in runs the script that ends the browser's alerts,
    /// so it alone uses the push cookie up. A visit from another site may hold the auth cookie
    /// back, and a cookie Rock could not read may be another site's, so neither says that the
    /// sign-in is over.
    /// </summary>
    [TestMethod]
    [DataRow( "none", false, true )]
    [DataRow( "same-origin", false, true )]
    [DataRow( null, false, true )]
    [DataRow( "cross-site", false, false )]
    [DataRow( "none", true, false )]
    public void ReleaseAlertsOfNobody_OnlyAPageWithNobodySignedInLetsGo( string fetchSite, bool hasAuthCookie, bool isLetGo )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var response = new TrackingResponseContext();
        var cookies = new Dictionary<string, string> { [ChatSessionHelper.PushCookieName] = "fcm%3Adevice" };
        if ( hasAuthCookie )
        {
            cookies[PersonSessionService.AuthCookieName] = "unread";
        }

        var request = BuildRequestContext( cookies, response, fetchSite: fetchSite );
        ChatSessionHelper.ReleaseAlertsOfNobody( request );
        ChatSessionHelper.ReleaseAlertsOfNobody( request );

        Assert.AreEqual( isLetGo ? 1 : 0, response.RemovedCookies.Count( c => c.Name == ChatSessionHelper.PushCookieName ) );
        Assert.AreEqual( isLetGo ? 1 : 0, response.AddedCookies.Count( c => c.Name == ChatSessionHelper.DismissCookieName ) );
        Assert.AreEqual( isLetGo ? "no-store" : null, response.Headers.GetValueOrNull( "Cache-Control" ) );
    }

    /// <summary>
    /// An old-format cookie that is refused ends the sign-in as a new one does.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_RefusedLogin_LetsGoOfTheBrowsersAlerts()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 42, primaryAliasId: 100, isLockedOut: true );
        var started = new List<(int PersonId, string Token)>();
        var service = new PersonSessionService( rockContext ) { StartPushUnregister = ( id, token ) => started.Add( (id, token) ) };
        var response = new TrackingResponseContext();
        var request = BuildRequestContext( new Dictionary<string, string>
        {
            [ChatSessionHelper.PushCookieName] = "fcm%3Adevice",
            [ChatSessionHelper.SignedInCookieName] = "1"
        }, response );

#pragma warning disable CS0618 // Type or member is obsolete
        Assert.IsNull( service.UpgradeLegacyTicket( BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false ), request ) );
#pragma warning restore CS0618 // Type or member is obsolete

        AssertAlertsLetGo( response, started, 42 );
    }

    /// <summary>
    /// The alerts are let go of once, on the platform too, and the mark that keeps the same
    /// person's drafts is left alone.
    /// </summary>
    private static void AssertAlertsLetGo( TrackingResponseContext response, List<(int PersonId, string Token)> started, int owner )
    {
        Assert.AreEqual( 1, response.RemovedCookies.Count( c => c.Name == ChatSessionHelper.PushCookieName && c.Path == "/" ), "the browser keeps no address for alerts" );
        Assert.AreEqual( 1, response.AddedCookies.Count( c => c.Name == ChatSessionHelper.DismissCookieName && c.Value == "1" ), "the next page takes the browser out of alerts" );
        CollectionAssert.AreEqual( new[] { (owner, "fcm:device") }, started );
        Assert.AreEqual( "no-store", response.Headers.GetValueOrNull( "Cache-Control" ), "no cache may replay this answer's cookies to another browser" );
        Assert.IsFalse( response.RemovedCookies.Any( c => c.Name == ChatSessionHelper.SignedInCookieName ), "who was signed in is not what changed" );
    }

    /// <summary>
    /// Signing out an authenticated request marks the current
    /// <see cref="PersonSession"/> inactive, expires the <c>.ROCK</c> cookie
    /// via the response, and clears the session from the request context so
    /// the remainder of the request observes the anonymous state.
    /// </summary>
    [TestMethod]
    public void SignOut_MarksSessionInactiveAndClearsCookieAndContext()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var session = new PersonSession
        {
            Id = 11,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( session );

        var response = new TrackingResponseContext();
        var requestContext = new RockRequestContext( response );
        requestContext.SetPersonSession( session );

        var service = new PersonSessionService( rockContext );
        service.SignOut( requestContext );

        Assert.IsFalse( session.IsActive, "The current session should be marked inactive on sign-out." );

        // No .ROCK_DOMAIN breadcrumb on the request => the auth cookie was
        // issued host-only, so exactly one cookie is removed (host-only Domain).
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
        Assert.IsNull( response.RemovedCookies[0].Domain, "Absent breadcrumb means the cookie is cleared host-only (null Domain)." );
        Assert.IsNull( requestContext.PersonSession, "The session should be detached from the request context on sign-out." );
    }

    /// <summary>
    /// When a <c>.ROCK_DOMAIN</c> breadcrumb is present on the request, sign-out
    /// clears the auth cookie at the recorded shared domain (so the deletion
    /// matches the scope it was issued under) AND clears the breadcrumb itself
    /// at that same domain so it does not linger. This preserves the legacy
    /// domain-shared sign-out behavior.
    /// </summary>
    [TestMethod]
    public void SignOut_WithDomainBreadcrumb_ClearsAuthCookieAndBreadcrumbAtRecordedDomain()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var session = new PersonSession
        {
            Id = 11,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( session );

        var response = new TrackingResponseContext();

        // Seed the breadcrumb the issuance step would have written for a
        // shared-domain login. The .ROCK value itself is irrelevant to SignOut
        // (it locates the session via the request context, not the cookie).
        var cookies = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
        {
            [PersonSessionService.AuthCookieName] = "irrelevant",
            [PersonSessionService.AuthCookieDomainName] = ".xyz.org",
        };
        var requestContext = BuildRequestContext( cookies, response );
        requestContext.SetPersonSession( session );

        var service = new PersonSessionService( rockContext );
        service.SignOut( requestContext );

        Assert.IsFalse( session.IsActive, "The current session should be marked inactive on sign-out." );
        Assert.HasCount( 2, response.RemovedCookies, "Both the auth cookie and its breadcrumb should be cleared." );

        var authRemoval = response.RemovedCookies.SingleOrDefault( c => c.Name == PersonSessionService.AuthCookieName );
        Assert.IsNotNull( authRemoval, "The auth cookie should be among the removed cookies." );
        Assert.AreEqual( ".xyz.org", authRemoval.Domain, "The auth cookie must be cleared at the recorded shared domain." );

        var breadcrumbRemoval = response.RemovedCookies.SingleOrDefault( c => c.Name == PersonSessionService.AuthCookieDomainName );
        Assert.IsNotNull( breadcrumbRemoval, "The breadcrumb companion should be among the removed cookies." );
        Assert.AreEqual( ".xyz.org", breadcrumbRemoval.Domain, "The breadcrumb must be cleared at its own matching domain." );

        Assert.IsNull( requestContext.PersonSession, "The session should be detached from the request context on sign-out." );
    }

    /// <summary>
    /// Signing out a request that has no current <see cref="PersonSession"/>
    /// still clears the authentication cookie — sign-out always clears identity
    /// cookies (matching the legacy behavior) — but performs no server-side
    /// session invalidation because there is no session to invalidate. The
    /// unsecured cookie is not on this request, so only the auth cookie is
    /// removed (host-only, since no domain breadcrumb is present).
    /// </summary>
    [TestMethod]
    public void SignOut_WithNoPersonSession_ClearsAuthCookieWithoutInvalidatingSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var response = new TrackingResponseContext();
        var requestContext = new RockRequestContext( response );

        var service = new PersonSessionService( rockContext );
        service.SignOut( requestContext );

        Assert.HasCount( 1, response.RemovedCookies, "The auth cookie is cleared even when no session is attached." );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
        Assert.IsNull( response.RemovedCookies[0].Domain, "No breadcrumb present, so the auth cookie is cleared host-only." );
        Assert.IsNull( requestContext.PersonSession );
    }

    /// <summary>
    /// Signing out an authenticated request that also carries the unsecured
    /// (check-in self-identification) cookie clears that cookie host-only in
    /// addition to the auth cookie, matching the legacy "full reset on
    /// sign-out" behavior.
    /// </summary>
    [TestMethod]
    public void SignOut_ClearsUnsecuredPersonIdentifierCookie_WhenPresent()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var session = new PersonSession
        {
            Id = 11,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
            IsPersistent = true,
        };
        rockContext.Set<PersonSession>().Add( session );

        var response = new TrackingResponseContext();
        var cookies = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
        {
            [Rock.Security.Authorization.COOKIE_UNSECURED_PERSON_IDENTIFIER] = Guid.NewGuid().ToString(),
        };
        var requestContext = BuildRequestContext( cookies, response );
        requestContext.SetPersonSession( session );

        var service = new PersonSessionService( rockContext );
        service.SignOut( requestContext );

        var unsecuredRemoval = response.RemovedCookies.SingleOrDefault( c => c.Name == Rock.Security.Authorization.COOKIE_UNSECURED_PERSON_IDENTIFIER );
        Assert.IsNotNull( unsecuredRemoval, "The unsecured person identifier cookie should be cleared on sign-out." );
        Assert.IsNull( unsecuredRemoval.Domain, "The unsecured cookie is host-only, so it must be cleared host-only." );

        Assert.IsTrue( response.RemovedCookies.Any( c => c.Name == PersonSessionService.AuthCookieName ),
            "The auth cookie should also be cleared." );
    }

    /// <summary>
    /// Signing out an anonymous request (no <see cref="PersonSession"/>) that
    /// carries the unsecured cookie still clears that cookie. This is the
    /// shared check-in device case: a self-identified (never authenticated)
    /// person hits a sign-out path, and the unsecured identity must be
    /// forgotten even though there is no auth session to invalidate. The auth
    /// cookie is also cleared (sign-out clears identity cookies unconditionally).
    /// </summary>
    [TestMethod]
    public void SignOut_AnonymousRequestWithUnsecuredCookie_StillClearsIt()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var response = new TrackingResponseContext();
        var cookies = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
        {
            [Rock.Security.Authorization.COOKIE_UNSECURED_PERSON_IDENTIFIER] = Guid.NewGuid().ToString(),
        };
        var requestContext = BuildRequestContext( cookies, response );

        var service = new PersonSessionService( rockContext );
        service.SignOut( requestContext );

        // Both the unsecured identity cookie and the auth cookie are cleared.
        Assert.HasCount( 2, response.RemovedCookies );
        Assert.IsTrue( response.RemovedCookies.Any( c => c.Name == Rock.Security.Authorization.COOKIE_UNSECURED_PERSON_IDENTIFIER ),
            "The unsecured person identifier cookie should be cleared even on an anonymous request." );
        Assert.IsTrue( response.RemovedCookies.Any( c => c.Name == PersonSessionService.AuthCookieName ),
            "The auth cookie is cleared unconditionally on sign-out." );
    }

    #endregion SignOut

    #region Impersonation chain and session replacement

    /// <summary>
    /// Signing out while impersonating also ends the admin's own session,
    /// including when one impersonation was started from another.
    /// </summary>
    [TestMethod]
    public void SignOut_WhileImpersonating_EndsEverySessionInTheChain()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (admin, first, second, unrelated) = SeedImpersonationChain( rockContext );
        var requestContext = new RockRequestContext( new TrackingResponseContext() );
        requestContext.SetPersonSession( second );

        new PersonSessionService( rockContext ).SignOut( requestContext );

        Assert.IsFalse( second.IsActive );
        Assert.IsFalse( first.IsActive );
        Assert.IsFalse( admin.IsActive, "The admin must be signed out too." );
        Assert.IsTrue( unrelated.IsActive, "The admin's other devices must stay signed in." );
        Assert.IsNull( requestContext.PersonSession );
    }

    /// <summary>
    /// Restoring from a nested impersonation only ends the innermost session.
    /// </summary>
    [TestMethod]
    public void EndImpersonationAndRestore_KeepsTheRestoredSessionActive()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (admin, first, second, _) = SeedImpersonationChain( rockContext );
        var requestContext = new RockRequestContext( new TrackingResponseContext() );
        requestContext.SetPersonSession( second );

        new PersonSessionService( rockContext ).EndImpersonationAndRestore( second, requestContext );

        Assert.IsFalse( second.IsActive );
        Assert.IsTrue( first.IsActive );
        Assert.IsTrue( admin.IsActive );
        Assert.AreEqual( first.Guid, requestContext.PersonSession.Guid );
    }

    /// <summary>
    /// Signing in as someone else ends every session the browser carried and
    /// starts a new browser session.
    /// </summary>
    [TestMethod]
    public void SignInWithSession_DifferentPerson_EndsReplacedSessions()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (admin, first, second, unrelated) = SeedImpersonationChain( rockContext );
        var response = new TrackingResponseContext();
        var requestContext = new RockRequestContext( response );
        requestContext.SetPersonSession( second );
        var browserSessionId = requestContext.SessionGuid;

        var service = new PersonSessionService( rockContext );
        var session = service.StartComponentSession( requestContext, 900, 90, 1, isPersistent: false );
        service.SignInWithSession( session, requestContext );

        Assert.IsFalse( second.IsActive );
        Assert.IsFalse( first.IsActive );
        Assert.IsFalse( admin.IsActive );
        Assert.IsTrue( unrelated.IsActive );
        Assert.IsTrue( session.IsActive );
        Assert.IsTrue( rockContext.Set<PersonSession>().Any( ps => ps.Guid == session.Guid ), "The new session must be saved." );
        Assert.AreEqual( session.Guid, requestContext.PersonSession.Guid );
        Assert.AreNotEqual( browserSessionId, requestContext.SessionGuid );
        Assert.HasCount( 1, response.AddedCookies.Where( c => c.Name == PersonSessionService.AuthCookieName ).ToList() );
    }

    /// <summary>
    /// Passing the session the request already uses keeps it active and keeps
    /// the browser session.
    /// </summary>
    [TestMethod]
    public void SignInWithSession_CurrentSession_StaysActive()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (admin, _, _, _) = SeedImpersonationChain( rockContext );
        var requestContext = new RockRequestContext( new TrackingResponseContext() );
        requestContext.SetPersonSession( admin );
        var browserSessionId = requestContext.SessionGuid;

        new PersonSessionService( rockContext ).SignInWithSession( admin, requestContext );

        Assert.IsTrue( admin.IsActive );
        Assert.AreEqual( admin.Guid, requestContext.PersonSession.Guid );
        Assert.AreEqual( browserSessionId, requestContext.SessionGuid );
    }

    /// <summary>
    /// A nested impersonation is recorded against the admin who signed in, not
    /// the person they were already impersonating.
    /// </summary>
    [TestMethod]
    public void BuildImpersonationHistoryLogin_NestedImpersonation_NamesTheOriginalAdmin()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var (_, first, second, _) = SeedImpersonationChain( rockContext );

        foreach ( var (aliasId, name) in new[] { (100, "Alisha"), (200, "Ted") } )
        {
            rockContext.Set<PersonAlias>().Add( new PersonAlias
            {
                Id = aliasId,
                Guid = Guid.NewGuid(),
                Person = new Person { NickName = name, FirstName = name, LastName = "Test" },
            } );
        }

        var historyLogin = PersonSessionService.BuildImpersonationHistoryLogin( rockContext, second, first );

        Assert.AreEqual( "Alisha Test", historyLogin.GetRelatedDataOrNull().ImpersonatedByPersonFullName );
        Assert.AreEqual( 300, historyLogin.PersonAliasId );
    }

    /// <summary>
    /// An email link sign-in is recorded as a successful login for the person.
    /// </summary>
    [TestMethod]
    public void BuildPersonTokenHistoryLogin_RecordsTheSignIn()
    {
        var historyLogin = PersonSessionService.BuildPersonTokenHistoryLogin( new PersonSession { PersonAliasId = 100 } );

        Assert.AreEqual( 100, historyLogin.PersonAliasId );
        Assert.IsTrue( historyLogin.WasLoginSuccessful );
        Assert.IsNull( historyLogin.UserLoginId );
        Assert.AreEqual( "Person Token", historyLogin.GetRelatedDataOrNull().LoginContext );
    }

    /// <summary>
    /// Seeds an admin session, an impersonation started from it, a second
    /// impersonation started from the first, and the admin's session on
    /// another device.
    /// </summary>
    private static (PersonSession Admin, PersonSession First, PersonSession Second, PersonSession Unrelated) SeedImpersonationChain( RockContext rockContext )
    {
        PersonSession BuildAdminSession( int id ) => new PersonSession
        {
            Id = id,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            UserLoginId = 50,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };

        var admin = BuildAdminSession( 1 );
        var unrelated = BuildAdminSession( 2 );
        rockContext.Set<PersonSession>().Add( admin );
        rockContext.Set<PersonSession>().Add( unrelated );

        var first = AddImpersonationSession( rockContext, 3, admin );
        first.PersonAliasId = 200;
        var second = AddImpersonationSession( rockContext, 4, first );
        second.PersonAliasId = 300;

        return (admin, first, second, unrelated);
    }

    #endregion Impersonation chain and session replacement

    #region MarkExpiredSessionsInactive (Rock Cleanup)

    /// <summary>
    /// Only active sessions whose <see cref="PersonSession.ExpiresDateTime"/> is
    /// in the past are marked inactive. Not-yet-expired sessions and open-ended
    /// sessions (no expiration) are left active.
    /// </summary>
    [TestMethod]
    public void MarkExpiredSessionsInactive_MarksOnlyExpiredActiveSessions()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var expiredGuid = Guid.NewGuid();
        var futureGuid = Guid.NewGuid();
        var openEndedGuid = Guid.NewGuid();

        // Active and already past its expiration: should be marked inactive.
        rockContext.Set<PersonSession>().Add( new PersonSession
        {
            Id = 1,
            Guid = expiredGuid,
            PersonAliasId = 100,
            IsActive = true,
            ExpiresDateTime = RockDateTime.Now.AddDays( -1 ),
            CreationSource = PersonSessionCreationSource.Component,
        } );

        // Active but not yet expired: should be left active.
        rockContext.Set<PersonSession>().Add( new PersonSession
        {
            Id = 2,
            Guid = futureGuid,
            PersonAliasId = 100,
            IsActive = true,
            ExpiresDateTime = RockDateTime.Now.AddDays( 10 ),
            CreationSource = PersonSessionCreationSource.Component,
        } );

        // Active with no expiration (open-ended): should be left active.
        rockContext.Set<PersonSession>().Add( new PersonSession
        {
            Id = 3,
            Guid = openEndedGuid,
            PersonAliasId = 100,
            IsActive = true,
            ExpiresDateTime = null,
            CreationSource = PersonSessionCreationSource.Component,
        } );

        rockContext.SaveChanges();

        var recordsUpdated = PersonSessionService.MarkExpiredSessionsInactive( batchSize: 1000, commandTimeout: 30 );

        Assert.AreEqual( 1, recordsUpdated, "Only the single expired active session should be processed." );

        var sessions = new PersonSessionService( rockContext ).Queryable().ToList();
        Assert.IsFalse( sessions.First( s => s.Guid == expiredGuid ).IsActive, "Expired session should be marked inactive." );
        Assert.IsTrue( sessions.First( s => s.Guid == futureGuid ).IsActive, "Not-yet-expired session should remain active." );
        Assert.IsTrue( sessions.First( s => s.Guid == openEndedGuid ).IsActive, "Open-ended session (no ExpiresDateTime) should remain active." );
    }

    /// <summary>
    /// An already-inactive expired session is not re-processed (the filter
    /// requires <c>IsActive == true</c>), so the run reports zero rows updated.
    /// </summary>
    [TestMethod]
    public void MarkExpiredSessionsInactive_IgnoresAlreadyInactiveSessions()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        rockContext.Set<PersonSession>().Add( new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 100,
            IsActive = false,
            ExpiresDateTime = RockDateTime.Now.AddDays( -1 ),
            CreationSource = PersonSessionCreationSource.Component,
        } );

        rockContext.SaveChanges();

        var recordsUpdated = PersonSessionService.MarkExpiredSessionsInactive( batchSize: 1000, commandTimeout: 30 );

        Assert.AreEqual( 0, recordsUpdated );
    }

    #endregion MarkExpiredSessionsInactive (Rock Cleanup)

    #region UpgradeLegacyTicket (legacy FormsAuthenticationTicket upgrade)

    /// <summary>
    /// A non-impersonation legacy ticket whose <c>Name</c> resolves to a
    /// known <see cref="UserLogin"/> upgrades to a new <see cref="PersonSession"/>
    /// with <c>CreationSource = Legacy</c> and <c>IssuedDateTime</c>
    /// equal to <c>ticket.IssueDate</c> truncated to whole seconds. The
    /// latter is what makes the <c>RejectAuthenticationCookiesIssuedBefore</c>
    /// kill switch correct for upgraded sessions; the whole-second truncation
    /// keeps the value on the SQL <c>datetime</c> grid so the composite-key
    /// lookup stays exact (see
    /// <c>UpgradeLegacyTicket_TruncatesSubSecondIssueDate</c>).
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_CreatesLegacySession_ForValidNonImpersonationTicket()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticketIssueDate = RockDateTime.Now.AddDays( -10 );
        var expectedIssuedDateTime = TruncateToSecond( ticketIssueDate );
        var ticket = BuildTicket( "ted", ticketIssueDate, isImpersonated: false );
        var requestContext = BuildRequestContext( new TrackingResponseContext() );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.AreEqual( PersonSessionCreationSource.Legacy, session.CreationSource );
        Assert.AreEqual( 7, session.UserLoginId );
        Assert.AreEqual( expectedIssuedDateTime, session.IssuedDateTime );
        Assert.IsTrue( session.IsActive );
        Assert.IsTrue( session.IsPersistent );
    }

    /// <summary>
    /// Presenting the same legacy ticket twice (e.g., a client that does
    /// not honor <c>Set-Cookie</c>) resolves to the existing row both
    /// times via the composite key <c>(UserLoginId, IssuedDateTime,
    /// CreationSource = Legacy)</c>. Prevents row spam from misbehaving
    /// clients.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_ResolvesExistingRow_OnRepeatedCall()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticketIssueDate = RockDateTime.Now.AddDays( -10 );
        var ticket = BuildTicket( "ted", ticketIssueDate, isImpersonated: false );

        var service = new PersonSessionService( rockContext );

#pragma warning disable CS0618 // Type or member is obsolete
        var firstSession = service.UpgradeLegacyTicket( ticket, BuildRequestContext( new TrackingResponseContext() ) );
        var secondSession = service.UpgradeLegacyTicket( ticket, BuildRequestContext( new TrackingResponseContext() ) );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( firstSession );
        Assert.IsNotNull( secondSession );
        Assert.AreEqual( firstSession.Guid, secondSession.Guid );

        var totalLegacyRows = rockContext.Set<PersonSession>()
            .Count( s => s.CreationSource == PersonSessionCreationSource.Legacy );
        Assert.AreEqual( 1, totalLegacyRows );
    }

    /// <summary>
    /// The session created by the first upgrade of a legacy ticket carries
    /// its <see cref="PersonSession.PersonAlias"/> and <see cref="PersonSession.UserLogin"/>,
    /// so the request it is attached to resolves the current person.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_NewSession_LoadsPersonAliasAndUserLogin()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );
        var person = rockContext.Set<Person>().Single( p => p.Id == 100 );
        rockContext.Set<PersonAlias>().Add( new PersonAlias { Id = 200, PersonId = 100, Person = person } );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false );
        var service = new PersonSessionService( rockContext );

#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, BuildRequestContext( new TrackingResponseContext() ) );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.AreEqual( 100, session.PersonAlias?.Person?.Id );
        Assert.AreEqual( 7, session.UserLogin?.Id );
    }

    /// <summary>
    /// Presenting a legacy ticket again after its upgraded session was
    /// signed out does not sign the person back in: the helper returns null,
    /// no new row is created and the cookie is expired.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_ReturnsNullAndExpiresCookie_WhenUpgradedSessionIsInactive()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false );
        var service = new PersonSessionService( rockContext );

#pragma warning disable CS0618 // Type or member is obsolete
        var upgradedSession = service.UpgradeLegacyTicket( ticket, BuildRequestContext( new TrackingResponseContext() ) );
        upgradedSession.IsActive = false;

        var response = new TrackingResponseContext();
        var session = service.UpgradeLegacyTicket( ticket, BuildRequestContext( response ) );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNull( session );
        Assert.AreEqual( 1, rockContext.Set<PersonSession>().Count( s => s.CreationSource == PersonSessionCreationSource.Legacy ) );
        Assert.HasCount( 0, response.AddedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// A legacy ticket whose <c>UserData.IsImpersonated</c> is <c>true</c>
    /// is dropped: no <see cref="PersonSession"/> is created, the helper
    /// returns null, and the cookie is expired via the response. Silently
    /// upgrading impersonation cookies into long-lived sessions would
    /// extend impersonation past its intended lifetime.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_ReturnsNullAndExpiresCookie_ForImpersonatedTicket()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: true );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( response );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNull( session );
        Assert.AreEqual( 0, rockContext.Set<PersonSession>().Count() );
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// A legacy ticket whose <c>IsPersistent</c> is <c>false</c> is dropped:
    /// no <see cref="PersonSession"/> is created, the helper returns null,
    /// and the cookie is expired. The user unchecked "remember me" at login,
    /// so the legacy cookie was a transient session cookie that would have
    /// died with the browser. Every <c>PersonSession</c> created by the
    /// upgrade path is stamped <c>IsPersistent = true</c>, so silently
    /// upgrading a transient ticket would contradict the user's original
    /// choice. The recipient re-authenticates on the new format with
    /// whatever persistence they prefer at that point.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_ReturnsNullAndExpiresCookie_ForNonPersistentTicket()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false, isPersistent: false );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( response );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNull( session );
        Assert.AreEqual( 0, rockContext.Set<PersonSession>().Count() );
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// A legacy ticket whose <c>Name</c> does not match any existing
    /// <see cref="UserLogin"/> (deleted between issuance and presentation)
    /// is dropped: no <see cref="PersonSession"/> is created, the helper
    /// returns null, and the stale cookie is expired.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_ReturnsNullAndExpiresCookie_WhenUserLoginIsUnknown()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // No UserLogin seeded; the ticket points at a deleted account.
        var ticket = BuildTicket( "ghost", RockDateTime.Now.AddDays( -10 ), isImpersonated: false );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( response );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNull( session );
        Assert.AreEqual( 0, rockContext.Set<PersonSession>().Count() );
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// A legacy ticket whose backing <see cref="UserLogin"/> has been locked
    /// out since the cookie was issued is refused: no <see cref="PersonSession"/>
    /// is created, the helper returns null, and the stale cookie is expired.
    /// FormsAuthentication validated the ticket without knowing about lockout,
    /// so this gate mirrors <c>ResolveSessionForRequest</c> for the legacy path.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_ReturnsNullAndExpiresCookie_WhenUserLoginIsLockedOut()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200, isConfirmed: true, isLockedOut: true );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( response );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNull( session );
        Assert.AreEqual( 0, rockContext.Set<PersonSession>().Count() );
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// A legacy ticket for a PIN login is refused: no <see cref="PersonSession"/>
    /// is created, the helper returns null, and the cookie is expired.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_ReturnsNullAndExpiresCookie_ForPinLogin()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );
        rockContext.Set<UserLogin>().Single( u => u.Id == 7 ).EntityTypeId = SeedPinAuthenticationEntityType( rockContext );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( response );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNull( session );
        Assert.AreEqual( 0, rockContext.Set<PersonSession>().Count() );
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// A legacy ticket whose backing <see cref="UserLogin"/> is no longer
    /// confirmed is refused: no <see cref="PersonSession"/> is created, the
    /// helper returns null, and the stale cookie is expired. Mirrors the
    /// locked-out gate and <c>ResolveSessionForRequest</c> for the legacy path.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_ReturnsNullAndExpiresCookie_WhenUserLoginIsNotConfirmed()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200, isConfirmed: false, isLockedOut: false );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( response );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNull( session );
        Assert.AreEqual( 0, rockContext.Set<PersonSession>().Count() );
        Assert.HasCount( 1, response.RemovedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.RemovedCookies[0].Name );
    }

    /// <summary>
    /// An upgraded session leaves <c>LastStepUpAuthenticationDateTime</c>
    /// and <c>LastMultiFactorAuthenticationDateTime</c> null, so the
    /// session reports <see cref="AuthenticationStrength.Authenticated"/>
    /// — NOT <c>Elevated</c> or <c>MultiFactor</c> — until the user next
    /// authenticates, when the legacy ticket's <c>IsTwoFactorAuthenticated</c>
    /// flag is not set.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_LeavesRecencyNull_OnUpgradedSession()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false );
        var requestContext = BuildRequestContext( new TrackingResponseContext() );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.IsNull( session.LastStepUpAuthenticationDateTime );
        Assert.IsNull( session.LastMultiFactorAuthenticationDateTime );
        Assert.AreEqual( AuthenticationStrength.Authenticated, session.GetAuthenticationStrength() );
    }

    /// <summary>
    /// A legacy ticket with <c>IsTwoFactorAuthenticated</c> set produces a
    /// session that records the second factor at the ticket's issue date,
    /// so the account protection two-factor check keeps passing after the
    /// upgrade. The stamp is older than the recency window, so the session
    /// still reports <see cref="AuthenticationStrength.Authenticated"/>.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_HonorsTwoFactorFlag_WithTicketIssueDate()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var issueDate = RockDateTime.Now.AddDays( -10 );
        var ticket = BuildTicket( "ted", issueDate, isImpersonated: false, isTwoFactorAuthenticated: true );
        var requestContext = BuildRequestContext( new TrackingResponseContext() );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.AreEqual( TruncateToSecond( issueDate ), session.LastMultiFactorAuthenticationDateTime );
        Assert.IsNull( session.LastStepUpAuthenticationDateTime );
        Assert.AreEqual( AuthenticationStrength.Authenticated, session.GetAuthenticationStrength() );
        Assert.IsTrue( session.IsAccountProtectionTwoFactorRequirementSatisfied() );
    }

    /// <summary>
    /// A recently issued legacy ticket with <c>IsTwoFactorAuthenticated</c>
    /// set does not grant <see cref="AuthenticationStrength.MultiFactor"/>
    /// strength. The issue date may be a sliding renewal rather than the
    /// login, so the second factor is recorded just outside the recency
    /// window.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_TwoFactorFlag_DoesNotGrantMultiFactorStrength_ForRecentTicket()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddMinutes( -5 ), isImpersonated: false, isTwoFactorAuthenticated: true );
        var requestContext = BuildRequestContext( new TrackingResponseContext() );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.IsNotNull( session.LastMultiFactorAuthenticationDateTime );
        Assert.IsTrue( session.LastMultiFactorAuthenticationDateTime.Value < PersonSessionService.GetMultiFactorAuthenticationThreshold() );
        Assert.AreEqual( AuthenticationStrength.Authenticated, session.GetAuthenticationStrength() );
        Assert.IsTrue( session.IsAccountProtectionTwoFactorRequirementSatisfied() );
    }

    /// <summary>
    /// The upgraded session's <c>IssuedDateTime</c> equals the legacy
    /// ticket's <c>IssueDate</c> truncated to whole seconds. This is what
    /// makes the <c>RejectAuthenticationCookiesIssuedBefore</c> kill switch
    /// correct for upgraded sessions on subsequent requests — the kill-switch
    /// comparison runs against <c>PersonSession.IssuedDateTime</c>, and
    /// the upgrade path is the only place where that value comes from
    /// outside the system clock. (The kill-switch behavior itself is
    /// exercised by ResolveSessionForRequest_SessionIssuedBeforeKillSwitchThreshold_IsRejectedAndCookieExpired
    /// and its after-threshold counterpart; this test guards the input.)
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_StampsIssuedDateTime_FromTicketIssueDate()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticketIssueDate = RockDateTime.Now.AddDays( -45 );
        var expectedIssuedDateTime = TruncateToSecond( ticketIssueDate );
        var ticket = BuildTicket( "ted", ticketIssueDate, isImpersonated: false );
        var requestContext = BuildRequestContext( new TrackingResponseContext() );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.AreEqual( expectedIssuedDateTime, session.IssuedDateTime );
    }

    /// <summary>
    /// A legacy ticket whose <c>IssueDate</c> carries sub-second precision
    /// (the common case, since <c>FormsAuthenticationTicket.IssueDate</c>
    /// keeps full <see cref="DateTime"/> tick precision) is truncated to
    /// whole seconds before it is stored and before it is used as the
    /// composite-key lookup value. This keeps <c>IssuedDateTime</c> on the
    /// SQL <c>datetime</c> grid so the re-find after a concurrent-insert
    /// unique-constraint violation resolves reliably instead of
    /// intermittently. Regression guard for the datetime-precision bug in
    /// the legacy upgrade path.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_TruncatesSubSecondIssueDate()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        // Deliberately give the ticket a non-zero sub-second component so the
        // truncation is observable.
        var ticketIssueDate = new DateTime( 2026, 1, 15, 8, 30, 45, 123, DateTimeKind.Local ).AddTicks( 4567 );
        var expectedIssuedDateTime = new DateTime( 2026, 1, 15, 8, 30, 45, DateTimeKind.Local );
        var ticket = BuildTicket( "ted", ticketIssueDate, isImpersonated: false );
        var requestContext = BuildRequestContext( new TrackingResponseContext() );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.AreEqual( expectedIssuedDateTime, session.IssuedDateTime,
            "Sub-second precision must be dropped so IssuedDateTime lands on the SQL datetime grid." );
        Assert.AreEqual( 0, session.IssuedDateTime.Millisecond,
            "IssuedDateTime must have no millisecond component after truncation." );
    }

    /// <summary>
    /// The successful upgrade path emits a fresh new-format cookie via
    /// the response context so the client switches to new-format on the
    /// next request without being forced to re-authenticate.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyTicket_EmitsNewFormatCookie_OnSuccess()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var ticket = BuildTicket( "ted", RockDateTime.Now.AddDays( -10 ), isImpersonated: false );
        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( response );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, requestContext );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.HasCount( 1, response.AddedCookies );
        Assert.AreEqual( PersonSessionService.AuthCookieName, response.AddedCookies[0].Name );
        Assert.IsFalse( string.IsNullOrEmpty( response.AddedCookies[0].Value ) );
    }

    /// <summary>
    /// The upgraded session must be issued at the organization's time, whichever
    /// clock stamped the ticket. Web tickets use the server's clock, and mobile
    /// and TV tickets (which hold only "True" or "False") use the organization's.
    /// </summary>
    [TestMethod]
    [DataRow( -5, false, "2026-06-15T13:30:00" )]
    [DataRow( 10, false, "2026-06-16T04:30:00" )]
    [DataRow( -5, true, "2026-06-15T13:30:00" )]
    [DataRow( 10, true, "2026-06-16T04:30:00" )]
    public void UpgradeLegacyTicket_OrganizationTimeZoneDiffers_IssuesSessionInOrganizationTime( int organizationUtcOffset, bool isMobileTicket, string expectedIssuedDateTime )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();
        var organizationTimeZone = TimeZoneInfo.CreateCustomTimeZone( "Test", TimeSpan.FromHours( organizationUtcOffset ), "Test", "Test" );

        scope.SetOrgTimeZone( organizationTimeZone );
        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var issuedUtc = new DateTime( 2026, 6, 15, 18, 30, 0, DateTimeKind.Utc );
        var ticket = isMobileTicket
            ? BuildTicket( "ted", TimeZoneInfo.ConvertTimeFromUtc( issuedUtc, organizationTimeZone ), "False" )
            : BuildTicket( "ted", issuedUtc.ToLocalTime(), isImpersonated: false );

        // Encrypt and decrypt the ticket, because that is the form a cookie is read in.
        ticket = System.Web.Security.FormsAuthentication.Decrypt( System.Web.Security.FormsAuthentication.Encrypt( ticket ) );

        var service = new PersonSessionService( rockContext );
#pragma warning disable CS0618 // Type or member is obsolete
        var session = service.UpgradeLegacyTicket( ticket, BuildRequestContext( new TrackingResponseContext() ) );
#pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.AreEqual( DateTime.Parse( expectedIssuedDateTime ), session.IssuedDateTime );
    }

    /// <summary>
    /// ASP.NET renews an older ticket with a new issue date on every request.
    /// The same cookie must still find the same session, and stay signed out
    /// once that session ends.
    /// </summary>
    [TestMethod]
    public void UpgradeLegacyCookieForRequest_RenewedTicket_UsesTheSessionOfTheSentCookie()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200 );

        var issueDate = RockDateTime.Now.AddDays( -20 );
        var cookieValue = System.Web.Security.FormsAuthentication.Encrypt( BuildTicket( "ted", issueDate, isImpersonated: false ) );
        var service = new PersonSessionService( rockContext );
        var priorHttpContext = System.Web.HttpContext.Current;

        PersonSession Upgrade( DateTime renewedDate )
        {
            var renewedTicket = BuildTicket( "ted", renewedDate, isImpersonated: false );

            System.Web.HttpContext.Current = new System.Web.HttpContext(
                new System.Web.HttpRequest( string.Empty, "http://localhost/", string.Empty ),
                new System.Web.HttpResponse( System.IO.TextWriter.Null ) )
            {
                User = new System.Security.Principal.GenericPrincipal( new System.Web.Security.FormsIdentity( renewedTicket ), null )
            };

#pragma warning disable CS0618 // Type or member is obsolete
            return service.UpgradeLegacyCookieForRequest( BuildRequestContext( cookieValue, new TrackingResponseContext() ) );
#pragma warning restore CS0618 // Type or member is obsolete
        }

        try
        {
            var firstSession = Upgrade( RockDateTime.Now.AddMinutes( -2 ) );
            var secondSession = Upgrade( RockDateTime.Now.AddMinutes( -1 ) );

            Assert.IsNotNull( firstSession );
            Assert.AreEqual( TruncateToSecond( issueDate ), firstSession.IssuedDateTime );
            Assert.AreEqual( firstSession.Guid, secondSession?.Guid );

            firstSession.IsActive = false;

            Assert.IsNull( Upgrade( RockDateTime.Now ), "A signed-out cookie must not sign the person back in." );
            Assert.AreEqual( 1, rockContext.Set<PersonSession>().Count() );
        }
        finally
        {
            System.Web.HttpContext.Current = priorHttpContext;
        }
    }

    #endregion UpgradeLegacyTicket (legacy FormsAuthenticationTicket upgrade)

    #region API key sign-in (GetApiKeyUserLogin / SignInWithApiKey)

    /// <summary>
    /// A confirmed, unlocked API key login is returned with its person loaded.
    /// </summary>
    [TestMethod]
    public void GetApiKeyUserLogin_ReturnsLogin_ForUsableKey()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedApiKeyLogin( rockContext, apiKey: "KEY" );

        var userLogin = new PersonSessionService( rockContext ).GetApiKeyUserLogin( "KEY" );

        Assert.IsNotNull( userLogin );
        Assert.AreEqual( 52, userLogin.Id );
        Assert.IsNotNull( userLogin.Person );
    }

    /// <summary>
    /// Unknown keys and keys on unconfirmed or locked-out logins are refused.
    /// The upload handler used to accept the last two, which develop's
    /// GetCurrentUser path had refused.
    /// </summary>
    [TestMethod]
    [DataRow( "unknown" )]
    [DataRow( "lockedout" )]
    [DataRow( "unconfirmed" )]
    public void GetApiKeyUserLogin_ReturnsNull_ForUnusableKey( string scenario )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedApiKeyLogin( rockContext, apiKey: "KEY", isConfirmed: scenario != "unconfirmed", isLockedOut: scenario == "lockedout" );

        var userLogin = new PersonSessionService( rockContext ).GetApiKeyUserLogin( scenario == "unknown" ? "OTHER" : "KEY" );

        Assert.IsNull( userLogin );
    }

    /// <summary>
    /// A REST key whose Active switch was turned off (its person record is
    /// inactive) is refused.
    /// </summary>
    [TestMethod]
    public void GetApiKeyUserLogin_ReturnsNull_ForRevokedRestKey()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var restUserTypeId = SeedDefinedValue( rockContext, 901, Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_RESTUSER );
        var inactiveStatusId = SeedDefinedValue( rockContext, 902, Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE );

        SeedApiKeyLogin( rockContext, apiKey: "KEY", recordTypeValueId: restUserTypeId, recordStatusValueId: inactiveStatusId );

        var userLogin = new PersonSessionService( rockContext ).GetApiKeyUserLogin( "KEY" );

        Assert.IsNull( userLogin );
    }

    /// <summary>
    /// Signing in with an API key sets the identity, attaches an ApiKey
    /// session, and reuses that session on the next request.
    /// </summary>
    [TestMethod]
    public void SignInWithApiKey_AttachesApiKeySession_AndReusesIt()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedApiKeyLogin( rockContext, apiKey: "KEY" );

        var service = new PersonSessionService( rockContext );
        var userLogin = service.GetApiKeyUserLogin( "KEY" );

        var firstRequest = new RockRequestContext();
        var firstSession = service.SignInWithApiKey( firstRequest, userLogin );

        Assert.IsNotNull( firstSession );
        Assert.AreEqual( PersonSessionCreationSource.ApiKey, firstSession.CreationSource );
        Assert.AreSame( firstSession, firstRequest.PersonSession );
        Assert.AreEqual( 100, firstRequest.CurrentPerson?.Id );
        Assert.AreEqual( 52, firstRequest.CurrentUser?.Id );

        var secondRequest = new RockRequestContext();
        var secondSession = service.SignInWithApiKey( secondRequest, userLogin );

        Assert.AreEqual( firstSession.Id, secondSession.Id );
    }

    /// <summary>
    /// Seeds a person and an API key login for the API key sign-in tests.
    /// The record type and status default to ids that do not match the
    /// REST user / inactive defined values, so the key is not revoked.
    /// </summary>
    private static void SeedApiKeyLogin( Rock.Data.RockContext rockContext, string apiKey, bool isConfirmed = true, bool isLockedOut = false, int recordTypeValueId = 1, int recordStatusValueId = 3 )
    {
        var person = new Person { Id = 100, FirstName = "Ted", LastName = "Decker", PrimaryAliasId = 200, RecordTypeValueId = recordTypeValueId, RecordStatusValueId = recordStatusValueId };
        var personAlias = new PersonAlias { Id = 200, PersonId = 100, AliasPersonId = 100, Person = person, Guid = Guid.NewGuid() };
        var userLogin = new UserLogin
        {
            Id = 52,
            UserName = "ted-decker-apikey",
            ApiKey = apiKey,
            EntityTypeId = 42,
            PersonId = 100,
            Person = person,
            IsConfirmed = isConfirmed,
            IsLockedOut = isLockedOut,
        };

        rockContext.Set<Person>().Add( person );
        rockContext.Set<PersonAlias>().Add( personAlias );
        rockContext.Set<UserLogin>().Add( userLogin );
        rockContext.SaveChanges();
    }

    /// <summary>
    /// Seeds a defined value with the supplied system guid and loads it into
    /// <see cref="Rock.Web.Cache.DefinedValueCache"/> so id lookups by guid
    /// resolve.
    /// </summary>
    private static int SeedDefinedValue( Rock.Data.RockContext rockContext, int id, string guid )
    {
        rockContext.Set<DefinedValue>().Add( new DefinedValue { Id = id, Guid = guid.AsGuid(), Value = guid } );
        rockContext.SaveChanges();

        return Rock.Web.Cache.DefinedValueCache.Get( guid.AsGuid(), rockContext ).Id;
    }

    #endregion API key sign-in (GetApiKeyUserLogin / SignInWithApiKey)

    #region StartSessionForUserName (obsolete Authorization.SetAuthCookie)

    /// <summary>
    /// The obsolete <c>Authorization.SetAuthCookie</c> path starts a real
    /// <see cref="PersonSessionCreationSource.Component"/> session that
    /// honors a non-persistent request, writes the new-format cookie and
    /// attaches the session to the current request. Before this, the method
    /// wrote a legacy ticket that the upgrade path dropped, so plugins that
    /// passed isPersisted: false signed nobody in.
    /// </summary>
    [TestMethod]
    public void StartSessionForUserName_StartsNonPersistentComponentSession_AndAttachesToRequest()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200, entityTypeId: 42 );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( ( string ) null, response );

        #pragma warning disable CS0618 // Type or member is obsolete
        var session = new PersonSessionService( rockContext ).StartSessionForUserName( requestContext, "ted", isPersistent: false, isTwoFactorAuthenticated: false );
        #pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.AreEqual( PersonSessionCreationSource.Component, session.CreationSource );
        Assert.IsFalse( session.IsPersistent );
        Assert.AreEqual( 7, session.UserLoginId );
        Assert.AreEqual( 200, session.PersonAliasId );
        Assert.AreEqual( 42, session.AuthenticationComponentId );
        Assert.IsNull( session.LastMultiFactorAuthenticationDateTime );
        Assert.AreSame( session, requestContext.PersonSession );
        Assert.HasCount( 1, response.AddedCookies.Where( c => c.Name == PersonSessionService.AuthCookieName ).ToList() );
    }

    /// <summary>
    /// <c>isTwoFactorAuthenticated: true</c> records the second factor on the
    /// new session, so the account protection two-factor check passes.
    /// </summary>
    [TestMethod]
    public void StartSessionForUserName_TwoFactorFlag_StampsMultiFactor()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200, entityTypeId: 42 );

        var requestContext = BuildRequestContext( ( string ) null, new TrackingResponseContext() );

        #pragma warning disable CS0618 // Type or member is obsolete
        var session = new PersonSessionService( rockContext ).StartSessionForUserName( requestContext, "ted", isPersistent: true, isTwoFactorAuthenticated: true );
        #pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.IsTrue( session.IsPersistent );
        Assert.IsNotNull( session.LastMultiFactorAuthenticationDateTime );
        Assert.IsTrue( session.IsAccountProtectionTwoFactorRequirementSatisfied() );
    }

    /// <summary>
    /// Logins the legacy cookie upgrade refuses are refused here too, and no
    /// cookie is written.
    /// </summary>
    [TestMethod]
    [DataRow( "unknown" )]
    [DataRow( "lockedout" )]
    [DataRow( "unconfirmed" )]
    [DataRow( "pin" )]
    public void StartSessionForUserName_RefusesUnusableLogin( string scenario )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var entityTypeId = scenario == "pin" ? SeedPinAuthenticationEntityType( rockContext ) : 42;

        SeedUserLogin( rockContext,
            userLoginId: 7,
            userName: "ted",
            personId: 100,
            primaryAliasId: 200,
            isConfirmed: scenario != "unconfirmed",
            isLockedOut: scenario == "lockedout",
            entityTypeId: entityTypeId );

        var response = new TrackingResponseContext();
        var requestContext = BuildRequestContext( ( string ) null, response );
        var userName = scenario == "unknown" ? "nobody" : "ted";

        #pragma warning disable CS0618 // Type or member is obsolete
        var session = new PersonSessionService( rockContext ).StartSessionForUserName( requestContext, userName, isPersistent: false, isTwoFactorAuthenticated: false );
        #pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNull( session );
        Assert.IsNull( requestContext.PersonSession );
        Assert.HasCount( 0, response.AddedCookies.Where( c => c.Name == PersonSessionService.AuthCookieName ).ToList() );
    }

    /// <summary>
    /// Signing in a different person replaces the request's cookie, so the
    /// prior session is marked inactive and the browser-session id is
    /// regenerated, matching the Login block.
    /// </summary>
    [TestMethod]
    public void StartSessionForUserName_DifferentPerson_DeactivatesPriorSession_AndRegeneratesBrowserSessionId()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        SeedUserLogin( rockContext, userLoginId: 7, userName: "ted", personId: 100, primaryAliasId: 200, entityTypeId: 42 );

        var prior = new PersonSession
        {
            Id = 1,
            Guid = Guid.NewGuid(),
            PersonAliasId = 999,
            CreationSource = PersonSessionCreationSource.Component,
            IsActive = true,
        };
        rockContext.Set<PersonSession>().Add( prior );

        var requestContext = BuildRequestContext( ( string ) null, new TrackingResponseContext() );
        requestContext.SetPersonSession( prior );
        var priorBrowserSessionId = requestContext.SessionGuid;

        #pragma warning disable CS0618 // Type or member is obsolete
        var session = new PersonSessionService( rockContext ).StartSessionForUserName( requestContext, "ted", isPersistent: false, isTwoFactorAuthenticated: false );
        #pragma warning restore CS0618 // Type or member is obsolete

        Assert.IsNotNull( session );
        Assert.IsFalse( prior.IsActive );
        Assert.AreNotEqual( priorBrowserSessionId, requestContext.SessionGuid );
    }

    #endregion StartSessionForUserName (obsolete Authorization.SetAuthCookie)

    #region Test infrastructure

    /// <summary>
    /// Builds a <see cref="RockRequestContext"/> backed by a Moq <see cref="IRequest"/>
    /// that surfaces the supplied <paramref name="cookieValue"/> as the
    /// <c>.ROCK</c> cookie (when non-null). The response is the caller-supplied
    /// <see cref="TrackingResponseContext"/> so the test can inspect cookie
    /// writes / removes after the call.
    /// </summary>
    private static RockRequestContext BuildRequestContext( string cookieValue, IRockResponseContext response, string host = null )
    {
        var cookies = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

        if ( cookieValue.IsNotNullOrWhiteSpace() )
        {
            cookies[PersonSessionService.AuthCookieName] = cookieValue;
        }

        return BuildRequestContext( cookies, response, host );
    }

    /// <summary>
    /// Builds a <see cref="RockRequestContext"/> backed by a Moq <see cref="IRequest"/>
    /// that surfaces the supplied <paramref name="cookies"/> on the request.
    /// Lets a test seed arbitrary request cookies (e.g. the
    /// <c>.ROCK_DOMAIN</c> breadcrumb) so cookie-clearing behavior can be
    /// asserted. When <paramref name="host"/> is supplied the request reports a
    /// matching URL so domain resolution (<c>GetCookieDomain</c>) can run; when
    /// null the request URI is null (host-only). The response is the
    /// caller-supplied <see cref="TrackingResponseContext"/> so the test can
    /// inspect cookie writes / removes after the call.
    /// </summary>
    private static RockRequestContext BuildRequestContext( IDictionary<string, string> cookies, IRockResponseContext response, string host = null, string fetchSite = null )
    {
        var headers = new NameValueCollection( StringComparer.OrdinalIgnoreCase );
        if ( fetchSite != null )
        {
            headers["Sec-Fetch-Site"] = fetchSite;
        }

        var requestUri = host.IsNotNullOrWhiteSpace() ? new Uri( $"https://{host}/" ) : ( Uri ) null;

        // Seed the browser-session cookie so the request-context constructor
        // treats this like a returning browser and does NOT mint + write a
        // fresh .ROCK_SESSION_ID cookie, which would otherwise show up in
        // response.AddedCookies and throw off the auth-cookie count assertions.
        if ( !cookies.ContainsKey( Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID ) )
        {
            cookies[Rock.Personalization.RequestCookieKey.ROCK_SESSION_ID] = Guid.NewGuid().ToString();
        }

        var requestMock = new Mock<IRequest>( MockBehavior.Strict );
        requestMock.SetupGet( r => r.RemoteAddress ).Returns( IPAddress.Loopback );
        requestMock.SetupGet( r => r.RequestUri ).Returns( requestUri );
        requestMock.SetupGet( r => r.Method ).Returns( "GET" );
        requestMock.SetupGet( r => r.QueryString ).Returns( [] );
        requestMock.SetupGet( r => r.RouteData ).Returns( new Dictionary<string, object>() );
        requestMock.SetupGet( r => r.Headers ).Returns( headers );
        requestMock.SetupGet( r => r.Cookies ).Returns( cookies );
        requestMock.SetupGet( r => r.CookiesValuesAreUrlDecoded ).Returns( false );

        return new RockRequestContext( requestMock.Object, response, currentUser: null );
    }

    /// <summary>
    /// Seeds a Person and primary <see cref="PersonAlias"/> into the mocked
    /// context. Tests use known integer ids so cross-entity references are
    /// trivial to wire up.
    /// </summary>
    private static void SeedPerson( RockContext rockContext, int personId, int personAliasId )
    {
        var person = new Person
        {
            Id = personId,
            PrimaryAliasId = personAliasId,
            Aliases = [],
        };
        var alias = new PersonAlias { Id = personAliasId, PersonId = personId, Person = person };
        person.Aliases.Add( alias );
        rockContext.Set<Person>().Add( person );
        rockContext.Set<PersonAlias>().Add( alias );
    }

    /// <summary>
    /// Seeds the <c>DOMAINS_SHARING_LOGINS</c> defined type with a single
    /// shared-domain value into the mocked context so
    /// <c>GetCookieDomain</c> resolves <paramref name="domain"/> for a matching
    /// request host. The defined-type cache reads through the same mocked
    /// database, and the cache is cleared when the scope is disposed, so this
    /// does not leak into other tests.
    /// </summary>
    private static void SeedSharedLoginDomain( RockContext rockContext, int definedTypeId, int definedValueId, string domain )
    {
        var definedType = new DefinedType
        {
            Id = definedTypeId,
            Guid = new Guid( Rock.SystemGuid.DefinedType.DOMAINS_SHARING_LOGINS ),
            Name = "Domains Sharing Logins",
            IsActive = true,
        };

        var definedValue = new DefinedValue
        {
            Id = definedValueId,
            Guid = Guid.NewGuid(),
            DefinedTypeId = definedTypeId,
            Value = domain,
            IsActive = true,
        };

        rockContext.Set<DefinedType>().Add( definedType );
        rockContext.Set<DefinedValue>().Add( definedValue );
    }

    /// <summary>
    /// Seeds a <see cref="PersonToken"/> row into the mocked context and
    /// returns the encrypted <c>rckipid</c> string the caller can pass to
    /// <see cref="PersonSessionService.ProcessImpersonationToken"/>.
    /// </summary>
    /// <remarks>
    /// The <see cref="PersonToken.Token"/> property has a private setter,
    /// so this helper uses reflection to stamp a generated token value.
    /// The encrypted form of that same value is what
    /// <see cref="PersonTokenService.GetByImpersonationToken"/> decrypts and
    /// matches against during the lookup.
    /// </remarks>
    private static string SeedPersonToken(
        RockContext rockContext,
        int personAliasId,
        int tokenId,
        Guid? tokenGuid = null,
        DateTime? expireDateTime = null,
        int? usageLimit = null,
        int timesUsed = 0,
        int? pageId = null )
    {
        var rawToken = Encryption.GenerateUniqueToken();
        var rckipid = Encryption.EncryptString( rawToken );

        var alias = rockContext.Set<PersonAlias>().SingleOrDefault( pa => pa.Id == personAliasId );

        var personToken = new PersonToken
        {
            Id = tokenId,
            Guid = tokenGuid ?? Guid.NewGuid(),
            PersonAliasId = personAliasId,
            PersonAlias = alias,
            ExpireDateTime = expireDateTime,
            UsageLimit = usageLimit,
            TimesUsed = timesUsed,
            PageId = pageId,
        };

        typeof( PersonToken )
            .GetProperty( nameof( PersonToken.Token ), BindingFlags.Public | BindingFlags.Instance )
            .SetValue( personToken, rawToken );

        rockContext.Set<PersonToken>().Add( personToken );

        return rckipid;
    }

    /// <summary>
    /// Publishes security settings to the cache that the service reads first.
    /// The test scope clears the cache when it is disposed.
    /// </summary>
    /// <param name="configure">Changes the default settings.</param>
    private static void SeedSecuritySettings( Action<Rock.Security.SecuritySettings> configure = null )
    {
        var settings = new SecuritySettingsService().SecuritySettings;

        // The mocked context has no roles, so the default entries hold null
        // roles that throw when the settings are read from the cache.
        settings.AccountProtectionProfileSecurityGroup.Clear();
        configure?.Invoke( settings );

        Rock.Web.Cache.RockCache.AddOrUpdate( SecuritySettingsService.SecuritySettingsCacheKey, settings );
    }

    private static void SeedSystemData( RockContext rockContext )
    {
        rockContext.Set<FieldType>().Add( new FieldType
        {
            Id = 1,
            Guid = SystemGuid.FieldType.TEXT.AsGuid(),
        } );
    }

#if NETFRAMEWORK

    /// <summary>
    /// Seeds the PIN authentication <see cref="EntityType"/> (identified by
    /// its SystemGuid) into the mocked context and returns its id.
    /// </summary>
    private static int SeedPinAuthenticationEntityType( Rock.Data.RockContext rockContext )
    {
        var entityType = new EntityType
        {
            Id = 9001,
            Guid = Rock.SystemGuid.EntityType.AUTHENTICATION_PIN.AsGuid(),
            Name = typeof( Rock.Security.Authentication.PINAuthentication ).FullName,
        };

        rockContext.Set<EntityType>().Add( entityType );

        return entityType.Id;
    }

    /// <summary>
    /// Seeds a <see cref="UserLogin"/> linked to a <see cref="Person"/>
    /// (with the supplied primary alias id) into the mocked
    /// <c>RockContext</c>. The navigation property is wired manually
    /// because mocked EF does not auto-load <c>Include</c>.
    /// </summary>
    private static void SeedUserLogin( Rock.Data.RockContext rockContext, int userLoginId, string userName, int personId, int primaryAliasId, bool isConfirmed = true, bool isLockedOut = false, int? entityTypeId = null )
    {
        var person = new Person
        {
            Id = personId,
            PrimaryAliasId = primaryAliasId,
        };

        // Default to a confirmed, non-locked-out login: a user holding a valid
        // legacy forms cookie is by definition confirmed, so the happy-path
        // tests exercise that state. The isConfirmed / isLockedOut overrides let
        // the refusal tests seed the states UpgradeLegacyTicket rejects.
        var userLogin = new UserLogin
        {
            Id = userLoginId,
            UserName = userName,
            PersonId = personId,
            Person = person,
            IsConfirmed = isConfirmed,
            IsLockedOut = isLockedOut,
            EntityTypeId = entityTypeId,
        };

        rockContext.Set<Person>().Add( person );
        rockContext.Set<UserLogin>().Add( userLogin );
    }

    /// <summary>
    /// Builds a synthetic legacy <c>FormsAuthenticationTicket</c> with the
    /// minimum fields the upgrade helper reads (<c>Name</c>,
    /// <c>IssueDate</c>, <c>IsPersistent</c>, <c>UserData</c>). Defaults
    /// to <c>isPersistent: true</c> so callers exercising the happy path
    /// do not have to opt in.
    /// </summary>
    private static System.Web.Security.FormsAuthenticationTicket BuildTicket( string name, DateTime issueDate, bool isImpersonated, bool isPersistent = true, bool isTwoFactorAuthenticated = false )
    {
        // The UserData JSON shape that Authorization.GetUserData
        // deserializes. Keys are PascalCase to match the AuthenticationTicketUserData
        // type the helper uses internally.
        var userData = $"{{\"IsImpersonated\":{( isImpersonated ? "true" : "false" )},\"IsTwoFactorAuthenticated\":{( isTwoFactorAuthenticated ? "true" : "false" )}}}";

        return BuildTicket( name, issueDate, userData, isPersistent );
    }

    /// <summary>
    /// Builds a synthetic legacy <c>FormsAuthenticationTicket</c> that holds the
    /// supplied <c>UserData</c>.
    /// </summary>
    private static System.Web.Security.FormsAuthenticationTicket BuildTicket( string name, DateTime issueDate, string userData, bool isPersistent = true )
    {
        return new System.Web.Security.FormsAuthenticationTicket(
            version: 1,
            name: name,
            issueDate: issueDate,
            expiration: issueDate.AddDays( 30 ),
            isPersistent: isPersistent,
            userData: userData,
            cookiePath: "/"
        );
    }

    /// <summary>
    /// Truncates a <see cref="DateTime"/> to whole seconds, mirroring the
    /// normalization the legacy upgrade path applies to the ticket's
    /// <c>IssueDate</c> before it becomes <c>PersonSession.IssuedDateTime</c>.
    /// </summary>
    private static DateTime TruncateToSecond( DateTime value )
    {
        return value.AddTicks( -( value.Ticks % TimeSpan.TicksPerSecond ) );
    }

    /// <summary>
    /// Builds a minimal <see cref="RockRequestContext"/> backed by the
    /// supplied response. The upgrade helper does not read the cookie
    /// from the request (it receives the ticket directly), so the
    /// request side can be empty.
    /// </summary>
    private static RockRequestContext BuildRequestContext( IRockResponseContext response )
    {
        return new RockRequestContext( response );
    }

#endif

    #endregion Test infrastructure
}
