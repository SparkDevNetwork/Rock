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
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity.ModelConfiguration;
using System.Runtime.Serialization;

using Rock.Data;
using Rock.Enums.Security;
using Rock.Lava;
using Rock.Security;

namespace Rock.Model
{
    /// <summary>
    /// Entity Set Item POCO Entity.
    /// </summary>
    [RockDomain( "Core" )]
    [Table( "EntitySetItem" )]
    [DataContract]
    [CodeGenerateRest( DisableEntitySecurity = true )]
    [NotAudited]
    [Rock.SystemGuid.EntityTypeGuid( "1F9D13F9-BF55-48BE-BEA9-0939CD6FDA5B")]
    public partial class EntitySetItem : Model<EntitySetItem>, IOrdered
    {
        #region Entity Properties

        /// <summary>
        /// Gets or sets the entity set identifier.
        /// </summary>
        /// <value>
        /// The entity set identifier.
        /// </value>
        [Required]
        [DataMember( IsRequired = true )]
        public int EntitySetId { get; set; }

        /// <summary>
        /// Gets or sets the order.
        /// </summary>
        /// <value>
        /// The order.
        /// </value>
        [DataMember]
        public int Order { get; set; }

        /// <summary>
        /// Gets or sets the entity identifier.
        /// </summary>
        /// <value>
        /// The entity identifier.
        /// </value>
        [Required]
        [DataMember( IsRequired = true )]
        public int EntityId { get; set; }

        /// <summary>
        /// Gets or sets the AdditionalMergeValues as a Json string.
        /// </summary>
        /// <value>
        /// A Json formatted <see cref="System.String"/> containing the AdditionalMergeValues for the EntitySet Item
        /// </value>
        [DataMember]
        [StringValidation( StringValidationProfile.Unrestricted )]
        public string AdditionalMergeValuesJson
        {
            get
            {
                return AdditionalMergeValues.ToJson();
            }

            set
            {
                AdditionalMergeValues = value.FromJsonOrNull<Dictionary<string, object>>() ?? new Dictionary<string, object>();
            }
        }

        #endregion

        #region Navigation Properties

        /// <summary>
        /// Gets or sets a dictionary containing the Additional Merge values for this EntitySet Item
        /// </summary>
        /// <value>
        ///  A <see cref="System.Collections.Generic.Dictionary&lt;String,String&gt;"/> of <see cref="System.String"/> objects containing additional merge values for the <see cref="Rock.Model.EntitySetItem"/>
        /// </value>
        [DataMember]
        public virtual Dictionary<string, object> AdditionalMergeValues
        {
            get { return _additionalMergeValues; }
            set { _additionalMergeValues = value; }
        }
        private Dictionary<string, object> _additionalMergeValues = new Dictionary<string, object>();

        /// <summary>
        /// Gets or sets the metric.
        /// </summary>
        /// <value>
        /// The metric.
        /// </value>
        [LavaVisible]
        public virtual EntitySet EntitySet { get; set; }

        #endregion
    }

    #region Entity Configuration

    /// <summary>
    /// EntitySetItem Configuration class.
    /// </summary>
    public partial class EntitySetItemConfiguration : EntityTypeConfiguration<EntitySetItem>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="EntitySetItemConfiguration"/> class.
        /// </summary>
        public EntitySetItemConfiguration()
        {
#if NET
            /*
                11/17/26 - CLAUDE

                EF6 never maps AdditionalMergeValues (a Dictionary), but EF Core tries to and
                cannot build the model. It is ignored here rather than with
                [NotMapped] so the attribute stays off the property: Rock code
                checks for [NotMapped] by reflection (for example report
                property lists and entity export), and that code must see the
                same properties on both platforms.

                Reason: Keep AdditionalMergeValues out of the EF Core model without changing reflection.
            */
            Builder.Ignore( p => p.AdditionalMergeValues );
#endif
            this.HasRequired( p => p.EntitySet ).WithMany( p => p.Items ).HasForeignKey( p => p.EntitySetId ).WillCascadeOnDelete( true );
        }
    }

    #endregion
}