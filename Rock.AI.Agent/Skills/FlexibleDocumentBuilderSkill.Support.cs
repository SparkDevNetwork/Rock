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
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.AI.Agent.Classes.Common;
using Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.SystemGuid;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Skills;

/// <summary>
/// Support members shared by the Flexible Document Builder tools: authorization
/// helpers, result builders, JSON normalization, and link management.
/// </summary>
internal sealed partial class FlexibleDocumentBuilderSkill
{
    #region Fields

    /// <summary>
    /// The shape a model key must take: a letter followed by letters, digits,
    /// underscores, or hyphens, at most 100 characters.
    /// </summary>
    private static readonly Regex ModelKeyPattern = new Regex( @"^[A-Za-z][A-Za-z0-9_-]{0,99}$", RegexOptions.Compiled );

    /// <summary>
    /// The history key under which model results are trimmed.
    /// </summary>
    private static readonly string ModelHistoryKey = "flexible-document-model";

    /// <summary>
    /// The history key under which document results are trimmed.
    /// </summary>
    private static readonly string DocumentHistoryKey = "flexible-document";

    /// <summary>
    /// The direction label for a link where the document is the source.
    /// </summary>
    private static readonly string OutgoingLinkDirection = "Outgoing";

    /// <summary>
    /// The direction label for a link where the document is the target.
    /// </summary>
    private static readonly string IncomingLinkDirection = "Incoming";

    #endregion Fields

    #region Authorization

    /// <summary>
    /// Determines whether the acting person is a Rock Administrator. Model
    /// write and delete tools are administrator-only in addition to the
    /// skill's own security, because they change a contract other endpoints
    /// and components depend on.
    /// </summary>
    /// <returns><c>true</c> when the acting person is in the Rock Administrators role.</returns>
    private bool IsAdministrator()
    {
        var person = AgentRequestContext.CurrentPerson;

        if ( person == null )
        {
            return false;
        }

        return RoleCache.Get( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid() )?.IsPersonInRole( person.Guid ) == true;
    }

    /// <summary>
    /// Determines whether the acting person may perform the action on the
    /// specified model. Evaluated against the model itself, never against an
    /// unsaved document, so a person granted EDIT on the model passes even
    /// before the document exists.
    /// </summary>
    /// <param name="model">The model to check.</param>
    /// <param name="action">The authorization action.</param>
    /// <returns><c>true</c> when authorized.</returns>
    private bool IsAuthorizedOnModel( ISecured model, string action )
    {
        return model?.IsAuthorized( action, AgentRequestContext.CurrentPerson ) == true;
    }

    #endregion Authorization

    #region Result Builders

    /// <summary>
    /// Counts the documents of each specified model, active and inactive.
    /// </summary>
    /// <param name="rockContext">The context to count in.</param>
    /// <param name="modelIds">The model identifiers to count for.</param>
    /// <returns>A dictionary of model id to document count; models with no documents are absent.</returns>
    private static Dictionary<int, int> GetDocumentCounts( RockContext rockContext, ICollection<int> modelIds )
    {
        if ( !modelIds.Any() )
        {
            return new Dictionary<int, int>();
        }

        return new FlexibleDocumentService( rockContext )
            .Queryable()
            .Where( d => modelIds.Contains( d.FlexibleDocumentModelId ) )
            .GroupBy( d => d.FlexibleDocumentModelId )
            .Select( g => new { ModelId = g.Key, Count = g.Count() } )
            .ToDictionary( g => g.ModelId, g => g.Count );
    }

    /// <summary>
    /// Builds the summary result for a model.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="documentCount">The number of documents of the model.</param>
    /// <returns>The summary result.</returns>
    private static FlexibleDocumentModelSummaryResult CreateModelSummaryResult( FlexibleDocumentModel model, int documentCount )
    {
        return new FlexibleDocumentModelSummaryResult
        {
            Id = model.Id,
            Guid = model.Guid,
            Key = model.Key,
            Name = model.Name,
            Description = model.Description,
            IsActive = model.IsActive,
            IsSystem = model.IsSystem,
            DocumentCount = documentCount,
            CreatedDateTime = model.CreatedDateTime,
            ModifiedDateTime = model.ModifiedDateTime,
            EntityTypeIdKey = EntityTypeCache.Get<FlexibleDocumentModel>().IdKey
        };
    }

