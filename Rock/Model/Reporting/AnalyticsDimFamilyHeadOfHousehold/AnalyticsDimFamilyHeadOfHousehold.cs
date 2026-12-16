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
using Rock.Utility;

namespace Rock.Model
{
    /// <summary>
    /// AnalyticsDimFamilyHeadOfHousehold is straight SQL View off of AnalyticsDimPersonCurrent
    /// </summary>
    [RockDomain( "Reporting" )]
    [Table( "AnalyticsDimFamilyHeadOfHousehold" )]
    [DataContract]
    [CodeGenerateRest( Enums.CodeGenerateRestEndpoint.ReadOnly, DisableEntitySecurity = true )]
    [HideFromReporting]
    [Rock.SystemGuid.EntityTypeGuid( "89730008-FD3F-49BE-9084-6CC5EA4DC4B3")]
    public class AnalyticsDimFamilyHeadOfHousehold : AnalyticsDimPersonBase<AnalyticsDimFamilyHeadOfHousehold>
    {
        // intentionally blank. See AnalyticsDimPersonBase, etc for the fields
    }

    #region Entity Configuration

    /// <summary>
    /// AnalyticsDimFamilyHeadOfHousehold Configuration Class
    /// </summary>
    public partial class AnalyticsDimFamilyHeadOfHouseholdConfiguration : EntityTypeConfiguration<AnalyticsDimFamilyHeadOfHousehold>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="AnalyticsDimFamilyHeadOfHouseholdConfiguration"/> class.
        /// </summary>
        public AnalyticsDimFamilyHeadOfHouseholdConfiguration()
        {
            // This is a view, so it has no foreign key constraints; this only tells EF to join on BirthDateKey.
#if NET
            Builder.HasOne( t => t.BirthDateDim )
                .WithMany()
                .HasForeignKey( t => t.BirthDateKey )
                .OnDelete( Microsoft.EntityFrameworkCore.DeleteBehavior.Restrict );
#else
            this.HasOptional( t => t.BirthDateDim ).WithMany().HasForeignKey( t => t.BirthDateKey ).WillCascadeOnDelete( false );
#endif
        }
    }

    #endregion Entity Configuration
}
