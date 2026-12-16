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
using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity.ModelConfiguration;
using System.Runtime.Serialization;

using Rock.Data;
using Rock.Enums.Security;
using Rock.Security;
using Rock.Web.Cache;

namespace Rock.Model
{
    /// <summary>
    /// Personalization Segment Entity
    /// </summary>
    /// <seealso cref="Data.Model{TEntity}" />
    /// <seealso cref="ICacheable" />
    [RockDomain( "CMS" )]
    [Table( "PersonalizationSegment" )]
    [DataContract]
    [CodeGenerateRest( DisableEntitySecurity = true )]
    [Rock.SystemGuid.EntityTypeGuid( "368A3581-C8C4-4960-901A-9587864226F3" )]
    public partial class PersonalizationSegment : Model<PersonalizationSegment>, ICacheable
    {
        #region Entity Properties

        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        /// <value>
        /// The name.
        /// </value>
        [DataMember]
        [MaxLength( 100 )]
        [StringValidation( StringValidationProfile.Name )]
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the segment key.
        /// </summary>
        /// <value>
        /// The segment key.
        /// </value>
        [DataMember]
        [StringValidation( StringValidationProfile.PlainText )]
        public string SegmentKey { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this instance is active.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is active; otherwise, <c>false</c>.
        /// </value>
        [DataMember]
        public bool IsActive { get; set; } = true;

        /// <summary>
        /// Gets or sets the filter data view identifier.
        /// </summary>
        /// <value>
        /// The filter data view identifier.
        /// </value>
        [DataMember]
        public int? FilterDataViewId { get; set; }

        /// <summary>
        /// Gets or sets the additional filter json.
        /// </summary>
        /// <value>
        /// The additional filter json.
        /// </value>
        [DataMember]
        [StringValidation( StringValidationProfile.Unrestricted )]
        public string AdditionalFilterJson { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the Personalization Segment values
        /// is considered dirty. If it is dirty then it should be assumed that a calculation
        /// is being run on it is yet to be completed.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is dirty; otherwise, <c>false</c>.
        /// </value>
        [DataMember]
        public bool IsDirty { get; set; }

        /// <summary>
        /// Gets or sets the description of the segment.
        /// </summary>
        /// <value>
        /// The description of the segment.
        /// </value>
        [DataMember]
        [StringValidation( StringValidationProfile.LavaAndBasicHtml )]
        public string Description { get; set; }

        /// <summary>
        /// Gets or sets the duration in milliseconds it takes to update the segment.
        /// </summary>
        /// <value>
        /// The time to update duration in milliseconds.
        /// </value>
        [DataMember]
        public double? TimeToUpdateDurationMilliseconds { get; set; }

        /// <summary>
        /// Gets or sets the schedule id for persistence.
        /// </summary>
        [DataMember]
        public int? PersistedScheduleId { get; set; }

        /// <summary>
        /// Gets or sets the interval in minutes for persistence.
        /// </summary>
        [DataMember]
        public int? PersistedScheduleIntervalMinutes { get; set; }

        /// <summary>
        /// Gets or sets the last refresh datetime for persistence.
        /// </summary>
        [DataMember]
        public DateTime? PersistedLastRefreshDateTime { get; set; }

        /// <summary>
        /// Gets or sets the last run duration in milliseconds for persistence.
        /// </summary>
        [DataMember]
        public int? PersistedLastRunDurationMilliseconds { get; set; }

        #endregion Entity Properties

        #region Navigation Properties

        /// <summary>
        /// Gets or sets the filter data view.
        /// </summary>
        /// <value>The filter data view.</value>
        [DataMember]
        public virtual DataView FilterDataView { get; set; }

        /// <summary>
        /// Gets or sets the persisted schedule.
        /// </summary>
        [DataMember]
        public virtual Schedule PersistedSchedule { get; set; }

        /// <summary>
        /// Gets or sets the collection of <see cref="Rock.Model.Category">Categories</see> that this <see cref="PersonalizationSegment"/> is associated with.
        /// NOTE: Since changes to Categories isn't tracked by ChangeTracker, set the ModifiedDateTime if Categories are modified.
        /// </summary>
        /// <value>
        /// A collection of <see cref="Rock.Model.Category">Categories</see> that this <see cref="PersonalizationSegment"/> is associated with.
        /// </value>
        [DataMember]
        public virtual ICollection<Category> Categories
        {
            get { return _categories ?? ( _categories = new Collection<Category>() ); }
            set { _categories = value; }
        }

        private ICollection<Category> _categories;

        #endregion Navigation Properties

        #region Methods
        

        /// <summary>
        /// Returns a <see cref="System.String" /> that represents this instance.
        /// </summary>
        /// <returns>
        /// A <see cref="System.String" /> that represents this instance.
        /// </returns>
        public override string ToString()
        {
            return this.Name;
        }

        #endregion Methods
    }

    #region Entity Configuration

    /// <summary>
    /// Segment Configuration Class
    /// </summary>
    public class SegmentConfiguration : EntityTypeConfiguration<PersonalizationSegment>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="PersonAliasConfiguration"/> class.
        /// </summary>
        public SegmentConfiguration()
        {
            this.HasOptional( a => a.FilterDataView ).WithMany().HasForeignKey( a => a.FilterDataViewId ).WillCascadeOnDelete( false );
            this.HasOptional( a => a.PersistedSchedule ).WithMany().HasForeignKey( a => a.PersistedScheduleId ).WillCascadeOnDelete( false );
#if NETFRAMEWORK
            this.HasMany( a => a.Categories )
                .WithMany()
                .Map( a =>
                {
                    a.MapLeftKey( "PersonalizationSegmentId" );
                    a.MapRightKey( "CategoryId" );
                    a.ToTable( "PersonalizationSegmentCategory" );
                } );
#else
            Builder.HasMany( a => a.Categories )
                .WithMany()
                .UsingEntity<Dictionary<string, object>>(
                    "PersonalizationSegmentCategory",
                    j => j.HasOne<Category>().WithMany().HasForeignKey( "CategoryId" ),
                    j => j.HasOne<PersonalizationSegment>().WithMany().HasForeignKey( "PersonalizationSegmentId" ),
                    // EF6's primary key column order (left key first), which is what the
                    // database has. EF Core would order the columns by name.
                    j => j.HasKey( "PersonalizationSegmentId", "CategoryId" )
                );
#endif
        }
    }

    #endregion
}
