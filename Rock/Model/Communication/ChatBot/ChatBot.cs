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
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity.ModelConfiguration;
using System.Runtime.Serialization;

using Rock.Data;
using Rock.Enums.Security;
using Rock.Security;

namespace Rock.Model
{
    /// <summary>
    /// A chat bot: an identity people allowed to post as it, and workflows, post under in chat.
    /// Its name and face are its own person's, a REST user with no login made for this bot alone,
    /// so every chat client draws a bot post as it draws anyone's.
    /// </summary>
    /// <remarks>
    /// There is no generated REST endpoint. A bot's person must never change, and posting as a bot
    /// is decided by the Chat Bots page and the workflow action under Rock security, never by an
    /// update a REST caller could send.
    /// </remarks>
    [RockDomain( "Communication" )]
    [CodeGenerateRest]
    [Table( "ChatBot" )]
    [DataContract]
    [Rock.SystemGuid.EntityTypeGuid( "38B9A8A1-82AC-4B76-AFCD-6828731BF216" )]
    public partial class ChatBot : Model<ChatBot>
    {
        #region Entity Properties

        /// <summary>
        /// Gets or sets the identifier of the bot's own person, whose name and photo are the bot's.
        /// </summary>
        /// <value>
        /// The person identifier. Set once, when the bot is made, and refused on any change after.
        /// </value>
        [Required]
        [DataMember( IsRequired = true )]
        [Index( IsUnique = true )]
        public int PersonId { get; set; }

        /// <summary>
        /// Gets or sets what the bot posts about, shown on its card as plain text.
        /// </summary>
        /// <value>
        /// The description.
        /// </value>
        [DataMember]
        [StringValidation( StringValidationProfile.PlainText )]
        public string Description { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the bot posts. Off stops every post as it, from
        /// the page and from workflows; a bot is never deleted, since its old posts keep its name.
        /// </summary>
        /// <value>
        ///   <c>true</c> if the bot is on; otherwise, <c>false</c>.
        /// </value>
        [DataMember]
        public bool IsActive { get; set; } = true;

        #endregion Entity Properties

        #region Navigation Properties

        /// <summary>
        /// Gets or sets the bot's own person.
        /// </summary>
        /// <value>
        /// The person.
        /// </value>
        public virtual Person Person { get; set; }

        #endregion Navigation Properties
    }

    #region Entity Configuration

    /// <summary>
    /// ChatBot Configuration class.
    /// </summary>
    public partial class ChatBotConfiguration : EntityTypeConfiguration<ChatBot>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ChatBotConfiguration" /> class.
        /// </summary>
        public ChatBotConfiguration()
        {
            this.HasRequired( b => b.Person ).WithMany().HasForeignKey( b => b.PersonId ).WillCascadeOnDelete( false );
        }
    }

    #endregion Entity Configuration
}
