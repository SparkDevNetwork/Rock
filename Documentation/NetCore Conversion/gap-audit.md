---
author: Daniel Hazelbaker
date_created: 2026-10-22
summary: >-
  Functionality that works on WebForms (net472) but is disabled, stubbed,
  or missing on .NET Core (net10). Prioritized list of what still has to be
  built, tagged with whether the Person Session work or the planned Lava
  Page Engine covers it.
contributors: []
---

# .NET Core Gap Audit

## Summary

This is the list of things that work on WebForms but do not work yet on .NET Core, so the remaining port work can be prioritized.

The first version was made on 2026-10-22 by:

1. Scanning every `#if` in the projects that build for net10 and classifying each block by which platform it compiles on.
2. Collecting every file the csproj files remove from the net10 build, every file wrapped entirely in a WebForms-only `#if`, and every `NotImplementedException` / `NotSupportedException` that compiles on Core.
3. Having six reviewers read the code area by area (field types, reporting, Lava, web/security/REST, data/infrastructure, domain/blocks) to decide which items are real gaps and which are WebForms UI with an Obsidian replacement.

**On 2026-12-28 every open row was checked against the code again, by reading it.** Rows that were fixed are marked, and file paths and line numbers were refreshed where they had moved. The rows were not run unless they say so. Line numbers will drift.

This list covers shared code: the projects in `Rock.sln`. The .NET Core web host that will run them is not covered.

Code that compiles on .NET Core but has not been confirmed is listed separately in [review-inventory.md](review-inventory.md). A gap in a plain `NETFRAMEWORK` block (for example FLD-2 and FLD-4) is only listed here.

### Readiness estimate

A rough answer to "how much of Rock works on .NET Core", from 2026-12-28. The line counts are exact and repeatable. They measure code, not how much of Rock can be used. The scan covers the C# projects in `Rock.sln`, which is the source of truth for what Rock is. "Appendix: Readiness scan" at the end describes how to run it again.

| Measure | Estimate | 2026-11-18 | What it means |
|---|---:|---:|---|
| Code ported | about 95% | about 92% | Server lines that compile on Core (834,279), out of the lines Core needs: those plus the unconverted `REVIEW_NETFRAMEWORK` blocks (26,002), removed files that may hold real logic (2,304), the net472-only projects that need porting (7,032) and the RockWeb handlers and webhooks (5,903). |
| Code compiled, against all WebForms code | about 77% | about 75% | The same 834,279 lines, out of every server line WebForms compiles in `Rock.sln` (1,082,989), including WebForms UI and RockWeb block code-behind that are replaced rather than ported. |
| Core-specific code signed off | 58% | 59% | Of the 3,778 lines on the Core side of an `#if`, 2,210 are under `NET` and 1,568 are still `REVIEW_NET`. 67 of the REVIEW lines throw `NotImplementedException` or `NotSupportedException`. |

Server C# lines by bucket (non-blank, non-comment):

| Bucket | Lines | Meaning |
|---|---:|---|
| Shared | 830,501 | No `#if` applies; compiles on both platforms |
| Core side, `NET` | 2,210 | Core code that has been tested or signed off |
| Core side, `REVIEW_NET` | 1,568 | Core code that compiles but has not been confirmed |
| WebForms side, with a Core branch | 6,491 | Replaced on Core (2,957 of these are in REVIEW blocks) |
| `NETFRAMEWORK` only, no Core branch | 23,737 | Signed off as WebForms only |
| `REVIEW_NETFRAMEWORK` only, no Core branch | 26,002 | Not converted, so missing on Core |
| Files removed from the Core build | 94,911 | 68,805 WebForms UI (`Web/UI`), 15,989 v1 REST, 7,206 legacy check-in (retiring), 607 `Scripting.*.WebForms.cs`, 2,304 other files, some of which need porting (`RealTime/AspNet` and the `*.WebForms.cs` partials) |
| net472-only projects that need porting | 7,032 | Rock.NMI 3,084, Rock.Oidc 1,305, Rock.PayFlowPro 1,210, Rock.Update 911, Auth0 426, Rock.StatementGenerator 96 |
| RockWeb handlers and webhooks | 5,903 | `App_Code` handlers, SignalR and the `.ashx` files (WEB-1, HOST-12, HOST-9) |
| RockWeb WebForms host and pages | 1,350 | `Global.asax`, OWIN `Startup`, `.aspx` pages, theme layouts; replaced on Core by a new host and the Page Engine |
| RockWeb block code-behind | 87,062 | 145 `.ascx` blocks; replaced by Obsidian blocks, tracked by block count in "WebForms blocks with no Obsidian equivalent" |

Not counted: Rock.Data.Migrations (SQL migrations, not features), Rock.Common.Web (unreferenced), DotLiquid (retired), the test projects, and the Obsidian TypeScript and Vue code (client side, the same on both platforms).

The shared lines are less of an unknown than they were in November: the unit and integration tests that apply to Core all pass there now (TEST-1, TEST-2). The code they do not reach, which includes most blocks, has still not run on Core.

### Headline findings

