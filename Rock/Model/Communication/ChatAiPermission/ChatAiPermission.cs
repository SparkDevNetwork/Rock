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
using Rock.Security;
using Rock.Utility;

namespace Rock.Model
{
    /// <summary>
    /// What a person allows AI to do with their chat: one row with no app for the person's own
    /// switches, and one for each outside app that has signed in as them.
    /// </summary>
    /// <remarks>
    /// There is no generated REST endpoint. Only the person, from Rock's own pages, may change a switch,
    /// so that an AI acting as them can never widen what it is allowed.
    /// The person is held by alias because merging two people moves an alias as it is, where a person's own
    /// id would meet the one row each person may have and stop the merge.
    /// </remarks>
    [RockDomain( "Communication" )]
    [Table( "ChatAiPermission" )]
    [DataContract]
    [HideFromReporting]
    [CodeGenExclude( CodeGenFeature.DefaultRestController )]
    [Rock.SystemGuid.EntityTypeGuid( "7C0E9B52-6A0D-4C56-9A3E-2F1C5B7D8E11" )]
    public partial class ChatAiPermission : Entity<ChatAiPermission>
    {
        #region Entity Properties

        /// <summary>
        /// Gets or sets the primary alias of the person the row belongs to.
        /// </summary>
        [Required]
        [DataMember( IsRequired = true )]
        [Index( "IX_PersonAliasIdClientId", 0, IsUnique = true )]
        public int PersonAliasId { get; set; }

        /// <summary>
        /// Gets or sets the outside app as its sign-in names it, or null on the person's own row.
        /// </summary>
        [MaxLength( 400 )]
        [StringValidation( StringValidationProfile.Unrestricted )]
        [DataMember]
        [Index( "IX_PersonAliasIdClientId", 1, IsUnique = true )]
        public string ClientId { get; set; }

        /// <summary>
        /// Gets or sets the outside app's name, or null on the person's own row.
        /// </summary>
        [MaxLength( 100 )]
        [StringValidation( StringValidationProfile.Unrestricted )]
        [DataMember]
        public string AppName { get; set; }

        /// <summary>
        /// Gets or sets whether the person lets AI use their chat. Read from the person's own row
        /// alone.
        /// </summary>
        [DataMember]
        public bool IsEnabled { get; set; }

        /// <summary>
        /// Gets or sets whether outside apps may read direct messages, group messages and private
        /// channels. Read from the person's own row alone.
        /// </summary>
        [DataMember]
        public bool IsPrivateAllowed { get; set; }

        /// <summary>
        /// Gets or sets when the person last accepted this app's sign-in.
        /// </summary>
        [DataMember]
        public DateTime? ConsentDateTime { get; set; }

        /// <summary>
        /// Gets or sets when this app last used chat.
        /// </summary>
        [DataMember]
        public DateTime? LastUsedDateTime { get; set; }

        /// <summary>
        /// Gets or sets when the person disconnected this app. A sign-in accepted before then is
        /// refused.
        /// </summary>
        [DataMember]
        public DateTime? DisconnectedDateTime { get; set; }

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
    /// ChatAiPermission Configuration class.
    /// </summary>
    public partial class ChatAiPermissionConfiguration : EntityTypeConfiguration<ChatAiPermission>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ChatAiPermissionConfiguration" /> class.
        /// </summary>
        public ChatAiPermissionConfiguration()
        {
            this.HasRequired( r => r.PersonAlias ).WithMany().HasForeignKey( r => r.PersonAliasId ).WillCascadeOnDelete( true );
        }
    }

    #endregion Entity Configuration
}
