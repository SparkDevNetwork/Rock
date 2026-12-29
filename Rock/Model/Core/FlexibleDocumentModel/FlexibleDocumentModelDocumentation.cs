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
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Attribute;
using Rock.Web.Cache;

namespace Rock.Model
{
    /*
        9/18/2026 - CLAUDE

        The Documentation column on FlexibleDocumentModel is the contract that
        agents, endpoints, and components build from. It shipped as free-form
        text, and the first agent-written model came back as one paragraph that
        nothing could render as a properties table or an indexed-column grid.
        This class is the structured shape that column now holds, stored as
        camelCase JSON in the same nvarchar(max) column with no schema change.
        The column carries no database constraint, so the skill that writes it
        is the enforcement point and Parse returns null for the prose models
        written before this shape existed.

        Reason: One renderable, validated contract instead of a paragraph.
    */

    /// <summary>
    /// The structured contract stored in <see cref="FlexibleDocumentModel.Documentation"/>:
    /// the JSON properties documents carry, what each indexed column holds, the
    /// links documents make, who owns them, and an example payload. Every field
    /// exists to be rendered by a model reference view or followed by an agent.
    /// </summary>
    [RockInternal( "20.0" )]
    public class FlexibleDocumentModelDocumentation
    {
        #region Constants

        /// <summary>
        /// The key in a document's <see cref="FlexibleDocument.ContentJson"/>
        /// object that records the <see cref="Version"/> of the model
        /// documentation the document was written under. A document without it
        /// is read as version 1. The leading underscore keeps it out of reach of
        /// <see cref="PropertyNamePattern"/>, so no model can declare a property
        /// with this name.
        /// </summary>
        internal const string ModelVersionContentKey = "_modelVersion";

        /// <summary>
        /// The names of the indexed filter columns on <see cref="FlexibleDocument"/>,
        /// which are the only valid keys of <see cref="IndexedColumns"/>.
        /// </summary>
        public static readonly IReadOnlyList<string> IndexedColumnNames = new[]
        {
            nameof( FlexibleDocument.IndexedText1 ),
            nameof( FlexibleDocument.IndexedText2 ),
            nameof( FlexibleDocument.IndexedInteger1 ),
            nameof( FlexibleDocument.IndexedDecimal1 ),
            nameof( FlexibleDocument.IndexedDate1 )
        };

        /// <summary>
        /// The value types a property may declare. Each may carry an <c>[]</c>
        /// suffix to mean an array of that type.
        /// </summary>
        public static readonly IReadOnlyList<string> PropertyTypes = new[]
        {
            "string",
            "integer",
            "decimal",
            "boolean",
            "date",
            "datetime",
            "object"
        };

