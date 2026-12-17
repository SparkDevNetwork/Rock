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
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

using Castle.DynamicProxy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Proxies.Internal;

namespace Rock.CoreShims;

/// <summary>
/// This class provides a custom implementation of the default proxy factory
/// in Entity Framework. This allows us to provide a custom <see cref="IProxyGenerationHook"/>
/// to Castle Core to decide which properties/methods are proxied.
/// </summary>
/// <seealso cref="Microsoft.EntityFrameworkCore.Proxies.Internal.IProxyFactory" />
#pragma warning disable EF1001 // Internal EF Core API usage.
internal class RockProxyFactory : IProxyFactory
{
    /*
        12/2/26 - CLAUDE

        The hook used to intercept only the navigations whose type
        implements IEntity. Mapped entity types that are not IEntity, such
        as AnalyticsSourceDate and the AnalyticsDim* views, were never
        intercepted, so navigations to them (Step.CompletedSourceDate,
        FinancialTransaction.TransactionSourceDate and the rest) silently
        stayed null instead of lazy loading. Each entity type now gets a
        hook built from its own navigations in the EF model, so exactly the
        navigation getters and setters are intercepted, whatever their type.

        The settings are cached per entity type because proxies are created
        for every entity EF materializes. ConcurrentDictionary keeps the
        cache safe on this singleton.

        Reason: Lazy load every navigation in the model, not only IEntity ones.
    */

    /*
        12/16/26 - CLAUDE

        The cache key is the EF entity type and not its name. Contexts with
        the same EF options share this factory, and another context, such as
        one in a plugin, can map the same class with fewer navigations. With
        the name as the key, the first context to use the class decided which
        navigations lazy loaded for all of them.

        Reason: Keep one context's model from breaking lazy loading in another.
    */

    /// <summary>
    /// The settings for each entity type. An entity type must keep the same
    /// generator, because each generator makes its own proxy class for it.
    /// </summary>
    private readonly ConcurrentDictionary<IEntityType, ProxySettings> _proxySettings = new ConcurrentDictionary<IEntityType, ProxySettings>();

    /*
        12/16/26 - CLAUDE

        A ProxyGenerator puts every class it makes into one dynamic module,
        and .NET takes longer to add a class the more the module already has.
        This is in .NET itself, not in EF Core, and .NET Framework does it too.
        Proxies for all 625 entity types took over 30 seconds with one
        generator, and 1 to 3 seconds with a new one for every 25 types. EF
        Core's default factory also uses one generator, and it intercepts
        every virtual member, so it took more than 11 minutes.

        Smaller groups were barely faster and load more assemblies.

        Reason: Keep the time to create a proxy class from growing.
    */

    /// <summary>
    /// The number of entity types that share a generator.
    /// </summary>
    private const int EntityTypesPerGenerator = 25;

    /// <summary>
    /// The generators, by the order they were first needed.
    /// </summary>
    private readonly ConcurrentDictionary<int, ProxyGenerator> _generators = new ConcurrentDictionary<int, ProxyGenerator>();

    /// <summary>
    /// The number of entity types that have been given a generator.
    /// </summary>
    private int _entityTypeCount;

    /// <summary>
    /// The interfaces that every proxy class implements.
    /// </summary>
    private static readonly Type[] _interfacesToProxy = new[] { typeof( IProxyLazyLoader ) };

    /// <inheritdoc/>
    public object Create( DbContext context, Type type, params object[] constructorArguments )
    {
        var entityType = context.Model.FindRuntimeEntityType( type );

        if ( entityType == null )
        {
            throw new InvalidOperationException( $"Entity Type {type.FullName} not found." );
        }

        return CreateProxy( context, entityType, constructorArguments );
    }

    /// <inheritdoc/>
    public Type CreateProxyType( IEntityType entityType )
    {
        var settings = GetProxySettings( entityType );

        return settings.Generator.ProxyBuilder.CreateClassProxyType( entityType.ClrType, _interfacesToProxy, settings.Options );
    }

    /// <inheritdoc/>
    public object CreateLazyLoadingProxy( DbContext context, IEntityType entityType, ILazyLoader loader, object[] constructorArguments )
    {
        return CreateLazyLoadingProxy( entityType, loader, constructorArguments );
    }

    /// <summary>
    /// Creates an instance of the entity type's proxy class.
    /// </summary>
    /// <param name="entityType">The entity type being proxied.</param>
    /// <param name="loader">The loader that the entity uses to load its navigations.</param>
    /// <param name="constructorArguments">The arguments for the entity's constructor.</param>
    /// <returns>The new entity.</returns>
    private object CreateLazyLoadingProxy( IEntityType entityType, ILazyLoader loader, object[] constructorArguments )
    {
        var settings = GetProxySettings( entityType );

