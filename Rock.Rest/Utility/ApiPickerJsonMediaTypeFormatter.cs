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
using System.Net.Http;
using System.Net.Http.Formatting;
using System.Net.Http.Headers;

using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Rock.Rest.Utility
{
    /// <summary>
    /// Picks the correct <see cref="JsonMediaTypeFormatter"/> depending on
    /// which version of the API is being requested.
    /// </summary>
    /// <seealso cref="System.Net.Http.Formatting.JsonMediaTypeFormatter" />
    public class ApiPickerJsonMediaTypeFormatter : JsonMediaTypeFormatter
    {
        /// <summary>
        /// Gets the formatter that should be used for v1 endpoints.
        /// </summary>
        /// <value>
        /// The API v2 formatter.
        /// </value>
        internal JsonMediaTypeFormatter ApiV1Formatter { get; }

        /// <summary>
        /// Gets the formatter that should be used for /api/v2 endpoints.
        /// </summary>
        /// <value>
        /// The API v2 formatter.
        /// </value>
        internal JsonMediaTypeFormatter ApiV2Formatter { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ApiPickerJsonMediaTypeFormatter"/> class.
        /// </summary>
        public ApiPickerJsonMediaTypeFormatter()
        {
            // Configure the v1 formatter.
            ApiV1Formatter = new Rock.Utility.RockJsonMediaTypeFormatter();

            // Change DateTimeZoneHandling to Unspecified instead of the default of RoundTripKind since Rock doesn't store dates in a timezone aware format
            // So, since Rock doesn't do TimeZones, we don't want Transmission of DateTimes to specify TimeZone either.
            ApiV1Formatter.SerializerSettings.DateTimeZoneHandling = DateTimeZoneHandling.Unspecified;

            // Configure the v2 formatter.
            ApiV2Formatter = CreateV2Formatter();
        }

        /// <inheritdoc/>
        public override MediaTypeFormatter GetPerRequestFormatterInstance( Type type, HttpRequestMessage request, MediaTypeHeaderValue mediaType )
        {
            if ( request.RequestUri.AbsolutePath.StartsWith( "/api/v2/", StringComparison.OrdinalIgnoreCase ) )
            {
                return ApiV2Formatter.GetPerRequestFormatterInstance( type, request, mediaType );
            }
            else
            {
                return ApiV1Formatter.GetPerRequestFormatterInstance( type, request, mediaType );
            }
        }

        /// <summary>
        /// Creates a new formatter that can be used to format v2 API responses.
        /// </summary>
        /// <returns>A new instance of <see cref="JsonMediaTypeFormatter"/>.</returns>
        internal static JsonMediaTypeFormatter CreateV2Formatter()
        {
            return CreateV2Formatter( new ExcludeNavigationPropertiesContractResolver() );
        }

        /// <summary>
        /// Creates a new formatter that can be used to read v2 API request
        /// bodies that may contain some related records.
        /// </summary>
        /// <param name="bodyType">The type of the request body.</param>
        /// <param name="includeRelatedRecords">The attribute that names the related records to accept.</param>
        /// <returns>A new instance of <see cref="JsonMediaTypeFormatter"/>.</returns>
        internal static JsonMediaTypeFormatter CreateV2Formatter( Type bodyType, IncludeRelatedRecordsAttribute includeRelatedRecords )
        {
            return CreateV2Formatter( new ExcludeNavigationPropertiesContractResolver( bodyType, includeRelatedRecords.PropertyNames ) );
        }

        /// <summary>
        /// Creates a new v2 formatter instance with the specified resolver.
        /// </summary>
        /// <param name="resolver">The contract resolver.</param>
        /// <returns>A new instance of <see cref="JsonMediaTypeFormatter"/>.</returns>
        private static JsonMediaTypeFormatter CreateV2Formatter( DefaultContractResolver resolver )
        {
            var formatter = new JsonMediaTypeFormatter();

            resolver.NamingStrategy = new CamelCaseNamingStrategy
            {
                // Do not process dictionaries, this messes up attribute keys
                // and generally with a dictionary they are specifying a specific
                // key that it should be anyway.
                ProcessDictionaryKeys = false,
                OverrideSpecifiedNames = true
            };

            formatter.SerializerSettings.ContractResolver = resolver;

            formatter.SerializerSettings.Converters.Add( new RockOrganizationDateTimeJsonConverter() );

            return formatter;
        }
    }
}
