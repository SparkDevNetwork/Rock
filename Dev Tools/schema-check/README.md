# Schema Check

A console tool that checks a Rock database's schema. Except for `queries`,
these checks are the gate for SQL migrations; see `specs/261027-sql-migrations-on-net-framework.md`,
*Schema checks (required)*.

The comparison core is internal to `Rock.dll` (`Rock/Data/SchemaChecks/`) and
reads the database through the `sys.*` views with no EF, so integration tests
can call it directly. This project adds the command line and the model
adapters, which are the only code that reads EF metadata. The .NET Framework
build reads the EF6 model (`Ef6ModelAdapter.cs`) and the .NET build reads the
EF Core model (`EfCoreModelAdapter.cs`). The `queries` command
(`QueryChecker.cs`) is separate from the comparison core, because it runs
queries through EF.

`MigratedDatabaseSchemaChecksTests` in `Rock.Tests.Integration` runs `names`
and `mapping` against the integration test database, which is built from the
baseline and every migration, using the same allow list. A migration that
adds a misnamed key or index, or leaves the schema short of the model, fails
those tests.

## Commands

```bash
dotnet run --project "Dev Tools/schema-check" -f net472 -- mapping
dotnet run --project "Dev Tools/schema-check" -f net472 -- names
dotnet run --project "Dev Tools/schema-check" -f net472 -- queries
dotnet run --project "Dev Tools/schema-check" -f net472 -- equivalence --left RockBefore --right RockAfter
dotnet run --project "Dev Tools/schema-check" -f net472 -- commute --left DevelopmentOrder --right ProductionOrder
```

Use `-f net10.0` to run the .NET build. Only `mapping` and `queries` differ
between the two: they use the EF Core model instead of the EF6 model.

`--left` and `--right` name any two databases, for example one built before a
change and one after.

| Command | What it checks |
|---|---|
| `mapping` | The database supports what the EF model maps. Fails on a missing table or column, a different store type, length, precision, scale or nullability, a different primary key, and an unmapped `NOT NULL` column with no default. Reports missing foreign keys and cascade differences without failing. Entities mapped to views are only checked for column presence. |
| `names` | Every primary key, foreign key, index and unique constraint has its EF6 name: `PK_dbo.Table`, `FK_dbo.Table_dbo.Target_Column`, `IX_Column1_Column2`. |
| `queries` | EF can translate queries and load rows, which `mapping` cannot prove. For every entity type it loads up to `--rows` rows (default 100), and for every navigation it includes the navigation on up to 10 rows. Fails on each query that throws. `--entity <text>` only queries entity types whose name contains the text. |
| `equivalence` | Two databases have the same catalog (tables, columns, defaults, keys, foreign keys, indexes and their names, check constraints, module definitions) and the same table data. Date, time, GUID, `timestamp`, spatial, `xml` and `sql_variant` columns are left out of the data comparison. `--catalog-only` skips the data. |
| `commute` | The catalog part of `equivalence`, for two databases built in different migration orders. `MigrationOrderCommuteTests` in `Rock.Data.Migrations.Tests.Integration` builds the two databases with the SQL migration runner and runs this comparison. |

### What the checks do not cover

- `equivalence` and `commute` do not compare user-defined types, sequences,
  synonyms, full-text indexes, partitioning or column order. Spatial and XML
  indexes are compared by their key columns only. None of these mattered for
  the switch to SQL migrations; add them to the catalog reader if one starts
  to.
- `mapping` reports these on develop's database on every run, and they are
  expected, so they are informational rather than failures:
  - About 28 `MissingForeignKey`: mostly the `*DateKey` relationships to
    `AnalyticsSourceDate`, plus a few on hot tables such as `Interaction` and
    `PersonAlias.AliasPersonId`. Rock leaves out these foreign keys on purpose.
  - 3 `CascadeMismatch` where the model cascades and the database uses
    `SET NULL` (`Attendance.AttendanceCheckInSessionId`,
    `BackgroundCheck.ConnectionRequestId`,
    `FinancialPaymentDetail.FinancialPersonSavedAccountId`). The database
    follows the rule in `.claude/rules/data-model.md`.
  - 2 `ChecksumNullability` (`Attribute.DefaultValueChecksum`,
    `AttributeValue.ValueChecksum`): the model maps `NOT NULL` and SQL Server
    reports these computed `CHECKSUM()` columns as nullable, but `CHECKSUM()`
    never returns `NULL`. Only a column that is exactly one `CHECKSUM()` call
    gets this; any other computed column with a nullability difference still
    fails.

- `queries` only reads. An entity type that has no rows only proves that its SQL
  runs, so use a database with sample data. Those entity types are counted, and
  listed with `--verbose`.
- `queries` needs a database that Rock has started on since its last migration.
  Rock creates the `AttributeValue_*` views when it starts, not in a migration,
  so the attribute value navigations of new entity types fail without them.
- `queries` takes a few minutes, and longer on .NET Framework than on .NET.

`--database`, `--left` and `--right` take a connection string, or a database
name on the server in `RockWeb/web.ConnectionStrings.config`. `--database`
defaults to that file's database.

## Allow list

`schema-check-allow-list.json` lists accepted findings, each with a reason. A
finding matches an entry on check, code and object. An entry that no longer
matches anything fails the check (`StaleAllowListEntry`) until it is removed,
so the list only shrinks. Only entries for the checks that ran are checked:
`equivalence --catalog-only` does not check `data` entries.

A query can fail on only one framework, so `queries` uses the check name
`queries-ef6` on .NET Framework and `queries-efcore` on .NET. To allow a query
that fails on both, add an entry for each. With `--entity`, stale `queries`
entries are not reported.

`names --freeze` rewrites the `names` entries from the current database. It
was run once to freeze the names that existed when the ratchet was added. Do
not run it to make a new name pass; fix the name instead.

## Output

One line per finding (`FAIL`, `INFO`, or `ALLOW` with `--verbose`), the time
each step took, and a summary line. The exit code is 0 when the checks pass,
1 when a finding fails that is not allowed, and 2 when the tool could not run.
