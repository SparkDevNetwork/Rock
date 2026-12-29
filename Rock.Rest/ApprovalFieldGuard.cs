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

#if REVIEW_NET
using DbEntityEntry = Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry;
#else
using System.Data.Entity.Infrastructure;
#endif

using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Rest
{
    /*
        12/08/26 - JMH

        The generic v1 and v2 REST writes copy every posted column, so a caller who may edit a
        record could also set its approval or moderation values. Those values may only be set by
        callers who hold the approval permission the matching Rock block requires. One table of
        rules keeps the v1 controllers and the code generated v2 controllers in step. Entity types
        without a rule are not changed.

        Reason: Editors must not approve their own content through REST.
    */

    /// <summary>
    /// Keeps REST callers without the approval permission from setting the approval
    /// and moderation values of content channel items, event items, notes, HTML content
    /// and communications.
    /// </summary>
    internal static class ApprovalFieldGuard
    {
        /// <summary>
        /// The text that marks an HTML content entity value as shared by every block with the same context name.
        /// </summary>
        private const string SharedContextNameMarker = "&ContextName=";

        /// <summary>
        /// The audit columns Rock sets on save. A change to them is not an edit of the record's content.
        /// </summary>
        private static readonly HashSet<string> AuditPropertyNames = new HashSet<string>( StringComparer.Ordinal )
        {
            nameof( IModel.CreatedByPersonAliasId ),
            nameof( IModel.ModifiedByPersonAliasId ),
            nameof( IModel.CreatedDateTime ),
            nameof( IModel.ModifiedDateTime )
        };

        /// <summary>
        /// Prepares a new entity before it is added so it does not take approval values
        /// from a caller who may not approve it.
        /// </summary>
        /// <param name="entity">The posted entity that is about to be added.</param>
        /// <param name="person">The person making the request.</param>
        /// <returns>An error message when the entity must be refused; otherwise <c>null</c>.</returns>
        internal static string ApplyToNew( IEntity entity, Person person )
        {
            if ( entity is HtmlContent htmlContent && !IsContextNameAllowed( htmlContent ) )
            {
                return "The context name does not match the block.";
            }

            if ( IsRestricted( entity, person, null ) )
            {
                ResetApproval( entity );
            }

            return null;
        }

        /// <summary>
        /// Checks the approval values of an existing entity after the posted values
        /// were applied, and either restores the stored values or names the first one
        /// the caller may not change.
        /// </summary>
        /// <param name="context">The context that tracks the entity and holds its stored values.</param>
        /// <param name="entity">The tracked entity with the posted values applied.</param>
        /// <param name="person">The person making the request.</param>
        /// <param name="isRestoreEnabled"><c>true</c> to put the stored values back (PUT); <c>false</c> to report the first changed value instead (PATCH).</param>
        /// <returns>The name of the property the caller may not change, or <c>null</c> when the entity may be saved.</returns>
        internal static string ApplyToUpdate( DbContext context, IEntity entity, Person person, bool isRestoreEnabled )
        {
            var entry = context.Entry( entity );

            if ( entity is HtmlContent htmlContent )
            {
                var isEntityValueChanged = IsChanged( entry, nameof( HtmlContent.EntityValue ) );
                var isBlockChanged = IsChanged( entry, nameof( HtmlContent.BlockId ) );

                if ( ( isEntityValueChanged || isBlockChanged ) && !IsContextNameAllowed( htmlContent ) )
                {
                    if ( !isRestoreEnabled )
                    {
                        return isEntityValueChanged ? nameof( HtmlContent.EntityValue ) : nameof( HtmlContent.BlockId );
                    }

                    Restore( entry, nameof( HtmlContent.EntityValue ) );
                    Restore( entry, nameof( HtmlContent.BlockId ) );
                }
            }

            /*
                12/08/26 - JMH

                A record can be moved to a channel, note type or block that does not need approval,
                approved there, and moved back. Judging it by both the stored and the posted parent
                keeps the approval values protected on the way out. On the way in, the record is
                reset below because its approval values do not change in that request.

                Reason: Moving a record must not carry approval into a parent that requires it.
            */
            var isRestrictedByPostedParent = IsRestricted( entity, person, context );
            var isRestrictedByStoredParent = IsRestrictedByStoredParent( entry, entity, person );

            if ( !isRestrictedByPostedParent && !isRestrictedByStoredParent )
            {
                return null;
            }

            var protectedPropertyNames = GetProtectedPropertyNames( entity ).ToList();

            foreach ( var propertyName in protectedPropertyNames )
            {
                if ( !IsChanged( entry, propertyName ) )
                {
                    continue;
                }

                if ( !isRestoreEnabled )
                {
                    return propertyName;
                }

                Restore( entry, propertyName );
            }

            if ( isRestrictedByPostedParent && IsEditThatResetsApproval( entry, entity, protectedPropertyNames ) )
            {
                ResetApproval( entity );
            }

            return null;
        }

        /// <summary>
        /// Sends a record back for approval after a caller who may not approve it changed its attribute values.
        /// </summary>
        /// <param name="entity">The tracked entity whose attribute values changed.</param>
        /// <param name="person">The person making the request.</param>
        /// <param name="context">The context that tracks the entity.</param>
        /// <returns><c>true</c> if the approval values were reset and the entity must be saved; otherwise <c>false</c>.</returns>
        /// <remarks>Event items are left as they are, since an edit does not send them back for approval.</remarks>
        internal static bool ApplyToAttributeEdit( IEntity entity, Person person, DbContext context )
        {
            var isResetOnEdit = entity is ContentChannelItem
                || ( entity is Rock.Model.Communication communication && communication.Status == CommunicationStatus.Approved );

            if ( !isResetOnEdit || !IsRestricted( entity, person, context ) )
            {
                return false;
            }

            ResetApproval( entity );

            return true;
        }

        /// <summary>
        /// Determines whether the edit sends the record back for approval, as the matching
        /// Rock block does when someone who may not approve it saves a change.
        /// </summary>
        /// <param name="entry">The entry of the tracked entity.</param>
        /// <param name="entity">The tracked entity with the posted values applied.</param>
        /// <param name="protectedPropertyNames">The approval properties, which do not count as an edit.</param>
        /// <returns><c>true</c> if the approval values must be reset; otherwise <c>false</c>.</returns>
        private static bool IsEditThatResetsApproval( DbEntityEntry entry, IEntity entity, ICollection<string> protectedPropertyNames )
        {
            switch ( entity )
            {
                case ContentChannelItem _:
                    return HasContentChanged( entry, protectedPropertyNames );

                case Note _:
                    // The note save hook resets approval when the text changes.
                    return IsChanged( entry, nameof( Note.NoteTypeId ) );

                case HtmlContent _:
                    // The context, version and date window decide which approved content is shown.
                    return HasContentChanged( entry, protectedPropertyNames );

                case Rock.Model.Communication communication:
                    {
                        // The entry blocks only edit a communication before it is approved, so an
                        // edit of an approved one goes back to the approver.
                        var isStillApproved = communication.Status == CommunicationStatus.Approved
                            && Equals( entry.OriginalValues[nameof( Rock.Model.Communication.Status )], CommunicationStatus.Approved );

                        return isStillApproved && HasContentChanged( entry, protectedPropertyNames );
                    }

                default:
                    return false;
            }
        }

        /// <summary>
        /// Clears the approval values of the entity so it waits for an approver.
        /// </summary>
        /// <param name="entity">The entity with the posted values applied.</param>
        private static void ResetApproval( IEntity entity )
        {
            switch ( entity )
            {
                case ContentChannelItem item:
                    item.Status = ContentChannelItemStatus.PendingApproval;
                    item.ApprovedByPersonAliasId = null;
                    item.ApprovedDateTime = null;
                    break;

                case EventItem eventItem:
                    eventItem.IsApproved = false;
                    eventItem.ApprovedByPersonAliasId = null;
                    eventItem.ApprovedOnDateTime = null;
                    break;

                case Note note:
                    note.ApprovalStatus = NoteApprovalStatus.PendingApproval;
                    note.ApprovedByPersonAliasId = null;
                    note.ApprovedDateTime = null;
                    break;

                case HtmlContent htmlContent:
                    htmlContent.IsApproved = false;
                    htmlContent.ApprovedByPersonAliasId = null;
                    htmlContent.ApprovedDateTime = null;
                    break;

                case Rock.Model.Communication communication:
                    if ( communication.Status == CommunicationStatus.Approved || communication.Status == CommunicationStatus.Denied )
                    {
                        // A new communication starts as a draft; an edited one goes back for approval.
                        communication.Status = communication.Id == 0 ? CommunicationStatus.Draft : CommunicationStatus.PendingApproval;
                    }

                    communication.ReviewerPersonAliasId = null;
                    communication.ReviewedDateTime = null;
                    communication.ReviewerNote = null;
                    break;
            }
        }

        /// <summary>
        /// Determines whether the entity has an approval rule that applies to it and the person may not approve it.
        /// </summary>
        /// <param name="entity">The entity with the posted values applied.</param>
        /// <param name="person">The person making the request.</param>
        /// <param name="rockContext">The context used to read related records, or <c>null</c> for a new entity.</param>
        /// <returns><c>true</c> if the approval values must be protected from the person; otherwise <c>false</c>.</returns>
        private static bool IsRestricted( IEntity entity, Person person, DbContext rockContext )
        {
            switch ( entity )
            {
                case ContentChannelItem item:
                    return IsContentChannelRestricted( item.ContentChannelId, person );

                case EventItem eventItem:
                    return !IsEventItemApprover( eventItem, person, rockContext );

                case Note note:
                    return IsNoteTypeRestricted( note.NoteTypeId, person );

                case HtmlContent htmlContent:
                    return IsHtmlContentRestricted( htmlContent.BlockId, htmlContent.EntityValue, person );

                case Rock.Model.Communication communication:
                    return !IsCommunicationApprover( communication, person );

                default:
                    return false;
            }
        }

        /// <summary>
        /// Determines whether the parent the entity is stored under requires approval the person may not give.
        /// </summary>
        /// <param name="entry">The entry of the tracked entity.</param>
        /// <param name="entity">The tracked entity.</param>
        /// <param name="person">The person making the request.</param>
        /// <returns><c>true</c> if the stored parent protects the approval values from the person; otherwise <c>false</c>.</returns>
        private static bool IsRestrictedByStoredParent( DbEntityEntry entry, IEntity entity, Person person )
        {
            switch ( entity )
            {
                case ContentChannelItem _:
                    return IsContentChannelRestricted( ( int ) entry.OriginalValues[nameof( ContentChannelItem.ContentChannelId )], person );

                case Note _:
                    return IsNoteTypeRestricted( ( int ) entry.OriginalValues[nameof( Note.NoteTypeId )], person );

                case HtmlContent _:
                    return IsHtmlContentRestricted( entry.OriginalValues[nameof( HtmlContent.BlockId )] as int?, entry.OriginalValues[nameof( HtmlContent.EntityValue )] as string, person );

                default:
                    return false;
            }
        }

        /// <summary>
        /// Determines whether items in the content channel need approval the person may not give.
        /// </summary>
        /// <param name="contentChannelId">The content channel identifier.</param>
        /// <param name="person">The person making the request.</param>
        /// <returns><c>true</c> if the person may not approve items in the channel and the channel uses approval; otherwise <c>false</c>.</returns>
        private static bool IsContentChannelRestricted( int contentChannelId, Person person )
        {
            var channel = ContentChannelCache.Get( contentChannelId );
            var isApprovalUsed = channel != null
                && channel.RequiresApproval
                && channel.ContentChannelType?.DisableStatus == false;

            return isApprovalUsed && !channel.IsAuthorized( Authorization.APPROVE, person );
        }

        /// <summary>
        /// Determines whether notes of the note type need approval the person may not give.
        /// </summary>
        /// <param name="noteTypeId">The note type identifier.</param>
        /// <param name="person">The person making the request.</param>
        /// <returns><c>true</c> if the note type requires approvals and the person may not approve; otherwise <c>false</c>.</returns>
        private static bool IsNoteTypeRestricted( int noteTypeId, Person person )
        {
            // Note.IsAuthorized grants every action to the author, so ask the note type.
            var noteType = NoteTypeCache.Get( noteTypeId );

            return noteType != null
                && noteType.RequiresApprovals
                && !noteType.IsAuthorized( Authorization.APPROVE, person );
        }

        /// <summary>
        /// Determines whether HTML content needs approval the person may not give on any block that shows it.
        /// </summary>
        /// <param name="blockId">The block identifier, or <c>null</c> when the content has no block.</param>
        /// <param name="entityValue">The content's entity value.</param>
        /// <param name="person">The person making the request.</param>
        /// <returns><c>true</c> if a block that shows the content requires approval the person may not give; otherwise <c>false</c>.</returns>
        private static bool IsHtmlContentRestricted( int? blockId, string entityValue, Person person )
        {
            if ( IsHtmlBlockRestricted( blockId, person ) )
            {
                return true;
            }

            var contextName = GetSharedContextName( entityValue );

            if ( contextName.IsNullOrWhiteSpace() )
            {
                return false;
            }

            /*
                12/08/26 - JMH

                Shared content is shown by every block with the same context name, not only the
                block it is saved under. Approving it under a block that needs no approval would
                publish it on the others, so each block that shows it must allow the person to
                approve. The database compares the name without regard to case, as the content
                lookup does.

                Reason: Shared content must be approvable on every block that shows it.
            */
            var blockEntityTypeId = EntityTypeCache.Get( typeof( Block ) )?.Id;

            using ( var rockContext = new RockContext() )
            {
                var sharingBlockIds = new AttributeValueService( rockContext ).Queryable()
                    .Where( av => av.Attribute.EntityTypeId == blockEntityTypeId
                        && av.Attribute.Key == "ContextName"
                        && av.Value == contextName
                        && av.EntityId.HasValue )
                    .Select( av => av.EntityId.Value )
                    .Distinct()
                    .ToList();

                return sharingBlockIds.Any( sharingBlockId => IsHtmlBlockRestricted( sharingBlockId, person ) );
            }
        }

        /// <summary>
        /// Gets the context name of shared HTML content.
        /// </summary>
        /// <param name="entityValue">The content's entity value.</param>
        /// <returns>The context name, or <c>null</c> when the content is not shared.</returns>
        private static string GetSharedContextName( string entityValue )
        {
            var markerIndex = entityValue?.LastIndexOf( SharedContextNameMarker, StringComparison.OrdinalIgnoreCase ) ?? -1;

            return markerIndex >= 0 ? entityValue.Substring( markerIndex + SharedContextNameMarker.Length ) : null;
        }

        /// <summary>
        /// Determines whether content on the HTML block needs approval the person may not give.
        /// </summary>
        /// <param name="blockId">The block identifier, or <c>null</c> when the content has no block.</param>
        /// <param name="person">The person making the request.</param>
        /// <returns><c>true</c> if the content has no block, or the block requires approval and the person may not approve; otherwise <c>false</c>.</returns>
        private static bool IsHtmlBlockRestricted( int? blockId, Person person )
        {
            /*
                12/08/26 - JMH

                Newer Rock versions keep shared HTML content without a block when its block is
                deleted, so the id is nullable here to keep this class the same on every version.
                Content without a block has no block to grant Approve, and other blocks with the
                same context name may still show it, so only unrestricted callers may approve it.

                Reason: Content without a block has no approver.
            */
            if ( !blockId.HasValue )
            {
                return true;
            }

            var block = BlockCache.Get( blockId.Value );

            // The block applies Require Approval only when Support Versions is on.
            var isApprovalRequired = block != null
                && block.GetAttributeValue( "SupportVersions" ).AsBoolean()
                && block.GetAttributeValue( "RequireApproval" ).AsBoolean();

            return isApprovalRequired && !block.IsAuthorized( Authorization.APPROVE, person );
        }

        /// <summary>
        /// Determines whether the person may approve the event item, using the same permissions as the event item detail block.
        /// </summary>
        /// <param name="eventItem">The event item.</param>
        /// <param name="person">The person making the request.</param>
        /// <param name="rockContext">The context used to read the item's calendars, or <c>null</c> for a new item.</param>
        /// <returns><c>true</c> if the person may approve the event item; otherwise <c>false</c>.</returns>
        private static bool IsEventItemApprover( EventItem eventItem, Person person, DbContext rockContext )
        {
            if ( eventItem.IsAuthorized( Authorization.ADMINISTRATE, person ) )
            {
                return true;
            }

            // A new item is not on any calendar yet.
            if ( eventItem.Id == 0 || !( rockContext is RockContext context ) )
            {
                return false;
            }

            var eventItemId = eventItem.Id;
            var calendarIds = new EventCalendarItemService( context ).Queryable()
                .Where( i => i.EventItemId == eventItemId )
                .Select( i => i.EventCalendarId )
                .ToList();

            return calendarIds
                .Select( id => EventCalendarCache.Get( id ) )
                .Any( c => c != null
                    && ( c.IsAuthorized( Authorization.APPROVE, person ) || c.IsAuthorized( Authorization.ADMINISTRATE, person ) ) );
        }

        /// <summary>
        /// Determines whether the person may approve or deny the communication.
        /// </summary>
        /// <param name="communication">The communication.</param>
        /// <param name="person">The person making the request.</param>
        /// <returns><c>true</c> if the person holds Administrate on the communication itself or on all communications; otherwise <c>false</c>.</returns>
        private static bool IsCommunicationApprover( Rock.Model.Communication communication, Person person )
        {
            /*
                12/08/26 - JMH

                A communication takes its security from its template, and saving a personal template
                gives its creator Administrate on it. Checking a copy without the template counts only
                the rules on the communication itself and on all communications, so owning a template,
                or pointing a communication at one, does not make someone its approver.

                Reason: A personal template must not let its owner approve communications.
            */
            var communicationWithoutTemplate = new Rock.Model.Communication
            {
                Id = communication.Id,
                Guid = communication.Guid
            };

            return communicationWithoutTemplate.IsAuthorized( Authorization.ADMINISTRATE, person );
        }

        /// <summary>
        /// Gets the approval properties of the entity that a person without the approval permission may not change.
        /// </summary>
        /// <param name="entity">The entity with the posted values applied.</param>
        /// <returns>The property names, empty when the entity type has no rule.</returns>
        private static IEnumerable<string> GetProtectedPropertyNames( IEntity entity )
        {
            switch ( entity )
            {
                case ContentChannelItem _:
                    return new[] { nameof( ContentChannelItem.Status ), nameof( ContentChannelItem.ApprovedByPersonAliasId ), nameof( ContentChannelItem.ApprovedDateTime ) };

                case EventItem _:
                    return new[] { nameof( EventItem.IsApproved ), nameof( EventItem.ApprovedByPersonAliasId ), nameof( EventItem.ApprovedOnDateTime ) };

                case Note _:
                    return new[] { nameof( Note.ApprovalStatus ), nameof( Note.ApprovedByPersonAliasId ), nameof( Note.ApprovedDateTime ) };

                case HtmlContent _:
                    return new[] { nameof( HtmlContent.IsApproved ), nameof( HtmlContent.ApprovedByPersonAliasId ), nameof( HtmlContent.ApprovedDateTime ) };

                case Rock.Model.Communication communication:
                    {
                        var reviewerPropertyNames = new List<string> { nameof( Rock.Model.Communication.ReviewerPersonAliasId ), nameof( Rock.Model.Communication.ReviewedDateTime ), nameof( Rock.Model.Communication.ReviewerNote ) };

                        // Moving a communication between draft, pending approval and transient stays open to editors.
                        var isReviewStatus = communication.Status == CommunicationStatus.Approved || communication.Status == CommunicationStatus.Denied;

                        if ( isReviewStatus )
                        {
                            reviewerPropertyNames.Add( nameof( Rock.Model.Communication.Status ) );
                        }

                        return reviewerPropertyNames;
                    }

                default:
                    return Enumerable.Empty<string>();
            }
        }

        /// <summary>
        /// Determines whether the HTML content's entity value may be stored for its block.
        /// </summary>
        /// <param name="htmlContent">The HTML content with the posted values applied.</param>
        /// <returns><c>true</c> if the entity value is not shared content, or is shared content for the block's own context name; otherwise <c>false</c>.</returns>
        private static bool IsContextNameAllowed( HtmlContent htmlContent )
        {
            // Content is looked up without regard to case, so the marker is matched the same way.
            var isSharedContent = htmlContent.EntityValue != null
                && htmlContent.EntityValue.IndexOf( SharedContextNameMarker, StringComparison.OrdinalIgnoreCase ) >= 0;

            if ( !isSharedContent )
            {
                return true;
            }

            int? blockId = htmlContent.BlockId;
            var contextName = blockId.HasValue ? BlockCache.Get( blockId.Value )?.GetAttributeValue( "ContextName" ) : null;

            return contextName.IsNotNullOrWhiteSpace()
                && htmlContent.EntityValue.EndsWith( SharedContextNameMarker + contextName, StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Determines whether any column other than the approval and audit columns differs from the stored value.
        /// </summary>
        /// <param name="entry">The entry of the tracked entity.</param>
        /// <param name="protectedPropertyNames">The approval properties to ignore.</param>
        /// <returns><c>true</c> if the record's content was changed; otherwise <c>false</c>.</returns>
        private static bool HasContentChanged( DbEntityEntry entry, ICollection<string> protectedPropertyNames )
        {
#if REVIEW_NET
            var propertyNames = entry.CurrentValues.Properties.Select( p => p.Name );
#else
            var propertyNames = entry.CurrentValues.PropertyNames;
#endif

            return propertyNames
                .Where( name => !protectedPropertyNames.Contains( name ) && !AuditPropertyNames.Contains( name ) )
                .Any( name => IsChanged( entry, name ) );
        }

        /// <summary>
        /// Determines whether the property's value differs from the stored value.
        /// </summary>
        /// <param name="entry">The entry of the tracked entity.</param>
        /// <param name="propertyName">The property name.</param>
        /// <returns><c>true</c> if the value was changed; otherwise <c>false</c>.</returns>
        private static bool IsChanged( DbEntityEntry entry, string propertyName )
        {
            return !Equals( entry.CurrentValues[propertyName], entry.OriginalValues[propertyName] );
        }

        /// <summary>
        /// Puts the stored value of the property back.
        /// </summary>
        /// <param name="entry">The entry of the tracked entity.</param>
        /// <param name="propertyName">The property name.</param>
        private static void Restore( DbEntityEntry entry, string propertyName )
        {
            entry.CurrentValues[propertyName] = entry.OriginalValues[propertyName];
        }
    }
}
