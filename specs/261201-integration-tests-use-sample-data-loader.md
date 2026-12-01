---
author: Daniel Hazelbaker
date_created: 2026-12-01
summary: >-
  Replace the legacy XML sample data in the integration test database image
  with a dataset package loaded by RockSampleData.Loader, the library behind the
  new Sample Data Installer block, cutting the sample data step from about four
  minutes to about twenty seconds. The same change fixes the integration tests
  that depend on the legacy data.
contributors: []
---

# Integration Tests Use the Sample Data Loader

## Summary

The integration tests build their Docker (or LocalDB) database image by running every migration and then loading the legacy `sampledata_1_14_1.xml` through `SampleDataManager`, which takes about four minutes. The new Sample Data Installer block loads a dataset package through `RockSampleData.Loader` in about twenty seconds, with deterministic data for a given seed and anchor. This spec covers the test framework changes needed to build the image from a loader package instead, and the process for fixing the tests written against the legacy data, which lands in the same PR.

## Motivation

- **Image build time.** Every new migration forces a new image, and a fresh image reloads sample data. Four minutes of that is the legacy loader. With the SQL migration runner and the new loader, a full build is expected to take 2 minutes or less, which makes the image upgrade path (and its naming bugs) unnecessary.
- **One sample data story.** Rock now ships the new installer and its datasets (Core 1, Core 3, Full 7). Tests that exercise the same data people install keep both honest, and the legacy XML stops being maintained.
- **Repeatability.** The loader gives row-for-row identical data for the same package, seed and anchor. The legacy loader is seeded too, but its data is older (1.14) and patched over by per-feature helpers.

## Current State

| Piece | Where | What it does |
|---|---|---|
| Docker image build | `Rock.Tests.Integration/TestFramework/Database/DatabaseContainerImageBuilder.cs:178` (`BuildContainerAsync`) | Creates DB, runs migrations, runs data migration jobs, then `AddSampleData` when `SampleDataUrl` is set and the image is not an upgrade. Shrinks and commits. |
| Legacy load (Docker) | `DatabaseContainerImageBuilder.cs:339` (`AddSampleData`) | `SampleDataManager` with `Password = "password"`, `RandomizerSeed = 42283823`, `FabricateAttendance`, `EnableGiving`. `"embedded"` reads `sampledata_1_14_1.xml` from the test assembly. |
| Image tag | `DatabaseContainerImageBuilder.cs:385` (`GetImageTag`) | `rockrms/tests-integration:{newestMigrationId}-{migrationCount}`. **Nothing about the sample data is in the tag.** |
| Image upgrade | `DatabaseContainerImageBuilder.cs:79` | Reuses an image within 10 migrations and applies the rest. Sample data is skipped on upgrade, so the upgraded image keeps whatever data the old one had. |
| LocalDB path | `TestFramework/IntegrationTestInitializer.cs:150`, `TestFramework/Database/Initializer/SampleDataset.cs` | `ITestDatabaseInitializer` chosen by the `DatabaseInitializer` setting. `SampleDataset` loads the legacy XML, then runs Rock Cleanup, Family Analytics, BI Analytics and the ValueAs job. |
| Settings | `Rock.Tests.Integration/app.TestSettings.config.example` | `SampleDataUrl` (`embedded` by default), `DatabaseInitializer`, `PasswordKey`, `DataEncryptionKey`. |
| Legacy identities | `Rock.Tests.Shared/Constants/TestGuids.cs` | Person, campus, step, prayer, schedule and data view Guids from the legacy XML. |

The block side, for reference: `Rock.Blocks/Example/SampleDataInstaller.cs` downloads a signed index from `https://storage.rockrms.com/sampledata/packages/`, picks the newest installable entry for this Rock, checks the SHA-256, opens it with `SampleDataPackage.Open`, and calls `DatasetLoader.Load` with `RockVersion`, `PasswordKey`, `DataEncryptionKey`, `Parts`, `HistoryYears`, `Anchor`, `Seed` and an optional `LoginPasswordHash`. Afterwards it clears every cache and sets `SAMPLEDATA_DATE`. All of the download code is `private` to the block.

## Requirements

