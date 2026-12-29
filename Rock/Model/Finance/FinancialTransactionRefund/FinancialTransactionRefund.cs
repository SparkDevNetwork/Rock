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
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity.ModelConfiguration;
using System.Runtime.Serialization;

using Rock.Data;
using Rock.Enums.Security;
using Rock.Security;

namespace Rock.Model
{
    /// <summary>
    /// Represents a transaction where a giver/purchaser was refunded a full or partial amount 
    /// on a <see cref="Rock.Model.FinancialTransaction"/>.
    /// </summary>
    [RockDomain( "Finance" )]
    [Table( "FinancialTransactionRefund" )]
    [DataContract]
    [CodeGenerateRest]
    [Rock.SystemGuid.EntityTypeGuid( "7616E2AF-CEF2-44A5-B27F-3E70EC8B70FA")]
    public partial class FinancialTransactionRefund : Model<FinancialTransactionRefund>
    {
        #region Entity Properties

        /// <summary>
        /// Gets or sets the original transaction identifier.
        /// </summary>
        /// <value>
        /// The original transaction identifier.
        /// </value>
        [DataMember]
        public int? OriginalTransactionId { get; set; }

        /// <summary>
        /// Gets or sets the DefinedValueId of the return reason <see cref="Rock.Model.DefinedValue"/> indicating
        /// the reason why a refund was issued for the original transaction.
        /// </summary>
        /// <value>
        /// A <see cref="System.Int32"/> representing the DefinedValueId of the refund reason <see cref="Rock.Model.DefinedValue"/> 
        /// indicating the reason for the refund.
        /// </value>
        [DataMember]
        [DefinedValue( SystemGuid.DefinedType.FINANCIAL_TRANSACTION_REFUND_REASON )]
        public int? RefundReasonValueId { get; set; }

        /// <summary>
        /// Gets or sets a detailed summary of the circumstances surrounding why a refund was issued.
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing a summary of why the refund was issued.
        /// </value>
        [DataMember]
        [StringValidation( StringValidationProfile.PlainText )]
        public string RefundReasonSummary { get; set; }

        #endregion Entity Properties

        #region Navigation Properties

        /// <summary>
        /// Gets or sets the <see cref="Rock.Model.FinancialTransaction"/>.
        /// </summary>
        /// <value>
        /// The financial transaction.
        /// </value>
        [DataMember]
        public virtual FinancialTransaction FinancialTransaction { get; set; }

        /// <summary>
        /// Gets or sets the original <see cref="Rock.Model.FinancialTransaction">transaction</see>.
        /// </summary>
        /// <value>
        /// The original transaction.
        /// </value>
        [DataMember]
        public virtual FinancialTransaction OriginalTransaction { get; set; }

        /// <summary>
        /// Gets or sets the refund reason <see cref="Rock.Model.DefinedValue"/> indicating the reason 
        /// for the refund.
        /// </summary>
        /// <value>
        /// The refund reason <see cref="Rock.Model.DefinedValue"/>.
        /// </value>
        [DataMember]
        public virtual DefinedValue RefundReasonValue { get; set; }

        #endregion Navigation Properties

        #region Public Methods

        /// <inheritdoc/>
        public override bool IsAuthorized( string action, Person person )
        {
            /*
                11/10/2026 - MSE

                A refund is only available to people who are allowed the same action on its
                transaction. The refund's own rules still apply too, so this can only narrow
                access. FinancialTransaction has no ParentAuthority or IsAuthorized override,
                so a copy with only the Id is authorized exactly like the stored transaction,
                without a database read or a lazy load on a disposed context. If one is ever
                added, load the transaction instead of using a copy.

                Reason: Transaction security must also protect the transaction's refunds.
            */
            if ( !base.IsAuthorized( action, person ) )
            {
                return false;
            }

            if ( Id == 0 )
            {
                return true;
            }

            return new FinancialTransaction { Id = Id }.IsAuthorized( action, person );
        }

        #endregion
    }

    #region Entity Configuration

    /// <summary>
    /// Refund Transaction Configuration class.
    /// </summary>
    public partial class FinancialTransactionRefundConfiguration : EntityTypeConfiguration<FinancialTransactionRefund>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="FinancialTransactionRefundConfiguration"/> class.
        /// </summary>
        public FinancialTransactionRefundConfiguration()
        {
#if NET
            Builder.HasOne( r => r.FinancialTransaction )
                .WithOne( t => t.RefundDetails )
                .HasForeignKey<FinancialTransactionRefund>( r => r.Id )
                .IsRequired()
                .OnDelete( Microsoft.EntityFrameworkCore.DeleteBehavior.Cascade );
#endif
            this.HasOptional( r => r.OriginalTransaction ).WithMany( t => t.Refunds ).HasForeignKey( r => r.OriginalTransactionId ).WillCascadeOnDelete( false );
            this.HasOptional( r => r.RefundReasonValue ).WithMany().HasForeignKey( r => r.RefundReasonValueId ).WillCascadeOnDelete( false );
        }
    }

    #endregion Entity Configuration
}