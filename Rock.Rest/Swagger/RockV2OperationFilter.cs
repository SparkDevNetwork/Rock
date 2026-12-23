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
using System.Linq;
using System.Net;
using System.Web.Http.Description;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

using Rock.Rest.Utility;

using Swashbuckle.Swagger;

namespace Rock.Rest.Swagger
{
    /// <summary>
    /// Updates operation data for the V2 endpoints.
    /// </summary>
    internal class RockV2OperationFilter : IOperationFilter
    {
        /// <summary>
        /// Applies the specified operation.
        /// </summary>
        /// <param name="operation">The operation.</param>
        /// <param name="schemaRegistry">The schema registry.</param>
        /// <param name="apiDescription">The API description.</param>
        public void Apply( Operation operation, SchemaRegistry schemaRegistry, ApiDescription apiDescription )
        {
            // Limit swagger docs to only json since we don't officially support
            // XML anyway.
            operation.consumes = operation.consumes?.Where( a => a == "application/json" ).ToList();
            operation.produces = operation.produces?.Where( a => a == "application/json" ).ToList();
            operation.operationId = apiDescription.ID.Replace( '/', '_' ).RemoveSpecialCharacters();

            DescribeIncludedRelatedRecords( operation, schemaRegistry, apiDescription );

            var responseAttributes = apiDescription.ActionDescriptor
                .GetCustomAttributes<ProducesResponseAttribute>()
                .OrderBy( a => a.StatusCode );

            foreach ( var attr in responseAttributes )
            {
                var statusCode = attr.StatusCode.ToString();

                operation.responses[statusCode] = new Response
                {
                    description = attr.Description ?? GetDefaultDescription( statusCode ),
                    schema = attr.Type != null ? schemaRegistry.GetOrRegister( attr.Type ) : null
                };
            }

            // If the operation has both a 200-OK and another 2xx response code
            // and the 200-OK looks like the default empty response type, then
            // remove the 200-OK.
            if ( operation.responses.ContainsKey( "201" ) || operation.responses.ContainsKey( "204" ) )
            {
                if ( operation.responses.ContainsKey( "200" ) && operation.responses["200"].schema.type == "object" )
                {
                    operation.responses.Remove( "200" );
                }
            }
        }

        /// <summary>
        /// Gives a request body that accepts related records its own schema that
        /// includes them. The schema of the model itself is left alone because
        /// it also describes responses and other endpoints that do not accept them.
        /// </summary>
        /// <param name="operation">The operation.</param>
        /// <param name="schemaRegistry">The schema registry.</param>
        /// <param name="apiDescription">The API description.</param>
        private static void DescribeIncludedRelatedRecords( Operation operation, SchemaRegistry schemaRegistry, ApiDescription apiDescription )
        {
            foreach ( var parameterDescription in apiDescription.ParameterDescriptions )
            {
                var includeRelatedRecords = parameterDescription.ParameterDescriptor
                    ?.GetCustomAttributes<IncludeRelatedRecordsAttribute>()
                    .FirstOrDefault();
                var bodyParameter = operation.parameters?.FirstOrDefault( p => p.@in == "body" && p.name == parameterDescription.Name );

                if ( includeRelatedRecords == null || bodyParameter == null )
                {
                    continue;
                }

                var bodyType = parameterDescription.ParameterDescriptor.ParameterType;

                // Use the contracts that read the body, so that the names and
                // required properties always match what the endpoint accepts.
                var resolver = ApiPickerJsonMediaTypeFormatter.CreateV2Formatter( bodyType, includeRelatedRecords ).SerializerSettings.ContractResolver;
                var bodyContract = ( JsonObjectContract ) resolver.ResolveContract( bodyType );

                schemaRegistry.GetOrRegister( bodyType );

                var bodySchema = CopySchema( schemaRegistry.Definitions[bodyType.FullName] );
                var bodySchemaId = $"{bodyType.FullName}With{string.Join( "And", includeRelatedRecords.PropertyNames )}";

                foreach ( var property in bodyContract.Properties.Where( p => includeRelatedRecords.PropertyNames.Contains( p.UnderlyingName ) ) )
                {
                    var recordType = property.PropertyType.GetGenericArguments()[0];
                    var recordContract = ( JsonObjectContract ) resolver.ResolveContract( recordType );

                    schemaRegistry.GetOrRegister( recordType );

                    var recordSchema = CopySchema( schemaRegistry.Definitions[recordType.FullName] );
                    var recordSchemaId = $"{bodyType.FullName}{recordType.Name}";

                    recordSchema.required = recordSchema.required
                        ?.Where( name => recordContract.Properties.GetClosestMatchProperty( name )?.Required != Required.Default )
                        .ToList();

                    // An empty list is not valid in an OpenAPI 2.0 document.
                    if ( recordSchema.required?.Any() != true )
                    {
                        recordSchema.required = null;
                    }

                    schemaRegistry.Definitions[recordSchemaId] = recordSchema;

                    bodySchema.properties[property.PropertyName] = new Schema
                    {
                        type = "array",
                        items = new Schema { @ref = $"#/definitions/{recordSchemaId}" }
                    };

                    if ( bodySchema.example is JObject bodyExample && recordSchema.example is JObject recordExample )
                    {
                        bodyExample[property.PropertyName] = new JArray( recordExample.DeepClone() );
                    }
                }

                schemaRegistry.Definitions[bodySchemaId] = bodySchema;
                bodyParameter.schema = new Schema { @ref = $"#/definitions/{bodySchemaId}" };
            }
        }

        /// <summary>
        /// Copies the parts of a model schema so that the copy can be changed
        /// without changing the original.
        /// </summary>
        /// <param name="schema">The model schema to copy.</param>
        /// <returns>The copy.</returns>
        private static Schema CopySchema( Schema schema )
        {
            return new Schema
            {
                type = schema.type,
                description = schema.description,
                properties = new Dictionary<string, Schema>( schema.properties ),
                required = schema.required?.ToList(),
                example = ( schema.example as JToken )?.DeepClone() ?? schema.example,
                vendorExtensions = schema.vendorExtensions
            };
        }

        private static string GetDefaultDescription( string statusCode )
        {
            if ( Enum.TryParse<HttpStatusCode>( statusCode, true, out var enumValue ) )
            {
                return enumValue.ToString();
            }

            return null;
        }
    }
}
