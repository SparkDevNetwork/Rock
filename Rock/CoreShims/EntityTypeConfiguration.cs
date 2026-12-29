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
using System.Collections.Generic;
using System.Linq.Expressions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Rock.Data;

namespace System.Data.Entity.ModelConfiguration;

/// <summary>
/// Stands in for the EF6 base class of the same name, so the entity
/// configuration classes in models and plugins compile for both EF6 and
/// EF Core. Creating an instance applies its configuration to the model
/// that is being built on the current thread.
/// </summary>
/// <typeparam name="TEntity">The entity type being configured.</typeparam>
public abstract class EntityTypeConfiguration<TEntity>
    where TEntity : class
{
    /// <summary>
    /// Gets or sets the EF Core builder for the entity type, for
    /// configuration that has no EF6 equivalent.
    /// </summary>
    public EntityTypeBuilder<TEntity> Builder { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="EntityTypeConfiguration{TEntity}"/> class.
    /// </summary>
    public EntityTypeConfiguration()
    {
        Builder = ContextHelper.ModelBuilder.Entity<TEntity>();
    }

    /// <summary>
    /// Sets the primary key of the entity type.
    /// </summary>
    /// <param name="keyExpression">The key property, or an anonymous object with each property of a composite key.</param>
    /// <returns>The EF Core builder for the key.</returns>
    protected KeyBuilder HasKey( Expression<Func<TEntity, object>> keyExpression )
    {
        return Builder.HasKey( keyExpression );
    }

    /// <summary>
    /// Leaves a property out of the model.
    /// </summary>
    /// <param name="propertyExpression">The property to leave out.</param>
    protected void Ignore( Expression<Func<TEntity, object>> propertyExpression )
    {
        Builder.Ignore( propertyExpression );
    }

    /// <summary>
    /// Configures a relationship that the entity can't be saved without.
    /// </summary>
    /// <typeparam name="TRelatedEntity">The type of the related entity.</typeparam>
    /// <param name="navigationExpression">The navigation property to the related entity.</param>
    /// <returns>An object to configure the other side of the relationship.</returns>
    protected ReferenceNavigationConfiguration<TEntity, TRelatedEntity> HasRequired<TRelatedEntity>( Expression<Func<TEntity, TRelatedEntity>> navigationExpression )
        where TRelatedEntity : class
    {
        return new ReferenceNavigationConfiguration<TEntity, TRelatedEntity>( Builder.HasOne( navigationExpression ), true );
    }

    /// <summary>
    /// Configures a relationship that the entity can be saved without.
    /// </summary>
    /// <typeparam name="TRelatedEntity">The type of the related entity.</typeparam>
    /// <param name="navigationExpression">The navigation property to the related entity.</param>
    /// <returns>An object to configure the other side of the relationship.</returns>
    protected ReferenceNavigationConfiguration<TEntity, TRelatedEntity> HasOptional<TRelatedEntity>( Expression<Func<TEntity, TRelatedEntity>> navigationExpression )
        where TRelatedEntity : class
    {
        return new ReferenceNavigationConfiguration<TEntity, TRelatedEntity>( Builder.HasOne( navigationExpression ), false );
    }
}

/// <summary>
/// Configures the other side of a relationship started with <c>HasRequired</c>
/// or <c>HasOptional</c>. EF6 sets whether it is required at the start, but
/// EF Core sets it at the end, so this remembers it until then.
/// </summary>
/// <typeparam name="TEntity">The entity type being configured.</typeparam>
/// <typeparam name="TRelatedEntity">The type of the related entity.</typeparam>
public class ReferenceNavigationConfiguration<TEntity, TRelatedEntity>
    where TEntity : class
    where TRelatedEntity : class
{
    private readonly ReferenceNavigationBuilder<TEntity, TRelatedEntity> _builder;

    private readonly bool _isRequired;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReferenceNavigationConfiguration{TEntity, TRelatedEntity}"/> class.
    /// </summary>
    /// <param name="builder">The EF Core builder for the relationship.</param>
    /// <param name="isRequired"><c>true</c> if the entity can't be saved without the relationship.</param>
    internal ReferenceNavigationConfiguration( ReferenceNavigationBuilder<TEntity, TRelatedEntity> builder, bool isRequired )
    {
        _builder = builder;
        _isRequired = isRequired;
    }

    /// <summary>
    /// Configures the relationship as many-to-one, without a navigation
    /// property on the related entity.
    /// </summary>
    /// <returns>The EF Core builder for the relationship.</returns>
    public ReferenceCollectionBuilder<TRelatedEntity, TEntity> WithMany()
    {
        return _builder.WithMany().IsRequired( _isRequired );
    }

    /// <summary>
    /// Configures the relationship as many-to-one.
    /// </summary>
    /// <param name="navigationExpression">The collection navigation property on the related entity.</param>
    /// <returns>The EF Core builder for the relationship.</returns>
    public ReferenceCollectionBuilder<TRelatedEntity, TEntity> WithMany( Expression<Func<TRelatedEntity, IEnumerable<TEntity>>> navigationExpression )
    {
        return _builder.WithMany( navigationExpression ).IsRequired( _isRequired );
    }
}

/// <summary>
/// Adds the EF6 relationship methods that EF Core has under another name.
/// </summary>
public static class ReferenceCollectionBuilderExtensions
{
    /// <summary>
    /// Sets whether deleting the related entity also deletes this one.
    /// </summary>
    /// <typeparam name="TRelatedEntity">The type of the related entity.</typeparam>
    /// <typeparam name="TEntity">The entity type being configured.</typeparam>
    /// <param name="builder">The EF Core builder for the relationship.</param>
    /// <param name="cascade"><c>true</c> to also delete this entity.</param>
    /// <returns>The same builder, so calls can be chained.</returns>
    public static ReferenceCollectionBuilder<TRelatedEntity, TEntity> WillCascadeOnDelete<TRelatedEntity, TEntity>( this ReferenceCollectionBuilder<TRelatedEntity, TEntity> builder, bool cascade )
        where TRelatedEntity : class
        where TEntity : class
    {
        return builder.OnDelete( cascade ? DeleteBehavior.Cascade : DeleteBehavior.Restrict );
    }
}
#endif
