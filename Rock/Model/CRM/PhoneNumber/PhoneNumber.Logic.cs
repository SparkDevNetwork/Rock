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
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity;
using System.Data.Entity.Infrastructure;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

using Rock.Data;
using Rock.Web.Cache;

namespace Rock.Model
{
    public partial class PhoneNumber
    {
        #region Properties

        /// <summary>
        /// Gets the full phone number (country code and number). This should really only be used for queries and comparisons.
        /// NOTE: If <seealso cref="Number"/> is a partial number (for example, no area code), then FullNumber isn't really the full number, and neither is NumberFormatted.
        /// </summary>
        /// <value>
        /// The full number.
        /// </value>
        [Required]
        [MaxLength( 23 )]
        [NotClientWritable]
        [DataMember( IsRequired = true )]
#if NETFRAMEWORK
        [Index( "IX_FullNumber" )]
#endif
        public string FullNumber
        {
            get
            {
                _fullNumber = this.CountryCode + this.Number;
                return _fullNumber;
            }

            private set
            {
                _fullNumber = value;
            }
        }

        private string _fullNumber;

        /// <summary>
        /// Gets the number formatted with country code.
        /// </summary>
        /// <value>
        /// The number formatted with country code.
        /// </value>
        [DataMember]
        [NotMapped]
        public virtual string NumberFormattedWithCountryCode
        {
            get { return PhoneNumber.FormattedNumber( CountryCode, Number, true ); }
            private set { }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Returns a <see cref="System.String" /> containing the Number and represents this instance.
        /// </summary>
        /// <returns>
        /// A <see cref="System.String" /> containing the Number and represents this instance.
        /// </returns>
        public override string ToString()
        {
            if ( !IsUnlisted )
            {
                return FormattedNumber( CountryCode, Number );
            }
            else
            {
                return "Unlisted";
            }
        }

        /// <summary>
        /// Converts the phone number to a string that is correctly formatted to be used as an SMS phone number.
        /// </summary>
        /// <returns></returns>
        public string ToSmsNumber()
        {
            string smsNumber = this.Number;
            if ( !string.IsNullOrWhiteSpace( this.CountryCode ) )
            {
                smsNumber = "+" + this.CountryCode + this.Number;
            }
            return smsNumber;
        }

        /// <summary>
        /// Gets the defaults country code.
        /// </summary>
        /// <returns></returns>
        public static string DefaultCountryCode()
        {
            var definedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.COMMUNICATION_PHONE_COUNTRY_CODE.AsGuid() );
            if ( definedType != null )
            {
                string countryCode = definedType.DefinedValues.OrderBy( v => v.Order ).Select( v => v.Value ).FirstOrDefault();
                if ( !string.IsNullOrWhiteSpace( countryCode ) )
                {
                    return countryCode;
                }
            }

            return "1";
        }

        /// <summary>
        /// Formats the PhoneNumber in the format defined for the COMMUNICATION_PHONE_COUNTRY_CODE defined value(s).
        /// For example, for formatted number would look something like '(555) 555-1212'.
        /// </summary>
        /// <param name="countryCode">The country code.</param>
        /// <param name="number">A <see cref="System.String" /> containing the number to format.</param>
        /// <param name="includeCountryCode">if set to <c>true</c>, include the country code prefix.</param>
        /// <returns>
        /// A <see cref="System.String" /> containing the formatted number.
        /// </returns>
        public static string FormattedNumber( string countryCode, string number, bool includeCountryCode = false )
        {
            if ( string.IsNullOrWhiteSpace( number ) )
            {
                return string.Empty;
            }

            // Reformat the number using the format string specified for the country code.
            number = CleanNumber( number );

            var definedType = DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.COMMUNICATION_PHONE_COUNTRY_CODE.AsGuid() );
            if ( definedType != null )
            {
                var definedValues = definedType.DefinedValues.OrderBy( v => v.Order );
                if ( definedValues != null && definedValues.Any() )
                {
                    if ( string.IsNullOrWhiteSpace( countryCode ) )
                    {
                        countryCode = definedValues.Select( v => v.Value ).FirstOrDefault();
                    }

                    foreach ( var phoneFormat in definedValues.Where( v => v.Value.Equals( countryCode ) ).OrderBy( v => v.Order ) )
                    {
                        string match = phoneFormat.GetAttributeValue( "MatchRegEx" );
                        string replace = phoneFormat.GetAttributeValue( "FormatRegEx" );
                        if ( !string.IsNullOrWhiteSpace( match ) && !string.IsNullOrWhiteSpace( replace ) )
                        {
                            number = Regex.Replace( number, match, replace, RegexOptions.None );
                        }
                    }
                }
            }

            // If the output should include the country code, add the prefix if it is not already present in the formatted number.
            // If the output should exclude the country code, remove the prefix if it is present in the formatted number.
            if ( string.IsNullOrWhiteSpace( countryCode ) )
            {
                countryCode = DefaultCountryCode();
            }

