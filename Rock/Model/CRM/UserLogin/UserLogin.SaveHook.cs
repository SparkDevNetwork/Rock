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
using System.Linq;

using Rock.Configuration;
using Rock.Data;
using Rock.Utility.Enums;
using Rock.Web.Cache;

namespace Rock.Model
{
    public partial class UserLogin
    {
        /// <summary>
        /// Save hook implementation for <see cref="UserLogin"/>.
        /// </summary>
        /// <seealso cref="Rock.Data.EntitySaveHook{TEntity}" />
        internal class SaveHook : EntitySaveHook<UserLogin>
        {
            private History.HistoryChangeList HistoryChanges { get; set; }

            /// <summary>
            /// Called before the save operation is executed.
            /// </summary>
            protected override void PreSave()
            {
                // Set the API Key purpose to "General" if this is an API Key UserLogin and if a purpose is not specified.
                if ( Entity.ApiKey.IsNotNullOrWhiteSpace() && !Entity.ApiKeyPurpose.HasValue )
                {
                    if ( State == EntityContextState.Added || State == EntityContextState.Modified )
                    {
                        Entity.ApiKeyPurpose = Enums.Security.ApiKeyPurpose.General;
                    }
                }

                HistoryChanges = new History.HistoryChangeList();

                switch ( State )
                {
                    case EntityContextState.Added:
                        {
                            // Get the authentication provider entity type
                            var entityType = EntityTypeCache.Get( Entity.EntityTypeId ?? 0 );
                            var change = HistoryChanges.AddChange( History.HistoryVerb.Add, History.HistoryChangeType.Record, "Authentication Provider" ).SetNewValue( entityType?.FriendlyName );

                            // Don't log Pin Authentication user names.
                            var isUserNameSensitive = ( entityType?.Guid == Rock.SystemGuid.EntityType.AUTHENTICATION_PIN.AsGuid() ) ? true : false;

                            if ( isUserNameSensitive )
                            {
                                change.SetCaption( "User Account" );
                            }

                            History.EvaluateChange( HistoryChanges, "User Login", string.Empty, Entity.UserName, isUserNameSensitive );
                            History.EvaluateChange( HistoryChanges, "Is Confirmed", null, Entity.IsConfirmed );
                            History.EvaluateChange( HistoryChanges, "Is Password Change Required", null, Entity.IsPasswordChangeRequired );
                            History.EvaluateChange( HistoryChanges, "Is Locked Out", null, Entity.IsLockedOut );

                            break;
                        }

                    case EntityContextState.Modified:
                        {
                            var entityType = EntityTypeCache.Get( Entity.EntityTypeId ?? 0 );

                            // Don't log Pin Authentication user names.
                            var isUserNameSensitive = ( entityType?.Guid == Rock.SystemGuid.EntityType.AUTHENTICATION_PIN.AsGuid() ) ? true : false;

                            History.EvaluateChange( HistoryChanges, "User Login", OriginalValues[nameof( UserLogin.UserName )].ToStringSafe(), Entity.UserName, isUserNameSensitive );
                            History.EvaluateChange( HistoryChanges, "Is Confirmed", OriginalValues[nameof( UserLogin.IsConfirmed )].ToStringSafe().AsBooleanOrNull(), Entity.IsConfirmed );
                            History.EvaluateChange( HistoryChanges, "Is Password Change Required", OriginalValues[nameof( UserLogin.IsPasswordChangeRequired )].ToStringSafe().AsBooleanOrNull(), Entity.IsPasswordChangeRequired );
                            History.EvaluateChange( HistoryChanges, "Is Locked Out", OriginalValues[nameof( UserLogin.IsLockedOut )].ToStringSafe().AsBooleanOrNull(), Entity.IsLockedOut );
                            History.EvaluateChange( HistoryChanges, "Password", OriginalValues[nameof( UserLogin.Password )].ToStringSafe(), Entity.Password, true );

                            // Did the provider type change?
                            int? origEntityTypeId = OriginalValues[nameof( UserLogin.EntityTypeId )].ToStringSafe().AsIntegerOrNull();
                            int? entityTypeId = Entity.EntityType != null ? Entity.EntityType.Id : Entity.EntityTypeId;
                            if ( !entityTypeId.Equals( origEntityTypeId ) )
                            {
                                var origProviderType = EntityTypeCache.Get( origEntityTypeId ?? 0 )?.FriendlyName;
                                var providerType = EntityTypeCache.Get( Entity.EntityTypeId ?? 0 )?.FriendlyName;
                                History.EvaluateChange( HistoryChanges, "User Login", origProviderType, providerType );
                            }

                            // Change the caption if this is a sensitive user account
                            if ( HistoryChanges.Count > 0 && isUserNameSensitive )
                            {
                                var change = HistoryChanges.FirstOrDefault();
                                change.SetCaption( "User Account" );
                            }

                            break;
                        }

                    case EntityContextState.Deleted:
                        {
                            EndActiveSessions();

                            // By this point EF has stripped out some of the data we need to save history
                            // Reload the data using a new context.
                            RockContext newRockContext = RockApp.Current.CreateRockContext();
                            var userLogin = new UserLoginService( newRockContext ).Get( Entity.Id );
                            if ( userLogin != null && userLogin.PersonId != null )
                            {
                                try
                                {
                                    var entityType = EntityTypeCache.Get( userLogin.EntityTypeId ?? 0 );
                                    var isUserNameSensitive = ( entityType?.Guid == Rock.SystemGuid.EntityType.AUTHENTICATION_PIN.AsGuid() ) ? true : false;

                                    // Get the current person to correctly ascribe the deletion / modification.
                                    var currentPersonAliasId = DbContext.GetCurrentPersonAliasId();
                                    if ( !isUserNameSensitive )
                                    {
                                        HistoryChanges.AddChange( History.HistoryVerb.Delete, History.HistoryChangeType.Record, "User Login" ).SetOldValue( userLogin.UserName );
                                        HistoryService.SaveChanges( newRockContext, typeof( Person ), Rock.SystemGuid.Category.HISTORY_PERSON_ACTIVITY.AsGuid(), userLogin.PersonId.Value, HistoryChanges, Entity.UserName, typeof( UserLogin ), Entity.Id, true, currentPersonAliasId, null );
                                    }
                                    else
                                    {
                                        HistoryChanges.AddChange( History.HistoryVerb.Delete, History.HistoryChangeType.Record, "Authentication Provider" ).SetOldValue( entityType?.FriendlyName ).SetCaption( "User Account" );
                                        HistoryService.SaveChanges( newRockContext, typeof( Person ), Rock.SystemGuid.Category.HISTORY_PERSON_ACTIVITY.AsGuid(), userLogin.PersonId.Value, HistoryChanges, entityType?.FriendlyName, typeof( UserLogin ), Entity.Id, true, currentPersonAliasId, null );
                                    }
                                }
                                catch ( Exception ex )
                                {
                                    // Just log the problem and move on...
                                    ExceptionLogService.LogException( ex );
                                }
                            }

                            HistoryChanges.Clear();
                            return;
                        }
                }

                base.PreSave();
            }

