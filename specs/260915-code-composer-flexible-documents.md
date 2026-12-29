---
author: Kyle Henning
date_created: 2026-09-15
summary: >-
  Connects the Code Composer agents to the FlexibleDocument store shipped in v20:
  a FlexibleDocumentBuilderSkill that lets agents define document models and
  seed documents, an entity-command data path for authored components, a
  HotFix plugin migration that seeds the skill and retunes the agent instructions, and the
  coding guide content the agents need before they will write documents. Model
  metadata is cached through Rock's existing cache infrastructure, and model
  documentation is a structured JSON contract stored in the existing column so
  a future block can render it.
contributors: []
related_docs:
  - docs/ai/agent-skills-authoring.md
---

# Code Composer Flexible Documents

## Summary

The v20 FlexibleDocument store ([260818-flexible-document-store.md](completed/core/260818-flexible-document-store.md)) shipped as plumbing only. This spec connects it to the Code Composer agents ([260814-forge-content-components.md](completed/cms/260814-forge-content-components.md)). An administrator building a feature that owns non-sensitive data, such as a shared project checklist or equipment-status board, defines a `FlexibleDocumentModel` through a new skill. The authored component reads and writes its documents through existing Lava entity commands. One new HotFix plugin migration seeds the skill and its tools, attaches it to both Code Composer agents, and updates their instructions when unchanged.

Administrators author the feature and configure its models. Documents are secured only by their model: whoever holds VIEW on a model can read every document in it, and whoever holds EDIT can update or delete every document in it. Creating a document, through a Lava endpoint or through the agent skill, is authorized against the model the new document names, and moving a document to another model through a Lava endpoint also requires EDIT on the new model. This integration configures model-wide access; private per-person data and automatic ownership-based permissions remain outside its scope.

## Motivation

When a feature needs non-sensitive data that has no appropriate existing Rock entity, the store provides persistence without a schema migration. Its `Documentation` column describes the JSON shape and indexed-column meanings for authors and consumers. This integration follows the existing Forge skills, Code Composer seeding, and entity-command patterns. Existing domain entities remain the right choice when their behavior or security is required.

## Decisions taken

These were settled in discussion on 2026-09-15 and are not open:

- **All security is authored with the Core Administration skill's authorization tools.** Neither the Flexible Document Builder skill nor the Lava Application Builder skill takes audience parameters or writes `Auth` rows, and there is no shared audience helper. Both Code Composer agents carry `ListAuthorizationActionsForEntity`, `ListAuthorizationForEntity`, `AddOrUpdateAuthorizationForEntity`, and `DeleteAuthorizationForEntity` (attached by `202609172157507_AddCodeComposerPage`, see [Seeding migration](#seeding-migration); `ListEntityTypes` is not enabled), and every model, application, and endpoint result carries the entity type and entity identifiers those tools take. (Revised in review on 2026-09-15; an earlier draft had the Flexible Document skill rig audiences itself, and the Lava skill's `audiences` parameters from the 2026-09-01 revision of the Forge Content spec are removed by this work since nothing has shipped.)

