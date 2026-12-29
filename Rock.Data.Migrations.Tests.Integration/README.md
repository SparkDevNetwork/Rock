# The Migration Integration Tests Project

Integration tests for the SQL migration system: the `SqlMigrationRunner`, the baseline and the baseline tool, the schema catalog reader, migration order, and the supported SQL Server versions.

They live apart from `Rock.Tests.Integration` for two reasons:

1. Most developers only need them after adding or changing a migration, so the main integration suite no longer pays for them on every run.
2. They can run in parallel. `Rock.Tests.Integration` cannot, because its tests share one sample data database and swap the process-wide `RockApp.Current`.

## Requirements

Docker must be running. Every test runs against SQL Server containers started by Testcontainers; no database needs to be configured.

## Running

Run them whenever you add or change a migration, the migration runner, the baseline or the baseline tool:

```powershell
dotnet test --project Rock.Data.Migrations.Tests.Integration/Rock.Data.Migrations.Tests.Integration.csproj
```

The `Integration Tests` workflow on GitHub (`.github/workflows/integration-tests.yml`) also runs them every night on Linux, for .NET only.

## Parallel Runs

Test classes run in parallel (`[assembly: Parallelize]` at class level). To keep that safe:

- `RockApp.Current` is set once, with an unusable database, by `MigrationTestInitializer`. A migration that reaches the database through `RockApp` instead of its own connection still fails.
- Tests call `SqlMigrationRunner.Run` directly. Do not use `TestMigrationRunner.Run` or `RunInOneScope` here: they swap `RockApp.Current` around each run, and parallel tests undo each other's swaps.

## Shared Code

`TestMigrationRunner.cs` is linked from `Rock.Tests.Integration/TestFramework/Database` for `GetMigrations()`, rather than referenced, so neither test project depends on the other.

The schema checks against the full migrated sample database (`MigratedDatabaseSchemaChecksTests`) stay in `Rock.Tests.Integration`, because they use its sample data database.