- The Docker image build MUST load sample data through `DatasetLoader.Load` from a dataset package, not through `SampleDataManager`.
- The LocalDB path MUST be able to do the same through a new `ITestDatabaseInitializer`.
- The package used MUST be pinned (dataset key, package version and SHA-256), so two developers on the same commit build the same data. Moving to a newer package is a deliberate code change.
- The load MUST pin the seed. It uses the loader's default seed (`rock-sample-data`), so tests see the same data as a default install. The anchor MUST be the image build day (see Decisions).
- The image name MUST change whenever the set of migrations or the sample data changes, including when a merge adds a migration older than the newest one. An image MUST only be used when it was built from exactly this set of migrations and this sample data.
- The image upgrade path MUST be removed. Every image is a full build, which is expected to take 2 minutes or less with the SQL migration runner and the loader.
- The build MUST NOT need network access when the pinned package is already cached locally, and MUST allow a local package path override for people working on the sample data itself.
- Sample logins MUST be created with a known test password, hashed the way Rock's Database login hashes it.
- After the load, the build MUST clear Rock's caches and set `SAMPLEDATA_DATE`, as the block does.
- The legacy XML path MUST be removed in the same change. There is no setting to choose between the two.
- The same PR MUST fix the integration tests that fail because of the new data, following the process in "Fixing the Integration Tests". A test that cannot be fixed in this PR MUST be marked `[Ignore]` with a reason that names this spec, not left failing.

## Design

```mermaid
flowchart TD
    A[BuildContainerAsync] --> B[Create DB + migrate + data migration jobs]
    B --> D[TestSampleDataPackage.Get: cache hit or download pinned zip, check SHA-256]
    D --> E[DatasetLoader.Load: seed, anchor, keys, login hash, RockVersion]
    E --> F[Clear caches, set SAMPLEDATA_DATE]
    F --> H[Cleanup + shrink + commit image]
```

### 1. Reference the loader from the test project

Add `<PackageReference Include="SparkDevNetwork.Rock.SampleData.Loader" Version="..." />` to `Rock.Tests.Integration.csproj`, the same version as `Rock.Blocks/Rock.Blocks.csproj:21` (currently `0.1.0-alpha.19`). The test project is `net472`, which the package's .NET Framework build targets; its dependencies (Microsoft.Data.SqlClient 6.1.4, System.Text.Json 10.0.0, ImageSharp) are the versions Rock already ships. Nothing in the test project references `Rock.Blocks` today, so the reference does not come in transitively.

The version SHOULD live in one place (for example a `Directory.Packages.props` entry or an MSBuild property) so the block and tests cannot drift. If that is more than this change wants, a comment beside both references is the fallback.

### 2. Pinned package and local cache

New `TestFramework/Database/TestSampleDataPackage.cs` (in the existing `Rock.Tests.Integration.TestFramework.Database` namespace):

- Constants: `DatasetKey`, `PackageVersion`, `PackageRelativeUrl`, `Sha256`. Today's values, from the prerelease index (`index-prerelease.json`; the stable `index.json` returns 404 because it isn't published yet):

  | Constant | Value |
  |---|---|
  | `DatasetKey` | `core-3` |
  | `PackageVersion` | `0.1.0-alpha.19` (needs loader `0.1.0-alpha.19`, which Rock.Blocks already references) |
  | `PackageRelativeUrl` | `v0.1.0-alpha.19/rock-21/core-3.zip` |
  | `Sha256` | `83f144ee8d751a1500cd30707435bd83d2d1a2b36c843a996a1eed744c7e85f2` (verified against a download on 2026-12-01) |

  The package is 47,779,915 bytes. Move to the first stable release once it is published.
- `Get()` returns an open `SampleDataPackage`:
  1. If the `SampleDataPackagePath` setting names a local zip, open it (no checksum pin, for sample data developers).
  2. Otherwise look in a cache folder (`%TEMP%\RockUnitTests\SampleData\{version}\{dataset}.zip`, beside the LocalDB archives in `%TEMP%\RockUnitTests`). If present and the SHA-256 matches, open it.
  3. Otherwise download from `https://storage.rockrms.com/sampledata/packages/{PackageRelativeUrl}` into the cache, check the SHA-256, open it.

The package is a release artifact, so the test pins the URL and hash directly and does not need the signed index. Downloading through the index would make the test pick whatever is newest, which breaks repeatability.