    /// <summary>
    /// Builds the detail result for a model, including its documentation and
    /// who may read and edit its documents.
    /// </summary>
    /// <param name="rockContext">The context to read rules and counts from.</param>
    /// <param name="model">The model.</param>
    /// <returns>The detail result.</returns>
    private static FlexibleDocumentModelDetailResult CreateModelDetailResult( RockContext rockContext, FlexibleDocumentModel model )
    {
        var documentCount = GetDocumentCounts( rockContext, new[] { model.Id } ).GetValueOrDefault( model.Id, 0 );
        var documentation = GetReadableDocumentation( model );

        return new FlexibleDocumentModelDetailResult
        {
            Id = model.Id,
            Guid = model.Guid,
            Key = model.Key,
            Name = model.Name,
            Description = model.Description,
            Documentation = documentation != null ? CreateDocumentationDefinition( documentation ) : null,
            DocumentationText = documentation == null ? model.Documentation : null,
            IsActive = model.IsActive,
            IsSystem = model.IsSystem,
            DocumentCount = documentCount,
            CreatedDateTime = model.CreatedDateTime,
            ModifiedDateTime = model.ModifiedDateTime,
            EntityTypeIdKey = EntityTypeCache.Get<FlexibleDocumentModel>().IdKey
        };
    }

    /// <summary>
    /// Reads a model's structured documentation, or <c>null</c> when the
    /// column holds prose or a stored contract that fails validation, in
    /// which case the raw text is shown instead.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <returns>The valid structured contract, or <c>null</c>.</returns>
    internal static FlexibleDocumentModelDocumentation GetReadableDocumentation( FlexibleDocumentModel model )
    {
        /*
            12/16/2026 - CLAUDE

            The skill only stores contracts that pass validation, but the
            column can also be written by hand or by older code, for example
            {"properties":[null]}. Rendering such a contract as structured
            documentation can throw or misstate it, so it is returned as its
            raw text, the same way prose documentation is.

            Reason: A malformed stored contract must not break model reads.
        */
        var documentation = model.GetDocumentation();

        if ( documentation == null || documentation.Validate().Any() )
        {
            return null;
        }

        return documentation;
    }

    /// <summary>
    /// Builds the compact history reference for a model.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <returns>The reference result.</returns>
    private static FlexibleDocumentModelReferenceResult CreateModelReferenceResult( FlexibleDocumentModel model )
    {
        return new FlexibleDocumentModelReferenceResult
        {
            Id = model.Id,
            Guid = model.Guid,
            Key = model.Key,
            Name = model.Name
        };
    }

    /// <summary>
    /// Copies the summary fields of a document onto a result.
    /// </summary>
    /// <typeparam name="TResult">The result type being populated.</typeparam>
    /// <param name="result">The result to populate.</param>
    /// <param name="document">The document.</param>
    /// <param name="modelKey">The key of the document's model.</param>
    /// <returns>The populated result.</returns>
    private static TResult PopulateDocumentSummary<TResult>( TResult result, FlexibleDocument document, string modelKey )
        where TResult : FlexibleDocumentSummaryResult
    {
        result.Id = document.Id;
        result.Guid = document.Guid;
        result.Name = document.Name;
        result.ModelKey = modelKey;
        result.IndexedText1 = document.IndexedText1;
        result.IndexedText2 = document.IndexedText2;
        result.IndexedInteger1 = document.IndexedInteger1;
        result.IndexedDecimal1 = document.IndexedDecimal1;
        result.IndexedDate1 = document.IndexedDate1;
        result.Order = document.Order;
        result.ExpireDateTime = document.ExpireDateTime;
        result.IsActive = document.IsActive;
        result.CreatedDateTime = document.CreatedDateTime;
        result.ModifiedDateTime = document.ModifiedDateTime;

        if ( document.OwnerPersonAlias?.Person != null )
        {
            result.Owner = KeyNameResult.FromEntity( document.OwnerPersonAlias.Person );
        }

        if ( document.Category != null )
        {
            result.Category = KeyNameResult.FromEntity( document.Category );
        }

        return result;
    }

