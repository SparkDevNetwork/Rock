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
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Text;

using Microsoft.EntityFrameworkCore;

using Rock.Communication.Chat;
using Rock.Configuration;
using Rock.Data;
using Rock.Drawing.Avatar;
using Rock.Enums.Crm;
using Rock.Lava;
using Rock.UniversalSearch;
using Rock.UniversalSearch.IndexModels;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.Model
{
    public partial class Person
    {
        /// <summary>
        /// Gets or sets the <see cref="Rock.Model.Group">giving group</see> id.  If an individual would like their giving to be grouped with the rest of their family,
        /// this will be the id of their family group.  If they elect to contribute on their own, this value will be null.
        /// </summary>
        /// <value>
        /// The giving group id.
        /// </value>
        [DataMember]
        [HideFromReporting]
        public int? GivingGroupId
        {
            get
            {
                return _givingGroupId;
            }

            set
            {
                _givingGroupId = value;
                GivingId = _givingGroupId.HasValue ? $"G{_givingGroupId.Value}" : $"P{Id}";
            }
        }

        private int? _givingGroupId;

        /// <summary>
        /// Gets the Full Name of the Person using the NickName LastName Suffix format.
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing the Full Name of a Person using the NickName LastName Suffix format.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual string FullName
        {
            get
            {
                // Use the SuffixValueId and DefinedValue cache instead of referencing SuffixValue property so
                // that if FullName is used in datagrid, the SuffixValue is not lazy-loaded for each row
                return FormatFullName( NickName, LastName, SuffixValueId, this.RecordTypeValueId );
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets the initials for the person based on the nick name and last name.
        /// </summary>
        /// /// <value>
        /// A <see cref="System.String"/> representing the initials of a Person using the NickName and LastName.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual string Initials
        {
            get
            {
                return $"{NickName.Truncate( 1, false )}{LastName.Truncate( 1, false )}";
            }
            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Determines whether the <see cref="RecordTypeValue"/> of this Person is Business
        /// </summary>
        /// <returns>
        ///   <c>true</c> if this instance is business; otherwise, <c>false</c>.
        /// </returns>
        public bool IsBusiness()
        {
            return IsBusiness( this.RecordTypeValueId );
        }

        /// <summary>
        /// Gets a value indicating the specified recordTypeValueId is the record type of a <see cref="SystemGuid.DefinedValue.PERSON_RECORD_TYPE_BUSINESS" /> record type
        /// </summary>
        /// <value>
        /// <c>true</c> if this instance is business; otherwise, <c>false</c>.
        /// </value>
        private static bool IsBusiness( int? recordTypeValueId )
        {
            if ( recordTypeValueId.HasValue )
            {
                int recordTypeValueIdBusiness = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_BUSINESS.AsGuid() ).Id;
                return recordTypeValueId.Value == recordTypeValueIdBusiness;
            }
            else
            {
                return false;
            }
        }

        /// <summary>
        /// Determines whether the <see cref="RecordTypeValue"/> of this Person is Nameless
        /// </summary>
        /// <returns>
        ///   <c>true</c> if this instance is nameless; otherwise, <c>false</c>.
        /// </returns>
        public bool IsNameless()
        {
            int recordTypeValueIdNameless = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_NAMELESS.AsGuid() ).Id;
            return this.RecordTypeValueId.HasValue && this.RecordTypeValueId.Value == recordTypeValueIdNameless;
        }

        /// <summary>
        /// Gets a value indicating the specified recordTypeValueId is the record type of a <see cref="SystemGuid.DefinedValue.PERSON_RECORD_TYPE_NAMELESS"/> record type
        /// </summary>
        /// <param name="recordTypeValueId">The record type value identifier.</param>
        /// <returns>
        ///   <c>true</c> if the specified record type value identifier is nameless; otherwise, <c>false</c>.
        /// </returns>
        public static bool IsNameless( int? recordTypeValueId )
        {
            if ( recordTypeValueId.HasValue )
            {
                int recordTypeValueIdBusiness = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_NAMELESS.AsGuid() ).Id;
                return recordTypeValueId.Value == recordTypeValueIdBusiness;
            }
            else
            {
                return false;
            }
        }

        /// <summary>
        /// Gets the full name of the Person using the LastName, FirstName format.
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing the full name of a Person using the LastName, FirstName format
        /// </value>
        [NotMapped]
        public virtual string FullNameReversed
        {
            get
            {
                return FormatFullNameReversed( this.LastName, this.NickName, this.SuffixValueId, this.RecordTypeValueId );
            }
        }

        /// <summary>
        /// Gets the full name reversed.
        /// </summary>
        /// <param name="lastName">The last name.</param>
        /// <param name="nickName">Name of the nick.</param>
        /// <param name="suffixValueId">The suffix value identifier.</param>
        /// <param name="recordTypeValueId">The record type value identifier.</param>
        /// <returns></returns>
        public static string FormatFullNameReversed( string lastName, string nickName, int? suffixValueId, int? recordTypeValueId )
        {
            if ( IsBusiness( recordTypeValueId ) )
            {
                return lastName;
            }

            var fullName = new StringBuilder();

            fullName.Append( lastName );

            // Use the SuffixValueId and DefinedValue cache instead of referencing SuffixValue property so
            // that if FullName is used in datagrid, the SuffixValue is not lazy-loaded for each row
            if ( suffixValueId.HasValue )
            {
                var suffix = DefinedValueCache.Get( suffixValueId.Value );
                if ( suffix != null )
                {
                    fullName.AppendFormat( " {0}", suffix.Value );
                }
            }

            fullName.AppendFormat( ", {0}", nickName );
            return fullName.ToString();
        }

        /// <summary>
        /// Gets the Full Name of the Person using the Title FirstName LastName Suffix format.
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing the Full Name of a Person using the Title FirstName LastName Suffix format.
        /// </value>
        [NotMapped]
        [LavaVisible]
        public virtual string FullNameFormal
        {
            get
            {
                if ( IsBusiness( this.RecordTypeValueId ) )
                {
                    return LastName;
                }

                var fullName = new StringBuilder();

                fullName.AppendFormat( "{0} {1} {2}", TitleValue, FirstName, LastName );

                if ( SuffixValue != null && !string.IsNullOrWhiteSpace( SuffixValue.Value ) )
                {
                    fullName.AppendFormat( " {0}", SuffixValue.Value );
                }

                return fullName.ToString();
            }
        }

        /// <summary>
        /// Gets the full name of the Person using the LastName, FirstName format.
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing the full name of a Person using the LastName, FirstName format
        /// </value>
        [NotMapped]
        public virtual string FullNameFormalReversed
        {
            get
            {
                if ( IsBusiness( this.RecordTypeValueId ) )
                {
                    return LastName;
                }

                var fullName = new StringBuilder();
                fullName.Append( LastName );

                if ( SuffixValue != null && !string.IsNullOrWhiteSpace( SuffixValue.Value ) )
                {
                    fullName.AppendFormat( " {0}", SuffixValue.Value );
                }

                fullName.AppendFormat( ", {0}", FirstName );
                return fullName.ToString();
            }
        }

        /// <summary>
        /// Gets the day of the week the person's birthday falls on for the current year.
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing the day of the week the person's birthday falls on for the current year.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual string BirthdayDayOfWeek
        {
            get
            {
                var thisYearsBirthdate = ThisYearsBirthdate;

                if ( !thisYearsBirthdate.HasValue )
                {
                    return string.Empty;
                }

                return thisYearsBirthdate.Value.ToString( "dddd" );
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets the day of the week the person's birthday falls on for the current year as a shortened string (e.g. Wed.)
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing the shortened day of the week the person's birthday falls on for the current year.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual string BirthdayDayOfWeekShort
        {
            get
            {
                var thisYearsBirthdate = ThisYearsBirthdate;

                if ( !thisYearsBirthdate.HasValue )
                {
                    return string.Empty;
                }

                return thisYearsBirthdate.Value.ToString( "ddd" );
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets the date that represents this person's birthday in the current year.
        /// </summary>
        internal DateTime? ThisYearsBirthdate
        {
            get
            {
                if ( !BirthMonth.HasValue || !BirthDay.HasValue )
                {
                    return null;
                }

                try
                {
                    if ( BirthMonth == 2 && BirthDay == 29 && !DateTime.IsLeapYear( RockDateTime.Now.Year ) )
                    {
                        // if their birthdate is 2/29 and the current year is NOT a leapyear, have their birthday be 2/28
                        return new DateTime( RockDateTime.Now.Year, BirthMonth.Value, 28, 0, 0, 0 );
                    }
                    else
                    {
                        return new DateTime( RockDateTime.Now.Year, BirthMonth.Value, BirthDay.Value, 0, 0, 0 );
                    }
                }
                catch
                {
                    return null;
                }
            }
        }

        /// <summary>
        /// Gets the URL of the person's photo.
        /// </summary>
        /// <value>
        /// URL of the photo
        /// </value>
        [LavaVisible]
        [NotMapped]
        public virtual string PhotoUrl
        {
            get
            {
                return Person.GetPersonPhotoUrl( this );
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets the Person's birth date. Note: Use <see cref="SetBirthDate(DateTime?)"/> set the Birthdate
        /// </summary>
        /// <value>
        /// A <see cref="System.DateTime"/> representing the Person's birthdate.  If no birthdate is available, null is returned. If the year is not available then the birthdate is returned with the DateTime.MinValue.Year.
        /// </value>
        [DataMember]
        [Column( TypeName = "Date" )]
        public DateTime? BirthDate
        {
            get
            {
                _birthDate = CalculateBirthDate();
                return _birthDate;
            }

            private set
            {
                _birthDate = value;
            }
        }

        private DateTime? _birthDate;

        /// <summary>
        /// Calculates the birthdate from the BirthYear, BirthMonth, and BirthDay.
        /// Will return null if BirthMonth or BirthDay is null.
        /// If BirthYear is null then DateTime.MinValue.Year (Year = 1) is used.
        /// </summary>
        /// <returns></returns>
        private DateTime? CalculateBirthDate()
        {
            if ( BirthDay == null || BirthMonth == null )
            {
                return null;
            }
            else
            {
                if ( BirthMonth <= 12 )
                {
                    if ( BirthDay <= DateTime.DaysInMonth( BirthYear ?? DateTime.MinValue.Year, BirthMonth.Value ) )
                    {
                        return new DateTime( BirthYear ?? DateTime.MinValue.Year, BirthMonth.Value, BirthDay.Value );
                    }
                }

                return null;
            }
        }

        /// <summary>
        /// Sets the birth date, which will set the BirthMonth, BirthDay, and BirthYear values
        /// </summary>
        /// <param name="value">The value.</param>
        public void SetBirthDate( DateTime? value )
        {
            if ( value.HasValue )
            {
                BirthMonth = value.Value.Month;
                BirthDay = value.Value.Day;
                if ( value.Value.Year != DateTime.MinValue.Year )
                {
                    BirthYear = value.Value.Year;
                }
                else
                {
                    BirthYear = null;
                }
            }
            else
            {
                BirthMonth = null;
                BirthDay = null;
                BirthYear = null;
            }
        }

        /// <summary>
        /// Gets the age of the person in years. For infants under the age of 1, the value returned would be 0.
        /// To print the age as a string use <see cref="FormatAge(bool)"/> 
        /// </summary>
        /// <param name="birthDate">The birth date.</param>
        /// <param name="deceasedDate">The deceased date.</param>
        /// <returns></returns>
        public static int? GetAge( DateTime? birthDate, DateTime? deceasedDate )
        {
            if ( birthDate.HasValue && birthDate.Value.Year != DateTime.MinValue.Year )
            {
                DateTime asOfDate = deceasedDate.HasValue ? deceasedDate.Value : RockDateTime.Today;
                int age = asOfDate.Year - birthDate.Value.Year;
                if ( birthDate.Value > asOfDate.AddYears( -age ) )
                {
                    // their birthdate is after today's date, so they aren't a year older yet
                    age--;
                }

                return age;
            }

            return null;
        }

        /// <summary>
        /// Formats the age with unit (year, month, day) suffix depending on the age of the individual.
        /// </summary>
        /// <param name="condensed">if set to <c>true</c> age in years is returned without a unit suffix.</param>
        /// <returns></returns>
        public string FormatAge( bool condensed = false )
        {
            if (BirthDate > RockDateTime.Now)
            {
                return string.Empty;
            }

            var age = Age ?? GetAge( BirthDate, DeceasedDate );
            if ( age != null )
            {
                if ( condensed )
                {
                    return age.ToString();
                }

                if ( age > 0 )
                {
                    return age + ( age == 1 ? " yr" : " years" );
                }
                else if ( age < -1 )
                {
                    return string.Empty;
                }
            }

            // For infants less than an year old
            var asOfDate = DeceasedDate.HasValue ? DeceasedDate.Value : RockDateTime.Today;
            if ( BirthYear != null && BirthMonth != null )
            {
                int months = asOfDate.Month - BirthMonth.Value;
                if ( BirthYear < asOfDate.Year )
                {
                    months = months + 12;
                }

                if ( BirthDay > asOfDate.Day )
                {
                    months--;
                }

                if ( months > 0 )
                {
                    return months + ( months == 1 ? " mo" : " mos" );
                }
            }

            if ( BirthYear != null && BirthMonth != null && BirthDay != null )
            {
                int days = asOfDate.Day - BirthDay.Value;
                if ( days < 0 )
                {
                    // Add the number of days in the birth month
                    var birthMonth = new DateTime( BirthYear.Value, BirthMonth.Value, 1 );
                    days = days + birthMonth.AddMonths( 1 ).AddDays( -1 ).Day;
                }

                return days + ( days == 1 ? " day" : " days" );
            }

            return string.Empty;
        }

        /// <summary>
        /// Gets the next birth day.
        /// </summary>
        /// <value>
        /// The next birth day.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual DateTime? NextBirthDay
        {
            get
            {
                if ( BirthMonth.HasValue && BirthDay.HasValue )
                {
                    var today = RockDateTime.Today;
                    var nextBirthDay = RockDateTime.New( today.Year, BirthMonth.Value, BirthDay.Value );
                    if ( nextBirthDay.HasValue && nextBirthDay.Value.CompareTo( today ) < 0 )
                    {
                        nextBirthDay = RockDateTime.New( today.Year + 1, BirthMonth.Value, BirthDay.Value );
                    }

                    return nextBirthDay;
                }

                return null;
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets the number of days until the Person's next birthday.
        /// This is an in-memory calculation. If needed in a LinqToSql query, use the DaysUntilBirthday property instead.
        /// </summary>
        /// <value>
        /// A <see cref="System.Int32"/> representing the number of days until the Person's next birthday,
        /// or null if the person's birth date is not available.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual int? DaysToBirthdayOrNull
        {
            get
            {
                // If either day or month are not defined, exit.
                if ( !this.BirthDay.HasValue || !this.BirthMonth.HasValue )
                {
                    return null;
                }

                return GetDaysToNextAnnualDate( this.BirthDay.Value, this.BirthMonth.Value, RockDateTime.Today );
            }
        }

        /// <summary>
        /// Gets the number of days until the Person's birthday. This is an in-memory calculation. If needed in a LinqToSql query
        /// use DaysUntilBirthday property instead
        /// </summary>
        /// <value>
        /// A <see cref="System.Int32"/> representing the number of days until the Person's birthday. If the person's birthdate is
        /// not available returns Int.MaxValue
        /// </value>
        [DataMember]
        [NotMapped]
        /*
            [2024-03-21 - DL]

            When this method is removed, rename the DaysToBirthdayOrNull property to DaysToBirthday.

            Reason: To replace this with a method of the same name having a nullable return value.
        */
        [Obsolete( "Use the DaysToBirthdayOrNull property instead." )]
        [RockObsolete( "17.0" )] // IMPORTANT: Refer to the engineering note above.
        public virtual int DaysToBirthday
        {
            get
            {
                if ( BirthDay.HasValue && BirthMonth.HasValue )
                {
                    if ( BirthDay.Value >= 1 && BirthDay.Value <= 31 && BirthMonth.Value >= 1 && BirthMonth.Value <= 12 )
                    {
                        var today = RockDateTime.Today;

                        int day = BirthDay.Value;
                        int month = BirthMonth.Value;
                        int year = today.Year;
                        if ( month < today.Month || ( month == today.Month && day < today.Day ) )
                        {
                            year++;
                        }

                        DateTime bday = DateTime.MinValue;
                        while ( !DateTime.TryParse( $"{year}-{month}-{day}", out bday ) && day > 28 )
                        {
                            day--;
                        }

                        if ( bday != DateTime.MinValue )
                        {
                            return Convert.ToInt32( bday.Subtract( today ).TotalDays );
                        }
                    }
                }

                return int.MaxValue;
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets the Person's precise age (includes the fraction of the year).
        /// </summary>
        /// <value>
        /// A <see cref="System.Double"/> representing the Person's age (including fraction of year)
        /// </value>
        [NotMapped]
        [LavaVisible]
        public virtual double? AgePrecise
        {
            get
            {
                DateTime? bday = this.BirthDate;
                if ( this.BirthYear.HasValue && bday.HasValue )
                {
                    // Calculate years
                    DateTime today = RockDateTime.Today;
                    int years = today.Year - bday.Value.Year;
                    if ( bday > today.AddYears( -years ) )
                    {
                        years--;
                    }

                    // Calculate days between last and next bday (differs on leap years).
                    DateTime lastBday = bday.Value.AddYears( years );
                    DateTime nextBday = lastBday.AddYears( 1 );
                    double daysInYear = nextBday.Subtract( lastBday ).TotalDays;

                    // Calculate days since last bday
                    double days = today.Subtract( lastBday ).TotalDays;

                    return years + ( days / daysInYear );
                }

                return null;
            }
        }

        /// <summary>
        /// Gets the number of days until the Person's anniversary. This is an in-memory calculation. If needed in a LinqToSql query
        /// use DaysUntilAnniversary property instead
        /// </summary>
        /// <value>
        /// A <see cref="System.Int32"/> representing the number of days until the Person's anniversary. If the person's anniversary
        /// is not available returns Int.MaxValue
        /// </value>
        [DataMember]
        [NotMapped]
        /*
            [2024-03-21 - DL]

            When this method is removed, rename the DaysToAnniversaryOrNull property to DaysToAnniversary.

            Reason: To replace this with a method of the same name having a nullable return value.
        */
        [Obsolete("Use the DaysToAnniversaryOrNull property instead.")]
        [RockObsolete( "17.0" )] // IMPORTANT: Refer to the engineering note above.
        public virtual int DaysToAnniversary
        {
            get
            {
                if ( AnniversaryDate.HasValue )
                {
                    var today = RockDateTime.Today;

                    int day = AnniversaryDate.Value.Day;
                    int month = AnniversaryDate.Value.Month;
                    int year = today.Year;
                    if ( month < today.Month || ( month == today.Month && day < today.Day ) )
                    {
                        year++;
                    }

                    DateTime aday = DateTime.MinValue;
                    while ( !DateTime.TryParse( $"{year}-{month}-{day}", out aday ) && day > 28 )
                    {
                        day--;
                    }

                    if ( aday != DateTime.MinValue )
                    {
                        return Convert.ToInt32( aday.Subtract( today ).TotalDays );
                    }
                }

                return int.MaxValue;
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets the number of days until the Person's next anniversary.
        /// This is an in-memory calculation. If needed in a LinqToSql query, use the DaysUntilAnniversary property instead.
        /// </summary>
        /// <value>
        /// A <see cref="System.Int32"/> representing the number of days until the Person's anniversary,
        /// or null if the person's anniversary is not available.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual int? DaysToAnniversaryOrNull
        {
            get
            {
                if ( !this.AnniversaryDate.HasValue )
                {
                    return null;
                }

                return GetDaysToNextAnnualDate( this.AnniversaryDate.Value.Day, this.AnniversaryDate.Value.Month, RockDateTime.Today );
            }
        }

        /// <summary>
        /// Gets the next anniversary.
        /// </summary>
        /// <value>
        /// The next anniversary.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual DateTime? NextAnniversary
        {
            get
            {
                if ( AnniversaryDate.HasValue )
                {
                    var today = RockDateTime.Today;
                    var nextAnniversary = RockDateTime.New( today.Year, AnniversaryDate.Value.Month, AnniversaryDate.Value.Day );
                    if ( nextAnniversary.HasValue && nextAnniversary.Value.CompareTo( today ) < 0 )
                    {
                        nextAnniversary = RockDateTime.New( today.Year + 1, AnniversaryDate.Value.Month, AnniversaryDate.Value.Day );
                    }

                    return nextAnniversary;
                }

                return null;
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets or sets the number of days until their next anniversary. This is a computed column and can be used
        /// in LinqToSql queries, but there is no in-memory calculation. Avoid using property outside of
        /// a linq query. Use DaysToAnniversary instead.
        /// NOTE: If their anniversary is Feb 29, and this isn't a leap year, it'll treat Feb 28th as their anniversary when doing this calculation
        /// </summary>
        /// <value>
        /// The number of days until their next anniversary
        /// </value>
        [DataMember]
        [DatabaseGenerated( DatabaseGeneratedOption.Computed )]
        public int? DaysUntilAnniversary { get; set; }

        /// <summary>
        /// Gets or sets the grade offset, which is the number of years until their graduation date.  This is used to determine which Grade (Defined Value) they are in
        /// </summary>
        /// <value>
        /// The grade offset.
        /// </value>
        [NotMapped]
        [DataMember]
        [RockClientInclude( "The Grade Offset of the person, which is the number of years until their graduation date. See GradeFormatted to see their current Grade. [Readonly]" )]
        public virtual int? GradeOffset
        {
            get
            {
                return GradeOffsetFromGraduationYear( GraduationYear );
            }

            set
            {
                GraduationYear = GraduationYearFromGradeOffset( value );
            }
        }

        /// <summary>
        /// Gets the has graduated.
        /// </summary>
        /// <value>
        /// The has graduated.
        /// </value>
        [NotMapped]
        [DataMember]
        public virtual bool? HasGraduated
        {
            get
            {
                return HasGraduatedFromGradeOffset( GradeOffset );
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Gets the grade string.
        /// </summary>
        /// <value>
        /// The grade string.
        /// </value>
        [NotMapped]
        [DataMember]
        public virtual string GradeFormatted
        {
            get
            {
                return GradeFormattedFromGradeOffset( GradeOffset );
            }

            private set
            {
                // intentionally blank
            }
        }

        /// <summary>
        /// Creates and stores a new PersonToken for a person using the default ExpireDateTime and UsageLimit.
        /// Returns the encrypted URLEncoded Token along with the ImpersonationParameter key in the form of "rckipid={ImpersonationParameter}"
        /// </summary>
        /// <value>
        /// A <see cref="System.String"/> representing the impersonation parameter.
        /// </value>
        [NotMapped]
        [LavaVisible]
        public virtual string ImpersonationParameter
        {
            get
            {
                return this.GetImpersonationParameter();
            }
        }

        /// <summary>
        /// Creates and stores a new PersonToken for a person using the default ExpireDateTime and UsageLimit.
        /// Returns the encrypted URLEncoded Token which can be used as a rckipid.
        /// NOTE: Use the GetImpersonationParameter(...) methods to specify an expiration date, usage limit or pageid
        /// </summary>
        /// <value>
        /// A <see cref="T:System.String" /> that represents a URL friendly version of the entity's unique key.
        /// </value>
        [NotMapped]
        public override string EncryptedKey
        {
            get
            {
                // in the case of Person, use an encrypted PersonToken instead of the base.UrlEncodedKey
                return this.GetImpersonationToken();
            }
        }

        /// <summary>
        /// Creates and stores a new PersonToken for a person using the default ExpireDateTime and UsageLimit.
        /// Returns the encrypted URLEncoded Token which can be used as a rckipid.
        /// NOTE: Use the GetImpersonationParameter(...) methods to specify an expiration date, usage limit or pageid
        /// </summary>
        /// <value>
        /// A <see cref="T:System.String" /> that represents a URL friendly version of the entity's unique key.
        /// </value>
        [NotMapped]
        [LavaVisible]
        public override string UrlEncodedKey
        {
            get
            {
                // in the case of Person, use an encrypted PersonToken instead of the base.UrlEncodedKey
                return this.GetImpersonationToken();
            }
        }

        /// <summary>
        /// Gets a value indicating whether [allows interactive bulk indexing].
        /// </summary>
        /// <value>
        /// <c>true</c> if [allows interactive bulk indexing]; otherwise, <c>false</c>.
        /// </value>
        [NotMapped]
        public bool AllowsInteractiveBulkIndexing
        {
            get
            {
                return true;
            }
        }

        /// <summary>
        /// Gets the <see cref="Rock.Model.PersonAlias">primary alias</see>.
        /// </summary>
        /// <value>
        /// The primary alias.
        /// </value>
        [NotMapped]
        [LavaVisible]
        public virtual PersonAlias PrimaryAlias
        {
            get
            {
                return Aliases.FirstOrDefault( a => a.AliasPersonId == Id );
            }
        }

        /// <summary>
        /// Gets a value indicating whether this <see cref="Person"/> has a chat-specific <see cref="PersonAlias"/>,
        /// indicating they have a presence in Rock's chat system.
        /// </summary>
        [NotMapped]
        [LavaVisible]
        public virtual bool HasChatAlias
        {
            get
            {
                return Aliases.Any( a => a.Name == ChatHelper.ChatPersonAliasName );
            }
        }

        #region Methods

        /// <summary>
        /// Gets the <see cref="Rock.Model.UserLogin"/> of the user being impersonated.
        /// </summary>
        /// <value>
        /// Th <see cref="Rock.Model.UserLogin"/> of the user being impersonated.
        /// </value>
        /*
            9/4/26 - CLAUDE

            Obsoleted with the move to the PersonSession model. This method built a
            transient, unsaved UserLogin wrapper so the old rckipid identity-name
            branch in SecuredAttribute could treat an impersonation token like a
            normal login. That branch is gone: impersonation tokens are now converted
            into UserToken PersonSessions by PersonSessionService.ProcessImpersonationToken,
            and the current person is resolved from the RockRequestContext. Removing
            the SecuredAttribute call site left this method with no remaining callers.

            Reason: Impersonation is now handled by the PersonSession pipeline.
        */
        [Obsolete( "Impersonation is now handled by PersonSessionService.ProcessImpersonationToken. This method is no longer used." )]
        [RockObsolete( "21.0" )]
        public virtual UserLogin GetImpersonatedUser()
        {
            UserLogin user = new UserLogin();
            user.UserName = this.FullName;
            user.PersonId = this.Id;
            user.Person = this;
            return user;
        }

        /// <summary>
        /// Creates and stores a new PersonToken for a person using the default ExpireDateTime and UsageLimit.
        /// Returns the encrypted URLEncoded Token which can be used as a rckipid.
        /// </summary>
        /// <returns></returns>
        public virtual string GetImpersonationToken()
        {
            return GetImpersonationToken( null, null, null );
        }

        /// <summary>
        /// Creates and stores a new PersonToken for a person using the default ExpireDateTime and UsageLimit.
        /// Returns the encrypted URLEncoded Token along with the ImpersonationParameter key in the form of "rckipid={ImpersonationParameter}"
        /// </summary>
        /// <returns></returns>
        /// <value>
        /// A <see cref="System.String" /> representing the impersonation parameter.
        /// </value>
        public virtual string GetImpersonationParameter()
        {
            return GetImpersonationParameter( null, null, null );
        }

        /// <summary>
        /// Builds an encrypted action identifier string for the person instance.
        /// Returns the encrypted URLEncoded identifier"
        /// </summary>
        /// <returns></returns>
        /// <value>
        /// A <see cref="System.String" /> representing the person action identifier.
        /// </value>
        public virtual string GetPersonActionIdentifier( string action )
        {
            var encryptedToken = Rock.Security.Encryption.EncryptString( $"{Guid}>{action}" );

            // do a Replace('%', '!') after we UrlEncode it (to make it more safely embeddable in HTML and cross browser compatible)
            return System.Web.HttpUtility.UrlEncode( encryptedToken ).Replace( '%', '!' );
        }

        /// <summary>
        /// Builds an encrypted action identifier stringfor the person instance.
        /// Returns the encrypted URLEncoded Token along with the identifier key in the form of "rckipid={PersonActionIdentifier}"
        /// </summary>
        /// <returns></returns>
        /// <value>
        /// A <see cref="System.String" /> representing the person action identifier.
        /// </value>
        public virtual string GetPersonActionIdentifierParameter( string action )
        {
            return $"rckid={GetPersonActionIdentifier( action )}";
        }

        /// <summary>
        /// Creates and stores a new PersonToken for a person using the specified ExpireDateTime, UsageLimit, and Page
        /// Returns the encrypted URLEncoded Token along with the ImpersonationParameter key in the form of "rckipid={ImpersonationParameter}"
        /// </summary>
        /// <param name="expireDateTime">The expire date time.</param>
        /// <param name="usageLimit">The usage limit.</param>
        /// <param name="pageId">The page identifier.</param>
        /// <returns></returns>
        /// <value>
        /// A <see cref="System.String" /> representing the impersonation parameter.
        /// </value>
        public virtual string GetImpersonationParameter( DateTime? expireDateTime, int? usageLimit, int? pageId )
        {
            return $"rckipid={GetImpersonationToken( expireDateTime, usageLimit, pageId )}";
        }

        /// <summary>
        /// Creates and stores a new PersonToken for a person using the specified ExpireDateTime, UsageLimit, and Page
        /// Returns the encrypted URLEncoded Token which can be used as a rckipid.
        /// </summary>
        /// <returns></returns>
        public virtual string GetImpersonationToken( DateTime? expireDateTime, int? usageLimit, int? pageId )
        {
            return PersonToken.CreateNew( this.PrimaryAlias, expireDateTime, usageLimit, pageId );
        }

        /// <summary>
        /// Gets an anchor tag for linking to person profile
        /// </summary>
        /// <param name="rockUrlRoot">The rock URL root.</param>
        /// <param name="cssClass">The CSS class.</param>
        /// <returns></returns>
        public string GetAnchorTag( string rockUrlRoot, string cssClass = "" )
        {
            /*
                10/19/2026 - MSE

                The CSS class is placed in a quoted attribute, so it is encoded the same way as
                the name to keep a caller supplied value from breaking out of the attribute.

                Reason: Keep the anchor tag safe for any caller supplied CSS class.
            */
            return string.Format( "<a class='{0}' href='{1}Person/{2}'>{3}</a>", cssClass.EncodeHtml(), rockUrlRoot, Id, FullName.EncodeHtml() );
        }

        /// <summary>
        /// Gets an anchor tag to send person a communication
        /// </summary>
        /// <param name="rockUrlRoot">The rock URL root.</param>
        /// <param name="cssClass">The CSS class.</param>
        /// <param name="preText">The pre text.</param>
        /// <param name="postText">The post text.</param>
        /// <param name="styles">The styles.</param>
        /// <returns></returns>
        /// <value>
        /// The email tag.
        /// </value>
        public string GetEmailTag( string rockUrlRoot, string cssClass = "", string preText = "", string postText = "", string styles = "" )
        {
            return GetEmailTag( rockUrlRoot, null, cssClass, preText, postText, styles );
        }

        /// <summary>
        /// Gets an anchor tag to send person a communication
        /// </summary>
        /// <param name="rockUrlRoot">The rock URL root.</param>
        /// <param name="communicationPageReference">The communication page reference.</param>
        /// <param name="cssClass">The CSS class.</param>
        /// <param name="preText">The pre text.</param>
        /// <param name="postText">The post text.</param>
        /// <param name="styles">The styles.</param>
        /// <returns></returns>
        /// <value>
        /// The email tag.
        /// </value>
        public string GetEmailTag( string rockUrlRoot, Rock.Web.PageReference communicationPageReference, string cssClass = "", string preText = "", string postText = "", string styles = "" )
        {
            if ( !string.IsNullOrWhiteSpace( Email ) )
            {
                if ( IsEmailActive )
                {
                    rockUrlRoot.EnsureTrailingBackslash();

                    // get email link preference (new communication/mailto)
                    var globalAttributes = GlobalAttributesCache.Get();
                    string emailLinkPreference = globalAttributes.GetValue( "PreferredEmailLinkType" );

                    string emailLink = string.Empty;

                    // create link
                    if ( string.IsNullOrWhiteSpace( emailLinkPreference ) || emailLinkPreference == "1" )
                    {
                        if ( communicationPageReference != null )
                        {
                            communicationPageReference.QueryString = new System.Collections.Specialized.NameValueCollection( communicationPageReference.QueryString ?? new System.Collections.Specialized.NameValueCollection() );
                            communicationPageReference.QueryString["person"] = this.Id.ToString();
                            emailLink = new Rock.Web.PageReference( communicationPageReference.PageId, communicationPageReference.RouteId, communicationPageReference.Parameters, communicationPageReference.QueryString ).BuildUrl();
                        }
                        else
                        {
                            emailLink = string.Format( "{0}Communication?person={1}", rockUrlRoot, Id );
                        }
                    }
                    else
                    {
                        emailLink = string.Format( "mailto:{0}", Email );
                    }

                    var encodedLink = emailLink.EncodeHtml();
                    var encodedEmail = Email.EncodeHtml();

                    switch ( EmailPreference )
                    {
                        case EmailPreference.EmailAllowed:
                            {
                                return string.Format(
                                    "<a class='{0}' style='{1}' href='{2}'>{3} {4} {5}</a>",
                                    cssClass,
                                    styles,
                                    encodedLink,
                                    preText,
                                    encodedEmail,
                                    postText );
                            }

                        case EmailPreference.NoMassEmails:
                            {
                                return string.Format(
                                    "<span class='js-email-status email-status no-mass-email'><a class='{0}' href='{1}'>{2} {3} {4} <i class='ti ti-switch-3' data-toggle='tooltip' data-placement='top' title='Email Preference is set to \"No Mass Emails\"'></i></a> </span>",
                                    cssClass,
                                    encodedLink,
                                    preText,
                                    encodedEmail,
                                    postText );
                            }

                        case EmailPreference.DoNotEmail:
                            {
                                return string.Format(
                                    "<span class='{0} js-email-status email-status do-not-email'>{1} {2} {3} <i class='ti ti-ban text-sm text-danger' data-toggle='tooltip' data-placement='top' title='Email Preference is set to \"Do Not Email\"'></i></span>",
                                    cssClass,
                                    preText,
                                    encodedEmail,
                                    postText );
                            }
                    }
                }
                else
                {
                    return string.Format(
                        "<span class='js-email-status not-active email-status'>{1} <i class='ti ti-alert-triangle' data-toggle='tooltip' data-placement='top' title='Email is not active. {0}'></i></span>",
                        EmailNote.EncodeHtml(),
                        Email.EncodeHtml() );
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Uploads the person's photo from the specified url and sets it as the person's Photo using the default BinaryFileType.
        /// </summary>
        /// <param name="photoUri">The photo URI.</param>
        public void SetPhotoFromUrl( Uri photoUri )
        {
            this.SetPhotoFromUrl( photoUri, Rock.SystemGuid.BinaryFiletype.PERSON_IMAGE.AsGuid() );
        }

        /// <summary>
        /// Uploads the person's photo from the specified url and sets it as the person's Photo using the specified BinaryFileType.
        /// </summary>
        /// <param name="photoUri">The photo URI.</param>
        /// <param name="binaryFileTypeGuid">The binary file type unique identifier.</param>
        public void SetPhotoFromUrl( Uri photoUri, Guid binaryFileTypeGuid )
        {
            try
            {
                HttpWebRequest imageRequest = ( HttpWebRequest ) HttpWebRequest.Create( photoUri );
                HttpWebResponse imageResponse = ( HttpWebResponse ) imageRequest.GetResponse();
                var imageStream = imageResponse.GetResponseStream();
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var binaryFileType = new BinaryFileTypeService( rockContext ).GetNoTracking( binaryFileTypeGuid );
                    using ( MemoryStream photoData = new MemoryStream() )
                    {
                        imageStream.CopyTo( photoData );
                        var fileName = this.FullName.RemoveSpaces().MakeValidFileName();
                        if ( fileName.IsNullOrWhiteSpace() )
                        {
                            fileName = "PersonPhoto";
                        }

                        // Remote servers often send images as binary/octet-stream, which
                        // GetImage.ashx refuses to serve. Use the type from the image's
                        // contents when we can, otherwise keep what the server sent.
                        photoData.Position = 0;
                        var mimeType = Rock.Utility.FileUtilities.GetImageMimeType( photoData ) ?? imageResponse.ContentType;

                        var binaryFile = new BinaryFile()
                        {
                            FileName = fileName,
                            MimeType = mimeType,
                            BinaryFileTypeId = binaryFileType.Id,
                            IsTemporary = true
                        };

                        binaryFile.SetStorageEntityTypeId( binaryFileType.StorageEntityTypeId );

                        byte[] photoDataBytes = photoData.ToArray();
                        binaryFile.FileSize = photoDataBytes.Length;
                        binaryFile.ContentStream = new MemoryStream( photoDataBytes );

                        var binaryFileService = new BinaryFileService( rockContext );
                        binaryFileService.Add( binaryFile );
                        rockContext.SaveChanges();

                        this.PhotoId = binaryFile.Id;
                    }
                }
            }
            catch ( Exception ex )
            {
                throw new Exception( $"Unable to set photo from {photoUri},", ex );
            }
        }

        /// <summary>
        /// Creates a <see cref="System.Collections.Generic.Dictionary{String, Object}"/> of the Person object
        /// </summary>
        /// <returns>A <see cref="System.Collections.Generic.Dictionary{String, Object}"/> of the Person object.</returns>
        public override Dictionary<string, object> ToDictionary()
        {
            var dictionary = base.ToDictionary();
            dictionary.TryAdd( "Age", AgePrecise );
            dictionary.TryAdd( "DaysToBirthday", this.DaysToBirthdayOrNull );
            dictionary.TryAdd( "DaysToAnniversary", this.DaysToAnniversaryOrNull );
            dictionary.TryAdd( "FullName", FullName );
            dictionary.TryAdd( "PrimaryAliasId", this.PrimaryAliasId );
            return dictionary;
        }

        /// <summary>
        /// Determines whether the specified action is authorized.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="person">The person.</param>
        /// <returns>
        ///   <c>true</c> if the specified action is authorized; otherwise, <c>false</c>.
        /// </returns>
        public override bool IsAuthorized( string action, Person person )
        {
            if ( person != null && person.Guid.Equals( this.Guid ) )
            {
                return true;
            }
            else
            {
                return base.IsAuthorized( action, person );
            }
        }

        /// <summary>
        /// Gets the campus.
        /// </summary>
        /// <returns></returns>
        public Campus GetCampus()
        {
            // If PrimaryCampus has been calculated, use that. Otherwise, retrieve the campus of the primary family.
            if ( this.PrimaryCampus != null )
            {
                return this.PrimaryCampus;
            }
            else
            {
                var primaryFamily = this.GetFamily();

                return primaryFamily != null ? primaryFamily.Campus : null;
            }
        }

        /// <summary>
        /// Gets the campus ids for all the families that a person belongs to.
        /// </summary>
        /// <returns></returns>
        public List<int> GetCampusIds()
        {
            return this.GetFamilies()
                .Where( f => f.CampusId.HasValue )
                .Select( f => f.CampusId.Value )
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Calculates the top-most signal and updates the person properties.
        /// </summary>
        public void CalculateSignals()
        {
            if ( Signals != null )
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var topSignal = Signals
                    .Where( s => !s.ExpirationDate.HasValue || s.ExpirationDate >= RockDateTime.Now )
                    .Select( s => new
                    {
                        Id = s.Id,
                        SignalType = SignalTypeCache.Get( s.SignalTypeId )
                    } )
                    .OrderBy( s => s.SignalType.Order )
                    .ThenBy( s => s.SignalType.Id )
                    .FirstOrDefault();

                TopSignalId = topSignal?.Id;
                TopSignalIconCssClass = topSignal?.SignalType.SignalIconCssClass;
                TopSignalColor = topSignal?.SignalType.SignalColor;
            }
        }

        /// <summary>
        /// Gets the phone number.
        /// </summary>
        /// <param name="phoneType">Type of the phone.</param>
        /// <returns>The first matching <see cref="PhoneNumber"/> or <c>null</c> if none was found.</returns>
        public PhoneNumber GetPhoneNumber( Guid phoneType )
        {
            int numberTypeValueId = DefinedValueCache.GetId( phoneType ) ?? 0;
            return PhoneNumbers?.FirstOrDefault( n => n.NumberTypeValueId == numberTypeValueId );
        }

        /// <summary>
        /// Gets the phone number.
        /// </summary>
        /// <param name="phoneType">Type of the phone.</param>
        /// <param name="rockContext">The context to use if access to the database is required.</param>
        /// <returns>The first matching <see cref="PhoneNumber"/> or <c>null</c> if none was found.</returns>
        public PhoneNumber GetPhoneNumber( Guid phoneType, RockContext rockContext )
        {
            int numberTypeValueId = DefinedValueCache.Get( phoneType, rockContext )?.Id ?? 0;
            return PhoneNumbers?.FirstOrDefault( n => n.NumberTypeValueId == numberTypeValueId );
        }

        /// <summary>
        /// Determines whether this Person can receive emails.
        /// </summary>
        /// <param name="isBulk">if set to <c>true</c> this method will validate that this Person can receive bulk emails.</param>
        /// <returns>
        ///   <c>true</c> if this Person can receive emails; otherwise, <c>false</c>.
        /// </returns>
        public bool CanReceiveEmail( bool isBulk = true )
        {
            var userAllowsBulk = EmailPreference != EmailPreference.NoMassEmails;

            return Email.IsNotNullOrWhiteSpace()
                    && IsEmailActive
                    && EmailPreference != EmailPreference.DoNotEmail
                    && ( !isBulk || userAllowsBulk );
        }
        #endregion

        #region Static Helper Methods

        /// <summary>
        ///
        /// </summary>
        public sealed class CalculateFamilySalutationArgs
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="CalculateFamilySalutationArgs"/> class.
            /// </summary>
            /// <param name="includeChildren">if set to <c>true</c> [include children].</param>
            public CalculateFamilySalutationArgs( bool includeChildren )
            {
                IncludeChildren = includeChildren;
            }

            /// <summary>
            /// Gets or sets a value indicating whether [include children].
            /// </summary>
            /// <value>
            ///   <c>true</c> if [include children]; otherwise, <c>false</c>.
            /// </value>
            public bool IncludeChildren { get; set; } = false;

            /// <summary>
            /// Gets or sets a value indicating whether [include inactive].
            /// </summary>
            /// <value>
            ///   <c>true</c> if [include inactive]; otherwise, <c>false</c>.
            /// </value>
            public bool IncludeInactive { get; set; } = false;

            /// <summary>
            /// Gets or sets a value indicating whether [use formal names].
            /// </summary>
            /// <value>
            ///   <c>true</c> if [use formal names]; otherwise, <c>false</c>.
            /// </value>
            public bool UseFormalNames { get; set; } = false;

            /// <summary>
            /// Gets or sets the final separator.
            /// </summary>
            /// <value>
            /// The final separator.
            /// </value>
            public string FinalSeparator { get; set; } = "&";

            /// <summary>
            /// Gets or sets the separator.
            /// </summary>
            /// <value>
            /// The separator.
            /// </value>
            public string Separator { get; set; } = ",";

            /// <summary>
            /// Gets or sets the limit to person ids.
            /// </summary>
            /// <value>
            /// The limit to person ids.
            /// </value>
            public int[] LimitToPersonIds { get; set; } = null;

            /// <summary>
            /// Gets or sets the rock context.
            /// </summary>
            /// <value>
            /// The rock context.
            /// </value>
            public RockContext RockContext { get; set; } = null;
        }

        /// <summary>
        /// Calculates the family salutation.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="calculateFamilySalutationArgs">The calculate family salutation arguments.</param>
        /// <returns></returns>
        public static string CalculateFamilySalutation( Person person, CalculateFamilySalutationArgs calculateFamilySalutationArgs )
        {
            string familySalutation = null;
            if ( person.PrimaryFamilyId.HasValue )
            {
                var primaryFamily = person.PrimaryFamily ?? new GroupService( RockApp.Current.CreateRockContext() ).Get( person.PrimaryFamilyId.Value );
                if ( primaryFamily != null )
                {
                    familySalutation = GroupService.CalculateFamilySalutation( primaryFamily, calculateFamilySalutationArgs );
                }
            }

            if ( familySalutation.IsNullOrWhiteSpace() )
            {
                // This shouldn't happen, but if somehow there are no family members, just return the specified person's name
                familySalutation = $"{( calculateFamilySalutationArgs.UseFormalNames ? person.FirstName : person.NickName )} {person.LastName}";
            }

            return familySalutation;
        }

        /// <summary>
        /// Gets the person photo URL.
        /// </summary>
        /// <param name="person">The person to get the photo for.</param>
        /// <param name="maxWidth">The maximum width (in px).</param>
        /// <param name="maxHeight">The maximum height (in px).</param>
        /// <returns></returns>
        public static string GetPersonPhotoUrl( Person person, int? maxWidth = null, int? maxHeight = null )
        {
            // Convert maxsizes to size by selecting the greater of the values of maxwidth and maxheight
            int? size = maxWidth;

            if ( maxHeight.HasValue )
            {
                if ( size.HasValue && size.Value < maxHeight.Value )
                {
                    size = maxHeight.Value;
                }
            }

            return GetPersonPhotoUrl( person.Initials, person.PhotoId, person.Age, person.Gender, person.RecordTypeValueId, person.AgeClassification, size );
        }

        /// <summary>
        /// Gets the person photo URL from a person id (warning this will cause a database lookup).
        /// </summary>
        /// <param name="personId">The person identifier.</param>
        /// <param name="maxWidth">The maximum width (in px).</param>
        /// <param name="maxHeight">The maximum height (in px).</param>
        /// <returns></returns>
        public static string GetPersonPhotoUrl( int personId, int? maxWidth = null, int? maxHeight = null )
        {
            // Convert maxsizes to size by selecting the greater of the values of maxwidth and maxheight
            int? size = maxWidth;

            if ( maxHeight.HasValue )
            {
                if ( size.HasValue && size.Value < maxHeight.Value )
                {
                    size = maxHeight.Value;
                }
            }

            using ( RockContext rockContext = RockApp.Current.CreateRockContext() )
            {
                Person person = new PersonService( rockContext ).Get( personId );
                return GetPersonPhotoUrl( person, size );
            }
        }

        /// <summary>
        /// Gets the 'NoPictureUrl' for the person based on their Gender, Age, and RecordType (Person or Business)
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="maxWidth">The maximum width.</param>
        /// <param name="maxHeight">The maximum height.</param>
        /// <returns></returns>
        public static string GetPersonNoPictureUrl( Person person, int? maxWidth = null, int? maxHeight = null )
        {
            // Convert maxsizes to size by selecting the greater of the values of maxwidth and maxheight
            int? size = maxWidth;

            if ( maxHeight.HasValue )
            {
                if ( size.HasValue && size.Value < maxHeight.Value )
                {
                    size = maxHeight.Value;
                }
            }

            return GetPersonPhotoUrl( person.Initials, null, person.Age, person.Gender, person.RecordTypeValueId, person.AgeClassification, size );
        }

        /// <summary>
        /// Gets a signed avatar URL that shows the photo until the URL expires and the initials or icon avatar after that.
        /// </summary>
        /// <param name="initials">The initials to show when there is no photo; when blank, the icon avatar is used.</param>
        /// <param name="photoId">The binary file identifier of the person's photo, if any.</param>
        /// <param name="age">The person's age. Not used by the avatar.</param>
        /// <param name="gender">The gender used to pick the icon avatar.</param>
        /// <param name="recordTypeValueId">The person's record type value identifier.</param>
        /// <param name="ageClassification">The age classification used to pick the icon avatar.</param>
        /// <param name="size">The avatar's width and height in pixels.</param>
        /// <returns>The avatar URL, application-relative when there is an HTTP context and virtual (starting with <c>~/</c>) otherwise.</returns>
        /// <remarks>The URL stops showing the photo seven days after the start of the day it was created.</remarks>
        public static string GetPersonPhotoUrl( string initials, int? photoId, int? age, Gender gender, int? recordTypeValueId, AgeClassification? ageClassification, int? size = null )
        {
            // The photo is always identified by its IdKey, and the URL is signed with an expiration,
            // because GetAvatar.ashx only shows the photo for a signed URL that hasn't expired.
            var parameters = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>( "fileIdKey", photoId.HasValue ? IdHasher.Instance.GetHash( photoId.Value ) : null ),
                new KeyValuePair<string, string>( "AgeClassification", ageClassification?.ToString() ),
                new KeyValuePair<string, string>( "Gender", gender.ToString() ),
                new KeyValuePair<string, string>( "RecordTypeId", recordTypeValueId?.ToString() ),
                new KeyValuePair<string, string>( "Text", initials ),
                new KeyValuePair<string, string>( "Style", initials.IsNullOrWhiteSpace() ? "icon" : null ),
                new KeyValuePair<string, string>( "Size", size?.ToString() )
            };

            var virtualPath = $"~/GetAvatar.ashx?{AvatarUrlSignature.GetSignedQueryString( parameters )}";

#if REVIEW_NETFRAMEWORK
            if ( System.Web.HttpContext.Current == null )
#else
            if ( Rock.Net.RockRequestContextAccessor.Current == null )
#endif
            {
                return virtualPath;
            }
            else
            {
                return RockApp.Current.ResolveRockUrl( virtualPath );
            }
        }

        /// <summary>
        /// Gets the person image tag.
        /// </summary>
        /// <param name="person">The person to get the image for.</param>
        /// <param name="maxWidth">The maximum width (in px).</param>
        /// <param name="maxHeight">The maximum height (in px).</param>
        /// <param name="altText">The alt text to use on the image.</param>
        /// <param name="className">The css class name to apply to the image.</param>
        /// <returns></returns>
        public static string GetPersonPhotoImageTag( Person person, int? maxWidth = null, int? maxHeight = null, string altText = "", string className = "" )
        {
            Guid? recordTypeValueGuid = null;
            if ( person?.RecordStatusValueId != null )
            {
                recordTypeValueGuid = DefinedValueCache.Get( person.RecordTypeValueId.Value )?.Guid;
            }

            var personPhotoImageTagArgs = new GetPersonPhotoImageTagArgs
            {
                PhotoId = person?.PhotoId,
                Age = person?.Age,
                Gender = person?.Gender ?? Gender.Unknown,
                RecordTypeValueGuid = recordTypeValueGuid,
                AgeClassification = person.AgeClassification,
                MaxWidth = maxWidth,
                MaxHeight = maxHeight,
                AltText = altText,
                ClassName = className
            };

            return GetPersonPhotoImageTag( person?.Id, personPhotoImageTagArgs );
        }

        /// <summary>
        /// Gets the person image tag.
        /// </summary>
        /// <param name="personAlias">The person alias.</param>
        /// <param name="maxWidth">The maximum width (in px).</param>
        /// <param name="maxHeight">The maximum height (in px).</param>
        /// <param name="altText">The alt text to use on the image.</param>
        /// <param name="className">The css class name to apply to the image.</param>
        /// <returns></returns>
        public static string GetPersonPhotoImageTag( PersonAlias personAlias, int? maxWidth = null, int? maxHeight = null, string altText = "", string className = "" )
        {
            Person person = personAlias != null ? personAlias.Person : null;
            return GetPersonPhotoImageTag( person, maxWidth, maxHeight, altText, className );
        }

        /// <summary>
        /// Gets the person image tag.
        /// NOTE: You might want to use <seealso cref="GetPersonPhotoImageTag(int?, GetPersonPhotoImageTagArgs) "/> instead 
        /// </summary>
        /// <param name="personId">The person identifier.</param>
        /// <param name="photoId">The photo identifier.</param>
        /// <param name="age">The age.</param>
        /// <param name="gender">The gender.</param>
        /// <param name="recordTypeValueGuid">The record type value unique identifier.</param>
        /// <param name="maxWidth">The maximum width (in px).</param>
        /// <param name="maxHeight">The maximum height (in px).</param>
        /// <param name="altText">The alt text to use on the image.</param>
        /// <param name="className">The css class name to apply to the image.</param>
        /// <returns></returns>
        public static string GetPersonPhotoImageTag( int? personId, int? photoId, int? age, Gender gender, Guid? recordTypeValueGuid, int? maxWidth = null, int? maxHeight = null, string altText = "", string className = "" )
        {
            var personPhotoImageTagArgs = new GetPersonPhotoImageTagArgs
            {
                PhotoId = photoId,
                Age = age,
                Gender = gender,
                RecordTypeValueGuid = recordTypeValueGuid,
                MaxWidth = maxWidth,
                MaxHeight = maxHeight,
                AltText = altText,
                ClassName = className
            };

            return GetPersonPhotoImageTag( personId, personPhotoImageTagArgs );
        }

        /// <summary>
        /// Gets the person photo image tag.
        /// </summary>
        /// <param name="personId">The person identifier.</param>
        /// <param name="personPhotoImageTagArgs">The person photo image tag arguments.</param>
        /// <returns></returns>
        public static string GetPersonPhotoImageTag( int? personId, GetPersonPhotoImageTagArgs personPhotoImageTagArgs )
        {
            var photoUrl = new StringBuilder();

            string baseUrl = Rock.Configuration.RockApp.Current.HostingSettings.VirtualRootPath;
            string altText = personPhotoImageTagArgs.AltText;
            string className = personPhotoImageTagArgs.ClassName;
            int? photoId = personPhotoImageTagArgs.PhotoId;
            int? maxWidth = personPhotoImageTagArgs.MaxWidth;
            int? maxHeight = personPhotoImageTagArgs.MaxHeight;
            Guid? recordTypeValueGuid = personPhotoImageTagArgs.RecordTypeValueGuid;
            int? age = personPhotoImageTagArgs.Age;
            Gender gender = personPhotoImageTagArgs.Gender;

            string styleString = string.Empty;

            string altString = string.IsNullOrWhiteSpace( altText ) ? string.Empty :
                string.Format( " alt='{0}'", altText );

            string classString = string.IsNullOrWhiteSpace( className ) ? string.Empty :
                string.Format( " class='{0}'", className );

            if ( photoId.HasValue )
            {
                photoUrl.Append( FileUrlHelper.GetImageUrl( photoId.Value ) );
                if ( maxWidth.HasValue )
                {
                    photoUrl.AppendFormat( "&maxwidth={0}", maxWidth.Value );
                }

                if ( maxHeight.HasValue )
                {
                    photoUrl.AppendFormat( "&maxheight={0}", maxHeight.Value );
                }
            }
            else
            {
                if ( recordTypeValueGuid.HasValue && recordTypeValueGuid.Value == SystemGuid.DefinedValue.PERSON_RECORD_TYPE_BUSINESS.AsGuid() )
                {
                    photoUrl.Append( baseUrl + "Assets/Images/business-no-photo.svg?" );
                }
                else if ( age.HasValue && age.Value < 18 )
                {
                    // it's a child
                    photoUrl.Append( baseUrl + GetPhotoPath( gender, false ) );
                }
                else
                {
                    var ageClassification = personPhotoImageTagArgs.AgeClassification;
                    if ( personId.HasValue && !ageClassification.HasValue )
                    {
                        using ( var rockContext = RockApp.Current.CreateRockContext() )
                        {
                            ageClassification = new PersonService( rockContext ).GetSelect( personId.Value, s => s.AgeClassification );
                        }
                    }

                    if ( ageClassification.HasValue && ageClassification == AgeClassification.Child )
                    {
                        // it's a child
                        photoUrl.Append( baseUrl + GetPhotoPath( gender, false ) );
                    }
                    else
                    {
                        // it's an adult
                        photoUrl.Append( baseUrl + GetPhotoPath( gender, true ) );
                    }
                }
            }

            return string.Format( "<img src='{0}'{1}{2}{3}/>", photoUrl.ToString(), styleString, altString, classString );
        }

        /// <summary>
        /// Gets the photo path based on the gender and adult/child status.
        /// </summary>
        /// <param name="gender">The gender.</param>
        /// <param name="isAdult">if set to <c>true</c> is adult.</param>
        /// <returns></returns>
        private static string GetPhotoPath( Gender gender, bool isAdult )
        {
            if ( isAdult )
            {
                switch ( gender )
                {
                    case Gender.Female:
                        {
                            return "Assets/Images/person-no-photo-female.svg?";
                        }

                    case Gender.Male:
                        {
                            return "Assets/Images/person-no-photo-male.svg?";
                        }

                    default:
                        {
                            return "Assets/Images/person-no-photo-unknown.svg?";
                        }
                }
            }

            switch ( gender )
            {
                case Gender.Female:
                    {
                        return "Assets/Images/person-no-photo-child-female.svg?";
                    }

                case Gender.Male:
                    {
                        return "Assets/Images/person-no-photo-child-male.svg?";
                    }

                default:
                    {
                        return "Assets/Images/person-no-photo-child-unknown.svg?";
                    }
            }
        }

        /// <summary>
        /// Gets the HTML markup to use for displaying the top-most signal icon for this person.
        /// </summary>
        /// <returns>A string that represents the Icon to display or an empty string if no signal is active.</returns>
        public string GetSignalMarkup()
        {
            return Person.GetSignalMarkup( TopSignalColor, TopSignalIconCssClass );
        }

        /// <summary>
        /// Gets the HTML markup to use for displaying the given signal color and icon.
        /// </summary>
        /// <returns>A string that represents the Icon to display or an empty string if no signal color was provided.</returns>
        public static string GetSignalMarkup( string signalColor, string signalIconCssClass )
        {
            if ( !string.IsNullOrWhiteSpace( signalColor ) )
            {
                return string.Format(
                    "<i class='{1}' style='color: {0};' title='signal'></i>",
                    signalColor,
                    !string.IsNullOrWhiteSpace( signalIconCssClass ) ? signalIconCssClass : "ti ti-flag" );
            }

            return string.Empty;
        }

        /// <summary>
        /// Adds the related person to the selected person's known relationships with a role of 'Can check in' which
        /// is typically configured to allow check-in.  If an inverse relationship is configured for 'Can check in'
        /// (i.e. 'Allow check in by'), that relationship will also be created.
        /// </summary>
        /// <param name="personId">A <see cref="System.Int32" /> representing the Id of the Person.</param>
        /// <param name="relatedPersonId">A <see cref="System.Int32" /> representing the Id of the related Person.</param>
        /// <param name="rockContext">The rock context.</param>
        public static void CreateCheckinRelationship( int personId, int relatedPersonId, RockContext rockContext = null )
        {
            var knownRelationshipGroupType = GroupTypeCache.Get( Rock.SystemGuid.GroupType.GROUPTYPE_KNOWN_RELATIONSHIPS );
            var canCheckInRole = knownRelationshipGroupType.Roles.FirstOrDefault( r => r.Guid.Equals( new Guid( Rock.SystemGuid.GroupRole.GROUPROLE_KNOWN_RELATIONSHIPS_CAN_CHECK_IN ) ) );
            if ( canCheckInRole != null )
            {
                rockContext = rockContext ?? RockApp.Current.CreateRockContext();
                var groupMemberService = new GroupMemberService( rockContext );
                groupMemberService.CreateKnownRelationship( personId, relatedPersonId, canCheckInRole.Id );
            }
        }

        /// <summary>
        /// Formats the full name.
        /// </summary>
        /// <param name="nickName">The nick name.</param>
        /// <param name="lastName">The last name.</param>
        /// <param name="suffix">The suffix.</param>
        /// <returns></returns>
        public static string FormatFullName( string nickName, string lastName, string suffix )
        {
            var fullName = new StringBuilder();

            fullName.AppendFormat( "{0} {1}", nickName, lastName );

            if ( !string.IsNullOrWhiteSpace( suffix ) )
            {
                fullName.AppendFormat( " {0}", suffix );
            }

            return fullName.ToString();
        }

        /// <summary>
        /// Formats the full name.
        /// </summary>
        /// <param name="nickName">The nick name.</param>
        /// <param name="lastName">The last name.</param>
        /// <param name="suffixValueId">The suffix value identifier.</param>
        /// <param name="recordTypeValueId">The record type value identifier.</param>
        /// <returns></returns>
        public static string FormatFullName( string nickName, string lastName, int? suffixValueId, int? recordTypeValueId = null )
        {
            if ( IsNameless( recordTypeValueId ) )
            {
                return "Nameless Person";
            }

            if ( IsBusiness( recordTypeValueId ) )
            {
                return lastName;
            }

            if ( suffixValueId.HasValue )
            {
                var suffix = DefinedValueCache.Get( suffixValueId.Value );
                if ( suffix != null )
                {
                    return FormatFullName( nickName, lastName, suffix.Value );
                }
            }

            return FormatFullName( nickName, lastName, string.Empty );
        }

        /// <summary>
        /// Given a grade offset, returns the graduation year
        /// </summary>
        /// <param name="gradeOffset"></param>
        /// <returns></returns>
        public static int? GraduationYearFromGradeOffset( int? gradeOffset )
        {
            if ( gradeOffset.HasValue && gradeOffset.Value >= 0 )
            {
                return PersonService.GetCurrentGraduationYear() + gradeOffset.Value;
            }

            return null;
        }

        /// <summary>
        /// Given a graduation year returns the grade offset
        /// </summary>
        /// <param name="graduationYear">The graduation year.</param>
        /// <returns></returns>
        public static int? GradeOffsetFromGraduationYear( int? graduationYear )
        {
            if ( !graduationYear.HasValue )
            {
                return null;
            }
            else
            {
                return graduationYear.Value - PersonService.GetCurrentGraduationYear();
            }
        }

        /// <summary>
        /// Determines whether person has graduated based on grade offset
        /// </summary>
        /// <param name="gradeOffset">The grade offset.</param>
        /// <returns></returns>
        public static bool? HasGraduatedFromGradeOffset( int? gradeOffset )
        {
            if ( gradeOffset.HasValue )
            {
                return gradeOffset < 0;
            }

            return null;
        }

        /// <summary>
        /// Formats the grade based on graduation year
        /// </summary>
        /// <param name="graduationYear">The graduation year.</param>
        /// <returns></returns>
        public static string GradeFormattedFromGraduationYear( int? graduationYear )
        {
            return GradeFormattedFromGradeOffset( GradeOffsetFromGraduationYear( graduationYear ) );
        }

        /// <summary>
        /// Gets the grade abbreviation attribute based on graduation year.
        /// </summary>
        /// <param name="graduationYear">The graduation year.</param>
        /// <returns>
        /// Returns a string of the abbreviation attribute.
        /// </returns>
        internal static string GradeAbbreviationFromGraduationYear( int? graduationYear )
        {
            return GradeAbbreviationFromGradeOffset( GradeOffsetFromGraduationYear( graduationYear ) );
        }

        /// <summary>
        /// Formats the grade based on grade offset
        /// </summary>
        /// <param name="gradeOffset">The grade offset.</param>
        /// <returns></returns>
        public static string GradeFormattedFromGradeOffset( int? gradeOffset )
        {
            // If the grade offset does not have a value or it is less than zero, return an empty string.
            if ( !gradeOffset.HasValue || gradeOffset < 0 )
            {
                return string.Empty;
            }

            var schoolGrades = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.SCHOOL_GRADES.AsGuid() );
            if ( schoolGrades == null )
            {
                return string.Empty;
            }

            var sortedGradeValues = schoolGrades.DefinedValues.OrderBy( a => a.Value.AsInteger() );
            var schoolGradeValue = sortedGradeValues.Where( a => a.Value.AsInteger() >= gradeOffset.Value ).FirstOrDefault();
            if ( schoolGradeValue == null )
            {
                return string.Empty;
            }

            return schoolGradeValue.Description;
        }

        /// <summary>
        /// Gets the grade abbreviation attribute based on grade offset.
        /// </summary>
        /// <param name="gradeOffset">The grade offset.</param>
        /// <returns>
        /// Returns a string of the abbreviation attribute.
        /// </returns>
        internal static string GradeAbbreviationFromGradeOffset( int? gradeOffset )
        {
            // If the grade offset does not have a value or it is less than zero, return an empty string.
            if ( !gradeOffset.HasValue || gradeOffset < 0 )
            {
                return string.Empty;
            }

            var schoolGrades = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.SCHOOL_GRADES.AsGuid() );
            if ( schoolGrades == null )
            {
                return string.Empty;
            }

            var sortedGradeValues = schoolGrades.DefinedValues.OrderBy( a => a.Value.AsInteger() );
            var schoolGradeValue = sortedGradeValues.Where( a => a.Value.AsInteger() >= gradeOffset.Value ).FirstOrDefault();
            if ( schoolGradeValue == null )
            {
                return string.Empty;
            }

            // If there is an abbreviation, return it.  Otherwise, return an empty string.
            return schoolGradeValue.Attributes.ContainsKey( "Abbreviation" ) ? schoolGradeValue.GetAttributeValue( "Abbreviation" ) : string.Empty;
        }

        /// <summary>
        /// Gets the home locations for all the person id's passed in. If a person is in
        /// more than one family or that family has more than one home address a single
        /// location is provided.
        /// </summary>
        /// <param name="personIds">The person ids.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <returns></returns>
        public static Dictionary<int, Location> GetHomeLocations( List<int> personIds, RockContext rockContext = null )
        {
            var personHomeAddresses = new Dictionary<int, Location>();

            if ( personIds != null )
            {
                rockContext = rockContext ?? RockApp.Current.CreateRockContext();

                Guid? homeAddressGuid = Rock.SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME.AsGuidOrNull();
                Guid? familyGuid = new Guid( Rock.SystemGuid.GroupType.GROUPTYPE_FAMILY );

                if ( homeAddressGuid.HasValue && familyGuid.HasValue )
                {
                    var homeAddressDv = DefinedValueCache.Get( homeAddressGuid.Value );
                    var familyGroupType = GroupTypeCache.Get( familyGuid.Value );
                    if ( homeAddressDv != null && familyGroupType != null )
                    {
                        var personLocations = new GroupMemberService( rockContext ).Queryable()
                                .Where( m =>
                                     personIds.Contains( m.PersonId )
                                     && m.Group.GroupTypeId == familyGroupType.Id )
                                .Select( m => new
                                {
                                    m.PersonId,
                                    Location = m.Group.GroupLocations
                                                                     .Where( gl => gl.GroupLocationTypeValueId == homeAddressDv.Id )
                                                                     .Select( gl => gl.Location )
                                                                     .FirstOrDefault()
                                } ).ToList();

                        foreach ( var personLocation in personLocations )
                        {
                            if ( !personHomeAddresses.ContainsKey( personLocation.PersonId ) )
                            {
                                personHomeAddresses.Add( personLocation.PersonId, personLocation.Location );
                            }
                        }
                    }
                }
            }

            return personHomeAddresses;
        }

        /// <summary>
        /// Gets the age bracket.
        /// </summary>
        /// <param name="age">The age.</param>
        /// <returns></returns>
        public static AgeBracket GetAgeBracket( int? age )
        {
            if ( age == null )
            {
                return AgeBracket.Unknown;
            }

            if ( age >= 0 && age <= 5 )
            {
                return Enums.Crm.AgeBracket.ZeroToFive;
            }
            else if ( age >= 6 && age <= 12 )
            {
                return Enums.Crm.AgeBracket.SixToTwelve;
            }
            else if ( age >= 13 && age <= 17 )
            {
                return Enums.Crm.AgeBracket.ThirteenToSeventeen;
            }
            else if ( age >= 18 && age <= 24 )
            {
                return Enums.Crm.AgeBracket.EighteenToTwentyFour;
            }
            else if ( age >= 25 && age <= 34 )
            {
                return Enums.Crm.AgeBracket.TwentyFiveToThirtyFour;
            }
            else if ( age >= 35 && age <= 44 )
            {
                return Enums.Crm.AgeBracket.ThirtyFiveToFortyFour;
            }
            else if ( age >= 45 && age <= 54 )
            {
                return Enums.Crm.AgeBracket.FortyFiveToFiftyFour;
            }
            else if ( age >= 55 && age <= 64 )
            {
                return Enums.Crm.AgeBracket.FiftyFiveToSixtyFour;
            }
            else
            {
                return Enums.Crm.AgeBracket.SixtyFiveOrOlder;
            }
        }

        /// <summary>
        /// Calculate the number of days until the next occurrence of an annually recurring date.
        /// </summary>
        /// <param name="day">The day of the month</param>
        /// <param name="month">The month of the year</param>
        /// <param name="asAtDate">The reference date from which the next recurrence is calculated</param>
        /// <returns>
        /// The number of days from the reference date until the next occurrence of the annually recurring date,
        /// or null if the next occurrence date is invalid.
        /// </returns>
        internal static int? GetDaysToNextAnnualDate( int day, int month, DateTime asAtDate )
        {
            // Get the year of the next occurrence with regard to the asAtDate,
            // either this year or the following year.
            var year = asAtDate.Year;
            if ( month < asAtDate.Month
                || ( month == asAtDate.Month && day < asAtDate.Day ) )
            {
                year++;
            }

            // Validate the next occurrence.
            // If the date is not valid but the day is greater than 28, check the previous day for a valid date.
            // This addresses the case where the recurrence falls on a leap day and we take the previous day as the next recurrence.
            DateTime testDate;
            var yyyymm = $"{year}-{month}";
            while ( !DateTime.TryParse( $"{yyyymm}-{day}", out testDate ) && day > 28 )
            {
                day--;
            }

            // The recurrence day and month are invalid.
            if ( testDate == DateTime.MinValue )
            {
                return null;
            }

            return Convert.ToInt32( testDate.Subtract( asAtDate ).TotalDays );
        }

        #endregion

        #region Indexing Methods

        /// <summary>
        /// Bulks the index documents.
        /// </summary>
        public void BulkIndexDocuments()
        {
            // Index all people
            IndexPeopleRecords( false );
            // Index all businesses
            IndexPeopleRecords( true );
        }

        private IOrderedQueryable<Person> GetPersonIndexQuery( PersonService personService )
        {
            var recordTypePersonId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() ).Id;
            return personService.Queryable().AsNoTracking().Where( p => p.RecordTypeValueId == recordTypePersonId ).OrderBy( p => p.Id );
        }

        private IOrderedQueryable<Person> GetBusinessIndexQuery( PersonService personService )
        {
            var recordTypeBusinessId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_BUSINESS.AsGuid() ).Id;
            return personService.Queryable().AsNoTracking().Where( p => p.IsSystem == false && p.RecordTypeValueId == recordTypeBusinessId ).OrderBy( p => p.Id );
        }

        /// <summary>
        /// Indexes People  process the indexed documents and send them to the IndexContainer.
        /// </summary>
        /// <param name="isBusiness">Flag indicating whether the records in the query should be indexed as businesses.</param>
        private void IndexPeopleRecords( bool isBusiness = false )
        {            
            var bulkChunkSize = 1000;
            var pageSize = 1000;
            IndexBulkQueryInPages( pageSize, bulkChunkSize, isBusiness );
        }

        /// <summary>
        /// Called by <see cref="IndexPeopleRecords( bool )"/> to process all matching records in a single thread,
        /// batching them into fixed-size chunks for indexing. Processes a very large person query in disjoint
        /// pages of ascending Person.Id (keyset paging) so that every database command works on a bounded
        /// number of rows.
        /// </summary>
        /// <param name="pageSize">The maximum number of people to load from the database in a single page.</param>
        /// <param name="bulkChunkSize">The maximum number of documents to send to the index in a single batch operation.</param>
        /// <param name="isBusiness">If <c>true</c>, indexes business records instead of person records.</param>
        private void IndexBulkQueryInPages( int pageSize, int bulkChunkSize, bool isBusiness )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            rockContext.Database.SetCommandTimeout( 180 ); // Set a longer timeout for indexing operations
            var personService = new PersonService( rockContext );

            if ( isBusiness )
            {
                var businessQuery = GetBusinessIndexQuery( personService );

                var recordCounter = 0;
                var businessIndexes = new List<IndexModelBase>();

                foreach ( var business in businessQuery )
                {
                    recordCounter++;

                    businessIndexes.Add( BusinessIndex.LoadByModel( business ) );

                    if ( recordCounter >= bulkChunkSize )
                    {
                        IndexContainer.IndexDocuments( businessIndexes );
                        businessIndexes = new List<IndexModelBase>();
                        recordCounter = 0;
                    }
                }

                if ( businessIndexes.Any() )
                {
                    IndexContainer.IndexDocuments( businessIndexes );
                }
            }
            else
            {
                var basePersonQuery = GetPersonIndexQuery( personService );

                /*
                    10/30/2026 - MSE

                    This used to split the people into 8 shards with Id % 8 and load each
                    shard in one call. Every command then worked on 1/8 of the Person table,
                    which grows without limit and timed out on large databases (issue #7080).
                    Keyset paging on the clustered Id keeps every command to at most one page
                    of people, no matter how many people there are.

                    The page query uses the same base query as before, so the documents
                    produced are the same; only the batch each person is loaded in changes.

                    Reason: Bound the work of each indexing command so large databases do not time out.
                */
                foreach ( var pageIds in GetPersonIdPages( basePersonQuery, pageSize ) )
                {
                    // Declared inside the loop so the query below captures this page's
                    // values. LoadByModelBulk runs the page query several times.
                    var firstPageId = pageIds[0];
                    var lastPageId = pageIds[pageIds.Count - 1];
                    var pageQuery = basePersonQuery.Where( p => p.Id >= firstPageId && p.Id <= lastPageId );

                    var personIndexes = PersonIndex.LoadByModelBulk( pageQuery, rockContext );
                    var indexOperationCount = ( personIndexes.Count + bulkChunkSize - 1 ) / bulkChunkSize;
                    for ( int i = 0; i < indexOperationCount; i++ )
                    {
                        var startIndex = ( i * bulkChunkSize );
                        var limit = Math.Min( bulkChunkSize, personIndexes.Count - startIndex );
                        var bulkIndexes = personIndexes.GetRange( startIndex, limit );
                        IndexContainer.IndexDocuments( bulkIndexes );
                    }
                }
            }
        }

        /// <summary>
        /// Gets the Ids of the people in the query in ascending pages of at most
        /// <paramref name="pageSize"/> Ids each. Every Id in the query appears in
        /// exactly one page. Each page is only queried when the caller asks for it.
        /// </summary>
        /// <param name="personQuery">The query of people to page through.</param>
        /// <param name="pageSize">The maximum number of Ids in a single page.</param>
        /// <returns>The pages of person Ids, each sorted ascending.</returns>
        internal static IEnumerable<List<int>> GetPersonIdPages( IQueryable<Person> personQuery, int pageSize )
        {
            var lastPersonId = 0;

            while ( true )
            {
                // Declared inside the loop so the query captures this iteration's value.
                var afterPersonId = lastPersonId;

                var pageIds = personQuery
                    .Where( p => p.Id > afterPersonId )
                    .OrderBy( p => p.Id )
                    .Select( p => p.Id )
                    .Take( pageSize )
                    .ToList();

                if ( !pageIds.Any() )
                {
                    yield break;
                }

                yield return pageIds;

                /*
                    10/30/2026 - MSE

                    Advance from the Ids fetched here, never from the documents the
                    caller built. LoadByModelBulk skips people that fail to load, so a
                    page could produce no documents and paging from those would repeat
                    the same page forever.

                    Reason: Guarantee the paging always moves forward and ends.
                */
                lastPersonId = pageIds[pageIds.Count - 1];
            }
        }

        /// <summary>
        /// Deletes the indexed documents.
        /// </summary>
        public void DeleteIndexedDocuments()
        {
            IndexContainer.DeleteDocumentsByType<PersonIndex>();
            IndexContainer.DeleteDocumentsByType<BusinessIndex>();
        }

        /// <summary>
        /// Indexes the name of the model.
        /// </summary>
        /// <returns></returns>
        public Type IndexModelType()
        {
            return typeof( PersonIndex );
        }

        /// <summary>
        /// Indexes the document.
        /// </summary>
        /// <param name="id"></param>
        public void IndexDocument( int id )
        {
            var personEntity = new PersonService( RockApp.Current.CreateRockContext() ).Get( id );

            if ( personEntity != null )
            {
                if ( personEntity.RecordTypeValue.Guid == Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() )
                {
                    var indexItem = PersonIndex.LoadByModel( personEntity );
                    IndexContainer.IndexDocument( indexItem );
                }
                else if ( personEntity.RecordTypeValue.Guid == Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_BUSINESS.AsGuid() )
                {
                    var indexItem = BusinessIndex.LoadByModel( personEntity );
                    IndexContainer.IndexDocument( indexItem );
                }
            }
        }

        /// <summary>
        /// Deletes the indexed document.
        /// </summary>
        /// <param name="id"></param>
        public void DeleteIndexedDocument( int id )
        {
            var personEntity = new PersonService( RockApp.Current.CreateRockContext() ).Get( id );

            if ( personEntity != null )
            {
                if ( personEntity.RecordTypeValue.Guid == Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() )
                {
                    Type indexType = Type.GetType( "Rock.UniversalSearch.IndexModels.PersonIndex" );
                    IndexContainer.DeleteDocumentById( indexType, id );
                }
                else if ( personEntity.RecordTypeValue.Guid == Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_BUSINESS.AsGuid() )
                {
                    Type indexType = Type.GetType( "Rock.UniversalSearch.IndexModels.PersonIndex" );
                    IndexContainer.DeleteDocumentById( indexType, id );
                }
            }
        }

        /// <summary>
        /// Gets the index filter values.
        /// </summary>
        /// <returns></returns>
        public ModelFieldFilterConfig GetIndexFilterConfig()
        {
            return new ModelFieldFilterConfig() { FilterLabel = string.Empty, FilterField = string.Empty };
        }

        /// <summary>
        /// Gets the index filter field.
        /// </summary>
        /// <returns></returns>
        public bool SupportsIndexFieldFiltering()
        {
            return false;
        }

        #endregion
    }
}
