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
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.IO;
using System.Runtime.Serialization;

using Rock.Data;
using Rock.Lava;

namespace Rock.Model
{
    /// <summary>
    /// Represents any file that has either been uploaded to or generated and saved to Rock.
    /// </summary>
    public partial class BinaryFile : Model<BinaryFile>
    {
        /// <summary>
        /// Gets the storage provider.
        /// </summary>
        /// <value>
        /// The storage provider.
        /// </value>
        [NotMapped]
        [LavaVisible]
        public virtual Storage.ProviderComponent StorageProvider { get; private set; }

        /// <summary>
        /// Gets or sets the content stream.
        /// </summary>
        /// <value>
        /// The content stream.
        /// </value>
        [NotMapped]
        [HideFromReporting]
        public virtual Stream ContentStream
        {
            get
            {
                if ( _stream == null )
                {
                    if ( StorageProvider != null )
                    {
                        _stream = StorageProvider.GetContentStream( this );
                    }
                }
                else
                {
                    if ( _stream.CanSeek )
                    {
                        _stream.Position = 0;
                    }
                    else
                    {
                        _stream = StorageProvider.GetContentStream( this );
                    }
                }

                return _stream;
            }
            set
            {
                _stream = value;
                ContentIsDirty = true;
                ContentLastModified = RockDateTime.Now;
            }
        }
        private Stream _stream;
        internal bool ContentIsDirty = false;

        /// <summary>
        /// Gets the storage settings.
        /// </summary>
        /// <value>
        /// The storage settings.
        /// </value>
        [NotMapped]
        [HideFromReporting]
        public virtual Dictionary<string, string> StorageSettings
        {
            get
            {
                return StorageEntitySettings.FromJsonOrNull<Dictionary<string, string>>() ?? new Dictionary<string, string>();
            }
        }

        /// <summary>
        /// Sets the type of the storage entity.
        /// Should only be set by the BinaryFileService
        /// </summary>
        /// <param name="storageEntityTypeId">The storage entity type identifier.</param>
        public void SetStorageEntityTypeId( int? storageEntityTypeId )
        {
            StorageEntityTypeId = storageEntityTypeId;
        }

        /// <summary>
        /// Reads the file's content stream and converts to a string.
        /// </summary>
        /// <returns></returns>
        public string ContentsToString()
        {
            string contents = string.Empty;

            using ( var stream = this.ContentStream )
            {
                using ( var reader = new StreamReader( stream ) )
                {
                    contents = reader.ReadToEnd();
                }
            }

            return contents;
        }

        /// <summary>
        /// Checks the parent entity to see if the user has view access.
        /// </summary>
        /// <returns><c>true</c> if allow, <c>false</c> if not allowed (including a learning activity submission whose completion no longer exists), <c>null</c> if there is no parent that can be checked (none set, or it no longer exists) or the parent defers to the file type security.</returns>
        public bool? ParentEntityAllowsView( Person person )
        {
            if ( !this.ParentEntityTypeId.HasValue || !this.ParentEntityId.HasValue )
            {
                return null;
            }

            /*
                11/02/2026 - MSE

                A parent that can no longer be loaded (deleted record, unknown entity type, or an entity
                that has no security) must not grant access. Return null so the callers fall back to the
                file type security instead of treating the file as viewable.

                Reason: Files with a missing parent were delivered without any security check.
            */
            var entityType = Rock.Web.Cache.EntityTypeCache.Get( this.ParentEntityTypeId.Value )?.GetEntityType();
            if ( entityType == null )
            {
                return null;
            }

            var parentEntity = Rock.Reflection.GetIEntityForEntityType( entityType, this.ParentEntityId.Value ) as Rock.Security.ISecured;
            if ( parentEntity == null )
            {
                /*
                    12/09/26 - JMH

                    A file submitted for a learning activity is a student's own work. When its
                    completion is deleted (the student is removed from the class, or the activity
                    is deleted), the file type security would let anyone view it again.

                    Reason: Submitted files must stay private after their completion is deleted.
                */
                if ( entityType == typeof( LearningClassActivityCompletion ) )
                {
                    return false;
                }

                return null;
            }

            /*
                12/02/26 - JMH

                A signature document template is shared by every document signed from it.
                Access to a signed document depends on who signed it and which registration,
                group or workflow it belongs to, so the template alone does not decide it.

                Reason: Signed documents need access checks beyond the template.
            */
            if ( parentEntity is SignatureDocumentTemplate signatureDocumentTemplate )
            {
                using ( var rockContext = new RockContext() )
                {
                    return new SignatureDocumentService( rockContext ).GetSignedFileViewAuthorization( this.Id, signatureDocumentTemplate, person );
                }
            }

            return parentEntity.IsAuthorized( Rock.Security.Authorization.VIEW, person );
        }

        /// <summary>
        /// Gets the URL.
        /// </summary>
        /// <value>
        /// The URL.
        /// </value>
        [NotMapped]
        [DataMember]
        public virtual string Url
        {
            get
            {
                if ( StorageProvider != null )
                {
                    return StorageProvider.GetUrl( this );
                }
                else
                {
                    return Path;
                }
            }
            private set { }
        }

        /// <summary>
        /// Gets the parent authority.
        /// </summary>
        /// <value>
        /// The parent authority.
        /// </value>
        public override Security.ISecured ParentAuthority
        {
            get
            {
                return this.BinaryFileType != null ? this.BinaryFileType : base.ParentAuthority;
            }
        }
    }
}
