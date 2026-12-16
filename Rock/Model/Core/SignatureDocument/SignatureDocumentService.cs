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
using System.Data.Entity;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using Rock.Data;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Model
{
    /// <summary>
    /// Service/Data Access class for <see cref="Rock.Model.SignatureDocument"/> entity objects.
    /// </summary>
    public partial class SignatureDocumentService 
    {
        /// <summary>
        /// Returns an enumerable collection of <see cref="Rock.Model.SignatureDocument">SignatureDocuments</see> that belong to a specified <see cref="Rock.Model.SignatureDocumentTemplate"/> retrieved by the SignatureDocumentTemplate's SignatureDocumentTemplateId.
        /// </summary>
        /// <param name="definedTypeId">A <see cref="System.Int32"/> representing the SignatureDocumentTemplateId of the <see cref="Rock.Model.SignatureDocumentTemplate"/> to retrieve <see cref="Rock.Model.SignatureDocument">SignatureDocuments</see> for.</param>
        /// <returns>An enumerable collection of <see cref="Rock.Model.SignatureDocument">SignatureDocuments</see> that belong to the specified <see cref="Rock.Model.SignatureDocumentTemplate"/>. The <see cref="Rock.Model.SignatureDocument">SignatureDocuments</see> will 
        /// be ordered by the <see cref="SignatureDocument">SignatureDocument's</see> Order property.</returns>
        public IOrderedQueryable<SignatureDocument> GetBySignatureDocumentTemplateId( int definedTypeId )
        {
            return Queryable()
                .Where( t => t.SignatureDocumentTemplateId == definedTypeId )
                .OrderBy( t => t.Name );
        }

        /// <summary>
        /// Gets the by document key.
        /// </summary>
        /// <param name="documentKey">The document key.</param>
        /// <returns></returns>
        public SignatureDocument GetByDocumentKey( string documentKey )
        {
            return this.Queryable().Where( d => d.DocumentKey == documentKey ).FirstOrDefault();
        }

        /// <summary>
        /// Calculates the signature verification hash from the data contained
        /// in the document.
        /// </summary>
        /// <returns>System.String.</returns>
        public static string CalculateSignatureVerificationHash( SignatureDocument document )
        {
            /* 02/11/2022 MDP

            The SignatureVerificationHash can be used to verify that nothing about the signed document or signature has
            changed since it was originally signed.

            To do that we'll have use xxHash on the signature related data that we store in SignatureDocument (see fields that we use below).
            This hash will be stored in the SignedDocument record and also in the Signed Document PDF.

            NOTE: CalculateSignatureVerificationHash must be deterministic. So don't change the implementation without approval.

            */

            string signedDateTimeData;
            if ( document.SignedDateTime.HasValue )
            {
                // to make sure DateTime has same precision when coming back out of the database, make it DateTimeKind.Unspecified and rounded to closest millisecond.
                var signedDateTime = document.SignedDateTime.Value;
                var consistentDateTime = new DateTime( signedDateTime.Year, signedDateTime.Month, signedDateTime.Day, signedDateTime.Hour, signedDateTime.Minute, signedDateTime.Second, signedDateTime.Millisecond, DateTimeKind.Unspecified );

                signedDateTimeData = consistentDateTime.ToISO8601DateString();
            }
            else
            {
                signedDateTimeData = string.Empty;
            }

            // to make to we get a deterministic hash, concat the data (vs using JSON, etc)
            var concatString = $@"{document.SignedDocumentText}|
{document.SignedClientIp}|
{document.SignedClientUserAgent}|
{signedDateTimeData}|
{document.SignedByPersonAliasId}|
{document.SignatureData}|
{document.SignedName}";

            // Hash in a way that'll will
            string hashed;
            using ( var crypt = new SHA1Managed() )
            {
                var hash = crypt.ComputeHash( Encoding.UTF8.GetBytes( concatString ) );
                var hashBase64 = Convert.ToBase64String( hash );

                // Replace base64's special chars /+= https://en.wikipedia.org/wiki/Base64 with "x".
                // This is an intentional modification to the base64 data to make it look
                // more friendly. We understand it is a non-reversable change - meaning we can't
                // decode the base64 data back to the hashed binary data.
                hashed = hashBase64.Replace( '/', 'x' ).Replace( '+', 'x' ).Replace( '=', 'x' );
            }

            const string revisionPrefix = "A";

            // prepend with a revision just in case we have a future change to the implementation
            var verificationHash = $"{revisionPrefix}{hashed}";

            return verificationHash;
        }

        /// <summary>
        /// Gets whether a person may view a signed document file whose parent is a signature document template.
        /// </summary>
        /// <remarks>
        /// The signer and the people the document applies to or is assigned to are always allowed.
        /// Otherwise a View rule on the template, or on the template entity type, that matches
        /// the person decides. When no rule matches, people who manage the related registration
        /// instance, group or workflow are allowed, and the file type security decides for everyone else.
        /// </remarks>
        /// <param name="binaryFileId">The identifier of the signed document file.</param>
        /// <param name="signatureDocumentTemplate">The template the file was signed from.</param>
        /// <param name="person">The person requesting the file, or <c>null</c> for an anonymous visitor.</param>
        /// <returns><c>true</c> if allowed, <c>false</c> if not allowed, or <c>null</c> when the file type security decides.</returns>
        internal bool? GetSignedFileViewAuthorization( int binaryFileId, SignatureDocumentTemplate signatureDocumentTemplate, Person person )
        {
            var templateAuthorization = Authorization.AuthorizedForEntity( signatureDocumentTemplate, Authorization.VIEW, person )
                ?? Authorization.AuthorizedForEntity( new SignatureDocumentTemplate(), Authorization.VIEW, person );

            if ( templateAuthorization == true || person == null )
            {
                return templateAuthorization;
            }

            var documents = GetSignedFileDocuments( binaryFileId );

            // The people named on a document keep access even when a template rule denies them.
            var isPartyToDocument = documents.Any( d => d.SignedByPersonId == person.Id
                || d.AppliesToPersonId == person.Id
                || d.AssignedToPersonId == person.Id );

            if ( isPartyToDocument )
            {
                return true;
            }

            if ( templateAuthorization == false )
            {
                return false;
            }

            if ( ManagesSourceOfSignedFile( documents, person ) )
            {
                return true;
            }

            return null;
        }

        /// <summary>
        /// Gets the signature documents that use the file, with the people named on each.
        /// </summary>
        /// <param name="binaryFileId">The identifier of the signed document file.</param>
        /// <returns>The documents that use the file.</returns>
        private List<SignedFileDocument> GetSignedFileDocuments( int binaryFileId )
        {
            return Queryable()
                .AsNoTracking()
                .Where( d => d.BinaryFileId == binaryFileId )
                .Select( d => new SignedFileDocument
                {
                    Id = d.Id,
                    SignatureDocumentTemplateId = d.SignatureDocumentTemplateId,
                    EntityTypeId = d.EntityTypeId,
                    EntityId = d.EntityId,
                    SignedByPersonId = ( int? ) d.SignedByPersonAlias.PersonId,
                    AppliesToPersonId = ( int? ) d.AppliesToPersonAlias.PersonId,
                    AssignedToPersonId = ( int? ) d.AssignedToPersonAlias.PersonId
                } )
                .ToList();
        }

        /// <summary>
        /// Determines whether a person manages the registration instance, group or workflow that any of the documents belongs to.
        /// </summary>
        /// <param name="documents">The documents that use the signed file.</param>
        /// <param name="person">The person requesting the file.</param>
        /// <returns><c>true</c> if the person manages the source of one of the documents; otherwise <c>false</c>.</returns>
        private bool ManagesSourceOfSignedFile( List<SignedFileDocument> documents, Person person )
        {
            if ( !documents.Any() )
            {
                return false;
            }

            var rockContext = ( RockContext ) Context;
            var documentIds = documents.Select( d => d.Id ).ToList();

            var registrationInstanceIds = new RegistrationRegistrantService( rockContext )
                .Queryable()
                .Where( r => r.SignatureDocumentId.HasValue && documentIds.Contains( r.SignatureDocumentId.Value ) )
                .Select( r => r.Registration.RegistrationInstanceId );

            var registrationInstances = new RegistrationInstanceService( rockContext )
                .Queryable()
                .Where( ri => registrationInstanceIds.Contains( ri.Id ) )
                .ToList();

            if ( registrationInstances.Any( ri => ri.IsAuthorized( Authorization.EDIT, person ) || ri.IsAuthorized( Authorization.ADMINISTRATE, person ) ) )
            {
                return true;
            }

            var templateIds = documents.Select( d => d.SignatureDocumentTemplateId ).Distinct().ToList();
            var appliesToPersonIds = documents
                .Where( d => d.AppliesToPersonId.HasValue )
                .Select( d => d.AppliesToPersonId.Value )
                .Distinct()
                .ToList();

            if ( appliesToPersonIds.Any() )
            {
                var groups = new GroupService( rockContext )
                    .Queryable()
                    .Where( g => g.RequiredSignatureDocumentTemplateId.HasValue
                        && templateIds.Contains( g.RequiredSignatureDocumentTemplateId.Value )
                        && g.Members.Any( m => !m.IsArchived
                            && m.GroupMemberStatus == GroupMemberStatus.Active
                            && appliesToPersonIds.Contains( m.PersonId ) ) )
                    .ToList();

                if ( groups.Any( g => g.IsAuthorized( Authorization.EDIT, person ) || g.IsAuthorized( Authorization.MANAGE_MEMBERS, person ) ) )
                {
                    return true;
                }
            }

            var workflowEntityTypeId = EntityTypeCache.GetId<Workflow>();
            var workflowIds = documents
                .Where( d => d.EntityTypeId.HasValue && d.EntityTypeId == workflowEntityTypeId && d.EntityId.HasValue )
                .Select( d => d.EntityId.Value )
                .Distinct()
                .ToList();

            if ( !workflowIds.Any() )
            {
                return false;
            }

            /*
                12/02/26 - JMH

                Workflow View is too broad to grant access to a signed document. Approvers are
                recognized by Edit on the workflow or by an assignment to one of its activities.
                A person assigned directly keeps access after the activity completes, since they
                acted on the document. A group assignment counts only while the activity is open
                and the group is active, because those groups are often broad.

                Reason: Workflow approvers keep access without opening it to everyone.
            */
            var workflows = new WorkflowService( rockContext )
                .Queryable()
                .Where( w => workflowIds.Contains( w.Id ) )
                .ToList();

            if ( workflows.Any( w => w.IsAuthorized( Authorization.EDIT, person ) ) )
            {
                return true;
            }

            return new WorkflowActivityService( rockContext )
                .Queryable()
                .Any( a => workflowIds.Contains( a.WorkflowId )
                    && ( ( a.AssignedPersonAliasId.HasValue && a.AssignedPersonAlias.PersonId == person.Id )
                        || ( a.AssignedGroupId.HasValue
                            && !a.CompletedDateTime.HasValue
                            && a.AssignedGroup.IsActive
                            && !a.AssignedGroup.IsArchived
                            && a.AssignedGroup.Members.Any( m => m.PersonId == person.Id
                                && m.GroupMemberStatus == GroupMemberStatus.Active
                                && !m.IsArchived ) ) ) );
        }

        /// <summary>
        /// A signature document that uses a signed file, with the people named on it.
        /// </summary>
        private sealed class SignedFileDocument
        {
            /// <summary>
            /// Gets or sets the signature document identifier.
            /// </summary>
            public int Id { get; set; }

            /// <summary>
            /// Gets or sets the template the document was signed from.
            /// </summary>
            public int SignatureDocumentTemplateId { get; set; }

            /// <summary>
            /// Gets or sets the entity type of the record the document belongs to, such as a workflow.
            /// </summary>
            public int? EntityTypeId { get; set; }

            /// <summary>
            /// Gets or sets the identifier of the record the document belongs to.
            /// </summary>
            public int? EntityId { get; set; }

            /// <summary>
            /// Gets or sets the person who signed the document.
            /// </summary>
            public int? SignedByPersonId { get; set; }

            /// <summary>
            /// Gets or sets the person the document applies to.
            /// </summary>
            public int? AppliesToPersonId { get; set; }

            /// <summary>
            /// Gets or sets the person the document is assigned to.
            /// </summary>
            public int? AssignedToPersonId { get; set; }
        }
    }
}
