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
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity.ModelConfiguration;
using System.Runtime.Serialization;

using Rock.Data;
using Rock.Enums.Security;
using Rock.Lava;
using Rock.Security;
using Rock.Utility;

namespace Rock.Model
{
    /// <summary>
    /// A message a person's AI prepared, waiting for the person to send it. A person has at most
    /// one they have not opened and one they have.
    /// </summary>
    /// <remarks>
    /// There is no generated REST endpoint, and the words are encrypted and kept out of reports and Lava.
    /// The row's Guid is the key chat sends the message under, so two windows can never post it twice;
    /// a newer message is therefore always a new row and never an edit of this one.
    /// </remarks>
    [RockDomain( "Communication" )]
    [Table( "ChatAiWaitingMessage" )]
    [DataContract]
    [HideFromReporting]
    [CodeGenExclude( CodeGenFeature.DefaultRestController )]
    [Rock.SystemGuid.EntityTypeGuid( "4A95C3D8-0E7B-4F61-B2C4-D87E1F602A33" )]
    public partial class ChatAiWaitingMessage : Entity<ChatAiWaitingMessage>
    {
        #region Entity Properties

        /// <summary>
        /// Gets or sets the primary alias of the person the row belongs to.
        /// </summary>
        [Required]
        [DataMember( IsRequired = true )]
        [Index( "IX_PersonAliasIdIsOpened", 0, IsUnique = true )]
        public int PersonAliasId { get; set; }

        /// <summary>
        /// Gets or sets whether the person has opened it. An opened message never changes and does not
        /// expire.
        /// </summary>
        [DataMember]
        [Index( "IX_PersonAliasIdIsOpened", 1, IsUnique = true )]
        public bool IsOpened { get; set; }

        /// <summary>
        /// Gets or sets the conversation it is for, or null when it is for a person there is no
        /// conversation with yet.
        /// </summary>
        [DataMember]
        public Guid? ChannelGuid { get; set; }

        /// <summary>
        /// Gets or sets the person it is for when there is no conversation yet, or null.
        /// </summary>
        [DataMember]
        public Guid? RecipientPersonAliasGuid { get; set; }

        /// <summary>
        /// Gets or sets the message whose thread it replies in, or null.
        /// </summary>
        [DataMember]
        public long? ThreadRootId { get; set; }

        /// <summary>
        /// Gets or sets the prepared words, encrypted.
        /// </summary>
        [Required]
        [HideFromReporting]
        [LavaHidden]
        [StringValidation( StringValidationProfile.Unrestricted )]
        public string EncryptedText { get; set; }

        /// <summary>
        /// Gets or sets the outside app that wrote it, or null for Rock's own assistant.
        /// </summary>
        [MaxLength( 400 )]
        [StringValidation( StringValidationProfile.Unrestricted )]
        [DataMember]
        public string ClientId { get; set; }

        /// <summary>
        /// Gets or sets the name of the app or assistant that wrote it.
        /// </summary>
        [Required]
        [MaxLength( 100 )]
        [StringValidation( StringValidationProfile.Unrestricted )]
        [DataMember]
        public string AppName { get; set; }

        /// <summary>
        /// Gets or sets when it was prepared.
        /// </summary>
        [DataMember]
        public DateTime PreparedDateTime { get; set; }

        /// <summary>
        /// Gets or sets when it is gone unless the person has opened it.
        /// </summary>
        [DataMember]
        public DateTime ExpiresDateTime { get; set; }

        #endregion Entity Properties

        #region Navigation Properties

        /// <summary>
        /// Gets or sets the person's alias.
        /// </summary>
        public virtual PersonAlias PersonAlias { get; set; }

        #endregion Navigation Properties
    }

    #region Entity Configuration

    /// <summary>
    /// ChatAiWaitingMessage Configuration class.
    /// </summary>
    public partial class ChatAiWaitingMessageConfiguration : EntityTypeConfiguration<ChatAiWaitingMessage>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ChatAiWaitingMessageConfiguration" /> class.
        /// </summary>
        public ChatAiWaitingMessageConfiguration()
        {
            this.HasRequired( r => r.PersonAlias ).WithMany().HasForeignKey( r => r.PersonAliasId ).WillCascadeOnDelete( true );
        }
    }

    #endregion Entity Configuration
}