The block's `DownloadFromPackageStorage` is not reused: it is private, and its hardening (redirect refusal, size cap) answers a threat that does not apply to a developer's test run fetching a pinned hash. Plain `HttpClient` plus the SHA-256 check is enough. Extracting a shared helper into `Rock` would add public API for one test caller.

### 3. Load step in the image builder

Replace the body of `AddSampleData` in `DatabaseContainerImageBuilder.cs` with the following, and call it on every build (today it runs only when `SampleDataUrl` is set):

```csharp
var options = new DatasetLoadOptions
{
    RockVersion = Rock.VersionInfo.VersionInfo.GetRockSemanticVersionNumber(),
    Seed = TestSampleDataPackage.Seed,
    Anchor = RockDateTime.Today,
    HistoryYears = 3,
    // Every part except check images, named explicitly: Core 3's manifest asks
    // for images of every check, and they are slow and no test reads them.
    Parts = SampleDataParts.All.Select( p => p.Part ).Where( p => p != SampleDataPart.CheckImages ).ToList(),
    PasswordKey = RockApp.Current.InitializationSettings.PasswordKey,
    DataEncryptionKey = RockApp.Current.InitializationSettings.DataEncryptionKey,
    LoginPasswordHash = GetTestLoginPasswordHash(),
    Progress = new SynchronousProgress<LoadProgressReport>( r => LogHelper.Log( r.Message ) )
};

DatasetLoader.Load( GetConnectionString(), TestSampleDataPackage.Open(), options );

RockCache.ClearAllCachedItems();
SystemSettings.SetValue( SystemKey.SystemSetting.SAMPLEDATA_DATE, RockDateTime.Now.ToString( "s" ) );
```

Details to carry over from the block:

- **Connection string.** The loader uses Microsoft.Data.SqlClient, which needs `TrustServerCertificate = true` for the container's self-signed certificate (`SampleDataInstaller.cs:168`). `InitialCatalog` must be `Rock`.
- **Anchor.** Pass `RockDateTime.Today` explicitly. The loader's default is `GETDATE()` on the database server, and the SQL Server container runs in UTC, so a build late in the evening (Arizona time) would anchor on tomorrow.
- **Rock version.** `Directory.Build.props` is `21.0.3`, so the package's major-release check passes without `IsAnyRockVersionAllowed`. Leave that flag off so a major bump without a new package fails loudly.
- **Login hash.** The loader needs a BCrypt hash. `Rock.Security.Authentication.Database.EncodePassword( null, "password" )` should work in the test process; verify it does not need the component's attribute values loaded first. If it does, hash with BCrypt at Rock's default cost directly.
- **Lava and entity types.** The legacy path initializes the Lava engine and calls `EntityTypeService.RegisterEntityTypes()` because `SampleDataManager` saves through Rock services. The loader bulk-copies past Rock, so neither should be needed for the load. Keep `RegisterEntityTypes` if a post-load job needs it.
- **Post-load jobs.** The loader already covers Family Analytics (eRA), giving automation, peer network and Rock Cleanup's fix-ups (see the package README's "After you install"). The Docker path today runs no jobs after the legacy load; `SampleDataset` (LocalDB) runs Rock Cleanup, Family Analytics, BI Analytics and the ValueAs job. Start with none on the Docker path, and add `ProcessBIAnalytics` only if analytics tests need it.
- **Cleanup.** `CleanupDatabaseAsync` (delete `IdentityVerificationCode`, shrink) stays. The load is one transaction, so the log grows by about 450 MB for Core 3 before the shrink.

### 4. Image identity and removing the upgrade path

Two problems with the current name, `rockrms/tests-integration:{newestMigrationId}-{migrationCount}`:

1. **It does not identify the migrations.** A branch at newest migration 123 with 60 migrations and a branch that merged in an older migration 122 can produce names that the upgrade logic treats as covering each other, so an image can be used that is missing a migration. The count helps but does not identify the set.
2. **It does not identify the sample data.** An image built from the legacy XML and one built from a package get the same name, and so would two package versions.

The repository stays `rockrms/tests-integration`, and the tag becomes:

```
rockrms/tests-integration:{newestMigrationId}-{hash}
```

