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
using System.ComponentModel;

using Microsoft.Extensions.Logging;

using Rock.AI.Agent.Annotations;
using Rock.Model;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

/*
    9/15/2026 - CLAUDE

    The Forge Content flow can author UI and endpoints but had nowhere
    durable to put data of its own. The FlexibleDocument store shipped in
    20.0 as plumbing only. This skill is the integration layer: an agent
    defines a FlexibleDocumentModel (the contract, with documentation and
    security authored with the Core Administration skill) and seeds documents; the component it authors then
    reads and writes documents through the ordinary flexibledocument entity
    commands in Lava endpoints. Updates and deletes are authorized by the
    document's model, a create is authorized by the model the new document
    names, and moving a document to another model also requires EDIT on the
    new model.

    The Lava patterns are carried here as AgentUsage lines rather than in the
    agent instructions so every client that carries the skill sees them.

    Reason: Give Code Composer agents a documented, model-secured place for custom data.
*/

/// <summary>
/// Agent skill that defines <see cref="FlexibleDocumentModel"/> records and
/// manages the <see cref="FlexibleDocument"/> rows of those models, so an
/// authored Forge Content component has a durable, model-secured place for
/// custom data without a schema migration.
/// </summary>
[Description( "Define flexible document models and manage their JSON documents so authored components have a secured place for custom data." )]
[AgentPurpose( "Give an authored Forge Content feature a durable, model-secured store for non-sensitive custom data when no existing Rock entity fits, without a schema migration." )]
[AgentUsage( "Use for non-sensitive custom data with model-wide access: a shared project checklist, an equipment status board, a maintenance request queue. Use an existing secured Rock entity instead when the feature needs private per-person data, domain behavior, or row-level security. Documents are secured by their model, never individually; an owner or a link does not make a document private." )]
[AgentUsage( "Work model-first. Call ListFlexibleDocumentModels and GetFlexibleDocumentModel before creating anything, and reuse a model only when its documentation and its security rules (read with the Core Administration skill's ListAuthorizationForEntity) fit the feature. Otherwise call AddOrUpdateFlexibleDocumentModel with a PascalCase key and structured documentation: the payload properties with types, the indexed columns in use, any links, the ownership statement, an example payload, and the access rules in notes, then secure it. Do all of this before writing any endpoint that touches documents." )]
[AgentUsage( "A model key is a contract other endpoints and components may depend on. Adding a model whose key exists returns the existing model instead of updating it; inspect it and reuse or choose another key. Changing an established model's JSON shape or indexed-column meanings needs a compatibility plan for existing documents and consumers. System models cannot be changed." )]
[AgentUsage( "Documents are secured by their model's rules, which are authored with the Core Administration skill, never by this skill. View on the model governs who can read its documents through any entity-query surface. Edit on the model governs who can create, update, and delete them, both through Lava endpoints and through this skill's AddOrUpdateFlexibleDocument; a create through a Lava endpoint is checked against the model its FlexibleDocumentModelId names. For each action, call AddOrUpdateAuthorizationForEntity with the model's entityTypeIdKey and idKey to allow the Rock Administration security role first, then the intended security roles in order, then deny the AllUsers special role, because Global Default otherwise allows View to everyone. Rock has no administrator bypass, so a deny on AllUsers without that first allow locks administrators out of the model and its documents. The AddOrUpdateFlexibleDocumentModel add result names the Rock Administration role's groupIdKey. Use the Lava Application Builder skill's ResolveAudience to map a description of people onto role names when needed. Endpoint execution rights are a separate decision made on the Lava application and endpoint." )]
[AgentUsage( "In an endpoint, resolve the model once at the top from its fixed key and stop when it is missing or inaccessible: {% flexibledocumentmodel where:'Key == \"ProjectChecklist\" && IsActive == true' %}{% assign modelId = flexibledocumentmodelItems[0].Id %}{% endflexibledocumentmodel %}. Never hardcode an integer model id and never accept the target model from the client." )]
[AgentUsage( "Read documents with the RockEntity command: {% flexibledocument where:'FlexibleDocumentModelId == {{ modelId }} && IndexedInteger1 == {{ projectNumber }} && IsActive == true' sort:'Id' limit:'51' %} then {% assign content = doc.ContentJson | FromJSON %} per row and emit only the fields the component renders with ToJSON. Filter on FlexibleDocumentModelId, the five Indexed columns, OwnerPersonAliasId, CategoryId, and IsActive; ContentJson cannot be queried from Lava, so anything a where: clause needs goes in an indexed column the model's documentation assigns. Validate every client value as an integer, decimal, or date and check its range before interpolating it into where:; never interpolate a raw request string. Read the document's contract revision with {% assign docVersion = content._modelVersion | Default:1 %}: _modelVersion is the model documentation version the document was written under, and a document without it is version 1. After the model's documentation version changes, branch on docVersion rather than assuming every document has the current shape; nothing rewrites existing documents." )]
[AgentUsage( "Create documents with the RockEntityModify command inside {% dbtransaction %}: {% modifyflexibledocument id:'0' return:'documentResult' %} with [[ property name:'FlexibleDocumentModelId' ]]{{ modelId }}[[ endproperty ]], Name, ContentJson, and the indexed columns, then check documentResult.Success. Build ContentJson by applying ToJSON to each value inside a capture block, never by concatenating user input. ContentJson must be a JSON object: an array or a single value fails with a validation error, so put list data in a property of the object. Include \"_modelVersion\": N in the ContentJson object on every create and on every update that writes ContentJson, where N is the model documentation version the endpoint was built against (documentation.version from GetFlexibleDocumentModel); when the model's version changes, update the endpoint's shape and N together. A create through Lava requires EDIT on the model named by FlexibleDocumentModelId and is refused when that id is missing or names no model; updates and deletes through Lava are decided by the document's model. Tell the user which people can therefore submit through an endpoint, design create endpoints for them, and never reach for securityenabled:'false' to widen it. On an update, never write FlexibleDocumentModelId, and verify the loaded document's FlexibleDocumentModelId equals the resolved modelId before changing it: the command still allows a move to any model the person can edit, so the endpoint, not the command, keeps a document in its own model." )]
[AgentUsage( "Give a document that belongs to another entity exactly one primary link: a {% modifyrelatedentity id:'0' %} row with SourceEntityTypeId = the Flexible Document entity type id, SourceEntityId = the new document id, the target's entity type id and id, and PurposeKey 'FLEXIBLE-DOCUMENT-PRIMARY', written in the same dbtransaction and only after documentResult.Success. Writing a RelatedEntity needs its own EDIT rights, separate from the model's, so a linked workflow may be unavailable to an audience that can still create unlinked documents; say so before building it. On an update, modify the existing link by its id rather than adding another; never run an unconditional modifyrelatedentity id:'0' on update." )]
[AgentUsage( "Delete documents with RockEntityDelete inside a dbtransaction, removing the document's RelatedEntity rows in both directions first, and check every command result. Bound every read with a documented paging contract (limit plus an offset or a hasMore flag) instead of relying on the entity command's default 1,000-row cap, and have the component refresh after writes." )]
[AgentUsage( "Never store PII, financial data, credentials, or anything needing row-level access control in ContentJson or the indexed columns, and never move such data into names or link notes instead. Components must treat parsed JSON as data: encode displayed values and never execute payload strings as Lava, HTML, or script." )]
[AgentGuardrail( "Never write or recommend securityenabled:'false' on a flexibledocument, modifyflexibledocument, or deleteflexibledocument command. The model's rules are the security boundary, and disabling the check would let any endpoint caller write into any model." )]
[AgentGuardrail( "Never leave a new model unsecured and never allow the AllUsers special role on a model's Edit action. Allowing AllUsers to View exposes the model's documents to anonymous visitors through every entity-query surface and must come from the user, not from you." )]
[AgentSkillGuid( "787304AD-7264-4426-827B-98CAA11AA9A8" )]
[EntityTypeGuid( "0F09D178-5198-44E9-9EA8-EC1C7FA17BC4" )]
internal sealed partial class FlexibleDocumentBuilderSkill : AgentSkillComponent
{
    #region Fields

    /// <summary>
    /// The logger for this instance.
    /// </summary>
    private readonly ILogger _logger;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="FlexibleDocumentBuilderSkill"/> class.
    /// </summary>
    /// <param name="logger">Logger for diagnostics and error reporting.</param>
    public FlexibleDocumentBuilderSkill( ILogger<FlexibleDocumentBuilderSkill> logger )
    {
        _logger = logger ?? throw new ArgumentNullException( nameof( logger ) );
    }

    #endregion
}
