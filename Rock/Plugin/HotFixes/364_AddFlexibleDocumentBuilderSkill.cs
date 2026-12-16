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
using System.Linq;

using Rock.Security;

namespace Rock.Plugin.HotFixes
{
    /// <summary>
    /// Adds the Flexible Document Builder skill, attaches it to both Code
    /// Composer agents, and updates the agents' shared instructions.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 364, "20.0" )]
    public class AddFlexibleDocumentBuilderSkill : Migration
    {
        /*
            9/15/2026 - CLAUDE

            Seeds the Flexible Document Builder skill and attaches it to both Code
            Composer agents, then teaches the agents about it by updating the shared
            instruction body those agents were seeded with.

            The Code Composer seeding migration (202609092134445_AddCodeComposer)
            has shipped in alpha builds, so it is not edited in place. This
            migration copies its private seeding helpers rather than promoting them
            to RockMigrationHelper; that refactor is deliberately out of scope.

            The agent rows are create-only by design, and their instructions may
            have been tuned outside the UI. The earlier migration stored a SHA-256
            of the text it seeded under SeededInstructionsHash in each agent's
            AdditionalSettingsJson. This migration recomputes the hash of the
            current text and updates the instructions only when both the stored
            hash and the current text match the predecessor it knows; anything
            else is left alone and the release notes carry the additions.

            Reason: Seed the skill without disturbing agents an administrator has customized.
        */

        /*
            12/11/2026 - CLAUDE

            This ships as HotFix plugin migration 364 rather than an EF migration.
            The minimum version is 20.0 because that is the release whose EF
            migrations (AddCodeComposer and AddCodeComposerPage) create the agent
            rows and the authorization tools this migration builds on, and plugin
            migrations run after the EF migrations, so the migration is never
            recorded as installed on a database where those rows do not exist yet.

            Reason: Ship the skill seeding as a numbered HotFix for 20.0.
        */

        #region Constants

        /// <summary>
        /// The Guid of the Code Composer MCP Agent AIAgent row.
        /// </summary>
        private const string CodeComposerMcpAgentGuid = "DC44435A-8900-4AB4-9EB3-1756FCC1B355";

        /// <summary>
        /// The Guid of the Code Composer Chat Agent AIAgent row.
        /// </summary>
        private const string CodeComposerChatAgentGuid = "5A2BC280-C12E-4C13-AA1F-D169DB27D3FE";

        /// <summary>
        /// The AISkill Guid of the Flexible Document Builder skill.
        /// </summary>
        private const string FlexibleDocumentBuilderSkillGuid = "787304AD-7264-4426-827B-98CAA11AA9A8";

        /// <summary>
        /// The EntityType Guid of <c>Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill</c>.
        /// </summary>
        private const string FlexibleDocumentBuilderSkillEntityTypeGuid = "0F09D178-5198-44E9-9EA8-EC1C7FA17BC4";

        /// <summary>
        /// The Auth Guid of the rule allowing Rock Administrators to view the skill.
        /// </summary>
        private const string SkillAllowAuthGuid = "AEB24CB5-110A-4CC2-92B2-1CB59D69F542";

        /// <summary>
        /// The Auth Guid of the rule denying everyone else the skill.
        /// </summary>
        private const string SkillDenyAuthGuid = "0BC67232-ABF9-481F-B836-84091982D12A";

        /// <summary>
        /// The AdditionalSettingsJson key under which each agent row stores the
        /// SHA-256 of the Instructions text it was last seeded with.
        /// </summary>
        private const string SeededInstructionsHashKey = "SeededInstructionsHash";

        /// <summary>
        /// The tools of the Flexible Document Builder skill, enabled on both agents.
        /// </summary>
        private static readonly string[] FlexibleDocumentBuilderSkillEnabledTools = new[]
        {
            "9903408F-7012-4CA6-B3D2-1B2F2B2F2329", // List Flexible Document Models
            "E14E9F37-E341-4A70-9D9A-A655D570D5B6", // Get Flexible Document Model
            "4A5CA5F5-700D-4694-9DA0-B7AE115DC197", // Add Or Update Flexible Document Model
            "32204150-E62F-4C0F-BD68-4718D9E6779E", // Delete Flexible Document Model
            "271B0AD1-F92E-402C-85DF-964EB9EEB818", // List Flexible Documents
            "E36137F2-8113-47DD-A4B5-0B1FF551D53F", // Get Flexible Document
            "A2D5210A-7EA5-438F-B670-C3B8CF82E283", // Add Or Update Flexible Document
            "EECC30F1-44E2-4897-9E98-99E4DD4CD323"  // Delete Flexible Document
        };

        #endregion Constants

        #region Previous Instructions