- **Entity commands are the runtime data path.** Components reach documents through Lava endpoints using `{% flexibledocument %}`, `{% modifyflexibledocument %}`, `{% deleteflexibledocument %}` and `{% modifyrelatedentity %}`. No new Lava command or filter.
- **Agents may create models**, not only documents, on behalf of administrators. The whole skill remains administrator-only; granting rights on a document model does not expose its tools to non-administrators.
- **Documents are authorized through their model, including creates through the Lava modify command.** A document belongs to a model as a Connection Request belongs to an Opportunity, and `FlexibleDocument.IsAuthorized` delegates to the model. The generic Lava modify command authorizes an entity before its properties are applied, so for a `FlexibleDocument` only it reads the supplied `FlexibleDocumentModelId` first: a create through `{% modifyflexibledocument id:'0' %}` is refused when that id is missing or names no model, and is otherwise decided by EDIT on that model; an update is decided by the stored model and, when the supplied `FlexibleDocumentModelId` differs from it, also by EDIT on the new model. Other entity types keep the generic check. The agent skill's `AddOrUpdateFlexibleDocument` also resolves the model first and authorizes creates against it. Use existing EDIT; no new `MANAGE_DOCUMENTS` action is introduced. (Revised on 2026-12-14 in commit 5ba34f6bf5. Review on 2026-09-15 had left the command unchanged, so Lava creates followed Global Default EDIT; that made creation impossible for anyone with EDIT on the model only. The REST v1 API applies the same rule through `IsAuthorizedForNewModel` and its parent change check.)
- **Inactive models are refused by the skill, not by the Lava command.** (Decided 2026-12-14.) `AddOrUpdateFlexibleDocument` rejects a document for an inactive model. The Lava modify command stays as it is and does not check `IsActive`; agent-written endpoints resolve their model with `IsActive == true` and stop when it is missing, so an inactive model blocks the write there.
- **Model caching is included.** Add `FlexibleDocumentModelCache` using Rock's existing model-cache and invalidation patterns. Cache model metadata and parent lookups; document payloads and live document counts remain database-backed.
- **Model documentation is structured JSON in the existing column.** (Decided 2026-09-18.) `FlexibleDocumentModel.Documentation` stays `nvarchar(max)` with no migration and no database constraint, but the skill writes and reads it as a typed contract (see [Model documentation contract](#model-documentation-contract)) so a future model Reference view can render properties, indexed columns, links, and an example payload instead of a paragraph. Models whose documentation is still prose keep working; consumers fall back to plain text when the column does not parse.
- **Migration helpers stay local.** Copy the existing seeding helpers into the new migration. Promoting them to `RockMigrationHelper` is not part of this work.
- **A new migration**, never an edit of `202609092134445_AddCodeComposer`. It ships as HotFix plugin migration 364 (decided 2026-12-11). Tags `20.0.8-alpha` and `20.0.9-alpha` exist, so that migration has been applied to real databases.
- **No provenance stamp.** Documents and models written by this skill or by endpoints at page-view time carry no `ForeignKey` marker, unlike the Lava application skill. See Considered but Rejected.

## Requirements

### Skill

- A `FlexibleDocumentBuilderSkill` MUST be added at `Rock.AI.Agent/Skills/`, built to the shipped skill shape (shell file plus one partial per tool, `internal sealed partial class`, `[Description]`, `[AgentPurpose]`, `[AgentUsage]`, `[AgentSkillGuid]`, `[EntityTypeGuid]`, `ILogger<T>` constructor) and to every rule in [260807-ai-agent-tool-conventions.md](260807-ai-agent-tool-conventions.md). Typed results go in `Rock.AI.Agent/Classes/Skills/FlexibleDocumentBuilderSkill/`.
- Tools, with pinned GUIDs:

| Tool | GUID | Gate | Notes |
|---|---|---|---|
| `ListFlexibleDocumentModels` | `9903408F-7012-4CA6-B3D2-1B2F2B2F2329` | VIEW of each model | Cursor paged over `FlexibleDocumentModelService`. Optional `partialKey` contains filter and optional `isActive` filter. Returns key, name, description, `IsActive`, document count. |
| `GetFlexibleDocumentModel` | `E14E9F37-E341-4A70-9D9A-A655D570D5B6` | VIEW of the model | Requires exactly one of `key` or `flexibleDocumentModelIdKey`. Returns the typed `documentation` contract when the column parses and passes validation, the raw text as `documentationText` when it does not (a stored contract with null entries or other violations is shown as raw text rather than failing the read, revised 2026-12-16), and access information. |
| `AddOrUpdateFlexibleDocumentModel` | `4A5CA5F5-700D-4694-9DA0-B7AE115DC197` | Administrator only, plus ADMINISTRATE of the model on update | Optional `flexibleDocumentModelIdKey` selects an update; otherwise add. `key` immutable after add. `name` and `description` use `SetOrClear<string>`; `documentation` is a typed `FlexibleDocumentModelDocumentationDefinition` object (the tool input shape described in [Model documentation contract](#model-documentation-contract)), required on add and, when supplied on update, replacing the whole contract; `isActive` is an optional boolean. Writes no security rules; the add result instructs the agent to secure the model with the Core Administration skill's `AddOrUpdateAuthorizationForEntity` for View and Edit. |
| `DeleteFlexibleDocumentModel` | `32204150-E62F-4C0F-BD68-4718D9E6779E` | Administrator only, plus ADMINISTRATE | Takes `flexibleDocumentModelIdKey`. Refuses system models and models with documents, naming the document count. Removes the empty model's authorization rows and invalidates security state. |
| `ListFlexibleDocuments` | `271B0AD1-F92E-402C-85DF-964EB9EEB818` | VIEW of the model | Cursor paged. Required `modelKey`; optional equality filters on each of the five indexed columns, `ownerPersonIdKey` (a person IdKey or Guid), `isActive`. Returns compact rows (IdKey, Guid, Name, indexed values); history holds `KeyNameResult`. |
| `GetFlexibleDocument` | `E36137F2-8113-47DD-A4B5-0B1FF551D53F` | VIEW of the document | Full `ContentJson`, indexed values, owner, category, and the `RelatedEntity` links with their purpose keys. A link is left out unless the caller has VIEW on both the `RelatedEntity` row and the entity at its other end (a link whose entity no longer exists is still shown), so a link never reveals an entity the caller cannot view (revised 2026-12-16). |
| `AddOrUpdateFlexibleDocument` | `A2D5210A-7EA5-438F-B670-C3B8CF82E283` | EDIT of the model | Optional `flexibleDocumentIdKey` selects an update; otherwise add. Takes a typed `FlexibleDocumentDefinition`: `modelKey` (required on add), `name`, `contentJson`, the five indexed values, `ownerPersonIdKey` (a person IdKey or Guid, stored as that person's primary alias in `OwnerPersonAliasId`), `categoryIdKey`, `order`, `expireDateTime`, `isActive`, and optional `primaryLink`. Setting, replacing, or clearing `primaryLink` also requires EDIT on `RelatedEntity` (each existing primary link row, and a new row when one is added), the same rule as `modifyrelatedentity` in Lava; without it nothing is saved. Replacing the target moves the existing row and clears its `QualifierValue`, `Quantity`, `Note`, and `AdditionalSettingsJson`, which described the old target; reapplying the same target changes nothing (revised 2026-12-16). |
| `DeleteFlexibleDocument` | `EECC30F1-44E2-4897-9E98-99E4DD4CD323` | EDIT of the model, plus EDIT on each `RelatedEntity` link removed | Takes `flexibleDocumentIdKey`. Atomically removes incoming and outgoing `RelatedEntity` rows and the document. Incoming rows usually belong to another feature, and deleting only outgoing rows would orphan them, so when the document has links the caller needs EDIT on every one; otherwise nothing is deleted. A document with no links needs only EDIT on its model (revised 2026-12-16). |

- Skill GUID `787304AD-7264-4426-827B-98CAA11AA9A8`; skill EntityType GUID `0F09D178-5198-44E9-9EA8-EC1C7FA17BC4`.
- Every tool is additionally gated by administrator access to the skill. `GetFlexibleDocument` takes `flexibleDocumentIdKey`.
- `AddOrUpdateFlexibleDocument` MUST validate supplied `contentJson` before saving: accept SQL NULL (through `clearValue`) or a JSON object. Reject arrays, scalar JSON, and malformed JSON with a clear message; malformed-input errors include the parser's location when available. A valid object payload is then stamped with `_modelVersion` (see [Model documentation contract](#model-documentation-contract)). Validate field lengths, references, and entity validation results before saving, with actionable errors instead of raw database exceptions.
- Nullable document fields use `SetOrClear<T>`: omission preserves the existing value on update, a value replaces it, and `ClearValue` sets it to null. `isActive` is an optional boolean; omission preserves it on update and uses the entity's default on add. `modelKey` cannot move an existing document: if supplied on update it must match the current model. Model `documentation` cannot be cleared; omitting it on update preserves the stored contract, and supplying it replaces the contract as a whole after the validation in [Model documentation contract](#model-documentation-contract).
- `AddOrUpdateFlexibleDocument` MUST resolve the model before checking EDIT, using the loaded document's model on update and `modelKey` on add. Check EDIT against that model directly rather than the unsaved document. Validate referenced owners, category applicability, and primary-link targets, including VIEW on secured referenced entities.
- `primaryLink` uses `SetOrClear<FlexibleDocumentPrimaryLinkDefinition>`, whose value contains both `linkedEntityTypeGuid` and `linkedEntityIdKey`. Omission preserves an existing link, clear removes it, and a value creates or replaces it. Reject incomplete values, missing targets, and an existing state with multiple primary links rather than guessing which to keep. Reapplying the same value does not add a duplicate. Its `RelatedEntity` row uses `RelatedEntityPurposeKey.FlexibleDocumentPrimary`, with the document as source, matching `FlexibleDocumentService.GetByTargetEntity`.
- Document writes and link changes MUST commit in one database transaction. Delete uses the existing `RelatedEntities.DeleteRelatedEntities(document)` helper to clean both directions in the same transaction as deleting the document. Concurrent link updates must not leave multiple primary links; use database transaction semantics consistent with Rock, not an in-process lock.
- Adding a model with an existing key MUST return the existing model reference and instruct the caller to inspect it or choose another key; it must not become an implicit update. Reuse requires compatible documentation and security rules (read with `ListAuthorizationForEntity`). Changing an established model's JSON shape or indexed-column meanings requires an explicit compatibility plan for existing documents and consumers; a naming collision is not permission to rewrite that contract. System models cannot be modified by this skill.
- Model writes and deletes MUST invalidate `FlexibleDocumentModelCache` through the entity's normal cache lifecycle. Authorization changes also invalidate affected security state using existing Rock authorization patterns; flushing model metadata alone is not sufficient. Document-only writes do not flush model metadata because document payloads and counts are not stored there.
- The skill's `[AgentUsage]` text MUST teach the entity-command patterns in [Design](#design) so the guidance rides the skill, not only the agent instructions. The Lava application skill's usage list ([LavaApplicationBuilderSkill.cs:57](../Rock.AI.Agent/Skills/LavaApplicationBuilderSkill.cs:57)) gains one line pointing at this skill for features that own their own data, and the Forge skill gains a matching cross-reference.

### Model documentation contract

`Documentation` is the contract every endpoint, component, and agent builds from. It is stored as JSON in the existing `nvarchar(max)` column with no schema change and no database constraint; the skill is the enforcement point.

- Add `FlexibleDocumentModelDocumentation` and its parts (`FlexibleDocumentPropertyDefinition`, `FlexibleDocumentIndexedColumnDefinition`, `FlexibleDocumentLinkDefinition`) as POCOs under `Rock/Model/Core/FlexibleDocumentModel/`, in the `Rock.Model` namespace, with a class-level `[RockInternal( "20.0" )]` until the shape settles. Every property is documented with what a renderer or agent should do with it, not just "gets or sets".
- Add `FlexibleDocumentModel.GetDocumentation()`, returning the deserialized contract or `null` when the column is empty or is not a JSON object. `FlexibleDocumentModelCache` exposes the same. Callers MUST treat `null` as "render `Documentation` as plain text"; prose models written before this revision are never rejected or rewritten.
- The shape, with every field the future Reference view draws (see [Documentation contract and the Reference view](#documentation-contract-and-the-reference-view)):

```json
{
  "version": 1,
  "properties": [
    { "name": "contactMethod", "type": "string", "isRequired": true, "description": "How the contact was made.", "allowedValues": [ "Phone", "Text", "Email", "InPerson" ] },
    { "name": "concerns", "type": "string[]", "isRequired": false, "description": "Blockers the volunteer raised." }
  ],
  "indexedColumns": {
    "IndexedText1": { "property": "contactMethod", "meaning": "Contact method, for filtering." },
    "IndexedText2": { "meaning": "Outcome: Ready, NeedsMoreTime, or NotInterested." },
    "IndexedDate1": { "meaning": "Date and time the contact happened." }
  },
  "links": [
    { "purposeKey": "FLEXIBLE-DOCUMENT-PRIMARY", "targetEntityType": "Rock.Model.Person", "description": "The volunteer the contact is about." }
  ],
  "ownership": "The team leader who made the contact. Descriptive only; confers no access.",
  "examplePayload": { "contactMethod": "Phone", "concerns": [ "Travel schedule" ] },
  "notes": "A new document is created for each contact rather than editing an old one."
}
```

- The block above is the stored form: what `Documentation` holds and what `GetDocumentation()` returns. The `documentation` input of `AddOrUpdateFlexibleDocumentModel` is a separate tool type, `FlexibleDocumentModelDocumentationDefinition` in `Rock.AI.Agent/Classes/Skills/FlexibleDocumentBuilderSkill/`, shaped for agents. It differs in two places: `indexedColumns` is a list of entries, each with a `column` naming the real column plus the same optional `property` and required `meaning`, and the tool converts that list into the keyed object; and the example is supplied as `examplePayloadJson`, a JSON string, which the tool parses and stores as the `examplePayload` value. `version` is optional on input and defaults to 1 when adding. The rules below apply to the stored form after that conversion.
- `version` is a positive integer identifying the contract revision. It starts at 1 and the agent is told to increment it whenever `properties` or `indexedColumns` change meaning. Consumers compare it to the revision they were built against; it is not a migration mechanism and nothing rewrites documents. On an update, `AddOrUpdateFlexibleDocumentModel` keeps the stored version when the replacement documentation omits `version` (prose documentation counts as 1), and refuses a `version` lower than the stored one, because documents record it as `_modelVersion` and a repeated value would make two contract revisions indistinguishable (revised 2026-12-16).
- Each document records the `version` it was written under in its own `ContentJson` object, under the reserved key `_modelVersion` (decided 2026-12-14; no new column and no migration). Readers treat a missing `_modelVersion` as version 1, so every document written before the stamp reads as version 1; after a model's version changes, readers branch on the document's value instead of assuming the current shape. Nothing rewrites existing documents when the version changes.
  - The key is reserved by construction: a property `name` must start with a letter, so `_modelVersion` can never be declared as a model property. `examplePayload` may show it and is not rejected for it. `ContentJson` itself is not validated against `properties`.
  - `AddOrUpdateFlexibleDocument` stamps it automatically from the model's current `version` (1 for a model whose documentation is still prose): on add, and on update whenever `contentJson` is supplied. A caller-supplied value is overwritten. Content is always a JSON object (see [Content is a JSON object](#content-is-a-json-object)), so there is always a key to carry it; an update that does not supply `contentJson` leaves the stored value alone.
  - Endpoint authors write `"_modelVersion": N` in the `ContentJson` object on every create and on every update that writes `ContentJson`, where N is the documentation version the endpoint was built against, and read it as `{{ content._modelVersion | Default:1 }}`. The Lava modify command does not stamp it.
- `properties` is required and non-empty. Each entry has a `name` matching `^[A-Za-z][A-Za-z0-9_]*$` and unique within the list, a `type` from the closed set `string`, `integer`, `decimal`, `boolean`, `date`, `datetime`, `object`, or any of those with an `[]` suffix, `isRequired`, and a non-empty `description`. `allowedValues` is optional and only valid for `string` and `string[]`.
- `indexedColumns` is optional and keyed by the real column names `IndexedText1`, `IndexedText2`, `IndexedInteger1`, `IndexedDecimal1`, `IndexedDate1`; any other key is rejected. An absent key means the slot is unused. Each entry has a non-empty `meaning` and an optional `property` that MUST name an entry in `properties`; a derived value that is not a payload property omits `property`. The Reference view marks a property as indexed when some column names it.
- `links` is optional. Each entry has a `purposeKey` (uppercase, digits, and hyphens, unique within the list), a `targetEntityType` that MUST match an existing `EntityType` name, and a non-empty `description`. A model that links documents to another entity MUST declare its `FLEXIBLE-DOCUMENT-PRIMARY` link here.
- `ownership` is required text stating what `OwnerPersonAliasId` means for this model, or that it is unused. It MUST NOT claim that ownership confers access; the tool rejects text containing "private" or "only the owner".
- `examplePayload` is required and MUST be a JSON object, as every document payload is, that satisfies `properties`: every `isRequired` property present, no property outside the list, and each value's JSON kind compatible with its declared type and `allowedValues`.
- `notes` is optional free text for anything that does not fit above, including the access rules the agent is already told to state.
- `AddOrUpdateFlexibleDocumentModel` validates all of the above and returns every violation in one error result, naming the offending property or column. It serializes with Rock's standard JSON settings (camelCase, indented) so the stored text stays readable by a human opening the row. The existing prose guidance in the tool's usage text is replaced by guidance describing these fields.
- `GetFlexibleDocumentModel` returns the typed contract as `documentation` and, for a model that does not parse, the raw text as `documentationText` with an instruction to re-save the model through `AddOrUpdateFlexibleDocumentModel` when the feature is next touched.
- The seeded agent instructions do not change; their "JSON shape, indexed-column meanings, ownership intent, and access rules" sentence already names the contract's sections.

### Content is a JSON object

Decided 2026-12-14. A document's `ContentJson` MUST be a single JSON object, never an array or a bare value, so every payload can carry store keys such as `_modelVersion` and every reader handles one shape. List data goes in a property of the object, such as `{ "items": [ ... ] }`.

- The `[JsonObjectString]` validation attribute on `FlexibleDocument.ContentJson` enforces it. Entity Framework runs it when changes are saved, so every write path (Lava entity commands, REST, the skill, C#) is held to it. Lava reports a failure as a validation error ("ContentJson must be a JSON object, not an array or a single value.") and saves nothing. Malformed JSON also fails this check, before the database's `ISJSON` constraint is reached.
- Empty content keeps its existing rules: `NULL` is a legal empty document, and an empty or whitespace-only string is still refused by the `ISJSON` check constraint in the database, not by entity validation.
- `AddOrUpdateFlexibleDocument` refuses a non-object `contentJson` with a clear message before saving, and `AddOrUpdateFlexibleDocumentModel` refuses an `examplePayloadJson` that is not an object.
- Existing documents are not rewritten. A document saved earlier with array content fails validation on its next save until its content is replaced with an object.

### Lava Application Builder skill

- `AddOrUpdateLavaApplication` loses its `audiences` parameter and `AddOrUpdateLavaEndpoint` loses `definition.audiences`; the audience resolution and `Auth` rigging helpers are removed from the skill. `ResolveAudience` stays as the description-to-role mapper and returns each candidate's `groupIdKey` or `specialRole` (`AllUsers`, `AllAuthenticatedUsers`) for `AddOrUpdateAuthorizationForEntity`.
- Application results carry `EntityTypeIdKey` (Lava Application) and `EndpointEntityTypeIdKey`; endpoint results carry `EndpointIdKey` and `EntityTypeIdKey`. The `readAudiences` and endpoint `audiences` lists are gone; access is read with `ListAuthorizationForEntity`.
- The add result of `AddOrUpdateLavaApplication` MUST state that the application answers 401 to everyone but Rock Administrators and Lava Application Developers until `ExecuteView` rules exist, and name the identifiers and action to pass. An endpoint saved in `EndpointExecute` mode MUST likewise instruct granting `Execute` on the endpoint, noting that administrators are not automatically allowed in that mode.
- The 2026-09-01 audience revision in the Forge Content spec is superseded by this section.

### Model cache

- Add `Rock/Web/Cache/Entities/FlexibleDocumentModelCache.cs`, deriving from `ModelCache<FlexibleDocumentModelCache, FlexibleDocumentModel>`. Follow the existing `DocumentTypeCache`/`NoteTypeCache` shape, including serialization, `SetFromEntity`, and read-only cached metadata. Include `Key`, `Name`, `Description`, `Documentation`, `IsActive`, and `IsSystem` alongside inherited identifiers. Do not store tracked entities, document collections, payloads, counts, or person-specific authorization results in the cache.
- Support the standard identifier lookups and a model-key lookup following existing keyed-cache patterns. Key comparison must agree with the model's database uniqueness rules. Refresh any key lookup state and the standard all-ID list when models are added, changed, or deleted; a lookup miss must not hide a subsequently created model. Keep the list tool's database cursor and live document counts rather than changing its paging contract merely because a cache exists.
- Implement `ICacheable` on `FlexibleDocumentModel`, using the `GetCacheObject`/`UpdateCache` pattern in `NoteType.Logic.cs` and `UpdateCachedEntity`. Invalidation must work for normal saves from any caller, including Lava entity commands, rather than only the new skill. Use Rock's existing cache and bus mechanisms to propagate changes across web-farm nodes. Follow the existing transaction-aware invalidation lifecycle; do not populate shared cache state from uncommitted writes. Raw SQL or bulk operations that bypass that lifecycle must explicitly invalidate affected entries.
- Use the cache for repeated single-model reads and committed parent-authority resolution by `FlexibleDocumentModelId`, including when the navigation property is absent. Cached and database-backed models must make the same authorization decisions. Preserve ordinary document-level authorization checks. For creation or updates within a transaction, use the model resolved in that transaction when needed; never publish an uncommitted model through the shared cache. The Lava modify command resolves the supplied model through this cache before its EDIT check on a new or moved document.
- Continue using Rock authorization rules for each caller, with normal security invalidation after grants or denies change. A warmed model cache must not preserve a revoked permission. Both creation paths reject a missing model. Inactive models are handled as decided on 2026-12-14: only `AddOrUpdateFlexibleDocument` rejects an inactive model, and the Lava modify command deliberately does not check `IsActive`. Agent-written endpoints instead resolve their model with `IsActive == true`, so an inactive model stops the request before any write. The `FlexibleDocumentModelCache.IsActive` remark that documents cannot be created for an inactive model describes this skill rule, not a check in the command. Generic Lava entity queries remain database queries; the cache does not imply that every model query in an endpoint becomes an in-memory lookup, and no new Lava command or filter is introduced.

### Seeding migration

- One HotFix plugin migration, `Rock/Plugin/HotFixes/364_AddFlexibleDocumentBuilderSkill.cs`, with `[MigrationNumber( 364, "20.0" )]` (decided 2026-12-11; it replaces the test plugin migration used while the feature was under test). The minimum version is 20.0 because the 20.0 EF migrations create the agent rows it builds on, and plugin migrations run after the EF migrations.
- It MUST register the skill EntityType explicitly (startup registration runs after migrations), seed the `AISkill` row with a name and description that match the class name split-cased and the class `[Description]` exactly, seed the eight `AISkillTool` rows, add the administrator-only security pair, and attach the skill to both Code Composer agents (`DC44435A-8900-4AB4-9EB3-1756FCC1B355` and `5A2BC280-C12E-4C13-AA1F-D169DB27D3FE`) with an explicit `EnabledTools` list of all eight tool GUIDs. Attaching without `EnabledTools` yields an agent that sees nothing.
- Copy the seeding helpers (`AddOrUpdateCodeAISkill`, `AddOrUpdateCodeAISkillTool`, `AttachSkillToAgent`, `AddAdministratorOnlySecurityForAISkill`) from `202609092134445_AddCodeComposer.cs` into the new migration. Keep them private to that migration; no shared migration-helper refactor is required.
- The Core Administration skill's authorization tools (`ListAuthorizationActionsForEntity`, `ListAuthorizationForEntity`, `AddOrUpdateAuthorizationForEntity`, `DeleteAuthorizationForEntity`) are already seeded and attached to both agents by `202609172157507_AddCodeComposerPage`, so this migration does not repeat that work (revised 2026-09-18; an earlier draft seeded them here). `ListEntityTypes` is not enabled on the agents; the model, application, and endpoint results carry the `EntityTypeIdKey` the authorization tools take, so it is not needed.
- It MUST NOT seed any `FlexibleDocumentModel` rows. Models are created by agents or administrators on demand.
- `Down()` removes the seeded agent attachments, tool rows, skill security rows, skill row, and EntityType row. It never touches document models, their authorization rules, or documents. Instruction rollback follows the conditional hash rule below.

### Agent instructions

- The original migration stores a SHA-256 `SeededInstructionsHash` in each agent's `AdditionalSettingsJson`. The agents are system agents whose instructions cannot be edited through the normal UI, but text may have been changed outside that UI. Follow the existing hash contract: hash the current instructions using the original UTF-8/hex convention, compare with the stored hash, and update only an unchanged, recognized predecessor. Missing or mismatched hashes leave the row untouched; release notes provide the additions for customized installations. Preserve each agent's chat or MCP appendix and unrelated additional settings. Update instructions and their hash together. `Down()` restores the previous text and hash only when the current text and stored hash both match this migration's replacement, leaving later customizations untouched.
- Text changes, applied to the shared body and therefore to both agents:
  - Persona: add "and, when the feature owns data of its own, a Flexible Document model that holds it."
  - Before You Build, defaults: "a Flexible Document model's key is the PascalCase feature name."
  - Build Order step 4 gains a first sub-step: "For non-sensitive custom data with model-wide access, call ListFlexibleDocumentModels and GetFlexibleDocumentModel. Reuse a model only when its contract and its security rules (read with ListAuthorizationForEntity) fit; otherwise create one with AddOrUpdateFlexibleDocumentModel, documenting the JSON shape, indexed-column meanings, ownership intent, and access rules, then secure it with the Core Administration skill: AddOrUpdateAuthorizationForEntity on the model for View and for Edit, allowing the Rock Administration security role first, then the intended security roles in order, and then denying the AllUsers special role. Rock has no administrator bypass, so without that first allow the deny locks administrators out. Do this before writing endpoints. Use an existing secured domain entity when the feature needs private per-person data or domain behavior."
  - Build Order step 4, endpoints: "Endpoints reach documents through the flexibledocument entity commands; follow the Flexible Document Builder skill's guidance for the read, write, and link patterns. Every document records in its ContentJson, as _modelVersion, the model documentation version it was written under: write it on every create and on every update that writes ContentJson, read a missing value as 1, and branch on it when reading documents after the model's documentation version changes."
  - What Done Means: "Documents are secured only by their model. Creating, updating, or deleting a document through a Lava endpoint requires Edit on the model: a create is checked against the model the new document names, and moving a document to another model also requires Edit on the new model. Configure the model's View and Edit rules with the Core Administration skill's authorization tools, configure the endpoint's access separately, tell the user who can therefore submit through a create endpoint, and verify a real submission as one of those people. Check linked-entity operations separately."
  - Reporting: "When the feature has a Flexible Document model, name the model key, who can read its documents and who can create, update, and delete them through Lava, and state that owner and entity links do not confer row-level security."

### Security

Security is type-level only. `FlexibleDocumentModel` is the secured entity; `FlexibleDocument` rows carry no security of their own. A document's `ParentAuthority` is its model, just as a Group Member has its Group as a parent authority, and `FlexibleDocument.IsAuthorized` MUST delegate straight to that model so rules stored against a row or against the FlexibleDocument entity type are never consulted: whoever can perform an action on the model can perform it on every document of that model. (Revised in review on 2026-09-15 to match the design: an earlier draft let ordinary per-row rules participate.) `OwnerPersonAliasId` is descriptive only, and a `RelatedEntity` link does not inherit the target's permissions. The integration MUST NOT promise that assigning an owner or link makes a document private.

1. **New models need explicit authorization.** Global Default allows VIEW, so creating an unsecured model would expose its documents to other authorized entity-query surfaces regardless of the component's audience. The Flexible Document Builder skill writes no rules. The add result MUST tell the agent, naming the model's `EntityTypeIdKey` and `IdKey`, to call the Core Administration skill's `AddOrUpdateAuthorizationForEntity` for View and for Edit: allow the Rock Administration role first, then each intended security role in order, then deny the `AllUsers` special role. Rock has no administrator bypass for a model: the model's own rules are read before Global Default, so a deny on `AllUsers` without that first allow locks administrators out. The add result names the Rock Administration role's `groupIdKey`, found by its system Guid (`SystemGuid.Group.GROUP_ADMINISTRATORS`), not by name. Until the model has rules of its own, administrators have access through Global Default. The agent instructions and the skill's usage text repeat that a new model must be secured before any endpoint is written, that `AllUsers` must never be allowed Edit, and that allowing `AllUsers` View must come from the user. Ordinary property updates never touch permissions. Access is read with `ListAuthorizationForEntity` using the same identifiers; model results do not duplicate it.
2. **Creates and moves through the entity command are authorized by the model.** For a new document the command reads the supplied `FlexibleDocumentModelId` before its security check, refuses a missing id or an id that names no model, and requires EDIT on that model. `AddOrUpdateFlexibleDocument` likewise resolves the model from `modelKey` before checking EDIT. Updates and deletes through the command authorize the loaded document, which delegates to its model; an update that supplies a different `FlexibleDocumentModelId` also requires EDIT on the new model. Rights on one model therefore never grant rights on another, and a grant on the FlexibleDocument entity type never substitutes for the model's rules. Keep each endpoint's intended model fixed on the server and validate referenced targets.
3. **Endpoint execution and entity authorization are separate.** Configure creation, update, and deletion endpoints for their intended audience, using `EndpointExecute` when their audience differs from the application's read audience. Updates and deletes are authorized through the loaded document's model. `ApplicationEdit`/`ExecuteEdit` and `EndpointExecute` are endpoint access mechanisms, not substitutes for model permissions. `RelatedEntity` authorization remains separate: document-only creation requires no relationship grant, while an endpoint maintaining links must also establish the caller's rights to those operations. Do not silently grant global relationship-edit permissions or disable security to make a linked workflow work. If those rights are unavailable, report the link-specific limitation before building that workflow; it is not a restriction on creating documents generally.
4. **Skill access remains administrator-only.** Model grants do not expose the skill to other people. The skill additionally checks entity permissions, including EDIT on the resolved model before adding a document. Model write/delete tools also enforce administrator access themselves.

- `securityenabled:'false'` MUST NOT appear in authored endpoints or recommended examples. Keep authorization enabled and validate the requested operation and references on the server.
- No PII, financial data, credentials, or payloads requiring row-level access control belong in `ContentJson` or indexed columns. Components must parse and validate JSON as data, encode displayed values, and never execute payload strings as Lava, HTML, or script. Sensitive information must not be moved into names or relationship notes to evade this restriction.

### Runtime authorization through the entity commands

- `RockEntityDeleteBlock` is not changed: it authorizes the loaded document, whose `IsAuthorized` delegates to its model.
- `RockEntityModifyBlock` has a FlexibleDocument-only check (`GetFlexibleDocumentAuthorizationErrorMessage`) that replaces its generic EDIT check when security is enabled. Before any property is applied it reads the supplied `FlexibleDocumentModelId`. Only an integer id is accepted, because the command converts property values with `Convert.ChangeType` and never accepted a Guid or IdKey for a foreign key.
  - Create: a missing or non-integer id is refused with "A FlexibleDocumentModelId property is required to add a flexible document."; an id with no matching model is refused with "Could not find the flexible document model with the id of 'N'."; otherwise EDIT is checked on a stand-in document under that model, so the model's `ParentAuthority` rules decide.
  - Update: EDIT on the stored model is required as before. When the supplied `FlexibleDocumentModelId` differs from the stored one, the new model must exist and the person must hold EDIT on it too.
  - Every other entity type keeps the generic check, so a create of another parented entity (Connection Request, Step, Group Member) is still decided before its parent is known.
- Consequently an endpoint that creates documents is callable by the people who hold EDIT on the model it writes to, in addition to endpoint access; an endpoint that updates or deletes documents is governed by the document's model. Endpoints must never reach for `securityenabled:'false'`.
- Existing-document updates through the skill reject a change of `FlexibleDocumentModelId`. The entity command allows a move only to a model the person can edit, and the skill's guidance still tells the agent never to write that property on an update.
- Regression coverage (`FlexibleDocumentModifyCommandTests`): model-authorized update, refusal without model EDIT, a FlexibleDocument entity-type grant not bypassing the model, create allowed with model EDIT and no Global Default EDIT, create refused without model EDIT, create refused with a missing or unknown model id, a move to a model without EDIT refused, an unchanged model id allowed, and a non-administrator's Campus create still refused by the generic check.

### Knowledge base dependency (outside this repository)

- The agents refuse a write endpoint without property evidence from the version-matching data-model topic on knowledge.rockrms.com. Publishing and retrieving the following v20 material is a release prerequisite, to be verified against the live knowledge base during implementation:
  - A Playbook, "store-custom-data", that routes a stateful feature to `ListFlexibleDocumentModels` and the model-first build order.
  - A Contract covering both entities: columns, JSON object or SQL NULL acceptance, indexed-column meanings, atomic primary-link maintenance and deletion, model View and Edit rules authored with the authorization tools, type-level-only security (rows and the document entity type carry no rules of their own), and the entity-command behavior: creates authorized against the supplied model, updates and deletes authorized by the document's model, and a move to another model also requiring EDIT on the new model.
  - Data-model articles for `FlexibleDocumentModel` and `FlexibleDocument` in the versioned schema topic.
- Implementation MUST deliver the Playbook, Contract, and schema-article content to the coding guide repository and coordinate publication with its owner. Do not mark this integration ready to ship until both Code Composer agents can retrieve the version-matching articles through their configured knowledge tools and satisfy property evidence for both documents and `RelatedEntity`. Drafting or publishing those articles is implementation work; this spec defines their required content.

## Design

### The shape

```mermaid
flowchart LR
    Agent[Code Composer agent] -->|AddOrUpdateFlexibleDocumentModel| Model[FlexibleDocumentModel]
    Agent -->|AddOrUpdateFlexibleDocument| Doc[FlexibleDocument]
    Agent -->|AddOrUpdateLavaEndpoint| Endpoint[Lava endpoint]
    Agent -->|AddOrUpdateForgeContent| Component[Forge component]
    Component -->|useLavaApp.invoke| Endpoint
    Endpoint -->|flexibledocument / modifyflexibledocument| Doc
    Doc -->|RelatedEntity FLEXIBLE-DOCUMENT-PRIMARY| Entity[Person, Group, ...]
    Model -. ParentAuthority .-> Doc
```

The agent touches the store twice: once to define the model (and optionally seed documents), and once through the endpoints it writes. Everything at page-view time is ordinary Lava.

### Entity-command patterns the skill teaches

The entity commands register automatically for every `Rock.Model` entity with a friendly name, so `flexibledocument`, `flexibledocumentmodel` and `relatedentity` already exist. The skill's `[AgentUsage]` lines teach the following patterns and their preconditions together. These are template fragments, not complete endpoints: author and verify the model lookup, operation authorization, reference validation, and response contract before saving an endpoint.

Read example for a shared project checklist whose documentation assigns `IndexedInteger1` to a project number. `modelId` must already be resolved from the fixed model key and authorized; a missing, inactive, or inaccessible model must terminate the request before this fragment. Parse client values before interpolation; reject missing, non-integer, out-of-range, or non-positive project numbers. The example returns a page and an explicit continuation flag:

```liquid
{% assign projectNumberText = Body.projectNumber | ToString %}
{% assign offsetText = Body.offset | ToString %}
{% assign isProjectNumberFormatValid = projectNumberText | RegExMatch:'^[0-9]{1,10}$' %}
{% assign isOffsetFormatValid = offsetText | RegExMatch:'^[0-9]{1,10}$' %}
{% if isProjectNumberFormatValid == false or isOffsetFormatValid == false %}
  { "error": "A positive integer projectNumber and a non-negative integer offset are required." }
{% else %}
  {% assign projectNumber = projectNumberText | AsDecimal %}
  {% assign offset = offsetText | AsDecimal %}
  {% if projectNumber <= 0 or projectNumber > 2147483647 or offset > 2147483647 %}
    { "error": "projectNumber and offset must fit in a 32-bit integer." }
  {% else %}
  {% assign projectNumber = projectNumber | AsInteger %}
  {% assign offset = offset | AsInteger %}
  {% flexibledocument where:'FlexibleDocumentModelId == {{ modelId }} && IndexedInteger1 == {{ projectNumber }} && IsActive == true' sort:'Id' offset:'{{ offset }}' limit:'51' %}
  {
    "items": [{% for doc in flexibledocumentItems limit:50 %}
      {% assign content = doc.ContentJson | FromJSON %}
      { "idKey": {{ doc.IdKey | ToJSON }}, "name": {{ doc.Name | ToJSON }}, "status": {{ content.status | ToJSON }} }{% unless forloop.last %},{% endunless %}
    {% endfor %}],
    "hasMore": {% if flexibledocumentItems.size > 50 %}true{% else %}false{% endif %},
    "nextOffset": {{ offset | Plus:50 }}
  }
  {% endflexibledocument %}
  {% endif %}
{% endif %}
```

Create example with a primary Group link. Before entering the transaction, resolve the fixed model key and entity type identifiers on the server, validate `projectNumber`, `name`, and the allowed status values, and resolve/authorize `targetGroupId` from the submitted group identifier. `modelId`, `projectNumber`, `targetGroupId`, `flexibleDocumentEntityTypeId`, and `groupEntityTypeId` below are validated server-side integers, never raw request strings. This endpoint enables `RockEntity` and `RockEntityModify`. Its caller needs endpoint access, EDIT on the model named by `modelId` (the command checks the supplied `FlexibleDocumentModelId` before saving), and the separate permission to create the `RelatedEntity` link. For a document without a primary link, omit the `modifyrelatedentity` block and its target setup; no relationship permission is then needed.

Build an object payload with `ToJSON` on each value. Use the existing `dbtransaction` block for both writes, distinct result names, and emit the final response only after checking the transaction result:

```liquid
{% capture json %}{ "status": {{ Body.status | ToJSON }}, "_modelVersion": 1 }{% endcapture %}
{% dbtransaction %}
  {% modifyflexibledocument id:'0' return:'documentResult' %}
    [[ property name:'FlexibleDocumentModelId' ]]{{ modelId }}[[ endproperty ]]
    [[ property name:'Name' ]]{{ Body.name }}[[ endproperty ]]
    [[ property name:'ContentJson' ]]{{ json }}[[ endproperty ]]
    [[ property name:'IndexedInteger1' ]]{{ projectNumber }}[[ endproperty ]]
    [[ property name:'IndexedDate1' ]]{{ 'Now' | Date:'s' }}[[ endproperty ]]
  {% endmodifyflexibledocument %}
  {% if documentResult.Success %}
    {% modifyrelatedentity id:'0' return:'linkResult' %}
      [[ property name:'SourceEntityTypeId' ]]{{ flexibleDocumentEntityTypeId }}[[ endproperty ]]
      [[ property name:'SourceEntityId' ]]{{ documentResult.FlexibleDocument.Id }}[[ endproperty ]]
      [[ property name:'TargetEntityTypeId' ]]{{ groupEntityTypeId }}[[ endproperty ]]
      [[ property name:'TargetEntityId' ]]{{ targetGroupId }}[[ endproperty ]]
      [[ property name:'PurposeKey' ]]FLEXIBLE-DOCUMENT-PRIMARY[[ endproperty ]]
    {% endmodifyrelatedentity %}
  {% endif %}
{% enddbtransaction %}
{% if TransactionResult.Success %}
  { "idKey": {{ documentResult.FlexibleDocument.IdKey | ToJSON }} }
{% else %}
  { "error": "The document and its link could not be saved." }
{% endif %}
```

Rules the guidance states:

- Resolve the model id once at the top of the template from a fixed feature key, for example `{% flexibledocumentmodel where:'Key == "ProjectChecklist" && IsActive == true' %}`. Reject a missing or inaccessible model; never hardcode an integer or accept the target model from the client. On writes, verify model EDIT in addition to the model lookup's VIEW check.
- Parse and validate numeric inputs before inserting them into `where:`. `AsInteger` alone is insufficient: it casts a decimal, so it can truncate fractions or throw on overflow. Check integer syntax and range before conversion, as above. Never interpolate a raw request string into a predicate. A filter is not authorization: a group or owner filter does not create row-level privacy. Resolve referenced entities and check operation-specific permissions on the server.
- Put custom payload values used for filtering in the five indexed columns; ordinary model, owner, and category columns remain usable filters. Do not depend on querying inside `ContentJson` from Lava. Each model's documentation assigns meanings to the available slots.
- Build `ContentJson` with `ToJSON` on each value, never by string concatenation of user input.
- A document that belongs to another entity has exactly one `FLEXIBLE-DOCUMENT-PRIMARY` link. Further links use documented purpose keys. The create fragment is not an update pattern: updates must load the document, verify its model, and modify the existing primary relationship by its identifier. Do not run an unconditional `modifyrelatedentity id:'0'` when updating a document. Relationship replacement, removal, and document deletion must use one transaction, check every command result, and clean incoming and outgoing links before deleting the document. Enable `RockEntityDelete` when required. Reject ambiguous duplicate primary links rather than adding another. Concurrent changes must preserve the invariant; verify the chosen transaction behavior during implementation.
- A document endpoint must not attempt to create, change, or delete a relationship unless its separate authorization requirements have been established. It must never write `FlexibleDocumentModelId` to move an existing document. Both document-only creates and updates are supported for the intended non-administrator audience with model EDIT.
- Bound read responses with a documented paging contract; do not silently rely on the entity command's default 1,000-row limit. The sample's offset paging is suitable for a simple list, not a stable snapshot during concurrent deletions; a component must tolerate list changes and refresh after writes.
- The component checks transport `isSuccess` and the endpoint's `error` field before treating a write as successful. A retry of an update must not duplicate its primary link. Creation has no request-idempotency key in this scope: prevent duplicate submissions and reconcile an uncertain result before retrying a create.

### Documentation contract and the Reference view

The contract's fields are chosen so the model detail mockup ([Related](#related)) renders from model columns plus the parsed contract, with nothing derived from prose. The block itself is future work; this table is the reason each field exists.

| Reference view element | Source |
|---|---|
| Name, key with copy, description, Active badge | `Name`, `Key`, `Description`, `IsActive` columns |
| Document count and active/inactive split | Live `FlexibleDocument` counts by `FlexibleDocumentModelId` |
| Properties list: name, type (`string`, `boolean`, `string[]`), required or optional, one-line description | `properties` |
| Indexed marker on a property | Any `indexedColumns` entry whose `property` names it |
| "N fields" footer | `properties.Count` |
| Example Payload with copy | `examplePayload` |
| Links table: purpose and target entity type | `links`; a document detail view resolves the actual `RelatedEntity` targets |
| Indexed Columns table: column and meaning, "unused" for absent slots | `indexedColumns` |
| Ownership note | `ownership` |

A model whose `GetDocumentation()` returns `null` renders `Documentation` as preformatted text in place of the Properties and later sections, with a hint that re-saving the model through the skill produces the structured view.

### Skill internals

- Reads use `AgentRequestContext.RockContext`; writes create their own context and pass it to `AgentToolHelper`, following the tool conventions. Keep all validation, writes, and transaction operations for a mutation on that context. Use the helper for entity resolution (`GetRequiredEntity<T>` with `checkSecurity: true`), error accumulation, and cursor paging (`CursorPaginator<FlexibleDocument>` with the person constructor, so pages are security filtered while filling).
- Single-model reads use `FlexibleDocumentModelCache` where transaction-local state is not required. Mutations resolve writable entities in their own RockContext; never modify a cached object as a substitute for saving an entity.
- `ListFlexibleDocuments` uses `FlexibleDocumentService.GetByModelKey` and applies indexed-column filters as `IQueryable` predicates. Its result omits `ContentJson`; `GetFlexibleDocument` returns it. The existing entity paginator materializes entities for authorization, so this is a response-size guarantee, not a claim that SQL never fetches `ContentJson`. Parent authorization uses the model cache for committed models without requiring a lazy-loaded model for every document. Both list tools use stable ordering ending in the unique `Id` tiebreaker.
- Results derive `EntityResultBase` and populate `Guid`. `Get` results include the model key so the model can chain forward without a second call.
- Errors chain forward: an unknown `modelKey` returns the error plus `.WithInstructions( $"Call {nameof( ListFlexibleDocumentModels )} to see the available models." )`.

## Open Questions

None. Parent-based creation authorization, model caching, and keeping migration helpers local are settled in Decisions taken and specified above.

## Verification Steps

1. Rock starts; the skill appears under AI Skills with eight tools whose descriptions survive a restart. Both Code Composer agents expose all eight to administrators over their intended chat/MCP surfaces. Non-administrators cannot access the skill even when granted model EDIT.
2. As an administrator, request a maintenance-request form that a named staff role may read and submit to. Verify model discovery, compatible reuse or creation with non-empty documentation, that the agent secures the model with `AddOrUpdateAuthorizationForEntity` (View and Edit allow rules for the Rock Administration role and then the staff role, followed by an AllUsers deny), that an administrator can still read and edit the model's documents afterwards, before writing endpoints, endpoint creation, and component placement. As an intended non-administrator, complete a real create/read/update/delete cycle through the component, and confirm a person without EDIT on the model is refused by the create endpoint. Test the exact saved calls, parameter locations, and JSON responses. Both agents must retrieve the published v20 knowledge articles before authoring writes.
3. Model creation without documentation fails without leaving a model. A new model's add result names its `entityTypeIdKey` and `idKey` and instructs securing it; `ListAuthorizationForEntity` on a fresh model shows only inherited rules. Adding a duplicate key returns a useful conflict and leaves the original unchanged. Updates preserve omitted values and never change permissions. System-model edits/deletes are refused.
    - Documentation contract: a property with an unknown `type`, a duplicate name, an `indexedColumns` key outside the five columns, an indexed `property` that names no property, a `targetEntityType` that is not an `EntityType`, an `examplePayload` missing a required property or carrying an extra one, and `ownership` text claiming privacy are each rejected in one combined error that names the offender. A valid contract round-trips through `GetFlexibleDocumentModel` unchanged, the stored column is indented camelCase JSON, and `GetDocumentation()` returns `null` for the pre-revision prose CVE model without throwing.
4. Malformed JSON, arrays, and scalar JSON are rejected before saving, by the skill and by entity validation on every other write path (a Lava create with an array ContentJson returns a validation error); objects and explicit SQL NULL succeed when consistent with the model contract. Invalid lengths, references, and categories produce actionable errors. Verify omission versus clear for nullable fields and rejection of an attempted model change.
5. After the View rules are in place, a non-administrator outside the allowed roles cannot read the model's documents even from another entity-query surface. An intended reader can read the shared rows; owner and primary-link targets do not add privacy. Verify paging beyond the first page and beyond 1,000 rows without silent truncation.
6. Give a non-administrator VIEW/EDIT on Maintenance Requests and endpoint access, with no Global Default EDIT grant. Updating and deleting documents of that model through the command succeeds; updating a document of another model fails and writes nothing; a grant on the FlexibleDocument entity type does not change either outcome. Creating through the command under that model succeeds for that person; creating under another model, or with a missing or unknown model id, is refused and writes nothing; moving a document to a model they cannot edit is refused. Remove endpoint access or model EDIT independently and verify failure. Test linked workflows separately against `RelatedEntity` authorization, with no partial write on denial.
7. Missing, malformed, overflowing, and predicate-containing numeric inputs produce validation errors, never a broadened query. Unknown, inactive, inaccessible, and mismatched target references fail before any write. Rendered payload text cannot execute HTML, script, or Lava.
8. Force link creation to fail after the document save: the transaction leaves neither row. Repeating a link update creates no duplicate; replacement and clear work; concurrent link changes preserve at most one primary link. Skill and runtime document deletion remove incoming and outgoing links atomically. Failed cleanup rolls back the entire delete.
9. Deleting a model with documents, including inactive documents, refuses and names the count; deleting an empty non-system model succeeds and cleans its authorization state.
10. Migration tests cover both unmodified agents, externally edited instructions, and missing hashes. Successful upgrades update text and hash together, preserving each appendix and unrelated settings; customized rows remain untouched. `Down()` removes the seeded skill records and conditionally restores untouched instructions/hash, preserving models, documents, model permissions, and later instruction changes.
11. Focused entity-command regressions confirm that creates, updates, and moves through the command are authorized by the model, that an entity-type grant does not bypass it, and that other entity types keep the generic check (see [Runtime authorization through the entity commands](#runtime-authorization-through-the-entity-commands)).
12. Warm the model cache, then add, edit, deactivate, and delete models through both the skill and normal entity saves. Verify identifier/key lookups, documentation, active state, and list membership refresh without a restart, including a previously missing key. Verify propagation through the existing web-farm invalidation mechanism and that rollback does not expose uncommitted metadata. Cached and database-backed authorization agree, including a document with no model navigation loaded; revoking VIEW or EDIT takes effect with the model cache already warm. Repeated single-model and parent-authority lookups reuse cached metadata while document counts remain current after document writes.

## Out of Scope

- Admin UI blocks for models and documents, including the model Reference view the documentation contract is shaped for.
- Converting existing prose documentation to the structured contract. Models written before this revision are re-saved through the skill when their feature is next touched.
- A database constraint on `Documentation`. See Considered but Rejected.
- The `ExpireDateTime` cleanup job.
- A REST surface. `CodeGenerateRestEndpoint.ReadOnly` remains the first step if one is wanted later.
- Version history of `ContentJson`.
- Seeded starter models such as `AgentMemory`.
- Private per-person data and new per-document authorization tooling or ownership-based rules.
- Document payload caching and generic changes to parent-authority resolution for unrelated entity types.
- Promoting the migration's private seeding helpers into shared infrastructure.

## Considered but Rejected

### A dedicated Lava command or filter for documents
Rejected for now. `{% flexibledocument %}` and `{% modifyflexibledocument %}` already exist, respect entity security, and are what the Lava application skill teaches for every other entity. A purpose-built command would be a second thing to document and a second security path to audit. Revisit if the two-command link pattern proves too error prone for the models.

### Provenance stamping, as the Lava application skill does
Rejected in review on 2026-09-15. Keep the no-stamp decision, but model keys can collide and shared contracts can be damaged by an incompatible edit. Model creation therefore refuses duplicate keys, updates require an explicit model identifier, and reuse requires inspection of documentation and permissions. Entity authorization governs who may write; it does not establish compatibility with existing consumers.

### Audience parameters on the authoring tools and a shared audience helper
Rejected in review on 2026-09-15. A first implementation gave `AddOrUpdateFlexibleDocumentModel` `audiences` and `editAudiences` parameters and extracted the Lava Application Builder skill's audience resolution and rigging into a shared `AudienceHelper`. That duplicated an authorization surface Rock's agents already have: the Core Administration skill's `AddOrUpdateAuthorizationForEntity`, `ListAuthorizationForEntity`, and related tools. The same review removed the Lava skill's own `audiences` parameters, which had not shipped. Security for models, applications, and endpoints is authored with those tools; the authoring skills only tell the agent what to secure and with which identifiers.

### Agents write documents only, administrators define models
Rejected. Requiring an administrator to pre-create models through a UI that does not exist yet would leave the feature unusable at launch, and the model's `Documentation` is exactly the artifact an agent is well placed to write.

### Editing `202609092134445_AddCodeComposer` in place
Rejected. Alpha tags exist, so the migration has been applied to real databases and editing it would leave those databases without the new seeding.

### Leave model documentation as free-form prose
Rejected on 2026-09-18. The first CVE test model came back as a single paragraph with the properties, indexed columns, ownership, and access rules run together. A block cannot draw a properties table or an indexed-column grid from that, and two agents given the same instructions produce two layouts. Structuring the contract at the one place it is written costs nothing at the database and makes the Reference view a straight render.

### An `ISJSON` check constraint or a separate `DocumentationJson` column
Rejected on 2026-09-18. A constraint would reject the existing prose rows and any model created outside the skill with plain text, and the column is still meant to be readable by a human opening the row. A second column is a schema change on an entity that shipped in 20.0 for a separation the contract's `notes` field already provides. Enforcement lives in the skill; a constraint can be added later once every model has been converted.

### `securityenabled:'false'` on write endpoints to bypass the entity command's authorization
Rejected. It removes the entity command's authorization check and would require a separately designed security path. This integration keeps that check enabled. Endpoint audiences and server-side reference checks remain necessary even with entity security enabled; neither ownership fields nor client-side filters provide row-level authorization.

## Related

- [260818-flexible-document-store.md](completed/core/260818-flexible-document-store.md), the plumbing this spec integrates; this spec addresses its deferred Code Composer integration.
- [260814-forge-content-components.md](completed/cms/260814-forge-content-components.md), layers 6, 7, and 9 define the skill shape, seeding, and agent conventions followed here.
- [260807-ai-agent-tool-conventions.md](260807-ai-agent-tool-conventions.md), active; tool naming, identifiers, paging, and cross-cutting rules.
- `Rock.Migrations/Migrations/Version 20.0/Version 20.0/202609092134445_AddCodeComposer.cs`, source of the seeding helpers and the instruction text the new migration compares against.
- `Rock/Lava/Blocks/RockEntityBlock.cs`, `Rock/Lava/Blocks/RockEntityModifyBlock.cs`, `Rock/Lava/Blocks/DbTransaction.cs`, the runtime data path and transaction behavior.
- `Rock/Model/Group/GroupMember/GroupMember.Logic.cs`, the parent-based operation authorization pattern, including Group Member's Group-specific `MANAGE_MEMBERS` fallback.
- `Rock/Web/Cache/Entities/DocumentTypeCache.cs`, `Rock/Model/Core/NoteType/NoteType.Logic.cs`, and [Cache Invalidation](../docs/core/cache-invalidation.md), the model-cache shape and normal invalidation lifecycle.
- knowledge.rockrms.com v20 coding guide, a publication and retrieval dependency to verify before release.
- [FlexibleDocumentModel UI Mockups](https://claude.ai/design/p/d69320b0-fd1d-4d5f-b43b-21b37c45317d?via=share&file=Rock+Canvas.dc.html), Claude Design canvas read on 2026-09-18 and treated as the target for the documentation contract's fields. Its Links table shows a specific document's resolved targets; the model-level view uses purpose and target entity type instead, as noted in Design.