- `{newestMigrationId}` is only for people: it makes an image easy to recognize in `docker images`. Nothing parses it.
- `{hash}` is the first 8 lowercase hex characters of a SHA-256 over UTF-8 text with one line per input:
  1. Every migration Id in `Rock.Data.Migrations`, baseline included, sorted ascending as numbers. Sorting makes the hash independent of reflection order and of the order migrations run in, so a merge that adds an older migration changes the hash, and two checkouts with the same set get the same hash.
  2. A final line naming the sample data: `sampledata:{dataset}@{packageVersion}:{seed}`, or `sampledata:none` for the LocalDB `BasicDataset`. Images built before this change used `{id}-{count}` tags, which never match the new form, so they are never reused.

The anchor date is deliberately not in the hash; including it would rebuild the image every day. Migration contents are not in it either, so editing an existing migration in place still needs a manual image delete, as today.

Eight hex characters is 32 bits. Collisions only matter among the handful of images on one developer's machine, so the risk is negligible.

`GetRepositoryAndTag` keeps its shape, so `TestDatabaseContainer.HasValidImage` (`TestDatabaseContainer.cs:123`) and `MsSqlContainerPool` need no change; only `GetImageTag` changes what it returns.

**Removing the upgrade path.** The upgrade logic existed because a full build took 20+ minutes. With a full build expected at 2 minutes or less, it goes away:

- Delete the image listing and `latestImage` selection in `BuildAsync` (`DatabaseContainerImageBuilder.cs:68` to `:108`) and `TryParseImageTag` (`:398`).
- `BuildContainerAsync` loses its `upgrade` parameter: it always creates the database and always loads the sample data.
- `GetImageTag` and `GetMigrationTag` are replaced by one `GetDatabaseIdentity()` that returns `{newestMigrationId}-{hash}`, used by both the Docker image name and the LocalDB archive name (section 5).

Because every change to the migrations or the data gets a new name, images built by other sessions or branches are never reused by mistake, which also covers the collision concern with parallel sessions.

### 5. LocalDB initializer

Rewrite `TestFramework/Database/Initializer/SampleDataset.cs` to call the same shared load method as the Docker builder, keeping its name so the `DatabaseInitializer` setting, `LocalDbTestActions.cs:61` and `:95`, and the default in `IntegrationTestInitializer.cs:181` need no change. Its `DatasetIdentifier` becomes the sample data line used in the image hash (`sampledata:{dataset}@{packageVersion}:{seed}`); `BasicDataset` returns `sampledata:none`. Its legacy job runs (Rock Cleanup, Family Analytics, BI Analytics, ValueAs) follow the same rule as the Docker path in section 3.

`LocalDatabaseManager.GetArchiveFileName` (`LocalDatabaseManager.cs:663`) builds `Snapshot-{newestId}-{count}-{dataset}.zip` today, so it has the same merge problem as the image name. It switches to `Snapshot-{GetDatabaseIdentity( initializer.DatasetIdentifier )}.zip`, so LocalDB archives and Docker images are named by the same rule.

The load logic belongs in one place (`TestSampleDataLoader.Load()`, which reads the connection string Rock is configured with) that both the builder and the initializer call, instead of today's two copies of the legacy load.

### 6. Settings and removals

`app.TestSettings.config.example`:

- Remove `SampleDataUrl`.
- Add an optional override for people working on the sample data itself:

```xml
<!-- Optional. A local dataset package .zip to load instead of the pinned one. -->
<!--<add key="SampleDataPackagePath" value="" />-->
```

Removed from the test project:

