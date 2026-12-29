# The Integration Tests Project
The goal of this project is to be a permanent place to store tests that require things such as a database context to fetch data, configuration settings, save data, etc.  The `Integration Tests` workflow on GitHub (`.github/workflows/integration-tests.yml`) runs them every night on Linux, for .NET only. It can also be started by hand for any branch. You (the developer) still need to run them for .NET Framework, and whenever your change could affect them. 

**For general information about the Rock Test projects, refer to the README file in the Rock.Tests project.**

# Configuring the Test Environment
Settings for the test environment are configured in local `*.config` files.
The `app.TestSettings.config` file stores file locations, test account details, and other configuration parameters relevant to executing tests.

This file is not subject to source control, but it will automatically be created from the example file when the project is first built.

## Test Environment Configuration

### DataEncryptionKey
Sets the key used to encrypt/decrypt data in the Rock test database.
The key must match the value used to create the database.

### PasswordKey
Sets the key used to encrypt/decrypt passwords stored in the Rock test database.
The key must match the value used to create the database.

## Test Database Configuration

The test database always runs in a Docker container hosting a SQL Server image.
There is no connection string to configure.

### SampleDataPackagePath
Optional. The path of a local Rock Sample Data package (.zip) to load instead of the pinned one.
This is for people working on the sample data itself. Without it, the test database is built from the package pinned in
`TestFramework/Database/TestSampleDataPackage.cs`, which is downloaded from Spark's package storage once and then cached
in `%TEMP%\RockUnitTests\SampleData`.

### ExternalIntegrationsEnabled
This flag specifies if tests that depend on external resources should be executed or ignored.
The option should only be enabled when testing features that require correctly configured resources or services that are external to Rock.
If not specified or set to "false", tests that require external resources will return a result of Inconclusive.

# Managing the Test Database
The majority of tests in the integration test project require a Rock database populated with the Rock sample data.
The sample data is the Core 3 dataset from Rock Sample Data, loaded by the same loader Rock's Sample Data Installer block uses.
Its people (the Deckers, Marbles, Joneses and the rest of the Cast) keep the Guids in `TestGuids.TestPeople`.
The test framework manages the process of creating and restoring snapshots of the test database.

In order for tests to run in a predictable environment, the initial database state is restored for each set of tests.
When a test set is executed, the framework locates the snapshot that matches the current code.
The snapshot is a Docker image tagged `{newestMigrationId}-{hash}`, for example `rockrms/tests-integration:20261110221328-3fa9c01e`.
The hash covers every migration Id and the sample data, so any change to either,
including a merge that brings in an older migration, builds a new snapshot.
If the snapshot exists, it is restored and testing proceeds.
If the snapshot is not found, it is automatically created from an empty database. This takes about 2 minutes, including the sample data.
Once the base image is built it will be used whenever a clean database is required.

Old snapshots are not removed automatically. Each new set of migrations leaves the previous Docker image behind; remove the ones you no longer need, for example:

```powershell
docker images rockrms/tests-integration
docker rmi rockrms/tests-integration:<tag>
```

One container is used for the whole test run, with its database files in RAM.
A SQL Server snapshot is taken when it starts, and the database is reverted to that snapshot whenever a clean one is needed.
The container has been seen to use up to 3.1 GB, so make sure Docker has that much memory free.