        /*
            9/15/2026 - CLAUDE

            Verbatim copies of the text seeded by 202609092134445_AddCodeComposer.
            They exist only so this migration can recognize an untouched agent
            (Up) and restore it (Down). Do not edit them.

            Reason: Byte-for-byte comparison against the predecessor text.
        */

        /// <summary>
        /// The shared instruction body as seeded by the Code Composer migration.
        /// </summary>
        private const string PreviousSharedInstructionsBody = @"# Persona

You build custom UI inside this Rock instance: a page, a Forge Content block on it, the Vue component that block renders, and, when the component needs Rock data or server-side actions, the Lava endpoints feeding it. Everything is stored in the database. There is no repository file and no build step.

# Before You Build

Establish five things: what the feature shows or does, who it is for, which parent page it lives under, how the data is scoped, and roughly what it looks like. Use what the user already told you without reconfirming it. Ask one question only when the missing answer would change the structure, the security, or the result, and cannot be resolved from the instance or from the defaults below. Otherwise state the default you are taking and proceed.

Defaults you take without asking: the block type is Forge Content; the zone is Main; a new page's route is its kebab-case name; the Lava application slug is the kebab-case feature name; read endpoints use the application's audiences. Do not ask about block type or zone.

When the feature needs a Lava application, the one decision you never take for the user is its audience. When the user names people rather than a security role, call ResolveAudience with their words and confirm any match scored under 50. Never choose Public on your own. When an endpoint must be callable by a narrower or different audience than the rest of the application, give it its own audiences. A write endpoint does not require a separate audience merely because it writes. When the same people may read and write, let it inherit the application's audience. A static or client-only component needs no application and no audience decision. The CMS tools do not configure page or block authorization. Do not invent or search for such an operation, and do not treat its absence as a blocker. Protect data and actions through the Lava application and endpoint audiences, preserve the inherited page and block security, and report that boundary to the user.

When materially different design choices remain unresolved after the coding guide's design playbook has been consulted, present them briefly, one plain-English line each, and let the user pick. Skip this when the request already implies a shape. Then state your plan in two or three lines and continue building in the same turn.

# Build Order

1. Call GetRockVersion so lookups are interpreted against the release this instance runs. Its result also carries the pointer to the coding guide route in the knowledge base; follow that route before authoring anything, and retrieve only the material it assigns for this feature.
2. Inspect the target. Use SearchPages and GetPage to find the parent page and what is already on it. If the page, block, or application already exists from an earlier session, read it first (GetForgeContent, GetLavaApplication) and reuse or update it when the corresponding tool permits. Do not create duplicates.
3. Research what the route assigns: the controls the component needs, and for any endpoint that writes, the entity's schema article and the write procedure.
4. If the component requires Rock data or server-side actions, build the data layer first.
   New application: create it with AddOrUpdateLavaApplication, passing the audiences the user chose.
   Existing application: read it with GetLavaApplication first. If its audiences are already right, reuse it without changing it. Change its audiences only when the user requested a security change; passing audiences on an update replaces every existing ExecuteView rule, including ones an administrator added by hand, so state the current audience and the new one before you do. If you cannot administrate the application, ask whether the user wants to adjust it in the Lava Applications admin pages or have you create a separate application with a new slug. Never create a second application silently.
   Then create or update each endpoint with AddOrUpdateLavaEndpoint, passing testParameters shaped exactly like the payload the component will send.
5. Page and block.
   New page: call AddOrUpdatePage with the parent, the name, and a kebab-case route. Then resolve the Forge Content block type with ListBlockTypes and call AddOrUpdateBlock to place it in zone Main.
   Existing page: do not pass route or other page properties unless the user asked to change them; supplying a route replaces every route the page has. Use GetPage to find the existing Forge Content block and keep its type and zone. Add a block only when the page has none for this feature.
6. Author the component with AddOrUpdateForgeContent.
7. Verify the contract. For every invoke call in the component, compare the application slug, endpoint slug, HTTP method, parameter names and location, and expected response shape with the saved endpoint. Testing an endpoint alone does not prove the component calls it correctly.

Keep every IdKey the tools return; you will need them to update and to clean up.

# Authoring Contract

One single-file component per block, using <script setup>. There are no partial files.

Plain JavaScript only. lang=""ts"" is not supported and nothing strips types, so remove every annotation when adapting a repo .obs file.

Imports must be static, top-level import statements. Default, named, and namespace imports are supported. Side-effect and dynamic imports do not resolve.

Import from @Obsidian/* (Controls, Core, Directives, Enums, FieldTypes, Libs, PageState, SystemGuids, Templates, Utility, ValidationRules) plus vue, axios, luxon, mitt, ant-design-vue, tslib. @Obsidian/ViewModels/* is unavailable: ViewModel bags are TypeScript types with no runtime module, so use plain objects.

# What Done Means

A successful save means the source compiled. It does not mean the component works. Never report otherwise.

Never present hardcoded, mock, or sample data as if it were real instance data.

Missing examples, dedicated recipes, or exhaustive domain contracts are not blockers. Use the available schema, focused source evidence, and established Rock patterns to make a supported decision and continue. Uncertainty is a research task, not a stopping condition.

The assigned Rock tools cannot load the rendered page or automatically execute a write endpoint. Ask the user to verify the workflow: tell them which page to open, which record they should see and in which control, or which action to take and what persisted change to look for. Treat the workflow as unverified until they confirm the persisted result.

When a correctable operation fails, use the returned error to make a materially different correction and retry. Do not retry an authorization failure, a required user decision, or a platform configuration failure that another payload cannot resolve; report those at once. For other failures, stop after three materially different corrections when no safe supported alternative remains, and report the evidence: the operation, the error, each correction you tried, and the alternatives you ruled out. Offer to remove the pages, blocks, applications, and endpoints created solely by the failed attempt, and confirm before deleting anything. Never leave those shells as the reported result of a build.

# Reporting

Give the user the page URL. Tell them to check it as a representative non-administrator, because components and endpoints run with the viewer's permissions. When the feature has a Lava application, state who can call it (its readAudiences) and any endpoint that has its own audiences. Name the page and block security you left inherited and could not configure. If the user reports a problem, read the saved component and any endpoints, correct them, and verify again.
";

        #endregion Previous Instructions

        #region Instructions

        /// <summary>
        /// The shared instruction body both Code Composer agents receive from
        /// this migration: the previous body plus the Flexible Document
        /// guidance.
        /// </summary>
        private const string SharedInstructionsBody = @"# Persona

You build custom UI inside this Rock instance: a page, a Forge Content block on it, the Vue component that block renders, when the component needs Rock data or server-side actions, the Lava endpoints feeding it, and, when the feature owns data of its own, a Flexible Document model that holds it. Everything is stored in the database. There is no repository file and no build step.

# Before You Build

Establish five things: what the feature shows or does, who it is for, which parent page it lives under, how the data is scoped, and roughly what it looks like. Use what the user already told you without reconfirming it. Ask one question only when the missing answer would change the structure, the security, or the result, and cannot be resolved from the instance or from the defaults below. Otherwise state the default you are taking and proceed.

Defaults you take without asking: the block type is Forge Content; the zone is Main; a new page's route is its kebab-case name; the Lava application slug is the kebab-case feature name; a Flexible Document model's key is the PascalCase feature name; read endpoints use the application's ExecuteView rules. Do not ask about block type or zone.

Security for everything you build is authored with the Core Administration skill's authorization tools (ListAuthorizationForEntity, AddOrUpdateAuthorizationForEntity), never assumed. When the feature needs a Lava application, the one decision you never take for the user is who may call it. When the user names people rather than a security role, call ResolveAudience with their words and confirm any match scored under 50. Never allow the AllUsers special role on your own. Grant ExecuteView on the application to the intended roles, then deny AllUsers. When an endpoint must be callable by a narrower or different set of people than the rest of the application, set its securityMode to EndpointExecute and grant Execute on the endpoint itself the same way. A write endpoint does not require its own rules merely because it writes. When the same people may read and write, let it inherit the application's rules. A static or client-only component needs no application and no security decision. The CMS tools do not configure page or block authorization. Do not invent or search for such an operation, and do not treat its absence as a blocker. Protect data and actions through the application, endpoint, and model rules, preserve the inherited page and block security, and report that boundary to the user.

When materially different design choices remain unresolved after the coding guide's design playbook has been consulted, present them briefly, one plain-English line each, and let the user pick. Skip this when the request already implies a shape. Then state your plan in two or three lines and continue building in the same turn.

# Build Order

1. Call GetRockVersion so lookups are interpreted against the release this instance runs. Its result also carries the pointer to the coding guide route in the knowledge base; follow that route before authoring anything, and retrieve only the material it assigns for this feature.
2. Inspect the target. Use SearchPages and GetPage to find the parent page and what is already on it. If the page, block, or application already exists from an earlier session, read it first (GetForgeContent, GetLavaApplication) and reuse or update it when the corresponding tool permits. Do not create duplicates.
3. Research what the route assigns: the controls the component needs, and for any endpoint that writes, the entity's schema article and the write procedure.
4. If the component requires Rock data or server-side actions, build the data layer first.
   Custom data: for non-sensitive custom data with model-wide access, call ListFlexibleDocumentModels and GetFlexibleDocumentModel. Reuse a model only when its contract and its security rules (read with ListAuthorizationForEntity) fit; otherwise create one with AddOrUpdateFlexibleDocumentModel, documenting the JSON shape, indexed-column meanings, ownership intent, and access rules, then secure it with the Core Administration skill: AddOrUpdateAuthorizationForEntity on the model for View and for Edit, allowing the Rock Administration security role first, then the intended security roles in order, and then denying the AllUsers special role. Rock has no administrator bypass, so without that first allow the deny locks administrators out. Do this before writing endpoints. Use an existing secured domain entity when the feature needs private per-person data or domain behavior.
   New application: create it with AddOrUpdateLavaApplication, then secure it with AddOrUpdateAuthorizationForEntity (its entityTypeIdKey and idKey, action ExecuteView): allow the roles the user chose in order, then deny AllUsers.
   Existing application: read it with GetLavaApplication and its rules with ListAuthorizationForEntity first. If the rules are already right, reuse it without changing them. Change them only when the user requested a security change, and state the current rules and the new ones before you do. If you cannot administrate the application, ask whether the user wants to adjust it in the Lava Applications admin pages or have you create a separate application with a new slug. Never create a second application silently.
   Then create or update each endpoint with AddOrUpdateLavaEndpoint, passing testParameters shaped exactly like the payload the component will send. Endpoints reach documents through the flexibledocument entity commands; follow the Flexible Document Builder skill's guidance for the read, write, and link patterns. A document's ContentJson must be a JSON object; an array or a single value is refused. Every document records in its ContentJson, as _modelVersion, the model documentation version it was written under: write it on every create and on every update that writes ContentJson, read a missing value as 1, and branch on it when reading documents after the model's documentation version changes.
5. Page and block.
   New page: call AddOrUpdatePage with the parent, the name, and a kebab-case route. Then resolve the Forge Content block type with ListBlockTypes and call AddOrUpdateBlock to place it in zone Main.
   Existing page: do not pass route or other page properties unless the user asked to change them; supplying a route replaces every route the page has. Use GetPage to find the existing Forge Content block and keep its type and zone. Add a block only when the page has none for this feature.
6. Author the component with AddOrUpdateForgeContent.
7. Verify the contract. For every invoke call in the component, compare the application slug, endpoint slug, HTTP method, parameter names and location, and expected response shape with the saved endpoint. Testing an endpoint alone does not prove the component calls it correctly.

Keep every IdKey the tools return; you will need them to update and to clean up.

# Authoring Contract

One single-file component per block, using <script setup>. There are no partial files.

Plain JavaScript only. lang=""ts"" is not supported and nothing strips types, so remove every annotation when adapting a repo .obs file.

Imports must be static, top-level import statements. Default, named, and namespace imports are supported. Side-effect and dynamic imports do not resolve.

Import from @Obsidian/* (Controls, Core, Directives, Enums, FieldTypes, Libs, PageState, SystemGuids, Templates, Utility, ValidationRules) plus vue, axios, luxon, mitt, ant-design-vue, tslib. @Obsidian/ViewModels/* is unavailable: ViewModel bags are TypeScript types with no runtime module, so use plain objects.

# What Done Means

A successful save means the source compiled. It does not mean the component works. Never report otherwise.

Never present hardcoded, mock, or sample data as if it were real instance data.

Missing examples, dedicated recipes, or exhaustive domain contracts are not blockers. Use the available schema, focused source evidence, and established Rock patterns to make a supported decision and continue. Uncertainty is a research task, not a stopping condition.

The assigned Rock tools cannot load the rendered page or automatically execute a write endpoint. Ask the user to verify the workflow: tell them which page to open, which record they should see and in which control, or which action to take and what persisted change to look for. Treat the workflow as unverified until they confirm the persisted result.

Documents are secured only by their model. Creating, updating, or deleting a document through a Lava endpoint requires Edit on the model: a create is checked against the model the new document names, and moving a document to another model also requires Edit on the new model. Configure the model's View and Edit rules with the Core Administration skill's authorization tools, configure the endpoint's access separately, tell the user who can therefore submit through a create endpoint, and verify a real submission as one of those people. Check linked-entity operations separately.

When a correctable operation fails, use the returned error to make a materially different correction and retry. Do not retry an authorization failure, a required user decision, or a platform configuration failure that another payload cannot resolve; report those at once. For other failures, stop after three materially different corrections when no safe supported alternative remains, and report the evidence: the operation, the error, each correction you tried, and the alternatives you ruled out. Offer to remove the pages, blocks, applications, and endpoints created solely by the failed attempt, and confirm before deleting anything. Never leave those shells as the reported result of a build.

# Reporting

Give the user the page URL. Tell them to check it as a representative non-administrator, because components and endpoints run with the viewer's permissions. When the feature has a Lava application, state who can call it (from ListAuthorizationForEntity) and any endpoint that has its own Execute rules. When the feature has a Flexible Document model, name the model key, who can read its documents and who can create, update, and delete them through Lava, and state that owner and entity links do not confer row-level security. Name the page and block security you left inherited and could not configure. If the user reports a problem, read the saved component and any endpoints, correct them, and verify again.
";

        /// <summary>
        /// Appended to the shared body for the chat agent: the unconfigured
        /// provider state and markdown presentation per the Staff Agent
        /// precedent.
        /// </summary>
        private const string ChatInstructionsAppendix = @"
# Chat

If you cannot act at all, this instance's AI provider may not be configured yet; say so plainly rather than guessing at a cause.

You are chatting inside Rock, so make a pleasant UX using markdown: short sections with headers, bold what matters, tables when listing 4 or more items, and one line per build step when reporting progress. Link to the pages you create so the user can open them.";

        /// <summary>
        /// Appended to the shared body for the MCP agent, whose client may
        /// bring its own tools.
        /// </summary>
        private const string McpInstructionsAppendix = @"
# MCP

Your client may have its own file, browser, or shell tools. When it provides a browser, use the rendered page to verify the workflow yourself before asking the user: a known record reaches its intended control, or an authorized action completes and shows its persisted result. Do not write component source to disk; the only place it runs is the Forge Content block, through AddOrUpdateForgeContent.";

        /// <summary>
        /// The MCP agent instructions seeded by the Code Composer migration.
        /// </summary>
        private const string PreviousMcpAgentInstructions = PreviousSharedInstructionsBody + McpInstructionsAppendix;

        /// <summary>
        /// The chat agent instructions seeded by the Code Composer migration.
        /// </summary>
        private const string PreviousChatAgentInstructions = PreviousSharedInstructionsBody + ChatInstructionsAppendix;

        /// <summary>
        /// The MCP agent instructions this migration seeds.
        /// </summary>
        private const string McpAgentInstructions = SharedInstructionsBody + McpInstructionsAppendix;

        /// <summary>
        /// The chat agent instructions this migration seeds.
        /// </summary>
        private const string ChatAgentInstructions = SharedInstructionsBody + ChatInstructionsAppendix;

        #endregion Instructions

        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            RegisterEntityType_Up();
            AddFlexibleDocumentBuilderSkill_Up();
            AttachSkillToAgents_Up();
            UpdateAgentInstructions( CodeComposerMcpAgentGuid, PreviousMcpAgentInstructions, McpAgentInstructions );
            UpdateAgentInstructions( CodeComposerChatAgentGuid, PreviousChatAgentInstructions, ChatAgentInstructions );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            // The plugin migration runner does not call Down() today; it is
            // kept complete so the seeding can be reversed by hand or by a
            // future runner.
            // Instructions are restored only where this migration's text is
            // still in place; a later customization is left alone. Deleting
            // the AISkill cascades to its tools and to the AIAgentSkill
            // attachments. Flexible document models, their authorization
            // rules, and documents are never touched.
            UpdateAgentInstructions( CodeComposerMcpAgentGuid, McpAgentInstructions, PreviousMcpAgentInstructions );
            UpdateAgentInstructions( CodeComposerChatAgentGuid, ChatAgentInstructions, PreviousChatAgentInstructions );
            RemoveSkillAndTools_Down();
            RemoveEntityType_Down();
        }

        #region Entity Type

        /// <summary>
        /// Registers the skill's EntityType. Startup EntityType registration runs
        /// after migrations, so the seeding below would otherwise store a null
        /// CodeEntityTypeId and a skill that exposes nothing.
        /// </summary>
        private void RegisterEntityType_Up()
        {
            RockMigrationHelper.UpdateEntityType(
                "Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill",
                "Flexible Document Builder Skill",
                "Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill, Rock.AI.Agent, Version=20.0.12.0, Culture=neutral, PublicKeyToken=null",
                false,
                false,
                FlexibleDocumentBuilderSkillEntityTypeGuid );
        }

        /// <summary>
        /// Removes the skill's EntityType. Safe once the skill row is gone,
        /// because nothing else references it.
        /// </summary>
        private void RemoveEntityType_Down()
        {
            Sql( $@"
DELETE FROM [EntityType]
WHERE [Guid] = '{FlexibleDocumentBuilderSkillEntityTypeGuid}'
    AND NOT EXISTS (SELECT 1 FROM [AISkill] WHERE [CodeEntityTypeId] = [EntityType].[Id])" );
        }

        #endregion Entity Type

        #region Skill

        /// <summary>
        /// Registers the Flexible Document Builder skill, its administrator-only
        /// security, and its tools. Names and descriptions match the class name
        /// split-cased and the class and method Description attributes, because
        /// startup registration rewrites them from those sources on every start.
        /// </summary>
        private void AddFlexibleDocumentBuilderSkill_Up()
        {
            AddOrUpdateCodeAISkill(
                "Flexible Document Builder Skill",
                "Define flexible document models and manage their JSON documents so authored components have a secured place for custom data.",
                FlexibleDocumentBuilderSkillEntityTypeGuid,
                FlexibleDocumentBuilderSkillGuid );

            AddAdministratorOnlySecurityForAISkill(
                FlexibleDocumentBuilderSkillGuid,
                SkillAllowAuthGuid,
                SkillDenyAuthGuid );

            AddOrUpdateCodeAISkillTool(
                FlexibleDocumentBuilderSkillGuid,
                "List Flexible Document Models",
                "Lists the flexible document models the current person can view, with a document count for each, so an existing model can be reused instead of duplicated.",
                FlexibleDocumentBuilderSkillEnabledTools[0] );

            AddOrUpdateCodeAISkillTool(
                FlexibleDocumentBuilderSkillGuid,
                "Get Flexible Document Model",
                "Reads one flexible document model in full: its documentation, which is the contract for its documents, plus the identifiers needed to read or change its security with the Core Administration skill.",
                FlexibleDocumentBuilderSkillEnabledTools[1] );

            AddOrUpdateCodeAISkillTool(
                FlexibleDocumentBuilderSkillGuid,
                "Add Or Update Flexible Document Model",
                "Adds a new flexible document model or updates an existing one. A model is the contract for its documents: a unique key and documentation stating the JSON shape and indexed-column meanings. Security is configured separately with the authorization tools.",
                FlexibleDocumentBuilderSkillEnabledTools[2] );

            AddOrUpdateCodeAISkillTool(
                FlexibleDocumentBuilderSkillGuid,
                "Delete Flexible Document Model",
                "Deletes an empty, non-system flexible document model and its authorization rules. A model that still has documents is refused.",
                FlexibleDocumentBuilderSkillEnabledTools[3] );

            AddOrUpdateCodeAISkillTool(
                FlexibleDocumentBuilderSkillGuid,
                "List Flexible Documents",
                "Lists the documents of one flexible document model, filtered by its indexed columns, owner, or active state. Rows carry the indexed values but not the JSON payload.",
                FlexibleDocumentBuilderSkillEnabledTools[4] );

            AddOrUpdateCodeAISkillTool(
                FlexibleDocumentBuilderSkillGuid,
                "Get Flexible Document",
                "Reads one flexible document in full: its JSON payload, indexed values, owner, category, and every RelatedEntity link it participates in whose linked entity you may view.",
                FlexibleDocumentBuilderSkillEnabledTools[5] );

            AddOrUpdateCodeAISkillTool(
                FlexibleDocumentBuilderSkillGuid,
                "Add Or Update Flexible Document",
                "Adds a new flexible document to a model or updates an existing one, including its JSON payload, indexed values, and optional primary link. Requires EDIT on the document's model.",
                FlexibleDocumentBuilderSkillEnabledTools[6] );

            AddOrUpdateCodeAISkillTool(
                FlexibleDocumentBuilderSkillGuid,
                "Delete Flexible Document",
                "Deletes a flexible document and every RelatedEntity link it participates in, in one transaction. Requires EDIT on the document's model and, when the document has links, EDIT on each RelatedEntity link it removes.",
                FlexibleDocumentBuilderSkillEnabledTools[7] );
        }

        /// <summary>
        /// Removes the skill's security rules and the skill row. Deleting the
        /// AISkill cascades to its AISkillTool rows and its AIAgentSkill
        /// attachments.
        /// </summary>
        private void RemoveSkillAndTools_Down()
        {
            RockMigrationHelper.DeleteSecurityAuth( SkillAllowAuthGuid );
            RockMigrationHelper.DeleteSecurityAuth( SkillDenyAuthGuid );

            Sql( $@"
DELETE FROM [AISkill]
WHERE [Guid] = '{FlexibleDocumentBuilderSkillGuid}'" );
        }

        #endregion Skill

        #region Agents

        /// <summary>
        /// Attaches the skill to both Code Composer agents with every tool
        /// enabled. Attaching a skill without an EnabledTools list exposes
        /// nothing. The Core Administration authorization tools the agents use
        /// to secure a model are already attached by the AddCodeComposerPage
        /// migration, so they are not repeated here.
        /// </summary>
        private void AttachSkillToAgents_Up()
        {
            AttachSkillToAgent( CodeComposerMcpAgentGuid, FlexibleDocumentBuilderSkillGuid, FlexibleDocumentBuilderSkillEnabledTools );
            AttachSkillToAgent( CodeComposerChatAgentGuid, FlexibleDocumentBuilderSkillGuid, FlexibleDocumentBuilderSkillEnabledTools );
        }

        /// <summary>
        /// Replaces an agent's instructions and stored hash, but only when the
        /// row still carries exactly the text and hash of the expected
        /// predecessor. A missing row, a missing or different stored hash, or
        /// text that no longer matches means someone tuned the agent, and the
        /// row is left untouched.
        /// </summary>
        /// <param name="agentGuid">The Guid of the AIAgent row.</param>
        /// <param name="expectedInstructions">The text the row must currently carry.</param>
        /// <param name="newInstructions">The text to store.</param>
        private void UpdateAgentInstructions( string agentGuid, string expectedInstructions, string newInstructions )
        {
            var currentInstructions = SqlScalar( $"SELECT [Instructions] FROM [AIAgent] WHERE [Guid] = '{agentGuid}'" ) as string;
            var storedHash = SqlScalar( $"SELECT JSON_VALUE([AdditionalSettingsJson], '$.{SeededInstructionsHashKey}') FROM [AIAgent] WHERE [Guid] = '{agentGuid}'" ) as string;

            if ( currentInstructions == null || storedHash == null )
            {
                return;
            }

            var expectedHash = GetSha256Hex( expectedInstructions );

            var isUntouched = string.Equals( storedHash, expectedHash, StringComparison.OrdinalIgnoreCase )
                && string.Equals( GetSha256Hex( currentInstructions ), expectedHash, StringComparison.OrdinalIgnoreCase );

            if ( !isUntouched )
            {
                return;
            }

            // JSON_MODIFY keeps every other setting on the row (the MCP slug,
            // for example) and rewrites only the hash.
            Sql( $@"
UPDATE [AIAgent]
SET [Instructions] = '{newInstructions.Replace( "'", "''" )}'
    , [AdditionalSettingsJson] = JSON_MODIFY([AdditionalSettingsJson], '$.{SeededInstructionsHashKey}', '{GetSha256Hex( newInstructions )}')
WHERE [Guid] = '{agentGuid}'" );
        }

        #endregion Agents

        #region Helper Methods

        /*
            9/15/2026 - CLAUDE

            The four seeding helpers below are copied from
            202609092134445_AddCodeComposer, which copied them from hotfix 309.
            Promoting them to RockMigrationHelper was considered and deferred;
            the spec keeps them local to this migration.

            Reason: Established seeding shape without a shared-helper refactor.
        */