        /// <summary>
        /// The shape a property name must take. A name must start with a
        /// letter, which reserves underscore-prefixed keys such as
        /// <see cref="ModelVersionContentKey"/> for the store itself.
        /// </summary>
        private static readonly Regex PropertyNamePattern = new Regex( @"^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled );

        /// <summary>
        /// The shape a link purpose key must take.
        /// </summary>
        private static readonly Regex PurposeKeyPattern = new Regex( @"^[A-Z0-9][A-Z0-9-]*$", RegexOptions.Compiled );

        /// <summary>
        /// Phrases that would promise row-level privacy the store does not
        /// provide. Ownership text containing one is rejected.
        /// </summary>
        private static readonly string[] PrivacyClaims = { "private", "only the owner" };

        /// <summary>
        /// Deserialization settings that keep date-like strings in the example
        /// payload as strings, so a <c>date</c> property is checked against the
        /// text the agent wrote rather than a parsed value.
        /// </summary>
        private static readonly JsonSerializerSettings ParseSettings = new JsonSerializerSettings
        {
            DateParseHandling = DateParseHandling.None,
            FloatParseHandling = FloatParseHandling.Decimal
        };

        #endregion Constants

        #region Properties

        /// <summary>
        /// Gets or sets the contract revision, starting at 1. Incremented when
        /// <see cref="Properties"/> or <see cref="IndexedColumns"/> change
        /// meaning so a consumer can tell which revision it was built against.
        /// Nothing rewrites documents when it changes.
        /// </summary>
        public int Version { get; set; } = 1;

        /// <summary>
        /// Gets or sets the properties of the JSON payload. Required and
        /// non-empty; a renderer lists them in this order.
        /// </summary>
        public List<FlexibleDocumentPropertyDefinition> Properties { get; set; } = new List<FlexibleDocumentPropertyDefinition>();

        /// <summary>
        /// Gets or sets what each indexed column holds, keyed by the column
        /// name in <see cref="IndexedColumnNames"/>. A column with no entry is
        /// unused and a renderer shows it that way.
        /// </summary>
        public Dictionary<string, FlexibleDocumentIndexedColumnDefinition> IndexedColumns { get; set; } = new Dictionary<string, FlexibleDocumentIndexedColumnDefinition>();

        /// <summary>
        /// Gets or sets the links documents of this model make to other
        /// entities, by purpose key. A model whose documents belong to another
        /// entity declares its primary link here.
        /// </summary>
        public List<FlexibleDocumentLinkDefinition> Links { get; set; } = new List<FlexibleDocumentLinkDefinition>();

        /// <summary>
        /// Gets or sets what <see cref="FlexibleDocument.OwnerPersonAliasId"/>
        /// means for this model, or that it is unused. Required. It may not
        /// claim that ownership confers access, because it does not.
        /// </summary>
        public string Ownership { get; set; }

        /// <summary>
        /// Gets or sets a payload that satisfies <see cref="Properties"/>: a JSON
        /// object, because every document payload is one. Required. A renderer
        /// shows it verbatim as the example.
        /// </summary>
        public JToken ExamplePayload { get; set; }

        /// <summary>
        /// Gets or sets anything else a consumer needs that the fields above do
        /// not carry, such as the access rules or write behavior of endpoints.
        /// </summary>
        public string Notes { get; set; }

        #endregion Properties

        #region Methods

        /// <summary>
        /// Parses the text of a <see cref="FlexibleDocumentModel.Documentation"/>
        /// column into the structured contract.
        /// </summary>
        /// <param name="documentation">The column text.</param>
        /// <returns>
        /// The contract, or <c>null</c> when the text is empty, is not a JSON
        /// object, or does not deserialize. A <c>null</c> means the caller should
        /// treat the column as plain text.
        /// </returns>
        public static FlexibleDocumentModelDocumentation Parse( string documentation )
        {
            if ( documentation.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var trimmed = documentation.Trim();

            // Prose documentation written before the structured contract
            // existed never starts with an object brace, so this check spares
            // the parser for the common fallback case.
            if ( !trimmed.StartsWith( "{" ) )
            {
                return null;
            }

            try
            {
                return JsonConvert.DeserializeObject<FlexibleDocumentModelDocumentation>( trimmed, ParseSettings );
            }
            catch ( JsonException )
            {
                return null;
            }
        }

        /// <summary>
        /// Records the model documentation version in a document payload by
        /// setting <see cref="ModelVersionContentKey"/> on its JSON object,
        /// replacing any value the caller supplied.
        /// </summary>
        /// <param name="contentJson">The document payload, already validated as one JSON object.</param>
        /// <param name="modelVersion">The current <see cref="Version"/> of the document's model.</param>
        /// <returns>
        /// The payload with the version recorded, without extra whitespace.
        /// Empty text, or anything that is not a JSON object, is returned
        /// unchanged; entity validation refuses a non-object payload anyway.
        /// </returns>
        internal static string SetContentModelVersion( string contentJson, int modelVersion )
        {
            if ( contentJson.IsNullOrWhiteSpace() )
            {
                return contentJson;
            }

            JToken token;

            using ( var stringReader = new System.IO.StringReader( contentJson ) )
            using ( var reader = new JsonTextReader( stringReader ) )
            {
                // Keep date-like strings and decimal scale exactly as written.
                reader.DateParseHandling = DateParseHandling.None;
                reader.FloatParseHandling = FloatParseHandling.Decimal;
                token = JToken.ReadFrom( reader );
            }

            if ( !( token is JObject payload ) )
            {
                return contentJson;
            }

            payload[ModelVersionContentKey] = modelVersion;

            return payload.ToString( Formatting.None );
        }

        /// <summary>
        /// Serializes the contract to the text stored in
        /// <see cref="FlexibleDocumentModel.Documentation"/>: indented camelCase
        /// JSON with the indexed column names preserved, so the row stays
        /// readable to a person opening it.
        /// </summary>
        /// <returns>The JSON to store.</returns>
        public string ToDocumentationText()
        {
            return this.ToCamelCaseJson( true, false );
        }

        /// <summary>
        /// Checks the contract against the rules a renderer and an agent depend
        /// on, returning every violation rather than stopping at the first so a
        /// caller can correct them in one pass.
        /// </summary>
        /// <returns>The violations, each naming the offending property, column, or link. Empty when the contract is valid.</returns>
        public List<string> Validate()
        {
            var errors = new List<string>();

            if ( Version < 1 )
            {
                errors.Add( "version must be a positive integer, starting at 1." );
            }

            ValidateProperties( errors );
            ValidateIndexedColumns( errors );
            ValidateLinks( errors );
            ValidateOwnership( errors );
            ValidateExamplePayload( errors );

            return errors;
        }

        /// <summary>
        /// Checks the property list: present, well-named, unique, typed from the
        /// closed set, described, and with allowed values only on string types.
        /// </summary>
        /// <param name="errors">The list to add violations to.</param>
        private void ValidateProperties( List<string> errors )
        {
            if ( Properties == null || Properties.Count == 0 )
            {
                errors.Add( "properties is required and must list at least one payload property." );
                return;
            }

            var seenNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

            for ( var index = 0; index < Properties.Count; index++ )
            {
                var property = Properties[index];
                var label = property?.Name.IsNotNullOrWhiteSpace() == true ? $"property '{property.Name}'" : $"property at position {index + 1}";

                if ( property == null )
                {
                    errors.Add( $"{label} is empty." );
                    continue;
                }

                if ( property.Name.IsNullOrWhiteSpace() || !PropertyNamePattern.IsMatch( property.Name ) )
                {
                    errors.Add( $"{label} must have a name that is a letter followed by letters, digits, or underscores." );
                }
                else if ( !seenNames.Add( property.Name ) )
                {
                    errors.Add( $"{label} is declared more than once; property names must be unique." );
                }

                if ( !TryParseType( property.Type, out var baseType, out _ ) )
                {
                    errors.Add( $"{label} has type '{property.Type}', which is not one of {string.Join( ", ", PropertyTypes )}, each optionally followed by []." );
                }
                else if ( property.AllowedValues != null && baseType != "string" )
                {
                    errors.Add( $"{label} declares allowedValues, which are only valid for string and string[] properties." );
                }
                else if ( property.AllowedValues != null )
                {
                    if ( property.AllowedValues.Count == 0 || property.AllowedValues.Any( v => v.IsNullOrWhiteSpace() ) )
                    {
                        errors.Add( $"{label} has allowedValues that are empty or contain a blank value." );
                    }
                    else if ( property.AllowedValues.Distinct( StringComparer.Ordinal ).Count() != property.AllowedValues.Count )
                    {
                        errors.Add( $"{label} repeats a value in allowedValues." );
                    }
                }

                if ( property.Description.IsNullOrWhiteSpace() )
                {
                    errors.Add( $"{label} needs a one-line description." );
                }
            }
        }

        /// <summary>
        /// Checks the indexed columns: real column names only, each with a
        /// meaning, and each named property declared in the property list.
        /// </summary>
        /// <param name="errors">The list to add violations to.</param>
        private void ValidateIndexedColumns( List<string> errors )
        {
            if ( IndexedColumns == null )
            {
                return;
            }

            var propertyNames = new HashSet<string>( ( Properties ?? new List<FlexibleDocumentPropertyDefinition>() )
                .Where( p => p?.Name != null )
                .Select( p => p.Name ), StringComparer.Ordinal );

            foreach ( var pair in IndexedColumns )
            {
                if ( !IndexedColumnNames.Contains( pair.Key, StringComparer.Ordinal ) )
                {
                    errors.Add( $"indexedColumns key '{pair.Key}' is not one of {string.Join( ", ", IndexedColumnNames )}." );
                    continue;
                }

                if ( pair.Value == null || pair.Value.Meaning.IsNullOrWhiteSpace() )
                {
                    errors.Add( $"indexedColumns.{pair.Key} needs a meaning." );
                }

                if ( pair.Value?.Property.IsNotNullOrWhiteSpace() == true && !propertyNames.Contains( pair.Value.Property ) )
                {
                    errors.Add( $"indexedColumns.{pair.Key} names property '{pair.Value.Property}', which is not in properties." );
                }
            }
        }

        /// <summary>
        /// Checks the links: well-formed unique purpose keys, registered target
        /// entity types, and a description each.
        /// </summary>
        /// <param name="errors">The list to add violations to.</param>
        private void ValidateLinks( List<string> errors )
        {
            if ( Links == null )
            {
                return;
            }

            var seenKeys = new HashSet<string>( StringComparer.Ordinal );

            for ( var index = 0; index < Links.Count; index++ )
            {
                var link = Links[index];
                var label = link?.PurposeKey.IsNotNullOrWhiteSpace() == true ? $"link '{link.PurposeKey}'" : $"link at position {index + 1}";

                if ( link == null )
                {
                    errors.Add( $"{label} is empty." );
                    continue;
                }

                if ( link.PurposeKey.IsNullOrWhiteSpace() || !PurposeKeyPattern.IsMatch( link.PurposeKey ) )
                {
                    errors.Add( $"{label} must have a purposeKey of uppercase letters, digits, and hyphens, such as FLEXIBLE-DOCUMENT-PRIMARY." );
                }
                else if ( !seenKeys.Add( link.PurposeKey ) )
                {
                    errors.Add( $"{label} is declared more than once; purpose keys must be unique." );
                }

                if ( link.TargetEntityType.IsNullOrWhiteSpace() || EntityTypeCache.Get( link.TargetEntityType, false ) == null )
                {
                    errors.Add( $"{label} has targetEntityType '{link.TargetEntityType}', which is not a registered entity type; use the full name such as Rock.Model.Person." );
                }

                if ( link.Description.IsNullOrWhiteSpace() )
                {
                    errors.Add( $"{label} needs a one-line description." );
                }
            }
        }

        /// <summary>
        /// Checks the ownership statement: present and free of privacy claims
        /// the store cannot honor.
        /// </summary>
        /// <param name="errors">The list to add violations to.</param>
        private void ValidateOwnership( List<string> errors )
        {
            if ( Ownership.IsNullOrWhiteSpace() )
            {
                errors.Add( "ownership is required: state what OwnerPersonAliasId means for this model, or that it is unused." );
                return;
            }

            var claim = PrivacyClaims.FirstOrDefault( c => Ownership.IndexOf( c, StringComparison.OrdinalIgnoreCase ) >= 0 );

            if ( claim != null )
            {
                errors.Add( $"ownership says '{claim}', but an owner never confers access; documents are secured only by the model. Describe the owner without promising privacy." );
            }
        }

        /// <summary>
        /// Checks the example payload: present, a JSON object, and satisfying
        /// every declared property.
        /// </summary>
        /// <param name="errors">The list to add violations to.</param>
        private void ValidateExamplePayload( List<string> errors )
        {
            if ( ExamplePayload == null || ExamplePayload.Type == JTokenType.Null )
            {
                errors.Add( "examplePayload is required: a JSON object that satisfies properties." );
                return;
            }

            // A document's ContentJson must be an object, so its example must be too.
            if ( !( ExamplePayload is JObject exampleObject ) )
            {
                errors.Add( $"examplePayload must be a JSON object, not {( ExamplePayload.Type == JTokenType.Array ? "an array" : $"a {ExamplePayload.Type} value" )}." );
                return;
            }

            if ( Properties == null || Properties.Count == 0 )
            {
                // The properties error already explains the problem; there is
                // nothing to check the example against.
                return;
            }

            ValidatePayloadObject( exampleObject, "examplePayload", errors );
        }

        /// <summary>
        /// Checks one payload object against the property list: required
        /// properties present, no undeclared properties, and each value of the
        /// declared type.
        /// </summary>
        /// <param name="payload">The object to check.</param>
        /// <param name="path">The label of the object in error messages.</param>
        /// <param name="errors">The list to add violations to.</param>
        private void ValidatePayloadObject( JObject payload, string path, List<string> errors )
        {
            var declared = Properties
                .Where( p => p?.Name != null )
                .GroupBy( p => p.Name, StringComparer.Ordinal )
                .ToDictionary( g => g.Key, g => g.First(), StringComparer.Ordinal );

            foreach ( var property in declared.Values )
            {
                var value = payload[property.Name];

                if ( value == null || value.Type == JTokenType.Null )
                {
                    if ( property.IsRequired )
                    {
                        errors.Add( $"{path} is missing the required property '{property.Name}'." );
                    }

                    continue;
                }

                if ( !TryParseType( property.Type, out var baseType, out var isArray ) )
                {
                    // Reported by ValidateProperties.
                    continue;
                }

                if ( !IsValueOfType( value, baseType, isArray, property.AllowedValues ) )
                {
                    errors.Add( $"{path}.{property.Name} is not a {property.Type}{( property.AllowedValues != null ? $" from {string.Join( ", ", property.AllowedValues )}" : string.Empty )}." );
                }
            }

            // The model version stamp is written by the store, not declared by
            // the model, so an example that shows it is still valid.
            foreach ( var extra in payload.Properties().Where( p => !declared.ContainsKey( p.Name ) && p.Name != ModelVersionContentKey ) )
            {
                errors.Add( $"{path}.{extra.Name} is not declared in properties." );
            }
        }

        /// <summary>
        /// Splits a declared type into its base type and array flag.
        /// </summary>
        /// <param name="type">The declared type, such as <c>string[]</c>.</param>
        /// <param name="baseType">The base type name when valid.</param>
        /// <param name="isArray">Whether the type is an array of the base type.</param>
        /// <returns><c>true</c> when the base type is one of <see cref="PropertyTypes"/>.</returns>
        private static bool TryParseType( string type, out string baseType, out bool isArray )
        {
            baseType = null;
            isArray = false;

            if ( type.IsNullOrWhiteSpace() )
            {
                return false;
            }

            var candidate = type.Trim();

            if ( candidate.EndsWith( "[]", StringComparison.Ordinal ) )
            {
                isArray = true;
                candidate = candidate.Substring( 0, candidate.Length - 2 );
            }

            if ( !PropertyTypes.Contains( candidate, StringComparer.Ordinal ) )
            {
                return false;
            }

            baseType = candidate;
            return true;
        }

        /// <summary>
        /// Determines whether a JSON value matches a declared type.
        /// </summary>
        /// <param name="value">The value from the example payload.</param>
        /// <param name="baseType">The base type name.</param>
        /// <param name="isArray">Whether an array of the base type is expected.</param>
        /// <param name="allowedValues">The closed value set for string types, or <c>null</c>.</param>
        /// <returns><c>true</c> when the value is of the type.</returns>
        private static bool IsValueOfType( JToken value, string baseType, bool isArray, List<string> allowedValues )
        {
            if ( isArray )
            {
                return value is JArray array && array.All( item => IsValueOfType( item, baseType, false, allowedValues ) );
            }

            switch ( baseType )
            {
                case "string":
                    return value.Type == JTokenType.String
                        && ( allowedValues == null || allowedValues.Contains( value.Value<string>(), StringComparer.Ordinal ) );

                case "integer":
                    return value.Type == JTokenType.Integer;

                case "decimal":
                    return value.Type == JTokenType.Integer || value.Type == JTokenType.Float;

                case "boolean":
                    return value.Type == JTokenType.Boolean;

                case "date":
                case "datetime":
                    return value.Type == JTokenType.String
                        && DateTime.TryParse( value.Value<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _ );

                case "object":
                    return value.Type == JTokenType.Object;

                default:
                    return false;
            }
        }

        #endregion Methods
    }
}