    /// <summary>
    /// Builds the summary result for a document.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="modelKey">The key of the document's model.</param>
    /// <returns>The summary result.</returns>
    private static FlexibleDocumentSummaryResult CreateDocumentSummaryResult( FlexibleDocument document, string modelKey )
    {
        return PopulateDocumentSummary( new FlexibleDocumentSummaryResult(), document, modelKey );
    }

    /// <summary>
    /// Builds the detail result for a document, including its payload and links.
    /// </summary>
    /// <param name="rockContext">The context to read links from.</param>
    /// <param name="document">The document.</param>
    /// <returns>The detail result.</returns>
    private FlexibleDocumentDetailResult CreateDocumentDetailResult( RockContext rockContext, FlexibleDocument document )
    {
        var modelKey = document.FlexibleDocumentModel?.Key
            ?? FlexibleDocumentModelCache.Get( document.FlexibleDocumentModelId )?.Key;

        var result = PopulateDocumentSummary( new FlexibleDocumentDetailResult(), document, modelKey );

        result.ContentJson = document.ContentJson;
        result.Links = GetLinks( rockContext, document.Id )
            .Where( link => IsLinkedEntityViewable( rockContext, link, document.Id ) )
            .Select( link => CreateLinkResult( link, document.Id ) )
            .ToList();

        return result;
    }

    /// <summary>
    /// Determines whether the acting person may view both the link itself
    /// and the entity at its other end, so the link can be described to them.
    /// </summary>
    /// <param name="rockContext">The context to load the linked entity in.</param>
    /// <param name="link">The RelatedEntity row.</param>
    /// <param name="documentId">The document the link was read for.</param>
    /// <returns><c>true</c> when the linked entity can be shown.</returns>
    private bool IsLinkedEntityViewable( RockContext rockContext, RelatedEntity link, int documentId )
    {
        /*
            12/16/2026 - CLAUDE

            VIEW on a document comes from its model, which says nothing about
            the entity a link points at. Describing a link names that entity's
            type and IdKey and shows the link's QualifierValue, so a link is
            left out unless the person may view the linked entity, the same
            rule TryResolveLinkTarget applies when a primary link is written.
            A link whose entity no longer exists points at nothing and is
            still shown so it can be cleaned up. The RelatedEntity row is also
            checked for VIEW, because its QualifierValue is returned and the
            row carries security of its own.

            Reason: Links must not reveal entities the person cannot view.
        */
        if ( !link.IsAuthorized( Authorization.VIEW, AgentRequestContext.CurrentPerson ) )
        {
            return false;
        }

        var documentEntityTypeId = EntityTypeCache.Get<FlexibleDocument>().Id;
        var isOutgoing = link.SourceEntityTypeId == documentEntityTypeId && link.SourceEntityId == documentId;
        var linkedEntityTypeId = isOutgoing ? link.TargetEntityTypeId : link.SourceEntityTypeId;
        var linkedEntityId = isOutgoing ? link.TargetEntityId : link.SourceEntityId;

        var linkedEntity = Rock.Reflection.GetIEntityForEntityType( linkedEntityTypeId, linkedEntityId, rockContext );

        if ( linkedEntity is ISecured securedEntity )
        {
            return securedEntity.IsAuthorized( Authorization.VIEW, AgentRequestContext.CurrentPerson );
        }

        return true;
    }

