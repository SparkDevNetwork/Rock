#if NET
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
#endif

using Moq;
using Moq.Protected;

using Rock.Data;

namespace Rock.Tests.Shared.TestFramework
{
    /// <summary>
    /// Helper methods for working with mock databases.
    /// </summary>
    /// <remarks>
    /// This is the low-level seam for mocking a <see cref="RockContext"/> and is
    /// rarely used directly. Most tests should use the higher-level
    /// <c>TestHelper.CreateScopedRockApp()</c>, which builds the mocked context
    /// through this helper, registers it with the dependency injection system as an
    /// <see cref="IRockContextFactory"/>, and clears the cache when the scope is
    /// disposed after each test.
    /// </remarks>
    internal static class MockDatabaseHelper
    {
        /// <summary>
        /// Create an <see cref="IRockContextFactory"/> object that always
        /// returns the <see cref="RockContext"/> from <paramref name="rockContextMock"/>.
        /// It is assumed this context will be configured to ignore the
        /// Dispose() method.
        /// </summary>
        /// <param name="rockContextMock">The mock that contains the <see cref="RockContext"/> to return.</param>
        /// <returns>An instance of <see cref="IRockContextFactory"/>.</returns>
        public static IRockContextFactory CreateRockContextFactory( Mock<RockContext> rockContextMock )
        {
            var factoryMock = new Mock<IRockContextFactory>();

            factoryMock.Setup( f => f.CreateRockContext() ).Returns( rockContextMock.Object );

            return factoryMock.Object;
        }

        /// <summary>
        /// Gets a mocked <see cref="RockContext"/> that can be used to setup
        /// additional mocked values and then used for database access.
        /// </summary>
        /// <returns>An mocking instance for <see cref="RockContext"/>.</returns>
        public static RockMock<RockContext> CreateRockContextMock( bool autoMode = true )
        {
            var rockContextMock = new RockMock<RockContext>( MockBehavior.Strict, "invalidConnectionString" );

            rockContextMock.Setup( m => m.ToString() ).Returns( "Mock RockContext" );

            if ( autoMode )
            {
                rockContextMock.SetupAutoDbSets();
                rockContextMock.SetupSaveChanges();
            }

            // Ignore any call to dispose.
#if NET
            // EF Core has no protected Dispose( bool ); Dispose() and
            // DisposeAsync() are public and virtual.
            rockContextMock.Setup( m => m.Dispose() );
            rockContextMock.Setup( m => m.DisposeAsync() ).Returns( default( System.Threading.Tasks.ValueTask ) );

            // Database is virtual in EF Core but not in EF6, so the strict mock
            // would reject things like setting the command timeout.
            rockContextMock.Setup( m => m.Database ).Returns( () => CreateDatabaseFacade( rockContextMock.Object ) );
#else
            rockContextMock.Protected().Setup( "Dispose", ItExpr.IsAny<bool>() );
#endif

            return rockContextMock;
        }

#if NET
        /// <summary>
        /// Creates a <see cref="DatabaseFacade"/> that accepts connection
        /// settings, such as the command timeout, without a real database.
        /// </summary>
        /// <param name="rockContext">The context the facade belongs to.</param>
        /// <returns>A mocked <see cref="DatabaseFacade"/>.</returns>
        private static DatabaseFacade CreateDatabaseFacade( RockContext rockContext )
        {
            var dependenciesMock = new Mock<IRelationalDatabaseFacadeDependencies>();
            dependenciesMock.Setup( d => d.RelationalConnection ).Returns( new Mock<IRelationalConnection>().Object );

            var facadeMock = new Mock<DatabaseFacade>( rockContext );
            facadeMock.As<IDatabaseFacadeDependenciesAccessor>()
                .Setup( a => a.Dependencies )
                .Returns( dependenciesMock.Object );

            return facadeMock.Object;
        }
#endif
    }
}