- **Rock cannot be used through a browser on Core yet.** Startup, jobs, the database install and upgrade, API calls and block actions work. But pages are not rendered (Page Engine), there is no sign-in page (SEC-1), and every file and image URL returns 404 (WEB-1).
- **The person session work has landed on both platforms.** Session cookies, sign-out and the current person are shared code. What is left of SEC-1 is the `Login` block and a few smaller members.
- **Several commonly used paths still throw or fail on Core and are small fixes:** Single-Select and Multi-Select configuration (FLD-2), persisted data views (RPT-1), the person picker search (WEB-2), account registration (SEC-1) and the group sync that creates logins (GRP-2).
- **Some gaps lose data silently:** interactions without a URL, IP address or person alias (DATA-10), many-to-many changes that skip save hooks (DATA-4), and persisted attribute values for three field types (FLD-4). The last one writes wrong values to a database that a WebForms site may share.
- **The EF Core model is in line with the database.** `Dev Tools/schema-check` compares both models with a real database and runs a query for every entity and navigation. On 2026-12-28 both checks passed on both platforms.
- **Some of what is broken on Core is retiring anyway.** 63 of the 145 remaining WebForms blocks (37 general plus 26 check-in), the metric dashboard widgets, `{% execute %}`, DotLiquid and legacy check-in are on the [feature retirement schedule](https://community.rockrms.com/feature-retirement) and need no port. See "Retiring features".
- **The Page Engine covers a large share of what is left for users:** page head, title, cookies, routing, page parameters and redirects. It does not cover file and image handlers, payment gateways, real-time, webhooks or the reporting editors.

### WebForms regression found during the audit

**Fixed.** `Rock/Communication/Chat/ChatHelper.cs:412` used `#if WEBFORMS_REVIEW`, a symbol that is never defined, so on net472 `GetRockMobilePushServiceAccountJson` threw `NotImplementedException` on WebForms. The guard is gone and no `WEBFORMS_REVIEW` remains in any .cs file.

## How to read the gap tables

- **Priority**
  - **P1**: Rock on Core cannot run, install, or upgrade, or a commonly used runtime path throws.
  - **P2**: a feature commonly used by churches is unavailable or silently wrong.
  - **P3**: niche, admin-only, or rarely used.
- **Effort**: **S** under a day, **M** days, **L** a week or more.
- **Branch**: whether other work is expected to cover or unblock the gap.
  - **Session**: the person session tracking work (auth cookies, sign-in, sign-out, current person). It has landed, so these rows are no longer waiting for it.
  - **Page Engine**: the planned Lava-based page rendering for Core (routing, current page, page head and title, cookies, response headers, redirects, page parameters).
  - **None**: independent work.
  - "Partly" means that work provides a prerequisite but code in the listed files still needs changing.
- **Silent** in the "What breaks" column means no error is raised; results are wrong or missing.
- **Fixed**: **Yes**, **Partly** or **No**. Every "Partly" item is explained in "Fix progress" below.

## Fix progress

What was fixed, with the commit where it is a separate one on `develop`. "Not run" means the fix was checked by reading or by tests, but not in a running site. The gap tables are kept current: "What breaks" describes what is still broken, and fixed rows point here.

Last full check against the code: 2026-12-28. Startup last ran on Core, with the provider projects loaded, on 2026-12-28.

| ID | Status | What is done | What is left | Where |
|---|---|---|---|---|
| HOST-1 | Partly | `Rock.WebStartup` builds for net10, and every service WebForms registers is registered on Core through `RockApplicationStartupHelper.ConfigureServices`. `RunApplicationStartup`, `RunApplicationStartupStage2` and `RunApplicationShutdown` run the same steps as WebForms (see TASK-2). The steps that need IIS or WebForms are inside `#if NETFRAMEWORK`: App_Code registration and migrations, routes, `WebApiConfig`, `BundleConfig`, `SqlServerTypes`, the TLS `ServicePointManager` setting, `SetError66`, keep-alive and the restart request. Ran end to end on 2026-11-16. | See the gap row. The legacy LESS theme compile reports "not supported". | |
| HOST-2 | Yes | `RunApplicationStartup` runs `ConfigureEntitySaveHooks`, which has no `#if` and registers every `EntitySaveHook<T>` into `DbContext.SharedSaveHookProvider`. `DbContext` calls the hooks on Core too, and the hook lookup walks base types, so EF Core lazy-loading proxy types still find their entity's hooks. | Registration ran during the 2026-11-16 startup with no errors; individual hooks were not exercised. Some hooks still have Core gaps of their own (for example BinaryFile image resize, DATA-9). | |
| HOST-5 | Yes | `IDistributedLockProvider` is registered on Core. `RunApplicationStartup` now runs on Core and calls `ServiceJobService.InitializeJobScheduler` when `InitializationSettings.IsRunScheduledJobsEnabled` is true. Stage 2 runs on Core too (see HOST-1) and calls `ServiceJobService.StartQuartzScheduler()`, so the scheduler starts when that setting is on. `ServiceJob.GetCompiledType` now searches Rock and plugin assemblies on Core too; only the App_Code `BuildManager` fallback stays in `#if NETFRAMEWORK`. A read-only check against the dev database resolved all 72 `ServiceJob` rows (68 classes); before the change every one returned null. Ran on 2026-11-16 with a temporary filter that scheduled only `Rock.Jobs.JobPulse` (reverted): the scheduler started, JobPulse ran on schedule at 15:39:31 and 15:40:30, `RockJobListener` wrote `LastStatus` Success and two `ServiceJobHistory` rows, nothing reached the Exception Log, and the scheduler shut down cleanly. Un-awaited Quartz calls on Core are fixed too: `RunApplicationStartup` now waits for `InitializeJobScheduler()` (the same `.Wait()` the message bus start uses), so the scheduler always exists before stage 2 starts it; `InitializeJobScheduler` awaits `ScheduleJob`; `ShutdownQuartzScheduler` waits for `Shutdown()`; `RunNowAsync` awaits `ScheduleJob`, `Start` and `Shutdown( true )`, so Run Now really waits for the job before shutting its scheduler down; and `JobPulse` waits for its `DeleteJob` and `ScheduleJob` calls so errors reach its `catch`. `Rock` now builds for net10 with no CS4014 warnings. A second JobPulse-only run after the change succeeded and shut down cleanly. | No job other than JobPulse has run on Core, and Run Now has not been exercised. `StartQuartzScheduler` still does not wait, by design: Quartz 3 `StartDelayed` returns a completed task and starts the scheduler from its own background task. On Core, `Rock.Reflection.GetPluginAssemblies` searches the folder `Rock.dll` loads from and `<base directory>/Plugins`, which is the bin folder, not `RockWeb/Plugins`, so plugin jobs won't be found until plugin loading is sorted out. | |
| WEB-3 | Partly | `PageReference.BuildUrl` builds URLs for pages that have routes, and `PageReference( Uri )` works, which also lets block actions use the route of the page they were called from. | See the gap row. | |
| HOST-6 | Partly | `Encryption` (`DataEncryptionKey`, the numbered `OldDataEncryptionKey`s and `PasswordKey` in `GetSHA1Hash`), `IdHasher` (the IdKey salt) and `Database` auth (the numbered `OldPasswordKey`s) read `RockApp.Current.InitializationSettings` on Core, in `#if REVIEW_NET` blocks until the change is verified on WebForms; WebForms still reads `ConfigurationManager`. The old-key dictionary keeps the setting names (`OldDataEncryptionKey`, `OldDataEncryptionKey1`, ...) because they also derive the purpose keys. Verified by Rock.Tests on net10: Core produces the same IdKeys as WebForms for the same key. | The settings in the gap row, which still read `ConfigurationManager` on Core. On 2026-11-16 `SparkLinkHelper.SendToSpark` threw a `NullReferenceException` at startup for this reason, logged as "Error sending version update notifications". `DisableDistributedLocking`, `RockDistributedLockMaxPoolSize` and `WebFarmJobRunner` are not in `IInitializationSettings` yet. | |
| HOST-7 | Yes | `ILavaEngineFactory` is registered on Core, the bare `SetCurrentEngine( new FluidEngine() )` call is gone, and `RunApplicationStartup` initializes Lava through `InitializeLava()` the same way WebForms does, including the exception log hookup. | `InitializeLava` ran during the 2026-11-16 startup and loaded every Lava shortcode from the database with no errors (after DATA-20 and DATA-22). No Lava template has been rendered on Core yet, so filters and commands are registered but not exercised. The Lava gaps that depend on the request (LAVA-2 and others) are unaffected. | |
| DB-1 | Yes | The SQL migration runner (TASK-4) runs on both platforms: `Rock/Data/SqlMigrationRunner.cs` and the `Rock.Data.Migration` base class have no `#if`, the EF6 `Rock.Migrations` project and `Rock/Plugin/HotFixes` are removed, and `RunApplicationStartup` calls `RunSqlMigrations` on both platforms. `Rock.Data.Migrations` targets net472 and net10, with the same `Rock.Enums` global usings as `Rock.Blocks` and `Model.SpecialRole` changed to `SpecialRole` (with `using Rock.Model;`) in five migrations, since that form cannot resolve on net10; `RunSqlMigrations` and `WriteMigrationLog` read `RockApp.Current.HostingSettings.IsDevelopmentEnvironment` on Core (`REVIEW_NET`). `RunSqlMigrations` loads `Rock.Data.Migrations` by name, so the running application must include that assembly or startup stops. The integration tests in `Data.SqlMigrations` and `Data.SchemaChecks`, which build databases with the runner, pass on both platforms. | Ran on .NET Core on 2026-11-25 and built a new database from empty. The runner created the database, applied the baseline and every migration (logged to the debug output as they ran), startup completed with no errors, and `MigrationLog.csv` was written under `App_Data\Logs` in the bin folder. A restart against that database skipped the migrations, and an existing database upgraded with no errors. `MigrationLog.csv` and the `Run.Migration` file live under `AppDomain.CurrentDomain.BaseDirectory`, the bin folder, not RockWeb (HOST-1). The unused EF Core migration scaffolding in `Rock/CoreShims` (`RockMigrationsAssembly`, `MigrationShim`, `RockSqlServerMigrationsSqlGenerator`, `IMigrationMetadata`) and its two `ReplaceService` calls in `DbContext.OnConfiguring` were removed on 2026-11-25; Rock.Tests still passes on both targets and an integration test against a real database passed on net10. Never call `Database.Migrate()`: Rock's migrations are not EF Core migrations. | |
| DB-2 | Partly | `Rock/Plugin/**` is no longer removed from the net10 build, so `Rock.Plugin.Migration`, `IConfigureServices` and the HotFix classes now exist on Core. `RunApplicationStartup` runs `MigratePlugins`; its `System.Data.SqlClient` connection is built from `InitializationSettings`, so it should work on Core. | Ran on .NET Core on 2026-11-16 and applied HotFixes 343 to 345 (the newest) at startup with no errors. Rock's HotFixes have since been converted to `Rock.Data.Migrations` and `Rock/Plugin/HotFixes` is gone, so `MigratePlugins` only runs third-party plugin migrations. The EF6 schema helpers in `Rock/Plugin/Migration.cs` (`CreateTable`, `AddColumn` and similar) are inside `#if REVIEW_NETFRAMEWORK`, so plugin migrations that call them will fail on Core. Move `SqlConnection` / `SqlTransaction` to `Microsoft.Data.SqlClient` (plugin breaking change). | |
| DATA-6 | Yes | The same file also had a real net472 bug, fixed at the same time. `LinqRuntimeTypeBuilder` now creates its assembly with `AssemblyBuilder.DefineDynamicAssembly`, so both `#if` guards are gone and both platforms run the same code. The type cache is now thread safe: concurrent first-time requests for the same column set used to return `null` about 70% of the time on both platforms. The attribute subqueries in `Report.Logic.cs`, `ReportOutputBuilder.cs` and `Attribute/Helper.cs` now use `attributeValues.Expression` in place of `Expression.Constant( attributeValues )`, which EF Core treats as an in-memory list and can't translate. Unit tests in `Rock.Tests/Data/LinqRuntimeTypeBuilderTests.cs` and report tests in `ReportBuilderTests` came with the fix. A scratch harness on net10/EF Core 7.0.20 against LocalDB, building the report query the way `Report.GetQueryable` does, translated and returned correct rows. | Re-check a real report with the full `RockContext` once its model builds on net10. Data-select components build their own expressions and may wrap a `DbSet` in `Expression.Constant` the same way; they were not audited. net10 now warns SYSLIB0050 for `TypeAttributes.Serializable`. | `31f5cf2603` |
| COMM-2 | Partly | `StreamChatProvider` now compiles on Core against the public `stream-chat-net` 2.17.0 NuGet package (net472 still uses the custom fork DLL in `libs/StreamChat`). `IChatProvider` is registered on both platforms in the shared `ConfigureServices`, so `ChatHelper` no longer fails to resolve it. | The fork-only features are not available on Core: `UpdatePushNotificationSettingsAsync` and `UpdateChatChannelMemberPushPreferencesAsync` throw `NotSupportedException`, and the channel type `Quotes` setting is skipped. Push settings are step 2 of `ChatHelper.EnsureChatProviderAppIsSetUpAsync`, so chat app setup fails there on Core and the role and grant steps never run. Member syncs that enforce push preferences also record an exception. See TASK-1. | |
| DATA-21 | Yes | The EF Core model failed to build because `ScheduleDate` and `InteractionComponentDailyCount` have more than one `[Key]` and no `HasKey`. EF6 reads `[Column( Order )]`; EF Core needs an explicit key. Both configuration classes now call `HasKey` inside `#if NET`, so EF6 keeps using the attributes. A scan found no other entity with multiple `[Key]` and no `HasKey`. | Add a check (unit test or analyzer) so new composite-key entities get `HasKey`. | |
| DATA-20 | Yes | EF Core moved from 7.0.20 to 10.0.0 (all four packages). EF Core 8 and later lazy-load navigations on no-tracking entities, so `EntityCache.GetMany` and the rest of the `AsNoTracking` callers work again. `Z.EntityFramework.Plus.EFCore` moved from 7.104.0 to 10.105.3, because 7.x only allows EF Core 7, and `System.Configuration.ConfigurationManager` (net10 group) from 9.0.11 to 10.0.0, because the new Z package needs at least 10.0.0. `RockProxyFactory`, `RockMigrationsAssembly` and `RockSqlServerMigrationsSqlGenerator` built with no changes. | Check EF Core 8, 9 and 10 breaking changes against Rock's query patterns (for example `Contains` on parameter lists is now sent as JSON with `OPENJSON`, which needs SQL Server 2016 and compatibility level 130). Z.EntityFramework.Plus batch `Update`/`Delete` not exercised yet. | |
| DATA-22 | Yes | Seven EF Core many-to-many mappings used the untyped `UsingEntity( j => { j.ToTable(...); j.HasOne(...) } )` form. EF Core ignored the table name and added extra foreign keys, so every query through `LavaShortcode.Categories`, `ContentChannel.Categories`, `ContentChannel.ChildContentChannels`, `PersonalizationSegment.Categories`, `Device.Locations`, `GroupLocation.Schedules` and `GroupType.ChildGroupTypes` hit a table that does not exist. Both ContentChannel mappings also pointed at `AttributeCategory` by copy and paste. All seven now use the named form `Attribute.Categories` already used, with the EF6 table and column names. A model dump confirmed all 16 navigations map to the right table and columns, including parent and child direction for the two self-referencing ones. | None. | |
| DATA-23 | Yes | Shared code builds `System.Data.SqlClient.SqlParameter` objects for EF6, and EF Core rejected them (`InvalidCastException`), which broke the attribute value preload in cache warmup. The `SqlQuery` and `ExecuteSqlCommand` shims in `Rock/CoreShims/DatabaseFacadeExtensions.cs` now convert them to `Microsoft.Data.SqlClient.SqlParameter`, and `ExecuteSqlCommand` copies output values back. | Code that builds its own `System.Data.SqlClient` command or connection against an EF Core connection is not covered (26 files under `Rock/` use that namespace). `SqlQuery` does not copy output parameters back. | |
| DATA-24 | Yes | `CategoryService` used `string.Compare( a, b, true )` in three LINQ queries. EF6 translates it, EF Core can't, so attribute category registration in stage 2 logged an exception per attribute. They now use `==`, which matches the same rows under Rock's case-insensitive collation. A scan found no other `string.Compare` with `ignoreCase` inside a query. | None. | |
| API-1 | Partly | `[Authenticate]` runs on Core as an authorization filter with the same code as WebForms: it checks email link sessions, signs in API keys (`Authorization-Token` and `apikey`, including the limits on MCP keys) and JSON Web Tokens, and refuses PIN logins. The unit tests for the filter run on both frameworks. | OIDC tokens (SEC-3), CORS, exception logging, REST security rows and plugin controllers. Not run against a real site. | |
| HOST-13 | Yes | Nothing called `RockQueue.ShutdownFastQueue()`. The fast queue runs on a foreground thread, so after shutdown the .NET process stayed alive forever. `RunApplicationShutdown` now stops it, and the thread is now created with `IsBackground = true`, matching the other long-running startup threads, so a missed shutdown call can never hold the process open. This is also correct on WebForms, where IIS ended the thread by unloading the AppDomain. | Items still in the fast queue at shutdown are dropped, the same as on WebForms today. | |
| HOST-3 | Yes | The bus starts on Core: `RunApplicationStartup` calls `RockMessageBus.StartAsync().Wait()` and stage 2 sets `RockMessageBus.IsRockStarted` to true. `RockMessageBus.cs` has no `#if` left. Startup ran it with no errors on 2026-11-16. | No message was published and consumed during the run, so consumers are not confirmed. On Core, `AzureServiceBus.ConfigureBusResources` (`AzureServiceBus.cs:139`) is inside `#if REVIEW_NETFRAMEWORK`, so the Azure transport skips queue and topic setup; the in-memory transport is fine. | |
| GRP-1 | Yes | `GroupMemberService.cs:637` calls `Archive` with no `#if` (the file has none left), and the mobile `GroupMemberEdit.cs:557` does the same. | Not run. | |
| DB-3 | Partly | `InstalledPackageService` finds `InstalledStorePackages.json` through `RockApp.Current.MapPath`, which resolves into RockWeb on Core. | Applying Rock updates is still impossible on Core: `Rock.Update` is net472 and the update model assumes IIS. The package list was not checked at runtime. | `c56dc73abf` |
| DATA-1 | Yes | `RunApplicationStartup` calls `InitializeQueryableAttributeValues()`, so the 281 `AttributeValue_*` views are created on Core. `ConfigureEntityAttributes` (`RockContext.cs:436`) now has an EF Core branch for core and plugin entities: each `XxxAttributeValues` navigation is a required one-to-many on `EntityId` with no cascade, and each `XxxQueryableAttributeValue` type is mapped with `ToTable( null )` and `ToView( "AttributeValue_{Table}" )`. Before this, EF Core found the navigations by convention and mapped every type to a table named after the type, which does not exist, so any query through them failed with "Invalid object name". `FinalizeConfigurations` (`RockContext.cs:677`) set a table name on every entity type, which put the table mapping back, so it now skips view-only types. The schema check went from 295 errors to 17. A scratch console on EF Core read 57 rows from `AttributeValue_Group` through its `DbSet`, and the Group Finder filter shape from `GroupFinderHelper.cs:186` (`gl.Group.GroupAttributeValues.Any( ... )`, with `Contains` and `StartsWith`) generated an `EXISTS` against `AttributeValue_Group` and matched the expected group. Startup ran cleanly on Core after the change. | The Group Finder page itself was not run on Core. `Helper.LoadAttributes( Type, int )` ran its view query in the console, then needed the attribute cache, which the console does not start; it has not been run inside a site. The `AttributeValue_EventItem` view was missing three columns on both platforms; fixed in `791630b1a2`. | |
| DATA-2 | Yes | EF6 applies `[DecimalPrecision]` through `DecimalPrecisionAttributeConvention`, which is WebForms only, so on EF Core all 47 marked model properties fell back to decimal(18,2). `ApplyDecimalPrecisionAttributes` (`RockContext.cs:359`) runs at the end of `OnModelCreating` and sets the precision and scale from the attribute. Like the EF6 convention, explicit configuration wins: properties that already have a precision or column type are skipped (`NcoaHistory.MoveDistance` keeps its fluent `HasPrecision( 6, 2 )`). The schema check lost all 4 rounding errors (`AchievementAttempt.Progress` decimal(18,9), `FlexibleDocument.IndexedDecimal1`, `LearningParticipant.LearningGradePercent`, `LearningGradingSystemScale.ThresholdPercentage`) and all 18 precision warnings, with nothing new. Startup ran cleanly on Core. | None. | |
| DATA-25 | Yes | The EF Core `OnModelCreating` loop forced `HasColumnType( "datetime" )` on every `DateTime` property of the types it found by reflection. That overrode `[Column( TypeName = "Date" )]` and missed entity types outside its filter (for example `ScheduleDate` and `WorkflowLog`, which became `datetime2`). The loop now only registers entity types, and `ApplyDefaultDateTimeColumnType` (`RockContext.cs:402`) sets `datetime` at the end of `OnModelCreating` only on `DateTime` properties with no column type yet, including plugin entities. Pre-convention configuration (`ConfigureConventions`) was tried first and rejected: it also overrides `[Column( TypeName )]`. The schema check lost all 72 DateTime findings, with nothing new. | None. | |
| DATA-26 | Yes | Nine EF Core delete rules were `Cascade` where the database has `NO ACTION`. EF6 keeps the cascade in its conceptual model (it deletes tracked dependents) but leaves it off the database foreign key in two cases, and EF Core's `ClientCascade` is the same behavior. **Parent is a table-per-type derived type** (`LearningClass` is a `Group`, `LearningParticipant` is a `GroupMember`): `ApplyDerivedPrincipalCascadeRule` (`RockContext.cs:322`) changes these to `ClientCascade`, which fixed LearningClassActivity, LearningClassActivityCompletion.StudentId, LearningClassAnnouncement, LearningClassContentPage and LearningParticipant.LearningClassId. **Self-referencing many-to-many joins**: `GroupTypeAssociation` and `ContentChannelAssociation` now set `ClientCascade` on both foreign keys. Setting only one side stops EF Core from picking a side on its own, which the first attempt showed. The two table-per-type key links (`LearningClass.Id` and `LearningParticipant.Id`) are always cascade in EF Core and cannot be configured; EF Core deletes both rows itself, so the schema check now reports them as info. The EF Core delete rule warnings now match EF6's exactly. Runtime behavior is unchanged, since EF Core does not rely on the database rule for tracked entities. Startup ran cleanly on Core. | No LearningClass or GroupType delete was run on Core. | |
| DATA-27 | Yes | EF Core by default loads a value into a matching hand-written backing field (for example `_storageEntityTypeId`) instead of calling the property setter. EF6 always calls the setter. So on Core every loaded `BinaryFile` had `StorageEntityTypeId` set but a null `StorageProvider`, because that setter is what looks the provider up: `ContentStream` and `Url` did not work and the save hook skipped saving and deleting content, silently. A scan of the EF Core model found 527 hand-written backing fields; 13 setters do more than assign the field, and only the `BinaryFile` one changed loaded data (the others trim dates, coalesce nulls, recompute a separately stored column or clear caches that start empty). `OnModelCreating` now calls `UsePropertyAccessMode( PreferProperty )` on Core, so all 10,676 properties go through their setters like EF6. Navigations keep `Field`, which the lazy-loading proxies set. Verified on EF Core: a loaded `BinaryFile` has its `StorageProvider` (no-tracking and tracked proxy), lazy loading of a reference and a collection still works, the query check and schema check are unchanged apart from this, and startup ran cleanly on Core. Found by the query check. | None. | |
| DATA-15 | Yes | Core passed the `EntityEntry` instead of the entity to `Validator.TryValidateObject`, so no data annotation was ever checked; the save with pre and post processing disabled had no validation at all; and a validation error called `CallSaveFailedHooks` twice. EF6 validates every added and modified entity inside `base.SaveChanges()` on both save paths. `DbContext.SaveChangesInternal` now validates on Core in that same place (`ValidateTrackedEntities`: data annotations and `IValidatableObject` on each added or modified entity) and throws the same `Entity Validation Error: [Type/State/Id=…/Property=…] message` as EF6, so `SaveChanges` has no `#if` left and the hooks are called once. `RockContext.BulkInsert( records, false )`, which turns EF6 validation off with `Configuration.ValidateOnSaveEnabled = false`, sets the new Core-only `DbContext.IsValidateOnSaveEnabled = false`. Tested against the dev database through `SaveChanges( true )` with no rows written: a `Category` with a null `Name` and one with a 150 character `Name` produce the exact same messages on EF6 and EF Core, and a valid `Category` passes. | EF6 also validates model facets set only in fluent configuration (for example `HasMaxLength` without `[MaxLength]`); the Core check covers attributes and `IValidatableObject` only. The normal save path (with hooks) was exercised only by startup. | |
| DATA-5 | Partly | Rock's three SQL scalar functions in `RockUdfHelper` (`ufnCrm_GetAddress`, `ufnGroup_GetGeofencingGroupNames`, `ufnCrm_GetSpousePersonIdFromPersonId`) are registered on Core in `OnModelCreating` with `HasDbFunction`, an explicit name and the `dbo` schema. Their `[DbFunction( "CodeFirstDatabaseSchema", "name" )]` attribute is the EF6 form and binds to EF Core's `DbFunctionAttribute( name, schema )` with the values swapped, so the name and schema are set explicitly. The `#if` stubs that threw in `AddressSelect` and `InGroupGeofenceGroupTypeSelect` are gone, so both platforms build the same query. Tested on EF Core by building each data select's expression for `Person` the way a report does: the SQL is `[dbo].[ufnCrm_GetAddress]( [p].[Id], @addressTypeId, @addressComponent )` and `[dbo].[ufnGroup_GetGeofencingGroupNames]( [p].[Id], @groupTypeId )`, and the results matched calling the functions directly in SQL. | Plugin store model conventions (`IRockStoreModelConvention<EdmModel>`) are EF6-only; plugins that add their own SQL functions need a new Core hook, which is a design decision. The dev database has only 6 people and none has an address, spouse or geofence, so the function values were checked only as empty. | |
| DATA-3 | Yes | `DbContext.ProcessAchievements` now calls `AchievementTypeCache.ProcessAchievements` on Core instead of returning an empty list. The rebuild throw (ENG-1) is gone too. | Not run. | |
| DATA-8 | Partly | `FileUtilities.cs` is no longer wrapped whole: `ScrubFileName`, `GetImageMimeType`, `IsFileTypeAllowed`, `GetFileExtensionFromContentType` and related helpers compile on Core. | `GetFileContentStream` and the System.Drawing rotate and resize helpers (`:161-365`) are still WebForms only. | |
| DATA-11 | Yes | The RockCleanup empty-attribute-value step uses `EFSqlFunctions.Checksum` on Core (DATA-14), and its image and avatar cache paths are mapped on Core. ProcessBIAnalytics no longer has a Power BI step, so nothing in it throws. | CollectHostingMetrics throws `NotSupportedException` on Core by design, because its counters only exist on .NET Framework. Not run. | `5240a13856`, `Rock/Jobs/RockCleanup.cs:1494-1529` |
| RPT-4 | Yes | `DataFilterComponent.GetRelatedDataViewId` is new, all 7 filters override or inherit it, and `DataFilterObsidianHelper.cs:217` sets `RelatedDataViewId` when saving through Obsidian. | Not run. | `345c938351` |
| COMM-3 | Partly | `CommunicationRecipientService` and `CommunicationResponseService` now build the photo URL with `RockApp.Current.ResolveRockUrl`. | The notify task still throws because `RealTimeHelper` is not initialized on Core (HOST-9). | `6af4be59b1` |
| LAVA-2 | Partly | `PageParameter`, `AddScriptLink` and `AddCssLink` use the request context on Core instead of throwing. `PageRoute` and `SetUrlParameter` work on Core (2026-12-25), and their integration tests run on both platforms. | The other filters in the gap row still throw. `AddScriptLink` and `AddCssLink` no longer throw on a web request, but the response ignores them until there is a page to add them to. | |
| LAVA-3 | Partly | `{% javascript %}` writes its script inline on Core, the same as `{% stylesheet %}`, which also fixes the `chart`, `googlemap`, `sparkline` and `wordcloud` shortcodes. All of the shortcode and `{% javascript %}` integration tests pass on net472 and net10.0 (2026-12-25). | Adding the script to the page head, once per `id`. | |
| LAVA-8 | Yes | `{% personalize %}`, `{% adaptivemessage %}` with segments, `AddSegment`, `AppendSegments` and `PersonalizationItems` work on Core. They use the segments, request filters and cookie of the current `RockRequestContext`. The integration tests, including the request filter and cookie ones that were skipped on Core, pass on both platforms (2026-12-25). | Whatever renders a page on Core has to write the segment cookie, as `RockPage` does. Until then the segments are read from the database on each page load. | |
| LAVA-10 | Yes | `ResolveRockUrl` and `GetCurrentThemeName` on `WebsiteLavaHost` no longer throw. The theme comes from the site of the current page. Without a request, URLs use `InternalApplicationRoot`, the same as WebForms. The integration tests pass on both platforms (2026-12-25). | Nothing. | |
| DATA-14 | Yes | `AttributeValueExpressionVisitor` uses `EFSqlFunctions.Checksum` on Core for `==` / `!=` on `Value`, and the CHECKSUM function registration was fixed (`IsBuiltIn`, `IsNullable( false )`, nvarchar(max)). | Not run. | `5240a13856` |
| DATA-16 | Yes | `EntitySearchHelper` applies `IncludePaths` with EF Core's string `Include`. | Not run. | |
| DATA-17 | Partly | `RunApplicationStartup` starts web farm stage 1, stage 2 starts stage 2, and shutdown calls `RockWebFarm.Shutdown`; all ran on 2026-11-16. | CPU and RAM node metrics are still WebForms only (`RockWebFarm.cs:159-181,750-810`). | |
| DATA-19 | Yes | `PostV136FixIncorrectERAStartDate` has no `#if` and no throw. | Not run. | |
| ENG-1 | Yes | `AchievementTypeService` has no `#if` and no throw, so the admin rebuild runs on Core. | Not run. | |
| LAVA-1 | Yes | On Core the `Attribute` filter's formatted path (`LavaFilters.cs:2271`) no longer throws. It calls the entity-aware `GetHtmlValue` when the field type implements `IEntityContextFieldType` and both the entity type and entity ids are known (only `LavaFieldType` does, so Lava attributes still render with `Entity` as a merge field), otherwise `field.GetHtmlValue`. `GetHtmlValue` was picked by auditing what the WebForms `FormatValue` returns with `condensed = false` across all 165 concrete field types: 145 return text (137 call `GetTextValue`, 6 return the raw value which equals their text, ConnectionTypeSettings returns raw GUIDs, MediaSelector returns encoded text) and 20 return HTML (AudioFile, AudioUrl, BackgroundCheck, BinaryFile, CheckList, ColorSelector, ConditionalScale, File, Html, Image, Label, Markdown, Matrix, MediaElement, Rating, SocialMediaAccount, StructureContentEditor, UrlLink, VideoFile, VideoUrl). `GetTextValue` would strip or flatten those 20 (Html and Markdown lose their markup, Image and File lose their links), while for most text types `GetHtmlValue` only HTML encodes the text. The block stays `REVIEW_NET` because the WebForms branch still calls `FormatValue`, which is going away. The 4 `LavaConditionalLogicTests` failures on net10 are gone. | Output differs from WebForms where the template is not HTML (SMS, push, plain text): text values are now HTML encoded, so `&`, `<` and quotes show as entities. Email, Asset and MediaSelector return markup from `GetHtmlValue` where WebForms returned text, and Memo is encoded unless allow HTML is on. Not run in a page. | |
| CORE-4 | Partly | **Personal links:** the .NET Core stub always returned no date for a person's last link change, so the browser kept showing its old copy of the links. Both platforms now share one `PersonalLinksHelper` in `PersonalLinkService.cs`, and the `.NG.cs` and `.WebForms.cs` files are gone. Core has no session, so it reads the date from the database each time. A new integration test passes on net472 and net10.0. **Slingshot photos:** `SlingshotImporter` now sets the file type of imported photos on Core. It uses `FileUtilities.GetImageMimeType` on the contents, then the file extension. The extension lookup has unit tests on net472 and net10.0; a full import has not been run on Core. **Person notes:** the workflow action sets `NoteUrl` on both platforms. | The other items in the gap row. | |
| GRP-3 | Yes | New `GeographyHelpers.GetDistanceInMeters` (Core only) calculates the distance between two points in memory with the haversine formula, within about half a percent of SQL Server. `Ncoa.cs`, `SignUpFinder.cs` and the mobile `GroupFinder.cs` use it. The mobile block had the same problem but was not in the original gap row. The other `Distance()` calls run inside database queries, which return meters. Two related problems are fixed too: the Group Finder and Group Type Map blocks read `GeoPoint.Coordinate` in queries, which EF Core cannot translate, and now read `GeoPoint.X` and `GeoPoint.Y`; and `LocationService.GetByGeoPoint` and `GetByGeoFence` set SRID 4326 on Core, because `WKTReader` leaves it unset. | Unit tests cover the helper and the NCOA campus check on net10.0. The new query properties were checked by looking at the SQL that EF Core generates. None of the four blocks has been run on Core. | `Rock/Core/Geography/GeographyHelpers.cs`, `Rock/Model/Core/Location/LocationService.cs` |
| CORE-1 | Partly | The blocks read points and fences with `GeographyHelpers.ParsePoint` and `ParsePolygon`, which set SRID 4326 and make the outer ring counter-clockwise. SQL Server rejects an SRID of 0, and EF Core throws on a clockwise fence. Every other place that reads Well Known Text uses them too. | Run both blocks on Core. The helpers are tested against SQL Server. | `Rock/Core/Geography/GeographyHelpers.cs` |
| RPT-3 | Yes | The three filters save drawn points and fences. | `Rock.Tests.Integration/Core/Model/GeographyTests.cs` passes on both platforms. The Obsidian editors have not been run on Core. | `Rock/Reporting/DataFilter` |
| RPT-5 | Yes | `GeoPoint.Buffer( meters )` ran in memory in degrees and the query threw. The Core side now uses `Distance( ... ) <= meters`, and returns the same people as SQL Server and WebForms. The Distance columns on reports also truncate now instead of rounding. | `Rock.Tests.Integration/Core/Model/GeographyTests.cs` passes on both platforms. | `Rock/Reporting/DataFilter/Person/DistanceFromFilter.cs`, `Rock/Reporting/DataSelect` |
| CORE-7 | Yes | Two geography problems that were not in the gap tables. Saving a visitor's location from an IP address lookup threw, because the parameter conversion in `DatabaseFacadeExtensions` left out the geography type name. `DbGeographyConverter` wrote GeoJSON instead of the JSON that WebForms writes. | `Rock.Tests.Integration/Core/Model/GeographyTests.cs` passes on both platforms. | `Rock/CoreShims/DatabaseFacadeExtensions.cs`, `Rock/Model/DbGeographyConverter.cs` |
| RPT-1 | Partly | `DataView.GetQuery` is now the same code on both platforms, in `DataView.Logic.cs`. `GetQuery()` no longer throws, `GetQuery( args )` respects Include Deceased, and the query carries the data view tag. A new integration test covers both calls on net472 and net10.0. | Saving persisted data views (`DataViewService.cs:353`). | |
| CRM-1 | Yes | `GetEmailTag` and the person photo helpers are now the same code on both platforms, in `Person.Logic.cs`. The email link works with a Communication Page and encodes the email address. New unit and integration tests cover both. | Not checked in a running Bio or Business Detail block. Photos still need the `GetAvatar` handler (WEB-1). | |
| SEC-1 | Partly | The current person, sign-out, two-factor state and session cookies are the same code on both platforms (`PersonSessionService`, `UserLoginService`, `UserLogin`). Change password, the mobile login and registration blocks, and phone identification (except at the "Identified" level) use it. | The `Login` block and the other items in the gap row. Not run with a real sign-in on Core. | |
| CORE-5 | Yes | `RockSerilogReader.GetLogFiles` sorted the rolled log file names with a culture comparison. .NET Core uses ICU even on Windows, and ICU sorts `x.log` after `x_001.log` (NLS sorts it before), so on Core the oldest file was read first and the log viewer paged the entries in the wrong order. The names are now sorted with `StringComparer.Ordinal`, which gives the NLS order for these names. Found by `RockLogReaderShouldReturnLogEntriesInCorrectOrder` on net10. | Other culture-sensitive `OrderBy` on strings were not scanned for the same ICU difference. | |
| TEST-1 | Yes | Rock.Tests and Rock.Tests.Shared build for net472 and net10.0, and every test passes on both. In the last run (2026-12-28) 5,944 tests passed on net472 and 5,631 on net10.0. The work also fixed product gaps (HOST-6 encryption keys, LAVA-1, CORE-5). | The difference is mostly WebForms-only tests (`NETFRAMEWORK` and `REVIEW_NETFRAMEWORK`), including the v1 REST controller tests and `ExternalRedirectStateCookieTests` (SEC-2). Static singletons (the encryption key cache, `IdHasher.Instance`) still cause test order effects and should move to DI singletons over time. | |
| TEST-2 | Yes | Rock.Tests.Integration builds for net472 and net10.0, and every test that is not skipped passes on both (full runs on 2026-12-27). The test database is built by the SQL migration runner on both platforms. | Tests that need WebForms or code with no Core version are inside `REVIEW_NETFRAMEWORK` or `NETFRAMEWORK`. `PhoneNumberFieldTypeTests` could be reworked against the Obsidian edit value methods to get its coverage back on Core. See "Integration tests on .NET Core". | `6060f6be55` |
| DATA-29 | Partly | 2026-12-03: the workflow log save hook (INT-21), `LearningClassService.Copy` and `PersonalizationSegmentDetail` now set the navigation property instead of a foreign key of 0. | Sites the scan could not see (collection-only parents, `AddRange`, ids passed through parameters, RockWeb WebForms code). | |
| DATA-30 | Partly | 2026-12-03: the `AsNoTracking` subqueries were removed in `AchievementAttemptService.GetOrderedAchieverAttempts` (INT-20), `ActivateActivityInOtherWorkflowOnMatch` and `StepTypeList`. | Latent cases left by choice: two public `AchievementAttemptService` helpers with no core callers, the `PersonService` name searches, and five data filters. | |
| DATA-31 | Yes | `SqlQuery` now matches EF6 in five more ways: it reads nullable enum columns (it threw, which affected the Login History, Connections Hub, Communication Entry Wizard and Group Placement queries), fills inherited properties (`FinancialAccountService.GetTree` returned every account with an `Id` of 0 and a new `Guid`), ignores the case of column names, closes the connection it opens, and accepts `{0}` placeholder values. `SqlQueryTests` runs the same 11 tests on net472 and net10. | None of the queries was run in its block on Core. | `Rock/CoreShims/DatabaseFacadeExtensions.cs` |
| DATA-32 | Yes | Creating the lazy loading proxy classes got slower with every class, because Castle put them all in one dynamic module. All 625 took over 30 seconds in total, spread over the first use of each entity type. `RockProxyFactory` now starts a new module every 25 entity types, which takes 1 to 3 seconds in total. It also cached its options by entity name, so a context that maps an entity with fewer navigations could stop those navigations from lazy loading in `RockContext`. They are now cached per EF entity type. `RockProxyFactoryTests` covers both. | None. The slowdown itself is in .NET, and .NET Framework has it too. | `Rock/CoreShims/RockProxyFactory.cs` |
| FLD-1 | Yes | The entity-aware `FormatValue` and `FormatValueAsHtml` overloads no longer take a `Control` and exist on both platforms (`FieldType.cs:176-223`). `AttributeValue`, `AttributeValueCache`, `AttributeCache` and `WorkflowAction` call them. The `Control` overloads are obsolete and only forward to them on .NET Framework. | Not run in a page. The [field type audit](field-type-format-value-audit.md) lists the field types where `FormatValue` differs from the `Get` methods. | `837b9d754d` |
| FLD-3 | Yes | `ValueAsFieldType` and `SortValue` no longer take a `Control`, and the field types that override them do so on both platforms, so `ValueAsType` and attribute sorting use typed values on Core. | Not run. | `837b9d754d` |
| FLD-5 | Yes | The custom grid column and option attributes are registered on both platforms (`Helper.cs:163-199`). | Not run. | `Rock/Attribute/Helper.cs` |
| FLD-8 | Yes | `FormatFilterValues` and `FormatFilterValueValue` have no `#if`. They use the condensed text of the value, so filter descriptions show names. | The overrides in the three `UniversalItem*PickerFieldType` files are still .NET Framework only, so those types use the base method on Core. The results have not been compared. | `Rock/Field/FieldType.cs:1093-1154` |
| CHK-1 | Yes | The selected area is read from the cookie on both platforms. | Not run. | `Rock/CheckIn/v2/CheckInManager.cs:156-165` |
| RPT-8 | Removed | Power BI was removed from Rock. The utility classes are obsolete stubs that throw on both platforms, and the blocks and webhook are gone. | Nothing. | `f9be198ec6` |
| API-3 | Partly | File results return the file contents on Core (`FileBlockActionResult.cs:121-138`). | `HttpContent` results. See the gap row. Downloads were not run. | `Rock/Blocks/FileBlockActionResult.cs` |
| SEC-4 | Partly | The common Lava merge fields, `LavaHelper.GetCurrentPerson` and `RockMessage.CurrentPerson` read the request context on Core, and `GroupMemberService.Archive` is compiled there and does the same. | Workflow initiators and the `Note` Lava properties. See the gap row. | `Rock/Lava/LavaHelper.cs`, `Rock/Communication/MediumComponent.cs:118-120`, `GroupMemberService.WebForms.cs` |
| DATA-10 | Partly | Browser session and person session ids are recorded on Core. | The other request values. See the gap row. | `Rock/Transactions/InteractionTransaction.cs` |
| LAVA-11 | Partly | The shortcode reads the session from the request context on both platforms. | Scripts and styles. See the gap row. | `Rock/Lava/Shortcodes/MediaPlayerShortcode.cs:413` |
| LAVA-12 | Partly | `Address` replaces `[[Longitude]]`, and `~~` in Lava file paths resolves to the theme of the current page. | The other items in the gap row. | `LavaFilters.Person.cs`, `WebsiteLavaFileSystem.cs` |

IDs are stable labels for discussion. They are grouped by area, not by order of work.

## Developer tasks

Well scoped pieces of work that can be handed to a developer to research or fix. Each entry has just enough to write a full task later; the details live in the gap rows it references.

| ID | Task | Gaps | Done when | Assigned | Status |
|---|---|---|---|---|---|
| TASK-1 | **Replace the custom Stream Chat fork with one cross-platform package.** Today net472 uses a custom-compiled fork of stream-chat-net (`libs/StreamChat/stream-chat-net.dll`, no source) and net10 uses the public `stream-chat-net` 2.17.0 package. The public package lacks what the fork adds: push notification settings (`UpdatePushNotificationSettingsAsync`), channel member push preferences (`UpdateChatChannelMemberPushPreferencesAsync`) and the channel type `Quotes` setting, which are `#if REVIEW_NETFRAMEWORK` in `StreamChatProvider.cs` (`:841`, `:2283` and `:3739`). The public package is also deprecated: its [GitHub repo](https://github.com/GetStream/stream-chat-net) is in maintenance mode and points new projects to [getstream-net](https://github.com/GetStream/getstream-net). Determine whether getstream-net covers those features and builds for both net472 and net10. Expect at least some API changes in `StreamChatProvider`. If it cannot, find the source for the custom fork and build a cross-platform (netstandard2.0 or net10) version. | COMM-2 | Both platforms reference the same Stream package, the `REVIEW_NETFRAMEWORK` blocks in `StreamChatProvider.cs` are gone, and chat app setup (`EnsureChatProviderAppIsSetUpAsync`) completes on Core. | | Not started |
| TASK-2 | **Move the `Global.asax` stage 2 startup and `Application_End` shutdown steps into `Rock.WebStartup`.** They are now `RockApplicationStartupHelper.RunApplicationStartupStage2( Assembly )` and `RunApplicationShutdown()`, so both platforms run the same sequence. Steps that only make sense on IIS or WebForms stay in `Global.asax` or inside `#if NETFRAMEWORK`. | HOST-1, HOST-5 | WebForms startup and shutdown behave as before, and on Core the entity, field and block types register, `IRockStartup` classes run, the scheduler starts, and shutdown stops the scheduler and the farm and drains the transaction queue. | | **Done.** Ran end to end on .NET Core on 2026-11-16. |
| TASK-4 | **Build the cross-platform SQL migration runner and schema drift check.** Implement the design in [SQL Migrations on .NET Framework](../../specs/completed/core/261027-sql-migrations-on-net-framework.md) (which replaced the earlier Cross-Platform SQL Migrations draft): a new multi-targeted migrations assembly, a set-based runner (generalized from `RunPluginMigrations`) ordered by target Rock version then migration ID and called from `RunApplicationStartup` on both platforms, the EF6 cut and baseline, and the required CI drift and commute checks. Resolve the spec's open questions first (history table, ID format, cut version, upgrades from before the cut, drift check approach). | DB-1, DB-2 | Both platforms install and upgrade a database through the new runner; EF6 `DbMigrator` is no longer called at runtime; a new install builds from the baseline; CI fails when the migrated schema differs from the EF Core model or when concurrent migrations do not commute; the `/migration` skill writes migrations in the new format. | | **Done** (2026-11-25). As built: the runner is in `Rock/Data` (set-based, version then ID order, each migration and its history row in one transaction, `sp_getapplock` across web farm nodes); migrations live in `Rock.Data.Migrations` with a baseline at a released version and every later EF6 migration converted with its original ID; Rock's HotFixes are converted and `Rock/Plugin/HotFixes` and the EF6 `Rock.Migrations` project are removed; `RunSqlMigrations` is called from `RunApplicationStartup`; the integration tests build their database with the runner; the mapping check, name ratchet and commute check exist as tests; `/migration` is rewritten. The code avoids EF types so it builds on both platforms. `Rock.Data.Migrations` builds for net10, and the startup and integration test database code builds on net10 (see DB-1 in Fix progress). **Ran:** a new install, a restart and an upgrade on .NET Core on 2026-11-25 (see DB-1). Also on 2026-11-25: the test database image (`rockrms/tests-integration:20261120205921-69`) was built from net10 by the integration tests, and the unused EF Core migration scaffolding in `Rock/CoreShims` was removed. Also on 2026-11-25 the schema check (`Dev Tools/schema-check`) was made to build for net10 with a new `EfCoreModelAdapter`, which reads EF Core's relational model into the same `SchemaExpectedModel` as the EF6 adapter; the tool and `MigratedDatabaseSchemaChecksTests` pick the adapter for their platform. The first EF Core run found five many-to-many join tables whose primary key column order differed from the database (EF Core orders join keys by name; EF6 used left key then right key), so `ContentChannelAssociation`, `ContentChannelCategory`, `GroupTypeAssociation`, `LavaShortcodeCategory` and `PersonalizationSegmentCategory` now set their key in the database's order. On 2026-12-02 nearly all of the allow list issues were fixed, including the EF6 `BirthDateDim` foreign key behind the three `AnalyticsDim*.BirthDateDim_DateKey` entries, and the schema check tests now pass on both net472 and net10. The baseline tool (`Dev Tools/baseline-tool`) builds for both since 2026-12-27 (`40c1fd8d33`). |

## P1 gaps

| ID | Gap | Key files | What breaks on .NET Core | Branch | Effort | Fixed |
|---|---|---|---|---|---|---|
| HOST-1 | Startup items left on Core | `Rock.WebStartup/RockApplicationStartupHelper.cs:140,478,905,1702` | Startup and shutdown run on Core. What is left is small: the `Run.Migration` check and `MigrationLog.csv` use the bin folder instead of the web root, `DisableDistributedLocking` is read from `ConfigurationManager`, and the shutdown reason is always `None`. | None | S | Partly |
| HOST-2 | Entity save hook registration | `Rock.WebStartup/RockApplicationStartupHelper.cs` (`ConfigureEntitySaveHooks`), `Rock/Data/DbContext.cs:87,156` | Fixed. See Fix progress. | None | S | Yes |
| HOST-3 | Message bus not started | `Rock.WebStartup/RockApplicationStartupHelper.cs` (`RunApplicationStartup`), `Rock/Bus/RockMessageBus.cs`, `Rock/Bus/Transport/Component/AzureServiceBus.cs:139` | Fixed. See Fix progress. The Azure Service Bus transport still skips queue and topic setup on Core. | None | S | Yes |
| HOST-5 | Job scheduler not started; core job types not resolved | `Rock.WebStartup/RockApplicationStartupHelper.cs` (`ApplicationStartupStage2`), `Rock/Model/Core/ServiceJob/ServiceJobService.cs:392-499`, `Rock/Model/Core/ServiceJob/ServiceJob.Logic.cs:38-56` | The scheduler now starts on Core when scheduled jobs are enabled (stage 2). `GetCompiledType` now resolves core jobs. See Fix progress. Plugin jobs in `RockWeb/Plugins` are not found on Core yet. | None | S | Yes |
| HOST-6 | Settings still read from `ConfigurationManager` | `PackageDetail.cs:354`, `StoreImage.cs:54`, `StoreServiceBase.cs:50`, `SparkLinkHelper.cs:79,97`, `ContentLibraryApi.cs:169`, `GroupService.cs:1936`, `ObservabilityHelper.cs:121`, `RockWebFarm.cs:991`, `SqlServerDistributedLockProvider.cs:448`, `RockApplicationStartupHelper.cs:478`, `RockInstanceConfig.cs:55-61`, `SystemInformation.cs:172`, `SystemSettings.cs:285-332` | Initialization settings, encryption keys and the IdKey salt come from `IInitializationSettings` on Core (see Fix progress), but these still read `ConfigurationManager` and get nothing: `RockStoreUrl`, `SparkApiUrl` (null, so the version update notification fails at startup), `AllowDuplicateGroupMembers`, `ObservabilityServiceName`, `WebFarmJobRunner`, `RockDistributedLockMaxPoolSize`, `DisableDistributedLocking`, the connection string checks in `RockInstanceConfig` and `SystemInformation`, and `SystemSettings.GetValueFromWebConfig`. | None | M | Partly |
| HOST-7 | Lava engine initialization | `Rock.WebStartup/RockApplicationStartupHelper.cs` (`InitializeLava`), `Rock/Lava/LavaEngineFactory.cs` | Fixed. See Fix progress. | None | S | Yes |
| DB-1 | Database install and migrations on Core | `Rock/Data/SqlMigrationRunner.cs`, `Rock.Data.Migrations`, `Rock.WebStartup/RockApplicationStartupHelper.cs` (`RunSqlMigrations`) | Mostly resolved by TASK-4: EF6 migrations are gone and the SQL migration runner runs `Rock.Data.Migrations` (now built for net10) from `RunApplicationStartup` on both platforms. On 2026-11-25 it built a new database from empty on Core, restarted against it, and upgraded an existing database, all with no errors. The unused EF Core migration scaffolding in `Rock/CoreShims` was removed; **do not call `Database.Migrate()`**. See Fix progress and TASK-4, and the design in [SQL Migrations on .NET Framework](../../specs/completed/core/261027-sql-migrations-on-net-framework.md). | None | L | Yes |
| DB-2 | Plugin migrations on Core | `Rock/Plugin/Migration.cs:131-380`, `RockApplicationStartupHelper.cs` (`MigratePlugins`, `RunPluginMigrations`) | Plugin migrations compile on Core and run at startup; HotFixes 343 to 345 were applied on Core on 2026-11-16, before Rock's HotFixes were removed. Plugin migrations that call the EF6 schema helpers (`CreateTable`, `AddColumn` and similar, now `#if REVIEW_NETFRAMEWORK`) will fail on Core. **Plugin breaking change to plan:** `Rock.Plugin.Migration` exposes public `SqlConnection` / `SqlTransaction` properties typed from the deprecated `System.Data.SqlClient`, and the runner opens its connection with it. This works on net10 today (Rock references `System.Data.SqlClient` 4.8.6), but it should move to `Microsoft.Data.SqlClient`. That changes public property types, so do it while plugins have to recompile for net10 anyway. Note that `Microsoft.Data.SqlClient` defaults to `Encrypt=true`, which can break connection strings that work today. **Since TASK-4:** Rock's HotFixes are converted to `Rock.Data.Migrations` and `Rock/Plugin/HotFixes` is removed, so only third-party plugin migrations use `Rock.Plugin.Migration`; the EF6 schema helper gap stays for them. | None | M | Partly |
| DB-3 | Rock updates and Rock Shop package installs | `Rock.Update` (net472), `RockWeb/Blocks/Core/RockUpdate.ascx.cs`, `Rock/Store/InstalledPackageService.cs:45,121` | No way to apply Rock updates. The "replace bin, IIS recycles" model does not apply to Kestrel, and `Rock.Update` is net472 only. The installed packages file now resolves through `RockApp.Current.MapPath` (`InstalledPackageService.cs:45,121`), so that list should load (not run). | None | L | Partly |
| SEC-1 | Sign-in | `Rock.Blocks/Security/Login.cs` (whole file), `Rock.Blocks/Security/AccountEntry.cs:643`, `PhoneNumberIdentification.cs:509`, `Rock/Security/Authorization.cs:986-1013,1085`, `Rock/Mobile/MobileHelper.cs:65-70,232-235` | There is no sign-in page, because the whole `Login` block is .NET Framework only. Finishing account registration throws when the person is signed in (`AccountEntry.cs:643`), although its .NET Framework side only uses `PersonSessionService`, so it looks like a small fix. Phone identification throws only at the "Identified" level, which needs `Authorization.SetUnsecurePersonIdentifier`; it uses up the verification code first, so a retry needs a new code. The browser recognition cookie is .NET Framework only. `MobileHelper.GetCurrentApplicationSite` always returns null, so the mobile shell is not recognized, and the obsolete `GetAuthenticationToken( string )` throws. | None | M | Partly |
| API-1 | REST API authentication and pipeline | `Rock.Rest/Filters/AuthenticateAttribute.cs`, `Rock/Model/CMS/RestController/RestControllerService.cs` (`RegisterControllers`), `Rock.Rest/EnableCorsFromOriginAttribute.cs` | API sign-in is fixed except for OIDC tokens, which wait for SEC-3. See Fix progress. The CORS settings and the logging of unhandled API exceptions have no Core version. RestController/RestAction rows (used for security) are never synced, and the "Refresh" button throws. The WebForms sync deletes the rows of every endpoint it does not find, so a port must not delete the v1 rows while the v1 controllers are not built on Core. Plugin controllers are not discovered. | None | M | Partly |
| WEB-1 | File and image handlers (.ashx) have no Core equivalent | `RockWeb/GetImage.ashx`, `GetFile`, `GetAvatar`, `FileUploader`, `ImageUploader`, `GetAsset`, `GetQRCode`, `GetCommunication`, `GetChannelFeed`, `GetEventCalendarFeed`, `GetPersonGroupScheduleFeed`, `GetVideoEmbed`, `GetBackgroundCheck` (about 4,800 lines in App_Code), `Rock/Utility/FileUrlHelper.cs:85-182`, `Rock/Model/Core/BinaryFile/BinaryFileService.WebForms.cs` (removed) | Uploads, every image/avatar/file URL, iCal and RSS feeds, QR codes and "view in browser" emails return 404. 32 Obsidian files and 62 C# files in `Rock` and `Rock.Blocks` mention `.ashx` URLs. | None (confirm whether Page Engine plans to own any of these) | L | No |
| WEB-2 | Person picker search endpoint compiled out | `Rock.Rest/v2/ControlsController.cs:11520-11544` | `/api/v2/Controls/PersonPickerSearch` chains to the removed v1 `PeopleController.SearchForPeople`. The person picker is used by 62 Obsidian block files. Move the search logic out of v1. | None | S | No |
| WEB-3 | URL generation and route handling | `Rock/Web/RockRouteHandler.cs` (whole file), `Rock/Web/PageReference.cs:671`, `Rock/Web/Cache/Entities/SiteCache.cs:680-727`, `Page.SaveHook.cs:60-86`, `PageRoute.SaveHook.cs:42-61`, `PersonToken.WebForms.cs` (`ObfuscateRockMagicToken`) | `BuildUrlEncoded` throws. Route edits are not applied until a restart (CMS-1). `GetLoginUrlWithReturnUrl` leaves out the return URL. `ObfuscateRockMagicToken` only handles the query string; it must also look up the route of the URL, as it does on WebForms. The routing, 404 and shortlink logic in `RockRouteHandler` has no Core version. | **Page Engine** | L | Partly |
| FLD-1 | Entity-aware `FormatValue` / `FormatValueAsHtml` | `Rock/Field/FieldType.cs:176-223` | Fixed. See Fix progress. | None | S | Yes |
| FLD-2 | Single-Select and Multi-Select config conversion is WebForms only | `Rock/Field/Types/SelectSingleFieldType.cs:407,448`, `SelectMultiFieldType.cs:357,404` | On Core the `values` qualifier is not converted to the JSON that Obsidian expects, so every Single/Multi-Select attribute fails to render or edit. Non-UI code; just move it out of the `#if`. | None | S | No |
| LAVA-1 | `Attribute` filter default path throws | `Rock/Lava/Filters/LavaFilters.cs:2271` | Fixed with `GetHtmlValue`. See Fix progress. | None | S | Yes |
| LAVA-2 | Page and request filters throw | `LavaFilters.cs`: `PageRedirect` 2592, `AddMetaTagToHead` 3377, `AddLinkTagToHead` 3403, `SetPageTitle` 3442, `WriteCookie` 3541, `ReadCookie` 3583, `Client` 3629, `Page` 3737, `AddResponseHeader` 3879, `AddQuickReturn` 4566 | These still throw, **including in emails, workflows and jobs** where WebForms was a silent no-op, and the default Lava error strategy replaces the whole output with the error. Quick fix: make them no-ops (several already have Core code after the throw). Full behavior needs the page response. `PageParameter` works on Core. `AddScriptLink` and `AddCssLink` do nothing without a request, the same as WebForms, and their output is ignored on a web request until there is a page to add it to. When `ReadCookie` and `Client` are written for Core, keep their `PersonTokenScope.IsActive` checks and turn on their tests in `PersonTokenScopeTests`. | **Page Engine** for full; no-op is None | S (no-op) / M | Partly |
| LAVA-3 | `{% javascript %}` block does not add to the page head | `Rock/Lava/Blocks/JavascriptBlock.cs` (`WriteScript`) | The block no longer throws. It writes the script where the block is, so a script with an `id` that is used more than once is repeated instead of added once. See Fix progress. | Page Engine (head) | S | Partly |
| RPT-1 | Persisted data views and `DataView.GetQuery` | `Rock/Model/Reporting/DataView/DataViewService.cs:353-458`, `Rock/Jobs/UpdatePersistedDataviews.cs` | `UpdatePersistedDataviews` fails on every run and consumers keep reading the **stale** snapshot (silent). The `GetQuery` part is fixed, see Fix progress. Port the persisted MERGE off `ToObjectQuery`. | None | M (persist) | Partly |
| GRP-1 | Removing a group member with history throws | `Rock/Model/Group/GroupMember/GroupMemberService.cs:637`, mobile `GroupMemberEdit.cs:557` | Fixed. See Fix progress. | None | S | Yes |
| CORE-1 | Saving a Location or Device throws | `Rock.Blocks/Core/LocationDetail.cs`, `Rock.Blocks/Core/DeviceDetail.cs` | Fixed, but the two blocks have not been run on Core. See Fix progress. | None | S | Partly |
| CRM-1 | Person email link throws on Bio and Business Detail | `Rock/Model/CRM/Person/Person.Logic.cs` (`GetEmailTag`), `Rock.Blocks/Crm/PersonDetail/Bio.cs:831`, `Rock.Blocks/Finance/BusinessDetail.cs:392` | With a Communication Page configured, `GetEmailTag` threw and broke the person profile Bio block. Fixed, see Fix progress. | None | S | Yes |
| FIN-1 | Hosted and webhook payment gateways | `Rock/Financial/IHostedGatewayComponent.cs`, `IWebhookGatewayComponent.cs` (whole files), `Rock.Blocks/Finance/UtilityPaymentEntry.cs:1448-1479,1516-1557`, `ScheduledTransactionEditV2.cs:1571-1680`, `Rock.Blocks/Event/RegistrationDetail.cs:3412-3418`, `FinancialPersonSavedAccountService.cs:287-364,378-446`, `Rock.NMI`, `Rock.PayFlowPro` (net472) | Utility Payment Entry throws on load, Scheduled Transaction Edit cannot update, saved accounts cannot be created from tokens, and there are no gateway webhooks. Registration Detail turns off Process Payment. Only the test gateways load on Core. Non-UI members (`CreateCustomerAccount`, `GetEarliestScheduledStartDate`, `GetSupportedHostedGatewayModes`, `HandleWebhook`) are trapped in the WebForms interface. There is no Obsidian Transaction Entry block. | None | L | No |
| COMM-1 | Email transports not tested on Core | `Rock.Mailgun`, `Rock.SendGrid` | Both load on Core and are listed as transports, but neither has sent an email on Core. (Mandrill is not a gap: it was retired in `fb480396e1`.) | None | S each | No |
| DATA-20 | Lazy loading on no-tracking entities throws | `Rock/Rock.csproj` (EF Core packages), `Rock/Data/DbContext.cs` (`UseLazyLoadingProxies`), `Rock/Web/Cache/EntityCache.cs` (`GetMany`) | Fixed by moving to EF Core 10. See Fix progress. | None | M | Yes |

## P2 gaps

| ID | Gap | Key files | What breaks on .NET Core | Branch | Effort | Fixed |
|---|---|---|---|---|---|---|
| HOST-9 | Real-time engine missing | `Rock.csproj` (removes `RealTime/AspNet/**`), `Rock/RealTime/RealTimeHelper.cs` | `RealTimeHelper` throws "not initialized" at 25 to 39 call sites (check-in kiosk and cloud print monitor, roster, group scheduler, SMS conversations, communication wizard, interactive experiences, bulk import progress). Needs an ASP.NET Core SignalR engine. | None | L | No |
| HOST-10 | HTTP module pipeline and error handling | `Rock/Web/HttpModules/RockGateway.cs`, `ResponseHeaders.cs` (whole files), `HttpModuleComponent.cs:26-43`, `Global.asax.cs:640,839` | Missing: request observability and tracing, request logging, IP geolocation, dynamic CSS processor, `/.well-known/security.txt`, admin-configured response headers (often security headers), unhandled exception logging with email notification. | None | M | No |
| HOST-12 | Inbound webhooks | `RockWeb/Webhooks/Twilio.ashx`, `TwilioSms`, `TextToWorkflowTwilio`, `Mailgun`, `TwilioSendGrid`, `Checkr`, `LaunchWorkflow`, `Lava` | Inbound SMS and status, email bounce/open/click tracking, Checkr results, workflow launch and Lava webhooks are missing. Only `v2/Chat/Webhook` exists and it throws (`Rock.Rest/v2/ChatController.cs:72`). P1 for churches using SMS. | None | M | No |
| API-2 | v1 endpoints still called by current clients | Obsidian: `GroupMap/mapPanel.partial.obs:761,847,851,1022`, the GroupScheduler partials `occurrence`, `scheduledResource`, `provideLocations` and `selectIndividuals`, `slidingDateRangePicker.obs:151`, `StepProgramDetail/viewPanel.partial.obs:667`, `personAvatar.obs:135`, `streakDetail.obs:160`, `AchievementAttemptDetail/viewPanel.partial.obs:110`, `accountEntry.obs:180`, `familyPreRegistration.obs:755`, `phoneNumberSection.partial.obs:96`. Mobile shell: `api/mobile/GetLaunchPacket`, `Login`, `Interactions`. | Group map, Group Scheduler, sliding date range text, person popups, username availability and click-to-call fail. **The Rock Mobile app cannot launch** (P1 if mobile is in scope). Generic CRUD has v2 parity. | None | M | No |
| API-3 | Block action result types | `Rock/Blocks/BlockActionResult.cs:193`, mobile `LavaItemList.cs:168`, `CalendarEventList.cs:383`, `CalendarView.cs:399` | Results made from `HttpContent` throw. Three mobile blocks use them. | None | S | Partly |
| API-4 | v2 JSON output differs from WebForms | `Rock.Rest/CrudEndpointHelper.cs` (search), `Rock.Rest/Utility/ApiPickerJsonMediaTypeFormatter.cs` | Entity search uses `System.Text.Json` on Core instead of the shared Newtonsoft settings. The settings WebForms uses (`RockOrganizationDateTimeJsonConverter`, `ExcludeNavigationPropertiesContractResolver`) are only applied by the WebForms formatter. Put them in one place that both platforms use. | None | S | No |
| API-5 | `RockCacheability` sets its header too late | `Rock.Rest/Filters/RockCacheabilityAttribute.cs` | The filter sets the header after the action ran, which needs checking on Core. WebForms adds it to every request in `WebApiConfig`, which Core does not use. | None | S | No |
| API-6 | v2 People POST ignores phone numbers | `Rock.Rest/v2/Models/PeopleController.cs` (`PostItem`), `Rock.Rest/IncludeRelatedRecordsAttribute.cs` | Silent. `[IncludeRelatedRecords]` is only read by the WebForms `RockFormatterParameterBinding`, so on Core the phone numbers a client sends are dropped: they are not saved and the mobile number is not used to find the person (from reading the code, not run). `PeoplePostItemTests` and `IncludeRelatedRecordsAttributeTests` only run on net472. | None | S | No |
| SEC-2 | External login providers | `Rock/Security/Authentication/OidcClient.cs:785,842,857`, `ActiveDirectory.cs:178-310`, `ExternalRedirect/ExternalRedirectStateCookie.cs:63-130`, `Google.cs`, `Facebook.cs`, `Twitter.cs` | OIDC client login fails (cookie helpers throw). Active Directory throws. **Google, Facebook and Twitter always fail**, both when starting a sign-in and when the provider returns: they keep their state in `ExternalRedirectStateCookie`, which uses `System.Web` cookies and is a stub on Core. Google and Facebook also throw when no success URL is passed. The Auth0 provider uses the same class, but its project is net472 only. Nothing reaches these providers on Core until `Login.cs` is built there (SEC-1). | None | S | No |
| SEC-3 | Rock as an OIDC/OAuth server | `Rock.Oidc` (net472, OWIN) | Third-party apps using Rock as identity provider stop working. Rewrite on something like OpenIddict. | None | L | No |
| SEC-4 | Current person fallback not ported | `Rock/Model/Workflow/Workflow/Workflow.WebForms.cs` (called at `Workflow.Logic.cs:234`), `Rock/Model/Core/Note/Note.WebForms.cs` | Workflows get no initiator, because `SetInitiator` is in a file that Core does not build. The `Note` Lava properties, such as `ViewableChildNotes`, are missing for the same reason. Both are silent. Both files already read the request context, so moving the members into the main files should be enough. | None | S | Partly |
| DATA-1 | Queryable attribute values not mapped in EF Core | `Rock/Data/RockContext.cs:436` (`ConfigureEntityAttributes`), `RockApplicationStartupHelper.cs:1830` (`InitializeQueryableAttributeValues`), callers `GroupFinderHelper.cs:186-297`, `Rock/Attribute/Helper.cs:1199` | Fixed. See Fix progress. | None | M | Yes |
| DATA-2 | `DecimalPrecisionAttribute` ignored | `Rock/Data/DecimalPrecisionAttributeConvention.cs` (whole file), `RockContext.cs:359` (`ApplyDecimalPrecisionAttributes`) | Fixed. See Fix progress. | None | S | Yes |
| DATA-3 | Achievements not processed on save | `Rock/Data/DbContext.cs:1260-1264` | Fixed. See Fix progress. | None | S | Yes |
| DATA-4 | Many-to-many change detection missing | `Rock/Data/DbContext.cs:713-715,2002-2111` (`DetectImpliedRelationshipChanges`) | An entity whose only change is a many-to-many add/remove is not marked modified, so PreSave, cache refresh and hooks do not run. Silent. | None | M | No |
| DATA-5 | SQL UDFs not registered | `Rock/Data/RockContext.cs` (`HasDbFunction` for `RockUdfHelper`), `Rock/Data/Udf/*StoreFunctionInjectionConvention.cs` (EF6 only), `AddressSelect.cs`, `InGroupGeofenceGroupTypeSelect.cs` | Rock's own SQL functions now work on Core, so the report "Address" and geofence columns run (see Fix progress). Plugin `IRockStoreModelConvention` conventions are still EF6-only, so plugins that add SQL functions cannot on Core. | None | S to M | Partly |
| DATA-6 | `LinqRuntimeTypeBuilder` throws | `Rock/Data/LinqRuntimeTypeBuilder.cs:54,86`, `Report.WebForms.cs:156` (compiled on Core) | Fixed. See Fix progress. | None | S | Yes |
| DATA-7 | Asset storage | `Rock/Storage/AssetStorage/AmazonS3Component.cs` (whole file), `AzureCloudStorageComponent.cs:333,571-606`, `GoogleCloudStorageComponent.cs:366-400,428-451`, `FileSystemComponent.cs:490-496`, `AssetStorageComponent.cs:443` (`GetFileTypeIcon`), `Rock/Storage/Provider/AzureBlobStorage.cs:128-132`, `GoogleCloudStorageProvider.cs:248` | No S3 asset provider. Listing Azure or Google folders throws, Google upload throws, and file system thumbnails are never created. Every file gets the same generic icon. Files uploaded to Azure or Google storage get no useful content type. Root causes: `System.Web.MimeMapping` and ImageResizer. | None | M | No |
| DATA-8 | `FileUtilities` disabled | `Rock/Utility/FileUtilities.cs:161-208,236-365` | `ScrubFileName` and the content-type helpers work on Core. Still missing: the upload stream handling (`GetFileContentStream`, EXIF rotate, resize), which is tied to `HttpPostedFile` and System.Drawing. Needed by WEB-1. | None | S | Partly |
| DATA-9 | Image resize on upload | `Rock/Model/Core/BinaryFile/BinaryFile.SaveHook.cs:87-147` (`PreSave`) | The max width and height of a binary file type are ignored, with no error, so images are stored full size. The resize code uses ImageResizer, which is .NET Framework only. The code just above it reads the image size with `System.Drawing.Bitmap`, which only works on Windows. The four resize tests in `BinaryFileTests` are .NET Framework only (`REVIEW_NETFRAMEWORK`) until this is written; turn them back on with it. Other code that needs the same image library: LAVA-9, DATA-7 (asset thumbnails), DATA-8 (`FileUtilities` rotate and resize), CORE-4 (video thumbnails) and WEB-1 (`GetImage` resizing). | Decision on the image library (on hold because of the ImageSharp license) | S | No |
| DATA-10 | Interactions lose request data | `Rock/Transactions/InteractionTransaction.cs:588-673` | Interactions are saved without URL, user agent, IP address, person alias or page title. Silent. | Page Engine (page title) | S | Partly |
| DATA-11 | Jobs that throw on Core | `Rock/Jobs/ProcessBIAnalytics.cs`, `CollectHostingMetrics.cs`, `RockCleanup.cs:1494-1529` | Fixed, except CollectHostingMetrics, which is .NET Framework only by design. See Fix progress. | None | S | Yes |
| DATA-12 | Census / postal code import uses EPPlus | `AnalyticsSourcePostalCode.Logic.cs:172-224`, `Rock/Jobs/PostInstallDataMigrations.cs`, `UpdateAnalyticsSourcePostalCode.cs` | Throws on Core. On a fresh install, `PostInstallDataMigrations` would fail at the zip code step and retry forever. Use the OpenXml SDK. | None | S to M | No |
| FLD-3 | Typed and sort values | `Rock/Field/FieldType.cs:234,241`, `AttributeValueCache.cs:129,144`, `AttributeCache.cs:430,446` | Fixed. See Fix progress. | None | S | Yes |
| FLD-4 | `GetTextValue` overrides trapped in `#if NETFRAMEWORK` | `CategorizedDefinedValueFieldType.cs:641`, `MonthDayFieldType.cs:71`, `TimeZoneFieldType.cs:85` | Raw Ids instead of names. **Persisted values computed on Core are written to the shared DB with raw values**, which WebForms then displays. | None | S | No |
| FLD-5 | Custom grid block attributes | `Rock/Attribute/Helper.cs:163-199` | Fixed. See Fix progress. | None | S | Yes |
| FLD-6 | Workflow Text-or-Attribute field type has no Obsidian editor | `Rock/Field/Types/WorkflowTextOrAttributeFieldType.cs` | About 50 workflow action settings cannot be edited without the WebForms workflow designer. Blocked on an Obsidian Workflow Type Detail. | None | M | No |
| FLD-7 | Time zone ids on Linux | `TimeZoneFieldType.cs` | Stored Windows time zone ids are matched against `TimeZoneInfo.GetSystemTimeZones()`, which returns IANA ids on Linux. Only matters if Core runs on Linux. | None | S | No |
| RPT-2 | No Obsidian Data View Detail or Report Detail | `RockWeb/Blocks/Reporting/DataViewDetail.ascx`, `ReportDetail.ascx`, `DynamicReport.ascx`; backend ready in `Rock/Reporting/ObsidianReportGridBuilder.cs` | Nobody can create or edit a data view or report on Core. All 116 data filters (113 with Obsidian UI) and 56 data selects (38 with Obsidian UI) are unreachable. Likely P1 for most churches. | None | L | No |
| RPT-3 | Saving a drawn geofence or point throws | `DataFilter/Person/DistanceFromFilter.cs`, `DataFilter/Group/DistanceFromFilter.cs`, `DataFilter/Person/InLocationGeofenceFilter.cs` | Fixed. See Fix progress. | None | S | Yes |
| RPT-4 | `RelatedDataViewId` not set by 7 filters | `OtherDataViewFilter.cs`, `NotInOtherDataViewFilter.cs`, `Person/GroupDataViewFilter.cs`, `Person/GroupMemberDataViewFilter.cs`, `Person/LocationDataViewFilter.cs`, 2 ConnectionRequest filters | Fixed. See Fix progress. | None | S | Yes |
| RPT-5 | Person Distance From filter throws | `DataFilter/Person/DistanceFromFilter.cs` | Fixed. See Fix progress. | None | S | Yes |
| RPT-6 | Metric editing | `RockWeb/Blocks/Reporting/MetricDetail.ascx` | Metrics cannot be created or edited. Data logic is cross-platform (`Rock/Chart/MetricChartDataSourceBuilder.cs`). The metric dashboard widgets (`Rock/Reporting/Dashboard/*.cs`) are **retiring in v21** in favor of the Lava Chart shortcode, so only MetricDetail needs a port. | None | M | No |
| COMM-2 | Rock Chat push features | `Rock/Communication/Chat/Stream/StreamChatProvider.cs:841-917,2283-2343,3739`, `Rock/Communication/Chat/ChatHelper.cs` | Chat runs on Core against the public `stream-chat-net` 2.17.0 package, but the custom fork's features are missing: push notification settings and member push preferences throw `NotSupportedException`, and the channel type `Quotes` setting is skipped. Push settings are step 2 of `ChatHelper.EnsureChatProviderAppIsSetUpAsync`, so chat app setup fails there on Core and the role and grant steps never run. Member syncs that enforce push preferences record an exception. Deferred to TASK-1 (the fork has no source). | None | L | Partly |
| COMM-3 | Real-time SMS conversation notifications | `CommunicationService.cs:800,841,877,914` | Every SMS sent or received still throws in the notify task (caught and logged) because `RealTimeHelper` is not initialized (HOST-9), so live conversation updates never arrive. Resolves with HOST-9. | None | S | Partly |
| GRP-2 | Group Sync account creation | `Rock/Model/Group/GroupSync/GroupSyncService.cs:358` | With "Add User Accounts During Sync" on, sync throws for each new person without a login. Use `Password.GeneratePassword`. | None | S | No |
| GRP-3 | In-memory distance math is planar | `Rock.Blocks/Engagement/SignUp/SignUpFinder.cs:1315-1319`, `Rock.NCOA/Ncoa.cs:418-422,836-840`, `Rock/Blocks/Types/Mobile/Groups/GroupFinder.cs:803-812` | NetTopologySuite in-memory `Distance()` is degrees, not meters. Sign-Up Finder distances are near 0. **NCOA "close to campus" is nearly always true**, which changes who gets inactivated. Silent. | None | S | Yes |
| CORE-2 | Exception log has no request context | `Rock/Model/Core/ExceptionLog/ExceptionLogService.cs:481-526,544-606`, removed `ExceptionLogService.WebForms.cs` | No page URL, query string, form, cookies, server variables, person, site or page on Core exceptions. | Page Engine (page/site ids) | S to M | No |
| CMS-1 | Route save hooks, route validation, themes | `Page.SaveHook.cs:60-86`, `PageRoute.SaveHook.cs:42-61`, `PageRoute.cs:77`, `Rock/Data/RouteAttribute.cs` (whole file), `ThemeService.cs:55-122`, `SystemInformation.cs:316-354` | Route edits are not applied, invalid route patterns can be saved, `UpdateThemes` is a no-op. | **Page Engine** | M | No |
| WF-1 | Workflow Entry when login is required | `Rock.Blocks/Workflow/WorkflowEntry.cs:1538-1542` | Anonymous visitor on a login-required workflow gets an exception instead of a login redirect. | Page Engine | S | No |
| MOB-1 | Mobile blocks and admin | `Rock/Blocks/Types/Mobile/Finance/Giving.cs` (whole file), `Rock.Blocks/Mobile/Connection/*.cs` (6 whole files), `MobileApplicationDetail.cs`, `MobileDeepLinkDetail.cs` (whole files), `RockMobileBlockTypeCustomSettingsProvider.cs`, `Rock/Web/HttpModules/DeepLinks.cs` | Mobile giving, mobile Connection blocks, mobile app and deep link admin, the "Mobile Settings" tab, and `apple-app-site-association` / `assetlinks.json` are missing. Main cause: Rock.Blocks references `Rock.Common.Mobile` only for net472 (`Rock.Blocks.csproj:38-41`). | Page Engine (settings UI) | M | No |
| LAVA-4 | `{% stylesheet %}` LESS not compiled | `Rock/Lava/Blocks/StylesheetBlock.cs:73-227` | `compile:'less'` silently emits raw LESS; output is always inline. dotless is net472 only. | Page Engine (head); compiler None | M | No |
| LAVA-5 | `{% httpresponse %}` throws | `Rock/Lava/Blocks/HttpResponse.cs:73-109` | Breaks Lava Applications and HTMX endpoints. | **Page Engine** | S to M | No |
| LAVA-6 | Entity commands ignore or throw on request options | `RockEntityBlock.cs:168-171,251-266,815-850`, `RockEntityModifyBlock.cs:170-175,891-913`, `RockEntityDeleteBlock.cs:173-178,658-680` | `dynamicparameters` is ignored on read (unfiltered results, silent) and throws on modify/delete. `clientvalidationenabled` throws on validation failure. | Partly Page Engine (headers) | S | No |
| LAVA-7 | `renderlavaendpoint` throws | `Rock/Lava/Blocks/RenderLavaEndpoint.cs:165-193` | Embedding a Lava Application endpoint throws. Core helper already exists in `LavaApplicationRequestHelpers.cs:146-205`. | None | S | No |
| LAVA-8 | Personalization | `Rock/Net/RockRequestContext.cs` (`GetPersonalizationSegmentIds`) | Fixed for the Lava blocks and filters. See Fix progress. | None | S | Yes |
| LAVA-9 | `ZebraPhoto` and `GetResized` / `Base64Encode` | `LavaFilters.Person.cs:799-1015` (`ZebraPhoto`), `LavaFilters.cs:5759` (`GetResized`) | `ZebraPhoto` throws, so ZPL labels with person photos fail. It uses System.Drawing and ImageResizer. `Base64Encode` with resize settings ignores them, with no error, and returns the full size image. The `ZebraPhoto` test in `MiscellaneousFilterTests` is .NET Framework only (`REVIEW_NETFRAMEWORK`) until this is written; turn it back on with it. | Decision on the image library (see DATA-9) | S to M | No |
| LAVA-10 | `ResolveRockUrl` filter throws via `WebsiteLavaHost` | `Rock/Lava/WebsiteLavaHost.cs` | Fixed. See Fix progress. | None | S | Yes |
| LAVA-11 | Media player shortcode | `Rock/Lava/Shortcodes/MediaPlayerShortcode.cs:566-573` | The scripts and styles the player needs are silently not loaded. | Page Engine | S | Partly |
| DATA-28 | `DateTime.MinValue` sent to SQL in queries | 14 sites, listed in "DATA-28: DateTime.MinValue in queries" below | EF Core gives a date constant or parameter the column's type, and Rock's date columns are `datetime`, which starts at 1753. A query that sends `DateTime.MinValue` (year 1) against one throws. EF6 sent it as `datetime2`, so it worked. Most sites only reach it in edge configurations, such as no lower date bound, so they fail rarely and are not covered by the integration tests. INT-14 was the same problem. | None | S | No |
| DATA-29 | Foreign key set from the id of an entity that is not saved yet | See "DATA-29 and DATA-30" below | Code that adds a parent, then sets a child's foreign key from `parent.Id` before saving, stores 0: EF6 matched a foreign key of 0 to the added parent, EF Core keeps its own temporary key. Throws a foreign key error on save. INT-21 was this problem. | None | S | Partly |
| DATA-30 | `AsNoTracking` in a subquery makes the whole query untracked | See "DATA-29 and DATA-30" below | EF Core applies an `AsNoTracking` found anywhere in a query to the whole query; EF6 applied it only to the query it was called on. Entities from the outer query come back untracked, so changes to them are not saved and deleting them can collide with tracked copies. Silent. INT-20 was this problem. | None | S | Partly |

### DATA-28: DateTime.MinValue in queries

Found by a read-only scan on 2026-12-03 of `Rock`, `Rock.Blocks`, `Rock.Rest`, `Rock.Oidc` and `RockWeb` (tests and `#if NETFRAMEWORK` code left out). The scan found 144 real uses of `DateTime.MinValue` or equivalents. Of these, 14 are in EF Core queries against `datetime` columns and are listed here. 9 more are in queries but compare against `date` columns (such as `Person.BirthDate`), which hold year 1 and are fine. The rest run in memory. No `GetValueOrDefault()` on a `DateTime?` inside a query was found. Code that writes `DateTime.MinValue` into an entity that is then saved (for example `FinancialPledgeDetail`) was outside the scan and can hit the same range limit.

**Do not fix this by mapping date parameters to `datetime2`.** EF Core typing the parameter as `datetime` is what makes `== justSavedValue` match a value just saved: both sides are rounded to `datetime`'s 3.33 ms precision. EF6 sent `datetime2`, so SQL Server converted the column and compared a rounded stored value to an unrounded one, which gave rare false negatives that Rock has had to work around. Comparing a `datetime` column to `datetime2` values also converts the column side and can stop index use. Fix each site instead:

- **Coalesce in `OrderBy` or `OrderByDescending`:** use `SqlDateTime.MinValue.Value` (1753-01-01) in place of `DateTime.MinValue`. The sort order is unchanged.
- **A local set to `DateTime.MinValue` meaning "no lower bound", then used in a `Where`:** apply the `Where` only when there is a bound, for example `if ( minDate != DateTime.MinValue )`. `PersonPageViews`, `InteractionList` and `InteractionSessionList` already do this.
- **Coalesce in a `Select` projection:** select the nullable value in the query, then apply `?? DateTime.MinValue` in a second, in-memory projection after `ToList()`, as INT-14 did. This keeps the result value exactly `DateTime.MinValue` for callers that compare against it.

| # | Site | Shape | Column | Fix |
|---|---|---|---|---|
| 1 | `Rock/Jobs/RockCleanup.cs:2351` | `OrderBy( gm => gm.CreatedDateTime ?? DateTime.MinValue )` in a `SelectMany` on `GroupMember` | `GroupMember.CreatedDateTime` | `SqlDateTime.MinValue.Value` |
| 2 | `Rock/Jobs/RockCleanup.cs:2357` | Same, in a nested subquery | `GroupMember.CreatedDateTime` | `SqlDateTime.MinValue.Value` |
| 3 | `Rock.Rest/Controllers/StepProgramsController.Partial.cs:73` | `OrderBy( CompletedDateTime ?? EndDateTime ?? StartDateTime ?? CreatedDateTime ?? DateTime.MinValue )` in a `Select` | `Step` dates | `SqlDateTime.MinValue.Value` |
| 4 | `Rock/Financial/AutomatedPaymentProcessor.cs:748` | `OrderByDescending( sa => sa.CreatedDateTime ?? DateTime.MinValue )` | `FinancialPersonSavedAccount.CreatedDateTime` | `SqlDateTime.MinValue.Value` |
| 5 | `Rock/Model/Event/RegistrationTemplateFee/RegistrationTemplateFeeService.cs:43` | `RegistrationDate = ...Registration.CreatedDateTime ?? DateTime.MinValue` in a 10 field `Select` into `TemplateFeeReport`. Public; no callers in core. | `Registration.CreatedDateTime` | Double projection |
| 6 | `Rock/Financial/AutomatedPaymentProcessor.cs:380`, used at `:414` | `minDateTime` is `DateTime.MinValue` for one-time schedules, then `TransactionDateTime.Value >= minDateTime` | `FinancialTransaction.TransactionDateTime` | Skip the filter |
| 7 | `Rock/Jobs/StepsAutomation.cs:407` | `minStepDate` is `DateTime.MinValue` when the days between steps is 0, then `CompletedDateTime >= minStepDate` | `Step.CompletedDateTime` | Skip the filter |
| 8 | `Rock/Blocks/Types/Mobile/Prayer/MyPrayerRequests.cs:263` | `limitDate` is `DateTime.MinValue` when `DaysBackToShow` is empty, then `EnteredDateTime >= limitDate` | `PrayerRequest.EnteredDateTime` | Skip the filter |
| 9 | `Rock/Utility/CampaignConnectionHelper.cs:62`, used at `:72` | `lastConnectionDateTime` is `DateTime.MinValue` when the days between is 0, then `ModifiedDateTime > lastConnectionDateTime` | `ConnectionRequest.ModifiedDateTime` | Skip the filter |
| 10 | `Rock/Utility/CampaignConnectionHelper.cs:654`, used at `:752` | Same variable, passed to `PersonAlreadyHasConnectionRequest` | `ConnectionRequest.ModifiedDateTime` | Skip the filter |
| 11 | `Rock/Jobs/CampaignManager.cs:173`, used at `:213` | Same variable, passed to the same helper | `ConnectionRequest.ModifiedDateTime` | Skip the filter |
| 12 | `Rock/Jobs/ProcessCommunicationFlows.cs:1831` | `GetConversionQuery( ..., DateTime.MinValue, ... )`; each conversion goal then filters `conversionGoalStartDate <= x.<Date>.Value` | Workflow `CompletedDateTime`, DataView `LastRunDateTime`, GroupMember `DateTimeAdded` (twice), RegistrationRegistrant `CreatedDateTime` | Skip the filter in each goal |
| 13 | `Rock/Achievement/Component/GivingToAccountAchievement.cs:454`, used at `:688` | `minDate` stays `DateTime.MinValue` with no start date attribute and no prior attempt, then `TransactionDateTime >= minDate` | `FinancialTransaction.TransactionDateTime` | Skip the filter |
| 14 | `Rock/Achievement/Component/InteractionSourcedAccumulativeAchievement.cs:446`, used at `:578` | Same pattern, `InteractionDateTime >= minDate` | `Interaction.InteractionDateTime` | Skip the filter |

On 2026-12-28 all 14 sites were still there; the line numbers are from that check. Site 3 is a v1 REST controller, which Core does not build, so it only matters if the code is moved to v2. The "Skip the filter" rows have not been run on Core; the scan expects SqlClient to throw `SqlDateTime overflow` for them, but did not reproduce it.

### DATA-29 and DATA-30

Found by two read-only scans on 2026-12-03, after INT-20 and INT-21, of `Rock`, `Rock.Blocks`, `Rock.Rest` and, for DATA-30, `RockWeb` (tests and `#if NETFRAMEWORK` code left out). The confirmed bugs were fixed the same day; none has a test, so the fixes were checked by reading the code, and the LMS copy could not be run because the test data has no LMS classes.

**DATA-29: foreign key from an unsaved id.** About 50 save hook uses of `Entity.Id` and about 45 `XxxId = parent.Id` lines elsewhere were checked. Every save hook is fine: the hits are in `PostSave`, run only for modified records, or set the navigation property. Fix pattern: set the navigation property instead of the id.

| Site | Feature | Status |
|---|---|---|
| `Rock/Model/Workflow/Workflow/Workflow.SaveHook.cs` (`PreSave`) | A new persisted workflow that logs before its first save | Fixed (INT-21) |
| `Rock/Model/LMS/LearningClass/LearningClassService.cs` (`Copy`) | Copying an LMS class that has activities | Fixed: sets `newActivity.LearningClass` |
| `Rock.Blocks/Cms/PersonalizationSegmentDetail.cs` (`UpdateEntityFromBox`) | Saving a personalization segment with a unique persistence schedule | Fixed: sets `entity.PersistedSchedule` |
| `LearningCourse.SaveHook.cs`, `LearningProgram.SaveHook.cs` (`PreSave`) | New course or program | Fine: the child is attached through the collection navigation, so EF Core fills in the key; the `XxxId = Entity.Id` line is redundant |

Not covered by the scan: parents added only through another entity's collection or `AddRange`, ids passed through method parameters, and RockWeb WebForms code.

**DATA-30: nested `AsNoTracking`.** About 60 queries embed an `AsNoTracking` subquery; about 49 are harmless because the outer query projects, is itself `AsNoTracking`, or is only read. Fix pattern: drop `AsNoTracking` from the subquery, which does not change the SQL.

| Site | Feature | Status |
|---|---|---|
| `Rock/Model/Engagement/AchievementAttempt/AchievementAttemptService.cs` (`GetOrderedAchieverAttempts`) | Achievement attempt processing | Fixed (INT-20) |
| `Rock/Workflow/Action/WorkflowControl/ActivateActivityInOtherWorkflowOnMatch.cs` | The workflow action never saved the activity it added to the matching workflows, while logging that it did | Fixed |
| `Rock.Blocks/Engagement/StepTypeList.cs` (`GetListQueryable`) | Drag-to-reorder of step types was not saved | Fixed |
| `AchievementAttemptService.QueryByPersonId`, `QueryByPersonAliasIds` | Public, no callers in core; a plugin that changes the results would lose the changes | Left |
| `PersonService.GetByFullName`, `GetByFirstLastName` (and `Search`, `GetByFullNameOrdered`) | People found by name come back untracked; all current callers only read them | Left |
| Data filters `DocumentTypeFilter`, `HasDuplicateEmailFilter`, `HasDuplicatePhoneFilter`, `InteractionIntentsFilter`, `SignUpOpportunityHasNoMembersFilter` | Make the whole data view result untracked; the consumers checked are safe, not all were checked | Left |

Not covered by the scan: `AsNoTracking` queries passed through method parameters or fields into a query in another class.

## P3 gaps

| ID | Gap | Key files | What breaks on .NET Core | Branch | Effort | Fixed |
|---|---|---|---|---|---|---|
| DATA-13 | EF interceptors and query hints | `Rock/Data/Interception/*` (whole files), `RockContextConfig.cs`, `Rock/Utility/DebugHelper.cs:39-515` | `QueryCount` / `QueryMetricDetails` always 0, no database observability spans, `OPTION(RECOMPILE)` hints dropped, SQL debug logging gone. | None | M | No |
| DATA-14 | `AttributeValueExpressionVisitor` throws | `Rock/Data/AttributeValueExpressionVisitor.cs:71,93` | Fixed. See Fix progress. | None | S | Yes |
| DATA-15 | EF validation does not check anything | `Rock/Data/DbContext.cs` (`SaveChangesInternal`, `ValidateTrackedEntities`), `Rock/Data/RockContext.cs` (`BulkInsert`) | Fixed. See Fix progress. | None | S | Yes |
| DATA-16 | `EntitySearchHelper` IncludePaths throws | `Rock/Core/EntitySearch/EntitySearchHelper.cs:114-118` | Fixed. See Fix progress. | None | S | Yes |
| DATA-17 | Web farm not started; node metrics | `Rock/WebFarm/RockWebFarm.cs:159-181,750-810` | The web farm starts and stops on Core. CPU and RAM node metrics are still never recorded. | None | S | Partly |
| DATA-18 | SQL timeouts not recognized | `Rock/Reporting/ReportingHelper.cs:540-548` (`FindSqlTimeoutException`) | Checks `System.Data.SqlClient.SqlException`; EF Core throws `Microsoft.Data.SqlClient.SqlException`, so friendly timeout messages never show. | None | S | No |
| DATA-19 | PostV136 job throws | `Rock/Jobs/PostUpdateJobs/PostV136FixIncorrectERAStartDate.cs:50-65` | Fixed. See Fix progress. | None | S | Yes |
| DATA-25 | DateTime columns mapped as `datetime2` or forced to `datetime` | `Rock/Data/RockContext.cs:402` (`ApplyDefaultDateTimeColumnType`) | Fixed. See Fix progress. | None | S | Yes |
| DATA-26 | Cascade delete rules that do not match the database | `Rock/Data/RockContext.cs:322` (`ApplyDerivedPrincipalCascadeRule`), `GroupType.cs` and `ContentChannel.cs` (association mappings) | Fixed. See Fix progress. | None | S | Yes |
| DATA-27 | Property setters skipped when EF Core loads entities | `Rock/Data/RockContext.cs` (`UsePropertyAccessMode`), `Rock/Model/Core/BinaryFile/BinaryFile.cs` (`StorageEntityTypeId`) | Fixed. See Fix progress. | None | S | Yes |
| DATA-31 | `SqlQuery` results that differ from EF6 | `Rock/CoreShims/DatabaseFacadeExtensions.cs` | Fixed. See Fix progress. | None | S | Yes |
| DATA-32 | Slow proxy class creation, and lazy loading affected by other contexts | `Rock/CoreShims/RockProxyFactory.cs` | Fixed. See Fix progress. | None | S | Yes |
| DATA-33 | `[NotMapped]` on `AdditionalLavaFields` only on Core | `Rock/Data/Entity.cs` (`AdditionalLavaFields`) | Every entity has this property. Only the Core build marks it `[NotMapped]`, because EF Core cannot map the dictionary, so code that looks for the attribute sees a different property on each platform. Rock reads the attribute in about 20 places. Reading that code found one with a different result: the Model Map block shows the property as not mapped on Core only. The others skip it on both platforms for another reason: it has no `[DataMember]`, is virtual, or is not a string or a related record. Plugins that check the attribute could also differ. Do not add the attribute to the .NET Framework build to make the two match, since that moves the same change there. Eight models, such as `Communication.AdditionalMergeFields`, already avoid this by calling `Ignore` in their EF Core configuration, and a comment there explains why. Do the same for this property on every entity, then remove the attribute and its `#if`. | None | S | No |
| FLD-8 | Filter descriptions | `Rock/Field/FieldType.cs:1093-1154` | Fixed. See Fix progress. | None | S | Yes |
| FLD-9 | Small field type items | `RegistryEntryFieldType.cs:129`, `SystemPhoneNumberFieldType.cs:497` (`HasFilterControl`), `CampusFieldType.cs:917` (multi-value filter), `LocationFieldType.cs:172-180` (polygon dropped) | Non-filterable types show up in filter UIs; campus filter values not resolved; polygon locations lost. | None | S | No |
| RPT-7 | Small reporting items | `DataSelect/FormattedFieldSelect.cs:549`, `DataFilter/Person/GroupLocationScheduleFilter.cs`, `HasDuplicateEmailFilter.cs`, `HasDuplicatePhoneFilter.cs`, 4 attribute filters' page parameter override (`IUpdateSelectionFromPageParameters.cs:28-36`) | Formatted Field settings throw; 3 filters are hidden from Obsidian because they have no Obsidian component; page parameter override missing. | Page Engine for page parameters | S | No |
| RPT-8 | Power BI | `Rock/Reporting/PowerBiUtilities.cs`, `PowerBiAccountService.cs` (obsolete stubs) | Not a gap. Power BI was removed from Rock on both platforms. See Fix progress. | None | n/a | Removed |
| ENG-1 | Achievement rebuild throws | `AchievementTypeService.cs` | Fixed. See Fix progress. | None | S | Yes |
| CHK-1 | Check-in Manager area cookie | `Rock/CheckIn/v2/CheckInManager.cs:156-165` | Fixed. See Fix progress. | None | S | Yes |
| CHK-2 | Reprinting legacy-format labels | `Rock.Blocks/CheckIn/CheckInKiosk.cs:689-745`, `Manager/PersonRight.cs:736-864` | Attendance created by legacy check-in cannot be reprinted. The kiosk says that legacy labels are not supported, and Check-in Manager leaves them out. WebForms check-in is **retiring in v21**, so this only matters for attendance recorded before a church switched to next-gen check-in. Safe to drop. | None | n/a | By design |
| CORE-3 | Small admin blocks | `EntitySearchDetail.cs:534`, `EntitySearchList.cs:416-420`, `CacheManager.cs:368`, `SystemInformation.cs` | Entity search preview and cache statistics toggle throw; restart and server variables do nothing. | None | S | No |
| CORE-4 | Smaller silent gaps | `HistoryLogin.Logic.cs:169-233` (no IP or URL), `Bio.cs:428-449` (duplicate person-viewed), `Location.WebForms.cs` (`GoogleMapLink`), `EmailForm.cs:370-388` (bot filter skipped), `ContentChannelItemService.cs:347-357` (throws when the image has no URL), `VimeoVideoEmbed.cs:80-98` / `YoutubeEmbed.cs:49-81` (no thumbnails) | Wrong or missing data, mostly silent. | None | S each | Partly |
| TV-1 | TV apps | `Rock.Rest/v2/TvController.cs:825-829,930-984`, `Rock/Tv/TvHelper.cs:54,231,266` | Apple TV / Roku auth and launch packet throw. The five actions that return `HttpResponseMessage` (application script, TVML page, Roku page component, start and check authentication session) send a JSON description of the message object instead of its content, because ASP.NET Core has no special handling for that type. | None | S | No |
| LAVA-12 | Small Lava items | `LavaService.cs:481-501,625-640` (theme cache key), `RockCache.cs:263-296` (cache bypass is always off), `LavaFilters.cs:5813-5818` (dark mode hint), `SankeyDiagramShortcode.cs:312` (throws), `NetworkGraphShortcode.cs:317-327` (scripts) | Minor. | Page Engine for theme and script registration | S | Partly |
| CORE-5 | Log viewer reads the log files in the wrong order | `Rock/Logging/RockSerilogReader.cs:96` | Fixed. See Fix progress. | None | S | Yes |
| CORE-6 | Copies of WebForms types in `Rock/CoreShims` | `CodeEditor.cs`, `LocationPickerMode.cs`, `MergeFieldPicker.cs`, `RepeatDirection.cs`, `SlidingDateRangePicker.cs`, `SortDirection.cs`, `SortProperty.cs` | Nothing breaks today. These are temporary and should not stay long term. See "CORE-6". | None | M | No |

### CORE-6: Copies of WebForms types

Shared code uses some types that only exist in WebForms, either in `System.Web` or in a Rock WebForms control file that Core does not compile. `Rock/CoreShims` has a Core copy of each one so that code still builds. The copies have to be kept the same as the originals by hand, and they keep `System.Web` and `Rock.Web.UI` names in code that has no UI. Each one needs a better long term answer.

| Copy | Original | Used on Core by | Possible replacement |
|---|---|---|---|
| `RepeatDirection` | `System.Web.UI.WebControls` | `CustomCheckboxListFieldAttribute`, one job and one mobile block | A Rock enum. |
| `SortDirection` | `System.Web.UI.WebControls` | `ReportField.SortDirection` (a database column), data view and report queries, bulk export options, two REST endpoints | A Rock enum with the same values. |
| `SortProperty` | `Web/UI/Controls/Grid/Grid.cs` | `Service<T>.Get` overloads, data view and report query arguments, bulk export | A type outside `Rock.Web.UI`. `Service<T>.Get` is public and is also found by reflection with this type, so it needs a new overload. |
| `CodeEditorMode`, `CodeEditorTheme` | `Web/UI/Controls/CodeEditor.cs` | `CodeEditorFieldAttribute`, and the settings of most blocks, jobs and workflow actions that have a code editor (over 120 files) | Enums in `Rock.Enums`. |
| `LocationPickerMode` | `Web/UI/Controls/Pickers/LocationPicker.cs` | `LocationFieldAttribute`, `LocationFieldType`, `AutoOpenLocations` | An enum in `Rock.Enums`. |
| `MergeFieldPicker` | `Web/UI/Controls/Pickers/MergeFieldPicker.cs` | `CommunicationRecipient`, `ControlsController` | Extend `EntityMergeFieldIdHelper`, which already builds the identifiers, so it can read them too. |
| `SlidingDateRangePicker` | `Web/UI/Controls/Pickers/SlidingDateRangePicker.cs` | Data filters, field types, jobs and blocks (over 40 files) | `RockDateTimeHelper`, which already calculates the dates, and the enums in `Rock.Enums/Controls/SlidingDateRangePicker.cs`. |

Plugins can use all of these, so the original names have to keep working on WebForms. A first step that changes no names is to move each type out of its WebForms control file into its own file that both platforms compile. That removes the hand-kept copies.

`GlobalUsings.cs` also declares empty `System.Data.Entity.*` and `System.Web.UI.HtmlControls` namespaces so that old `using` lines compile. Those can go once the `using` lines are cleaned up.

## Lava compatibility list

Users will want to know which Lava fails on Core. The Lava integration tests pass on Core, so apart from page and request features, these are the known differences.

**Filters that throw:** `PageRedirect`, `AddMetaTagToHead`, `AddLinkTagToHead`, `SetPageTitle`, `WriteCookie`, `ReadCookie`, `Client`, `Page`, `AddResponseHeader`, `AddQuickReturn`, `ZebraPhoto`.

**Filters that behave differently:** `Attribute` (formatted path returns `GetHtmlValue`, so text values are HTML encoded; LAVA-1), `CalculateColorPair`, `Base64Encode` with resize settings (they are ignored; LAVA-9).

**Retiring anyway:** `{% execute %}` (Lava Execute) is **retiring in v21**, replaced by new filters. Since 2026-12-02 `Rock/Lava/Blocks/ExecuteBlock.cs` is built only for .NET Framework (`#if NETFRAMEWORK`), so on Core the command is not registered and a template that uses it gets an unknown tag error. It was the only Core code that used CS-Script, so the CS-Script 4.x package was removed from the net10 build.

**Commands:** `{% httpresponse %}`, `{[ sankeydiagram ]}`, `{% renderlavaendpoint %}` always throw. `{% modify... %}` / `{% delete... %}` throw with `dynamicparameters` or failed client validation.

## Integration tests on .NET Core

**Every test in Rock.Tests.Integration that is not skipped passes on net472 and net10.0** (full runs on 2026-12-27). The first run on net10.0, on 2026-11-18, had 220 failures. The table below keeps what caused them, because the same problems can turn up in code the tests do not cover.

These tests only run on .NET Framework, because the code they test has no Core version yet: image resizing (INT-17, DATA-9), `ZebraPhoto` (INT-9, LAVA-9), `{% execute %}` (INT-6, retiring) and Rock.Oidc (INT-16, SEC-3).

To run one group, filter on its test class names, for example:

```bash
dotnet test --project Rock.Tests.Integration/Rock.Tests.Integration.csproj --no-build -f net10.0 --filter "FullyQualifiedName~GroupRequirementsTests"
```

| ID | Tests | Cause | Where / related gap |
|---|---:|---|---|
| INT-1 | 24 (fixed) | **Fixed.** ZZZ Projects trial expired (`ERROR_005: The monthly trial period is expired`): Core `BulkInsert` called the paid Entity Framework Extensions bulk insert, whose 10.105.3 trial ended 2026-05-01. All three Core call sites now use `SqlBulkInsertHelper` (`Rock/Data/Internal/SqlBulkInsertHelper.cs`, `SqlBulkCopy` with the EF Core model's table and column mappings, inside `REVIEW_NET`). On the rerun 11 tests passed, `Import_WithBadPersonIds` passed after a test-only fix (it now expects the `Microsoft.Data.SqlClient` exception on net10), and the other 12 moved to INT-19. | `DbContext.BulkInsertWithConditionalCacheUse`, `AnalyticsSourcePostalCode.Logic.cs`, `AnalyticsSourceDate.Logic.cs`. Not covered: entities mapped to more than one table and spatial values throw `NotSupportedException`, the same limits as EntityFramework.Utilities on WebForms. |
| INT-2 | 42 (fixed) | **Fixed** by changing both queries to `==`. EF Core cannot translate `x.Name.Equals( value, StringComparison.OrdinalIgnoreCase )`, so the calendar events and event occurrences Lava data source returns an error. EF6 translates it to `=`. | `Rock/Lava/Blocks/CalendarEventsLavaDataSource.cs:467,519`. Use `==` under Rock's case-insensitive collation, as DATA-24 did. |
| INT-3 | 19 (fixed) | **Fixed.** `ExecuteReader requires the command to have a transaction when the connection ... is in a pending local transaction`: the `SqlQuery` shim did not put its command in the EF Core transaction. It now sets `command.Transaction` from `Database.CurrentTransaction`, and also applies the context's command timeout, as EF6 did. `SendCommunicationWithAnNoFromEmailAndNoOrgEmailShouldCauseError` then needed a test-only fix: .NET Core's `MailAddress` words the empty address error differently. | `Rock/CoreShims/DatabaseFacadeExtensions.cs` (`SqlQuery`). `EmailTransportComponentTests`, `SystemCommunicationTests` pass on net472 and net10. |
| INT-4 | 3 (fixed) | **Fixed 2026-12-03.** `The parameterized query ... expects the parameter '@ipAddress', which was not supplied`: a C# `null` parameter value was sent as missing rather than as SQL NULL. The shim's `ToProviderParameter` now sends `DBNull.Value` for a null input value, for `Microsoft.Data.SqlClient` parameters as well as converted `System.Data.SqlClient` ones. | `Rock/CoreShims/DatabaseFacadeExtensions.cs` (`ToProviderParameter`, `ToProviderValue`), reached from `InteractionService` (`@ipAddress`). Passes on net472 and net10. |
| INT-5 | 0 (was 13) | **Fixed 2026-12-25.** `{% personalize %}` returned `Personalization block not available` on Core. The request filter tests, which were skipped on Core, now run there too. | LAVA-8. |
| INT-6 | 13 (not ported) | **Retiring in v21, so not ported (2026-12-02).** `{% execute %}` failed on Core with `Object reference not set to an instance of an object`. `ExecuteBlock.cs` is now `#if NETFRAMEWORK`, the CS-Script package is gone from net10, and the tests that use the command are `#if NETFRAMEWORK`: the five `CommandTests.ExecuteBlock_*` tests (including `ExecuteBlock_CommandNotEnabled`, which passed on Core but tests only this command), `ScopeTests.Scope_LocalVariableWithSameNameAsContainerVariable_ContainerVariableIsReturned`, the two `ShortcodeCodeTests` enabled command tests and the two `ShortcodeTemplateTests` enabled command security tests. | The shortcode enabled command security tests used `{% execute %}` as their example command, so that security behavior is no longer tested on Core; rewriting them around another secured command (such as `sql` or `entity`) would bring the coverage back. |
| INT-7 | 0 (was 11) | **Fixed 2026-12-25** (LAVA-3). `{% javascript %}` threw `JavascriptBlock is not implemented in .NET Core`, which broke the `chart`, `googlemap`, `sparkline` and `wordcloud` shortcodes. | LAVA-3. `ChartShortcode_MultipleCharts_RendersCorrectLabels` passes on net472. |
| INT-8 | 0 (was 6) | **Fixed 2026-12-25.** Website filters (`PageRoute`, `ResolveRockUrl`, `SetUrlParameter`) threw `The method or operation is not implemented`. The `SetUrlParameter` and `PageRoute` tests that needed a simulated request now run on Core too. | LAVA-2, LAVA-10, WEB-3. |
| INT-9 | 0 (was 4) | Other Lava `NotImplementedException`s. **Fixed 2026-12-03:** `Base64Encode` of a binary file with no resize settings. `GetResized` threw on Core before checking for settings; the check now comes first. **Fixed 2026-12-25:** the `parallax` shortcode, which calls `AddScriptLink`. **Not fixed:** `ZebraPhoto`, whose test is .NET Framework only. | LAVA-9, LAVA-2. |
| INT-10 | 9 (fixed) | **Fixed 2026-12-03.** With request security enabled, `GetConnectionRequestViewModelSecurityQuery` filters in memory and returns an `EnumerableQuery`, which EF Core cannot use inside a database query. When the id query is in memory, its ids are now read into a list first. | `ConnectionRequestService.GetConnectionBoardStatusViewModels`. Passes on net472 and net10. |
| INT-11 | 8 (fixed) | **Fixed 2026-12-03.** `Invalid cast from 'Rock.Enums.Group.AppliesToAgeClassification' to 'Rock.Enums.Crm.AgeClassification'`. The query compared the two enums as `( int )` casts inside the lambda; EF Core drops the casts and then fails to convert the value to the column's enum type. The requirement's value is now converted to `AgeClassification` once, before the query (the two enums share values), which works on EF6 and EF Core. | `GroupRequirement.PersonQueryableMeetsGroupRequirement` (`GroupRequirement.Logic.cs`). Passes on net472 and net10. |
| INT-12 | 9 (fixed) | **Fixed 2026-12-03.** `Cannot apply the 'Include' operation with argument 'a => a.Person'`: `PersonService.GetGroupMembers`, behind `GetFamilyMembers`, `GetSpouse` and the `Children` and `Parents` Lava filters, applied `Include` after `Select`. Its `REVIEW_NET` version joins the person's memberships to the members of the same groups and applies `Include` on the root query. Three of the workflow tests then failed on INT-23's cause and pass with that fix. | `PersonService.GetGroupMembers`. Passes on net472 and net10. |
| INT-13 | 3 (fixed) | **Fixed 2026-12-03.** EF Core does not accept `Include( o => o.ConnectionOpportunityCampuses.Select( c => c.DefaultConnectorPersonAlias ) )`. Its `REVIEW_NET` version is `Include( o => o.ConnectionOpportunityCampuses ).ThenInclude( c => c.DefaultConnectorPersonAlias )`; EF6 has no `ThenInclude`, so the original lambda stays in the `#else` branch. | `SmsActionCreateConnectionRequest.ProcessMessage`. Passes on net472 and net10. |
| INT-14 | 5 (fixed) | **Fixed 2026-12-03.** SQL error converting to `datetime` (out of range): the new people query projected `x.CreatedDateTime ?? DateTime.MinValue`. Both EF6 and EF Core translate the `??` into SQL, but EF6 writes `DateTime.MinValue` as a `datetime2` value, while EF Core types it to match the `datetime` column, where year 1 is out of range. The query now reads the nullable value and applies the default in memory, on both platforms. | `ConnectionStatusChangeReportBuilder.GetChangeEventsForNewPeople`. Passes on net472 and net10. The same problem in 14 other places is DATA-28. |
| INT-15 | 0 (was 5) | **Fixed 2026-12-25.** `NullReferenceException` in the file system asset storage provider when there was no request, and a double slash in the file URLs. The new `GetRootUrl` uses `RootUrlPath` of the current request, or the `PublicApplicationRoot` global attribute when there is none. | `FileSystemComponent.GetRootUrl`. Thumbnails are still not created on Core (DATA-7). |
| INT-16 | 11 (fixed) | **Passes since the INT-23 fix (2026-12-03 full run).** `NullReferenceException` inside the test method. The test checks a new user's family address, so it most likely failed on the missing `PrimaryFamilyId` that INT-23 fixed; not traced further. | `OidcClientTests.HandleOidcUserAddUpdate_NewUserAddressIsCreatedCorrectly` (all 11 data rows). Rock.Oidc is net472 only (SEC-3). |
| INT-17 | 4 (not run on Core) | Image resize on save does not run: the stored height or width is still the original 800. **Not fixed.** Since 2026-12-25 the tests are .NET Framework only, so they no longer show as failures on Core. | DATA-9. |
| INT-18 | 3 (fixed) | **Fixed 2026-12-03.** Two causes. (1) EF Core's `ExecuteSqlRaw` always runs `string.Format` on the SQL, so the shim's `ExecuteSqlCommand` threw `FormatException ... Expected an ASCII digit` on SQL with JSON braces; EF6 only formats when the arguments are plain values. The shim now escapes the braces when there are no arguments or they are all `DbParameter`s. (2) `RockOidcSigningCredentials.GenerateRsaKey( size, parameters )` imported the stored parameters only in its `RSACryptoServiceProvider` branch, which always runs on .NET Framework but never on .NET Core (`RSA.Create()` is already 2048-bit), so on Core every load returned a new random key and ignored the stored one. It now imports for every implementation. | `Rock/CoreShims/DatabaseFacadeExtensions.cs` (`ExecuteSqlCommand`), `Rock.Oidc/Configuration/RockOidcSigningCredentials.cs` (`GenerateRsaKey`). Passes on net472 and net10. The key loading bug matters for SEC-3: OIDC tokens signed before a restart would not validate on Core. |
| INT-19 | 15 (fixed) | **Fixed.** The `SqlQuery` shim only read `IsPrimitive` types as a single value, so `string` threw `Cannot dynamically create an instance of type 'System.String'`, and `DateTime`, `int?` and other scalars came back as empty values (`DateTime.MinValue`, `null`). It now reads every type EF6 treats as a scalar (primitives, enums, `string`, `decimal`, the date and time types, `Guid`, `byte[]` and their nullable versions) from the first column. `ExceptionLogExceptionGroupHashTests` and `SundayDateTest` pass. The 10 DateKey tests now get past their setup and fail later on INT-31. | `Rock/CoreShims/DatabaseFacadeExtensions.cs` (`SqlQuery`, `IsScalarType`, `ConvertScalar`). Rock also calls `SqlQuery<int?>` twice, which returned `null` for every row on Core before this fix. |
| INT-20 | 3 (fixed) | **Fixed 2026-12-03.** Achievement attempts came back untracked, so `DeleteRange` collided with an already tracked copy (`The instance of entity type 'AchievementAttempt' cannot be tracked`), and closing or removing attempts was never saved. `AchievementAttemptService.GetOrderedAchieverAttempts` used a person alias subquery with `.AsNoTracking()`. EF6 applied that to the subquery only; EF Core applies an `AsNoTracking` found anywhere in a query to the whole query. The subquery only returns ids, so `AsNoTracking` was removed, on both platforms. | `AchievementAttemptService.GetOrderedAchieverAttempts`. Passes on net472 and net10. Other queries that embed an `AsNoTracking` subquery and then change the results would fail the same way; they have not been searched for (648 `AsNoTracking()` calls in `Rock`). |
| INT-21 | 2 (fixed) | **Fixed 2026-12-03.** Not a validation difference: a brand new persisted workflow that logs anything before its first save failed with a foreign key error on `WorkflowLog.WorkflowId`. The workflow save hook created each log with `WorkflowId = this.Entity.Id`, which is still 0 for an added workflow. EF6 matched a foreign key of 0 to the added workflow; EF Core keeps its own temporary key for added entities, so the log was inserted with `WorkflowId` 0. The log is now linked through the `Workflow` navigation property, on both platforms. The reminder tests hit it because the action logs its validation errors. | `Workflow.SaveHook.PreSave`. Passes on net472 and net10. Other save hooks that set a foreign key from `Entity.Id` in `PreSave` for an added entity would fail the same way; 16 save hooks set a foreign key from `Entity.Id` and have not been checked for which run in `PreSave`. |
| INT-22 | 0 (was 3) | **Fixed 2026-12-03:** a `NullReferenceException` in `Service.Get( Guid )`. The test called `SetupAllProperties()` on its mocked `RockContext`; EF Core's `DbContext.Model` is virtual, so Moq stubbed it to null. The call was removed from both tests that had it (a test-only fix). | `FamilyRegistrationTests.cs`. The address city failures ("Schenectady" in place of "Nowhere") were a test order problem that also happened on net472. Both tests pass in the full runs now. |
| INT-23 | 2 (fixed) | **Fixed 2026-12-03.** A newly saved person got no `PrimaryFamilyId`, so workflow person entry hit a `NullReferenceException` on the missing family. The `REVIEW_NET` branches of `PersonService.UpdatePersonsPrimaryFamily` (and two other `PersonService` updates and two `AttributeValue` save hook updates) called EF Core's `ExecuteSqlRaw` with `System.Data.SqlClient` parameters, which EF Core rejects. They now call the `ExecuteSqlCommand` shim on both platforms, which converts the parameters. | `PersonService.cs` (`UpdatePersonsPrimaryFamily` by person and by group, the giving id update), `AttributeValue.SaveHook.cs` (the two person `ModifiedDateTime` updates). Passes on net10. |
| INT-24 | 5 (fixed) | **Fixed 2026-12-03.** The `Address` Lava filter passed the include path `GroupLocations.Location` to a `GroupMember` query, which has no such navigation. EF6 ignored it because the query ends in a projection; EF Core rejects an invalid include path. The include was removed (the projection to `Location` loads what is needed). The two `PersonAddressTests` home location tests pass since the INT-23 fix. | The `Address` filter (`LavaFilters.Person.cs`). |
| INT-25 | 3 (fixed) | **Passes since the lazy loading fix (INT-31).** Bulk update writes no authorized attribute values (`SuccessCount` is 0). | The `Rock/Crm/BulkUpdate` processor. |
| INT-26 | 1 (fixed) | **Fixed 2026-12-03.** Updating a matrix attribute value on a person wrote no history record: `AttributeValue.GetRootMatrixAttributeValue` found no root value. The EF Core `CHECKSUM` translation cast its argument with the argument's own type mapping, so `Guid.ToString()` (`varchar(36)`) was hashed as `varchar` and never matched the `nvarchar` `ValueChecksum` column. The cast now always uses `nvarchar(max)`, as its note already said. This affected any `EFSqlFunctions.Checksum` call whose argument is not an `nvarchar` column or parameter. | The `CHECKSUM` mapping in `RockContext.OnModelCreating`. |
| INT-27 | 0 (was 1) | **Fixed** with FLD-1. Person attribute values in Lava failed because `AttributeValueCache.ValueFormatted` called the entity `FormatValue` overload, which threw on Core. | FLD-1. |
| INT-28 | 0 (was 1) | **Fixed 2026-12-25** with INT-7. Shortcode output differed: an accordion with a nested sparkline renders differently. **Diagnosed 2026-12-03:** the same cause as INT-7. The nested `sparkline` shortcode renders `Lava Error: (Block: javascript) JavascriptBlock is not implemented in .NET Core.` inside the accordion. | LAVA-3. The `scripturize` test that was also here was a test problem and passes on both platforms. |
| INT-29 | 0 (was 1) | `Unable to find path to RockWeb directory`, in the full suite only. | A test order problem. It passes in the full runs now. |
| INT-30 | 2 (fixed) | **Fixed 2026-12-03.** "Parents of Students", "Families of Students", "Involved Adults Not Yet Pledged" and "Built on the Rock Pledge Households" threw `InvalidOperationException: When called from 'VisitLambda', rewriting a node of type 'System.Linq.Expressions.ParameterExpression' must return a non-null value of the same type`. Each includes another data view that uses the person `FamilyMembersTransform`. Person data transforms build an inner id query with `Service.GetIds( parameterExpression, whereExpression )`, then return an outer expression over the same `parameterExpression`, so the inner `Where` lambda declared the outer lambda's parameter object. EF6 accepted that; EF Core's navigation expansion rewrites the outer parameter, reaches the inner declaration and throws. `GetIds` now rebinds the where expression to a fresh parameter (with `LinqPredicateBuilder.ParameterRebinder`, made `internal`), on both platforms. The four data views return the same row counts on net472 and net10. | `Rock/Data/Service.cs` (`GetIds`), which covers all 11 person transforms in `Rock/Reporting/DataTransform/Person`. `DataViewTests` and the other Reporting tests pass on net472 and net10. |
| INT-31 | 10 (fixed) | **Fixed.** Navigations to `AnalyticsSourceDate` (`StartSourceDate`, `CompletedSourceDate`, `OccurrenceSourceDate` and the rest) stayed null instead of lazy loading. The model was right (`Include`, explicit `Load()` and queries through the navigations all worked): `RockProxyFactory` only intercepted navigations whose type implements `IEntity`, so the proxies never lazy loaded about 20 navigations to `AnalyticsSourceDate` and the `AnalyticsDim*` views, in production code as well as tests. Each entity type's proxy now intercepts exactly the navigations in the EF model. It also keeps intercepting EF's `IProxyLazyLoader.LazyLoader` property, which the old hook did only by accident; without it, `Include`d collections on no-tracking entities loaded a second time and held every item twice. | `Rock/CoreShims/RockProxyFactory.cs`. The three `BulkUpdateProcessorTests` (INT-25) also pass since this fix. |

Four groups (INT-3, INT-4, INT-18, INT-19) are bugs in the EF6 `SqlQuery` and `ExecuteSqlCommand` shims in `Rock/CoreShims/DatabaseFacadeExtensions.cs`. INT-3 and INT-19 were fixed on 2026-12-02 and INT-4 (null parameters) on 2026-12-03; the `ExecuteSqlCommand` part of INT-18 (braces in SQL) was fixed later that day.

## Projects not built for .NET Core

These projects in `Rock.sln` still only target net472: Rock.NMI, Rock.PayFlowPro, Rock.Oidc, Rock.Security.Authentication.Auth0, Rock.StatementGenerator and Rock.Update, plus DotLiquid and Rock.Common.Web, which will not be ported. The table also lists projects that build for Core but whose features have not been run there, and projects outside the solution.

| Project | Capability lost on Core | Approach | Effort |
|---|---|---|---|
| Rock.Update | Rock updates and installer | Rewrite (DB-3) | L |
| Rock.Mailgun, Rock.SendGrid | Email transports have not sent an email on Core | Builds for net472 and net10 since 2026-12-26 (`c5a1c97b8f`), and it loads on Core. Both are listed under Communication Transports. Send a test email with each (COMM-1) | S |
| Rock.Mandrill | None. **Retired:** the Mandrill provider was removed from `Rock.sln` and the product in `fb480396e1` (2022-08-03); the folder is an orphan left behind | Do not port. Delete the orphan folder | n/a |
| Rock.NMI | NMI gateway including Obsidian hosted payments | Multi-target; `#if NETFRAMEWORK` the 2 control files (FIN-1) | M |
| Rock.PayFlowPro | PayPal Payflow gateway | Port if the Payflow SDK runs on .NET, else rewrite | M |
| Rock.Checkr | Background checks have not been run on Core | Builds for net472 and net10 since 2026-12-26 (`c5a1c97b8f`), and it loads on Core. It is listed under Background Check Providers. Its 11 plugin migrations are part of the baseline, so a new install does not run them; only the first one has been run on Core | S |
| Rock.Oidc | Rock as OIDC/OAuth server | Rewrite (SEC-3) | L |
| Rock.Security.Authentication.Auth0 | Auth0 login | Port onto the Session auth API | M |
| Rock.AI.Agent | Chat agents have not been run on Core | Builds for net472 and net10 since 2026-12-26 (`c5a1c97b8f`), and it loads on Core. The skills are registered at startup. The MCP endpoints work on Core after a fix for reading the request body (`McpController`), including a tool call | S |
| Rock.AI.OpenAI | OpenAI provider (also used by AI workflow actions) has not been run on Core | Builds for net472 and net10 since 2026-12-26 (`c5a1c97b8f`), and it loads on Core. No API call has been made on Core | S |
| Rock.StatementGenerator | REST endpoints for the desktop Statement Generator | Rewrite as an ASP.NET Core controller | S |
| Rock.Client, Rock.RestClient | Client SDK for the v1 REST API | Retarget, but v1 is removed on Core | S |
| Rock.CodeGeneration | Developer tool | Port later | M |
| DotLiquid | Type-forwarding shim for old plugins | **Retired**: DotLiquid support was dropped in v17 and the assemblies are removed in v19. Do not port. | n/a |
| Quartz (in-repo fork) | Not needed; Core uses the Quartz 3.6.0 package | None | n/a |
| Rock.Common.Web | Unreferenced | Drop | n/a |

## WebForms blocks with no Obsidian equivalent

There are 145 `.ascx` blocks in `RockWeb/Blocks` (counted on 2026-12-28; the first scan found 156). None run on Core, and they will not run on the Page Engine either. Block conversion is tracked as its own effort, so this is a count rather than a gap per block.

Retirement status comes from the [Rock feature retirement schedule](https://community.rockrms.com/feature-retirement) as of 2026-10-22.

- **26 legacy check-in blocks**: WebForms check-in is retiring in v21 (use next-gen check-in). Intentionally dropped.
- **37 other blocks are scheduled for retirement** (see "Retiring features" below). They do not work on Core, but they are deprecated anyway and need no port.
- **14 have an Obsidian or mobile block with the same name:** BinaryFileDetail, BinaryFileList, ConnectionRequestDetail (the same-named block is the mobile one), DefinedTypeDetail, DefinedTypeList, DefinedValueList, DynamicData, EmailForm, GroupMemberList, GroupMemberScheduleTemplateDetail, GroupMemberScheduleTemplateList, GroupScheduler, PageParameterFilter and SmsConversations. Retire the `.ascx` once parity is confirmed.
- **68 are not retiring and have no same-named Obsidian block.** These are the real block conversion backlog for a Core-only site:
  - Reporting (9): DataViewDetail, ReportDetail, DynamicReport, MetricDetail, SqlCommand and the 4 interaction lists (see RPT-2, RPT-6).
  - Finance (8): TransactionEntryV2, ScheduledTransactionEdit and ScheduledTransactionView (Scheduled Transaction Edit is transitioning to Obsidian in v20 as `ScheduledTransactionEditV2`), TransactionMatching, TransactionEntityMatching, EventRegistrationMatching, GivingAnalytics, TransactionYearlySummaryLava (see FIN-1).
  - Event (10): RegistrationInstanceGroupPlacement, EventRegistrationWizard, EventItemOccurrenceDetail, and 7 calendar and occurrence Lava blocks.
  - Workflow (2): WorkflowTypeDetail, WorkflowDetail (see FLD-6).
  - Core, CMS and Utility (16): BlockProperties, PageZoneBlocksEditor, AssetManager, HtmlEditorAssetManager, HtmlEditorFileBrowser, HtmlEditorMergeFieldPicker, EntityAttributeValues, RestActionDetail, RockUpdate, ThemeStyler, CacheViewer, ContentComponent, PublicProfileEdit, IdleRedirect, RockControlGallery, PersonPageViews.
  - Group scheduling (5): GroupScheduleRoster, GroupScheduleStatusBoard, GroupScheduleConfirmation, GroupScheduleCommunication, GroupSchedulerAnalytics.
  - Communication (3): EmailAnalytics, MassPushNotifications, PersonalizedCommunicationHistory.
  - Connection (4): MyConnectionOpportunities, MyConnectionOpportunitiesLava, WebConnectionOpportunityListLava, WebConnectionTypeListLava.
  - CRM and Security (5): PersonMerge, PersonDetail AddGroup and EditGroup, Oidc Authorize and Oidc Logout (see SEC-3).
  - Other (6): GroupDetailLava, GroupFinderLegacy, PrayerCommentDetail, RsvpResponse, and the 2 mobile settings blocks (GroupFinderSettings, MobileCustomSettings; see MOB-1).

## Retiring features

These appear in the audit as "does not work on Core", but the [feature retirement schedule](https://community.rockrms.com/feature-retirement) already removes them, so they need no port. Do not spend effort on them.

| Feature | Retires | Effect on this audit |
|---|---|---|
| Dashboard blocks: Bar, Line, Pie, Liquid chart widgets (and Dynamic Chart) | v21 | `Rock/Reporting/Dashboard/DashboardWidget.cs` and `MetricChartDashboardWidget.cs` (whole-file WebForms) and the 4 widget blocks need no port. The Liquid widget's v1 `api/Metrics/GetHtmlForBlock` dependency goes with it. RPT-6 is reduced to MetricDetail. |
| Lava Execute (`{% execute %}`) | v21 | `ExecuteBlock.cs` is built only for .NET Framework since 2026-12-02, and CS-Script is no longer referenced on net10 (INT-6). |
| WebForms check-in | v21 | The 34 legacy check-in workflow actions, `Rock/CheckIn/*.cs`, the v1 kiosk caches and the 26 check-in blocks are confirmed dropped. CHK-2 (legacy label reprint) is likely moot. |
| DotLiquid assemblies | v19 (support dropped v17) | The DotLiquid shim project and `ForwardedDotLiquid.cs` need no port. |
| Wi-Fi Captive Portal | v21 | `Security/CaptivePortal` block. |
| Transaction Entry (Legacy) | v21 | `Finance/TransactionEntryLegacy` block. |
| Account Search | v21 | `Finance/FinancialAccountSearch` block. |
| Event Calendar Item Personalized Registration | v21 | Block. |
| Rarely used legacy blocks, including Core FontAwesome | v21 | `Cms/FontAwesomeSettings` block. |
| Blocks removed with no replacement | v21 | GroupMemberLink, PackageDetailLava, PackageRating, GroupContextSetter, PersonContextSetter, DateRangeContextSetter, CampusScheduleContextSetter, GivingTypeContextPicker, Crm/PersonDetail/TransactionLinks, RelatedEntityConnect, RelatedEntityList, RockModalGallery, ViewStateViewer, SampleLinqReport, RSSFeed, RSSFeedItem, Security/AccountDetail, DefinedValueListLava, WebConnectionRequestListLava, PrayerRequestListLava, LinkListLava, ContentChannelItemPersonalListLava, Tags (the block, not the feature), PersonAttributeForms, ActivateWorkflow, StarkDetail, StarkList. |
| Protect My Ministry v1.0 | v20 | Already removed (HotFix 307). `GetBackgroundCheck.ashx` keeps a legacy Guid for old records but still serves other providers, so WEB-1 still applies. |
| Utility Payment Entry (WebForms block) | v22 | Replaced by the Obsidian block. The Obsidian `UtilityPaymentEntry` is the one that throws on Core, so FIN-1 still applies. |
| Campus Service Times | v21 | No Core-specific code found in this audit. |

## Other risks found

- **BulkInsert licensing (fixed, was Core only).** On Core, `DbContext.BulkInsert` calls the ZZZ Projects Entity Framework Extensions `BulkInsert` (`Rock/Data/DbContext.cs:1410`, a dependency of `Z.EntityFramework.Plus.EFCore`), which is a paid feature with a monthly trial. The 2026-11-18 integration run hit `ERROR_005: The monthly trial period is expired` (10.105.3, trial ended 2026-05-01) in 24 tests (INT-1). WebForms is not affected: its `BulkInsert` uses the free EntityFramework.Utilities, and the ZZZ features it does use (EF Plus batch `Update` and `Delete` behind `BulkUpdate` and `BulkDelete`, query filters and `Future`) are free. No `BulkUpdate` or `BulkDelete` call failed on Core either. Fixed: the Core branch and the two direct callers now use `SqlBulkInsertHelper` (`SqlBulkCopy`), so Core no longer calls any paid ZZZ feature.
- **Outdated packages on net10.** The ASP.NET Core 2.2 package `Microsoft.AspNetCore.Mvc.Core` 2.2.5 is still referenced in `Rock.csproj`.
- **Plugin compatibility.** Plugins built for WebForms will not load on Core if they reference `Rock.Plugin.Migration`, `IConfigureServices`, or the Quartz 2 `IJob`. App_Code plugin compilation is gone.
- **REVIEW symbols hide stubs.** 63 REVIEW blocks have a Core side that is empty, throws, or only returns a default value. They look like conversions in a quick scan. The [review inventory](review-inventory.md) lists them first.
- **Culture output differs on Core (ICU).** .NET Core uses ICU for culture data even on Windows, where .NET Framework uses NLS. Formatted dates, month and day names, and culture string comparisons can differ: for example the de-DE abbreviated month in a `MMM` date format is `Jan.` on Core and `Jan` on WebForms, which German sites will see in Lava `Date` output. Sorting with a culture comparison can also change order (CORE-5). Forcing NLS (`System.Globalization.UseNls`) is Windows only and Core will also run on Linux, so treat these as accepted differences and use ordinal comparisons where the order matters.
- **Broken documentation links (silenced on .NET, review later).** 81 XML comments in `Rock` link to something that does not resolve on .NET, so the .NET build reports `CS1574`, `CS1580` or `CS0419`. The .NET Framework build reports none. On 2026-12-17 the three warnings were turned off for .NET only, with `NoWarn` in `Rock.csproj`, to keep them from hiding other warnings. Most link to types that only exist on .NET Framework: `DbGeography` (18), `SqlGeography` (4), and WebForms types and members such as `RockBlock`, `RockPage` and `CallbackField`. Another 18 link to `DbContext.SaveChanges()`, which resolves differently with EF Core. To review: remove the `NoWarn`, rebuild `Rock` for net10.0, then point each comment at something that exists on both frameworks or use `<c>` instead of `<see cref>`. Until then, a link that breaks only on .NET is not reported.

## Not gaps (checked)

These were reviewed and are WebForms UI with Obsidian or Core replacements, legacy code intentionally dropped, or same behavior on both platforms. The file and block counts are from the first scan (2026-10-22) and have not been updated.

- **Removed from the net10 build (1,131 files):**
  - `Rock/Web/UI/**` (321 files): WebForms controls, RockPage, RockBlock. The non-UI logic in RockPage (impersonation, page views, context cookies, personalization, rate limiting) belongs to Page Engine and Session.
  - `Rock.Rest/Controllers/**` and helpers (402 files): v1 REST. CRUD has v2 parity (312 v2 controllers vs 306 v1). Logic stuck in v1 is listed in WEB-2 and API-2.
  - `Rock/Plugin/**` (312 files at the time): see DB-2. Now compiled on Core. The HotFixes, most of these files, were removed by TASK-4.
  - `Rock/CheckIn/*.cs` and 34 legacy check-in workflow actions: replaced by next-gen check-in.
  - `Rock/RealTime/AspNet/**`: see HOST-9.
  - 23 `*.WebForms.cs` partials: non-UI members are covered by the gaps above or have NG equivalents (RequestFilter, ConnectionOpportunity).
- **Field types:** 346 WebForms-only blocks across 159 files are WebForms UI (edit controls, configuration controls, filter controls). Obsidian equivalents exist for every non-abstract field type except WorkflowTextOrAttribute (FLD-6).
- **Data filters and selects:** 165 WebForms-only blocks are WebForms UI. 113 of 116 filters and 38 of 56 selects have Obsidian UIs; the other 18 selects take no settings.
- **Model area:** 368 WebForms-only blocks, mostly `[Index]` / `[Key]` attributes (EF6 migrations only), `BoundFieldType` attributes, using swaps, EF6 configuration duplicates, and v1 kiosk cache calls.
- **Lava:** `ForwardedDotLiquid.cs` (about 70 `NotSupportedException`s) is an obsolete shim, the same on both platforms. No Lava component is registered only on WebForms.
- **Web:** whole-file WebForms utilities (ControlExtensions, GridExtensions, HttpContextExtensions, PageRouteExtensions, WebControlHelper, RequestValidator, InternalContext, RockControlAdapter, and similar), `Authenticate(HttpRequest)` overloads that have `RockRequestContext` equivalents.
- **Infrastructure:** `Scripting.*.WebForms.cs` (CS-Script samples, unreferenced), OWIN startup, `TaskActivityMessageHub`, polyfills, `RockPluginDBInitializer`, by-design throws in `LazyDictionary` and JSON converters.
- **Merge templates** work on Core (OpenXmlPowerTools.NetStandard; Obsidian MergeTemplateEntry exists).
- **Excel export** of grids is client-side in Obsidian; `ExcelHelper` and `ReportOutputBuilder` only feed the WebForms grid.

## Suggested order of work

1. **The Page Engine (with WEB-3) and a sign-in page (SEC-1).** Until both work, almost nothing else can be tried in a browser.
2. **Small fixes that need no decision and no other work first:** FLD-2, FLD-4, WEB-2, GRP-2, SEC-4, FLD-9, the no-op fallback in LAVA-2, `AccountEntry` in SEC-1, and the settings left in HOST-6. FLD-4 and HOST-6 matter most if a Core site shares a database with a WebForms site.
3. **Files (WEB-1), with DATA-7 and DATA-8.** Image resizing (DATA-9, LAVA-9) waits for a decision on the image library.
4. **Features churches use every day:** FIN-1, HOST-9, HOST-12, RPT-1, RPT-2, COMM-1 and API-2.
5. **Data quality:** DATA-4, DATA-10, DATA-28, CORE-2.
6. **The rest of the P2 and P3 rows**, then the net472-only provider projects and SEC-3.
7. **Updating Rock (DB-3)** needs a design before a Core-only install can be supported.

Sign off `REVIEW_` blocks along the way, with a test or a run rather than by reading. The review inventory suggests an order.

## Verification

The rows were checked by reading the code on 2026-12-28. These are the checks that run code:

| Check | Last result |
|---|---|
| `Rock.Tests` | 2026-12-28: all pass, 5,944 on net472 and 5,631 on net10.0 |
| `Rock.Tests.Integration` | 2026-12-27: every test that is not skipped passes on both |
| `Dev Tools/schema-check` `mapping` (each ORM's model against a migrated database) | 2026-12-28: no failures on either platform |
| `Dev Tools/schema-check` `queries` (a query for every entity and navigation) | 2026-12-28: no failures on either platform (EF6: 2,514 queries, EF Core: 2,520) |

The model problems the schema check found are DATA-1, DATA-2, DATA-25, DATA-26 and DATA-27.

### Scan statistics

From 2026-12-28. The symbol counts are `#if` / `#elif` lines that name the symbol (including `!` forms) in every `.cs` file in the repository.

| Item | Count |
|---|---:|
| `NETFRAMEWORK` | 1,068 |
| `REVIEW_NETFRAMEWORK` | 892 |
| `NET` | 510 |
| `REVIEW_NET` | 296 |
| `NotImplemented` / `NotSupported` throws compiled on Core, in the scanned projects | 239 (68 in Core-only branches) |
| REVIEW blocks | 1,188 (see the review inventory) |

## Appendix: Readiness scan

How to rerun the numbers in "Readiness estimate". A rerun on the same commit should give the same line counts exactly.

### Step 1: Pick the projects

`Rock.sln` is the source of truth for what Rock is. Every C# project in `Rock.sln` goes in one of four groups:

- **Excluded**, with a reason: Rock.Data.Migrations (SQL migrations, not features), Rock.Common.Web (unreferenced), DotLiquid (retired), and every project whose name contains `.Tests`. Add to this list only with a written reason.
- **Scanned**: every other project with a target framework besides net472 (net10.0). Its files are compared between net472 and that framework.
- **Needs porting**: every other project that targets only net472. All of its lines count as needing a port.
- **RockWeb**, a website project, so nothing in it compiles on Core. Its `.cs`, `.ashx` and `.asmx` files are split by path: `RockWeb/Blocks/**` is block code-behind (replaced by Obsidian blocks, counted separately); `App_Code/Global.asax.cs`, `App_Code/Startup.cs`, root `.aspx` pages, `Themes/**` and `Styles/**` are WebForms host and page shell (replaced on Core by a new host and the Page Engine); everything else (the `App_Code` handlers, SignalR, the `.ashx` files) needs porting.

Obsidian TypeScript and Vue are client side and identical on both platforms, so they are not counted.

### Step 2: Count lines

Ask MSBuild which files each target compiles (`dotnet msbuild <project> -getItem:Compile -p:TargetFramework=<tf>`) rather than reading the csproj `Compile Remove` lines, which use globs and conditions. Run a restore first so the projects evaluate. Only `.cs` files count.

A line counts when it is not blank, not a `//` comment, not inside a `/* */` comment, not a preprocessor line and not an ASP.NET `<%@ %>` directive. A line that has code followed by a comment counts.

Every file in a scanned project's Core list is parsed for `#if` / `#elif` / `#else` / `#endif`. Each condition is evaluated against both symbol sets (Directory.Build.targets defines `REVIEW_NETFRAMEWORK` on net472 and `REVIEW_NET` on every other framework; the rest come from the SDK):

- net472: `NETFRAMEWORK`, `REVIEW_NETFRAMEWORK`, `NET472_OR_GREATER`, `NET452_OR_GREATER`, `DEBUG`.
- netN.0: `NET`, `NETCOREAPP`, `NETCOREAPP2_1_OR_GREATER`, `NET5_0_OR_GREATER` through `NETN_0_OR_GREATER`, `REVIEW_NET`, `DEBUG`.

Any other symbol (for example `NET_40`, `ClientProfile`, `RELEASE`) is false on both. A line is active on a platform when every enclosing branch is active there. Then:

- Active on both: **shared**.
- Active only on Core: **Core side**. It is **REVIEW** if any enclosing condition names a `REVIEW_` symbol (this includes the `#else` of a `#if REVIEW_NETFRAMEWORK`), otherwise **NET**.
- Active only on net472: **WebForms side**. At the closing `#endif` of the innermost enclosing block, it is **replaced** if that block has at least one Core-side line in any branch, otherwise **missing**. It is REVIEW by the same rule as above.
- Active on neither: ignored.

Lines in a file that is in a scanned project's net472 list but not its Core list are **removed**, counted with the same comment rules, and grouped by folder so they can be sorted in step 3.

Lines that match `throw new (System.)NotImplementedException` or `NotSupportedException` are counted per bucket as stubs.

### Step 3: Sort the removed files

Removed files are either dropped on purpose or real logic that still needs porting. On 2026-12-28:

- **Dropped on purpose (92,607):** `Rock/Web/UI/**` (WebForms controls, `RockPage`, `RockBlock`, adapters, validation, page state), `Rock.Rest/Controllers/**` and the other v1 REST folders (v1 is removed on Core; API-2 tracks the endpoints current clients still call), `Rock/CheckIn/*.cs` and the legacy actions in `Rock/Workflow/Action/CheckIn` (retiring in v21), and the `Scripting.*.WebForms.cs` files.
- **May need porting (2,304):** `Rock/RealTime/AspNet/**` (HOST-9) and the other `*.WebForms.cs` partials (SEC-4, CORE-2, CORE-4 and others). About half of the partial lines are WebForms controls or already have a Core version, so this is a high estimate.

`Rock.Blocks/Security/Login.cs` is no longer removed. It is wrapped in an `#if`, so it counts as a missing block.

Recheck this split when files move in or out of the Core build. A removed file that a gap row names belongs in "needs porting".

### Step 4: Compute the percentages

- **Core lines** = shared + Core side (NET and REVIEW).
- **Needs porting** = `REVIEW_NETFRAMEWORK` missing + removed needing porting + net472-only projects + RockWeb handlers and webhooks.
- **Code ported** = Core lines / (Core lines + needs porting). Signed-off `NETFRAMEWORK` missing lines, replaced lines, the RockWeb host and pages, and RockWeb block code-behind are left out of the denominator: the first are WebForms-only by decision, and the others have or will have a Core replacement that is a rewrite, not a port (blocks are tracked by count).
- **Code compiled, against all WebForms code** = Core lines / (shared + WebForms side, replaced and missing + removed + net472-only projects + all of RockWeb).
- **Core-specific code signed off** = NET / (NET + REVIEW).

### Scan script

Run from the repository root: `python scan.py .`. Needs Python 3, git and the .NET SDK. It prints each project's group, the bucket totals and the removed lines by folder.

```python
import collections, json, os, re, subprocess, sys

ROOT = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else ".")

# Projects in Rock.sln that the scan leaves out entirely, with the reason.
EXCLUDED = {
    "Rock.Data.Migrations": "SQL migrations, not features",
    "Rock.Common.Web": "unreferenced",
    "DotLiquid": "retired type-forwarding shim",
}
# RockWeb files that are WebForms host or page shell, replaced on Core rather than ported.
ROCKWEB_HOST = re.compile(r"^RockWeb/(App_Code/(Global\.asax|Startup)\.cs|[^/]+\.aspx(\.cs)?|Global\.asax|Themes/.*|Styles/.*)$", re.I)
THROW = re.compile(r"throw new (System\.)?(NotImplemented|NotSupported)Exception")


def symbols(tf):
    if tf == "net472":
        return {"NETFRAMEWORK", "REVIEW_NETFRAMEWORK", "NET472_OR_GREATER", "NET452_OR_GREATER", "DEBUG"}
    major = int(re.match(r"net(\d+)", tf).group(1))
    return {"NET", "NETCOREAPP", "NETCOREAPP2_1_OR_GREATER", "REVIEW_NET", "DEBUG"} | \
           {f"NET{v}_0_OR_GREATER" for v in range(5, major + 1)}


def evaluate(expr, syms):
    expr = expr.split("//")[0]
    expr = re.sub(r"[A-Za-z_]\w*", lambda m: str(m.group(0) in syms or m.group(0) == "true"), expr)
    return eval(expr.replace("&&", " and ").replace("||", " or ").replace("!", " not "))


def msbuild(project, *args):
    out = subprocess.run(["dotnet", "msbuild", project, *args], cwd=ROOT, capture_output=True, text=True, check=True).stdout
    return json.loads(out) if out.strip().startswith("{") else out.strip()


def solution_projects():
    sln = open(os.path.join(ROOT, "Rock.sln"), encoding="utf-8-sig").read()
    return sorted(re.findall(r'^Project\("[^"]*"\) = "([^"]*)", "([^"]*\.csproj)"', sln, re.M))


def target_frameworks(path):
    props = msbuild(path, "-getProperty:TargetFrameworks", "-getProperty:TargetFramework")["Properties"]
    return [t for t in (props["TargetFrameworks"] or props["TargetFramework"]).split(";") if t]


def compile_items(path, tf):
    items = msbuild(path, "-getItem:Compile", f"-p:TargetFramework={tf}")["Items"]["Compile"]
    return {os.path.normcase(i["FullPath"]) for i in items if i["FullPath"].endswith(".cs")}


def code_lines(path):
    """Yields stripped lines that are not blank, not comments and not ASP.NET directives; preprocessor lines are kept."""
    in_comment = False
    for raw in open(path, encoding="utf-8-sig", errors="replace"):
        line = raw.strip()
        if in_comment:
            in_comment = "*/" not in line
            continue
        if not line or line.startswith("//") or line.startswith("<%@"):
            continue
        if line.startswith("/*"):
            in_comment = "*/" not in line
            continue
        yield line


def count(path):
    return sum(1 for line in code_lines(path) if not line.startswith("#"))


def classify(path, wf_syms, core_syms, counts):
    stack = []
    for line in code_lines(path):
        m = re.match(r"#\s*(if|elif|else|endif)\b(.*)", line)
        if m:
            directive, expr = m.groups()
            if directive == "if":
                wf, core = evaluate(expr, wf_syms), evaluate(expr, core_syms)
                stack.append(dict(wf=wf, core=core, took_wf=wf, took_core=core, review="REVIEW" in expr,
                                  wf_lines=[], core_lines=0))
            elif directive == "elif":
                f = stack[-1]
                f["wf"] = evaluate(expr, wf_syms) and not f["took_wf"]
                f["core"] = evaluate(expr, core_syms) and not f["took_core"]
                f["took_wf"] |= f["wf"]; f["took_core"] |= f["core"]
                f["review"] |= "REVIEW" in expr
            elif directive == "else":
                f = stack[-1]
                f["wf"], f["core"] = not f["took_wf"], not f["took_core"]
                f["took_wf"] = f["took_core"] = True
            else:
                f = stack.pop()
                kind = "wf_replaced" if f["core_lines"] else "wf_missing"
                for review in f["wf_lines"]:
                    counts[kind + ("_review" if review else "")] += 1
            continue
        if line.startswith("#"):
            continue
        wf = all(f["wf"] for f in stack)
        core = all(f["core"] for f in stack)
        review = any(f["review"] for f in stack)
        if wf and core:
            kind = "shared"
        elif core:
            kind = "core_review" if review else "core_tested"
            stack[-1]["core_lines"] += 1
        elif wf:
            stack[-1]["wf_lines"].append(review)
            continue
        else:
            continue
        counts[kind] += 1
        if THROW.search(line):
            counts["throws_" + kind] += 1


def main():
    totals = collections.Counter()
    removed = collections.Counter()
    for name, rel in solution_projects():
        if ".Tests" in name or name in EXCLUDED:
            print(f"skip   {name}: {EXCLUDED.get(name, 'test project')}")
            continue
        tfs = target_frameworks(rel)
        core_tf = next((t for t in tfs if t != "net472"), None)
        wf_files = compile_items(rel, "net472")
        if core_tf is None:
            n = sum(count(p) for p in wf_files)
            totals["port_project"] += n
            print(f"port   {name}: net472 only, {n:,} lines")
            continue
        core_files = compile_items(rel, core_tf)
        print(f"scan   {name}: net472 + {core_tf}")
        wf_syms, core_syms = symbols("net472"), symbols(core_tf)
        for path in sorted(core_files):
            classify(path, wf_syms, core_syms, totals)
        project_dir = os.path.normcase(os.path.dirname(os.path.join(ROOT, rel)))
        for path in sorted(wf_files - core_files):
            n = count(path)
            parts = os.path.relpath(path, project_dir).split(os.sep)
            removed[f"{name}/" + "/".join(parts[:3] if parts[0] == "web" else parts[:2])] += n
            totals["removed"] += n
    # RockWeb is a website project: nothing in it compiles on Core.
    files = subprocess.run(["git", "ls-files", "RockWeb"], cwd=ROOT, capture_output=True, text=True, check=True).stdout.split()
    for rel in files:
        if not re.search(r"\.(cs|ashx|asmx)$", rel, re.I):
            continue
        n = count(os.path.join(ROOT, rel))
        if rel.lower().startswith("rockweb/blocks/"):
            totals["rockweb_blocks"] += n
        elif ROCKWEB_HOST.match(rel):
            totals["rockweb_host"] += n
        else:
            totals["rockweb_port"] += n
    for k in sorted(totals):
        print(f"{k}: {totals[k]:,}")
    print("removed by area:")
    for k, v in removed.most_common(25):
        print(f"  {v:,} {k}")


main()
```
