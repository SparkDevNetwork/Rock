---
author: Daniel Hazelbaker
date_created: 2026-12-01
summary: >-
  Run the whole integration test suite in one database container that keeps its
  files in RAM, and give each class and isolated test a clean database by
  reverting a SQL Server snapshot instead of starting a new container. Cuts a full
  run from about 21 minutes to about 10.
contributors: []
---

# Integration Test Database Snapshot Reset

## Summary

The integration tests used to start a new Docker container for every test class and
every `[IsolatedTestDatabase]` test. Now one container is used for the whole run. Its
database files are in RAM, a snapshot is taken when it starts, and the database is
reverted to that snapshot everywhere a new container would have been started.

This is the default. `CONTAINER_SINGLE=false` goes back to a new container each time.
All of the settings are in `Rock.Tests.Integration/README.md`.

## Motivation

- An isolated test cost about 2 to 3 s more than it had to, and a full run started
  232 containers.
- SQL Server opens its data files for writing at startup, so every new container
  copied `Rock.mdf` (528 MB) out of the image before it was ready.
- Because isolation was slow, tests that write to the database often shared one and
  tried to put things back, which made some of them depend on run order.

## Requirements

- An isolated test MUST see the same database a new container would give it.
- A test that runs after an isolated test MUST NOT see that test's writes.
- Rock's state in memory MUST be reset as it is for a new container.
- The database image MUST be built the same way in every mode.
- Starting new containers MUST stay available as a fallback.

## Design

```mermaid
flowchart TD
    A[First test class: start the container, files in RAM] --> B[Take the snapshot, keep the cached attributes]
    B --> C[Run a test]
    C --> D{New class next, or was<br/>this or the next test isolated?}
    D -->|no| C
    D -->|yes| E[Revert to the snapshot]
    E --> F[New RockApp scope, clear the queue and cache,<br/>put the attributes back]
    F --> C
```

### Reverting

`TestDatabaseContainer.Snapshot.cs` takes and reverts the snapshot. A revert has to
deal with work the previous test left running, because Rock starts some with
`Task.Run` and nothing waits for it:

1. Clear `RockQueue` and the connection pools.
2. Wait up to 5 s for requests still running in the Rock database.
3. `KILL` the sessions that are left. `SINGLE_USER WITH ROLLBACK IMMEDIATE` alone took
   3 s to remove an idle session, and `KILL` takes under 2 ms.
4. Revert in single user mode, and clear the connection pools again. Otherwise a
   background connection that failed during the revert makes the next test's
   connection fail with the same cached error.

A revert that fails with a SQL error is tried up to 5 times. After that a new
container is started and the failure is logged.

### Files in RAM

`docker commit` leaves out anything in a mount, so the image can not be built on a RAM
disk. Instead, a container started from the finished image mounts a tmpfs beside the
data folder, copies the files to it, replaces the data folder with a link, and starts
SQL Server as usual. It can not be mounted on the data folder itself, because that
would hide the files in the image. See `MsSqlContainerPool.cs`.

### State in memory

- **RockApp.** `TestDatabaseContainer` owns a `TestHelper.RockAppScope` and replaces it
  on every revert. Tests read it from `CurrentRockAppScope`. A test that changes
  `RockApp.Current` and does not put it back fails with an error that names it.
- **Bus messages and exceptions.** Every `RockApp` from `TestHelper` captures them, so
  bus handlers do not run and exceptions are not logged to the database in the
  background. A test of a handler calls it directly. A test of what was sent reads the
  scope.
- **Queued rows.** Some transactions keep rows in static queues of their own, which
  survived `RockQueue.Clear()` and were then written to the next test's database.
  `Clear()` now empties them too, through internal methods (`ClearQueue` and
  `IQueuedTransaction.OnDiscard`). Only tests call it. A new transaction with its own
  static queue must be added there.
- **Attributes.** The first save after a revert made Rock load all 7,345 attributes, to
  find the ones that depend on the entity being saved. The container keeps the ones
  from when the snapshot was taken and puts them back. That took about 1.3 s off each
  reset. The same objects are reused, so a test must not change a cached attribute
  directly.

### Rules for tests

- A test that writes to the database is marked `[IsolatedTestDatabase]` and does not
  put things back.
- An isolated test starts from the image, so its data is added in `[TestInitialize]`,
  not `[ClassInitialize]`.
- `PeoplePostItemTests` is an exception. Its tests share one Web API, which keeps the
  `RockApp` it started with, so none of them can be isolated.

## Results

Measured 2026-12-25 and 2026-12-26 on one 16-core Windows 11 computer with 16 GB for
Docker. Every run had no failures.

| Mode | Full suite | Runs |
|---|---|---|
| New container per class and isolated test | 20.7 min | 3 |
| Snapshot per class, files on disk | 18.7 min | 3 |
| Snapshot per class, files in RAM | 15.9 min | 2 |
| One container, files in RAM | 12.8 min | 5 |
| One container, attributes kept | 10.3 min | 1 |

The rows had small differences in settings and in the number of tests, so they are not
a pure comparison. Sharing the Web API came later. It took `PeoplePostItemTests` from
93 s to 20 s, and the full suite was not timed again.

- **.NET.** The suite also passes on .NET 10 with the same design: 1,150 passed and 120
  skipped, against 1,219 and 126 on .NET Framework. The times above are .NET Framework.
- **Reverts** take 0.15 to 0.25 s. None failed or had to be retried in any full run.
- **Test order.** Runs in random order found tests that depended on order. Those are
  fixed, and the last four random orders passed.
- **Memory.** The container peaked at 3.1 GB.

## Limits

- **One snapshot.** SQL Server only reverts a database that has exactly one snapshot, so
  isolated tests can not also keep their class's `[ClassInitialize]` data.
- **Late background work.** A task that starts writing after a revert writes to the next
  test's database. `GroupMember`'s History inserts can still do this. No failure has
  been traced to them.
- **Test order.** Many tests still write without being isolated, so other orders may
  find more that depend on it.
- **Other computers.** Everything was measured on one.
- **Parallel runs.** Each parallel worker would need its own container.

## Follow-ups

1. Isolate the other tests that write to the database.
2. Decide whether to keep the container mode, its pool and the per-class snapshot mode
   (`CONTAINER_SNAPSHOT_RESET`) once the default has been used on other computers.
3. Fill `AnalyticsSourceDate` when the image is built. Ten test classes fill it
   themselves, for about 45 s in total.
4. Make `GroupMember`'s History inserts something a test can wait for, and look at the
   search index check in `DbContext.RockPostSave`, which also uses `Task.Run`.
5. Replace `SendWhen` and the similar code in the `Site`, `Attribute` and
   `AttributeQualifier` save hooks with `ExecuteAfterCommit`.

## Considered but Rejected

### A snapshot for each class
This kept `[ClassInitialize]` data for isolated tests, but needs a new container for
each class, because there can only be one snapshot. It was slower than one container.

### Full backup and restore
Rejected without measuring. A restore rewrites every page, and a revert only rewrites
the pages a test changed.

### Transactions rolled back after each test
Rock code opens its own `RockContext` instances and connections, and some work runs on
other threads, so one transaction can not cover everything a test writes.

### Letting the bus run and waiting for it
With the bus captured, 1,202 of 1,203 tests still passed. Splitting the one that needed
it was simpler than waiting for handlers in every test.

## Related

- `specs/completed/core/261201-integration-tests-use-sample-data-loader.md` (how the
  database image is built)
- `Rock.Tests.Integration/README.md`
- `Rock.Tests.Integration/TestFramework/Database/`