By default, each test suite (C# class) will get a clean database for all tests contained in that suite.
Usually this is sufficient as those tests are generally related and expect the same test data.
When that is not the case and your individual tests each require a clean environment, you can apply the `[IsolatedTestDatabase]` attribute to the test method for whichever tests want a clean environment. You can also put that attribute on the class and each test will get a clean database.

A test that writes to the database should have the `[IsolatedTestDatabase]` attribute. It then does not need to put anything back.
An isolated test starts from the original database image, without anything the class added in `[ClassInitialize]`, so add the data it needs in `[TestInitialize]` instead.

### Database settings
These environment variables change how tests get a clean database. None of them are needed for a normal run.

| Variable | Default | Effect |
|---|---|---|
| `CONTAINER_SINGLE` | `true` | Set to `false` to start a new container for each class and each isolated test. This is slower. Use it to check whether a failure comes from reusing one container. |
| `CONTAINER_TMPFS` | same as `CONTAINER_SINGLE` | Keeps the database files in RAM. Set to `false` if Docker is short on memory. |
| `CONTAINER_SNAPSHOT_RESET` | `false` | With `CONTAINER_SINGLE=false`, isolated tests revert a snapshot instead of starting a new container. |
| `CONTAINER_POOL_SIZE` | based on free memory | With `CONTAINER_SINGLE=false`, how many containers to run at once. |
| `CONTAINER_TEST_SEQUENCE_LOG` | none | The path of a file to log each test, container start and revert to, in order. |
| `CONTAINER_BACKGROUND_WORK_LOG` | none | The path of a file to log work that outlives its test to. This slows the run down. |

## Configuring Docker Desktop
[Docker Desktop](https://www.docker.com/products/docker-desktop/) is simple to install on a Windows PC.

However, configuring Docker to run on a Virtual Machine requires some additional configuration, because Docker is a virtualization tool itself.
General advice on how to run Docker Desktop in a virtualized environment can be found [here](https://docs.docker.com/desktop/vm-vdi/).

To configure Docker for a Hyper-V virtual machine, follow the more specific instructions [here](https://learn.microsoft.com/en-us/virtualization/hyper-v-on-windows/user-guide/enable-nested-virtualization).

### Using a Docker host other than the local default
The test framework finds the Docker host the way Testcontainers does, so a Docker
installation that is not in the default local location is picked up automatically.
Set `DOCKER_HOST`, or add a `docker.host` entry to `~/.testcontainers.properties`,
and both the containers and the database image will use it. This covers Colima,
Rancher Desktop, Podman and rootless Docker, as well as a daemon on another machine.

A remote host has two extra requirements. The daemon has to be reachable from this
machine, over TLS if it is not on a trusted network. Each container also publishes
SQL Server on a randomly chosen port on the Docker host, and this machine has to be
able to reach those ports directly - an SSH tunnel to the daemon alone is not enough.

With `CONTAINER_SINGLE=false`, set `CONTAINER_POOL_SIZE` when using a remote host. The pool otherwise sizes itself
from the memory of the machine running the tests, which is not the machine the
containers run on.

## Test LifeCycle
The following decorators can give you more control over setup and cleanup for your test suite:

* [AssemblyInitialize] - called once before running the tests of the assembly. 
* [AssemblyCleanup] - called after all tests of the assembly are executed.
* [ClassInitialize] - called once before running the tests of the class.
* [ClassCleanup] - called after all tests from all classes finish.
* [TestInitialize] - called before running each test of the class. 
* [TestCleanup] - called after running each test of the class.

# Running a Test
To run or debug a test, simply right-click the class name and choose `Run Tests` or `Debug Tests` -- but you should probably set a breakpoint in your test if you're going to select Debug Tests.  Alternatively you can choose the Test > Windows > Test Explorer from the menu to run tests a bit easier.

## Timings
The very first run, meaning where it has to generate the database image, takes about 2 minutes, plus a one-time download of the sample data package.
Once that image is created, the first test of a run waits about 20 seconds for the container and Entity Framework to start. After that, a clean database takes well under a second.

# Designing Tests
Many of these test rules are taken from the following best practices document prepared by Microsoft for MSTest:
https://docs.microsoft.com/en-us/dotnet/core/testing/unit-testing-best-practices

### Test Project Structure

Tests are organized into the following main categories:
* Modules - tests that verify the features of Rock, further subdivided by the application domain.
* ThirdPartyIntegrations - test that specifically verify an integration with a third party service or library.
* Issues - tests that verify specific bugfixes.

## Naming Tests
1. Test Names should use the following naming convention:
    * MethodOrComponentName_TestConditionOrScenario_ExpectedResult.

    Examples:
    * Add_SingleNumber_ReturnsSameNumber
    * ExecuteBlock_CommandNotEnabled_ReturnsConfigurationErrorMessage

    Following this pattern makes it easier to identify and locate tests, and also provides an indication of the scenario in which the test is failing.

2. Test classes should be placed in the namespace corresponding to the Rock module or feature to which they are related.
For example, "Rock.Tests.Integration.Engagement.Steps" contains the tests related to classes in Rock.Engagement.Steps namespace.


## Test Setup/Teardown
Groups of related tests should be repeatable where it is possible to do so.
Each group of tests is responsible for creating and removing any additional data needed for testing.

It is critical that the complete set of the tests in the integration test suite can be executed from start to finish with a new sample database.
When adding or modifying tests, be sure to verify that the test suite is able to run correctly to completion.

### Assert

Tests in this project use the "Assert.[Assertion]" pattern in preference to the standard "Assert.[Assertion]" pattern.
eg. "Assert.AreEqual(a, b);" is preferred to "Assert.AreEqual(a, b);

This is because "Assert.That" allows a consistent syntax for accessing both the standard MSBuild Assert methods and any custom extension methods we have added to extend the Assert functionality as needed.

## Other Rules

Tests...

1. must have at least one Assert.  ("No Assert, then it's not a test.")
If the test is intended to measure performance rather than test for valid operation, consider adding it to the Rock.Tests.Performance project instead.
2. must test only one thing. However, you can Assert multiple things about that test to prove it's true and identify the exact point of failure.
3. must not depend on the order that tests are run.
4. should not be overly complex with many layers. (KISS principle)
5. shall not write to hard-coded folders. (C://foo/...)
6. should always be able to run in a CI/CD (AppVeyor) environment and without specific/manual setup**.  (Otherwise mark manual tests as [Ignore])

>     **Human only run-able tests (tests that require some specific environment or environment access) should be in a separate test project and class.

## Additional Information

### MS Test

> If you're interested in a comparison of the three most popular test frameworks, see this chart: https://xunit.net/docs/comparisons.html

This project uses the [Microsoft unit test framework (aka MS Test)](https://docs.microsoft.com/en-us/visualstudio/test/walkthrough-creating-and-running-unit-tests-for-managed-code).  You can read more about it in their [Walkthrough](https://docs.microsoft.com/en-us/visualstudio/test/walkthrough-creating-and-running-unit-tests-for-managed-code) but it's pretty simple.  You create test classes decorated with `[TestClass]` and individual unit test methods decorated with `[TestMethod]`.

Example:
```csharp
namespace Rock.Tests.Integration.Model
{
    [TestClass]
    public class AttendanceCodeTests
    {
        [TestMethod]
        public void Increment100SequentialNumericCodes()
        {
            AttendanceCode code = null;
            for ( int i = 0; i < 100; i++ )
            {
                code = AttendanceCodeService.GetNew( 0, 0, 3, false );
            }

            Assert.AreEqual( "100", code.Code );
        }
    }
}
```
