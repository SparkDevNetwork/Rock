---
author: Daniel Hazelbaker
date_created: 2026-05-11
summary: >-
  Introduce a new PersonSession entity that becomes the authoritative record of
  an authenticated session, with the .ROCK cookie demoted to a pointer to a
  PersonSession row. Adds first-class tracking of step-up and MFA recency,
  persistence, and an AuthenticationStrength / AuthenticationRequirement pair
  that blocks and APIs can use to enforce policy.
contributors:
  - Jon Edmiston
---

# PersonSession as Session Authority

## Summary

Rock currently treats the `.ROCK` authentication cookie as the source of truth for an authenticated session. The cookie carries the user identity and a handful of flags, and the rest of the system reconstructs everything else (last activity, online status, etc.) by side-channels on `UserLogin`. This spec proposes a new `PersonSession` entity that becomes the authoritative record of a session. The cookie is reduced to a reference (a row pointer plus integrity bits) and the database row carries the lifecycle, recency, and policy data the platform needs to make authorization decisions.

The change unlocks step-up and MFA recency tracking, deterministic session expiration, and a clean policy hook (`AuthenticationStrength` and `AuthenticationRequirement`) that blocks can consume without rolling their own logic.

## Motivation

The triggering motivation is the parallel work to replace Rock's WebForms-based page rendering system with a Lava-based engine intended to run on both WebForms (today) and the in-progress .NET Core branch (tomorrow). That work surfaced a hard prerequisite: most of Rock's session and authorization state lives **inside** `RockPage.cs`, embedded directly in the page lifecycle rather than exposed through helpers that an external engine could call. Even lifting the logic into the new engine wholesale would not help, because the lifted code would still depend on `FormsAuthentication`, `FormsAuthenticationTicket`, `FormsAuthenticationModule`, and ASP.NET Session, none of which exist on .NET Core. The new rendering engine would inherit exactly the WebForms tie-in it was created to escape, defeating the point.

The path forward is to lift session state out of `RockPage` and into a first-class entity (`PersonSession`) with a service surface (`PersonSessionService`) that does not depend on any WebForms infrastructure. The new rendering engine consumes that surface today on WebForms; the .NET Core port consumes the same surface tomorrow. This spec is the foundation work that unblocks both.

Beyond that triggering prerequisite, several long-standing problems trace back to the cookie-as-authority model and get solved by the same change:

- **No notion of session recency.** "User authenticated with password 90 days ago and has clicked around since" looks identical to "user just typed their password". Blocks that should require recent (re-)authentication (giving history, profile edits, financial settings) have no platform-supplied way to ask the question.
- **MFA is invisible after the fact.** Rock cannot tell whether the current session ever involved a second factor, and so cannot enforce MFA-gated features after login.
- **Activity tracking is bolted on.** `UserLogin.LastActivityDateTime` and `UserLogin.IsOnLine` are updated on every page load via a bus task and then read in a handful of places. There is no clean separation between "user exists" and "user has an active session".
- **Persistent ("remember me") sessions are not modeled.** Cleanup behavior, expiration semantics, and revocation are all implicit.
- **Session events have nowhere to hang.** "Send an email when a new session starts on a new device" requires an event the platform does not currently fire.
- **Existing sessions can't be terminated.** The only way to kill an existing cookie session is with the emergency kill-switch that revokes all cookies.

Adopting an industry-standard session model lets the rest of the platform stop guessing at session state and gives blocks a single policy primitive to enforce.

## Requirements

- A new `PersonSession` entity MUST exist and MUST be the authoritative record for an authenticated session.
- The `.ROCK` cookie MUST be reduced to a reference to a `PersonSession` row. The cookie no longer carries authoritative session data.
- Existing `.ROCK` cookies SHOULD be upgraded transparently on first request after the rollout (no forced logout) by creating a `PersonSession` from the cookie's `UserLogin` name.
- The platform MUST expose an `AuthenticationStrength` value for the current request reflecting whether the session is unauthenticated, authenticated (stale), elevated (recent), or MFA (recent + second factor).
- The platform MUST expose a `MeetsRequirement(AuthenticationRequirement)` check on the request context.
- Step-up and MFA recency MUST be tracked as distinct timestamps on the session.
- Persistent ("remember me") sessions MUST be distinguishable from transient sessions and SHOULD have a longer cleanup horizon.
- Expired sessions MUST be retained (marked inactive, not deleted) so historical reporting and forensics still work. The Rock Cleanup job is responsible for marking them inactive when `ExpiresDateTime` is reached.
- API key authentication MUST continue to function for external callers without changes to the request shape (the existing `Authorization-Token` header and `?apikey=` query parameter remain valid). Internally, API-key requests participate in `PersonSession` via a long-lived find-or-create session per `UserLogin` with `CreationSource = ApiKey` (see "API key requests" under Design).
- JWT and OAuth bearer token authentication MUST NOT create a `PersonSession` and MUST NOT participate in activity tracking.
- `InteractionSession` MUST gain a nullable `PersonSessionId`, set from the current request's `PersonSession` when interactions are written, and the platform MUST keep the two in sync across login, logout, and impersonation events.
- Existing public methods MUST NOT change signatures. New behavior is added via new methods/overloads.

## Design

### Entity: `PersonSession`

Inherits from `Rock.Data.Model<PersonSession>` (gains the standard `Id`, `Guid`, audit columns, and `Foreign*` columns automatically) and implements `IHasAdditionalSettings` so impersonation-restore state and other future per-session metadata can be persisted as categorized JSON without schema sprawl.

