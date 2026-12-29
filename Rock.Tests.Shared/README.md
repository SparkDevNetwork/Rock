# Project Rock.Tests.Shared

# About
This project stores common data and reusable components that are shared amongst all of the Rock Tests projects.

The types of data stored in this project include:
* Constants that reference specific instances of well-known test data - for example, Guid identifiers of well-known entities that are referenced in testing.
* Base classes that provide common functionality for classes that define tests.
* Utility components that provide general functions for working with test data.

This project is referenced by the following projects:
* Rock.Tests
* Rock.Tests.Integration

# Mocked RockContext

`TestHelper.CreateScopedRockApp()` provides a mocked `RockContext` whose DbSets are backed by in-memory lists. The mock imitates a few Entity Framework behaviors so code under test sees the database the way it would in production.

## Seeded rows need an Id

Give every entity you seed a non-zero `Id`, the way a real database row always has one:

```csharp
rockContext.Set<Campus>().Add( new Campus
{
    Id = 1,
    Guid = Guid.NewGuid(),
    Name = "Main Campus"
} );
```

Queries against the mocked sets skip any entity with an `Id` of `0`, because that is how the mock recognizes a row that has been added but not yet saved. Real EF does not return pending rows from a query either, so code that adds an entity and then queries (for example, to find the next `Order` value) behaves the same as in production. Calling `SaveChanges()` assigns Ids to pending rows, after which they appear in queries.

A seeded row without an `Id` is invisible to the code under test, which usually shows up as a "not found" result or an empty list. The `MockData` factory methods assign Ids for you.

This applies to the sets created automatically by the mocked context. Sets configured explicitly with `SetupDbSet()` do not assign Ids on save, so they do not hide rows with an `Id` of `0`.

## Other EF behaviors to be aware of

* `AsNoTracking()` returns fresh shallow copies of the rows, as EF does. Changes made to those copies do not affect the seeded instances, and seeded instances you are holding in a test are not touched by code that reads through `AsNoTracking()` (cache loads use this path).
* `Remove()` and `RemoveRange()` match by reference first and then by key (properties marked `[Key]`, or `Id`), so removing a copy returned by `AsNoTracking()` removes the stored row.
* No save hooks run and no navigation properties are fixed up. If code under test reads a navigation property, set it explicitly when seeding.

# Testing Plugins
This project is also published as the `RockRMS.Rock.Tests.Shared` NuGet package, so plugins can test their code with a mocked database. The package copies the assemblies that Rock needs at runtime to the output folder of your test project. Those assemblies are not added as references, because plugins should not use them directly.

```csharp
using ( TestHelper.CreateScopedRockApp() )
using ( MockLavaHelper.CreateScopedLavaEngine() )
{
    var rockContext = RockApp.Current.CreateRockContext();

    var block = MockBlockHelper.CreateBlock<MyBlock>( rockContext, new MockBlockOptions
    {
        PageParameters = new Dictionary<string, string> { ["GroupId"] = "42" }
    } );
}
```

REST controllers and workflow actions have helpers too:

```csharp
var controller = MockControllerHelper.CreateController<MyController>( new MockControllerOptions
{
    CurrentPerson = person
} );

var action = MockWorkflowHelper.CreateAction<MyAction>( rockContext, new MockWorkflowActionOptions
{
    AttributeValues = new Dictionary<string, string> { ["State"] = "Completed" },
    WorkflowAttributeValues = new Dictionary<string, string> { ["Requester"] = personAliasGuid },
    AttributeToWorkflowAttributeMap = new Dictionary<string, string> { ["Person"] = "Requester" }
} );
var isSuccess = new MyAction().Execute( rockContext, action, null, out var errorMessages );
```

* `CreateBlock()` puts the block on a new page that has a parent page. To change the page first, create it with `MockBlockHelper.SeedPage()` and pass it to `CreateBlock()`.
* `AttributeToWorkflowAttributeMap` is for action settings where a person picks a workflow attribute. In the example, the `Person` setting of the action points at the `Requester` attribute of the workflow.
* Code that you want to test must create its database context with `RockApp.Current.CreateRockContext()`, which is in the `Rock.Configuration` namespace. Calling `new RockContext()` ignores the mocked database and fails with an error about the database configuration.
* Security works like it does in Rock: viewing is allowed by default, and other actions are denied. Use `MockAuthorizationHelper` to give a permission to everybody or to one person, and set `CurrentPerson` in the options to choose who is logged in. To give a permission on the block itself, create the block first and pass its `BlockId` to the helper.
* Calling a controller method directly skips attributes such as `[Authenticate]` and `[Secured]`, so these tests do not prove who can call it.
* `CreateScopedLavaEngine()` is only needed when the code renders Lava.
* These helpers change values that are shared by the whole process, so add `[assembly: DoNotParallelize]` to your test project.