    /// <summary>
    /// Determines whether the acting person may write the given links and,
    /// when one will be added, a new RelatedEntity row. This is the same
    /// RelatedEntity EDIT check the Lava entity commands apply.
    /// </summary>
    /// <param name="links">The existing rows that will be changed or deleted.</param>
    /// <param name="isAddingLink"><c>true</c> when a new row will also be added.</param>
    /// <returns><c>true</c> when every write is authorized.</returns>
    private bool IsAuthorizedToEditLinks( IEnumerable<RelatedEntity> links, bool isAddingLink )
    {
        var person = AgentRequestContext.CurrentPerson;

        if ( isAddingLink && !new RelatedEntity().IsAuthorized( Authorization.EDIT, person ) )
        {
            return false;
        }

        return links.All( link => link.IsAuthorized( Authorization.EDIT, person ) );
    }

    /// <summary>
    /// Builds the result for one link, describing the entity at the other end.
    /// </summary>
    /// <param name="link">The RelatedEntity row.</param>
    /// <param name="documentId">The document the link was read for.</param>
    /// <returns>The link result.</returns>
    private static FlexibleDocumentLinkResult CreateLinkResult( RelatedEntity link, int documentId )
    {
        var documentEntityTypeId = EntityTypeCache.Get<FlexibleDocument>().Id;
        var isOutgoing = link.SourceEntityTypeId == documentEntityTypeId && link.SourceEntityId == documentId;
        var linkedEntityTypeId = isOutgoing ? link.TargetEntityTypeId : link.SourceEntityTypeId;
        var linkedEntityId = isOutgoing ? link.TargetEntityId : link.SourceEntityId;
        var linkedEntityType = EntityTypeCache.Get( linkedEntityTypeId );

        return new FlexibleDocumentLinkResult
        {
            Id = link.Id,
            Guid = link.Guid,
            PurposeKey = link.PurposeKey,
            Direction = isOutgoing ? OutgoingLinkDirection : IncomingLinkDirection,
            LinkedEntityTypeGuid = linkedEntityType?.Guid,
            LinkedEntityTypeName = linkedEntityType?.FriendlyName,
            LinkedEntityIdKey = linkedEntityId.AsIdKey(),
            QualifierValue = link.QualifierValue
        };
    }

    #endregion Result Builders

    #region Validation

    /// <summary>
    /// Validates a model key against the shape the tools accept.
    /// </summary>
    /// <param name="key">The proposed key.</param>
    /// <returns><c>true</c> when the key is acceptable.</returns>
    private static bool IsValidModelKey( string key )
    {
        return key.IsNotNullOrWhiteSpace() && ModelKeyPattern.IsMatch( key.Trim() );
    }

    /*
        9/15/2026 - CLAUDE

        The ContentJson column carries an ISJSON check constraint, which
        surfaces as a raw SQL exception the model cannot act on. Parsing here
        first produces a readable error with the parser's position. The value
        stored is the parsed token re-serialized: SQL Server's ISJSON rejects
        comments and single-quoted strings that Newtonsoft tolerates, so
        normalizing guarantees the constraint passes. Dates are left as
        strings and decimals keep their scale so the payload is not silently
        reshaped.

        Reason: Readable JSON errors and a stored value the ISJSON constraint always accepts.
    */

    /// <summary>
    /// Parses a payload and returns its normalized serialization. Only a JSON
    /// object is accepted, matching the rule on the FlexibleDocument entity.
    /// </summary>
    /// <param name="json">The payload supplied by the caller.</param>
    /// <param name="normalized">The normalized JSON to store.</param>
    /// <param name="errorMessage">The error to report when the payload is rejected.</param>
    /// <returns><c>true</c> when the payload is valid.</returns>
    internal static bool TryNormalizeContentJson( string json, out string normalized, out string errorMessage )
    {
        normalized = null;

        if ( json.IsNullOrWhiteSpace() )
        {
            errorMessage = "contentJson must contain a JSON object. Send clearValue to store no payload.";
            return false;
        }

        if ( !TryParseJsonDocument( json, "contentJson", out var token, out errorMessage ) )
        {
            return false;
        }

        normalized = token.ToString( Formatting.None );
        return true;
    }

