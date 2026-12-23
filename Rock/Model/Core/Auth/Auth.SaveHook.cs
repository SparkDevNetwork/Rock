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
using System.Linq;

using Rock.Data;

namespace Rock.Model
{
    public partial class Auth
    {
        /// <summary>
        /// Save hook implementation for <see cref="Auth"/>.
        /// </summary>
        /// <seealso cref="Rock.Data.EntitySaveHook{TEntity}" />
        internal class SaveHook : EntitySaveHook<Auth>
        {
            /// <summary>
            /// The cached rule sets (entity type, entity and action) this rule
            /// belonged to before the save and belongs to after it.
            /// </summary>
            private readonly List<(int EntityTypeId, int EntityId, string Action)> _cacheKeys = new List<(int EntityTypeId, int EntityId, string Action)>();

            /// <summary>
            /// Called before the save operation is executed.
            /// </summary>
            protected override void PreSave()
            {
                var auth = this.Entity as Auth;

                var rockContext = this.RockContext;
                if ( rockContext != null &&
                    ( State == EntityContextState.Added || State == EntityContextState.Modified || State == EntityContextState.Deleted ) )
                {
                    var authAuditLogService = new AuthAuditLogService( rockContext );
                    var authAuditLog = new AuthAuditLog();
                    authAuditLog.EntityTypeId = auth.EntityTypeId;
                    authAuditLog.EntityId = auth.EntityId;
                    authAuditLog.Action = auth.Action;
                    authAuditLog.ChangeDateTime = RockDateTime.Now;
                    authAuditLog.SpecialRole = auth.SpecialRole;
                    authAuditLog.ChangeByPersonAliasId = rockContext.GetCurrentPersonAliasId();

                    authAuditLogService.Add( authAuditLog );

                    if ( State == EntityContextState.Added )
                    {
                        authAuditLog.GroupId = auth.GroupId;
                        authAuditLog.PersonAliasId = auth.PersonAliasId;
                        authAuditLog.ChangeType = ChangeType.Add;
                    }
                    else if ( State == EntityContextState.Modified )
                    {
                        authAuditLog.GroupId = auth.GroupId;
                        authAuditLog.PersonAliasId = auth.PersonAliasId;
                        authAuditLog.ChangeType = ChangeType.Modify;
                    }
                    else
                    {
                        authAuditLog.GroupId = this.Entry.OriginalValues[nameof( Auth.GroupId )] as int?;
                        authAuditLog.PersonAliasId = this.Entry.OriginalValues[nameof( Auth.PersonAliasId )] as int?;
                        authAuditLog.ChangeType = ChangeType.Delete;
                    }

                    if ( State == EntityContextState.Added || State == EntityContextState.Modified )
                    {
                        authAuditLog.PostAllowOrDeny = auth.AllowOrDeny;
                        authAuditLog.PostOrder = auth.Order;
                    }

                    if ( State == EntityContextState.Modified || State == EntityContextState.Deleted )
                    {
                        authAuditLog.PreAllowOrDeny = this.Entry.OriginalValues[nameof( Auth.AllowOrDeny )] as string;
                        authAuditLog.PreOrder = this.Entry.OriginalValues[nameof( Auth.Order )] as int?;
                    }
                }

                if ( State == EntityContextState.Added || State == EntityContextState.Modified )
                {
                    AddCacheKey( auth.EntityTypeId, auth.EntityId, auth.Action );
                }

                if ( State == EntityContextState.Modified || State == EntityContextState.Deleted )
                {
                    var originalEntityTypeId = this.Entry.OriginalValues[nameof( Auth.EntityTypeId )] as int?;

                    if ( originalEntityTypeId.HasValue )
                    {
                        AddCacheKey( originalEntityTypeId.Value,
                            this.Entry.OriginalValues[nameof( Auth.EntityId )] as int?,
                            this.Entry.OriginalValues[nameof( Auth.Action )] as string );
                    }
                }

                foreach ( var cacheKey in _cacheKeys )
                {
                    Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.RecordSecurityRuleChange( rockContext, cacheKey.EntityTypeId, cacheKey.EntityId, cacheKey.Action );
                }

                base.PreSave();
            }