            var countryCodePrefix = $"+{countryCode}";
            if ( includeCountryCode )
            {
                if ( !number.StartsWith( countryCodePrefix ) )
                {
                    number = string.Format( "+{0} {1}", countryCode, number );
                }
            }
            else
            {
                if ( number.StartsWith( countryCodePrefix ) )
                {
                    number = number.Substring( countryCodePrefix.Length ).Trim();
                }
            }

            return number;
        }

        /// <summary>
        /// Parses a formatted PhoneNumber to the Country Code and a Number parts.
        /// </summary>
        /// <param name="number">A <see cref="System.String" /> containing the number to format.</param>
        /// <param name="countryCodePart">The country code.</param>
        /// <param name="numberPart">A <see cref="System.String" /> containing the number to format.</param>
        /// <returns>
        /// A <see cref="System.Boolean" /> flag indicating if the parse was successful.
        /// </returns>
        /// <remarks>
        /// If it is specified, the country code must be prefixed with a "+" and terminated by a non-digit character.
        /// </remarks>

        public static bool TryParseNumber( string number, out string countryCodePart, out string numberPart )
        {
            countryCodePart = string.Empty;
            numberPart = string.Empty;

            if ( string.IsNullOrWhiteSpace( number ) )
            {
                return false;
            }

            number = number.Trim();

            if ( number.StartsWith( "+" ) )
            {
                // The number starts with a "+", so extract the country code.
                var matches = Regex.Match( number, @"\+(\d+)[^\d]+(.*)" );
                if ( matches.Groups.Count > 1 )
                {
                    countryCodePart = CleanNumber( matches.Groups[1].Value );
                }
                if ( matches.Groups.Count > 2 )
                {
                    numberPart = CleanNumber( matches.Groups[2].Value );
                }
            }
            else
            {
                // The number does not start with a "+", so assume it uses the default country code.
                countryCodePart = DefaultCountryCode();
                numberPart = CleanNumber( number );
            }

            var isValid = ( countryCodePart != null && numberPart != null );
            return isValid;
        }

        /// <summary>
        /// Removes non-numeric characters from a provided number.
        /// </summary>
        /// <param name="number">A <see cref="System.String"/> containing the phone number to clean.</param>
        /// <returns>A <see cref="System.String"/> containing the phone number with all non numeric characters removed. </returns>
        public static string CleanNumber( string number )
        {
            if ( !string.IsNullOrEmpty( number ) )
            {
                return digitsOnly.Replace( number, string.Empty );
            }
            else
            {
                return string.Empty;
            }
        }

        private static Regex digitsOnly = new Regex( @"[^\d]" );

        /// <summary>
        /// Sets the country code and number, and updates <see cref="IsMessagingEnabled"/>.
        /// When no messaging choice is given, the stored setting is kept only if the number
        /// itself did not change. A different number has no recorded SMS consent, so messaging
        /// is turned off for it.
        /// </summary>
        /// <param name="countryCode">The new country code. Formatting characters are ignored.</param>
        /// <param name="number">The new number. Formatting characters are ignored.</param>
        /// <param name="isMessagingEnabled">The messaging setting the person chose, or <c>null</c> if they made no choice.</param>
        internal void SetNumberAndMessagingEnabled( string countryCode, string number, bool? isMessagingEnabled )
        {
            var newCountryCode = CleanNumber( countryCode );
            var newNumber = CleanNumber( number );
            var isSameNumber = newNumber == CleanNumber( Number )
                && IsSameCountryCode( newCountryCode, CleanNumber( CountryCode ) );

            CountryCode = newCountryCode;
            Number = newNumber;

            if ( isMessagingEnabled.HasValue )
            {
                IsMessagingEnabled = isMessagingEnabled.Value;
            }
            else if ( !isSameNumber )
            {
                IsMessagingEnabled = false;
            }
        }

        /// <summary>
        /// Determines whether two cleaned country codes are the same. An empty
        /// country code is saved as the default country code, so it matches the default.
        /// </summary>
        /// <param name="firstCountryCode">The first country code, digits only.</param>
        /// <param name="secondCountryCode">The second country code, digits only.</param>
        /// <returns><c>true</c> if both refer to the same country code.</returns>
        private static bool IsSameCountryCode( string firstCountryCode, string secondCountryCode )
        {
            if ( firstCountryCode == secondCountryCode )
            {
                return true;
            }

            if ( firstCountryCode.IsNotNullOrWhiteSpace() && secondCountryCode.IsNotNullOrWhiteSpace() )
            {
                return false;
            }

            var defaultCountryCode = DefaultCountryCode();
            var first = firstCountryCode.IsNullOrWhiteSpace() ? defaultCountryCode : firstCountryCode;
            var second = secondCountryCode.IsNullOrWhiteSpace() ? defaultCountryCode : secondCountryCode;

            return first == second;
        }

        #endregion
    }
}