    /// <summary>
    /// Parses text as exactly one JSON object, keeping date-like strings as
    /// strings and decimals at their written scale. Both document payloads and
    /// example payloads must be objects.
    /// </summary>
    /// <param name="json">The text to parse.</param>
    /// <param name="fieldName">The field name to use in error messages.</param>
    /// <param name="token">The parsed token.</param>
    /// <param name="errorMessage">The error to report when the text is rejected.</param>
    /// <returns><c>true</c> when the text is a single JSON object.</returns>
    private static bool TryParseJsonDocument( string json, string fieldName, out JToken token, out string errorMessage )
    {
        token = null;
        errorMessage = null;

        try
        {
            using ( var stringReader = new StringReader( json ) )
            using ( var reader = new JsonTextReader( stringReader ) )
            {
                reader.DateParseHandling = DateParseHandling.None;
                reader.FloatParseHandling = FloatParseHandling.Decimal;

                var parsed = JToken.ReadFrom( reader );

                if ( reader.Read() )
                {
                    errorMessage = $"{fieldName} contains more than one JSON value. Send a single JSON object.";
                    return false;
                }

                if ( parsed.Type != JTokenType.Object )
                {
                    errorMessage = $"{fieldName} must be a JSON object, not {( parsed.Type == JTokenType.Array ? "an array" : $"a {parsed.Type} value" )}. Put list data in a property of the object, such as {{ \"items\": [ ... ] }}.";
                    return false;
                }

                token = parsed;
                return true;
            }
        }
        catch ( JsonReaderException ex )
        {
            errorMessage = $"{fieldName} is not valid JSON (line {ex.LineNumber}, position {ex.LinePosition}): {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Validates that a category belongs to the Flexible Document entity type.
    /// </summary>
    /// <param name="helper">The helper that accumulates errors.</param>
    /// <param name="document">The document whose category was set.</param>
    private static void ValidateCategory( AgentToolHelper helper, FlexibleDocument document )
    {
        if ( document.Category == null )
        {
            return;
        }

        var documentEntityTypeId = EntityTypeCache.Get<FlexibleDocument>().Id;

        if ( document.Category.EntityTypeId != documentEntityTypeId )
        {
            helper.AddError( $"The category '{document.Category.Name}' is not defined for the Flexible Document entity type and cannot be used." );
        }
    }

    #endregion Validation

    #region Documentation

    /// <summary>
    /// Reconciles the version of replacement documentation with the version
    /// the model already stores. An omitted version keeps the stored one, and
    /// a version lower than the stored one is refused.
    /// </summary>
    /// <param name="model">The model being updated.</param>
    /// <param name="suppliedVersion">The version the caller sent, if any.</param>
    /// <param name="documentation">The replacement contract, updated in place.</param>
    /// <returns>An error message when the supplied version is refused; otherwise <c>null</c>.</returns>
    internal static string ApplyStoredDocumentationVersion( FlexibleDocumentModel model, int? suppliedVersion, FlexibleDocumentModelDocumentation documentation )
    {
        /*
            12/16/2026 - CLAUDE

            Documents record the version they were written under as
            _modelVersion, and readers branch on it. If an update that omits
            version fell back to 1, new documents would carry the same stamp as
            the oldest ones, and going backwards would do the same, so an
            omitted version keeps the stored one and a lower one is refused.
            Prose documentation written before the structured contract counts
            as version 1.

            Reason: Keep _modelVersion stamps from repeating an older version.
        */
        var storedVersion = model.GetDocumentation()?.Version ?? 1;

        if ( !suppliedVersion.HasValue )
        {
            documentation.Version = storedVersion;

            return null;
        }

        if ( suppliedVersion.Value < storedVersion )
        {
            return $"documentation.version {suppliedVersion.Value} is lower than the model's current version {storedVersion}. Keep {storedVersion}, or increment it when properties or indexed column meanings change.";
        }

        return null;
    }

    /// <summary>
    /// Converts the tool-facing documentation into the stored contract and
    /// validates it, adding every violation to the helper so the agent can
    /// correct them in one pass.
    /// </summary>
    /// <param name="definition">The documentation as sent to the tool.</param>
    /// <param name="helper">The helper to record errors on.</param>
    /// <param name="documentation">The stored contract when valid.</param>
    /// <returns><c>true</c> when the contract is valid and ready to store.</returns>
    private static bool TryCreateDocumentation( FlexibleDocumentModelDocumentationDefinition definition, AgentToolHelper helper, out FlexibleDocumentModelDocumentation documentation )
    {
        documentation = new FlexibleDocumentModelDocumentation
        {
            Version = definition.Version ?? 1,
            Properties = ( definition.Properties ?? new List<FlexibleDocumentPropertyDescription>() )
                .Select( p => new FlexibleDocumentPropertyDefinition
                {
                    Name = p?.Name?.Trim(),
                    Type = p?.Type?.Trim(),
                    IsRequired = p?.IsRequired ?? false,
                    Description = p?.Description?.Trim(),
                    AllowedValues = p?.AllowedValues
                } )
                .ToList(),
            Links = ( definition.Links ?? new List<FlexibleDocumentLinkDescription>() )
                .Select( l => new FlexibleDocumentLinkDefinition
                {
                    PurposeKey = l?.PurposeKey?.Trim(),
                    TargetEntityType = l?.TargetEntityType?.Trim(),
                    Description = l?.Description?.Trim()
                } )
                .ToList(),
            Ownership = definition.Ownership?.Trim(),
            Notes = definition.Notes?.Trim()
        };

        var hasErrors = false;

        // The list form carries the column name inside each entry; the stored
        // form is keyed by it. A repeated column is reported here because the
        // dictionary cannot hold it.
        foreach ( var column in definition.IndexedColumns ?? new List<FlexibleDocumentIndexedColumnDescription>() )
        {
            var columnName = column?.Column?.Trim() ?? string.Empty;

            if ( documentation.IndexedColumns.ContainsKey( columnName ) )
            {
                helper.AddError( $"indexedColumns lists '{columnName}' more than once." );
                hasErrors = true;
                continue;
            }

            documentation.IndexedColumns[columnName] = new FlexibleDocumentIndexedColumnDefinition
            {
                Property = column?.Property?.Trim(),
                Meaning = column?.Meaning?.Trim()
            };
        }

        if ( definition.ExamplePayloadJson.IsNullOrWhiteSpace() )
        {
            helper.AddError( "examplePayloadJson is required: a JSON string containing one example object that satisfies the properties." );
            hasErrors = true;
        }
        else if ( TryParseJsonDocument( definition.ExamplePayloadJson, "examplePayloadJson", out var examplePayload, out var exampleError ) )
        {
            documentation.ExamplePayload = examplePayload;
        }
        else
        {
            helper.AddError( exampleError );
            hasErrors = true;
        }

        foreach ( var error in documentation.Validate() )
        {
            // The example error above already covers a missing payload.
            if ( documentation.ExamplePayload == null && error.StartsWith( "examplePayload is required", StringComparison.Ordinal ) )
            {
                continue;
            }

            helper.AddError( error );
            hasErrors = true;
        }

        return !hasErrors;
    }

    /// <summary>
    /// Converts a stored contract into the tool-facing shape returned by the
    /// model tools.
    /// </summary>
    /// <param name="documentation">The stored contract.</param>
    /// <returns>The documentation as the tools present it.</returns>
    private static FlexibleDocumentModelDocumentationDefinition CreateDocumentationDefinition( FlexibleDocumentModelDocumentation documentation )
    {
        return new FlexibleDocumentModelDocumentationDefinition
        {
            Version = documentation.Version,
            Properties = ( documentation.Properties ?? new List<FlexibleDocumentPropertyDefinition>() )
                .Where( p => p != null )
                .Select( p => new FlexibleDocumentPropertyDescription
                {
                    Name = p.Name,
                    Type = p.Type,
                    IsRequired = p.IsRequired,
                    Description = p.Description,
                    AllowedValues = p.AllowedValues
                } )
                .ToList(),
            IndexedColumns = ( documentation.IndexedColumns ?? new Dictionary<string, FlexibleDocumentIndexedColumnDefinition>() )
                .OrderBy( pair => FlexibleDocumentModelDocumentation.IndexedColumnNames.ToList().IndexOf( pair.Key ) )
                .Select( pair => new FlexibleDocumentIndexedColumnDescription
                {
                    Column = pair.Key,
                    Property = pair.Value?.Property,
                    Meaning = pair.Value?.Meaning
                } )
                .ToList(),
            Links = ( documentation.Links ?? new List<FlexibleDocumentLinkDefinition>() )
                .Where( l => l != null )
                .Select( l => new FlexibleDocumentLinkDescription
                {
                    PurposeKey = l.PurposeKey,
                    TargetEntityType = l.TargetEntityType,
                    Description = l.Description
                } )
                .ToList(),
            Ownership = documentation.Ownership,
            ExamplePayloadJson = documentation.ExamplePayload?.ToString( Formatting.None ),
            Notes = documentation.Notes
        };
    }

    #endregion Documentation

    #region Links

    /// <summary>
    /// Reads every RelatedEntity row where the document is the source or the target.
    /// </summary>
    /// <param name="rockContext">The context to read from.</param>
    /// <param name="documentId">The document identifier.</param>
    /// <returns>The links, outgoing first.</returns>
    private static List<RelatedEntity> GetLinks( RockContext rockContext, int documentId )
    {
        var documentEntityTypeId = EntityTypeCache.Get<FlexibleDocument>().Id;

        return new RelatedEntityService( rockContext )
            .Queryable()
            .Where( r => ( r.SourceEntityTypeId == documentEntityTypeId && r.SourceEntityId == documentId )
                || ( r.TargetEntityTypeId == documentEntityTypeId && r.TargetEntityId == documentId ) )
            .OrderByDescending( r => r.SourceEntityTypeId == documentEntityTypeId && r.SourceEntityId == documentId )
            .ThenBy( r => r.Order )
            .ThenBy( r => r.Id )
            .ToList();
    }

    /// <summary>
    /// Reads the primary links of a document: outgoing rows carrying the
    /// FLEXIBLE-DOCUMENT-PRIMARY purpose key. A well-formed document has at
    /// most one.
    /// </summary>
    /// <param name="rockContext">The context to read from.</param>
    /// <param name="documentId">The document identifier.</param>
    /// <returns>The primary links.</returns>
    private static List<RelatedEntity> GetPrimaryLinks( RockContext rockContext, int documentId )
    {
        var documentEntityTypeId = EntityTypeCache.Get<FlexibleDocument>().Id;

        return new RelatedEntityService( rockContext )
            .Queryable()
            .Where( r => r.SourceEntityTypeId == documentEntityTypeId
                && r.SourceEntityId == documentId
                && r.PurposeKey == RelatedEntityPurposeKey.FlexibleDocumentPrimary )
            .OrderBy( r => r.Id )
            .ToList();
    }

    /// <summary>
    /// Resolves the target of a primary link definition and checks that the
    /// acting person may view it.
    /// </summary>
    /// <param name="helper">The helper that accumulates errors.</param>
    /// <param name="rockContext">The context to load the target in.</param>
    /// <param name="definition">The link definition.</param>
    /// <param name="targetEntityTypeId">The resolved entity type identifier.</param>
    /// <param name="targetEntityId">The resolved entity identifier.</param>
    /// <returns><c>true</c> when the target resolved and is viewable.</returns>
    private bool TryResolveLinkTarget( AgentToolHelper helper, RockContext rockContext, FlexibleDocumentPrimaryLinkDefinition definition, out int targetEntityTypeId, out int targetEntityId )
    {
        targetEntityTypeId = 0;
        targetEntityId = 0;

        if ( definition == null || definition.LinkedEntityTypeGuid.IsNullOrWhiteSpace() || definition.LinkedEntityIdKey.IsNullOrWhiteSpace() )
        {
            helper.AddError( "primaryLink requires both linkedEntityTypeGuid and linkedEntityIdKey. Send clearValue to remove the primary link instead." );
            return false;
        }

        var entityTypeGuid = definition.LinkedEntityTypeGuid.AsGuidOrNull();
        var entityType = entityTypeGuid.HasValue ? EntityTypeCache.Get( entityTypeGuid.Value ) : null;
        var entityClrType = entityType?.GetEntityType();

        if ( entityType == null || !entityType.IsEntity || entityClrType == null )
        {
            helper.AddError( $"The primaryLink.linkedEntityTypeGuid '{definition.LinkedEntityTypeGuid}' is not a Rock entity type." );
            return false;
        }

        var target = Rock.Reflection.GetIEntityForEntityType( entityClrType, definition.LinkedEntityIdKey, allowIntegerIdentifier: false, rockContext );

        if ( target == null )
        {
            helper.AddError( $"The primaryLink.linkedEntityIdKey '{definition.LinkedEntityIdKey}' does not identify a {entityType.FriendlyName}." );
            return false;
        }

        if ( target is ISecured securedTarget && !securedTarget.IsAuthorized( Authorization.VIEW, AgentRequestContext.CurrentPerson ) )
        {
            helper.AddError( $"The primaryLink.linkedEntityIdKey '{definition.LinkedEntityIdKey}' does not identify a {entityType.FriendlyName}." );
            return false;
        }

        targetEntityTypeId = entityType.Id;
        targetEntityId = target.Id;

        return true;
    }

    /// <summary>
    /// Creates, replaces, or removes the document's primary link. The caller
    /// has already validated the target and runs this inside the document's
    /// transaction, after the document has an identifier.
    /// </summary>
    /// <param name="rockContext">The context the transaction runs in.</param>
    /// <param name="document">The saved document.</param>
    /// <param name="existingPrimaryLinks">The primary links read before the write began.</param>
    /// <param name="isClear"><c>true</c> to remove every primary link.</param>
    /// <param name="targetEntityTypeId">The entity type of the new target, when setting.</param>
    /// <param name="targetEntityId">The identifier of the new target, when setting.</param>
    private static void ApplyPrimaryLink( RockContext rockContext, FlexibleDocument document, List<RelatedEntity> existingPrimaryLinks, bool isClear, int targetEntityTypeId, int targetEntityId )
    {
        var relatedEntityService = new RelatedEntityService( rockContext );

        if ( isClear )
        {
            relatedEntityService.DeleteRange( existingPrimaryLinks );
            return;
        }

        var existingLink = existingPrimaryLinks.FirstOrDefault();

        if ( existingLink != null )
        {
            if ( existingLink.TargetEntityTypeId == targetEntityTypeId && existingLink.TargetEntityId == targetEntityId )
            {
                // Reapplying the same target is a no-op.
                return;
            }

            /*
                12/16/2026 - CLAUDE

                A different target moves the one existing row rather than
                adding a second. QualifierValue, Quantity, Note, and
                AdditionalSettingsJson described the relationship with the old
                target, so they are cleared rather than carried over to an
                entity they were never written for.

                Reason: Relationship metadata must not follow a link to a new target.
            */
            existingLink.TargetEntityTypeId = targetEntityTypeId;
            existingLink.TargetEntityId = targetEntityId;
            existingLink.QualifierValue = null;
            existingLink.Quantity = null;
            existingLink.Note = null;
            existingLink.AdditionalSettingsJson = null;
            return;
        }

        relatedEntityService.Add( new RelatedEntity
        {
            SourceEntityTypeId = EntityTypeCache.Get<FlexibleDocument>().Id,
            SourceEntityId = document.Id,
            TargetEntityTypeId = targetEntityTypeId,
            TargetEntityId = targetEntityId,
            PurposeKey = RelatedEntityPurposeKey.FlexibleDocumentPrimary,
            Order = 0
        } );
    }

    #endregion Links
}