        return settings.Generator.CreateClassProxy(
            entityType.ClrType,
            _interfacesToProxy,
            settings.Options,
            constructorArguments,
            new LazyLoadingInterceptor( entityType, loader ) );
    }

    /// <inheritdoc/>
    public object CreateProxy( DbContext context, IEntityType entityType, object[] constructorArguments )
    {
        return CreateLazyLoadingProxy(
            entityType,
            context.GetService<ILazyLoader>(),
            constructorArguments );
    }

    /// <summary>
    /// Gets the generator and options for the entity type, with a hook that
    /// intercepts the entity type's navigations.
    /// </summary>
    /// <param name="entityType">The entity type being proxied.</param>
    /// <returns>The settings, which are always the same for an entity type.</returns>
    private ProxySettings GetProxySettings( IEntityType entityType )
    {
        return _proxySettings.GetOrAdd( entityType, _ =>
        {
            // Two threads can both get here for the same entity type. Only
            // one result is kept, and the other leaves its group one short.
            var generatorIndex = ( Interlocked.Increment( ref _entityTypeCount ) - 1 ) / EntityTypesPerGenerator;

            var navigationNames = entityType.GetNavigations()
                .Select( n => n.Name )
                .Concat( entityType.GetSkipNavigations().Select( n => n.Name ) );

            return new ProxySettings
            {
                Generator = _generators.GetOrAdd( generatorIndex, i => new ProxyGenerator() ),
                Options = new ProxyGenerationOptions( new RockProxyGenerationHook( navigationNames ) )
            };
        } );
    }

    /// <summary>
    /// What is needed to create proxies for one entity type.
    /// </summary>
    private class ProxySettings
    {
        /// <summary>
        /// Gets or sets the generator that makes the proxy class.
        /// </summary>
        public ProxyGenerator Generator { get; set; }

        /// <summary>
        /// Gets or sets the options that decide which members are intercepted.
        /// </summary>
        public ProxyGenerationOptions Options { get; set; }
    }

    /// <summary>
    /// Tells Castle to intercept only the navigations of one entity type.
    /// </summary>
    private class RockProxyGenerationHook : IProxyGenerationHook
    {
        /// <summary>
        /// The names of the entity type's navigations, sorted so that two
        /// hooks for the same navigations compare equal.
        /// </summary>
        private readonly string[] _navigationNames;

        /// <summary>
        /// Initializes a new instance of the <see cref="RockProxyGenerationHook"/> class.
        /// </summary>
        /// <param name="navigationNames">The names of the entity type's navigations in the EF model.</param>
        public RockProxyGenerationHook( IEnumerable<string> navigationNames )
        {
            _navigationNames = navigationNames.Distinct().OrderBy( n => n, StringComparer.Ordinal ).ToArray();
        }

        /// <inheritdoc/>
        public bool ShouldInterceptMethod( Type type, MethodInfo methodInfo )
        {
            // The LazyLoader property of IProxyLazyLoader is how EF gives
            // each entity its loader and records which navigations are
            // already loaded, for example by Include. Without it, an
            // included collection on a no-tracking entity loads a second
            // time on first access and holds every item twice.
            if ( methodInfo.DeclaringType == typeof( IProxyLazyLoader ) )
            {
                return true;
            }

            // Only the navigation property accessors need intercepting:
            // the getter lazy loads the navigation, and the setter tells
            // the lazy loader it no longer needs to.
            var methodParameters = methodInfo.GetParameters();
            var isGetter = methodInfo.Name.StartsWith( "get_" ) && methodParameters.Length == 0;
            var isSetter = methodInfo.Name.StartsWith( "set_" ) && methodParameters.Length == 1;

            if ( !isGetter && !isSetter )
            {
                return false;
            }

            return Array.BinarySearch( _navigationNames, methodInfo.Name.Substring( 4 ), StringComparer.Ordinal ) >= 0;
        }

        /// <inheritdoc/>
        public void NonProxyableMemberNotification( Type type, MemberInfo memberInfo )
        {
        }

        /// <inheritdoc/>
        public void MethodsInspected()
        {
        }

        /// <summary>
        /// Castle caches generated proxy types by their options, so two
        /// hooks are equal when they intercept the same navigations.
        /// </summary>
        public override bool Equals( object obj )
        {
            return obj is RockProxyGenerationHook other
                && other._navigationNames.SequenceEqual( _navigationNames, StringComparer.Ordinal );
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            var hash = 17;

            foreach ( var name in _navigationNames )
            {
                hash = ( hash * 31 ) + StringComparer.Ordinal.GetHashCode( name );
            }

            return hash;
        }
    }
}
#pragma warning restore EF1001 // Internal EF Core API usage.
#endif
