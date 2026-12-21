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
using Rock.Enums.Communication.Chat;
using Rock.Enums.Security;
using Rock.Security;
using Rock.Utility;

namespace Rock.Model
{
    /// <summary>
    /// One thing a person's AI did in chat, without any message's words. Shown to that person
    /// alone, and counted for the limits.
    /// </summary>
    /// <remarks>
    /// There is no generated REST endpoint: who reads whose conversations is told only to the person
    /// whose AI it was.
    /// </remarks>
    [RockDomain( "Communication" )]
    [Table( "ChatAiActivity" )]
    [DataContract]
    [HideFromReporting]
    [CodeGenExclude( CodeGenFeature.DefaultRestController )]
    [Rock.SystemGuid.EntityTypeGuid( "E2B4D1F6-93C7-4B0A-8D55-61A7C90F3B22" )]
    public partial class ChatAiActivity : Entity<ChatAiActivity>
    {
        #region Entity Properties

        /// <summary>
        /// Gets or sets the primary alias of the person the row belongs to.
        /// </summary>
        [Required]
        [DataMember( IsRequired = true )]
        [Index( "IX_PersonAliasIdActivityDateTime", 0 )]
        public int PersonAliasId { get; set; }

        /// <summary>
        /// Gets or sets when it happened.
        /// </summary>
        [DataMember]
        [Index( "IX_PersonAliasIdActivityDateTime", 1 )]
        [Index( "IX_ActivityDateTime", 0 )]
        public DateTime ActivityDateTime { get; set; }

        /// <summary>
        /// Gets or sets what the AI did.
        /// </summary>
        [DataMember]
        public ChatAiActivityType ActivityType { get; set; }

        /// <summary>
        /// Gets or sets what came of it.
        /// </summary>
        [DataMember]
        public ChatAiActivityOutcome Outcome { get; set; }

        /// <summary>
        /// Gets or sets the outside app as its sign-in names it, or null for Rock's own assistant.
        /// </summary>
        [MaxLength( 400 )]
        [StringValidation( StringValidationProfile.Unrestricted )]
        [DataMember]
        public string ClientId { get; set; }

        /// <summary>
        /// Gets or sets the name of the app or assistant.
        /// </summary>
        [Required]
        [MaxLength( 100 )]
        [StringValidation( StringValidationProfile.Unrestricted )]
        [DataMember]
        public string AppName { get; set; }

        /// <summary>
        /// Gets or sets the conversation's name as the person saw it then, or null where the call was
        /// about no single one.
        /// </summary>
        [MaxLength( 200 )]
        [StringValidation( StringValidationProfile.Unrestricted )]
        [DataMember]
        public string ConversationName { get; set; }

        /// <summary>
        /// Gets or sets how many messages the AI was given.
        /// </summary>
        [DataMember]
        public int MessageCount { get; set; }

        /// <summary>
        /// Gets or sets the prepared message this activity is about, or null for anything else.
        /// </summary>
        [DataMember]
        public Guid? WaitingMessageGuid { get; set; }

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
    /// ChatAiActivity Configuration class.
    /// </summary>
    public partial class ChatAiActivityConfiguration : EntityTypeConfiguration<ChatAiActivity>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ChatAiActivityConfiguration" /> class.
        /// </summary>
        public ChatAiActivityConfiguration()
        {
            this.HasRequired( r => r.PersonAlias ).WithMany().HasForeignKey( r => r.PersonAliasId ).WillCascadeOnDelete( true );
        }
    }

    #endregion Entity Configuration
}