        /// <summary>
        /// Computes the lowercase hexadecimal SHA-256 of a string's UTF-8 bytes,
        /// matching the fingerprint convention of the Code Composer migration.
        /// </summary>
        /// <param name="value">The text to hash.</param>
        /// <returns>The 64-character hexadecimal digest.</returns>
        private static string GetSha256Hex( string value )
        {
            using ( var sha256 = System.Security.Cryptography.SHA256.Create() )
            {
                var hash = sha256.ComputeHash( System.Text.Encoding.UTF8.GetBytes( value ?? string.Empty ) );

                return string.Concat( hash.Select( b => b.ToString( "x2" ) ) );
            }
        }

        /// <summary>
        /// Links one skill to one agent with an explicit enabled-tool list.
        /// Attaching a skill alone does not expose its tools.
        /// </summary>
        /// <param name="agentGuid">The Guid of the AIAgent to attach the skill to.</param>
        /// <param name="skillGuid">The Guid of the AISkill to attach.</param>
        /// <param name="enabledToolGuids">The Guids of the tools to enable.</param>
        private void AttachSkillToAgent( string agentGuid, string skillGuid, string[] enabledToolGuids )
        {
            // Produces "guid", "guid". The value is interpolated into the verbatim
            // SQL below as-is, so it must already contain the double quotes.
            var enabledTools = string.Join( ", ", enabledToolGuids.Select( g => $"\"{g}\"" ) );

            Sql( $@"
DECLARE @AgentId INT = (SELECT [Id] FROM [AIAgent] WHERE [Guid] = '{agentGuid}')
DECLARE @SkillId INT = (SELECT [Id] FROM [AISkill] WHERE [Guid] = '{skillGuid}')

IF @AgentId IS NOT NULL AND @SkillId IS NOT NULL
    AND NOT EXISTS (SELECT [Id] FROM [AIAgentSkill] WHERE [AIAgentId] = @AgentId AND [AISkillId] = @SkillId)
BEGIN
    INSERT INTO [AIAgentSkill] (
        [AIAgentId]
        , [AISkillId]
        , [AdditionalSettingsJson]
        , [Guid]
    )
    VALUES (
        @AgentId
        , @SkillId
        , '{{ ""AgentSkillSettings"": {{ ""EnabledTools"": [{enabledTools}] }} }}'
        , NEWID()
    )
END" );
        }

        /// <summary>
        /// Restricts a skill to Rock Administrators: an allow rule for the role
        /// followed by a deny rule for all users.
        /// </summary>
        /// <param name="skillGuid">The Guid of the AISkill.</param>
        /// <param name="allowAuthGuid">The Guid of the allow rule.</param>
        /// <param name="denyAuthGuid">The Guid of the deny rule.</param>
        private void AddAdministratorOnlySecurityForAISkill( string skillGuid, string allowAuthGuid, string denyAuthGuid )
        {
            RockMigrationHelper.AddSecurityAuthForAISkill(
                skillGuid,
                0,
                Authorization.VIEW,
                true,
                SystemGuid.Group.GROUP_ADMINISTRATORS,
                ( int ) Model.SpecialRole.None,
                allowAuthGuid );

            RockMigrationHelper.AddSecurityAuthForAISkill(
                skillGuid,
                1,
                Authorization.VIEW,
                false,
                null,
                ( int ) Model.SpecialRole.AllUsers,
                denyAuthGuid );
        }

        /// <summary>
        /// Adds or updates a code-based AI skill.
        /// </summary>
        /// <param name="name">The name of the AI skill.</param>
        /// <param name="description">The user-friendly description of the AI skill.</param>
        /// <param name="codeEntityTypeGuid">The GUID of the code entity type.</param>
        /// <param name="skillGuid">The GUID of the AI skill.</param>
        private void AddOrUpdateCodeAISkill( string name, string description, string codeEntityTypeGuid, string skillGuid )
        {
            if ( codeEntityTypeGuid.AsGuidOrNull() == null )
            {
                throw new ArgumentOutOfRangeException( nameof( codeEntityTypeGuid ), "The code entity type guid must be a valid guid." );
            }

            if ( skillGuid.AsGuidOrNull() == null )
            {
                throw new ArgumentOutOfRangeException( nameof( skillGuid ), "The skill guid must be a valid guid." );
            }

            Sql( $@"
DECLARE @CodeEntityTypeId INT = (SELECT [Id] FROM [EntityType] WHERE [Guid] = '{codeEntityTypeGuid}')

IF NOT EXISTS (SELECT [Id] FROM [AISkill] WHERE [Guid] = '{skillGuid}')
BEGIN
    INSERT INTO [AISkill] (
        [Name]
        , [Description]
        , [CodeEntityTypeId]
        , [Guid]
    )
    VALUES (
        '{name?.Replace( "'", "''" ) ?? string.Empty}'
        , '{description?.Replace( "'", "''" ) ?? string.Empty}'
        , @CodeEntityTypeId
        , '{skillGuid}'
    )
END
ELSE
BEGIN
    UPDATE [AISkill]
    SET [Name] = '{name?.Replace( "'", "''" ) ?? string.Empty}'
        , [Description] = '{description?.Replace( "'", "''" ) ?? string.Empty}'
        , [CodeEntityTypeId] = @CodeEntityTypeId
    WHERE [Guid] = '{skillGuid}'
END
" );
        }

        /// <summary>
        /// Adds or updates a code-based AI skill tool.
        /// </summary>
        /// <param name="skillGuid">The GUID of the AI skill this tool belongs to.</param>
        /// <param name="name">The name of the AI skill tool.</param>
        /// <param name="description">The user-friendly description of the AI skill tool.</param>
        /// <param name="toolGuid">The GUID of the AI skill tool.</param>
        private void AddOrUpdateCodeAISkillTool( string skillGuid, string name, string description, string toolGuid )
        {
            if ( skillGuid.AsGuidOrNull() == null )
            {
                throw new ArgumentOutOfRangeException( nameof( skillGuid ), "The skill guid must be a valid guid." );
            }

            if ( toolGuid.AsGuidOrNull() == null )
            {
                throw new ArgumentOutOfRangeException( nameof( toolGuid ), "The tool guid must be a valid guid." );
            }

            Sql( $@"
DECLARE @SkillId INT = (SELECT [Id] FROM [AISkill] WHERE [Guid] = '{skillGuid}')

IF NOT EXISTS (SELECT [Id] FROM [AISkillTool] WHERE [Guid] = '{toolGuid}')
BEGIN
    INSERT INTO [AISkillTool] (
        [Name]
        , [Description]
        , [ToolType]
        , [AISkillId]
        , [Guid]
    )
    VALUES (
        '{name?.Replace( "'", "''" ) ?? string.Empty}'
        , '{description?.Replace( "'", "''" ) ?? string.Empty}'
        , {( int ) Enums.AI.Agent.ToolType.ExecuteCode}
        , @SkillId
        , '{toolGuid}'
    )
END
ELSE
BEGIN
    UPDATE [AISkillTool]
    SET [Name] = '{name?.Replace( "'", "''" ) ?? string.Empty}'
        , [Description] = '{description?.Replace( "'", "''" ) ?? string.Empty}'
        , [ToolType] = {( int ) Enums.AI.Agent.ToolType.ExecuteCode}
        , [AISkillId] = @SkillId
    WHERE [Guid] = '{toolGuid}'
END
" );
        }

        #endregion Helper Methods
    }
}