| Column | Type | Nullable | Notes |
|---|---|---|---|
| `PersonAliasId` | int (FK PersonAlias) | No | Owner of the session. Standard Rock `PersonAlias` semantics apply: on Person merge, `PersonSession` rows are left pointing at their original alias (no fix-up). `PersonAlias` deletion is an admin-only direct-SQL operation requiring manual FK cleanup, not a supported runtime path; no cascade behavior is defined for it. |
| `UserLoginId` | int (FK UserLogin) | Yes | Null for impersonation tokens, passwordless flows, and other cases where there is no concrete `UserLogin`. The FK uses `ON DELETE SET NULL` so deleting a `UserLogin` (which is also how an API key gets revoked under the current Rock model) leaves the historical `PersonSession` row in place with `UserLoginId = null`, rather than cascading the deletion through all of the user's sessions. Deleting the login also ends its sessions; see "Deleting a `UserLogin`" below. |
| `IsActive` | bool | No | Set to `false` once `ExpiresDateTime` is reached or the session is manually revoked. Inactive sessions cannot be used for validation and do not appear in admin UI by default. |
| `IssuedDateTime` | datetime | No | When the session was created. Public setter on purpose so unit tests and legitimate backdating scenarios can write it. Unlike `InactiveDateTime`, it has no co-dependent column whose state could be corrupted by an inconsistent caller. |
| `InactiveDateTime` | datetime | Yes | When `IsActive` flipped to `false`. MUST be a private-set property, set automatically by the `PreSave` hook. The reason is to keep this column consistent with `IsActive`: a caller should never be able to set `IsActive = false` without an `InactiveDateTime`, or stamp an `InactiveDateTime` without flipping `IsActive`. The hook stamps the column only when `IsActive` is false and the column is still null. Reactivating a session is not a supported flow, and nothing clears the column if a row is reactivated. |
| `ExpiresDateTime` | datetime | Yes | Past this point the session is invalid. Rock Cleanup deactivates rows once exceeded. |
| `LastActivityDateTime` | datetime | No | Updated by the activity bus task. Throttled to once every ~5 minutes (existing `UserLogin` activity update runs every 2 minutes; the session update is intentionally cheaper). |
| `LastStepUpAuthenticationDateTime` | datetime | Yes | Last time the person successfully provided any credential (password, SMS, TOTP) during this session. |
| `LastMultiFactorAuthenticationDateTime` | datetime | Yes | Last time MFA happened. Only updated when MFA is used *concurrently*: password + TOTP in one flow qualifies, password followed by a TOTP-only prompt 10 minutes later does not. The user must re-enter the primary credential together with the second factor for this timestamp to advance. (Industry-standard semantics.) |
| `IsPersistent` | bool | No | `true` when the session was created from a "remember me" login. Drives cleanup horizon. |
| `InteractionDeviceTypeId` | int (FK InteractionDeviceType) | Yes | Captured at session creation for forensics and "new device" emails. `InteractionDeviceType` already stores the raw UA plus parsed `ClientType` (e.g. "Browser", "Mobile App"), `OperatingSystem`, and `Application` (browser name and version), and its rows are shared by all `Interaction` and `InteractionSession` rows for the same device, so storage cost is amortized and parsed device fields are available without re-parsing on read. Resolution uses the same find-or-create Interactions already use, `InteractionService.GetInteractionDeviceTypeId( application, operatingSystem, clientType, userAgent )`, which matches on the parsed (Application, OperatingSystem, ClientType) triple through a cache rather than on the raw UA string. Null is permitted: SignalR, server-side REST, and OIDC flows may not have a meaningful UA string, and the lookup returns null when the UA cannot be parsed into all three parts. The FK uses `WillCascadeOnDelete( false )` because `InteractionDeviceType` rows are shared infrastructure and MUST NOT be deleted by a session's lifecycle. Long-term retention inherits the same PII considerations that already apply to `InteractionDeviceType.DeviceTypeData`; a platform-wide PII / retention policy is out of scope for this spec. |
| `AuthenticationComponentId` | int (FK EntityType) | Yes | Component used for initial authentication. |
| `CreationSource` | enum `PersonSessionCreationSource` | No | How the session was created. Values: `Unknown` (safe default, should not be persisted in normal flows), `Component` (regular authentication via an `AuthenticationComponent`), `Impersonation` (admin-initiated impersonation, restorable to the impersonator's prior session), `UserToken` (user-facing token like an `rckipid` email link, not restorable), `ApiKey` (long-lived session tied to a `UserLogin` whose `ApiKey` property is set; reused across all requests from that key, see "API key requests" subsection), `Legacy` (created during legacy `FormsAuthenticationTicket` cookie upgrade; isolates the upgrade row from real `Component` sessions so the composite-key lookup in "Cookie upgrade path" cannot accidentally collide with a live session for the same user, see "Cookie upgrade path"). Drives `IsImpersonated()`, `GetImpersonatorSession()`, and `EndImpersonationAndRestore()` semantics on `PersonSessionService`. |
| `AdditionalSettingsJson` | nvarchar(max) | Yes | Backing store for `IHasAdditionalSettings`. Read and written exclusively through the standard `GetAdditionalSettingsOrNull<T>()` / `SetAdditionalSettings<T>(...)` extension methods, never touched directly. Per Rock's `IHasAdditionalSettings` convention, the JSON key for each settings type defaults to the POCO's short type name (`typeof(T).Name`); callers do not configure a key. Known consumers, both `internal` classes in `Rock.Security`: (1) `PersonSessionAdminImpersonationSettings`, present on sessions with `CreationSource = Impersonation`, carrying the impersonator's prior `PersonSession.Guid` (`ImpersonatorPersonSessionGuid`) AND the admin's prior browser-session id (`ImpersonatorInteractionSessionGuid`, which is the `InteractionSession.Guid` once that browser session has been tracked; the row may not exist yet) so `EndImpersonationAndRestore` can revert both; (2) `PersonSessionUserTokenSettings`, present on sessions with `CreationSource = UserToken`, carrying the originating `PersonToken.Guid` so per-request validation can re-check page-scope, expiration, and revocation against the source token. Consumer (2) is required: page-scope enforcement happens on every request while in a `UserToken` session, not just at session creation. Future per-session metadata (device fingerprint hints, channel-specific context, etc.) can be added as additional POCOs without a schema change. |

**Entity attributes and defaults.**
- `[RockDomain( "Security" )]`.
- `[CodeGenerateRest( CodeGenerateRestEndpoint.ReadOnly, DisableEntitySecurity = true )]` generates read-only v2 REST endpoints (`PersonSessionsController`). They are protected by REST endpoint security rather than per-row entity security. Session rows are security-sensitive, so this exposure should stay read-only and admin-restricted.
- New instances default to `IsActive = true` and `LastActivityDateTime = RockDateTime.Now`.
- The navigation property for `AuthenticationComponentId` is `AuthenticationComponentEntityType`.

**Schema and indexes.** The schema ships as the SQL migration `Rock.Data.Migrations/Migrations/Version 21.0/20260605214020_AddPersonSessionModel.cs`. Date columns are SQL `datetime`, not `datetime2`. Besides the standard foreign-key, audit-column and unique `IX_Guid` indexes, it creates:

| Index | Columns | Filter | Purpose |
|---|---|---|---|
| `IX_IsActive` | `IsActive` | none | Active-session queries. |
| `IX_LastActivityDateTime` | `LastActivityDateTime` | none | Active Users and Data Automation recency queries. |
| `IX_UserLoginId_ActiveApiKey` (unique) | `UserLoginId` | `UserLoginId IS NOT NULL AND CreationSource = 4 AND IsActive = 1` | At most one active `ApiKey` session per `UserLogin`. Guards the `FindOrCreateApiKeySession` race. |
| `IX_UserLoginId_IssuedDateTime` (unique) | `UserLoginId`, `IssuedDateTime` | `UserLoginId IS NOT NULL AND CreationSource = 5` | One `Legacy` row per upgraded ticket. Not filtered on `IsActive`, so a signed-out legacy ticket cannot create a second row. Guards the `FindOrCreateLegacyUpgradeSession` race. |

The filter values `4` and `5` are the `ApiKey` and `Legacy` enum values, so those enum values MUST NOT change. The migration renames the earlier development names `IX_ApiKey_UserLoginId` and `IX_Legacy_UserLoginId_IssuedDateTime` if it finds them. `Component`, `Impersonation` and `UserToken` sessions deliberately have no uniqueness constraint. The migration also adds `InteractionSession.PersonSessionId` with a foreign key that does not cascade. Its index, `IX_PersonSessionId`, is added by the run-once job `PostV21AddInteractionSessionPersonSessionIdIndex` at 2 AM, because building it on a large `InteractionSession` table would hold up the update.

### Method: `GetAuthenticationStrength()`

Returns an `AuthenticationStrength` value derived from the session's recency timestamps. The thresholds themselves come from `PersonSessionService` (see below) so the entity stays free of time-dependent constants. The mapping:

```
NotAuthenticated   no PersonSession or IsActive == false
Authenticated      session valid but neither step-up nor MFA is recent enough
Elevated           LastStepUpAuthenticationDateTime >= GetElevatedAuthenticationThreshold()
MultiFactor        LastMultiFactorAuthenticationDateTime >= GetMultiFactorAuthenticationThreshold()
```

`MultiFactor` takes precedence over `Elevated` when both windows are satisfied; the strength reported is the strongest one that applies.

The `no PersonSession` row in the mapping describes the *conceptual* state; `GetAuthenticationStrength()` is an instance method on `PersonSession`, so a null receiver is impossible at the call site. Callers reasoning about a possibly-null session use the null-conditional pattern: `RockRequestContext.PersonSession?.GetAuthenticationStrength() ?? AuthenticationStrength.NotAuthenticated`. The entity method itself returns `NotAuthenticated` only for the `IsActive == false` branch. `RockRequestContext.MeetsRequirement(...)` handles the same null case internally (returns false when the underlying session is null), so policy-style callers do not have to repeat the null-conditional plumbing.

### Service: `PersonSessionService`

Exposes the recency thresholds used by `GetAuthenticationStrength()` and by any caller that wants to filter sessions or evaluate a `MeetsRequirement` check inside an EF query. Both methods are `static` so the `PersonSession` entity can call them from `GetAuthenticationStrength()` without holding a service instance, and so callers inside an EF expression do not have to allocate a service just to compose a `Where` clause. The window constants are pure values with no per-instance state, which makes `static` the right access pattern:

```csharp
public static DateTime GetElevatedAuthenticationThreshold()
    => RockDateTime.Now.AddMinutes( -ElevatedWindowMinutes );

public static DateTime GetMultiFactorAuthenticationThreshold()
    => RockDateTime.Now.AddMinutes( -MultiFactorWindowMinutes );
```

**Defaults (v1):**

| Window | Value | Source |
|---|---|---|
| `ElevatedWindowMinutes` | 30 | `private const int` on the service. |
| `MultiFactorWindowMinutes` | 60 | `private const int` on the service. |

Defaults reflect industry practice for admin/operational tools (GitHub sudo mode, Microsoft elevated session, Auth0 step-up). The MFA window is intentionally longer than the step-up window because passing a second factor is a stronger identity signal and warrants more grace before re-prompting.

**Why methods return a threshold `DateTime` (not the raw int):**

- Callers compare with a single semantic: `if ( session.LastStepUpAuthenticationDateTime >= threshold )`. No minute/hour unit confusion at the call site.
- The expression composes naturally inside EF: `query.Where( s => s.LastStepUpAuthenticationDateTime >= threshold )`.
- A future migration from `private const int` to a system setting is a one-line change inside the service. Call sites do not change.
- A single call yields one consistent `RockDateTime.Now` reference. Callers evaluating strength against multiple timestamps in the same pass are not subject to drift mid-evaluation.

The raw window values stay private. If a future UI needs to display "session expires in N minutes", a separate accessor can be added at that point. Do not expose preemptively.

**Request resolution helper.** The service exposes a single read-side seam for the cookie lifecycle. `Application_BeginRequest` in `Global.asax.cs` installs a lazy factory on `RockRequestContext` that calls it the first time the request's session or identity is read (see "Lazy, pipeline-agnostic resolution" and "Auth pipeline integration during the dual-reader window"). Every other caller reaches session state through `RockRequestContext.PersonSession` and never needs this method directly.

```csharp
// Public + [RockInternal] because Global.asax.cs (RockWeb) calls it across the
// assembly boundary, but plugins should reach session state through
// RockRequestContext.PersonSession rather than invoking this directly.
[RockInternal( "21.0", keepInternalForever: true )]
public PersonSession ResolveSessionForRequest( RockRequestContext context );
```

`ResolveSessionForRequest` owns the full read-side cookie lifecycle, in this order:

1. Read the cookie from `RockRequestContext`. An empty cookie returns null with no database query. A legacy-format cookie is left alone for the legacy upgrade path.
2. Decode it through the internal `TryDecodeCookie` helper, which returns the parsed payload plus decryption metadata. A value that does not decode (legacy format, tampered, or written by another Rock site sharing the cookie domain) returns null and is NOT cleared on the response: this method cannot tell a legacy ticket from garbage, and clearing could sign the person out of another site under Domains Sharing Logins. Develop behaved the same way.
3. Reject a cookie whose `iat` is older than the auth cookie timeout (`FormsAuthentication.Timeout`, 30 days by default). The cookie is expired via `RockRequestContext` and null is returned without touching the session row. This is the server-side bound on cookie age. Sessions with no `ExpiresDateTime` would otherwise never end on the server, so a non-persistent login or a copied cookie value would keep working until sign-out. Because cookies are reissued at half the timeout, only a cookie left unused for the whole timeout stops working, the same as the legacy ticket expiration.
4. Load the `PersonSession` by Guid, eager-loading `UserLogin` and `PersonAlias.Person`. A missing, inactive or expired session gets its cookie expired and null is returned. The row is NOT marked inactive here; the Rock Cleanup job does that for expired rows.
5. Enforce the `RejectAuthenticationCookiesIssuedBefore` kill switch against `PersonSession.IssuedDateTime`, but only when the configured threshold is not in the future. On a hit, the session is marked inactive and saved (so `InactiveDateTime` stamps in `PreSave`), the cookie is expired, and null is returned.
6. **Enforce the session's `UserLogin` account state.** A session whose `UserLogin` is locked out, no longer confirmed or deleted is signed out on the spot through the `SignOut` seam (mark inactive, clear the cookie, clear the request identity), and null is returned. An `Impersonation` session has no `UserLogin` of its own, so it is signed out the same way when the admin who started it could no longer use their own session (missing, inactive, expired, or its login fails this same check). Nested impersonations are followed back to the original sign-in. This adds one query on the unique `Guid` index per level, and only on impersonated requests. A `UserToken` session is signed out the same way when its `PersonToken` was deleted or has expired, which adds one query for those sessions only. Both kinds of impersonated session are signed out when the person's Account Protection Profile no longer allows tokens. Checking this here rather than only on page loads makes it apply to file handlers, webhooks and RealTime connections too.
7. Apply the reissue triggers (half-life, `OldDataEncryptionKey{n}` decryption, older payload `v`). On a trigger it calls `SetAuthCookie` to emit the fresh cookie. Reissue is best effort: a write that cannot land (a late read after the response started, or an OWIN response that cannot take a `Set-Cookie`) is caught and logged to the exception log, and never discards the resolved session.
8. Return the resolved session.

**Callers MUST NOT duplicate any of this logic.** Putting the whole read-side lifecycle behind one method keeps the auth pipeline hooks thin, and means future changes to the cookie format, validation rules, or reissue policy land in one place.

The locked-out / unconfirmed check lives here (rather than only in `RockPage` as it did historically) so it applies uniformly to every cookie-authenticated request: WebForms page loads, Obsidian block actions, and cookie-bearing Mobile / TV / REST requests alike.

**Deleting a `UserLogin`.** Deleting a login is a common way to revoke access, so it MUST end every session that was started with it, on every device. Two pieces do this:

- `ResolveSessionForRequest` (step 6) is the security check. Only `Impersonation` and `UserToken` sessions are ever created without a `UserLogin`, so any other session with a null `UserLoginId` belongs to a deleted login and is signed out. This covers every way a login can be removed, including direct SQL.
- The `UserLogin` save hook marks the login's active sessions inactive in `PreSave`, so the data is accurate as soon as the login is deleted. It loads them into the same `RockContext`, which saves them in the same transaction as the delete. It calls `PersonSession.MarkInactive()` rather than only setting `IsActive`, because the session's own save hook may already have run, and it clears `UserLoginId` itself, because EF6 refuses to update a row that points at an entity being deleted. It cannot run in `PostSave`, because the delete has cleared `UserLoginId` by then.

**`SignOut` seam.** `PersonSessionService.SignOut( RockRequestContext )` (public, `[RockInternal( "21.0", keepInternalForever: true )]`) is the single logout entry point; no `FormsAuthentication.SignOut` callers remain in core. It marks the current `PersonSession` inactive (re-loading it by Guid on the service's own context so the change can be saved) and, for an impersonation, the session of each admin behind it, because the browser holds no other cookie that could sign them out. It clears the `.ROCK` cookie (and the unsecured check-in identifier cookie), and detaches the session and identity from the request context (`SetPersonSession( null )`, `SetCurrentIdentity( null, null )`) so the remainder of the request observes the anonymous state. Cookie deletion uses the domain recorded in the `{name}_DOMAIN` breadcrumb cookie rather than recomputing it. It deliberately does NOT regenerate the browser-session identifier; that stays the caller's choice (an explicit logout regenerates, while an MFA bounce-out that expects an immediate re-login keeps the trail). A private overload takes an explicit session so `ResolveSessionForRequest` can sign out a session it has resolved but not yet attached to the context.

**Impersonation helpers (sketch).** Impersonation queries split between the entity (when no database collaborator is needed) and the service (when one is). Callers MUST NOT read impersonation state directly from `PersonSession.AdditionalSettingsJson` (or any other raw field); they go through one of these helpers:

```csharp
// On the PersonSession entity: pure read of CreationSource, no database.
public bool IsImpersonated();

// On PersonSessionService: require RockContext access.
public PersonSession GetImpersonatorSession( PersonSession session );  // null if not admin-impersonation
internal PersonSession EndImpersonationAndRestore( PersonSession session, RockRequestContext requestContext );  // admin-impersonation only; marks current inactive, re-points the browser-session id at the admin's prior id (regenerates it if none was stored), writes the restored auth cookie, attaches the restored session to the request, and returns it; null if the prior PersonSession row is missing, in which case it also expires the cookie and clears the request identity; throws on a non-Impersonation CreationSource
internal ImpersonationProcessResult ProcessImpersonationToken( string rckipidToken, RockRequestContext requestContext, int? currentPageId = null );  // pattern B entry point (page-scope enforced when a page context is supplied)
internal UserTokenRevalidationResult RevalidateUserTokenSession( RockRequestContext requestContext, int? currentPageId );  // per-request page-scope / expiration / revocation re-check for an active UserToken session
```

`EndImpersonationAndRestore` and `ProcessImpersonationToken` each take the `RockRequestContext` so they can re-point the browser-session identifier, write the reissued cookie, and update the request's cached session in place (they do more than the original sketch implied; see "Impersonation: two distinct cases"). The admin-impersonation *start* is orchestrated by a separate `public static void PersonSessionService.ImpersonatePerson( RockRequestContext, int targetPersonAliasId )`, marked `[RockInternal( "21.0", keepInternalForever: true )]`. It was made public for the WebForms Person Bio block; the caller is now the Obsidian Person Bio block's `GetImpersonationUrl` action (`Rock.Blocks/Crm/PersonDetail/Bio.cs`). `RevalidateUserTokenSession` is the named implementation of the per-request `UserToken` re-check described under "User-token impersonation"; its result type is documented under "Result types."

`IsImpersonated()` lives on the entity because it is a pure check of `CreationSource` (both `Impersonation` and `UserToken` qualify), no service collaborator is needed, and putting it on the instance gives callers a fluent `session.IsImpersonated()` shape that does not even allocate a service. `GetImpersonatorSession` needs a `RockContext` to load another `PersonSession` row by Guid, `EndImpersonationAndRestore` writes (marks the current session inactive and resolves the restore reference), and `ProcessImpersonationToken` performs multiple reads and writes. All three stay on `PersonSessionService`.

`EndImpersonationAndRestore` and `ProcessImpersonationToken` are `internal` because ending impersonation and processing a token are not plugin extension points; only core code drives those state transitions. `IsImpersonated()` and `GetImpersonatorSession` remain `public` because they are read-only and legitimately useful to plugins, blocks, and Lava. (The admin-impersonation *start* orchestrator `ImpersonatePerson` is the one exception to the "internal" rule: it is `public` + `[RockInternal]` rather than `internal`. It was made public when the WebForms Person Bio block in RockWeb, whose runtime-generated assembly name cannot be granted `InternalsVisibleTo`, called it. `[RockInternal]` keeps it out of the documented public surface.)

See the "Impersonation: two distinct cases" subsection below for what each helper does in each impersonation flow. Keeping the database-touching helpers on the service preserves the cookie payload as a black box. If the cookie container or payload format ever changes in the future, only those methods change; callers don't.

### Enums

All three enums live in the `Rock.Enums.Security` namespace (`Rock.Enums/Security/`) and carry explicit numeric values.

#### `AuthenticationStrength` (Rock.Enums.Security)

```
NotAuthenticated = 0   safe default; rarely returned because the session would be null
Authenticated    = 1   authenticated, but not recently
Elevated         = 2   (re-)authenticated recently
MultiFactor      = 3   (re-)authenticated recently with MFA
```

#### `AuthenticationRequirement` (Rock.Enums.Security)

```
Elevated    = 0   caller requires a recent (re-)authentication
MultiFactor = 1   caller requires a recent MFA event
```

Two enums (rather than one shared enum) so the requirement set can grow independently of the strength set. A future `TrustedNetwork` requirement, for example, would let a block say "show giving history if the session meets `Elevated` OR the request is on a trusted network", without contaminating the strength enum, which describes only what the session itself can attest to. (Industry-standard split.)

#### `PersonSessionCreationSource` (Rock.Enums.Security)

Backs the `PersonSession.CreationSource` column. Drives the `IsImpersonated()` semantics on the `PersonSession` entity and the `GetImpersonatorSession()` / `EndImpersonationAndRestore()` semantics on `PersonSessionService`, and is the discriminator used by the legacy-cookie composite-key lookup under "Cookie upgrade path."

```
Unknown       = 0   safe default; should not be persisted in normal flows
Component     = 1   regular authentication via an AuthenticationComponent
Impersonation = 2   admin-initiated impersonation, restorable to the impersonator's prior session
UserToken     = 3   user-facing token (e.g. rckipid email link), not restorable
ApiKey        = 4   long-lived session tied to a UserLogin whose ApiKey property is set
Legacy        = 5   created during the FormsAuthenticationTicket cookie upgrade
```

The `ApiKey` (4) and `Legacy` (5) values are hard-coded in the filtered unique indexes (see "Schema and indexes").

Notes on specific values:

- `Component` covers every standard authentication flow: web login, mobile login, TV login, Auth0, and any other `IExternalRedirectAuthentication` provider. The component that authenticated the session is recorded on `PersonSession.AuthenticationComponentId`.
- `ApiKey` sessions are reused across requests for the same `UserLogin.ApiKey`. See "API key requests" under Design. `ExpiresDateTime` is null on these rows.
- `Legacy` is created exclusively by the upgrade path defined under "Cookie upgrade path." The value isolates upgrade rows from real `Component` sessions so the composite-key lookup `(UserLoginId, IssuedDateTime, CreationSource = Legacy)` cannot collide with a live session for the same user. `Legacy` is NOT deprecated alongside the upgrade code itself: when the migration helpers are removed (`RockObsolete( "21.0" )`, expected removal around v23), historical rows with `CreationSource = Legacy` remain queryable and continue to report their origin correctly.
- `Unknown` exists as a safe default so the column never has to be nullable, but no normal code path produces this value.

### Result types

#### `ImpersonationProcessResult` (internal)

Return type for `PersonSessionService.ProcessImpersonationToken`. A small POCO, not an enum; the value carries both the resulting session reference and the redirect signal in one shape so callers do not have to fetch one and infer the other.

```csharp
internal class ImpersonationProcessResult
{
    /// <summary>
    /// True if the caller MUST redirect to a URL without the rckipid query parameter.
    /// Set for every rule defined in the ProcessImpersonationToken matrix (1 through 5),
    /// including the failure case where the token did not resolve to a valid session.
    /// The flag is explicit rather than implicit ("always true") so future code paths
    /// that do not require redirect (AJAX, server-side fixtures) can produce a result
    /// with IsRedirectRequired = false without breaking the contract.
    /// </summary>
    public bool IsRedirectRequired { get; set; }

    /// <summary>
    /// The PersonSession the request is associated with after processing.
    /// Null if the request is now anonymous (e.g., the token was invalid and there was
    /// no other auth context). Callers can also fetch the current session from
    /// RockRequestContext; this property is exposed primarily for audit / test convenience.
    /// </summary>
    public PersonSession Session { get; set; }
}
```

The type is `internal` for the same reason the methods that return it are `internal`: starting impersonation is a core-only operation, and the result shape should be free to evolve without a breaking-change cost on plugins.

#### `UserTokenRevalidationResult` (internal)

Return type for `PersonSessionService.RevalidateUserTokenSession`, the per-request re-check that runs on every page load while a `UserToken` session is active (see "User-token impersonation"). A small sentinel enum rather than a bool so a future outcome (e.g. "user must re-authenticate") can be added without changing call sites. `internal` for the same evolvability reason as the methods that return it.

```
Ok               No active UserToken session on the request (the common case), OR the source
                 PersonToken is still valid and in scope. Continue with the request as normal.
SessionRevoked   The source PersonToken has been deleted (the revocation signal) or has passed
                 its ExpireDateTime since the session was created, or the session has no token
                 settings at all. The session has been marked inactive and the cookie expired;
                 the caller treats the request as anonymous from here on.
PageScopeMiss    The source PersonToken is page-scoped and the current request targets a
                 different page. The session has been ended, exactly as for SessionRevoked,
                 and the requested page loads anonymously. (An earlier design kept the session
                 and refused the page, but that sent the browser to the login page, which is
                 also outside the token's scope, so it looped.) A null currentPageId (REST and
                 control API calls made from the in-scope page) is not scope-checked.
```

The callers are `RockPage` (page loads; it reloads the page on either failure), `AuthenticateAttribute.TryAuthenticateFromCurrentPrincipal` (REST, no page id), and `BlockActionsController` (block actions, with the block's page id).

Note on `UsageLimit`: it is checked when a token *establishes* a new session (in `ProcessImpersonationToken`), NOT on the per-request re-check; an already-established session is not re-consumed on every page load. The per-request hook checks page-scope, expiration, and revocation (token deletion is the revocation signal).

### `RockRequestContext` integration

`RockRequestContext` gains:

- A property exposing the current `PersonSession` (nullable). This property IS the per-request cache: the session is resolved once per request (see "Lazy, pipeline-agnostic resolution" below) and held there for the duration of the request. There is intentionally no separate `PersonSessionCache` entity cache; cross-request caching would add complexity (invalidation on session deactivation, web-farm consistency) without obvious benefit, since per-request resolution is cheap once the cookie has been decoded. Anonymous requests and JWT / OIDC bearer-token requests legitimately have no `PersonSession`, so consumers MUST handle null.
- A `MeetsRequirement(AuthenticationRequirement)` method that returns a bool. Centralizing this here means blocks stop rolling custom recency checks and the policy can evolve in one place. It reads `PersonSession?.GetAuthenticationStrength() ?? NotAuthenticated` internally, so it is safe on an anonymous request. As built, no core block reads it yet: it is the plugin-facing API that the obsolete `UserLogin.IsTwoFactorAuthenticated` points to (and calls). The Account Protection Profile two-factor check in `RockPage` deliberately uses `PersonSession.IsAccountProtectionTwoFactorRequirementSatisfied()` ("ever completed MFA") instead of the 60 minute MultiFactor window.

**Identity-resolution model (added during implementation).** Making `PersonSession` the authority forced a companion change to how the current identity is resolved and exposed. This was not spelled out in the original design but is now part of the delivered shape.

The gist: the current person is resolved from the *session* rather than from the *login*, and both WebForms and Obsidian read it from one place (`RockRequestContext`). The load-bearing reason is that a session can identify a person without a `UserLogin`. `UserToken` and `Impersonation` sessions point at a `PersonAlias.Person` but often have no `UserLogin` at all, so the old "`CurrentPerson` is just `CurrentUser?.Person`" derivation would return null for exactly those sessions.

Concretely:

- **Identity derives from the session.** Unless a caller set the identity explicitly, `CurrentPerson` is `PersonSession?.PersonAlias?.Person` and `CurrentUser` is `PersonSession?.UserLogin`, so a session with no `UserLogin` still resolves a person. The cookie path never calls a setter; reading any of the three properties triggers resolution.
- **Explicit identity for non-cookie paths.** Paths that authenticate some other way set the identity with `SetCurrentIdentity( Person, UserLogin )`, which takes precedence over the derived values. Callers are the REST `AuthenticateAttribute` (API key, JWT, OIDC), the upload handlers' API key fallback (through `PersonSessionService.SignInWithApiKey`), and SignalR's `AspNetEngine.ClientConnectedAsync`.
- **Setter entry points.** `SetCurrentIdentity`, `SetPersonSession` and `SetPersonSessionFactory` are `public` and marked `[RockInternal( "21.0", true )]`. They are public because RockWeb's runtime-generated assembly name cannot be granted `InternalsVisibleTo`. `RockPage` does not call them itself; sign-in, sign-out and impersonation go through `PersonSessionService`, which calls `SetPersonSession`.
- **Ambient consumers see it too.** For managed requests, the identity is also written into `HttpContext.Items["CurrentPerson"]` / `["CurrentUser"]` from the Global.asax hook as a compatibility shim (see below). Audit-column stamping reads `RockRequestContext` first.
- **`RockPage` becomes a proxy.** `RockPage.CurrentUser` / `CurrentPerson` (and `CurrentPersonId` / `CurrentPersonAlias` / `CurrentPersonAliasId`) are thin proxies over `RockRequestContext`, so WebForms and Obsidian resolve the same identity from the same source.
- **Consequent deprecations** (beyond the "Deprecations and removals" table): `UserLoginService.GetCurrentUser*` and `UserLogin.GetCurrentUserName` are `[Obsolete]` `[RockObsolete( "21.0" )]`, superseded by reading identity from `RockRequestContext`.

**Lazy, pipeline-agnostic resolution.** An eager "resolve at `Application_PostMapRequestHandler`" model only runs for *managed* requests. OWIN-terminated requests never reach that event, so SignalR (`/rock-rt`), OIDC, and plugin OWIN endpoints would have had no identity even with a valid `.ROCK` session. Resolution is therefore a **lazily-initialized factory**:

1. `Application_BeginRequest` runs for every request, managed and OWIN. It installs a factory through `SetPersonSessionFactory( Func<PersonSession> )` that calls `PersonSessionService.ResolveSessionForRequest`.
2. `PersonSession`, `CurrentPerson` and `CurrentUser` resolve from the factory once, on first read. A request that never reads identity (most static assets) never queries the database.
3. `Application_PostAuthenticateRequest` runs the legacy cookie upgrade (see "Cookie upgrade path"). When it upgrades a ticket, it calls `SetPersonSession` explicitly, which takes precedence over the factory. The upgrade is NOT folded into the factory.
4. `Application_PostMapRequestHandler` reads `PersonSession` for managed requests to trigger resolution early, then applies the managed-only side effects: `Context.User` and `HttpContext.Items`. It still returns early when `Context.Handler == null` (static files), but that gate now only skips this eager touch and those writes; resolution itself is unaffected.

The factory runs the **full, side-effecting** resolution, so it both resolves *and* invalidates (reissue, kill-switch mark-inactive, locked-out sign-out) on any request type. This is what lets OWIN requests invalidate a bad session, not just fail closed.

`RockRequestContextAccessor.Current` stays correct across pipeline steps because `RockGateway.Init` installs an `HttpApplication.OnExecuteRequestStep` callback that re-seats the request context at each step. Rolling back this model therefore involves `RockGateway` and the `RockRequestContext` attach/detach logic as well as `Global.asax.cs`.

**The principal (`Context.User`) is a managed-pipeline convenience, not the source of truth.** For managed requests, the pipeline populates `Context.User` with a `GenericPrincipal( GenericIdentity( UserLogin.UserName ) )`, so framework and plugin readers of `HttpContext.Current.User` / `Thread.CurrentPrincipal` keep working. This principal is deliberately **incomplete**: it is written only when the session has a backing `UserLogin`, so `Impersonation` and `UserToken` sessions get *no* principal. Core code therefore MUST read identity from `RockRequestContext`, never from the principal. The `Context.User` writes carry an engineering note marking them as legacy compatibility code, to be removed in a future major version.

Migrated off the principal: the upload handler (`FileUploader.ashx`) and the REST cookie path, `AuthenticateAttribute.TryAuthenticateFromCurrentPrincipal`. Despite its name, that method now reads `RockRequestContext.PersonSession`. It re-validates `UserToken` sessions on every REST call without a page-scope check (REST has no page), and it refuses PIN logins. The remaining principal readers are the Mobile and TV launch packets and the obsolete `UserLogin.GetCurrentUserName`. Readers that legitimately stay on a principal read a *different* one: the REST OAuth path (`TryAuthenticateFromOidcToken`) reads the OWIN bearer identity's claims, and `RealTimeHub` reads the SignalR connection's injected `rock:person` claim. Verified during the audit: no `web.config` `<authorization>` rules and no `[Authorize]` filters gate on the principal, and `FormsAuthenticationModule` is inert against the new `.ROCK` cookie (it is not a forms ticket).

**`RockRequestContext` is the read source for the current person; `HttpContext.Items["CurrentPerson"/"CurrentUser"]` is a compatibility shim.** `Items["CurrentPerson"]` was historically a second ambient store read directly by about 20 core sites. Because identity now resolves lazily and OWIN requests never write `Items`, the two could diverge. Every core reader therefore reads `RockRequestContextAccessor.Current?.CurrentPerson` first. Two core readers keep `Items` as a last-resort fallback when no request context exists (for example a plugin that still writes `Items` directly): `DbContext.GetCurrentPersonAliasId` (audit stamping) and the `SetAttributeToCurrentPerson` workflow action. The writes to `Items` happen in `Application_PostMapRequestHandler`, which runs before `AuthenticateAttribute`, so API key, JWT and OIDC identities are never mirrored into `Items`. The writes are retained for plugins that read them directly and are removable in a future major version.

### Session lifecycle

```mermaid
stateDiagram-v2
    [*] --> Created: login (or cookie upgrade)
    Created --> Active: first request observed
    Active --> Active: LastActivityDateTime updated (≤ every 5 min)
    Active --> Elevated: step-up authentication
    Active --> MFA: concurrent MFA authentication
    Elevated --> MFA: concurrent MFA authentication
    Elevated --> Active: recency window expires
    MFA --> Active: recency window expires
    Active --> Inactive: logout, ExpiresDateTime reached, or manual revoke
    Inactive --> [*]
```

`Inactive` rows are retained for history. They are never deleted by Rock Cleanup.

### Central creation path

All session creation MUST flow through `PersonSessionService`. Direct construction of `PersonSession` rows outside the service is prohibited. The service surface exposes one entry point per creation flow because the required inputs diverge enough between flows that a single options POCO would carry illegal-state combinations (e.g. `OriginatingTokenGuid` set on a `Component` flow). Naming reflects whether the method saves:

- **`Start*Session` methods populate but do not save.** They return a fully-initialized `PersonSession` entity. The caller is responsible for `rockContext.PersonSessions.Add(...)` and `rockContext.SaveChanges()`. This is what allows session creation to participate in a larger transaction (e.g. admin impersonation also writes `HistoryLogin` in the same logical operation).
- **`SignInWithSession` completes an interactive sign-in.** It saves the session, writes the cookie, attaches the session to the request, ends any other session the browser carried, and regenerates the browser-session id when the person changes. The Login, Account Entry, Phone Number Identification and Attendance Self Entry blocks and the obsolete `Authorization.SetAuthCookie` all use it, so none of them leaves the replaced session active.
- **`FindOrCreate*Session` methods save when they create.** Their canonical callers are single, well-known paths (API key sign-in, the legacy-cookie upgrade hook, the Mobile / TV login helpers) that have no natural coupling with other writes. Auto-saving inside these methods keeps any race handling self-contained.

**Race handling.** `FindOrCreateApiKeySession` and `FindOrCreateLegacyUpgradeSession` look for an existing row, insert one if none is found, and on a SQL unique-constraint violation (error 2601 or 2627) detach the failed insert and look again. The guards are the filtered unique indexes `IX_UserLoginId_ActiveApiKey` and `IX_UserLoginId_IssuedDateTime` (see "Schema and indexes"). This is a plain insert-and-retry, not the InteractionService SQL upsert. `FindOrCreateDeviceComponentSession` has no unique key and no race handling; concurrent `Component` sessions per `UserLogin` are legitimate.

```csharp
// Populate-but-don't-save creation flows. Caller commits.
// StartComponentSession is public + [RockInternal] (not internal) because the
// WebForms AttendanceSelfEntry block in RockWeb calls it across the assembly
// boundary; it reverts to internal once that block is converted to Obsidian.
[RockInternal( "21.0", keepInternalForever: true )]
public   PersonSession StartComponentSession( RockRequestContext requestContext, int personAliasId, int userLoginId, int authComponentEntityTypeId, bool isPersistent, DateTime? mfaRecency = null );  // refuses PIN components; stamps LastStepUpAuthenticationDateTime = now
internal PersonSession StartImpersonationSession( RockRequestContext requestContext, int targetPersonAliasId, PersonSession impersonatorSession, Guid impersonatorBrowserSessionId );  // also regenerates the browser-session id
internal PersonSession StartUserTokenSession( RockRequestContext requestContext, int targetPersonAliasId, PersonToken token );

// Find-or-create flows. Save internally when a create is needed.
internal PersonSession FindOrCreateApiKeySession( RockRequestContext requestContext, UserLogin userLogin );
internal PersonSession FindOrCreateDeviceComponentSession( RockRequestContext requestContext, UserLogin userLogin );  // Mobile / TV device login (see "Mobile and TV device authentication")
internal PersonSession FindOrCreateLegacyUpgradeSession( RockRequestContext requestContext, int userLoginId, DateTime ticketIssueDate );
internal PersonSession FindOrCreateLegacyUpgradeSession( RockRequestContext requestContext, int userLoginId, DateTime ticketIssueDate, bool isTwoFactorAuthenticated );

// API key sign-in, shared by AuthenticateAttribute and the RockWeb upload handlers.
// Public + [RockInternal( "21.0", keepInternalForever: true )] because RockWeb calls them.
public UserLogin     GetApiKeyUserLogin( string apiKey );                                       // null for unknown, unconfirmed, locked-out, or revoked REST keys
public PersonSession SignInWithApiKey( RockRequestContext requestContext, UserLogin userLogin );  // sets identity, find-or-creates the ApiKey session, fires activity

// Backs only the obsolete Authorization.SetAuthCookie. [Obsolete] + [RockObsolete( "21.0" )] from day one
// so new core code does not call it.
internal PersonSession StartSessionForUserName( RockRequestContext requestContext, string userName, bool isPersistent, bool isTwoFactorAuthenticated );

// Cookie production (orthogonal to creation). Plain public, no [RockInternal].
public string GetCookieValue( PersonSession session );                                // opaque encrypted cookie value
public void   SetAuthCookie( PersonSession session, RockRequestContext context );    // attaches cookie via context
```

Every `Start*` and `FindOrCreate*` method takes the current `RockRequestContext` (or `null` when no request is in scope, e.g. a background job or a server-side test) as its first parameter. `PopulateNewSession` uses it to resolve the request's User-Agent to an `InteractionDeviceType` and stamp `InteractionDeviceTypeId`; a null context simply leaves that FK null. `FindOrCreateDeviceComponentSession` is the dedicated Mobile / TV entry point that was not in the original design sketch. It reuses only the session the request resolved from the cookie the device itself presented (`RockRequestContext.PersonSession`), whatever its `CreationSource` (a `Legacy` session included), when that session belongs to the same `UserLogin`. It never does a `UserLogin`-wide lookup, because web and devices share the same `UserLogin` and a wide lookup would reuse another client's session. When the presented session belongs to a different `UserLogin`, it is marked inactive. Otherwise a new persistent `Component` session is built via `StartComponentSession` and saved. The obsolete `Authorization.GetSimpleAuthCookie` also calls it.

All `Start*` and `FindOrCreate*` methods delegate to a private `PopulateNewSession( requestContext, personAliasId, creationSource )` helper that owns the shared invariants: `IsActive = true`, `IssuedDateTime` and `LastActivityDateTime` stamped to `RockDateTime.Now`, and the `InteractionDeviceTypeId` lookup. Audit columns are stamped by the normal `Model<T>` save path, not here. Callers that need a different `IssuedDateTime` (the legacy upgrade) overwrite it after the call. This is the structural seam for any future cross-cutting validation.

Downstream events (new-device email, audit logging, anomaly detection) are intended to fire from a `PersonSession.PostSave` seam rather than from the creation methods themselves, so that:

1. Events fire **only on successful commit**, not on object construction. A caller that builds a session and then rolls back the transaction does not trigger spurious notifications.
2. Events fire **regardless of which entry point built the session**. A new code path that calls `StartComponentSession` later inherits the same downstream behavior without re-registering.

**As built:** none of those downstream events are in scope for this spec (see "Out of Scope", where new-session notification email is explicitly excluded), so no `PostSave` hook was added. The `SaveHook` on `PersonSession` implements only the `PreSave` invariant (stamping `InactiveDateTime` when `IsActive` flips false). The `PostSave` seam is a documented extension point for when the first concrete subscriber lands, not existing code.

`SetAuthCookie` internally calls `GetCookieValue` and writes the cookie through `RockRequestContext`, which abstracts the HTTP response. `GetCookieValue` MUST NOT touch `HttpContext` directly; it returns a pure opaque string suitable for any caller (browser cookie, device token, test fixture). The architectural rule applies to all helpers on `PersonSessionService`: no direct `HttpContext` access. Cookie/HTTP work routes through `RockRequestContext`. The reason is .NET Core portability: `HttpContext` semantics differ enough between System.Web and ASP.NET Core that direct dependencies create migration friction.

**One accepted exception: `UpgradeLegacyCookieForRequest`.** The legacy-upgrade bridge (see "Cookie upgrade path") needs to read the `FormsIdentity` that `FormsAuthenticationModule` set on `HttpContext.Current.User`, and `RockRequestContext` does not currently expose a .NET `IIdentity`. Rather than grow that surface area for short-lived bridge code, `UpgradeLegacyCookieForRequest` reads `System.Web.HttpContext.Current.User.Identity` directly, with the method body inside `#if NETFRAMEWORK` (the null-argument guard sits outside it; the `#else` branch returns null since .NET Core has no `FormsAuthenticationTicket` to upgrade from). The exception is removed alongside the rest of the legacy reader at the same v23-ish horizon. A second, smaller `System.Web` touchpoint is the `AuthCookieName`, `AuthCookieDomainName` and `AuthCookieTimeout` properties, which read the `FormsAuthentication` configuration inside `#if NETFRAMEWORK`.

This separation is what unblocks non-cookie flows (Mobile and TV device authentication, server-side test fixtures, future SignalR / push integrations) from going through the central creation seam without needing a fake HTTP response.

### Interaction with `InteractionSession` and the browser session

`InteractionSession` gains a nullable `PersonSessionId`. Rows are keyed by the browser-session id, which is `RockRequestContext.SessionGuid`, backed by the `.ROCK_SESSION_ID` cookie (not ASP.NET Session). `InteractionSession.Guid` equals that id. The id changes only through `RockRequestContext.RegenerateBrowserSessionId()` and `SetBrowserSessionId( Guid )`.

Adoption is **lazy**. Nothing writes to `InteractionSession` at login or at legacy cookie upgrade. Instead, every interaction write carries the request's current `PersonSessionId` (`InteractionTransaction` reads `RockRequestContextAccessor.Current?.PersonSession?.Id` in both the .NET Framework and .NET Core branches). The SQL upsert in `InteractionService` (keyed on `InteractionSession.Guid = @browserSessionId`) inserts a new row with that value, or updates an existing row when its `PersonSessionId` is null or different. This covers all three original cases with one mechanism:

1. **Already authenticated on arrival.** The first interaction inserts the row with `PersonSessionId` set.
2. **Login mid-visit.** The browser-session id is kept, so the next interaction after login updates the existing row and the pre-login journey attaches to the now-known person.
3. **Legacy cookie upgrade.** Same as 2: the next interaction after the upgrade updates the existing row to the `Legacy` session.

The session MUST come from the request, never from the caller: `api/Interactions/WriteInteractions` discards a posted `PersonSessionId`. The mobile (`api/mobile/Interactions`) and TV (`SaveInteractions`) endpoints link the sessions they upload the same way, using the cookie on the upload request. Interactions that were queued offline are therefore linked to whoever is signed in when they upload, the same as their `PersonAliasId`. An `ApiKey` session is never linked, because an integration reports what other people did (`InteractionService.GetPersonSessionIdForInteraction`).

The race surface is unchanged from today: the unique key on `InteractionSession.Guid` still mediates concurrent inserts, and the new column rides along.

To keep `PersonSession` and the browser session in sync, authentication events drive resets:

| Event | PersonSession | Browser-session id (InteractionSession) |
|---|---|---|
| Login, not already authenticated | Create new | Keep (row adopted on next interaction) |
| Login, already authenticated, different person | Create new; prior session marked inactive | Regenerate |
| Login, already authenticated, same person, existing `Component` session | Reuse existing (login, authentication component, step-up recency, persistence and expiration refreshed) | Keep |
| Login, already authenticated, same person, existing `Impersonation` / `UserToken` / `Legacy` session | Create new `Component` session; prior session marked inactive | Keep |
| Logout | Mark inactive | Regenerate (the caller regenerates after `SignOut`; an MFA bounce-out keeps it) |
| Admin impersonation, start | Create new (impersonator's prior `PersonSession.Guid` AND browser-session id stamped via `PersonSessionAdminImpersonationSettings`) | Regenerate |
| Admin impersonation, end / restore | Mark current inactive; restore prior session from `ImpersonatorPersonSessionGuid` | Restore from `ImpersonatorInteractionSessionGuid` (regenerate if none was stored) |
| User-token impersonation (`rckipid` email link) | Create new (no impersonator session) | Regenerate |
| Legacy cookie upgrade | Find or create (composite key `UserLoginId`, `IssuedDateTime`, `CreationSource = Legacy`) | Keep (row adopted on next interaction) |

The login rows describe the Obsidian Login block. `AuthController.Login` (REST) always creates a new session.

For impersonation specifically, the original `PersonSession` Guid and browser-session id are stamped onto the new impersonation `PersonSession` via the typed `PersonSessionAdminImpersonationSettings` POCO (persisted into `AdditionalSettingsJson` under the POCO's short type name), so they can be read back on impersonation exit and the prior session restored cleanly. The cookie itself carries only the session Guid; the restore state never appears on the wire. ASP.NET Session is deliberately not used for this. Beyond the technical fit (rare feature, short-lived, small payload), the long-term direction for Rock is to move off ASP.NET Session entirely because it enforces single-page-per-session processing (the session lock serializes requests for the same user, hurting concurrent page loads and API calls).

The `.ROCK_SESSION_ID` cookie has no expiration, so the browser-session id lasts until the browser closes. Starting a fresh one on auth events is therefore not a meaningful behavior change.


### API key requests

Requests authenticated by a Rock API key (`UserLogin.ApiKey` matched via the `Authorization-Token` header or `?apikey=` query parameter) participate in `PersonSession`. The API key remains a property of `UserLogin`; nothing about the key's storage or issuance changes. What changes is the activity-tracking model.

Both API key entry points, the REST `AuthenticateAttribute` and the RockWeb upload handler (`FileUploader.ashx`), go through the same two `PersonSessionService` methods so they apply the same rules:

- `GetApiKeyUserLogin( apiKey )` returns the `UserLogin` with its `Person`, or null when the key is unknown, the login is unconfirmed or locked out, or the key is a REST key whose Active switch is off (a `RESTUSER` record type with an `INACTIVE` record status).
- `SignInWithApiKey( requestContext, userLogin )` sets the request identity with `SetCurrentIdentity`, calls `FindOrCreateApiKeySession`, attaches the session with `SetPersonSession`, and sends the `UpdatePersonSessionLastActivity` message.

Each caller keeps its own extra rules: `AuthenticateAttribute` allows MCP-purpose keys only on actions with the `mcp:invoke` scope and returns 401 for PIN logins; the upload handler never accepts MCP keys. Before this was shared, the upload handler skipped the account-state checks, created no session and recorded no activity, which regressed develop's behavior there.

`FindOrCreateApiKeySession( requestContext, userLogin )` The service returns the active `PersonSession` for that `UserLogin` with `CreationSource = ApiKey`, or creates a new one if none exists. The session is long-lived: subsequent API-key requests from the same key reuse the same row, and `LastActivityDateTime` flows through the standard `UpdatePersonSessionLastActivity` bus task (throttled the same way it is for browser requests). The session has no `ExpiresDateTime` (API keys are intentionally durable; cleanup is by `UserLogin` deletion, not session expiration).

**Where the activity bus task fires (added during implementation).** `UpdatePersonSessionLastActivity` is fired from the request-handling layer, not from the cookie-resolution path or `Application_BeginRequest`. The concrete firing sites are `ServiceScopeHandler` (cookie-authenticated REST calls and Obsidian block actions), `SignInWithApiKey` (API-key requests, as above), and the WebForms page-request path (page loads). It is deliberately NOT fired per resolved cookie, because an authenticated browser sends the `.ROCK` cookie on every static asset and a single page load would otherwise generate many activity writes; keeping the firing at the handler layer means activity advances once per real page load or API action. SignalR hub traffic does not fire it at all (see "SignalR real-time hubs").

The find-or-create logic is guarded by the filtered unique index `IX_UserLoginId_ActiveApiKey` with insert-and-retry on a duplicate-key error (see "Race handling"), so concurrent API-key requests for the same `UserLogin` cannot create duplicate active rows.

`InteractionSession` is NOT created for API-key requests; that behavior is unchanged from today. API-key requests participate in `PersonSession.LastActivityDateTime` tracking, but they do not generate interaction records.

When a `UserLogin` is deleted (the way an API key is revoked under the current Rock model), the FK's `ON DELETE SET NULL` behavior sets the associated `PersonSession.UserLoginId` to null, leaving an orphaned historical row that no subsequent request can resurrect (no `UserLogin` matches the deleted key). The `UserLogin` save hook marks the row inactive as part of the delete.

**JWT and OAuth bearer tokens are different.** The other bearer-token paths handled by `Rock.Rest/Filters/AuthenticateAttribute.cs` (JWT via `HeaderTokens.JWT`, OAuth bearer via ASOS) do NOT create a `PersonSession` and do not participate in activity tracking. The rationale: these tokens are issued out-of-band by third-party clients and validated per-request from their own state (signature, issuer claims, ASOS authorization grant). Persisting a session per token-bearing request would add database churn without giving the platform any authority it doesn't already have from the token itself. The OIDC password-grant flow (`Rock.Oidc/Authorization/AuthorizationProvider.cs`) is in the same category: it exchanges credentials for an access token but does not authenticate the requesting HTTP connection. OAuth access tokens and `.ROCK` cookies are different artifacts (different transport, different validation middleware, different consumers), so an OIDC-issued token cannot authenticate a RockPage / Obsidian page load even if a caller tried to inject it as a cookie. `AuthenticateAndTrack` continues to update `UserLogin.LastLoginDateTime` as a side effect; that behavior is preserved.

### Mobile and TV device authentication

Mobile and TV clients authenticate with the same `.ROCK` cookie as browsers. The login endpoint returns the cookie value to the client as a string in the response body (rather than as a `Set-Cookie` header, because the device manages cookie storage itself). The client sends it back as a `Cookie: .ROCK=...` header on every subsequent request, so mobile and TV requests use the normal cookie pipeline, not a separate `Authorization`-header branch.

Under the new model:

- Mobile and TV sessions are **full persistent sessions**, not API keys. `CreationSource = Component`, `IsPersistent = true`, `AuthenticationComponentId` set to the login's `EntityTypeId`. They are long-lived authenticated sessions tied to a specific person and device.
- `MobileHelper.GetAuthenticationToken( userName, requestContext )` and `TvHelper.GetAuthenticationTokenFromUsername( userName, requestContext )` call `FindOrCreateDeviceComponentSession( requestContext, userLogin )` (see "Central creation path" for its reuse rules) and then `GetCookieValue` to obtain the opaque value for the response body. They do NOT call `SetAuthCookie`, because the device is responsible for cookie storage. The older overloads without a request context are obsolete. The mobile and TV launch packets return a token only for a request whose session is backed by a login, minted from that session's own login. A `UserToken` or `Impersonation` session has no `UserLoginId`, so it gets the person but no token, and an email link can never be traded for a full sign-in. TV pairing (`CheckAuthenticationSession`) still mints a token from the approved person's login.
- Device token refresh (the device asks for a new token without re-entering credentials) is the pure reuse case: the presented session is returned unchanged and `GetCookieValue` produces a fresh opaque value for it.
- The launch packets (`MobileController` and the TV `GetCommonLaunchPacket` used by the Apple and Roku apps) issue an `AuthToken` only when the request has a `UserLogin`-backed session. They read the user name from the principal, which is not set for `Impersonation` and `UserToken` sessions; in that case the mobile packet leaves `AuthToken` null and the TV packet keeps the person-based token already set.
- Subsequent requests carry the cookie, and the session resolves through the lazy factory like any other cookie request (see "Lazy, pipeline-agnostic resolution"). The `UpdatePersonSessionLastActivity` bus task fires from the request-handling layer, not from resolution (see "Where the activity bus task fires").
- The `IsImpersonated` and `IsTwoFactorAuthenticated` flags previously embedded in the device's ticket are dropped, consistent with the new cookie format. Impersonation context lives on `PersonSession`; MFA recency lives on `LastMultiFactorAuthenticationDateTime`.
- `Authorization.GetSimpleAuthCookie` is obsolete. It now issues a new-format cookie value through `FindOrCreateDeviceComponentSession`, ignores `isPersisted` (device sessions are always persistent), throws when `isImpersonated` is true, and has no core callers.

**Compatibility note: server-side cookie age.** `ResolveSessionForRequest` rejects a cookie whose `iat` is older than the auth cookie timeout (30 days by default). Browsers pick up the reissued cookie at half the timeout automatically. A device that never stores the reissued cookie (it only reads the value from the login response) is rejected once its value is older than the timeout, even while its session row is active, and has to log in again. Mobile and TV clients should store a reissued `.ROCK` value from `Set-Cookie` or refresh their token before the timeout.

The `RejectAuthenticationCookiesIssuedBefore` kill switch covers mobile and TV requests too, because they carry the same cookie.

**Out of scope for this subsection:** the JWT (`HeaderTokens.JWT`) and ASOS bearer-token paths in `AuthenticateAttribute` are independent authentication mechanisms that happen to share the same filter. They do not create a `PersonSession` and do not participate in activity tracking (see "API key requests").

### SignalR real-time hubs

SignalR hub connections are read-only consumers of session state. The hub uses the `.ROCK` cookie the browser already holds. SignalR runs on OWIN, so the session resolves through the lazy factory. When a client connects, `AspNetEngine.ClientConnectedAsync` reads the request's `CurrentPerson` and `CurrentUser` once and stores them on the hub's request context with `SetCurrentIdentity`. The hub context has no `PersonSession`, and the snapshot is never re-validated for the life of the connection: a session that is signed out or revoked elsewhere keeps its identity on an open connection until it reconnects. The hub does **not** create a `PersonSession`; if no session exists, the connection proceeds anonymously.

The `UpdatePersonSessionLastActivity` bus task is NOT triggered by SignalR traffic; long-lived hub connections would otherwise generate excessive activity writes for a single browser session that already updates `LastActivityDateTime` through normal page loads.

### MFA detection

There is no general per-request MFA signal from authentication components; that is deferred to a future authentication-component rewrite. `LastMultiFactorAuthenticationDateTime` is stamped by:

- **The Login block's external-provider path**, when `AuthenticationComponent.IsConfiguredForTwoFactorAuthentication()` returns true. That method is a global switch with no parameters and only covers external-provider logins.
- **The Login block's own two-factor flows**, which pass `isTwoFactorAuthenticated` to `Authenticate`. A same-person re-login advances the MFA timestamp only when that login completed MFA; a password-only login never clears it.
- **`AccountEntry`**, unconditionally, when a new account is created and signed in.
- **`AuthController.Login`** (REST), unconditionally, to keep the v1 endpoint's legacy behavior (see "Touch-points to update").
- **Impersonation**, which copies the impersonator's MFA timestamp (see "Impersonation: two distinct cases").
- **The legacy cookie upgrade**, when the ticket's `IsTwoFactorAuthenticated` flag is set (see "Cookie upgrade path").
- **The obsolete `Authorization.SetAuthCookie`**, when a plugin passes `isTwoFactorAuthenticated: true`.


### Current cookie format

Before this change, the private `Rock.Security.Authorization.GetAuthCookie()` built a `FormsAuthenticationTicket` (machine-key encrypted, version 1) carrying:

| Ticket field | Meaning |
|---|---|
| `Name` | The `UserLogin` name. This is the only identity carried on the wire. |
| `IssueDate` | `RockDateTime.SystemDateTime` at issue time. |
| `Expiration` | `IssueDate + FormsAuthentication.Timeout` (or the explicit override). |
| `IsPersistent` | Mirrors the "remember me" flag. |
| `UserData` | A JSON-serialized `AuthenticationTicketUserData` (in `Authorization.cs`) with two fields: `IsImpersonated` (bool), `IsTwoFactorAuthenticated` (bool). |
| `CookiePath` | `FormsAuthentication.FormsCookiePath`. |

A companion `{FormsCookieName}_DOMAIN` cookie stores the cookie domain so cross-subdomain logout can clear the auth cookie correctly. It carries no auth data.

### New cookie format

The cookie carries **only** the `PersonSession.Guid`. Everything else (the `UserLogin` name, persistence, MFA recency, expiration, impersonation kind, impersonation-restore state) lives on the `PersonSession` row and is looked up server-side per request. The cookie remains signed and encrypted so it cannot be forged.

- The cookie container is a custom signed-and-encrypted format, **not** a `FormsAuthenticationTicket`. See the "Cookie container" subsection below.
- Plaintext payload is minified JSON with short keys to keep cumulative request-header weight down: `{"v":1,"sid":"<personSessionGuid>","iat":"<ISO 8601 datetime>"}`.
  - `v`: payload version. Bumps **only** on breaking changes to existing field meanings. Additive fields land alongside without a `v` bump (JSON's natural forward-compatibility carries this).
  - `sid`: the `PersonSession.Guid`.
  - `iat`: issued-at timestamp for **this cookie** (not the session), serialized as a System.Text.Json `DateTime`. Drives the sliding-expiration reissue mechanism described under "Cookie reissue" below, and the server-side cookie age limit described under `ResolveSessionForRequest`. Distinct from `PersonSession.IssuedDateTime`, which reflects the session's origin and never changes on reissue.
  - The payload and decode result are the internal types `PersonSessionCookiePayload` and `PersonSessionCookieDecodeMetadata`; the current payload version is the `CookiePayloadVersion` constant.
- The cookie is written with `Path=/`, `HttpOnly` and `IsEssential` (marked essential to the application). The cookie name is the configured `FormsAuthentication.FormsCookieName` (`.ROCK` by default).
- Browser-side cookie expiration is bounded by the shorter of the session's lifetime and the configured forms-authentication timeout. The authoritative expiration check still happens server-side against `PersonSession.ExpiresDateTime`; the browser-side `Expires` attribute is purely a hygiene measure that lets stale cookies self-clean and caps the blast radius of a stolen cookie.
  - **Persistent ("remember me") sessions:** `cookie.Expires = MIN( PersonSession.ExpiresDateTime ?? DateTime.MaxValue, RockDateTime.Now.Add( FormsAuthentication.Timeout ) )`. With the default 30-day timeout, a session that lives for 400 days still hands out a cookie that the browser only holds for 30 days; a session that expires in 7 days hands out a cookie that the browser also only holds for 7 days. Cookies are reissued at half-life as the user remains active so the cap slides forward (see "Cookie reissue").
  - **Non-persistent ("don't remember me") sessions:** no `Expires` attribute (session cookie, dies when the browser closes). This matches the legacy behavior, which only set `Expires` when the ticket was persistent. Because the session row itself has no `ExpiresDateTime`, the server-side cookie age limit is what ends a non-persistent session on the server if the cookie value is copied or the browser keeps it.
- `IsImpersonated` and `IsTwoFactorAuthenticated` are dropped from the cookie payload. Impersonation context is recorded by `PersonSession.CreationSource` and the impersonator's prior session Guid lives on the `PersonSession` via the typed `PersonSessionAdminImpersonationSettings` POCO (persisted under `AdditionalSettingsJson`). MFA recency lives on `LastMultiFactorAuthenticationDateTime`. Callers reach all of this through the `PersonSession` entity (for the pure `IsImpersonated()` check) and `PersonSessionService` (for everything that needs a `RockContext`), never the cookie.
- The companion `{FormsCookieName}_DOMAIN` breadcrumb cookie is preserved. It carries no auth data; its sole job is to record the cookie domain so logout can clear the auth cookie at the same scope. It is written only when the request host matches an entry in the `DOMAINS_SHARING_LOGINS` defined type (a shared domain with at least two dots), with the same `Expires` as the auth cookie. A host-only cookie gets no breadcrumb.

### Cookie upgrade path

When a request arrives with a legacy `.ROCK` cookie:

The upgrade runs in `Application_PostAuthenticateRequest` through `PersonSessionService.UpgradeLegacyCookieForRequest` (public, `[Obsolete]`), which requires a `FormsIdentity` as proof that the ticket is valid, reads the ticket from the cookie the client sent, and delegates the rules to the internal `UpgradeLegacyTicket`. The ticket on the `FormsIdentity` MUST NOT be used for the upgrade: past half its lifetime, `FormsAuthenticationModule` renews it with a new `IssueDate` on every request, which would break the lookup in step 4. The caller in `Global.asax.cs` calls `SetPersonSession` with the result. Every refusal below expires the cookie and leaves the request anonymous.

1. If the legacy cookie's `UserData.IsImpersonated == true`, **drop the cookie and treat the request as unauthenticated.** Impersonation cookies were always meant to be short-lived ("let me impersonate Ted real quick to see what he sees"); silently upgrading them into long-lived `PersonSession` rows would extend impersonation past its intended lifetime. The impersonator can simply re-impersonate after the rollout.
2. If the legacy cookie's `IsPersistent == false`, **drop the cookie and treat the request as unauthenticated.** The user unchecked "remember me" at login, so the legacy cookie was a transient session cookie that would have died with the browser. Every `PersonSession` produced by the upgrade path is stamped `IsPersistent = true`, so silently upgrading a transient ticket would promote it to a long-lived session and contradict the user's original choice. The recipient re-authenticates on the new format and picks whatever persistence they prefer at that point.
3. If the ticket's `UserLogin` no longer exists, is unconfirmed or locked out, or is a PIN login, drop the cookie. `FormsAuthentication` validated the ticket without knowing account state, so this closes a one-request window that would otherwise sign in a locked-out user.
4. Look up an existing `PersonSession` by the composite key `(UserLoginId, IssuedDateTime, CreationSource = Legacy)` where `UserLoginId` is resolved from the ticket's `Name` field and `IssuedDateTime` is the ticket's `IssueDate` in organization time, truncated to whole seconds. Web tickets were stamped with the server's clock and are converted; mobile and TV tickets already use the organization's clock and are not. `GetLegacyTicketIssuedDateTime` tells them apart by `UserData` (JSON for web, `True` or `False` for mobile and TV). Truncation is needed because the column is SQL `datetime`, so an untruncated value would never match on the next request. If found, use it. If not found, create a new `PersonSession` with that `IssuedDateTime` and `CreationSource = Legacy`. The `IX_UserLoginId_IssuedDateTime` filtered unique index guards concurrent first requests. The composite lookup is what makes repeated legacy-cookie presentations (from clients that do not honor `Set-Cookie`, see the Mobile/TV discussion under "Cookie container") resolve to the *same* `PersonSession` row across requests rather than spamming new rows. Constraining the lookup to `CreationSource = Legacy` isolates the upgrade row from any live `Component`, `UserToken`, `Impersonation`, or `ApiKey` session that happens to share `(UserLoginId, IssuedDateTime)`; collision is unlikely but the constraint costs nothing and removes the risk entirely. Using the ticket's own `IssueDate` (which is part of the encrypted payload and therefore stable across reads of the same cookie) as `PersonSession.IssuedDateTime` also makes the `RejectAuthenticationCookiesIssuedBefore` kill-switch correct for upgraded sessions for free.
5. If the matched `Legacy` row is inactive or expired, drop the cookie. The unique index means a ticket maps to one row forever, so a ticket whose upgraded session was signed out, killed or expired stays ended; presenting the legacy cookie again cannot sign the person back in.
6. Always reissue the cookie in the new format on the response. Browser clients pick this up on the next request via the standard cookie jar and migrate naturally. Clients that do not honor `Set-Cookie` keep sending the legacy cookie; the lookup in step 4 resolves them to the same `PersonSession` with no row spam, until the legacy ticket's own `FormsAuthentication` expiration passes.
7. The user is not forced to log in again (with the persistence-drop exception in step 2).
8. `LastStepUpAuthenticationDateTime` starts null on a newly upgraded row. `LastMultiFactorAuthenticationDateTime` also starts null, unless the ticket's `IsTwoFactorAuthenticated` flag is set: then it is stamped to the ticket's `IssueDate`, capped at one minute before the MFA recency threshold. The cap means the upgraded session is never `MultiFactor` strength (the old cookie has no timestamp, so we cannot call it "recent"), but it does satisfy the Account Protection Profile two-factor requirement, which only asks whether the session ever completed MFA (see "Impersonation: two distinct cases"). Without this, every legacy user in a protected profile would be signed out on their first request after the upgrade.

### Cookie reissue

Persistent cookies have a bounded browser-side lifetime (the formula under "New cookie format"). For a session that lives longer than that lifetime, the cookie must be reissued periodically as the user remains active so the browser-side `Expires` cap slides forward and the user is not logged out by cookie expiration alone. The reissue cadence matches what `FormsAuthentication` does today by default (`<forms slidingExpiration="true">`, reissue at the cookie's half-life): a comparable user experience to current Rock with no rotation surprises.

On every authenticated request, `ResolveSessionForRequest` decrypts the cookie and reads `iat` from the payload:

1. **If `now - iat >= FormsAuthentication.Timeout / 2`** (i.e. the cookie is at or past its half-life, 15 days with the default 30-day timeout), the response emits a fresh `Set-Cookie` with:
   - A new `iat` (current `RockDateTime.Now`).
   - A refreshed `Expires` attribute computed from the same `MIN` formula under "New cookie format" (the cap slides forward because `Now` has advanced).
   - The same `sid` (the session itself does not change).
2. **If `now - iat < FormsAuthentication.Timeout / 2`**, no reissue. The existing cookie continues to flow.

Reissue MUST NOT change `PersonSession.IssuedDateTime`. That column reflects the session's origin and is what the `RejectAuthenticationCookiesIssuedBefore` kill switch checks against. Reissue only refreshes the cookie's `Expires` attribute and the embedded `iat`.

Additional reissue triggers, orthogonal to the half-life check (any of these forces reissue on the current response regardless of `iat` age):

- The cookie decrypted via an `OldDataEncryptionKey{n}` (`Rock/Security/Encryption.cs:99-110`) rather than the current `DataEncryptionKey`. Reissue with the current key drains rotated keys out of circulation.
- The cookie's payload `v` is older than the current payload version. Reissue at the current `v` migrates the payload forward.
- The legacy-cookie upgrade path fired (see "Cookie upgrade path"). The legacy `FormsAuthenticationTicket` is replaced with the new format.

Mobile and TV clients may not honor `Set-Cookie` on non-login responses (see "Cookie container"). The reissue `Set-Cookie` is emitted regardless. A client that ignores it keeps sending the original value, which keeps working until the server-side cookie age limit rejects it (see the compatibility note under "Mobile and TV device authentication"). Mobile clients pick up a new value at the next launch-packet call.

The reissue decision lives inside `ResolveSessionForRequest`, which calls `SetAuthCookie` when a trigger fires, so callers never see the decision. Reissue is best effort: a failed write is logged to the exception log and never discards the resolved session.

### Impersonation: two distinct cases

Rock currently uses the term "impersonation" for two different flows that share an `rckipid` query parameter today but have different lifecycles and different session semantics. The spec preserves both and treats them as separate cases.

**Admin impersonation.** An administrator opens a person's record and clicks "Impersonate" on the Person Bio block (the Obsidian `Rock.Blocks/Crm/PersonDetail/Bio.cs`, through its `GetImpersonationUrl` block action). Before this change it created a `PersonToken` with `UsageLimit = 1`, sets `Session["ImpersonatedByUser"]`, and redirects to the same page (or a configured target) with an `rckipid` query parameter so the receiving page can consume the token and switch identity. Under the new model the entire handoff happens through the new `PersonSession` row plus the reissued `.ROCK` cookie, with no `PersonToken` involvement:

- A new `PersonSession` is created for the impersonated person with `CreationSource = Impersonation`.
- The admin's prior `PersonSession.Guid` and prior browser-session id are both written onto the new session via `SetAdditionalSettings( new PersonSessionAdminImpersonationSettings { ImpersonatorPersonSessionGuid = ..., ImpersonatorInteractionSessionGuid = ... } )` so `EndImpersonationAndRestore` can revert both. The browser-session id equals the `InteractionSession.Guid` once that browser session has been tracked, but the row may not exist yet. (The POCO lives in `Rock.Security` and is `internal`; the `IHasAdditionalSettings` machinery serializes it under its short type name.)
- `EndImpersonationAndRestore` re-points the `.ROCK_SESSION_ID` browser-session id at the stored prior id so the admin's pre-impersonation activity trail picks up where it left off, or regenerates it if none was stored. The `InteractionSession` created during impersonation remains in the database (historical) but is no longer the "current" row for the admin's browser. It returns null only when the prior `PersonSession` row is missing; then the cookie is expired and the request is left anonymous.
- `LastStepUpAuthenticationDateTime` and `LastMultiFactorAuthenticationDateTime` are copied from the impersonator's prior session to the new impersonation session at creation. This preserves the admin's recency so an admin who recently authenticated does not get re-prompted by high-security blocks during impersonation. (The legacy `ProcessImpersonation` did this by force-setting `isTwoFactorAuthenticated: true` on the reissued cookie.)
- Ending impersonation via `EndImpersonationAndRestore` does NOT touch the restored session's recency timestamps. The admin's prior session resumes with its own original values.
- The full server-side handoff lives in `PersonSessionService.ImpersonatePerson( RockRequestContext context, int targetPersonAliasId )` (`public static` + `[RockInternal( "21.0", keepInternalForever: true )]`; returns `void`). The method reads the admin's current `PersonSession` and browser-session id from `RockRequestContext`, calls `StartImpersonationSession` (which stamps `PersonSessionAdminImpersonationSettings` with both ids and regenerates the browser-session id), saves the new row, calls `SetAuthCookie` to write the new `.ROCK` cookie, sets the new session on the request context so the remainder of this request observes the impersonated identity, and writes the `HistoryLogin` audit row. If the request has no active `PersonSession` (e.g., the admin's session expired between rendering the Impersonate button and clicking it), the method throws `InvalidOperationException`. It also throws for a `UserToken` session, and when the admin's own profile requires two-factor authentication that the session has not completed, because an impersonation session has no token limits and always satisfies the two-factor requirement. A browser with no `InteractionSession` row yet is fine; the browser-session id is stored either way. The Person Bio block's action is a thin shim: call `ImpersonatePerson`, then return the configured target URL. The URL carries NO `rckipid` query parameter because no code path in this flow appends one. On the next request the browser sends the new cookie, it resolves to the impersonation `PersonSession`, and the user is the impersonated person from that point on. (The orchestrator lives on `PersonSessionService` rather than in the block so the logic is mocked-database testable.)
- The flow does NOT write a `PersonToken` row. Today's `PersonToken` write existed purely as the handoff mechanism: token created, redirect with `rckipid`, token consumed on next page load, token effectively disabled. No consumer reads the row after that single consumption. With the cookie carrying the handoff directly, the `PersonToken` write is vestigial. `HistoryLogin` continues to capture the audit trail for the impersonation event (it is written by the impersonation start path, not by `PersonToken`). `PersonToken` is reserved exclusively for user-token (`rckipid` email link) flows under the new model.

**User-token impersonation.** Rock generates `rckipid` tokens for use in email links so recipients can view personalized content (end-of-year giving statements, event registration receipts, prayer-team responses) without logging in. The recipient is not "an impersonator" in the admin sense; they are the legitimate owner of the data being viewed and may never have logged in to Rock at all. Under the new model:

- A new `PersonSession` is created for the token's target person with `CreationSource = UserToken`.
- The session carries no impersonation-restore state; there is no impersonator session to restore to (`PersonSessionAdminImpersonationSettings` is absent from `AdditionalSettingsJson`).
- The session carries a `Rock.Security.PersonSessionUserTokenSettings` POCO (internal; serialized by Rock's `IHasAdditionalSettings` machinery under its short type name) with `OriginatingPersonTokenGuid` set to the source `PersonToken.Guid`. On every subsequent request while this session is active, `ResolveSessionForRequest` re-checks the token's expiration and revocation (deletion), and whether the person's profile still allows tokens. `RevalidateUserTokenSession` adds the page scope check where the page is known (page loads and block actions). If the token has since expired or been deleted, or the person navigates to a page the token does not cover, the session ends and the request continues anonymously (see `UserTokenRevalidationResult`), matching the behavior before `PersonSession`.
- `LastStepUpAuthenticationDateTime` and `LastMultiFactorAuthenticationDateTime` are left **null** on creation. This is an intentional divergence from the legacy `ProcessImpersonation`, which force-set `isTwoFactorAuthenticated: true` on the reissued cookie for `rckipid` email-link flows (and thereby let the recipient bypass MFA just by following the link). Under the new model, a `UserToken` session reports `Authenticated` strength, not `Elevated` or `MultiFactor`, so it fails `MeetsRequirement( MultiFactor )`.

**Account Protection Profile two-factor requirement.** Rock can require two-factor authentication for people in selected Account Protection Profiles (the `RequireTwoFactorAuthenticationForAccountProtectionProfiles` security setting, empty by default). This is not a per-page flag: `RockPage.OnInit` checks it on every page load for the current person. When the person's profile is in the list and `PersonSession.IsAccountProtectionTwoFactorRequirementSatisfied()` is false, the session is signed out and the person is sent to the login page.

- The check runs on `CurrentPerson`, not `CurrentUser`, so it applies to `UserToken` sessions, which have no `UserLogin`. An email-link recipient in a protected profile is sent to log in with two-factor rather than getting in through the link. An earlier version of the check sat inside an `if ( CurrentUser != null )` block and silently skipped token sessions.
- "Satisfied" means the session has **ever** completed MFA (`LastMultiFactorAuthenticationDateTime` has a value), NOT that it is within the MFA recency window. This keeps the pre-`PersonSession` behavior, where the cookie's two-factor flag lasted for the life of the cookie. Using recency would sign protected users out every hour.
- `Impersonation` sessions are exempt; an administrator impersonating a protected person is not blocked. An inactive session is never satisfied.
- `PersonToken.TimesUsed` is incremented only when `rckipid` is present in the query string AND differs from the token referenced by the current session. (A `Component` session references no token, so rule 4 below still increments it.) This is what makes `UsageLimit = 1` work for an entire browsing session: the token is "consumed" once to establish the session; subsequent page navigation does not re-consume it because the URL no longer carries `rckipid` after the initial redirect. The user can re-click the email link until they sign out (or the session expires), at which point a re-click attempts to use the token again and would fail if the usage limit has been reached.
- The session is not restorable. `GetImpersonatorSession` returns null, `EndImpersonationAndRestore` throws an exception.

**Distinguishing the two.** Both flows produce a `PersonSession` and both make `IsImpersonated` return true. `CreationSource` is the authoritative discriminator: `Impersonation` for admin (restorable), `UserToken` for email-link (not restorable), `Component` for normal authenticated sessions. The cookie does not need to carry this distinction.

**Pattern A vs Pattern B (callers).** Existing code that parses `"rckipid=" + token` out of the cookie's `Name` field falls into two patterns. The migration target is different for each:

- **Pattern A** (most callers): the code only wants to know "is this an impersonated session?". This is a simple boolean read against `PersonSession`. `IsImpersonated()` covers it. `RockPage` and similar audit-and-display call sites are Pattern A.
- **Pattern B** (request-init only): the code is inspecting the `rckipid` query parameter on an incoming request to decide whether to start a new session. This belongs at a single seam, `PersonSessionService.ProcessImpersonationToken()`, which applies these rules in order:
  1. If the token is invalid, expired (by `ExpireDateTime` or `UsageLimit`), revoked, **or page-scoped and presented outside its page** (the token carries a `PageId` and the request's `currentPageId` does not match, which includes a page-scoped token presented to a non-page context, where `currentPageId` is null): log them out of the current session (so the user is not silently left "still logged in as themselves" with a misleading impression that the token worked) and return redirect-required so the `rckipid` is stripped from the URL. The resulting page load is anonymous; the user can authenticate normally if they have other means. This matches the existing behavior of the `rckipid` flow when a token is no longer usable. (`UsageLimit` is compared as `TimesUsed >= UsageLimit`, since `TimesUsed` is the post-use count.)
  2. If the current session has `CreationSource = UserToken` and references this same `PersonToken` (matched on the token's Guid, not on the person), do NOT create a new session row and do NOT increment `TimesUsed`, but DO return redirect-required so the token is stripped from the URL. A different token for the same person falls through to rule 5 and creates a new session. The session continues unchanged. This both protects against row-spam and prevents the token from persisting in browser history when the same `rckipid` URL is followed across multiple page loads.
  3. If the current session has `CreationSource = Impersonation` (admin impersonation), abandon the impersonation session and create a fresh `UserToken` session for the token, **even if the token's target matches the admin or the currently-impersonated person**. Admin impersonation carries restore state, audit context, and MFA recency from the admin's prior session that should not be inherited by a token-driven access. The case is an edge that should not happen in normal flows, but explicit handling avoids subtle confusion.
  4. If the current session has `CreationSource = Component` AND the token's target matches the currently-logged-in person, do NOT change session state but DO return redirect-required so the token is stripped from the URL. The session is already sufficient to view the content; reissuing a cookie or creating a row would be churn, and no authentication event has actually occurred. The redirect prevents the token from persisting in browser history and from being re-processed on every subsequent page load. `LastActivityDateTime` advancement is unaffected because it happens through the activity bus task, not through this seam.
  5. Otherwise (Anonymous, `Component` for a different person, or `UserToken` for a different target), mark any current session inactive and create a new `UserToken` session for the token.
  6. Return a status indicating whether the caller must redirect to a token-free URL. Redirect is required for every rule above (1 through 5): anywhere the helper was called, the `rckipid` must come out of the URL so it does not persist in browser history, get re-processed on the next page load, or get leaked via referer.

Pattern B callers MUST go through this helper and MUST NOT reimplement token processing. `RockPage` (`ProcessImpersonation`) is the only Pattern B caller. The `rckipid=` prefix parsing that used to live in `ApiControllerBase`, `RockGateway` and the `UserLogin.WebForms.cs` helpers was deleted rather than moved, because no new-format identity carries an `rckipid=` name. `UserLoginService.UpdateLastLogin` now throws `ArgumentException` for an `rckipid=` user name.

This subsection answers the impersonation Blocker by representing impersonation state via `CreationSource` plus typed `AdditionalSettings` POCOs (`PersonSessionAdminImpersonationSettings` for restore state, `PersonSessionUserTokenSettings` for the source token reference), not via a dedicated flag or side table. The two product-level subquestions that previously hung off this design (MFA recency on `UserToken` sessions, and whether admin impersonation should continue writing a `PersonToken` row) are both settled in the subsections above: `UserToken` sessions leave `LastMultiFactorAuthenticationDateTime` null, and admin impersonation hands off via the new `PersonSession` plus reissued cookie without writing a `PersonToken`.

### Cookie container

Rock moves off `FormsAuthenticationTicket` for the auth cookie and onto a custom container produced by the existing `Rock.Security.Encryption.EncryptStringForPurpose` / `DecryptStringForPurpose` pair, which builds on `EncryptString` (`Rock/Security/Encryption.cs`). The motivating reasons:

- **Cross-branch cookie interoperability.** A separate .NET Core branch of Rock is in progress. `FormsAuthenticationTicket` and `FormsAuthentication.Encrypt` do not exist on .NET Core, so a continued reliance on them would force a second cookie migration during the eventual port. `Encryption.EncryptString` uses only primitives present identically on .NET Framework and .NET Core (`Aes.Create`, `HMACSHA256`, HKDF math via `System.Security.Cryptography`), so the same cookie format validates on both branches today and on the .NET Core port tomorrow. Production deployments can run mixed-version farms during cutover without forced re-authentication.
- **Cryptographic adequacy.** `EncryptString` V2 is AES-256-CBC + HMAC-SHA256 in encrypt-then-MAC construction with HKDF-derived ENC/MAC keys, a `"V2"` footer for O(1) format detection, and constant-time tag comparison before any decryption attempt (verifies at `Rock/Security/Encryption.cs:503`). This is cryptographically equivalent to AES-GCM for our purposes (confidentiality plus authentication, no padding-oracle exposure), and reuses code already audited and shipping in Rock for attribute encryption, financial fields, and the like. No new crypto code to write or review.
- **Key infrastructure already exists.** The `DataEncryptionKey` web.config app setting is the root secret, already shared across web-farm nodes, and already supports rotation via `OldDataEncryptionKey{n}` app settings (`Rock/Security/Encryption.cs:99-110`). No new configuration is introduced.
- **Purpose binding.** The cookie is encrypted for its own purpose (`PersonSessionService.AuthCookieEncryptionPurpose`). Other features encrypt arbitrary text with `EncryptString`, and a value from one of them MUST NOT be accepted as a cookie. Changing the purpose signs everyone out.

**Cookie value layout.** The plaintext is the minified JSON described under "New cookie format" above. The cookie value is `Encryption.EncryptStringForPurpose( plaintext, AuthCookieEncryptionPurpose )`: a base64 string carrying `[ivLen][IV][CIPHERTEXT][TAG]["V2"]`, a period, and a base64 authentication code for the purpose. This is small enough not to threaten the cumulative request-header limits Rock operates within (IIS default 16KB across all headers).

**Auth pipeline integration during the dual-reader window.** During and after the rollout, both the new format and the legacy `FormsAuthenticationTicket` format must be accepted. The handlers live in `RockWeb/App_Code/Global.asax.cs`, and no web.config change to the modules pipeline is needed.

1. `Application_BeginRequest`: the existing legacy `RejectAuthenticationCookiesIssuedBefore` block runs first, unconditionally. It decrypts the cookie as a legacy `FormsAuthenticationTicket`, compares the ticket's issue date in organization time (`GetLegacyTicketIssuedDateTime`) against the kill-switch threshold, and removes the cookie from `Request.Cookies` if the ticket pre-dates it. For a new-format cookie the decrypt fails and the exception is caught, so it has no effect. The block carries a comment marking it as dual-reader bridge code that retires alongside `FindOrCreateLegacyUpgradeSession`.
2. `Application_BeginRequest`: `WebRequestHelper.SetThreadCultureFromRequest` runs next, exactly where it always did.
3. `Application_BeginRequest`: the hook builds and attaches the request-scoped `RockRequestContext` (which snapshots the request cookies) and installs the lazy session factory through `SetPersonSessionFactory`. No session lookup happens here (see "Lazy, pipeline-agnostic resolution").
4. **Legacy cookie**, at `AuthenticateRequest` and `Application_PostAuthenticateRequest`: if the legacy ticket survived step 1, `FormsAuthenticationModule` decrypts it and sets `Context.User` to a `FormsIdentity`. `Application_PostAuthenticateRequest` detects the `FormsIdentity`, calls `UpgradeLegacyCookieForRequest` (see "Cookie upgrade path"), replaces `Context.User` with a principal for the upgraded session, and attaches the session with `SetPersonSession`. The explicit session takes precedence over the factory. This is load-bearing: the cookie snapshot taken in step 3 still holds the legacy value, so letting the factory resolve would fail to decode it.
5. `Application_PostMapRequestHandler`: if the request mapped to no managed handler (`Context.Handler == null`), it is a natively served static file and the hook returns. Otherwise it reads `PersonSession` (running the factory if nothing resolved it yet), sets `Context.User` when the session has a `UserLogin`, and writes `HttpContext.Items`.
6. **No cookie:** the factory returns null at `ResolveSessionForRequest`'s empty-cookie check without a database query. Anonymous request, no further work.

OWIN requests (SignalR, OIDC, plugin endpoints) skip steps 4 and 5 but still get step 3, so their identity resolves through the factory the first time it is read.

**Interaction with `FormsAuthenticationModule` (new-format cookies).** `FormsAuthenticationModule` sees the new-format `.ROCK` cookie and attempts to decrypt it as a `FormsAuthenticationTicket`. This was verified to be harmless: the module fails to decrypt, sets no principal, and leaves the cookie intact, so resolution proceeds normally. The only side effect is a first-chance decrypt exception per authenticated request, with no functional impact. No cookie-protection step (removing the new-format cookie from `Request.Cookies` before the module runs) is required.

**Compatibility note: plugins that decrypt the `.ROCK` cookie themselves.** A plugin that calls `FormsAuthentication.Decrypt` on the `.ROCK` cookie (for example the Subsplash plugin 3.1.1, which does so on page requests and logs any exception) gets an `ArgumentException` for every new-format cookie. Core cannot fix that; the plugin has to read identity from `RockRequestContext` instead.

**Static files.** The signal that distinguishes a static file from a dynamic request (a null vs non-null `Context.Handler`) is only reliable once the handler has been mapped, at `PostMapRequestHandler`. Natively served static files (`.css`, `.js`, fonts, images) have a null managed handler because routing skips existing files. With lazy resolution, those requests never read identity, so they never query the database; the `Context.Handler` gate now only skips the eager touch and the principal and `Items` writes. Rock's file handlers that look static but need the current person (`GetImage.ashx`, `GetAvatar.ashx`, `GetFile.ashx`) map to managed handlers and resolve normally.

Both hooks stay intentionally thin. All new-format cookie-format knowledge, validation rules, kill-switch checks, and reissue policy live in `PersonSessionService`; the legacy kill-switch block is the single intentional exception, sunset on the same v23-ish horizon as the rest of the legacy reader.

This pattern intercepts in the managed pipeline rather than removing `FormsAuthenticationModule` from it. Rollback means reverting the C# in `Global.asax.cs` plus the `RockGateway` request-step re-seat and the `RockRequestContext` attach and detach logic, with no web.config or IIS configuration changes.

**Mobile/TV cookie reissue.** Rock Mobile and Rock TV treat the `.ROCK` cookie value as an opaque string handed back by the login endpoint and **do not** honor `Set-Cookie` headers from non-login responses (verified by client-code review, not yet by live testing). Cookie migration for these clients therefore cannot rely on the `Set-Cookie` path that browsers use. Two separate stories:

- **Rock Mobile** has a natural migration point via `MobileController.GetLaunchPacket`. The endpoint is `[Authenticate]`-gated, so the client presents its current `.ROCK` cookie; the server resolves the session and returns a fresh `CurrentPerson.AuthToken`, which the Mobile client stores back as its `.ROCK` cookie value on next launch. Under the new model this same flow naturally produces a new-format token when called with a legacy cookie, so Mobile clients migrate at their next app launch with no client-side change required. Worst-case clients (users who don't relaunch the app for an extended period) continue to work via the legacy-cookie resolution path described under "Cookie upgrade path."
- **Rock TV** has analogous server-side launch packets for the Apple and Roku apps (`Rock.Rest/v2/TvController.cs`, through `GetCommonLaunchPacket`) that *do* return a fresh `AuthToken` for `UserLogin`-backed sessions, but the TV client (per inspection of the client repo) does NOT use the launch-packet `AuthToken` at all; only the token returned by the initial login is ever used as the `.ROCK` cookie value. TV clients therefore continue to send the original (legacy) cookie indefinitely until either (a) the user signs out and back in (organic re-auth on the new format), (b) a future TV client release wires up the launch-packet token, or (c) the legacy reader is sunset and the user is forced to re-auth. All three are acceptable end-states; the spec preserves correctness in the meantime via the composite-key lookup in step 4 of the upgrade path. A TV client that keeps a new-format value without refreshing it is subject to the server-side cookie age limit (see "Mobile and TV device authentication").

Both findings are based on reading the respective client repos. Hands-on verification is not required: the design's composite-key lookup makes the legacy resolution correct whether or not either client honors the launch-packet token, and the legacy reader is on a defined sunset path regardless (see Deprecations and removals). The Mobile/TV behavior only affects *how quickly* clients migrate organically, not whether the design works.

**`FormsAuthentication.SignOut` callers.** No core callers remain; every logout path goes through `PersonSessionService.SignOut` (see "`SignOut` seam"). `Authorization.SignOut` is an obsolete proxy to it and throws `InvalidOperationException` when there is no current request context.

### Deprecations and removals

**Scope note.** The deprecations below apply only to the specific `UserLogin.*` properties named in the table. Other entities in Rock have their own `LastActivityDateTime` columns (notably `ConnectionRequest`, and the `ConnectionListGridUpdateBag` view-model used by the Connection blocks); those are unrelated to authentication and are NOT in scope for deprecation.

| Item | Action |
|---|---|
| `UserLogin.LastActivityDateTime` | Deprecate fully. No core writers remain: page-load updates go to `PersonSession.LastActivityDateTime`, and API-key request activity now goes there too via the `ApiKey` `CreationSource` session (see "API key requests" subsection). Readers (Active Users block, Data Automation job) move to `PersonSession`. The Data Automation job counts only sessions where the person signed in: it excludes `Impersonation` and `UserToken` sessions, which never updated `UserLogin.LastActivityDateTime` either. |
| `UserLogin.IsOnLine` | Deprecate, and remove ALL writers wholesale. The new model derives "is the user online?" from `PersonSession.LastActivityDateTime`, so there is no boolean flag to clear on app start/stop or on logout. Deleted: `MarkOnlineUsersOffline()` (it lived in `RockApplicationStartupHelper`, which is gone), the `Session_End` handler's offline-flag write (the handler is now an empty shell), and every `UpdateUserLastActivity.Message.Send( ..., IsOnline = false )` call from logout paths. Readers (Active Users block) move to `PersonSession`. The obsolete message says to treat a person as online when one of their active sessions has a recent `LastActivityDateTime`; the Active Users block uses a 30-minute window, because `IsActive` alone spans the whole session lifetime. The bus task's `IsOnline` property is deprecated alongside. |
| `UpdateUserLastActivity` bus task | Deprecate. Add a new `UpdatePersonSessionLastActivity` bus task that updates `PersonSession.LastActivityDateTime`. The new task name pairs with the new entity, and a clean split (rather than a property-deprecation pass on the old task) avoids leaving the legacy message class half-meaningful for plugins still on the old API. Core no longer sends the old message, but its `Execute` still writes to `UserLogin` when a plugin sends it. |
| `UserLogin.IsAuthenticated`, `UserLogin.IsTwoFactorAuthenticated` | Mark `[Obsolete]` and `[RockObsolete( "21.0" )]`, but keep their bodies functional. Both properties retain their signatures and now reflect the current request's `PersonSession`: `IsAuthenticated` is true for an active, non-impersonated session, and `IsTwoFactorAuthenticated` defers to `RockRequestContext.MeetsRequirement( MultiFactor )`. Their original semantics depended on the WebForms auth ticket's `UserData` payload (which the new cookie format does not carry), so this PersonSession-backed bridge is the faithful replacement. Known C# consumers are updated to read the session through `RockRequestContext`: `Rock.Blocks/Security/ChangePassword.cs` and `RockWeb/Blocks/Security/Authorize.ascx.cs` only check `IsImpersonated()`, and `Rock/Web/UI/RockPage.cs` uses `IsAccountProtectionTwoFactorRequirementSatisfied()`. The `[Obsolete]` attribute is the deprecation notice for C# callers; the bodies are deliberately NOT collapsed to `return false`. An earlier revision of this spec collapsed them to force Lava authors to notice (Lava has no obsolete-warning surface), but that would silently break Lava templates and plugins reading these properties with no transition period. Retaining the functional bridge keeps existing templates and plugins working through the deprecation window; removing or neutering the bodies happens in a later release once that window has passed. |
| Legacy cookie upgrade seam (`PersonSessionService.UpgradeLegacyCookieForRequest`, public; the internal `UpgradeLegacyTicket`; `Authorization.GetUserData` and `IAuthenticationTicketUserData`) | Ship marked `[Obsolete]` and `[RockObsolete( "21.0" )]` from day one. `FindOrCreateLegacyUpgradeSession` is not marked obsolete; it is internal and is removed with the rest. The methods are introduced specifically to bridge the rollout window and have no long-term role. Per the standard Rock deprecation cadence this targets actual removal around Rock v23. The timing is safe because the default forms-authentication cookie lifetime is 30 days (`web.config` sets `timeout="43200"` minutes, and the legacy ticket used `FormsAuthentication.Timeout` as its lifetime), so after any Rock instance has been on a release that issues only new-format cookies for at least 30 days, every legacy `.ROCK` cookie in the wild has organically expired or been replaced. Mobile clients are expected to migrate organically at next app launch via `MobileController.GetLaunchPacket` (based on inspection of the client repo). TV clients that never re-authenticate will lose their session at removal and be prompted to log in; this is acceptable given the multi-year grace window and the option for a TV client release to wire up the launch-packet token any time before sunset. The `CreationSource = Legacy` enum value is NOT deprecated alongside; it remains in place so historical `PersonSession` rows continue to report their origin correctly after the upgrade code is removed. |

`UserLogin.LastLoginDateTime` is set only on actual credential entry (password or impersonation) and is preserved as-is.

**Legacy login/logout helpers.** Beyond the items in the table above, every login/logout method that operated directly on `HttpContext`, `FormsAuthentication`, or the auth cookie is marked `[Obsolete]` and `[RockObsolete( "21.0" )]`, with a message naming its replacement. The obsolete markers serve two purposes: (1) compiler warnings surface any internal Rock callers missed during the sweep, and (2) plugin authors get a multi-version warning window before the methods are removed (following the standard Rock deprecation cadence, around Rock v23 for v21-marked items). As built:

- **`Authorization.SetAuthCookie( userName, isPersisted, isImpersonated[, isTwoFactorAuthenticated] )`** no longer writes a `FormsAuthenticationTicket`. It starts a new-format `Component` session for the user name through `PersonSessionService.StartSessionForUserName` and writes the new cookie. It is still used by published plugins (the Subsplash plugin 3.1.1 calls it with `isPersisted: false`), and a legacy ticket would not have worked: the upgrade path drops non-persistent tickets, so the plugin's user would have been anonymous on the next request. It honors `isPersisted` and `isTwoFactorAuthenticated` (stamping MFA recency to now), refuses unknown, unconfirmed, locked-out and PIN logins and logins with no person by doing nothing, deactivates any prior session on the request, regenerates the browser-session id when the person changes, and throws `NotSupportedException` for `isImpersonated: true` (use `PersonSessionService.ImpersonatePerson`) and `InvalidOperationException` when there is no current request context. The `expiresIn` overload was deleted.
- **`Authorization.GetAuthCookie`** was already private on develop; it and its helpers were deleted.
- **`Authorization.GetSimpleAuthCookie`** issues a new-format value through `FindOrCreateDeviceComponentSession` (see "Mobile and TV device authentication").
- **`Authorization.SignOut`** proxies `PersonSessionService.SignOut`.
- **Also obsoleted:** `PersonService.GetCurrentPerson`, `Person.GetImpersonatedUser`, `MobileHelper.GetAuthenticationToken( string )`, `TvHelper.GetAuthenticationTokenFromPerson` and `GetAuthenticationTokenFromUsername` (the overloads without a request context), and `UserLoginService.GetCurrentUser( bool )`, which now ignores `userIsOnline`.

### Touch-points to update

The list below is **not exhaustive**. It captures the call sites the design audit specifically identified, but the implementation sweep will surface more, especially once the legacy login/logout helpers are marked `[Obsolete]` (see "Legacy login/logout helpers" above) and the compiler starts flagging every internal caller. Treat this list as a starting set; assume additional touch-points will be discovered and addressed during implementation.

- Active Users block.
- Rock Cleanup job: mark sessions inactive once `ExpiresDateTime` passes.
- Data Automation job: re-activate people based on `PersonSession.LastActivityDateTime`, excluding `Impersonation` and `UserToken` sessions.
- All places with bespoke recency / step-up logic move to `MeetsRequirement()`.
- `AuthController.Login` (`Rock.Rest/Controllers/AuthController.cs`): **No behavior change.** Continues to produce a `Component` `PersonSession` with MFA recency stamped to `Now`, preserving the endpoint's current `isTwoFactorAuthenticated: true` semantics. The implementer MUST add an engineering note at the method body stating that this endpoint stamps MFA recency without verifying a second factor, that the security concern is intentionally deferred to the v2 REST conversion, and that the v2 replacement endpoint MUST coordinate with the product owner on the desired behavior before going live. Retrofitting the legacy endpoint risks breaking external API consumers that depend on the current MFA-equivalence semantics; a new endpoint is the right place to make the change.
- `RejectAuthenticationCookiesIssuedBefore` (setting in `Rock/Security/SecuritySettings.cs`): redirect the kill-switch check from the cookie ticket's `IssueDate` to `PersonSession.IssuedDateTime`. The check fires after cookie validation has resolved a `PersonSession.Guid` and the session is loaded. Sessions whose `IssuedDateTime` precedes the threshold are marked inactive and the cookie is expired. This also closes the long-standing weakness where the kill switch could be bypassed by anyone whose cookie had been reissued (the new `IssuedDateTime` reflects the session's actual start, not the cookie's last refresh). The new-format check lives inside `ResolveSessionForRequest`, which runs through the lazy factory (see "Cookie container" in Design), and only fires when the configured threshold is not in the future; legacy cookies hit the same check after the upgrade path has populated `PersonSession.IssuedDateTime` from `ticket.IssueDate`. The legacy kill-switch block that pre-dates cookie resolution remains in `Application_BeginRequest`.

## Pre-Implementation Research

The items below are NOT design decisions; they are behaviors of the existing system that must be understood before the new implementation can faithfully replicate or intentionally diverge from them. Each item should be investigated and the findings folded back into the spec (as updates to Design or Test Plan) before coding begins.

### Other auth flows (research complete)

All items in this list have been resolved through code investigation and product decisions:

- **SignalR real-time hub authentication.** Resolved by product decision. The hub consumes the existing `.ROCK` cookie session so the current `PersonSession` is available to hub actions; the hub never creates a session. There is no "login via SignalR" path. See Design ("SignalR real-time hubs").
- **Stream-based chat authentication via `ChatHelper.GetChatUserAuthenticationAsync`.** Resolved as unrelated. The method returns the data required to log a Rock person in to the external Stream chat service (the mobile app talks directly to Stream). No `PersonSession` interaction; no spec impact.
- **Auth0 plugin auth flow.** Alive code, no special handling needed. The Auth0 plugin (`Rock.Security.Authentication.Auth0/Auth0Authentication.cs`) is registered via MEF auto-discovery and implements `IExternalRedirectAuthentication`. The OAuth redirect callback flows through the Obsidian Login block (`Rock.Blocks/Security/Login.cs`), which iterates active external-redirect providers, casts to `IExternalRedirectAuthentication`, validates the return, and then calls the standard `Authenticate` method. Auth0 itself never calls `SetAuthCookie`; cookie issuance is centralized in the Login block. Under the new model, the Login block's former `Authorization.SetAuthCookie` call is replaced by the standard `StartComponentSession` + save + `SetAuthCookie` pipeline (`CreationSource = Component`), and Auth0 (and any other `IExternalRedirectAuthentication` provider) is covered automatically without Auth0-specific work.
- **Mobile/TV equivalents of `RejectAuthenticationCookiesIssuedBefore`.** No gap. Mobile and TV clients send the encrypted ticket as a `.ROCK` cookie (not in the `Authorization` header, contrary to the original research finding). Their requests resolve through the same cookie path as a browser, so the new-format kill-switch check in `ResolveSessionForRequest` (and the legacy block in `Application_BeginRequest` for legacy tickets) covers them. Verified through the actual cookie-vs-header transport check, correcting the earlier audit assumption. No new open question needed for this.
- **`FormsAuthentication.RedirectToLoginPage()` callers.** The former callers were generic fallback redirects for a site with no configured login page. None remain; `RockPage` and `AttendanceSelfEntry` now call `Site.RedirectToLoginPage( true )`.

## Test Plan

The implementation MUST be accompanied by unit and integration tests covering the lifecycle, recency, and impersonation behaviors described in Design. This section is a starter; it is expected to grow during implementation as additional edge cases surface.

### Test classification

Rock has three flavors of test. Pick the cheapest one that can faithfully exercise the behavior under test; do not use a heavier flavor "just to be safe."

- **Plain unit tests.** Pure logic with no database access. Example: parsing or formatting a `DateTime`, computing a recency threshold from a window in minutes, evaluating an `AuthenticationStrength` mapping given a populated `PersonSession` POCO.
- **Mocked-database unit tests.** Use Rock's mocked `RockContext` helpers to exercise patterns with limited database needs: simple reads and writes, cache loads (e.g. `CampusCache`), find-or-create logic that does NOT depend on `PreSave` / `PostSave` hooks. A worked example is `Rock.Tests\Model\ScheduleServiceTests.cs` in the `UpdateScheduleDates_ShouldNotCreateScheduleDates_WhenScheduleIsNotActive` test: the test seeds a `Schedule` into a mocked context, the code under test queries for the schedule and writes related records, and the test asserts on the resulting state, all without a real database. The mocked-database pattern is roughly **thousands of times faster** than full integration tests, so prefer it whenever the behavior under test does not depend on `PreSave` / `PostSave` hooks, direct SQL, or transaction semantics.
- **Full integration tests.** Required when the behavior under test touches `PreSave` / `PostSave` hooks, direct-SQL upserts, transactional save semantics, unique-index races, or external services. The database image is built once (about 2 minutes, from the sample data loader); after that a container starts per test class from a warm pool, and `[IsolatedTestDatabase]` (used by every `PersonSessionService` integration test) forces a restart. Reserve them for cases where nothing lighter will work.

Concrete guidance for this spec:

- The `InactiveDateTime`-stamped-in-`PreSave` invariant (`Test Plan / PersonSession entity invariants` below) is a **full integration test**; it depends on the `PreSave` hook firing.
- The `IsActive` defaults, `GetAuthenticationStrength` mapping, and `MeetsRequirement` policy tests are **plain unit tests**, pure logic over a POCO.
- The `FindOrCreate*` insert-and-retry behavior (`Test Plan / API-key requests` "Concurrent API-key requests..." bullet) and the `InteractionSession` upsert race are **full integration tests**; they depend on real unique indexes and SQL.
- Most session-resolution, composite-key-lookup, and cookie-format tests can be **mocked-database** tests; they read and write `PersonSession` rows but do not rely on hooks.

When new test bullets are added below or during implementation, tag them with the flavor where it is not obvious, so the reviewer knows whether a fast feedback loop is available.

### `PersonSession` entity invariants

- `IsActive` defaults to `true` on creation.
- `InactiveDateTime` is null while `IsActive` is true.
- Setting `IsActive = false` via the service stamps `InactiveDateTime` in `PreSave`. Direct caller writes to `InactiveDateTime` are rejected (compile-time, private setter).

### Strength mapping

- `GetAuthenticationStrength` returns `NotAuthenticated` for a null session.
- `GetAuthenticationStrength` returns `NotAuthenticated` for a session with `IsActive = false`.
- `GetAuthenticationStrength` returns `Authenticated` when the session is active but neither step-up nor MFA timestamp is within window.
- `GetAuthenticationStrength` returns `Elevated` when `LastStepUpAuthenticationDateTime` is within window.
- `GetAuthenticationStrength` returns `MultiFactor` when `LastMultiFactorAuthenticationDateTime` is within window.
- `MultiFactor` is reported when both windows are satisfied (strongest applicable wins).

### `MeetsRequirement` policy

- `MeetsRequirement(Elevated)` is true when strength is `Elevated` or `MultiFactor`.
- `MeetsRequirement(MultiFactor)` is true only when strength is `MultiFactor`.
- Both return false for a `NotAuthenticated` session.

### Impersonation: query helpers

- `IsImpersonated` returns false for `CreationSource = Component`, `Unknown`, `Legacy`, or `ApiKey`.
- `IsImpersonated` returns true for `CreationSource = Impersonation` or `UserToken`.
- `GetImpersonatorSession` returns the prior session for an `Impersonation` session whose `PersonSessionAdminImpersonationSettings.ImpersonatorPersonSessionGuid` resolves to a valid `PersonSession` row.
- `GetImpersonatorSession` returns null for `UserToken` sessions.
- `GetImpersonatorSession` returns null for `Component` sessions.
- `EndImpersonationAndRestore` on an `Impersonation` session marks the current session inactive and returns the impersonator's session.
- `EndImpersonationAndRestore` on an `Impersonation` session whose prior `PersonSession` row is missing returns null AND marks current inactive (the impersonation does not silently continue).
- `ImpersonatePerson` succeeds when the admin's browser has no `InteractionSession` row yet.
- `EndImpersonationAndRestore` on a `UserToken` throws exception.
- `EndImpersonationAndRestore` on a `Component` throws exception.
- Admin-impersonation creation copies `LastStepUpAuthenticationDateTime` from the impersonator's prior session to the new impersonation session.
- Admin-impersonation creation copies `LastMultiFactorAuthenticationDateTime` from the impersonator's prior session to the new impersonation session.
- Admin-impersonation creation when the impersonator's prior session has null recency timestamps leaves the new session's recency timestamps null (no-op copy, not stamped to now).
- `EndImpersonationAndRestore` does NOT modify the restored session's recency timestamps.
- `UserToken` session creation leaves `LastStepUpAuthenticationDateTime` and `LastMultiFactorAuthenticationDateTime` null.
- A request authenticated solely via a `UserToken` session returns `Authenticated` strength, not `Elevated` or `MultiFactor`, and `MeetsRequirement(MultiFactor)` returns false.
- `IsAccountProtectionTwoFactorRequirementSatisfied` (plain unit tests):
  - true for a session that completed MFA long ago (outside the recency window), even though its strength is only `Authenticated`;
  - false for `Component`, `UserToken`, `Legacy` and `ApiKey` sessions that never completed MFA;
  - true for an `Impersonation` session with no MFA;
  - false for an inactive session.
- A person in a two-factor-required Account Protection Profile who reaches a page through a `UserToken` session is signed out and sent to the login page (`RockPage`, manual check).

### Impersonation: admin-impersonation handoff

- Initiating admin impersonation from the Person Bio block creates exactly one new `PersonSession` row (with `CreationSource = Impersonation`) and writes NO `PersonToken` row.
- After the handoff redirect, the next request resolves the new `.ROCK` cookie to the impersonation `PersonSession` and the current user is the impersonated person (not the admin).
- The redirect target URL emitted by the Bio block contains no `rckipid` query parameter and no other token artifact.
- `PersonToken.TimesUsed` is unchanged across the entire admin-impersonation flow; the table is not read or written by the new handoff.
- `HistoryLogin` continues to record the impersonation start (the audit row is written by the impersonation start path, not by `PersonToken`). A nested impersonation names the admin who originally signed in.
- A `UserToken` session start writes a `HistoryLogin` row with the `Person Token` login context.
- `ImpersonatePerson` refuses a `UserToken` session, and a session that has not completed two-factor when the admin's profile requires it.
- Signing out, or signing in as someone else, while impersonating ends the impersonation and the admin's own session. The admin's sessions on other devices are unchanged.

### Device type capture

- `PersonSession` creation resolves the request's User-Agent to an `InteractionDeviceType` row via the standard find-or-create pattern and stamps `InteractionDeviceTypeId` on the new session.
- A request with a brand-new UA string creates exactly one new `InteractionDeviceType` row even under concurrent first-request creates (upsert pattern, matches `Interaction` behavior).
- A request with a UA string that already has an `InteractionDeviceType` row reuses that row; the `InteractionDeviceType` table is not written.
- A request with no UA string (server-side, SignalR, OIDC) leaves `PersonSession.InteractionDeviceTypeId` null without error.
- Deleting an `InteractionDeviceType` row is blocked by FK constraint when an active or historical `PersonSession` references it (`WillCascadeOnDelete( false )`). The session row is preserved; the operator must clear the reference before the device type can be removed. (Matches Rock's no-cascade default for shared infrastructure rows.)

### Impersonation: `ProcessImpersonationToken` matrix

The full state matrix. The "Current session" column shows `CreationSource`-for-target; "Token" shows token-for-target. Same letter means same person.

| Current session | Token | Expected outcome | Status |
|---|---|---|---|
| Anonymous | Valid token for X | Create `UserToken`-for-X | Redirect required |
| Anonymous | Invalid / expired token | No session to end; request stays anonymous (rule 1) | Redirect required (clean URL) |
| `UserToken` from token T1 for X | Same token T1 | No new session row, no `TimesUsed` increment (rule 2) | Redirect required (clean URL) |
| `UserToken` from token T1 for X | Different token T2 for X | Mark inactive, create `UserToken`-for-X from T2 (rule 5) | Redirect required |
| `UserToken`-for-X | Token for Y | Mark inactive, create `UserToken`-for-Y | Redirect required |
| `Impersonation` (admin A → person B) | Token for A | Abandon impersonation, create `UserToken`-for-A | Redirect required |
| `Impersonation` (admin A → person B) | Token for B | Abandon impersonation, create `UserToken`-for-B | Redirect required |
| `Impersonation` (admin A → person B) | Token for C | Abandon impersonation, create `UserToken`-for-C | Redirect required |
| `Component`-for-X | Token for X | No session change (rule 4); user is already viewing own data; `TimesUsed` still increments | Redirect required (clean URL) |
| `Component`-for-X | Token for Y | Mark inactive, create `UserToken`-for-Y | Redirect required |
| Any | Token that is expired, revoked, or beyond `UsageLimit` | Mark current session inactive (rule 1); user becomes anonymous | Redirect required (clean URL) |
| Any | Token page-scoped to page A, presented via `rckipid` while targeting page B (or a non-page context, `currentPageId == null`) | Treated as an unusable token (rule 1): mark current session inactive; user becomes anonymous | Redirect required (clean URL) |
| `UserToken`-for-X (page-scoped to page A) | (navigation to page B, no `rckipid`) | Per-request re-validation (`RevalidateUserTokenSession`) returns `PageScopeMiss`; the session ends and page B loads anonymously | n/a (not Pattern B; this is a separate per-request check) |
| `UserToken`-for-X (page-scoped to page A) | (REST call with no page id) | Not scope-checked; the call runs as X | n/a |

### Cookie format and upgrade

- Cookie carrying a valid `PersonSession.Guid` resolves to that session.
- Cookie with tampered Guid (signature mismatch) is rejected; request is unauthenticated.
- A session whose `UserLogin` is locked out (`IsLockedOut == true`) is signed out on resolution: `ResolveSessionForRequest` returns null, marks the session inactive, and expires the cookie. (This eviction lives in `ResolveSessionForRequest`, so it applies to every cookie-authenticated request type, not just WebForms page loads.)
- A session whose `UserLogin` is no longer confirmed (`IsConfirmed != true`) is signed out on resolution, same as the locked-out case.
- Legacy `FormsAuthenticationTicket` with `IsImpersonated = true` is dropped on first request; the request is unauthenticated and no `PersonSession` is created.
- Legacy `FormsAuthenticationTicket` with `IsPersistent = false` is dropped on first request; the request is unauthenticated and no `PersonSession` is created. (The user unchecked "remember me"; honoring that intent matters more than avoiding the re-login.)
- Legacy `FormsAuthenticationTicket` with `IsImpersonated = false`, `IsPersistent = true`, and a valid `UserLogin` name upgrades to a new `PersonSession` with `CreationSource = Legacy` and `IssuedDateTime = ticket.IssueDate`. A second request presenting the same legacy cookie resolves to the same row (composite-key lookup hits) and does not create a duplicate.
- Upgrade sets `LastStepUpAuthenticationDateTime` and `LastMultiFactorAuthenticationDateTime` to null, so the upgraded session reports `Authenticated`, not `Elevated` or `MultiFactor`.
- A legacy ticket with `IsTwoFactorAuthenticated = true` upgrades with `LastMultiFactorAuthenticationDateTime` set to the ticket's `IssueDate`; for a ticket issued moments ago the value is capped just outside the recency window, so the session still does not report `MultiFactor`.
- A legacy ticket whose `UserLogin` is unknown, unconfirmed, locked out, or a PIN login is dropped.
- A legacy ticket whose upgraded `Legacy` row was later signed out is dropped; presenting it again does not sign the person back in.
- A legacy ticket past half its lifetime finds the same `Legacy` row on every request, even though ASP.NET renews it in memory with a new `IssueDate`.
- The upgraded row's `IssuedDateTime` is the ticket's `IssueDate` in organization time, truncated to whole seconds, so the second request's lookup matches.
- When the server and organization time zones differ, a web ticket's issue date is converted to organization time and a mobile or TV ticket's is not, both for the upgraded row and for the kill switch.
- A session whose `IssuedDateTime` is before the `RejectAuthenticationCookiesIssuedBefore` setting is marked inactive on first request and its cookie is expired.
- A session whose cookie was recently reissued, but whose `PersonSession.IssuedDateTime` precedes the kill-switch threshold, is still rejected (closes the prior bypass-via-reissue weakness).
- Cookie payload round-trips: a cookie issued with `iat = T` round-trips through encrypt/decrypt and reads back as `iat = T` (plain unit test).
- A valid payload encrypted with `EncryptString`, or for another purpose, does not decode as a cookie.
- A cookie whose `iat` is older than `FormsAuthentication.Timeout / 2` triggers reissue: the response carries a fresh `Set-Cookie` with a new `iat` (current `RockDateTime.Now`) and a refreshed `Expires` attribute. The `sid` is unchanged.
- A cookie whose `iat` is younger than `FormsAuthentication.Timeout / 2` does NOT trigger reissue: no `Set-Cookie` header on the response.
- Reissue does NOT change `PersonSession.IssuedDateTime` (kill-switch correctness is preserved across reissue).
- A cookie that decrypts via an `OldDataEncryptionKey{n}` triggers reissue with the current `DataEncryptionKey`, regardless of `iat` age.
- A cookie with an older payload `v` than the current payload version triggers reissue at the current `v`, regardless of `iat` age.
- Non-persistent sessions: the cookie is emitted without an `Expires` attribute, and is still reissued at half-life (again without `Expires`) so an active user is not cut off by the server-side cookie age limit.
- A cookie whose `iat` is older than the auth cookie timeout is rejected and expired without touching the session row, even when the session is active.

### Obsolete `Authorization.SetAuthCookie` (plugin compatibility)

- Starts a non-persistent `Component` session for the user name, writes the new-format cookie, and attaches the session to the request.
- `isTwoFactorAuthenticated: true` stamps MFA recency.
- Unknown, locked-out, unconfirmed and PIN logins create no session.
- Signing in as a different person deactivates the prior session on the request and regenerates the browser-session id.

### Activity tracking

- `LastActivityDateTime` advances when the activity bus task fires after the throttle window.
- `LastActivityDateTime` does NOT advance when the activity bus task fires within the throttle window.

### Lifecycle and cleanup

- Sessions past `ExpiresDateTime` are marked inactive by the Rock Cleanup job.
- Inactive sessions are NOT deleted by the Rock Cleanup job.
- Marking inactive stamps `InactiveDateTime`.
- Deleting a `UserLogin` marks its active sessions inactive and stamps `InactiveDateTime`. Sessions that had already ended, sessions of other logins, and sessions without a login are unchanged.
- A `UserLogin` delete that fails leaves the login's sessions active.
- An active session with a null `UserLoginId` is signed out on its next request, unless it is an `Impersonation` or `UserToken` session.
- An `Impersonation` session is signed out on its next request when the admin's own session is missing, inactive or expired, or the admin's login is locked out, unconfirmed or deleted. The same holds when the impersonation was started from another impersonation.
- A `UserToken` session is signed out on its next request of any kind when its token was deleted or has expired, or the person's profile no longer allows tokens. A used-up token does not end it.
- Only Rock Administrators may view `PersonSession` records by default. The `AddPersonSessionModel` migration adds explicit rules on the entity type, because the Global Default rules let all users view, and those win over an `IsAllowedByDefault` override.

### API-key requests

- `GetApiKeyUserLogin` returns the login (with its person) for a usable key, and null for an unknown key, an unconfirmed or locked-out login, or a REST key whose person record is inactive.
- `SignInWithApiKey` sets the identity, attaches an `ApiKey` session, and reuses it on the next request.
- First API-key request for a `UserLogin.ApiKey` creates a `PersonSession` with `CreationSource = ApiKey`, `IsPersistent = true` (long-lived; durable across requests), and `ExpiresDateTime = null`.
- Subsequent API-key requests from the same `ApiKey` reuse the existing active `PersonSession`; no new row is created.
- API-key requests trigger the `UpdatePersonSessionLastActivity` bus task (throttled the same way browser requests are).
- API-key requests do NOT create `InteractionSession` rows (unchanged from current behavior).
- Concurrent API-key requests for the same `UserLogin` (parallel inserts on first use) result in exactly one active `PersonSession` row, not duplicates (`IX_UserLoginId_ActiveApiKey` plus insert-and-retry).
- Deleting a `UserLogin` that has an active `ApiKey` `PersonSession` marks the session inactive and sets its `UserLoginId` to null via `ON DELETE SET NULL`; the historical row is preserved.
- An API-key request whose `UserLogin` was deleted (no row matches the key) authenticates as unauthenticated; the orphaned `PersonSession` is not resurrected.
- JWT (`HeaderTokens.JWT`) and ASOS bearer-token requests do NOT create a `PersonSession` and do NOT trigger the activity bus task.

### Mobile and TV device authentication

- Mobile login creates a `PersonSession` with `CreationSource = Component` and `IsPersistent = true`.
- TV login creates a `PersonSession` with `CreationSource = Component` and `IsPersistent = true`.
- `GetCookieValue` returns a non-empty opaque string for a valid session.
- `GetCookieValue` does NOT access `HttpContext` (verify via a test harness that runs without an `HttpContext.Current`).
- Device token refresh (the device presents its own cookie for the same `UserLogin`) returns a cookie value pointing at the presented session; no new `PersonSession` row is created.
- A device login never reuses another client's session for the same `UserLogin` (for example the person's web session).
- Mobile login as a different person on a device that already had a session creates a new `PersonSession` and marks the prior session inactive.
- A mobile/TV request carrying the cookie value as a `Cookie: .ROCK=...` header resolves to a `PersonSession` through the same lazy factory used for browser cookies and triggers the `UpdatePersonSessionLastActivity` bus task.
- A mobile/TV request whose `PersonSession` is inactive or expired is rejected; the principal is not populated.

### `InteractionSession` integration

- An interaction write for a browser session with no `InteractionSession` row inserts one with the request's `PersonSessionId` (stamp at creation).
- An interaction write for an existing row whose `PersonSessionId` is null or different updates it in place (adopt by update; no new row). This covers login mid-visit and the legacy cookie upgrade, because both keep the browser-session id.
- Login as a different person regenerates the browser-session id, so the next interaction creates a new `InteractionSession` row.
- Logout regenerates the browser-session id, so the next interaction creates a new row with `PersonSessionId = null`.
- Concurrent first-request race: two requests for the same brand-new browser session arrive concurrently, one anonymous and one authenticated. Exactly one `InteractionSession` row is created (the unique key on `InteractionSession.Guid` mediates), and a later authenticated interaction leaves `PersonSessionId` set.
- A `PersonSessionId` posted to `WriteInteractions` is ignored, and the request's session is used.
- Interactions uploaded by a signed-in mobile or TV app link their `InteractionSession` to the request's session. An anonymous upload does not remove an existing link.
- Interactions sent with an API key are not linked to the `ApiKey` session.

### Known coverage gaps

These bullets above have no automated test yet:

- **Impersonation:** restore leaves recency unchanged; the next request after the admin handoff resolves to the impersonation session; the Bio action's URL has no `rckipid`; `ImpersonatePerson` writes `HistoryLogin`.
- **Device type:** concurrent first-UA create; a request with no UA leaves the id null; deleting a referenced `InteractionDeviceType` is blocked.
- **Matrix:** the three `Impersonation` rows (tokens for A, B and C) share one test.
- **Cookie:** old-key reissue; non-persistent cookies are reissued without `Expires`; tamper detection through `ResolveSessionForRequest`.
- **API key:** the bus task fires; no `InteractionSession` is created; concurrent first use; JWT and ASOS create no session.
- **Mobile and TV:** a `Cookie: .ROCK=` header resolves and fires activity.
- **InteractionSession:** the SQL-level upsert and the link methods are tested, but not the mobile and TV endpoints themselves. Regeneration on login as a different person and on logout, the race, and adoption after a legacy upgrade have no tests.
- **Data Automation:** the site-login query excluding `Impersonation` and `UserToken` sessions is in a private job method with no test.
- **Account Protection Profile:** the `RockPage` sign-out and redirect is a manual check.


## Out of Scope

The following came up during design but are explicitly NOT addressed by this spec. They are noted here so future implementers don't try to retrofit them and so reviewers know the boundary.

- **`HistoryLogin.PersonSessionId` correlation.** Adding a `PersonSessionId` column to `HistoryLogin` would let "when did this session start, what audit record was written?" be answered in a single join. Useful but not required for `PersonSession` itself to function. A follow-on enhancement if the correlation becomes valuable.
- **Platform-wide PII / retention policy for User-Agent strings.** Rock already stores UA strings indefinitely in several tables, including `InteractionDeviceType.DeviceTypeData`. `PersonSession` reuses `InteractionDeviceType` via `InteractionDeviceTypeId` and inherits that same behavior; this spec does not introduce a UA-strip horizon or a retention policy.
- **Remote session revocation / "sign out everywhere".** `Authorization.SignOut()` continues to invalidate only the current session; the corresponding `PersonSession` is marked inactive and the current cookie is expired. A future feature can layer on top: a UI that lists a person's active `PersonSession` rows and lets the person (or an admin) flip selected sessions to `IsActive = false`. The data model already supports this (querying `PersonSession` for a `PersonAliasId` with `IsActive = true`), but the UI and authorization story for that feature are out of scope here.

## Considered but Rejected

### Store the User-Agent string directly on `PersonSession`
Rejected. A `UserAgent` (nvarchar) column on the session row would be one column on the same row and no join, which is attractive for forensics queries. Rejected in favor of `InteractionDeviceTypeId` because `InteractionDeviceType` already stores the raw UA string in `DeviceTypeData` plus pre-parsed `ClientType`, `OperatingSystem`, and `Application` fields, and its rows are deduplicated across all `Interaction` and `InteractionSession` rows that share the same UA. The parsed fields are valuable for the "new device" email use case and any future admin-facing session UI; re-parsing the UA per read or per row would be wasted work. Aligning `PersonSession` with the same pattern `Interaction` and `InteractionSession` already follow trades a single join for free deduplication and ready-made parsed fields.

### Stamp `LastMultiFactorAuthenticationDateTime = Now` on `UserToken` session creation
Rejected. Today's `ProcessImpersonation` (`Rock/Web/UI/RockPage.cs:2096,2163`) force-sets `isTwoFactorAuthenticated: true` on the reissued cookie for `rckipid` email-link flows, which lets a recipient bypass an MFA-required page just by following the link. Preserving that behavior in the new model would carry forward what is effectively a latent bypass: `IsTwoFactorAuthenticated` is consumed by `RockPage` exclusively when the requested page is marked as requiring two-factor authentication, and that single check is exactly the protection an MFA-required page is supposed to enforce. Under the new model, MFA-required pages enforce that requirement consistently; recipients of `rckipid` links to MFA-gated pages are prompted to authenticate properly. Admin impersonation is unaffected; it copies recency from the impersonator's prior session, which is settled in Design ("Impersonation: two distinct cases").

### Write a `PersonToken` row for admin impersonation
Rejected. Today's admin-impersonation flow creates a `PersonToken` with `UsageLimit = 1` purely as a handoff mechanism: the Person Bio block creates the token, redirects with `rckipid`, the token is consumed on the next page load, and the token is effectively disabled. Nothing reads the row after that single consumption; the audit event is captured by `HistoryLogin`, not by `PersonToken`. Under the new model the handoff is performed entirely server-side through the new `PersonSession` row and the reissued `.ROCK` cookie: the Bio block calls `StartImpersonationSession`, saves, calls `SetAuthCookie`, and redirects to a clean URL. The `PersonToken` write would be vestigial. `PersonToken` is reserved exclusively for user-token (`rckipid` email link) flows under the new model. Admin and user-token flows already diverge in every other respect; making them share a `PersonToken` write just to preserve an unread row is not worth the coupling.

### Keep `UserLogin.LastActivityDateTime` alive, scoped to API-key callers only
Rejected. This was the minimal-disruption option for API-key activity tracking: stop writing the column from page loads but keep writing it from API-key request handling. Rejected because the column would become a half-deprecated "ghost column" with mixed meaning (some readers expecting the old broad semantic, some expecting the new API-key-only semantic). The cleaner path is to deprecate `UserLogin.LastActivityDateTime` fully and route API-key activity through a `PersonSession` with `CreationSource = ApiKey`, which the spec now adopts (see "API key requests" subsection).

### Move API keys out of `UserLogin` entirely (into `PersonSession`)
Rejected for this spec; deferred to a follow-on. The architecturally cleanest end-state would be: `UserLogin.ApiKey` goes away, an "API key" IS a `PersonSession` with `CreationSource = ApiKey` and a queryable `ApiKey` column. But that requires a data migration plus a sweep of every reader of `UserLogin.ApiKey`, which is a bigger change than this spec should absorb. The adopted approach (keep the key on `UserLogin`, find-or-create a `PersonSession` on each API-key request) puts the foundation in place; if the full migration is pursued later, it builds on this work rather than reworking it.

### Make MFA a recency check on the same field as step-up
Rejected. Industry practice distinguishes "user proved themselves recently" from "user proved themselves recently *with a second factor*". Conflating the two would lose the ability to gate features specifically behind MFA.

### Delete expired sessions instead of marking inactive
Rejected. Retaining inactive rows preserves historical reporting (when did this user last have a session, on what device, with what component) and gives forensics a trail. Storage cost is negligible compared to the lost signal.

### Track a `CommunicationId` for new-session notification emails
Rejected (excluded from scope). Finding "the email that was sent for this session" has no clear consumer; the standard communication record is sufficient.

### Force logout on rollout
Rejected. Existing `.ROCK` cookies can be upgraded transparently to a new `PersonSession` using the embedded `UserLogin` name. No reason to inconvenience users.

### Use a single `AuthenticationLevel` enum for both the session's strength and a block's requirement
Rejected. Future requirements (`TrustedNetwork`, IP allow-list, device-bound, etc.) describe properties of the request, not the session, and have no analog on the strength side. Keeping the two enums separate prevents one from polluting the other.

### Name the entity `UserSession`
Rejected. `UserSession` is the industry-standard term (OWASP, NIST, Auth0, Okta, Keycloak, ASP.NET, Firebase all use it) and pairs grammatically with the existing `UserLogin` table. It was the working name during the original proposal. The reason for choosing `PersonSession` instead: Rock names tables after the non-null parent relationship (`PersonAlias`, `PersonAttribute`, `PersonSearchKey`, `PersonHistory`, `PersonViewed`), and on this entity `UserLoginId` is nullable while `PersonAliasId` is required. Calling it `UserSession` would imply a relationship the schema does not enforce and would read as a contradiction for impersonation and passwordless flows. Industry "user" maps cleanly to Rock's "Person" for this purpose. Readers searching for "user session" should still find this entity via the spec and a class-level comment noting the synonym.

## Related

- `UserLastActivityTransaction` (deprecated in v13, scheduled for removal as part of this work)
- `AuthenticationComponent.IsConfiguredForTwoFactorAuthentication()` (used for MFA detection in v1)
- "Document Interaction Session Findings" (referenced in proposal; capture link when published)
