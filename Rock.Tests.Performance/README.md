# Benchmarks

This project contains a set of benchmarks that can be run from one version to the next to determine if performance has changed.
While these are "unit tests", they are not run as standard XUnit or MSTest unit tests.
They are run by the BenchmarkDotNet package which handles all the boilerplate to make sure the resulting numbers are valid over a large set of runs.

Currently, these benchmarks are only run as needed by hand.
In the future, we might automate this to be a nightly run and build charts of the results to more quickly spot performance issues.

# Organization

All benchmark classes should be placed under the Benchmarks folder and then into the proper Rock Domain folder.

# Database Access

Benchmarks do not use a real database, so there is no connection string to configure.
Hitting a database would skew the results and give us data that can't be compared to previous runs.
Benchmarks that measure the database itself do not belong in this project.

If a benchmark needs a `RockApp` or cached data, call `TestHelper.CreateScopedRockApp()` in the `GlobalSetup` method and dispose it in the `GlobalCleanup` method.
This provides a mocked `RockContext` that is backed by in-memory data.
As an example of this, the Fluid benchmarks load the global attribute cache in `GlobalSetup` so that the benchmark itself only uses the cache.