            /// <summary>
            /// Marks the active sessions that were started with this login as inactive.
            /// </summary>
            private void EndActiveSessions()
            {
                /*
                    12/15/26 - CLAUDE

                    This must happen in PreSave because the delete clears
                    PersonSession.UserLoginId, so the sessions cannot be found
                    afterwards. The sessions are loaded into the same RockContext
                    rather than bulk updated so they are saved in the same
                    transaction as the delete.

                    UserLoginId is cleared here because EF6 refuses to update a
                    row that still points at an entity being deleted. MarkInactive
                    is used because a session the context had already loaded was
                    modified by the delete itself, so its own save hook may have
                    run before this one and would not stamp InactiveDateTime.

                    PersonSessionService.ResolveSessionForRequest is what actually
                    blocks these sessions. This keeps the data accurate.

                    Reason: A session must not look active after its login is deleted.
                */
                var userLoginId = Entity.Id;
                var activeSessions = new PersonSessionService( RockContext )
                    .Queryable()
                    .Where( s => s.UserLoginId == userLoginId && s.IsActive )
                    .ToList();

                foreach ( var session in activeSessions )
                {
                    session.MarkInactive();
                    session.UserLoginId = null;
                }
            }

            /// <summary>
            /// Called after the save operation has been executed
            /// </summary>
            /// <remarks>
            /// This method is only called if <see cref="M:Rock.Data.EntitySaveHook`1.PreSave" /> returns
            /// without error.
            /// </remarks>
            protected override void PostSave()
            {
                var personId = Entity.PersonId;
                if ( personId.HasValue && State == EntityContextState.Added )
                {
                    // if EntityPerson doesn't lazy load, get it from the database using the same RockContext as this UserLogin record.
                    var userLoginPerson = Entity.Person ?? new PersonService( this.RockContext ).Get( personId.Value );

                    // If this is a new userLogin for this person, ensure that the AccountProtection profile is at least Medium.
                    // Note that if this UserLogin is deleted, we'll let the RockCleanup job re-calculate their AccountProtectionProfile.
                    if ( userLoginPerson != null && userLoginPerson.AccountProtectionProfile < AccountProtectionProfile.Medium )
                    {
                        userLoginPerson.AccountProtectionProfile = AccountProtectionProfile.Medium;
                        RockContext.SaveChanges();
                    }
                }

                if ( HistoryChanges?.Any() == true && Entity.PersonId.HasValue )
                {
                    try
                    {
                        HistoryService.SaveChanges( RockContext, typeof( Person ), Rock.SystemGuid.Category.HISTORY_PERSON_ACTIVITY.AsGuid(), Entity.PersonId.Value, HistoryChanges, Entity.UserName, typeof( UserLogin ), Entity.Id, true, Entity.ModifiedByPersonAliasId, null );
                    }
                    catch ( Exception ex )
                    {
                        // Just log the problem and move on...
                        ExceptionLogService.LogException( ex );
                    }
                }

                base.PostSave();
            }
        }
    }
}
