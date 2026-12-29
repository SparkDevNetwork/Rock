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

using System.Linq;
using System.Text.RegularExpressions;

using Rock.Web.Cache;

namespace Rock.Model
{
    /// <summary>
    /// Data access/service class for <see cref="Rock.Model.PhoneNumber"/> entities.
    /// </summary>
    public partial class PhoneNumberService 
    {
        /// <summary>
        /// Returns an enumerable collection of <see cref="Rock.Model.PhoneNumber">Phone Numbers</see> that belong to a <see cref="Rock.Model.Person"/>.
        /// </summary>
        /// <param name="personId">A <see cref="System.Int32"/> representing the PersonId of the <see cref="Rock.Model.Person"/> to retrieve phone numbers for.</param>
        /// <returns>An enumerable collection of <see cref="Rock.Model.PhoneNumber">PhoneNumbers</see> that belong to the specified <see cref="Rock.Model.Person"/>.</returns>
        public IQueryable<PhoneNumber> GetByPersonId( int personId )
        {
            return Queryable().Where( t => t.PersonId == personId );
        }

        /// <summary>
        /// Returns a list of phone numbers that match the given search term.
        /// </summary>
        /// <param name="searchterm">A partial phone number search string (everything but digits will be removed before attempting the search).</param>
        /// <returns>A queryable list of <see cref="System.String"/> phone numbers (as strings)</returns>
        public IQueryable<string> GetNumbersBySearchterm( string searchterm )
        {
            return GetBySearchterm( searchterm ).OrderBy( n => n.Number ).
                Select( n => n.Number ).Distinct();
        }

        /// <summary>
        /// Returns a list of PersonIds <see cref="System.Int32"/> of people who have a phone number that match the given search term.
        /// </summary>
        /// <param name="searchterm">A partial phone number search string (everything but digits will be removed before attempting the search).</param>
        /// <returns>A queryable list of <see cref="System.Int32"/> PersonIds</returns>
        public IQueryable<int> GetPersonIdsByNumber( string searchterm )
        {
            return GetBySearchterm( searchterm ).Select( n => n.PersonId ).Distinct();
        }

        /// <summary>
        /// Returns the PersonIds of people who have a phone number that exactly matches the given
        /// country code and number. Unlike <see cref="GetPersonIdsByNumber(string)"/>, this never
        /// performs a partial match.
        /// </summary>
        /// <param name="countryCode">The country code the number must have. A stored phone number with no country code is treated as having the default country code.</param>
        /// <param name="number">The number (digits only, without the country code) that must match exactly.</param>
        /// <returns>A queryable list of <see cref="System.Int32"/> PersonIds.</returns>
        internal IQueryable<int> GetPersonIdsByExactNumber( string countryCode, string number )
        {
            if ( string.IsNullOrWhiteSpace( countryCode ) || string.IsNullOrWhiteSpace( number ) )
            {
                return Queryable().Where( n => n.Id == -1 ).Select( n => n.PersonId );
            }

            var isDefaultCountryCode = countryCode == PhoneNumber.DefaultCountryCode();

            return Queryable()
                .Where( n => n.Number == number )
                .Where( n => n.CountryCode == countryCode
                    || ( isDefaultCountryCode && ( n.CountryCode == null || n.CountryCode == string.Empty ) ) )
                .Select( n => n.PersonId )
                .Distinct();
        }

        /// <summary>
        /// Returns a queryable set of <see cref="Rock.Model.PhoneNumber">Phone Numbers</see> that match the given search term.
        /// </summary>
        /// <param name="searchterm">A partial phone number search string (everything but digits will be removed before attempting the search).</param>
        /// <returns>A queryable list of <see cref="Rock.Model.PhoneNumber">PhoneNumbers</see></returns>
        public IQueryable<PhoneNumber> GetBySearchterm( string searchterm )
        {
            // remove everything but numbers
            Regex rgx = new Regex( @"[^\d]" );
            searchterm = rgx.Replace( searchterm, "" );

            // if no digits exist return empty (otherwise we'll get all records)
            if ( searchterm.Length > 0 )
            {
                return Queryable().
                    Where( n => n.Number.Contains( searchterm ) );
            }
            else
            {
                return Queryable().Where( n => n.Id == -1);
            }
        }

        /// <summary>
        /// Gets a PhoneNumber object for the supplied person ID and DefinedValue GUID
        /// </summary>
        /// <param name="personId">The person identifier.</param>
        /// <param name="definedValueGuid">The type value unique identifier.</param>
        /// <returns></returns>
        public PhoneNumber GetNumberByPersonIdAndType( int personId, string definedValueGuid)
        {
            int mobilePhoneTypeId = DefinedValueCache.Get( definedValueGuid ).Id;
            return Queryable().Where( p => p.PersonId == personId && p.NumberTypeValueId == mobilePhoneTypeId ).FirstOrDefault();
        }

        /// <summary>
        /// Returns the PersonIds of people who have a phone number whose digits
        /// equal the given digits, either as the number alone or as the
        /// country code followed by the number. A number stored with the
        /// default country code at its start also matches the digits without it.
        /// </summary>
        /// <param name="phoneNumber">The phone number. Everything but digits is removed before matching.</param>
        /// <returns>A queryable list of <see cref="System.Int32"/> PersonIds.</returns>
        internal IQueryable<int> GetPersonIdsByExactDigits( string phoneNumber )
        {
            var cleaned = PhoneNumber.CleanNumber( phoneNumber );

            if ( cleaned.IsNullOrWhiteSpace() )
            {
                return Queryable().Where( n => n.Id == -1 ).Select( n => n.PersonId );
            }

            // Also match a number stored with the default country code at the
            // start of Number, as long as the record uses the default country code.
            var defaultCountryCode = PhoneNumber.DefaultCountryCode();
            var numberWithDefaultCountryCode = defaultCountryCode + cleaned;

            return Queryable()
                .Where( n => n.Number == cleaned
                    || ( n.CountryCode + n.Number ) == cleaned
                    || ( n.Number == numberWithDefaultCountryCode && ( n.CountryCode == defaultCountryCode || n.CountryCode == null || n.CountryCode == "" ) ) )
                .Select( n => n.PersonId )
                .Distinct();
        }
    }
}