            /// <summary>
            /// Called after the save operation has been executed.
            /// </summary>
            protected override void PostSave()
            {
                /*
                    12/07/2026 - MSE

                    Many paths that save rules, such as the REST API, never
                    refreshed the authorization cache. The cache never expires,
                    so a removed or changed rule kept being enforced until a
                    restart. Every rule save now refreshes the cached rule sets
                    it touched, using the same RefreshAction call the Security
                    dialog makes. Callers that still refresh
                    on their own just refresh twice, which is harmless.

                    The refresh waits until the save is committed: post save
                    hooks already run after the commit, and one queued action
                    refreshes each rule set once per commit, however many rules
                    were saved. RefreshAction opens its own context, so inside a
                    WrapTransaction it reads committed rules and never waits on
                    the request's own locks. A raw BeginTransaction or
                    TransactionScope runs the after commit queue before its
                    commit; no core path saves rules that way. Hooks of a rolled
                    back save stay queued and run on the context's next save,
                    which is harmless.

                    RefreshAction reads only EntityId 0 for entity 0, but the
                    cache files rules with a null EntityId under 0 too, so a
                    refresh there would drop them. Rule sets for entity 0, and
                    any failed refresh, clear the whole cache once instead.

                    Reason: Saved rules must take effect at once.
                */
                var rockContext = this.RockContext;

                if ( rockContext != null && _cacheKeys.Count > 0 )
                {
                    var refreshOptions = rockContext.GetOrCreateOptions<CacheRefreshOptions>();

                    foreach ( var cacheKey in _cacheKeys )
                    {
                        refreshOptions.Add( cacheKey );
                    }

                    if ( !refreshOptions.IsRefreshQueued )
                    {
                        refreshOptions.IsRefreshQueued = true;
                        rockContext.ExecuteAfterCommit( () => RefreshCache( refreshOptions ) );
                    }
                }

                base.PostSave();
            }

            /// <summary>
            /// Adds a cached rule set to refresh, unless it has no action.
            /// </summary>
            /// <param name="entityTypeId">The entity type identifier.</param>
            /// <param name="entityId">The entity identifier, or <c>null</c> for the entity type itself.</param>
            /// <param name="action">The action.</param>
            private void AddCacheKey( int entityTypeId, int? entityId, string action )
            {
                if ( action.IsNullOrWhiteSpace() )
                {
                    return;
                }

                // The cache files rules with no entity under entity 0.
                _cacheKeys.Add( ( entityTypeId, entityId ?? 0, action ) );
            }

            /// <summary>
            /// Refreshes every cached rule set queued on the context, or clears
            /// the whole cache once when needed, then empties the queue so the
            /// next commit starts fresh.
            /// </summary>
            /// <param name="refreshOptions">The rule sets queued on the context.</param>
            private static void RefreshCache( CacheRefreshOptions refreshOptions )
            {
                var cacheKeys = refreshOptions.CacheKeys.ToList();

                refreshOptions.CacheKeys.Clear();
                refreshOptions.IsRefreshQueued = false;

                var clearCache = false;

                foreach ( var cacheKey in cacheKeys )
                {
                    // Entity 0 also holds rules with a null EntityId, which
                    // RefreshAction does not load. See the note in PostSave.
                    if ( cacheKey.EntityId == 0 )
                    {
                        clearCache = true;
                        continue;
                    }

                    try
                    {
                        Rock.Security.Authorization.RefreshAction( cacheKey.EntityTypeId, cacheKey.EntityId, cacheKey.Action );
                    }
                    catch ( Exception ex )
                    {
                        // Log and keep going, then clear below so a failed or
                        // half reset rule set cannot stay stale.
                        ExceptionLogService.LogException( ex );
                        clearCache = true;
                    }
                }

                if ( clearCache )
                {
                    try
                    {
                        Rock.Security.Authorization.Clear();
                    }
                    catch ( Exception ex )
                    {
                        ExceptionLogService.LogException( ex );
                    }
                }
            }

            /// <summary>
            /// Custom options object to store the unique set of cached rule
            /// sets to refresh after the changes have been committed.
            /// </summary>
            private class CacheRefreshOptions
            {
                /// <summary>
                /// Gets the cached rule sets to refresh.
                /// </summary>
                /// <value>The cached rule sets to refresh.</value>
                public List<(int EntityTypeId, int EntityId, string Action)> CacheKeys { get; } = new List<(int EntityTypeId, int EntityId, string Action)>();

                /// <summary>
                /// Gets or sets a value indicating whether a refresh has been
                /// queued to run after the commit.
                /// </summary>
                /// <value><c>true</c> if a refresh is queued; otherwise, <c>false</c>.</value>
                public bool IsRefreshQueued { get; set; }

                /// <summary>
                /// Adds a cached rule set unless it is already listed. Actions
                /// are compared without case, the way the cache files them.
                /// </summary>
                /// <param name="cacheKey">The cached rule set.</param>
                public void Add( (int EntityTypeId, int EntityId, string Action) cacheKey )
                {
                    var isListed = CacheKeys.Any( k => k.EntityTypeId == cacheKey.EntityTypeId
                        && k.EntityId == cacheKey.EntityId
                        && string.Equals( k.Action, cacheKey.Action, StringComparison.OrdinalIgnoreCase ) );

                    if ( !isListed )
                    {
                        CacheKeys.Add( cacheKey );
                    }
                }
            }
        }
    }
}
