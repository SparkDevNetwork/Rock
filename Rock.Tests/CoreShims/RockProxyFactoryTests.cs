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
#if NET
using System.Linq;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Proxies.Internal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.CoreShims;

namespace Rock.Tests.CoreShims;

/// <summary>
/// Tests for the proxy classes that EF Core uses to lazy load navigations.
/// </summary>
[TestClass]
public class RockProxyFactoryTests
{
    [TestMethod]
    public void CreateProxy_AfterContextWithFewerNavigations_StillInterceptsNavigation()
    {
        using var limitedContext = new LimitedContext();
        using var fullContext = new FullContext();

        // The limited context must go first. Both contexts share one factory.
        var limitedProxy = limitedContext.Set<Child>().CreateProxy();
        var fullProxy = fullContext.Set<Child>().CreateProxy();

        Assert.IsFalse( IsParentIntercepted( limitedProxy ), "The limited context does not map the navigation." );
        Assert.IsTrue( IsParentIntercepted( fullProxy ), "The full context maps the navigation, so it must lazy load." );
    }

    [TestMethod]
    public void CreateProxy_CalledTwice_UsesSameProxyType()
    {
        using var firstContext = new FullContext();
        using var secondContext = new FullContext();

        var firstProxy = firstContext.Set<Child>().CreateProxy();
        var secondProxy = secondContext.Set<Child>().CreateProxy();

        Assert.AreNotEqual( typeof( Child ), firstProxy.GetType() );
        Assert.AreEqual( firstProxy.GetType(), secondProxy.GetType() );
    }

    [TestMethod]
    public void CreateProxyType_WithManyEntityTypes_LimitsTypesPerModule()
    {
        using var context = new ManyTypesContext();
#pragma warning disable EF1001 // Internal EF Core API usage.
        IProxyFactory factory = new RockProxyFactory();

        var entityTypes = context.Model.GetEntityTypes().ToList();
        var proxyTypes = entityTypes.Select( factory.CreateProxyType ).ToList();
        var repeatedProxyTypes = entityTypes.Select( factory.CreateProxyType ).ToList();
#pragma warning restore EF1001 // Internal EF Core API usage.

        var typesPerModule = proxyTypes.GroupBy( t => t.Module ).Select( g => g.Count() ).ToList();

        Assert.AreEqual( 60, proxyTypes.Count );
        CollectionAssert.AreEqual( new[] { 25, 25, 10 }, typesPerModule );
        CollectionAssert.AreEqual( proxyTypes, repeatedProxyTypes );
    }

    /// <summary>
    /// Determines whether the proxy overrides the <see cref="Child.Parent"/>
    /// getter, which is what makes it lazy load.
    /// </summary>
    /// <param name="proxy">The proxy to check.</param>
    /// <returns><c>true</c> if the getter is intercepted.</returns>
    private static bool IsParentIntercepted( Child proxy )
    {
        return proxy.GetType().GetMethod( "get_Parent" ).DeclaringType != typeof( Child );
    }

    public class Parent
    {
        public int Id { get; set; }
    }

    public class Child
    {
        public int Id { get; set; }

        public int ParentId { get; set; }

        public virtual Parent Parent { get; set; }
    }

    /// <summary>
    /// Each different <typeparamref name="T"/> is another entity type.
    /// </summary>
    /// <typeparam name="T">Any type.</typeparam>
    public class Numbered<T>
    {
        public int Id { get; set; }
    }

    /// <summary>
    /// Sets up lazy loading the same way that Rock's context does. The
    /// connection is never opened.
    /// </summary>
    private abstract class ProxyContext : DbContext
    {
        protected override void OnConfiguring( DbContextOptionsBuilder optionsBuilder )
        {
#pragma warning disable EF1001 // Internal EF Core API usage.
            optionsBuilder.UseSqlServer( "Server=unused" )
                .UseLazyLoadingProxies()
                .ReplaceService<IProxyFactory, RockProxyFactory>();
#pragma warning restore EF1001 // Internal EF Core API usage.
        }
    }

    private class FullContext : ProxyContext
    {
        protected override void OnModelCreating( ModelBuilder modelBuilder )
        {
            modelBuilder.Entity<Child>().HasOne( c => c.Parent ).WithMany().HasForeignKey( c => c.ParentId );
        }
    }

    private class LimitedContext : ProxyContext
    {
        protected override void OnModelCreating( ModelBuilder modelBuilder )
        {
            modelBuilder.Entity<Child>().Ignore( c => c.Parent );
        }
    }

    private class ManyTypesContext : ProxyContext
    {
        protected override void OnModelCreating( ModelBuilder modelBuilder )
        {
            var type = typeof( int );

            for ( int i = 0; i < 60; i++ )
            {
                modelBuilder.Entity( typeof( Numbered<> ).MakeGenericType( type ) ).ToTable( $"Numbered{i}" );
                type = type.MakeArrayType();
            }
        }
    }
}
#endif
