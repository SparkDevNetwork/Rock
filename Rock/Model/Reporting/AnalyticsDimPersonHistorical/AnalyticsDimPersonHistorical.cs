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
    /// AnalyticsDimPersonHistorical is SQL View based on AnalyticsSourcePersonHistorical
    /// and represents the historic and current records from AnalyticsSourcePersonHistorical
    /// </summary>
    [RockDomain( "Reporting" )]
    [Table( "AnalyticsDimPersonHistorical" )]
    [DataContract]
    [CodeGenerateRest( Enums.CodeGenerateRestEndpoint.ReadOnly, DisableEntitySecurity = true )]
    [Rock.SystemGuid.EntityTypeGuid( "050AAA2B-43EA-4952-936C-70638D3BCC0D")]
    public class AnalyticsDimPersonHistorical : AnalyticsDimPersonBase<AnalyticsDimPersonHistorical>
    {
        // intentionally blank. See AnalyticsDimPersonBase, etc for the fields
    }

    #region Entity Configuration

    /// <summary>
    /// AnalyticsDimPersonHistorical Configuration Class
    /// </summary>
    public partial class AnalyticsDimPersonHistoricalConfiguration : EntityTypeConfiguration<AnalyticsDimPersonHistorical>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="AnalyticsDimPersonHistoricalConfiguration"/> class.
        /// </summary>
        public AnalyticsDimPersonHistoricalConfiguration()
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