- The `SampleDataManager` calls in `DatabaseContainerImageBuilder.AddSampleData` and `SampleDataset`. (`SampleDataManager` itself stays in Rock; this only removes the tests' use of it.)
- The embedded `sampledata_1_14_1.xml` link in `Rock.Tests.Integration.csproj:47`. The file in `Documentation/` stays, because `Rock.Blocks/Example/SampleData.cs` still refers to it.
- The Lava engine start-up that exists only for the legacy load.

README: replace the "SampleDataUrl" section with "SampleDataPackagePath"; update "DatabaseInitializer" and the image build time (15 to 25 minutes); describe the new `{newestMigrationId}-{hash}` tag; and add a short note that old images are not removed automatically, with the command to prune them.

## Fixing the Integration Tests

The test fixes land in the same PR as the framework change, so `develop` never has a window where the suite fails because of the data switch.

### Scope

Measured on this branch: 1,055 test methods; 88 classes derive from `DatabaseTestsBase`; 55 files reference `TestGuids`. The most used identities are `TestPeople.TedDecker` (225 uses), `BillMarble` (52), `AlishaMarble` (46), `CindyDecker` (15), and `BrianJones` and `BenJones` (14 each).

### What the Core 3 package keeps from the legacy data

Checked on 2026-12-01 by downloading the Core 3 package (`0.1.0-alpha.19`, rock-21, checksum verified) and searching its files for every Guid in `Rock.Tests.Shared/Constants/TestGuids.cs` (123 Guids):

- **Matched (33).** All 16 `TestPeople` Guids (Ted, Cindy, Alex and Noah Decker; Bill and Alisha Marble; Ben and Brian Jones; Sarah Simmons; Mariah Jackson; Craig and Maddie Lowe; Sam Hanks; Thomas Miller), and the same people repeated in `Steps` and `Communications`; `Crm.CampusMain`; the Decker, Marble and Alisha Marble small groups; the Sunday 9:00, 10:30 and 12:00 and the daily 4:30 schedules; and the All Church, Comfort and Grief, Finances and Job, and Health Issues prayer categories.
- **In the legacy XML but not in Core 3 (3).** `Crm.CampusSouth` (the legacy "South-Inactive" campus) and `Schedules.ScheduleSat1630Guid` and `ScheduleSat1800Guid`. Core 3 has Sunday and Wednesday slots only. Used by `Crm/BulkUpdateProcessorTests.cs:631` and the following tests, and `TestData/EventTestDataHelper.cs:45` and `:633`.
- **Created by the tests themselves (86).** The other unmatched Guids are in neither the legacy XML nor the package: the steps program, types, statuses and steps from `StepsFeatureDataHelper`, prayer requests and comments from `PrayerFeatureDataHelper`, test data views, test communications, `CampusSteppingStone` and the other campuses from `CampusDataManager`, test shortcodes and categories. They should keep working, unless a helper collides with a loader row (for example by name).

So identity is mostly safe. The remaining causes of failure are expected to be data shape, not Guids.

### Known differences

1. **Campuses.** The main campus keeps its Guid but is named Phoenix, not Main Campus (6 string uses of "Main Campus" or "Main" in the tests). The other two are Peoria and Gilbert. There is no inactive campus.
2. **Missing legacy rows.** South-Inactive campus and the two Saturday schedules (see above).
3. **Person Id 1 is Alisha Marble.** The loader turns the install's Admin person into Alisha Marble, who keeps the `admin` login. Tests that expect an "Admin Admin" person, or a separate Alisha, will differ.
4. **Steps, prayer, groups.** The loader brings its own step programs (Discipleship Path, Student Path), prayer requests and groups. `StepsFeatureDataHelper` and `PrayerFeatureDataHelper` still layer their data on top; they may collide with loader rows or now duplicate what the loader provides.
5. **Dates.** All loader history is relative to the anchor. Tests that assume fixed legacy dates, or the legacy `AttendanceCodeIssuedDateTime = Now - 1 day`, will drift.
6. **Usernames and passwords.** Logins come from the Cast files (for example `tdecker`). Tests that log in with legacy usernames need updating.
7. **Counts.** Any assertion on a row count (people, families, gifts, attendance, group members) changes.

### Process

1. **Baseline on the legacy data.** Before switching, run the full suite on the current image and save the list of failing, ignored and inconclusive tests. These are not this PR's problem, and the list keeps them from being blamed on the switch.
2. **Switch and run.** Build the new image and run the full suite. A run on a fresh image is about 2 minutes of build plus the suite itself. Run it in its own Docker context (or after the other sessions are done) so it doesn't collide with other sessions' containers.
3. **Bucket the new failures** by cause: missing legacy row, campus name or count, Admin and Alisha, helper collision, date, login, row count, other.
4. **Fix by bucket, choosing in this order:**
   1. **Point the test at Core 3 data** that serves the same purpose. For example, use Peoria or Gilbert for a "second campus", or a Sunday schedule for "a schedule".
   2. **Have the test create what it needs**, using the existing data managers (`CampusDataManager`, `EventTestDataHelper`), when the legacy row was special (an inactive campus, a Saturday schedule). Use `[IsolatedTestDatabase]` when the test changes shared data.
   3. **Compute the expected value from the database** instead of hard-coding it (counts, dates relative to `SAMPLEDATA_DATE`).
   4. **Ignore with a reason** naming this spec, only when the fix is out of proportion. Each ignored test is listed in the PR description.
5. **Retire what the loader replaces.** Where a feature helper (`StepsFeatureDataHelper`, `PrayerFeatureDataHelper`) only rebuilds data Core 3 now has, move its tests to the loader's data and delete the helper code. If that grows large, keep the helper and note it as follow-up rather than growing this PR.
6. **Update `TestGuids`.** Remove the three constants that point at missing legacy rows, or rename them to what the tests now create. Keep the matching Guids unchanged.
7. **Compare to the baseline.** The final run should have no failures beyond the baseline list, and every newly ignored test is in the PR description.

### What the first runs found

Baseline on the legacy data (2026-12-01): 1,111 passed, 2 failed, 131 skipped, in 38m 44s. The 2 failures are the known order-dependent "Schenectady" address standardization bug in `FamilyRegistrationTests`. First run on the new data: 188 new failures. The causes and how each was handled:

1. **The loader's Rock database check.** Loader 0.1.0-alpha.19 looks for EF6's `__MigrationHistory` table, which the SQL migration runner never creates, so it refused the test database. `TestSampleDataLoader` creates a one-row `__MigrationHistory` for the load and drops it after. This is temporary until a loader release also accepts `[RockMigration]` (issue filed on rock-sample-data).
2. **Alisha Marble has no fixed Guid.** The loader turns Person 1 (Admin) into Alisha, and the baseline gives Admin a random Guid on every install. The test loader sets her Cast Guid after the load.
3. **Rock's own calendar events.** The calendar part renames Rock's baseline events (Staff Meeting, Rock Solid Finances Class and the rest) into Core 3 events and adds 44 more. The event tests are written against Rock's events, so the test load leaves out the Calendar and Registrations parts.
4. **Staff can't be matched.** In Core 3, Ted and Cindy Decker are staff with the Extreme account protection profile and Bill Marble has High. Person matching never considers those profiles, so registration and workflow matching tests use Craig Lowe (Low).
5. **Renamed values.** The main campus is "Phoenix", connection statuses are renamed but keep Rock's Guids (Member is "Engaged"), Ted's phone has country code 1, and addresses, notes and dates changed. Tests look values up by Guid where they can and otherwise use the new values.
6. **Sample data that tests don't expect.** Core 3's personalization segments and followings are turned off or removed by the tests that check exact lists, using the `SampleData:` foreign key the loader writes on every row.
7. **Counts that depend on the build day.** The data view count test now checks that each Data View returns people and that narrower Data Views never return more than the ones they filter, instead of fixed counts.

`TestSampleDataPackage.LoaderRevision` is part of the image name and is bumped whenever the test loader changes what it writes after the load (items 1 to 3 above), so those changes rebuild the image.

### Why one PR

Removing the legacy path breaks these tests, so landing the switch alone would leave `develop` failing until the fixes land. With 16 of 16 person Guids and the main campus matching, most fixes should be small and mechanical. The PR is split into commits by bucket so it reviews in pieces. If the first run (step 2) shows far more failures than expected, revisit: the fallback is a second PR on top of this branch, merged together.

## Rollout

1. One PR switches to the package, removes the legacy path and the upgrade path, changes the image naming, and fixes the tests.
2. The first run after it lands rebuilds every developer's image once.

## Verification Steps

No tests were run while writing this spec, to avoid Docker image collisions with other sessions. When implementing:

1. Run one database test and confirm a new image tagged `rockrms/tests-integration:{newestMigrationId}-{hash}` is built from empty, with a log line per loader step, and that the whole build takes about 2 minutes or less.
2. Run the same test again and confirm the image is reused, not rebuilt.
3. Confirm an existing image with an old `{id}-{count}` tag is ignored.
4. Add a migration with an Id older than the newest one (simulating a merge) and confirm the hash changes while the `{newestMigrationId}` part does not.
5. Change the pinned package version or the seed and confirm the hash changes.
6. Confirm the hash is the same in two worktrees on the same commit.
7. Disconnect from the network with the package cached and confirm the build still succeeds.
8. Corrupt the cached zip and confirm the build re-downloads (or fails with the checksum message).
9. Run the LocalDB path with `DatabaseInitializer=Initializer.SampleDataset` and confirm the archive is named `Snapshot-{newestMigrationId}-{hash}.zip`.

## Decisions

Decided on 2026-12-01 by Daniel Hazelbaker.

1. **Dataset: Core 3** (439 people, 3 campuses), because several tests rely on more than one campus. Core 1 has one campus, and Full 7 (15 GB, about 3 minutes) is too large for an image. The Cast Guids check was done against Core 3.
2. **Anchor: the image build day.** It keeps "last 12 months" data current, like the legacy load. Images built on different days have different dates, so tests compute dates relative to `SAMPLEDATA_DATE` (or the data itself) rather than hard-coding them.
3. **Check images: off.** Section 3 leaves the part out. The Calendar and Registrations parts are left out too, so Rock's own calendar events stay as the event tests expect (see "What the first runs found").
4. **Package version: pinned in test code.** The block always takes the newest index entry, and tests must not.
5. **CI: no change.** CI does not run the integration tests today (historically they took too long), so nothing needs network access to `storage.rockrms.com` there. Faster image builds may make CI runs worth revisiting later; that is outside this spec.
6. **Old images: developers clean up their own.** The builder does not delete older `rockrms/tests-integration` images. The README notes that each new migration set leaves the previous image behind, and how to prune them.

## Considered but Rejected

### Embed the package zip in the test assembly
Rejected. The Core 3 package is about 48 MB of binary in git, and every package bump adds another copy to the history. A pinned download with a local cache gives the same repeatability.

### Use the signed index to pick the newest package
Rejected for tests. The block does this so admins get the latest data. Tests need the same data until someone chooses to move, and the index changes with every sample data release.

### Make the block's download and load code public and call it from tests
Rejected. It would add public API to `Rock.Blocks` (or move it into `Rock`) for a single test caller, and the block's progress and RealTime plumbing do not apply. The shared piece is `DatasetLoader.Load` itself, which is already public in the NuGet package.

### Shell out to the `rock-sample-data-load` CLI
Rejected. It is a separate .NET 10 tool not in the solution, and the library gives the same behavior in process with Rock's own keys and version.

### Keep the legacy XML path behind a setting during the move
Rejected. It would keep the suite green while tests move, but it means two load paths, two kinds of image, and a setting to remove later, all for data nobody will use once the tests are fixed. The test fixes are needed either way, so the legacy path goes in the same PR.

### Keep the upgrade path and add the dataset to the repository name
Rejected. A name like `rockrms/tests-integration-core-3-1.2.0:{id}-{count}` would separate the sample data but keep the merge problem: newest Id plus count does not identify the set of migrations. The upgrade path only existed to avoid a 20+ minute build, and a full build is now expected to take 2 minutes or less.

### A longer hash, or the full migration list in the name
Rejected. Docker names are for people to read, and 8 hex characters is enough to keep a few local images apart.

### Include the anchor date in the hash
Rejected. The anchor is the build day, so the image would rebuild every day for no change in what is being tested.

## Related

- `Rock.Blocks/Example/SampleDataInstaller.cs` (the pattern being adopted)
- `Rock.Data.Migrations/Migrations/Version 21.0/20261120034315_SwapSampleDataBlockForInstaller.cs`
- `SparkDevNetwork.Rock.SampleData.Loader` NuGet package README (read from the local NuGet cache, version 0.1.0-alpha.18; the block references alpha.19, which was not in the cache)
- Core 3 package `0.1.0-alpha.19` for Rock 21, from `https://storage.rockrms.com/sampledata/packages/index-prerelease.json` (downloaded and checked on 2026-12-01; the source of the Guid comparison)
- Source repository: https://github.com/SparkDevNetwork/rock-sample-data (not read)
